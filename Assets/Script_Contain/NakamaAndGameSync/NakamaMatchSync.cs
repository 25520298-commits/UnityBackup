using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Nakama;
using UnityEngine;

namespace GameClient.Networking
{
    /// <summary>
    /// Đồng bộ gameplay trong trận đấu ở tần số 20Hz thông qua NakamaManager.Instance:
    /// gửi vị trí (OP_MOVE), gửi sát thương (OP_DMG), nội suy vị trí đối thủ,
    /// xử lý hồi sinh (OP_RESPAWN), kết thúc trận (OP_ENDED) và đồng bộ trạng thái (OP_STATE_SYNC).
    /// </summary>
    public class NakamaMatchSync : MonoBehaviour
    {
        // ==================== OPCODE ĐỒNG BỘ VỚI NakamaManager & fps_match.lua ====================
        public const long OP_MOVE = NakamaManager.OP_MOVE;             // 1
        public const long OP_SHOOT = NakamaManager.OP_SHOOT;           // 2
        public const long OP_DMG = NakamaManager.OP_DAMAGE;            // 3
        public const long OP_RESPAWN = NakamaManager.OP_RESPAWN;       // 4
        public const long OP_ENDED = NakamaManager.OP_ENDED;           // 5
        public const long OP_STATE_SYNC = NakamaManager.OP_STATE_SYNC; // 6
        public const long OP_CHAT = NakamaManager.OP_CHAT;             // 8
        public const long OP_BUY = NakamaManager.OP_BUY;               // 9
        public const long OP_EQUIP = NakamaManager.OP_EQUIP;           // 10

        [Header("Cấu hình tìm trận mặc định")]
        [SerializeField] private string defaultMode = "deathmatch";
        [SerializeField] private string defaultMapName = "Map1";

        [Header("Đồng bộ & Nội suy (15Hz + Delta)")]
        [SerializeField] private float moveSendRateHz = 15f;
        [SerializeField] private float positionLerpSpeed = 14f;
        [SerializeField] private float rotationLerpSpeed = 16f;
        [SerializeField] private float maxExtrapolationSeconds = 0.10f;
        [SerializeField] private float snapDistanceThreshold = 6f;

        [Header("Tham chiếu đối tượng Local & Remote")]
        [SerializeField] private Transform localPlayerTransform;
        [SerializeField] private GameObject remotePlayerPrefab;
        [SerializeField] private Transform remotePlayersRoot;

        private readonly Dictionary<string, RemotePlayerState> _remotePlayers = new Dictionary<string, RemotePlayerState>();
        private readonly Dictionary<string, RemotePlayerIdentity> _remoteIdentities = new Dictionary<string, RemotePlayerIdentity>();
        private readonly HashSet<string> _notifiedJoinedUsers = new HashSet<string>();

        public static NakamaMatchSync ActiveInstance { get; private set; }

        private NakamaManager _subscribedManager;
        private MapSpawnPointsRegistry _spawnRegistry;
        private MapSafetyBounds _safetyBounds;
        private float _moveSendTimer;
        private float _timeSinceLastMoveSend;
        private Vector3 _lastSentPosition;
        private Quaternion _lastSentRotation = Quaternion.identity;
        private bool _hasLastSentPosition;
        private Vector3 _computedVelocity;
        private int _isSendingMove;
        private bool _isConnecting;

        // ==================== EVENTS CHO UI / GAMEPLAY (CHẠY TRÊN MAIN THREAD) ====================
        public event Action<IMatch> OnMatchJoined;
        public event Action<string> OnMatchError;
        public event Action<string> OnSocketClosed;
        public event Action<IUserPresence> OnOpponentJoined;
        public event Action<IUserPresence> OnOpponentLeft;
        public event Action<string, DamagePayload> OnDamageReceived;
        public event Action<string, ShootPayload> OnShootReceived;
        public event Action<RespawnPayload> OnRespawnReceived;
        public event Action<string> OnMatchEndedRawReceived;
        public event Action<string> OnStateSyncRawReceived;
        public event Action<ChatPayload> OnChatReceived;
        public event Action<BuyResponsePayload> OnBuyResultReceived;
        public event Action<string, string> OnEquipReceived;

        public bool IsInMatch => NakamaManager.Instance != null && NakamaManager.Instance.IsInMatch;
        public string LocalUserId => NakamaManager.Instance != null ? NakamaManager.Instance.LocalUserId : string.Empty;
        public string CurrentMatchId => NakamaManager.Instance != null ? NakamaManager.Instance.CurrentMatchId : string.Empty;

        private void Awake()
        {
            ActiveInstance = this;
            BindToNakamaManager();
        }

        private void Start()
        {
            BindToNakamaManager();

            if (IsInMatch && NakamaManager.Instance.CurrentMatch != null)
            {
                SyncExistingPresences(NakamaManager.Instance.CurrentMatch);
            }
        }

        private void Update()
        {
            TickSendLocalMove20Hz();
            InterpolateRemotePlayers();
        }

