using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Effects.Immersion;

internal sealed class Contrails
{
    private const float FloorAlt = 7500f, FullAlt = 9000f, CeilingAlt = 16000f, Reach = 40000f, Spacing = 40f, Life = 90f;
    private const int MaxEmitters = 24, MaxFading = 48, MaxPerTrail = 400;

    private static Material material;

    private sealed class Trail
    {
        public ParticleSystem System;
        public GlobalPosition Last;
        public bool Fresh = true;
        public int Seen;
    }

    private readonly Dictionary<int, Trail> byNozzle = new Dictionary<int, Trail>();
    private readonly List<int> live = new List<int>();
    private readonly List<ParticleSystem> fading = new List<ParticleSystem>();
    private readonly Dictionary<int, JetNozzle[]> nozzles = new Dictionary<int, JetNozzle[]>();
    private int frame;

    internal int Emitters => live.Count;

    internal void Tick(Vector3 eye, bool enabled, float light)
    {
        frame++;
        if (enabled)
        {
            List<Aircraft> aircraft = UnitRegistry.allAircraft;
            for (int i = 0; aircraft != null && i < aircraft.Count; i++)
            {
                Aircraft plane = aircraft[i];
                if (plane == null) continue;
                Vector3 at = plane.transform.position;
                float alt = at.y - Datum.LocalSeaY;
                if (alt < FloorAlt || alt > CeilingAlt || (at - eye).sqrMagnitude > Reach * Reach) continue;
                float strength = Mathf.InverseLerp(FloorAlt, FullAlt, alt);
                JetNozzle[] jets = Nozzles(plane);
                for (int j = 0; j < jets.Length; j++) Step(jets[j], strength, light);
            }
        }

        for (int i = live.Count - 1; i >= 0; i--)
        {
            Trail trail = byNozzle[live[i]];
            if (trail.Seen == frame) continue;
            if (trail.System != null) { trail.System.Stop(false, ParticleSystemStopBehavior.StopEmitting); fading.Add(trail.System); }
            byNozzle.Remove(live[i]);
            live.RemoveAt(i);
        }
        while (fading.Count > MaxFading) { if (fading[0] != null) Object.Destroy(fading[0].gameObject); fading.RemoveAt(0); }
        for (int i = fading.Count - 1; i >= 0; i--)
        {
            ParticleSystem s = fading[i];
            if (s != null && s.particleCount > 0) continue;
            if (s != null) Object.Destroy(s.gameObject);
            fading.RemoveAt(i);
        }
    }

    private JetNozzle[] Nozzles(Aircraft plane)
    {
        int id = plane.GetInstanceID();
        if (!nozzles.TryGetValue(id, out JetNozzle[] jets)) nozzles[id] = jets = plane.GetComponentsInChildren<JetNozzle>(true);
        return jets;
    }

    private void Step(JetNozzle nozzle, float strength, float light)
    {
        if (nozzle == null || !nozzle.isActiveAndEnabled || nozzle.rpmRatio < .2f) return;
        int id = nozzle.GetInstanceID();
        if (!byNozzle.TryGetValue(id, out Trail trail))
        {
            if (live.Count >= MaxEmitters) return;
            ParticleSystem system = Create();
            if (system == null) return;
            byNozzle[id] = trail = new Trail { System = system };
            live.Add(id);
        }
        trail.Seen = frame;
        Transform exhaust = nozzle.thrustTransform;
        Vector3 at = (exhaust != null ? exhaust : nozzle.transform).position;
        GlobalPosition global = at.ToGlobalPosition();
        if (!trail.Fresh && FastMath.Distance(global, trail.Last) < Spacing) return;
        trail.Fresh = false;
        trail.Last = global;
        Vector3 wind = LevelInfo.i != null ? LevelInfo.i.GetWind(global) : Vector3.zero;
        Transform datum = Datum.origin;
        if (datum == null) return;
        trail.System.Emit(new ParticleSystem.EmitParams
        {
            position = datum.InverseTransformPoint(at),
            velocity = datum.InverseTransformDirection(wind),
            startSize = 2.5f,
            startLifetime = Life,
            startColor = new Color(light, light, Mathf.Min(1f, light * 1.03f), .55f * strength),
            applyShapeToPosition = false,
        }, 1);
    }

