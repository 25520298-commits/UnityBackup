using System;
using System.Collections.Concurrent;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Nakama;
using UnityEngine;

/// <summary>
/// Singleton quản lý kết nối tập trung tới Nakama Server (IClient, ISession, ISocket, IMatch),
/// đảm bảo chỉ mở một Socket duy nhất xuyên suốt các Scene và đẩy mọi callback về Unity Main Thread.
/// </summary>
public class NakamaManager : MonoBehaviour
{
    public static NakamaManager Instance { get; private set; }

    // ==================== OPCODE CONTRACT ĐỒNG BỘ VỚI fps_match.lua ====================
    public const long OP_MOVE = 1;
    public const long OP_SHOOT = 2;
    public const long OP_DAMAGE = 3;
    public const long OP_RESPAWN = 4;
    public const long OP_ENDED = 5;
    public const long OP_STATE_SYNC = 6;
    public const long OP_PLAYER_READY = 7;
    public const long OP_CHAT = 8;
    public const long OP_BUY = 9;
    public const long OP_EQUIP = 10; // [SECURITY FIX] Báo server vũ khí đang cầm

    [Header("Cấu hình kết nối Nakama")]
    [SerializeField] private string scheme = "http";
    [SerializeField] private string host = "127.0.0.1";
    [SerializeField] private int port = 7350;
    [SerializeField] private string serverKey = "meowsieubeotentuyenutit";

    [Header("RPC IDs")]
    [SerializeField] private string getLoadoutRpcId = "get_loadout";
    [SerializeField] private string findMatchRpcId = "find_or_create_fps_match";
    [SerializeField] private string fallbackFindMatchRpcId = "find_or_create_match";

    [Header("Giới hạn chống nghẽn Matchmaking")]
    [Tooltip("Thời gian tối đa chờ phản hồi RPC / JoinMatch trước khi hủy (giây).")]
    [SerializeField] private float findMatchRequestTimeoutSeconds = 10f;
    [Tooltip("Thời gian tối thiểu giữa 2 request tìm trận liên tiếp từ cùng client (giây).")]
    [SerializeField] private float findMatchCooldownSeconds = 3f;

    private readonly ConcurrentQueue<Action> _mainThreadQueue = new ConcurrentQueue<Action>();
    private CancellationTokenSource _lifetimeCts;

    private IClient _client;
    private ISession _session;
    private ISocket _socket;
    private IMatch _currentMatch;
    private bool _isConnecting;
    private bool _isJoiningMatch;
    private bool _intentionalDisconnect;
    private float _nextAllowedFindMatchTime;

    public float FindMatchCooldownRemaining => Mathf.Max(0f, _nextAllowedFindMatchTime - Time.realtimeSinceStartup);

    public bool IsConnected => _socket != null && _socket.IsConnected && _session != null;
    public bool IsInMatch => IsConnected && _currentMatch != null;
    public string LocalUserId => _session != null ? _session.UserId : string.Empty;
    public string CurrentMatchId => _currentMatch != null ? _currentMatch.Id : string.Empty;
    public string CurrentMatchMode { get; private set; } = string.Empty;
    public string CurrentMatchMapName { get; private set; } = string.Empty;
    public string EndpointSummary => $"{scheme}://{host}:{port}";
    public string LastErrorMessage { get; private set; } = string.Empty;
    public string LastStateSyncJson { get; private set; } = string.Empty;
    public IMatch CurrentMatch => _currentMatch;
    public ISession Session => _session;
    public string LastLoadoutJson { get; private set; } = string.Empty;

    public event Action<IMatchState> OnMatchStateReceived;
    public event Action<IMatchPresenceEvent> OnMatchPresenceReceived;
    public event Action<IMatch> OnMatchJoined;
    public event Action<string> OnSocketClosed;
    public event Action<string> OnError;

