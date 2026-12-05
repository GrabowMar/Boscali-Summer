using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects.Fx;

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
        if (root != null && root.activeSelf && system.particleCount == 0 && !enabled) root.SetActive(false);
    }

    private void Emit(Aircraft plane, Vector3 at, float agl, float radius, float wake, float light, float dt)
    {
        if (!Ensure()) return;
        if (!root.activeSelf) root.SetActive(true);
        int id = plane.GetInstanceID();
        carry.TryGetValue(id, out float owed);
        owed += RatePerSecond * wake * dt;
        int count = Mathf.Min((int)owed, 24);
        carry[id] = owed - (int)owed;
        if (count <= 0) return;
        Vector3 velocity = plane.rb.velocity;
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
