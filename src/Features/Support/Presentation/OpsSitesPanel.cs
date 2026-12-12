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
/// OPS command console. Each family shares the selected sector, with separate controls for orbit,
/// mission orders and base growth. The selection alone never spends Pool.
/// </summary>
internal sealed partial class OpsSitesPanel : MfdPage
{
    internal const int TabFob = 0, TabSpace = 1, TabCyber = 2, TabSof = 3, TabFires = 4, TabCount = 5;
    // The sixth row of the FOB growth board covers wing perks.
    private const int ActionsPerTab = 4, Levels = 3, TabSkill = TabCount, RowGroups = TabCount + 1;
    private static int ActionCount(int tab) => tab == TabSpace ? 4 : 3;

    /// <summary>The branch each tab runs; meaningless for the FOB tab.</summary>
    internal static readonly WarOpsFamily[] TabFamily = { default, WarOpsFamily.Space, WarOpsFamily.Cyber, WarOpsFamily.Sof, WarOpsFamily.Fires };

    /// <summary>The ground site a family tab works from, for ranges and the map.</summary>
    internal static readonly WarOpsSiteKind[] TabGround =
        { default, WarOpsSiteKind.LaunchPad, WarOpsSiteKind.EwTruck, WarOpsSiteKind.SofCamp, WarOpsSiteKind.Artillery };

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
    internal static bool HasTarget { get; private set; }
    internal static float TargetX { get; private set; }
    internal static float TargetZ { get; private set; }
    internal static float ArmedRangeM { get; private set; }
    internal static WarOpsSiteKind ArmedSite { get; private set; }
    internal static int FocusRevision { get; private set; }

    private enum Cta : byte { Off, Fire, Aim }
    private enum Pick : byte { None, Target, Found, Move }

    private readonly struct Eval
    {
        public readonly Cta Cta;
        public readonly AvState State;
        public readonly string Status, Detail;
        public Eval(Cta cta, AvState state, string status, string detail) { Cta = cta; State = state; Status = status; Detail = detail; }
    }

    private readonly struct Ctx
    {
        public readonly byte Side;
        public readonly bool HasPool, HasTarget, SpaceDenied, EnemySat;
        public readonly float Balance, GameTime;
        public readonly WarZoneView Target;
        public readonly Vector2 Span;
        public Ctx(byte side, bool hasPool, float balance, bool hasTarget, in WarZoneView target, bool spaceDenied, bool enemySat, float gameTime, Vector2 span)
        {
            Side = side; HasPool = hasPool; Balance = balance; HasTarget = hasTarget; Target = target;
            SpaceDenied = spaceDenied; EnemySat = enemySat; GameTime = gameTime; Span = span;
        }
    }

    private readonly ConfigEntry<bool> enabled;
    private readonly List<WarOpsSiteView> sideSites = new List<WarOpsSiteView>(8);
    private readonly List<WarZoneView> targetZones = new List<WarZoneView>(24);
    private readonly List<RaycastResult> raycastScratch = new List<RaycastResult>(16);
    private readonly TargetZoneComparer zoneComparer = new TargetZoneComparer();

    private OpsKpiDeck kpiRow;
    private AvCard baseCard;
    private readonly AvCard[] targetCards = new AvCard[TabCount];
    private readonly AvCard[] actionCards = new AvCard[TabCount];
    private OpsBadgeRow baseRow, specialistRow, combinedRow;
    private AvControl focusButton, siteButton;
    private AvSection fobSection, doctrineSection, pathSection, authSection;
    private GrowthBoard growth;
    private OpsBadgeRow authRow, masteryRow;
    private readonly OpsBadgeRow[] targetRows = new OpsBadgeRow[TabCount];
    private readonly AvControl[] targetPicks = new AvControl[TabCount];
    private readonly OpsAssetDeck[] assetDecks = new OpsAssetDeck[TabCount];
    private readonly AvSection[] assetSections = new AvSection[TabCount];
    private readonly AvSection[] moduleSections = new AvSection[TabCount];
    private readonly OpsBadgeRow[,] moduleRows = new OpsBadgeRow[RowGroups, Levels];
    private readonly AvControl[,] buildButtons = new AvControl[RowGroups, Levels];
    private readonly AvControl[,] packButtons = new AvControl[RowGroups, Levels];
    private readonly AvSection[] actionSections = new AvSection[TabCount];
    private readonly OpsBadgeRow[,] actionRows = new OpsBadgeRow[TabCount, ActionsPerTab];
    private readonly AvControl[,] actionButtons = new AvControl[TabCount, ActionsPerTab];
    private readonly Cta[,] actionCta = new Cta[TabCount, ActionsPerTab];
    private readonly byte[] levelScratch = new byte[OpsDoctrine.BranchCount];
    private readonly float[] familyFactor = { 1f, 1f, 1f, 1f };

    private OpsBaseWire ownBase;
    private bool hasOwnBase;
    private OpsFobStatus fobStatus;
    private readonly List<OpsFobModule> fobModules = new List<OpsFobModule>(10);
    private Pick pick;
    private int selectedZoneId, lastOpsRev = -1, lastWarRev = -1, lastPoolBal = int.MinValue, lastPage = -1, lastZoneId = -1;
    private byte lastSide;
    private Pick lastPick;
    private bool armed, wasVisible, rightPickDown, lastArmed, ticking;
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
        DisarmMapPicker();
        kpiRow = null;
        baseCard = null;
        Array.Clear(targetCards, 0, targetCards.Length);
        Array.Clear(actionCards, 0, actionCards.Length);
        baseRow = specialistRow = combinedRow = null;
        focusButton = siteButton = null;
        fobSection = doctrineSection = pathSection = authSection = null;
        authRow = masteryRow = null;
        Array.Clear(targetRows, 0, targetRows.Length);
        Array.Clear(targetPicks, 0, targetPicks.Length);
        Array.Clear(assetDecks, 0, assetDecks.Length);
        Array.Clear(assetSections, 0, assetSections.Length);
        Array.Clear(moduleSections, 0, moduleSections.Length);
        Array.Clear(moduleRows, 0, moduleRows.Length);
        Array.Clear(buildButtons, 0, buildButtons.Length);
        Array.Clear(packButtons, 0, packButtons.Length);
        Array.Clear(actionSections, 0, actionSections.Length);
        Array.Clear(actionRows, 0, actionRows.Length);
        Array.Clear(actionButtons, 0, actionButtons.Length);
        Array.Clear(modeButtons, 0, modeButtons.Length);
        Array.Clear(modes, 0, modes.Length);
        confirmAction = null;
        Array.Clear(actionCta, 0, actionCta.Length);
        sideSites.Clear(); targetZones.Clear();
        ownBase = null; hasOwnBase = false; fobStatus = default; fobModules.Clear(); pick = lastPick = Pick.None;
        selectedZoneId = 0; armed = wasVisible = rightPickDown = ticking = false;
        armedId = lastArmedId = default; lastOpsRev = lastWarRev = lastPage = lastZoneId = -1;
        lastSide = 0; lastPoolBal = int.MinValue; lastArmed = false; nextPeriodicRefresh = 0f;
        cachedPointerData = null; cachedEventSystem = null;
        SetMapFocus(-1, false, 0f, 0f, 0f, default);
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
        console.SetTabTip(TabFob, "Manage your forward base, slots and upgrades.");
        console.SetTabTip(TabSpace, "Review the satellite feed and space branch.");
        console.SetTabTip(TabCyber, "Review the network and cyber branch.");
        console.SetTabTip(TabSof, "Review the special operations branch.");
        console.SetTabTip(TabFires, "Review the artillery branch.");
        kpiRow = new OpsKpiDeck(console.Root);
        console.HeaderBand(kpiRow);

