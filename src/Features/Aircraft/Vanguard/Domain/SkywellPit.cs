using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace BoscaliSummer.Features.Vanguard.Domain
{
    internal enum PitOrder : byte { Both = 0, Fuel = 1, Munitions = 2 }

    internal enum PitJobKind : byte { None = 0, Fuel = 1, Handoff = 2, Cassette = 3 }

    internal static class PitFlags
    {
        public const ushort HotBreak = 1;
        public const ushort Nothing = 2;
        public const ushort FuelStockOut = 4;
        public const ushort MunitionStockOut = 8;
        public const ushort Capped = 16;
        public const ushort ZoneLost = 32;
        public const ushort OverSpeed = 64;
        public const ushort Refused = 128;
        public const ushort AutoReel = 256;
    }

    internal static class PitRelease
    {
        public const byte None = 0;
        public const byte Served = 1;
        public const byte ZoneLost = 2;
        public const byte HotBreak = 3;
        public const byte Aborted = 4;
    }

    internal struct PitStation
    {
        public int Index, Missing, Full;
        public float MassPerRound, CostPerRound;
        public bool Skip, Belt;
    }

    internal struct PitJob
    {
        public PitJobKind Kind;
        public int Station, Rounds;
        public float Seconds;
        public float Commit;
    }

    internal static class PitPlan
    {
        public const float FuelFlowKgS = 400f, FuelPlug = 0.9f, FuelUnplug = 0.6f, FuelMinFlow = 1.2f, FuelMaxFlow = 12f, FuelFirstBelow = 0.35f;
        public const float HandoffSeconds = SkywellHandoff.Total;
        public const float TravelSeconds = 1.3f;
        public const float MaxSeconds = 30f, HotBreakTti = 7f, HotBreakClosing = 20f, FuelNeedFloorKg = 50f;
        public const int MaxJobs = 8;

        private static readonly List<PitStation> candidates = new List<PitStation>(16);
        private static readonly List<PitJob> munitions = new List<PitJob>(16);

        public static float FuelSeconds(float needKg) =>
            FuelPlug + Mathf.Clamp(needKg / FuelFlowKgS, FuelMinFlow, FuelMaxFlow) + FuelUnplug;

        public static bool FuelFirst(float fuelFraction) => fuelFraction < FuelFirstBelow;

        public static int Afford(PitStation s, int want, ref float funds, bool free)
        {
            if (s.Skip || want <= 0 || s.MassPerRound <= 0f) return 0;
            int byFunds = free || s.CostPerRound <= 0f ? int.MaxValue : Mathf.FloorToInt(funds / s.CostPerRound);
            int rounds = Mathf.Max(0, Mathf.Min(want, byFunds));
            if (!free) funds -= rounds * s.CostPerRound;
            return rounds;
        }

        private static int Compare(PitStation a, PitStation b, int priority)
        {
            bool pa = a.Index == priority, pb = b.Index == priority;
            if (pa != pb) return pa ? -1 : 1;
            long loadedA = (long)(a.Full - a.Missing) * b.Full, loadedB = (long)(b.Full - b.Missing) * a.Full;
            if (a.Full > 0 && b.Full > 0 && loadedA != loadedB) return loadedA < loadedB ? -1 : 1;
            return a.Index.CompareTo(b.Index);
        }

        public static int Plan(PitOrder order, float fuelNeedKg, float fuelFraction, float fuelStockKg, IList<PitStation> stations,
            int priority, int magazineRounds, float funds, bool free, List<PitJob> into, out bool capped)
        {
            into.Clear();
            bool wantFuel = order != PitOrder.Munitions && fuelStockKg >= 1f && fuelNeedKg >= FuelNeedFloorKg;
            float fuelSeconds = FuelSeconds(Mathf.Min(fuelNeedKg, fuelStockKg));
            var fuel = new PitJob { Kind = PitJobKind.Fuel, Station = -1, Seconds = fuelSeconds, Commit = fuelSeconds - FuelUnplug };

            munitions.Clear();
            if (order != PitOrder.Fuel)
            {
                candidates.Clear();
                for (int i = 0; i < stations.Count; i++)
                {
                    PitStation s = stations[i];
                    if (s.Skip || s.Missing <= 0 || s.MassPerRound <= 0f) continue;
                    int at = candidates.Count;
                    while (at > 0 && Compare(s, candidates[at - 1], priority) < 0) at--;
                    candidates.Insert(at, s);
                }
                int slots = Mathf.Clamp(magazineRounds, 0, SkywellMagazine.Rounds);
                float fundsLeft = funds;
                foreach (PitStation s in candidates)
                {
                    if (slots <= 0) break;
                    if (s.Belt)
                    {
                        int bullets = Afford(s, s.Missing, ref fundsLeft, free);
                        if (bullets <= 0) continue;
                        munitions.Add(new PitJob { Kind = PitJobKind.Cassette, Station = s.Index, Rounds = bullets, Seconds = HandoffSeconds, Commit = SkywellHandoff.CommitAt });
                        slots--;
                        continue;
                    }
                    int take = Afford(s, Mathf.Min(s.Missing, slots), ref fundsLeft, free);
                    for (int k = 0; k < take; k++)
                        munitions.Add(new PitJob { Kind = PitJobKind.Handoff, Station = s.Index, Rounds = 1, Seconds = HandoffSeconds, Commit = SkywellHandoff.CommitAt });
                    slots -= take;
                }
            }

            bool fuelFirst = order == PitOrder.Both && FuelFirst(fuelFraction);
            if (wantFuel && fuelFirst) into.Add(fuel);
            into.AddRange(munitions);
            if (wantFuel && !fuelFirst) into.Add(fuel);

            for (int i = 1; i < into.Count; i++)
            {
                PitJob previous = into[i - 1], job = into[i];
                bool moves = job.Kind == PitJobKind.Fuel ? previous.Kind != PitJobKind.Fuel : previous.Kind == PitJobKind.Fuel || previous.Station != job.Station;
                if (!moves) continue;
                job.Seconds += TravelSeconds;
                job.Commit += TravelSeconds;
                into[i] = job;
            }

            float total = 0f;
            int keep = 0;
            while (keep < into.Count && keep < MaxJobs && total + into[keep].Seconds <= MaxSeconds) total += into[keep++].Seconds;
            capped = keep < into.Count;
            into.RemoveRange(keep, into.Count - keep);
            return into.Count;
        }

        public static float TimeToImpact(Vector3 hostPos, Vector3 hostVel, Vector3 mslPos, Vector3 mslVel)
        {
            Vector3 rel = mslPos - hostPos;
            float range = rel.magnitude;
            if (range < 1e-3f) return 0f;
            float closing = -Vector3.Dot(mslVel - hostVel, rel) / range;
            return closing <= HotBreakClosing ? float.PositiveInfinity : range / closing;
        }
    }

    internal static class PitCopy
    {
        public static string Pips(int done, int count)
        {
            const int cells = 5;
            int filled = count <= 0 ? 0 : Mathf.Clamp(done * cells / count, 0, cells);
            var s = new System.Text.StringBuilder("[", cells + 2);
            for (int i = 0; i < cells; i++) s.Append(i < filled ? '#' : i == filled ? '>' : '-');
            return s.Append(']').ToString();
        }

        public static string OrderLabel(PitOrder order) => order == PitOrder.Fuel ? "FUEL ONLY" : order == PitOrder.Munitions ? "MUNITIONS ONLY" : "BOTH";

        public static string Kg(float kg) => (Mathf.Round(kg / 10f) * 10f).ToString("N0", CultureInfo.InvariantCulture);

        public static string Rounds(int left) => "RDS " + Mathf.Clamp(left, 0, SkywellMagazine.Rounds) + "/" + SkywellMagazine.Rounds;
    }
}
