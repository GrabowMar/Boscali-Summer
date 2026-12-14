using System.Text;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

internal readonly struct MfdRailEntry
{
    public MfdRailEntry(string code, string name, AvIcon glyph, MfdRailGroup group, int place)
    {
        Code = code;
        Name = name;
        Glyph = glyph;
        Group = group;
        Rank = (int)group * 100 + place;
    }

    public readonly string Code;
    public readonly string Name;
    public readonly AvIcon Glyph;
    public readonly MfdRailGroup Group;

    public readonly int Rank;

    public bool HasName => !string.IsNullOrEmpty(Name);
}

internal static class MfdRailCatalog
{
    private const int MaxCodeLength = 8;

    private const AvIcon NeutralGlyph = AvIcon.ListDetails;

    public static MfdRailEntry For(string label)
    {
        string code = Sanitise(label, MaxCodeLength);
        switch (code)
        {
            case "WMC":
            case "WING": return new MfdRailEntry(code, MfdStrings.Rail.Wing, AvIcon.Formation, MfdRailGroup.Sortie, 0);
            case "PILOT":
            case "SQD": return new MfdRailEntry(code, MfdStrings.Rail.Pilot, AvIcon.Pilot, MfdRailGroup.Sortie, 1);
            case "STR":
            case "THEATER": return new MfdRailEntry(code, MfdStrings.Rail.Theater, AvIcon.Flag, MfdRailGroup.War, 0);
            case "MIS":
            case "MISSIONS": return new MfdRailEntry(code, MfdStrings.Rail.Missions, AvIcon.Clipboard, MfdRailGroup.War, 1);
            case "OPS": return new MfdRailEntry(code, MfdStrings.Rail.Ops, AvIcon.CallDown, MfdRailGroup.War, 2);
            case "FAC":
            case "FACTION": return new MfdRailEntry(code, MfdStrings.Rail.Faction, AvIcon.Shield, MfdRailGroup.War, 3);
            case "EVN":
            case "EVENTS": return new MfdRailEntry(code, "Events", AvIcon.Broadcast, MfdRailGroup.War, 4);
            case "BDF": return new MfdRailEntry(code, MfdStrings.Rail.BoscaliHq, AvIcon.Shield, MfdRailGroup.War, 5);
            case "PALA": return new MfdRailEntry(code, MfdStrings.Rail.PalaHq, AvIcon.Shield, MfdRailGroup.War, 6);
            case "COM":
            case "COMMS": return new MfdRailEntry(code, MfdStrings.Rail.Comms, AvIcon.Headset, MfdRailGroup.Map, 0);
            case "MAP": return new MfdRailEntry(code, MfdStrings.Rail.Map, AvIcon.Map2, MfdRailGroup.Map, 1);
            case "TGT":
            case "TARGETS": return new MfdRailEntry(code, MfdStrings.Rail.Targets, AvIcon.Target, MfdRailGroup.Map, 2);
            case "DRN":
            case "DRONES": return new MfdRailEntry(code, MfdStrings.Rail.Drones, AvIcon.Drone, MfdRailGroup.Map, 3);
            case "SET":
            case "SETTINGS": return new MfdRailEntry(code, MfdStrings.Rail.Settings, AvIcon.AdjustmentsHorizontal, MfdRailGroup.System, 0);
            case "ENV":
            case "WEATHER": return new MfdRailEntry(code, MfdStrings.Rail.Weather, AvIcon.Cloud, MfdRailGroup.System, 1);
            case "RAD":
            case "RADIO": return new MfdRailEntry(code, MfdStrings.Rail.Radio, AvIcon.Radio, MfdRailGroup.System, 2);
            case "HUD":
            case "MFD":
            case "DISPLAY": return new MfdRailEntry(code, MfdStrings.Rail.Display, AvIcon.Focus2, MfdRailGroup.System, 3);
            case "ENC":
            case "CODEX":
            case "ENCYC": return new MfdRailEntry(code, "Encyclopedia", AvIcon.Database, MfdRailGroup.Aux, 0);
            case "MISC": return new MfdRailEntry(code, MfdStrings.Rail.Misc, AvIcon.Skull, MfdRailGroup.Aux, 1);
        }

        MfdPage page = MfdPages.Find(code);
        if (page != null && page.Rail.Name != null)
            return new MfdRailEntry(code, PrettyName(page.Rail.Name), page.Rail.Glyph, page.Rail.Group, page.Rail.Place);

        return new MfdRailEntry(code, PrettyName(code), NeutralGlyph, MfdRailGroup.Aux, 10);
    }

    public static bool OffRail(string code) => false;

    public static string GroupName(MfdRailGroup group)
    {
        switch (group)
        {
            case MfdRailGroup.Sortie: return MfdStrings.Rail.Sortie;
            case MfdRailGroup.War: return MfdStrings.Rail.War;
            case MfdRailGroup.Map: return MfdStrings.Rail.MapUpper;
            case MfdRailGroup.System: return MfdStrings.Rail.System;
            default: return MfdStrings.Rail.MiscUpper;
        }
    }

    private static string PrettyName(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return "";
        var sb = new StringBuilder(raw.Length);
        bool wordStart = true;
        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            if (char.IsWhiteSpace(c))
            {
                sb.Append(' ');
                wordStart = true;
                continue;
            }
            sb.Append(wordStart ? char.ToUpperInvariant(c) : char.ToLowerInvariant(c));
            wordStart = false;
        }
        return sb.ToString();
    }

    public static string Sanitise(string text, int maxLength)
    {
        if (string.IsNullOrEmpty(text) || maxLength <= 0) return "";

        var builder = new StringBuilder(maxLength);
        bool pendingSpace = false;

        for (int i = 0; i < text.Length && builder.Length < maxLength; i++)
        {
            char c = text[i];

            if (char.IsWhiteSpace(c))
            {
                pendingSpace = builder.Length > 0;
                continue;
            }

            if (c == '<' || c == '>' || char.IsControl(c)) continue;

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
                if (builder.Length >= maxLength) break;
            }

            builder.Append(char.ToUpperInvariant(c));
        }

        return builder.ToString().TrimEnd(' ');
    }
}
