using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Tạo và điều khiển Model 3D Giáp chiến thuật (Tactical Armor Vest) ôm sát thân củ khoai lang.
/// Tự gắn vào bodyTransform để đồng bộ toàn bộ animation chạy/nhún/nhảy/chết ở cả Local & Remote Player.
/// </summary>
public class TacticalArmorVisual : MonoBehaviour
{
    private static readonly Color ColKevlarDark = new Color(0.145f, 0.169f, 0.212f, 1f);   // #252B36
    private static readonly Color ColPlateMetal = new Color(0.098f, 0.122f, 0.157f, 1f);   // #191F28
    private static readonly Color ColPouchAccent = new Color(0.204f, 0.235f, 0.290f, 1f);  // #343C4A
    private static readonly Color ColTrimFull = new Color(0.220f, 0.741f, 0.973f, 1f);     // #38BDF8
    private static readonly Color ColTrimDamaged = new Color(0.961f, 0.620f, 0.043f, 1f);  // #F59E0B
    private static readonly Color ColHitFlash = new Color(0.85f, 0.97f, 1f, 1f);

    private static readonly int BaseColorProp = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorProp = Shader.PropertyToID("_Color");
    private static readonly int EmissionColorProp = Shader.PropertyToID("_EmissionColor");

    [SerializeField] private GameObject armorModelRoot;
    [SerializeField] private Renderer[] trimRenderers;
    [SerializeField] private ParticleSystem armorBreakVfx;

    private MaterialPropertyBlock _trimMpb;
    private Color _currentTrimColor = ColTrimFull;
    private Coroutine _flashRoutine;
    private bool _built;
    private bool _hasExplicitState;

    public static TacticalArmorVisual EnsureAttached(Transform characterRoot)
    {
        if (characterRoot == null)
            return null;

        TacticalArmorVisual existing = characterRoot.GetComponentInChildren<TacticalArmorVisual>(true);
        if (existing != null)
        {
            existing.EnsureBuilt();
            return existing;
        }

        Transform attachParent = null;
        SweetPotatoVisualController visualCtrl = characterRoot.GetComponentInChildren<SweetPotatoVisualController>(true);
        if (visualCtrl != null)
        {
            attachParent = visualCtrl.bodyTransform != null ? visualCtrl.bodyTransform : visualCtrl.transform;
        }
        else
        {
            Transform bodyMesh = characterRoot.Find("BodyMesh");
            attachParent = bodyMesh != null ? bodyMesh : characterRoot;
        }

        GameObject rootGo = new GameObject("TacticalArmorRoot");
        rootGo.transform.SetParent(attachParent, false);
        rootGo.transform.localPosition = Vector3.zero;
        rootGo.transform.localRotation = Quaternion.identity;
        rootGo.transform.localScale = Vector3.one;

        TacticalArmorVisual armorVis = rootGo.AddComponent<TacticalArmorVisual>();
        armorVis.EnsureBuilt();
        return armorVis;
    }

    private void Awake()
    {
        EnsureBuilt();
        if (!_hasExplicitState && armorModelRoot != null)
            armorModelRoot.SetActive(false);
    }

    public void EnsureBuilt()
    {
        if (_built && armorModelRoot != null)
            return;

        _built = true;
        if (_trimMpb == null)
            _trimMpb = new MaterialPropertyBlock();

        if (armorModelRoot != null && trimRenderers != null && trimRenderers.Length > 0)
            return;

        BuildArmorHierarchy(
            transform,
            BuildContouredVestMesh(),
            CreateLitMaterial("RuntimeArmorKevlar", ColKevlarDark, metallic: 0.18f, smoothness: 0.34f, emission: Color.black),
            CreateLitMaterial("RuntimeArmorPlate", ColPlateMetal, metallic: 0.52f, smoothness: 0.56f, emission: Color.black),
            CreateLitMaterial("RuntimeArmorTrim", ColTrimFull, metallic: 0.25f, smoothness: 0.78f, emission: ColTrimFull * 1.45f),
            out armorModelRoot,
            out trimRenderers,
            out armorBreakVfx);

        armorModelRoot.SetActive(false);
    }

