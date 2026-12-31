using System;

namespace BoscaliSummer.Features.Cockpit.Domain;

internal enum ShotVerdict : byte { None, Hit, Miss, Decoy, Lost }

/// <summary>Own missiles by the target they fly at: how many, when the first one lands, and what became of the last. A target keeps its place in the list for as long as anything is told about it.</summary>
internal sealed class ShotGroups
{
    public const int Max = 6, MaxShots = 32;
    /// <summary>A verdict stands this long; a missile that is gone without one is waited for this long.</summary>
    public const float HoldS = 1.6f, FadeS = 0.2f, WaitS = 4f, FullS = 20f;

    public struct Group
    {
        public int Target, Flying, Pending, Hits;
        public string Name;
        /// <summary>Seconds to the first impact, NaN while nothing closes in, and the time the ring counts as full.</summary>
        public float Tti, Full;
        /// <summary>Every missile finds the target by itself now, and since when.</summary>
        public bool Free;
        public float FreeAt;
        public ShotVerdict Verdict;
        public float VerdictAt;

        public readonly float Share => float.IsNaN(Tti) || !(Full > 0f) ? 1f : Math.Max(0f, Math.Min(1f, Tti / Full));
    }

    private struct Shot { public int Id, Slot; public float SeenAt; }

    private readonly Group[] groups = new Group[Max];
    private readonly Shot[] shots = new Shot[MaxShots];
    private readonly int[] told = new int[8];
    private int count, toldNext;

    public ref readonly Group this[int slot] => ref groups[slot];

    public void Begin()
    {
        for (int i = 0; i < Max; i++) { groups[i].Flying = 0; groups[i].Tti = float.NaN; }
    }

    /// <summary>A missile in the air with its target. Returns the target's slot, or -1 when every slot is taken.</summary>
    public int Fly(int id, int target, string name, float tti, bool free, float now)
    {
        int slot = -1, empty = -1;
        for (int i = 0; i < Max; i++)
        {
            if (groups[i].Target == target) slot = i;
            else if (groups[i].Target == 0 && empty < 0) empty = i;
        }
        if (slot < 0)
        {
            if (empty < 0) return -1;
            slot = empty;
            groups[slot] = new Group { Target = target, Name = name, Tti = float.NaN, Free = free, FreeAt = float.NegativeInfinity };
        }
        int at = Find(id);
        if (at < 0)
        {
            if (count == MaxShots) return slot;
            at = count++;
            shots[at].Id = id;
        }
        shots[at].Slot = slot;
        shots[at].SeenAt = now;
        ref Group g = ref groups[slot];
        // One that still needs the pilot's radar speaks for all.
        bool all = g.Flying == 0 ? free : g.Free && free;
        g.Flying++;
        if (g.Flying == 1 && all && !g.Free) g.FreeAt = now;
        g.Free = all;
        if (tti >= 0f && !float.IsInfinity(tti) && !(g.Tti <= tti)) g.Tti = tti;
        return slot;
    }

    /// <summary>What became of a missile that flew at a marked target. Once per missile.</summary>
    public void Tell(int id, ShotVerdict verdict, float now)
    {
        int at = Find(id);
        if (at < 0 || verdict == ShotVerdict.None) return;
        ref Group g = ref groups[shots[at].Slot];
        shots[at] = shots[--count];
        told[toldNext++ % told.Length] = id;
        if (verdict == ShotVerdict.Hit) g.Hits++;
        // The rest of a salvo has nothing left to find once the target is hit.
        else if (g.Hits > 0) return;
        g.Verdict = verdict;
        g.VerdictAt = now;
    }

    /// <summary>True while a missile's result will be, or is, shown at its target.</summary>
    public bool Knows(int id) => Find(id) >= 0 || Array.IndexOf(told, id) >= 0;

    public void End(float now)
    {
        for (int i = 0; i < Max; i++) groups[i].Pending = 0;
        for (int i = count - 1; i >= 0; i--)
        {
            if (now - shots[i].SeenAt > WaitS) shots[i] = shots[--count];
            else groups[shots[i].Slot].Pending++;
        }
        for (int i = 0; i < Max; i++)
        {
            ref Group g = ref groups[i];
            if (g.Target == 0) continue;
            if (g.Verdict != ShotVerdict.None && now - g.VerdictAt > HoldS + FadeS) g.Verdict = ShotVerdict.None;
            if (g.Pending == 0 && g.Verdict == ShotVerdict.None) { g = default; continue; }
            if (g.Tti > g.Full) g.Full = Math.Min(FullS, g.Tti);
        }
    }

    public static float Alpha(float age) => Math.Max(0f, Math.Min(1f, (HoldS + FadeS - age) / FadeS));

    public static ShotVerdict Of(ShotState state) =>
        state == ShotState.Hit ? ShotVerdict.Hit : state == ShotState.Miss ? ShotVerdict.Miss : state == ShotState.Defeated ? ShotVerdict.Decoy : ShotVerdict.None;

    public void Clear()
    {
        count = 0;
        Array.Clear(groups, 0, Max);
        Array.Clear(told, 0, told.Length);
    }

    private int Find(int id)
    {
        for (int i = 0; i < count; i++) if (shots[i].Id == id) return i;
        return -1;
    }
}
