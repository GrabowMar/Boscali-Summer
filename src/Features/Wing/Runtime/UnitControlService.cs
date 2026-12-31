using System;
using System.Collections.Generic;
using Mirage;
using NuclearOption.MissionEditorScripts;
using NuclearOption.Networking;
using Rewired;
using UnityEngine;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Presentation;

namespace BoscaliSummer.Features.Wing.Runtime;

/// <summary>
/// Central scene-scoped coordinator for Boscali Summer's unified unit possession feature.
/// Implements <see cref="UnitControlState.IHandler"/>, coordinates <see cref="GroundVehicleDriver"/>,
/// <see cref="ShipDriver"/>, <see cref="EmplacementDriver"/>, <see cref="AircraftPossessionBridge"/>,
/// <see cref="TurretWeaponController"/>, <see cref="HomeAircraftHoldController"/>, <see cref="KillCreditTracker"/>,
/// <see cref="UnitControlNet"/>, and drives <see cref="UnitControlPresenter"/> (including the satellite unit switch).
/// </summary>
internal sealed class UnitControlService : BoscaliSummer.Core.Lifecycle.ITickRunner, BoscaliSummer.Core.Lifecycle.IFixedTickRunner, ISceneService, UnitControlState.IHandler
{
    public static UnitControlService Instance { get; private set; }

    private UnitControlSettings settings;
    private UnitControlNet net;

    private readonly UnitControlLeaseBook leaseBook = new UnitControlLeaseBook();
    private readonly Dictionary<uint, string> remoteMirrorPossessors = new Dictionary<uint, string>(16);
    private readonly Dictionary<uint, SurfaceControlInput> serverRemoteInputs = new Dictionary<uint, SurfaceControlInput>(16);
    // Who to tell about hits: the host runs them for a joined pilot's possessed unit.
    private readonly Dictionary<uint, INetworkPlayer> remoteHolders = new Dictionary<uint, INetworkPlayer>(8);
    private readonly Core.Net.SenderThrottle hitThrottle = new Core.Net.SenderThrottle();
    private readonly List<UnitControlLease> scratchExpiredLeases = new List<UnitControlLease>(8);
    private readonly List<uint> scratchLeaseUnitIds = new List<uint>(16);
    private readonly List<uint> scratchRemoteInputIds = new List<uint>(16);

    internal readonly GroundVehicleDriver Ground = new GroundVehicleDriver();
    internal readonly ShipDriver Ships = new ShipDriver();
    internal readonly EmplacementDriver Emplacements = new EmplacementDriver();
    internal readonly TurretWeaponController Weapons = new TurretWeaponController();
    internal readonly HomeAircraftHoldController HomeAircraft = new HomeAircraftHoldController();
    internal readonly KillCreditTracker KillCredit = new KillCreditTracker();
    internal readonly OnFootController OnFoot = new OnFootController();

    // Local player active possession state
    private Unit localControlledUnit;
    private UnitControlKind localControlledKind;
    private uint localControlledId;
    private Unit pendingTransitionTarget;
    private bool localLeaseConfirmed;
    private Unit cachedStorageUnit;
    private UnitStorage cachedUnitStorage;

    // Input & telemetry state (reusable, zero alloc!)
    private readonly UnitHudSnapshot hudSnapshot = new UnitHudSnapshot();
    private SurfaceControlInput localInput;
    private bool localBothThrottleKeys;
    private bool localHandbrakeHeld;
    private bool localCruiseToggle;
    private float localCruiseStep;
    private uint ex3InputSeq;
    private uint lockedTargetId;
    private float statusBannerUntil;
    private float nextWaterLook;
    private bool deepWaterAhead;
    private uint deliveredId;
    private float deliveredUntil;
    private float menuOpenedAt, packHeldFor, nextAutoPack;
    private bool menuKeyDown, triggerHeldBack;
    private Unit nextUnit;
    private readonly HashSet<uint> hopped = new HashSet<uint>();

    // A lost unit: the view stays on its wreck until then, and the next unit is looked for from there.
    private const string LostReason = "UNIT DESTROYED";
    private float wreckUntil;
    private FactionHQ wreckHq;
    private GlobalPosition wreckAt;
    private uint wreckId;
    private string statusBannerText = string.Empty;
    private float hitmarkerTimer;
    private bool hitmarkerIsKill;
    private float lastHitmarkerSoundTime;
    private float hitDirectionTimer;
    private float hitDirectionBearingDeg;
    private float nextPruneTime;
    private bool exiting, gameMasterHold;
    private bool enabledCached, autonomousPdCached = true, ballisticLeadCached = true;

    // Local session existence tracked independently of unit.disabled so dead/destroyed teardown ALWAYS runs!
    private bool HasLocalSession => localControlledId != 0u || localControlledKind != UnitControlKind.None || localControlledUnit != null;
    private bool HasLocalSurfaceSession => HasLocalSession && localControlledKind != UnitControlKind.Aircraft && localControlledKind != UnitControlKind.None;
    internal bool HasActiveSurfaceSession => HasLocalSurfaceSession;
    internal bool HoldsWreck => wreckUntil > 0f;
    internal bool IsExiting => exiting;

    // UnitControlState.IHandler properties
    public bool Available => settings != null && enabledCached && MissionProfile.AllowsModule("unit-control");

    public bool IsPossessing => localControlledUnit != null && !localControlledUnit.disabled;

    public bool IsPossessingSurfaceUnit => IsPossessing && localControlledKind != UnitControlKind.Aircraft && localControlledKind != UnitControlKind.None;

    public bool IsTransitioning
    {
        get
        {
            UnitControlPresenter p = UnitControlPresenter.Instance;
            return p != null && p.IsTransitioning;
        }
    }

    public bool IsFireControlMapActive => IsPossessingSurfaceUnit && Weapons.IsFireControlMapActive(localControlledId);

    public Unit ControlledUnit => localControlledUnit != null && !localControlledUnit.disabled ? localControlledUnit : null;

    public PersistentID ControlledId => IsPossessing ? localControlledUnit.persistentID : PersistentID.None;

    public UnitControlKind ControlledKind => IsPossessing ? localControlledKind : UnitControlKind.None;

    public string ControlledName => IsPossessing ? (localControlledUnit.unitName ?? string.Empty) : string.Empty;

    public bool AutonomousPointDefenseEnabled => autonomousPdCached;

    public void Configure(UnitControlSettings cfg, UnitControlNet netService)
    {
        UnhookSettings();
        settings = cfg;
        RefreshCachedSettings();
        if (settings != null)
        {
            settings.Enabled.SettingChanged += OnHotSettingChanged;
            settings.AutonomousPointDefense.SettingChanged += OnHotSettingChanged;
            settings.BallisticLeadAssist.SettingChanged += OnHotSettingChanged;
        }
        net = netService;
        Instance = this;
        UnitControlState.Bind(this);
        OnFootState.Bind(OnFoot);
    }

    private void OnHotSettingChanged(object sender, EventArgs e) => RefreshCachedSettings();

    private void RefreshCachedSettings()
    {
        enabledCached = settings != null && settings.Enabled.Value;
        autonomousPdCached = settings == null || settings.AutonomousPointDefense.Value;
        ballisticLeadCached = settings == null || settings.BallisticLeadAssist.Value;
    }

    private void UnhookSettings()
    {
        if (settings == null) return;
        settings.Enabled.SettingChanged -= OnHotSettingChanged;
        settings.AutonomousPointDefense.SettingChanged -= OnHotSettingChanged;
        settings.BallisticLeadAssist.SettingChanged -= OnHotSettingChanged;
    }

    public void Teardown()
    {
        ForceCleanupAll("teardown");
        OnFoot.End();
        OnFootState.Unbind(OnFoot);
        UnitControlState.Unbind();
        HomeAircraft.Reset();
        UnhookSettings();
        if (ReferenceEquals(Instance, this)) Instance = null;
        settings = null;
        enabledCached = false;
        autonomousPdCached = ballisticLeadCached = true;
        net = null;
    }

    public void ResetForScene()
    {
        ForceCleanupAll("scene-reset");
        OnFoot.End();
        if (net != null) net.ResetForScene();
        UnitControlPresenter p = UnitControlPresenter.Instance;
        if (p != null) p.ResetForScene();
        UnitControlState.ResetForScene();
    }

    // ──────────────────────────────────────────────────────────────────────────
    // UnitControlState.IHandler implementation
    // ──────────────────────────────────────────────────────────────────────────

    public bool IsUnitPossessed(PersistentID id)
    {
        if (!id.IsValid) return false;
        uint raw = id.Id;
        if (localControlledId == raw && localControlledUnit != null && !localControlledUnit.disabled)
            return true;
        if (GameAccess.IsServer())
            return leaseBook.IsUnitPossessed(raw);
        return remoteMirrorPossessors.ContainsKey(raw);
    }

    public bool IsWeaponChosen(Weapon weapon) => Weapons.IsChosen(weapon);

    public string GetPossessorName(PersistentID id)
    {
        if (!id.IsValid) return string.Empty;
        uint raw = id.Id;
        if (GameAccess.IsServer())
        {
            string name = leaseBook.GetPossessorName(raw);
            return name ?? string.Empty;
        }
        return remoteMirrorPossessors.TryGetValue(raw, out string mirrored) ? (mirrored ?? string.Empty) : string.Empty;
    }

    public bool TryGetMapAction(Unit unit, out UnitControlAction action)
    {
        if (!Available || unit == null || unit.disabled || !unit.persistentID.IsValid)
        {
            action = UnitControlAction.Unavailable();
            return false;
        }

        if (IsPossessing && unit == localControlledUnit)
        {
            action = new UnitControlAction(true, true, localControlledKind, "RELEASE CONTROL");
            return true;
        }

        if (!EvaluateEligibility(unit, out UnitControlKind kind, out string reason))
        {
            action = UnitControlAction.Unavailable(reason);
            return false;
        }

        string label = FormatActionLabel(unit, kind);
        action = new UnitControlAction(true, false, kind, label);
        return true;
    }

    public bool RequestPossess(Unit unit)
    {
        if (!Available || unit == null || unit.disabled || !unit.persistentID.IsValid)
            return false;

        if (IsPossessing && unit == localControlledUnit)
            return true;

        if (!EvaluateEligibility(unit, out UnitControlKind kind, out string reason))
        {
            if (!string.IsNullOrEmpty(reason))
                HudBus.Notice("unit-control", HudTone.Caution, "UNABLE TO POSSESS", reason);
            return false;
        }

        // Taking a unit from the map during the moment on a wreck ends that moment.
        if (wreckUntil > 0f)
        {
            wreckUntil = 0f;
            UnitControlState.SetTransitioning(false);
        }

        if (!GameManager.GetLocalPlayer<NuclearOption.Networking.Player>(out NuclearOption.Networking.Player localPlayer) || localPlayer == null)
            return false;

        // Aircraft / Drone possession path (Host/SP live takeover)
        if (kind == UnitControlKind.Aircraft)
        {
            return BeginAircraftPossession((Aircraft)unit, localPlayer);
        }

        // Surface unit possession (GroundVehicle, Ship, Emplacement)
        return BeginSurfacePossession(unit, kind, localPlayer);
    }

    public UnitOrderProblem OrderProblem(UnitDefinition unit, Airbase at)
    {
        if (!GameAccess.IsServer() && (net == null || !net.CanSendClientRequests())) return UnitOrderProblem.SwitchedOff;
        return GameManager.GetLocalPlayer<NuclearOption.Networking.Player>(out NuclearOption.Networking.Player player)
            ? UnitDelivery.Check(unit, at, player, settings) : UnitOrderProblem.NotHere;
    }

