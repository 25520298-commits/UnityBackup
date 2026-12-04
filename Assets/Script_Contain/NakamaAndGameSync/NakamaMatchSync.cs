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

        [Header("Cấu hình tìm trận mặc định")]
        [SerializeField] private string defaultMode = "deathmatch";
        [SerializeField] private string defaultMapName = "Map1";

        [Header("Đồng bộ & Nội suy (20Hz)")]
        [SerializeField] private float moveSendRateHz = 20f;
        [SerializeField] private float positionLerpSpeed = 14f;
        [SerializeField] private float rotationLerpSpeed = 16f;
        [SerializeField] private float maxExtrapolationSeconds = 0.10f;
        [SerializeField] private float snapDistanceThreshold = 6f;

        [Header("Tham chiếu đối tượng Local & Remote")]
        [SerializeField] private Transform localPlayerTransform;
        [SerializeField] private GameObject remotePlayerPrefab;
        [SerializeField] private Transform remotePlayersRoot;

        private readonly Dictionary<string, RemotePlayerState> _remotePlayers = new Dictionary<string, RemotePlayerState>();

        private NakamaManager _subscribedManager;
        private float _moveSendTimer;
        private Vector3 _lastSentPosition;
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
        public event Action<RespawnPayload> OnRespawnReceived;
        public event Action<string> OnMatchEndedRawReceived;
        public event Action<string> OnStateSyncRawReceived;

        public bool IsInMatch => NakamaManager.Instance != null && NakamaManager.Instance.IsInMatch;
        public string LocalUserId => NakamaManager.Instance != null ? NakamaManager.Instance.LocalUserId : string.Empty;
        public string CurrentMatchId => NakamaManager.Instance != null ? NakamaManager.Instance.CurrentMatchId : string.Empty;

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
            UnbindFromNakamaManager();
            ClearAllRemotePlayers();
        }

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

        private void TickSendLocalMove20Hz()
        {
            if (!IsInMatch || localPlayerTransform == null)
                return;

            var sendInterval = 1f / Mathf.Max(1f, moveSendRateHz);
            _moveSendTimer += Time.deltaTime;
            if (_moveSendTimer < sendInterval)
                return;

            _moveSendTimer %= sendInterval;

            if (Interlocked.CompareExchange(ref _isSendingMove, 1, 0) != 0)
                return;

            var currentPos = localPlayerTransform.position;
            var currentRot = localPlayerTransform.rotation;

            if (_hasLastSentPosition)
            {
                _computedVelocity = (currentPos - _lastSentPosition) / sendInterval;
            }
            else
            {
                _computedVelocity = Vector3.zero;
                _hasLastSentPosition = true;
            }
            _lastSentPosition = currentPos;

            var movePayload = new MovePayload
            {
                x = currentPos.x,
                y = currentPos.y,
                z = currentPos.z,
                qx = currentRot.x,
                qy = currentRot.y,
                qz = currentRot.z,
                qw = currentRot.w,
                vx = _computedVelocity.x,
                vy = _computedVelocity.y,
                vz = _computedVelocity.z,
                ry = currentRot.eulerAngles.y,
                t = Time.realtimeSinceStartup
            };

            var bytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(movePayload));
            _ = SendMoveInternalAsync(bytes);
        }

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

        public async Task SendDamageAsync(string targetUserId, int damage, bool isHeadshot = false, string weaponId = "rifle")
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
                isHeadshot = isHeadshot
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
            }
        }

        // ==================== 4. NỘI SUY VỊ TRÍ ĐỐI THỦ ====================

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

            var targetPos = new Vector3(move.x, move.y, move.z);
            var targetRot = new Quaternion(move.qx, move.qy, move.qz, move.qw);
            if (targetRot.x == 0f && targetRot.y == 0f && targetRot.z == 0f && targetRot.w == 0f)
            {
                targetRot = Quaternion.Euler(0f, move.ry, 0f);
            }
            else
            {
                targetRot = Quaternion.Normalize(targetRot);
            }

            remote.TargetPosition = targetPos;
            remote.TargetRotation = targetRot;
            remote.Velocity = new Vector3(move.vx, move.vy, move.vz);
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

        private void ApplyRemoteRespawn(RespawnPayload respawn)
        {
            if (respawn == null || string.IsNullOrEmpty(respawn.userId))
                return;

            var pos = new Vector3(respawn.x, respawn.y, respawn.z);
            var rot = Quaternion.Euler(0f, respawn.ry, 0f);

            if (IsSelf(respawn.userId))
            {
                if (localPlayerTransform != null)
                {
                    localPlayerTransform.SetPositionAndRotation(pos, rot);
                    _hasLastSentPosition = false;
                }
                return;
            }

            if (_remotePlayers.TryGetValue(respawn.userId, out var remote))
            {
                remote.TargetPosition = pos;
                remote.TargetRotation = rot;
                remote.Velocity = Vector3.zero;
                remote.LastPacketTime = Time.time;
                remote.HasReceivedMove = true;
                if (remote.Transform != null)
                {
                    remote.Transform.SetPositionAndRotation(pos, rot);
                }
            }
        }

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

                var elapsedSincePacket = Mathf.Clamp(Time.time - remote.LastPacketTime, 0f, maxExtrapolationSeconds);
                var predictedTarget = remote.TargetPosition + remote.Velocity * elapsedSincePacket;

                remote.Transform.position = Vector3.Lerp(remote.Transform.position, predictedTarget, posFactor);
                remote.Transform.rotation = Quaternion.Slerp(remote.Transform.rotation, remote.TargetRotation, rotFactor);
            }
        }

        public void RegisterRemotePlayerTransform(string userId, Transform targetTransform)
        {
            if (string.IsNullOrWhiteSpace(userId) || targetTransform == null)
                return;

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
        }

        private RemotePlayerState CreateRemotePlayerEntry(string userId, string username)
        {
            Transform spawnedTransform = null;
            if (remotePlayerPrefab != null)
            {
                var instance = Instantiate(remotePlayerPrefab, remotePlayersRoot);
                instance.name = $"RemotePlayer_{username}_{userId}";
                spawnedTransform = instance.transform;
            }

            var entry = new RemotePlayerState
            {
                UserId = userId,
                Username = string.IsNullOrWhiteSpace(username) ? userId : username,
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
            public int targetDeaths;
            public bool isHeadshot;
        }

        [Serializable]
        public sealed class RespawnPayload
        {
            public string userId;
            public int hp;
            public float x;
            public float y;
            public float z;
            public float ry;
        }
    }
}
