using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Ai.Flight.Game;
using BoscaliSummer.Core.Ai.Tactical;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Core.Game;

/// <summary>Flies an AI aircraft out of trouble the way its pilot would: missiles first, then guns. Host only.</summary>
internal static class AiEvasion
{
    private const float AimMetres = 5000f, HoldSeconds = 1.5f, KeepShare = 0.8f;
    private const float TurnRoom = 150f, TurnOnTheSpot = 20f, LowHeightCooldown = 0.25f;
    private const int GroundLooks = 3, MaxCoverCandidates = 16;
    private const float HideBelow = 300f, HideSeconds = 1f, HideReach = 3000f, PlaneTurnDeg = 15f, HeloTurnDeg = 35f;
    private static readonly RaycastRequest[] coverRequests = new RaycastRequest[MaxCoverCandidates];
    private static readonly RaycastHit[] coverHits = new RaycastHit[MaxCoverCandidates];
    private static readonly Vector3[] coverPoints = new Vector3[MaxCoverCandidates];
    private static readonly float[] coverArrives = new float[MaxCoverCandidates];
    private static readonly int[] losIndices = new int[MaxCoverCandidates];

    /// <summary>One physics step of a plane in the game's combat state; the state still aims and flies at <paramref name="goal"/>.</summary>
    public static void FlyPlane(AIPilotCombatModes ai, TierPilot p, ref GlobalPosition goal)
    {
        Aircraft a = ai.aircraft;
        bool was = p.Evading;
        if (!Step(a, p, ai.destination, rotary: false, out goal))
        {
            if (!was) return;
            ai.followTerrain = true;
            ai.targetHeight = p.HeightBefore;
            return;
        }
        if (!was) p.HeightBefore = ai.targetHeight;
        PlaneControls(a, p, out ai.targetHeight, out ai.followTerrain, out ai.controlInputs.throttle);
        ai.aimVelocity = true;
        ai.aimTargetVel = Vector3.zero;
        ai.aimEffort = 1f;
    }

    /// <summary>One physics step in a pilot state that only flies somewhere. False leaves the step to the game.</summary>
    /// <param name="home">Where it was going, when that is not up to the game's autopilot.</param>
    public static bool Fly(Aircraft a, TierPilot p, bool rotary, GlobalPosition? home = null)
    {
        bool busy = rotary ? a.radarAlt < 4f || a.IsAutoHoverEnabled()
            : a.radarAlt < 20f || a.gearState != LandingGear.GearState.LockedRetracted;
        if (busy)
        {
            Stop(a, p);
            return false;
        }
        bool was = p.Evading;
        if (!Step(a, p, home ?? (was ? p.Home : a.autopilot.GetDestination()), rotary, out GlobalPosition goal)) return false;
        if (rotary)
        {
            if (!was) p.HeightBefore = a.radarAlt;
            // Only a radar is worth going down for.
            float least = a.GetAircraftParameters().minimumRadarAlt;
            float height = !p.Order.Low ? Mathf.Max(least, p.HeightBefore) : p.Tier >= PilotTier.Master ? least * 0.6f : least;
            a.autopilot.AutoAim(Turn(a, goal), Mathf.Max(height, 8f), Vector3.zero, Vector3.zero, followTerrain: true);
            return true;
        }
        PlaneControls(a, p, out float hold, out bool followTerrain, out a.GetInputs().throttle);
        a.autopilot.AutoAim(goal, aimVelocity: true, ignoreCollisions: false, runwayAlign: false, effort: 1f, bankAllowed: 180f,
            followTerrain, hold, Vector3.zero);
        return true;
    }

    /// <summary>The goal, swung toward the nose as far as a helicopter this low has to keep its turn gentle.</summary>
    private static GlobalPosition Turn(Aircraft a, GlobalPosition goal)
    {
        Vector3 going = a.rb.linearVelocity, way = goal - a.GlobalPosition();
        going.y = 0f;
        if (going.magnitude < TurnOnTheSpot) return goal;
        var flat = new Vector3(way.x, 0f, way.z);
        Vector3 dir = Vector3.RotateTowards(going.normalized, flat.normalized, MissileEvasion.HeloTurnDeg(a.radarAlt) * Mathf.Deg2Rad, 0f);
        return a.GlobalPosition() + dir * flat.magnitude + Vector3.up * way.y;
    }