    private static ParticleSystem Create()
    {
        Material mat = Material();
        if (mat == null) return null;
        var go = new GameObject("BoscaliContrail") { hideFlags = HideFlags.DontSave };
        ParticleSystem system = go.AddComponent<ParticleSystem>();
        system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = system.main;
        main.playOnAwake = false;
        main.loop = true;
        main.maxParticles = MaxPerTrail;
        main.simulationSpace = ParticleSystemSimulationSpace.Custom;
        main.customSimulationSpace = Datum.origin;
        main.startSpeed = 0f;
        main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
        var emission = system.emission;
        emission.rateOverTime = 0f;
        var shape = system.shape;
        shape.enabled = false;
        var size = system.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(.12f, 9f), new Keyframe(1f, 16f)));
        var colour = system.colorOverLifetime;
        colour.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, .01f), new GradientAlphaKey(.7f, .6f), new GradientAlphaKey(0f, 1f) });
        colour.color = gradient;
        var trails = system.trails;
        trails.enabled = true;
        trails.mode = ParticleSystemTrailMode.Ribbon;
        trails.ribbonCount = 1;
        trails.lifetime = new ParticleSystem.MinMaxCurve(1f);
        trails.sizeAffectsWidth = true;
        trails.inheritParticleColor = true;
        trails.dieWithParticles = true;
        trails.worldSpace = false;
        trails.textureMode = ParticleSystemTrailTextureMode.Stretch;
        var renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.None;
        renderer.trailMaterial = mat;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        system.Play();
        return system;
    }

    internal static Material Material()
    {
        if (material != null) return material;
        Material puff = SmokeFx.Puff;
        if (puff == null) return null;
        const int h = 32;
        var band = new Texture2D(4, h, TextureFormat.RGBA32, false) { name = "BoscaliContrailBand", wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
        var px = new Color32[4 * h];
        for (int y = 0; y < h; y++)
        {
            float a = Mathf.Pow(Mathf.Sin(Mathf.PI * (y + .5f) / h), 1.6f);
            for (int x = 0; x < 4; x++) px[y * 4 + x] = new Color32(255, 255, 255, (byte)(a * 255f));
        }
        band.SetPixels32(px);
        band.Apply(false, true);
        material = new Material(puff) { name = "BoscaliContrail", hideFlags = HideFlags.HideAndDontSave };
        if (material.HasProperty(ShaderIds.BaseMap)) material.SetTexture(ShaderIds.BaseMap, band);
        if (material.HasProperty(ShaderIds.MainTex)) material.SetTexture(ShaderIds.MainTex, band);
        return material;
    }

    internal void Reset()
    {
        foreach (Trail trail in byNozzle.Values) if (trail.System != null) Object.Destroy(trail.System.gameObject);
        for (int i = 0; i < fading.Count; i++) if (fading[i] != null) Object.Destroy(fading[i].gameObject);
        byNozzle.Clear();
        live.Clear();
        fading.Clear();
        nozzles.Clear();
    }
}

internal sealed class DustWake
{
    private const int MaxParticles = 900;
    private const float Reach = 6000f, RatePerSecond = 260f, MinSpeed = 60f;
    private static readonly Color Dust = new Color(.6f, .53f, .43f);

    private GameObject root;
    private ParticleSystem system;
    private readonly Dictionary<int, float> carry = new Dictionary<int, float>();
    private uint noise = 0x2545F491u;

    internal int Particles => system != null ? system.particleCount : 0;

