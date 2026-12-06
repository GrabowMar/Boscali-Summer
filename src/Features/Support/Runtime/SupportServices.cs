using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Runtime;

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
    NoMarkTarget = 45,
    StaleIntel = 46,
    WindowClosed = 47,
    PlatformWorkRefused = 48,
    CapacityFull = 63,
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

internal readonly struct ActiveStrikeInfo
{
    public readonly int RequestId;
    public readonly SupportActionId ActionId;
    public readonly GlobalPosition Target;
    public readonly float Radius, ImpactTime, ExpiryTime, StartTime;

    public ActiveStrikeInfo(
        int requestId, SupportActionId actionId, GlobalPosition target,
        float radius, float impactTime, float expiryTime, float startTime)
    {
        RequestId = requestId;
        ActionId = actionId;
        Target = target;
        Radius = radius;
        ImpactTime = impactTime;
        ExpiryTime = expiryTime;
        StartTime = startTime;
    }

    public bool IsActive(float now) => now < ExpiryTime;
}

internal readonly struct StrikeWaypoint
{
    public readonly float X;
    public readonly float Z;

    public StrikeWaypoint(float x, float z) { X = x; Z = z; }
}

internal static class StrikeBallistics
{
    public const int MaxWaypoints = 8;
    public const int MaxLegs = 6;

    public static float TimeOfFlight(float distanceMeters, float topSpeed)
    {
        if (distanceMeters <= 0f || topSpeed <= 0f) return -1f;
        if (!float.IsFinite(distanceMeters) || !float.IsFinite(topSpeed)) return -1f;
        return distanceMeters / topSpeed;
    }

    public static float MultiLegTimeOfFlight(IReadOnlyList<StrikeWaypoint> points, float topSpeed)
    {
        if (points == null || points.Count < 2 || points.Count > MaxWaypoints) return -1f;
        if (topSpeed <= 0f || !float.IsFinite(topSpeed)) return -1f;
        float length = 0f;
        for (int i = 1; i < points.Count; i++)
        {
            float dx = points[i].X - points[i - 1].X;
            float dz = points[i].Z - points[i - 1].Z;
            length += (float)Math.Sqrt(dx * dx + dz * dz);
        }
        return TimeOfFlight(length, topSpeed);
    }

    public static bool LegRefusedBySeeker(float missileToWaypoint, float missileToTarget, float terminalRange)
    {
        if (terminalRange <= 0f || !float.IsFinite(terminalRange)) return true;
        float rim = terminalRange * 0.5f;
        return missileToWaypoint <= rim || missileToTarget <= rim;
    }
}

internal sealed class SupportMapGesture
{
    private int? completedFrame;
    private float pressX = float.NaN;
    private float pressY = float.NaN;

    public bool Armed => MapPicker.IsOwner(MapPicker.Support);

    public bool TryArm(string prompt)
    {
        if (!MapPicker.TryArm(MapPicker.Support, MapPicker.GestureRight, prompt)) return false;
        completedFrame = null;
        ClearPress();
        return true;
    }

    public void Complete(int frame) => completedFrame = frame;

    public void NotePointerDown(float screenX, float screenY)
    {
        pressX = screenX;
        pressY = screenY;
    }

    public bool ReleasedAsClick(float screenX, float screenY, float slopPixels)
    {
        if (float.IsNaN(pressX) || float.IsNaN(pressY)) return false;
        float dx = screenX - pressX;
        float dy = screenY - pressY;
        return dx * dx + dy * dy <= slopPixels * slopPixels;
    }

    public void Advance(int frame)
    {
        if (completedFrame.HasValue && completedFrame.Value != frame) Reset();
    }

    public void Reset()
    {
        completedFrame = null;
        ClearPress();
        MapPicker.Disarm(MapPicker.Support);
    }

    private void ClearPress()
    {
        pressX = float.NaN;
        pressY = float.NaN;
    }
}

internal sealed class MirrorFeed<T> where T : FactionStateData<T>, new()
{
    private readonly FactionMirror<T> mirror;
    private readonly SpaceCommandKind sync;
    private bool wanted;
    private float nextSync;

    public MirrorFeed(FactionMirror<T> mirror, SpaceCommandKind sync) { this.mirror = mirror; this.sync = sync; }

    public void Receive(T data)
    {
        if (data == null || data.Protocol != SupportNet.ProtocolVersion) return;
        mirror.Apply(data, SupportNet.ProtocolVersion, SupportManager.MissionNow(), SupportManager.LocalFactionWire());
    }

