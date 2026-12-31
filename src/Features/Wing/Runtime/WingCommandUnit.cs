using System;
using UnityEngine;
using BoscaliSummer.Features.Wing.Patches;
using BoscaliSummer.Features.Wing.Presentation;
using BoscaliSummer.Features.Wing.Visuals;

namespace BoscaliSummer.Features.Wing.Runtime;

/// <summary>
/// Wires up AI wingmen: registers the wing's mission services, the WMC and SQD pages, tail paint and takeover patches, and
/// opens or closes the ports as mission modules change.
/// </summary>
internal sealed class WingCommandUnit : ExtensionUnit
{
    private static readonly Type[] Patches =
    {
        typeof(WingMapIconColorPatch),
        typeof(WingShowAirbasePatch),
        typeof(WmcMapControlsPatch),
        typeof(WmcMapClickIconPatch),
        typeof(BounceGuard),
        typeof(EjectGuard),
        typeof(RunwayLockPatch),
        typeof(SwitchStateGuard),
        typeof(WingEcmSpecialistPatch),
        typeof(WingFlareReflexPatch),
        typeof(WingKillMessagePatch),
        typeof(WingLuckPatch),
        typeof(SurvivorCapturePatch),
        typeof(SurvivorDisabledPatch),
        typeof(SurvivorSpawnPatch),
        typeof(SurvivorStatePatch),
        typeof(WingTakeoverPatches),
        typeof(WingTakeoverCanopyPatch),
        typeof(WingTargetPatch),
    };

    public override string UnitId => "wing-command";
    public override string[] DependsOnUnits => new[] { "wing-squad-progression" };
    public override Type[] PatchTypes => Patches;

