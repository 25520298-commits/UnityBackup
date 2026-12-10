using UnityEngine;

/// <summary>
/// Vùng an toàn dưới chân và ngoài ranh giới map PvP:
/// nếu Player bị kẹt/rơi vượt quá giới hạn (Y < killFloorY hoặc ngoài Bounds XZ),
/// tự động đưa về điểm Spawn an toàn gần nhất và xóa vận tốc rơi.
/// </summary>
public class MapSafetyBounds : MonoBehaviour
{
    [Header("Playable Arena Bounds")]
    public Bounds playableBounds = new Bounds(new Vector3(0f, 15f, 0f), new Vector3(140f, 60f, 140f));
    public float killFloorY = -12f;
    public float boundaryMargin = 6f;

    private Controller _playerController;
    private GetHit _playerGetHit;
    private Rigidbody _playerRb;
    private MapSpawnPointsRegistry _spawnRegistry;

    public void ConfigureBounds(Bounds arenaBounds)
    {
        playableBounds = arenaBounds;
        killFloorY = Mathf.Min(-12f, arenaBounds.min.y - 10f);
    }

    private void Update()
    {
        if (_playerController == null)
            _playerController = FindFirstObjectByType<Controller>();

        if (_playerController == null)
            return;

        if (_playerGetHit == null)
            _playerGetHit = _playerController.GetComponent<GetHit>();

        if (_playerGetHit != null && _playerGetHit.IsDead)
            return;

        Vector3 pos = _playerController.transform.position;
        bool belowFloor = pos.y < killFloorY;
        bool outXZ =
            pos.x < playableBounds.min.x - boundaryMargin ||
            pos.x > playableBounds.max.x + boundaryMargin ||
            pos.z < playableBounds.min.z - boundaryMargin ||
            pos.z > playableBounds.max.z + boundaryMargin;

        if (!belowFloor && !outXZ)
            return;

        RecoverPlayerToSafeSpawn(pos);
    }

    private void RecoverPlayerToSafeSpawn(Vector3 fromPos)
    {
        if (_spawnRegistry == null)
            _spawnRegistry = FindFirstObjectByType<MapSpawnPointsRegistry>();

        Vector3 safePos = Vector3.zero;
        Quaternion safeRot = _playerController.transform.rotation;
        bool found = false;

        if (_spawnRegistry != null)
        {
            var markers = _spawnRegistry.GetMarkersForTeam(SpawnPointMarker.SpawnTeam.Solo);
            if (markers.Count > 0)
            {
                SpawnPointMarker nearest = markers[0];
                float bestSq = (nearest.transform.position - fromPos).sqrMagnitude;
                for (int i = 1; i < markers.Count; i++)
                {
                    float sq = (markers[i].transform.position - fromPos).sqrMagnitude;
                    if (sq < bestSq)
                    {
                        bestSq = sq;
                        nearest = markers[i];
                    }
                }

                Vector3 feetPos = MapSpawnPointsRegistry.SnapPositionToEnvironmentFloor(
                    nearest.transform.position,
                    0.04f,
                    _playerController.transform);
                safePos = MapSpawnPointsRegistry.FeetPositionToRootPosition(feetPos, _playerController.transform);
                safeRot = Quaternion.Euler(0f, nearest.transform.eulerAngles.y, 0f);
                found = true;
            }
        }

        if (!found)
        {
            Vector3 centerProbe = new Vector3(playableBounds.center.x, playableBounds.max.y + 15f, playableBounds.center.z);
            Vector3 feetPos = MapSpawnPointsRegistry.SnapPositionToEnvironmentFloor(centerProbe, 0.04f, _playerController.transform);
            safePos = MapSpawnPointsRegistry.FeetPositionToRootPosition(feetPos, _playerController.transform);
        }

        _playerController.transform.SetPositionAndRotation(safePos, safeRot);
        if (_playerRb == null)
            _playerRb = _playerController.GetComponent<Rigidbody>();
        if (_playerRb != null)
        {
            _playerRb.position = safePos;
            _playerRb.rotation = safeRot;
            _playerRb.linearVelocity = Vector3.zero;
            _playerRb.angularVelocity = Vector3.zero;
        }

        Debug.LogWarning($"[MapSafetyBounds] Player vượt biên tại {fromPos} -> đã đưa về vị trí an toàn {safePos}.");
    }
}