    public void SetArmorState(int currentArmor, int maxArmor = 50, bool playBreakVfx = false)
    {
        EnsureBuilt();
        _hasExplicitState = true;

        bool hasArmor = currentArmor > 0;
        if (armorModelRoot != null && armorModelRoot.activeSelf != hasArmor)
            armorModelRoot.SetActive(hasArmor);

        if (hasArmor)
        {
            float ratio = maxArmor > 0 ? Mathf.Clamp01((float)currentArmor / maxArmor) : 1f;
            _currentTrimColor = ratio < 0.42f
                ? Color.Lerp(ColTrimDamaged, ColTrimFull, ratio / 0.42f)
                : ColTrimFull;
            ApplyTrimColor(_currentTrimColor, 1.45f);
        }
        else if (playBreakVfx)
        {
            PlayArmorBreakVfx();
        }
    }

    public void PlayArmorHitFlash()
    {
        EnsureBuilt();
        if (armorModelRoot == null || !armorModelRoot.activeInHierarchy)
            return;

        if (_flashRoutine != null)
            StopCoroutine(_flashRoutine);
        _flashRoutine = StartCoroutine(HitFlashRoutine());
    }

    public void PlayArmorBreakVfx()
    {
        EnsureBuilt();
        if (armorBreakVfx != null)
        {
            armorBreakVfx.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            armorBreakVfx.Emit(18);
        }
    }

    private IEnumerator HitFlashRoutine()
    {
        ApplyTrimColor(ColHitFlash, 2.8f);
        yield return new WaitForSeconds(0.11f);
        ApplyTrimColor(_currentTrimColor, 1.45f);
        _flashRoutine = null;
    }

    private void ApplyTrimColor(Color col, float emissionIntensity)
    {
        if (trimRenderers == null) return;
        if (_trimMpb == null) _trimMpb = new MaterialPropertyBlock();

        for (int i = 0; i < trimRenderers.Length; i++)
        {
            Renderer r = trimRenderers[i];
            if (r == null) continue;
            r.GetPropertyBlock(_trimMpb);
            _trimMpb.SetColor(BaseColorProp, col);
            _trimMpb.SetColor(ColorProp, col);
            _trimMpb.SetColor(EmissionColorProp, col * emissionIntensity);
            r.SetPropertyBlock(_trimMpb);
        }
    }

    // ==================== SHARED GEOMETRY & MATERIAL BUILDERS (CŨNG DÙNG CHO EDITOR TOOL) ====================

