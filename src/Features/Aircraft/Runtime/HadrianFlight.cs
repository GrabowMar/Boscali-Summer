using System.Collections.Generic;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Server-authoritative 5-phase flight and parachute drop controller for VG_Hadrian (Q-UGV-4 Fenrir Glide Drop).
/// Release -> Glide (10:1, 24 km) -> Separate (flare + wing-kit jettison + chute deploy at ~120 m AGL)
/// -> Chute (6.5 m/s vertical descent, legs brace) -> Touchdown (0.8 s leg squat, chute cut, spawn VG_Fenrir, remove shell).
/// </summary>
internal sealed class HadrianController
{
    private const float PlanInterval = 0.2f;
    private const float SecondLookRange = 2000f;
    private const float Lookahead = 220f;
    private const float SettleTime = 0.9f;
    private const float MaxSinkSlope = 0.55f;
    private const float MaxClimb = 14f;
    private const float AheadSeconds = 2.5f;
    private const float LiftLimit = 20f;
    private const float ChuteLevelRate = 90f;
    private const float SalvoWindowSeconds = 12f;

    private static readonly Dictionary<Missile, HadrianController> Active = new Dictionary<Missile, HadrianController>();
    private static readonly Dictionary<Unit, SalvoState> Salvos = new Dictionary<Unit, SalvoState>();
    private static int serial;

    internal static bool HoldPosition;

    private struct SalvoState
    {
        public int Count;
        public float LastTime;
    }

    private readonly Missile missile;
    private readonly Unit launcher;
    private readonly GlobalPosition launchPos;
    private readonly Vector3 bearing;
    private readonly GlobalPosition? landingZone;
    private readonly float seed;
    private readonly int dropIndex;
    private readonly Unit target;

    private HadrianPhase phase;
    private GlobalPosition aim, spot, restPos;
    private Vector3 heading, approach, groundPoint, groundNormal = Vector3.up;
    private Quaternion restRot;
    private bool noLz, isShort, locked, dry;
    private float phaseAt, distToDrop, agl = 1000f, aheadAgl = 1000f;
    private float lineDist, lineHeight, releaseSpeed, nextProbe;

    private HadrianController(Missile missile, Unit target, GlobalPosition launchPos, Vector3 bearing, GlobalPosition? landingZone, int dropIndex)
    {
        this.missile = missile;
        this.target = target;
        this.launchPos = launchPos;
        this.bearing = bearing;
        this.landingZone = landingZone;
        this.dropIndex = dropIndex;
        launcher = missile.owner;
        seed = unchecked((uint)missile.GetInstanceID()) % 997 / 997f;
        heading = bearing;
        releaseSpeed = missile.rb != null ? missile.rb.linearVelocity.magnitude : HadrianProfile.GlideSpeed;

        aim = landingZone ?? launchPos + bearing * HadrianProfile.Reach(Mathf.Max(0f, launchPos.y));
        if (!landingZone.HasValue) aim.y = 0f;
        Plan();
        missile.onDisableUnit += OnDisabled;
    }

    internal static bool IsHadrian(Missile missile) =>
        missile != null && missile.definition != null && missile.definition.jsonKey == VanguardKeys.Hadrian;

    internal static bool Init(Missile missile, Unit target, GlobalPosition launchPos, Vector3 bearing, GlobalPosition? landingZone)
    {
        if (!IsHadrian(missile)) return false;
        int index = NextSalvoIndex(missile.owner);
        Active[missile] = new HadrianController(missile, target, launchPos, bearing, landingZone, index);
        return true;
    }

    internal static bool Tick(Missile missile)
    {
        if (!Active.TryGetValue(missile, out HadrianController controller)) return false;
        controller.TickFlight();
        return true;
    }

    internal static bool SlowCheck(Missile missile)
    {
        if (!Active.TryGetValue(missile, out HadrianController controller)) return false;
        controller.RunSlowCheck();
        return true;
    }

