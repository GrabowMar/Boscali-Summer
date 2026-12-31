using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects.Fire;
using BoscaliSummer.Core.Effects.Fx;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>
/// SA-74K satellite launch: silo ejection puff, ground billow, a sun-lit exhaust column that drifts on sheared
/// winds and fades within about half a minute, flame glow and a nozzle light at night, and the high-altitude plume
/// bloom. Visual only; it outlives its flight so the last puffs can fade out.
/// </summary>
internal sealed class Sa74LaunchFx
{
    private const float EarthRadiusM = 6371000f, ColumnLifeMaxS = 32f, ColumnTopM = 90000f;
    private const float UpperTrailM = 40000f, CloudTopM = 12000f, NearPullM = 25000f, DriftMarginM = 30000f;
    private static readonly List<GameObject> fading = new List<GameObject>(4);
    private static readonly List<Sa74LaunchFx> live = new List<Sa74LaunchFx>(4);
    private static readonly CloudDeckSorting deckSorting = new CloudDeckSorting();
    private static bool cameraHooked;

    private readonly GameObject host;
    private readonly ParticleSystem column, middle, high, upper, ground, flame, bloom, sparks;
    // Drawn before or after the clouds by which side of the cloud base (or, above CloudTopM, of all cloud) the camera is on.
    private readonly ParticleSystem[] underDeck, overDeck, overClouds, atFlame;
    private Reach columnReach, middleReach, highReach, upperReach, bloomReach;
    private readonly Light nozzleLight;
    private readonly float windTurn;
    private ParticleSystem.EmitParams emit;
    private Vector3 lastNozzle;
    private bool hasLast, ejected, ignited, flameOverDeck, underBehind, overBehind, cloudsBehind, flameBehind;
    private float columnDue, groundDue, flameDue, bloomDue, sunElevationDeg = 45f, darkness;

    public Sa74LaunchFx(uint launchId)
    {
        host = new GameObject("SA-74K_LaunchFx_" + launchId);
        host.transform.SetParent(Datum.origin, false);
        windTurn = launchId * 2.39996f;
        emit = new ParticleSystem.EmitParams { applyShapeToPosition = false };

        ParticleSystem.MinMaxCurve smokeGrow = Grow(0.55f, 0.06f, 1f, 0.5f, 2.2f, 3f);
        Gradient smokeFade = Fade(new Color(1f, 1f, 1f), new Color(0.84f, 0.85f, 0.88f), 0.015f, 0.4f, 0.7f);
        column = MakeSystem("ExhaustColumn", SmokeFx.Puff, 2000, 0.3f, true, smokeGrow, smokeFade);
        middle = MakeSystem("MiddleColumn", SmokeFx.Puff, 1000, 0.3f, true, smokeGrow, smokeFade);
        high = MakeSystem("HighColumn", SmokeFx.Puff, 2000, 0.3f, true, smokeGrow, smokeFade);
        // The trail above 40 km gets its own system, so it can be drawn nearer than the far plane on its own.
        upper = MakeSystem("UpperColumn", SmokeFx.Puff, 800, 0.3f, true, smokeGrow, smokeFade);
        ground = MakeSystem("GroundBillow", SmokeFx.Puff, 420, 0.35f, true, Grow(0.6f, 0.2f, 1.6f, 0.6f, 2.5f, 3.2f),
            Fade(new Color(1f, 1f, 1f), new Color(0.8f, 0.79f, 0.78f), 0.02f, 0.5f, 0.65f));
        flame = MakeSystem("FlameGlow", GlowFx.Glow, 320, 0.35f, false, Grow(0.7f, 0.3f, 1.1f, 0.7f, 1.25f, 1.3f),
            Fade(new Color(1f, 0.9f, 0.75f), new Color(1f, 0.45f, 0.2f), 0.05f, 0.35f, 0.7f));
        bloom = MakeSystem("PlumeBloom", GlowFx.Glow, 120, 0.6f, false, Grow(0.4f, 0.25f, 1f, 0.6f, 1.8f, 2.4f),
            Fade(new Color(1f, 1f, 1f), new Color(0.7f, 0.8f, 1f), 0.12f, 0.45f, 0.6f));
        sparks = MakeSystem("IgnitionSparks", GlowFx.Glow, 140, 0.12f, false, Grow(0.9f, 0.2f, 1.0f, 0.6f, 0.55f, 0.1f),
            Fade(new Color(1f, 0.96f, 0.82f), new Color(1f, 0.36f, 0.08f), 0.04f, 0.45f, 0.8f));
        if (sparks != null)
        {
            ParticleSystem.MainModule sparkMain = sparks.main;
            sparkMain.gravityModifier = 1.6f;
            ParticleSystemRenderer sparkRnd = sparks.GetComponent<ParticleSystemRenderer>();
            sparkRnd.renderMode = ParticleSystemRenderMode.Stretch;
            sparkRnd.velocityScale = 0.065f;
            sparkRnd.lengthScale = 2.6f;
        }
        if (ground != null)
        {
            ParticleSystem.LimitVelocityOverLifetimeModule limit = ground.limitVelocityOverLifetime;
            limit.enabled = true;
            limit.limit = 4.5f;
            limit.dampen = 0.06f;
        }
        underDeck = new[] { column, ground, sparks };
        overDeck = new[] { middle };
        overClouds = new[] { high, upper, bloom };
        atFlame = new[] { flame };

        var lightGo = new GameObject("NozzleLight");
        lightGo.transform.SetParent(host.transform, false);
        nozzleLight = lightGo.AddComponent<Light>();
        nozzleLight.type = LightType.Point;
        nozzleLight.color = new Color(1f, 0.7f, 0.42f);
        nozzleLight.range = 2200f;
        nozzleLight.shadows = LightShadows.None;
        nozzleLight.enabled = false;

        live.RemoveAll(fx => fx.host == null);
        live.Add(this);
        if (cameraHooked) return;
        RenderPipelineManager.beginCameraRendering += DrawFarNearer;
        cameraHooked = true;
    }

