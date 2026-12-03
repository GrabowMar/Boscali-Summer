using System;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Features.Support.Visuals;

namespace BoscaliSummer.Features.Support.Runtime
{
    /// <summary>A stock networked missile body supplies tracking, collision and damage for the launch vehicle.</summary>
    internal sealed class OrbitalLaunchRocket : MonoBehaviour
    {
        private const string Prefix = SupportNaming.Prefix + "OrbitalLaunch:";
        private const float Length = 18.5f;
        private const float ClimbHeight = 45000f;
        private const float Downrange = 30000f;
        private static readonly Quaternion Vertical = Quaternion.LookRotation(Vector3.up, Vector3.forward);

        private GlobalPosition origin;
        private Vector3 heading;
        private double fixedLiftOffAt;
        private float flightSeconds;
        private bool staged;
        private CapsuleCollider hull;
        private GameObject model, plume;
        private IRSource exhaustHeat;

        internal static bool Is(Missile rocket) => rocket != null && rocket.UniqueName != null &&
            rocket.UniqueName.StartsWith(Prefix, StringComparison.Ordinal);

        internal static bool Lost(Missile rocket) => rocket == null || rocket.disabled || rocket.rb == null || !rocket.gameObject.activeInHierarchy;

        internal static bool TrySpawn(FactionHQ owner, GlobalPosition launchPoint, float liftOffAt, float arrivalAt, out Missile rocket)
        {
            rocket = null;
            Spawner spawner = NetworkSceneSingleton<Spawner>.i;
            if (owner == null || spawner == null || !spawner.IsServer || !float.IsFinite(liftOffAt) ||
                !float.IsFinite(arrivalAt) || arrivalAt <= liftOffAt) return false;

            var catalog = new VanillaSupportCatalog();
            MissileDefinition carrier = catalog.Cruise(null);
            if (carrier == null) carrier = catalog.Artillery(null);
            if (carrier == null || carrier.unitPrefab.GetComponent<Missile>() == null) return false;

            try
            {
                GlobalPosition center = launchPoint + Vector3.up * (Length * 0.5f + 0.15f);
                rocket = spawner.SpawnSavedMissile(carrier.unitPrefab, center, Vertical, owner, string.Empty,
                    string.Empty, Vector3.zero, Prefix + Guid.NewGuid().ToString("N"));
                if (rocket == null) return false;
                if (rocket.rb == null)
                {
                    Remove(rocket);
                    rocket = null;
                    return false;
                }

                OrbitalLaunchRocket flight = Attach(rocket);
                flight.origin = center;
                var outward = new Vector3((float)center.x, 0f, (float)center.z);
                flight.heading = outward.sqrMagnitude > 1f ? outward.normalized : Vector3.forward;
                // Mission time is cached per rendered frame. Anchor once so each physics step advances independently.
                flight.fixedLiftOffAt = Time.timeAsDouble + (liftOffAt - SupportManager.MissionNow());
                flight.flightSeconds = arrivalAt - liftOffAt;
                flight.staged = true;

                rocket.NetworkunitName = "Orbital launch vehicle";
                rocket.rb.useGravity = false;
                rocket.rb.drag = 0f;
                return true;
            }
            catch (Exception error)
            {
                Remove(rocket);
                rocket = null;
                PatchGuard.Report("Support.OrbitalLaunch.Spawn", error);
                return false;
            }
        }

        internal static void Remove(Missile rocket)
        {
            if (rocket == null) return;
            try
            {
                Spawner spawner = NetworkSceneSingleton<Spawner>.i;
                if (spawner != null && spawner.IsServer && spawner.ServerObjectManager != null)
                    spawner.ServerObjectManager.Destroy(rocket.gameObject);
            }
            catch (Exception error) { PatchGuard.Report("Support.OrbitalLaunch.Remove", error); }
            finally { if (rocket != null) Destroy(rocket.gameObject); }
        }

