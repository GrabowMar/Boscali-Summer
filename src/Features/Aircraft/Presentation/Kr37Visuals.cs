using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

internal enum Kr37LiveryKind
{
    Default = 0,
    BdfDigitalGrey = 1,
    PalaMatteBlack = 2,
    FactoryTwoTone = 3,
}

internal static class Kr37Visuals
{
    internal const string InternalsBundle = "BoscaliSummer.KR37Rosomakha.internals.bundle";
    private const string NativeSkinShader = "Shader Graphs/AircraftSkin";
    private const int MaxBundleBytes = 256 * 1024 * 1024;

    private static GameObject airframePrefab;
    private static GameObject krd9Prefab;
    private static bool loaded;
    private static readonly Dictionary<string, Texture2D> bundleTextures = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Material> bundleMaterials = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);
    private static Material[] liveryMaterials;
    private static Texture2D[] liveryTextures;
    private static Sprite cachedMapIcon;
    private static Sprite cachedStoresProfile;
    private static Sprite cachedAirframeDiagram;

    internal static void Release()
    {
        AssetStore.ReleaseBundle(Kr37Domain.BundleName, true);
        airframePrefab = null;
        krd9Prefab = null;
        loaded = false;
        bundleTextures.Clear();
        bundleMaterials.Clear();
        if (liveryMaterials != null)
        {
            for (int i = 0; i < liveryMaterials.Length; i++)
            {
                if (liveryMaterials[i] != null) Object.Destroy(liveryMaterials[i]);
            }
            liveryMaterials = null;
        }
        liveryTextures = null;
        cachedMapIcon = null;
        cachedStoresProfile = null;
        cachedAirframeDiagram = null;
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

    internal static GameObject LoadKrd9Prefab()
    {
        EnsureLoaded();
        return krd9Prefab;
    }

    internal static Sprite LoadMapIcon()
    {
        if (cachedMapIcon != null) return cachedMapIcon;
        cachedMapIcon = AssetStore.Sprite(Kr37Domain.MapIconAsset, 100f, 512 * 1024);
        if (cachedMapIcon != null) cachedMapIcon.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return cachedMapIcon;
    }

    internal static Sprite LoadStoresProfile()
    {
        if (cachedStoresProfile != null) return cachedStoresProfile;
        cachedStoresProfile = AssetStore.Sprite(Kr37Domain.StoresProfileAsset, 100f, 1024 * 1024);
        if (cachedStoresProfile == null)
            cachedStoresProfile = AssetStore.Sprite(Kr37Domain.StoresProfileAsset + ".png", 100f, 1024 * 1024);
        if (cachedStoresProfile != null) cachedStoresProfile.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return cachedStoresProfile;
    }

    internal static Sprite LoadAirframeDiagram()
    {
        if (cachedAirframeDiagram != null) return cachedAirframeDiagram;
        cachedAirframeDiagram = AssetStore.Sprite(Kr37Domain.AirframeDiagramAsset, 100f, 1024 * 1024);
        if (cachedAirframeDiagram == null)
            cachedAirframeDiagram = AssetStore.Sprite(Kr37Domain.AirframeDiagramAsset + ".png", 100f, 1024 * 1024);
        if (cachedAirframeDiagram != null) cachedAirframeDiagram.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return cachedAirframeDiagram;
    }

    internal static bool HasBundlePrefab
    {
        get
        {
            EnsureLoaded();
            return airframePrefab != null;
        }
    }

    private static readonly string[] BundleTextureProperties =
    {
        "_BaseMap", "_MainTex", "_BumpMap", "_MetallicGlossMap", "_OcclusionMap", "_EmissionMap",
        "_Basecolor", "_Normal", "_Metallic", "_AO", "_BasecolorDmg", "_NormalDmg", "_Livery"
    };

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
        AssetBundle bundle = AssetStore.Bundle(Kr37Domain.BundleName, MaxBundleBytes);
        if (bundle == null)
        {
            Debug.LogWarning("[KR37] kr37-rosomakha.bundle is not present in AssetStore.");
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
            if (string.Equals(go.name, Kr37Domain.AirframePrefabName, StringComparison.Ordinal)) airframePrefab = go;
            else if (string.Equals(go.name, Kr37Domain.Krd9PrefabName, StringComparison.Ordinal)) krd9Prefab = go;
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

        if (airframePrefab == null) airframePrefab = bundle.LoadAsset<GameObject>(Kr37Domain.AirframePrefabName);
        if (airframePrefab != null) AssetStore.UseGameShaders(airframePrefab);
        if (krd9Prefab == null) krd9Prefab = bundle.LoadAsset<GameObject>(Kr37Domain.Krd9PrefabName);
        if (krd9Prefab != null) AssetStore.UseGameShaders(krd9Prefab);

        Debug.Log("[KR37] Bundle loaded: airframe=" + (airframePrefab != null) +
                  ", krd9=" + (krd9Prefab != null) +
                  ", textures=" + bundleTextures.Count +
                  ", materials=" + bundleMaterials.Count);
    }

    internal static Dictionary<string, Transform> InstallModel(Aircraft aircraft)
    {
        var nodes = new Dictionary<string, Transform>(StringComparer.Ordinal);
        EnsureLoaded();
        if (airframePrefab == null)
            throw new InvalidOperationException("KR-37 Rosomakha bundle prefab 'BS_KR37Rosomakha' could not be loaded.");

        Transform root = aircraft.transform;
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            if (r != null) r.enabled = false;
        foreach (Collider c in root.GetComponentsInChildren<Collider>(true))
            if (c != null) c.enabled = false;

        GameObject art = Object.Instantiate(airframePrefab, root, false);
        art.name = "KR37Art";
        art.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        // Scale the authored meshes and anchors together before the game binds physics and cockpit systems.
        art.transform.localScale = Vector3.one * Kr37Domain.AirframeScale;

        foreach (Transform t in art.GetComponentsInChildren<Transform>(true))
        {
            if (t == null) continue;
            t.gameObject.layer = root.gameObject.layer;
            if (!nodes.ContainsKey(t.name)) nodes.Add(t.name, t);
        }

        if (nodes.TryGetValue("BS_KR37_Fuselage_Radome", out Transform radome) && radome != null &&
            root.InverseTransformPoint(radome.position).z < 2f)
        {
            art.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
        }
        AirframeInternals.Install(InternalsBundle, "KR37_Skin", art.transform, nodes);

        foreach (Collider c in art.GetComponentsInChildren<Collider>(true))
            if (c != null) Object.DestroyImmediate(c);

        return nodes;
    }

    internal static void RefitMaterials(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        var skins = new List<Renderer>();
        var slots = new List<byte>();
        foreach (Transform t in nodes.Values)
        {
            if (t == null || !t.TryGetComponent(out Renderer r)) continue;
            int slot = Array.FindIndex(r.sharedMaterials, m => m != null && m.name.StartsWith("KR37_Skin", StringComparison.Ordinal));
            if (slot < 0) continue;
            skins.Add(r);
            slots.Add((byte)slot);
        }

        if (skins.Count == 0)
        {
            Debug.LogWarning("[KR37] No KR37_Skin renderers found on bundle prefab.");
            return;
        }

        EnsureLiveryMaterials(aircraft, skins[0].sharedMaterials[slots[0]]);

        for (int i = 0; i < skins.Count; i++)
        {
            Material[] worn = skins[i].sharedMaterials;
            worn[slots[i]] = GetLiveryMaterial(Kr37LiveryKind.Default);
            skins[i].sharedMaterials = worn;
        }

        AirframeSkin.Wire(aircraft, skins, slots);
        aircraft.gameObject.AddComponent<Kr37LiverySwapper>();
    }

    internal static Material FindDonorAircraftSkin(Aircraft aircraft)
    {
        foreach (Renderer r in aircraft.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null) continue;
            Material[] mats = r.sharedMaterials;
            if (mats == null) continue;
            for (int i = 0; i < mats.Length; i++)
            {
                Material m = mats[i];
                if (m != null && m.shader != null && m.shader.name == NativeSkinShader) return m;
            }
        }
        return null;
    }

    internal static Material GetLiveryMaterial(Kr37LiveryKind kind)
    {
        int idx = (int)kind;
        if (liveryMaterials != null && idx >= 0 && idx < liveryMaterials.Length && liveryMaterials[idx] != null)
            return liveryMaterials[idx];
        return liveryMaterials != null && liveryMaterials.Length > 0 ? liveryMaterials[0] : null;
    }

    internal static Texture2D GetLiveryTexture(Kr37LiveryKind kind)
    {
        int idx = (int)kind;
        if (liveryTextures != null && idx >= 0 && idx < liveryTextures.Length) return liveryTextures[idx];
        return null;
    }

    internal static Material BuildKrd9SkinMaterial(Aircraft donorAircraft)
    {
        EnsureLoaded();
        Material template = GetLiveryMaterial(Kr37LiveryKind.Default);
        if (template == null && donorAircraft != null)
        {
            bundleMaterials.TryGetValue("KR37_Skin", out Material authoredSkin);
            EnsureLiveryMaterials(donorAircraft, authoredSkin);
            template = GetLiveryMaterial(Kr37LiveryKind.Default);
        }
        return template;
    }

    private static Texture ResolveAuthoredTexture(string texName, Material fallbackMat, string fallbackProp)
    {
        Texture2D found = FindBundleTexture(texName);
        if (found != null) return found;
        if (fallbackMat != null && fallbackMat.HasProperty(fallbackProp))
            return fallbackMat.GetTexture(fallbackProp);
        return null;
    }

    private static void EnsureLiveryMaterials(Aircraft aircraft, Material bundleSkin)
    {
        if (liveryMaterials != null && liveryMaterials[0] != null) return;

        EnsureLoaded();
        Material donor = FindDonorAircraftSkin(aircraft);
        bundleMaterials.TryGetValue("KR37_Skin", out Material authoredSkin);
        if (authoredSkin == null && bundleSkin != null && bundleSkin != donor) authoredSkin = bundleSkin;
        bundleMaterials.TryGetValue("KR37_Skin_BDF", out Material bdfMat);
        bundleMaterials.TryGetValue("KR37_Skin_PALA", out Material palaMat);
        bundleMaterials.TryGetValue("KR37_Skin_Factory", out Material factoryMat);

        Texture baseTex = ResolveAuthoredTexture("KR37_Skin_Basecolor", authoredSkin, "_BaseMap");
        if (baseTex == null) baseTex = ResolveAuthoredTexture("KR37_Skin_Basecolor", authoredSkin, "_Basecolor");

        Texture normalTex = ResolveAuthoredTexture("KR37_Skin_Normal", authoredSkin, "_BumpMap");
        Texture metalTex = ResolveAuthoredTexture("KR37_Skin_Metallic", authoredSkin, "_MetallicGlossMap");
        Texture aoTex = ResolveAuthoredTexture("KR37_Skin_AO", authoredSkin, "_OcclusionMap");

        Texture scars = AirframeInternals.Map(InternalsBundle, "Damage");
        Texture dmgNorm = AirframeInternals.Map(InternalsBundle, "NormalDmg");

        Texture2D bdfTex = ResolveAuthoredTexture("KR37_Skin_BDF_Basecolor", bdfMat, "_BaseMap") as Texture2D;
        Texture2D palaTex = ResolveAuthoredTexture("KR37_Skin_PALA_Basecolor", palaMat, "_BaseMap") as Texture2D;
        Texture2D factoryTex = ResolveAuthoredTexture("KR37_Skin_Factory_Basecolor", factoryMat, "_BaseMap") as Texture2D;

        if (baseTex == null || normalTex == null || metalTex == null || aoTex == null)
        {
            Debug.LogWarning("[KR37] Authored skin texture(s) missing: base=" + (baseTex != null) +
                             ", normal=" + (normalTex != null) +
                             ", metal=" + (metalTex != null) +
                             ", ao=" + (aoTex != null));
        }

        liveryTextures = new Texture2D[4];
        liveryTextures[(int)Kr37LiveryKind.Default] = baseTex as Texture2D;
        liveryTextures[(int)Kr37LiveryKind.BdfDigitalGrey] = bdfTex != null ? bdfTex : baseTex as Texture2D;
        liveryTextures[(int)Kr37LiveryKind.PalaMatteBlack] = palaTex != null ? palaTex : baseTex as Texture2D;
        liveryTextures[(int)Kr37LiveryKind.FactoryTwoTone] = factoryTex != null ? factoryTex : baseTex as Texture2D;

        liveryMaterials = new Material[4];
        string[] names = { "KR37_Skin_Base", "KR37_Skin_BDF", "KR37_Skin_PALA", "KR37_Skin_Factory" };
        for (int i = 0; i < 4; i++)
        {
            Material template = donor != null ? donor : (authoredSkin != null ? authoredSkin : bundleSkin);
            Material mat = template != null
                ? new Material(template) { name = names[i], hideFlags = HideFlags.DontUnloadUnusedAsset }
                : new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = names[i], hideFlags = HideFlags.DontUnloadUnusedAsset };

            Texture tex = liveryTextures[i] != null ? liveryTextures[i] : baseTex;
            if (donor != null)
            {
                if (tex != null)
                {
                    mat.SetTexture("_Basecolor", tex);
                    mat.SetTexture(ShaderIds.Livery, tex);
                }
                if (normalTex != null) mat.SetTexture("_Normal", normalTex);
                if (metalTex != null) mat.SetTexture("_Metallic", metalTex);
                if (aoTex != null) mat.SetTexture("_AO", aoTex);
                if (scars != null) mat.SetTexture("_BasecolorDmg", scars);
                if (dmgNorm != null) mat.SetTexture("_NormalDmg", dmgNorm);
                ResetSkinScalars(mat);
            }
            else if (tex != null && mat.HasProperty(ShaderIds.BaseMap))
            {
                mat.SetTexture(ShaderIds.BaseMap, tex);
                if (mat.HasProperty(ShaderIds.BaseColor)) mat.SetColor(ShaderIds.BaseColor, Color.white);
                if (mat.HasProperty(ShaderIds.Color)) mat.SetColor(ShaderIds.Color, Color.white);
            }
            liveryMaterials[i] = mat;
        }
    }

    internal static void ResetSkinScalars(Material mat)
    {
        if (mat == null) return;
        if (mat.HasProperty(ShaderIds.BaseColor)) mat.SetColor(ShaderIds.BaseColor, Color.white);
        if (mat.HasProperty(ShaderIds.Color)) mat.SetColor(ShaderIds.Color, Color.white);
        if (mat.HasProperty(ShaderIds.EmissionColor)) mat.SetColor(ShaderIds.EmissionColor, Color.black);
        if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", 0f);
        if (mat.HasProperty("_GlossMapScale")) mat.SetFloat("_GlossMapScale", 0f);
        if (mat.HasProperty("_GlossyReflections")) mat.SetFloat("_GlossyReflections", 0f);
        if (!mat.HasTexture("_MetallicGlossMap") && mat.HasFloat(ShaderIds.Metallic))
        {
            mat.SetFloat(ShaderIds.Metallic, 0f);
            if (mat.HasProperty(ShaderIds.Smoothness)) mat.SetFloat(ShaderIds.Smoothness, 0.5f);
        }
        if (mat.HasProperty(ShaderIds.BumpScale)) mat.SetFloat(ShaderIds.BumpScale, 0.62f);
        if (mat.HasProperty(ShaderIds.OcclusionStrength)) mat.SetFloat(ShaderIds.OcclusionStrength, 1f);
        if (mat.HasProperty("_Damage")) mat.SetFloat("_Damage", 0f);
        if (mat.HasProperty(ShaderIds.HitPoints)) mat.SetFloat(ShaderIds.HitPoints, 100f);
    }

    internal static Kr37LiveryKind ResolveLivery(string factionName, string liveryName)
    {
        if (!string.IsNullOrEmpty(liveryName))
        {
            if (liveryName.IndexOf("PALA", StringComparison.OrdinalIgnoreCase) >= 0) return Kr37LiveryKind.PalaMatteBlack;
            if (liveryName.IndexOf("Factory", StringComparison.OrdinalIgnoreCase) >= 0) return Kr37LiveryKind.FactoryTwoTone;
            if (liveryName.IndexOf("BDF", StringComparison.OrdinalIgnoreCase) >= 0) return Kr37LiveryKind.BdfDigitalGrey;
        }
        if (!string.IsNullOrEmpty(factionName))
        {
            if (factionName.IndexOf("PALA", StringComparison.OrdinalIgnoreCase) >= 0 ||
                factionName.IndexOf("Primeva", StringComparison.OrdinalIgnoreCase) >= 0) return Kr37LiveryKind.PalaMatteBlack;
            if (factionName.IndexOf("BDF", StringComparison.OrdinalIgnoreCase) >= 0 ||
                factionName.IndexOf("Boscali", StringComparison.OrdinalIgnoreCase) >= 0) return Kr37LiveryKind.BdfDigitalGrey;
        }
        return Kr37LiveryKind.BdfDigitalGrey;
    }
}

