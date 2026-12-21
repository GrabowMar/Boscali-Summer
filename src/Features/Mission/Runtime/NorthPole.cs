using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.Mission.Domain;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Mission.Runtime;

// The North Pole: a pocket opened with the Hell warp (PocketWarp) holding Santa's workshop, a TW-7 in its bay and the
// snowfield the elves come over. The pilot's aircraft waits under the snow, frozen, hidden and silent, until the pilot leaves.
internal static class NorthPole
{
    // Local metres: the workshop (NorthPoleWorkshop) runs along z with its bay door at +z facing the arena.
    private const float FlatRadius = 340f;
    internal static readonly Vector3 WalkerStart = new Vector3(0f, NorthPoleWorkshop.FloorTop + .05f, -90f); // the pilot's feet
    internal static readonly Vector3 MechStart = new Vector3(0f, NorthPoleWorkshop.FloorTop, 6f);
    internal static readonly Vector3 ArenaCenter = new Vector3(0f, 0f, 110f);
    private static readonly string[] MechKeys = { ChristmasRules.MechKey, "AFV8_IFV", "MBT1" };

    private static readonly List<(Rigidbody Body, bool Kinematic)> heldBodies = new List<(Rigidbody, bool)>();
    private static readonly List<(Renderer Renderer, bool Off)> hiddenRenderers = new List<(Renderer, bool)>();
    private static readonly List<(AudioSource Source, bool Mute)> mutedAudio = new List<(AudioSource, bool)>();
    private static readonly List<Object> owned = new List<Object>();

    private static GameObject root;
    private static ParticleSystem snow;
    private static Aircraft traveller;
    private static GlobalPosition returnAt;
    private static Quaternion returnHeading;
    private static bool returnLanded;
    private static float savedThrottle;

    internal static bool Inside { get; private set; }
    internal static Unit Mech { get; private set; }
    internal static bool MechIsStand { get; private set; }
    internal static Transform Root => root != null ? root.transform : null;
    internal static Aircraft Traveller => traveller;

    internal static bool ContainsCamera(Camera camera)
    {
        if (!Inside || root == null || camera == null) return false;
        Vector3 at = root.transform.InverseTransformPoint(camera.transform.position);
        float radius = ChristmasRules.PocketRadius + 400f;
        return at.y > -400f && at.y < 4000f && at.x * at.x + at.z * at.z < radius * radius;
    }

    internal static bool HoldsPilot(Pilot pilot) =>
        Inside && traveller != null && pilot != null && traveller.pilots != null && traveller.pilots.Length > 0 && traveller.pilots[0] == pilot;

    internal static Vector3 World(Vector3 local) => root != null ? root.transform.TransformPoint(local) : local;

    internal static Vector3 Local(Vector3 world) => root != null ? root.transform.InverseTransformPoint(world) : world;

    // Snow height under a world point (the hall floor inside the workshop).
    internal static float GroundY(Vector3 world)
    {
        if (root == null) return world.y;
        Vector3 local = root.transform.InverseTransformPoint(world);
        float y = NorthPoleWorkshop.InHall(local) ? NorthPoleWorkshop.FloorTop : Height(local.x, local.z);
        return root.transform.position.y + y;
    }

