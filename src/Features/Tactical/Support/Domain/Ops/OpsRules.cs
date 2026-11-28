namespace BoscaliSummer.Features.Support.Domain.Ops
{
    internal enum OpDomain : byte { Cyber = 0, Sof = 1 }

    internal enum OpKind : byte { None = 0, Asat = 1, ZeroDay = 2, Fob = 3 }

    internal enum OpState : byte { Idle = 0, Funding = 1, NeedsFunding = 2, Execute = 3, Done = 4, Broken = 5 }

    internal enum OpPingPhase : byte { Half = 0, Execute = 1, Launch = 2, Loss = 3 }

    internal static class OpsRules
    {
        public const int MaxPings = 6;
        public const float CountdownSeconds = 60f, AsatFlightSeconds = 60f;
        public const float ZeroDaySeconds = 180f, ZeroDayHalvedSeconds = 90f, EwHalveMetres = 18000f, FobSeconds = 1200f;
        public const float LossPingSeconds = 45f;

        public static OpDomain DomainOf(OpKind kind) => kind == OpKind.Fob ? OpDomain.Sof : OpDomain.Cyber;

        public static float ZeroDayEffectSeconds(bool truckNear) => truckNear ? ZeroDayHalvedSeconds : ZeroDaySeconds;
    }
}
