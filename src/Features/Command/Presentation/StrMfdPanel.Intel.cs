using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Presentation.Str;

namespace BoscaliSummer.Features.Command.Presentation;

// Tab 3 — INTEL:
// STRICTLY 100% PURE READ-ONLY SCROLLABLE DASHBOARD.
// ZERO buttons, ZERO toggles, ZERO tab/side switchers, ZERO pagination, ZERO clickable focus rows.
// 1. Theater Balance (Territory, Airbases/Cities, Brigades, Vehicles, Casualties, Morale, Supply)
// 2. Frontline, Trench & Urban Siege Ledger
// 3. Enemy Reconnaissance (Fog of War — ReadIntelFow) + Spotted Enemy Generals / Command Trucks
// 4. Stacked Active Modifiers (Friendly + Enemy), Automated Naval/Air Posture (AssetsIntel), and World Events Feed.
internal sealed partial class StrMfdPanel
{
    private static readonly string[] IntelBalanceKeys =
    {
        "Territory",
        "Bases / Cities",
        "Brigades",
        "Vehicles",
        "Casualties",
        "Morale",
        "Supply",
    };

    private static readonly AvIcon[] IntelBalanceIcons =
    {
        AvIcon.Territory,
        AvIcon.Runway,
        AvIcon.Shield,
        AvIcon.Tank,
        AvIcon.Skull,
        AvIcon.Flame,
        AvIcon.Truck,
    };

    private readonly StrBalanceBarRow[] intelBalanceRows = new StrBalanceBarRow[7];

    private StrSectionBar intelFrontsSection;
    private StrFrontSiegeLedgerPart intelFrontSiegeLedger;
    private StrUrbanSiegeWatchPart intelUrbanWatch;

    private StrSectionBar intelReconSection;
    private StrReconZonesPart intelReconZones;
    private StrSectionBar intelSpottedCmdSection;
    private StrSpottedGeneralsPart intelSpottedGenerals;

    private StrSectionBar intelFriendlyModSection;
    private StrReadOnlyModifierList intelFriendlyMods;
    private StrSectionBar intelEnemyModSection;
    private StrReadOnlyModifierList intelEnemyMods;

    private StrSectionBar intelPostureSection;
    private StrTheaterPosturePart intelPosturePart;

    private StrSectionBar intelEventsSection;
    private AvNote intelCabinetInfo;
    private StrCardBanner intelWorldEventBanner;
    private StrReadOnlyEventFeedPart intelEventFeed;

    private readonly List<UrbanZoneRowData> intelUrbanRows = new List<UrbanZoneRowData>(12);
    private readonly List<FrontSiegeRowData> intelFrontSiegeRows = new List<FrontSiegeRowData>(12);
    private readonly List<EventFeedLineData> intelFeedLines = new List<EventFeedLineData>(6);

    private readonly struct FrontSiegeRowData
    {
        public readonly string Name;
        public readonly string RatioText;
        public readonly string TrenchText;
        public readonly string SiegeText;
        public readonly string SupplyText;
        public readonly bool LowSupply;
        public readonly bool FavorableRatio;
        public readonly bool UnfavorableRatio;

        public FrontSiegeRowData(
            string name,
            string ratioText,
            string trenchText,
            string siegeText,
            string supplyText,
            bool lowSupply,
            bool favorableRatio,
            bool unfavorableRatio)
        {
            Name = name;
            RatioText = ratioText;
            TrenchText = trenchText;
            SiegeText = siegeText;
            SupplyText = supplyText;
            LowSupply = lowSupply;
            FavorableRatio = favorableRatio;
            UnfavorableRatio = unfavorableRatio;
        }
    }

    private readonly struct UrbanZoneRowData
    {
        public readonly string ZoneName;
        public readonly bool Friendly;
        public readonly int Tier;
        public readonly int IntactNests;
        public readonly int InitialNests;

        public UrbanZoneRowData(string zoneName, bool friendly, int tier, int intactNests, int initialNests)
        {
            ZoneName = zoneName;
            Friendly = friendly;
            Tier = tier;
            IntactNests = intactNests;
            InitialNests = initialNests;
        }
    }

    private readonly struct EventFeedLineData
    {
        public readonly string Stamp;
        public readonly string Category;
        public readonly string Text;

        public EventFeedLineData(string stamp, string category, string text)
        {
            Stamp = stamp;
            Category = category;
            Text = text;
        }
    }

    private void ComposeIntelTab(AvConsole console)
    {
        AvFlow page = console.Page(TabIntel);

        // 1. Theater Balance (Friendly vs Enemy split bars).
        Live(TabIntel, page.Add(new StrBalanceHeader(page.Content)));
        for (int i = 0; i < IntelBalanceKeys.Length; i++)
            intelBalanceRows[i] = Live(TabIntel, page.Add(new StrBalanceBarRow(page.Content, IntelBalanceKeys[i], IntelBalanceIcons[i])));

        // 2. Frontline, Trench & Urban Siege Ledger.
        intelFrontsSection = Live(TabIntel, page.Add(new StrSectionBar(page.Content, "Fronts, trenches & sieges", string.Empty, AvIcon.Shield)));
        intelFrontSiegeLedger = Live(TabIntel, page.Add(new StrFrontSiegeLedgerPart(page.Content)));
        intelUrbanWatch = Live(TabIntel, page.Add(new StrUrbanSiegeWatchPart(page.Content)));

        // 3. Enemy Reconnaissance (Fog of War) + Spotted Enemy Generals / Command Trucks.
        intelReconSection = Live(TabIntel, page.Add(new StrSectionBar(page.Content, "Enemy reconnaissance (FOW)", string.Empty, AvIcon.Radar2)));
        intelReconZones = Live(TabIntel, page.Add(new StrReconZonesPart(page.Content)));

        intelSpottedCmdSection = Live(TabIntel, page.Add(new StrSectionBar(page.Content, "Spotted enemy commanders", string.Empty, AvIcon.Skull)));
        intelSpottedGenerals = Live(TabIntel, page.Add(new StrSpottedGeneralsPart(page.Content)));

        // 4. Stacked Read-Only Modifiers, Automated Naval/Air Posture, and World Events Feed.
        intelFriendlyModSection = Live(TabIntel, page.Add(new StrSectionBar(page.Content, "Friendly modifiers", string.Empty, AvIcon.Check)));
        intelFriendlyMods = Live(TabIntel, page.Add(new StrReadOnlyModifierList(page.Content, "No active modifiers on our side.")));

        intelEnemyModSection = Live(TabIntel, page.Add(new StrSectionBar(page.Content, "Enemy modifiers", string.Empty, AvIcon.AlertTriangle)));
        intelEnemyMods = Live(TabIntel, page.Add(new StrReadOnlyModifierList(page.Content, "No active modifiers observed on enemy side.")));

        intelPostureSection = Live(TabIntel, page.Add(new StrSectionBar(page.Content, "Naval & air posture", string.Empty, AvIcon.Plane)));
        intelPosturePart = Live(TabIntel, page.Add(new StrTheaterPosturePart(page.Content)));

        intelEventsSection = Live(TabIntel, page.Add(new StrSectionBar(page.Content, "World events & feed", string.Empty, AvIcon.World)));
        intelCabinetInfo = Live(TabIntel, page.Add(new AvNote(page.Content, AvTextRole.DataSmall, emphasize: true) { CollapseEmpty = true }));
        intelWorldEventBanner = Live(TabIntel, page.Add(new StrCardBanner(page.Content)));
        intelEventFeed = Live(TabIntel, page.Add(new StrReadOnlyEventFeedPart(page.Content)));
    }

    private void ClearIntelParts()
    {
        for (int i = 0; i < intelBalanceRows.Length; i++) intelBalanceRows[i] = null;
        intelFrontsSection = null;
        intelFrontSiegeLedger = null;
        intelUrbanWatch = null;
        intelReconSection = null;
        intelReconZones = null;
        intelSpottedCmdSection = null;
        intelSpottedGenerals = null;
        intelFriendlyModSection = null;
        intelFriendlyMods = null;
        intelEnemyModSection = null;
        intelEnemyMods = null;
        intelPostureSection = null;
        intelPosturePart = null;
        intelEventsSection = null;
        intelCabinetInfo = null;
        intelWorldEventBanner = null;
        intelEventFeed = null;
        intelUrbanRows.Clear();
        intelFrontSiegeRows.Clear();
        intelFeedLines.Clear();
    }

