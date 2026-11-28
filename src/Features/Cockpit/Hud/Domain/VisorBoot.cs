using System;

namespace BoscaliSummer.Features.Hud.Domain
{
    internal enum BootMode : byte { None, Full, Resync }

    internal enum BootGroup : byte
    {
        Rim, Brow, Left, Board, Arcs,

        BoardShell, BoardPage, BoardWing, LeftCue, LeftComms, BrowCaption,
    }

    internal enum BootTone : byte { Ok, Info, Warn, Bad }

    internal sealed class BootLine
    {
        public string Tag, Detail, Result, Head;
        public BootTone Tone;
        public float StartS, ResolveS;
    }

    internal struct BootInputs
    {
        public bool Hmd;

        public bool HasNet, Online;

        public bool HasRadar, RadarOn;

        public int Stations;
        public bool HasSafety, Safe;

        public bool HasFuel, Bingo;
        public float Fuel;

        public string Field;
        public float FieldM;
        public bool Metric;

        public CmStation[] Cm;
        public int CmCount;
    }

    internal static class VisorBoot
    {
        public const float FullS = 3.4f, ResyncS = 1.0f;

        public const float ListStartS = 0.3f, ListEndS = 1.8f, TypeS = 0.15f, ResolveAfterS = 0.45f, MaxStepS = 0.2f;

        public const float CollapseS = 2.6f, OnlineFadeS = 0.3f;
        public const int MaxLines = 7, Cols = 30, TagWidth = 6, NameMax = 14;

        public const float SnapS = 0.18f;

        public static float Progress(BootLine[] lines, int count, float t)
        {
            if (count <= 0) return 1f;
            float done = 0f;
            for (int k = 0; k < count; k++) done += Clamp01((t - lines[k].StartS) / (lines[k].ResolveS - lines[k].StartS));
            return done / count;
        }

        public static float Duration(BootMode mode) => mode == BootMode.Full ? FullS : mode == BootMode.Resync ? ResyncS : 0f;

        public static BootMode ModeFor(bool seenBefore) => seenBefore ? BootMode.Resync : BootMode.Full;

        private static void Window(BootMode mode, BootGroup group, out float start, out float length)
        {
            if (mode == BootMode.Resync)
            {
                switch (group)
                {
                    case BootGroup.Rim: start = 0f; length = 0.35f; return;
                    case BootGroup.Brow: start = 0.15f; length = 0.2f; return;
                    case BootGroup.BrowCaption: start = 0.33f; length = 0.25f; return;
                    case BootGroup.Left: start = 0.23f; length = 0.2f; return;
                    case BootGroup.LeftCue: start = 0.27f; length = 0.2f; return;
                    case BootGroup.LeftComms: start = 0.31f; length = 0.2f; return;
                    case BootGroup.Board: start = 0.31f; length = 0.2f; return;
                    case BootGroup.BoardShell: start = 0.35f; length = 0.2f; return;
                    case BootGroup.BoardPage: start = 0.39f; length = 0.2f; return;
                    case BootGroup.BoardWing: start = 0.43f; length = 0.2f; return;
                    default: start = 0.4f; length = 0.45f; return;
                }
            }

            switch (group)
            {
                case BootGroup.Rim: start = 0.05f; length = 0.6f; return;
                case BootGroup.Brow: start = 1.2f; length = 0.5f; return;
                case BootGroup.BrowCaption: start = 1.7f; length = 0.5f; return;
                case BootGroup.Left: start = 1.3f; length = 0.4f; return;
                case BootGroup.LeftCue: start = 1.4f; length = 0.4f; return;
                case BootGroup.LeftComms: start = 1.5f; length = 0.4f; return;
                case BootGroup.Board: start = 1.42f; length = 0.4f; return;
                case BootGroup.BoardShell: start = 1.52f; length = 0.4f; return;
                case BootGroup.BoardPage: start = 1.62f; length = 0.4f; return;
                case BootGroup.BoardWing: start = 1.72f; length = 0.4f; return;
                default: start = 1.55f; length = 0.7f; return;
            }
        }