internal sealed class Kr37LiverySwapper : MonoBehaviour
{
    private Aircraft aircraft;
    private AirframeSkin[] parts;
    private LiveryKey lastAppliedKey;
    private bool hasApplied;

    internal Kr37LiveryKind Current { get; private set; } = Kr37LiveryKind.BdfDigitalGrey;

    private void Awake()
    {
        aircraft = GetComponent<Aircraft>();
        parts = GetComponentsInChildren<AirframeSkin>(true);
    }

    private void Start() => SyncFromNetworkKey();

    private void Update()
    {
        if (aircraft == null) return;
        LiveryKey currentKey = aircraft.NetworkLiveryKey;
        if (!hasApplied || !currentKey.Equals(lastAppliedKey))
            SyncFromNetworkKey();
    }

    internal void SyncFromNetworkKey()
    {
        if (aircraft == null) return;
        LiveryKey key = aircraft.NetworkLiveryKey;
        string factionName = aircraft.NetworkHQ != null && aircraft.NetworkHQ.faction != null
            ? aircraft.NetworkHQ.faction.factionName
            : null;
        string liveryName = ResolveSelectedLiveryName(key);
        Kr37LiveryKind kind = Kr37Visuals.ResolveLivery(factionName, liveryName);
        if (!hasApplied || !key.Equals(lastAppliedKey) || Current != kind)
        {
            lastAppliedKey = key;
            hasApplied = true;
            Apply(kind);
        }
    }

    private string ResolveSelectedLiveryName(LiveryKey key)
    {
        if (key.Type == LiveryKey.KeyType.Builtin)
        {
            if (aircraft != null && aircraft.definition != null && aircraft.definition.aircraftParameters != null)
            {
                var list = aircraft.definition.aircraftParameters.liveries;
                if (list != null && key.Index >= 0 && key.Index < list.Count && !string.IsNullOrEmpty(list[key.Index].name))
                    return list[key.Index].name;
            }
            if (key.Index == 1) return "PALA";
            if (key.Index == 2) return "Factory";
            if (key.Index == 0) return "BDF";
        }
        else if (key.Type == LiveryKey.KeyType.AppData && !string.IsNullOrEmpty(key.AppDataName))
        {
            return key.AppDataName;
        }
        return null;
    }

    internal void Apply(Kr37LiveryKind kind)
    {
        Current = kind;
        Texture2D tex = Kr37Visuals.GetLiveryTexture(kind);
        if (tex == null) return;
        foreach (AirframeSkin part in parts)
            if (part != null) part.Paint(tex);
    }
}
