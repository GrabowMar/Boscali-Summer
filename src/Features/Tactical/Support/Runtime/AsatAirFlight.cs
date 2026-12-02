using System;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Support.Domain.Ops;

namespace BoscaliSummer.Features.Support.Runtime
{
    /// <summary>Zoom-climb guidance, exhaust/stage-separation visuals, and host intercept registration for BS_AsatAir.</summary>
    internal sealed class AsatAirFlight : MonoBehaviour
    {
        private const float ClearRailSeconds = 0.45f;
        private const float StageSepSeconds = 10f;
        private const float ClimbTargetPitchRad = 68f * Mathf.Deg2Rad;

        private Missile missile;
        private Rigidbody body;
        private Light exhaustLight;
        private float elapsed;
        private bool checkedEnvelope;
        private bool staged;
        private bool registered;

        internal static void Attach(Missile m)
        {
            if (m == null) return;
            if (m.GetComponent<AsatAirFlight>() != null) return;
            AsatAirFlight flight = m.gameObject.AddComponent<AsatAirFlight>();
            flight.missile = m;
        }

        private void Awake()
        {
            missile = GetComponent<Missile>();
            body = GetComponent<Rigidbody>();
            var lampGo = new GameObject("AsatAirExhaustLight");
            lampGo.transform.SetParent(transform, false);
            lampGo.transform.localPosition = new Vector3(0f, 0f, -1.8f);
            exhaustLight = lampGo.AddComponent<Light>();
            exhaustLight.type = LightType.Point;
            exhaustLight.color = new Color(1f, 0.56f, 0.22f);
            exhaustLight.range = 45f;
            exhaustLight.intensity = 5f;
        }

        private void FixedUpdate()
        {
            if (missile == null || missile.disabled)
            {
                if (exhaustLight != null) exhaustLight.enabled = false;
                return;
            }
            float dt = Time.fixedDeltaTime;
            elapsed += dt;

            if (!checkedEnvelope && elapsed >= ClearRailSeconds)
            {
                checkedEnvelope = true;
                VerifyLaunchEnvelope();
            }

            if (!staged && elapsed >= StageSepSeconds)
            {
                staged = true;
                if (exhaustLight != null) exhaustLight.intensity = 10f;
            }
            else if (exhaustLight != null && staged)
            {
                exhaustLight.intensity = Mathf.Lerp(exhaustLight.intensity, 4f, dt * 2f);
            }

            // Drive zoom-climb attitude toward ~68 degrees pitch once cleared off the rail.
            if (body != null && elapsed >= ClearRailSeconds && registered)
            {
                Vector3 vel = body.velocity;
                float speed = vel.magnitude;
                if (speed > 60f)
                {
                    Vector3 horiz = new Vector3(vel.x, 0f, vel.z);
                    if (horiz.sqrMagnitude < 1f) horiz = new Vector3(transform.forward.x, 0f, transform.forward.z);
                    if (horiz.sqrMagnitude < 0.01f) horiz = Vector3.forward;
                    horiz.Normalize();
                    Vector3 climbDir = (horiz * Mathf.Cos(ClimbTargetPitchRad) + Vector3.up * Mathf.Sin(ClimbTargetPitchRad)).normalized;
                    Vector3 desired = climbDir * Mathf.Max(speed, 750f);
                    body.velocity = Vector3.Lerp(vel, desired, dt * 0.55f);
                    transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(body.velocity.normalized), dt * 2.5f);
                }
            }
        }

        private void VerifyLaunchEnvelope()
        {
            if (!GameAccess.IsServer())
            {
                registered = true;
                return;
            }

            Unit ownerUnit = null;
            if (missile.ownerID.IsValid && UnitRegistry.TryGetUnit(missile.ownerID, out Unit found))
                ownerUnit = found;

            FactionHQ ownerHq = ownerUnit != null ? ownerUnit.NetworkHQ : missile.NetworkHQ;
            SupportManager mgr = SupportManager.Active;
            if (ownerHq == null || mgr == null || mgr.Ops == null)
                return;

            Vector3 pos = transform.position;
            float altM = ownerUnit != null ? ownerUnit.GlobalPosition().y : pos.y;
            float speedMps = ownerUnit != null ? Mathf.Abs(ownerUnit.speed) : (body != null ? body.velocity.magnitude : 0f);
            float pitchDeg = Mathf.Asin(Mathf.Clamp(transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg;

            // Accept slightly relaxed speed/pitch after 0.45s rail separation drag/gravity, and pick target via OpsService.
            OpsStateData ops = mgr.OpsMirror != null && mgr.OpsMirror.Known ? mgr.OpsMirror.State : null;
            Vector2 span = TheaterFrame.Resolve();
            int targetSlot = -1;
            bool gateOk = altM >= AsatAirEnvelope.MinAltitudeM - 300f &&
                          speedMps >= AsatAirEnvelope.MinSpeedMps - 25f &&
                          pitchDeg >= AsatAirEnvelope.MinPitchDeg - 5f &&
                          pitchDeg <= AsatAirEnvelope.MaxPitchDeg + 5f;

            if (ops != null)
            {
                AsatAirCue cue = AsatAirEnvelope.Evaluate(altM, speedMps, pitchDeg, pos.x, pos.z, ops, SupportManager.MissionNow(), span.x, span.y);
                if (cue.HasTarget && cue.RangeOk) targetSlot = cue.TargetSlot;
            }

            if (gateOk && mgr.Ops.RegisterAirAsat(ownerHq, pos, targetSlot))
            {
                registered = true;
                return;
            }

            RodGuard.Tell(ownerHq, "ASAT-79 ABORT — OUT OF LAUNCH ENVELOPE (NEED >8.5 KM · >M1.0 · CLIMB 20-75 DEG · <55 KM)");
        }
    }
}