    /// <param name="nozzle">Active nozzle, Unity world space.</param>
    /// <param name="pad">Silo, Unity world space.</param>
    public void Tick(Vector3 nozzle, Vector3 velocity, Vector3 pad, float altM, float aglM, float thrust01, float expansion01, bool coldLaunch, float dt)
    {
        if (host == null) return;
        ReadSky();
        float scale = Mathf.Max(0.25f, FxBus.Scales.Particles);
        Vector3 here = host.transform.InverseTransformPoint(nozzle);
        if (coldLaunch && !ejected) Eject(host.transform.InverseTransformPoint(pad), scale);
        ejected = true;

        if (thrust01 > 0.05f)
        {
            Vector3 localPad = host.transform.InverseTransformPoint(pad);
            if (!ignited && aglM < 180f)
            {
                ignited = true;
                IgnitionSparkBurst(localPad, scale);
            }
            if (aglM < 900f) Billow(localPad, aglM, thrust01, dt, scale);
            Column(here, altM, scale);
            Flame(here, velocity, altM, aglM, localPad, thrust01, dt, scale);
            if (altM > 24000f) Bloom(here, velocity, altM, thrust01 * expansion01, dt, scale);
        }
        // lastNozzle stays put through a staging pause, so the trail closes the gap when the next stage lights.

        bool lit = thrust01 > 0.05f && darkness > 0.05f && aglM < 6000f;
        if (nozzleLight.enabled != lit) nozzleLight.enabled = lit;
        if (!lit) return;
        Vector3 back = velocity.sqrMagnitude > 1f ? -velocity.normalized : Vector3.down;
        nozzleLight.transform.position = nozzle + back * 60f;
        nozzleLight.intensity = 22000f * thrust01 * darkness * Random.Range(0.85f, 1.1f);
    }

    /// <summary>Hot-staging flash where a spent stage lets go.</summary>
    public void Burst(Vector3 world, float altM)
    {
        if (host == null || flame == null || altM > ColumnTopM) return;
        Vector3 p = host.transform.InverseTransformPoint(world);
        for (int i = 0; i < 8; i++)
            Emit(flame, p + Random.insideUnitSphere * 12f, Vector3.zero, Random.Range(50f, 110f), Random.Range(0.25f, 0.6f),
                new Color(1f, 0.85f, 0.6f, 0.8f));
    }

