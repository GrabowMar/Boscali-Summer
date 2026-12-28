using System.Collections.Generic;
using System;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Cysharp.Threading.Tasks;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// The part of the Vanguard flight that flies the HGV-20 Hawc hypersonic glider: boost, glide and dive, its plasma glow,
/// and switching to a newly designated target nearby.
/// </summary>
internal sealed partial class VanguardFlight
{
    internal static readonly HashSet<Missile> HawcxGlowing = new HashSet<Missile>();
    private static readonly Predicate<Missile> Gone = m => m == null || m.disabled;

    private bool hawcxFinal, hawcxGlow;
    private Unit hawcxDesignation;
    internal GlidePhase HawcxPhase { get; private set; }
    internal GlobalPosition HawcxAim { get; private set; }
    internal bool HawcxGlows => hawcxGlow;

    private void PlanHawcx(GlobalPosition pos, float age)
    {
        GlobalPosition aim;
        Vector3 targetVel = Vector3.zero;
        if (landingZone.HasValue) aim = landingZone.Value;
        else aim = TargetPosition(out targetVel);
        Vector3 to = aim - pos;
        Vector3 flat = new Vector3(to.x, 0f, to.z);
        GlidePlan plan = GlideProfile.Plan(age, flat.magnitude, pos.y, seed, hawcxFinal);
        HawcxEvents(plan.Phase, age, pos.y);
        if (plan.Phase != GlidePhase.Boost && !hawcxGlow && HawcxShift(aim))
        {
            aim = TargetPosition(out targetVel);
            to = aim - pos;
            flat = new Vector3(to.x, 0f, to.z);
            plan = GlideProfile.Plan(age, flat.magnitude, pos.y, seed, hawcxFinal);
            HawcxEvents(plan.Phase, age, pos.y);
        }
        HawcxPhase = plan.Phase;
        HawcxAim = aim;
        if (plan.Phase == GlidePhase.Terminal)
        {
            missile.SetAimpoint(aim, targetVel);
            return;
        }
        Vector3 dir = flat.sqrMagnitude > 1f ? flat.normalized : bearing;
        Vector3 right = new Vector3(dir.z, 0f, -dir.x);
        GlobalPosition point = pos + dir * 8000f + right * plan.Lateral;
        point.y = plan.Altitude;
        missile.SetAimpoint(point, Vector3.zero);
    }

    private void HawcxEvents(GlidePhase phase, float age, float altitude)
    {
        bool glow = GlideProfile.Glow(phase, age, missile.speed, altitude, hawcxGlow);
        if (glow != hawcxGlow)
        {
            if (glow) HawcxGlowing.Add(missile);
            else HawcxGlowing.Remove(missile);
            HawcxGlowing.RemoveWhere(Gone);
        }
        hawcxGlow = glow;
        if (phase == GlidePhase.Terminal && !hawcxFinal)
        {
            hawcxFinal = true;
            // The stock seeker that arms missiles is replaced, so without this the glide bomb lands unarmed: no blast effect, no fire.
            missile.Arm();
        }
    }

    private bool HawcxShift(GlobalPosition aim)
    {
        if (landingZone.HasValue) return false;
        Unit designated = DroneOrders.StrikeTarget(launcher);
        if (designated == hawcxDesignation) return false;
        hawcxDesignation = designated;
        if (designated == null || designated.disabled || designated == target) return false;
        if (!GlideProfile.CanNudge(FastMath.Distance(aim, designated.GlobalPosition()))) return false;
        target = designated;
        missile.SetTarget(designated);
        return true;
    }
}

/// <summary>
/// The part of the Vanguard flight that lands the CG-9 Hamilcar cargo glider: finds flat ground, glides, flares and slides
/// to a stop, then unloads a ground robot and clears the wreck.
/// </summary>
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

    private static int hamilcarSerial;

    private HamilcarPhase hamilcarPhase;
    private GlobalPosition hamilcarAim, hamilcarSpot, hamilcarRest;
    private Vector3 hamilcarApproach, hamilcarHeading, hamilcarGround, hamilcarNormal = Vector3.up;
    private Quaternion hamilcarRestRot;
    private bool hamilcarNoLz, hamilcarShort, hamilcarLocked, hamilcarDry;
    private float hamilcarPhaseAt, hamilcarDist, hamilcarAgl = 1000f, hamilcarAheadAgl = 1000f, hamilcarLineDist, hamilcarLineHeight;
    private float hamilcarReleaseSpeed, hamilcarSeat, hamilcarSlid, hamilcarNextProbe;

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
    }

    private void InitHamilcar()
    {
        hamilcarHeading = bearing;
        hamilcarReleaseSpeed = missile.rb.linearVelocity.magnitude;

        Transform payload = missile.transform.Find("Payload");
        hamilcarSeat = payload != null ? payload.localPosition.z : 0f;

        hamilcarAim = landingZone ?? launchPos + bearing * HamilcarProfile.Reach(launchPos.y);
        if (!landingZone.HasValue) hamilcarAim.y = 0f;
        HamilcarPlan();
        missile.onDisableUnit += _ =>
        {
            if (hamilcarPhase == HamilcarPhase.Husk) return;

            Plugin.Logger?.LogWarning("[Vanguard] HAMILCAR lost in phase " + hamilcarPhase + " at agl " + missile.radarAlt.ToString("F0") +
                " m, speed " + missile.speed.ToString("F0") + " m/s, age " + missile.timeSinceSpawn.ToString("F0") + " s, to aim " +
                FastMath.Distance(missile.GlobalPosition(), hamilcarAim).ToString("F0") + " m");
        };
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

            HamilcarGround(here + hamilcarHeading * (rb.linearVelocity.magnitude * HamilcarAheadSeconds) + Vector3.up * 1000f, out Vector3 ahead, out _);
            hamilcarAheadAgl = here.y - ahead.y;
        }
        float slide = HamilcarProfile.PhaseSpeed(HamilcarPhase.Slide, hamilcarSlid);
        HamilcarPhase next = HamilcarProfile.Next(hamilcarPhase, age, hamilcarDist, hamilcarAgl, slide, age - hamilcarPhaseAt, !hamilcarNoLz);
        if (next == HamilcarPhase.Slide && hamilcarPhase == HamilcarPhase.Flare && !hamilcarDry) next = HamilcarPhase.Lost;

        if (next == hamilcarPhase && (hamilcarPhase == HamilcarPhase.Final || hamilcarPhase == HamilcarPhase.Flare) && hamilcarDry &&
            hamilcarAgl <= HamilcarProfile.FlareHeight && rb.linearVelocity.sqrMagnitude < 1f)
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
                else HamilcarPin(rb);
                break;
        }
    }

    private void HamilcarEnter(HamilcarPhase next, Vector3 here)
    {
        if (next == HamilcarPhase.Husk && !HamilcarUnload()) next = HamilcarPhase.Lost;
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
                missile.SetTorque(0f, 0f);
                break;
            case HamilcarPhase.Unload:
                hamilcarRest = new Vector3(here.x, hamilcarGround.y + HamilcarProfile.RestHeight, here.z).ToGlobalPosition();
                hamilcarRestRot = missile.rb.rotation;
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

        Vector3 accel = (velocity - rb.linearVelocity) / dt;
        float lift = Mathf.Clamp(accel.y, -HamilcarLift, HamilcarLift);
        accel.y = 0f;
        HamilcarPush(rb, Vector3.ClampMagnitude(accel, Mathf.Sqrt(HamilcarProfile.MaxAccel * HamilcarProfile.MaxAccel - lift * lift)) + Vector3.up * lift);

        missile.SetAimpoint(pos + (flare ? hamilcarHeading : velocity.normalized) * 400f, Vector3.zero);
    }

    private void HamilcarSlide(Rigidbody rb, Vector3 here, float speed, float dt)
    {
        hamilcarSlid += speed * dt;
        Vector3 along = Vector3.ProjectOnPlane(hamilcarHeading, hamilcarNormal).normalized;
        rb.linearVelocity = along * speed + Vector3.up * ((hamilcarGround.y + HamilcarProfile.RestHeight - here.y) / dt);
        rb.angularVelocity = Vector3.zero;
        rb.MoveRotation(Quaternion.RotateTowards(rb.rotation, Quaternion.LookRotation(along, hamilcarNormal), HamilcarLevelRate * dt));
        HamilcarPush(rb, Vector3.zero);
    }

    private void HamilcarPin(Rigidbody rb)
    {
        Vector3 rest = hamilcarRest.ToLocalPosition();
        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;
        rb.MovePosition(rest);
        rb.MoveRotation(hamilcarRestRot);
        HamilcarPush(rb, Vector3.zero);
    }

    private bool HamilcarUnload()
    {
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner == null || !Encyclopedia.Lookup.TryGetValue(HamilcarCargo, out UnitDefinition cargo)) return false;
        Vector3 forward = Vector3.ProjectOnPlane(hamilcarRestRot * Vector3.forward, Vector3.up).normalized;
        if (forward == Vector3.zero) forward = hamilcarHeading;
        Vector3 right = Vector3.Cross(Vector3.up, forward);
        Quaternion rotation = Quaternion.LookRotation(forward);
        Vector3 desired = hamilcarRest.ToLocalPosition() + forward * (hamilcarSeat + HamilcarProfile.RollOff);
        if (!GroundPlacement.TryPlace(cargo, desired, rotation, out Vector3 point) &&
            !GroundPlacement.TryPlace(cargo, desired + forward * 3f, rotation, out point) &&
            !GroundPlacement.TryPlace(cargo, desired + right * 3f, rotation, out point) &&
            !GroundPlacement.TryPlace(cargo, desired - right * 3f, rotation, out point))
        {
            Plugin.Logger?.LogWarning("[Vanguard] HAMILCAR found no clear ground at the ramp");
            return false;
        }
        bool hold = HamilcarHold || (launcher != null && launcher is Aircraft aircraft && aircraft.Player != null);
        return spawner.SpawnVehicle(cargo.unitPrefab, point.ToGlobalPosition(), rotation, Vector3.zero, missile.NetworkHQ,
            "HAMILCAR_UGV_" + (++hamilcarSerial), 1f, hold, null) != null;
    }

    private void HamilcarRemove()
    {
        RemoveQuietly(missile);
    }

    internal static void RemoveQuietly(Missile missile)
    {
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        GameObject shell = missile.gameObject;
        missile.Networkdisabled = true;
        shell.SetActive(false);
        if (spawner != null && spawner.IsServer && spawner.ServerObjectManager != null) spawner.ServerObjectManager.Destroy(shell);
        UnityEngine.Object.Destroy(shell);
    }
}

