using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// Manages overworld Reality Bleed on the host: Null Striders capture airbases, a high-resolution polar conforming
/// terrain mesh spreads charred shattered obsidian crust via <c>Boscali/FoldBleed</c> with chord-crest safety and
/// vertex-alpha feathering (zero grass poke-through), 45-60 GPU-instanced 3D basalt tectonic slabs emerge from slopes
/// with buried skirts, 2 terrain-conforming <c>Boscali/FoldMist</c> creeping fog shrouds + billowing ground mist puffs
/// hug the fractured hills, and every base is cleanly restored when liberated or when the Aperture shuts.
/// </summary>
internal static class HellTerritory
{
    internal readonly struct SlabInstance
    {
        public readonly Vector3 LocalPos;
        public readonly Quaternion LocalRot;
        public readonly Vector3 Scale;
        public readonly float AppearFrac;

        public SlabInstance(Vector3 pos, Quaternion rot, Vector3 scale, float appearFrac)
        {
            LocalPos = pos;
            LocalRot = rot;
            Scale = scale;
            AppearFrac = appearFrac;
        }
    }

    internal sealed class Zone
    {
        internal Airbase Base;
        internal GlobalPosition Center;
        internal float Radius, Progress;
        internal bool Controlled;
        internal string Label;
        internal FactionHQ Original;
        internal float LastGarrison;
        internal GameObject Ground;
        internal Mesh Mesh;
        internal MeshRenderer Renderer;
        internal MaterialPropertyBlock Block;
        internal GameObject FogLowGo, FogHighGo;
        internal Mesh FogLowMesh, FogHighMesh;
        internal MeshRenderer FogLowRenderer, FogHighRenderer;
        internal MaterialPropertyBlock FogLowBlock, FogHighBlock;
        internal GameObject EpicenterFxRoot;
        internal List<SlabInstance>[] SlabBuckets;
        internal Matrix4x4[][] SlabMatrices;
        internal GameObject MarkerRoot;
        internal Transform[] Prisms;
        internal float[] PrismBaseY;
        internal float[] PrismPhase;
        internal float BornAt;
        internal bool GroundFailed;
    }

    private const int MaxZones = 32, PolarSlices = 72, PolarRings = 32, PrismsPerBase = 3;
    private const int MistSlices = 36, MistRings = 16;
    private const float GrowthDuration = 24f;
    private static readonly int AgeId = Shader.PropertyToID("_Age");
    private static readonly int DurationId = Shader.PropertyToID("_Duration");
    private static readonly int RadiusId = Shader.PropertyToID("_Radius");
    private static readonly int IntensityId = Shader.PropertyToID("_Intensity");
    private static readonly int StrengthId = Shader.PropertyToID("_Strength");

    private static readonly List<Zone> Active = new List<Zone>();
    private static readonly Dictionary<Airbase, Zone> Bases = new Dictionary<Airbase, Zone>();
    private static readonly Dictionary<Airbase, FactionHQ> Owners = new Dictionary<Airbase, FactionHQ>();
    private static Gradient voidAshGrad;
    private static Zone breach;
    private static float next, previous;

    internal static IReadOnlyList<Zone> Zones => Active;
    internal static int Count { get; private set; }
    internal static int Captured { get; private set; }
    internal static int Liberated { get; private set; }

