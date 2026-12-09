using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

internal static class X76Visuals
{
    internal const string BundleResource = "BoscaliSummer.X76Sprint.x76-sprint.bundle";
    private const string PrefabAsset = "BS_X76Sprint";
    private const string NativeSkinShader = "Shader Graphs/AircraftSkin";
    private const int MaxBundleBytes = 256 * 1024 * 1024;

    private static GameObject bodyPrefab;
    private static bool loaded;
    private static readonly Dictionary<string, Texture2D> bundleTextures = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Material> bundleMaterials = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);

    internal static void Release()
    {
        AssetStore.ReleaseBundle(BundleResource, true);
        bodyPrefab = null;
        loaded = false;
        bundleTextures.Clear();
        bundleMaterials.Clear();
        X76Materials.Release();
    }

    internal static Texture2D FindBundleTexture(string name)
    {
        EnsureLoaded();
        if (string.IsNullOrEmpty(name)) return null;
        if (bundleTextures.TryGetValue(name, out Texture2D tex) && tex != null) return tex;
        string stem = name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? name.Substring(0, name.Length - 4) : name;
        if (bundleTextures.TryGetValue(stem, out tex) && tex != null) return tex;
        return null;
    }

    private static void EnsureLoaded()
    {
        if (loaded) return;
        loaded = true;
        AssetBundle bundle = AssetStore.Bundle(BundleResource, MaxBundleBytes);
        if (bundle == null)
        {
            Debug.LogWarning("[X76] x76-sprint.bundle is not present in AssetStore.");
            return;
        }
        foreach (GameObject go in bundle.LoadAllAssets<GameObject>())
        {
            if (go == null) continue;
            AssetStore.UseGameShaders(go);
            if (string.Equals(go.name, PrefabAsset, StringComparison.Ordinal)) bodyPrefab = go;
        }
        foreach (Texture2D tex in bundle.LoadAllAssets<Texture2D>())
            if (tex != null && !bundleTextures.ContainsKey(tex.name)) bundleTextures[tex.name] = tex;
        foreach (Material mat in bundle.LoadAllAssets<Material>())
            if (mat != null && !bundleMaterials.ContainsKey(mat.name)) bundleMaterials[mat.name] = mat;

        if (bodyPrefab == null)
            bodyPrefab = bundle.LoadAsset<GameObject>(PrefabAsset);
        if (bodyPrefab != null)
            AssetStore.UseGameShaders(bodyPrefab);

        Debug.Log("[X76] Bundle loaded: prefab=" + (bodyPrefab != null) + ", textures=" + bundleTextures.Count + ", materials=" + bundleMaterials.Count);
    }

    internal static Dictionary<string, Transform> InstallModel(Aircraft aircraft)
    {
        var nodes = new Dictionary<string, Transform>(StringComparer.Ordinal);
        EnsureLoaded();
        if (bodyPrefab == null)
            throw new InvalidOperationException("X-76 Sprint bundle prefab 'BS_X76Sprint' could not be loaded.");

        Transform root = aircraft.transform;
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            if (r != null) r.enabled = false;
        foreach (LODGroup lod in root.GetComponentsInChildren<LODGroup>(true))
            if (lod != null) Object.DestroyImmediate(lod);
        foreach (Collider c in root.GetComponentsInChildren<Collider>(true))
            if (c != null) c.enabled = false;

        GameObject art = Object.Instantiate(bodyPrefab, root, false);
        art.name = "X76Art";
        art.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        art.transform.localScale = Vector3.one;

        foreach (Transform t in art.GetComponentsInChildren<Transform>(true))
        {
            if (t == null) continue;
            t.gameObject.layer = root.gameObject.layer;
            if (!nodes.ContainsKey(t.name)) nodes.Add(t.name, t);
        }

        if (nodes.TryGetValue("BS_X76_Fuselage_Radome", out Transform radome) && radome != null &&
            root.InverseTransformPoint(radome.position).z < 2f)
        {
            art.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
        }

        foreach (Collider c in art.GetComponentsInChildren<Collider>(true))
            if (c != null) Object.DestroyImmediate(c);

        foreach (Transform t in nodes.Values)
        {
            if (t == null) continue;
            if (t.name.EndsWith("_Collider", StringComparison.Ordinal) ||
                t.name.EndsWith("_LOD", StringComparison.Ordinal) ||
                t.name.EndsWith("_Blur", StringComparison.Ordinal))
            {
                if (t.TryGetComponent(out Renderer r) && r != null) r.enabled = false;
            }
        }

        return nodes;
    }

    internal static Material FindDonorMaterialByShader(Aircraft aircraft, string shaderName, bool containsMatch = false, bool allowResources = false)
    {
        if (aircraft != null)
        {
            foreach (Renderer r in aircraft.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                Material[] mats = r.sharedMaterials;
                if (mats == null) continue;
                for (int i = 0; i < mats.Length; i++)
                {
                    Material m = mats[i];
                    if (MatchesShader(m, shaderName, containsMatch)) return m;
                }
            }
        }
        if (allowResources)
        {
            foreach (Material m in Resources.FindObjectsOfTypeAll<Material>())
            {
                if (MatchesShader(m, shaderName, containsMatch)) return m;
            }
        }
        return null;
    }

    private static bool MatchesShader(Material m, string shaderName, bool containsMatch)
    {
        if (m == null || m.shader == null) return false;
        string name = m.shader.name;
        if (string.IsNullOrEmpty(name)) return false;
        return containsMatch
            ? name.IndexOf(shaderName, StringComparison.OrdinalIgnoreCase) >= 0
            : string.Equals(name, shaderName, StringComparison.Ordinal);
    }

    internal static Material FindDonorAircraftSkin(Aircraft aircraft) =>
        FindDonorMaterialByShader(aircraft, NativeSkinShader);
}

internal static class X76Materials
{
    private const string SkinMatPrefix = "X76_Skin";
    private const string CanopyGlassShader = "Shader Graphs/glass";
    private const string CanopyIntShaderToken = "canopy_int";
    private const string AfterburnerShader = "Shader Graphs/Afterburner";

    private static readonly int BaseColorId = ShaderIds.BaseColor;
    private static readonly int EmissionColorId = ShaderIds.EmissionColor;
    private static readonly int ColorId = Shader.PropertyToID("_Color");
    private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
    internal static readonly int GlossinessId = Shader.PropertyToID("_Glossiness");
    private static readonly int ZWriteId = Shader.PropertyToID("_ZWrite");
    private static readonly int CanopyMetallicId = Shader.PropertyToID("Vector1_5ec4e4d573524154b63367e0518c1a6e");
    private static readonly int GrimeIntensityId = Shader.PropertyToID("_Grime_Intensity");
    private static readonly int GrimeTilingId = Shader.PropertyToID("_Grime_Tiling");
    private static readonly int ScratchesIntensityId = Shader.PropertyToID("_Scratches_Intensity");
    private static readonly int CrackedAmountId = Shader.PropertyToID("_Cracked_Amount");
    private static readonly int TemperatureId = Shader.PropertyToID("_Temperature");
    private static readonly int BrightnessId = Shader.PropertyToID("_Brightness");

    private static Material[] liveryMaterials;
    private static Texture2D[] liveryTextures;
    private static Material canopyGlassMaterial;
    private static Material canopyIntMaterial;
    private static Material jetPlumeMaterial;

    internal static void Release()
    {
        if (liveryMaterials != null)
        {
            for (int i = 0; i < liveryMaterials.Length; i++)
                if (liveryMaterials[i] != null) Object.Destroy(liveryMaterials[i]);
            liveryMaterials = null;
        }
        liveryTextures = null;
        if (canopyGlassMaterial != null) { Object.Destroy(canopyGlassMaterial); canopyGlassMaterial = null; }
        if (canopyIntMaterial != null) { Object.Destroy(canopyIntMaterial); canopyIntMaterial = null; }
        if (jetPlumeMaterial != null) { Object.Destroy(jetPlumeMaterial); jetPlumeMaterial = null; }
    }