        public static float Reveal(BootMode mode, BootGroup group, float t)
        {
            if (mode == BootMode.None) return 1f;
            Window(mode, group, out float start, out float length);
            return Clamp01((t - start) / length);
        }

        public static float Flicker(float reveal, float t)
        {
            if (!(reveal > 0f)) return 0f;
            if (reveal >= 1f) return 1f;
            bool on = (((int)(t * 26f) + (int)(reveal * 9f)) & 1) == 0;
            return on ? 0.45f + 0.55f * reveal : 0.1f + 0.2f * reveal;
        }

        public static float SweepWidth(BootMode mode, float t)
        {
            float open = mode == BootMode.Resync ? 0.25f : 0.4f;
            return Ease(Clamp01(t / open));
        }

        public static float SweepAlpha(BootMode mode, float t)
        {
            float open = mode == BootMode.Resync ? 0.25f : 0.4f;
            return t < open ? 1f : Clamp01(1f - (t - open) / 0.2f);
        }

        public static float AlignLockS(BootMode mode) => mode == BootMode.Full ? 1.9f + 0.5f : 0.5f + 0.3f;

        public static void Align(BootMode mode, float t, out float half, out float alpha)
        {
            half = 26f; alpha = 0f;
            if (mode == BootMode.None) return;
            float start = mode == BootMode.Full ? 1.9f : 0.5f, converge = mode == BootMode.Full ? 0.5f : 0.3f;
            if (t < start) return;
            float k = Clamp01((t - start) / converge);
            half = 26f + 124f * (1f - Ease(k));
            if (k < 1f) { alpha = 0.9f; return; }
            float since = t - start - converge;
            if (mode == BootMode.Resync || since >= 0.4f) return;
            alpha = (((int)(since * 12f)) & 1) == 0 ? 0.9f : 0f;
        }

        public static float OnlineAlpha(BootMode mode, float t)
        {
            if (mode == BootMode.Full)
                return t < CollapseS ? 0f : Clamp01((FullS - t) / OnlineFadeS);
            if (mode == BootMode.Resync)
                return t < 0.2f ? 0f : Clamp01((ResyncS - t) / 0.25f);
            return 0f;
        }

        public static bool ListShown(BootMode mode, float t) => mode == BootMode.Full && t >= ListStartS && t < CollapseS;

        public static int BuildLines(in BootInputs i, BootLine[] into)
        {
            int n = 0;
            if (i.Hmd) n = Add(into, n, "HMD", "SYNC", "OK", BootTone.Ok);
            if (i.HasNet) n = Add(into, n, "NET", i.Online ? "ONLINE" : "SOLO", "OK", BootTone.Ok);
            if (i.HasRadar) n = Add(into, n, "RDR", "RADAR", i.RadarOn ? "EMIT" : "STBY", i.RadarOn ? BootTone.Warn : BootTone.Ok);
            if (i.Stations > 0 && i.HasSafety) n = Add(into, n, "STORES", i.Stations + " STN", i.Safe ? "SAFE" : "ARMED", i.Safe ? BootTone.Warn : BootTone.Ok);
            if (i.HasFuel)
            {
                int pct = (int)Math.Round(Clamp01(i.Fuel) * 100f);
                BootTone tone = i.Bingo || i.Fuel <= FuelEndurance.WarningLevel ? BootTone.Bad : i.Fuel <= FuelEndurance.CautionLevel ? BootTone.Warn : BootTone.Ok;
                n = Add(into, n, "FUEL", pct + "%", i.Bingo ? "BINGO" : tone == BootTone.Ok ? "OK" : "LOW", tone);
            }
            if (!string.IsNullOrEmpty(i.Field) && !float.IsNaN(i.FieldM) && !float.IsInfinity(i.FieldM))
            {
                n = Add(into, n, "NAV", ShortName(i.Field), Distance(i.FieldM, i.Metric), BootTone.Ok);
            }
            if (i.Cm != null && i.CmCount > 0) n = AddEw(into, n, i);
            Time(into, n);
            return n;
        }

