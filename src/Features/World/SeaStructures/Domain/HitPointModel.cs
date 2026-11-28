using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.SeaStructures.Domain
{
    internal sealed class HitPoint
    {
        internal HitPoint(string name, float capacity, int parent, bool required)
        {
            Name = name ?? string.Empty;
            Capacity = capacity > 0f ? capacity : 100f;
            Parent = parent;
            Required = required;
            Health = Capacity;
        }

        public string Name { get; }
        public float Capacity { get; }
        public int Parent { get; }
        public bool Required { get; }
        public float Health { get; internal set; }
        public bool Broken { get; internal set; }

        public float Fraction => Capacity > 0f ? System.Math.Clamp(Health / Capacity, 0f, 1f) : 0f;

        public float Damage => 1f - Fraction;
    }

    internal sealed class HitPointModel
    {
        private readonly List<HitPoint> points = new List<HitPoint>(64);

        public IReadOnlyList<HitPoint> Points => points;
        public int Count => points.Count;

        public int Add(string name, float capacity = 100f, int parent = -1, bool required = true)
        {
            if (parent < -1 || parent >= points.Count)
                throw new ArgumentOutOfRangeException(nameof(parent), "a point's parent must precede it");
            points.Add(new HitPoint(name, capacity, parent, required));
            return points.Count - 1;
        }

        public bool Observe(int index, float health)
        {
            if (index < 0 || index >= points.Count) return false;
            HitPoint point = points[index];
            point.Health = health;
            if (point.Broken || health > 0f) return false;
            point.Broken = true;
            return true;
        }

        public bool Break(int index)
        {
            if (index < 0 || index >= points.Count) return false;
            HitPoint point = points[index];
            if (point.Broken) return false;
            point.Health = 0f;
            point.Broken = true;
            return true;
        }

        public int BrokenCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < points.Count; i++) if (points[i].Broken) n++;
                return n;
            }
        }

        public bool AllBroken
        {
            get
            {
                bool any = false;
                for (int i = 0; i < points.Count; i++)
                {
                    if (!points[i].Required) continue;
                    any = true;
                    if (!points[i].Broken) return false;
                }
                return any;
            }
        }

        public float WeakestRequired
        {
            get
            {
                float worst = 1f;
                for (int i = 0; i < points.Count; i++)
                    if (points[i].Required && !points[i].Broken) worst = System.Math.Min(worst, points[i].Fraction);
                return worst;
            }
        }
    }
}
