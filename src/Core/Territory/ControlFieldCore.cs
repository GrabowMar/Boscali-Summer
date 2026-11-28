using System;

namespace BoscaliSummer.Core.Territory
{
    internal enum ControlState : byte
    {
        Neutral = 0,
        Friendly = 1,
        Hostile = 2,
        Contested = 3
    }

    internal static class ControlFieldCore
    {
        internal const float PresenceThreshold = 0.05f;
        internal const float HoldEpsilon = 0.01f;
        internal const float ClashLowRatio = 0.34f;
        internal const float ClashHighRatio = 0.66f;
        internal const float CaptureSeconds = 15f;
        internal const float RecoverySeconds = 90f;

        internal const float MaxElapsedSeconds = 5f;

        internal const float ReevaluateUnchangedSeconds = 1f;

        internal const float MaxResponseElapsedSeconds = 300f;

        public static float Response(float elapsedSeconds, float totalForce)
        {
            float elapsed = Finite(elapsedSeconds, 0f);
            if (elapsed < 0f) elapsed = 0f;
            if (elapsed > MaxResponseElapsedSeconds) elapsed = MaxResponseElapsedSeconds;
            float tau = totalForce > PresenceThreshold ? CaptureSeconds : RecoverySeconds;
            return 1f - (float)System.Math.Exp(-elapsed / tau);
        }

        public static bool HasContact(float friendly, float hostile) =>
            friendly > PresenceThreshold && hostile > PresenceThreshold;

        public static bool IsContested(float hold, float friendly, float hostile, bool anchoredClash)
        {
            if (anchoredClash) return true;
            if (!HasContact(friendly, hostile)) return false;
            float total = friendly + hostile;
            float ratio = friendly / total;
            if (ratio > ClashLowRatio && ratio < ClashHighRatio) return true;
            float pressure = (friendly - hostile) / System.Math.Max(3f, total);
            return System.Math.Abs(pressure) > PresenceThreshold && pressure * Finite(hold, 0f) < 0f;
        }

        public static ControlState Classify(float hold, float friendly, float hostile, bool anchoredClash)
        {
            if (IsContested(hold, friendly, hostile, anchoredClash)) return ControlState.Contested;
            float value = Finite(hold, 0f);
            if (value > HoldEpsilon) return ControlState.Friendly;
            if (value < -HoldEpsilon) return ControlState.Hostile;
            return ControlState.Neutral;
        }

        public static bool TryElapsed(float now, float updated, bool evaluated, bool snapshotChanged,
            out float elapsed, out float consumed)
        {
            float at = Finite(now, 0f);
            float was = Finite(updated, -1f);
            if (!evaluated)
            {
                elapsed = 0f;
                consumed = at;
                return true;
            }
            if (at < was)
            {
                elapsed = 0f;
                consumed = at;
                return true;
            }
            if (!snapshotChanged && at - was < ReevaluateUnchangedSeconds)
            {
                elapsed = 0f;
                consumed = was;
                return false;
            }
            float interval = at - was;
            if (interval < 0f) interval = 0f;
            if (interval > MaxElapsedSeconds) interval = MaxElapsedSeconds;
            elapsed = interval;
            consumed = at;
            return true;
        }

        private static float Finite(float value, float fallback) =>
            !float.IsFinite(value) ? fallback : value;
    }
}
