using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Presentation.Str;

namespace BoscaliSummer.Features.Command.Presentation;

internal sealed class StrMfdPanel : MfdPage
{
    private const int PageBoard = 0, PageStatus = 1, PageCount = 2;
    private const int MaxLanes = StrViewModel.MaxFronts;

    private readonly CommandSettings settings;
    private readonly IStrHub hub;

    private int nationKey;

    private readonly List<StrPart>[] pageParts = { new List<StrPart>(24), new List<StrPart>(4) };
    private readonly string[] tabIds = new string[PageCount];
    private readonly Func<StrAct>[] tabActs = new Func<StrAct>[PageCount];
    private int staleMask;
    private string footerStatus, footerNote;
    private StrViewModel boundModel;
    private int boundRevision = -1;
    private float nextLog;

    private AvSection lanesSection;
    private readonly StrFrontLane[] lanes = new StrFrontLane[MaxLanes];

    private readonly AvRow[] sensors = new AvRow[3];
    private readonly AvRow[] orders = new AvRow[PoliticsText.MaxOrders];
    private readonly OrderLine[] orderLines = new OrderLine[PoliticsText.MaxOrders];
    private AvSection ordersSection;

    internal StrControls Controls { get; } = new StrControls();

    internal StrMfdPanel(CommandSettings config, IStrHub strHub)
        : base(MfdSlots.Str, "THEATER", "BoscaliStrategic.Screen", true, MfdMount.Claim,
            (AvIcon.Stack2, "BOARD"), (AvIcon.Radar2, "STATUS"))
    {
        Rail = new MfdRailInfo("THEATER", AvIcon.Territory, MfdRailGroup.War, 0);
        settings = config;
        hub = strHub;
    }

    public override bool Enabled => settings.Enabled.Value &&
        MissionProfile.AllowsModule("command") &&
        MissionProfile.AllowsModule("strategic-command");
    protected override float RefreshInterval => 0f;

    protected override void Clear()
    {
        nationKey = 0;
        StrNation.View = null;
        for (int i = 0; i < pageParts.Length; i++) pageParts[i].Clear();
        staleMask = 0;
        footerStatus = footerNote = null;
        Controls.Clear();
        boundModel = null;
        boundRevision = -1;
        lanesSection = null;
        ordersSection = null;
        for (int i = 0; i < lanes.Length; i++) lanes[i] = null;
        for (int i = 0; i < sensors.Length; i++) sensors[i] = null;
        for (int i = 0; i < orders.Length; i++) orders[i] = null;
        nextLog = 0f;
    }

    protected override void Tick()
    {
        if (!Screen.isActive) return;
        TickNation();
        TickBind();
    }

    private void TickBind()
    {
        if (Console == null) return;
        StrViewModel vm = hub.Current;
        if (vm == null || !vm.Built) return;
        if (ReferenceEquals(vm, boundModel) && hub.Revision == boundRevision) return;
        try
        {
            Bind();
        }
        catch (Exception e)
        {
            if (Time.unscaledTime >= nextLog)
            {
                nextLog = Time.unscaledTime + 5f;
                Log?.LogError("STR panel bind failed: " + e);
            }
        }
    }

    protected override RectTransform Build(RectTransform host, float height)
    {
        base.Build(host, height);
        Console.SetPage(PageBoard);
        Console.PageChanged += OnPageChanged;
        return Console.Root;
    }

    protected override void Compose(AvConsole console)
    {
        Clear();
        TabHelp.Apply(TabBar,
            "The live operation, the staff's proposals, the platforms, the war plan and the force balance.",
            "Sensors, the alert level and your chain of command.");
        for (int i = 0; i < PageCount; i++)
        {
            int page = i;
            tabIds[i] = StrControlIds.Tab(page);
            tabActs[i] = () => { console.SetPage(page); return new StrAct(StrWhy.None, ""); };
        }
        CountryStrip.Mount(console);
        BuildBoard(console.Page(PageBoard));
        BuildStatus(console.Page(PageStatus));
    }

    private T Add<T>(int page, AvFlow flow, T part) where T : StrPart
    {
        flow.Add(part);
        pageParts[page].Add(part);
        return part;
    }

    private void BuildBoard(AvFlow p)
    {
        Add(PageBoard, p, new StrNationTicker(p.Content, Controls, hub));
        Add(PageBoard, p, new StrBannerPart(p.Content, Controls, hub));

        Add(PageBoard, p, new StrPolicyRow(p.Content, Controls, hub, StrPolicyRow.Kind.Plan));
        Add(PageBoard, p, new StrHeroLane(p.Content, Controls, hub));
        for (int i = 0; i < StrViewModel.MaxProposals; i++) Add(PageBoard, p, new StrProposalTicket(p.Content, Controls, hub, i));
        Add(PageBoard, p, new StrPostureRow(p.Content, Controls, hub));
        lanesSection = p.Section(AvIcon.Map2, "PLATFORMS", StrPanelText.NotchCaption);
        for (int i = 0; i < MaxLanes; i++) lanes[i] = Add(PageBoard, p, new StrFrontLane(p.Content, Controls, hub, i));
        p.Section(AvIcon.Scale, "FORCE BALANCE", "OWN : HOSTILE, TRACKED ONLY");
        Add(PageBoard, p, new StrBalanceBar(p.Content, Controls, hub, vm => vm.Sectors, true));
        Add(PageBoard, p, new StrBalanceBar(p.Content, Controls, hub, vm => vm.Air, false));
        Add(PageBoard, p, new StrBalanceBar(p.Content, Controls, hub, vm => vm.Ground, false));
        Add(PageBoard, p, new StrBalanceBar(p.Content, Controls, hub, vm => vm.Airbases, true));
        BuildOrders(p);
    }

