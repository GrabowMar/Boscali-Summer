using System;
using System.Collections.Generic;
using NuclearOption.Jobs;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Features.Theater.Domain;

namespace BoscaliSummer.Features.Theater.Runtime;

/// <summary>
/// Server-side low-cost driving for ground vehicles far from every player. A gliding vehicle leaves the
/// 60 Hz vehicle jobs and its contacts with the ground; a few times a second it asks its pathfinder for the
/// next steer point and gets the velocity that carries it there along the surface. The body stays dynamic, so
/// gunners and seekers still read its real velocity, network sync runs as before, shots (line casts) still hit,
/// and vehicles still push each other apart.
/// </summary>
internal static class GroundGlide
{
    private const float ParkAfterS = 2f;
    private const float AvoidSeconds = 2f;
    private const float AvoidRadians = 1.2f;
    private const float StuckS = 6f;
    private const float FreeAfterM = 30f;
    private const float WadeDepthM = 1.5f;
    private const float OtherLevelM = 8f;
    private const float RoadPointM = 20f; // the game's own radius for a road point that is reached
    private const int MaxStepsPerFixedTick = 16;

    // Vehicle jobs never write a negative stationaryTime, so it marks a glider inside the job struct itself:
    // the per-step loops can skip gliders without a lookup.
    private const float GlideMark = -1f;

    private sealed class Glider
    {
        public GroundVehicle Vehicle;
        public RigidbodyInterpolation Interpolation;
        public LayerMask ExcludeLayers;
        public GlobalPosition From;
        public float NextAt;
        public float LastAt;
        public float Speed;
        public float IdleSince;
        public float AvoidUntil;
        public int AvoidSide;
        /// <summary>When and where something first stood in its way, for water the last wet place; 0 = it is past that.</summary>
        public float BlockedSince;
        public GlobalPosition BlockedAt;
        public bool Through;
        public bool Paved;
    }

    private static readonly List<Glider> gliders = new List<Glider>(512);
    private static readonly Stack<Glider> pool = new Stack<Glider>(256);
    private static int stepCursor;

    internal static int Count => gliders.Count;

    internal static bool IsGliding(in GroundVehicleFields fields) => fields.stationaryTime < 0f;

    internal static bool IsGliding(GroundVehicle gv) =>
        gv != null && gv.JobFields.IsCreated && IsGliding(in gv.JobFields.Ref());

    /// <summary>Called for every live vehicle by the 4 Hz unit scan.</summary>
    internal static void TryEnter(GroundVehicle gv, float now)
    {
        if (!gv.JobFields.IsCreated || !gv.enabled || gv.pathfinder == null) return;
        ref GroundVehicleFields f = ref gv.JobFields.Ref();
        if (!f.monoBehaviourEnabled || IsGliding(in f) || !f.mobile || f.disabled) return;
        // No ground under it and yet at rest: wedged in a ditch or half under a road. Gliding lifts it out.
        bool wedged = !f.sampleGroundResult.didHit && f.velocity.sqrMagnitude < 0.1f;
        if (!wedged && (!f.sampleGroundResult.didHit || f.sampleGroundResult.hasHitRB || gv.radarAlt > 1f)) return;
        // Nothing to drive to: let it settle and sleep.
        if (!f.steeringInfoNullable.HasValue && Mathf.Abs(gv.speed) < 1f) return;
        if (gv.IsSlung() || UnitLobotomyRuntime.IsPossessedFast(gv.persistentID)) return;
        Rigidbody rb = gv.rb;
        if (rb == null || rb.isKinematic || gv.transform.up.y < 0.7f) return;
        GlobalPosition pos = gv.GlobalPosition();
        float enterM = UnitLobotomyRuntime.GroundFarLodMeters * GroundGlidePolicy.EnterFraction;
        if (UnitLobotomyRuntime.MinDistanceSqToPlayer(pos) < enterM * enterM)
            return;

        Glider g = pool.Count > 0 ? pool.Pop() : new Glider();
        g.Vehicle = gv;
        g.Interpolation = rb.interpolation;
        g.ExcludeLayers = rb.excludeLayers;
        g.From = pos;
        g.LastAt = now;
        // Spread first updates over one interval so a whole column does not land on one frame.
        g.NextAt = now + (gv.GetInstanceID() & 15) * (GroundGlidePolicy.NearIntervalS / 16f);
        g.Speed = Mathf.Max(0f, gv.speed);
        g.IdleSince = now;
        g.AvoidUntil = 0f;
        g.AvoidSide = 0;
        g.BlockedSince = 0f;
        g.Through = false;
        g.Paved = f.sampleGroundResult.onPaved;
        gliders.Add(g);

        rb.useGravity = false;
        rb.excludeLayers = ~PhysicsLayers.DefaultMask;
        rb.interpolation = RigidbodyInterpolation.None;
        f.monoBehaviourEnabled = false;
        f.stationaryTime = GlideMark;
        f.stationary = false;
    }

