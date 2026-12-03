using System.Collections.Generic;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Formation;
using BoscaliSummer.Features.Wing.Domain.Ground;
using BoscaliSummer.Features.Wing.Domain.Orders;
using BoscaliSummer.Features.Wing.Domain.Plans;
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Networking;
using BoscaliSummer.Features.Wing.Presentation;
using BoscaliSummer.Features.Wing.Runtime.Chatter;

namespace BoscaliSummer.Features.Wing.Runtime
{
    internal sealed class WingPlans : IWingService
    {
        internal static bool ElementFrom(WingService w, int e, out float x0, out float z0, out float speed)
        {
            x0 = z0 = speed = 0f;
            if (w == null || !w.Roster.InUse(e)) return false;
            bool airborne = false;
            foreach (WingMember m in w.Members)
                if (!m.Released && m.Alive && m.Aircraft != null && w.ElementOf(m) == e && !m.OnGround) airborne = true;
            WingPlanner p = w.PlannerOf(e);
            if (airborne && p != null && p.Active && p.Lead != null)
            {
                x0 = p.Lead.Position.X;
                z0 = p.Lead.Position.Z;
                speed = p.Lead.Speed;
                return true;
            }
            int n = 0;
            foreach (WingMember m in w.Members)
            {
                if (m.Released || !m.Alive || m.Aircraft == null || w.ElementOf(m) != e) continue;
                x0 += m.Last.Pos.X;
                z0 += m.Last.Pos.Z;
                speed += m.Last.Vel.Length;
                n++;
            }
            if (n == 0) return false;
            x0 /= n;
            z0 /= n;
            speed /= n;
            if (!airborne) speed = 150f;
            return true;
        }

        public static WingPlans Instance { get; private set; }

        public static float TickSeconds = 0.5f;

        public string Name => "Plans";

        public WingPlan Plan { get; private set; } = new WingPlan();

        public PlanRunner Runner { get; private set; }
        public bool Running => Runner != null && Runner.Running;

        public bool Completed { get; private set; }

        public float FinishedAt { get; private set; }
        public int Sent { get; private set; }

        public readonly float[,] PlannedStart = new float[WingPlan.Lanes, WingPlan.MaxSteps], PlannedEnd = new float[WingPlan.Lanes, WingPlan.MaxSteps];
        private readonly float[] fromX = new float[WingPlan.Lanes], fromZ = new float[WingPlan.Lanes], fromSpeed = new float[WingPlan.Lanes];

        private readonly LaneFacts[] facts = new LaneFacts[WingPlan.Lanes];
        private readonly List<PlanEmit> emits = new List<PlanEmit>(WingPlan.Lanes);
        private readonly bool[] ordered = new bool[WingPlan.Lanes];

        private readonly long[] sentAt = new long[WingPlan.Lanes];
        private readonly long[] completedAt = new long[WingPlan.Lanes];
        private readonly long[] failedAt = new long[WingPlan.Lanes];
        private readonly TransitionReason[] failedWhy = new TransitionReason[WingPlan.Lanes];
        private readonly int[] laneElement = new int[WingPlan.Lanes];
        private readonly List<uint>[] laneIds =
            { new List<uint>(FormationCatalog.MaxSlots), new List<uint>(FormationCatalog.MaxSlots), new List<uint>(FormationCatalog.MaxSlots), new List<uint>(FormationCatalog.MaxSlots) };

        private readonly long[] elementCompleted = new long[WingPlan.Lanes];
        private readonly long[] elementFailed = new long[WingPlan.Lanes];
        private readonly TransitionReason[] elementFailedWhy = new TransitionReason[WingPlan.Lanes];
        private readonly List<uint> scratch = new List<uint>(FormationCatalog.MaxSlots), elementScratch = new List<uint>(FormationCatalog.MaxSlots);
        private readonly bool[] laneActive = new bool[WingPlan.Lanes];
        private EventCursor cursor;
        private float lastTick = float.NegativeInfinity;

        public WingPlans() => Instance = this;

        internal void ReleaseInstance() { if (Instance == this) Instance = null; }

