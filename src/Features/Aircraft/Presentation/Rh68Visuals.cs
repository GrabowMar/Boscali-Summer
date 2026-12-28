using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

internal static class Rh68Visuals
{
    internal const string BundleResource = "BoscaliSummer.RH68Sparrowhawk.rh68.bundle";
    internal const string InternalsBundle = "BoscaliSummer.RH68Sparrowhawk.internals.bundle";
    private const string PrefabAsset = "BS_RH68Sparrowhawk";
    private const int MaxBundleBytes = 256 * 1024 * 1024;

    private static GameObject bodyPrefab;
    private static bool loaded;
    private static readonly Dictionary<string, Texture2D> bundleTextures = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Material> bundleMaterials = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);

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
        Rh68Materials.Release();
        Rh68Pictures.Release();
    }

    internal static Texture2D FindBundleTexture(string name)
    {
        EnsureLoaded();
        return AirframeInternals.FindBundleTexture(bundleTextures, name);
    }

    internal static Material FindBundleMaterial(string name)
    {
        EnsureLoaded();
        if (string.IsNullOrEmpty(name)) return null;
        return bundleMaterials.TryGetValue(name, out Material mat) ? mat : null;
    }

    private static void EnsureLoaded()
    {
        if (loaded) return;
        loaded = true;
        AssetBundle bundle = AssetStore.Bundle(BundleResource, MaxBundleBytes);
        if (bundle == null)
        {
            Debug.LogWarning("[RH68] rh68.bundle is not present in AssetStore.");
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
            if (string.Equals(go.name, PrefabAsset, StringComparison.Ordinal)) bodyPrefab = go;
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

        if (bodyPrefab == null) bodyPrefab = bundle.LoadAsset<GameObject>(PrefabAsset);
        if (bodyPrefab != null) AssetStore.UseGameShaders(bodyPrefab);
        if (bodyPrefab != null && !Array.Exists(bodyPrefab.GetComponentsInChildren<Transform>(true), t => t.name == "BS_RH68_RotorHub"))
        {
            Debug.LogWarning("[RH68] rh68.bundle still holds the old tiltrotor, which this version no longer flies: the RH-68 is left out until the bundle is built anew.");
            bodyPrefab = null;
        }
        Debug.Log("[RH68] Bundle loaded: prefab=" + (bodyPrefab != null) +
                  ", textures=" + bundleTextures.Count +
                  ", materials=" + bundleMaterials.Count);
    }

    internal static Dictionary<string, Transform> InstallModel(Aircraft aircraft)
    {
        var nodes = new Dictionary<string, Transform>(StringComparer.Ordinal);
        EnsureLoaded();
        if (bodyPrefab == null)
            throw new InvalidOperationException("RH-68 Sparrowhawk bundle prefab 'BS_RH68Sparrowhawk' could not be loaded.");

        Transform root = aircraft.transform;
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            if (r != null) r.enabled = false;
        foreach (Collider c in root.GetComponentsInChildren<Collider>(true))
            if (c != null) c.enabled = false;

        GameObject art = Object.Instantiate(bodyPrefab, root, false);
        art.name = "Rh68Art";
        art.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        art.transform.localScale = Vector3.one;

        foreach (Transform t in art.GetComponentsInChildren<Transform>(true))
        {
            if (t == null) continue;
            t.gameObject.layer = root.gameObject.layer;
            if (!nodes.ContainsKey(t.name)) nodes.Add(t.name, t);
        }

        if (nodes.TryGetValue("Scanner", out Transform ahead) && ahead != null &&
            root.InverseTransformPoint(ahead.position).z < 2f)
        {
            art.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
        }
        AirframeInternals.Install(InternalsBundle, "RH68_Skin", art.transform, nodes);

        foreach (Collider c in art.GetComponentsInChildren<Collider>(true))
            if (c != null) Object.DestroyImmediate(c);

        foreach (Transform t in nodes.Values)
        {
            if (t == null) continue;
            if (t.name.EndsWith("_LOD", StringComparison.Ordinal) ||
                t.name.StartsWith("BS_RH68_RotorBlur", StringComparison.Ordinal) ||
                t.name.StartsWith("BS_RH68_PropBlur", StringComparison.Ordinal))
            {
                if (t.TryGetComponent(out Renderer r) && r != null) r.enabled = false;
            }
        }
        return nodes;
    }
}

