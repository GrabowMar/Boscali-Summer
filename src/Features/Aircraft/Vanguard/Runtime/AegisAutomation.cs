#if !PUBLIC_RELEASE
using System;
using System.Collections.Generic;
using static BoscaliSummer.Core.Diagnostics.AutomationArgs;
using BoscaliSummer.Features.Vanguard.Domain;
using BoscaliSummer.Features.Vanguard.Presentation;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    public static partial class VanguardAutomation
    {
        private const string AegisMount = "VG_Aegis_Pod";

        private static Dictionary<string, object> Snap(Aircraft lead, Unit target, bool press)
        {
            if (lead == null || lead.weaponManager == null) return Failure("VanguardAutomation", "snap", "no friendly aircraft");
            if (!AegisTrigger.HasPods(lead) && !FitAegis(lead))
                return Failure("VanguardAutomation", "snap", AegisMount + " not fitted");
            int before = AegisTrigger.TotalAmmo(lead);
            if (press && lead.countermeasureManager != null)
            {
                SelectAegisCm(lead);
                lead.countermeasureManager.DeployCountermeasure(lead);
            }
            var aegis = new Dictionary<string, object> { ["ammoBefore"] = before, ["ammo"] = AegisTrigger.TotalAmmo(lead) };
            foreach (KeyValuePair<string, int> c in VanguardStats.Counters)
                if (c.Key.StartsWith("aegis.", StringComparison.Ordinal)) aegis[c.Key.Substring(6)] = c.Value;
            if (target != null) aegis["range"] = FastMath.Distance(target.GlobalPosition(), lead.GlobalPosition());
            Dictionary<string, object> state = Status(lead);
            state["aegis"] = aegis;
            return state;
        }

        private static Dictionary<string, object> AegisFit(Aircraft lead, int darts)
        {
            if (lead == null || lead.weaponManager == null) return Failure("VanguardAutomation", "aegisfit", "no friendly aircraft");
            if (!AegisTrigger.HasPods(lead) && !FitAegis(lead) && lead.Networkloadout?.weapons?.Exists(w => w != null && w.jsonKey == AegisMount) != true)
                return Failure("VanguardAutomation", "aegisfit", "no hardpoint set offers " + AegisMount);
            if (darts > 0 && AegisTrigger.HasPods(lead)) AegisTrigger.TrimAircraftDarts(lead, darts);
            return Status(lead);
        }

        private static void SelectAegisCm(Aircraft lead)
        {
            string[] names = new string[8];
            int count = Core.Game.AircraftReadout.CountermeasureOrder(lead, names);
            for (int i = 0; i < count; i++)
            {
                if (names[i] == AegisIntercept.DisplayName)
                {
                    lead.Countermeasures(false, (byte)i);
                    return;
                }
            }
        }

        private static bool FitAegis(Aircraft lead)
        {
            WeaponMount pod = MountOf(AegisMount);
            RuntimeStores.Adopt(lead);
            HardpointSet[] sets = lead.weaponManager.hardpointSets;
            int set = pod == null ? -1 : Array.FindIndex(sets, h => h.weaponOptions.Contains(pod));
            if (set < 0) return false;
            var weapons = new List<WeaponMount>(lead.loadout?.weapons ?? new List<WeaponMount>());
            while (weapons.Count < sets.Length) weapons.Add(null);
            weapons[set] = pod;
            lead.Networkloadout = new NuclearOption.SavedMission.Loadout { weapons = weapons };
            return AegisTrigger.HasPods(lead);
        }
    }
}
#endif
