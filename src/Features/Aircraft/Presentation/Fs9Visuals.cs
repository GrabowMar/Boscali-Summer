using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>Model, paint and pictures of the FS-9B.</summary>
internal static class Fs9Visuals
{
    private const string SkinName = "FS9_Skin";
    private static readonly (string name, string material)[] Liveries = { ("BDF", SkinName), ("PALA", SkinName + "_PALA") };

    private static bool loaded;
    private static GameObject model;
    private static readonly Dictionary<string, Material> materials = new(StringComparer.Ordinal);
    private static readonly List<Object> made = new();
    private static Material[] paints;

    internal static string RigTable { get; private set; }

    internal static bool HasBundlePrefab
    {
        get
        {
            Load();
            return model != null && RigTable != null;
        }
    }

    private static void Load()
    {
        if (loaded || !AssetStore.Has(Fs9Domain.BundleName)) return;
        loaded = true;
        AssetBundle bundle = AssetStore.Bundle(Fs9Domain.BundleName, 256 * 1024 * 1024);
        if (bundle == null)
        {
            Debug.LogWarning("[FS9] " + Fs9Domain.BundleName + " is not in the asset store.");
            return;
        }
        model = AirframeInternals.LoadBundlePrefab(Fs9Domain.BundleName, 0, Fs9Domain.JsonKey, null, materials);
        TextAsset rig = bundle.LoadAsset<TextAsset>(Fs9Domain.RigAssetName);
        RigTable = rig != null ? rig.text : null;
    }

    private static Material LoadMaterial(string name) =>
        AirframeInternals.LoadBundleMaterial(Fs9Domain.BundleName, 0, materials, null, name);

    internal static void Release()
    {
        AirframeInternals.ClearBundleAssetIndex(Fs9Domain.BundleName);
        foreach (Object thing in made) Object.Destroy(thing);
        made.Clear();
        materials.Clear();
        paints = null;
        model = null;
        RigTable = null;
        loaded = false;
        AssetStore.ReleaseBundle(Fs9Domain.BundleName);
    }

    /// <summary>Hides the donor's art and puts the model in its place. Returns the model's nodes by name.</summary>
    internal static Dictionary<string, Transform> InstallModel(Aircraft aircraft)
    {
        Transform root = aircraft.transform;
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
        foreach (LODGroup old in root.GetComponentsInChildren<LODGroup>(true)) Object.DestroyImmediate(old);
        foreach (Collider old in root.GetComponentsInChildren<Collider>(true)) old.enabled = false;

        GameObject art = Object.Instantiate(model, root, false);
        art.name = "FS9Art";
        var nodes = new Dictionary<string, Transform>(StringComparer.Ordinal);
        foreach (Transform t in art.GetComponentsInChildren<Transform>(true))
        {
            t.gameObject.layer = root.gameObject.layer;
            nodes.Add(t.name, t);
        }
        return nodes;
    }

    // The game's own skin shader shows bullet damage and takes the paint as its livery map.
    internal static void Paint(Aircraft aircraft, AircraftDefinition donor, AircraftParameters parameters,
        Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        Material stock = AirframeInternals.FindDonorAircraftSkin(aircraft);
        if (stock == null) throw new InvalidOperationException("FS-9B found no aircraft skin on the donor.");
        Material wreck = LoadMaterial(SkinName + "Dmg");
        paints = Array.ConvertAll(Liveries, livery =>
        {
            Material art = LoadMaterial(livery.material);
            var paint = new Material(stock) { name = livery.material, hideFlags = HideFlags.DontUnloadUnusedAsset };
            made.Add(paint);
            AirframeInternals.ResetSkinScalars(paint);
            Texture colour = art.GetTexture(ShaderIds.BaseMap);
            paint.SetTexture(ShaderIds.Basecolor, colour);
            paint.SetTexture(ShaderIds.Livery, colour);
            paint.SetTexture(ShaderIds.Normal, art.GetTexture(ShaderIds.BumpMap));
            paint.SetTexture(ShaderIds.Metallic, art.GetTexture(ShaderIds.MetallicGlossMap));
            paint.SetTexture(ShaderIds.AO, art.GetTexture(ShaderIds.OcclusionMap));
            paint.SetTexture(ShaderIds.BasecolorDmg, wreck.GetTexture(ShaderIds.BaseMap));
            paint.SetTexture(ShaderIds.NormalDmg, wreck.GetTexture(ShaderIds.BumpMap));
            return paint;
        });

        foreach (AeroPart part in parts.Values) part.damageMaterial = new DamageMaterial { threshold = 100f };
        var slots = new Dictionary<AeroPart, List<byte>>();
        foreach (Transform node in nodes.Values)
        {
            if (!node.TryGetComponent(out Renderer r)) continue;
            int slot = Array.FindIndex(r.sharedMaterials, m => m != null && m.name.StartsWith(SkinName, StringComparison.Ordinal));
            if (slot < 0) continue;
            AeroPart owner = r.GetComponentInParent<AeroPart>(true);
            owner.damageMaterial.renderers.Add(r);
            if (!slots.TryGetValue(owner, out List<byte> list)) slots[owner] = list = new List<byte>();
            list.Add((byte)slot);
        }
        foreach (AeroPart part in parts.Values)
        {
            part.damageMaterial.indices = slots.TryGetValue(part, out List<byte> list) ? list.ToArray() : Array.Empty<byte>();
            PaintPart(part, 0);
        }

        // The hangar needs some stock livery behind each name; PaintPart ignores what it loads.
        parameters.liveries = FactionCatalog.BuildLiveries(donor.aircraftParameters, (Liveries[0].name, FactionCatalog.Bdf), (Liveries[1].name, FactionCatalog.Pala));
    }

    /// <summary>A lamp lens switched off: the model's own lens material glows by itself.</summary>
    internal static Material DarkLens(Material lit)
    {
        var dark = new Material(lit) { name = lit.name + "_off", hideFlags = HideFlags.DontUnloadUnusedAsset };
        AirframeLights.Darken(dark);
        made.Add(dark);
        return dark;
    }

    /// <summary>False for parts of the stores: the game paints those itself.</summary>
    internal static bool Owns(UnitPart part) =>
        part.transform == part.parentUnit.transform || Array.Exists(Fs9Domain.Parts, p => p.Name == part.name);

    internal static void PaintPart(UnitPart part, LiveryKey key) =>
        PaintPart(part, key.Type == LiveryKey.KeyType.Builtin && key.Index >= 0 && key.Index < Liveries.Length ? key.Index : 0);

    private static void PaintPart(UnitPart part, int livery)
    {
        DamageMaterial skin = part.damageMaterial;
        // The game lists an engine's own renderer without saying which material is skin: nothing to paint there.
        for (int i = 0; i < Mathf.Min(skin.renderers.Count, skin.indices.Length); i++)
        {
            Renderer renderer = skin.renderers[i];
            if (renderer == null) continue;
            AirframeInternals.ApplyPaintSlot(renderer, skin.indices[i], paints[livery], part.hitPoints);
        }
    }

    // ---- pictures ----

    internal static Sprite Picture(string asset)
    {
        Sprite sprite = AssetStore.Sprite(asset);
        if (sprite != null) sprite.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return sprite;
    }
}
