using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>Model, paint and pictures of the FS-76.</summary>
internal static class Fs76Visuals
{
    private const string SkinName = "FS76_Skin";
    private static readonly (string name, string material)[] Liveries = { ("BDF", SkinName), ("PALA", SkinName + "_PALA") };

    private static bool loaded;
    private static GameObject model;
    private static readonly Dictionary<string, Texture2D> textures = new(StringComparer.Ordinal);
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
        if (loaded) return;
        loaded = true;
        AssetBundle bundle = AssetStore.Bundle(Fs76Domain.BundleName);
        if (bundle == null)
        {
            Debug.LogWarning("[FS76] " + Fs76Domain.BundleName + " is not in the asset store.");
            return;
        }
        model = bundle.LoadAsset<GameObject>(Fs76Domain.JsonKey);
        if (model != null) AssetStore.UseGameShaders(model);
        TextAsset rig = bundle.LoadAsset<TextAsset>(Fs76Domain.RigAssetName);
        RigTable = rig != null ? rig.text : null;
        foreach (Texture2D texture in bundle.LoadAllAssets<Texture2D>()) textures[texture.name] = texture;
        foreach (Material material in bundle.LoadAllAssets<Material>()) materials[material.name] = material;
    }

    internal static void Release()
    {
        foreach (Object thing in made) Object.Destroy(thing);
        made.Clear();
        textures.Clear();
        materials.Clear();
        paints = null;
        model = null;
        RigTable = null;
        loaded = false;
        AssetStore.ReleaseBundle(Fs76Domain.BundleName);
    }

    /// <summary>Hides the donor's art and puts the model in its place. Returns the model's nodes by name.</summary>
    internal static Dictionary<string, Transform> InstallModel(Aircraft aircraft)
    {
        Transform root = aircraft.transform;
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
        foreach (LODGroup old in root.GetComponentsInChildren<LODGroup>(true)) Object.DestroyImmediate(old);
        foreach (Collider old in root.GetComponentsInChildren<Collider>(true)) old.enabled = false;

        GameObject art = Object.Instantiate(model, root, false);
        art.name = "FS76Art";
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
        if (stock == null) throw new InvalidOperationException("FS-76 found no aircraft skin on the donor.");
        paints = Array.ConvertAll(Liveries, livery =>
        {
            Material art = materials[livery.material];
            Material wreck = materials[livery.material.Replace(SkinName, SkinName + "Dmg")];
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
        parameters.liveries = FactionCatalog.BuildLiveries(donor.aircraftParameters,
            (Liveries[0].name, FactionCatalog.Bdf), (Liveries[1].name, FactionCatalog.Pala));
    }

    /// <summary>The canopy as its pilot sees it: the gold film is a mirror only from outside.</summary>
    internal static Material InnerGlass()
    {
        var clear = new Material(materials["FS76_Glass"]) { name = "FS76_GlassInside", hideFlags = HideFlags.DontUnloadUnusedAsset };
        clear.SetColor(ShaderIds.BaseColor, new Color(.30f, .22f, .10f, .10f));
        clear.SetFloat(ShaderIds.Metallic, 0f);
        made.Add(clear);
        return clear;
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
        part.transform == part.parentUnit.transform || Array.Exists(Fs76Domain.Parts, p => p.Name == part.name);

    /// <summary>The skin the player picked; without a known one (an old save, a player with another version) the skin of the pilot's side.</summary>
    internal static void PaintPart(UnitPart part, LiveryKey key)
    {
        bool known = key.Type == LiveryKey.KeyType.Builtin && key.Index >= 0 && key.Index < Liveries.Length;
        FactionHQ side = part.parentUnit != null ? part.parentUnit.NetworkHQ : null;
        PaintPart(part, known ? key.Index : side != null && side.faction != null && side.faction == FactionCatalog.Pala ? 1 : 0);
    }

    private static void PaintPart(UnitPart part, int livery)
    {
        DamageMaterial skin = part.damageMaterial;
        // The game lists an engine's own renderer without saying which material is skin: nothing to paint there.
        for (int i = 0; i < Mathf.Min(skin.renderers.Count, skin.indices.Length); i++)
        {
            if (skin.renderers[i] == null) continue;
            Material[] all = skin.renderers[i].sharedMaterials;
            all[skin.indices[i]] = paints[livery];
            skin.renderers[i].sharedMaterials = all;
            if (part.hitPoints < 100f) skin.renderers[i].materials[skin.indices[i]].SetFloat(ShaderIds.HitPoints, part.hitPoints);
        }
    }

    // ---- pictures ----

    internal static Sprite Picture(string asset)
    {
        Sprite sprite = AssetStore.Sprite(asset);
        if (sprite != null) sprite.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return sprite;
    }

    /// <summary>Outline of one part in the frame of the airframe diagram, white on clear.</summary>
    internal static Sprite PartPicture(string part)
    {
        if (!textures.TryGetValue("FS76_Status_" + part, out Texture2D texture)) return null;
        var sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(.5f, .5f), 100f);
        sprite.name = texture.name;
        sprite.hideFlags = HideFlags.DontUnloadUnusedAsset;
        made.Add(sprite);
        return sprite;
    }
}