internal static class Rh68Materials
{
    private const string SkinMatPrefix = "RH68_Skin";

    private static readonly (string matName, string texName, string outMatName)[] LiveryVariants =
    {
        ("RH68_Skin_BDF", "RH68_Skin_BDF_Basecolor", "RH68_Skin_BDF"),
        ("RH68_Skin_PALA", "RH68_Skin_PALA_Basecolor", "RH68_Skin_PALA"),
    };

    private static Material[] liveryMaterials;
    private static Texture2D[] liveryTextures;

    internal static void Release()
    {
        AirframeInternals.DestroyMaterials(ref liveryMaterials);
        liveryTextures = null;
    }

    internal static Material GetLiveryMaterial(Rh68LiveryKind kind)
    {
        int idx = (int)kind;
        if (liveryMaterials != null && idx >= 0 && idx < liveryMaterials.Length && liveryMaterials[idx] != null)
            return liveryMaterials[idx];
        return liveryMaterials != null && liveryMaterials.Length > 0 ? liveryMaterials[0] : null;
    }

    internal static Texture2D GetLiveryTexture(Rh68LiveryKind kind)
    {
        int idx = (int)kind;
        return liveryTextures != null && idx >= 0 && idx < liveryTextures.Length ? liveryTextures[idx] : null;
    }

    internal static void Refit(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        var skinList = new List<Renderer>();
        var skinSlots = new List<byte>();
        var skinSet = new HashSet<Renderer>();
        foreach (Transform t in nodes.Values)
        {
            if (t == null || !t.TryGetComponent(out Renderer r) || r == null) continue;
            int slot = Array.FindIndex(r.sharedMaterials, m => m != null && m.name.StartsWith(SkinMatPrefix, StringComparison.Ordinal));
            if (slot < 0 || slot > byte.MaxValue || !skinSet.Add(r)) continue;
            skinList.Add(r);
            skinSlots.Add((byte)slot);
        }

        if (skinList.Count > 0)
        {
            if (liveryMaterials == null || liveryMaterials[0] == null)
            {
                Material[] firstMats = skinList[0].sharedMaterials;
                Material seedSkin = firstMats != null && skinSlots[0] < firstMats.Length ? firstMats[skinSlots[0]] : skinList[0].sharedMaterial;
                AirframeInternals.BuildLiveryMaterials(
                    aircraft,
                    seedSkin,
                    SkinMatPrefix,
                    Rh68Visuals.InternalsBundle,
                    Rh68Visuals.FindBundleTexture,
                    Rh68Visuals.FindBundleMaterial,
                    LiveryVariants,
                    out liveryMaterials,
                    out liveryTextures,
                    logTag: "RH68");
            }
            Material defaultSkin = GetLiveryMaterial(Rh68LiveryKind.Bdf);
            if (defaultSkin != null)
            {
                for (int i = 0; i < skinList.Count; i++)
                    AirframeInternals.ReplaceMaterialSlot(skinList[i], SkinMatPrefix, defaultSkin);
            }
        }

        AirframeSkin.Wire(aircraft, skinList, skinSlots);
        aircraft.gameObject.AddComponent<Rh68LiverySwapper>();
    }
}

internal sealed class Rh68LiverySwapper : AirframeLiverySwapper<Rh68LiveryKind>
{
    protected override Rh68LiveryKind InitialKind => Rh68LiveryKind.Bdf;
    protected override Rh68LiveryKind ResolveKind(string factionName, string liveryName) => Rh68Liveries.Resolve(factionName, liveryName);
    protected override Texture2D ResolveTexture(Rh68LiveryKind kind) => Rh68Materials.GetLiveryTexture(kind);
}

/// <summary>
/// What the game's landing gear leaves to us: the trailing arms turn with their springs and their dampers follow, the nose wheel steers less
/// the faster it rolls, and the legs are not drawn once they lie in their wells.
/// </summary>
internal sealed class Rh68GearRig : MonoBehaviour
{
    internal const float MaxSteerDeg = 48f;