    internal static void Frame(float now)
    {
        if (!GameAccess.IsServer() || !HellGate.Alive || HellSide.Side.HQ == null) return;

        for (int i = 0; i < Active.Count; i++)
        {
            Zone zone = Active[i];
            float age = Mathf.Max(0f, now - zone.BornAt);
            if (zone.Renderer != null && zone.Block != null && age <= GrowthDuration + 2f)
            {
                zone.Block.SetFloat(AgeId, age);
                zone.Renderer.SetPropertyBlock(zone.Block);
            }
            if (zone.FogLowRenderer != null && zone.FogLowBlock != null && age <= GrowthDuration + 2f)
            {
                zone.FogLowBlock.SetFloat(AgeId, age);
                zone.FogLowRenderer.SetPropertyBlock(zone.FogLowBlock);
            }
            if (zone.FogHighRenderer != null && zone.FogHighBlock != null && age <= GrowthDuration + 2f)
            {
                zone.FogHighBlock.SetFloat(AgeId, age);
                zone.FogHighRenderer.SetPropertyBlock(zone.FogHighBlock);
            }
            RenderBleedSlabs(zone, age);
            AnimatePrisms(zone, now);
        }

        if (now < next) return;
        float elapsed = previous > 0f ? Mathf.Clamp(now - previous, 0f, 2f) : 1f;
        previous = now;
        next = now + 1f;

        Breach();
        foreach (Airbase airbase in FactionRegistry.airbaseLookup.Values)
        {
            if (airbase == null || airbase.center == null || airbase.AttachedAirbase) continue;
            if (!HellSide.Side.Owns(airbase.CurrentHQ)) Owners[airbase] = airbase.CurrentHQ;
            float radius = Mathf.Clamp(airbase.GetRadius(), 650f, 1600f);
            Presence(airbase.center.position, radius, out int attackers, out int defenders);
            if (!Bases.TryGetValue(airbase, out Zone zone))
            {
                if ((attackers == 0 && !HellSide.Side.Owns(airbase.CurrentHQ)) || Active.Count >= MaxZones) continue;
                Owners.TryGetValue(airbase, out FactionHQ original);
                zone = new Zone
                {
                    Base = airbase,
                    Original = original,
                    Label = MfdAirbaseFormatter.Format(airbase),
                    Radius = radius,
                    Center = airbase.center.position.ToGlobalPosition(),
                    LastGarrison = now
                };
                Bases.Add(airbase, zone);
                Active.Add(zone);
            }
            zone.Center = airbase.center.position.ToGlobalPosition();
            bool owned = HellSide.Side.Owns(airbase.CurrentHQ);
            if (zone.Controlled && !owned) Release(zone, false);
            if (owned && !zone.Controlled)
            {
                ReconcileDepots(zone);
                zone.Controlled = true;
                zone.Progress = 1f;
                zone.LastGarrison = now;
            }
            if (attackers > 0) zone.LastGarrison = now;
            zone.Progress = HellControl.Advance(zone.Progress, attackers, defenders, elapsed);
            if (!zone.Controlled && attackers > defenders && zone.Progress >= 0.999f)
            {
                zone.Original = airbase.CurrentHQ;
                try
                {
                    ((ICapturable)airbase).OnCapture(HellSide.Side.HQ);
                    ReconcileDepots(zone);
                }
                catch (Exception captureError)
                {
                    Plugin.Logger.LogError("[Spooktober] Fold capture " + zone.Label + ": " + captureError);
                    try { Restore(zone); }
                    catch (Exception rollback) { Plugin.Logger.LogError("[Spooktober] Fold capture rollback " + zone.Label + ": " + rollback); }
                    zone.Controlled = false;
                    zone.Progress = 0f;
                    continue;
                }
                if (HellSide.Side.Owns(airbase.CurrentHQ))
                {
                    zone.Controlled = true;
                    zone.Progress = 1f;
                    Captured++;
                    HellArmy.RecolourIcons();
                    FoldAudio.PlayShatter(0.65f);
                    FallenAce.Announce("REALITY BLEED CLAIMS " + zone.Label.ToUpperInvariant());
                }
            }
            if (HellControl.Lost(zone.Controlled, attackers, defenders, now - zone.LastGarrison, zone.Progress))
                Release(zone, true);
            if (zone.Controlled) Ground(zone);
        }

        Count = 0;
        for (int i = Active.Count - 1; i >= 0; i--)
        {
            Zone zone = Active[i];
            if (zone == breach) continue;
            if (zone.Base == null || (!zone.Controlled && zone.Progress <= 0f && now - zone.LastGarrison > 2f))
            {
                RemoveGround(zone);
                if (zone.Base != null) Bases.Remove(zone.Base);
                Active.RemoveAt(i);
                continue;
            }
            if (zone.Controlled) Count++;
        }
    }

    private static void AnimatePrisms(Zone zone, float now)
    {
        Transform[] prisms = zone.Prisms;
        if (prisms == null) return;
        for (int i = 0; i < prisms.Length; i++)
        {
            Transform tr = prisms[i];
            if (tr == null) continue;
            float phase = zone.PrismPhase[i];
            Vector3 p = tr.localPosition;
            p.y = zone.PrismBaseY[i] + Mathf.Sin(now * 0.85f + phase) * 3.8f;
            tr.localPosition = p;
            tr.localRotation = Quaternion.Euler(0f, (now * 14f + phase * 57.3f) % 360f, Mathf.Sin(now * 0.55f + phase) * 4f);
        }
    }

    private static void Breach()
    {
        HellPortal portal = HellGate.Portal;
        if (portal == null) return;
        if (breach == null)
        {
            breach = new Zone { Label = "APERTURE BREACH", Controlled = true, Progress = 1f, Radius = 760f };
            Active.Add(breach);
        }
        breach.Center = portal.GroundAnchor.ToGlobalPosition();
        Ground(breach);
    }

    private static void Presence(Vector3 center, float radius, out int attackers, out int defenders)
    {
        attackers = defenders = 0;
        float square = radius * radius;
        if (UnitRegistry.allUnits == null) return;
        for (int i = 0; i < UnitRegistry.allUnits.Count; i++)
        {
            Unit unit = UnitRegistry.allUnits[i];
            if (!(unit is GroundVehicle) || unit.disabled || unit.NetworkHQ == null) continue;
            Vector3 delta = unit.transform.position - center;
            if (Mathf.Abs(delta.y) > 120f) continue;
            delta.y = 0f;
            if (delta.sqrMagnitude > square) continue;
            if (HellSide.Side.Owns(unit.NetworkHQ)) attackers++;
            else defenders++;
        }
    }

    private static void Release(Zone zone, bool restore)
    {
        if (restore)
        {
            try { Restore(zone); }
            catch (Exception error) { Plugin.Logger.LogError("[Spooktober] Fold territory release " + zone.Label + ": " + error); }
        }
        else
        {
            ReconcileDepots(zone);
        }
        if (zone.Controlled)
        {
            Liberated++;
            FallenAce.Announce("REALITY BLEED RECEDES: " + zone.Label.ToUpperInvariant());
        }
        zone.Controlled = false;
        zone.Progress = 0f;
        zone.GroundFailed = false;
        RemoveGround(zone);
        HellArmy.RecolourIcons();
    }

