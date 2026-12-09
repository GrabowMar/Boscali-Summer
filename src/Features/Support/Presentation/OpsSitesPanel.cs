using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx.Configuration;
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
/// OPS page. The FOB tab founds, moves and grows the player's one forward operating base along its core track;
/// each family tab builds that branch's three modules and fires the three missions they unlock, through the
/// player's own base. Every status comes from the replicated base and site state and the same rules the host
/// applies, so READY here means the host will accept it. The selected tab also picks the OPS map layer.
/// </summary>
internal sealed class OpsSitesPanel : MfdPage
{
    internal const int TabFob = 0, TabSpace = 1, TabCyber = 2, TabSof = 3, TabFires = 4, TabCount = 5;
    private const int ActionsPerTab = 3, Levels = 3;
    private const float ClickDragThresholdPx = 6f;

    /// <summary>The branch each tab runs; meaningless for the FOB tab.</summary>
    internal static readonly WarOpsFamily[] TabFamily = { default, WarOpsFamily.Space, WarOpsFamily.Cyber, WarOpsFamily.Sof, WarOpsFamily.Fires };

    /// <summary>The ground site a family tab works from, for ranges and the map.</summary>
    internal static readonly WarOpsSiteKind[] TabGround =
        { default, WarOpsSiteKind.LaunchPad, WarOpsSiteKind.EwTruck, WarOpsSiteKind.SofCamp, WarOpsSiteKind.Artillery };

    // Action i is unlocked by the branch's level-(i+1) module, shown on the row above it.
    private static readonly WarOpsActionId[,] TabActions =
    {
        { default, default, default },
        { WarOpsActionId.ReconPass, WarOpsActionId.MoverTracking, WarOpsActionId.AsatLaunch },
        { WarOpsActionId.JamRadar, WarOpsActionId.CommsBlackout, WarOpsActionId.AdNetDown },
        { WarOpsActionId.WatchPost, WarOpsActionId.Lase, WarOpsActionId.Sabotage },
        { WarOpsActionId.Barrage, WarOpsActionId.SmokeEmp, WarOpsActionId.PrecisionStrike },
    };

    private static readonly string[] TabOrders =
    {
        "One FOB each. Its core track sets the module slots (3/5/7); every branch module unlocks one mission. " +
            "Go deep: a level-3 branch's missions cost 25% less. Go wide: 3 or 4 branches turn every mission round faster.",
        "The ground station links the satellite, the tracking array adds GMTI and the launch complex stands the ASAT rail.",
        "The EW truck drives out of the FOB to jam and shows itself while it does. The network cell cuts C2; the data center takes down air-defence nets.",
        "The team hide runs watch posts. The air cell's landing zone flies teams in to lase; the strike cell's teams sabotage.",
        "The battery drives out of the FOB, fires real rounds, gives itself away and comes home. Fire direction adds smoke/EMP; the precision cell guided rounds.",
    };

    private const string ModuleHelp = "Each module is a stock truck that drives in from the rear and unpacks on its plot. " +
        "BUILD orders it; a lost one rebuilds for half. PACK drives the branch's top module away and frees its slot.";

    /// <summary>Tab on the visible OPS page, -1 while it is hidden. Read by <see cref="OpsMapLayer"/>.</summary>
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

    private AvStatRow kpiRow;
    private AvRow baseRow, specialistRow, combinedRow, satelliteRow;
    private AvKeyValueRow fobMetaRow, logisticsRow;
    private AvControl focusButton, siteButton, satelliteButton;
    private AvSection coreSection, doctrineSection;
    private readonly AvRow[] targetRows = new AvRow[TabCount];
    private readonly AvNote[] targetHints = new AvNote[TabCount];
    private readonly AvSection[] moduleSections = new AvSection[TabCount];
    // Rows [tab, level-1]; the FOB tab's are the core track.
    private readonly AvRow[,] moduleRows = new AvRow[TabCount, Levels];
    private readonly AvControl[,] buildButtons = new AvControl[TabCount, Levels];
    private readonly AvControl[,] packButtons = new AvControl[TabCount, Levels];
    private readonly AvSection[] actionSections = new AvSection[TabCount];
    private readonly AvRow[,] actionRows = new AvRow[TabCount, ActionsPerTab];
    private readonly AvControl[,] actionButtons = new AvControl[TabCount, ActionsPerTab];
    private readonly Cta[,] actionCta = new Cta[TabCount, ActionsPerTab];
    private readonly byte[] levelScratch = new byte[4];
    private readonly float[] familyFactor = { 1f, 1f, 1f, 1f };

    private OpsBaseWire ownBase;
    private bool hasOwnBase;
    private Pick pick;
    private int selectedZoneId, lastOpsRev = -1, lastWarRev = -1, lastPoolBal = int.MinValue, lastPage = -1, lastZoneId = -1;
    private byte lastSide;
    private Pick lastPick;
    private bool armed, wasVisible, leftPickDown, rightPickDown, lastArmed, ticking;
    private WarOpsActionId armedId, lastArmedId;
    private Vector2 leftPickPos, rightPickPos;
    private float nextPeriodicRefresh;
    private PointerEventData cachedPointerData;
    private EventSystem cachedEventSystem;

    public OpsSitesPanel(ConfigEntry<bool> enabled)
        : base(MfdSlots.Ops, "OPS", "BoscaliOperations.Screen", true, MfdMount.Claim,
            (AvIcon.Flag, "FOB"), (AvIcon.Satellite, "SPACE"), (AvIcon.Radar2, "CYBER"), (AvIcon.Crosshair, "SOF"), (AvIcon.Bomb, "FIRES"))
    {
        Rail = new MfdRailInfo("OPS", AvIcon.CallDown, MfdRailGroup.War, 2);
        this.enabled = enabled ?? throw new ArgumentNullException(nameof(enabled));
    }

