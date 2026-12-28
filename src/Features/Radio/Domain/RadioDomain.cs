using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Radio.Domain;

internal static class RadioHudCopy
{
    public static string Text(string channel) =>
        string.IsNullOrEmpty(channel) ? "RADIO" : "RADIO · " + channel;

    public static string Detail(string title, bool paused)
    {
        if (!string.IsNullOrEmpty(title)) return paused ? "PAUSED · " + title : title;
        return paused ? "PAUSED" : "DEAD AIR";
    }

    public static float Bar(float progress) => Scalar.IsFinite(progress) ? Scalar.Clamp01(progress) : 0f;
}

internal enum RadioDaypart { Morning, Day, Evening, Night }

internal static class RadioProgramming
{
    private static readonly string[] Republic = { "Republic Dawn", "Open Assembly", "Harbor Voices", "The Night Commons" };
    private static readonly string[] State = { "First Order", "The State Hour", "Evening Directive", "Night Vigil" };
    private static readonly string[] Mercenary = { "First Contract", "Open Frequencies", "Shift Change", "The Long Watch" };
    private static readonly string[] Local = { "Morning Rotation", "Day Rotation", "Evening Rotation", "Night Rotation" };

    public static RadioDaypart DaypartAt(DateTime when)
    {
        int hour = when.Hour;
        if (hour >= 5 && hour < 11) return RadioDaypart.Morning;
        if (hour >= 11 && hour < 17) return RadioDaypart.Day;
        if (hour >= 17 && hour < 22) return RadioDaypart.Evening;
        return RadioDaypart.Night;
    }

    public static string ProgramName(string stationId, DateTime when)
    {
        if (BuiltInStationRules.IsPlaylist(stationId)) return string.Empty;
        string[] shows = stationId == BuiltInStationRules.AgrapolId ? Republic
            : stationId == BuiltInStationRules.MarisId ? State
            : stationId == BuiltInStationRules.BaseId ? Mercenary : Local;
        return shows[(int)DaypartAt(when)];
    }
}

internal enum RadioBand
{
    Fm,
    Air,
    Mw
}

internal static class RadioBands
{
    public const int FmMinKilohertz = 87500;
    public const int FmMaxKilohertz = 108000;
    public const int FmStepKilohertz = 100;
    public const int AirMinKilohertz = 118000;
    public const int AirMaxKilohertz = 136975;
    public const int MwMinKilohertz = 530;
    public const int MwMaxKilohertz = 1700;

    public static string Format(RadioBand band, int kilohertz)
    {
        if (band == RadioBand.Mw)
            return kilohertz.ToString(CultureInfo.InvariantCulture);
        return band == RadioBand.Air
            ? (kilohertz / 1000f).ToString("0.000", CultureInfo.InvariantCulture)
            : (kilohertz / 1000f).ToString("0.0", CultureInfo.InvariantCulture);
    }
}

internal readonly struct RadioDial : IEquatable<RadioDial>
{
    public RadioBand Band { get; }
    public int Kilohertz { get; }

    private RadioDial(RadioBand band, int kilohertz)
    {
        Band = band;
        Kilohertz = kilohertz;
    }

    public static RadioDial Fm(int kilohertz) => new RadioDial(RadioBand.Fm, kilohertz);
    public static RadioDial Mw(int kilohertz) => new RadioDial(RadioBand.Mw, kilohertz);

    public string FrequencyText => RadioBands.Format(Band, Kilohertz);

    public bool Equals(RadioDial other) => Band == other.Band && Kilohertz == other.Kilohertz;
    public override bool Equals(object obj) => obj is RadioDial other && Equals(other);
    public override int GetHashCode() => ((int)Band * 397) ^ Kilohertz;
}

/// <summary>
/// Gives every radio station its frequency: fixed dial positions for the built-in ones and a free FM slot hashed from the
/// folder name for the player's own.
/// </summary>
internal static class RadioDialAllocation
{
    public const int FmSlotCount =
        (RadioBands.FmMaxKilohertz - RadioBands.FmMinKilohertz) / RadioBands.FmStepKilohertz + 1;

    public static bool TryBuiltIn(string stationId, out RadioDial dial)
    {
        switch (stationId)
        {
            case BuiltInStationRules.AgrapolId:
                dial = RadioDial.Fm(88500);
                return true;
            case BuiltInStationRules.MarisId:
                dial = RadioDial.Fm(101900);
                return true;
            case BuiltInStationRules.BaseId:
                dial = RadioDial.Mw(780);
                return true;
            case BuiltInStationRules.BasegameId:
                dial = RadioDial.Fm(94700);
                return true;
            case BuiltInStationRules.HeatId:
                dial = RadioDial.Fm(98100);
                return true;
            case BuiltInStationRules.CustomId:
                dial = RadioDial.Fm(106300);
                return true;
            default:
                dial = default;
                return false;
        }
    }