    /// <summary>The share of its flares an aircraft still has; 1 when it carries none.</summary>
    public static float FlaresLeft(Aircraft a)
    {
        int left = 0, most = 0;
        foreach (var station in a.countermeasureManager.countermeasureStations)
            foreach (Countermeasure c in station.countermeasures)
                if (c is FlareEjector flares)
                {
                    left += flares.ammo;
                    most += flares.GetMaxAmmo();
                }
        return most > 0 ? (float)left / most : 1f;
    }

    /// <summary>Works out what to do about whoever is shooting. False when nobody is.</summary>
    private static bool Step(Aircraft a, TierPilot p, GlobalPosition destination, bool rotary, out GlobalPosition goal)
    {
        float now = Time.timeSinceLevelLoad;
        GlobalPosition own = a.GlobalPosition();
        goal = destination;

        Missile threat = MostUrgent(a, p.Threat);
        if (threat != null)
        {
            if (p.WarnedAt < 0f) p.WarnedAt = now;
            p.SeenAt = now;
        }
        else if (now - p.SeenAt > HoldSeconds)
        {
            p.WarnedAt = -1f;
            p.Dodging = p.Hiding = false;
        }

        if (threat != null && now - p.WarnedAt >= PilotTiers.Profile(p.Tier).Reaction)
            FromMissile(a, p, threat, destination - own, rotary, now);
        else if (p.Dodging)
            p.Order.Idle = p.Order.Countermeasures = false;   // it lost us, but its fuse still works: keep going a moment
        else if (rotary || !FromGuns(a, p, now))
        {
            Stop(a, p);
            return false;
        }

        if (!p.Evading)
        {
            p.Evading = true;
            p.NextLowHeightAt = 0f;
            p.Home = destination;
            // Both autopilots only pick a new course every half second or so; start the turn now.
            a.autopilot.lastWaypointTime = 0f;
            if (a.autopilot is AutopilotPlane plane) plane.lastTerrainWaypoint = 0f;
        }
        if (p.Hiding && rotary) goal = p.HideAt;
        else
        {
            Vector3 course = p.Hiding ? (p.HideAt - own).normalized
                : Vector3.Slerp((destination - own).normalized, p.Order.Dir.ToUnity(), p.Order.Weight);
            goal = own + course * AimMetres;
        }
        bool counter = p.Order.Countermeasures;
        if (counter && p.Seeker == WingMissileSeeker.Infrared)
            counter = p.Flares.Open(p.Tier, p.Threat.GetInstanceID(), p.Order.ImpactSeconds, FlaresLeft(a), now);
        Counter(a, p.Station, counter);
        return true;
    }

    private static void Stop(Aircraft a, TierPilot p)
    {
        if (!p.Evading) return;
        p.Evading = p.Dodging = p.Hiding = false;
        p.NextLowHeightAt = 0f;
        Counter(a, p.Station, false);
    }

    private static Missile MostUrgent(Aircraft a, Missile current)
    {
        List<Missile> known = a.GetMissileWarningSystem().knownMissiles;
        if (known.Count == 0) return null;
        Vector3 own = a.transform.position, vel = a.rb.linearVelocity;
        Missile first = null;
        float soonest = float.MaxValue;
        foreach (Missile m in known)
        {
            if (m == null || m.disabled || m.rb == null) continue;
            Vector3 los = own - m.transform.position, closing = m.rb.linearVelocity - vel;
            if (Vector3.Dot(los, closing) <= 0f) continue;
            float impact = MissileEvasion.Impact(los.ToVec3(), closing.ToVec3());
            if (m == current) impact *= KeepShare;
            if (impact >= soonest) continue;
            soonest = impact;
            first = m;
        }
        return first;
    }

    private static void FromMissile(Aircraft a, TierPilot p, Missile m, Vector3 home, bool rotary, float now)
    {
        if (!p.Dodging || m != p.Threat)
        {
            p.Dodging = true;
            p.Threat = m;
            p.Order.Side = 0;
            p.NextHideAt = 0f;
            p.Seeker = MissileEvasion.SeekerOf(m.GetSeekerType());
            CountermeasureManager kit = a.countermeasureManager;
            p.Station = kit.ChooseCountermeasure(m).Length > 0 ? kit.activeIndex : null;
        }
        GlobalPosition eye = m.GetEvasionPoint();
        var seen = new EvadeInput
        {
            Seeker = p.Seeker,
            FromMissile = (a.transform.position - m.transform.position).ToVec3(),
            FromEye = (a.GlobalPosition() - eye).ToVec3(),
            OwnVel = a.rb.linearVelocity.ToVec3(),
            MissileVel = m.rb.linearVelocity.ToVec3(),
            Home = home.ToVec3(),
            Locked = m.seekerMode == Missile.SeekerMode.activeLock,
        };
        p.Order = MissileEvasion.Plan(PilotTiers.Profile(p.Tier), seen, p.Order.Side);
        // Flares are the better answer to a heat seeker.
        if (p.Order.Break || p.Order.Idle || p.Tier < PilotTier.Ace || a.radarAlt > HideBelow) p.Hiding = false;
        else if (now >= p.NextHideAt)
        {
            p.NextHideAt = now + HideSeconds;
            FindCover(a, p, eye.ToLocalPosition(), rotary ? HeloTurnDeg : PlaneTurnDeg);
        }
    }

