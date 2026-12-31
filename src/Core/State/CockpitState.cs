using System;
using UnityEngine;
using BoscaliSummer.Core.Ai.Flight.Guidance;

namespace BoscaliSummer.Core.State;

internal enum AutopilotCommand : byte { Level, Heading, Altitude, VerticalSpeed, Speed, Off }

/// <summary>
/// Timeline of the radio after an SA-74 nuclear release: emergency call and blocked chatter, then after the burst muted
/// music, a staged 48 s panic/relay-collapse phase, and a long radio silence.
/// </summary>
internal static class RadioAftermath
{
    public const int LaunchWarningStage = 0;
    public const int FlashReportStage = 1;
    public const int ShockInboundStage = 2;
    public const int NetCollapseStage = 3;

    public static bool Active { get; private set; }
    public static uint Epoch { get; private set; }
    public static uint Site { get; private set; }
    public static int Revision { get; private set; }
    public static float StartedAt { get; private set; }
    public const float PanicSeconds = 48f, SilenceSeconds = 600f;
    public static uint Drop { get; private set; }
    public static float DroppedAt { get; private set; }
    public static float SilenceUntil => StartedAt + PanicSeconds + SilenceSeconds;
    public static int EmergencyCalls { get; private set; }
    public static bool Blocking => Active || releaseActive;
    private static bool warning, releaseActive;
    private static int panicStagesSent;

    private static readonly float[] PanicStageOffsets = { 2.8f, 15.5f, 39.5f };

    public static bool Silent(float now) => Active && now >= StartedAt + PanicSeconds && now < SilenceUntil;

    public static void Advance(float now)
    {
        if (releaseActive && !Active && Finite(now) && now - DroppedAt >= 180f)
        {
            releaseActive = warning = false;
            Revision++;
        }
    }

    public static void Release(uint epoch, uint drop, float now, float age)
    {
        if (drop == 0 || !Finite(now) || !Finite(age) || age < 0f) return;
        if (Epoch == epoch && drop <= Drop) return;
        if (Epoch != epoch) Reset();
        Epoch = epoch;
        Drop = drop;
        DroppedAt = now - age;
        releaseActive = !Active && age < 180f;
        warning = age < 2f && (!Active || now >= SilenceUntil);
        Revision++;
    }

    public static bool TryEmergency(float now, bool ready, bool busy, out int stage)
    {
        stage = -1;
        if (!ready || busy || !Finite(now)) return false;
        if (warning)
        {
            warning = false;
            if ((!Active || now >= SilenceUntil) && now - DroppedAt < 12f)
            {
                stage = LaunchWarningStage;
                EmergencyCalls++;
                return true;
            }
        }
        if (Active && panicStagesSent < PanicStageOffsets.Length)
        {
            float elapsed = now - StartedAt;
            if (elapsed >= 0f && elapsed < PanicSeconds - 2f)
            {
                // Skip stages that already elapsed before a late-joiner observed the strike.
                while (panicStagesSent < PanicStageOffsets.Length && elapsed > PanicStageOffsets[panicStagesSent] + 6f)
                    panicStagesSent++;
                if (panicStagesSent < PanicStageOffsets.Length && elapsed >= PanicStageOffsets[panicStagesSent])
                {
                    stage = FlashReportStage + panicStagesSent;
                    panicStagesSent++;
                    EmergencyCalls++;
                    return true;
                }
            }
        }
        return false;
    }

    public static void Observe(uint epoch, uint site, float now, float age)
    {
        if (site == 0 || !Finite(now) || !Finite(age) || age < 0f) return;
        if (Active && Epoch == epoch && site <= Site) return;
        if (Epoch != epoch) { Drop = 0; EmergencyCalls = 0; }
        Active = true;
        Epoch = epoch;
        Site = site;
        Revision++;
        StartedAt = now - age;
        warning = releaseActive = false;
        // Late-joiners joining mid-panic only hear upcoming stages; those joining after PanicSeconds hear dead air.
        panicStagesSent = 0;
        while (panicStagesSent < PanicStageOffsets.Length && age > PanicStageOffsets[panicStagesSent] + 2f)
            panicStagesSent++;
    }

    public static void Reset()
    {
        Active = false;
        Epoch = Site = Drop = 0;
        StartedAt = DroppedAt = 0f;
        EmergencyCalls = 0;
        warning = releaseActive = false;
        panicStagesSent = 0;
        Revision++;
    }

    private static bool Finite(float n) => !float.IsNaN(n) && !float.IsInfinity(n);
}