    internal void Tick(Vector3 eye, bool enabled, float light, float dt)
    {
        List<Aircraft> aircraft = UnitRegistry.allAircraft;
        if (enabled && aircraft != null)
        {
            float seaY = Datum.LocalSeaY;
            for (int i = 0; i < aircraft.Count; i++)
            {
                Aircraft plane = aircraft[i];
                if (plane == null || plane.rb == null) continue;
                float speed = plane.speed, agl = plane.radarAlt, radius = plane.maxRadius;
                if (speed < MinSpeed || agl > 10f + radius * 2f) continue;
                Vector3 at = plane.transform.position;
                if (agl > at.y - seaY - 3f) continue;
                if ((at - eye).sqrMagnitude > Reach * Reach) continue;
                float wake = Mathf.Clamp01((speed - MinSpeed) / 120f) * Mathf.Clamp01(1f - agl / (10f + radius * 2f));
                if (wake > .02f) Emit(plane, at, agl, radius, wake, light, dt);
            }
        }
        if (root != null && root.activeSelf && system != null && system.particleCount == 0 && !enabled) root.SetActive(false);
    }

    private void Emit(Aircraft plane, Vector3 at, float agl, float radius, float wake, float light, float dt)
    {
        if (Datum.origin == null || !Ensure()) return;
        if (!root.activeSelf) root.SetActive(true);
        int id = plane.GetInstanceID();
        carry.TryGetValue(id, out float owed);
        owed += RatePerSecond * wake * dt;
        int count = Mathf.Min((int)owed, 24);
        carry[id] = owed - (int)owed;
        if (count <= 0) return;
        Vector3 velocity = plane.rb.linearVelocity;
        Vector3 flat = new Vector3(velocity.x, 0f, velocity.z);
        Vector3 right = Vector3.Cross(Vector3.up, flat.sqrMagnitude > 1f ? flat.normalized : plane.transform.forward);
        float groundY = at.y - agl;
        Color tint = Dust * light;
        Transform datum = Datum.origin;
        for (int n = 0; n < count; n++)
        {
            float side = Next(-1f, 1f);
            Vector3 point = new Vector3(at.x - flat.x * Next(.05f, .25f), groundY + .5f, at.z - flat.z * Next(.05f, .25f)) + .8f * radius * side * right;
            Vector3 kick = (.5f + wake) * Next(2f, 7f) * Vector3.up + flat * Next(.05f, .18f) + Next(3f, 9f) * side * right;
            tint.a = Next(.35f, .6f) * wake;
            system.Emit(new ParticleSystem.EmitParams
            {
                position = datum.InverseTransformPoint(point),
                velocity = datum.InverseTransformDirection(kick),
                startSize = Next(5f, 11f) * (.7f + .6f * wake),
                startLifetime = Next(3f, 6f),
                rotation = Next(0f, 360f),
                startColor = tint,
                applyShapeToPosition = false,
            }, 1);
        }
    }

    private float Next(float min, float max)
    {
        noise ^= noise << 13; noise ^= noise >> 17; noise ^= noise << 5;
        return min + (max - min) * (noise & 0xFFFFFF) / 16777216f;
    }

    private bool Ensure()
    {
        if (system != null) return true;
        Material puff = SmokeFx.Puff;
        if (puff == null) return false;
        root = new GameObject("BoscaliDustWake") { hideFlags = HideFlags.DontSave };
        system = root.AddComponent<ParticleSystem>();
        system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = system.main;
        main.playOnAwake = false;
        main.loop = true;
        main.maxParticles = MaxParticles;
        main.simulationSpace = ParticleSystemSimulationSpace.Custom;
        main.customSimulationSpace = Datum.origin;
        main.startSpeed = 0f;
        main.gravityModifier = -.02f;
        var emission = system.emission;
        emission.rateOverTime = 0f;
        var shape = system.shape;
        shape.enabled = false;

        var drag = system.limitVelocityOverLifetime;
        drag.enabled = true;
        drag.drag = .3f;
        drag.multiplyDragByParticleSize = false;
        var size = system.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, .5f, 1f, 3f));
        var colour = system.colorOverLifetime;
        colour.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, .08f), new GradientAlphaKey(.6f, .5f), new GradientAlphaKey(0f, 1f) });
        colour.color = gradient;
        var renderer = root.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.sharedMaterial = puff;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.maxParticleSize = .6f;
        system.Play();
        return true;
    }

    internal void Reset()
    {
        carry.Clear();
        if (root != null) Object.Destroy(root);
        root = null;
        system = null;
    }
}

