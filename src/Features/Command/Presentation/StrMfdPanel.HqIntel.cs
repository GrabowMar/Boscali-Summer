using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Presentation.Str;

namespace BoscaliSummer.Features.Command.Presentation;

// Tab 2 — HQ & INTEL (Radical Anti-Slop Layout — everything actionable fits above the fold!):
//   1. THEATER DOCTRINE (lifted above fold): 3 1-click Doctrines (TOTAL WAR | FORTRESS | SHADOW WAR) + compact Staff summary
//   2. ECONOMY & RESOURCES: 4 1-click Presets (BALANCED | ARMOR | AIR BLITZ | FORTRESS) + 4 fixed supply/demand resource tiles
//      (6 HOI4 category +/- stepper rows DELETED!)
//   3. DEPLOY BATTLE GROUP: 6 macro Group template cards (proper Primary/Default contrast + ellipsis, NO flat-on-primary!)
//   4. THEATER DIGEST (FOW-safe read-only): 5-row Force Balance + World Event banner (duplicate Event log DELETED!)
// Doctrine, presets and deployment are only there for whoever commands.
internal sealed partial class StrMfdPanel
{
    private const int HqBalanceRowCount = 5;

    private static readonly WarDoctrine[] HqDoctrineOrder =
    {
        WarDoctrine.TotalWar,
        WarDoctrine.Fortress,
        WarDoctrine.ShadowWar,
    };

    private static readonly string[] HqBalanceKeys =
    {
        "Territory",
        "Battle Groups",
        "Air Packages",
        "Supply",
        "Morale / Sieges",
    };

    private static readonly AvIcon[] HqBalanceIcons =
    {
        AvIcon.Territory,
        AvIcon.Shield,
        AvIcon.Plane,
        AvIcon.Truck,
        AvIcon.Flame,
    };

    private AvCard hqDoctrineCard;
    private AvButtons hqDoctrineBar;
    private AvNote hqDoctrineNote;
    private AvNote hqStaffNote;

    private AvCard hqEconomyCard;
    private AvNote hqEconSummary;
    private AvNote hqPresetHead;
    private AvButtons hqPresetBar;
    private StrHqResourceStrip hqResources;

    private AvCard hqDeployCard;
    private AvNote hqDeployNote;
    private StrGroupDeployDeck hqDeployDeck;

    private AvCard hqDigestCard;
    private readonly StrDigestBalanceRow[] hqBalanceRows = new StrDigestBalanceRow[HqBalanceRowCount];
    private StrCardBanner hqWorldEventBanner;

    // What the texts were last built from; the leading true tells them from "never built".
    private (bool Set, WarDoctrine Doctrine, bool Seated) hqDoctrineShown;
    private (int Active, int Posted, int Lost) hqStaffShown;
    private (bool Set, bool Enabled, int Funds, int Income, int Factories, int SyntheticTenths, int EfficiencyPct) hqEconShown;
    private (bool Set, bool Armed, WarGroupTemplate Template, bool HasSpawn, int FrontId) hqDeployShown;
    private (string EventId, int Seconds) worldEventShown;

