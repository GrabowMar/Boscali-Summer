using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Presentation;

namespace BoscaliSummer.Features.Command.Runtime;

/// <summary>
/// Streamlined RTS Sector & Army Group map controller (no floating toolbar, no separate raycast canvas,
/// no tool-mode lock-in, no Alpha1-9 hotkey hijacking).
/// Handles lightweight screen-space hit-testing for left-click / box-drag selection and registers
/// context-aware RTS verbs inside <see cref="MapContextCard"/> on right-click.
/// </summary>
[DefaultExecutionOrder(150)]
internal sealed class SectorMapController : MonoBehaviour, ISceneService
{
    private const string ContextKey = "boscali.sector.context";
    private const float GroupHitRadiusPx = 16f;
    private const float SectorBadgeRadiusPx = 28f;
    private const float ZoneFallbackRadiusM = 3500f;
    private const float SectorDoubleClickSeconds = 0.30f;

    private struct GroupHit
    {
        public int GroupId;
        public WarGroupTemplate Template;
        public float ScreenX;
        public float ScreenY;
        public float WorldX;
        public float WorldZ;
    }

    private struct SectorHit
    {
        public int SectorId;
        public float ScreenX;
        public float ScreenY;
        public float WorldX;
        public float WorldZ;
    }

    private static readonly List<int> idScratch = new List<int>(16);
    private static readonly List<int> pickScratch = new List<int>(16);
    private static readonly List<MapMenuRow> wingRowScratch = new List<MapMenuRow>(4);
    private static readonly List<MapMenuAction> wingActionScratch = new List<MapMenuAction>(8);
    private static readonly MapContextCardVisual reusableVisual = new MapContextCardVisual();

    internal static SectorMapController Active { get; private set; }

    private readonly List<GroupHit> groupHits = new List<GroupHit>(64);
    private readonly List<SectorHit> sectorHits = new List<SectorHit>(24);

    private bool registered;
    private bool localSeated;
    private bool localCanCommand;
    private byte localSide;
    private int cacheFrame = -1;
    private float lastSectorClickTime = -1f;
    private int lastSectorClickId;
    private Vector2 lastSectorClickScreen;

    internal static bool LocalSeated => Active != null && Active.localSeated;
    internal static bool LocalCanCommand => Active != null && Active.localCanCommand;
    internal static byte LocalSide => Active != null ? Active.localSide : (byte)0;

    internal static bool IsOverUiChrome(Vector2 screenPoint)
    {
        if (MapUiPointer.WindowHoldsMouse()) return true;
        if (MfdPanelDock.ContainsScreenPoint(screenPoint)) return true;
        if (MapControlRects.OverRects(screenPoint)) return true;
        if (MapSelectionDeck.Contains(screenPoint)) return true;
        if (MfdMapOrbitControls.Contains(screenPoint)) return true;
        if (MfdMapInteractions.ContainsMenu(screenPoint)) return true;
        return MfdRail.TryGetRail(out RectTransform rail) && MapUiPointer.Contains(rail, screenPoint);
    }

    internal static bool TryHandleLeftClick(DynamicMap map, Vector2 screen, bool shiftHeld, bool doubleClick)
    {
        if (Active == null || map == null || !WarState.Available || Active.localSide == 0) return false;
        if (UnitControlState.IsFireControlMapActive || MapPicker.IsBusy) return false;
        Active.EnsureHitCache(map);

        int groupId = Active.PickGroupScreen(screen, out WarGroupTemplate template);
        if (groupId > 0)
        {
            if (doubleClick)
            {
                pickScratch.Clear();
                for (int i = 0; i < Active.groupHits.Count; i++)
                    if (Active.groupHits[i].Template == template)
                        pickScratch.Add(Active.groupHits[i].GroupId);
                CommandOverlayState.SetSelectedGroups(pickScratch);
                MfdMapInteractions.Echo(pickScratch.Count.ToString(CultureInfo.InvariantCulture) + " GROUPS SELECTED");
            }
            else if (shiftHeld)
            {
                CommandOverlayState.ToggleSelectedGroup(groupId);
            }
            else
            {
                CommandOverlayState.SetSelectedGroup(groupId);
            }
            return true;
        }

        int sectorId = Active.PickSectorScreen(screen);
        if (sectorId > 0)
        {
            float now = Time.unscaledTime;
            bool sectorDbl = doubleClick || (
                Active.lastSectorClickId == sectorId &&
                now - Active.lastSectorClickTime <= SectorDoubleClickSeconds &&
                MapTool.IsClick(Active.lastSectorClickScreen, screen));
            Active.lastSectorClickId = sectorDbl ? 0 : sectorId;
            Active.lastSectorClickTime = sectorDbl ? -1f : now;
            Active.lastSectorClickScreen = screen;

            CommandOverlayState.SetSelectedSector(sectorId);
            WarSnapshotView snap = WarState.ViewerSnapshot;
            if (snap.TryGetSector(sectorId, out WarSectorView sec))
            {
                if (sectorDbl)
                {
                    MapFocus.To(sec.CenterX, sec.CenterZ, true);
                    MfdMapInteractions.Echo(sec.Name.ToUpperInvariant());
                    return true;
                }
                MfdMapInteractions.Echo(sec.Name.ToUpperInvariant());
            }
            return false; // Allow vanilla unit/airbase icons directly on top to remain clickable.
        }

        return false;
    }

    internal static bool HasHitAt(DynamicMap map, Vector2 screen)
    {
        if (Active == null || map == null || !WarState.Available || Active.localSide == 0) return false;
        Active.EnsureHitCache(map);
        return Active.PickGroupScreen(screen, out _) > 0;
    }

    internal static bool HasSectorAt(DynamicMap map, Vector2 screen)
    {
        if (Active == null || map == null || !WarState.Available || Active.localSide == 0) return false;
        Active.EnsureHitCache(map);
        return Active.PickSectorScreen(screen) > 0;
    }

    internal static int HoverGroup(DynamicMap map, Vector2 screen)
    {
        if (Active == null || map == null || !WarState.Available || Active.localSide == 0) return 0;
        Active.EnsureHitCache(map);
        return Active.PickGroupScreen(screen, out _);
    }

    internal static bool TryGetHoveredGroupSummary(out string name, out int alive, out int max)
    {
        name = null;
        alive = 0;
        max = 0;
        if (Active == null || !WarState.Available || Active.localSide == 0) return false;
        int id = CommandOverlayState.HoveredGroupId;
        if (id <= 0) return false;
        WarSnapshotView snap = WarState.ViewerSnapshot;
        if (!TryFindGroup(in snap, id, out WarGroupView g) || g.AliveCount <= 0) return false;
        name = string.IsNullOrEmpty(g.Name) ? TemplateShort(g.Template) : g.Name.ToUpperInvariant();
        alive = g.AliveCount;
        max = g.MaxCount;
        return true;
    }

    internal static bool TryGetHoveredSectorSummary(
        out int sectorId,
        out string name,
        out int cashPerMin,
        out bool ours,
        out bool hasSelectedGroups)
    {
        sectorId = 0;
        name = null;
        cashPerMin = 0;
        ours = false;
        hasSelectedGroups = false;
        if (Active == null || !WarState.Available || Active.localSide == 0) return false;
        int id = CommandOverlayState.HoveredSectorId;
        if (id <= 0) return false;
        WarSnapshotView snap = WarState.ViewerSnapshot;
        if (!snap.TryGetSector(id, out WarSectorView s)) return false;
        sectorId = id;
        name = string.IsNullOrEmpty(s.Name) ? s.Code : s.Name.ToUpperInvariant();
        cashPerMin = s.CashPerMin;
        ours = s.Owner == Active.localSide;
        hasSelectedGroups = Active.localCanCommand && CommandOverlayState.SelectedGroupIds.Count > 0;
        return true;
    }

