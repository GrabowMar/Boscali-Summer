using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx.Configuration;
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
    private const int ActionsPerTab = 4, Levels = 3, TabSkill = TabCount, RowGroups = TabCount + 1;
    private static int ActionCount(int tab) => tab == TabSpace ? 4 : 3;

    /// <summary>The branch each tab runs; meaningless for the FOB tab.</summary>
    internal static readonly WarOpsFamily[] TabFamily = { default, WarOpsFamily.Space, WarOpsFamily.Cyber, WarOpsFamily.Sof, WarOpsFamily.Fires };

    private static readonly WarOpsActionId[,] TabActions =
    {
        { default, default, default, default },
        { WarOpsActionId.ReconPass, WarOpsActionId.MoverTracking, WarOpsActionId.AsatLaunch, WarOpsActionId.TungstenRod },
        { WarOpsActionId.JamRadar, WarOpsActionId.CommsBlackout, WarOpsActionId.AdNetDown, default },
        { WarOpsActionId.WatchPost, WarOpsActionId.Lase, WarOpsActionId.Sabotage, default },
        { WarOpsActionId.Barrage, WarOpsActionId.SmokeEmp, WarOpsActionId.PrecisionStrike, default },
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
    private enum Pick : byte { None, Found, Move }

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
        public readonly bool HasPool, SpaceDenied, EnemySat, NoFob;
        public readonly float Balance, GameTime;
        public readonly Vector2 Span;

        public Ctx(byte side, bool hasPool, float balance, bool spaceDenied, bool enemySat, bool noFob, float gameTime, Vector2 span)
        {
            Side = side;
            HasPool = hasPool;
            Balance = balance;
            SpaceDenied = spaceDenied;
            EnemySat = enemySat;
            NoFob = noFob;
            GameTime = gameTime;
            Span = span;
        }
    }

    private readonly ConfigEntry<bool> enabled;
    private readonly List<WarOpsSiteView> sideSites = new List<WarOpsSiteView>(8);
    private readonly List<RaycastResult> raycastScratch = new List<RaycastResult>(16);

    private OpsHeaderBand headerBand;
    private AvCard baseCard;
    private OpsBadgeRow baseRow;
    private AvControl focusButton, siteButton;
    private AvSection fobSection, pathSection;
    private GrowthBoard growth;
    private OpsTruckStrip truckStrip;

    private readonly OpsAssetDeck[] assetDecks = new OpsAssetDeck[TabCount];
    private readonly AvSection[] assetSections = new AvSection[TabCount];
    private readonly AvSection[] actionSections = new AvSection[TabCount];
    private readonly OpsMissionCard[,] missionCards = new OpsMissionCard[TabCount, ActionsPerTab];
    private readonly Cta[,] actionCta = new Cta[TabCount, ActionsPerTab];
    private readonly int[,] actionUnlockTab = new int[TabCount, ActionsPerTab];
    private readonly int[,] actionUnlockLevel = new int[TabCount, ActionsPerTab];

    private readonly byte[] levelScratch = new byte[OpsDoctrine.BranchCount];
    private readonly float[] familyFactor = { 1f, 1f, 1f, 1f };

    private OpsBaseWire ownBase;
    private bool hasOwnBase;
    private OpsFobStatus fobStatus;
    private readonly List<OpsFobModule> fobModules = new List<OpsFobModule>(10);
    private Pick pick;
    private int lastOpsRev = -1, lastWarRev = -1, lastPoolBal = int.MinValue, lastPage = -1;
    private byte lastSide;
    private Pick lastPick;
    private bool armed, wasVisible, rightPickDown, lastArmed, lastNoFob, ticking;
    private WarOpsActionId armedId, lastArmedId;
    private Vector2 rightPickPos;
    private float nextPeriodicRefresh;
    private PointerEventData cachedPointerData;
    private EventSystem cachedEventSystem;

    public OpsSitesPanel(ConfigEntry<bool> enabled)
        : base(MfdSlots.Ops, MfdStrings.Operations.Ops, "BoscaliOperations.Screen", true, MfdMount.Claim,
            (AvIcon.Flag, "FOB"), (AvIcon.Satellite, "SPACE"), (AvIcon.Radar2, "CYBER"), (AvIcon.Crosshair, "SOF"), (AvIcon.Bomb, "FIRES"))
    {
        Rail = new MfdRailInfo(MfdStrings.Operations.OpsUpper, AvIcon.CallDown, MfdRailGroup.War, 2);
        this.enabled = enabled ?? throw new ArgumentNullException(nameof(enabled));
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
        baseCard = null;
        baseRow = null;
        focusButton = siteButton = null;
        fobSection = pathSection = null;
        Array.Clear(assetDecks, 0, assetDecks.Length);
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
        armed = wasVisible = rightPickDown = ticking = lastNoFob = false;
        armedId = lastArmedId = default;
        lastOpsRev = lastWarRev = lastPage = -1;
        lastSide = 0;
        lastPoolBal = int.MinValue;
        lastArmed = false;
        nextPeriodicRefresh = 0f;
        cachedPointerData = null;
        cachedEventSystem = null;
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
        console.SetTabTip(TabFob, "Deploy or relocate your FOB and build branch upgrades.");
        console.SetTabTip(TabSpace, "Orbital reconnaissance, GMTI tracking, ASAT and kinetic strikes.");
        console.SetTabTip(TabCyber, "Electronic warfare jamming, datalink blackout and AD suppression.");
        console.SetTabTip(TabSof, "Helicopter-inserted SOF watch posts, laser designation and sabotage.");
        console.SetTabTip(TabFires, "Artillery barrages, smoke/EMP screens and precision guided rounds.");
        headerBand = new OpsHeaderBand(console.Root);
        console.HeaderBand(headerBand);

        ComposeFob(console);
        for (int t = TabSpace; t < TabCount; t++)
        {
            int tab = t;
            AvFlow page = console.Page(t);
            if (tab == TabSpace) ComposeFeed(page);

            actionSections[t] = page.Section(TabIcon(t), "Missions", MfdStrings.Operations.Standby);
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
        }
    }

    private void ComposeFob(AvConsole console)
    {
        AvFlow page = console.Page(TabFob);
        fobSection = page.Section(AvIcon.Flag, MfdStrings.Operations.FobCommandPost, MfdStrings.Operations.NoFob);
        baseCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, null, brackets: false));
        AvFlow bf = baseCard.Flow;
        baseRow = bf.Add(new OpsBadgeRow(bf.Content, FocusBase, showRail: false, showBottomRule: false, leadingIcon: AvIcon.Flag));
        AvButtons requisition = bf.Buttons(
            new AvControl.Spec(MfdStrings.Operations.Focus, FocusBase, AvButtonStyle.Quiet, AvIcon.Focus2),
            new AvControl.Spec(MfdStrings.Operations.PlaceFob, OnSiteButton, AvButtonStyle.Default, AvIcon.MapPin));
        focusButton = requisition.Controls[0];
        siteButton = requisition.Controls[1];
        AvTip.Set(focusButton.Rect, "Center the map on your deployed FOB.");

        pathSection = page.Section(AvIcon.Building, "Base development", "--");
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
        TickMapInteractions();
        if (Console != null && Console.CurrentPage == TabSpace) TickFeed();

        bool warUp = WarState.Available;
        byte side = warUp ? WarState.LocalSide : (byte)0;
        bool noFob = SupportFrontState.OpsWithoutFob;
        int poolBal = warUp && side != 0 && WarState.TryGetPool(side, out WarPoolView pool) ? Mathf.FloorToInt(pool.Balance) : int.MinValue;
        bool dirty = WarState.OpsRevision != lastOpsRev || (warUp ? WarState.Revision : -1) != lastWarRev || side != lastSide ||
                     poolBal != lastPoolBal || (Console != null ? Console.CurrentPage : -1) != lastPage ||
                     armed != lastArmed || armedId != lastArmedId || pick != lastPick || noFob != lastNoFob ||
                     (ticking && Time.unscaledTime >= nextPeriodicRefresh);
        if (dirty || justShown) Refresh();
        if (justShown && Console != null)
        {
            int curTab = Console.CurrentPage;
            if (baseRow != null && baseRow.Owner != null) baseRow.Owner.Relayout();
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
        WarPoolView pool = default;
        bool hasPool = warUp && side != 0 && WarState.TryGetPool(side, out pool);
        int tab = Mathf.Clamp(Console.CurrentPage, 0, TabCount - 1);
        if (side != lastSide) { CancelArmedAndPick(false); CloseFeed(); }

        lastOpsRev = WarState.OpsRevision;
        lastWarRev = warUp ? WarState.Revision : -1;
        lastSide = side;
        lastPoolBal = hasPool ? Mathf.FloorToInt(pool.Balance) : int.MinValue;
        lastPage = Console.CurrentPage;
        lastArmed = armed;
        lastArmedId = armedId;
        lastPick = pick;
        lastNoFob = noFob;

        WarSnapshotView snap = warUp ? WarState.Snapshot : WarSnapshotView.Empty;
        float gameTime = WarState.GameTime;
        CollectSideSites(side);

        var c = new Ctx(side, hasPool, hasPool ? pool.Balance : 0f,
            side != 0 && HasSpaceDenial(snap.Effects, side, gameTime),
            side != 0 && HasAliveEnemySatellite(side),
            noFob, gameTime, TheaterFrame.Resolve());

        int live = 0;
        ticking = hasOwnBase && (fobStatus.Inbound > 0 || ownBase.Moving);
        if (hasOwnBase && !ticking)
            for (int i = 0; i < ownBase.Modules.Length; i++)
                if (ownBase.Modules[i].State == OpsService.ModuleEnRoute) { ticking = true; break; }
        for (int i = 0; i < sideSites.Count; i++)
        {
            WarOpsSiteView s = sideSites[i];
            if (s.Alive && s.ActiveUntil > gameTime) live++;
            if (s.ActiveUntil > gameTime || s.CooldownUntil > gameTime || s.Kind == WarOpsSiteKind.Satellite) ticking = true;
        }
        BindHeader(in c, hasPool ? pool.IncomePerMin : 0f, live);
        if (tab == TabFob) BindFob(in c);
        else
        {
            if (tab == TabSpace) BindFeed(in c);
            bool btnChanged = false;
            int ready = 0;
            int count = ActionCount(tab);
            for (int a = 0; a < ActionsPerTab; a++)
            {
                if (a >= count) { missionCards[tab, a].SetShown(false); continue; }
                missionCards[tab, a].SetShown(true);
                if (BindMissionCard(tab, a, in c)) ready++;
            }
            actionSections[tab].SetCaption(c.Side == 0 ? MfdStrings.Operations.Standby
                : c.NoFob ? "NO-FOB · " + ready + " READY"
                : !hasOwnBase ? "FOB REQUIRED"
                : MfdStrings.Operations.Ready(ready.ToString(CultureInfo.InvariantCulture)));
            BindAssetDeck(tab, in c);
            if (btnChanged) Console.Page(tab).Relayout();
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

    private void BindHeader(in Ctx c, float incomePerMin, int live)
    {
        OpsKpiDeck kpi = headerBand.Kpis;
        if (c.Side == 0)
        {
            for (int i = 0; i < kpi.Count; i++) kpi.Set(i, "--", null, AvState.Inert);
        }
        else
        {
            int bal = Mathf.FloorToInt(c.Balance), inc = Mathf.RoundToInt(incomePerMin);
            kpi.Set(0, c.HasPool ? bal.ToString(CultureInfo.InvariantCulture) : "--", MfdStrings.Operations.P,
                !c.HasPool || bal < 10 ? AvState.Danger : bal < 20 ? AvState.Caution : AvState.Ready);
            kpi.Set(1, (inc >= 0 ? "+" : string.Empty) + inc.ToString(CultureInfo.InvariantCulture), MfdStrings.Operations.Min,
                inc > 0 ? AvState.Ready : AvState.Info);
            if (!hasOwnBase) kpi.Set(2, c.NoFob ? "BYP" : "--", c.NoFob ? "CHEAT" : null, c.NoFob ? AvState.Caution : AvState.Inert);
            else
            {
                OpsAuthority auth = c.NoFob ? OpsAuthority.Maximum : ownBase.Authority;
                int slots = OpsDoctrine.Slots(Math.Max(ownBase.BuiltLevels(levelScratch), (byte)1), auth);
                int built = ownBase.Doctrine.Built;
                kpi.Set(2, built.ToString(CultureInfo.InvariantCulture) + "/" + slots.ToString(CultureInfo.InvariantCulture),
                    ownBase.Moving ? MfdStrings.Operations.Moving : MfdStrings.Operations.Slots, ownBase.Moving ? AvState.Caution : AvState.Ready);
            }
            kpi.Set(3, live.ToString(CultureInfo.InvariantCulture), live > 0 ? MfdStrings.Operations.Running : MfdStrings.Operations.Idle,
                live > 0 ? AvState.Caution : AvState.Inert);
        }
        headerBand.Strip.Bind(in c, hasOwnBase ? ownBase : null, fobStatus);
    }

    private void BindFob(in Ctx c)
    {
        float found = EffectiveCost(c.Side, OpsDoctrine.FoundCost), move = EffectiveCost(c.Side, OpsDoctrine.RelocateCost);
        bool canFound = c.Side != 0 && c.HasPool && c.Balance >= found;
        bool btnChanged = false;
        baseRow.Armed = pick == Pick.Found || pick == Pick.Move;
        AvTip.Set(siteButton.Rect, baseRow.Armed ? "Cancel placement."
            : c.Side == 0 ? MfdStrings.Operations.JoinAFactionToFoundYourForward
            : hasOwnBase ? MfdStrings.Operations.RightClickNewGroundForTheWholeBase : MfdStrings.Operations.PlaceFobHint);
        if (c.Side == 0)
        {
            btnChanged |= SetButton(focusButton, MfdStrings.Operations.Focus, AvButtonStyle.Quiet, false);
            btnChanged |= SetButton(siteButton, MfdStrings.Operations.PlaceFob, AvButtonStyle.Quiet, false, AvIcon.MapPin);
            baseRow.Set(MfdStrings.Operations.FobStandby, MfdStrings.Operations.JoinAFactionToFoundYourForward, "--", AvState.Inert);
            baseCard.SetHighlight(null, null);
            fobSection.SetCaption(MfdStrings.Operations.Standby);
        }
        else if (!hasOwnBase)
        {
            btnChanged |= SetButton(focusButton, MfdStrings.Operations.Focus, AvButtonStyle.Quiet, false);
            bool placing = pick == Pick.Found;
            btnChanged |= placing
                ? SetButton(siteButton, MfdStrings.Operations.Cancel, AvButtonStyle.Default, true, AvIcon.X)
                : SetButton(siteButton, MfdStrings.Operations.PlaceFobFormat(Cost(found)), canFound ? AvButtonStyle.Primary : AvButtonStyle.Default, canFound, AvIcon.MapPin);
            string hint = placing ? MfdStrings.Operations.RightClickOpenLevelGroundInYourTerritory
                : c.NoFob ? "Optional (NO-FOB active) · friendly ground ≥ 2.5 km from airfields"
                : canFound ? "Friendly ground · at least 2.5 km from airfields"
                : MfdStrings.Operations.NeedPoolToFound(Cost(found), Mathf.FloorToInt(c.Balance).ToString(CultureInfo.InvariantCulture) + "P");
            baseRow.Set(MfdStrings.Operations.NoFobDeployed, hint, placing ? Cost(found) : "", canFound ? AvState.Info : AvState.Caution);
            Color heroBar = AvInk.State(canFound ? AvState.Info : AvState.Caution);
            baseCard.SetHighlight(Color.clear, heroBar);
            fobSection.SetCaption(placing ? MfdStrings.Operations.Placing : c.NoFob ? "OPTIONAL" : "");
        }
        else
        {
            OpsBaseWire b = ownBase;
            string sub = BaseStatus(b, c.GameTime, out string value, out AvState st, out string caption);
            bool canMove = !b.Moving && c.HasPool && c.Balance >= move;
            btnChanged |= SetButton(focusButton, MfdStrings.Operations.Focus, AvButtonStyle.Quiet, true);
            btnChanged |= pick == Pick.Move
                ? SetButton(siteButton, MfdStrings.Operations.Cancel, AvButtonStyle.Default, true, AvIcon.X)
                : SetButton(siteButton, MfdStrings.Operations.Move(Cost(move)), AvButtonStyle.Default, canMove, AvIcon.MapPin);
            baseRow.Set(MfdStrings.Operations.Fob(MixedTitle(ZoneShort(b.ZoneId))), pick == Pick.Move ? MfdStrings.Operations.RightClickNewGroundForTheWholeBase : sub, value, st);
            if (b.Moving || pick == Pick.Move)
            {
                Color moveBar = AvInk.State(AvState.Caution);
                baseCard.SetHighlight(Color.clear, moveBar);
            }
            else
            {
                baseCard.SetHighlight(null, null);
            }
            fobSection.SetCaption(caption);
        }

        growth.Bind(this, in c, ref btnChanged);
        truckStrip.Bind(hasOwnBase ? ownBase : null, c.GameTime);
        if (btnChanged)
        {
            if (baseRow != null && baseRow.Owner != null) baseRow.Owner.Relayout();
            Console.Page(TabFob).Relayout();
        }
    }

    private void BindAssetDeck(int tab, in Ctx c)
    {
        OpsAssetDeck deck = assetDecks[tab];
        int count = TabAssetCount[tab];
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
                deck.Bind(i, kind, title, "Standby", MfdStrings.Operations.StandbyLabel, 0f, AvState.Inert, canFocus: false);
                continue;
            }
            bool orbital = kind == WarOpsSiteKind.Satellite;
            if (!TryBestSite(kind, out WarOpsSiteView s) || !s.Alive)
            {
                if (orbital && TryLaunch(c.Side, c.GameTime, out OpsLaunchWire launch))
                {
                    ticking = true;
                    deck.Bind(i, kind, title, "Ascent", "Orbit in " + Clock(launch.End - c.GameTime),
                        Mathf.InverseLerp(launch.Start, launch.End, c.GameTime), AvState.Caution, canFocus: true);
                }
                else if (orbital && c.SpaceDenied)
                    deck.Bind(i, kind, title, "Shot down", MfdStrings.Operations.SpaceDenied, 0f, AvState.Danger, canFocus: false);
                else if (c.NoFob)
                    deck.Bind(i, kind, title, "Cheat", "Ready (NO-FOB)", 1f, AvState.Info, canFocus: false);
                else if (orbital && hasOwnBase && ownBase.Doctrine.Space > 0)
                    deck.Bind(i, kind, title, "Standby", "Awaiting launch", 0f, AvState.Info, canFocus: false);
                else
                {
                    OpsModule needed = orbital ? OpsModule.GroundStation : OpsService.AnchorOf(kind);
                    bool lost = hasOwnBase && ownBase.TryGetModule(needed, out OpsModuleWire wire) && wire.State == OpsService.ModuleLost;
                    string detail = !hasOwnBase ? MfdStrings.Operations.FoundFobFirst :
                        (lost ? "Rebuild " : "Build ") + MixedTitle(OpsDoctrine.Def(needed).Name);
                    deck.Bind(i, kind, title, lost ? "Lost" : orbital ? "Offline" : "Not built", detail, 0f,
                        lost ? AvState.Danger : AvState.Inert, canFocus: false);
                }
                continue;
            }
            if (!orbital && hasOwnBase && ownBase.TryGetModule(OpsService.AnchorOf(kind), out OpsModuleWire anchor))
            {
                if (ownBase.Moving || anchor.State == OpsService.ModuleEnRoute)
                {
                    string eta = anchor.Eta > c.GameTime ? "Truck ETA " + Clock(anchor.Eta - c.GameTime) : MfdStrings.Operations.TruckEnRoute;
                    deck.Bind(i, kind, title, ownBase.Moving ? "Moving" : "Inbound", eta, 0f, AvState.Caution, canFocus: true);
                    continue;
                }
                if (!c.NoFob && BlockedBy(ownBase, OpsDoctrine.Def((OpsModule)anchor.Module), out string blocked))
                {
                    deck.Bind(i, kind, title, "Paused", blocked, 0f, AvState.Caution, canFocus: true);
                    continue;
                }
            }

            up++;
            string siteZone = orbital ? SatelliteWhere(in c) : "L" + s.Tier + " · " + MixedTitle(ZoneShort(s.ZoneId));
            if (s.ActiveUntil > c.GameTime)
            {
                float frac = Mathf.InverseLerp(s.ActiveFrom, s.ActiveUntil, c.GameTime);
                string detail = string.IsNullOrEmpty(s.ActiveActionLabel) ? siteZone : MixedTitle(s.ActiveActionLabel);
                if (s.Stage == 1) detail += " · " + Clock(s.ActiveUntil - c.GameTime);
                deck.Bind(i, kind, title, StageChip(in s, c.GameTime), detail, frac, AvState.Caution, canFocus: true);
            }
            else if (s.CooldownUntil > c.GameTime)
            {
                float frac = Mathf.InverseLerp(Mathf.Max(s.ActiveFrom, s.ActiveUntil), s.CooldownUntil, c.GameTime);
                deck.Bind(i, kind, title, "CD " + Sec(s.CooldownUntil - c.GameTime), siteZone, frac, AvState.Info, canFocus: true);
            }
            else
            {
                float health = Mathf.Clamp01(s.Health01);
                string chip = !orbital && health < 0.995f ? Mathf.RoundToInt(100f * health) + "% HP" : "Ready";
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
        string modeLabel = canSwitch ? ModeName(in def) : id == WarOpsActionId.AsatLaunch ? "ORBIT" : "";
        string costText = Cost(MissionCost(c.Side, in def, c.NoFob));
        string statusText = isArmed ? "ARMED · RIGHT-CLICK MAP" : e.Detail;
        AvState st = isArmed ? AvState.Caution : e.State;

        card.Bind(
            id: id,
            title: MixedTitle(def.Label),
            summary: EffectSummary(in def),
            modeLabel: modeLabel,
            modeEnabled: !live && (canSwitch || (id == WarOpsActionId.AsatLaunch && c.EnemySat)),
            modeActive: def.Mode == 1,
            costText: costText,
            gauge01: e.Gauge01,
            statusText: statusText,
            state: st,
            armed: isArmed,
            cta: e.Cta,
            actionStatus: e.Status);

        return e.Cta == Cta.Aim || e.Cta == Cta.Fire;
    }

    private void BindFooter(int tab, in Ctx c)
    {
        if (armed && OpsDefinitions.TryGetAction(armedId, out OpsActionDef def))
        {
            Console.Footer.Set("AIMING " + MixedTitle(def.Label) + " · RIGHT-CLICK MAP TO FIRE · ESC CANCELS", AvState.Caution);
            return;
        }
        if (pick != Pick.None)
        {
            Console.Footer.Set(pick == Pick.Found ? MfdStrings.Operations.FooterPlaceFob : MfdStrings.Operations.FooterMoveFob, AvState.Caution);
            return;
        }
        if (c.Side == 0) { Console.Footer.Set(MfdStrings.Operations.OpsStandbyNoActiveTheater, AvState.Inert); return; }
        if (tab == TabFob) { BindFobFooter(in c); return; }
        if (c.NoFob) { Console.Footer.Set("NO-FOB CHEAT ACTIVE · Click AIM ON MAP on any mission, then right-click map", AvState.Caution); return; }
        if (!hasOwnBase) { Console.Footer.Set("Found a FOB on the FOB tab to unlock branch missions", AvState.Info); return; }
        Console.Footer.Set("Click AIM ON MAP on a mission card, then right-click the map", AvState.Ready);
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
                return new Eval(Cta.Unlock, AvState.Inert, MfdStrings.Operations.NoFob, "Requires FOB → FOB tab", 0f, TabFob, 1);

            OpsAuthority authority = ownBase.Authority;
            if (!authority.Clears(def.Family, def.MinTier))
                return new Eval(Cta.Off, AvState.Inert, MfdStrings.Operations.Auth, authority.LockReason(def.Family, def.MinTier));

            if (!hasSite)
            {
                if (satellite)
                {
                    if (!TryBestSite(WarOpsSiteKind.LaunchPad, out WarOpsSiteView pad) || !pad.Alive)
                        return new Eval(Cta.Unlock, AvState.Inert, "L" + def.MinTier, "Requires Space L" + def.MinTier + " → FOB tab", 0f, TabSpace, Math.Max(1, (int)def.MinTier));
                    if (pad.Tier < def.MinTier)
                        return new Eval(Cta.Unlock, AvState.Inert, "L" + def.MinTier, "Requires Space L" + def.MinTier + " → FOB tab", 0f, TabSpace, def.MinTier);
                    return c.SpaceDenied
                        ? new Eval(Cta.Off, AvState.Danger, MfdStrings.Operations.Denied, MfdStrings.Operations.HostileAsatDeniesSpaceForNow)
                        : new Eval(Cta.Off, AvState.Info, "ASCENT", "Waiting for satellite in orbit");
                }
                return new Eval(Cta.Unlock, AvState.Inert, "L" + def.MinTier,
                    "Requires " + BranchTitle(tab) + " L" + def.MinTier + " → FOB tab", 0f, tab, Math.Max(1, (int)def.MinTier));
            }
            if (!site.Alive)
                return new Eval(Cta.Unlock, AvState.Danger, MfdStrings.Operations.Lost,
                    "Site lost · rebuild on FOB tab", 0f, tab, Math.Max(1, (int)def.MinTier));
            int tier = !satellite ? site.Tier : TryBestSite(WarOpsSiteKind.LaunchPad, out WarOpsSiteView padSite) && padSite.Alive ? padSite.Tier : 0;
            if (tier < def.MinTier)
            {
                if (tier == 0 && site.Phase != WarOpsSiteView.PhaseReady)
                    return new Eval(Cta.Off, AvState.Caution, site.Phase == WarOpsSiteView.PhaseMoving ? "MOVING" : "INBOUND",
                        site.Phase == WarOpsSiteView.PhaseMoving ? MfdStrings.Operations.FobOnTheMove : MfdStrings.Operations.TruckStillDrivingIn);
                return new Eval(Cta.Unlock, AvState.Inert, "L" + def.MinTier,
                    "Requires " + BranchTitle(tab) + " L" + def.MinTier + " → FOB tab", 0f, tab, Math.Max(1, (int)def.MinTier));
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
                return new Eval(Cta.Off, AvState.Info, MfdStrings.Operations.Cd(Sec(site.CooldownUntil - c.GameTime)),
                    MfdStrings.Operations.CoolingDown(MixedTitle(SiteName(site.Kind))), frac);
            }
        }

        if ((satellite || def.ActionId == WarOpsActionId.TungstenRod) && c.SpaceDenied)
            return new Eval(Cta.Off, AvState.Danger, MfdStrings.Operations.Denied, MfdStrings.Operations.HostileAsatDeniesSpaceForNow);
        if (def.ActionId == WarOpsActionId.AsatLaunch && !c.EnemySat)
            return new Eval(Cta.Off, AvState.Inert, MfdStrings.Operations.NoSat, MfdStrings.Operations.NoHostileSatelliteInOrbit);

        float cost = MissionCost(c.Side, in def, c.NoFob);
        if (c.HasPool && c.Balance < cost)
            return new Eval(Cta.Off, AvState.Caution, "NEED " + Mathf.CeilToInt(cost).ToString(CultureInfo.InvariantCulture) + "P",
                "Pool " + Mathf.FloorToInt(c.Balance).ToString(CultureInfo.InvariantCulture) + " of " + Mathf.CeilToInt(cost).ToString(CultureInfo.InvariantCulture));

        if (def.ActionId == WarOpsActionId.AsatLaunch)
            return new Eval(Cta.Fire, AvState.Ready, "LAUNCH", MfdStrings.Operations.ReadyToLaunch, 1f);

        if (def.Family == WarOpsFamily.Space)
        {
            string satWhere = SatelliteWhere(in c);
            string readyDetail = def.ActionId == WarOpsActionId.TungstenRod
                ? "Aim on hostile sector · " + satWhere
                : "Aim on map · " + satWhere;
            return new Eval(Cta.Aim, AvState.Ready, "READY", readyDetail, 1f);
        }

        OpsActionDef scaled = Authority.Apply(def);
        string rangeInfo = c.NoFob ? "Global range (NO-FOB)" : Km(scaled.RangeM) + " max range";
        return new Eval(Cta.Aim, AvState.Ready, "READY", rangeInfo + " · click AIM ON MAP", 1f);
    }

    private static bool Rolls(WarOpsSiteKind kind) => kind == WarOpsSiteKind.Artillery || kind == WarOpsSiteKind.EwTruck;

    private static string StageValue(in WarOpsSiteView s, float gameTime) => s.Stage == 1 && s.Kind == WarOpsSiteKind.LaunchPad
        ? s.ActiveAction == WarOpsActionId.TungstenRod ? "FALLING" : "ASCENT" : s.Stage == 1
        ? (s.Kind == WarOpsSiteKind.SofCamp ? MfdStrings.Operations.Inbound : Rolls(s.Kind) ? MfdStrings.Operations.Rolling : MfdStrings.Operations.Tasked)
        : MfdStrings.Operations.Live(Sec(s.ActiveUntil - gameTime));

    private static string StageChip(in WarOpsSiteView s, float gameTime) => s.Stage == 1 && s.Kind == WarOpsSiteKind.LaunchPad
        ? StageValue(s, gameTime) : s.Stage == 1
        ? (s.Kind == WarOpsSiteKind.SofCamp ? MfdStrings.Operations.InboundLabel : Rolls(s.Kind) ? MfdStrings.Operations.RollingLabel : MfdStrings.Operations.TaskedLabel)
        : MfdStrings.Operations.LiveFormat(Sec(s.ActiveUntil - gameTime));

    private static string StageDetail(in WarOpsSiteView s) => s.Kind switch
    {
        WarOpsSiteKind.LaunchPad when s.ActiveAction == WarOpsActionId.TungstenRod =>
            s.Stage == 1 ? "Impact in " + Sec(s.ActiveFrom + OpsOrders.DropSeconds - WarState.GameTime) : "Impact · sector weakened",
        WarOpsSiteKind.LaunchPad => "ASAT · " + (s.Stage == 1 ? "ascending" : "space denied"),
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
        if (id == WarOpsActionId.TungstenRod)
        {
            if (FeedLinked) satId = linkedSatellite;
            else if (TryBestSite(WarOpsSiteKind.Satellite, out WarOpsSiteView sat) && sat.Alive) satId = sat.Id;
        }
        WarOpsResult res = service.RequestAction(side, id, zoneId, 0, satId, x, z, modes[(int)id]);
        AvUiSound.Play(res.Accepted ? AvUiCue.Confirm : AvUiCue.Caution);
        if (!res.Accepted && HudBus.Bound && !string.IsNullOrEmpty(res.CausalSentence))
            HudBus.Notice("support", HudTone.Caution, res.CausalSentence, null);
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

    private void FocusSatellite()
    {
        if (TryLaunch(WarState.LocalSide, WarState.GameTime, out OpsLaunchWire launch))
        {
            AvUiSound.Play(CommandOverlayState.MapProjection.Focus(launch.X, launch.Z) ? AvUiCue.Press : AvUiCue.Caution);
            return;
        }
        if (!TryBestSite(WarOpsSiteKind.Satellite, out WarOpsSiteView s) || !s.Alive) { AvUiSound.Play(AvUiCue.Caution); return; }
        Vector2 span = TheaterFrame.Resolve();
        bool over = OpsOrbit.GroundPoint(s.Side, WarState.GameTime, span.x, span.y, out float x, out float z);
        AvUiSound.Play(over && CommandOverlayState.MapProjection.Focus(x, z) ? AvUiCue.Press : AvUiCue.Caution);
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

        if (pick == Pick.Found || pick == Pick.Move)
        {
            byte order = pick == Pick.Found ? OpsService.OrderFound : OpsService.OrderRelocate;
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
        for (int f = 0; f < familyFactor.Length; f++)
            familyFactor[f] = hasOwnBase ? OpsDoctrine.CostFactor(ownBase.Doctrine, (WarOpsFamily)f) : 1f;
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
        if (OpsOrbit.GroundPoint(c.Side, c.GameTime, c.Span.x, c.Span.y, out float x, out float z))
            return MfdStrings.Operations.Over(MixedTitle(ZoneShortAt(x, z)));
        float back = 1f;
        while (back < OpsOrbit.PeriodS && !OpsOrbit.GroundPoint(c.Side, c.GameTime + back, c.Span.x, c.Span.y, out _, out _)) back += 1f;
        return MfdStrings.Operations.BelowHorizon(Clock(back));
    }

    private static bool HasAliveEnemySatellite(byte side)
    {
        IReadOnlyList<WarOpsSiteView> all = WarState.OpsSites;
        for (int i = 0; i < all.Count; i++)
            if (all[i].Alive && all[i].Side != 0 && all[i].Side != side && all[i].Kind == WarOpsSiteKind.Satellite) return true;
        return false;
    }

    private static bool HasSpaceDenial(IReadOnlyList<WarEffectView> effects, byte side, float gameTime)
    {
        if (effects == null) return false;
        for (int i = 0; i < effects.Count; i++)
        {
            WarEffectView e = effects[i];
            if (e.TargetKind == WarEffectTargetKind.Side && e.TargetId == side && string.Equals(e.Label, "asat_launch", StringComparison.Ordinal) &&
                (e.UntilGameTime <= 0f || gameTime < e.UntilGameTime)) return true;
        }
        return false;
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
    private static float DistSq(float ax, float az, float bx, float bz) { float dx = ax - bx, dz = az - bz; return dx * dx + dz * dz; }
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

    private static float EffectiveCost(byte side, float baseCost) =>
        OpsDefinitions.EffectiveCost(baseCost, side != 0 ? WarState.GetOpsCostFactor(side) : 1f);

    private OpsAuthority Authority => hasOwnBase ? ownBase.Authority : OpsAuthority.Cleared;

    private static OpsModule ModuleAt(int tab, int level) =>
        tab == TabFob ? OpsDoctrine.Core(level) : tab == TabSkill ? OpsDoctrine.SkillModule(level) : OpsDoctrine.Branch(TabFamily[tab], level);

    private float MissionCost(byte side, in OpsActionDef def, bool noFob)
    {
        OpsAuthority auth = noFob && !hasOwnBase ? OpsAuthority.Cleared : Authority;
        return EffectiveCost(side, auth.Apply(def).Cost * familyFactor[(int)def.Family & 3]);
    }

    private static string Cost(float pool) => Mathf.RoundToInt(pool).ToString(CultureInfo.InvariantCulture) + "P";

    private static string BranchTitle(int tab) => tab switch
    {
        TabSpace => "Space",
        TabCyber => "Cyber",
        TabSof => "SOF",
        TabFires => "Fires",
        _ => "FOB",
    };

    private static string FamilyName(WarOpsFamily family) => family switch
    {
        WarOpsFamily.Fires => "FIRES",
        WarOpsFamily.Space => "SPACE",
        WarOpsFamily.Cyber => "CYBER",
        _ => "SOF",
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
            if (u == "EW" || u == "SOF" || u == "FOB" || u == "OPS" || u == "ASAT" || u == "SAM" || u == "EMP" || u == "HQ" || u == "C2" || u == "GMTI" || u == "AD")
                sb.Append(u);
            else
            {
                sb.Append(char.ToUpperInvariant(word[0]));
                for (int k = 1; k < word.Length; k++) sb.Append(char.ToLowerInvariant(word[k]));
            }
        }
        return sb.ToString();
    }

    private static AvIcon BranchIcon(int tab) => tab switch
    {
        TabSpace => AvIcon.Satellite,
        TabCyber => AvIcon.Terminal,
        TabSof => AvIcon.Crosshair,
        _ => AvIcon.Rocket,
    };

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
        _ => AvIcon.Bomb,
    };

    // ---- UI Parts ----

    private sealed class OpsHeaderBand : AvPart
    {
        public readonly OpsKpiDeck Kpis;
        public readonly OpsBadgeStrip Strip;

        public OpsHeaderBand(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "OpsHeaderBand");
            Kpis = new OpsKpiDeck(Rect);
            Strip = new OpsBadgeStrip(Rect);
        }

        public override float Measure(float width) => Kpis.Measure(width) + 4f + Strip.Measure(width);

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float kh = Kpis.Measure(s.W);
            float sh = Strip.Measure(s.W);
            Kpis.Place(new AvSlot(0f, 0f, s.W, kh));
            Strip.Place(new AvSlot(0f, kh + 4f, s.W, sh));
        }

        public override void Restyle()
        {
            Kpis.Restyle();
            Strip.Restyle();
        }
    }

    private sealed class OpsBadgeStrip : AvPart
    {
        private const int BadgeCount = 6;
        private readonly Badge[] badges = new Badge[BadgeCount];
        private AvSlot lastSlot;

        private sealed class Badge
        {
            public RectTransform Rect;
            public AvFrame Frame;
            public TMP_Text Icon, Text;
            public AvState State = AvState.Inert;
            public bool Visible = true;
        }

        public OpsBadgeStrip(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "OpsBadgeStrip");
            AvIcon[] icons = { AvIcon.LockOpen, AvIcon.Star, AvIcon.Bolt, AvIcon.LayersSubtract, AvIcon.Truck, AvIcon.Shield };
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
                badges[i] = b;
            }
            badges[5].Visible = false;
            badges[5].Rect.gameObject.SetActive(false);
            Restyle();
        }

        public void Bind(in Ctx c, OpsBaseWire ownBase, OpsFobStatus fobStatus)
        {
            if (c.Side == 0)
            {
                SetBadge(0, "AUTH --", AvState.Inert, "Join a faction to view branch authorizations.");
                SetBadge(1, "MAST --", AvState.Inert, "Mastery grades 4-6 upgrade cost, cooldown, range, duration, and FOB slots.");
                SetBadge(2, "DEEP --", AvState.Inert, "Specialist (Deep): Level 3 branches cost -25% Pool.");
                SetBadge(3, "WIDE --", AvState.Inert, "Combined Arms (Wide): 3 branches = -10% CD, 4 branches = -20% CD.");
                SetBadge(4, "LOG --", AvState.Inert, "Active FOB logistics and field detachments.");
                SetBadge(5, "NO-FOB", AvState.Caution, "NO-FOB CHEAT ACTIVE.", visible: c.NoFob);
                if (lastSlot.W > 0f) Place(lastSlot);
                return;
            }

            // 0: Cleared Tiers
            OpsAuthority a = c.NoFob ? OpsAuthority.Maximum : (ownBase != null ? ownBase.Authority : OpsAuthority.Cleared);
            bool open = ReferenceEquals(a, OpsAuthority.Cleared);
            bool bypass = ReferenceEquals(a, OpsAuthority.Maximum);
            string authVal = c.NoFob ? "BYPASS" : open ? "OPEN" : bypass ? "MAX" : $"S{a.Space} C{a.Cyber} O{a.Sof}";
            AvState authSt = c.NoFob ? AvState.Caution : open || (a.Space >= 3 && a.Cyber >= 3 && a.Sof >= 3) ? AvState.Ready : AvState.Info;
            string authTip = c.NoFob
                ? "Cleared Tiers: BYPASSED by NO-FOB cheat (all Space, Cyber, SOF tiers unlocked)."
                : $"Cleared Tiers: Space L{a.Space} · Cyber L{a.Cyber} · SOF L{a.Sof}\nFires is always cleared. Grades 1-3 unlock branch tiers.";
            SetBadge(0, authVal, authSt, authTip);

            // 1: Mastery
            int mCount = Math.Max(0, a.Space - AuthorizationCatalog.ClearedGrades)
                + Math.Max(0, a.Cyber - AuthorizationCatalog.ClearedGrades)
                + Math.Max(0, a.Sof - AuthorizationCatalog.ClearedGrades);
            string mVal = "M" + mCount.ToString(CultureInfo.InvariantCulture);
            string mTip = mCount > 0
                ? $"Mastery ({a.Mastery}):\nSpace: cost {Pct(a.CostFactor(WarOpsFamily.Space))}, rng +{PctPos(a.RangeFactor(WarOpsFamily.Space))}\nCyber: cd {Pct(a.CooldownFactor(WarOpsFamily.Cyber))}, dur +{PctPos(a.DurationFactor(WarOpsFamily.Cyber))}\nSOF: cd {Pct(a.CooldownFactor(WarOpsFamily.Sof))}, +{a.ExtraSlots} FOB slots"
                : "Mastery: 0 perks active.\nAuthorization grades 4-6 reduce cost/cooldown and extend range/duration/slots.";
            SetBadge(1, mVal, mCount > 0 ? AvState.Ready : AvState.Inert, mTip);

            // 2: Deep Specialist
            OpsDoctrineState d = ownBase != null ? ownBase.Doctrine : default;
            int deepCount = 0;
            string deepList = string.Empty;
            for (int f = 0; f < 4; f++)
            {
                if (d.Level((WarOpsFamily)f) >= OpsDoctrine.MaxLevel)
                {
                    deepCount++;
                    if (deepList.Length > 0) deepList += ", ";
                    deepList += MixedTitle(FamilyName((WarOpsFamily)f));
                }
            }
            SetBadge(2, deepCount > 0 ? "DEEP " + deepCount : "DEEP 0", deepCount > 0 ? AvState.Ready : AvState.Inert,
                deepCount > 0
                    ? $"Deep Specialist (-25% Pool cost): {deepList}"
                    : "Deep Specialist: Upgrade any branch to L3 for -25% mission Pool cost.");

            // 3: Wide Combined Arms
            int branches = d.Branches;
            float cdPct = Mathf.RoundToInt((1f - OpsDoctrine.CooldownFactor(d)) * 100f);
            SetBadge(3, cdPct > 0 ? $"WIDE -{cdPct:0}%" : $"WIDE {branches}/4",
                branches >= 3 ? AvState.Ready : branches > 0 ? AvState.Info : AvState.Inert,
                $"Combined Arms ({branches}/4 branches standing): {(cdPct > 0 ? "-" + cdPct.ToString("0") + "% mission cooldown" : "Build 3 branches for -10% cooldown, 4 for -20% cooldown.")}");

            // 4: Active Logistics / Trucks
            int inbound = ownBase != null ? fobStatus.Inbound : 0;
            int outCount = 0;
            float soonest = float.MaxValue;
            if (ownBase != null)
            {
                for (int i = 0; i < ownBase.Modules.Length; i++)
                {
                    OpsModuleWire m = ownBase.Modules[i];
                    if (m.State == OpsService.ModuleOut) outCount++;
                    else if (m.State == OpsService.ModuleEnRoute && m.Eta > c.GameTime)
                        soonest = Mathf.Min(soonest, m.Eta - c.GameTime);
                }
            }
            string logVal = ownBase == null ? "0 TRK"
                : ownBase.Moving ? "MOVE"
                : inbound > 0 ? (soonest < float.MaxValue ? $"{inbound} IN {Clock(soonest)}" : $"{inbound} IN")
                : outCount > 0 ? $"{outCount} OUT"
                : "LOG OK";
            AvState logSt = ownBase == null ? AvState.Inert : (ownBase.Moving || inbound > 0 || outCount > 0) ? AvState.Caution : AvState.Ready;
            string logTip = ownBase == null
                ? "Logistics: No FOB deployed."
                : $"Logistics: {fobStatus.Standing} standing · {inbound} inbound" + (soonest < float.MaxValue ? $" (next ETA {Clock(soonest)})" : "") + $" · {outCount} out on mission.";
            SetBadge(4, logVal, logSt, logTip);

            // 5: NO-FOB Cheat Pill
            SetBadge(5, "NO-FOB", AvState.Caution,
                "NO-FOB CHEAT ACTIVE: FOB existence, branch tier, range, and authorization gates bypassed.", visible: c.NoFob);

            if (lastSlot.W > 0f) Place(lastSlot);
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
            AvText.Set(b.Text, text);
            AvTip.Set(b.Rect, tip);
            if (b.State != st)
            {
                b.State = st;
                PaintBadge(b);
            }
        }

        public override float Measure(float width) => 24f;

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
            b.Frame.SetLeftBar(2f, b.State == AvState.Inert ? AvInk.Hairline : col);
            b.Icon.color = col;
            b.Text.color = b.State == AvState.Inert ? AvInk.Dim : AvInk.Ink;
        }
    }

    private sealed class OpsKpiDeck : AvPart
    {
        private readonly TMP_Text[] headings = new TMP_Text[4], values = new TMP_Text[4], units = new TMP_Text[4];
        private readonly UnityEngine.UI.Image[] dividers = new UnityEngine.UI.Image[3];
        private readonly AvState[] states = new AvState[4];
        private float column;

        public OpsKpiDeck(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "Operations ledger");
            string[] labels = { MfdStrings.Operations.RequisitionPool, MfdStrings.Operations.RequisitionIncome,
                MfdStrings.Operations.BaseCapacity, MfdStrings.Operations.ActiveTasks };
            for (int i = 0; i < labels.Length; i++)
            {
                if (i > 0) dividers[i - 1] = AvLay.Solid(Rect, "Ledger divider", Color.clear);
                headings[i] = AvText.Make(Rect, "Key" + i, AvTextRole.Label, labels[i]);
                values[i] = AvText.Make(Rect, "Value" + i, AvTextRole.Display, "--");
                units[i] = AvText.Make(Rect, "Unit" + i, AvTextRole.ProseSmall, "", TextAlignmentOptions.MidlineRight);
                AvText.Fit(headings[i], false);
                AvText.Fit(values[i], false);
                AvText.Fit(units[i], false);
            }
            Restyle();
        }

        public int Count => values.Length;

        public void Set(int index, string value, string unit, AvState state)
        {
            AvText.Set(values[index], value);
            if (AvText.Set(units[index], unit) && column > 0f) PlaceCell(index);
            if (state == states[index]) return;
            states[index] = state;
            AvBind.Color(values[index], ValueInk(state));
        }

        private static Color ValueInk(AvState state) => state switch
        {
            AvState.Inert => AvInk.Dim,
            AvState.Caution or AvState.Danger => AvInk.State(state),
            _ => AvInk.Ink,
        };

        public override float Measure(float width) => 44f;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            column = s.W / Count;
            for (int i = 0; i < Count; i++)
            {
                if (i > 0) AvLay.Place(dividers[i - 1].rectTransform, i * column, 5f, 1f, s.H - 10f);
                PlaceCell(i);
            }
        }

        private void PlaceCell(int i)
        {
            float left = i * column + 9f, width = Mathf.Max(1f, column - 18f);
            float unitW = units[i].text.Length == 0 ? 0f : Mathf.Min(0.5f * width, AvText.Width(units[i]) + 3f);
            AvLay.Place(headings[i], left, 1f, width, 16f);
            AvLay.Place(values[i], left, 16f, Mathf.Max(1f, width - unitW - 4f), 25f);
            AvLay.Place(units[i], left + width - unitW, 20f, unitW, 18f);
        }

        public override void Restyle()
        {
            foreach (var divider in dividers) divider.color = AvInk.Hairline;
            for (int i = 0; i < Count; i++)
            {
                AvBind.Color(headings[i], AvInk.Dim);
                AvBind.Color(values[i], ValueInk(states[i]));
                AvBind.Color(units[i], AvInk.Dim);
            }
        }
    }

    private sealed class OpsMissionCard : AvPart
    {
        private readonly AvFrame frame, costPill;
        private readonly TMP_Text glyph, title, costText, summary, statusText;
        private readonly AvControl modeBtn, primaryBtn, unlockBtn;
        private readonly AvGaugeGraphic gauge;
        private AvState state = AvState.Inert;
        private bool isArmed, showMode, showUnlock, placed;
        private AvSlot lastSlot;

        public OpsMissionCard(RectTransform parent, AvIcon icon, Action onMode, Action onPrimary, Action onUnlock)
        {
            Rect = AvLay.Child(parent, "MissionCard");
            frame = AvFrame.Add(Rect, "Frame", default);
            frame.Radius = 0f;
            frame.Stroke = 0f;
            AvLay.Fill(frame.rectTransform);

            glyph = AvIcons.Make(Rect, icon, 16f, Color.white);
            title = AvText.Make(Rect, "Title", AvTextRole.Head, "", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(title, false);

            modeBtn = AvControl.Make(Rect, new AvControl.Spec("MODE", onMode, AvButtonStyle.Default));
            modeBtn.SingleLine();

            costPill = AvFrame.Add(Rect, "CostPill", default);
            costPill.Radius = 0f;
            costPill.Stroke = 0f;
            costPill.raycastTarget = false;
            costText = AvText.Make(Rect, "Cost", AvTextRole.DataStrong, "", TextAlignmentOptions.Center);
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

            statusText = AvText.Make(Rect, "Status", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineLeft);
            statusText.raycastTarget = false;
            AvText.Fit(statusText, false);

            primaryBtn = AvControl.Make(Rect, new AvControl.Spec("AIM ON MAP", onPrimary, AvButtonStyle.Primary, AvIcon.Target));
            primaryBtn.SingleLine();

            unlockBtn = AvControl.Make(Rect, new AvControl.Spec("Requires L1 → FOB", onUnlock, AvButtonStyle.Quiet, AvIcon.ArrowRight, iconRight: true));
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
            float gauge01,
            string statusText,
            AvState state,
            bool armed,
            Cta cta,
            string actionStatus)
        {
            AvIcons.Set(glyph, ActionIcon(id), 16f);
            bool changed = AvText.Set(this.title, title);
            changed |= AvText.Set(this.summary, summary);
            AvText.Set(this.costText, costText);
            AvText.Set(this.statusText, statusText);
            gauge.Value = Mathf.Clamp01(gauge01);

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
                AvTip.Set(modeBtn.Rect, id == WarOpsActionId.AsatLaunch ? "Locate hostile satellite on map." : "Switch mission mode.");
            }

            bool unlock = cta == Cta.Unlock;
            if (showUnlock != unlock)
            {
                showUnlock = unlock;
                unlockBtn.gameObject.SetActive(unlock);
                primaryBtn.gameObject.SetActive(!unlock);
                changed = true;
            }
            if (unlock)
            {
                if (!string.Equals(unlockBtn.Label, statusText, StringComparison.Ordinal))
                {
                    unlockBtn.Label = statusText;
                    changed = true;
                }
                unlockBtn.Interactable = true;
                AvTip.Set(unlockBtn.Rect, "Switch to FOB tab to build or rebuild this module.");
            }
            else
            {
                string btnLabel = armed ? "CANCEL" : cta == Cta.Fire ? "LAUNCH" : cta == Cta.Aim ? "AIM ON MAP" : actionStatus;
                AvButtonStyle btnStyle = armed ? AvButtonStyle.Quiet : cta == Cta.Fire || cta == Cta.Aim ? AvButtonStyle.Primary : AvButtonStyle.Quiet;
                AvIcon btnIcon = armed ? AvIcon.X : cta == Cta.Fire ? ActionIcon(id) : cta == Cta.Aim ? AvIcon.Target : (actionStatus.StartsWith("CD ", StringComparison.Ordinal) ? AvIcon.Clock : AvIcon.Lock);
                changed |= SetButton(primaryBtn, btnLabel, btnStyle, armed || cta == Cta.Fire || cta == Cta.Aim, btnIcon);
                AvTip.Set(primaryBtn.Rect, armed ? "Cancel targeting (Esc)." : statusText);
            }

            AvTip.Set(Rect, summary);

            if (state != this.state || armed != isArmed)
            {
                this.state = state;
                isArmed = armed;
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
            float sumW = Mathf.Max(40f, width - 26f);
            float sumH = AvText.Height(summary, sumW);
            return 34f + sumH + 34f;
        }

        public override void Place(AvSlot s)
        {
            base.Place(s);
            lastSlot = s;
            placed = true;

            float pad = 10f;
            float costW = Mathf.Clamp(AvText.Width(costText) + 14f, 40f, 64f);
            float modeW = showMode ? Mathf.Clamp(modeBtn.PreferredWidth + 8f, 54f, 84f) : 0f;
            float rightCluster = costW + (showMode ? modeW + 6f : 0f);

            AvLay.Place(glyph.rectTransform, pad + 2f, 10f, 16f, 16f);
            AvLay.Place(title.rectTransform, pad + 24f, 6f, Mathf.Max(20f, s.W - (pad + 24f) - rightCluster - pad - 6f), 24f);

            float rx = s.W - pad;
            AvLay.Place(costPill.rectTransform, rx - costW, 8f, costW, 20f);
            AvLay.Place(costText.rectTransform, rx - costW + 2f, 8f, costW - 4f, 20f);
            if (showMode)
                AvLay.Place(modeBtn.Rect, rx - costW - 6f - modeW, 6f, modeW, 24f);

            float sumW = Mathf.Max(40f, s.W - 2f * pad - 6f);
            float sumH = AvText.Height(summary, sumW);
            AvLay.Place(summary.rectTransform, pad + 4f, 32f, sumW, sumH);

            float botY = s.H - 30f;
            if (showUnlock)
            {
                AvLay.Place(unlockBtn.Rect, pad + 4f, botY, s.W - 2f * pad - 4f, 24f);
                AvLay.Place((RectTransform)gauge.transform, 0f, 0f, 0f, 0f);
                gauge.gameObject.SetActive(false);
                statusText.gameObject.SetActive(false);
            }
            else
            {
                gauge.gameObject.SetActive(true);
                statusText.gameObject.SetActive(true);
                float btnW = Mathf.Clamp(Mathf.Max(94f, primaryBtn.PreferredWidth + 10f), 84f, 128f);
                float leftW = Mathf.Max(40f, s.W - 2f * pad - btnW - 10f);
                AvLay.Place(statusText.rectTransform, pad + 4f, botY - 1f, leftW, 15f);
                AvLay.Place((RectTransform)gauge.transform, pad + 4f, botY + 17f, leftW, 5f);
                AvLay.Place(primaryBtn.Rect, s.W - pad - btnW, botY - 1f, btnW, 25f);
            }
        }

        public override void Restyle() => Paint();

        private void Paint()
        {
            Color stCol = state == AvState.Inert ? AvInk.Dim : AvInk.State(state);
            Color fill = isArmed
                ? AvStyleHost.FuiColor("surface-raised", AvTheme.SurfaceRaised)
                : AvStyleHost.FuiColor("surface", AvTheme.Surface);
            Color edge = isArmed ? AvInk.Select.WithAlpha(0.55f) : Color.clear;
            frame.Stroke = edge.a > 0f ? 1f : 0f;
            frame.Paint(fill, edge);
            frame.SetLeftBar(3f, isArmed ? AvInk.Select : stCol);

            glyph.color = isArmed ? AvInk.Select : stCol;
            title.color = AvStyleHost.FuiInk("row-name", AvTheme.TextPrimary);
            summary.color = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
            statusText.color = isArmed ? AvInk.Select : stCol;

            Color pillBg = state == AvState.Inert ? AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground) : stCol.WithAlpha(0.14f);
            costPill.Paint(pillBg, Color.clear);
            costText.color = stCol;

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
            AvTip.Set(a.FocusBtn.Rect, canFocus ? "Locate on the map." : siteText);
            a.Bar.Value = Mathf.Clamp01(fill01);
            a.FocusBtn.Interactable = canFocus;
            if (a.State != st) a.State = st;
            PaintSlot(a);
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
                float btnW = 68f;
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
            Color stColor = a.State == AvState.Inert ? AvInk.Dim : AvInk.State(a.State);
            a.Frame.Paint(AvInk.Surface, Color.clear);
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
        private bool hover, armed, dense, placed;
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

        public bool Dense
        {
            get => dense;
            set { if (dense == value) return; dense = value; LayoutChanged(); }
        }

        private float MinRowH => dense ? 30f : 36f;

        public bool Armed { get => armed; set { if (armed == value) return; armed = value; Restyle(); } }

        public void Set(string n, string s, string badge, AvState st = AvState.Info)
        {
            string nextN = n ?? "", nextS = s ?? "", nextB = badge ?? "";
            bool nameChanged = name.text != nextN;
            bool subChanged = sub.text != nextS;
            bool badgeChanged = pillText.text != nextB;

            if (nameChanged) name.text = nextN;
            if (subChanged) sub.text = nextS;
            if (badgeChanged)
            {
                pillText.text = nextB;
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
            visibleControls > 0 && width - LeftPad - PadX - (rightW > 0f ? rightW + 10f : 0f) < 120f;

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
            int look = (armed ? 2 : 0) | (hover ? 4 : 0) | ((int)state << 3);
            string curPill = pillText.text;
            if (look == styledLook && styledGen == AvStyleHost.FuiGeneration && styledTrailing == trailing.Count && styledPill == curPill) return;
            styledLook = look; styledGen = AvStyleHost.FuiGeneration; styledTrailing = trailing.Count; styledPill = curPill;

            string st = armed ? "armed" : hover ? "hover" : null;
            AvStyle r = AvStyleHost.FuiStyle("row", state, st);
            Color fill = armed
                ? AvStyleHost.FuiColor("surface-raised", AvTheme.SurfaceRaised)
                : hover
                    ? AvStyleHost.FuiColor("surface", AvTheme.Surface)
                    : r.Background.HasValue ? AvStyleHost.Resolve(r.Background, Color.clear) : Color.clear;
            frame.Stroke = 0f;
            frame.Paint(fill, Color.clear);
            if (bottomRule != null) bottomRule.color = AvStyleHost.FuiColor("hairline", AvTheme.Hairline).WithAlpha(.5f);
            if (rail != null)
            {
                rail.color = armed
                    ? AvInk.Select
                    : state == AvState.Caution || state == AvState.Danger
                        ? AvStyleHost.Resolve(r.Rail, AvInk.State(state))
                        : Color.clear;
            }
            if (icon != null && hasIcon)
                icon.color = armed ? AvInk.Select : state == AvState.Inert ? AvInk.Dim : AvInk.State(state);
            name.color = AvStyleHost.FuiInk("row-name", AvTheme.TextPrimary);
            sub.color = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);

            Color pillInk = state == AvState.Inert ? AvInk.Dim : AvInk.State(state);
            Color pillBg = state == AvState.Inert ? AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground) : pillInk.WithAlpha(0.14f);
            pill.Paint(pillBg, Color.clear);
            pillText.color = pillInk;
            for (int i = 0; i < trailing.Count; i++) trailing[i].Restyle();
        }
    }
}