/// <summary>
/// The part of the Vanguard flight that runs the AGT-80 Orca torpedo: air drop, swimming at ships, searching, and waiting
/// asleep under water until a hostile ship comes near.
/// </summary>
internal sealed partial class VanguardFlight
{
    private bool orcaArmed;
    private bool sleeper;
    private bool asleep;
    private GlobalPosition orcaAim;
    private float restDepth = OrcaSleeper.SleepDepth;
    private float runDepth = WaterRun.Depth;
    private float sleptAge = -1f;
    private float nextScan;

    private float OrcaLifetime() => sleptAge < 0f ? 400f : sleptAge + OrcaSleeper.SleepSeconds + 120f;

    private void PlanTorpedo(GlobalPosition pos)
    {
        if (!orcaArmed) ArmOrca();
        if (underwater)
        {
            if (asleep) PlanSleep(pos);
            else PlanSwim(pos);
            return;
        }
        if (!sleeper && !HostileHull(target)) Retask(orcaAim);
        Vector3 tVel = Vector3.zero;
        GlobalPosition aim = sleeper ? orcaAim : TargetPosition(out tVel);
        if (!sleeper) orcaAim = aim;
        Vector3 to = aim - pos;
        float flat = new Vector2(to.x, to.z).magnitude;
        GlobalPosition point;
        if (sleeper)
        {
            point = aim;
            point.y = flat > OrcaSleeper.DiveRange ? Mathf.Clamp(flat * 0.05f, 30f, 2000f) : -20f;
        }
        else if (flat > WaterRun.EntryRange)
        {
            point = aim + tVel * (flat / 250f);
            point.y = Mathf.Clamp(flat * 0.05f, 30f, 2000f);
        }
        else
        {
            Vector3 dir = flat > 1f ? new Vector3(to.x, 0f, to.z) / flat : missile.transform.forward;
            point = pos + dir * 300f;
            point.y = -20f;
        }
        missile.SetAimpoint(point, tVel);
    }

    private void ArmOrca()
    {
        orcaArmed = true;
        if (HostileHull(target)) return;
        if (LandingZones.TryGet(launcher, out GlobalPosition mark) && mark.y <= 0.5f)
        {
            Vector3 offset = mark - launchPos;
            offset.y = 0f;
            if (offset.sqrMagnitude <= 12000f * 12000f)
            {
                sleeper = true;
                orcaAim = mark;
                target = null;
                missile.SetTarget(null);
                return;
            }
        }
        GlobalPosition aim = target != null && !target.disabled
            ? TargetPosition(out _)
            : launchPos + bearing * OrcaSleeper.DropRange(launchPos.y);
        Retask(aim);
    }

    private void Retask(GlobalPosition aim)
    {
        Ship hull = NearestHostileShip(aim, OrcaSleeper.AttackRadius);
        sleeper = hull == null;
        orcaAim = aim;
        target = hull;
        missile.SetTarget(hull);
    }

    private Ship NearestHostileShip(GlobalPosition at, float radius, Vector3 heading = default)
    {
        FactionHQ own = missile.NetworkHQ;
        if (own == null) return null;
        Ship best = null;
        float bestSq = radius * radius;
        foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
        {
            if (hq == null || hq == own) continue;
            foreach (PersistentID id in hq.factionUnits)
            {
                if (!UnitRegistry.TryGetUnit(id, out Unit unit) || !(unit is Ship ship) || !HostileHull(ship)) continue;
                Vector3 off = ship.GlobalPosition() - at;
                off.y = 0f;
                float sq = off.sqrMagnitude;
                if (sq > bestSq || OutsideCloseTurn(heading, off)) continue;
                bestSq = sq;
                best = ship;
            }
        }
        return best;
    }

    private bool HostileHull(Unit unit) => unit is Ship ship && ship != null && !ship.disabled && missile.NetworkHQ != null &&
        ship.NetworkHQ != null && ship.NetworkHQ != missile.NetworkHQ;

    private static bool OutsideCloseTurn(Vector3 heading, Vector3 to) =>
        heading != Vector3.zero && to.sqrMagnitude < 600f * 600f && Vector3.Angle(heading, to) > 75f;

    private void Sleep()
    {
        bool first = sleptAge < 0f;
        if (first) sleptAge = missile.timeSinceSpawn;
        asleep = true;
        target = null;
        missile.SetTarget(null);
        missile.SetThrottle(0f);
        lostFor = 0f;
        searchFor = -1f;
        nextScan = 0f;
        Vector3 here = missile.transform.position;
        restDepth = Physics.Raycast(here + Vector3.up * 5f, Vector3.down, out RaycastHit floor, 200f, (int)PhysicsLayers.StaticsMask)
            ? OrcaSleeper.RestDepth(floor.point.GlobalY())
            : OrcaSleeper.SleepDepth;
        float km = launcher != null && !launcher.disabled ? FastMath.Distance(launcher.GlobalPosition(), missile.GlobalPosition()) / 1000f : 0f;
        OrcaNet.Report(launcher, OrcaCall.Set, null, km);
    }