    /// <summary>Stops emitting; the smoke drifts on and the host goes when its last puff has faded.</summary>
    public void Release()
    {
        if (host == null) return;
        nozzleLight.enabled = false;
        fading.RemoveAll(go => go == null);
        fading.Add(host);
        Object.Destroy(host, ColumnLifeMaxS + 5f);
    }

    public static void ClearAll()
    {
        for (int i = 0; i < fading.Count; i++)
            if (fading[i] != null) Object.Destroy(fading[i]);
        fading.Clear();
        live.Clear();
        deckSorting.Clear();
        if (cameraHooked)
        {
            RenderPipelineManager.beginCameraRendering -= DrawFarNearer;
            cameraHooked = false;
        }
    }

    // The game camera draws only 80 km out, so from the launch area the upper trail and bloom would drop out of sight.
    // For the main camera a far system is scaled about the eye: every direction and on-screen size stays, only depth shrinks.
    private static void DrawFarNearer(ScriptableRenderContext context, Camera cam)
    {
        if (live.Count == 0 || cam == null) return;
        CameraStateManager mgr = SceneSingleton<CameraStateManager>.i;
        bool main = cam == (mgr != null ? mgr.mainCamera : Camera.main);
        Vector3 eye = cam.transform.position;
        float range = cam.farClipPlane * 0.95f;
        for (int i = live.Count - 1; i >= 0; i--)
        {
            Sa74LaunchFx fx = live[i];
            if (fx.host == null) { live.RemoveAt(i); continue; }
            Transform host = fx.host.transform;
            if (main) fx.SortAgainstClouds();
            Place(fx.column, fx.columnReach, host, eye, main ? range : 0f);
            Place(fx.middle, fx.middleReach, host, eye, main ? range : 0f);
            Place(fx.high, fx.highReach, host, eye, main ? range : 0f);
            Place(fx.upper, fx.upperReach, host, eye, main ? range : 0f);
            Place(fx.bloom, fx.bloomReach, host, eye, main ? range : 0f);
        }
        if (live.Count == 0 && cameraHooked)
        {
            RenderPipelineManager.beginCameraRendering -= DrawFarNearer;
            cameraHooked = false;
        }
    }

    private static float DeckHeight()
    {
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        return level != null ? level.cloudHeight : 0f;
    }

    private void SortAgainstClouds()
    {
        Vector3 under = Vector3.down * 1e6f, over = Vector3.up * 1e6f;
        underBehind = deckSorting.Sync(underDeck, null, under, underBehind);
        overBehind = deckSorting.Sync(overDeck, null, over, overBehind);
        cloudsBehind = deckSorting.Sync(overClouds, null, over, cloudsBehind, CloudTopM);
        flameBehind = deckSorting.Sync(atFlame, null, flameOverDeck ? over : under, flameBehind);
    }

    private static void Place(ParticleSystem ps, Reach reach, Transform host, Vector3 eye, float range)
    {
        if (ps == null) return;
        float k = 1f;
        if (range > 0f && reach.Any)
        {
            var b = new Bounds(host.TransformPoint(reach.Box.center), reach.Box.size);
            b.Expand(DriftMarginM);
            float far = Vector3.Distance(eye, b.center) + b.extents.magnitude;
            if (far > range && b.SqrDistance(eye) > NearPullM * NearPullM) k = range / far;
        }
        Transform t = ps.transform;
        if (k >= 1f)
        {
            if (t.localScale.x != 1f) { t.localPosition = Vector3.zero; t.localScale = Vector3.one; }
            return;
        }
        t.position = eye + (host.position - eye) * k;
        t.localScale = new Vector3(k, k, k);
    }

    private void Eject(Vector3 pad, float scale)
    {
        if (ground == null) return;
        // Cold launch: the gas generator blows the canister clear before the first stage lights.
        Color c = Color.Lerp(new Color(0.8f, 0.76f, 0.7f), new Color(0.1f, 0.1f, 0.11f), darkness * 0.85f);
        int n = Mathf.CeilToInt(36f * scale);
        for (int i = 0; i < n; i++)
        {
            Vector2 d = Random.insideUnitCircle;
            Emit(ground, pad + new Vector3(d.x * 3f, Random.Range(1f, 14f), d.y * 3f),
                new Vector3(d.x * 10f, Random.Range(8f, 28f), d.y * 10f), Random.Range(14f, 30f), Random.Range(14f, 24f), c);
        }
    }