        ComposeFob(console);
        for (int t = TabSpace; t < TabCount; t++)
        {
            int tab = t;
            AvFlow page = console.Page(t);
            AvCard targetCard = targetCards[t] = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, null, brackets: false));
            AvFlow tf = targetCard.Flow;
            OpsBadgeRow target = tf.Add(new OpsBadgeRow(tf.Content, FocusSelectedZone, showRail: true, showBottomRule: false, leadingIcon: AvIcon.Target));
            AvTip.Set(target.Rect, "Locate the selected zone on the map.");
            target.AddTrailing(new AvControl.Spec(string.Empty, () => CycleTargetZone(-1), AvButtonStyle.Quiet, AvIcon.ChevronLeft));
            target.AddTrailing(new AvControl.Spec(string.Empty, () => CycleTargetZone(1), AvButtonStyle.Quiet, AvIcon.ChevronRight));
            targetPicks[t] = target.AddTrailing(new AvControl.Spec(MfdStrings.Operations.Map, ToggleTargetPick, AvButtonStyle.Default, AvIcon.MapPin));
            AvTip.Set(targetPicks[t].Rect, "Choose a zone by right-clicking the map. Esc cancels.");
            targetRows[t] = target;
            if (tab == TabSpace) ComposeFeed(page);

            actionSections[t] = page.Section(TabIcon(t), MfdStrings.Operations.Actions, MfdStrings.Operations.Standby);
            AvCard actionCard = actionCards[t] = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, null, brackets: false));
            AvFlow af = actionCard.Flow;
            for (int a = 0; a < ActionCount(t); a++)
            {
                int slot = a;
                AvIcon actIcon = ActionIcon(TabActions[t, a]);
                actionRows[t, a] = af.Add(new OpsBadgeRow(af.Content, showRail: true, showBottomRule: a < ActionCount(t) - 1, leadingIcon: actIcon));
                modeButtons[t, a] = actionRows[t, a].AddTrailing(new AvControl.Spec("MODE", () => ChangeMode(tab, slot), AvButtonStyle.Default, AvIcon.Refresh));
                modeButtons[t, a].SingleLine();
                actionButtons[t, a] = actionRows[t, a].AddTrailing(new AvControl.Spec(MfdStrings.Operations.Task, () => OnActionButton(tab, slot), AvButtonStyle.Primary, actIcon));
                actionButtons[t, a].SingleLine();
            }

            assetSections[t] = page.Section(TabIcon(t), MfdStrings.Operations.Assets, MfdStrings.Operations.Value00Up);
            assetDecks[t] = page.Add(new OpsAssetDeck(page.Content, TabAssetCount[t], kind => FocusSiteKind(kind)));

            moduleSections[t] = page.Section(BranchIcon(t), BranchHeading(t), MfdStrings.Operations.Standby);
            AddModuleRows(page, t);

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

        authSection = page.Section(AvIcon.LockOpen, MfdStrings.Operations.Authorizations, "--");
        authRow = page.Add(new OpsBadgeRow(page.Content, leadingIcon: AvIcon.ShieldLock));
        masteryRow = page.Add(new OpsBadgeRow(page.Content, leadingIcon: AvIcon.Star));

        doctrineSection = page.Section(AvIcon.Shield, MfdStrings.Operations.SynergyLogistics, "--");
        specialistRow = page.Add(new OpsBadgeRow(page.Content, leadingIcon: AvIcon.Star));
        combinedRow = page.Add(new OpsBadgeRow(page.Content, leadingIcon: AvIcon.LayersSubtract));
    }

    private void AddModuleRows(AvFlow page, int tab)
    {
        for (int l = 0; l < Levels; l++)
        {
            int level = l + 1;
            moduleRows[tab, l] = page.Add(new OpsBadgeRow(page.Content, leadingIcon: BranchIcon(tab)) { Dense = true });
            buildButtons[tab, l] = moduleRows[tab, l].AddTrailing(new AvControl.Spec(MfdStrings.Operations.Build, () => OnBuild(tab, level), AvButtonStyle.Primary, AvIcon.Truck));
            buildButtons[tab, l].SingleLine();
            packButtons[tab, l] = moduleRows[tab, l].AddTrailing(new AvControl.Spec(MfdStrings.Operations.Pack, () => OnPack(tab, level), AvButtonStyle.Quiet));
            packButtons[tab, l].SingleLine();
        }
    }

    protected override void Tick()
    {
        if (!Visible)
        {
            if (wasVisible) { wasVisible = false; CloseFeed(); CancelArmedAndPick(playSound: false); SetMapFocus(-1, false, 0f, 0f, 0f, default); }
            return;
        }
        bool justShown = !wasVisible;
        wasVisible = true;
        if (confirmAction.HasValue && (Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(1)))
        {
            CancelArmedAndPick(true);
            Refresh();
        }
        TickMapInteractions();
        if (Console != null && Console.CurrentPage == TabSpace) TickFeed();

        bool warUp = WarState.Available;
        byte side = warUp ? WarState.LocalSide : (byte)0;
        int poolBal = warUp && side != 0 && WarState.TryGetPool(side, out WarPoolView pool) ? Mathf.FloorToInt(pool.Balance) : int.MinValue;
        bool dirty = WarState.OpsRevision != lastOpsRev || (warUp ? WarState.Revision : -1) != lastWarRev || side != lastSide ||
                     poolBal != lastPoolBal || (Console != null ? Console.CurrentPage : -1) != lastPage || selectedZoneId != lastZoneId ||
                     armed != lastArmed || armedId != lastArmedId || pick != lastPick ||
                     (ticking && Time.unscaledTime >= nextPeriodicRefresh);
        if (dirty || justShown) Refresh();
        if (justShown && Console != null)
        {
            int curTab = Console.CurrentPage;
            if (baseRow != null && baseRow.Owner != null) baseRow.Owner.Relayout();
            if (curTab > 0 && curTab < TabCount && actionRows[curTab, 0] != null && actionRows[curTab, 0].Owner != null)
                actionRows[curTab, 0].Owner.Relayout();
            Console.Relayout();
            Console.Page(curTab).Relayout();
        }
    }

    public override void Refresh()
    {
        if (Console == null || kpiRow == null) return;
        nextPeriodicRefresh = Time.unscaledTime + 0.5f;
        bool warUp = WarState.Available;
        byte side = warUp ? WarState.LocalSide : (byte)0;
        WarPoolView pool = default;
        bool hasPool = warUp && side != 0 && WarState.TryGetPool(side, out pool);
        int tab = Mathf.Clamp(Console.CurrentPage, 0, TabCount - 1);
        if (side != lastSide) { CancelArmedAndPick(false); CloseFeed(); }

        lastOpsRev = WarState.OpsRevision; lastWarRev = warUp ? WarState.Revision : -1; lastSide = side;
        lastPoolBal = hasPool ? Mathf.FloorToInt(pool.Balance) : int.MinValue; lastPage = Console.CurrentPage;
        lastArmed = armed; lastArmedId = armedId; lastPick = pick;

        WarSnapshotView snap = warUp ? WarState.Snapshot : WarSnapshotView.Empty;
        float gameTime = WarState.GameTime;
        CollectSideSites(side);
        ResolveTargetZones(in snap, side, tab);
        lastZoneId = selectedZoneId;
        bool hasTarget = TryGetSelectedZone(out WarZoneView target);

        var c = new Ctx(side, hasPool, hasPool ? pool.Balance : 0f, hasTarget, in target,
            side != 0 && HasSpaceDenial(snap.Effects, side, gameTime), side != 0 && HasAliveEnemySatellite(side), gameTime, TheaterFrame.Resolve());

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
        BindKpis(in c, hasPool ? pool.IncomePerMin : 0f, live);
        if (tab == TabFob) BindFob(in c);
        else
        {
            targetCards[tab].SetHighlight(Color.clear, pick == Pick.Target ? AvInk.Select : null);
            actionCards[tab].SetHighlight(Color.clear, armed ? AvInk.Select : null);
            BindTarget(tab, in c);
            if (tab == TabSpace) BindFeed(in c);
            BindAssetDeck(tab, in c);
            bool btnChanged = false;
            int ready = 0;
            for (int a = 0; a < ActionCount(tab); a++) if (BindAction(tab, a, in c, ref btnChanged)) ready++;
            actionSections[tab].SetCaption(side == 0 ? MfdStrings.Operations.Standby : !hasOwnBase ? "FOB required" :
                MfdStrings.Operations.Ready(ready.ToString(CultureInfo.InvariantCulture)));

            int up = 0;
            for (int l = 1; l <= Levels; l++) if (BindModule(tab, l, in c, ref btnChanged)) up++;
            moduleSections[tab].SetCaption(side == 0 ? MfdStrings.Operations.Standby : !hasOwnBase ? string.Empty : MfdStrings.Operations.LOf(up.ToString(CultureInfo.InvariantCulture), Levels.ToString(CultureInfo.InvariantCulture)));
            if (btnChanged)
            {
                if (actionRows[tab, 0] != null && actionRows[tab, 0].Owner != null) actionRows[tab, 0].Owner.Relayout();
                Console.Page(tab).Relayout();
            }
        }
        BindFooter(tab, in c);

        float armedRange = 0f;
        WarOpsSiteKind armedSite = default;
        if (tab != TabFob && armed && OpsDefinitions.TryGetAction(armedId, out OpsActionDef armedDef) && armedDef.Family != WarOpsFamily.Space)
        {
            armedRange = Authority.Apply(armedDef).RangeM;
            armedSite = armedDef.RequiredSite;
        }
        SetMapFocus(Visible ? tab : -1, hasTarget && tab != TabFob, target.X, target.Z, armedRange, armedSite);
    }

    private void OnPageChanged(int page)
    {
        CloseFeed();
        CancelArmedAndPick(playSound: false);
        Refresh();
    }

    // ---- binding ----

    private void BindKpis(in Ctx c, float incomePerMin, int live)
    {
        if (c.Side == 0)
        {
            for (int i = 0; i < kpiRow.Count; i++) kpiRow.Set(i, "--", null, AvState.Inert);
            return;
        }
        int bal = Mathf.FloorToInt(c.Balance), inc = Mathf.RoundToInt(incomePerMin);
        kpiRow.Set(0, c.HasPool ? bal.ToString(CultureInfo.InvariantCulture) : "--", MfdStrings.Operations.P,
            !c.HasPool || bal < 10 ? AvState.Danger : bal < 20 ? AvState.Caution : AvState.Ready);
        kpiRow.Set(1, (inc >= 0 ? "+" : string.Empty) + inc.ToString(CultureInfo.InvariantCulture), MfdStrings.Operations.Min,
            inc > 0 ? AvState.Ready : AvState.Info);
        if (!hasOwnBase) kpiRow.Set(2, "--", null, AvState.Inert);
        else
        {
            int slots = OpsDoctrine.Slots(Math.Max(ownBase.BuiltLevels(levelScratch), (byte)1), ownBase.Authority), built = ownBase.Doctrine.Built;
            kpiRow.Set(2, built.ToString(CultureInfo.InvariantCulture) + "/" + slots.ToString(CultureInfo.InvariantCulture),
                ownBase.Moving ? MfdStrings.Operations.Moving : MfdStrings.Operations.Slots, ownBase.Moving ? AvState.Caution : AvState.Ready);
        }
        kpiRow.Set(3, live.ToString(CultureInfo.InvariantCulture), live > 0 ? MfdStrings.Operations.Running : MfdStrings.Operations.Idle,
            live > 0 ? AvState.Caution : AvState.Inert);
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
                : canFound ? "Friendly ground · at least 2.5 km from airfields"
                : MfdStrings.Operations.NeedPoolToFound(Cost(found), Mathf.FloorToInt(c.Balance).ToString(CultureInfo.InvariantCulture) + "P");
            baseRow.Set(MfdStrings.Operations.NoFobDeployed, hint, placing ? Cost(found) : "", canFound ? AvState.Info : AvState.Caution);
            Color heroBar = AvInk.State(canFound ? AvState.Info : AvState.Caution);
            baseCard.SetHighlight(Color.clear, heroBar);
            fobSection.SetCaption(placing ? MfdStrings.Operations.Placing : "");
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
        BindAuthorizations(in c);

        OpsDoctrineState d = hasOwnBase ? ownBase.Doctrine : default;
        string deep = string.Empty;
        for (int f = 0; f < 4; f++) if (d.Level((WarOpsFamily)f) >= OpsDoctrine.MaxLevel) deep += (deep.Length > 0 ? " + " : string.Empty) + MixedTitle(FamilyName((WarOpsFamily)f));
        specialistRow.Set(MfdStrings.Operations.SpecialistDeep, deep.Length > 0 ? MfdStrings.Operations.MissionsCost25LessPool(deep) : MfdStrings.Operations.Lv3Branch25Cost,
            deep.Length > 0 ? "-25%" : "--", deep.Length > 0 ? AvState.Ready : AvState.Inert);
        int branches = d.Branches;
        float cd = OpsDoctrine.CooldownFactor(d);
        combinedRow.Set(MfdStrings.Operations.CombinedArmsWide, branches >= 3 ? "All missions cycle " + Mathf.RoundToInt((1f - cd) * 100f).ToString(CultureInfo.InvariantCulture) + "% faster" : MfdStrings.Operations.Value34Branches1020Cd,
            branches.ToString(CultureInfo.InvariantCulture) + "/4", branches >= 3 ? AvState.Ready : branches > 0 ? AvState.Info : AvState.Inert);
        doctrineSection.SetCaption(deep.Length > 0 && branches >= 3 ? MfdStrings.Operations.DeepWide : deep.Length > 0 ? MfdStrings.Operations.Deep : branches >= 3 ? MfdStrings.Operations.Wide : hasOwnBase ? MfdStrings.Operations.Growing : "--");
        if (btnChanged)
        {
            if (baseRow != null && baseRow.Owner != null) baseRow.Owner.Relayout();
            Console.Page(TabFob).Relayout();
        }
    }

    private bool BindModule(int tab, int level, in Ctx c, ref bool btnChanged, GrowthBoard board = null)
    {
        OpsModule module = ModuleAt(tab, level);
        ref readonly OpsModuleDef d = ref OpsDoctrine.Def(module);
        OpsBadgeRow row = board != null ? board.Detail : moduleRows[tab, level - 1];
        AvControl build = board != null ? board.Build : buildButtons[tab, level - 1];
        AvControl pack = board != null ? board.Pack : packButtons[tab, level - 1];
        string title = d.IsCore ? MixedTitle(d.Name) : MixedTitle(d.Name) + " · L" + d.Level.ToString(CultureInfo.InvariantCulture);
        // A skill building's line is the perks it grants, so they read before the truck is ordered.
        string role = ModuleRole(in d);
        AvTip.Set(row.Rect, role);
        AvTip.Set(pack.Rect, "Pack the highest tier to free a slot.");
        AvTip.Set(build.Rect, !hasOwnBase ? MfdStrings.Operations.PlaceFobHint : role);
        if (board != null) title = OpsPaths.Name(d.Path) + " · " + title;
        if (c.Side == 0 || !hasOwnBase)
        {
            // The FOB has its own site selector. Give each other page a single shortcut on its first upgrade.
            row.ShowControls(board == null && level == 1 && c.Side != 0 ? 1 : 0);
            btnChanged |= SetButton(pack, MfdStrings.Operations.Pack, AvButtonStyle.Quiet, false);
            bool canFound = c.Side != 0 && c.HasPool && c.Balance >= EffectiveCost(c.Side, OpsDoctrine.FoundCost);
            btnChanged |= SetButton(build, pick == Pick.Found ? MfdStrings.Operations.Cancel : "SITE", AvButtonStyle.Default, canFound || pick == Pick.Found, pick == Pick.Found ? AvIcon.X : AvIcon.MapPin);
            row.Set(title, board != null || d.IsSkill ? role : "", Cost(EffectiveCost(c.Side, d.Cost)), AvState.Inert);
            return false;
        }
        OpsBaseWire b = ownBase;
        if (b.TryGetModule(module, out OpsModuleWire m))
        {
            bool top = !d.IsCore && (d.Level == OpsDoctrine.MaxLevel || !b.TryGetModule(OpsDoctrine.BranchModule(d.Branch, d.Level + 1), out _));
            row.ShowControls(top ? 2 : 1);
            btnChanged |= SetButton(pack, MfdStrings.Operations.Pack, AvButtonStyle.Quiet, top && m.State != OpsService.ModuleOut && !b.Moving);
            switch (m.State)
            {
                case OpsService.ModuleStanding:
                    btnChanged |= SetButton(build, MfdStrings.Operations.Focus, AvButtonStyle.Quiet, true, AvIcon.Focus2);
                    if (BlockedBy(b, in d, out string missing))
                    {
                        row.Set(title, missing, "WAIT", AvState.Caution);
                        return false;
                    }
                    row.Set(title, role, MfdStrings.Operations.Up, AvState.Ready);
                    return true;
                case OpsService.ModuleOut:
                    btnChanged |= SetButton(build, "TRACK", AvButtonStyle.Default, true, AvIcon.Focus2);
                    row.Set(title, MfdStrings.Operations.TruckOutOnAMission, MfdStrings.Operations.Out, AvState.Caution);
                    return true;
                case OpsService.ModuleEnRoute:
                    btnChanged |= SetButton(build, "TRACK", AvButtonStyle.Default, true, AvIcon.Focus2);
                    row.Set(title, b.Moving ? MfdStrings.Operations.MovingWithTheFob : MfdStrings.Operations.TruckDrivingInFromTheRear, m.Eta > c.GameTime ? Clock(m.Eta - c.GameTime) : MfdStrings.Operations.Road, AvState.Caution);
                    return false;
            }
            float rebuild = EffectiveCost(c.Side, d.Cost * OpsDoctrine.RebuildFactor);
            bool canRebuild = !b.Moving && c.HasPool && c.Balance >= rebuild;
            btnChanged |= SetButton(build, MfdStrings.Operations.Rebuild(Cost(rebuild)), canRebuild ? AvButtonStyle.Primary : AvButtonStyle.Quiet, canRebuild, AvIcon.Refresh);
            row.Set(title, MfdStrings.Operations.TruckLostRebuildForHalf, MfdStrings.Operations.Lost, AvState.Danger);
            return false;
        }
        byte core = b.BuiltLevels(levelScratch);
        bool can = OpsDoctrine.CanBuild(core, levelScratch, module, b.Authority, out string why);
        if (can && b.Moving) { can = false; why = "FOB on the move"; }
        float cost = EffectiveCost(c.Side, d.Cost);
        bool afford = c.HasPool && c.Balance >= cost;
        row.ShowControls(1);
        btnChanged |= SetButton(pack, MfdStrings.Operations.Pack, AvButtonStyle.Quiet, false);
        btnChanged |= SetButton(build, MfdStrings.Operations.Build, can && afford ? AvButtonStyle.Primary : AvButtonStyle.Quiet, can && afford, can ? AvIcon.Truck : AvIcon.Lock);
        string blocked = !can ? why : !afford ? "Need " + Cost(Mathf.Ceil(cost - c.Balance)) + " more" : "";
        AvTip.Set(build.Rect, string.IsNullOrEmpty(blocked) ? role : blocked);
        if (!string.IsNullOrEmpty(blocked)) role = d.IsSkill ? role + "\n" + blocked : blocked;
        row.Set(title, role, Cost(cost), can ? (afford ? AvState.Info : AvState.Caution) : AvState.Inert);
        return false;
    }

    /// <summary>The local pilot's authorizations as their base sees them: the tiers they clear and the mastery they hold.</summary>
    private void BindAuthorizations(in Ctx c)
    {
        AvTip.Set(authRow.Rect, "Space, Cyber and SOF grades determine the maximum tier for each branch.");
        AvTip.Set(masteryRow.Rect, "Grades 4-6 upgrade your missions.");
        if (c.Side == 0 || !hasOwnBase)
        {
            authRow.Set("Cleared tiers", "", "--", AvState.Inert);
            masteryRow.Set("Mastery", "", "--", AvState.Inert);
            authSection.SetCaption(c.Side == 0 ? MfdStrings.Operations.Standby : MfdStrings.Operations.NoFob);
            return;
        }
        OpsAuthority a = ownBase.Authority;
        bool open = ReferenceEquals(a, OpsAuthority.Cleared), bypass = ReferenceEquals(a, OpsAuthority.Maximum);
        bool full = a.Space >= AuthorizationCatalog.ClearedGrades && a.Cyber >= AuthorizationCatalog.ClearedGrades && a.Sof >= AuthorizationCatalog.ClearedGrades;
        authRow.Set("Cleared tiers", open ? "No authorizations are needed here" : a.Summary,
            open ? "OPEN" : bypass ? "BYPASS" : full ? "FULL" : "EARNED", open || full ? AvState.Ready : AvState.Info);
        int held = Math.Max(0, a.Space - AuthorizationCatalog.ClearedGrades) + Math.Max(0, a.Cyber - AuthorizationCatalog.ClearedGrades) +
            Math.Max(0, a.Sof - AuthorizationCatalog.ClearedGrades);
        masteryRow.Set("Mastery", held > 0 ? a.Mastery : "None yet: grades 4-6 upgrade your missions",
            held > 0 ? held.ToString(CultureInfo.InvariantCulture) : "--", held > 0 ? AvState.Ready : AvState.Inert);
        authSection.SetCaption(open ? "OPEN" : bypass ? "BYPASS" : "EARNED");
    }

    private void BindTarget(int tab, in Ctx c)
    {
        OpsBadgeRow row = targetRows[tab];
        bool picking = pick == Pick.Target;
        row.Armed = picking;
        if (SetButton(targetPicks[tab], picking ? MfdStrings.Operations.Cancel : MfdStrings.Operations.Map,
            AvButtonStyle.Default, true, picking ? AvIcon.X : AvIcon.MapPin))
            row.Owner?.Relayout();
        if (c.Side == 0 || !c.HasTarget)
        {
            row.Set(c.Side == 0 ? MfdStrings.Operations.OpsStandby : MfdStrings.Operations.NoTarget, c.Side == 0 ? MfdStrings.Operations.TheaterWarNotRunning : MfdStrings.Operations.NoZonesInThisTheater, null, AvState.Inert);
            return;
        }
        string owner = c.Target.CandidateOwner != 0 ? "contested" : c.Target.Owner == c.Side ? "friendly" : "hostile";
        string sub = picking ? MfdStrings.Operations.RightClickAZoneOnTheMap : "Target · " + owner;
        WarOpsSiteKind ground = TabGround[tab];
        if (!picking && tab != TabSpace && TryBestSite(ground, out WarOpsSiteView s) && s.Alive)
            sub += " · " + Km(Dist(s.X, s.Z, c.Target.X, c.Target.Z)) + " from " + MixedTitle(SiteName(ground));
        row.Set(MixedTitle(ZoneTitle(in c.Target)), sub, null,
            picking || c.Target.CandidateOwner != 0 ? AvState.Caution : c.Target.Owner != c.Side ? AvState.Danger : AvState.Info);
    }

    private void BindAssetDeck(int tab, in Ctx c)
    {
        OpsAssetDeck deck = assetDecks[tab];
        int count = TabAssetCount[tab];
        int up = 0;
        for (int i = 0; i < count; i++)
        {
            WarOpsSiteKind kind = TabAssets[tab, i];
            // The network site comes online one tier before its Data Center upgrade.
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
                if (BlockedBy(ownBase, OpsDoctrine.Def((OpsModule)anchor.Module), out string blocked))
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

    private bool BindAction(int tab, int slot, in Ctx c, ref bool btnChanged)
    {
        WarOpsActionId id = TabActions[tab, slot];
        OpsBadgeRow row = actionRows[tab, slot];
        AvControl btn = actionButtons[tab, slot];
        if (!OpsDefinitions.TryGetAction(id, out OpsActionDef def))
        {
            row.SetShown(false);
            actionCta[tab, slot] = Cta.Off;
            return false;
        }
        bool live = TryBestSite(def.RequiredSite, out WarOpsSiteView site) && site.ActiveUntil > c.GameTime && site.ActiveAction == id;
        def = OpsOrders.Configure(def, live ? site.Mode : modes[(int)id]);
        Eval e = Evaluate(in def, in c);
        actionCta[tab, slot] = e.Cta;
        bool isArmed = armed && armedId == id;
        if (confirmAction == id && (e.Cta != Cta.Fire || confirmZone != selectedZoneId || confirmUntil < Time.unscaledTime))
            confirmAction = null;
        bool pending = confirmAction == id;
        row.Armed = isArmed || pending;
        AvControl mode = modeButtons[tab, slot];
        bool canSwitch = OpsOrders.Valid(id, 1);
        btnChanged |= SetButton(mode, pending ? "CANCEL" : canSwitch ? ModeName(def) : "ORBIT",
            pending ? AvButtonStyle.Quiet : def.Mode == 1 ? AvButtonStyle.Primary : AvButtonStyle.Default,
            !live && (canSwitch || c.EnemySat || pending),
            pending ? AvIcon.X : canSwitch ? AvIcon.Refresh : AvIcon.Focus2);

        if (isArmed) btnChanged |= SetButton(btn, MfdStrings.Operations.Cancel, AvButtonStyle.Quiet, true, AvIcon.X);
        else if (pending)
        {
            float left = confirmReady - Time.unscaledTime;
            btnChanged |= SetButton(btn, left > 0 ? Sec(left) : id == WarOpsActionId.TungstenRod ? "RELEASE" : "LAUNCH",
                AvButtonStyle.Danger, left <= 0, left > 0 ? AvIcon.Clock : ActionIcon(id));
        }
        else if (e.Cta == Cta.Fire) btnChanged |= SetButton(btn, OrderVerb(id), AvButtonStyle.Primary, true, ActionIcon(id));
        else if (e.Cta == Cta.Aim) btnChanged |= SetButton(btn, MfdStrings.Operations.Aim, AvButtonStyle.Default, true, AvIcon.Target);
        else btnChanged |= SetButton(btn, e.Status == MfdStrings.Operations.NoFob ? string.Empty : e.Status, AvButtonStyle.Quiet, false,
            e.Status.StartsWith("CD ", StringComparison.Ordinal) ? AvIcon.Clock : AvIcon.Lock);

        string status = pending ? "Armed · " + e.Detail : isArmed ? MfdStrings.Operations.AimingRightClickAZoneOrCancel : e.Detail;
        string description = def.EffectNote + " · " + Sec(Authority.Apply(def).DurationS);
        AvTip.Set(row.Rect, description);
        AvTip.Set(btn.Rect, status);
        AvTip.Set(mode.Rect, pending ? "Cancel this order." : canSwitch ? description : "Locate the satellite.");
        string details = live || pending || isArmed || hasOwnBase && e.Cta != Cta.Fire ? status : description;
        row.Set(MixedTitle(def.Label), details, Cost(MissionCost(c.Side, in def)), pending ? AvState.Caution : e.State);
        return e.Cta == Cta.Fire;
    }

    private void BindFooter(int tab, in Ctx c)
    {
        if (confirmAction.HasValue)
        {
            Console.Footer.Set((confirmAction == WarOpsActionId.TungstenRod ? "Release over " + ZoneShort(confirmZone) : "Confirm ASAT launch") +
                " · " + Sec(confirmUntil - Time.unscaledTime) + " · Esc cancels", AvState.Caution);
            return;
        }
        if (armed && OpsDefinitions.TryGetAction(armedId, out OpsActionDef def))
        {
            Eval e = Evaluate(in def, in c);
            string why = e.Cta == Cta.Fire ? MfdStrings.Operations.RightClickAZoneOnTheMap : e.Detail + MfdStrings.Operations.RightClickAnotherZone;
            Console.Footer.Set(MfdStrings.Operations.AimEscCancels(MixedTitle(def.Label), why), AvState.Caution);
            return;
        }
        if (pick != Pick.None)
        {
            Console.Footer.Set(pick == Pick.Target ? MfdStrings.Operations.PickTargetRightClickAZoneOnTheMap
                : pick == Pick.Found ? MfdStrings.Operations.FooterPlaceFob : MfdStrings.Operations.FooterMoveFob, AvState.Caution);
            return;
        }
        if (c.Side == 0) { Console.Footer.Set(MfdStrings.Operations.OpsStandbyNoActiveTheater, AvState.Inert); return; }
        if (tab == TabFob)
        {
            BindFobFooter(in c);
            return;
        }
        if (!hasOwnBase) { Console.Footer.Set(string.Empty, AvState.Inert); return; }
        Console.Footer.Set(c.HasTarget ? MfdStrings.Operations.Target(MixedTitle(ZoneTitle(in c.Target))) : MfdStrings.Operations.NoTargetZoneSelected, c.HasTarget ? AvState.Ready : AvState.Caution);
    }

    // ---- evaluation: mirrors OpsService.ExecuteActionServer and the family handlers ----

    private Eval Evaluate(in OpsActionDef stock, in Ctx c)
    {
        if (c.Side == 0) return new Eval(Cta.Off, AvState.Inert, MfdStrings.Operations.Standby, MfdStrings.Operations.JoinASideToUseOps);
        if (!hasOwnBase) return new Eval(Cta.Off, AvState.Inert, MfdStrings.Operations.NoFob, MfdStrings.Operations.FoundYourFobFirst);
        // The owner's authorizations clear the tier and set the mission's reach; the cost below is read off the stock mission.
        OpsAuthority authority = ownBase.Authority;
        if (!authority.Clears(stock.Family, stock.MinTier))
            return new Eval(Cta.Off, AvState.Inert, MfdStrings.Operations.Auth, authority.LockReason(stock.Family, stock.MinTier));
        OpsActionDef def = authority.Apply(stock);
        string unlock = MixedTitle(OpsDoctrine.Def(OpsDoctrine.UnlockOf(def)).Name);
        string lockTag = "L" + Math.Max(1, (int)def.MinTier).ToString(CultureInfo.InvariantCulture);
        bool satellite = def.RequiredSite == WarOpsSiteKind.Satellite;
        if (!TryBestSite(def.RequiredSite, out WarOpsSiteView site))
            return satellite
                ? new Eval(Cta.Off, AvState.Danger, MfdStrings.Operations.Down, c.SpaceDenied ? MfdStrings.Operations.SatelliteShotDownSpaceDenied : MfdStrings.Operations.NoSatelliteInOrbit)
                : new Eval(Cta.Off, AvState.Inert, lockTag, MfdStrings.Operations.BuildThe(MixedTitle(OpsDoctrine.Def(OpsService.AnchorOf(def.RequiredSite)).Name)));
        if (!site.Alive)
            return new Eval(Cta.Off, AvState.Danger, MfdStrings.Operations.Lost, MfdStrings.Operations.LostRebuildIt(MixedTitle(OpsDoctrine.Def(OpsService.AnchorOf(def.RequiredSite)).Name)));
        if (satellite && c.SpaceDenied) return new Eval(Cta.Off, AvState.Danger, MfdStrings.Operations.Denied, MfdStrings.Operations.HostileAsatDeniesSpaceForNow);
        int tier = !satellite ? site.Tier : TryBestSite(WarOpsSiteKind.LaunchPad, out WarOpsSiteView pad) && pad.Alive ? pad.Tier : 0;
        if (tier < def.MinTier)
            return new Eval(Cta.Off, AvState.Inert, lockTag, tier > 0 ? MfdStrings.Operations.Needs(unlock)
                : satellite ? MfdStrings.Operations.UplinkOfflineBuildGroundStation : site.Phase == WarOpsSiteView.PhaseMoving ? MfdStrings.Operations.FobOnTheMove : MfdStrings.Operations.TruckStillDrivingIn);

        if (site.ActiveUntil > c.GameTime)
        {
            bool mine = string.Equals(site.ActiveActionLabel, def.Label, StringComparison.Ordinal);
            return mine
                ? new Eval(Cta.Off, AvState.Caution, StageValue(in site, c.GameTime), StageDetail(in site))
                : new Eval(Cta.Off, AvState.Inert, MfdStrings.Operations.Busy, MfdStrings.Operations.BusyWith(MixedTitle(SiteName(site.Kind)), MixedTitle(site.ActiveActionLabel)));
        }
        if (site.CooldownUntil > c.GameTime)
            return new Eval(Cta.Off, AvState.Info, MfdStrings.Operations.Cd(Sec(site.CooldownUntil - c.GameTime)), MfdStrings.Operations.CoolingDown(MixedTitle(SiteName(site.Kind))));
        if (def.ActionId == WarOpsActionId.AsatLaunch && !c.EnemySat)
            return new Eval(Cta.Off, AvState.Inert, MfdStrings.Operations.NoSat, MfdStrings.Operations.NoHostileSatelliteInOrbit);

        float cost = MissionCost(c.Side, in stock);
        if (c.HasPool && c.Balance < cost)
            return new Eval(Cta.Off, AvState.Caution, "NEED " + Mathf.CeilToInt(cost).ToString(CultureInfo.InvariantCulture) + "P",
                "Pool " + Mathf.FloorToInt(c.Balance).ToString(CultureInfo.InvariantCulture) + " of " + Mathf.CeilToInt(cost).ToString(CultureInfo.InvariantCulture));
        if (def.ActionId == WarOpsActionId.AsatLaunch) return new Eval(Cta.Fire, AvState.Ready, MfdStrings.Operations.ReadyUpper, MfdStrings.Operations.ReadyToLaunch);
        if (!c.HasTarget) return new Eval(Cta.Aim, AvState.Caution, MfdStrings.Operations.Aim, MfdStrings.Operations.PickATargetZone);

        if (def.ActionId == WarOpsActionId.TungstenRod) return EvaluateDrop(def, c);
        if (satellite)
        {
            float wait = OpsOrbit.SecondsUntilOverhead(c.Side, c.GameTime, c.Span.x, c.Span.y, c.Target.X, c.Target.Z, OpsOrbit.TaskHorizonS);
            return wait < 0f
                ? new Eval(Cta.Aim, AvState.Caution, MfdStrings.Operations.Aim, MfdStrings.Operations.NoPassOverThisTargetSoon)
                : new Eval(Cta.Fire, AvState.Ready, MfdStrings.Operations.ReadyUpper, wait <= 0f ? MfdStrings.Operations.SatelliteOverheadNow : MfdStrings.Operations.NextPassIn(Clock(wait)));
        }
        float d = Dist(site.X, site.Z, c.Target.X, c.Target.Z);
        if (def.ActionId == WarOpsActionId.CommsBlackout && def.Mode == 1 && d <= def.RangeM)
            return OpsOrders.TryRelay(WarState.Snapshot, c.Side, c.Target, out WarZoneView relay)
                ? new Eval(Cta.Fire, AvState.Ready, "READY", "Relay to " + MixedTitle(ZoneTitle(relay)))
                : new Eval(Cta.Aim, AvState.Caution, "AIM", "No hostile relay connected");
        return d <= def.RangeM
            ? new Eval(Cta.Fire, AvState.Ready, MfdStrings.Operations.ReadyUpper, MfdStrings.Operations.InRange(MixedTitle(ZoneTitle(in c.Target)), Km(d)))
            : new Eval(Cta.Aim, AvState.Caution, MfdStrings.Operations.Aim, MfdStrings.Operations.OutOfRange(Km(d), Km(def.RangeM)));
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
        if (armed && armedId == id) { CancelArmedAndPick(playSound: true); Refresh(); return; }
        switch (actionCta[tab, slot])
        {
            case Cta.Fire:
                if ((id == WarOpsActionId.TungstenRod || id == WarOpsActionId.AsatLaunch) && !ConfirmLaunch(id)) return;
                if (id == WarOpsActionId.AsatLaunch)
                {
                    if (TryBestSite(WarOpsSiteKind.LaunchPad, out WarOpsSiteView pad) && pad.Alive) Execute(id, pad.ZoneId, pad.X, pad.Z);
                }
                else if (TryGetSelectedZone(out WarZoneView zone)) Execute(id, zone.Id, zone.X, zone.Z);
                break;
            case Cta.Aim:
                Arm(id);
                break;
            default:
                AvUiSound.Play(AvUiCue.Caution);
                break;
        }
    }

    private void Arm(WarOpsActionId id)
    {
        if (!WarState.Available || WarState.LocalSide == 0) return;
        CancelArmedAndPick(false);
        string label = OpsDefinitions.TryGetAction(id, out OpsActionDef def) ? def.Label : MfdStrings.Operations.OpsUpper;
        if (!ArmMapPicker(MfdStrings.Operations.PromptAim(label))) return;
        armed = true; armedId = id; pick = Pick.None;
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

    private void Execute(WarOpsActionId id, int zoneId, float x, float z)
    {
        byte side = WarState.LocalSide;
        if (!WarState.Available || side == 0) { AvUiSound.Play(AvUiCue.Caution); return; }
        OpsService service = OpsService.Active;
        if (service == null) { AvUiSound.Play(AvUiCue.Caution); return; }
        int linked = id == WarOpsActionId.TungstenRod && FeedLinked ? linkedSatellite : 0;
        WarOpsResult res = service.RequestAction(side, id, zoneId, 0, linked, x, z, modes[(int)id]);
        AvUiSound.Play(res.Accepted ? AvUiCue.Confirm : AvUiCue.Caution);
        if (!res.Accepted && HudBus.Bound && !string.IsNullOrEmpty(res.CausalSentence))
            HudBus.Notice("support", HudTone.Caution, res.CausalSentence, null);
        if (res.Accepted) CancelArmedAndPick(playSound: false);
        lastOpsRev = -1;
        Refresh();
    }

    private void FireArmedAt(in WarZoneView zone)
    {
        selectedZoneId = zone.Id;
        Refresh();
        int tab = Mathf.Clamp(Console != null ? Console.CurrentPage : 0, 0, TabCount - 1);
        bool valid = false;
        for (int a = 0; a < ActionCount(tab); a++)
            if (TabActions[tab, a] == armedId && actionCta[tab, a] == Cta.Fire) valid = true;
        if (valid) CancelArmedAndPick(false);
        AvUiSound.Play(valid ? AvUiCue.Confirm : AvUiCue.Caution);
        Refresh();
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

    private void FocusSelectedZone()
    {
        if (TryGetSelectedZone(out WarZoneView z)) { CommandOverlayState.MapProjection.Focus(z.X, z.Z); AvUiSound.Play(AvUiCue.Press); }
        else AvUiSound.Play(AvUiCue.Caution);
    }

    private void CycleTargetZone(int delta)
    {
        if (targetZones.Count <= 1) return;
        int cur = 0;
        for (int i = 0; i < targetZones.Count; i++) if (targetZones[i].Id == selectedZoneId) { cur = i; break; }
        CancelArmedAndPick(false);
        selectedZoneId = targetZones[(cur + delta + targetZones.Count) % targetZones.Count].Id;
        AvUiSound.Play(AvUiCue.Press);
        Refresh();
    }

    private void ToggleTargetPick()
    {
        if (pick == Pick.Target) CancelArmedAndPick(playSound: true);
        else
        {
            CancelArmedAndPick(playSound: false);
            if (ArmMapPicker(MfdStrings.Operations.PromptTarget))
            {
                pick = Pick.Target;
                AvUiSound.Play(AvUiCue.Engage);
            }
        }
        Refresh();
    }

    private void CancelArmedAndPick(bool playSound)
    {
        bool wasAny = armed || pick != Pick.None || confirmAction.HasValue;
        confirmAction = null;
        armed = rightPickDown = false;
        pick = Pick.None;
        armedId = default;
        DisarmMapPicker();
        if (playSound && wasAny) AvUiSound.Play(AvUiCue.Release);
    }

    private void TickMapInteractions()
    {
        if (!armed && pick == Pick.None) { rightPickDown = false; return; }
        if (MapTool.CancelPressed() || !MapPicker.IsOwner(MapPicker.Support)) { CancelArmedAndPick(playSound: true); Refresh(); return; }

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
        if (!TryFindNearestZone(worldPos.x, worldPos.z, out WarZoneView clicked)) return;
        if (armed) { FireArmedAt(in clicked); return; }
        selectedZoneId = clicked.Id;
        pick = Pick.None;
        DisarmMapPicker();
        AvUiSound.Play(AvUiCue.Confirm);
        Refresh();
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

    /// <summary>The sites the local player calls OPS through: their own FOB's, and their side's satellite.</summary>
    private void CollectSideSites(byte side)
    {
        sideSites.Clear();
        OpsService svc = OpsService.Active;
        hasOwnBase = side != 0 && svc != null && svc.TryGetOwnBase(out ownBase);
        if (!hasOwnBase) ownBase = null;
        fobStatus = hasOwnBase ? ownBase.Status(fobModules) : default;
        for (int f = 0; f < familyFactor.Length; f++) familyFactor[f] = hasOwnBase ? OpsDoctrine.CostFactor(ownBase.Doctrine, (WarOpsFamily)f) : 1f;
        if (side == 0) return;
        IReadOnlyList<WarOpsSiteView> all = WarState.OpsSites;
        for (int i = 0; i < all.Count; i++)
        {
            WarOpsSiteView s = all[i];
            if (s.Side != side) continue;
            if (s.Kind == WarOpsSiteKind.Satellite ? s.Alive : hasOwnBase && Array.IndexOf(ownBase.SiteIds, s.Id) >= 0) sideSites.Add(s);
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

    private void ResolveTargetZones(in WarSnapshotView snap, byte side, int tab)
    {
        targetZones.Clear();
        IReadOnlyList<WarZoneView> zones = snap.Zones;
        if (zones == null || zones.Count == 0) { selectedZoneId = 0; return; }
        for (int i = 0; i < zones.Count; i++) targetZones.Add(zones[i]);

        zoneComparer.Side = side;
        zoneComparer.HasRef = false;
        if (TryBestSite(TabGround[tab], out WarOpsSiteView s) && s.Alive)
        {
            zoneComparer.HasRef = true;
            zoneComparer.RefX = s.X;
            zoneComparer.RefZ = s.Z;
        }
        else if (hasOwnBase)
        {
            zoneComparer.HasRef = true;
            zoneComparer.RefX = ownBase.X;
            zoneComparer.RefZ = ownBase.Z;
        }
        targetZones.Sort(zoneComparer);

        for (int i = 0; i < targetZones.Count; i++) if (targetZones[i].Id == selectedZoneId) return;
        selectedZoneId = targetZones[0].Id;
    }

    private bool TryGetSelectedZone(out WarZoneView zone)
    {
        for (int i = 0; i < targetZones.Count; i++)
            if (targetZones[i].Id == selectedZoneId) { zone = targetZones[i]; return true; }
        zone = default;
        return false;
    }

    private bool TryFindNearestZone(float wx, float wz, out WarZoneView zone)
    {
        zone = default;
        float bestD2 = float.MaxValue;
        for (int i = 0; i < targetZones.Count; i++)
        {
            float d2 = DistSq(wx, wz, targetZones[i].X, targetZones[i].Z);
            if (d2 < bestD2) { bestD2 = d2; zone = targetZones[i]; }
        }
        return bestD2 < float.MaxValue;
    }

    private string SatelliteWhere(in Ctx c)
    {
        if (OpsOrbit.GroundPoint(c.Side, c.GameTime, c.Span.x, c.Span.y, out float x, out float z)) return MfdStrings.Operations.Over(MixedTitle(ZoneShortAt(x, z)));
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

    private static void SetMapFocus(int tab, bool hasTarget, float x, float z, float armedRange, WarOpsSiteKind armedSite)
    {
        if (tab == ActiveTab && hasTarget == HasTarget && x == TargetX && z == TargetZ && armedRange == ArmedRangeM && armedSite == ArmedSite) return;
        if (tab != ActiveTab) SupportMapMode.ShowTab(tab >= 0, tab > TabFob && tab < TabCount ? TabFamily[tab] : (WarOpsFamily?)null);
        ActiveTab = tab; HasTarget = hasTarget; TargetX = x; TargetZ = z; ArmedRangeM = armedRange; ArmedSite = armedSite;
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
    private static float Dist(float ax, float az, float bx, float bz) => Mathf.Sqrt(DistSq(ax, az, bx, bz));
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

    /// <summary>A branch tab's module section: the path it belongs to and the line it runs ("OPS path · SPACE").</summary>
    private static string BranchHeading(int tab)
    {
        ref readonly OpsModuleDef d = ref OpsDoctrine.Def(OpsDoctrine.Branch(TabFamily[tab], 1));
        return MfdStrings.Operations.PathLine(OpsPaths.Name(d.Path), OpsPaths.Name(d.Subpath));
    }

    private float MissionCost(byte side, in OpsActionDef def) => EffectiveCost(side, Authority.Apply(def).Cost * familyFactor[(int)def.Family & 3]);

    private static string Cost(float pool) => Mathf.RoundToInt(pool).ToString(CultureInfo.InvariantCulture) + "P";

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

    private static int TargetPriority(in WarZoneView z, byte side) =>
        side == 0 || z.CandidateOwner != 0 ? 0 : (z.Owner != side ? 1 : 2);

    private sealed class TargetZoneComparer : IComparer<WarZoneView>
    {
        public byte Side;
        public bool HasRef;
        public float RefX, RefZ;

        public int Compare(WarZoneView a, WarZoneView b)
        {
            int cmp = TargetPriority(in a, Side).CompareTo(TargetPriority(in b, Side));
            if (cmp != 0) return cmp;
            if (HasRef)
            {
                cmp = DistSq(a.X, a.Z, RefX, RefZ).CompareTo(DistSq(b.X, b.Z, RefX, RefZ));
                if (cmp != 0) return cmp;
            }
            return a.Id.CompareTo(b.Id);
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
            foreach (AssetSlot slot in slots) if (slot.Site.gameObject.activeSelf) return 76f;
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

    // Row with crisp pill/tabular tag badge and balanced trailing button spacing so 30P/40P and AUTO 30P + MAP never clip.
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
            float bw = ButtonsWidth();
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
