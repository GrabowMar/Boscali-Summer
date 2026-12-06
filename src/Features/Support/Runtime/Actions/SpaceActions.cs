using System;
using System.Collections;
using System.Collections.Generic;
using BepInEx.Logging;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Runtime.Actions;

internal enum RevealFilter : byte
{
    All = 0,
    Ground = 1,
    Air = 2,
    Emitters = 3
}

internal sealed class ReconAction : ISupportAction
{
    private const int MaximumReveals = 48;
    public const float StationaryThreshold = 4f;

    public SupportResult Execute(in SupportContext context)
    {
        try
        {
            if (context.SpaceTask == null || !context.SpaceTask.CanLaunch) return SupportResult.BirdNotReady;
            int contacts = context.Host.OpenSpaceWindow(context.Owner, context.Target,
                context.Settings.SarSceneRadius.Value * context.Power, BirdKind.Radar, 0f, SpaceRevealWindow.AnySpeed);
            if (contacts < 0) return SupportResult.SpawnFailed;
            context.Host.ReportContacts(context.RequestId, contacts);
            try { Visuals.AreaFx.Sweep(Visuals.AreaFx.At(context.Target), context.Settings.SarSceneRadius.Value * context.Power, 6f, Visuals.AreaFx.ReconTint, context.Owner); }
            catch (Exception e) { context.Logger.LogDebug("[Support] Recon sweep visual skipped: " + e.Message); }
            return SupportResult.Accepted;
        }
        catch (Exception e)
        {
            context.Logger.LogWarning("[Support] Radar scan failed: " + e.Message);
            return SupportResult.SpawnFailed;
        }
    }

    internal static int Reveal(FactionHQ faction, GlobalPosition target, float radius,
        ManualLogSource logger, RevealFilter filter, bool quiet = false,
        float maximumSpeed = float.PositiveInfinity, float minimumSpeed = 0f)
    {
        Vector3 centre = target.ToLocalPosition();
        List<Unit> units = UnitRegistry.allUnits;
        if (units == null) throw new InvalidOperationException("Unit registry unavailable");
        float radiusSquared = radius * radius;
        int revealed = 0, attempted = 0;
        for (int i = 0; i < units.Count && attempted < MaximumReveals; i++)
        {
            Unit unit = units[i];
            if (unit == null || unit.disabled) continue;
            FactionHQ owner = unit.NetworkHQ;
            if (owner == null || owner == faction) continue;
            if (filter == RevealFilter.Air && !(unit is Aircraft)) continue;
            if (filter == RevealFilter.Ground && unit is Aircraft) continue;
            if (filter == RevealFilter.Emitters && !Emitting(unit)) continue;
            float speed = Math.Abs(unit.speed);
            if (speed > maximumSpeed || speed < minimumSpeed) continue;
            Vector3 position = unit.transform.position;
            if ((position - centre).sqrMagnitude > radiusSquared) continue;
            attempted++;
            try
            {
                if (faction != null)
                {
                    faction.RpcUpdateTrackingInfo(unit.persistentID);
                    revealed++;
                }
            }
            catch (Exception e)
            {
                logger.LogWarning("[Support] Scan reveal error: " + e.Message);
            }
        }

        if (quiet)
            logger.LogDebug("[Support] Sweep refresh: " + revealed + " contact(s) within " +
                Mathf.RoundToInt(radius) + "m (" + filter + ").");
        else
            logger.LogInfo("[Support] Sweep completed: " + revealed + " contact(s) detected within " +
                Mathf.RoundToInt(radius) + "m (" + filter + ").");
        return revealed;
    }

    private static bool Emitting(Unit unit) =>
        !(unit is Aircraft) && unit.radar is Radar radar && radar != null && radar.activated && radar.IsOperational();
}

internal sealed class SatelliteCameraAction : ISupportAction
{
    public SupportResult Execute(in SupportContext context)
    {
        try
        {
            if (context.SpaceTask == null || !context.SpaceTask.CanLaunch) return SupportResult.BirdNotReady;
            float radius = PerkPower.SatCameraRadius(context.Settings.OpticalSceneRadius.Value * context.Power, context.Host.BirdsCovering(context.Owner, context.Target));
            int contacts = context.Host.OpenOpticalWindow(context.Owner, context.Target, radius, out SupportResult refusal);
            if (contacts < 0) return refusal == SupportResult.Accepted ? SupportResult.SpawnFailed : refusal;
            context.Host.ReportContacts(context.RequestId, contacts);
            try { Visuals.AreaFx.Sweep(Visuals.AreaFx.At(context.Target), radius, 6f, Visuals.AreaFx.OpticalTint, context.Owner); }
            catch (Exception e) { context.Logger.LogDebug("[Support] Optical sweep visual skipped: " + e.Message); }
            return SupportResult.Accepted;
        }
        catch (Exception e)
        {
            context.Logger.LogWarning("[Support] Optical camera task failed: " + e.Message);
            return SupportResult.SpawnFailed;
        }
    }
}

