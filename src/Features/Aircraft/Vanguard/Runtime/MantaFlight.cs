using System;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Features.Vanguard.Domain;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal sealed partial class VanguardFlight
    {
        private const string StrikeRoundKey = "AGM1";
        private static MissileDefinition strikeRound;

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
                any = any ?? m;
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
