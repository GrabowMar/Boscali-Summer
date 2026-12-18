using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using UnityEngine;
using UnityEngine.Rendering;

namespace BoscaliSummer.Features.Airframes.Presentation;

internal sealed class Watchtower2Gimbal : MonoBehaviour
{
    private Aircraft aircraft;
    private Transform ball;
    private Transform sensor;
    private Transform auxTurret;
    private Quaternion ballRest;
    private Quaternion auxRest;
    private float scanPhase;

    private void Awake()
    {
        if (Application.isBatchMode)
        {
            enabled = false;
            return;
        }
        aircraft = GetComponentInParent<Aircraft>();
        Transform art = transform.Find("StoreArt_" + StoreArt.Watchtower);
        Transform searchRoot = art != null ? art : transform;
        ball = StoreArt.Joint(searchRoot, "Ball");
        sensor = StoreArt.Joint(searchRoot, "Sensor");
        auxTurret = StoreArt.Joint(searchRoot, "AuxTurret");
        if (ball == null && sensor == null && auxTurret == null)
        {
            enabled = false;
            return;
        }
        if (ball != null) ballRest = ball.localRotation;
        if (auxTurret != null) auxRest = auxTurret.localRotation;
    }

    private void LateUpdate()
    {
        if (aircraft == null || aircraft.disabled) return;
        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        bool hasTargets = Watchtower2Service.TryGetAimTargets(aircraft, out Vector3 primary, out Vector3 aux, out bool hasAux);
        if (hasTargets)
        {
            if (ball != null) SlewTowards(ball, primary, dt * 8f);
            else if (sensor != null) SlewTowards(sensor, primary, dt * 8f);

            if (auxTurret != null) SlewTowards(auxTurret, hasAux ? aux : primary, dt * 6f);
            return;
        }

        // Gentle idle scan sweep when no active laser target is assigned.
        scanPhase += dt * 0.7f;
        float yaw = Mathf.Sin(scanPhase) * 28f;
        float pitch = 14f + Mathf.Cos(scanPhase * 0.6f) * 8f;
        if (ball != null)
            ball.localRotation = Quaternion.Slerp(ball.localRotation, ballRest * Quaternion.Euler(pitch, yaw, 0f), dt * 3f);
        if (auxTurret != null)
            auxTurret.localRotation = Quaternion.Slerp(auxTurret.localRotation, auxRest * Quaternion.Euler(pitch * 0.6f, -yaw * 0.8f, 0f), dt * 3f);
    }

    private static void SlewTowards(Transform joint, Vector3 worldTarget, float t)
    {
        Vector3 dir = worldTarget - joint.position;
        if (dir.sqrMagnitude < 1f) return;
        Quaternion wanted = Quaternion.LookRotation(dir.normalized, Vector3.up);
        joint.rotation = Quaternion.Slerp(joint.rotation, wanted, Mathf.Clamp01(t));
    }
}

internal static class VeilCloudFx
{
    private sealed class CloudView : MonoBehaviour
    {
        private uint cloudId;
        private GlobalPosition anchor;
        private float expiresAt;
        private ParticleSystem burstSystem;
        private ParticleSystem bankSystem;
        private bool built;
        private bool dissipating;

        internal void Configure(uint id, GlobalPosition pos, float radius, float remainingS)
        {
            cloudId = id;
            anchor = pos;
            expiresAt = Time.time + Mathf.Max(0.5f, remainingS);
            dissipating = false;
            transform.position = pos.ToLocalPosition();
            if (!built)
            {
                built = true;
                BuildSystems(Mathf.Max(20f, radius));
            }
        }

        internal void BeginDissipate()
        {
            if (dissipating) return;
            dissipating = true;
            if (burstSystem != null) burstSystem.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            if (bankSystem != null) bankSystem.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            Live.Remove(cloudId);
            Destroy(gameObject, 11f);
            enabled = false;
        }

        private void Update()
        {
            if (Time.time >= expiresAt)
            {
                BeginDissipate();
                return;
            }
            transform.position = anchor.ToLocalPosition();
        }

        private void OnDestroy() => Live.Remove(cloudId);

