using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>Model, paint and pictures of the FS-83.</summary>
internal static class Fs83Visuals
{
    private const string SkinName = "FS83_Skin", MarksName = "FS83_Decals";
    private const int MaxBundleBytes = 256 * 1024 * 1024;
    private static readonly string[] LiveryNames = { "BDF", "PALA" }; // BDF first, in the order of the paint sheets below

    private static bool loaded;
    private static GameObject model;
    private static readonly Dictionary<string, Material> materials = new(StringComparer.Ordinal);
    private static readonly List<Object> made = new();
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
        if (loaded || !AssetStore.Has(Fs83Domain.BundleName)) return;
        loaded = true;
        model = AirframeInternals.LoadBundlePrefab(Fs83Domain.BundleName, MaxBundleBytes, Fs83Domain.JsonKey, null, materials);
        if (model == null)
            Debug.LogWarning("[FS83] " + Fs83Domain.BundleName + " is not in the asset store or missing prefab '" + Fs83Domain.JsonKey + "'.");
    }

    private static Material LoadMaterial(string name) =>
        AirframeInternals.LoadBundleMaterial(Fs83Domain.BundleName, MaxBundleBytes, materials, null, name);

    internal static void Release()
    {
        AirframeInternals.ClearBundleAssetIndex(Fs83Domain.BundleName);
        foreach (Object thing in made) Object.Destroy(thing);
        made.Clear();
        materials.Clear();
        paintSheets = null;
        model = null;
        loaded = false;
        AssetStore.ReleaseBundle(Fs83Domain.BundleName, true);
    }

    /// <summary>Hides the donor's art and puts the model in its place. Returns the model's nodes by name.</summary>
    internal static Dictionary<string, Transform> InstallModel(Aircraft aircraft)
    {
        Load();
        return Install(aircraft, model, "FS83Art", Fs83Domain.InternalsBundleName, SkinName);
    }

    /// <summary>The same for the drone, which has a model, a skin and a pack of its own.</summary>
    internal static Dictionary<string, Transform> Install(Aircraft aircraft, GameObject model, string name, string internals, string skin)
    {
        Transform root = aircraft.transform;
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
        foreach (LODGroup old in root.GetComponentsInChildren<LODGroup>(true)) Object.DestroyImmediate(old);
        foreach (Collider old in root.GetComponentsInChildren<Collider>(true)) old.enabled = false;

        GameObject art = Object.Instantiate(model, root, false);
        art.name = name;
        art.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        var nodes = new Dictionary<string, Transform>(StringComparer.Ordinal);
        foreach (Transform t in art.GetComponentsInChildren<Transform>(true))
        {
            t.gameObject.layer = root.gameObject.layer;
            if (!nodes.ContainsKey(t.name)) nodes.Add(t.name, t);
        }
        AirframeInternals.Install(internals, skin, art.transform, nodes);
        foreach (Collider c in art.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
        return nodes;
    }

    internal static void Paint(Aircraft aircraft, AircraftParameters parameters)
    {
        Material art = LoadMaterial(SkinName), pala = LoadMaterial(SkinName + "_PALA");
        paintSheets = new[] { (Texture2D)art.GetTexture(ShaderIds.BaseMap), (Texture2D)pala.GetTexture(ShaderIds.BaseMap) };
        made.Add(Paint(aircraft, art, SkinName, Fs83Domain.InternalsBundleName));
        aircraft.gameObject.AddComponent<Fs83LiverySwapper>();

        // The hangar needs a stock livery behind each name; the swapper paints over what it loads.
        parameters.liveries = FactionCatalog.BuildLiveries(
            parameters,
            (LiveryNames[0], FactionCatalog.Bdf),
            (LiveryNames[1], FactionCatalog.Pala));
    }

    /// <summary>Puts the paint of <paramref name="art"/> on every surface that wears the skin <paramref name="name"/>, in the game's own skin
    /// shader: that shows bullet damage and takes the paint as its livery map. The caller owns the material.</summary>
    internal static Material Paint(Aircraft aircraft, Material art, string name, string internals)
    {
        Material stock = AirframeInternals.FindDonorAircraftSkin(aircraft);
        if (stock == null) throw new InvalidOperationException(aircraft.name + " found no aircraft skin on its donor.");

        // The bundle lists its materials, not their textures: the paint comes off the skin the author tool made.
        Texture sheet = art.GetTexture(ShaderIds.BaseMap);
        var paint = new Material(stock) { name = name, hideFlags = HideFlags.DontUnloadUnusedAsset };
        AirframeInternals.ResetSkinScalars(paint);
        paint.SetTexture(ShaderIds.Basecolor, sheet);
        paint.SetTexture(ShaderIds.Livery, sheet);
        paint.SetTexture(ShaderIds.Normal, art.GetTexture(ShaderIds.BumpMap));
        paint.SetTexture(ShaderIds.Metallic, art.GetTexture(ShaderIds.MetallicGlossMap));
        paint.SetTexture(ShaderIds.AO, art.GetTexture(ShaderIds.OcclusionMap));
        AirframeInternals.BindLazyMap(paint, ShaderIds.BasecolorDmg, internals, "Damage");
        AirframeInternals.BindLazyMap(paint, ShaderIds.NormalDmg, internals, "NormalDmg");

        var skins = new List<Renderer>(64);
        var slots = new List<byte>(64);
        foreach (Renderer r in aircraft.GetComponentsInChildren<Renderer>(true)) // the cockpit view's copies too
        {
            Material[] all = r.sharedMaterials;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] == null) continue;
                if (all[i].name.StartsWith(name, StringComparison.Ordinal))
                {
                    skins.Add(r);
                    slots.Add((byte)i);
                    all[i] = paint;
                }
                else AirframeInternals.EnsureNonSkinPbrKeywords(all[i]);
            }
            r.sharedMaterials = all;
        }
        AirframeSkin.Wire(aircraft, skins, slots);
        return paint;
    }

    internal static int ResolveLiveryIndex(string faction, string liveryName)
    {
        int i = liveryName == null ? -1 : Array.IndexOf(LiveryNames, liveryName);
        if (i >= 0) return i;
        if (!string.IsNullOrEmpty(faction) &&
            (faction.IndexOf("PALA", StringComparison.OrdinalIgnoreCase) >= 0 ||
             faction.IndexOf("Primeva", StringComparison.OrdinalIgnoreCase) >= 0))
            return 1;
        return 0;
    }

    /// <summary>The marks of the side on everything under <paramref name="on"/> that wears them, and <paramref name="skin"/> on the drones that hang there.</summary>
    internal static void Dress(GameObject on, int side, string skinName = null, Material skin = null)
    {
        Load();
        Material marks = AirframeInternals.LoadBundleMaterial(Fs83Domain.BundleName, MaxBundleBytes, materials, null, side == 1 ? MarksName + "_PALA" : MarksName);
        if (marks == null) return;
        foreach (Renderer r in on.GetComponentsInChildren<Renderer>(true))
        {
            Material[] all = r.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] == null) continue;
                Material wear = all[i].name.StartsWith(MarksName, StringComparison.Ordinal) ? marks
                    : skin != null && all[i].name.StartsWith(skinName, StringComparison.Ordinal) ? skin : all[i];
                changed |= wear != all[i];
                all[i] = wear;
            }
            if (changed) r.sharedMaterials = all;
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

/// <summary>Paints the FS-83 in the livery the player picked, or the faction's.</summary>
internal sealed class Fs83LiverySwapper : AirframeLiverySwapper<int>
{
    protected override void Awake()
    {
        AirframeInternals.EnsureBundleMapsBound(Fs83dDomain.InternalsBundleName);
        base.Awake();
    }

    protected override int ResolveKind(string factionName, string liveryName) => Fs83Visuals.ResolveLiveryIndex(factionName, liveryName);

    protected override Texture2D ResolveTexture(int kind)
    {
        Fs83dVisuals.DressDocked(gameObject, kind); // the marks, and any drones on the wing tips
        return Fs83Visuals.SheetAt(kind);
    }
}