        public void Activate()
        {
            Plan = new WingPlan();
            Runner = null;
            Completed = false;
            Sent = 0;
        }

        public void Deactivate() => Runner?.Abort();

        public void FixedTick(float dt) { }

        public void Clear()
        {
            Abort();
            Plan = new WingPlan();
            Completed = false;
        }

        public void ForgetRun()
        {
            if (Running) return;
            Runner = null;
            Completed = false;
        }

        public void Load(WingPlan plan)
        {
            Abort();
            Plan = plan ?? new WingPlan();
            Completed = false;
        }

        public List<string> Execute()
        {
            WingService w = WingService.Instance;
            if (w == null) return new List<string> { "Wing Command is not ready" };
            if (WingNet.ClientOnly) return new List<string> { "the host plans this mission" };
            List<string> errors = PlanRules.Validate(Plan);
            if (errors.Count > 0) return errors;
            Runner = new PlanRunner(Plan);
            Completed = false;
            Sent = 0;
            cursor.Seen = w.Events.Total;

            foreach (List<uint> ids in laneIds) ids.Clear();
            for (int l = 0; l < WingPlan.Lanes; l++)
            {
                ordered[l] = false;
                sentAt[l] = completedAt[l] = failedAt[l] = elementCompleted[l] = elementFailed[l] = -1;
                laneElement[l] = l;
                Capture(w, l, l);
            }
            for (int l = 0; l < WingPlan.Lanes; l++)
                if (!ElementFrom(w, l, out fromX[l], out fromZ[l], out fromSpeed[l])) fromSpeed[l] = 150f;
            PlanTimeline.Planned(Plan, fromX, fromZ, fromSpeed, PlannedStart, PlannedEnd);
            Runner.Execute(w.MissionTime);
            lastTick = float.NegativeInfinity;
            WingLog.Logger.LogInfo($"[Plan] {Plan.Name} executed");
            return null;
        }

        public void Abort()
        {
            if (!Running) return;
            Runner.Abort();
            WingLog.Logger.LogInfo($"[Plan] {Plan.Name} aborted");
        }

        public int Reaches(in WingScope scope)
        {
            if (!Running) return 0;
            WingService w = WingService.Instance;
            int bits = 0;
            switch (scope.Kind)
            {
                case ScopeKind.Element:
                    for (int l = 0; l < WingPlan.Lanes; l++)
                        if (laneElement[l] == scope.Element) bits |= 1 << l;
                    return bits;
                case ScopeKind.Members:
                    if (scope.Members == null) return 0;
                    foreach (uint id in scope.Members)
                        for (int l = 0; l < WingPlan.Lanes; l++)
                            if (PlanLanes.Reaches(laneIds[l], laneElement[l], id, w != null ? w.Roster.ElementOf(id) : -1)) bits |= 1 << l;
                    return bits;
                default: return (1 << WingPlan.Lanes) - 1;
            }
        }

        public void PlayerOrdered(int lanes)
        {
            for (int l = 0; l < WingPlan.Lanes; l++)
                if ((lanes & (1 << l)) != 0 && Runner?.Current(l) >= 0)
                {
                    ordered[l] = true;
                    lastTick = float.NegativeInfinity;
                    WingLog.Logger.LogInfo($"[Plan] lane {ElementRoster.Letter(l)} held: the player ordered it");
                }
        }

