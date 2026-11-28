using BoscaliSummer.Features.Support.Domain.Cyber;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Domain.Fronts
{
    internal readonly struct DirectorBias
    {
        public const float FocusMeters = 15000f, FocusBoost = 1.5f;

        public readonly FrontDirective Directive;
        public readonly bool HasFocus;
        public readonly float FocusX, FocusZ;

        public DirectorBias(FrontDirective directive, bool hasFocus, float focusX, float focusZ)
        { Directive = directive; HasFocus = hasFocus && float.IsFinite(focusX) && float.IsFinite(focusZ); FocusX = focusX; FocusZ = focusZ; }

        public static DirectorBias Neutral(Front front) => new DirectorBias(FrontRules.DefaultDirective(front), false, 0f, 0f);

        public bool Near(float x, float z)
        {
            if (!HasFocus) return false;
            float dx = x - FocusX, dz = z - FocusZ;
            return dx * dx + dz * dz <= FocusMeters * FocusMeters;
        }

        public float Focus(float x, float z) => Near(x, z) ? FocusBoost : 1f;

        public float NoContactScale => Directive == FrontDirective.Strike ? 1.5f : Directive == FrontDirective.Defend ? 2f : 1f;

        public int MaxPosts => Directive == FrontDirective.Strike ? 3 : Directive == FrontDirective.Defend ? 1 : 2;

        public float RodWindowScale => Directive == FrontDirective.Strike ? 2f : 1f;

        public float HighValue(WatchKind kind) => Directive == FrontDirective.Strike && kind != WatchKind.Other ? 1.25f : 1f;

        public float RestScale => Directive == FrontDirective.Defend ? 2f : Directive == FrontDirective.Attack ? 0.5f : 1f;

        public int MaxHeld => Directive == FrontDirective.Defend ? 1 : 2;

        public int NodePriority(NodeKind kind)
        {
            if (Directive == FrontDirective.Defend)
            {
                switch (kind)
                {
                    case NodeKind.Uplink: return 5;
                    case NodeKind.Relay: return 4;
                    case NodeKind.DataCenter: return 3;
                    case NodeKind.Radar: return 2;
                    default: return 1;
                }
            }
            switch (kind)
            {
                case NodeKind.SamC2: return 5;
                case NodeKind.Radar: return 4;
                case NodeKind.Uplink: return 3;
                case NodeKind.Relay: return 2;
                default: return 1;
            }
        }

        public float MinSabotageOdds => Directive == FrontDirective.Sabotage ? 45f : Directive == FrontDirective.Hold ? 65f : 55f;

        public float SabotageCooldownScale => Directive == FrontDirective.Sabotage ? 0.5f : Directive == FrontDirective.Hold ? 1.5f : 1f;

        public float NearFrontScale => Directive == FrontDirective.Hold ? 0.5f : 1f;

        public bool AllowRecon => Directive != FrontDirective.Sabotage;

        public int OddsBonus(float x, float z) => Near(x, z) ? 10 : 0;
    }

    internal readonly struct CounterPressure
    {
        public readonly float SofExposure, SpaceCooldown, CyberTrace;
        public CounterPressure(float sofExposure, float spaceCooldown, float cyberTrace) { SofExposure = sofExposure; SpaceCooldown = spaceCooldown; CyberTrace = cyberTrace; }
        public static readonly CounterPressure None = new CounterPressure(1f, 1f, 1f);
    }

    internal static class FrontCounters
    {
        public const float SofExposureFactor = 1.5f, SpaceCooldownFactor = 1.5f, CyberTraceFactor = 1.3f;

        public static CounterPressure Against(bool enemySpaceLeads, bool enemyCyberLeads, bool enemySofLeads) =>
            new CounterPressure(enemySpaceLeads ? SofExposureFactor : 1f, enemyCyberLeads ? SpaceCooldownFactor : 1f, enemySofLeads ? CyberTraceFactor : 1f);
    }

    internal static class FrontAi
    {
        public static bool Doctrine(Front front, in FrontWorld w, in QueuedCounts q, bool samKnown, bool asatReady, out ProgrammeId id)
        {
            id = front == Front.Space ? ProgrammeId.Asat : front == Front.Cyber ? ProgrammeId.ZeroDay : ProgrammeId.Fob;
            return front == Front.Space ? asatReady : front == Front.Cyber ? samKnown : w.HasHeldBuilding && !w.FobUp && q.Fobs == 0;
        }
    }
}