    public override void Install(ModuleContext ctx)
    {
        if (!ctx.Services.TryGet(out WingSettings settings) ||
            !ctx.Services.TryGet(out SquadManager squad) ||
            !ctx.Services.TryGet(out ProgressionManager progression) ||
            !ctx.Services.TryGet(out ProgressionNet progNet))
        {
            throw new InvalidOperationException("WingCommandUnit requires WingSquadAndProgressionUnit services.");
        }

        // Wing mission coordinator & services (Mission.Release invokes each service's release callback once)
        WingManager runtime = ctx.AddSceneService<WingManager>(60);
        runtime.Configure(settings);
        ctx.BindState(runtime.ReleaseInstance);

        var wing = new WingService();
        runtime.Mission.Register(wing, WingUpdates.Frame | WingUpdates.Physics, hostOnly: true, release: wing.ReleaseInstance);
        void PublishRoster() => WingMembership.Publish(wing.Members);
        wing.RosterChanged += PublishRoster;

        var plans = new WingPlans(wing);
        runtime.Mission.Register(plans, WingUpdates.Frame, hostOnly: true, release: plans.ReleaseInstance);
        var chatter = new WingChatter(wing);
        runtime.Mission.Register(chatter, WingUpdates.Frame, hostOnly: true, release: chatter.ReleaseInstance);
        var spawns = new SpawnService(wing);
        runtime.Mission.Register(spawns, WingUpdates.Physics, hostOnly: true, release: spawns.ReleaseInstance);
        runtime.Mission.Register(new WingSortieOrders(wing), WingUpdates.Frame, hostOnly: true);
        runtime.Mission.Register(new WingHotkeys(), WingUpdates.Frame);
        runtime.Mission.Register(new WingHudPanel(), WingUpdates.Frame);
        if (!Application.isBatchMode) runtime.Mission.Register(new WingHmdMarkers(), WingUpdates.Frame);
        runtime.Mission.Register(new WingScopeFeed(), WingUpdates.None);

        var squadService = new WingSquadService();
        var radialOrders = new WingRadialOrders(wing);
        var mapMenu = new WingMapMenu(wing);
        IWingExtendedOrdersPort extendedOrders = radialOrders.CreateExtendedPort();
        SqdMfdPanel sqdPanel = null;

        if (!Application.isBatchMode)
        {
            WmcPanel panel = ctx.AddMfdPage(new WmcPanel());
            runtime.Mission.Register(panel, WingUpdates.Frame, release: panel.ReleaseInstance, late: panel.Overlay.LateTick);

            sqdPanel = ctx.AddMfdPage(new SqdMfdPanel(progression, squad, settings));
            ctx.AddSceneService<AceHuntHud>(54).Configure(squad);
            var insignia = new SquadronInsignia(settings);
            ctx.BindState(insignia.Release);
            TailPaint tailPaint = ctx.AddRunner(new TailPaint(), TickMask.None, resetOrder: 56);
            tailPaint.Configure(settings, ctx.Logger, progNet.Crests, progNet);
            ctx.Every(1f, tailPaint.Poll, label: "TailPaint");
            ctx.OnTeardown(tailPaint.Teardown);
        }

        ctx.BindPort<WingRosterState.ISquadHandler>(WingRosterState.SquadSlot, squadService);
        PortLease<WingRosterState.ISquadRosterView> rosterViewLease = ctx.BindPortLease(WingRosterState.RosterViewSlot);
        PortLease<WingRosterState.IOrdersHandler> ordersLease = ctx.BindPortLease(WingRosterState.OrdersSlot);
        PortLease<WingRosterState.IMapMenuHandler> mapMenuLease = ctx.BindPortLease(WingRosterState.MapMenuSlot);
        PortLease<IWingExtendedOrdersPort> extendedOrdersLease = ctx.BindPortLease(WingRosterState.ExtendedOrdersSlot);

        void SyncProfileBindings()
        {
            bool wingOn = MissionProfile.AllowsModule("wing");
            bool squadOn = MissionProfile.AllowsModule("squad");
            bool progOn = progression.IsActive;

            rosterViewLease.Set(squadOn ? squad : null);
            WingRosterState.TaskExclusionPredicate = squadOn ? squad.IsExcluded : null;
            WingRosterState.SpawnDebugWing = squadOn ? squad.DebugSpawnWing : null;
            WingRosterState.ClearDebugWings = squadOn ? squad.DebugClearWings : null;

            ordersLease.Set(wingOn ? radialOrders : null);
            WingRosterState.AutoAdoptFighter = wingOn ? wing.AdoptBayFighter : null;
            WingRosterState.ReleaseFighter = wingOn ? wing.ReleaseToDatalink : null;
            extendedOrdersLease.Set(wingOn ? extendedOrders : null);
            mapMenuLease.Set(wingOn ? mapMenu : null);
            if (!wingOn) WingRosterState.ResetForScene();

            ProgressionState.AuthorizationGradeProvider = progOn ? progression.Grade : null;
        }

        void OnProfileChanged()
        {
            SyncProfileBindings();
            if (sqdPanel != null)
            {
                if (sqdPanel.Screen != null && sqdPanel.Screen.isActive)
                    sqdPanel.Screen.CloseScreen(sqdPanel.Screen.transform.localPosition);
                sqdPanel.Reset();
            }
        }

        void OnProgressionSettingChanged(object sender, EventArgs args) => OnProfileChanged();

        ctx.BindState(
            () =>
            {
                SyncProfileBindings();
                MissionProfile.Changed += OnProfileChanged;
                settings.ProgressionEnabled.SettingChanged += OnProgressionSettingChanged;
            },
            () =>
            {
                MissionProfile.Changed -= OnProfileChanged;
                settings.ProgressionEnabled.SettingChanged -= OnProgressionSettingChanged;
                wing.RosterChanged -= PublishRoster;
                WingTargetPatch.Reset();
                ProgressionState.ClearBindings();
                WingRosterState.ClearBindings();
            });

        ctx.Logger.LogInfo($"Wing {WingLog.FullVersion} loaded.");
        ctx.Logger.LogInfo("Plugin ready");
        if (WingSettings.SimRun)
            ctx.Logger.LogInfo("Wing simulation records go to " + WingSettings.RecordsRoot);
        WingLog.Verbose($"DevTools={settings.DevTools.Value} DataRoot={WingSettings.DataRoot}");
    }
}
