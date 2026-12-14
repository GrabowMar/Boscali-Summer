using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Wing.Configuration;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Networking;
using BoscaliSummer.Features.Wing.Patches;
using BoscaliSummer.Features.Wing.Presentation;
using BoscaliSummer.Features.Wing.Presentation.Wmc;
using BoscaliSummer.Features.Wing.Runtime;
using BoscaliSummer.Features.Wing.Visuals;
using BoscaliSummer.Core.Effects;

namespace BoscaliSummer.Features.Wing;

internal sealed class WingModule : FeatureModule
{
    private static readonly ModuleMetadata[] Subs =
    {
        new ModuleMetadata("wing", "Wing Command"),
        new ModuleMetadata("squad", "Squad / ace hunts"),
        new ModuleMetadata("progression", "Progression", "squad"),
    };

    private static readonly Type[] Patches =
    {
        typeof(SquadDamagePatch),
        typeof(SquadPilotDeathPatch),
        typeof(AircraftEngineMapPatch),
        typeof(WingHudTintUpdateColorPatch),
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
        typeof(WingPilotFatalDamagePatch),
        typeof(WingPilotKillerPatch),
        typeof(AceTargetPatch),
        typeof(SurvivorCapturePatch),
        typeof(SurvivorDisabledPatch),
        typeof(SurvivorSpawnPatch),
        typeof(SurvivorStatePatch),
        typeof(WingTakeoverPatches),
        typeof(WingTakeoverCanopyPatch),
        typeof(WingTargetPatch),
        typeof(WingShotDisciplinePatch),
        typeof(WingFlyOffNosePatch),
        typeof(WingLastDitchPatch),
    };

    public override string Id => "wing";
    public override string DisplayName => "Wing Command, Squad & Progression";
    public override ModuleMetadata[] SubSystems => Subs;
    public override Type[] PatchTypes => Patches;

