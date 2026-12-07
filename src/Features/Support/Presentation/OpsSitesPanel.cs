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

internal sealed class OpsSitesPanel : MfdPage
{
    private const int TabSpace = 0, TabCyber = 1, TabSof = 2, TabCount = 3, ActionsPerDomain = 3, MaxDomainSites = 2;
    private const float ClickDragThresholdPx = 6f;

    private static readonly WarOpsActionId[] FiresActions =
        { WarOpsActionId.Barrage, WarOpsActionId.PrecisionStrike, WarOpsActionId.SmokeEmp };

    private static readonly WarOpsActionId[,] DomainActions =
    {
        { WarOpsActionId.ReconPass, WarOpsActionId.MoverTracking, WarOpsActionId.AsatLaunch },
        { WarOpsActionId.JamRadar, WarOpsActionId.AdNetDown, WarOpsActionId.CommsBlackout },
        { WarOpsActionId.Lase, WarOpsActionId.Sabotage, WarOpsActionId.WatchPost },
    };

    private static readonly string[] TabOrders =
    {
        "SPACE: Orbital recon, convoy GMTI tracking, and ASAT denial.",
        "CYBER: Radar jamming, SAM AD-net suppression, and C2 blackout.",
        "SOF: Heli-inserted laser designator, sabotage raid, and watch post.",
    };

    private readonly ConfigEntry<bool> enabled;
    private readonly List<WarOpsSiteView> sideSites = new List<WarOpsSiteView>(8);
    private readonly List<WarZoneView> targetZones = new List<WarZoneView>(24);
    private readonly HashSet<int> priorityOrderedSiteIds = new HashSet<int>();
    private readonly List<RaycastResult> raycastScratch = new List<RaycastResult>(16);
    private readonly TargetZoneComparer zoneComparer = new TargetZoneComparer();
    private readonly WarOpsSiteView[] boundDomainSites = new WarOpsSiteView[TabCount * MaxDomainSites];
    private readonly bool[] hasBoundDomainSite = new bool[TabCount * MaxDomainSites];

    private OpsTopDeck topDeck;
    private readonly OpsTargetBar[] targetBars = new OpsTargetBar[TabCount];
    private readonly AvSection[] siteSections = new AvSection[TabCount];
    private readonly OpsDomainSiteCard[,] siteCards = new OpsDomainSiteCard[TabCount, MaxDomainSites];
    private readonly AvSection[] opsSections = new AvSection[TabCount];
    private readonly OpsActionCard[,] actionCards = new OpsActionCard[TabCount, ActionsPerDomain];

    private int selectedZoneId, lastOpsRev = -1, lastWarRev = -1, lastPoolBal = int.MinValue, lastPage = -1, lastZoneId = -1;
    private byte lastSide;
    private bool hasArmedAction, mapPickOnlyMode, wasVisible, leftPickDown, rightPickDown, lastArmed, lastMapPick;
    private bool hasBoundFiresSite, hasTickingCountdown;
    private WarOpsSiteView boundFiresSite;
    private WarOpsActionId armedActionId, lastArmedId;
    private Vector2 leftPickPos, rightPickPos;
    private string lastCausal = string.Empty;
    private float nextPeriodicRefresh;
    private PointerEventData cachedPointerData;
    private EventSystem cachedEventSystem;

    public OpsSitesPanel(ConfigEntry<bool> enabled)
        : base(MfdSlots.Ops, "OPS", "BoscaliOperations.Screen", true, MfdMount.Claim,
            (AvIcon.Satellite, "SPACE"), (AvIcon.Radar2, "CYBER"), (AvIcon.Crosshair, "SOF"))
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
        topDeck = null;
        Array.Clear(targetBars, 0, targetBars.Length);
        Array.Clear(siteSections, 0, siteSections.Length);
        Array.Clear(siteCards, 0, siteCards.Length);
        Array.Clear(opsSections, 0, opsSections.Length);
        Array.Clear(actionCards, 0, actionCards.Length);
        sideSites.Clear(); targetZones.Clear(); priorityOrderedSiteIds.Clear();
        Array.Clear(boundDomainSites, 0, boundDomainSites.Length);
        Array.Clear(hasBoundDomainSite, 0, hasBoundDomainSite.Length);
        boundFiresSite = default; hasBoundFiresSite = hasTickingCountdown = false;
        selectedZoneId = 0; hasArmedAction = mapPickOnlyMode = wasVisible = leftPickDown = rightPickDown = false;
        armedActionId = default; lastOpsRev = lastWarRev = lastPage = lastZoneId = -1;
        lastSide = 0; lastPoolBal = int.MinValue; lastArmed = lastMapPick = false;
        lastArmedId = default; lastCausal = string.Empty; nextPeriodicRefresh = 0f;
        cachedPointerData = null; cachedEventSystem = null;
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
        topDeck = new OpsTopDeck(console.Root, OnFiresSiteClicked, OnFiresTileClicked);
        console.HeaderBand(topDeck);