    internal static Material GetLiveryMaterial(X76LiveryKind kind)
    {
        int idx = (int)kind;
        if (liveryMaterials != null && idx >= 0 && idx < liveryMaterials.Length && liveryMaterials[idx] != null)
            return liveryMaterials[idx];
        return liveryMaterials != null && liveryMaterials.Length > 0 ? liveryMaterials[0] : null;
    }

    internal static void Refit(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        var skinList = new List<Renderer>();
        var skinSet = new HashSet<Renderer>();
        foreach (Transform t in nodes.Values)
        {
            if (t == null || t.name.EndsWith("_Collider", StringComparison.Ordinal)) continue;
            if (!t.TryGetComponent(out Renderer r) || r == null || r.sharedMaterial == null) continue;
            if (!r.sharedMaterial.name.StartsWith(SkinMatPrefix, StringComparison.Ordinal)) continue;
            if (skinSet.Add(r)) skinList.Add(r);
        }

        if (skinList.Count == 0)
        {
            Debug.LogWarning("[X76] No X76_Skin renderers found on bundle prefab.");
            RefitSecondaryMaterials(aircraft, nodes);
            return;
        }

        EnsureLiveryMaterials(aircraft, skinList[0].sharedMaterial);
        RefitSecondaryMaterials(aircraft, nodes);

        Material defaultSkin = GetLiveryMaterial(X76LiveryKind.Darpa);
        if (defaultSkin != null)
        {
            for (int i = 0; i < skinList.Count; i++)
                skinList[i].sharedMaterial = defaultSkin;
        }

        var ownedByPart = new Dictionary<UnitPart, List<Renderer>>();
        for (int i = 0; i < skinList.Count; i++)
        {
            UnitPart owner = skinList[i].GetComponentInParent<UnitPart>(true);
            if (owner == null) continue;
            if (!ownedByPart.TryGetValue(owner, out List<Renderer> list))
                ownedByPart[owner] = list = new List<Renderer>();
            list.Add(skinList[i]);
        }

        foreach (UnitPart part in aircraft.GetComponentsInChildren<UnitPart>(true))
        {
            if (part == null) continue;
            List<Renderer> ownedList = ownedByPart.TryGetValue(part, out List<Renderer> found) ? found : new List<Renderer>();
            part.damageMaterial = new DamageMaterial
            {
                threshold = 100f,
                renderers = ownedList,
                indices = new byte[ownedList.Count],
            };
            X76PartMaterials cleanup = part.gameObject.AddComponent<X76PartMaterials>();
            cleanup.Configure(ownedList.ToArray());
        }

        X76LiverySwapper swapper = aircraft.gameObject.AddComponent<X76LiverySwapper>();
        swapper.Configure(skinList.ToArray());
    }

    private static void EnsureLiveryMaterials(Aircraft aircraft, Material bundleSkin)
    {
        if (liveryMaterials != null && liveryMaterials[0] != null) return;

        Material donor = X76Visuals.FindDonorAircraftSkin(aircraft);
        Texture baseTex = X76Visuals.FindBundleTexture("X76_Skin_Basecolor");
        if (baseTex == null && bundleSkin.HasProperty("_BaseMap")) baseTex = bundleSkin.GetTexture("_BaseMap");
        if (baseTex == null && bundleSkin.HasProperty("_Basecolor")) baseTex = bundleSkin.GetTexture("_Basecolor");

        Texture normalTex = X76Visuals.FindBundleTexture("X76_Skin_Normal");
        if (normalTex == null && bundleSkin.HasProperty("_BumpMap")) normalTex = bundleSkin.GetTexture("_BumpMap");

        Texture metalTex = X76Visuals.FindBundleTexture("X76_Skin_Metallic");
        if (metalTex == null && bundleSkin.HasProperty("_MetallicGlossMap")) metalTex = bundleSkin.GetTexture("_MetallicGlossMap");

        Texture aoTex = X76Visuals.FindBundleTexture("X76_Skin_AO");
        if (aoTex == null && bundleSkin.HasProperty("_OcclusionMap")) aoTex = bundleSkin.GetTexture("_OcclusionMap");

        Texture dmgBase = X76Visuals.FindBundleTexture("X76_Skin_BasecolorDmg");
        if (dmgBase == null) dmgBase = baseTex;
        Texture dmgNorm = X76Visuals.FindBundleTexture("X76_Skin_NormalDmg");
        if (dmgNorm == null) dmgNorm = normalTex;

        Texture2D bdfTex = X76Visuals.FindBundleTexture("X76_Skin_BDF_Basecolor");
        Texture2D palaTex = X76Visuals.FindBundleTexture("X76_Skin_PALA_Basecolor");
        Texture2D sofTex = X76Visuals.FindBundleTexture("X76_Skin_SOF_Basecolor");

        liveryTextures = new Texture2D[4];
        liveryTextures[(int)X76LiveryKind.Darpa] = baseTex as Texture2D;
        liveryTextures[(int)X76LiveryKind.Bdf] = bdfTex != null ? bdfTex : baseTex as Texture2D;
        liveryTextures[(int)X76LiveryKind.Pala] = palaTex != null ? palaTex : baseTex as Texture2D;
        liveryTextures[(int)X76LiveryKind.Sof] = sofTex != null ? sofTex : baseTex as Texture2D;

        liveryMaterials = new Material[4];
        string[] names = { "X76_Skin_DARPA", "X76_Skin_BDF", "X76_Skin_PALA", "X76_Skin_SOF" };
        for (int i = 0; i < 4; i++)
        {
            Material mat = donor != null
                ? new Material(donor) { name = names[i], hideFlags = HideFlags.DontUnloadUnusedAsset }
                : new Material(bundleSkin) { name = names[i], hideFlags = HideFlags.DontUnloadUnusedAsset };

            Texture tex = liveryTextures[i] != null ? liveryTextures[i] : baseTex;
            if (donor != null)
            {
                if (tex != null)
                {
                    mat.SetTexture("_Basecolor", tex);
                    mat.SetTexture("_Livery", tex);
                }
                if (normalTex != null) mat.SetTexture("_Normal", normalTex);
                if (metalTex != null) mat.SetTexture("_Metallic", metalTex);
                if (aoTex != null) mat.SetTexture("_AO", aoTex);
                if (dmgBase != null) mat.SetTexture("_BasecolorDmg", dmgBase);
                if (dmgNorm != null) mat.SetTexture("_NormalDmg", dmgNorm);
                mat.SetFloat("_HitPoints", 100f);
                if (mat.HasProperty(GlossinessId)) mat.SetFloat(GlossinessId, 0f);
            }
            else if (tex != null && mat.HasProperty("_BaseMap"))
            {
                mat.SetTexture("_BaseMap", tex);
                if (i == (int)X76LiveryKind.Bdf) mat.SetColor(BaseColorId, new Color(0.84f, 0.88f, 0.92f, 1f));
                else if (i == (int)X76LiveryKind.Pala) mat.SetColor(BaseColorId, new Color(0.76f, 0.78f, 0.80f, 1f));
                else if (i == (int)X76LiveryKind.Sof) mat.SetColor(BaseColorId, new Color(0.82f, 0.85f, 0.88f, 1f));
            }
            liveryMaterials[i] = mat;
        }
    }