internal sealed class OverwatchAction : ISupportAction
{
    public SupportResult Execute(in SupportContext context)
    {
        try
        {
            float radius = PerkPower.OverwatchRadius(context.Power);
            SupportResult result = context.Host.StartOverwatch(context.Owner, context.Target, radius, PerkPower.OverwatchUnits(context.Power),
                PerkPower.OverwatchSeconds(context.Power), out int followed);
            if (result != SupportResult.Accepted) return result;
            context.Host.ReportContacts(context.RequestId, followed);
            try { Visuals.AreaFx.Sweep(Visuals.AreaFx.At(context.Target), radius, 6f, Visuals.AreaFx.ReconTint, context.Owner); }
            catch (Exception e) { context.Logger.LogDebug("[Support] Overwatch sweep visual skipped: " + e.Message); }
            return SupportResult.Accepted;
        }
        catch (Exception e)
        {
            context.Logger.LogWarning("[Support] OVERWATCH failed: " + e.Message);
            return SupportResult.SpawnFailed;
        }
    }
}

internal sealed class ArtilleryAction : ISupportAction
{
    private const float DwellCheckSeconds = .5f;

    internal sealed class Shot
    {
        public SupportManager Host;
        public ManualLogSource Logger;
        public FactionHQ Owner;
        public MissileDefinition Definition;
        public SpaceActionTransaction SpaceTask;
        public TaskedLaunchJob Tasked;
        public GlobalPosition Impact;
        public GlobalPosition? GuidanceAim;
        public string Name, Guide;
        public int Scene;
        public bool Warned;
        public bool Continuation;
        public bool SharedPool;
        public Missile Launched;
        private bool released;

        public void ReleasePool()
        {
            if (released) return;
            released = true;
            if (!SharedPool && Host.SceneGeneration == Scene) Host.Release(Owner, SupportPool.Strike);
        }
    }

