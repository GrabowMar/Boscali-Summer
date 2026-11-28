using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Hud.Domain.Scope
{
    internal enum StrikePhase : byte { Warn, Fall, Flight, Impact, Effect, Done }

    internal static class StrikeMath
    {
        public const int MaxTracks = 3;

        public const float Hold = 3.2f;

        public const float RodFall = 8f;

        public const float DangerCloseM = 1500f;

        public const float ConvergeSeconds = 3.2f;

        public const float TraceCaution = 60f, TraceWarning = 85f;

        public const float Top = 32f, BasePitch = 46f, LowerH = 100f, LowerRef = 174f, MaxPitch = 150f;

        public const float BesideLower = 140f;

        public static bool Kinetic(StrikeKind kind) => kind == StrikeKind.Rod || kind == StrikeKind.Prsm || kind == StrikeKind.Cruise;

        public static StrikePhase Phase(in StrikeTrack t)
        {
            if (t.Eta > 0f)
                return t.Kind == StrikeKind.Rod && t.Eta > RodFall ? StrikePhase.Warn : t.Kind == StrikeKind.Rod ? StrikePhase.Fall : StrikePhase.Flight;
            float since = -t.Eta;
            if (since < Hold) return StrikePhase.Impact;
            return since < t.Linger ? StrikePhase.Effect : StrikePhase.Done;
        }

        public static bool InFlight(in StrikeTrack t) => t.Eta > 0f;

        public static bool Live(in StrikeTrack t) => Phase(t) != StrikePhase.Done;

        public static float Along(in StrikeTrack t)
        {
            if (t.Eta <= 0f) return 1f;
            if (t.Kind == StrikeKind.Rod) return t.Eta >= RodFall ? 0f : 1f - t.Eta / RodFall;
            return Scalar.Clamp01(1f - t.Eta / Math.Max(0.1f, t.Lead));
        }

        public static float Curve(in StrikeTrack t)
        {
            float s = Along(t);
            return t.Kind == StrikeKind.Rod ? (float)Math.Pow(s, 1.7) : s;
        }

        public static float Dwell(in StrikeTrack t) => Scalar.Clamp01((t.Eta - RodFall) / Math.Max(1f, t.Lead - RodFall));

        public static int Leg(in StrikeTrack t) => 1 + Math.Min(Math.Max(0, t.Legs), (int)Math.Floor(Along(t) * (t.Legs + 1)));

        public static int LegCount(in StrikeTrack t) => Math.Max(0, t.Legs) + 1;

        public static int Soonest(StrikeTrack[] tracks, int count)
        {
            int best = -1;
            for (int i = 0; i < count && i < tracks.Length; i++)
                if (InFlight(tracks[i]) && (best < 0 || tracks[i].Eta < tracks[best].Eta)) best = i;
            return best;
        }

        public static bool Close(in StrikeTrack t) => Kinetic(t.Kind) && InFlight(t) && t.RangeM <= Math.Max(DangerCloseM, 3f * t.RadiusM);

        public static float Pitch(int n, float avail) => n <= 0 ? BasePitch : Math.Max(BasePitch, Math.Min(MaxPitch, (float)Math.Floor(avail / n)));

        public static float Start(int n, float pitch, float avail, bool lower) => lower ? Top : Top + Math.Max(0f, (avail - n * pitch) / 2f);

        public static float LowerTop(int tracks, float bodyH) => tracks > 0 ? bodyH - LowerH : Top + (bodyH - Top - LowerH) / 2f;

        public static float Depth(float pitch) => (pitch - 16f) / 30f;

        public static ScopeTone TraceTone(float trace) => trace >= TraceWarning ? ScopeTone.Red : trace >= TraceCaution ? ScopeTone.Amber : ScopeTone.Ink;

        public static float SatFill(float left, float total) => total <= 0f ? 0f : Scalar.Clamp01(left / total);

        public static bool SatLate(float left) => left > 0f && left < 4f;

        public const float AllocFull = 60f;
    }
}