    private void Billow(Vector3 pad, float aglM, float thrust, float dt, float scale)
    {
        if (ground == null) return;
        // The plume hits the ground harder the lower the rocket is.
        float press = Mathf.Sqrt(Mathf.Clamp01(1f - aglM / 900f)) * thrust;
        groundDue += 70f * press * scale * dt;
        int n = (int)groundDue;
        groundDue -= n;
        Color c = Color.Lerp(new Color(0.84f, 0.81f, 0.76f), new Color(0.09f, 0.09f, 0.1f), darkness * 0.9f);
        for (int i = 0; i < n; i++)
        {
            float a = Random.value * 6.2832f;
            var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            float speed = Random.Range(25f, 80f) * press;
            Emit(ground, pad + d * Random.Range(5f, 25f) + Vector3.up * Random.Range(2f, 10f),
                d * speed + Vector3.up * Random.Range(2f, 12f), Random.Range(24f, 55f), Random.Range(18f, ColumnLifeMaxS), c);
        }
    }

    private void Column(Vector3 here, float altM, float scale)
    {
        ParticleSystem trail = altM >= UpperTrailM ? upper : altM >= CloudTopM ? high : altM >= DeckHeight() ? middle : column;
        if (trail == null || altM > ColumnTopM) { hasLast = false; return; }
        if (!hasLast) { lastNozzle = here; hasLast = true; return; }
        Vector3 step = here - lastNozzle;
        float size = ColumnSize(altM);
        // Puffs overlap low down so the trail reads as one solid column; higher up they spread apart to save budget.
        columnDue += step.magnitude * scale / Mathf.Max(5f, size * Mathf.Lerp(0.2f, 0.32f, Mathf.InverseLerp(15000f, 60000f, altM)));
        int n = (int)columnDue;
        columnDue -= n;
        if (n > 64) n = 64;
        Color tint = SmokeTint(altM);
        // Thin high smoke barely shows against a bright sky, but sunlit over a dark twilight sky it glows.
        tint.a = Mathf.Min(0.85f, Mathf.Lerp(0.8f, 0.22f, Mathf.InverseLerp(15000f, 85000f, altM)) * (1f + 1.6f * SunLit(altM, out _) * darkness));
        Vector3 wind = Wind(altM);
        for (int i = 0; i < n; i++)
        {
            Vector3 p = lastNozzle + step * ((i + Random.value) / n) + Random.insideUnitSphere * (size * 0.15f);
            Emit(trail, p, wind + Random.insideUnitSphere * 1.5f, size * Random.Range(0.8f, 1.25f), Random.Range(20f, ColumnLifeMaxS), tint);
        }
        lastNozzle = here;
    }

    private void Flame(Vector3 here, Vector3 velocity, float altM, float aglM, Vector3 pad, float thrust, float dt, float scale)
    {
        if (flame == null || altM > 40000f) return;
        flameOverDeck = altM >= DeckHeight();
        flameDue += 28f * scale * dt;
        int n = (int)flameDue;
        flameDue -= n;
        if (n == 0) return;
        Vector3 back = velocity.sqrMagnitude > 1f ? -velocity.normalized : Vector3.down;
        float grow = 1f + altM / 9000f;
        var hot = new Color(1f, 0.6f, 0.3f, 0.55f * (0.18f + 0.82f * darkness) * thrust);
        for (int i = 0; i < n; i++)
            Emit(flame, here + back * (Random.Range(4f, 30f) * grow) + Random.insideUnitSphere * 4f,
                velocity * 0.1f + Random.insideUnitSphere * 5f, Random.Range(16f, 34f) * grow, Random.Range(0.5f, 1.2f), hot);

        // At night and dusk the burning exhaust lights its own ground cloud strongly.
        float under = aglM < 420f ? (1f - aglM / 420f) * (0.28f + 0.72f * darkness) * thrust : 0f;
        if (under < 0.02f) return;
        var glow = new Color(1f, 0.56f, 0.22f, 0.48f * under);
        for (int i = 0; i < n; i++)
        {
            float a = Random.value * 6.2832f, r = Random.Range(0f, 65f);
            Emit(flame, pad + new Vector3(Mathf.Cos(a) * r, Random.Range(3f, 28f), Mathf.Sin(a) * r), Vector3.zero,
                Random.Range(42f, 98f), Random.Range(1f, 2.2f), glow);
        }
    }

