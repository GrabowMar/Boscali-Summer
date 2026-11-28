using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Orders;

namespace BoscaliSummer.Features.Wing.Domain.Ground
{
    internal static class LineupPlanner
    {
        public static float SideMargin = 10f, RowGap = 30f, ThresholdMargin = 40f;
        public static int MaxAbreast = 4;

        public static int Abreast(float runwayWidth, float span) =>
            Math.Max(1, Math.Min(MaxAbreast, (int)Math.Floor(runwayWidth / Math.Max(1f, span + SideMargin))));

        public static Vec3 Slot(RunwaySample r, bool reverse, int row, int column, int abreast, int rows)
        {
            Vec3 threshold = reverse ? r.End : r.Start;
            Vec3 dir = r.Direction(reverse);
            Vec3 side = Vec3.Cross(Vec3.Up, dir);
            float along = ThresholdMargin + (Math.Max(1, rows) - 1 - row) * RowGap;
            float lane = r.Width / Math.Max(1, abreast);
            float lateral = (column - 0.5f * (abreast - 1)) * lane;
            return threshold + dir * along + side * lateral;
        }
    }

    internal static class TakeoffRuns
    {
        public static float FullFuelMetres(string unitName) => unitName == "SFB-81 Darkreach" ? 1900f : 0f;

        public static float NeedMetres(string unitName, int fuelPercent) => FullFuelMetres(unitName) * Math.Min(100, Math.Max(0, fuelPercent)) / 100f;

        public static bool Short(string unitName, float runwayMetres, int fuelPercent)
        {
            float need = NeedMetres(unitName, fuelPercent);
            return need > 0f && runwayMetres > 0f && runwayMetres < need;
        }
    }

    internal sealed class DepartureSequencer
    {
        public static float RowInterval = 10f, GatherTimeout = 90f, ClearHeight = 75f;

        public bool NativeLandingPending, RunwayBusy;
        public bool RunwayLocked { get; private set; }

        private readonly List<int> expected = new List<int>();
        private readonly List<int> queue = new List<int>();
        private readonly List<int> group = new List<int>(), order = new List<int>();
        private readonly Dictionary<int, int> abreastOf = new Dictionary<int, int>();
        private readonly HashSet<int> linedUp = new HashSet<int>(), airborne = new HashSet<int>(), removed = new HashSet<int>();
        private readonly HashSet<int> cleared = new HashSet<int>();
        private readonly Dictionary<int, float> rowRolledAt = new Dictionary<int, float>();
        private float firstArrival = float.NaN;
        private int lockedAbreast = 1;

        public int Abreast => RunwayLocked ? lockedAbreast : Fewest(expected, queue);

        public int Rows
        {
            get
            {
                List<int> members = RunwayLocked ? group : queue;
                return members.Count == 0 ? 0 : (members.Count - 1) / Abreast + 1;
            }
        }

        public string Describe() =>
            $"locked={RunwayLocked} busy={RunwayBusy} native={NativeLandingPending} expected={Ids(expected)} queue={Ids(queue)} " +
            $"group={Ids(group)} order={Ids(order)} cleared={Ids(cleared)}";

        private static string Ids(IEnumerable<int> ids) => "[" + string.Join(",", ids) + "]";

        public void Expect(int owner, int abreast)
        {
            if (!expected.Contains(owner)) expected.Add(owner);
            abreastOf[owner] = Math.Max(1, abreast);
        }

        public int Enqueue(int owner, float time)
        {
            if (float.IsNaN(firstArrival)) firstArrival = time;
            if (!queue.Contains(owner)) queue.Add(owner);
            return queue.IndexOf(owner);
        }

        public bool MayLineUp(int owner, float time)
        {
            if (!queue.Contains(owner)) return false;
            if (!RunwayLocked)
            {
                if (NativeLandingPending || RunwayBusy) return false;
                if (float.IsNaN(firstArrival)) firstArrival = time;
                bool gathered = true;
                foreach (int o in expected)
                    if (!removed.Contains(o) && !queue.Contains(o)) gathered = false;
                if (!gathered && time - firstArrival < GatherTimeout) return false;
                group.Clear();
                group.AddRange(queue);
                lockedAbreast = Fewest(group, group);
                RunwayLocked = true;
            }
            if (!group.Contains(owner)) return false;
            if (order.Contains(owner)) return true;
            foreach (int o in order)
                if (!cleared.Contains(o) && !removed.Contains(o)) return false;
            order.Add(owner);
            return true;
        }

        public bool WaitingToLineUp(int owner) =>
            queue.Contains(owner) && !order.Contains(owner) && !removed.Contains(owner) && (!RunwayLocked || group.Contains(owner));

        public void ClearedThreshold(int owner) => cleared.Add(owner);

        public void SlotOf(int owner, out int row, out int column)
        {
            int i = order.IndexOf(owner);
            if (i < 0) i = order.Count;
            row = i / Abreast;
            column = i % Abreast;
        }

        public void LinedUp(int owner) => linedUp.Add(owner);

        public bool MayRoll(int owner, float time)
        {
            SlotOf(owner, out int row, out _);
            if (rowRolledAt.ContainsKey(row)) return true;
            if (RunwayBusy) return false;
            int abreast = Abreast, pending = 0;
            foreach (int o in group)
                if (!order.Contains(o) && !removed.Contains(o)) pending++;
            for (int i = row * abreast; i < Math.Min(group.Count, (row + 1) * abreast); i++)
            {
                if (i >= order.Count)
                {
                    if (i < order.Count + pending) return false;
                    continue;
                }
                if (!linedUp.Contains(order[i]) && !removed.Contains(order[i])) return false;
            }
            if (row > 0 && (!rowRolledAt.TryGetValue(row - 1, out float previous) || time - previous < RowInterval)) return false;
            rowRolledAt[row] = time;
            return true;
        }

        public void Airborne(int owner)
        {
            airborne.Add(owner);
            ReleaseWhenDone();
        }

        public void Remove(int owner)
        {
            if (!RunwayLocked || !group.Contains(owner))
            {
                Forget(owner);
                return;
            }
            removed.Add(owner);
            ReleaseWhenDone();
        }

        private int Fewest(List<int> a, List<int> b)
        {
            int fewest = LineupPlanner.MaxAbreast;
            foreach (int o in a)
                if (!removed.Contains(o) && abreastOf.TryGetValue(o, out int n)) fewest = Math.Min(fewest, n);
            foreach (int o in b)
                if (!removed.Contains(o) && abreastOf.TryGetValue(o, out int n)) fewest = Math.Min(fewest, n);
            return Math.Max(1, fewest);
        }

        private void ReleaseWhenDone()
        {
            if (!RunwayLocked) return;
            foreach (int o in group)
                if (!airborne.Contains(o) && !removed.Contains(o)) return;
            RunwayLocked = false;
            foreach (int o in group) Forget(o);
            foreach (int o in removed) Forget(o);
            group.Clear();
            order.Clear();
            linedUp.Clear();
            cleared.Clear();
            airborne.Clear();
            removed.Clear();
            rowRolledAt.Clear();
            firstArrival = float.NaN;
        }

        private void Forget(int owner)
        {
            queue.Remove(owner);
            expected.Remove(owner);
            abreastOf.Remove(owner);
        }
    }
}
