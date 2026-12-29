using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nakama;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace GameClient.Networking
{
    /// <summary>
    /// Cầu nối vòng lặp trận PvP trên Scene Map1:
    /// tự FindAndJoinMatchAsync("deathmatch", "Map1") và xử lý đầy đủ 5 OpCode
    /// (OP_STATE_SYNC, OP_DAMAGE, OP_RESPAWN, OP_ENDED, OP_SHOOT).
    /// </summary>
    public class MatchGameplayBridge : MonoBehaviour
    {
        public static MatchGameplayBridge ActiveInstance { get; private set; }

        [Header("Match Settings")]
        [SerializeField] private string gameMode = "1v1";
        [SerializeField] private string mapName = "Map1";
        [SerializeField] private string mainMenuSceneName = "MainMenuUI";
        [SerializeField] private bool autoJoinOnStart = true;

        [Header("Scene References")]
        [SerializeField] private NakamaMatchSync matchSync;
        [SerializeField] private GetHit localPlayerGetHit;
        [SerializeField] private Controller localPlayerController;
        [SerializeField] private Shooting localPlayerShooting;
        [SerializeField] private GameObject bulletVisualPrefab;

        [Header("HUD")]
        [SerializeField] private bool useLegacyOnGui = false;

        private readonly List<StatePlayerDto> _scoreboardPlayers = new List<StatePlayerDto>();
        private readonly Dictionary<string, string> _knownUsernames = new Dictionary<string, string>();
        private readonly List<KillFeedEntry> _killFeed = new List<KillFeedEntry>();

        private EndedScoreRowDto[] _finalScoreboard;
        private MmrResultDto[] _finalMmrResults;
        private string _winnerUserId = string.Empty;
        private string _winningTeam = string.Empty;
        private string _endReason = string.Empty;
        private bool _isTeamMode;
        private string _localTeam = "Solo";
        private int _redRoundWins;
        private int _blueRoundWins;
        private string _currentPhase = "Connecting";
        private string _previousPhase = string.Empty;
        private string _statusMessage = "Đang kết nối tới máy chủ trận đấu...";
        private int _minPlayers = 2;
        private int _maxPlayers = 16;
        private int _currentRound = 1;
        private int _roundsToWin = 5;
        private int _ticksRemaining;
        private int _countdownTicks;
        private float _remainingSeconds;
        private float _countdownSeconds;
        private float _roundEndSeconds;
        private float _localRespawnRemaining;
        private bool _buyWindowOpen = true;
        private string _lastRoundWinnerName = string.Empty;
        private string _lastRoundReason = string.Empty;
        private int _localMoney = 1000;
        private int _localArmor = 0;
        private int _localMaxArmor = 50;
        private int _localRoundWins = 0;
        private int _localWinStreak = 0;
        private int _localLossStreak = 0;
        private int _localLastRoundReward = 0;
        private string _localLastRewardReason = string.Empty;
        private string _localEquippedWeapon = "fn_five_seven";
        private string[] _localOwnedWeapons = new[] { "fn_five_seven" };
        private bool _hasReceivedStateSync;
        private bool _hasInitialSpawnApplied;
        private bool _matchEnded;
        private bool _mmrSynced;
        private bool _isLeavingMatch;
        private bool _isSubscribed;
        private bool _isJoiningOrConnecting;
        private bool _hasModernHud;
        private Unity.Cinemachine.CinemachineCamera _vcam;
        private Transform _originalCameraTarget;
        private RemotePlayerIdentity _spectateTarget;
        private SweetPotatoVisualController _localVisualController;

        public event Action<int, int, bool> OnLocalPlayerDamaged;
        /// <summary>[T9] Người chơi local bị hạ: (attackerUserId, loại súng, headshot). Dùng cho DeathOverlayController.</summary>
        public event Action<string, string, bool> OnLocalPlayerKilledBy;
        /// <summary>[T11] Mình bắn trúng người khác, server đã xác nhận: (damage, headshot, killed, armorAbsorbed, tiền nhận).</summary>
        public event Action<int, bool, bool, int, int> OnLocalHitConfirmed;
        public event Action OnMatchEndedUpdated;
        public event Action OnKillFeedChanged;
        public event Action OnStateUpdated;
        public event Action OnEconomyUpdated;
        public event Action OnArmorBrokenLocal;

        public string CurrentPhase => _currentPhase;
        public string StatusMessage => _statusMessage;
        public float RemainingSeconds => _remainingSeconds;
        public float CountdownSeconds => _countdownSeconds;
        public float RoundEndSeconds => _roundEndSeconds;
        public string GameMode => gameMode;
        public bool IsTeamMode => _isTeamMode;
        public string LocalTeam => _localTeam;
        public int RedRoundWins => _redRoundWins;
        public int BlueRoundWins => _blueRoundWins;
        public string WinningTeam => _winningTeam;
        public string MapName => mapName;
        public int MinPlayers => _minPlayers;
        public int MaxPlayers => _maxPlayers;
        public int CurrentRound => _currentRound;
        public int RoundsToWin => _roundsToWin;
        public bool IsBuyWindowOpen => !_matchEnded && _buyWindowOpen;
        public string LastRoundWinnerName => _lastRoundWinnerName;
        public string LastRoundReason => _lastRoundReason;
        public int LocalMoney => _localMoney;
        public int LocalArmor => _localArmor;
        public int LocalMaxArmor => _localMaxArmor;
        public int LocalRoundWins => _localRoundWins;
        public int LocalWinStreak => _localWinStreak;
        public int LocalLossStreak => _localLossStreak;
        public int LocalLastRoundReward => _localLastRoundReward;
        public string LocalLastRewardReason => _localLastRewardReason;
        public string LocalEquippedWeaponId => _localEquippedWeapon;
        public string[] LocalOwnedWeapons => _localOwnedWeapons;
        public bool MatchEnded => _matchEnded;
        public bool MmrSynced => _mmrSynced;
        public string WinnerUserId => _winnerUserId;
        public string EndReason => _endReason;
        public string LocalUserId => matchSync != null ? matchSync.LocalUserId : string.Empty;
        public bool IsLocalPlayerDead => localPlayerGetHit != null && localPlayerGetHit.IsDead;
        public float RespawnCountdownSeconds => _localRespawnRemaining;
        public bool IsSpectating => _spectateTarget != null;
        public string SpectatingPlayerName => _spectateTarget != null ? _spectateTarget.Username : string.Empty;
        public IReadOnlyList<StatePlayerDto> ScoreboardPlayers => _scoreboardPlayers;
        /// <summary>[T9] Số round thắng cao nhất hiện tại (để báo MATCH POINT).</summary>
        public int MaxRoundWins
        {
            get
            {
                if (_isTeamMode)
                    return Mathf.Max(_redRoundWins, _blueRoundWins);
                int m = 0;
                for (int i = 0; i < _scoreboardPlayers.Count; i++)
                    if (_scoreboardPlayers[i] != null && _scoreboardPlayers[i].roundWins > m) m = _scoreboardPlayers[i].roundWins;
                return m;
            }
        }

        /// <summary>Kiểm tra tên chế độ chơi có thuộc nhóm đấu đội (2v2 hoặc TDM) để bật chia phe Red/Blue hay không.</summary>
        public static bool IsTeamModeName(string mode)
        {
            if (string.IsNullOrWhiteSpace(mode)) return false;
            return string.Equals(mode.Trim(), "2v2", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(mode.Trim(), "TDM", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Kiểm tra một người chơi khác (theo userId hoặc tên đội) có phải đồng đội với Local Player trong chế độ 2v2 hay không.</summary>
        public bool IsTeammate(string userId, string remoteTeam = null)
        {
            if (!_isTeamMode) return false;
            if (string.IsNullOrEmpty(_localTeam) || string.Equals(_localTeam, "Solo", StringComparison.OrdinalIgnoreCase))
                return false;

            string candidateTeam = remoteTeam;
            if (string.IsNullOrEmpty(candidateTeam) && !string.IsNullOrEmpty(userId))
            {
                for (int i = 0; i < _scoreboardPlayers.Count; i++)
                {
                    var p = _scoreboardPlayers[i];
                    if (p != null && string.Equals(p.userId, userId, StringComparison.Ordinal))
                    {
                        candidateTeam = p.team;
                        break;
                    }
                }
            }

            return !string.IsNullOrEmpty(candidateTeam) &&
                   string.Equals(candidateTeam, _localTeam, StringComparison.OrdinalIgnoreCase);
        }
        public EndedScoreRowDto[] FinalScoreboard => _finalScoreboard;
        public MmrResultDto[] FinalMmrResults => _finalMmrResults;
        public IReadOnlyList<KillFeedEntry> KillFeed => _killFeed;

        public int OnlinePlayerCount
        {
            get
            {
                int online = 0;
                for (int i = 0; i < _scoreboardPlayers.Count; i++)
                {
                    if (_scoreboardPlayers[i] != null && _scoreboardPlayers[i].isOnline)
                        online++;
                }
                return online;
            }
        }

        public string GetDisplayUsername(string userId, string fallback = null)
        {
            return ResolveUsername(userId, fallback);
        }

        private CanvasGroup _hitmarkerGroup;
        private Image _hitmarkerImage;
        private float _hitmarkerTimer;
        private const float HitmarkerDuration = 0.14f;

        private GUIStyle _pillStyle;
        private GUIStyle _headerStyle;
        private GUIStyle _rowStyle;
        private GUIStyle _bannerStyle;
        private Texture2D _solidDarkTex;

        private void Awake()
        {
            ActiveInstance = this;
            ResolveReferences();
            DisableLeftoverTrainingElements();
            if (localPlayerGetHit != null)
                localPlayerGetHit.serverControlledHealth = true;
            _hasModernHud = FindFirstObjectByType<MatchHUDController>(FindObjectsInactive.Include) != null;
        }

        private void OnEnable()
        {
            ResolveReferences();
            SubscribeEvents();
        }

        private async void Start()
        {
            ResolveReferences();
            SubscribeEvents();
            _hasModernHud = FindFirstObjectByType<MatchHUDController>(FindObjectsInactive.Include) != null;

            if (localPlayerGetHit != null)
                localPlayerGetHit.serverControlledHealth = true;

            if (autoJoinOnStart)
            {
                await EnsureConnectedAndJoinMatchAsync();
            }
        }

        private void Update()
        {
            // Đếm ngược đồng hồ trận đấu mượt giữa các lần nhận OP_STATE_SYNC
            if (!_matchEnded)
            {
                if (_currentPhase == "InProgress" && _remainingSeconds > 0f)
                {
                    _remainingSeconds = Mathf.Max(0f, _remainingSeconds - Time.deltaTime);
                    _ticksRemaining = Mathf.CeilToInt(_remainingSeconds * 20f);
                }
                else if ((_currentPhase == "Countdown" || _currentPhase == "BuyPhase") && _countdownSeconds > 0f)
                {
                    _countdownSeconds = Mathf.Max(0f, _countdownSeconds - Time.deltaTime);
                    _countdownTicks = Mathf.CeilToInt(_countdownSeconds * 20f);
                }
                else if (_currentPhase == "RoundEnd" && _roundEndSeconds > 0f)
                {
                    _roundEndSeconds = Mathf.Max(0f, _roundEndSeconds - Time.deltaTime);
                }

                if (_localRespawnRemaining > 0f)
                {
                    _localRespawnRemaining = Mathf.Max(0f, _localRespawnRemaining - Time.deltaTime);
                }
            }

            // Khóa bắn/di chuyển khi đang Waiting hoặc Countdown
            ApplyPhaseInputLock();
            UpdateSpectatorCamera();

            // Dọn kill feed quá hạn
            bool removedKillFeed = false;
            for (int i = _killFeed.Count - 1; i >= 0; i--)
            {
                if (Time.time >= _killFeed[i].expiresAt)
                {
                    _killFeed.RemoveAt(i);
                    removedKillFeed = true;
                }
            }
            if (removedKillFeed)
                OnKillFeedChanged?.Invoke();

            UpdateHitmarker();
        }

        private void OnDestroy()
        {
            RestoreSpectatorCamera();
            if (ActiveInstance == this)
                ActiveInstance = null;
            UnsubscribeEvents();
            if (_solidDarkTex != null)
            {
                Destroy(_solidDarkTex);
                _solidDarkTex = null;
            }
        }

        private void ResolveReferences()
        {
            if (matchSync == null)
                if (!TryGetComponent(out matchSync)) matchSync = FindFirstObjectByType<NakamaMatchSync>(); // tránh fake-null với ??

            if (localPlayerGetHit == null)
                localPlayerGetHit = FindFirstObjectByType<GetHit>();

            if (localPlayerController == null)
            {
                localPlayerController = localPlayerGetHit != null
                    ? localPlayerGetHit.GetComponent<Controller>()
                    : FindFirstObjectByType<Controller>();
            }

            if (localPlayerShooting == null)
            {
                localPlayerShooting = localPlayerGetHit != null
                    ? localPlayerGetHit.GetComponentInChildren<Shooting>(true)
                    : FindFirstObjectByType<Shooting>();
            }

            if (matchSync != null && localPlayerGetHit != null)
            {
                matchSync.SetLocalPlayerTransform(localPlayerGetHit.transform);
            }
        }

        private void SubscribeEvents()
        {
            if (_isSubscribed || matchSync == null)
                return;

            ResolveHitmarkerReferences();
            Bullet.OnBulletImpact += HandleBulletImpact;

            matchSync.OnMatchJoined += HandleMatchJoined;
            matchSync.OnMatchError += HandleMatchError;
            matchSync.OnSocketClosed += HandleSocketClosed;
            matchSync.OnOpponentJoined += HandleOpponentJoined;
            matchSync.OnOpponentLeft += HandleOpponentLeft;
            matchSync.OnStateSyncRawReceived += HandleStateSyncRaw;
            matchSync.OnDamageReceived += HandleDamageReceived;
            matchSync.OnRespawnReceived += HandleRespawnReceived;
            matchSync.OnShootReceived += HandleShootReceived;
            matchSync.OnMatchEndedRawReceived += HandleMatchEndedRaw;
            matchSync.OnBuyResultReceived += HandleBuyResultReceived;
            matchSync.OnEquipReceived += HandleEquipReceived;
            _isSubscribed = true;
        }

        private void UnsubscribeEvents()
        {
            if (!_isSubscribed)
                return;

            Bullet.OnBulletImpact -= HandleBulletImpact;

            if (matchSync == null)
            {
                _isSubscribed = false;
                return;
            }

            matchSync.OnMatchJoined -= HandleMatchJoined;
            matchSync.OnMatchError -= HandleMatchError;
            matchSync.OnSocketClosed -= HandleSocketClosed;
            matchSync.OnOpponentJoined -= HandleOpponentJoined;
            matchSync.OnOpponentLeft -= HandleOpponentLeft;
            matchSync.OnStateSyncRawReceived -= HandleStateSyncRaw;
            matchSync.OnDamageReceived -= HandleDamageReceived;
            matchSync.OnRespawnReceived -= HandleRespawnReceived;
            matchSync.OnShootReceived -= HandleShootReceived;
            matchSync.OnMatchEndedRawReceived -= HandleMatchEndedRaw;
            matchSync.OnBuyResultReceived -= HandleBuyResultReceived;
            matchSync.OnEquipReceived -= HandleEquipReceived;
            _isSubscribed = false;
        }

        private void ResolveHitmarkerReferences()
        {
            if (_hitmarkerGroup != null) return;
            GameObject hmObj = GameObject.Find("Hitmarker");
            if (hmObj == null) return;

            _hitmarkerGroup = hmObj.GetComponent<CanvasGroup>();
            _hitmarkerImage = hmObj.GetComponent<Image>();
            if (_hitmarkerGroup != null)
                _hitmarkerGroup.alpha = 0f;
        }

        private void HandleBulletImpact(Vector3 _, bool isTargetHit, bool isHeadshot)
        {
            if (!isTargetHit || _hitmarkerGroup == null) return;
            _hitmarkerTimer = HitmarkerDuration;
            if (_hitmarkerImage != null)
                _hitmarkerImage.color = isHeadshot ? new Color(1f, 0.878f, 0.278f, 1f) : new Color(1f, 0.96f, 0.94f, 1f);
            _hitmarkerGroup.alpha = 1f;
            _hitmarkerGroup.transform.localScale = Vector3.one * (isHeadshot ? 1.32f : 1.08f);
        }

        private void UpdateHitmarker()
        {
            if (_hitmarkerTimer <= 0f || _hitmarkerGroup == null) return;
            _hitmarkerTimer -= Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(_hitmarkerTimer / HitmarkerDuration);
            _hitmarkerGroup.alpha = t;
            _hitmarkerGroup.transform.localScale = Vector3.Lerp(Vector3.one * 0.92f, Vector3.one * 1.15f, t);
            if (_hitmarkerTimer <= 0f)
            {
                _hitmarkerGroup.alpha = 0f;
                _hitmarkerGroup.transform.localScale = Vector3.one;
            }
        }

        /// <summary>Đảm bảo đã kết nối WebSocket Nakama (tự tái kết nối bằng NakamaToken nếu cần) và tham gia đúng phòng PvP.</summary>
        public async Task EnsureConnectedAndJoinMatchAsync()
        {
            if (_isJoiningOrConnecting)
                return;

            _isJoiningOrConnecting = true;
            try
            {
                var manager = NakamaManager.EnsureInstance();

                if (manager.IsInMatch)
                {
                    if (!string.IsNullOrWhiteSpace(manager.LastStateSyncJson))
                    {
                        HandleStateSyncRaw(manager.LastStateSyncJson);
                    }
                    else
                    {
                        _currentPhase = "Waiting";
                        _statusMessage = GameLocalization.T(
                            $"Đã vào trận {manager.CurrentMatchId} — đang chờ đồng bộ trạng thái...",
                            $"Joined match {manager.CurrentMatchId} — waiting for state sync...");
                        ApplyPhaseInputLock();
                    }

                    var gm = FindFirstObjectByType<GameManager>();
                    if (gm == null || !gm.IsGameplayPaused)
                    {
                        Cursor.visible = false;
                        Cursor.lockState = CursorLockMode.Locked;
                    }
                    return;
                }

                if (!manager.IsConnected)
                {
                    if (AuthManager.Instance != null &&
                        AuthManager.Instance.IsLoggedIn &&
                        !string.IsNullOrEmpty(AuthManager.Instance.NakamaToken))
                    {
                        _currentPhase = "Connecting";
                        _statusMessage = GameLocalization.T(
                            $"Đang kết nối Socket Nakama ({manager.EndpointSummary})...",
                            $"Connecting to Nakama Socket ({manager.EndpointSummary})...");
                        bool connected = await manager.ConnectWithBackendTokensAsync(
                            AuthManager.Instance.NakamaToken,
                            AuthManager.Instance.NakamaRefreshToken);
                        if (!connected)
                        {
                            _currentPhase = "Error";
                            _statusMessage = string.IsNullOrWhiteSpace(manager.LastErrorMessage)
                                ? GameLocalization.T(
                                    $"Không thể kết nối tới Nakama Server ({manager.EndpointSummary}).",
                                    $"Failed to connect to Nakama Server ({manager.EndpointSummary}).")
                                : manager.LastErrorMessage;
                            return;
                        }
                    }
                    else
                    {
                        _currentPhase = "Offline";
                        _statusMessage = GameLocalization.T(
                            "Chưa có phiên đăng nhập Nakama (hãy đăng nhập từ LoginUI).",
                            "No active Nakama session (please sign in from LoginUI).");
                        Debug.LogWarning("[MatchGameplayBridge] Chưa có NakamaToken để kết nối.");
                        return;
                    }
                }

                _hasReceivedStateSync = false;
                string modeToJoin = !string.IsNullOrWhiteSpace(manager.CurrentMatchMode) ? manager.CurrentMatchMode : gameMode;
                int minReq = string.Equals(modeToJoin, "2v2", StringComparison.OrdinalIgnoreCase) ? 4 : 2;
                int maxReq = string.Equals(modeToJoin, "2v2", StringComparison.OrdinalIgnoreCase) ? 4 : 2;
                _statusMessage = GameLocalization.T(
                    $"Đang tìm trận {UITheme.ModeDisplayName(modeToJoin)} ({mapName})...",
                    $"Searching for {UITheme.ModeDisplayName(modeToJoin)} ({mapName})...");
                IMatch joined = await manager.FindAndJoinMatchAsync(modeToJoin, mapName, minReq, maxReq);
                if (joined == null)
                {
                    _currentPhase = "Error";
                    _statusMessage = string.IsNullOrWhiteSpace(manager.LastErrorMessage)
                        ? GameLocalization.T(
                            $"Tìm hoặc vào trận {gameMode}/{mapName} thất bại.",
                            $"Failed to find or join {gameMode}/{mapName}.")
                        : manager.LastErrorMessage;
                }
            }
            catch (Exception ex)
            {
                _currentPhase = "Error";
                _statusMessage = GameLocalization.T(
                    $"Lỗi kết nối trận ({ex.GetType().Name}): {ex.Message}",
                    $"Match connection error ({ex.GetType().Name}): {ex.Message}");
                Debug.LogError($"[MatchGameplayBridge] {_statusMessage}\n{ex.StackTrace}");
            }
            finally
            {
                _isJoiningOrConnecting = false;
            }
        }

        // ==================== XỬ LÝ 5 OPCODE TỪ SERVER ====================

        private void HandleMatchJoined(IMatch match)
        {
            _matchEnded = false;
            _mmrSynced = false;
            _finalMmrResults = null;
            // Không ghi đè ngược về "Joined" nếu gói OP_STATE_SYNC (InProgress/Countdown) đã về trước
            if (!_hasReceivedStateSync)
            {
                _currentPhase = "Joined";
                _statusMessage = match != null
                    ? GameLocalization.T($"Trận: {match.Id}", $"Match: {match.Id}")
                    : GameLocalization.T("Đã vào trận", "Joined match");
            }

            var gm = FindFirstObjectByType<GameManager>();
            if (gm == null || !gm.IsGameplayPaused)
            {
                Cursor.visible = false;
                Cursor.lockState = CursorLockMode.Locked;
            }

            OnStateUpdated?.Invoke();
        }

        private void HandleOpponentJoined(IUserPresence presence)
        {
            if (presence == null) return;
            if (!string.IsNullOrEmpty(presence.UserId) && !string.IsNullOrEmpty(presence.Username))
                _knownUsernames[presence.UserId] = presence.Username;
        }

        private void HandleOpponentLeft(IUserPresence presence)
        {
            if (presence == null) return;
            AddKillFeedText(GameLocalization.T(
                $"{ResolveUsername(presence.UserId, presence.Username)} đã rời trận",
                $"{ResolveUsername(presence.UserId, presence.Username)} left the match"));
        }

        private void HandleSocketClosed(string reason)
        {
            if (_isLeavingMatch) return;
            _currentPhase = "Disconnected";
            string fallback = NakamaManager.Instance != null && !string.IsNullOrWhiteSpace(NakamaManager.Instance.LastErrorMessage)
                ? NakamaManager.Instance.LastErrorMessage
                : GameLocalization.T("Kết nối WebSocket tới Nakama bị đóng.", "Nakama WebSocket connection closed.");
            _statusMessage = GameLocalization.T(
                $"Mất kết nối Nakama: {(string.IsNullOrWhiteSpace(reason) ? fallback : reason)}",
                $"Disconnected from Nakama: {(string.IsNullOrWhiteSpace(reason) ? fallback : reason)}");
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
            OnStateUpdated?.Invoke();
        }

        private void HandleMatchError(string err)
        {
            _statusMessage = string.IsNullOrWhiteSpace(err)
                ? GameLocalization.T("Lỗi mạng Nakama không xác định.", "Unknown Nakama network error.")
                : GameLocalization.T($"Lỗi mạng: {err}", $"Network error: {err}");
            Debug.LogWarning($"[MatchGameplayBridge] {_statusMessage}");
            OnStateUpdated?.Invoke();
        }

        /// <summary>Giải mã gói OP_STATE_SYNC từ Server: cập nhật phase, round, đồng hồ, tỷ số đội 2v2, kinh tế/giáp/súng và vị trí spawn.</summary>
        private void HandleStateSyncRaw(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return;

            var sync = JsonUtility.FromJson<StateSyncDto>(json);
            if (sync == null)
                return;

            _hasReceivedStateSync = true;
            _previousPhase = _currentPhase;
            int prevRound = _currentRound;
            _currentPhase = string.IsNullOrEmpty(sync.phase) ? _currentPhase : sync.phase;
            if (!string.IsNullOrEmpty(sync.gameMode)) gameMode = sync.gameMode;
            _isTeamMode = sync.isTeamMode || IsTeamModeName(gameMode);
            _redRoundWins = sync.redRoundWins > 0 || sync.teamScores == null ? sync.redRoundWins : sync.teamScores.Red;
            _blueRoundWins = sync.blueRoundWins > 0 || sync.teamScores == null ? sync.blueRoundWins : sync.teamScores.Blue;
            if (!string.IsNullOrEmpty(sync.mapName)) mapName = sync.mapName;
            if (sync.minPlayers > 0) _minPlayers = sync.minPlayers;
            if (sync.maxPlayers > 0) _maxPlayers = sync.maxPlayers;
            if (sync.currentRound > 0) _currentRound = sync.currentRound;
            if (sync.roundsToWin > 0) _roundsToWin = sync.roundsToWin;

            _ticksRemaining = sync.ticksRemaining;
            int rawBuyTicks = sync.buyTicks > 0 ? sync.buyTicks : sync.countdownTicks;
            _countdownTicks = rawBuyTicks;
            _remainingSeconds = Mathf.Max(0f, sync.ticksRemaining / 20f);
            _countdownSeconds = Mathf.Max(0f, rawBuyTicks / 20f);
            _roundEndSeconds = Mathf.Max(0f, sync.roundEndTicks / 20f);
            _buyWindowOpen = sync.buyWindowOpen || string.Equals(_currentPhase, "BuyPhase", StringComparison.OrdinalIgnoreCase);
            _lastRoundWinnerName = sync.lastRoundWinnerName ?? string.Empty;
            _lastRoundReason = sync.lastRoundReason ?? string.Empty;
            _statusMessage = string.Empty;

            bool transitionedToBuy =
                string.Equals(_currentPhase, "BuyPhase", StringComparison.Ordinal) &&
                (!string.Equals(_previousPhase, "BuyPhase", StringComparison.Ordinal) || _currentRound != prevRound);

            bool transitionedToInProgress =
                string.Equals(_currentPhase, "InProgress", StringComparison.Ordinal) &&
                (string.Equals(_previousPhase, "Countdown", StringComparison.Ordinal) ||
                 string.Equals(_previousPhase, "BuyPhase", StringComparison.Ordinal));

            if (transitionedToInProgress && BuyMenuController.IsBuyMenuOpen)
            {
                var buyMenu = FindFirstObjectByType<BuyMenuController>();
                if (buyMenu != null)
                    buyMenu.CloseBuyMenu();
            }

            _scoreboardPlayers.Clear();
            if (sync.players != null)
            {
                string localUid = matchSync != null ? matchSync.LocalUserId : string.Empty;
                for (int i = 0; i < sync.players.Length; i++)
                {
                    var p = sync.players[i];
                    if (p == null || string.IsNullOrEmpty(p.userId))
                        continue;

                    if (!string.IsNullOrEmpty(p.username))
                        _knownUsernames[p.userId] = p.username;

                    _scoreboardPlayers.Add(p);

                    bool isLocal = !string.IsNullOrEmpty(localUid) &&
                                   string.Equals(p.userId, localUid, StringComparison.Ordinal);

                    if (isLocal)
                    {
                        if (!string.IsNullOrEmpty(p.team))
                            _localTeam = p.team;
                        _localMoney = Mathf.Max(0, p.money);
                        _localArmor = Mathf.Max(0, p.armor);
                        if (p.maxArmor > 0) _localMaxArmor = p.maxArmor;
                        _localRoundWins = p.roundWins;
                        _localWinStreak = p.winStreak;
                        _localLossStreak = p.lossStreak;
                        _localLastRoundReward = p.lastRoundReward;
                        _localLastRewardReason = p.lastRewardReason ?? string.Empty;
                        if (!string.IsNullOrEmpty(p.equippedWeapon))
                            _localEquippedWeapon = p.equippedWeapon;
                        if (p.ownedWeapons != null && p.ownedWeapons.Length > 0)
                            _localOwnedWeapons = p.ownedWeapons;

                        SyncLocalEconomyAndLoadout();

                        if (_localVisualController == null && localPlayerGetHit != null)
                            _localVisualController = localPlayerGetHit.GetComponentInChildren<SweetPotatoVisualController>(true);
                        if (_localVisualController != null)
                            _localVisualController.SetTeamVisual(_localTeam, _isTeamMode);

                        if ((!_hasInitialSpawnApplied || transitionedToBuy) && p.pos != null && localPlayerGetHit != null && matchSync != null)
                        {
                            _hasInitialSpawnApplied = true;
                            matchSync.ResolveSpawnPose(
                                p.pos.spawnIndex,
                                p.team,
                                new Vector3(p.pos.x, p.pos.y, p.pos.z),
                                Quaternion.Euler(0f, p.pos.ry, 0f),
                                out Vector3 spawnPos,
                                out Quaternion spawnRot);
                            localPlayerGetHit.ApplyServerRespawn(spawnPos, spawnRot, p.hp > 0 ? p.hp : 100, _localArmor);
                        }
                        else if (localPlayerGetHit != null)
                        {
                            localPlayerGetHit.SetArmor(_localArmor, notifyBroken: false);
                            if (p.hp <= 0 && !localPlayerGetHit.IsDead)
                            {
                                localPlayerGetHit.ApplyServerHealthUpdate(0, true, localPlayerGetHit.transform.position, -localPlayerGetHit.transform.forward, false, _localArmor, false);
                            }
                            else if (localPlayerGetHit.healthBar != null)
                            {
                                localPlayerGetHit.healthBar.SetHealth(p.hp);
                            }
                        }
                    }
                    else
                    {
                        if (matchSync != null && matchSync.TryGetRemotePlayer(p.userId, out RemotePlayerIdentity remote))
                        {
                            remote.SyncStateFromServer(p.hp, p.username, p.team, p.armor, p.equippedWeapon);
                        }
                    }
                }

                // Đồng bộ lại OverheadHUD cho tất cả RemotePlayer sau khi biết chính xác _localTeam
                if (_isTeamMode && matchSync != null)
                {
                    for (int i = 0; i < _scoreboardPlayers.Count; i++)
                    {
                        var sp = _scoreboardPlayers[i];
                        if (sp != null && !string.Equals(sp.userId, localUid, StringComparison.Ordinal) &&
                            matchSync.TryGetRemotePlayer(sp.userId, out RemotePlayerIdentity rem))
                        {
                            rem.SyncStateFromServer(sp.hp, sp.username, sp.team, sp.armor);
                        }
                    }
                }

                SortScoreboardPlayers();
            }

            ApplyPhaseInputLock();
            OnEconomyUpdated?.Invoke();
            OnStateUpdated?.Invoke();
        }

        /// <summary>Đồng bộ số tiền, giáp và danh sách vũ khí sở hữu từ Server xuống WeaponInventory và thanh trạng thái HealthBar.</summary>
        private void SyncLocalEconomyAndLoadout()
        {
            if (localPlayerGetHit != null)
            {
                var inv = localPlayerGetHit.GetComponent<WeaponInventory>();
                if (inv != null)
                    inv.SyncFromServer(_localMoney, _localArmor, _localEquippedWeapon, _localOwnedWeapons);

                if (localPlayerGetHit.healthBar != null)
                {
                    localPlayerGetHit.healthBar.SetMoney(_localMoney);
                    localPlayerGetHit.healthBar.SetArmor(_localArmor, _localMaxArmor);
                }
            }
        }

        /// <summary>Chuyển tiếp yêu cầu mua súng hoặc giáp (OP_BUY) từ BuyMenuController lên NakamaMatchSync.</summary>
        public async Task RequestServerBuyAsync(string itemType, string itemId)
        {
            if (matchSync != null)
                await matchSync.SendBuyRequestAsync(itemType, itemId);
        }

        /// <summary>Nhận kết quả phản hồi mua đồ (OP_BUY) từ Server và cập nhật lại tiền, giáp, vũ khí đang cầm.</summary>
        private void HandleBuyResultReceived(NakamaMatchSync.BuyResponsePayload resp)
        {
            if (resp == null) return;

            _localMoney = Mathf.Max(0, resp.money);
            _localArmor = Mathf.Max(0, resp.armor);
            if (!string.IsNullOrEmpty(resp.equippedWeapon))
                _localEquippedWeapon = resp.equippedWeapon;
            if (resp.ownedWeapons != null && resp.ownedWeapons.Length > 0)
                _localOwnedWeapons = resp.ownedWeapons;

            SyncLocalEconomyAndLoadout();
            OnEconomyUpdated?.Invoke();
            OnStateUpdated?.Invoke();
        }

        /// <summary>Khóa hoặc mở quyền di chuyển và bắn súng của Local Player tương ứng theo giai đoạn trận đấu (Waiting/BuyPhase/InProgress/Ended).</summary>
        private void ApplyPhaseInputLock()
        {
            bool preMatchLocked = !_matchEnded &&
                (string.Equals(_currentPhase, "Waiting", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(_currentPhase, "Countdown", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(_currentPhase, "BuyPhase", StringComparison.OrdinalIgnoreCase));

            bool roundEndedLock = !_matchEnded &&
                string.Equals(_currentPhase, "RoundEnd", StringComparison.OrdinalIgnoreCase);

            if (_matchEnded || preMatchLocked)
            {
                if (localPlayerController != null && localPlayerController.enabled)
                {
                    localPlayerController.ResetMovementState();
                    localPlayerController.enabled = false;
                    if (localPlayerController.TryGetComponent<Rigidbody>(out var rb) && !rb.isKinematic)
                    {
                        rb.linearVelocity = Vector3.zero;
                        rb.angularVelocity = Vector3.zero;
                    }
                }

                if (localPlayerShooting != null)
                {
                    localPlayerShooting.CancelReload();
                    localPlayerShooting.canFire = false;
                    if (localPlayerShooting.enabled)
                        localPlayerShooting.enabled = false;
                }
                return;
            }

            bool isInProgressOrRoundEnd =
                string.Equals(_currentPhase, "InProgress", StringComparison.OrdinalIgnoreCase) || roundEndedLock;
            bool playerDead = localPlayerGetHit != null && localPlayerGetHit.IsDead;

            if (isInProgressOrRoundEnd && !playerDead)
            {
                if (localPlayerController != null && !localPlayerController.enabled)
                    localPlayerController.enabled = true;

                if (localPlayerShooting != null)
                {
                    if (!localPlayerShooting.enabled)
                        localPlayerShooting.enabled = true;

                    GameManager gm = FindFirstObjectByType<GameManager>();
                    bool menuOrRoundLock = roundEndedLock ||
                                           BuyMenuController.IsBuyMenuOpen ||
                                           InMatchChatController.IsChatOpen ||
                                           (gm != null && gm.IsGameplayPaused);
                    if (menuOrRoundLock)
                    {
                        localPlayerShooting.canFire = false;
                    }
                    else if (!localPlayerShooting.canFire && (localPlayerController == null || localPlayerController.enabled))
                    {
                        localPlayerShooting.canFire = true;
                    }
                }
            }
        }

        /// <summary>Tự động chuyển camera sang theo dõi đồng đội còn sống khi bị hạ ở chế độ 2v2, và trả về nhân vật khi sang round mới.</summary>
        private void UpdateSpectatorCamera()
        {
            bool shouldSpectate = !_matchEnded &&
                                  _isTeamMode &&
                                  IsLocalPlayerDead &&
                                  (string.Equals(_currentPhase, "InProgress", StringComparison.OrdinalIgnoreCase) ||
                                   string.Equals(_currentPhase, "RoundEnd", StringComparison.OrdinalIgnoreCase));

            if (!shouldSpectate)
            {
                if (_spectateTarget != null)
                    RestoreSpectatorCamera();
                return;
            }

            if (_spectateTarget != null && !_spectateTarget.IsDead && _spectateTarget.gameObject.activeInHierarchy)
                return;

            RemotePlayerIdentity[] remotes = FindObjectsByType<RemotePlayerIdentity>(FindObjectsSortMode.None);
            RemotePlayerIdentity nextTarget = null;
            for (int i = 0; i < remotes.Length; i++)
            {
                RemotePlayerIdentity r = remotes[i];
                if (r != null && !r.IsDead && r.gameObject.activeInHierarchy && IsTeammate(r.UserId, r.Team))
                {
                    nextTarget = r;
                    break;
                }
            }

            if (nextTarget == null)
            {
                if (_spectateTarget != null)
                    RestoreSpectatorCamera();
                return;
            }

            if (_vcam == null)
                _vcam = FindFirstObjectByType<Unity.Cinemachine.CinemachineCamera>(FindObjectsInactive.Include);
            if (_vcam == null)
                return;

            if (_originalCameraTarget == null)
                _originalCameraTarget = _vcam.Target.TrackingTarget;

            _spectateTarget = nextTarget;
            var camTarget = _vcam.Target;
            camTarget.TrackingTarget = nextTarget.transform;
            _vcam.Target = camTarget;
        }

        private void RestoreSpectatorCamera()
        {
            if (_vcam != null && _originalCameraTarget != null)
            {
                var camTarget = _vcam.Target;
                camTarget.TrackingTarget = _originalCameraTarget;
                _vcam.Target = camTarget;
            }
            _spectateTarget = null;
        }

        /// <summary>Xử lý gói sát thương chuẩn từ Server (OP_DAMAGE): trừ HP/Giáp, báo bể giáp, cập nhật tiền thưởng kill, Kill Feed và bảng điểm.</summary>
        private void HandleDamageReceived(string attackerId, NakamaMatchSync.DamagePayload dmg)
        {
            if (dmg == null) return;

            string targetId = !string.IsNullOrEmpty(dmg.targetId) ? dmg.targetId : dmg.targetUserId;
            if (string.IsNullOrEmpty(targetId))
                return;

            string localUid = matchSync != null ? matchSync.LocalUserId : string.Empty;
            bool isLocalTarget = !string.IsNullOrEmpty(localUid) &&
                                 string.Equals(targetId, localUid, StringComparison.Ordinal);

            Vector3 attackerPos = ResolvePlayerPosition(attackerId, localUid);

            if (isLocalTarget)
            {
                if (dmg.killed)
                    _localRespawnRemaining = 0f;

                if (dmg.newArmor >= 0)
                    _localArmor = dmg.newArmor;

                if (localPlayerGetHit != null)
                {
                    Vector3 targetPos = localPlayerGetHit.transform.position + Vector3.up * 1.1f;
                    Vector3 hitDir = (targetPos - attackerPos);
                    hitDir.y = 0f;
                    if (hitDir.sqrMagnitude < 0.001f) hitDir = -localPlayerGetHit.transform.forward;

                    localPlayerGetHit.ApplyServerHealthUpdate(
                        dmg.newHp, dmg.killed, targetPos, hitDir.normalized, dmg.isHeadshot,
                        dmg.newArmor, dmg.armorBroken);
                }

                if (dmg.armorBroken)
                    OnArmorBrokenLocal?.Invoke();

                if (dmg.killed)
                    OnLocalPlayerKilledBy?.Invoke(attackerId, dmg.weaponId, dmg.isHeadshot);
                OnLocalPlayerDamaged?.Invoke(dmg.damage, dmg.newHp, dmg.killed);
                OnEconomyUpdated?.Invoke();
                OnStateUpdated?.Invoke();
            }
            else if (matchSync != null && matchSync.TryGetRemotePlayer(targetId, out RemotePlayerIdentity remote))
            {
                Vector3 targetPos = remote.transform.position + Vector3.up * 1.1f;
                Vector3 hitDir = (targetPos - attackerPos);
                hitDir.y = 0f;
                if (hitDir.sqrMagnitude < 0.001f) hitDir = -remote.transform.forward;

                remote.ApplyServerDamage(dmg.newHp, dmg.killed, targetPos, hitDir.normalized, dmg.isHeadshot, dmg.newArmor);
            }

            if (!string.IsNullOrEmpty(localUid) &&
                string.Equals(attackerId, localUid, StringComparison.Ordinal) &&
                !string.Equals(targetId, localUid, StringComparison.Ordinal))
            {
                int moneyGained = dmg.attackerMoney >= 0 ? Mathf.Max(0, dmg.attackerMoney - _localMoney) : 0;
                OnLocalHitConfirmed?.Invoke(dmg.damage, dmg.isHeadshot, dmg.killed, dmg.armorAbsorbed, moneyGained);
            }

            if (!string.IsNullOrEmpty(localUid) &&
                string.Equals(attackerId, localUid, StringComparison.Ordinal) &&
                dmg.attackerMoney >= 0)
            {
                _localMoney = dmg.attackerMoney;
                SyncLocalEconomyAndLoadout();
                OnEconomyUpdated?.Invoke();
            }

            if (dmg.killed)
            {
                if (!string.IsNullOrEmpty(localUid) &&
                    string.Equals(attackerId, localUid, StringComparison.Ordinal) &&
                    _hitmarkerGroup != null)
                {
                    _hitmarkerTimer = HitmarkerDuration * 1.35f;
                    if (_hitmarkerImage != null)
                        _hitmarkerImage.color = new Color(0.965f, 0.580f, 0.463f, 1f);
                    _hitmarkerGroup.alpha = 1f;
                    _hitmarkerGroup.transform.localScale = Vector3.one * 1.42f;
                }

                UpdateScoreboardOnKill(attackerId, targetId, dmg);

                string killerName = ResolveUsername(attackerId, null);
                string victimName = ResolveUsername(targetId, null);
                // [T6] Kill feed theo T5: "Meowbel hạ Dylan · Súng trường"
                string hsSuffix = dmg.isHeadshot ? GameLocalization.T(" · Chí mạng", " · Headshot") : string.Empty;
                string weaponLabel = UITheme.WeaponClassLabel(dmg.weaponId);
                string verb = GameLocalization.T("hạ", "eliminated");
                AddKillFeedText($"{killerName} {verb} {victimName} · {weaponLabel}{hsSuffix}");
                OnStateUpdated?.Invoke();
            }
        }

        private void UpdateScoreboardOnKill(string attackerId, string targetId, NakamaMatchSync.DamagePayload dmg)
        {
            if (!string.IsNullOrEmpty(attackerId))
            {
                StatePlayerDto attackerRow = FindOrAddScoreboardRow(attackerId);
                attackerRow.kills = Mathf.Max(attackerRow.kills + 1, dmg.attackerKills);
                if (dmg.attackerAssists > attackerRow.assists)
                    attackerRow.assists = dmg.attackerAssists;
                int computed = attackerRow.kills * 100 + attackerRow.assists * 25;
                attackerRow.score = Mathf.Max(computed, dmg.attackerScore);
            }

            if (!string.IsNullOrEmpty(targetId))
            {
                StatePlayerDto victimRow = FindOrAddScoreboardRow(targetId);
                victimRow.deaths = Mathf.Max(victimRow.deaths + 1, dmg.targetDeaths);
                victimRow.hp = 0;
            }

            SortScoreboardPlayers();
        }

        private StatePlayerDto FindOrAddScoreboardRow(string userId)
        {
            for (int i = 0; i < _scoreboardPlayers.Count; i++)
            {
                if (_scoreboardPlayers[i] != null &&
                    string.Equals(_scoreboardPlayers[i].userId, userId, StringComparison.Ordinal))
                    return _scoreboardPlayers[i];
            }

            var created = new StatePlayerDto
            {
                userId = userId,
                username = ResolveUsername(userId, null),
                isOnline = true
            };
            _scoreboardPlayers.Add(created);
            return created;
        }

        private void SortScoreboardPlayers()
        {
            _scoreboardPlayers.Sort((a, b) =>
            {
                if (_isTeamMode)
                {
                    int teamA = string.Equals(a.team, "Red", StringComparison.OrdinalIgnoreCase) ? 0 : 1;
                    int teamB = string.Equals(b.team, "Red", StringComparison.OrdinalIgnoreCase) ? 0 : 1;
                    if (teamA != teamB) return teamA.CompareTo(teamB);
                }
                int r = b.roundWins.CompareTo(a.roundWins);
                if (r != 0) return r;
                int s = b.score.CompareTo(a.score);
                if (s != 0) return s;
                int k = b.kills.CompareTo(a.kills);
                if (k != 0) return k;
                return a.deaths.CompareTo(b.deaths);
            });
        }

        private void HandleRespawnReceived(NakamaMatchSync.RespawnPayload respawn)
        {
            if (respawn == null || string.IsNullOrEmpty(respawn.userId))
                return;

            // NakamaMatchSync đã gọi GetHit.ApplyServerRespawn / RemotePlayerIdentity.ApplyServerRespawn.
            string localUid = matchSync != null ? matchSync.LocalUserId : string.Empty;
            if (string.Equals(respawn.userId, localUid, StringComparison.Ordinal))
            {
                _localRespawnRemaining = 0f;
                _localArmor = Mathf.Max(0, respawn.armor);
                if (!string.IsNullOrEmpty(respawn.weaponId))
                    _localEquippedWeapon = respawn.weaponId;
                SyncLocalEconomyAndLoadout();
                _statusMessage = string.Empty;
                OnEconomyUpdated?.Invoke();
                OnStateUpdated?.Invoke();
            }
        }

        private void HandleEquipReceived(string userId, string weaponId)
        {
            if (matchSync == null || string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(weaponId))
                return;

            if (matchSync.TryGetRemotePlayer(userId, out RemotePlayerIdentity remote))
            {
                remote.SetEquippedWeapon(weaponId);
            }
        }

        /// <summary>Xử lý sự kiện bắn súng từ đối thủ/đồng đội (OP_SHOOT): giật súng, tạo tia đạn giả (tracer) và phát âm thanh 3D.</summary>
        private void HandleShootReceived(string shooterUserId, NakamaMatchSync.ShootPayload shot)
        {
            if (shot == null || _matchEnded)
                return;

            string effectiveShooter = !string.IsNullOrEmpty(shooterUserId) ? shooterUserId : shot.userId;
            if (matchSync == null)
                return;

            if (!string.IsNullOrEmpty(matchSync.LocalUserId) &&
                string.Equals(effectiveShooter, matchSync.LocalUserId, StringComparison.Ordinal))
                return;

            Transform shooterRoot = matchSync.GetRemotePlayerTransform(effectiveShooter);
            if (matchSync.TryGetRemotePlayer(effectiveShooter, out RemotePlayerIdentity remote))
            {
                remote.PlayRemoteShootFeedback();
            }

            Vector3 origin = new Vector3(shot.ox, shot.oy, shot.oz);
            Vector3 dir = new Vector3(shot.dx, shot.dy, shot.dz);
            if (dir.sqrMagnitude < 0.0001f)
                dir = shooterRoot != null ? shooterRoot.forward : Vector3.forward;
            dir.Normalize();

            SpawnVisualBulletTracer(origin, dir, shooterRoot);
            GameAudioManager.EnsureInstance().PlayWeaponFire3D(shot.weaponId, origin);
        }

        /// <summary>Xử lý gói kết thúc trận (OP_ENDED): khóa điều khiển, mở khóa chuột, lưu bảng điểm chung cuộc, đội thắng và biến động MMR.</summary>
        private void HandleMatchEndedRaw(string json)
        {
            _matchEnded = true;
            _currentPhase = "Ended";
            _localRespawnRemaining = 0f;

            if (!string.IsNullOrWhiteSpace(json))
            {
                var ended = JsonUtility.FromJson<MatchEndedDto>(json);
                if (ended != null)
                {
                    if (!string.IsNullOrEmpty(ended.gameMode)) gameMode = ended.gameMode;
                    _isTeamMode = ended.isTeamMode || IsTeamModeName(gameMode);
                    _winnerUserId = ended.winnerId ?? string.Empty;
                    _winningTeam = ended.winningTeam ?? string.Empty;
                    if (ended.redRoundWins > 0 || ended.teamScores != null)
                        _redRoundWins = ended.redRoundWins > 0 ? ended.redRoundWins : ended.teamScores.Red;
                    if (ended.blueRoundWins > 0 || ended.teamScores != null)
                        _blueRoundWins = ended.blueRoundWins > 0 ? ended.blueRoundWins : ended.teamScores.Blue;
                    _endReason = ended.endReason ?? string.Empty;
                    _finalScoreboard = ended.scoreboard;
                    _mmrSynced = ended.mmrSynced;
                    _finalMmrResults = ended.mmrResults;
                }
            }

            if (localPlayerController != null)
                localPlayerController.enabled = false;
            if (localPlayerShooting != null)
            {
                localPlayerShooting.CancelReload();
                localPlayerShooting.canFire = false;
                localPlayerShooting.enabled = false;
            }

            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
            OnStateUpdated?.Invoke();
            OnMatchEndedUpdated?.Invoke();
        }

        private void SpawnVisualBulletTracer(Vector3 origin, Vector3 direction, Transform ownerRoot)
        {
            Quaternion rot = Quaternion.LookRotation(direction);
            GameObject bulletGo;

            if (bulletVisualPrefab != null)
            {
                bulletGo = Instantiate(bulletVisualPrefab, origin, rot);
            }
            else
            {
                bulletGo = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                bulletGo.name = "RemoteVisualBullet";
                bulletGo.transform.SetPositionAndRotation(origin, rot);
                bulletGo.transform.localScale = Vector3.one * 0.16f;
                var col = bulletGo.GetComponent<Collider>();
                if (col != null) Destroy(col);
            }

            var b = bulletGo.GetComponent<Bullet>();
            if (b == null)
                b = bulletGo.AddComponent<Bullet>();

            b.isVisualOnly = true;
            b.ownerRoot = ownerRoot;
            b.damage = 0;
            b.speed = 310f;
            b.lifetime = 2.0f;
            b.glowColor = new Color(1f, 0.55f, 0.2f, 1f);
        }

        /// <summary>Rời phòng đấu trên Nakama Server, mở khóa con trỏ chuột và tải lại Scene MainMenuUI.</summary>
        public async Task LeaveMatchAndReturnToMenuAsync()
        {
            if (_isLeavingMatch) return;
            _isLeavingMatch = true;

            try
            {
                if (NakamaManager.Instance != null && NakamaManager.Instance.IsInMatch)
                {
                    await NakamaManager.Instance.LeaveMatchAsync();
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MatchGameplayBridge] Lỗi LeaveMatchAsync: {ex.Message}");
            }

            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
            if (!string.IsNullOrEmpty(mainMenuSceneName))
                SceneManager.LoadScene(mainMenuSceneName);
        }

        private Vector3 ResolvePlayerPosition(string userId, string localUid)
        {
            if (!string.IsNullOrEmpty(localUid) && string.Equals(userId, localUid, StringComparison.Ordinal))
            {
                return localPlayerGetHit != null ? localPlayerGetHit.transform.position : Vector3.zero;
            }

            Transform tr = matchSync != null ? matchSync.GetRemotePlayerTransform(userId) : null;
            return tr != null ? tr.position : Vector3.zero;
        }

        private string ResolveUsername(string userId, string fallback)
        {
            if (!string.IsNullOrEmpty(fallback))
                return fallback;
            if (!string.IsNullOrEmpty(userId) && _knownUsernames.TryGetValue(userId, out string cached) && !string.IsNullOrEmpty(cached))
                return cached;
            if (!string.IsNullOrEmpty(userId))
                return userId.Length > 8 ? userId.Substring(0, 8) : userId;
            return "Player";
        }

        private void DisableLeftoverTrainingElements()
        {
            // Phòng ngừa UI & script phòng tập còn sót trên Map1 PvP
            TrainingHUDController[] trainingHuds = FindObjectsByType<TrainingHUDController>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < trainingHuds.Length; i++)
            {
                if (trainingHuds[i] != null)
                    trainingHuds[i].enabled = false;
            }

            TrainingManager[] trainingManagers = FindObjectsByType<TrainingManager>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < trainingManagers.Length; i++)
            {
                if (trainingManagers[i] != null)
                    trainingManagers[i].gameObject.SetActive(false);
            }

            string[] trainingPanelNames = { "TrainingStatsPanel", "KeybindHintsPanel", "PlacingModeBanner", "TrainingPanel" };
            Canvas[] canvases = FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int c = 0; c < canvases.Length; c++)
            {
                if (canvases[c] == null) continue;
                Transform[] children = canvases[c].GetComponentsInChildren<Transform>(true);
                for (int i = 0; i < children.Length; i++)
                {
                    if (children[i] == null) continue;
                    string goName = children[i].gameObject.name;
                    for (int t = 0; t < trainingPanelNames.Length; t++)
                    {
                        if (goName == trainingPanelNames[t])
                        {
                            children[i].gameObject.SetActive(false);
                            break;
                        }
                    }
                }
            }
        }

        private void AddKillFeedText(string line)
        {
            _killFeed.Insert(0, new KillFeedEntry { text = line, expiresAt = Time.time + 6f });
            if (_killFeed.Count > 5)
                _killFeed.RemoveAt(_killFeed.Count - 1);
            OnKillFeedChanged?.Invoke();
        }

        // ==================== LIGHTWEIGHT PvP HUD & SCOREBOARD ====================

        private void EnsureGuiStyles()
        {
            if (_solidDarkTex == null)
            {
                _solidDarkTex = new Texture2D(1, 1);
                _solidDarkTex.SetPixel(0, 0, new Color(0.07f, 0.08f, 0.11f, 0.84f));
                _solidDarkTex.Apply();
            }

            if (_pillStyle == null)
            {
                _pillStyle = new GUIStyle(GUI.skin.box)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontSize = 14,
                    fontStyle = FontStyle.Bold,
                    normal = { textColor = Color.white, background = _solidDarkTex }
                };
            }

            if (_headerStyle == null)
            {
                _headerStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontSize = 22,
                    fontStyle = FontStyle.Bold,
                    normal = { textColor = new Color(1f, 0.85f, 0.35f, 1f) }
                };
            }

            if (_rowStyle == null)
            {
                _rowStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleLeft,
                    fontSize = 14,
                    normal = { textColor = Color.white }
                };
            }

            if (_bannerStyle == null)
            {
                _bannerStyle = new GUIStyle(GUI.skin.box)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontSize = 18,
                    fontStyle = FontStyle.Bold,
                    normal = { textColor = new Color(1f, 0.4f, 0.35f, 1f), background = _solidDarkTex }
                };
            }
        }

        private void OnGUI()
        {
            if (!useLegacyOnGui && _hasModernHud)
                return;

            EnsureGuiStyles();

            // 1. Top-Center Match Timer & Phase
            int secondsLeft = Mathf.Max(0, Mathf.CeilToInt(_remainingSeconds));
            int mm = secondsLeft / 60;
            int ss = secondsLeft % 60;
            string phaseLabel = _currentPhase == "Countdown"
                ? $"BẮT ĐẦU SAU {Mathf.Max(1, Mathf.CeilToInt(_countdownSeconds))}s"
                : $"{mapName.ToUpperInvariant()} • {mm:00}:{ss:00} • {_currentPhase.ToUpperInvariant()}";

            GUI.Box(new Rect(Screen.width * 0.5f - 170f, 12f, 340f, 32f), phaseLabel, _pillStyle);

            if (!string.IsNullOrEmpty(_statusMessage))
            {
                GUI.Box(new Rect(Screen.width * 0.5f - 280f, 48f, 560f, 36f), _statusMessage, _pillStyle);
            }

            if (!_matchEnded && (_currentPhase == "Disconnected" || _currentPhase == "Error"))
            {
                if (GUI.Button(new Rect(Screen.width * 0.5f - 175f, 90f, 165f, 30f), "KẾT NỐI LẠI"))
                {
                    _ = EnsureConnectedAndJoinMatchAsync();
                }
                if (GUI.Button(new Rect(Screen.width * 0.5f + 10f, 90f, 165f, 30f), "VỀ MAIN MENU"))
                {
                    _ = LeaveMatchAndReturnToMenuAsync();
                }
            }

            // 2. Top-Right Kill Feed
            for (int i = 0; i < _killFeed.Count; i++)
            {
                GUI.Box(new Rect(Screen.width - 330f, 14f + i * 30f, 315f, 26f), _killFeed[i].text, _pillStyle);
            }

            // 3. Banner Waiting / Countdown hoặc Death 3s Respawn
            if (!_matchEnded)
            {
                if (_currentPhase == "Countdown")
                {
                    int sec = Mathf.Max(1, Mathf.CeilToInt(_countdownSeconds));
                    GUI.Box(new Rect(Screen.width * 0.5f - 230f, Screen.height * 0.25f, 460f, 48f),
                        $"TRẬN ĐẤU BẮT ĐẦU SAU {sec}s (ĐÃ KHÓA SÚNG)...", _bannerStyle);
                }
                else if (_currentPhase == "Waiting")
                {
                    int online = 0;
                    for (int i = 0; i < _scoreboardPlayers.Count; i++)
                    {
                        if (_scoreboardPlayers[i].isOnline) online++;
                    }
                    GUI.Box(new Rect(Screen.width * 0.5f - 230f, Screen.height * 0.25f, 460f, 48f),
                        $"ĐANG CHỜ NGƯỜI CHƠI ({online}/{_minPlayers})...", _bannerStyle);
                }
                else if (localPlayerGetHit != null && localPlayerGetHit.IsDead)
                {
                    GUI.Box(new Rect(Screen.width * 0.5f - 210f, Screen.height * 0.32f, 420f, 46f),
                        "BẠN ĐÃ BỊ HẠ — ĐANG HỒI SINH (3s)...", _bannerStyle);
                }
            }

            // 4. Scoreboard (Tab) or Match Ended Panel
            bool showScoreboard = _matchEnded || (!KeyBindManager.IsListeningForKey && KeyBindManager.GetKey(GameAction.Scoreboard));
            if (!showScoreboard)
                return;

            float panelW = 540f;
            float panelH = _matchEnded ? 380f : 310f;
            float px = (Screen.width - panelW) * 0.5f;
            float py = (Screen.height - panelH) * 0.5f;

            GUI.Box(new Rect(px, py, panelW, panelH), string.Empty, _pillStyle);

            string title = _matchEnded
                ? $"KẾT THÚC TRẬN · {ResolveUsername(_winnerUserId, null).ToUpperInvariant()} THẮNG CHUNG CUỘC"
                : $"BẢNG ĐIỂM ({gameMode.ToUpperInvariant()} • {mapName})";
            GUI.Label(new Rect(px + 20f, py + 16f, panelW - 40f, 32f), title, _headerStyle);

            GUI.Label(new Rect(px + 28f, py + 56f, panelW - 56f, 24f),
                "PLAYER                         K       D       A      SCORE", _rowStyle);

            if (_matchEnded && _finalScoreboard != null && _finalScoreboard.Length > 0)
            {
                int count = Mathf.Min(8, _finalScoreboard.Length);
                for (int i = 0; i < count; i++)
                {
                    var r = _finalScoreboard[i];
                    string nm = string.IsNullOrEmpty(r.username) ? ResolveUsername(r.nakamaUserId, null) : r.username;
                    string line = $"{nm,-26} {r.kills,4}    {r.deaths,4}    {r.assists,4}    {r.score,6}";
                    GUI.Label(new Rect(px + 28f, py + 84f + i * 26f, panelW - 56f, 24f), line, _rowStyle);
                }
            }
            else
            {
                int count = Mathf.Min(8, _scoreboardPlayers.Count);
                for (int i = 0; i < count; i++)
                {
                    var p = _scoreboardPlayers[i];
                    string nm = ResolveUsername(p.userId, p.username);
                    string line = $"{nm,-26} {p.kills,4}    {p.deaths,4}    {p.assists,4}    {p.score,6}";
                    GUI.Label(new Rect(px + 28f, py + 84f + i * 26f, panelW - 56f, 24f), line, _rowStyle);
                }
            }

            if (_matchEnded)
            {
                if (GUI.Button(new Rect(px + panelW * 0.5f - 115f, py + panelH - 54f, 230f, 36f), "RETURN TO MAIN MENU"))
                {
                    _ = LeaveMatchAndReturnToMenuAsync();
                }
            }
        }

        public sealed class KillFeedEntry
        {
            public string text;
            public float expiresAt;
        }

        [Serializable]
        public sealed class ServerPosDto
        {
            public float x;
            public float y;
            public float z;
            public float ry;
            public int spawnIndex = -1;
        }

        [Serializable]
        public sealed class StatePlayerDto
        {
            public string userId;
            public string username;
            public string team;
            public int hp;
            public int armor;
            public int maxArmor = 50;
            public int money;
            public int roundWins;
            public int winStreak;
            public int lossStreak;
            public int lastRoundReward;
            public string lastRewardReason;
            public string equippedWeapon;
            public string[] ownedWeapons;
            public int kills;
            public int deaths;
            public int assists;
            public int score;
            public bool isOnline;
            public bool isReady;
            public ServerPosDto pos;
        }

        [Serializable]
        public sealed class TeamScoresDto
        {
            public int Red;
            public int Blue;
        }

        [Serializable]
        private sealed class StateSyncDto
        {
            public string phase;
            public string gameMode;
            public bool isTeamMode;
            public string mapName;
            public int minPlayers;
            public int maxPlayers;
            public int currentRound;
            public int roundsToWin;
            public int ticksRemaining;
            public int countdownTicks;
            public int buyTicks;
            public int roundEndTicks;
            public bool buyWindowOpen;
            public string lastRoundWinnerId;
            public string lastRoundWinnerName;
            public string lastRoundReason;
            public int redRoundWins;
            public int blueRoundWins;
            public TeamScoresDto teamScores;
            public StatePlayerDto[] players;
        }

        [Serializable]
        public sealed class EndedScoreRowDto
        {
            public string nakamaUserId;
            public string username;
            public string team;
            public int roundWins;
            public int kills;
            public int deaths;
            public int assists;
            public int score;
            public bool isWinner;
        }

        [Serializable]
        public sealed class MmrResultDto
        {
            public string nakamaUserId;
            public string userId;
            public int oldRating;
            public int newRating;
            public int ratingBefore;
            public int ratingAfter;
            public int ratingDelta;
            public int mmrBefore;
            public int mmrAfter;
            public int mmrDelta;
            public int wins;
            public int losses;
            public int winStreak;
            public bool isWinner;

            public int EffectiveOldRating => ratingBefore != 0 ? ratingBefore : (mmrBefore != 0 ? mmrBefore : oldRating);
            public int EffectiveNewRating => (ratingBefore != 0 || ratingAfter != 0) ? ratingAfter : ((mmrBefore != 0 || mmrAfter != 0) ? mmrAfter : newRating);
            public int EffectiveRatingDelta => ratingDelta != 0 ? ratingDelta : (mmrDelta != 0 ? mmrDelta : (EffectiveNewRating - EffectiveOldRating));
        }

        [Serializable]
        private sealed class MatchEndedDto
        {
            public string matchId;
            public string gameMode;
            public bool isTeamMode;
            public string mapName;
            public string winnerId;
            public string winningTeam;
            public int redRoundWins;
            public int blueRoundWins;
            public TeamScoresDto teamScores;
            public string endReason;
            public EndedScoreRowDto[] scoreboard;
            public bool mmrSynced;
            public MmrResultDto[] mmrResults;
        }
    }
}