        private void BuildSystems(float radius)
        {
            Material smokeMat = SmokeFx.Puff;
            Material glowMat = GlowFx.Glow;
            float scale = Mathf.Clamp(FxBus.Scales.Particles, 0.35f, 1.5f);

            if (smokeMat != null)
            {
                int burstCount = Mathf.Clamp(Mathf.RoundToInt(54f * scale), 24, 72);
                burstSystem = VfxBuild.CreateParticles("VeilBurst", transform, smokeMat, burstCount + 8,
                    ParticleSystemSimulationSpace.Custom, loop: false, playOnAwake: false, gravity: -0.015f,
                    emissionEnabled: true, shapeEnabled: true,
                    culling: ParticleSystemCullingMode.AlwaysSimulate, renderMode: ParticleSystemRenderMode.Billboard,
                    maxParticleSize: 0.85f, minParticleSize: 0f);
                ParticleSystem.MainModule bm = burstSystem.main;
                bm.customSimulationSpace = Datum.origin;
                bm.duration = 2.2f;
                bm.startLifetime = new ParticleSystem.MinMaxCurve(10f, 15f);
                bm.startSpeed = new ParticleSystem.MinMaxCurve(radius * 0.14f, radius * 0.28f);
                bm.startSize = new ParticleSystem.MinMaxCurve(radius * 0.36f, radius * 0.56f);
                bm.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
                bm.startColor = new ParticleSystem.MinMaxGradient(
                    new Color(0.78f, 0.82f, 0.86f, 0.95f),
                    new Color(0.58f, 0.63f, 0.69f, 0.88f));
                ParticleSystem.EmissionModule be = burstSystem.emission;
                be.rateOverTime = 0f;
                be.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)burstCount) });
                ParticleSystem.ShapeModule bs = burstSystem.shape;
                bs.shapeType = ParticleSystemShapeType.Sphere;
                bs.radius = radius * 0.14f;
                bs.scale = new Vector3(1f, 0.38f, 1f);
                ParticleSystem.LimitVelocityOverLifetimeModule bDrag = burstSystem.limitVelocityOverLifetime;
                bDrag.enabled = true;
                bDrag.drag = 1.65f;
                bDrag.multiplyDragByParticleSize = false;
                bDrag.multiplyDragByParticleVelocity = false;
                ConfigureSmokeCurves(burstSystem, 0.58f, 1.85f, peakAlpha: 0.98f);
                burstSystem.gameObject.SetActive(true);
                burstSystem.Play();

                int bankMax = Mathf.Clamp(Mathf.RoundToInt(110f * scale), 48, 140);
                bankSystem = VfxBuild.CreateParticles("VeilBank", transform, smokeMat, bankMax,
                    ParticleSystemSimulationSpace.Custom, loop: true, playOnAwake: false, gravity: -0.01f,
                    emissionEnabled: true, shapeEnabled: true,
                    culling: ParticleSystemCullingMode.AlwaysSimulate, renderMode: ParticleSystemRenderMode.Billboard,
                    maxParticleSize: 0.85f, minParticleSize: 0f);
                ParticleSystem.MainModule sm = bankSystem.main;
                sm.customSimulationSpace = Datum.origin;
                sm.startLifetime = new ParticleSystem.MinMaxCurve(9f, 14f);
                sm.startSpeed = new ParticleSystem.MinMaxCurve(1.5f, 5f);
                sm.startSize = new ParticleSystem.MinMaxCurve(radius * 0.42f, radius * 0.66f);
                sm.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
                sm.startColor = new ParticleSystem.MinMaxGradient(
                    new Color(0.72f, 0.76f, 0.81f, 0.93f),
                    new Color(0.52f, 0.57f, 0.63f, 0.84f));
                ParticleSystem.EmissionModule se = bankSystem.emission;
                se.rateOverTime = Mathf.Max(6f, 11f * scale);
                se.SetBursts(new[] { new ParticleSystem.Burst(0.15f, (short)Mathf.Min(48, bankMax / 2)) });
                ParticleSystem.ShapeModule ss = bankSystem.shape;
                ss.shapeType = ParticleSystemShapeType.Sphere;
                ss.radius = radius * 0.42f;
                ss.scale = new Vector3(1f, 0.36f, 1f);
                ParticleSystem.NoiseModule sn = bankSystem.noise;
                sn.enabled = true;
                sn.quality = ParticleSystemNoiseQuality.Low;
                sn.strength = 3.0f;
                sn.frequency = 0.16f;
                sn.scrollSpeed = 0.18f;
                ParticleSystem.RotationOverLifetimeModule sr = bankSystem.rotationOverLifetime;
                sr.enabled = true;
                sr.z = new ParticleSystem.MinMaxCurve(-0.22f, 0.22f);
                ConfigureSmokeCurves(bankSystem, 0.68f, 1.55f, peakAlpha: 0.95f);
                bankSystem.gameObject.SetActive(true);
                bankSystem.Play();
            }

            if (glowMat != null)
            {
                ParticleSystem pop = VfxBuild.CreateParticles("VeilPop", transform, glowMat, 16,
                    ParticleSystemSimulationSpace.Local, loop: false, playOnAwake: false, gravity: 0f,
                    emissionEnabled: true, shapeEnabled: true,
                    culling: ParticleSystemCullingMode.AlwaysSimulate, renderMode: ParticleSystemRenderMode.Billboard,
                    maxParticleSize: 0.22f, minParticleSize: 0f);
                ParticleSystem.MainModule pm = pop.main;
                pm.duration = 0.4f;
                pm.startLifetime = new ParticleSystem.MinMaxCurve(0.14f, 0.28f);
                pm.startSpeed = new ParticleSystem.MinMaxCurve(12f, 28f);
                pm.startSize = new ParticleSystem.MinMaxCurve(8f, 18f);
                pm.startColor = new ParticleSystem.MinMaxGradient(
                    new Color(1f, 0.92f, 0.72f, 0.85f),
                    new Color(1f, 0.72f, 0.38f, 0.70f));
                ParticleSystem.EmissionModule pe = pop.emission;
                pe.rateOverTime = 0f;
                pe.SetBursts(new[] { new ParticleSystem.Burst(0f, 10) });
                ParticleSystem.ShapeModule psShape = pop.shape;
                psShape.shapeType = ParticleSystemShapeType.Sphere;
                psShape.radius = 2f;
                ConfigureFadeOut(pop, 1f, 1.8f);
                pop.gameObject.SetActive(true);
                pop.Play();
            }
        }
    }

    private static readonly Dictionary<uint, CloudView> Live = new Dictionary<uint, CloudView>();

    internal static void Sync(uint cloudId, GlobalPosition pos, float radius, float remainingS, bool active)
    {
        if (Application.isBatchMode || Datum.origin == null) return;
        if (!active)
        {
            if (Live.TryGetValue(cloudId, out CloudView existing))
            {
                Live.Remove(cloudId);
                if (existing != null) existing.BeginDissipate();
            }
            return;
        }

        if (!Live.TryGetValue(cloudId, out CloudView view) || view == null)
        {
            var root = new GameObject("VeilCloud_" + cloudId);
            root.transform.SetParent(Datum.origin, false);
            view = root.AddComponent<CloudView>();
            Live[cloudId] = view;
        }
        view.Configure(cloudId, pos, radius, remainingS);
    }

    internal static void ClearAll()
    {
        foreach (CloudView view in Live.Values)
            if (view != null) UnityEngine.Object.Destroy(view.gameObject);
        Live.Clear();
    }

    internal static void ConfigureSmokeCurves(ParticleSystem ps, float startScale, float endScale, float peakAlpha)
    {
        ParticleSystem.SizeOverLifetimeModule size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, startScale),
            new Keyframe(0.25f, Mathf.Lerp(startScale, endScale, 0.55f)),
            new Keyframe(1f, endScale)));

        ParticleSystem.ColorOverLifetimeModule col = ps.colorOverLifetime;
        col.enabled = true;
        var grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(peakAlpha, 0.14f),
                new GradientAlphaKey(peakAlpha * 0.78f, 0.68f),
                new GradientAlphaKey(0f, 1f),
            });
        col.color = grad;
    }

    internal static void ConfigureFadeOut(ParticleSystem ps, float startScale, float endScale)
    {
        ParticleSystem.SizeOverLifetimeModule size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, startScale),
            new Keyframe(1f, endScale)));

        ParticleSystem.ColorOverLifetimeModule col = ps.colorOverLifetime;
        col.enabled = true;
        var grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
        col.color = grad;
    }
}