    public UnitOrderProblem OrderUnit(UnitDefinition unit, Airbase at)
    {
        UnitOrderProblem problem = OrderProblem(unit, at);
        if (problem != UnitOrderProblem.None) return problem;
        if (GameAccess.IsServer())
        {
            GameManager.GetLocalPlayer<NuclearOption.Networking.Player>(out NuclearOption.Networking.Player player);
            problem = UnitDelivery.Buy(unit, at, player, settings, out Unit bought);
            if (problem == UnitOrderProblem.None) Await(bought.persistentID.Id);
            return problem;
        }
        int? index = ((INetworkDefinition)unit).LookupIndex;
        if (!index.HasValue) return UnitOrderProblem.NotHere;
        net.SendRequest(UnitControlNetAction.OrderUnit, at.NetId, default, (uint)index.Value);
        return problem;
    }

    private void Await(uint unitId)
    {
        deliveredId = unitId;
        deliveredUntil = Time.unscaledTime + 15f;
    }

    // A bought unit reaches a joined player's game a moment after the word that it is there.
    private void TakeDelivery(float now)
    {
        if (deliveredId == 0u) return;
        if (UnitRegistry.TryGetUnit(new PersistentID { Id = deliveredId }, out Unit unit) && unit != null)
        {
            deliveredId = 0u;
            RequestPossess(unit);
        }
        else if (now >= deliveredUntil) deliveredId = 0u;
    }

    public void ReleaseControl(string reason = null)
    {
        if (exiting) return;
        bool skipAnim = string.Equals(reason, "teardown", StringComparison.Ordinal) ||
                        string.Equals(reason, "scene-reset", StringComparison.Ordinal) ||
                        string.Equals(reason, "select-aircraft", StringComparison.Ordinal) ||
                        string.Equals(reason, "join-menu", StringComparison.Ordinal) ||
                        string.Equals(reason, "join-faction", StringComparison.Ordinal) ||
                        string.Equals(reason, "switch-to-aircraft", StringComparison.Ordinal) ||
                        string.Equals(reason, "external-drone", StringComparison.Ordinal) ||
                        string.Equals(reason, "game-master", StringComparison.Ordinal);
        if (wreckUntil > 0f)
        {
            EndWreckView(hop: false, skipAnim);
            return;
        }
        if (!HasLocalSession && pendingTransitionTarget == null) return;

        exiting = true;
        try
        {
            Unit releasingUnit = localControlledUnit;
            uint releasingId = localControlledId;
            bool wasPending = pendingTransitionTarget != null;
            bool wasSurface = HasLocalSurfaceSession ||
                              (pendingTransitionTarget != null && !(pendingTransitionTarget is Aircraft));

            if (pendingTransitionTarget != null)
            {
                pendingTransitionTarget = null;
                UnitControlPresenter pres = UnitControlPresenter.Instance;
                if (pres != null) pres.CancelTransition();
            }

            if (releasingUnit != null)
                UnsubscribeUnitLifecycle(releasingUnit);

            // Release server lease / send client release message
            if (releasingId != 0u)
            {
                Ex3ControlState.OnRelease(releasingId);
                if (GameAccess.IsServer())
                {
                    if (GameManager.GetLocalPlayer<NuclearOption.Networking.Player>(out NuclearOption.Networking.Player localPlayer) && localPlayer != null)
                        ReleaseServerLease(releasingId, PlayerIdOf(localPlayer));
                    else
                        ReleaseServerLease(releasingId, 0);
                }
                else
                {
                    if (net != null) net.SendRequest(UnitControlNetAction.Release, releasingId);
                    Weapons.Detach(releasingId);
                    remoteMirrorPossessors.Remove(releasingId);
                }
            }

            localControlledUnit = null;
            localControlledKind = UnitControlKind.None;
            localControlledId = 0u;
            localLeaseConfirmed = false;
            ex3InputSeq = 0u;
            cachedStorageUnit = null;
            cachedUnitStorage = null;
            lockedTargetId = 0u;
            hudSnapshot.Clear();
            UnitControlState.SetFireControlMapActive(false);

            // Climbed in on foot: climb out on foot beside it. Leaving for good (a new aircraft, the menus) ends the walk.
            bool dismount = wasSurface && OnFoot.Active && !skipAnim;
            if (skipAnim && OnFoot.Active) OnFoot.End();

            // A lost unit keeps the view on its wreck for a moment; the aircraft hold and the HUD suppression stay meanwhile.
            UnitControlPresenter presenter = UnitControlPresenter.Instance;
            if (!dismount && wasSurface && !wasPending && !skipAnim && reason == LostReason && releasingUnit != null &&
                presenter != null && presenter.HoldWreck(releasingUnit))
            {
                wreckUntil = Time.unscaledTime + UnitControlCameraState.WreckSeconds;
                wreckHq = releasingUnit.NetworkHQ;
                wreckAt = releasingUnit.GlobalPosition();
                wreckId = releasingId;
                UnitControlState.SetTransitioning(true);
                return;
            }

            if (dismount)
            {
                if (presenter != null) presenter.DetachSurfaceUnit(null, false, () => OnFoot.Dismount(releasingUnit));
                else OnFoot.Dismount(releasingUnit);
                HomeAircraft.End();
            }
            else if (wasSurface) ReturnCamera(skipAnim);
            else HomeAircraft.End();

            if (!skipAnim && !string.IsNullOrEmpty(reason) && reason != "user")
                ShowStatusBanner(reason.ToUpperInvariant(), 2.5f);
        }
        finally
        {
            exiting = false;
        }
    }

    /// <summary>Back to the held aircraft, swooping there when allowed, or to the map when there is none.</summary>
    private void ReturnCamera(bool skipAnim)
    {
        // The game master's view takes the camera back itself; the aircraft stays held.
        if (UnitControlState.GameMaster && !skipAnim)
        {
            if (UnitControlPresenter.Instance != null) UnitControlPresenter.Instance.DetachSurfaceUnit(null, false, null);
            return;
        }
        Aircraft returnAircraft = HomeAircraft.HomeAircraft;
        bool animateBack = !skipAnim && returnAircraft != null &&
                           settings != null && settings.SwitchTransitionAnimation.Value &&
                           !Application.isBatchMode;

        UnitControlPresenter presenter = UnitControlPresenter.Instance;
        if (presenter != null)
            presenter.DetachSurfaceUnit(returnAircraft, animateBack, () => FinishReturnCamera(returnAircraft, skipAnim));
        else
            FinishReturnCamera(returnAircraft, skipAnim);

        if (!animateBack)
            HomeAircraft.End();
    }

    /// <summary>
    /// After the moment on the wreck: with an aircraft to go back to, back to it; without one, into the nearest armed friendly
    /// unit, so a player on the ground stays in the fight; otherwise the map.
    /// </summary>
    private void EndWreckView(bool hop, bool skipAnim)
    {
        wreckUntil = 0f;
        UnitControlState.SetTransitioning(false);
        Unit next = hop && !UnitControlState.GameMaster && HomeAircraft.HomeAircraft == null ? FindOtherUnit(wreckHq, wreckAt, wreckId, nearestArmed: true, 3000f) : null;
        wreckHq = null;
        if (next == null || !RequestPossess(next)) ReturnCamera(skipAnim);
    }

    public void HoldHomeAircraft(bool on)
    {
        gameMasterHold = on && Available;
        if (!on && (HasLocalSurfaceSession || IsTransitioning)) return; // the unit they drive by now needs it held
        HomeAircraft.End();
        if (gameMasterHold && GameManager.GetLocalAircraft(out Aircraft mine)) HomeAircraft.Begin(mine);
    }

    public bool IsHeldBy(PersistentID id, NuclearOption.Networking.Player player) =>
        id.IsValid && leaseBook.TryGetLeaseByUnit(id.Id, out UnitControlLease lease) && lease.PlayerId == PlayerIdOf(player);

    public bool HoldsAnother(PersistentID id, NuclearOption.Networking.Player player) =>
        leaseBook.TryGetLeaseByPlayer(PlayerIdOf(player), out UnitControlLease lease) && lease.UnitId != id.Id;

    public void ShowBeast(BeastHud beast)
    {
        if (UnitControlPresenter.Instance != null) UnitControlPresenter.Instance.ShowBeast(beast, HomeAircraft.Status);
    }

    public void ReturnHomeAircraft()
    {
        HoldHomeAircraft(false);
        if (GameAccess.IsServer() && GameManager.GetLocalPlayer<NuclearOption.Networking.Player>(out NuclearOption.Networking.Player player) && player != null)
            AircraftPossessionBridge.DetachAndReturnAircraftToAi(player.Aircraft, player);
    }

    public void NotifyExternalControlEntered(string owner)
    {
        // Mutual exclusion with DronePilot: cleanly release surface possession without fighting cameras
        if (IsPossessingSurfaceUnit || pendingTransitionTarget != null)
            ReleaseControl("external-" + (owner ?? "other"));
    }

    public bool TryConsumeFireControlMapClick(GlobalPosition worldPos, Unit clickedUnit)
    {
        if (!IsFireControlMapActive || localControlledId == 0u)
            return false;

        if (GameAccess.IsServer())
        {
            if (Weapons.SetFireControlTarget(localControlledId, worldPos, clickedUnit, out string fb))
                ShowStatusBanner(fb, 2.5f);
        }
        else if (net != null)
        {
            uint targetId = clickedUnit != null && !clickedUnit.disabled ? clickedUnit.persistentID.Id : 0u;
            net.SendRequest(UnitControlNetAction.SetFireControlTarget, localControlledId, worldPos, targetId);
            Weapons.SetFireControlTarget(localControlledId, worldPos, clickedUnit, out string fb);
            ShowStatusBanner(fb, 2.5f);
        }
        return true;
    }

    public bool IsDirectControlKeyActive()
    {
        if (!Available) return false;
        if (settings != null && Input.GetKeyDown(settings.PossessSelectedKey.Value))
            return true;
        return IsPossessingSurfaceUnit || IsTransitioning;
    }

    // ──────────────────────────────────────────────────────────────────────────
    // Possession entry flows (with the satellite unit switch)
    // ──────────────────────────────────────────────────────────────────────────

    private bool BeginAircraftPossession(Aircraft target, NuclearOption.Networking.Player localPlayer)
    {
        if (!AircraftPossessionBridge.CanPossess(target, localPlayer, out string reason))
        {
            HudBus.Notice("unit-control", HudTone.Caution, "UNABLE TO FLY", reason);
            return false;
        }

        // Capture origin BEFORE releasing any active surface session so the aerial swoop launches smoothly from it!
        bool fromMap = DynamicMap.mapMaximized;
        Unit fromUnit = HasLocalSurfaceSession && localControlledUnit != null ? localControlledUnit : localPlayer.Aircraft;

        // Release any active surface unit cleanly without popping DynamicMap or competing return swoop
        if (HasLocalSurfaceSession)
            ReleaseControl("switch-to-aircraft");

        UnitControlState.NotifyLocalPossessionEntered(UnitControlKind.Aircraft);

        UnitControlPresenter presenter = !Application.isBatchMode ? UnitControlPresenter.Instance : null;

        if (presenter != null && settings != null && settings.SwitchTransitionAnimation.Value)
        {
            pendingTransitionTarget = target;
            // Nobody flies the old aircraft while the camera is on its way.
            if (settings.HoldOwnAircraftOnPossess.Value && localPlayer.Aircraft != null && !HomeAircraft.IsActive)
                HomeAircraft.Begin(localPlayer.Aircraft);
            presenter.BeginTransition(
                fromUnit,
                target,
                fromMap,
                target.unitName ?? "AIRCRAFT",
                SurfaceUnitKind.Aircraft,
                onTouchdown: () =>
                {
                    pendingTransitionTarget = null;
                    HomeAircraft.End();
                    if (target != null && !target.disabled &&
                        GameManager.GetLocalPlayer<NuclearOption.Networking.Player>(out NuclearOption.Networking.Player p) && p != null)
                    {
                        if (AircraftPossessionBridge.TryTakeOverAircraft(target, p, out string msg))
                            HudBus.Notice("unit-control", HudTone.Ready, msg);
                        else
                            HudBus.Notice("unit-control", HudTone.Warning, "TAKEOVER FAILED", msg);
                    }
                },
                onCancelled: () =>
                {
                    pendingTransitionTarget = null;
                    HomeAircraft.End();
                });
            return true;
        }

        if (AircraftPossessionBridge.TryTakeOverAircraft(target, localPlayer, out string immediateMsg))
        {
            HudBus.Notice("unit-control", HudTone.Ready, immediateMsg);
            return true;
        }

        HudBus.Notice("unit-control", HudTone.Warning, "TAKEOVER FAILED", immediateMsg);
        return false;
    }

