using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

internal enum Cb43LiveryKind
{
    BdfTacticalSlate = 0,
    PalaObsidianRam = 1,
    PalaDesertOchre = 2,
    ColumbiaMaritime = 3,
    HalyardPrototype = 4,
}

internal static class Cb43Visuals
{
    internal const string InternalsBundle = "BoscaliSummer.CB43Petrel.internals.bundle";
    private const int MaxBundleBytes = 256 * 1024 * 1024;
    private const int LiveryCount = 5;

    private static readonly (string matName, string texName, string outMatName)[] LiveryVariants = BuildLiveryVariants();

    private static GameObject airframePrefab;
    private static bool loaded;
    private static readonly Dictionary<string, Texture2D> bundleTextures = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Material> bundleMaterials = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);
    private static Material[] liveryMaterials;
    private static Texture2D[] liveryTextures;
    private static Sprite cachedMapIcon;
    private static Sprite cachedStoresProfile;
    private static Sprite cachedAirframeDiagram;

    private static (string matName, string texName, string outMatName)[] BuildLiveryVariants()
    {
        var arr = new (string, string, string)[LiveryCount];
        for (int i = 0; i < LiveryCount; i++)
        {
            string key = Cb43Domain.LiveryKeys[i];
            string matName = "CB43_Skin_" + key;
            arr[i] = (matName, matName + "_Basecolor", matName);
        }
        return arr;
    }

    internal static void Release()
    {
        AssetStore.ReleaseBundle(Cb43Domain.BundleName, true);
        airframePrefab = null;
        loaded = false;
        bundleTextures.Clear();
        bundleMaterials.Clear();
        AirframeInternals.DestroyMaterials(ref liveryMaterials);
        liveryTextures = null;
        cachedMapIcon = null;
        cachedStoresProfile = null;
        cachedAirframeDiagram = null;
    }

    internal static bool HasBundlePrefab
    {
        get
        {
            EnsureLoaded();
            return airframePrefab != null;
        }
    }

    internal static Texture2D FindBundleTexture(string name)
    {
        EnsureLoaded();
        return AirframeInternals.FindBundleTexture(bundleTextures, name);
    }

    private static Material FindBundleMaterial(string name) =>
        !string.IsNullOrEmpty(name) && bundleMaterials.TryGetValue(name, out Material mat) ? mat : null;

    internal static Sprite LoadMapIcon()
    {
        if (cachedMapIcon != null) return cachedMapIcon;
        cachedMapIcon = AssetStore.Sprite(Cb43Domain.MapIconAsset, 100f, 512 * 1024);
        if (cachedMapIcon != null) cachedMapIcon.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return cachedMapIcon;
    }

    internal static Sprite LoadStoresProfile()
    {
        if (cachedStoresProfile != null) return cachedStoresProfile;
        cachedStoresProfile = AssetStore.Sprite(Cb43Domain.StoresProfileAsset, 100f, 1024 * 1024);
        if (cachedStoresProfile != null) cachedStoresProfile.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return cachedStoresProfile;
    }

    internal static Sprite LoadAirframeDiagram()
    {
        if (cachedAirframeDiagram != null) return cachedAirframeDiagram;
        cachedAirframeDiagram = AssetStore.Sprite(Cb43Domain.AirframeDiagramAsset, 100f, 1024 * 1024);
        if (cachedAirframeDiagram != null) cachedAirframeDiagram.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return cachedAirframeDiagram;
    }

    private static void EnsureLoaded()
    {
        if (loaded) return;
        loaded = true;
        AssetBundle bundle = AssetStore.Bundle(Cb43Domain.BundleName, MaxBundleBytes);
        if (bundle == null)
        {
            Debug.LogWarning("[CB43] cb43-petrel.bundle is not present in AssetStore.");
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
                    AirframeInternals.IndexMaterialTextures(r.sharedMaterials[i], bundleTextures);
            }
            if (string.Equals(go.name, Cb43Domain.AirframePrefabName, StringComparison.Ordinal))
                airframePrefab = go;
        }
        foreach (Texture2D tex in bundle.LoadAllAssets<Texture2D>())
            if (tex != null && !bundleTextures.ContainsKey(tex.name)) bundleTextures[tex.name] = tex;
        foreach (Material mat in bundle.LoadAllAssets<Material>())
        {
            if (mat == null) continue;
            AssetStore.UseGameShader(mat);
            AirframeInternals.IndexMaterialTextures(mat, bundleTextures);
            if (!bundleMaterials.ContainsKey(mat.name)) bundleMaterials[mat.name] = mat;
        }

        if (airframePrefab == null) airframePrefab = bundle.LoadAsset<GameObject>(Cb43Domain.AirframePrefabName);
        if (airframePrefab != null) AssetStore.UseGameShaders(airframePrefab);

        Debug.Log("[CB43] Bundle loaded: airframe=" + (airframePrefab != null) +
                  ", textures=" + bundleTextures.Count +
                  ", materials=" + bundleMaterials.Count);
    }

    internal static Dictionary<string, Transform> InstallModel(Aircraft aircraft)
    {
        var nodes = new Dictionary<string, Transform>(StringComparer.Ordinal);
        EnsureLoaded();
        if (airframePrefab == null)
            throw new InvalidOperationException("CB-43 Petrel bundle prefab 'BS_CB43Petrel' could not be loaded.");

        Transform root = aircraft.transform;
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            if (r != null) r.enabled = false;
        foreach (Collider c in root.GetComponentsInChildren<Collider>(true))
            if (c != null) c.enabled = false;

        GameObject art = Object.Instantiate(airframePrefab, root, false);
        art.name = "CB43Art";
        art.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        art.transform.localScale = Vector3.one;

        foreach (Transform t in art.GetComponentsInChildren<Transform>(true))
        {
            if (t == null) continue;
            t.gameObject.layer = root.gameObject.layer;
            if (!nodes.ContainsKey(t.name)) nodes.Add(t.name, t);
        }
        AirframeInternals.Install(InternalsBundle, "CB43_Skin", art.transform, nodes);

        foreach (Collider c in art.GetComponentsInChildren<Collider>(true))
            if (c != null) Object.DestroyImmediate(c);

        foreach (Transform t in nodes.Values)
        {
            if (t != null && t.name.StartsWith("Break_", StringComparison.Ordinal))
                t.gameObject.SetActive(false);
        }

        return nodes;
    }

    internal static void RefitMaterials(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        var skinList = new List<Renderer>(48);
        var skinSlots = new List<byte>(48);
        var pbrNonSkinSet = new HashSet<Material>();

        foreach (Transform t in nodes.Values)
        {
            if (t == null || !t.TryGetComponent(out Renderer r) || r == null) continue;
            Material[] mats = r.sharedMaterials;
            if (mats == null) continue;
            for (int i = 0; i < mats.Length; i++)
            {
                Material m = mats[i];
                if (m == null) continue;
                if (m.name.StartsWith("CB43_Skin", StringComparison.Ordinal))
                {
                    skinList.Add(r);
                    skinSlots.Add((byte)i);
                }
                else if (m.name.StartsWith("CB43_Cockpit", StringComparison.Ordinal) ||
                         m.name.StartsWith("CB43_Mech", StringComparison.Ordinal))
                {
                    pbrNonSkinSet.Add(m);
                }
            }
        }

        foreach (Material m in pbrNonSkinSet)
            AirframeInternals.EnsureNonSkinPbrKeywords(m);

        if (skinList.Count == 0)
        {
            Debug.LogWarning("[CB43] No CB43_Skin renderers found on bundle prefab.");
            return;
        }

        if (liveryMaterials == null || liveryMaterials[0] == null)
        {
            EnsureLoaded();
            AirframeInternals.BuildLiveryMaterials(
                aircraft,
                skinList[0].sharedMaterial,
                "CB43_Skin",
                InternalsBundle,
                FindBundleTexture,
                FindBundleMaterial,
                LiveryVariants,
                out liveryMaterials,
                out liveryTextures);
        }

        Material defaultSkin = GetLiveryMaterial(Cb43LiveryKind.BdfTacticalSlate);
        if (defaultSkin != null)
        {
            for (int i = 0; i < skinList.Count; i++)
                AirframeInternals.ReplaceMaterialSlot(skinList[i], "CB43_Skin", defaultSkin);
        }

        AirframeSkin.Wire(aircraft, skinList, skinSlots);
        aircraft.gameObject.AddComponent<Cb43LiverySwapper>();
    }

    internal static Material GetLiveryMaterial(Cb43LiveryKind kind)
    {
        int idx = (int)kind;
        if (liveryMaterials != null && idx >= 0 && idx < liveryMaterials.Length && liveryMaterials[idx] != null)
            return liveryMaterials[idx];
        return liveryMaterials != null && liveryMaterials.Length > 0 ? liveryMaterials[0] : null;
    }

    internal static Texture2D GetLiveryTexture(Cb43LiveryKind kind)
    {
        int idx = (int)kind;
        if (liveryTextures != null && idx >= 0 && idx < liveryTextures.Length) return liveryTextures[idx];
        return null;
    }

    internal static Cb43LiveryKind ResolveLivery(string factionName, string liveryName)
    {
        if (!string.IsNullOrEmpty(liveryName))
        {
            if (liveryName.IndexOf("Desert", StringComparison.OrdinalIgnoreCase) >= 0) return Cb43LiveryKind.PalaDesertOchre;
            if (liveryName.IndexOf("PALA", StringComparison.OrdinalIgnoreCase) >= 0) return Cb43LiveryKind.PalaObsidianRam;
            if (liveryName.IndexOf("Columbia", StringComparison.OrdinalIgnoreCase) >= 0) return Cb43LiveryKind.ColumbiaMaritime;
            if (liveryName.IndexOf("Halyard", StringComparison.OrdinalIgnoreCase) >= 0) return Cb43LiveryKind.HalyardPrototype;
            if (liveryName.IndexOf("BDF", StringComparison.OrdinalIgnoreCase) >= 0) return Cb43LiveryKind.BdfTacticalSlate;
        }
        if (!string.IsNullOrEmpty(factionName))
        {
            if (factionName.IndexOf("PALA", StringComparison.OrdinalIgnoreCase) >= 0 ||
                factionName.IndexOf("Primeva", StringComparison.OrdinalIgnoreCase) >= 0) return Cb43LiveryKind.PalaObsidianRam;
            if (factionName.IndexOf("BDF", StringComparison.OrdinalIgnoreCase) >= 0 ||
                factionName.IndexOf("Boscali", StringComparison.OrdinalIgnoreCase) >= 0) return Cb43LiveryKind.BdfTacticalSlate;
        }
        return Cb43LiveryKind.BdfTacticalSlate;
    }
}

