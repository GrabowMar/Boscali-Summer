using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects.Fx;

namespace BoscaliSummer.Core.Effects.Immersion;

/// <summary>
/// Unified, single-pass land-surface wake field: fast low-pass dust/snow wakes, radial hovering helicopter
/// and VTOL downwash dust rings, touchdown tyre smoke puffs, and wet-runway rooster-tail spray — all sharing
/// one Datum-space <see cref="SmokeFx.Puff"/> particle system scaled by <see cref="VisualProfile.SurfaceWakeCap"/>
/// and frustum-culled via <see cref="FxFrame"/> (leaves open water to SeaSpray).
/// </summary>
internal sealed class SurfaceWakeField
{
    private const float FastWakeReachM = 5500f;
    private const float RunwayReachM = 2800f;
    private const float HoverReachM = 1600f;
    private const float FastWakeRate = 240f;
    private const float HoverWashRate = 95f;
    private const float SprayRate = 75f;

    private static readonly Color DustTint = new Color(0.60f, 0.53f, 0.43f);
    private static readonly Color SnowTint = new Color(0.88f, 0.91f, 0.96f);
    private static readonly Color TyreSmokeTint = new Color(0.84f, 0.84f, 0.86f);
    private static readonly Color SprayTint = new Color(0.76f, 0.80f, 0.86f);

    private sealed class TrackState
    {
        public Aircraft Aircraft;
        public RotorShaft[] Rotors;
        public JetNozzle[] Nozzles;
        public bool ComponentsCached;
        public bool Grounded;
        public bool WetnessPrimed;
        public float Wetness;
        public float LastVy;
        public float DustCarry;
        public float HoverCarry;
        public float SprayCarry;
        public int SeenFrame;
    }

    private GameObject root;
    private ParticleSystem system;
    private Transform boundDatum;
    private readonly Dictionary<int, TrackState> tracked = new Dictionary<int, TrackState>(32);
    private readonly List<int> pruneKeys = new List<int>(16);
    private uint noise = 0x2545F491u;
    private float wetness;
    private bool wetnessPrimed;
    private int frame;
    private int appliedCap = -1;

    internal int Particles => system != null ? system.particleCount : 0;