    private bool BeginSurfacePossession(Unit unit, UnitControlKind kind, NuclearOption.Networking.Player localPlayer)
    {
        if (unit != nextUnit) hopped.Clear();   // picked anew: the NEXT UNIT walk starts over
        bool fromMap = DynamicMap.mapMaximized;
        bool onFoot = OnFoot.Walking;
        Unit previousUnit = IsPossessing ? localControlledUnit : onFoot ? null : localPlayer.Aircraft;
        uint unitId = unit.persistentID.Id;

        // If already possessing another surface unit, clean up previous session before switching
        // (on remote clients, do NOT send a separate Release before RequestPossess — server atomically swaps lease!)
        if (HasLocalSession && localControlledUnit != null && localControlledUnit != unit)
        {
            UnsubscribeUnitLifecycle(localControlledUnit);
            uint prevId = localControlledId;
            Ex3ControlState.OnRelease(prevId);
            if (GameAccess.IsServer())
            {
                ReleaseServerLease(prevId, PlayerIdOf(localPlayer));
            }
            else
            {
                Weapons.Detach(prevId);
                remoteMirrorPossessors.Remove(prevId);
            }
            localControlledUnit = null;
            localControlledId = 0u;
            localControlledKind = UnitControlKind.None;
            cachedStorageUnit = null;
            cachedUnitStorage = null;
            UnitControlState.SetFireControlMapActive(false);
        }

        // Acquire server lease immediately (or send request to host for remote client)
        if (GameAccess.IsServer())
        {
            if (!TryAcquireServerLease(unit, localPlayer, exemptFromDeadman: true, out string denyReason))
            {
                HudBus.Notice("unit-control", HudTone.Caution, "POSSESSION DENIED", denyReason);
                return false;
            }
            localLeaseConfirmed = true;
            if (net != null)
                net.BroadcastLeaseStateToModdedPeers(UnitControlStateMsgKind.LeaseGranted, unitId,
                    PlayerIdOf(localPlayer), PlayerNameOf(localPlayer));
        }
        else
        {
            if (net == null || !net.CanSendClientRequests())
            {
                HudBus.Notice("unit-control", HudTone.Caution, "MULTIPLAYER LINK UNAVAILABLE", "Host must run Boscali Summer");
                return false;
            }
            // Attach local read-only weapon group mirror so HUD/targeting work immediately while server validates lease
            Weapons.Attach(unit, InitialStance());
            net.SendRequest(UnitControlNetAction.RequestPossess, unitId);
            localLeaseConfirmed = false;
        }

        // Notify Aircraft/DronePilot mutual exclusion
        UnitControlState.NotifyLocalPossessionEntered(kind);

        // Hold player's live aircraft in orbit/hover if flying
        if (!OnFoot.Active && settings != null && settings.HoldOwnAircraftOnPossess.Value &&
            localPlayer.Aircraft != null && !localPlayer.Aircraft.disabled && !HomeAircraft.IsActive)
        {
            HomeAircraft.Begin(localPlayer.Aircraft);
        }

        localControlledUnit = unit;
        localControlledKind = kind;
        localControlledId = unitId;
        ex3InputSeq = 0u;
        lockedTargetId = 0u;
        localInput = default;
        localInput.TurretStance = InitialStance();
        SubscribeUnitLifecycle(unit);
        if (!GameAccess.IsServer() && Ex3ControlState.IsEx3(unitId)) Ex3ControlState.OnPossess(unitId);
        if (onFoot) OnFoot.Board(unit);

        Transform opticMount = Weapons.GetPreferredOpticMount(unitId);
        SurfaceUnitKind surfaceKind = ToSurfaceKind(kind);
        UnitControlPresenter presenter = !Application.isBatchMode ? UnitControlPresenter.Instance : null;

        // On foot the unit is right there: a cut (behind the walker's blink), no aerial swoop.
        if (!onFoot && !UnitControlState.GameMaster && presenter != null && settings != null && settings.SwitchTransitionAnimation.Value)
        {
            pendingTransitionTarget = unit;
            presenter.BeginTransition(
                previousUnit,
                unit,
                fromMap,
                unit.unitName ?? FormatActionLabel(unit, kind),
                surfaceKind,
                onTouchdown: () =>
                {
                    pendingTransitionTarget = null;
                    if (localControlledUnit == unit && unit != null && !unit.disabled)
                    {
                        presenter.AttachSurfaceUnit(unit, surfaceKind, Weapons.GetPreferredOpticMount(unitId), enterImmediately: true);
                        ShowStatusBanner(FormatActionLabel(unit, kind) + ": " + (unit.unitName ?? string.Empty), 2.5f);
                    }
                },
                onCancelled: () =>
                {
                    pendingTransitionTarget = null;
                    if (localControlledUnit == unit)
                        ReleaseControl("transition-cancelled");
                });
        }
        else
        {
            if (fromMap)
            {
                DynamicMap map = SceneSingleton<DynamicMap>.i;
                if (map != null) map.Minimize();
            }
            if (presenter != null)
                presenter.AttachSurfaceUnit(unit, surfaceKind, opticMount, enterImmediately: true);
            ShowStatusBanner(FormatActionLabel(unit, kind) + ": " + (unit.unitName ?? string.Empty), 2.5f);
        }

        return true;
    }