        internal static OrbitalLaunchRocket Attach(Missile rocket)
        {
            if (rocket.TryGetComponent(out OrbitalLaunchRocket existing)) return existing;
            var flight = rocket.gameObject.AddComponent<OrbitalLaunchRocket>();
            rocket.maxRadius = Length * 0.5f;
            rocket.RCS = Mathf.Max(rocket.RCS, 8f);
            // A client's locally fired rounds use this same hull when reporting a hit to the host.
            rocket.SetTangible(true);
            foreach (Collider nativeCollider in rocket.GetComponentsInChildren<Collider>()) nativeCollider.enabled = false;
            flight.hull = rocket.gameObject.AddComponent<CapsuleCollider>();
            flight.hull.direction = 2;
            flight.hull.height = Length;
            flight.hull.radius = 1.4f;
            if (!GameManager.IsHeadless)
            {
                try { flight.AttachArt(rocket); }
                catch (Exception e) { PatchGuard.Report("Support.OrbitalLaunch.Art", e); }
            }
            if (rocket.disabled) flight.Hide();
            return flight;
        }

        private void AttachArt(Missile rocket)
        {
            Renderer[] carrierMeshes = rocket.GetComponentsInChildren<Renderer>(true);
            model = SpaceModelArt.Spawn("Slv_Orbital", transform, "Orbital launch vehicle");
            if (model != null)
            {
                model.transform.SetLocalPositionAndRotation(Vector3.back * (Length * 0.5f), Quaternion.Euler(90f, 0f, 0f));
                foreach (Renderer mesh in carrierMeshes)
                    if (mesh is MeshRenderer || mesh is SkinnedMeshRenderer) mesh.enabled = false;
            }

            plume = new GameObject("Launch exhaust");
            plume.SetActive(false);
            plume.transform.SetParent(transform, false);
            SatelliteLaunchVisuals.CreatePlume(plume.transform, Vector3.back * (Length * 0.5f));
        }

        internal void Drive(Missile rocket)
        {
            Rigidbody body = rocket.rb;
            if (body == null) return;
            if (rocket.disabled)
            {
                if (hull != null && hull.enabled) Hide();
                return;
            }
            if (staged && rocket.IsServer)
            {
                float t = Mathf.Clamp01((float)((Time.fixedTimeAsDouble - fixedLiftOffAt) / flightSeconds));
                Vector3 target = origin.ToLocalPosition() + Vector3.up * (ClimbHeight * t * t * (2f - t)) + heading * (Downrange * t * t * t);
                body.angularVelocity = Vector3.zero;
                if (t <= 0f)
                {
                    body.velocity = Vector3.zero;
                    body.Move(target, Vertical);
                }
                else
                {
                    Vector3 velocity = (target - body.position) / Time.fixedDeltaTime;
                    body.velocity = velocity;
                    if (velocity.sqrMagnitude > 1f) body.MoveRotation(Quaternion.LookRotation(velocity, heading));
                }
                rocket.CheckRadarAlt();
            }

            rocket.speed = body.velocity.magnitude;
            if (rocket.speed <= 5f) return;
            if (exhaustHeat == null)
            {
                exhaustHeat = new IRSource(transform, 4f, flare: false);
                rocket.AddIRSource(exhaustHeat);
            }
            if (plume != null && !plume.activeSelf) StartExhaust(body);
        }

        internal static void KeepRemoteUpright(Missile rocket)
        {
            if (!Is(rocket) || rocket.IsServer || rocket.rb == null || rocket.rb.velocity.sqrMagnitude > 1f) return;
            rocket.transform.rotation = Vertical;
            rocket.rb.MoveRotation(Vertical);
        }

        private void StartExhaust(Rigidbody body)
        {
            plume.SetActive(true);
            foreach (ParticleSystem smoke in plume.GetComponentsInChildren<ParticleSystem>(true)) smoke.Play();
            foreach (AudioSource audio in plume.GetComponentsInChildren<AudioSource>(true)) audio.Play();
            foreach (Light lamp in plume.GetComponentsInChildren<Light>(true)) lamp.enabled = true;
            foreach (TrailEmitter trail in plume.GetComponentsInChildren<TrailEmitter>(true))
            {
                trail.rb = body;
                trail.emitLifetime = 60f;
                trail.StartTrail();
            }
        }

        internal void Hide()
        {
            if (hull != null) hull.enabled = false;
            if (model != null) model.SetActive(false);
            else
                foreach (Renderer mesh in GetComponentsInChildren<Renderer>(true))
                    if (mesh is MeshRenderer || mesh is SkinnedMeshRenderer) mesh.enabled = false;
            if (plume != null) plume.SetActive(false);
        }
    }
}