        private void OnDestroy()
        {
            if (ActiveInstance == this)
                ActiveInstance = null;

            UnbindFromNakamaManager();
            ClearAllRemotePlayers();
        }

    /// <summary>Đăng ký lắng nghe các sự kiện Match/Socket từ Singleton NakamaManager.</summary>
        private void BindToNakamaManager()
        {
            var manager = NakamaManager.EnsureInstance();
            if (_subscribedManager == manager)
                return;

            UnbindFromNakamaManager();

            _subscribedManager = manager;
            _subscribedManager.OnMatchJoined += HandleManagerMatchJoined;
            _subscribedManager.OnMatchPresenceReceived += HandleMatchPresence;
            _subscribedManager.OnMatchStateReceived += HandleMatchState;
            _subscribedManager.OnSocketClosed += HandleSocketClosed;
            _subscribedManager.OnError += HandleManagerError;
        }

        private void UnbindFromNakamaManager()
        {
            if (_subscribedManager == null)
                return;

            _subscribedManager.OnMatchJoined -= HandleManagerMatchJoined;
            _subscribedManager.OnMatchPresenceReceived -= HandleMatchPresence;
            _subscribedManager.OnMatchStateReceived -= HandleMatchState;
            _subscribedManager.OnSocketClosed -= HandleSocketClosed;
            _subscribedManager.OnError -= HandleManagerError;
            _subscribedManager = null;
        }

        // ==================== 1. KẾT NỐI & VÀO TRẬN QUA NakamaManager ====================

    /// <summary>Khôi phục session từ chuỗi nakamaAuthToken và kết nối vào phòng đấu mặc định.</summary>
        public Task<bool> ConnectAndJoinMatchAsync(string nakamaAuthToken, string nakamaRefreshToken = "")
        {
            if (string.IsNullOrWhiteSpace(nakamaAuthToken))
            {
                OnMatchError?.Invoke("Thiếu nakamaAuthToken để kết nối Nakama.");
                return Task.FromResult(false);
            }

            var session = Session.Restore(nakamaAuthToken, nakamaRefreshToken ?? string.Empty);
            return ConnectAndJoinMatchAsync(session);
        }

        /// <summary>Kết nối Socket Nakama (nếu chưa mở) và tự động tìm/vào trận theo defaultMode &amp; defaultMapName.</summary>
        public async Task<bool> ConnectAndJoinMatchAsync(ISession session)
        {
            if (session == null)
            {
                OnMatchError?.Invoke("ISession không hợp lệ.");
                return false;
            }

            if (_isConnecting)
            {
                Debug.LogWarning("[NakamaMatchSync] Đang trong quá trình kết nối trận.");
                return false;
            }

            _isConnecting = true;
            try
            {
                BindToNakamaManager();
                var manager = NakamaManager.Instance;

                if (!manager.IsConnected)
                {
                    var ok = await manager.ConnectWithSessionAsync(session);
                    if (!ok)
                        return false;
                }

                var joined = await manager.FindAndJoinMatchAsync(defaultMode, defaultMapName);
                if (joined == null)
                    return false;

                _moveSendTimer = 0f;
                _hasLastSentPosition = false;
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogError($"[NakamaMatchSync] Lỗi vào trận Nakama: {ex}");
                OnMatchError?.Invoke($"Lỗi vào trận Nakama: {ex.Message}");
                return false;
            }
            finally
            {
                _isConnecting = false;
            }
        }

        /// <summary>Rời phòng đấu hiện tại trên Nakama và hủy toàn bộ nhân vật đối thủ (RemotePlayer) trong Scene.</summary>
        public async Task LeaveMatchAndCloseSocketAsync()
        {
            if (NakamaManager.Instance != null)
            {
                await NakamaManager.Instance.LeaveMatchAsync();
            }

            ClearAllRemotePlayers();
        }

        // ==================== 2. GỬI OP_MOVE (20Hz), OP_SHOOT & OP_DMG ====================

        public void SetLocalPlayerTransform(Transform targetTransform)
        {
            localPlayerTransform = targetTransform;
            _hasLastSentPosition = false;
        }