    public SupportResult Execute(in SupportContext context)
    {
        MissileDefinition definition =
            context.Host.Vanilla.Artillery(context.Settings.ArtilleryDefinitionKey.Value);
        if (definition == null || definition.unitPrefab == null)
        {
            context.Logger.LogWarning("[Support] Rod from God is unavailable: no non-nuclear missile definition resolved.");
            return SupportResult.CapabilityUnavailable;
        }
        if (NetworkSceneSingleton<Spawner>.i == null) return SupportResult.CapabilityUnavailable;
        RodGuard.Track(definition);
        if (!SupportTargeting.TryMapPoint(context.Target, out Vector3 ground))
            return SupportResult.InvalidTarget;

        TaskedLaunchJob tasked = context.Tasked;
        if (tasked == null)
        {
            if (SupportTargeting.TryOrigin(context.Player, out Vector3 origin) &&
                Vector3.Distance(origin, ground) > SupportTargeting.MaxRange(context))
                return SupportResult.OutOfRange;
        }

        TaskedAim aim = tasked != null ? tasked.Aim
            : new TaskedAim(context.Target.x, context.Target.z, context.MarkSnapped, context.MarkSar);
        if (!SpaceFireControl.TrySampleUnguidedRod(aim, UnityEngine.Random.value, UnityEngine.Random.value, UnityEngine.Random.value, out SpaceImpact impact))
            return SupportResult.InvalidTarget;
        if (!SupportTargeting.TryMapPoint(new GlobalPosition(impact.X, context.Target.y, impact.Z), out Vector3 landing))
            return SupportResult.InvalidTarget;
        GlobalPosition impactPoint = landing.ToGlobalPosition();

        int scene = context.Host.SceneGeneration;
        if (!context.Host.TryReserve(context.Owner, SupportPool.Strike)) return SupportResult.Busy;

        var shot = new Shot
        {
            Host = context.Host, Logger = context.Logger, Owner = context.Owner, Definition = definition,
            SpaceTask = context.SpaceTask, Tasked = tasked, Impact = impactPoint, GuidanceAim = ground.ToGlobalPosition(), Scene = scene
        };
        bool poolOwned = true;
        try
        {
            shot.Name = SupportEffectPolicy.RodName(SupportNaming.Unique("Rod", context) + ":0", PerkPower.Damage(context.Power), 1f);
            shot.Guide = context.Player != null && context.Player.Aircraft != null ? context.Player.Aircraft.UniqueName : string.Empty;

            if (tasked != null && !tasked.SetImpact(impactPoint.x, impactPoint.z)) return SupportResult.InvalidTarget;
            if (context.SpaceTask == null || !context.SpaceTask.CanLaunch) return SupportResult.UplinkDown;
            if (tasked != null && !tasked.CanLaunch) return TaskedRefusal(tasked);

            if (FriendlyNear(shot))
            {
                context.Logger.LogInfo("[Support] Rod from God refused: a friendly player is inside the standoff.");
                return SupportResult.FriendlyNear;
            }
            if (tasked != null)
            {
                float now = SupportManager.MissionNow();
                RodSchedule plan = RodTiming.Plan(now, RodGuard.Flight.Seconds);
                if (!plan.Valid) return SupportResult.SpawnFailed;
                int told = RodGuard.Warn(context.Owner, RodGuard.InboundText(plan.LeadSeconds));
                shot.Warned = true;
                context.Logger.LogInfo("[Support] Rod warning sent to " + told + " faction(s): lead " + plan.LeadSeconds.ToString("0.0") +
                    " s, dwell " + (plan.LaunchAt - now).ToString("0.0") + " s, flight estimate " + RodGuard.Flight.Seconds.ToString("0.0") + " s.");
                if (plan.LaunchAt > now)
                {
                    if (!tasked.Defer()) return CancelWarned(shot, SupportResult.SpawnFailed);
                    try { context.Host.Run(Dwell(shot, plan.LaunchAt)); }
                    catch (Exception e)
                    {
                        context.Logger.LogWarning("[Support] Rod dwell could not start: " + e.Message);
                        return CancelWarned(shot, SupportResult.SpawnFailed);
                    }
                    poolOwned = false;
                    return SupportResult.Accepted;
                }
            }
            else
            {
                shot.Warned = RodGuard.Warn(context.Owner, RodGuard.InboundText(RodGuard.Flight.Seconds)) > 0;
            }
            poolOwned = false;
            SupportResult result = Release(shot);
            return result == SupportResult.Accepted ? result : CancelWarned(shot, result);
        }
        finally { if (poolOwned) shot.ReleasePool(); }
    }

    private static SupportResult CancelWarned(Shot shot, SupportResult result)
    {
        if (shot.Warned && shot.Host.SceneGeneration == shot.Scene) RodGuard.Warn(shot.Owner, RodGuard.CancelledText);
        return result;
    }

    private static SupportResult TaskedRefusal(TaskedLaunchJob job)
    {
        switch (job.WhyNot)
        {
            case TaskedOutcome.FriendlyNear: return SupportResult.FriendlyNear;
            case TaskedOutcome.MarkExpired:
            case TaskedOutcome.TimedOut: return SupportResult.InvalidTarget;
            default: return SupportResult.UplinkDown;
        }
    }