    private static void RefitSecondaryMaterials(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        if (nodes == null) return;

        // 1. Exterior Canopy Glass (native Shader Graphs/glass or tuned URP/Lit fallback)
        if (canopyGlassMaterial == null)
        {
            Material donorGlass = X76Visuals.FindDonorMaterialByShader(aircraft, CanopyGlassShader, allowResources: true);
            if (donorGlass != null)
            {
                Material mat = new Material(donorGlass) { name = "X76_CanopyGlass", hideFlags = HideFlags.DontUnloadUnusedAsset };
                if (mat.HasProperty(CanopyMetallicId)) mat.SetFloat(CanopyMetallicId, 0.78f);
                if (mat.HasProperty(SmoothnessId)) mat.SetFloat(SmoothnessId, 0.95f);
                if (mat.HasProperty(ColorId)) mat.SetColor(ColorId, new Color(0.26f, 0.30f, 0.24f, 0.34f));
                if (mat.HasProperty(ZWriteId)) mat.SetInt(ZWriteId, 0);
                mat.renderQueue = 2999;
                canopyGlassMaterial = mat;
            }
            else
            {
                Shader lit = Shader.Find("Universal Render Pipeline/Lit");
                if (lit != null)
                {
                    Material mat = new Material(lit) { name = "X76_CanopyGlass_Fallback", hideFlags = HideFlags.DontUnloadUnusedAsset };
                    var glassCol = new Color(0.14f, 0.17f, 0.15f, 0.38f);
                    mat.SetColor(BaseColorId, glassCol);
                    if (mat.HasProperty(ColorId)) mat.SetColor(ColorId, glassCol);
                    mat.SetFloat("_Metallic", 0.35f);
                    mat.SetFloat(SmoothnessId, 0.96f);
                    mat.SetFloat("_Surface", 1f);
                    mat.SetFloat("_Blend", 0f);
                    mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                    mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                    mat.SetInt(ZWriteId, 0);
                    mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                    mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                    mat.SetOverrideTag("RenderType", "Transparent");
                    mat.renderQueue = 2999;
                    canopyGlassMaterial = mat;
                }
            }
        }
        if (canopyGlassMaterial != null)
        {
            AssignSharedMaterial(nodes, "Canopy", canopyGlassMaterial);
            AssignSharedMaterial(nodes, "Canopy_InternalView", canopyGlassMaterial);
        }

        // 2. Interior Canopy Glass (native Shader Graphs/canopy_int with donor grime & crack support)
        if (canopyIntMaterial == null)
        {
            Material donorInt = X76Visuals.FindDonorMaterialByShader(aircraft, CanopyIntShaderToken, containsMatch: true, allowResources: true);
            if (donorInt != null)
            {
                Material mat = new Material(donorInt) { name = "X76_CanopyInt", hideFlags = HideFlags.DontUnloadUnusedAsset };
                if (mat.HasProperty(GrimeIntensityId)) mat.SetFloat(GrimeIntensityId, 0.22f);
                if (mat.HasProperty(GrimeTilingId)) mat.SetFloat(GrimeTilingId, 8.0f);
                if (mat.HasProperty(ScratchesIntensityId)) mat.SetFloat(ScratchesIntensityId, 0.65f);
                if (mat.HasProperty(CrackedAmountId)) mat.SetFloat(CrackedAmountId, 0.0f);
                if (mat.HasProperty(SmoothnessId)) mat.SetFloat(SmoothnessId, 0.86f);
                if (mat.HasProperty(ColorId)) mat.SetColor(ColorId, new Color(0.18f, 0.26f, 0.25f, 0.16f));
                if (mat.HasProperty(ZWriteId)) mat.SetInt(ZWriteId, 0);
                mat.renderQueue = 3050;
                canopyIntMaterial = mat;
            }
        }
        if (canopyIntMaterial != null)
            AssignSharedMaterial(nodes, "Canopy_Int", canopyIntMaterial);

        // 3. Jet Plume (native Shader Graphs/Afterburner if clean donor loaded, else smooth Additive URP/Lit)
        if (nodes.TryGetValue("BS_X76_JetPlume", out Transform plumeTf) && plumeTf != null &&
            plumeTf.TryGetComponent(out Renderer plumeRen) && plumeRen != null)
        {
            if (jetPlumeMaterial == null)
            {
                Material donorAb = X76Visuals.FindDonorMaterialByShader(aircraft, AfterburnerShader, allowResources: true);
                if (donorAb != null && donorAb.HasProperty(TemperatureId) && donorAb.HasProperty(BrightnessId))
                {
                    Material mat = new Material(donorAb) { name = "X76_JetPlume", hideFlags = HideFlags.DontUnloadUnusedAsset };
                    mat.SetFloat(TemperatureId, 0.78f);
                    mat.SetFloat(BrightnessId, 45f);
                    jetPlumeMaterial = mat;
                }
                else if (plumeRen.sharedMaterial != null)
                {
                    Material mat = new Material(plumeRen.sharedMaterial) { name = "X76_JetPlume_Additive", hideFlags = HideFlags.DontUnloadUnusedAsset };
                    mat.SetColor(BaseColorId, Color.black);
                    if (mat.HasProperty(ColorId)) mat.SetColor(ColorId, Color.black);
                    mat.SetColor(EmissionColorId, new Color(0.22f, 0.95f, 1.65f, 1f));
                    mat.SetFloat("_Surface", 1f);
                    mat.SetFloat("_Blend", 2f);
                    mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                    mat.SetInt("_DstBlend", (int)BlendMode.One);
                    mat.SetInt(ZWriteId, 0);
                    mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                    mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                    mat.EnableKeyword("_EMISSION");
                    mat.SetOverrideTag("RenderType", "Transparent");
                    mat.renderQueue = (int)RenderQueue.Transparent;
                    jetPlumeMaterial = mat;
                }
            }
            if (jetPlumeMaterial != null) plumeRen.sharedMaterial = jetPlumeMaterial;
        }
    }

    private static void AssignSharedMaterial(Dictionary<string, Transform> nodes, string nodeKey, Material material)
    {
        if (material == null || !nodes.TryGetValue(nodeKey, out Transform tf) || tf == null) return;
        if (tf.TryGetComponent(out Renderer r) && r != null) r.sharedMaterial = material;
    }

    internal static Texture2D GetLiveryTexture(X76LiveryKind kind)
    {
        int idx = (int)kind;
        if (liveryTextures != null && idx >= 0 && idx < liveryTextures.Length) return liveryTextures[idx];
        return null;
    }

    internal static void SetEmissive(Renderer renderer, MaterialPropertyBlock block, Color baseColor, Color emissionColor)
    {
        if (renderer == null || block == null) return;
        renderer.GetPropertyBlock(block);
        block.SetColor(BaseColorId, baseColor);
        block.SetColor(EmissionColorId, emissionColor);
        renderer.SetPropertyBlock(block);
    }
}

[DefaultExecutionOrder(100)]
internal sealed class X76PartMaterials : MonoBehaviour
{
    [SerializeField] private Renderer[] renderers;
    private readonly List<Material> owned = new List<Material>();
    private UnitPart part;

    internal void Configure(Renderer[] value) => renderers = value;

    private void Awake()
    {
        part = GetComponent<UnitPart>();
        if (part == null || renderers == null) return;
        DamageMaterial damage = part.damageMaterial;
        damage.renderers = new List<Renderer>(renderers);
        damage.indices = new byte[renderers.Length];
        RebuildOwnedMaterials();
    }

    internal void RebuildOwnedMaterials()
    {
        ReleaseOwned();
        if (renderers == null || part == null) return;
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer r = renderers[i];
            if (r == null) continue;
            Material material = r.material;
            if (material != null)
            {
                if (material.HasProperty("_HitPoints")) material.SetFloat("_HitPoints", part.hitPoints);
                if (material.HasProperty(X76Materials.GlossinessId)) material.SetFloat(X76Materials.GlossinessId, 0f);
                owned.Add(material);
            }
        }
    }

    internal void ApplyLiveryTexture(Texture2D tex)
    {
        if (tex == null) return;
        for (int i = 0; i < owned.Count; i++)
        {
            Material m = owned[i];
            if (m == null) continue;
            if (m.HasProperty("_Basecolor")) m.SetTexture("_Basecolor", tex);
            if (m.HasProperty("_Livery")) m.SetTexture("_Livery", tex);
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            if (m.HasProperty(X76Materials.GlossinessId)) m.SetFloat(X76Materials.GlossinessId, 0f);
        }
    }

    private void ReleaseOwned()
    {
        for (int i = 0; i < owned.Count; i++)
            if (owned[i] != null) Object.Destroy(owned[i]);
        owned.Clear();
    }

    private void OnDestroy() => ReleaseOwned();
}

internal sealed class X76LiverySwapper : MonoBehaviour
{
    [SerializeField] private Renderer[] skinRenderers;
    private Aircraft aircraft;
    private X76PartMaterials[] partMaterials;
    private bool resolved;
    private float resolveTimer;

