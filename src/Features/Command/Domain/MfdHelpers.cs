using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Util;

namespace BoscaliSummer.Features.Command.Domain;

internal enum VanillaMfdPanelId
{
    Unknown,
    Bdf,
    Map,
    Pala,
    Tgt,
    Mis,
    Hud,
}

internal static class VanillaMfdPanelCatalog
{
    public static string Label(VanillaMfdPanelId id)
    {
        switch (id)
        {
            case VanillaMfdPanelId.Bdf: return "FAC";
            case VanillaMfdPanelId.Map: return "MAP";
            case VanillaMfdPanelId.Pala: return "PALA";
            case VanillaMfdPanelId.Tgt: return "TGT";
            case VanillaMfdPanelId.Mis: return "MIS";
            case VanillaMfdPanelId.Hud: return "HUD";
            default: return "MFD";
        }
    }
}

internal static class MfdChartScale
{
    public static float Fraction(float value, float maximum) =>
        !float.IsFinite(value) || !float.IsFinite(maximum) || maximum <= 0f ? 0f : Math.Max(0f, Math.Min(1f, value / maximum));
}

internal enum MissionPhase { Offered, Active, Done, Closed }

internal static class MfdMissionBoard
{
    public static string Distance(float meters)
    {
        if (!float.IsFinite(meters) || meters < 0f) return "—";
        if (meters < 1000f) return AvNum.Fixed(Math.Round(meters / 10f) * 10f, 0) + " M";
        return AvNum.Fixed(meters / 1000f, meters < 100000f ? 1 : 0) + " KM";
    }

    public static string RungThreshold(int rung, float tactical, float strategic)
    {
        if (rung <= 0) return "BASELINE";
        float value = rung == 1 ? tactical : strategic;
        return value > 0f ? MfdMissionOverview.Whole(value) : "UNSET";
    }

    public static float LadderFill(int stage, float nextGateProgress)
    {
        if (stage >= 2) return 1f;
        float fill = (stage + Math.Max(0f, Math.Min(1f, nextGateProgress))) / 2f;
        return Math.Max(0f, Math.Min(1f, fill));
    }
}

internal static class MfdMissionOverview
{
    public static int Stage(float current, float tactical, float strategic) =>
        EscalationStage.Of(current, tactical, strategic);

    public static string StageName(int stage) =>
        stage <= 0 ? "CONVENTIONAL" : stage == 1 ? "TACTICAL NUCLEAR" : "STRATEGIC NUCLEAR";

    public static string Threshold(int stage, float tactical, float strategic)
    {
        if (stage <= 0) return "BASELINE — ALWAYS ACTIVE";
        float value = stage == 1 ? tactical : strategic;
        return value > 0f ? "THRESHOLD " + Whole(value) : "NO THRESHOLD SET";
    }

    public static string StageState(int stage, int currentStage, bool thresholdSet) =>
        stage == currentStage ? "CURRENT"
        : stage < currentStage ? "CLEARED"
        : thresholdSet ? "PENDING" : "NOT SET";

    public static string Caption(float current, float tactical, float strategic)
    {
        current = Math.Max(0f, current);
        if (tactical <= 0f && strategic <= 0f) return "NO ESCALATION GATES";
        if (tactical > 0f && current < tactical)
            return "CUR " + Whole(current) + " · TAC IN " + Whole(tactical - current);
        if (strategic <= 0f) return "CUR " + Whole(current) + " · TAC ACTIVE";
        if (current < strategic)
            return "CUR " + Whole(current) + " · TAC ACTIVE · STR IN " + Whole(strategic - current);
        return "CUR " + Whole(current) + " · STR ACTIVE";
    }

    public static float NextGateProgress(float current, float tactical, float strategic)
    {
        if (!float.IsFinite(current) ||
            !float.IsFinite(tactical) ||
            !float.IsFinite(strategic)) return 0f;
        current = Math.Max(0f, current);
        if (tactical <= 0f && strategic <= 0f) return 0f;
        if (tactical > 0f && current < tactical) return Unit(current / tactical);
        if (strategic > tactical && current < strategic)
            return Unit((current - Math.Max(0f, tactical)) / (strategic - Math.Max(0f, tactical)));
        return 1f;
    }