    public static void BuildArmorHierarchy(
        Transform root,
        Mesh contouredVestMesh,
        Material kevlarMat,
        Material plateMat,
        Material trimMat,
        out GameObject modelRoot,
        out Renderer[] outTrimRenderers,
        out ParticleSystem outBreakVfx)
    {
        Transform existingModel = root.Find("ArmorModel");
        if (existingModel != null)
            DestroyImmediateSafe(existingModel.gameObject);

        modelRoot = new GameObject("ArmorModel");
        modelRoot.transform.SetParent(root, false);
        modelRoot.transform.localPosition = Vector3.zero;
        modelRoot.transform.localRotation = Quaternion.identity;
        modelRoot.transform.localScale = Vector3.one;

        var trimList = new List<Renderer>();

        // 1. Thân áo Kevlar ôm sát dáng củ khoai (y = 0.40 -> 1.04)
        var vestShell = new GameObject("KevlarVestShell", typeof(MeshFilter), typeof(MeshRenderer));
        vestShell.transform.SetParent(modelRoot.transform, false);
        vestShell.GetComponent<MeshFilter>().sharedMesh = contouredVestMesh;
        var vestMr = vestShell.GetComponent<MeshRenderer>();
        vestMr.sharedMaterial = kevlarMat;
        vestMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;

        // 2. Tấm giáp ngực trước (+Z) & viền lõi năng lượng
        CreatePart("FrontChestPlate", PrimitiveType.Cube, modelRoot.transform,
            new Vector3(0f, 0.74f, 0.425f), Quaternion.Euler(-4f, 0f, 0f), new Vector3(0.46f, 0.42f, 0.08f), plateMat);
        CreatePart("FrontUpperBevel", PrimitiveType.Cube, modelRoot.transform,
            new Vector3(0f, 0.94f, 0.39f), Quaternion.Euler(-16f, 0f, 0f), new Vector3(0.36f, 0.14f, 0.07f), plateMat);
        Renderer frontTrim = CreatePart("TrimFrontCore", PrimitiveType.Cube, modelRoot.transform,
            new Vector3(0f, 0.76f, 0.468f), Quaternion.Euler(-4f, 0f, 0f), new Vector3(0.30f, 0.055f, 0.025f), trimMat);
        trimList.Add(frontTrim);

        // 3. Tấm giáp lưng sau (-Z) & cột sống
        CreatePart("BackSpinePlate", PrimitiveType.Cube, modelRoot.transform,
            new Vector3(0f, 0.74f, -0.415f), Quaternion.Euler(4f, 0f, 0f), new Vector3(0.44f, 0.44f, 0.08f), plateMat);
        Renderer backTrim = CreatePart("TrimBackCore", PrimitiveType.Cube, modelRoot.transform,
            new Vector3(0f, 0.75f, -0.456f), Quaternion.Euler(4f, 0f, 0f), new Vector3(0.065f, 0.28f, 0.025f), trimMat);
        trimList.Add(backTrim);

        // 4. Dây đai vai & 2 cầu vai bọc giáp chiến thuật
        CreatePart("ShoulderStrap_L", PrimitiveType.Cube, modelRoot.transform,
            new Vector3(-0.26f, 1.03f, 0f), Quaternion.Euler(0f, 0f, 14f), new Vector3(0.11f, 0.07f, 0.72f), plateMat);
        CreatePart("ShoulderStrap_R", PrimitiveType.Cube, modelRoot.transform,
            new Vector3(0.26f, 1.03f, 0f), Quaternion.Euler(0f, 0f, -14f), new Vector3(0.11f, 0.07f, 0.72f), plateMat);

        CreatePart("ShoulderPad_L", PrimitiveType.Cube, modelRoot.transform,
            new Vector3(-0.47f, 0.91f, 0f), Quaternion.Euler(0f, 0f, 20f), new Vector3(0.10f, 0.22f, 0.34f), plateMat);
        CreatePart("ShoulderPad_R", PrimitiveType.Cube, modelRoot.transform,
            new Vector3(0.47f, 0.91f, 0f), Quaternion.Euler(0f, 0f, -20f), new Vector3(0.10f, 0.22f, 0.34f), plateMat);

        trimList.Add(CreatePart("TrimShoulder_L", PrimitiveType.Cube, modelRoot.transform,
            new Vector3(-0.515f, 0.92f, 0f), Quaternion.Euler(0f, 0f, 20f), new Vector3(0.022f, 0.14f, 0.24f), trimMat));
        trimList.Add(CreatePart("TrimShoulder_R", PrimitiveType.Cube, modelRoot.transform,
            new Vector3(0.515f, 0.92f, 0f), Quaternion.Euler(0f, 0f, -20f), new Vector3(0.022f, 0.14f, 0.24f), trimMat));

        // 5. Đai thắt lưng + 3 túi đạn chiến thuật (MOLLE pouches)
        CreatePart("WaistBelt", PrimitiveType.Cylinder, modelRoot.transform,
            new Vector3(0f, 0.43f, 0.01f), Quaternion.identity, new Vector3(0.95f, 0.055f, 0.86f), plateMat);

        Material pouchMat = CreateLitMaterial("RuntimeArmorPouch", ColPouchAccent, metallic: 0.15f, smoothness: 0.3f, emission: Color.black);
        CreatePart("MollePouch_FrontL", PrimitiveType.Cube, modelRoot.transform,
            new Vector3(-0.22f, 0.47f, 0.415f), Quaternion.Euler(0f, -18f, 0f), new Vector3(0.13f, 0.16f, 0.08f), pouchMat);
        CreatePart("MollePouch_FrontC", PrimitiveType.Cube, modelRoot.transform,
            new Vector3(0f, 0.47f, 0.445f), Quaternion.identity, new Vector3(0.14f, 0.16f, 0.08f), pouchMat);
        CreatePart("MollePouch_FrontR", PrimitiveType.Cube, modelRoot.transform,
            new Vector3(0.22f, 0.47f, 0.415f), Quaternion.Euler(0f, 18f, 0f), new Vector3(0.13f, 0.16f, 0.08f), pouchMat);

        outTrimRenderers = trimList.ToArray();

        // 6. ParticleSystem vỡ giáp (giữ nằm trên root để bắn khi ArmorModel tắt)
        Transform existingVfx = root.Find("ArmorBreakVfx");
        if (existingVfx != null)
            DestroyImmediateSafe(existingVfx.gameObject);

        var vfxGo = new GameObject("ArmorBreakVfx", typeof(ParticleSystem));
        vfxGo.transform.SetParent(root, false);
        vfxGo.transform.localPosition = new Vector3(0f, 0.78f, 0f);
        outBreakVfx = vfxGo.GetComponent<ParticleSystem>();
        outBreakVfx.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = outBreakVfx.main;
        main.playOnAwake = false;
        main.loop = false;
        main.duration = 0.8f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.75f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(3.2f, 7.5f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.18f);
        main.gravityModifier = 1.4f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;

        ParticleSystem.MinMaxGradient grad = new ParticleSystem.MinMaxGradient(ColTrimFull, ColKevlarDark);
        grad.mode = ParticleSystemGradientMode.TwoColors;
        main.startColor = grad;

        var emission = outBreakVfx.emission;
        emission.enabled = false;

        var shape = outBreakVfx.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.42f;

        var psr = vfxGo.GetComponent<ParticleSystemRenderer>();
        if (psr != null)
        {
            Shader pShader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Particles/Standard Unlit") ?? Shader.Find("Sprites/Default");
            if (pShader != null)
            {
                Material pMat = new Material(pShader);
                pMat.color = ColTrimFull;
                psr.sharedMaterial = pMat;
            }
        }
    }

