using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>Model and paint of the SD-83, and the same drone as the FS-83 carries it: wheels up, in few meshes.</summary>
internal static class Fs83dVisuals
{
    private const string SkinName = "FS83D_Skin", DockName = "BS_FS83Dock";
    private const int MaxBundleBytes = 256 * 1024 * 1024;

    private static bool loaded;
    private static GameObject model, docked;
    private static Material art, palaArt, paint, palaPaint;

    internal static bool HasBundlePrefab
    {
        get
        {
            Load();
            return model != null && docked != null && art != null && palaArt != null;
        }
    }

    private static void Load()
    {
        if (loaded || !AssetStore.Has(Fs83dDomain.BundleName)) return;
        loaded = true;
        var matCache = new Dictionary<string, Material>(StringComparer.Ordinal);
        model = AirframeInternals.LoadBundlePrefab(Fs83dDomain.BundleName, MaxBundleBytes, Fs83dDomain.JsonKey, null, matCache);
        docked = AirframeInternals.LoadBundlePrefab(Fs83dDomain.BundleName, MaxBundleBytes, DockName, null, matCache);
        if (model == null && docked == null)
        {
            Debug.LogWarning("[SD83] " + Fs83dDomain.BundleName + " is not in the asset store.");
            return;
        }
        art = AirframeInternals.LoadBundleMaterial(Fs83dDomain.BundleName, MaxBundleBytes, matCache, null, SkinName);
        palaArt = AirframeInternals.LoadBundleMaterial(Fs83dDomain.BundleName, MaxBundleBytes, matCache, null, SkinName + "_PALA");
    }

    internal static void Release()
    {
        AirframeInternals.ClearBundleAssetIndex(Fs83dDomain.BundleName);
        if (paint != null) Object.Destroy(paint);
        if (palaPaint != null) Object.Destroy(palaPaint);
        model = docked = null;
        art = palaArt = paint = palaPaint = null;
        loaded = false;
        AssetStore.ReleaseBundle(Fs83dDomain.BundleName, true);
    }

    internal static Dictionary<string, Transform> InstallModel(Aircraft aircraft)
    {
        Load();
        return Fs83Visuals.Install(aircraft, model, "FS83DroneArt", Fs83dDomain.InternalsBundleName, SkinName);
    }

    internal static void Paint(Aircraft aircraft, AircraftParameters parameters)
    {
        paint = Fs83Visuals.Paint(aircraft, art, SkinName, Fs83dDomain.InternalsBundleName);
        palaPaint = new Material(paint) { hideFlags = HideFlags.DontUnloadUnusedAsset };
        palaPaint.SetTexture(ShaderIds.Basecolor, palaArt.GetTexture(ShaderIds.BaseMap));
        palaPaint.SetTexture(ShaderIds.Livery, palaArt.GetTexture(ShaderIds.BaseMap));
        AirframeInternals.BindLazyMap(palaPaint, ShaderIds.BasecolorDmg, Fs83dDomain.InternalsBundleName, "Damage");
        AirframeInternals.BindLazyMap(palaPaint, ShaderIds.NormalDmg, Fs83dDomain.InternalsBundleName, "NormalDmg");
        aircraft.gameObject.AddComponent<Fs83dLiverySwapper>();
        parameters.liveries = FactionCatalog.BuildLiveries(parameters, ("BDF", FactionCatalog.Bdf), ("PALA", FactionCatalog.Pala));
    }

    internal static Texture2D SheetAt(int side) => (side == 1 ? palaArt : art)?.GetTexture(ShaderIds.BaseMap) as Texture2D;

    /// <summary>The paint of the side on a drone that hangs on the fighter; marks on the fighter too.</summary>
    internal static void DressDocked(GameObject on, int side) => Fs83Visuals.Dress(on, side, SkinName, side == 1 ? palaPaint : paint);

    /// <summary>What hangs on the fighter. The drone itself has to be painted first.</summary>
    internal static GameObject BuildDocked(Transform holder, WeaponMount missile, JetNozzle.Afterburner stage)
    {
        GameObject copy = Object.Instantiate(docked, holder, false);
        copy.name = "WM_FS83_Drone";
        var near = new List<Renderer>();
        var far = new List<Renderer>();
        foreach (Renderer r in copy.GetComponentsInChildren<Renderer>(true))
        {
            r.sharedMaterials = Array.ConvertAll(r.sharedMaterials, m => m != null && m.name.StartsWith(SkinName, StringComparison.Ordinal) ? paint : m);
            (r.name.EndsWith(AirframeInternals.Far, StringComparison.Ordinal) ? far : near).Add(r);
        }
        LODGroup group = copy.TryGetComponent(out LODGroup had) ? had : copy.AddComponent<LODGroup>();
        group.SetLODs(new[] { new LOD(.05f, near.ToArray()), new LOD(.002f, far.ToArray()) });
        group.RecalculateBounds();

        var nodes = new Dictionary<string, Transform>();
        foreach (Transform node in copy.GetComponentsInChildren<Transform>(true)) nodes[node.name] = node;
        foreach (string side in new[] { "_L", "_R" })
        {
            if (missile == null) break;
            GameObject round = Object.Instantiate(missile.prefab, nodes["DockRail" + side], false);
            // They leave straight ahead and without delay: below a drone on top is the fighter, and all of a salvo goes at once.
            foreach (MountedMissile rail in round.GetComponentsInChildren<MountedMissile>(true))
                (rail.railDirection, rail.railLength, rail.railSpeed, rail.railDelay) = (MountedMissile.RailDirection.Forward, 2.5f, 20f, 0f);
        }
        copy.AddComponent<Runtime.Fs83Docked>().Bind(nodes, stage);
        return copy;
    }
}

/// <summary>Paints the SD-83 in the livery of its side.</summary>
internal sealed class Fs83dLiverySwapper : AirframeLiverySwapper<int>
{
    protected override int ResolveKind(string factionName, string liveryName) => Fs83Visuals.ResolveLiveryIndex(factionName, liveryName);

    protected override Texture2D ResolveTexture(int kind)
    {
        Fs83Visuals.Dress(gameObject, kind);
        return Fs83dVisuals.SheetAt(kind);
    }
}
