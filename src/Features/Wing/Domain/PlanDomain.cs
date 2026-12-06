using System;
using System.Collections.Generic;
using System.Globalization;

namespace BoscaliSummer.Features.Wing.Domain;

internal enum PlanKind : byte { Move, Route, Orbit, Cap, Sweep, Attack, Land, Cargo, Rtb, Refit, FormUp }

internal enum PlanStart : byte { Exec, TPlus, After }

internal enum PlanEnd : byte { Arrive, Time, Bingo, Winchester }

internal sealed class PlanStep
{
    public PlanKind Kind;
    public Waypoint[] Points = Array.Empty<Waypoint>();
    public float Radius;
    public uint[] Targets = Array.Empty<uint>();
    public PlanStart Start = PlanStart.Exec;
    public float Delay = 0f;
    public int AfterLane = -1, AfterStep = -1;
    public PlanEnd End = PlanEnd.Arrive;
    public float EndSeconds;
}

internal sealed class WingPlan
{
    public const int Lanes = ElementRoster.MaxElements, MaxSteps = 12;
    public string Name = "PLAN";
    public readonly List<PlanStep>[] Steps = { new List<PlanStep>(), new List<PlanStep>(), new List<PlanStep>(), new List<PlanStep>() };

    public bool Add(int lane, PlanStep step)
    {
        if (lane < 0 || lane >= Lanes || step == null || Steps[lane].Count >= MaxSteps) return false;
        Steps[lane].Add(step);
        return true;
    }
}

internal static class PlanRules
{
    public static string Name(int lane, int step) => ElementRoster.Letter(lane) + (step + 1).ToString(CultureInfo.InvariantCulture);

    public static List<string> Validate(WingPlan plan)
    {
        var errors = new List<string>();
        for (int l = 0; l < WingPlan.Lanes; l++)
            for (int s = 0; s < plan.Steps[l].Count; s++)
            {
                PlanStep p = plan.Steps[l][s];
                string name = Name(l, s) + " ";
                int points = p.Points?.Length ?? 0;
                switch (p.Kind)
                {
                    case PlanKind.Route:
                        if (points < 2) errors.Add(name + "needs two points");
                        break;
                    case PlanKind.Attack:
                        if ((p.Targets?.Length ?? 0) == 0) errors.Add(name + "needs a target");
                        break;
                    case PlanKind.Rtb:
                    case PlanKind.Refit:
                    case PlanKind.FormUp:
                        break;
                    default:
                        if (points < 1) errors.Add(name + "needs a point");
                        break;
                }
                if (p.End == PlanEnd.Arrive && (p.Kind == PlanKind.Orbit || p.Kind == PlanKind.Cap || p.Kind == PlanKind.Sweep))
                    errors.Add(name + "never arrives: end it by time, bingo or Winchester");
                if ((p.Kind == PlanKind.Cap || p.Kind == PlanKind.Sweep) && p.Radius > 0f &&
                    (p.Radius < AreaGuard.MinRadius || p.Radius > AreaGuard.MaxRadius))
                    errors.Add(name + "radius 2 to 40 km");
                if (p.Start != PlanStart.After) continue;
                if (p.AfterLane < 0 || p.AfterLane >= WingPlan.Lanes || p.AfterStep < 0 || p.AfterStep >= plan.Steps[p.AfterLane].Count)
                    errors.Add(name + "waits for a step that does not exist");
                else if (WaitsFor(plan, p.AfterLane, p.AfterStep, l, s, 0))
                    errors.Add(name + "waits for itself");
            }
        return errors;
    }

    public static bool Holds(OrderKind kind)
    {
        switch (kind)
        {
            case OrderKind.Task:
            case OrderKind.FormUp:
            case OrderKind.Rtb:
            case OrderKind.Refit:
            case OrderKind.Engage:
            case OrderKind.Attack:
            case OrderKind.Splash:
            case OrderKind.BreakOff:
            case OrderKind.LandHere:
            case OrderKind.TakeOff:
            case OrderKind.DeliverCargo:
            case OrderKind.EscortMe:
            case OrderKind.EscortTarget:
                return true;
            default:
                return false;
        }
    }