    private static void Restore(Zone zone)
    {
        if (zone.Base == null) return;
        Exception failure = null;
        if (HellSide.Side.Owns(zone.Base.CurrentHQ))
            try { ((ICapturable)zone.Base).OnCapture(zone.Original); }
            catch (Exception error) { failure = error; }

        FactionHQ owner = zone.Base.CurrentHQ;
        if (HellSide.Side.Owns(owner)) owner = zone.Original;
        if (zone.Base.buildings != null)
            foreach (Building building in zone.Base.buildings)
                if (building != null && HellSide.Side.Owns(building.NetworkHQ))
                    try { RestoreBuilding(building, owner); }
                    catch (Exception error) { if (failure == null) failure = error; }
        try { ReconcileDepots(zone); }
        catch (Exception error) { if (failure == null) failure = error; }
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static void RestoreBuilding(Building building, FactionHQ owner)
    {
        if (owner != null) { building.NetworkHQ = owner; return; }
        FactionHQ previousOwner = building.NetworkHQ;

        bool damaged = building.needsRepair;
        building.needsRepair = false;
        try { building.NetworkHQ = null; }
        finally { building.needsRepair = damaged; }
        if (building.NetworkHQ == null && previousOwner != null)
        {
            previousOwner.NotifyRepaired(building);
            foreach (Rearmer rearmer in building.GetComponentsInChildren<Rearmer>(true))
                if (previousOwner.RearmMissionController != null) previousOwner.RearmMissionController.DeregisterRearmer(rearmer);
        }
    }

    // Building.HQChanged re-files a depot only on a host, so re-file each depot under its building's owner here.
    private static void ReconcileDepots(Zone zone)
    {
        if (zone.Base == null || zone.Base.buildings == null) return;
        foreach (Building building in zone.Base.buildings)
            if (building != null && building.TryGetComponent(out VehicleDepot depot)) depot.ChangeFactionHq(building.NetworkHQ);
    }

    private static void Ground(Zone zone)
    {
        if (zone.Ground != null || zone.GroundFailed) return;
        Material bleedMat = SpookAssets.BleedMaterial();
        if (bleedMat == null || Datum.origin == null) return;

        if (zone.BornAt <= 0f) zone.BornAt = zone == breach ? HellGate.OpenedAt : Time.time;

        // 1. High-resolution radial-concentrated polar conforming sample grid (72 slices x 32 rings = 2,305 verts).
        int vertCount = 1 + PolarRings * PolarSlices;
        var vertices = new Vector3[vertCount];
        var uv = new Vector2[vertCount];
        var rawY = new float[vertCount];
        var normY = new float[vertCount];
        var hitNormals = new Vector3[vertCount];
        var valid = new bool[vertCount];
        var paved = new bool[vertCount];
        var alpha = new float[vertCount];
        var alphaNext = new float[vertCount];

        Vector3 center = zone.Center.ToLocalPosition();
        float seaLocal = Datum.LocalSeaY - center.y;

        // Sample center vertex 0.
        SamplePolarVertex(0, 0f, 0f, center, seaLocal, zone.Center, rawY, normY, hitNormals, valid, paved, uv);

        for (int r = 0; r < PolarRings; r++)
        {
            float ringFrac = (r + 1) / (float)PolarRings;
            float rad = zone.Radius * Mathf.Pow(ringFrac, 1.30f);
            for (int s = 0; s < PolarSlices; s++)
            {
                float ang = s * (Mathf.PI * 2f / PolarSlices);
                int idx = 1 + r * PolarSlices + s;
                SamplePolarVertex(idx, Mathf.Cos(ang) * rad, Mathf.Sin(ang) * rad,
                    center, seaLocal, zone.Center, rawY, normY, hitNormals, valid, paved, uv);
            }
        }

        // Fill invalid vertex heights from nearest valid ring neighbors so triangles never plunge into pits.
        int validCount = valid[0] ? 1 : 0;
        for (int i = 1; i < vertCount; i++)
            if (valid[i]) validCount++;
        if (validCount < 12)
        {
            zone.GroundFailed = true;
            return;
        }
        if (!valid[0])
        {
            float sum = 0f; int c = 0;
            for (int s = 0; s < PolarSlices; s++)
                if (valid[1 + s]) { sum += rawY[1 + s]; c++; }
            rawY[0] = c > 0 ? sum / c : seaLocal + 0.5f;
            normY[0] = 1f;
            hitNormals[0] = Vector3.up;
        }
        for (int r = 0; r < PolarRings; r++)
        {
            for (int s = 0; s < PolarSlices; s++)
            {
                int idx = 1 + r * PolarSlices + s;
                if (valid[idx]) continue;
                float sum = 0f; int c = 0;
                int prevR = r > 0 ? 1 + (r - 1) * PolarSlices + s : 0;
                if (valid[prevR]) { sum += rawY[prevR]; c++; }
                int sL = 1 + r * PolarSlices + ((s + PolarSlices - 1) % PolarSlices);
                int sR = 1 + r * PolarSlices + ((s + 1) % PolarSlices);
                if (valid[sL]) { sum += rawY[sL]; c++; }
                if (valid[sR]) { sum += rawY[sR]; c++; }
                rawY[idx] = c > 0 ? sum / c : rawY[prevR];
                normY[idx] = 0.5f;
                hitNormals[idx] = Vector3.up;
            }
        }

        // 2. Terrain-chord safety lift + 1-pass convex hill-crest boost (eliminates jagged grass poke-through!).
        vertices[0] = new Vector3(0f, rawY[0] + 0.62f + 1.35f * (1f - normY[0]), 0f);
        alpha[0] = valid[0] ? Mathf.InverseLerp(0.32f, 0.58f, normY[0]) : 0f;

        for (int r = 0; r < PolarRings; r++)
        {
            float ringFrac = (r + 1) / (float)PolarRings;
            float rad = zone.Radius * Mathf.Pow(ringFrac, 1.30f);
            float outerFade = r >= PolarRings - 5 ? Mathf.Clamp01((PolarRings - 1 - r) / 4f) : 1f;
            for (int s = 0; s < PolarSlices; s++)
            {
                float ang = s * (Mathf.PI * 2f / PolarSlices);
                int idx = 1 + r * PolarSlices + s;
                int iIn = r > 0 ? 1 + (r - 1) * PolarSlices + s : 0;
                int iOut = r < PolarRings - 1 ? 1 + (r + 1) * PolarSlices + s : idx;
                int iPrev = 1 + r * PolarSlices + ((s + PolarSlices - 1) % PolarSlices);
                int iNext = 1 + r * PolarSlices + ((s + 1) % PolarSlices);

                float avgN = 0.25f * (rawY[iIn] + rawY[iOut] + rawY[iPrev] + rawY[iNext]);
                // Convex ridge crest safety: lift hill crests slightly so triangle chords clear terrain curvature cleanly.
                float crestBoost = Mathf.Max(0f, rawY[idx] - avgN) * 0.48f;
                float lift = 0.58f + 1.32f * (1f - normY[idx]) + Mathf.Min(crestBoost, 2.4f);
                vertices[idx] = new Vector3(Mathf.Cos(ang) * rad, rawY[idx] + lift, Mathf.Sin(ang) * rad);

                float slopeFade = valid[idx] ? Mathf.InverseLerp(0.32f, 0.58f, normY[idx]) : 0f;
                alpha[idx] = slopeFade * outerFade;
            }
        }

        // 2 fast smooth passes on vertex alpha near cliffs/water/rim so edges feather smoothly (zero jagged polygon cutoffs!).
        for (int pass = 0; pass < 2; pass++)
        {
            alphaNext[0] = alpha[0];
            for (int r = 0; r < PolarRings; r++)
            {
                for (int s = 0; s < PolarSlices; s++)
                {
                    int idx = 1 + r * PolarSlices + s;
                    if (r == PolarRings - 1) { alphaNext[idx] = 0f; continue; }
                    int iIn = r > 0 ? 1 + (r - 1) * PolarSlices + s : 0;
                    int iOut = 1 + (r + 1) * PolarSlices + s;
                    int iPrev = 1 + r * PolarSlices + ((s + PolarSlices - 1) % PolarSlices);
                    int iNext = 1 + r * PolarSlices + ((s + 1) % PolarSlices);
                    float nb = 0.25f * (alpha[iIn] + alpha[iOut] + alpha[iPrev] + alpha[iNext]);
                    alphaNext[idx] = Mathf.Min(alpha[idx], Mathf.Lerp(alpha[idx], nb, 0.55f));
                }
            }
            Array.Copy(alphaNext, alpha, vertCount);
        }

        var colors = new Color[vertCount];
        for (int i = 0; i < vertCount; i++)
            colors[i] = new Color(1f, 1f, 1f, alpha[i]);

        // 3. Build polar triangle fan + concentric quad rings (skipping only fully transparent or extreme cliff jumps).
        var triangles = new List<int>(PolarSlices * 3 + (PolarRings - 1) * PolarSlices * 6);
        for (int s = 0; s < PolarSlices; s++)
        {
            int next = (s + 1) % PolarSlices;
            AddTri(0, 1 + next, 1 + s);
        }
        for (int r = 0; r < PolarRings - 1; r++)
        {
            int rowA = 1 + r * PolarSlices;
            int rowB = 1 + (r + 1) * PolarSlices;
            for (int s = 0; s < PolarSlices; s++)
            {
                int next = (s + 1) % PolarSlices;
                int a0 = rowA + s, a1 = rowA + next;
                int b0 = rowB + s, b1 = rowB + next;
                AddTri(a0, a1, b1);
                AddTri(a0, b1, b0);
            }
        }

        if (triangles.Count == 0)
        {
            zone.GroundFailed = true;
            return;
        }

        zone.Mesh = new Mesh { name = "FoldRealityBleedPolar" };
        zone.Mesh.vertices = vertices;
        zone.Mesh.uv = uv;
        zone.Mesh.colors = colors;
        zone.Mesh.SetTriangles(triangles, 0);
        zone.Mesh.RecalculateNormals();
        zone.Mesh.RecalculateBounds();
        zone.Mesh.UploadMeshData(true); // static visual disc only (no MeshCollider, never read on CPU)

        zone.Ground = new GameObject("Fold bleed: " + zone.Label, typeof(MeshFilter), typeof(MeshRenderer));
        zone.Ground.transform.SetParent(Datum.origin, false);
        zone.Ground.transform.position = center;
        zone.Ground.GetComponent<MeshFilter>().sharedMesh = zone.Mesh;

        MeshRenderer renderer = zone.Ground.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = bleedMat;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;

        float age = Mathf.Max(0f, Time.time - zone.BornAt);
        zone.Renderer = renderer;
        zone.Block = new MaterialPropertyBlock();
        zone.Block.SetFloat(AgeId, age);
        zone.Block.SetFloat(DurationId, GrowthDuration);
        zone.Block.SetFloat(RadiusId, zone.Radius);
        zone.Block.SetFloat(IntensityId, zone == breach ? 1.85f : 1.55f);
        renderer.SetPropertyBlock(zone.Block);

        // 4. Two terrain-conforming FoldMist creeping ground-fog shrouds reusing polar sample heights (ZERO extra raycasts!).
        BuildCreepingFogShrouds(zone, center, rawY, alpha, age);

        // 5. Scatter 45-60 GPU-instanced AnyMachine 3D grounded basalt tectonic slab clusters (buried skirts, 3 draw calls total!).
        BuildGroundedBleedSlabs(zone, center, rawY, hitNormals, valid, paved);

        // 6. Breach epicenter low-drifting SmokeFx.Puff ground mist + rising void-ash motes.
        if (zone == breach && !Application.isBatchMode)
            BuildEpicenterGroundFogFx(zone, center, rawY[0]);

        // Floating markers over claimed airbases, high enough to leave the runway free.
        if (zone != breach && zone.MarkerRoot == null)
            SpawnBleedPrisms(zone, center);

        void AddTri(int a, int b, int c)
        {
            if (alpha[a] <= 0.002f && alpha[b] <= 0.002f && alpha[c] <= 0.002f) return;
            float min = Mathf.Min(vertices[a].y, Mathf.Min(vertices[b].y, vertices[c].y));
            float max = Mathf.Max(vertices[a].y, Mathf.Max(vertices[b].y, vertices[c].y));
            if (max - min > 80f) return;
            triangles.Add(a); triangles.Add(b); triangles.Add(c);
        }
    }

    private static void SamplePolarVertex(
        int idx, float dx, float dz, Vector3 center, float seaLocal, GlobalPosition zoneCenter,
        float[] rawY, float[] normY, Vector3[] hitNormals, bool[] valid, bool[] paved, Vector2[] uv)
    {
        uv[idx] = new Vector2(zoneCenter.x + dx, zoneCenter.z + dz);
        Vector3 origin = new Vector3(center.x + dx, center.y + 520f, center.z + dz);
        if (Surface(origin, out RaycastHit hit, out bool isPaved) && hit.point.y > Datum.LocalSeaY + 0.4f && hit.normal.y >= 0.34f)
        {
            rawY[idx] = hit.point.y - center.y;
            normY[idx] = hit.normal.y;
            hitNormals[idx] = hit.normal;
            valid[idx] = true;
            paved[idx] = isPaved;
        }
        else
        {
            rawY[idx] = seaLocal;
            normY[idx] = 0f;
            hitNormals[idx] = Vector3.up;
            valid[idx] = false;
            paved[idx] = false;
        }
    }

    private static void BuildCreepingFogShrouds(Zone zone, Vector3 center, float[] polarRawY, float[] polarAlpha, float age)
    {
        if (Application.isBatchMode) return;
        Material lowMat = SpookAssets.OverworldCreepingFogMaterial(lowLayer: true);
        Material highMat = SpookAssets.OverworldCreepingFogMaterial(lowLayer: false);
        if (lowMat == null && highMat == null) return;

        if (lowMat != null)
        {
            zone.FogLowMesh = BuildSubsampledFogMesh("FoldBleedFogLow", zone.Radius, 3.5f, polarRawY, polarAlpha);
            zone.FogLowGo = CreateFogShroudObject("Fold bleed fog low: " + zone.Label, center, zone.FogLowMesh, lowMat,
                age, zone.Radius, out zone.FogLowRenderer, out zone.FogLowBlock);
        }
        if (highMat != null)
        {
            zone.FogHighMesh = BuildSubsampledFogMesh("FoldBleedFogHigh", zone.Radius * 1.06f, 15.0f, polarRawY, polarAlpha);
            zone.FogHighGo = CreateFogShroudObject("Fold bleed fog high: " + zone.Label, center, zone.FogHighMesh, highMat,
                age, zone.Radius * 1.06f, out zone.FogHighRenderer, out zone.FogHighBlock);
        }
    }

    private static Mesh BuildSubsampledFogMesh(string name, float radius, float heightOffset, float[] polarRawY, float[] polarAlpha)
    {
        int vertCount = 1 + MistRings * MistSlices;
        var verts = new Vector3[vertCount];
        var uvs = new Vector2[vertCount];
        var cols = new Color[vertCount];
        var tris = new List<int>(MistSlices * 3 + (MistRings - 1) * MistSlices * 6);

        verts[0] = new Vector3(0f, polarRawY[0] + heightOffset, 0f);
        uvs[0] = new Vector2(0.5f, 0.5f);
        cols[0] = new Color(1f, 1f, 1f, polarAlpha[0]);

        for (int mr = 0; mr < MistRings; mr++)
        {
            int pr = Mathf.Min(PolarRings - 1, mr * 2 + 1);
            float ringFrac = (pr + 1) / (float)PolarRings;
            float rad = radius * Mathf.Pow(ringFrac, 1.30f);
            float edgeFade = mr >= MistRings - 3 ? Mathf.Clamp01((MistRings - 1 - mr) / 2.5f) : 1f;
            for (int ms = 0; ms < MistSlices; ms++)
            {
                int ps = (ms * 2) % PolarSlices;
                int pIdx = 1 + pr * PolarSlices + ps;
                int mIdx = 1 + mr * MistSlices + ms;
                float ang = ms * (Mathf.PI * 2f / MistSlices);
                float dx = Mathf.Cos(ang) * rad;
                float dz = Mathf.Sin(ang) * rad;
                verts[mIdx] = new Vector3(dx, polarRawY[pIdx] + heightOffset, dz);
                uvs[mIdx] = new Vector2(0.5f + 0.5f * (dx / radius), 0.5f + 0.5f * (dz / radius));
                cols[mIdx] = new Color(1f, 1f, 1f, polarAlpha[pIdx] * edgeFade);
            }
        }

        for (int ms = 0; ms < MistSlices; ms++)
        {
            int next = (ms + 1) % MistSlices;
            tris.Add(0); tris.Add(1 + next); tris.Add(1 + ms);
        }
        for (int mr = 0; mr < MistRings - 1; mr++)
        {
            int rowA = 1 + mr * MistSlices;
            int rowB = 1 + (mr + 1) * MistSlices;
            for (int ms = 0; ms < MistSlices; ms++)
            {
                int next = (ms + 1) % MistSlices;
                tris.Add(rowA + ms); tris.Add(rowA + next); tris.Add(rowB + next);
                tris.Add(rowA + ms); tris.Add(rowB + next); tris.Add(rowB + ms);
            }
        }

        var mesh = new Mesh { name = name };
        mesh.vertices = verts;
        mesh.uv = uvs;
        mesh.colors = cols;
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    private static GameObject CreateFogShroudObject(
        string name, Vector3 center, Mesh mesh, Material mat, float age, float radius,
        out MeshRenderer mr, out MaterialPropertyBlock mpb)
    {
        var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
        go.transform.SetParent(Datum.origin, false);
        go.transform.position = center;
        go.GetComponent<MeshFilter>().sharedMesh = mesh;
        mr = go.GetComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mpb = new MaterialPropertyBlock();
        mpb.SetFloat(AgeId, age);
        mpb.SetFloat(DurationId, GrowthDuration);
        mpb.SetFloat(RadiusId, radius);
        mpb.SetFloat(StrengthId, 1f);
        mr.SetPropertyBlock(mpb);
        return go;
    }

    private static void BuildGroundedBleedSlabs(
        Zone zone, Vector3 center, float[] polarRawY, Vector3[] hitNormals, bool[] valid, bool[] paved)
    {
        zone.SlabBuckets = new[] { new List<SlabInstance>(36), new List<SlabInstance>(36), new List<SlabInstance>(36) };
        int targetCount = zone == breach ? 88 : 34;
        uint seed = unchecked((uint)Mathf.RoundToInt(zone.Center.x * 3.1f) ^ (uint)Mathf.RoundToInt(zone.Center.z * 7.3f) ^ 0xB1EE051Au);

        for (int i = 0; i < targetCount; i++)
        {
            // Four rocks in five stand in the middle, the rest are strewn outward.
            float u = NextRand01(ref seed);
            float normR = i < (targetCount * 8) / 10
                ? Mathf.Lerp(0.04f, 0.48f, Mathf.Pow(u, 0.88f))
                : Mathf.Lerp(0.48f, 0.84f, u);
            int pr = Mathf.Clamp(Mathf.RoundToInt(Mathf.Pow(normR, 1f / 1.30f) * PolarRings) - 1, 0, PolarRings - 1);
            int ps = (int)(NextRand01(ref seed) * PolarSlices) % PolarSlices;
            int idx = 1 + pr * PolarSlices + ps;
            if (!valid[idx] || paved[idx]) continue;

            float ringFrac = (pr + 1) / (float)PolarRings;
            float rad = zone.Radius * Mathf.Pow(ringFrac, 1.30f);
            float ang = ps * (Mathf.PI * 2f / PolarSlices);
            Vector3 localPos = new Vector3(Mathf.Cos(ang) * rad, polarRawY[idx] + 0.15f, Mathf.Sin(ang) * rad);
            Vector3 worldPos = center + localPos;
            if (zone != breach && GroundPlacement.ObstructsAirfield(worldPos, 24f)) continue;

            // Align base to local terrain slope normal + deterministic yaw so buried -1.15 skirt seats deep into hillsides.
            Quaternion slopeAlign = Quaternion.FromToRotation(Vector3.up, hitNormals[idx]);
            Quaternion rot = slopeAlign * Quaternion.Euler(0f, NextRand01(ref seed) * 360f, 0f);
            float coreScale = Mathf.Lerp(1.22f, 0.68f, normR);
            float sx = Mathf.Lerp(24f, 46f, NextRand01(ref seed)) * coreScale;
            float sz = Mathf.Lerp(20f, 42f, NextRand01(ref seed)) * coreScale;
            float sy = Mathf.Lerp(11.0f, 24.0f, NextRand01(ref seed)) * coreScale;

            int variant = normR > 0.52f ? 2 : (i % 3);
            zone.SlabBuckets[variant].Add(new SlabInstance(localPos, rot, new Vector3(sx, sy, sz), normR));
        }

        zone.SlabMatrices = new Matrix4x4[3][];
        for (int v = 0; v < 3; v++)
            zone.SlabMatrices[v] = new Matrix4x4[zone.SlabBuckets[v].Count];
    }

    private static void RenderBleedSlabs(Zone zone, float age)
    {
        if (Application.isBatchMode || zone.Ground == null || zone.SlabBuckets == null || zone.SlabMatrices == null) return;
        Material[] mats = SpookAssets.OverworldSurfaceMaterials;
        if (mats == null || mats.Length == 0 || mats[0] == null) return;
        Material slabMat = mats[0];
        bool instanced = SystemInfo.supportsInstancing && slabMat.enableInstancing;

        Matrix4x4 zoneWorld = zone.Ground.transform.localToWorldMatrix;
        float progress = Mathf.Clamp01(age / GrowthDuration);

        for (int v = 0; v < 3; v++)
        {
            List<SlabInstance> bucket = zone.SlabBuckets[v];
            int total = bucket.Count;
            if (total == 0) continue;
            Matrix4x4[] arr = zone.SlabMatrices[v];
            int shown = 0;
            for (int i = 0; i < total; i++)
            {
                SlabInstance slab = bucket[i];
                float t = Mathf.Clamp01((progress - slab.AppearFrac * 0.84f) / 0.18f);
                if (t <= 0.005f) continue;
                float eased = t * t * (3f - 2f * t);
                float sinkY = Mathf.Lerp(-1.1f * slab.Scale.y, 0f, eased);
                arr[shown++] = zoneWorld * Matrix4x4.TRS(slab.LocalPos + new Vector3(0f, sinkY, 0f), slab.LocalRot, slab.Scale);
            }
            if (shown == 0) continue;
            Mesh mesh = FoldMeshKit.BleedSlab(v);
            if (instanced)
                Graphics.DrawMeshInstanced(mesh, 0, slabMat, arr, shown, null, ShadowCastingMode.On, false, 0);
            else
                for (int i = 0; i < shown; i++)
                    Graphics.DrawMesh(mesh, arr[i], slabMat, 0, null, 0, null, ShadowCastingMode.On, false);
        }
    }

    private static void BuildEpicenterGroundFogFx(Zone zone, Vector3 center, float centerRawY)
    {
        zone.EpicenterFxRoot = new GameObject("FoldBleedGroundFogFx");
        zone.EpicenterFxRoot.transform.SetParent(Datum.origin, false);
        zone.EpicenterFxRoot.transform.position = center + new Vector3(0f, centerRawY + 10f, 0f);

        // Sparse rising obsidian ash & subtle cold cyan motes drifting out of the fractured core
        // (creeping ground fog is handled cleanly by the dual terrain-conforming FoldMist shrouds without blinding smoke walls).
        try
        {
            ParticleSystem ash = RadGhostLook.NewEmbers("BleedVoidAsh", zone.EpicenterFxRoot.transform, 1f, 44, VoidAshGradient);
            ash.gameObject.SetActive(false);
            ParticleSystem.MainModule main = ash.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(4.5f, 8.0f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(2.0f, 6.0f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.9f, 2.4f);
            ParticleSystem.ShapeModule shape = ash.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Circle;
            shape.radius = Mathf.Min(zone.Radius * 0.36f, 260f);
            shape.rotation = new Vector3(90f, 0f, 0f);
            ParticleSystem.VelocityOverLifetimeModule vel = ash.velocityOverLifetime;
            vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(-2f, 2f);
            vel.y = new ParticleSystem.MinMaxCurve(5f, 14f);
            vel.z = new ParticleSystem.MinMaxCurve(-2f, 2f);
            ParticleSystem.EmissionModule emission = ash.emission;
            emission.rateOverTime = 8f * FxBus.Scales.Particles;
            ash.gameObject.SetActive(true);
            ash.Play();
        }
        catch (Exception e) { Plugin.Logger.LogWarning("[Spooktober] Bleed void ash: " + e.Message); }
    }

    private static Gradient VoidAshGradient
    {
        get
        {
            if (voidAshGrad != null) return voidAshGrad;
            voidAshGrad = new Gradient();
            voidAshGrad.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(0.28f, 0.34f, 0.44f), 0f),
                    new GradientColorKey(new Color(0.49f, 0.83f, 0.99f), 0.55f),
                    new GradientColorKey(new Color(0.16f, 0.20f, 0.32f), 1f)
                },
                new[]
                {
                    new GradientAlphaKey(0f, 0f),
                    new GradientAlphaKey(0.55f, 0.20f),
                    new GradientAlphaKey(0f, 1f)
                });
            return voidAshGrad;
        }
    }

