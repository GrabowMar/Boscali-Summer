using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Multiplayer.Domain;
using BoscaliSummer.Features.Multiplayer.Runtime;

namespace BoscaliSummer.Features.Multiplayer.Presentation;

/// <summary>
/// The Comms cockpit screen for pings, drawings and quick calls: this part sets up its Board and Net tabs, the link status
/// chip and the footer prompt.
/// </summary>
internal sealed partial class CommsMfdPanel : MfdPage
{
    private new static string Title => MfdStrings.Comms.Title;
    private const int TabBoard = 0, TabNet = 1;
    private const float NoticeSeconds = 6f;

    private readonly CommsSettings settings;
    private readonly CommsService comms;
    private AvChip[] chips;
    private CommsAudienceCard audienceCard;
    private AvConsole subscribedConsole;
    private bool viewOpen;

    public CommsMfdPanel(CommsSettings config, CommsService service)
        : base(MfdSlots.Comms, Title, "BoscaliComms.Screen", true, MfdMount.Host | MfdMount.Wrap,
            (AvIcon.Map2, "Board"), (AvIcon.UsersGroup, "Net"))
    {
        Rail = new MfdRailInfo(MfdStrings.Comms.Title, AvIcon.Headset, MfdRailGroup.Map, 0);
        settings = config;
        comms = service;
    }

    public override bool Enabled => settings.Enabled.Value && MissionProfile.AllowsModule("comms");
    protected override float RefreshInterval => 0.2f;

    protected override void Clear()
    {
        if (subscribedConsole != null)
        {
            subscribedConsole.PageChanged -= OnPageChanged;
            subscribedConsole = null;
        }
        chips = null;
        audienceCard = null;
        if (viewOpen) AvInput.Deselect();
        viewOpen = false;
        if (comms != null) comms.PanelOpen = false;
        ResetMap();
        ResetLog();
    }

    protected override void Tick() => SetViewOpen(Visible);

    private void SetViewOpen(bool open)
    {
        if (comms != null) comms.PanelOpen = open;
        if (viewOpen == open) return;
        viewOpen = open;
        if (!open) AvInput.Deselect();
    }

    private void OnPageChanged(int _) => RefreshSoon();

    protected override void Compose(AvConsole con)
    {
        con.SetEyebrow(MfdStrings.Comms.Map);
        chips = con.Chips(1);
        con.SetTabTip(TabBoard, MfdStrings.Comms.BoardTabTip);
        con.SetTabTip(TabNet, MfdStrings.Comms.NetTabTip);
        BuildMapPage(con.Page(TabBoard));
        BuildCommsPage(con.Page(TabNet));
        if (subscribedConsole != null) subscribedConsole.PageChanged -= OnPageChanged;
        subscribedConsole = con;
        if (subscribedConsole != null) subscribedConsole.PageChanged += OnPageChanged;
    }

    private void BuildCommsPage(AvFlow p)
    {
        p.Add(new CommsBrevityGrid(p.Content, call => { if (comms != null) comms.Call(call); }));
        BuildLogPage(p);
        BuildNetPage(p);
    }

    public override void Refresh()
    {
        AvConsole con = Console;
        if (con == null || comms == null) return;
        CommsClientState state = comms.State;
        float now = Time.unscaledTime;

        bool online = comms.Online;
        string connText = comms.HostSilent ? MfdStrings.Comms.HostSilent
            : !online ? MfdStrings.Comms.NoLink
            : comms.IsHost ? MfdStrings.Comms.LinkUpHosting : MfdStrings.Comms.LinkUp;
        if (chips != null && chips.Length > 0)
            chips[0].Set(connText, !online || comms.HostSilent ? AvState.Caution : AvState.Ready);

        if (con.CurrentPage == TabBoard)
        {
            if (audienceCard != null)
                audienceCard.Set(comms.Channel == CommsChannel.All, settings == null || settings.AllowAllChannel.Value);
            RefreshMap();
        }
        else
        {
            RefreshLog();
        }

        string alert = comms.HostSilent
            ? MfdStrings.Comms.HostNotAnsweringNeedsBoscaliSummer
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
            case KeyCode.LeftShift: return MfdStrings.Comms.LShift;
            case KeyCode.RightShift: return MfdStrings.Comms.RShift;
            case KeyCode.LeftControl: return MfdStrings.Comms.LCtrl;
            case KeyCode.LeftAlt: return MfdStrings.Comms.LAlt;
            case KeyCode.Mouse2: return MfdStrings.Comms.MiddleMouse;
            case KeyCode.Mouse3: return MfdStrings.Comms.Mouse4;
            case KeyCode.Mouse4: return MfdStrings.Comms.Mouse5;
            default: return key.ToString().ToUpperInvariant();
        }
    }

}