    [SerializeField] private LandingGear gear;
    [SerializeField] private Transform arm, cylinder, piston;
    [SerializeField] private Vector3 wheelRest;
    [SerializeField] private bool nose;
    [SerializeField] private Light landingBeam;
    [SerializeField] private Renderer landingGlare;
    [SerializeField] private Renderer[] drawn;
    private bool hidden, resume;

    internal void Configure(LandingGear leg, Transform lever, Transform upper, Transform lower, bool steers)
    {
        gear = leg;
        nose = steers;
        arm = lever;
        wheelRest = transform.InverseTransformPoint(leg.unsprung.transform.position);
        if (upper != null && lower != null)
        {
            cylinder = Aim(upper, transform.parent, lower.position);
            piston = Aim(lower, lower.parent, upper.position);
        }
        var parts = new List<Renderer>();
        foreach (Renderer r in GetComponentsInChildren<MeshRenderer>(true))
            if (r.enabled) parts.Add(r);
        if (upper != null && upper.TryGetComponent(out Renderer jack)) parts.Add(jack);
        drawn = parts.ToArray();
        if (isActiveAndEnabled) gear.onGearBreak += OnBreak;
    }

    private static Transform Aim(Transform art, Transform parent, Vector3 at)
    {
        Transform pivot = Fs76Template.Pivot(art.name + "_Aim", parent, art.position, Quaternion.LookRotation(at - art.position, art.up));
        art.SetParent(pivot, true);
        return pivot;
    }

    internal void BindLandingLight(Renderer glare, Light beam)
    {
        landingGlare = glare;
        landingBeam = beam;
    }

    internal void IgnoreSelfContact()
    {
        if (gear == null) return;
        gear.contactCollider = null;
        gear.compressionDistance = 0f;
        resume = true;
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
        if (landingBeam != null) landingBeam.enabled = false;
        Hide(false);
        enabled = false;
    }

    private void FixedUpdate()
    {
        if (gear == null) return;
        if (resume)
        {
            resume = false;
            Aircraft aircraft = gear.aircraft;
            if (aircraft != null && !(aircraft.remoteSim && aircraft.NetId != 0) && aircraft.gearState != LandingGear.GearState.LockedRetracted &&
                gear.attachedPart != null && !gear.attachedPart.IsDetached())
                gear.enabled = true;
        }
        if (!nose || !gear.enabled) return;
        float speed = gear.groundSpeed;
        gear.steeringLock = gear.WeightOnWheel(.01f)
            ? Mathf.Min(MaxSteerDeg, Mathf.Atan2(4.9f * Rh68Specs.WheelbaseM, speed * speed) * Mathf.Rad2Deg) * (1f - Mathf.Clamp01(gear.foldAmount * 5f))
            : 0f;
    }

    private void LateUpdate()
    {
        if (gear == null) return;
        LandingGear.GearState state = gear.aircraft != null ? gear.aircraft.gearState : LandingGear.GearState.LockedExtended;
        float fold = Mathf.Clamp01(gear.foldAmount);
        bool away = state == LandingGear.GearState.LockedRetracted;
        if (hidden && away) return;
        if (arm != null && gear.unsprung != null)
        {
            // The spring hangs out in flight. Folded, the arm lies as it was modelled, or its wheel would stand out of the well.
            float up = transform.InverseTransformPoint(gear.unsprung.transform.position).y - wheelRest.y;
            arm.localRotation = Quaternion.Euler(Rh68Math.ArmTurnDeg(up) * (1f - Mathf.Clamp01(fold * 3f)), 0f, 0f);
        }
        if (cylinder != null && piston != null)
        {
            Vector3 span = piston.position - cylinder.position;
            if (span.sqrMagnitude > 1e-4f)
            {
                cylinder.rotation = Quaternion.LookRotation(span, cylinder.up);
                piston.rotation = Quaternion.LookRotation(-span, piston.up);
            }
        }
        if (landingBeam != null) landingBeam.enabled = !away && fold < .02f;
        if (landingGlare != null) landingGlare.forceRenderingOff = away || fold >= .02f;
        Hide(away);
    }

    private void Hide(bool stowed)
    {
        if (hidden == stowed) return;
        hidden = stowed;
        foreach (Renderer r in drawn)
            if (r != null) r.forceRenderingOff = stowed;
    }
}