internal static class TempestCloudFx
{
    private sealed class FlashDecay : MonoBehaviour
    {
        private Light flash;
        private float startIntensity;
        private float duration;
        private float bornAt;

        internal void Setup(Light light, float intensity, float lifeS)
        {
            flash = light;
            startIntensity = intensity;
            duration = Mathf.Max(0.1f, lifeS);
            bornAt = Time.time;
        }

        private void Update()
        {
            float t = (Time.time - bornAt) / duration;
            if (t >= 1f || flash == null)
            {
                if (flash != null) flash.enabled = false;
                enabled = false;
                return;
            }
            float ease = 1f - t;
            flash.intensity = startIntensity * ease * ease;
        }
    }

    internal static void Play(byte stage, GlobalPosition pos, float radius)
    {
        if (Application.isBatchMode || Datum.origin == null) return;
        float r = Mathf.Max(25f, radius);
        Vector3 local = pos.ToLocalPosition();
        float scale = Mathf.Clamp(FxBus.Scales.Particles, 0.4f, 1.5f);

        if (stage == TempestNet.StageIgnite) PlayIgnite(local, r, scale);
        else PlayDisperse(local, r, scale);
    }

    private static void PlayDisperse(Vector3 localPos, float r, float scale)
    {
        Material smokeMat = SmokeFx.Puff;
        if (smokeMat == null) return;

        var root = new GameObject("TempestAerosolFx");
        root.transform.SetParent(Datum.origin, false);
        root.transform.position = localPos;

        int count = Mathf.Clamp(Mathf.RoundToInt(48f * scale), 22, 64);
        ParticleSystem mist = VfxBuild.CreateParticles("TempestMist", root.transform, smokeMat, count + 4,
            ParticleSystemSimulationSpace.Custom, loop: false, playOnAwake: false, gravity: 0.04f,
            emissionEnabled: true, shapeEnabled: true,
            culling: ParticleSystemCullingMode.AlwaysSimulate, renderMode: ParticleSystemRenderMode.Billboard,
            maxParticleSize: 0.55f, minParticleSize: 0f);
        ParticleSystem.MainModule main = mist.main;
        main.customSimulationSpace = Datum.origin;
        main.duration = 1.6f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.85f, 1.25f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(r * 0.75f, r * 1.35f);
        main.startSize = new ParticleSystem.MinMaxCurve(r * 0.24f, r * 0.42f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(0.76f, 0.71f, 0.62f, 0.42f),
            new Color(0.62f, 0.58f, 0.52f, 0.30f));
        ParticleSystem.EmissionModule em = mist.emission;
        em.rateOverTime = 0f;
        em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)count) });
        ParticleSystem.ShapeModule shape = mist.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = r * 0.10f;
        shape.scale = new Vector3(1f, 0.38f, 1f);
        ParticleSystem.LimitVelocityOverLifetimeModule drag = mist.limitVelocityOverLifetime;
        drag.enabled = true;
        drag.drag = 2.4f;
        drag.multiplyDragByParticleSize = false;
        drag.multiplyDragByParticleVelocity = false;
        VeilCloudFx.ConfigureSmokeCurves(mist, 0.55f, 1.75f, peakAlpha: 0.85f);
        mist.gameObject.SetActive(true);
        mist.Play();

        UnityEngine.Object.Destroy(root, 2.5f);
    }

    private static void PlayIgnite(Vector3 localPos, float r, float scale)
    {
        Material smokeMat = SmokeFx.Puff;
        Material glowMat = GlowFx.Glow;
        if (smokeMat == null && glowMat == null) return;

        var root = new GameObject("TempestIgniteFx");
        root.transform.SetParent(Datum.origin, false);
        root.transform.position = localPos;

        // 1. Expanding multi-puff thermobaric fireball (textured incandescent puffs, never a flat solid sphere).
        if (glowMat != null)
        {
            int fireCount = Mathf.Clamp(Mathf.RoundToInt(42f * scale), 20, 56);
            ParticleSystem fire = VfxBuild.CreateParticles("TempestFireball", root.transform, glowMat, fireCount + 4,
                ParticleSystemSimulationSpace.Custom, loop: false, playOnAwake: false, gravity: -0.18f,
                emissionEnabled: true, shapeEnabled: true,
                culling: ParticleSystemCullingMode.AlwaysSimulate, renderMode: ParticleSystemRenderMode.Billboard,
                maxParticleSize: 0.58f, minParticleSize: 0f);
            ParticleSystem.MainModule fm = fire.main;
            fm.customSimulationSpace = Datum.origin;
            fm.duration = 2.2f;
            fm.startLifetime = new ParticleSystem.MinMaxCurve(0.85f, 1.75f);
            fm.startSpeed = new ParticleSystem.MinMaxCurve(r * 0.45f, r * 0.95f);
            fm.startSize = new ParticleSystem.MinMaxCurve(r * 0.36f, r * 0.68f);
            fm.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            fm.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1f, 0.78f, 0.36f, 0.88f),
                new Color(1f, 0.48f, 0.14f, 0.78f));
            ParticleSystem.EmissionModule fe = fire.emission;
            fe.rateOverTime = 0f;
            fe.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)fireCount) });
            ParticleSystem.ShapeModule fs = fire.shape;
            fs.shapeType = ParticleSystemShapeType.Sphere;
            fs.radius = r * 0.22f;
            fs.scale = new Vector3(1f, 0.45f, 1f);
            ParticleSystem.LimitVelocityOverLifetimeModule fDrag = fire.limitVelocityOverLifetime;
            fDrag.enabled = true;
            fDrag.drag = 1.95f;
            fDrag.multiplyDragByParticleSize = false;
            fDrag.multiplyDragByParticleVelocity = false;
            ParticleSystem.SizeOverLifetimeModule fSize = fire.sizeOverLifetime;
            fSize.enabled = true;
            fSize.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.45f), new Keyframe(0.22f, 1.15f), new Keyframe(1f, 1.55f)));
            ParticleSystem.ColorOverLifetimeModule fCol = fire.colorOverLifetime;
            fCol.enabled = true;
            var fGrad = new Gradient();
            fGrad.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(1f, 0.96f, 0.78f), 0f),
                    new GradientColorKey(new Color(1f, 0.52f, 0.12f), 0.30f),
                    new GradientColorKey(new Color(0.62f, 0.14f, 0.03f), 0.72f),
                    new GradientColorKey(new Color(0.25f, 0.05f, 0.01f), 1f),
                },
                new[]
                {
                    new GradientAlphaKey(0.95f, 0f),
                    new GradientAlphaKey(0.85f, 0.25f),
                    new GradientAlphaKey(0.35f, 0.68f),
                    new GradientAlphaKey(0f, 1f),
                });
            fCol.color = fGrad;
            fire.gameObject.SetActive(true);
            fire.Play();

            // Hot ember sparks blown outward by the overpressure wave.
            int emberCount = Mathf.Clamp(Mathf.RoundToInt(52f * scale), 24, 72);
            ParticleSystem embers = VfxBuild.CreateParticles("TempestEmbers", root.transform, glowMat, emberCount + 4,
                ParticleSystemSimulationSpace.Custom, loop: false, playOnAwake: false, gravity: 0.75f,
                emissionEnabled: true, shapeEnabled: true,
                culling: ParticleSystemCullingMode.AlwaysSimulate, renderMode: ParticleSystemRenderMode.Stretch,
                maxParticleSize: 0.08f, minParticleSize: 0f);
            ParticleSystem.MainModule emm = embers.main;
            emm.customSimulationSpace = Datum.origin;
            emm.duration = 2.8f;
            emm.startLifetime = new ParticleSystem.MinMaxCurve(1.1f, 2.4f);
            emm.startSpeed = new ParticleSystem.MinMaxCurve(42f, 105f);
            emm.startSize = new ParticleSystem.MinMaxCurve(0.55f, 1.35f);
            emm.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1f, 0.85f, 0.38f, 1f),
                new Color(1f, 0.48f, 0.12f, 0.92f));
            ParticleSystem.EmissionModule eme = embers.emission;
            eme.rateOverTime = 0f;
            eme.SetBursts(new[] { new ParticleSystem.Burst(0.02f, (short)emberCount) });
            ParticleSystem.ShapeModule ems = embers.shape;
            ems.shapeType = ParticleSystemShapeType.Hemisphere;
            ems.radius = r * 0.24f;
            ParticleSystemRenderer emr = embers.GetComponent<ParticleSystemRenderer>();
            emr.lengthScale = 3.2f;
            emr.velocityScale = 0.06f;
            VeilCloudFx.ConfigureFadeOut(embers, 1f, 0.25f);
            embers.gameObject.SetActive(true);
            embers.Play();
        }

        // 2. Ground shockwave dust ring + buoyant dark thermal smoke column.
        if (smokeMat != null)
        {
            int ringCount = Mathf.Clamp(Mathf.RoundToInt(30f * scale), 16, 44);
            ParticleSystem ring = VfxBuild.CreateParticles("TempestShockRing", root.transform, smokeMat, ringCount + 4,
                ParticleSystemSimulationSpace.Custom, loop: false, playOnAwake: false, gravity: 0.02f,
                emissionEnabled: true, shapeEnabled: true,
                culling: ParticleSystemCullingMode.AlwaysSimulate, renderMode: ParticleSystemRenderMode.Billboard,
                maxParticleSize: 0.56f, minParticleSize: 0f);
            ring.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            ParticleSystem.MainModule rm = ring.main;
            rm.customSimulationSpace = Datum.origin;
            rm.duration = 4.5f;
            rm.startLifetime = new ParticleSystem.MinMaxCurve(2.4f, 4.0f);
            rm.startSpeed = new ParticleSystem.MinMaxCurve(r * 0.65f, r * 1.10f);
            rm.startSize = new ParticleSystem.MinMaxCurve(r * 0.15f, r * 0.28f);
            rm.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            rm.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.36f, 0.30f, 0.24f, 0.48f),
                new Color(0.24f, 0.21f, 0.17f, 0.38f));
            ParticleSystem.EmissionModule re = ring.emission;
            re.rateOverTime = 0f;
            re.SetBursts(new[] { new ParticleSystem.Burst(0.03f, (short)ringCount) });
            ParticleSystem.ShapeModule rs = ring.shape;
            rs.shapeType = ParticleSystemShapeType.Circle;
            rs.radius = r * 0.22f;
            rs.radiusThickness = 0.22f;
            ParticleSystem.LimitVelocityOverLifetimeModule rDrag = ring.limitVelocityOverLifetime;
            rDrag.enabled = true;
            rDrag.drag = 1.65f;
            rDrag.multiplyDragByParticleSize = false;
            rDrag.multiplyDragByParticleVelocity = false;
            VeilCloudFx.ConfigureSmokeCurves(ring, 0.55f, 1.95f, peakAlpha: 0.72f);
            ring.gameObject.SetActive(true);
            ring.Play();

            int plumeCount = Mathf.Clamp(Mathf.RoundToInt(44f * scale), 20, 60);
            ParticleSystem plume = VfxBuild.CreateParticles("TempestThermalPlume", root.transform, smokeMat, plumeCount + 4,
                ParticleSystemSimulationSpace.Custom, loop: false, playOnAwake: false, gravity: -0.12f,
                emissionEnabled: true, shapeEnabled: true,
                culling: ParticleSystemCullingMode.AlwaysSimulate, renderMode: ParticleSystemRenderMode.Billboard,
                maxParticleSize: 0.60f, minParticleSize: 0f);
            plume.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            ParticleSystem.MainModule pm = plume.main;
            pm.customSimulationSpace = Datum.origin;
            pm.duration = 9.5f;
            pm.startLifetime = new ParticleSystem.MinMaxCurve(5.5f, 9.0f);
            pm.startSpeed = new ParticleSystem.MinMaxCurve(22f, 54f);
            pm.startSize = new ParticleSystem.MinMaxCurve(r * 0.32f, r * 0.56f);
            pm.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            pm.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.28f, 0.22f, 0.18f, 0.72f),
                new Color(0.15f, 0.15f, 0.16f, 0.62f));
            ParticleSystem.EmissionModule pe = plume.emission;
            pe.rateOverTime = 0f;
            pe.SetBursts(new[]
            {
                new ParticleSystem.Burst(0.08f, (short)(plumeCount / 2)),
                new ParticleSystem.Burst(0.45f, (short)(plumeCount - plumeCount / 2)),
            });
            ParticleSystem.ShapeModule psShape = plume.shape;
            psShape.shapeType = ParticleSystemShapeType.Cone;
            psShape.angle = 26f;
            psShape.radius = r * 0.22f;
            ParticleSystem.LimitVelocityOverLifetimeModule pDrag = plume.limitVelocityOverLifetime;
            pDrag.enabled = true;
            pDrag.drag = 0.55f;
            pDrag.multiplyDragByParticleSize = false;
            pDrag.multiplyDragByParticleVelocity = false;
            VeilCloudFx.ConfigureSmokeCurves(plume, 0.65f, 2.2f, peakAlpha: 0.90f);
            plume.gameObject.SetActive(true);
            plume.Play();
        }

        // 3. Brief warm illumination flash on surrounding ground/armor (kept local so it does not wash out the terrain).
        var lightGo = new GameObject("TempestFlash");
        lightGo.transform.SetParent(root.transform, false);
        lightGo.transform.localPosition = Vector3.up * 6f;
        Light light = lightGo.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = new Color(1f, 0.56f, 0.20f);
        light.range = Mathf.Clamp(r * 0.75f, 30f, 80f);
        light.intensity = 1.6f;
        light.shadows = LightShadows.None;
        lightGo.AddComponent<FlashDecay>().Setup(light, 1.6f, 0.4f);

        UnityEngine.Object.Destroy(root, 11.5f);
    }
}