    private static bool WaitsFor(WingPlan plan, int l, int s, int tl, int ts, int depth)
    {
        if (l == tl && s == ts) return true;
        if (depth > WingPlan.Lanes * WingPlan.MaxSteps) return true;
        if (s > 0 && WaitsFor(plan, l, s - 1, tl, ts, depth + 1)) return true;
        PlanStep p = plan.Steps[l][s];
        if (p.Start != PlanStart.After || p.AfterLane < 0 || p.AfterLane >= WingPlan.Lanes || p.AfterStep < 0
            || p.AfterStep >= plan.Steps[p.AfterLane].Count) return false;
        return WaitsFor(plan, p.AfterLane, p.AfterStep, tl, ts, depth + 1);
    }
}

internal static class PlanCompile
{
    public static WingOrder Order(PlanStep p, int element)
    {
        WingScope scope = WingScope.OfElement(element);
        Waypoint at = p.Points != null && p.Points.Length > 0 ? p.Points[0] : default;
        WingOrder o;
        switch (p.Kind)
        {
            case PlanKind.Route: o = WingOrder.Tasked(WingTask.Route(p.Points), scope); break;
            case PlanKind.Orbit: o = WingOrder.Tasked(WingTask.Orbit(at), scope); break;
            case PlanKind.Cap: o = WingOrder.Tasked(WingTask.Cap(at, p.Radius > 0f ? p.Radius : AreaGuard.CapRadius), scope); break;
            case PlanKind.Sweep: o = WingOrder.Tasked(WingTask.Sweep(at, p.Radius > 0f ? p.Radius : AreaGuard.SweepRadius), scope); break;
            case PlanKind.Attack: o = new WingOrder { Kind = OrderKind.Attack, Units = p.Targets, Scope = scope }; break;
            case PlanKind.Land:
                at.Action = ArrivalAction.Land;
                o = WingOrder.Tasked(WingTask.Move(at), scope);
                break;
            case PlanKind.Cargo:
                at.Action = ArrivalAction.Cargo;
                o = WingOrder.Tasked(WingTask.Move(at), scope);
                break;
            case PlanKind.Rtb: o = WingOrder.Of(OrderKind.Rtb, scope); break;
            case PlanKind.Refit: o = WingOrder.Of(OrderKind.Refit, scope); break;
            case PlanKind.FormUp: o = WingOrder.Of(OrderKind.FormUp, scope); break;
            default: o = WingOrder.Tasked(WingTask.Move(at), scope); break;
        }
        o.Source = OrderSource.Plan;
        return o;
    }
}

internal enum StepState : byte { Pending, Running, Done, Held, Blocked, Skipped }

internal struct LaneFacts
{
    public bool TaskDone;
    public bool Bingo, Winchester, TargetsDown;
    public bool OnStation;
    public bool PlayerOrdered;
}

internal struct PlanEmit
{
    public int Lane, Step;
    public WingOrder Order;
}

internal sealed class PlanRunner
{
    private readonly WingPlan plan;
    private readonly StepState[,] state = new StepState[WingPlan.Lanes, WingPlan.MaxSteps];
    private readonly float[,] doneAt = new float[WingPlan.Lanes, WingPlan.MaxSteps];
    private readonly float[,] startedAt = new float[WingPlan.Lanes, WingPlan.MaxSteps];
    private readonly int[] current = new int[WingPlan.Lanes];
    private readonly float[] startAt = new float[WingPlan.Lanes];
    private readonly float[] stationAt = new float[WingPlan.Lanes];
    private readonly bool[] resend = new bool[WingPlan.Lanes];
    private readonly bool[,] wentOut = new bool[WingPlan.Lanes, WingPlan.MaxSteps];
    private readonly string[] why = new string[WingPlan.Lanes];
    private float execAt;

    public PlanRunner(WingPlan plan) => this.plan = plan;
    public bool Running { get; private set; }

