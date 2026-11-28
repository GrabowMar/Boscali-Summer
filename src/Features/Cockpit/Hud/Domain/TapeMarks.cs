using System;

namespace BoscaliSummer.Features.Hud.Domain
{
    internal enum TapeTone : byte { Warning, Caution, Hi }

    internal struct TapeFrame
    {
        public float CentreX, TickY, PxPerDeg, HalfRangeDeg;
        public bool Valid => PxPerDeg > 0.01f && HalfRangeDeg > 1f;
    }

    internal struct TapeMark
    {
        public float Abs;
        public TapeTone Tone;
        public string Label;

        public float Urgency;

        public int Beyond;

        public float X, LabelDx, LabelW;
        public bool Low;
    }

    internal static class TapeBearings
    {
        public static float Wrap180(float deg)
        {
            if (float.IsNaN(deg) || float.IsInfinity(deg)) return 0f;
            deg %= 360f;
            return deg > 180f ? deg - 360f : deg <= -180f ? deg + 360f : deg;
        }

        public static float RelativeBearing(float dx, float dz, float headingDeg) =>
            Wrap180((float)(Math.Atan2(dx, dz) * 180.0 / Math.PI) - headingDeg);

        public static float CompassBearing(float dx, float dz) =>
            (float)((Math.Atan2(dx, dz) * 180.0 / Math.PI % 360.0 + 360.0) % 360.0);

        public static float X(float relDeg, in TapeFrame tape, out int beyond)
        {
            float rel = Wrap180(relDeg);
            beyond = rel > tape.HalfRangeDeg ? 1 : rel < -tape.HalfRangeDeg ? -1 : 0;
            float shown = beyond != 0 ? beyond * tape.HalfRangeDeg : rel;
            return tape.CentreX + shown * tape.PxPerDeg;
        }
    }

    internal static class TapeLayout
    {
        public const int MaxMarks = 6;

        public const float TriGap = 3f, TriDepth = 7f, TriHalf = 4f, ChevronOut = 12f, ChevronSize = 7f;

        public const float LabelDrop = 19f, LowLabelDrop = 58f;

        public const float CentreClear = 48f;

        public const float CharW = 7.8f, LabelPad = 4f, LabelGap = 12f;

        public static float LabelWidth(int chars) => chars * CharW + LabelPad;
    }

    internal sealed class TapeMarkSet
    {
        private const int Capacity = 24;
        private readonly TapeMark[] candidates = new TapeMark[Capacity];
        private readonly TapeMark[] shown = new TapeMark[TapeLayout.MaxMarks];
        private int count;

        public int Count { get; private set; }
        public TapeMark this[int i] => shown[i];

        public void Clear() { count = 0; Count = 0; }

        public void Add(float compassDeg, TapeTone tone, string label, float urgency)
        {
            if (count >= Capacity || string.IsNullOrEmpty(label) || float.IsNaN(compassDeg) || float.IsInfinity(compassDeg)) return;
            candidates[count++] = new TapeMark { Abs = compassDeg, Tone = tone, Label = label, Urgency = float.IsNaN(urgency) ? 1000f : urgency };
        }

        public void Resolve(float headingDeg, in TapeFrame tape)
        {
            for (int i = 1; i < count; i++)
            {
                TapeMark c = candidates[i];
                float rc = Math.Abs(TapeBearings.Wrap180(c.Abs - headingDeg));
                int j = i - 1;
                while (j >= 0 && (candidates[j].Urgency > c.Urgency || (candidates[j].Urgency == c.Urgency && Math.Abs(TapeBearings.Wrap180(candidates[j].Abs - headingDeg)) > rc))) { candidates[j + 1] = candidates[j]; j--; }
                candidates[j + 1] = c;
            }
            Count = 0;
            for (int i = 0; i < count && Count < TapeLayout.MaxMarks; i++)
            {
                TapeMark c = candidates[i];
                c.X = TapeBearings.X(c.Abs - headingDeg, tape, out c.Beyond);
                c.LabelW = TapeLayout.LabelWidth(c.Label.Length);
                c.Low = Math.Abs(c.X - tape.CentreX) < TapeLayout.CentreClear;
                if (c.Beyond != 0 && PinnedTwin(c)) continue;
                if (!Place(ref c, tape)) continue;
                shown[Count++] = c;
            }
        }

        private bool PinnedTwin(in TapeMark c)
        {
            for (int k = 0; k < Count; k++)
                if (shown[k].Beyond == c.Beyond && shown[k].Label == c.Label) return true;
            return false;
        }

        private bool Place(ref TapeMark c, in TapeFrame tape)
        {
            float reach = tape.HalfRangeDeg * tape.PxPerDeg + 40f;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                float dx = 0f;
                if (attempt > 0)
                {
                    float shift = 0f;
                    for (int k = 0; k < Count; k++)
                    {
                        if (shown[k].Low != c.Low) continue;
                        float need = (shown[k].LabelW + c.LabelW) * 0.5f + TapeLayout.LabelGap - Math.Abs(shown[k].X + shown[k].LabelDx - c.X);
                        if (need > 0f) { shift = need; break; }
                    }
                    dx = attempt == 1 ? shift : -shift;
                    if (shift <= 0f) return false;
                }
                float centre = c.X + dx;
                if (Math.Abs(centre - tape.CentreX) > reach) continue;
                bool clash = false;
                for (int k = 0; k < Count && !clash; k++)
                    clash = shown[k].Low == c.Low && Math.Abs(shown[k].X + shown[k].LabelDx - centre) < (shown[k].LabelW + c.LabelW) * 0.5f + TapeLayout.LabelGap;
                if (clash) continue;
                c.LabelDx = dx;
                return true;
            }
            return false;
        }

        public int Signature()
        {
            int s = Count;
            for (int i = 0; i < Count; i++)
            {
                TapeMark c = shown[i];
                s = s * 31 + (int)c.Tone;
                s = s * 31 + c.Label.GetHashCode();
                s = s * 31 + c.Beyond;
                s = s * 31 + (c.Low ? 1 : 0);
                s = s * 31 + (int)Math.Round(c.LabelDx);
            }
            return s;
        }
    }

    internal static class TapeLabels
    {
        private static readonly string[] Missiles = new string[10];

        public static string Missile(int number)
        {
            int n = Math.Max(0, Math.Min(9, number));
            return Missiles[n] ??= "M" + n;
        }
    }

    internal static class VisorFrameMath
    {
        public static float LadderTop(float boardBottom) =>
            boardBottom > 0f ? Math.Max(300f, (float)Math.Ceiling((boardBottom + 8f) / 50f) * 50f) : 300f;
    }
}