internal static class TectonBoreholeFx
{
    internal static void Play(byte stage, GlobalPosition pos, Vector3 normal, float delayS)
    {
        if (Application.isBatchMode || Datum.origin == null) return;
        Vector3 local = pos.ToLocalPosition();
        Vector3 axis = normal.sqrMagnitude > 1e-4f ? normal.normalized : Vector3.up;
        float scale = Mathf.Clamp(FxBus.Scales.Particles, 0.4f, 1.5f);

        if (stage == TectonNet.StageBlast) PlayBlast(local, axis, scale);
        else PlayBurrow(local, axis, Mathf.Max(0.4f, delayS), scale);
    }

    private static void PlayBurrow(Vector3 localPos, Vector3 axis, float delayS, float scale)
    {
        if (GameAssets.i != null && GameAssets.i.contactDust != null)
        {
            GameObject contact = UnityEngine.Object.Instantiate(GameAssets.i.contactDust, localPos, Quaternion.LookRotation(axis));
            contact.SetActive(true);
            UnityEngine.Object.Destroy(contact, 4f);
        }

        Material smokeMat = SmokeFx.Puff;
        Material glowMat = GlowFx.Glow;
        if (smokeMat == null && glowMat == null) return;

        var root = new GameObject("TectonBoreholeTremorFx");
        root.transform.SetParent(Datum.origin, false);
        root.transform.SetPositionAndRotation(localPos, Quaternion.LookRotation(axis));

        if (smokeMat != null)
        {
            int burstCount = Mathf.Clamp(Mathf.RoundToInt(28f * scale), 14, 40);
            ParticleSystem jet = VfxBuild.CreateParticles("TectonEntryJet", root.transform, smokeMat, burstCount + 36,
                ParticleSystemSimulationSpace.Custom, loop: false, playOnAwake: false, gravity: 0.38f,
                emissionEnabled: true, shapeEnabled: true,
                culling: ParticleSystemCullingMode.AlwaysSimulate, renderMode: ParticleSystemRenderMode.Billboard,
                maxParticleSize: 0.45f, minParticleSize: 0f);
            ParticleSystem.MainModule jm = jet.main;
            jm.customSimulationSpace = Datum.origin;
            jm.duration = delayS;
            jm.startLifetime = new ParticleSystem.MinMaxCurve(1.4f, 2.5f);
            jm.startSpeed = new ParticleSystem.MinMaxCurve(16f, 40f);
            jm.startSize = new ParticleSystem.MinMaxCurve(5.5f, 11.5f);
            jm.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            jm.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.46f, 0.39f, 0.31f, 0.82f),
                new Color(0.32f, 0.28f, 0.24f, 0.72f));
            ParticleSystem.EmissionModule je = jet.emission;
            je.rateOverTime = 16f * scale;
            je.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)burstCount) });
            ParticleSystem.ShapeModule js = jet.shape;
            js.shapeType = ParticleSystemShapeType.Cone;
            js.angle = 15f;
            js.radius = 1.8f;
            VeilCloudFx.ConfigureSmokeCurves(jet, 0.45f, 2.1f, peakAlpha: 0.85f);
            jet.gameObject.SetActive(true);
            jet.Play();
        }

        if (glowMat != null)
        {
            int sparksCount = Mathf.Clamp(Mathf.RoundToInt(32f * scale), 14, 48);
            ParticleSystem sparks = VfxBuild.CreateParticles("TectonEntrySparks", root.transform, glowMat, sparksCount + 4,
                ParticleSystemSimulationSpace.Custom, loop: false, playOnAwake: false, gravity: 1.1f,
                emissionEnabled: true, shapeEnabled: true,
                culling: ParticleSystemCullingMode.AlwaysSimulate, renderMode: ParticleSystemRenderMode.Stretch,
                maxParticleSize: 0.06f, minParticleSize: 0f);
            ParticleSystem.MainModule sm = sparks.main;
            sm.customSimulationSpace = Datum.origin;
            sm.duration = 0.6f;
            sm.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.95f);
            sm.startSpeed = new ParticleSystem.MinMaxCurve(22f, 54f);
            sm.startSize = new ParticleSystem.MinMaxCurve(0.32f, 0.75f);
            sm.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1f, 0.88f, 0.48f, 1f),
                new Color(1f, 0.52f, 0.16f, 0.95f));
            ParticleSystem.EmissionModule se = sparks.emission;
            se.rateOverTime = 0f;
            se.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)sparksCount) });
            ParticleSystem.ShapeModule ss = sparks.shape;
            ss.shapeType = ParticleSystemShapeType.Cone;
            ss.angle = 26f;
            ss.radius = 1.0f;
            ParticleSystemRenderer sr = sparks.GetComponent<ParticleSystemRenderer>();
            sr.lengthScale = 3.5f;
            sr.velocityScale = 0.05f;
            VeilCloudFx.ConfigureFadeOut(sparks, 1f, 0.2f);
            sparks.gameObject.SetActive(true);
            sparks.Play();
        }

        UnityEngine.Object.Destroy(root, delayS + 3.2f);
    }

    private static void PlayBlast(Vector3 localPos, Vector3 axis, float scale)
    {
        Material smokeMat = SmokeFx.Puff;
        Material glowMat = GlowFx.Glow;
        if (smokeMat == null && glowMat == null) return;

        var root = new GameObject("TectonSeismicGeyserFx");
        root.transform.SetParent(Datum.origin, false);
        root.transform.SetPositionAndRotation(localPos, Quaternion.LookRotation(axis));

        if (smokeMat != null)
        {
            // Towering earth/rock/soot subterranean eruption column arcing skyward and raining back down.
            int geyserCount = Mathf.Clamp(Mathf.RoundToInt(68f * scale), 30, 90);
            ParticleSystem geyser = VfxBuild.CreateParticles("TectonGeyser", root.transform, smokeMat, geyserCount + 8,
                ParticleSystemSimulationSpace.Custom, loop: false, playOnAwake: false, gravity: 0.72f,
                emissionEnabled: true, shapeEnabled: true,
                culling: ParticleSystemCullingMode.AlwaysSimulate, renderMode: ParticleSystemRenderMode.Billboard,
                maxParticleSize: 0.56f, minParticleSize: 0f);
            ParticleSystem.MainModule gm = geyser.main;
            gm.customSimulationSpace = Datum.origin;
            gm.duration = 7.5f;
            gm.startLifetime = new ParticleSystem.MinMaxCurve(4.2f, 7.2f);
            gm.startSpeed = new ParticleSystem.MinMaxCurve(48f, 112f);
            gm.startSize = new ParticleSystem.MinMaxCurve(13f, 26f);
            gm.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            gm.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.30f, 0.25f, 0.19f, 0.88f),
                new Color(0.43f, 0.37f, 0.30f, 0.72f));
            ParticleSystem.EmissionModule ge = geyser.emission;
            ge.rateOverTime = 0f;
            ge.SetBursts(new[]
            {
                new ParticleSystem.Burst(0f, (short)(geyserCount * 2 / 3)),
                new ParticleSystem.Burst(0.18f, (short)(geyserCount - geyserCount * 2 / 3)),
            });
            ParticleSystem.ShapeModule gs = geyser.shape;
            gs.shapeType = ParticleSystemShapeType.Cone;
            gs.angle = 17f;
            gs.radius = 6f;
            ParticleSystem.LimitVelocityOverLifetimeModule gDrag = geyser.limitVelocityOverLifetime;
            gDrag.enabled = true;
            gDrag.drag = 0.45f;
            gDrag.multiplyDragByParticleSize = false;
            gDrag.multiplyDragByParticleVelocity = false;
            VeilCloudFx.ConfigureSmokeCurves(geyser, 0.55f, 2.3f, peakAlpha: 0.90f);
            geyser.gameObject.SetActive(true);
            geyser.Play();

            // Radial ground base-surge dust collar hugging the crater rim.
            int surgeCount = Mathf.Clamp(Mathf.RoundToInt(36f * scale), 18, 48);
            ParticleSystem surge = VfxBuild.CreateParticles("TectonBaseSurge", root.transform, smokeMat, surgeCount + 4,
                ParticleSystemSimulationSpace.Custom, loop: false, playOnAwake: false, gravity: 0.08f,
                emissionEnabled: true, shapeEnabled: true,
                culling: ParticleSystemCullingMode.AlwaysSimulate, renderMode: ParticleSystemRenderMode.Billboard,
                maxParticleSize: 0.50f, minParticleSize: 0f);
            ParticleSystem.MainModule sm = surge.main;
            sm.customSimulationSpace = Datum.origin;
            sm.duration = 5.5f;
            sm.startLifetime = new ParticleSystem.MinMaxCurve(3.2f, 5.4f);
            sm.startSpeed = new ParticleSystem.MinMaxCurve(26f, 56f);
            sm.startSize = new ParticleSystem.MinMaxCurve(11f, 21f);
            sm.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            sm.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.48f, 0.41f, 0.32f, 0.74f),
                new Color(0.34f, 0.29f, 0.24f, 0.60f));
            ParticleSystem.EmissionModule se = surge.emission;
            se.rateOverTime = 0f;
            se.SetBursts(new[] { new ParticleSystem.Burst(0.05f, (short)surgeCount) });
            ParticleSystem.ShapeModule ss = surge.shape;
            ss.shapeType = ParticleSystemShapeType.Circle;
            ss.radius = 8f;
            ParticleSystem.LimitVelocityOverLifetimeModule sDrag = surge.limitVelocityOverLifetime;
            sDrag.enabled = true;
            sDrag.drag = 1.35f;
            sDrag.multiplyDragByParticleSize = false;
            sDrag.multiplyDragByParticleVelocity = false;
            VeilCloudFx.ConfigureSmokeCurves(surge, 0.55f, 2.2f, peakAlpha: 0.85f);
            surge.gameObject.SetActive(true);
            surge.Play();
        }

        if (glowMat != null)
        {
            int debrisCount = Mathf.Clamp(Mathf.RoundToInt(44f * scale), 20, 60);
            ParticleSystem sparks = VfxBuild.CreateParticles("TectonDebrisSparks", root.transform, glowMat, debrisCount + 4,
                ParticleSystemSimulationSpace.Custom, loop: false, playOnAwake: false, gravity: 1.25f,
                emissionEnabled: true, shapeEnabled: true,
                culling: ParticleSystemCullingMode.AlwaysSimulate, renderMode: ParticleSystemRenderMode.Stretch,
                maxParticleSize: 0.08f, minParticleSize: 0f);
            ParticleSystem.MainModule dm = sparks.main;
            dm.customSimulationSpace = Datum.origin;
            dm.duration = 2.6f;
            dm.startLifetime = new ParticleSystem.MinMaxCurve(0.9f, 2.2f);
            dm.startSpeed = new ParticleSystem.MinMaxCurve(42f, 98f);
            dm.startSize = new ParticleSystem.MinMaxCurve(0.5f, 1.25f);
            dm.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1f, 0.82f, 0.36f, 1f),
                new Color(1f, 0.44f, 0.12f, 0.90f));
            ParticleSystem.EmissionModule de = sparks.emission;
            de.rateOverTime = 0f;
            de.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)debrisCount) });
            ParticleSystem.ShapeModule ds = sparks.shape;
            ds.shapeType = ParticleSystemShapeType.Cone;
            ds.angle = 30f;
            ds.radius = 4f;
            ParticleSystemRenderer dr = sparks.GetComponent<ParticleSystemRenderer>();
            dr.lengthScale = 3.2f;
            dr.velocityScale = 0.05f;
            VeilCloudFx.ConfigureFadeOut(sparks, 1f, 0.2f);
            sparks.gameObject.SetActive(true);
            sparks.Play();
        }

        UnityEngine.Object.Destroy(root, 9f);
    }
}

