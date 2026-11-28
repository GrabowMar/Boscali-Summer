using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Support.Domain.Cyber;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Domain.Sof
{
    internal interface ISofWatchWorld
    {
        int Humans { get; }

        bool AllowRecon { get; }

        bool TryGround(in SofTarget target, out float value, out WatchKind kind);

        bool CyberNear(float x, float z);
    }

    internal enum SofWatchAction : byte { None = 0, Raise = 1, Mission = 2, Order = 3, Sweep = 4 }

    internal enum SofWatchWhy : byte { None, NotDue, Paced, Suspended, NoCamp, NoSlot, NoWork, Waiting, Resting, Failed }

    internal readonly struct SofWatchPlan
    {
        public readonly SofWatchAction Action;
        public readonly SofWatchWhy Why;
        public readonly int Slot, TargetId;
        public readonly MissionKind Mission;
        public readonly TeamVerb Verb;
        public readonly float X, Z;
        public readonly WatchCode Code;
        public readonly int A, B;
        public readonly SofOutcome Outcome;

        public SofWatchPlan(SofWatchAction action, SofWatchWhy why, int slot = 0, MissionKind mission = MissionKind.None, int targetId = 0, TeamVerb verb = TeamVerb.Cancel,
            float x = 0f, float z = 0f, WatchCode code = WatchCode.None, int a = 0, int b = 0, SofOutcome outcome = SofOutcome.None)
        { Action = action; Why = why; Slot = slot; Mission = mission; TargetId = targetId; Verb = verb; X = x; Z = z; Code = code; A = a; B = b; Outcome = outcome; }

        public string Reason => WatchWords.Reason(Code, A, B);

        internal static SofWatchPlan Idle(SofWatchWhy why) => new SofWatchPlan(SofWatchAction.None, why);
    }

    internal sealed class SofWatchBrain : WatchBrainBase
    {
        public const float ThinkSeconds = 2f, HighValueScore = 10f, NearFrontMeters = 20000f, MaxEtaSeconds = 900f, SabotageCooldownSeconds = 600f,
            TargetBackoffSeconds = 600f, FailBackoffSeconds = 60f, ReconSpacingMeters = 1500f, ReconStandOffMeters = 900f, ReconRepeatSeconds = 300f,
            UrgentFloor = 15f, SweepAfterSeconds = 30f, ApproachMeters = 1600f, PushBelow = 20f, PushStopAbove = 35f, HoldAt = 50f, ResumeBelow = 30f, ExfilAt = 40f, PushMinMeters = 1500f, StrandedMeters = 300f, RisingEpsilon = 0.2f;
        public const float ReadyMaxExposure = 10f, CommitCeiling = 85f, CommitMargin = 15f, OnSiteHoldAt = 45f, ProjectedExfil = 95f, ProjectedFloor = 40f, RiskRadiusMeters = 1000f, ArmourRadiusMeters = 1000f;
        public const int MaxBackoffs = 32, MaxRecon = 4, MaxRevealedNear = 3;
        private const ulong Me = SpaceContacts.WatchOfficerId;

        private readonly Dictionary<int, float> backoff = new Dictionary<int, float>(MaxBackoffs);
        private readonly List<int> scratch = new List<int>(MaxBackoffs);
        private readonly float[] reconX = new float[MaxRecon], reconZ = new float[MaxRecon], reconAt = new float[MaxRecon];
        private int reconHead, reconCount;
        private float sabotageAt = float.NegativeInfinity, clock;
        private float lastExposure = -1f, lastExposureAt;
        private int lastSlot = -1;

        public DirectorBias Bias = DirectorBias.Neutral(Front.Sof);

        public int Raises, Missions, Orders, Sweeps, Failures, Thinks;
        public SofWatchPlan Last { get; private set; }

        public override void Reset()
        {
            base.Reset(); backoff.Clear();
            Array.Clear(reconAt, 0, reconAt.Length);
            reconHead = reconCount = 0;
            clock = lastExposureAt = 0f; sabotageAt = float.NegativeInfinity; lastExposure = -1f; lastSlot = -1;
            Raises = Missions = Orders = Sweeps = Failures = Thinks = 0;
            Last = default;
        }

        public SofWatchPlan Step(SofDesk desk, ISofWatchWorld world, WatchPacer pacer, bool aiFaction, float now)
        {
            if (!SpaceRules.MissionTime(now) || now < nextThinkAt) return SofWatchPlan.Idle(SofWatchWhy.NotDue);
            nextThinkAt = now + ThinkSeconds;
            clock = now;
            Thinks++;
            SofWatchPlan plan = Decide(desk, world, pacer, aiFaction, now);
            if (plan.Action == SofWatchAction.None) { Last = plan; return plan; }
            if (!pacer.CanAct(WatchDomain.Sof, aiFaction, now)) { Last = SofWatchPlan.Idle(SofWatchWhy.Paced); return Last; }
            Last = Execute(desk, plan, pacer, aiFaction, now);
            return Last;
        }

        private SofWatchPlan Decide(SofDesk desk, ISofWatchWorld world, WatchPacer pacer, bool aiFaction, float now)
        {
            Prune(now);
            SofWatchPlan sweep = SweepPlan(desk, now);
            if (sweep.Action != SofWatchAction.None) return sweep;
            SofTeam team = Mine(desk);
            pacer.SetUrgent(WatchDomain.Sof, false);
            if (team == null) return SofWatchPlan.Idle(SofWatchWhy.Waiting);
            if (team.Slot != lastSlot) { lastSlot = team.Slot; lastExposure = -1f; }
            float prior = lastExposure, priorAt = lastExposureAt;
            lastExposure = team.Exposure; lastExposureAt = now;
            switch (team.State)
            {
                case TeamState.Moving:
                case TeamState.Returning:
                case TeamState.OnSite:
                    return SteerPlan(team, prior, priorAt, pacer, aiFaction, now);
                case TeamState.Ready:
                    return ReadyPlan(desk, world, team, now);
                default:
                    return SofWatchPlan.Idle(SofWatchWhy.Waiting);
            }
        }

        private SofWatchPlan SweepPlan(SofDesk desk, float now)
        {
            int n = desk.Hostiles.Count;
            if (n == 0 || desk.SweepEndsAt > now || now < desk.SweepReadyAt) return SofWatchPlan.Idle(SofWatchWhy.None);
            float oldest = now;
            for (int i = 0; i < n; i++) oldest = Math.Min(oldest, desk.Hostiles[i].Since);
            if (Bias.Directive != FrontDirective.Hold && now - oldest < SweepAfterSeconds) return SofWatchPlan.Idle(SofWatchWhy.None);
            return new SofWatchPlan(SofWatchAction.Sweep, SofWatchWhy.None, 0, MissionKind.None, 0, TeamVerb.Cancel, 0f, 0f, WatchCode.SofSweep, n, 0);
        }

        private SofTeam Mine(SofDesk desk)
        {
            for (int i = 0; i < desk.Teams.Length; i++)
            {
                SofTeam t = desk.Teams[i];
                if (t.Active && t.State != TeamState.Lost && t.Raiser == Me) return t;
            }
            return null;
        }

        private SofWatchPlan ReadyPlan(SofDesk desk, ISofWatchWorld world, SofTeam team, float now)
        {
            bool away = BaseDistance(desk, team) > StrandedMeters;
            if (team.Ammo + 0.01f < SofDesk.AmmoPerMission)
                return away ? Exfil(team, WatchCode.SofExfilDone, (int)Math.Round(team.Ammo)) : SofWatchPlan.Idle(SofWatchWhy.Waiting);

            if (team.Exposure > ReadyMaxExposure) return away ? Exfil(team, WatchCode.SofExfilDone, (int)Math.Round(team.Ammo)) : SofWatchPlan.Idle(SofWatchWhy.Waiting);
            SofWatchPlan pick = Choose(desk, world, team, now);
            if (pick.Action != SofWatchAction.None) return WithSlot(pick, team.Slot);
            return away ? Exfil(team, WatchCode.SofExfilDone, (int)Math.Round(team.Ammo)) : SofWatchPlan.Idle(SofWatchWhy.NoWork);
        }

        private static SofWatchPlan WithSlot(in SofWatchPlan p, int slot)
        {
            int a = p.Code == WatchCode.SofSabotage ? (p.A & ~3) | (slot & 3) : p.Code == WatchCode.SofLase || p.Code == WatchCode.SofRecon ? slot : p.A;
            return new SofWatchPlan(p.Action, p.Why, slot, p.Mission, p.TargetId, p.Verb, p.X, p.Z, p.Code, a, p.B);
        }

        private SofWatchPlan Choose(SofDesk desk, ISofWatchWorld world, SofTeam team, float now)
        {
            IReadOnlyList<SofTarget> visible = desk.Visible;

            if (now - sabotageAt >= SabotageCooldownSeconds * Bias.SabotageCooldownScale)
            {
                int bestIndex = -1, bestOdds = 0, bestRank = 0;
                for (int i = 0; i < visible.Count; i++)
                {
                    SofTarget t = visible[i];
                    if (t.Kind != TargetKind.Anchor || Backed(t.Id) || !Reachable(team, t) || RevealedNear(visible, world, t, RiskRadiusMeters, false) > MaxRevealedNear) continue;
                    int odds = SofRules.Odds(team.Exposure, RevealedNear(visible, world, t, ArmourRadiusMeters, true), false, SofRules.Exploit(t.Kind, t.Sub), world.CyberNear(t.X, t.Z));
                    if (odds < Bias.MinSabotageOdds) continue;
                    int rank = odds + Bias.OddsBonus(t.X, t.Z);
                    if (bestIndex < 0 || rank > bestRank || (rank == bestRank && AnchorRank(t.Sub) > AnchorRank(visible[bestIndex].Sub)) ||
                        (rank == bestRank && AnchorRank(t.Sub) == AnchorRank(visible[bestIndex].Sub) && t.Id < visible[bestIndex].Id)) { bestIndex = i; bestOdds = odds; bestRank = rank; }
                }
                if (bestIndex >= 0)
                {
                    SofTarget t = visible[bestIndex];
                    return new SofWatchPlan(SofWatchAction.Mission, SofWatchWhy.None, team.Slot, MissionKind.Sabotage, t.Id, TeamVerb.Cancel, t.X, t.Z, WatchCode.SofSabotage, ((int)t.Sub << 2) | (team.Slot & 3), bestOdds);
                }
            }

            int pickIndex = -1; float pickScore = float.NegativeInfinity;
            for (int i = 0; i < visible.Count; i++)
            {
                SofTarget t = visible[i];
                if (t.Kind != TargetKind.Ground || Backed(t.Id) || t.Front > NearFrontMeters * Bias.NearFrontScale || !Reachable(team, t)) continue;
                if (!world.TryGround(t, out float value, out WatchKind kind) || RevealedNear(visible, world, t, RiskRadiusMeters, false) > MaxRevealedNear) continue;
                float score = WatchOfficerPolicy.Score(new WatchTarget(t.Id, t.X, t.Z, value, kind, false, false, float.MaxValue, t.Front)) * Bias.Focus(t.X, t.Z);
                if (score > pickScore || (score == pickScore && t.Id < visible[pickIndex].Id)) { pickIndex = i; pickScore = score; }
            }
            if (pickIndex < 0) return SofWatchPlan.Idle(SofWatchWhy.NoWork);
            SofTarget g = visible[pickIndex];
            int km = (int)Math.Min(255f, Math.Round(Math.Max(0f, g.Front) / 1000f));
            if (pickScore >= HighValueScore)
                return new SofWatchPlan(SofWatchAction.Mission, SofWatchWhy.None, team.Slot, MissionKind.Lase, g.Id, TeamVerb.Cancel, g.X, g.Z, WatchCode.SofLase, team.Slot, km);
            if (world.AllowRecon && Bias.AllowRecon)
            {
                float px = g.X, pz = g.Z, d = SofRules.Distance(team.X, team.Z, g.X, g.Z);
                if (d > ReconStandOffMeters) { float k = (d - ReconStandOffMeters) / d; px = team.X + (g.X - team.X) * k; pz = team.Z + (g.Z - team.Z) * k; }
                if (!ReconRecent(px, pz, now))
                    return new SofWatchPlan(SofWatchAction.Mission, SofWatchWhy.None, team.Slot, MissionKind.Recon, g.Id, TeamVerb.Cancel, px, pz, WatchCode.SofRecon, team.Slot, km);
            }
            return SofWatchPlan.Idle(SofWatchWhy.NoWork);
        }

        private static int RevealedNear(IReadOnlyList<SofTarget> visible, ISofWatchWorld world, in SofTarget at, float radius, bool armouredOnly)
        {
            int n = 0;
            for (int i = 0; i < visible.Count; i++)
            {
                SofTarget o = visible[i];
                if (o.Id == at.Id || o.Kind != TargetKind.Ground || SofRules.Distance(o.X, o.Z, at.X, at.Z) > radius) continue;
                if (armouredOnly && !(world.TryGround(o, out _, out WatchKind kind) && kind == WatchKind.Armour)) continue;
                n++;
            }
            return n;
        }

        private static int AnchorRank(AnchorSub sub) => sub == AnchorSub.DataCenter ? 4 : sub == AnchorSub.EwTruck ? 3 : sub == AnchorSub.Uplink ? 2 : 1;

        private static bool Reachable(SofTeam team, in SofTarget t) =>
            SofRules.Distance(team.X, team.Z, t.X, t.Z) / SofRules.SpeedMetresPerSecond <= MaxEtaSeconds * SofRules.PushSpeedFactor;

        private SofWatchPlan SteerPlan(SofTeam team, float prior, float priorAt, WatchPacer pacer, bool aiFaction, float now)
        {
            bool rising = prior >= 0f && team.Exposure > prior + RisingEpsilon;
            int exposure = (int)Math.Round(team.Exposure);

            float rate = prior >= 0f && now > priorAt ? (team.Exposure - prior) / (now - priorAt) : 0f;
            float projected = team.Exposure + Math.Max(0f, rate) * (ThinkSeconds + 1f + pacer.WaitSeconds(WatchDomain.Sof, aiFaction, now));

            bool moving = team.State == TeamState.Moving || team.State == TeamState.OnSite;
            bool approaching = team.State == TeamState.Moving && team.HasDest && SofRules.Distance(team.X, team.Z, team.DestX, team.DestZ) <= ApproachMeters;
            pacer.SetUrgent(WatchDomain.Sof, aiFaction && moving && (approaching || (team.Exposure >= UrgentFloor && rising && team.Exposure + rate * (ThinkSeconds + 1f + WatchPacer.AiGap()) >= ProjectedExfil)));

            bool committed = Committed(team, rate);
            if (team.State != TeamState.Returning && ((team.Exposure >= ExfilAt && rising && !committed) || (team.Exposure >= ProjectedFloor && projected >= ProjectedExfil)))
                return Exfil(team, WatchCode.SofExfil, exposure);
            if (team.HoldOn && team.Exposure <= ResumeBelow) return Verb(team, TeamVerb.Hold, WatchCode.SofResume, exposure);

            if (team.PushOn && rising && committed) return Verb(team, TeamVerb.Push, WatchCode.SofResume, exposure);
            if (team.State == TeamState.OnSite && !team.HoldOn && rising && committed && team.Exposure >= OnSiteHoldAt) return Verb(team, TeamVerb.Hold, WatchCode.SofHold, exposure);

            if (team.PushOn && !rising && team.Exposure >= PushStopAbove) return Verb(team, TeamVerb.Push, WatchCode.SofResume, exposure);

            if (team.State == TeamState.Moving && !team.HoldOn && !rising && team.Exposure >= HoldAt) return Verb(team, TeamVerb.Hold, WatchCode.SofHold, exposure);
            bool far = team.HasDest && SofRules.Distance(team.X, team.Z, team.DestX, team.DestZ) >= PushMinMeters;
            if ((team.State == TeamState.Moving || team.State == TeamState.Returning) && !team.PushOn && !team.HoldOn && team.Exposure <= PushBelow && far)
                return Verb(team, TeamVerb.Push, WatchCode.SofPush, exposure);
            return SofWatchPlan.Idle(SofWatchWhy.Waiting);
        }

        private static bool Committed(SofTeam team, float rate)
        {
            if (team.Mission == MissionKind.None || (team.State != TeamState.Moving && team.State != TeamState.OnSite)) return false;
            float eta = team.State == TeamState.Moving && team.HasDest
                ? SofRules.Distance(team.X, team.Z, team.DestX, team.DestZ) / (SofRules.SpeedMetresPerSecond * (team.PushOn ? SofRules.PushSpeedFactor : 1f)) : 0f;

            return team.Exposure + Math.Max(0f, rate) * eta + CommitMargin <= CommitCeiling;
        }

        private static SofWatchPlan Verb(SofTeam team, TeamVerb verb, WatchCode code, int exposure) =>
            new SofWatchPlan(SofWatchAction.Order, SofWatchWhy.None, team.Slot, MissionKind.None, 0, verb, 0f, 0f, code, team.Slot, exposure);

        private static SofWatchPlan Exfil(SofTeam team, WatchCode code, int b) => Verb(team, TeamVerb.Exfil, code, b);

        private float BaseDistance(SofDesk desk, SofTeam team)
        {
            float best = desk.Camps.NearestStanding(team.X, team.Z, out _, out _);
            for (int i = 0; i < desk.Held.Count; i++) best = Math.Min(best, SofRules.Distance(team.X, team.Z, desk.Held[i].X, desk.Held[i].Z));
            return float.IsInfinity(best) ? SofRules.Distance(team.X, team.Z, team.HomeX, team.HomeZ) : best;
        }

        private SofWatchPlan Execute(SofDesk desk, in SofWatchPlan plan, WatchPacer pacer, bool aiFaction, float now)
        {
            SofResult r;
            switch (plan.Action)
            {
                case SofWatchAction.Raise: r = desk.Raise(Me); break;
                case SofWatchAction.Sweep: r = desk.Sweep(Me); break;
                case SofWatchAction.Mission: r = desk.Send(Me, plan.Slot, plan.Mission, plan.Mission == MissionKind.Recon ? 0 : plan.TargetId, plan.X, plan.Z); break;
                default: r = desk.Order(Me, plan.Slot, plan.Verb); break;
            }
            if (!r.Ok)
            {
                Failures++;
                if (plan.Action == SofWatchAction.Mission) Back(plan.TargetId, now + FailBackoffSeconds);
                Defer(now, 5f);
                return new SofWatchPlan(SofWatchAction.None, SofWatchWhy.Failed, plan.Slot, plan.Mission, plan.TargetId, plan.Verb, plan.X, plan.Z, plan.Code, plan.A, plan.B, r.Outcome);
            }
            pacer.NoteAct(WatchDomain.Sof, aiFaction, now);
            switch (plan.Action)
            {
                case SofWatchAction.Raise: Raises++; break;
                case SofWatchAction.Sweep: Sweeps++; break;
                case SofWatchAction.Mission:
                    Missions++;
                    Back(plan.TargetId, now + TargetBackoffSeconds);
                    if (plan.Mission == MissionKind.Sabotage) sabotageAt = now;
                    if (plan.Mission == MissionKind.Recon) NoteRecon(plan.X, plan.Z, now);
                    break;
                default: Orders++; break;
            }
            return new SofWatchPlan(plan.Action, SofWatchWhy.None, plan.Slot, plan.Mission, plan.TargetId, plan.Verb, plan.X, plan.Z, plan.Code, plan.A, plan.B, r.Outcome);
        }

        private bool Backed(int id) => backoff.TryGetValue(id, out float until) && until > clock;

        private void Back(int id, float until)
        {
            if (id <= 0 || (!backoff.ContainsKey(id) && backoff.Count >= MaxBackoffs)) return;
            backoff[id] = until;
        }

        private void NoteRecon(float x, float z, float now)
        {
            reconX[reconHead] = x; reconZ[reconHead] = z; reconAt[reconHead] = now;
            reconHead = (reconHead + 1) % MaxRecon;
            if (reconCount < MaxRecon) reconCount++;
        }

        private bool ReconRecent(float x, float z, float now)
        {
            for (int i = 0; i < reconCount; i++)
                if (now - reconAt[i] < ReconRepeatSeconds && SofRules.Distance(x, z, reconX[i], reconZ[i]) < ReconSpacingMeters) return true;
            return false;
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
