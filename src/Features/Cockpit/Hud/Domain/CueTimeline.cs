using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Hud.Domain
{
    internal static class CueTimeline
    {
        public const float ShowSeconds = 0.32f, SnapSeconds = 0.14f, FlashSeconds = 0.12f, FadeSeconds = 0.35f, SlideSeconds = 0.12f;

        public const float GroupSeconds = 0.05f, StaggerSeconds = 0.09f;

        public const float BracketRun = 46f;

        public const float CharSeconds = 0.025f, DecodeSeconds = 0.3f;

        public static readonly float[] Steps = { 1f, 0.55f, 0.85f, 0.3f, 0f };

        public static float LifeOf(float seconds)
        {
            if (!float.IsFinite(seconds) || seconds <= 0f) seconds = CueLog.DefaultSeconds;
            return Math.Min(CueLog.MaxSeconds, Math.Max(CueLog.MinLife, seconds));
        }

        public static float StartOf(float arrival, float previousArrival, float previousStart)
        {
            float later = previousStart + StaggerSeconds;
            return arrival - previousArrival <= GroupSeconds && later > arrival ? later : arrival;
        }

        public static float FadeT(float age, float life) => Scalar.Clamp01((age - (life - FadeSeconds)) / FadeSeconds);

        internal static float EaseOut(float t) { t = 1f - Scalar.Clamp01(t); return 1f - t * t * t; }

        public static float BracketOffset(float age, float life)
        {
            if (age >= life - FadeSeconds) { float t = FadeT(age, life); return BracketRun * t * t; }
            return BracketRun * (1f - EaseOut(age / SnapSeconds));
        }

        public static int Locked(float age, int length)
        {
            if (length <= 0) return 0;
            if (age <= 0f) return 0;
            float per = Math.Min(CharSeconds, DecodeSeconds / length);
            return Math.Min(length, (int)((age + 0.002f) / per));
        }

        public static float Alpha(float age, float life)
        {
            if (age < 0f || age >= life) return 0f;
            if (age < life - FadeSeconds) return 1f;
            int step = (int)((age - (life - FadeSeconds)) / (FadeSeconds / Steps.Length));
            return Steps[Math.Min(Steps.Length - 1, Math.Max(0, step))];
        }

        public static bool Flash(float age) => age >= 0f && age < FlashSeconds;

        public static float Slide(float newerAge) => EaseOut(newerAge / SlideSeconds);

        public static int Stage(float age, float life)
        {
            if (age < 0f) return -2;
            if (age >= life) return -1;
            bool moving = age < ShowSeconds || age >= life - FadeSeconds;
            return moving ? 1 + (int)(Math.Max(0f, age) * 60f) : 0;
        }

        public static int SlideStage(float sinceArrival) => sinceArrival >= 0f && sinceArrival < SlideSeconds + 0.017f ? 1 + (int)(sinceArrival * 60f) : 0;

        public static ScopeTone Raise(ScopeTone tone)
        {
            switch (tone)
            {
                case ScopeTone.Dim:
                case ScopeTone.Faint: return ScopeTone.Ink;
                case ScopeTone.Ink: return ScopeTone.Hi;
                default: return ScopeTone.White;
            }
        }

        public static ScopeTone ToneOf(CueSeverity severity) => severity == CueSeverity.Alert ? ScopeTone.Red : severity == CueSeverity.Caution ? ScopeTone.Amber : ScopeTone.Ink;
    }

    internal static class CueDecode
    {
        public const string Glyphs = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";

        public const float TickHz = 30f;

        public static int Fill(char[] into, string text, float age, int seed)
        {
            int n = Math.Min(into.Length, text.Length), locked = CueTimeline.Locked(age, text.Length), tick = (int)(Math.Max(0f, age) * TickHz);
            for (int i = 0; i < n; i++)
            {
                char c = text[i];
                into[i] = i < locked || c == ' ' ? c : Glyphs[(int)(Mix(seed, i, tick) % (uint)Glyphs.Length)];
            }
            return n;
        }

        private static uint Mix(int seed, int place, int tick)
        {
            unchecked
            {
                uint h = (uint)seed * 2654435761u + (uint)place * 40503u + (uint)tick * 2246822519u + 374761393u;
                h ^= h >> 15; h *= 2246822519u;
                h ^= h >> 13; h *= 3266489917u;
                h ^= h >> 16;
                return h;
            }
        }
    }

    internal static class CueLayout
    {
        public const float Left = 12f, Width = 281f, Pitch = 24f, ShelfBlock = 16f;

        public const float TextInset = 12f, HugGap = 8f, Arm = 5f;

        public const float ShelfRow = 4f, MessageRow = 11f, UnderlineRow = 21f, BracketTop = 1f, BracketBottom = 21f, BareLift = 0f;

        public static float ShelfWidth(int captionChars) => (float)Math.Ceiling(TextInset + captionChars * 12f * 0.65f + 4f + 40f - 0.001f);

        public static float Offset(Cue[] shown, int place, float now)
        {
            float y = 0f;
            for (int k = 0; k < place; k++) y += Pitch * CueTimeline.Slide(now - shown[k].Arrival);
            return y;
        }
    }
}
