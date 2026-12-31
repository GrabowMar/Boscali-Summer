using System;
using BepInEx.Configuration;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Core.Net;
using BoscaliSummer.Core.Settings;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Support.Patches;
using BoscaliSummer.Features.Support.Presentation;
using BoscaliSummer.Features.Support.Runtime;
using BoscaliSummer.Features.Support.Visuals;

namespace BoscaliSummer.Features.Support;

/// <summary>
/// Installs the OPS board on host and clients: its patches, network messages, the four mission branches, battle saves, the
/// OPS page, map layer, FOB models and the call key.
/// </summary>
internal sealed class SupportModule : BoscaliExtension
{
    private static readonly Type[] Patches =
    {
        typeof(CyberDetectScopePatch),
        typeof(CyberRadarRangePatch),
        typeof(CyberLaunchFirePatch),
        typeof(CyberShareBlockPatch),
        typeof(SofGroundUnitDisabledPatch),
        typeof(SofAircraftDisabledPatch),
        typeof(DedicatedMissileImpactPatch),
        typeof(DedicatedShellImpactPatch),
        typeof(FiresMissileStartPatch),
        typeof(FiresMissileRpcDetonatePatch),
        typeof(FiresMissileAuthorityPatch),
        typeof(FiresSensorDegradePatch),
        typeof(FiresSmokeRadarRangePatch),
        typeof(SpaceOrbitalClientStartPatch),
        typeof(SpaceOrbitalDetonatePatch),
        typeof(SpaceOrbitalMotionPatch),
        typeof(SpaceOrbitalInterceptPatch),
        typeof(SpaceOrbitalDisarmPatch),
        typeof(SpaceOrbitalSnapshotPatch),
        typeof(OpsTruckDrivePatch),
    };

    private ConfigEntry<bool> enabledEntry;

    public override string Id => "support";
    public override string DisplayName => "Support";
    public override string Summary => "OPS board: Fires, Space, Cyber & SOF";
    public override string Description => "Build forward bases and call in artillery, orbital strikes, cyber warfare, and special forces. Optional synergies with Wing authorizations and Theater.";
    public override bool AffectsBattlefield => true;
    public override Type[] PatchTypes => Patches;

    protected override void ConfigureSettings(SettingsRegistry settings)
    {
        SettingsSection section = settings.Section("Support");
        enabledEntry = section.Switch("Enabled", true,
            "Enable the Boscali support board. Turning this off skips the whole feature, " +
            "including its network handlers and the OPS page. " +
            "Host-authoritative. On a server, only the host's value applies.");
    }

    public override void Install(ModuleContext ctx)
    {
        if (ctx == null) throw new ArgumentNullException(nameof(ctx));
        EnsureSettings(ctx.Registry);

        SettingsSection settings = ctx.Settings("Support");
        OpsNet opsNet = ctx.AddRunner(new OpsNet(), TickMask.None, NetRole.Any, resetOrder: 57);
        OpsService opsService = ctx.AddSceneService<OpsService>(58);
        opsNet.Configure(opsService);
        opsService.Configure(enabledEntry, opsNet, ctx.Logger, ctx.Registry.Diagnostics.BypassRequirements);
        opsService.RegisterHandler(new CyberOpsHandler());
        opsService.RegisterHandler(new SofOpsHandler());
        opsService.RegisterHandler(new FiresOpsHandler());
        opsService.RegisterHandler(new SpaceOpsHandler());

        ctx.BindState(
            () =>
            {
                UnitReportKilledPatch.AfterReport += opsService.OnUnitKilled;
                MenuReturnCleanup.Register("support.bundles", SpaceBundleCache.ReleaseBundles, order: 50);
            },
            () =>
            {
                MenuReturnCleanup.Unregister("support.bundles");
                UnitReportKilledPatch.AfterReport -= opsService.OnUnitKilled;
                OpsTruckDrivePatch.Clear(); OpsPlacement.ResetFallbackCounter(); SpaceBundleCache.ReleaseBundles(); opsService.TeardownReset();
            });
        ctx.BindPort<Sa74ControlState.OrbitalPayloadBuilder>(Sa74ControlState.OrbitalPayloadSlot, SpaceBundleCache.BuildPayload);
        ctx.BindState(BattleSaves.Register("ops", opsService.CaptureSave, opsService.RestoreSave));
        ctx.BindPort(WarState.OpsSlot, opsService);

        ctx.AddNetMessage<OpsSnapshotMessage>(OpsNet.WriteSnapshot, OpsNet.ReadSnapshot, null, opsNet.ReceiveSnapshot);
        ctx.AddNetMessage<OpsCallRequestMessage>(OpsNet.WriteCallRequest, OpsNet.ReadCallRequest, opsNet.ReceiveCallRequest, null);
        ctx.AddNetMessage<OpsCallReplyMessage>(OpsNet.WriteCallReply, OpsNet.ReadCallReply, null, opsNet.ReceiveCallReply);
        ctx.AddNetMessage<OpsBaseOrderMessage>(OpsNet.WriteBaseOrder, OpsNet.ReadBaseOrder, opsNet.ReceiveBaseOrder, null);

        ctx.BindPeerAuth(opsNet.OnServerAuthenticated);
        ctx.BindPeerDisconnect(opsNet.OnPeerDisconnected);
        ctx.BindState(
            () => { NetHub.ClientStateChanged += opsNet.OnClientState; NetHub.ServerStateChanged += opsNet.OnServerState; },
            () => { NetHub.ClientStateChanged -= opsNet.OnClientState; NetHub.ServerStateChanged -= opsNet.OnServerState; });

        if (Application.isBatchMode) return;
        ctx.BindState(
            () => { SupportMapMode.ReadSatellite = OpsMapLayer.ReadSatellite; SupportMapMode.ReadPlot = OpsMapLayer.ReadPlot; SupportMapMode.ReadAim = OpsMapLayer.ReadAim; },
            () => { SupportMapMode.ReadSatellite = null; SupportMapMode.ReadPlot = null; SupportMapMode.ReadAim = null; });

        ConfigEntry<KeyCode> callKey = settings.Key("CallKey", KeyCode.U,
            "In flight: tap for the best OPS mission on your target, markpoint or contract, tap again for the next one, hold to send it.",
            MfdStrings.Settings.OpsCallKey, MfdStrings.Options.SupportModuleCallKeyTip);
        ctx.AddMfdPage(new OpsSitesPanel(enabledEntry, callKey));
        ctx.AddSceneService<OpsMapLayer>(59);
        ctx.AddSceneService<Visuals.SpaceVisuals>(60);

        OpsBaseVisual baseVisual = ctx.AddSceneService<OpsBaseVisual>(60);
        ctx.EveryFrame(baseVisual.TickAnimations, subsystem: Id, label: "OpsBaseVisual.Animate");
        ctx.Every(OpsBaseVisual.PollIntervalS, baseVisual.PollTick, subsystem: Id, label: "OpsBaseVisual.Poll");

        OpsCallKey callKeyDriver = ctx.AddSceneService<OpsCallKey>(61);
        callKeyDriver.Configure(callKey);
        ctx.BindPort(SupportFrontState.SupportFrontSlot, callKeyDriver.CreatePort());
        ctx.EveryFrame(callKeyDriver.TickInput, subsystem: Id, label: nameof(OpsCallKey));
    }
}
