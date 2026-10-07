using System.Collections.Generic;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal static class ThreatScan
    {
        public static void Inbound(Unit host, List<Missile> into)
        {
            into.Clear();
            if (host == null) return;
            List<Unit> units = UnitRegistry.allUnits;
            for (int i = 0; i < units.Count; i++)
                if (units[i] is Missile m && !m.disabled && m.targetID == host.persistentID) into.Add(m);
        }
    }
}
