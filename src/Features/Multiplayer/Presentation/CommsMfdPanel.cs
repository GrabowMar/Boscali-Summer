using System;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Multiplayer.Domain;
using BoscaliSummer.Features.Multiplayer.Runtime;

namespace BoscaliSummer.Features.Multiplayer.Presentation;

internal sealed partial class CommsMfdPanel : MfdPage
{
    private new const string Title = "Comms";
    private const float NoticeSeconds = 6f;
    private const float PlotWantedFor = 0.5f;

    private readonly CommsSettings settings;
    private readonly CommsService comms;
    private AvConsole console;
    private AvChip[] chips;
    private CommsAudienceCard audienceCard;
    private bool viewOpen;
    private float plotWantedUntil;

    public CommsMfdPanel(CommsSettings config, CommsService service)
        : base(MfdSlots.Comms, Title, "BoscaliComms.Screen", true, MfdMount.Host | MfdMount.Wrap | MfdMount.NoClamp,
            (AvIcon.Headset, "Calls"), (AvIcon.ListDetails, "Log"))
    {
        Rail = new MfdRailInfo("Comms", AvIcon.Headset, MfdRailGroup.Map, 0);
        settings = config;
        comms = service;
    }

    public override bool Enabled => settings.Enabled.Value && MissionProfile.AllowsModule("comms");
    protected override float RefreshInterval => 0.2f;

    internal AvPart[] BuildPlotPage(AvFlow page) => BuildMapPage(page);

    internal void RefreshPlot()
    {
        plotWantedUntil = Time.unscaledTime + PlotWantedFor;
        RefreshMap();
    }

    protected override void Clear()
    {
        console = null;
        chips = null;
        audienceCard = null;
        if (viewOpen) AvInput.Deselect();
        viewOpen = false;
        if (comms != null) comms.PanelOpen = false;
        shownTool = (CommsTool)255;
        shownPingKind = shownPenInk = shownPenWidth = -1;
        ResetLog();
    }

    protected override void Tick() => SetViewOpen(Visible || Time.unscaledTime < plotWantedUntil);

    private void SetViewOpen(bool open)
    {
        if (comms != null) comms.PanelOpen = open;
        if (viewOpen == open) return;
        viewOpen = open;
        if (!open) AvInput.Deselect();
    }

    protected override void Compose(AvConsole con)
    {
        console = con;
        con.SetEyebrow("MAP");
        chips = con.Chips(1);
        BuildCommsPage(con.Page(0));
        BuildLogPage(con.Page(1));
        con.Orders(0, "Calls go to your team; 'here' calls also ping your aircraft.");
        con.Orders(1, "Type a map label, press Pin label, then right-click the map. Mute hides a player on your screen only.");
    }

    private void BuildCommsPage(AvFlow p)
    {
        audienceCard = p.Add(new CommsAudienceCard(p.Content, isAll =>
        {
            if (comms == null) return;
            bool wantAll = comms.Channel == CommsChannel.All;
            if (wantAll != isAll)
            {
                comms.ToggleChannel();
                RefreshSoon();
            }
        }));

        p.Section(AvIcon.Message2, "Brevity calls", "always to your team · also pings you");
        p.Add(new CommsBrevityGrid(p.Content, call => { if (comms != null) comms.Call(call); }));

        BuildNetPage(p);
    }

    public override void Refresh()
    {
        AvConsole con = console != null ? console : Console;
        if (con == null || comms == null) return;
        CommsClientState state = comms.State;
        float now = Time.unscaledTime;

        bool online = comms.Online;
        string connText = comms.HostSilent ? "HOST SILENT"
            : !online ? "NO LINK"
            : comms.IsHost ? "LINK UP · HOSTING" : "LINK UP";
        if (chips != null && chips.Length > 0)
            chips[0].Set(connText, !online || comms.HostSilent ? AvState.Caution : AvState.Ready);

        if (audienceCard != null)
            audienceCard.Set(comms.Channel == CommsChannel.All, settings == null || settings.AllowAllChannel.Value);

        RefreshLog();

        string alert = comms.HostSilent
            ? "HOST NOT ANSWERING · NEEDS BOSCALI SUMMER"
            : state.Notice != null && state.NoticeIsError && now - state.NoticeAt < NoticeSeconds ? state.Notice : null;
        string prompt = comms.Tool != CommsTool.None ? comms.Prompt(comms.Tool) : null;
        string ambient = state.Notice != null && !state.NoticeIsError && now - state.NoticeAt < NoticeSeconds
            ? state.Notice
            : "";
        if (alert != null) con.Footer.Set(alert, AvState.Caution);
        else if (prompt != null) con.Footer.Set(prompt, AvState.Info);
        else con.Footer.Set(ambient, AvState.Inert);
    }

    private static string KeyName(KeyCode key)
    {
        switch (key)
        {
            case KeyCode.LeftShift: return "L-SHIFT";
            case KeyCode.RightShift: return "R-SHIFT";
            case KeyCode.LeftControl: return "L-CTRL";
            case KeyCode.LeftAlt: return "L-ALT";
            case KeyCode.Mouse2: return "MIDDLE MOUSE";
            case KeyCode.Mouse3: return "MOUSE 4";
            case KeyCode.Mouse4: return "MOUSE 5";
            default: return key.ToString().ToUpperInvariant();
        }
    }

    private static AvControl[] ButtonGrid(AvFlow page, AvControl.Spec[] specs, int columns, string[] helps = null)
    {
        AvButtonGrid grid = page.Add(new AvButtonGrid(page.Content, columns));
        var built = new AvControl[specs.Length];
        for (int i = 0; i < specs.Length; i++)
        {
            built[i] = grid.Add(specs[i]);
            if (helps != null && i < helps.Length) built[i].Help = helps[i];
        }
        return built;
    }

    private static void Tip(AvField field, string help) => AvHelpTip.Attach(field.Rect.gameObject, help);
}