    private void BuildStatus(AvFlow p)
    {
        p.Section(AvIcon.Antenna, "SENSORS");
        for (int i = 0; i < sensors.Length; i++) sensors[i] = p.Add(new AvRow(p.Content));
        p.Section(AvIcon.AlertTriangle, "ALERT LEVEL");
        Add(PageStatus, p, new StrAlertRow(p.Content, Controls, hub));
        p.Section(AvIcon.UsersGroup, "CHAIN OF COMMAND", "READ ONLY");
        Add(PageStatus, p, new StrChainPart(p.Content, Controls, hub));
    }

    private void BuildOrders(AvFlow p)
    {
        ordersSection = p.Section(AvIcon.Scale, "ORDERS IN FORCE");
        for (int i = 0; i < orders.Length; i++)
        {
            orders[i] = p.Add(new AvRow(p.Content));
            orders[i].Help = "An order in force: a decision of ours or theirs with its clock, the cabinet's hold on the staff, or a war support threshold.";
        }
    }

    private void BindOrders()
    {
        if (ordersSection == null) return;
        NationView v = StrNation.View;
        ordersSection.SetShown(v != null);
        int n = v != null ? PoliticsText.Orders(v, orderLines) : 0;
        for (int i = 0; i < orders.Length; i++)
        {
            bool on = i < n;
            orders[i].SetShown(on);
            if (!on) continue;
            OrderLine line = orderLines[i];
            orders[i].Set((line.Side == 0 ? "OURS · " : line.Side == 1 ? "THEIRS · " : "NEXT · ") + line.Text, null, line.Value,
                line.Bad ? AvState.Danger : line.Side == 2 ? AvState.Inert : AvState.Ready);
        }
    }

    private static int OrdersKey(NationView v)
    {
        if (v == null) return 0;
        unchecked
        {
            int h = Mathf.RoundToInt(v.WarSupport) * 7 + v.PostureFloor * 3 + v.PostureCeiling + v.JetsDelta * 101 + v.EnemyDecided * 31 +
                    Mathf.CeilToInt(v.EnemyDecidedLeft) * 17 + (v.EnemyIntel ?? "").Length;
            for (int i = 0; i < Decisions.Count; i++) h = h * 31 + Mathf.CeilToInt(v.InForce[i]);
            return h;
        }
    }

    private void Bind()
    {
        AvConsole console = Console;
        StrViewModel vm = hub.Current;
        Controls.Clear();
        StrNation.Fill();
        for (int i = 0; i < PageCount; i++) Controls.Register(tabIds[i], null, tabActs[i]);
        int open = console.CurrentPage;
        staleMask = 0;
        for (int page = 0; page < PageCount; page++)
        {
            if (page != open) { staleMask |= 1 << page; continue; }
            List<StrPart> list = pageParts[page];
            for (int i = 0; i < list.Count; i++) list[i].Bind(vm);
        }
        if (open == PageBoard) { BindLanesSection(vm); BindOrders(); }
        if (open == PageStatus) BindSensors(vm);

        string note = ReferenceEquals(vm.FooterNote, StrWords.Flavour(vm.Mode)) ? "" : vm.FooterNote;
        if (!string.Equals(vm.FooterStatus, footerStatus) || !string.Equals(note, footerNote))
        {
            footerStatus = vm.FooterStatus; footerNote = note;
            console.Footer.Set(note.Length > 0 ? footerStatus + "\n" + note : footerStatus, vm.Stale ? AvState.Caution : AvState.Inert);
        }
        boundModel = vm;
        boundRevision = hub.Revision;
    }

    private void OnPageChanged(int page)
    {
        if ((staleMask & (1 << page)) == 0) return;
        boundRevision = -1;
        TickBind();
    }

    private void BindLanesSection(StrViewModel vm)
    {
        StrPagePlan plan = StrPagePlan.For(vm.Mode);
        bool any = false;
        if (plan.Lanes)
            for (int i = 0; i < vm.FrontCount && !any; i++) any = StrPagePlan.ShowsLane(vm.Mode, vm.Fronts[i]);
        lanesSection.SetShown(any);
        if (any) lanesSection.SetCaption(StrPanelText.LaneCaption(vm));
    }

    private float nextNation;

    private void TickNation()
    {
        if (Time.unscaledTime < nextNation) return;
        nextNation = Time.unscaledTime + 0.25f;
        int key = unchecked(StrNation.Refresh() * 31 + OrdersKey(StrNation.View));
        if (key == nationKey) return;
        nationKey = key;

        if (Console != null && Console.CurrentPage == PageBoard) boundRevision = -1;
        else staleMask |= 1 << PageBoard;
    }

    private void BindSensors(StrViewModel vm)
    {
        sensors[0].Set("RADARS", "FRIENDLY RADARS ONLINE", vm.RadarsText, vm.RadarsText == StrWords.Dash ? AvState.Inert : AvState.Info);
        sensors[1].Set("KNOWN AD", "ENEMY AIR DEFENCE YOUR SIDE KNOWS ABOUT. INTEL MAY BE INCOMPLETE", vm.KnownAdText, vm.KnownAdText == "NOT AVAILABLE" ? AvState.Inert : AvState.Info);
        sensors[2].Set("CONTESTED BASES", "AIRBASES UNDER CAPTURE", vm.ContestedBasesText, vm.ContestedBasesText == StrWords.Dash ? AvState.Inert : vm.ContestedBasesText == "0" ? AvState.Info : AvState.Caution);
    }
}