    private void ComposeHqIntelTab(AvConsole console)
    {
        AvFlow page = console.Page(TabHqIntel);

        // 1. Theater Doctrine (lifted above the fold!) + compact auto-managed Staff summary line.
        hqDoctrineCard = Live(TabHqIntel, page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "THEATER DOCTRINE", brackets: false)));
        AvFlow cf = hqDoctrineCard.Flow;
        hqDoctrineBar = cf.Buttons(
            new AvControl.Spec("TOTAL WAR", () => OnSetDoctrine(WarDoctrine.TotalWar), AvButtonStyle.Toggle),
            new AvControl.Spec("FORTRESS", () => OnSetDoctrine(WarDoctrine.Fortress), AvButtonStyle.Toggle),
            new AvControl.Spec("SHADOW WAR", () => OnSetDoctrine(WarDoctrine.ShadowWar), AvButtonStyle.Toggle));
        for (int i = 0; i < hqDoctrineBar.Controls.Length; i++)
        {
            hqDoctrineBar.Controls[i].SingleLine();
            hqDoctrineBar.Controls[i].SetLabelRole(AvTextRole.Micro);
            AvTip.Set(hqDoctrineBar.Controls[i].Rect, StrGeneralSeatModel.DoctrineEffect(HqDoctrineOrder[i]));
        }
        hqDoctrineNote = cf.Add(new AvNote(cf.Content, AvTextRole.ProseSmall) { CollapseEmpty = true });
        hqStaffNote = cf.Add(new AvNote(cf.Content, AvTextRole.Micro) { CollapseEmpty = true });

        // 2. Economy Presets & Strategic Resources (no 6-row HOI4 +/- steppers!).
        hqEconomyCard = Live(TabHqIntel, page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "ECONOMY & RESOURCES", brackets: false)));
        AvFlow ef = hqEconomyCard.Flow;

        hqEconSummary = ef.Add(new AvNote(ef.Content, AvTextRole.DataSmall, emphasize: true) { CollapseEmpty = true });

        hqPresetHead = ef.Add(new AvNote(ef.Content, AvTextRole.Micro));
        hqPresetHead.Set("FACTORY PRIORITY");
        hqPresetBar = ef.Buttons(
            new AvControl.Spec("BALANCED", () => OnApplyEconomyPreset(WarEconomyPreset.Balanced), AvButtonStyle.Quiet),
            new AvControl.Spec("ARMOR", () => OnApplyEconomyPreset(WarEconomyPreset.ArmorSurge), AvButtonStyle.Quiet),
            new AvControl.Spec("AIR BLITZ", () => OnApplyEconomyPreset(WarEconomyPreset.AirBlitz), AvButtonStyle.Quiet),
            new AvControl.Spec("FORTRESS", () => OnApplyEconomyPreset(WarEconomyPreset.Fortress), AvButtonStyle.Quiet));
        for (int i = 0; i < hqPresetBar.Controls.Length; i++)
        {
            hqPresetBar.Controls[i].SingleLine();
            hqPresetBar.Controls[i].SetLabelRole(AvTextRole.Micro);
        }
        AvTip.Set(hqPresetBar.Controls[0].Rect, "Balanced factory allocation across economy, air, armor, and support.");
        AvTip.Set(hqPresetBar.Controls[1].Rect, "Heavy armor & mechanized production surge.");
        AvTip.Set(hqPresetBar.Controls[2].Rect, "Maximize fighter and helicopter airframe production.");
        AvTip.Set(hqPresetBar.Controls[3].Rect, "Prioritize air defense, artillery, and synthetic resources.");

        hqResources = ef.Add(new StrHqResourceStrip(ef.Content, OnToggleResourceOverlay));

        // 3. Deploy Battle Group card (6 macro templates).
        hqDeployCard = Live(TabHqIntel, page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "DEPLOY BATTLE GROUP", brackets: false)));
        AvFlow df = hqDeployCard.Flow;
        hqDeployNote = df.Add(new AvNote(df.Content, AvTextRole.ProseSmall) { CollapseEmpty = true });
        hqDeployDeck = df.Add(new StrGroupDeployDeck(df.Content, OnDeployGroupAtFrontBase, OnArmDeployGroupOnMap));

        // 4. FOW-Safe Theater Digest card (duplicate tactical log removed — Event log sits right below!).
        hqDigestCard = Live(TabHqIntel, page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "THEATER DIGEST", brackets: false)));
        AvFlow ig = hqDigestCard.Flow;
        for (int i = 0; i < HqBalanceRowCount; i++)
            hqBalanceRows[i] = ig.Add(new StrDigestBalanceRow(ig.Content, HqBalanceKeys[i], HqBalanceIcons[i]));
        hqWorldEventBanner = ig.Add(new StrCardBanner(ig.Content));
    }

    private void ClearHqIntelParts()
    {
        hqDoctrineCard = null;
        hqDoctrineBar = null;
        hqDoctrineNote = null;
        hqStaffNote = null;
        hqEconomyCard = null;
        hqEconSummary = null;
        hqPresetHead = null;
        hqPresetBar = null;
        hqResources = null;
        hqDeployCard = null;
        hqDeployNote = null;
        hqDeployDeck = null;
        hqDigestCard = null;
        for (int i = 0; i < hqBalanceRows.Length; i++) hqBalanceRows[i] = null;
        hqWorldEventBanner = null;
        hqDoctrineShown = default;
        hqStaffShown = default;
        hqEconShown = default;
        hqDeployShown = default;
        worldEventShown = default;
    }

    private void RenderHqIntelPage(in WarSnapshotView snap, WarSeatView seat, byte side, bool canCommand)
    {
        // 1. Theater Doctrine + compact Staff summary.
        WarDoctrine activeDoc = WarState.GetDoctrine(side);
        hqDoctrineBar.SetShown(canCommand);
        for (int i = 0; i < HqDoctrineOrder.Length; i++)
            hqDoctrineBar.Controls[i].Latched = activeDoc == HqDoctrineOrder[i];
        if (hqDoctrineShown != (true, activeDoc, canCommand))
        {
            hqDoctrineShown = (true, activeDoc, canCommand);
            hqDoctrineNote.Set(
                activeDoc == WarDoctrine.None
                    ? (canCommand ? "Select a theater doctrine for faction-wide bonuses." : "No theater doctrine enacted.")
                    : StrGeneralSeatModel.DoctrineLabel(activeDoc) + " · " + StrGeneralSeatModel.DoctrineEffect(activeDoc),
                activeDoc == WarDoctrine.None ? AvState.Inert : AvState.Ready);
        }

        int aliveStaff = 0, assignedStaff = 0, kiaStaff = 0;
        for (int i = 0; i < scratch.Generals.Count; i++)
        {
            WarGeneralView g = scratch.Generals[i];
            if (!g.IsAlive) { kiaStaff++; continue; }
            aliveStaff++;
            if (g.AttachmentKind != WarGeneralAttachmentKind.Unassigned) assignedStaff++;
        }
        if (hqStaffShown != (aliveStaff, assignedStaff, kiaStaff))
        {
            hqStaffShown = (aliveStaff, assignedStaff, kiaStaff);
            string staffLine = aliveStaff > 0
                ? "COMMAND STAFF: " + aliveStaff.ToString(CultureInfo.InvariantCulture) + " active (" +
                  assignedStaff.ToString(CultureInfo.InvariantCulture) + " posted" +
                  (kiaStaff > 0 ? ", " + kiaStaff.ToString(CultureInfo.InvariantCulture) + " KIA" : string.Empty) +
                  ") · Auto-assigned to HQ & fronts"
                : string.Empty;
            hqStaffNote.Set(staffLine, kiaStaff > 0 ? AvState.Caution : AvState.Inert);
        }

        // 2. Economy Presets & Strategic Resources.
        WarCategoryProductionView prod = WarState.ReadCategoryProduction(side);
        WarEconomyTelemetryView econ = WarState.ReadEconomyTelemetry(side);
        bool prodEnabled = prod.Enabled;

        hqPresetHead.SetShown(prodEnabled && canCommand);
        hqPresetBar.SetShown(prodEnabled && canCommand);
        hqResources.SetShown(prodEnabled);

        bool shortage = prodEnabled && hqResources.Bind(in econ);
        bool hasPool = WarState.TryGetPool(side, out WarPoolView pool);
        var economy = !prodEnabled ? (true, false, 0, 0, 0, 0, 0)
            : (true, true, Mathf.RoundToInt(hasPool ? pool.Balance : econ.Funds), hasPool ? Mathf.RoundToInt(pool.IncomePerMin) : -1,
                prod.IntactFactories, Mathf.RoundToInt(prod.SyntheticCapacity * 10f), Mathf.RoundToInt(prod.IndustrialEfficiencyPct));
        if (hqEconShown != economy)
        {
            hqEconShown = economy;
            hqEconSummary.Set(
                !prodEnabled
                    ? "Factory production is disabled for this mission."
                    : "$" + hqEconShown.Funds.ToString(CultureInfo.InvariantCulture) + "M" +
                      (hasPool ? " (+$" + hqEconShown.Income.ToString(CultureInfo.InvariantCulture) + "M per min)" : string.Empty) +
                      " · " + prod.IntactFactories.ToString(CultureInfo.InvariantCulture) + " factories" +
                      (hqEconShown.SyntheticTenths > 0 ? " +" + AvNum.Fixed(prod.SyntheticCapacity, 1) + " synthetic" : string.Empty) +
                      " · " + hqEconShown.EfficiencyPct.ToString(CultureInfo.InvariantCulture) + "% efficiency",
                prodEnabled ? AvState.Info : AvState.Inert);
        }

        // 3. Deploy Battle Group (6 macro templates) — never hijacked by global causal toast!
        hqDeployCard.SetShown(canCommand);
        if (canCommand)
        {
            StrGeneralSeatModel.CollectSpawnZones(in snap, side, scratch.SpawnZones);
            bool hasSpawn = scratch.SpawnZones.Count > 0;
            var deploy = (true, CommandOverlayState.ActiveStrTool == StrMapTool.DeployGroup, CommandOverlayState.PendingGroupTemplate, hasSpawn, selectedFrontId);
            if (hqDeployShown != deploy)
            {
                hqDeployShown = deploy;
                hqDeployNote.Set(
                    hqDeployShown.Armed
                        ? "CLICK A FRIENDLY BASE OR FACTORY ON MAP TO DEPLOY " +
                          StrGeneralSeatModel.GroupTemplateLabel(hqDeployShown.Template).ToUpperInvariant() + "."
                        : !hasSpawn
                            ? "No friendly airbase or factory available for deployment."
                            : "DEPLOY spawns at your nearest base" +
                              (selectedFrontId > 0 ? " for Front #" + selectedFrontId.ToString(CultureInfo.InvariantCulture) : string.Empty) +
                              ", or click BASE to pick on map.",
                    hqDeployShown.Armed ? AvState.Caution : hasSpawn ? AvState.Info : AvState.Inert);
            }
            hqDeployDeck.SetShown(hasSpawn);
            if (hasSpawn) hqDeployDeck.Bind(WarState.ReadGroupTemplates(side), hqDeployShown.Armed, hqDeployShown.Template);
        }

        // 4. FOW-Safe Theater Digest.
        RenderTheaterDigest(in snap, side);

        string footer = !canCommand
            ? ReadOnlyFooter(seat, "HQ controls read-only until Commander Seat is taken.")
            : shortage
                ? "Resource deficit slowing factory output · Click a resource to highlight its plants."
                : "Set doctrine, apply an economy preset, or deploy Battle Groups in 1 click.";
        SetFooterWithFeedback(footer, shortage ? AvState.Caution : canCommand ? AvState.Ready : AvState.Inert);
    }

    private void RenderTheaterDigest(in WarSnapshotView snap, byte side)
    {
        byte enemy = WarIntel.EnemyOf(in snap, side);
        bool known = enemy != 0;

        WarSideTally us = WarIntel.Tally(in snap, side);
        WarSideTally them = known ? WarIntel.Tally(in snap, enemy) : default;

        hqBalanceRows[0].Bind(us.Zones, known ? them.Zones : -1);
        hqBalanceRows[1].Bind(us.Groups, known ? them.Groups : -1);
        hqBalanceRows[2].Bind(us.AirPackages, known ? them.AirPackages : -1);
        hqBalanceRows[3].Bind(Percent(us.Supply01), known ? Percent(them.Supply01) : -1, "%");
        hqBalanceRows[4].Bind(Percent(WarState.GetMorale(side) / 100f), known ? Percent(WarState.GetMorale(enemy) / 100f) : -1, "%", CountUrbanSieges(in snap));

        BindWorldEventBanner(in snap, side);
    }

    private static int Percent(float share) => Mathf.RoundToInt(Mathf.Clamp01(share) * 100f);

    private void TickHqIntelClocks(in WarSnapshotView snap, byte side)
    {
        if (hqWorldEventBanner != null) BindWorldEventBanner(in snap, side);
    }

    private void BindWorldEventBanner(in WarSnapshotView snap, byte side)
    {
        WarWorldEventView ev = snap.ActiveWorldEvent;
        hqWorldEventBanner.SetShown(ev.Active);
        if (!ev.Active) return;
        int remSec = Mathf.CeilToInt(Mathf.Max(0f, ev.EndsAt - snap.GameTime));
        if (worldEventShown == (ev.Id, remSec)) return;
        worldEventShown = (ev.Id, remSec);
        string target = ev.TargetSide == 0 ? "Whole theater" : ev.TargetSide == side ? "Our side" : "Enemy side";
        hqWorldEventBanner.Bind(
            ev.PosterId,
            StrUiKit.MixedTitle(ev.Title),
            ev.Summary + " · " + target,
            AvNum.Clock(remSec),
            AvState.Info,
            AvIcon.AlertTriangle);
    }

    private static int CountUrbanSieges(in WarSnapshotView snap)
    {
        int count = 0;
        if (snap.Zones == null) return 0;
        for (int i = 0; i < snap.Zones.Count; i++)
        {
            if (TheaterState.QueryZoneUrban(snap.Zones[i].Id, out int tier, out int intact, out int initial) &&
                (tier > 0 || initial > 0) && intact > 0)
                count++;
        }
        return count;
    }

    private void OnApplyEconomyPreset(WarEconomyPreset preset)
    {
        byte side = WarState.LocalSide;
        if (side == 0 || !WarState.Available) return;
        Feedback(WarState.ApplyEconomyPreset(side, preset), AvUiCue.Confirm);
        Refresh();
    }

    private void OnToggleResourceOverlay(WarResource kind)
    {
        WarResource? filter = CommandOverlayState.ResourceFilter == kind ? null : kind;
        CommandOverlayState.ShowResources(true, filter);
        AvUiSound.Play(AvUiCue.Press);
        Refresh();
    }

    private void OnDeployGroupAtFrontBase(WarGroupTemplate template, bool allowEmergencyBuy)
    {
        if (scratch.SpawnZones.Count == 0)
        {
            Feedback(new WarOrderResult(false, "No friendly base or factory available."), AvUiCue.Caution);
            Refresh();
            return;
        }
        int spawnZoneId = PickBestSpawnZoneId(WarState.ViewerSnapshot, selectedFrontId);
        Feedback(WarState.DeployGroup(template, spawnZoneId, selectedFrontId, allowEmergencyBuy), AvUiCue.Engage);
        Refresh();
    }

    private void OnArmDeployGroupOnMap(WarGroupTemplate template, bool allowEmergencyBuy)
    {
        bool sameArmed = CommandOverlayState.ActiveStrTool == StrMapTool.DeployGroup &&
                         CommandOverlayState.PendingGroupTemplate == template;
        CommandOverlayState.SetPendingGroupDeploy(template, allowEmergencyBuy);
        if (sameArmed)
        {
            CommandOverlayState.SetActiveStrTool(StrMapTool.None);
            AvUiSound.Play(AvUiCue.Release);
            Refresh();
            return;
        }
        ToggleMapTool(StrMapTool.DeployGroup);
    }

    private int PickBestSpawnZoneId(WarSnapshotView snap, int frontId)
    {
        if (scratch.SpawnZones.Count == 0) return 0;
        WarFrontView front = FindFront(frontId);
        if (front.Id != 0 && StrGeneralSeatModel.TryGetFrontCentroid(in snap, in front, out float fx, out float fz))
        {
            int bestId = scratch.SpawnZones[0].Id;
            float bestSq = float.MaxValue;
            for (int i = 0; i < scratch.SpawnZones.Count; i++)
            {
                WarZoneView z = scratch.SpawnZones[i];
                float dx = z.X - fx;
                float dz = z.Z - fz;
                float dSq = dx * dx + dz * dz;
                if (dSq < bestSq) { bestSq = dSq; bestId = z.Id; }
            }
            return bestId;
        }
        return scratch.SpawnZones[0].Id;
    }

    private void OnSetDoctrine(WarDoctrine doctrine)
    {
        byte side = WarState.LocalSide;
        if (side == 0 || !WarState.Available) return;
        Feedback(WarState.SetDoctrine(side, doctrine), AvUiCue.Confirm);
        Refresh();
    }

    // 4 Strategic Resource Tiles (OIL / MTL / RARE / URAN) — gauge plots supply/demand (100% when healthy) and warns only < 90%.
    private sealed class StrHqResourceStrip : AvPart
    {
        private const float TileH = 38f, Gap = 4f;

        private sealed class Tile
        {
            public RectTransform Rect;
            public AvFrame Frame;
            public Image Swatch;
            public TMP_Text Label, Ratio;
            public AvGaugeGraphic Bar;
            public WarResource Kind;
            public bool Shortage, ActiveFilter, Hover;
            public (bool Set, int Supply, int Demand, bool ActiveFilter) Shown;
        }

        private readonly Tile[] tiles = new Tile[4];

        public StrHqResourceStrip(RectTransform parent, Action<WarResource> onClick)
        {
            Rect = AvLay.Child(parent, "HqResourceStrip");
            for (int i = 0; i < 4; i++)
            {
                WarResource kind = (WarResource)i;
                RectTransform rt = AvLay.Child(Rect, "Res_" + kind);
                AvFrame frame = AvFrame.Add(rt, "Frame", default);
                frame.Radius = 0f;
                frame.Stroke = 1f;
                frame.Bracket = 0f;
                AvLay.Fill(frame.rectTransform);

                Image swatch = AvLay.Solid(rt, "Swatch", Color.white);
                string shortName = kind switch
                {
                    WarResource.Oil => "OIL",
                    WarResource.Metals => "METAL",
                    WarResource.RareEarths => "RARE",
                    _ => "URANIUM",
                };
                TMP_Text lbl = AvText.Make(rt, "Lbl", AvTextRole.Micro, shortName, TextAlignmentOptions.MidlineLeft);
                TMP_Text ratio = AvText.Make(rt, "Ratio", AvTextRole.Micro, "0/0", TextAlignmentOptions.MidlineRight);
                AvText.Fit(lbl, false);
                AvText.Fit(ratio, false);

                var barGo = new GameObject("Bar", typeof(RectTransform), typeof(CanvasRenderer));
                barGo.transform.SetParent(rt, false);
                AvGaugeGraphic bar = barGo.AddComponent<AvGaugeGraphic>();
                bar.Shape = AvGaugeShape.Bar;
                bar.raycastTarget = false;

                var t = new Tile { Rect = rt, Frame = frame, Swatch = swatch, Label = lbl, Ratio = ratio, Bar = bar, Kind = kind };
                AvHit hit = AvHit.On(frame);
                hit.Hover = h => { t.Hover = h; PaintTile(t); };
                hit.Click = e => { if (e.button == PointerEventData.InputButton.Left) onClick?.Invoke(t.Kind); };
                tiles[i] = t;
            }
            Restyle();
        }

        public bool Bind(in WarEconomyTelemetryView econ)
        {
            bool anyShortage = false;
            for (int i = 0; i < 4; i++)
            {
                Tile t = tiles[i];
                WarResourceBalanceView bal = default;
                bool found = false;
                if (econ.Resources != null)
                {
                    for (int k = 0; k < econ.Resources.Length; k++)
                    {
                        if (econ.Resources[k].Resource == t.Kind) { bal = econ.Resources[k]; found = true; break; }
                    }
                }
                int sup = found ? bal.TotalSupply : 0;
                int dem = found ? bal.Demand : 0;
                t.Shortage = dem > 0 && sup < dem * 0.90f;
                t.ActiveFilter = CommandOverlayState.ResourcesVisible && CommandOverlayState.ResourceFilter == t.Kind;
                anyShortage |= t.Shortage;
                if (t.Shown == (true, sup, dem, t.ActiveFilter)) continue;
                t.Shown = (true, sup, dem, t.ActiveFilter);

                // Plot supply fulfillment (sup / dem): 100% when covered, drops visibly when in deficit.
                float fulfillment = dem > 0 ? Mathf.Clamp01((float)sup / dem) : 1f;
                AvText.Set(t.Ratio, sup.ToString(CultureInfo.InvariantCulture) + "/" + dem.ToString(CultureInfo.InvariantCulture));
                SetGaugeValue(t.Bar, fulfillment);
                AvTip.Set(t.Frame.rectTransform, WarResources.Label(t.Kind) + " · Supply " + sup + " / Demand " + dem + " · Click to highlight map plants.");
                PaintTile(t);
            }
            return anyShortage;
        }

        public override float Measure(float width) => TileH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float colW = AvFlowMath.ColumnWidth(s.W, 4, Gap);
            for (int i = 0; i < 4; i++)
            {
                Tile t = tiles[i];
                float x = i * (colW + Gap);
                AvLay.Place(t.Rect, x, 0f, colW, s.H);
                AvLay.Place(t.Swatch.rectTransform, 5f, 7f, 3f, 11f);
                AvLay.Place(t.Label.rectTransform, 11f, 4f, Mathf.Max(18f, colW * 0.44f), 16f);
                AvLay.Place(t.Ratio.rectTransform, colW * 0.48f, 4f, Mathf.Max(18f, colW * 0.52f - 5f), 16f);
                AvLay.Place((RectTransform)t.Bar.transform, 5f, s.H - 9f, Mathf.Max(12f, colW - 10f), 4f);
            }
        }

        public override void Restyle()
        {
            for (int i = 0; i < 4; i++)
            {
                tiles[i].Bar.Track = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
                PaintTile(tiles[i]);
            }
        }

        private static void PaintTile(Tile t)
        {
            Color tint = WarResourceMarkers.Tint(t.Kind);
            Color sel = AvInk.Select;
            Color bg = t.ActiveFilter ? Color.Lerp(AvInk.Raised, sel, 0.14f) : t.Hover ? AvInk.Raised : AvInk.Surface;
            Color border = t.ActiveFilter ? sel : t.Shortage ? AvInk.State(AvState.Caution).WithAlpha(0.75f) : AvInk.Hairline.WithAlpha(0.42f);
            t.Frame.Paint(bg, border);
            t.Frame.SetBottomBar(t.ActiveFilter ? 2f : 0f, sel);
            t.Swatch.color = tint;
            t.Label.color = t.ActiveFilter ? sel : AvInk.Ink;
            t.Ratio.color = t.Shortage ? AvInk.State(AvState.Caution) : AvInk.Dim;
            Color fill = t.Shortage ? AvInk.State(AvState.Caution) : tint;
            if (t.Bar.FillColor != fill)
            {
                t.Bar.FillColor = t.Bar.FillEnd = fill;
                t.Bar.SetVerticesDirty();
            }
        }
    }

    // 6 Macro Battle Group Deploy Cards (proper Primary/Default contrast + ellipsis truncation so $cost never collides).
    private sealed class StrGroupDeployDeck : AvPart
    {
        private const int MaxCards = 6;
        private const float RowH = 42f, RowGap = 4f;

        private sealed class Card
        {
            public RectTransform Rect;
            public AvFrame Frame;
            public AvFrame TagPlate;
            public TMP_Text TagText;
            public TMP_Text Title;
            public TMP_Text Sub;
            public AvControl DeployBtn;
            public AvControl MapBtn;
            public WarGroupTemplate Template;
            public bool RushBuy;
            public bool Armed;
            public (bool Set, WarGroupTemplate Template, bool FromStock, int Cost, int Units, string Composition, string Missing, bool Armed) Shown;
        }

        private readonly Card[] cards = new Card[MaxCards];
        private int count;

        public StrGroupDeployDeck(
            RectTransform parent,
            Action<WarGroupTemplate, bool> onDeploy,
            Action<WarGroupTemplate, bool> onPickBase)
        {
            Rect = AvLay.Child(parent, "GroupDeployDeck");
            for (int i = 0; i < MaxCards; i++)
            {
                RectTransform rt = AvLay.Child(Rect, "GrpCard" + i);
                AvFrame frame = AvFrame.Add(rt, "Frame", default);
                frame.Radius = 0f;
                frame.Stroke = 1f;
                frame.Bracket = 0f;
                AvLay.Fill(frame.rectTransform);

                AvFrame tagPlate = AvFrame.Add(rt, "Tag", default);
                tagPlate.Radius = 0f;
                tagPlate.Stroke = 0f;
                tagPlate.Bracket = 0f;
                TMP_Text tagText = AvText.Make(rt, "TagTxt", AvTextRole.Micro, "ARM", TextAlignmentOptions.Center);
                TMP_Text title = AvText.Make(rt, "Title", AvTextRole.DataStrong, string.Empty, TextAlignmentOptions.MidlineLeft);
                TMP_Text sub = AvText.Make(rt, "Sub", AvTextRole.Micro, string.Empty, TextAlignmentOptions.MidlineLeft);
                AvText.Fit(tagText, false);
                AvText.Fit(title, false);
                AvText.Fit(sub, false);
                title.overflowMode = TextOverflowModes.Ellipsis;
                sub.overflowMode = TextOverflowModes.Ellipsis;

                var c = new Card
                {
                    Rect = rt,
                    Frame = frame,
                    TagPlate = tagPlate,
                    TagText = tagText,
                    Title = title,
                    Sub = sub,
                };
                c.DeployBtn = AvControl.Make(rt, new AvControl.Spec("DEPLOY", () => onDeploy?.Invoke(c.Template, c.RushBuy), AvButtonStyle.Primary));
                c.DeployBtn.SingleLine();
                c.DeployBtn.SetLabelRole(AvTextRole.Micro);

                c.MapBtn = AvControl.Make(rt, new AvControl.Spec("BASE", () => onPickBase?.Invoke(c.Template, c.RushBuy), AvButtonStyle.Toggle, AvIcon.Crosshair));
                c.MapBtn.SingleLine();
                c.MapBtn.SetLabelRole(AvTextRole.Micro);
                AvTip.Set(c.MapBtn.Rect, "Click any friendly base or factory on the map to deploy this Battle Group there.");

                rt.gameObject.SetActive(false);
                cards[i] = c;
            }
            Restyle();
        }

        public void Bind(WarGroupTemplateStatusView[] templates, bool deployArmed, WarGroupTemplate pendingTpl)
        {
            int n = templates != null ? Math.Min(templates.Length, MaxCards) : 0;
            int prev = count;
            count = n;

            for (int i = 0; i < MaxCards; i++)
            {
                Card c = cards[i];
                bool active = i < count;
                AvBind.Active(c.Rect, active);
                if (!active) continue;

                WarGroupTemplateStatusView t = templates[i];
                var next = (true, t.Template, t.CanDeployFromStock, Mathf.RoundToInt(t.EmergencyCost), t.UnitCount, t.CompositionSummary, t.MissingSummary,
                    deployArmed && t.Template == pendingTpl);
                if (c.Shown == next) continue;
                c.Shown = next;
                c.Template = t.Template;
                c.RushBuy = !t.CanDeployFromStock;
                c.Armed = c.Shown.Armed;

                AvText.Set(c.TagText, string.IsNullOrEmpty(t.ShortTag) ? StrGeneralSeatModel.GroupTemplateShort(t.Template) : t.ShortTag);
                AvText.Set(c.Title, string.IsNullOrEmpty(t.Label) ? StrGeneralSeatModel.GroupTemplateLabel(t.Template) : t.Label);

                string subLine = !string.IsNullOrEmpty(t.CompositionSummary)
                    ? t.CompositionSummary
                    : t.UnitCount.ToString(CultureInfo.InvariantCulture) + " vehicles";
                if (!t.CanDeployFromStock && !string.IsNullOrEmpty(t.MissingSummary))
                    subLine += " · " + t.MissingSummary;
                AvText.Set(c.Sub, subLine);

                string cost = "$" + c.Shown.Cost.ToString(CultureInfo.InvariantCulture) + "M";
                c.DeployBtn.Label = t.CanDeployFromStock ? "DEPLOY" : "BUY " + cost;
                c.DeployBtn.SetStyle(t.CanDeployFromStock ? AvButtonStyle.Primary : AvButtonStyle.Default);
                AvTip.Set(c.DeployBtn.Rect, t.CanDeployFromStock
                    ? "Deploy from reserve stockpile at the nearest base."
                    : "Emergency fund purchase (" + cost + " from War Pool) at the nearest base.");
                c.MapBtn.Latched = c.Armed;
                PaintCard(c);
            }

            if (count != prev) Changed();
        }

        public override float Measure(float width) => count == 0 ? 22f : count * RowH + (count - 1) * RowGap;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float y = 0f;
            float depW = 78f, mapW = 58f, gap = 4f;
            float btnsW = depW + gap + mapW;
            for (int i = 0; i < count; i++)
            {
                Card c = cards[i];
                AvLay.Place(c.Rect, 0f, y, s.W, RowH);
                AvLay.Place(c.TagPlate.rectTransform, 6f, 9f, 38f, 24f);
                AvLay.Place(c.TagText.rectTransform, 6f, 9f, 38f, 24f);
                float tx = 50f;
                float tw = Mathf.Max(40f, s.W - tx - btnsW - 14f);
                AvLay.Place(c.Title.rectTransform, tx, 4f, tw, 17f);
                AvLay.Place(c.Sub.rectTransform, tx, 21f, tw, 15f);
                AvLay.Place(c.DeployBtn.Rect, s.W - btnsW - 6f, (RowH - 24f) * 0.5f, depW, 24f);
                AvLay.Place(c.MapBtn.Rect, s.W - mapW - 6f, (RowH - 24f) * 0.5f, mapW, 24f);
                y += RowH + RowGap;
            }
        }

        public override void Restyle()
        {
            for (int i = 0; i < MaxCards; i++)
            {
                cards[i].DeployBtn.Restyle();
                cards[i].MapBtn.Restyle();
                PaintCard(cards[i]);
            }
        }

        private static void PaintCard(Card c)
        {
            Color sel = AvInk.Friendly;
            c.Frame.Paint(c.Armed ? Color.Lerp(AvInk.Surface, sel, 0.14f) : AvInk.Surface, c.Armed ? sel : AvInk.Hairline.WithAlpha(0.42f));
            c.Frame.SetLeftBar(c.Armed ? 3f : 0f, sel);
            c.TagPlate.Paint(c.Armed ? sel.WithAlpha(0.22f) : StrUiKit.SunkenSurface(), Color.clear);
            c.TagText.color = c.Armed ? sel : AvInk.Friendly;
            c.Title.color = c.Armed ? sel : AvInk.Ink;
            c.Sub.color = AvInk.Dim;
        }
    }

    // Concise 5-Row FOW-safe Force Balance Bar.
    private sealed class StrDigestBalanceRow : AvPart
    {
        private const float RowH = 22f;
        private readonly TMP_Text icon, keyText, usText, themText;
        private readonly AvGaugeGraphic bar;
        private (bool Set, int Ours, int Theirs, int Sieges) shown;

        public StrDigestBalanceRow(RectTransform parent, string key, AvIcon leading)
        {
            Rect = AvLay.Child(parent, "Balance_" + key);
            icon = AvIcons.Make(Rect, leading, 13f, AvInk.Select);
            keyText = AvText.Make(Rect, "Key", AvTextRole.Micro, key, TextAlignmentOptions.MidlineLeft);
            usText = AvText.Make(Rect, "Us", AvTextRole.DataSmall, "--", TextAlignmentOptions.MidlineRight);
            themText = AvText.Make(Rect, "Them", AvTextRole.DataSmall, "--", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(keyText, false);
            AvText.Fit(usText, false);
            AvText.Fit(themText, false);

            var barGo = new GameObject("Split", typeof(RectTransform), typeof(CanvasRenderer));
            barGo.transform.SetParent(Rect, false);
            bar = barGo.AddComponent<AvGaugeGraphic>();
            bar.Shape = AvGaugeShape.Bar;
            bar.raycastTarget = false;
            Restyle();
        }

        /// <param name="theirs">-1 when there is no enemy to compare with.</param>
        public void Bind(int ours, int theirs, string unit = "", int sieges = 0)
        {
            var next = (true, ours, theirs, sieges);
            if (shown == next) return;
            shown = next;
            AvText.Set(usText, ours.ToString(CultureInfo.InvariantCulture) + unit +
                               (sieges > 0 ? " · " + sieges.ToString(CultureInfo.InvariantCulture) + " SG" : string.Empty));
            AvText.Set(themText, theirs < 0 ? "--" : theirs.ToString(CultureInfo.InvariantCulture) + unit);
            SetGaugeValue(bar, theirs < 0 || ours + theirs == 0 ? 0.5f : (float)ours / (ours + theirs));
            PaintOurs();
        }

        private void PaintOurs() => usText.color = shown.Ours < shown.Theirs ? AvInk.State(AvState.Caution) : AvInk.Friendly;

        public override float Measure(float width) => RowH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            AvLay.Place(icon.rectTransform, 2f, (RowH - 13f) * 0.5f, 13f, 13f);
            float themW = 46f, barW = 86f, usW = 68f;
            float keyW = Mathf.Max(60f, s.W - 20f - usW - barW - themW - 14f);
            AvLay.Place(keyText.rectTransform, 20f, 0f, keyW, RowH);
            float usX = 20f + keyW + 4f;
            AvLay.Place(usText.rectTransform, usX, 0f, usW, RowH);
            float barX = usX + usW + 5f;
            AvLay.Place((RectTransform)bar.transform, barX, (RowH - 5f) * 0.5f, barW, 5f);
            AvLay.Place(themText.rectTransform, barX + barW + 5f, 0f, themW, RowH);
        }

        public override void Restyle()
        {
            icon.color = AvInk.Select.WithAlpha(0.85f);
            keyText.color = AvInk.Dim;
            PaintOurs();
            themText.color = AvInk.Hostile;
            bar.Track = AvInk.Hostile.WithAlpha(0.85f);
            bar.FillColor = bar.FillEnd = AvInk.Friendly;
            bar.SetVerticesDirty();
        }
    }
}
