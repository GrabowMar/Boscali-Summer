using System;
using UnityEngine;
using BoscaliSummer.Core.Ai.Flight.Guidance;

namespace BoscaliSummer.Core.State;

internal enum AutopilotCommand : byte { Level, Heading, Altitude, VerticalSpeed, Speed, Off }

internal static class RadioAftermath
{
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
                stage = 0;
                EmergencyCalls++;
                return true;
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
    }

    public static void Reset()
    {
        Active = false;
        Epoch = Site = Drop = 0;
        StartedAt = DroppedAt = 0f;
        EmergencyCalls = 0;
        warning = releaseActive = false;
        Revision++;
    }

    private static bool Finite(float n) => !float.IsNaN(n) && !float.IsInfinity(n);
}

internal static class CockpitState
{
    internal static class Autopilot
    {
        private static Func<bool> engaged;
        private static Func<bool> navActive;
        private static Func<string> status;
        private static Func<bool> landingEngaged;
        private static Func<bool> canLand;
        private static Action<AutopilotCommand> command;
        private static Func<NavPoint[], int, bool> engageNav;
        private static Action toggleLanding;

        public static bool Available => command != null || toggleLanding != null;
        public static bool Engaged => engaged != null && engaged();
        public static bool NavActive => navActive != null && navActive();
        public static string Status => status != null ? status() : string.Empty;
        public static bool LandingEngaged => landingEngaged != null && landingEngaged();
        public static bool CanLand => canLand != null && canLand();

        public static void Command(AutopilotCommand cmd) => command?.Invoke(cmd);
        public static bool EngageNav(NavPoint[] points, int count) => engageNav != null && engageNav(points, count);
        public static void ToggleLanding() => toggleLanding?.Invoke();

        public static void Bind(
            Func<bool> onEngaged,
            Func<bool> onNavActive,
            Func<string> onStatus,
            Func<bool> onLandingEngaged,
            Func<bool> onCanLand,
            Action<AutopilotCommand> onCommand,
            Func<NavPoint[], int, bool> onEngageNav,
            Action onToggleLanding)
        {
            engaged = onEngaged;
            navActive = onNavActive;
            status = onStatus;
            landingEngaged = onLandingEngaged;
            canLand = onCanLand;
            command = onCommand;
            engageNav = onEngageNav;
            toggleLanding = onToggleLanding;
        }

        public static void Unbind()
        {
            engaged = navActive = landingEngaged = canLand = null;
            status = null;
            command = null;
            engageNav = null;
            toggleLanding = null;
        }
    }

    internal static class Kneeboard
    {
        private static Func<int> count;
        private static Func<int> getSelected;
        private static Action<int> setSelected;
        private static Func<int, string> name;
        private static Func<int, Texture2D> card;
        private static Func<int, Sprite> preview;

        public static bool Available => count != null;
        public static int Count => count != null ? count() : 0;
        public static int Selected
        {
            get => getSelected != null ? getSelected() : 0;
            set => setSelected?.Invoke(value);
        }

        public static string Name(int index) => name != null ? name(index) : null;
        public static Texture2D Card(int index) => card != null ? card(index) : null;
        public static Sprite Preview(int index) => preview != null ? preview(index) : null;

        public static void Bind(
            Func<int> onCount,
            Func<int> onGetSelected,
            Action<int> onSetSelected,
            Func<int, string> onName,
            Func<int, Texture2D> onCard,
            Func<int, Sprite> onPreview)
        {
            count = onCount;
            getSelected = onGetSelected;
            setSelected = onSetSelected;
            name = onName;
            card = onCard;
            preview = onPreview;
        }

        public static void Unbind()
        {
            count = getSelected = null;
            setSelected = null;
            name = null;
            card = null;
            preview = null;
        }
    }

    internal static class Markpoint
    {
        private static Func<bool> active;
        private static Func<GlobalPosition> globalPos;
        private static Func<string> label;
        private static Action dropBoresight;
        private static Action clear;

        public static bool Available => dropBoresight != null || clear != null || active != null;
        public static bool Active => active != null && active();
        public static GlobalPosition GlobalPos => globalPos != null ? globalPos() : default;
        public static string Label => label != null ? label() : string.Empty;

        public static void DropBoresight() => dropBoresight?.Invoke();
        public static void Clear() => clear?.Invoke();

        public static void Bind(
            Func<bool> onActive,
            Func<GlobalPosition> onGlobalPos,
            Func<string> onLabel,
            Action onDropBoresight,
            Action onClear)
        {
            active = onActive;
            globalPos = onGlobalPos;
            label = onLabel;
            dropBoresight = onDropBoresight;
            clear = onClear;
        }

        public static void Unbind()
        {
            active = null;
            globalPos = null;
            label = null;
            dropBoresight = null;
            clear = null;
        }
    }

    internal static class Lighting
    {
        private static Func<int> mode;
        private static Func<string> modeLabel;
        private static Action cycleMode;

        public static bool Available => mode != null || cycleMode != null;
        public static int Mode => mode != null ? mode() : 1;
        public static string ModeLabel => modeLabel != null ? modeLabel() : string.Empty;

        public static void CycleMode() => cycleMode?.Invoke();

        public static void Bind(Func<int> onMode, Func<string> onModeLabel, Action onCycleMode)
        {
            mode = onMode;
            modeLabel = onModeLabel;
            cycleMode = onCycleMode;
        }

        public static void Unbind()
        {
            mode = null;
            modeLabel = null;
            cycleMode = null;
        }
    }

    public static void ResetForScene()
    {
        RadioAftermath.Reset();
    }

    public static void ClearBindings()
    {
        Autopilot.Unbind();
        Kneeboard.Unbind();
        Markpoint.Unbind();
        Lighting.Unbind();
    }
}
