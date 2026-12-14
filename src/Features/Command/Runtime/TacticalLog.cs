using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Util;
using BoscaliSummer.Features.Command.Presentation.MapUi;

namespace BoscaliSummer.Features.Command.Runtime;

internal static class TacticalLog
{
    private const int MaximumEntries = 120;
    private static readonly List<TacticalLogEntry> entries = new List<TacticalLogEntry>(MaximumEntries + 1);
    private static int revision;
    private static string killCategory;
    private static bool killPlaced;
    private static Vector3 killAt;

    internal static event Action<string> GameLine;

    public static IReadOnlyList<TacticalLogEntry> Entries => entries;
    public static int Revision => revision;

    public static void Radio(string text) => Add(TacticalLogEntry.RadioTraffic, text);

    public static void Radio(string text, float x, float z) =>
        Add(TacticalLogEntry.RadioTraffic, text, placed: float.IsFinite(x) && float.IsFinite(z), x, z);

    internal static void AddAt(string category, string text, float x, float z) =>
        Add(category, text, placed: float.IsFinite(x) && float.IsFinite(z), x, z);

    internal static void Game(string rich)
    {
        string plain = TextClean.Plain(rich).Trim();
        if (plain.Length == 0) return;
        Add(killCategory ?? Classify(plain), plain, killPlaced, killAt.x, killAt.z);
        EndKill();
        GameLine?.Invoke(rich);
        CommandOverlayState.TacticalLog.PublishGameLine(rich);
    }

    internal static void Add(string category, string text, bool placed = false, float x = 0f, float z = 0f)
    {
        text = TextClean.Plain(text).Trim();
        if (text.Length == 0) return;
        if (!placed && TryResolvePlace(text, out float rx, out float rz))
        {
            placed = true;
            x = rx;
            z = rz;
        }
        else if (placed && (!float.IsFinite(x) || !float.IsFinite(z)))
        {
            placed = false;
            x = z = 0f;
        }
        string stamp = MissionTimeSource.TryNow(out float time) ? AvNum.Clock(time) : "--:--";
        entries.Insert(0, new TacticalLogEntry(stamp, category, text, placed, x, z));
        if (entries.Count > MaximumEntries) entries.RemoveAt(entries.Count - 1);
        revision++;
    }

    private static bool TryResolvePlace(string plain, out float x, out float z)
    {
        x = z = 0f;
        int bestLen = 2;
        bool found = false;

        if (WarState.Available)
        {
            IReadOnlyList<WarZoneView> zones = WarState.Snapshot.Zones;
            for (int i = 0; i < zones.Count; i++)
            {
                WarZoneView zone = zones[i];
                string name = zone.Name;
                if (string.IsNullOrEmpty(name) || name.Length <= bestLen) continue;
                if (plain.IndexOf(name, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (!float.IsFinite(zone.X) || !float.IsFinite(zone.Z)) continue;
                bestLen = name.Length;
                x = zone.X;
                z = zone.Z;
                found = true;
            }
        }

        foreach (Airbase airbase in FactionRegistry.airbaseLookup.Values)
        {
            if (airbase == null || airbase.SavedAirbase == null || airbase.center == null) continue;
            string name = airbase.SavedAirbase.DisplayName;
            if (string.IsNullOrEmpty(name)) name = airbase.SavedAirbase.UniqueName;
            if (string.IsNullOrEmpty(name) || name.Length <= bestLen) continue;
            if (plain.IndexOf(name, StringComparison.OrdinalIgnoreCase) < 0) continue;
            GlobalPosition gp = airbase.center.GlobalPosition();
            if (!float.IsFinite(gp.x) || !float.IsFinite(gp.z)) continue;
            bestLen = name.Length;
            x = gp.x;
            z = gp.z;
            found = true;
        }

        return found;
    }

    internal static void BeginKill(PersistentID killedId, KillType type)
    {
        killCategory = type == KillType.Aircraft || type == KillType.Missile ? TacticalLogEntry.Air : TacticalLogEntry.Ground;
        GameManager.GetLocalHQ(out FactionHQ hq);
        killPlaced = UnitRegistry.TryGetPersistentUnit(killedId, out PersistentUnit victim) && victim.unit != null &&
                     MapUiAccess.TryPosition(victim.unit, hq, out killAt);
    }

    internal static void EndKill()
    {
        killCategory = null;
        killPlaced = false;
    }

    internal static void Reset()
    {
        entries.Clear();
        EndKill();
        revision++;
    }

    private static readonly string[] AirWords = { " shot down ", " intercepted ", " crashed", " was rescued by ", " was captured by " };
    private static readonly string[] GroundWords = { " destroyed", " demolished ", " sank", " collapsed" };

    private static string Classify(string plain)
    {
        int colon = plain.IndexOf(": ", StringComparison.Ordinal);
        if (colon > 0 && colon < 40) return TacticalLogEntry.RadioTraffic;
        if (Has(plain, AirWords)) return TacticalLogEntry.Air;
        return Has(plain, GroundWords) ? TacticalLogEntry.Ground : TacticalLogEntry.News;
    }

    private static bool Has(string line, string[] words)
    {
        foreach (string word in words)
            if (line.IndexOf(word, StringComparison.OrdinalIgnoreCase) > 0) return true;
        return false;
    }
}
