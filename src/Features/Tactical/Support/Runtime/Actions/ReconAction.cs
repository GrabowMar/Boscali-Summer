using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Runtime.Actions
{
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
            BepInEx.Logging.ManualLogSource logger, RevealFilter filter, bool quiet = false,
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
}