    internal static SupportResult Release(Shot shot)
    {
        Missile missile = null;
        bool launched = false;
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        try
        {
            if (spawner == null) return SupportResult.CapabilityUnavailable;
            if (shot.Host.SceneGeneration != shot.Scene) return SupportResult.SpawnFailed;
            if (!shot.Continuation && (shot.SpaceTask == null || !shot.SpaceTask.CanLaunch)) return SupportResult.UplinkDown;
            if (shot.Tasked != null && !shot.Tasked.CanLaunch) return TaskedRefusal(shot.Tasked);
            if (FriendlyNear(shot))
            {
                shot.Logger.LogInfo("[Support] Rod from God cancelled before release: a friendly player entered the standoff.");
                return SupportResult.FriendlyNear;
            }
            Vector3 target = shot.Impact.ToLocalPosition();
            Vector3 release = target + Vector3.up * RodTiming.ReleaseAltitude;
            missile = spawner.SpawnSavedMissile(shot.Definition.unitPrefab,
                release.ToGlobalPosition(), Quaternion.LookRotation(Vector3.down),
                shot.Owner, string.Empty, shot.Guide, Vector3.down * RodTiming.ReleaseSpeed, shot.Name);
            if (missile == null) return SupportResult.SpawnFailed;

            missile.transform.position = release;
            if (missile.rb != null) missile.rb.position = release;
            missile.SetAimpoint(shot.Impact, Vector3.zero);
            missile.Arm();

            if (shot.Tasked != null) { if (!shot.Tasked.ReportSpawn()) return SupportResult.SpawnFailed; }
            else if (!shot.Continuation && !shot.SpaceTask.ReportPhysicalLaunch()) return SupportResult.UplinkDown;
            launched = true;
            shot.Launched = missile;
            shot.Logger.LogInfo("[Support] Rod launched: " + RodGuard.Describe(shot.Definition) + "; flight estimate " +
                RodGuard.Flight.Seconds.ToString("0.0") + " s from " + RodGuard.Flight.Count + " measured.");

            try { Visuals.KineticRodStrikeVisuals.Track(missile); }
            catch (Exception e) { shot.Logger.LogWarning("[Support] Rod visual unavailable: " + e.Message); }
            try { shot.Host.Run(Flight(shot, missile, spawner)); }
            catch (Exception e)
            {
                shot.ReleasePool();
                shot.Logger.LogWarning("[Support] Native rod launched without cleanup coroutine: " + e.Message);
            }
            return SupportResult.Accepted;
        }
        finally
        {
            if (!launched)
            {
                try
                {
                    if (missile != null)
                    {
                        try
                        {
                            missile.Networkdisabled = true;
                            missile.gameObject.SetActive(false);
                            if (spawner != null && spawner.IsServer && spawner.ServerObjectManager != null)
                                spawner.ServerObjectManager.Destroy(missile.gameObject);
                        }
                        finally { if (missile != null) UnityEngine.Object.Destroy(missile.gameObject); }
                    }
                }
                finally { shot.ReleasePool(); }
            }
        }
    }

    private static IEnumerator Dwell(Shot shot, float launchAt)
    {
        TaskedLaunchJob job = shot.Tasked;
        SupportResult result = SupportResult.SpawnFailed;
        bool released = false;
        try
        {
            float nextCheck = 0f;
            bool abort = false;
            while (!abort && SupportManager.MissionNow() < launchAt)
            {
                float now = SupportManager.MissionNow();
                if (now >= nextCheck)
                {
                    nextCheck = now + DwellCheckSeconds;
                    if (shot.Host.SceneGeneration != shot.Scene || job.Final) abort = true;
                    else if (!job.CanLaunch) { result = TaskedRefusal(job); abort = true; }
                    else if (FriendlyNear(shot)) { result = SupportResult.FriendlyNear; abort = true; }
                }
                if (!abort) yield return null;
            }
            if (!abort)
            {
                released = true;
                result = Release(shot);
            }
        }
        finally
        {
            if (!released) shot.ReleasePool();
            if (result != SupportResult.Accepted) AbortDwell(shot, job, result);
        }
    }

    private static void AbortDwell(Shot shot, TaskedLaunchJob job, SupportResult result)
    {
        try
        {
            CancelWarned(shot, result);
            if (job.Final) return;
            TaskedOutcome why = result == SupportResult.FriendlyNear ? TaskedOutcome.FriendlyNear : job.WhyNot;
            job.ReportFailure(why == TaskedOutcome.None ? TaskedOutcome.DeliveryFailed : why);
        }
        catch (Exception e) { shot.Logger.LogWarning("[Support] Rod dwell cleanup failed: " + e.Message); }
    }

    private static bool FriendlyNear(Shot shot) => RodGuard.FriendlyNear(shot.Owner, shot.Impact) ||
        (shot.GuidanceAim is GlobalPosition aim && RodGuard.FriendlyNear(shot.Owner, aim));