    internal X76LiveryKind Current { get; private set; } = X76LiveryKind.Darpa;

    internal void Configure(Renderer[] renderers) => skinRenderers = renderers;

    private void Awake()
    {
        aircraft = GetComponent<Aircraft>();
        partMaterials = GetComponentsInChildren<X76PartMaterials>(true);
    }

    private void Start() => TryResolveFaction();

    private void Update()
    {
        if (resolved) { enabled = false; return; }
        resolveTimer += Time.deltaTime;
        if (TryResolveFaction() || resolveTimer > 3f) enabled = false;
    }

    private bool TryResolveFaction()
    {
        if (aircraft == null) return false;
        string factionName = aircraft.NetworkHQ != null && aircraft.NetworkHQ.faction != null
            ? aircraft.NetworkHQ.faction.factionName
            : null;
        string liveryName = ResolveSelectedLiveryName();
        if (string.IsNullOrEmpty(factionName) && string.IsNullOrEmpty(liveryName)) return false;

        Apply(X76LinkageMath.ResolveLivery(factionName, liveryName));
        resolved = true;
        return true;
    }

    private string ResolveSelectedLiveryName()
    {
        if (aircraft == null || aircraft.definition == null || aircraft.definition.aircraftParameters == null) return null;
        var list = aircraft.definition.aircraftParameters.liveries;
        if (list == null || list.Count == 0) return null;
        int idx = aircraft.LiveryKey.Index;
        if (idx >= 0 && idx < list.Count && !string.IsNullOrEmpty(list[idx].name))
            return list[idx].name;
        string rawKey = aircraft.LiveryKey.ToString();
        if (!string.IsNullOrEmpty(rawKey))
        {
            if (rawKey.IndexOf("SOF", StringComparison.OrdinalIgnoreCase) >= 0) return "SOF";
            if (rawKey.IndexOf("PALA", StringComparison.OrdinalIgnoreCase) >= 0) return "PALA";
            if (rawKey.IndexOf("BDF", StringComparison.OrdinalIgnoreCase) >= 0) return "BDF";
            if (rawKey.IndexOf("DARPA", StringComparison.OrdinalIgnoreCase) >= 0) return "DARPA";
        }
        return null;
    }

    internal void Apply(X76LiveryKind kind)
    {
        Current = kind;
        Texture2D tex = X76Materials.GetLiveryTexture(kind);
        if (tex != null && partMaterials != null && partMaterials.Length > 0)
        {
            for (int i = 0; i < partMaterials.Length; i++)
                if (partMaterials[i] != null) partMaterials[i].ApplyLiveryTexture(tex);
            return;
        }

        Material shared = X76Materials.GetLiveryMaterial(kind);
        if (shared != null && skinRenderers != null)
        {
            for (int i = 0; i < skinRenderers.Length; i++)
                if (skinRenderers[i] != null) skinRenderers[i].sharedMaterial = shared;
        }
    }
}

[DefaultExecutionOrder(-50)]
internal sealed class X76Animator : MonoBehaviour
{
    private const float FlapDeployAngle = 24f;
    private const float AuxIntakeOpenAngle = 20f;
    private const float PetalOpenAngle = 22f;
    private const float RescueUpperOpenAngle = 105f;
    private const float RescueLowerOpenAngle = -108f;
    private const float HoistBoomStowAngle = 72f;
    private const float HoistBoomDeployExtraAngle = -25f;

    private static readonly int BaseColorId = ShaderIds.BaseColor;
    private static readonly int EmissionColorId = ShaderIds.EmissionColor;
    private static readonly int TemperatureId = Shader.PropertyToID("_Temperature");
    private static readonly int BrightnessId = Shader.PropertyToID("_Brightness");

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private X76Propulsion prop;
    [SerializeField] private X76RescueAndRampOps ops;
    [SerializeField] private X76Damage damage;
    [SerializeField] private Turbofan engine;

    [SerializeField] private Transform[] tiltPods;
    [SerializeField] private Quaternion[] tiltPodRest;
    [SerializeField] private Vector3[] tiltAxes;

    [SerializeField] private Transform[] spinners;
    [SerializeField] private Quaternion[] spinnerRest;
    [SerializeField] private Vector3[] spinnerAxes;
    [SerializeField] private Renderer[] spinnerBeacons;

    [SerializeField] private Transform[] bladeYokes;
    [SerializeField] private Quaternion[] yokeRest;
    [SerializeField] private Vector3[] yokeFeatherAxes;

    [SerializeField] private Transform[] blades;
    [SerializeField] private Quaternion[] bladeRest;
    [SerializeField] private Vector3[] bladeFoldAxes;
    [SerializeField] private Renderer[] bladeRenderers;

    [SerializeField] private Renderer[] rotorBlurs;
    [SerializeField] private Transform[] petalUpper;
    [SerializeField] private Transform[] petalLower;
    [SerializeField] private Quaternion[] petalUpperRest;
    [SerializeField] private Quaternion[] petalLowerRest;
    [SerializeField] private Vector3[] petalUpperAxes;
    [SerializeField] private Vector3[] petalLowerAxes;

    [SerializeField] private Transform[] auxDoors;
    [SerializeField] private Quaternion[] auxDoorRest;
    [SerializeField] private Vector3[] auxDoorAxes;

    [SerializeField] private Transform[] flaps;
    [SerializeField] private Quaternion[] flapRest;
    [SerializeField] private Vector3[] flapAxes;
    [SerializeField] private UnitPart[] flapParts;

    [SerializeField] private Transform jetNozzlePetals;
    [SerializeField] private Vector3 jetNozzleRestScale;
    [SerializeField] private Transform jetPlume;
    [SerializeField] private Renderer jetPlumeRenderer;
    [SerializeField] private Vector3 jetPlumeRestScale;
    [SerializeField] private bool jetPlumeNativeAfterburner;

    [SerializeField] private Transform rescueUpper;
    [SerializeField] private Transform rescueLower;
    [SerializeField] private Transform hoistBoom;
    [SerializeField] private Transform hoistHook;
    [SerializeField] private Transform hoistDropPoint;
    [SerializeField] private Quaternion rescueUpperRest;
    [SerializeField] private Quaternion rescueLowerRest;
    [SerializeField] private Quaternion hoistBoomRest;
    [SerializeField] private Vector3 rescueUpperAxis;
    [SerializeField] private Vector3 rescueLowerAxis;
    [SerializeField] private Vector3 hoistBoomAxis;
    [SerializeField] private Vector3 hoistHookRestLocal;
    [SerializeField] private LineRenderer hoistCable;

    [SerializeField] private Transform cargoRamp;
    [SerializeField] private Transform cargoUpperGate;
    [SerializeField] private Quaternion cargoRampRest;
    [SerializeField] private Quaternion cargoUpperGateRest;
    [SerializeField] private Vector3 cargoRampAxis;
    [SerializeField] private Vector3 cargoUpperGateAxis;
    [SerializeField] private Transform[] rampBarrels;
    [SerializeField] private Transform[] rampRods;
    [SerializeField] private Transform[] rampBarrelPins;
    [SerializeField] private Transform[] rampRodPins;

    [SerializeField] private Transform turretYaw;
    [SerializeField] private Transform turretPitch;
    [SerializeField] private Quaternion turretYawRest;
    [SerializeField] private Quaternion turretPitchRest;
    [SerializeField] private Vector3 turretYawAxis;
    [SerializeField] private Vector3 turretPitchAxis;

    private MaterialPropertyBlock blurBlock;
    private MaterialPropertyBlock plumeBlock;
    private float auxIntakeAmount;
    private float flapAmount;