    public bool Finished
    {
        get
        {
            if (!Running) return false;
            for (int l = 0; l < WingPlan.Lanes; l++)
                if (Current(l) >= 0) return false;
            return true;
        }
    }

    public float ExecutedAt => execAt;
    public StepState State(int lane, int step) => state[lane, step];
    public float StartedAt(int lane, int step) => startedAt[lane, step] - execAt;
    public float EndedAt(int lane, int step) => doneAt[lane, step] - execAt;
    public int Current(int lane) => current[lane] < plan.Steps[lane].Count ? current[lane] : -1;
    public string Why(int lane) => why[lane];

    public void Execute(float time)
    {
        execAt = time;
        Running = true;
        for (int l = 0; l < WingPlan.Lanes; l++)
        {
            current[l] = 0;
            resend[l] = false;
            why[l] = null;
            for (int s = 0; s < WingPlan.MaxSteps; s++)
            {
                state[l, s] = StepState.Pending;
                doneAt[l, s] = float.NaN;
                startedAt[l, s] = float.NaN;
                wentOut[l, s] = false;
            }
        }
    }

    public void Abort() => Running = false;

    public int Tick(float time, LaneFacts[] facts, List<PlanEmit> into)
    {
        if (!Running) return 0;
        int sent = 0;
        for (int l = 0; l < WingPlan.Lanes; l++)
        {
            List<PlanStep> steps = plan.Steps[l];
            LaneFacts f = facts != null && l < facts.Length ? facts[l] : default;

            for (int guard = 0; guard <= WingPlan.MaxSteps && current[l] < steps.Count; guard++)
            {
                int i = current[l];
                StepState st = state[l, i];
                if (st == StepState.Held || st == StepState.Blocked) break;
                if (f.PlayerOrdered && (st == StepState.Running || st == StepState.Pending))
                {
                    state[l, i] = StepState.Held;
                    break;
                }
                if (st == StepState.Skipped || st == StepState.Done)
                {
                    current[l]++;
                    continue;
                }
                if (st == StepState.Running)
                {
                    float from = startAt[l];
                    if (OnArea(steps[i].Kind))
                    {
                        if (float.IsNaN(stationAt[l]) && f.OnStation) stationAt[l] = time;
                        from = stationAt[l];
                    }
                    if (!Ended(steps[i], f, float.IsNaN(from) ? -1f : time - from)) break;
                    state[l, i] = StepState.Done;
                    doneAt[l, i] = time;
                    current[l]++;
                    continue;
                }
                if (!resend[l] && !Ready(l, i, time)) break;
                resend[l] = false;
                state[l, i] = StepState.Running;
                wentOut[l, i] = true;
                if (float.IsNaN(startedAt[l, i])) startedAt[l, i] = time;
                startAt[l] = time;
                stationAt[l] = float.NaN;
                into?.Add(new PlanEmit { Lane = l, Step = i, Order = PlanCompile.Order(steps[i], l) });
                sent++;
                break;
            }
        }
        return sent;
    }

    private bool Ready(int l, int i, float time)
    {
        PlanStep p = plan.Steps[l][i];
        switch (p.Start)
        {
            case PlanStart.TPlus: return time >= execAt + p.Delay;
            case PlanStart.After:
            {
                if (p.AfterLane < 0 || p.AfterLane >= WingPlan.Lanes || p.AfterStep < 0 || p.AfterStep >= WingPlan.MaxSteps) return false;
                StepState dep = state[p.AfterLane, p.AfterStep];
                return (dep == StepState.Done || dep == StepState.Skipped) && time >= doneAt[p.AfterLane, p.AfterStep] + p.Delay;
            }
            default: return true;
        }
    }

    private static bool OnArea(PlanKind k) => k == PlanKind.Orbit || k == PlanKind.Cap || k == PlanKind.Sweep;

    internal static bool Ended(PlanStep p, in LaneFacts f, float elapsed)
    {
        switch (p.End)
        {
            case PlanEnd.Time: return elapsed >= p.EndSeconds;
            case PlanEnd.Bingo: return f.Bingo;
            case PlanEnd.Winchester: return f.Winchester;
            default: return f.TaskDone;
        }
    }