internal sealed class SkywebStrobeFx : MonoBehaviour
{
    private const float CanopyRadius = 1.25f;
    private const float CanopyHeight = 0.65f;
    private const float CanopyLift = 2.0f;

    private static Mesh canopyMesh;
    private static Mesh riserMesh;
    private static Material canopyMat;
    private static Material riserMat;

    private Missile missile;
    private Transform canopy;
    private ParticleSystem strobeParticles;
    private float bornAt;
    private float nextStrobeAt;
    private float swayPhase;

    internal static void Attach(Missile missile)
    {
        if (Application.isBatchMode || missile == null || missile.definition == null || missile.definition.jsonKey != VanguardKeys.Skyweb)
            return;
        if (missile.GetComponent<SkywebStrobeFx>() != null) return;
        SkywebStrobeFx fx = missile.gameObject.AddComponent<SkywebStrobeFx>();
        fx.Init(missile);
    }

    private void Init(Missile owner)
    {
        missile = owner;
        bornAt = Time.time;
        swayPhase = (unchecked((uint)owner.GetInstanceID()) % 360) * Mathf.Deg2Rad;
        nextStrobeAt = bornAt + 0.25f;

        Mesh dome = GetCanopyMesh();
        Material cMat = GetCanopyMaterial();
        if (dome != null && cMat != null)
        {
            var chuteGo = new GameObject("SkywebCanopy");
            chuteGo.transform.SetParent(transform, false);
            chuteGo.transform.localPosition = Vector3.zero;
            chuteGo.transform.localScale = Vector3.one * 0.05f;
            chuteGo.AddComponent<MeshFilter>().sharedMesh = dome;
            MeshRenderer cmr = chuteGo.AddComponent<MeshRenderer>();
            cmr.sharedMaterial = cMat;
            cmr.shadowCastingMode = ShadowCastingMode.Off;
            cmr.receiveShadows = true;

            Mesh risers = GetRiserMesh();
            Material rMat = GetRiserMaterial();
            if (risers != null && rMat != null)
            {
                var riserGo = new GameObject("SkywebRisers");
                riserGo.transform.SetParent(chuteGo.transform, false);
                riserGo.AddComponent<MeshFilter>().sharedMesh = risers;
                MeshRenderer rmr = riserGo.AddComponent<MeshRenderer>();
                rmr.sharedMaterial = rMat;
                rmr.shadowCastingMode = ShadowCastingMode.Off;
                rmr.receiveShadows = false;
            }
            canopy = chuteGo.transform;
        }

        // Crisp soft-glow amber warning strobe (halo + hot core, zero unlit primitive sphere).
        Material glow = GlowFx.Glow;
        if (glow != null)
        {
            strobeParticles = VfxBuild.CreateParticles("SkywebStrobe", transform, glow, 8,
                ParticleSystemSimulationSpace.Local, loop: true, playOnAwake: false, gravity: 0f,
                emissionEnabled: false, shapeEnabled: false,
                culling: ParticleSystemCullingMode.PauseAndCatchup, renderMode: ParticleSystemRenderMode.Billboard,
                maxParticleSize: 0.24f, minParticleSize: 0.008f);
            strobeParticles.gameObject.SetActive(true);
            strobeParticles.Play(false);
        }
    }