    internal static bool TryQuickDispatch(DynamicMap map, GlobalPosition ground)
    {
        if (Active == null || map == null || !WarState.Available || Active.localSide == 0 || !Active.localCanCommand)
            return false;
        if (CommandOverlayState.SelectedGroupIds.Count == 0) return false;
        WarSnapshotView snap = WarState.ViewerSnapshot;
        Active.CollectSelectedFriendlyGroups(in snap, idScratch);
        if (idScratch.Count == 0) return false;
        int sectorId = ResolveSectorAtWorld(in snap, ground.x, ground.z, map.HQ);
        if (sectorId <= 0 || !snap.TryGetSector(sectorId, out WarSectorView s)) return false;
        bool ours = s.Owner == Active.localSide;
        WarSectorOrderKind order = ours ? WarSectorOrderKind.Garrison : WarSectorOrderKind.Attack;
        string prefix = "GROUP";
        if (TryFindGroup(in snap, idScratch[0], out WarGroupView first))
            prefix = idScratch.Count == 1 ? first.Name.ToUpperInvariant() : idScratch.Count.ToString(CultureInfo.InvariantCulture) + " GRP";
        string label = prefix + " -> " + (ours ? "GARRISON " : "ATTACK ") + s.Name.ToUpperInvariant();
        Active.SendOrder(idScratch.ToArray(), s, order, label);
        return true;
    }