    private void PlanSleep(GlobalPosition pos)
    {
        float age = missile.timeSinceSpawn;
        if (age < nextScan) return;
        nextScan = age + OrcaSleeper.ScanInterval;
        if (OrcaSleeper.Expired(age - sleptAge))
        {
            ScuttleOrca();
            return;
        }
        Ship hull = NearestHostileShip(pos, OrcaSleeper.WakeRange);
        if (hull == null) return;
        asleep = false;
        target = hull;
        missile.SetTarget(hull);
        missile.SetThrottle(1f);
        Vector3 to = hull.GlobalPosition() - pos;
        to.y = 0f;
        if (to.sqrMagnitude > 1f) swimHeading = to.normalized;
        OrcaNet.Report(launcher, OrcaCall.Awake, hull, 0f);
    }

    private void PlanSwim(GlobalPosition pos)
    {
        Vector3 here = missile.transform.position;
        runDepth = Physics.Raycast(here + Vector3.up * 5f, Vector3.down, out RaycastHit floor, 60f, (int)PhysicsLayers.StaticsMask)
            ? WaterRun.RunDepth(floor.point.GlobalY())
            : WaterRun.Depth;
        bool tracking = HostileHull(target);
        Vector3 to = tracking ? target.GlobalPosition() - pos : Vector3.zero;
        Vector3 flatTo = new Vector3(to.x, 0f, to.z);
        if (tracking && OutsideCloseTurn(swimHeading, flatTo)) tracking = false;
        if (tracking)
        {
            lostFor = 0f;
            searchFor = -1f;
            Vector3 lead = flatTo.magnitude > WaterRun.StopLeadRange && target.rb != null
                ? flatTo + new Vector3(target.rb.linearVelocity.x, 0f, target.rb.linearVelocity.z) * (flatTo.magnitude / WaterRun.Speed)
                : flatTo;
            swimHeading = lead.normalized;
            return;
        }
        lostFor += PlanInterval;
        if (lostFor < WaterRun.LostLimit) return;
        float age = missile.timeSinceSpawn;
        if (age >= nextScan)
        {
            nextScan = age + OrcaSleeper.ScanInterval;
            Ship replacement = NearestHostileShip(pos, OrcaSleeper.WakeRange, swimHeading);
            if (replacement != null && replacement != target)
            {
                target = replacement;
                missile.SetTarget(replacement);
                return;
            }
        }
        searchFor = searchFor < 0f ? 0f : searchFor + PlanInterval;
        if (searchFor > WaterRun.SearchTime)
        {
            if (sleptAge < 0f || !OrcaSleeper.Expired(age - sleptAge)) Sleep();
            else ScuttleOrca();
            return;
        }
        swimHeading = Quaternion.Euler(0f, WaterRun.SnakeYaw(searchFor, seed) * PlanInterval, 0f) * swimHeading;
    }

    public bool SwimTick()
    {
        if (missile.disabled) return false;
        float y = missile.GlobalPosition().y;
        Rigidbody rb = missile.rb;
        float dt = Time.fixedDeltaTime;
        if (!underwater)
        {
            if (y > 0f) return false;
            underwater = true;
            Vector3 v0 = new Vector3(rb.linearVelocity.x, 0f, rb.linearVelocity.z);
            swimHeading = v0.sqrMagnitude > 1f ? v0.normalized : missile.transform.forward;
            if (sleeper || !WaterRun.Accepts(HostileHull(target))) Sleep();
            else OrcaNet.Report(launcher, OrcaCall.Running, target, 0f);
        }
        if (asleep)
        {
            Vector3 hold = OrcaSleeper.Settle(new Vector3(rb.linearVelocity.x, 0f, rb.linearVelocity.z), dt);
            hold.y = rb.linearVelocity.y + (WaterRun.VerticalAccel(y, rb.linearVelocity.y, restDepth) - Physics.gravity.y) * dt;
            rb.linearVelocity = hold;
            rb.angularVelocity = Vector3.zero;
            rb.MoveRotation(Quaternion.LookRotation(swimHeading));
            return true;
        }
        Vector3 here = missile.transform.position;
        if (HostileHull(target) && target is Ship keel)
        {
            Vector3 off = target.GlobalPosition() - missile.GlobalPosition();
            if (WaterRun.UnderKeel(new Vector2(off.x, off.z).magnitude, keel.maxRadius))
            {
                Hit(keel);
                missile.Detonate(Vector3.up, true, false);
                return true;
            }
        }
        if (Physics.Linecast(here, here + 1.1f * dt * rb.linearVelocity, out RaycastHit hit,
            (int)PhysicsLayers.ShipsMask | (int)PhysicsLayers.StaticsMask))
        {
            bool hull = ((1 << hit.collider.gameObject.layer) & (int)PhysicsLayers.ShipsMask) != 0;
            if (hull) Hit(hit.collider.GetComponentInParent<Ship>());
            missile.Detonate(hit.normal, hull, !hull);
            return true;
        }
        Vector3 v = swimHeading * WaterRun.RunSpeed(new Vector2(rb.linearVelocity.x, rb.linearVelocity.z).magnitude, dt);

        v.y = rb.linearVelocity.y + (WaterRun.VerticalAccel(y, rb.linearVelocity.y, runDepth) - Physics.gravity.y) * dt;
        rb.linearVelocity = v;
        rb.angularVelocity = Vector3.zero;
        rb.MoveRotation(Quaternion.LookRotation(new Vector3(v.x, v.y * 0.2f, v.z)));
        return true;
    }

    private void Hit(Ship ship)
    {
        OrcaNet.Report(launcher, OrcaCall.Hit, ship != null ? ship : target, 0f);
    }

    private void ScuttleOrca()
    {
        OrcaNet.Report(launcher, OrcaCall.Expired, null, 0f);
        RemoveQuietly(missile);
    }
}

/// <summary>
/// The part of the Vanguard flight that flies the ADM-160X Bait decoy: route and orbit, jammer mode and charge, faked radar
/// size, and when to drop chaff or parachute decoys.
/// </summary>
internal sealed partial class VanguardFlight
{
    private bool baitAnnounced;
    private bool baitOrbiting;
    private bool baitTuned;
    private GlobalPosition chaffAt;
    private GlobalPosition chuteAt;
    private int baitChaffLeft = BaitRules.ChaffBursts;
    private int baitChutesLeft = BaitRules.ChuteCapacity;
    private float baitLastChuteAt = -99f;
    private BaitDrfmMode baitMode = BaitDrfmMode.Fighter;
    private float baitCharge = 1f;
    private Missile baitThreat;

