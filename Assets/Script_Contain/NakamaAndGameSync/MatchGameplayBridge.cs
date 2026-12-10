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
        [Header("Match Settings")]
        [SerializeField] private string gameMode = "deathmatch";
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
        private string _currentPhase = "Connecting";
        private string _previousPhase = string.Empty;
        private string _statusMessage = "Đang kết nối tới máy chủ trận đấu...";
        private int _minPlayers = 2;
        private int _maxPlayers = 16;
        private int _ticksRemaining;
        private int _countdownTicks;
        private float _remainingSeconds;
        private float _countdownSeconds;
        private float _localRespawnRemaining;
        private bool _hasReceivedStateSync;
        private bool _hasInitialSpawnApplied;
        private bool _matchEnded;
        private bool _mmrSynced;
        private bool _isLeavingMatch;
        private bool _isSubscribed;
        private bool _isJoiningOrConnecting;
        private bool _hasModernHud;

        public event Action<int, int, bool> OnLocalPlayerDamaged;
        public event Action OnMatchEndedUpdated;
        public event Action OnKillFeedChanged;
        public event Action OnStateUpdated;

        public string CurrentPhase => _currentPhase;
        public string StatusMessage => _statusMessage;
        public float RemainingSeconds => _remainingSeconds;
        public float CountdownSeconds => _countdownSeconds;
        public string GameMode => gameMode;
        public string MapName => mapName;
        public int MinPlayers => _minPlayers;
        public int MaxPlayers => _maxPlayers;
        public bool MatchEnded => _matchEnded;
        public bool MmrSynced => _mmrSynced;
        public string WinnerUserId => _winnerUserId;
        public string LocalUserId => matchSync != null ? matchSync.LocalUserId : string.Empty;
        public bool IsLocalPlayerDead => localPlayerGetHit != null && localPlayerGetHit.IsDead;
        public float RespawnCountdownSeconds => _localRespawnRemaining;
        public IReadOnlyList<StatePlayerDto> ScoreboardPlayers => _scoreboardPlayers;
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
                else if (_currentPhase == "Countdown" && _countdownSeconds > 0f)
                {
                    _countdownSeconds = Mathf.Max(0f, _countdownSeconds - Time.deltaTime);
                    _countdownTicks = Mathf.CeilToInt(_countdownSeconds * 20f);
                }

                if (_localRespawnRemaining > 0f)
                {
                    _localRespawnRemaining = Mathf.Max(0f, _localRespawnRemaining - Time.deltaTime);
                }
            }

            // Khóa bắn/di chuyển khi đang Waiting hoặc Countdown
            ApplyPhaseInputLock();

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
                matchSync = GetComponent<NakamaMatchSync>() ?? FindFirstObjectByType<NakamaMatchSync>();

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
                        _statusMessage = $"Đã vào trận {manager.CurrentMatchId} — đang chờ đồng bộ trạng thái...";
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
                        _statusMessage = $"Đang kết nối Socket Nakama ({manager.EndpointSummary})...";
                        bool connected = await manager.ConnectWithBackendTokensAsync(
                            AuthManager.Instance.NakamaToken,
                            AuthManager.Instance.NakamaRefreshToken);
                        if (!connected)
                        {
                            _currentPhase = "Error";
                            _statusMessage = string.IsNullOrWhiteSpace(manager.LastErrorMessage)
                                ? $"Không thể kết nối tới Nakama Server ({manager.EndpointSummary})."
                                : manager.LastErrorMessage;
                            return;
                        }
                    }
                    else
                    {
                        _currentPhase = "Offline";
                        _statusMessage = "Chưa có phiên đăng nhập Nakama (hãy đăng nhập từ LoginUI).";
                        Debug.LogWarning("[MatchGameplayBridge] Chưa có NakamaToken để kết nối.");
                        return;
                    }
                }

                _hasReceivedStateSync = false;
                _statusMessage = $"Đang tìm trận {gameMode} ({mapName})...";
                IMatch joined = await manager.FindAndJoinMatchAsync(gameMode, mapName);
                if (joined == null)
                {
                    _currentPhase = "Error";
                    _statusMessage = string.IsNullOrWhiteSpace(manager.LastErrorMessage)
                        ? $"Tìm hoặc vào trận {gameMode}/{mapName} thất bại."
                        : manager.LastErrorMessage;
                }
            }
            catch (Exception ex)
            {
                _currentPhase = "Error";
                _statusMessage = $"Lỗi kết nối trận ({ex.GetType().Name}): {ex.Message}";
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
                _statusMessage = match != null ? $"Trận: {match.Id}" : "Đã vào trận";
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
            AddKillFeedText($"{ResolveUsername(presence.UserId, presence.Username)} đã rời trận");
        }

        private void HandleSocketClosed(string reason)
        {
            if (_isLeavingMatch) return;
            _currentPhase = "Disconnected";
            string fallback = NakamaManager.Instance != null && !string.IsNullOrWhiteSpace(NakamaManager.Instance.LastErrorMessage)
                ? NakamaManager.Instance.LastErrorMessage
                : "Kết nối WebSocket tới Nakama bị đóng (xem Unity Console / docker logs fps-nakama-1).";
            _statusMessage = $"Mất kết nối Nakama: {(string.IsNullOrWhiteSpace(reason) ? fallback : reason)}";
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
            OnStateUpdated?.Invoke();
        }

        private void HandleMatchError(string err)
        {
            _statusMessage = string.IsNullOrWhiteSpace(err) ? "Lỗi mạng Nakama không xác định." : $"Lỗi mạng: {err}";
            Debug.LogWarning($"[MatchGameplayBridge] {_statusMessage}");
            OnStateUpdated?.Invoke();
        }

        private void HandleStateSyncRaw(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return;

            var sync = JsonUtility.FromJson<StateSyncDto>(json);
            if (sync == null)
                return;

            _hasReceivedStateSync = true;
            _previousPhase = _currentPhase;
            _currentPhase = string.IsNullOrEmpty(sync.phase) ? _currentPhase : sync.phase;
            if (!string.IsNullOrEmpty(sync.mapName)) mapName = sync.mapName;
            if (sync.minPlayers > 0) _minPlayers = sync.minPlayers;
            if (sync.maxPlayers > 0) _maxPlayers = sync.maxPlayers;
            _ticksRemaining = sync.ticksRemaining;
            _countdownTicks = sync.countdownTicks;
            _remainingSeconds = Mathf.Max(0f, sync.ticksRemaining / 20f);
            _countdownSeconds = Mathf.Max(0f, sync.countdownTicks / 20f);
            _statusMessage = string.Empty;

            bool transitionedToInProgress =
                string.Equals(_currentPhase, "InProgress", StringComparison.Ordinal) &&
                string.Equals(_previousPhase, "Countdown", StringComparison.Ordinal);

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
                        if ((!_hasInitialSpawnApplied || transitionedToInProgress) && p.pos != null && localPlayerGetHit != null && matchSync != null)
                        {
                            _hasInitialSpawnApplied = true;
                            matchSync.ResolveSpawnPose(
                                p.pos.spawnIndex,
                                p.team,
                                new Vector3(p.pos.x, p.pos.y, p.pos.z),
                                Quaternion.Euler(0f, p.pos.ry, 0f),
                                out Vector3 spawnPos,
                                out Quaternion spawnRot);
                            localPlayerGetHit.ApplyServerRespawn(spawnPos, spawnRot, p.hp > 0 ? p.hp : 100);
                        }
                        else if (localPlayerGetHit != null)
                        {
                            if (p.hp <= 0 && !localPlayerGetHit.IsDead)
                            {
                                localPlayerGetHit.ApplyServerHealthUpdate(0, true, localPlayerGetHit.transform.position, -localPlayerGetHit.transform.forward, false);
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
                            remote.SyncStateFromServer(p.hp, p.username, p.team);
                        }
                    }
                }

                _scoreboardPlayers.Sort((a, b) =>
                {
                    int k = b.kills.CompareTo(a.kills);
                    return k != 0 ? k : a.deaths.CompareTo(b.deaths);
                });
            }

            ApplyPhaseInputLock();
            OnStateUpdated?.Invoke();
        }

        private void ApplyPhaseInputLock()
        {
            bool preMatchLocked = !_matchEnded &&
                (string.Equals(_currentPhase, "Waiting", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(_currentPhase, "Countdown", StringComparison.OrdinalIgnoreCase));

            if (_matchEnded || preMatchLocked)
            {
                if (localPlayerController != null && localPlayerController.enabled)
                {
                    localPlayerController.enabled = false;
                    if (localPlayerController.TryGetComponent<Rigidbody>(out var rb))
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

            bool isInProgress = string.Equals(_currentPhase, "InProgress", StringComparison.OrdinalIgnoreCase);
            bool playerDead = localPlayerGetHit != null && localPlayerGetHit.IsDead;

            if (isInProgress && !playerDead)
            {
                if (localPlayerController != null && !localPlayerController.enabled)
                    localPlayerController.enabled = true;

                if (localPlayerShooting != null && !localPlayerShooting.enabled)
                {
                    localPlayerShooting.enabled = true;
                    localPlayerShooting.canFire = true;
                }
            }
        }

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
                    _localRespawnRemaining = 3.0f;

                if (localPlayerGetHit != null)
                {
                    Vector3 targetPos = localPlayerGetHit.transform.position + Vector3.up * 1.1f;
                    Vector3 hitDir = (targetPos - attackerPos);
                    hitDir.y = 0f;
                    if (hitDir.sqrMagnitude < 0.001f) hitDir = -localPlayerGetHit.transform.forward;

                    localPlayerGetHit.ApplyServerHealthUpdate(dmg.newHp, dmg.killed, targetPos, hitDir.normalized, dmg.isHeadshot);
                }

                OnLocalPlayerDamaged?.Invoke(dmg.damage, dmg.newHp, dmg.killed);
                OnStateUpdated?.Invoke();
            }
            else if (matchSync != null && matchSync.TryGetRemotePlayer(targetId, out RemotePlayerIdentity remote))
            {
                Vector3 targetPos = remote.transform.position + Vector3.up * 1.1f;
                Vector3 hitDir = (targetPos - attackerPos);
                hitDir.y = 0f;
                if (hitDir.sqrMagnitude < 0.001f) hitDir = -remote.transform.forward;

                remote.ApplyServerDamage(dmg.newHp, dmg.killed, targetPos, hitDir.normalized, dmg.isHeadshot);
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

                string killerName = ResolveUsername(attackerId, null);
                string victimName = ResolveUsername(targetId, null);
                string hsSuffix = dmg.isHeadshot ? " [HEADSHOT]" : string.Empty;
                string weaponLabel = string.IsNullOrEmpty(dmg.weaponId) ? "gun" : dmg.weaponId.ToUpperInvariant();
                AddKillFeedText($"{killerName} [{weaponLabel}]{hsSuffix} -> {victimName}");
            }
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
                _statusMessage = string.Empty;
                OnStateUpdated?.Invoke();
            }
        }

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
                    _winnerUserId = ended.winnerId ?? string.Empty;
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
            b.speed = 185f;
            b.lifetime = 2.0f;
            b.glowColor = new Color(1f, 0.55f, 0.2f, 1f);
        }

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
            bool showScoreboard = _matchEnded || Input.GetKey(KeyCode.Tab);
            if (!showScoreboard)
                return;

            float panelW = 540f;
            float panelH = _matchEnded ? 380f : 310f;
            float px = (Screen.width - panelW) * 0.5f;
            float py = (Screen.height - panelH) * 0.5f;

            GUI.Box(new Rect(px, py, panelW, panelH), string.Empty, _pillStyle);

            string title = _matchEnded
                ? $"TRẬN ĐẤU KẾT THÚC • WINNER: {ResolveUsername(_winnerUserId, null).ToUpperInvariant()}"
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
            public int kills;
            public int deaths;
            public int assists;
            public int score;
            public bool isOnline;
            public bool isReady;
            public ServerPosDto pos;
        }

        [Serializable]
        private sealed class StateSyncDto
        {
            public string phase;
            public string gameMode;
            public string mapName;
            public int minPlayers;
            public int maxPlayers;
            public int ticksRemaining;
            public int countdownTicks;
            public StatePlayerDto[] players;
        }

        [Serializable]
        public sealed class EndedScoreRowDto
        {
            public string nakamaUserId;
            public string username;
            public string team;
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
            public string mapName;
            public string winnerId;
            public EndedScoreRowDto[] scoreboard;
            public bool mmrSynced;
            public MmrResultDto[] mmrResults;
        }
    }
}
