#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Editor tool xuất Model 3D Tactical Armor Vest thành Mesh/Material/Prefab riêng
/// để xem trực tiếp trong Project và tùy biến (ngoài việc TacticalArmorVisual tự gắn lúc runtime).
/// </summary>
public static class CreateTacticalArmorTool
{
    private const string MeshDir = "Assets/Art/Characters/SweetPotato/Meshes";
    private const string MatDir = "Assets/Art/Characters/SweetPotato/Materials";
    private const string PrefabDir = "Assets/Prefab/Equipment";

    private const string VestMeshPath = MeshDir + "/TacticalArmorVestShell.asset";
    private const string KevlarMatPath = MatDir + "/TacticalArmorKevlar.mat";
    private const string PlateMatPath = MatDir + "/TacticalArmorPlate.mat";
    private const string TrimMatPath = MatDir + "/TacticalArmorTrim.mat";
    private const string ArmorPrefabPath = PrefabDir + "/TacticalArmorVest.prefab";

    [MenuItem("Tools/Character/Build Tactical Armor Vest Prefab", priority = 25)]
    public static void BuildTacticalArmorPrefab()
    {
        Directory.CreateDirectory(MeshDir);
        Directory.CreateDirectory(MatDir);
        Directory.CreateDirectory(PrefabDir);

        Mesh vestMesh = SaveOrUpdateMeshAsset(TacticalArmorVisual.BuildContouredVestMesh(), VestMeshPath);
        Material kevlarMat = SaveOrUpdateMaterialAsset(
            TacticalArmorVisual.CreateLitMaterial("TacticalArmorKevlar", new Color(0.145f, 0.169f, 0.212f, 1f), 0.18f, 0.34f, Color.black),
            KevlarMatPath);
        Material plateMat = SaveOrUpdateMaterialAsset(
            TacticalArmorVisual.CreateLitMaterial("TacticalArmorPlate", new Color(0.098f, 0.122f, 0.157f, 1f), 0.52f, 0.56f, Color.black),
            PlateMatPath);
        Material trimMat = SaveOrUpdateMaterialAsset(
            TacticalArmorVisual.CreateLitMaterial("TacticalArmorTrim", new Color(0.220f, 0.741f, 0.973f, 1f), 0.25f, 0.78f, new Color(0.220f, 0.741f, 0.973f, 1f) * 1.45f),
            TrimMatPath);

        var root = new GameObject("TacticalArmorVest");
        try
        {
            TacticalArmorVisual armorComp = root.AddComponent<TacticalArmorVisual>();
            TacticalArmorVisual.BuildArmorHierarchy(
                root.transform,
                vestMesh,
                kevlarMat,
                plateMat,
                trimMat,
                out GameObject modelRoot,
                out Renderer[] trimRenderers,
                out ParticleSystem breakVfx);

            // Bật sẵn để xem ngay trong Prefab preview
            if (modelRoot != null)
                modelRoot.SetActive(true);

            var so = new SerializedObject(armorComp);
            so.FindProperty("armorModelRoot").objectReferenceValue = modelRoot;
            SerializedProperty trimsProp = so.FindProperty("trimRenderers");
            trimsProp.arraySize = trimRenderers != null ? trimRenderers.Length : 0;
            for (int i = 0; i < trimsProp.arraySize; i++)
                trimsProp.GetArrayElementAtIndex(i).objectReferenceValue = trimRenderers[i];
            so.FindProperty("armorBreakVfx").objectReferenceValue = breakVfx;
            so.ApplyModifiedPropertiesWithoutUndo();

            GameObject savedPrefab = PrefabUtility.SaveAsPrefabAsset(root, ArmorPrefabPath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            if (savedPrefab != null)
                Selection.activeObject = savedPrefab;

            Debug.Log($"<color=#7CFF9B>[CreateTacticalArmorTool] Đã tạo Model Giáp 3D tại '{ArmorPrefabPath}' (Mesh: {VestMeshPath}).</color>");
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    private static Mesh SaveOrUpdateMeshAsset(Mesh sourceMesh, string assetPath)
    {
        Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
        if (existing != null)
        {
            EditorUtility.CopySerialized(sourceMesh, existing);
            EditorUtility.SetDirty(existing);
            Object.DestroyImmediate(sourceMesh);
            return existing;
        }

        AssetDatabase.CreateAsset(sourceMesh, assetPath);
        return AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
    }

    private static Material SaveOrUpdateMaterialAsset(Material sourceMat, string assetPath)
    {
        Material existing = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
        if (existing != null)
        {
            EditorUtility.CopySerialized(sourceMat, existing);
            EditorUtility.SetDirty(existing);
            Object.DestroyImmediate(sourceMat);
            return existing;
        }

        AssetDatabase.CreateAsset(sourceMat, assetPath);
        return AssetDatabase.LoadAssetAtPath<Material>(assetPath);
    }
}
#endif