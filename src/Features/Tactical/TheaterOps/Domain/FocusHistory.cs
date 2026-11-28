using System;

namespace BoscaliSummer.Features.TheaterOps.Domain
{
    internal sealed class FocusHistory
    {
        internal const int Capacity = 4;
        internal const float LateWindowSeconds = 120f;

        private readonly int[] ids = new int[Capacity];
        private readonly float[] closedAt = new float[Capacity];
        private int count;
        private int live;

        internal void Observe(int liveOperationId, float now)
        {
            if (!float.IsFinite(now)) return;
            if (liveOperationId < 0) liveOperationId = 0;
            if (liveOperationId == live) return;
            if (live > 0) Close(live, now);
            live = liveOperationId;
        }

        internal bool Recent(int operationId, float now)
        {
            if (operationId <= 0 || !float.IsFinite(now)) return false;
            for (int i = 0; i < count; i++)
            {
                if (ids[i] != operationId) continue;
                float age = now - closedAt[i];
                return age >= 0f && age <= LateWindowSeconds;
            }
            return false;
        }

        private void Close(int operationId, float now)
        {
            if (count == Capacity)
            {
                Array.Copy(ids, 1, ids, 0, Capacity - 1);
                Array.Copy(closedAt, 1, closedAt, 0, Capacity - 1);
                count--;
            }
            ids[count] = operationId;
            closedAt[count] = now;
            count++;
        }
    }
}