    public static Mesh BuildContouredVestMesh()
    {
        const int radSegs = 32;
        const int vSegs = 8;
        const float vestYMin = 0.40f;
        const float vestYMax = 1.04f;
        const float outerOffset = 0.055f;
        const float innerOffset = 0.015f;

        var vertices = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();

        int stride = radSegs + 1;

        // Outer shell
        for (int iv = 0; iv <= vSegs; iv++)
        {
            float vy = Mathf.Lerp(vestYMin, vestYMax, (float)iv / vSegs);
            AddTorsoRing(vy, outerOffset, (float)iv / vSegs, radSegs, vertices, uvs);
        }
        // Inner shell (so neck/waist openings look solid)
        int innerBase = vertices.Count;
        for (int iv = 0; iv <= vSegs; iv++)
        {
            float vy = Mathf.Lerp(vestYMin, vestYMax, (float)iv / vSegs);
            AddTorsoRing(vy, innerOffset, (float)iv / vSegs, radSegs, vertices, uvs);
        }

        // Outer faces
        for (int iv = 0; iv < vSegs; iv++)
        {
            for (int ir = 0; ir < radSegs; ir++)
            {
                int a = iv * stride + ir;
                int b = a + 1;
                int c = (iv + 1) * stride + ir;
                int d = c + 1;
                tris.Add(a); tris.Add(c); tris.Add(b);
                tris.Add(b); tris.Add(c); tris.Add(d);
            }
        }

        // Inner faces (reversed winding)
        for (int iv = 0; iv < vSegs; iv++)
        {
            for (int ir = 0; ir < radSegs; ir++)
            {
                int a = innerBase + iv * stride + ir;
                int b = a + 1;
                int c = innerBase + (iv + 1) * stride + ir;
                int d = c + 1;
                tris.Add(a); tris.Add(b); tris.Add(c);
                tris.Add(b); tris.Add(d); tris.Add(c);
            }
        }

        // Top & bottom rim caps
        int topOuter = vSegs * stride;
        int topInner = innerBase + vSegs * stride;
        for (int ir = 0; ir < radSegs; ir++)
        {
            // Bottom rim (facing down)
            int bo0 = ir;
            int bo1 = ir + 1;
            int bi0 = innerBase + ir;
            int bi1 = innerBase + ir + 1;
            tris.Add(bo0); tris.Add(bo1); tris.Add(bi0);
            tris.Add(bo1); tris.Add(bi1); tris.Add(bi0);

            // Top rim (facing up)
            int to0 = topOuter + ir;
            int to1 = topOuter + ir + 1;
            int ti0 = topInner + ir;
            int ti1 = topInner + ir + 1;
            tris.Add(to0); tris.Add(ti0); tris.Add(to1);
            tris.Add(to1); tris.Add(ti0); tris.Add(ti1);
        }

        var mesh = new Mesh { name = "TacticalArmorVestShell" };
        mesh.SetVertices(vertices);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    private static void AddTorsoRing(float worldY, float radialGrow, float vCoord, int radSegs, List<Vector3> verts, List<Vector2> uvs)
    {
        // Bám chính xác công thức thân củ khoai trong CreateSweetPotatoCharacter.cs
        float t = Mathf.Clamp01((worldY - 0.06f) / 1.66f);
        float bell = Mathf.Sin(Mathf.Pow(t, 0.86f) * Mathf.PI * 0.84f + 0.12f);
        float profile = 0.13f + 0.33f * Mathf.Clamp01(bell);
        float bendX = 0.032f * Mathf.Sin(t * Mathf.PI * 1.35f);
        float bendZ = 0.024f * Mathf.Cos(t * Mathf.PI * 1.15f);

        for (int ir = 0; ir <= radSegs; ir++)
        {
            float u = (float)ir / radSegs;
            float theta = u * Mathf.PI * 2f;
            float r = profile * 1.07f + radialGrow;
            float x = bendX + Mathf.Cos(theta) * r;
            float z = bendZ + Mathf.Sin(theta) * (r * 0.90f);

            verts.Add(new Vector3(x, worldY, z));
            uvs.Add(new Vector2(u, vCoord));
        }
    }

    public static Material CreateLitMaterial(string name, Color baseColor, float metallic, float smoothness, Color emission)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        var mat = new Material(shader) { name = name };
        mat.SetColor(BaseColorProp, baseColor);
        mat.SetColor(ColorProp, baseColor);
        if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
        if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", smoothness);

        if (emission.maxColorComponent > 0.01f)
        {
            mat.EnableKeyword("_EMISSION");
            mat.SetColor(EmissionColorProp, emission);
        }
        return mat;
    }

    private static Renderer CreatePart(string name, PrimitiveType primitive, Transform parent, Vector3 localPos, Quaternion localRot, Vector3 localScale, Material mat)
    {
        GameObject go = GameObject.CreatePrimitive(primitive);
        go.name = name;
        Collider col = go.GetComponent<Collider>();
        if (col != null)
            DestroyImmediateSafe(col);

        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localRotation = localRot;
        go.transform.localScale = localScale;

        Renderer r = go.GetComponent<Renderer>();
        if (r != null && mat != null)
            r.sharedMaterial = mat;
        return r;
    }

    private static void DestroyImmediateSafe(Object obj)
    {
        if (obj == null) return;
        if (Application.isPlaying) Destroy(obj);
        else DestroyImmediate(obj);
    }
}