    private void Awake()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        if (prop == null) prop = GetComponent<X76Propulsion>();
        if (ops == null) ops = GetComponent<X76RescueAndRampOps>();
        if (damage == null) damage = GetComponent<X76Damage>();
        if (engine == null) engine = GetComponentInChildren<Turbofan>(true);
        blurBlock = new MaterialPropertyBlock();
        plumeBlock = new MaterialPropertyBlock();
    }

    internal void Configure(Dictionary<string, Transform> nodes)
    {
        aircraft = GetComponent<Aircraft>();
        prop = GetComponent<X76Propulsion>();
        ops = GetComponent<X76RescueAndRampOps>();
        damage = GetComponent<X76Damage>();
        engine = GetComponentInChildren<Turbofan>(true);

        Transform Opt(string name) => nodes.TryGetValue(name, out Transform t) ? t : null;

        tiltPods = new[] { Opt("BS_X76_TiltPod_L"), Opt("BS_X76_TiltPod_R") };
        tiltPodRest = new Quaternion[2];
        tiltAxes = new Vector3[2];
        spinners = new[] { Opt("BS_X76_Spinner_L"), Opt("BS_X76_Spinner_R") };
        spinnerRest = new Quaternion[2];
        spinnerAxes = new Vector3[2];
        spinnerBeacons = new[]
        {
            Opt("BS_X76_SpinnerBeacon_L") != null ? Opt("BS_X76_SpinnerBeacon_L").GetComponent<Renderer>() : null,
            Opt("BS_X76_SpinnerBeacon_R") != null ? Opt("BS_X76_SpinnerBeacon_R").GetComponent<Renderer>() : null,
        };
        rotorBlurs = new[]
        {
            Opt("Rotor_L_Blur") != null ? Opt("Rotor_L_Blur").GetComponent<Renderer>() : null,
            Opt("Rotor_R_Blur") != null ? Opt("Rotor_R_Blur").GetComponent<Renderer>() : null,
        };
        for (int s = 0; s < 2; s++)
            if (rotorBlurs[s] != null) rotorBlurs[s].shadowCastingMode = ShadowCastingMode.Off;

        bladeYokes = new Transform[10];
        yokeRest = new Quaternion[10];
        yokeFeatherAxes = new Vector3[10];
        blades = new Transform[10];
        bladeRest = new Quaternion[10];
        bladeFoldAxes = new Vector3[10];
        bladeRenderers = new Renderer[10];

        petalUpper = new[] { Opt("BS_X76_PodPetal_Upper_L"), Opt("BS_X76_PodPetal_Upper_R") };
        petalLower = new[] { Opt("BS_X76_PodPetal_Lower_L"), Opt("BS_X76_PodPetal_Lower_R") };
        petalUpperRest = new Quaternion[2];
        petalLowerRest = new Quaternion[2];
        petalUpperAxes = new Vector3[2];
        petalLowerAxes = new Vector3[2];

        string[] sides = { "L", "R" };
        for (int s = 0; s < 2; s++)
        {
            if (tiltPods[s] != null)
            {
                tiltPodRest[s] = tiltPods[s].localRotation;
                tiltAxes[s] = LocalAxis(tiltPods[s].parent, transform.right);
            }
            if (spinners[s] != null)
            {
                spinnerRest[s] = spinners[s].localRotation;
                spinnerAxes[s] = LocalAxis(spinners[s].parent, transform.forward);
            }
            if (petalUpper[s] != null)
            {
                petalUpperRest[s] = petalUpper[s].localRotation;
                petalUpperAxes[s] = LocalAxis(petalUpper[s].parent, transform.right);
            }
            if (petalLower[s] != null)
            {
                petalLowerRest[s] = petalLower[s].localRotation;
                petalLowerAxes[s] = LocalAxis(petalLower[s].parent, transform.right);
            }

            Vector3 spinnerWorld = spinners[s] != null ? spinners[s].position : Vector3.zero;
            for (int b = 0; b < 5; b++)
            {
                int slot = s * 5 + b;
                Transform yoke = Opt("BS_X76_BladeYoke_" + sides[s] + "_" + b);
                Transform blade = Opt("BS_X76_Blade_" + sides[s] + "_" + b);
                bladeYokes[slot] = yoke;
                blades[slot] = blade;
                if (blade != null)
                {
                    bladeRest[slot] = blade.localRotation;
                    bladeRenderers[slot] = blade.GetComponent<Renderer>();
                }
                if (yoke != null)
                {
                    yokeRest[slot] = yoke.localRotation;
                    Vector3 rawRadial = blade != null && (blade.position - spinnerWorld).sqrMagnitude > 1e-4f
                        ? (blade.position - spinnerWorld)
                        : (yoke.position - spinnerWorld);
                    Vector3 discRadial = Vector3.ProjectOnPlane(rawRadial, transform.forward);
                    Vector3 radialWorld = discRadial.sqrMagnitude > 1e-4f ? discRadial.normalized : transform.up;
                    yokeFeatherAxes[slot] = LocalAxis(yoke.parent, radialWorld);
                    if (blade != null)
                        bladeFoldAxes[slot] = LocalAxis(blade.parent, transform.forward);
                }
            }
        }

        auxDoors = new[] { Opt("BS_X76_AuxIntakeDoor_L"), Opt("BS_X76_AuxIntakeDoor_R") };
        auxDoorRest = new Quaternion[2];
        auxDoorAxes = new Vector3[2];
        for (int i = 0; i < 2; i++)
        {
            if (auxDoors[i] == null) continue;
            auxDoorRest[i] = auxDoors[i].localRotation;
            auxDoorAxes[i] = LocalAxis(auxDoors[i].parent, (i == 0 ? 1f : -1f) * transform.forward);
        }

        flaps = new[] { Opt("BS_X76_Flap_L"), Opt("BS_X76_Flap_R") };
        flapRest = new Quaternion[2];
        flapAxes = new Vector3[2];
        flapParts = new UnitPart[2];
        for (int i = 0; i < 2; i++)
        {
            if (flaps[i] == null) continue;
            // ControlSurface drives the flap when bound via visibleMesh; skip duplicate UpdateFlaps rotation.
            if (flaps[i].GetComponentInParent<ControlSurface>(true) != null)
            {
                flaps[i] = null;
                continue;
            }
            flapRest[i] = flaps[i].localRotation;
            flapAxes[i] = LocalAxis(flaps[i].parent, transform.right);
            flapParts[i] = flaps[i].GetComponentInParent<UnitPart>(true);
        }

        jetNozzlePetals = Opt("BS_X76_JetNozzle_Petals");
        if (jetNozzlePetals != null) jetNozzleRestScale = jetNozzlePetals.localScale;
        jetPlume = Opt("BS_X76_JetPlume");
        if (jetPlume != null)
        {
            jetPlumeRestScale = jetPlume.localScale;
            jetPlumeRenderer = jetPlume.GetComponent<Renderer>();
            if (jetPlumeRenderer != null)
            {
                jetPlumeRenderer.enabled = false;
                jetPlumeRenderer.shadowCastingMode = ShadowCastingMode.Off;
                Material plumeMat = jetPlumeRenderer.sharedMaterial;
                jetPlumeNativeAfterburner = plumeMat != null && plumeMat.shader != null &&
                    string.Equals(plumeMat.shader.name, "Shader Graphs/Afterburner", StringComparison.Ordinal);
            }
        }

        rescueUpper = Opt("BS_X76_RescueDoor_Upper");
        rescueLower = Opt("BS_X76_RescueDoor_LowerStep");
        hoistBoom = Opt("BS_X76_HoistBoom");
        hoistHook = Opt("BS_X76_HoistHook");
        hoistDropPoint = Opt("HoistDropPoint");
        if (rescueUpper != null)
        {
            rescueUpperRest = rescueUpper.localRotation;
            rescueUpperAxis = LocalAxis(rescueUpper.parent, transform.forward);
        }
        if (rescueLower != null)
        {
            rescueLowerRest = rescueLower.localRotation;
            rescueLowerAxis = LocalAxis(rescueLower.parent, transform.forward);
        }
        if (hoistBoom != null)
        {
            hoistBoomRest = hoistBoom.localRotation;
            hoistBoomAxis = LocalAxis(hoistBoom.parent, transform.up);
        }
        if (hoistHook != null)
        {
            hoistHookRestLocal = hoistHook.localPosition;
            SetupHoistCable();
        }

        cargoRamp = Opt("BS_X76_CargoRamp");
        cargoUpperGate = Opt("BS_X76_CargoUpperGate");
        if (cargoRamp != null)
        {
            cargoRampRest = cargoRamp.localRotation;
            cargoRampAxis = LocalAxis(cargoRamp.parent, transform.right);
        }
        if (cargoUpperGate != null)
        {
            cargoUpperGateRest = cargoUpperGate.localRotation;
            cargoUpperGateAxis = LocalAxis(cargoUpperGate.parent, transform.right);
        }

        rampBarrels = new[] { Opt("BS_X76_RampCyl_Barrel_L"), Opt("BS_X76_RampCyl_Barrel_R") };
        rampRods = new[] { Opt("BS_X76_RampCyl_Rod_L"), Opt("BS_X76_RampCyl_Rod_R") };
        rampBarrelPins = new Transform[2];
        rampRodPins = new Transform[2];
        for (int i = 0; i < 2; i++)
        {
            if (rampBarrels[i] != null && rampRods[i] != null)
            {
                rampBarrelPins[i] = CreatePin("X76RampBarrelPin_" + sides[i], rampBarrels[i].parent, rampBarrels[i].position);
                rampRodPins[i] = CreatePin("X76RampRodPin_" + sides[i], rampRods[i].parent, rampRods[i].position);
            }
        }

        turretYaw = Opt("BS_X76_SensorTurret_Yaw");
        turretPitch = Opt("BS_X76_SensorTurret_Pitch");
        if (turretYaw != null)
        {
            turretYawRest = turretYaw.localRotation;
            turretYawAxis = LocalAxis(turretYaw.parent, transform.up);
        }
        if (turretPitch != null)
        {
            turretPitchRest = turretPitch.localRotation;
            turretPitchAxis = LocalAxis(turretPitch.parent, transform.right);
        }

        blurBlock = new MaterialPropertyBlock();
        plumeBlock = new MaterialPropertyBlock();
    }

    private void SetupHoistCable()
    {
        if (hoistHook == null) return;
        hoistCable = hoistHook.gameObject.AddComponent<LineRenderer>();
        hoistCable.useWorldSpace = true;
        hoistCable.positionCount = 2;
        hoistCable.startWidth = 0.022f;
        hoistCable.endWidth = 0.022f;
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader != null)
        {
            var mat = new Material(shader) { name = "X76_HoistCable" };
            mat.SetColor(BaseColorId, new Color(0.28f, 0.30f, 0.33f, 1f));
            mat.SetFloat("_Metallic", 0.75f);
            mat.SetFloat("_Smoothness", 0.55f);
            hoistCable.sharedMaterial = mat;
        }
        hoistCable.enabled = false;
    }

    private static Transform CreatePin(string name, Transform parent, Vector3 worldPos)
    {
        var go = new GameObject(name);
        if (parent != null)
        {
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
        }
        go.transform.position = worldPos;
        return go.transform;
    }

    private static Vector3 LocalAxis(Transform parent, Vector3 worldAxis)
    {
        if (parent == null) return worldAxis.normalized;
        Vector3 local = parent.InverseTransformDirection(worldAxis);
        return local.sqrMagnitude > 1e-6f ? local.normalized : Vector3.right;
    }

    private void LateUpdate()
    {
        if (aircraft == null || prop == null) return;
        float dt = Time.deltaTime;

        UpdateStopFoldRotors();
        UpdateJetAndAuxDoors(dt);
        UpdateFlaps(dt);
        UpdateRescueHoist();
        UpdateCargoRamp();
        UpdateSensorTurret();
    }

    private void UpdateStopFoldRotors()
    {
        float tilt = prop.TiltDeg;
        float feather = prop.FeatherDeg;
        float fold = prop.FoldDeg;
        float rpm = prop.RotorRpmRatio;
        float phase = prop.RotorPhaseDeg;
        float petals = prop.PetalsClosed;

        bool showBlur = rpm > 0.30f && fold < 5f;
        bool hideBlades = rpm > 0.45f && fold < 5f;
        float blurAlpha = Mathf.Lerp(0.48f, 0.94f, Mathf.InverseLerp(0.30f, 1f, rpm));

        for (int s = 0; s < 2; s++)
        {
            bool detached = damage != null && damage.IsRotorDetached(s);
            if (!detached && tiltPods[s] != null)
                tiltPods[s].localRotation = Quaternion.AngleAxis(-tilt, tiltAxes[s]) * tiltPodRest[s];

            if (spinners[s] != null)
            {
                float signedPhase = s == 0 ? phase : -phase;
                spinners[s].localRotation = Quaternion.AngleAxis(signedPhase, spinnerAxes[s]) * spinnerRest[s];
            }

            if (rotorBlurs[s] != null)
            {
                bool blurOn = showBlur && !detached;
                if (rotorBlurs[s].enabled != blurOn) rotorBlurs[s].enabled = blurOn;
                if (blurOn && blurBlock != null)
                {
                    rotorBlurs[s].GetPropertyBlock(blurBlock);
                    blurBlock.SetColor(BaseColorId, new Color(1f, 1f, 1f, blurAlpha));
                    rotorBlurs[s].SetPropertyBlock(blurBlock);
                }
            }
            if (spinnerBeacons[s] != null)
            {
                bool beaconOn = !detached && !aircraft.disabled && aircraft.Ignition;
                if (spinnerBeacons[s].enabled != beaconOn) spinnerBeacons[s].enabled = beaconOn;
            }

            for (int b = 0; b < 5; b++)
            {
                int slot = s * 5 + b;
                if (bladeYokes[slot] != null)
                    bladeYokes[slot].localRotation = Quaternion.AngleAxis(-feather, yokeFeatherAxes[slot]) * yokeRest[slot];

                if (blades[slot] != null)
                    blades[slot].localRotation = Quaternion.AngleAxis(fold, bladeFoldAxes[slot]) * bladeRest[slot];

                Renderer br = bladeRenderers[slot];
                if (br != null)
                {
                    bool bladeVisible = !hideBlades;
                    if (br.enabled != bladeVisible) br.enabled = bladeVisible;
                }
            }

            float openAmt = 1f - petals;
            if (petalUpper[s] != null)
                petalUpper[s].localRotation = Quaternion.AngleAxis(PetalOpenAngle * openAmt, petalUpperAxes[s]) * petalUpperRest[s];
            if (petalLower[s] != null)
                petalLower[s].localRotation = Quaternion.AngleAxis(-PetalOpenAngle * openAmt, petalLowerAxes[s]) * petalLowerRest[s];
        }
    }

    private void UpdateJetAndAuxDoors(float dt)
    {
        bool auxTarget = !aircraft.disabled && (prop.Phase == X76StopFoldPhase.VtolHover || aircraft.speed < 55f);
        auxIntakeAmount = Mathf.MoveTowards(auxIntakeAmount, auxTarget ? 1f : 0f, dt * 2.2f);
        for (int i = 0; i < 2; i++)
        {
            if (auxDoors[i] != null)
                auxDoors[i].localRotation = Quaternion.AngleAxis(AuxIntakeOpenAngle * auxIntakeAmount, auxDoorAxes[i]) * auxDoorRest[i];
        }

        float throttle = engine != null ? Mathf.Clamp01(engine.GetThrustRatio()) : 0f;
        bool plumeActive = prop.JetPlumeActive;
        if (jetNozzlePetals != null)
        {
            float converge = plumeActive ? Mathf.Lerp(1.0f, 0.86f, throttle * prop.JetShare) : 1.0f;
            jetNozzlePetals.localScale = new Vector3(
                jetNozzleRestScale.x * converge,
                jetNozzleRestScale.y * converge,
                jetNozzleRestScale.z);
        }

        if (jetPlumeRenderer != null)
        {
            if (jetPlumeRenderer.enabled != plumeActive) jetPlumeRenderer.enabled = plumeActive;
            if (plumeActive && plumeBlock != null)
            {
                float power = Mathf.Clamp01(prop.JetShare * Mathf.Lerp(0.35f, 1.0f, throttle));
                float pulse = 1f + 0.045f * Mathf.Sin(Time.time * 47f);
                jetPlume.localScale = new Vector3(
                    jetPlumeRestScale.x * Mathf.Lerp(0.65f, 1.05f, power),
                    jetPlumeRestScale.y * Mathf.Lerp(0.65f, 1.05f, power),
                    jetPlumeRestScale.z * Mathf.Lerp(0.35f, 1.25f, power) * pulse);
                jetPlumeRenderer.GetPropertyBlock(plumeBlock);
                if (jetPlumeNativeAfterburner)
                {
                    plumeBlock.SetFloat(TemperatureId, 0.78f);
                    plumeBlock.SetFloat(BrightnessId, Mathf.Lerp(18f, 75f, power));
                }
                else
                {
                    Color cyanGlow = new Color(0.22f, 0.95f, 1.65f, 1f) * Mathf.Lerp(0.45f, 1.55f, power);
                    plumeBlock.SetColor(EmissionColorId, cyanGlow);
                }
                jetPlumeRenderer.SetPropertyBlock(plumeBlock);
            }
        }
    }

    private void UpdateFlaps(float dt)
    {
        bool flapTarget = !aircraft.disabled &&
                          (aircraft.gearState == LandingGear.GearState.LockedExtended ||
                           aircraft.gearState == LandingGear.GearState.Extending ||
                           prop.Phase == X76StopFoldPhase.VtolHover);
        flapAmount = Mathf.MoveTowards(flapAmount, flapTarget ? 1f : 0f, dt / 1.4f);
        for (int i = 0; i < 2; i++)
        {
            if (flaps[i] == null) continue;
            if (flapParts[i] != null && flapParts[i].IsDetached()) continue;
            flaps[i].localRotation = Quaternion.AngleAxis(-FlapDeployAngle * flapAmount, flapAxes[i]) * flapRest[i];
        }
    }

    private void UpdateRescueHoist()
    {
        if (ops == null) return;
        float amt = ops.HoistAmount;
        float doorAmt = Mathf.Clamp01(amt * 2.2f);
        float boomAmt = Mathf.Clamp01((amt - 0.15f) / 0.45f);
        float cableAmt = Mathf.Clamp01((amt - 0.45f) / 0.55f);

        if (rescueUpper != null)
            rescueUpper.localRotation = Quaternion.AngleAxis(RescueUpperOpenAngle * doorAmt, rescueUpperAxis) * rescueUpperRest;
        if (rescueLower != null)
            rescueLower.localRotation = Quaternion.AngleAxis(RescueLowerOpenAngle * doorAmt, rescueLowerAxis) * rescueLowerRest;
        if (hoistBoom != null)
        {
            float boomDeg = Mathf.Lerp(HoistBoomStowAngle, HoistBoomDeployExtraAngle, boomAmt);
            hoistBoom.localRotation = Quaternion.AngleAxis(boomDeg, hoistBoomAxis) * hoistBoomRest;
        }

        if (hoistHook != null)
        {
            float drop = cableAmt * X76RescueAndRampOps.MaxHoistCableM;
            Vector3 dropVec = hoistHook.parent != null
                ? hoistHook.parent.InverseTransformVector(-transform.up * drop)
                : Vector3.down * drop;
            hoistHook.localPosition = hoistHookRestLocal + dropVec;

            if (hoistCable != null)
            {
                bool showCable = cableAmt > 0.02f;
                if (hoistCable.enabled != showCable) hoistCable.enabled = showCable;
                if (showCable)
                {
                    Vector3 top = hoistDropPoint != null ? hoistDropPoint.position : hoistHook.position + transform.up * drop;
                    hoistCable.SetPosition(0, top);
                    hoistCable.SetPosition(1, hoistHook.position);
                }
            }
        }
    }

    private void UpdateCargoRamp()
    {
        if (ops == null) return;
        float amt = ops.RampAmount;
        if (cargoRamp != null)
            cargoRamp.localRotation = Quaternion.AngleAxis(-ops.RampAngleDeg, cargoRampAxis) * cargoRampRest;
        if (cargoUpperGate != null)
            cargoUpperGate.localRotation = Quaternion.AngleAxis(42f * amt, cargoUpperGateAxis) * cargoUpperGateRest;

        for (int i = 0; i < 2; i++)
        {
            if (rampBarrels[i] != null && rampRodPins[i] != null)
                rampBarrels[i].LookAt(rampRodPins[i].position, transform.up);
            if (rampRods[i] != null && rampBarrelPins[i] != null)
                rampRods[i].LookAt(rampBarrelPins[i].position, transform.up);
        }
    }

    private void UpdateSensorTurret()
    {
        if (turretYaw == null || turretPitch == null) return;
        Vector3 lookDir = transform.forward;
        if (aircraft.weaponManager != null)
        {
            List<Unit> targets = aircraft.weaponManager.GetTargetList();
            if (targets != null && targets.Count > 0 && targets[0] != null)
                lookDir = (targets[0].transform.position - turretYaw.position).normalized;
        }

        Vector3 localDir = transform.InverseTransformDirection(lookDir);
        float yawDeg = Mathf.Clamp(Mathf.Atan2(localDir.x, localDir.z) * Mathf.Rad2Deg, -110f, 110f);
        float pitchDeg = Mathf.Clamp(-Mathf.Asin(Mathf.Clamp(localDir.y, -1f, 1f)) * Mathf.Rad2Deg, -70f, 20f);

        turretYaw.localRotation = Quaternion.AngleAxis(yawDeg, turretYawAxis) * turretYawRest;
        turretPitch.localRotation = Quaternion.AngleAxis(pitchDeg, turretPitchAxis) * turretPitchRest;
    }
}