    /// <summary>Đảm bảo luôn có một thực thể NakamaManager tồn tại trong Scene (tự tạo mới nếu chưa có).</summary>
    public static NakamaManager EnsureInstance()
    {
        if (Instance != null)
            return Instance;

        var existing = FindFirstObjectByType<NakamaManager>();
        if (existing != null)
        {
            Instance = existing;
            return existing;
        }

        var go = new GameObject("NakamaManager");
        return go.AddComponent<NakamaManager>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);
        ServerConfigLoader.ApplyToNakama(ref scheme, ref host, ref port);
        _lifetimeCts = new CancellationTokenSource();
    }

    private void Update()
    {
        DrainMainThreadQueue();
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;

        if (_lifetimeCts != null)
        {
            _lifetimeCts.Cancel();
            _lifetimeCts.Dispose();
            _lifetimeCts = null;
        }

        CleanupSocketSync();
    }

    /// <summary>Kiểm tra hạn dùng của Nakama ISession; nếu sắp hết hạn (còn &lt;30s) thì tự làm mới bằng RefreshToken.</summary>
    private async Task<ISession> EnsureValidSessionAsync(ISession candidate)
    {
        if (candidate == null)
        {
            LastErrorMessage = "ISession Nakama null.";
            return null;
        }

        _client ??= new Client(scheme, host, port, serverKey, UnityWebRequestAdapter.Instance);

        if (!candidate.HasExpired(DateTime.UtcNow.AddSeconds(30)))
            return candidate;

        if (!string.IsNullOrWhiteSpace(candidate.RefreshToken) &&
            !candidate.IsRefreshExpired &&
            !candidate.HasRefreshExpired(DateTime.UtcNow.AddSeconds(5)))
        {
            try
            {
                Debug.Log($"[NakamaManager] Phiên Nakama sắp/đã hết hạn cho user={candidate.UserId}, đang tự làm mới bằng RefreshToken...");
                ISession refreshed = await _client.SessionRefreshAsync(candidate);
                if (refreshed != null && !string.IsNullOrWhiteSpace(refreshed.AuthToken))
                {
                    _session = refreshed;
                    Debug.Log($"[NakamaManager] Đã làm mới phiên Nakama thành công cho user={refreshed.UserId}.");
                    return refreshed;
                }
            }
            catch (Exception ex)
            {
                LastErrorMessage = $"Làm mới Nakama session thất bại ({ex.GetType().Name}): {ex.Message}";
                Debug.LogError($"[NakamaManager] {LastErrorMessage}\n{ex.StackTrace}");
                return null;
            }
        }

        LastErrorMessage = "Phiên Nakama đã hết hạn và không thể làm mới (RefreshToken không hợp lệ hoặc đã hết hạn). Vui lòng đăng nhập lại.";
        Debug.LogError($"[NakamaManager] {LastErrorMessage}");
        return null;
    }

    /// <summary>Khôi phục Nakama ISession từ cặp nakamaToken/nakamaRefreshToken do GameBackend cấp rồi mở WebSocket kết nối.</summary>
    public async Task<bool> ConnectWithBackendTokensAsync(string nakamaToken, string nakamaRefreshToken = "")
    {
        if (string.IsNullOrWhiteSpace(nakamaToken))
        {
            LastErrorMessage = "Thiếu nakamaToken để kết nối Nakama.";
            RaiseErrorOnMainThread(LastErrorMessage);
            return false;
        }

        ISession restored;
        try
        {
            restored = Nakama.Session.Restore(nakamaToken, nakamaRefreshToken ?? string.Empty);
        }
        catch (Exception ex)
        {
            LastErrorMessage = $"Parse NakamaToken thất bại ({ex.GetType().Name}): {ex.Message}";
            Debug.LogError($"[NakamaManager] {LastErrorMessage}\n{ex.StackTrace}");
            RaiseErrorOnMainThread(LastErrorMessage);
            return false;
        }

        return await ConnectWithSessionAsync(restored);
    }

    /// <summary>Mở kết nối WebSocket (ws/wss) duy nhất tới Nakama Server bằng ISession hợp lệ và đăng ký các sự kiện socket.</summary>
    public async Task<bool> ConnectWithSessionAsync(ISession session)
    {
        if (session == null)
        {
            LastErrorMessage = "ISession Nakama không hợp lệ.";
            RaiseErrorOnMainThread(LastErrorMessage);
            return false;
        }

        if (_isConnecting)
        {
            Debug.LogWarning("[NakamaManager] Đang trong quá trình kết nối Nakama, bỏ qua lời gọi Connect chồng chéo.");
            return IsConnected;
        }

        _isConnecting = true;
        try
        {
            ISession validSession = await EnsureValidSessionAsync(session);
            if (validSession == null)
            {
                RaiseErrorOnMainThread(LastErrorMessage);
                return false;
            }

            if (IsConnected &&
                string.Equals(_session.UserId, validSession.UserId, StringComparison.Ordinal) &&
                !_session.HasExpired(DateTime.UtcNow.AddSeconds(30)))
            {
                Debug.Log($"[NakamaManager] Tái sử dụng Socket đang mở tới {EndpointSummary} (user={_session.UserId}).");
                return true;
            }

            _intentionalDisconnect = true;
            await DisconnectAsync();
            _intentionalDisconnect = false;

            _session = validSession;
            _client ??= new Client(scheme, host, port, serverKey, UnityWebRequestAdapter.Instance);
            _socket = _client.NewSocket(useMainThread: false);
            RegisterSocketCallbacks(_socket);

            Debug.Log($"[NakamaManager] Đang kết nối Socket tới {EndpointSummary} (user={_session.UserId}, hasToken={!string.IsNullOrEmpty(_session.AuthToken)})...");
            await _socket.ConnectAsync(_session, appearOnline: true);
            LastErrorMessage = string.Empty;
            Debug.Log($"[NakamaManager] Kết nối Socket thành công tới {EndpointSummary} (user={_session.UserId}).");
            return true;
        }
        catch (Exception ex)
        {
            _intentionalDisconnect = false;
            string inner = ex.InnerException != null ? $" | Inner: {ex.InnerException.GetType().Name}: {ex.InnerException.Message}" : string.Empty;
            LastErrorMessage = $"Kết nối Nakama ({EndpointSummary}) thất bại ({ex.GetType().Name}): {ex.Message}{inner}";
            Debug.LogError($"[NakamaManager] {LastErrorMessage}\n{ex.StackTrace}");
            RaiseErrorOnMainThread(LastErrorMessage);
            CleanupSocketSync();
            return false;
        }
        finally
        {
            _isConnecting = false;
        }
    }

    /// <summary>Gọi RPC get_loadout trên Nakama để tải cấu hình trang bị/vũ khí mặc định của người chơi.</summary>
    public async Task<string> GetPlayerLoadoutJsonAsync()
    {
        if (_client == null || _session == null)
        {
            RaiseErrorOnMainThread("Chưa có phiên Nakama để lấy loadout.");
            return string.Empty;
        }

        var rpcResult = await _client.RpcAsync(_session, getLoadoutRpcId, "{}");
        LastLoadoutJson = rpcResult != null ? (rpcResult.Payload ?? string.Empty) : string.Empty;
        return LastLoadoutJson;
    }

    /// <summary>
    /// Gọi RPC find_or_create_fps_match (có giới hạn timeout &amp; cooldown chống spam) để tìm hoặc tạo phòng theo mode (1v1/2v2),
    /// map và sức chứa minPlayers/maxPlayers, sau đó tham gia trực tiếp vào phòng qua WebSocket JoinMatchAsync.
    /// </summary>
    public async Task<IMatch> FindAndJoinMatchAsync(string mode = "1v1", string mapName = "Random", int minPlayers = 2, int maxPlayers = 0)
    {
        if (_isJoiningMatch)
        {
            Debug.LogWarning("[NakamaManager] Đang tìm/vào trận, bỏ qua yêu cầu FindAndJoinMatchAsync trùng lặp.");
            return _currentMatch;
        }

        float cooldownLeft = FindMatchCooldownRemaining;
        if (cooldownLeft > 0f)
        {
            LastErrorMessage = $"Bạn thao tác quá nhanh, vui lòng đợi {Mathf.CeilToInt(cooldownLeft)}s trước khi tìm trận lại.";
            Debug.LogWarning($"[NakamaManager] {LastErrorMessage}");
            RaiseErrorOnMainThread(LastErrorMessage);
            return null;
        }

        _nextAllowedFindMatchTime = Time.realtimeSinceStartup + Mathf.Max(0.5f, findMatchCooldownSeconds);
        float timeoutSec = Mathf.Max(3f, findMatchRequestTimeoutSeconds);

        _isJoiningMatch = true;
        try
        {
            if (_session != null && _session.HasExpired(DateTime.UtcNow.AddSeconds(30)))
            {
                _session = await EnsureValidSessionAsync(_session);
            }

            if (_client == null || _session == null || _socket == null || !_socket.IsConnected)
            {
                string diag = $"Socket Nakama chưa kết nối (Endpoint={EndpointSummary}, HasClient={_client != null}, HasSession={_session != null}, IsConnected={_socket != null && _socket.IsConnected}, LastError={LastErrorMessage}).";
                LastErrorMessage = diag;
                Debug.LogWarning($"[NakamaManager] {diag}");
                RaiseErrorOnMainThread(diag);
                return null;
            }

            string requestedMode = string.IsNullOrWhiteSpace(mode) ? "1v1" : mode.Trim();
            string requestedMap = string.IsNullOrWhiteSpace(mapName) ? "Random" : mapName.Trim();
            int defaultMaxForMode = string.Equals(requestedMode, "2v2", StringComparison.OrdinalIgnoreCase)
                ? 4
                : (string.Equals(requestedMode, "1v1", StringComparison.OrdinalIgnoreCase) ? 2 : 16);
            int clampedMax = Mathf.Clamp(maxPlayers > 0 ? maxPlayers : defaultMaxForMode, 2, 16);
            int clampedMin = Mathf.Clamp(minPlayers, 1, clampedMax);
            var requestPayload = JsonUtility.ToJson(new FindMatchRpcRequest
            {
                mode = requestedMode,
                gameMode = requestedMode,
                mapName = requestedMap,
                minPlayers = clampedMin,
                maxPlayers = clampedMax
            });

            IApiRpc rpcResult;
            try
            {
                rpcResult = await WithTimeoutAsync(
                    _client.RpcAsync(_session, findMatchRpcId, requestPayload),
                    timeoutSec,
                    "RPC tìm trận");
            }
            catch (ApiResponseException ex) when (
                !string.IsNullOrWhiteSpace(fallbackFindMatchRpcId) &&
                fallbackFindMatchRpcId != findMatchRpcId &&
                ex.StatusCode == 404)
            {
                Debug.LogWarning($"[NakamaManager] Không thấy RPC '{findMatchRpcId}', thử fallback '{fallbackFindMatchRpcId}'.");
                rpcResult = await WithTimeoutAsync(
                    _client.RpcAsync(_session, fallbackFindMatchRpcId, requestPayload),
                    timeoutSec,
                    "RPC tìm trận (fallback)");
            }

            if (rpcResult == null || string.IsNullOrWhiteSpace(rpcResult.Payload))
            {
                LastErrorMessage = "Không nhận được matchId từ RPC tìm trận.";
                RaiseErrorOnMainThread(LastErrorMessage);
                return null;
            }

            var parsed = JsonUtility.FromJson<FindMatchRpcResponse>(rpcResult.Payload);
            if (parsed == null || string.IsNullOrWhiteSpace(parsed.matchId))
            {
                LastErrorMessage = $"Payload tìm trận thiếu matchId: {rpcResult.Payload}";
                RaiseErrorOnMainThread(LastErrorMessage);
                return null;
            }

            if (_currentMatch != null)
            {
                await LeaveMatchAsync();
            }

            _currentMatch = await WithTimeoutAsync(
                _socket.JoinMatchAsync(parsed.matchId),
                timeoutSec,
                "JoinMatch");
            var joinedMatch = _currentMatch;
            CurrentMatchMode = !string.IsNullOrWhiteSpace(parsed.mode)
                ? parsed.mode.Trim()
                : (!string.IsNullOrWhiteSpace(parsed.gameMode) ? parsed.gameMode.Trim() : requestedMode);
            CurrentMatchMapName = !string.IsNullOrWhiteSpace(parsed.mapName)
                ? parsed.mapName.Trim()
                : (string.Equals(requestedMap, "Random", StringComparison.OrdinalIgnoreCase) ? "Map1" : requestedMap);
            Debug.Log($"[NakamaManager] Đã vào trận matchId={joinedMatch?.Id}, mode={CurrentMatchMode}, map={CurrentMatchMapName}.");
            EnqueueOnMainThread(() => OnMatchJoined?.Invoke(joinedMatch));
            return joinedMatch;
        }
        catch (TimeoutException tex)
        {
            LastErrorMessage = tex.Message;
            Debug.LogWarning($"[NakamaManager] {LastErrorMessage}");
            RaiseErrorOnMainThread(LastErrorMessage);
            return null;
        }
        catch (Exception ex)
        {
            string inner = ex.InnerException != null ? $" | Inner: {ex.InnerException.GetType().Name}: {ex.InnerException.Message}" : string.Empty;
            LastErrorMessage = $"Tìm/vào trận thất bại ({ex.GetType().Name}): {ex.Message}{inner}";
            Debug.LogError($"[NakamaManager] {LastErrorMessage}\n{ex.StackTrace}");
            RaiseErrorOnMainThread(LastErrorMessage);
            return null;
        }
        finally
        {
            _isJoiningMatch = false;
        }
    }

    /// <summary>Bọc bất kỳ tác vụ mạng bất đồng bộ nào với giới hạn thời gian chờ (TimeoutException) để tránh treo UI.</summary>
    private static async Task<T> WithTimeoutAsync<T>(Task<T> task, float timeoutSeconds, string stageName)
    {
        int timeoutMs = Mathf.Max(1000, Mathf.RoundToInt(timeoutSeconds * 1000f));
        Task delayTask = Task.Delay(timeoutMs);
        Task completed = await Task.WhenAny(task, delayTask);
        if (completed != task)
        {
            throw new TimeoutException($"Quá thời gian chờ {stageName} ({timeoutSeconds:0}s). Server đang bận hoặc mất mạng.");
        }
        return await task;
    }

    /// <summary>Mã hóa chuỗi JSON sang UTF-8 và gửi lên phòng Nakama hiện tại theo OpCode (1..10).</summary>
    public Task SendMatchDataAsync(long opCode, string json)
    {
        if (string.IsNullOrEmpty(json))
            return Task.CompletedTask;

        var bytes = Encoding.UTF8.GetBytes(json);
        return SendMatchDataAsync(opCode, bytes);
    }

    /// <summary>Gửi mảng byte payload trực tiếp lên phòng đấu Nakama hiện tại thông qua WebSocket SendMatchStateAsync.</summary>
    public async Task SendMatchDataAsync(long opCode, byte[] payloadBytes)
    {
        if (!IsInMatch || payloadBytes == null || payloadBytes.Length == 0)
            return;

        await _socket.SendMatchStateAsync(_currentMatch.Id, opCode, payloadBytes);
    }

    /// <summary>Rời phòng đấu Nakama hiện tại và xóa bộ đệm trạng thái (CurrentMatchMapName, LastStateSyncJson).</summary>
    public async Task LeaveMatchAsync()
    {
        if (_socket != null && _socket.IsConnected && _currentMatch != null)
        {
            try
            {
                await _socket.LeaveMatchAsync(_currentMatch.Id);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[NakamaManager] Lỗi khi rời trận: {ex.Message}");
            }
        }

        _currentMatch = null;
        CurrentMatchMode = string.Empty;
        CurrentMatchMapName = string.Empty;
        LastStateSyncJson = string.Empty;
    }

    /// <summary>Đóng kết nối WebSocket có chủ đích (khi đăng xuất/tái kết nối) và dọn toàn bộ callback, session, cache.</summary>
    public async Task DisconnectAsync()
    {
        _intentionalDisconnect = true;
        try
        {
            await LeaveMatchAsync();

            if (_socket != null)
            {
                UnregisterSocketCallbacks(_socket);
                try
                {
                    if (_socket.IsConnected)
                        await _socket.CloseAsync();
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[NakamaManager] Lỗi khi đóng socket: {ex.GetType().Name}: {ex.Message}");
                }

                _socket = null;
            }

            _session = null;
            LastLoadoutJson = string.Empty;
            LastStateSyncJson = string.Empty;
        }
        finally
        {
            _intentionalDisconnect = false;
        }
    }

    private void RegisterSocketCallbacks(ISocket socket)
    {
        socket.Connected += HandleSocketConnected;
        socket.Closed += HandleSocketClosed;
        socket.ReceivedError += HandleSocketError;
        socket.ReceivedMatchPresence += HandleMatchPresence;
        socket.ReceivedMatchState += HandleMatchState;
    }

    private void UnregisterSocketCallbacks(ISocket socket)
    {
        socket.Connected -= HandleSocketConnected;
        socket.Closed -= HandleSocketClosed;
        socket.ReceivedError -= HandleSocketError;
        socket.ReceivedMatchPresence -= HandleMatchPresence;
        socket.ReceivedMatchState -= HandleMatchState;
    }

    private void HandleSocketConnected()
    {
        EnqueueOnMainThread(() => Debug.Log($"[NakamaManager] Socket Nakama đã kết nối ({EndpointSummary})."));
    }

    private void HandleSocketClosed(string reason)
    {
        if (_intentionalDisconnect)
        {
            EnqueueOnMainThread(() => Debug.Log("[NakamaManager] Đóng Socket Nakama cũ để tái kết nối."));
            return;
        }

        string capturedLastError = LastErrorMessage;
        string prevMatchId = _currentMatch != null ? _currentMatch.Id : string.Empty;
        bool hasToken = _session != null && !string.IsNullOrWhiteSpace(_session.AuthToken);
        bool isExpired = _session != null && _session.IsExpired;

        string detailedReason = !string.IsNullOrWhiteSpace(reason)
            ? reason.Trim()
            : (!string.IsNullOrWhiteSpace(capturedLastError)
                ? capturedLastError
                : $"Server/mạng đã đóng WebSocket (không có close-reason) | Endpoint={EndpointSummary} | MatchId={prevMatchId} | HasToken={hasToken} | SessionExpired={isExpired}");

        EnqueueOnMainThread(() =>
        {
            Debug.LogWarning($"[NakamaManager] Socket Nakama đã đóng: {detailedReason} (Endpoint={EndpointSummary}, MatchId={prevMatchId}, HasToken={hasToken}, IsConnected={IsConnected})");
            _currentMatch = null;
            LastStateSyncJson = string.Empty;
            OnSocketClosed?.Invoke(detailedReason);
        });
    }

    private void HandleSocketError(Exception ex)
    {
        string inner = ex != null && ex.InnerException != null
            ? $" | Inner: {ex.InnerException.GetType().Name}: {ex.InnerException.Message}"
            : string.Empty;
        string msg = ex != null
            ? $"{ex.GetType().Name}: {ex.Message}{inner}"
            : "Unknown Nakama socket error";
        string stack = ex != null ? (ex.StackTrace ?? string.Empty) : string.Empty;

        EnqueueOnMainThread(() =>
        {
            LastErrorMessage = msg;
            Debug.LogError($"[NakamaManager] Lỗi Socket Nakama ({EndpointSummary}, MatchId={CurrentMatchId}): {msg}\n{stack}");
            OnError?.Invoke(msg);
        });
    }

    private void HandleMatchPresence(IMatchPresenceEvent presenceEvent)
    {
        if (presenceEvent == null)
            return;

        EnqueueOnMainThread(() => OnMatchPresenceReceived?.Invoke(presenceEvent));
    }

    /// <summary>Nhận gói OP_STATE_SYNC / OpCode từ background thread của Nakama Socket và đẩy về Unity Main Thread an toàn.</summary>
    private void HandleMatchState(IMatchState matchState)
    {
        if (matchState == null)
            return;

        if (matchState.OpCode == OP_STATE_SYNC && matchState.State != null && matchState.State.Length > 0)
        {
            string cachedSync = Encoding.UTF8.GetString(matchState.State);
            EnqueueOnMainThread(() =>
            {
                LastStateSyncJson = cachedSync;
                OnMatchStateReceived?.Invoke(matchState);
            });
            return;
        }

        EnqueueOnMainThread(() => OnMatchStateReceived?.Invoke(matchState));
    }

    /// <summary>Đưa hành động callback từ luồng mạng vào hàng đợi ConcurrentQueue để thực thi trong Update() trên Main Thread.</summary>
    private void EnqueueOnMainThread(Action action)
    {
        if (action == null)
            return;

        if (_lifetimeCts == null || _lifetimeCts.IsCancellationRequested)
            return;

        _mainThreadQueue.Enqueue(action);
    }

    /// <summary>Rút và thực thi toàn bộ callback mạng đang chờ trong hàng đợi ở mỗi khung hình trên Unity Main Thread.</summary>
    private void DrainMainThreadQueue()
    {
        while (_mainThreadQueue.TryDequeue(out var action))
        {
            try
            {
                action?.Invoke();
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
            }
        }
    }

    private void RaiseErrorOnMainThread(string message)
    {
        EnqueueOnMainThread(() => OnError?.Invoke(message));
    }

    private void CleanupSocketSync()
    {
        if (_socket != null)
        {
            UnregisterSocketCallbacks(_socket);
            if (_socket.IsConnected)
                _ = _socket.CloseAsync();
            _socket = null;
        }

        _currentMatch = null;
        _session = null;
        LastStateSyncJson = string.Empty;
    }

    [Serializable]
    private sealed class FindMatchRpcRequest
    {
        public string mode;
        public string gameMode;
        public string mapName;
        public int minPlayers;
        public int maxPlayers;
    }

    [Serializable]
    private sealed class FindMatchRpcResponse
    {
        public string matchId;
        public string mode;
        public string gameMode;
        public string mapName;
    }
}
