using System;
using System.Collections.Generic;
using NuclearOption.SavedMission;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

internal static class HellDimension
{
    private const float CollapseSeconds = 3.5f;
    private static readonly int SkyIntensityId = Shader.PropertyToID("_Intensity");
    private static readonly int SkyLightningId = Shader.PropertyToID("_Lightning");
    private const float LavaIntensity = 1.65f;
    private static readonly int GroundLavaIntensityId = Shader.PropertyToID("_LavaIntensity");
    private static readonly string[] GuardKeys = { "MBT1", "Linebreaker_IFV", "SPAAG1", "AFV8_SAM" };
    private static readonly string[] InterceptorHints = { "Vortex", "Revoker", "Ifrit" };

    private static readonly List<Unit> anchors = new List<Unit>(), guards = new List<Unit>();
    private static readonly List<Vector3> anchorLocals = new List<Vector3>();
    private static readonly List<GameObject> beacons = new List<GameObject>();
    private static readonly List<(float x, float z)> airbaseScratch = new List<(float x, float z)>();
    private static readonly Dictionary<Renderer, bool> concealedClouds = new Dictionary<Renderer, bool>();
    private static readonly Dictionary<Renderer, bool> concealedOverworld = new Dictionary<Renderer, bool>();
    private static readonly List<(Terrain Terrain, bool Heightmap, bool Trees)> concealedTerrains = new List<(Terrain, bool, bool)>();
    private static readonly List<Renderer> rendererScan = new List<Renderer>();

    private static GameObject root, sky;
    private static Mesh groundMesh, skyMesh;
    private static Material groundMaterial, skyMaterial;
    private static HellGrowth.Handle growth;
    private static Aircraft traveller;
    private static GlobalPosition returnAt;
    private static Quaternion returnHeading;
    private static float nextFeed, nextWarning;
    private static float collapseEnd, nextCollapsePulse;
    private static int announcedBroken;

    internal static bool Inside { get; private set; }
    internal static bool Built => root != null;
    internal static GlobalPosition Center => root != null ? root.transform.position.ToGlobalPosition() : default;
    internal static bool Collapsing => collapseEnd > 0f;

    internal static bool ContainsCamera(Camera camera)
    {
        if (!Inside || root == null || camera == null) return false;
        Vector3 at = root.transform.InverseTransformPoint(camera.transform.position);
        float radius = HellRules.DimensionRadius + 500f;
        return at.y > -500f && at.y < HellRules.DimensionCeiling && at.x * at.x + at.z * at.z < radius * radius;
    }

    internal static int HiddenCloudRenderers => concealedClouds.Count;
    internal static int Broken { get; private set; }
    internal static int Remaining => Built ? HellRules.Anchors - Broken : 0;
    internal static IReadOnlyList<Unit> Anchors => anchors;
    internal static bool IsSurface(Collider collider) => root != null && collider != null && collider.transform.IsChildOf(root.transform);

    internal static bool Enter(HellPortal gate)
    {
        float now = Time.time;
        if (Inside || gate == null || !gate.Alive) return false;
        if (!GameManager.GetLocalAircraft(out Aircraft host) || host == null || host.disabled) return false;

        traveller = host;
        Vector3 gatePos = gate.Root.transform.position;
        Vector3 gateFwd = MissionUnitOps.Flat(gate.Root.transform.forward);
        returnAt = (gatePos + gateFwd * 750f + Vector3.up * 600f).ToGlobalPosition();
        returnHeading = Quaternion.LookRotation(gateFwd, Vector3.up);
        try
        {
            Build(gatePos);
            SetPropFog(true);
            if (sky != null) sky.SetActive(true);
            Inside = true;
            nextWarning = now + 45f;
            nextFeed = 0f;
            CacheAndHideNativeClouds();
            CacheAndHideOverworld();

            PlaceAtEntry(host);
            FallenAce.Announce("THE RIFT HAS SEALED · BREAK ALL THREE ANCHORS TO ESCAPE");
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
                Camera cam = WorldEffectCamera.Main;
                Vector3 focus = cam != null ? cam.transform.position : root.transform.position;
                WorldEffectCamera.Shake(focus, 40000f, 1.8f);
                BurstAt(focus + Vector3.down * 40f);
            }
        }