    public void Want(bool on)
    {
        if (on && !wanted) nextSync = 0f;
        wanted = on;
    }

    public void Update(SupportNet network)
    {
        if (!wanted || mirror.Known) return;
        float t = Time.unscaledTime;
        if (t < nextSync) return;
        nextSync = t + 2f;
        network.RequestSpace(new SpaceCommand(SupportNet.ProtocolVersion, sync, 0));
    }
}

internal static class SpaceSky
{
    private const float NativeDeckDepth = 600f;

    public static bool TrySample(GlobalPosition point, out WeatherViewSample sample)
    {
        if (WeatherState.TrySample(point.x, point.z, out sample) && Valid(sample)) return true;
        return TryNative(out sample);
    }

    public static bool TryNative(out WeatherViewSample sample)
    {
        sample = default;
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        if (level == null || float.IsNaN(level.conditions) || float.IsNaN(level.cloudHeight) || float.IsNaN(level.timeOfDay)) return false;
        sample = new WeatherViewSample(Mathf.Clamp01(level.conditions), level.cloudHeight, level.cloudHeight + NativeDeckDepth, 0f,
            WeatherViewSample.IsNightHour(level.timeOfDay));
        return true;
    }

    private static bool Valid(in WeatherViewSample s) =>
        !float.IsNaN(s.Cover) && !float.IsNaN(s.Rain01) && !float.IsInfinity(s.Cover) && !float.IsInfinity(s.Rain01);
}

internal sealed class SpaceActionTransaction
{
    private readonly SpaceService service;
    private readonly FactionHQ owner;
    private readonly SpaceState state;
    private readonly SpaceTaskReservation receipt;
    private readonly int scene;
    private readonly float seconds;
    private bool finished;

    public SpaceActionTransaction(SpaceService service, FactionHQ owner, SpaceState state,
        in SpaceTaskReservation receipt, float seconds)
    {
        this.service = service;
        this.owner = owner;
        this.state = state;
        this.receipt = receipt;
        this.seconds = seconds;
        scene = service.Generation;
    }

    public bool PhysicalLaunch { get; private set; }
    public bool CanLaunch => !finished && service.Generation == scene &&
        service.TryGetState(owner, out SpaceState current) && ReferenceEquals(current, state) &&
        state.CanCommit(receipt, SupportManager.MissionNow(), seconds);

    public bool ReportPhysicalLaunch()
    {
        if (!Commit()) return false;
        PhysicalLaunch = true;
        return true;
    }

    public bool Commit()
    {
        if (!CanLaunch || !state.Commit(receipt, SupportManager.MissionNow(), seconds)) return false;
        finished = true;
        return true;
    }

    public void Cancel()
    {
        if (finished) return;
        state.Cancel(receipt);
        finished = true;
    }
}

internal static class RodBlast
{
    private static readonly Collider[] hits = new Collider[512];
    private static readonly HashSet<IDamageable> damaged = new HashSet<IDamageable>();
    private static readonly HashSet<Rigidbody> pushed = new HashSet<Rigidbody>();
    private static readonly Dictionary<Unit, float> padBudget = new Dictionary<Unit, float>();

    public static void Apply(Vector3 point, PersistentID owner, float damageScale = 1f, float radiusScale = 1f)
    {
        if (!GameAccess.IsServer()) return;
        float blastRadius = SupportEffectPolicy.RodBlastRadius * radiusScale;

        UplinkSpawner pads = SpaceService.Active != null ? SpaceService.Active.Spawner : null;
        int count = Physics.OverlapSphereNonAlloc(point, blastRadius, hits);
        try
        {
            for (int i = 0; i < count; i++)
            {
                Collider hit = hits[i];
                if (hit == null) continue;
                var damageable = hit.GetComponentInParent<IDamageable>();
                Unit unit = damageable != null ? damageable.GetUnit() : null;
                if (unit != null && unit.disabled) continue;
                Rigidbody body = hit.attachedRigidbody;
                if (damageable == null && (body == null || body.isKinematic)) continue;

                Vector3 closest = hit is BoxCollider || hit is SphereCollider ||
                    hit is CapsuleCollider || (hit is MeshCollider mesh && mesh.convex)
                    ? hit.ClosestPoint(point) : hit.bounds.ClosestPoint(point);
                float distance = Vector3.Distance(closest, point);
                float damage = SupportEffectPolicy.RodDamage(distance, damageScale, radiusScale);
                if (damage <= 0f) continue;
                if (damageable != null && damaged.Add(damageable))
                {
                    if (unit != null && pads != null && pads.TryPadBaseline(unit, out float baseline))
                    {
                        if (!padBudget.TryGetValue(unit, out float left)) left = UplinkSpawner.RodDamageCap(unit, float.MaxValue, baseline, floor: damageScale < 1f);
                        damage = Mathf.Min(damage, left);
                        padBudget[unit] = left - damage;
                        if (damage <= 0f) continue;
                    }
                    if (unit is Building building)
                        building.RegisterRecentExplosion(point.ToGlobalPosition(), damage / 12000f * 25000f);
                    damageable.TakeDamage(damage, damage * 0.2f, 0.9f, 1000f, damage, owner);
                }
                if (body != null && !body.isKinematic && pushed.Add(body))
                    body.AddExplosionForce(Mathf.Min(150000f, damage * 12f), point,
                        blastRadius, 8f, ForceMode.Impulse);
            }
        }
        finally
        {
            Array.Clear(hits, 0, count);
            damaged.Clear();
            pushed.Clear();
            padBudget.Clear();
        }
    }
}