    private void LateUpdate()
    {
        if (missile == null || missile.disabled)
        {
            enabled = false;
            return;
        }
        float now = Time.time;
        float age = now - bornAt;
        if (canopy != null)
        {
            float open = Mathf.SmoothStep(0.06f, 1f, Mathf.Clamp01(age / 0.85f));
            float swayX = Mathf.Sin(now * 1.9f + swayPhase) * 7f * open;
            float swayZ = Mathf.Cos(now * 1.4f + swayPhase) * 5f * open;
            canopy.position = transform.position;
            canopy.rotation = Quaternion.Euler(swayX, swayPhase * Mathf.Rad2Deg, swayZ);
            canopy.localScale = new Vector3(open, Mathf.Lerp(0.25f, 1f, open), open);
        }
        if (strobeParticles != null && now >= nextStrobeAt)
        {
            nextStrobeAt = now + SkywebProfile.StrobePeriodS;
            strobeParticles.Emit(new ParticleSystem.EmitParams
            {
                position = new Vector3(0f, -0.35f, 0f),
                startSize = 4.2f,
                startLifetime = SkywebProfile.StrobeDutyS + 0.14f,
                startColor = new Color(1f, 0.58f, 0.08f, 0.72f),
            }, 1);
            strobeParticles.Emit(new ParticleSystem.EmitParams
            {
                position = new Vector3(0f, -0.35f, 0f),
                startSize = 1.25f,
                startLifetime = SkywebProfile.StrobeDutyS + 0.06f,
                startColor = new Color(1f, 0.92f, 0.58f, 1f),
            }, 1);
        }
    }

