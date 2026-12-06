using System;
using System.Collections;
using System.Collections.Generic;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Visuals;

namespace BoscaliSummer.Features.Support.Runtime.Actions;

internal sealed class ElintAction : ISupportAction
{
    public SupportResult Execute(in SupportContext context)
    {
        try
        {
            int contacts = ReconAction.Reveal(context.Owner, context.Target,
                context.Settings.ElintRadius.Value * context.Power, context.Logger, RevealFilter.Emitters);
            context.Host.ReportContacts(context.RequestId, contacts);
            try { Visuals.AreaFx.Pulse(Visuals.AreaFx.At(context.Target), context.Settings.ElintRadius.Value * context.Power, context.Owner); }
            catch (Exception e) { context.Logger.LogDebug("[Support] ELINT pulse visual skipped: " + e.Message); }
            return SupportResult.Accepted;
        }
        catch (Exception e)
        {
            context.Logger.LogWarning("[Support] ELINT sweep failed: " + e.Message);
            return SupportResult.SpawnFailed;
        }
    }
}

internal sealed class EmpAction : ISupportAction
{
    private const float ReleaseAltitude = 15000f;
    private const float ReleaseSpeed = 2000f;
    private const float DischargeDelay = SupportEffectPolicy.EmpDelay;
    private const float JamAmount = 1000f;

    public SupportResult Execute(in SupportContext context)
    {
        MissileDefinition definition =
            context.Host.Vanilla.Artillery(context.Settings.ArtilleryDefinitionKey.Value);
        SupportResult gate = SupportTargeting.ReserveStrike(context, definition,
            "[Support] EMP shock is unavailable: no missile definition resolved.", out Vector3 ground);
        if (gate != SupportResult.Accepted) return gate;
        float radius = Mathf.Min(context.Settings.EmpRadius.Value * context.Power, SupportEffectPolicy.MaxEmpRadius);
        float duration = CyberService.ExploitDuration(context.Owner, SupportEffectPolicy.EmpDuration * context.Power, 60f);
        context.Logger.LogInfo("[Support] EMP airburst using " + definition.jsonKey +
                               " at " + ground.y.ToString("F0") + " m AGL-local, burst +" +
                               SupportEffectPolicy.EmpBurstAltitude.ToString("F0") + " m");

        context.Host.Run(Discharge(context.Host, context.Player, context.Owner, definition, ground,
            radius, duration, JamAmount * context.Power, SupportEffectPolicy.EmpName(SupportNaming.Unique("Emp", context), radius)));
        return SupportResult.Accepted;
    }

    private static IEnumerator Discharge(
        SupportManager host, Player player, FactionHQ owner, MissileDefinition definition,
        Vector3 target, float radius, float duration, float jamAmount, string unique)
    {
        Missile missile = null;
        GlobalPosition targetGlobal = target.ToGlobalPosition();
        Vector3 dropPoint = target + Vector3.up * ReleaseAltitude;

        try
        {
            Spawner spawner = NetworkSceneSingleton<Spawner>.i;
            if (spawner != null && owner != null)
            {
                string guide = player != null && player.Aircraft != null
                    ? player.Aircraft.UniqueName
                    : string.Empty;
                missile = spawner.SpawnSavedMissile(
                    definition.unitPrefab,
                    dropPoint.ToGlobalPosition(),
                    Quaternion.LookRotation(Vector3.down), owner, string.Empty, guide,
                    Vector3.down * ReleaseSpeed, unique);
                if (missile != null)
                {
                    missile.SetAimpoint(target.ToGlobalPosition(), Vector3.zero);
                    missile.Arm();
                }
            }

            yield return new WaitForSeconds(DischargeDelay);
            target = targetGlobal.ToLocalPosition();

            Vector3 burstPoint = target + Vector3.up * SupportEffectPolicy.EmpBurstAltitude;

            if (missile != null && !missile.disabled)
            {
                missile.transform.position = burstPoint;
                if (missile.rb != null) missile.rb.position = burstPoint;
                missile.Detonate(Vector3.up, false, false);
            }

            float radiusSquared = radius * radius;
            float elapsed = 0f;
            int cursor = 0;
            var tickWait = new WaitForSeconds(0.25f);

            while (elapsed < duration)
            {
                target = targetGlobal.ToLocalPosition();
                List<Unit> units = UnitRegistry.allUnits;
                if (units != null)
                {
                    int count = units.Count;
                    int examined = Mathf.Min(128, count);
                    for (int i = 0; i < examined; i++)
                    {
                        if (cursor >= count) cursor = 0;
                        Unit unit = units[cursor++];
                        if (unit == null || unit.disabled) continue;
                        if (unit.NetworkHQ == null || unit.NetworkHQ == owner) continue;

                        float dx = unit.transform.position.x - target.x;
                        float dz = unit.transform.position.z - target.z;
                        if (dx * dx + dz * dz > radiusSquared) continue;
                        if (unit.transform.position.y > Datum.LocalSeaY + 25000f) continue;

                        float field = SupportEffectPolicy.EmpField(dx, dz, radius);
                        if (elapsed > duration * (0.35f + 0.65f * field)) continue;

                        unit.Jam(new Unit.JamEventArgs
                        {
                            jammingUnit = player != null ? player.Aircraft : null,
                            jamAmount = jamAmount
                        });

                        if (unit is Aircraft ac && elapsed < 0.5f)
                            CockpitEmpDisruption.TriggerForPlayer(ac, Mathf.Lerp(0.5f, 1.5f, field));
                    }
                }

                if (elapsed < 0.5f)
                    CockpitEmpDisruption.CheckLocalDisruption(burstPoint, radius, owner);

                yield return tickWait;
                elapsed += 0.25f;
            }
        }
        finally
        {
            host.Release(owner, SupportPool.Strike);
        }
    }
}

