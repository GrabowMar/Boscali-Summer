using System;
using System.Collections;
using System.Collections.Generic;
using BepInEx.Configuration;
using BepInEx.Logging;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Ai.Chatter;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Support.Domain.Calls;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Presentation;
using BoscaliSummer.Features.Support.Visuals;

namespace BoscaliSummer.Features.Support.Runtime;

internal sealed partial class SupportManager : MonoBehaviour, ISceneService
{
    private const int MaximumStrikeJobs = 2;
    private const int RequestsPerSecond = 2;
    private const int MaximumContactReplies = 16;
    private const float ClickSlopPixels = 8f;
    private const float ReplyTimeout = CallRequestTracker.TimeoutSeconds;

    private readonly Dictionary<FactionHQ, int[]> strikeJobs = new Dictionary<FactionHQ, int[]>();
    private readonly int[] fallbackJobs = new int[2];
    private const int MaximumFactionPools = 8;

    private readonly SupportRequestLedger ledger = new SupportRequestLedger();
    private readonly SupportMapGesture mapGesture = new SupportMapGesture();
    private readonly Dictionary<int, int> contactReplies = new Dictionary<int, int>();
    private readonly Dictionary<int, float> ttiReplies = new Dictionary<int, float>();
    private CruiseTasking cruiseTasking;
    private readonly Dictionary<int, CruiseLegMirror> cruiseLegs = new Dictionary<int, CruiseLegMirror>();
    private int pendingWaypoint = -1;

    internal static SupportManager Active { get; private set; }

    private SupportSettings settings;
    private SupportNet network;
    private SpaceService space;
    private int sceneGeneration = 1;
    private ManualLogSource logger;
    private ConfigEntry<bool> bypassRequirements;
    private ConfigEntry<bool> disableCooldowns;
    private SupportCatalog catalog;
    private readonly VanillaSupportCatalog vanilla = new VanillaSupportCatalog();

    private int nextRequestId;
    private float pendingSince;
    private bool pending;

    private readonly Dictionary<SupportActionId, float> localCooldownUntil = new Dictionary<SupportActionId, float>();

    private string inboundStrikeName;
    private float inboundStrikeImpactTime;
    private float inboundStrikeConfirmedUntil;
    private string statusText = "Designate a grid on the maximised map.";

    private SupportActionId pendingAction;
    private readonly List<ActiveStrikeInfo> activeStrikes = new List<ActiveStrikeInfo>(8);
    private readonly List<(FactionHQ HQ, ActiveStrikeInfo Info)> serverStrikes = new List<(FactionHQ, ActiveStrikeInfo)>(16);
    private readonly List<CruiseTasking.Strike> lateJoinStrikes = new List<CruiseTasking.Strike>(CruiseTasking.MaxStrikes);

    private Action<GlobalPosition> localPick;

    internal IReadOnlyList<ActiveStrikeInfo> ActiveStrikes => activeStrikes;

    internal int CruiseLegCount(int requestId) => cruiseLegs.TryGetValue(requestId, out CruiseLegMirror mirror) ? mirror.Legs.Count : 0;
    internal IReadOnlyList<GlobalPosition> CruiseLegs(int requestId) => cruiseLegs.TryGetValue(requestId, out CruiseLegMirror mirror) ? mirror.Legs : null;

    internal bool TryFlyingCruise(out int requestId, out int legs)
    {
        requestId = 0; legs = 0;
        float now = MissionNow();
        for (int i = 0; i < activeStrikes.Count; i++)
        {
            ActiveStrikeInfo strike = activeStrikes[i];
            if (strike.ActionId != SupportActionId.Cruise || strike.ImpactTime <= now) continue;
            requestId = strike.RequestId;
            legs = CruiseLegCount(requestId);
            return true;
        }
        return false;
    }

    internal bool RequestWaypoint(GlobalPosition leg)
    {
        if (!TryFlyingCruise(out int requestId, out _) || network == null) return false;
        pendingWaypoint = requestId;
        if (network.RequestWaypoint(requestId, leg, false)) return true;
        pendingWaypoint = -1;
        return false;
    }

    internal bool ClearCruiseLegs()
    {
        if (!TryFlyingCruise(out int requestId, out _) || network == null) return false;
        pendingWaypoint = requestId;
        if (network.RequestWaypoint(requestId, default, true)) return true;
        pendingWaypoint = -1;
        return false;
    }

    public SupportSettings Settings => settings;

    public int RadarScanSerial { get; private set; }
    public GlobalPosition RadarScanTarget { get; private set; }
    public int RadarScanContacts { get; private set; }

    public int CameraSerial { get; private set; }
    public GlobalPosition CameraTarget { get; private set; }
    public int CameraContacts { get; private set; }

    public float GetEffectRadius(SupportActionId action)
    {
        switch (action)
        {
            case SupportActionId.Artillery: return SupportEffectPolicy.RodBlastRadius;
            case SupportActionId.Emp: return Mathf.Min(SupportEffectPolicy.MaxEmpRadius, settings != null ? settings.EmpRadius.Value : 12000f);
            case SupportActionId.Recon: return settings != null ? settings.SarSceneRadius.Value : 1000f;
            case SupportActionId.SatCamera: return settings != null ? settings.OpticalSceneRadius.Value : 1000f;
            case SupportActionId.ElintSweep: return settings != null ? settings.ElintRadius.Value : 8000f;
            case SupportActionId.FlareMissile: return settings != null ? settings.FlareBarrageRadius.Value : 4000f;
            case SupportActionId.RadarBlind: return 1500f;
            case SupportActionId.SamNetDown:
            case SupportActionId.Overwatch: return 3000f;
            case SupportActionId.ReconTeam:
            case SupportActionId.DirectAction: return 2000f;
            case SupportActionId.Starfall: return 600f;
            case SupportActionId.Fortify: return 650f;
            default: return 1000f;
        }
    }

    public void RegisterActiveStrike(
        int requestId, SupportActionId action, GlobalPosition target, float radius, float etaSeconds, string name, float duration)
    {
        float now = MissionNow();
        float impact = now + etaSeconds;
        float linger = duration;
        float expiry = impact + linger;
        float start = now;

        for (int i = activeStrikes.Count - 1; i >= 0; i--)
        {
            if (activeStrikes[i].RequestId == requestId)
            {
                start = activeStrikes[i].StartTime;
                activeStrikes.RemoveAt(i);
            }
        }

        if (activeStrikes.Count >= 16) activeStrikes.RemoveAt(0);

        activeStrikes.Add(new ActiveStrikeInfo(requestId, action, target, radius, impact, expiry, start));
        if (etaSeconds > 0f) RegisterInboundStrike(name, etaSeconds);
    }

    public void RegisterInboundStrike(string strikeName, float etaSeconds)
    {
        inboundStrikeName = strikeName;
        inboundStrikeImpactTime = MissionNow() + etaSeconds;
        inboundStrikeConfirmedUntil = 0f;
    }

