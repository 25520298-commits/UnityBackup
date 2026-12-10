using System;
using System.Collections.Generic;
using UnityEngine;

public class LadderZone : MonoBehaviour
{
    public const string LadderZonePrefix = "LadderClimbZone_";
    public const string LadderBackWallPrefix = "LadderBackWall_";
    public const string SmoothRampPrefix = "SmoothStairRamp_";

    public float topExitY;
    public float bottomY;
    public Vector3 ladderFacingOut = Vector3.back;

    private struct VertexCluster
    {
        public Bounds bounds;
        public List<Vector3> points;
    }

    public static int AutoSetupSceneLadders()
    {
        bool cleared = ClearExistingObjectsWithPrefix(LadderZonePrefix);
        if (ClearExistingObjectsWithPrefix(LadderBackWallPrefix) || cleared)
        {
            Physics.SyncTransforms();
        }

        MeshRenderer[] renderers = FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        int created = 0;
        int ignoreRaycastLayer = LayerMask.NameToLayer("Ignore Raycast");
        int envLayer = LayerMask.NameToLayer("Environment");
        if (envLayer < 0) envLayer = 0;
        PhysicsMaterial zeroFrictionMat = CreateRuntimeZeroFrictionMaterial();

        for (int i = 0; i < renderers.Length; i++)
        {
            MeshRenderer mr = renderers[i];
            if (mr == null || !mr.gameObject.activeInHierarchy) continue;

            string n = mr.gameObject.name;
            if (n.IndexOf("ladder", StringComparison.OrdinalIgnoreCase) < 0) continue;
            if (n.StartsWith(LadderZonePrefix, StringComparison.OrdinalIgnoreCase)) continue;
            if (n.StartsWith(LadderBackWallPrefix, StringComparison.OrdinalIgnoreCase)) continue;

            List<VertexCluster> clusters = BuildWorldClusters(mr, 22f);
            if (clusters.Count == 0)
            {
                Bounds b = mr.bounds;
                if (b.size.y >= 1.5f)
                {
                    CreateLadderZoneObject(created++, n, b, ignoreRaycastLayer, envLayer, zeroFrictionMat);
                }
                continue;
            }

            for (int c = 0; c < clusters.Count; c++)
            {
                Bounds cb = clusters[c].bounds;
                if (cb.size.y < 1.5f) continue;
                CreateLadderZoneObject(created++, n, cb, ignoreRaycastLayer, envLayer, zeroFrictionMat);
            }
        }

        if (created > 0)
        {
            Physics.SyncTransforms();
        }
        return created;
    }

    public static int AutoSetupSmoothStairRamps()
    {
        if (ClearExistingObjectsWithPrefix(SmoothRampPrefix))
        {
            Physics.SyncTransforms();
        }

        int envLayer = LayerMask.NameToLayer("Environment");
        if (envLayer < 0)
        {
            envLayer = 0;
        }
        PhysicsMaterial zeroFrictionMat = CreateRuntimeZeroFrictionMaterial();

        MeshRenderer[] renderers = FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        int created = 0;

        for (int i = 0; i < renderers.Length; i++)
        {
            MeshRenderer mr = renderers[i];
            if (mr == null || !mr.gameObject.activeInHierarchy) continue;

            string n = mr.gameObject.name;
            if (n.IndexOf("stair", StringComparison.OrdinalIgnoreCase) < 0) continue;
            if (n.StartsWith(SmoothRampPrefix, StringComparison.OrdinalIgnoreCase)) continue;

            List<VertexCluster> clusters = BuildWorldClusters(mr, 24f);
            for (int c = 0; c < clusters.Count; c++)
            {
                if (CreateSmoothStairRampObject(created, n, clusters[c], envLayer, zeroFrictionMat))
                {
                    created++;
                }
            }
        }

        if (created > 0)
        {
            Physics.SyncTransforms();
        }
        return created;
    }

    private static PhysicsMaterial CreateRuntimeZeroFrictionMaterial()
    {
        return new PhysicsMaterial("EnvZeroFriction")
        {
            dynamicFriction = 0f,
            staticFriction = 0f,
            bounciness = 0f,
            frictionCombine = PhysicsMaterialCombine.Minimum,
            bounceCombine = PhysicsMaterialCombine.Minimum
        };
    }