    /// <summary>The first ground the aircraft can put between itself and what is looking at it, if it gets there in time.</summary>
    private static void FindCover(Aircraft a, TierPilot p, Vector3 eye, float turnDeg)
    {
        p.Hiding = false;
        Vector3 own = a.transform.position, ahead = a.rb.linearVelocity;
        ahead.y = 0f;
        if (ahead.sqrMagnitude < 1f) ahead = a.transform.forward;
        ahead.Normalize();
        float first = p.Order.ImpactSeconds, speed = Mathf.Max(a.speed, 30f), clearance = a.maxRadius + 5f;
        int groundCount = 0;
        for (int i = -4; i < 4; i++)
        {
            float turn = Mathf.Abs(i) * 45f / turnDeg, fly = p.Order.ImpactSeconds - turn;
            if (fly < 1f) continue;
            Vector3 dir = Quaternion.Euler(0f, i * 45f, 0f) * ahead;
            for (int half = 1; half <= 2; half++)
            {
                float metres = Mathf.Min(speed * fly, HideReach) * 0.5f * half, arrive = turn + metres / speed;
                if (arrive >= first) continue;
                Vector3 at = own + dir * metres;
                coverPoints[groundCount] = at;
                coverArrives[groundCount] = arrive;
                coverRequests[groundCount] = new RaycastRequest(
                    at + Vector3.up * HideReach, Vector3.down, HideReach * 2f,
                    PhysicsLayers.StaticsMask, QueryTriggerInteraction.UseGlobal);
                groundCount++;
            }
        }
        if (groundCount == 0) return;

        BatchRaycastService.ExecuteBatch(
            System.MemoryExtensions.AsSpan(coverRequests, 0, groundCount),
            System.MemoryExtensions.AsSpan(coverHits, 0, groundCount));

        int losCount = 0;
        float seaY = Datum.LocalSeaY;
        for (int j = 0; j < groundCount; j++)
        {
            RaycastHit gHit = coverHits[j];
            if (gHit.collider == null) continue;
            Vector3 at = coverPoints[j];
            at.y = Mathf.Max(gHit.point.y, seaY) + clearance;
            coverPoints[j] = at;
            Vector3 toAt = at - eye;
            float dist = toAt.magnitude;
            if (dist <= 1e-4f) continue;
            losIndices[losCount] = j;
            coverRequests[losCount] = new RaycastRequest(
                eye, toAt / dist, dist, PhysicsLayers.StaticsMask, QueryTriggerInteraction.UseGlobal);
            losCount++;
        }
        if (losCount == 0) return;

        BatchRaycastService.ExecuteBatch(
            System.MemoryExtensions.AsSpan(coverRequests, 0, losCount),
            System.MemoryExtensions.AsSpan(coverHits, 0, losCount));

        for (int k = 0; k < losCount; k++)
        {
            if (coverHits[k].collider == null) continue;
            int j = losIndices[k];
            float arrive = coverArrives[j];
            if (arrive >= first) continue;
            first = arrive;
            p.Hiding = true;
            p.HideAt = coverPoints[j].ToGlobalPosition();
        }
    }

    /// <summary>Better pilots look behind them more often; a novice never does.</summary>
    private static bool FromGuns(Aircraft a, TierPilot p, float now)
    {
        if (p.Tier == PilotTier.Novice) return false;
        if (now >= p.NextLookAt)
        {
            p.NextLookAt = now + 2.5f - 0.5f * (int)p.Tier;
            p.Gunner = OnSix(a);
        }
        Aircraft them = p.Gunner;
        if (them == null || them.disabled) return false;
        if (now >= p.NextJinkAt)
        {
            p.NextJinkAt = now + Random.Range(0.8f, 1.5f);
            p.Climb = Random.Range(-0.4f, 0.9f);
        }
        Vector3 toThem = them.transform.position - a.transform.position;
        float range = toThem.magnitude;
        p.Station = null;
        p.Order = new EvadeOrder
        {
            Dir = MissileEvasion.GunBreak(toThem.ToVec3(), a.rb.linearVelocity.ToVec3(), p.Climb),
            Weight = 1f, Break = true,
            Idle = range < 600f && Vector3.Dot(them.rb.linearVelocity - a.rb.linearVelocity, -toThem / range) > 30f,   // let them overshoot
        };
        return true;
    }