internal sealed class Cb43LiverySwapper : AirframeLiverySwapper<Cb43LiveryKind>
{
    protected override Cb43LiveryKind InitialKind => Cb43LiveryKind.BdfTacticalSlate;
    protected override string[] FallbackLiveryNames => Cb43Domain.LiveryKeys;
    protected override Cb43LiveryKind ResolveKind(string factionName, string liveryName) => Cb43Visuals.ResolveLivery(factionName, liveryName);
    protected override Texture2D ResolveTexture(Cb43LiveryKind kind) => Cb43Visuals.GetLiveryTexture(kind);
}

internal sealed class Cb43ThrustFxDriver : MonoBehaviour
{
    private const float FallbackAbThreshold = 0.92f;

    [SerializeField] private Transform[] exhaustAnchors;
    [SerializeField] private Turbofan[] engines;
    [SerializeField] private JetNozzle[] nozzles;
    private Aircraft aircraft;
    private AircraftThrustFx thrustFx;

    internal void Bind(Transform[] anchors, Turbofan[] fans = null, JetNozzle[] engineNozzles = null)
    {
        exhaustAnchors = anchors;
        engines = fans;
        nozzles = engineNozzles;
    }

    private void Start()
    {
        if (exhaustAnchors == null || exhaustAnchors.Length == 0 || Application.isBatchMode || GameManager.IsHeadless) return;
        aircraft = GetComponent<Aircraft>();
        if (aircraft == null) return;

        AircraftThrustProfile profile = AircraftThrustProfile.ForPreset(AircraftThrustPreset.SuperHeavyPlume);
        var specs = new AircraftThrustEmitterSpec[exhaustAnchors.Length];
        for (int i = 0; i < exhaustAnchors.Length; i++)
            specs[i] = AircraftThrustEmitterSpec.Create(exhaustAnchors[i], profile, groupId: i, scale: 0.58f);
        thrustFx = AircraftThrustFx.Install(aircraft, specs, autoSampleThrottle: false);
    }

