using System;
using System.Collections.Generic;
using NuclearOption.SavedMission;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

internal static class HellDimension
{
    private const float CollapseSeconds = 3.5f;
    private static readonly int SkyIntensityId = Shader.PropertyToID("_Intensity");
    private static readonly int SkyLightningId = Shader.PropertyToID("_Lightning");
    private static readonly int GroundLavaIntensityId = Shader.PropertyToID("_LavaIntensity");
    private static readonly string[] GuardKeys = { "MBT1", "Linebreaker_IFV", "SPAAG1", "AFV8_SAM" };
    private static readonly string[] InterceptorHints = { "Vortex", "Revoker", "Ifrit" };

    private static readonly List<Unit> anchors = new List<Unit>(), guards = new List<Unit>();
    private static readonly List<Vector3> anchorLocals = new List<Vector3>();
    private static readonly List<GameObject> beacons = new List<GameObject>();
    private static readonly List<(float x, float z)> airbaseScratch = new List<(float x, float z)>();
    private static readonly Dictionary<Renderer, bool> concealed = new Dictionary<Renderer, bool>();
    private static readonly Dictionary<Renderer, bool> concealedClouds = new Dictionary<Renderer, bool>();
    private static readonly Dictionary<Renderer, bool> concealedOverworld = new Dictionary<Renderer, bool>();
    private static readonly List<(Terrain Terrain, bool Heightmap, bool Trees)> concealedTerrains = new List<(Terrain, bool, bool)>();
    private static readonly List<Renderer> rendererScan = new List<Renderer>();
    private static readonly Dictionary<Unit, (bool Active, bool Enabled)> suspendedUnits = new Dictionary<Unit, (bool, bool)>();

    private static GameObject root, sky;
    private static Mesh groundMesh, skyMesh;
    private static Material groundMaterial, skyMaterial;
    private static HellGrowth.Handle growth;
    private static HellPortal exit;
    private static Aircraft traveller;
    private static GlobalPosition returnAt;
    private static Quaternion returnHeading;
    private static float nextFeed, nextWarning, lastTransitionAt = float.NegativeInfinity;
    private static float collapseEnd, nextCollapsePulse;
    private static int announcedBroken;

    internal static bool Inside { get; private set; }
    internal static bool Built => root != null;
    internal static GlobalPosition Center => root != null ? root.transform.position.ToGlobalPosition() : default;
    internal static GlobalPosition ExitPosition => exit != null && exit.Alive ? exit.Root.transform.position.ToGlobalPosition() : default;
    internal static bool Collapsing => collapseEnd > 0f;

    internal static bool ContainsCamera(Camera camera)
    {
        if (!Inside || root == null || camera == null) return false;
        Vector3 at = root.transform.InverseTransformPoint(camera.transform.position);
        float radius = HellRules.DimensionRadius + 500f;
        return at.y > -500f && at.y < HellRules.DimensionCeiling && at.x * at.x + at.z * at.z < radius * radius;
    }

    internal static bool Suspended => Built && !root.activeSelf;
    internal static int HiddenCloudRenderers => concealedClouds.Count;
    internal static int Broken { get; private set; }
    internal static int Remaining => Built ? HellRules.Anchors - Broken : 0;
    internal static IReadOnlyList<Unit> Anchors => anchors;
    internal static bool IsSurface(Collider collider) => root != null && collider != null && collider.transform.IsChildOf(root.transform);

    internal static bool Enter(HellPortal gate)
    {
        float now = Time.time;
        if (Inside || gate == null || !gate.Alive || now - lastTransitionAt < HellRules.ReentryCooldown) return false;
        if (!GameManager.GetLocalAircraft(out Aircraft host) || host == null || host.disabled) return false;

        traveller = host;
        Vector3 gatePos = gate.Root.transform.position;
        Vector3 gateFwd = MissionUnitOps.Flat(gate.Root.transform.forward);
        returnAt = (gatePos + gateFwd * 750f + Vector3.up * 600f).ToGlobalPosition();
        returnHeading = Quaternion.LookRotation(gateFwd, Vector3.up);
        try
        {
            if (!Built) Build(gatePos);
            SetSuspended(false);
            if (sky != null) sky.SetActive(true);
            SetVisible(true);
            Inside = true;
            lastTransitionAt = now;
            nextWarning = now + 45f;
            nextFeed = 0f;
            CacheAndHideNativeClouds();
            CacheAndHideOverworld();

            Vector3 entryLocal = new Vector3(-850f, 760f, -HellRules.DimensionRadius * 0.56f);
            Quaternion entryHeading = Quaternion.LookRotation(new Vector3(0.18f, 0f, 1f).normalized, Vector3.up);
            Move(host, root.transform.TransformPoint(entryLocal), entryHeading);
            FallenAce.Announce("HELL CALDERA · BREAK THE THREE RIFT ANCHORS");
            FallenAce.Announce("DIVE INTO THE SOUTH RIFT TO RETREAT");
            SpookAudio.Play(SpookAudio.Gate, 1f);
            return true;
        }
        catch (Exception e)
        {
            Plugin.Logger.LogError("[Spooktober] Hell dimension entry: " + e);
            Clear(true);
            FallenAce.Announce("THE RIFT REJECTED YOU");
            return false;
        }
    }

