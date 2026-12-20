using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

internal static class Sv78Visuals
{
    internal const string BundleResource = "BoscaliSummer.SV78Shearwater.sv78-shearwater.bundle";
    private const string PrefabAsset = "BS_SV78Shearwater";
    private const string NativeSkinShader = "Shader Graphs/AircraftSkin";
    private const int MaxBundleBytes = 256 * 1024 * 1024;

    private static GameObject bodyPrefab;
    private static bool loaded;
    private static readonly Dictionary<string, Texture2D> bundleTextures = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Material> bundleMaterials = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);

    private static readonly string[] BundleTextureProperties =
    {
        "_BaseMap", "_MainTex", "_BumpMap", "_MetallicGlossMap", "_OcclusionMap", "_EmissionMap",
        "_Basecolor", "_Normal", "_Metallic", "_AO", "_BasecolorDmg", "_NormalDmg", "_Livery"
    };

    internal static bool HasBundlePrefab
    {
        get
        {
            EnsureLoaded();
            return bodyPrefab != null;
        }
    }

    internal static void Release()
    {
        AssetStore.ReleaseBundle(BundleResource, true);
        bodyPrefab = null;
        loaded = false;
        bundleTextures.Clear();
        bundleMaterials.Clear();
        Sv78Materials.Release();
    }

    internal static Texture2D FindBundleTexture(string name)
    {
        EnsureLoaded();
        if (string.IsNullOrEmpty(name)) return null;
        if (bundleTextures.TryGetValue(name, out Texture2D tex) && tex != null) return tex;
        string stem = name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? name.Substring(0, name.Length - 4) : name;
        return bundleTextures.TryGetValue(stem, out tex) && tex != null ? tex : null;
    }

    internal static Material FindBundleMaterial(string name)
    {
        EnsureLoaded();
        if (string.IsNullOrEmpty(name)) return null;
        return bundleMaterials.TryGetValue(name, out Material mat) ? mat : null;
    }

    private static void IndexMaterialTextures(Material mat)
    {
        if (mat == null) return;
        for (int i = 0; i < BundleTextureProperties.Length; i++)
        {
            string prop = BundleTextureProperties[i];
            if (!mat.HasTexture(prop)) continue;
            if (mat.GetTexture(prop) is Texture2D tex && !bundleTextures.ContainsKey(tex.name))
                bundleTextures[tex.name] = tex;
        }
    }

    private static void EnsureLoaded()
    {
        if (loaded) return;
        loaded = true;
        AssetBundle bundle = AssetStore.Bundle(BundleResource, MaxBundleBytes);
        if (bundle == null)
        {
            Debug.LogWarning("[SV78] sv78-shearwater.bundle is not present in AssetStore.");
            return;
        }
        foreach (GameObject go in bundle.LoadAllAssets<GameObject>())
        {
            if (go == null) continue;
            AssetStore.UseGameShaders(go);
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || r.sharedMaterials == null) continue;
                for (int i = 0; i < r.sharedMaterials.Length; i++)
                    IndexMaterialTextures(r.sharedMaterials[i]);
            }
            if (string.Equals(go.name, PrefabAsset, StringComparison.Ordinal)) bodyPrefab = go;
        }
        foreach (Texture2D tex in bundle.LoadAllAssets<Texture2D>())
            if (tex != null && !bundleTextures.ContainsKey(tex.name)) bundleTextures[tex.name] = tex;
        foreach (Material mat in bundle.LoadAllAssets<Material>())
        {
            if (mat == null) continue;
            AssetStore.UseGameShader(mat);
            IndexMaterialTextures(mat);
            if (!bundleMaterials.ContainsKey(mat.name)) bundleMaterials[mat.name] = mat;
        }

        if (bodyPrefab == null) bodyPrefab = bundle.LoadAsset<GameObject>(PrefabAsset);
        if (bodyPrefab != null) AssetStore.UseGameShaders(bodyPrefab);
        Debug.Log("[SV78] Bundle loaded: prefab=" + (bodyPrefab != null) +
                  ", textures=" + bundleTextures.Count +
                  ", materials=" + bundleMaterials.Count);
    }

    internal static Dictionary<string, Transform> InstallModel(Aircraft aircraft)
    {
        var nodes = new Dictionary<string, Transform>(StringComparer.Ordinal);
        EnsureLoaded();
        if (bodyPrefab == null)
            throw new InvalidOperationException("SV-78 Shearwater bundle prefab 'BS_SV78Shearwater' could not be loaded.");

        Transform root = aircraft.transform;
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            if (r != null) r.enabled = false;
        foreach (LODGroup lod in root.GetComponentsInChildren<LODGroup>(true))
            if (lod != null) Object.DestroyImmediate(lod);
        foreach (Collider c in root.GetComponentsInChildren<Collider>(true))
            if (c != null) c.enabled = false;

        GameObject art = Object.Instantiate(bodyPrefab, root, false);
        art.name = "Sv78Art";
        art.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        art.transform.localScale = Vector3.one;
        // Remove bundle root LODGroup so per-part AeroPart LODGroups never register duplicate renderers!
        foreach (LODGroup lod in art.GetComponentsInChildren<LODGroup>(true))
            if (lod != null) Object.DestroyImmediate(lod);

        foreach (Transform t in art.GetComponentsInChildren<Transform>(true))
        {
            if (t == null) continue;
            t.gameObject.layer = root.gameObject.layer;
            if (!nodes.ContainsKey(t.name)) nodes.Add(t.name, t);
        }

        if (nodes.TryGetValue("BS_SV78_Fuselage_Radome", out Transform radome) && radome != null &&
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
                    if (MatchesShader(mats[i], shaderName, containsMatch)) return mats[i];
            }
        }
        if (allowResources)
        {
            foreach (Material m in Resources.FindObjectsOfTypeAll<Material>())
                if (MatchesShader(m, shaderName, containsMatch)) return m;
        }
        return null;
    }

    private static bool MatchesShader(Material m, string shaderName, bool containsMatch)
    {
        if (m == null || m.shader == null || string.IsNullOrEmpty(m.shader.name)) return false;
        return containsMatch
            ? m.shader.name.IndexOf(shaderName, StringComparison.OrdinalIgnoreCase) >= 0
            : string.Equals(m.shader.name, shaderName, StringComparison.Ordinal);
    }

    internal static Material FindDonorAircraftSkin(Aircraft aircraft) =>
        FindDonorMaterialByShader(aircraft, NativeSkinShader);
}

internal static class Sv78Materials
{
    private const string SkinMatPrefix = "SV78_Skin";

    private static readonly int BaseColorId = ShaderIds.BaseColor;
    private static readonly int EmissionColorId = ShaderIds.EmissionColor;
    private static readonly int ColorId = Shader.PropertyToID("_Color");
    private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
    internal static readonly int GlossinessId = Shader.PropertyToID("_Glossiness");

    private static Material[] liveryMaterials;
    private static Texture2D[] liveryTextures;
    private static Material fssArmorMaterial;
    private static Material hoistCableMaterial;

    internal static void Release()
    {
        if (liveryMaterials != null)
        {
            for (int i = 0; i < liveryMaterials.Length; i++)
                if (liveryMaterials[i] != null) Object.Destroy(liveryMaterials[i]);
            liveryMaterials = null;
        }
        liveryTextures = null;
        if (fssArmorMaterial != null) { Object.Destroy(fssArmorMaterial); fssArmorMaterial = null; }
        if (hoistCableMaterial != null) { Object.Destroy(hoistCableMaterial); hoistCableMaterial = null; }
    }

