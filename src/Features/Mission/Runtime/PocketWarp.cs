using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

// The warp Hell's Army and the North Pole share: a pocket in the theatre's far corner, the overworld and its clouds
// hidden while the pilot is inside, and the pilot moved in and out. Only one pocket is open at a time.
internal static class PocketWarp
{
    private static readonly Dictionary<Renderer, bool> concealedClouds = new Dictionary<Renderer, bool>();
    private static readonly Dictionary<Renderer, bool> concealedOverworld = new Dictionary<Renderer, bool>();
    private static readonly List<(Terrain Terrain, bool Heightmap, bool Trees)> concealedTerrains = new List<(Terrain, bool, bool)>();
    private static readonly List<Renderer> rendererScan = new List<Renderer>();
    private static readonly List<(float x, float z)> airbaseScratch = new List<(float x, float z)>();
    private static Transform kept;

    internal static int HiddenCloudRenderers => concealedClouds.Count;

    // Local position of the corner farthest from `awayFrom` and the airbases, lifted clear of the terrain under a pocket of this radius.
    internal static Vector3 FarCorner(Vector3 awayFrom, float radius, float clearance, float ceiling)
    {
        TheaterFrame.Invalidate();
        Vector2 span = TheaterFrame.Resolve();
        airbaseScratch.Clear();
        if (FactionRegistry.airbaseLookup != null)
        {
            foreach (Airbase ab in FactionRegistry.airbaseLookup.Values)
            {
                if (ab != null && ab.center != null)
                {
                    GlobalPosition gp = ab.center.position.ToGlobalPosition();
                    airbaseScratch.Add((gp.x, gp.z));
                }
            }
        }
        GlobalPosition away = awayFrom.ToGlobalPosition();
        HellRules.PickFarCorner(span.x, span.y, away.x, away.z, airbaseScratch, radius, out float cx, out float cz);

        Vector3 corner = new GlobalPosition(cx, 0f, cz).ToLocalPosition();
        float top = ProbeMaxTerrain(corner, radius);
        corner.y = Mathf.Clamp(Mathf.Max(Datum.LocalSeaY + 120f, top + clearance), Datum.LocalSeaY + 120f, Datum.LocalSeaY + ceiling);
        return corner;
    }

    private static float ProbeMaxTerrain(Vector3 centerLocal, float radius)
    {
        float maxY = Datum.LocalSeaY;
        ProbePoint(centerLocal, ref maxY);
        float rInner = radius * 0.42f;
        float rOuter = radius * 0.80f;
        for (int i = 0; i < 8; i++)
        {
            float a = i * (Mathf.PI * 0.25f) + 30f * Mathf.Deg2Rad;
            float cos = Mathf.Cos(a), sin = Mathf.Sin(a);
            ProbePoint(centerLocal + new Vector3(cos * rInner, 0f, sin * rInner), ref maxY);
            ProbePoint(centerLocal + new Vector3(cos * rOuter, 0f, sin * rOuter), ref maxY);
        }
        return maxY;

        static void ProbePoint(Vector3 probe, ref float highest)
        {
            Vector3 from = new Vector3(probe.x, Datum.LocalSeaY + 9000f, probe.z);
            if (Physics.Raycast(from, Vector3.down, out RaycastHit hit, 18000f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
                if (hit.point.y > highest) highest = hit.point.y;
        }
    }

    // Hides the native clouds, map, sea and terrain; renderers under `keep` (the pocket itself) stay visible.
    internal static void Conceal(Transform keep)
    {
        kept = keep;
        HideClouds();
        HideOverworld();
    }

    internal static void Reveal()
    {
        RestoreClouds();
        RestoreOverworld();
        kept = null;
    }

    // Keeps the pilot's speed (within the airframe's range) and turns the attitude onto the new heading.
    internal static void Move(Aircraft aircraft, Vector3 at, Quaternion heading)
    {
        Transform attitude = aircraft.cockpit != null && aircraft.cockpit.xform != null ? aircraft.cockpit.xform : aircraft.transform;
        AircraftParameters parameters = aircraft.GetAircraftParameters();
        float maximum = parameters != null && parameters.maxSpeed > 0f ? Mathf.Clamp(parameters.maxSpeed * .8f, 60f, 300f) : 300f;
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
        HideFrom(layer.gameObject);
        HideRenderer(layer.cloudRenderer);
        if (layer.cloudSystem != null) HideFrom(layer.cloudSystem.gameObject);
        if (layer.distantCloudSystem != null) HideFrom(layer.distantCloudSystem.gameObject);
        if (layer.flyThroughSystem != null) HideFrom(layer.flyThroughSystem.gameObject);

        static void HideFrom(GameObject go)
        {
            rendererScan.Clear();
            go.GetComponentsInChildren(true, rendererScan);
            for (int i = 0; i < rendererScan.Count; i++) HideRenderer(rendererScan[i]);
            rendererScan.Clear();
        }

        static void HideRenderer(Renderer renderer)
        {
            if (renderer == null) return;
            if (!concealedClouds.ContainsKey(renderer)) concealedClouds.Add(renderer, renderer.forceRenderingOff);
            renderer.forceRenderingOff = true;
        }
    }

    private static void RestoreClouds()
    {
        WeatherState.NativeCloudsHeld = false;
        foreach (KeyValuePair<Renderer, bool> pair in concealedClouds)
            if (pair.Key != null) pair.Key.forceRenderingOff = pair.Value;
        concealedClouds.Clear();
    }

    private static void HideOverworld()
    {
        if (concealedOverworld.Count == 0)
        {
            LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
            if (level != null)
            {
                if (level.LoadedMapSettings != null) HideFrom(level.LoadedMapSettings.gameObject);
                if (level.ocean != null) HideFrom(level.ocean);
                if (level.waterPlane != null) HideFrom(level.waterPlane.gameObject);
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

        static void HideFrom(GameObject go)
        {
            rendererScan.Clear();
            go.GetComponentsInChildren(true, rendererScan);
            for (int i = 0; i < rendererScan.Count; i++)
            {
                Renderer r = rendererScan[i];
                if (r == null || (kept != null && r.transform.IsChildOf(kept))) continue;
                if (!concealedOverworld.ContainsKey(r)) concealedOverworld.Add(r, r.forceRenderingOff);
                r.forceRenderingOff = true;
            }
            rendererScan.Clear();
        }
    }

    private static void RestoreOverworld()
    {
        foreach (KeyValuePair<Renderer, bool> pair in concealedOverworld)
            if (pair.Key != null) pair.Key.forceRenderingOff = pair.Value;
        concealedOverworld.Clear();
        for (int i = 0; i < concealedTerrains.Count; i++)
        {
            (Terrain t, bool heightmap, bool trees) = concealedTerrains[i];
            if (t == null) continue;
            t.drawHeightmap = heightmap;
            t.drawTreesAndFoliage = trees;
        }
        concealedTerrains.Clear();
    }
}