    internal static bool Enter(Aircraft aircraft)
    {
        if (Inside || aircraft == null || aircraft.disabled) return false;
        try
        {
            traveller = aircraft;
            returnLanded = aircraft.IsLanded();
            Vector3 at = aircraft.transform.position;
            if (!returnLanded)
            {
                at.y += 250f;
                if (Physics.Raycast(at + Vector3.up * 6000f, Vector3.down, out RaycastHit hit, 14000f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
                    at.y = Mathf.Max(at.y, hit.point.y + 450f);
                at.y = Mathf.Max(at.y, Datum.LocalSeaY + 450f);
            }
            returnAt = at.ToGlobalPosition();
            returnHeading = Quaternion.LookRotation(MissionUnitOps.Flat(aircraft.transform.forward), Vector3.up);

            Build(aircraft.transform.position);
            Inside = true;
            PocketWarp.Conceal(root.transform);
            Stash(aircraft);
            return true;
        }
        catch (Exception e)
        {
            Plugin.Logger.LogError("[Christmas] North Pole entry: " + e);
            Leave(true);
            return false;
        }
    }

    internal static void Frame(float now, float dt)
    {
        if (!Inside) return;
        Camera cam = WorldEffectCamera.Main;
        if (snow != null && cam != null) snow.transform.position = cam.transform.position + Vector3.up * 22f;
        NorthPoleWorkshop.Frame(now, dt);
        NorthPoleNight.Frame(now);
    }

    // The bay shutter rolls up when the rounds start.
    internal static void OpenBay() => NorthPoleWorkshop.OpenBay();

    // The elves at the benches leave them when the rounds start.
    internal static void WakeBenches() => NorthPoleWorkshop.WakeBenches();

    internal static float SnowHeight(float x, float z) => Height(x, z);

    internal static void Leave(bool returnPilot)
    {
        bool wasInside = Inside;
        Inside = false;
        if (traveller != null) Unstash(traveller, returnPilot && wasInside);
        traveller = null;
        PocketWarp.Reveal();
        if (Mech != null)
        {
            try { MissionUnitOps.DespawnUnit(Mech); }
            catch (Exception e) { Plugin.Logger.LogWarning("[Christmas] mech cleanup: " + e.Message); }
        }
        Mech = null;
        MechIsStand = false;
        NorthPoleWorkshop.Clear();
        NorthPoleNight.Clear();
        snow = null;
        if (root != null) Object.Destroy(root);
        root = null;
        foreach (Object o in owned) if (o != null) Object.Destroy(o);
        owned.Clear();
    }

    private static void Build(Vector3 awayFrom)
    {
        root = new GameObject("North Pole");
        if (Datum.origin != null) root.transform.SetParent(Datum.origin, false);
        root.transform.position = PocketWarp.FarCorner(awayFrom, ChristmasRules.PocketRadius, 140f, 1800f);
        BuildGround();
        NorthPoleNight.Build(root.transform);
        NorthPoleWorkshop.Build(root.transform);
        Physics.SyncTransforms();
        SpawnMech();
        BuildSnow();
        NorthPoleWorkshop.ShieldSnow(snow);
    }

    private static float Height(float x, float z)
    {
        float d = Mathf.Sqrt(x * x + z * z);
        if (d <= FlatRadius) return 0f;
        float n = Mathf.PerlinNoise(x * .0021f + 13f, z * .0021f + 7f);
        float dunes = Smooth(FlatRadius, 900f, d) * (18f + 34f * n);
        float rim = Smooth(950f, ChristmasRules.PocketRadius, d) * (260f + 260f * Mathf.PerlinNoise(x * .0045f + 3f, z * .0045f + 41f));
        return dunes + rim;
    }

    private static float Smooth(float a, float b, float x) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, x));

