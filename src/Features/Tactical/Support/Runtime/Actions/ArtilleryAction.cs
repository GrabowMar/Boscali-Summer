using System.Collections;
using BepInEx.Logging;
using UnityEngine;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Runtime.Actions
{
    internal sealed class ArtilleryAction : ISupportAction
    {
        private const float DwellCheckSeconds = .5f;

        internal sealed class Shot
        {
            public ISupportHost Host;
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
                context.Logger.LogWarning(
                    "[Support] Rod from God is unavailable: no non-nuclear missile definition resolved.");
                return SupportResult.CapabilityUnavailable;
            }
            if (NetworkSceneSingleton<Spawner>.i == null) return SupportResult.CapabilityUnavailable;
            RodGuard.Track(definition);
            if (!SupportTargeting.TryMapPoint(context.Target, out Vector3 ground))
                return SupportResult.InvalidTarget;

            TaskedLaunchJob tasked = context.Tasked;
            if (tasked == null)
            {
                if (SupportTargeting.TryOrigin(context.Player, out Vector3 origin))
                {
                    if (Vector3.Distance(origin, ground) > SupportTargeting.MaxRange(context))
                        return SupportResult.OutOfRange;
                }
            }

            TaskedAim aim = tasked != null ? tasked.Aim
                : new TaskedAim(context.Target.x, context.Target.z, context.MarkSnapped, context.MarkSar);
            if (!SpaceFireControl.TrySampleUnguidedRod(aim, Random.value, Random.value, Random.value, out SpaceImpact impact))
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
                        catch (System.Exception e)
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
                catch (System.Exception e) { shot.Logger.LogWarning("[Support] Rod visual unavailable: " + e.Message); }
                try { shot.Host.Run(Flight(shot, missile, spawner)); }
                catch (System.Exception e)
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
            catch (System.Exception e) { shot.Logger.LogWarning("[Support] Rod dwell cleanup failed: " + e.Message); }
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
}