        public void Tick(float dt)
        {
            if (!Running) return;
            WingService w = WingService.Instance;
            if (w == null || WingNet.ClientOnly) return;
            float now = w.MissionTime;
            bool changed = cursor.Seen != w.Events.Total && ReadEvents(w);
            if (!changed && now - lastTick < TickSeconds) return;
            lastTick = now;
            for (int l = 0; l < WingPlan.Lanes; l++)
            {
                completedAt[l] = elementCompleted[laneElement[l]];
                failedAt[l] = elementFailed[laneElement[l]];
                failedWhy[l] = elementFailedWhy[laneElement[l]];
                facts[l] = Facts(w, l, out int alive);
                int s = Runner.Current(l);
                if (s < 0 || Runner.State(l, s) != StepState.Running || facts[l].TaskDone || facts[l].PlayerOrdered) continue;

                if (PlanRunner.Ended(Plan.Steps[l][s], facts[l], -1f)) continue;

                if (TaskKind(Plan.Steps[l][s].Kind) && failedAt[l] >= sentAt[l] && sentAt[l] >= 0)
                    Block(l, s, "its task failed" + (failedWhy[l] == TransitionReason.None ? "" : " (" + failedWhy[l] + ")"));
                else if (alive == 0) Block(l, s, $"lane {ElementRoster.Letter(l)} has no aircraft left");
            }
            emits.Clear();
            Runner.Tick(now, facts, emits);
            foreach (PlanEmit e in emits) Send(w, e);
            if (!Runner.Finished) return;
            Completed = true;
            FinishedAt = now;
            Runner.Abort();
            WingLog.Logger.LogInfo($"[Plan] {Plan.Name} complete");
            WingToast.Show($"{Plan.Name} complete");
        }

        private static bool TaskKind(PlanKind k) =>
            k == PlanKind.Move || k == PlanKind.Route || k == PlanKind.Orbit || k == PlanKind.Cap || k == PlanKind.Sweep
            || k == PlanKind.Land || k == PlanKind.Cargo;

        private bool ReadEvents(WingService w)
        {
            bool changed = false;
            while (cursor.Next(w.Events, out WingEvent e))
            {
                if (e.Element >= WingPlan.Lanes) continue;
                switch (e.Kind)
                {
                    case WingEventKind.TaskCompleted:
                        elementCompleted[e.Element] = cursor.Seen - 1;
                        break;
                    case WingEventKind.TaskFailed:
                        elementFailed[e.Element] = cursor.Seen - 1;
                        elementFailedWhy[e.Element] = e.Reason;
                        break;
                    case WingEventKind.MemberLost:
                    case WingEventKind.Landed:
                    case WingEventKind.Serviced:
                    case WingEventKind.Bingo:
                    case WingEventKind.Winchester:
                    case WingEventKind.TargetDestroyed:
                        break;
                    default: continue;
                }
                changed = true;
            }
            return changed;
        }

        private void Send(WingService w, PlanEmit e)
        {
            int l = e.Lane;
            string name = PlanRules.Name(l, e.Step);
            WingOrder o = e.Order;

            Alive(w, l, scratch);
            Members(w, laneElement[l], elementScratch);
            if (PlanLanes.ByElement(l, laneElement[l], w.Roster.InUse(laneElement[l]), scratch, elementScratch))
                o.Scope = WingScope.OfElement(laneElement[l]);
            else if (scratch.Count > 0) o.Scope = WingScope.OfMembers(scratch.ToArray());
            sentAt[l] = w.Events.Total;
            OrderResult r = OrderExecutor.Execute(o);
            if (!r.Accepted)
            {
                Block(l, e.Step, r.Reason);
                return;
            }
            bool inUse = r.Element >= 0 && r.Element < WingPlan.Lanes && w.Roster.InUse(r.Element);
            if (inUse) laneElement[l] = r.Element;

            PlanKind kind = Plan.Steps[l][e.Step].Kind;
            if (PlanLanes.Recapture(l, r.Element, inUse, kind)) Capture(w, l, laneElement[l]);
            Sent++;
            WingLog.Logger.LogInfo($"[Plan] {name} {kind}: {r.Ack}");
        }

        private void Capture(WingService w, int l, int e)
        {
            laneIds[l].Clear();
            if (!w.Roster.InUse(e)) return;
            for (int k = 0; k < WingPlan.Lanes; k++) laneActive[k] = Runner != null && Runner.Current(k) >= 0;
            foreach (WingMember m in w.Members)
                if (!m.Released && m.Alive && m.Aircraft != null && w.ElementOf(m) == e
                    && !PlanLanes.OwnedElsewhere(l, m.Aircraft.persistentID.Id, laneIds, laneActive))
                    laneIds[l].Add(m.Aircraft.persistentID.Id);
        }