    private static void CreateLadderZoneObject(
        int index,
        string sourceName,
        Bounds b,
        int triggerLayer,
        int envLayer,
        PhysicsMaterial zeroFrictionMat)
    {
        bool thinAlongX = b.size.x <= b.size.z;
        float sizeX = thinAlongX ? (Mathf.Max(b.size.x, 0.30f) + 0.55f) : Mathf.Max(0.8f, b.size.x * 0.62f);
        float sizeZ = thinAlongX ? Mathf.Max(0.8f, b.size.z * 0.62f) : (Mathf.Max(b.size.z, 0.30f) + 0.55f);
        float sizeY = b.size.y + 0.6f;

        Vector3 facingOut;
        if (thinAlongX)
            facingOut = new Vector3(b.center.x >= 0f ? -1f : 1f, 0f, 0f);
        else
            facingOut = new Vector3(0f, 0f, b.center.z >= 0f ? -1f : 1f);

        GameObject zoneObj = new GameObject(LadderZonePrefix + index + "_" + sourceName);
        if (triggerLayer >= 0) zoneObj.layer = triggerLayer;
        zoneObj.transform.position = b.center + facingOut * 0.30f;

        BoxCollider box = zoneObj.AddComponent<BoxCollider>();
        box.isTrigger = true;
        box.size = new Vector3(sizeX, sizeY, sizeZ);

        LadderZone lz = zoneObj.AddComponent<LadderZone>();
        lz.bottomY = b.min.y;
        lz.topExitY = b.max.y;
        lz.ladderFacingOut = facingOut;

        // Flat backing BoxCollider flush at ladder back so players/bullets still respect the solid wall
        GameObject backObj = new GameObject(LadderBackWallPrefix + index + "_" + sourceName);
        backObj.layer = envLayer;
        backObj.transform.position = b.center - facingOut * 0.15f;

        BoxCollider backBox = backObj.AddComponent<BoxCollider>();
        backBox.isTrigger = false;
        backBox.sharedMaterial = zeroFrictionMat;
        backBox.size = new Vector3(
            thinAlongX ? 0.45f : Mathf.Max(0.8f, b.size.x),
            Mathf.Max(1f, b.size.y),
            thinAlongX ? Mathf.Max(0.8f, b.size.z) : 0.45f);
    }

    private static bool CreateSmoothStairRampObject(
        int index,
        string sourceName,
        VertexCluster cluster,
        int layer,
        PhysicsMaterial zeroFrictionMat)
    {
        Bounds cb = cluster.bounds;
        List<Vector3> pts = cluster.points;
        if (pts == null || pts.Count < 4) return false;

        float rise = cb.size.y;
        if (rise < 6.0f) return false;

        float lowThreshold = cb.min.y + rise * 0.18f;
        float highThreshold = cb.max.y - rise * 0.18f;

        Vector3 lowSum = Vector3.zero;
        int lowCount = 0;
        Vector3 highSum = Vector3.zero;
        int highCount = 0;

        for (int i = 0; i < pts.Count; i++)
        {
            Vector3 p = pts[i];
            if (p.y <= lowThreshold)
            {
                lowSum += p;
                lowCount++;
            }
            if (p.y >= highThreshold)
            {
                highSum += p;
                highCount++;
            }
        }

        if (lowCount == 0 || highCount == 0) return false;

        Vector3 lowAvg = lowSum / lowCount;
        Vector3 highAvg = highSum / highCount;
        Vector3 horizVec = highAvg - lowAvg;
        horizVec.y = 0f;
        if (horizVec.sqrMagnitude < 0.01f) return false;

        // Snap to dominant cardinal axis if nearly axis-aligned so BoxCollider sits flush between side walls.
        Vector3 horizDir = horizVec.normalized;
        if (Mathf.Abs(horizDir.x) > Mathf.Abs(horizDir.z) * 3f)
        {
            horizDir = new Vector3(Mathf.Sign(horizDir.x), 0f, 0f);
        }
        else if (Mathf.Abs(horizDir.z) > Mathf.Abs(horizDir.x) * 3f)
        {
            horizDir = new Vector3(0f, 0f, Mathf.Sign(horizDir.z));
        }

        Vector3 rightDir = Vector3.Cross(Vector3.up, horizDir).normalized;

        float minS = float.MaxValue;
        float maxS = float.MinValue;
        float minR = float.MaxValue;
        float maxR = float.MinValue;

        for (int i = 0; i < pts.Count; i++)
        {
            Vector3 p = pts[i];
            float s = Vector3.Dot(p, horizDir);
            float r = Vector3.Dot(p, rightDir);
            if (s < minS) minS = s;
            if (s > maxS) maxS = s;
            if (r < minR) minR = r;
            if (r > maxR) maxR = r;
        }

        float horizSpan = maxS - minS;
        float width = maxR - minR;
        if (horizSpan < 0.5f || width < 0.5f) return false;

        float theta = Mathf.Atan2(rise, horizSpan);
        float slopeDeg = theta * Mathf.Rad2Deg;
        if (slopeDeg < 20f || slopeDeg > 58f) return false;
        float sinT = Mathf.Sin(theta);
        float cosT = Mathf.Cos(theta);
        if (sinT < 0.05f) return false;

        Vector3 normalUp = -sinT * horizDir + cosT * Vector3.up;

        // Place ramp top plane slightly proud of step nosings so capsule glides cleanly over steps.
        float maxD = float.MinValue;
        for (int i = 0; i < pts.Count; i++)
        {
            float d = Vector3.Dot(pts[i], normalUp);
            if (d > maxD) maxD = d;
        }
        maxD += 0.08f;

        float sBottom = (cosT * cb.min.y - maxD) / sinT;
        float sTop = (cosT * cb.max.y - maxD) / sinT;

        // Clamp ramp angle <= 39 degrees (strictly <= 40 degrees), keeping top landing anchored
        float maxRad = 39f * Mathf.Deg2Rad;
        if (theta > maxRad)
        {
            theta = maxRad;
            sinT = Mathf.Sin(theta);
            cosT = Mathf.Cos(theta);
            normalUp = -sinT * horizDir + cosT * Vector3.up;
            sBottom = sTop - (rise / Mathf.Tan(theta));
        }

        float rCenter = (minR + maxR) * 0.5f;

        Vector3 pBottom = horizDir * sBottom + Vector3.up * cb.min.y + rightDir * rCenter;
        Vector3 pTop = horizDir * sTop + Vector3.up * cb.max.y + rightDir * rCenter;
        Vector3 slopeVec = pTop - pBottom;
        float slopeLen = slopeVec.magnitude;
        if (slopeLen < 0.5f) return false;

        Vector3 slopeForward = slopeVec / slopeLen;
        float thickness = 0.8f;
        Vector3 midTop = (pBottom + pTop) * 0.5f;

        GameObject rampObj = new GameObject(SmoothRampPrefix + index + "_" + sourceName);
        rampObj.layer = layer;
        rampObj.transform.position = midTop - normalUp * (thickness * 0.5f);
        rampObj.transform.rotation = Quaternion.LookRotation(slopeForward, normalUp);

        BoxCollider box = rampObj.AddComponent<BoxCollider>();
        box.isTrigger = false;
        box.sharedMaterial = zeroFrictionMat;
        box.size = new Vector3(Mathf.Max(0.5f, width - 0.04f), thickness, slopeLen + 0.1f);
        return true;
    }

