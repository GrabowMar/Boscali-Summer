using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>Model installation, BDF/PALA livery materials with damage maps, canopy/HUD shaders, and UI sprites for the KR-77 Krechet.</summary>
internal static class Kr77Visuals
{
    private const string SkinName = "KR77_Skin";
    private const int MaxBundleBytes = 256 * 1024 * 1024;
    private static readonly string[] LiveryNames = { "BDF", "PALA" };
    private static readonly string[] StaticPreviewStores = { "KRV2_SokolR_L", "KRV2_SokolR_R", "KRV1_MolniyaK" };

    private static bool loaded;
    private static GameObject model;
    private static readonly Dictionary<string, Material> materials = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Texture2D> textures = new(StringComparer.Ordinal);
    private static readonly List<Object> made = new();
    private static Material[] liveryMaterials;
    private static Texture2D[] paintSheets;

    internal static bool HasBundlePrefab
    {
        get
        {
            Load();
            return model != null;
        }
    }

    private static void Load()
    {
        if (loaded || !AssetStore.Has(Kr77Domain.BundleName)) return;
        loaded = true;
        model = AirframeInternals.LoadBundlePrefab(Kr77Domain.BundleName, MaxBundleBytes, Kr77Domain.JsonKey, textures, materials);
        if (model == null)
            Debug.LogWarning("[KR77] " + Kr77Domain.BundleName + " is not in the asset store or missing prefab '" + Kr77Domain.JsonKey + "'.");
    }

    private static Texture2D LoadTexture(string name) =>
        AirframeInternals.LoadBundleTexture(Kr77Domain.BundleName, MaxBundleBytes, textures, name);

    private static Material LoadMaterial(string name) =>
        AirframeInternals.LoadBundleMaterial(Kr77Domain.BundleName, MaxBundleBytes, materials, textures, name);

    internal static void Release()
    {
        AirframeInternals.ClearBundleAssetIndex(Kr77Domain.BundleName);
        AirframeInternals.DestroyMaterials(ref liveryMaterials);
        foreach (Object thing in made)
            if (thing != null) Object.Destroy(thing);
        made.Clear();
        materials.Clear();
        textures.Clear();
        paintSheets = null;
        model = null;
        loaded = false;
        AssetStore.ReleaseBundle(Kr77Domain.BundleName, true);
    }

    /// <summary>Hides the donor's art, instantiates BS_KR77Krechet, installs internals/LOD/collider meshes, and indexes all nodes.</summary>
    internal static Dictionary<string, Transform> InstallModel(Aircraft aircraft)
    {
        Load();
        Transform root = aircraft.transform;
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
        foreach (LODGroup old in root.GetComponentsInChildren<LODGroup>(true)) Object.DestroyImmediate(old);
        foreach (Collider old in root.GetComponentsInChildren<Collider>(true)) old.enabled = false;

        GameObject art = Object.Instantiate(model, root, false);
        art.name = "KR77Art";
        art.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        var nodes = new Dictionary<string, Transform>(StringComparer.Ordinal);
        foreach (Transform t in art.GetComponentsInChildren<Transform>(true))
        {
            t.gameObject.layer = root.gameObject.layer;
            if (!nodes.ContainsKey(t.name)) nodes.Add(t.name, t);
        }
        AirframeInternals.Install(Kr77Domain.InternalsBundleName, SkinName, art.transform, nodes);
        foreach (Collider c in art.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);

        // Hide static preview Vanguard payloads inside the ventral bay so live WeaponManager stores never overlap them.
        for (int i = 0; i < StaticPreviewStores.Length; i++)
        {
            if (nodes.TryGetValue(StaticPreviewStores[i], out Transform preview) && preview != null)
                foreach (Renderer r in preview.GetComponentsInChildren<Renderer>(true))
                    if (r != null) r.enabled = false;
        }
        return nodes;
    }

