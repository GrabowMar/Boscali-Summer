using System;
using System.Collections.Generic;

namespace BoscaliSummer.Modules.Support.Domain.Ops
{
    /// <summary>Verdict of an OPERATIONS command. Wire value (byte); append only. Since the verbs were retired the host sends only UNAVAILABLE, OFFLINE, RATE LIMITED and NO TARGET; the rest are reserved.</summary>
    internal enum OpOutcome : byte
    {
        None = 0, Started = 1, Funded = 2, Retargeted = 3, Cancelled = 4, NoTarget = 5, NoOperation = 6, BadAmount = 7, Busy = 8, Cooldown = 9, AnchorDown = 10,
        Executing = 11, PlayerCap = 12, LowCredit = 13, Frozen = 14, Unavailable = 15, RateLimited = 16, NotOwner = 17, Offline = 18
    }

    internal readonly struct OpResult
    {
        public readonly OpOutcome Outcome;
        public readonly OpKind Kind;
        public readonly int Charged, Detail;
        public OpResult(OpOutcome outcome, OpKind kind = OpKind.None, int charged = 0, int detail = 0) { Outcome = outcome; Kind = kind; Charged = charged; Detail = detail; }
        public bool Ok => Outcome == OpOutcome.Started || Outcome == OpOutcome.Funded || Outcome == OpOutcome.Retargeted || Outcome == OpOutcome.Cancelled;
        public string Words => OpsWords.Of(Outcome, Detail);
    }

    /// <summary>
    /// What the operation aims at, already validated by the host against the faction's own fog: ASAT = a bird (Id 0 OPTICAL, 1 RADAR, 2 KINETIC), ZERO-DAY = a revealed
    /// SAM C2 node id with its frozen position and the victim faction key, FOB = a held building id with its position.
    /// </summary>
    internal readonly struct OpTarget
    {
        public readonly int Id, Victim;
        public readonly float X, Z;
        public OpTarget(int id, float x, float z, int victim = 0) { Id = id; X = x; Z = z; Victim = victim; }
    }

    internal enum OpEventKind : byte { Started = 1, Half = 2, Execute = 3, Fired = 4, Broken = 5, CounterTrace = 6, Stalled = 7, Resumed = 8, Cancelled = 9, Retargeted = 10, Done = 11 }

    internal readonly struct OpEvent
    {
        public readonly OpEventKind Kind;
        public readonly OpDomain Domain;
        public readonly OpKind Op;
        public readonly OpTarget Target;
        public OpEvent(OpEventKind kind, OpDomain domain, OpKind op, OpTarget target) { Kind = kind; Domain = domain; Op = op; Target = target; }
    }

    /// <summary>What an enemy faction may learn: that an operation of that kind is at 50 % or counting down, never the bar.</summary>
    internal readonly struct OpPing
    {
        public readonly OpKind Kind;
        public readonly OpPingPhase Phase;
        public readonly float Until;
        public readonly int Seq;
        /// <summary>The faction key this ping concerns (the victim); 0 = nobody in particular (a FOB ping reaches every other faction, any other ping with no victim reaches none).</summary>
        public readonly int Victim;
        /// <summary>A Loss ping names the satellite that died (0 OPTICAL, 1 RADAR, 2 KINETIC); 0 otherwise.</summary>
        public readonly int Detail;
        public OpPing(OpKind kind, OpPingPhase phase, float until, int seq, int detail = 0, int victim = 0) { Kind = kind; Phase = phase; Until = until; Seq = seq; Detail = detail; Victim = victim; }
    }

    internal interface IOpsPorts
    {
        float Now { get; }
        void Refund(ulong op, int cr);
        /// <summary>A ping sequence number unique across every faction's desk (the HUD notice tracker tells new pings from old by it).</summary>
        int NextPingSeq();
    }

    internal sealed class OpSlot
    {
        public OpKind Kind;
        public OpState State;
        public float EffectEnds;
        public OpTarget Target;
        public readonly Dictionary<ulong, float> Ledger = new Dictionary<ulong, float>();

        public bool Open => State == OpState.Funding || State == OpState.NeedsFunding || State == OpState.Broken;
    }

    /// <summary>
    /// One faction's OPERATIONS desk: the enemy pings the effects raise, and one slot per domain. The FUND / PLAN / CANCEL verbs that filled the slots are retired, so a slot
    /// stays idle. Engine-free: the runtime hands in the clock and the refund.
    /// </summary>
    internal sealed class OpsDesk
    {
        public const int Slots = 2;
        private readonly IOpsPorts ports;
        private readonly OpSlot[] slots = { new OpSlot(), new OpSlot() };
        private readonly List<OpPing> pings = new List<OpPing>(OpsRules.MaxPings);
        private readonly List<OpEvent> pending = new List<OpEvent>(8), drained = new List<OpEvent>(8);
        public OpsDesk(IOpsPorts ports) { this.ports = ports; }