internal sealed class FlareMissileAction : ISupportAction
{
    private const float ReleaseAltitude = 6000f;
    private const float ReleaseSpeed = 1200f;

    public SupportResult Execute(in SupportContext context)
    {
        MissileDefinition definition =
            context.Host.Vanilla.Artillery(context.Settings.ArtilleryDefinitionKey.Value);
        SupportResult gate = SupportTargeting.ReserveStrike(context, definition,
            "[Support] Flare Barrage unavailable: no missile definition resolved.", out Vector3 ground);
        if (gate != SupportResult.Accepted) return gate;

        float radius = Mathf.Min(context.Settings.FlareBarrageRadius.Value * context.Power, 15000f);
        int count = Mathf.Clamp(PerkPower.Count(context.Settings.FlareBarrageCount.Value, context.Power), 12, 64);
        float duration = CyberService.ExploitDuration(context.Owner, context.Settings.FlareBarrageDuration.Value * context.Power, 45f);

        string unique = SupportEffectPolicy.FlareName(SupportNaming.Unique("Flare", context), radius, duration, count);

        context.Logger.LogInfo($"[Support] Flare Barrage using {definition.jsonKey} onto {ground} (radius: {radius:F0}m, duration: {duration:F0}s).");
        context.Host.Run(Launch(context.Host, context.Player, context.Owner, definition, ground, radius, duration, count, unique));
        return SupportResult.Accepted;
    }

    private static IEnumerator Launch(
        SupportManager host, Player player, FactionHQ owner, MissileDefinition definition,
        Vector3 ground, float radius, float duration, int flareCount, string unique)
    {
        Missile missile = null;
        Vector3 launchPoint = ground + Vector3.up * ReleaseAltitude;
        Vector3 launchVelocity = Vector3.down * ReleaseSpeed;
        Quaternion launchRot = Quaternion.LookRotation(Vector3.down);

        try
        {
            Spawner spawner = NetworkSceneSingleton<Spawner>.i;
            if (spawner != null && owner != null)
            {
                string guide = player != null && player.Aircraft != null
                    ? player.Aircraft.UniqueName
                    : string.Empty;

                missile = spawner.SpawnSavedMissile(
                    definition.unitPrefab,
                    launchPoint.ToGlobalPosition(),
                    launchRot, owner, string.Empty, guide,
                    launchVelocity, unique);

                if (missile != null)
                {
                    missile.SetAimpoint(ground.ToGlobalPosition(), Vector3.zero);
                    missile.Arm();
                    FlareMissileFlightTracker.Track(missile, ground, radius, duration, flareCount);
                }
            }

            float timeout = Time.time + (ReleaseAltitude / ReleaseSpeed) + 3.0f;
            while (missile != null && !missile.disabled && Time.time < timeout)
                yield return null;

            if (missile != null && !missile.disabled)
            {
                try { missile.Detonate(Vector3.up, false, false); }
                catch (Exception ex) { ModLog.WarnOnce("Support.FlareBarrage.Detonate", ex); }
            }
        }
        finally
        {
            host.Release(owner, SupportPool.Strike);
        }
    }
}

internal sealed class FlareMissileFlightTracker : MonoBehaviour
{
    public static void Track(Missile missile, Vector3 targetGround, float radius, float duration, int flareCount)
    {
        if (missile == null) return;
        var tracker = missile.gameObject.AddComponent<FlareMissileFlightTracker>();
        tracker.missile = missile;
        tracker.owner = missile.NetworkHQ;
        tracker.targetGround = targetGround;
        tracker.Radius = radius;
        tracker.Duration = duration;
        tracker.FlareCount = flareCount;
        tracker.timeout = Time.time + 8.5f;
    }

