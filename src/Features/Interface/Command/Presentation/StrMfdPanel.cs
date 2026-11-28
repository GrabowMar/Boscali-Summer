using System;
using System.Collections.Generic;
using BepInEx.Logging;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.Command.Configuration;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Presentation.Str;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation
{
    internal sealed partial class StrMfdPanel : MonoBehaviour, ISceneService
    {
        private const float Width = AvTokens.PanelWidth;
        private const int PageBoard = 0, PageStatus = 1, PageCount = 2;
        private const int MaxLanes = StrViewModel.MaxFronts;

        private CommandSettings settings;
        private IStrHub hub;
        private ManualLogSource log;

        private readonly MfdPanelInstaller installer =
            new MfdPanelInstaller(MfdSlots.Str, "STR", "BoscaliStrategic.Screen", preferLeft: true);
        private MFDScreen screen => installer.Screen;
        private AvConsole console;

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

        internal static StrMfdPanel Active { get; private set; }

        internal AvConsole Console => console;

        internal StrControls Controls { get; } = new StrControls();

        internal bool ScreenActiveForAutomation => screen != null && screen.isActive;
        internal int PageForAutomation => console != null ? console.CurrentPage : -1;

        internal void Configure(CommandSettings config, IStrHub strHub, ManualLogSource logger)
        {
            Active = this;
            settings = config;
            hub = strHub;
            log = logger;
            installer.Log = logger;
            installer.Builder = BuildScreen;
        }

        public void ResetForScene()
        {
            if (installer.Root != null) installer.Root.SetActive(false);
            installer.Reset();
            ResetContent();
        }

        private void ResetContent()
        {
            console = null;
            nationKey = 0;
            StrNation.View = null;
            for (int i = 0; i < pageParts.Length; i++) pageParts[i].Clear();
            staleMask = 0;
            footerStatus = footerNote = null;
            Controls.Clear();
            boundModel = null;
            boundRevision = -1;
            lanesSection = null;
            for (int i = 0; i < lanes.Length; i++) lanes[i] = null;
            for (int i = 0; i < sensors.Length; i++) sensors[i] = null;
            nextLog = 0f;
        }

        private void OnEnable() => Active = this;

        private void OnDisable()
        {
            ResetForScene();
            if (Active == this) Active = null;
        }

        private void OnDestroy() => OnDisable();

        internal void OpenForAutomation(int page)
        {
            if (screen != null && !screen.isActive && installer.Bezel != null) installer.Bezel.onClick.Invoke();
            if (console != null) console.SetPage(Mathf.Clamp(page, 0, PageCount - 1));
            boundRevision = -1;
        }

        private void Update()
        {
            if (installer.Failed || settings == null || !settings.Enabled.Value) return;
            if (!installer.Tick()) return;

            if (!screen.isActive) return;
            TickNation();
            TickBind();
        }

        private void TickBind()
        {
            if (console == null || hub == null) return;
            StrViewModel vm = hub.Current;
            if (vm == null || !vm.Built) return;
            if (ReferenceEquals(vm, boundModel) && hub.Revision == boundRevision) return;
            try
            {
                Bind(false);
            }
            catch (Exception e)
            {
                if (Time.unscaledTime >= nextLog)
                {
                    nextLog = Time.unscaledTime + 5f;
                    log?.LogError("STR panel bind failed: " + e);
                }
            }
        }

        private RectTransform BuildScreen(RectTransform rootRect, float height)
        {
            ResetContent();
            console = AvConsole.Build(rootRect, "STR", "THEATER", PageCount, Width, height);
            TabHelp.Apply(console.Tabs(
                (AvIcon.Stack2, "BOARD"),
                (AvIcon.Radar2, "STATUS")),
                "The live operation, the staff's proposals, the platforms, the war plan and the force balance.",
                "Sensors, the alert level and your chain of command.");
            for (int i = 0; i < PageCount; i++)
            {
                int page = i;
                tabIds[i] = StrControlIds.Tab(page);
                tabActs[i] = () => { console.SetPage(page); return new StrAct(StrWhy.None, ""); };
            }
            BoscaliSummer.Core.Ui.CountryStrip.Mount(console);

            BuildBoard(console.Page(PageBoard));
            BuildStatus(console.Page(PageStatus));
            console.Finish();
            console.SetPage(PageBoard);
            console.PageChanged += OnPageChanged;
            return console.Root;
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

        internal void BindNow() => Bind(true);

        private void Bind(bool all)
        {
            if (console == null || hub == null) return;
            StrViewModel vm = hub.Current;
            Controls.Clear();
            StrNation.Fill();
            for (int i = 0; i < PageCount; i++) Controls.Register(tabIds[i], null, tabActs[i]);
            int open = console.CurrentPage;
            staleMask = 0;
            for (int page = 0; page < PageCount; page++)
            {
                if (!all && page != open) { staleMask |= 1 << page; continue; }
                List<StrPart> list = pageParts[page];
                for (int i = 0; i < list.Count; i++) list[i].Bind(vm);
            }
            if (all || open == PageBoard) { BindLanesSection(vm); BindOrders(); }
            if (all || open == PageStatus) BindSensors(vm);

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

            if (console != null && console.CurrentPage == PageBoard) boundRevision = -1;
            else staleMask |= 1 << PageBoard;
        }

        private void BindSensors(StrViewModel vm)
        {
            sensors[0].Set("RADARS", "FRIENDLY RADARS ONLINE", vm.RadarsText, vm.RadarsText == StrWords.Dash ? AvState.Inert : AvState.Info);
            sensors[1].Set("KNOWN AD", "ENEMY AIR DEFENCE YOUR SIDE KNOWS ABOUT. INTEL MAY BE INCOMPLETE", vm.KnownAdText, vm.KnownAdText == "NOT AVAILABLE" ? AvState.Inert : AvState.Info);
            sensors[2].Set("CONTESTED BASES", "AIRBASES UNDER CAPTURE", vm.ContestedBasesText, vm.ContestedBasesText == StrWords.Dash ? AvState.Inert : vm.ContestedBasesText == "0" ? AvState.Info : AvState.Caution);
        }
    }
}
