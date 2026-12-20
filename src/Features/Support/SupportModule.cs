using System;
using BepInEx.Configuration;
using UnityEngine;
using BoscaliSummer.Core.Net;
using BoscaliSummer.Features.Support.Patches;
using BoscaliSummer.Features.Support.Presentation;
using BoscaliSummer.Features.Support.Runtime;
using BoscaliSummer.Features.Support.Visuals;

namespace BoscaliSummer.Features.Support;

internal sealed class SupportModule : FeatureModule
{
    private static readonly string[] Deps = { "wing" };
    private static readonly Type[] Patches =
    {
        typeof(CyberDetectScopePatch),
        typeof(CyberRadarRangePatch),
        typeof(CyberLaunchMountPatch),
        typeof(CyberLaunchFirePatch),
        typeof(CyberShareBlockPatch),
        typeof(SofGroundUnitDisabledPatch),
        typeof(SofAircraftDisabledPatch),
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

    public override string Id => "support";
    public override string DisplayName => "Support operations";
    public override string[] Dependencies => Deps;
    public override Type[] PatchTypes => Patches;

    public override void Install(ModuleContext ctx)
    {
        if (ctx == null) throw new ArgumentNullException(nameof(ctx));

        SettingsSection settings = ctx.Settings("Support");
        ConfigEntry<bool> enabled = settings.Switch("Enabled", true,
            "Enable the Boscali support board. Turning this off skips the whole feature, " +
            "including its network handlers and the OPS page. " +
            "Host-authoritative. On a server, only the host's value applies.");

        OpsNet opsNet = ctx.AddSceneService<OpsNet>(57);
        OpsService opsService = ctx.AddSceneService<OpsService>(58);
        opsNet.Configure(opsService);
        opsService.Configure(enabled, opsNet, ctx.Logger, ctx.Registry.Diagnostics.BypassRequirements);
        opsService.RegisterHandler(new CyberOpsHandler());
        opsService.RegisterHandler(new SofOpsHandler());
        opsService.RegisterHandler(new FiresOpsHandler());
        opsService.RegisterHandler(new SpaceOpsHandler());
        ctx.OnTeardown(opsService.TeardownReset);
        ctx.OnTeardown(OpsTruckDrivePatch.Clear);
        ctx.OnTeardown(OpsPlacement.ResetFallbackCounter);
        ctx.OnTeardown(SpaceBundleCache.ResetCache);
        Sa74ControlState.BindOrbitalPayload(SpaceBundleCache.BuildPayload);
        ctx.OnTeardown(() => Sa74ControlState.BindOrbitalPayload(null));

        ctx.AddNetMessage<OpsSnapshotMessage>(
            OpsNet.WriteSnapshot, OpsNet.ReadSnapshot, null, opsNet.ReceiveSnapshot);
        ctx.AddNetMessage<OpsCallRequestMessage>(
            OpsNet.WriteCallRequest, OpsNet.ReadCallRequest, opsNet.ReceiveCallRequest, null);
        ctx.AddNetMessage<OpsCallReplyMessage>(
            OpsNet.WriteCallReply, OpsNet.ReadCallReply, null, opsNet.ReceiveCallReply);
        ctx.AddNetMessage<OpsBaseOrderMessage>(
            OpsNet.WriteBaseOrder, OpsNet.ReadBaseOrder, opsNet.ReceiveBaseOrder, null);

        if (ctx.Net != null)
        {
            ctx.Net.ClientAuthenticated += opsNet.OnServerAuthenticated;
            ctx.OnTeardown(() => ctx.Net.ClientAuthenticated -= opsNet.OnServerAuthenticated);
        }
        NetHub.ClientStateChanged += opsNet.OnClientState;
        ctx.OnTeardown(() => NetHub.ClientStateChanged -= opsNet.OnClientState);

        if (!Application.isBatchMode)
        {
            SupportMapMode.ReadSatellite = OpsMapLayer.ReadSatellite;
            ctx.OnTeardown(() => SupportMapMode.ReadSatellite = null);
            SupportMapMode.ReadPlot = OpsMapLayer.ReadPlot;
            ctx.OnTeardown(() => SupportMapMode.ReadPlot = null);
            ctx.AddMfdPage(new OpsSitesPanel(enabled));
            ctx.AddSceneService<OpsMapLayer>(59);
            ctx.AddSceneService<OpsBaseVisual>(60);
        }
    }
}
