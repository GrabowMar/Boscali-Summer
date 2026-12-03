using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Support.Domain.Ops;

namespace BoscaliSummer.Features.Support.Visuals
{
    internal static class SatelliteLaunchVisuals
    {
        private static readonly List<GameObject> active = new List<GameObject>();

        public static void Reset()
        {
            foreach (GameObject effect in active) if (effect != null) Object.Destroy(effect);
            active.Clear();
        }

        public static void Play(Vector3 launchPoint, float duration, OpsFlightKind kind = OpsFlightKind.OrbitalLaunch)
        {
            if (GameManager.IsHeadless || Datum.origin == null || !float.IsFinite(duration)) return;
            active.RemoveAll(effect => effect == null);

            var go = new GameObject(kind == OpsFlightKind.GroundAsat ? "BoscaliAsatLaunch" : "BoscaliSatelliteLaunch");
            active.Add(go);
            go.SetActive(false);
            go.transform.position = launchPoint;

            string prefabName = kind == OpsFlightKind.GroundAsat ? "Asat_Ground" : "Slv_Orbital";
            GameObject rocket = SpaceModelArt.Spawn(prefabName, go.transform, "Rocket");
            if (rocket != null)
            {
                float scale = kind == OpsFlightKind.GroundAsat ? 2.4f : 3.2f;
                rocket.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.Euler(90f, 0f, 0f));
                rocket.transform.localScale = Vector3.one * scale;
            }

            CreatePlume(go.transform, new Vector3(0f, 0f, -4f));
            Rigidbody body = go.AddComponent<Rigidbody>();
            body.useGravity = false;
            body.detectCollisions = false;
            body.interpolation = RigidbodyInterpolation.Interpolate;

            SatelliteLaunchEffect effect = go.AddComponent<SatelliteLaunchEffect>();
            go.SetActive(true);
            effect.Begin(body, Mathf.Clamp(duration, 3f, 90f), kind, rocket != null ? rocket.transform : null);
        }

        // The parent is inactive while the donor's gameplay components are removed.
        internal static void CreatePlume(Transform parent, Vector3 offset)
        {
            VLSBooster source = GameAccess.VlsBoosterOrNull();
            if (source == null) return;
            GameObject plume = Object.Instantiate(source.gameObject, parent);
            foreach (MonoBehaviour part in plume.GetComponentsInChildren<MonoBehaviour>(true))
                if (part != null && !(part is TrailEmitter)) Object.DestroyImmediate(part);
            foreach (Collider collider in plume.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(collider);
            if (plume.TryGetComponent(out MeshRenderer casing)) Object.DestroyImmediate(casing);
            plume.transform.SetLocalPositionAndRotation(offset, Quaternion.Inverse(source.transform.root.rotation) * source.transform.rotation);
        }
    }

    internal sealed class SatelliteLaunchEffect : MonoBehaviour
    {
        private const float ClimbHeight = 45000f;
        private const float Downrange = 30000f;
        private const float SmokeLinger = 30f;

        private Rigidbody body;
        private Transform rocketVisual;
        private ParticleSystem[] smoke;
        private TrailEmitter[] trails;
        private Light[] lamps;
        private AudioSource[] sound;
        private float elapsed;
        private float duration;
        private bool burnedOut;
        private bool staged;
        private Vector3 origin;
        private Vector3 heading;

        public void Begin(Rigidbody rb, float durationSeconds, OpsFlightKind kind, Transform rocket)
        {
            body = rb;
            duration = durationSeconds;
            rocketVisual = rocket;
            origin = transform.position - Datum.origin.position;

            var outward = new Vector3(origin.x, 0f, origin.z);
            heading = outward.sqrMagnitude > 1f ? outward.normalized : Vector3.forward;
            transform.rotation = Quaternion.LookRotation(Vector3.up, heading);

            smoke = GetComponentsInChildren<ParticleSystem>(true);
            trails = GetComponentsInChildren<TrailEmitter>(true);
            lamps = GetComponentsInChildren<Light>(true);
            sound = GetComponentsInChildren<AudioSource>(true);
            foreach (ParticleSystem system in smoke) system.Play();
            foreach (Light lamp in lamps)
            {
                lamp.enabled = true;
                lamp.color = kind == OpsFlightKind.GroundAsat ? new Color(1f, 0.42f, 0.18f) : new Color(1f, 0.78f, 0.42f);
            }
            foreach (AudioSource source in sound) source.Play();
            foreach (TrailEmitter trail in trails)
            {
                trail.emitLifetime = duration + 1f;
                trail.rb = body;
                trail.StartTrail();
            }
        }

        private Vector3 At(float seconds)
        {
            float t = Mathf.Clamp01(seconds / duration);
            float climb = t * t * (2f - t);
            return origin + Vector3.up * (ClimbHeight * climb) + heading * (Downrange * t * t * t);
        }

        private void FixedUpdate()
        {
            if (burnedOut || body == null) return;
            float dt = Time.fixedDeltaTime;
            elapsed = Mathf.Min(duration, elapsed + dt);
            Vector3 target = Datum.origin.position + At(elapsed);
            Vector3 velocity = (target - body.position) / dt;
            body.velocity = velocity;
            if (velocity.sqrMagnitude > 1f) body.MoveRotation(Quaternion.LookRotation(velocity));
            if (!staged && elapsed >= duration * 0.45f)
            {
                staged = true;
                if (lamps != null)
                    foreach (Light lamp in lamps) if (lamp != null) lamp.intensity *= 1.8f;
            }
            if (elapsed < duration) return;

            burnedOut = true;
            body.velocity = Vector3.zero;
            if (rocketVisual != null) rocketVisual.gameObject.SetActive(false);
            foreach (ParticleSystem system in smoke) system.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            foreach (TrailEmitter trail in trails) trail.StopTrail();
            foreach (Light lamp in lamps) lamp.enabled = false;
            foreach (AudioSource source in sound) source.Stop();
            Destroy(gameObject, SmokeLinger);
        }
    }
}
