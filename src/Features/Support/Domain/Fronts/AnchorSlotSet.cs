using System;
using BoscaliSummer.Features.Support.Domain.Cyber;

namespace BoscaliSummer.Features.Support.Domain.Fronts;

internal sealed class AnchorSlotSet
{
    internal sealed class Slot
    {
        public AnchorHealth Health = AnchorHealth.Live;
        public float X, Z;
        public float DownSince = float.NaN;
        public float LockUntil, RevealUntil;
        public bool Placed;
    }

    private Slot[] slots;
    private readonly int maxCapacity;
    private readonly bool requirePlacedForHealth;

    public AnchorSlotSet(int initialCount, int maxCapacity, bool requirePlacedForHealth = false)
    {
        this.maxCapacity = Math.Max(0, maxCapacity);
        this.requirePlacedForHealth = requirePlacedForHealth;
        int n = Math.Clamp(initialCount, 0, this.maxCapacity);
        slots = new Slot[n];
        for (int i = 0; i < n; i++) slots[i] = new Slot();
    }

    public int Capacity => slots.Length;

    public int PlacedCount
    {
        get
        {
            int n = 0;
            for (int i = 0; i < slots.Length; i++) if (slots[i].Placed) n++;
            return n;
        }
    }

    public bool InRange(int index) => index >= 0 && index < slots.Length;

    public Slot Raw(int index) => InRange(index) ? slots[index] : null;

    public bool IsPlaced(int index) => InRange(index) && slots[index].Placed;

    public int Add(float x, float z)
    {
        int index = slots.Length;
        if (index >= maxCapacity || !float.IsFinite(x) || !float.IsFinite(z)) return -1;
        Array.Resize(ref slots, index + 1);
        slots[index] = new Slot();
        SetPosition(index, x, z);
        return index;
    }

    public void Place(int index, float x, float z)
    {
        if (!InRange(index) || !float.IsFinite(x) || !float.IsFinite(z)) return;
        Slot s = slots[index];
        s.Health = AnchorHealth.Live;
        s.DownSince = float.NaN;
        s.X = x;
        s.Z = z;
        s.Placed = true;
    }

    public int FreeSlot()
    {
        for (int i = 0; i < slots.Length; i++)
            if (!slots[i].Placed || slots[i].Health == AnchorHealth.Down) return i;
        return -1;
    }

    public AnchorHealth Health(int index)
    {
        if (!InRange(index)) return AnchorHealth.Down;
        if (requirePlacedForHealth && !slots[index].Placed) return AnchorHealth.Down;
        return slots[index].Health;
    }

    public int LiveCount()
    {
        int n = 0;
        for (int i = 0; i < slots.Length; i++)
            if ((!requirePlacedForHealth || slots[i].Placed) && slots[i].Health != AnchorHealth.Down) n++;
        return n;
    }

    public void SetPosition(int index, float x, float z)
    {
        if (!InRange(index) || !float.IsFinite(x) || !float.IsFinite(z)) return;
        Slot s = slots[index];
        s.X = x;
        s.Z = z;
        s.Placed = true;
    }

    public void Set(int index, float healthFraction, bool down, float now)
    {
        if (!InRange(index) || float.IsNaN(now) || now < 0f) return;
        Slot s = slots[index];
        AnchorHealth next = AnchorRules.Of(healthFraction, down);
        if (next == AnchorHealth.Down && s.Health != AnchorHealth.Down) s.DownSince = now;
        else if (next != AnchorHealth.Down) s.DownSince = float.NaN;
        s.Health = next;
    }

    public float DownSince(int index) =>
        InRange(index) && !float.IsNaN(slots[index].DownSince) ? slots[index].DownSince : float.PositiveInfinity;

    public bool PastGrace(int index, float now, float graceSeconds) =>
        InRange(index) && slots[index].Health == AnchorHealth.Down && !float.IsNaN(slots[index].DownSince) &&
        now - slots[index].DownSince >= graceSeconds;

    public void Restore(int index, float x, float z)
    {
        if (!InRange(index)) return;
        Slot s = slots[index];
        s.Health = AnchorHealth.Live;
        s.DownSince = float.NaN;
        s.LockUntil = s.RevealUntil = 0f;
        SetPosition(index, x, z);
    }

    public bool TryPosition(int index, out float x, out float z)
    {
        x = z = 0f;
        if (!InRange(index) || !slots[index].Placed) return false;
        x = slots[index].X;
        z = slots[index].Z;
        return true;
    }

    public void Clear()
    {
        for (int i = 0; i < slots.Length; i++)
        {
            Slot s = slots[i];
            s.Health = AnchorHealth.Live;
            s.DownSince = float.NaN;
            s.LockUntil = s.RevealUntil = 0f;
            s.Placed = false;
        }
    }
}
