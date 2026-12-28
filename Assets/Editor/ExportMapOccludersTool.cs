using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// [SECURITY FIX] Xuất các khối chắn tầm nhìn (tường, thùng, cột...) của map đang mở
/// ra file Lua để server Nakama kiểm tra line-of-sight khi xử lý OP_DAMAGE.
///
/// Cách dùng: mở scene map (Map1, Map_DesertArena, ...) rồi chọn
///   Tools/Anti-Cheat/Export Map Occluders (Box colliders)
/// Kết quả:
///   NakamaBackend/data/occluders/&lt;TênScene&gt;.json   (dữ liệu từng map)
///   NakamaBackend/data/modules/map_occluders.lua     (gộp tất cả map, server đọc file này)
/// Sau đó chạy: docker compose restart nakama
///
/// Tên scene phải trùng với mapName client gửi khi tìm trận (vd "Map1").
/// </summary>
public static class ExportMapOccludersTool
{
    private const float MinHalfExtent = 0.05f;
    private const float MaxHalfExtent = 150f;

    private static readonly HashSet<string> SkippedLayers = new HashSet<string>
    {
        "Ignore Raycast", "MapBoundary", "Player", "UI"
    };

    [System.Serializable]
    private class OccluderFile
    {
        public string map;
        public List<float> boxes = new List<float>(); // 10 số / khối: cx,cy,cz, hx,hy,hz, qx,qy,qz,qw
    }

    [MenuItem("Tools/Anti-Cheat/Export Map Occluders (Box colliders)", priority = 50)]
    public static void ExportBoxesOnly() => Export(includeMeshBounds: false, showDialog: true);

    [MenuItem("Tools/Anti-Cheat/Export Map Occluders (Box + Mesh bounds)", priority = 51)]
    public static void ExportWithMeshBounds() => Export(includeMeshBounds: true, showDialog: true);

    public static int ExportActiveSceneBoxes(bool showDialog = false) => Export(includeMeshBounds: false, showDialog: showDialog);

    private static int Export(bool includeMeshBounds, bool showDialog = true)
    {
        var scene = EditorSceneManager.GetActiveScene();
        if (string.IsNullOrEmpty(scene.name))
        {
            if (showDialog)
                EditorUtility.DisplayDialog("Export Map Occluders", "Hãy mở và lưu scene map trước.", "OK");
            return -1;
        }

        var file = new OccluderFile { map = scene.name };
        int boxCount = 0, meshCount = 0, skipped = 0;

        foreach (var root in scene.GetRootGameObjects())
        {
            foreach (var col in root.GetComponentsInChildren<Collider>(true))
            {
                if (!ShouldExport(col)) { skipped++; continue; }

                if (col is BoxCollider box)
                {
                    Transform t = box.transform;
                    Vector3 center = t.TransformPoint(box.center);
                    Vector3 lossy = t.lossyScale;
                    Vector3 half = new Vector3(
                        Mathf.Abs(box.size.x * lossy.x) * 0.5f,
                        Mathf.Abs(box.size.y * lossy.y) * 0.5f,
                        Mathf.Abs(box.size.z * lossy.z) * 0.5f);
                    if (!ValidHalf(half)) { skipped++; continue; }
                    AddBox(file, center, half, t.rotation);
                    boxCount++;
                }
                else if (includeMeshBounds && col is MeshCollider)
                {
                    // Mesh collider chỉ xuất được hộp bao (AABB) -> có thể chặn oan ở chỗ dốc/cầu thang.
                    Bounds b = col.bounds;
                    if (!ValidHalf(b.extents)) { skipped++; continue; }
                    AddBox(file, b.center, b.extents, Quaternion.identity);
                    meshCount++;
                }
                else
                {
                    skipped++;
                }
            }
        }

        string siblingDataRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "NakamaBackend", "data"));
        string localDataRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "NakamaBackend", "data"));
        string dataRoot = Directory.Exists(siblingDataRoot) ? siblingDataRoot : localDataRoot;
        string jsonDir = Path.Combine(dataRoot, "occluders");
        string luaPath = Path.Combine(dataRoot, "modules", "map_occluders.lua");
        Directory.CreateDirectory(jsonDir);
        Directory.CreateDirectory(Path.GetDirectoryName(luaPath));

        File.WriteAllText(Path.Combine(jsonDir, scene.name + ".json"), JsonUtility.ToJson(file, true));
        int mapCount = RebuildLuaModule(jsonDir, luaPath);

        string msg = $"Map '{scene.name}': {boxCount} box, {meshCount} mesh bounds, bỏ qua {skipped}.\n" +
                     $"Đã ghi {mapCount} map vào:\n{luaPath}\n\nNhớ chạy: docker compose restart nakama";
        Debug.Log("[ExportMapOccluders] " + msg);
        if (showDialog)
            EditorUtility.DisplayDialog("Export Map Occluders", msg, "OK");
        return boxCount + meshCount;
    }

    private static bool ShouldExport(Collider col)
    {
        if (col == null || !col.enabled || col.isTrigger) return false;
        if (!col.gameObject.activeInHierarchy) return false;
        if (SkippedLayers.Contains(LayerMask.LayerToName(col.gameObject.layer))) return false;
        if (col.GetComponentInParent<Rigidbody>() != null) return false; // vật thể động / nhân vật
        if (col.CompareTag("Player") || col.CompareTag("Bullet") || col.CompareTag("EnemyBullet")) return false;
        return true;
    }

    private static bool ValidHalf(Vector3 h)
    {
        float min = Mathf.Min(h.x, Mathf.Min(h.y, h.z));
        float max = Mathf.Max(h.x, Mathf.Max(h.y, h.z));
        return min >= MinHalfExtent && max <= MaxHalfExtent;
    }

    private static void AddBox(OccluderFile f, Vector3 c, Vector3 h, Quaternion q)
    {
        f.boxes.AddRange(new[] { c.x, c.y, c.z, h.x, h.y, h.z, q.x, q.y, q.z, q.w });
    }

    private static int RebuildLuaModule(string jsonDir, string luaPath)
    {
        var sb = new StringBuilder();
        sb.AppendLine("-- AUTO-GENERATED bởi Assets/Editor/ExportMapOccludersTool.cs. Đừng sửa tay.");
        sb.AppendLine("-- Mỗi khối: { cx, cy, cz, hx, hy, hz, qx, qy, qz, qw } (tâm, nửa kích thước, quaternion)");
        sb.AppendLine("return {");

        int maps = 0;
        foreach (string path in Directory.GetFiles(jsonDir, "*.json"))
        {
            var f = JsonUtility.FromJson<OccluderFile>(File.ReadAllText(path));
            if (f == null || string.IsNullOrEmpty(f.map) || f.boxes == null) continue;

            sb.AppendLine($"    [\"{f.map}\"] = {{");
            for (int i = 0; i + 9 < f.boxes.Count; i += 10)
            {
                sb.Append("        { ");
                for (int k = 0; k < 10; k++)
                {
                    sb.Append(f.boxes[i + k].ToString("0.###", CultureInfo.InvariantCulture));
                    sb.Append(k < 9 ? ", " : " ");
                }
                sb.AppendLine("},");
            }
            sb.AppendLine("    },");
            maps++;
        }

        sb.AppendLine("}");
        File.WriteAllText(luaPath, sb.ToString());
        return maps;
    }
}