    private void RenderIntelPage(in WarSnapshotView snap, byte side)
    {
        float now = snap.GameTime;
        byte enemy = WarIntel.EnemyOf(in snap, side);
        bool known = enemy != 0;

        // 1. Theater Balance.
        WarSideTally us = WarIntel.Tally(in snap, side);
        WarSideTally them = known ? WarIntel.Tally(in snap, enemy) : default;
        StrGeneralSeatModel.CountSideForces(in snap, side, out int usBasesCities, out int usBrigades, out int usVehicles);
        StrGeneralSeatModel.CountSideForces(in snap, enemy, out int themBasesCities, out int themBrigades, out int themVehicles);
        WarEconomyTelemetryView econUs = WarState.ReadEconomyTelemetry(side);
        WarEconomyTelemetryView econThem = known ? WarState.ReadEconomyTelemetry(enemy) : default;
        float moraleUs = WarState.GetMorale(side);
        float moraleThem = known ? WarState.GetMorale(enemy) : 0f;

        BindIntelBalance(0, us.Zones, them.Zones, Whole(us.Zones), Whole(them.Zones), known, lowerIsBetter: false);
        BindIntelBalance(1, usBasesCities, themBasesCities, Whole(usBasesCities), Whole(themBasesCities), known, lowerIsBetter: false);
        BindIntelBalance(2, usBrigades, themBrigades, Whole(usBrigades), Whole(themBrigades), known, lowerIsBetter: false);
        BindIntelBalance(3, usVehicles, themVehicles, Whole(usVehicles), Whole(themVehicles), known, lowerIsBetter: false);
        BindIntelBalance(4, econUs.ManpowerCasualties, econThem.ManpowerCasualties, Whole(econUs.ManpowerCasualties), Whole(econThem.ManpowerCasualties), known, lowerIsBetter: true);
        BindIntelBalance(5, moraleUs, moraleThem, AvNum.PercentWhole(moraleUs / 100f), AvNum.PercentWhole(moraleThem / 100f), known, lowerIsBetter: false);
        BindIntelBalance(6, us.Supply01, them.Supply01, AvNum.PercentWhole(us.Supply01), AvNum.PercentWhole(them.Supply01), known, lowerIsBetter: false);

        // Read FOW Intel snapshot (with clean fallback to snapshot fields).
        WarIntelFowView fow = WarState.ReadIntelFow(side);
        WarReconZoneView[] reconArr = fow.ReconZones != null && fow.ReconZones.Length > 0 ? fow.ReconZones : snap.ReconZones;
        WarSpottedGeneralView[] spottedArr = fow.SpottedGenerals != null && fow.SpottedGenerals.Length > 0 ? fow.SpottedGenerals : snap.SpottedGenerals;
        WarTheaterAssetsIntelView assetsIntel = HasAssetsIntel(fow.AssetsIntel) ? fow.AssetsIntel : snap.AssetsIntel;

        // 2. Frontline, Trench & Urban Siege Ledger.
        BuildFrontSiegeRows(in snap, side, enemy, reconArr, intelFrontSiegeRows);
        intelFrontsSection.SetSummary(intelFrontSiegeRows.Count == 0
            ? "No active fronts"
            : intelFrontSiegeRows.Count.ToString(CultureInfo.InvariantCulture) + (intelFrontSiegeRows.Count == 1 ? " front" : " fronts"));
        intelFrontSiegeLedger.Bind(intelFrontSiegeRows);

        BuildUrbanSiegeWatchRows(in snap, side, reconArr, intelUrbanRows);
        intelUrbanWatch.SetShown(intelUrbanRows.Count > 0);
        if (intelUrbanRows.Count > 0)
            intelUrbanWatch.Bind(intelUrbanRows);

        // 3. Enemy Reconnaissance (Fog of War) + Spotted Enemy Generals.
        scratch.ReconZones.Clear();
        if (reconArr != null)
        {
            for (int i = 0; i < reconArr.Length; i++)
            {
                WarReconZoneView r = reconArr[i];
                if (WarState.TryGetZone(r.ZoneId, out WarZoneView z) && z.Owner == side) continue;
                scratch.ReconZones.Add(r);
            }
        }
        intelReconSection.SetSummary(scratch.ReconZones.Count == 0
            ? "No sectors tracked"
            : scratch.ReconZones.Count.ToString(CultureInfo.InvariantCulture) + " sectors");
        intelReconZones.Bind(in snap, scratch.ReconZones, now);

        scratch.SpottedGenerals.Clear();
        if (spottedArr != null)
        {
            for (int i = 0; i < spottedArr.Length; i++)
            {
                if (spottedArr[i].Side != side)
                    scratch.SpottedGenerals.Add(spottedArr[i]);
            }
        }
        intelSpottedCmdSection.SetSummary(scratch.SpottedGenerals.Count == 0
            ? "0 tracked"
            : scratch.SpottedGenerals.Count.ToString(CultureInfo.InvariantCulture) + " tracked");
        intelSpottedGenerals.Bind(scratch.SpottedGenerals, now);

        // 4. Stacked Read-Only Modifiers (Friendly + Enemy — ZERO side switchers, ZERO pagination).
        WarIntel.CollectModifiers(in snap, side, enemy, scratch.Modifiers);
        scratch.FriendlyModifiers.Clear();
        scratch.EnemyModifiers.Clear();
        for (int i = 0; i < scratch.Modifiers.Count; i++)
        {
            WarModifierRow m = scratch.Modifiers[i];
            if (m.OnEnemy) scratch.EnemyModifiers.Add(m);
            else scratch.FriendlyModifiers.Add(m);
        }
        intelFriendlyModSection.SetSummary(scratch.FriendlyModifiers.Count.ToString(CultureInfo.InvariantCulture) + " active");
        intelFriendlyMods.Bind(scratch.FriendlyModifiers, now);

        intelEnemyModSection.SetSummary(scratch.EnemyModifiers.Count.ToString(CultureInfo.InvariantCulture) + " active");
        intelEnemyMods.Bind(scratch.EnemyModifiers, now);

        // Automated Naval / Air Posture Summary.
        WarDoctrine doc = WarState.GetDoctrine(side);
        string docLabel = doc == WarDoctrine.None ? "None" : StrUiKit.MixedTitle(StrGeneralSeatModel.DoctrineLabel(doc));
        intelPostureSection.SetSummary(doc == WarDoctrine.None ? "No doctrine" : docLabel);
        intelPosturePart.Bind(in assetsIntel, docLabel, AvNum.PercentWhole(WarState.GetOpsCostFactor(side)));

        // World Events & Read-Only Feed.
        WarCabinetCardView card = WarState.GetCabinetCard(side);
        bool pendingCard = card.Valid && card.ChosenIndex < 0;
        intelCabinetInfo.Set(
            pendingCard
                ? "Cabinet decision pending in FAC -> Politics: " + StrUiKit.MixedTitle(card.Title) + " (" + AvNum.Clock(Mathf.Ceil(Mathf.Max(0f, card.ExpiresAt - now))) + ")"
                : string.Empty,
            AvState.Caution);

        WarWorldEventView ev = snap.ActiveWorldEvent;
        intelWorldEventBanner.SetShown(ev.Active);
        if (ev.Active)
        {
            string target = ev.TargetSide == 0 ? "Whole theater" : ev.TargetSide == side ? "Our side" : "Enemy side";
            intelWorldEventBanner.Bind(
                ev.PosterId,
                StrUiKit.MixedTitle(ev.Title),
                ev.Summary + " · " + target,
                AvNum.Clock(Mathf.Ceil(Mathf.Max(0f, ev.EndsAt - now))),
                AvState.Info,
                AvIcon.AlertTriangle);
        }

        CollectReadOnlyEventFeed(intelFeedLines);
        intelEventsSection.SetSummary(ev.Active ? "Event active" : intelFeedLines.Count.ToString(CultureInfo.InvariantCulture) + " recent");
        intelEventFeed.Bind(intelFeedLines);

        int totalZones = snap.Zones != null ? snap.Zones.Count : 0;
        string footer = Whole(us.Zones) + " of " + Whole(totalZones) + " sectors held · Read-only intelligence dashboard.";
        Console.Footer.Set(footer, them.Offensives > 0 ? AvState.Caution : AvState.Info);
    }

    private void BindIntelBalance(int row, float ours, float theirs, string oursText, string theirsText, bool known, bool lowerIsBetter)
    {
        float sum = ours + theirs;
        float share = !known ? 0.5f : sum > 0f ? ours / sum : 0.5f;
        bool trailing = known && (lowerIsBetter ? ours > theirs + 0.0001f : ours + 0.0001f < theirs);
        intelBalanceRows[row].Bind(oursText, known ? theirsText : "--", share, trailing, known && sum > 0f);
    }