/// <summary>
/// Lets other features reach the local cockpit's autopilot, kneeboard, markpoint and lighting; safe defaults answer while
/// no provider is bound.
/// </summary>
internal static class CockpitState
{
    internal static readonly StateSlot<IAutopilotPort> AutopilotSlot = new StateSlot<IAutopilotPort>("Cockpit.Autopilot");
    internal static readonly StateSlot<IKneeboardPort> KneeboardSlot = new StateSlot<IKneeboardPort>("Cockpit.Kneeboard");
    internal static readonly StateSlot<IMarkpointPort> MarkpointSlot = new StateSlot<IMarkpointPort>("Cockpit.Markpoint");
    internal static readonly StateSlot<ILightingPort> LightingSlot = new StateSlot<ILightingPort>("Cockpit.Lighting");

    internal static class Autopilot
    {
        public static bool Available => AutopilotSlot.Available;
        public static bool Engaged { get { IAutopilotPort p = AutopilotSlot.Current; return p != null && p.Engaged; } }
        public static bool NavActive { get { IAutopilotPort p = AutopilotSlot.Current; return p != null && p.NavActive; } }
        public static string Status { get { IAutopilotPort p = AutopilotSlot.Current; return p != null ? p.Status : string.Empty; } }
        public static bool LandingEngaged { get { IAutopilotPort p = AutopilotSlot.Current; return p != null && p.LandingEngaged; } }
        public static bool CanLand { get { IAutopilotPort p = AutopilotSlot.Current; return p != null && p.CanLand; } }

        public static void Command(AutopilotCommand cmd) { IAutopilotPort p = AutopilotSlot.Current; if (p != null) p.Command(cmd); }
        public static bool EngageNav(NavPoint[] points, int count) { IAutopilotPort p = AutopilotSlot.Current; return p != null && p.EngageNav(points, count); }
        public static void ToggleLanding() { IAutopilotPort p = AutopilotSlot.Current; if (p != null) p.ToggleLanding(); }

        public static void Bind(IAutopilotPort port) => AutopilotSlot.Bind(port);
        public static void Unbind() => AutopilotSlot.Unbind();
    }

    internal static class Kneeboard
    {
        public static bool Available => KneeboardSlot.Available;
        public static int Count { get { IKneeboardPort p = KneeboardSlot.Current; return p != null ? p.Count : 0; } }
        public static int Selected
        {
            get { IKneeboardPort p = KneeboardSlot.Current; return p != null ? p.Selected : 0; }
            set { IKneeboardPort p = KneeboardSlot.Current; if (p != null) p.Selected = value; }
        }

        public static string Name(int index) { IKneeboardPort p = KneeboardSlot.Current; return p != null ? p.Name(index) : null; }
        public static Sprite Preview(int index) { IKneeboardPort p = KneeboardSlot.Current; return p != null ? p.Preview(index) : null; }

        public static void Bind(IKneeboardPort port) => KneeboardSlot.Bind(port);
        public static void Unbind() => KneeboardSlot.Unbind();
    }

    internal static class Markpoint
    {
        public static bool Available => MarkpointSlot.Available;
        public static bool Active { get { IMarkpointPort p = MarkpointSlot.Current; return p != null && p.Active; } }
        public static GlobalPosition GlobalPos { get { IMarkpointPort p = MarkpointSlot.Current; return p != null ? p.GlobalPos : default; } }
        public static string Label { get { IMarkpointPort p = MarkpointSlot.Current; return p != null ? p.Label : string.Empty; } }

        public static void DropBoresight() { IMarkpointPort p = MarkpointSlot.Current; if (p != null) p.DropBoresight(); }
        public static void Clear() { IMarkpointPort p = MarkpointSlot.Current; if (p != null) p.Clear(); }

        public static void Bind(IMarkpointPort port) => MarkpointSlot.Bind(port);
        public static void Unbind() => MarkpointSlot.Unbind();
    }

    internal static class Lighting
    {
        public static bool Available => LightingSlot.Available;
        public static int Mode { get { ILightingPort p = LightingSlot.Current; return p != null ? p.Mode : 1; } }

        public static void CycleMode() { ILightingPort p = LightingSlot.Current; if (p != null) p.CycleMode(); }

        public static void Bind(ILightingPort port) => LightingSlot.Bind(port);
        public static void Unbind() => LightingSlot.Unbind();
    }

    public static void ResetForScene()
    {
        RadioAftermath.Reset();
    }

    public static void ClearBindings()
    {
        AutopilotSlot.Unbind();
        KneeboardSlot.Unbind();
        MarkpointSlot.Unbind();
        LightingSlot.Unbind();
        RadioAftermath.Reset();
    }
}