    // Incandescent slag/debris spark shower blasted out of the silo flame trench on main-engine ignition.
    private void IgnitionSparkBurst(Vector3 pad, float scale)
    {
        if (sparks == null) return;
        int n = Mathf.Clamp(Mathf.CeilToInt(55f * scale), 18, 120);
        var sparkCol = new Color(1f, 0.84f, 0.48f, 0.95f);
        for (int i = 0; i < n; i++)
        {
            float a = Random.value * 6.2832f;
            float horiz = Random.Range(32f, 115f);
            Vector3 vel = new Vector3(Mathf.Cos(a) * horiz, Random.Range(16f, 68f), Mathf.Sin(a) * horiz);
            Emit(sparks, pad + new Vector3(Mathf.Cos(a) * Random.Range(2f, 10f), Random.Range(2f, 12f), Mathf.Sin(a) * Random.Range(2f, 10f)),
                vel, Random.Range(1.4f, 3.6f), Random.Range(0.9f, 2.3f), sparkCol);
        }
    }

    private void Bloom(Vector3 here, Vector3 velocity, float altM, float thrust, float dt, float scale)
    {
        if (bloom == null) return;
        bloomDue += 3.5f * scale * dt;
        int n = (int)bloomDue;
        bloomDue -= n;
        if (n == 0) return;
        // Thin air lets the exhaust balloon to kilometres; a sunlit plume over a dark sky is the "jellyfish".
        float lit = SunLit(altM, out _);
        Color c = Color.Lerp(new Color(0.35f, 0.42f, 0.8f), new Color(0.82f, 0.9f, 1f), lit);
        c.a = (0.12f + 0.55f * lit * darkness + 0.15f * (1f - lit) * darkness) * Mathf.InverseLerp(24000f, 40000f, altM) * thrust;
        float size = Mathf.Lerp(300f, 3600f, Mathf.InverseLerp(24000f, 95000f, altM));
        for (int i = 0; i < n; i++)
            Emit(bloom, here + Random.insideUnitSphere * (size * 0.1f), velocity * 0.55f, size * Random.Range(0.8f, 1.2f), Random.Range(6f, 11f), c);
    }

    private void Emit(ParticleSystem ps, Vector3 local, Vector3 velocity, float size, float life, Color color)
    {
        emit.position = local;
        emit.velocity = velocity;
        emit.startSize = size;
        emit.startLifetime = life;
        emit.startColor = color;
        emit.rotation = Random.Range(0f, 360f);
        ps.Emit(emit, 1);
        if (ps == column) columnReach.Add(local);
        else if (ps == middle) middleReach.Add(local);
        else if (ps == high) highReach.Add(local);
        else if (ps == upper) upperReach.Add(local);
        else if (ps == bloom) bloomReach.Add(local);
    }

    private void ReadSky()
    {
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        sunElevationDeg = level != null && level.sun != null ? Mathf.Asin(Mathf.Clamp(-level.sun.transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg : 45f;
        // Night from the sun's height, not ambient light: the game's ambient only reaches about 0.3 at noon.
        darkness = 1f - Mathf.InverseLerp(-6f, 6f, sunElevationDeg);
    }

    // The sun still reaches altitude h while it sits less than acos(R/(R+h)) below the ground horizon.
    // Its light reddens with the air it crosses; with the sun below the horizontal the ray first dips to a tangent height,
    // so a twilight plume glows orange just above the shadow line and white far above it.
    private float SunLit(float altM, out float warm)
    {
        float h = Mathf.Max(0f, altM);
        float margin = sunElevationDeg + Mathf.Acos(EarthRadiusM / (EarthRadiusM + h)) * Mathf.Rad2Deg;
        float airMass = sunElevationDeg >= 0f
            ? Mathf.Exp(-h / 8000f) / Mathf.Max(Mathf.Sin(sunElevationDeg * Mathf.Deg2Rad), 0.026f)
            : 38f * Mathf.Exp(-Mathf.Max(0f, (EarthRadiusM + h) * Mathf.Cos(sunElevationDeg * Mathf.Deg2Rad) - EarthRadiusM) / 8000f);
        warm = Mathf.InverseLerp(4f, 25f, airMass);
        return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.8f, 1.2f, margin));
    }