        /// <summary>Gửi tọa độ chân, góc xoay quaternion và vận tốc của Local Player lên Server ở tần số 20Hz (OP_MOVE = 1).</summary>
        private void TickSendLocalMove20Hz()
        {
            if (!IsInMatch || localPlayerTransform == null)
                return;

            var sendInterval = 1f / Mathf.Max(1f, moveSendRateHz);
            _moveSendTimer += Time.deltaTime;
            _timeSinceLastMoveSend += Time.deltaTime;
            if (_moveSendTimer < sendInterval)
                return;

            _moveSendTimer %= sendInterval;

            var rawPos = localPlayerTransform.position;
            if (!MapSafetyBounds.IsFinite(rawPos))
                return;

            var currentPos = MapSpawnPointsRegistry.RootPositionToFeetPosition(rawPos, localPlayerTransform);
            var currentRot = localPlayerTransform.rotation;
            if (!MapSafetyBounds.IsFinite(currentPos) || !IsFiniteQuaternion(currentRot))
                return;

            if (_hasLastSentPosition)
            {
                _computedVelocity = (currentPos - _lastSentPosition) / sendInterval;
                bool posUnchanged = (currentPos - _lastSentPosition).sqrMagnitude < 0.0004f;
                bool rotUnchanged = Quaternion.Angle(currentRot, _lastSentRotation) < 0.8f;
                bool velZero = _computedVelocity.sqrMagnitude < 0.01f;
                if (posUnchanged && rotUnchanged && velZero && _timeSinceLastMoveSend < 0.5f)
                    return;
            }
            else
            {
                _computedVelocity = Vector3.zero;
                _hasLastSentPosition = true;
            }

            if (Interlocked.CompareExchange(ref _isSendingMove, 1, 0) != 0)
                return;

            _lastSentPosition = currentPos;
            _lastSentRotation = currentRot;
            _timeSinceLastMoveSend = 0f;

            var movePayload = new MovePayload
            {
                x = Round2(currentPos.x),
                y = Round2(currentPos.y),
                z = Round2(currentPos.z),
                qx = Round3(currentRot.x),
                qy = Round3(currentRot.y),
                qz = Round3(currentRot.z),
                qw = Round3(currentRot.w),
                vx = Round2(_computedVelocity.x),
                vy = Round2(_computedVelocity.y),
                vz = Round2(_computedVelocity.z),
                ry = Round2(currentRot.eulerAngles.y),
                t = Round2(Time.realtimeSinceStartup)
            };

            var bytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(movePayload));
            _ = SendMoveInternalAsync(bytes);
        }

        private static float Round2(float v) => Mathf.Round(v * 100f) / 100f;
        private static float Round3(float v) => Mathf.Round(v * 1000f) / 1000f;