internal sealed class X76GearRig : MonoBehaviour
{
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private LandingGear[] gears;
    [SerializeField] private UnitPart[] gearParts;
    [SerializeField] private Transform[] hinges;
    [SerializeField] private Quaternion[] hingeBaseRot;
    [SerializeField] private Transform[] unsprungs;
    [SerializeField] private Transform[] upperScissors;
    [SerializeField] private Transform[] lowerScissors;
    [SerializeField] private Transform[] upperPivots;
    [SerializeField] private Transform[] lowerPivots;
    [SerializeField] private Transform[] oleoPistons;
    [SerializeField] private Transform[] oleoTargets;
    [SerializeField] private Transform[] dragBraces;
    [SerializeField] private Quaternion[] braceRest;
    [SerializeField] private Vector3[] braceAxes;
    [SerializeField] private float[] scissorLens;

    internal void Configure(
        Aircraft owner,
        LandingGear[] gearList,
        Transform[] hingeList,
        Transform[] unsprungList,
        Dictionary<string, Transform> nodes)
    {
        aircraft = owner;
        gears = gearList;
        int n = gears.Length;
        hinges = hingeList;
        hingeBaseRot = new Quaternion[n];
        for (int i = 0; i < n; i++)
            hingeBaseRot[i] = hinges[i] != null ? hinges[i].localRotation : Quaternion.identity;
        unsprungs = unsprungList;
        gearParts = new UnitPart[n];
        upperScissors = new Transform[n];
        lowerScissors = new Transform[n];
        upperPivots = new Transform[n];
        lowerPivots = new Transform[n];
        oleoPistons = new Transform[n];
        oleoTargets = new Transform[n];
        dragBraces = new Transform[n];
        braceRest = new Quaternion[n];
        braceAxes = new Vector3[n];
        scissorLens = new float[n];

        for (int i = 0; i < n; i++)
        {
            LandingGear gear = gears[i];
            if (gear == null) continue;
            gearParts[i] = gear.attachedPart;
            string side = gear.steering ? "F" : (gear.name.Contains("_L") ? "L" : "R");

            nodes.TryGetValue("GearTorqueUpper_" + side, out Transform upper);
            nodes.TryGetValue("GearTorqueLower_" + side, out Transform lower);
            upperScissors[i] = upper;
            lowerScissors[i] = lower;

            if (upper != null && lower != null && hinges[i] != null && unsprungs[i] != null)
            {
                upperPivots[i] = CreateAnchor("X76ScissorUp_" + side, hinges[i], upper.position);
                lowerPivots[i] = CreateAnchor("X76ScissorLo_" + side, unsprungs[i], lower.position);
                upper.SetParent(upperPivots[i], true);
                lower.SetParent(lowerPivots[i], true);
                scissorLens[i] = Mathf.Max(0.18f, Vector3.Distance(upper.position, lower.position) * 0.65f);
            }

            if (nodes.TryGetValue("GearOleoPiston_" + side, out Transform piston) && piston != null && unsprungs[i] != null)
            {
                oleoPistons[i] = piston;
                oleoTargets[i] = CreateAnchor("X76OleoTarget_" + side, unsprungs[i], unsprungs[i].position);
            }

            if (nodes.TryGetValue("GearDragBrace_" + side, out Transform brace) && brace != null)
            {
                dragBraces[i] = brace;
                braceRest[i] = brace.localRotation;
                Vector3 worldAxis = side == "L" ? aircraft.transform.forward : (side == "R" ? -aircraft.transform.forward : aircraft.transform.right);
                Vector3 axis = brace.parent != null
                    ? brace.parent.InverseTransformDirection(worldAxis)
                    : Vector3.forward;
                braceAxes[i] = axis.sqrMagnitude > 1e-6f ? axis.normalized : Vector3.forward;
            }
        }
    }

