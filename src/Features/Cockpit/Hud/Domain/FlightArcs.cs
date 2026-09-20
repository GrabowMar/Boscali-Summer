using System;

namespace BoscaliSummer.Features.Hud.Domain
{
    internal static class FlightArcs
    {
        public const int Segments = 22;
        public const float SpanDeg = 29f, HalfSpanDeg = SpanDeg * 0.5f;

        public const float FuelNativeHalfDeg = 14f, ThrottleNativeHalfDeg = 13f;

        public const float ThrottleNativeSweepDeg = 26f;

        public const float LitWidth = 2f, UnlitWidth = 1f, Feather = 1f, UnlitAlpha = 0.35f, StepDeg = 1f;

        public const float InkLift = 0.35f;

        public static int Lit(float fraction)
        {
            if (!(fraction > 0f)) return 0;
            if (fraction >= 1f) return Segments;
            int n = (int)Math.Floor(fraction * Segments - 0.5f) + 1;
            return n < 0 ? 0 : n > Segments ? Segments : n;
        }

        public static float At(float fraction, bool reversed)
        {
            float f = fraction < 0f ? 0f : fraction > 1f ? 1f : fraction;
            float a = -HalfSpanDeg + SpanDeg * f;
            return reversed ? -a : a;
        }

        public static float RadiusFromRect(float distance, float nativeHalfDeg) =>
            distance / ((1f + (float)Math.Cos(nativeHalfDeg * Math.PI / 180.0)) * 0.5f);

        public static float DetentFraction(float pivotDeg)
        {
            float z = ((pivotDeg % 360f) + 540f) % 360f - 180f;
            float f = (z + ThrottleNativeSweepDeg * 0.5f) / ThrottleNativeSweepDeg;
            return f > 0.01f && f < 0.995f ? f : float.NaN;
        }

        public static int Quant(float fraction) => float.IsNaN(fraction) ? -1 : (int)Math.Round(Math.Max(0f, Math.Min(1f, fraction)) * Segments * 2f);

        public static int Percent(float fraction) => float.IsNaN(fraction) ? 0 : (int)Math.Round(Math.Max(0f, Math.Min(1f, fraction)) * 100f);

        public static int PercentText(char[] to, int start, int percent)
        {
            int n = start;
            if (percent >= 100) { to[n++] = '1'; to[n++] = '0'; to[n++] = '0'; }
            else if (percent >= 10) { to[n++] = (char)('0' + percent / 10); to[n++] = (char)('0' + percent % 10); }
            else to[n++] = (char)('0' + Math.Max(0, percent));
            to[n++] = '%';
            return n;
        }
    }
}