    public override void Install(ModuleContext ctx)
    {
        if (ctx == null) throw new ArgumentNullException(nameof(ctx));

        var settings = new WingSettings(ctx);
        WingLog.Init(ctx.Logger);
        WingSavedPilots.Me = settings.PilotProfile;
        WingNet.Init(ctx);
        WingData.Load();
        EmblemMarks.Source = () => AssetStore.Bytes("BoscaliSummer.Progression.emblem-art.bin");
        ctx.OnTeardown(() =>
        {
            EmblemMarks.Source = null;
            EmblemMarks.Reset();
            WingSavedPilots.Reset();
            WingPilotRoster.Reset();
            PilotPortrait.Reset();
            WmcStanceFiles.Reset();
            WingLoadoutTemplates.Reset();
            WingLoadoutCatalog.Reset();
            WingLedger.Reset();
            WingAdoption.Reset();
            WingRequisition.Reset();
            WingAcks.Feed.Clear();
            WingToast.Clear();
            EmblemRenderer.Clear();
            IconFactory.Clear();
            WingMarkerBadge.ReleaseMaterial();
            WingUi.Clear();
            WmcMapInput.ClearActive();
            WingData.Reset();
            WingNet.Release();
            WingLog.Release();
            settings.Release();
        });

        // Squad runtime & hooks
        SquadManager squad = ctx.AddSceneService<SquadManager>(44);
        SquadNet squadNet = ctx.AddComponent<SquadNet>();
        squad.Configure(settings, squadNet);
        ctx.OnTeardown(squad.ReleaseInstance);
        squadNet.Configure(squad, ctx);
        UnitReportKilledPatch.AfterReport += SquadKillPatch.RecordKill;
        ctx.OnTeardown(() => UnitReportKilledPatch.AfterReport -= SquadKillPatch.RecordKill);
        var scopeGauge = new AceScopeGauge(squad);
        scopeGauge.Register();
        ctx.OnTeardown(scopeGauge.Unregister);

        // Progression runtime & hooks
        ProgressionManager progression = ctx.AddSceneService<ProgressionManager>(45);
        ProgressionNet progNet = ctx.AddComponent<ProgressionNet>();
        progNet.Configure(progression, ctx);
        progression.Configure(settings, ctx.Logger, progNet, squad);
        ctx.OnTeardown(progression.ReleaseInstance);
        progression.ConfigureBypass(ctx.Registry.Diagnostics.BypassRequirements);
        ctx.OnTeardown(BattleSaves.Register("progression",
            () => progression.IsActive ? JObject.FromObject(progression.SavePicks()) : null,
            saved => { if (progression.IsActive) progression.LoadPicks(saved.ToObject<Dictionary<ulong, uint>>()); }));

        // Wing mission coordinator & services
        WingManager runtime = ctx.AddSceneService<WingManager>(60);
        runtime.Configure(settings);
        ctx.OnTeardown(runtime.ReleaseInstance);

        var wing = new WingService();
        ctx.OnTeardown(wing.ReleaseInstance);
        runtime.Mission.Register(wing, WingUpdates.Frame | WingUpdates.Physics, hostOnly: true, release: wing.ReleaseInstance);
        void PublishRoster() => WingMembership.Publish(wing.Members);
        wing.RosterChanged += PublishRoster;

        var plans = new WingPlans(wing);
        ctx.OnTeardown(plans.ReleaseInstance);
        runtime.Mission.Register(plans, WingUpdates.Frame, hostOnly: true, release: plans.ReleaseInstance);
        var chatter = new WingChatter(wing);
        ctx.OnTeardown(chatter.ReleaseInstance);
        runtime.Mission.Register(chatter, WingUpdates.Frame, hostOnly: true, release: chatter.ReleaseInstance);
        var spawns = new SpawnService(wing);
        ctx.OnTeardown(spawns.ReleaseInstance);
        runtime.Mission.Register(spawns, WingUpdates.Physics, hostOnly: true, release: spawns.ReleaseInstance);
        var sorties = new WingSortieOrders(wing);
        runtime.Mission.Register(sorties, WingUpdates.Frame, hostOnly: true);

        runtime.Mission.Register(new WingHotkeys(), WingUpdates.Frame);
        runtime.Mission.Register(new WingHudPanel(), WingUpdates.Frame);
        if (!Application.isBatchMode) runtime.Mission.Register(new WingHmdMarkers(), WingUpdates.Frame);
        runtime.Mission.Register(new WingScopeFeed(), WingUpdates.None);

        var squadService = new WingSquadService();
        var radialOrders = new WingRadialOrders(wing);
        var mapMenu = new WingMapMenu(wing);
        SqdMfdPanel sqdPanel = null;

        if (!Application.isBatchMode)
        {
            WmcPanel panel = ctx.AddMfdPage(new WmcPanel());
            ctx.OnTeardown(panel.ReleaseInstance);
            runtime.Mission.Register(panel, WingUpdates.Frame, release: panel.ReleaseInstance, late: panel.Overlay.LateTick);

            sqdPanel = ctx.AddMfdPage(new SqdMfdPanel(progression, squad, settings));
            ctx.AddSceneService<AceHuntHud>(54).Configure(squad);
            var insignia = new SquadronInsignia(settings);
            ctx.OnTeardown(insignia.Release);
            ctx.AddSceneService<TailPaint>(56).Configure(settings, ctx.Logger, progNet.Crests, progNet);
        }

        void SyncProfileBindings()
        {
            bool wingOn = MissionProfile.AllowsModule("wing");
            bool squadOn = MissionProfile.AllowsModule("squad");
            bool progOn = progression.IsActive;

            WingRosterState.BindSquad(squadService);
            WingRosterState.BindRosterView(squadOn ? squad : null);
            WingRosterState.TaskExclusionPredicate = squadOn ? squad.IsExcluded : null;
            WingRosterState.SpawnDebugWing = squadOn ? squad.DebugSpawnWing : null;
            WingRosterState.ClearDebugWings = squadOn ? squad.DebugClearWings : null;

            WingRosterState.BindOrders(wingOn ? radialOrders : null);
            if (wingOn) radialOrders.BindExtended();
            else WingRosterState.ExtendedOrders.Unbind();
            WingRosterState.BindSortieOrders(wingOn ? sorties : null);
            WingRosterState.BindMapMenu(wingOn ? mapMenu : null);
            if (!wingOn) WingRosterState.ResetForScene();

            ProgressionState.AuthorizationGradeProvider = progOn ? progression.Grade : null;
            ProgressionState.AvailablePointsProvider = progOn ? (() => progression.AvailablePoints) : null;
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

        SyncProfileBindings();
        MissionProfile.Changed += OnProfileChanged;
        settings.ProgressionEnabled.SettingChanged += OnProgressionSettingChanged;

        ctx.OnTeardown(() =>
        {
            MissionProfile.Changed -= OnProfileChanged;
            settings.ProgressionEnabled.SettingChanged -= OnProgressionSettingChanged;
            wing.RosterChanged -= PublishRoster;
            WingTargetPatch.Reset();
            ProgressionState.ClearBindings();
            WingRosterState.ExtendedOrders.Unbind();
            WingRosterState.ClearBindings();
        });

        ctx.Logger.LogInfo($"Wing {WingLog.FullVersion} loaded.");
        ctx.Logger.LogInfo("Plugin ready");
        if (WingSettings.SimRun)
            ctx.Logger.LogInfo("Wing simulation records go to " + WingSettings.RecordsRoot);
        WingLog.Verbose($"DevTools={settings.DevTools.Value} DataRoot={WingSettings.DataRoot}");
    }
}