    protected override float RefreshInterval => 0f;
    public override bool Enabled => enabled.Value && MissionProfile.AllowsModule("support");

    protected override void Clear()
    {
        if (Console != null) Console.PageChanged -= OnPageChanged;
        DisarmMapPicker();
        kpiRow = null;
        baseRow = specialistRow = combinedRow = satelliteRow = null;
        fobMetaRow = logisticsRow = null;
        focusButton = siteButton = satelliteButton = null;
        coreSection = doctrineSection = null;
        Array.Clear(targetRows, 0, targetRows.Length);
        Array.Clear(targetHints, 0, targetHints.Length);
        Array.Clear(moduleSections, 0, moduleSections.Length);
        Array.Clear(moduleRows, 0, moduleRows.Length);
        Array.Clear(buildButtons, 0, buildButtons.Length);
        Array.Clear(packButtons, 0, packButtons.Length);
        Array.Clear(actionSections, 0, actionSections.Length);
        Array.Clear(actionRows, 0, actionRows.Length);
        Array.Clear(actionButtons, 0, actionButtons.Length);
        Array.Clear(actionCta, 0, actionCta.Length);
        sideSites.Clear(); targetZones.Clear();
        ownBase = null; hasOwnBase = false; pick = lastPick = Pick.None;
        selectedZoneId = 0; armed = wasVisible = leftPickDown = rightPickDown = ticking = false;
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
        kpiRow = new AvStatRow(console.Root, "POOL", "INCOME", "FOB", "LIVE");
        kpiRow.SetHelp(0, "Pool to spend on the FOB and its missions.");
        kpiRow.SetHelp(2, "Branch modules built at your FOB, out of the slots its core track gives.");
        kpiRow.SetHelp(3, "Your OPS missions running now.");
        console.HeaderBand(kpiRow);

        ComposeFob(console);
        for (int t = TabSpace; t < TabCount; t++)
        {
            int tab = t;
            AvFlow page = console.Page(t);

            AvCard targetCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "TARGET DESIGNATOR", brackets: true));
            AvFlow tc = targetCard.Flow;
            AvRow target = tc.Add(new AvRow(tc.Content, FocusSelectedZone));
            target.AddTrailing(new AvControl.Spec(string.Empty, () => CycleTargetZone(-1), AvButtonStyle.Quiet, AvIcon.ChevronLeft));
            target.AddTrailing(new AvControl.Spec(string.Empty, () => CycleTargetZone(1), AvButtonStyle.Quiet, AvIcon.ChevronRight));
            target.AddTrailing(new AvControl.Spec("MAP", ToggleTargetPick, AvButtonStyle.Default, AvIcon.MapPin));
            target.Help = "Target zone. Click to centre the map on it, arrows to cycle, MAP to pick one on the map.";
            targetRows[t] = target;
            targetHints[t] = tc.Add(new AvNote(tc.Content, AvTextRole.DataSmall) { CollapseEmpty = false, MinHeight = 16f });