    private void PlanBait(GlobalPosition pos)
    {
        if (missile.timeSinceSpawn >= BaitRules.Lifetime)
        {
            Detonate();
            return;
        }
        if (!baitTuned)
        {
            baitTuned = true;
            missile.gLimit = BaitRules.GLimit;
        }
        float now = Time.timeSinceLevelLoad;
        if (!baitAnnounced)
        {
            baitAnnounced = true;
            chaffAt = pos;
            chuteAt = pos;
            MaldxService.Launched(missile, launcher, baitMode, baitChaffLeft, baitChutesLeft);
        }

        // Consume player MFD commands queued through VanguardNet.
        if (MaldxService.ConsumeCycleMode(missile))
        {
            baitMode = BaitRules.CycleMode(baitMode);
            MaldxService.UpdateTelemetry(missile, baitMode, baitCharge, baitChaffLeft, baitChutesLeft, notifyMode: true);
        }
        if (MaldxService.ConsumePopChaff(missile) && baitChaffLeft > 0)
        {
            DispenseBaitChaff(pos);
        }
        if (MaldxService.ConsumeDropChute(missile) && baitChutesLeft > 0)
        {
            DropBaitChute(pos, now);
        }

        // Step finite DRFM repeater capacitor & apply live RCS.
        baitCharge = BaitRules.StepCharge(baitCharge, baitMode, PlanInterval);
        if (baitCharge <= 0f && baitMode != BaitDrfmMode.Passive)
        {
            baitMode = BaitDrfmMode.Passive;
            MaldxService.UpdateTelemetry(missile, baitMode, baitCharge, baitChaffLeft, baitChutesLeft, notifyMode: true);
        }
        else
        {
            MaldxService.UpdateTelemetry(missile, baitMode, baitCharge, baitChaffLeft, baitChutesLeft, notifyMode: false);
        }

        missile.RCS = missile.timeSinceSpawn >= BaitRules.SpoofDelay
            ? BaitRules.RcsForMode(baitMode, baitCharge)
            : BaitRules.PassiveRcs;

        bool underThreat = baitThreat != null && !baitThreat.disabled && baitThreat.targetID == missile.persistentID;
        missile.SetThrottle(BaitRules.Throttle(missile.speed, dashing: underThreat));

        Vector3 flown = pos - launchPos;
        float travelled = new Vector2(flown.x, flown.z).magnitude;
        Vector3 dir = bearing;
        GlobalPosition point;
        Unit lure = BaitLure();
        Vector3 toLure = Vector3.zero;
        GlobalPosition lurePos = default;
        if (lure != null)
        {
            lurePos = missile.NetworkHQ != null && missile.NetworkHQ.TryGetKnownPosition(lure, out GlobalPosition known)
                ? known : lure.GlobalPosition();
            toLure = lurePos - pos;
            toLure.y = 0f;
        }
        float orbitRange = baitOrbiting ? BaitRules.OrbitEnter + DecoyRoute.Lookahead * 0.25f : BaitRules.OrbitEnter;
        baitOrbiting = lure != null && toLure.sqrMagnitude <= orbitRange * orbitRange;

        bool inTargetZone = baitOrbiting || (lure != null && toLure.sqrMagnitude <= (BaitRules.OrbitEnter * 1.5f) * (BaitRules.OrbitEnter * 1.5f)) || travelled >= 8000f;
        float distSinceChute = FastMath.Distance(pos, chuteAt);
        if (BaitRules.ShouldAutoDropChute(baitChutesLeft, distSinceChute, now - baitLastChuteAt, inTargetZone, underThreat))
            DropBaitChute(pos, now);

        // Finite corridor chaff: only dispense when under radar threat or spacing near friendly aircraft.
        if (baitChaffLeft > 0 && !FastMath.InRange(pos, chaffAt, BaitRules.ChaffAutoSpacing) &&
            (underThreat || HasNearbyFriendlyAircraft(pos, 5000f)))
            DispenseBaitChaff(pos);

        if (baitOrbiting)
        {
            Vector2 off = MaldxRules.OrbitOffset(new Vector2(-toLure.x, -toLure.z), BaitRules.OrbitRadius, BaitRules.OrbitLeadDeg);
            point = lurePos + new Vector3(off.x, 0f, off.y);
        }
        else
        {
            if (lure != null && toLure.sqrMagnitude > 1f) dir = toLure.normalized;
            Vector3 right = new Vector3(dir.z, 0f, -dir.x);
            point = pos + dir * DecoyRoute.Lookahead + right * DecoyRoute.Lateral(travelled, seed);
        }
        point.y = BaitRules.CruiseAltitude(launchPos.y, pos.y - missile.radarAlt);
        missile.SetAimpoint(point, Vector3.zero);
    }

    private void DispenseBaitChaff(GlobalPosition pos)
    {
        baitChaffLeft--;
        chaffAt = pos;
        MaldxService.Seed(missile, pos);
        MaldxService.UpdateTelemetry(missile, baitMode, baitCharge, baitChaffLeft, baitChutesLeft, notifyMode: false);
    }

    private void DropBaitChute(GlobalPosition pos, float now)
    {
        MissileDefinition chuteDef = BaitChuteStore.Definition;
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (chuteDef == null || spawner == null) return;
        baitChutesLeft--;
        baitLastChuteAt = now;
        chuteAt = pos;
        Vector3 spawnPos = missile.transform.position - Vector3.up * 1.2f;
        Vector3 vel = missile.rb != null ? missile.rb.linearVelocity * 0.35f + Vector3.down * 4f : Vector3.down * 4f;
        Unit owner = launcher != null && !launcher.disabled ? launcher : missile;
        spawner.SpawnMissile(chuteDef, spawnPos, Quaternion.LookRotation(Vector3.forward, Vector3.up), vel, null, owner);
        MaldxService.UpdateTelemetry(missile, baitMode, baitCharge, baitChaffLeft, baitChutesLeft, notifyMode: false);
        MaldxNet.Send(MaldxNet.ChuteDropped, missile, launcher, 0u, baitChutesLeft, (byte)baitMode, (byte)baitChaffLeft, (byte)baitChutesLeft);
    }

    private bool HasNearbyFriendlyAircraft(GlobalPosition pos, float rangeM)
    {
        FactionHQ hq = missile.NetworkHQ;
        if (hq == null) return false;
        float rangeSq = rangeM * rangeM;
        List<Aircraft> all = UnitRegistry.allAircraft;
        for (int i = 0; i < all.Count; i++)
        {
            Aircraft a = all[i];
            if (a != null && !a.disabled && a.NetworkHQ == hq && (a.GlobalPosition() - pos).sqrMagnitude <= rangeSq)
                return true;
        }
        return false;
    }

    private Unit BaitLure()
    {
        Unit lure = DroneOrders.StrikeTarget(launcher);
        if (lure == null && launcher is Aircraft ai && ai.Player == null &&
            ai.pilots != null && ai.pilots.Length > 0 && ai.pilots[0] != null &&
            ai.pilots[0].currentState is AIPilotCombatModes combat)
            lure = GameAccess.GetAiCurrentTarget(combat);
        if (lure == null || lure.disabled) lure = target;
        return lure != null && !lure.disabled && lure != missile && lure.NetworkHQ != missile.NetworkHQ ? lure : null;
    }

    private void CountDrawn()
    {
        // Expendable missile sponge: track inbound threats (for auto-chute & shooter expose), NO ShedDecoy invincibility!
        ThreatScan.Inbound(missile, inbound);
        Missile closest = null;
        float rangeLimit = BaitRules.SpoofMaxRange;
        for (int i = 0; i < inbound.Count; i++)
        {
            Missile threat = inbound[i];
            if (!Hostile(threat, missile.NetworkHQ)) continue;
            float closing = ClosingOn(threat, out float distance);
            if (closing <= 20f || distance >= rangeLimit) continue;
            closest = threat;
            rangeLimit = distance;
        }
        baitThreat = closest;
    }
}

/// <summary>
/// What ADM-160X Bait decoys do to the enemy, run on the host: lure radar missiles off friendly aircraft, blind them with
/// chaff, and reveal the radars and shooters that react.
/// </summary>
internal sealed class MaldxService : MonoBehaviour, ISceneService
{
    private sealed class Bait
    {
        public Missile Missile;
        public Unit Launcher;
        public int Blinded, Drawn;
        public BaitDrfmMode Mode = BaitDrfmMode.Fighter;
        public float Charge = 1f;
        public int ChaffLeft = BaitRules.ChaffBursts;
        public int ChutesLeft = BaitRules.ChuteCapacity;
        public bool PendingCycleMode, PendingDropChute, PendingPopChaff;
    }

    private struct Cloud
    {
        public GlobalPosition At;
        public float Until;
        public FactionHQ Hq;
        public Bait Source;
    }

    private static readonly List<Bait> Baits = new List<Bait>();
    private static readonly List<Cloud> Clouds = new List<Cloud>();
    private static readonly BaitClientModes ClientModes = new BaitClientModes();
    private static readonly Dictionary<FactionHQ, BaitExposureLedger> Ledgers = new Dictionary<FactionHQ, BaitExposureLedger>();
    private readonly Dictionary<Missile, float> nextRollAt = new Dictionary<Missile, float>();
    private readonly List<Missile> staleRolls = new List<Missile>();
    private readonly List<Radar> emitters = new List<Radar>();
    private readonly HashSet<Radar> unique = new HashSet<Radar>();
    private readonly List<uint> live = new List<uint>();
    private float nextScan, nextScreen;