    public string Status
    {
        get
        {
            float now = MissionNow();
            if (inboundStrikeImpactTime > 0f)
            {
                if (now < inboundStrikeImpactTime)
                {
                    int remaining = Mathf.Max(0, Mathf.CeilToInt(inboundStrikeImpactTime - now));
                    return $"[TRAJECTORY ACQUIRED // {inboundStrikeName}: T-{remaining:D2}s]";
                }
                else if (inboundStrikeConfirmedUntil == 0f)
                {
                    inboundStrikeConfirmedUntil = now + 4f;
                }

                if (now < inboundStrikeConfirmedUntil)
                    return $"[ESTIMATED ARRIVAL // {inboundStrikeName}]";
                inboundStrikeImpactTime = 0f;
            }
            return statusText;
        }
        private set => statusText = value;
    }

    internal ManualLogSource Logger => logger;
    internal VanillaSupportCatalog Vanilla => vanilla;
    internal int SceneGeneration => sceneGeneration;

    internal SpaceService Space => space;

    internal void AttachSpace(SpaceService service)
    {
        space = service;
        spaceNet = new SpaceNetHost(this, service, network);
    }

    internal int OpenSpaceWindow(FactionHQ owner, GlobalPosition point, float radius, BirdKind source,
        float minimumSpeed, float maximumSpeed) => space != null ? space.OpenWindow(owner, point, radius, source, minimumSpeed, maximumSpeed) : -1;

    internal int OpenOpticalWindow(FactionHQ owner, GlobalPosition point, float baseRadius, out SupportResult refusal)
    {
        refusal = SupportResult.SpawnFailed;
        return space != null ? space.OpenOptical(owner, point, baseRadius, out refusal) : -1;
    }

    internal MarkVerdict ConfirmSpaceMark(Player player, int id)
    {
        if (!GameAccess.IsServer() || player == null || player.HQ == null) return MarkVerdict.NoContact;
        return space != null ? space.ObservationsFor(player.HQ)?.Mark(PlayerIdentity.Of(player), id, true) ?? MarkVerdict.NoContact : MarkVerdict.NoContact;
    }

    internal bool TryGetSpaceState(FactionHQ owner, out SpaceState state)
    {
        state = null;
        return space != null && space.TryGetState(owner, out state);
    }

    internal bool TryOwnGeo(FactionHQ owner, int bird, out GeoBird geo)
    {
        geo = default;
        if (bird < 0 || bird >= SpaceRules.BirdCount) return false;
        if (GameAccess.IsServer()) { if (!TryGetSpaceStateCoarse(owner, out SpaceState state)) return false; geo = state.Geo((BirdKind)bird); return true; }
        if (!opsMirror.Known || !opsMirror.State.Active || opsMirror.State.KindSlot((BirdKind)bird, MissionNow()) < 0) return false;
        geo = opsMirror.State.KindGeo((BirdKind)bird, MissionNow());
        return true;
    }

    internal bool TryOwnSlotGeo(FactionHQ owner, int slot, out GeoBird geo)
    {
        geo = default;
        if ((uint)slot >= SpaceProgression.SlotCount) return false;
        if (GameAccess.IsServer())
        {
            if (!TryGetSpaceStateCoarse(owner, out SpaceState state) || ((state.AliveMask >> slot) & 1) == 0) return false;
            geo = state.SlotGeo(slot);
            return true;
        }
        if (!opsMirror.Known || !opsMirror.State.Active || ((opsMirror.State.AliveMask >> slot) & 1) == 0) return false;
        geo = opsMirror.State.Geo[slot];
        return true;
    }

    internal bool TryGetSpaceStateCoarse(FactionHQ owner, out SpaceState state)
    {
        state = null;
        return space != null && space.TryGetStateCoarse(owner, out state);
    }

    public bool BypassRequirements => bypassRequirements != null && bypassRequirements.Value;
    public bool DisableCooldowns => disableCooldowns != null && disableCooldowns.Value;
    public bool RequestPending => pending;
    internal void AbandonPending() => pending = false;

    public void Configure(SupportSettings supportSettings, SupportNet net, ManualLogSource log)
    {
        settings = supportSettings;
        Active = this;
        network = net;
        logger = log;
        catalog = new SupportCatalog(supportSettings);
    }

    internal void ConfigureBypass(ConfigEntry<bool> bypass) => bypassRequirements = bypass;
    internal void ConfigureDisableCooldowns(ConfigEntry<bool> disable) => disableCooldowns = disable;

    public SupportActionId? ArmedAction { get; private set; }
    public int ArmedFrame { get; private set; }

    public void ResetForScene()
    {
        sceneGeneration = sceneGeneration == int.MaxValue ? 1 : sceneGeneration + 1;
        MissionTimeSource.Reset();
        if (space != null) space.ResetForScene();
        if (cyber != null) cyber.ResetForScene();
        if (sof != null) sof.ResetForScene();
        if (ops != null) ops.ResetForScene();
        if (network != null) network.Clear();
        OpsFlightVisuals.Reset();
        SatelliteLaunchVisuals.Reset();
        AreaFx.Reset();
        StagedBlastFx.Reset();
        LaseFx.Reset();
        ResetSpaceMirror();
        EmpVisualEffect.Reset();
        KineticRodStrikeVisuals.Reset();
        RodGuard.Reset();
        FlareMissileBurstVisuals.Reset();
        FlareFx.Reset();
        CineFx.Reset();
        SupportParticles.Reset();
        inboundStrikeName = null;
        inboundStrikeImpactTime = 0f;
        inboundStrikeConfirmedUntil = 0f;
        ledger.Clear();
        census.Clear();
        contactReplies.Clear();
        ttiReplies.Clear();
        if (cruiseTasking != null) cruiseTasking.Clear();
        cruiseLegs.Clear();
        pendingWaypoint = -1;
        strikeJobs.Clear();
        Array.Clear(fallbackJobs, 0, fallbackJobs.Length);
        StopAllCoroutines();
        pending = false;
        localCooldownUntil.Clear();
        ArmedAction = null;
        localPick = null;
        ArmedFrame = 0;
        activeStrikes.Clear();
        serverStrikes.Clear();
        lateJoinStrikes.Clear();
        mapGesture.Reset();
        SpaceCockpitThreatProbe.ResetForScene();
        SupportMapMode.GestureArmed = false;
        Status = "Select support option, then right-click on map.";
    }

    private void OnDestroy()
    {
        if (Active == this) Active = null;
        ResetForScene();
        SpaceReplied = null;
        CruiseReplied = null;
        SupportMapMode.GestureArmed = false;
    }

    internal static float MissionNow() => MissionTimeSource.Now();

