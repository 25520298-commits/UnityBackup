using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Quản lý tập hợp SpawnPointMarker trong Scene PvP (Map1 / Map_DesertArena),
/// cho phép người dùng chỉnh trực tiếp vị trí/góc quay trong Scene và ưu tiên dùng lúc vào trận / hồi sinh.
/// </summary>
public class MapSpawnPointsRegistry : MonoBehaviour
{
    [Header("Map Config")]
    public string mapName = "Map1";
    public bool useSceneSpawnPoints = true;
    public float defaultGroundClearance = 0.04f;

    public List<SpawnPointMarker> GetMarkersForTeam(SpawnPointMarker.SpawnTeam team)
    {
        SpawnPointMarker[] all = GetComponentsInChildren<SpawnPointMarker>(false);
        var teamMarkers = new List<SpawnPointMarker>();
        var soloMarkers = new List<SpawnPointMarker>();
        var anyMarkers = new List<SpawnPointMarker>();

        for (int i = 0; i < all.Length; i++)
        {
            SpawnPointMarker m = all[i];
            if (m == null || !m.gameObject.activeInHierarchy)
                continue;

            anyMarkers.Add(m);
            if (m.team == team)
                teamMarkers.Add(m);
            if (m.team == SpawnPointMarker.SpawnTeam.Solo)
                soloMarkers.Add(m);
        }

        List<SpawnPointMarker> chosen = teamMarkers.Count > 0
            ? teamMarkers
            : (soloMarkers.Count > 0 ? soloMarkers : anyMarkers);

        chosen.Sort((a, b) =>
        {
            int idxCmp = a.spawnIndex.CompareTo(b.spawnIndex);
            return idxCmp != 0 ? idxCmp : a.transform.GetSiblingIndex().CompareTo(b.transform.GetSiblingIndex());
        });

        return chosen;
    }

    public bool TryResolveSpawnPose(
        int serverSpawnIndex,
        string teamName,
        Vector3 serverFallbackPos,
        Quaternion serverFallbackRot,
        Transform ignoreRoot,
        out Vector3 resolvedPos,
        out Quaternion resolvedRot)
    {
        resolvedPos = serverFallbackPos;
        resolvedRot = serverFallbackRot;

        if (!useSceneSpawnPoints)
            return false;

        SpawnPointMarker.SpawnTeam parsedTeam = ParseTeam(teamName);
        List<SpawnPointMarker> markers = GetMarkersForTeam(parsedTeam);
        if (markers.Count == 0)
            return false;

        SpawnPointMarker chosen = null;

        // 1. Khớp đúng spawnIndex server gửi về (nếu có)
        if (serverSpawnIndex >= 0)
        {
            for (int i = 0; i < markers.Count; i++)
            {
                if (markers[i].spawnIndex == serverSpawnIndex)
                {
                    chosen = markers[i];
                    break;
                }
            }

            if (chosen == null)
                chosen = markers[serverSpawnIndex % markers.Count];
        }

        // 2. Fallback theo khoảng cách XZ gần điểm server gửi
        if (chosen == null)
        {
            for (int i = 0; i < markers.Count; i++)
            {
                Vector3 p = markers[i].transform.position;
                Vector2 deltaXZ = new Vector2(p.x - serverFallbackPos.x, p.z - serverFallbackPos.z);
                if (deltaXZ.sqrMagnitude <= 2.25f)
                {
                    chosen = markers[i];
                    break;
                }
            }
        }

        // 3. Fallback deterministic theo tọa độ server để không trùng vị trí nhau
        if (chosen == null)
        {
            int hash = Mathf.Abs(Mathf.RoundToInt(serverFallbackPos.x * 7f + serverFallbackPos.z * 13f));
            chosen = markers[hash % markers.Count];
        }

        float rawClearance = chosen.groundClearance > 0f ? chosen.groundClearance : defaultGroundClearance;
        float clearance = Mathf.Clamp(rawClearance, 0.02f, 0.08f);
        resolvedPos = chosen.autoSnapToGround
            ? SnapPositionToEnvironmentFloor(chosen.transform.position, clearance, ignoreRoot)
            : chosen.transform.position;
        resolvedRot = Quaternion.Euler(0f, chosen.transform.eulerAngles.y, 0f);
        return true;
    }

