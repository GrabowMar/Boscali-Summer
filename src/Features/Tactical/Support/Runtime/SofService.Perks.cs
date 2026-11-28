using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Sof;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal sealed partial class SofService
    {
        internal const float PerkReconRadius = 2000f, PerkReconSeconds = 300f;

        internal const float PerkSabotageReach = 1000f;

        private bool HasLiveCamp(FactionSof f) => f != null && f.Camps != null && f.Camps.LiveCount() > 0;

        internal SupportResult PerkRecon(FactionHQ owner, GlobalPosition at, float power)
        {
            if (!GameAccess.IsServer() || owner == null || !factions.TryGetValue(owner, out FactionSof f) || !HasLiveCamp(f)) return SupportResult.NoCamp;
            StartReveal(f, (float)at.x, (float)at.z, PerkReconRadius * power, PerkReconSeconds * power);
            return SupportResult.Accepted;
        }

        internal SupportResult PerkSabotage(FactionHQ owner, GlobalPosition at, float power, out bool succeeded)
        {
            succeeded = false;
            if (!GameAccess.IsServer() || owner == null || !factions.TryGetValue(owner, out FactionSof f) || !HasLiveCamp(f)) return SupportResult.NoCamp;
            FillEnemyAnchors(f);
            Unit best = null;
            AnchorSub bestSub = AnchorSub.Uplink;
            float bestSq = PerkSabotageReach * PerkSabotageReach;
            for (int i = 0; i < enemyAnchors.Count; i++)
            {
                Unit unit = enemyAnchors[i].Value;
                if (unit == null || unit.disabled || UplinkSpawner.Down(unit, unit.NetworkHQ)) continue;
                GlobalPosition p = unit.transform.position.ToGlobalPosition();
                float dx = (float)(p.x - at.x), dz = (float)(p.z - at.z);
                float sq = dx * dx + dz * dz;
                if (sq > bestSq) continue;
                bestSq = sq; best = unit; bestSub = enemyAnchors[i].Key;
            }
            if (best == null) return SupportResult.NoAnchor;
            float odds = PerkPower.SabotageOdds(power, f.Camps.LiveCount());
            if (f.Rng.NextDouble() >= odds)
            {
                Plugin.Logger?.LogInfo("[Support.Sof] " + f.Owner.name + " SABOTAGE STRIKE failed its roll (" + Mathf.RoundToInt(odds * 100f) + " %).");
                return SupportResult.Accepted;
            }
            succeeded = SabotageUnit(f, bestSub, best);
            return succeeded ? SupportResult.Accepted : SupportResult.SpawnFailed;
        }

        internal SupportResult PerkDirectAction(Player pilot, GlobalPosition at, float power)
        {
            FactionHQ owner = pilot != null ? pilot.HQ : null;
            ulong op = PlayerIdentity.Of(pilot);
            if (!GameAccess.IsServer() || owner == null || op == PlayerIdentity.None || !factions.TryGetValue(owner, out FactionSof f)) return SupportResult.NoReadyTeam;
            SofDesk desk = f.Desk;
            if (!desk.TryReadyTeam(op, out int slot)) return SupportResult.NoReadyTeam;
            if (!DirectAction.TryNearest(desk.Visible, t => HighValue(f, t), (float)at.x, (float)at.z, out SofTarget target)) return SupportResult.NoHighValue;
            int odds = DirectAction.OddsPercent(power, desk.Afield);
            SofResult result = desk.Raid(op, slot, target, DirectAction.Seconds(power), odds);
            if (!result.Ok) return SupportResult.NoReadyTeam;
            Plugin.Logger?.LogInfo("[Support.Sof] " + f.Owner.name + " " + SofRules.Callsign(slot) + " DIRECT ACTION on " + SofWords.Target(target.Kind, target.Sub, target.Id) + ": " +
                Mathf.RoundToInt(DirectAction.Seconds(power)) + " s, " + odds + " %.");
            return SupportResult.Accepted;
        }

        private static bool HighValue(FactionSof f, SofTarget t)
        {
            if (t.Kind == TargetKind.Anchor) return true;
            if (t.Kind != TargetKind.Ground || !f.Obs.TryUnit(t.Key, out Unit unit) || unit.disabled) return false;
            return unit.definition is VehicleDefinition d && (d.vehicleType == VehicleType.RDR || d.vehicleType == VehicleType.R_SAM || d.vehicleType == VehicleType.IR_SAM);
        }
    }
}