    private static IEnumerator Flight(Shot shot, Missile missile, Spawner spawner)
    {
        try
        {
            float launched = SupportManager.MissionNow();
            float deadline = launched + 30f;
            RodTerminalGuidance guidance = shot.GuidanceAim is GlobalPosition aim && missile.rb != null
                ? new RodTerminalGuidance(missile, shot.Owner, aim, shot.Impact) : null;
            var fixedStep = guidance != null ? new WaitForFixedUpdate() : null;
            while (SupportManager.MissionNow() < deadline && missile != null && !missile.disabled)
            {
                if (shot.Host.SceneGeneration == shot.Scene) guidance?.Update(SupportManager.MissionNow());
                yield return fixedStep;
            }
            bool ended = missile == null || missile.disabled;
            if (!ended)
            {
                if (spawner != null && spawner.IsServer) spawner.ServerObjectManager.Destroy(missile.gameObject);
            }
            else if (shot.Host.SceneGeneration == shot.Scene)
            {
                float flight = SupportManager.MissionNow() - launched;
                if (RodGuard.Flight.Record(flight))
                    shot.Logger.LogInfo("[Support] Rod flight measured: " + flight.ToString("0.0") +
                        " s (planning estimate now " + RodGuard.Flight.Seconds.ToString("0.0") + " s).");
            }
        }
        finally { shot.ReleasePool(); }
    }
}

internal sealed class StarfallAction : ISupportAction
{
    public SupportResult Execute(in SupportContext context)
    {
        MissileDefinition definition = context.Host.Vanilla.Artillery(context.Settings.ArtilleryDefinitionKey.Value);
        if (definition == null || definition.unitPrefab == null)
        {
            context.Logger.LogWarning("[Support] STARFALL is unavailable: no non-nuclear missile definition resolved.");
            return SupportResult.CapabilityUnavailable;
        }
        if (NetworkSceneSingleton<Spawner>.i == null) return SupportResult.CapabilityUnavailable;
        RodGuard.Track(definition);
        if (!SupportTargeting.TryMapPoint(context.Target, out Vector3 ground)) return SupportResult.InvalidTarget;
        bool hasOrigin = SupportTargeting.TryOrigin(context.Player, out Vector3 origin);
        if (hasOrigin && Vector3.Distance(origin, ground) > SupportTargeting.MaxRange(context)) return SupportResult.OutOfRange;

        int count = StarfallPlan.Count(context.Power);
        var points = new SpaceImpact[count];
        GlobalPosition aim = ground.ToGlobalPosition(), from = origin.ToGlobalPosition();
        StarfallPlan.Points((float)aim.x, (float)aim.z, (float)from.x, (float)from.z, hasOrigin, count, points);
        var impacts = new GlobalPosition[count];
        for (int i = 0; i < count; i++)
        {
            if (!SupportTargeting.TryMapPoint(new GlobalPosition(points[i].X, context.Target.y, points[i].Z), out Vector3 landing)) return SupportResult.InvalidTarget;
            impacts[i] = landing.ToGlobalPosition();

            if (RodGuard.FriendlyNear(context.Owner, impacts[i]))
            {
                context.Logger.LogInfo("[Support] STARFALL refused: a friendly player is inside the standoff of rod " + (i + 1) + ".");
                return SupportResult.FriendlyNear;
            }
        }
        if (context.SpaceTask == null || !context.SpaceTask.CanLaunch) return SupportResult.UplinkDown;
        int scene = context.Host.SceneGeneration;
        if (!context.Host.TryReserve(context.Owner, SupportPool.Strike)) return SupportResult.Busy;

        string unique = SupportNaming.Unique("Rod", context);
        string guide = context.Player != null && context.Player.Aircraft != null ? context.Player.Aircraft.UniqueName : string.Empty;
        var shots = new ArtilleryAction.Shot[count];
        for (int i = 0; i < count; i++)
            shots[i] = new ArtilleryAction.Shot
            {
                Host = context.Host, Logger = context.Logger, Owner = context.Owner, Definition = definition,
                SpaceTask = i == 0 ? context.SpaceTask : null, Continuation = i > 0, SharedPool = true,
                Impact = impacts[i], Scene = scene, Guide = guide,
                Name = SupportEffectPolicy.RodName(unique + ":f" + i, StarfallPlan.BlastScale, StarfallPlan.BlastScale)
            };
        SupportResult first = ArtilleryAction.Release(shots[0]);
        if (first != SupportResult.Accepted)
        {
            context.Host.Release(context.Owner, SupportPool.Strike);
            return first;
        }
        RodGuard.Warn(context.Owner, "ORBITAL BARRAGE INBOUND — " + count + " RODS WALKING · FIRST IMPACT IN " + Mathf.Max(1, Mathf.FloorToInt(RodGuard.Flight.Seconds)) + " S");
        try { context.Host.Run(Walk(context.Host, shots, scene, context.Owner, context.Logger)); }
        catch (Exception e)
        {
            context.Host.Release(context.Owner, SupportPool.Strike);
            context.Logger.LogWarning("[Support] STARFALL walk could not start (only the first rod flies): " + e.Message);
            context.Host.ReportContacts(context.RequestId, 1);
            return SupportResult.Accepted;
        }
        context.Host.ReportContacts(context.RequestId, count);
        context.Logger.LogInfo("[Support] STARFALL: " + count + " rods, power " + context.Power.ToString("0.00") + ".");
        return SupportResult.Accepted;
    }