    private Color SmokeTint(float altM)
    {
        float lit = SunLit(altM, out float warm);
        Color sun = Color.Lerp(new Color(0.94f, 0.93f, 0.91f), new Color(1f, 0.64f, 0.45f), warm);
        Color shade = Color.Lerp(new Color(0.5f, 0.52f, 0.56f), new Color(0.07f, 0.075f, 0.09f), darkness);
        return Color.Lerp(shade, sun, lit);
    }

    // Wind veers with height, so the column kinks into the corkscrew real launch trails show.
    private Vector3 Wind(float altM)
    {
        float turn = windTurn + altM / 9000f;
        float speed = 3f + 9f * Mathf.InverseLerp(0f, 12000f, altM) + 22f * Mathf.InverseLerp(30000f, 70000f, altM);
        return new Vector3(Mathf.Cos(turn) * speed, 0f, Mathf.Sin(turn) * speed);
    }

    // Solid-motor alumina smoke: a dense trail tens of metres wide at the pad, spreading to kilometres in thin air.
    private static float ColumnSize(float altM) =>
        34f + 70f * Mathf.InverseLerp(0f, 12000f, altM) + 150f * Mathf.InverseLerp(12000f, 30000f, altM)
        + 650f * Mathf.InverseLerp(30000f, 85000f, altM);

    private ParticleSystem MakeSystem(string name, Material mat, int maxParticles, float maxScreen, bool sortByDistance,
        ParticleSystem.MinMaxCurve size, Gradient color)
    {
        if (mat == null) return null;
        var go = new GameObject(name);
        go.transform.SetParent(host.transform, false);
        ParticleSystem ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.MainModule main = ps.main;
        main.playOnAwake = false;
        main.maxParticles = maxParticles;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.scalingMode = ParticleSystemScalingMode.Local;
        main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
        ParticleSystem.EmissionModule emission = ps.emission;
        emission.enabled = false;
        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled = false;
        ParticleSystem.SizeOverLifetimeModule sol = ps.sizeOverLifetime;
        sol.enabled = true;
        sol.size = size;
        ParticleSystem.ColorOverLifetimeModule col = ps.colorOverLifetime;
        col.enabled = true;
        col.color = color;
        ParticleSystem.RotationOverLifetimeModule rot = ps.rotationOverLifetime;
        rot.enabled = true;
        rot.z = new ParticleSystem.MinMaxCurve(-0.12f, 0.12f);
        ParticleSystemRenderer r = ps.GetComponent<ParticleSystemRenderer>();
        SmokeFx.Bind(r, mat);
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.maxParticleSize = maxScreen;
        if (sortByDistance) r.sortMode = ParticleSystemSortMode.Distance;
        ps.Play();
        return ps;
    }

    // Host-local extent of everything a system has emitted; the drift margin covers wind and growth after that.
    private struct Reach
    {
        public Bounds Box;
        public bool Any;

        public void Add(Vector3 p)
        {
            if (Any) Box.Encapsulate(p);
            else { Box = new Bounds(p, Vector3.zero); Any = true; }
        }
    }

    private static ParticleSystem.MinMaxCurve Grow(float k0, float t1, float k1, float t2, float k2, float k3) =>
        new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, k0), new Keyframe(t1, k1), new Keyframe(t2, k2), new Keyframe(1f, k3)));

    private static Gradient Fade(Color start, Color end, float peakAt, float holdAt, float hold)
    {
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(start, 0f), new GradientColorKey(end, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, peakAt), new GradientAlphaKey(hold, holdAt), new GradientAlphaKey(0f, 1f) });
        return g;
    }
}
