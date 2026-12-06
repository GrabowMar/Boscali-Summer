using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Features.Support.Domain.Sof;

namespace BoscaliSummer.Features.Support.Runtime.Actions;

internal readonly struct MarkCandidate
{
    public readonly float X;
    public readonly float Z;

    public MarkCandidate(float x, float z) { X = x; Z = z; }
}

internal static class JtacResolve
{
    public const float MarkRadius = 500f;
    public const int MaxCandidates = 64;

    public static int SelectNearest(IReadOnlyList<MarkCandidate> candidates, float x, float z, float radius)
    {
        if (candidates == null || radius <= 0f) return -1;
        float best = radius * radius;
        int found = -1;
        int count = candidates.Count < MaxCandidates ? candidates.Count : MaxCandidates;
        for (int i = 0; i < count; i++)
        {
            float dx = candidates[i].X - x;
            float dz = candidates[i].Z - z;
            float squared = dx * dx + dz * dz;
            if (squared <= best)
            {
                best = squared;
                found = i;
            }
        }
        return found;
    }
}

internal sealed class MarkAction : ISupportAction
{
    public SupportResult Execute(in SupportContext context)
    {
        if (context.Owner == null) return SupportResult.CapabilityUnavailable;
        try
        {
            Vector3 centre = context.Target.ToLocalPosition();
            var units = new List<Unit>(JtacResolve.MaxCandidates);
            var candidates = new List<MarkCandidate>(JtacResolve.MaxCandidates);
            Collect(context.Owner, centre, JtacResolve.MarkRadius, units, candidates);
            int found = JtacResolve.SelectNearest(candidates, centre.x, centre.z, JtacResolve.MarkRadius);
            if (found < 0) return SupportResult.NoMarkTarget;
            Unit unit = units[found];
            context.Owner.UpdateLasedState(unit, true);
            float duration = Mathf.Max(1f, context.Settings.JtacMarkDuration.Value * context.Power);
            context.Host.Run(UnlaseAfter(context.Host, context.Owner, unit, duration));
            context.Host.ReportContacts(context.RequestId, 1);
            try { Visuals.LaseFx.Play(unit, context.Owner, duration); }
            catch (Exception e) { context.Logger.LogDebug("[Support] Lase visual skipped: " + e.Message); }
            context.Logger.LogInfo("[Support] JTAC mark: " + unit.UniqueName + " lased for " +
                Mathf.RoundToInt(duration) + "s.");
            return SupportResult.Accepted;
        }
        catch (Exception e)
        {
            context.Logger.LogWarning("[Support] JTAC mark failed: " + e.Message);
            return SupportResult.SpawnFailed;
        }
    }

    internal static void Collect(FactionHQ faction, Vector3 centre, float radius,
        List<Unit> units, List<MarkCandidate> candidates)
    {
        List<Unit> all = UnitRegistry.allUnits;
        if (all == null) throw new InvalidOperationException("Unit registry unavailable");
        float squared = radius * radius;
        for (int i = 0; i < all.Count && units.Count < JtacResolve.MaxCandidates; i++)
        {
            Unit unit = all[i];
            if (unit == null || unit.disabled) continue;
            if (unit.NetworkHQ == null || unit.NetworkHQ == faction) continue;
            Vector3 position = unit.transform.position;
            float dx = position.x - centre.x;
            float dz = position.z - centre.z;
            if (dx * dx + dz * dz > squared) continue;
            units.Add(unit);
            candidates.Add(new MarkCandidate(position.x, position.z));
        }
    }

    private static IEnumerator UnlaseAfter(SupportManager host, FactionHQ faction, Unit unit, float delay)
    {
        float end = Time.time + delay;
        while (Time.time < end) yield return null;
        try
        {
            if (unit != null && !unit.disabled && faction != null && faction.IsTargetLased(unit))
                faction.UpdateLasedState(unit, false);
        }
        catch (Exception e)
        {
            host.Logger.LogWarning("[Support] JTAC unlase failed: " + e.Message);
        }
    }
}

internal sealed class UnlaseAction : ISupportAction
{
    public SupportResult Execute(in SupportContext context)
    {
        if (context.Owner == null) return SupportResult.CapabilityUnavailable;
        try
        {
            Vector3 centre = context.Target.ToLocalPosition();
            var units = new List<Unit>(JtacResolve.MaxCandidates);
            var candidates = new List<MarkCandidate>(JtacResolve.MaxCandidates);
            MarkAction.Collect(context.Owner, centre, JtacResolve.MarkRadius, units, candidates);
            int found = JtacResolve.SelectNearest(candidates, centre.x, centre.z, JtacResolve.MarkRadius);
            if (found < 0) return SupportResult.NoMarkTarget;
            Unit unit = units[found];
            if (context.Owner.IsTargetLased(unit))
            {
                context.Owner.UpdateLasedState(unit, false);
                context.Host.ReportContacts(context.RequestId, 1);
                context.Logger.LogInfo("[Support] JTAC unlase: " + unit.UniqueName + " dark.");
            }
            else
            {
                context.Host.ReportContacts(context.RequestId, 0);
            }
            return SupportResult.Accepted;
        }
        catch (Exception e)
        {
            context.Logger.LogWarning("[Support] JTAC unlase failed: " + e.Message);
            return SupportResult.SpawnFailed;
        }
    }
}

internal sealed class FortifyAction : ISupportAction
{
    private const float MinimumZoneRadius = 650f;

    internal static bool Available() => MissionProfile.AllowsModule("urban-combat");