    private void Update()
    {
        Vector2 theatre = TheaterFrame.Resolve();
        GeoBird.Aspect = theatre.y / Mathf.Max(1f, theatre.x);
        UpdateSpaceMirror();

        float now = MissionNow();
        for (int i = activeStrikes.Count - 1; i >= 0; i--)
        {
            if (!activeStrikes[i].IsActive(now))
                activeStrikes.RemoveAt(i);
        }

        if (cruiseLegs.Count > 0)
        {
            int stale = 0;
            bool found = false;
            foreach (int key in cruiseLegs.Keys)
            {
                bool alive = false;
                for (int i = 0; i < activeStrikes.Count; i++)
                    if (activeStrikes[i].RequestId == key) { alive = true; break; }
                if (!alive) { stale = key; found = true; break; }
            }
            if (found) cruiseLegs.Remove(stale);
        }
        bool anyArmed = ArmedAction.HasValue || localPick != null;
        SupportMapMode.GestureArmed = anyArmed && mapGesture.Armed;
        mapGesture.Advance(Time.frameCount);

        float wall = Time.unscaledTime;
        if (pending && wall - pendingSince > ReplyTimeout)
        {
            pending = false;
            Status = "No response from host.";
        }

        if (anyArmed)
        {
            if (MapTool.CancelPressed())
            {
                CancelArmed();
                return;
            }

            if (Time.frameCount > ArmedFrame + 1 && mapGesture.Armed)
            {
                if (Input.GetMouseButtonDown(1))
                {
                    Vector3 down = Input.mousePosition;
                    mapGesture.NotePointerDown(down.x, down.y);
                }
                else if (Input.GetMouseButtonUp(1))
                {
                    Vector3 up = Input.mousePosition;
                    DynamicMap map = SceneSingleton<DynamicMap>.i;
                    if (mapGesture.ReleasedAsClick(up.x, up.y, ClickSlopPixels) &&
                        map != null && DynamicMap.mapMaximized &&
                        map.TryGetCursorCoordinates(out GlobalPosition target))
                    {
                        if (localPick != null)
                        {
                            Action<GlobalPosition> pick = localPick;
                            CancelArmed();
                            pick(target);
                        }
                        else
                        {
                            SupportActionId action = ArmedAction.Value;
                            if (pending) return;
                            ArmedAction = null;
                            mapGesture.Complete(Time.frameCount);
                            RequestAt(action, target);
                        }
                    }
                }
            }
        }
    }

    public float LocalAllocation =>
        GameManager.GetLocalPlayer<Player>(out Player player) && player != null && float.IsFinite(player.Allocation) ? player.Allocation : 0f;

    internal CallQuote Quote(SupportActionId id)
    {
        SupportActionDefinition def = catalog != null ? catalog.Find(id) : null;
        if (def == null || !GameManager.GetLocalPlayer<Player>(out Player player) || player == null)
            return new CallQuote(0, "");
        return QuoteFor(def, player);
    }

    internal string LockReason(SupportActionId id)
    {
        if (!CallSheet.TryGet(id, out CallRow row) || catalog == null) return "";
        SupportActionDefinition def = catalog.Find(id);
        if (def == null || !GameManager.GetLocalPlayer<Player>(out Player player) || player == null) return "";

        if (!IsAuthorised(def))
            return CallGate.LockWord(row) + (ProgressionState.AvailablePoints > 0 ? " · PICK READY IN SQD" : "");
        if (def.RequiredBird != SpaceBirdRequirement.None && !BirdsUpFor(def.RequiredBird))
            return (opsMirror.State.BirdsLaunched & BirdMask(def.RequiredBird)) != 0 ? "SATELLITE LOST · RELAUNCH IT" : "NO SATELLITE · LAUNCH ONE";
        return "";
    }

    private static int BirdMask(SpaceBirdRequirement r) =>
        r == SpaceBirdRequirement.Optical ? 1 : r == SpaceBirdRequirement.Radar ? 2 : r == SpaceBirdRequirement.Kinetic ? 4 : r == SpaceBirdRequirement.OpticalOrRadar ? 3 : 0;

    private bool BirdsUpFor(SpaceBirdRequirement r) => r switch
    {
        SpaceBirdRequirement.Optical => opsMirror.BirdUp(BirdKind.Optical, MissionNow()),
        SpaceBirdRequirement.Radar => opsMirror.BirdUp(BirdKind.Radar, MissionNow()),
        SpaceBirdRequirement.Kinetic => opsMirror.BirdUp(BirdKind.Kinetic, MissionNow()),
        SpaceBirdRequirement.OpticalOrRadar => opsMirror.BirdUp(BirdKind.Optical, MissionNow()) || opsMirror.BirdUp(BirdKind.Radar, MissionNow()),
        _ => true
    };

    public bool Online
    {
        get
        {
            if (GameAccess.IsServer()) return true;
            NetworkManagerNuclearOption networkManager = GameAccess.NetworkManagerOrNull;
            return networkManager != null && networkManager.Client != null && networkManager.Client.Active;
        }
    }

    public float LocalCooldownRemaining(SupportActionId id) =>
        DisableCooldowns || !localCooldownUntil.TryGetValue(id, out float until) ? 0f : Mathf.Max(0f, until - MissionNow());

    public bool IsAuthorised(SupportActionDefinition action) =>
        BypassRequirements || !CallSheet.TryGet(action.Id, out CallRow row) || CallGate.Open(row, LocalGrade(row.FrontWord));

    private static int LocalGrade(string system) =>
        ProgressionState.Available && GameManager.GetLocalPlayer<Player>(out Player local) && local != null
            ? ProgressionState.GetPerkGrade(PlayerIdentity.Of(local), system)
            : 1;

    private readonly int[] localGrades = new int[FrontRules.FrontCount];

    internal int[] LocalGrades()
    {
        for (int i = 0; i < localGrades.Length; i++) localGrades[i] = LocalGrade(FrontRules.Name((Front)i));
        return localGrades;
    }

    public float Cost(SupportActionDefinition action)
    {
        GameManager.GetLocalPlayer<Player>(out Player player);
        return QuoteFor(action, player).Cost;
    }

    private float CooldownFor(Player player, SupportActionId action)
    {
        if (DisableCooldowns || player == null || !CallSheet.TryGet(action, out CallRow row)) return 0f;
        float seconds = CallSheet.Cooldown(row.Tier) * EventsCooldownMultiplier(player);
        return PerkPower.Cooldown(seconds, frontService != null ? frontService.Power(player.HQ, row.Front) : 1f);
    }

    internal static float EventsCostMultiplier(Player player) =>
        (CommandPlatform.Is(player) ? CommandPlatform.CostFactor : 1f) *
        (player != null && TheaterState.ActiveEvents != null
            ? TheaterState.ActiveEvents.SupportCostMultiplierFor(PlayerIdentity.Of(player))
            : 1f);

    internal static float EventsCooldownMultiplier(Player player) =>
        (CommandPlatform.Is(player) ? CommandPlatform.CooldownFactor : 1f) *
        (player != null && TheaterState.ActiveEvents != null
            ? TheaterState.ActiveEvents.SupportCooldownMultiplierFor(PlayerIdentity.Of(player))
            : 1f);

