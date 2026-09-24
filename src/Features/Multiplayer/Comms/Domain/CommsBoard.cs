using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.Comms.Domain
{
    internal enum CommsItemKind : byte
    {
        Ping = 0,
        Sticker = 1,
        Stroke = 2,
        Label = 3,
    }

    internal sealed class CommsItem
    {
        public uint Id;
        public CommsItemKind Kind;
        public ulong Author;
        public string AuthorName;
        public int Faction;
        public CommsChannel Channel;

        public byte Style;

        public byte Size;

        public int[] Points;

        public string Text;

        public float Created;
        public float Expires;

        public float Height = float.NaN;

        public const byte CallMark = 1;

        public bool IsCall => Kind == CommsItemKind.Ping && Size == CallMark;

        public float X => Points != null && Points.Length >= 2 ? StrokeCodec.Restore(Points[0]) : 0f;
        public float Z => Points != null && Points.Length >= 2 ? StrokeCodec.Restore(Points[1]) : 0f;

        public bool SameAudience(CommsItem other) =>
            other != null && Channel == other.Channel && (Channel == CommsChannel.All || Faction == other.Faction);
    }

    internal sealed class CommsBoard
    {
        public static int AuthorBudget(CommsItemKind kind, bool call = false)
        {
            switch (kind)
            {
                case CommsItemKind.Ping: return call ? 1 : 3;
                case CommsItemKind.Sticker: return 12;
                case CommsItemKind.Label: return 8;
                default: return 40;
            }
        }

        public const int MaxPerAudience = 240;

        private readonly List<CommsItem> items = new List<CommsItem>(64);

        public int Revision { get; private set; }

        public IReadOnlyList<CommsItem> Items => items;

        public int Count => items.Count;

        public CommsItem Find(uint id)
        {
            for (int i = 0; i < items.Count; i++)
                if (items[i].Id == id) return items[i];
            return null;
        }

        public void Add(CommsItem item, bool enforceBudget, List<CommsItem> retired)
        {
            if (item == null) return;
            int existing = IndexOf(item.Id);
            if (existing >= 0) items.RemoveAt(existing);

            if (enforceBudget)
            {
                int budget = AuthorBudget(item.Kind, item.IsCall);
                int oldest;
                while (CountLike(item) >= budget && (oldest = OldestLike(item)) >= 0)
                {
                    retired?.Add(items[oldest]);
                    items.RemoveAt(oldest);
                }
                while (CountAudience(item) >= MaxPerAudience && (oldest = OldestAudience(item)) >= 0)
                {
                    retired?.Add(items[oldest]);
                    items.RemoveAt(oldest);
                }
            }

            items.Add(item);
            Revision++;
        }

        public bool Remove(uint id)
        {
            int index = IndexOf(id);
            if (index < 0) return false;
            items.RemoveAt(index);
            Revision++;
            return true;
        }

        public int RemoveWhere(Func<CommsItem, bool> match, List<CommsItem> removed)
        {
            int count = 0;
            for (int i = items.Count - 1; i >= 0; i--)
            {
                if (!match(items[i])) continue;
                removed?.Add(items[i]);
                items.RemoveAt(i);
                count++;
            }
            if (count > 0) Revision++;
            return count;
        }

        public int Expire(float now, List<uint> removed)
        {
            int count = 0;
            for (int i = items.Count - 1; i >= 0; i--)
            {
                if (items[i].Expires > now) continue;
                removed?.Add(items[i].Id);
                items.RemoveAt(i);
                count++;
            }
            if (count > 0) Revision++;
            return count;
        }

        public void Clear()
        {
            if (items.Count == 0) return;
            items.Clear();
            Revision++;
        }

        public CommsItem LatestBy(ulong author, CommsItemKind? kind = null)
        {
            for (int i = items.Count - 1; i >= 0; i--)
            {
                CommsItem item = items[i];
                if (item.Author == author && (!kind.HasValue || item.Kind == kind.Value)) return item;
            }
            return null;
        }

        public int CountOf(CommsItemKind kind)
        {
            int count = 0;
            for (int i = 0; i < items.Count; i++)
                if (items[i].Kind == kind) count++;
            return count;
        }

        public CommsItem Nearest(float x, float z, float radius, ulong? author)
        {
            CommsItem best = null;
            float bestSq = radius * radius;
            for (int i = 0; i < items.Count; i++)
            {
                CommsItem item = items[i];
                if (author.HasValue && item.Author != author.Value) continue;
                float d = DistanceSq(item, x, z);
                if (d > bestSq) continue;
                bestSq = d;
                best = item;
            }
            return best;
        }

        public static bool Visible(CommsChannel channel, int postFaction, int viewerFaction) =>
            channel == CommsChannel.All || postFaction == viewerFaction;

        internal static float DistanceSq(CommsItem item, float x, float z)
        {
            int[] p = item.Points;
            if (p == null || p.Length < 2) return float.MaxValue;
            if (p.Length < 4)
            {
                float dx = StrokeCodec.Restore(p[0]) - x, dz = StrokeCodec.Restore(p[1]) - z;
                return dx * dx + dz * dz;
            }
            float best = float.MaxValue;
            for (int i = 2; i + 1 < p.Length; i += 2)
            {
                float ax = StrokeCodec.Restore(p[i - 2]), az = StrokeCodec.Restore(p[i - 1]);
                float bx = StrokeCodec.Restore(p[i]), bz = StrokeCodec.Restore(p[i + 1]);
                float sx = bx - ax, sz = bz - az;
                float lengthSq = sx * sx + sz * sz;
                float t = lengthSq > 1e-6f ? ((x - ax) * sx + (z - az) * sz) / lengthSq : 0f;
                t = t < 0f ? 0f : t > 1f ? 1f : t;
                float cx = ax + sx * t - x, cz = az + sz * t - z;
                float d = cx * cx + cz * cz;
                if (d < best) best = d;
            }
            return best;
        }

        private int IndexOf(uint id)
        {
            for (int i = 0; i < items.Count; i++)
                if (items[i].Id == id) return i;
            return -1;
        }

        private static bool Like(CommsItem a, CommsItem b) =>
            a.Author == b.Author && a.Kind == b.Kind && a.IsCall == b.IsCall;

        private int CountLike(CommsItem like)
        {
            int count = 0;
            for (int i = 0; i < items.Count; i++)
                if (Like(items[i], like)) count++;
            return count;
        }

        private int OldestLike(CommsItem like)
        {
            for (int i = 0; i < items.Count; i++)
                if (Like(items[i], like)) return i;
            return -1;
        }

        private int CountAudience(CommsItem like)
        {
            int count = 0;
            for (int i = 0; i < items.Count; i++)
                if (items[i].SameAudience(like)) count++;
            return count;
        }

        private int OldestAudience(CommsItem like)
        {
            for (int i = 0; i < items.Count; i++)
                if (items[i].SameAudience(like)) return i;
            return -1;
        }
    }
}