        private static void Members(WingService w, int e, List<uint> into)
        {
            into.Clear();
            foreach (WingMember m in w.Members)
                if (!m.Released && m.Alive && m.Aircraft != null && w.ElementOf(m) == e) into.Add(m.Aircraft.persistentID.Id);
        }

        private void Alive(WingService w, int l, List<uint> into)
        {
            into.Clear();
            foreach (WingMember m in w.Members)
                if (!m.Released && m.Alive && m.Aircraft != null && laneIds[l].Contains(m.Aircraft.persistentID.Id))
                    into.Add(m.Aircraft.persistentID.Id);
        }

        private void Block(int lane, int step, string why)
        {
            Runner.Refused(lane, why);
            string name = PlanRules.Name(lane, step);
            WingLog.Logger.LogInfo($"[Plan] {name} blocked: {why}");
            WingToast.Show($"PLAN {name} BLOCKED · {why}");
        }

        private LaneFacts Facts(WingService w, int l, out int alive)
        {
            var f = new LaneFacts { PlayerOrdered = ordered[l] };
            ordered[l] = false;
            alive = 0;
            int s = Runner.Current(l);
            if (s < 0) return f;
            PlanStep step = Plan.Steps[l][s];
            int flying = 0, empty = 0, back = 0;
            foreach (WingMember m in w.Members)
            {
                if (m.Released || !m.Alive || m.Aircraft == null || !laneIds[l].Contains(m.Aircraft.persistentID.Id)) continue;
                alive++;
                if (m.Bingo.Bingo) f.Bingo = true;
                if (w.AmmoFraction(m) <= 0f) empty++;
                if (m.Recovery == null || m.Recovery.Phase < RecoveryPhase.Ground) flying++;
                if (m.Recovery == null && !m.HasPendingRecovery && !m.OnGround) back++;
            }
            f.Winchester = alive > 0 && empty == alive;
            f.OnStation = OnStation(w, l, step);
            f.TargetsDown = step.Targets != null && step.Targets.Length > 0 && TargetsDown(step.Targets);
            switch (step.Kind)
            {
                case PlanKind.Attack: f.TaskDone = f.TargetsDown; break;

                case PlanKind.Rtb: f.TaskDone = flying == 0; break;

                case PlanKind.Refit: f.TaskDone = alive == 0 || back == alive; break;
                case PlanKind.FormUp: f.TaskDone = true; break;
                default: f.TaskDone = completedAt[l] >= sentAt[l] && sentAt[l] >= 0; break;
            }

            if ((step.Kind == PlanKind.Rtb || step.Kind == PlanKind.Refit || step.Kind == PlanKind.FormUp) && alive == 0) alive = 1;
            return f;
        }

        public static float StationMetres = 3000f;

        public static float OrbitMargin = 1.25f;

        private bool OnStation(WingService w, int l, PlanStep step)
        {
            if (step.Points == null || step.Points.Length == 0) return false;
            Waypoint p = step.Points[0];
            float area = step.Kind == PlanKind.Cap ? (step.Radius > 0f ? step.Radius : AreaGuard.CapRadius)
                : step.Kind == PlanKind.Sweep ? (step.Radius > 0f ? step.Radius : AreaGuard.SweepRadius) : step.Radius;
            foreach (WingMember m in w.Members)
            {
                if (!m.Sendable || !laneIds[l].Contains(m.AircraftId.Id)) continue;

                float r = System.Math.Max(System.Math.Max(StationMetres, area),
                    OrbitMargin * TaskLead.OrbitRadius(WingPlanner.CruiseFraction * m.Profile.CruiseSpeed));
                float dx = m.Last.Pos.X - p.X, dz = m.Last.Pos.Z - p.Z;
                if (dx * dx + dz * dz <= r * r) return true;
            }
            return false;
        }

        private static bool TargetsDown(uint[] ids)
        {
            foreach (uint id in ids)
                if (new PersistentID { Id = id }.TryGetUnit(out Unit u) && u != null && !u.disabled) return false;
            return true;
        }
    }
}
