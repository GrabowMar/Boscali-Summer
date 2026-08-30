using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.ThreatPicture.Domain
{
    internal enum UnitClass : byte
    {
        Other = 0,
        Aircraft = 1,
        GroundVehicle = 2,
        Ship = 3,
        Building = 4,
        Missile = 5
    }

    internal enum UpsertResult : byte
    {
        Added = 0,
        Updated = 1,
        Ignored = 2,
        Evicted = 3,
        Refused = 4
    }

    internal static class KnownHostileFilter
    {
        public const byte PriorityStatic = 0;
        public const byte PriorityMobile = 1;
        public const byte PriorityAirDefence = 2;

        public const int ReseedDrift = 16;

        public const int MaximumSeedEnumeration = 1024;

        public static bool Admits(UnitClass unitClass, bool hasWeaponOrRadar)
        {
            switch (unitClass)
            {
                case UnitClass.Aircraft:
                case UnitClass.GroundVehicle:
                case UnitClass.Ship:
                    return true;
                case UnitClass.Building:
                    return hasWeaponOrRadar;
                default:
                    return false;
            }
        }

        public static bool IsSurface(UnitClass unitClass) =>
            unitClass == UnitClass.GroundVehicle || unitClass == UnitClass.Ship || unitClass == UnitClass.Building;

        public static byte Priority(bool airDefence, bool isStatic) =>
            airDefence ? PriorityAirDefence : isStatic ? PriorityStatic : PriorityMobile;

        public static bool NeedsReseed(int expected, int actual) => System.Math.Abs(actual - expected) > ReseedDrift;
    }

    internal struct KnownHostile
    {
        public uint Id;
        public float X;
        public float Z;

        public float SpottedAt;
        public byte Priority;
        public bool Static;
        public UnitClass Class;
        public ForceRole Role;

        public short Profile;
        public bool PreWar;

        public bool Confirmed;
        public bool Emitting;

        public float DeadSince;
    }

    internal sealed class KnownHostileTable
    {
        public const int DefaultCapacity = 768;

        private readonly KnownHostile[] entries;
        private readonly int[] touched;
        private readonly Dictionary<uint, int> slots;
        private int count;
        private int generation;

        public KnownHostileTable(int capacity = DefaultCapacity)
        {
            if (capacity < 1) capacity = 1;
            entries = new KnownHostile[capacity];
            touched = new int[capacity];
            slots = new Dictionary<uint, int>(capacity);
        }

        public int Count => count;

        public int Capacity => entries.Length;

        public ref KnownHostile this[int index] => ref entries[index];

        public bool TryFind(uint id, out int slot) => slots.TryGetValue(id, out slot);

        public UpsertResult Upsert(in KnownHostile incoming)
        {
            if (slots.TryGetValue(incoming.Id, out int slot))
            {
                touched[slot] = generation;
                ref KnownHostile existing = ref entries[slot];

                if (incoming.PreWar && !existing.PreWar) return UpsertResult.Ignored;
                bool preWar = existing.PreWar || incoming.PreWar;
                bool confirmed = existing.Confirmed || incoming.Confirmed;
                existing = incoming;
                existing.PreWar = preWar;
                existing.Confirmed = confirmed;
                return UpsertResult.Updated;
            }
            if (count < entries.Length)
            {
                Place(count++, incoming);
                return UpsertResult.Added;
            }
            int victim = LowestRankOldest();
            ref KnownHostile weakest = ref entries[victim];
            if (weakest.Priority > incoming.Priority ||
                (weakest.Priority == incoming.Priority && !(weakest.SpottedAt < incoming.SpottedAt)))
                return UpsertResult.Refused;
            slots.Remove(weakest.Id);
            Place(victim, incoming);
            return UpsertResult.Evicted;
        }

        public bool Remove(uint id)
        {
            if (!slots.TryGetValue(id, out int slot)) return false;
            slots.Remove(id);
            int last = --count;
            if (slot != last)
            {
                entries[slot] = entries[last];
                touched[slot] = touched[last];
                slots[entries[slot].Id] = slot;
            }
            entries[last] = default;
            return true;
        }

        public void BeginSweep() => generation++;

        public int SweepUnseenConfirmed()
        {
            int removed = 0;
            for (int i = count - 1; i >= 0; i--)
            {
                if (!entries[i].Confirmed || touched[i] == generation) continue;
                Remove(entries[i].Id);
                removed++;
            }
            return removed;
        }

        public void Clear()
        {
            Array.Clear(entries, 0, count);
            slots.Clear();
            count = 0;
        }

        private void Place(int slot, in KnownHostile entry)
        {
            entries[slot] = entry;
            touched[slot] = generation;
            slots[entry.Id] = slot;
        }

        private int LowestRankOldest()
        {
            int best = 0;
            for (int i = 1; i < count; i++)
            {
                if (entries[i].Priority < entries[best].Priority ||
                    (entries[i].Priority == entries[best].Priority && entries[i].SpottedAt < entries[best].SpottedAt))
                    best = i;
            }
            return best;
        }
    }
}