internal static class RodGuard
{
    public static readonly RodFlightEstimate Flight = new RodFlightEstimate();
    private static MissileDefinition estimateFor;

    public static void Track(MissileDefinition definition)
    {
        if (ReferenceEquals(estimateFor, definition)) return;
        estimateFor = definition;
        Flight.Reset();
    }

    public static void Reset()
    {
        estimateFor = null;
        Flight.Reset();
    }

    public static string Describe(MissileDefinition definition)
    {
        try
        {
            Missile prefab = definition != null && definition.unitPrefab != null ? definition.unitPrefab.GetComponent<Missile>() : null;
            if (prefab == null) return "no missile component";
            string top;
            try { top = prefab.GetTopSpeed(RodTiming.ReleaseAltitude, 0f).ToString("0"); }
            catch (Exception ex) { ModLog.WarnOnce("Support.RodEstimate.TopSpeed", ex); top = "?"; }
            return definition.jsonKey + " thrust " + prefab.GetThrust().ToString("0") + " N, burn " +
                prefab.GetTotalBurnTime().ToString("0.0") + " s, deltaV " + prefab.CalcDeltaV().ToString("0") + " m/s, topSpeed " + top + " m/s";
        }
        catch (Exception e) { return "unreadable (" + e.Message + ")"; }
    }

    public static float StandoffRadius() => SpaceStandoff.Radius(TheaterFrame.Resolve().magnitude);

    public static bool FriendlyNear(FactionHQ owner, GlobalPosition impact)
    {
        if (owner == null) return true;
        float radius = StandoffRadius();
        List<Player> players = owner.GetPlayers(false);
        for (int i = 0; i < players.Count; i++)
        {
            Aircraft aircraft = players[i] != null ? players[i].Aircraft : null;
            if (aircraft == null || aircraft.disabled) continue;
            GlobalPosition at = aircraft.transform.GlobalPosition();
            if (SpaceStandoff.Violates(impact.x, impact.z, radius, at.x, at.z)) return true;
        }
        return false;
    }

    public static int Warn(FactionHQ owner, string text)
    {
        MessageManager messages = NetworkSceneSingleton<MessageManager>.i;
        if (messages == null || owner == null) return 0;
        int told = 0;
        foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
        {
            if (hq == null || hq == owner || hq.GetPlayers(false).Count == 0) continue;
            try { messages.RpcHQMessage(hq, text); told++; }
            catch (Exception e) { Plugin.Logger?.LogWarning("[Support] Rod warning not delivered: " + e.Message); }
        }
        return told;
    }

    public static bool Tell(FactionHQ hq, string text)
    {
        MessageManager messages = NetworkSceneSingleton<MessageManager>.i;
        if (hq == null) return false;
        if (messages == null || hq.GetPlayers(false).Count == 0) return false;
        try { messages.RpcHQMessage(hq, text); return true; }
        catch (Exception e) { Plugin.Logger?.LogWarning("[Support] HQ message not delivered: " + e.Message); return false; }
    }

    public static string InboundText(float leadSeconds) =>
        "ORBITAL STRIKE INBOUND — IMPACT IN " + Mathf.Max(1, Mathf.FloorToInt(leadSeconds + 0.001f)) + " S";

    public const string CancelledText = "ORBITAL STRIKE CANCELLED";
}
