using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Features.TheaterOps.Domain
{
    internal struct PhaseInput
    {
        internal bool HaveReport, Steering;
        internal int Groups, Rally, Line, Assault, Contact, Withdraw;
        internal float NearestToFixMeters;
    }

    internal static class OpPhaseRules
    {
        internal const float HoldingRadius = 2500f;

        internal static TheaterPhase Derive(TheaterOpKind kind, in PhaseInput r, out TheaterPhaseNote note)
        {
            note = TheaterPhaseNote.None;
            if (!r.HaveReport) return TheaterPhase.Awaiting;
            if (!r.Steering) { note = TheaterPhaseNote.NoSteering; return TheaterPhase.Awaiting; }
            if (r.Groups == 0) { note = TheaterPhaseNote.NoForces; return TheaterPhase.Awaiting; }
            if (r.Withdraw == r.Groups) return TheaterPhase.Withdrawing;
            if (r.Contact > 0) return TheaterPhase.InContact;
            switch (kind)
            {
                case TheaterOpKind.Defend:
                    return r.Rally + r.Line > 0 && r.NearestToFixMeters >= 0f && r.NearestToFixMeters <= HoldingRadius
                        ? TheaterPhase.Holding : TheaterPhase.Forming;
                case TheaterOpKind.Recon:
                    return r.Line + r.Assault > 0 ? TheaterPhase.Scouting : TheaterPhase.Forming;
                default:
                    return r.Assault > 0 ? TheaterPhase.Advancing : TheaterPhase.Forming;
            }
        }

        internal static float Progress(TheaterOpKind kind, FrontSource source, bool hasHold, float holdNow, float initial, float clearSeconds, bool observed)
        {
            switch (kind)
            {
                case TheaterOpKind.Assault:
                {
                    if (source != FrontSource.Sector || !hasHold || float.IsNaN(holdNow) || float.IsNaN(initial)) return -1f;
                    float span = OutcomeRules.GainHold - initial;
                    return span > 0.0001f ? Math.Clamp((holdNow - initial) / span, 0f, 1f) : -1f;
                }
                case TheaterOpKind.Defend:
                    return float.IsNaN(clearSeconds) || float.IsInfinity(clearSeconds) ? -1f : Math.Clamp(clearSeconds / OutcomeRules.ClearSeconds, 0f, 1f);
                case TheaterOpKind.Recon:
                    return observed ? 1f : 0f;
                default:
                    return -1f;
            }
        }
    }
}
