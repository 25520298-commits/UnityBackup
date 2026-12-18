using UnityEngine;

/// <summary>
/// Vùng an toàn chống Out-of-Bounds (OOB) cho toàn bộ Scene gameplay (Map1, Map_DesertArena, TestPlace...):
/// Theo dõi mỗi FixedUpdate: nếu Player bị tọa độ NaN/Infinity, rơi dưới killFloorY, văng quá trần maxY
/// hoặc vượt ngoài playableBounds XZ -> lập tức đưa về điểm Spawn an toàn có kiểm chứng mặt sàn,
/// reset vận tốc và đồng bộ Physics.SyncTransforms().
/// </summary>
public class MapSafetyBounds : MonoBehaviour
{
    [Header("Playable Arena Bounds")]
    public Bounds playableBounds = new Bounds(new Vector3(0f, 15f, 0f), new Vector3(140f, 60f, 140f));
    public float killFloorY = -12f;
    public float maxCeilingMargin = 25f;
    public float boundaryMargin = 6f;

    private Controller _playerController;
    private GetHit _playerGetHit;
    private Rigidbody _playerRb;
    private CharacterController _playerCc;
    private MapSpawnPointsRegistry _spawnRegistry;
    private Vector3 _lastValidGroundedPos;
    private bool _hasLastValidPos;
    private float _lastRecoverTime = -10f;

    public static MapSafetyBounds EnsureAttachedInScene(Controller playerController)
    {
        MapSafetyBounds existing = FindFirstObjectByType<MapSafetyBounds>();
        if (existing != null)
            return existing;

        var guardGo = new GameObject("MapSafetyBounds_AutoGuard");
        var guard = guardGo.AddComponent<MapSafetyBounds>();
        guard.AutoConfigureFromSceneGeometry(playerController);
        return guard;
    }

    public void ConfigureBounds(Bounds arenaBounds)
    {
        playableBounds = arenaBounds;
        killFloorY = Mathf.Min(-12f, arenaBounds.min.y - 10f);
    }

    public void AutoConfigureFromSceneGeometry(Controller playerController)
    {
        Bounds combined = default;
        bool hasAny = false;

        Collider[] allCols = FindObjectsByType<Collider>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < allCols.Length; i++)
        {
            Collider c = allCols[i];
            if (c == null || c.isTrigger) continue;
            if (playerController != null && (c.transform == playerController.transform || c.transform.IsChildOf(playerController.transform)))
                continue;
            if (c.GetComponentInParent<EnemyController>() != null || c.GetComponentInParent<RemotePlayerIdentity>() != null)
                continue;
            if (c.CompareTag("Bullet") || c.CompareTag("EnemyBullet"))
                continue;

            Bounds cb = c.bounds;
            if (cb.size.sqrMagnitude < 0.01f) continue;

            if (!hasAny)
            {
                combined = cb;
                hasAny = true;
            }
            else
            {
                combined.Encapsulate(cb);
            }
        }