    private static Mesh GetCanopyMesh()
    {
        if (canopyMesh != null) return canopyMesh;
        const int segs = 12;
        const int rings = 4;
        var verts = new List<Vector3>((rings + 1) * segs * 2 + 2);
        var tris = new List<int>(rings * segs * 12);

        // Outer + inner shell (double-sided lit dome with fluted tactical canopy skirt).
        for (int side = 0; side < 2; side++)
        {
            int baseIdx = verts.Count;
            verts.Add(new Vector3(0f, CanopyLift + CanopyHeight, 0f)); // crown apex
            for (int r = 1; r <= rings; r++)
            {
                float v = (float)r / rings;
                float phi = v * (Mathf.PI * 0.52f);
                float ringRad = Mathf.Sin(phi) * CanopyRadius;
                float ringY = CanopyLift + Mathf.Cos(phi) * CanopyHeight;
                for (int s = 0; s < segs; s++)
                {
                    float theta = s * (Mathf.PI * 2f / segs);
                    float flute = r == rings ? (1f + 0.06f * Mathf.Cos(theta * 6f)) : 1f;
                    verts.Add(new Vector3(Mathf.Cos(theta) * ringRad * flute, ringY, Mathf.Sin(theta) * ringRad * flute));
                }
            }
            bool flip = side == 1;
            for (int s = 0; s < segs; s++)
            {
                int a = baseIdx;
                int b = baseIdx + 1 + s;
                int c = baseIdx + 1 + ((s + 1) % segs);
                if (flip) { tris.Add(a); tris.Add(b); tris.Add(c); }
                else { tris.Add(a); tris.Add(c); tris.Add(b); }
            }
            for (int r = 1; r < rings; r++)
            {
                int row0 = baseIdx + 1 + (r - 1) * segs;
                int row1 = baseIdx + 1 + r * segs;
                for (int s = 0; s < segs; s++)
                {
                    int sn = (s + 1) % segs;
                    int a = row0 + s, b = row0 + sn, c = row1 + s, d = row1 + sn;
                    if (flip)
                    {
                        tris.Add(a); tris.Add(c); tris.Add(b);
                        tris.Add(b); tris.Add(c); tris.Add(d);
                    }
                    else
                    {
                        tris.Add(a); tris.Add(b); tris.Add(c);
                        tris.Add(b); tris.Add(d); tris.Add(c);
                    }
                }
            }
        }

        canopyMesh = new Mesh { name = "SkywebCanopyDome" };
        canopyMesh.SetVertices(verts);
        canopyMesh.SetTriangles(tris, 0);
        canopyMesh.RecalculateNormals();
        canopyMesh.RecalculateBounds();
        return canopyMesh;
    }