    internal static bool TryBuildVisualSectorCard(
        DynamicMap map,
        GlobalPosition ground,
        List<MapContextActionItem> footerActions,
        Action closeCard,
        out MapContextCardVisual visual)
    {
        visual = null;
        if (Active == null || !WarState.Available || Active.localSide == 0) return false;
        WarSnapshotView snap = WarState.ViewerSnapshot;
        byte side = Active.localSide;
        int sectorId = ResolveSectorAtWorld(in snap, ground.x, ground.z, map != null ? map.HQ : null);
        if (sectorId <= 0 || !snap.TryGetSector(sectorId, out WarSectorView s)) return false;

        Color ink = AvStyleHost.FuiColor("ink", AvTheme.TextPrimary);
        Color friendly = AvStyleHost.FuiColor("friendly", AvTheme.Friendly);
        Color hostile = AvStyleHost.FuiColor("danger", AvTheme.Alert);
        Color caution = AvStyleHost.FuiColor("caution", AvTheme.Warning);
        Color ready = AvStyleHost.FuiColor("ready", AvTheme.Accent);
        Color picked = AvStyleHost.FuiColor("picked", AvTheme.Picked);
        Color muted = AvStyleHost.FuiColor("ink-muted", AvTheme.Dim);

        bool ours = s.Owner == side;
        bool isFort = s.AnchorKind == WarSectorAnchorKind.Fortress;
        bool fortIntact = isFort && s.FortressIntact;
        bool cut = s.UnderInterdiction || (s.Owner != 0 && s.Supply01 <= 0.10f);
        int supPct = Mathf.RoundToInt(Mathf.Clamp01(s.Supply01) * 100f);
        int capPct = Mathf.RoundToInt(Mathf.Clamp01(s.CaptureProgress01) * 100f);

        reusableVisual.Clear();
        visual = reusableVisual;
        visual.AnchorIcon = isFort ? (fortIntact ? AvIcon.ShieldLock : AvIcon.Shield) : AvIcon.Runway;
        visual.Title = string.IsNullOrEmpty(s.Name) ? s.Code : s.Name.ToUpperInvariant();
        visual.Tone = s.Owner == 0 ? muted : ours ? friendly : hostile;

        if (s.IsContested)
        {
            visual.StatusPill = capPct <= 0 ? "CLASH" : "CONT " + capPct.ToString(CultureInfo.InvariantCulture) + "%";
            visual.StatusPillColor = caution;
        }
        else if (cut)
        {
            visual.StatusPill = "CUT";
            visual.StatusPillColor = hostile;
        }
        else if (!string.IsNullOrEmpty(s.BonusTag))
        {
            visual.StatusPill = s.BonusTag;
            visual.StatusPillColor = ours ? friendly : picked;
        }

        string distPart = string.Empty;
        float agl = 1000f;
        if (GameManager.GetLocalAircraft(out Aircraft aircraft) && aircraft != null && !aircraft.disabled)
        {
            GlobalPosition own = aircraft.GlobalPosition();
            int km = Mathf.RoundToInt(Vector2.Distance(new Vector2(own.x, own.z), new Vector2(s.CenterX, s.CenterZ)) * 0.001f);
            distPart = km.ToString(CultureInfo.InvariantCulture) + " KM - ";
            agl = Mathf.Max(0f, aircraft.radarAlt);
        }
        string anchorShort = isFort
            ? (fortIntact ? MfdStrings.StrPanel.AnchorFortressIntact + " +35% DEF" : FormatBreachedShort(s.FortressRebuildSec))
            : MfdStrings.StrPanel.AnchorAirfield + (s.AirbaseCount > 0 ? " (" + s.AirbaseCount.ToString(CultureInfo.InvariantCulture) + ")" : string.Empty);
        visual.Subline = distPart + anchorShort;

        visual.BarValue01 = s.IsContested ? Mathf.Clamp01(s.CaptureProgress01) : Mathf.Clamp01(s.Supply01);
        visual.BarColor = s.IsContested ? caution : cut ? hostile : ours ? ready : friendly;

        // Non-zero icon chips only (strictly omit zeros).
        if (s.CashPerMin > 0)
            visual.Chips.Add(new MapContextChip(AvIcon.Coins, "+$" + s.CashPerMin.ToString(CultureInfo.InvariantCulture) + "M", ours ? ready : picked));
        if (isFort)
            visual.Chips.Add(new MapContextChip(fortIntact ? AvIcon.ShieldLock : AvIcon.Shield, fortIntact ? "+35%" : "DOWN", fortIntact ? friendly : caution));
        else if (s.AirbaseCount > 0)
            visual.Chips.Add(new MapContextChip(AvIcon.Runway, s.AirbaseCount.ToString(CultureInfo.InvariantCulture), ink));
        int fac = s.FactoryIntact > 0 ? s.FactoryIntact : s.FactoryCount;
        if (fac > 0)
            visual.Chips.Add(new MapContextChip(AvIcon.BuildingFactory, fac.ToString(CultureInfo.InvariantCulture), ink));
        if (s.Fuel > 0)
            visual.Chips.Add(new MapContextChip(AvIcon.Fuel, s.Fuel.ToString(CultureInfo.InvariantCulture), AvStyleHost.FuiColor("caution", AvTheme.Warning)));
        if (s.Munitions > 0)
            visual.Chips.Add(new MapContextChip(AvIcon.Bomb, s.Munitions.ToString(CultureInfo.InvariantCulture), hostile));
        if (s.Components > 0)
            visual.Chips.Add(new MapContextChip(AvIcon.Modules, s.Components.ToString(CultureInfo.InvariantCulture), friendly));
        if (s.Nuclear > 0)
            visual.Chips.Add(new MapContextChip(AvIcon.Bolt, s.Nuclear.ToString(CultureInfo.InvariantCulture), picked));
        if (s.ManpowerPerMin > 0)
            visual.Chips.Add(new MapContextChip(AvIcon.UsersGroup, "+" + s.ManpowerPerMin.ToString(CultureInfo.InvariantCulture), ink));

        FactionHQ hq = map != null ? map.HQ : null;
        ThreatPictureService picture = ThreatPictureService.Active;
        if (hq != null && picture != null && picture.IsReady(hq.GetInstanceID()) &&
            picture.TryGetCoverage(hq.GetInstanceID(), s.CenterX, s.CenterZ, agl, out _, out int rings) && rings > 0)
        {
            visual.Chips.Add(new MapContextChip(AvIcon.Sam, rings.ToString(CultureInfo.InvariantCulture), hostile));
        }

        // Valid-only actions.
        bool hasContract = TryFindOfferedContract(in snap, side, s.Id, out WarContractView offered);
        int contractId = offered.Id;
        int contractPay = offered.Money;
        bool contractUsedAsHero = false;
        WarSectorView targetSector = s;
        Action WrapClose(Action a) => () => { closeCard?.Invoke(); a?.Invoke(); };

        if (!Active.localCanCommand)
        {
            wingRowScratch.Clear();
            wingActionScratch.Clear();
            if (WingRosterState.MapMenu.Available)
                WingRosterState.MapMenu.Fill(null, ground, wingRowScratch, wingActionScratch);

            WarSeatView seat = WarState.GetSeat(side);
            bool seatOpen = !seat.HasPlayerSeat && seat.LocalCanTake && (!seat.SeatLocked || seat.CanAppointSeat);
            int wingConsumed = 0;

            if (hasContract)
            {
                contractUsedAsHero = true;
                visual.HasHero = true;
                visual.Hero = new MapContextActionItem(
                    MfdStrings.StrPanel.AcceptSortieShort + " $" + contractPay.ToString(CultureInfo.InvariantCulture) + "M",
                    AvIcon.Clipboard, picked, true,
                    WrapClose(() => EchoResult(WarState.AcceptContract(contractId), "CONTRACT ACCEPTED")));
            }
            else if (seatOpen)
            {
                visual.HasHero = true;
                visual.Hero = new MapContextActionItem(
                    MfdStrings.StrPanel.TakeCommandShort,
                    AvIcon.Crown, AvStyleHost.FuiColor("select", AvTheme.Accent), true,
                    WrapClose(() => EchoResult(WarState.TakeSeat(), "YOU COMMAND")));
            }
            else if (wingActionScratch.Count > 0 && wingActionScratch[0].Invoke != null)
            {
                MapMenuAction topWing = wingActionScratch[0];
                wingConsumed = 1;
                visual.HasHero = true;
                visual.Hero = new MapContextActionItem(topWing.Label, topWing.Icon, friendly, true, WrapClose(topWing.Invoke));
            }

            if (contractUsedAsHero && seatOpen && visual.Secondary.Count < 6)
            {
                visual.Secondary.Add(new MapContextActionItem(
                    MfdStrings.StrPanel.TakeCommandShort,
                    AvIcon.Crown, AvStyleHost.FuiColor("select", AvTheme.Accent), false,
                    WrapClose(() => EchoResult(WarState.TakeSeat(), "YOU COMMAND"))));
            }

            for (int i = wingConsumed; i < wingActionScratch.Count && i < wingConsumed + 3 && visual.Secondary.Count < 6; i++)
            {
                MapMenuAction wa = wingActionScratch[i];
                if (string.IsNullOrEmpty(wa.Label) || wa.Invoke == null) continue;
                visual.Secondary.Add(new MapContextActionItem(wa.Label, wa.Icon, friendly, false, WrapClose(wa.Invoke)));
            }

            int selCount = map != null && map.selectedIcons != null ? map.selectedIcons.Count : 0;
            if (selCount > 0 && visual.Secondary.Count < 6)
            {
                DynamicMap clearMap = map;
                visual.Secondary.Add(new MapContextActionItem(
                    MfdStrings.Chrome.ChipClear + " (" + selCount.ToString(CultureInfo.InvariantCulture) + ")",
                    AvIcon.Trash, muted, false,
                    WrapClose(() =>
                    {
                        MfdMapInteractions.ClearSelection(clearMap);
                        MfdMapInteractions.Echo(MfdStrings.Map.SelectionCleared);
                    })));
            }
        }
        else
        {
            Active.CollectSelectedFriendlyGroups(in snap, idScratch);
            int[] selectedGroups = idScratch.Count > 0 ? idScratch.ToArray() : null;
            int nearestId = selectedGroups == null ? FindNearestReadyFriendlyGroup(in snap, side, s.CenterX, s.CenterZ) : 0;

            if (ours)
            {
                if (selectedGroups != null)
                {
                    visual.HasHero = true;
                    visual.Hero = new MapContextActionItem(
                        "GARRISON (" + selectedGroups.Length.ToString(CultureInfo.InvariantCulture) + " GRP)",
                        AvIcon.Shield, friendly, true,
                        WrapClose(() => Active.SendOrder(selectedGroups, targetSector, WarSectorOrderKind.Garrison, "GARRISON: " + targetSector.Name.ToUpperInvariant())));
                }
                else if (nearestId > 0)
                {
                    int[] one = { nearestId };
                    visual.HasHero = true;
                    visual.Hero = new MapContextActionItem(
                        MfdStrings.StrPanel.GarrisonNearest,
                        AvIcon.Shield, friendly, true,
                        WrapClose(() => Active.SendOrder(one, targetSector, WarSectorOrderKind.Garrison, "GARRISON: " + targetSector.Name.ToUpperInvariant())));
                }
                else if (hasContract)
                {
                    contractUsedAsHero = true;
                    visual.HasHero = true;
                    visual.Hero = new MapContextActionItem(
                        MfdStrings.StrPanel.AcceptSortieShort + " $" + contractPay.ToString(CultureInfo.InvariantCulture) + "M",
                        AvIcon.Clipboard, picked, true,
                        WrapClose(() => EchoResult(WarState.AcceptContract(contractId), "CONTRACT ACCEPTED")));
                }
                else
                {
                    visual.HasHero = true;
                    visual.Hero = new MapContextActionItem(MfdStrings.StrPanel.NoGroupsReady, AvIcon.Shield, muted, true, null);
                }

                // Friendly-only secondary actions.
                visual.Secondary.Add(new MapContextActionItem(
                    "Deploy", AvIcon.BuildingFactory, friendly, false,
                    WrapClose(() =>
                    {
                        CommandOverlayState.SetSelectedSector(targetSector.Id);
                        MfdColumnFold.OpenStrTab(1);
                    })));
                visual.Secondary.Add(new MapContextActionItem(
                    "Fortify", AvIcon.ShieldLock, friendly, false,
                    WrapClose(() => EchoResult(WarState.FortifySector(targetSector.Id), "FORTIFYING " + targetSector.Name.ToUpperInvariant()))));
                int genId = Active.ResolveGeneralForAssignment();
                if (genId > 0)
                {
                    visual.Secondary.Add(new MapContextActionItem(
                        "General", AvIcon.Star, picked, false,
                        WrapClose(() => EchoResult(WarState.AssignGeneral(genId, WarGeneralAttachmentKind.Sector, targetSector.Id), "GENERAL ASSIGNED"))));
                }
                if (selectedGroups != null)
                {
                    visual.Secondary.Add(new MapContextActionItem(
                        "Reserve", AvIcon.Clock, friendly, false,
                        WrapClose(() => Active.SendOrder(selectedGroups, targetSector, WarSectorOrderKind.Reserve, "RESERVE: " + targetSector.Name.ToUpperInvariant()))));
                }
            }
            else
            {
                // Hostile / neutral: NEVER expose Deploy, Fortify, Reserve, or General!
                if (selectedGroups != null)
                {
                    visual.HasHero = true;
                    visual.Hero = new MapContextActionItem(
                        "ATTACK (" + selectedGroups.Length.ToString(CultureInfo.InvariantCulture) + " GRP)",
                        AvIcon.ArrowUpRight, hostile, true,
                        WrapClose(() => Active.SendOrder(selectedGroups, targetSector, WarSectorOrderKind.Attack, "ATTACK: " + targetSector.Name.ToUpperInvariant())));
                }
                else if (nearestId > 0)
                {
                    int[] one = { nearestId };
                    visual.HasHero = true;
                    visual.Hero = new MapContextActionItem(
                        MfdStrings.StrPanel.AttackNearest,
                        AvIcon.ArrowUpRight, hostile, true,
                        WrapClose(() => Active.SendOrder(one, targetSector, WarSectorOrderKind.Attack, "ATTACK: " + targetSector.Name.ToUpperInvariant())));
                }
                else if (hasContract)
                {
                    contractUsedAsHero = true;
                    visual.HasHero = true;
                    visual.Hero = new MapContextActionItem(
                        MfdStrings.StrPanel.AcceptSortieShort + " $" + contractPay.ToString(CultureInfo.InvariantCulture) + "M",
                        AvIcon.Clipboard, picked, true,
                        WrapClose(() => EchoResult(WarState.AcceptContract(contractId), "CONTRACT ACCEPTED")));
                }
                else
                {
                    visual.HasHero = true;
                    visual.Hero = new MapContextActionItem(MfdStrings.StrPanel.NoGroupsReady, AvIcon.ArrowUpRight, muted, true, null);
                }
            }

            if (hasContract && !contractUsedAsHero)
            {
                visual.Secondary.Add(new MapContextActionItem(
                    "Contract $" + contractPay.ToString(CultureInfo.InvariantCulture) + "M",
                    AvIcon.Clipboard, picked, false,
                    WrapClose(() => EchoResult(WarState.AcceptContract(contractId), "CONTRACT ACCEPTED"))));
            }

            if (selectedGroups != null && TryFindGroup(in snap, selectedGroups[0], out WarGroupView first))
            {
                int secId = targetSector.Id;
                WarSectorOrderKind ord = first.SectorOrder;
                visual.Stances.Add(new MapContextStanceItem(
                    MfdStrings.StrPanel.StanceBal, first.Stance == WarGroupStance.Balanced,
                    WrapClose(() => EchoResult(WarState.CommandGroupsToSector(selectedGroups, secId, ord, WarGroupStance.Balanced), "BALANCED"))));
                visual.Stances.Add(new MapContextStanceItem(
                    MfdStrings.StrPanel.StanceAgg, first.Stance == WarGroupStance.Aggressive,
                    WrapClose(() => EchoResult(WarState.CommandGroupsToSector(selectedGroups, secId, ord, WarGroupStance.Aggressive), "AGGRESSIVE"))));
                visual.Stances.Add(new MapContextStanceItem(
                    MfdStrings.StrPanel.StanceDef, first.Stance == WarGroupStance.Defensive,
                    WrapClose(() => EchoResult(WarState.CommandGroupsToSector(selectedGroups, secId, ord, WarGroupStance.Defensive), "DEFENSIVE"))));
            }
        }

        if (footerActions != null)
        {
            for (int i = 0; i < footerActions.Count && visual.Footer.Count < 3; i++)
                visual.Footer.Add(footerActions[i]);
        }
        return true;
    }