    /// <summary>
    /// Tính khoảng cách từ gốc Transform (pivot) xuống mặt đáy chân nhân vật (tính theo World Space).
    /// Local Player (Capsule center.y=0, height=2, scale=5) => 5.0m; RemotePlayer (center.y=1.2, height=2.4) => 0.0m.
    /// </summary>
    public static float ComputePivotToFeetOffset(Transform root)
    {
        if (root == null)
            return 0f;

        CapsuleCollider cap = root.GetComponent<CapsuleCollider>();
        if (cap != null && !cap.isTrigger)
        {
            float scaleY = Mathf.Abs(root.lossyScale.y);
            return Mathf.Max(0f, (cap.height * 0.5f - cap.center.y) * scaleY);
        }

        Collider rootCol = root.GetComponent<Collider>();
        if (rootCol != null && !rootCol.isTrigger && rootCol.enabled)
            return Mathf.Max(0f, root.position.y - rootCol.bounds.min.y);

        return 0f;
    }

    public static Vector3 FeetPositionToRootPosition(Vector3 feetWorldPos, Transform root)
    {
        float offset = ComputePivotToFeetOffset(root);
        return new Vector3(feetWorldPos.x, feetWorldPos.y + offset, feetWorldPos.z);
    }

    public static Vector3 RootPositionToFeetPosition(Vector3 rootWorldPos, Transform root)
    {
        float offset = ComputePivotToFeetOffset(root);
        return new Vector3(rootWorldPos.x, rootWorldPos.y - offset, rootWorldPos.z);
    }

    public static SpawnPointMarker.SpawnTeam ParseTeam(string teamName)
    {
        if (string.Equals(teamName, "Red", StringComparison.OrdinalIgnoreCase))
            return SpawnPointMarker.SpawnTeam.Red;
        if (string.Equals(teamName, "Blue", StringComparison.OrdinalIgnoreCase))
            return SpawnPointMarker.SpawnTeam.Blue;
        return SpawnPointMarker.SpawnTeam.Solo;
    }

    public static Vector3 SnapPositionToEnvironmentFloor(Vector3 rawPos, float clearance, Transform ignoreRoot = null)
    {
        if (!MapSafetyBounds.IsFinite(rawPos))
            rawPos = Vector3.zero;

        int envLayer = LayerMask.NameToLayer("Environment");
        int boundaryLayer = LayerMask.NameToLayer("MapBoundary");
        int envMask = envLayer >= 0 ? (1 << envLayer) : ~0;

        if (TryFindWalkableFloor(rawPos, clearance, envMask, boundaryLayer, ignoreRoot, out Vector3 snappedEnv))
            return snappedEnv;

        // Fallback cho các Scene có sàn đặt trên layer Default (ví dụ TestPlace)
        if (envLayer >= 0 && TryFindWalkableFloor(rawPos, clearance, ~0, boundaryLayer, ignoreRoot, out Vector3 snappedAny))
            return snappedAny;

        return rawPos;
    }

    private static bool TryFindWalkableFloor(
        Vector3 rawPos,
        float clearance,
        int layerMask,
        int boundaryLayer,
        Transform ignoreRoot,
        out Vector3 resolvedPoint)
    {
        resolvedPoint = rawPos;
        float probeY = Mathf.Max(rawPos.y + 40f, 80f);
        Vector3 probeOrigin = new Vector3(rawPos.x, probeY, rawPos.z);
        RaycastHit[] hits = Physics.RaycastAll(probeOrigin, Vector3.down, probeY + 80f, layerMask, QueryTriggerInteraction.Ignore);

        if (hits == null || hits.Length == 0)
            return false;

        Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

        float bestDiff = float.MaxValue;
        Vector3 bestPoint = rawPos;
        bool found = false;
        float clampedClearance = Mathf.Clamp(clearance, 0.04f, 0.20f);

        for (int i = 0; i < hits.Length; i++)
        {
            Collider col = hits[i].collider;
            if (col == null) continue;
            if (boundaryLayer >= 0 && col.gameObject.layer == boundaryLayer)
                continue;
            if (string.Equals(col.gameObject.name, "CeilingWall", StringComparison.OrdinalIgnoreCase))
                continue;
            if (ignoreRoot != null && (col.transform == ignoreRoot || col.transform.IsChildOf(ignoreRoot)))
                continue;
            if (col.GetComponentInParent<RemotePlayerIdentity>() != null ||
                col.GetComponentInParent<EnemyController>() != null ||
                col.GetComponentInParent<Controller>() != null)
                continue;
            if (col.CompareTag("Bullet") || col.CompareTag("EnemyBullet"))
                continue;
            if (Vector3.Angle(hits[i].normal, Vector3.up) > 35f)
                continue;

            float diff = Mathf.Abs(hits[i].point.y - rawPos.y);
            if (!found || diff < bestDiff)
            {
                bestDiff = diff;
                bestPoint = hits[i].point + Vector3.up * clampedClearance;
                found = true;
            }
        }

        if (!found)
            return false;

        resolvedPoint = bestPoint;
        return true;
    }
}
