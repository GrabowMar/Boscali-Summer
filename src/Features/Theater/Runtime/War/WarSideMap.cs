using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Features.Theater.Runtime.War;

internal sealed class WarSideMap
{
    private readonly Dictionary<string, byte> sideByName = new Dictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<byte, string> nameBySide = new Dictionary<byte, string>(8);
    private readonly List<string> extraNames = new List<string>(8);

    internal WarSideMap()
    {
        ResetDefaults();
    }

    internal void Clear()
    {
        sideByName.Clear();
        nameBySide.Clear();
        extraNames.Clear();
        ResetDefaults();
    }

    internal void Refresh()
    {
        extraNames.Clear();
        var hqs = FactionRegistry.GetAllHQs();
        if (hqs != null)
        {
            foreach (FactionHQ hq in hqs)
            {
                if (hq == null || hq.faction == null) continue;
                string name = hq.faction.factionName;
                if (FactionHelper.EmptyOrNoFactionOrNeutral(name)) continue;
                if (string.Equals(name, FactionHelper.Boscali, StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(name, FactionHelper.Primeva, StringComparison.OrdinalIgnoreCase)) continue;
                if (!ContainsIgnoreCase(extraNames, name))
                    extraNames.Add(name);
            }
        }

        extraNames.Sort(StringComparer.OrdinalIgnoreCase);
        ResetDefaults();
        byte nextSide = 3;
        for (int i = 0; i < extraNames.Count && nextSide < byte.MaxValue; i++)
        {
            string name = extraNames[i];
            sideByName[name] = nextSide;
            nameBySide[nextSide] = name;
            nextSide++;
        }
    }

    internal byte SideOf(FactionHQ hq)
    {
        if (hq == null || hq.faction == null) return 0;
        string name = hq.faction.factionName;
        if (FactionHelper.EmptyOrNoFactionOrNeutral(name)) return 0;
        if (sideByName.TryGetValue(name, out byte side)) return side;
        Refresh();
        return sideByName.TryGetValue(name, out side) ? side : (byte)0;
    }

    internal string NameOf(byte side) =>
        nameBySide.TryGetValue(side, out string name) ? name : "Faction " + side;

    private void ResetDefaults()
    {
        sideByName.Clear();
        nameBySide.Clear();
        sideByName[FactionHelper.NEUTRAL_FACTION] = 0;
        sideByName[FactionHelper.NO_FACTION] = 0;
        sideByName[FactionHelper.Boscali] = 1;
        sideByName[FactionHelper.Primeva] = 2;
        nameBySide[0] = FactionHelper.NEUTRAL_FACTION;
        nameBySide[1] = FactionHelper.Boscali;
        nameBySide[2] = FactionHelper.Primeva;
    }

    private static bool ContainsIgnoreCase(List<string> list, string value)
    {
        for (int i = 0; i < list.Count; i++)
            if (string.Equals(list[i], value, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }
}