    private static string FormatBreachedShort(short rebuildSec)
    {
        if (rebuildSec <= 0) return MfdStrings.StrPanel.AnchorFortressBreached;
        int mm = rebuildSec / 60;
        int ss = rebuildSec % 60;
        return MfdStrings.StrPanel.AnchorFortressBreached + " " +
               mm.ToString(CultureInfo.InvariantCulture) + ":" +
               ss.ToString("00", CultureInfo.InvariantCulture);
    }

    private static int FindNearestReadyFriendlyGroup(in WarSnapshotView snap, byte side, float tx, float tz)
    {
        WarGroupView[] groups = snap.Groups;
        if (groups == null) return 0;
        int bestIdle = 0;
        float bestIdleSq = float.MaxValue;
        int bestAny = 0;
        float bestAnySq = float.MaxValue;
        for (int i = 0; i < groups.Length; i++)
        {
            WarGroupView g = groups[i];
            if (g.Side != side || g.AliveCount <= 0) continue;
            float dx = g.X - tx;
            float dz = g.Z - tz;
            float dSq = dx * dx + dz * dz;
            if (dSq < bestAnySq) { bestAnySq = dSq; bestAny = g.Id; }
            if (g.Activity <= WarGroupActivity.Hold && dSq < bestIdleSq) { bestIdleSq = dSq; bestIdle = g.Id; }
        }
        return bestIdle > 0 ? bestIdle : bestAny;
    }

    internal static bool SelectGroupsInRegion(DynamicMap map, MapBoxMode mode, Rect region, SelectionGesture? area)
    {
        if (Active == null || map == null || !WarState.Available || Active.localSide == 0) return false;
        Active.EnsureHitCache(map);

        pickScratch.Clear();
        for (int i = 0; i < Active.groupHits.Count; i++)
        {
            GroupHit gh = Active.groupHits[i];
            if (area.HasValue)
            {
                if (!area.Value.Contains(gh.WorldX, gh.WorldZ)) continue;
            }
            else if (!region.Contains(new Vector2(gh.ScreenX, gh.ScreenY)))
            {
                continue;
            }

            if (mode == MapBoxMode.Drop && !CommandOverlayState.IsGroupSelected(gh.GroupId)) continue;
            pickScratch.Add(gh.GroupId);
        }

        if (pickScratch.Count == 0) return false;

        idScratch.Clear();
        IReadOnlyList<int> current = CommandOverlayState.SelectedGroupIds;
        if (mode == MapBoxMode.Drop)
        {
            for (int i = 0; i < current.Count; i++)
                if (!pickScratch.Contains(current[i])) idScratch.Add(current[i]);
        }
        else
        {
            bool add = area.HasValue || CommandSettings.Current?.MapLeftDragBox?.Value != true;
            if (add)
            {
                for (int i = 0; i < current.Count; i++) idScratch.Add(current[i]);
            }
            for (int i = 0; i < pickScratch.Count; i++)
                if (!idScratch.Contains(pickScratch[i])) idScratch.Add(pickScratch[i]);
        }

        CommandOverlayState.SetSelectedGroups(idScratch);
        int count = CommandOverlayState.SelectedGroupIds.Count;
        MfdMapInteractions.Echo(count == 0
            ? MfdStrings.Map.SelectionCleared
            : count.ToString(CultureInfo.InvariantCulture) + " GROUPS SELECTED");
        return true;
    }

