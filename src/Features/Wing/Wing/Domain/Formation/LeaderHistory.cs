using System;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Domain.Economy;

namespace BoscaliSummer.Features.Wing.Domain.Formation
{
    internal sealed class LeaderHistory
    {
        public const int Capacity = 512;

        private readonly LeaderEstimate[] items = new LeaderEstimate[Capacity];
        private readonly float[] times = new float[Capacity];
        private float clock;
        private int newest = -1, count;

        public void Push(in LeaderEstimate e, float dt)
        {
            if (count > 0 && dt <= 0f)
            {
                items[newest] = e;
                return;
            }
            clock += Math.Max(0f, dt);
            newest = (newest + 1) % Capacity;
            items[newest] = e;
            times[newest] = clock;
            if (count < Capacity) count++;
        }

        public void Clear()
        {
            count = 0;
            newest = -1;
            clock = 0f;
        }

        public LeaderEstimate At(float seconds)
        {
            if (count == 0) return default;
            if (seconds <= 0f) return TurnFrame.Delayed(items[newest], seconds);
            float target = clock - seconds;
            int oldest = Index(0);
            if (target <= times[oldest]) return TurnFrame.Delayed(items[oldest], times[oldest] - target);

            int lo = 0, hi = count - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) / 2;
                if (times[Index(mid)] <= target) lo = mid;
                else hi = mid;
            }
            int a = Index(lo), b = Index(hi);
            float span = times[b] - times[a];
            return Blend(items[a], items[b], span > 0f ? Scalar.Clamp01((target - times[a]) / span) : 1f);
        }

        private int Index(int fromOldest) => (newest - count + 1 + fromOldest + Capacity) % Capacity;

        public static LeaderEstimate Blend(in LeaderEstimate a, in LeaderEstimate b, float t)
        {
            Vec3 track = Vec3.Lerp(a.Track, b.Track, t).Normalized;
            return new LeaderEstimate
            {
                Pos = Vec3.Lerp(a.Pos, b.Pos, t),
                Vel = Vec3.Lerp(a.Vel, b.Vel, t),
                Acc = Vec3.Lerp(a.Acc, b.Acc, t),
                Track = track.SqrLength > 0.5f ? track : b.Track,
                BankDeg = a.BankDeg + Scalar.Wrap180(b.BankDeg - a.BankDeg) * t,
                BankRateDps = Scalar.Lerp(a.BankRateDps, b.BankRateDps, t),
                TurnRate = Scalar.Lerp(a.TurnRate, b.TurnRate, t),
                TurnAccel = Scalar.Lerp(a.TurnAccel, b.TurnAccel, t),
                Flying = b.Flying,
            };
        }
    }
}