    /// <summary>Binds BDF/PALA AircraftSkin materials with damage maps, wires AirframeSkin, and configures glass/PBR materials.</summary>
    internal static void Paint(Aircraft aircraft, AircraftParameters parameters, Dictionary<string, Transform> nodes)
    {
        Material bundleSkin = LoadMaterial(SkinName);
        AirframeInternals.DestroyMaterials(ref liveryMaterials);

        var variants = new[]
        {
            ("KR77_Skin_BDF", "KR77_Skin_BDF_Basecolor", "KR77_Skin_BDF_Live"),
            ("KR77_Skin_PALA", "KR77_Skin_PALA_Basecolor", "KR77_Skin_PALA_Live"),
        };

        AirframeInternals.BuildLiveryMaterials(
            aircraft,
            bundleSkin,
            SkinName,
            Kr77Domain.InternalsBundleName,
            LoadTexture,
            LoadMaterial,
            variants,
            out liveryMaterials,
            out paintSheets,
            bumpScale: 1f,
            logTag: "KR77");

        // Fallback to authored bundle damage maps only if internals bundle did not supply standalone Damage/NormalDmg.
        Texture2D fallbackDmg = null;
        Texture2D fallbackNormDmg = null;
        bool checkedFallbacks = false;
        for (int i = 0; i < liveryMaterials.Length; i++)
        {
            Material lm = liveryMaterials[i];
            if (lm == null) continue;
            bool needDmg = !AirframeInternals.HasLazyMap(lm, ShaderIds.BasecolorDmg) &&
                           lm.HasTexture(ShaderIds.BasecolorDmg) && lm.GetTexture(ShaderIds.BasecolorDmg) == null;
            bool needNormDmg = !AirframeInternals.HasLazyMap(lm, ShaderIds.NormalDmg) &&
                               lm.HasTexture(ShaderIds.NormalDmg) && lm.GetTexture(ShaderIds.NormalDmg) == null;
            if (!needDmg && !needNormDmg) continue;
            if (!checkedFallbacks)
            {
                checkedFallbacks = true;
                fallbackDmg = LoadTexture("KR77_Skin_BasecolorDmg");
                fallbackNormDmg = LoadTexture("KR77_Skin_NormalDmg");
            }
            if (needDmg && fallbackDmg != null) lm.SetTexture(ShaderIds.BasecolorDmg, fallbackDmg);
            if (needNormDmg && fallbackNormDmg != null) lm.SetTexture(ShaderIds.NormalDmg, fallbackNormDmg);
        }

        Material defaultSkin = liveryMaterials[0];
        var skins = new List<Renderer>(64);
        var slots = new List<byte>(64);
        foreach (Renderer r in aircraft.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null) continue;
            Material[] all = r.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < all.Length; i++)
            {
                Material m = all[i];
                if (m == null) continue;
                if (m.name.StartsWith(SkinName, StringComparison.Ordinal))
                {
                    all[i] = defaultSkin;
                    skins.Add(r);
                    slots.Add((byte)i);
                    changed = true;
                }
                else if (IsPbrNonSkin(m.name))
                {
                    AirframeInternals.EnsureNonSkinPbrKeywords(m);
                }
                else if (m.name.StartsWith("KR77_Lights_Emit", StringComparison.Ordinal))
                {
                    if (m.HasTexture(ShaderIds.EmissionMap) && m.GetTexture(ShaderIds.EmissionMap) != null)
                        m.EnableKeyword("_EMISSION");
                }
            }
            if (changed) r.sharedMaterials = all;
        }

        ConfigureGlassAndHud(nodes);
        AirframeSkin.Wire(aircraft, skins, slots);
        aircraft.gameObject.AddComponent<Kr77LiverySwapper>();

        parameters.liveries = FactionCatalog.BuildLiveries(
            parameters,
            (LiveryNames[0], FactionCatalog.Bdf),
            (LiveryNames[1], FactionCatalog.Pala));
    }

    private static bool IsPbrNonSkin(string matName) =>
        matName.StartsWith("KR77_Gear", StringComparison.Ordinal) ||
        matName.StartsWith("KR77_Cockpit", StringComparison.Ordinal) ||
        matName.StartsWith("KR77_Panels", StringComparison.Ordinal) ||
        matName.StartsWith("KR77_Flat", StringComparison.Ordinal) ||
        matName.StartsWith("Seats", StringComparison.Ordinal);

    private static void ConfigureGlassAndHud(Dictionary<string, Transform> nodes)
    {
        if (nodes.TryGetValue("Canopy", out Transform outerTf) && outerTf != null && outerTf.TryGetComponent(out Renderer outerR))
        {
            outerR.shadowCastingMode = ShadowCastingMode.Off;
            outerR.receiveShadows = false;
        }
        if (nodes.TryGetValue("Canopy_InternalView", out Transform innerTf) && innerTf != null && innerTf.TryGetComponent(out Renderer innerR))
        {
            innerR.shadowCastingMode = ShadowCastingMode.Off;
            innerR.receiveShadows = false;
            if (innerR.sharedMaterial != null)
            {
                var clear = new Material(innerR.sharedMaterial)
                {
                    name = "KR77_Canopy_Interior_Live",
                    hideFlags = HideFlags.DontUnloadUnusedAsset,
                };
                if (clear.HasProperty(ShaderIds.BaseColor)) clear.SetColor(ShaderIds.BaseColor, new Color(0.22f, 0.19f, 0.12f, 0.06f));
                if (clear.HasProperty(ShaderIds.Color)) clear.SetColor(ShaderIds.Color, new Color(0.22f, 0.19f, 0.12f, 0.06f));
                if (clear.HasProperty(ShaderIds.Metallic)) clear.SetFloat(ShaderIds.Metallic, 0f);
                made.Add(clear);
                innerR.sharedMaterial = clear;
            }
        }
        if (nodes.TryGetValue("HUD_Combiner", out Transform hudTf) && hudTf != null && hudTf.TryGetComponent(out Renderer hudR))
        {
            hudR.shadowCastingMode = ShadowCastingMode.Off;
            hudR.receiveShadows = false;
            if (hudR.sharedMaterial != null)
            {
                var hud = new Material(hudR.sharedMaterial)
                {
                    name = "KR77_HUD_Combiner_Live",
                    hideFlags = HideFlags.DontUnloadUnusedAsset,
                };
                Color tint = new Color(0.14f, 0.62f, 0.48f, 0.16f);
                if (hud.HasProperty(ShaderIds.BaseColor)) hud.SetColor(ShaderIds.BaseColor, tint);
                if (hud.HasProperty(ShaderIds.Color)) hud.SetColor(ShaderIds.Color, tint);
                if (hud.HasProperty(ShaderIds.Metallic)) hud.SetFloat(ShaderIds.Metallic, 0.08f);
                if (hud.HasProperty(ShaderIds.Smoothness)) hud.SetFloat(ShaderIds.Smoothness, 0.96f);
                made.Add(hud);
                hudR.sharedMaterial = hud;
            }
        }
    }

    internal static Texture2D SheetAt(int index) =>
        paintSheets != null && index >= 0 && index < paintSheets.Length ? paintSheets[index] : null;

    internal static Sprite Picture(string asset)
    {
        Sprite sprite = AssetStore.Sprite(asset, 100f, 2 * 1024 * 1024);
        if (sprite != null) sprite.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return sprite;
    }
}

/// <summary>Applies the player-chosen or faction livery to the KR-77 Krechet.</summary>
internal sealed class Kr77LiverySwapper : AirframeLiverySwapper<int>
{
    protected override int ResolveKind(string factionName, string liveryName) => Kr77Domain.ResolveLiveryIndex(factionName, liveryName);
    protected override Texture2D ResolveTexture(int kind) => Kr77Visuals.SheetAt(kind);
}