    internal static Material GetHoistCableMaterial()
    {
        if (hoistCableMaterial != null) return hoistCableMaterial;
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) return null;
        var mat = new Material(shader) { name = "SV78_HoistCable" };
        mat.SetColor(BaseColorId, new Color(0.24f, 0.26f, 0.28f, 1f));
        mat.SetFloat(ShaderIds.Metallic, 0.78f);
        mat.SetFloat(SmoothnessId, 0.55f);
        hoistCableMaterial = mat;
        return hoistCableMaterial;
    }

    internal static Material GetLiveryMaterial(Sv78LiveryKind kind)
    {
        int idx = (int)kind;
        if (liveryMaterials != null && idx >= 0 && idx < liveryMaterials.Length && liveryMaterials[idx] != null)
            return liveryMaterials[idx];
        return liveryMaterials != null && liveryMaterials.Length > 0 ? liveryMaterials[0] : null;
    }

    internal static Texture2D GetLiveryTexture(Sv78LiveryKind kind)
    {
        int idx = (int)kind;
        return liveryTextures != null && idx >= 0 && idx < liveryTextures.Length ? liveryTextures[idx] : null;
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

        if (skinList.Count > 0)
        {
            EnsureLiveryMaterials(aircraft, skinList[0].sharedMaterial);
            Material defaultSkin = GetLiveryMaterial(Sv78LiveryKind.Columbian);
            if (defaultSkin != null)
            {
                for (int i = 0; i < skinList.Count; i++)
                    skinList[i].sharedMaterial = defaultSkin;
            }
        }

        RefitSecondaryMaterials(nodes);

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
            Sv78PartMaterials cleanup = part.gameObject.AddComponent<Sv78PartMaterials>();
            cleanup.Configure(ownedList.ToArray());
        }

        Sv78LiverySwapper swapper = aircraft.gameObject.AddComponent<Sv78LiverySwapper>();
        swapper.Configure(skinList.ToArray());
    }

    private static Texture ResolveAuthoredTexture(string texName, Material fallbackMat, string fallbackProp)
    {
        Texture2D found = Sv78Visuals.FindBundleTexture(texName);
        if (found != null) return found;
        if (fallbackMat != null && fallbackMat.HasProperty(fallbackProp))
            return fallbackMat.GetTexture(fallbackProp);
        return null;
    }

    internal static void ResetSkinScalars(Material mat)
    {
        if (mat == null) return;
        if (mat.HasProperty(BaseColorId)) mat.SetColor(BaseColorId, Color.white);
        if (mat.HasProperty(ColorId)) mat.SetColor(ColorId, Color.white);
        if (mat.HasProperty(EmissionColorId)) mat.SetColor(EmissionColorId, Color.black);
        if (mat.HasProperty(GlossinessId)) mat.SetFloat(GlossinessId, 0f);
        if (mat.HasProperty("_GlossMapScale")) mat.SetFloat("_GlossMapScale", 0f);
        if (mat.HasProperty("_GlossyReflections")) mat.SetFloat("_GlossyReflections", 0f);
        // AircraftSkin uses a texture called _Metallic; URP Lit uses a scalar
        // and a separate gloss map. Preserve the authored map multipliers.
        if (!mat.HasTexture("_MetallicGlossMap") && mat.HasFloat(ShaderIds.Metallic))
        {
            mat.SetFloat(ShaderIds.Metallic, 0f);
            if (mat.HasProperty(SmoothnessId)) mat.SetFloat(SmoothnessId, 0.5f);
        }
        if (mat.HasProperty("_BumpScale")) mat.SetFloat("_BumpScale", 1f);
        if (mat.HasProperty("_OcclusionStrength")) mat.SetFloat("_OcclusionStrength", 1f);
        if (mat.HasProperty("_HitPoints")) mat.SetFloat("_HitPoints", 100f);
    }

    private static void EnsureLiveryMaterials(Aircraft aircraft, Material bundleSkin)
    {
        if (liveryMaterials != null && liveryMaterials[0] != null) return;

        Material donor = Sv78Visuals.FindDonorAircraftSkin(aircraft);
        Material authoredSkin = Sv78Visuals.FindBundleMaterial("SV78_Skin");
        if (authoredSkin == null && bundleSkin != null && bundleSkin != donor) authoredSkin = bundleSkin;
        Material bdfMat = Sv78Visuals.FindBundleMaterial("SV78_Skin_BDF");
        Material palaMat = Sv78Visuals.FindBundleMaterial("SV78_Skin_PALA");
        Material halMat = Sv78Visuals.FindBundleMaterial("SV78_Skin_Halyard");
        Material dmgMat = Sv78Visuals.FindBundleMaterial("SV78_Skin_Dmg");

        Texture baseTex = ResolveAuthoredTexture("SV78_Skin_Basecolor", authoredSkin, "_BaseMap");
        if (baseTex == null) baseTex = ResolveAuthoredTexture("SV78_Skin_Basecolor", authoredSkin, "_Basecolor");
        Texture normalTex = ResolveAuthoredTexture("SV78_Skin_Normal", authoredSkin, "_BumpMap");
        Texture metalTex = ResolveAuthoredTexture("SV78_Skin_Metallic", authoredSkin, "_MetallicGlossMap");
        Texture aoTex = ResolveAuthoredTexture("SV78_Skin_AO", authoredSkin, "_OcclusionMap");
        Texture dmgBase = ResolveAuthoredTexture("SV78_Skin_BasecolorDmg", dmgMat, "_BaseMap");
        if (dmgBase == null) dmgBase = baseTex;
        Texture dmgNorm = ResolveAuthoredTexture("SV78_Skin_NormalDmg", dmgMat, "_BumpMap");
        if (dmgNorm == null) dmgNorm = normalTex;

        if (baseTex == null || normalTex == null || metalTex == null || aoTex == null)
        {
            Debug.LogWarning("[SV78] Authored skin texture(s) missing: base=" + (baseTex != null) +
                             ", normal=" + (normalTex != null) +
                             ", metal=" + (metalTex != null) +
                             ", ao=" + (aoTex != null));
        }

        liveryTextures = new Texture2D[4];
        liveryTextures[(int)Sv78LiveryKind.Columbian] = baseTex as Texture2D;
        Texture2D bdfTex = ResolveAuthoredTexture("SV78_Skin_BDF_Basecolor", bdfMat, "_BaseMap") as Texture2D;
        liveryTextures[(int)Sv78LiveryKind.Bdf] = bdfTex != null ? bdfTex : baseTex as Texture2D;
        Texture2D palaTex = ResolveAuthoredTexture("SV78_Skin_PALA_Basecolor", palaMat, "_BaseMap") as Texture2D;
        liveryTextures[(int)Sv78LiveryKind.Pala] = palaTex != null ? palaTex : baseTex as Texture2D;
        Texture2D halTex = ResolveAuthoredTexture("SV78_Skin_Halyard_Basecolor", halMat, "_BaseMap") as Texture2D;
        liveryTextures[(int)Sv78LiveryKind.Halyard] = halTex != null ? halTex : baseTex as Texture2D;

        liveryMaterials = new Material[4];
        string[] names = { "SV78_Skin_Columbian", "SV78_Skin_BDF", "SV78_Skin_PALA", "SV78_Skin_Halyard" };
        for (int i = 0; i < 4; i++)
        {
            Material template = donor != null ? donor : (authoredSkin != null ? authoredSkin : bundleSkin);
            Material mat = template != null
                ? new Material(template) { name = names[i], hideFlags = HideFlags.DontUnloadUnusedAsset }
                : new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = names[i], hideFlags = HideFlags.DontUnloadUnusedAsset };

            Texture tex = liveryTextures[i] != null ? liveryTextures[i] : baseTex;
            if (donor != null)
            {
                if (tex != null) { mat.SetTexture("_Basecolor", tex); mat.SetTexture("_Livery", tex); }
                if (normalTex != null) mat.SetTexture("_Normal", normalTex);
                if (metalTex != null) mat.SetTexture("_Metallic", metalTex);
                if (aoTex != null) mat.SetTexture("_AO", aoTex);
                Texture worn = tex != null ? Sv78Visuals.FindBundleTexture(tex.name + "Dmg") : null;
                if (worn == null) worn = dmgBase;
                if (worn != null) mat.SetTexture("_BasecolorDmg", worn);
                if (dmgNorm != null) mat.SetTexture("_NormalDmg", dmgNorm);
                ResetSkinScalars(mat);
            }
            else if (tex != null && mat.HasProperty("_BaseMap"))
            {
                mat.SetTexture("_BaseMap", tex);
                if (mat.HasProperty(BaseColorId)) mat.SetColor(BaseColorId, Color.white);
                if (mat.HasProperty(ColorId)) mat.SetColor(ColorId, Color.white);
            }
            liveryMaterials[i] = mat;
        }
    }

    private static void RefitSecondaryMaterials(Dictionary<string, Transform> nodes)
    {
        if (nodes == null) return;
        Shader lit = Shader.Find("Universal Render Pipeline/Lit");

        // 1) OPAQUE Exterior FSS-RAM Stealth Canopy & Sensor Strip Armor (ZERO windows/screens visible from outside!)
        if (fssArmorMaterial == null && lit != null)
        {
            var mat = new Material(lit) { name = "SV78_FSS_Armor", hideFlags = HideFlags.DontUnloadUnusedAsset };
            var col = new Color(0.045f, 0.058f, 0.078f, 1f);
            mat.SetColor(BaseColorId, col);
            if (mat.HasProperty(ColorId)) mat.SetColor(ColorId, col);
            mat.SetFloat("_Metallic", 0.78f);
            mat.SetFloat(SmoothnessId, 0.84f);
            fssArmorMaterial = mat;
        }
        if (fssArmorMaterial != null)
        {
            // Canopy itself stays on seamless livery-matched SV78_Skin (covered windowless composite hull!)
            // while flush EODAS/XVS optical apertures & DAIRCM laser heads receive dark sapphire FSS-RAM optics.
            Assign(nodes, "Canopy_Frame", fssArmorMaterial);
            Assign(nodes, "BS_SV78_CabinWindows_L", fssArmorMaterial);
            Assign(nodes, "BS_SV78_CabinWindows_R", fssArmorMaterial);
            Assign(nodes, "BS_SV78_DAIRCM_Top", fssArmorMaterial);
            Assign(nodes, "BS_SV78_DAIRCM_Bot", fssArmorMaterial);
            Assign(nodes, "BS_SV78_DAS_Ports", fssArmorMaterial);
        }

        // Keep the bundled XVS shader. Sv78XvsBootSequence controls transmission per aircraft.

        // 3) Legacy plume marker renderers stay disabled; AircraftThrustFx (StealthProprotor) owns slot plumes & wash rings.
        if (nodes.TryGetValue("BS_SV78_JetPlume_L", out Transform plumeL) && plumeL != null &&
            plumeL.TryGetComponent(out Renderer plumeRenL) && plumeRenL != null)
        {
            plumeRenL.enabled = false;
            plumeRenL.shadowCastingMode = ShadowCastingMode.Off;
        }
        if (nodes.TryGetValue("BS_SV78_JetPlume_R", out Transform plumeR) && plumeR != null &&
            plumeR.TryGetComponent(out Renderer plumeRenR) && plumeRenR != null)
        {
            plumeRenR.enabled = false;
            plumeRenR.shadowCastingMode = ShadowCastingMode.Off;
        }
    }

    private static void Assign(Dictionary<string, Transform> nodes, string key, Material mat)
    {
        if (mat == null || !nodes.TryGetValue(key, out Transform tf) || tf == null) return;
        if (tf.TryGetComponent(out Renderer r) && r != null) r.sharedMaterial = mat;
    }
}

