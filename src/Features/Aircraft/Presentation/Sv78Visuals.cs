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
            if (string.Equals(go.name, PrefabAsset, StringComparison.Ordinal)) bodyPrefab = go;
        }
        foreach (Texture2D tex in bundle.LoadAllAssets<Texture2D>())
            if (tex != null && !bundleTextures.ContainsKey(tex.name)) bundleTextures[tex.name] = tex;

        if (bodyPrefab == null) bodyPrefab = bundle.LoadAsset<GameObject>(PrefabAsset);
        if (bodyPrefab != null) AssetStore.UseGameShaders(bodyPrefab);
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
    private static readonly int ZWriteId = Shader.PropertyToID("_ZWrite");

    private static Material[] liveryMaterials;
    private static Texture2D[] liveryTextures;
    private static Material fssArmorMaterial;
    private static Material xvsInteriorDomeMaterial;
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
        if (fssArmorMaterial != null) { Object.Destroy(fssArmorMaterial); fssArmorMaterial = null; }
        if (xvsInteriorDomeMaterial != null) { Object.Destroy(xvsInteriorDomeMaterial); xvsInteriorDomeMaterial = null; }
        if (jetPlumeMaterial != null) { Object.Destroy(jetPlumeMaterial); jetPlumeMaterial = null; }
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

    private static void EnsureLiveryMaterials(Aircraft aircraft, Material bundleSkin)
    {
        if (liveryMaterials != null && liveryMaterials[0] != null) return;

        Material donor = Sv78Visuals.FindDonorAircraftSkin(aircraft);
        Texture baseTex = Sv78Visuals.FindBundleTexture("SV78_Skin_Basecolor");
        if (baseTex == null && bundleSkin.HasProperty("_BaseMap")) baseTex = bundleSkin.GetTexture("_BaseMap");
        Texture normalTex = Sv78Visuals.FindBundleTexture("SV78_Skin_Normal");
        Texture metalTex = Sv78Visuals.FindBundleTexture("SV78_Skin_Metallic");
        Texture aoTex = Sv78Visuals.FindBundleTexture("SV78_Skin_AO");
        Texture dmgBase = Sv78Visuals.FindBundleTexture("SV78_Skin_BasecolorDmg");
        if (dmgBase == null) dmgBase = baseTex;
        Texture dmgNorm = Sv78Visuals.FindBundleTexture("SV78_Skin_NormalDmg");
        if (dmgNorm == null) dmgNorm = normalTex;

        liveryTextures = new Texture2D[4];
        liveryTextures[(int)Sv78LiveryKind.Columbian] = baseTex as Texture2D;
        Texture2D bdfTex = Sv78Visuals.FindBundleTexture("SV78_Skin_BDF_Basecolor");
        liveryTextures[(int)Sv78LiveryKind.Bdf] = bdfTex != null ? bdfTex : baseTex as Texture2D;
        Texture2D palaTex = Sv78Visuals.FindBundleTexture("SV78_Skin_PALA_Basecolor");
        liveryTextures[(int)Sv78LiveryKind.Pala] = palaTex != null ? palaTex : baseTex as Texture2D;
        Texture2D halTex = Sv78Visuals.FindBundleTexture("SV78_Skin_Halyard_Basecolor");
        liveryTextures[(int)Sv78LiveryKind.Halyard] = halTex != null ? halTex : baseTex as Texture2D;

        liveryMaterials = new Material[4];
        string[] names = { "SV78_Skin_Columbian", "SV78_Skin_BDF", "SV78_Skin_PALA", "SV78_Skin_Halyard" };
        for (int i = 0; i < 4; i++)
        {
            Material mat = donor != null
                ? new Material(donor) { name = names[i], hideFlags = HideFlags.DontUnloadUnusedAsset }
                : new Material(bundleSkin) { name = names[i], hideFlags = HideFlags.DontUnloadUnusedAsset };

            Texture tex = liveryTextures[i] != null ? liveryTextures[i] : baseTex;
            if (donor != null)
            {
                if (tex != null) { mat.SetTexture("_Basecolor", tex); mat.SetTexture("_Livery", tex); }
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
            Assign(nodes, "BS_SV78_DoorWindow_L", fssArmorMaterial);
            Assign(nodes, "BS_SV78_DoorWindow_R", fssArmorMaterial);
            Assign(nodes, "BS_SV78_DAIRCM_Top", fssArmorMaterial);
            Assign(nodes, "BS_SV78_DAIRCM_Bot", fssArmorMaterial);
            Assign(nodes, "BS_SV78_DAS_Ports", fssArmorMaterial);
        }

        // 2) Inside-only Clean Outside-View XVS Optical Screen Dome (`cockpitLayer` ONLY, driven by Sv78XvsBootSequence!)
        if (xvsInteriorDomeMaterial == null && lit != null)
        {
            var mat = new Material(lit) { name = "SV78_XVS_InteriorDome", hideFlags = HideFlags.DontUnloadUnusedAsset };
            var tint = new Color(0.04f, 0.10f, 0.14f, 0.03f);
            mat.SetColor(BaseColorId, tint);
            if (mat.HasProperty(ColorId)) mat.SetColor(ColorId, tint);
            mat.SetFloat("_Metallic", 0.02f);
            mat.SetFloat(SmoothnessId, 0.92f);
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 0f);
            mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            mat.SetInt(ZWriteId, 0);
            mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.renderQueue = 3050;
            xvsInteriorDomeMaterial = mat;
        }
        if (xvsInteriorDomeMaterial != null)
        {
            Assign(nodes, "Canopy_Int", xvsInteriorDomeMaterial);
            Assign(nodes, "Canopy_InternalView", xvsInteriorDomeMaterial);
        }

        // 3) Twin Cooled Turbofan Slot Exhaust Plumes (additive URP/Lit, NO normal map)
        foreach (string pName in new[] { "BS_SV78_JetPlume_L", "BS_SV78_JetPlume_R" })
        {
            if (!nodes.TryGetValue(pName, out Transform plumeTf) || plumeTf == null ||
                !plumeTf.TryGetComponent(out Renderer plumeRen) || plumeRen == null) continue;
            if (jetPlumeMaterial == null && plumeRen.sharedMaterial != null)
            {
                var mat = new Material(plumeRen.sharedMaterial) { name = "SV78_JetPlume_Additive", hideFlags = HideFlags.DontUnloadUnusedAsset };
                mat.SetColor(BaseColorId, Color.black);
                if (mat.HasProperty(ColorId)) mat.SetColor(ColorId, Color.black);
                mat.SetColor(EmissionColorId, new Color(1.45f, 0.72f, 0.28f, 1f));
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
            if (jetPlumeMaterial != null) plumeRen.sharedMaterial = jetPlumeMaterial;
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
                if (m.HasProperty("_HitPoints")) m.SetFloat("_HitPoints", part.hitPoints);
                if (m.HasProperty(Sv78Materials.GlossinessId)) m.SetFloat(Sv78Materials.GlossinessId, 0f);
                owned.Add(m);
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
    private float resolveTimer;

    internal Sv78LiveryKind Current { get; private set; } = Sv78LiveryKind.Columbian;
    internal void Configure(Renderer[] renderers) => skinRenderers = renderers;

    private void Awake()
    {
        aircraft = GetComponent<Aircraft>();
        partMaterials = GetComponentsInChildren<Sv78PartMaterials>(true);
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
        string factionName = aircraft.NetworkHQ != null && aircraft.NetworkHQ.faction != null ? aircraft.NetworkHQ.faction.factionName : null;
        string liveryName = ResolveSelectedLiveryName();
        if (string.IsNullOrEmpty(factionName) && string.IsNullOrEmpty(liveryName)) return false;
        Apply(Sv78LinkageMath.ResolveLivery(factionName, liveryName));
        resolved = true;
        return true;
    }

    private string ResolveSelectedLiveryName()
    {
        if (aircraft == null || aircraft.definition == null || aircraft.definition.aircraftParameters == null) return null;
        var list = aircraft.definition.aircraftParameters.liveries;
        if (list == null || list.Count == 0) return null;
        int idx = aircraft.LiveryKey.Index;
        if (idx >= 0 && idx < list.Count && !string.IsNullOrEmpty(list[idx].name)) return list[idx].name;
        return aircraft.LiveryKey.ToString();
    }

    internal void Apply(Sv78LiveryKind kind)
    {
        Current = kind;
        Texture2D tex = Sv78Materials.GetLiveryTexture(kind);
        if (tex != null && partMaterials != null && partMaterials.Length > 0)
        {
            for (int i = 0; i < partMaterials.Length; i++)
                if (partMaterials[i] != null) partMaterials[i].ApplyLiveryTexture(tex);
            return;
        }
        Material shared = Sv78Materials.GetLiveryMaterial(kind);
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

    private static readonly int BaseColorId = ShaderIds.BaseColor;
    private static readonly int EmissionColorId = ShaderIds.EmissionColor;

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Sv78Propulsion prop;
    [SerializeField] private Sv78DoorAndHoistOps ops;
    [SerializeField] private Sv78Damage damage;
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
    [SerializeField] private Transform[] jetPlumes;
    [SerializeField] private Renderer[] jetPlumeRenderers;
    [SerializeField] private Vector3[] jetPlumeRestScale;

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
    [SerializeField] private Transform[] hoistDropPoints;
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

    // Toggleable SOLDIERS vs CARGO vs FERRY cabin loadout preset visual groups
    [SerializeField] private GameObject cabinSeatsDeployed;
    [SerializeField] private GameObject cabinSeatsFolded;
    [SerializeField] private GameObject cabinSoldiers;
    [SerializeField] private GameObject cabinCargoPallet;
    private float nextPresetPoll;
    private int appliedPresetCode = -1;

    private MaterialPropertyBlock blurBlock;
    private MaterialPropertyBlock plumeBlock;

    private void Awake()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        if (prop == null) prop = GetComponent<Sv78Propulsion>();
        if (ops == null) ops = GetComponent<Sv78DoorAndHoistOps>();
        if (damage == null) damage = GetComponent<Sv78Damage>();
        if (engine == null) engine = GetComponentInChildren<Turbofan>(true);
        blurBlock = new MaterialPropertyBlock();
        plumeBlock = new MaterialPropertyBlock();
    }

    internal void Configure(Dictionary<string, Transform> nodes)
    {
        aircraft = GetComponent<Aircraft>();
        prop = GetComponent<Sv78Propulsion>();
        ops = GetComponent<Sv78DoorAndHoistOps>();
        damage = GetComponent<Sv78Damage>();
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

        jetPlumes = new[] { Opt("BS_SV78_JetPlume_L"), Opt("BS_SV78_JetPlume_R") };
        jetPlumeRenderers = new Renderer[2];
        jetPlumeRestScale = new Vector3[2];
        for (int s = 0; s < 2; s++)
        {
            if (jetPlumes[s] == null) continue;
            jetPlumeRestScale[s] = jetPlumes[s].localScale;
            jetPlumeRenderers[s] = jetPlumes[s].GetComponent<Renderer>();
            if (jetPlumeRenderers[s] != null)
            {
                jetPlumeRenderers[s].enabled = false;
                jetPlumeRenderers[s].shadowCastingMode = ShadowCastingMode.Off;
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
        hoistDropPoints = new[] { Opt("HoistDropPoint_L"), Opt("HoistDropPoint_R") };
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

        cabinSeatsDeployed = Opt("Int_JumpSeats") != null ? Opt("Int_JumpSeats").gameObject : null;
        cabinSeatsFolded = Opt("Int_JumpSeats_Folded") != null ? Opt("Int_JumpSeats_Folded").gameObject : null;
        cabinSoldiers = Opt("Int_CabinSoldiers") != null ? Opt("Int_CabinSoldiers").gameObject : null;
        cabinCargoPallet = Opt("Int_CabinCargo") != null ? Opt("Int_CabinCargo").gameObject : null;
        if (cabinSeatsFolded != null) cabinSeatsFolded.SetActive(false);
        if (cabinCargoPallet != null) cabinCargoPallet.SetActive(false);

        blurBlock = new MaterialPropertyBlock();
        plumeBlock = new MaterialPropertyBlock();
    }

    private static LineRenderer SetupHoistCable(Transform hook)
    {
        LineRenderer lr = hook.gameObject.AddComponent<LineRenderer>();
        lr.useWorldSpace = true;
        lr.positionCount = 2;
        lr.startWidth = 0.018f;
        lr.endWidth = 0.018f;
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader != null)
        {
            var mat = new Material(shader) { name = "SV78_HoistCable" };
            mat.SetColor(BaseColorId, new Color(0.24f, 0.26f, 0.28f, 1f));
            mat.SetFloat("_Metallic", 0.78f);
            mat.SetFloat("_Smoothness", 0.55f);
            lr.sharedMaterial = mat;
        }
        lr.enabled = false;
        return lr;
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
        UpdateStopFoldRotors();
        UpdateJetPlumes();
        UpdateDoorsAndHoists();
        UpdateEoirTurret();
        if (Time.unscaledTime >= nextPresetPoll)
        {
            nextPresetPoll = Time.unscaledTime + 0.5f;
            UpdateCabinPresetVisuals();
        }
    }

    /// <summary>
    /// Automatically switches between SOLDIERS PRESET (8 armed SOF operators on deployed benches),
    /// CARGO PRESET (benches folded flat against cabin walls + strapped 463L stealth supply pallet),
    /// and FERRY / CLEAN preset based on live cabin WeaponStation loadout and remaining ammo!
    /// </summary>
    private void UpdateCabinPresetVisuals()
    {
        if (aircraft == null || (cabinSoldiers == null && cabinCargoPallet == null)) return;
        // code: 0 = Ferry/Empty folded, 1 = Troops empty (seats down), 2 = Troops aboard (seats + 8 soldiers), 3 = Cargo pallet aboard
        int code = 0;
        if (aircraft.weaponStations != null)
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
                    break;
                }
                if (kind == CargoKind.Cargo && ammo > 0)
                {
                    code = 3;
                    break;
                }
            }
        }
        if (code == appliedPresetCode) return;
        appliedPresetCode = code;

        bool seatsDown = code == 1 || code == 2;
        if (cabinSeatsDeployed != null) cabinSeatsDeployed.SetActive(seatsDown);
        if (cabinSeatsFolded != null) cabinSeatsFolded.SetActive(!seatsDown);
        if (cabinSoldiers != null) cabinSoldiers.SetActive(code == 2);
        if (cabinCargoPallet != null) cabinCargoPallet.SetActive(code == 3);
    }

    private void UpdateStopFoldRotors()
    {
        float tilt = prop.TiltDeg;
        float featherDelta = prop.FeatherDeg - 90f; // Rest pose is feathered (90 deg)!
        float fold = prop.FoldDeg;
        float stow = prop.StowDeg;
        float rpm = prop.RotorRpmRatio;
        float phaseFromIndex = prop.RotorPhaseDeg - Sv78StopFoldState.BladeIndexOffsetDeg;

        bool showBlur = rpm > 0.30f && fold < 4f;
        bool hideBlades = rpm > 0.45f && fold < 4f;
        float blurAlpha = Mathf.Lerp(0.45f, 0.92f, Mathf.InverseLerp(0.30f, 1f, rpm));

        for (int s = 0; s < 2; s++)
        {
            float sideSign = s == 0 ? -1f : 1f;
            bool detached = damage != null && damage.IsNacelleDetached(s);

            if (!detached && pylons[s] != null)
                pylons[s].localRotation = Quaternion.AngleAxis(-tilt, pylonAxes[s]) * pylonRest[s];

            if (hubs[s] != null)
                hubs[s].localRotation = Quaternion.AngleAxis(-sideSign * phaseFromIndex, hubAxes[s]) * hubRest[s];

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

            for (int b = 0; b < 4; b++)
            {
                int slot = s * 4 + b;
                if (cuffs[slot] != null)
                    cuffs[slot].localRotation = Quaternion.AngleAxis(sideSign * featherDelta, cuffFeatherAxes[slot]) * cuffRest[slot];
                if (foldHinges[slot] != null)
                    foldHinges[slot].localRotation = Quaternion.AngleAxis(fold, foldHingeAxes[slot]) * foldHingeRest[slot];
                if (blades[slot] != null)
                    blades[slot].localRotation = Quaternion.AngleAxis(sideSign * stow, bladeStowAxes[slot]) * bladeRest[slot];

                Renderer br = bladeRenderers[slot];
                if (br != null && br.enabled == hideBlades)
                    br.enabled = !hideBlades;
            }
        }
    }

    private void UpdateJetPlumes()
    {
        float throttle = engine != null ? Mathf.Clamp01(engine.GetThrustRatio()) : 0f;
        bool active = prop.JetPlumeActive;
        for (int s = 0; s < 2; s++)
        {
            Renderer r = jetPlumeRenderers[s];
            Transform t = jetPlumes[s];
            if (r == null || t == null) continue;
            bool on = active && (damage == null || !damage.IsNacelleDetached(s));
            if (r.enabled != on) r.enabled = on;
            if (!on) continue;

            float power = Mathf.Clamp01(prop.FanShare * Mathf.Lerp(0.30f, 1.0f, throttle));
            float pulse = 1f + 0.04f * Mathf.Sin(Time.time * 43f + s * 1.7f);
            t.localScale = new Vector3(
                jetPlumeRestScale[s].x * Mathf.Lerp(0.75f, 1.02f, power),
                jetPlumeRestScale[s].y * Mathf.Lerp(0.75f, 1.02f, power),
                jetPlumeRestScale[s].z * Mathf.Lerp(0.35f, 1.15f, power) * pulse);
            if (plumeBlock != null)
            {
                r.GetPropertyBlock(plumeBlock);
                plumeBlock.SetColor(EmissionColorId, new Color(1.45f, 0.72f, 0.28f, 1f) * Mathf.Lerp(0.35f, 1.25f, power));
                r.SetPropertyBlock(plumeBlock);
            }
        }
    }

    private void UpdateDoorsAndHoists()
    {
        if (ops == null) return;
        float doorAmt = ops.DoorAmount;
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

            if (hoistHooks[s] != null)
            {
                float drop = cableAmt * Sv78DoorAndHoistOps.MaxHoistCableM;
                Vector3 dropVec = hoistHooks[s].parent != null
                    ? hoistHooks[s].parent.InverseTransformVector(-transform.up * drop)
                    : Vector3.down * drop;
                hoistHooks[s].localPosition = hoistHookRestLocal[s] + dropVec;

                LineRenderer lr = hoistCables[s];
                if (lr != null)
                {
                    bool show = cableAmt > 0.02f;
                    if (lr.enabled != show) lr.enabled = show;
                    if (show)
                    {
                        Vector3 top = hoistDropPoints[s] != null ? hoistDropPoints[s].position : hoistHooks[s].position + transform.up * drop;
                        lr.SetPosition(0, top);
                        lr.SetPosition(1, hoistHooks[s].position);
                    }
                }
            }
        }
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

internal sealed class Sv78GearRig : MonoBehaviour
{
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private LandingGear[] gears;
    [SerializeField] private UnitPart[] gearParts;
    [SerializeField] private Transform[] hinges;
    [SerializeField] private Quaternion[] hingeBaseRot;
    [SerializeField] private Transform[] unsprungs;
    [SerializeField] private Transform[] wheels;
    [SerializeField] private Quaternion[] wheelBaseRot;
    [SerializeField] private Transform[] upperScissors;
    [SerializeField] private Transform[] lowerScissors;
    [SerializeField] private Transform[] upperPivots;
    [SerializeField] private Transform[] lowerPivots;
    [SerializeField] private float[] scissorLens;

    internal void Configure(
        Aircraft owner, LandingGear[] gearList, Transform[] hingeList, Transform[] unsprungList, Dictionary<string, Transform> nodes)
    {
        aircraft = owner;
        gears = gearList;
        int n = gears.Length;
        hinges = hingeList;
        hingeBaseRot = new Quaternion[n];
        unsprungs = unsprungList;
        gearParts = new UnitPart[n];
        wheels = new Transform[n];
        wheelBaseRot = new Quaternion[n];
        upperScissors = new Transform[n];
        lowerScissors = new Transform[n];
        upperPivots = new Transform[n];
        lowerPivots = new Transform[n];
        scissorLens = new float[n];

        for (int i = 0; i < n; i++)
        {
            hingeBaseRot[i] = hinges[i] != null ? hinges[i].localRotation : Quaternion.identity;
            LandingGear g = gears[i];
            if (g == null) continue;
            gearParts[i] = g.attachedPart;
            string side = g.steering ? "F" : (i == 1 ? "L" : "R");
            if (nodes.TryGetValue("Wheel_" + side, out Transform w) && w != null)
            {
                wheels[i] = w;
                wheelBaseRot[i] = w.localRotation;
            }

            nodes.TryGetValue("GearTorqueUpper_" + side, out Transform upper);
            nodes.TryGetValue("GearTorqueLower_" + side, out Transform lower);
            upperScissors[i] = upper;
            lowerScissors[i] = lower;
            if (upper != null && lower != null && hinges[i] != null && unsprungs[i] != null)
            {
                upperPivots[i] = CreateAnchor("Sv78ScissorUp_" + side, hinges[i], upper.position);
                lowerPivots[i] = CreateAnchor("Sv78ScissorLo_" + side, unsprungs[i], lower.position);
                upper.SetParent(upperPivots[i], true);
                lower.SetParent(lowerPivots[i], true);
                scissorLens[i] = Mathf.Max(0.14f, Vector3.Distance(upper.position, lower.position) * 0.65f);
            }
        }
    }

    private static Transform CreateAnchor(string name, Transform parent, Vector3 worldPos)
    {
        var go = new GameObject(name) { layer = parent.gameObject.layer };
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

            // Main wheels (i == 1, 2) twist 90 deg flat into the slim sponson fairings as gear retracts!
            if (i > 0 && wheels[i] != null)
            {
                float fold = Mathf.Clamp01(Quaternion.Angle(hinges[i].localRotation, hingeBaseRot[i]) / 88f);
                float sideSign = i == 1 ? -1f : 1f;
                wheels[i].localRotation = Quaternion.AngleAxis(sideSign * 90f * fold, Vector3.forward) * wheelBaseRot[i];
            }

            if (upperScissors[i] != null && lowerScissors[i] != null && upperPivots[i] != null && lowerPivots[i] != null)
            {
                Sv78Vec3 u = new Sv78Vec3(upperPivots[i].position.x, upperPivots[i].position.y, upperPivots[i].position.z);
                Sv78Vec3 l = new Sv78Vec3(lowerPivots[i].position.x, lowerPivots[i].position.y, lowerPivots[i].position.z);
                Vector3 aftV = -hinges[i].forward;
                Sv78Vec3 elb = Sv78LinkageMath.SolveScissorElbow(u, l, new Sv78Vec3(aftV.x, aftV.y, aftV.z), scissorLens[i]);
                Vector3 elbowWorld = new Vector3(elb.X, elb.Y, elb.Z);
                upperScissors[i].LookAt(elbowWorld, hinges[i].right);
                lowerScissors[i].LookAt(elbowWorld, unsprungs[i].right);
            }
        }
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
            lamp.SetParent(gearF, false);
            lamp.localPosition = new Vector3(0f, -0.22f, 0.06f);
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
        go.transform.localScale = Vector3.one * (gear == null ? 0.022f : 0.036f);
        go.AddComponent<MeshFilter>().sharedMesh = Lens();
        MeshRenderer lens = go.AddComponent<MeshRenderer>();
        if (donor.renderer != null) lens.sharedMaterial = donor.renderer.sharedMaterial;
        lens.shadowCastingMode = ShadowCastingMode.Off;
        lens.receiveShadows = false;

        var point = new GameObject("Sv78NavGlow_" + suffix);
        point.transform.SetParent(anchor, false);
        Light light = point.AddComponent<Light>();
        light.type = LightType.Point;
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
