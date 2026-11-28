using System;
using System.Globalization;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.DynamicOperations.Domain
{
    internal enum MarkerTone
    {
        Info,
        Caution,
        Ready
    }

    internal enum MarkerField
    {
        Approach,
        Hold,
        Deliver
    }

    internal static class OperationMarkerCopy
    {
        public const float UrgentSeconds = 120f;
        public const float VicinityFloorMetres = 20000f;
        public const float VicinityRadiusFactor = 4f;

        public static string Title(int id, string title) =>
            "#" + id + " " + (string.IsNullOrEmpty(title) ? "SECONDARY OBJECTIVE" : title);

        public static bool Returning(string status) =>
            !string.IsNullOrEmpty(status) && status.IndexOf("RETURN", StringComparison.Ordinal) >= 0;

        public static MarkerField Field(bool inside, bool returning) =>
            !inside ? MarkerField.Approach : returning ? MarkerField.Deliver : MarkerField.Hold;

        public static string Detail(string family, float distanceMetres, float radius, float secondsRemaining, float progress, MarkerField field, bool metric)
        {
            string state = field switch
            {
                MarkerField.Hold => "HOLD " + AvNum.PercentWhole(progress),
                MarkerField.Deliver => "LAND TO DELIVER",
                _ => float.IsFinite(distanceMetres)
                    ? Distance(distanceMetres, metric) + (float.IsFinite(radius) && radius > 0f ? " TO AREA" : "")
                    : ""
            };
            string text = string.IsNullOrEmpty(state)
                ? family
                : state.StartsWith(family, StringComparison.Ordinal) ? state : family + " · " + state;
            string clock = Clock(secondsRemaining);
            return string.IsNullOrEmpty(clock) ? text : (string.IsNullOrEmpty(text) ? clock : text + " · " + clock);
        }

        public static float Bar(float distanceMetres, float radius, bool inside, float progress)
        {
            if (inside) return float.IsFinite(progress) ? Math.Clamp(progress, 0f, 1f) : 0f;
            return Approach(distanceMetres, radius);
        }

        public static string Distance(float metres, bool metric, IFormatProvider culture = null)
        {
            if (!float.IsFinite(metres) || metres < 0f) return "—";
            IFormatProvider provider = culture ?? CultureInfo.CurrentCulture;
            if (metric)
            {
                if (metres > 10000f) return (metres * 0.001f).ToString("F0", provider) + "km";
                if (metres > 1000f) return (metres * 0.001f).ToString("F1", provider) + "km";
                return metres.ToString("F0", provider) + "m";
            }

            float yards = metres * 1.09361f;
            return yards < 1000f
                ? yards.ToString("F0", provider) + "yd"
                : (metres * 0.000539957f).ToString("F1", provider) + "nm";
        }

        public static int DistanceStep(float metres, bool metric)
        {
            if (!float.IsFinite(metres) || metres < 0f) return -1;
            const int band = 100000000;
            if (metric)
            {
                if (metres > 10000f) return 3 * band + Step(metres * 0.001f);
                if (metres > 1000f) return 2 * band + Step(metres * 0.01f);
                return band + Step(metres);
            }

            float yards = metres * 1.09361f;
            return yards < 1000f ? 4 * band + Step(yards) : 5 * band + Step(metres * 0.00539957f);
        }

        private static int Step(float v) => (int)Math.Round(v, MidpointRounding.AwayFromZero);

        public static float RingAlpha(float radius, float distance)
        {
            if (!float.IsFinite(radius) || !float.IsFinite(distance) || radius <= 0f || distance <= 0.01f) return 0f;
            float value = radius * 20f / distance - 0.5f;
            return Math.Clamp(value, 0f, 1f);
        }

        public static string Clock(float seconds) => AvNum.TMinus(seconds);

        public static MarkerTone Tone(string status, float secondsRemaining)
        {
            if (Returning(status)) return MarkerTone.Ready;
            if (float.IsFinite(secondsRemaining) && secondsRemaining > 0f && secondsRemaining <= UrgentSeconds)
                return MarkerTone.Caution;
            return MarkerTone.Info;
        }

        public static float VicinityBand(float radius)
        {
            float safe = float.IsFinite(radius) && radius > 0f ? radius : 0f;
            return safe + Math.Max(safe * VicinityRadiusFactor, VicinityFloorMetres);
        }

        public static float Approach(float distanceMetres, float radius)
        {
            if (!float.IsFinite(distanceMetres) || !float.IsFinite(radius) || radius < 0f) return 0f;
            float band = VicinityBand(radius) - radius;
            if (band <= 0f) return 0f;
            float remaining = distanceMetres - radius;
            float ratio = 1f - remaining / band;
            return Math.Clamp(ratio, 0f, 1f);
        }
    }
}