    private static IEnumerator Walk(SupportManager host, ArtilleryAction.Shot[] shots, int scene, FactionHQ owner, ManualLogSource logger)
    {
        try
        {
            for (int i = 1; i < shots.Length; i++)
            {
                yield return new WaitForSeconds(StarfallPlan.ReleaseGap);
                if (host.SceneGeneration != scene) yield break;
                SupportResult result = ArtilleryAction.Release(shots[i]);
                if (result == SupportResult.Accepted) continue;
                logger.LogInfo("[Support] STARFALL rod " + (i + 1) + " of " + shots.Length + " not released: " + result + ".");
                if (result == SupportResult.FriendlyNear) break;
            }
            float deadline = Time.time + 30f;
            while (Time.time < deadline && Flying(shots)) yield return null;
        }
        finally
        {
            if (host.SceneGeneration == scene) host.Release(owner, SupportPool.Strike);
        }
    }

    private static bool Flying(ArtilleryAction.Shot[] shots)
    {
        for (int i = 0; i < shots.Length; i++)
            if (shots[i].Launched != null && !shots[i].Launched.disabled) return true;
        return false;
    }
}

internal sealed class RodTerminalGuidance
{
    private const float TerminalAltitude = 8000f;
    private const float SearchInterval = .2f;
    private const float LaserRadiusSquared = SpaceFireControl.MarkSnapRadius * SpaceFireControl.MarkSnapRadius;

    private readonly Missile missile;
    private readonly FactionHQ owner;
    private readonly GlobalPosition aim, unguidedImpact;
    private Unit laserTarget;
    private float nextSearch;

    public RodTerminalGuidance(Missile missile, FactionHQ owner, GlobalPosition aim, GlobalPosition unguidedImpact)
    {
        this.missile = missile;
        this.owner = owner;
        this.aim = aim;
        this.unguidedImpact = unguidedImpact;
    }

    public void Update(float now)
    {
        Rigidbody body = missile.rb;
        Vector3 center = aim.ToLocalPosition();
        if (owner == null || body == null || body.position.y - center.y > TerminalAltitude) return;

        if (now >= nextSearch)
        {
            nextSearch = now + SearchInterval;
            laserTarget = FindLaser(center);
        }

        GlobalPosition impact = IsLaserTarget(laserTarget) && DistanceSquared(center, laserTarget.transform.position) <= LaserRadiusSquared
            ? laserTarget.transform.GlobalPosition() : unguidedImpact;
        Vector3 direction = impact.ToLocalPosition() - body.position - Vector3.up * 5f;
        float speed = body.velocity.magnitude;
        if (direction.y >= 0f || speed <= 1f) return;

        missile.SetAimpoint(impact, Vector3.zero);
        direction.Normalize();
        body.velocity = direction * speed;
        Quaternion rotation = body.rotation;
        body.MoveRotation(Quaternion.FromToRotation(rotation * Vector3.forward, direction) * rotation);
    }

    private Unit FindLaser(Vector3 center)
    {
        List<Unit> units = UnitRegistry.allUnits;
        if (units == null) return null;

        Unit nearest = null;
        float best = LaserRadiusSquared;
        foreach (Unit candidate in units)
        {
            if (!IsLaserTarget(candidate)) continue;
            Vector3 position = candidate.transform.position;
            float distance = DistanceSquared(center, position);
            if (distance > best || RodGuard.FriendlyNear(owner, position.ToGlobalPosition())) continue;
            nearest = candidate;
            best = distance;
        }
        return nearest;
    }

    private bool IsLaserTarget(Unit unit) => unit != null && !unit.disabled && !(unit is Aircraft) && !(unit is Missile)
        && unit.NetworkHQ != null && unit.NetworkHQ != owner && owner.IsTargetLased(unit);

    private static float DistanceSquared(Vector3 center, Vector3 point)
    {
        float dx = center.x - point.x;
        float dz = center.z - point.z;
        return dx * dx + dz * dz;
    }
}