        // The seal belongs to the encounter. Keep it through ejection and the gap
        // between seats, then bring the replacement aircraft into the same battle.
        if (!Inside || !GameManager.GetLocalAircraft(out Aircraft current) || current == null || current.disabled) return;
        if (current != traveller)
        {
            traveller = current;
            PlaceAtEntry(current);
            FallenAce.Announce("THE RIFT STILL HOLDS · " + Remaining + " ANCHORS REMAIN");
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
        if (HellRules.TryFold(local.x, local.y, local.z, out var folded))
        {
            Vector3 to = new Vector3(folded.X, folded.Y, folded.Z);
            Vector3 inward = new Vector3(-to.x, 0f, -to.z);
            Quaternion heading = Quaternion.LookRotation(inward.sqrMagnitude > 1f ? inward : Vector3.forward, Vector3.up);
            Move(traveller, root.transform.TransformPoint(to), heading);
            SpookAudio.Play(SpookAudio.Gate, .75f);
            FallenAce.Announce("THE SKY FOLDS BACK · " + Remaining + " ANCHORS REMAIN");
            nextWarning = now + 45f;
            return;
        }

        if (now >= nextWarning)
        {
            nextWarning = now + 45f;
            FallenAce.Announce("HELL · " + Remaining + " RIFT ANCHORS REMAIN");
        }
    }

    private static void PlaceAtEntry(Aircraft aircraft)
    {
        Vector3 entryLocal = new Vector3(-850f, 760f, -HellRules.DimensionRadius * .56f);
        Quaternion entryHeading = Quaternion.LookRotation(new Vector3(.18f, 0f, 1f), Vector3.up);
        Move(aircraft, root.transform.TransformPoint(entryLocal), entryHeading);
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
            SetCalderaPulse(1.35f, 1.8f, 2.4f);
            FallenAce.Announce("SECOND ANCHOR BROKEN · CALDERA DESTABILIZING · 1 REMAINS");
        }
        else if (HellRules.DimensionWon(brokenCount) && collapseEnd <= 0f)
        {
            collapseEnd = now + CollapseSeconds;
            nextCollapsePulse = now;
            SetCalderaPulse(1.9f, 3.0f, 3.6f);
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
        if (groundMaterial.HasProperty(GroundLavaIntensityId)) groundMaterial.SetFloat(GroundLavaIntensityId, LavaIntensity);

        // Lift the ash through the crimson grade without turning the lava into white bands.
        Tint(groundMaterial, "_CharColor", new Color(.11f, .095f, .135f));
        Tint(groundMaterial, "_BasaltColor", new Color(.32f, .29f, .34f));
        Tint(groundMaterial, "_LavaColor", new Color(1f, .245f, .036f));
        Tint(groundMaterial, "_FogColor", new Color(.45f, .125f, .115f));
        if (groundMaterial.HasProperty("_NoiseScale")) groundMaterial.SetFloat("_NoiseScale", .026f);
        BuildGround();
        Physics.SyncTransforms();
        BuildSky();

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
            // shortcut: 0.35 stopped syncing Unit.unitName, so only the host shows this label; send it over NetHub if clients need it.
            anchor.unitName = "RIFT ANCHOR " + (i + 1);
            if (anchor is GroundVehicle vehicle) vehicle.SetHoldPosition(true);
            HellArmy.Enlist(anchor);
            beacons.Add(BuildAnchorCrown(at, i));
            SpawnAnchorPerimeter(spawner, at, i);
        }

        Physics.SyncTransforms();
        growth = HellGrowth.CreateHell(root.transform, 666, HellRules.DimensionRadius, anchorLocals);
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
            float scale = 94f / Mathf.Max(0.1f, b.size.y);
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
        flame.transform.localPosition = Vector3.up * 74f;
        flame.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
        ParticleSystem.MainModule main = flame.main;
        main.startLifetime = 4.5f;
        main.startSpeed = new ParticleSystem.MinMaxCurve(40f, 80f);
        main.startSize = new ParticleSystem.MinMaxCurve(9f, 18f);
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

    private static void Tint(Material material, string property, Color color)
    {
        if (material.HasProperty(property)) material.SetColor(property, color);
    }

