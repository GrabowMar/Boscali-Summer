using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Support.Domain;

internal readonly struct OpsActionDef
{
    public readonly WarOpsActionId ActionId;
    public readonly WarOpsFamily Family;
    public readonly WarOpsSiteKind RequiredSite;
    public readonly string Label;
    public readonly float Cost;
    public readonly float DurationS;
    public readonly float CooldownS;
    public readonly float RangeM;
    public readonly string EffectStat;
    public readonly WarEffectOp EffectOp;
    public readonly float EffectFactor;
    public readonly string EffectTag;
    public readonly string EffectNote;
    public readonly bool Enabled;

    public bool ImplementedInM5 => Enabled;

    public OpsActionDef(
        WarOpsActionId actionId,
        WarOpsFamily family,
        WarOpsSiteKind requiredSite,
        string label,
        float cost,
        float durationS,
        float cooldownS,
        float rangeM,
        string effectStat,
        WarEffectOp effectOp,
        float effectFactor,
        string effectTag,
        string effectNote,
        bool enabled = true)
    {
        ActionId = actionId;
        Family = family;
        RequiredSite = requiredSite;
        Label = label ?? string.Empty;
        Cost = cost;
        DurationS = durationS;
        CooldownS = cooldownS;
        RangeM = rangeM;
        EffectStat = effectStat ?? string.Empty;
        EffectOp = effectOp;
        EffectFactor = effectFactor;
        EffectTag = effectTag ?? string.Empty;
        EffectNote = effectNote ?? string.Empty;
        Enabled = enabled;
    }
}

internal static class OpsDefinitions
{
    public const float JamRadarRangeFactor = 0.55f;

    public static float EffectiveCost(float baseCost, float costFactor)
    {
        float factor = float.IsFinite(costFactor) && costFactor > 0f ? costFactor : 1f;
        return MathF.Max(1f, baseCost * factor);
    }
    public const float JamRadarDurationS = 45f;
    public const float JamRadarCooldownS = 50f;
    public const float JamRadarCost = 18f;
    public const float JamRadarRangeM = 35000f;
    public const string JamRadarStat = "air_defense";
    public const string JamRadarTag = "radar_jam";

    public const float AdNetDownFactor = 0.20f;
    public const string AdNetDownTag = "ad_net_down";
    public const string CommsBlackoutStat = "comms_blackout";
    public const string CommsBlackoutTag = "comms_blackout";
    public const string StrikeAccuracyStat = "strike_accuracy";
    public const string EarlyWarningStat = "early_warning";

