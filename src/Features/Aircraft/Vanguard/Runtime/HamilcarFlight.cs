using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Fx;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Vanguard.Domain;
using BoscaliSummer.Features.Vanguard.Presentation;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal sealed partial class VanguardFlight
    {
        private const string HamilcarCargo = "UGV1_grenade";
        private const float HamilcarSecondLook = 2500f;
        private const float HamilcarLookahead = 300f;
        private const float HamilcarSettle = 1f;
        private const float HamilcarMaxSink = 0.6f;
        private const float HamilcarMaxClimb = 15f;
        private const float HamilcarAheadSeconds = 3f;
        private const float HamilcarLift = 20f;
        private const float HamilcarLevelRate = 60f;

        internal static float HamilcarHusk = HamilcarProfile.HuskSeconds;
        internal static bool HamilcarHold;

        internal static VanguardFlight HamilcarLast;
        private static int hamilcarSerial;

        private HamilcarPhase hamilcarPhase;
        private GlobalPosition hamilcarAim, hamilcarSpot, hamilcarRest;
        private Vector3 hamilcarApproach, hamilcarHeading, hamilcarGround, hamilcarNormal = Vector3.up;
        private Quaternion hamilcarRestRot;
        private bool hamilcarNoLz, hamilcarShort, hamilcarLocked, hamilcarDry;
        private float hamilcarPhaseAt, hamilcarDist, hamilcarAgl = 1000f, hamilcarAheadAgl = 1000f, hamilcarLineDist, hamilcarLineHeight;
        private float hamilcarReleaseSpeed, hamilcarSeat, hamilcarSlid, hamilcarNextProbe;
        private float hamilcarLandDist, hamilcarTouchSink, hamilcarTouchSpeed, hamilcarDrift;
        private Unit hamilcarVehicle;

        internal bool OwnsGroundContact => role == VanguardRole.Lander && hamilcarPhase >= HamilcarPhase.Final && hamilcarPhase != HamilcarPhase.Lost;

        internal bool HamilcarState(out HamilcarPhase phase, out float phaseAge, out float rangeToSpot, out bool isShort, out bool noLz)
        {
            phase = hamilcarPhase;
            phaseAge = missile.timeSinceSpawn - hamilcarPhaseAt;
            rangeToSpot = hamilcarDist;
            isShort = hamilcarShort;
            noLz = hamilcarNoLz;
            return role == VanguardRole.Lander;
        }

        internal static void ResetHamilcar()
        {
            HamilcarHusk = HamilcarProfile.HuskSeconds;
            HamilcarHold = false;
            HamilcarLast = null;
        }

        private void InitHamilcar()
        {
            hamilcarHeading = bearing;
            hamilcarReleaseSpeed = missile.rb.velocity.magnitude;

            Transform payload = missile.transform.Find("Payload");
            hamilcarSeat = payload != null ? payload.localPosition.z : 0f;

            hamilcarAim = landingZone ?? launchPos + bearing * HamilcarProfile.Reach(launchPos.y);
            if (!landingZone.HasValue) hamilcarAim.y = 0f;
            HamilcarPlan();
            HamilcarLast = this;
            missile.onDisableUnit += _ =>
            {
                if (hamilcarPhase == HamilcarPhase.Husk) return;
                VanguardStats.Bump("hamilcar.lost");

                Plugin.Logger?.LogWarning("[Vanguard] HAMILCAR lost in phase " + hamilcarPhase + " at agl " + missile.radarAlt.ToString("F0") +
                    " m, speed " + missile.speed.ToString("F0") + " m/s, age " + missile.timeSinceSpawn.ToString("F0") + " s, to aim " +
                    FastMath.Distance(missile.GlobalPosition(), hamilcarAim).ToString("F0") + " m");
            };
            VanguardStats.Bump("hamilcar.released");
        }

        internal bool HamilcarAimAt(GlobalPosition point)
        {
            if (role != VanguardRole.Lander) return false;
            target = null;
            hamilcarAim = point;
            hamilcarApproach = Vector3.zero;
            HamilcarPlan();
            return true;
        }

        private float HamilcarMinSpeed() => hamilcarPhase >= HamilcarPhase.Final ? 0f : 20f;

        private float HamilcarLifetime() => hamilcarPhase >= HamilcarPhase.Slide ? float.MaxValue : 900f;

        private void HamilcarPlan()
        {
            if (!landingZone.HasValue && target != null && !target.disabled) hamilcarAim = TargetPosition(out _);
            GlobalPosition pos = missile.GlobalPosition();
            float reach = HamilcarProfile.Reach(launchPos.y - hamilcarAim.y);
            float standOff = landingZone.HasValue ? 0f : HamilcarProfile.StandOff;
            var centre = new GlobalPosition(HamilcarProfile.Centre(launchPos.AsVector3(), hamilcarAim.AsVector3(), reach, standOff, out bool isShort));
            bool found = HamilcarSearch(pos, centre, out GlobalPosition spot, out Vector3 approach);
            if (!found && !hamilcarNoLz && hamilcarApproach != Vector3.zero) return;
            if (isShort && !hamilcarShort) VanguardStats.Bump("hamilcar.short");
            if (!found && !hamilcarNoLz) VanguardStats.Bump("hamilcar.noLz");
            hamilcarShort = isShort;
            hamilcarNoLz = !found;
            hamilcarSpot = spot;
            hamilcarApproach = approach;
            HamilcarLine(pos);
        }

        private bool HamilcarSearch(GlobalPosition from, GlobalPosition centre, out GlobalPosition spot, out Vector3 approach)
        {
            Vector3 origin = from.ToLocalPosition(), middle = centre.ToLocalPosition();
            Vector3 forward = new Vector3(middle.x - origin.x, 0f, middle.z - origin.z);
            forward = forward.sqrMagnitude > 1f ? forward.normalized : bearing;
            Vector3 right = new Vector3(forward.z, 0f, -forward.x);
            spot = centre;
            approach = forward;
            if (!Encyclopedia.Lookup.TryGetValue(HamilcarCargo, out UnitDefinition cargo)) return false;
            for (int i = 0; i < HamilcarProfile.CandidateCount; i++)
            {
                Vector2 offset = HamilcarProfile.Candidate(i, seed);
                Vector3 touch = middle + right * offset.x + forward * offset.y;
                touch.y = Datum.LocalSeaY + 1400f;
                Vector3 run = new Vector3(touch.x - origin.x, 0f, touch.z - origin.z);
                if (Vector3.Dot(run, forward) < 1f) continue;
                run.Normalize();
                if (TryRunOut(touch, run, cargo, out spot, out approach)) return true;
            }
            for (int i = 0; i <= 24; i++)
            {
                Vector2 offset = HamilcarProfile.Candidate(i, seed);
                Vector3 touch = middle + right * offset.x + forward * offset.y;
                touch.y = Datum.LocalSeaY + 1400f;
                Vector3 baseRun = new Vector3(touch.x - origin.x, 0f, touch.z - origin.z);
                if (Vector3.Dot(baseRun, forward) < 1f) continue;
                baseRun.Normalize();
                if (TryRunOut(touch, Quaternion.Euler(0f, 60f, 0f) * baseRun, cargo, out spot, out approach) ||
                    TryRunOut(touch, Quaternion.Euler(0f, -60f, 0f) * baseRun, cargo, out spot, out approach))
                    return true;
            }
            return false;
        }

        private bool TryRunOut(Vector3 touch, Vector3 run, UnitDefinition cargo, out GlobalPosition spot, out Vector3 approach)
        {
            spot = default;
            approach = run;
            if (!GroundPlacement.DryGround(touch, out Vector3 a) ||
                !GroundPlacement.DryGround(touch + run * (HamilcarProfile.SlideDistance * 0.5f), out Vector3 b) ||
                !GroundPlacement.DryGround(touch + run * HamilcarProfile.SlideDistance, out Vector3 c) ||
                Mathf.Abs(a.y - b.y) > 2f || Mathf.Abs(b.y - c.y) > 2f || Mathf.Abs(a.y - c.y) > 2f ||
                !GroundPlacement.TryPlace(cargo, c + run * (hamilcarSeat + HamilcarProfile.RollOff), Quaternion.LookRotation(run), out _))
                return false;
            spot = a.ToGlobalPosition();
            return true;
        }

        private float HamilcarAlong(GlobalPosition pos)
        {
            Vector3 to = hamilcarSpot - pos;
            return to.x * hamilcarApproach.x + to.z * hamilcarApproach.z;
        }

        private void HamilcarLine(GlobalPosition pos)
        {
            hamilcarLineDist = Mathf.Max(HamilcarAlong(pos), HamilcarProfile.GateRange + 1f);
            hamilcarLineHeight = pos.y - hamilcarSpot.y;
        }

        private float HamilcarPath(float dist) => HamilcarProfile.PathHeight(hamilcarPhase, dist,
            HamilcarProfile.GateHeight + (hamilcarLineHeight - HamilcarProfile.GateHeight) *
            (Mathf.Min(dist, hamilcarLineDist) - HamilcarProfile.GateRange) / (hamilcarLineDist - HamilcarProfile.GateRange));

        private static bool HamilcarGround(Vector3 at, out Vector3 point, out Vector3 normal)
        {
            if (Physics.Raycast(at + Vector3.up * 5f, Vector3.down, out RaycastHit hit, 3000f, (int)PhysicsLayers.StaticsMask) &&
                hit.point.y > Datum.LocalSeaY)
            {
                point = hit.point;
                normal = hit.normal;
                return true;
            }
            point = new Vector3(at.x, Datum.LocalSeaY, at.z);
            normal = Vector3.up;
            return false;
        }

        private static void HamilcarPush(Rigidbody rb, Vector3 accel)
        {
            if (rb.useGravity) accel -= Physics.gravity;
            rb.AddForce(accel, ForceMode.Acceleration);
        }

        private void TickHamilcar()
        {
            Rigidbody rb = missile.rb;
            float age = missile.timeSinceSpawn, dt = Time.fixedDeltaTime;
            Vector3 here = missile.transform.position;
            GlobalPosition pos = here.ToGlobalPosition();
            missile.SetThrottle(0f);
            if (!hamilcarLocked && hamilcarPhase == HamilcarPhase.Glide && HamilcarAlong(pos) <= HamilcarSecondLook)
            {
                hamilcarLocked = true;
                HamilcarPlan();
            }
            hamilcarDist = Mathf.Max(0f, HamilcarAlong(pos));

            if (hamilcarPhase < HamilcarPhase.Unload && (hamilcarPhase >= HamilcarPhase.Final || age >= hamilcarNextProbe))
            {
                hamilcarNextProbe = age + PlanInterval;
                hamilcarDry = HamilcarGround(here, out hamilcarGround, out hamilcarNormal);
                hamilcarAgl = here.y - hamilcarGround.y;

                HamilcarGround(here + hamilcarHeading * (rb.velocity.magnitude * HamilcarAheadSeconds) + Vector3.up * 1000f, out Vector3 ahead, out _);
                hamilcarAheadAgl = here.y - ahead.y;
            }
            float slide = HamilcarProfile.PhaseSpeed(HamilcarPhase.Slide, hamilcarSlid);
            HamilcarPhase next = HamilcarProfile.Next(hamilcarPhase, age, hamilcarDist, hamilcarAgl, slide, age - hamilcarPhaseAt, !hamilcarNoLz);
            if (next == HamilcarPhase.Slide && hamilcarPhase == HamilcarPhase.Flare && !hamilcarDry) next = HamilcarPhase.Lost;

            if (next == hamilcarPhase && (hamilcarPhase == HamilcarPhase.Final || hamilcarPhase == HamilcarPhase.Flare) && hamilcarDry &&
                hamilcarAgl <= HamilcarProfile.FlareHeight && rb.velocity.sqrMagnitude < 1f)
            {
                HamilcarEnter(HamilcarPhase.Slide, here);
                next = HamilcarPhase.Unload;
            }
            if (next != hamilcarPhase)
            {
                HamilcarEnter(next, here);
                if (missile.disabled) return;
            }
            switch (hamilcarPhase)
            {
                case HamilcarPhase.Release:
                    missile.SetAimpoint(pos + hamilcarHeading * 400f, Vector3.zero);
                    break;
                case HamilcarPhase.Glide:
                case HamilcarPhase.Final:
                case HamilcarPhase.Flare:
                    HamilcarFly(rb, pos, dt);
                    break;
                case HamilcarPhase.Slide:
                    HamilcarSlide(rb, here, slide, dt);
                    break;
                default:
                    if (hamilcarPhase == HamilcarPhase.Husk && age - hamilcarPhaseAt >= HamilcarHusk) HamilcarRemove();
                    else HamilcarPin(rb, here);
                    break;
            }
        }

        private void HamilcarEnter(HamilcarPhase next, Vector3 here)
        {
            hamilcarPhase = next;
            hamilcarPhaseAt = missile.timeSinceSpawn;
            GlobalPosition pos = here.ToGlobalPosition();
            switch (next)
            {
                case HamilcarPhase.Glide:
                    HamilcarLine(pos);
                    break;
                case HamilcarPhase.Final:

                    if (!hamilcarNoLz) LandingSmoke.Pop(hamilcarSpot.AsVector3(), 30f);
                    break;
                case HamilcarPhase.Slide:
                    Vector3 velocity = missile.rb.velocity, off = hamilcarAim - pos;
                    hamilcarTouchSink = -velocity.y;
                    hamilcarTouchSpeed = new Vector2(velocity.x, velocity.z).magnitude;
                    hamilcarLandDist = new Vector2(off.x, off.z).magnitude;
                    missile.SetTorque(0f, 0f);
                    VanguardStats.Bump("hamilcar.landed");
                    break;
                case HamilcarPhase.Unload:
                    hamilcarRest = new Vector3(here.x, hamilcarGround.y + HamilcarProfile.RestHeight, here.z).ToGlobalPosition();
                    hamilcarRestRot = missile.rb.rotation;
                    break;
                case HamilcarPhase.Husk:
                    HamilcarUnload();
                    break;
                case HamilcarPhase.Lost:
                    Detonate();
                    break;
            }
        }

        private void HamilcarFly(Rigidbody rb, GlobalPosition pos, float dt)
        {
            Vector3 toSpot = hamilcarSpot - pos;
            Vector3 want = new Vector3(toSpot.x, 0f, toSpot.z) - hamilcarApproach * (HamilcarAlong(pos) - HamilcarLookahead);
            float turn = HamilcarProfile.MaxTurnRate * dt;
            hamilcarHeading = Quaternion.Euler(0f, Mathf.Clamp(Vector3.SignedAngle(hamilcarHeading, want, Vector3.up), -turn, turn), 0f) * hamilcarHeading;

            float speed = Mathf.Min(HamilcarProfile.PhaseSpeed(hamilcarPhase, hamilcarDist), HamilcarProfile.SpeedCap(hamilcarReleaseSpeed, launchPos.y - pos.y));
            bool flare = hamilcarPhase == HamilcarPhase.Flare;

            float height = flare ? hamilcarAgl - HamilcarProfile.RestHeight : pos.y - hamilcarSpot.y;
            float path = HamilcarPath(hamilcarDist), slope = HamilcarPath(hamilcarDist + 1f) - path;
            float floor = hamilcarPhase == HamilcarPhase.Final ? HamilcarProfile.FlareHeight : HamilcarProfile.GateHeight;
            if (!flare) path = Mathf.Max(path, height - Mathf.Min(hamilcarAgl, hamilcarAheadAgl) + floor);
            float climb = Mathf.Clamp((path - height) / HamilcarSettle - slope * speed, -HamilcarMaxSink * speed, HamilcarMaxClimb);

            climb = Mathf.Max(climb, flare ? -(HamilcarProfile.TouchSink + 0.6f * hamilcarAgl)
                : -HamilcarProfile.SinkLimit(Mathf.Min(height, hamilcarAgl) - floor));
            Vector3 velocity = hamilcarHeading * speed + Vector3.up * climb;

            Vector3 accel = (velocity - rb.velocity) / dt;
            float lift = Mathf.Clamp(accel.y, -HamilcarLift, HamilcarLift);
            accel.y = 0f;
            HamilcarPush(rb, Vector3.ClampMagnitude(accel, Mathf.Sqrt(HamilcarProfile.MaxAccel * HamilcarProfile.MaxAccel - lift * lift)) + Vector3.up * lift);

            missile.SetAimpoint(pos + (flare ? hamilcarHeading : velocity.normalized) * 400f, Vector3.zero);
        }

        private void HamilcarSlide(Rigidbody rb, Vector3 here, float speed, float dt)
        {
            hamilcarSlid += speed * dt;
            Vector3 along = Vector3.ProjectOnPlane(hamilcarHeading, hamilcarNormal).normalized;
            rb.velocity = along * speed + Vector3.up * ((hamilcarGround.y + HamilcarProfile.RestHeight - here.y) / dt);
            rb.angularVelocity = Vector3.zero;
            rb.MoveRotation(Quaternion.RotateTowards(rb.rotation, Quaternion.LookRotation(along, hamilcarNormal), HamilcarLevelRate * dt));
            HamilcarPush(rb, Vector3.zero);
        }

        private void HamilcarPin(Rigidbody rb, Vector3 here)
        {
            Vector3 rest = hamilcarRest.ToLocalPosition();
            hamilcarDrift = Mathf.Max(hamilcarDrift, (here - rest).magnitude);
            rb.velocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            rb.MovePosition(rest);
            rb.MoveRotation(hamilcarRestRot);
            HamilcarPush(rb, Vector3.zero);
        }

        private void HamilcarUnload()
        {
            Spawner spawner = NetworkSceneSingleton<Spawner>.i;
            if (spawner == null || !Encyclopedia.Lookup.TryGetValue(HamilcarCargo, out UnitDefinition cargo)) return;
            Vector3 forward = hamilcarRestRot * Vector3.forward;
            Quaternion rotation = Quaternion.LookRotation(new Vector3(forward.x, 0f, forward.z));
            Vector3 desired = hamilcarRest.ToLocalPosition() + forward * (hamilcarSeat + HamilcarProfile.RollOff);
            if (!GroundPlacement.TryPlace(cargo, desired, rotation, out Vector3 point))
            {
                if (!HamilcarGround(desired, out point, out _))
                {
                    Plugin.Logger?.LogWarning("[Vanguard] HAMILCAR stopped with water off the nose - the Hexhound is lost");
                    return;
                }
                point.y += cargo.spawnOffset.y + 0.2f;
            }
            bool hold = HamilcarHold || (launcher != null && launcher is Aircraft aircraft && aircraft.Player != null);
            hamilcarVehicle = spawner.SpawnVehicle(cargo.unitPrefab, point.ToGlobalPosition(), rotation, Vector3.zero, missile.NetworkHQ,
                "HAMILCAR_UGV_" + (++hamilcarSerial), 1f, hold, null);
            VanguardStats.UgvsSpawned++;
            VanguardStats.Bump("hamilcar.unloaded");
        }

        private void HamilcarRemove()
        {
            VanguardStats.Bump("hamilcar.huskRemoved");
            RemoveQuietly(missile);
        }

        internal static void RemoveQuietly(Missile missile)
        {
            Spawner spawner = NetworkSceneSingleton<Spawner>.i;
            GameObject shell = missile.gameObject;
            missile.Networkdisabled = true;
            shell.SetActive(false);
            if (spawner != null && spawner.IsServer && spawner.ServerObjectManager != null) spawner.ServerObjectManager.Destroy(shell);
            Object.Destroy(shell);
        }

        internal static void HamilcarReport(Dictionary<string, object> h, Unit lead)
        {
            foreach (string counter in new[] { "released", "landed", "unloaded", "lost", "noLz", "short", "huskRemoved" })
                h[counter] = VanguardStats.Get("hamilcar." + counter);
            VanguardFlight f = HamilcarLast;
            Missile glider = f != null && f.missile != null && !f.missile.disabled ? f.missile : null;
            Unit vehicle = f != null && f.hamilcarVehicle != null && !f.hamilcarVehicle.disabled ? f.hamilcarVehicle : null;
            Vector3 fromRest = vehicle != null ? vehicle.GlobalPosition() - f.hamilcarRest : Vector3.zero;
            h["phase"] = f != null ? (int)f.hamilcarPhase : -1;
            h["landDist"] = f != null ? f.hamilcarLandDist : 0f;
            h["touchSink"] = f != null ? f.hamilcarTouchSink : 0f;
            h["touchSpeed"] = f != null ? f.hamilcarTouchSpeed : 0f;
            h["restDrift"] = f != null ? f.hamilcarDrift : 0f;
            h["gliderAlive"] = glider != null ? 1 : 0;
            h["vehicleAlive"] = vehicle != null ? 1 : 0;
            h["vehicleDist"] = vehicle != null ? new Vector2(fromRest.x, fromRest.z).magnitude : -1f;
            h["range"] = glider != null ? f.hamilcarDist : -1f;
            h["agl"] = glider != null ? f.hamilcarAgl : -1f;
            h["speed"] = glider != null ? glider.speed : 0f;
            h["fromLead"] = glider != null && lead != null ? FastMath.Distance(glider.GlobalPosition(), lead.GlobalPosition()) : -1f;

            int renderers = 0, drawn = 0;
            Transform payload = glider != null ? glider.transform.Find("Payload") : null;
            if (payload != null)
                foreach (Renderer renderer in payload.GetComponentsInChildren<Renderer>(true))
                {
                    renderers++;
                    if (renderer.enabled && renderer.gameObject.activeInHierarchy) drawn++;
                }
            h["payloadRenderers"] = renderers;
            h["payloadHidden"] = glider != null && drawn == 0 ? 1 : 0;
        }
    }

    internal sealed class HamilcarService : MonoBehaviour, ISceneService
    {
        public void ResetForScene() => VanguardFlight.ResetHamilcar();
    }
}