    internal static void Tick(float now, float fixedDt = 0.02f)
    {
        int count = gliders.Count;
        if (count == 0) { stepCursor = 0; return; }
        int stepped = 0;
        int checkedCount = 0;
        if (stepCursor >= count) stepCursor = count - 1;
        while (checkedCount < count && stepped < MaxStepsPerFixedTick && gliders.Count > 0)
        {
            if (stepCursor < 0 || stepCursor >= gliders.Count) stepCursor = gliders.Count - 1;
            int idx = stepCursor--;
            checkedCount++;
            Glider g = gliders[idx];
            if (now < g.NextAt) continue;
            stepped++;
            bool keep;
            try { keep = Step(g, now, fixedDt); }
            catch (Exception ex)
            {
                ModLog.WarnOnce("GroundGlide.Step", ex);
                Restore(g);
                keep = false;
            }
            if (!keep) RemoveAt(idx);
        }
    }

    internal static void Release(GroundVehicle gv)
    {
        for (int i = gliders.Count - 1; i >= 0; i--)
        {
            if (!ReferenceEquals(gliders[i].Vehicle, gv)) continue;
            Restore(gliders[i]);
            RemoveAt(i);
            return;
        }
    }

    internal static void ReleaseAll()
    {
        for (int i = gliders.Count - 1; i >= 0; i--)
        {
            Restore(gliders[i]);
            RemoveAt(i);
        }
        stepCursor = 0;
    }

    private static void RemoveAt(int index)
    {
        Glider g = gliders[index];
        int last = gliders.Count - 1;
        gliders[index] = gliders[last];
        gliders.RemoveAt(last);
        g.Vehicle = null;
        if (pool.Count < 512) pool.Push(g);
    }