    internal static void ClearSelection()
    {
        if (CommandOverlayState.SelectedGroupIds.Count == 0) return;
        CommandOverlayState.ClearSelectedGroups();
        MfdMapInteractions.Echo(MfdStrings.Map.SelectionCleared);
    }

    internal static bool TryPopulateReadout(
        DynamicMap map,
        Vector2 screen,
        float worldX,
        float worldZ,
        List<MapMenuRow> dest,
        out string head,
        out string sub,
        out Color tone,
        out int hitGroupId)
    {
        head = null;
        sub = null;
        tone = AvStyleHost.FuiColor("friendly", AvTheme.Friendly);
        hitGroupId = 0;

        if (Active == null || !WarState.Available || Active.localSide == 0) return false;

        WarSnapshotView snap = WarState.ViewerSnapshot;
        byte side = Active.localSide;
        Color ink = AvStyleHost.FuiColor("ink", AvTheme.TextPrimary);
        Color friendly = AvStyleHost.FuiColor("friendly", AvTheme.Friendly);
        Color hostile = AvStyleHost.FuiColor("danger", AvTheme.Alert);
        Color caution = AvStyleHost.FuiColor("caution", AvTheme.Warning);

        if (map != null)
        {
            Active.EnsureHitCache(map);
            int grpId = Active.PickGroupScreen(screen, out _);
            if (grpId > 0 && TryFindGroup(in snap, grpId, out WarGroupView g))
            {
                hitGroupId = grpId;
                head = g.Name.ToUpperInvariant();
                sub = TemplateShort(g.Template) + " / " + OrderShort(g.SectorOrder);
                tone = friendly;
                int rdy = Mathf.RoundToInt(Mathf.Clamp01(g.Readiness) * 100f);
                dest.Insert(0, new MapMenuRow
                {
                    Key = "STRENGTH",
                    Value = g.AliveCount.ToString(CultureInfo.InvariantCulture) + "/" + g.MaxCount.ToString(CultureInfo.InvariantCulture),
                    Tone = g.AliveCount * 2 < g.MaxCount ? caution : friendly,
                });
                dest.Insert(1, new MapMenuRow
                {
                    Key = "READY",
                    Value = rdy.ToString(CultureInfo.InvariantCulture) + "% / " + StanceShort(g.Stance),
                    Tone = rdy < 50 ? caution : ink,
                });
                return true;
            }
        }

        int sectorId = ResolveSectorAtWorld(in snap, worldX, worldZ, map != null ? map.HQ : null);
        if (sectorId > 0 && snap.TryGetSector(sectorId, out WarSectorView s))
        {
            head = s.Name.ToUpperInvariant();
            string ownerWord = s.Owner == 0 ? "NEUTRAL" : s.Owner == side ? "FRIENDLY" : "HOSTILE";
            int capPct = Mathf.RoundToInt(Mathf.Clamp01(s.CaptureProgress01) * 100f);
            sub = s.IsContested ? ownerWord + " - CONTESTED " + capPct.ToString(CultureInfo.InvariantCulture) + "%"
                : ownerWord + (string.IsNullOrEmpty(s.BonusTag) ? string.Empty : " - " + s.BonusTag);
            tone = s.Owner == 0 ? AvStyleHost.FuiColor("ink-muted", AvTheme.Dim) : s.Owner == side ? friendly : hostile;

            int supPct = Mathf.RoundToInt(Mathf.Clamp01(s.Supply01) * 100f);
            int plantTotal = CountBits(s.PlantMask);
            int plantUp = CountBits(s.PlantStandingMask);

            int idx = 0;
            bool ours = s.Owner == side;
            dest.Insert(idx++, new MapMenuRow
            {
                Key = "ANCHOR",
                Value = FormatAnchorLabel(in s),
                Tone = s.AnchorKind == WarSectorAnchorKind.Fortress && !s.FortressIntact ? caution : ours ? friendly : ink,
            });
            string cashVal = "+$" + s.CashPerMin.ToString(CultureInfo.InvariantCulture) + "M/m" + (ours ? string.Empty : " (ON CAP)");
            dest.Insert(idx++, new MapMenuRow
            {
                Key = "CASH",
                Value = cashVal,
                Tone = ours ? friendly : AvStyleHost.FuiColor("picked", AvTheme.Picked),
            });

            string assets = BuildAssetsLine(in s);
            if (assets.Length > 0)
            {
                dest.Insert(idx++, new MapMenuRow
                {
                    Key = "ASSETS",
                    Value = assets,
                    Tone = ink,
                });
            }

            dest.Insert(idx++, new MapMenuRow
            {
                Key = "RESOURCES",
                Value = "F:" + s.Fuel.ToString(CultureInfo.InvariantCulture) +
                        " M:" + s.Munitions.ToString(CultureInfo.InvariantCulture) +
                        " C:" + s.Components.ToString(CultureInfo.InvariantCulture) +
                        " N:" + s.Nuclear.ToString(CultureInfo.InvariantCulture),
                Tone = ink,
            });

            string bonusEffect = WarSectorArchetypeInfo.BonusSummary(s.Archetype);
            if (!string.IsNullOrEmpty(s.BonusTag) || !string.IsNullOrEmpty(bonusEffect))
            {
                string bonusVal = !string.IsNullOrEmpty(s.BonusTag) && !string.IsNullOrEmpty(bonusEffect)
                    ? s.BonusTag + " - " + bonusEffect
                    : !string.IsNullOrEmpty(s.BonusTag) ? s.BonusTag : bonusEffect;
                dest.Insert(idx++, new MapMenuRow
                {
                    Key = "BONUS",
                    Value = bonusVal,
                    Tone = friendly,
                });
            }

            dest.Insert(idx++, new MapMenuRow
            {
                Key = "SUPPLY",
                Value = s.UnderInterdiction ? supPct.ToString(CultureInfo.InvariantCulture) + "% (CUT)" : supPct.ToString(CultureInfo.InvariantCulture) + "%",
                Tone = s.UnderInterdiction || supPct <= 15 ? caution : ink,
            });
            if (plantTotal > 0)
            {
                dest.Insert(idx++, new MapMenuRow
                {
                    Key = "PLANTS",
                    Value = plantUp.ToString(CultureInfo.InvariantCulture) + "/" + plantTotal.ToString(CultureInfo.InvariantCulture) + " UP",
                    Tone = plantUp < plantTotal ? caution : friendly,
                });
            }
            if (s.Owner == side || s.SpottedEnemyGroupCount > 0)
            {
                dest.Insert(idx++, new MapMenuRow
                {
                    Key = "GROUPS",
                    Value = (s.Owner == side ? s.FriendlyGroupCount : s.SpottedEnemyGroupCount).ToString(CultureInfo.InvariantCulture),
                    Tone = s.Owner == side ? friendly : hostile,
                });
            }
            if (TryFindOfferedContract(in snap, side, s.Id, out WarContractView contract))
            {
                dest.Insert(idx++, new MapMenuRow
                {
                    Key = "CONTRACT",
                    Value = "$" + contract.Money.ToString(CultureInfo.InvariantCulture) + "M",
                    Tone = AvStyleHost.FuiColor("picked", AvTheme.Picked),
                });
            }
            return true;
        }

        return false;
    }