    internal static bool OwnsGroundContact(Missile missile) =>
        Active.TryGetValue(missile, out HadrianController c) &&
        c.phase >= HadrianPhase.Separate && c.phase != HadrianPhase.Lost;

    internal static bool TryGetState(Missile missile, out HadrianPhase phase, out float phaseAge,
        out float rangeToDrop, out float agl, out bool isShort, out bool noLz)
    {
        if (missile != null && Active.TryGetValue(missile, out HadrianController c))
        {
            phase = c.phase;
            phaseAge = missile.timeSinceSpawn - c.phaseAt;
            rangeToDrop = c.distToDrop;
            agl = c.agl;
            isShort = c.isShort;
            noLz = c.noLz;
            return true;
        }
        phase = HadrianPhase.Release;
        phaseAge = 0f;
        rangeToDrop = 0f;
        agl = 1000f;
        isShort = false;
        noLz = false;
        return false;
    }

    internal static void Clear()
    {
        Active.Clear();
        Salvos.Clear();
        HoldPosition = false;
    }

    private static int NextSalvoIndex(Unit owner)
    {
        if (owner == null) return 0;
        float now = Time.time;
        if (Salvos.TryGetValue(owner, out SalvoState prev) && now - prev.LastTime <= SalvoWindowSeconds)
        {
            int idx = prev.Count;
            Salvos[owner] = new SalvoState { Count = prev.Count + 1, LastTime = now };
            return idx;
        }
        Salvos[owner] = new SalvoState { Count = 1, LastTime = now };
        return 0;
    }

    private void OnDisabled(Unit unit)
    {
        unit.onDisableUnit -= OnDisabled;
        Active.Remove(missile);
        if (phase != HadrianPhase.Done)
        {
            Plugin.Logger?.LogWarning("[Vanguard] HADRIAN lost in phase " + phase + " at agl " +
                missile.radarAlt.ToString("F0") + " m, speed " + missile.speed.ToString("F0") + " m/s, age " +
                missile.timeSinceSpawn.ToString("F0") + " s");
        }
    }

    private void RunSlowCheck()
    {
        float age = missile.timeSinceSpawn;
        if (!missile.IsTangible() && age > 1.8f) missile.SetTangible(true);
        float minSpeed = phase <= HadrianPhase.Glide ? 18f : 0f;
        float lifetime = phase >= HadrianPhase.Chute ? float.MaxValue : 600f;
        if (age > lifetime || (age > 8f && minSpeed > 0f && missile.speed < minSpeed))
            Detonate();
    }

    private void Plan()
    {
        if (!landingZone.HasValue && target != null && !target.disabled)
        {
            aim = missile.NetworkHQ != null && missile.NetworkHQ.TryGetKnownPosition(target, out GlobalPosition known)
                ? known
                : target.GlobalPosition();
        }
        GlobalPosition pos = missile.GlobalPosition();
        float reach = HadrianProfile.Reach(Mathf.Max(0f, launchPos.y - aim.y));
        float standOff = landingZone.HasValue ? 0f : HadrianProfile.StandOff;
        var centre = new GlobalPosition(HadrianProfile.Centre(launchPos.AsVector3(), aim.AsVector3(), reach, standOff, out bool shortDrop));

        bool found = SearchDropZone(pos, centre, out GlobalPosition chosen, out Vector3 dir);
        if (!found && !noLz && approach != Vector3.zero) return;
        isShort = shortDrop;
        noLz = !found;
        spot = chosen;
        approach = dir;
        UpdateGlideLine(pos);
    }