        public event Action<OpEvent> Happened;
        public IReadOnlyList<OpPing> Pings => pings;
        public OpSlot Slot(OpDomain domain) => slots[(int)domain];

        // ---- Effects ---------------------------------------------------------------------------------

        /// <summary>The runtime reports when an operation's effect ends (ZERO-DAY, FOB, ASAT in flight): DONE stays on screen until then.</summary>
        public void SetEffectEnd(OpDomain domain, float until)
        {
            OpSlot s = Slot(domain);
            if (s.State == OpState.Done && float.IsFinite(until)) s.EffectEnds = Math.Max(s.EffectEnds, until);
        }

        /// <summary>An ASAT left the rail or a satellite died: a ping for the victim only (the runtime decides which factions read it).</summary>
        public void AddPing(OpKind kind, OpPingPhase phase, float seconds, int detail = 0, int victim = 0) => PutPing(kind, phase, ports.Now + seconds, detail, victim);

        /// <summary>The effect of a DONE operation ended before its timer (a retaken FOB): the slot stops showing it and closes after the usual linger.</summary>
        public void EndEffect(OpDomain domain)
        {
            OpSlot s = Slot(domain);
            if (s.State == OpState.Done) s.EffectEnds = 0f;
        }

        /// <summary>Fire could not apply the effect: every member gets the CR back in full and the slot is freed. Never pumps (the caller may be inside an event).</summary>
        public void Fail(OpDomain domain)
        {
            OpSlot s = Slot(domain);
            if (s.Kind == OpKind.None || s.State != OpState.Done) return;
            RefundAll(s, 1f);
            Queue(OpEventKind.Cancelled, s);
            Clear(s);
        }

        /// <summary>OPERATIONS was switched off mid-mission: every unfinished operation is withdrawn and every ledger refunded in full (a finished one keeps nothing to refund).</summary>
        public void Withdraw()
        {
            foreach (OpSlot s in slots)
            {
                if (s.Kind == OpKind.None) continue;
                if (s.Open || s.State == OpState.Execute) RefundAll(s, 1f);
                Clear(s);
            }
            pings.Clear(); pending.Clear();
        }

        // ---- Time ----------------------------------------------------------------------------------

        /// <summary>About 1 Hz: expires pings and delivers queued events.</summary>
        public void Tick()
        {
            float now = ports.Now;
            for (int i = pings.Count - 1; i >= 0; i--) if (now >= pings[i].Until) pings.RemoveAt(i);
            Pump();
        }

        public void Reset()
        {
            foreach (OpSlot s in slots) Clear(s);
            pings.Clear(); pending.Clear(); drained.Clear();
        }

        // ---- Internals -----------------------------------------------------------------------------

        private void RefundAll(OpSlot s, float fraction)
        {
            var keys = new List<ulong>(s.Ledger.Keys);
            for (int i = 0; i < keys.Count; i++)
            {
                float kept = s.Ledger[keys[i]];
                int back = (int)Math.Floor(kept * fraction + 0.001f);
                if (back > 0) ports.Refund(keys[i], back);
                s.Ledger[keys[i]] = kept - back;
            }
        }

        private static void Clear(OpSlot s)
        {
            s.Kind = OpKind.None; s.State = OpState.Idle; s.EffectEnds = 0f; s.Target = default; s.Ledger.Clear();
        }

        private void PutPing(OpKind kind, OpPingPhase phase, float until, int detail = 0, int victim = 0)
        {
            RemovePing(kind, phase);
            if (pings.Count >= OpsRules.MaxPings) pings.RemoveAt(0);
            pings.Add(new OpPing(kind, phase, until, ports.NextPingSeq(), detail, victim));
        }

        internal void RemovePing(OpKind kind, OpPingPhase phase)
        {
            for (int i = pings.Count - 1; i >= 0; i--) if (pings[i].Kind == kind && pings[i].Phase == phase) pings.RemoveAt(i);
        }

        private void Queue(OpEventKind kind, OpSlot s) => pending.Add(new OpEvent(kind, OpsRules.DomainOf(s.Kind), s.Kind, s.Target));

        private void Pump()
        {
            if (pending.Count == 0) return;
            drained.Clear();
            drained.AddRange(pending);
            pending.Clear();
            for (int i = 0; i < drained.Count; i++) Happened?.Invoke(drained[i]);
        }
    }
}