    private static string BuildAssetsLine(in WarSectorView s)
    {
        string line = string.Empty;
        if (s.AirbaseCount > 0) line = AppendAsset(line, "AIR:" + s.AirbaseCount.ToString(CultureInfo.InvariantCulture));
        int fac = s.FactoryIntact > 0 ? s.FactoryIntact : s.FactoryCount;
        if (fac > 0) line = AppendAsset(line, "FAC:" + fac.ToString(CultureInfo.InvariantCulture));
        if (s.PortCount > 0) line = AppendAsset(line, "PORT:" + s.PortCount.ToString(CultureInfo.InvariantCulture));
        if (s.ManpowerPerMin > 0) line = AppendAsset(line, "MP:+" + s.ManpowerPerMin.ToString(CultureInfo.InvariantCulture) + "/m");
        return line;
    }

    private static string AppendAsset(string line, string part) =>
        line.Length == 0 ? part : line + " " + part;

    private static string FormatAnchorLabel(in WarSectorView s)
    {
        if (s.AnchorKind == WarSectorAnchorKind.Fortress)
        {
            if (s.FortressIntact) return MfdStrings.StrPanel.AnchorFortressIntact + " INTACT (+35% DEF)";
            if (s.FortressRebuildSec > 0)
            {
                int mm = s.FortressRebuildSec / 60;
                int ss = s.FortressRebuildSec % 60;
                return MfdStrings.StrPanel.AnchorFortressBreached + " (" +
                       mm.ToString(CultureInfo.InvariantCulture) + ":" +
                       ss.ToString("00", CultureInfo.InvariantCulture) + ")";
            }
            return MfdStrings.StrPanel.AnchorFortressBreached;
        }
        return s.AirbaseCount > 0
            ? MfdStrings.StrPanel.AnchorAirfield + " (" + s.AirbaseCount.ToString(CultureInfo.InvariantCulture) + ")"
            : MfdStrings.StrPanel.AnchorAirfield;
    }

    private void OnEnable()
    {
        Active = this;
        if (!registered)
        {
            registered = true;
            CommandOverlayState.RegisterContextContributor(ContextKey, ContributeContextActions);
        }
    }

    private void OnDisable()
    {
        if (registered)
        {
            registered = false;
            CommandOverlayState.UnregisterContextContributor(ContextKey);
        }
        if (ReferenceEquals(Active, this)) Active = null;
    }

    public void ResetForScene()
    {
        localSeated = false;
        localCanCommand = false;
        localSide = 0;
        cacheFrame = -1;
        lastSectorClickTime = -1f;
        lastSectorClickId = 0;
        groupHits.Clear();
        sectorHits.Clear();
        CommandOverlayState.SetHoveredSector(0);
        CommandOverlayState.SetHoveredGroup(0);
    }

    private void LateUpdate()
    {
        if (Application.isBatchMode) return;
        bool warUp = WarState.Available;
        localSide = warUp ? WarState.LocalSide : (byte)0;
        WarSeatView seat = warUp && localSide != 0 ? WarState.GetSeat(localSide) : default;
        localSeated = warUp && localSide != 0 && seat.HasPlayerSeat && seat.LocalCanTake;
        bool spDirect = warUp && localSide != 0 &&
                        GameManager.gameState == GameState.SinglePlayer &&
                        MissionProfile.AllowsModule("living-war") &&
                        !seat.HasPlayerSeat && seat.LocalCanTake;
        localCanCommand = localSeated || spDirect;

        if (!warUp || localSide == 0)
        {
            CommandOverlayState.SetHoveredSector(0);
            CommandOverlayState.SetHoveredGroup(0);
            return;
        }

        if (!DynamicMap.mapMaximized || !MapCursor.OverMap || MapContextCard.Visible ||
            IsOverUiChrome(Input.mousePosition) || ReliefNavigator.Grabbing || ReliefNavigator.Turning ||
            MfdMapInteractions.BoxDragging != MapBoxMode.None)
        {
            CommandOverlayState.SetHoveredSector(0);
            CommandOverlayState.SetHoveredGroup(0);
        }
        else
        {
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            if (map != null && map.TryGetCursorCoordinates(out GlobalPosition ground))
            {
                EnsureHitCache(map);
                int hovGrp = PickGroupScreen(Input.mousePosition, out _);
                CommandOverlayState.SetHoveredGroup(hovGrp);
                WarSnapshotView snap = WarState.ViewerSnapshot;
                CommandOverlayState.SetHoveredSector(ResolveSectorAtWorld(in snap, ground.x, ground.z, map.HQ));
            }
            else
            {
                CommandOverlayState.SetHoveredSector(0);
                CommandOverlayState.SetHoveredGroup(0);
            }
        }

        // Prune dead groups silently.
        IReadOnlyList<int> sel = CommandOverlayState.SelectedGroupIds;
        if (sel.Count > 0)
        {
            WarSnapshotView snap = WarState.ViewerSnapshot;
            bool anyDead = false;
            for (int i = 0; i < sel.Count; i++)
            {
                if (!HasLiveFriendlyGroup(snap.Groups, localSide, sel[i]))
                {
                    anyDead = true;
                    break;
                }
            }
            if (anyDead)
            {
                idScratch.Clear();
                for (int i = 0; i < sel.Count; i++)
                    if (HasLiveFriendlyGroup(snap.Groups, localSide, sel[i])) idScratch.Add(sel[i]);
                CommandOverlayState.SetSelectedGroups(idScratch);
            }
        }
    }

