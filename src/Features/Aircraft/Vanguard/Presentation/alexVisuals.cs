using UnityEngine;
using BoscaliSummer.Core.Fx;
using BoscaliSummer.Features.Vanguard.Domain;
using BoscaliSummer.Features.Vanguard.Runtime;

namespace BoscaliSummer.Features.Vanguard.Presentation
{
    internal sealed class AlexPodRig : MonoBehaviour
    {
        private RigJoint cone;
        private float openedAt;

        public static AlexPodRig Attach(Transform pod)
        {
            Transform visual = pod.Find("VanguardVisual");
            if (visual == null) return null;
            string missing = null;
            RigJoint cone = RigJoint.Find(visual.GetComponentsInChildren<Transform>(true), "TailCone", pod.right, ref missing);
            if (cone.Part == null) return null;
            var rig = visual.gameObject.AddComponent<AlexPodRig>();
            rig.cone = cone;
            rig.enabled = false;
            return rig;
        }

        internal void Open()
        {
            openedAt = Time.time;
            enabled = true;
        }

        private void LateUpdate()
        {
            float age = Time.time - openedAt;
            cone.Turn(70f * AegisSnap.Door(age));
            if (age >= AegisSnap.DoorHold + AegisSnap.DoorClose) enabled = false;
        }
    }

    internal static class AlexFlareVisuals
    {
        internal static Light Ignite(Transform cartridge)
        {
            var emitter = new GameObject("ALE-X flare");
            emitter.SetActive(false);
            emitter.transform.SetParent(cartridge, false);
            var light = emitter.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(1f, 0.58f, 0.23f);
            light.range = 22f;
            light.intensity = 4f;
            light.shadows = LightShadows.None;
            Material glow = GlowFx.Glow;
            if (glow != null)
            {
                var flame = emitter.AddComponent<ParticleSystem>();
                var main = flame.main;
                main.startColor = new Color(1f, 0.66f, 0.30f);
                main.startSize = new ParticleSystem.MinMaxCurve(1.7f, 3f);
                main.startSpeed = 0f;
                main.startLifetime = 0.15f;
                main.maxParticles = 24;
                var emission = flame.emission;
                emission.rateOverTime = 25f;
                var shape = flame.shape;
                shape.enabled = false;
                var renderer = flame.GetComponent<ParticleSystemRenderer>();
                renderer.sharedMaterial = glow;
                renderer.maxParticleSize = 0.1f;
            }
            emitter.SetActive(true);
            return light;
        }
    }
}
