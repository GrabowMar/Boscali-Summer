using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx.Configuration;
using NuclearOption.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Support.Domain;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Presentation;

/// <summary>
/// OPS command console. FOB tab owns base deployment and doctrine growth; each branch tab offers direct
/// click-to-aim mission cards that drive the live tactical map reticle and fire on right-click.
/// </summary>
internal sealed partial class OpsSitesPanel : MfdPage
{
    internal const int TabFob = 0, TabSpace = 1, TabCyber = 2, TabSof = 3, TabFires = 4, TabCount = 5;
    private const int ActionsPerTab = 5, Levels = 3, TabFortify = 5, TabSecurity = 6, TabSkill = 7, RowGroups = 8;
    private static int ActionCount(int tab) => tab == TabSpace ? 5 : 3;

    /// <summary>The branch each tab runs; meaningless for the FOB tab.</summary>
    internal static readonly WarOpsFamily[] TabFamily = { default, WarOpsFamily.Space, WarOpsFamily.Cyber, WarOpsFamily.Sof, WarOpsFamily.Fires };

    private static readonly WarOpsActionId[,] TabActions =
    {
        { default, default, default, default, default },
        { WarOpsActionId.ReconPass, WarOpsActionId.MoverTracking, WarOpsActionId.AsatLaunch, WarOpsActionId.TungstenRod, WarOpsActionId.DropPod },
        { WarOpsActionId.JamRadar, WarOpsActionId.CommsBlackout, WarOpsActionId.AdNetDown, default, default },
        { WarOpsActionId.WatchPost, WarOpsActionId.Lase, WarOpsActionId.Sabotage, default, default },
        { WarOpsActionId.Barrage, WarOpsActionId.SmokeEmp, WarOpsActionId.PrecisionStrike, default, default },
    };

    private static readonly WarOpsSiteKind[,] TabAssets =
    {
        { default, default },
        { WarOpsSiteKind.Satellite, WarOpsSiteKind.LaunchPad },
        { WarOpsSiteKind.EwTruck, WarOpsSiteKind.DataCenter },
        { WarOpsSiteKind.SofCamp, default },
        { WarOpsSiteKind.Artillery, default },
    };

    private static readonly int[] TabAssetCount = { 0, 2, 2, 1, 1 };

    internal static int ActiveTab { get; private set; } = -1;
    internal static float ArmedRangeM { get; private set; }
    internal static WarOpsSiteKind ArmedSite { get; private set; }
    internal static int FocusRevision { get; private set; }

    private enum Cta : byte { Off, Fire, Aim, Unlock }
    private enum Pick : byte { None, Found, Move, MoveSat }

    private readonly struct Eval
    {
        public readonly Cta Cta;
        public readonly AvState State;
        public readonly string Status, Detail;
        public readonly float Gauge01;
        public readonly int UnlockTab, UnlockLevel;

        public Eval(Cta cta, AvState state, string status, string detail, float gauge01 = 0f, int unlockTab = 0, int unlockLevel = 1)
        {
            Cta = cta;
            State = state;
            Status = status;
            Detail = detail;
            Gauge01 = gauge01;
            UnlockTab = unlockTab;
            UnlockLevel = unlockLevel;
        }
    }

    private readonly struct Ctx
    {
        public readonly byte Side;
        public readonly bool HasFunds, HasOp, SpaceDenied, EnemySat, NoFob, BypassCosts;
        public readonly float FundsM, OpBalance, OpCap, OpRankPerMin, OpFobPerMin, OpTotalPerMin, GameTime;
        public readonly int PlayerRank;
        public readonly Vector2 Span;

        public Ctx(
            byte side,
            bool hasFunds, float fundsM,
            bool hasOp, float opBalance, float opCap, float opRankPerMin, float opFobPerMin, float opTotalPerMin, int playerRank,
            bool spaceDenied, bool enemySat, bool noFob, bool bypassCosts, float gameTime, Vector2 span)
        {
            Side = side;
            HasFunds = hasFunds;
            FundsM = fundsM;
            HasOp = hasOp;
            OpBalance = opBalance;
            OpCap = opCap;
            OpRankPerMin = opRankPerMin;
            OpFobPerMin = opFobPerMin;
            OpTotalPerMin = opTotalPerMin;
            PlayerRank = playerRank;
            SpaceDenied = spaceDenied;
            EnemySat = enemySat;
            NoFob = noFob;
            BypassCosts = bypassCosts;
            GameTime = gameTime;
            Span = span;
        }

        public bool CanAffordFunds(float costM) => BypassCosts || (HasFunds && FundsM >= costM);
        public bool CanAffordOp(float costOp) => BypassCosts || (HasOp && OpBalance >= costOp);
    }

    private readonly ConfigEntry<bool> enabled;
    private readonly ConfigEntry<KeyCode> callKey;
    private readonly List<WarOpsSiteView> sideSites = new List<WarOpsSiteView>(8);
    private readonly List<RaycastResult> raycastScratch = new List<RaycastResult>(16);

    private OpsHeaderBand headerBand;
    private OpsStrReturnHeaderPart strReturnHeader;
    private AvCard baseCard;
    private FobHeroOverview fobHero;
    private AvSection fobSection, pathSection;
    private GrowthBoard growth;
    private OpsTruckStrip truckStrip;

    private readonly OpsAssetDeck[] assetDecks = new OpsAssetDeck[TabCount];
    private readonly AvEmpty[] noBase = new AvEmpty[TabCount];
    private static readonly MfdPlate[] TabPlates = { MfdPlate.Camp, MfdPlate.Satellite, MfdPlate.Signals, MfdPlate.Helicopter, MfdPlate.Artillery };
    private readonly AvSection[] assetSections = new AvSection[TabCount];
    private readonly AvSection[] actionSections = new AvSection[TabCount];
    private readonly OpsMissionCard[,] missionCards = new OpsMissionCard[TabCount, ActionsPerTab];
    private readonly Cta[,] actionCta = new Cta[TabCount, ActionsPerTab];
    private readonly int[,] actionUnlockTab = new int[TabCount, ActionsPerTab];
    private readonly int[,] actionUnlockLevel = new int[TabCount, ActionsPerTab];

    private readonly byte[] levelScratch = new byte[OpsDoctrine.BranchCount];

    private OpsBaseWire ownBase;
    private bool hasOwnBase;
    private OpsFobStatus fobStatus;
    private readonly List<OpsFobModule> fobModules = new List<OpsFobModule>(10);
    private Pick pick;
    private int lastOpsRev = -1, lastWarRev = -1, lastFundsTenths = int.MinValue, lastOpBal = int.MinValue, lastRank = -1, lastPage = -1;
    private byte lastSide;
    private Pick lastPick;
    private bool armed, wasVisible, rightPickDown, lastArmed, lastNoFob, lastBypass, ticking;
    private WarOpsActionId armedId, lastArmedId;
    private Vector2 rightPickPos;
    private float nextPeriodicRefresh;
    private PointerEventData cachedPointerData;
    private EventSystem cachedEventSystem;
    private bool hdrInit, hdrHasFunds, hdrBypass, hdrHasOp, hdrAtCap, hdrNearCap, hdrHasBase, hdrNoFob, hdrMoving;
    private byte hdrSide;
    private int hdrFundsKey, hdrOpBal, hdrOpCap, hdrIncKey, hdrRankIncKey, hdrFobIncKey, hdrRank, hdrLive, hdrBuilt, hdrSlots;

    public OpsSitesPanel(ConfigEntry<bool> enabled, ConfigEntry<KeyCode> callKey)
        : base(MfdSlots.Ops, MfdStrings.Operations.Ops, "BoscaliOperations.Screen", true, MfdMount.Claim,
            (AvIcon.Flag, "FOB"), (AvIcon.Satellite, "Space"), (AvIcon.Radar2, "Cyber"), (AvIcon.Crosshair, "SOF"), (AvIcon.Bomb, "Fires"))
    {
        Rail = new MfdRailInfo(MfdStrings.Operations.OpsUpper, AvIcon.CallDown, MfdRailGroup.War, 2);
        this.enabled = enabled ?? throw new ArgumentNullException(nameof(enabled));
        this.callKey = callKey ?? throw new ArgumentNullException(nameof(callKey));
    }

    protected override float RefreshInterval => 0f;
    public override bool Enabled => enabled.Value && MissionProfile.AllowsModule("support");

    protected override void Clear()
    {
        if (Console != null) Console.PageChanged -= OnPageChanged;
        CloseFeed();
        growth = null;
        truckStrip = null;
        DisarmMapPicker();
        SupportFrontState.ClearAimPreview();
        headerBand = null;
        strReturnHeader = null;
        baseCard = null;
        fobHero = null;
        fobSection = pathSection = null;
        Array.Clear(assetDecks, 0, assetDecks.Length);
        Array.Clear(noBase, 0, noBase.Length);
        Array.Clear(assetSections, 0, assetSections.Length);
        Array.Clear(actionSections, 0, actionSections.Length);
        Array.Clear(missionCards, 0, missionCards.Length);
        Array.Clear(modes, 0, modes.Length);
        Array.Clear(actionCta, 0, actionCta.Length);
        Array.Clear(actionUnlockTab, 0, actionUnlockTab.Length);
        Array.Clear(actionUnlockLevel, 0, actionUnlockLevel.Length);
        sideSites.Clear();
        ownBase = null;
        hasOwnBase = false;
        fobStatus = default;
        fobModules.Clear();
        pick = lastPick = Pick.None;
        armed = wasVisible = rightPickDown = ticking = lastNoFob = lastBypass = false;
        armedId = lastArmedId = default;
        lastOpsRev = lastWarRev = lastPage = lastRank = -1;
        lastSide = 0;
        lastFundsTenths = lastOpBal = int.MinValue;
        lastArmed = false;
        nextPeriodicRefresh = 0f;
        cachedPointerData = null;
        cachedEventSystem = null;
        hdrInit = false;
        SetMapFocus(-1, 0f, default);
    }

    protected override RectTransform Build(RectTransform host, float height)
    {
        RectTransform root = base.Build(host, height);
        Refresh();
        return root;
    }

    protected override void Compose(AvConsole console)
    {
        Clear();
        console.PageChanged += OnPageChanged;
        console.SetEyebrow(MfdStrings.Operations.War);
        console.SetTabTip(TabFob, MfdStrings.OpsPanel.TabFobTip);
        console.SetTabTip(TabSpace, MfdStrings.OpsPanel.TabSpaceTip);
        console.SetTabTip(TabCyber, MfdStrings.OpsPanel.TabCyberTip);
        console.SetTabTip(TabSof, MfdStrings.OpsPanel.TabSofTip);
        console.SetTabTip(TabFires, MfdStrings.OpsPanel.TabFiresTip);
        headerBand = new OpsHeaderBand(console.Root);
        console.HeaderBand(headerBand);
        strReturnHeader = new OpsStrReturnHeaderPart(console.Root, OnReturnToStr);
        AvTip.Set(strReturnHeader.Button.Rect, MfdStrings.OpsPanel.ReturnToStrTip);
        console.HeaderRight(strReturnHeader, 96f);

        ComposeFob(console);
        for (int t = TabSpace; t < TabCount; t++)
        {
            int tab = t;
            AvFlow page = console.Page(t);
            if (tab == TabSpace) ComposeFeed(page);

            actionSections[t] = page.Section(TabIcon(t), MfdStrings.OpsPanel.Missions, MfdStrings.Operations.Standby);
            for (int a = 0; a < ActionsPerTab; a++)
            {
                int slot = a;
                WarOpsActionId act = TabActions[t, a];
                var card = missionCards[t, a] = page.Add(new OpsMissionCard(
                    page.Content,
                    ActionIcon(act),
                    () => ChangeMode(tab, slot),
                    () => OnActionButton(tab, slot),
                    () => OnUnlockLink(tab, slot)));
                if (act == default && a >= ActionCount(t)) card.SetShown(false);
            }

            assetSections[t] = page.Section(TabIcon(t), MfdStrings.Operations.Assets, MfdStrings.Operations.Value00Up);
            assetDecks[t] = page.Add(new OpsAssetDeck(page.Content, TabAssetCount[t], kind => FocusSiteKind(kind)));
            noBase[t] = page.Add(new AvEmpty(page.Content, TabIcon(t), TabPlates[t], MfdStrings.OpsPanel.FobRequiredShort,
                MfdStrings.OpsPanel.FobRequiredHint, tab == TabSpace ? 150f : 212f,
                new AvControl.Spec(MfdStrings.Operations.PlaceFob, () => OnUnlockLink(tab, 0), AvButtonStyle.Primary, AvIcon.Flag)));
            AvTip.Set(noBase[t].Action.Rect, MfdStrings.Tips.PlaceFob);
        }
    }