    private static void BuildGround()
    {
        const int rings = 64, slices = 128;
        float R = ChristmasRules.PocketRadius;
        var vertices = new Vector3[1 + rings * slices];
        var uv = new Vector2[vertices.Length];
        var triangles = new List<int>(rings * slices * 6);
        vertices[0] = Vector3.zero;
        for (int r = 1; r <= rings; r++)
        {
            float radius = R * Mathf.Pow(r / (float)rings, 1.5f);
            for (int s = 0; s < slices; s++)
            {
                float angle = s * Mathf.PI * 2f / slices;
                float x = Mathf.Cos(angle) * radius, z = Mathf.Sin(angle) * radius;
                int i = 1 + (r - 1) * slices + s;
                vertices[i] = new Vector3(x, Height(x, z), z);
                uv[i] = new Vector2(x * .05f, z * .05f);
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
        var mesh = new Mesh { name = "North Pole Snowfield" };
        mesh.vertices = vertices;
        mesh.uv = uv;
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        owned.Add(mesh);

        var floor = new GameObject("Snowfield", typeof(MeshFilter), typeof(MeshRenderer), typeof(MeshCollider));
        floor.layer = PhysicsLayers.Statics;
        floor.transform.SetParent(root.transform, false);
        floor.GetComponent<MeshFilter>().sharedMesh = mesh;
        MeshCollider col = floor.GetComponent<MeshCollider>();
        col.sharedMesh = mesh;
        col.sharedMaterial = GameAssets.i != null ? GameAssets.i.terrainMaterial : null;
        MeshRenderer renderer = floor.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = Snowfield();
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = true;
    }

    // Wind-packed snow at one repeat per 20 m (the ground's uv): soft drifts, sastrugi ripples and a scatter of glints.
    private static Material Snowfield()
    {
        const int size = 256;
        var px = new Color32[size * size];
        var rng = new System.Random(1312);
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float u = x / (float)size, v = y / (float)size;
                float drift = Tiled(u, v, 3f, 11f), grain = Tiled(u, v, 17f, 29f);
                float ripple = Mathf.Sin((6f * u + v + .35f * drift) * Mathf.PI * 2f);
                float shade = .9f + .07f * (drift - .5f) * 2f + .025f * ripple + .03f * (grain - .5f);
                if (rng.NextDouble() < .0025) shade = 1.08f;
                px[y * size + x] = new Color32((byte)Mathf.Clamp(shade * 228f, 0f, 255f), (byte)Mathf.Clamp(shade * 236f, 0f, 255f),
                    (byte)Mathf.Clamp(shade * 248f, 0f, 255f), 255);
            }
        }
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, true)
            { name = "Christmas snowfield", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 8 };
        texture.SetPixels32(px);
        texture.Apply(true, true);
        owned.Add(texture);
        Material material = ChristmasArt.Plain("snowfield", Color.white, .3f);
        material.mainTexture = texture;
        if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", texture);
        return material;
    }

    // Perlin noise that repeats across the unit square: four offset samples blended by position.
    private static float Tiled(float u, float v, float scale, float seed)
    {
        float a = Mathf.PerlinNoise(u * scale + seed, v * scale + seed), b = Mathf.PerlinNoise((u - 1f) * scale + seed, v * scale + seed);
        float c = Mathf.PerlinNoise(u * scale + seed, (v - 1f) * scale + seed), d = Mathf.PerlinNoise((u - 1f) * scale + seed, (v - 1f) * scale + seed);
        return Mathf.Lerp(Mathf.Lerp(a, b, u), Mathf.Lerp(c, d, u), v);
    }

    private static void BuildSnow()
    {
        var white = new Gradient();
        white.SetKeys(new[] { new GradientColorKey(new Color(.9f, .94f, 1f), 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(.85f, .15f), new GradientAlphaKey(.85f, .85f), new GradientAlphaKey(0f, 1f) });
        snow = RadGhostLook.NewEmbers("North Pole Snowfall", root.transform, 1f, 2600, white);
        snow.Stop();
        ParticleSystem.MainModule main = snow.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(6f, 9f);
        main.startSize = new ParticleSystem.MinMaxCurve(.05f, .13f);
        ParticleSystem.VelocityOverLifetimeModule fall = snow.velocityOverLifetime;
        fall.x = new ParticleSystem.MinMaxCurve(-.6f, .9f);
        fall.y = new ParticleSystem.MinMaxCurve(-3.2f, -1.6f);
        fall.z = new ParticleSystem.MinMaxCurve(-.6f, .6f);
        ParticleSystem.NoiseModule noise = snow.noise;
        noise.strength = .6f;
        noise.frequency = .25f;
        ParticleSystem.SizeOverLifetimeModule size = snow.sizeOverLifetime;
        size.enabled = false;
        ParticleSystem.ShapeModule shape = snow.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(80f, 2f, 80f);
        ParticleSystem.EmissionModule emission = snow.emission;
        emission.rateOverTime = 320f * FxBus.Scales.Particles;
        snow.Play();
    }

    private static void SpawnMech()
    {
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner == null || !GameManager.GetLocalHQ(out FactionHQ mine) || mine == null) throw new InvalidOperationException("No spawner or local HQ");
        VehicleDefinition definition = null;
        foreach (string key in MechKeys)
        {
            if (Encyclopedia.Lookup != null && Encyclopedia.Lookup.TryGetValue(key, out UnitDefinition unit) && unit is VehicleDefinition vehicle && vehicle.unitPrefab != null)
            {
                definition = vehicle;
                break;
            }
        }
        if (definition == null) throw new InvalidOperationException("No TW-7 or stand-in vehicle");
        MechIsStand = definition.jsonKey != ChristmasRules.MechKey;
        Vector3 at = World(MechStart) + Vector3.up * (definition.spawnOffset.y + .2f);
        GroundVehicle mech = spawner.SpawnVehicle(definition.unitPrefab, at.ToGlobalPosition(), root.transform.rotation, Vector3.zero, mine,
            "NORTHPOLE:MECH:" + Time.frameCount, 1f, true, null);
        if (mech == null) throw new InvalidOperationException("Mech failed to spawn");
        mech.SetHoldPosition(true);
        // shortcut: 0.35 stopped syncing Unit.unitName, so only the host shows this label; send it over NetHub if clients need it.
        mech.unitName = MechIsStand ? "SANTA'S STAND-IN" : "TW-7 VOLOT";
        Mech = mech;
    }

    private static void Stash(Aircraft aircraft)
    {
        ControlInputs inputs = aircraft.GetInputs();
        savedThrottle = inputs.throttle;
        inputs.throttle = 0f;
        // High above the pocket: nothing up there to touch the frozen airframe.
        FallenAce.Relocate(aircraft, World(new Vector3(0f, 2600f, 0f)), Quaternion.identity, Vector3.zero);
        Physics.SyncTransforms();
        heldBodies.Clear();
        foreach (Rigidbody body in aircraft.GetComponentsInChildren<Rigidbody>(true))
        {
            heldBodies.Add((body, body.isKinematic));
            body.isKinematic = true;
        }
        hiddenRenderers.Clear();
        foreach (Renderer r in aircraft.GetComponentsInChildren<Renderer>(true))
        {
            hiddenRenderers.Add((r, r.forceRenderingOff));
            r.forceRenderingOff = true;
        }
        mutedAudio.Clear();
        foreach (AudioSource source in aircraft.GetComponentsInChildren<AudioSource>(true))
        {
            mutedAudio.Add((source, source.mute));
            source.mute = true;
        }
    }

    private static void Unstash(Aircraft aircraft, bool move)
    {
        foreach ((Renderer r, bool off) in hiddenRenderers) if (r != null) r.forceRenderingOff = off;
        foreach ((AudioSource source, bool mute) in mutedAudio) if (source != null) source.mute = mute;
        foreach ((Rigidbody body, bool kinematic) in heldBodies) if (body != null) body.isKinematic = kinematic;
        hiddenRenderers.Clear();
        mutedAudio.Clear();
        heldBodies.Clear();
        if (aircraft == null || aircraft.disabled) return;
        aircraft.GetInputs().throttle = savedThrottle;
        if (!move) return;
        Vector3 at = returnAt.ToLocalPosition();
        if (returnLanded) FallenAce.Relocate(aircraft, at, Quaternion.identity, Vector3.zero);
        else PocketWarp.Move(aircraft, at, returnHeading);
        Physics.SyncTransforms();
    }
}
