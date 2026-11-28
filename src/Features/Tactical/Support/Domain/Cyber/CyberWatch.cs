using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Domain.Cyber
{
    internal interface ICyberWatchWorld
    {
        int Humans { get; }

        float NearestPilotMeters(float x, float z);

        bool PackageRoom { get; }
    }

    internal enum CyberWatchAction : byte { None = 0, Hop = 1, Burn = 2, Drop = 3, Purge = 4 }

    internal enum CyberWatchWhy : byte { None, NotDue, Paced, Suspended, NoAnchors, NoSlot, NoNode, Holding, Resting, Failed }

    internal readonly struct CyberWatchPlan
    {
        public readonly CyberWatchAction Action;
        public readonly CyberWatchWhy Why;
        public readonly int NodeId;
        public readonly NodeKind Kind;
        public readonly WatchCode Code;
        public readonly int A, B;
        public readonly CyberOutcome Outcome;

        public CyberWatchPlan(CyberWatchAction action, CyberWatchWhy why, int nodeId = 0, NodeKind kind = NodeKind.Radar, WatchCode code = WatchCode.None, int a = 0, int b = 0,
            CyberOutcome outcome = CyberOutcome.None)
        { Action = action; Why = why; NodeId = nodeId; Kind = kind; Code = code; A = a; B = b; Outcome = outcome; }

        public string Reason => WatchWords.Reason(Code, A, B);

        internal static CyberWatchPlan Idle(CyberWatchWhy why) => new CyberWatchPlan(CyberWatchAction.None, why);
    }

    internal sealed class CyberWatchBrain : WatchBrainBase
    {
        public const float ThinkSeconds = 2f, BurnTrace = 70f, SafeTrace = 96f, HopBudgetTrace = 92f, PilotBurnMeters = 40000f, PilotBurnMinHoldSeconds = 45f,
            RestSeconds = 45f, AiRestSeconds = 150f, BurnSpacingSeconds = 480f, NodeBackoffSeconds = 60f, BurnBackoffSeconds = 30f, PurgeAfterSeconds = 30f;
        public const int MaxHeldByOverlord = 2, MaxBackoffs = 32;
        private const ulong Me = SpaceContacts.WatchOfficerId;

        private readonly Dictionary<int, float> backoff = new Dictionary<int, float>(MaxBackoffs);
        private readonly List<EwSource> trucks = new List<EwSource>(AnchorRules.MaxTrucks);
        private readonly List<CyberNode> held = new List<CyberNode>(CyberRules.MaxHeldPerFaction);
        private readonly List<int> scratch = new List<int>(MaxBackoffs);
        private float restUntil, burnBackoffUntil, clock, lastBurnAt = float.NegativeInfinity;

        public DirectorBias Bias = DirectorBias.Neutral(Front.Cyber);

        public int Hops, Deepers, Burns, Drops, Purges, Failures, Thinks;
        public CyberWatchPlan Last { get; private set; }

        public override void Reset()
        {
            base.Reset(); backoff.Clear(); trucks.Clear(); held.Clear();
            restUntil = burnBackoffUntil = clock = 0f; lastBurnAt = float.NegativeInfinity;
            Hops = Deepers = Burns = Drops = Purges = Failures = Thinks = 0;
            Last = default;
        }

        public static float Projected(CyberIntrusion x, float factor, float now, float window)
        {
            float remain = x.HopTarget != 0 ? Math.Max(0f, x.HopEndsAt - now) : 0f;
            float t1 = Math.Min(window, remain), t2 = Math.Max(0f, window - t1);
            int heldNow = x.HeldCount;
            float trace = x.Trace + (CyberRules.HopTraceRate * (x.HopTarget != 0 ? 1f : 0f) + CyberRules.HeldTraceRate * heldNow) * factor * t1;
            trace += CyberRules.HeldTraceRate * (heldNow + (x.HopTarget != 0 ? 1 : 0)) * factor * t2;
            return trace;
        }

        public static float AfterHop(float trace, int heldNow, NodeKind kind, bool exploit, float factor, float window) =>
            trace + (CyberRules.HopTraceRate + CyberRules.HeldTraceRate * heldNow) * factor * CyberRules.HopSeconds(kind, exploit) +
            CyberRules.HeldTraceRate * (heldNow + 1) * factor * window;

        public static int Priority(NodeKind kind)
        {
            switch (kind)
            {
                case NodeKind.SamC2: return 5;
                case NodeKind.Radar: return 4;
                case NodeKind.Uplink: return 3;
                case NodeKind.Relay: return 2;
                default: return 1;
            }
        }

        public CyberWatchPlan Step(CyberDesk desk, ICyberWatchWorld world, WatchPacer pacer, bool aiFaction, float now)
        {
            if (!SpaceRules.MissionTime(now) || now < nextThinkAt) return CyberWatchPlan.Idle(CyberWatchWhy.NotDue);
            nextThinkAt = now + ThinkSeconds;
            clock = now;
            Thinks++;
            CyberWatchPlan plan = Decide(desk, world, pacer, aiFaction, now);
            if (plan.Action == CyberWatchAction.None) { Last = plan; return plan; }
            if (!pacer.CanAct(WatchDomain.Cyber, aiFaction, now)) { Last = CyberWatchPlan.Idle(CyberWatchWhy.Paced); return Last; }
            Last = Execute(desk, plan, pacer, aiFaction, now);
            return Last;
        }

        private CyberWatchPlan Decide(CyberDesk desk, ICyberWatchWorld world, WatchPacer pacer, bool aiFaction, float now)
        {
            pacer.SetUrgent(WatchDomain.Cyber, false);
            CyberWatchPlan purge = PurgePlan(desk, now);
            if (purge.Action != CyberWatchAction.None) return purge;
            if (desk.Anchors.Count(AnchorKind.EwTruck) == 0) return CyberWatchPlan.Idle(CyberWatchWhy.NoAnchors);
            Prune(now);
            int humans = world.Humans;
            float factor = desk.TraceFactor(now);

            float margin = ThinkSeconds + 1f;
            float window = margin + pacer.WaitSeconds(WatchDomain.Cyber, aiFaction, now);
            float planned = margin + (aiFaction ? WatchPacer.AiGap() : 0f);
            CyberIntrusion mine = desk.Network.Of(Me);

            pacer.SetUrgent(WatchDomain.Cyber, aiFaction && mine != null && Projected(mine, factor, now, margin + WatchPacer.AiGap()) >= SafeTrace);
            if (mine != null)
            {
                CollectHeld(desk, mine);

                float projected = Projected(mine, factor, now, window);
                if (projected >= SafeTrace) return new CyberWatchPlan(CyberWatchAction.Drop, CyberWatchWhy.None, 0, NodeKind.Radar, WatchCode.CyberDropTrace, 0, Pct(mine.Trace));
                if (mine.HopTarget != 0) return CyberWatchPlan.Idle(CyberWatchWhy.Holding);
                CyberWatchPlan burn = BurnPlan(desk, world, mine, now);
                if (burn.Action != CyberWatchAction.None) return burn;

                if (aiFaction && mine.HopTarget == 0 && mine.HeldCount > 0 && mine.Trace >= BurnTrace)
                    return new CyberWatchPlan(CyberWatchAction.Drop, CyberWatchWhy.None, 0, NodeKind.Radar, WatchCode.CyberDropTrace, 0, Pct(mine.Trace));
                return DeeperPlan(desk, mine, factor, planned);
            }
            if (now < restUntil) return CyberWatchPlan.Idle(CyberWatchWhy.Resting);
            return StartPlan(desk, humans, factor, planned, now);
        }

        private CyberWatchPlan PurgePlan(CyberDesk desk, float now)
        {
            IReadOnlyList<CyberBreach> b = desk.Breaches;
            if (b.Count == 0 || desk.PurgeEndsAt > now || now < desk.PurgeReadyAt) return CyberWatchPlan.Idle(CyberWatchWhy.None);
            bool defend = Bias.Directive == FrontDirective.Defend;
            float oldest = now;
            for (int i = 0; i < b.Count; i++) oldest = Math.Min(oldest, b[i].Since);
            if (!defend && now - oldest < PurgeAfterSeconds) return CyberWatchPlan.Idle(CyberWatchWhy.None);
            return new CyberWatchPlan(CyberWatchAction.Purge, CyberWatchWhy.None, 0, b[0].Kind, WatchCode.CyberPurge, b.Count, 0);
        }

        private CyberWatchPlan BurnPlan(CyberDesk desk, ICyberWatchWorld world, CyberIntrusion mine, float now)
        {
            if (mine.HopTarget != 0 || mine.HeldCount == 0 || !world.PackageRoom || now < burnBackoffUntil || now - lastBurnAt < BurnSpacingSeconds) return CyberWatchPlan.Idle(CyberWatchWhy.Holding);
            if (mine.Trace >= BurnTrace && BestHeld(desk, mine, out CyberNode top))
                return new CyberWatchPlan(CyberWatchAction.Burn, CyberWatchWhy.None, top.Id, top.Kind, WatchCode.CyberBurnTrace, (int)top.Kind, Pct(mine.Trace));

            CyberNode best = default; float bestMeters = float.PositiveInfinity; bool found = false;
            foreach (HeldNode h in mine.Held)
            {
                if (h.Kind == NodeKind.Uplink || now - h.Since < PilotBurnMinHoldSeconds || !TryNode(desk, h.NodeId, out CyberNode n)) continue;
                float meters = world.NearestPilotMeters(n.X, n.Z);
                if (meters <= PilotBurnMeters && (!found || meters < bestMeters)) { best = n; bestMeters = meters; found = true; }
            }
            if (found) return new CyberWatchPlan(CyberWatchAction.Burn, CyberWatchWhy.None, best.Id, best.Kind, WatchCode.CyberBurnPilots, (int)best.Kind, (int)Math.Min(255f, Math.Round(bestMeters / 1000f)));
            return CyberWatchPlan.Idle(CyberWatchWhy.Holding);
        }

        private CyberWatchPlan DeeperPlan(CyberDesk desk, CyberIntrusion mine, float factor, float window)
        {
            if (mine.HeldCount >= Math.Min(MaxHeldByOverlord, Bias.MaxHeld) || mine.HeldCount == 0) return CyberWatchPlan.Idle(CyberWatchWhy.Holding);
            int bar = 0;
            foreach (HeldNode h in mine.Held) bar = Math.Max(bar, Bias.NodePriority(h.Kind));
            CyberNode pick = default; bool found = false;
            foreach (CyberNode n in desk.Visible)
            {
                if (desk.Network.IsEngaged(n.Id) || Backed(n.Id) || Bias.NodePriority(n.Kind) <= bar) continue;
                if (!CyberGraph.Reachable(n, null, held, out _, out int via) || via == 0) continue;
                if (AfterHop(mine.Trace, mine.HeldCount, n.Kind, CyberRules.Exploit(n.Kind), factor, window) > HopBudgetTrace) continue;
                if (!found || Better(n, pick)) { pick = n; found = true; }
            }
            if (!found) return CyberWatchPlan.Idle(CyberWatchWhy.Holding);
            return new CyberWatchPlan(CyberWatchAction.Hop, CyberWatchWhy.None, pick.Id, pick.Kind, WatchCode.CyberDeeper, (int)pick.Kind, Pct(mine.Trace));
        }

        private CyberWatchPlan StartPlan(CyberDesk desk, int humans, float factor, float window, float now)
        {
            if (humans > 0 && desk.Network.Active.Count >= CyberRules.IntrusionCap(humans) - 1) return CyberWatchPlan.Idle(CyberWatchWhy.NoSlot);
            desk.Anchors.CopyTrucks(trucks);
            if (trucks.Count == 0) return CyberWatchPlan.Idle(CyberWatchWhy.NoAnchors);
            CyberNode pick = default; bool found = false;
            foreach (CyberNode n in desk.Visible)
            {
                if (desk.Network.IsEngaged(n.Id) || Backed(n.Id)) continue;
                if (!CyberGraph.Reachable(n, trucks, null, out int truck, out _) || truck < 0) continue;
                if (desk.Network.CanStart(Me, truck, humans, now, out _) != CyberOutcome.None) continue;
                if (AfterHop(0f, 0, n.Kind, CyberRules.Exploit(n.Kind), factor, window) > HopBudgetTrace) continue;
                if (!found || Better(n, pick)) { pick = n; found = true; }
            }
            if (!found) return CyberWatchPlan.Idle(CyberWatchWhy.NoNode);
            return new CyberWatchPlan(CyberWatchAction.Hop, CyberWatchWhy.None, pick.Id, pick.Kind, WatchCode.CyberHop, (int)pick.Kind, 0);
        }

        private CyberWatchPlan Execute(CyberDesk desk, in CyberWatchPlan plan, WatchPacer pacer, bool aiFaction, float now)
        {
            CyberResult r;
            switch (plan.Action)
            {
                case CyberWatchAction.Hop: r = desk.Hop(Me, plan.NodeId); break;
                case CyberWatchAction.Burn: r = desk.Burn(Me, plan.NodeId); break;
                case CyberWatchAction.Purge: r = desk.Purge(Me); break;
                default: r = desk.Drop(Me, plan.NodeId); break;
            }
            if (!r.Ok)
            {
                Failures++;
                if (plan.Action == CyberWatchAction.Burn) burnBackoffUntil = now + BurnBackoffSeconds;
                else if (plan.Action == CyberWatchAction.Hop) Back(plan.NodeId, now + NodeBackoffSeconds);
                Defer(now, 5f);
                return new CyberWatchPlan(CyberWatchAction.None, CyberWatchWhy.Failed, plan.NodeId, plan.Kind, plan.Code, plan.A, plan.B, r.Outcome);
            }
            pacer.NoteAct(WatchDomain.Cyber, aiFaction, now);
            switch (plan.Action)
            {
                case CyberWatchAction.Hop: if (plan.Code == WatchCode.CyberDeeper) Deepers++; else Hops++; break;
                case CyberWatchAction.Burn: Burns++; lastBurnAt = now; break;
                case CyberWatchAction.Purge: Purges++; return new CyberWatchPlan(plan.Action, CyberWatchWhy.None, plan.NodeId, plan.Kind, plan.Code, plan.A, plan.B, r.Outcome);
                default: Drops++; break;
            }

            if (plan.Action != CyberWatchAction.Hop && desk.Network.Of(Me) == null) restUntil = now + (aiFaction ? AiRestSeconds : RestSeconds) * Bias.RestScale;
            return new CyberWatchPlan(plan.Action, CyberWatchWhy.None, plan.NodeId, plan.Kind, plan.Code, plan.A, plan.B, r.Outcome);
        }

        private static int Pct(float trace) => (int)Math.Clamp(Math.Round(trace), 0, 100);

        private bool Better(in CyberNode a, in CyberNode b)
        {
            int pa = Bias.NodePriority(a.Kind), pb = Bias.NodePriority(b.Kind);
            if (pa != pb) return pa > pb;
            bool na = Bias.Near(a.X, a.Z), nb = Bias.Near(b.X, b.Z);
            if (na != nb) return na;
            if (a.FrontDistance != b.FrontDistance) return a.FrontDistance < b.FrontDistance;
            return a.Id < b.Id;
        }

        private static bool TryNode(CyberDesk desk, int id, out CyberNode node)
        {
            IReadOnlyList<CyberNode> v = desk.Visible;
            for (int i = 0; i < v.Count; i++) if (v[i].Id == id) { node = v[i]; return true; }
            node = default; return false;
        }

        private void CollectHeld(CyberDesk desk, CyberIntrusion mine)
        {
            held.Clear();
            foreach (HeldNode h in mine.Held) if (TryNode(desk, h.NodeId, out CyberNode n)) held.Add(n);
        }

        private bool BestHeld(CyberDesk desk, CyberIntrusion mine, out CyberNode best)
        {
            best = default; bool found = false;
            foreach (HeldNode h in mine.Held)
                if (TryNode(desk, h.NodeId, out CyberNode n) && (!found || Better(n, best))) { best = n; found = true; }
            return found;
        }

        private bool Backed(int id) => backoff.TryGetValue(id, out float until) && until > clock;

        private void Back(int id, float until)
        {
            if (!backoff.ContainsKey(id) && backoff.Count >= MaxBackoffs) return;
            backoff[id] = until;
        }

        private void Prune(float now)
        {
            if (backoff.Count == 0) return;
            scratch.Clear();
            foreach (var pair in backoff) if (now >= pair.Value) scratch.Add(pair.Key);
            for (int i = 0; i < scratch.Count; i++) backoff.Remove(scratch[i]);
        }
    }
}