    private static bool Step(Glider g, float now, float fixedDt)
    {
        GroundVehicle gv = g.Vehicle;
        if (gv == null || !gv.JobFields.IsCreated) return false;
        ref GroundVehicleFields f = ref gv.JobFields.Ref();
        if (!IsGliding(in f) || gv.disabled || UnitLobotomyRuntime.IsPossessedFast(gv.persistentID) ||
            !gv.enabled || gv.IsSlung())
        {
            Restore(g);
            return false;
        }
        Rigidbody rb = gv.rb;
        if (rb == null || rb.isKinematic)
        {
            Restore(g);
            return false;
        }
        GlobalPosition pos = gv.GlobalPosition();
        float exitM = UnitLobotomyRuntime.GroundFarLodMeters * GroundGlidePolicy.ExitFraction;
        float playerDistSq = UnitLobotomyRuntime.MinDistanceSqToPlayer(pos);
        if (playerDistSq < exitM * exitM)
        {
            Restore(g);
            return false;
        }

        float dt = Mathf.Clamp(now - g.LastAt, 0f, 1f);
        float moved = Mathf.Abs(pos.x - g.From.x) + Mathf.Abs(pos.z - g.From.z);
        bool held = g.Speed * dt > 0.6f && moved < g.Speed * dt * 0.3f;
        float interval = GroundGlidePolicy.SafeStepInterval(
            GroundGlidePolicy.IntervalSeconds(Mathf.Sqrt(playerDistSq)), fixedDt);
        g.LastAt = now;
        g.From = pos;
        // Counted from this glider's own slot, not from this frame: gliders stepped on one tick stay staggered.
        g.NextAt = now + interval - Mathf.Repeat(now - g.NextAt, interval);

        if (g.BlockedSince > 0f && FastMath.OutOfRange(pos, g.BlockedAt, FreeAfterM)) g.BlockedSince = 0f;
        // Nobody is near enough to see it: what it cannot get round, it drives through.
        bool through = g.BlockedSince > 0f && now - g.BlockedSince > StuckS;
        if (g.Through != through) rb.excludeLayers = through ? ~0 : ~PhysicsLayers.DefaultMask;
        g.Through = through;

        Vector3 here = rb.position;
        Vector3 forward = gv.transform.forward;
        float flat = Mathf.Sqrt(forward.x * forward.x + forward.z * forward.z);
        float headingX = flat > 0.01f ? forward.x / flat : 0f;
        float headingZ = flat > 0.01f ? forward.z / flat : 1f;

        // A mission's formation keeps to its own pace; battle groups lower it again while steering.
        f.speedLimit = gv.TryGetUnitGroup(out UnitGroup group) && group.unitGroupType != UnitGroupType.None ? group.unitGroupSpeedLimit : f.topSpeedOnroad;
        SteeringInfo? steer = gv.pathfinder.GetSteerpoint(pos, forward, g.Speed, useLane: true);
        float target = 0f;
        if (steer.HasValue)
        {
            g.IdleSince = now;
            Vector3 to = steer.Value.steerVector;
            float distance = Mathf.Sqrt(to.x * to.x + to.z * to.z);
            if (!through && now < g.AvoidUntil) (to.x, to.z) = GroundGlidePolicy.Rotate(to.x, to.z, AvoidRadians * g.AvoidSide);
            float dot = distance > 0.1f ? (to.x * headingX + to.z * headingZ) / distance : 1f;
            (headingX, headingZ) = GroundGlidePolicy.TurnToward(
                headingX, headingZ, to.x, to.z, GroundGlidePolicy.MaxTurnRadPerS * dt);
            bool lastLeg = gv.pathfinder.nodes.Count == 0 && gv.pathfinder.waypoints.Count == 1;
            target = GroundGlidePolicy.TargetSpeedMps(
                g.Paved ? f.topSpeedOnroad : f.topSpeedOffroad, f.speedLimit,
                steer.Value.nextWaypointAngle, dot, lastLeg ? distance : -1f);
        }
        else
        {
            g.BlockedSince = 0f;
            if (g.Speed < 0.1f && now - g.IdleSince > ParkAfterS)
            {
                Park(g);
                return false;
            }
        }

        g.Speed = GroundGlidePolicy.StepSpeed(g.Speed, target, dt);
        float run = g.Speed * interval;
        Vector3 ahead = new Vector3(here.x + headingX * run, here.y, here.z + headingZ * run);
        // Right under its road point on a bridge, or right above one, it would circle for ever: change over to that level.
        Vector3 toPoint = gv.pathfinder.waypoints.Count > 0 ? gv.pathfinder.waypoints[0] - pos : Vector3.zero;
        bool otherLevel = Mathf.Abs(toPoint.y) > OtherLevelM &&
            toPoint.x * toPoint.x + toPoint.z * toPoint.z < RoadPointM * RoadPointM;
        if (otherLevel) ahead.y += toPoint.y;
        bool clear = TryGround(ahead, out RaycastHit ground) && (through || !held);
        Vector3 surface = ground.point;
        if (clear && WaterManager.IsUnderWater(surface, out float depth) && depth > WadeDepthM)
        {
            // Wedged on a bank or beside a bridge: unseen, it swims.
            // shortcut: one that stops or meets a player half-way sinks, find it a dry way round if rivers cost vehicles.
            clear = through;
            surface.y += depth;
            g.BlockedAt = pos;
        }
        float rideHeight = gv.definition.spawnOffset.y;
        if (clear && !through && !otherLevel && run > 0.5f)
            clear = Mathf.Abs(surface.y + rideHeight - here.y) <= run * GroundGlidePolicy.MaxGrade + 1.5f &&
                (g.Paved || !WallAhead(here, headingX, headingZ, Mathf.Max(8f, run * 2f)));

        if (!clear)
        {
            if (through || g.BlockedSince == 0f)
            {
                g.BlockedSince = now;
                g.BlockedAt = pos;
            }
            // Go round it, trying the other side next time.
            if (now >= g.AvoidUntil)
                g.AvoidSide = g.AvoidSide == 0 ? ((gv.GetInstanceID() & 1) == 0 ? 1 : -1) : -g.AvoidSide;
            g.AvoidUntil = now + AvoidSeconds;
            g.Speed = Mathf.Min(g.Speed, 1f);
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = new Vector3(0f, -GroundGlidePolicy.MaxTurnRadPerS * g.AvoidSide, 0f);
            gv.speed = 0f;
            return true;
        }

        g.Paved = ground.collider != null && GameAssets.i != null && ground.collider.sharedMaterial != GameAssets.i.terrainMaterial;
        rb.linearVelocity = (surface + ground.normal * rideHeight - here) / interval;
        Vector3 along = Vector3.ProjectOnPlane(new Vector3(headingX, 0f, headingZ), ground.normal);
        if (along.sqrMagnitude > 1e-6f)
        {
            (Quaternion.LookRotation(along, ground.normal) * Quaternion.Inverse(rb.rotation))
                .ToAngleAxis(out float degrees, out Vector3 axis);
            if (degrees > 180f) degrees -= 360f;
            rb.angularVelocity = Mathf.Abs(degrees) > 0.05f && float.IsFinite(degrees) &&
                float.IsFinite(axis.x) && float.IsFinite(axis.y) && float.IsFinite(axis.z)
                ? axis * (degrees * Mathf.Deg2Rad / interval)
                : Vector3.zero;
        }
        else
        {
            rb.angularVelocity = Vector3.zero;
        }
        gv.speed = g.Speed;
        gv.radarAlt = 0f;
        if (!g.Paved && GameManager.ShowEffects) gv.ContactDustParticles(ground.point);
        return true;
    }

