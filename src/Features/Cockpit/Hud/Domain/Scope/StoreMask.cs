using System;

namespace BoscaliSummer.Features.Hud.Domain.Scope
{
    internal static class StoreMask
    {
        public const float InkShare = 0.1f;

        public const int MaxSide = 1024;

        public static byte Alpha(byte r, byte g, byte b, byte a) => (byte)((Math.Max(r, Math.Max(g, b)) * a + 127) / 255);

        public const int Floor = 12;

        public static byte Clean(byte a) => a <= Floor ? (byte)0 : (byte)((a - Floor) * 255 / (255 - Floor));

        public static bool Convert(Span<byte> rgba, int width, int height, out ArtBounds ink)
        {
            int limit = (int)(InkShare * 255f), x0 = width, y0 = height, x1 = -1, y1 = -1;
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    int i = (y * width + x) * 4;
                    byte a = Clean(Alpha(rgba[i], rgba[i + 1], rgba[i + 2], rgba[i + 3]));
                    rgba[i] = rgba[i + 1] = rgba[i + 2] = 255;
                    rgba[i + 3] = a;
                    if (a <= limit) continue;
                    if (x < x0) x0 = x;
                    if (x > x1) x1 = x;
                    if (y < y0) y0 = y;
                    if (y > y1) y1 = y;
                }
            if (x1 < 0) { ink = ArtBounds.Whole; return false; }
            ink = new ArtBounds(x0 / (float)width, 1f - (y1 + 1f) / height, (x1 + 1f) / width, 1f - y0 / (float)height);
            return true;
        }
    }

    internal sealed class StoreMaskCache<T> where T : class
    {
        public const int Capacity = 32;

        private readonly int[] keys = new int[Capacity];
        private readonly T[] values = new T[Capacity];
        private readonly long[] used = new long[Capacity];
        private long clock;

        public int Count { get; private set; }

        public bool TryGet(int key, out T value)
        {
            for (int i = 0; i < Count; i++)
                if (keys[i] == key) { used[i] = ++clock; value = values[i]; return true; }
            value = null;
            return false;
        }

        public T Add(int key, T value)
        {
            int at = -1;
            for (int i = 0; i < Count && at < 0; i++) if (keys[i] == key) at = i;
            if (at < 0 && Count < Capacity) at = Count++;
            else if (at < 0)
            {
                at = 0;
                for (int i = 1; i < Count; i++) if (used[i] < used[at]) at = i;
            }
            T pushed = values[at];
            keys[at] = key;
            values[at] = value;
            used[at] = ++clock;
            return pushed;
        }

        public void Clear(Action<T> release)
        {
            for (int i = 0; i < Count; i++)
            {
                release?.Invoke(values[i]);
                values[i] = null;
            }
            Count = 0;
        }
    }
}
