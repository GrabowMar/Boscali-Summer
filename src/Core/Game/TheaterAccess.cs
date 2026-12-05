using System;
using UnityEngine;

namespace BoscaliSummer.Core.Game;

internal static class TheaterFrame
{
    private static readonly Vector2 Default = new Vector2(163840f, 81920f);
    private static Vector2 cached = Default;
    private static bool resolved;

    public static void Invalidate() => resolved = false;

    public static Vector2 Resolve(DynamicMap map = null)
    {
        if (resolved) return cached;
        resolved = true;
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        MapSettings settings = level != null ? level.LoadedMapSettings : null;
        cached = settings != null && settings.MapSize.x > 1000f && settings.MapSize.y > 1000f ? settings.MapSize : Default;
        return cached;
    }
}

internal static class HostileContact
{
    internal static bool TryRead(FactionHQ hq, Unit unit, float now, out GlobalPosition position)
    {
        position = default;
        if (hq == null || unit == null || hq.trackingDatabase == null) return false;
        if (!hq.trackingDatabase.TryGetValue(unit.persistentID, out TrackingInfo info) || info == null) return false;
        if (!(now - info.lastSpottedTime <= ContactWindow.FreshSeconds)) return false;
        position = info.lastKnownPosition;
        return true;
    }
}

internal static class PortraitFactions
{
    public static int Of(FactionHQ hq) => hq != null ? Of(hq.faction) : -1;

    public static int Of(Faction faction)
    {
        if (faction == null) return -1;
        string tag = (faction.factionTag ?? string.Empty).Trim();
        if (tag.Equals("BDF", StringComparison.OrdinalIgnoreCase)) return 0;
        if (tag.Equals("PALA", StringComparison.OrdinalIgnoreCase)) return 1;
        string name = (faction.factionName ?? string.Empty) + " " + (faction.factionExtendedName ?? string.Empty);
        if (name.Contains("Boscali", StringComparison.OrdinalIgnoreCase)) return 0;
        if (name.Contains("Primeva", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("PALA", StringComparison.OrdinalIgnoreCase)) return 1;
        return -1;
    }

    public static int Local => GameAccess.TryGetLocalFaction(out FactionHQ hq) ? Of(hq) : -1;

    public static int OpposingLocal
    {
        get
        {
            if (!GameAccess.TryGetLocalFaction(out FactionHQ own)) return -1;
            int ownFaction = Of(own);
            if (ownFaction < 0) return -1;
            int result = -1, inspected = 0;
            foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
            {
                if (++inspected > 16) return -1;
                if (hq == null || hq == own || hq.faction == null ||
                    FactionHelper.EmptyOrNoFactionOrNeutral(hq.faction.factionName)) continue;
                int faction = Of(hq);
                if (faction < 0 || faction == ownFaction || (result >= 0 && result != faction)) return -1;
                result = faction;
            }
            return result;
        }
    }
}

internal struct WingPilotRecord
{
    public string Name;
    public string Callsign;
    public string DialogueTag;
    public string Background;
    public int Persona;
    public int Xp;
    public int Kills;
    public int Sorties;
    public bool HasPortrait;
    public int Body;
    public int Face;
    public int Hair;
    public int Uniform;
    public int Accessory;
    public int Backdrop;
    public Sprite File;
}
