using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>Model, the two skins and the pictures of the TR-59.</summary>
internal static class Tr59Visuals
{
    private const string SkinName = "TR59_Skin";
    private const int MaxBundleBytes = 256 * 1024 * 1024;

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
        if (loaded) return;
        loaded = true;
        AssetBundle bundle = AssetStore.Bundle(Tr59Domain.BundleName, MaxBundleBytes);
        if (bundle == null)
        {
            Debug.LogWarning("[TR59] " + Tr59Domain.BundleName + " is not in the asset store.");
            return;
        }
        model = bundle.LoadAsset<GameObject>(Tr59Domain.AirframePrefabName);
        if (model != null) AssetStore.UseGameShaders(model);
        foreach (Material material in bundle.LoadAllAssets<Material>())
        {
            AssetStore.UseGameShader(material);
            materials[material.name] = material;
        }
    }

    internal static void Release()
    {
        foreach (Object thing in made) Object.Destroy(thing);
        made.Clear();
        materials.Clear();
        paintSheets = null;
        model = null;
        loaded = false;
        AssetStore.ReleaseBundle(Tr59Domain.BundleName, true);
    }

    /// <summary>Hides the donor's art and puts the model in its place. Returns the model's nodes by name.</summary>
    internal static Dictionary<string, Transform> InstallModel(Aircraft aircraft)
    {
        Load();
        Transform root = aircraft.transform;
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
        foreach (LODGroup old in root.GetComponentsInChildren<LODGroup>(true)) Object.DestroyImmediate(old);
        foreach (Collider old in root.GetComponentsInChildren<Collider>(true)) old.enabled = false;

        GameObject art = Object.Instantiate(model, root, false);
        art.name = "TR59Art";
        art.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        var nodes = new Dictionary<string, Transform>(StringComparer.Ordinal);
        foreach (Transform t in art.GetComponentsInChildren<Transform>(true))
        {
            t.gameObject.layer = root.gameObject.layer;
            if (!nodes.ContainsKey(t.name)) nodes.Add(t.name, t);
        }
        // The lamps' names as AirframeLights knows them; they hang on the pods and turn with them.
        nodes["NavLight_Port"] = nodes["NavLight_L"];
        nodes["NavLight_Stbd"] = nodes["NavLight_R"];
        AirframeInternals.Install(Tr59Domain.InternalsBundleName, SkinName, art.transform, nodes);
        foreach (Collider c in art.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
        return nodes;
    }

    // The game's own skin shader shows bullet damage and takes the paint as its livery map.
    internal static void Paint(Aircraft aircraft, AircraftParameters parameters, Dictionary<string, Transform> nodes)
    {
        Material stock = AirframeInternals.FindDonorAircraftSkin(aircraft);
        if (stock == null) throw new InvalidOperationException("TR-59 found no aircraft skin on the donor.");

        Material dark = null; // lamps that are no part of the strips: the donor's own lights shine there, their glass stays off
        var skins = new List<Renderer>(96);
        var slots = new List<byte>(96);
        var seen = new HashSet<Renderer>(); // two lamps go by two names
        foreach (Transform node in nodes.Values)
        {
            if (!node.TryGetComponent(out Renderer r) || !seen.Add(r)) continue;
            Material[] all = r.sharedMaterials;
            int lamp = Array.FindIndex(all, m => m != null && m.name.Contains("_Lights_Emit"));
            if (lamp >= 0 && r.name != "LampStrips" && !Array.Exists(all, m => m != null && m.name.StartsWith(SkinName, StringComparison.Ordinal)))
            {
                if (dark == null)
                {
                    dark = new Material(all[lamp]) { name = "TR59_Lamps_Dark", hideFlags = HideFlags.DontUnloadUnusedAsset };
                    AirframeLights.Darken(dark);
                    made.Add(dark);
                }
                all[lamp] = dark;
                r.sharedMaterials = all;
            }
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] == null) continue;
                if (all[i].name.StartsWith(SkinName, StringComparison.Ordinal))
                {
                    skins.Add(r);
                    slots.Add((byte)i);
                }
                else AirframeInternals.EnsureNonSkinPbrKeywords(all[i]);
            }
        }

        // The bundle lists its materials, not their textures: the paint comes off the two skins the author tool made.
        Material art = materials[SkinName], night = materials[SkinName + "_PALA"];
        Texture normal = art.GetTexture(ShaderIds.BumpMap), metal = art.GetTexture(ShaderIds.MetallicGlossMap), occlusion = art.GetTexture(ShaderIds.OcclusionMap);
        Texture2D scars = AirframeInternals.Map(Tr59Domain.InternalsBundleName, "Damage");
        Texture2D dents = AirframeInternals.Map(Tr59Domain.InternalsBundleName, "NormalDmg");
        paintSheets = new[] { (Texture2D)art.GetTexture(ShaderIds.BaseMap), (Texture2D)night.GetTexture(ShaderIds.BaseMap) };
        var paint = new Material(stock) { name = SkinName, hideFlags = HideFlags.DontUnloadUnusedAsset };
        made.Add(paint);
        AirframeInternals.ResetSkinScalars(paint);
        paint.SetTexture(ShaderIds.Basecolor, paintSheets[0]);
        paint.SetTexture(ShaderIds.Livery, paintSheets[0]);
        paint.SetTexture(ShaderIds.Normal, normal);
        paint.SetTexture(ShaderIds.Metallic, metal);
        paint.SetTexture(ShaderIds.AO, occlusion);
        if (scars != null) paint.SetTexture(ShaderIds.BasecolorDmg, scars);
        if (dents != null) paint.SetTexture(ShaderIds.NormalDmg, dents);
        for (int i = 0; i < skins.Count; i++)
        {
            Material[] all = skins[i].sharedMaterials;
            all[slots[i]] = paint;
            skins[i].sharedMaterials = all;
        }
        AirframeSkin.Wire(aircraft, skins, slots);
        aircraft.gameObject.AddComponent<Tr59LiverySwapper>();

        // The hangar needs a stock livery behind each name; the swapper paints over what it loads.
        parameters.liveries = FactionCatalog.BuildLiveries(
            parameters,
            (Tr59Domain.LiveryNames[0], FactionCatalog.Bdf),
            (Tr59Domain.LiveryNames[1], FactionCatalog.Pala));
    }

    internal static Texture2D SheetAt(int index) =>
        paintSheets != null && index >= 0 && index < paintSheets.Length ? paintSheets[index] : null;

    /// <summary>Map icon, stores profile and the drawing on the status display. A missing picture leaves the donor's.</summary>
    internal static void Pictures(Aircraft aircraft, AircraftParameters parameters)
    {
        Sprite icon = Picture(Tr59Domain.MapIconAsset), drawing = Picture(Tr59Domain.AirframeDiagramAsset);
        if (icon != null)
        {
            aircraft.definition.friendlyIcon = aircraft.definition.hostileIcon = aircraft.definition.mapIcon = icon;
            aircraft.definition.mapOrient = true;
        }
        if (drawing == null || parameters.StatusDisplay == null) return;
        GameObject display = Object.Instantiate(parameters.StatusDisplay, aircraft.transform.parent);
        display.name = Tr59Domain.JsonKey + "_StatusDisplay";
        StatusDisplay status = display.GetComponent<StatusDisplay>();
        Image back = status.aircraftBackground;
        foreach (PartStatusDisplay old in status.statusDisplays)
            if (old != null && old.partImage != null && old.partImage != back) Object.DestroyImmediate(old.partImage.gameObject);
        back.sprite = drawing;
        back.type = Image.Type.Simple;
        back.preserveAspect = true;
        back.color = Color.white;
        status.statusDisplays = new List<PartStatusDisplay>();
        parameters.StatusDisplay = display;
    }

    private static Sprite Picture(string asset)
    {
        Sprite sprite = AssetStore.Sprite(asset, 100f, 2 * 1024 * 1024);
        if (sprite != null) sprite.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return sprite;
    }
}

/// <summary>Paints the TR-59 in the livery the player picked, or the faction's.</summary>
internal sealed class Tr59LiverySwapper : AirframeLiverySwapper<int>
{
    protected override int ResolveKind(string factionName, string liveryName) => Tr59Domain.LiveryIndex(factionName, liveryName);
    protected override Texture2D ResolveTexture(int kind) => Tr59Visuals.SheetAt(kind);
}
