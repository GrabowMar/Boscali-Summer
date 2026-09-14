using System;

namespace BoscaliSummer.Features.HighCommand.Domain
{
    internal readonly struct PostSighting
    {
        public readonly float Age;

        public readonly float X, Y, Z;

        public PostSighting(float age, float x, float y, float z) { Age = age; X = x; Y = y; Z = z; }
    }

    internal sealed class PostIntel
    {
        public const int Observers = 8, Keys = 64;

        public const float MaximumAge = 600f;

        private const float MinimumStamp = 0.001f;

        private struct Record { public float Seen, X, Y, Z; }

        private readonly Record[] records = new Record[Observers * Keys];

        private static bool InRange(int observer, int key) => observer >= 0 && observer < Observers && key >= 0 && key < Keys;

        public bool Confirm(int observer, int key, float now, float gx, float gy, float gz)
        {
            if (!InRange(observer, key) || !float.IsFinite(gx) || !float.IsFinite(gy) || !float.IsFinite(gz)) return false;
            ref Record record = ref records[observer * Keys + key];
            bool first = record.Seen <= 0f;
            record.Seen = float.IsFinite(now) && now > MinimumStamp ? now : MinimumStamp;
            record.X = gx; record.Y = gy; record.Z = gz;
            return first;
        }

        public bool TryGet(int observer, int key, float now, out PostSighting sighting)
        {
            sighting = default;
            if (!InRange(observer, key)) return false;
            Record record = records[observer * Keys + key];
            if (record.Seen <= 0f) return false;
            float age = now - record.Seen;

            age = float.IsNaN(age) ? MaximumAge : Math.Clamp(age, 0f, MaximumAge);
            sighting = new PostSighting(age, record.X, record.Y, record.Z);
            return true;
        }

        public void Forget(int key)
        {
            if (key < 0 || key >= Keys) return;
            for (int observer = 0; observer < Observers; observer++) records[observer * Keys + key] = default;
        }

        public void Clear() => System.Array.Clear(records, 0, records.Length);
    }
}