internal static class RunwaySurfaceMath
{
    public static float AdvanceWetness(float current, float rain01, float dt)
    {
        float from = Scalar.Clamp01(current);
        float target = Scalar.Clamp01(rain01);
        float step = System.Math.Max(0f, dt) / (target > from ? 30f : 150f);
        return target > from ? System.Math.Min(target, from + step) : System.Math.Max(target, from - step);
    }

    public static float SprayStrength(float speedMps, float agl, float wetness)
    {
        if (wetness <= 0.08f || speedMps < 14f || agl > 2.2f) return 0f;
        float speed = Scalar.SmoothStep(14f, 85f, speedMps);
        float ground = 1f - Scalar.SmoothStep(0.6f, 2.2f, agl);
        return Scalar.Clamp01(speed * ground * Scalar.Clamp01(wetness));
    }

    public static float TouchdownIntensity(float sinkMps, float speedMps)
    {
        if (speedMps < 15f) return 0f;
        float impact = Scalar.SmoothStep(0.4f, 6.5f, System.Math.Abs(sinkMps));
        float roll = Scalar.SmoothStep(15f, 65f, speedMps);
        return Scalar.Clamp01((0.35f + 0.65f * impact) * roll);
    }
}

internal sealed class RunwaySurfaceFx
{
    private const int MaxParticles = 320;
    private const float Reach = 3000f, SprayRate = 75f;
    private static readonly Color SmokeTint = new Color(0.84f, 0.84f, 0.86f);
    private static readonly Color SprayTint = new Color(0.76f, 0.80f, 0.86f);

    private struct TrackState { public bool Grounded; public float LastVy; public float Carry; public int Seen; }

    private GameObject root;
    private ParticleSystem system;
    private readonly Dictionary<int, TrackState> tracked = new Dictionary<int, TrackState>(16);
    private readonly List<int> prune = new List<int>(8);
    private uint noise = 0x9E3779B9u;
    private float wetness;
    private int frame;

    internal int Particles => system != null ? system.particleCount : 0;

    internal void Tick(Vector3 eye, bool enabled, float rain01, float light, float dt)
    {
        frame++;
        wetness = RunwaySurfaceMath.AdvanceWetness(wetness, rain01, dt);
        List<Aircraft> aircraft = UnitRegistry.allAircraft;
        if (enabled && aircraft != null && Datum.origin != null)
        {
            float seaY = Datum.LocalSeaY;
            for (int i = 0; i < aircraft.Count; i++)
            {
                Aircraft plane = aircraft[i];
                if (plane == null || plane.disabled || plane.rb == null) continue;
                Vector3 at = plane.transform.position;
                if ((at - eye).sqrMagnitude > Reach * Reach) continue;
                float agl = plane.radarAlt;
                // Ignore aircraft flying over open sea (SeaSpray handles water).
                if (agl > at.y - seaY - 1.5f) continue;

                int id = plane.GetInstanceID();
                bool known = tracked.TryGetValue(id, out TrackState st);
                bool onGround = agl <= 1.25f;
                float vy = plane.rb.linearVelocity.y;
                if (known && onGround && !st.Grounded)
                {
                    float puff = RunwaySurfaceMath.TouchdownIntensity(st.LastVy, plane.speed);
                    if (puff > 0.05f) EmitTouchdown(plane, at, agl, puff, light);
                }
                st.Grounded = onGround || (st.Grounded && agl < 1.8f);
                st.LastVy = vy;
                st.Seen = frame;

                float spray = RunwaySurfaceMath.SprayStrength(plane.speed, agl, wetness);
                if (spray > 0.02f)
                {
                    st.Carry += SprayRate * spray * dt;
                    int count = Mathf.Min((int)st.Carry, 10);
                    st.Carry -= (int)st.Carry;
                    if (count > 0) EmitSpray(plane, at, agl, spray, count, light);
                }
                else st.Carry = 0f;
                tracked[id] = st;
            }
        }
        if ((frame & 31) == 0 && tracked.Count > 0)
        {
            prune.Clear();
            foreach (KeyValuePair<int, TrackState> kv in tracked) if (kv.Value.Seen != frame) prune.Add(kv.Key);
            for (int i = 0; i < prune.Count; i++) tracked.Remove(prune[i]);
        }
        if (root != null && root.activeSelf && system != null && system.particleCount == 0 && !enabled) root.SetActive(false);
    }