    private static void BuildGround()
    {
        // Resolve both banks of the narrowest channel at the anchors, still one 16-bit mesh.
        const int slices = 264, rings = 96;
        float R = HellRules.DimensionRadius;
        var vertices = new Vector3[1 + slices * rings];
        var uv = new Vector2[vertices.Length];
        var colors = new Color[vertices.Length];
        var triangles = new List<int>(slices * rings * 6);

        Vector3 centerWorld = root.transform.position;
        vertices[0] = new Vector3(0f, -14f, 0f);
        uv[0] = new Vector2(centerWorld.x, centerWorld.z);
        colors[0] = new Color(.76f, .25f, 0f, 1f);

        float anchorR = 0.42f * R;

        var directions = new Vector2[HellRules.Anchors];
        for (int k = 0; k < directions.Length; k++)
        {
            float azimuth = (k * 120f + 30f) * Mathf.Deg2Rad;
            directions[k] = new Vector2(Mathf.Cos(azimuth), Mathf.Sin(azimuth));
        }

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
                float crags = Mathf.Clamp01(1f - Mathf.Abs(detail * 2f - 1f));
                float basinH = Mathf.Pow(ridge, 5f) * (92f + 95f * detail) + crags * crags * 37f;

                float rim = SmoothRange(.68f + .1f * ridge, 1f, rFrac);
                float rimNoise = Mathf.PerlinNoise(x * .00053f + 31.4f, z * .00053f + 19.2f);
                float rimH = rim * (380f + 880f * rimNoise + 380f * Mathf.Pow(crags, 6f));

                float plateau = 0f, channel = 0f;
                for (int k = 0; k < directions.Length; k++)
                {
                    Vector2 dir = directions[k];
                    float along = x * dir.x + z * dir.y;
                    if (along < 0f || along > anchorR + 360f) continue;
                    // Keep the cross-stream coordinate signed. Folding it mirrors a bend
                    // into two parallel channels and erases bends on the other bank.
                    float across = z * dir.x - x * dir.y;
                    float end = along - anchorR;
                    float distance = Mathf.Sqrt(end * end + across * across);
                    plateau = Mathf.Max(plateau, 1f - SmoothRange(180f, 350f, distance));

                    float phase = k * 2.1f;
                    float sweep = Mathf.Sin(along * .0026f + phase) * 295f
                        + Mathf.Sin(along * .0068f - phase) * 85f;
                    float bend = sweep * SmoothRange(0f, 650f, along) * SmoothRange(0f, 730f, -end);
                    float width = 145f + 145f * detail;
                    float bank = 1f - SmoothRange(width * .29f, width, Mathf.Abs(across - bend));
                    channel = Mathf.Max(channel, bank * SmoothRange(0f, 210f, -end));
                }

                float pool = 1f - SmoothRange(320f, 510f + detail * 320f, radius);
                float river = Mathf.Max(channel, pool);
                float south = z - HellRules.SouthShelfZ;
                float terrace = 1f - SmoothRange(210f, 420f, Mathf.Sqrt(x * x + south * south));

                // Broken volcanic cones on the basin shoulders. Their spillways and
                // crater lakes use the same height field and material as the rivers.
                float height = Mathf.Lerp(basinH, -14f, river) + rimH;
                float spill = 0f;
                Volcano(x - .38f * R, z - .48f * R, 1390f, 760f, detail, ref height, ref spill);
                Volcano(x + .47f * R, z - .18f * R, 1180f, 540f, detail, ref height, ref spill);
                Volcano(x - .5f * R, z + .28f * R, 1030f, 465f, detail, ref height, ref spill);

                // Fractured vents in the outer slopes share the river shader, keeping
                // the distant glow in the same draw call and off the approach terrace.
                float fracture = Mathf.Abs(ridge - .56f + .18f * (detail - .5f));
                float veins = (1f - SmoothRange(.045f, .17f, fracture)) * SmoothRange(.39f, .65f, rFrac)
                    * (1f - SmoothRange(.87f, .99f, rFrac)) * SmoothRange(.18f, .52f, detail);

                // Flatten the landing sites last and keep the pedestals cool.
                height = Mathf.Lerp(Mathf.Lerp(height, 32f, plateau), 46f, terrace);
                float magmaMask = Mathf.Max(river * (.58f + .35f * detail), Mathf.Max(spill, veins * .69f))
                    * (1f - plateau) * (1f - terrace);

                vertices[i] = new Vector3(x, height, z);
                uv[i] = new Vector2(centerWorld.x + x, centerWorld.z + z);
                float ridgeHighlight = Mathf.Clamp01(Mathf.Pow(ridge, 3f) * 0.85f + plateau * 0.5f);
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

    private static void Volcano(float x, float z, float radius, float summit, float detail, ref float height, ref float spill)
    {
        float distanceSq = x * x + z * z;
        if (distanceSq >= radius * radius) return;
        float r = Mathf.Sqrt(distanceSq) / radius;
        float slope = 1f - SmoothRange(.2f, 1f, r);
        float lake = 1f - SmoothRange(.12f, .28f, r);
        float angle = Mathf.Atan2(z, x);
        float gully = Mathf.Abs(Mathf.Sin(angle * 3f + detail * 1.65f + r));
        float flow = 1f - SmoothRange(.08f, .52f, gully);
        float peak = summit * (.82f + .4f * detail - .16f * flow);
        height = Mathf.Lerp(height, Mathf.Lerp(peak, summit * .73f, lake), slope);
        spill = Mathf.Max(spill, Mathf.Max(lake, flow * (1f - SmoothRange(.66f, .96f, r))) * .87f);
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
        Tint(skyMaterial, "_ZenithColor", new Color(.14f, .085f, .19f));
        Tint(skyMaterial, "_HorizonColor", new Color(.78f, .275f, .105f));
        Tint(skyMaterial, "_EmberColor", new Color(1f, .56f, .16f));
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
        float speed = Mathf.Clamp(aircraft.rb != null ? aircraft.rb.linearVelocity.magnitude : 0f, Mathf.Min(180f, maximum), maximum);
        FallenAce.Relocate(aircraft, at, heading * Quaternion.Inverse(attitude.rotation), heading * Vector3.forward * speed);
        Physics.SyncTransforms();
    }

    internal static void Clear(bool returnPilot)
    {
        if (returnPilot && Inside && traveller != null && !traveller.disabled &&
            GameManager.GetLocalAircraft(out Aircraft current) && current == traveller)
            Move(traveller, returnAt.ToLocalPosition(), returnHeading);
        Inside = false;
        RestoreNativeClouds();
        RestoreOverworld();
        traveller = null;
        SetPropFog(false);
        if (root != null) root.SetActive(false);
        if (groundMaterial != null && groundMaterial.HasProperty(GroundLavaIntensityId))
            groundMaterial.SetFloat(GroundLavaIntensityId, LavaIntensity);

        DestroyUnits(anchors);
        DestroyUnits(guards);
        anchorLocals.Clear();
        beacons.Clear();
        growth?.Dispose();
        growth = null;
        if (root != null) Object.Destroy(root);
        if (groundMesh != null) Object.Destroy(groundMesh);
        if (skyMesh != null) Object.Destroy(skyMesh);
        if (skyMaterial != null) Object.Destroy(skyMaterial);
        root = sky = null;
        groundMesh = skyMesh = null;
        skyMaterial = null;
        groundMaterial = null;
        nextFeed = nextWarning = collapseEnd = nextCollapsePulse = 0f;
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

    private static void SetPropFog(bool inside)
    {
        // The gate and the spires share these materials. Match the floor's haze in
        // the caldera, then return to scene fog when the pilot leaves.
        if (groundMaterial == null || !groundMaterial.HasProperty("_FogDensity")) return;
        float density = inside ? groundMaterial.GetFloat("_FogDensity") : 0f;
        Color fog = groundMaterial.GetColor("_FogColor");
        foreach (Material prop in SpookAssets.MatterMaterials)
        {
            if (prop == null || !prop.HasProperty("_FogDensity")) continue;
            prop.SetFloat("_FogDensity", density);
            prop.SetColor("_FogColor", fog);
        }
    }

    private static void CacheAndHideNativeClouds()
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

    private static void RestoreNativeClouds()
    {
        WeatherState.NativeCloudsHeld = false;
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
