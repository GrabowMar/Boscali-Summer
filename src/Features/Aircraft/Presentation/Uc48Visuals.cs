using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>Model, paint and pictures of the UC-48.</summary>
internal static class Uc48Visuals
{
    private const string SkinName = "UC48_Skin_", ScarName = "UC48_SkinDmg_";
    private const int MaxBundleBytes = 256 * 1024 * 1024;
    // Names of the liveries and of the bundle's materials. A faction flies the first one that is its own.
    private static readonly string[] LiveryNames = { "BDF", "PALA" };

    private static bool loaded;
    private static GameObject model;
    private static readonly Dictionary<string, Material> materials = new(StringComparer.Ordinal);
    private static readonly List<Object> made = new();

    /// <summary>The table of the model's joints.</summary>
    internal static string Rig { get; private set; }

    internal static bool HasBundlePrefab
    {
        get
        {
            Load();
            return model != null && Rig != null;
        }
    }

    private static void Load()
    {
        if (loaded || !AssetStore.Has(Uc48Domain.BundleName)) return;
        loaded = true;
        AssetBundle bundle = AssetStore.Bundle(Uc48Domain.BundleName, MaxBundleBytes);
        if (bundle == null)
        {
            Debug.LogWarning("[UC48] " + Uc48Domain.BundleName + " is not in the asset store.");
            return;
        }
        model = AirframeInternals.LoadBundlePrefab(Uc48Domain.BundleName, MaxBundleBytes, Uc48Domain.AirframePrefabName, null, materials);
        TextAsset rig = bundle.LoadAsset<TextAsset>(Uc48Domain.RigAssetName);
        Rig = rig != null ? rig.text : null;
    }

    private static Material LoadMaterial(string name) =>
        AirframeInternals.LoadBundleMaterial(Uc48Domain.BundleName, MaxBundleBytes, materials, null, name);

    internal static void Release()
    {
        AirframeInternals.ClearBundleAssetIndex(Uc48Domain.BundleName);
        foreach (Object thing in made) Object.Destroy(thing);
        made.Clear();
        materials.Clear();
        model = null;
        Rig = null;
        loaded = false;
        AssetStore.ReleaseBundle(Uc48Domain.BundleName, true);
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
        art.name = "UC48Art";
        art.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        var nodes = new Dictionary<string, Transform>(StringComparer.Ordinal);
        foreach (Transform t in art.GetComponentsInChildren<Transform>(true))
        {
            t.gameObject.layer = root.gameObject.layer;
            if (!nodes.ContainsKey(t.name)) nodes.Add(t.name, t);
        }
        return nodes;
    }

    // The game's own skin shader shows bullet damage and takes the paint as its livery map.
    internal static void Paint(Aircraft aircraft, AircraftParameters stockParameters, AircraftParameters parameters)
    {
        Material stock = AirframeInternals.FindDonorAircraftSkin(aircraft);
        if (stock == null) throw new InvalidOperationException("UC-48 found no aircraft skin on the donor.");
        Material clean = LoadMaterial(SkinName + LiveryNames[0]), scarred = LoadMaterial(ScarName + LiveryNames[0]);
        var paint = new Material(stock) { name = SkinName + "Live", hideFlags = HideFlags.DontUnloadUnusedAsset };
        made.Add(paint);
        AirframeInternals.ResetSkinScalars(paint);
        paint.SetTexture(ShaderIds.Basecolor, clean.GetTexture(ShaderIds.BaseMap));
        paint.SetTexture(ShaderIds.Livery, clean.GetTexture(ShaderIds.BaseMap));
        paint.SetTexture(ShaderIds.Normal, clean.GetTexture(ShaderIds.BumpMap));
        paint.SetTexture(ShaderIds.Metallic, clean.GetTexture(ShaderIds.MetallicGlossMap));
        paint.SetTexture(ShaderIds.AO, clean.GetTexture(ShaderIds.OcclusionMap));
        paint.SetTexture(ShaderIds.BasecolorDmg, scarred.GetTexture(ShaderIds.BaseMap));
        paint.SetTexture(ShaderIds.NormalDmg, scarred.GetTexture(ShaderIds.BumpMap));

        var skins = new List<Renderer>(96);
        var slots = new List<byte>(96);
        foreach (Renderer r in aircraft.GetComponentsInChildren<Renderer>(true))
        {
            Material[] all = r.sharedMaterials;
            bool painted = false;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] == null || !all[i].name.StartsWith("UC48_", StringComparison.Ordinal)) continue;
                if (all[i].name.StartsWith(SkinName, StringComparison.Ordinal))
                {
                    all[i] = paint;
                    painted = true;
                    skins.Add(r);
                    slots.Add((byte)i);
                }
                else AirframeInternals.EnsureNonSkinPbrKeywords(all[i]);
            }
            if (painted) r.sharedMaterials = all;
        }
        AirframeSkin.Wire(aircraft, skins, slots);
        aircraft.gameObject.AddComponent<Uc48LiverySwapper>();

        // The hangar needs a stock livery behind each name; the swapper paints over what it loads.
        parameters.liveries = FactionCatalog.BuildLiveries(stockParameters, (LiveryNames[0], FactionCatalog.Bdf), (LiveryNames[1], FactionCatalog.Pala));
    }

    internal static Texture Sheet(string liveryName, string faction)
    {
        int i = Fs83Visuals.ResolveLiveryIndex(faction, liveryName);
        Material sheet = LoadMaterial(SkinName + LiveryNames[i]);
        return sheet != null ? sheet.GetTexture(ShaderIds.BaseMap) : null;
    }

    internal static Sprite Picture(string asset)
    {
        Sprite sprite = AssetStore.Sprite(asset, 100f, 2 * 1024 * 1024);
        if (sprite != null) sprite.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return sprite;
    }
}

/// <summary>Paints the UC-48 in the livery the player picked, or the faction's.</summary>
internal sealed class Uc48LiverySwapper : MonoBehaviour
{
    private Aircraft aircraft;
    private AirframeSkin[] parts;
    private LiveryKey applied;
    private bool hasApplied;

    private void Awake()
    {
        aircraft = GetComponent<Aircraft>();
        parts = GetComponentsInChildren<AirframeSkin>(true);
    }

    private void Start() => SyncFromNetworkKey();

    private void Update()
    {
        if (!hasApplied || !aircraft.NetworkLiveryKey.Equals(applied)) SyncFromNetworkKey();
    }

    internal void SyncFromNetworkKey()
    {
        if (aircraft == null) return;
        LiveryKey key = aircraft.NetworkLiveryKey;
        List<AircraftParameters.Livery> liveries = aircraft.definition.aircraftParameters.liveries;
        string name = key.Type == LiveryKey.KeyType.Builtin && key.Index >= 0 && key.Index < liveries.Count ? liveries[key.Index].name
            : key.Type == LiveryKey.KeyType.AppData ? key.AppDataName : null;
        string faction = aircraft.NetworkHQ != null && aircraft.NetworkHQ.faction != null ? aircraft.NetworkHQ.faction.factionName : null;
        Texture sheet = Uc48Visuals.Sheet(name, faction);
        applied = key;
        hasApplied = true;
        if (sheet == null) return;
        foreach (AirframeSkin part in parts)
            if (part != null) part.Paint(sheet);
    }
}