    internal void Touchdown(Aircraft plane, float sinkMps, float light)
    {
        if (plane == null || plane.rb == null || Datum.origin == null) return;
        Vector3 at = plane.transform.position;
        float agl = plane.radarAlt;
        if (agl > at.y - Datum.LocalSeaY - 1.5f) return;
        float puff = RunwaySurfaceMath.TouchdownIntensity(sinkMps, plane.speed);
        if (puff > 0.05f) EmitTouchdown(plane, at, agl, puff, light);
    }

    private void EmitTouchdown(Aircraft plane, Vector3 at, float agl, float strength, float light)
    {
        if (!Ensure()) return;
        if (!root.activeSelf) root.SetActive(true);
        Vector3 vel = plane.rb.linearVelocity;
        Vector3 flat = new Vector3(vel.x, 0f, vel.z);
        Vector3 fwd = flat.sqrMagnitude > 1f ? flat.normalized : plane.transform.forward;
        Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;
        float track = Mathf.Clamp(plane.maxRadius * 0.28f, 1.1f, 3.8f);
        float groundY = at.y - agl + 0.25f;
        int puffs = 4 + Mathf.RoundToInt(strength * 6f);
        Transform datum = Datum.origin;
        Color tint = SmokeTint * light;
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

    private void EmitSpray(Aircraft plane, Vector3 at, float agl, float strength, int count, float light)
    {
        if (!Ensure()) return;
        if (!root.activeSelf) root.SetActive(true);
        Vector3 vel = plane.rb.linearVelocity;
        Vector3 flat = new Vector3(vel.x, 0f, vel.z);
        Vector3 fwd = flat.sqrMagnitude > 1f ? flat.normalized : plane.transform.forward;
        Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;
        float track = Mathf.Clamp(plane.maxRadius * 0.28f, 1.1f, 3.8f);
        float groundY = at.y - agl + 0.2f;
        Transform datum = Datum.origin;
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
        noise ^= noise << 13; noise ^= noise >> 17; noise ^= noise << 5;
        return min + (max - min) * (noise & 0xFFFFFFu) / 16777216f;
    }

    private bool Ensure()
    {
        if (system != null) return true;
        Material puff = SmokeFx.Puff;
        if (puff == null) return false;
        root = new GameObject("BoscaliRunwaySurface") { hideFlags = HideFlags.DontSave };
        system = root.AddComponent<ParticleSystem>();
        system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = system.main;
        main.playOnAwake = false;
        main.loop = true;
        main.maxParticles = MaxParticles;
        main.simulationSpace = ParticleSystemSimulationSpace.Custom;
        main.customSimulationSpace = Datum.origin;
        main.startSpeed = 0f;
        main.gravityModifier = 0.08f;
        var emission = system.emission;
        emission.rateOverTime = 0f;
        var shape = system.shape;
        shape.enabled = false;
        var drag = system.limitVelocityOverLifetime;
        drag.enabled = true;
        drag.drag = 0.9f;
        drag.multiplyDragByParticleSize = false;
        var size = system.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.55f, 1f, 2.4f));
        var colour = system.colorOverLifetime;
        colour.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.12f), new GradientAlphaKey(0.5f, 0.55f), new GradientAlphaKey(0f, 1f) });
        colour.color = gradient;
        var renderer = root.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.sharedMaterial = puff;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.maxParticleSize = 0.45f;
        system.Play();
        return true;
    }

    internal void Reset()
    {
        tracked.Clear();
        prune.Clear();
        wetness = 0f;
        if (root != null) Object.Destroy(root);
        root = null;
        system = null;
    }
}