    private void ContributeContextActions(float worldX, float worldZ, int groupId, List<MapContextActionSpec> output)
    {
        if (output == null || !WarState.Available || localSide == 0) return;

        WarSnapshotView snap = WarState.ViewerSnapshot;
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        int sectorId = ResolveSectorAtWorld(in snap, worldX, worldZ, map != null ? map.HQ : null);
        WarSectorView sector = default;
        bool hasSector = sectorId > 0 && snap.TryGetSector(sectorId, out sector);
        WarSectorView targetSector = hasSector ? sector : default;

        // Pilots can always accept offered contracts at a Sector, even when unseated.
        if (hasSector && TryFindOfferedContract(in snap, localSide, targetSector.Id, out WarContractView offered))
        {
            int contractId = offered.Id;
            output.Add(new MapContextActionSpec(
                "ACCEPT CONTRACT",
                "$" + offered.Money.ToString(CultureInfo.InvariantCulture) + "M",
                () => EchoResult(WarState.AcceptContract(contractId), "CONTRACT ACCEPTED"),
                enabled: true,
                accent: true,
                section: "CONTRACT"));
        }

        if (!localCanCommand)
        {
            WarSeatView seat = WarState.GetSeat(localSide);
            if (!seat.HasPlayerSeat && seat.LocalCanTake && (!seat.SeatLocked || seat.CanAppointSeat))
            {
                output.Add(new MapContextActionSpec(
                    "TAKE COMMAND",
                    "STR",
                    () => EchoResult(WarState.TakeSeat(), "YOU COMMAND"),
                    enabled: true,
                    accent: true));
            }
            return;
        }

        CollectSelectedFriendlyGroups(in snap, idScratch);
        if (groupId > 0 && !CommandOverlayState.IsGroupSelected(groupId) && HasLiveFriendlyGroup(snap.Groups, localSide, groupId))
        {
            idScratch.Clear();
            idScratch.Add(groupId);
        }
        int[] groups = idScratch.Count > 0 ? idScratch.ToArray() : null;

        if (hasSector)
        {
            string sName = targetSector.Name.ToUpperInvariant();
            bool ours = targetSector.Owner == localSide;
            string secHeader = "SECTOR - " + sName;

            if (groups != null)
            {
                if (ours)
                {
                    output.Add(new MapContextActionSpec(
                        "GARRISON " + sName,
                        groups.Length.ToString(CultureInfo.InvariantCulture) + " GRP",
                        () => SendOrder(groups, targetSector, WarSectorOrderKind.Garrison, "GARRISON: " + sName),
                        section: secHeader));
                    output.Add(new MapContextActionSpec(
                        "RESERVE",
                        string.Empty,
                        () => SendOrder(groups, targetSector, WarSectorOrderKind.Reserve, "RESERVE: " + sName),
                        section: secHeader));
                }
                else
                {
                    output.Add(new MapContextActionSpec(
                        "ATTACK " + sName,
                        groups.Length.ToString(CultureInfo.InvariantCulture) + " GRP",
                        () => SendOrder(groups, targetSector, WarSectorOrderKind.Attack, "ATTACK: " + sName),
                        accent: true,
                        section: secHeader));
                }
            }

            if (ours)
            {
                output.Add(new MapContextActionSpec(
                    "FORTIFY",
                    string.Empty,
                    () => EchoResult(WarState.FortifySector(targetSector.Id), "FORTIFYING " + sName),
                    section: secHeader));
            }

            int genId = ResolveGeneralForAssignment();
            if (genId > 0)
            {
                output.Add(new MapContextActionSpec(
                    "ASSIGN GENERAL",
                    string.Empty,
                    () => EchoResult(WarState.AssignGeneral(genId, WarGeneralAttachmentKind.Sector, targetSector.Id), "GENERAL ASSIGNED"),
                    section: secHeader));
            }

            output.Add(new MapContextActionSpec(
                "DEPLOY GROUP",
                string.Empty,
                () =>
                {
                    CommandOverlayState.SetSelectedSector(targetSector.Id);
                    MfdColumnFold.OpenStrTab(1);
                },
                section: secHeader));
        }

        if (groups != null && TryFindGroup(in snap, groups[0], out WarGroupView first))
        {
            string grpHeader = groups.Length == 1 ? first.Name.ToUpperInvariant() : groups.Length.ToString(CultureInfo.InvariantCulture) + " GROUPS";
            int targetSec = hasSector ? targetSector.Id : first.AssignedSectorId;
            WarSectorOrderKind order = first.SectorOrder;
            AddStanceOption(WarGroupStance.Balanced, "BALANCED");
            AddStanceOption(WarGroupStance.Aggressive, "AGGRESSIVE");
            AddStanceOption(WarGroupStance.Defensive, "DEFENSIVE");

            void AddStanceOption(WarGroupStance stance, string label)
            {
                if (first.Stance == stance && groups.Length == 1) return;
                output.Add(new MapContextActionSpec(
                    label,
                    string.Empty,
                    () => EchoResult(WarState.CommandGroupsToSector(groups, targetSec, order, stance), grpHeader + ": " + label),
                    section: grpHeader));
            }
        }
    }

    private void SendOrder(int[] groups, WarSectorView sector, WarSectorOrderKind order, string fallback)
    {
        WarOrderResult res = WarState.CommandGroupsToSector(groups, sector.Id, order, null);
        if (res.Accepted)
        {
            CommandOverlayState.SetSelectedSector(sector.Id);
            CommandOverlayState.EmitOrderPing(sector.CenterX, sector.CenterZ, order == WarSectorOrderKind.Attack ? (byte)2 : (byte)1);
        }
        EchoResult(res, fallback);
    }

    private int ResolveGeneralForAssignment()
    {
        WarGeneralView[] generals = WarState.ReadGenerals(localSide);
        if (generals == null || generals.Length == 0) return 0;
        for (int i = 0; i < generals.Length; i++)
            if (generals[i].Side == localSide && generals[i].IsAlive && generals[i].AttachmentKind == WarGeneralAttachmentKind.Unassigned)
                return generals[i].Id;
        for (int i = 0; i < generals.Length; i++)
            if (generals[i].Side == localSide && generals[i].IsAlive)
                return generals[i].Id;
        return 0;
    }

    private void EnsureHitCache(DynamicMap map)
    {
        if (cacheFrame == Time.frameCount) return;
        cacheFrame = Time.frameCount;
        groupHits.Clear();
        sectorHits.Clear();

        if (map == null || map.mapImage == null) return;
        RectTransform imageRt = map.mapImage.transform as RectTransform;
        if (imageRt == null) return;
        Camera uiCam = MapUiPointer.UiCamera(map.maximizedMapCanvas);
        bool projected = CommandOverlayState.MapProjection.IsActive;
        float factor = map.mapDisplayFactor;
        WarSnapshotView snap = WarState.ViewerSnapshot;

        WarGroupView[] groups = snap.Groups;
        if (groups != null)
        {
            for (int i = 0; i < groups.Length; i++)
            {
                WarGroupView g = groups[i];
                if (g.Side != localSide || g.AliveCount <= 0) continue;
                float wx = g.X, wz = g.Z;
                if (Mathf.Abs(wx) < 0.01f && Mathf.Abs(wz) < 0.01f && snap.TryGetSector(g.AssignedSectorId, out WarSectorView sec))
                {
                    wx = sec.CenterX;
                    wz = sec.CenterZ;
                }
                if (!TryProjectScreen(imageRt, uiCam, projected, factor, wx, wz, out Vector2 sp)) continue;
                groupHits.Add(new GroupHit
                {
                    GroupId = g.Id,
                    Template = g.Template,
                    ScreenX = sp.x,
                    ScreenY = sp.y,
                    WorldX = wx,
                    WorldZ = wz,
                });
            }
        }

        IReadOnlyList<WarSectorView> sectors = snap.Sectors;
        if (sectors != null)
        {
            for (int i = 0; i < sectors.Count; i++)
            {
                WarSectorView s = sectors[i];
                if (!TryProjectScreen(imageRt, uiCam, projected, factor, s.CenterX, s.CenterZ, out Vector2 sp)) continue;
                sectorHits.Add(new SectorHit
                {
                    SectorId = s.Id,
                    ScreenX = sp.x,
                    ScreenY = sp.y,
                    WorldX = s.CenterX,
                    WorldZ = s.CenterZ,
                });
            }
        }
    }

    private int PickGroupScreen(Vector2 screen, out WarGroupTemplate template)
    {
        int bestId = 0;
        template = WarGroupTemplate.Armor;
        float bestSq = GroupHitRadiusPx * GroupHitRadiusPx;
        for (int i = 0; i < groupHits.Count; i++)
        {
            GroupHit gh = groupHits[i];
            float dx = gh.ScreenX - screen.x;
            float dy = gh.ScreenY - screen.y;
            float dSq = dx * dx + dy * dy;
            if (dSq <= bestSq)
            {
                bestSq = dSq;
                bestId = gh.GroupId;
                template = gh.Template;
            }
        }
        return bestId;
    }

