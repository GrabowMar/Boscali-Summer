using System;
using System.Globalization;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Cockpit.Domain.Menu;

internal static class OpsRadialPage
{
    public const int MaxChoices = 13;

    public static MenuCategory Build(MenuWorld w, Func<MenuRow, Action> bind, float angle, string key = "5")
    {
        string tgtShort = w.OpsTargetName.Length > 0
            ? MenuText.Upper(w.OpsTargetName, 14)
            : "NO TARGET";
        string srcWord = SourceWord(w.OpsTargetSource);
        string dist = w.OpsTargetDistanceKm >= 0f
            ? MenuText.Dot + MenuText.Distance(w.OpsTargetDistanceKm)
            : string.Empty;

        string hubTarget = w.OpsTargetName.Length > 0
            ? "TGT: " + tgtShort + (srcWord.Length > 0 ? MenuText.Dot + srcWord : dist)
            : "NO TARGET";

        var cat = new MenuCategory("support", "OPS", angle, key, "support")
        {
            Context = w.OpsTargetName.Length > 0
                ? "TGT: " + tgtShort + (srcWord.Length > 0 ? MenuText.Dot + srcWord : string.Empty)
                : "OPS" + MenuText.Dot + "NO TARGET",
            DynamicRows = true,
            HubNote = hubTarget,
            HubWarn = w.OpsAvailable && w.OpsTargetSource == OpsTargetSource.None,
            Reason = w.OpsAvailable ? "NO OPS" : "OPS OFF",
            EmptyTitle = w.OpsAvailable ? "NO OPS IN RANGE" : "OPS INACTIVE",
            EmptyBody = w.OpsAvailable
                ? (w.OpsTargetName.Length > 0 ? "TGT: " + tgtShort + MenuText.Dot + "OUT OF RANGE" : "NO TARGET ZONE IN RANGE")
                : "WAR OPS NOT ACTIVE",
        };

        if (!w.OpsAvailable || w.OpsActions.Count == 0)
            return cat;

        int availCount = 0;
        int limit = Math.Min(w.OpsActions.Count, MaxChoices);
        for (int i = 0; i < limit; i++)
        {
            WorldOpsAction a = w.OpsActions[i];
            if (a.Available) availCount++;

            string label = MenuText.Upper(
                a.Label.Length > 0 ? a.Label : DefaultLabel(a.ActionId),
                18);
            string cost = a.Cost > 0f
                ? ((int)Math.Ceiling(a.Cost)).ToString(CultureInfo.InvariantCulture) + "P"
                : string.Empty;
            string dur = a.DurationS > 0f
                ? ((int)Math.Ceiling(a.DurationS)).ToString(CultureInfo.InvariantCulture) + "S"
                : string.Empty;

            string state;
            if (!a.Available && a.CooldownS > 0f)
            {
                state = "CD " + ((int)Math.Ceiling(a.CooldownS)).ToString(CultureInfo.InvariantCulture) + "S";
            }
            else if (cost.Length > 0 && dur.Length > 0)
            {
                state = cost + MenuText.Dot + dur;
            }
            else if (cost.Length > 0)
            {
                state = cost;
            }
            else if (dur.Length > 0)
            {
                state = dur;
            }
            else
            {
                state = "READY";
            }

            string desc = FormatFullPreview(a, dur, cost).Replace(MenuText.Dot, " / ");
            string preview = FormatHubPreview(a, cost);

            MenuRow row = MenuRow.Action(
                "ops/call/" + (int)a.ActionId,
                IconFor(a.ActionId, a.Family),
                label,
                state,
                desc,
                label,
                a.Available ? MenuTone.Normal : MenuTone.Dim);
            row.Group = FamilyTag(a.Family);
            row.Index = (int)a.ActionId;
            row.Pill = !a.Available
                ? (a.CooldownS > 0f ? ((int)Math.Ceiling(a.CooldownS)).ToString(CultureInfo.InvariantCulture) + "S" : "LOCK")
                : FamilyTag(a.Family);
            row.PreviewNote = preview;
            row.PreviewWarn = !a.Available;
            if (!a.Available)
                row.Blocked = FormatBlockedReason(a, state);
            if (bind != null) row.Run = bind(row);
            cat.Rows.Add(row);
        }

        cat.Badge = availCount > 0 ? availCount + " OPS" : "LOCK";
        cat.BadgeShow = availCount > 0 || w.OpsTargetSource == OpsTargetSource.Mark;
        cat.BadgeAlert = availCount == 0;
        return cat;
    }

    private static string SourceWord(OpsTargetSource src) => src switch
    {
        OpsTargetSource.Hud => "HUD",
        OpsTargetSource.Mark => "MARK",
        OpsTargetSource.Map => "MAP",
        OpsTargetSource.Look => "LOOK",
        OpsTargetSource.Near => "NEAR",
        _ => string.Empty,
    };

