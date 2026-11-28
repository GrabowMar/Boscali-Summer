using System;
using System.Collections.Generic;
namespace BoscaliSummer.Features.Support.Runtime
{
    internal enum SupportActionId : byte
    {
        Recon = 4,
        Fortify = 5,
        Artillery = 6,
        Emp = 7,
        FlareMissile = 9,

        HackPing = 10,

        HackTrack = 11,

        HackBlackout = 12,

        HackGhost = 13,

        HackSpoof = 14,
        ElintSweep = 15,

        CapReveal = 16,

        CapJammer = 17,

        CapSabotage = 18,

        SpecSpot = 19,

        SpecSuppress = 20,

        HackScan = 21,

        HackHijack = 22,

        HackOverload = 23,

        MtiSweep = 24,

        SpecSkywatch = 25,

        SpecEavesdrop = 26,

        SpecHunt = 27,
        JtacMark = 28,
        JtacUnlase = 29,
        Prsm = 30,
        Cruise = 31,

        SatCamera = 32,

        CyberJamRadar = 33,
        CyberSamNetDown = 34,
        CyberSpoofIff = 35,
        CyberBirdJam = 36,
        CyberBlackout = 37,

        SofCover = 38,
        SofLase = 39,

        ReconTeam = 40,
        SabotageStrike = 41,
        RadarBlind = 42,
        SamNetDown = 43,

        Overwatch = 44,
        Starfall = 45,
        Siphon = 46,
        DirectAction = 47,

        OrbitalIntel = 48
    }

    internal enum SupportResult : byte
    {
        None = 0,
        Accepted = 1,
        Disabled = 2,
        NotUnlocked = 3,
        InvalidTarget = 4,
        InsufficientAllocation = 5,
        NoStock = 6,
        Cooldown = 7,
        Busy = 8,
        Duplicate = 9,
        CapabilityUnavailable = 10,
        SpawnFailed = 11,
        RateLimited = 12,
        NotAirborne = 13,
        OutOfRange = 14,

        OutOfCoverage = 15,

        NotBuilt = 16,

        NoEwAsset = 17,

        WrongPosture = 18,

        PlatformExpended = 19,

        PlatformLowPower = 20,

        PlatformRecharging = 21,

        ModuleNotFitted = 22,

        ModuleOffline = 23,

        NoPlatform = 24,

        PlatformBrownout = 25,

        NoFuel = 26,

        LaunchInFlight = 27,

        OverMass = 28,

        CellBlocked = 29,

        CopyLimit = 30,

        WouldStrand = 31,

        PlatformExists = 32,

        TeamDenied = 33,

        NeedsCyberCommand = 34,

        NetworkFull = 35,

        CommandCompromised = 36,

        LowIntel = 37,

        NoFieldPost = 38,

        TeamCoolingDown = 39,

        InsufficientOpsReserve = 40,

        PlatformWrongFocus = 41,

        PlatformRetasking = 42,

        NeedsTargetSolution = 43,

        PlatformOutOfReach = 44,

        CapacityFull = 63,

        PlatformWorkRefused = 48,

        NoMarkTarget = 45,

        StaleIntel = 46,

        WindowClosed = 47,

        CyberRefused = 64,

        BreachRefused = 96,

        SpecOpsRefused = 128,
        UplinkDown = 129,
        BirdNotReady = 130,

        FriendlyNear = 131,

        OpticalNight = 132,

        SkyUnknown = 133,

        NoCamp = 134,

        NoAnchor = 135,

        NoMovers = 137,

        NothingToSiphon = 138,

        NoReadyTeam = 139,

        NoHighValue = 140
    }

    internal sealed class SupportRequestLedger
    {
        private sealed class PlayerState
        {
            public readonly Dictionary<byte, float> LastAccepted = new Dictionary<byte, float>();
            public readonly Queue<int> AcceptedOrder = new Queue<int>();
            public readonly HashSet<int> Accepted = new HashSet<int>();
            public readonly Queue<float> Attempts = new Queue<float>();
        }

        private readonly Dictionary<ulong, PlayerState> players = new Dictionary<ulong, PlayerState>();
        private readonly int historyLimit;

        public SupportRequestLedger(int historyLimit = 32) =>
            this.historyLimit = Math.Max(4, historyLimit);

        public bool WasAccepted(ulong playerId, int requestId) => Get(playerId).Accepted.Contains(requestId);

        public bool IsRateLimited(ulong playerId, float now, int maximum, float window)
        {
            PlayerState state = Get(playerId);
            while (state.Attempts.Count > 0 && now - state.Attempts.Peek() >= window)
                state.Attempts.Dequeue();
            if (state.Attempts.Count >= maximum) return true;
            state.Attempts.Enqueue(now);
            return false;
        }

        public bool IsCoolingDown(ulong playerId, byte action, float now, float cooldown) =>
            CooldownRemaining(playerId, action, now, cooldown) > 0f;

        public float CooldownRemaining(ulong playerId, byte action, float now, float cooldown)
        {
            PlayerState state = Get(playerId);
            if (!state.LastAccepted.TryGetValue(action, out float last)) return 0f;
            float remaining = cooldown - (now - last);
            return remaining > 0f ? remaining : 0f;
        }

        public void StartCooldown(ulong playerId, byte action, float now) => Get(playerId).LastAccepted[action] = now;

        public void Accept(ulong playerId, int requestId, byte action, float now, bool startCooldown = true)
        {
            PlayerState state = Get(playerId);
            if (startCooldown) state.LastAccepted[action] = now;
            if (!state.Accepted.Add(requestId)) return;
            state.AcceptedOrder.Enqueue(requestId);
            while (state.AcceptedOrder.Count > historyLimit)
                state.Accepted.Remove(state.AcceptedOrder.Dequeue());
        }

        public void Clear() => players.Clear();

        private PlayerState Get(ulong id)
        {
            if (!players.TryGetValue(id, out PlayerState state))
            {
                state = new PlayerState();
                players.Add(id, state);
            }
            return state;
        }
    }
}