    private static float NextRand01(ref uint state)
    {
        unchecked
        {
            state = state * 1664525u + 1013904223u;
            return ((state >> 8) & 0x00FFFFFFu) / 16777215f;
        }
    }

    private static void SpawnBleedPrisms(Zone zone, Vector3 center)
    {
        Mesh prismMesh = FoldMeshKit.BleedPrism;
        Material[] mats = SpookAssets.OverworldSurfaceMaterials;
        if (prismMesh == null || mats == null || mats.Length < 2 || mats[0] == null) return;

        zone.MarkerRoot = new GameObject("Fold bleed prisms: " + zone.Label);
        zone.MarkerRoot.transform.SetParent(Datum.origin, false);
        zone.MarkerRoot.transform.position = center;

        var prisms = new Transform[PrismsPerBase];
        var baseYs = new float[PrismsPerBase];
        var phases = new float[PrismsPerBase];
        var pairMats = new[] { mats[0], mats[1] != null ? mats[1] : mats[0] };

        for (int i = 0; i < PrismsPerBase; i++)
        {
            float angle = (i * 120f + 22f) * Mathf.Deg2Rad;
            float dist = i == 0 ? 0f : Mathf.Min(zone.Radius * 0.42f, 340f);
            float height = i == 0 ? 115f : 86f + i * 14f;
            float scale = i == 0 ? 28f : 18f;

            var go = new GameObject("BleedPrism_" + i, typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(zone.MarkerRoot.transform, false);
            go.transform.localPosition = new Vector3(Mathf.Cos(angle) * dist, height, Mathf.Sin(angle) * dist);
            go.transform.localScale = Vector3.one * scale;
            go.GetComponent<MeshFilter>().sharedMesh = prismMesh;
            MeshRenderer mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterials = pairMats;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;

            prisms[i] = go.transform;
            baseYs[i] = height;
            phases[i] = i * 2.1f;
        }
        zone.Prisms = prisms;
        zone.PrismBaseY = baseYs;
        zone.PrismPhase = phases;
    }

    internal static bool Surface(Vector3 from, out RaycastHit hit, out bool paved)
    {
        hit = default;
        paved = false;
        for (int i = 0; i < 8 && Physics.Raycast(from, Vector3.down, out hit, 2000f, PhysicsLayers.StaticsMask,
                 QueryTriggerInteraction.Ignore); i++)
        {
            if (hit.collider != null)
            {
                if (GameAssets.i == null || hit.collider.sharedMaterial == GameAssets.i.terrainMaterial) return true;
                if (IsRoadSurface(hit.collider)) { paved = true; return true; }
            }
            from = hit.point + Vector3.down * 0.05f;
        }
        return false;
    }

    private static bool IsRoadSurface(Collider collider)
    {
        if (!(collider is MeshCollider road) || road.GetComponentInParent<Building>() != null) return false;
        string meshName = road.sharedMesh != null ? road.sharedMesh.name : "";
        if (meshName.Contains("_roads", StringComparison.OrdinalIgnoreCase) ||
            meshName.Contains("decalRoads", StringComparison.OrdinalIgnoreCase)) return true;
        if (!road.TryGetComponent<Renderer>(out var renderer) || renderer.sharedMaterials == null) return false;
        foreach (Material material in renderer.sharedMaterials)
            if (material != null && (material.name.StartsWith("road_", StringComparison.OrdinalIgnoreCase) ||
                material.name.StartsWith("asphalt", StringComparison.OrdinalIgnoreCase))) return true;
        return false;
    }

    private static void RemoveGround(Zone zone)
    {
        if (zone.MarkerRoot != null) UnityEngine.Object.Destroy(zone.MarkerRoot);
        if (zone.EpicenterFxRoot != null) UnityEngine.Object.Destroy(zone.EpicenterFxRoot);
        if (zone.FogLowGo != null) UnityEngine.Object.Destroy(zone.FogLowGo);
        if (zone.FogHighGo != null) UnityEngine.Object.Destroy(zone.FogHighGo);
        if (zone.FogLowMesh != null) UnityEngine.Object.Destroy(zone.FogLowMesh);
        if (zone.FogHighMesh != null) UnityEngine.Object.Destroy(zone.FogHighMesh);
        if (zone.Ground != null) UnityEngine.Object.Destroy(zone.Ground);
        if (zone.Mesh != null) UnityEngine.Object.Destroy(zone.Mesh);
        zone.MarkerRoot = null;
        zone.EpicenterFxRoot = null;
        zone.FogLowGo = zone.FogHighGo = null;
        zone.FogLowMesh = zone.FogHighMesh = null;
        zone.FogLowRenderer = zone.FogHighRenderer = null;
        zone.FogLowBlock = zone.FogHighBlock = null;
        zone.SlabBuckets = null;
        zone.SlabMatrices = null;
        zone.Prisms = null;
        zone.PrismBaseY = null;
        zone.PrismPhase = null;
        zone.Ground = null;
        zone.Mesh = null;
        zone.Renderer = null;
        zone.Block = null;
    }

    internal static void Clear(bool restoreOwnership = true)
    {
        for (int i = 0; i < Active.Count; i++)
        {
            Zone zone = Active[i];
            if (restoreOwnership)
                try { Restore(zone); }
                catch (Exception error) { Plugin.Logger.LogError("[Spooktober] Fold territory restore " + zone.Label + ": " + error); }
            RemoveGround(zone);
        }
        Active.Clear();
        Bases.Clear();
        Owners.Clear();
        breach = null;
        next = previous = 0f;
        Count = Captured = Liberated = 0;
        HellArmy.RecolourIcons(force: true);
    }
}