    public void Refused(int lane, string reason)
    {
        int i = current[lane];
        if (i >= plan.Steps[lane].Count) return;
        state[lane, i] = StepState.Blocked;
        why[lane] = reason;
    }

    public void Retry(int lane)
    {
        int i = current[lane];
        if (i >= plan.Steps[lane].Count || state[lane, i] != StepState.Blocked) return;
        state[lane, i] = StepState.Pending;
        why[lane] = null;
        resend[lane] = wentOut[lane, i];
    }

    public void Skip(int lane, float time)
    {
        int i = current[lane];
        if (i >= plan.Steps[lane].Count) return;
        state[lane, i] = StepState.Skipped;
        doneAt[lane, i] = time;
        why[lane] = null;
        resend[lane] = false;
        current[lane]++;
    }

    public void Resume(int lane)
    {
        int i = current[lane];
        if (i >= plan.Steps[lane].Count || state[lane, i] != StepState.Held) return;
        state[lane, i] = StepState.Pending;
        resend[lane] = wentOut[lane, i];
    }
}

internal static class PlanLanes
{
    public static bool ByElement(int lane, int element, bool inUse, IReadOnlyList<uint> laneIds, IReadOnlyList<uint> elementIds)
    {
        if (!inUse || (element == 0 && lane != 0)) return false;
        if (laneIds.Count == 0) return true;
        if (laneIds.Count != elementIds.Count) return false;
        foreach (uint id in laneIds)
            if (!Contains(elementIds, id)) return false;
        return true;
    }

    public static bool Recapture(int lane, int result, bool inUse, PlanKind kind) =>
        kind != PlanKind.Rtb && kind != PlanKind.Refit && result >= 0 && inUse && (lane == 0 || result != 0);

    public static bool OwnedElsewhere(int lane, uint id, IReadOnlyList<uint>[] laneIds, bool[] active)
    {
        for (int l = 0; l < laneIds.Length; l++)
            if (l != lane && active[l] && Contains(laneIds[l], id)) return true;
        return false;
    }

    public static bool Reaches(IReadOnlyList<uint> laneIds, int laneElement, uint id, int idElement) =>
        laneIds.Count > 0 ? Contains(laneIds, id) : idElement == laneElement;

    private static bool Contains(IReadOnlyList<uint> ids, uint id)
    {
        for (int i = 0; i < ids.Count; i++)
            if (ids[i] == id) return true;
        return false;
    }
}

internal static class PlanTimeline
{
    public static void Planned(WingPlan plan, float[] x, float[] z, float[] speed, float[,] start, float[,] end)
    {
        for (int l = 0; l < WingPlan.Lanes; l++)
            for (int s = 0; s < WingPlan.MaxSteps; s++)
                start[l, s] = end[l, s] = float.NaN;

        Span<int> done = stackalloc int[WingPlan.Lanes];
        Span<float> fx = stackalloc float[WingPlan.Lanes], fz = stackalloc float[WingPlan.Lanes];
        for (int l = 0; l < WingPlan.Lanes; l++)
        {
            fx[l] = x[l];
            fz[l] = z[l];
        }
        bool changed = true;
        while (changed)
        {
            changed = false;
            for (int l = 0; l < WingPlan.Lanes; l++)
                while (done[l] < plan.Steps[l].Count)
                {
                    int s = done[l];
                    PlanStep p = plan.Steps[l][s];
                    float from = s == 0 ? 0f : end[l, s - 1];
                    float at;
                    bool wait = false;
                    switch (p.Start)
                    {
                        case PlanStart.TPlus:
                            at = Math.Max(from, p.Delay);
                            break;
                        case PlanStart.After:
                            if (p.AfterLane < 0 || p.AfterLane >= WingPlan.Lanes || p.AfterLane == l || p.AfterStep < 0
                                || p.AfterStep >= plan.Steps[p.AfterLane].Count) at = float.NaN;
                            else if (done[p.AfterLane] <= p.AfterStep)
                            {
                                at = float.NaN;
                                wait = true;
                            }
                            else at = Math.Max(from, end[p.AfterLane, p.AfterStep] + p.Delay);
                            break;
                        default:
                            at = from;
                            break;
                    }
                    if (wait) break;
                    float px = fx[l], pz = fz[l];
                    float length = Duration(p, ref px, ref pz, speed[l]);
                    fx[l] = px;
                    fz[l] = pz;
                    start[l, s] = at;
                    end[l, s] = at + length;
                    done[l]++;
                    changed = true;
                }
        }
    }