    private static string FamilyTag(WarOpsFamily family) => family switch
    {
        WarOpsFamily.Fires => "FIRES",
        WarOpsFamily.Space => "SPACE",
        WarOpsFamily.Cyber => "CYBER",
        WarOpsFamily.Sof => "SOF",
        _ => "OPS",
    };

    private static string IconFor(WarOpsActionId actionId, WarOpsFamily family)
    {
        switch (actionId)
        {
            case WarOpsActionId.JamRadar:
            case WarOpsActionId.AdNetDown:
            case WarOpsActionId.CommsBlackout:
                return "front-cyber";
            case WarOpsActionId.ReconPass:
            case WarOpsActionId.MoverTracking:
            case WarOpsActionId.AsatLaunch:
                return "front-space";
            case WarOpsActionId.Lase:
            case WarOpsActionId.Sabotage:
            case WarOpsActionId.WatchPost:
                return "front-sof";
            case WarOpsActionId.Barrage:
            case WarOpsActionId.PrecisionStrike:
            case WarOpsActionId.SmokeEmp:
                return "engage";
            default:
                return family switch
                {
                    WarOpsFamily.Space => "front-space",
                    WarOpsFamily.Cyber => "front-cyber",
                    WarOpsFamily.Sof => "front-sof",
                    _ => "engage",
                };
        }
    }

    private static string DefaultLabel(WarOpsActionId id) => id switch
    {
        WarOpsActionId.Barrage => "BARRAGE",
        WarOpsActionId.PrecisionStrike => "PRECISION STRIKE",
        WarOpsActionId.SmokeEmp => "SMOKE EMP",
        WarOpsActionId.ReconPass => "RECON PASS",
        WarOpsActionId.MoverTracking => "MOVER TRACKING",
        WarOpsActionId.AsatLaunch => "ASAT LAUNCH",
        WarOpsActionId.JamRadar => "JAM RADAR",
        WarOpsActionId.AdNetDown => "AD NET DOWN",
        WarOpsActionId.CommsBlackout => "COMMS BLACKOUT",
        WarOpsActionId.Lase => "LASE TARGET",
        WarOpsActionId.Sabotage => "SABOTAGE",
        WarOpsActionId.WatchPost => "WATCH POST",
        WarOpsActionId.TungstenRod => "TUNGSTEN ROD",
        _ => "OPS CALL",
    };

    private static string FormatFullPreview(WorldOpsAction a, string dur, string cost)
    {
        if (string.IsNullOrEmpty(a.PreviewLine))
            return BuildShortMeta(cost, dur);

        string core = ExtractEffectOrReason(a);
        string meta = a.Available ? BuildShortMeta(cost, dur) : cost;
        string combined = meta.Length > 0 ? core + MenuText.Dot + meta : core;
        if (combined.Length <= 40) return combined;
        return core.Length <= 40 ? core : FitWordBoundary(core, 40);
    }

    private static string FormatHubPreview(WorldOpsAction a, string cost)
    {
        if (string.IsNullOrEmpty(a.PreviewLine))
            return cost;

        string core = ExtractEffectOrReason(a);
        string combined = cost.Length > 0 ? core + MenuText.Dot + cost : core;
        if (combined.Length <= 32) return combined;
        return core.Length <= 32 ? core : FitWordBoundary(core, 32);
    }

    private static string FormatBlockedReason(WorldOpsAction a, string fallbackState)
    {
        if (string.IsNullOrEmpty(a.PreviewLine))
            return fallbackState;

        string core = ExtractEffectOrReason(a);
        return core.Length <= 24 ? core : FitWordBoundary(core, 24);
    }

    private static string ExtractEffectOrReason(WorldOpsAction a)
    {
        string upper = a.PreviewLine.Trim().ToUpperInvariant();
        string[] parts = upper.Split(new[] { " · " }, StringSplitOptions.RemoveEmptyEntries);
        string segment = parts.Length >= 4
            ? parts[3]
            : parts.Length >= 2
                ? parts[parts.Length - 1]
                : upper;

        int paren = segment.LastIndexOf('(');
        if (paren > 0)
            segment = segment.Substring(0, paren).TrimEnd();
        return segment;
    }

    private static string BuildShortMeta(string cost, string dur) =>
        cost.Length > 0 && dur.Length > 0 ? cost + MenuText.Dot + dur : (cost.Length > 0 ? cost : dur);

    private static string FitWordBoundary(string text, int maxChars)
    {
        if (string.IsNullOrEmpty(text) || text.Length <= maxChars) return text ?? string.Empty;
        int cut = text.LastIndexOf(' ', maxChars);
        if (cut > 0) return text.Substring(0, cut).TrimEnd();
        return text;
    }
}