            AvCard moduleCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "BRANCH MODULES (L1-L3)", brackets: true));
            AvFlow mc = moduleCard.Flow;
            moduleSections[t] = mc.Section(TabIcon(t), FamilyName(TabFamily[t]) + " BRANCH", "STANDBY");
            if (t == TabSpace)
            {
                satelliteRow = mc.Add(new AvRow(mc.Content, FocusSatellite));
                satelliteButton = satelliteRow.AddTrailing(new AvControl.Spec("FOCUS", FocusSatellite, AvButtonStyle.Quiet));
                satelliteButton.Help = "Centre the map on your side's satellite. It is tasked through your ground station.";
            }
            AddModuleRows(mc, t);

            AvCard actionCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "TACTICAL MISSIONS", brackets: true));
            AvFlow ac = actionCard.Flow;
            actionSections[t] = ac.Section(TabIcon(t), "MISSIONS", "STANDBY");
            for (int a = 0; a < ActionsPerTab; a++)
            {
                int slot = a;
                actionRows[t, a] = ac.Add(new AvRow(ac.Content));
                actionButtons[t, a] = actionRows[t, a].AddTrailing(new AvControl.Spec("FIRE", () => OnActionButton(tab, slot), AvButtonStyle.Primary));
                actionButtons[t, a].Help = "FIRE on the target zone, or AIM to pick a zone on the map.";
            }
            console.Orders(t, TabOrders[t]);
        }
    }

    private void ComposeFob(AvConsole console)
    {
        AvFlow page = console.Page(TabFob);

        AvCard fobCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "ACTIVE FOB COMMAND POST", brackets: true));
        AvFlow fc = fobCard.Flow;
        baseRow = fc.Add(new AvRow(fc.Content, FocusBase));
        // The row sizes its buttons on their first labels, so they start on their longest ones.
        focusButton = baseRow.AddTrailing(new AvControl.Spec("AUTO 30P", OnFocusOrAuto, AvButtonStyle.Default, AvIcon.Flag));
        siteButton = baseRow.AddTrailing(new AvControl.Spec("MOVE 10P", OnSiteButton, AvButtonStyle.Quiet, AvIcon.MapPin));
        focusButton.SingleLine();
        siteButton.SingleLine();
        baseRow.Help = "Your forward operating base. AUTO founds it on open ground behind the front, MAP on ground you pick. " +
            "MOVE packs every module up and drives the whole base to new ground.";
        fobMetaRow = fc.Add(new AvKeyValueRow(fc.Content, "COMMAND POST", withMeter: true, height: 24f));
        fobMetaRow.Help = "Core level, defensive posture, and module slot capacity (3 / 5 / 7 slots).";

        AvCard coreCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "CORE INFRASTRUCTURE SLOTS", brackets: true));
        AvFlow cc = coreCard.Flow;
        coreSection = cc.Section(AvIcon.Building, "SLOT PROGRESSION (3 / 5 / 7)", "NO FOB");
        AddModuleRows(cc, TabFob);

        AvCard synergyCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "BRANCH SYNERGY & LOGISTICS", brackets: true));
        AvFlow sc = synergyCard.Flow;
        doctrineSection = sc.Section(AvIcon.Shield, "SYNERGY & DOCTRINE", "--");
        specialistRow = sc.Add(new AvRow(sc.Content));
        specialistRow.Help = "Specialist: a branch built to level 3 pays 25% less Pool for its missions.";
        combinedRow = sc.Add(new AvRow(sc.Content));
        combinedRow.Help = "Combined arms: three branches standing turn every mission round 10% faster, all four 20%.";
        logisticsRow = sc.Add(new AvKeyValueRow(sc.Content, "ACTIVE BRANCHES", height: 24f));
        logisticsRow.Help = "Standing branch levels at your FOB (Fires, Space, Cyber, SOF).";
        console.Orders(TabFob, TabOrders[TabFob]);
    }

    private void AddModuleRows(AvFlow page, int tab)
    {
        for (int l = 0; l < Levels; l++)
        {
            int level = l + 1;
            moduleRows[tab, l] = page.Add(new AvRow(page.Content));
            moduleRows[tab, l].Help = ModuleHelp;
            buildButtons[tab, l] = moduleRows[tab, l].AddTrailing(new AvControl.Spec("BUILD", () => OnBuild(tab, level), AvButtonStyle.Primary, AvIcon.Truck));
            buildButtons[tab, l].SingleLine();
            if (tab == TabFob) continue;
            packButtons[tab, l] = moduleRows[tab, l].AddTrailing(new AvControl.Spec("PACK", () => OnPack(tab, level), AvButtonStyle.Quiet));
        }
    }

    protected override void Tick()
    {
        if (!Visible)
        {
            if (wasVisible) { wasVisible = false; CancelArmedAndPick(playSound: false); SetMapFocus(-1, false, 0f, 0f, 0f, default); }
            return;
        }
        bool justShown = !wasVisible;
        wasVisible = true;
        TickMapInteractions();

        bool warUp = WarState.Available;
        byte side = warUp ? WarState.LocalSide : (byte)0;
        int poolBal = warUp && side != 0 && WarState.TryGetPool(side, out WarPoolView pool) ? Mathf.FloorToInt(pool.Balance) : int.MinValue;
        bool dirty = WarState.OpsRevision != lastOpsRev || (warUp ? WarState.Revision : -1) != lastWarRev || side != lastSide ||
                     poolBal != lastPoolBal || (Console != null ? Console.CurrentPage : -1) != lastPage || selectedZoneId != lastZoneId ||
                     armed != lastArmed || armedId != lastArmedId || pick != lastPick ||
                     (ticking && Time.unscaledTime >= nextPeriodicRefresh);
        if (dirty || justShown) Refresh();
        // Layout done while hidden measured labels never drawn yet as empty (narrow buttons, no units): redo it now it shows.
        if (justShown && Console != null) { Console.Relayout(); Console.Page(Console.CurrentPage).Relayout(); }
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
        ticking = hasOwnBase && (ownBase.Until > gameTime || ownBase.Moving);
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
            BindTarget(tab, in c);
            if (tab == TabSpace) BindSatellite(in c);
            int up = 0;
            for (int l = 1; l <= Levels; l++) if (BindModule(tab, l, in c)) up++;
            moduleSections[tab].SetCaption(side == 0 ? "STANDBY" : !hasOwnBase ? "NO FOB" : "L" + up + " OF " + Levels);
            int ready = 0;
            for (int a = 0; a < ActionsPerTab; a++) if (BindAction(tab, a, in c)) ready++;
            actionSections[tab].SetCaption(side == 0 ? "STANDBY" : ready + " READY");
        }
        BindFooter(tab, in c);

        float armedRange = 0f;
        WarOpsSiteKind armedSite = default;
        if (tab != TabFob && armed && OpsDefinitions.TryGetAction(armedId, out OpsActionDef armedDef) && armedDef.RequiredSite != WarOpsSiteKind.Satellite)
        {
            armedRange = armedDef.RangeM;
            armedSite = armedDef.RequiredSite;
        }
        // Build refreshes before the page is shown; the map layer must only follow a visible page.
        SetMapFocus(Visible ? tab : -1, hasTarget && tab != TabFob, target.X, target.Z, armedRange, armedSite);
    }

    private void OnPageChanged(int page)
    {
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
        kpiRow.Set(0, c.HasPool ? bal.ToString(CultureInfo.InvariantCulture) : "--", "P",
            !c.HasPool || bal < 10 ? AvState.Danger : bal < 20 ? AvState.Caution : AvState.Ready, Mathf.Clamp01(c.Balance / 40f));
        kpiRow.Set(1, (inc >= 0 ? "+" : string.Empty) + inc.ToString(CultureInfo.InvariantCulture), "/MIN", AvState.Info);
        if (!hasOwnBase) kpiRow.Set(2, "NONE", null, AvState.Danger, 0f);
        else
        {
            int slots = OpsDoctrine.Slots(Math.Max(ownBase.BuiltLevels(levelScratch), (byte)1)), built = ownBase.Doctrine.Built;
            kpiRow.Set(2, built + "/" + slots, null, ownBase.Moving ? AvState.Caution : AvState.Ready, slots > 0 ? built / (float)slots : 0f);
        }
        kpiRow.Set(3, live.ToString(CultureInfo.InvariantCulture), null, live > 0 ? AvState.Caution : AvState.Inert);
    }

    private void BindFob(in Ctx c)
    {
        float found = EffectiveCost(c.Side, OpsDoctrine.FoundCost), move = EffectiveCost(c.Side, OpsDoctrine.RelocateCost);
        bool canFound = c.Side != 0 && (!c.HasPool || c.Balance >= found);
        if (c.Side == 0)
        {
            baseRow.Set("FOB", "Join a side to found one", "--", AvState.Inert);
            SetButton(focusButton, "AUTO", AvButtonStyle.Quiet, false);
            SetButton(siteButton, "MAP", AvButtonStyle.Quiet, false);
            fobMetaRow.Set("COMMAND POST", "STANDBY", AvState.Inert, 0f);
        }
        else if (!hasOwnBase)
        {
            baseRow.Armed = pick == Pick.Found;
            baseRow.Set("NO FOB", pick == Pick.Found ? "Click open, level ground in your territory" : "AUTO finds open ground behind the front · MAP picks the spot",
                Cost(found), canFound ? AvState.Caution : AvState.Danger);
            SetButton(focusButton, "AUTO " + Cost(found), canFound ? AvButtonStyle.Primary : AvButtonStyle.Quiet, canFound);
            SetButton(siteButton, pick == Pick.Found ? "CANCEL" : "MAP", AvButtonStyle.Default, canFound || pick == Pick.Found);
            fobMetaRow.Set("COMMAND POST", "NOT FOUNDED · 0/3 SLOTS", AvState.Caution, 0f);
        }
        else
        {
            OpsBaseWire b = ownBase;
            byte core = b.BuiltLevels(levelScratch);
            int slots = OpsDoctrine.Slots(Math.Max(core, (byte)1));
            string coreName = core > 0 ? OpsDoctrine.Def(OpsDoctrine.Core(core)).Name : "NO CORE";
            string sub = coreName + " · " + b.Doctrine.Built + "/" + slots + " slots";
            string value;
            AvState st;
            if (b.Moving) { value = "MOVING " + Clock(b.Until - c.GameTime); st = AvState.Caution; sub = "Packed up, driving to new ground"; }
            else if (b.Until > c.GameTime) { value = "TRUCK " + Clock(b.Until - c.GameTime); st = AvState.Caution; }
            else { value = "SET UP"; st = AvState.Ready; }
            baseRow.Armed = pick == Pick.Move;
            baseRow.Set("FOB · " + ZoneShort(b.ZoneId), pick == Pick.Move ? "Click new ground for the whole base" : sub, value, st);
            bool canMove = !b.Moving && (!c.HasPool || c.Balance >= move);
            SetButton(focusButton, "FOCUS", AvButtonStyle.Quiet, true);
            SetButton(siteButton, pick == Pick.Move ? "CANCEL" : "MOVE " + Cost(move), AvButtonStyle.Default, canMove || pick == Pick.Move);

            string tierDef = core >= 3 ? "FORTIFIED + AA" : core == 2 ? "SUPPLY + MG" : "BASE CAMP";
            float ratio = slots > 0 ? b.Doctrine.Built / (float)slots : 0f;
            fobMetaRow.Set("CORE L" + core + " · " + tierDef, b.Doctrine.Built + "/" + slots + " SLOTS", st, ratio);
        }

        int up = 0;
        for (int l = 1; l <= Levels; l++) if (BindModule(TabFob, l, in c)) up++;
        coreSection.SetCaption(!hasOwnBase ? "NO FOB" : OpsDoctrine.Slots(Math.Max(up, 1)) + " SLOTS");

        OpsDoctrineState d = hasOwnBase ? ownBase.Doctrine : default;
        string deep = string.Empty;
        for (int f = 0; f < 4; f++) if (d.Level((WarOpsFamily)f) >= OpsDoctrine.MaxLevel) deep += (deep.Length > 0 ? " + " : string.Empty) + FamilyName((WarOpsFamily)f);
        specialistRow.Set("SPECIALIST", deep.Length > 0 ? deep + " missions cost 25% less" : "Build a branch to level 3: its missions cost 25% less",
            deep.Length > 0 ? "-25%" : "--", deep.Length > 0 ? AvState.Ready : AvState.Inert);
        int branches = d.Branches;
        float cd = OpsDoctrine.CooldownFactor(d);
        combinedRow.Set("COMBINED ARMS", branches >= 3 ? "Every mission cycles " + Mathf.RoundToInt((1f - cd) * 100f) + "% faster" : "Stand up 3 branches: -10% cooldowns, all 4: -20%",
            branches + "/4", branches >= 3 ? AvState.Ready : branches > 0 ? AvState.Info : AvState.Inert);
        doctrineSection.SetCaption(deep.Length > 0 && branches >= 3 ? "DEEP + WIDE" : deep.Length > 0 ? "DEEP" : branches >= 3 ? "WIDE" : hasOwnBase ? "GROWING" : "--");
        if (c.Side == 0 || !hasOwnBase)
            logisticsRow.Set("ACTIVE BRANCHES", "NO ACTIVE SITES", AvState.Inert);
        else
            logisticsRow.Set("ACTIVE BRANCHES",
                "F" + d.Fires + " · SP" + d.Space + " · CY" + d.Cyber + " · SOF" + d.Sof,
                branches >= 3 ? AvState.Ready : branches > 0 ? AvState.Info : AvState.Inert);
    }

    /// <summary>One module row: its state at the FOB and the order it takes next. True when it stands.</summary>
    private bool BindModule(int tab, int level, in Ctx c)
    {
        OpsModule module = tab == TabFob ? OpsDoctrine.Core(level) : OpsDoctrine.Branch(TabFamily[tab], level);
        ref readonly OpsModuleDef d = ref OpsDoctrine.Def(module);
        AvRow row = moduleRows[tab, level - 1];
        AvControl build = buildButtons[tab, level - 1], pack = packButtons[tab, level - 1];
        string title = d.IsCore ? d.Name : d.Name + " · L" + d.Level;
        SetButton(pack, "PACK", AvButtonStyle.Quiet, false);
        if (c.Side == 0 || !hasOwnBase)
        {
            row.Set(title, c.Side == 0 ? d.Role : "Found your FOB first", Cost(EffectiveCost(c.Side, d.Cost)), AvState.Inert);
            SetButton(build, "BUILD", AvButtonStyle.Quiet, false);
            return false;
        }
        OpsBaseWire b = ownBase;
        if (b.TryGetModule(module, out OpsModuleWire m))
        {
            bool top = !d.IsCore && (d.Level == OpsDoctrine.MaxLevel || !b.TryGetModule(OpsDoctrine.Branch(d.Family, d.Level + 1), out _));
            SetButton(pack, "PACK", AvButtonStyle.Quiet, top && m.State != OpsService.ModuleOut && !b.Moving);
            switch (m.State)
            {
                case OpsService.ModuleStanding:
                    row.Set(title, d.Role, "UP", AvState.Ready);
                    SetButton(build, "BUILT", AvButtonStyle.Quiet, false);
                    return true;
                case OpsService.ModuleOut:
                    row.Set(title, "Truck out on a mission", "OUT", AvState.Caution);
                    SetButton(build, "BUILT", AvButtonStyle.Quiet, false);
                    return true;
                case OpsService.ModuleEnRoute:
                    row.Set(title, b.Moving ? "Moving with the FOB" : "Truck driving in from the rear", m.Eta > c.GameTime ? Clock(m.Eta - c.GameTime) : "ROAD", AvState.Caution);
                    SetButton(build, "INBOUND", AvButtonStyle.Quiet, false);
                    return false;
            }
            float rebuild = EffectiveCost(c.Side, d.Cost * OpsDoctrine.RebuildFactor);
            bool canRebuild = !b.Moving && (!c.HasPool || c.Balance >= rebuild);
            row.Set(title, "Truck lost · rebuild for half", "LOST", AvState.Danger);
            SetButton(build, "REBUILD " + Cost(rebuild), canRebuild ? AvButtonStyle.Primary : AvButtonStyle.Quiet, canRebuild);
            return false;
        }
        byte core = b.BuiltLevels(levelScratch);
        bool can = OpsDoctrine.CanBuild(core, levelScratch, module, out string why);
        if (can && b.Moving) { can = false; why = "FOB on the move"; }
        float cost = EffectiveCost(c.Side, d.Cost);
        bool afford = !c.HasPool || c.Balance >= cost;
        row.Set(title, can ? d.Role : why, Cost(cost), can ? (afford ? AvState.Info : AvState.Caution) : AvState.Inert);
        SetButton(build, "BUILD " + Cost(cost), can && afford ? AvButtonStyle.Primary : AvButtonStyle.Quiet, can && afford);
        return false;
    }

    private void BindTarget(int tab, in Ctx c)
    {
        AvRow row = targetRows[tab];
        AvNote hint = targetHints[tab];
        if (c.Side == 0 || !c.HasTarget)
        {
            row.Set(c.Side == 0 ? "OPS STANDBY" : "NO TARGET", c.Side == 0 ? "Theater war not running" : "No zones in this theater", null, AvState.Inert);
            if (hint != null) hint.Set("Theater standby · no target zone available.", AvState.Inert);
            return;
        }
        string owner = c.Target.CandidateOwner != 0 ? "CONTESTED" : c.Target.Owner == c.Side ? "FRIENDLY" : "HOSTILE";
        bool picking = pick == Pick.Target;
        string sub = picking ? "Click a zone on the map" : owner;
        // Distance from this tab's own ground asset. Space has none that matters: recon follows the satellite's pass.
        WarOpsSiteKind ground = TabGround[tab];
        if (!picking && tab != TabSpace && TryBestSite(ground, out WarOpsSiteView s) && s.Alive)
            sub += " · " + Km(Dist(s.X, s.Z, c.Target.X, c.Target.Z)) + " from " + SiteName(ground);
        row.Armed = picking;
        row.Set(ZoneTitle(in c.Target), sub, null,
            picking || c.Target.CandidateOwner != 0 ? AvState.Caution : c.Target.Owner != c.Side ? AvState.Ready : AvState.Info);
        if (hint != null)
        {
            if (picking) hint.Set("MAP PICK ARMED · Click a zone on the map (RMB/ESC cancel).", AvState.Caution);
            else if (armed) hint.Set("MISSION ARMED · Click a zone on the map to execute (RMB/ESC cancel).", AvState.Caution);
            else hint.Set("Click row to centre map · < > to cycle · MAP to pick on map.", AvState.Info);
        }
    }

    private void BindSatellite(in Ctx c)
    {
        if (c.Side == 0 || !TryBestSite(WarOpsSiteKind.Satellite, out WarOpsSiteView s) || !s.Alive)
        {
            satelliteRow.Set("SATELLITE", c.Side == 0 ? "Standby" : c.SpaceDenied ? "Shot down · space denied" : "Not in orbit: a ground station links one",
                "DOWN", c.Side == 0 ? AvState.Inert : AvState.Danger);
            SetButton(satelliteButton, "FOCUS", AvButtonStyle.Quiet, false);
            return;
        }
        string value;
        AvState st;
        if (s.ActiveUntil > c.GameTime) { value = StageValue(in s, c.GameTime); st = AvState.Caution; }
        else if (s.CooldownUntil > c.GameTime) { value = "CD " + Sec(s.CooldownUntil - c.GameTime); st = AvState.Info; }
        else { value = "READY"; st = AvState.Ready; }
        satelliteRow.Set("SATELLITE", SatelliteWhere(in c), value, st);
        SetButton(satelliteButton, "FOCUS", AvButtonStyle.Quiet, true);
    }

    private bool BindAction(int tab, int slot, in Ctx c)
    {
        WarOpsActionId id = TabActions[tab, slot];
        AvRow row = actionRows[tab, slot];
        AvControl btn = actionButtons[tab, slot];
        if (!OpsDefinitions.TryGetAction(id, out OpsActionDef def))
        {
            row.SetShown(false);
            actionCta[tab, slot] = Cta.Off;
            return false;
        }
        Eval e = Evaluate(in def, in c);
        actionCta[tab, slot] = e.Cta;
        bool isArmed = armed && armedId == id;
        float cost = MissionCost(c.Side, in def);
        float cdFactor = hasOwnBase ? OpsDoctrine.CooldownFactor(ownBase.Doctrine) : 1f;
        string cdText = "CD " + Sec(def.CooldownS * cdFactor);
        string rangeText = def.RequiredSite == WarOpsSiteKind.Satellite ? "ORBIT" : Km(def.RangeM);

        row.Armed = isArmed;
        string sub = isArmed
            ? "Click a zone on the map"
            : e.Cta == Cta.Fire
                ? e.Detail + " · " + cdText
                : e.Cta == Cta.Aim
                    ? e.Detail + " · RNG " + rangeText
                    : e.Detail;
        row.Set(def.Label, sub, Cost(cost), e.State);

        if (isArmed)
        {
            SetButton(btn, "CANCEL", AvButtonStyle.Quiet, true);
            if (btn != null) btn.Help = "Cancel map targeting for " + def.Label + ".";
        }
        else if (e.Cta == Cta.Fire)
        {
            SetButton(btn, id == WarOpsActionId.AsatLaunch ? "LAUNCH" : def.RequiredSite == WarOpsSiteKind.Satellite ? "TASK" : "FIRE", AvButtonStyle.Primary, true);
            if (btn != null) btn.Help = "Execute " + def.Label + " (" + Cost(cost) + ", " + cdText + "): " + def.EffectNote + ".";
        }
        else if (e.Cta == Cta.Aim)
        {
            SetButton(btn, "AIM", AvButtonStyle.Default, true);
            if (btn != null) btn.Help = "Out of range (" + rangeText + ") or needs map pick. Click AIM, then click a zone on the map.";
        }
        else
        {
            SetButton(btn, e.Status, AvButtonStyle.Quiet, false);
            if (btn != null) btn.Help = "LOCKED (" + e.Status + "): " + e.Detail + " · " + Cost(cost) + " · " + cdText + ".";
        }
        return e.Cta == Cta.Fire;
    }

    private void BindFooter(int tab, in Ctx c)
    {
        if (armed && OpsDefinitions.TryGetAction(armedId, out OpsActionDef def))
        {
            Console.Footer.SetOrders(null);
            Eval e = Evaluate(in def, in c);
            string why = e.Cta == Cta.Fire ? "click FIRE or a zone on the map" : e.Detail.ToUpperInvariant() + " · click another zone";
            Console.Footer.Set("AIM " + def.Label + " · " + why + " · RMB/ESC CANCEL", AvState.Caution);
            return;
        }
        if (pick != Pick.None)
        {
            Console.Footer.SetOrders(null);
            Console.Footer.Set(pick == Pick.Target ? "PICK TARGET · click a zone on the map · RMB/ESC CANCEL"
                : (pick == Pick.Found ? "FOUND FOB" : "MOVE FOB") + " · click open, level ground in your territory · RMB/ESC CANCEL", AvState.Caution);
            return;
        }
        Console.Orders(tab, TabOrders[tab]);
        if (c.Side == 0) { Console.Footer.Set("OPS STANDBY · no active theater", AvState.Inert); return; }
        if (tab == TabFob)
        {
            Console.Footer.Set(hasOwnBase ? "FOB · " + ZoneShort(ownBase.ZoneId) : "NO FOB · found one to run OPS", hasOwnBase ? AvState.Ready : AvState.Caution);
            return;
        }
        Console.Footer.Set(c.HasTarget ? "TARGET " + ZoneTitle(in c.Target) : "NO TARGET", c.HasTarget ? AvState.Ready : AvState.Caution);
    }

    // ---- evaluation: mirrors OpsService.ExecuteActionServer and the family handlers ----

    private Eval Evaluate(in OpsActionDef def, in Ctx c)
    {
        if (c.Side == 0) return new Eval(Cta.Off, AvState.Inert, "STANDBY", "Join a side to use OPS");
        if (!hasOwnBase) return new Eval(Cta.Off, AvState.Inert, "NO FOB", "Found your FOB first");
        string unlock = OpsDoctrine.Def(OpsDoctrine.UnlockOf(def)).Name;
        string lockTag = "L" + Math.Max(1, (int)def.MinTier);
        bool satellite = def.RequiredSite == WarOpsSiteKind.Satellite;
        if (!TryBestSite(def.RequiredSite, out WarOpsSiteView site))
            return satellite
                ? new Eval(Cta.Off, AvState.Danger, "DOWN", c.SpaceDenied ? "Satellite shot down: space denied" : "No satellite in orbit")
                : new Eval(Cta.Off, AvState.Inert, lockTag, "Build the " + OpsDoctrine.Def(OpsService.AnchorOf(def.RequiredSite)).Name);
        if (!site.Alive)
            return new Eval(Cta.Off, AvState.Danger, "LOST", OpsDoctrine.Def(OpsService.AnchorOf(def.RequiredSite)).Name + " lost: rebuild it");
        if (satellite && c.SpaceDenied) return new Eval(Cta.Off, AvState.Danger, "DENIED", "Hostile ASAT denies space for now");
        int tier = !satellite ? site.Tier : TryBestSite(WarOpsSiteKind.LaunchPad, out WarOpsSiteView pad) && pad.Alive ? pad.Tier : 0;
        if (tier < def.MinTier)
            return new Eval(Cta.Off, AvState.Inert, lockTag, tier > 0 ? "Needs the " + unlock
                : satellite ? "Uplink offline: build a ground station" : site.Phase == WarOpsSiteView.PhaseMoving ? "FOB on the move" : "Truck still driving in");

        if (site.ActiveUntil > c.GameTime)
        {
            bool mine = string.Equals(site.ActiveActionLabel, def.Label, StringComparison.Ordinal);
            return mine
                ? new Eval(Cta.Off, AvState.Caution, StageValue(in site, c.GameTime), StageDetail(in site))
                : new Eval(Cta.Off, AvState.Inert, "BUSY", SiteName(site.Kind) + " busy with " + site.ActiveActionLabel);
        }
        if (site.CooldownUntil > c.GameTime)
            return new Eval(Cta.Off, AvState.Info, "CD " + Sec(site.CooldownUntil - c.GameTime), SiteName(site.Kind) + " getting ready");
        if (def.ActionId == WarOpsActionId.AsatLaunch && !c.EnemySat)
            return new Eval(Cta.Off, AvState.Inert, "NO SAT", "No hostile satellite in orbit");

        float cost = MissionCost(c.Side, in def);
        if (c.HasPool && c.Balance < cost)
            return new Eval(Cta.Off, AvState.Caution, "NEED " + Mathf.CeilToInt(cost) + "P",
                "Pool " + Mathf.FloorToInt(c.Balance) + " of " + Mathf.CeilToInt(cost));
        if (def.ActionId == WarOpsActionId.AsatLaunch) return new Eval(Cta.Fire, AvState.Ready, "READY", def.EffectNote);
        if (!c.HasTarget) return new Eval(Cta.Aim, AvState.Caution, "AIM", "Pick a target zone");

        if (satellite)
        {
            float wait = OpsOrbit.SecondsUntilOverhead(c.Side, c.GameTime, c.Span.x, c.Span.y, c.Target.X, c.Target.Z, OpsOrbit.TaskHorizonS);
            return wait < 0f
                ? new Eval(Cta.Aim, AvState.Caution, "AIM", "No pass over this target soon")
                : new Eval(Cta.Fire, AvState.Ready, "READY", wait <= 0f ? "Satellite overhead now" : "Next pass over target in " + Clock(wait));
        }
        float d = Dist(site.X, site.Z, c.Target.X, c.Target.Z);
        return d <= def.RangeM
            ? new Eval(Cta.Fire, AvState.Ready, "READY", def.EffectNote + " · " + Km(d))
            : new Eval(Cta.Aim, AvState.Caution, "AIM", "Out of range " + Km(d) + " of " + Km(def.RangeM));
    }

    private static bool Rolls(WarOpsSiteKind kind) => kind == WarOpsSiteKind.Artillery || kind == WarOpsSiteKind.EwTruck;

    private static string StageValue(in WarOpsSiteView s, float gameTime) => s.Stage == 1
        ? (s.Kind == WarOpsSiteKind.SofCamp ? "INBOUND" : Rolls(s.Kind) ? "ROLLING" : "TASKED")
        : "LIVE " + Sec(s.ActiveUntil - gameTime);

    private static string StageDetail(in WarOpsSiteView s) => s.Kind switch
    {
        WarOpsSiteKind.SofCamp => s.Stage == 1 ? "Heli flying the team in" : "Team on the ground",
        WarOpsSiteKind.Satellite => s.Stage == 1 ? "Waiting for the pass over target" : "Imaging the target",
        _ when s.Stage == 1 => "Truck driving out to its firing point",
        _ => "Running on " + ZoneShortAt(s.TargetX, s.TargetZ),
    };

    // ---- actions ----

    private void OnActionButton(int tab, int slot)
    {
        if ((uint)tab >= TabCount || (uint)slot >= ActionsPerTab) return;
        WarOpsActionId id = TabActions[tab, slot];
        if (armed && armedId == id) { CancelArmedAndPick(playSound: true); Refresh(); return; }
        switch (actionCta[tab, slot])
        {
            case Cta.Fire:
                if (id == WarOpsActionId.AsatLaunch)
                {
                    // ASAT needs no target: it is called on the pad's own zone.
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
        armed = true; armedId = id; pick = Pick.None;
        string label = OpsDefinitions.TryGetAction(id, out OpsActionDef def) ? def.Label : "OPS";
        MapPicker.TryArm(MapPicker.Support, MapPicker.GestureRight, "AIM " + label + " · CLICK A ZONE");
        AvUiSound.Play(AvUiCue.Engage);
        Refresh();
    }

    private void Execute(WarOpsActionId id, int zoneId, float x, float z)
    {
        byte side = WarState.LocalSide;
        if (!WarState.Available || side == 0) { AvUiSound.Play(AvUiCue.Caution); return; }
        WarOpsResult res = WarState.CallOpsAction(side, id, zoneId, 0, 0, x, z);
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
        for (int a = 0; a < ActionsPerTab; a++)
        {
            if (TabActions[tab, a] != armedId) continue;
            if (actionCta[tab, a] == Cta.Fire) Execute(armedId, zone.Id, zone.X, zone.Z);
            else AvUiSound.Play(AvUiCue.Caution);
            return;
        }
        CancelArmedAndPick(playSound: true);
        Refresh();
    }

    private void OnFocusOrAuto()
    {
        if (hasOwnBase) { FocusBase(); return; }
        CancelArmedAndPick(playSound: false);
        Order(OpsService.OrderFound, default, 0f, 0f);
    }

    private void OnSiteButton()
    {
        Pick want = hasOwnBase ? Pick.Move : Pick.Found;
        if (pick == want) { CancelArmedAndPick(playSound: true); Refresh(); return; }
        CancelArmedAndPick(playSound: false);
        pick = want;
        MapPicker.TryArm(MapPicker.Support, MapPicker.GestureRight, (want == Pick.Found ? "FOUND FOB" : "MOVE FOB") + " · CLICK OPEN GROUND");
        AvUiSound.Play(AvUiCue.Engage);
        Refresh();
    }

    private void OnBuild(int tab, int level)
    {
        if ((uint)tab >= TabCount || level < 1 || level > Levels) return;
        Order(OpsService.OrderBuild, tab == TabFob ? OpsDoctrine.Core(level) : OpsDoctrine.Branch(TabFamily[tab], level), 0f, 0f);
    }

    private void OnPack(int tab, int level)
    {
        if (tab <= TabFob || tab >= TabCount || level < 1 || level > Levels) return;
        Order(OpsService.OrderDismantle, OpsDoctrine.Branch(TabFamily[tab], level), 0f, 0f);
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

    private void FocusSatellite()
    {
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
            pick = Pick.Target;
            MapPicker.TryArm(MapPicker.Support, MapPicker.GestureRight, "OPS TARGET · CLICK A ZONE");
            AvUiSound.Play(AvUiCue.Engage);
        }
        Refresh();
    }

    private void CancelArmedAndPick(bool playSound)
    {
        bool wasAny = armed || pick != Pick.None;
        armed = leftPickDown = rightPickDown = false;
        pick = Pick.None;
        armedId = default;
        DisarmMapPicker();
        if (playSound && wasAny) AvUiSound.Play(AvUiCue.Release);
    }

    private void TickMapInteractions()
    {
        if (!armed && pick == Pick.None) { leftPickDown = rightPickDown = false; return; }
        if (Input.GetKeyDown(KeyCode.Escape)) { CancelArmedAndPick(playSound: true); Refresh(); return; }
        if (MapPicker.IsBusy && !MapPicker.IsOwner(MapPicker.Support)) { leftPickDown = rightPickDown = false; return; }

        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null || !DynamicMap.mapMaximized || map.mapBackground == null) return;

        if (Input.GetMouseButtonDown(1)) { rightPickPos = Input.mousePosition; rightPickDown = IsPointerOverMap(map, rightPickPos); }
        if (rightPickDown && Input.GetMouseButtonUp(1))
        {
            rightPickDown = false;
            if (IsClick(rightPickPos, Input.mousePosition) && IsPointerOverMap(map, Input.mousePosition)) { CancelArmedAndPick(playSound: true); Refresh(); return; }
        }

        if (Input.GetMouseButtonDown(0)) { leftPickPos = Input.mousePosition; leftPickDown = IsPointerOverMap(map, leftPickPos); }
        if (!leftPickDown || !Input.GetMouseButtonUp(0)) return;
        leftPickDown = false;
        if (!IsClick(leftPickPos, Input.mousePosition) || !IsPointerOverMap(map, Input.mousePosition) ||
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

    /// <summary>A kind appears once per FOB; the satellite once per side.</summary>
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
        if (OpsOrbit.GroundPoint(c.Side, c.GameTime, c.Span.x, c.Span.y, out float x, out float z)) return "Over " + ZoneShortAt(x, z);
        float back = 1f;
        while (back < OpsOrbit.PeriodS && !OpsOrbit.GroundPoint(c.Side, c.GameTime + back, c.Span.x, c.Span.y, out _, out _)) back += 1f;
        return "Below horizon · back in " + Clock(back);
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
        ActiveTab = tab; HasTarget = hasTarget; TargetX = x; TargetZ = z; ArmedRangeM = armedRange; ArmedSite = armedSite;
        FocusRevision++;
    }

    // ---- formatting ----

    private static void SetButton(AvControl b, string label, AvButtonStyle style, bool interactable)
    {
        if (b == null) return;
        b.Label = label;
        b.SetStyle(style);
        b.Interactable = interactable;
    }

    private static bool IsClick(Vector2 a, Vector2 b) => (b - a).sqrMagnitude <= ClickDragThresholdPx * ClickDragThresholdPx;
    private static void DisarmMapPicker() => MapPicker.Disarm(MapPicker.Support);
    private static float DistSq(float ax, float az, float bx, float bz) { float dx = ax - bx, dz = az - bz; return dx * dx + dz * dz; }
    private static float Dist(float ax, float az, float bx, float bz) => Mathf.Sqrt(DistSq(ax, az, bx, bz));
    private static string Km(float m) => (m / 1000f).ToString("0.0", CultureInfo.InvariantCulture) + " KM";
    private static string Sec(float s) => Mathf.CeilToInt(Mathf.Max(0f, s)).ToString(CultureInfo.InvariantCulture) + "S";

    private static string Clock(float s)
    {
        int t = Mathf.CeilToInt(Mathf.Max(0f, s));
        return (t / 60).ToString(CultureInfo.InvariantCulture) + ":" + (t % 60).ToString("00", CultureInfo.InvariantCulture);
    }

    private static string ZoneTitle(in WarZoneView z) => string.IsNullOrEmpty(z.Name) ? "ZONE " + z.Id : z.Name.ToUpperInvariant();
    private static string ZoneShort(int zoneId) =>
        zoneId > 0 && WarState.TryGetZone(zoneId, out WarZoneView z) && !string.IsNullOrEmpty(z.Name) ? z.Name.ToUpperInvariant() : "REAR";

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
        return best >= 0 ? ZoneTitle(zones[best]) : "THEATER";
    }

    private static float EffectiveCost(byte side, float baseCost) =>
        OpsDefinitions.EffectiveCost(baseCost, side != 0 ? WarState.GetOpsCostFactor(side) : 1f);

    /// <summary>A mission's Pool cost through this player's FOB: the side's factor and the branch's specialist factor.</summary>
    private float MissionCost(byte side, in OpsActionDef def) => EffectiveCost(side, def.Cost * familyFactor[(int)def.Family & 3]);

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
        WarOpsSiteKind.Artillery => "BATTERY",
        WarOpsSiteKind.LaunchPad => "LAUNCH SITE",
        WarOpsSiteKind.Satellite => "SATELLITE",
        WarOpsSiteKind.EwTruck => "EW TRUCK",
        WarOpsSiteKind.DataCenter => "DATA CENTER",
        WarOpsSiteKind.SofCamp => "SOF CAMP",
        _ => "OPS SITE",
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
}
