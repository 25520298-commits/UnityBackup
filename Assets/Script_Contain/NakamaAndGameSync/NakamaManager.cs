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

    [Header("Cấu hình kết nối Nakama")]
    [SerializeField] private string scheme = "http";
    [SerializeField] private string host = "127.0.0.1";
    [SerializeField] private int port = 7350;
    [SerializeField] private string serverKey = "meowsieubeotentuyenutit";

    [Header("RPC IDs")]
    [SerializeField] private string getLoadoutRpcId = "get_loadout";
    [SerializeField] private string findMatchRpcId = "find_or_create_fps_match";
    [SerializeField] private string fallbackFindMatchRpcId = "find_or_create_match";

    private readonly ConcurrentQueue<Action> _mainThreadQueue = new ConcurrentQueue<Action>();
    private CancellationTokenSource _lifetimeCts;

    private IClient _client;
    private ISession _session;
    private ISocket _socket;
    private IMatch _currentMatch;
    private bool _isConnecting;

    public bool IsConnected => _socket != null && _socket.IsConnected && _session != null;
    public bool IsInMatch => IsConnected && _currentMatch != null;
    public string LocalUserId => _session != null ? _session.UserId : string.Empty;
    public string CurrentMatchId => _currentMatch != null ? _currentMatch.Id : string.Empty;
    public IMatch CurrentMatch => _currentMatch;
    public ISession Session => _session;
    public string LastLoadoutJson { get; private set; } = string.Empty;

    public event Action<IMatchState> OnMatchStateReceived;
    public event Action<IMatchPresenceEvent> OnMatchPresenceReceived;
    public event Action<IMatch> OnMatchJoined;
    public event Action<string> OnSocketClosed;
    public event Action<string> OnError;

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

    public async Task<bool> ConnectWithBackendTokensAsync(string nakamaToken, string nakamaRefreshToken = "")
    {
        if (string.IsNullOrWhiteSpace(nakamaToken))
        {
            RaiseErrorOnMainThread("Thiếu nakamaToken để kết nối Nakama.");
            return false;
        }

        var restored = Nakama.Session.Restore(nakamaToken, nakamaRefreshToken ?? string.Empty);
        return await ConnectWithSessionAsync(restored);
    }

    public async Task<bool> ConnectWithSessionAsync(ISession session)
    {
        if (session == null)
        {
            RaiseErrorOnMainThread("ISession Nakama không hợp lệ.");
            return false;
        }

        if (_isConnecting)
        {
            Debug.LogWarning("[NakamaManager] Đang trong quá trình kết nối Nakama.");
            return false;
        }

        _isConnecting = true;
        try
        {
            await DisconnectAsync();

            _session = session;
            _client ??= new Client(scheme, host, port, serverKey, UnityWebRequestAdapter.Instance);
            _socket = _client.NewSocket(useMainThread: false);
            RegisterSocketCallbacks(_socket);

            await _socket.ConnectAsync(_session, appearOnline: true);
            return true;
        }
        catch (Exception ex)
        {
            Debug.LogError($"[NakamaManager] Kết nối Nakama thất bại: {ex}");
            RaiseErrorOnMainThread($"Lỗi kết nối Nakama: {ex.Message}");
            CleanupSocketSync();
            return false;
        }
        finally
        {
            _isConnecting = false;
        }
    }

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

    public async Task<IMatch> FindAndJoinMatchAsync(string mode = "deathmatch", string mapName = "Map1")
    {
        if (_client == null || _session == null || _socket == null || !_socket.IsConnected)
        {
            RaiseErrorOnMainThread("Socket Nakama chưa kết nối.");
            return null;
        }

        var requestPayload = JsonUtility.ToJson(new FindMatchRpcRequest
        {
            mode = string.IsNullOrWhiteSpace(mode) ? "deathmatch" : mode.Trim(),
            gameMode = string.IsNullOrWhiteSpace(mode) ? "deathmatch" : mode.Trim(),
            mapName = string.IsNullOrWhiteSpace(mapName) ? "Map1" : mapName.Trim()
        });

        IApiRpc rpcResult;
        try
        {
            rpcResult = await _client.RpcAsync(_session, findMatchRpcId, requestPayload);
        }
        catch (ApiResponseException ex) when (
            !string.IsNullOrWhiteSpace(fallbackFindMatchRpcId) &&
            fallbackFindMatchRpcId != findMatchRpcId &&
            ex.StatusCode == 404)
        {
            Debug.LogWarning($"[NakamaManager] Không thấy RPC '{findMatchRpcId}', thử fallback '{fallbackFindMatchRpcId}'.");
            rpcResult = await _client.RpcAsync(_session, fallbackFindMatchRpcId, requestPayload);
        }

        if (rpcResult == null || string.IsNullOrWhiteSpace(rpcResult.Payload))
        {
            RaiseErrorOnMainThread("Không nhận được matchId từ RPC tìm trận.");
            return null;
        }

        var parsed = JsonUtility.FromJson<FindMatchRpcResponse>(rpcResult.Payload);
        if (parsed == null || string.IsNullOrWhiteSpace(parsed.matchId))
        {
            RaiseErrorOnMainThread("Payload tìm trận thiếu matchId.");
            return null;
        }

        if (_currentMatch != null)
        {
            await LeaveMatchAsync();
        }

        _currentMatch = await _socket.JoinMatchAsync(parsed.matchId);
        var joinedMatch = _currentMatch;
        EnqueueOnMainThread(() => OnMatchJoined?.Invoke(joinedMatch));
        return joinedMatch;
    }

    public Task SendMatchDataAsync(long opCode, string json)
    {
        if (string.IsNullOrEmpty(json))
            return Task.CompletedTask;

        var bytes = Encoding.UTF8.GetBytes(json);
        return SendMatchDataAsync(opCode, bytes);
    }

    public async Task SendMatchDataAsync(long opCode, byte[] payloadBytes)
    {
        if (!IsInMatch || payloadBytes == null || payloadBytes.Length == 0)
            return;

        await _socket.SendMatchStateAsync(_currentMatch.Id, opCode, payloadBytes);
    }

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
    }

    public async Task DisconnectAsync()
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
                Debug.LogWarning($"[NakamaManager] Lỗi khi đóng socket: {ex.Message}");
            }

            _socket = null;
        }

        _session = null;
        LastLoadoutJson = string.Empty;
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
        EnqueueOnMainThread(() => Debug.Log("[NakamaManager] Socket Nakama đã kết nối."));
    }

    private void HandleSocketClosed(string reason)
    {
        EnqueueOnMainThread(() =>
        {
            Debug.LogWarning($"[NakamaManager] Socket Nakama đã đóng: {reason}");
            _currentMatch = null;
            OnSocketClosed?.Invoke(reason);
        });
    }

    private void HandleSocketError(Exception ex)
    {
        EnqueueOnMainThread(() =>
        {
            var msg = ex != null ? ex.Message : "Unknown Nakama socket error";
            Debug.LogError($"[NakamaManager] Lỗi Socket Nakama: {msg}");
            OnError?.Invoke(msg);
        });
    }

    private void HandleMatchPresence(IMatchPresenceEvent presenceEvent)
    {
        if (presenceEvent == null)
            return;

        EnqueueOnMainThread(() => OnMatchPresenceReceived?.Invoke(presenceEvent));
    }

    private void HandleMatchState(IMatchState matchState)
    {
        if (matchState == null)
            return;

        EnqueueOnMainThread(() => OnMatchStateReceived?.Invoke(matchState));
    }

    private void EnqueueOnMainThread(Action action)
    {
        if (action == null)
            return;

        if (_lifetimeCts == null || _lifetimeCts.IsCancellationRequested)
            return;

        _mainThreadQueue.Enqueue(action);
    }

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
    }

    [Serializable]
    private sealed class FindMatchRpcRequest
    {
        public string mode;
        public string gameMode;
        public string mapName;
    }

    [Serializable]
    private sealed class FindMatchRpcResponse
    {
        public string matchId;
    }
}