    internal void Tick(Vector3 eye, bool enabled, float rain01, float snow01, bool haveWeather, float light, float dt)
    {
        frame++;
        if (haveWeather && !wetnessPrimed)
        {
            wetness = Mathf.Clamp01(rain01);
            wetnessPrimed = true;
        }
        else
        {
            wetness = RunwaySurfaceMath.AdvanceWetness(wetness, rain01, dt);
        }

        Transform datum = Datum.origin;
        if (boundDatum != null && boundDatum != datum) Reset();

        ref readonly VisualProfile vp = ref FxBus.Profile;
        int cap = Mathf.Max(64, vp.SurfaceWakeCap);
        if (system != null && appliedCap != cap)
        {
            appliedCap = cap;
            ParticleSystem.MainModule main = system.main;
            main.maxParticles = cap;
        }

        bool hoverEnabled = vp.RotorHoverDustEnabled;
        float particleScale = vp.ParticleScale;
        List<Aircraft> aircraft = UnitRegistry.allAircraft;

        if (enabled && aircraft != null && datum != null)
        {
            float seaY = Datum.LocalSeaY;
            for (int i = 0; i < aircraft.Count; i++)
            {
                Aircraft plane = aircraft[i];
                if (plane == null || plane.disabled || plane.rb == null) continue;
                Vector3 at = plane.transform.position;
                float agl = plane.radarAlt;
                // Strictly land-only: skip aircraft over open sea (SeaSpray owns ocean/lakes).
                if (agl > at.y - seaY - 1.5f) continue;

                float radius = plane.maxRadius;
                float maxAgl = Mathf.Max(24f, 10f + radius * 2f);
                if (agl > maxAgl) continue;

                if (!FxFrame.IsVisible(at, FastWakeReachM, out float distSq, checkBehind: true, behindMarginM: 120f))
                    continue;

                int id = plane.GetInstanceID();
                bool known = tracked.TryGetValue(id, out TrackState st) && ReferenceEquals(st.Aircraft, plane);
                if (!known)
                {
                    st = new TrackState { Aircraft = plane };
                    tracked[id] = st;
                }
                st.SeenFrame = frame;

                float speed = plane.speed;
                float vy = plane.rb.linearVelocity.y;

                // 1. Touchdown tyre smoke & wet runway spray (within RunwayReachM).
                if (distSq <= RunwayReachM * RunwayReachM)
                {
                    bool onGround = agl <= 1.25f;
                    if (known && onGround && !st.Grounded)
                    {
                        float puff = RunwaySurfaceMath.TouchdownIntensity(st.LastVy, speed);
                        if (puff > 0.05f) EmitTouchdown(plane, at, agl, puff, light, datum);
                    }
                    st.Grounded = onGround || (st.Grounded && agl < 1.8f);
                    st.LastVy = vy;

                    if (speed >= 14f && agl <= 2.2f)
                    {
                        float localRain = rain01;
                        bool localHaveWeather = haveWeather;
                        GlobalPosition ag = at.ToGlobalPosition();
                        if (WeatherState.TrySample(ag.x, ag.z, out WeatherViewSample acSky))
                        {
                            // shortcut: WeatherViewSample lacks per-point snow; apply camera snow mask only within 600 m horiz / 150 m vert until WeatherViewSample carries Snow01.
                            float dx = at.x - eye.x, dz = at.z - eye.z;
                            bool nearEye = Mathf.Abs(at.y - eye.y) <= 150f && dx * dx + dz * dz <= 600f * 600f;
                            localRain = acSky.Rain01 * (nearEye ? 1f - Mathf.Clamp01(snow01) : 1f);
                            localHaveWeather = true;
                        }
                        if (localHaveWeather && !st.WetnessPrimed)
                        {
                            st.Wetness = Mathf.Clamp01(localRain);
                            st.WetnessPrimed = true;
                        }
                        else
                        {
                            st.Wetness = RunwaySurfaceMath.AdvanceWetness(st.WetnessPrimed ? st.Wetness : wetness, localRain, dt);
                        }

                        float spray = RunwaySurfaceMath.SprayStrength(speed, agl, st.Wetness);
                        if (spray > 0.02f)
                        {
                            st.SprayCarry += SprayRate * spray * particleScale * dt;
                            int count = Mathf.Min((int)st.SprayCarry, 10);
                            st.SprayCarry -= (int)st.SprayCarry;
                            if (count > 0) EmitSpray(plane, at, agl, spray, count, light, datum);
                        }
                        else st.SprayCarry = 0f;
                    }
                    else
                    {
                        st.SprayCarry = 0f;
                    }
                }

                // 2. Fast low-pass dust/snow wake.
                float wake = SurfaceWakeMath.LowPassDustIntensity(speed, agl, radius);
                if (wake > 0.02f)
                {
                    float lod = FxFrame.DistanceLod(distSq, FastWakeReachM * 0.55f, FastWakeReachM);
                    st.DustCarry += FastWakeRate * wake * lod * particleScale * dt;
                    int count = Mathf.Min((int)st.DustCarry, 20);
                    st.DustCarry -= (int)st.DustCarry;
                    if (count > 0) EmitFastDust(plane, at, agl, radius, wake, light, snow01, count, datum);
                }

                // 3. Hovering helicopter / VTOL radial downwash dust ring (VisualTier >= Balanced).
                if (hoverEnabled && speed < SurfaceWakeMath.HoverMaxSpeedMps && distSq <= HoverReachM * HoverReachM)
                {
                    EnsurePropulsionCached(plane, st);
                    float hover = ComputeHoverWash(st, agl, speed, radius, out float ringRadius);
                    if (hover > 0.03f)
                    {
                        float lod = FxFrame.DistanceLod(distSq, HoverReachM * 0.5f, HoverReachM);
                        st.HoverCarry += HoverWashRate * hover * lod * particleScale * dt;
                        int count = Mathf.Min((int)st.HoverCarry, 10);
                        st.HoverCarry -= (int)st.HoverCarry;
                        if (count > 0) EmitHoverWash(at, agl, ringRadius, hover, light, snow01, count, datum);
                    }
                }
            }
        }

        if ((frame & 63) == 0 && tracked.Count > 0)
        {
            pruneKeys.Clear();
            foreach (KeyValuePair<int, TrackState> kv in tracked)
                if (frame - kv.Value.SeenFrame > 180 || kv.Value.Aircraft == null) pruneKeys.Add(kv.Key);
            for (int i = 0; i < pruneKeys.Count; i++) tracked.Remove(pruneKeys[i]);
        }

        if (root != null && root.activeSelf && system != null && system.particleCount == 0 && !enabled)
            root.SetActive(false);
    }

