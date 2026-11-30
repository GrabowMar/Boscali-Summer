using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Fx;
using BoscaliSummer.Features.Weather.Domain;

namespace BoscaliSummer.Features.Weather.Visuals
{
    internal sealed class ProceduralRainEmitter : MonoBehaviour, IClientEffect
    {
        private const float RainTerminalVelocity = 9.0f;
        private const float SnowTerminalVelocity = 2.0f, SnowLength = 0.15f, SnowDensity = 1.6f;

        private ParticleSystem ps;
        private ParticleSystemRenderer psRenderer;
        private Material rainMaterial;
        private Texture2D streakTexture;
        private Texture2D flakeTexture;
        private bool flakes;
        private Camera targetCamera;
        private Transform simulationFrame;
        private Vector3 previousCameraPosition;
        private bool positioned;
        private Color fogTint = new Color(0.62f, 0.66f, 0.72f, 1f);

        public string EffectId => "streaks";

        public void ReleaseFx()
        {
            if (ps != null) Destroy(ps);
            ps = null;
        }

        public void DescribeFx(System.Collections.Generic.IDictionary<string, object> state)
        {
            state["fx.streaks.alive"] = ps != null ? ps.particleCount : 0;
        }

        internal bool Playing => ps != null && ps.isPlaying;
        internal float ApparentSpeedNow { get; private set; }

        public void Initialize(Camera cam)
        {
            if (!FxBus.Register(this)) return;
            targetCamera = cam;
            streakTexture = RainStreakMaterial.CreateTexture();
            rainMaterial = RainStreakMaterial.CreateMaterial(streakTexture);
            if (rainMaterial == null) return;

            ps = gameObject.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            psRenderer = gameObject.GetComponent<ParticleSystemRenderer>();

            psRenderer.renderMode = ParticleSystemRenderMode.Stretch;
            psRenderer.cameraVelocityScale = 0.0f;

            psRenderer.velocityScale = 1f / 120f;
            psRenderer.lengthScale = 2f;
            psRenderer.sharedMaterial = rainMaterial;
            psRenderer.shadowCastingMode = ShadowCastingMode.Off;
            psRenderer.receiveShadows = false;

            psRenderer.maxParticleSize = 0.025f;

            var main = ps.main;
            main.playOnAwake = false;
            main.loop = true;
            main.maxParticles = RainVisualMath.MaxParticles;

            var frame = new GameObject("RainSimulationFrame");
            frame.transform.SetParent(transform.parent, false);
            simulationFrame = frame.transform;
            main.simulationSpace = ParticleSystemSimulationSpace.Custom;
            main.customSimulationSpace = simulationFrame;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.startSize = new ParticleSystem.MinMaxCurve(0.02f, 0.04f);
            main.startColor = new Color(0.72f, 0.80f, 0.92f, 0.30f);

            var velocity = ps.velocityOverLifetime;
            velocity.enabled = true;
            velocity.space = ParticleSystemSimulationSpace.World;

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(18f, 14f, 0.2f);

            var col = ps.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[]
                {
                    new GradientAlphaKey(0f, 0f),
                    new GradientAlphaKey(1f, 0.15f),
                    new GradientAlphaKey(1f, 0.8f),
                    new GradientAlphaKey(0f, 1f)
                }
            );
            col.color = grad;

            var emission = ps.emission;
            emission.rateOverTime = 0f;
        }

        public void SetTint(Color fog)
        {
            fogTint = fog;
        }