        if (hasAny)
        {
            Vector3 minSize = new Vector3(
                Mathf.Max(combined.size.x, 40f),
                Mathf.Max(combined.size.y, 35f),
                Mathf.Max(combined.size.z, 40f));
            playableBounds = new Bounds(combined.center, minSize);
            killFloorY = Mathf.Min(-12f, combined.min.y - 8f);
        }
        else if (playerController != null)
        {
            playableBounds = new Bounds(playerController.transform.position + Vector3.up * 10f, new Vector3(140f, 60f, 140f));
            killFloorY = playerController.transform.position.y - 15f;
        }
    }

    public static bool IsFinite(Vector3 v)
    {
        return !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z) &&
               !float.IsInfinity(v.x) && !float.IsInfinity(v.y) && !float.IsInfinity(v.z);
    }

    public bool IsWithinPlayableBounds(Vector3 pos)
    {
        if (!IsFinite(pos))
            return false;

        if (pos.y < killFloorY)
            return false;

        float maxY = playableBounds.max.y + Mathf.Max(10f, maxCeilingMargin);
        if (pos.y > maxY)
            return false;

        if (pos.x < playableBounds.min.x - boundaryMargin ||
            pos.x > playableBounds.max.x + boundaryMargin ||
            pos.z < playableBounds.min.z - boundaryMargin ||
            pos.z > playableBounds.max.z + boundaryMargin)
        {
            return false;
        }

        return true;
    }

    private void FixedUpdate()
    {
        if (_playerController == null)
            _playerController = FindFirstObjectByType<Controller>();

        if (_playerController == null)
            return;

        if (_playerGetHit == null)
            _playerGetHit = _playerController.GetComponent<GetHit>();

        Vector3 pos = _playerController.transform.position;
        bool invalidNumber = !IsFinite(pos);

        if (_playerGetHit != null && _playerGetHit.IsDead && !invalidNumber)
            return;

        if (!invalidNumber && IsWithinPlayableBounds(pos))
        {
            if (_playerController.IsGrounded)
            {
                _lastValidGroundedPos = pos;
                _hasLastValidPos = true;
            }
            return;
        }

        if (Time.time - _lastRecoverTime < 0.2f && !invalidNumber)
            return;

        _lastRecoverTime = Time.time;
        string reason = invalidNumber
            ? "NaN/Infinity"
            : (pos.y < killFloorY ? $"Y<{killFloorY:F1}" : (pos.y > playableBounds.max.y + maxCeilingMargin ? "AboveCeiling" : "OutsideXZ"));

        RecoverPlayerToSafeSpawn(pos, reason);
    }

    private void RecoverPlayerToSafeSpawn(Vector3 fromPos, string reason)
    {
        if (_spawnRegistry == null)
            _spawnRegistry = FindFirstObjectByType<MapSpawnPointsRegistry>();

        Vector3 safePos = Vector3.zero;
        Quaternion safeRot = _playerController.transform.rotation;
        if (!IsFinite(safeRot.eulerAngles))
            safeRot = Quaternion.identity;

        bool found = false;
        Vector3 refPoint = IsFinite(fromPos) ? fromPos : playableBounds.center;

        if (_spawnRegistry != null)
        {
            var markers = _spawnRegistry.GetMarkersForTeam(SpawnPointMarker.SpawnTeam.Solo);
            if (markers.Count > 0)
            {
                SpawnPointMarker nearest = markers[0];
                float bestSq = (nearest.transform.position - refPoint).sqrMagnitude;
                for (int i = 1; i < markers.Count; i++)
                {
                    float sq = (markers[i].transform.position - refPoint).sqrMagnitude;
                    if (sq < bestSq)
                    {
                        bestSq = sq;
                        nearest = markers[i];
                    }
                }

                Vector3 feetPos = MapSpawnPointsRegistry.SnapPositionToEnvironmentFloor(
                    nearest.transform.position,
                    0.12f,
                    _playerController.transform);
                safePos = MapSpawnPointsRegistry.FeetPositionToRootPosition(feetPos, _playerController.transform);
                safeRot = Quaternion.Euler(0f, nearest.transform.eulerAngles.y, 0f);
                found = IsFinite(safePos);
            }
        }

        if (!found && _playerGetHit != null && _playerGetHit.spawnPoint != null && IsFinite(_playerGetHit.spawnPoint.position))
        {
            Vector3 feetPos = MapSpawnPointsRegistry.SnapPositionToEnvironmentFloor(
                _playerGetHit.spawnPoint.position,
                0.12f,
                _playerController.transform);
            safePos = MapSpawnPointsRegistry.FeetPositionToRootPosition(feetPos, _playerController.transform);
            safeRot = Quaternion.Euler(0f, _playerGetHit.spawnPoint.eulerAngles.y, 0f);
            found = IsFinite(safePos);
        }

        if (!found && _hasLastValidPos && IsWithinPlayableBounds(_lastValidGroundedPos))
        {
            Vector3 feetPos = MapSpawnPointsRegistry.SnapPositionToEnvironmentFloor(
                MapSpawnPointsRegistry.RootPositionToFeetPosition(_lastValidGroundedPos, _playerController.transform),
                0.12f,
                _playerController.transform);
            safePos = MapSpawnPointsRegistry.FeetPositionToRootPosition(feetPos, _playerController.transform);
            found = IsFinite(safePos);
        }

        if (!found)
        {
            Vector3 centerProbe = new Vector3(playableBounds.center.x, playableBounds.max.y + 15f, playableBounds.center.z);
            Vector3 feetPos = MapSpawnPointsRegistry.SnapPositionToEnvironmentFloor(centerProbe, 0.15f, _playerController.transform);
            safePos = MapSpawnPointsRegistry.FeetPositionToRootPosition(feetPos, _playerController.transform);
        }

        if (_playerCc == null)
            _playerCc = _playerController.GetComponent<CharacterController>();
        if (_playerRb == null)
            _playerRb = _playerController.GetComponent<Rigidbody>();

        bool ccWasEnabled = _playerCc != null && _playerCc.enabled;
        if (ccWasEnabled)
            _playerCc.enabled = false;

        _playerController.transform.SetPositionAndRotation(safePos, safeRot);

        if (_playerRb != null)
        {
            _playerRb.position = safePos;
            _playerRb.rotation = safeRot;
            if (!_playerRb.isKinematic)
            {
                _playerRb.linearVelocity = Vector3.zero;
                _playerRb.angularVelocity = Vector3.zero;
            }
        }

        Physics.SyncTransforms();

        if (ccWasEnabled)
            _playerCc.enabled = true;

        _playerController.ResetMovementState();

        Debug.LogWarning($"[MapSafetyBounds] Phát hiện OOB ({reason}) tại {fromPos} -> đã hồi phục về vị trí an toàn {safePos}.");
    }
}