        for (int t = 0; t < TabCount; t++)
        {
            AvFlow page = console.Page(t);
            targetBars[t] = page.Add(new OpsTargetBar(page.Content,
                CyclePrevTargetZone, CycleNextTargetZone, ToggleMapPickOnly, FocusSelectedZone));

            AvIcon siteIcon = t == TabSpace ? AvIcon.Satellite : t == TabCyber ? AvIcon.Radar2 : AvIcon.Crosshair;
            siteSections[t] = page.Section(siteIcon, t == TabSpace ? "SPACE SITES" : t == TabCyber ? "CYBER SITES" : "SOF SITE", "STANDBY");
            int baseSiteSlot = t * MaxDomainSites;
            if (t == TabSof)
            {
                siteCards[t, 0] = page.Add(new OpsDomainSiteCard(page.Content, baseSiteSlot, OnDomainSiteFocused, OnDomainSiteActionClicked));
            }
            else
            {
                siteCards[t, 0] = new OpsDomainSiteCard(page.Content, baseSiteSlot, OnDomainSiteFocused, OnDomainSiteActionClicked);
                siteCards[t, 1] = new OpsDomainSiteCard(page.Content, baseSiteSlot + 1, OnDomainSiteFocused, OnDomainSiteActionClicked);
                page.Row(siteCards[t, 0], siteCards[t, 1]);
            }

            opsSections[t] = page.Section(siteIcon, t == TabSpace ? "SPACE OPERATIONS" : t == TabCyber ? "CYBER OPERATIONS" : "SOF OPERATIONS", "3 ACTIONS");
            int baseActionSlot = t * ActionsPerDomain;
            for (int a = 0; a < ActionsPerDomain; a++)
                actionCards[t, a] = page.Add(new OpsActionCard(page.Content, baseActionSlot + a, OnDomainActionClicked, DisarmActionWithSound), 1f);
            console.Orders(t, TabOrders[t]);
        }
    }

    protected override void Tick()
    {
        bool visible = Visible;
        if (wasVisible && !visible) { wasVisible = false; CancelArmedAndPick(playSound: false); return; }
        if (!visible) return;
        wasVisible = true;
        TickMapInteractions();

        bool warUp = WarState.Available;
        byte side = warUp ? WarState.LocalSide : (byte)0;
        int opsRev = WarState.OpsRevision, warRev = warUp ? WarState.Revision : -1;
        int page = Console != null ? Console.CurrentPage : TabSpace;
        WarPoolView pool = default;
        bool hasPool = warUp && side != 0 && WarState.TryGetPool(side, out pool);
        int poolBal = hasPool ? Mathf.RoundToInt(pool.Balance) : int.MinValue;
        string causal = WarState.LastCausalSentence;
        float now = Time.unscaledTime;

        bool periodicDue = hasTickingCountdown && now >= nextPeriodicRefresh;
        bool dirty = opsRev != lastOpsRev || warRev != lastWarRev || side != lastSide || poolBal != lastPoolBal ||
                     page != lastPage || selectedZoneId != lastZoneId || hasArmedAction != lastArmed ||
                     (hasArmedAction && armedActionId != lastArmedId) || mapPickOnlyMode != lastMapPick ||
                     !string.Equals(causal, lastCausal, StringComparison.Ordinal) || periodicDue;
        if (!dirty) return;
        Refresh();
    }

    public override void Refresh()
    {
        if (Console == null || topDeck == null) return;
        nextPeriodicRefresh = Time.unscaledTime + 0.4f;
        bool warUp = WarState.Available;
        byte side = warUp ? WarState.LocalSide : (byte)0;
        WarPoolView pool = default;
        bool hasPool = warUp && side != 0 && WarState.TryGetPool(side, out pool);
        int poolBal = hasPool ? Mathf.RoundToInt(pool.Balance) : int.MinValue;

        lastOpsRev = WarState.OpsRevision; lastWarRev = warUp ? WarState.Revision : -1;
        lastSide = side; lastPoolBal = poolBal; lastPage = Console.CurrentPage;
        lastArmed = hasArmedAction; lastArmedId = armedActionId; lastMapPick = mapPickOnlyMode;
        lastCausal = WarState.LastCausalSentence;

        WarSnapshotView snap = warUp ? WarState.Snapshot : WarSnapshotView.Empty;
        float gameTime = snap.GameTime;
        OpsService svc = OpsService.Active;

        CollectSideSites(side);
        ResolveTargetZones(in snap, side);
        lastZoneId = selectedZoneId;

        bool hasTarget = TryGetSelectedZone(out WarZoneView targetZone);
        bool spaceDenied = side != 0 && HasActiveSpaceDenial(snap.Effects, side, gameTime);
        bool enemyHasSat = side != 0 && HasAliveEnemySite(WarOpsSiteKind.Satellite, side);

        int aliveSites = 0, activeOpsCount = 0;
        bool ticking = spaceDenied;
        for (int i = 0; i < sideSites.Count; i++)
        {
            WarOpsSiteView s = sideSites[i];
            if (!s.Alive)
            {
                if (!ticking && svc != null && svc.IsReplenishPending(s.Side, s.Kind) && svc.GetReplenishRemainingS(s.Side, s.Kind) >= 0f)
                    ticking = true;
                continue;
            }
            aliveSites++;
            if (!string.IsNullOrEmpty(s.ActiveActionLabel)) activeOpsCount++;
            if (!ticking && svc != null && svc.TryGetSiteTiming(s.Id, out float activeUntil, out float cdUntil, out _) &&
                (activeUntil - gameTime > 0.5f || cdUntil - gameTime > 0.5f))
                ticking = true;
        }
        hasTickingCountdown = ticking;

        int readyActionCount = CountReadyActions(side, in pool, hasPool, in targetZone, hasTarget, spaceDenied, enemyHasSat, svc, gameTime);
        BindTopKpi(warUp, side, in pool, hasPool, poolBal, aliveSites, sideSites.Count, activeOpsCount, readyActionCount);
        BindFireSupportDock(warUp, side, in pool, hasPool, in targetZone, hasTarget, svc, gameTime);

        int activeTab = Mathf.Clamp(Console.CurrentPage, 0, TabCount - 1);
        BindTargetBar(activeTab, warUp, side, in targetZone, hasTarget);
        BindDomainSites(activeTab, warUp, side, in pool, hasPool, svc, gameTime);
        BindDomainActions(activeTab, warUp, side, in pool, hasPool, in targetZone, hasTarget, spaceDenied, enemyHasSat, svc, gameTime);

        UpdateFooter(warUp, side, in pool, hasPool, poolBal, in targetZone, hasTarget, aliveSites, sideSites.Count, spaceDenied, enemyHasSat, svc, gameTime);
    }

    private void OnPageChanged(int page)
    {
        if (!hasArmedAction && !mapPickOnlyMode)
            Console?.Orders(page, TabOrders[Mathf.Clamp(page, 0, TabOrders.Length - 1)]);
        Refresh();
    }

    private void CollectSideSites(byte side)
    {
        sideSites.Clear();
        IReadOnlyList<WarOpsSiteView> all = WarState.OpsSites;
        for (int i = 0; i < all.Count; i++)
        {
            WarOpsSiteView s = all[i];
            if (side != 0 && s.Side != side) continue;
            sideSites.Add(s);
            if (s.Alive) priorityOrderedSiteIds.Remove(s.Id);
        }
    }

    private void ResolveTargetZones(in WarSnapshotView snap, byte side)
    {
        targetZones.Clear();
        IReadOnlyList<WarZoneView> zones = snap.Zones;
        if (zones == null || zones.Count == 0) { selectedZoneId = 0; return; }
        for (int i = 0; i < zones.Count; i++) targetZones.Add(zones[i]);

        float refX = 0f, refZ = 0f;
        bool hasRef = false;
        for (int i = 0; i < sideSites.Count; i++)
            if (sideSites[i].Alive) { refX = sideSites[i].X; refZ = sideSites[i].Z; hasRef = true; break; }
        if (!hasRef && side != 0)
            for (int i = 0; i < zones.Count; i++)
                if (zones[i].Owner == side) { refX = zones[i].X; refZ = zones[i].Z; hasRef = true; break; }

        zoneComparer.Side = side;
        zoneComparer.HasRef = hasRef;
        zoneComparer.RefX = refX;
        zoneComparer.RefZ = refZ;
        targetZones.Sort(zoneComparer);

        bool found = false;
        for (int i = 0; i < targetZones.Count; i++) if (targetZones[i].Id == selectedZoneId) { found = true; break; }
        if (!found) selectedZoneId = targetZones[0].Id;
    }

    private static int TargetPriority(in WarZoneView z, byte side) =>
        side == 0 || z.CandidateOwner != 0 ? 0 : (z.Owner != side ? 1 : 2);

    private bool TryGetSelectedZone(out WarZoneView zone)
    {
        for (int i = 0; i < targetZones.Count; i++)
            if (targetZones[i].Id == selectedZoneId) { zone = targetZones[i]; return true; }
        zone = default;
        return false;
    }

    private void BindTopKpi(bool warUp, byte side, in WarPoolView pool, bool hasPool, int poolBal,
        int aliveSites, int totalSites, int activeOpsCount, int readyActionCount)
    {
        if (!warUp || side == 0)
        {
            topDeck.SetKpi("--", warUp ? "NO SIDE" : "WAR OFF", 0f, AvState.Inert, "+0/m", "0/0 UP", 0f, AvState.Inert, "0", "STANDBY", 0f, AvState.Inert);
            return;
        }
        int inc = hasPool ? Mathf.RoundToInt(pool.IncomePerMin) : 0;
        AvState poolState = !hasPool || poolBal < 10 ? AvState.Danger : poolBal < 20 ? AvState.Caution : AvState.Ready;
        AvState rateState = aliveSites == 0 ? AvState.Danger : aliveSites < totalSites ? AvState.Caution : AvState.Ready;
        AvState actState = activeOpsCount > 0 ? AvState.Info : (readyActionCount > 0 ? AvState.Ready : AvState.Caution);
        topDeck.SetKpi(
            hasPool ? poolBal.ToString(CultureInfo.InvariantCulture) : "0", hasPool && poolBal < 15 ? "LOW" : "POOL",
            hasPool ? Mathf.Clamp01(pool.Balance / 40f) : 0f, poolState,
            (inc >= 0 ? "+" : string.Empty) + inc.ToString(CultureInfo.InvariantCulture) + "/m",
            aliveSites + "/" + totalSites + " UP", totalSites > 0 ? Mathf.Clamp01(aliveSites / (float)totalSites) : 0f, rateState,
            activeOpsCount > 0 ? activeOpsCount.ToString(CultureInfo.InvariantCulture) + " LIVE" : "IDLE",
            readyActionCount.ToString(CultureInfo.InvariantCulture) + " READY",
            activeOpsCount > 0 ? Mathf.Clamp01(activeOpsCount / 6f) : Mathf.Clamp01(readyActionCount / 12f), actState);
    }

    private void BindFireSupportDock(bool warUp, byte side, in WarPoolView pool, bool hasPool,
        in WarZoneView targetZone, bool hasTarget, OpsService svc, float gameTime)
    {
        if (!warUp || side == 0 || !TryPickBestSiteOfKind(WarOpsSiteKind.Artillery, side, out WarOpsSiteView arty))
        {
            hasBoundFiresSite = false;
            boundFiresSite = default;
            topDeck.SetFiresSite(warUp && side != 0 ? "ARTY OFFLINE" : "STANDBY", AvState.Inert,
                "FOCUS", AvButtonStyle.Quiet, false, false, "Artillery battery not deployed yet.");
        }
        else
        {
            hasBoundFiresSite = true;
            boundFiresSite = arty;
            BuildSiteStatus(in arty, in pool, hasPool, svc, gameTime,
                out string zName, out string statusTxt, out AvState st, out string btnLabel, out AvButtonStyle btnStyle, out bool btnEnabled, out bool paid, out string btnHelp);
            topDeck.SetFiresSite("ARTY · " + zName + " · " + statusTxt, st, btnLabel, btnStyle, btnEnabled, paid, btnHelp);
        }

        for (int i = 0; i < FiresActions.Length; i++)
        {
            WarOpsActionId id = FiresActions[i];
            if (!OpsDefinitions.TryGetAction(id, out OpsActionDef def)) continue;
            EvalActionStatus(in def, side, in pool, hasPool, in targetZone, hasTarget, false, true, svc, gameTime, false,
                out bool canArm, out bool canLaunchHere, out bool isActive, out bool isBusy, out bool isCooldown,
                out float fill01, out AvState st, out string statusTxt, out _);

            bool isArmed = hasArmedAction && armedActionId == id;
            string subLine = isArmed ? (canLaunchHere ? "CLICK FIRE!" : "PICK ZONE")
                : (isActive || isBusy || isCooldown || !canArm) ? statusTxt
                : Mathf.RoundToInt(def.RangeM / 1000f).ToString(CultureInfo.InvariantCulture) + "K · READY";
            OpsActionPresentation pres = OpsActionPresentation.For(id);
            int costInt = Mathf.RoundToInt(EffectiveActionCost(side, def.Cost));
            topDeck.SetFiresTile(i, def.Label, "-" + costInt.ToString(CultureInfo.InvariantCulture) + "P",
                subLine, fill01, st, canArm || isArmed, isArmed, pres.FrontEffect + " | " + pres.CockpitEffect);
        }
    }

    private void BindTargetBar(int tab, bool warUp, byte side, in WarZoneView targetZone, bool hasTarget)
    {
        if (!warUp || side == 0 || !hasTarget)
        {
            targetBars[tab].Bind(warUp ? "NO TARGET ZONE" : "THEATER INACTIVE", "STANDBY", AvState.Inert, false, false, false);
            return;
        }
        string ownerTag = targetZone.CandidateOwner != 0 ? "CONTESTED" : targetZone.Owner == side ? "FRIENDLY" : "HOSTILE";
        float distKm = ClosestSiteDistanceKm(in targetZone);
        string meta = mapPickOnlyMode ? "CLICK MAP ZONE" : ownerTag + (distKm >= 0f ? " · " + distKm.ToString("0.0", CultureInfo.InvariantCulture) + " KM" : string.Empty);
        AvState st = mapPickOnlyMode || targetZone.CandidateOwner != 0 ? AvState.Caution : targetZone.Owner != side ? AvState.Ready : AvState.Info;
        targetBars[tab].Bind(ZoneTitle(in targetZone), meta, st, targetZones.Count > 1, mapPickOnlyMode, true);
    }

    private void BindDomainSites(int tab, bool warUp, byte side, in WarPoolView pool, bool hasPool, OpsService svc, float gameTime)
    {
        int baseSlot = tab * MaxDomainSites;
        if (tab == TabSpace)
        {
            BindSingleDomainSite(baseSlot, siteCards[tab, 0], WarOpsSiteKind.LaunchPad, side, in pool, hasPool, svc, gameTime, out bool padUp);
            BindSingleDomainSite(baseSlot + 1, siteCards[tab, 1], WarOpsSiteKind.Satellite, side, in pool, hasPool, svc, gameTime, out bool satUp);
            siteSections[tab].SetCaption(warUp && side != 0 ? ((padUp ? 1 : 0) + (satUp ? 1 : 0)) + "/2 UP" : "STANDBY");
        }
        else if (tab == TabCyber)
        {
            BindSingleDomainSite(baseSlot, siteCards[tab, 0], WarOpsSiteKind.EwTruck, side, in pool, hasPool, svc, gameTime, out bool ewUp);
            BindSingleDomainSite(baseSlot + 1, siteCards[tab, 1], WarOpsSiteKind.DataCenter, side, in pool, hasPool, svc, gameTime, out bool dcUp);
            siteSections[tab].SetCaption(warUp && side != 0 ? ((ewUp ? 1 : 0) + (dcUp ? 1 : 0)) + "/2 UP" : "STANDBY");
        }
        else
        {
            BindSingleDomainSite(baseSlot, siteCards[tab, 0], WarOpsSiteKind.SofCamp, side, in pool, hasPool, svc, gameTime, out bool sofUp);
            siteSections[tab].SetCaption(warUp && side != 0 ? (sofUp ? "1/1 UP" : "0/1 UP") : "STANDBY");
        }
    }

    private void BindSingleDomainSite(int slotId, OpsDomainSiteCard card, WarOpsSiteKind kind, byte side,
        in WarPoolView pool, bool hasPool, OpsService svc, float gameTime, out bool isAlive)
    {
        isAlive = false;
        if (side == 0 || !TryPickBestSiteOfKind(kind, side, out WarOpsSiteView s))
        {
            hasBoundDomainSite[slotId] = false;
            boundDomainSites[slotId] = default;
            card.Bind(SiteIcon(kind), CleanSiteName(kind), "OFFLINE", "NOT DEPLOYED", AvState.Inert, 0f,
                "OFFLINE", AvButtonStyle.Quiet, false, false, "Site has not been deployed yet.");
            return;
        }
        isAlive = s.Alive;
        hasBoundDomainSite[slotId] = true;
        boundDomainSites[slotId] = s;
        BuildSiteStatus(in s, in pool, hasPool, svc, gameTime,
            out string zoneName, out string status, out AvState st, out string btnLabel, out AvButtonStyle btnStyle, out bool btnEnabled, out bool paid, out string help);
        card.Bind(SiteIcon(kind), CleanSiteName(kind), status, zoneName, st, s.Alive ? s.Health01 : 0f,
            btnLabel, btnStyle, btnEnabled, paid, help);
    }

    private void BuildSiteStatus(in WarOpsSiteView s, in WarPoolView pool, bool hasPool, OpsService svc, float gameTime,
        out string zoneName, out string status, out AvState st, out string btnLabel, out AvButtonStyle btnStyle,
        out bool btnEnabled, out bool paid, out string help)
    {
        zoneName = ResolveZoneShort(s.ZoneId);
        bool pending = !s.Alive && svc != null && svc.IsReplenishPending(s.Side, s.Kind);
        paid = priorityOrderedSiteIds.Contains(s.Id);
        float repRem = !s.Alive && svc != null ? svc.GetReplenishRemainingS(s.Side, s.Kind) : -1f;
        float rebuildCost = EffectiveActionCost(s.Side, OpsService.PriorityRebuildPoolCost);
        int rebuildCostInt = Mathf.RoundToInt(rebuildCost);
        bool canAfford = !hasPool || pool.Balance >= rebuildCost;

        if (!s.Alive)
        {
            status = paid ? FormatSec(repRem, 5f) : pending ? "DOWN " + FormatSec(repRem, 45f) : "DOWN";
            st = paid ? AvState.Caution : AvState.Danger;
        }
        else if (!string.IsNullOrEmpty(s.ActiveActionLabel))
        {
            float activeRem = svc != null && svc.TryGetSiteTiming(s.Id, out float activeUntil, out _, out _) ? Mathf.Max(0f, activeUntil - gameTime) : 0f;
            status = activeRem > 0.5f ? "ACT " + Mathf.CeilToInt(activeRem).ToString(CultureInfo.InvariantCulture) + "S" : s.ActiveActionLabel.ToUpperInvariant();
            st = AvState.Caution;
        }
        else
        {
            status = Mathf.RoundToInt(s.Health01 * 100f).ToString(CultureInfo.InvariantCulture) + "%";
            st = s.Health01 < 0.5f ? AvState.Caution : AvState.Ready;
        }

        btnLabel = s.Alive ? "FOCUS" : (paid ? "QUEUED" : "REBUILD " + rebuildCostInt.ToString(CultureInfo.InvariantCulture));
        btnEnabled = s.Alive || (!paid && svc != null && canAfford);
        btnStyle = s.Alive || paid ? AvButtonStyle.Quiet : AvButtonStyle.Primary;
        help = s.Alive ? "Focus tactical map on " + CleanSiteName(s.Kind) + "."
            : "Priority rebuild " + CleanSiteName(s.Kind) + " in 5s for " + rebuildCostInt + " Pool.";
    }

    private void BindDomainActions(int tab, bool warUp, byte side, in WarPoolView pool, bool hasPool,
        in WarZoneView targetZone, bool hasTarget, bool spaceDenied, bool enemyHasSat, OpsService svc, float gameTime)
    {
        int readyInDomain = 0;
        for (int a = 0; a < ActionsPerDomain; a++)
        {
            WarOpsActionId id = DomainActions[tab, a];
            if (!OpsDefinitions.TryGetAction(id, out OpsActionDef def)) continue;

            EvalActionStatus(in def, side, in pool, hasPool, in targetZone, hasTarget, spaceDenied, enemyHasSat, svc, gameTime, true,
                out bool canArm, out bool canLaunchHere, out bool isActive, out bool isBusy, out bool isCooldown,
                out float fill01, out AvState st, out string readinessTag, out string targetLine);
            if (canLaunchHere) readyInDomain++;

            float effCost = EffectiveActionCost(side, def.Cost);
            int costInt = Mathf.RoundToInt(effCost);
            string costMeta = "-" + costInt.ToString(CultureInfo.InvariantCulture) + "P · " +
                              Mathf.RoundToInt(def.DurationS).ToString(CultureInfo.InvariantCulture) + "S · " +
                              Mathf.RoundToInt(def.RangeM / 1000f).ToString(CultureInfo.InvariantCulture) + "KM";
            bool isArmed = hasArmedAction && armedActionId == id;
            OpsActionPresentation pres = OpsActionPresentation.For(id);

            string ctaLabel = !warUp || side == 0 ? "OFFLINE"
                : isArmed ? (canLaunchHere ? "LAUNCH" : "PICK TGT")
                : canArm ? "ARM · " + costInt.ToString(CultureInfo.InvariantCulture) + "P"
                : isActive ? "ACTIVE" : isBusy ? "BUSY" : isCooldown ? "COOLDOWN" : readinessTag;
            bool ctaInteractable = warUp && side != 0 && (isArmed ? canLaunchHere : canArm);
            AvButtonStyle ctaStyle = ctaInteractable ? AvButtonStyle.Primary : AvButtonStyle.Quiet;
            string ctaHelp = !warUp || side == 0 ? "Theater war not active."
                : isArmed ? (canLaunchHere ? "Confirm launch on selected target zone (-" + costInt + " Pool)." : "Click an in-range zone on the map.")
                : canArm ? "Arm " + def.Label + " (-" + costInt + " Pool). Then click LAUNCH or a map zone."
                : def.Label + " unavailable: " + targetLine;

            actionCards[tab, a].Bind(pres.Icon, def.Label, costMeta, readinessTag, pres.FrontEffect, pres.CockpitEffect,
                targetLine, fill01, st, !hasPool || pool.Balance >= effCost, isArmed, ctaLabel, ctaStyle, ctaInteractable, ctaHelp);
        }
        opsSections[tab].SetCaption(warUp && side != 0 ? readyInDomain + "/3 READY" : "STANDBY");
    }

    private enum ActionEvalOutcome : byte
    {
        NoSide,
        SiteDown,
        PadDown,
        SpaceDenied,
        Active,
        Busy,
        Cooldown,
        NoEnemySat,
        InsufficientPool,
        NoTarget,
        OutOfRange,
        Ready,
    }

    private ActionEvalOutcome EvaluateActionCore(in OpsActionDef def, byte side, in WarPoolView pool, bool hasPool,
        in WarZoneView targetZone, bool hasTarget, bool spaceDenied, bool enemyHasSat, OpsService svc, float gameTime,
        out WarOpsSiteView site, out float activeRem, out float cdRem, out float effCost, out float distM)
    {
        site = default;
        activeRem = cdRem = effCost = distM = 0f;
        if (side == 0) return ActionEvalOutcome.NoSide;

        bool hasSite = TryPickBestSiteOfKind(def.RequiredSite, side, out site);
        bool padMissing = (def.ActionId == WarOpsActionId.ReconPass || def.ActionId == WarOpsActionId.MoverTracking) &&
                          (!TryPickBestSiteOfKind(WarOpsSiteKind.LaunchPad, side, out WarOpsSiteView pad) || !pad.Alive);
        if (!hasSite || !site.Alive) return ActionEvalOutcome.SiteDown;
        if (padMissing) return ActionEvalOutcome.PadDown;
        if (def.Family == WarOpsFamily.Space && def.ActionId != WarOpsActionId.AsatLaunch && spaceDenied)
            return ActionEvalOutcome.SpaceDenied;

        if (svc != null && svc.TryGetSiteTiming(site.Id, out float activeUntil, out float cdUntil, out _))
        {
            activeRem = Mathf.Max(0f, activeUntil - gameTime);
            cdRem = Mathf.Max(0f, cdUntil - gameTime);
        }
        if (activeRem > 0.5f || !string.IsNullOrEmpty(site.ActiveActionLabel))
        {
            bool thisRunning = string.Equals(site.ActiveActionLabel, def.Label, StringComparison.OrdinalIgnoreCase);
            return thisRunning ? ActionEvalOutcome.Active : ActionEvalOutcome.Busy;
        }
        if (cdRem > 0.5f) return ActionEvalOutcome.Cooldown;
        if (def.ActionId == WarOpsActionId.AsatLaunch && !enemyHasSat) return ActionEvalOutcome.NoEnemySat;

        effCost = EffectiveActionCost(side, def.Cost);
        if (hasPool && pool.Balance < effCost) return ActionEvalOutcome.InsufficientPool;
        if (!hasTarget) return ActionEvalOutcome.NoTarget;

        distM = Mathf.Sqrt(DistSq(targetZone.X, targetZone.Z, site.X, site.Z));
        return distM > def.RangeM ? ActionEvalOutcome.OutOfRange : ActionEvalOutcome.Ready;
    }

    private bool CanLaunchActionHere(in OpsActionDef def, byte side, in WarPoolView pool, bool hasPool,
        in WarZoneView targetZone, bool hasTarget, bool spaceDenied, bool enemyHasSat, OpsService svc, float gameTime) =>
        EvaluateActionCore(in def, side, in pool, hasPool, in targetZone, hasTarget, spaceDenied, enemyHasSat, svc, gameTime,
            out _, out _, out _, out _, out _) == ActionEvalOutcome.Ready;

    private void EvalActionStatus(in OpsActionDef def, byte side, in WarPoolView pool, bool hasPool,
        in WarZoneView targetZone, bool hasTarget, bool spaceDenied, bool enemyHasSat, OpsService svc, float gameTime, bool needTargetLine,
        out bool canArm, out bool canLaunchHere, out bool isActive, out bool isBusy, out bool isCooldown,
        out float fill01, out AvState state, out string readinessTag, out string targetLine)
    {
        canArm = canLaunchHere = isActive = isBusy = isCooldown = false;
        fill01 = 0f;
        targetLine = string.Empty;

        ActionEvalOutcome outcome = EvaluateActionCore(in def, side, in pool, hasPool, in targetZone, hasTarget,
            spaceDenied, enemyHasSat, svc, gameTime, out WarOpsSiteView site, out float activeRem, out float cdRem, out float effCost, out float distM);

        switch (outcome)
        {
            case ActionEvalOutcome.NoSide:
                state = AvState.Inert; readinessTag = "STANDBY";
                if (needTargetLine) targetLine = "Awaiting faction assignment";
                return;
            case ActionEvalOutcome.SiteDown:
            case ActionEvalOutcome.PadDown:
                state = AvState.Danger; readinessTag = "SITE DOWN";
                if (needTargetLine) targetLine = outcome == ActionEvalOutcome.PadDown ? "Launch Pad uplink offline" : CleanSiteName(def.RequiredSite) + " offline — rebuild required";
                return;
            case ActionEvalOutcome.SpaceDenied:
                state = AvState.Danger; readinessTag = "DENIED";
                if (needTargetLine) targetLine = "Space recon denied by hostile ASAT";
                return;
            case ActionEvalOutcome.Active:
            case ActionEvalOutcome.Busy:
            {
                bool thisRunning = outcome == ActionEvalOutcome.Active;
                isActive = thisRunning;
                isBusy = !thisRunning;
                state = thisRunning ? AvState.Caution : AvState.Inert;
                string remTxt = activeRem > 0.5f ? " " + Mathf.CeilToInt(activeRem).ToString(CultureInfo.InvariantCulture) + "S" : string.Empty;
                readinessTag = (thisRunning ? "ACT" : "BUSY") + remTxt;
                fill01 = thisRunning ? (activeRem > 0.5f && def.DurationS > 0f ? Mathf.Clamp01(activeRem / def.DurationS) : 1f) : 0f;
                if (needTargetLine) targetLine = CleanSiteName(def.RequiredSite) + " executing " + (string.IsNullOrEmpty(site.ActiveActionLabel) ? "mission" : site.ActiveActionLabel.ToUpperInvariant());
                return;
            }
            case ActionEvalOutcome.Cooldown:
                isCooldown = true; state = AvState.Caution;
                readinessTag = "CD " + Mathf.CeilToInt(cdRem).ToString(CultureInfo.InvariantCulture) + "S";
                fill01 = def.CooldownS > 0f ? Mathf.Clamp01(1f - cdRem / def.CooldownS) : 0f;
                if (needTargetLine) targetLine = CleanSiteName(def.RequiredSite) + " cooling down";
                return;
            case ActionEvalOutcome.NoEnemySat:
                state = AvState.Inert; readinessTag = "NO SAT"; fill01 = 1f;
                if (needTargetLine) targetLine = "No hostile satellite currently in orbit";
                return;
            case ActionEvalOutcome.InsufficientPool:
            {
                int need = Mathf.CeilToInt(effCost);
                state = AvState.Caution; readinessTag = "NEED " + need.ToString(CultureInfo.InvariantCulture) + "P";
                fill01 = Mathf.Clamp01(pool.Balance / Mathf.Max(1f, effCost));
                if (needTargetLine) targetLine = "Insufficient Pool (" + Mathf.FloorToInt(pool.Balance).ToString(CultureInfo.InvariantCulture) + "/" + need + "P)";
                return;
            }
            case ActionEvalOutcome.NoTarget:
                canArm = true; fill01 = 1f; state = AvState.Caution; readinessTag = "NO TARGET";
                if (needTargetLine) targetLine = "Select a target zone or click map";
                return;
            case ActionEvalOutcome.OutOfRange:
                canArm = true; fill01 = 1f; state = AvState.Caution; readinessTag = "OUT RANGE";
                if (needTargetLine)
                {
                    string zName = ZoneTitle(in targetZone);
                    string distStr = (distM / 1000f).ToString("0.0", CultureInfo.InvariantCulture);
                    targetLine = zName + " · " + distStr + "/" + (def.RangeM / 1000f).ToString("0", CultureInfo.InvariantCulture) + " KM (ARM & CLICK MAP)";
                }
                return;
            default:
                canArm = true; canLaunchHere = true; fill01 = 1f; state = AvState.Ready; readinessTag = "READY";
                if (needTargetLine)
                {
                    string zName = ZoneTitle(in targetZone);
                    string distStr = (distM / 1000f).ToString("0.0", CultureInfo.InvariantCulture);
                    targetLine = zName + " · IN RANGE (" + distStr + " KM)";
                }
                return;
        }
    }

    private int CountReadyActions(byte side, in WarPoolView pool, bool hasPool,
        in WarZoneView targetZone, bool hasTarget, bool spaceDenied, bool enemyHasSat, OpsService svc, float gameTime)
    {
        if (side == 0) return 0;
        int ready = 0;
        IReadOnlyList<OpsActionDef> all = OpsDefinitions.AllActions;
        for (int i = 0; i < all.Count; i++)
        {
            OpsActionDef def = all[i];
            if (CanLaunchActionHere(in def, side, in pool, hasPool, in targetZone, hasTarget, spaceDenied, enemyHasSat, svc, gameTime))
                ready++;
        }
        return ready;
    }

    private void UpdateFooter(bool warUp, byte side, in WarPoolView pool, bool hasPool, int poolBal,
        in WarZoneView targetZone, bool hasTarget, int aliveSites, int totalSites,
        bool spaceDenied, bool enemyHasSat, OpsService svc, float gameTime)
    {
        if (hasArmedAction && OpsDefinitions.TryGetAction(armedActionId, out OpsActionDef armedDef))
        {
            Console.Footer.SetOrders(null);
            float effCost = EffectiveActionCost(side, armedDef.Cost);
            int costInt = Mathf.RoundToInt(effCost);
            string tgt = hasTarget ? ZoneTitle(in targetZone) : "NO TARGET";
            string delta = hasPool ? "-" + costInt + "P (" + poolBal + "->" + Mathf.RoundToInt(pool.Balance - effCost) + "P)" : "-" + costInt + "P";
            bool canLaunchHere = CanLaunchActionHere(in armedDef, side, in pool, hasPool, in targetZone, hasTarget, spaceDenied, enemyHasSat, svc, gameTime);
            string hint = canLaunchHere ? "CLICK LAUNCH OR MAP TO FIRE · RMB/ESC CANCEL" : "TARGET OUT OF RANGE · CLICK IN-RANGE ZONE ON MAP · RMB/ESC CANCEL";
            Console.Footer.Set("ARMED: " + armedDef.Label + " · TGT: " + tgt + " · " + delta + "\n" + hint, canLaunchHere ? AvState.Caution : AvState.Danger);
            return;
        }
        if (mapPickOnlyMode)
        {
            Console.Footer.SetOrders(null);
            Console.Footer.Set("MAP PICK ACTIVE · CLICK ZONE ON MAP TO TARGET · RMB/ESC CANCEL", AvState.Caution);
            return;
        }

        Console.Orders(Console.CurrentPage, TabOrders[Mathf.Clamp(Console.CurrentPage, 0, TabOrders.Length - 1)]);
        if (!warUp || side == 0) { Console.Footer.Set("OPS STANDBY · AWAITING ACTIVE THEATER", AvState.Inert); return; }
        Console.Footer.Set(aliveSites + "/" + totalSites + " SITES UP · TGT: " + (hasTarget ? ZoneTitle(in targetZone) : "NO TARGET") + " · SELECT ACTION TO ARM",
            aliveSites > 0 ? AvState.Ready : AvState.Caution);
    }

    private void OnActionClicked(WarOpsActionId id)
    {
        if (hasArmedAction && armedActionId == id) LaunchArmedOnSelectedZone();
        else ArmAction(id);
    }

    private void ArmAction(WarOpsActionId id)
    {
        if (!WarState.Available || WarState.LocalSide == 0) return;
        hasArmedAction = true; armedActionId = id; mapPickOnlyMode = false;
        string prompt = OpsDefinitions.TryGetAction(id, out OpsActionDef def) ? "ARMED: " + def.Label + " · CLICK MAP ZONE" : "ARMED OPS · CLICK MAP ZONE";
        MapPicker.TryArm(MapPicker.Support, MapPicker.GestureRight, prompt);
        AvUiSound.Play(AvUiCue.Engage);
        Refresh();
    }

    private void DisarmActionWithSound() { CancelArmedAndPick(playSound: true); Refresh(); }

    private void CancelArmedAndPick(bool playSound)
    {
        bool wasAny = hasArmedAction || mapPickOnlyMode;
        hasArmedAction = mapPickOnlyMode = leftPickDown = rightPickDown = false;
        armedActionId = default;
        DisarmMapPicker();
        if (playSound && wasAny) AvUiSound.Play(AvUiCue.Release);
    }

    private void ToggleMapPickOnly()
    {
        if (mapPickOnlyMode) CancelArmedAndPick(playSound: true);
        else
        {
            hasArmedAction = false; armedActionId = default; mapPickOnlyMode = true;
            MapPicker.TryArm(MapPicker.Support, MapPicker.GestureRight, "OPS TARGET · CLICK MAP ZONE");
            AvUiSound.Play(AvUiCue.Engage);
        }
        Refresh();
    }

    private void CyclePrevTargetZone() => CycleTargetZone(-1);
    private void CycleNextTargetZone() => CycleTargetZone(1);

    private void OnFiresSiteClicked()
    {
        if (hasBoundFiresSite) OnSiteActionClicked(in boundFiresSite);
    }

    private void OnFiresTileClicked(int index)
    {
        if ((uint)index < (uint)FiresActions.Length) OnActionClicked(FiresActions[index]);
    }

    private void OnDomainSiteFocused(int slotId)
    {
        if ((uint)slotId < (uint)boundDomainSites.Length && hasBoundDomainSite[slotId])
            FocusSite(in boundDomainSites[slotId]);
    }

    private void OnDomainSiteActionClicked(int slotId)
    {
        if ((uint)slotId < (uint)boundDomainSites.Length && hasBoundDomainSite[slotId])
            OnSiteActionClicked(in boundDomainSites[slotId]);
    }

    private void OnDomainActionClicked(int slotId)
    {
        int tab = slotId / ActionsPerDomain;
        int idx = slotId % ActionsPerDomain;
        if ((uint)tab < (uint)TabCount && (uint)idx < (uint)ActionsPerDomain)
            OnActionClicked(DomainActions[tab, idx]);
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

    private void FocusSelectedZone()
    {
        if (TryGetSelectedZone(out WarZoneView z)) { CommandOverlayState.MapProjection.Focus(z.X, z.Z); AvUiSound.Play(AvUiCue.Press); }
        else AvUiSound.Play(AvUiCue.Caution);
    }

    private void LaunchArmedOnSelectedZone()
    {
        if (!hasArmedAction || !TryGetSelectedZone(out WarZoneView zone)) { AvUiSound.Play(AvUiCue.Caution); return; }
        ExecuteArmedOnZone(in zone);
    }

    private void ExecuteArmedOnZone(in WarZoneView zone)
    {
        byte side = WarState.LocalSide;
        if (!WarState.Available || side == 0 || !hasArmedAction) { AvUiSound.Play(AvUiCue.Caution); return; }
        WarOpsResult res = WarState.CallOpsAction(side, armedActionId, zone.Id, 0, 0, zone.X, zone.Z);
        AvUiSound.Play(res.Accepted ? AvUiCue.Confirm : AvUiCue.Caution);
        if (res.Accepted) { CancelArmedAndPick(playSound: false); lastOpsRev = -1; }
        Refresh();
    }

    private void TickMapInteractions()
    {
        if (!hasArmedAction && !mapPickOnlyMode) { leftPickDown = rightPickDown = false; return; }
        if (Input.GetKeyDown(KeyCode.Escape)) { DisarmActionWithSound(); return; }
        if (MapPicker.IsBusy && !MapPicker.IsOwner(MapPicker.Support)) { leftPickDown = rightPickDown = false; return; }

        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null || !DynamicMap.mapMaximized || map.mapBackground == null) return;

        if (Input.GetMouseButtonDown(1)) { rightPickPos = Input.mousePosition; rightPickDown = IsPointerOverMap(map, rightPickPos); }
        if (rightPickDown && Input.GetMouseButtonUp(1))
        {
            rightPickDown = false;
            if (IsClick(rightPickPos, Input.mousePosition) && IsPointerOverMap(map, Input.mousePosition)) { DisarmActionWithSound(); return; }
        }

        if (Input.GetMouseButtonDown(0)) { leftPickPos = Input.mousePosition; leftPickDown = IsPointerOverMap(map, leftPickPos); }
        if (leftPickDown && Input.GetMouseButtonUp(0))
        {
            leftPickDown = false;
            if (IsClick(leftPickPos, Input.mousePosition) && IsPointerOverMap(map, Input.mousePosition) &&
                map.TryGetCursorCoordinates(out GlobalPosition worldPos) && TryFindNearestZone(worldPos.x, worldPos.z, out WarZoneView clickedZone))
            {
                selectedZoneId = clickedZone.Id;
                if (hasArmedAction) ExecuteArmedOnZone(in clickedZone);
                else { mapPickOnlyMode = false; DisarmMapPicker(); AvUiSound.Play(AvUiCue.Confirm); Refresh(); }
            }
        }
    }

    private bool TryFindNearestZone(float wx, float wz, out WarZoneView zone)
    {
        zone = default;
        if (targetZones.Count == 0) return false;
        float bestD2 = float.MaxValue;
        for (int i = 0; i < targetZones.Count; i++)
        {
            float d2 = DistSq(wx, wz, targetZones[i].X, targetZones[i].Z);
            if (d2 < bestD2) { bestD2 = d2; zone = targetZones[i]; }
        }
        return bestD2 < float.MaxValue;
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

    private static bool IsClick(Vector2 a, Vector2 b) => (b - a).sqrMagnitude <= ClickDragThresholdPx * ClickDragThresholdPx;
    private static void DisarmMapPicker() => MapPicker.Disarm(MapPicker.Support);

    private bool TryPickBestSiteOfKind(WarOpsSiteKind kind, byte side, out WarOpsSiteView best)
    {
        best = default;
        bool found = false;
        for (int i = 0; i < sideSites.Count; i++)
        {
            WarOpsSiteView s = sideSites[i];
            if (s.Side == side && s.Kind == kind && (!found || (s.Alive && !best.Alive) || (s.Alive == best.Alive && s.Health01 > best.Health01)))
            { best = s; found = true; }
        }
        return found;
    }

    private static bool HasAliveEnemySite(WarOpsSiteKind kind, byte localSide)
    {
        IReadOnlyList<WarOpsSiteView> all = WarState.OpsSites;
        for (int i = 0; i < all.Count; i++)
            if (all[i].Alive && all[i].Side != 0 && all[i].Side != localSide && all[i].Kind == kind) return true;
        return false;
    }

    private static bool HasActiveSpaceDenial(IReadOnlyList<WarEffectView> effects, byte side, float gameTime)
    {
        if (effects == null || side == 0) return false;
        for (int i = 0; i < effects.Count; i++)
        {
            WarEffectView e = effects[i];
            if (e.TargetKind == WarEffectTargetKind.Side && e.TargetId == side &&
                string.Equals(e.Label, "asat_launch", StringComparison.Ordinal) &&
                (e.UntilGameTime <= 0f || gameTime < e.UntilGameTime)) return true;
        }
        return false;
    }

    private float ClosestSiteDistanceKm(in WarZoneView z)
    {
        float bestD2 = float.MaxValue;
        for (int i = 0; i < sideSites.Count; i++)
            if (sideSites[i].Alive) { float d2 = DistSq(z.X, z.Z, sideSites[i].X, sideSites[i].Z); if (d2 < bestD2) bestD2 = d2; }
        return bestD2 < float.MaxValue ? Mathf.Sqrt(bestD2) / 1000f : -1f;
    }

    private static float DistSq(float ax, float az, float bx, float bz) { float dx = ax - bx, dz = az - bz; return dx * dx + dz * dz; }
    private static string ZoneTitle(in WarZoneView z) => string.IsNullOrEmpty(z.Name) ? "ZONE " + z.Id : z.Name.ToUpperInvariant();
    private static string ResolveZoneShort(int zoneId) => zoneId > 0 && WarState.TryGetZone(zoneId, out WarZoneView z) && !string.IsNullOrEmpty(z.Name) ? z.Name.ToUpperInvariant() : "FRONT";
    private static float EffectiveActionCost(byte side, float baseCost) =>
        OpsDefinitions.EffectiveCost(baseCost, side != 0 ? WarState.GetOpsCostFactor(side) : 1f);

    private static string FormatSec(float remS, float fallbackS) => Mathf.CeilToInt(remS >= 0f ? remS : fallbackS).ToString(CultureInfo.InvariantCulture) + "S";

    private static void FocusSite(in WarOpsSiteView site)
    {
        if (CommandOverlayState.MapProjection.Focus(site.X, site.Z)) AvUiSound.Play(AvUiCue.Press);
        else AvUiSound.Play(AvUiCue.Caution);
    }

    private void OnSiteActionClicked(in WarOpsSiteView site)
    {
        if (site.Alive) { FocusSite(in site); return; }
        OpsService svc = OpsService.Active;
        if (svc != null && svc.RequestPriorityRebuild(site.Id)) { priorityOrderedSiteIds.Add(site.Id); AvUiSound.Play(AvUiCue.Confirm); }
        else
        {
            AvUiSound.Play(AvUiCue.Caution);
            int rebuildCostInt = Mathf.RoundToInt(EffectiveActionCost(site.Side, OpsService.PriorityRebuildPoolCost));
            if (HudBus.Bound) HudBus.Notice("support", HudTone.Caution, "PRIORITY REBUILD UNAVAILABLE (NEED " + rebuildCostInt + "P)", null);
        }
        lastOpsRev = -1;
        Refresh();
    }

    private static string CleanSiteName(WarOpsSiteKind kind) => kind switch
    {
        WarOpsSiteKind.Artillery => "ARTILLERY",
        WarOpsSiteKind.LaunchPad => "LAUNCH PAD",
        WarOpsSiteKind.Satellite => "ORBITAL SAT",
        WarOpsSiteKind.EwTruck => "EW TRUCK",
        WarOpsSiteKind.DataCenter => "DATA CENTER",
        WarOpsSiteKind.SofCamp => "SOF CAMP",
        _ => "OPS SITE",
    };

    private static AvIcon SiteIcon(WarOpsSiteKind kind) => kind switch
    {
        WarOpsSiteKind.Artillery => AvIcon.Bomb,
        WarOpsSiteKind.LaunchPad => AvIcon.Rocket,
        WarOpsSiteKind.Satellite => AvIcon.Satellite,
        WarOpsSiteKind.EwTruck => AvIcon.Radar2,
        WarOpsSiteKind.DataCenter => AvIcon.Database,
        WarOpsSiteKind.SofCamp => AvIcon.Crosshair,
        _ => AvIcon.CallDown,
    };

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
