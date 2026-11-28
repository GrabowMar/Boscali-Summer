using System.Collections.Generic;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Orders;

namespace BoscaliSummer.Features.Wing.Domain.Plans
{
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
}