    public float Radius { get; private set; }
    public float Duration { get; private set; }
    public int FlareCount { get; private set; }

    private Missile missile;
    private FactionHQ owner;
    private Vector3 targetGround;
    private float timeout;
    private bool hasDetonated;

    public void MarkDetonated() => hasDetonated = true;

    private void Update()
    {
        if (hasDetonated) return;

        if (missile == null || missile.disabled || Time.time >= timeout)
        {
            TriggerDetonation();
            return;
        }

        if (Vector3.Distance(transform.position, targetGround) <= 35f)
            TriggerDetonation();
    }

    public void TriggerDetonation()
    {
        if (hasDetonated) return;
        hasDetonated = true;

        Vector3 impactPos = transform.position;
        if (impactPos.y < Datum.LocalSeaY + 5f)
            impactPos = new Vector3(impactPos.x, Datum.LocalSeaY + 10f, impactPos.z);

        if (missile != null && !missile.disabled)
        {
            try { missile.Detonate(Vector3.up, false, false); }
            catch (Exception ex) { ModLog.WarnOnce("Support.FlareTracker.Detonate", ex); }
        }

        FlareMissileBurstVisuals.TriggerBarrage(impactPos, Radius, Duration, FlareCount, owner);
    }

    private void OnDestroy() => hasDetonated = true;
}

internal sealed class CruiseAction : ISupportAction
{
    private const float ReleaseAltitude = 2500f;
    private const float Standoff = 8000f;
    private const float LateralStep = 400f;

    public SupportResult Execute(in SupportContext context)
    {
        MissileDefinition definition =
            context.Host.Vanilla.Cruise(context.Settings.CruiseDefinitionKey.Value);
        if (definition == null || definition.unitPrefab == null)
        {
            context.Logger.LogWarning("[Support] Cruise is unavailable: no non-nuclear cruise missile definition resolved.");
            return SupportResult.CapabilityUnavailable;
        }
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner == null) return SupportResult.CapabilityUnavailable;
        if (!SupportTargeting.TryMapPoint(context.Target, out Vector3 ground))
            return SupportResult.InvalidTarget;
        Vector3 origin = ground + Vector3.forward * Standoff;
        if (SupportTargeting.TryOrigin(context.Player, out Vector3 player))
        {
            if (Vector3.Distance(player, ground) > SupportTargeting.MaxRange(context))
                return SupportResult.OutOfRange;
            origin = player;
        }
        int salvo = PerkPower.Count(Mathf.Clamp(context.Settings.CruiseSalvo.Value, 1, 8), context.Power, 8);
        int live = CountLive(context.Owner);
        if (live + salvo > Mathf.Max(1, context.Settings.CruiseLiveCap.Value))
        {
            context.Logger.LogInfo("[Support] Cruise refused: " + live + " alive, cap " +
                context.Settings.CruiseLiveCap.Value + ".");
            return SupportResult.RateLimited;
        }
        if (!context.Host.TryReserve(context.Owner, SupportPool.Strike)) return SupportResult.Busy;

