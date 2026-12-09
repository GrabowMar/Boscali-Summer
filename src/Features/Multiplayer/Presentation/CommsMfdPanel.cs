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
    private new const string Title = "COMMS";
    private const float NoticeSeconds = 6f;
    private const float PlotWantedFor = 0.5f;

    private static readonly AvIcon[] CallIcons =
    {
        AvIcon.ArrowUpRight, AvIcon.AlertTriangle, AvIcon.Target, AvIcon.Radar2, AvIcon.AlertCircle,
        AvIcon.Clock, AvIcon.ArrowBackUp, AvIcon.CircleCheck, AvIcon.InfoCircle, AvIcon.X, AvIcon.Heart, AvIcon.Flag,
    };

    private readonly CommsSettings settings;
    private readonly CommsService comms;
    private AvConsole console;
    private AvChip[] chips;
    private AvSegmented audienceBar;
    private bool viewOpen;
    private float plotWantedUntil;

    public CommsMfdPanel(CommsSettings config, CommsService service)
        : base(MfdSlots.Comms, "COMMS", "BoscaliComms.Screen", true, MfdMount.Host | MfdMount.Wrap | MfdMount.NoClamp)
    {
        Rail = new MfdRailInfo("COMMS", AvIcon.Headset, MfdRailGroup.Map, 0);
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
        audienceBar = null;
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

    protected override void Compose(AvConsole console)
    {
        this.console = console;
        chips = console.Chips(2);
        BindAudienceChip();
        AvFlow page = console.Page(0);
        BuildCommsPage(page);
        console.Orders(0, "Calls go to your team; 'here' calls also ping your aircraft. Mute hides a player on your screen only.");
    }

    private void BuildCommsPage(AvFlow p)
    {
        AvCard audienceCard = p.Add(new AvCard(p.Content, p.Ticker, p.Inner, "NET AUDIENCE"));
        audienceBar = audienceCard.Flow.Add(new AvSegmented(
            audienceCard.Flow.Content,
            "TRANSMIT TO",
            new[] { "FACTION", "ALL" },
            () => comms != null && comms.Channel == CommsChannel.All ? 1 : 0,
            index =>
            {
                if (comms == null) return;
                bool wantAll = index == 1;
                if ((comms.Channel == CommsChannel.All) != wantAll)
                    comms.ToggleChannel();
                RefreshSoon();
            }));
        audienceBar.Options[0].Help = "FACTION: pings, labels and drawings reach your own side only.";
        audienceBar.Options[1].Help = "ALL: next mark reaches both factions once, then reverts to FACTION. Host can disable ALL.";

        BuildCallsPage(p);
        BuildNetPage(p);
    }

    private void BuildCallsPage(AvFlow p)
    {
        AvCard callsCard = p.Add(new AvCard(p.Content, p.Ticker, p.Inner, "QUICK BREVITY CALLS"));
        AvFlow cf = callsCard.Flow;
        cf.Section(AvIcon.Message2, "BREVITY CALLS", "ALWAYS TO TEAM");
        var callSpecs = new AvControl.Spec[CommsCatalog.Calls.Length];
        var callHelps = new string[callSpecs.Length];
        for (int i = 0; i < callSpecs.Length; i++)
        {
            int call = i;
            BrevityCall brevity = CommsCatalog.Calls[i];
            callSpecs[i] = new AvControl.Spec(brevity.Code, () => comms.Call(call), ToneStyle(brevity.Tone), CallIcons[i % CallIcons.Length]);
            callHelps[i] = brevity.Code + ": " + brevity.Meaning +
                (brevity.MarksPosition ? " Also pins a ping to your aircraft." : "") +
                " Always goes to your team.";
        }
        ButtonGrid(cf, callSpecs, 3, callHelps);
    }

    public override void Refresh()
    {
        AvConsole activeConsole = console != null ? console : Console;
        if (activeConsole == null || comms == null) return;
        CommsClientState state = comms.State;
        float now = Time.unscaledTime;

        bool online = comms.Online;
        string connText = comms.HostSilent ? "HOST SILENT"
            : !online ? "NO LINK"
            : comms.IsHost ? "LINK UP · HOSTING" : "LINK UP";
        if (chips != null && chips.Length >= 2)
        {
            chips[0].Set(connText, !online || comms.HostSilent ? AvState.Caution : AvState.Info);
            chips[1].Set(comms.Channel == CommsChannel.Team ? "NET TEAM · CHANGE" : "NET ALL · CHANGE",
                comms.Channel == CommsChannel.Team ? AvState.Ready : AvState.Caution);
            if (chips.Length >= 3)
                chips[2].Set(comms.Tool != CommsTool.None ? ToolCaption(comms.Tool, comms.PingKind) : "MAP FREE",
                    comms.Tool != CommsTool.None ? AvState.Info : AvState.Inert);
        }
        if (audienceBar != null) audienceBar.Refresh();
        RefreshLog();

        string alert = comms.HostSilent
            ? "HOST NOT ANSWERING \u00b7 NEEDS BOSCALI SUMMER"
            : state.Notice != null && state.NoticeIsError && now - state.NoticeAt < NoticeSeconds ? state.Notice : null;
        string prompt = comms.Tool != CommsTool.None ? comms.Prompt(comms.Tool) : null;
        string ambient = state.Notice != null && !state.NoticeIsError && now - state.NoticeAt < NoticeSeconds
            ? state.Notice
            : "";
        if (alert != null) activeConsole.Footer.Set(alert, AvState.Caution);
        else if (prompt != null) activeConsole.Footer.Set(prompt, AvState.Info);
        else activeConsole.Footer.Set(ambient, AvState.Inert);
    }

    private void BindAudienceChip()
    {
        Image hit = AvLay.Solid(chips[1].Rect, "Change audience", Color.clear);
        AvLay.Fill(hit.rectTransform);
        AvHit.On(hit).Click = _ => { comms.ToggleChannel(); RefreshSoon(); };
        AvHelpTip.Attach(hit.gameObject,
            "Change audience on any COM page. TEAM reaches your side; ALL reaches both sides for one post, then returns to TEAM. The host can disable ALL.");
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