    internal static void Frame(float now)
    {
        if (!Built) return;

        Broken = 0;
        for (int i = 0; i < anchors.Count; i++)
        {
            bool alive = anchors[i] != null && !anchors[i].disabled;
            if (!alive) Broken++;
            if (i < beacons.Count && beacons[i] != null && beacons[i].activeSelf != alive)
            {
                beacons[i].SetActive(alive);
                if (!alive) BurstAt(beacons[i].transform.position);
            }
        }

        if (Broken > announcedBroken)
        {
            announcedBroken = Broken;
            OnAnchorEscalation(now, Broken);
        }

        if (collapseEnd > 0f)
        {
            if (now >= collapseEnd)
            {
                collapseEnd = 0f;
                HellGate.Close(true);
                return;
            }
            if (now >= nextCollapsePulse)
            {
                nextCollapsePulse = now + 0.7f;
                if (exit != null && exit.Alive) exit.Shockwave();
                Camera cam = WorldEffectCamera.Main;
                Vector3 focus = cam != null ? cam.transform.position : root.transform.position;
                WorldEffectCamera.Shake(focus, 40000f, 1.8f);
                BurstAt(focus + Vector3.down * 40f);
            }
        }

        if (!Inside) return;
        if (traveller == null || traveller.disabled || !GameManager.GetLocalAircraft(out Aircraft current) || current != traveller)
        {
            Leave(false);
            return;
        }

        if (now >= nextFeed)
        {
            nextFeed = now + 1f;
            GameManager.GetLocalHQ(out FactionHQ mine);
            for (int i = 0; i < anchors.Count; i++) MissionUnitOps.FeedTracking(mine, anchors[i]);
            for (int i = 0; i < guards.Count; i++) MissionUnitOps.FeedTracking(mine, guards[i]);
            MissionUnitOps.FeedTracking(HellSide.Side.HQ, traveller);
        }

        Vector3 local = root.transform.InverseTransformPoint(traveller.transform.position);
        if (local.y < -150f || new Vector2(local.x, local.z).magnitude > HellRules.DimensionRadius + 500f)
        {
            Leave(true);
            FallenAce.Announce("THE CALDERA CASTS YOU OUT · THE INVASION CONTINUES");
            return;
        }

        if (now >= nextWarning)
        {
            nextWarning = now + 45f;
            FallenAce.Announce("HELL · " + Remaining + " RIFT ANCHORS REMAIN");
        }

        if (exit != null && exit.Alive && now - lastTransitionAt >= HellRules.ReentryCooldown)
        {
            Vector3 rel = traveller.transform.position - exit.Root.transform.position;
            if (HellRules.EnteredRift(rel.y, new Vector2(rel.x, rel.z).magnitude, exit.Radius))
            {
                Leave(true);
                FallenAce.Announce("BACK THROUGH THE RIFT · THE INVASION CONTINUES");
            }
        }
    }

    private static void OnAnchorEscalation(float now, int brokenCount)
    {
        Vector3 focus = traveller != null ? traveller.transform.position : root.transform.position;
        if (brokenCount == 1)
        {
            SpawnInterceptors(1);
            WorldEffectCamera.Shake(focus, 30000f, 1.2f);
            FallenAce.Announce("RIFT ANCHOR SHATTERED · HELLFIRE INTERCEPTOR INBOUND · 2 REMAIN");
        }
        else if (brokenCount == 2)
        {
            SpawnInterceptors(2);
            WorldEffectCamera.Shake(focus, 30000f, 1.6f);
            SetCalderaPulse(1.6f, 1.8f, 4.4f);
            FallenAce.Announce("SECOND ANCHOR BROKEN · CALDERA DESTABILIZING · 1 REMAINS");
        }
        else if (HellRules.DimensionWon(brokenCount) && collapseEnd <= 0f)
        {
            collapseEnd = now + CollapseSeconds;
            nextCollapsePulse = now;
            SetCalderaPulse(2.4f, 3.0f, 5.8f);
            FallenAce.Announce("ALL RIFT ANCHORS DESTROYED · CALDERA COLLAPSING");
        }
    }