    private bool TryArmMap(string prompt)
    {
        if (MapPicker.IsOwner(MapPicker.WingPoint))
        {
            Status = "WING ORDER ARMED — cancel it in WMC first.";
            return false;
        }
        if (!mapGesture.TryArm(prompt))
        {
            Status = "MAP INPUT BUSY — cancel the armed order first.";
            return false;
        }

        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map != null && !DynamicMap.mapMaximized) map.Maximize();
        return true;
    }

    public bool ArmLocalPick(string label, Action<GlobalPosition> onPick)
    {
        if (onPick == null) return false;
        if (localPick != null) { Status = "MAP INPUT BUSY — finish or ESC the armed pick first."; return false; }
        if (!TryArmMap(label + " · RIGHT-CLICK MAP")) return false;
        localPick = onPick;
        ArmedAction = null;
        ArmedFrame = Time.frameCount;
        Status = "PICK: " + label + " — Right-click on map (ESC to cancel).";
        return true;
    }

    public bool LocalPickArmed => localPick != null;

    public void Disarm()
    {
        if (!ArmedAction.HasValue && localPick == null) return;
        CancelArmed();
        Status = "Support request cancelled.";
    }

    internal static bool IsFreeCall(SupportActionId id) => id == SupportActionId.JtacUnlase || CallSheet.IsSatelliteNative(id);

    private void CancelArmed()
    {
        ArmedAction = null;
        localPick = null;
        mapGesture.Complete(Time.frameCount);
    }

    public void RequestAtMark()
    {
        if (GameplayUI.GameIsPaused || pending || !ArmedAction.HasValue) return;
        if (!ObservationState.TryGet(out ObservationPoint point))
        {
            Status = "Camera mark unavailable. Mark again or right-click the map.";
            return;
        }
        SupportActionId action = ArmedAction.Value;
        var target = new GlobalPosition(point.X, point.Y, point.Z);
        CancelArmed();
        RequestAt(action, target);
    }

    public bool LastRequestOffline { get; private set; }

    public int RequestAt(SupportActionId action, GlobalPosition target, Action<int> begun = null)
    {
        LastRequestOffline = false;
        if (pending)
        {
            Status = CallWords.Refusal(CallRefusal.Busy);
            return 0;
        }

        SupportActionDefinition def = catalog != null ? catalog.Find(action) : null;
        if (def == null || !def.Enabled)
        {
            Status = CallWords.Refusal(CallRefusal.Unavailable);
            return 0;
        }

        bool freeCost = IsFreeCall(action);
        bool unlase = action == SupportActionId.JtacUnlase;
        float cost = freeCost ? 0f : Cost(def);
        if (cost <= 0f && !freeCost)
        {
            Status = SupportWords.Refusal(SupportResult.CapabilityUnavailable);
            return 0;
        }

        if (unlase && !IsAuthorised(def))
        {
            Status = CallWords.Refusal(CallRefusal.Unavailable);
            return 0;
        }

        if (!freeCost && LocalCooldownRemaining(action) > 0.5f)
        {
            Status = CallWords.Refusal(CallRefusal.Cooldown, seconds: Mathf.CeilToInt(LocalCooldownRemaining(action)));
            return 0;
        }

        string locked = unlase ? "" : LockReason(action);
        if (locked.Length > 0)
        {
            Status = CallWords.Refusal(CallRefusal.Locked, unlock: locked);
            return 0;
        }

        if (!freeCost && !BypassRequirements && LocalAllocation + 0.001f < cost)
        {
            Status = CallWords.Refusal(CallRefusal.LowCredit, need: Mathf.CeilToInt(cost));
            return 0;
        }

        pending = true;
        pendingSince = Time.unscaledTime;
        pendingAction = action;
        Status = "Request sent to grid " + Mathf.RoundToInt(target.x) + " / " + Mathf.RoundToInt(target.z) + ".";
        int id = ++nextRequestId;
        begun?.Invoke(id);
        network.Request(id, action, target);
        return id;
    }

    internal string CastAt(byte actionId, GlobalPosition target)
    {
        RequestAt((SupportActionId)actionId, target);
        return Status;
    }

    internal void ReportOffline()
    {
        pending = false;
        LastRequestOffline = true;
        Status = "No host connection.";
    }

    private CallsController calls;
    internal void AttachCalls(CallsController controller) => calls = controller;

    private string CallWordsFor(in SupportResultMessage r)
    {
        switch ((SupportResult)r.Result)
        {
            case SupportResult.InsufficientAllocation: return CallWords.Refusal(CallRefusal.LowCredit, need: Quote((SupportActionId)r.Action).Cost);
            case SupportResult.Cooldown:
                return CallWords.Refusal(CallRefusal.Cooldown,
                    seconds: Mathf.CeilToInt(r.CooldownSeconds > 0.01f ? r.CooldownSeconds : LocalCooldownRemaining((SupportActionId)r.Action)));
            case SupportResult.NotUnlocked:
                return CallWords.Refusal(CallRefusal.Locked, unlock: LockReason((SupportActionId)r.Action));
            case SupportResult.OutOfRange: return CallWords.Refusal(CallRefusal.OutOfRange);
            case SupportResult.OutOfCoverage:
                int bird = CallSheet.PerkBird((SupportActionId)r.Action);
                return bird >= 0 ? "NEGATIVE: " + SupportWords.OutsideFootprint(GeoSpace.Names[bird]) : "NEGATIVE: NO SAT COVER";
            case SupportResult.InvalidTarget: return SupportWords.Refusal(SupportResult.InvalidTarget);
            case SupportResult.RateLimited:
            case SupportResult.Busy: return CallWords.Refusal(CallRefusal.Busy);
            default: return SupportWords.Refusal((SupportResult)r.Result);
        }
    }

    internal SupportActionId LastReplyAction { get; private set; }
    internal SupportResult LastReplyResult { get; private set; }
    internal int LastReplyContacts { get; private set; }

    internal void ReceiveResult(SupportResultMessage message)
    {
        if (!pending || message.RequestId != nextRequestId || message.Action != (byte)pendingAction) return;
        pending = false;
        SupportResult result = (SupportResult)message.Result;
        LastReplyAction = (SupportActionId)message.Action; LastReplyResult = result; LastReplyContacts = message.Contacts;
        SupportActionDefinition action = catalog.Find((SupportActionId)message.Action);
        string name = action != null ? action.Name : "Support";
        if (calls != null) calls.Answer(message.RequestId, result == SupportResult.Accepted, result == SupportResult.Accepted ? name : CallWordsFor(message));
        ChatterBus.Say(ChatterBus.Station(ChatterNet.Command, "SUPPORT CONTROL"), "support:" + message.RequestId,
            result == SupportResult.Accepted ? name + " authorised. Request accepted." : name + ": " + CallWordsFor(message));
        if (result == SupportResult.Accepted)
        {
            if (!IsFreeCall((SupportActionId)message.Action))
                localCooldownUntil[(SupportActionId)message.Action] = DisableCooldowns ? 0f : MissionNow() + message.CooldownSeconds;
            bool sweep = action != null &&
                (action.Id == SupportActionId.Recon || action.Id == SupportActionId.ElintSweep ||
                 action.Id == SupportActionId.SatCamera);
            Status = sweep
                ? name + " complete: " + Mathf.Max(0, message.Contacts) + " contact(s)."
                : name + " accepted.";
            if (action != null && action.Id == SupportActionId.ElintSweep)
                Status = name + " complete: " + Mathf.Max(0, message.Contacts) + " emitting radar(s) located.";
            if (action != null && action.Id == SupportActionId.Overwatch)
                Status = name + " accepted: following " + Mathf.Max(0, message.Contacts) + " moving contact(s).";
            if (action != null && action.Id == SupportActionId.Siphon)
                Status = name + " accepted: " + Mathf.Max(0, message.Contacts) + " funds taken from the enemy budgets.";
            if (action != null && action.Id == SupportActionId.Starfall)
                Status = name + " accepted: " + Mathf.Max(0, message.Contacts) + " rods released.";
            if (action != null && action.Id == SupportActionId.DirectAction)
                Status = name + " accepted: the raid is under way.";
            if (action != null && action.Id == SupportActionId.SabotageStrike)
                Status = name + (message.Contacts > 0 ? " accepted: the anchor is down." : " accepted: the sabotage failed, the team is compromised.");
            if (action != null && action.Id == SupportActionId.Recon &&
                float.IsFinite(message.X) && float.IsFinite(message.Z))
            {
                RadarScanTarget = new GlobalPosition(message.X, message.Y, message.Z);
                RadarScanContacts = Mathf.Max(0, message.Contacts);
                RadarScanSerial++;
                Status = name + " accepted: imaging, " + RadarScanContacts + " contact(s) revealed.";
            }
            if (action != null && action.Id == SupportActionId.SatCamera && float.IsFinite(message.X) && float.IsFinite(message.Z))
            {
                CameraTarget = new GlobalPosition(message.X, message.Y, message.Z);
                CameraContacts = Mathf.Max(0, message.Contacts);
                CameraSerial++;
                Status = name + " accepted: imaging, " + Mathf.Max(0, message.Contacts) + " contact(s) revealed.";
            }
            float eta = action != null ? StrikeEta(action.Id, message.Duration) : 0f;
            if (!float.IsFinite(message.Radius) || message.Radius < 0f || message.Radius > 200000f ||
                !float.IsFinite(message.Duration) || message.Duration < 0f || message.Duration > 60f ||
                !float.IsFinite(message.X) || !float.IsFinite(message.Y) || !float.IsFinite(message.Z)) return;
            if (eta <= 0f && action != null && (action.Id == SupportActionId.Prsm || action.Id == SupportActionId.Cruise)) return;
            RegisterActiveStrike(message.RequestId, (SupportActionId)message.Action,
                new GlobalPosition(message.X, message.Y, message.Z), message.Radius, eta, name, message.Duration);
        }
        else
        {
            Status = SupportWords.Refusal(result);
        }
    }

    internal SupportResult Evaluate(Player player, SupportRequestMessage request)
    {
        if (player == null || player.HQ == null) return SupportResult.InvalidTarget;

        if (settings == null || !settings.Enabled.Value) return SupportResult.Disabled;
        if (!float.IsFinite(request.X) || !float.IsFinite(request.Y) || !float.IsFinite(request.Z) ||
            Math.Abs(request.X) > 10000000f || Math.Abs(request.Y) > 10000000f || Math.Abs(request.Z) > 10000000f)
            return SupportResult.InvalidTarget;

        SupportActionDefinition action = catalog.Find((SupportActionId)request.Action);
        if (action == null) return SupportResult.CapabilityUnavailable;

        ulong playerId = PlayerIdentity.Of(player);
        float now = MissionNow();
        bool bypass = BypassRequirements;
        int scene = sceneGeneration;

        if (ledger.WasAccepted(playerId, request.RequestId)) return SupportResult.Duplicate;

        if (!DisableCooldowns && ledger.IsRateLimited(playerId, Time.unscaledTime, RequestsPerSecond, 1f)) return SupportResult.RateLimited;
        if (!action.Enabled) return SupportResult.Disabled;
        if (!bypass && !HostAuthorised(player, action)) return SupportResult.NotUnlocked;
        SpaceState spaceState = null;
        if (action.RequiredBird != SpaceBirdRequirement.None)
        {
            if (!TryGetSpaceState(player.HQ, out spaceState)) return SupportResult.CapabilityUnavailable;
            if (!HasRequiredBird(spaceState, action.RequiredBird)) return SupportResult.CapabilityUnavailable;
            if (action.SpaceTask.HasValue && !spaceState.CanStart(action.SpaceTask.Value, now)) return SupportResult.BirdNotReady;
        }

        bool covered = !bypass && action.RequiredBird != SpaceBirdRequirement.None;
        float aimU = 0f, aimV = 0f;
        if (covered)
        {
            Vector2 span = TheaterFrame.Resolve();
            aimU = GeoSpace.U(request.X, span.x); aimV = GeoSpace.V(request.Z, span.y);
            if (!Covered(spaceState, action.RequiredBird, now, aimU, aimV)) return SupportResult.OutOfCoverage;
        }

        bool free = IsFreeCall(action.Id);
        if (!free && !DisableCooldowns && ledger.IsCoolingDown(playerId, (byte)action.Id, now, CooldownFor(player, action.Id)))
            return SupportResult.Cooldown;

        float cost = free ? 0f : QuoteFor(action, player).Cost;
        CallRow row = default;
        bool hasRow = CallSheet.TryGet(action.Id, out row);
        if (!free && (cost <= 0f || !hasRow)) return SupportResult.CapabilityUnavailable;
        float power = action.Id == SupportActionId.JtacUnlase ? 1f : hasRow && frontService != null ? frontService.Power(player.HQ, row.Front) : 1f;

        SpaceActionTransaction transaction = null;
        if (action.SpaceTask.HasValue)
        {
            SpaceTaskReservation receipt = default;
            if (spaceState == null || !(covered ? spaceState.TryReserve(action.SpaceTask.Value, now, aimU, aimV, out receipt)
                                                : spaceState.TryReserve(action.SpaceTask.Value, now, out receipt)))
                return SupportResult.BirdNotReady;
            transaction = new SpaceActionTransaction(space, player.HQ, spaceState, receipt, action.TaskSeconds);
        }
        if (!bypass && !free && !TrySpendAllocation(player, cost))
        {
            transaction?.Cancel();
            return SupportResult.InsufficientAllocation;
        }
        GlobalPosition aim = new GlobalPosition(request.X, request.Y, request.Z);
        bool snapped = false, sar = false;
        if (action.Id == SupportActionId.Artillery || action.Id == SupportActionId.Prsm || action.Id == SupportActionId.Cruise)
        {
            if (space != null && space.TryNearestMark(player.HQ, request.X, request.Z, now, out SpaceMark mark))
            {
                aim = new GlobalPosition(mark.X, request.Y, mark.Z);
                snapped = true; sar = mark.Source == BirdKind.Radar;
                logger.LogInfo("[Support] " + action.Name + " snapped to MARK " + mark.Id + ".");
            }
        }
        var context = new SupportContext(player, aim, request.RequestId, this, transaction, power: power, markSnapped: snapped, markSar: sar);
        if (scene != sceneGeneration) { transaction?.Cancel(); return SupportResult.SpawnFailed; }

        SupportResult result;
        try { result = action.Action.Execute(context); }
        catch (Exception e)
        {
            logger.LogError(e);
            result = SupportResult.SpawnFailed;
        }
        if (scene != sceneGeneration) { transaction?.Cancel(); return SupportResult.SpawnFailed; }
        if (transaction?.PhysicalLaunch == true) result = SupportResult.Accepted;
        if (result == SupportResult.Accepted && transaction != null &&
            (action.RequiresPhysicalLaunch ? !transaction.PhysicalLaunch : !transaction.Commit()))
            result = SupportResult.SpawnFailed;
        if (result != SupportResult.Accepted)
        {
            transaction?.Cancel();
            if (!bypass && !free) RefundAllocation(player, cost);
            logger.LogWarning("[Support] " + action.Name + " request " + request.RequestId +
                " rejected: " + result + ".");
            return result;
        }

        ledger.Accept(playerId, request.RequestId, (byte)action.Id, now, startCooldown: !free);
        logger.LogInfo("[Support] Accepted " + action.Name + " request " + request.RequestId +
            " from " + player + " at " + context.Target +
            (cost > 0f ? " for " + Mathf.RoundToInt(cost) + " allocation." : "."));
        return SupportResult.Accepted;
    }

    internal static bool TryGeoBird(SpaceBirdRequirement requirement, out BirdKind bird)
    {
        bird = requirement == SpaceBirdRequirement.Radar ? BirdKind.Radar : requirement == SpaceBirdRequirement.Kinetic ? BirdKind.Kinetic : BirdKind.Optical;
        return requirement == SpaceBirdRequirement.Radar || requirement == SpaceBirdRequirement.Kinetic || requirement == SpaceBirdRequirement.Optical;
    }

    private static bool Covered(SpaceState state, SpaceBirdRequirement requirement, float now, float u, float v) =>
        requirement == SpaceBirdRequirement.OpticalOrRadar
            ? state.CoveringSlot(BirdKind.Optical, now, u, v) >= 0 || state.CoveringSlot(BirdKind.Radar, now, u, v) >= 0
            : !TryGeoBird(requirement, out BirdKind kind) || state.CoveringSlot(kind, now, u, v) >= 0;

    private static bool HasRequiredBird(SpaceState state, SpaceBirdRequirement requirement) => requirement switch
    {
        SpaceBirdRequirement.Optical => state.HasBird(BirdKind.Optical),
        SpaceBirdRequirement.Radar => state.HasBird(BirdKind.Radar),
        SpaceBirdRequirement.Kinetic => state.HasBird(BirdKind.Kinetic),
        SpaceBirdRequirement.OpticalOrRadar => state.HasBird(BirdKind.Optical) || state.HasBird(BirdKind.Radar),
        _ => requirement == SpaceBirdRequirement.None
    };

    private static bool HostAuthorised(Player player, SupportActionDefinition action) =>
        !CallSheet.TryGet(action.Id, out CallRow row) ||
        CallGate.Open(row, ProgressionState.Available ? ProgressionState.GetPerkGrade(PlayerIdentity.Of(player), row.FrontWord) : 1);

    internal float ServerCooldownFor(Player player, SupportActionId action) => CooldownFor(player, action);

    internal float ServerCooldownRemaining(Player player, SupportActionId action) =>
        player == null || DisableCooldowns ? 0f
            : ledger.CooldownRemaining(PlayerIdentity.Of(player), (byte)action, MissionNow(), CooldownFor(player, action));

    internal bool TrySpendAllocation(Player player, float cost)
    {
        if (player == null) return false;
        if (!AllocationRules.CanAfford(player.Allocation, cost)) return false;
        player.SetAllocation(AllocationRules.AfterSpend(player.Allocation, cost));
        return true;
    }

    internal void RefundAllocation(Player player, float amount)
    {
        if (player != null && amount > 0f) player.SetAllocation(AllocationRules.AfterRefund(player.Allocation, amount));
    }

    internal CallQuote QuoteFor(SupportActionDefinition action, Player player)
    {
        if (player == null || !CallSheet.TryGet(action.Id, out CallRow row)) return new CallQuote(0, "");
        if (CallSheet.IsSatelliteNative(action.Id)) return new CallQuote(0, "");

        bool degraded = action.RequiredBird != SpaceBirdRequirement.None &&
            TryGetSpaceFamily(player.HQ, out SpaceFamilyState family) && family == SpaceFamilyState.Degraded;

        var inputs = new PriceInputs(degraded, "UPLINK DOWN", row.Front == Front.Cyber && CyberExploit(player.HQ),
            EventsCostMultiplier(player), settings.PerkPriceScale.Value);
        return CallPricing.Quote(row.Tier, inputs);
    }

    private int[] JobsFor(FactionHQ owner)
    {
        if (owner == null) return fallbackJobs;
        if (strikeJobs.TryGetValue(owner, out int[] jobs)) return jobs;
        if (strikeJobs.Count >= MaximumFactionPools) return null;
        jobs = new int[2];
        strikeJobs.Add(owner, jobs);
        return jobs;
    }

    internal bool TryReserve(FactionHQ owner, SupportPool pool)
    {
        int[] jobs = JobsFor(owner);
        int index = (int)pool;
        if (jobs == null || index < 0 || index >= jobs.Length || jobs[index] >= MaximumStrikeJobs) return false;
        jobs[index]++;
        return true;
    }

    internal void Release(FactionHQ owner, SupportPool pool)
    {
        if (owner == null || !strikeJobs.TryGetValue(owner, out int[] jobs)) return;
        int index = (int)pool;
        if (index >= 0 && index < jobs.Length && jobs[index] > 0) jobs[index]--;
    }

    internal void Run(IEnumerator routine) => StartCoroutine(routine);

    internal void ReportTti(int requestId, float seconds)
    {
        if (ttiReplies.Count >= MaximumContactReplies) ttiReplies.Clear();
        ttiReplies[requestId] = seconds;
    }

    internal void ReportContacts(int requestId, int contacts)
    {
        if (contactReplies.Count >= MaximumContactReplies) contactReplies.Clear();
        contactReplies[requestId] = contacts;
    }

    internal float TakeTti(int requestId)
    {
        if (!ttiReplies.TryGetValue(requestId, out float seconds)) return -1f;
        ttiReplies.Remove(requestId);
        return seconds;
    }

    internal void TrackCruiseStrike(int requestId, ulong requesterId, FactionHQ owner, GlobalPosition target, Missile first) =>
        Tasking.Track(requestId, requesterId, owner, target, first);

    internal void AddCruiseMissile(ulong requesterId, int requestId, Missile missile) =>
        Tasking.AddMissile(requesterId, requestId, missile);

    internal int TakeContacts(int requestId)
    {
        if (!contactReplies.TryGetValue(requestId, out int contacts)) return -1;
        contactReplies.Remove(requestId);
        return contacts;
    }

    internal CruiseTasking Tasking => cruiseTasking ?? (cruiseTasking =
        new CruiseTasking(Run, BroadcastLegs));

    internal void ApplyWaypoint(Player player, int requestId, GlobalPosition leg, bool clear)
    {
        ulong requester = player != null ? PlayerIdentity.Of(player) : PlayerIdentity.None;
        CruiseTasking.Strike strike = requester != PlayerIdentity.None ? Tasking.Find(requester, requestId) : null;
        if (strike == null || player.HQ == null || player.HQ != strike.Owner)
        {
            BroadcastShell(player, requestId,
                strike == null ? SupportResult.SpawnFailed : SupportResult.NotUnlocked);
            return;
        }
        if (clear) Tasking.ClearLegs(strike);
        else Tasking.QueueLeg(strike, leg, MissionNow(), settings.MaximumRange.Value);
    }

    private static CruiseLegsMessage BuildCruiseLegsMessage(CruiseTasking.Strike strike, SupportResult result, float tti)
    {
        var message = new CruiseLegsMessage
        {
            Protocol = SupportNet.ProtocolVersion,
            RequestId = strike.RequestId,
            OwnerId = strike.RequesterId,
            Result = (byte)result,
            FactionName = FactionKey(strike.Owner),
            Dive = strike.Dive,
            Tti = tti
        };
        int legs = Math.Min(strike.Legs.Count, StrikeBallistics.MaxLegs);
        message.LegCount = (byte)legs;
        message.X = new float[StrikeBallistics.MaxLegs];
        message.Z = new float[StrikeBallistics.MaxLegs];
        for (int i = 0; i < legs; i++)
        {
            message.X[i] = strike.Legs[i].x;
            message.Z[i] = strike.Legs[i].z;
        }
        return message;
    }

    private void BroadcastLegs(CruiseTasking.Strike strike, SupportResult result)
    {
        if (strike == null || network == null) return;
        CruiseLegsMessage message = BuildCruiseLegsMessage(strike, result, Tasking.RouteTti(strike));
        network.BroadcastCruiseLegs(message);
        if (GameAccess.IsServer()) ReceiveCruiseLegs(message);
    }

    internal static float StrikeEta(SupportActionId id, float duration) =>
        id == SupportActionId.Prsm || id == SupportActionId.Cruise ? duration :
        id == SupportActionId.Artillery || id == SupportActionId.Starfall ? 8f :
        id == SupportActionId.Emp ? SupportEffectPolicy.EmpDelay :
        id == SupportActionId.FlareMissile ? 5.5f : 0f;

    internal void RecordServerStrike(FactionHQ owner, in SupportResultMessage reply)
    {
        if (owner == null || reply.Result != (byte)SupportResult.Accepted) return;
        if (!float.IsFinite(reply.Radius) || reply.Radius < 0f || reply.Radius > 200000f ||
            !float.IsFinite(reply.Duration) || reply.Duration < 0f || reply.Duration > 60f ||
            !float.IsFinite(reply.X) || !float.IsFinite(reply.Y) || !float.IsFinite(reply.Z)) return;
        var action = (SupportActionId)reply.Action;
        float eta = StrikeEta(action, reply.Duration);
        if (eta <= 0f && (action == SupportActionId.Prsm || action == SupportActionId.Cruise)) return;
        float now = MissionNow();
        for (int i = serverStrikes.Count - 1; i >= 0; i--)
        {
            if (!serverStrikes[i].Info.IsActive(now) || serverStrikes[i].Info.RequestId == reply.RequestId)
                serverStrikes.RemoveAt(i);
        }
        if (serverStrikes.Count >= 16) serverStrikes.RemoveAt(0);
        float impact = now + eta;
        float expiry = impact + reply.Duration;
        serverStrikes.Add((owner, new ActiveStrikeInfo(reply.RequestId, action,
            new GlobalPosition(reply.X, reply.Y, reply.Z), reply.Radius, impact, expiry, now)));
    }

    internal SupportSnapshotMessage BuildSnapshot(Player player)
    {
        float now = MissionNow();
        var cdActions = new List<byte>(SupportSnapshotMessage.MaxCooldowns);
        var cdRem = new List<float>(SupportSnapshotMessage.MaxCooldowns);
        if (!DisableCooldowns && player != null)
        {
            foreach (CallRow row in CallSheet.Rows)
            {
                if (IsFreeCall(row.Id)) continue;
                float rem = ServerCooldownRemaining(player, row.Id);
                if (rem <= 0.25f) continue;
                cdActions.Add((byte)row.Id);
                cdRem.Add(rem);
                if (cdActions.Count >= SupportSnapshotMessage.MaxCooldowns) break;
            }
        }
        var strikeList = new List<ActiveStrikeInfo>(SupportSnapshotMessage.MaxStrikes);
        FactionHQ owner = player != null ? player.HQ : null;
        for (int i = serverStrikes.Count - 1; i >= 0; i--)
        {
            if (!serverStrikes[i].Info.IsActive(now)) { serverStrikes.RemoveAt(i); continue; }
            if (owner != null && serverStrikes[i].HQ == owner && strikeList.Count < SupportSnapshotMessage.MaxStrikes)
                strikeList.Add(serverStrikes[i].Info);
        }
        int cd = cdActions.Count, sc = strikeList.Count;
        var msg = new SupportSnapshotMessage
        {
            Protocol = SupportNet.ProtocolVersion,
            CooldownCount = (byte)cd,
            CooldownAction = cdActions.ToArray(),
            CooldownRemaining = cdRem.ToArray(),
            StrikeCount = (byte)sc,
            StrikeRequestId = new int[sc],
            StrikeAction = new byte[sc],
            StrikeX = new float[sc],
            StrikeY = new float[sc],
            StrikeZ = new float[sc],
            StrikeRadius = new float[sc],
            StrikeEta = new float[sc],
            StrikeDuration = new float[sc]
        };
        for (int i = 0; i < sc; i++)
        {
            ActiveStrikeInfo s = strikeList[i];
            msg.StrikeRequestId[i] = s.RequestId;
            msg.StrikeAction[i] = (byte)s.ActionId;
            msg.StrikeX[i] = (float)s.Target.x;
            msg.StrikeY[i] = (float)s.Target.y;
            msg.StrikeZ[i] = (float)s.Target.z;
            msg.StrikeRadius[i] = s.Radius;
            msg.StrikeEta[i] = Mathf.Max(0f, s.ImpactTime - now);
            msg.StrikeDuration[i] = Mathf.Max(0f, s.ExpiryTime - s.ImpactTime);
        }
        return msg;
    }

    internal void SendLateJoinCruiseLegs(Player player, Mirage.INetworkPlayer conn)
    {
        if (player == null || player.HQ == null || conn == null || cruiseTasking == null) return;
        ulong id = PlayerIdentity.Of(player);
        if (id == PlayerIdentity.None) return;
        Tasking.CopyActiveFor(id, player.HQ, lateJoinStrikes);
        for (int i = 0; i < lateJoinStrikes.Count; i++)
            conn.Send(BuildCruiseLegsMessage(lateJoinStrikes[i], SupportResult.Accepted, Tasking.RouteTti(lateJoinStrikes[i])));
        lateJoinStrikes.Clear();
    }

    internal void ReceiveSnapshot(SupportSnapshotMessage msg)
    {
        if (msg.Protocol != SupportNet.ProtocolVersion) return;
        float now = MissionNow();
        int cd = msg.CooldownCount;
        if (msg.CooldownAction != null && msg.CooldownRemaining != null)
        {
            int count = Math.Min(cd, Math.Min(msg.CooldownAction.Length, msg.CooldownRemaining.Length));
            for (int i = 0; i < count; i++)
            {
                float rem = msg.CooldownRemaining[i];
                if (!float.IsFinite(rem) || rem <= 0f || rem > 3600f) continue;
                var action = (SupportActionId)msg.CooldownAction[i];
                if (!IsFreeCall(action))
                    localCooldownUntil[action] = DisableCooldowns ? 0f : now + rem;
            }
        }
        int sc = msg.StrikeCount;
        if (msg.StrikeRequestId != null && msg.StrikeAction != null && msg.StrikeX != null && msg.StrikeY != null &&
            msg.StrikeZ != null && msg.StrikeRadius != null && msg.StrikeEta != null && msg.StrikeDuration != null)
        {
            int count = Math.Min(sc, Math.Min(msg.StrikeRequestId.Length, Math.Min(msg.StrikeAction.Length,
                Math.Min(Math.Min(msg.StrikeX.Length, msg.StrikeY.Length), Math.Min(Math.Min(msg.StrikeZ.Length, msg.StrikeRadius.Length),
                Math.Min(msg.StrikeEta.Length, msg.StrikeDuration.Length))))));
            for (int i = 0; i < count; i++)
            {
                float r = msg.StrikeRadius[i], eta = msg.StrikeEta[i], dur = msg.StrikeDuration[i];
                float x = msg.StrikeX[i], y = msg.StrikeY[i], z = msg.StrikeZ[i];
                if (!float.IsFinite(r) || r < 0f || r > 200000f ||
                    !float.IsFinite(eta) || eta < 0f || eta > 120f ||
                    !float.IsFinite(dur) || dur < 0f || dur > 60f ||
                    !float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z)) continue;
                var act = (SupportActionId)msg.StrikeAction[i];
                SupportActionDefinition def = catalog != null ? catalog.Find(act) : null;
                string name = def != null ? def.Name : act.ToString().ToUpperInvariant();
                RegisterActiveStrike(msg.StrikeRequestId[i], act, new GlobalPosition(x, y, z), r, eta, name, dur);
            }
        }
    }

    private void BroadcastShell(Player player, int requestId, SupportResult result)
    {
        if (network == null) return;
        var message = new CruiseLegsMessage
        {
            Protocol = SupportNet.ProtocolVersion,
            RequestId = requestId,
            OwnerId = player != null ? PlayerIdentity.Of(player) : 0UL,
            Result = (byte)result,
            FactionName = player != null ? FactionKey(player.HQ) : string.Empty,
            Tti = -1f,
            X = new float[StrikeBallistics.MaxLegs],
            Z = new float[StrikeBallistics.MaxLegs]
        };
        network.BroadcastCruiseLegs(message);
        if (GameAccess.IsServer()) ReceiveCruiseLegs(message);
    }

    internal event Action<SupportResult, int> CruiseReplied;

    internal void ReceiveCruiseLegs(CruiseLegsMessage message)
    {
        GameManager.GetLocalPlayer<Player>(out Player player);
        if (player == null || player.HQ == null || message.FactionName != FactionKey(player.HQ)) return;
        if (message.OwnerId != PlayerIdentity.Of(player)) return;
        bool mine = message.RequestId == pendingWaypoint;
        if (mine)
        {
            pendingWaypoint = -1;
            SupportResult result = (SupportResult)message.Result;
            Status = result == SupportResult.Accepted ? "Waypoint accepted." : SupportWords.Refusal(result);
        }
        ActiveStrikeInfo? known = null;
        for (int i = 0; i < activeStrikes.Count; i++)
            if (activeStrikes[i].RequestId == message.RequestId && activeStrikes[i].ActionId == SupportActionId.Cruise)
                known = activeStrikes[i];
        if (!known.HasValue) { if (mine) CruiseReplied?.Invoke((SupportResult)message.Result, CruiseLegCount(message.RequestId)); return; }
        if (cruiseLegs.Count >= CruiseTasking.MaxStrikes && !cruiseLegs.ContainsKey(message.RequestId))
            cruiseLegs.Clear();
        var mirror = new CruiseLegMirror { Dive = message.Dive, Tti = message.Tti };
        int legs = Math.Min((int)message.LegCount, StrikeBallistics.MaxLegs);
        if (message.X != null && message.Z != null)
            for (int i = 0; i < legs && i < message.X.Length && i < message.Z.Length; i++)
            {
                if (!float.IsFinite(message.X[i]) || !float.IsFinite(message.Z[i])) continue;
                mirror.Legs.Add(new GlobalPosition(message.X[i], 0f, message.Z[i]));
            }
        cruiseLegs[message.RequestId] = mirror;
        if (mine) CruiseReplied?.Invoke((SupportResult)message.Result, mirror.Legs.Count);
        if (float.IsFinite(message.Tti) && message.Tti > 0f)
        {
            SupportActionDefinition def = catalog != null ? catalog.Find(SupportActionId.Cruise) : null;
            float linger = Math.Max(0f, known.Value.ExpiryTime - known.Value.ImpactTime);
            RegisterActiveStrike(known.Value.RequestId, known.Value.ActionId, known.Value.Target,
                known.Value.Radius, message.Tti, def != null ? def.Name : "CRUISE", linger);
        }
    }

    internal bool CameraTargetAvailable => ObservationState.Available;
    internal bool CameraTargetHasMark => ObservationState.Available && ObservationState.TryGet(out _);
    internal bool CameraTargetCanCapture => ObservationState.CanCapture;
    internal bool CameraTargetCanCallAtMark => ArmedAction.HasValue && !pending && CameraTargetHasMark;

    internal string CameraTargetArmedActionName
    {
        get
        {
            if (!ArmedAction.HasValue) return null;
            SupportActionDefinition definition = catalog != null ? catalog.Find(ArmedAction.Value) : null;
            return definition != null ? definition.Name : ArmedAction.Value.ToString();
        }
    }

    internal ObservationPoint CameraTargetMark => ObservationState.TryGet(out ObservationPoint point) ? point : default;

    internal float CameraTargetAgeSeconds =>
        ObservationState.TryGet(out ObservationPoint point) ? Mathf.Max(0f, Time.unscaledTime - point.RecordedAt) : 0f;

    internal bool CaptureCameraTarget() => ObservationState.Capture();
    internal void ClearCameraTarget() => ObservationState.Clear();

    internal bool CallAtCameraMark()
    {
        if (!CameraTargetCanCallAtMark) return false;
        RequestAtMark();
        return true;
    }

    private static string FactionKey(FactionHQ hq)
    {
        string name = hq != null && hq.faction != null && !string.IsNullOrEmpty(hq.faction.factionName)
            ? hq.faction.factionName.ToUpperInvariant()
            : "UNKNOWN ACTOR";
        return name.Length <= 24 ? name : name.Substring(0, 24);
    }
}