    internal void Touchdown(Aircraft plane, float sinkMps, float light)
    {
        if (plane == null || plane.rb == null || Datum.origin == null) return;
        Vector3 at = plane.transform.position;
        float agl = plane.radarAlt;
        if (agl > at.y - Datum.LocalSeaY - 1.5f) return;
        if (FxFrame.ShouldCull(at, RunwayReachM, checkBehind: true, behindMarginM: 80f)) return;
        float puff = RunwaySurfaceMath.TouchdownIntensity(sinkMps, plane.speed);
        if (puff > 0.05f) EmitTouchdown(plane, at, agl, puff, light, Datum.origin);
    }

    private static void EnsurePropulsionCached(Aircraft plane, TrackState st)
    {
        if (st.ComponentsCached) return;
        st.ComponentsCached = true;
        st.Rotors = plane.GetComponentsInChildren<RotorShaft>(true);
        st.Nozzles = plane.nozzles is { Length: > 0 } listed ? listed : plane.GetComponentsInChildren<JetNozzle>(true);
    }

    private static float ComputeHoverWash(TrackState st, float agl, float speed, float radius, out float ringRadius)
    {
        ringRadius = Mathf.Clamp(radius * 0.72f, 4f, 12f);
        float peak = 0f;

        if (st.Rotors != null && st.Rotors.Length > 0)
        {
            for (int i = 0; i < st.Rotors.Length; i++)
            {
                RotorShaft rotor = st.Rotors[i];
                if (rotor == null || !rotor.isActiveAndEnabled) continue;
                float rpmRatio = rotor.GetRPMRatio();
                float maxT = rotor.GetMaxThrust();
                float thrustFrac = maxT > 1f ? Mathf.Clamp01(rotor.GetThrust() / maxT) : 0.65f;
                float rotorR = Mathf.Clamp(rotor.bladeLength + rotor.hubRadius, 4f, 16f);
                float h = SurfaceWakeMath.HoverWashIntensity(agl, speed, rotorR, rpmRatio, thrustFrac);
                if (h > peak)
                {
                    peak = h;
                    ringRadius = rotorR * 0.85f;
                }
            }
        }

        // Also detect hovering VTOL jets with downward-vectored thrust nozzles.
        if (peak < 0.1f && st.Nozzles != null && st.Nozzles.Length > 0)
        {
            for (int i = 0; i < st.Nozzles.Length; i++)
            {
                JetNozzle nozzle = st.Nozzles[i];
                if (nozzle == null || !nozzle.isActiveAndEnabled || nozzle.thrustTransform == null) continue;
                if (nozzle.thrustTransform.forward.y < 0.55f) continue; // thrust points up -> exhaust blasts ground
                float h = SurfaceWakeMath.HoverWashIntensity(agl, speed, Mathf.Clamp(radius * 0.65f, 4f, 10f),
                    nozzle.rpmRatio, nozzle.thrustRatio);
                if (h > peak)
                {
                    peak = h;
                    ringRadius = Mathf.Clamp(radius * 0.55f, 3.5f, 9f);
                }
            }
        }
        return peak;
    }

