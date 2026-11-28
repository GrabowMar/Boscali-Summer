using UnityEngine;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Features.Immersion.Visuals
{
    internal sealed class CockpitLights
    {
        private static readonly Vector3 FloodOffset = new Vector3(0f, 0.3f, -0.05f);
        private static readonly Color FloodColour = new Color(1f, 0.74f, 0.48f);
        private const float FloodPeak = 0.35f, FloodRange = 1.4f, FloodAngle = 95f;

        private static readonly Color FlashColour = new Color(1f, 0.62f, 0.3f), CautionColour = new Color(1f, 0.08f, 0.04f);
        private const float CautionPeak = 0.5f;
        private MissileWarning warning;
        private Aircraft warnedFor;
        private const float FlashPeak = 2.2f, FlashRange = 4f;

        private Aircraft bound;
        private Light flood, flash;
        private float flicker, level = 1f;

        public float Intensity { get; private set; }

        public void Tick(Aircraft aircraft, Camera camera, float sunHeight, bool enabled, float dt)
        {
            float night = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.12f, 0f, sunHeight));
            float burst = ExplosionFlash.Level(Time.time);

            if (aircraft != warnedFor) { warnedFor = aircraft; warning = aircraft != null ? aircraft.GetComponent<MissileWarning>() : null; }
            bool inbound = warning != null && warning.knownMissiles != null && warning.knownMissiles.Count > 0;
            if (!enabled || aircraft == null || camera == null || (night <= 0.001f && burst <= 0.001f && !inbound)) { Release(); return; }
            if (aircraft != bound) Bind(aircraft, camera);
            if (flood == null) { Release(); return; }

            float caution = inbound ? CautionPeak * (0.55f + 0.45f * Mathf.Sin(Time.time * Mathf.PI * 4f)) : 0f;
            float blast = FlashPeak * burst;
            flash.enabled = blast > 0.001f;
            if (flash.enabled)
            {
                Vector3 toward = ExplosionFlash.At - camera.transform.position;
                flash.transform.position = camera.transform.position + (toward.sqrMagnitude > 1f ? toward.normalized : Vector3.up) * 1.6f;
                flash.intensity = blast * Mathf.Lerp(0.45f, 1f, night);
            }

            bool goggles = GameAccess.TryGetNightVisionState(out _, out bool nvg) && nvg;
            level = Mathf.MoveTowards(level, goggles ? 0f : 1f, dt * 2f);
            float stutter = 1f;
            if (flicker > 0f)
            {
                flicker -= dt;
                stutter = Random.value < 0.35f ? 0.1f : 1f;
            }
            Intensity = night * level * stutter;
            float warm = FloodPeak * Intensity, red = caution * level;
            flood.color = red > warm ? CautionColour : FloodColour;
            flood.intensity = Mathf.Max(warm, red);
            flood.enabled = flood.intensity > 0.001f;
        }

        public void Kick(float seconds) => flicker = Mathf.Max(flicker, seconds);

        public void Release()
        {
            if (flood != null) Object.Destroy(flood.gameObject);
            if (flash != null) Object.Destroy(flash.gameObject);
            flood = flash = null;
            bound = null;
            flicker = 0f;
            level = 1f;
            Intensity = 0f;
        }

        private void Bind(Aircraft aircraft, Camera camera)
        {
            Release();
            bound = aircraft;
            Transform frame = aircraft.transform;
            var go = new GameObject("BoscaliCockpitFlood");
            go.transform.SetParent(frame, false);
            go.transform.localPosition = frame.InverseTransformPoint(camera.transform.position) + FloodOffset;

            go.transform.localRotation = Quaternion.LookRotation(new Vector3(0f, -1f, 0.35f), Vector3.forward);
            flood = go.AddComponent<Light>();
            flood.type = LightType.Spot;
            flood.spotAngle = FloodAngle;
            flood.innerSpotAngle = FloodAngle * 0.4f;
            flood.color = FloodColour;
            flood.range = FloodRange;
            flood.intensity = 0f;
            flood.shadows = LightShadows.None;
            flood.renderMode = LightRenderMode.ForcePixel;
            var burst = new GameObject("BoscaliCockpitFlash");
            burst.transform.SetParent(frame, false);
            flash = burst.AddComponent<Light>();
            flash.type = LightType.Point;
            flash.color = FlashColour;
            flash.range = FlashRange;
            flash.shadows = LightShadows.None;
            flash.renderMode = LightRenderMode.ForcePixel;
            flash.enabled = false;
        }
    }

    internal static class ExplosionFlash
    {
        private const float Reach = 1800f, Decay = 0.18f;
        private static float strength, time = -10f;

        internal static Vector3 At { get; private set; }

        internal static void Report(Vector3 position, Vector3 eye)
        {
            float d = Vector3.Distance(position, eye);
            if (d >= Reach) return;
            float s = (1f - d / Reach) * (1f - d / Reach);
            if (s < Level(Time.time)) return;
            strength = s;
            time = Time.time;
            At = position;
        }

        internal static float Level(float now) => now < time ? 0f : strength * Mathf.Exp(-(now - time) / Decay);
    }
}
