using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>Model and paint of one spacecraft, out of its bundle.</summary>
internal sealed class SpaceshipArt
{
    private const int MaxBundleBytes = 256 * 1024 * 1024;
    private static readonly Dictionary<string, SpaceshipArt> ships = new(StringComparer.Ordinal);

    private readonly string key, skinName, bundleName, internalsName;
    private readonly Dictionary<string, Material> materials = new(StringComparer.Ordinal);
    private Material paint;
    private Texture2D[] sheets; // BDF, PALA
    private GameObject model;
    private bool loaded;

    internal SpaceshipArt(string key, string skinName, string bundleName, string internalsName)
    {
        this.key = key;
        this.skinName = skinName;
        this.bundleName = bundleName;
        this.internalsName = internalsName;
        ships[key] = this;
    }

    internal bool HasPrefab
    {
        get
        {
            Load();
            return model != null;
        }
    }

    private void Load()
    {
        if (loaded || !AssetStore.Has(bundleName)) return;
        loaded = true;
        model = AirframeInternals.LoadBundlePrefab(bundleName, MaxBundleBytes, key, null, materials);
        if (model == null)
            Debug.LogWarning("[" + key + "] " + bundleName + " is not in the asset store or missing prefab '" + key + "'.");
    }

    private Material LoadMaterial(string name) =>
        AirframeInternals.LoadBundleMaterial(bundleName, MaxBundleBytes, materials, null, name);

    internal void Release()
    {
        AirframeInternals.ClearBundleAssetIndex(bundleName);
        if (paint != null) Object.Destroy(paint);
        paint = null;
        sheets = null;
        materials.Clear();
        model = null;
        loaded = false;
        AssetStore.ReleaseBundle(bundleName, true);
    }

    /// <summary>Hides the donor's art and puts the model in its place. Returns the model's nodes by name.</summary>
    internal Dictionary<string, Transform> Install(Aircraft aircraft)
    {
        Load();
        Transform root = aircraft.transform;
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
        foreach (LODGroup old in root.GetComponentsInChildren<LODGroup>(true)) Object.DestroyImmediate(old);
        foreach (Collider old in root.GetComponentsInChildren<Collider>(true)) old.enabled = false;

        GameObject art = Object.Instantiate(model, root, false);
        art.name = key + "_Art";
        art.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        var nodes = new Dictionary<string, Transform>(StringComparer.Ordinal);
        foreach (Transform t in art.GetComponentsInChildren<Transform>(true))
        {
            t.gameObject.layer = root.gameObject.layer;
            if (!nodes.ContainsKey(t.name)) nodes.Add(t.name, t);
        }
        AirframeInternals.Install(internalsName, skinName, art.transform, nodes);
        foreach (Collider c in art.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
        return nodes;
    }

    // The game's own skin shader shows bullet damage and takes the paint as its livery map.
    internal void Paint(Aircraft aircraft, AircraftParameters parameters)
    {
        Material stock = AirframeInternals.FindDonorAircraftSkin(aircraft);
        if (stock == null) throw new InvalidOperationException(key + " found no aircraft skin on the donor.");
        var skins = new List<Renderer>(64);
        var slots = new List<byte>(64);
        foreach (Renderer r in aircraft.GetComponentsInChildren<Renderer>(true)) // the cockpit view's copies too
        {
            Material[] all = r.sharedMaterials;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] == null) continue;
                if (all[i].name.StartsWith(skinName, StringComparison.Ordinal))
                {
                    skins.Add(r);
                    slots.Add((byte)i);
                }
                else AirframeInternals.EnsureNonSkinPbrKeywords(all[i]);
            }
        }

        // The bundle lists its materials, not their textures: the paint comes off the two skins the author tool made.
        Material art = LoadMaterial(skinName);
        sheets = new[] { (Texture2D)art.GetTexture(ShaderIds.BaseMap), (Texture2D)LoadMaterial(skinName + "_PALA").GetTexture(ShaderIds.BaseMap) };
        paint = new Material(stock) { name = skinName, hideFlags = HideFlags.DontUnloadUnusedAsset };
        AirframeInternals.ResetSkinScalars(paint);
        paint.SetTexture(ShaderIds.Basecolor, sheets[0]);
        paint.SetTexture(ShaderIds.Livery, sheets[0]);
        paint.SetTexture(ShaderIds.Normal, art.GetTexture(ShaderIds.BumpMap));
        paint.SetTexture(ShaderIds.Metallic, art.GetTexture(ShaderIds.MetallicGlossMap));
        paint.SetTexture(ShaderIds.AO, art.GetTexture(ShaderIds.OcclusionMap));
        AirframeInternals.BindLazyMap(paint, ShaderIds.BasecolorDmg, internalsName, "Damage");
        AirframeInternals.BindLazyMap(paint, ShaderIds.NormalDmg, internalsName, "NormalDmg");
        for (int i = 0; i < skins.Count; i++)
        {
            Material[] all = skins[i].sharedMaterials;
            all[slots[i]] = paint;
            skins[i].sharedMaterials = all;
        }
        AirframeSkin.Wire(aircraft, skins, slots);
        aircraft.gameObject.AddComponent<SpaceshipLiverySwapper>().ship = key;
        parameters.liveries = FactionCatalog.BuildLiveries(parameters, ("BDF", FactionCatalog.Bdf), ("PALA", FactionCatalog.Pala));
    }

    internal static Texture2D SheetOf(string ship, int index) =>
        ship != null && ships.TryGetValue(ship, out SpaceshipArt art) && art.sheets != null ? art.sheets[index] : null;
}

/// <summary>Paints a spacecraft in the livery the player picked, or the faction's.</summary>
internal sealed class SpaceshipLiverySwapper : AirframeLiverySwapper<int>
{
    [SerializeField] internal string ship;

    protected override int ResolveKind(string factionName, string liveryName) => Jf45Visuals.ResolveLiveryIndex(factionName, liveryName);
    protected override Texture2D ResolveTexture(int kind) => SpaceshipArt.SheetOf(ship, kind);
}