    private static void SetCalderaPulse(float skyIntensity, float lightning, float lavaIntensity)
    {
        if (skyMaterial != null)
        {
            if (skyMaterial.HasProperty(SkyIntensityId)) skyMaterial.SetFloat(SkyIntensityId, skyIntensity);
            if (skyMaterial.HasProperty(SkyLightningId)) skyMaterial.SetFloat(SkyLightningId, lightning);
        }
        if (groundMaterial != null && groundMaterial.HasProperty(GroundLavaIntensityId))
            groundMaterial.SetFloat(GroundLavaIntensityId, lavaIntensity);
    }

    private static void Build(Vector3 gateWorld)
    {
        root = new GameObject("Hell Dimension");
        if (Datum.origin != null) root.transform.SetParent(Datum.origin, false);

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
        GlobalPosition gateGlobal = gateWorld.ToGlobalPosition();
        HellRules.PickFarCorner(span.x, span.y, gateGlobal.x, gateGlobal.z, airbaseScratch, HellRules.DimensionRadius,
            out float cx, out float cz);

        Vector3 cornerLocal = new GlobalPosition(cx, 0f, cz).ToLocalPosition();
        float maxCornerTerrainY = ProbeMaxCornerTerrain(cornerLocal);
        cornerLocal.y = Mathf.Clamp(
            Mathf.Max(Datum.LocalSeaY + 120f, maxCornerTerrainY + 140f),
            Datum.LocalSeaY + 120f,
            Datum.LocalSeaY + 1800f);
        root.transform.position = cornerLocal;

        Broken = announcedBroken = 0;
        collapseEnd = nextCollapsePulse = 0f;

        groundMaterial = SpookAssets.GroundMaterial();
        if (groundMaterial == null) throw new InvalidOperationException("Hell ground surface is unavailable");
        if (groundMaterial.HasProperty(GroundLavaIntensityId)) groundMaterial.SetFloat(GroundLavaIntensityId, 3.2f);

        BuildGround();
        Physics.SyncTransforms();
        BuildSky();

        Vector3 exitLocal = new Vector3(0f, 0f, -HellRules.DimensionRadius * 0.62f);
        Vector3 exitAt = Surface(root.transform.TransformPoint(exitLocal)) + Vector3.up * 3f;
        exit = HellPortal.Spawn(exitAt, Quaternion.identity, 140f);
        exit.IsDimensionExit = true;
        exit.Shockwave();

        VehicleDefinition anchorDef = FindVehicle("SPAAG1", "AFV8_SAM", "MBT1");
        if (anchorDef == null) throw new InvalidOperationException("No native damageable anchor prefab");
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner == null || HellSide.Side.HQ == null) throw new InvalidOperationException("No server spawner or HELL HQ");

        anchorLocals.Clear();
        float anchorR = HellRules.DimensionRadius * 0.42f;
        for (int i = 0; i < HellRules.Anchors; i++)
        {
            float angle = (i * 120f + 30f) * Mathf.Deg2Rad;
            Vector3 anchorLocal = new Vector3(Mathf.Cos(angle) * anchorR, 0f, Mathf.Sin(angle) * anchorR);
            anchorLocals.Add(anchorLocal);

            Vector3 at = Surface(root.transform.TransformPoint(anchorLocal)) + Vector3.up;
            Unit anchor = spawner.SpawnVehicle(anchorDef.unitPrefab, at.ToGlobalPosition(), Quaternion.Euler(0f, i * 120f, 0f),
                Vector3.zero, HellSide.Side.HQ, "HELL:RIFT-ANCHOR:" + (i + 1), 1f, true, null);
            if (anchor == null) throw new InvalidOperationException("Anchor " + i + " failed to spawn");
            anchors.Add(anchor);
            anchor.NetworkunitName = "RIFT ANCHOR " + (i + 1);
            if (anchor is GroundVehicle vehicle) vehicle.SetHoldPosition(true);
            HellArmy.Enlist(anchor);
            beacons.Add(BuildAnchorCrown(at, i));
            SpawnAnchorPerimeter(spawner, at, i);
        }

