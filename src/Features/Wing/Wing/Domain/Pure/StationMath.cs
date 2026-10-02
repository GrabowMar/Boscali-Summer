using System;

namespace BoscaliSummer.Features.Wing.Domain.Pure
{
    internal enum StationPhase : byte { Cutoff, PreSlot, InSlot, Behind }

    internal struct ClosureSample
    {
        public float Error, At, Closure;
        public bool Any;
    }

    internal static class StationMath
    {
        public const float InSlotMetres = 15f;

        public static StationPhase Phase(float sigma, bool fallingBehind, float errorM)
        {
            if (fallingBehind) return StationPhase.Behind;
            if (sigma >= 0.999f && errorM <= InSlotMetres) return StationPhase.InSlot;
            return sigma < 0.34f ? StationPhase.Cutoff : StationPhase.PreSlot;
        }

        public static float Closure(float prevErrorM, float errorM, float dtSeconds) =>
            dtSeconds <= 0f ? 0f : (prevErrorM - errorM) / dtSeconds;

        public static float Sample(ref ClosureSample s, float errorM, float now, float minSeconds = 0.25f)
        {
            if (!s.Any)
            {
                s = new ClosureSample { Error = errorM, At = now, Any = true };
                return 0f;
            }
            if (now - s.At < minSeconds) return s.Closure;
            s.Closure = Closure(s.Error, errorM, now - s.At);
            s.Error = errorM;
            s.At = now;
            return s.Closure;
        }

        public static byte QuantiseError(float m) => float.IsNaN(m) ? (byte)0 : (byte)Math.Max(0, Math.Min(255, Math.Round(m / 10f)));

        public static float Error(byte q) => q * 10f;

        public static sbyte QuantiseClosure(float mps) => float.IsNaN(mps) ? (sbyte)0 : (sbyte)Math.Max(-127, Math.Min(127, Math.Round(mps)));

        public static string Word(StationPhase p) =>
            p == StationPhase.InSlot ? "IN SLOT" : p == StationPhase.PreSlot ? "PRE-SLOT" : p == StationPhase.Behind ? "BEHIND" : "CUTOFF";
    }
}