    public void ResetForScene()
    {
        MaldxChaff.Clear();
        BaitChuteRegistry.Clear();
        foreach (Bait bait in Baits)
            if (bait.Missile != null) bait.Missile.onDisableUnit -= OnBaitDisabled;
        Baits.Clear();
        Clouds.Clear();
        ClientModes.Clear();
        nextRollAt.Clear();
        staleRolls.Clear();
        Ledgers.Clear();
        emitters.Clear();
        unique.Clear();
        live.Clear();
        nextScan = nextScreen = 0f;
    }

    internal static BaitDrfmMode ModeOf(Missile missile)
    {
        if (missile == null) return BaitDrfmMode.Passive;
        for (int i = 0; i < Baits.Count; i++)
            if (ReferenceEquals(Baits[i].Missile, missile)) return Baits[i].Mode;
        return ClientModes.Read(missile.persistentID.Id);
    }

    internal static void MirrorClientMode(uint baitId, BaitDrfmMode mode, bool retired) =>
        ClientModes.Apply(baitId, mode, retired, Time.timeSinceLevelLoad);

    internal static bool RequestCycleMode(Missile missile)
    {
        Bait bait = FindBait(missile);
        if (bait == null) return false;
        bait.PendingCycleMode = true;
        return true;
    }

    internal static bool RequestDropChute(Missile missile)
    {
        Bait bait = FindBait(missile);
        if (bait == null || bait.ChutesLeft <= 0) return false;
        bait.PendingDropChute = true;
        return true;
    }

    internal static bool RequestPopChaff(Missile missile)
    {
        Bait bait = FindBait(missile);
        if (bait == null || bait.ChaffLeft <= 0) return false;
        bait.PendingPopChaff = true;
        return true;
    }

    internal static bool ConsumeCycleMode(Missile missile)
    {
        Bait bait = FindBait(missile);
        if (bait == null || !bait.PendingCycleMode) return false;
        bait.PendingCycleMode = false;
        return true;
    }

    internal static bool ConsumeDropChute(Missile missile)
    {
        Bait bait = FindBait(missile);
        if (bait == null || !bait.PendingDropChute) return false;
        bait.PendingDropChute = false;
        return true;
    }

    internal static bool ConsumePopChaff(Missile missile)
    {
        Bait bait = FindBait(missile);
        if (bait == null || !bait.PendingPopChaff) return false;
        bait.PendingPopChaff = false;
        return true;
    }

    internal static void UpdateTelemetry(Missile missile, BaitDrfmMode mode, float charge, int chaffLeft, int chutesLeft, bool notifyMode)
    {
        Bait bait = FindBait(missile);
        if (bait == null) return;
        bait.Mode = mode;
        bait.Charge = charge;
        bait.ChaffLeft = chaffLeft;
        bait.ChutesLeft = chutesLeft;
        if (notifyMode && IsPlayer(bait.Launcher))
            MaldxNet.Send(MaldxNet.ModeChanged, missile, bait.Launcher, 0u, Mathf.RoundToInt(charge * 100f), (byte)mode, (byte)chaffLeft, (byte)chutesLeft);
    }

    private static Bait FindBait(Missile missile)
    {
        if (missile == null) return null;
        for (int i = 0; i < Baits.Count; i++)
            if (ReferenceEquals(Baits[i].Missile, missile)) return Baits[i];
        return null;
    }

    public static void Seed(Missile missile, GlobalPosition at)
    {
        Bait bait = FindBait(missile);
        if (bait == null || missile.NetworkHQ == null) return;
        Clouds.Add(new Cloud { At = at, Until = Time.timeSinceLevelLoad + BaitRules.ChaffSeconds, Hq = missile.NetworkHQ, Source = bait });
    }

    private void Defend(float now)
    {
        for (int i = Clouds.Count - 1; i >= 0; i--)
            if (Clouds[i].Until <= now || Clouds[i].Hq == null) Clouds.RemoveAt(i);

        staleRolls.Clear();
        foreach (KeyValuePair<Missile, float> pair in nextRollAt)
            if (pair.Key == null || pair.Key.disabled) staleRolls.Add(pair.Key);
        for (int i = 0; i < staleRolls.Count; i++) nextRollAt.Remove(staleRolls[i]);

        List<Missile> missiles = ThreatScan.ActiveMissiles();
        for (int i = 0; i < missiles.Count; i++)
        {
            Missile threat = missiles[i];
            if (threat == null || threat.disabled || threat.NetworkHQ == null ||
                !SeductionRule.IsRadarSeeker(threat.GetSeekerType())) continue;
            if (!UnitRegistry.TryGetUnit(threat.targetID, out Unit target) || target is not Aircraft ||
                target == null || target.disabled || target.NetworkHQ == null || target.NetworkHQ == threat.NetworkHQ) continue;
            if (!TrySpoof(threat, target, now)) Screen(threat, target);
        }
    }

    private bool TrySpoof(Missile threat, Unit target, float now)
    {
        if (threat.seekerMode != Missile.SeekerMode.activeLock || threat.rb == null) return false;
        if (nextRollAt.TryGetValue(threat, out float readyAt) && now < readyAt) return false;

        GlobalPosition from = threat.GlobalPosition();
        Vector3 toAircraft = target.GlobalPosition() - from;
        Vector3 forward = threat.transform.forward;
        float targetRcs = Mathf.Max(target.RCS, 0.5f);

        Missile bestDecoy = null;
        Bait bestBait = null;
        Unit bestLauncher = null;
        float bestChance = 0f;

        // Evaluate live ADM-160X Baits (<= 2.0 km, <= 18 deg, 35-65% chance).
        for (int i = 0; i < Baits.Count; i++)
        {
            Bait bait = Baits[i];
            Missile decoy = bait.Missile;
            if (decoy == null || decoy.disabled || decoy.rb == null || decoy.NetworkHQ != target.NetworkHQ ||
                decoy.timeSinceSpawn < BaitRules.SpoofDelay || bait.Mode == BaitDrfmMode.Passive || bait.Charge <= 0f) continue;
            Vector3 toBait = decoy.GlobalPosition() - from;
            float dist = toBait.magnitude;
            if (dist <= 1f) continue;
            float closing = Vector3.Dot(threat.rb.linearVelocity - decoy.rb.linearVelocity, toBait / dist);
            if (!BaitRules.CanSeduce(toAircraft, toBait, forward, closing, decoy.RCS, targetRcs, isChute: false, out float chance)) continue;
            if (chance <= bestChance) continue;
            if (Physics.Linecast(threat.transform.position, decoy.transform.position, (int)PhysicsLayers.StaticsMask)) continue;
            bestChance = chance;
            bestDecoy = decoy;
            bestBait = bait;
            bestLauncher = bait.Launcher;
        }

        // Evaluate floating VG_BaitChute parachute decoys (<= 2.5 km, <= 20 deg, 40-65% chance).
        IReadOnlyList<BaitChuteRegistry.Entry> chutes = BaitChuteRegistry.Live;
        for (int i = 0; i < chutes.Count; i++)
        {
            BaitChuteRegistry.Entry entry = chutes[i];
            Missile decoy = entry.Missile;
            if (decoy == null || decoy.disabled || decoy.rb == null || decoy.NetworkHQ != target.NetworkHQ) continue;
            Vector3 toChute = decoy.GlobalPosition() - from;
            float dist = toChute.magnitude;
            if (dist <= 1f) continue;
            float closing = Vector3.Dot(threat.rb.linearVelocity - decoy.rb.linearVelocity, toChute / dist);
            if (!BaitRules.CanSeduce(toAircraft, toChute, forward, closing, decoy.RCS, targetRcs, isChute: true, out float chance)) continue;
            if (chance <= bestChance) continue;
            if (Physics.Linecast(threat.transform.position, decoy.transform.position, (int)PhysicsLayers.StaticsMask)) continue;
            bestChance = chance;
            bestDecoy = decoy;
            bestBait = null;
            bestLauncher = entry.Launcher;
        }

        if (bestDecoy == null) return false;
        nextRollAt[threat] = now + BaitRules.SeduceCooldownSeconds;
        if (UnityEngine.Random.value >= bestChance) return false;
        if (!TryCapture(threat, bestDecoy)) return false;

        int drawn = 1;
        byte mode = (byte)BaitDrfmMode.Heavy;
        byte chaffLeft = 0;
        byte chutesLeft = 0;
        if (bestBait != null)
        {
            bestBait.Drawn++;
            drawn = bestBait.Drawn;
            mode = (byte)bestBait.Mode;
            chaffLeft = (byte)bestBait.ChaffLeft;
            chutesLeft = (byte)bestBait.ChutesLeft;
        }
        MaldxNet.Send(MaldxNet.Spoofed, bestDecoy, bestLauncher, target.persistentID.Id, drawn, mode, chaffLeft, chutesLeft);
        return true;
    }

