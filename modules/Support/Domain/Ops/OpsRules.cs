namespace BoscaliSummer.Modules.Support.Domain.Ops
{
    /// <summary>The two domains that run OPERATIONS. Wire value (1 bit); never renumber.</summary>
    internal enum OpDomain : byte { Cyber = 0, Sof = 1 }

    /// <summary>The three operations (core 7a, CYBER/SOF spec 3). Wire value (2 bits); never renumber.</summary>
    internal enum OpKind : byte { None = 0, Asat = 1, ZeroDay = 2, Fob = 3 }

    /// <summary>Operation lifecycle. Wire value (3 bits). BROKEN is a state with a bar at 50 % that FUND resumes.</summary>
    internal enum OpState : byte { Idle = 0, Funding = 1, NeedsFunding = 2, Execute = 3, Done = 4, Broken = 5 }

    /// <summary>What an enemy is told. Half = the bar passed 50 %, Execute = the countdown started, Launch = an ASAT left the rail, Loss = a satellite died.</summary>
    internal enum OpPingPhase : byte { Half = 0, Execute = 1, Launch = 2, Loss = 3 }

    /// <summary>Spec 3 + core 7a numbers in one place. Everything is mission seconds and whole CR.</summary>
    internal static class OpsRules
    {
        public const int MaxPings = 6;
        public const float CountdownSeconds = 60f, AsatFlightSeconds = 60f;
        public const float ZeroDaySeconds = 180f, ZeroDayHalvedSeconds = 90f, EwHalveMetres = 18000f, FobSeconds = 1200f;
        public const float LossPingSeconds = 45f;

        public static OpDomain DomainOf(OpKind kind) => kind == OpKind.Fob ? OpDomain.Sof : OpDomain.Cyber;

        /// <summary>Seconds a SAM NET FAIL lasts: 3 minutes, halved when an enemy EW truck stands within 18 km of the cluster.</summary>
        public static float ZeroDayEffectSeconds(bool truckNear) => truckNear ? ZeroDayHalvedSeconds : ZeroDaySeconds;

    }
}