    private static float Unit(float value) => Math.Max(0f, Math.Min(1f, value));

    internal static string Whole(float value) =>
        Math.Round(value, MidpointRounding.AwayFromZero).ToString("N0", CultureInfo.InvariantCulture);
}

internal static class MfdMissionLabels
{
    public static string TypeSummary(IEnumerable<string> typeNames)
    {
        if (typeNames == null) return "";
        var counts = new Dictionary<string, int>();
        var order = new List<string>();
        foreach (string name in typeNames)
        {
            string label = ObjectiveTypeLabel(name);
            if (!counts.TryGetValue(label, out int count)) order.Add(label);
            counts[label] = count + 1;
        }
        if (order.Count == 0) return "";

        for (int i = 1; i < order.Count; i++)
        {
            string candidate = order[i];
            int weight = counts[candidate];
            int at = i - 1;
            while (at >= 0 && counts[order[at]] < weight)
            {
                order[at + 1] = order[at];
                at--;
            }
            order[at + 1] = candidate;
        }
        var text = new StringBuilder();
        for (int i = 0; i < order.Count; i++)
        {
            if (i > 0) text.Append("   ·   ");
            text.Append(order[i]).Append(' ').Append(counts[order[i]]);
        }
        return text.ToString();
    }

    public static string ObjectiveTypeLabel(string typeName)
    {
        switch (typeName)
        {
            case "DestroyUnits": return "DESTROY";
            case "CrashAircraft": return "AIR LOSS";
            case "CaptureAirbase": return "CAPTURE";
            case "ReachUnits": return "REACH";
            case "ReachWaypoints": return "REACH";
            case "SuccessfulSortie": return "SORTIE";
            case "WaitSeconds": return "HOLD";
            case "CompleteOtherObjective": return "LINKED";
            case "DialogueBox": return "BRIEF";
            case "SpotUnit": return "SURVEIL";
            default: return "OBJECTIVE";
        }
    }
}

internal enum BoardEmptyReason
{
    Ready,
    Unavailable,
    LinkLost,
}

internal static class MfdSecondaryObjectives
{
    public static string PlainObjective(string value) =>
        string.IsNullOrWhiteSpace(value) ? "OBJECTIVE" : TextClean.Plain(value.Replace('_', ' '));

    public static string Humanize(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return value ?? string.Empty;
        var sb = new StringBuilder(value.Length + 8);
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (i > 0)
            {
                char prev = value[i - 1];
                if (char.IsLower(prev) && char.IsUpper(c))
                {
                    sb.Append(' ');
                }
                else if (char.IsUpper(prev) && char.IsUpper(c) && i + 1 < value.Length && char.IsLower(value[i + 1]))
                {
                    sb.Append(' ');
                }
                else if (char.IsLetter(prev) && char.IsDigit(c))
                {
                    sb.Append(' ');
                }
            }
            sb.Append(c);
        }
        return sb.ToString();
    }

    public static string RangeBearing(float fromX, float fromZ, float toX, float toZ)
    {
        float dx = toX - fromX, dz = toZ - fromZ;
        if (!float.IsFinite(dx) || !float.IsFinite(dz)) return "";
        double km = Math.Sqrt(dx * (double)dx + dz * (double)dz) / 1000.0;
        int bearing = (int)Math.Round((Math.Atan2(dx, dz) * 180.0 / Math.PI + 360.0) % 360.0) % 360;
        return km.ToString(km < 10 ? "0.0" : "0", CultureInfo.InvariantCulture) + " KM " + bearing.ToString("000", CultureInfo.InvariantCulture) + "°";
    }

    public static string Countdown(float seconds) => AvNum.TMinus(seconds);

    public static string EmptyMessage(BoardEmptyReason reason)
    {
        switch (reason)
        {
            case BoardEmptyReason.Unavailable:
                return "CONTRACT BOARD UNAVAILABLE\nDynamic operations are not running in this mission.";
            case BoardEmptyReason.LinkLost:
                return "WAITING FOR THE HOST BOARD\nNo authoritative contract state has arrived yet.";
            default:
                return "NO JOBS ON THE BOARD\nContracts are drawn from the live battlefield as the front moves.";
        }
    }
}