    public SupportResult Execute(in SupportContext context)
    {
        if (!Available()) return SupportResult.CapabilityUnavailable;

        Vector3 target = context.Target.ToLocalPosition();
        int shells = 1;
        Airbase zone = SupportTargeting.NearestOwnedAirbase(context.Player, target, out float distance);
        if (zone != null && distance <= Mathf.Max(zone.GetRadius() * 1.5f, MinimumZoneRadius))
            return TheaterState.TryFortify(zone, context.Owner, context.Player, shells)
                ? SupportResult.Accepted
                : SupportResult.SpawnFailed;

        return SupportResult.InvalidTarget;
    }
}

internal sealed class ReconTeamAction : ISupportAction
{
    public SupportResult Execute(in SupportContext context)
    {
        try
        {
            SupportResult result = context.Host.StartSofRecon(context.Owner, context.Target, context.Power);
            if (result == SupportResult.Accepted)
                try { Visuals.AreaFx.Sweep(Visuals.AreaFx.At(context.Target), SofService.PerkReconRadius * context.Power, 6f, Visuals.AreaFx.TeamTint, context.Owner); }
                catch (Exception e) { context.Logger.LogDebug("[Support] Recon team visual skipped: " + e.Message); }
            return result;
        }
        catch (Exception e)
        {
            context.Logger.LogWarning("[Support] RECON TEAM failed: " + e.Message);
            return SupportResult.SpawnFailed;
        }
    }
}

internal sealed class SabotageStrikeAction : ISupportAction
{
    public SupportResult Execute(in SupportContext context)
    {
        try
        {
            var before = new List<Unit>(4);
            Visuals.StagedBlastFx.DownAnchors(context.Owner, context.Target, before);
            SupportResult result = context.Host.StartSofSabotage(context.Owner, context.Target, context.Power, out bool succeeded);
            if (result == SupportResult.Accepted) context.Host.ReportContacts(context.RequestId, succeeded ? 1 : 0);
            if (result == SupportResult.Accepted && succeeded)
                try { Visuals.StagedBlastFx.PlayOnNewlyDown(context.Owner, context.Target, before); }
                catch (Exception e) { context.Logger.LogDebug("[Support] Sabotage visual skipped: " + e.Message); }
            return result;
        }
        catch (Exception e)
        {
            context.Logger.LogWarning("[Support] SABOTAGE STRIKE failed: " + e.Message);
            return SupportResult.SpawnFailed;
        }
    }
}

internal sealed class RaidAction : ISupportAction
{
    public SupportResult Execute(in SupportContext context)
    {
        try
        {
            SupportResult result = context.Host.StartDirectAction(context.Player, context.Target, context.Power);
            if (result == SupportResult.Accepted)
                try { Visuals.AreaFx.Sweep(Visuals.AreaFx.At(context.Target), DirectAction.Reach, 6f, Visuals.AreaFx.TeamTint, context.Owner); }
                catch (Exception e) { context.Logger.LogDebug("[Support] Direct action visual skipped: " + e.Message); }
            return result;
        }
        catch (Exception e)
        {
            context.Logger.LogWarning("[Support] DIRECT ACTION failed: " + e.Message);
            return SupportResult.SpawnFailed;
        }
    }
}

internal sealed class PrsmAction : ISupportAction
{
    private const float ReleaseAltitude = 12000f;
    private const float ReleaseSpeed = 1500f;

    public SupportResult Execute(in SupportContext context)
    {
        MissileDefinition definition =
            context.Host.Vanilla.Artillery(context.Settings.PrsmDefinitionKey.Value);
        SupportResult gate = SupportTargeting.ReserveStrike(context, definition,
            "[Support] PRSM is unavailable: no non-nuclear ballistic missile definition resolved.", out Vector3 ground);
        if (gate != SupportResult.Accepted) return gate;
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;

        string unique = SupportNaming.Unique("Prsm", context);
        string guide = context.Player != null && context.Player.Aircraft != null
            ? context.Player.Aircraft.UniqueName
            : string.Empty;
        Missile missile = spawner.SpawnSavedMissile(
            definition.unitPrefab,
            (ground + Vector3.up * ReleaseAltitude).ToGlobalPosition(),
            Quaternion.LookRotation(Vector3.down), context.Owner, string.Empty, guide,
            Vector3.down * ReleaseSpeed, unique);
        if (missile == null)
        {
            context.Host.Release(context.Owner, SupportPool.Strike);
            return SupportResult.SpawnFailed;
        }
        missile.SetAimpoint(ground.ToGlobalPosition(), Vector3.zero);
        missile.Arm();
        float tti = StrikeBallistics.TimeOfFlight(
            Vector3.Distance(missile.transform.position, ground),
            missile.GetTopSpeed(ReleaseAltitude, ground.y));
        context.Host.ReportTti(context.RequestId, tti);
        context.Logger.LogInfo("[Support] PRSM released by " + definition.jsonKey +
            (tti >= 0f ? "; time of flight ~" + Mathf.RoundToInt(tti) + " s." : "."));
        context.Host.Run(Expire(context.Host, spawner, context.Owner, missile, 60f));
        return SupportResult.Accepted;
    }

    private static IEnumerator Expire(
        SupportManager host, Spawner spawner, FactionHQ owner, Missile missile, float seconds)
    {
        try
        {
            float deadline = Time.time + seconds;
            while (Time.time < deadline)
            {
                if (missile == null || missile.disabled) break;
                yield return null;
            }
            if (missile != null && !missile.disabled)
                spawner.ServerObjectManager.Destroy(missile.gameObject);
        }
        finally
        {
            host.Release(owner, SupportPool.Strike);
        }
    }
}