[DefaultExecutionOrder(100)]
internal sealed class Sv78PartMaterials : MonoBehaviour
{
    [SerializeField] private Renderer[] renderers;
    private readonly List<Material> owned = new List<Material>();
    private UnitPart part;
    private Texture2D cleanPaint;
    private Texture wornPaint;

    internal void Configure(Renderer[] value) => renderers = value;

    private void Awake()
    {
        part = GetComponent<UnitPart>();
        if (part == null || renderers == null) return;
        DamageMaterial dmg = part.damageMaterial;
        dmg.renderers = new List<Renderer>(renderers);
        dmg.indices = new byte[renderers.Length];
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
            Material m = r.material;
            if (m != null)
            {
                Sv78Materials.ResetSkinScalars(m);
                if (m.HasProperty("_HitPoints")) m.SetFloat("_HitPoints", part.hitPoints);
                owned.Add(m);
            }
        }
        // A livery callback can precede this part's late Awake.
        if (cleanPaint != null) ApplyLiveryTexture(cleanPaint, wornPaint);
    }

    internal void ApplyLiveryTexture(Texture2D tex, Texture worn)
    {
        if (tex == null) return;
        cleanPaint = tex;
        wornPaint = worn;
        for (int i = 0; i < owned.Count; i++)
        {
            Material m = owned[i];
            if (m == null) continue;
            if (m.HasProperty("_Basecolor")) m.SetTexture("_Basecolor", tex);
            if (m.HasProperty("_Livery")) m.SetTexture("_Livery", tex);
            if (worn != null && m.HasTexture("_BasecolorDmg")) m.SetTexture("_BasecolorDmg", worn);
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            if (m.HasProperty(Sv78Materials.GlossinessId)) m.SetFloat(Sv78Materials.GlossinessId, 0f);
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

internal sealed class Sv78LiverySwapper : MonoBehaviour
{
    [SerializeField] private Renderer[] skinRenderers;
    private Aircraft aircraft;
    private Sv78PartMaterials[] partMaterials;
    private bool resolved;
    private LiveryKey lastAppliedKey;

    internal Sv78LiveryKind Current { get; private set; } = Sv78LiveryKind.Columbian;
    internal void Configure(Renderer[] renderers) => skinRenderers = renderers;

    private void Awake()
    {
        aircraft = GetComponent<Aircraft>();
        partMaterials = GetComponentsInChildren<Sv78PartMaterials>(true);
    }

    private void Start() => SyncFromNetworkKey();

    // Several paint schemes share the donor's asset reference. A new key may arrive
    // without another native texture load, or trigger one callback for every part.
    private void Update() => SyncFromNetworkKey();

    internal void SyncFromNetworkKey()
    {
        if (aircraft == null) return;
        LiveryKey key = aircraft.NetworkLiveryKey;
        if (resolved && key.Equals(lastAppliedKey)) return;
        string factionName = aircraft.NetworkHQ != null && aircraft.NetworkHQ.faction != null ? aircraft.NetworkHQ.faction.factionName : null;
        string liveryName = ResolveSelectedLiveryName(key);
        if (string.IsNullOrEmpty(factionName) && string.IsNullOrEmpty(liveryName)) return;
        Apply(Sv78LinkageMath.ResolveLivery(factionName, liveryName));
    }

    private string ResolveSelectedLiveryName(LiveryKey key)
    {
        if (key.Type == LiveryKey.KeyType.AppData) return key.AppDataName;
        if (key.Type != LiveryKey.KeyType.Builtin || aircraft.definition == null || aircraft.definition.aircraftParameters == null) return null;
        var list = aircraft.definition.aircraftParameters.liveries;
        return list != null && key.Index >= 0 && key.Index < list.Count ? list[key.Index].name : null;
    }

    internal void Apply(Sv78LiveryKind kind)
    {
        // Explicit paint snapshots remain authoritative until the native key actually changes.
        if (aircraft != null)
        {
            lastAppliedKey = aircraft.NetworkLiveryKey;
            if (resolved && Current == kind) return;
            resolved = true;
        }
        Current = kind;
        Texture2D tex = Sv78Materials.GetLiveryTexture(kind);
        Material shared = Sv78Materials.GetLiveryMaterial(kind);
        if (tex != null && partMaterials != null && partMaterials.Length > 0)
        {
            Texture worn = shared != null && shared.HasTexture("_BasecolorDmg") ? shared.GetTexture("_BasecolorDmg") : null;
            for (int i = 0; i < partMaterials.Length; i++)
                if (partMaterials[i] != null) partMaterials[i].ApplyLiveryTexture(tex, worn);
            return;
        }
        if (shared != null && skinRenderers != null)
        {
            for (int i = 0; i < skinRenderers.Length; i++)
                if (skinRenderers[i] != null) skinRenderers[i].sharedMaterial = shared;
        }
    }
}

[DefaultExecutionOrder(-50)]
internal sealed class Sv78Animator : MonoBehaviour
{
    private const float HoistStowAngleDeg = 85f;
    private const float HoistLeadM = 0.14f; // modelled steel lead from the hook pivot into the drum
    private const float HookClearanceM = 0.12f; // hook extends 0.103 m below its pivot

    private static readonly int BaseColorId = ShaderIds.BaseColor;

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Sv78Propulsion prop;
    [SerializeField] private Sv78DoorAndHoistOps ops;
    [SerializeField] private Sv78Damage damage;
    [SerializeField] private Sv78StealthSystems stealth;
    [SerializeField] private Turbofan engine;

    [SerializeField] private Transform[] pylons;
    [SerializeField] private Quaternion[] pylonRest;
    [SerializeField] private Vector3[] pylonAxes;

    [SerializeField] private Transform[] hubs;
    [SerializeField] private Quaternion[] hubRest;
    [SerializeField] private Vector3[] hubAxes;
    [SerializeField] private Renderer[] spinnerBeacons;

    // 2 sides x 4 blades = 8 chains: Cuff (feather) -> FoldHinge (fold) -> Blade (stow)
    [SerializeField] private Transform[] cuffs;
    [SerializeField] private Quaternion[] cuffRest;
    [SerializeField] private Vector3[] cuffFeatherAxes;

    [SerializeField] private Transform[] foldHinges;
    [SerializeField] private Quaternion[] foldHingeRest;
    [SerializeField] private Vector3[] foldHingeAxes;

    [SerializeField] private Transform[] blades;
    [SerializeField] private Quaternion[] bladeRest;
    [SerializeField] private Vector3[] bladeStowAxes;
    [SerializeField] private Renderer[] bladeRenderers;

    [SerializeField] private Renderer[] rotorBlurs;
    private readonly float[] visualRpm = new float[2];
    private readonly float[] visualPhase = new float[2];
    private readonly float[] lastBlurAlpha = { -1f, -1f };
    private Color blurTint = Color.white;
    private AircraftThrustFx thrustFx;

    // Both sliding plug doors, dual hoists & fast-rope bars
    [SerializeField] private Transform[] sideDoors;
    [SerializeField] private Vector3[] sideDoorRestLocal;
    [SerializeField] private Vector3[] sideDoorOutDir;
    [SerializeField] private Vector3[] sideDoorAftDir;

    [SerializeField] private Transform[] hoistBooms;
    [SerializeField] private Quaternion[] hoistBoomRest;
    [SerializeField] private Vector3[] hoistBoomAxes;
    [SerializeField] private Transform[] hoistHooks;
    [SerializeField] private Vector3[] hoistHookRestLocal;
    [SerializeField] private LineRenderer[] hoistCables;

    [SerializeField] private Transform[] fastRopeBars;
    [SerializeField] private Quaternion[] fastRopeRest;
    [SerializeField] private Vector3[] fastRopeAxes;

    [SerializeField] private Transform turretYaw;
    [SerializeField] private Transform turretPitch;
    [SerializeField] private Quaternion turretYawRest;
    [SerializeField] private Quaternion turretPitchRest;
    [SerializeField] private Vector3 turretYawAxis;
    [SerializeField] private Vector3 turretPitchAxis;

    // Faceted stealth 30 mm chin chaingun turret visuals synced with live Station 0 Turret/Gun
    [SerializeField] private Transform gunYaw;
    [SerializeField] private Transform gunPitch;
    [SerializeField] private Transform gunBarrel;
    [SerializeField] private Quaternion gunYawRest;
    [SerializeField] private Quaternion gunPitchRest;
    [SerializeField] private Vector3 gunYawAxis;
    [SerializeField] private Vector3 gunPitchAxis;
    [SerializeField] private Vector3 gunBarrelRestPos;
    [SerializeField] private Vector3 gunBarrelAftDir;
    private Turret liveChinTurret;
    private Gun liveChinGun;
    private int lastChinAmmo = -1;
    private float chinRecoil;
    private float nextChinSearch;

    // Toggleable SOLDIERS vs CARGO vs FERRY cabin loadout preset visual groups
    [SerializeField] private GameObject cabinSeatsDeployed;
    [SerializeField] private GameObject cabinSeatsFolded;
    [SerializeField] private GameObject cabinSoldiers;
    [SerializeField] private GameObject cabinCargoPallet;
    [SerializeField] private bool usingBasegameSoldiers;
    [SerializeField] private Light cabinDomeLight;
    private float nextPresetPoll;
    private int appliedPresetCode = -1;

    private MaterialPropertyBlock blurBlock;
    private global::Cockpit flightDeck;
    private readonly ControlInputs displayedLevers = new ControlInputs();

    private void Awake()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        if (prop == null) prop = GetComponent<Sv78Propulsion>();
        if (ops == null) ops = GetComponent<Sv78DoorAndHoistOps>();
        if (damage == null) damage = GetComponent<Sv78Damage>();
        if (stealth == null) stealth = GetComponent<Sv78StealthSystems>();
        if (engine == null) engine = GetComponentInChildren<Turbofan>(true);
        flightDeck = GetComponentInChildren<global::Cockpit>(true);
        blurBlock = new MaterialPropertyBlock();
    }

    internal void Configure(Dictionary<string, Transform> nodes)
    {
        aircraft = GetComponent<Aircraft>();
        prop = GetComponent<Sv78Propulsion>();
        ops = GetComponent<Sv78DoorAndHoistOps>();
        damage = GetComponent<Sv78Damage>();
        stealth = GetComponent<Sv78StealthSystems>();
        engine = GetComponentInChildren<Turbofan>(true);

        Transform Opt(string name) => nodes.TryGetValue(name, out Transform t) ? t : null;
        string[] sides = { "L", "R" };

        pylons = new[] { Opt("BS_SV78_Pylon_L"), Opt("BS_SV78_Pylon_R") };
        pylonRest = new Quaternion[2];
        pylonAxes = new Vector3[2];
        hubs = new[] { Opt("BS_SV78_Hub_L"), Opt("BS_SV78_Hub_R") };
        hubRest = new Quaternion[2];
        hubAxes = new Vector3[2];
        spinnerBeacons = new[]
        {
            Opt("BS_SV78_SpinnerBeacon_L") != null ? Opt("BS_SV78_SpinnerBeacon_L").GetComponent<Renderer>() : null,
            Opt("BS_SV78_SpinnerBeacon_R") != null ? Opt("BS_SV78_SpinnerBeacon_R").GetComponent<Renderer>() : null,
        };
        rotorBlurs = new[]
        {
            Opt("Rotor_L_Blur") != null ? Opt("Rotor_L_Blur").GetComponent<Renderer>() : null,
            Opt("Rotor_R_Blur") != null ? Opt("Rotor_R_Blur").GetComponent<Renderer>() : null,
        };
        for (int s = 0; s < 2; s++)
            if (rotorBlurs[s] != null) rotorBlurs[s].shadowCastingMode = ShadowCastingMode.Off;

        cuffs = new Transform[8];
        cuffRest = new Quaternion[8];
        cuffFeatherAxes = new Vector3[8];
        foldHinges = new Transform[8];
        foldHingeRest = new Quaternion[8];
        foldHingeAxes = new Vector3[8];
        blades = new Transform[8];
        bladeRest = new Quaternion[8];
        bladeStowAxes = new Vector3[8];
        bladeRenderers = new Renderer[8];

        for (int s = 0; s < 2; s++)
        {
            if (pylons[s] != null)
            {
                pylonRest[s] = pylons[s].localRotation;
                pylonAxes[s] = LocalAxis(pylons[s].parent, transform.right);
            }
            if (hubs[s] != null)
            {
                hubRest[s] = hubs[s].localRotation;
                hubAxes[s] = LocalAxis(hubs[s].parent, transform.forward);
            }

            Vector3 hubWorld = hubs[s] != null ? hubs[s].position : Vector3.zero;
            for (int b = 0; b < 4; b++)
            {
                int slot = s * 4 + b;
                Transform cuff = Opt("BS_SV78_Cuff_" + sides[s] + "_" + b);
                Transform hinge = Opt("BS_SV78_FoldHinge_" + sides[s] + "_" + b);
                Transform blade = Opt("BS_SV78_Blade_" + sides[s] + "_" + b);
                cuffs[slot] = cuff;
                foldHinges[slot] = hinge;
                blades[slot] = blade;

                Vector3 rawRadial = hinge != null && (hinge.position - hubWorld).sqrMagnitude > 1e-4f
                    ? (hinge.position - hubWorld)
                    : (cuff != null ? cuff.position - hubWorld : transform.up);
                Vector3 radialWorld = Vector3.ProjectOnPlane(rawRadial, transform.forward).normalized;
                if (radialWorld.sqrMagnitude < 1e-4f) radialWorld = transform.up;
                // Unity left-hand rule: +AngleAxis around Cross(forward, radial) folds radial straight AFT (-forward)!
                Vector3 foldAxisWorld = Vector3.Cross(transform.forward, radialWorld).normalized;

                if (cuff != null)
                {
                    cuffRest[slot] = cuff.localRotation;
                    cuffFeatherAxes[slot] = LocalAxis(cuff.parent, radialWorld);
                }
                if (hinge != null)
                {
                    foldHingeRest[slot] = hinge.localRotation;
                    foldHingeAxes[slot] = LocalAxis(hinge.parent, foldAxisWorld);
                }
                if (blade != null)
                {
                    bladeRest[slot] = blade.localRotation;
                    bladeStowAxes[slot] = LocalAxis(blade.parent, radialWorld);
                    bladeRenderers[slot] = blade.GetComponent<Renderer>();
                }
            }
        }

        foreach (string plumeName in new[] { "BS_SV78_JetPlume_L", "BS_SV78_JetPlume_R" })
        {
            Transform plumeTf = Opt(plumeName);
            if (plumeTf != null && plumeTf.TryGetComponent(out Renderer plumeRen) && plumeRen != null)
            {
                plumeRen.enabled = false;
                plumeRen.shadowCastingMode = ShadowCastingMode.Off;
            }
        }

        sideDoors = new[] { Opt("BS_SV78_SideDoor_L"), Opt("BS_SV78_SideDoor_R") };
        sideDoorRestLocal = new Vector3[2];
        sideDoorOutDir = new Vector3[2];
        sideDoorAftDir = new Vector3[2];
        hoistBooms = new[] { Opt("BS_SV78_HoistBoom_L"), Opt("BS_SV78_HoistBoom_R") };
        hoistBoomRest = new Quaternion[2];
        hoistBoomAxes = new Vector3[2];
        hoistHooks = new[] { Opt("BS_SV78_HoistHook_L"), Opt("BS_SV78_HoistHook_R") };
        hoistHookRestLocal = new Vector3[2];
        hoistCables = new LineRenderer[2];
        fastRopeBars = new[] { Opt("BS_SV78_FastRopeBar_L"), Opt("BS_SV78_FastRopeBar_R") };
        fastRopeRest = new Quaternion[2];
        fastRopeAxes = new Vector3[2];

        for (int s = 0; s < 2; s++)
        {
            float sideSign = s == 0 ? -1f : 1f;
            if (sideDoors[s] != null)
            {
                sideDoorRestLocal[s] = sideDoors[s].localPosition;
                sideDoorOutDir[s] = LocalAxis(sideDoors[s].parent, sideSign * transform.right);
                sideDoorAftDir[s] = LocalAxis(sideDoors[s].parent, -transform.forward);
            }
            if (hoistBooms[s] != null)
            {
                hoistBoomRest[s] = hoistBooms[s].localRotation;
                hoistBoomAxes[s] = LocalAxis(hoistBooms[s].parent, transform.up);
            }
            if (hoistHooks[s] != null)
            {
                hoistHookRestLocal[s] = hoistHooks[s].localPosition;
                hoistCables[s] = SetupHoistCable(hoistHooks[s]);
            }
            if (fastRopeBars[s] != null)
            {
                fastRopeRest[s] = fastRopeBars[s].localRotation;
                fastRopeAxes[s] = LocalAxis(fastRopeBars[s].parent, transform.up);
            }
        }

        turretYaw = Opt("BS_SV78_EOIR_Yaw");
        turretPitch = Opt("BS_SV78_EOIR_Pitch");
        if (turretYaw != null) { turretYawRest = turretYaw.localRotation; turretYawAxis = LocalAxis(turretYaw.parent, transform.up); }
        if (turretPitch != null) { turretPitchRest = turretPitch.localRotation; turretPitchAxis = LocalAxis(turretPitch.parent, transform.right); }

        gunYaw = Opt("BS_SV78_GunTurret_Yaw");
        gunPitch = Opt("BS_SV78_GunTurret_Pitch");
        gunBarrel = Opt("BS_SV78_GunBarrel");
        if (gunYaw != null) { gunYawRest = gunYaw.localRotation; gunYawAxis = LocalAxis(gunYaw.parent, transform.up); }
        if (gunPitch != null) { gunPitchRest = gunPitch.localRotation; gunPitchAxis = LocalAxis(gunPitch.parent, transform.right); }
        if (gunBarrel != null)
        {
            gunBarrelRestPos = gunBarrel.localPosition;
            gunBarrelAftDir = LocalAxis(gunBarrel.parent, -transform.forward);
        }

        cabinSeatsDeployed = Opt("Int_JumpSeats") != null ? Opt("Int_JumpSeats").gameObject : null;
        cabinSeatsFolded = Opt("Int_JumpSeats_Folded") != null ? Opt("Int_JumpSeats_Folded").gameObject : null;
        cabinSoldiers = Opt("Int_CabinSoldiers") != null ? Opt("Int_CabinSoldiers").gameObject : null;
        cabinCargoPallet = Opt("Int_CabinCargo") != null ? Opt("Int_CabinCargo").gameObject : null;
        usingBasegameSoldiers = TryInstallBasegameSoldiers(aircraft, cabinSoldiers);
        if (usingBasegameSoldiers && cabinSeatsDeployed != null) cabinSeatsDeployed.SetActive(false);
        if (cabinSeatsFolded != null) cabinSeatsFolded.SetActive(false);
        if (cabinCargoPallet != null) cabinCargoPallet.SetActive(false);

        Transform centerCabin = Opt("BS_SV78_Fuselage_Center");
        if (centerCabin != null && cabinDomeLight == null)
        {
            var lightGo = new GameObject("Sv78CabinDomeLight");
            lightGo.transform.SetParent(centerCabin, false);
            // Keep the pool of light inside the opening, just below the lintel.
            if (sideDoors[0] != null && sideDoors[1] != null &&
                sideDoors[0].TryGetComponent(out MeshFilter port) && port.sharedMesh != null &&
                sideDoors[1].TryGetComponent(out MeshFilter starboard) && starboard.sharedMesh != null)
            {
                Vector3 left = port.transform.TransformPoint(port.sharedMesh.bounds.center);
                Vector3 right = starboard.transform.TransformPoint(starboard.sharedMesh.bounds.center);
                lightGo.transform.position = (left + right) * .5f + aircraft.transform.up * .39f;
            }
            else lightGo.transform.position = aircraft.transform.TransformPoint(new Vector3(0f, -.58f, .45f));
            Light l = lightGo.AddComponent<Light>();
            l.type = LightType.Point;
            l.range = 1.94f;
            l.color = new Color(1.0f, 0.87f, 0.68f);
            l.enabled = false;
            l.shadows = LightShadows.None;
            l.cullingMask = ~(1 << 21); // Illuminate cabin & basegame soldiers without bleeding into cockpit-only layer
            cabinDomeLight = l;
        }

        blurBlock = new MaterialPropertyBlock();
        lastBlurAlpha[0] = -1f;
        lastBlurAlpha[1] = -1f;
    }

    private void InstallThrustFx()
    {
        if (aircraft == null) return;
        // SV-78 uses non-afterburning cooled stealth turbofans: emit proprotor wash rings only (no exhaust flames).
        AircraftThrustProfile washProfile = AircraftThrustProfile.ForPreset(AircraftThrustPreset.StealthProprotor)
            .WithPlumeEnabled(core: false, outer: false, glow: false, shimmer: false)
            .WithWashRing(true, 1.45f);

        var specs = new List<AircraftThrustEmitterSpec>(2);
        for (int s = 0; s < 2; s++)
        {
            Transform pylon = pylons[s];
            Transform hub = hubs[s];
            Transform anchor = pylon != null ? pylon : hub;
            if (anchor == null) continue;
            Vector3 offset = (pylon != null && hub != null) ? pylon.InverseTransformPoint(hub.position) : Vector3.zero;
            Vector3 localAft = LocalAxis(anchor, -transform.forward);
            Quaternion localRot = Quaternion.FromToRotation(Vector3.back, localAft);
            specs.Add(AircraftThrustEmitterSpec.Create(anchor, washProfile, groupId: s, scale: 1f, localOffset: offset, localRotation: localRot));
        }
        if (specs.Count > 0)
            thrustFx = AircraftThrustFx.Install(aircraft, specs.ToArray(), autoSampleThrottle: false);
    }

    /// <summary>
    /// Replaces SV-78's procedural soldier placeholder mesh with Nuclear Option's real basegame 8-soldier
    /// rear troop bay model (`utilityHelo1_troops_R` from `Troopsx8_UtilityHelo1_R`, 2x4 inward-facing seated
    /// soldiers with native `soldier1` &amp; `aircraft_structure` materials), scaled and planted squarely on
    /// SV-78's cabin floor (`Z_FLOOR`) right behind the sliding plug doors with zero exterior hull clipping.
    /// </summary>
    private static bool TryInstallBasegameSoldiers(Aircraft ac, GameObject soldierAnchor)
    {
        if (ac == null || soldierAnchor == null || Encyclopedia.WeaponLookup == null) return false;
        WeaponMount donor = null;
        if (!Encyclopedia.WeaponLookup.TryGetValue("Troopsx8_UtilityHelo1_R", out donor) || donor == null || donor.prefab == null)
            Encyclopedia.WeaponLookup.TryGetValue("Troopsx8_UtilityHelo1_F", out donor);
        if (donor == null || donor.prefab == null) return false;

        MeshFilter srcFilter = null;
        MeshRenderer srcRenderer = null;
        foreach (MeshFilter mf in donor.prefab.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf == null || mf.sharedMesh == null) continue;
            if (mf.name.IndexOf("soldier", StringComparison.OrdinalIgnoreCase) >= 0 ||
                mf.sharedMesh.name.IndexOf("troop", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                srcFilter = mf;
                srcRenderer = mf.GetComponent<MeshRenderer>();
                break;
            }
        }
        if (srcFilter == null || srcRenderer == null || srcFilter.sharedMesh == null ||
            srcRenderer.sharedMaterials == null || srcRenderer.sharedMaterials.Length == 0)
            return false;

        // Strip the procedural Blender placeholder mesh & renderer cleanly while reusing `Int_CabinSoldiers` as the preset toggle parent
        StripPlaceholderVisual(soldierAnchor);

        Bounds b = srcFilter.sharedMesh.bounds;
        // Uniform 0.85x scale fits 2x4 seated basegame soldiers cleanly inside SV-78's 1.95m x 1.78m x 2.29m cabin
        // (X = +-0.842m clear of outer +-1.035m stealth hull by 19cm, helmets 17cm clear of ceiling, boots on Z_FLOOR!)
        const float soldierScale = 0.85f;
        Vector3 floorBayWorld = ac.transform.TransformPoint(new Vector3(0f, -2.046f, -0.07f));
        Vector3 floorBayLocal = soldierAnchor.transform.InverseTransformPoint(floorBayWorld);
        Vector3 meshOffset = new Vector3(
            floorBayLocal.x - b.center.x * soldierScale,
            floorBayLocal.y - b.min.y * soldierScale,
            floorBayLocal.z - b.center.z * soldierScale);

        var host = new GameObject("Int_CabinSoldiers_Basegame");
        host.layer = soldierAnchor.layer;
        host.transform.SetParent(soldierAnchor.transform, false);
        host.transform.localPosition = meshOffset;
        host.transform.localRotation = Quaternion.identity;
        host.transform.localScale = Vector3.one * soldierScale;
        host.AddComponent<MeshFilter>().sharedMesh = srcFilter.sharedMesh;
        MeshRenderer mr = host.AddComponent<MeshRenderer>();
        mr.sharedMaterials = srcRenderer.sharedMaterials;
        Debug.Log("[SV78] Installed basegame soldier model '" + srcFilter.sharedMesh.name +
                  "' (" + srcFilter.sharedMesh.vertexCount + " verts) into cabin at scale " + soldierScale);
        return true;
    }

    private static void StripPlaceholderVisual(GameObject anchor)
    {
        if (anchor == null) return;
        foreach (Renderer r in anchor.GetComponents<Renderer>())
        {
            if (r == null) continue;
            r.enabled = false;
            r.forceRenderingOff = true;
            if (r is SkinnedMeshRenderer smr) smr.sharedMesh = null;
            Object.DestroyImmediate(r);
        }
        foreach (MeshFilter mf in anchor.GetComponents<MeshFilter>())
        {
            if (mf == null) continue;
            mf.sharedMesh = null;
            Object.DestroyImmediate(mf);
        }
    }

    private void Start()
    {
        if (!Application.isBatchMode && !GameManager.IsHeadless)
            InstallThrustFx();
        if (prop != null) UpdateStopFoldRotors();
        UpdateCabinPresetVisuals();
    }

    private LineRenderer SetupHoistCable(Transform hook)
    {
        LineRenderer lr = hook.gameObject.AddComponent<LineRenderer>();
        lr.useWorldSpace = false;
        lr.positionCount = 2;
        lr.startWidth = 0.018f;
        lr.endWidth = 0.018f;
        Material cableMat = Sv78Materials.GetHoistCableMaterial();
        if (cableMat != null) lr.sharedMaterial = cableMat;
        lr.enabled = false;
        return lr;
    }

    private static Vector3 LocalAxis(Transform parent, Vector3 worldAxis)
    {
        if (parent == null) return worldAxis.normalized;
        Vector3 local = parent.InverseTransformDirection(worldAxis);
        return local.sqrMagnitude > 1e-6f ? local.normalized : Vector3.right;
    }

    // Run before Cockpit.Update so both cyclics, the throttle and the hands share one
    // pose. The aircraft's inputs already include hover stabilization and FBW trim.
    private void Update()
    {
        if (flightDeck == null || aircraft == null) return;
        if (!flightDeck.isActiveAndEnabled || aircraft.disabled || prop == null ||
            !prop.HasPlayerCommand || !GameManager.IsLocalAircraft(aircraft))
        {
            RestoreCockpitInputs();
            return;
        }

        Vector3 request = prop.PilotLevers;
        float blend = flightDeck.inputs == displayedLevers ? 1f - Mathf.Exp(-35f * Time.deltaTime) : 1f;
        displayedLevers.pitch = Mathf.Lerp(displayedLevers.pitch, request.x, blend);
        displayedLevers.roll = Mathf.Lerp(displayedLevers.roll, request.y, blend);
        displayedLevers.throttle = Mathf.Lerp(displayedLevers.throttle, request.z, blend);
        flightDeck.inputs = displayedLevers;
    }

    private void OnDisable() => RestoreCockpitInputs();

    private void RestoreCockpitInputs()
    {
        if (flightDeck != null && aircraft != null && flightDeck.inputs == displayedLevers)
            flightDeck.inputs = aircraft.GetInputs();
    }

    private void LateUpdate()
    {
        if (aircraft == null || prop == null) return;
        UpdateStopFoldRotors();
        UpdateJetPlumes();
        UpdateDoorsAndHoists();
        UpdateEoirTurret();
        UpdateChinGunTurret();
        if (Time.unscaledTime >= nextPresetPoll)
        {
            nextPresetPoll = Time.unscaledTime + 0.35f;
            UpdateCabinPresetVisuals();
        }
    }

    private void UpdateChinGunTurret()
    {
        if (gunYaw == null || gunPitch == null) return;
        if (liveChinTurret == null && Time.unscaledTime >= nextChinSearch)
        {
            nextChinSearch = Time.unscaledTime + 0.5f;
            liveChinTurret = Sv78TransportStores.FindChinTurret(aircraft);
            liveChinGun = liveChinTurret != null ? liveChinTurret.GetComponentInChildren<Gun>(true) : null;
            if (liveChinGun != null) lastChinAmmo = liveChinGun.ammo;
        }

        if (liveChinTurret != null)
        {
            Transform elev = liveChinTurret.elevationTransform != null ? liveChinTurret.elevationTransform : liveChinTurret.transform;
            Vector3 localAim = transform.InverseTransformDirection(elev.forward);
            float yawDeg = Mathf.Clamp(Mathf.Atan2(localAim.x, localAim.z) * Mathf.Rad2Deg, -110f, 110f);
            float pitchDeg = Mathf.Clamp(-Mathf.Asin(Mathf.Clamp(localAim.y, -1f, 1f)) * Mathf.Rad2Deg, -60f, 8f);
            gunYaw.localRotation = Quaternion.AngleAxis(yawDeg, gunYawAxis) * gunYawRest;
            gunPitch.localRotation = Quaternion.AngleAxis(pitchDeg, gunPitchAxis) * gunPitchRest;

            if (liveChinGun != null && gunBarrel != null)
            {
                if (lastChinAmmo >= 0 && liveChinGun.ammo < lastChinAmmo)
                    chinRecoil = 0.045f;
                lastChinAmmo = liveChinGun.ammo;
                chinRecoil = Mathf.MoveTowards(chinRecoil, 0f, 0.45f * Time.deltaTime);
                gunBarrel.localPosition = gunBarrelRestPos + gunBarrelAftDir * chinRecoil;
            }
        }
        else
        {
            gunYaw.localRotation = gunYawRest;
            gunPitch.localRotation = gunPitchRest;
            if (gunBarrel != null) gunBarrel.localPosition = gunBarrelRestPos;
        }
    }

    /// <summary>
    /// Automatically switches between SOLDIERS PRESET (8 armed SOF operators on deployed benches),
    /// CARGO PRESET (benches folded flat against cabin walls + strapped 463L stealth supply pallet),
    /// and FERRY / CLEAN preset based on live cabin WeaponStation / Loadout state (works in-flight AND in Hangar preview!).
    /// </summary>
    private void UpdateCabinPresetVisuals()
    {
        if (aircraft == null || (cabinSoldiers == null && cabinCargoPallet == null)) return;
        // code: 0 = Ferry/Empty folded, 1 = Troops empty (seats down), 2 = Troops aboard (seats + 8 soldiers), 3 = Cargo pallet aboard
        int code = 0;
        bool resolvedFromStations = false;
        if (aircraft.weaponStations != null && aircraft.weaponStations.Count > 0)
        {
            for (int i = 0; i < aircraft.weaponStations.Count; i++)
            {
                WeaponStation ws = aircraft.weaponStations[i];
                if (ws == null) continue;
                CargoKind kind = CargoStationRead.KindOf(ws);
                CargoStationRead.ReadAmmo(ws, out int ammo, out _);
                if (kind == CargoKind.Troops || kind == CargoKind.Paratroopers)
                {
                    code = ammo > 0 ? 2 : 1;
                    resolvedFromStations = true;
                    break;
                }
                if (kind == CargoKind.Cargo && ammo > 0)
                {
                    code = 3;
                    resolvedFromStations = true;
                    break;
                }
            }
        }

        // Hangar preview fallback: read selected WeaponMount from hardpointSets or aircraft.loadout
        if (!resolvedFromStations)
        {
            void CheckMount(WeaponMount m)
            {
                if (m == null) return;
                if (m.Troops || m.jsonKey == Sv78TransportStores.SofTeamKey || m.jsonKey == Sv78TransportStores.Halo8Key)
                    code = 2;
                else if (m.Cargo || m.jsonKey == Sv78TransportStores.SupplyKey)
                    code = 3;
            }
            if (aircraft.weaponManager != null && aircraft.weaponManager.hardpointSets != null)
            {
                for (int i = 0; i < aircraft.weaponManager.hardpointSets.Length && code == 0; i++)
                    CheckMount(aircraft.weaponManager.hardpointSets[i]?.mount.WeaponMount);
            }
            if (code == 0 && aircraft.loadout != null && aircraft.loadout.mounts != null)
            {
                for (int i = 0; i < aircraft.loadout.mounts.Count && code == 0; i++)
                    CheckMount(aircraft.loadout.mounts[i].WeaponMount);
            }
        }

        if (code == appliedPresetCode) return;
        appliedPresetCode = code;

        bool basegameTroopsVisible = usingBasegameSoldiers && code == 2;
        bool seatsDown = (code == 1 || code == 2) && !basegameTroopsVisible;
        if (cabinSeatsDeployed != null) cabinSeatsDeployed.SetActive(seatsDown);
        if (cabinSeatsFolded != null) cabinSeatsFolded.SetActive(!seatsDown && !basegameTroopsVisible);
        if (cabinSoldiers != null) cabinSoldiers.SetActive(code == 2);
        if (cabinCargoPallet != null) cabinCargoPallet.SetActive(code == 3);
    }

    private void UpdateStopFoldRotors()
    {
        float tilt = prop.TiltDeg;
        float featherDelta = prop.FeatherDeg - 90f; // Rest pose is feathered (90 deg)!
        float fold = prop.FoldDeg;
        float stow = prop.StowDeg;
        float phaseFromIndex = prop.RotorPhaseDeg - Sv78StopFoldState.BladeIndexOffsetDeg;
        float dt = Time.deltaTime;

        for (int s = 0; s < 2; s++)
        {
            float sideSign = s == 0 ? -1f : 1f;
            bool detached = damage != null && damage.IsNacelleDetached(s);
            bool driven = !detached && !aircraft.disabled && aircraft.Ignition;
            // The flight model retains nominal hover RPM when parked. Animate the
            // starter and coast-down separately, then follow the indexed fold exactly.
            float rpm = visualRpm[s] = driven
                ? Mathf.Min(prop.RotorRpmRatio, visualRpm[s] + Sv78StopFoldState.RpmSpoolPerSec * dt)
                : Mathf.MoveTowards(visualRpm[s], 0f, Sv78StopFoldState.RpmBrakePerSec * dt);
            bool hideBlades = rpm > 0.45f;
            visualPhase[s] = driven && (hideBlades || rpm >= prop.RotorRpmRatio)
                ? phaseFromIndex
                : Mathf.Repeat(visualPhase[s] + rpm * Sv78StopFoldState.NominalSpinDegPerSec * dt, 360f);

            if (!detached && pylons[s] != null)
                pylons[s].localRotation = Quaternion.AngleAxis(-tilt, pylonAxes[s]) * pylonRest[s];

            if (hubs[s] != null)
                hubs[s].localRotation = Quaternion.AngleAxis(-sideSign * visualPhase[s], hubAxes[s]) * hubRest[s];

            if (rotorBlurs[s] != null)
            {
                bool blurOn = rpm > 0.30f;
                if (rotorBlurs[s].enabled != blurOn) rotorBlurs[s].enabled = blurOn;
                if (blurOn && blurBlock != null)
                {
                    float blurAlpha = Mathf.Lerp(0.45f, 0.92f, Mathf.InverseLerp(0.30f, 1f, rpm))
                                      * Mathf.InverseLerp(0.30f, 0.45f, rpm);
                    if (Mathf.Abs(blurAlpha - lastBlurAlpha[s]) > 0.004f)
                    {
                        lastBlurAlpha[s] = blurAlpha;
                        blurTint.a = blurAlpha;
                        blurBlock.SetColor(BaseColorId, blurTint);
                        rotorBlurs[s].SetPropertyBlock(blurBlock);
                    }
                }
                else
                {
                    lastBlurAlpha[s] = -1f;
                }
            }
            if (spinnerBeacons[s] != null)
            {
                bool beaconOn = driven;
                if (spinnerBeacons[s].enabled != beaconOn) spinnerBeacons[s].enabled = beaconOn;
            }

            for (int b = 0; b < 4; b++)
            {
                int slot = s * 4 + b;
                Renderer br = bladeRenderers[slot];
                if (br != null && br.enabled == hideBlades)
                    br.enabled = !hideBlades;
                if (detached) continue;

                if (cuffs[slot] != null)
                    cuffs[slot].localRotation = Quaternion.AngleAxis(sideSign * featherDelta, cuffFeatherAxes[slot]) * cuffRest[slot];
                if (foldHinges[slot] != null)
                    foldHinges[slot].localRotation = Quaternion.AngleAxis(fold, foldHingeAxes[slot]) * foldHingeRest[slot];
                if (blades[slot] != null)
                    blades[slot].localRotation = Quaternion.AngleAxis(sideSign * stow, bladeStowAxes[slot]) * bladeRest[slot];
            }
        }
    }

    private void UpdateJetPlumes()
    {
        if (thrustFx == null) return;
        float throttle = engine != null ? Mathf.Clamp01(engine.GetThrustRatio()) : 0f;
        float fanShare = Mathf.Clamp01(prop.FanShare);
        float quietMul = (stealth != null && stealth.QuietRotor) ? 0.45f : 1f;
        bool powered = !aircraft.disabled && aircraft.Ignition;

        for (int s = 0; s < 2; s++)
        {
            bool detached = damage != null && damage.IsNacelleDetached(s);
            float health = damage != null ? Mathf.Clamp01(damage.NacelleHealth(s)) : 1f;
            float rpm = visualRpm[s];
            float washLoad = Mathf.Clamp01(rpm * Mathf.Lerp(0.35f, 1.0f, throttle) * (1f - fanShare * 0.65f)) * health;
            var washInput = new AircraftThrustInput(
                throttle: washLoad,
                afterburner: 0f,
                rpmRatio: rpm,
                airDensity: 0f,
                suppression: quietMul,
                powerFactor: washLoad,
                isShutDown: detached || !powered || rpm < 0.15f);
            thrustFx.SetGroup(s, in washInput);
        }
    }

    private void UpdateDoorsAndHoists()
    {
        if (ops == null) return;
        float doorAmt = ops.DoorAmount;
        // The loadout preview calls OpenCanopies on its non-networked copy. Use
        // that animation for the cabin doors without issuing a flight command.
        bool preview = !aircraft.networked && aircraft.canopies is { Length: > 0 } && aircraft.canopies[0] != null;
        if (preview)
            doorAmt = Mathf.Clamp01(aircraft.canopies[0].openAmount);

        if (cabinDomeLight != null)
        {
            bool lit = doorAmt > .001f && (preview || aircraft.Ignition) && !aircraft.disabled;
            if (cabinDomeLight.enabled != lit) cabinDomeLight.enabled = lit;
            if (lit) cabinDomeLight.intensity = Mathf.SmoothStep(0f, 1.35f, doorAmt);
        }
        float pop = Sv78LinkageMath.DoorPopOutM * Mathf.Clamp01(doorAmt / 0.16f);
        float slide = Sv78LinkageMath.DoorSlideAftM * Mathf.Clamp01((doorAmt - 0.12f) / 0.88f);

        float hoistAmt = ops.HoistAmount;
        float boomAmt = Mathf.Clamp01(hoistAmt / 0.45f);
        float cableAmt = Mathf.Clamp01((hoistAmt - 0.45f) / 0.55f);

        for (int s = 0; s < 2; s++)
        {
            float sideSign = s == 0 ? -1f : 1f;
            if (sideDoors[s] != null)
                sideDoors[s].localPosition = sideDoorRestLocal[s] + sideDoorOutDir[s] * pop + sideDoorAftDir[s] * slide;

            if (fastRopeBars[s] != null)
                fastRopeBars[s].localRotation = Quaternion.AngleAxis(sideSign * HoistStowAngleDeg * (1f - doorAmt), fastRopeAxes[s]) * fastRopeRest[s];

            if (hoistBooms[s] != null)
                hoistBooms[s].localRotation = Quaternion.AngleAxis(sideSign * HoistStowAngleDeg * (1f - boomAmt), hoistBoomAxes[s]) * hoistBoomRest[s];

            UpdateHoistHook(s, cableAmt * Sv78DoorAndHoistOps.MaxHoistCableM);
        }
    }

    private void UpdateHoistHook(int side, float drop)
    {
        Transform hook = hoistHooks[side];
        if (hook == null || hook.parent == null) return;
        LineRenderer line = hoistCables[side];
        if (drop <= 0f)
        {
            hook.SetLocalPositionAndRotation(hoistHookRestLocal[side], Quaternion.identity);
            if (line != null && line.enabled) line.enabled = false;
            return;
        }

        // The hook is parented to the rotating boom. Use its actual drum centre
        // and ease from the stowed angle to gravity as the first cable pays out.
        Transform boom = hook.parent;
        Vector3 top = boom.TransformPoint(hoistHookRestLocal[side] + Vector3.up * HoistLeadM);
        Vector3 up = Vector3.Slerp(boom.up, Vector3.up, Mathf.Clamp01(drop / 0.25f));
        float length = Mathf.Min(HoistLeadM + drop, top.GlobalY() - HookClearanceM);
        int mask = (int)PhysicsLayers.StaticsMask | (int)PhysicsLayers.ShipsMask;
        if (length > HoistLeadM && Physics.Raycast(top, -up, out RaycastHit hit,
                length + HookClearanceM, mask, QueryTriggerInteraction.Ignore))
            length = hit.distance - HookClearanceM;
        length = Mathf.Max(HoistLeadM, length);
        hook.SetPositionAndRotation(top - up * length, Quaternion.FromToRotation(boom.up, up) * boom.rotation);

        if (line == null) return;
        line.enabled = length > HoistLeadM;
        if (!line.enabled) return;
        line.SetPosition(0, Vector3.up * length);
        line.SetPosition(1, Vector3.up * HoistLeadM);
    }

    private void UpdateEoirTurret()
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

[DefaultExecutionOrder(-50)]
internal sealed class Sv78GearRig : MonoBehaviour
{
    internal const float MaxSteerDeg = 52f;
    private const float WheelbaseM = 5.096f;
    private const float StowedMainOffset = 1.14f;

    [SerializeField] private LandingGear gear;
    [SerializeField] private Transform mount, brace, upper, lower;
    [SerializeField] private Vector3 mountRest, braceTip, upperArm, lowerArm, hingeAxis;
    [SerializeField] private Quaternion upperRest, lowerRest;
    [SerializeField] private float tuckDistance, braceLength;
    [SerializeField] private Light landingBeam;
    [SerializeField] private Renderer landingLens;
    [SerializeField] private Renderer[] legRenderers;
    [SerializeField] private int side;
    private bool hidden;
    private bool resumeAfterSelfContact;

    internal void Configure(LandingGear leg, int sideSign, string suffix, Dictionary<string, Transform> nodes)
    {
        gear = leg;
        side = sideSign;
        mount = transform.parent;
        mountRest = mount.localPosition;
        hingeAxis = transform.InverseTransformDirection(leg.transform.right);
        float track = Mathf.Abs(mount.parent.InverseTransformPoint(leg.axle.position).x);
        tuckDistance = Mathf.Max(0f, track - StowedMainOffset);
        if (nodes.TryGetValue("GearDragBrace_" + suffix, out Transform arm) && arm != null)
        {
            // Both clevis pins must stay seated as the leg swings forward and translates
            // across the bay. Scale only the span along a frame running from pin to pin.
            Vector3 tip = leg.transform.InverseTransformPoint(leg.axle.position) * (side == 0 ? 0.42f : 0.44f);
            tip.x = -side * 0.006f;
            braceTip = transform.InverseTransformPoint(leg.transform.TransformPoint(tip));
            brace = new GameObject("Sv78DragPin_" + suffix) { layer = arm.gameObject.layer }.transform;
            brace.SetParent(mount, false);
            brace.position = arm.position;
            Vector3 span = transform.localPosition + transform.localRotation * braceTip - brace.localPosition;
            braceLength = span.magnitude;
            brace.localRotation = Quaternion.LookRotation(span, hingeAxis);
            arm.SetParent(brace, true);
        }

        nodes.TryGetValue("GearTorqueUpper_" + suffix, out upper);
        nodes.TryGetValue("GearTorqueLower_" + suffix, out lower);
        if (upper != null && lower != null)
        {
            upper.SetParent(transform, true);
            lower.SetParent(leg.unsprung.transform, true);
            // The authored clevis pins sit at different distances from the common knuckle.
            // Retain the actual rest vectors instead of assuming that each mesh points along +Z.
            Quaternion inverse = Quaternion.Inverse(transform.rotation);
            Vector3 halfSpan = inverse * (lower.position - upper.position) * 0.5f;
            Vector3 offset = inverse * -leg.transform.forward * (side == 0 ? 0.092f : 0.105f);
            upperArm = offset + halfSpan;
            lowerArm = offset - halfSpan;
            upperRest = inverse * upper.rotation;
            lowerRest = inverse * lower.rotation;
        }

        var visible = new List<Renderer>();
        foreach (Renderer r in GetComponentsInChildren<MeshRenderer>(true))
            if (r.enabled) visible.Add(r);
        if (arm != null && arm.TryGetComponent(out Renderer braceRenderer))
            visible.Add(braceRenderer);
        legRenderers = visible.ToArray();
        if (isActiveAndEnabled) gear.onGearBreak += OnBreak;
    }

    internal void BindLandingLight(Renderer lens, Light beam)
    {
        landingLens = lens;
        landingBeam = beam;
    }

    internal void IgnoreSelfContact()
    {
        // The native caller disables itself immediately after BreakWheel returns,
        // even when we suppressed a contact with our own airframe.
        gear.contactCollider = null;
        gear.compressionDistance = 0f;
        resumeAfterSelfContact = true;
    }

    private void OnEnable()
    {
        if (gear != null) gear.onGearBreak += OnBreak;
    }

    private void OnDisable()
    {
        if (gear != null) gear.onGearBreak -= OnBreak;
    }

    private void OnBreak(LandingGear leg)
    {
        if (brace != null) brace.SetParent(transform, true);
        if (landingBeam != null) landingBeam.enabled = false;
        SetHidden(false);
        enabled = false;
    }

    private void FixedUpdate()
    {
        if (gear == null) return;
        if (resumeAfterSelfContact)
        {
            resumeAfterSelfContact = false;
            Aircraft aircraft = gear.aircraft;
            if (aircraft != null && !(aircraft.remoteSim && aircraft.NetId != 0) &&
                aircraft.gearState != LandingGear.GearState.LockedRetracted &&
                gear.attachedPart != null && !gear.attachedPart.IsDetached())
                gear.enabled = true;
        }
        if (side != 0 || !gear.enabled) return;
        // The native wheel retains its last ground speed in flight. Centre the fork while
        // unloaded so a yaw command during a hover landing cannot plant it sideways.
        if (!gear.WeightOnWheel(0.01f))
        {
            gear.steeringLock = 0f;
            return;
        }
        // Limit taxi turns to approximately 0.5 g.
        float speed = gear.groundSpeed;
        float limit = Mathf.Atan2(4.9f * WheelbaseM, speed * speed) * Mathf.Rad2Deg;
        gear.steeringLock = Mathf.Min(MaxSteerDeg, limit) * (1f - Mathf.Clamp01(gear.foldAmount * 5f));
    }

    private void LateUpdate()
    {
        if (gear == null) return;
        bool stowed = gear.aircraft != null && gear.aircraft.gearState == LandingGear.GearState.LockedRetracted;
        if (hidden && stowed) return;
        float fold = Mathf.Clamp01(gear.foldAmount);
        if (side != 0)
        {
            // Slide along the bay rails only after the tyre clears the inner door.
            float tuck = Mathf.SmoothStep(0f, tuckDistance, Mathf.InverseLerp(0.80f, 1f, fold));
            mount.localPosition = mountRest - Vector3.right * (side * tuck);
        }
        if (brace != null && braceLength > 0.001f)
        {
            Vector3 reach = transform.localPosition + transform.localRotation * braceTip - brace.localPosition;
            brace.localRotation = Quaternion.LookRotation(reach, hingeAxis);
            brace.localScale = new Vector3(1f, 1f, reach.magnitude / braceLength);
        }

        if (landingBeam != null) landingBeam.enabled = !stowed && fold < 0.02f;
        if (landingLens != null) landingLens.forceRenderingOff = stowed || fold >= 0.02f;
        SetHidden(stowed);
        if (hidden || upper == null || lower == null) return;
        // Local space avoids jitter from subtracting world positions far from origin.
        Transform unsprung = lower.parent;
        Vector3 span = unsprung.localPosition + unsprung.localRotation * lower.localPosition - upper.localPosition;
        Sv78Vec3 elbow = Sv78LinkageMath.SolveScissorElbow(default, new Sv78Vec3(span.x, span.y, span.z),
            new Sv78Vec3(hingeAxis.x, hingeAxis.y, hingeAxis.z), upperArm.magnitude, lowerArm.magnitude);
        Vector3 target = new Vector3(elbow.X, elbow.Y, elbow.Z);
        upper.localRotation = Quaternion.FromToRotation(upperArm, target) * upperRest;
        lower.localRotation = Quaternion.Inverse(unsprung.localRotation) * Quaternion.FromToRotation(lowerArm, target - span) * lowerRest;
    }

    private void SetHidden(bool stowed)
    {
        if (hidden == stowed) return;
        hidden = stowed;
        foreach (Renderer r in legRenderers)
            if (r != null) r.forceRenderingOff = hidden;
    }
}

internal static class Sv78Lights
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
            records.Add(Bind(aircraft, navL, left, "Port", new Color(1f, 0.05f, 0.02f), null));
        if (nodes.TryGetValue("NavLight_Stbd", out Transform navR) && navR != null)
            records.Add(Bind(aircraft, navR, right, "Stbd", new Color(0.02f, 1f, 0.12f), null));
        if (nodes.TryGetValue("NavLight_Tail", out Transform navTail) && navTail != null)
            records.Add(Bind(aircraft, navTail, landing, "Tail", new Color(1f, 0.94f, 0.83f), null));

        LandingGear noseGear = null;
        foreach (LandingGear g in aircraft.GetComponentsInChildren<LandingGear>(true))
            if (g != null && g.steering) { noseGear = g; break; }
        if (noseGear != null && nodes.TryGetValue("Gear_F", out Transform gearF) && gearF != null)
        {
            var lamp = new GameObject("Sv78LandingLight").transform;
            lamp.SetParent(noseGear.gearHinge, false);
            // Starboard lens of the twin lamp bar authored in build_mechanisms.
            lamp.localPosition = new Vector3(0.045f, -0.1573f, 0.079f);
            lamp.rotation = aircraft.transform.rotation;
            records.Add(Bind(aircraft, lamp, landing, "Landing", Color.white, noseGear));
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
            if (records[i] != null && records[i].renderer != null && records[i].renderer.name == name) return records[i];
        return null;
    }

    private static NavLights.NavLight Bind(Aircraft aircraft, Transform anchor, NavLights.NavLight donor, string suffix, Color color, LandingGear gear)
    {
        var go = new GameObject("Sv78Lamp_" + suffix) { layer = anchor.gameObject.layer };
        go.transform.SetParent(anchor, false);
        go.transform.rotation = gear == null
            ? Quaternion.LookRotation(aircraft.transform.up, aircraft.transform.forward)
            : Quaternion.LookRotation(aircraft.transform.forward - aircraft.transform.up * 0.08f, aircraft.transform.up);
        go.transform.localScale = Vector3.one * (gear == null ? 0.022f : 0.0165f);
        go.AddComponent<MeshFilter>().sharedMesh = Lens();
        MeshRenderer lens = go.AddComponent<MeshRenderer>();
        if (donor.renderer != null) lens.sharedMaterial = donor.renderer.sharedMaterial;
        lens.shadowCastingMode = ShadowCastingMode.Off;
        lens.receiveShadows = false;

        var point = new GameObject("Sv78NavGlow_" + suffix);
        point.transform.SetParent(anchor, false);
        Light light = point.AddComponent<Light>();
        light.type = gear == null ? LightType.Point : LightType.Spot;
        if (gear != null)
        {
            point.transform.rotation = go.transform.rotation;
            light.spotAngle = 38f;
            if (gear.gearHinge.TryGetComponent(out Sv78GearRig rig)) rig.BindLandingLight(lens, light);
        }
        light.color = color;
        light.intensity = gear == null ? 0.45f : 1.6f;
        light.range = gear == null ? 1.6f : 42f;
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
            float a = i * Mathf.PI * 2f / count;
            vertices[i + 1] = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
            triangles[i * 3] = 0;
            triangles[i * 3 + 1] = i + 1;
            triangles[i * 3 + 2] = (i + 1) % count + 1;
        }
        lensMesh = new Mesh { name = "Sv78LightLens", vertices = vertices, triangles = triangles };
        lensMesh.RecalculateNormals();
        lensMesh.RecalculateBounds();
        return lensMesh;
    }
}