    private static bool HasAssetsIntel(in WarTheaterAssetsIntelView a) =>
        a.NavalPatrols > 0 || a.NavalScreens > 0 || a.FriendlyAirSorties > 0 ||
        a.EnemyAirSpotted > 0 || a.ActiveTrenchLines > 0 || a.ActiveUrbanSieges > 0;

    private static void BuildFrontSiegeRows(
        in WarSnapshotView snap,
        byte side,
        byte enemy,
        WarReconZoneView[] reconArr,
        List<FrontSiegeRowData> into)
    {
        into.Clear();
        if (snap.Fronts == null) return;

        for (int i = 0; i < snap.Fronts.Count; i++)
        {
            WarFrontView f = snap.Fronts[i];
            if (f.Side != side) continue;

            string name = StrGeneralSeatModel.FrontLabel(in snap, f);

            // Friendly vs enemy strength ratio on this component/front.
            StrGeneralSeatModel.CountFrontBrigades(in snap, side, f.Id, out int frAlive, out _);
            if (frAlive == 0) frAlive = f.RegimentCount * 4;
            int enEst = EstimateEnemyOnComponent(in snap, f.ComponentId, enemy, reconArr);
            string ratioText = enEst > 0
                ? frAlive.ToString(CultureInfo.InvariantCulture) + ":" + enEst.ToString(CultureInfo.InvariantCulture)
                : frAlive.ToString(CultureInfo.InvariantCulture) + ":?";
            bool favorable = enEst > 0 && frAlive >= enEst;
            bool unfavorable = enEst > 0 && frAlive * 4 < enEst * 3;

            // Physical trench stage.
            float entrench01 = StrGeneralSeatModel.ComputeFrontEntrench01(in snap, in f);
            byte trenchStage = FindReconTrenchStage(reconArr, f.HqZoneId);
            if (trenchStage == 0 && entrench01 >= 0.85f) trenchStage = 3;
            else if (trenchStage == 0 && entrench01 >= 0.50f) trenchStage = 2;
            else if (trenchStage == 0 && entrench01 >= 0.20f) trenchStage = 1;
            string trenchText = StrGeneralSeatModel.TrenchStageLabel(trenchStage, entrench01);

            // Urban siege tier & intact strongpoints.
            string siegeText = "Open";
            if (f.HqZoneId > 0 && TheaterState.QueryZoneUrban(f.HqZoneId, out int tier, out int intact, out int initial) && (tier > 0 || initial > 0))
            {
                siegeText = "T" + tier.ToString(CultureInfo.InvariantCulture) + " · " +
                            intact.ToString(CultureInfo.InvariantCulture) + "/" +
                            initial.ToString(CultureInfo.InvariantCulture);
            }
            else if (TryFindReconZone(reconArr, f.HqZoneId, out WarReconZoneView rz) && (rz.UrbanTier > 0 || rz.InitialNests > 0))
            {
                siegeText = "T" + rz.UrbanTier.ToString(CultureInfo.InvariantCulture) + " · " +
                            rz.IntactNests.ToString(CultureInfo.InvariantCulture) + "/" +
                            rz.InitialNests.ToString(CultureInfo.InvariantCulture);
            }

            // Supply flow.
            float supply01 = StrGeneralSeatModel.ComputeFrontSupply01(in snap, in f);
            string supplyText = AvNum.PercentWhole(supply01);
            bool lowSupply = supply01 < 0.35f;

            into.Add(new FrontSiegeRowData(name, ratioText, trenchText, siegeText, supplyText, lowSupply, favorable, unfavorable));
        }
    }

    private static int EstimateEnemyOnComponent(in WarSnapshotView snap, int componentId, byte enemy, WarReconZoneView[] reconArr)
    {
        if (enemy == 0) return 0;
        int sum = 0;
        if (snap.FrontLines != null && snap.Links != null && reconArr != null)
        {
            for (int fl = 0; fl < snap.FrontLines.Count; fl++)
            {
                WarFrontLineView line = snap.FrontLines[fl];
                if (line.ComponentId != componentId) continue;
                int[] lids = line.LinkIds;
                for (int k = 0; k < lids.Length; k++)
                {
                    for (int li = 0; li < snap.Links.Count; li++)
                    {
                        if (snap.Links[li].Id != lids[k]) continue;
                        int za = snap.Links[li].ZoneA;
                        int zb = snap.Links[li].ZoneB;
                        if (WarState.TryGetZone(za, out WarZoneView zva) && zva.Owner == enemy && TryFindReconZone(reconArr, za, out WarReconZoneView rza))
                            sum += (rza.EstimatedUnitsMin + rza.EstimatedUnitsMax) / 2;
                        if (WarState.TryGetZone(zb, out WarZoneView zvb) && zvb.Owner == enemy && TryFindReconZone(reconArr, zb, out WarReconZoneView rzb))
                            sum += (rzb.EstimatedUnitsMin + rzb.EstimatedUnitsMax) / 2;
                        break;
                    }
                }
            }
        }
        if (sum > 0) return sum;
        if (snap.Fronts != null)
        {
            for (int i = 0; i < snap.Fronts.Count; i++)
            {
                WarFrontView ef = snap.Fronts[i];
                if (ef.Side == enemy && ef.ComponentId == componentId)
                    return ef.RegimentCount * 4;
            }
        }
        return 0;
    }

    private static byte FindReconTrenchStage(WarReconZoneView[] reconArr, int zoneId)
    {
        return TryFindReconZone(reconArr, zoneId, out WarReconZoneView rz) ? rz.TrenchStage : (byte)0;
    }

    private static bool TryFindReconZone(WarReconZoneView[] reconArr, int zoneId, out WarReconZoneView found)
    {
        if (zoneId > 0 && reconArr != null)
        {
            for (int i = 0; i < reconArr.Length; i++)
            {
                if (reconArr[i].ZoneId == zoneId)
                {
                    found = reconArr[i];
                    return true;
                }
            }
        }
        found = default;
        return false;
    }

    private static void BuildUrbanSiegeWatchRows(
        in WarSnapshotView snap,
        byte side,
        WarReconZoneView[] reconArr,
        List<UrbanZoneRowData> into)
    {
        into.Clear();
        if (snap.Zones == null) return;
        for (int i = 0; i < snap.Zones.Count; i++)
        {
            WarZoneView z = snap.Zones[i];
            int tier = 0, intact = 0, initial = 0;
            bool hasUrban = TheaterState.QueryZoneUrban(z.Id, out tier, out intact, out initial) && (tier > 0 || initial > 0);
            if (!hasUrban && TryFindReconZone(reconArr, z.Id, out WarReconZoneView rz) && (rz.UrbanTier > 0 || rz.InitialNests > 0))
            {
                hasUrban = true;
                tier = rz.UrbanTier;
                intact = rz.IntactNests;
                initial = rz.InitialNests;
            }
            if (!hasUrban) continue;
            string name = string.IsNullOrEmpty(z.Name) ? "Zone #" + z.Id.ToString(CultureInfo.InvariantCulture) : StrUiKit.MixedTitle(z.Name);
            into.Add(new UrbanZoneRowData(name, z.Owner == side, tier, intact, initial));
            if (into.Count >= 10) break;
        }
    }

    private static void CollectReadOnlyEventFeed(List<EventFeedLineData> into)
    {
        into.Clear();
        IReadOnlyList<TacticalLogEntry> entries = CommandOverlayState.TacticalLog.Entries;
        if (entries == null || entries.Count == 0) return;
        for (int i = entries.Count - 1; i >= 0 && into.Count < 6; i--)
        {
            TacticalLogEntry e = entries[i];
            if (e == null || string.IsNullOrWhiteSpace(e.Text)) continue;
            if (!string.Equals(e.Category, TacticalLogEntry.News, StringComparison.Ordinal) &&
                !string.Equals(e.Category, TacticalLogEntry.Ground, StringComparison.Ordinal))
                continue;
            into.Add(new EventFeedLineData(e.Stamp, e.Category, StrUiKit.Sentence(e.Text)));
        }
    }

    private static string Whole(int v) => v.ToString(CultureInfo.InvariantCulture);

    // Pure read-only Balance of Forces header with APP-6 Us / Them legend.
    private sealed class StrBalanceHeader : AvPart
    {
        private readonly TMP_Text icon, title, usText, themText;
        private readonly StrApp6Mark usMark, themMark;