    private void LateUpdate()
    {
        if (thrustFx == null || aircraft == null || Application.isBatchMode || GameManager.IsHeadless) return;
        ControlInputs inp = aircraft.GetInputs();
        float throttle = inp != null ? Mathf.Clamp01(inp.throttle) : 0f;
        bool dead = aircraft.disabled || !aircraft.Ignition;

        for (int i = 0; i < exhaustAnchors.Length; i++)
        {
            Turbofan fan = engines != null && i < engines.Length ? engines[i] : null;
            JetNozzle nozzle = nozzles != null && i < nozzles.Length ? nozzles[i] : null;
            bool alive = fan == null || (fan.isActiveAndEnabled && fan.gameObject.activeInHierarchy);
            float rpm = fan != null && alive ? Mathf.Clamp01(fan.GetRPMRatio()) : (dead ? 0f : throttle);
            float ab = 0f;
            if (!dead && alive)
            {
                float nativeAb = AircraftThrustFx.ReadNativeAfterburner(nozzle, out bool hasNativeStage);
                if (hasNativeStage)
                    ab = nativeAb;
                else if (rpm > 0.85f && throttle > FallbackAbThreshold)
                    ab = Mathf.Clamp01((throttle - FallbackAbThreshold) / (1f - FallbackAbThreshold));
            }
            thrustFx.SetGroup(i, new AircraftThrustInput(
                throttle: alive ? throttle : 0f,
                afterburner: ab,
                rpmRatio: rpm,
                airDensity: 0f,
                suppression: 1f,
                powerFactor: !dead && alive ? 1f : 0f,
                isShutDown: dead || !alive));
        }
    }
}