    private static Aircraft OnSix(Aircraft a)
    {
        Aircraft nearest = null;
        float best = float.MaxValue;
        foreach (Aircraft other in UnitRegistry.allAircraft)
        {
            if (other == null || other.disabled || other.rb == null || other.NetworkHQ == null || other.NetworkHQ == a.NetworkHQ) continue;
            Vector3 toThem = other.transform.position - a.transform.position;
            float sqr = toThem.sqrMagnitude;
            if (sqr >= best || !MissileEvasion.OnOurSix(toThem.ToVec3(), a.transform.forward.ToVec3(), other.transform.forward.ToVec3())) continue;
            best = sqr;
            nearest = other;
        }
        return nearest;
    }

    private static void PlaneControls(Aircraft a, TierPilot p, out float height, out bool followTerrain, out float throttle)
    {
        bool low = p.Order.Low || p.Hiding;
        followTerrain = low || !p.Order.Break && a.radarAlt < TurnRoom;
        height = low ? LowHeight(a, p, followTerrain) : Mathf.Max(a.radarAlt, 80f);
        throttle = !p.Order.Idle ? 1f : a.speed > a.GetAircraftParameters().cornerSpeed * 0.85f ? 0f : 0.5f;
    }

    /// <summary>
    /// The height to hold while going down, which costs three long rays over the ground. An aeroplane's autopilot reads it
    /// only when one of its two half-second clocks has run out: the terrain waypoint or the collision check. Between those
    /// ticks the last value goes to it unread.
    /// </summary>
    private static float LowHeight(Aircraft a, TierPilot p, bool followTerrain)
    {
        float now = Time.timeSinceLevelLoad;
        if (p.LowHeight is float last &&
            (now < p.NextLowHeightAt ||
             (a.autopilot is AutopilotPlane plane &&
              !(followTerrain && now - plane.lastTerrainWaypoint > 0.5f) &&
              now - plane.terrainWarning.lastCheck < 0.5f)))
            return last;
        float height = Descent(a, PilotTiers.Profile(p.Tier));
        p.LowHeight = height;
        p.NextLowHeightAt = now + LowHeightCooldown;
        return height;
    }

    private static float Descent(Aircraft a, in TierProfile tier)
    {
        AircraftParameters limits = a.GetAircraftParameters();
        float floor = Mathf.Max(a.maxRadius + 4f, tier.Low);
        // AutopilotPlane.AutoAim steers for a point this far ahead when it follows the ground.
        float ahead = Mathf.Max(a.speed, 100f) * 54f / limits.aircraftGLimit;
        float above = Clearance(a, ahead) - floor;
        if (above <= 0f) return floor;
        // What the wing gives at this speed, with half of it in hand: the plane is turning as well.
        float grip = Mathf.Clamp01(a.speed / limits.cornerSpeed);
        float pull = Mathf.Max(Mathf.Min(tier.Pull, (limits.aircraftGLimit - 1f) * 0.5f) * grip * grip, 0.2f);
        return a.radarAlt - MissileEvasion.DiveDrop(above, a.speed, pull, ahead);
    }

    /// <summary>Its height over the highest ground from here to a point that far ahead.</summary>
    private static float Clearance(Aircraft a, float ahead)
    {
        Vector3 own = a.transform.position, step = a.rb.linearVelocity;
        step.y = 0f;
        step = step.normalized * (ahead / GroundLooks);
        float least = a.radarAlt;
        for (int i = 1; i <= GroundLooks; i++)
            if (GroundAt(own + step * i, out float y)) least = Mathf.Min(least, own.y - y);
        return least;
    }

    private static bool GroundAt(Vector3 at, out float y)
    {
        bool hit = Physics.Raycast(at + Vector3.up * HideReach, Vector3.down, out RaycastHit ground, HideReach * 2f, PhysicsLayers.StaticsMask);
        y = hit ? Mathf.Max(ground.point.y, Datum.LocalSeaY) : 0f;
        return hit;
    }

    private static void Counter(Aircraft a, byte? station, bool on)
    {
        on &= station.HasValue;
        if (a.countermeasureTrigger == on && (!on || a.countermeasureManager.activeIndex == station)) return;
        a.Countermeasures(on, station ?? a.countermeasureManager.activeIndex);
    }
}