        private async Task SendMoveInternalAsync(byte[] payloadBytes)
        {
            try
            {
                if (NakamaManager.Instance != null && NakamaManager.Instance.IsInMatch)
                {
                    await NakamaManager.Instance.SendMatchDataAsync(OP_MOVE, payloadBytes);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[NakamaMatchSync] Gửi OP_MOVE thất bại: {ex.Message}");
            }
            finally
            {
                Interlocked.Exchange(ref _isSendingMove, 0);
            }
        }

        /// <summary>Gửi báo cáo bắn trúng đối thủ (OP_DMG = 3) kèm weaponId, isHeadshot và số thứ tự phát bắn seq để Server kiểm duyệt.</summary>
        public async Task SendDamageAsync(string targetUserId, int damage, bool isHeadshot = false, string weaponId = "rifle", int seq = 0)
        {
            if (!IsInMatch)
            {
                Debug.LogWarning("[NakamaMatchSync] Không thể gửi OP_DMG vì chưa vào trận.");
                return;
            }

            if (string.IsNullOrWhiteSpace(targetUserId))
                return;

            var dmgPayload = new DamagePayload
            {
                targetUserId = targetUserId,
                targetId = targetUserId,
                weaponId = string.IsNullOrWhiteSpace(weaponId) ? "rifle" : weaponId,
                hitZone = isHeadshot ? "head" : "body",
                damage = Mathf.Max(0, damage),
                isHeadshot = isHeadshot,
                seq = seq
            };

            var json = JsonUtility.ToJson(dmgPayload);
            try
            {
                await NakamaManager.Instance.SendMatchDataAsync(OP_DMG, json);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[NakamaMatchSync] Gửi OP_DMG thất bại: {ex.Message}");
                OnMatchError?.Invoke($"Gửi sát thương thất bại: {ex.Message}");
            }
        }

        /// <summary>Gửi sự kiện nổ súng (OP_SHOOT = 2) gồm điểm nòng súng, hướng bắn và seq để Server đồng bộ đường đạn và chống hack bắn ảo.</summary>
        public async Task SendShootAsync(Vector3 origin, Vector3 direction, string weaponId = "rifle", int seq = 0)
        {
            if (!IsInMatch || NakamaManager.Instance == null)
                return;

            Vector3 normDir = direction.sqrMagnitude > 0.0001f ? direction.normalized : Vector3.forward;
            var shootPayload = new ShootPayload
            {
                userId = LocalUserId,
                weaponId = string.IsNullOrWhiteSpace(weaponId) ? "rifle" : weaponId,
                ox = origin.x,
                oy = origin.y,
                oz = origin.z,
                dx = normDir.x,
                dy = normDir.y,
                dz = normDir.z,
                seq = seq
            };

            var json = JsonUtility.ToJson(shootPayload);
            try
            {
                await NakamaManager.Instance.SendMatchDataAsync(OP_SHOOT, json);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[NakamaMatchSync] Gửi OP_SHOOT thất bại: {ex.Message}");
            }
        }

        /// <summary>Gửi tin nhắn chat trong trận (OP_CHAT = 8) theo kênh "all" hoặc "team" (2v2), tự lọc xuống dòng và giới hạn 160 ký tự.</summary>
        public async Task SendChatAsync(string text, string channel = "all")
        {
            if (!IsInMatch || NakamaManager.Instance == null || string.IsNullOrWhiteSpace(text))
                return;

            string cleaned = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
            if (string.IsNullOrEmpty(cleaned))
                return;

            if (cleaned.Length > 160)
                cleaned = cleaned.Substring(0, 160);

            string resolvedChannel = string.Equals(channel, "team", StringComparison.OrdinalIgnoreCase) ? "team" : "all";
            var payload = new ChatSendPayload { text = cleaned, channel = resolvedChannel };
            string json = JsonUtility.ToJson(payload);
            try
            {
                await NakamaManager.Instance.SendMatchDataAsync(OP_CHAT, json);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[NakamaMatchSync] Gửi OP_CHAT thất bại: {ex.Message}");
            }
        }

        /// <summary>
        /// [SECURITY FIX] Báo server khẩu súng đang cầm. Server dùng giá trị này
        /// (không dùng weaponId gửi kèm OP_DAMAGE) để tính sát thương và tốc độ bắn.
        /// </summary>
        public async Task SendEquipAsync(string weaponId)
        {
            if (!IsInMatch || NakamaManager.Instance == null || string.IsNullOrWhiteSpace(weaponId))
                return;

            string json = JsonUtility.ToJson(new EquipPayload { weaponId = weaponId.Trim() });
            try
            {
                await NakamaManager.Instance.SendMatchDataAsync(OP_EQUIP, json);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[NakamaMatchSync] Gửi OP_EQUIP thất bại: {ex.Message}");
            }
        }

        /// <summary>Gửi yêu cầu mua súng hoặc giáp (OP_BUY = 9) lên Server kiểm tra tiền và cửa sổ BuyPhase.</summary>
        public async Task SendBuyRequestAsync(string itemType, string itemId)
        {
            if (!IsInMatch || NakamaManager.Instance == null)
                return;

            var payload = new BuyRequestPayload
            {
                itemType = itemType ?? string.Empty,
                itemId = itemId ?? string.Empty
            };
            string json = JsonUtility.ToJson(payload);
            try
            {
                await NakamaManager.Instance.SendMatchDataAsync(OP_BUY, json);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[NakamaMatchSync] Gửi OP_BUY thất bại: {ex.Message}");
            }
        }

        // ==================== 3. XỬ LÝ CALLBACK TỪ NakamaManager (ĐÃ Ở MAIN THREAD) ====================

        private void HandleManagerMatchJoined(IMatch joinedMatch)
        {
            if (joinedMatch == null)
                return;

            SyncExistingPresences(joinedMatch);
            OnMatchJoined?.Invoke(joinedMatch);
        }

        private void SyncExistingPresences(IMatch match)
        {
            if (match == null || match.Presences == null)
                return;

            foreach (var presence in match.Presences)
            {
                if (!IsSelf(presence.UserId))
                {
                    EnsureRemotePlayerSpawned(presence);
                    if (_notifiedJoinedUsers.Add(presence.UserId))
                        OnOpponentJoined?.Invoke(presence);
                }
            }
        }

        private void HandleSocketClosed(string reason)
        {
            ClearAllRemotePlayers();
            OnSocketClosed?.Invoke(reason);
        }

        private void HandleManagerError(string errorMessage)
        {
            OnMatchError?.Invoke(errorMessage);
        }

        /// <summary>Xử lý sự kiện người chơi khác vào/rời phòng (IMatchPresenceEvent) để spawn hoặc hủy mô hình RemotePlayer.</summary>
        private void HandleMatchPresence(IMatchPresenceEvent presenceEvent)
        {
            if (presenceEvent == null)
                return;

            if (presenceEvent.Joins != null)
            {
                foreach (var joined in presenceEvent.Joins)
                {
                    if (IsSelf(joined.UserId))
                        continue;

                    EnsureRemotePlayerSpawned(joined);
                    if (_notifiedJoinedUsers.Add(joined.UserId))
                        OnOpponentJoined?.Invoke(joined);
                }
            }

            if (presenceEvent.Leaves != null)
            {
                foreach (var left in presenceEvent.Leaves)
                {
                    if (IsSelf(left.UserId))
                        continue;

                    RemoveRemotePlayer(left.UserId);
                    OnOpponentLeft?.Invoke(left);
                }
            }
        }

        /// <summary>Bộ định tuyến trung tâm giải mã mọi OpCode (1..10) nhận từ Nakama Server và phát sự kiện tới HUD/Gameplay.</summary>
        private void HandleMatchState(IMatchState matchState)
        {
            if (matchState == null || matchState.State == null || matchState.State.Length == 0)
                return;

            var senderId = matchState.UserPresence != null ? (matchState.UserPresence.UserId ?? string.Empty) : string.Empty;
            var json = Encoding.UTF8.GetString(matchState.State);

            switch (matchState.OpCode)
            {
                case OP_MOVE:
                    if (!string.IsNullOrEmpty(senderId) && IsSelf(senderId))
                        return;
                    ApplyRemoteMovePacket(senderId, json);
                    break;

                case OP_SHOOT:
                    var shootData = JsonUtility.FromJson<ShootPayload>(json);
                    if (shootData != null)
                    {
                        var shooterId = !string.IsNullOrEmpty(shootData.userId) ? shootData.userId : senderId;
                        if (!string.IsNullOrEmpty(shooterId) && IsSelf(shooterId))
                            return;
                        OnShootReceived?.Invoke(shooterId, shootData);
                    }
                    break;

                case OP_DMG:
                    var dmg = JsonUtility.FromJson<DamagePayload>(json);
                    if (dmg != null)
                    {
                        var attacker = !string.IsNullOrEmpty(dmg.attackerId) ? dmg.attackerId : senderId;
                        OnDamageReceived?.Invoke(attacker, dmg);
                    }
                    break;

                case OP_RESPAWN:
                    var respawn = JsonUtility.FromJson<RespawnPayload>(json);
                    if (respawn != null)
                    {
                        ApplyRemoteRespawn(respawn);
                        OnRespawnReceived?.Invoke(respawn);
                    }
                    break;

                case OP_ENDED:
                    OnMatchEndedRawReceived?.Invoke(json);
                    break;

                case OP_STATE_SYNC:
                    OnStateSyncRawReceived?.Invoke(json);
                    break;

                case OP_CHAT:
                    var chat = JsonUtility.FromJson<ChatPayload>(json);
                    if (chat != null)
                    {
                        if (string.IsNullOrEmpty(chat.userId))
                            chat.userId = senderId;
                        OnChatReceived?.Invoke(chat);
                    }
                    break;

                case OP_BUY:
                    var buyResp = JsonUtility.FromJson<BuyResponsePayload>(json);
                    if (buyResp != null)
                    {
                        OnBuyResultReceived?.Invoke(buyResp);
                    }
                    break;

                case OP_EQUIP:
                    var eqPayload = JsonUtility.FromJson<EquipPayload>(json);
                    if (eqPayload != null)
                    {
                        string eqUserId = !string.IsNullOrEmpty(eqPayload.userId) ? eqPayload.userId : senderId;
                        if (!string.IsNullOrEmpty(eqUserId) && !IsSelf(eqUserId) && !string.IsNullOrEmpty(eqPayload.weaponId))
                        {
                            OnEquipReceived?.Invoke(eqUserId, eqPayload.weaponId);
                        }
                    }
                    break;
            }
        }

        // ==================== 4. NỘI SUY VỊ TRÍ ĐỐI THỦ ====================

        /// <summary>Nhận gói OP_MOVE từ đối thủ, kiểm tra tọa độ hợp lệ chống NaN/OOB và cập nhật mục tiêu nội suy (Lerp/Slerp).</summary>
        private void ApplyRemoteMovePacket(string senderUserId, string json)
        {
            var move = JsonUtility.FromJson<MovePayload>(json);
            if (move == null)
                return;

            var effectiveUserId = !string.IsNullOrEmpty(senderUserId) ? senderUserId : move.userId;
            if (string.IsNullOrEmpty(effectiveUserId) || IsSelf(effectiveUserId))
                return;

            if (!_remotePlayers.TryGetValue(effectiveUserId, out var remote))
            {
                remote = CreateRemotePlayerEntry(effectiveUserId, effectiveUserId);
            }

            if (remote.Transform == localPlayerTransform && localPlayerTransform != null)
                return;

            var rawFeetPos = new Vector3(move.x, move.y, move.z);
            if (!IsValidNetworkPosition(rawFeetPos, allowOriginIfInsideBounds: true))
            {
                Debug.LogWarning($"[NakamaMatchSync] Bỏ qua gói OP_MOVE bất hợp lệ cho {effectiveUserId}: {rawFeetPos}");
                return;
            }

            var targetPos = remote.Transform != null
                ? MapSpawnPointsRegistry.FeetPositionToRootPosition(rawFeetPos, remote.Transform)
                : rawFeetPos;
            var targetRot = new Quaternion(move.qx, move.qy, move.qz, move.qw);
            if (!IsFiniteQuaternion(targetRot) ||
                (targetRot.x == 0f && targetRot.y == 0f && targetRot.z == 0f && targetRot.w == 0f))
            {
                float safeYaw = (!float.IsNaN(move.ry) && !float.IsInfinity(move.ry)) ? move.ry : 0f;
                targetRot = Quaternion.Euler(0f, safeYaw, 0f);
            }
            else
            {
                targetRot = Quaternion.Normalize(targetRot);
            }

            Vector3 rawVel = new Vector3(move.vx, move.vy, move.vz);
            if (!MapSafetyBounds.IsFinite(rawVel))
                rawVel = Vector3.zero;

            remote.TargetPosition = targetPos;
            remote.TargetRotation = targetRot;
            remote.Velocity = Vector3.ClampMagnitude(rawVel, 40f);
            remote.LastPacketTime = Time.time;

            if (!remote.HasReceivedMove ||
                (remote.Transform != null && Vector3.Distance(remote.Transform.position, targetPos) > snapDistanceThreshold))
            {
                remote.HasReceivedMove = true;
                if (remote.Transform != null)
                {
                    remote.Transform.SetPositionAndRotation(targetPos, targetRot);
                }
            }
        }

        /// <summary>Xử lý gói OP_RESPAWN cho cả Local Player và Remote Player: dịch chuyển an toàn về điểm spawn đội và đồng bộ HP/Giáp/Súng.</summary>
        private void ApplyRemoteRespawn(RespawnPayload respawn)
        {
            if (respawn == null || string.IsNullOrEmpty(respawn.userId))
                return;

            Vector3 rawServerPos = new Vector3(respawn.x, respawn.y, respawn.z);
            float safeYaw = (!float.IsNaN(respawn.ry) && !float.IsInfinity(respawn.ry)) ? respawn.ry : 0f;
            ResolveSpawnPose(
                respawn.spawnIndex,
                respawn.team,
                rawServerPos,
                Quaternion.Euler(0f, safeYaw, 0f),
                out Vector3 pos,
                out Quaternion rot);

            if (IsSelf(respawn.userId))
            {
                GetHit localGetHit = localPlayerTransform != null
                    ? localPlayerTransform.GetComponent<GetHit>()
                    : FindFirstObjectByType<GetHit>();

                if (localGetHit != null)
                {
                    localGetHit.ApplyServerRespawn(pos, rot, respawn.hp, respawn.armor);
                }
                else if (localPlayerTransform != null)
                {
                    Vector3 rootPos = MapSpawnPointsRegistry.FeetPositionToRootPosition(pos, localPlayerTransform);
                    CharacterController cc = localPlayerTransform.GetComponent<CharacterController>();
                    bool ccEnabled = cc != null && cc.enabled;
                    if (ccEnabled) cc.enabled = false;
                    localPlayerTransform.SetPositionAndRotation(rootPos, rot);
                    if (localPlayerTransform.TryGetComponent<Rigidbody>(out var rb))
                    {
                        rb.position = rootPos;
                        rb.rotation = rot;
                        if (!rb.isKinematic)
                        {
                            rb.linearVelocity = Vector3.zero;
                            rb.angularVelocity = Vector3.zero;
                        }
                    }
                    Physics.SyncTransforms();
                    if (ccEnabled) cc.enabled = true;
                }

                _hasLastSentPosition = false;
                return;
            }

            if (_remotePlayers.TryGetValue(respawn.userId, out var remote))
            {
                Vector3 remoteRootPos = remote.Transform != null
                    ? MapSpawnPointsRegistry.FeetPositionToRootPosition(pos, remote.Transform)
                    : pos;
                remote.TargetPosition = remoteRootPos;
                remote.TargetRotation = rot;
                remote.Velocity = Vector3.zero;
                remote.LastPacketTime = Time.time;
                remote.HasReceivedMove = true;

                if (_remoteIdentities.TryGetValue(respawn.userId, out var identity) && identity != null)
                {
                    identity.ApplyServerRespawn(respawn.hp, remoteRootPos, rot, respawn.armor);
                    if (!string.IsNullOrEmpty(respawn.weaponId))
                    {
                        identity.SetEquippedWeapon(respawn.weaponId);
                    }
                }
                else if (remote.Transform != null)
                {
                    remote.Transform.SetPositionAndRotation(remoteRootPos, rot);
                }
            }
        }

        /// <summary>Quy đổi tọa độ spawn từ Server sang điểm SpawnPointMarker chuẩn trên mặt sàn của Scene (chống rơi xuyên sàn/OOB).</summary>
        public void ResolveSpawnPose(
            int spawnIndex,
            string team,
            Vector3 rawPos,
            Quaternion rawRot,
            out Vector3 resolvedPos,
            out Quaternion resolvedRot)
        {
            if (_spawnRegistry == null)
                _spawnRegistry = FindFirstObjectByType<MapSpawnPointsRegistry>();
            if (_safetyBounds == null)
                _safetyBounds = FindFirstObjectByType<MapSafetyBounds>();

            bool rawValid = IsValidNetworkPosition(rawPos, allowOriginIfInsideBounds: false);
            Vector3 safeFallbackInput = rawValid
                ? rawPos
                : (_safetyBounds != null ? _safetyBounds.playableBounds.center : Vector3.zero);
            Quaternion safeRot = IsFiniteQuaternion(rawRot) ? rawRot : Quaternion.identity;

            if (_spawnRegistry != null &&
                _spawnRegistry.TryResolveSpawnPose(spawnIndex, team, safeFallbackInput, safeRot, localPlayerTransform, out resolvedPos, out resolvedRot))
            {
                if (IsValidNetworkPosition(resolvedPos, allowOriginIfInsideBounds: true))
                    return;
            }

            resolvedPos = SnapSpawnToGround(safeFallbackInput);
            if (!IsValidNetworkPosition(resolvedPos, allowOriginIfInsideBounds: true) && _safetyBounds != null)
            {
                resolvedPos = MapSpawnPointsRegistry.SnapPositionToEnvironmentFloor(
                    new Vector3(_safetyBounds.playableBounds.center.x, _safetyBounds.playableBounds.max.y + 10f, _safetyBounds.playableBounds.center.z),
                    0.08f,
                    localPlayerTransform);
            }
            resolvedRot = safeRot;
        }

        private static bool IsFiniteQuaternion(Quaternion q)
        {
            return !float.IsNaN(q.x) && !float.IsNaN(q.y) && !float.IsNaN(q.z) && !float.IsNaN(q.w) &&
                   !float.IsInfinity(q.x) && !float.IsInfinity(q.y) && !float.IsInfinity(q.z) && !float.IsInfinity(q.w);
        }

        private bool IsValidNetworkPosition(Vector3 pos, bool allowOriginIfInsideBounds)
        {
            if (!MapSafetyBounds.IsFinite(pos))
                return false;

            if (_safetyBounds == null)
                _safetyBounds = FindFirstObjectByType<MapSafetyBounds>();

            bool isDefaultZero = pos.sqrMagnitude < 0.0001f;
            if (isDefaultZero && !allowOriginIfInsideBounds)
                return false;

            if (_safetyBounds != null && !_safetyBounds.IsWithinPlayableBounds(pos))
                return false;

            // Chặn gói tin cực lớn/nhiễu dù scene không có MapSafetyBounds
            if (Mathf.Abs(pos.x) > 5000f || Mathf.Abs(pos.y) > 5000f || Mathf.Abs(pos.z) > 5000f)
                return false;

            return true;
        }

        public Vector3 SnapSpawnToGround(Vector3 rawPos)
        {
            // 1. Ưu tiên điểm spawn đã được kiểm chứng sàn trong MapSpawnPoints / Map1SpawnPoints (nếu khớp XZ)
            GameObject spawnRoot = GameObject.Find("MapSpawnPoints") ?? GameObject.Find("Map1SpawnPoints");
            if (spawnRoot != null)
            {
                Transform rootTr = spawnRoot.transform;
                for (int i = 0; i < rootTr.childCount; i++)
                {
                    Transform marker = rootTr.GetChild(i);
                    Vector2 deltaXZ = new Vector2(marker.position.x - rawPos.x, marker.position.z - rawPos.z);
                    if (deltaXZ.sqrMagnitude <= 2.25f)
                        return marker.position;
                }
            }

            return MapSpawnPointsRegistry.SnapPositionToEnvironmentFloor(rawPos, 0.04f, localPlayerTransform);
        }

        public bool TryGetRemotePlayer(string userId, out RemotePlayerIdentity identity)
        {
            identity = null;
            if (string.IsNullOrWhiteSpace(userId))
                return false;

            if (_remoteIdentities.TryGetValue(userId, out identity) && identity != null)
                return true;

            if (_remotePlayers.TryGetValue(userId, out var remote) && remote.Transform != null)
            {
                identity = remote.Transform.GetComponent<RemotePlayerIdentity>();
                if (identity != null)
                {
                    _remoteIdentities[userId] = identity;
                    return true;
                }
            }

            return false;
        }

        public Transform GetRemotePlayerTransform(string userId)
        {
            if (string.IsNullOrWhiteSpace(userId))
                return null;
            return _remotePlayers.TryGetValue(userId, out var remote) ? remote.Transform : null;
        }

        /// <summary>Nội suy vị trí và góc quay mượt mà (kèm ngoại suy ngắn tối đa 0.10s theo vận tốc) cho tất cả RemotePlayer mỗi frame.</summary>
        private void InterpolateRemotePlayers()
        {
            if (_remotePlayers.Count == 0)
                return;

            var dt = Time.deltaTime;
            var posFactor = 1f - Mathf.Exp(-positionLerpSpeed * dt);
            var rotFactor = 1f - Mathf.Exp(-rotationLerpSpeed * dt);

            foreach (var kvp in _remotePlayers)
            {
                var remote = kvp.Value;
                if (!remote.HasReceivedMove || remote.Transform == null)
                    continue;
                if (remote.Transform == localPlayerTransform && localPlayerTransform != null)
                    continue;

                float age = Time.time - remote.LastPacketTime;
                float elapsedSincePacket = age <= 0.12f ? Mathf.Clamp(age, 0f, maxExtrapolationSeconds) : 0f;
                Vector3 clampedVel = new Vector3(
                    remote.Velocity.x,
                    Mathf.Clamp(remote.Velocity.y, -25f, 25f),
                    remote.Velocity.z);
                Vector3 predictedTarget = remote.TargetPosition + clampedVel * elapsedSincePacket;

                remote.Transform.position = Vector3.Lerp(remote.Transform.position, predictedTarget, posFactor);
                remote.Transform.rotation = Quaternion.Slerp(remote.Transform.rotation, remote.TargetRotation, rotFactor);
            }
        }

        public void RegisterRemotePlayerTransform(string userId, Transform targetTransform)
        {
            if (string.IsNullOrWhiteSpace(userId) || targetTransform == null)
                return;

            var identity = targetTransform.GetComponent<RemotePlayerIdentity>();
            if (identity != null)
            {
                _remoteIdentities[userId] = identity;
            }

            if (_remotePlayers.TryGetValue(userId, out var existing))
            {
                existing.Transform = targetTransform;
                return;
            }

            _remotePlayers[userId] = new RemotePlayerState
            {
                UserId = userId,
                Username = userId,
                Transform = targetTransform
            };
        }

        private void EnsureRemotePlayerSpawned(IUserPresence presence)
        {
            if (presence == null || string.IsNullOrEmpty(presence.UserId))
                return;

            if (!_remotePlayers.ContainsKey(presence.UserId))
            {
                CreateRemotePlayerEntry(presence.UserId, presence.Username);
            }
            else if (_remoteIdentities.TryGetValue(presence.UserId, out var existingId) && existingId != null)
            {
                existingId.SyncStateFromServer(existingId.CurrentHp, presence.Username);
            }
        }

        private RemotePlayerState CreateRemotePlayerEntry(string userId, string username)
        {
            string resolvedName = string.IsNullOrWhiteSpace(username) ? userId : username;
            Transform spawnedTransform = null;
            if (remotePlayerPrefab != null)
            {
                var instance = Instantiate(remotePlayerPrefab, remotePlayersRoot);
                spawnedTransform = instance.transform;

                var identity = instance.GetComponent<RemotePlayerIdentity>();
                if (identity == null)
                    identity = instance.AddComponent<RemotePlayerIdentity>();

                identity.Initialize(userId, resolvedName);
                _remoteIdentities[userId] = identity;
            }

            var entry = new RemotePlayerState
            {
                UserId = userId,
                Username = resolvedName,
                Transform = spawnedTransform
            };

            _remotePlayers[userId] = entry;
            return entry;
        }

        private void RemoveRemotePlayer(string userId)
        {
            if (!_remotePlayers.TryGetValue(userId, out var remote))
                return;

            if (remote.Transform != null && remotePlayerPrefab != null)
            {
                Destroy(remote.Transform.gameObject);
            }

            _remotePlayers.Remove(userId);
            _remoteIdentities.Remove(userId);
            _notifiedJoinedUsers.Remove(userId);
        }

        private void ClearAllRemotePlayers()
        {
            if (remotePlayerPrefab != null)
            {
                foreach (var kvp in _remotePlayers)
                {
                    if (kvp.Value.Transform != null)
                    {
                        Destroy(kvp.Value.Transform.gameObject);
                    }
                }
            }

            _remotePlayers.Clear();
            _remoteIdentities.Clear();
            _notifiedJoinedUsers.Clear();
        }

        private bool IsSelf(string userId)
        {
            return !string.IsNullOrEmpty(LocalUserId) &&
                   string.Equals(userId, LocalUserId, StringComparison.Ordinal);
        }

        // ==================== DTOs & STATE CLASSES ====================

        private sealed class RemotePlayerState
        {
            public string UserId;
            public string Username;
            public Transform Transform;
            public Vector3 TargetPosition;
            public Quaternion TargetRotation = Quaternion.identity;
            public Vector3 Velocity;
            public float LastPacketTime;
            public bool HasReceivedMove;
        }

        [Serializable]
        public sealed class MovePayload
        {
            public string userId;
            public float x;
            public float y;
            public float z;
            public float qx;
            public float qy;
            public float qz;
            public float qw;
            public float vx;
            public float vy;
            public float vz;
            public float ry;
            public float t;
        }

        [Serializable]
        public sealed class DamagePayload
        {
            public string attackerId;
            public string targetId;
            public string targetUserId;
            public string weaponId;
            public string hitZone;
            public int damage;
            public int newHp;
            public bool killed;
            public int attackerKills;
            public int attackerAssists;
            public int attackerScore;
            public int targetDeaths;
            public bool isHeadshot;
            public int newArmor = -1;
            public int armorAbsorbed;
            public bool armorBroken;
            public int attackerMoney = -1;
            public int seq;
        }

        [Serializable]
        public sealed class RespawnPayload
        {
            public string userId;
            public string team;
            public int hp;
            public int armor;
            public string weaponId;
            public float x;
            public float y;
            public float z;
            public float ry;
            public int spawnIndex = -1;
        }

        [Serializable]
        public sealed class ShootPayload
        {
            public string userId;
            public string weaponId;
            public float ox;
            public float oy;
            public float oz;
            public float dx;
            public float dy;
            public float dz;
            public int seq;
        }

        [Serializable]
        private sealed class ChatSendPayload
        {
            public string text;
            public string channel;
        }

        [Serializable]
        public sealed class ChatPayload
        {
            public string userId;
            public string username;
            public string team;
            public string channel;
            public string text;
            public long sentAtUnix;
        }

        [Serializable]
        public sealed class EquipPayload
        {
            public string userId;
            public string weaponId;
        }

        [Serializable]
        private sealed class BuyRequestPayload
        {
            public string itemType;
            public string itemId;
        }

        [Serializable]
        public sealed class BuyResponsePayload
        {
            public bool ok;
            public string itemType;
            public string itemId;
            public int money;
            public int armor;
            public string equippedWeapon;
            public string[] ownedWeapons;
            public string message;
        }
    }
}