    private int PickSectorScreen(Vector2 screen)
    {
        int bestId = 0;
        float bestSq = SectorBadgeRadiusPx * SectorBadgeRadiusPx;
        for (int i = 0; i < sectorHits.Count; i++)
        {
            SectorHit sh = sectorHits[i];
            float dx = sh.ScreenX - screen.x;
            float dy = sh.ScreenY - screen.y;
            float dSq = dx * dx + dy * dy;
            if (dSq <= bestSq)
            {
                bestSq = dSq;
                bestId = sh.SectorId;
            }
        }
        return bestId;
    }

    private static bool TryProjectScreen(RectTransform imageRt, Camera uiCam, bool projected, float factor, float wx, float wz, out Vector2 screen)
    {
        float lx, ly;
        if (projected)
        {
            if (!CommandOverlayState.MapProjection.TryProject(wx, wz, out lx, out ly))
            {
                screen = default;
                return false;
            }
        }
        else
        {
            lx = wx * factor;
            ly = wz * factor;
        }
        Vector3 worldUi = imageRt.TransformPoint(new Vector3(lx, ly, 0f));
        screen = RectTransformUtility.WorldToScreenPoint(uiCam, worldUi);
        return float.IsFinite(screen.x) && float.IsFinite(screen.y);
    }

    private static int ResolveSectorAtWorld(in WarSnapshotView snap, float wx, float wz, FactionHQ hq)
    {
        // First match nearest member zone inside reasonable radius.
        IReadOnlyList<WarZoneView> zones = snap.Zones;
        if (zones != null)
        {
            int bestSector = 0;
            float bestSq = float.MaxValue;
            for (int i = 0; i < zones.Count; i++)
            {
                WarZoneView z = zones[i];
                if (z.SectorId <= 0) continue;
                float r = Mathf.Max(z.RadiusM * 1.6f, ZoneFallbackRadiusM);
                float dx = z.X - wx;
                float dz = z.Z - wz;
                float dSq = dx * dx + dz * dz;
                if (dSq <= r * r && dSq < bestSq)
                {
                    bestSq = dSq;
                    bestSector = z.SectorId;
                }
            }
            if (bestSector > 0) return bestSector;
        }

        // Next try nearest Sector centroid matching ControlTiles town ownership.
        if (hq != null)
        {
            BoscaliSummer.Core.Ai.Strategic.ControlZones cz = TheaterState.TerritoryRead(hq);
            if (cz != null && cz.Tiles != null)
            {
                int tile = cz.Tiles.At(wx, wz);
                if (tile >= 0 && cz.Tiles.IsLand(tile))
                {
                    int townIdx = cz.Tiles.TownOf(tile);
                    if (townIdx >= 0 && townIdx < cz.Tiles.TownCount)
                    {
                        (float tx, float tz) = cz.Tiles.TownPos(townIdx);
                        int nearestSec = NearestSectorByPoint(in snap, tx, tz);
                        if (nearestSec > 0) return nearestSec;
                    }
                }
            }
        }

        // Fallback: closest Sector center (within 18 km).
        IReadOnlyList<WarSectorView> sectors = snap.Sectors;
        if (sectors != null)
        {
            int bestId = 0;
            float bestSq = 18000f * 18000f;
            for (int i = 0; i < sectors.Count; i++)
            {
                WarSectorView s = sectors[i];
                float dx = s.CenterX - wx;
                float dz = s.CenterZ - wz;
                float dSq = dx * dx + dz * dz;
                if (dSq < bestSq)
                {
                    bestSq = dSq;
                    bestId = s.Id;
                }
            }
            return bestId;
        }
        return 0;
    }

    private static int NearestSectorByPoint(in WarSnapshotView snap, float tx, float tz)
    {
        IReadOnlyList<WarZoneView> zones = snap.Zones;
        if (zones == null) return 0;
        int bestSec = 0;
        float bestSq = 2500f * 2500f;
        for (int i = 0; i < zones.Count; i++)
        {
            WarZoneView z = zones[i];
            if (z.SectorId <= 0) continue;
            float dx = z.X - tx;
            float dz = z.Z - tz;
            float dSq = dx * dx + dz * dz;
            if (dSq < bestSq)
            {
                bestSq = dSq;
                bestSec = z.SectorId;
            }
        }
        return bestSec;
    }

    private void CollectSelectedFriendlyGroups(in WarSnapshotView snap, List<int> dest)
    {
        dest.Clear();
        IReadOnlyList<int> sel = CommandOverlayState.SelectedGroupIds;
        for (int i = 0; i < sel.Count; i++)
            if (HasLiveFriendlyGroup(snap.Groups, localSide, sel[i])) dest.Add(sel[i]);
    }

    private static bool HasLiveFriendlyGroup(WarGroupView[] groups, byte side, int groupId)
    {
        if (groups == null || groupId <= 0) return false;
        for (int i = 0; i < groups.Length; i++)
            if (groups[i].Id == groupId && groups[i].Side == side && groups[i].AliveCount > 0) return true;
        return false;
    }

    private static bool TryFindGroup(in WarSnapshotView snap, int groupId, out WarGroupView group)
    {
        WarGroupView[] groups = snap.Groups;
        if (groups != null)
        {
            for (int i = 0; i < groups.Length; i++)
            {
                if (groups[i].Id == groupId)
                {
                    group = groups[i];
                    return true;
                }
            }
        }
        group = default;
        return false;
    }

    private static bool TryFindOfferedContract(in WarSnapshotView snap, byte side, int sectorId, out WarContractView contract)
    {
        IReadOnlyList<WarContractView> list = snap.Contracts;
        if (list != null)
        {
            for (int i = 0; i < list.Count; i++)
            {
                WarContractView c = list[i];
                if (c.Side == side && c.Status == WarContractStatus.Offered && c.SectorId == sectorId)
                {
                    contract = c;
                    return true;
                }
            }
        }
        contract = default;
        return false;
    }

    private static int CountBits(byte mask)
    {
        int n = 0;
        for (int i = 0; i < 8; i++)
            if ((mask & (1 << i)) != 0) n++;
        return n;
    }

    private static string TemplateShort(WarGroupTemplate t) => t switch
    {
        WarGroupTemplate.Armor => "ARM",
        WarGroupTemplate.Mechanized => "MECH",
        WarGroupTemplate.AirDefense => "SHORAD",
        WarGroupTemplate.FireSupport => "ARTY",
        WarGroupTemplate.AssaultRecon => "RECON",
        _ => "LOGI",
    };

    private static string OrderShort(WarSectorOrderKind o) => o switch
    {
        WarSectorOrderKind.Attack => "ATK",
        WarSectorOrderKind.Reserve => "RES",
        _ => "GAR",
    };

    private static string StanceShort(WarGroupStance s) => s switch
    {
        WarGroupStance.Aggressive => "AGG",
        WarGroupStance.Defensive => "DEF",
        WarGroupStance.HoldFire => "HOLD",
        _ => "BAL",
    };

    private static void EchoResult(WarOrderResult res, string fallback)
    {
        string msg = !string.IsNullOrEmpty(res.CausalSentence) ? res.CausalSentence : fallback;
        if (!string.IsNullOrEmpty(msg)) MfdMapInteractions.Echo(msg.ToUpperInvariant());
        AvUiSound.Play(res.Accepted ? AvUiCue.Confirm : AvUiCue.Caution);
    }
}