    private bool SearchDropZone(GlobalPosition from, GlobalPosition centre, out GlobalPosition chosen, out Vector3 dir)
    {
        Vector3 origin = from.ToLocalPosition();
        Vector3 middle = centre.ToLocalPosition();
        Vector3 forward = new Vector3(middle.x - origin.x, 0f, middle.z - origin.z);
        forward = forward.sqrMagnitude > 1f ? forward.normalized : bearing;
        Vector3 right = new Vector3(forward.z, 0f, -forward.x);

        // Apply +/-35 m flanking semicircle pack dispersion for multi-dog salvos.
        Vector2 pack = HadrianProfile.PackOffset(dropIndex, seed);
        Vector3 packMiddle = middle + right * pack.x + forward * pack.y;

        chosen = packMiddle.ToGlobalPosition();
        dir = forward;

        for (int i = 0; i < HadrianProfile.CandidateCount; i++)
        {
            Vector2 offset = HadrianProfile.Candidate(i, seed);
            Vector3 probe = packMiddle + right * offset.x + forward * offset.y;
            if (!TryDropSpot(probe, out Vector3 ground)) continue;
            Vector3 run = new Vector3(ground.x - origin.x, 0f, ground.z - origin.z);
            if (run.sqrMagnitude > 1f) dir = run.normalized;
            chosen = ground.ToGlobalPosition();
            return true;
        }
        return false;
    }