    private static List<VertexCluster> BuildWorldClusters(MeshRenderer mr, float clusterRadiusXZ)
    {
        List<VertexCluster> clusters = new List<VertexCluster>();
        MeshFilter mf = mr.GetComponent<MeshFilter>();
        if (mf == null || mf.sharedMesh == null || !mf.sharedMesh.isReadable)
        {
            return clusters;
        }

        Vector3[] verts = mf.sharedMesh.vertices;
        if (verts == null || verts.Length == 0)
        {
            return clusters;
        }

        Transform tr = mr.transform;
        float radiusSq = clusterRadiusXZ * clusterRadiusXZ;

        for (int i = 0; i < verts.Length; i++)
        {
            Vector3 wp = tr.TransformPoint(verts[i]);
            int bestCluster = -1;
            float bestDistSq = radiusSq;

            for (int c = 0; c < clusters.Count; c++)
            {
                Vector3 cc = clusters[c].bounds.center;
                float dx = wp.x - cc.x;
                float dz = wp.z - cc.z;
                float dSq = dx * dx + dz * dz;
                if (dSq <= bestDistSq)
                {
                    bestDistSq = dSq;
                    bestCluster = c;
                }
            }

            if (bestCluster >= 0)
            {
                VertexCluster vc = clusters[bestCluster];
                Bounds b = vc.bounds;
                b.Encapsulate(wp);
                vc.bounds = b;
                vc.points.Add(wp);
                clusters[bestCluster] = vc;
            }
            else
            {
                VertexCluster vc = new VertexCluster
                {
                    bounds = new Bounds(wp, Vector3.zero),
                    points = new List<Vector3>(128) { wp }
                };
                clusters.Add(vc);
            }
        }

        return clusters;
    }

    public static bool ClearAllLadderZones()
    {
        bool cleared = ClearExistingObjectsWithPrefix(LadderZonePrefix);
        cleared = ClearExistingObjectsWithPrefix(LadderBackWallPrefix) || cleared;

        LadderZone[] remaining = FindObjectsByType<LadderZone>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < remaining.Length; i++)
        {
            if (remaining[i] == null) continue;
            Collider[] cols = remaining[i].GetComponents<Collider>();
            for (int c = 0; c < cols.Length; c++)
            {
                if (cols[c] != null) cols[c].enabled = false;
            }
            if (Application.isPlaying)
                Destroy(remaining[i].gameObject);
            else
                DestroyImmediate(remaining[i].gameObject);
            cleared = true;
        }

        if (cleared)
            Physics.SyncTransforms();
        return cleared;
    }

    public static bool ClearAllSmoothStairRamps()
    {
        bool cleared = ClearExistingObjectsWithPrefix(SmoothRampPrefix);
        if (cleared)
            Physics.SyncTransforms();
        return cleared;
    }

    private static bool ClearExistingObjectsWithPrefix(string prefix)
    {
        bool removedAny = false;
        Transform[] all = FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < all.Length; i++)
        {
            Transform t = all[i];
            if (t == null) continue;
            if (!t.gameObject.name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;

            Collider[] cols = t.GetComponents<Collider>();
            for (int c = 0; c < cols.Length; c++)
            {
                if (cols[c] != null) cols[c].enabled = false;
            }

            if (Application.isPlaying)
            {
                Destroy(t.gameObject);
            }
            else
            {
                DestroyImmediate(t.gameObject);
            }
            removedAny = true;
        }
        return removedAny;
    }
}
