using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Features.SeaStructures.Domain;

namespace BoscaliSummer.Features.SeaStructures.Runtime
{
    [DisallowMultipleComponent]
    internal sealed class MultiHitPoint : MonoBehaviour
    {
        private const float Tick = 0.2f;

        private readonly HitPointModel model = new HitPointModel();
        private readonly List<UnitPart> parts = new List<UnitPart>(64);
        private float next;
        private bool announced;

        public HitPointModel Model => model;
        public IReadOnlyList<HitPoint> Points => model.Points;
        public int Count => model.Count;
        public int BrokenCount => model.BrokenCount;
        public bool AllBroken => model.AllBroken;

        public event Action<int> PointChanged;

        public event Action<int> PointBroken;

        public event Action AllBrokenReached;

        public int Add(string name, UnitPart part, float capacity = 100f, int parent = -1, bool required = true)
        {
            int index = model.Add(name, capacity, parent, required);
            parts.Add(part);
            return index;
        }

        public HitPoint Point(int index) => index >= 0 && index < model.Count ? model.Points[index] : null;

        public UnitPart Part(int index) => index >= 0 && index < parts.Count ? parts[index] : null;

        public float Fraction(int index)
        {
            HitPoint point = Point(index);
            return point != null ? point.Fraction : 0f;
        }

        public void Break(int index)
        {
            if (!model.Break(index)) return;
            PointChanged?.Invoke(index);
            PointBroken?.Invoke(index);
            Announce();
        }

        private void Update()
        {
            if (model.Count == 0 || Time.time < next) return;
            next = Time.time + Tick;
            for (int i = 0; i < model.Count; i++)
            {
                HitPoint point = model.Points[i];
                UnitPart part = parts[i];
                float health = part != null ? part.hitPoints : 0f;
                bool changed = point.Health != health;
                bool broke = model.Observe(i, health);
                if (changed) PointChanged?.Invoke(i);
                if (!broke) continue;
                PointBroken?.Invoke(i);
                Announce();
            }
        }

        private void Announce()
        {
            if (announced || !model.AllBroken) return;
            announced = true;
            AllBrokenReached?.Invoke();
        }
    }
}