    private static float Duration(PlanStep p, ref float x, ref float z, float speed)
    {
        float metres = 0f;
        if (p.Points != null && p.Kind != PlanKind.Attack)
            foreach (Waypoint w in p.Points)
            {
                float dx = w.X - x, dz = w.Z - z;
                metres += (float)Math.Sqrt(dx * dx + dz * dz);
                x = w.X;
                z = w.Z;
            }
        float travel = metres <= 0f ? 0f : speed > 1f ? metres / speed : float.NaN;
        bool time = p.End == PlanEnd.Time;
        switch (p.Kind)
        {
            case PlanKind.Move:
            case PlanKind.Route:
            case PlanKind.Land:
            case PlanKind.Cargo:
                return time ? p.EndSeconds : p.End == PlanEnd.Arrive ? travel : float.NaN;
            case PlanKind.Orbit:
            case PlanKind.Cap:
            case PlanKind.Sweep:
                return time ? travel + p.EndSeconds : float.NaN;
            case PlanKind.FormUp:
                return 0f;
            default:
                return time ? p.EndSeconds : float.NaN;
        }
    }
}

internal static class PlanWords
{
    public static string Start(WingPlan plan, int lane, int step)
    {
        PlanStep p = plan.Steps[lane][step];
        switch (p.Start)
        {
            case PlanStart.TPlus: return "T+" + WmcText.Clock(p.Delay);
            case PlanStart.After:
                return "AFTER " + PlanRules.Name(p.AfterLane, p.AfterStep) + (p.Delay > 0f ? " +" + WmcText.Clock(p.Delay) : "");
            default:
                return step > 0 ? "AFTER " + PlanRules.Name(lane, step - 1) : "EXEC";
        }
    }

    public static string Step(PlanStep p)
    {
        string k = Kind(p.Kind);
        switch (p.Kind)
        {
            case PlanKind.Route: return k + " " + (p.Points?.Length ?? 0).ToString(CultureInfo.InvariantCulture) + " PT";
            case PlanKind.Attack: return k + " " + (p.Targets?.Length ?? 0).ToString(CultureInfo.InvariantCulture) + " TGT";
            default: return k;
        }
    }

    public static string Kind(PlanKind k)
    {
        switch (k)
        {
            case PlanKind.FormUp: return "FORM UP";
            default: return k.ToString().ToUpperInvariant();
        }
    }

    public static string State(PlanRunner r, int lane, int step)
    {
        if (r == null) return "WAIT";
        switch (r.State(lane, step))
        {
            case StepState.Running: return "RUN";
            case StepState.Done: return "DONE";
            case StepState.Held: return "HELD";
            case StepState.Blocked: return "BLOCKED";
            case StepState.Skipped: return "SKIP";
            default:
                int current = r.Current(lane);
                return r.Running && current >= 0 && (step == current || step == current + 1) ? "NEXT" : "WAIT";
        }
    }

    public static string Bar(WingPlan plan, bool running, bool completed)
    {
        int n = 0;
        for (int l = 0; l < WingPlan.Lanes; l++) n += plan.Steps[l].Count;
        string state = running ? "RUNNING" : completed ? "DONE" : "DRAFT";
        return plan.Name + " · " + state + " · " + n.ToString(CultureInfo.InvariantCulture) + (n == 1 ? " STEP" : " STEPS");
    }
}
