using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Features.TheaterOps.Domain
{
    internal enum FrontSource : byte { Sector = 0, Objective = 1, Base = 2 }

    internal struct Sustained
    {
        internal float Since;
        internal bool Running;

        internal float Update(bool condition, float now)
        {
            if (float.IsNaN(now) || float.IsInfinity(now)) return 0f;
            if (!condition) { Reset(); return 0f; }
            if (!Running) { Running = true; Since = now; }
            return now > Since ? now - Since : 0f;
        }

        internal void Reset() { Running = false; Since = -1f; }
    }

    internal struct OutcomeInput
    {
        internal TheaterOpKind Kind; internal FrontSource Source;

        internal bool Found, Live, Steering, HaveReport, HasHold, CarrierBased, Held, Observed;
        internal bool ObjectiveSecured, ObjectiveClosed, LostDefense;

        internal float Elapsed, HoldAtOrigin, InitialHold, GainSeconds, LossSeconds, ClearSeconds, NoForcesSeconds, NotLiveSeconds;
        internal int NearFriendly, HostileNear, ReachFriendlyGround, ReachFriendly, InitialGround, Groups;
    }

    internal readonly struct OpEnd { internal readonly TheaterOutcome Outcome; internal readonly TheaterWhy Why; internal OpEnd(TheaterOutcome o, TheaterWhy w) { Outcome = o; Why = w; } }

    internal static class OutcomeRules
    {
        internal const float GainHold = 0.35f, GainDelta = 0.25f, LossDelta = 0.35f, SustainSeconds = 20f, ClearSeconds = 30f,
            NoForcesSeconds = 120f, MinimumElapsedSeconds = 45f, LiveFrontGraceSeconds = 60f;

        internal static bool GainHolds(bool hasHold, float hold, float initial) => hasHold && hold >= GainHold && hold - initial >= GainDelta;

        internal static bool LossHolds(bool hasHold, float hold, float initial) => hasHold && hold <= initial - LossDelta;

        internal static OpEnd Evaluate(in OutcomeInput i)
        {
            bool assault = i.Kind == TheaterOpKind.Assault, defend = i.Kind == TheaterOpKind.Defend, recon = i.Kind == TheaterOpKind.Recon;

            if (i.Source == FrontSource.Objective)
            {
                if (i.ObjectiveSecured) return new OpEnd(TheaterOutcome.Secured, TheaterWhy.ObjectiveCaptured);
                if (i.ObjectiveClosed) return new OpEnd(TheaterOutcome.Repulsed, TheaterWhy.ObjectiveLost);
            }

            if (defend && i.LostDefense)
                return new OpEnd(TheaterOutcome.Repulsed, i.Source == FrontSource.Base ? TheaterWhy.BaseLost
                    : i.Source == FrontSource.Objective ? TheaterWhy.ObjectiveLost : TheaterWhy.FrontPushedBack);

            if (i.Found && i.Live)
            {
                bool late = i.Elapsed > MinimumElapsedSeconds;
                if (defend)
                {
                    bool presence = i.Source == FrontSource.Base || i.NearFriendly > 0;
                    if (i.Held && presence && i.HostileNear == 0 && i.ClearSeconds >= ClearSeconds && late)
                        return new OpEnd(TheaterOutcome.Secured, TheaterWhy.HeldClear);
                }
                else if (recon)
                {
                    if (i.Observed && late) return new OpEnd(TheaterOutcome.Secured, TheaterWhy.Observed);
                }
                else if (assault && i.Source == FrontSource.Sector && i.HasHold)
                {
                    if (i.GainSeconds >= SustainSeconds) return new OpEnd(TheaterOutcome.Secured, TheaterWhy.FrontAdvanced);
                    if (i.LossSeconds >= SustainSeconds) return new OpEnd(TheaterOutcome.Repulsed, TheaterWhy.FrontPushedBack);
                }

                if (late)
                {
                    if ((assault || recon) && i.InitialGround > 0 && i.ReachFriendlyGround == 0)
                        return new OpEnd(TheaterOutcome.Repulsed, TheaterWhy.ForcesLost);
                    if (defend && i.Source != FrontSource.Base && i.ReachFriendly == 0)
                        return new OpEnd(TheaterOutcome.Repulsed, TheaterWhy.ForcesLost);
                }
            }

            if (i.HaveReport && i.Steering && i.CarrierBased && i.Groups == 0 && i.NoForcesSeconds >= NoForcesSeconds)
                return new OpEnd(TheaterOutcome.Stalled, TheaterWhy.NoForces);

            if (i.NotLiveSeconds >= LiveFrontGraceSeconds)
                return assault && i.Source == FrontSource.Sector && GainHolds(i.HasHold, i.HoldAtOrigin, i.InitialHold)
                    ? new OpEnd(TheaterOutcome.Secured, TheaterWhy.FrontAdvanced)
                    : new OpEnd(TheaterOutcome.Stalled, TheaterWhy.FrontVanished);

            if (i.Elapsed >= LivingWarRules.OperationLimitSeconds) return new OpEnd(TheaterOutcome.Stalled, TheaterWhy.TimeLimit);

            return default;
        }
    }

    internal readonly struct Reward { internal readonly int Funds, Morale; internal Reward(int funds, int morale) { Funds = funds; Morale = morale; } }

    internal static class OutcomeRewards
    {
        internal static Reward For(TheaterOpKind kind, TheaterOutcome outcome, bool hasHuman)
        {
            if (outcome != TheaterOutcome.Secured || !hasHuman) return default;
            switch (kind)
            {
                case TheaterOpKind.Assault: return new Reward(150, 4);
                case TheaterOpKind.Defend: return new Reward(100, 3);
                case TheaterOpKind.Recon: return new Reward(40, 1);
                default: return default;
            }
        }
    }
}
