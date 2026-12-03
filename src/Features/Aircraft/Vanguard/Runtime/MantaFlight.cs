using System;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Features.Vanguard.Domain;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal sealed partial class VanguardFlight
    {
        private const string StrikeRoundKey = "AGM1";
        private const float GroundStrikeWeaponsSeconds = 70f, GroundStrikeTimeout = 110f;
        private static MissileDefinition strikeRound;

        private bool GroundStrike(GlobalPosition pos, Unit objective)
        {
            float now = Time.timeSinceLevelLoad;
            if (!IsGroundTarget(objective) || !Hostile(objective, missile.NetworkHQ) ||
                now - tacticalStartedAt >= GroundStrikeTimeout ||
                !FastMath.InRange(objective.GlobalPosition(), launcher.GlobalPosition(), MantaRules.AiLeash)) return FinishTacticalAssault();

            int left = manta ? MantaRules.Left(archerFired) : 0;
            bool useMissiles = left > 0 && now - tacticalStartedAt < GroundStrikeWeaponsSeconds;
            if (useMissiles) return EngageDrone(pos, objective, RemoraPhase.Engage, left, gunReady: false);

            if (SinceRound(objective, now) < MantaRules.LookSeconds)
                return EngageDrone(pos, objective, RemoraPhase.Engage, 0, gunReady: false);
            return EngageDrone(pos, objective, RemoraPhase.Ram, 0, gunReady: false);
        }

        private void ScanGround(GlobalPosition pos)
        {
            droneScan.Clear();
            FactionHQ mine = missile.NetworkHQ;
            ThreatScan.Inbound(launcher, inbound);
            for (int i = 0; i < inbound.Count; i++)
            {
                Unit shooter = inbound[i].owner;
                if (!IsGroundTarget(shooter) || !Hostile(shooter, mine)) continue;
                float range = FastMath.Distance(shooter.GlobalPosition(), pos);
                if (range <= MantaRules.ShooterRange) droneScan.Add(new DroneTarget { Unit = shooter, Cue = (byte)GroundCue.Shooter, Range = range });
            }
        }

        private static bool IsGroundTarget(Unit unit) => unit != null && !(unit is Aircraft) && !(unit is Missile);

        private static MissileDefinition StrikeRound()
        {
            if (strikeRound != null) return strikeRound;
            if (Encyclopedia.Lookup != null && Encyclopedia.Lookup.TryGetValue(StrikeRoundKey, out UnitDefinition def) &&
                def is MissileDefinition agm && agm.unitPrefab != null && agm.unitPrefab.GetComponent<OpticalSeeker>() != null) return Picked(agm);
            Encyclopedia e = Encyclopedia.i;
            if (e == null) return null;
            MissileDefinition any = null;
            foreach (MissileDefinition m in e.missiles)
            {
                if (m == null || m.unitPrefab == null || m.jsonKey == null || m.jsonKey.StartsWith("VG_", StringComparison.Ordinal) ||
                    m.unitPrefab.GetComponent<OpticalSeeker>() == null) continue;
                if (m.jsonKey.StartsWith("AGM", StringComparison.Ordinal)) return Picked(m);
                if (any == null) any = m;
            }
            return any != null ? Picked(any) : null;
        }

        private static MissileDefinition Picked(MissileDefinition m)
        {
            Plugin.Logger?.LogInfo("[Vanguard] MANTA strike round: " + m.jsonKey);
            return strikeRound = m;
        }
    }
}