    /// <summary>Ground under a point: from just above the hull first, so bridges and roofs overhead are missed. The second ray
    /// reaches the bottom of any valley, or a vehicle pushed off a high bridge would hang beside it for ever.</summary>
    private static bool TryGround(Vector3 at, out RaycastHit hit) =>
        Physics.Raycast(at + Vector3.up * 3f, Vector3.down, out hit, 30f, PhysicsLayers.StaticsMask) ||
        Physics.Raycast(at + Vector3.up * 60f, Vector3.down, out hit, 400f, PhysicsLayers.StaticsMask);

    private static bool WallAhead(Vector3 here, float headingX, float headingZ, float meters) =>
        Physics.Raycast(here + Vector3.up * 1.5f, new Vector3(headingX, 0f, headingZ), out RaycastHit hit, meters,
            PhysicsLayers.StaticsMask) && hit.normal.y < 0.5f;

    private static void Restore(Glider g)
    {
        GroundVehicle gv = g.Vehicle;
        if (gv == null || !gv.JobFields.IsCreated) return;
        Rigidbody rb = gv.rb;
        if (rb == null) return;
        rb.useGravity = true;
        rb.excludeLayers = g.ExcludeLayers;
        rb.interpolation = g.Interpolation;

        ref GroundVehicleFields f = ref gv.JobFields.Ref();
        if (!IsGliding(in f)) return;
        f.stationaryTime = 0f;
        f.stationary = false;
        f.monoBehaviourEnabled = gv.enabled;
        f.speed = g.Speed;
        // The jobs sample the ground every sixth step; hand them the current surface so the first steps are not a drop.
        if (!TryGround(rb.position, out RaycastHit ground)) return;
        f.sampleGroundResult.didHit = true;
        f.sampleGroundResult.hasHitRB = false;
        f.sampleGroundResult.hitNormal = ground.normal;
        f.sampleGroundResult.hitPoint = ground.point;
        f.sampleGroundResult.onPaved = g.Paved;
        f.surfacePlane.SetNormalAndPosition(ground.normal, ground.point.ToGlobalPosition().AsVector3());
    }

    /// <summary>Arrived: go straight to the parked, sleeping state instead of settling for five seconds.</summary>
    private static void Park(Glider g)
    {
        Restore(g);
        GroundVehicle gv = g.Vehicle;
        ref GroundVehicleFields f = ref gv.JobFields.Ref();
        gv.rb.linearVelocity = Vector3.zero;
        gv.rb.angularVelocity = Vector3.zero;
        gv.speed = 0f;
        gv.resetStationary = false;
        f.speed = 0f;
        f.inputs = default;
        f.inputs.brake = 1f;
        f.steeringInfoNullable = null;
        f.stationary = true;
        f.stationaryTime = 6f;
        gv.NetworknetworkStationary = true;
    }
}