    private void ComposeFob(AvConsole console)
    {
        AvFlow page = console.Page(TabFob);
        fobSection = page.Section(AvIcon.Flag, MfdStrings.Operations.FobCommandPost, MfdStrings.Operations.NoFob);
        baseCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner));
        AvFlow bf = baseCard.Flow;
        fobHero = bf.Add(new FobHeroOverview(bf.Content, this));

        pathSection = page.Section(AvIcon.Building, MfdStrings.OpsPanel.BaseDevelopment, "--");
        growth = page.Add(new GrowthBoard(page.Content, this));
        page.Add(growth.Detail);
        truckStrip = page.Add(new OpsTruckStrip(page.Content, this));
    }

    protected override void Tick()
    {
        if (!Visible)
        {
            if (wasVisible)
            {
                wasVisible = false;
                CloseFeed();
                CancelArmedAndPick(playSound: false);
                SetMapFocus(-1, 0f, default);
            }
            return;
        }
        bool justShown = !wasVisible;
        wasVisible = true;
        if (!DynamicMap.mapMaximized && FeedLinked) CloseFeed();
        TickMapInteractions();
        if (Console != null && Console.CurrentPage == TabSpace) TickFeed();

        bool warUp = WarState.Available;
        byte side = warUp ? WarState.LocalSide : (byte)0;
        bool noFob = SupportFrontState.OpsWithoutFob;
        bool bypass = BypassCosts;
        ReadLocalResources(side, out bool hasFunds, out float fundsM, out bool hasOp, out WarOpsOpView opView, out int rank);
        int fundsTenths = hasFunds ? Mathf.RoundToInt(fundsM * 10f) : int.MinValue;
        int opBal = hasOp ? Mathf.FloorToInt(opView.Balance) : int.MinValue;
        bool dirty = WarState.OpsRevision != lastOpsRev || side != lastSide ||
                     fundsTenths != lastFundsTenths || opBal != lastOpBal || rank != lastRank || bypass != lastBypass ||
                     (Console != null ? Console.CurrentPage : -1) != lastPage ||
                     armed != lastArmed || armedId != lastArmedId || pick != lastPick || noFob != lastNoFob ||
                     ((ticking || (warUp ? WarState.Revision : -1) != lastWarRev) && Time.unscaledTime >= nextPeriodicRefresh);
        if (dirty || justShown) Refresh();
        if (justShown && Console != null)
        {
            int curTab = Console.CurrentPage;
            if (fobHero != null && fobHero.Owner != null) fobHero.Owner.Relayout();
            Console.Relayout();
            Console.Page(curTab).Relayout();
        }
    }

    public override void Refresh()
    {
        if (Console == null || headerBand == null) return;
        nextPeriodicRefresh = Time.unscaledTime + 0.5f;
        bool warUp = WarState.Available;
        byte side = warUp ? WarState.LocalSide : (byte)0;
        bool noFob = SupportFrontState.OpsWithoutFob;
        bool bypass = BypassCosts;
        ReadLocalResources(side, out bool hasFunds, out float fundsM, out bool hasOp, out WarOpsOpView opView, out int rank);
        int tab = Mathf.Clamp(Console.CurrentPage, 0, TabCount - 1);
        if (side != lastSide) { CancelArmedAndPick(false); CloseFeed(); }

        lastOpsRev = WarState.OpsRevision;
        lastWarRev = warUp ? WarState.Revision : -1;
        lastSide = side;
        lastFundsTenths = hasFunds ? Mathf.RoundToInt(fundsM * 10f) : int.MinValue;
        lastOpBal = hasOp ? Mathf.FloorToInt(opView.Balance) : int.MinValue;
        lastRank = rank;
        lastPage = Console.CurrentPage;
        lastArmed = armed;
        lastArmedId = armedId;
        lastPick = pick;
        lastNoFob = noFob;
        lastBypass = bypass;

        WarSnapshotView snap = warUp ? WarState.Snapshot : WarSnapshotView.Empty;
        float gameTime = WarState.GameTime;
        CollectSideSites(side);

        float opCap = hasOp && opView.Cap > 0f ? opView.Cap : OpsEconomy.OpCap(0);
        var c = new Ctx(
            side,
            hasFunds, fundsM,
            hasOp, hasOp ? opView.Balance : 0f, opCap,
            hasOp ? opView.RankPerMin : OpsEconomy.RankOpPerMin(rank),
            hasOp ? opView.FobPerMin : 0f,
            hasOp ? opView.TotalPerMin : OpsEconomy.RankOpPerMin(rank),
            rank,
            side != 0 && OpsService.HasSpaceDenial(snap.Effects, side, gameTime),
            side != 0 && HasAliveEnemySatellite(side),
            noFob, bypass, gameTime, TheaterFrame.Resolve());

        int live = 0;
        ticking = hasOwnBase && (fobStatus.Inbound > 0 || ownBase.Moving);
        if (hasOwnBase && !ticking)
            for (int i = 0; i < ownBase.Modules.Length; i++)
                if (ownBase.Modules[i].State == OpsService.ModuleEnRoute) { ticking = true; break; }
        for (int i = 0; i < sideSites.Count; i++)
        {
            WarOpsSiteView s = sideSites[i];
            if (s.Alive && s.ActiveUntil > gameTime) live++;
            if (s.ActiveUntil > gameTime || s.CooldownUntil > gameTime || (tab == TabSpace && s.Kind == WarOpsSiteKind.Satellite && s.Alive)) ticking = true;
        }
        BindHeader(in c, live);
        if (strReturnHeader != null) strReturnHeader.SetShown(warUp);
        if (tab == TabFob) BindFob(in c);
        else
        {
            if (tab == TabSpace) BindFeed(in c);
            int ready = 0;
            int count = ActionCount(tab);
            for (int a = 0; a < ActionsPerTab; a++)
            {
                if (a >= count) { missionCards[tab, a].SetShown(false); continue; }
                missionCards[tab, a].SetShown(true);
                if (BindMissionCard(tab, a, in c)) ready++;
            }
            actionSections[tab].SetCaption(c.Side == 0 ? MfdStrings.Operations.Standby
                : c.NoFob ? MfdStrings.OpsPanel.NoFobReady(ready)
                : !hasOwnBase ? ""
                : MfdStrings.Operations.Ready(ready.ToString(CultureInfo.InvariantCulture)));
            BindAssetDeck(tab, in c);
        }
        BindFooter(tab, in c);

        float armedRange = 0f;
        WarOpsSiteKind armedSite = default;
        if (tab != TabFob && armed && OpsDefinitions.TryGetAction(armedId, out OpsActionDef armedDef) && armedDef.Family != WarOpsFamily.Space)
        {
            armedRange = c.NoFob ? 0f : Authority.Apply(armedDef).RangeM;
            armedSite = armedDef.RequiredSite;
        }
        if (tab != TabFob && armed) PublishAimPreview(in c);
        else if (tab == TabSpace && pick == Pick.MoveSat) PublishMoveSatPreview(in c);
        else SupportFrontState.ClearAimPreview();

        SetMapFocus(Visible ? tab : -1, armedRange, armedSite);
    }

    private void OnPageChanged(int page)
    {
        CloseFeed();
        CancelArmedAndPick(playSound: false);
        Refresh();
    }

    // ---- binding ----

    private void BindHeader(in Ctx c, int live)
    {
        OpsKpiDeck kpi = headerBand.Kpis;
        if (c.Side == 0)
        {
            if (!hdrInit || hdrSide != 0)
            {
                hdrInit = true;
                hdrSide = 0;
                kpi.Set(0, "--", "", AvState.Inert, MfdStrings.OpsPanel.FundsEmptyTip);
                kpi.Set(1, "--", "", AvState.Inert, MfdStrings.OpsPanel.OpsPointsEmptyTip);
                kpi.Set(2, "--", "", AvState.Inert, MfdStrings.OpsPanel.OpIncomeEmptyTip);
                kpi.Set(3, "--", "", AvState.Inert, MfdStrings.OpsPanel.BaseEmptyTip);
            }
        }
        else
        {
            bool reset = !hdrInit || hdrSide == 0;
            hdrInit = true;
            hdrSide = c.Side;

            // 0: FOB Funds ($M)
            int fundsKey = c.HasFunds ? Mathf.RoundToInt(c.FundsM * 100f) : int.MinValue;
            if (reset || c.HasFunds != hdrHasFunds || c.BypassCosts != hdrBypass || fundsKey != hdrFundsKey)
            {
                hdrHasFunds = c.HasFunds;
                hdrBypass = c.BypassCosts;
                hdrFundsKey = fundsKey;
                string fundsVal = c.HasFunds ? OpsEconomy.FormatMoney(c.FundsM) : "--";
                AvState fundsSt = !c.HasFunds ? AvState.Inert
                    : c.BypassCosts ? AvState.Ready
                    : c.FundsM < OpsEconomy.RelocateCost ? AvState.Danger
                    : c.FundsM < OpsEconomy.FoundCost ? AvState.Caution
                    : AvState.Ready;
                string fundsTip = MfdStrings.OpsPanel.FundsTip(fundsVal,
                    OpsEconomy.FormatMoney(OpsEconomy.FoundCost),
                    OpsEconomy.FormatMoney(OpsEconomy.RelocateCost),
                    OpsEconomy.FormatMoney(OpsEconomy.ReinforceCost),
                    c.BypassCosts);
                kpi.Set(0, fundsVal, c.BypassCosts ? MfdStrings.OpsPanel.Free : "", fundsSt, fundsTip);
            }

            // 1: Ops Points (balance / cap OP)
            int opBal = Mathf.FloorToInt(c.OpBalance);
            int opCap = Mathf.RoundToInt(c.OpCap);
            bool atCap = c.HasOp && c.OpCap > 0f && c.OpBalance >= c.OpCap - 0.5f;
            bool nearCap = c.HasOp && c.OpCap > 0f && c.OpBalance >= c.OpCap * 0.92f;
            bool opPresenceChanged = c.HasOp != hdrHasOp;
            if (reset || opPresenceChanged || opBal != hdrOpBal || opCap != hdrOpCap || atCap != hdrAtCap || nearCap != hdrNearCap)
            {
                hdrOpBal = opBal;
                hdrOpCap = opCap;
                hdrAtCap = atCap;
                hdrNearCap = nearCap;
                kpi.Fill = c.HasOp && c.OpCap > 0f ? c.OpBalance / c.OpCap : 0f;
                AvState opSt = !c.HasOp ? AvState.Inert
                    : opBal < 12 ? AvState.Danger
                    : opBal < 20 ? AvState.Caution
                    : nearCap ? AvState.Info
                    : AvState.Ready;
                string opTip = MfdStrings.OpsPanel.OpTip(opBal, opCap, atCap);
                kpi.Set(1,
                    c.HasOp ? opBal.ToString(CultureInfo.InvariantCulture) : "--",
                    c.HasOp ? MfdStrings.OpsPanel.OfCap(opCap.ToString(CultureInfo.InvariantCulture)) : "",
                    opSt, opTip);
            }

            // 2: OP Income (+X.X/m)
            int incKey = Mathf.RoundToInt(c.OpTotalPerMin * 100f);
            int rankIncKey = Mathf.RoundToInt(c.OpRankPerMin * 100f);
            int fobIncKey = Mathf.RoundToInt(c.OpFobPerMin * 100f);
            if (reset || opPresenceChanged || incKey != hdrIncKey || rankIncKey != hdrRankIncKey || fobIncKey != hdrFobIncKey || c.PlayerRank != hdrRank)
            {
                hdrIncKey = incKey;
                hdrRankIncKey = rankIncKey;
                hdrFobIncKey = fobIncKey;
                hdrRank = c.PlayerRank;
                string incVal = c.HasOp ? OpsEconomy.FormatOpRate(c.OpTotalPerMin) : "--";
                string incTip = MfdStrings.OpsPanel.OpIncomeTip(incVal, c.PlayerRank, OpsEconomy.FormatOpRate(c.OpRankPerMin), OpsEconomy.FormatOpRate(c.OpFobPerMin));
                kpi.Set(2, incVal, "", !c.HasOp ? AvState.Inert : c.OpTotalPerMin > 0f ? AvState.Ready : AvState.Info, incTip);
            }
            hdrHasOp = c.HasOp;

            // 3: Base / Active (compact capacity + active tasks)
            int slots = 0, built = 0;
            bool moving = false;
            if (hasOwnBase)
            {
                OpsAuthority auth = c.NoFob ? OpsAuthority.Maximum : ownBase.Authority;
                slots = OpsDoctrine.Slots(ownBase.BuiltLevels(levelScratch), auth);
                built = ownBase.Doctrine.Built;
                moving = ownBase.Moving;
            }
            if (reset || hasOwnBase != hdrHasBase || c.NoFob != hdrNoFob || live != hdrLive || built != hdrBuilt || slots != hdrSlots || moving != hdrMoving)
            {
                hdrHasBase = hasOwnBase;
                hdrNoFob = c.NoFob;
                hdrLive = live;
                hdrBuilt = built;
                hdrSlots = slots;
                hdrMoving = moving;
                string actTag = live > 0 ? MfdStrings.OpsPanel.LiveCount(live.ToString(CultureInfo.InvariantCulture)) : "";
                if (!hasOwnBase)
                {
                    string baseVal = c.NoFob ? MfdStrings.OpsPanel.Bypass : MfdStrings.Operations.NoFob;
                    string baseTip = c.NoFob
                        ? MfdStrings.OpsPanel.NoFobBaseTip(live)
                        : MfdStrings.OpsPanel.NoFobDeployedTip(live);
                    kpi.Set(3, baseVal, actTag, c.NoFob || live > 0 ? AvState.Caution : AvState.Inert, baseTip);
                }
                else
                {
                    string slotVal = built.ToString(CultureInfo.InvariantCulture) + "/" + slots.ToString(CultureInfo.InvariantCulture);
                    string unitVal = moving ? MfdStrings.Operations.Moving : actTag;
                    string baseTip = MfdStrings.OpsPanel.BaseSlotsTip(slotVal, OpsPanelText.SlotTag(built, slots), live, moving);
                    kpi.Set(3, slotVal, unitVal,
                        moving || slots <= 0 || built > slots || live > 0 ? AvState.Caution : AvState.Ready, baseTip);
                }
            }
        }
        bool bandChanged = headerBand.Strip.Bind(in c, hasOwnBase ? ownBase : null);
        bandChanged |= BindAimBanner();
        if (bandChanged) Console.Relayout();
    }

    private bool BindAimBanner()
    {
        if (armed && OpsDefinitions.TryGetAction(armedId, out OpsActionDef def))
            return headerBand.ShowAim(AvIcon.Target,
                MfdStrings.OpsPanel.AimFireTitle(MixedTitle(def.Label).ToUpperInvariant()),
                MfdStrings.OpsPanel.AimAbortBody);
        if (pick == Pick.MoveSat)
            return headerBand.ShowAim(AvIcon.CurrentLocation,
                MfdStrings.OpsPanel.AimRepositionSat,
                MfdStrings.OpsPanel.AimAbortBody);
        if (pick == Pick.Found || pick == Pick.Move)
            return headerBand.ShowAim(AvIcon.MapPin,
                pick == Pick.Found ? MfdStrings.OpsPanel.AimPlaceFob : MfdStrings.OpsPanel.AimRelocateFob,
                MfdStrings.OpsPanel.AimAbortBody);
        return headerBand.HideAim();
    }

    private void BindFob(in Ctx c)
    {
        bool btnChanged = false;
        fobHero.Bind(this, in c, ref btnChanged);
        growth.Bind(this, in c, ref btnChanged);
        fobHero.BindBlueprint(hasOwnBase ? ownBase : null, growth.SelectedModule);
        truckStrip.Bind(hasOwnBase ? ownBase : null, c.GameTime);
        if (btnChanged)
        {
            if (fobHero != null && fobHero.Owner != null) fobHero.Owner.Relayout();
            Console.Page(TabFob).Relayout();
        }
    }

    private void BindAssetDeck(int tab, in Ctx c)
    {
        OpsAssetDeck deck = assetDecks[tab];
        int count = TabAssetCount[tab];
        noBase[tab].SetShown(c.Side != 0 && !hasOwnBase && !c.NoFob);
        if (!hasOwnBase && !c.NoFob && !(tab == TabSpace && TryLaunch(c.Side, c.GameTime, out _)))
        {
            assetSections[tab].SetShown(false);
            deck.SetShown(false);
            return;
        }
        assetSections[tab].SetShown(true);
        deck.SetShown(true);
        int up = 0;
        for (int i = 0; i < count; i++)
        {
            WarOpsSiteKind kind = TabAssets[tab, i];
            string title = kind == WarOpsSiteKind.DataCenter && (!hasOwnBase || ownBase.Doctrine.Cyber < 3)
                ? MixedTitle(OpsDoctrine.Def(OpsModule.NetworkCell).Name) : MixedTitle(SiteDisplayName(kind));
            if (c.Side == 0)
            {
                deck.Bind(i, kind, title, MfdStrings.OpsPanel.SatStandby, MfdStrings.Operations.StandbyLabel, 0f, AvState.Inert, canFocus: false);
                continue;
            }
            bool orbital = kind == WarOpsSiteKind.Satellite;
            if (!TryBestSite(kind, out WarOpsSiteView s) || !s.Alive)
            {
                if (orbital && TryLaunch(c.Side, c.GameTime, out OpsLaunchWire launch))
                {
                    ticking = true;
                    deck.Bind(i, kind, title, MfdStrings.OpsPanel.Ascent, MfdStrings.OpsPanel.OrbitIn(Clock(launch.End - c.GameTime)),
                        Mathf.InverseLerp(launch.Start, launch.End, c.GameTime), AvState.Caution, canFocus: true);
                }
                else if (orbital && c.SpaceDenied)
                    deck.Bind(i, kind, title, MfdStrings.OpsPanel.ShotDown, MfdStrings.Operations.SpaceDenied, 0f, AvState.Danger, canFocus: false);
                else if (c.NoFob)
                    deck.Bind(i, kind, title, MfdStrings.OpsPanel.Cheat, MfdStrings.OpsPanel.ReadyNoFob, 1f, AvState.Info, canFocus: false);
                else if (orbital && hasOwnBase && ownBase.Doctrine.Space > 0)
                    deck.Bind(i, kind, title, MfdStrings.OpsPanel.SatStandby, MfdStrings.OpsPanel.AwaitingLaunch, 0f, AvState.Info, canFocus: false);
                else
                {
                    OpsModule needed = orbital ? OpsModule.GroundStation : OpsService.AnchorOf(kind);
                    bool lost = hasOwnBase && ownBase.TryGetModule(needed, out OpsModuleWire wire) && wire.State == OpsService.ModuleLost;
                    string detail = !hasOwnBase ? MfdStrings.Operations.FoundFobFirst :
                        MfdStrings.OpsPanel.ActionBuildOrRebuild(lost, MixedTitle(OpsDoctrine.Def(needed).Name));
                    deck.Bind(i, kind, title, lost ? MfdStrings.OpsPanel.Lost : orbital ? MfdStrings.OpsPanel.Offline : MfdStrings.OpsPanel.NotBuilt, detail, 0f,
                        lost ? AvState.Danger : AvState.Inert, canFocus: false);
                }
                continue;
            }
            if (!orbital && hasOwnBase && ownBase.TryGetModule(OpsService.AnchorOf(kind), out OpsModuleWire anchor))
            {
                if (ownBase.Moving || anchor.State == OpsService.ModuleEnRoute)
                {
                    string eta = anchor.Eta > c.GameTime ? MfdStrings.OpsPanel.TruckEta(Clock(anchor.Eta - c.GameTime)) : MfdStrings.Operations.TruckEnRoute;
                    deck.Bind(i, kind, title, ownBase.Moving ? MfdStrings.OpsPanel.Moving : MfdStrings.OpsPanel.Inbound, eta, 0f, AvState.Caution, canFocus: true);
                    continue;
                }
                if (!c.NoFob && BlockedBy(ownBase, OpsDoctrine.Def((OpsModule)anchor.Module), out string blocked))
                {
                    deck.Bind(i, kind, title, MfdStrings.OpsPanel.Paused, blocked, 0f, AvState.Caution, canFocus: true);
                    continue;
                }
            }

            up++;
            string siteZone = orbital ? SatelliteWhere(in c) : MfdStrings.OpsPanel.TierTag(s.Tier) + " · " + MixedTitle(ZoneShort(s.ZoneId));
            float trace = kind == WarOpsSiteKind.DataCenter ? TraceNow(in c) : 0f;
            string traced = trace >= 1f ? MfdStrings.OpsPanel.Traced(Mathf.RoundToInt(trace)) : null;
            float teamLeft = kind == WarOpsSiteKind.SofCamp && hasOwnBase ? ownBase.TeamUntil - c.GameTime : 0f;
            ticking |= traced != null || teamLeft > 0f;
            if (s.ActiveUntil > c.GameTime)
            {
                float frac = Mathf.InverseLerp(s.ActiveFrom, s.ActiveUntil, c.GameTime);
                string detail = string.IsNullOrEmpty(s.ActiveActionLabel) ? siteZone : MixedTitle(s.ActiveActionLabel);
                if (s.Stage == 1) detail += " · " + Clock(s.ActiveUntil - c.GameTime);
                if (traced != null) detail += " · " + traced;
                deck.Bind(i, kind, title, StageChip(in s, c.GameTime), detail, frac, AvState.Caution, canFocus: true);
            }
            else if (s.CooldownUntil > c.GameTime)
            {
                float frac = Mathf.InverseLerp(Mathf.Max(s.ActiveFrom, s.ActiveUntil), s.CooldownUntil, c.GameTime);
                deck.Bind(i, kind, title, MfdStrings.OpsPanel.CooldownTag(Sec(s.CooldownUntil - c.GameTime)), traced ?? siteZone, frac, AvState.Info, canFocus: true);
            }
            else if (traced != null)
                deck.Bind(i, kind, title, traced, siteZone, trace / OpsTrace.Full, trace >= 50f ? AvState.Caution : AvState.Info, canFocus: true);
            else if (teamLeft > 0f)
                deck.Bind(i, kind, title, MfdStrings.OpsPanel.TeamOut, MfdStrings.OpsPanel.TeamWaits(MixedTitle(ZoneShortAt(s.TargetX, s.TargetZ)), Clock(teamLeft)),
                    teamLeft / OpsOrders.TeamHoldS, AvState.Ready, canFocus: true);
            else
            {
                float health = Mathf.Clamp01(s.Health01);
                string chip = !orbital && health < 0.995f ? MfdStrings.OpsPanel.HpPercent(Mathf.RoundToInt(100f * health)) : MfdStrings.OpsPanel.Ready;
                deck.Bind(i, kind, title, chip, siteZone, health, !orbital && health < 0.5f ? AvState.Caution : AvState.Ready, canFocus: true);
            }
        }
        assetSections[tab].SetCaption(c.Side == 0 ? MfdStrings.Operations.Standby : MfdStrings.Operations.UpFormat(up.ToString(CultureInfo.InvariantCulture), count.ToString(CultureInfo.InvariantCulture)));
    }

    private bool BindMissionCard(int tab, int slot, in Ctx c)
    {
        WarOpsActionId id = TabActions[tab, slot];
        OpsMissionCard card = missionCards[tab, slot];
        if (!OpsDefinitions.TryGetAction(id, out OpsActionDef stock))
        {
            card.SetShown(false);
            actionCta[tab, slot] = Cta.Off;
            return false;
        }
        bool live = TryBestSite(stock.RequiredSite, out WarOpsSiteView site) && site.ActiveUntil > c.GameTime && site.ActiveAction == id;
        OpsActionDef def = OpsOrders.Configure(stock, live ? site.Mode : modes[(int)id]);
        Eval e = Evaluate(tab, in def, in c);
        actionCta[tab, slot] = e.Cta;
        actionUnlockTab[tab, slot] = e.UnlockTab;
        actionUnlockLevel[tab, slot] = e.UnlockLevel;

        bool isArmed = armed && armedId == id;
        bool canSwitch = OpsOrders.Valid(id, 1);
        string modeLabel = canSwitch ? ModeName(in def) : id == WarOpsActionId.AsatLaunch ? MfdStrings.OpsPanel.Orbit : "";
        float cost = MissionCost(c.Side, in def, c.NoFob);
        string costText = OpsEconomy.FormatOp(cost);
        string statusText = isArmed ? MfdStrings.OpsPanel.Armed : e.Detail;
        AvState st = isArmed ? AvState.Caution : e.State;

        bool compactLock = e.Cta == Cta.Unlock && !hasOwnBase;
        card.Bind(
            id: id,
            title: MixedTitle(def.Label),
            summary: EffectSummary(in def),
            modeLabel: modeLabel,
            modeEnabled: !live && (canSwitch || (id == WarOpsActionId.AsatLaunch && c.EnemySat)),
            modeActive: def.Mode == 1,
            costText: costText,
            saved01: !c.HasOp || c.BypassCosts || cost <= 0f ? 1f : c.OpBalance / cost,
            gauge01: e.Gauge01,
            statusText: statusText,
            state: st,
            armed: isArmed,
            cta: e.Cta,
            actionStatus: e.Status,
            compactLock: compactLock);

        return e.Cta == Cta.Aim || e.Cta == Cta.Fire;
    }

    private void BindFooter(int tab, in Ctx c)
    {
        if (armed && OpsDefinitions.TryGetAction(armedId, out OpsActionDef def))
        {
            Console.Footer.Set(MfdStrings.OpsPanel.AimFireFooter(MixedTitle(def.Label)), AvState.Caution);
            return;
        }
        if (pick != Pick.None)
        {
            Console.Footer.Set(
                pick == Pick.Found ? MfdStrings.Operations.FooterPlaceFob
                : pick == Pick.MoveSat ? MfdStrings.OpsPanel.FooterRepositionSat
                : MfdStrings.Operations.FooterMoveFob, AvState.Caution);
            return;
        }
        if (c.Side == 0) { Console.Footer.Set(MfdStrings.Operations.OpsStandbyNoActiveTheater, AvState.Inert); return; }
        if (tab == TabFob) { BindFobFooter(in c); return; }
        if (c.NoFob) { Console.Footer.Set(MfdStrings.OpsPanel.NoFobActiveFooter, AvState.Caution); return; }
        if (!hasOwnBase) { Console.Footer.Set("", AvState.Inert); return; }
        Console.Footer.Set(callKey.Value == KeyCode.None || tab == TabSpace ? ""
            : MfdStrings.OpsPanel.InFlightCallKey(callKey.Value.ToString()), AvState.Ready);
    }

    // ---- evaluation ----

    private Eval Evaluate(int tab, in OpsActionDef def, in Ctx c)
    {
        if (c.Side == 0)
            return new Eval(Cta.Off, AvState.Inert, MfdStrings.Operations.Standby, MfdStrings.Operations.JoinASideToUseOps);

        bool satellite = def.RequiredSite == WarOpsSiteKind.Satellite;
        WarOpsSiteView site = default;
        bool hasSite = TryBestSite(def.RequiredSite, out site);

        if (!c.NoFob)
        {
            if (!hasOwnBase)
                return new Eval(Cta.Unlock, AvState.Inert, MfdStrings.Operations.NoFob, MfdStrings.OpsPanel.FobRequiredShort, 0f, TabFob, 1);

            OpsAuthority authority = ownBase.Authority;
            if (!authority.Clears(def))
                return new Eval(Cta.Off, AvState.Inert, MfdStrings.OpsPanel.AuthGrade(OpsAuthority.GradeFor(def).ToString(CultureInfo.InvariantCulture)), authority.LockReason(def));

            if (!hasSite)
            {
                if (satellite)
                {
                    if (!TryBestSite(WarOpsSiteKind.LaunchPad, out WarOpsSiteView pad) || !pad.Alive)
                        return new Eval(Cta.Unlock, AvState.Inert, MfdStrings.OpsPanel.TierTag(def.MinTier), MfdStrings.OpsPanel.RequiresBranch(MfdStrings.OpsPanel.BranchSpace, def.MinTier), 0f, TabSpace, Math.Max(1, (int)def.MinTier));
                    if (pad.Tier < def.MinTier)
                        return new Eval(Cta.Unlock, AvState.Inert, MfdStrings.OpsPanel.TierTag(def.MinTier), MfdStrings.OpsPanel.RequiresBranch(MfdStrings.OpsPanel.BranchSpace, def.MinTier), 0f, TabSpace, def.MinTier);
                    return c.SpaceDenied
                        ? new Eval(Cta.Off, AvState.Danger, MfdStrings.Operations.Denied, MfdStrings.Operations.HostileAsatDeniesSpaceForNow)
                        : new Eval(Cta.Off, AvState.Info, MfdStrings.OpsPanel.Ascent, MfdStrings.OpsPanel.WaitingSatOrbit);
                }
                return new Eval(Cta.Unlock, AvState.Inert, MfdStrings.OpsPanel.TierTag(def.MinTier),
                    MfdStrings.OpsPanel.RequiresBranch(BranchTitle(tab), def.MinTier), 0f, tab, Math.Max(1, (int)def.MinTier));
            }
            if (!site.Alive)
                return new Eval(Cta.Unlock, AvState.Danger, MfdStrings.Operations.Lost,
                    MfdStrings.OpsPanel.SiteLost, 0f, tab, Math.Max(1, (int)def.MinTier));
            int tier = !satellite ? site.Tier : TryBestSite(WarOpsSiteKind.LaunchPad, out WarOpsSiteView padSite) && padSite.Alive ? padSite.Tier : 0;
            if (tier < def.MinTier)
            {
                if (tier == 0 && site.Phase != WarOpsSiteView.PhaseReady)
                    return new Eval(Cta.Off, AvState.Caution, site.Phase == WarOpsSiteView.PhaseMoving ? MfdStrings.OpsPanel.MovingUpper : MfdStrings.OpsPanel.InboundUpper,
                        site.Phase == WarOpsSiteView.PhaseMoving ? MfdStrings.Operations.FobOnTheMove : MfdStrings.Operations.TruckStillDrivingIn);
                return new Eval(Cta.Unlock, AvState.Inert, MfdStrings.OpsPanel.TierTag(def.MinTier),
                    MfdStrings.OpsPanel.RequiresBranch(BranchTitle(tab), def.MinTier), 0f, tab, Math.Max(1, (int)def.MinTier));
            }
        }

        if (hasSite && site.Alive)
        {
            if (site.ActiveUntil > c.GameTime)
            {
                float span = Mathf.Max(1f, site.ActiveUntil - site.ActiveFrom);
                float frac = Mathf.Clamp01((site.ActiveUntil - c.GameTime) / span);
                bool mine = site.ActiveAction == def.ActionId || string.Equals(site.ActiveActionLabel, def.Label, StringComparison.Ordinal);
                return mine
                    ? new Eval(Cta.Off, AvState.Caution, StageValue(in site, c.GameTime), StageDetail(in site), frac)
                    : new Eval(Cta.Off, AvState.Inert, MfdStrings.Operations.Busy,
                        MfdStrings.Operations.BusyWith(MixedTitle(SiteName(site.Kind)), MixedTitle(site.ActiveActionLabel)), frac);
            }
            if (site.CooldownUntil > c.GameTime)
            {
                float cdSpan = Mathf.Max(1f, def.CooldownS);
                float frac = Mathf.Clamp01((site.CooldownUntil - c.GameTime) / cdSpan);
                return new Eval(Cta.Off, AvState.Info, MfdStrings.OpsPanel.CoolTag(Sec(site.CooldownUntil - c.GameTime)),
                    MfdStrings.Operations.CoolingDown(MixedTitle(SiteName(site.Kind))), frac);
            }
        }

        if ((satellite || def.ActionId is WarOpsActionId.TungstenRod or WarOpsActionId.DropPod) && c.SpaceDenied)
            return new Eval(Cta.Off, AvState.Danger, MfdStrings.Operations.Denied, MfdStrings.Operations.HostileAsatDeniesSpaceForNow);
        if (def.ActionId == WarOpsActionId.AsatLaunch && !c.EnemySat)
            return new Eval(Cta.Off, AvState.Inert, MfdStrings.Operations.NoSat, MfdStrings.Operations.NoHostileSatelliteInOrbit);

        float cost = MissionCost(c.Side, in def, c.NoFob);
        if (!c.BypassCosts && c.HasOp && c.OpBalance < cost)
        {
            string needText = OpsEconomy.FormatOp(cost);
            string haveText = OpsEconomy.FormatOp(Mathf.Floor(c.OpBalance));
            return new Eval(Cta.Off, AvState.Caution, MfdStrings.OpsPanel.NeedTag(needText), MfdStrings.Operations.NeedOp(needText, haveText));
        }

        if (def.ActionId == WarOpsActionId.AsatLaunch)
            return new Eval(Cta.Fire, AvState.Ready, MfdStrings.OpsPanel.Launch, MfdStrings.Operations.ReadyToLaunch, 1f);

        if (def.Family == WarOpsFamily.Space)
        {
            OpsService svc = OpsService.Active;
            if (svc != null && svc.TryGetSatelliteSnapshot(c.Side, c.GameTime, out SupportSatSnapshot satSnap) && satSnap.Alive && satSnap.Burning)
                return new Eval(Cta.Off, AvState.Caution, MfdStrings.OpsPanel.SatBurnTag(Sec(satSnap.BurnRemainingS)), MfdStrings.OpsPanel.SatManeuvering(Sec(satSnap.BurnRemainingS)), satSnap.BurnProgress01);
            string satWhere = SatelliteWhere(in c);
            string readyDetail = def.ActionId == WarOpsActionId.TungstenRod
                ? MfdStrings.OpsPanel.SatExactImpact(satWhere)
                : def.ActionId == WarOpsActionId.DropPod ? MfdStrings.OpsPanel.SatPodLanding(satWhere)
                : MfdStrings.OpsPanel.SatInstantImpact(satWhere);
            return new Eval(Cta.Aim, AvState.Ready, MfdStrings.OpsPanel.ReadyUpper, readyDetail, 1f);
        }

        if (c.NoFob)
            return new Eval(Cta.Aim, AvState.Ready, MfdStrings.OpsPanel.ReadyUpper, MfdStrings.OpsPanel.GlobalRangeNoFob, 1f);
        float rangeM = Authority.Apply(def).RangeM;
        string rangeInfo = MfdStrings.OpsPanel.MaxRange(Km(rangeM));
        float trace = TraceNow(in c), leaves = OpsTrace.CostOf(def);
        if (OpsTrace.Burns(trace, def))
            return new Eval(Cta.Aim, AvState.Caution, MfdStrings.OpsPanel.ReadyUpper, MfdStrings.OpsPanel.TraceFills, 1f);
        if (leaves > 0f)
            rangeInfo = MfdStrings.OpsPanel.TraceRise(Mathf.RoundToInt(trace), Mathf.RoundToInt(trace + leaves)) + " · " + rangeInfo;
        else if (def.Family == WarOpsFamily.Sof && ownBase.TeamUntil > c.GameTime)
            rangeInfo = MfdStrings.OpsPanel.TeamTakes(Km(OpsOrders.TeamReachM(rangeM)));
        return new Eval(Cta.Aim, AvState.Ready, MfdStrings.OpsPanel.ReadyUpper, rangeInfo, 1f);
    }

    /// <summary>How far the enemy has traced the own data centre by now, 0-100.</summary>
    private float TraceNow(in Ctx c) => hasOwnBase && !c.NoFob ? OpsTrace.At(ownBase.Trace, ownBase.TraceAt, c.GameTime) : 0f;

    private static bool Rolls(WarOpsSiteKind kind) => kind == WarOpsSiteKind.Artillery || kind == WarOpsSiteKind.EwTruck;

    private static bool PodFalling(in WarOpsSiteView s, float gameTime) => s.ActiveAction == WarOpsActionId.DropPod && s.EffectAt > gameTime;

    private static string StageValue(in WarOpsSiteView s, float gameTime) => PodFalling(s, gameTime) ? MfdStrings.OpsPanel.Falling : s.Stage == 1 && s.Kind == WarOpsSiteKind.LaunchPad
        ? s.ActiveAction == WarOpsActionId.TungstenRod ? MfdStrings.OpsPanel.Falling : MfdStrings.OpsPanel.Ascent : s.Stage == 1
        ? (s.Kind == WarOpsSiteKind.SofCamp ? MfdStrings.Operations.Inbound : Rolls(s.Kind) ? MfdStrings.Operations.Rolling : MfdStrings.Operations.Tasked)
        : MfdStrings.Operations.Live(Sec(s.ActiveUntil - gameTime));

    private static string StageChip(in WarOpsSiteView s, float gameTime) => PodFalling(s, gameTime) || s.Stage == 1 && s.Kind == WarOpsSiteKind.LaunchPad
        ? StageValue(s, gameTime) : s.Stage == 1
        ? (s.Kind == WarOpsSiteKind.SofCamp ? MfdStrings.Operations.InboundLabel : Rolls(s.Kind) ? MfdStrings.Operations.RollingLabel : MfdStrings.Operations.TaskedLabel)
        : MfdStrings.Operations.LiveFormat(Sec(s.ActiveUntil - gameTime));

    private static string StageDetail(in WarOpsSiteView s) => s.Kind switch
    {
        WarOpsSiteKind.LaunchPad when s.ActiveAction == WarOpsActionId.TungstenRod =>
            s.Stage == 1 ? MfdStrings.OpsPanel.ImpactIn(Sec(s.ActiveFrom + OpsOrders.DropSeconds - WarState.GameTime)) : MfdStrings.OpsPanel.ImpactWeakened,
        WarOpsSiteKind.LaunchPad when s.ActiveAction == WarOpsActionId.DropPod => PodFalling(s, WarState.GameTime)
            ? MfdStrings.OpsPanel.TouchdownIn(Sec(s.EffectAt - WarState.GameTime)) : MfdStrings.OpsPanel.PodLanded,
        WarOpsSiteKind.LaunchPad => s.Stage == 1 ? MfdStrings.OpsPanel.AsatAscending : MfdStrings.OpsPanel.AsatSpaceDenied,
        WarOpsSiteKind.SofCamp => s.Stage == 1 ? MfdStrings.Operations.HeliFlyingTheTeamIn : MfdStrings.Operations.TeamOnTheGround,
        WarOpsSiteKind.Satellite => s.Stage == 1 ? MfdStrings.Operations.WaitingForPassOverTarget : MfdStrings.Operations.ImagingTarget,
        _ when s.Stage == 1 => MfdStrings.Operations.TruckDrivingOutToFiringPoint,
        _ => MfdStrings.Operations.RunningOn(MixedTitle(ZoneShortAt(s.TargetX, s.TargetZ))),
    };

    // ---- actions ----

    private void OnActionButton(int tab, int slot)
    {
        if (tab <= TabFob || tab >= TabCount || (uint)slot >= ActionCount(tab)) return;
        WarOpsActionId id = TabActions[tab, slot];
        Refresh();
        if (armed && armedId == id)
        {
            CancelArmedAndPick(playSound: true);
            Refresh();
            return;
        }
        switch (actionCta[tab, slot])
        {
            case Cta.Fire:
                if (id == WarOpsActionId.AsatLaunch)
                {
                    if (TryBestSite(WarOpsSiteKind.LaunchPad, out WarOpsSiteView pad) && pad.Alive)
                        Execute(id, pad.ZoneId, pad.X, pad.Z);
                    else if (SupportFrontState.OpsWithoutFob)
                    {
                        TryResolveClientOrigin(WarState.LocalSide, out float ox, out float oz);
                        int zId = TryFindNearestZone(ox, oz, out WarZoneView z) ? z.Id : 0;
                        Execute(id, zId, ox, oz);
                    }
                }
                break;
            case Cta.Aim:
                Arm(id);
                break;
            case Cta.Unlock:
                OnUnlockLink(tab, slot);
                break;
            default:
                AvUiSound.Play(AvUiCue.Caution);
                break;
        }
    }

    private void OnUnlockLink(int tab, int slot)
    {
        if (tab <= TabFob || tab >= TabCount || (uint)slot >= ActionCount(tab)) return;
        int targetTab = actionUnlockTab[tab, slot];
        int targetLevel = actionUnlockLevel[tab, slot];
        if (growth != null) growth.Select(targetTab, targetLevel);
        AvUiSound.Play(AvUiCue.Press);
        if (Console != null) Console.SetPage(TabFob);
    }

    private void Arm(WarOpsActionId id)
    {
        if (!WarState.Available || WarState.LocalSide == 0) return;
        CancelArmedAndPick(false);
        string label = OpsDefinitions.TryGetAction(id, out OpsActionDef def) ? def.Label : MfdStrings.Operations.OpsUpper;
        if (!ArmMapPicker(MfdStrings.Operations.PromptAim(label))) return;
        armed = true;
        armedId = id;
        pick = Pick.None;
        EnsureOpsMapLens();
        AvUiSound.Play(AvUiCue.Engage);
        Refresh();
    }

    private static bool ArmMapPicker(string prompt)
    {
        if (MapPicker.TryArm(MapPicker.Support, MapPicker.GestureRight, prompt)) return true;
        AvUiSound.Play(AvUiCue.Caution);
        if (HudBus.Bound) HudBus.Notice("support", HudTone.Caution, MfdStrings.Operations.MapBusyFinishOrCancel, null);
        return false;
    }

    private bool Execute(WarOpsActionId id, int zoneId, float x, float z)
    {
        byte side = WarState.LocalSide;
        if (!WarState.Available || side == 0) { AvUiSound.Play(AvUiCue.Caution); return false; }
        OpsService service = OpsService.Active;
        if (service == null) { AvUiSound.Play(AvUiCue.Caution); return false; }
        int satId = 0;
        if (id is WarOpsActionId.TungstenRod or WarOpsActionId.DropPod)
        {
            if (FeedLinked) satId = linkedSatellite;
            else if (TryBestSite(WarOpsSiteKind.Satellite, out WarOpsSiteView sat) && sat.Alive) satId = sat.Id;
        }
        WarOpsResult res = service.RequestAction(side, id, zoneId, 0, satId, x, z, modes[(int)id]);
        AvUiSound.Play(res.Accepted ? AvUiCue.Confirm : AvUiCue.Caution);
        if (!res.Accepted && !string.IsNullOrEmpty(res.CausalSentence))
        {
            CommandOverlayState.TacticalLog.Radio(res.CausalSentence);
            if (HudBus.Bound) HudBus.Notice("support", HudTone.Caution, res.CausalSentence, null);
        }
        if (res.Accepted) CancelArmedAndPick(playSound: false);
        lastOpsRev = -1;
        Refresh();
        return res.Accepted;
    }

    private void OnSiteButton()
    {
        Pick want = hasOwnBase ? Pick.Move : Pick.Found;
        if (pick == want) { CancelArmedAndPick(playSound: true); Refresh(); return; }
        CancelArmedAndPick(playSound: false);
        if (ArmMapPicker(want == Pick.Found ? MfdStrings.Operations.PromptPlaceFob : MfdStrings.Operations.PromptMoveFob))
        {
            pick = want;
            EnsureOpsMapLens();
            AvUiSound.Play(AvUiCue.Engage);
        }
        Refresh();
    }

    private void OnBuild(int tab, int level)
    {
        if ((uint)tab >= RowGroups || level < 1 || level > Levels) return;
        if (!hasOwnBase) { OnSiteButton(); return; }
        OpsModule module = ModuleAt(tab, level);
        if (ownBase.TryGetModule(module, out OpsModuleWire m) && m.State != OpsService.ModuleLost)
        {
            FocusModule(in m);
            return;
        }
        Order(OpsService.OrderBuild, module, 0f, 0f);
    }

    private void OnPack(int tab, int level)
    {
        if (tab <= TabFob || tab >= RowGroups || level < 1 || level > Levels) return;
        Order(OpsService.OrderDismantle, ModuleAt(tab, level), 0f, 0f);
    }

    private void OnDroneTruck() => Order(OpsService.OrderDroneTruck, default, 0f, 0f);

    private void OnReinforce()
    {
        if (!hasOwnBase) { AvUiSound.Play(AvUiCue.Caution); return; }
        Order(OpsService.OrderReinforce, default, 0f, 0f);
    }

    private void Order(byte order, OpsModule module, float x, float z)
    {
        OpsService svc = OpsService.Active;
        AvUiSound.Play(svc != null && svc.RequestBaseOrder(order, module, x, z) ? AvUiCue.Confirm : AvUiCue.Caution);
        lastOpsRev = -1;
        Refresh();
    }

    private void FocusBase()
    {
        if (!hasOwnBase) { AvUiSound.Play(AvUiCue.Caution); return; }
        AvUiSound.Play(CommandOverlayState.MapProjection.Focus(ownBase.X, ownBase.Z) ? AvUiCue.Press : AvUiCue.Caution);
    }

    private void FocusSiteKind(WarOpsSiteKind kind)
    {
        if (kind == WarOpsSiteKind.Satellite) { FocusSatellite(); return; }
        if (!TryBestSite(kind, out WarOpsSiteView s) || !s.Alive) { AvUiSound.Play(AvUiCue.Caution); return; }
        AvUiSound.Play(CommandOverlayState.MapProjection.Focus(s.X, s.Z) ? AvUiCue.Press : AvUiCue.Caution);
    }

    private static bool TryLaunch(byte side, float now, out OpsLaunchWire launch)
    {
        OpsService svc = OpsService.Active;
        if (svc != null)
            for (int i = 0; i < svc.Launches.Count; i++)
            {
                OpsLaunchWire item = svc.Launches[i];
                if (item.Side != side || now >= item.End) continue;
                launch = item;
                return true;
            }
        launch = default;
        return false;
    }

    private void OnMoveSatButton()
    {
        if (pick == Pick.MoveSat) { CancelArmedAndPick(playSound: true); Refresh(); return; }
        CancelArmedAndPick(false);
        if (ArmMapPicker(MfdStrings.OpsPanel.PromptRepositionSat))
        {
            pick = Pick.MoveSat;
            EnsureOpsMapLens();
            AvUiSound.Play(AvUiCue.Engage);
        }
        Refresh();
    }

    private void FocusSatellite()
    {
        if (TryLaunch(WarState.LocalSide, WarState.GameTime, out OpsLaunchWire launch))
        {
            AvUiSound.Play(CommandOverlayState.MapProjection.Focus(launch.X, launch.Z) ? AvUiCue.Press : AvUiCue.Caution);
            return;
        }
        OpsService svc = OpsService.Active;
        if (svc == null || !svc.TryGetSatelliteSnapshot(WarState.LocalSide, WarState.GameTime, out SupportSatSnapshot sat) || !sat.Alive)
        { AvUiSound.Play(AvUiCue.Caution); return; }
        AvUiSound.Play(CommandOverlayState.MapProjection.Focus(sat.X, sat.Z) ? AvUiCue.Press : AvUiCue.Caution);
    }

    private void CancelArmedAndPick(bool playSound)
    {
        bool wasAny = armed || pick != Pick.None;
        armed = rightPickDown = false;
        pick = Pick.None;
        armedId = default;
        DisarmMapPicker();
        SupportFrontState.ClearAimPreview();
        if (playSound && wasAny) AvUiSound.Play(AvUiCue.Release);
    }

    private void TickMapInteractions()
    {
        if (!armed && pick == Pick.None) { rightPickDown = false; return; }
        if (MapTool.CancelPressed() || !MapPicker.IsOwner(MapPicker.Support))
        {
            CancelArmedAndPick(playSound: true);
            Refresh();
            return;
        }

        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null || !DynamicMap.mapMaximized || map.mapBackground == null) return;

        if (Input.GetMouseButtonDown(MapTool.Button))
        {
            rightPickPos = Input.mousePosition;
            rightPickDown = !MapTool.Typing() && IsPointerOverMap(map, rightPickPos);
        }
        if (!rightPickDown || !Input.GetMouseButtonUp(MapTool.Button)) return;
        rightPickDown = false;
        if (!MapTool.IsClick(rightPickPos, Input.mousePosition) || !IsPointerOverMap(map, Input.mousePosition) ||
            !map.TryGetCursorCoordinates(out GlobalPosition worldPos)) return;

        if (pick == Pick.Found || pick == Pick.Move || pick == Pick.MoveSat)
        {
            byte order = pick == Pick.Found ? OpsService.OrderFound
                : pick == Pick.MoveSat ? OpsService.OrderRepositionSat
                : OpsService.OrderRelocate;
            CancelArmedAndPick(playSound: false);
            Order(order, default, worldPos.x, worldPos.z);
            return;
        }

        if (armed)
        {
            int zoneId = TryFindNearestZone(worldPos.x, worldPos.z, out WarZoneView clicked) ? clicked.Id : 0;
            Execute(armedId, zoneId, worldPos.x, worldPos.z);
        }
    }

    private bool IsPointerOverMap(DynamicMap map, Vector2 pos)
    {
        if (map == null || map.mapBackground == null || !RectTransformUtility.RectangleContainsScreenPoint(map.mapBackground.rectTransform, pos, null))
            return false;
        if (MapControlRects.OverRects(pos)) return false;
        EventSystem events = EventSystem.current;
        if (events == null) return true;
        if (cachedPointerData == null || cachedEventSystem != events)
        {
            cachedEventSystem = events;
            cachedPointerData = new PointerEventData(events);
        }
        cachedPointerData.Reset();
        cachedPointerData.position = pos;
        raycastScratch.Clear();
        events.RaycastAll(cachedPointerData, raycastScratch);
        bool over = true;
        for (int i = 0; i < raycastScratch.Count; i++)
        {
            GameObject go = raycastScratch[i].gameObject;
            if (go == null) continue;
            if (Console != null && Console.Root != null && go.transform.IsChildOf(Console.Root)) { over = false; break; }
            if (go.GetComponentInParent<MapIcon>() != null || go.GetComponentInParent<UnitMapMarker>() != null) { over = true; break; }
            Transform tr = go.transform;
            over = (map.mapBackground != null && tr.IsChildOf(map.mapBackground.transform)) || (map.mapImage != null && tr.IsChildOf(map.mapImage.transform));
            break;
        }
        raycastScratch.Clear();
        return over;
    }

    // ---- data ----

    private void CollectSideSites(byte side)
    {
        sideSites.Clear();
        OpsService svc = OpsService.Active;
        hasOwnBase = side != 0 && svc != null && svc.TryGetOwnBase(out ownBase);
        if (!hasOwnBase) ownBase = null;
        fobStatus = hasOwnBase ? ownBase.Status(fobModules) : default;
        if (side == 0) return;
        IReadOnlyList<WarOpsSiteView> all = WarState.OpsSites;
        for (int i = 0; i < all.Count; i++)
        {
            WarOpsSiteView s = all[i];
            if (s.Side != side) continue;
            if (s.Kind == WarOpsSiteKind.Satellite) { if (s.Alive) sideSites.Add(s); }
            else if (hasOwnBase && Array.IndexOf(ownBase.SiteIds, s.Id) >= 0) sideSites.Add(s);
            else if (SupportFrontState.OpsWithoutFob && s.Alive) sideSites.Add(s);
        }
    }

    private bool TryBestSite(WarOpsSiteKind kind, out WarOpsSiteView best)
    {
        for (int i = 0; i < sideSites.Count; i++)
        {
            if (sideSites[i].Kind != kind) continue;
            best = sideSites[i];
            return true;
        }
        best = default;
        return false;
    }

    private static bool TryFindNearestZone(float wx, float wz, out WarZoneView zone)
    {
        zone = default;
        if (!WarState.Available) return false;
        IReadOnlyList<WarZoneView> zones = WarState.Snapshot.Zones;
        if (zones == null || zones.Count == 0) return false;
        float bestD2 = float.MaxValue;
        for (int i = 0; i < zones.Count; i++)
        {
            float d2 = DistSq(wx, wz, zones[i].X, zones[i].Z);
            if (d2 < bestD2) { bestD2 = d2; zone = zones[i]; }
        }
        return bestD2 < float.MaxValue;
    }

    private string SatelliteWhere(in Ctx c)
    {
        OpsService svc = OpsService.Active;
        if (svc != null && svc.TryGetSatelliteSnapshot(c.Side, c.GameTime, out SupportSatSnapshot sat) && sat.Alive)
        {
            if (sat.Burning)
                return MfdStrings.OpsPanel.BurningTo(MixedTitle(ZoneShortAt(sat.StationX, sat.StationZ)), Clock(sat.BurnRemainingS));
            string baseText = MfdStrings.Operations.Over(MixedTitle(ZoneShortAt(sat.X, sat.Z)));
            return sat.Dazzled ? MfdStrings.OpsPanel.DazzledSuffix(baseText) : baseText;
        }
        return MfdStrings.OpsPanel.SatStandby;
    }

    private static bool HasAliveEnemySatellite(byte side)
    {
        IReadOnlyList<WarOpsSiteView> all = WarState.OpsSites;
        for (int i = 0; i < all.Count; i++)
            if (all[i].Alive && all[i].Side != 0 && all[i].Side != side && all[i].Kind == WarOpsSiteKind.Satellite) return true;
        return false;
    }

    private void EnsureOpsMapLens()
    {
        int tab = Console != null ? Mathf.Clamp(Console.CurrentPage, 0, TabCount - 1) : TabFob;
        SupportMapMode.ShowTab(true, tab > TabFob && tab < TabCount ? TabFamily[tab] : (WarOpsFamily?)null);
    }

    private void OnReturnToStr()
    {
        CancelArmedAndPick(playSound: false);
        AvConsole.PressKey?.Invoke(MfdSlots.Str);
    }

    private static void SetMapFocus(int tab, float armedRange, WarOpsSiteKind armedSite)
    {
        if (tab == ActiveTab && armedRange == ArmedRangeM && armedSite == ArmedSite) return;
        if (tab != ActiveTab) SupportMapMode.ShowTab(tab >= 0, tab > TabFob && tab < TabCount ? TabFamily[tab] : (WarOpsFamily?)null);
        ActiveTab = tab;
        ArmedRangeM = armedRange;
        ArmedSite = armedSite;
        FocusRevision++;
    }

    // ---- formatting ----

    private static bool SetButton(AvControl b, string label, AvButtonStyle style, bool interactable, AvIcon icon = AvIcon.None)
    {
        if (b == null) return false;
        bool changed = !string.Equals(b.Label, label ?? string.Empty, StringComparison.Ordinal);
        b.Label = label;
        b.SetStyle(style);
        b.Interactable = interactable;
        if (icon != AvIcon.None) b.SetIcon(icon);
        return changed;
    }

    private static void DisarmMapPicker() => MapPicker.Disarm(MapPicker.Support);
    private static float DistSq(float ax, float az, float bx, float bz) => BoscaliSummer.Core.Math.Scalar.Distance2DSquared(ax, az, bx, bz);
    private static string Km(float m) => (m / 1000f).ToString("0.0", CultureInfo.InvariantCulture) + " km";
    private static string Sec(float s) => Mathf.CeilToInt(Mathf.Max(0f, s)).ToString(CultureInfo.InvariantCulture) + "s";

    private static string Clock(float s)
    {
        int t = Mathf.CeilToInt(Mathf.Max(0f, s));
        return (t / 60).ToString(CultureInfo.InvariantCulture) + ":" + (t % 60).ToString("00", CultureInfo.InvariantCulture);
    }

    private static string ZoneTitle(in WarZoneView z) => string.IsNullOrEmpty(z.Name) ? MfdStrings.Operations.Zone(z.Id) : z.Name.ToUpperInvariant();
    private static string ZoneShort(int zoneId) =>
        zoneId > 0 && WarState.TryGetZone(zoneId, out WarZoneView z) && !string.IsNullOrEmpty(z.Name) ? z.Name.ToUpperInvariant() : MfdStrings.Operations.Rear;

    private static string ZoneShortAt(float x, float z)
    {
        IReadOnlyList<WarZoneView> zones = WarState.Snapshot.Zones;
        int best = -1;
        float bestD2 = float.MaxValue;
        for (int i = 0; zones != null && i < zones.Count; i++)
        {
            float d2 = DistSq(x, z, zones[i].X, zones[i].Z);
            if (d2 < bestD2) { bestD2 = d2; best = i; }
        }
        return best >= 0 ? ZoneTitle(zones[best]) : MfdStrings.Operations.Theater;
    }

    private static bool BypassCosts =>
        Plugin.Settings != null && Plugin.Settings.Diagnostics != null && Plugin.Settings.Diagnostics.BypassRequirements.Value;

    private static void ReadLocalResources(
        byte side,
        out bool hasFunds, out float fundsM,
        out bool hasOp, out WarOpsOpView opView,
        out int rank)
    {
        hasFunds = false;
        fundsM = 0f;
        opView = default;
        ulong owner = PlayerIdentity.None;
        rank = 0;
        if (GameManager.GetLocalPlayer<Player>(out Player local) && local != null)
        {
            hasFunds = true;
            fundsM = float.IsFinite(local.Allocation) ? Mathf.Max(0f, local.Allocation) : 0f;
            owner = PlayerIdentity.Of(local);
            rank = Math.Clamp(local.PlayerRank, 0, OpsEconomy.MaxRank);
        }
        hasOp = side != 0 && WarState.TryGetOpsPoints(side, owner, out opView);
        if (hasOp)
        {
            rank = Math.Clamp(opView.Rank, 0, OpsEconomy.MaxRank);
        }
    }

    private OpsAuthority Authority => hasOwnBase ? ownBase.Authority : OpsAuthority.Cleared;

    private static OpsModule ModuleAt(int tab, int level) => tab switch
    {
        TabFob => OpsDoctrine.Core(level),
        TabFortify => OpsDoctrine.FortifyModule(level),
        TabSecurity => OpsDoctrine.SecurityModule(level),
        TabSkill => OpsDoctrine.SkillModule(level),
        _ => OpsDoctrine.Branch(TabFamily[tab], level),
    };

    private float MissionCost(byte side, in OpsActionDef def, bool noFob)
    {
        OpsAuthority auth = noFob && !hasOwnBase ? OpsAuthority.Cleared : Authority;
        float theater = side != 0 ? WarState.GetOpsCostFactor(side) : 1f;
        return OpsEconomy.EffectiveOpCost(def.Cost, auth.CostFactor(def.Family), theater);
    }

    private float SatRepositionCost(byte side, bool noFob)
    {
        if (noFob) return 0f;
        OpsAuthority auth = hasOwnBase ? Authority : OpsAuthority.Cleared;
        float theater = side != 0 ? WarState.GetOpsCostFactor(side) : 1f;
        return OpsOrbit.EffectiveRepositionCost(auth.CostFactor(WarOpsFamily.Space), theater);
    }

    private static string BranchTitle(int tab) => tab switch
    {
        TabSpace => MfdStrings.OpsPanel.BranchSpace,
        TabCyber => MfdStrings.OpsPanel.BranchCyber,
        TabSof => MfdStrings.OpsPanel.BranchSof,
        TabFires => MfdStrings.OpsPanel.BranchFires,
        _ => MfdStrings.OpsPanel.BranchFob,
    };

    private static string FamilyName(WarOpsFamily family) => family switch
    {
        WarOpsFamily.Fires => MfdStrings.OpsPanel.FamilyFires,
        WarOpsFamily.Space => MfdStrings.OpsPanel.FamilySpace,
        WarOpsFamily.Cyber => MfdStrings.OpsPanel.FamilyCyber,
        _ => MfdStrings.OpsPanel.FamilySof,
    };

    internal static string SiteName(WarOpsSiteKind kind) => kind switch
    {
        WarOpsSiteKind.Artillery => MfdStrings.Operations.Battery,
        WarOpsSiteKind.LaunchPad => MfdStrings.Operations.LaunchSite,
        WarOpsSiteKind.Satellite => MfdStrings.Operations.Satellite,
        WarOpsSiteKind.EwTruck => MfdStrings.Operations.EwTruck,
        WarOpsSiteKind.DataCenter => MfdStrings.Operations.DataCenter,
        WarOpsSiteKind.SofCamp => MfdStrings.Operations.SofCamp,
        _ => MfdStrings.Operations.OpsSite,
    };

    private static string SiteDisplayName(WarOpsSiteKind kind) => kind switch
    {
        WarOpsSiteKind.Artillery => MfdStrings.Operations.ArtilleryBattery,
        WarOpsSiteKind.LaunchPad => MfdStrings.Operations.LaunchPad,
        WarOpsSiteKind.Satellite => MfdStrings.Operations.SatelliteLabel,
        WarOpsSiteKind.EwTruck => MfdStrings.Operations.EwTruckLabel,
        WarOpsSiteKind.DataCenter => MfdStrings.Operations.DataCenterLabel,
        WarOpsSiteKind.SofCamp => MfdStrings.Operations.SofCampLabel,
        _ => MfdStrings.Operations.OpsSiteLabel,
    };

    private static string MixedTitle(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string s = raw.Trim();
        var sb = new System.Text.StringBuilder(s.Length);
        int i = 0;
        while (i < s.Length)
        {
            if (!char.IsLetterOrDigit(s[i])) { sb.Append(s[i]); i++; continue; }
            int start = i;
            while (i < s.Length && char.IsLetterOrDigit(s[i])) i++;
            string word = s.Substring(start, i - start);
            string u = word.ToUpperInvariant();
            if (u == "EW" || u == "SOF" || u == "FOB" || u == "OPS" || u == "ASAT" || u == "SAM" || u == "EMP" || u == "HQ" || u == "C2" || u == "GMTI" || u == "AD" ||
                u == "HESCO" || u == "SHORAD" || u == "IADS" || u == "AA" || u == "MG" || u == "ATGM" || u == "MANPADS" || u == "RAM")
                sb.Append(u);
            else
            {
                sb.Append(char.ToUpperInvariant(word[0]));
                for (int k = 1; k < word.Length; k++) sb.Append(char.ToLowerInvariant(word[k]));
            }
        }
        return sb.ToString();
    }

    private static AvIcon ActionIcon(WarOpsActionId id) => id switch
    {
        WarOpsActionId.ReconPass => AvIcon.Eye,
        WarOpsActionId.MoverTracking => AvIcon.Radar2,
        WarOpsActionId.AsatLaunch => AvIcon.Rocket,
        WarOpsActionId.JamRadar => AvIcon.WaveSine,
        WarOpsActionId.CommsBlackout => AvIcon.Unlink,
        WarOpsActionId.AdNetDown => AvIcon.Sam,
        WarOpsActionId.WatchPost => AvIcon.Eye,
        WarOpsActionId.Lase => AvIcon.Designator,
        WarOpsActionId.Sabotage => AvIcon.Burst,
        WarOpsActionId.Barrage => AvIcon.Bomb,
        WarOpsActionId.SmokeEmp => AvIcon.Cloud,
        WarOpsActionId.PrecisionStrike => AvIcon.Crosshair,
        WarOpsActionId.TungstenRod => AvIcon.Bomb,
        WarOpsActionId.DropPod => AvIcon.Flag,
        _ => AvIcon.Bolt,
    };

    private static AvIcon SiteIcon(WarOpsSiteKind kind) => kind switch
    {
        WarOpsSiteKind.Satellite => AvIcon.Satellite,
        WarOpsSiteKind.LaunchPad => AvIcon.Rocket,
        WarOpsSiteKind.EwTruck => AvIcon.RadarDish,
        WarOpsSiteKind.DataCenter => AvIcon.Terminal,
        WarOpsSiteKind.SofCamp => AvIcon.Crosshair,
        WarOpsSiteKind.Artillery => AvIcon.Burst,
        _ => AvIcon.Flag,
    };

    private static AvIcon TabIcon(int tab) => tab switch
    {
        TabFob => AvIcon.Flag,
        TabSpace => AvIcon.Satellite,
        TabCyber => AvIcon.Radar2,
        TabSof => AvIcon.Helicopter,
        TabFires => AvIcon.Bomb,
        TabFortify => AvIcon.Shield,
        TabSecurity => AvIcon.Sam,
        TabSkill => AvIcon.Pilot,
        _ => AvIcon.Flag,
    };

    // ---- UI Parts ----

    private sealed class OpsStrReturnHeaderPart : AvPart
    {
        public readonly AvControl Button;

        public OpsStrReturnHeaderPart(RectTransform parent, Action onClick)
        {
            Rect = AvLay.Child(parent, "OpsStrReturn");
            Button = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.OpsPanel.ReturnToStr, onClick, AvButtonStyle.Quiet, AvIcon.ArrowLeft));
            Button.SingleLine();
            Button.Cue = AvUiCue.Press;
        }

        public override float Measure(float width) => 26f;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            AvLay.Place(Button.Rect, 0f, 0f, s.W, s.H);
        }

        public override void Restyle() => Button.Restyle();
    }

    private sealed class OpsHeaderBand : AvPart
    {
        public readonly OpsKpiDeck Kpis;
        public readonly OpsBadgeStrip Strip;
        private readonly AvAlert aimBanner;
        private string aimKey = string.Empty;

        public OpsHeaderBand(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "OpsHeaderBand");
            Kpis = new OpsKpiDeck(Rect);
            Strip = new OpsBadgeStrip(Rect);
            aimBanner = new AvAlert(Rect);
        }

        public bool ShowAim(AvIcon glyph, string title, string body)
        {
            string key = title + "|" + body;
            bool wasShown = aimBanner.Shown;
            if (wasShown && string.Equals(aimKey, key, StringComparison.Ordinal)) return false;
            aimKey = key;
            aimBanner.Show(glyph, title, body, AvState.Caution);
            return true;
        }

        public bool HideAim()
        {
            if (!aimBanner.Shown) return false;
            aimKey = string.Empty;
            aimBanner.Hide();
            return true;
        }

        public override float Measure(float width)
        {
            float h = Kpis.Measure(width);
            float sh = Strip.Measure(width);
            if (sh > 0f) h += 4f + sh;
            float ah = aimBanner.Measure(width);
            if (ah > 0f) h += 4f + ah;
            return h;
        }

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float y = 0f;
            float kh = Kpis.Measure(s.W);
            Kpis.Place(new AvSlot(0f, y, s.W, kh));
            y += kh;
            float sh = Strip.Measure(s.W);
            AvLay.Show(Strip.Rect, sh > 0f);
            if (sh > 0f)
            {
                y += 4f;
                Strip.Place(new AvSlot(0f, y, s.W, sh));
                y += sh;
            }
            float ah = aimBanner.Measure(s.W);
            if (ah > 0f)
            {
                y += 4f;
                aimBanner.Place(new AvSlot(0f, y, s.W, ah));
            }
        }

        public override void Restyle()
        {
            Kpis.Restyle();
            Strip.Restyle();
            aimBanner.Restyle();
        }
    }

    private sealed class OpsBadgeStrip : AvPart
    {
        private const int BadgeCount = 3;
        private readonly Badge[] badges = new Badge[BadgeCount];
        private AvSlot lastSlot;
        private int visibleCount;

        private sealed class Badge
        {
            public RectTransform Rect;
            public AvFrame Frame;
            public TMP_Text Icon, Text;
            public AvState State = AvState.Inert;
            public bool Visible;
        }

        public OpsBadgeStrip(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "OpsBadgeStrip");
            AvIcon[] icons = { AvIcon.LockOpen, AvIcon.LayersSubtract, AvIcon.AlertCircle };
            for (int i = 0; i < BadgeCount; i++)
            {
                var b = new Badge { Rect = AvLay.Child(Rect, "Badge" + i) };
                b.Frame = AvFrame.Add(b.Rect, "Frame", default);
                b.Frame.Radius = 0f;
                b.Frame.Stroke = 0f;
                AvLay.Fill(b.Frame.rectTransform);
                b.Icon = AvIcons.Make(b.Rect, icons[i], 13f, Color.white);
                b.Text = AvText.Make(b.Rect, "Text", AvTextRole.Label, "--", TextAlignmentOptions.MidlineLeft);
                AvText.Fit(b.Text, false);
                b.Rect.gameObject.SetActive(false);
                badges[i] = b;
            }
            Restyle();
        }

        public bool Bind(in Ctx c, OpsBaseWire ownBase)
        {
            int prevVis = visibleCount;
            if (c.Side == 0)
            {
                SetBadge(0, string.Empty, AvState.Inert, null, visible: false);
                SetBadge(1, string.Empty, AvState.Inert, null, visible: false);
                SetBadge(2, MfdStrings.OpsPanel.NoFobCheatPill, AvState.Caution, MfdStrings.OpsPanel.NoFobCheatShortTip, visible: c.NoFob);
            }
            else
            {
                // 0: Cleared Tiers + Mastery perks (shown only when progression gates or mastery perks apply)
                OpsAuthority a = c.NoFob ? OpsAuthority.Maximum : (ownBase != null ? ownBase.Authority : OpsAuthority.Cleared);
                bool open = !ProgressionState.Available || ReferenceEquals(a, OpsAuthority.Cleared);
                bool bypass = ReferenceEquals(a, OpsAuthority.Maximum);
                int mCount = Math.Max(0, a.Space - AuthorizationCatalog.ClearedGrades)
                    + Math.Max(0, a.Cyber - AuthorizationCatalog.ClearedGrades)
                    + Math.Max(0, a.Sof - AuthorizationCatalog.ClearedGrades);
                bool showAuth = !c.NoFob && !open;
                string authVal = bypass ? MfdStrings.OpsPanel.AuthMax : $"{(a.C2Up ? MfdStrings.OpsPanel.C2Up : MfdStrings.OpsPanel.Auth)} S{a.Space} C{a.Cyber} O{a.Sof}";
                AvState authSt = a.C2Up || a.Space >= 3 && a.Cyber >= 3 && a.Sof >= 3 ? AvState.Ready : AvState.Info;
                string masteryTip = mCount > 0
                    ? MfdStrings.OpsPanel.MasteryTip(a.Mastery, Pct(a.CostFactor(WarOpsFamily.Space)), PctPos(a.RangeFactor(WarOpsFamily.Space)),
                        Pct(a.CooldownFactor(WarOpsFamily.Cyber)), PctPos(a.DurationFactor(WarOpsFamily.Cyber)),
                        Pct(a.CooldownFactor(WarOpsFamily.Sof)), a.ExtraSlots)
                    : MfdStrings.OpsPanel.MasteryHint;
                string c2Tip = a.C2Up ? MfdStrings.OpsPanel.C2Tip(Pct(OpsAuthority.C2Cost), Pct(OpsAuthority.C2Cooldown), PctPos(OpsAuthority.C2Reach)) : string.Empty;
                string authTip = MfdStrings.OpsPanel.ClearedTiersTip(a.Space, a.Cyber, a.Sof, masteryTip, c2Tip);
                SetBadge(0, authVal, authSt, authTip, visible: showAuth);

                // 1: Wide Combined Arms (shown once 3+ branches unlock the cooldown bonus)
                OpsDoctrineState d = ownBase != null ? ownBase.Doctrine : default;
                int branches = d.Branches;
                float cdPct = Mathf.RoundToInt((1f - OpsDoctrine.CooldownFactor(d)) * 100f);
                string cdText = cdPct.ToString("0", CultureInfo.InvariantCulture);
                SetBadge(1, MfdStrings.OpsPanel.CooldownBadge(cdText), AvState.Ready,
                    MfdStrings.OpsPanel.CooldownTip(branches, cdText), visible: cdPct > 0f);

                // 2: NO-FOB Cheat Pill
                SetBadge(2, MfdStrings.OpsPanel.NoFobCheatPill, AvState.Caution,
                    MfdStrings.OpsPanel.NoFobCheatTip, visible: c.NoFob);
            }

            visibleCount = 0;
            for (int i = 0; i < BadgeCount; i++) if (badges[i].Visible) visibleCount++;
            if (lastSlot.W > 0f && visibleCount > 0) Place(lastSlot);
            return (prevVis == 0) != (visibleCount == 0);
        }

        private static string Pct(float factor) => "-" + Mathf.RoundToInt(Mathf.Max(0f, 1f - factor) * 100f) + "%";
        private static string PctPos(float factor) => Mathf.RoundToInt(Mathf.Max(0f, factor - 1f) * 100f) + "%";

        private void SetBadge(int idx, string text, AvState st, string tip, bool visible = true)
        {
            Badge b = badges[idx];
            if (b.Visible != visible)
            {
                b.Visible = visible;
                b.Rect.gameObject.SetActive(visible);
                Changed();
            }
            if (!visible) return;
            AvText.Set(b.Text, text);
            AvTip.Set(b.Rect, tip);
            if (b.State != st)
            {
                b.State = st;
                PaintBadge(b);
            }
        }

        public override float Measure(float width) => visibleCount > 0 ? 20f : 0f;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            lastSlot = s;
            int visCount = 0;
            for (int i = 0; i < BadgeCount; i++) if (badges[i].Visible) visCount++;
            if (visCount == 0) return;
            const float gap = 4f;
            float colW = AvFlowMath.ColumnWidth(s.W, visCount, gap);
            int col = 0;
            for (int i = 0; i < BadgeCount; i++)
            {
                Badge b = badges[i];
                if (!b.Visible) continue;
                float x = col * (colW + gap);
                AvLay.Place(b.Rect, x, 0f, colW, s.H);
                AvLay.Place(b.Icon.rectTransform, 6f, (s.H - 13f) * 0.5f, 13f, 13f);
                AvLay.Place(b.Text.rectTransform, 22f, 0f, Mathf.Max(0f, colW - 25f), s.H);
                col++;
            }
        }

        public override void Restyle()
        {
            for (int i = 0; i < BadgeCount; i++) PaintBadge(badges[i]);
        }

        private static void PaintBadge(Badge b)
        {
            Color col = b.State == AvState.Inert ? AvInk.Dim : AvInk.State(b.State);
            Color bg = b.State == AvState.Inert ? AvStyleHost.FuiColor("surface-sunken", AvInk.Ground) : col.WithAlpha(0.12f);
            b.Frame.Paint(bg, Color.clear);
            b.Icon.color = col;
            b.Text.color = b.State == AvState.Inert ? AvInk.Dim : AvInk.Ink;
        }
    }

    private sealed class OpsKpiDeck : AvPart
    {
        private const int Lead = 1;
        private const float DeckH = 100f, LineH = 32f;
        private readonly RectTransform[] cells = new RectTransform[4];
        private readonly TMP_Text[] headings = new TMP_Text[4], values = new TMP_Text[4], units = new TMP_Text[4];
        private readonly UnityEngine.UI.Image[] dividers = new UnityEngine.UI.Image[2];
        private readonly AvState[] states = new AvState[4];
        private readonly AvGaugeGraphic fill;
        private float deckW;

        public OpsKpiDeck(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "Operations ledger");
            for (int i = 0; i < dividers.Length; i++) dividers[i] = AvLay.Solid(Rect, "Ledger divider", Color.clear);
            string[] labels = { MfdStrings.Operations.Funds, MfdStrings.Operations.OpsPoints,
                MfdStrings.Operations.OpIncome, MfdStrings.OpsPanel.BaseSlots };
            for (int i = 0; i < labels.Length; i++)
            {
                cells[i] = AvLay.Child(Rect, "Cell" + i);
                headings[i] = AvText.Make(Rect, "Key" + i, AvTextRole.Label, labels[i]);
                values[i] = AvText.Make(Rect, "Value" + i, i == Lead ? AvTextRole.Display : AvTextRole.Title, "--",
                    i == Lead ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.MidlineRight);
                units[i] = AvText.Make(Rect, "Unit" + i, AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineLeft);
                headings[i].raycastTarget = false;
                values[i].raycastTarget = false;
                units[i].raycastTarget = false;
                AvText.Fit(headings[i], false);
                AvText.Fit(values[i], false);
                AvText.Fit(units[i], false);
            }
            AvText.Size(values[Lead], 52f);
            fill = AvLay.Child(Rect, "Points of cap").gameObject.AddComponent<AvGaugeGraphic>();
            fill.raycastTarget = false;
            Restyle();
        }

        public int Count => values.Length;
        public float Fill { set => fill.Value = Mathf.Clamp01(value); }

        public void Set(int index, string value, string unit, AvState state, string tip = null)
        {
            bool changed = AvText.Set(values[index], value);
            changed |= AvText.Set(units[index], unit);
            if (changed && deckW > 0f) PlaceCell(index);
            AvTip.Set(cells[index], tip);
            if (state == states[index]) return;
            states[index] = state;
            AvBind.Color(values[index], ValueInk(state));
        }

        private static Color ValueInk(AvState state) => state switch
        {
            AvState.Inert => AvInk.Dim,
            AvState.Info or AvState.Caution or AvState.Danger => AvInk.State(state),
            _ => AvInk.Ink,
        };

        public override float Measure(float width) => DeckH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            deckW = s.W;
            float x = LeadW + 18f;
            AvLay.Place(fill.rectTransform, 8f, 86f, LeadW - 8f, 5f);
            for (int i = 0; i < dividers.Length; i++) AvLay.Place(dividers[i].rectTransform, x, (i + 1) * LineH, s.W - x, 1f);
            for (int i = 0; i < Count; i++) PlaceCell(i);
        }

        private float LeadW => Mathf.Floor(deckW * .42f);

        // The points an operation costs lead as one big number; the rest is a short list beside it.
        private void PlaceCell(int i)
        {
            float unitW = units[i].text.Length == 0 ? 0f : AvText.Width(units[i]) + 2f;
            if (i == Lead)
            {
                float leadUnit = Mathf.Min(unitW, LeadW * .45f), valW = Mathf.Min(AvText.Width(values[i]) + 2f, LeadW - leadUnit - 6f);
                AvLay.Place(cells[i], 0f, 0f, LeadW, DeckH);
                AvLay.Place(headings[i], 8f, 2f, LeadW - 8f, 18f);
                AvLay.Place(values[i], 8f, 20f, valW, 60f);
                AvLay.Place(units[i], 8f + valW + 5f, 52f, leadUnit, 18f);
                return;
            }
            float x = LeadW + 18f, w = Mathf.Max(1f, deckW - x), y = (i < Lead ? i : i - 1) * LineH;
            unitW = Mathf.Min(unitW, w * .4f);
            float keyW = Mathf.Min(AvText.Width(headings[i]) + 2f, w * .5f);
            AvLay.Place(cells[i], x, y, w, LineH);
            AvLay.Place(headings[i], x, y, keyW, LineH);
            AvLay.Place(values[i], x + keyW + 4f, y, Mathf.Max(1f, w - keyW - unitW - 8f), LineH);
            AvLay.Place(units[i], x + w - unitW, y, unitW, LineH);
        }

        public override void Restyle()
        {
            foreach (var divider in dividers) divider.color = AvInk.Hairline.WithAlpha(0.45f);
            fill.Track = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
            fill.FillColor = fill.FillEnd = AvInk.Select;
            fill.SetVerticesDirty();
            for (int i = 0; i < Count; i++)
            {
                AvBind.Color(headings[i], AvInk.Dim);
                AvBind.Color(values[i], ValueInk(states[i]));
                AvBind.Color(units[i], AvInk.Muted);
            }
        }
    }

    private sealed class OpsMissionCard : AvPart
    {
        private const float SignW = 46f, SignSize = 28f, CostW = 72f, HeadH = 34f;
        private readonly AvFrame frame;
        private readonly TMP_Text glyph, title, costText, summary, statusText;
        private readonly AvControl modeBtn, primaryBtn, unlockBtn;
        private readonly AvGaugeGraphic gauge, saved;
        private AvState state = AvState.Inert;
        private bool isShort, isArmed, isLocked, isCompactLock, showMode, showUnlock, placed;
        private AvSlot lastSlot;

        public OpsMissionCard(RectTransform parent, AvIcon icon, Action onMode, Action onPrimary, Action onUnlock)
        {
            Rect = AvLay.Child(parent, "MissionCard");
            frame = AvFrame.Add(Rect, "Frame", default);
            frame.Radius = 0f;
            frame.Stroke = 0f;
            AvLay.Fill(frame.rectTransform);

            glyph = AvIcons.Make(Rect, icon, SignSize, Color.white);
            title = AvText.Make(Rect, "Title", AvTextRole.Head, "", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(title, false);

            modeBtn = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.OpsPanel.Mode, onMode, AvButtonStyle.Default));
            modeBtn.SingleLine();

            costText = AvText.Make(Rect, "Cost", AvTextRole.Title, "", TextAlignmentOptions.MidlineRight);
            costText.raycastTarget = false;
            AvText.Fit(costText, false);

            summary = AvText.Make(Rect, "Summary", AvTextRole.ProseSmall, "", TextAlignmentOptions.TopLeft, wrap: true);
            summary.raycastTarget = false;

            var gaugeGo = new GameObject("Gauge", typeof(RectTransform), typeof(CanvasRenderer));
            gaugeGo.transform.SetParent(Rect, false);
            gauge = gaugeGo.AddComponent<AvGaugeGraphic>();
            gauge.Shape = AvGaugeShape.Segments;
            gauge.Segments = 10;
            gauge.SegmentGap = 1.5f;
            gauge.raycastTarget = false;

            saved = AvLay.Child(Rect, "Points saved for it").gameObject.AddComponent<AvGaugeGraphic>();
            saved.raycastTarget = false;

            statusText = AvText.Make(Rect, "Status", AvTextRole.ProseSmall, "", TextAlignmentOptions.MidlineLeft);
            statusText.raycastTarget = false;
            AvText.Fit(statusText, false);

            primaryBtn = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.OpsPanel.AimOnMap, onPrimary, AvButtonStyle.Primary, AvIcon.Target));
            primaryBtn.SingleLine();

            unlockBtn = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.OpsPanel.FobTab, onUnlock, AvButtonStyle.Quiet, AvIcon.ArrowRight, iconRight: true));
            unlockBtn.SingleLine();
            unlockBtn.gameObject.SetActive(false);

            Restyle();
        }

        public void Bind(
            WarOpsActionId id,
            string title,
            string summary,
            string modeLabel,
            bool modeEnabled,
            bool modeActive,
            string costText,
            float saved01,
            float gauge01,
            string statusText,
            AvState state,
            bool armed,
            Cta cta,
            string actionStatus,
            bool compactLock = false)
        {
            AvIcons.Set(glyph, ActionIcon(id), SignSize);
            bool changed = AvText.Set(this.title, title);
            changed |= AvText.Set(this.summary, summary);
            AvText.Set(this.costText, costText);
            AvText.Set(this.statusText, statusText);
            gauge.Value = Mathf.Clamp01(gauge01);
            saved.Value = Mathf.Clamp01(saved01);

            bool hasMode = !string.IsNullOrEmpty(modeLabel);
            if (showMode != hasMode)
            {
                showMode = hasMode;
                modeBtn.gameObject.SetActive(hasMode);
                changed = true;
            }
            if (hasMode)
            {
                if (!string.Equals(modeBtn.Label, modeLabel, StringComparison.Ordinal))
                {
                    modeBtn.Label = modeLabel;
                    changed = true;
                }
                modeBtn.Interactable = modeEnabled;
                modeBtn.Latched = modeActive;
                AvTip.Set(modeBtn.Rect, id == WarOpsActionId.AsatLaunch ? MfdStrings.OpsPanel.LocateEnemySatTip : MfdStrings.OpsPanel.SwitchModeTip);
            }

            bool unlock = cta == Cta.Unlock;
            modeBtn.Shut = unlock;
            if (showUnlock != unlock || isCompactLock != compactLock)
            {
                showUnlock = unlock;
                isCompactLock = compactLock;
                unlockBtn.gameObject.SetActive(unlock && !compactLock);
                primaryBtn.gameObject.SetActive(!unlock && !compactLock);
                gauge.gameObject.SetActive(!unlock && !compactLock);
                this.statusText.gameObject.SetActive(!compactLock);
                changed = true;
            }
            if (!compactLock)
            {
                if (unlock)
                {
                    string fobLabel = MfdStrings.OpsPanel.FobTab;
                    if (!string.Equals(unlockBtn.Label, fobLabel, StringComparison.Ordinal))
                    {
                        unlockBtn.Label = fobLabel;
                        changed = true;
                    }
                    unlockBtn.Interactable = true;
                    AvTip.Set(unlockBtn.Rect, MfdStrings.OpsPanel.SwitchToFobTip(statusText));
                }
                else
                {
                    string btnLabel = armed ? MfdStrings.OpsPanel.Cancel : cta == Cta.Fire ? MfdStrings.OpsPanel.Launch : cta == Cta.Aim ? MfdStrings.OpsPanel.AimOnMap : actionStatus;
                    AvButtonStyle btnStyle = armed ? AvButtonStyle.Quiet : cta == Cta.Fire || cta == Cta.Aim ? AvButtonStyle.Primary : AvButtonStyle.Default;
                    AvIcon btnIcon = armed ? AvIcon.X : cta == Cta.Fire ? ActionIcon(id) : cta == Cta.Aim ? AvIcon.Target : LockedIcon(actionStatus);
                    changed |= SetButton(primaryBtn, btnLabel, btnStyle, armed || cta == Cta.Fire || cta == Cta.Aim, btnIcon);
                    AvTip.Set(primaryBtn.Rect, armed ? MfdStrings.OpsPanel.CancelTargetTip : statusText);
                }
            }

            AvTip.Set(Rect, summary);

            bool locked = unlock || (cta == Cta.Off && !armed);
            bool tooDear = saved01 < 1f;
            if (state != this.state || armed != isArmed || locked != isLocked || tooDear != isShort)
            {
                isShort = tooDear;
                this.state = state;
                isArmed = armed;
                isLocked = locked;
                Paint();
            }
            if (changed)
            {
                if (placed) Place(lastSlot);
                Changed();
            }
        }

        public override float Measure(float width)
        {
            float sumH = AvText.Height(summary, SummaryW(width));
            return HeadH + sumH + (isCompactLock ? 14f : 44f);
        }

        private static float SummaryW(float width) => Mathf.Max(40f, width - SignW - CostW - 22f);

        // The sign and the price stand at the two ends, the words between them.
        public override void Place(AvSlot s)
        {
            base.Place(s);
            lastSlot = s;
            placed = true;

            const float pad = 10f;
            float modeW = showMode ? Mathf.Clamp(modeBtn.PreferredWidth + 8f, 54f, 98f) : 0f;
            float rx = s.W - pad, wordsW = SummaryW(s.W), sumH = AvText.Height(summary, wordsW);

            AvLay.Place(glyph.rectTransform, 6f, (HeadH + sumH + 10f - SignSize) * .5f, SignSize, SignSize);
            AvLay.Place(title.rectTransform, SignW, 8f, Mathf.Max(20f, wordsW - (showMode ? modeW + 6f : 0f)), 24f);
            AvLay.Place(costText.rectTransform, rx - CostW, 8f, CostW, 24f);
            AvLay.Place(saved.rectTransform, rx - CostW + 12f, HeadH + 6f, CostW - 12f, 4f);
            if (showMode)
                AvLay.Place(modeBtn.Rect, rx - CostW - 2f - modeW, 8f, modeW, 24f);
            AvLay.Place(summary.rectTransform, SignW, HeadH, wordsW, sumH);

            if (isCompactLock) return;

            float botY = s.H - 34f;
            if (showUnlock)
            {
                float btnW = Mathf.Clamp(unlockBtn.PreferredWidth + 12f, 84f, 130f);
                float leftW = Mathf.Max(40f, s.W - SignW - pad - btnW - 10f);
                AvLay.Place(statusText.rectTransform, SignW, botY, leftW, 24f);
                AvLay.Place((RectTransform)gauge.transform, 0f, 0f, 0f, 0f);
                AvLay.Place(unlockBtn.Rect, s.W - pad - btnW, botY - 1f, btnW, 25f);
            }
            else
            {
                float btnW = Mathf.Clamp(Mathf.Max(94f, primaryBtn.PreferredWidth + 10f), 84f, 148f);
                float leftW = Mathf.Max(40f, s.W - SignW - pad - btnW - 10f);
                AvLay.Place(statusText.rectTransform, SignW, botY - 2f, leftW, 18f);
                AvLay.Place((RectTransform)gauge.transform, SignW, botY + 20f, leftW, 5f);
                AvLay.Place(primaryBtn.Rect, s.W - pad - btnW, botY - 3f, btnW, 28f);
            }
        }

        public override void Restyle() => Paint();

        private static AvIcon LockedIcon(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return AvIcon.Lock;
            if (tag.StartsWith(MfdStrings.OpsPanel.CoolPrefix, StringComparison.Ordinal) ||
                tag.StartsWith(MfdStrings.OpsPanel.CdPrefix, StringComparison.Ordinal) ||
                tag.StartsWith(MfdStrings.OpsPanel.SatBurnPrefix, StringComparison.Ordinal) ||
                tag == MfdStrings.OpsPanel.Ascent ||
                tag == MfdStrings.OpsPanel.MovingUpper ||
                tag == MfdStrings.OpsPanel.InboundUpper)
                return AvIcon.Clock;
            if (tag.StartsWith(MfdStrings.OpsPanel.NeedPrefix, StringComparison.Ordinal) || tag == MfdStrings.Operations.Denied)
                return AvIcon.AlertTriangle;
            return AvIcon.Lock;
        }

        private void Paint()
        {
            Color stCol = state == AvState.Inert ? AvInk.Dim : AvInk.State(state);
            AvRowChrome.Flat(frame, isArmed);

            // A shut mission stays readable: it has no button, and that already says it can't be flown yet.
            glyph.color = isArmed ? AvInk.Ink : isLocked && state == AvState.Inert ? AvInk.Dim : stCol;
            title.color = AvStyleHost.FuiInk("row-name", AvTheme.TextPrimary);
            summary.color = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
            statusText.color = isArmed ? AvInk.Ink : isLocked && state == AvState.Inert ? AvInk.Muted : stCol;

            Color price = isShort ? AvInk.State(AvState.Caution) : AvInk.Ink;
            costText.color = price;
            saved.Track = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
            saved.FillColor = saved.FillEnd = isShort ? price : AvInk.Dim;
            saved.SetVerticesDirty();

            gauge.Track = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
            gauge.FillColor = gauge.FillEnd = isArmed ? AvInk.Select : stCol;
            gauge.SetVerticesDirty();

            modeBtn.Restyle();
            primaryBtn.Restyle();
            unlockBtn.Restyle();
        }
    }

    private sealed class OpsAssetDeck : AvPart
    {
        private readonly int count;
        private readonly AssetSlot[] slots;
        private AvSlot lastSlot;

        private sealed class AssetSlot
        {
            public RectTransform Rect;
            public AvFrame Frame, ChipBack, ChipDot;
            public TMP_Text Icon, Title, ChipText, Site;
            public AvGaugeGraphic Bar;
            public AvControl FocusBtn;
            public WarOpsSiteKind Kind;
            public AvState State = AvState.Inert;
            public int StyledGen = -1;
        }

        public OpsAssetDeck(RectTransform parent, int slotCount, Action<WarOpsSiteKind> onFocus)
        {
            count = Mathf.Clamp(slotCount, 1, 2);
            Rect = AvLay.Child(parent, "OpsAssetDeck");
            slots = new AssetSlot[count];
            for (int i = 0; i < count; i++)
            {
                var a = new AssetSlot { Rect = AvLay.Child(Rect, "Asset" + i) };
                a.Frame = AvFrame.Add(a.Rect, "Frame", default);
                a.Frame.Radius = 0f;
                a.Frame.Stroke = 0f;
                AvLay.Fill(a.Frame.rectTransform);

                a.Icon = AvIcons.Make(a.Rect, AvIcon.RadarDish, 14f, Color.white);
                a.Title = AvText.Make(a.Rect, "Title", AvTextRole.Head, string.Empty);
                AvText.Fit(a.Title, false);

                a.ChipBack = AvFrame.Add(a.Rect, "ChipBack", default);
                a.ChipBack.Radius = 0f;
                a.ChipBack.Stroke = 0f;
                a.ChipDot = AvFrame.Add(a.Rect, "ChipDot", default);
                a.ChipDot.Radius = 0f;
                a.ChipDot.Stroke = 0f;
                a.ChipText = AvText.Make(a.Rect, "ChipText", AvTextRole.Label, string.Empty);
                a.ChipText.fontStyle = FontStyles.UpperCase;
                AvText.Fit(a.ChipText, false);

                a.Site = AvText.Make(a.Rect, "Site", AvTextRole.ProseSmall, string.Empty);
                AvText.Fit(a.Site, false);

                var barGo = new GameObject("Bar", typeof(RectTransform), typeof(CanvasRenderer));
                barGo.transform.SetParent(a.Rect, false);
                a.Bar = barGo.AddComponent<AvGaugeGraphic>();
                a.Bar.Shape = AvGaugeShape.Segments;
                a.Bar.Segments = 10;
                a.Bar.SegmentGap = 2f;
                a.Bar.raycastTarget = false;

                a.FocusBtn = AvControl.Make(a.Rect, new AvControl.Spec(MfdStrings.Operations.Focus, () => onFocus?.Invoke(a.Kind), AvButtonStyle.Quiet, AvIcon.Focus2));
                a.FocusBtn.SingleLine();
                slots[i] = a;
            }
            Restyle();
        }

        public void Bind(int idx, WarOpsSiteKind kind, string title, string chip, string siteText, float fill01, AvState st, bool canFocus)
        {
            if (idx < 0 || idx >= count) return;
            AssetSlot a = slots[idx];
            a.Kind = kind;
            AvIcons.Set(a.Icon, SiteIcon(kind), 14f);
            AvText.Set(a.Title, title);
            bool chipChanged = AvText.Set(a.ChipText, chip);
            bool details = siteText != MfdStrings.Operations.FoundFobFirst;
            if (a.Site.gameObject.activeSelf != details)
            {
                a.Site.gameObject.SetActive(details);
                a.Bar.gameObject.SetActive(details);
                a.FocusBtn.gameObject.SetActive(details);
                Changed();
            }
            AvText.Set(a.Site, siteText);
            AvTip.Set(a.Rect, canFocus ? null : siteText);
            AvTip.Set(a.FocusBtn.Rect, canFocus ? MfdStrings.OpsPanel.LocateOnMapTip : siteText);
            a.Bar.Value = Mathf.Clamp01(fill01);
            a.FocusBtn.Interactable = canFocus;
            if (a.State != st || a.StyledGen != AvStyleHost.FuiGeneration)
            {
                a.State = st;
                PaintSlot(a);
            }
            if (chipChanged && lastSlot.W > 0f) Place(lastSlot);
        }

        public override float Measure(float width)
        {
            foreach (AssetSlot slot in slots) if (slot.Site.gameObject.activeSelf) return 72f;
            return 34f;
        }

        public override void Place(AvSlot s)
        {
            base.Place(s);
            lastSlot = s;
            float colW = count == 1 ? s.W : AvFlowMath.ColumnWidth(s.W, 2, 8f);
            for (int i = 0; i < count; i++)
            {
                AssetSlot a = slots[i];
                float x = i * (colW + 8f);
                AvLay.Place(a.Rect, x, 0f, colW, s.H);
                float chipW = Mathf.Min(colW * 0.44f, Mathf.Max(54f, AvText.Width(a.ChipText) + 22f));
                AvLay.Place(a.Icon.rectTransform, 11f, 10f, 14f, 14f);
                AvLay.Place(a.Title.rectTransform, 29f, 8f, Mathf.Max(0f, colW - chipW - 43f), 18f);
                AvLay.Place(a.ChipBack.rectTransform, colW - chipW - 10f, 8f, chipW, 18f);
                AvLay.Place(a.ChipDot.rectTransform, colW - chipW - 4f, 14.5f, 5f, 5f);
                AvLay.Place(a.ChipText.rectTransform, colW - chipW + 4f, 8f, Mathf.Max(0f, chipW - 18f), 18f);
                AvLay.Place(a.Site.rectTransform, 12f, 28f, Mathf.Max(0f, colW - 24f), 16f);
                float btnW = Mathf.Clamp(a.FocusBtn.PreferredWidth + 10f, 68f, 94f);
                AvLay.Place((RectTransform)a.Bar.transform, 12f, s.H - 17f, Mathf.Max(20f, colW - btnW - 28f), 4f);
                AvLay.Place(a.FocusBtn.Rect, colW - btnW - 10f, s.H - 29f, btnW, 26f);
            }
        }

        public override void Restyle()
        {
            for (int i = 0; i < count; i++) PaintSlot(slots[i]);
        }

        private static void PaintSlot(AssetSlot a)
        {
            a.StyledGen = AvStyleHost.FuiGeneration;
            Color stColor = a.State == AvState.Inert ? AvInk.Dim : AvInk.State(a.State);
            AvRowChrome.Flat(a.Frame);
            a.Icon.color = stColor;
            a.Title.color = AvInk.Ink;
            a.Site.color = AvInk.Dim;
            a.ChipBack.Paint(a.State == AvState.Inert ? AvInk.Raised : stColor.WithAlpha(0.14f), Color.clear);
            a.ChipDot.Paint(stColor, Color.clear);
            a.ChipText.color = stColor;
            a.Bar.Track = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
            a.Bar.FillColor = a.Bar.FillEnd = stColor;
            a.Bar.SetVerticesDirty();
            a.FocusBtn.Restyle();
        }
    }

    private sealed class OpsBadgeRow : AvPart
    {
        private const float PadX = 10f, PadY = 7f, BtnGap = 6f, TagGap = 8f, PillH = 20f, IconSize = 15f, IconGap = 22f;
        private readonly AvFrame frame, pill;
        private readonly UnityEngine.UI.Image rail, bottomRule;
        private readonly TMP_Text icon, name, sub, pillText;
        private readonly AvHit hit;
        private readonly bool showRail, hasIcon;
        private readonly List<AvControl> trailing = new List<AvControl>(3);
        private int visibleControls;
        private AvState state = AvState.Info;
        /// <summary>The buttons drop under the words when these would get less width than this.</summary>
        public float WordsAtLeast = 120f;
        private bool hover, placed;
        private AvSlot lastSlot;
        private int styledLook = -1, styledGen = -1, styledTrailing = -1;
        private string styledPill = "";

        public OpsBadgeRow(RectTransform parent, Action onClick = null, bool showRail = true, bool showBottomRule = true, AvIcon leadingIcon = AvIcon.None)
        {
            this.showRail = showRail;
            hasIcon = leadingIcon != AvIcon.None;
            Rect = AvLay.Child(parent, "OpsRow");
            frame = AvFrame.Add(Rect, "Frame", default);
            frame.Radius = 0f; frame.Stroke = 0f; frame.Bracket = 0f;
            AvLay.Fill(frame.rectTransform);
            bottomRule = showBottomRule ? AvLay.Solid(Rect, "Rule", Color.clear) : null;
            rail = showRail ? AvLay.Solid(Rect, "Rail", Color.clear) : null;
            icon = hasIcon ? AvIcons.Make(Rect, leadingIcon, IconSize, Color.white) : null;
            name = AvText.Make(Rect, "Name", AvTextRole.Head, "", TextAlignmentOptions.TopLeft, true);
            sub = AvText.Make(Rect, "Sub", AvTextRole.ProseSmall, "", TextAlignmentOptions.TopLeft, true);
            pill = AvFrame.Add(Rect, "CostPill", default);
            pill.Radius = 0f; pill.Stroke = 0f; pill.Bracket = 0f;
            pill.raycastTarget = false;
            pillText = AvText.Make(Rect, "CostText", AvTextRole.DataStrong, "", TextAlignmentOptions.Center);
            AvText.Fit(pillText, false);
            pill.gameObject.SetActive(false);
            pillText.gameObject.SetActive(false);
            if (onClick != null)
            {
                hit = AvHit.On(frame);
                hit.Hover = h => { hover = h; Restyle(); };
                hit.Click = _ => onClick();
            }
            Restyle();
        }

        private float MinRowH => 36f;

        public void Set(string n, string s, string badge, AvState st = AvState.Info)
        {
            string nextN = n ?? "", nextS = s ?? "", nextB = badge ?? "";
            bool nameChanged = AvText.Set(name, nextN);
            bool subChanged = AvText.Set(sub, nextS);
            bool badgeChanged = AvText.Set(pillText, nextB);
            if (badgeChanged)
            {
                bool hasBadge = nextB.Length > 0;
                pill.gameObject.SetActive(hasBadge);
                pillText.gameObject.SetActive(hasBadge);
            }
            if (st != state || badgeChanged) { state = st; styledLook = -1; Restyle(); }
            if (!nameChanged && !subChanged && !badgeChanged) return;
            if (placed) Place(lastSlot);
            Changed();
        }

        public AvControl AddTrailing(AvControl.Spec spec)
        {
            if (trailing.Count >= 3) return null;
            AvControl c = AvControl.Make(Rect, spec);
            trailing.Add(c);
            visibleControls = trailing.Count;
            LayoutChanged();
            return c;
        }

        public void ShowControls(int count)
        {
            count = Mathf.Clamp(count, 0, trailing.Count);
            if (visibleControls == count) return;
            visibleControls = count;
            for (int i = 0; i < trailing.Count; i++) trailing[i].gameObject.SetActive(i < count);
            LayoutChanged();
        }

        private void LayoutChanged()
        {
            if (placed) Place(lastSlot);
            Changed();
        }

        private float PillWidth(float maxW)
        {
            if (pillText.text.Length == 0) return 0f;
            return Mathf.Clamp(Mathf.Ceil(AvText.Width(pillText)) + 16f, 40f, Mathf.Min(88f, maxW));
        }

        private static float ButtonWidth(AvControl control)
        {
            bool iconOnly = string.IsNullOrEmpty(control.Label);
            return iconOnly ? 32f : Mathf.Max(54f, Mathf.Ceil(control.PreferredWidth) + 8f);
        }

        private float ButtonsWidth()
        {
            if (visibleControls == 0) return 0f;
            float w = 0f;
            for (int i = 0; i < visibleControls; i++)
            {
                if (i > 0) w += BtnGap;
                w += ButtonWidth(trailing[i]);
            }
            return w;
        }

        private float RightClusterWidth(float maxPillW)
        {
            float bw = ButtonsWidth();
            float pw = PillWidth(maxPillW);
            if (bw <= 0f) return pw;
            return pw > 0f ? pw + TagGap + bw : bw;
        }

        private float LeftPad => (showRail ? PadX + 4f : PadX) + (hasIcon ? IconGap : 0f);

        private bool Stacked(float width, float rightW) =>
            visibleControls > 0 && width - LeftPad - PadX - (rightW > 0f ? rightW + 10f : 0f) < WordsAtLeast;

        private float TextWidth(float width, float rightW, bool stacked) =>
            Mathf.Max(1f, width - LeftPad - PadX - (!stacked && rightW > 0f ? rightW + 10f : 0f));

        private float MainHeight(float textWidth) =>
            AvText.Height(name, textWidth) + (sub.text.Length > 0 ? 2f + AvText.Height(sub, textWidth) : 0f);

        private float ActionsHeight()
        {
            float h = pillText.text.Length > 0 ? PillH : 0f;
            for (int i = 0; i < visibleControls; i++)
                h = Mathf.Max(h, Mathf.Max(26f, trailing[i].PreferredHeight(ButtonWidth(trailing[i]))));
            return h;
        }

        public override float Measure(float width)
        {
            float rightW = RightClusterWidth(width * 0.25f);
            bool stacked = Stacked(width, rightW);
            float main = MainHeight(TextWidth(width, rightW, stacked));
            float actions = ActionsHeight();
            if (!stacked) return Mathf.Max(MinRowH, Mathf.Max(main + 2f * PadY, actions + 2f * PadY));
            return Mathf.Max(MinRowH, main + 8f + actions + 2f * PadY);
        }

        public override void Place(AvSlot s)
        {
            base.Place(s);
            lastSlot = s; placed = true;
            float leftX = LeftPad;
            float pillW = PillWidth(s.W * 0.25f);
            float rightW = RightClusterWidth(s.W * 0.25f);
            bool stacked = Stacked(s.W, rightW);
            float w = TextWidth(s.W, rightW, stacked);
            float nh = AvText.Height(name, w);
            float main = MainHeight(w);
            float actionH = ActionsHeight();

            if (bottomRule != null) AvLay.Place(bottomRule.rectTransform, 0f, s.H - 1f, s.W, 1f);
            if (rail != null) AvLay.Place(rail.rectTransform, 0f, PadY, 3f, s.H - 2f * PadY);

            bool singleLine = !stacked && sub.text.Length == 0;
            bool hasSub = sub.text.Length > 0;
            float textY = singleLine ? Mathf.Max(2f, (s.H - nh) * 0.5f) : PadY;
            if (icon != null && hasIcon)
            {
                float ix = showRail ? PadX + 4f : PadX;
                float iy = singleLine ? Mathf.Max(2f, (s.H - IconSize) * 0.5f) : PadY + 1f;
                AvLay.Place(icon.rectTransform, ix, iy, IconSize, IconSize);
            }
            AvLay.Place(name.rectTransform, leftX, textY, w, nh);
            if (sub.gameObject.activeSelf != hasSub) sub.gameObject.SetActive(hasSub);
            if (hasSub) AvLay.Place(sub.rectTransform, leftX, PadY + nh + 2f, w, AvText.Height(sub, w));

            float clusterTop = stacked ? PadY + main + 8f : Mathf.Max(PadY, (s.H - actionH) * 0.5f);
            float rightEdge = s.W - PadX;
            if (stacked && visibleControls > 0)
            {
                float x = leftX;
                if (pillW > 0f)
                {
                    float py = clusterTop + (actionH - PillH) * 0.5f;
                    AvLay.Place(pill.rectTransform, x, py, pillW, PillH);
                    AvLay.Place(pillText.rectTransform, x + 2f, py, Mathf.Max(0f, pillW - 4f), PillH);
                    x += pillW + TagGap;
                }
                float availBtns = Mathf.Max(40f, rightEdge - x);
                float colW = AvFlowMath.ColumnWidth(availBtns, visibleControls, BtnGap);
                for (int i = 0; i < visibleControls; i++)
                    AvLay.Place(trailing[i].Rect, x + i * (colW + BtnGap), clusterTop, colW, actionH);
            }
            else
            {
                float x = rightEdge;
                for (int i = visibleControls - 1; i >= 0; i--)
                {
                    float cw = ButtonWidth(trailing[i]);
                    x -= cw;
                    AvLay.Place(trailing[i].Rect, x, clusterTop + (actionH - 26f) * 0.5f, cw, 26f);
                    if (i > 0 || pillW > 0f) x -= i > 0 ? BtnGap : TagGap;
                }
                if (pillW > 0f)
                {
                    float py = clusterTop + (actionH - PillH) * 0.5f;
                    float px = x - pillW;
                    AvLay.Place(pill.rectTransform, px, py, pillW, PillH);
                    AvLay.Place(pillText.rectTransform, px + 2f, py, Mathf.Max(0f, pillW - 4f), PillH);
                }
            }
        }

        public override void Restyle()
        {
            int look = (hover ? 4 : 0) | ((int)state << 3);
            string curPill = pillText.text;
            if (look == styledLook && styledGen == AvStyleHost.FuiGeneration && styledTrailing == trailing.Count && styledPill == curPill) return;
            styledLook = look; styledGen = AvStyleHost.FuiGeneration; styledTrailing = trailing.Count; styledPill = curPill;

            string st = hover ? "hover" : null;
            AvStyle r = AvStyleHost.FuiStyle("row", state, st);
            frame.Stroke = 0f;
            frame.Paint(hover ? AvInk.Raised.WithAlpha(.45f) : Color.clear, Color.clear);
            if (bottomRule != null) bottomRule.color = AvStyleHost.FuiColor("hairline", AvTheme.Hairline).WithAlpha(.5f);
            if (rail != null)
            {
                rail.color = state == AvState.Caution || state == AvState.Danger
                    ? AvStyleHost.Resolve(r.Rail, AvInk.State(state))
                    : Color.clear;
            }
            if (icon != null && hasIcon)
                icon.color = state == AvState.Inert ? AvInk.Dim : AvInk.State(state);
            name.color = AvStyleHost.FuiInk("row-name", AvTheme.TextPrimary);
            sub.color = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);

            Color pillInk = state == AvState.Inert ? AvInk.Ink : AvInk.State(state);
            Color pillBg = state == AvState.Inert ? AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground) : pillInk.WithAlpha(0.14f);
            pill.Stroke = 0f;
            pill.Paint(pillBg, Color.clear);
            pillText.color = pillInk;
            for (int i = 0; i < trailing.Count; i++) trailing[i].Restyle();
        }
    }
}