    private static Transform CreateAnchor(string name, Transform parent, Vector3 worldPos)
    {
        var go = new GameObject(name);
        go.layer = parent.gameObject.layer;
        go.transform.SetParent(parent, false);
        go.transform.position = worldPos;
        return go.transform;
    }

    private void LateUpdate()
    {
        if (aircraft == null || gears == null) return;
        for (int i = 0; i < gears.Length; i++)
        {
            if (gears[i] == null || hinges[i] == null || unsprungs[i] == null) continue;
            if (gearParts[i] != null && gearParts[i].IsDetached()) continue;

            Quaternion baseRot = hingeBaseRot != null && i < hingeBaseRot.Length ? hingeBaseRot[i] : Quaternion.identity;
            float fold = Mathf.Clamp01(Quaternion.Angle(hinges[i].localRotation, baseRot) / 90f);
            if (dragBraces[i] != null)
                dragBraces[i].localRotation = Quaternion.AngleAxis(-78f * fold, braceAxes[i]) * braceRest[i];

            if (oleoPistons[i] != null && oleoTargets[i] != null)
                oleoPistons[i].LookAt(oleoTargets[i].position, hinges[i].forward);

            if (upperScissors[i] != null && lowerScissors[i] != null && upperPivots[i] != null && lowerPivots[i] != null)
            {
                X76Vec3 u = ToVec(upperPivots[i].position);
                X76Vec3 l = ToVec(lowerPivots[i].position);
                X76Vec3 aft = ToVec(-hinges[i].forward);
                X76Vec3 elbow = X76LinkageMath.SolveScissorElbow(u, l, aft, scissorLens[i]);
                Vector3 elbowWorld = new Vector3(elbow.X, elbow.Y, elbow.Z);
                upperScissors[i].LookAt(elbowWorld, hinges[i].right);
                lowerScissors[i].LookAt(elbowWorld, unsprungs[i].right);
            }
        }
    }

