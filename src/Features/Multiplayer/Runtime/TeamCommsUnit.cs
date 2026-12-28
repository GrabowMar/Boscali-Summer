using System;
using UnityEngine;
using BoscaliSummer.Features.Multiplayer.Domain;
using BoscaliSummer.Features.Multiplayer.Patches;
using BoscaliSummer.Features.Multiplayer.Presentation;

namespace BoscaliSummer.Features.Multiplayer.Runtime;

/// <summary>
/// Installs the Comms screen, map layer and cockpit markers, registers the comms messages, and offers quick calls and pings
/// to other extensions through ports.
/// </summary>
internal sealed class TeamCommsUnit : ExtensionUnit
{
    public override string UnitId => "team-comms";

    public override Type[] PatchTypes => new[]
    {
        typeof(CommsMapControlsPatch),
    };

    public override void Install(ModuleContext ctx)
    {
        var settings = new CommsSettings(ctx);
        var commsNet = new CommsNet(ctx.Net);
        CommsService comms = ctx.AddSceneService<CommsService>(70);
        ctx.AddRunner(comms, TickMask.Frame);
        comms.Configure(settings, commsNet, ctx.Logger);
        commsNet.Configure(comms);
        ctx.OnTeardown(comms.Teardown);

        ctx.AddNetMessage<CommsUpMessage>(CommsWire.WriteUp, CommsWire.ReadUp, onServer: commsNet.ReceiveUp);
        ctx.AddNetMessage<CommsDownMessage>(CommsWire.WriteDown, CommsWire.ReadDown, onClient: commsNet.ReceiveDown);
        ctx.BindPeerAuth(commsNet.OnPeerAuthenticated);
        ctx.BindPeerDisconnect(commsNet.OnPeerDisconnected);

        ctx.BindState(
            () => CommsState.BoxSelectionBlocked = () => comms != null && comms.BlocksBoxSelection,
            () => CommsState.BoxSelectionBlocked = null);
        ctx.BindPort(CommsState.QuickCallsSlot, new CommsQuickCallsAdapter(comms));
        ctx.BindPort(CommsState.PingsSlot, new CommsPingsAdapter(comms));

        if (Application.isBatchMode) return;

        CommsMapLayer layer = ctx.AddSceneService<CommsMapLayer>(71);
        layer.Configure(settings, comms, ctx.Logger);

        CommsCockpitMarkers markers = ctx.AddRunner(new CommsCockpitMarkers(), TickMask.Frame, subsystem: "comms", resetOrder: 72);
        markers.Configure(settings, comms);
        ctx.BindState(markers.Enable, markers.Disable);

        ctx.AddMfdPage(new CommsMfdPanel(settings, comms));
        ctx.BindPort(CommsState.PlotScreenSlot, new CommsPlotScreenAdapter(settings));
    }

    private sealed class CommsQuickCallsAdapter : ICommsQuickCallsPort
    {
        private readonly CommsService comms;

        public CommsQuickCallsAdapter(CommsService comms) => this.comms = comms;

        public bool CanCall => comms != null && comms.CanQuickCall;
        public int CallCount => CommsCatalog.Calls.Length;
        public string CallLabel(int index) => CommsCatalog.ValidCall(index) ? CommsCatalog.Calls[index].Code : string.Empty;
        public void Call(int index) { if (comms != null) comms.Call(index); }
    }

    private sealed class CommsPingsAdapter : ICommsPingsPort
    {
        private readonly CommsService comms;

        public CommsPingsAdapter(CommsService comms) => this.comms = comms;

        public bool CanPing => comms != null && comms.CanQuickCall;

        public void SendWorldPing(string code, float gx, float gy, float gz)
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
        }
    }

    private sealed class CommsPlotScreenAdapter : ICommsPlotScreenPort
    {
        private readonly CommsSettings settings;

        public CommsPlotScreenAdapter(CommsSettings settings) => this.settings = settings;

        public bool On => settings != null && settings.Enabled.Value && MissionProfile.AllowsModule("comms");

        public bool ShowOnMap
        {
            get => settings != null && settings.ShowOnMap.Value;
            set { if (settings != null) settings.ShowOnMap.Value = value; }
        }
    }
}