    /// <summary>
    /// Accepts any dry terrain spot with slope &lt;= 35 deg (normal.y &gt;= 0.82), clear of airfields and static obstacles.
    /// Zero flat runway length is needed because Fenrir descends by parachute and lands directly on its 4 legs.
    /// </summary>
    private static bool TryDropSpot(Vector3 desired, out Vector3 ground)
    {
        ground = default;
        if (GameAssets.i == null || GameAssets.i.terrainMaterial == null) return false;
        Vector3 from = new Vector3(desired.x, Datum.LocalSeaY + 1800f, desired.z);
        if (!Physics.Raycast(from, Vector3.down, out RaycastHit hit, 3600f, (int)PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
            return false;
        if (hit.collider == null || hit.collider.sharedMaterial != GameAssets.i.terrainMaterial) return false;
        if (hit.collider.name == "surface" || hit.point.y <= Datum.LocalSeaY + 0.5f) return false;
        if (!HadrianProfile.SlopeAccepted(hit.normal.y)) return false;
        if (GroundPlacement.ObstructsAirfield(hit.point, 12f)) return false;
        // Verify compact 1.5 x 1.5 x 2.3 m vertical landing clearance above the touch spot.
        Vector3 clearCenter = hit.point + Vector3.up * 1.35f;
        if (Physics.CheckBox(clearCenter, new Vector3(0.75f, 0.75f, 1.15f), Quaternion.identity,
            (int)PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
            return false;
        ground = hit.point;
        return true;
    }

    private static bool ProbeGround(Vector3 at, out Vector3 point, out Vector3 normal)
    {
        if (Physics.Raycast(at + Vector3.up * 5f, Vector3.down, out RaycastHit hit, 3000f, (int)PhysicsLayers.StaticsMask) &&
            hit.point.y > Datum.LocalSeaY + 0.2f)
        {
            point = hit.point;
            normal = hit.normal;
            return true;
        }
        point = new Vector3(at.x, Datum.LocalSeaY, at.z);
        normal = Vector3.up;
        return false;
    }

    private float FlatDist(GlobalPosition pos)
    {
        Vector3 to = spot - pos;
        return new Vector2(to.x, to.z).magnitude;
    }

    private float Along(GlobalPosition pos)
    {
        Vector3 to = spot - pos;
        return to.x * approach.x + to.z * approach.z;
    }

    private void UpdateGlideLine(GlobalPosition pos)
    {
        lineDist = Mathf.Max(Along(pos), HadrianProfile.SeparateRange + 1f);
        lineHeight = pos.y - spot.y;
    }

    private float GlidePathHeight(float dist)
    {
        float denom = Mathf.Max(1f, lineDist - HadrianProfile.SeparateRange);
        float slope = HadrianProfile.SeparateHeight + (lineHeight - HadrianProfile.SeparateHeight) *
            (Mathf.Min(dist, lineDist) - HadrianProfile.SeparateRange) / denom;
        return HadrianProfile.PathHeight(phase, dist, slope);
    }

    private static void Push(Rigidbody rb, Vector3 accel)
    {
        if (rb.useGravity) accel -= Physics.gravity;
        rb.AddForce(accel, ForceMode.Acceleration);
    }

    private void TickFlight()
    {
        Rigidbody rb = missile.rb;
        if (rb == null) return;
        float age = missile.timeSinceSpawn;
        float dt = Time.fixedDeltaTime;
        Vector3 here = missile.transform.position;
        GlobalPosition pos = here.ToGlobalPosition();
        missile.SetThrottle(0f);

        if (!locked && phase == HadrianPhase.Glide && FlatDist(pos) <= SecondLookRange)
        {
            locked = true;
            Plan();
        }
        distToDrop = FlatDist(pos);

        if (phase < HadrianPhase.Touchdown && (phase >= HadrianPhase.Separate || age >= nextProbe))
        {
            nextProbe = age + PlanInterval;
            dry = ProbeGround(here, out groundPoint, out groundNormal);
            agl = here.y - groundPoint.y;
            ProbeGround(here + heading * (rb.linearVelocity.magnitude * AheadSeconds) + Vector3.up * 600f, out Vector3 ahead, out _);
            aheadAgl = here.y - ahead.y;
        }

        float flatSpeed = new Vector2(rb.linearVelocity.x, rb.linearVelocity.z).magnitude;
        HadrianPhase next = HadrianProfile.Next(phase, age, distToDrop, agl, flatSpeed, age - phaseAt, !noLz);

        // Low-altitude release edge case: if already on dry ground during Separate, proceed straight to Touchdown.
        if (phase == HadrianPhase.Separate && next == HadrianPhase.Separate && dry && agl <= HadrianProfile.RestHeight + HadrianProfile.TouchSlack)
            next = HadrianPhase.Touchdown;
        if (next == HadrianPhase.Touchdown && !dry)
            next = HadrianPhase.Lost;

        if (next != phase)
        {
            Enter(next, here);
            if (missile.disabled) return;
        }

        switch (phase)
        {
            case HadrianPhase.Release:
                missile.SetAimpoint(pos + heading * 400f, Vector3.zero);
                break;
            case HadrianPhase.Glide:
            case HadrianPhase.Separate:
                FlyGlideOrFlare(rb, pos, dt, age - phaseAt);
                break;
            case HadrianPhase.Chute:
                FlyChute(rb, here, pos, dt);
                break;
            case HadrianPhase.Touchdown:
                PinOnGround(rb);
                break;
        }
    }

    private void Enter(HadrianPhase next, Vector3 here)
    {
        if (next == HadrianPhase.Done)
        {
            // Clear Hadrian's colliders before spawning Fenrir so its initial ground raycast never hits the shell.
            missile.SetTangible(false);
            foreach (Collider col in missile.GetComponentsInChildren<Collider>(true))
                if (col != null) col.enabled = false;
            if (SpawnFenrir())
            {
                phase = HadrianPhase.Done;
                phaseAt = missile.timeSinceSpawn;
                VanguardFlight.RemoveQuietly(missile);
                return;
            }
            next = HadrianPhase.Lost;
        }

        phase = next;
        phaseAt = missile.timeSinceSpawn;
        GlobalPosition pos = here.ToGlobalPosition();
        switch (next)
        {
            case HadrianPhase.Glide:
                UpdateGlideLine(pos);
                break;
            case HadrianPhase.Separate:
                if (!noLz) LandingSmoke.Pop(spot.AsVector3(), 25f);
                break;
            case HadrianPhase.Chute:
                // Disengage missile steering torque once the clip-on wing kit separates and the chute blooms.
                missile.SetTorque(0f, 0f);
                break;
            case HadrianPhase.Touchdown:
                missile.SetTorque(0f, 0f);
                Vector3 along = Vector3.ProjectOnPlane(heading, groundNormal);
                if (along.sqrMagnitude < 1e-4f) along = Vector3.ProjectOnPlane(Vector3.forward, groundNormal);
                along.Normalize();
                restPos = new Vector3(here.x, groundPoint.y + HadrianProfile.RestHeight, here.z).ToGlobalPosition();
                restRot = Quaternion.LookRotation(along, groundNormal);
                break;
            case HadrianPhase.Lost:
                Detonate();
                break;
        }
    }

    private void FlyGlideOrFlare(Rigidbody rb, GlobalPosition pos, float dt, float phaseAge)
    {
        Vector3 toSpot = spot - pos;
        Vector3 flatTo = new Vector3(toSpot.x, 0f, toSpot.z);
        Vector3 want = flatTo.sqrMagnitude > 4f ? flatTo.normalized : heading;
        if (phase == HadrianPhase.Glide && flatTo.sqrMagnitude > Lookahead * Lookahead)
            want = (flatTo - approach * (Along(pos) - Lookahead)).normalized;
        float turn = HadrianProfile.MaxTurnRate * dt;
        heading = Quaternion.Euler(0f, Mathf.Clamp(Vector3.SignedAngle(heading, want, Vector3.up), -turn, turn), 0f) * heading;

        float speed = Mathf.Min(
            HadrianProfile.PhaseSpeed(phase, distToDrop, phaseAge),
            HadrianProfile.SpeedCap(releaseSpeed, launchPos.y - pos.y));

        float height = pos.y - spot.y;
        float path = GlidePathHeight(distToDrop);
        float slope = GlidePathHeight(distToDrop + 1f) - path;
        float floor = HadrianProfile.SeparateHeight;
        path = Mathf.Max(path, height - Mathf.Min(agl, aheadAgl) + floor);
        float climb = Mathf.Clamp((path - height) / SettleTime - slope * speed, -MaxSinkSlope * speed, MaxClimb);
        climb = Mathf.Max(climb, -HadrianProfile.SinkLimit(Mathf.Min(height, agl) - floor));

        Vector3 desiredVel = heading * speed + Vector3.up * climb;
        Vector3 accel = (desiredVel - rb.linearVelocity) / dt;
        float lift = Mathf.Clamp(accel.y, -LiftLimit, LiftLimit);
        accel.y = 0f;
        float maxHoriz = Mathf.Sqrt(Mathf.Max(0f, HadrianProfile.MaxAccel * HadrianProfile.MaxAccel - lift * lift));
        Push(rb, Vector3.ClampMagnitude(accel, maxHoriz) + Vector3.up * lift);

        Vector3 aimDir = phase == HadrianPhase.Separate ? heading : (desiredVel.sqrMagnitude > 1f ? desiredVel.normalized : heading);
        missile.SetAimpoint(pos + aimDir * 400f, Vector3.zero);
    }

    private void FlyChute(Rigidbody rb, Vector3 here, GlobalPosition pos, float dt)
    {
        Vector3 toSpot = spot - pos;
        Vector3 flatTo = new Vector3(toSpot.x, 0f, toSpot.z);
        float flatDist = flatTo.magnitude;
        float horizSpeed = HadrianProfile.PhaseSpeed(HadrianPhase.Chute, flatDist);
        Vector3 horizVel = flatDist > 1.5f ? (flatTo / flatDist) * horizSpeed : Vector3.zero;

        // Smooth vertical braking to 6.5 m/s descent under cruciform tactical parachute.
        float targetSink = agl < 4f ? Mathf.Lerp(2.5f, HadrianProfile.ChuteSinkSpeed, agl / 4f) : HadrianProfile.ChuteSinkSpeed;
        Vector3 desiredVel = horizVel + Vector3.down * targetSink;
        Vector3 accel = Vector3.ClampMagnitude((desiredVel - rb.linearVelocity) / dt, HadrianProfile.MaxAccel);
        Push(rb, accel);

        // Keep Fenrir level and facing into the drop heading with subtle parachute sway.
        float sway = Mathf.Sin(missile.timeSinceSpawn * 2.1f + seed * 6.28f) * 4.5f;
        Quaternion upright = Quaternion.LookRotation(heading, Vector3.up) * Quaternion.Euler(0f, 0f, sway);
        rb.angularVelocity = Vector3.zero;
        rb.MoveRotation(Quaternion.RotateTowards(rb.rotation, upright, ChuteLevelRate * dt));
        _ = here;
    }

    private void PinOnGround(Rigidbody rb)
    {
        Vector3 rest = restPos.ToLocalPosition();
        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;
        rb.MovePosition(rest);
        rb.MoveRotation(restRot);
        Push(rb, Vector3.zero);
    }

    private bool SpawnFenrir()
    {
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner == null) return false;
        VehicleDefinition fenrirDef = FenrirVehicleStore.VehicleDefinition;
        if (fenrirDef == null || fenrirDef.unitPrefab == null)
        {
            if (Encyclopedia.Lookup == null ||
                !Encyclopedia.Lookup.TryGetValue(VanguardKeys.Fenrir, out UnitDefinition found) ||
                found is not VehicleDefinition vd || vd.unitPrefab == null)
                return false;
            fenrirDef = vd;
        }

        Vector3 forward = Vector3.ProjectOnPlane(restRot * Vector3.forward, Vector3.up);
        if (forward.sqrMagnitude < 1e-4f) forward = heading;
        forward.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, forward);

        Vector3 baseGround = restPos.ToLocalPosition();
        Vector3 spawnNormal = groundNormal.sqrMagnitude > 1e-4f ? groundNormal.normalized : Vector3.up;
        if (!TryResolveSpawnGround(baseGround, forward, right, fenrirDef.spawnOffset.y, out Vector3 spawnPoint, out Vector3 resolvedNormal))
            spawnPoint = baseGround + spawnNormal * (fenrirDef.spawnOffset.y + 0.08f);
        else
            spawnNormal = resolvedNormal;

        Vector3 along = Vector3.ProjectOnPlane(forward, spawnNormal);
        if (along.sqrMagnitude < 1e-4f) along = Vector3.ProjectOnPlane(Vector3.forward, spawnNormal);
        Quaternion rotation = Quaternion.LookRotation(along.normalized, spawnNormal);

        bool hold = HoldPosition || (launcher is Aircraft aircraft && aircraft != null && aircraft.Player != null);
        GroundVehicle spawned = spawner.SpawnVehicle(
            fenrirDef.unitPrefab,
            spawnPoint.ToGlobalPosition(),
            rotation,
            Vector3.zero,
            missile.NetworkHQ,
            "FENRIR_" + (++serial),
            1f,
            hold,
            null);
        return spawned != null;
    }

    private static bool TryResolveSpawnGround(Vector3 center, Vector3 forward, Vector3 right, float offsetY, out Vector3 spawnPoint, out Vector3 spawnNormal)
    {
        Vector3[] offsets =
        {
            Vector3.zero,
            forward * 2f,
            right * 2f,
            -right * 2f,
            -forward * 2f,
        };
        for (int i = 0; i < offsets.Length; i++)
        {
            Vector3 probe = center + offsets[i];
            if (ProbeGround(probe + Vector3.up * 4f, out Vector3 hit, out Vector3 normal) &&
                HadrianProfile.SlopeAccepted(normal.y))
            {
                spawnNormal = normal.normalized;
                spawnPoint = hit + spawnNormal * (offsetY + 0.04f);
                return true;
            }
        }
        spawnPoint = default;
        spawnNormal = Vector3.up;
        return false;
    }

    private void Detonate() => missile.Detonate(missile.rb != null ? missile.rb.linearVelocity : Vector3.zero, false, false);
}