    private static void Screen(Missile threat, Unit target)
    {
        if (Clouds.Count == 0) return;
        GlobalPosition from = threat.GlobalPosition();
        GlobalPosition targetPos = target.GlobalPosition();
        Vector3 toTarget = targetPos - from;
        float targetDist = toTarget.magnitude;
        for (int i = 0; i < Clouds.Count; i++)
        {
            Cloud cloud = Clouds[i];
            if (cloud.Hq != target.NetworkHQ || cloud.Hq == threat.NetworkHQ) continue;
            if (!BaitRules.ScreensCloud(cloud.At - from, toTarget)) continue;
            float jamDelta = BaitRules.NotchJamDelta(targetDist, BaitRules.ChaffMaxSeekerRange, toTarget, targetPos - cloud.At);
            if (jamDelta <= 0.02f) continue;
            Unit source = cloud.Source != null && cloud.Source.Missile != null && !cloud.Source.Missile.disabled ? cloud.Source.Missile : null;
            threat.Jam(new Unit.JamEventArgs { jammingUnit = source, jamAmount = jamDelta });
            if (jamDelta >= 0.20f && cloud.Source != null)
            {
                cloud.Source.Blinded++;
                MaldxNet.Send(MaldxNet.Chaffed, cloud.Source.Missile, cloud.Source.Launcher, target.persistentID.Id, cloud.Source.Blinded,
                    (byte)cloud.Source.Mode, (byte)cloud.Source.ChaffLeft, (byte)cloud.Source.ChutesLeft);
            }
            return;
        }
    }

    private static bool TryCapture(Missile threat, Missile decoy)
    {
        if (threat.TryGetComponent(out SARHSeeker seeker))
        {
            if (GameRefs.AircraftRefs.SarhSeekerTargetTransformRef == null) return false;
            GameRefs.AircraftRefs.SarhSeekerTargetTransformRef(seeker) = decoy.transform;
        }
        SeekerCapture.Retarget(threat, decoy);
        return true;
    }

    private static readonly Action<Unit> OnBaitDisabled = OnMissileDisabled;

    public static void Launched(Missile missile, Unit launcher, BaitDrfmMode mode = BaitDrfmMode.Fighter, int chaffLeft = BaitRules.ChaffBursts, int chutesLeft = BaitRules.ChuteCapacity)
    {
        if (missile == null || !missile.IsServer || FindBait(missile) != null) return;
        var bait = new Bait { Missile = missile, Launcher = launcher, Mode = mode, ChaffLeft = chaffLeft, ChutesLeft = chutesLeft };
        Baits.Add(bait);
        missile.onDisableUnit += OnBaitDisabled;
        if (IsPlayer(launcher))
            MaldxNet.Send(MaldxNet.Airborne, missile, launcher, 0u, 0, (byte)mode, (byte)chaffLeft, (byte)chutesLeft);
    }

    private static void OnMissileDisabled(Unit unit)
    {
        if (unit != null) unit.onDisableUnit -= OnBaitDisabled;
        for (int i = Baits.Count - 1; i >= 0; i--)
        {
            if (!ReferenceEquals(Baits[i].Missile, unit)) continue;
            Down(Baits[i]);
            return;
        }
    }

    private static void Down(Bait bait)
    {
        if (!Baits.Remove(bait)) return;
        if (IsPlayer(bait.Launcher))
            MaldxNet.Send(MaldxNet.Down, bait.Missile, bait.Launcher, 0u, bait.Drawn, (byte)bait.Mode, (byte)bait.ChaffLeft, (byte)bait.ChutesLeft);
    }

    private static bool IsPlayer(Unit unit) => unit != null && unit is Aircraft a && a.Player != null;

    private void Update()
    {
        if (!MissionProfile.AllowsModule("vanguard")) return;
        float now = Time.timeSinceLevelLoad;
        if (!GameAccess.IsServer())
        {
            // Some AI and short-lived visual sources never send a player Down event.
            ClientModes.Prune(now, static id => UnitRegistry.TryGetUnit(new PersistentID { Id = id }, out Unit unit) &&
                unit != null && !unit.disabled);
            return;
        }
        bool anyDecoys = Baits.Count > 0 || BaitChuteRegistry.Live.Count > 0;
        if ((anyDecoys || Clouds.Count > 0 || nextRollAt.Count > 0) && now >= nextScreen)
        {
            nextScreen = now + BaitRules.ChaffInterval;
            Defend(now);
        }
        if (now < nextScan) return;
        nextScan = now + BaitRules.ScanInterval;
        if (anyDecoys) Scan(now);
        Refresh(now);
    }

    private void Scan(float now)
    {
        // 1) Immediate shooter exposure whenever hostile SAM/SHORAD/fighter fires at a Bait or BaitChute!
        List<Missile> activeMissiles = ThreatScan.ActiveMissiles();
        for (int i = 0; i < activeMissiles.Count; i++)
        {
            Missile shot = activeMissiles[i];
            if (shot == null || shot.disabled || shot.owner == null || shot.owner.disabled || shot.owner.NetworkHQ == null) continue;
            if (!UnitRegistry.TryGetUnit(shot.targetID, out Unit targeted) || targeted is not Missile decoy || decoy.NetworkHQ == null) continue;
            if (decoy.NetworkHQ == shot.owner.NetworkHQ) continue;
            VanguardRole role = decoy.definition != null ? VanguardKeys.RoleOf(decoy.definition.jsonKey) : VanguardRole.None;
            if (role != VanguardRole.Decoy && role != VanguardRole.BaitChute) continue;
            ExposeShooter(decoy.NetworkHQ, decoy, decoy.owner, shot.owner, now);
        }

        // 2) Active radar lock-on shooter expose + 2-decoy cross-fix triangulation (>= 20 deg baseline).
        CollectEmitters();
        foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
        {
            if (hq == null) continue;
            for (int i = 0; i < emitters.Count; i++)
            {
                Radar radar = emitters[i];
                Unit site = radar.GetAttachedUnit();
                if (site == null || site.NetworkHQ == hq || radar.IsJammed()) continue;
                ScanEmitterAgainstDecoys(radar, site, hq, now);
            }
        }
    }

    private void ScanEmitterAgainstDecoys(Radar radar, Unit site, FactionHQ hq, float now)
    {
        Transform scan = radar.GetScanPoint();
        if (scan == null) scan = site.transform;
        GlobalPosition from = scan.GlobalPosition();
        float range = radar.GetRadarRange();
        float rangeSq = range * range;

        for (int i = 0; i < Baits.Count; i++)
            CheckObserver(radar, site, hq, scan, from, rangeSq, Baits[i].Missile, Baits[i].Launcher, now);

        IReadOnlyList<BaitChuteRegistry.Entry> chutes = BaitChuteRegistry.Live;
        for (int i = 0; i < chutes.Count; i++)
            CheckObserver(radar, site, hq, scan, from, rangeSq, chutes[i].Missile, chutes[i].Launcher, now);
    }

