using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// Places The Fold pocket far off-map via <see cref="HellRules.PickFarPocket"/> (223+ km rim-to-map clearance, snapped
/// to FloatingOrigin's 64 m grid at GlobalY = +384 m above infinite sea), hides only the camera-following sea/water,
/// clouds, and active terrains in O(1) without scanning overworld map renderers, and moves the pilot seamlessly.
/// </summary>
internal static class PocketWarp
{
    private static readonly Dictionary<Renderer, bool> concealedClouds = new Dictionary<Renderer, bool>(16);
    private static readonly Dictionary<Renderer, bool> concealedWater = new Dictionary<Renderer, bool>(16);
    private static readonly List<(Terrain Terrain, bool Heightmap, bool Trees)> concealedTerrains = new List<(Terrain, bool, bool)>(8);
    private static readonly List<Renderer> rendererScan = new List<Renderer>(32);
    private static Transform kept;

    internal static int HiddenCloudRenderers => concealedClouds.Count;
    internal static int HiddenWaterRenderers => concealedWater.Count;

    /// <summary>
    /// Computes the local-space origin of The Fold pocket far outside playable map bounds in the opposite quadrant
    /// from the overworld Aperture. Needs zero terrain raycasts because GlobalY = 384 m clears the infinite sea everywhere.
    /// </summary>
    internal static Vector3 FarPocket(Vector3 awayFromLocal, float radius, out GlobalPosition globalCenter)
    {
        TheaterFrame.Invalidate();
        Vector2 span = TheaterFrame.Resolve();
        GlobalPosition away = awayFromLocal.ToGlobalPosition();
        HellRules.PickFarPocket(span.x, span.y, away.x, away.z, radius, out float cx, out float cy, out float cz);
        globalCenter = new GlobalPosition(cx, cy, cz);
        return globalCenter.ToLocalPosition();
    }

    /// <summary>
    /// Hides the native clouds, camera-following ocean/water plane, and active terrain heightmaps/trees. Overworld
    /// map buildings/props live &gt;223 km away beyond the far clip plane, so no expensive LoadedMapSettings scan is needed.
    /// </summary>
    internal static void Conceal(Transform keep)
    {
        kept = keep;
        HideClouds();
        HideWaterAndTerrain();
    }

    internal static void Reveal()
    {
        RestoreClouds();
        RestoreWaterAndTerrain();
        kept = null;
    }

    /// <summary>Preserves airspeed within the airframe's safe envelope and turns attitude onto the target heading.</summary>
    internal static void Move(Aircraft aircraft, Vector3 at, Quaternion heading)
    {
        if (aircraft == null) return;
        Transform attitude = aircraft.cockpit != null && aircraft.cockpit.xform != null ? aircraft.cockpit.xform : aircraft.transform;
        AircraftParameters parameters = aircraft.GetAircraftParameters();
        float maximum = parameters != null && parameters.maxSpeed > 0f ? Mathf.Clamp(parameters.maxSpeed * 0.8f, 60f, 300f) : 300f;
        float speed = Mathf.Clamp(aircraft.rb != null ? aircraft.rb.linearVelocity.magnitude : 0f, Mathf.Min(180f, maximum), maximum);
        FallenAce.Relocate(aircraft, at, heading * Quaternion.Inverse(attitude.rotation), heading * Vector3.forward * speed);
        Physics.SyncTransforms();
    }

    private static void HideClouds()
    {
        if (concealedClouds.Count > 0) return;
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        WeatherState.NativeCloudsHeld = true;
        if (level != null) level.SetCloudRenderingMode(false);
        CloudLayer layer = level != null ? level.cloudLayer : null;
        if (layer == null) return;
        HideInto(layer.gameObject, concealedClouds);
        HideRenderer(layer.cloudRenderer, concealedClouds);
        if (layer.cloudSystem != null) HideInto(layer.cloudSystem.gameObject, concealedClouds);
        if (layer.distantCloudSystem != null) HideInto(layer.distantCloudSystem.gameObject, concealedClouds);
        if (layer.flyThroughSystem != null) HideInto(layer.flyThroughSystem.gameObject, concealedClouds);
    }

    private static void RestoreClouds()
    {
        WeatherState.NativeCloudsHeld = false;
        foreach (KeyValuePair<Renderer, bool> pair in concealedClouds)
            if (pair.Key != null) pair.Key.forceRenderingOff = pair.Value;
        concealedClouds.Clear();
    }

    private static void HideWaterAndTerrain()
    {
        if (concealedWater.Count == 0)
        {
            LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
            if (level != null)
            {
                if (level.ocean != null) HideInto(level.ocean, concealedWater);
                if (level.waterPlane != null) HideInto(level.waterPlane.gameObject, concealedWater);
            }
        }
        if (concealedTerrains.Count == 0)
        {
            Terrain[] terrains = Terrain.activeTerrains;
            if (terrains != null)
            {
                for (int i = 0; i < terrains.Length; i++)
                {
                    Terrain t = terrains[i];
                    if (t == null) continue;
                    concealedTerrains.Add((t, t.drawHeightmap, t.drawTreesAndFoliage));
                    t.drawHeightmap = false;
                    t.drawTreesAndFoliage = false;
                }
            }
        }
    }

    private static void RestoreWaterAndTerrain()
    {
        foreach (KeyValuePair<Renderer, bool> pair in concealedWater)
            if (pair.Key != null) pair.Key.forceRenderingOff = pair.Value;
        concealedWater.Clear();
        for (int i = 0; i < concealedTerrains.Count; i++)
        {
            (Terrain t, bool heightmap, bool trees) = concealedTerrains[i];
            if (t == null) continue;
            t.drawHeightmap = heightmap;
            t.drawTreesAndFoliage = trees;
        }
        concealedTerrains.Clear();
    }

    private static void HideInto(GameObject go, Dictionary<Renderer, bool> bucket)
    {
        if (go == null) return;
        rendererScan.Clear();
        go.GetComponentsInChildren(true, rendererScan);
        for (int i = 0; i < rendererScan.Count; i++) HideRenderer(rendererScan[i], bucket);
        rendererScan.Clear();
    }

    private static void HideRenderer(Renderer renderer, Dictionary<Renderer, bool> bucket)
    {
        if (renderer == null || (kept != null && renderer.transform.IsChildOf(kept))) return;
        if (!bucket.ContainsKey(renderer)) bucket.Add(renderer, renderer.forceRenderingOff);
        renderer.forceRenderingOff = true;
    }
}
