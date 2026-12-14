using System;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Features.Cockpit.Domain.Scope;

// Keep the polled rows and the height used to lay out their neighbours in sync.
internal sealed class ShotList
{
    public const float Header = 40f, Pitch = HudType.BodyRow;
    public const int Limit = (int)((ScopeLayout.ShotH - Header) / Pitch);

    internal readonly struct Row
    {
        public readonly string Name, Target, Phase;
        public readonly ShotState State;
        public readonly int Id, Seconds;
        public readonly float Frac, AgeS, PitbullS;
        public readonly bool Lost, Seeking;

        public Row(in ShotCell cell, in ShotScope data, string known = null)
        {
            Name = cell.Name;
            State = cell.State;
            Id = cell.Id;
            Frac = cell.Frac;
            AgeS = cell.AgeS;
            Target = Phase = null;
            Seconds = -1;
            PitbullS = float.MaxValue;
            Lost = Seeking = false;
            // A finished or lost shot keeps the target it flew at, so its row reads the same before and after.
            if (State != ShotState.InFlight) { Target = known; return; }

            for (int i = 0; i < data.MissileCount; i++)
            {
                ref readonly ShotMissile item = ref data.Missiles[i];
                if (item.Id != cell.Id) continue;
                if (!string.IsNullOrWhiteSpace(item.Short)) Name = item.Short;
                if (item.Ghost) { Lost = true; Target = known; return; }
                if ((uint)item.Target < (uint)data.TargetCount) Target = data.Targets[item.Target].Name;
                Phase = ShotMath.PhaseWord(item.Phase);
                Seeking = item.Phase == ShotPhase.Active || item.Phase == ShotPhase.Term;
                if (item.Pitbull) PitbullS = item.PitbullS;
                if (item.TtiS >= 0f && !float.IsInfinity(item.TtiS))
                    Seconds = (int)Math.Ceiling(Math.Min(item.TtiS, 1000f));
                return;
            }
        }
    }

    private readonly Row[] rows = new Row[Limit];
    // Target names by shot id, one per ledger slot: the ledger forgets a shot's target once it resolves.
    private readonly int[] memoId = new int[ShotLedger.Capacity];
    private readonly string[] memoTarget = new string[ShotLedger.Capacity];
    private int memoNext;
    public Row this[int index] => rows[index];
    public int Active { get; private set; }
    public int Count { get; private set; }
    public int Hidden { get; private set; }
    public float Height => Count == 0 ? 0f : Header + Pitch * Count;

    public void Read(in ShotScope data)
    {
        Active = Count = Hidden = 0;
        // The ledger is oldest first. Show the newest active entries, then recent results.
        // Timing, phase and the ordering of the detail feed never reshuffle these rows.
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = data.CellCount - 1; i >= 0; i--)
            {
                ref readonly ShotCell cell = ref data.Cells[i];
                bool active = cell.State == ShotState.InFlight;
                if (active != (pass == 0) || cell.State == ShotState.Empty) continue;
                if (active) Active++;
                else if (cell.AgeS > ShotMath.ResultS) continue;
                var row = new Row(cell, data, Recall(cell.Id));
                if (active && row.Target != null) Remember(cell.Id, row.Target);
                if (Count == Limit) { Hidden++; continue; }
                rows[Count++] = row;
            }
        }
    }

    private string Recall(int id)
    {
        for (int i = 0; i < memoId.Length; i++) if (memoId[i] == id && memoTarget[i] != null) return memoTarget[i];
        return null;
    }

    private void Remember(int id, string target)
    {
        for (int i = 0; i < memoId.Length; i++) if (memoId[i] == id && memoTarget[i] != null) { memoTarget[i] = target; return; }
        memoId[memoNext] = id;
        memoTarget[memoNext] = target;
        memoNext = (memoNext + 1) % memoId.Length;
    }

    // Keep external names on one line and clip them at the column edge, even if a
    // modded name contains a tab, newline or a surrogate pair at the cut point.
    public static int Label(string value, Span<char> into)
    {
        if (into.IsEmpty) return 0;
        ReadOnlySpan<char> source = value.AsSpan().Trim();
        if (source.IsEmpty) { into[0] = '-'; return 1; }
        bool clip = source.Length > into.Length;
        int n = clip ? into.Length - 1 : source.Length;
        if (clip && n > 0 && char.IsHighSurrogate(source[n - 1])) n--;
        for (int i = 0; i < n; i++) into[i] = char.IsWhiteSpace(source[i]) || char.IsControl(source[i]) ? ' ' : source[i];
        if (clip) into[n++] = '\u2026';
        return n;
    }
}