    private void CheckObserver(Radar radar, Unit site, FactionHQ hq, Transform scan, GlobalPosition from, float rangeSq, Missile decoy, Unit launcher, float now)
    {
        if (decoy == null || decoy.disabled || decoy.NetworkHQ != hq) return;
        GlobalPosition at = decoy.GlobalPosition();
        Vector3 to = at - from;
        if (to.sqrMagnitude > rangeSq) return;
        if (!MaldxRules.AboveHorizon(from.y, at.y, new Vector2(to.x, to.z).magnitude)) return;
        if (Physics.Linecast(scan.position, decoy.transform.position, (int)PhysicsLayers.StaticsMask)) return;

        BaitExposureLedger ledger = LedgerFor(hq);
        bool exposed = radar.CheckIsTarget(decoy)
            ? ledger.RecordShooter(site.persistentID.Id, now)
            : ledger.RecordObservation(site.persistentID.Id, decoy.persistentID.Id, to, now);
        if (!exposed) return;

        hq.RpcUpdateTrackingInfo(site.persistentID);
        Plugin.Logger?.LogInfo("[Vanguard] BAIT exposed shooter/cross-fix " + site.definition.unitName + " to " + (hq.faction != null ? hq.faction.factionName : null));
        MaldxNet.Send(MaldxNet.Exposed, decoy, launcher, site.persistentID.Id, ledger.ExposedCount(now),
            (byte)ModeOf(decoy), 0, 0);
    }

    private void ExposeShooter(FactionHQ hq, Missile decoy, Unit launcher, Unit shooter, float now)
    {
        BaitExposureLedger ledger = LedgerFor(hq);
        if (!ledger.RecordShooter(shooter.persistentID.Id, now)) return;
        hq.RpcUpdateTrackingInfo(shooter.persistentID);
        MaldxNet.Send(MaldxNet.Exposed, decoy, launcher, shooter.persistentID.Id, ledger.ExposedCount(now),
            (byte)ModeOf(decoy), 0, 0);
    }

    private static BaitExposureLedger LedgerFor(FactionHQ hq)
    {
        if (!Ledgers.TryGetValue(hq, out BaitExposureLedger ledger))
            Ledgers[hq] = ledger = new BaitExposureLedger();
        return ledger;
    }

    private void CollectEmitters()
    {
        emitters.Clear();
        unique.Clear();
        foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
        {
            List<Radar> shared = GameAccess.GetHqRadars(hq);
            if (shared != null)
                for (int i = 0; i < shared.Count; i++) AddEmitter(shared[i]);
        }
        List<Unit> units = UnitRegistry.allUnits;
        for (int i = 0; i < units.Count; i++)
        {
            Unit unit = units[i];
            if (unit != null && !unit.disabled && !(unit is Aircraft) && !(unit is Missile)) AddEmitter(unit.radar as Radar);
        }
    }

    private void AddEmitter(Radar radar)
    {
        if (radar == null || !radar.activated || !radar.IsOperational() || radar.GetRadarRange() <= 0f) return;
        Unit site = radar.GetAttachedUnit();
        if (site == null || site.disabled || site is Aircraft || site is Missile || site.NetworkHQ == null) return;
        if (unique.Add(radar)) emitters.Add(radar);
    }

    private void Refresh(float now)
    {
        if (Ledgers.Count == 0) return;
        foreach (KeyValuePair<FactionHQ, BaitExposureLedger> pair in Ledgers)
        {
            if (pair.Key == null) continue;
            pair.Value.Live(now, live);
            for (int i = 0; i < live.Count; i++)
            {
                if (!UnitRegistry.TryGetUnit(new PersistentID { Id = live[i] }, out Unit site) || site == null || site.disabled)
                {
                    pair.Value.Forget(live[i]);
                    continue;
                }
                pair.Key.RpcUpdateTrackingInfo(site.persistentID);
            }
        }
    }
}

// Legacy compatibility shell kept compiling until Phase 3 removes MaldjService from AircraftModule/VanguardStores.
internal sealed class MaldjService : MonoBehaviour, ISceneService
{
    internal static void Configure(WeaponInfo info)
    {
        _ = info;
    }

    public void ResetForScene() { }

    public static void Jam(Unit target, Unit source)
    {
        _ = target;
        _ = source;
    }

    public static void Discharge(Unit target, Unit source)
    {
        _ = target;
        _ = source;
    }
}

/// <summary>
/// One burning ALE-X cartridge behind the aircraft: draws heat seekers and blinds radar missiles on the host, and shows its
/// light and the SCREEN ACTIVE countdown.
/// </summary>
internal sealed class AlexScreen : MonoBehaviour
{
    private const string Channel = "vg.alex";
    private readonly List<Missile> inbound = new List<Missile>();
    private Missile cartridge;
    private IRSource heat;
    private Light light;
    private HudLineHandle line;
    private float nextScan;

    internal static void Attach(Missile missile)
    {
        if (missile.definition.jsonKey != VanguardKeys.AleX || missile.GetComponent<AlexScreen>() != null) return;
        var screen = missile.gameObject.AddComponent<AlexScreen>();
        screen.cartridge = missile;
        screen.heat = new IRSource(missile.transform, 1f, flare: true);
        Transform oldVisual = missile.transform.Find("VanguardVisual");
        if (oldVisual != null) oldVisual.gameObject.SetActive(false);
        missile.SetTangible(false);
        missile.SetThrottle(0f);
        if (!GameManager.IsHeadless) screen.light = AlexFlareVisuals.Ignite(missile.transform);
    }

    private void FixedUpdate()
    {
        if (cartridge == null || cartridge.disabled || !cartridge.IsServer) return;
        float age = cartridge.timeSinceSpawn;
        if (age >= AlexScreenProfile.Lifetime)
        {
            VanguardFlight.RemoveQuietly(cartridge);
            return;
        }
        if (cartridge.rb != null)
        {
            var settle = new Vector3(0f, cartridge.radarAlt < 1f ? 3f : -7f, 0f);
            cartridge.rb.linearVelocity = Vector3.Lerp(cartridge.rb.linearVelocity, settle, 1f - Mathf.Exp(-Time.fixedDeltaTime * 2.8f));
            cartridge.rb.angularVelocity = Vector3.zero;
        }
        if (age < nextScan) return;
        nextScan = age + AlexScreenProfile.EffectInterval;
        Screen(age);
    }

    private void Screen(float age)
    {
        Unit carrier = cartridge.owner;
        if (carrier == null || carrier.disabled || cartridge.NetworkHQ == null) return;
        ThreatScan.Inbound(carrier, inbound);
        foreach (Missile threat in inbound)
        {
            if (threat.NetworkHQ == null || threat.NetworkHQ == cartridge.NetworkHQ) continue;
            float distance = FastMath.Distance(threat.GlobalPosition(), cartridge.GlobalPosition());
            string seeker = threat.GetSeekerType();
            if (!AlexScreenProfile.Covers(seeker, distance, age) ||
                Physics.Linecast(threat.transform.position, cartridge.transform.position, PhysicsLayers.StaticsMask)) continue;
            if (seeker == "IR" && threat.TryGetComponent(out IRSeeker ir))
            {
                ir.LoseLock();
                ir.targetUnit = null;
                ir.IRTarget = heat;
            }
            else if (SeductionRule.IsRadarSeeker(seeker)) SeekerCapture.Blind(threat, cartridge);
        }
    }

