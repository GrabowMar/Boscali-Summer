using System.Collections.Generic;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Features.Strategic.Nation.Domain
{
    internal struct NationWorld
    {
        public int[] Stock, Target;
        public bool[] Aircraft;
        public int Rows;
        public int HeldAirbases;

        public int InitialPlants;
        public float Funds, Stability;
        public int Escalation;

        public float FactoryCost, BuildSeconds;
    }

    internal enum NationEventKind : byte { FactoryBuilt, Produced }

    internal struct NationEvent
    {
        public NationEventKind Kind;

        public int A;

        public int B;
    }

    internal sealed class Plant
    {
        public int Id;
        public LineKind Kind;
        public int Row = -1;
        public bool Pinned, Resting;

        public float NextAt;
        public float Interval;

        public float RaidedUntil;
    }

    internal sealed class NationBook
    {
        public EconomyPolicy Economy = EconomyPolicy.Balanced;
        public PriorityPolicy Priority = PriorityPolicy.Balanced;
        public float EconomyLockUntil, PriorityLockUntil;
        public bool Building;
        public float BuildStart, BuildEnd;

        public float Boost = 1f;
        public readonly List<Plant> Plants = new List<Plant>(NationRules.MaxPlants);

        public bool Dirty = true;

        public Plant Find(int id)
        {
            for (int i = 0; i < Plants.Count; i++) if (Plants[i].Id == id) return Plants[i];
            return null;
        }

        public void AddPlant(int id)
        {
            if (Find(id) != null || Plants.Count >= NationRules.MaxPlants) return;
            Plants.Add(new Plant { Id = id });
            Dirty = true;
        }

        public void RemovePlant(int id)
        {
            for (int i = Plants.Count - 1; i >= 0; i--)
                if (Plants[i].Id == id) { Plants.RemoveAt(i); Dirty = true; }
        }

        public int ConstructionPlants()
        {
            int n = 0;
            for (int i = 0; i < Plants.Count; i++) if (Plants[i].Kind == LineKind.Construction) n++;
            return n;
        }

        public NationOutcome SetEconomy(EconomyPolicy value, float now)
        {
            if (value > EconomyPolicy.War) return NationOutcome.Unknown;
            if (value == Economy) return NationOutcome.Ok;
            if (now < EconomyLockUntil) return NationOutcome.Locked;
            Economy = value;
            EconomyLockUntil = now + NationRules.PolicyLockSeconds;
            Dirty = true;
            return NationOutcome.Ok;
        }

        public NationOutcome SetPriority(PriorityPolicy value, float now)
        {
            if (value > PriorityPolicy.Ground) return NationOutcome.Unknown;
            if (value == Priority) return NationOutcome.Ok;
            if (now < PriorityLockUntil) return NationOutcome.Locked;
            Priority = value;
            PriorityLockUntil = now + NationRules.PolicyLockSeconds;
            Dirty = true;
            return NationOutcome.Ok;
        }

        public NationOutcome SetLine(int plantId, LineKind kind, int row, bool aircraft, int rows)
        {
            Plant plant = Find(plantId);
            if (plant == null) return NationOutcome.Unknown;
            if (kind == LineKind.Construction) row = -1;
            else if (row < 0 || row >= rows) return NationOutcome.Unknown;
            else kind = aircraft ? LineKind.Aircraft : LineKind.Vehicle;
            if (plant.Kind != kind || plant.Row != row) plant.NextAt = 0f;
            plant.Kind = kind;
            plant.Row = row;
            plant.Pinned = true;
            Dirty = true;
            return NationOutcome.Ok;
        }

        public NationOutcome Unpin(int plantId)
        {
            Plant plant = Find(plantId);
            if (plant == null) return NationOutcome.Unknown;
            if (plant.Pinned) { plant.Pinned = false; Dirty = true; }
            return NationOutcome.Ok;
        }

        public NationOutcome StartBuild(float now, in NationWorld w, bool free, out float charged)
        {
            charged = 0f;
            if (Building) return NationOutcome.Busy;
            if (Plants.Count >= NationRules.Slots(w.HeldAirbases, w.InitialPlants)) return NationOutcome.NoSlot;
            float cost = w.FactoryCost > 0f ? w.FactoryCost : NationRules.FactoryCost;
            if (!free && w.Funds < cost) return NationOutcome.NoFunds;
            Building = true;
            BuildStart = now;
            BuildEnd = now + NationRules.BuildSeconds(ConstructionPlants(), w.BuildSeconds > 0f ? w.BuildSeconds : NationRules.FactoryBuildSeconds);
            charged = free ? 0f : cost;
            Dirty = true;
            return NationOutcome.Ok;
        }

        public void Tick(float now, in NationWorld w, List<NationEvent> events)
        {
            if (Building && now >= BuildEnd)
            {
                Building = false;
                events.Add(new NationEvent { Kind = NationEventKind.FactoryBuilt });
                Dirty = true;
            }

            float output = NationRules.Output(Economy, w.Stability) * (Boost > 0f ? Boost : 1f);
            for (int i = 0; i < Plants.Count; i++)
            {
                Plant plant = Plants[i];
                if (plant.Kind != LineKind.Aircraft && plant.Kind != LineKind.Vehicle) { plant.Resting = false; continue; }
                if (plant.Row < 0 || plant.Row >= w.Rows) { plant.Kind = LineKind.Idle; plant.Row = -1; Dirty = true; continue; }
                plant.Interval = NationRules.UnitSeconds(plant.Kind == LineKind.Aircraft) / (output > 0.1f ? output : 0.1f);
                if (now < plant.RaidedUntil) { plant.NextAt = now + plant.Interval; continue; }
                if (plant.NextAt <= 0f) plant.NextAt = now + plant.Interval;
                int target = w.Target[plant.Row] > 0 ? w.Target[plant.Row] : 1;
                bool resting = w.Stock[plant.Row] >= (plant.Pinned ? target * 2 : target);
                if (resting != plant.Resting) { plant.Resting = resting; Dirty = true; }
                if (resting || now < plant.NextAt) continue;
                w.Stock[plant.Row]++;
                plant.NextAt = now + plant.Interval;
                events.Add(new NationEvent { Kind = NationEventKind.Produced, A = plant.Id, B = plant.Row });
                Dirty = true;
            }
        }
    }

    internal static class AutoStaff
    {
        public static bool Run(NationBook book, in NationWorld w, float now)
        {
            float cost = w.FactoryCost > 0f ? w.FactoryCost : NationRules.FactoryCost;
            float ratio = StockRatio(w);
            book.SetEconomy(ratio < 0.5f ? EconomyPolicy.War : ratio >= 1f && w.Funds < cost ? EconomyPolicy.Civilian : EconomyPolicy.Balanced, now);

            AssignLines(book, w);

            return !book.Building && book.Plants.Count < NationRules.Slots(w.HeldAirbases, w.InitialPlants) &&
                w.Funds >= cost * NationRules.StaffBuildReserve;
        }

        private static float StockRatio(in NationWorld w)
        {
            int stock = 0, target = 0;
            for (int i = 0; i < w.Rows; i++) { stock += w.Stock[i] < w.Target[i] ? w.Stock[i] : w.Target[i]; target += w.Target[i]; }
            return target > 0 ? (float)stock / target : 1f;
        }

        private static readonly int[] assigned = new int[NationRules.MaxStockRows];

        public static void AssignLines(NationBook book, in NationWorld w)
        {
            int rows = w.Rows < assigned.Length ? w.Rows : assigned.Length;
            for (int i = 0; i < rows; i++) assigned[i] = 0;
            bool crew = false;
            foreach (Plant p in book.Plants)
            {
                if (!p.Pinned) continue;
                if (p.Kind == LineKind.Construction) crew = true;
                else if (p.Row >= 0 && p.Row < rows) assigned[p.Row]++;
            }
            foreach (Plant p in book.Plants)
            {
                if (p.Pinned) continue;
                bool keeps = p.Kind == LineKind.Construction ? book.Building && !crew
                    : (p.Kind == LineKind.Aircraft || p.Kind == LineKind.Vehicle) && p.Row >= 0 && p.Row < rows && Need(w, p.Row, book.Priority) > 0f;
                if (!keeps) { p.Kind = LineKind.Idle; continue; }
                if (p.Kind == LineKind.Construction) crew = true; else assigned[p.Row]++;
            }
            foreach (Plant p in book.Plants)
            {
                if (p.Pinned || p.Kind != LineKind.Idle) continue;
                LineKind kind = LineKind.Idle;
                int row = -1;
                if (book.Building && !crew) { kind = LineKind.Construction; crew = true; }
                else
                {
                    float best = 0f;
                    for (int i = 0; i < rows; i++)
                    {
                        float score = Need(w, i, book.Priority);
                        if (score > best) { best = score; row = i; }
                    }
                    if (row >= 0) { kind = w.Aircraft[row] ? LineKind.Aircraft : LineKind.Vehicle; assigned[row]++; }
                }
                if (kind != p.Kind || row != p.Row) { p.NextAt = 0f; book.Dirty = true; }
                p.Kind = kind;
                p.Row = row;
            }
        }

        private static float Need(in NationWorld w, int row, PriorityPolicy priority)
        {
            int target = w.Target[row];
            if (target <= 0) return 0f;
            float weight = priority == PriorityPolicy.Balanced ? 1f : (priority == PriorityPolicy.Air) == w.Aircraft[row] ? 2f : 1f;
            return (target - w.Stock[row] - assigned[row]) / (float)target * weight;
        }
    }
}