        Physics.SyncTransforms();
        growth = HellGrowth.CreateHell(root.transform, 666, HellRules.DimensionRadius, exitLocal, anchorLocals);
    }

    private static float ProbeMaxCornerTerrain(Vector3 centerLocal)
    {
        float maxY = Datum.LocalSeaY;
        ProbePoint(centerLocal, ref maxY);
        float rInner = HellRules.DimensionRadius * 0.42f;
        float rOuter = HellRules.DimensionRadius * 0.80f;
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

    private static void SpawnAnchorPerimeter(Spawner spawner, Vector3 centerWorld, int anchorIndex)
    {
        for (int j = 0; j < 3; j++)
        {
            string key = GuardKeys[(anchorIndex + j) % GuardKeys.Length];
            VehicleDefinition def = FindVehicle(key, "MBT1", "SPAAG1");
            if (def == null) continue;
            float angle = (anchorIndex * 120f + j * 120f + 15f) * Mathf.Deg2Rad;
            Vector3 outward = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            Vector3 guardAt = Surface(centerWorld + outward * 185f) + Vector3.up;
            Quaternion facing = Quaternion.LookRotation(outward, Vector3.up);
            Unit guard = spawner.SpawnVehicle(def.unitPrefab, guardAt.ToGlobalPosition(), facing,
                Vector3.zero, HellSide.Side.HQ, "HELL:ANCHOR-GUARD:" + anchorIndex + ":" + j, 1f, true, null);
            if (guard == null) continue;
            guards.Add(guard);
            if (guard is GroundVehicle held) held.SetHoldPosition(true);
            HellArmy.Enlist(guard);
        }

        Mesh arch = SpookAssets.Mesh("hell_arch");
        Mesh spire = SpookAssets.Mesh("hell_spire_a");
        for (int k = 0; k < 4; k++)
        {
            Mesh prop = (k & 1) == 0 ? arch : spire;
            if (prop == null) continue;
            float angle = (anchorIndex * 120f + k * 90f + 45f) * Mathf.Deg2Rad;
            Vector3 pos = Surface(centerWorld + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * 245f);
            Bounds b = prop.bounds;
            float height = (k & 1) == 0 ? 34f : 42f;
            float scale = height / Mathf.Max(0.1f, b.size.y);
            Quaternion rot = Quaternion.Euler(0f, angle * Mathf.Rad2Deg + 90f, 0f);
            Vector3 offset = rot * new Vector3(-b.center.x * scale, -b.min.y * scale - 1.5f, -b.center.z * scale);

            var go = new GameObject((k & 1) == 0 ? "AnchorArch" : "AnchorSpire", typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(root.transform, true);
            go.transform.SetPositionAndRotation(pos + offset, rot);
            go.transform.localScale = Vector3.one * scale;
            go.GetComponent<MeshFilter>().sharedMesh = prop;
            MeshRenderer r = go.GetComponent<MeshRenderer>();
            r.sharedMaterials = prop.subMeshCount <= 2 ? SpookAssets.MatterMaterials2 : SpookAssets.MatterMaterials;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = true;
        }
    }

    private static void SpawnInterceptors(int count)
    {
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        FactionHQ hell = HellSide.Side.HQ;
        if (spawner == null || hell == null || root == null) return;
        AircraftDefinition flyer = FindInterceptor();
        if (flyer == null) return;

        MissionUnitOps.DefaultLoadout(flyer, out Loadout loadout, out _);
        float speed = MissionUnitOps.CruiseSpeed(flyer);
        for (int i = 0; i < count; i++)
        {
            float angle = (Time.time * 47f + i * 180f) * Mathf.Deg2Rad;
            Vector3 localAt = new Vector3(Mathf.Cos(angle) * (HellRules.DimensionRadius * 0.55f), 1100f,
                Mathf.Sin(angle) * (HellRules.DimensionRadius * 0.55f));
            Vector3 worldAt = root.transform.TransformPoint(localAt);
            Vector3 toward = MissionUnitOps.Flat(root.transform.position - worldAt);
            Quaternion facing = Quaternion.LookRotation(toward, Vector3.up);
            try
            {
                Aircraft jet = spawner.SpawnAircraft(null, flyer.unitPrefab, loadout, 1f, default,
                    worldAt.ToGlobalPosition(), facing, toward * speed, null, hell,
                    "HELL:INTERCEPTOR:" + Time.frameCount + ":" + i, 1f, 1f);
                if (jet == null) continue;
                MissionUnitOps.WakeAi(jet);
                guards.Add(jet);
                HellArmy.Enlist(jet);
            }
            catch (Exception e) { Plugin.Logger.LogWarning("[Spooktober] Hell interceptor spawn: " + e.Message); }
        }
    }

    private static VehicleDefinition FindVehicle(params string[] keys)
    {
        if (Encyclopedia.i == null || Encyclopedia.i.vehicles == null) return null;
        for (int k = 0; k < keys.Length; k++)
        {
            string key = keys[k];
            foreach (VehicleDefinition def in Encyclopedia.i.vehicles)
                if (def != null && def.unitPrefab != null && string.Equals(def.jsonKey, key, StringComparison.OrdinalIgnoreCase))
                    return def;
        }
        return null;
    }

    private static AircraftDefinition FindInterceptor()
    {
        if (Encyclopedia.i == null || Encyclopedia.i.aircraft == null) return null;
        AircraftDefinition fallback = null;
        for (int h = 0; h < InterceptorHints.Length; h++)
        {
            string hint = InterceptorHints[h];
            foreach (AircraftDefinition def in Encyclopedia.i.aircraft)
            {
                if (def == null || def.unitPrefab == null || def.unitName == null) continue;
                if (def.unitName.Contains(hint, StringComparison.OrdinalIgnoreCase)) return def;
                if (fallback == null && def.aircraftParameters != null && def.aircraftParameters.takeoffSpeed > 20f)
                    fallback = def;
            }
        }
        return fallback;
    }

    private static GameObject BuildAnchorCrown(Vector3 at, int index)
    {
        var beacon = new GameObject("Rift Anchor Crown " + (index + 1));
        beacon.transform.SetParent(root.transform, true);
        beacon.transform.position = at;

        Mesh anchorMesh = SpookAssets.Mesh("hell_anchor");
        if (anchorMesh != null)
        {
            var pylon = new GameObject("AnchorPylon", typeof(MeshFilter), typeof(MeshRenderer));
            pylon.transform.SetParent(beacon.transform, false);
            Bounds b = anchorMesh.bounds;
            float scale = 45f / Mathf.Max(0.1f, b.size.y);
            pylon.transform.localScale = Vector3.one * scale;
            pylon.transform.localPosition = new Vector3(-b.center.x * scale, -b.min.y * scale - 1.5f, -b.center.z * scale);
            pylon.GetComponent<MeshFilter>().sharedMesh = anchorMesh;
            MeshRenderer r = pylon.GetComponent<MeshRenderer>();
            r.sharedMaterials = anchorMesh.subMeshCount <= 2 ? SpookAssets.MatterMaterials2 : SpookAssets.MatterMaterials;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = true;
        }

        ParticleSystem flame = RadGhostLook.NewEmbers("HellAnchorColumn", beacon.transform, 10f, 320, RadGhostLook.FireColour);
        flame.gameObject.SetActive(false);
        flame.transform.localPosition = Vector3.up * 32f;
        flame.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
        ParticleSystem.MainModule main = flame.main;
        main.startLifetime = 4.5f;
        main.startSpeed = new ParticleSystem.MinMaxCurve(40f, 80f);
        main.startSize = new ParticleSystem.MinMaxCurve(4f, 10f);
        ParticleSystem.ShapeModule shape = flame.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 6f;
        shape.radius = 12f;
        ParticleSystem.EmissionModule emission = flame.emission;
        emission.rateOverTime = 24f * FxBus.Scales.Particles;
        flame.gameObject.SetActive(true);
        flame.Play();
        return beacon;
    }

    private static void BuildGround()
    {
        const int slices = 96, rings = 28;
        float R = HellRules.DimensionRadius;
        var vertices = new Vector3[1 + slices * rings];
        var uv = new Vector2[vertices.Length];
        var colors = new Color[vertices.Length];
        var triangles = new List<int>(slices * rings * 6);

        Vector3 centerWorld = root.transform.position;
        vertices[0] = new Vector3(0f, -6f, 0f);
        uv[0] = new Vector2(centerWorld.x, centerWorld.z);
        colors[0] = new Color(1f, 0.25f, 0f, 1f);

        float exitZ = -0.62f * R;
        float anchorR = 0.42f * R;

        for (int r = 1; r <= rings; r++)
        {
            float rFrac = r / (float)rings;
            float radius = R * rFrac;
            for (int s = 0; s < slices; s++)
            {
                float angle = s * Mathf.PI * 2f / slices;
                float x = Mathf.Cos(angle) * radius;
                float z = Mathf.Sin(angle) * radius;
                int i = 1 + (r - 1) * slices + s;

                float ridge = 1f - Mathf.Abs(Mathf.PerlinNoise(x * 0.00045f + 8f, z * 0.00045f + 17f) * 2f - 1f);
                float detail = Mathf.PerlinNoise(x * 0.0014f + 41f, z * 0.0014f + 53f);
                float basinH = Mathf.Pow(ridge, 5f) * 140f + detail * 24f;

                float rim = Mathf.InverseLerp(0.72f, 1.0f, rFrac);
                float rimNoise = Mathf.PerlinNoise(x * 0.00032f + 31.4f, z * 0.00032f + 19.2f);
                float rimH = rim * rim * (900f + 450f * rimNoise);

                // 3 stepped basalt anchor plateaus at r = 0.42 * R (30, 150, 270 deg)
                float plateauBlend = 0f;
                float channelMask = 0f;
                for (int k = 0; k < 3; k++)
                {
                    float aRad = (k * 120f + 30f) * Mathf.Deg2Rad;
                    float ax = Mathf.Cos(aRad) * anchorR;
                    float az = Mathf.Sin(aRad) * anchorR;
                    float dAnchor = Mathf.Sqrt((x - ax) * (x - ax) + (z - az) * (z - az));
                    plateauBlend = Mathf.Max(plateauBlend, 1f - SmoothRange(180f, 340f, dAnchor));

                    // Molten lava channel from center (0,0) toward anchor azimuth
                    float along = x * Mathf.Cos(aRad) + z * Mathf.Sin(aRad);
                    float across = Mathf.Abs(-x * Mathf.Sin(aRad) + z * Mathf.Cos(aRad));
                    float meander = (Mathf.PerlinNoise(x * 0.0011f + 3.7f, z * 0.0011f + 9.2f) - 0.5f) * 110f;
                    float chanDist = Mathf.Abs(across - meander);
                    if (along > -60f && along < anchorR + 120f)
                    {
                        float endFade = 1f - SmoothRange(anchorR - 140f, anchorR + 100f, along);
                        channelMask = Mathf.Max(channelMask, (1f - SmoothRange(45f, 130f, chanDist)) * endFade);
                    }
                }

                // Central altar caldera pool
                float altarMask = 1f - SmoothRange(160f, 360f, radius);
                float magmaMask = Mathf.Clamp01(Mathf.Max(channelMask, altarMask));

                // Raised entry terrace around exit at z = -0.62 * R
                float dExit = Mathf.Sqrt(x * x + (z - exitZ) * (z - exitZ));
                float terraceBlend = 1f - SmoothRange(210f, 420f, dExit);

                float featureFlatten = Mathf.Clamp01(Mathf.Max(plateauBlend, Mathf.Max(terraceBlend, magmaMask)));
                float height = basinH * (1f - featureFlatten) + rimH
                    + plateauBlend * 32f
                    + terraceBlend * 46f
                    - magmaMask * 14f;

                vertices[i] = new Vector3(x, height, z);
                uv[i] = new Vector2(centerWorld.x + x, centerWorld.z + z);
                float ridgeHighlight = Mathf.Clamp01(Mathf.Pow(ridge, 3f) * 0.85f + plateauBlend * 0.5f);
                float rimAsh = Mathf.Clamp01(Mathf.InverseLerp(0.68f, 0.98f, rFrac));
                colors[i] = new Color(magmaMask, ridgeHighlight, rimAsh, 1f);

                int next = 1 + (r - 1) * slices + (s + 1) % slices;
                if (r == 1) { triangles.Add(0); triangles.Add(next); triangles.Add(i); }
                else
                {
                    int prev = i - slices, prevNext = next - slices;
                    triangles.Add(prev); triangles.Add(next); triangles.Add(i);
                    triangles.Add(prev); triangles.Add(prevNext); triangles.Add(next);
                }
            }
        }

        groundMesh = new Mesh { name = "Hell Caldera Crust" };
        groundMesh.vertices = vertices;
        groundMesh.uv = uv;
        groundMesh.colors = colors;
        groundMesh.SetTriangles(triangles, 0);
        groundMesh.RecalculateNormals();
        groundMesh.RecalculateBounds();

        var floor = new GameObject("Lava Crust", typeof(MeshFilter), typeof(MeshRenderer), typeof(MeshCollider));
        floor.layer = PhysicsLayers.Statics;
        floor.transform.SetParent(root.transform, false);
        floor.GetComponent<MeshFilter>().sharedMesh = groundMesh;
        MeshCollider col = floor.GetComponent<MeshCollider>();
        col.sharedMesh = groundMesh;
        col.sharedMaterial = GameAssets.i != null ? GameAssets.i.terrainMaterial : null;
        MeshRenderer floorRenderer = floor.GetComponent<MeshRenderer>();
        floorRenderer.sharedMaterial = groundMaterial;
        floorRenderer.shadowCastingMode = ShadowCastingMode.Off;
        floorRenderer.receiveShadows = false;
    }

    private static float SmoothRange(float edge0, float edge1, float x) =>
        Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(edge0, edge1, x));

    private static void BuildSky()
    {
        sky = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Object.Destroy(sky.GetComponent<Collider>());
        sky.name = "Hell Dimension Firmament";
        sky.transform.SetParent(root.transform, false);
        sky.transform.localPosition = Vector3.up * 800f;
        sky.transform.localScale = (HellRules.DimensionRadius + 6000f) * 2f * Vector3.one;

        MeshFilter filter = sky.GetComponent<MeshFilter>();
        skyMesh = Object.Instantiate(filter.sharedMesh);
        skyMesh.name = "Hell Inward Firmament";
        int[] triangles = skyMesh.triangles;
        for (int i = 0; i < triangles.Length; i += 3)
            (triangles[i], triangles[i + 1]) = (triangles[i + 1], triangles[i]);
        skyMesh.triangles = triangles;
        skyMesh.RecalculateNormals();
        filter.sharedMesh = skyMesh;

        Shader shader = SpookAssets.HellSky;
        if (shader == null) shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null) shader = Shader.Find("Unlit/Color");
        if (shader == null) shader = SpookAssets.Hellfire;

        skyMaterial = new Material(shader) { name = "Hell Caldera Sky" };
        var color = new Color(.14f, .022f, .016f, 1f);
        if (skyMaterial.HasProperty("_BaseColor")) skyMaterial.SetColor("_BaseColor", color);
        if (skyMaterial.HasProperty("_Color")) skyMaterial.SetColor("_Color", color);
        if (skyMaterial.HasProperty(SkyIntensityId)) skyMaterial.SetFloat(SkyIntensityId, 1f);
        if (skyMaterial.HasProperty(SkyLightningId)) skyMaterial.SetFloat(SkyLightningId, 1f);
        skyMaterial.renderQueue = 2450;

        MeshRenderer renderer = sky.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = skyMaterial;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        sky.SetActive(false);
    }

    private static Vector3 Surface(Vector3 at)
    {
        Vector3 origin = new Vector3(at.x, root != null ? root.transform.position.y + 2000f : at.y + 1500f, at.z);
        for (int i = 0; i < 8 && Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 4500f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore); i++)
        {
            if (IsSurface(hit.collider)) return hit.point;
            origin = hit.point + Vector3.down * 0.05f;
        }
        return at;
    }

    private static void Move(Aircraft aircraft, Vector3 at, Quaternion heading)
    {
        Transform attitude = aircraft.cockpit != null && aircraft.cockpit.xform != null ? aircraft.cockpit.xform : aircraft.transform;
        AircraftParameters parameters = aircraft.GetAircraftParameters();
        float maximum = parameters != null && parameters.maxSpeed > 0f ? Mathf.Clamp(parameters.maxSpeed * .8f, 60f, 300f) : 300f;
        float speed = Mathf.Clamp(aircraft.rb != null ? aircraft.rb.velocity.magnitude : 0f, Mathf.Min(180f, maximum), maximum);
        FallenAce.Relocate(aircraft, at, heading * Quaternion.Inverse(attitude.rotation), heading * Vector3.forward * speed);
        Physics.SyncTransforms();
    }

    internal static void Leave(bool returnPilot)
    {
        if (returnPilot && Inside && traveller != null && !traveller.disabled)
            Move(traveller, returnAt.ToLocalPosition(), returnHeading);
        Inside = false;
        lastTransitionAt = Time.time;
        RestoreNativeClouds();
        RestoreOverworld();
        traveller = null;
        SetSuspended(true);
        SetVisible(false);
        if (sky != null) sky.SetActive(false);
    }

    internal static void Clear(bool returnPilot)
    {
        Leave(returnPilot);
        SetVisible(true);
        if (groundMaterial != null && groundMaterial.HasProperty(GroundLavaIntensityId))
            groundMaterial.SetFloat(GroundLavaIntensityId, 3.2f);

        DestroyUnits(anchors);
        DestroyUnits(guards);
        anchorLocals.Clear();
        beacons.Clear();
        suspendedUnits.Clear();
        growth?.Dispose();
        growth = null;
        exit?.Close(playFx: false);
        exit = null;
        if (root != null) Object.Destroy(root);
        if (groundMesh != null) Object.Destroy(groundMesh);
        if (skyMesh != null) Object.Destroy(skyMesh);
        if (skyMaterial != null) Object.Destroy(skyMaterial);
        root = sky = null;
        groundMesh = skyMesh = null;
        skyMaterial = null;
        groundMaterial = null;
        nextFeed = nextWarning = collapseEnd = nextCollapsePulse = 0f;
        lastTransitionAt = float.NegativeInfinity;
    }

    private static void DestroyUnits(List<Unit> units)
    {
        var networkManager = GameAccess.NetworkManagerOrNull;
        Mirage.ServerObjectManager som = networkManager != null ? networkManager.ServerObjectManager : null;
        for (int i = 0; i < units.Count; i++)
        {
            Unit unit = units[i];
            if (unit != null && unit.Identity != null && unit.Identity.NetId != 0)
            {
                try { if (som != null) som.Destroy(unit.Identity, !unit.Identity.IsSceneObject); }
                catch (Exception e) { Plugin.Logger.LogWarning("[Spooktober] Hell unit cleanup: " + e.Message); }
            }
        }
        units.Clear();
    }

    private static void SetSuspended(bool suspend)
    {
        if (!suspend)
        {
            if (root != null) root.SetActive(true);
            if (exit != null && exit.Root != null) exit.Root.SetActive(true);
            foreach (KeyValuePair<Unit, (bool Active, bool Enabled)> pair in suspendedUnits)
            {
                Unit unit = pair.Key;
                if (unit == null) continue;
                Unit.UnitState state = unit.unitState;
                unit.gameObject.SetActive(pair.Value.Active);
                unit.enabled = pair.Value.Enabled;
                unit.NetworkunitState = state;
            }
            suspendedUnits.Clear();
        }
        else
        {
            SuspendList(anchors);
            SuspendList(guards);
            if (root != null) root.SetActive(false);
            if (exit != null && exit.Root != null) exit.Root.SetActive(false);
        }
        Physics.SyncTransforms();
    }

    private static void SuspendList(List<Unit> units)
    {
        for (int i = 0; i < units.Count; i++)
        {
            Unit unit = units[i];
            if (unit == null || suspendedUnits.ContainsKey(unit)) continue;
            suspendedUnits.Add(unit, (unit.gameObject.activeSelf, unit.enabled));
            unit.enabled = false;
            unit.gameObject.SetActive(false);
        }
    }

    private static void CacheAndHideNativeClouds()
    {
        if (concealedClouds.Count > 0) return;
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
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

    private static void RestoreNativeClouds()
    {
        foreach (KeyValuePair<Renderer, bool> pair in concealedClouds)
            if (pair.Key != null) pair.Key.forceRenderingOff = pair.Value;
        concealedClouds.Clear();
    }

    private static void CacheAndHideOverworld()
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
                if (r == null || (root != null && r.transform.IsChildOf(root.transform))) continue;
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

    private static void SetVisible(bool visible)
    {
        if (visible)
        {
            foreach (KeyValuePair<Renderer, bool> pair in concealed)
                if (pair.Key != null) pair.Key.forceRenderingOff = pair.Value;
            concealed.Clear();
            return;
        }
        if (root != null) Hide(root);
        for (int i = 0; i < anchors.Count; i++) if (anchors[i] != null) Hide(anchors[i].gameObject);
        for (int i = 0; i < guards.Count; i++) if (guards[i] != null) Hide(guards[i].gameObject);

        static void Hide(GameObject target)
        {
            rendererScan.Clear();
            target.GetComponentsInChildren(true, rendererScan);
            for (int i = 0; i < rendererScan.Count; i++)
            {
                Renderer r = rendererScan[i];
                if (r == null) continue;
                if (!concealed.ContainsKey(r)) concealed.Add(r, r.forceRenderingOff);
                r.forceRenderingOff = true;
            }
            rendererScan.Clear();
        }
    }

    private static void BurstAt(Vector3 at)
    {
        try { RadGhostLook.Burst(at, fire: true); }
        catch (Exception e) { Plugin.Logger.LogWarning("[Spooktober] Hell caldera burst: " + e.Message); }
    }

    internal static void Reset()
    {
        Clear(false);
        Broken = announcedBroken = 0;
    }
}