    private void Update()
    {
        if (cartridge == null || cartridge.disabled)
        {
            if (light != null) light.gameObject.SetActive(false);
            DropLine();
            enabled = false;
            return;
        }
        float left = Mathf.Max(0f, AlexScreenProfile.Lifetime - cartridge.timeSinceSpawn);
        if (light != null)
        {
            light.intensity = 4f * Mathf.Clamp01(left);
            bool burning = left > 0f;
            if (light.gameObject.activeSelf != burning) light.gameObject.SetActive(burning);
        }
        if (left <= 0f || !GameManager.GetLocalAircraft(out Aircraft local) || local == null || cartridge.owner != local)
        {
            DropLine();
            return;
        }
        if (line == null)
        {
            if (!HudBus.Bound) return;
            VanguardHudFeeds.DeclareChannel(Channel, "ALE-X");
            line = VanguardHudFeeds.Acquire(Channel, Channel, cartridge.persistentID.Id.ToString());
        }
        line?.Set(HudTone.Info, "SCREEN ACTIVE", Mathf.CeilToInt(left) + " s LEFT", left / AlexScreenProfile.Lifetime);
    }

    private void OnDisable() => DropLine();

    private void DropLine()
    {
        line?.Release();
        line = null;
    }
}

/// <summary>
/// One mounted ALE-X flare and ECM pod as the countermeasure menu sees it: counts its cells, ejects a cartridge from the
/// rail, opens the pod door and rearms.
/// </summary>
internal sealed class AlexCountermeasure : Countermeasure, ICountermeasureCapacity
{
    private readonly List<MountedMissile> cells = new List<MountedMissile>();
    private Hardpoint mount;
    private bool rearmPending;
    private AlexPodRig door;

    public int MaxAmmo { get; private set; }

    internal void AddCell(MountedMissile cell, Aircraft carrier, Hardpoint hardpoint)
    {
        if (!cells.Contains(cell)) cells.Add(cell);
        if (aircraft != null) return;
        mount = hardpoint;
        if (mount.part != null) mount.part.OnDetach += OnDetached;
        displayName = AlexScreenProfile.DisplayName;
        displayImage = cell.info != null ? cell.info.weaponIcon : null;
        ammo = MaxAmmo = GetComponentsInChildren<MountedMissile>(true).Length;
        door = AlexPodRig.Attach(transform);
        AlexService.Add(carrier, this);
        AttachToUnit(carrier);
    }

    public override List<string> GetThreatTypes() =>
        threatTypes ??= new List<string> { "IR", "ARH", "SARH" };

    public override void Fire() => AlexService.Fire(aircraft);

    public override void UpdateHUD()
    {
        CombatHUD hud = SceneSingleton<CombatHUD>.i;
        if (hud != null && aircraft != null && hud.aircraft == aircraft &&
            AircraftReadout.ActiveCountermeasure(aircraft) is AlexCountermeasure)
            hud.DisplayCountermeasures(displayName, displayImage, AlexService.TotalAmmo(aircraft));
    }

    internal int ReadyCell()
    {
        for (int i = 0; i < cells.Count; i++)
            if (cells[i] != null && cells[i].ammo > 0 && cells[i].IsAttached()) return i;
        return -1;
    }

    internal bool Eject(int slot)
    {
        if (slot < 0 || slot >= cells.Count) return false;
        MountedMissile cell = cells[slot];
        if (cell == null || cell.ammo <= 0 || !cell.IsAttached()) return false;
        cell.railVector = cell.railDirection switch
        {
            MountedMissile.RailDirection.Forward => Vector3.forward,
            MountedMissile.RailDirection.Backward => Vector3.back,
            MountedMissile.RailDirection.Up => Vector3.up,
            MountedMissile.RailDirection.Left => Vector3.left,
            MountedMissile.RailDirection.Right => Vector3.right,
            _ => Vector3.down,
        };
        cell.RemoveFromHardpoint();
        cell.fired = true;
        cell.ammo = 0;
        Count();
        if (mount.bayDoors != null) mount.SpringOpenBayDoors();
        if (door != null) door.Open();
        Release(cell).Forget();
        return true;
    }

    private async UniTask Release(MountedMissile cell)
    {
        await cell.RailLaunch(aircraft, null);
        if (this != null && aircraft != null && rearmPending) Rearm(aircraft, null);
    }

    public override void Rearm(Aircraft carrier, Unit rearmer)
    {
        rearmPending = false;
        foreach (MountedMissile cell in cells)
        {
            if (cell == null || cell.ammo > 0 || !cell.IsAttached()) continue;
            if (cell.gameObject.activeSelf) rearmPending = true;
            else cell.Rearm(1, null);
        }
        Count();
        Refresh();
    }

    private void Count()
    {
        ammo = 0;
        foreach (MountedMissile cell in cells)
            if (cell != null) ammo += cell.ammo;
    }

    internal void Refresh()
    {
        if (aircraft != null && GameManager.IsLocalAircraft(aircraft) &&
            AircraftReadout.ActiveCountermeasure(aircraft) is AlexCountermeasure)
            aircraft.countermeasureManager.UpdateHUD();
    }

    // OnDetach also fires when a part further up breaks; only the mount part's own break drops the pod.
    private void OnDetached(UnitPart part)
    {
        if (part.attachInfo.Broken) Destroy(this);
    }

    public override void OnDestroy()
    {
        if (mount != null && mount.part != null) mount.part.OnDetach -= OnDetached;
        if (aircraft != null) AlexService.Remove(aircraft, this);
        base.OnDestroy();
    }
}

/// <summary>
/// Decides on the host which ALE-X pod of an aircraft ejects the next cartridge, one per key press and never while the last
/// still burns, and repeats the ejection on clients.
/// </summary>
internal static class AlexService
{
    private sealed class Rack
    {
        public readonly List<AlexCountermeasure> Pods = new List<AlexCountermeasure>();
        public float ReadyAt;
        public float LastTrigger = float.NegativeInfinity;
    }

    private static readonly Dictionary<Aircraft, Rack> Racks = new Dictionary<Aircraft, Rack>();

    internal static void Reset() => Racks.Clear();

    internal static void Add(Aircraft aircraft, AlexCountermeasure pod)
    {
        if (!Racks.TryGetValue(aircraft, out Rack rack)) Racks[aircraft] = rack = new Rack();
        rack.Pods.Add(pod);
    }

    internal static void Remove(Aircraft aircraft, AlexCountermeasure pod)
    {
        if (!Racks.TryGetValue(aircraft, out Rack rack)) return;
        rack.Pods.Remove(pod);
        if (rack.Pods.Count == 0) Racks.Remove(aircraft);
    }

    internal static int TotalAmmo(Aircraft aircraft)
    {
        if (aircraft == null || !Racks.TryGetValue(aircraft, out Rack rack)) return 0;
        int count = 0;
        foreach (AlexCountermeasure pod in rack.Pods)
            if (pod != null) count += pod.ammo;
        return count;
    }

    internal static void Fire(Aircraft aircraft)
    {
        if (aircraft == null || aircraft.disabled || !aircraft.IsServer || !Racks.TryGetValue(aircraft, out Rack rack)) return;
        float now = Time.timeSinceLevelLoad;
        bool fresh = now - rack.LastTrigger > AlexScreenProfile.TriggerGap;
        rack.LastTrigger = now;
        if (!fresh || now < rack.ReadyAt) return;
        for (int i = 0; i < rack.Pods.Count; i++)
        {
            AlexCountermeasure pod = rack.Pods[i];
            if (pod == null) continue;
            int slot = pod.ReadyCell();
            if (slot < 0 || !pod.Eject(slot)) continue;
            rack.ReadyAt = now + AlexScreenProfile.Lifetime;
            pod.Refresh();
            AlexNet.Publish(aircraft, (byte)i, (byte)slot);
            return;
        }
    }

    internal static void Mirror(Aircraft aircraft, int podIndex, int slot)
    {
        if (aircraft == null || aircraft.IsServer || !Racks.TryGetValue(aircraft, out Rack rack) || podIndex >= rack.Pods.Count) return;
        AlexCountermeasure pod = rack.Pods[podIndex];
        if (pod != null && pod.Eject(slot)) pod.Refresh();
    }
}