    private void EmitFastDust(Aircraft plane, Vector3 at, float agl, float radius, float wake, float light, float snow01,
        int count, Transform datum)
    {
        if (!Ensure(datum)) return;
        if (!root.activeSelf) root.SetActive(true);
        Vector3 velocity = plane.rb.linearVelocity;
        var flat = new Vector3(velocity.x, 0f, velocity.z);
        Vector3 right = Vector3.Cross(Vector3.up, flat.sqrMagnitude > 1f ? flat.normalized : plane.transform.forward);
        float groundY = at.y - agl;
        Color tint = Color.Lerp(DustTint, SnowTint, Mathf.Clamp01(snow01)) * light;
        for (int n = 0; n < count; n++)
        {
            float side = Next(-1f, 1f);
            Vector3 point = new Vector3(at.x - flat.x * Next(0.05f, 0.25f), groundY + 0.5f, at.z - flat.z * Next(0.05f, 0.25f))
                + 0.8f * radius * side * right;
            Vector3 kick = (0.5f + wake) * Next(2f, 7f) * Vector3.up + flat * Next(0.05f, 0.18f) + Next(3f, 9f) * side * right;
            tint.a = Next(0.32f, 0.56f) * wake;
            system.Emit(new ParticleSystem.EmitParams
            {
                position = datum.InverseTransformPoint(point),
                velocity = datum.InverseTransformDirection(kick),
                startSize = Next(4.5f, 10.5f) * (0.7f + 0.55f * wake),
                startLifetime = Next(2.8f, 5.4f),
                rotation = Next(0f, 360f),
                startColor = tint,
                applyShapeToPosition = false,
            }, 1);
        }
    }

    private void EmitHoverWash(Vector3 at, float agl, float ringRadius, float strength, float light, float snow01,
        int count, Transform datum)
    {
        if (!Ensure(datum)) return;
        if (!root.activeSelf) root.SetActive(true);
        float groundY = at.y - agl + 0.35f;
        Color tint = Color.Lerp(DustTint, SnowTint, Mathf.Clamp01(snow01)) * light;
        for (int n = 0; n < count; n++)
        {
            float angle = Next(0f, Mathf.PI * 2f);
            float cos = Mathf.Cos(angle), sin = Mathf.Sin(angle);
            float r = ringRadius * Next(0.45f, 1.05f);
            Vector3 point = new Vector3(at.x + cos * r, groundY, at.z + sin * r);
            float radialSpeed = Next(7f, 16f) * (0.55f + 0.65f * strength);
            // Tangential rotor swirl + radial outwash + subtle curled-up rim lift.
            Vector3 outVel = new Vector3(
                cos * radialSpeed - sin * radialSpeed * 0.22f,
                Next(0.8f, 3.4f) * (0.4f + 0.6f * strength),
                sin * radialSpeed + cos * radialSpeed * 0.22f);
            tint.a = Next(0.20f, 0.38f) * strength;
            system.Emit(new ParticleSystem.EmitParams
            {
                position = datum.InverseTransformPoint(point),
                velocity = datum.InverseTransformDirection(outVel),
                startSize = Next(2.4f, 5.2f) * (0.75f + 0.45f * strength),
                startLifetime = Next(1.4f, 2.8f),
                rotation = Next(0f, 360f),
                startColor = tint,
                applyShapeToPosition = false,
            }, 1);
        }
    }

    private void EmitTouchdown(Aircraft plane, Vector3 at, float agl, float strength, float light, Transform datum)
    {
        if (!Ensure(datum)) return;
        if (!root.activeSelf) root.SetActive(true);
        Vector3 vel = plane.rb.linearVelocity;
        var flat = new Vector3(vel.x, 0f, vel.z);
        Vector3 fwd = flat.sqrMagnitude > 1f ? flat.normalized : plane.transform.forward;
        Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;
        float track = Mathf.Clamp(plane.maxRadius * 0.28f, 1.1f, 3.8f);
        float groundY = at.y - agl + 0.25f;
        int puffs = 4 + Mathf.RoundToInt(strength * 6f);
        Color tint = TyreSmokeTint * light;
        for (int n = 0; n < puffs; n++)
        {
            float side = (n & 1) == 0 ? -1f : 1f;
            Vector3 p = new Vector3(at.x, groundY, at.z) + right * (side * track + Next(-0.5f, 0.5f)) - fwd * Next(0.5f, 2.5f);
            Vector3 v = flat * Next(0.12f, 0.28f) + Vector3.up * Next(0.8f, 2.6f) + right * (side * Next(0.6f, 2.2f));
            tint.a = Next(0.28f, 0.50f) * strength;
            system.Emit(new ParticleSystem.EmitParams
            {
                position = datum.InverseTransformPoint(p),
                velocity = datum.InverseTransformDirection(v),
                startSize = Next(1.4f, 3.2f) * (0.75f + 0.5f * strength),
                startLifetime = Next(1.2f, 2.4f),
                rotation = Next(0f, 360f),
                startColor = tint,
                applyShapeToPosition = false,
            }, 1);
        }
    }

