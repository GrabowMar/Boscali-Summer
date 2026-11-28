using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Hud.Domain
{
    internal enum CueSource : byte { Action, Reserve, Allocation, Score }

    internal enum CueClass : byte { Sys, Wpn, Dmg, Funds, Rsv, Msn }

    internal enum CueSeverity : byte { Normal, Caution, Alert }

    internal static class CueWords
    {
        public static string Of(CueClass c)
        {
            switch (c)
            {
                case CueClass.Wpn: return "WPN";
                case CueClass.Dmg: return "DMG";
                case CueClass.Funds: return "FUNDS";
                case CueClass.Rsv: return "RSV";
                case CueClass.Msn: return "MSN";
                default: return "SYS";
            }
        }
    }

    internal sealed class Cue
    {
        public CueSource Source;
        public CueClass Class;
        public CueSeverity Severity;

        public string Text;

        public float Size;
        public float Arrival, Life;

        public float Start;

        public int Serial;

        public int Seed;

        public float Age(float now) => now - Start;
        public bool Alive(float now) => now - Start < Life;
    }

    internal sealed class CueLog
    {
        public const int Capacity = 4, MaxShown = 2;
        public const float MinLife = 1.2f, DefaultSeconds = 5f, MaxSeconds = 60f;

        public const float MissSeconds = 0.6f;
        private const int Sources = 4;

        private readonly Cue[] ring = new Cue[Capacity];
        private readonly float[] missSince = { float.NaN, float.NaN, float.NaN, float.NaN };
        private int count, serial;

        public int Count => count;

        public Cue this[int i] => ring[i];

        public void Clear()
        {
            Array.Clear(ring, 0, ring.Length);
            count = 0;
            for (int i = 0; i < Sources; i++) missSince[i] = float.NaN;
        }

        public Cue Add(CueSource source, string rich, CueSeverity severity, float arrival, float seconds, CueClass? forced = null)
        {
            Tick(arrival);
            string plain = CueText.Plain(rich);
            if (plain.Length == 0) return null;
            CueClass cls = forced ?? CueText.Classify(plain, source, ref severity);
            string text = CueFit.Fit(plain, out float size);
            if (count == Capacity)
            {
                Array.Copy(ring, 1, ring, 0, Capacity - 1);
                count--;
            }
            float start = count > 0 ? CueTimeline.StartOf(arrival, ring[count - 1].Arrival, ring[count - 1].Start) : arrival;
            var cue = new Cue
            {
                Source = source, Class = cls, Severity = severity, Text = text, Size = size,
                Arrival = arrival, Start = start, Life = CueTimeline.LifeOf(seconds), Serial = ++serial,
                Seed = unchecked((int)Deterministic.HashString(text))
            };
            ring[count++] = cue;
            return cue;
        }

        public void Tick(float now)
        {
            if (count > 0 && now + 0.5f < ring[count - 1].Arrival) Clear();
        }

        public int LiveCount(CueSource source, float now)
        {
            int n = 0;
            for (int i = 0; i < count; i++) if (ring[i].Source == source && ring[i].Alive(now)) n++;
            return n;
        }

        public static bool Shows(BoardDeclutter level, Cue cue) => level != BoardDeclutter.Minimal || cue.Severity != CueSeverity.Normal;

        public int Select(float now, BoardDeclutter level, int chargeMask, Cue[] into)
        {
            int n = 0;
            for (int i = count - 1; i >= 0 && n < into.Length && n < MaxShown; i--)
            {
                Cue c = ring[i];
                if (c.Alive(now) && (chargeMask >> (int)c.Source & 1) != 0 && Shows(level, c)) into[n++] = c;
            }
            return n;
        }

        public static int Signature(float now, BoardDeclutter level, int chargeMask, Cue[] shown, int count)
        {
            unchecked
            {
                int h = 17 + (int)level * 7 + chargeMask * 131;
                for (int i = 0; i < count; i++)
                {
                    h = h * 31 + shown[i].Serial;
                    h = h * 31 + CueTimeline.Stage(now - shown[i].Start, shown[i].Life);
                    h = h * 31 + CueTimeline.SlideStage(now - shown[i].Arrival);
                }
                return h;
            }
        }

        public bool Healthy(CueSource source, float now, bool nativeShowing)
        {
            int s = (int)source;
            if (!nativeShowing || LiveCount(source, now) > 0) { missSince[s] = float.NaN; return true; }
            if (float.IsNaN(missSince[s])) missSince[s] = now;
            return now - missSince[s] <= MissSeconds;
        }
    }
}
