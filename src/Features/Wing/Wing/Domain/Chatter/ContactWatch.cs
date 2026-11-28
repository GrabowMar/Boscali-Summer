using BoscaliSummer.Features.Wing.Domain.Economy;
namespace BoscaliSummer.Features.Wing.Domain.Chatter
{
    internal struct ContactSample
    {
        public uint Id;
        public bool Air;
        public float Distance;
    }

    internal sealed class ContactWatch
    {
        public static float AirRange = 40000f, GroundRange = 8000f, ForgetFactor = 1.25f, ForgetSeconds = 60f;
        public static int MaxPerUpdate = 1;
        public const int Capacity = 64;

        private readonly uint[] ids = new uint[Capacity];
        private readonly float[] lastSeen = new float[Capacity];
        private int known;

        public bool Ground;

        public void Clear() => known = 0;

        public void Forget(uint id)
        {
            int k = IndexOf(id);
            if (k >= 0) RemoveAt(k);
        }

        public bool Considers(bool air, float distance) =>
            (air || Ground) && distance <= (air ? AirRange : GroundRange) * ForgetFactor;

        public int Update(ContactSample[] samples, int count, float now, int[] report)
        {
            for (int i = 0; i < count; i++)
            {
                if (!Range(samples[i], out float range)) continue;
                int k = IndexOf(samples[i].Id);
                if (k < 0) continue;
                if (samples[i].Distance > range * ForgetFactor) RemoveAt(k);
                else lastSeen[k] = now;
            }
            for (int k = known - 1; k >= 0; k--)
                if (now - lastSeen[k] > ForgetSeconds) RemoveAt(k);
            int n = 0;
            int limit = System.Math.Min(MaxPerUpdate, report.Length);
            while (n < limit)
            {
                int best = -1;
                for (int i = 0; i < count; i++)
                {
                    if (!Range(samples[i], out float range) || samples[i].Distance > range || IndexOf(samples[i].Id) >= 0) continue;
                    if (best < 0 || samples[i].Distance < samples[best].Distance) best = i;
                }
                if (best < 0) break;
                Remember(samples[best].Id, now);
                report[n++] = best;
            }
            return n;
        }

        private bool Range(in ContactSample s, out float range)
        {
            range = s.Air ? AirRange : GroundRange;
            return s.Air || Ground;
        }

        private int IndexOf(uint id)
        {
            for (int k = 0; k < known; k++)
                if (ids[k] == id) return k;
            return -1;
        }

        private void Remember(uint id, float now)
        {
            if (known == Capacity)
            {
                int oldest = 0;
                for (int k = 1; k < known; k++)
                    if (lastSeen[k] < lastSeen[oldest]) oldest = k;
                RemoveAt(oldest);
            }
            ids[known] = id;
            lastSeen[known] = now;
            known++;
        }

        private void RemoveAt(int k)
        {
            known--;
            ids[k] = ids[known];
            lastSeen[k] = lastSeen[known];
        }
    }
}
