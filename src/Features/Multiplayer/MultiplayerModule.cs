using System;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Multiplayer.Domain;
using BoscaliSummer.Features.Multiplayer.Patches;
using BoscaliSummer.Features.Multiplayer.Presentation;
using BoscaliSummer.Features.Multiplayer.Runtime;

namespace BoscaliSummer.Features.Multiplayer;

internal sealed class MultiplayerModule : FeatureModule
{
    public override string Id => "multiplayer";
    public override string DisplayName => "Multiplayer, Comms & Compatibility";

    public override ModuleMetadata[] SubSystems => new[]
    {
        new ModuleMetadata("session", "Multiplayer session handshake and host settings"),
        new ModuleMetadata("comms", "Multiplayer tactical map and team comms"),
        new ModuleMetadata("player-spawn-priority", "Player spawn priority"),
        new ModuleMetadata("compatibility", "Compatibility"),
    };

    public override Type[] PatchTypes => new[]
    {
        typeof(CommsMapControlsPatch),
        typeof(PlayerSpawnPriorityPatch),
        typeof(LateJoinVehicleRegistryPatch),
        typeof(ParkedVehiclePosePatch),
        typeof(ParkedVehicleSendPatch),
        typeof(ParkedVehicleLatePosePatch),
    };

    public override void Install(ModuleContext ctx)
    {
        InstallSession(ctx);
        InstallComms(ctx);
        // Registered here, not by the client-only cockpit, so a dedicated server answers it too.
        ctx.AddNetMessage<JettisonRequest>(ExternalStores.Write, ExternalStores.Read, onServer: ExternalStores.Receive);
        ctx.Logger.LogInfo("Player spawn priority=server hangar AI eviction");

        if (!Application.isBatchMode)
            InstallCompatibility(ctx);
    }

    private static void InstallSession(ModuleContext ctx)
    {
        SessionNet session = ctx.AddComponent<SessionNet>();
        session.Configure(ctx.Registry, ctx.Net, ctx.Logger);
        ctx.AddNetMessage<SessionHello>(SessionNet.WriteHello, SessionNet.ReadHello, onServer: session.ReceiveHello);
        ctx.AddNetMessage<HostSettingsMessage>(SessionNet.WriteSettings, SessionNet.ReadSettings, onClient: session.ReceiveSettings);
        SessionState.Bind(() => session.BoscaliPeers, () => session.PeersOnOtherVersion,
            () => session.HostVersion, () => session.HostSilent, () => session.HostValues);
        ctx.OnTeardown(SessionState.Unbind);
    }

    private static void InstallComms(ModuleContext ctx)
    {
        var settings = new CommsSettings(ctx);
        var commsNet = new CommsNet(ctx.Net);
        CommsService comms = ctx.AddSceneService<CommsService>(70);
        comms.Configure(settings, commsNet, ctx.Logger);
        commsNet.Configure(comms);

        ctx.AddNetMessage<CommsUpMessage>(CommsWire.WriteUp, CommsWire.ReadUp, onServer: commsNet.ReceiveUp);
        ctx.AddNetMessage<CommsDownMessage>(CommsWire.WriteDown, CommsWire.ReadDown, onClient: commsNet.ReceiveDown);
        if (ctx.Net != null)
        {
            ctx.Net.ClientAuthenticated += commsNet.OnPeerAuthenticated;
            ctx.OnTeardown(() => ctx.Net.ClientAuthenticated -= commsNet.OnPeerAuthenticated);
        }

        CommsState.BoxSelectionBlocked = () => comms != null && comms.BlocksBoxSelection;
        CommsState.QuickCalls.Bind(
            () => comms != null && comms.CanQuickCall,
            () => CommsCatalog.Calls.Length,
            index => CommsCatalog.ValidCall(index) ? CommsCatalog.Calls[index].Code : string.Empty,
            index => { if (comms != null) comms.Call(index); });
        CommsState.Pings.Bind(
            () => comms != null && comms.CanQuickCall,
            (code, gx, gy, gz) =>
            {
                if (comms == null || !float.IsFinite(gx) || !float.IsFinite(gz)) return;
                int style = 0;
                if (!string.IsNullOrEmpty(code))
                {
                    for (int i = 0; i < CommsCatalog.Pings.Length; i++)
                    {
                        if (string.Equals(CommsCatalog.Pings[i].Code, code, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(CommsCatalog.Pings[i].Glyph, code, StringComparison.OrdinalIgnoreCase))
                        {
                            style = i;
                            break;
                        }
                    }
                }
                comms.Submit(new CommsIntent
                {
                    Op = CommsOp.Place,
                    Kind = (byte)CommsItemKind.Ping,
                    Channel = CommsChannel.Team,
                    Style = (byte)style,
                    Points = StrokeCodec.Point(gx, gz),
                });
            });
        ctx.OnTeardown(CommsState.Pings.Unbind);
        ctx.OnTeardown(CommsState.ClearBindings);

        if (Application.isBatchMode) return;

        CommsMapLayer layer = ctx.AddSceneService<CommsMapLayer>(71);
        layer.Configure(settings, comms, ctx.Logger);

        CommsCockpitMarkers markers = ctx.AddSceneService<CommsCockpitMarkers>(72);
        markers.Configure(settings, comms);

        ctx.AddMfdPage(new CommsMfdPanel(settings, comms));
        CommsState.PlotScreen.Bind(
            () => settings.Enabled.Value && MissionProfile.AllowsModule("comms"),
            () => settings.ShowOnMap.Value,
            v => settings.ShowOnMap.Value = v);
    }

    private static void InstallCompatibility(ModuleContext ctx)
    {
        var compatSettings = new CompatibilitySettings(ctx);
        CompatService service = ctx.AddSceneService<CompatService>(50);
        service.Configure(compatSettings, ctx.ClientSettings, ctx.Logger);
        ctx.OnTeardown(ForeignMods.ClearYields);
    }
}