        public StrBalanceHeader(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "BalanceHeader");
            icon = AvIcons.Make(Rect, AvIcon.Scale, 14f, Color.white);
            title = AvText.Make(Rect, "Title", AvTextRole.Head, MfdStrings.Theater.BalanceOfForces);
            usMark = StrApp6Mark.Add(Rect, "UsMark", StrApp6Shape.Friendly);
            usText = AvText.Make(Rect, "UsText", AvTextRole.ProseSmall, MfdStrings.Theater.Us);
            themMark = StrApp6Mark.Add(Rect, "ThemMark", StrApp6Shape.Hostile);
            themText = AvText.Make(Rect, "ThemText", AvTextRole.ProseSmall, MfdStrings.Theater.Them);
            icon.raycastTarget = title.raycastTarget = usText.raycastTarget = themText.raycastTarget = false;
            AvText.Fit(title, false);
            AvText.Fit(usText, false);
            AvText.Fit(themText, false);
            Restyle();
        }

        public override float Measure(float width) => 22f;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            AvLay.Place(icon.rectTransform, 0f, 4f, 14f, 14f);
            AvLay.Place(title.rectTransform, 18f, 0f, Mathf.Max(0f, s.W - 128f), 22f);
            float tx = s.W - 34f;
            AvLay.Place(themMark.rectTransform, tx - 18f, 4f, 14f, 14f);
            AvLay.Place(themText.rectTransform, tx, 0f, 34f, 22f);
            float ux = tx - 56f;
            AvLay.Place(usMark.rectTransform, ux - 18f, 4f, 14f, 14f);
            AvLay.Place(usText.rectTransform, ux, 0f, 26f, 22f);
        }

        public override void Restyle()
        {
            icon.color = AvStyleHost.FuiColor("select", AvTheme.Accent).WithAlpha(0.85f);
            title.color = AvInk.Ink;
            usMark.color = StrUiKit.FriendlyBlue();
            usText.color = AvInk.Dim;
            themMark.color = AvInk.Hostile;
            themText.color = AvInk.Dim;
        }
    }

    private sealed class StrSplitBarGraphic : MaskableGraphic
    {
        private const int Segments = 10;
        private const float Gap = 2f;
        public float Share01 = 0.5f;
        public Color FriendlyColor, EnemyColor, TickColor;

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = GetPixelAdjustedRect();
            if (r.width <= 2f || r.height <= 0f) return;
            float s = Mathf.Clamp01(Share01);
            float splitX = r.xMin + r.width * s;
            float segW = (r.width - Gap * (Segments - 1)) / Segments;
            for (int i = 0; i < Segments; i++)
            {
                float x0 = r.xMin + i * (segW + Gap);
                float x1 = x0 + segW;
                if (x1 <= splitX) AvMesh.Quad(vh, x0, r.yMin, x1, r.yMax, FriendlyColor);
                else if (x0 >= splitX) AvMesh.Quad(vh, x0, r.yMin, x1, r.yMax, EnemyColor);
                else
                {
                    AvMesh.Quad(vh, x0, r.yMin, splitX, r.yMax, FriendlyColor);
                    AvMesh.Quad(vh, splitX, r.yMin, x1, r.yMax, EnemyColor);
                }
            }
            float mid = r.xMin + r.width * 0.5f;
            AvMesh.Quad(vh, mid - 1f, r.yMin - 1f, mid + 1f, r.yMax + 1f, TickColor);
        }
    }

    private sealed class StrBalanceBarRow : AvPart
    {
        private readonly TMP_Text icon, label, usVal, themVal;
        private readonly StrSplitBarGraphic bar;
        private bool trailing, hasData;

        public StrBalanceBarRow(RectTransform parent, string nameText, AvIcon rowIcon)
        {
            Rect = AvLay.Child(parent, "Balance " + nameText);
            icon = AvIcons.Make(Rect, rowIcon, 13f, Color.white);
            label = AvText.Make(Rect, "Label", AvTextRole.ProseSmall, nameText);
            usVal = AvText.Make(Rect, "Us", AvTextRole.DataStrong, string.Empty, TextAlignmentOptions.MidlineRight);
            themVal = AvText.Make(Rect, "Them", AvTextRole.DataStrong, string.Empty, TextAlignmentOptions.MidlineLeft);
            icon.raycastTarget = label.raycastTarget = usVal.raycastTarget = themVal.raycastTarget = false;
            AvText.Fit(label, false);
            AvText.Fit(usVal, false);
            AvText.Fit(themVal, false);

            var go = new GameObject("SplitBar", typeof(RectTransform), typeof(CanvasRenderer));
            go.transform.SetParent(Rect, false);
            bar = go.AddComponent<StrSplitBarGraphic>();
            bar.raycastTarget = false;
            Restyle();
        }

        public void Bind(string usText, string themText, float share01, bool isTrailing, bool hasComparison)
        {
            AvText.Set(usVal, usText);
            AvText.Set(themVal, themText);
            if (!Mathf.Approximately(bar.Share01, share01))
            {
                bar.Share01 = share01;
                bar.SetVerticesDirty();
            }
            if (trailing != isTrailing || hasData != hasComparison)
            {
                trailing = isTrailing;
                hasData = hasComparison;
                Restyle();
            }
        }

        public override float Measure(float width) => 26f;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float labelW = 86f, valW = 44f, gap = 6f, iconW = 18f;
            float barW = Mathf.Max(20f, s.W - iconW - labelW - 2f * valW - 3f * gap);
            float x1 = iconW + labelW + gap;
            float x2 = x1 + valW + gap;
            float x3 = x2 + barW + gap;
            AvLay.Place(icon.rectTransform, 0f, (s.H - 13f) * 0.5f, 13f, 13f);
            AvLay.Place(label.rectTransform, iconW, 0f, labelW, s.H);
            AvLay.Place(usVal.rectTransform, x1, 0f, valW, s.H);
            AvLay.Place(bar.rectTransform, x2, (s.H - 6f) * 0.5f, barW, 6f);
            AvLay.Place(themVal.rectTransform, x3, 0f, valW, s.H);
        }

        public override void Restyle()
        {
            icon.color = trailing ? AvInk.State(AvState.Caution).WithAlpha(0.85f) : AvInk.Dim;
            label.color = AvInk.Ink;
            usVal.color = trailing ? AvInk.State(AvState.Caution) : AvInk.Ink;
            themVal.color = AvInk.Ink;
            bar.FriendlyColor = hasData ? StrUiKit.FriendlyBlue() : AvInk.Hairline;
            bar.EnemyColor = hasData ? AvInk.Hostile : AvInk.Hairline;
            bar.TickColor = AvInk.Ground;
            bar.SetVerticesDirty();
        }
    }

    // Pure read-only Frontline, Trench & Urban Siege Ledger (ZERO clicks / ZERO AvHit).
    private sealed class StrFrontSiegeLedgerPart : AvPart
    {
        private const int MaxRows = 12;
        private const float HeadH = 20f, RowH = 30f;

        private readonly TMP_Text[] headers = new TMP_Text[5];
        private readonly Image headRule;
        private readonly LedgerSlot[] rows = new LedgerSlot[MaxRows];
        private readonly AvNote emptyNote;
        private int count;

        private sealed class LedgerSlot
        {
            public RectTransform Rect;
            public Image Hairline;
            public TMP_Text Front, Ratio, Trench, Siege, Supply;
            public bool LowSupply, Favorable, Unfavorable;
        }

        public StrFrontSiegeLedgerPart(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "FrontSiegeLedger");
            string[] cols = { "FRONT", "RATIO", "TRENCH", "SIEGE", "SUP" };
            for (int i = 0; i < 5; i++)
            {
                headers[i] = AvText.Make(Rect, "H" + i, AvTextRole.Label, cols[i],
                    i == 4 ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.MidlineLeft);
                headers[i].fontStyle = FontStyles.UpperCase;
                headers[i].raycastTarget = false;
                AvText.Fit(headers[i], false);
            }
            headRule = AvLay.Solid(Rect, "HeadRule", Color.clear);
            headRule.raycastTarget = false;

            for (int i = 0; i < MaxRows; i++)
            {
                var r = new LedgerSlot { Rect = AvLay.Child(Rect, "FrontSiegeRow" + i) };
                r.Hairline = AvLay.Solid(r.Rect, "Rule", Color.clear);
                r.Hairline.raycastTarget = false;
                r.Front = AvText.Make(r.Rect, "Front", AvTextRole.ProseSmall, string.Empty);
                r.Ratio = AvText.Make(r.Rect, "Ratio", AvTextRole.DataSmall, string.Empty);
                r.Trench = AvText.Make(r.Rect, "Trench", AvTextRole.DataSmall, string.Empty);
                r.Siege = AvText.Make(r.Rect, "Siege", AvTextRole.DataSmall, string.Empty);
                r.Supply = AvText.Make(r.Rect, "Sup", AvTextRole.DataSmall, string.Empty, TextAlignmentOptions.MidlineRight);
                r.Front.raycastTarget = r.Ratio.raycastTarget = r.Trench.raycastTarget = r.Siege.raycastTarget = r.Supply.raycastTarget = false;
                AvText.Fit(r.Front, false);
                AvText.Fit(r.Ratio, false);
                AvText.Fit(r.Trench, false);
                AvText.Fit(r.Siege, false);
                AvText.Fit(r.Supply, false);
                r.Front.overflowMode = TextOverflowModes.Ellipsis;
                r.Rect.gameObject.SetActive(false);
                rows[i] = r;
            }

            emptyNote = new AvNote(Rect, AvTextRole.ProseSmall) { MinHeight = 22f };
            emptyNote.Set("No active frontlines to report.");
            Restyle();
        }

        public void Bind(List<FrontSiegeRowData> items)
        {
            int next = items != null ? Mathf.Min(items.Count, MaxRows) : 0;
            bool changed = next != count;
            count = next;
            emptyNote.SetShown(count == 0);

            for (int i = 0; i < MaxRows; i++)
            {
                LedgerSlot r = rows[i];
                bool show = i < count;
                AvBind.Active(r.Rect, show);
                if (!show) continue;
                FrontSiegeRowData d = items[i];
                AvText.Set(r.Front, d.Name);
                AvText.Set(r.Ratio, d.RatioText);
                AvText.Set(r.Trench, d.TrenchText);
                AvText.Set(r.Siege, d.SiegeText);
                AvText.Set(r.Supply, d.SupplyText);
                r.LowSupply = d.LowSupply;
                r.Favorable = d.FavorableRatio;
                r.Unfavorable = d.UnfavorableRatio;
                PaintRow(r);
            }
            if (changed) Changed();
        }

        public override float Measure(float width) => HeadH + (count == 0 ? 24f : count * RowH);

        public override void Place(AvSlot s)
        {
            base.Place(s);
            const float pad = 6f, gap = 6f, wRatio = 48f, wTrench = 104f, wSiege = 74f, wSup = 42f;
            float wFront = Mathf.Max(60f, s.W - wRatio - wTrench - wSiege - wSup - 2f * pad - 4f * gap);
            float x0 = pad, x1 = x0 + wFront + gap, x2 = x1 + wRatio + gap, x3 = x2 + wTrench + gap, x4 = x3 + wSiege + gap;

            AvLay.Place(headers[0].rectTransform, x0, 0f, wFront, HeadH);
            AvLay.Place(headers[1].rectTransform, x1, 0f, wRatio, HeadH);
            AvLay.Place(headers[2].rectTransform, x2, 0f, wTrench, HeadH);
            AvLay.Place(headers[3].rectTransform, x3, 0f, wSiege, HeadH);
            AvLay.Place(headers[4].rectTransform, x4, 0f, wSup, HeadH);
            AvLay.Place(headRule.rectTransform, 0f, HeadH - 1f, s.W, 1f);

            if (count == 0)
            {
                emptyNote.Place(new AvSlot(pad, HeadH + 2f, s.W - 2f * pad, 20f));
                return;
            }
            for (int i = 0; i < count; i++)
            {
                LedgerSlot r = rows[i];
                AvLay.Place(r.Rect, 0f, HeadH + i * RowH, s.W, RowH);
                AvLay.Place(r.Hairline.rectTransform, 0f, RowH - 1f, s.W, 1f);
                AvLay.Place(r.Front.rectTransform, x0, 0f, wFront, RowH);
                AvLay.Place(r.Ratio.rectTransform, x1, 0f, wRatio, RowH);
                AvLay.Place(r.Trench.rectTransform, x2, 0f, wTrench, RowH);
                AvLay.Place(r.Siege.rectTransform, x3, 0f, wSiege, RowH);
                AvLay.Place(r.Supply.rectTransform, x4, 0f, wSup, RowH);
            }
        }

        public override void Restyle()
        {
            for (int i = 0; i < 5; i++) headers[i].color = AvInk.Dim;
            headRule.color = AvInk.Hairline;
            emptyNote.Restyle();
            for (int i = 0; i < MaxRows; i++) PaintRow(rows[i]);
        }

        private static void PaintRow(LedgerSlot r)
        {
            r.Hairline.color = AvInk.Hairline.WithAlpha(0.4f);
            r.Front.color = AvInk.Ink;
            r.Ratio.color = r.Unfavorable ? AvInk.State(AvState.Danger) : r.Favorable ? AvInk.State(AvState.Ready) : AvInk.Dim;
            r.Trench.color = AvInk.Dim;
            r.Siege.color = AvInk.Ink;
            r.Supply.color = r.LowSupply ? AvInk.State(AvState.Caution) : AvInk.Ink;
        }
    }

    // Pure read-only Urban Siege strongpoints summary across fortified cities/zones.
    private sealed class StrUrbanSiegeWatchPart : AvPart
    {
        private const int MaxRows = 10;
        private const float RowH = 26f;

        private readonly UrbanSlot[] rows = new UrbanSlot[MaxRows];
        private int count;

        private sealed class UrbanSlot
        {
            public RectTransform Rect;
            public Image Hairline;
            public TMP_Text ZoneText, DetailText;
            public bool Friendly;
        }

        public StrUrbanSiegeWatchPart(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "UrbanSiegeWatch");
            for (int i = 0; i < MaxRows; i++)
            {
                var r = new UrbanSlot { Rect = AvLay.Child(Rect, "UrbanRow" + i) };
                r.Hairline = AvLay.Solid(r.Rect, "Rule", Color.clear);
                r.Hairline.raycastTarget = false;
                r.ZoneText = AvText.Make(r.Rect, "Zone", AvTextRole.ProseSmall, string.Empty);
                r.DetailText = AvText.Make(r.Rect, "Detail", AvTextRole.DataSmall, string.Empty, TextAlignmentOptions.MidlineRight);
                r.ZoneText.raycastTarget = r.DetailText.raycastTarget = false;
                AvText.Fit(r.ZoneText, false);
                AvText.Fit(r.DetailText, false);
                r.Rect.gameObject.SetActive(false);
                rows[i] = r;
            }
            Restyle();
        }

        public void Bind(List<UrbanZoneRowData> items)
        {
            int next = items != null ? Mathf.Min(items.Count, MaxRows) : 0;
            bool changed = next != count;
            count = next;
            for (int i = 0; i < MaxRows; i++)
            {
                UrbanSlot r = rows[i];
                bool show = i < count;
                AvBind.Active(r.Rect, show);
                if (!show) continue;
                UrbanZoneRowData d = items[i];
                r.Friendly = d.Friendly;
                AvText.Set(r.ZoneText, (d.Friendly ? "[OURS] " : "[HOSTILE] ") + d.ZoneName);
                AvText.Set(r.DetailText, "Urban Tier " + d.Tier.ToString(CultureInfo.InvariantCulture) + " · " +
                                         d.IntactNests.ToString(CultureInfo.InvariantCulture) + "/" +
                                         d.InitialNests.ToString(CultureInfo.InvariantCulture) + " strongpoints");
                PaintRow(r);
            }
            if (changed) Changed();
        }

        public override float Measure(float width) => count * RowH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            const float pad = 6f;
            float rightW = 196f;
            float leftW = Mathf.Max(60f, s.W - rightW - 2f * pad - 6f);
            for (int i = 0; i < count; i++)
            {
                UrbanSlot r = rows[i];
                AvLay.Place(r.Rect, 0f, i * RowH, s.W, RowH);
                AvLay.Place(r.Hairline.rectTransform, 0f, RowH - 1f, s.W, 1f);
                AvLay.Place(r.ZoneText.rectTransform, pad, 0f, leftW, RowH);
                AvLay.Place(r.DetailText.rectTransform, s.W - pad - rightW, 0f, rightW, RowH);
            }
        }

        public override void Restyle()
        {
            for (int i = 0; i < MaxRows; i++) PaintRow(rows[i]);
        }

        private static void PaintRow(UrbanSlot r)
        {
            r.Hairline.color = AvInk.Hairline.WithAlpha(0.35f);
            r.ZoneText.color = r.Friendly ? StrUiKit.FriendlyBlue() : AvInk.Hostile;
            r.DetailText.color = AvInk.Dim;
        }
    }

    // Pure read-only Fog of War Enemy Reconnaissance Ledger (estimated force bands, confidence %, last-seen age).
    private sealed class StrReconZonesPart : AvPart
    {
        private const int MaxRows = 24;
        private const float HeadH = 20f, RowH = 28f;

        private readonly TMP_Text[] headers = new TMP_Text[4];
        private readonly Image headRule;
        private readonly ReconSlot[] rows = new ReconSlot[MaxRows];
        private readonly AvNote emptyNote;
        private int count;

        private sealed class ReconSlot
        {
            public RectTransform Rect;
            public Image Hairline;
            public TMP_Text Sector, Estimate, Confidence, Age;
            public bool Fresh, LowConf;
        }

        public StrReconZonesPart(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "ReconZonesLedger");
            string[] cols = { "HOSTILE SECTOR", "EST. FORCE", "CONF.", "AGE" };
            for (int i = 0; i < 4; i++)
            {
                headers[i] = AvText.Make(Rect, "H" + i, AvTextRole.Label, cols[i],
                    i >= 1 ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.MidlineLeft);
                headers[i].fontStyle = FontStyles.UpperCase;
                headers[i].raycastTarget = false;
                AvText.Fit(headers[i], false);
            }
            headRule = AvLay.Solid(Rect, "HeadRule", Color.clear);
            headRule.raycastTarget = false;

            for (int i = 0; i < MaxRows; i++)
            {
                var r = new ReconSlot { Rect = AvLay.Child(Rect, "ReconRow" + i) };
                r.Hairline = AvLay.Solid(r.Rect, "Rule", Color.clear);
                r.Hairline.raycastTarget = false;
                r.Sector = AvText.Make(r.Rect, "Sec", AvTextRole.ProseSmall, string.Empty);
                r.Estimate = AvText.Make(r.Rect, "Est", AvTextRole.DataStrong, string.Empty, TextAlignmentOptions.MidlineRight);
                r.Confidence = AvText.Make(r.Rect, "Conf", AvTextRole.DataSmall, string.Empty, TextAlignmentOptions.MidlineRight);
                r.Age = AvText.Make(r.Rect, "Age", AvTextRole.DataSmall, string.Empty, TextAlignmentOptions.MidlineRight);
                r.Sector.raycastTarget = r.Estimate.raycastTarget = r.Confidence.raycastTarget = r.Age.raycastTarget = false;
                AvText.Fit(r.Sector, false);
                AvText.Fit(r.Estimate, false);
                AvText.Fit(r.Confidence, false);
                AvText.Fit(r.Age, false);
                r.Sector.overflowMode = TextOverflowModes.Ellipsis;
                r.Rect.gameObject.SetActive(false);
                rows[i] = r;
            }

            emptyNote = new AvNote(Rect, AvTextRole.ProseSmall) { MinHeight = 22f };
            emptyNote.Set("No enemy sectors currently reconnoitered.");
            Restyle();
        }

        public void Bind(in WarSnapshotView snap, List<WarReconZoneView> items, float gameTime)
        {
            int next = items != null ? Mathf.Min(items.Count, MaxRows) : 0;
            bool changed = next != count;
            count = next;
            emptyNote.SetShown(count == 0);

            for (int i = 0; i < MaxRows; i++)
            {
                ReconSlot r = rows[i];
                bool show = i < count;
                AvBind.Active(r.Rect, show);
                if (!show) continue;

                WarReconZoneView rz = items[i];
                string zn = StrGeneralSeatModel.ZoneName(in snap, rz.ZoneId);
                string sector = string.IsNullOrEmpty(zn) ? "Sector #" + rz.ZoneId.ToString(CultureInfo.InvariantCulture) : StrUiKit.MixedTitle(zn);
                if (rz.TrenchStage > 0) sector += " · T" + rz.TrenchStage.ToString(CultureInfo.InvariantCulture);
                if (rz.UrbanTier > 0) sector += " · U" + rz.UrbanTier.ToString(CultureInfo.InvariantCulture);

                AvText.Set(r.Sector, sector);
                AvText.Set(r.Estimate, StrGeneralSeatModel.FormatReconEstimate(in rz));
                AvText.Set(r.Confidence, AvNum.PercentWhole(rz.Confidence01));
                string age = StrGeneralSeatModel.FormatReconAge(gameTime, rz.LastObservedGameTime);
                AvText.Set(r.Age, age);

                r.Fresh = string.Equals(age, "LIVE", StringComparison.Ordinal);
                r.LowConf = rz.Confidence01 < 0.45f;
                PaintRow(r);
            }
            if (changed) Changed();
        }

        public override float Measure(float width) => HeadH + (count == 0 ? 24f : count * RowH);

        public override void Place(AvSlot s)
        {
            base.Place(s);
            const float pad = 6f, gap = 6f, wEst = 66f, wConf = 46f, wAge = 58f;
            float wSec = Mathf.Max(60f, s.W - wEst - wConf - wAge - 2f * pad - 3f * gap);
            float x0 = pad, x1 = x0 + wSec + gap, x2 = x1 + wEst + gap, x3 = x2 + wConf + gap;

            AvLay.Place(headers[0].rectTransform, x0, 0f, wSec, HeadH);
            AvLay.Place(headers[1].rectTransform, x1, 0f, wEst, HeadH);
            AvLay.Place(headers[2].rectTransform, x2, 0f, wConf, HeadH);
            AvLay.Place(headers[3].rectTransform, x3, 0f, wAge, HeadH);
            AvLay.Place(headRule.rectTransform, 0f, HeadH - 1f, s.W, 1f);

            if (count == 0)
            {
                emptyNote.Place(new AvSlot(pad, HeadH + 2f, s.W - 2f * pad, 20f));
                return;
            }
            for (int i = 0; i < count; i++)
            {
                ReconSlot r = rows[i];
                AvLay.Place(r.Rect, 0f, HeadH + i * RowH, s.W, RowH);
                AvLay.Place(r.Hairline.rectTransform, 0f, RowH - 1f, s.W, 1f);
                AvLay.Place(r.Sector.rectTransform, x0, 0f, wSec, RowH);
                AvLay.Place(r.Estimate.rectTransform, x1, 0f, wEst, RowH);
                AvLay.Place(r.Confidence.rectTransform, x2, 0f, wConf, RowH);
                AvLay.Place(r.Age.rectTransform, x3, 0f, wAge, RowH);
            }
        }

        public override void Restyle()
        {
            for (int i = 0; i < 4; i++) headers[i].color = AvInk.Dim;
            headRule.color = AvInk.Hairline;
            emptyNote.Restyle();
            for (int i = 0; i < MaxRows; i++) PaintRow(rows[i]);
        }

        private static void PaintRow(ReconSlot r)
        {
            r.Hairline.color = AvInk.Hairline.WithAlpha(0.38f);
            r.Sector.color = AvInk.Ink;
            r.Estimate.color = r.LowConf ? AvInk.Dim : AvInk.Hostile;
            r.Confidence.color = r.LowConf ? AvInk.State(AvState.Caution) : AvInk.Dim;
            r.Age.color = r.Fresh ? AvInk.State(AvState.Ready) : AvInk.Dim;
        }
    }

    // Pure read-only Spotted Enemy Commanders / Command Trucks list.
    private sealed class StrSpottedGeneralsPart : AvPart
    {
        private const int MaxRows = 10;
        private const float RowH = 28f;

        private readonly SpotSlot[] rows = new SpotSlot[MaxRows];
        private readonly AvNote emptyNote;
        private int count;

        private sealed class SpotSlot
        {
            public RectTransform Rect;
            public Image Hairline;
            public TMP_Text NameText, StatusText, AgeText;
            public bool InTransit;
        }

        public StrSpottedGeneralsPart(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "SpottedGenerals");
            for (int i = 0; i < MaxRows; i++)
            {
                var r = new SpotSlot { Rect = AvLay.Child(Rect, "SpotRow" + i) };
                r.Hairline = AvLay.Solid(r.Rect, "Rule", Color.clear);
                r.Hairline.raycastTarget = false;
                r.NameText = AvText.Make(r.Rect, "Name", AvTextRole.Prose, string.Empty);
                r.StatusText = AvText.Make(r.Rect, "Status", AvTextRole.DataStrong, string.Empty, TextAlignmentOptions.MidlineRight);
                r.AgeText = AvText.Make(r.Rect, "Age", AvTextRole.DataSmall, string.Empty, TextAlignmentOptions.MidlineRight);
                r.NameText.raycastTarget = r.StatusText.raycastTarget = r.AgeText.raycastTarget = false;
                AvText.Fit(r.NameText, false);
                AvText.Fit(r.StatusText, false);
                AvText.Fit(r.AgeText, false);
                r.Rect.gameObject.SetActive(false);
                rows[i] = r;
            }

            emptyNote = new AvNote(Rect, AvTextRole.ProseSmall) { MinHeight = 22f };
            emptyNote.Set("No enemy commanders currently tracked");
            Restyle();
        }

        public void Bind(List<WarSpottedGeneralView> spotted, float gameTime)
        {
            int next = spotted != null ? Mathf.Min(spotted.Count, MaxRows) : 0;
            bool changed = next != count;
            count = next;
            emptyNote.SetShown(count == 0);

            for (int i = 0; i < MaxRows; i++)
            {
                SpotSlot r = rows[i];
                bool show = i < count;
                AvBind.Active(r.Rect, show);
                if (!show) continue;
                WarSpottedGeneralView sg = spotted[i];
                r.InTransit = sg.InTransit;
                AvText.Set(r.NameText, string.IsNullOrEmpty(sg.Name) ? "Enemy Commander #" + sg.GeneralId.ToString(CultureInfo.InvariantCulture) : sg.Name);
                AvText.Set(r.StatusText, sg.InTransit ? "IN TRANSIT" : "STATIONED");
                AvText.Set(r.AgeText, StrGeneralSeatModel.FormatReconAge(gameTime, sg.LastSeenGameTime));
                PaintRow(r);
            }
            if (changed) Changed();
        }

        public override float Measure(float width) => count == 0 ? 24f : count * RowH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            const float pad = 6f, gap = 6f, wSt = 92f, wAge = 64f;
            if (count == 0)
            {
                emptyNote.Place(new AvSlot(pad, 2f, s.W - 2f * pad, 20f));
                return;
            }
            float wName = Mathf.Max(60f, s.W - wSt - wAge - 2f * pad - 2f * gap);
            float xSt = pad + wName + gap;
            float xAge = xSt + wSt + gap;
            for (int i = 0; i < count; i++)
            {
                SpotSlot r = rows[i];
                AvLay.Place(r.Rect, 0f, i * RowH, s.W, RowH);
                AvLay.Place(r.Hairline.rectTransform, 0f, RowH - 1f, s.W, 1f);
                AvLay.Place(r.NameText.rectTransform, pad, 0f, wName, RowH);
                AvLay.Place(r.StatusText.rectTransform, xSt, 0f, wSt, RowH);
                AvLay.Place(r.AgeText.rectTransform, xAge, 0f, wAge, RowH);
            }
        }

        public override void Restyle()
        {
            emptyNote.Restyle();
            for (int i = 0; i < MaxRows; i++) PaintRow(rows[i]);
        }

        private static void PaintRow(SpotSlot r)
        {
            r.Hairline.color = AvInk.Hairline.WithAlpha(0.38f);
            r.NameText.color = AvInk.Ink;
            r.StatusText.color = r.InTransit ? AvInk.State(AvState.Caution) : AvInk.Hostile;
            r.AgeText.color = AvInk.Dim;
        }
    }

    // Pure read-only stacked Modifier list (NO pagination, NO side switcher, NO buttons).
    private sealed class StrReadOnlyModifierList : AvPart
    {
        private const int MaxRows = 16;
        private const float HeadH = 20f, RowH = 26f;

        private readonly TMP_Text[] headers = new TMP_Text[3];
        private readonly Image headRule;
        private readonly ModSlot[] rows = new ModSlot[MaxRows];
        private readonly AvNote emptyNote;
        private int count;

        private sealed class ModSlot
        {
            public RectTransform Rect;
            public Image Hairline;
            public TMP_Text Name, Effect, Left;
            public bool Positive, Perm;
        }

        public StrReadOnlyModifierList(RectTransform parent, string emptyText)
        {
            Rect = AvLay.Child(parent, "ReadOnlyModList");
            string[] cols = { "MODIFIER", "EFFECT", "LEFT" };
            for (int i = 0; i < 3; i++)
            {
                headers[i] = AvText.Make(Rect, "H" + i, AvTextRole.Label, cols[i],
                    i == 2 ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.MidlineLeft);
                headers[i].fontStyle = FontStyles.UpperCase;
                headers[i].raycastTarget = false;
                AvText.Fit(headers[i], false);
            }
            headRule = AvLay.Solid(Rect, "HeadRule", Color.clear);
            headRule.raycastTarget = false;

            for (int i = 0; i < MaxRows; i++)
            {
                var r = new ModSlot { Rect = AvLay.Child(Rect, "ModRow" + i) };
                r.Hairline = AvLay.Solid(r.Rect, "Rule", Color.clear);
                r.Hairline.raycastTarget = false;
                r.Name = AvText.Make(r.Rect, "Name", AvTextRole.ProseSmall, string.Empty);
                r.Effect = AvText.Make(r.Rect, "Effect", AvTextRole.DataSmall, string.Empty);
                r.Left = AvText.Make(r.Rect, "Left", AvTextRole.DataSmall, string.Empty, TextAlignmentOptions.MidlineRight);
                r.Name.raycastTarget = r.Effect.raycastTarget = r.Left.raycastTarget = false;
                AvText.Fit(r.Name, false);
                AvText.Fit(r.Effect, false);
                AvText.Fit(r.Left, false);
                r.Name.overflowMode = TextOverflowModes.Ellipsis;
                r.Rect.gameObject.SetActive(false);
                rows[i] = r;
            }

            emptyNote = new AvNote(Rect, AvTextRole.ProseSmall) { MinHeight = 20f };
            emptyNote.Set(emptyText);
            Restyle();
        }

        public void Bind(List<WarModifierRow> items, float gameTime)
        {
            int next = items != null ? Mathf.Min(items.Count, MaxRows) : 0;
            bool changed = next != count;
            count = next;
            emptyNote.SetShown(count == 0);

            for (int i = 0; i < MaxRows; i++)
            {
                ModSlot r = rows[i];
                bool show = i < count;
                AvBind.Active(r.Rect, show);
                if (!show) continue;
                WarModifierRow m = items[i];
                string label = StrUiKit.MixedTitle(m.Label) + (m.Copies > 1 ? " ×" + m.Copies.ToString(CultureInfo.InvariantCulture) : string.Empty);
                AvText.Set(r.Name, label);
                AvText.Set(r.Effect, m.Effect.ToLowerInvariant());
                string ttl = WarIntel.TtlText(m.Until, gameTime).ToLowerInvariant();
                AvText.Set(r.Left, ttl);
                r.Positive = !m.Effect.StartsWith("-", StringComparison.Ordinal) && !string.Equals(m.Effect, "FROZEN", StringComparison.Ordinal);
                r.Perm = string.Equals(ttl, "perm", StringComparison.Ordinal);
                PaintRow(r);
            }
            if (changed) Changed();
        }

        public override float Measure(float width) => HeadH + (count == 0 ? 22f : count * RowH);

        public override void Place(AvSlot s)
        {
            base.Place(s);
            const float pad = 6f, gap = 6f, wEffect = 148f, wLeft = 52f;
            float wName = Mathf.Max(50f, s.W - wEffect - wLeft - 2f * pad - 2f * gap);
            float x0 = pad, x1 = x0 + wName + gap, x2 = x1 + wEffect + gap;

            AvLay.Place(headers[0].rectTransform, x0, 0f, wName, HeadH);
            AvLay.Place(headers[1].rectTransform, x1, 0f, wEffect, HeadH);
            AvLay.Place(headers[2].rectTransform, x2, 0f, wLeft, HeadH);
            AvLay.Place(headRule.rectTransform, 0f, HeadH - 1f, s.W, 1f);

            if (count == 0)
            {
                emptyNote.Place(new AvSlot(pad, HeadH + 2f, s.W - 2f * pad, 18f));
                return;
            }
            for (int i = 0; i < count; i++)
            {
                ModSlot r = rows[i];
                AvLay.Place(r.Rect, 0f, HeadH + i * RowH, s.W, RowH);
                AvLay.Place(r.Hairline.rectTransform, 0f, RowH - 1f, s.W, 1f);
                AvLay.Place(r.Name.rectTransform, x0, 0f, wName, RowH);
                AvLay.Place(r.Effect.rectTransform, x1, 0f, wEffect, RowH);
                AvLay.Place(r.Left.rectTransform, x2, 0f, wLeft, RowH);
            }
        }

        public override void Restyle()
        {
            for (int i = 0; i < 3; i++) headers[i].color = AvInk.Dim;
            headRule.color = AvInk.Hairline;
            emptyNote.Restyle();
            for (int i = 0; i < MaxRows; i++) PaintRow(rows[i]);
        }

        private static void PaintRow(ModSlot r)
        {
            r.Hairline.color = AvInk.Hairline.WithAlpha(0.38f);
            r.Name.color = AvInk.Ink;
            r.Effect.color = r.Positive ? AvInk.State(AvState.Ready) : AvInk.State(AvState.Danger);
            r.Left.color = r.Perm ? AvInk.Muted : AvInk.Ink;
        }
    }

    // Pure read-only 3-tile Naval / Air / Fortifications posture strip driven by AssetsIntel.
    private sealed class StrTheaterPosturePart : AvPart
    {
        private readonly AvFrame[] frames = new AvFrame[3];
        private readonly TMP_Text[] keys = new TMP_Text[3];
        private readonly TMP_Text[] icons = new TMP_Text[3];
        private readonly TMP_Text[] vals = new TMP_Text[3];
        private readonly TMP_Text[] subs = new TMP_Text[3];

        public StrTheaterPosturePart(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "TheaterPosture");
            string[] titles = { "NAVAL", "AIR PICTURE", "FORTIFICATIONS" };
            AvIcon[] glyphs = { AvIcon.Ship, AvIcon.Plane, AvIcon.ShieldLock };
            for (int i = 0; i < 3; i++)
            {
                frames[i] = AvFrame.Add(Rect, "Tile" + i, default);
                frames[i].Radius = 0f;
                frames[i].Stroke = 1f;
                frames[i].raycastTarget = false;
                keys[i] = AvText.Make(Rect, "K" + i, AvTextRole.Label, titles[i]);
                keys[i].fontStyle = FontStyles.UpperCase;
                icons[i] = AvIcons.Make(Rect, glyphs[i], 15f, Color.white);
                vals[i] = AvText.Make(Rect, "V" + i, AvTextRole.Head, "--");
                subs[i] = AvText.Make(Rect, "S" + i, AvTextRole.ProseSmall, string.Empty);
                keys[i].raycastTarget = icons[i].raycastTarget = vals[i].raycastTarget = subs[i].raycastTarget = false;
                AvText.Fit(keys[i], false);
                AvText.Fit(vals[i], false);
                AvText.Fit(subs[i], false);
            }
            Restyle();
        }

        public void Bind(in WarTheaterAssetsIntelView a, string docLabel, string opsCostFactor)
        {
            AvText.Set(vals[0], a.NavalPatrols.ToString(CultureInfo.InvariantCulture) + " patrols");
            AvText.Set(subs[0], a.NavalScreens.ToString(CultureInfo.InvariantCulture) + " screens");

            AvText.Set(vals[1], a.FriendlyAirSorties.ToString(CultureInfo.InvariantCulture) + " sorties");
            AvText.Set(subs[1], a.EnemyAirSpotted.ToString(CultureInfo.InvariantCulture) + " hostile air");

            AvText.Set(vals[2], a.ActiveTrenchLines.ToString(CultureInfo.InvariantCulture) + " trenches · " + a.ActiveUrbanSieges.ToString(CultureInfo.InvariantCulture) + " sieges");
            AvText.Set(subs[2], docLabel + " · OPS " + opsCostFactor);
        }

        public override float Measure(float width) => 62f;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float colW = AvFlowMath.ColumnWidth(s.W, 3, 6f);
            for (int i = 0; i < 3; i++)
            {
                float x = i * (colW + 6f);
                float ix = x + 8f, iw = Mathf.Max(20f, colW - 16f);
                AvLay.Place(frames[i].rectTransform, x, 0f, colW, s.H);
                AvLay.Place(keys[i].rectTransform, ix, 6f, Mathf.Max(20f, iw - 18f), 14f);
                AvLay.Place(icons[i].rectTransform, x + colW - 8f - 15f, 5f, 15f, 15f);
                AvLay.Place(vals[i].rectTransform, ix, 21f, iw, 18f);
                AvLay.Place(subs[i].rectTransform, ix, 40f, iw, 16f);
            }
        }

        public override void Restyle()
        {
            Color select = AvStyleHost.FuiColor("select", AvTheme.Accent);
            for (int i = 0; i < 3; i++)
            {
                frames[i].Paint(AvInk.Surface, AvInk.Hairline.WithAlpha(0.42f));
                keys[i].color = AvInk.Dim;
                icons[i].color = select.WithAlpha(0.6f);
                vals[i].color = AvInk.Ink;
                subs[i].color = AvInk.Dim;
            }
        }
    }

    // Pure read-only recent world events / ground wire feed.
    private sealed class StrReadOnlyEventFeedPart : AvPart
    {
        private const int MaxLines = 6;
        private const float LineH = 24f;

        private readonly FeedSlot[] rows = new FeedSlot[MaxLines];
        private readonly AvNote emptyNote;
        private int count;

        private sealed class FeedSlot
        {
            public RectTransform Rect;
            public Image Hairline;
            public TMP_Text StampText, BodyText;
        }

        public StrReadOnlyEventFeedPart(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "ReadOnlyEventFeed");
            for (int i = 0; i < MaxLines; i++)
            {
                var r = new FeedSlot { Rect = AvLay.Child(Rect, "FeedLine" + i) };
                r.Hairline = AvLay.Solid(r.Rect, "Rule", Color.clear);
                r.Hairline.raycastTarget = false;
                r.StampText = AvText.Make(r.Rect, "Stamp", AvTextRole.DataSmall, string.Empty);
                r.BodyText = AvText.Make(r.Rect, "Body", AvTextRole.ProseSmall, string.Empty);
                r.StampText.raycastTarget = r.BodyText.raycastTarget = false;
                AvText.Fit(r.StampText, false);
                AvText.Fit(r.BodyText, false);
                r.BodyText.overflowMode = TextOverflowModes.Ellipsis;
                r.Rect.gameObject.SetActive(false);
                rows[i] = r;
            }
            emptyNote = new AvNote(Rect, AvTextRole.ProseSmall) { MinHeight = 20f };
            emptyNote.Set("No recent theater dispatches.");
            Restyle();
        }

        public void Bind(List<EventFeedLineData> items)
        {
            int next = items != null ? Mathf.Min(items.Count, MaxLines) : 0;
            bool changed = next != count;
            count = next;
            emptyNote.SetShown(count == 0);

            for (int i = 0; i < MaxLines; i++)
            {
                FeedSlot r = rows[i];
                bool show = i < count;
                AvBind.Active(r.Rect, show);
                if (!show) continue;
                EventFeedLineData d = items[i];
                AvText.Set(r.StampText, d.Stamp);
                AvText.Set(r.BodyText, "[" + d.Category + "] " + d.Text);
            }
            if (changed) Changed();
        }

        public override float Measure(float width) => count == 0 ? 22f : count * LineH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            const float pad = 6f, stampW = 48f, gap = 6f;
            if (count == 0)
            {
                emptyNote.Place(new AvSlot(pad, 2f, s.W - 2f * pad, 18f));
                return;
            }
            float bodyW = Mathf.Max(60f, s.W - stampW - 2f * pad - gap);
            for (int i = 0; i < count; i++)
            {
                FeedSlot r = rows[i];
                AvLay.Place(r.Rect, 0f, i * LineH, s.W, LineH);
                AvLay.Place(r.Hairline.rectTransform, 0f, LineH - 1f, s.W, 1f);
                AvLay.Place(r.StampText.rectTransform, pad, 0f, stampW, LineH);
                AvLay.Place(r.BodyText.rectTransform, pad + stampW + gap, 0f, bodyW, LineH);
            }
        }

        public override void Restyle()
        {
            emptyNote.Restyle();
            for (int i = 0; i < MaxLines; i++)
            {
                rows[i].Hairline.color = AvInk.Hairline.WithAlpha(0.32f);
                rows[i].StampText.color = AvInk.Muted;
                rows[i].BodyText.color = AvInk.Ink;
            }
        }
    }
}
