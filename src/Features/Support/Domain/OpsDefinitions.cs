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
    /// <summary>Camp tier (trucks parked) the action needs.</summary>
    public readonly byte MinTier;
    public readonly byte Mode;

    public bool ImplementedInM5 => Enabled;

    /// <summary>The same mission with its Pool cost, duration, cooldown and reach scaled (a player's authorization mastery).</summary>
    public OpsActionDef Scaled(float costFactor, float durationFactor, float cooldownFactor, float rangeFactor) => new OpsActionDef(
        ActionId, Family, RequiredSite, Label, Cost * costFactor, DurationS * durationFactor, CooldownS * cooldownFactor,
        RangeM * rangeFactor, EffectStat, EffectOp, EffectFactor, EffectTag, EffectNote, MinTier, Enabled, Mode);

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
        byte minTier = 1,
        bool enabled = true,
        byte mode = 0)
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
        MinTier = minTier;
        Mode = mode;
    }
}

internal static class OpsDefinitions
{
    /// <summary>A FOB branch runs to three levels; a site's tier is its branch's standing level.</summary>
    public const byte MaxTier = 3;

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

    /// <summary>Insertion helicopter radius from the SOF camp.</summary>
    public const float SofRangeM = 40000f;

    private static readonly OpsActionDef[] Actions =
    {
        new OpsActionDef(
            WarOpsActionId.Barrage, WarOpsFamily.Fires, WarOpsSiteKind.Artillery,
            "BARRAGE", 20f, 25f, 45f, 22000f,
            "strength", WarEffectOp.Add, -0.18f, "barrage", "8 shells, suppress zone", minTier: 1),
        new OpsActionDef(
            WarOpsActionId.PrecisionStrike, WarOpsFamily.Fires, WarOpsSiteKind.Artillery,
            "PRECISION", 25f, 10f, 50f, 26000f,
            JamRadarStat, WarEffectOp.Multiply, 0.65f, "precision_strike", "Guided round on SAM or site", minTier: 3),
        new OpsActionDef(
            WarOpsActionId.SmokeEmp, WarOpsFamily.Fires, WarOpsSiteKind.Artillery,
            "SMOKE/EMP", 15f, 30f, 45f, 20000f,
            "readiness", WarEffectOp.Freeze, 0f, "smoke_emp", "Smoke and EMP airburst", minTier: 2),
        new OpsActionDef(
            WarOpsActionId.ReconPass, WarOpsFamily.Space, WarOpsSiteKind.Satellite,
            "RECON PASS", 15f, 60f, 60f, OpsOrbit.TaskRangeM,
            "recon", WarEffectOp.Add, 1f, "recon_pass", "Reveal units on the next pass", minTier: 1),
        new OpsActionDef(
            WarOpsActionId.MoverTracking, WarOpsFamily.Space, WarOpsSiteKind.Satellite,
            "GMTI TRACK", 20f, 60f, 75f, OpsOrbit.TaskRangeM,
            "tracking", WarEffectOp.Add, 1f, "mover_track", "Track convoys on the next pass", minTier: 2),
        new OpsActionDef(
            WarOpsActionId.AsatLaunch, WarOpsFamily.Space, WarOpsSiteKind.LaunchPad,
            "ASAT LAUNCH", 35f, 45f, 90f, 200000f,
            "space_denial", WarEffectOp.Freeze, 0f, "asat_launch", "Kill the hostile satellite", minTier: 3),
        new OpsActionDef(
            WarOpsActionId.JamRadar, WarOpsFamily.Cyber, WarOpsSiteKind.EwTruck,
            "JAM RADAR", JamRadarCost, JamRadarDurationS, JamRadarCooldownS, JamRadarRangeM,
            JamRadarStat, WarEffectOp.Multiply, JamRadarRangeFactor, JamRadarTag, "Hostile radar range -45%", minTier: 1),
        new OpsActionDef(
            WarOpsActionId.AdNetDown, WarOpsFamily.Cyber, WarOpsSiteKind.DataCenter,
            "AD NET DOWN", 28f, 35f, 70f, 80000f,
            JamRadarStat, WarEffectOp.Multiply, AdNetDownFactor, AdNetDownTag, "SAM launches blocked", minTier: 3),
        new OpsActionDef(
            WarOpsActionId.CommsBlackout, WarOpsFamily.Cyber, WarOpsSiteKind.DataCenter,
            "BLACKOUT", 24f, 35f, 65f, 80000f,
            CommsBlackoutStat, WarEffectOp.Freeze, 0f, CommsBlackoutTag, "C2 and datalink cut", minTier: 2),
        new OpsActionDef(
            WarOpsActionId.Lase, WarOpsFamily.Sof, WarOpsSiteKind.SofCamp,
            "SOF LASE", 12f, 40f, 45f, SofRangeM,
            StrikeAccuracyStat, WarEffectOp.Add, 0.35f, "sof_lase", "Team lases the best target", minTier: 2),
        new OpsActionDef(
            WarOpsActionId.Sabotage, WarOpsFamily.Sof, WarOpsSiteKind.SofCamp,
            "SABOTAGE", 25f, 50f, 75f, SofRangeM,
            "supply", WarEffectOp.Multiply, 0.45f, "sof_sabotage", "Team cuts supply, hits a site", minTier: 3),
        new OpsActionDef(
            WarOpsActionId.WatchPost, WarOpsFamily.Sof, WarOpsSiteKind.SofCamp,
            "WATCH POST", 10f, 90f, 60f, SofRangeM,
            EarlyWarningStat, WarEffectOp.Add, 1f, "sof_watch", "Team spots ground contacts", minTier: 1),
        new OpsActionDef(
            WarOpsActionId.TungstenRod, WarOpsFamily.Space, WarOpsSiteKind.LaunchPad,
            "TUNGSTEN ROD", 60f, 35f, 120f, OpsOrbit.TaskRangeM,
            "strength", WarEffectOp.Add, -0.35f, "orbital_rod", "Cut zone strength on impact", minTier: 3),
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