        public void UpdateRain(
            Vector3 aircraftVelocity, Vector3 worldWind, float rainIntensity, Camera currentCam,
            float density = 1f, float gust = 1f, float lightLevel = 1f, float cloudMist = 0f, float snow = 0f)
        {
            snow = Mathf.Clamp01(snow);

            float mist = Mathf.Clamp01(cloudMist) * 0.55f;
            float mistShare = Mathf.Clamp01((mist - rainIntensity) / 0.15f);
            rainIntensity = Mathf.Max(rainIntensity, mist);
            if (currentCam != targetCamera) { positioned = false; if (ps != null) ps.Clear(); }
            if (currentCam != null) targetCamera = currentCam;
            if (targetCamera == null || ps == null) return;

            Vector3 position = targetCamera.transform.position;
            Vector3 travel = position - previousCameraPosition;

            float snapLimit = Mathf.Max(ApparentSpeedNow, 6f) * Mathf.Max(Time.deltaTime, 0.001f) * 4f + 3f;
            bool snapped = positioned && travel.sqrMagnitude > snapLimit * snapLimit;
            if (positioned && !snapped && travel.sqrMagnitude < 10000f && Time.deltaTime > 0f)
                aircraftVelocity = travel / Time.deltaTime;
            else if (positioned) ps.Clear();
            simulationFrame.position = position;
            psRenderer.bounds = new Bounds(position, Vector3.one * 120f);
            simulationFrame.rotation = Quaternion.identity;
            previousCameraPosition = position;
            positioned = true;

            Vector3 rainWorldVelocity = worldWind - ((1f - mistShare) * Mathf.Lerp(RainTerminalVelocity, SnowTerminalVelocity, snow) * Vector3.up);
            Vector3 apparentVelocity = rainWorldVelocity - aircraftVelocity;
            float apparentSpeed = apparentVelocity.magnitude;
            ApparentSpeedNow = apparentSpeed;
            var velocity = ps.velocityOverLifetime;
            velocity.x = apparentVelocity.x;
            velocity.y = apparentVelocity.y;
            velocity.z = apparentVelocity.z;

            if (rainIntensity <= 0.02f)
            {
                if (ps.isPlaying) ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
                return;
            }
            if (!ps.isPlaying) ps.Play();
            if (flakes ? snow < 0.45f : snow > 0.55f) SetFlakes(!flakes);
            if (flakes)
            {
                var noise = ps.noise;
                noise.strength = Mathf.Lerp(0.3f, 0.9f, snow);
            }

            Vector3 streamDir = apparentSpeed > 0.5f ? apparentVelocity / apparentSpeed : Vector3.down;

            float boxLength = Mathf.Clamp(16f + apparentSpeed * 0.09f, 16f, 45f);
            float leadDistance = boxLength * 0.45f;

            Vector3 viewBias = Vector3.ProjectOnPlane(targetCamera.transform.forward, streamDir) * 7f;
            transform.position = targetCamera.transform.position - (streamDir * leadDistance) + viewBias;
            Vector3 planeUp = Vector3.ProjectOnPlane(targetCamera.transform.up, streamDir);
            if (planeUp.sqrMagnitude < 0.001f)
                planeUp = Vector3.ProjectOnPlane(targetCamera.transform.forward, streamDir);
            transform.rotation = Quaternion.LookRotation(streamDir, planeUp);
            RainVisualMath.ViewCoverage(targetCamera.fieldOfView, targetCamera.aspect, out float width, out float height);
            var shape = ps.shape;
            shape.scale = new Vector3(width, height, 0.2f);
            psRenderer.velocityScale = Mathf.Min(1f / 120f, 0.85f / Mathf.Max(1f, apparentSpeed + 1.2f)) * Mathf.Lerp(1f, SnowLength, snow);
            psRenderer.lengthScale = Mathf.Lerp(2f, 1f, snow);

            var main = ps.main;
            main.startSpeed = new ParticleSystem.MinMaxCurve(0f, 1.2f);
            // Slow flakes need the lower floor to reach the camera plane before they fade.
            float lifetime = boxLength / Mathf.Max(Mathf.Lerp(6f, 1.2f, snow), apparentSpeed);
            main.startLifetime = lifetime;

            float alpha = RainVisualMath.StreakAlpha(rainIntensity) * (1f - 0.45f * mistShare);
            RainSkyMath.StreakColor(fogTint.r, fogTint.g, fogTint.b, Mathf.Clamp(lightLevel, 0.04f, 1f),
                out float r, out float g, out float b);
            float pale = 0.45f * mistShare * Mathf.Clamp01(lightLevel);
            r = Mathf.Lerp(r, 0.9f, pale); g = Mathf.Lerp(g, 0.92f, pale); b = Mathf.Lerp(b, 0.95f, pale);
            float white = Mathf.Clamp(lightLevel, 0.04f, 1f);
            r = Mathf.Lerp(r, 0.96f * white, snow); g = Mathf.Lerp(g, 0.97f * white, snow); b = Mathf.Lerp(b, white, snow);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(r, g, b, alpha * 0.75f), new Color(r, g, b, alpha));

            var emission = ps.emission;
            float rate = RainVisualMath.EmissionRate(apparentSpeed, rainIntensity, density * Mathf.Lerp(1f, SnowDensity, snow), gust);
            int budget = Mathf.Max(64, Mathf.RoundToInt(
                RainVisualMath.MaxParticles * FxBus.Scales.Particles));
            emission.rateOverTime = RainVisualMath.ClampRateToBudget(rate, lifetime, budget);
        }

        private void SetFlakes(bool on)
        {
            flakes = on;
            if (on && flakeTexture == null) flakeTexture = RainStreakMaterial.CreateFlakeTexture();
            Texture2D tex = on ? flakeTexture : streakTexture;
            if (rainMaterial.HasProperty("_BaseMap")) rainMaterial.SetTexture("_BaseMap", tex);
            if (rainMaterial.HasProperty("_MainTex")) rainMaterial.SetTexture("_MainTex", tex);
            psRenderer.renderMode = on ? ParticleSystemRenderMode.Billboard : ParticleSystemRenderMode.Stretch;
            psRenderer.maxParticleSize = on ? 0.04f : 0.025f;

            var main = ps.main;
            main.startSize = on ? new ParticleSystem.MinMaxCurve(0.04f, 0.09f) : new ParticleSystem.MinMaxCurve(0.02f, 0.04f);
            main.startRotation = on ? new ParticleSystem.MinMaxCurve(0f, 2f * Mathf.PI) : new ParticleSystem.MinMaxCurve(0f);

            var noise = ps.noise;
            noise.enabled = on;
            noise.damping = false;
            noise.frequency = 0.35f;
            noise.scrollSpeed = 0.3f;
            noise.quality = ParticleSystemNoiseQuality.Medium;
        }

        private void OnDestroy()
        {
            FxBus.Unregister(this);
            if (simulationFrame != null) Destroy(simulationFrame.gameObject);
            if (rainMaterial != null) Destroy(rainMaterial);
            if (streakTexture != null) Destroy(streakTexture);
            if (flakeTexture != null) Destroy(flakeTexture);
        }
    }
}