    private void FinishReturnCamera(Aircraft returnAircraft, bool skipMapRestore)
    {
        HomeAircraft.End();
        if (skipMapRestore) return;

        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (returnAircraft != null && !returnAircraft.disabled)
        {
            if (cam != null)
            {
                cam.SetFollowingUnit(returnAircraft);
                cam.SwitchState(cam.cockpitState);
            }
            FlightHud.EnableCanvas(true);
            DynamicMap.EnableCanvas(true);
            return;
        }

        if (cam != null)
        {
            cam.SetFollowingUnit(null);
            cam.SwitchState(cam.freeState);
        }

        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map != null && !DynamicMap.mapMaximized)
            map.Maximize();
    }

    // ──────────────────────────────────────────────────────────────────────────
    // Unity Update / FixedUpdate loops (zero LINQ, zero Find*, zero hot allocs)
    // ──────────────────────────────────────────────────────────────────────────

    public void Tick(float dt)
    {
        if (OnFoot.Active && settings != null)
            OnFoot.Tick(this, !IsTypingOrMenuBlocked() && !DynamicMap.mapMaximized, settings.OnFootUseKey.Value, settings.ReleaseControlKey.Value);
        if (!Available) return;

        float now = Time.unscaledTime;

        TakeDelivery(now);

        // Server maintenance: deadman timeouts, kill-credit 15s grace tail, dead-unit pruning
        if (GameAccess.IsServer() && now >= nextPruneTime)
        {
            nextPruneTime = now + 0.25f;
            TickServerMaintenance(now);
            hitThrottle.Prune(Time.unscaledTime);
        }

        // Decay hitmarker / hit-direction feedback timers
        if (hitmarkerTimer > 0f) hitmarkerTimer = Mathf.Max(0f, hitmarkerTimer - Time.unscaledDeltaTime);
        if (hitDirectionTimer > 0f) hitDirectionTimer = Mathf.Max(0f, hitDirectionTimer - Time.unscaledDeltaTime);

        // Watch home aircraft while controlling surface unit OR animating back to it
        HomeAircraft.TickWatch(HasLocalSurfaceSession || IsTransitioning || wreckUntil > 0f || gameMasterHold);

        if (wreckUntil > 0f)
        {
            bool leave = settings != null && !IsTypingOrMenuBlocked() && Input.GetKeyDown(settings.ReleaseControlKey.Value);
            if (leave || now >= wreckUntil) EndWreckView(hop: !leave, skipAnim: false);
            return;
        }

        // Check unit validity (destroyed, disabled, or sling-loaded) BEFORE IsPossessingSurfaceUnit gate!
        if (HasLocalSurfaceSession)
        {
            bool dead = localControlledUnit == null || localControlledUnit.disabled;
            bool slung = !dead && localControlledUnit is GroundVehicle slungVehicle && slungVehicle.IsSlung();
            if (dead || slung)
            {
                ReleaseControl(slung ? "SLING LOADED" : LostReason);
                return;
            }
        }
        else if (pendingTransitionTarget != null && pendingTransitionTarget.disabled)
        {
            ReleaseControl(LostReason);
            return;
        }

        // Check global hotkey PossessSelectedKey (F5) when not typing
        if (!IsTypingOrMenuBlocked() && settings != null)
        {
            if (Input.GetKeyDown(settings.PossessSelectedKey.Value))
            {
                HandlePossessHotkey();
            }
            else if ((HasLocalSurfaceSession || pendingTransitionTarget != null) &&
                     Input.GetKeyDown(settings.ReleaseControlKey.Value))
            {
                // The game's Cancel shares this key: it drops a lock or a fire mission first, and only then leaves the unit.
                if (pendingTransitionTarget != null || !ClearTargets())
                {
                    ReleaseControl("user");
                    return;
                }
            }
        }

        if (!IsPossessingSurfaceUnit)
            return;

        // Sample local controls & forward to local server driver OR 20Hz Mirage stream
        SampleLocalControls(now);
        PushHudSnapshot(now);
    }

    public void FixedTick(float fixedDt)
    {
        if (!Available) return;

        float now = Time.timeSinceLevelLoad;
        float dt = fixedDt;
        bool lead = ballisticLeadCached;
        bool pd = AutonomousPointDefenseEnabled;

        if (!GameAccess.IsServer())
        {
            // A joined pilot: the host fires the unit; this aims their copy and works out lock, lead and range.
            if (IsPossessingSurfaceUnit && localControlledUnit != null)
                Weapons.TickFixed(localControlledId, in localInput, now, lead, pd);
            return;
        }

        // Server drives all possessed ships (local + remote MP leases)
        Ships.TickServerFixed(dt);

        // Server drives weapons/turrets for local host surface unit at 60Hz
        if (IsPossessingSurfaceUnit && localControlledUnit != null && localControlledUnit.LocalSim)
            Weapons.TickFixed(localControlledId, in localInput, now, lead, pd);

        // Server drives weapons/turrets for ALL remote MP leased units at full 60Hz FixedUpdate!
        if (serverRemoteInputs.Count > 0)
        {
            scratchRemoteInputIds.Clear();
            foreach (uint remoteId in serverRemoteInputs.Keys)
                scratchRemoteInputIds.Add(remoteId);

            for (int i = 0; i < scratchRemoteInputIds.Count; i++)
            {
                uint remoteId = scratchRemoteInputIds[i];
                if (remoteId == localControlledId || !leaseBook.IsUnitPossessed(remoteId))
                {
                    serverRemoteInputs.Remove(remoteId);
                    continue;
                }

                if (!serverRemoteInputs.TryGetValue(remoteId, out SurfaceControlInput stored))
                    continue;

                // Convert wire GlobalPosition AimPoint -> server local coordinates each tick (floating-origin safe!)
                if (stored.HasAimPoint)
                {
                    Vector3 localAim = new GlobalPosition(stored.AimPointX, stored.AimPointY, stored.AimPointZ).ToLocalPosition();
                    stored.AimPoint = new Vec3(localAim.x, localAim.y, localAim.z);
                }

                Weapons.TickFixed(remoteId, in stored, now, lead, pd);
            }
        }
    }

    private void SampleLocalControls(float now)
    {
        bool blocked = IsTypingOrMenuBlocked();
        bool mapOpen = DynamicMap.mapMaximized;
        bool transitioning = IsTransitioning;

        Rewired.Player rw = GameManager.playerInput;
        UnitControlPresenter presenter = UnitControlPresenter.Instance;
        bool isEx3 = Ex3ControlState.IsEx3(localControlledId);

        // Fire Control Map toggle (B) works even while map is open!
        if (!blocked && !transitioning && settings != null && Input.GetKeyDown(settings.ToggleFireControlMapKey.Value))
            ToggleFireControlMap();

        if (blocked || transitioning)
        {
            localInput.Throttle = 0f;
            localInput.Steer = 0f;
            localInput.Brake = 0f;
            localInput.FireHeld = false;
            localBothThrottleKeys = false;
            localHandbrakeHeld = false;
            menuKeyDown = false;
            if (presenter != null) presenter.Menu.Cancel();
            if (isEx3)
            {
                Ex3AbilityInput clearEx3 = new Ex3AbilityInput { Seq = ++ex3InputSeq };
                Ex3ControlState.SubmitInput(localControlledId, in clearEx3);
            }
            PushLocalInputToDrivers();
            return;
        }

        // Camera & view controls (only when tactical map is closed)
        if (!mapOpen && presenter != null && settings != null)
        {
            if (Input.GetKeyDown(settings.CycleViewKey.Value) || (rw != null && rw.GetButtonDown("Switch View")))
                presenter.CycleCameraMode();
            bool menuWasOpen = presenter.Menu.IsOpen;
            TickMenu(rw, presenter, now);
            // Leaving or changing units from the menu ends this unit's input at once.
            if (!IsPossessingSurfaceUnit || IsTransitioning) return;
            // A click that picks from the menu is not a shot: the trigger waits until it is let go.
            if (menuWasOpen || presenter.Menu.IsOpen) triggerHeldBack = true;

            // Free Look (right mouse) toggles the sight, but not in a frame it closed the menu.
            if (!menuWasOpen && rw != null && rw.GetButtonDown("Free Look"))
                presenter.ToggleSight();

            if (Input.GetKeyDown(settings.BinocularsKey.Value))
                presenter.ToggleBinoculars();
        }
        else if (presenter != null) presenter.Menu.Cancel();

        // Deploy / cargo toggle (K or vanilla Gear) — gated on !mapOpen so map hotkeys never collide
        bool deployPressed = !mapOpen && ((settings != null && Input.GetKeyDown(settings.ToggleDeployKey.Value)) ||
                             (rw != null && rw.GetButtonDown("Gear")));
        if (deployPressed)
            HandleDeployOrCargoAction();

        // Radar EMCON toggle (J or vanilla Radar) — gated on !mapOpen
        bool radarPressed = !mapOpen && ((settings != null && Input.GetKeyDown(settings.ToggleRadarKey.Value)) ||
                            (rw != null && rw.GetButtonDown("Radar")));
        if (radarPressed)
            HandleRadarEmconAction();

        // Countermeasures (vanilla Countermeasures; intercepted as EX-3 Active Deflector Pulse)
        bool cmPressed = !mapOpen && rw != null && rw.GetButtonDown("Countermeasures");
        if (cmPressed && !isEx3)
            HandleCountermeasureAction(now);

        // Weapon group selection (1-9, 0 = release manual turrets, vanilla Next/Previous Weapon)
        if (!mapOpen)
        {
            HandleWeaponSelectionInput(rw);

            // Cycle unselected turret AI stance on Turret Control button
            if (rw != null && rw.GetButtonDown("Turret Control"))
                CycleTurretStance();
        }
        else if (IsFireControlMapActive && Input.GetKeyDown(KeyCode.Tab))
        {
            bool high = Weapons.ToggleFireControlArc(localControlledId);
            if (!GameAccess.IsServer() && net != null)
                net.SendRequest(UnitControlNetAction.SetFireControlArc, localControlledId, default, high ? 1u : 0u);
            ShowStatusBanner(high ? "FIRE CONTROL: HIGH ARC" : "FIRE CONTROL: LOW ARC", 1.8f);
        }

        // Driving / helm axes (WASD + vanilla Move Longitudinal / Move Lateral)
        float throttle = 0f;
        float steer = 0f;
        bool wHeld = !mapOpen && Input.GetKey(KeyCode.W);
        bool sHeld = !mapOpen && Input.GetKey(KeyCode.S);
        bool aHeld = !mapOpen && Input.GetKey(KeyCode.A);
        bool dHeld = !mapOpen && Input.GetKey(KeyCode.D);

        localBothThrottleKeys = wHeld && sHeld;
        if (!localBothThrottleKeys)
        {
            if (wHeld) throttle += 1f;
            if (sHeld) throttle -= 1f;
        }
        if (dHeld) steer += 1f;
        if (aHeld) steer -= 1f;

        if (!mapOpen && rw != null)
        {
            float axisLong = rw.GetAxis("Move Longitudinal");
            float axisLat = rw.GetAxis("Move Lateral");
            if (Mathf.Abs(axisLong) > Mathf.Abs(throttle)) throttle = Mathf.Clamp(axisLong, -1f, 1f);
            if (Mathf.Abs(axisLat) > Mathf.Abs(steer)) steer = Mathf.Clamp(axisLat, -1f, 1f);
        }

        // Driving off packs a deployed vehicle up, once the throttle is clearly meant.
        bool packs = localControlledKind == UnitControlKind.GroundVehicle && hudSnapshot.CanDeploy && hudSnapshot.IsDeployed &&
                     !hudSnapshot.IsDeployTransitioning && Mathf.Abs(throttle) > 0.5f;
        packHeldFor = packs ? packHeldFor + Time.unscaledDeltaTime : 0f;
        if (packHeldFor > 0.35f && now >= nextAutoPack)
        {
            nextAutoPack = now + 3f;
            HandleDeployOrCargoAction();
        }

        // Space is the game's Fire; the brake is the game's Brake.
        localHandbrakeHeld = !mapOpen && !isEx3 && rw != null && rw.GetButton("Brake");
        localCruiseToggle = !mapOpen && !isEx3 && rw != null && rw.GetButtonDown("Toggle Engine");
        localCruiseStep = 0f;

        // Aim ray & world point query from UnitControlPresenter
        Vector3 aimDir = localControlledUnit.transform.forward;
        Vector3 aimPoint = Vector3.zero;
        bool hasWorldHit = false;
        Unit aimedUnit = null;

        if (presenter != null && presenter.TryGetAimQuery(out _, out Vector3 qDir, out Vector3 qPt, out bool qHit, out Unit qUnit))
        {
            if (qDir.sqrMagnitude > 1e-5f) aimDir = qDir.normalized;
            aimPoint = qPt;
            hasWorldHit = qHit;
            aimedUnit = qUnit;
        }
        else
        {
            CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
            if (cam != null && cam.mainCamera != null)
                aimDir = cam.mainCamera.transform.forward;
        }

        // Target lock / unlock (vanilla Select / Cancel)
        if (!mapOpen && rw != null)
        {
            // Middle mouse locks too, next to the trigger; the game uses it only on the open map.
            if (rw.GetButtonDown("Select") || Input.GetMouseButtonDown(2))
            {
                // Only enemies lock: a friendly under the reticle would get the guns laid on it.
                Unit candidate = aimedUnit != null && !aimedUnit.disabled && aimedUnit != localControlledUnit &&
                                 aimedUnit.NetworkHQ != localControlledUnit.NetworkHQ
                    ? aimedUnit
                    : FindBestLockTargetNearRay(localControlledUnit, aimDir);
                if (candidate != null)
                {
                    lockedTargetId = candidate.persistentID.Id;
                    ShowStatusBanner("LOCKED: " + (candidate.unitName ?? "TARGET"), 1.6f);
                }
            }
            if (rw.GetButtonDown("Cancel") && !(settings != null && Input.GetKeyDown(settings.ReleaseControlKey.Value)))
                ClearTargets();
        }

        // Fire trigger (EX-3 suppresses Rewired "Fire" because it defaults to Space, keeping LMB-only firing)
        bool trigger = isEx3
            ? Input.GetMouseButton(0)
            : ((rw != null && rw.GetButton("Fire")) || Input.GetMouseButton(0));
        if (!trigger) triggerHeldBack = false;
        bool fireHeld = trigger && !triggerHeldBack && !mapOpen && !Cursor.visible;

        if (isEx3)
        {
            bool allowEx3Input = !mapOpen && (presenter == null || !presenter.Menu.IsOpen);
            Ex3ActionFlags ex3Flags = Ex3ActionFlags.None;
            if (allowEx3Input)
            {
                if (Input.GetKey(KeyCode.Space)) ex3Flags |= Ex3ActionFlags.JumpHeld; // not BoostHeld: that lights the jets at once
                if (Input.GetKeyDown(KeyCode.Space)) ex3Flags |= Ex3ActionFlags.JumpPressed;
                if (Input.GetKeyDown(KeyCode.LeftShift)) ex3Flags |= Ex3ActionFlags.DashPressed;
                if (Input.GetKey(KeyCode.LeftControl)) ex3Flags |= Ex3ActionFlags.CrouchHeld;
                if (Input.GetKeyDown(KeyCode.LeftControl)) ex3Flags |= Ex3ActionFlags.SlamPressed;
                if (Input.GetKeyDown(KeyCode.Q)) ex3Flags |= Ex3ActionFlags.HoverTogglePressed;
                if (Input.GetKeyDown(KeyCode.X)) ex3Flags |= Ex3ActionFlags.CruiseTogglePressed;
                if (cmPressed || Input.GetKeyDown(KeyCode.F)) ex3Flags |= Ex3ActionFlags.DeflectorPressed;
            }

            float lookYaw = 0f;
            float lookPitch = 0f;
            if (presenter != null)
            {
                presenter.UpdateCameraTelemetry(out UnitCameraTelemetry camTel);
                lookYaw = camTel.CameraYawDeg;
                lookPitch = camTel.CameraPitchDeg;
            }
            else if (aimDir.sqrMagnitude > 1e-5f)
            {
                lookYaw = Scalar.Wrap360(Mathf.Atan2(aimDir.x, aimDir.z) * Mathf.Rad2Deg);
                lookPitch = Mathf.Asin(Mathf.Clamp(aimDir.y, -1f, 1f)) * Mathf.Rad2Deg;
            }

            Ex3AbilityInput ex3Input = new Ex3AbilityInput
            {
                MoveForward = allowEx3Input ? throttle : 0f,
                MoveRight = allowEx3Input ? steer : 0f,
                LookYawDeg = lookYaw,
                LookPitchDeg = lookPitch,
                AimDir = new Vec3(aimDir.x, aimDir.y, aimDir.z),
                Flags = ex3Flags,
                Seq = ++ex3InputSeq,
            };
            Ex3ControlState.SubmitInput(localControlledId, in ex3Input);
        }

        localInput.Throttle = throttle;
        localInput.Steer = steer;
        localInput.Brake = localHandbrakeHeld ? 1f : 0f;
        localInput.AimDir = new Vec3(aimDir.x, aimDir.y, aimDir.z);
        localInput.AimPoint = new Vec3(aimPoint.x, aimPoint.y, aimPoint.z);
        localInput.HasAimPoint = hasWorldHit;
        localInput.TargetPersistentId = lockedTargetId;
        localInput.SelectedGroupIndex = Weapons.GetSelectedGroupIndex(localControlledId);
        localInput.FireHeld = fireHeld;
        localInput.RippleFire = true;
        localInput.HeadingHoldActive = settings == null || settings.ShipHeadingHold.Value;
        localInput.Seq++;

        PushLocalInputToDrivers();
    }

    /// <summary>
    /// The unit menu opens on the cockpit radial's key or the game's radial button and works like the cockpit radial: hold, point
    /// and let go, or tap to leave it open and click. A second tap or a right click closes it.
    /// </summary>
    private void TickMenu(Rewired.Player rw, UnitControlPresenter presenter, float now)
    {
        UnitRadialMenu menu = presenter.Menu;
        bool held = Input.GetKey(settings.MenuKey) || (rw != null && rw.GetButton("Radial Menu"));
        if (!menu.IsOpen)
        {
            if (held && !menuKeyDown)
            {
                nextUnit = FindOtherUnit(localControlledUnit.NetworkHQ, localControlledUnit.GlobalPosition(), localControlledId, nearestArmed: false, 10000f);
                menu.Open(hudSnapshot, nextUnit != null ? nextUnit.unitName ?? string.Empty : null);
                menuOpenedAt = now;
            }
        }
        else if (Input.GetMouseButtonDown(1)) menu.Cancel();
        else
        {
            if (rw != null) menu.Steer(rw);
            bool letGo = menuKeyDown && !held && now - menuOpenedAt > PlayerSettings.pressDelay;
            if ((letGo || Input.GetMouseButtonDown(0)) && menu.Release(out UnitMenuItem item)) RunMenuItem(item, presenter);
        }
        menuKeyDown = held;
    }

    /// <summary>Drops the lock, else the fire mission; false when there was neither.</summary>
    private bool ClearTargets()
    {
        if (lockedTargetId != 0u)
        {
            lockedTargetId = 0u;
            ShowStatusBanner("TARGET CLEARED", 1.2f);
            return true;
        }
        if (!Weapons.HasFireControlTarget(localControlledId)) return false;
        Weapons.ClearFireControlTarget(localControlledId);
        if (!GameAccess.IsServer() && net != null)
            net.SendRequest(UnitControlNetAction.ClearFireControlTarget, localControlledId);
        ShowStatusBanner("FIRE MISSION CANCELLED", 1.4f);
        return true;
    }

    private void RunMenuItem(UnitMenuItem item, UnitControlPresenter presenter)
    {
        switch (item)
        {
            case UnitMenuItem.View: presenter.CycleCameraMode(); break;
            case UnitMenuItem.Binoculars: presenter.ToggleBinoculars(); break;
            case UnitMenuItem.NightVision: NightVision.Toggle(); break;
            case UnitMenuItem.Turrets: CycleTurretStance(); break;
            case UnitMenuItem.NextUnit:
                if (nextUnit == null) break;
                hopped.Add(localControlledId);
                RequestPossess(nextUnit);
                break;
            case UnitMenuItem.Deploy:
            case UnitMenuItem.Dive:
            case UnitMenuItem.Cargo: HandleDeployOrCargoAction(); break;
            case UnitMenuItem.Radar: HandleRadarEmconAction(); break;
            case UnitMenuItem.FireMap: ToggleFireControlMap(); break;
            case UnitMenuItem.Launch: DroneRailState.Launch(localControlledUnit); break;
            case UnitMenuItem.Load: DroneRailState.NextLoad(localControlledUnit); break;
            case UnitMenuItem.Leave: ReleaseControl("user"); break;
        }
    }

    private void CycleTurretStance()
    {
        localInput.TurretStance = Weapons.CycleUnselectedStance(localControlledId);
        ShowStatusBanner("TURRETS: " + localInput.TurretStance.ToString().ToUpperInvariant(), 1.8f);
    }

    /// <summary>
    /// Another friendly surface unit the player may take: the nearest armed one, or for NEXT UNIT the nearest one not yet
    /// stepped through, so that stepping again and again walks outward through the group and never bounces between two.
    /// </summary>
    private Unit FindOtherUnit(FactionHQ hq, GlobalPosition here, uint skipId, bool nearestArmed, float withinMetres)
    {
        if (hq == null) return null;
        Unit best = null;
        float bestDistance = withinMetres;
        bool passed = false;
        for (int i = 0; i < hq.factionUnits.Count; i++)
        {
            PersistentID id = hq.factionUnits[i];
            if (id.Id == skipId || !UnitRegistry.TryGetUnit(id, out Unit unit) || unit == null || unit.disabled || unit is Aircraft) continue;
            if (nearestArmed && (unit.weaponStations == null || unit.weaponStations.Count == 0)) continue;
            float distance = (unit.GlobalPosition() - here).magnitude;
            if (distance > bestDistance || !EvaluateEligibility(unit, out _, out _)) continue;
            if (!nearestArmed && hopped.Contains(id.Id))
            {
                passed = true;
                continue;
            }
            best = unit;
            bestDistance = distance;
        }
        if (best != null || !passed) return best;
        hopped.Clear();   // all of them seen: start the walk again
        return FindOtherUnit(hq, here, skipId, nearestArmed, withinMetres);
    }

    private void PushLocalInputToDrivers()
    {
        if (localControlledId == 0u) return;

        if (GameAccess.IsServer())
        {
            if (localControlledKind == UnitControlKind.GroundVehicle || Ground.IsControlledId(localControlledId))
            {
                Ground.UpdateInput(localControlledId, in localInput, localHandbrakeHeld, localCruiseToggle, localCruiseStep);
            }
            else if (localControlledKind == UnitControlKind.Ship)
            {
                bool sticky = settings == null || settings.ShipStickyTelegraph.Value;
                bool hdgHold = settings == null || settings.ShipHeadingHold.Value;
                Ships.UpdateInput(localControlledId, in localInput, localBothThrottleKeys, sticky, hdgHold);
            }
        }
        else if (net != null && localLeaseConfirmed)
        {
            net.SendClientInputIfDue(localControlledId, in localInput, localBothThrottleKeys, localHandbrakeHeld, localCruiseToggle);
        }

        localCruiseToggle = false;
        localCruiseStep = 0f;
    }

    private void PushHudSnapshot(float now)
    {
        UnitControlPresenter presenter = UnitControlPresenter.Instance;
        if (presenter == null || localControlledUnit == null) return;

        hudSnapshot.Clear();
        hudSnapshot.Active = true;
        hudSnapshot.UnitPersistentId = localControlledId;
        hudSnapshot.Callsign = localControlledUnit.unitName ?? string.Empty;
        hudSnapshot.UnitTypeName = localControlledUnit.definition != null ? (localControlledUnit.definition.unitName ?? string.Empty) : string.Empty;
        hudSnapshot.Kind = ToSurfaceKind(localControlledKind);
        hudSnapshot.HullHealth01 = EstimateHullHealth01(localControlledUnit);
        hudSnapshot.IsDisabled = localControlledUnit.disabled;

        Vector3 fwd = localControlledUnit.transform.forward;
        hudSnapshot.HeadingDeg = Vec3.HeadingDeg(new Vec3(fwd.x, 0f, fwd.z));

        if (GameAccess.IsServer())
        {
            if (localControlledKind == UnitControlKind.GroundVehicle)
                Ground.FillTelemetry(localControlledId, hudSnapshot);
            else if (localControlledKind == UnitControlKind.Ship)
                Ships.FillTelemetry(localControlledId, hudSnapshot);
            else if (localControlledKind == UnitControlKind.Emplacement)
            {
                if (Emplacements.IsControlledId(localControlledId))
                {
                    Emplacements.FillTelemetry(localControlledId, hudSnapshot);
                }
                else if (Ground.IsControlledId(localControlledId))
                {
                    Ground.FillTelemetry(localControlledId, hudSnapshot);
                    hudSnapshot.SpeedMps = 0f;
                    hudSnapshot.MaxSpeedMps = 0f;
                    hudSnapshot.CanDeploy = false;
                    hudSnapshot.IsDeployed = true;
                }
            }
        }
        else
        {
            FillRemoteClientFallbackTelemetry(localControlledUnit, localControlledKind, hudSnapshot);
        }
        hudSnapshot.CanLaunchDrone = DroneRailState.IsLauncher(localControlledUnit);

        Weapons.FillHudSnapshot(localControlledId, hudSnapshot, AutonomousPointDefenseEnabled, now);

        presenter.UpdateCameraTelemetry(out hudSnapshot.Camera);

        hudSnapshot.HitmarkerTimer = hitmarkerTimer;
        hudSnapshot.HitmarkerIsKill = hitmarkerIsKill;
        hudSnapshot.HitDirectionTimer = hitDirectionTimer;
        hudSnapshot.HitDirectionBearingDeg = hitDirectionBearingDeg;

        if (now < statusBannerUntil && !string.IsNullOrEmpty(statusBannerText))
            hudSnapshot.StatusBanner = statusBannerText;
        if (SubmarineState.Read(localControlledUnit, out SubmarineReading boat))
        {
            hudSnapshot.CanDive = true;
            hudSnapshot.IsDived = boat.Dived;
            hudSnapshot.GoesUp = boat.GoesUp;
            hudSnapshot.KeelDepthMeters = boat.KeelDepth;
            if (string.IsNullOrEmpty(hudSnapshot.StatusBanner) && boat.Notice != null) hudSnapshot.StatusBanner = boat.Notice;
        }
        if (DeepWaterAhead(now)) hudSnapshot.StatusBanner = "DEEP WATER AHEAD";

        hudSnapshot.HomeAircraft = HomeAircraft.Status;
        hudSnapshot.HomeAircraftLabel = UnitHudSnapshot.FormatHomeAircraftLabel(hudSnapshot.HomeAircraft);
        hudSnapshot.PossessorName = GetPossessorName(localControlledUnit.persistentID);

        presenter.UpdateSnapshot(hudSnapshot, Weapons.GetSelectedWeapon(localControlledId));
    }

    // ──────────────────────────────────────────────────────────────────────────
    // Actions & Hotkeys
    // ──────────────────────────────────────────────────────────────────────────

    private void HandlePossessHotkey()
    {
        if (IsPossessingSurfaceUnit || pendingTransitionTarget != null)
        {
            ReleaseControl("user");
            return;
        }

        // Priority 1: single selected icon on DynamicMap
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map != null && map.selectedIcons != null && map.selectedIcons.Count == 1 &&
            map.selectedIcons[0] is UnitMapIcon unitIcon && unitIcon != null && unitIcon.unit != null)
        {
            RequestPossess(unitIcon.unit);
            return;
        }

        // Priority 2: camera following unit (when spectating/orbiting a friendly unit)
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cam != null && cam.followingUnit != null)
        {
            if (TryGetMapAction(cam.followingUnit, out UnitControlAction act) && act.Available && !act.IsRelease)
                RequestPossess(cam.followingUnit);
        }
    }

    private void ToggleFireControlMap()
    {
        if (!IsPossessingSurfaceUnit || localControlledId == 0u) return;

        bool next = !Weapons.IsFireControlMapActive(localControlledId);
        if (next && !Weapons.SupportsFireControlMap(localControlledId))
        {
            ShowStatusBanner("NO INDIRECT FIRE WEAPONS", 1.8f);
            return;
        }

        if (Weapons.SetFireControlMapActive(localControlledId, next))
        {
            UnitControlState.SetFireControlMapActive(next);
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            if (map != null)
            {
                if (next && !DynamicMap.mapMaximized) map.Maximize();
                else if (!next && DynamicMap.mapMaximized) map.Minimize();
            }
            ShowStatusBanner(next ? "FIRE CONTROL MAP: CLICK TARGET" : "FIRE CONTROL CLOSED", 2.0f);
        }
    }

    private void HandleDeployOrCargoAction()
    {
        if (localControlledId == 0u) return;

        if (SubmarineState.Read(localControlledUnit, out SubmarineReading boat))
        {
            if (GameAccess.IsServer()) ShowStatusBanner(SubmarineState.Order(localControlledUnit, !boat.GoesUp), 2.2f);
            else if (net != null) net.SendRequest(UnitControlNetAction.Dive, localControlledId, default, boat.GoesUp ? 0u : 1u);
            return;
        }

        if (localControlledKind == UnitControlKind.Ship)
        {
            if (GameAccess.IsServer())
            {
                Ships.TryDeployCargo(localControlledId, out string msg);
                if (!string.IsNullOrEmpty(msg)) ShowStatusBanner(msg, 2.2f);
            }
            else if (net != null)
            {
                net.SendRequest(UnitControlNetAction.DeployCargo, localControlledId);
                ShowStatusBanner("CARGO DEPLOY REQUESTED", 1.8f);
            }
            return;
        }

        if (localControlledKind == UnitControlKind.GroundVehicle || Ground.IsControlledId(localControlledId))
        {
            if (GameAccess.IsServer())
            {
                Ground.TryToggleDeploy(localControlledId, out _, out string msg);
                if (!string.IsNullOrEmpty(msg)) ShowStatusBanner(msg, 2.2f);
            }
            else if (net != null)
            {
                net.SendRequest(UnitControlNetAction.ToggleDeploy, localControlledId);
            }
        }
    }

    private void HandleRadarEmconAction()
    {
        if (localControlledId == 0u) return;

        if (GameAccess.IsServer())
        {
            Weapons.TryToggleRadarEmcon(localControlledId, out _, out string msg);
            if (!string.IsNullOrEmpty(msg)) ShowStatusBanner(msg, 2.0f);
        }
        else if (net != null)
        {
            net.SendRequest(UnitControlNetAction.ToggleRadar, localControlledId);
        }
    }

    private void HandleCountermeasureAction(float now)
    {
        if (localControlledId == 0u) return;

        if (GameAccess.IsServer())
        {
            if (Weapons.TryTriggerCountermeasures(localControlledId, now, out string msg) && !string.IsNullOrEmpty(msg))
                ShowStatusBanner(msg, 1.5f);
        }
        else if (net != null)
        {
            net.SendRequest(UnitControlNetAction.TriggerCountermeasure, localControlledId);
        }
    }

    private void HandleWeaponSelectionInput(Rewired.Player rw)
    {
        int groupCount = Weapons.GetGroupCount(localControlledId);
        if (groupCount <= 0) return;

        bool changed = false;
        if (rw != null && rw.GetButtonDown("Next Weapon"))
            changed = Weapons.CycleGroup(localControlledId, 1) >= 0;
        else if (rw != null && rw.GetButtonDown("Previous Weapon"))
            changed = Weapons.CycleGroup(localControlledId, -1) >= 0;

        if (!changed && Input.GetKeyDown(KeyCode.Alpha0))
        {
            changed = Weapons.SelectGroup(localControlledId, -1);
            ShowStatusBanner("MANUAL TURRETS RELEASED TO AI", 1.8f);
        }

        if (!changed)
        {
            int maxKey = Math.Min(groupCount, 9);
            for (int i = 0; i < maxKey; i++)
            {
                if (Input.GetKeyDown((KeyCode)((int)KeyCode.Alpha1 + i)))
                {
                    changed = Weapons.SelectGroup(localControlledId, i);
                    break;
                }
            }
        }

        if (changed)
        {
            UnitControlPresenter presenter = UnitControlPresenter.Instance;
            if (presenter != null)
                presenter.SetPreferredOpticMount(Weapons.GetPreferredOpticMount(localControlledId));
        }
    }

    // ──────────────────────────────────────────────────────────────────────────
    // Combat feedback hooks (called by UnitControlPatches & UnitReportKilledPatch)
    // ──────────────────────────────────────────────────────────────────────────

    public void NotifyLocalHit(Unit targetUnit, bool isKill)
    {
        if (!IsPossessingSurfaceUnit || targetUnit == null || targetUnit == localControlledUnit)
            return;

        ShowHit(isKill);
    }

    private void ShowHit(bool isKill)
    {
        hitmarkerTimer = isKill ? 0.45f : 0.22f;
        hitmarkerIsKill = isKill;

        UnitControlPresenter p = UnitControlPresenter.Instance;
        if (p != null) p.TriggerHitmarker(isKill);

        if (PlayerSettings.showHitMarkers && Time.unscaledTime - lastHitmarkerSoundTime >= 0.05f &&
            GameAssets.i != null && GameAssets.i.hitMarkerSound != null)
        {
            lastHitmarkerSoundTime = Time.unscaledTime;
            SoundManager.PlayInterfaceOneShot(GameAssets.i.hitMarkerSound);
        }
    }

    public void OnUnitKilledGlobal(Unit victim)
    {
        if (victim == null) return;
        if (GameAccess.IsServer() && victim.persistentID.IsValid)
            KillCredit.OnUnitDestroyed(victim.persistentID);

        if (GameAccess.IsServer() && remoteHolders.Count > 0 && net != null)
            foreach (KeyValuePair<uint, INetworkPlayer> holder in remoteHolders)
                if (serverRemoteInputs.TryGetValue(holder.Key, out SurfaceControlInput held) &&
                    held.TargetPersistentId == victim.persistentID.Id)
                    net.NotifyPeerLeaseState(holder.Value, UnitControlStateMsgKind.Hit, holder.Key, 0, string.Empty, 1);

        if (IsPossessingSurfaceUnit && victim != localControlledUnit && victim.persistentID.Id == lockedTargetId)
        {
            lockedTargetId = 0u;
            NotifyLocalHit(victim, isKill: true);
        }
    }

    /// <summary>Host: a hit that concerns a joined pilot's possessed unit, as shooter or as target.</summary>
    public void ForwardHit(Unit shooter, Unit victim, Vector3 hitDirWorld)
    {
        if (!GameAccess.IsServer() || remoteHolders.Count == 0 || net == null || shooter == victim) return;
        float now = Time.unscaledTime;
        uint from = shooter.persistentID.Id, to = victim.persistentID.Id;
        // Keys per unit: hits, kills and incoming fire are spaced apart, so a burst never swallows a kill.
        ulong kill = victim.disabled ? 1UL : 0UL;
        if (remoteHolders.TryGetValue(from, out INetworkPlayer gunner) && hitThrottle.Allow(from * 4UL + kill, now, 0.1f))
            net.NotifyPeerLeaseState(gunner, UnitControlStateMsgKind.Hit, from, 0, string.Empty, (byte)kill);
        if (remoteHolders.TryGetValue(to, out INetworkPlayer target) && hitThrottle.Allow(to * 4UL + 2UL, now, 0.2f))
            net.NotifyPeerLeaseState(target, UnitControlStateMsgKind.HitFrom, to,
                (int)Vec3.HeadingDeg(new Vec3(-hitDirWorld.x, 0f, -hitDirWorld.z)), string.Empty);
    }

    public void NotifyIncomingHitDirection(Unit victim, Vector3 hitDirWorld)
    {
        if (!IsPossessingSurfaceUnit || victim == null || victim != localControlledUnit)
            return;

        hitDirectionTimer = 1.2f;
        hitDirectionBearingDeg = Vec3.HeadingDeg(new Vec3(-hitDirWorld.x, 0f, -hitDirWorld.z));
    }

    // ──────────────────────────────────────────────────────────────────────────
    // Server MP lease & input handlers (called by UnitControlNet)
    // ──────────────────────────────────────────────────────────────────────────

    public void HandleServerNetRequest(INetworkPlayer sender, NuclearOption.Networking.Player player, UnitControlRequestMsg msg)
    {
        if (!GameAccess.IsServer() || !Available || player == null) return;

        int playerId = PlayerIdOf(player);
        string playerName = PlayerNameOf(player);
        var action = (UnitControlNetAction)msg.Action;

        switch (action)
        {
            case UnitControlNetAction.RequestPossess:
            {
                if (!UnitRegistry.TryGetUnit(new PersistentID { Id = msg.UnitId }, out Unit unit) || unit == null || unit.disabled)
                {
                    if (net != null) net.NotifyPeerLeaseState(sender, UnitControlStateMsgKind.LeaseDenied, msg.UnitId, playerId, playerName, (byte)LeaseResult.DeniedInvalid);
                    return;
                }
                if (!IsUnitKindAllowedBySettings(ClassifyKind(unit)) || unit is Aircraft)
                {
                    if (net != null) net.NotifyPeerLeaseState(sender, UnitControlStateMsgKind.LeaseDenied, msg.UnitId, playerId, playerName, (byte)LeaseResult.DeniedInvalid);
                    return;
                }
                if (TryAcquireServerLease(unit, player, exemptFromDeadman: false, out _))
                {
                    remoteHolders[msg.UnitId] = sender;
                    if (Ex3ControlState.IsEx3(msg.UnitId))
                        Ex3ControlState.SetControllerPeer(msg.UnitId, NetChannels.PeerKey(sender));
                    if (net != null)
                    {
                        net.NotifyPeerLeaseState(sender, UnitControlStateMsgKind.LeaseGranted, msg.UnitId, playerId, playerName,
                            Weapons.RadarState(msg.UnitId));
                        net.BroadcastLeaseStateToModdedPeers(UnitControlStateMsgKind.LeaseGranted, msg.UnitId, playerId, playerName, excludePeer: sender);
                    }
                }
                else
                {
                    if (net != null) net.NotifyPeerLeaseState(sender, UnitControlStateMsgKind.LeaseDenied, msg.UnitId, playerId, playerName, (byte)LeaseResult.DeniedAlreadyPossessed);
                }
                break;
            }
            case UnitControlNetAction.OrderUnit:
            {
                List<INetworkDefinition> book = Encyclopedia.i != null ? Encyclopedia.i.IndexLookup : null;
                UnitDefinition wanted = book != null && msg.TargetId < (uint)book.Count ? book[(int)msg.TargetId] as UnitDefinition : null;
                Airbase at = null;
                foreach (Airbase airbase in FactionRegistry.airbaseLookup.Values)
                    if (airbase != null && msg.UnitId != 0u && airbase.NetId == msg.UnitId) at = airbase;
                UnitOrderProblem problem = UnitDelivery.Buy(wanted, at, player, settings, out Unit bought);
                if (net != null)
                    net.NotifyPeerLeaseState(sender, UnitControlStateMsgKind.UnitDelivered,
                        problem == UnitOrderProblem.None ? bought.persistentID.Id : 0u, playerId, string.Empty, (byte)problem);
                break;
            }
            case UnitControlNetAction.Release:
            {
                if (leaseBook.TryGetLeaseByUnit(msg.UnitId, out UnitControlLease lease) && lease.PlayerId == playerId)
                    ReleaseServerLease(msg.UnitId, playerId);
                break;
            }
            case UnitControlNetAction.ToggleDeploy:
            {
                if (leaseBook.TryGetLeaseByUnit(msg.UnitId, out UnitControlLease lease) && lease.PlayerId == playerId)
                {
                    Ground.TryToggleDeploy(msg.UnitId, out _, out string status);
                    Answer(sender, msg.UnitId, status);
                }
                break;
            }
            case UnitControlNetAction.ToggleRadar:
            {
                if (leaseBook.TryGetLeaseByUnit(msg.UnitId, out UnitControlLease lease) && lease.PlayerId == playerId)
                {
                    Weapons.TryToggleRadarEmcon(msg.UnitId, out _, out string status);
                    Answer(sender, msg.UnitId, status);
                }
                break;
            }
            case UnitControlNetAction.DeployCargo:
            {
                if (leaseBook.TryGetLeaseByUnit(msg.UnitId, out UnitControlLease lease) && lease.PlayerId == playerId)
                {
                    Ships.TryDeployCargo(msg.UnitId, out string status);
                    Answer(sender, msg.UnitId, status);
                }
                break;
            }
            case UnitControlNetAction.Dive:
            {
                if (leaseBook.TryGetLeaseByUnit(msg.UnitId, out UnitControlLease lease) && lease.PlayerId == playerId &&
                    UnitRegistry.TryGetUnit(new PersistentID { Id = msg.UnitId }, out Unit boat))
                    Answer(sender, msg.UnitId, SubmarineState.Order(boat, msg.TargetId != 0u));
                break;
            }
            case UnitControlNetAction.SetFireControlTarget:
            {
                if (leaseBook.TryGetLeaseByUnit(msg.UnitId, out UnitControlLease lease) && lease.PlayerId == playerId)
                {
                    GlobalPosition gp = new GlobalPosition(msg.PosX, msg.PosY, msg.PosZ);
                    Unit target = msg.TargetId != 0u && UnitRegistry.TryGetUnit(new PersistentID { Id = msg.TargetId }, out Unit tu) ? tu : null;
                    Weapons.SetFireControlTarget(msg.UnitId, gp, target, out _);
                }
                break;
            }
            case UnitControlNetAction.ClearFireControlTarget:
            {
                if (leaseBook.TryGetLeaseByUnit(msg.UnitId, out UnitControlLease lease) && lease.PlayerId == playerId)
                    Weapons.ClearFireControlTarget(msg.UnitId);
                break;
            }
            case UnitControlNetAction.SetFireControlArc:
            {
                if (leaseBook.TryGetLeaseByUnit(msg.UnitId, out UnitControlLease lease) && lease.PlayerId == playerId)
                    Weapons.SetFireControlArc(msg.UnitId, msg.TargetId != 0u);
                break;
            }
            case UnitControlNetAction.TriggerCountermeasure:
            {
                if (leaseBook.TryGetLeaseByUnit(msg.UnitId, out UnitControlLease lease) && lease.PlayerId == playerId)
                {
                    if (Weapons.TryTriggerCountermeasures(msg.UnitId, Time.timeSinceLevelLoad, out string status))
                        Answer(sender, msg.UnitId, status);
                }
                break;
            }
        }
    }

    // A joined pilot's action answers like the host's own: the status line, and the radar lamp.
    private void Answer(INetworkPlayer sender, uint unitId, string status)
    {
        if (net != null)
            net.NotifyPeerLeaseState(sender, UnitControlStateMsgKind.ActionResult, unitId, 0, status, Weapons.RadarState(unitId));
    }

    public void HandleServerNetInput(
        NuclearOption.Networking.Player player,
        uint unitId,
        in SurfaceControlInput input,
        bool bothThrottleKeys,
        bool handbrakeHeld,
        bool cruiseToggle)
    {
        if (!GameAccess.IsServer() || player == null) return;
        int playerId = PlayerIdOf(player);
        float now = Time.timeSinceLevelLoad;

        if (!leaseBook.AcceptInput(unitId, playerId, input.Seq, now))
            return;

        // A joiner's locked target goes to the turret as given: never let it be a unit of the turret's own side.
        SurfaceControlInput accepted = input;
        if (accepted.TargetPersistentId != 0u &&
            UnitRegistry.TryGetUnit(new PersistentID { Id = unitId }, out Unit controlled) && controlled != null &&
            UnitRegistry.TryGetUnit(new PersistentID { Id = accepted.TargetPersistentId }, out Unit aimed) && aimed != null &&
            aimed.NetworkHQ == controlled.NetworkHQ)
            accepted.TargetPersistentId = 0u;

        if (Ground.IsControlledId(unitId))
            Ground.UpdateInput(unitId, in input, handbrakeHeld, cruiseToggle, 0f);
        else if (Ships.IsControlledId(unitId))
            Ships.UpdateInput(unitId, in input, bothThrottleKeys, true, input.HeadingHoldActive);

        // Store latest input (AimPoint in GlobalPosition coords); FixedUpdate ticks Weapons at full 60Hz!
        serverRemoteInputs[unitId] = accepted;
    }

    public void HandleClientNetState(UnitControlStateMsg msg)
    {
        var kind = (UnitControlStateMsgKind)msg.Kind;
        switch (kind)
        {
            case UnitControlStateMsgKind.ResetAll:
                remoteMirrorPossessors.Clear();
                if (IsPossessingSurfaceUnit) ReleaseControl("host-reset");
                break;

            case UnitControlStateMsgKind.LeaseGranted:
                remoteMirrorPossessors[msg.UnitId] = msg.PlayerName ?? string.Empty;
                if (msg.UnitId == localControlledId)
                {
                    localLeaseConfirmed = true;
                    Weapons.SetRadarState(msg.UnitId, msg.Reason);
                }
                break;

            case UnitControlStateMsgKind.Hit:
                if (msg.UnitId == localControlledId) ShowHit(msg.Reason != 0);
                break;

            case UnitControlStateMsgKind.HitFrom:
                if (msg.UnitId != localControlledId) break;
                hitDirectionTimer = 1.2f;
                hitDirectionBearingDeg = msg.PlayerId;
                break;

            case UnitControlStateMsgKind.ActionResult:
                if (msg.UnitId != localControlledId) break;
                Weapons.SetRadarState(msg.UnitId, msg.Reason);
                if (!string.IsNullOrEmpty(msg.PlayerName)) ShowStatusBanner(msg.PlayerName, 2.0f);
                break;

            case UnitControlStateMsgKind.UnitDelivered:
                if (msg.UnitId != 0u) Await(msg.UnitId);
                else HudBus.Notice("unit-control", HudTone.Caution, "UNIT NOT DELIVERED",
                    MfdStrings.Hangar.UnitProblem((UnitOrderProblem)msg.Reason));
                break;

            case UnitControlStateMsgKind.LeaseReleased:
                remoteMirrorPossessors.Remove(msg.UnitId);
                if (msg.UnitId == localControlledId)
                    ReleaseControl("lease-ended");
                break;

            case UnitControlStateMsgKind.LeaseDenied:
                if (msg.UnitId == localControlledId)
                {
                    HudBus.Notice("unit-control", HudTone.Caution, "POSSESSION DENIED", "Unit already controlled or restricted");
                    ReleaseControl("denied");
                }
                break;
        }
    }

    public void CollectActiveLeases(List<UnitControlLease> into)
    {
        if (into == null) return;
        into.Clear();
        scratchLeaseUnitIds.Clear();
        Ground.CopyControlledUnitIds(scratchLeaseUnitIds);
        Ships.CopyControlledUnitIds(scratchLeaseUnitIds);
        Emplacements.CopyControlledUnitIds(scratchLeaseUnitIds);
        for (int i = 0; i < scratchLeaseUnitIds.Count; i++)
        {
            if (leaseBook.TryGetLeaseByUnit(scratchLeaseUnitIds[i], out UnitControlLease lease))
                into.Add(lease);
        }
    }

    // ──────────────────────────────────────────────────────────────────────────
    // Server lease lifecycle
    // ──────────────────────────────────────────────────────────────────────────

    private bool TryAcquireServerLease(Unit unit, NuclearOption.Networking.Player player, bool exemptFromDeadman, out string denyReason)
    {
        denyReason = string.Empty;
        if (unit == null || unit.disabled || player == null || !unit.persistentID.IsValid)
        {
            denyReason = "Unit unavailable";
            return false;
        }

        if (unit is GroundVehicle gv && gv.IsSlung())
        {
            denyReason = "Vehicle is sling-loaded";
            return false;
        }

        int unitFaction = FactionIdOf(unit.NetworkHQ);
        int playerFaction = UnitControlState.GameMaster && player.IsLocalPlayer ? unitFaction : FactionIdOf(player.HQ);
        int playerId = PlayerIdOf(player);
        float now = Time.timeSinceLevelLoad;

        if (!leaseBook.TryAcquire(unit.persistentID.Id, unitFaction, playerId, playerFaction, PlayerNameOf(player),
                now, out uint prevUnitId, out LeaseResult res, exemptFromDeadman))
        {
            denyReason = res == LeaseResult.DeniedAlreadyPossessed
                ? "Controlled by " + (leaseBook.GetPossessorName(unit.persistentID.Id) ?? "another player")
                : res == LeaseResult.DeniedWrongFaction ? "Not a friendly unit" : "Unit unavailable";
            return false;
        }

        if (prevUnitId != 0u)
        {
            TearDownServerDriversForUnit(prevUnitId, playerId, now);
            if (net != null)
                net.BroadcastLeaseStateToModdedPeers(UnitControlStateMsgKind.LeaseReleased, prevUnitId, playerId, string.Empty);
        }

        bool driverStarted = false;
        if (unit is GroundVehicle groundVehicle)
            driverStarted = Ground.Begin(groundVehicle);
        else if (unit is Ship ship)
            driverStarted = Ships.Begin(ship, settings == null || settings.ShipStickyTelegraph.Value, settings == null || settings.ShipHeadingHold.Value);
        else if (unit is Building building)
            driverStarted = Emplacements.Begin(building);

        if (!driverStarted)
        {
            leaseBook.ReleaseByUnit(unit.persistentID.Id, out _);
            denyReason = "Unit cannot be controlled";
            return false;
        }

        Weapons.Attach(unit, InitialStance());
        if (Ex3ControlState.IsEx3(unit.persistentID.Id))
            Ex3ControlState.OnPossess(unit.persistentID.Id);
        KillCredit.Begin(unit, player, playerId);
        return true;
    }

    private void ReleaseServerLease(uint unitId, int playerId)
    {
        if (unitId == 0u) return;
        float now = Time.timeSinceLevelLoad;
        bool removed = leaseBook.ReleaseByUnit(unitId, out int prevPlayer);
        int effectivePlayer = playerId != 0 ? playerId : prevPlayer;
        TearDownServerDriversForUnit(unitId, effectivePlayer, now);

        if (removed && net != null)
            net.BroadcastLeaseStateToModdedPeers(UnitControlStateMsgKind.LeaseReleased, unitId, effectivePlayer, string.Empty);
    }

    private void TearDownServerDriversForUnit(uint unitId, int playerId, float now)
    {
        Ex3ControlState.OnRelease(unitId);
        serverRemoteInputs.Remove(unitId);
        remoteHolders.Remove(unitId);
        Ground.End(unitId);
        Ships.End(unitId);
        Emplacements.End(unitId);
        Weapons.Detach(unitId);
        KillCredit.End(new PersistentID { Id = unitId }, playerId, now);
    }

    private void TickServerMaintenance(float now)
    {
        float simNow = Time.timeSinceLevelLoad;

        int expired = leaseBook.PruneExpired(simNow, scratchExpiredLeases);
        for (int i = 0; i < expired; i++)
        {
            UnitControlLease l = scratchExpiredLeases[i];
            TearDownServerDriversForUnit(l.UnitId, l.PlayerId, simNow);
            if (net != null)
                net.BroadcastLeaseStateToModdedPeers(UnitControlStateMsgKind.LeaseReleased, l.UnitId, l.PlayerId, string.Empty);
        }

        Ground.PruneInvalid();
        Emplacements.PruneInvalid();
        Weapons.PruneInvalid();
        KillCredit.Tick(simNow);
        _ = now;
    }

    // ──────────────────────────────────────────────────────────────────────────
    // Helpers & Lifecycle
    // ──────────────────────────────────────────────────────────────────────────

    private void SubscribeUnitLifecycle(Unit unit)
    {
        if (unit == null) return;
        unit.onDisableUnit -= OnControlledUnitDisabled;
        unit.onDisableUnit += OnControlledUnitDisabled;
    }

    private void UnsubscribeUnitLifecycle(Unit unit)
    {
        if (unit == null) return;
        try { unit.onDisableUnit -= OnControlledUnitDisabled; }
        catch (Exception ex) { ModLog.WarnOnce("UnitControl.UnsubDisable", ex); }
    }

    // CRITICAL 0.35 RULE: NEVER throw inside Unit.onDisableUnit!
    private void OnControlledUnitDisabled(Unit disabledUnit)
    {
        try
        {
            if (disabledUnit != null && disabledUnit == localControlledUnit)
                ReleaseControl(LostReason);
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("UnitControl.OnDisabled", ex);
        }
    }

    private void ForceCleanupAll(string reason)
    {
        if (HasLocalSession || pendingTransitionTarget != null || wreckUntil > 0f)
            ReleaseControl(reason);

        serverRemoteInputs.Clear();
        remoteHolders.Clear();
        hitThrottle.Clear();
        Ground.Clear();
        Ships.Clear();
        Emplacements.Clear();
        Weapons.Clear();
        KillCredit.Reset();
        leaseBook.Clear();
        remoteMirrorPossessors.Clear();
        scratchExpiredLeases.Clear();
        scratchLeaseUnitIds.Clear();
        scratchRemoteInputIds.Clear();
        hudSnapshot.Clear();
        statusBannerText = string.Empty;
        statusBannerUntil = 0f;
        cachedStorageUnit = null;
        cachedUnitStorage = null;
        hitmarkerTimer = 0f;
        hitDirectionTimer = 0f;
        lockedTargetId = 0u;
        deliveredId = 0u;
    }

    private bool EvaluateEligibility(Unit unit, out UnitControlKind kind, out string reason)
    {
        kind = ClassifyKind(unit);
        reason = string.Empty;

        if (kind == UnitControlKind.None)
        {
            reason = "Unit type cannot be controlled";
            return false;
        }
        if (!IsUnitKindAllowedBySettings(kind))
        {
            reason = "Disabled in Unit Control settings";
            return false;
        }
        if (!GameManager.GetLocalPlayer<NuclearOption.Networking.Player>(out NuclearOption.Networking.Player localPlayer) || localPlayer == null)
        {
            reason = "No local player";
            return false;
        }
        if ((localPlayer.HQ == null || unit.NetworkHQ != localPlayer.HQ) && (!UnitControlState.GameMaster || unit is Aircraft))
        {
            reason = "Must select a friendly unit";
            return false;
        }
        if (unit is GroundVehicle gv && gv.IsSlung())
        {
            reason = "Vehicle is sling-loaded";
            return false;
        }
        if (unit is Aircraft ac)
        {
            return AircraftPossessionBridge.CanPossess(ac, localPlayer, out reason);
        }
        if (IsUnitPossessed(unit.persistentID) && unit != localControlledUnit)
        {
            string who = GetPossessorName(unit.persistentID);
            reason = string.IsNullOrEmpty(who) ? "Already controlled" : "Controlled by " + who;
            return false;
        }
        if (!GameAccess.IsServer() && (net == null || !net.CanSendClientRequests()))
        {
            reason = "Requires Boscali Summer host";
            return false;
        }

        return true;
    }

    private bool IsUnitKindAllowedBySettings(UnitControlKind kind)
    {
        if (settings == null || !enabledCached) return false;
        return kind switch
        {
            UnitControlKind.GroundVehicle => settings.AllowGroundVehicles.Value,
            UnitControlKind.Ship => settings.AllowNavalShips.Value,
            UnitControlKind.Emplacement => settings.AllowStaticEmplacements.Value,
            UnitControlKind.Aircraft => settings.AllowFriendlyAircraftAndDrones.Value,
            _ => false,
        };
    }

    private static UnitControlKind ClassifyKind(Unit unit)
    {
        if (unit == null) return UnitControlKind.None;
        if (unit is Ship) return UnitControlKind.Ship;
        if (unit is GroundVehicle gv)
            return GroundVehicleDriver.IsStaticTrailerOrEmplacement(gv) ? UnitControlKind.Emplacement : UnitControlKind.GroundVehicle;
        if (unit is Building b)
            return EmplacementDriver.IsEligibleEmplacement(b) ? UnitControlKind.Emplacement : UnitControlKind.None;
        if (unit is Aircraft)
            return UnitControlKind.Aircraft;
        return UnitControlKind.None;
    }

    private static SurfaceUnitKind ToSurfaceKind(UnitControlKind kind) => (SurfaceUnitKind)(byte)kind;

    private static string FormatActionLabel(Unit unit, UnitControlKind kind) => kind switch
    {
        UnitControlKind.Ship => "HELM VESSEL",
        UnitControlKind.GroundVehicle => "DRIVE VEHICLE",
        UnitControlKind.Emplacement => "MAN EMPLACEMENT",
        UnitControlKind.Aircraft => unit is Aircraft ac && AircraftPossessionBridge.IsDrone(ac) ? "PILOT DRONE" : "FLY AIRCRAFT",
        _ => "TAKE CONTROL",
    };

    private TurretAiStance InitialStance() =>
        settings != null ? (TurretAiStance)(byte)settings.UnselectedTurretMode.Value : TurretAiStance.Defense;

    // Looks along the way the vehicle rolls, forwards or backwards, five times a second. A bridge or a ford is no danger.
    private bool DeepWaterAhead(float now)
    {
        if (!(localControlledUnit is GroundVehicle v) || v == null || v.rb == null) return deepWaterAhead = false;
        if (now < nextWaterLook) return deepWaterAhead;
        nextWaterLook = now + 0.2f;
        deepWaterAhead = false;
        Vector3 roll = v.rb.linearVelocity;
        roll.y = 0f;
        float speed = roll.magnitude;
        if (speed < 1f) return false;
        roll /= speed;
        float ahead = DeepWaterRules.LookAhead(speed, v.definition != null ? v.definition.length * 0.5f : 4f);
        for (int i = 0; i < DeepWaterRules.Samples; i++)
        {
            Vector3 from = v.transform.position + roll * DeepWaterRules.SampleAt(i, ahead) + Vector3.up * 6f;
            if (Physics.Raycast(from, Vector3.down, out RaycastHit bed, 60f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore) &&
                !WaterManager.IsUnderWaterBy(bed.point, DeepWaterRules.WarnDepth)) continue;
            // No ground within reach is a cliff over land, and water over the sea.
            if (bed.collider == null && !WaterManager.IsUnderWaterBy(from + Vector3.down * 60f, DeepWaterRules.WarnDepth)) continue;
            return deepWaterAhead = true;
        }
        return false;
    }

    private void ShowStatusBanner(string text, float durationSeconds)
    {
        statusBannerText = text ?? string.Empty;
        statusBannerUntil = Time.unscaledTime + durationSeconds;
    }

    private void FillRemoteClientFallbackTelemetry(Unit unit, UnitControlKind kind, UnitHudSnapshot snap)
    {
        if (unit == null) return;
        Vector3 fwd = unit.transform.forward;
        float fwdSpeed = unit.rb != null ? Vector3.Dot(unit.rb.linearVelocity, fwd) : unit.speed;
        snap.SpeedMps = fwdSpeed;
        snap.RudderNormalized = localInput.Steer;
        snap.NormalizedThrottle = localInput.Throttle;
        snap.BrakeActive = localHandbrakeHeld;

        if (kind == UnitControlKind.Ship && unit is Ship ship)
        {
            snap.AllowedSteerRate = ship.AllowedSteerRate;
            snap.RateOfTurnDegPerSec = ship.rb != null ? ship.rb.angularVelocity.y * Mathf.Rad2Deg : 0f;
            snap.MaxSpeedMps = ship.definition is ShipDefinition sd && sd.shipInfo != null && sd.shipInfo.topSpeed > 1f
                ? sd.shipInfo.topSpeed : 18f;
            ShipInputs si = ship.GetInputs();
            float t = si != null ? si.throttle : localInput.Throttle;
            snap.NormalizedThrottle = t;
            snap.Telegraph = ShipHelmMath.NearestTelegraph(t);
            snap.HeadingHoldActive = localInput.HeadingHoldActive && Mathf.Abs(localInput.Steer) < 0.08f;
            if (ship.AllowedSteerRate < 0.5f && string.IsNullOrEmpty(snap.StatusBanner))
                snap.StatusBanner = "FLIGHT OPS — RUDDER LIMITED";
            if (cachedStorageUnit != ship)
            {
                cachedStorageUnit = ship;
                cachedUnitStorage = ship.GetComponentInChildren<UnitStorage>(true);
            }
            UnitStorage storage = cachedUnitStorage;
            if (storage != null)
            {
                bool hasUnits = storage.HasUnits();
                snap.CanDeployCargo = hasUnits;
                snap.CargoCount = hasUnits ? 1 : 0;
                snap.CargoDeploying = !storage.HasFinishedDeploying();
            }
        }
        else if (kind == UnitControlKind.GroundVehicle && unit is GroundVehicle gv)
        {
            float onRoad = GameRefs.GroundPathingRefs.GroundVehicleTopSpeedOnroadRef != null
                ? GameRefs.GroundPathingRefs.GroundVehicleTopSpeedOnroadRef(gv)
                : 65f;
            snap.MaxSpeedMps = onRoad * GroundDriveMath.KmhToMps;
            snap.IsDeployed = gv.NetworknetworkStationary;
            if (Ground.TryGetSession(gv.persistentID.Id, out GroundVehicleDriver.Session gvSession))
            {
                snap.CanDeploy = gvSession.HasDeployableParts;
            }
            else
            {
                Array deployables = GameRefs.GroundRefs.VehicleDeployablePartsGetter != null
                    ? GameRefs.GroundRefs.VehicleDeployablePartsGetter(gv) : null;
                snap.CanDeploy = deployables != null && deployables.Length > 0;
            }
        }
        else if (kind == UnitControlKind.Emplacement)
        {
            snap.SpeedMps = 0f;
            snap.MaxSpeedMps = 0f;
            snap.IsDeployed = true;
        }
    }

    private static bool IsTypingOrMenuBlocked()
    {
        if (GameplayUI.GameIsPaused || Time.timeScale <= 0f) return true;
        if (InputFieldChecker.InsideInputField) return true;
        if (SceneSingleton<RadialMenuMain>.i != null && RadialMenuMain.IsInUse()) return true;
        if (CursorManager.GetFlag(CursorFlags.Chat | CursorFlags.Dialogue | CursorFlags.GameMenu | CursorFlags.SelectionMenu))
            return true;
        return false;
    }

    private static Unit FindBestLockTargetNearRay(Unit self, Vector3 aimRayDir)
    {
        if (self == null || self.NetworkHQ == null || self.NetworkHQ.trackingDatabase == null)
            return null;

        FactionHQ hq = self.NetworkHQ;
        Vector3 origin = self.transform.position;
        Vector3 dir = aimRayDir.normalized;
        float minCos = Mathf.Cos(8f * Mathf.Deg2Rad);
        Unit best = null;
        float bestCos = minCos;

        foreach (KeyValuePair<PersistentID, TrackingInfo> kv in hq.trackingDatabase)
        {
            TrackingInfo ti = kv.Value;
            if (ti == null || !ti.TryGetUnit(out Unit u) || u == null || u.disabled || u == self || u.NetworkHQ == hq)
                continue;

            Vector3 pos = hq.TryGetKnownPosition(u, out GlobalPosition kp) ? kp.ToLocalPosition() : u.transform.position;
            Vector3 to = pos - origin;
            float dist = to.magnitude;
            if (dist < 5f || dist > 50000f) continue;

            float c = Vector3.Dot(to / dist, dir);
            if (c > bestCos)
            {
                bestCos = c;
                best = u;
            }
        }
        return best;
    }

    private static float EstimateHullHealth01(Unit unit)
    {
        if (unit == null || unit.disabled) return 0f;
        if (unit.partLookup == null || unit.partLookup.Count == 0) return 1f;

        float total = 0f;
        int counted = 0;
        for (int i = 0; i < unit.partLookup.Count; i++)
        {
            UnitPart part = unit.partLookup[i];
            if (part == null) continue;
            total += Mathf.Clamp01(part.hitPoints / 100f);
            counted++;
        }
        return counted > 0 ? Mathf.Clamp01(total / counted) : 1f;
    }

    private static string PlayerNameOf(NuclearOption.Networking.Player player) =>
        player != null ? (player.GetDisplayName(PlayerNameContext.Other) ?? string.Empty) : string.Empty;

    private static int PlayerIdOf(NuclearOption.Networking.Player player)
    {
        if (player == null) return 0;
        if (player.Identity != null && player.Identity.NetId != 0)
            return (int)player.Identity.NetId;
        return Math.Max(1, player.PlayerIndex + 1);
    }

    private static int FactionIdOf(FactionHQ hq) => hq != null ? hq.GetInstanceID() : 0;
}