    private static readonly OpsActionDef[] Actions =
    {
        new OpsActionDef(
            WarOpsActionId.Barrage, WarOpsFamily.Fires, WarOpsSiteKind.Artillery,
            "BARRAGE", 20f, 25f, 45f, 22000f,
            "strength", WarEffectOp.Add, -0.18f, "barrage", "Suppress zone strength"),
        new OpsActionDef(
            WarOpsActionId.PrecisionStrike, WarOpsFamily.Fires, WarOpsSiteKind.Artillery,
            "PRECISION", 25f, 10f, 50f, 26000f,
            JamRadarStat, WarEffectOp.Multiply, 0.65f, "precision_strike", "Strike SAM / OPS site"),
        new OpsActionDef(
            WarOpsActionId.SmokeEmp, WarOpsFamily.Fires, WarOpsSiteKind.Artillery,
            "SMOKE/EMP", 15f, 30f, 45f, 20000f,
            "readiness", WarEffectOp.Freeze, 0f, "smoke_emp", "EMP stun & smoke screen"),
        new OpsActionDef(
            WarOpsActionId.ReconPass, WarOpsFamily.Space, WarOpsSiteKind.Satellite,
            "RECON PASS", 15f, 60f, 60f, 200000f,
            "recon", WarEffectOp.Add, 1f, "recon_pass", "Reveal zone & SAMs"),
        new OpsActionDef(
            WarOpsActionId.MoverTracking, WarOpsFamily.Space, WarOpsSiteKind.Satellite,
            "GMTI TRACK", 20f, 60f, 75f, 200000f,
            "tracking", WarEffectOp.Add, 1f, "mover_track", "Track ground convoys"),
        new OpsActionDef(
            WarOpsActionId.AsatLaunch, WarOpsFamily.Space, WarOpsSiteKind.LaunchPad,
            "ASAT LAUNCH", 35f, 45f, 90f, 200000f,
            "space_denial", WarEffectOp.Freeze, 0f, "asat_launch", "Intercept hostile sat"),
        new OpsActionDef(
            WarOpsActionId.JamRadar, WarOpsFamily.Cyber, WarOpsSiteKind.EwTruck,
            "JAM RADAR", JamRadarCost, JamRadarDurationS, JamRadarCooldownS, JamRadarRangeM,
            JamRadarStat, WarEffectOp.Multiply, JamRadarRangeFactor, JamRadarTag, "Jam radar -45%"),
        new OpsActionDef(
            WarOpsActionId.AdNetDown, WarOpsFamily.Cyber, WarOpsSiteKind.DataCenter,
            "AD NET DOWN", 28f, 35f, 70f, 80000f,
            JamRadarStat, WarEffectOp.Multiply, AdNetDownFactor, AdNetDownTag, "Drop SAM net -80%"),
        new OpsActionDef(
            WarOpsActionId.CommsBlackout, WarOpsFamily.Cyber, WarOpsSiteKind.DataCenter,
            "BLACKOUT", 24f, 35f, 65f, 80000f,
            CommsBlackoutStat, WarEffectOp.Freeze, 0f, CommsBlackoutTag, "Sever C2 & datalink"),
        new OpsActionDef(
            WarOpsActionId.Lase, WarOpsFamily.Sof, WarOpsSiteKind.SofCamp,
            "SOF LASE", 12f, 40f, 45f, 18000f,
            StrikeAccuracyStat, WarEffectOp.Add, 0.35f, "sof_lase", "Laser-mark target"),
        new OpsActionDef(
            WarOpsActionId.Sabotage, WarOpsFamily.Sof, WarOpsSiteKind.SofCamp,
            "SABOTAGE", 25f, 50f, 75f, 18000f,
            "supply", WarEffectOp.Multiply, 0.45f, "sof_sabotage", "Cut supply & hit site"),
        new OpsActionDef(
            WarOpsActionId.WatchPost, WarOpsFamily.Sof, WarOpsSiteKind.SofCamp,
            "WATCH POST", 10f, 90f, 60f, 22000f,
            EarlyWarningStat, WarEffectOp.Add, 1f, "sof_watch", "Live ground watch"),
    };

    public static IReadOnlyList<OpsActionDef> AllActions => Actions;

    public static bool TryGetAction(WarOpsActionId id, out OpsActionDef def)
    {
        int index = (int)id;
        if (index >= 0 && index < Actions.Length && Actions[index].ActionId == id)
        {
            def = Actions[index];
            return true;
        }
        for (int i = 0; i < Actions.Length; i++)
        {
            if (Actions[i].ActionId == id)
            {
                def = Actions[i];
                return true;
            }
        }
        def = default;
        return false;
    }

    public static WarOpsFamily FamilyOf(WarOpsSiteKind kind) => kind switch
    {
        WarOpsSiteKind.Artillery => WarOpsFamily.Fires,
        WarOpsSiteKind.LaunchPad => WarOpsFamily.Space,
        WarOpsSiteKind.Satellite => WarOpsFamily.Space,
        WarOpsSiteKind.EwTruck => WarOpsFamily.Cyber,
        WarOpsSiteKind.DataCenter => WarOpsFamily.Cyber,
        WarOpsSiteKind.SofCamp => WarOpsFamily.Sof,
        _ => WarOpsFamily.Cyber,
    };

    public static string SiteLabel(WarOpsSiteKind kind) => kind switch
    {
        WarOpsSiteKind.Artillery => "ARTY",
        WarOpsSiteKind.LaunchPad => "PAD",
        WarOpsSiteKind.Satellite => "SAT",
        WarOpsSiteKind.EwTruck => "EW TRUCK",
        WarOpsSiteKind.DataCenter => "DATA CTR",
        WarOpsSiteKind.SofCamp => "SOF CAMP",
        _ => "OPS SITE",
    };
}