    private void EmitSpray(Aircraft plane, Vector3 at, float agl, float strength, int count, float light, Transform datum)
    {
        if (!Ensure(datum)) return;
        if (!root.activeSelf) root.SetActive(true);
        Vector3 vel = plane.rb.linearVelocity;
        var flat = new Vector3(vel.x, 0f, vel.z);
        Vector3 fwd = flat.sqrMagnitude > 1f ? flat.normalized : plane.transform.forward;
        Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;
        float track = Mathf.Clamp(plane.maxRadius * 0.28f, 1.1f, 3.8f);
        float groundY = at.y - agl + 0.2f;
        Color tint = SprayTint * light;
        for (int n = 0; n < count; n++)
        {
            float side = (n & 1) == 0 ? -1f : 1f;
            Vector3 p = new Vector3(at.x, groundY, at.z) + right * (side * track + Next(-0.4f, 0.4f)) - fwd * Next(1.2f, 4.5f);
            Vector3 v = flat * Next(0.22f, 0.45f) + Vector3.up * (Next(1.2f, 4.2f) * (0.5f + 0.5f * strength)) + right * (side * Next(0.8f, 2.8f));
            tint.a = Next(0.16f, 0.34f) * strength;
            system.Emit(new ParticleSystem.EmitParams
            {
                position = datum.InverseTransformPoint(p),
                velocity = datum.InverseTransformDirection(v),
                startSize = Next(1.6f, 3.8f) * (0.7f + 0.6f * strength),
                startLifetime = Next(0.65f, 1.4f),
                rotation = Next(0f, 360f),
                startColor = tint,
                applyShapeToPosition = false,
            }, 1);
        }
    }

    private float Next(float min, float max)
    {
        noise ^= noise << 13;
        noise ^= noise >> 17;
        noise ^= noise << 5;
        return min + (max - min) * (noise & 0xFFFFFFu) / 16777216f;
    }

    private bool Ensure(Transform datum)
    {
        if (system != null && boundDatum == datum) return true;
        Material puff = SmokeFx.Puff;
        if (puff == null) return false;
        if (root != null) Object.Destroy(root);

        root = new GameObject("BoscaliSurfaceWake") { hideFlags = HideFlags.DontSave };
        boundDatum = datum;
        system = root.AddComponent<ParticleSystem>();
        system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.MainModule main = system.main;
        main.playOnAwake = false;
        main.loop = true;
        appliedCap = Mathf.Max(64, FxBus.Profile.SurfaceWakeCap);
        main.maxParticles = appliedCap;
        main.simulationSpace = ParticleSystemSimulationSpace.Custom;
        main.customSimulationSpace = datum;
        main.startSpeed = 0f;
        main.gravityModifier = 0.02f;

        ParticleSystem.EmissionModule emission = system.emission;
        emission.rateOverTime = 0f;
        ParticleSystem.ShapeModule shape = system.shape;
        shape.enabled = false;

        ParticleSystem.LimitVelocityOverLifetimeModule drag = system.limitVelocityOverLifetime;
        drag.enabled = true;
        drag.drag = 0.55f;
        drag.multiplyDragByParticleSize = false;

        ParticleSystem.SizeOverLifetimeModule size = system.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.52f, 1f, 2.75f));

        ParticleSystem.ColorOverLifetimeModule colour = system.colorOverLifetime;
        colour.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.09f), new GradientAlphaKey(0.55f, 0.52f), new GradientAlphaKey(0f, 1f) });
        colour.color = gradient;

        ParticleSystemRenderer renderer = root.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        SmokeFx.Bind(renderer, puff);
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.maxParticleSize = 0.52f;
        system.Play();
        return true;
    }

    internal void Reset()
    {
        tracked.Clear();
        pruneKeys.Clear();
        wetness = 0f;
        wetnessPrimed = false;
        appliedCap = -1;
        if (root != null) Object.Destroy(root);
        root = null;
        system = null;
        boundDatum = null;
    }
}