    private static Mesh GetRiserMesh()
    {
        if (riserMesh != null) return riserMesh;
        const int lines = 4;
        const float halfW = 0.018f;
        var verts = new List<Vector3>(lines * 8);
        var tris = new List<int>(lines * 12);
        Vector3 bottom = new Vector3(0f, 0.12f, 0f);
        for (int i = 0; i < lines; i++)
        {
            float angle = (i * 90f + 45f) * Mathf.Deg2Rad;
            Vector3 top = new Vector3(Mathf.Cos(angle) * (CanopyRadius * 0.94f), CanopyLift, Mathf.Sin(angle) * (CanopyRadius * 0.94f));
            Vector3 dir = (top - bottom).normalized;
            Vector3 perpA = Vector3.Cross(dir, Vector3.up).normalized * halfW;
            if (perpA.sqrMagnitude < 1e-6f) perpA = Vector3.right * halfW;
            Vector3 perpB = Vector3.Cross(dir, perpA.normalized) * halfW;

            AddRibbon(verts, tris, bottom, top, perpA);
            AddRibbon(verts, tris, bottom, top, perpB);
        }

        riserMesh = new Mesh { name = "SkywebRisers" };
        riserMesh.SetVertices(verts);
        riserMesh.SetTriangles(tris, 0);
        riserMesh.RecalculateNormals();
        riserMesh.RecalculateBounds();
        return riserMesh;
    }

    private static void AddRibbon(List<Vector3> verts, List<int> tris, Vector3 a, Vector3 b, Vector3 offset)
    {
        int i = verts.Count;
        verts.Add(a - offset);
        verts.Add(a + offset);
        verts.Add(b + offset);
        verts.Add(b - offset);
        tris.Add(i); tris.Add(i + 1); tris.Add(i + 2);
        tris.Add(i); tris.Add(i + 2); tris.Add(i + 3);
        tris.Add(i); tris.Add(i + 2); tris.Add(i + 1);
        tris.Add(i); tris.Add(i + 3); tris.Add(i + 2);
    }

    private static Material GetCanopyMaterial()
    {
        if (canopyMat != null) return canopyMat;
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = VfxBuild.FindUnlitShader();
        if (shader == null) return null;
        canopyMat = new Material(shader) { name = "SkywebCanopyMat", color = new Color(0.25f, 0.29f, 0.21f, 1f) };
        if (canopyMat.HasProperty("_BaseColor")) canopyMat.SetColor("_BaseColor", new Color(0.25f, 0.29f, 0.21f, 1f));
        if (canopyMat.HasProperty("_Smoothness")) canopyMat.SetFloat("_Smoothness", 0.12f);
        return canopyMat;
    }

    private static Material GetRiserMaterial()
    {
        if (riserMat != null) return riserMat;
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = VfxBuild.FindUnlitShader();
        if (shader == null) return null;
        riserMat = new Material(shader) { name = "SkywebRiserMat", color = new Color(0.16f, 0.17f, 0.18f, 1f) };
        if (riserMat.HasProperty("_BaseColor")) riserMat.SetColor("_BaseColor", new Color(0.16f, 0.17f, 0.18f, 1f));
        if (riserMat.HasProperty("_Smoothness")) riserMat.SetFloat("_Smoothness", 0.15f);
        return riserMat;
    }
}
