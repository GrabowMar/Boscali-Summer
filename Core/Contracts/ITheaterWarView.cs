using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.Contracts
{
    internal enum TheaterWarPosture : byte { Cautious = 0, Steady = 1, Bold = 2 }
    internal enum TheaterOpKind : byte { Assault = 0, Defend = 1, Recon = 2 }
    internal enum TheaterPhase : byte { Awaiting = 0, Forming = 1, Advancing = 2, InContact = 3, Holding = 4, Scouting = 5, Withdrawing = 6 }
    internal enum TheaterPhaseNote : byte { None = 0, NoSteering = 1, NoForces = 2 }
    internal enum TheaterFrontStatus : byte { Unconfirmed = 0, Holding = 1, UnderPressure = 2, InContact = 3 }
    internal enum TheaterCarrier : byte { None = 0, Ground = 1, AirNaval = 2 }
    internal enum TheaterRisk : byte { Unknown = 0, Moderate = 1, High = 2 }
    internal enum TheaterOutcome : byte { None = 0, Secured = 1, Repulsed = 2, Stalled = 3, CalledOff = 4, Redirected = 5 }
    internal enum TheaterWhy : byte
    {
        None = 0, ObjectiveCaptured = 1, FrontAdvanced = 2, HeldClear = 3, Observed = 4, ForcesLost = 5,
        FrontPushedBack = 6, ObjectiveLost = 7, NoForces = 8, TimeLimit = 9, BaseLost = 10, FrontVanished = 11,
    }
    internal enum TheaterThreatWhy : byte
    { None = 0, Nominal = 1, AirContact = 2, AirOutnumbered = 3, GroundContact = 4, BaseContested = 5, BasesContested = 6 }
    internal enum TheaterEmptyReason : byte
    {
        None = 0, StaffOff = 1, HostLacksModule = 2, NoFaction = 3, WaitingForHost = 4, FirstReview = 5, NoFronts = 6,
        NoGroundWar = 7, NoFriendlyGroundNearFront = 8, FrontsQuiet = 9, PostureTooCautious = 10, CalledOff = 11,
        StaffFault = 12, OperationLive = 13, TacticsOff = 14, RtsOwnsOrders = 15, NoTerritoryField = 16,
    }
    internal enum TheaterViewState : byte { Live = 0, WaitingForHost = 1, HostLacksModule = 2, StaffOff = 3, NoFaction = 4, Stale = 5 }

    internal static class TheaterDrawLimits
    {
        public const float MinimumMetres = 1500f, MaximumMetres = 30000f, SnapMetres = 8000f;
    }

    internal enum TheaterCommandCode : byte
    {
        None = 0, Accepted = 1, StaleChoice = 2, Locked = 3, RateLimited = 4, Invalid = 5, NoOperation = 6,
        SessionChanged = 7, Unconfirmed = 8, NotAllowed = 9,
    }
    [Flags]
    internal enum TheaterCaps : ushort
    {
        None = 0,
        StaffRunning = 1,
        GroundSteering = 2,
        GroundCarriers = 4,
        GroundWar = 8,
        ConvoyGroups = 16,
        HumanPilot = 32,
        TerritoryField = 64,
        Objectives = 128,
        Intel = 256,
    }

    internal enum GroundStage : byte { None = 0, Rally = 1, Line = 2, Assault = 3, Contact = 4, Withdraw = 5 }

    internal enum GroundReason : byte
    {
        Ready = 0, TacticsOff = 1, RtsOwnsOrders = 2, Unsupported = 3, NotHost = 4, NoVehicles = 5, NoFront = 6, Pending = 7,
        Unknown = 255,
    }

    internal enum WaveState : byte { Off = 0, Earning = 1, Blocked = 2 }

    internal enum WaveBlock : byte
    { None = 0, SwitchedOff = 1, NoSorties = 2, MissionForbids = 3, NoOperation = 4, NoDepot = 5, NoGroup = 6, Cooling = 7, PoolShort = 8 }

    internal static class ContactWindow { public const float FreshSeconds = 30f; }

    internal static class PostureRule
    {
        public const float CautiousRatio = 1.25f, SteadyRatio = 1.0f, BoldRatio = 0.75f;
        public static float Ratio(TheaterWarPosture posture) =>
            posture == TheaterWarPosture.Cautious ? CautiousRatio : posture == TheaterWarPosture.Bold ? BoldRatio : SteadyRatio;
    }

    internal sealed class TheaterFrontView
    {
        public string Key = "", Name = "";
        public float X, Z, Pressure, Trend;
        public float ObservedAgeSeconds = -1f;
        public TheaterFrontStatus Status;
        public bool Observed, Objective, Held;
        public byte NearFriendly = 255, NearHostile = 255, Carriers = 255;
    }

    internal sealed class TheaterProposalView
    {
        public int Id, Revision;
        public TheaterOpKind Kind;
        public string Name = "", TargetKey = "";
        public float X, Z, Radius, Pressure;
        public TheaterRisk Risk;
        public TheaterCarrier Carrier;
        public byte FriendlyGround = 255, FriendlyOther = 255, HostileTracked = 255;
        public bool Recommended;
    }

    internal sealed class TheaterForceMark { public float X, Z; public byte Stage, Alive; }

    internal sealed class TheaterForcesView
    {
        public byte Groups = 255, Vehicles = 255, Formed = 255, Rally = 255, Line = 255, Assault = 255, Contact = 255, Withdraw = 255,
            Moving = 255, Steered = 255, OnSlot = 255, Stalled = 255;
        public ushort EtaSeconds = 65535;
        public float NearestToFixMeters = -1f;
        public TheaterForceMark[] Marks = Array.Empty<TheaterForceMark>();
    }

    internal sealed class TheaterOperationView
    {
        public int Id, Revision;
        public TheaterOpKind Kind;
        public string TargetKey = "", Name = "";
        public float X, Z, OriginX, OriginZ, Radius;
        public TheaterPhase Phase;
        public TheaterPhaseNote PhaseNote;
        public float ElapsedSeconds, LimitSeconds;
        public float Progress = -1f;
        public TheaterForcesView Forces = new TheaterForcesView();
        public string PickedBy = "";
        public ulong PickedById;
        public bool PickedByStaff;
        public float LockSeconds;
    }

    internal sealed class TheaterResultView
    {
        public int OperationId;
        public TheaterOpKind Kind;
        public string Name = "";
        public TheaterOutcome Outcome;
        public TheaterWhy Why;
        public float AgeSeconds;
        public int Funds, Morale;
    }

    internal sealed class TheaterCommandResult { public TheaterCommandCode Code; public string Detail = ""; public float LockSeconds, SecondsAgo; }

    internal struct TheaterCensus
    {
        public bool Known;
        public short AirFriendly, AirParked, AirHostileTracked, GroundFriendly, GroundHostileTracked, ShipsFriendly, ShipsHostileTracked;
        public short BasesFriendly, BasesHostile, BasesNeutral, BasesContested, Radars;
        public short SectorsFriendly, SectorsHostile, SectorsContested, SectorsNeutral;
        public short SortieCap, SortieSead, SortieCas, SortieStrike, SortieTransit;
        public float FrontMetres;
        public byte Threat;
        public TheaterThreatWhy ThreatWhy;

        public static TheaterCensus Unmeasured => new TheaterCensus
        {
            Known = false,
            AirFriendly = -1, AirParked = -1, AirHostileTracked = -1, GroundFriendly = -1, GroundHostileTracked = -1,
            ShipsFriendly = -1, ShipsHostileTracked = -1,
            BasesFriendly = -1, BasesHostile = -1, BasesNeutral = -1, BasesContested = -1, Radars = -1,
            SectorsFriendly = -1, SectorsHostile = -1, SectorsContested = -1, SectorsNeutral = -1,
            SortieCap = -1, SortieSead = -1, SortieCas = -1, SortieStrike = -1, SortieTransit = -1,
            FrontMetres = -1f, Threat = 0, ThreatWhy = TheaterThreatWhy.None,
        };
    }

    internal sealed class TheaterWaveView
    {
        public WaveState State { get; }
        public WaveBlock Block { get; }
        public int Credits { get; }
        public int CreditsPerWave { get; }
        public string Group { get; }
        public int Cost { get; }
        public int Pool { get; }
        public int CooldownSeconds { get; }
        public int Bought { get; }
        public float LastBoughtAgo { get; }
        public bool DepotKnown { get; }
        public float DepotX { get; }
        public float DepotZ { get; }

        public TheaterWaveView(WaveState state, WaveBlock block, int credits, int creditsPerWave, string group, int cost,
            int pool, int cooldownSeconds, int bought, float lastBoughtAgo, bool depotKnown, float depotX, float depotZ)
        {
            State = state; Block = block; Credits = credits; CreditsPerWave = creditsPerWave; Group = group ?? string.Empty;
            Cost = cost; Pool = pool; CooldownSeconds = cooldownSeconds; Bought = bought; LastBoughtAgo = lastBoughtAgo;
            DepotKnown = depotKnown; DepotX = depotX; DepotZ = depotZ;
        }
    }

    internal sealed class TheaterOutcomeView
    {
        public int Seq { get; }
        public string Title { get; }
        public string Pilot { get; }
        public float X { get; }
        public float Z { get; }
        public bool Counted { get; }
        public bool ByWing { get; }
        public int Credits { get; }

        public TheaterOutcomeView(int seq, string title, string pilot, float x, float z, bool counted, bool byWing, int credits)
        {
            Seq = seq; Title = title ?? string.Empty; Pilot = pilot ?? string.Empty; X = x; Z = z;
            Counted = counted; ByWing = byWing; Credits = credits;
        }
    }

    internal sealed class TheaterWarSnapshot
    {
        public string Faction = "";
        public TheaterWarPosture Posture;
        public TheaterCaps Caps;
        public TheaterEmptyReason Reason;
        public float ReasonSeconds;
        public float SensedAgeSeconds;
        public float StaffPickSeconds = -1f;
        public GroundReason GroundReason = GroundReason.Unknown;
        public TheaterFrontView[] Fronts = Array.Empty<TheaterFrontView>();
        public TheaterProposalView[] Proposals = Array.Empty<TheaterProposalView>();
        public TheaterOperationView Operation;
        public TheaterWaveView Wave;
        public TheaterResultView LastResult;
        public TheaterOutcomeView LastOutcome;
        public TheaterCensus Census = TheaterCensus.Unmeasured;
        public string[] Log = Array.Empty<string>();
    }

    internal interface ITheaterWarView
    {
        bool Available { get; }
        TheaterViewState State { get; }
        TheaterWarSnapshot Snapshot { get; }
        bool HasSnapshot { get; }
        float SnapshotAgeSeconds { get; }
        float SecondsSincePublished { get; }
        bool IsFresh { get; }
        bool CommandPending { get; }
        TheaterCommandResult LastCommand { get; }
        bool CanCommand { get; }
        IReadOnlyList<TheaterProposalView> Proposals { get; }
        TheaterOperationView ActiveOperation { get; }
        void Refresh();
        bool RequestPick(int proposalId, int revision);
        bool RequestCancel(int operationId, int revision);
        bool RequestPosture(TheaterWarPosture posture);
    }
}
