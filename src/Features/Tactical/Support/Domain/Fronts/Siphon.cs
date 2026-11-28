using System;

namespace BoscaliSummer.Features.Support.Domain.Fronts
{
    internal static class Siphon
    {
        public const float Base = 40f, PerNode = 15f, Minimum = 10f;

        public static float Available(FrontSide side)
        {
            float sum = Math.Max(0f, side.Budget);
            foreach (FrontProgrammeEntry e in side.Queue) if (!e.Started) sum += Math.Max(0f, e.Funded);
            return sum;
        }

        public static float Drain(FrontSide side, float take)
        {
            float left = Math.Max(0f, take);
            float b = Math.Min(left, Math.Max(0f, side.Budget));
            side.Budget -= b; left -= b;
            foreach (FrontProgrammeEntry e in side.Queue)
            {
                if (left <= 0f) break;
                if (e.Started || e.Funded <= 0f) continue;
                float f = Math.Min(left, e.Funded);
                e.Funded -= f; left -= f;
            }
            return take - left;
        }

        public static float Wanted(int heldEnemyNodes, float power) =>
            (float)Math.Floor((Base + PerNode * Math.Max(0, heldEnemyNodes)) * PerkPower.Sane(power));

        public static float Plan(float wanted, float[] budgets, float[] takes)
        {
            for (int i = 0; i < takes.Length; i++) takes[i] = 0f;
            float available = 0f;
            for (int i = 0; i < budgets.Length; i++) if (budgets[i] > 0f && !float.IsNaN(budgets[i])) available += (float)Math.Floor(budgets[i]);
            float total = (float)Math.Floor(Math.Min(wanted, available));
            if (!(total >= Minimum)) return 0f;
            float left = total;
            var used = new bool[budgets.Length];
            while (left > 0f)
            {
                int best = -1;
                for (int i = 0; i < budgets.Length; i++)
                    if (!used[i] && budgets[i] >= 1f && (best < 0 || budgets[i] > budgets[best])) best = i;
                if (best < 0) break;
                used[best] = true;
                float take = Math.Min(left, (float)Math.Floor(budgets[best]));
                takes[best] = take;
                left -= take;
            }
            return total - left;
        }
    }
}