    public static RadioDial Allocate(string name, HashSet<int> usedSlots)
    {
        usedSlots ??= new HashSet<int>();
        int start = SlotForName(name ?? string.Empty);
        for (int probe = 0; probe < FmSlotCount; probe++)
        {
            int slot = (start + probe) % FmSlotCount;
            if (!usedSlots.Add(slot))
                continue;
            return RadioDial.Fm(RadioBands.FmMinKilohertz + slot * RadioBands.FmStepKilohertz);
        }
        return RadioDial.Fm(RadioBands.FmMinKilohertz);
    }

    public static bool TryFmSlot(RadioDial dial, out int slot)
    {
        if (dial.Band == RadioBand.Fm && dial.Kilohertz >= RadioBands.FmMinKilohertz &&
            dial.Kilohertz <= RadioBands.FmMaxKilohertz &&
            (dial.Kilohertz - RadioBands.FmMinKilohertz) % RadioBands.FmStepKilohertz == 0)
        {
            slot = (dial.Kilohertz - RadioBands.FmMinKilohertz) / RadioBands.FmStepKilohertz;
            return true;
        }
        slot = -1;
        return false;
    }

    private static int SlotForName(string name)
    {
        uint hash = 2166136261u;
        for (int i = 0; i < name.Length; i++)
        {
            hash ^= char.ToLowerInvariant(name[i]);
            hash *= 16777619u;
        }
        return (int)(hash % FmSlotCount);
    }
}

internal static class BuiltInStationRules
{
    public const string AgrapolId = "agrapol-fm";
    public const string MarisId = "maris-network";
    public const string BaseId = "base-broadcast";
    public const string BasegameId = "basegame-radio";
    public const string HeatId = "heat-radio";
    public const string CustomId = "custom-radio";
    public const string RepublicName = "Boscali Republic Radio";
    public const string StateName = "PALA State Radio";
    public const string BaseName = "Base Broadcast";
    public const string BasegameName = "Basegame Radio";
    public const string HeatName = "Heat Radio";
    public const string CustomName = "Custom Radio";

    public static readonly string[] ImportFolderNames =
        { RepublicName, StateName, BaseName };

    public static bool IsBroadcastFolder(string name) =>
        Array.Exists(ImportFolderNames, folder => string.Equals(folder, name, StringComparison.OrdinalIgnoreCase));

    public static bool IsBroadcast(string id) => id == AgrapolId || id == MarisId || id == BaseId;

    public static bool IsPlaylist(string id) => id == BasegameId || id == HeatId || id == CustomId;

    public static int Step(int current, int count, int direction) =>
        count <= 0 ? -1 : (current + System.Math.Sign(direction) + count) % count;
}

internal static class BreakPlan
{
    private static readonly string[] Rotation = { "ad", "news", "ad", "ad", "news" };

    public static bool IsKind(string value) => value == "ad" || value == "news" || value == "song";

    public static IEnumerable<(string Kind, int Pick)> Kinds(int breakIndex)
    {
        int n = System.Math.Max(0, breakIndex);
        string main = Rotation[n % Rotation.Length];
        int perCycle = 0, before = 0;
        for (int i = 0; i < Rotation.Length; i++)
        {
            if (Rotation[i] != main) continue;
            perCycle++;
            if (i < n % Rotation.Length) before++;
        }
        yield return (main, n / Rotation.Length * perCycle + before);
    }
}

internal sealed class RadioTrack
{
    public string Title { get; }
    public string Path { get; }
    public string Extension { get; }

    public RadioTrack(string title, string path, string extension)
    {
        Title = title;
        Path = path;
        Extension = extension;
    }
}

internal sealed class RadioChannel
{
    public string Name { get; }
    public RadioTrack[] Tracks { get; }
    public bool IsLibraryRoot { get; }

    public RadioChannel(string name, RadioTrack[] tracks, bool isLibraryRoot = false)
    {
        Name = name;
        Tracks = tracks;
        IsLibraryRoot = isLibraryRoot;
    }
}

internal sealed class RadioStationTrack
{
    public string Title { get; }
    public string LocalPath { get; }
    public string BroadcastFile { get; }
    public string Extension { get; }

    private RadioStationTrack(string title, string localPath, string extension, string broadcastFile = null)
    {
        Title = title;
        LocalPath = localPath;
        Extension = extension;
        BroadcastFile = broadcastFile;
    }

    public static RadioStationTrack Broadcast(string title, string file) =>
        new RadioStationTrack(title, null, string.IsNullOrEmpty(file) ? ".mp3" : System.IO.Path.GetExtension(file), file);

    public static RadioStationTrack Local(RadioTrack track) =>
        new RadioStationTrack(track.Title, track.Path, track.Extension);
}

internal sealed class RadioStation
{
    public string Id { get; }
    public string Code { get; }
    public string Name { get; }
    public string IconPath { get; }
    public RadioDial Dial { get; }
    public RadioStationTrack[] Tracks { get; }

    public RadioStation(string id, string code, string name, string iconPath, RadioDial dial, RadioStationTrack[] tracks)
    {
        Id = id;
        Code = code;
        Name = name;
        IconPath = iconPath;
        Dial = dial;
        Tracks = tracks;
    }
}