        private static int AddEw(BootLine[] into, int n, in BootInputs i)
        {
            if (n >= MaxLines) return n;
            var words = new System.Text.StringBuilder(24);
            BootTone tone = BootTone.Ok;
            string result = "OK";
            int shown = 0;
            for (int k = 0; k < i.CmCount && shown < 2; k++)
            {
                CmStation s = i.Cm[k];
                if (s.Chargeable) continue;
                if (words.Length > 0) words.Append(' ');
                words.Append(HudCm.Word(s)).Append(' ').Append(s.Ammo);
                shown++;
                CmLevel level = HudCm.Level(s);
                if (level == CmLevel.Empty) { tone = BootTone.Bad; result = "EMPTY"; }
                else if (level == CmLevel.Low && tone != BootTone.Bad) { tone = BootTone.Warn; result = "LOW"; }
            }
            return shown == 0 ? n : Add(into, n, "EW", words.ToString(), result, tone);
        }

        public static string ShortName(string name)
        {
            if (name.Length <= NameMax) return name;
            int cut = name.LastIndexOf(' ', NameMax);
            return cut >= 5 ? name.Substring(0, cut) : name.Substring(0, NameMax);
        }

        private static int Add(BootLine[] into, int n, string tag, string detail, string result, BootTone tone)
        {
            if (n >= MaxLines || n >= into.Length) return n;
            BootLine line = into[n] ??= new BootLine();
            line.Tag = tag; line.Detail = detail; line.Result = result; line.Tone = tone;
            line.Head = tag.PadRight(TagWidth) + (tag.Length >= TagWidth ? " " : "") + detail;
            return n + 1;
        }

        private static void Time(BootLine[] into, int n)
        {
            float step = n > 1 ? Math.Min(MaxStepS, (ListEndS - ListStartS - ResolveAfterS) / (n - 1)) : 0f;
            for (int k = 0; k < n; k++)
            {
                into[k].StartS = ListStartS + k * step;
                into[k].ResolveS = into[k].StartS + ResolveAfterS;
            }
        }

        public static string Distance(float metres, bool metric) =>
            metric ? (int)Math.Round(metres / 1000f) + "KM" : (int)Math.Round(metres / 1852f) + "NM";

        public static bool Resolved(BootLine line, float t) => t >= line.ResolveS;

        public static int Left(char[] buf, BootLine line, float t)
        {
            if (t < line.StartS) return 0;
            string head = line.Head;
            int typed = (int)((t - line.StartS) / TypeS * head.Length);
            if (typed < head.Length)
            {
                for (int k = 0; k < typed; k++) buf[k] = head[k];
                return typed;
            }
            int n = head.Length;
            for (int k = 0; k < n; k++) buf[k] = head[k];
            int room = Math.Max(2, Cols - head.Length - 2 - line.Result.Length);
            float run = Clamp01((t - line.StartS - TypeS) / Math.Max(0.01f, line.ResolveS - line.StartS - TypeS));
            int dots = Resolved(line, t) ? room : (int)(room * run);
            if (dots > 0)
            {
                buf[n++] = ' ';
                for (int k = 0; k < dots; k++) buf[n++] = '.';
            }
            return n;
        }

        public static char Spin(float t) => "|/-\\"[((int)(t * 14f)) & 3];

        public static bool Typed(BootLine line, float t) => t >= line.StartS + TypeS;

        public static float Ease(float k) => 1f - (1f - k) * (1f - k);
        private static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
    }

    internal sealed class VisorBootClock
    {
        private float start, hold = float.NaN;

        public BootMode Mode { get; private set; }
        public bool Active => Mode != BootMode.None;
        public bool Held => !float.IsNaN(hold);

        public float Age(float now) => float.IsNaN(hold) ? now - start : hold;

        public void Start(BootMode mode, float now) { Mode = mode; start = now; }

        public void Hold(float seconds, float now)
        {
            if (seconds < 0f) { if (!float.IsNaN(hold)) start = now - hold; hold = float.NaN; return; }
            hold = seconds;
        }

        public void Cut() { Mode = BootMode.None; hold = float.NaN; }

        public bool Step(float now, bool allowed, bool warning)
        {
            if (Mode == BootMode.None) return false;
            if (!allowed || warning) { Cut(); return false; }
            if (float.IsNaN(hold) && Age(now) >= VisorBoot.Duration(Mode)) Cut();
            return Active;
        }
    }
}
