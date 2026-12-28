using System;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Support.Domain;

/// <summary>
/// "They are tracing the line." Every hack out of a data centre brings the other side closer to finding it, and the
/// trace fades while the line is quiet. The hack that fills it still goes through, and then burns the FOB's position.
/// </summary>
internal static class OpsTrace
{
    public const float Full = 100f, FadePerMinute = 15f;
    /// <summary>How long a burnt data centre stays off the air after its last hack.</summary>
    public const float BurntS = 90f;

    public static float CostOf(in OpsActionDef def) => def.ActionId switch
    {
        WarOpsActionId.CommsBlackout => def.Mode == 0 ? 35f : 50f,
        WarOpsActionId.AdNetDown => def.Mode == 0 ? 50f : 75f,
        _ => 0f, // JAM RADAR pays with an exposed truck instead
    };

    /// <summary>The trace now, from what it was at <paramref name="since"/>.</summary>
    public static float At(float level, float since, float now) =>
        Math.Clamp(level - Math.Max(0f, now - since) * FadePerMinute / 60f, 0f, Full);

    /// <summary>Whether this hack would fill the trace.</summary>
    public static bool Burns(float traceNow, in OpsActionDef def) => CostOf(def) > 0f && traceNow + CostOf(def) >= Full;
}
