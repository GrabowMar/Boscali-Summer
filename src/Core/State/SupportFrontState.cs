using System;
using NuclearOption.Networking;

namespace BoscaliSummer.Core.State;

internal static class CommandPlatform
{
    internal const float RangeFactor = 1.5f, CostFactor = .85f, CooldownFactor = .8f;

    internal static Func<Aircraft, bool> Provider;

    internal static bool Is(Aircraft aircraft) => aircraft != null && Provider != null && Provider(aircraft);

    internal static bool Is(Player player) => player != null && Is(player.Aircraft);
}

internal static class SupportFrontState
{
    internal static class CameraTarget
    {
        private static Func<bool> available;
        private static Func<bool> hasMark;
        private static Func<bool> canCapture;
        private static Func<bool> canCallAtMark;
        private static Func<string> armedActionName;
        private static Func<ObservationPoint> mark;
        private static Func<float> ageSeconds;
        private static Func<bool> capture;
        private static Func<bool> callAtMark;
        private static Action clear;

        public static bool Available => available != null && available();
        public static bool HasMark => hasMark != null && hasMark();
        public static bool CanCapture => canCapture != null && canCapture();
        public static bool CanCallAtMark => canCallAtMark != null && canCallAtMark();
        public static string ArmedActionName => armedActionName != null ? armedActionName() : string.Empty;
        public static ObservationPoint Mark => mark != null ? mark() : default;
        public static float AgeSeconds => ageSeconds != null ? ageSeconds() : 0f;

        public static bool Capture() => capture != null && capture();
        public static bool CallAtMark() => callAtMark != null && callAtMark();
        public static void Clear() => clear?.Invoke();

        public static void Bind(
            Func<bool> onAvailable,
            Func<bool> onHasMark,
            Func<bool> onCanCapture,
            Func<bool> onCanCallAtMark,
            Func<string> onArmedActionName,
            Func<ObservationPoint> onMark,
            Func<float> onAgeSeconds,
            Func<bool> onCapture,
            Func<bool> onCallAtMark,
            Action onClear)
        {
            available = onAvailable;
            hasMark = onHasMark;
            canCapture = onCanCapture;
            canCallAtMark = onCanCallAtMark;
            armedActionName = onArmedActionName;
            mark = onMark;
            ageSeconds = onAgeSeconds;
            capture = onCapture;
            callAtMark = onCallAtMark;
            clear = onClear;
        }

        public static void Unbind()
        {
            available = hasMark = canCapture = canCallAtMark = null;
            armedActionName = null;
            mark = null;
            ageSeconds = null;
            capture = callAtMark = null;
            clear = null;
        }
    }

    internal static class Perks
    {
        public const int MaxPerks = 8;

        private static Func<int> perkCount;
        private static Func<int, string> perkLabel;
        private static Func<int, string> perkNote;
        private static Func<int, bool> perkArmed;
        private static Func<int, string> perkFront;
        private static Func<int, int> perkCooldown;
        private static Action<int> perkPress;

        public static bool Available => perkCount != null;
        public static int PerkCount => perkCount != null ? perkCount() : 0;
        public static string PerkLabel(int index) => perkLabel != null ? perkLabel(index) : null;
        public static string PerkNote(int index) => perkNote != null ? perkNote(index) : null;
        public static bool PerkArmed(int index) => perkArmed != null && perkArmed(index);
        public static string PerkFront(int index) => perkFront != null ? perkFront(index) : null;
        public static int PerkCooldown(int index) => perkCooldown != null ? perkCooldown(index) : 0;
        public static void PerkPress(int index) => perkPress?.Invoke(index);

        public static void Bind(
            Func<int> count,
            Func<int, string> label,
            Func<int, string> note,
            Func<int, bool> armed,
            Func<int, string> front,
            Func<int, int> cooldown,
            Action<int> press)
        {
            perkCount = count;
            perkLabel = label;
            perkNote = note;
            perkArmed = armed;
            perkFront = front;
            perkCooldown = cooldown;
            perkPress = press;
        }

        public static void Unbind()
        {
            perkCount = null;
            perkLabel = perkNote = perkFront = null;
            perkArmed = null;
            perkCooldown = null;
            perkPress = null;
        }
    }

    /// <summary>Server: an air-launched ASAT reached its kill altitude for this faction; Support kills the hostile satellite.</summary>
    internal static class AirAsat
    {
        private static Action<FactionHQ> strike;

        public static void Strike(FactionHQ attacker) => strike?.Invoke(attacker);

        public static void Bind(Action<FactionHQ> handler) => strike = handler;

        public static void Unbind() => strike = null;
    }

    public static Func<byte, GlobalPosition, string> CastHandler;

    public static string CastAt(byte actionId, GlobalPosition target) =>
        CastHandler != null ? CastHandler(actionId, target) : null;

    public static void ResetForScene()
    {
    }

    public static void ClearBindings()
    {
        CastHandler = null;
        CommandPlatform.Provider = null;
        CameraTarget.Unbind();
        Perks.Unbind();
        AirAsat.Unbind();
    }
}