    private static X76Vec3 ToVec(Vector3 v) => new X76Vec3(v.x, v.y, v.z);
}

internal static class X76Lights
{
    private static Mesh lensMesh;

    internal static void Refit(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        NavLights manager = aircraft.GetComponentInChildren<NavLights>(true);
        if (manager == null || manager.navLights == null) return;

        NavLights.NavLight[] original = manager.navLights;
        NavLights.NavLight left = Find(original, "navlight_L") ?? original[0];
        NavLights.NavLight right = Find(original, "navlight_R") ?? original[0];
        NavLights.NavLight landing = Find(original, "gearLight") ?? original[0];

        foreach (NavLights.NavLight record in original)
            if (record != null && record.objects != null)
                foreach (GameObject effect in record.objects)
                    if (effect != null) effect.SetActive(false);

        var records = new List<NavLights.NavLight>(4);
        if (nodes.TryGetValue("NavLight_Port", out Transform navL) && navL != null)
            records.Add(Bind(manager, aircraft, navL, left, "Port", new Color(1f, 0.05f, 0.02f), null));
        if (nodes.TryGetValue("NavLight_Stbd", out Transform navR) && navR != null)
            records.Add(Bind(manager, aircraft, navR, right, "Stbd", new Color(0.02f, 1f, 0.12f), null));
        if (nodes.TryGetValue("NavLight_Tail", out Transform navTail) && navTail != null)
            records.Add(Bind(manager, aircraft, navTail, landing, "Tail", new Color(1f, 0.94f, 0.83f), null));

        LandingGear noseGear = null;
        foreach (LandingGear g in aircraft.GetComponentsInChildren<LandingGear>(true))
            if (g != null && g.steering) { noseGear = g; break; }
        if (noseGear != null && nodes.TryGetValue("Gear_F", out Transform gearF) && gearF != null)
        {
            var lamp = new GameObject("X76LandingLight").transform;
            lamp.SetParent(gearF, false);
            lamp.localPosition = new Vector3(0f, -0.25f, 0.08f);
            lamp.rotation = aircraft.transform.rotation;
            records.Add(Bind(manager, aircraft, lamp, landing, "Landing", Color.white, noseGear));
        }

        if (records.Count > 0)
        {
            manager.aircraft = aircraft;
            manager.navLights = records.ToArray();
        }
    }

    private static NavLights.NavLight Find(NavLights.NavLight[] records, string name)
    {
        for (int i = 0; i < records.Length; i++)
            if (records[i] != null && records[i].renderer != null && records[i].renderer.name == name)
                return records[i];
        return null;
    }

    private static NavLights.NavLight Bind(
        NavLights manager,
        Aircraft aircraft,
        Transform anchor,
        NavLights.NavLight donor,
        string suffix,
        Color color,
        LandingGear gear)
    {
        var go = new GameObject("X76Lamp_" + suffix) { layer = anchor.gameObject.layer };
        go.transform.SetParent(anchor, false);
        go.transform.rotation = gear == null
            ? Quaternion.LookRotation(aircraft.transform.up, aircraft.transform.forward)
            : Quaternion.LookRotation(aircraft.transform.forward - aircraft.transform.up * 0.08f, aircraft.transform.up);
        go.transform.localScale = Vector3.one * (gear == null ? 0.024f : 0.04f);
        go.AddComponent<MeshFilter>().sharedMesh = Lens();
        MeshRenderer lens = go.AddComponent<MeshRenderer>();
        if (donor.renderer != null) lens.sharedMaterial = donor.renderer.sharedMaterial;
        lens.shadowCastingMode = ShadowCastingMode.Off;
        lens.receiveShadows = false;

        var point = new GameObject("X76NavGlow_" + suffix);
        point.transform.SetParent(anchor, false);
        Light light = point.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = color;
        light.intensity = gear == null ? 0.5f : 1.8f;
        light.range = gear == null ? 1.8f : 45f;
        light.shadows = LightShadows.None;
        point.SetActive(false);

        return new NavLights.NavLight
        {
            renderer = lens,
            objects = new[] { point },
            litMaterial = donor.litMaterial,
            part = anchor.GetComponentInParent<UnitPart>(true),
            gear = gear,
            controlState = gear == null ? NavLights.ControlledState.Auto : NavLights.ControlledState.Never,
        };
    }

    private static Mesh Lens()
    {
        if (lensMesh != null) return lensMesh;
        const int count = 12;
        var vertices = new Vector3[count + 1];
        var triangles = new int[count * 3];
        vertices[0] = new Vector3(0f, 0f, 0.42f);
        for (int i = 0; i < count; i++)
        {
            float angle = i * Mathf.PI * 2f / count;
            vertices[i + 1] = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f);
            triangles[i * 3] = 0;
            triangles[i * 3 + 1] = i + 1;
            triangles[i * 3 + 2] = (i + 1) % count + 1;
        }
        lensMesh = new Mesh { name = "X76LightLens", vertices = vertices, triangles = triangles };
        lensMesh.RecalculateNormals();
        lensMesh.RecalculateBounds();
        return lensMesh;
    }
}