        Vector3 approach = Approach(ground, origin);
        Vector3 lateral = new Vector3(-approach.z, 0f, approach.x);
        string unique = SupportNaming.Unique("Cruise", context);
        string guide = context.Player != null && context.Player.Aircraft != null
            ? context.Player.Aircraft.UniqueName
            : string.Empty;
        Missile first = SpawnOne(spawner, definition, context.Owner, guide, ground, approach, lateral,
            0, salvo, unique);
        if (first == null)
        {
            context.Host.Release(context.Owner, SupportPool.Strike);
            return SupportResult.SpawnFailed;
        }
        float tti = StrikeBallistics.TimeOfFlight(
            Vector3.Distance(first.transform.position, ground),
            first.GetTopSpeed(ReleaseAltitude, ground.y));
        context.Host.ReportTti(context.RequestId, tti);
        context.Host.TrackCruiseStrike(context.RequestId, PlayerIdentity.Of(context.Player),
            context.Owner, ground.ToGlobalPosition(), first);
        context.Logger.LogInfo("[Support] Cruise salvo of " + salvo + " released by " +
            definition.jsonKey + (tti >= 0f ? "; time of flight ~" + Mathf.RoundToInt(tti) + " s." : "."));
        context.Host.Run(Finish(context.Host, spawner, definition, context.Owner, guide, ground,
            approach, lateral, salvo, unique, first, PlayerIdentity.Of(context.Player), context.RequestId));
        return SupportResult.Accepted;
    }

    private static Vector3 Approach(Vector3 target, Vector3 origin)
    {
        Vector3 approach = target - origin;
        approach.y = 0f;
        if (approach.sqrMagnitude < 1f) approach = Vector3.forward;
        approach.Normalize();
        return approach;
    }

    private static Missile SpawnOne(
        Spawner spawner, MissileDefinition definition, FactionHQ owner, string guide,
        Vector3 target, Vector3 approach, Vector3 lateral, int index, int salvo, string unique)
    {
        Vector3 release = target - approach * Standoff + lateral * ((index - (salvo - 1) * 0.5f) * LateralStep);
        release.y = target.y + ReleaseAltitude;
        Missile missile = spawner.SpawnSavedMissile(
            definition.unitPrefab,
            release.ToGlobalPosition(),
            Quaternion.LookRotation(approach), owner, string.Empty, guide,
            approach * 300f, unique + ":" + index);
        if (missile == null) return null;
        missile.SetAimpoint(target.ToGlobalPosition(), Vector3.zero);
        missile.Arm();
        return missile;
    }

    private static int CountLive(FactionHQ owner)
    {
        if (owner == null) return 0;
        List<Missile> registry = owner.GetCruiseMissiles();
        if (registry == null) return 0;
        int live = 0;
        for (int i = 0; i < registry.Count; i++)
            if (registry[i] != null && !registry[i].disabled) live++;
        return live;
    }

    private static IEnumerator Finish(
        SupportManager host, Spawner spawner, MissileDefinition definition, FactionHQ owner,
        string guide, Vector3 target, Vector3 approach, Vector3 lateral, int salvo,
        string unique, Missile first, ulong requesterId, int requestId)
    {
        try
        {
            var stepWait = new WaitForSeconds(0.8f);
            var missiles = new Missile[salvo];
            missiles[0] = first;
            for (int i = 1; i < salvo; i++)
            {
                yield return stepWait;
                if (spawner == null || owner == null) break;
                missiles[i] = SpawnOne(spawner, definition, owner, guide, target, approach,
                    lateral, i, salvo, unique);
                if (missiles[i] != null) host.AddCruiseMissile(requesterId, requestId, missiles[i]);
            }
            float deadline = Time.time + 180f;
            while (Time.time < deadline)
            {
                bool flying = false;
                for (int i = 0; i < missiles.Length; i++)
                    flying |= missiles[i] != null && !missiles[i].disabled;
                if (!flying) break;
                yield return null;
            }
            for (int i = 0; i < missiles.Length; i++)
                if (missiles[i] != null && !missiles[i].disabled)
                    spawner.ServerObjectManager.Destroy(missiles[i].gameObject);
        }
        finally
        {
            host.Release(owner, SupportPool.Strike);
        }
    }
}

internal sealed class CyberPerkAction : ISupportAction
{
    private readonly SupportActionId package;

    public CyberPerkAction(SupportActionId package) => this.package = package;

    public SupportResult Execute(in SupportContext context)
    {
        try
        {
            float bonus = package == SupportActionId.CyberSamNetDown ? PerkPower.SamNetDuration(1f, context.Host.Facts(context.Owner).HeldEnemyNodes) : 1f;
            if (!context.Host.StartCyberPerk(context.Owner, package, context.Target, context.Power, bonus)) return SupportResult.CapabilityUnavailable;
            try
            {
                if (Domain.Cyber.CyberPackages.TryOfAction(package, out Domain.Cyber.PackageDef def))
                    Visuals.AreaFx.Jam(Visuals.AreaFx.At(context.Target), def.Radius * context.Power, def.Seconds * context.Power * bonus,
                        package == SupportActionId.CyberSamNetDown ? Visuals.AreaFx.SamTint : Visuals.AreaFx.BlindTint, context.Owner);
            }
            catch (Exception e) { context.Logger.LogDebug("[Support] Jam dome visual skipped: " + e.Message); }
            return SupportResult.Accepted;
        }
        catch (Exception e)
        {
            context.Logger.LogWarning("[Support] CYBER perk failed: " + e.Message);
            return SupportResult.SpawnFailed;
        }
    }
}

internal sealed class SiphonAction : ISupportAction
{
    public SupportResult Execute(in SupportContext context)
    {
        try
        {
            SupportResult result = context.Host.StartSiphon(context.Owner, context.Power, out int taken);
            if (result != SupportResult.Accepted) return result;
            context.Host.ReportContacts(context.RequestId, taken);
            return SupportResult.Accepted;
        }
        catch (Exception e)
        {
            context.Logger.LogWarning("[Support] SIPHON failed: " + e.Message);
            return SupportResult.SpawnFailed;
        }
    }
}
