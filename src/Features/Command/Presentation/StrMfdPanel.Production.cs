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

// Tab 1 — PRODUCTION:
// Ported ResourceStripPart + CategoryAllocationPart + ProductionSummaryHeader from VanillaMfdRebuild.Production.cs,
// plus Live Stockpile Ledger (stockpiled counts, active brigade deficits, cycle time) and
// Brigade Deployment Card (9 brigade templates, spawn zone selector, target front selector, DEPLOY vs RUSH BUY).
internal sealed partial class StrMfdPanel
{
    private const int ProductionCategoryCount = 6;

    private StrProductionSummaryPart prodSummary;
    private StrResourceStripPart prodResources;
    private AvNote prodNotice;

    private AvCard prodAllocCard;
    private readonly StrCategoryAllocationRow[] prodCategoryRows = new StrCategoryAllocationRow[ProductionCategoryCount];

    private AvCard prodStockpileCard;
    private AvNote prodStockpileSummary;
    private StrStockpileLedgerDeck prodStockpileDeck;

    private AvCard prodDeployCard;
    private AvStepper prodSpawnZoneStepper;
    private AvStepper prodTargetFrontStepper;
    private StrBrigadeTemplateDeck prodTemplateDeck;

    private int deploySpawnZoneId;
    private int deployTargetFrontId = -1;
    private float prodNoticeUntil;

    private void ComposeProductionTab(AvConsole console)
    {
        AvFlow page = console.Page(TabProduction);

        // 1. Unified Factory Pool Summary + 4 Strategic Resources Strip.
        prodSummary = Live(TabProduction, page.Add(new StrProductionSummaryPart(page.Content)));
        prodResources = Live(TabProduction, page.Add(new StrResourceStripPart(page.Content, OnToggleResourceOverlay)));
        prodNotice = Live(TabProduction, page.Add(new AvNote(page.Content, AvTextRole.ProseSmall) { CollapseEmpty = true }));

        // 2. 6-Category Factory Point Distributor Card.
        prodAllocCard = Live(TabProduction, page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "FACTORY ALLOCATION", brackets: false)));
        AvFlow af = prodAllocCard.Flow;
        for (int i = 0; i < ProductionCategoryCount; i++)
        {
            WarProductionCategory cat = (WarProductionCategory)i;
            prodCategoryRows[i] = af.Add(new StrCategoryAllocationRow(af.Content, cat, delta => OnAdjustCategoryAllocation(cat, delta)));
        }

        // 3. Live Stockpile Ledger Card.
        prodStockpileCard = Live(TabProduction, page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "LIVE STOCKPILE LEDGER", brackets: false)));
        AvFlow sf = prodStockpileCard.Flow;
        prodStockpileSummary = sf.Add(new AvNote(sf.Content, AvTextRole.ProseSmall) { CollapseEmpty = true });
        prodStockpileDeck = sf.Add(new StrStockpileLedgerDeck(sf.Content));

        // 4. Brigade Deployment Card (9 Templates).
        prodDeployCard = Live(TabProduction, page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "DEPLOY BRIGADE", brackets: false)));
        AvFlow df = prodDeployCard.Flow;

        prodSpawnZoneStepper = df.Add(new AvStepper(
            df.Content,
            "SPAWN ZONE",
            GetDeploySpawnZoneLabel,
            () => CycleDeploySpawnZone(-1),
            () => CycleDeploySpawnZone(1)));
        prodSpawnZoneStepper.ValueMax = 210f;

        prodTargetFrontStepper = df.Add(new AvStepper(
            df.Content,
            "ASSIGN TO",
            GetDeployTargetFrontLabel,
            () => CycleDeployTargetFront(-1),
            () => CycleDeployTargetFront(1)));
        prodTargetFrontStepper.ValueMax = 210f;

        prodTemplateDeck = df.Add(new StrBrigadeTemplateDeck(df.Content, OnDeployBrigadeClicked));
    }

    private void ClearProductionParts()
    {
        prodSummary = null;
        prodResources = null;
        prodNotice = null;
        prodAllocCard = null;
        for (int i = 0; i < prodCategoryRows.Length; i++) prodCategoryRows[i] = null;
        prodStockpileCard = null;
        prodStockpileSummary = null;
        prodStockpileDeck = null;
        prodDeployCard = null;
        prodSpawnZoneStepper = null;
        prodTargetFrontStepper = null;
        prodTemplateDeck = null;
        deploySpawnZoneId = 0;
        deployTargetFrontId = -1;
        prodNoticeUntil = 0f;
    }

    private void RenderProductionPage(in WarSnapshotView snap, WarSeatView seat, byte side, bool seated)
    {
        WarCategoryProductionView prod = WarState.ReadCategoryProduction(side);
        WarEconomyTelemetryView econ = WarState.ReadEconomyTelemetry(side);
        bool enabled = prod.Enabled;

        prodSummary.SetShown(enabled);
        prodResources.SetShown(enabled);
        prodAllocCard.SetShown(enabled);

        bool shortage = false;
        if (enabled)
        {
            prodSummary.Bind(in prod, seat, seated);
            shortage = prodResources.Bind(in econ);

            WarCategoryLineView[] lines = prod.Categories;
            for (int i = 0; i < ProductionCategoryCount; i++)
            {
                WarProductionCategory cat = (WarProductionCategory)i;
                WarCategoryLineView line = FindCategoryLine(lines, cat);
                bool canDec = seated && line.Points > 0 && prod.TotalPoints > 1;
                bool canInc = seated && line.Points < 32;
                prodCategoryRows[i].Bind(in line, canDec, canInc, seated);
            }
        }

        if (Time.unscaledTime >= prodNoticeUntil)
        {
            string hint = !enabled ? "Category production is disabled for this mission."
                : prod.IntactFactories == 0 && prod.SyntheticCapacity < 0.05f ? "No active industrial capacity."
                : !seated ? "AI General managing factories — take Commander Seat above to adjust points or deploy brigades."
                : shortage ? "Resource shortages are reducing industrial efficiency. Click a resource tile to see its plant."
                : string.Empty;
            BindCausalOrFallback(prodNotice, hint, shortage ? AvState.Caution : seated ? AvState.Info : AvState.Inert);
        }

        // Live Stockpile Ledger
        WarStockpileUnitView[] stock = WarState.ReadStockpile(side);
        int totalStock = 0;
        int totalDeficit = 0;
        for (int i = 0; i < stock.Length; i++)
        {
            totalStock += Math.Max(0, stock[i].Stock);
            totalDeficit += Math.Max(0, stock[i].DeficitCount);
        }
        string stockSummary = stock.Length == 0
            ? "No unit stockpiles tracked yet."
            : totalStock.ToString(CultureInfo.InvariantCulture) + " units in reserve" +
              (totalDeficit > 0 ? " · " + totalDeficit.ToString(CultureInfo.InvariantCulture) + " active brigade deficit" : " · all brigades at full tables");
        prodStockpileSummary.Set(stockSummary, totalDeficit > 0 ? AvState.Caution : AvState.Info);
        prodStockpileDeck.Bind(stock);

        // Brigade Deployment
        StrGeneralSeatModel.CollectSpawnZones(in snap, side, scratch.SpawnZones);
        EnsureValidDeploySelectors();

        prodSpawnZoneStepper.Refresh();
        prodSpawnZoneStepper.Minus.Interactable = scratch.SpawnZones.Count > 1;
        prodSpawnZoneStepper.Plus.Interactable = scratch.SpawnZones.Count > 1;

        prodTargetFrontStepper.Refresh();
        prodTargetFrontStepper.Minus.Interactable = scratch.Fronts.Count > 0;
        prodTargetFrontStepper.Plus.Interactable = scratch.Fronts.Count > 0;

        WarBrigadeTemplateStatusView[] templates = WarState.ReadBrigadeTemplates(side);
        bool canSpawn = seated && deploySpawnZoneId > 0;
        prodTemplateDeck.Bind(templates, canSpawn, seated);

        string footer = !seated ? "Production read-only until Commander Seat is taken."
            : shortage ? "Resource shortage slowing factory output."
            : "Adjust factory allocations or deploy brigades from stockpile / funds.";
        Console.Footer.Set(footer, shortage ? AvState.Caution : seated ? AvState.Ready : AvState.Inert);
    }

    private void OnToggleResourceOverlay(WarResource kind)
    {
        WarResource? filter = CommandOverlayState.ResourceFilter == kind ? null : kind;
        CommandOverlayState.ShowResources(true, filter);
        AvUiSound.Play(AvUiCue.Press);
        Refresh();
    }

    private void OnAdjustCategoryAllocation(WarProductionCategory category, int delta)
    {
        byte side = WarState.LocalSide;
        if (side == 0 || !WarState.Available) return;
        WarOrderResult res = WarState.AdjustCategoryAllocation(side, category, delta);
        NotifyProduction(res);
    }

    private void OnDeployBrigadeClicked(WarBrigadeTemplate template, bool allowEmergencyBuy)
    {
        if (deploySpawnZoneId <= 0)
        {
            NotifyProduction(new WarOrderResult(false, "No friendly spawn zone available."));
            return;
        }
        int assignFront = deployTargetFrontId > 0 ? deployTargetFrontId : 0;
        WarOrderResult res = WarState.DeployBrigade(template, deploySpawnZoneId, assignFront, allowEmergencyBuy);
        NotifyProduction(res);
    }

    private void NotifyProduction(WarOrderResult result)
    {
        Feedback(result, AvUiCue.Confirm);
        prodNoticeUntil = Time.unscaledTime + 4f;
        if (prodNotice != null)
            prodNotice.Set(result.CausalSentence, result.Accepted ? AvState.Ready : AvState.Caution);
        Refresh();
    }

    private void EnsureValidDeploySelectors()
    {
        bool spawnValid = false;
        for (int i = 0; i < scratch.SpawnZones.Count; i++)
        {
            if (scratch.SpawnZones[i].Id == deploySpawnZoneId) { spawnValid = true; break; }
        }
        if (!spawnValid)
            deploySpawnZoneId = scratch.SpawnZones.Count > 0 ? scratch.SpawnZones[0].Id : 0;

        if (deployTargetFrontId < 0)
            deployTargetFrontId = selectedFrontId;

        if (deployTargetFrontId > 0 && FindFront(deployTargetFrontId).Id == 0)
            deployTargetFrontId = selectedFrontId > 0 ? selectedFrontId : 0;
    }

    private string GetDeploySpawnZoneLabel()
    {
        for (int i = 0; i < scratch.SpawnZones.Count; i++)
        {
            WarZoneView z = scratch.SpawnZones[i];
            if (z.Id != deploySpawnZoneId) continue;
            string name = string.IsNullOrEmpty(z.Name) ? "Zone #" + z.Id.ToString(CultureInfo.InvariantCulture) : StrUiKit.MixedTitle(z.Name);
            return name + " (" + StrGeneralSeatModel.ZoneKindLabel(z.Kind) + ")";
        }
        return "None";
    }

    private void CycleDeploySpawnZone(int delta)
    {
        if (scratch.SpawnZones.Count == 0) return;
        int cur = 0;
        for (int i = 0; i < scratch.SpawnZones.Count; i++)
            if (scratch.SpawnZones[i].Id == deploySpawnZoneId) { cur = i; break; }
        int next = (cur + delta + scratch.SpawnZones.Count) % scratch.SpawnZones.Count;
        deploySpawnZoneId = scratch.SpawnZones[next].Id;
        AvUiSound.Play(AvUiCue.Press);
        Refresh();
    }

    private string GetDeployTargetFrontLabel()
    {
        if (deployTargetFrontId <= 0) return "Reserve (No Front)";
        WarFrontView f = FindFront(deployTargetFrontId);
        if (f.Id == 0) return "Reserve (No Front)";
        WarSnapshotView snap = WarState.Snapshot;
        return StrGeneralSeatModel.FrontLabel(in snap, f);
    }

    private void CycleDeployTargetFront(int delta)
    {
        int total = scratch.Fronts.Count + 1; // index 0 = Reserve
        int cur = 0;
        if (deployTargetFrontId > 0)
        {
            for (int i = 0; i < scratch.Fronts.Count; i++)
                if (scratch.Fronts[i].Id == deployTargetFrontId) { cur = i + 1; break; }
        }
        int next = (cur + delta + total) % total;
        deployTargetFrontId = next == 0 ? 0 : scratch.Fronts[next - 1].Id;
        AvUiSound.Play(AvUiCue.Press);
        Refresh();
    }

    private static WarCategoryLineView FindCategoryLine(WarCategoryLineView[] lines, WarProductionCategory cat)
    {
        if (lines != null)
        {
            for (int i = 0; i < lines.Length; i++)
                if (lines[i].Category == cat) return lines[i];
        }
        return new WarCategoryLineView { Category = cat, Name = StrGeneralSeatModel.CategoryDefaultName(cat) };
    }

    private static AvIcon ProductionCategoryIcon(WarProductionCategory cat) => cat switch
    {
        WarProductionCategory.Economy => AvIcon.Coins,
        WarProductionCategory.Resources => AvIcon.Database,
        WarProductionCategory.LightAir => AvIcon.Plane,
        WarProductionCategory.HeavyRotaryAir => AvIcon.Helicopter,
        WarProductionCategory.ArmorMech => AvIcon.Tank,
        _ => AvIcon.Sam,
    };

    // Ported from VanillaMfdRebuild.Production.cs: Unified Factory Pool header + industrial efficiency %.
    private sealed class StrProductionSummaryPart : AvPart
    {
        private const float PadX = 10f, PadY = 7f;
        private readonly AvFrame frame;
        private readonly TMP_Text title, poolFigure, poolDetail, effBadge;
        private AvState effState = AvState.Ready;

        public StrProductionSummaryPart(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "StrProductionSummary");
            frame = AvFrame.Add(Rect, "Frame", default);
            frame.Radius = 0f;
            frame.Stroke = 1f;
            frame.Bracket = 0f;
            AvLay.Fill(frame.rectTransform);

            title = AvText.Make(Rect, "Title", AvTextRole.Label, "UNIFIED FACTORY POOL", TextAlignmentOptions.MidlineLeft);
            poolFigure = AvText.Make(Rect, "Pool", AvTextRole.Head, "0 CAP", TextAlignmentOptions.MidlineLeft);
            poolDetail = AvText.Make(Rect, "Detail", AvTextRole.ProseSmall, string.Empty, TextAlignmentOptions.MidlineLeft);
            effBadge = AvText.Make(Rect, "Eff", AvTextRole.DataStrong, "100% EFF", TextAlignmentOptions.MidlineRight);
            AvText.Fit(title, false);
            AvText.Fit(poolFigure, false);
            AvText.Fit(poolDetail, false);
            AvText.Fit(effBadge, false);
            Restyle();
        }

        public void Bind(in WarCategoryProductionView prod, WarSeatView seat, bool seated)
        {
            float totalCap = prod.IntactFactories + prod.SyntheticCapacity;
            string totalStr = totalCap.ToString("0.0", CultureInfo.InvariantCulture);
            string synthStr = prod.SyntheticCapacity.ToString("0.0", CultureInfo.InvariantCulture);
            AvText.Set(poolFigure, prod.IntactFactories.ToString(CultureInfo.InvariantCulture) + " + " + synthStr + " = " + totalStr + " CAP");
            string seatSuffix = seated ? " · YOU COMMAND"
                : seat.HasPlayerSeat ? " · HELD: " + seat.HolderName
                : " · AI ALLOCATING";
            AvText.Set(poolDetail, prod.DamagedFactories > 0
                ? $"{prod.IntactFactories} intact · +{synthStr} synth · {prod.DamagedFactories} dmg · {prod.TotalPoints} pts{seatSuffix}"
                : $"{prod.IntactFactories} intact · +{synthStr} synth · {prod.TotalPoints} pts{seatSuffix}");

            float eff = prod.IndustrialEfficiencyPct;
            effState = eff >= 85f ? AvState.Ready : eff >= 55f ? AvState.Caution : AvState.Danger;
            AvText.Set(effBadge, Mathf.RoundToInt(eff).ToString(CultureInfo.InvariantCulture) + "% EFF");
            AvTip.Set(frame.rectTransform,
                $"Unified Factory Pool\nIntact factories: {prod.IntactFactories}\nDamaged factories: {prod.DamagedFactories}\nSynthetic capacity: +{synthStr}\nEffective total: {totalStr}\nIndustrial efficiency: {eff:0}%");
            Restyle();
        }

        public override float Measure(float width) => 52f;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float iw = Mathf.Max(40f, s.W - 2f * PadX);
            float effW = 76f;
            AvLay.Place(title.rectTransform, PadX, PadY, Mathf.Max(40f, iw - effW - 8f), 15f);
            AvLay.Place(effBadge.rectTransform, s.W - PadX - effW, PadY, effW, 18f);
            AvLay.Place(poolFigure.rectTransform, PadX, PadY + 15f, Mathf.Max(40f, iw - effW - 8f), 18f);
            AvLay.Place(poolDetail.rectTransform, PadX, PadY + 32f, iw, 15f);
        }

        public override void Restyle()
        {
            Color effCol = AvInk.State(effState);
            frame.Paint(AvInk.Surface, AvInk.Hairline.WithAlpha(0.45f));
            frame.SetLeftBar(3f, effCol);
            title.color = AvInk.Dim;
            poolFigure.color = AvInk.Ink;
            poolDetail.color = AvInk.Dim;
            effBadge.color = effCol;
        }
    }

    // Ported from VanillaMfdRebuild.Production.cs: 4 strategic resources, each tile toggles its plant on the map.
    private sealed class StrResourceStripPart : AvPart
    {
        private const float TileH = 44f, Gap = 5f;

        private sealed class ResourceTile
        {
            public RectTransform Rect;
            public AvFrame Frame;
            public Image Swatch;
            public TMP_Text Label, Ratio;
            public AvGaugeGraphic Bar;
            public AvHit Hit;
            public WarResource Kind;
            public bool ActiveFilter, Shortage, Hover;
        }

        private readonly ResourceTile[] tiles = new ResourceTile[4];

        public StrResourceStripPart(RectTransform parent, Action<WarResource> onClick)
        {
            Rect = AvLay.Child(parent, "StrResourceStrip");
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
                    _ => "URAN",
                };
                TMP_Text lbl = AvText.Make(rt, "Lbl", AvTextRole.Label, shortName, TextAlignmentOptions.MidlineLeft);
                TMP_Text ratio = AvText.Make(rt, "Ratio", AvTextRole.DataSmall, "0/0", TextAlignmentOptions.MidlineRight);
                AvText.Fit(lbl, false);
                AvText.Fit(ratio, false);

                var barGo = new GameObject("Bar", typeof(RectTransform), typeof(CanvasRenderer));
                barGo.transform.SetParent(rt, false);
                AvGaugeGraphic bar = barGo.AddComponent<AvGaugeGraphic>();
                bar.Shape = AvGaugeShape.Bar;
                bar.raycastTarget = false;

                var tile = new ResourceTile
                {
                    Rect = rt,
                    Frame = frame,
                    Swatch = swatch,
                    Label = lbl,
                    Ratio = ratio,
                    Bar = bar,
                    Kind = kind,
                };
                tile.Hit = AvHit.On(frame);
                tile.Hit.Hover = h => { tile.Hover = h; PaintTile(tile); };
                tile.Hit.Click = e =>
                {
                    if (e.button == PointerEventData.InputButton.Left)
                        onClick?.Invoke(tile.Kind);
                };
                tiles[i] = tile;
            }
            Restyle();
        }

        public bool Bind(in WarEconomyTelemetryView econ)
        {
            bool anyShortage = false;
            for (int i = 0; i < 4; i++)
            {
                ResourceTile t = tiles[i];
                WarResourceBalanceView bal = default;
                bool found = false;
                if (econ.Resources != null)
                {
                    for (int k = 0; k < econ.Resources.Length; k++)
                    {
                        if (econ.Resources[k].Resource == t.Kind)
                        {
                            bal = econ.Resources[k];
                            found = true;
                            break;
                        }
                    }
                }
                int sup = found ? bal.TotalSupply : 0;
                int dem = found ? bal.Demand : 0;
                float effPct = found ? (bal.Efficiency > 1.5f ? bal.Efficiency : bal.Efficiency * 100f) : 100f;
                if (dem == 0 && effPct <= 0f) effPct = 100f;

                t.Shortage = dem > sup && dem > 0;
                t.ActiveFilter = CommandOverlayState.ResourcesVisible && CommandOverlayState.ResourceFilter == t.Kind;
                anyShortage |= t.Shortage;

                AvText.Set(t.Ratio, $"{sup}/{dem}");
                t.Bar.Value = sup > 0 ? Mathf.Clamp01((float)dem / sup) : (dem > 0 ? 1f : 0f);
                string full = WarResources.Label(t.Kind);
                AvTip.Set(t.Frame.rectTransform,
                    $"{full}\nBase supply: {bal.BaseSupply}\nSynthetic bonus: +{bal.SyntheticBonus}\nTotal supply: {sup}\nDemand: {dem}\nEfficiency: {effPct:0}%\nClick to show its plant on the map.");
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
                ResourceTile t = tiles[i];
                float x = i * (colW + Gap);
                AvLay.Place(t.Rect, x, 0f, colW, s.H);
                AvLay.Place(t.Swatch.rectTransform, 6f, 8f, 4f, 12f);
                AvLay.Place(t.Label.rectTransform, 13f, 5f, Mathf.Max(20f, colW * 0.45f), 18f);
                AvLay.Place(t.Ratio.rectTransform, colW * 0.48f, 5f, Mathf.Max(20f, colW * 0.52f - 6f), 18f);
                AvLay.Place((RectTransform)t.Bar.transform, 6f, s.H - 10f, Mathf.Max(12f, colW - 12f), 4f);
            }
        }

        public override void Restyle()
        {
            for (int i = 0; i < 4; i++) PaintTile(tiles[i]);
        }

        private static void PaintTile(ResourceTile t)
        {
            Color tint = WarResourceMarkers.Tint(t.Kind);
            Color sel = AvInk.Select;
            Color bg = t.ActiveFilter ? Color.Lerp(AvInk.Raised, sel, 0.14f)
                : t.Hover ? AvInk.Raised : AvInk.Surface;
            Color border = t.ActiveFilter ? sel
                : t.Shortage ? AvInk.State(AvState.Caution).WithAlpha(0.75f)
                : AvInk.Hairline.WithAlpha(0.42f);
            t.Frame.Paint(bg, border);
            t.Frame.SetBottomBar(t.ActiveFilter ? 2f : 0f, sel);
            t.Swatch.color = tint;
            t.Label.color = t.ActiveFilter ? sel : AvInk.Ink;
            t.Ratio.color = t.Shortage ? AvInk.State(AvState.Caution) : AvInk.Dim;
            t.Bar.Track = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
            t.Bar.FillColor = t.Bar.FillEnd = t.Shortage ? AvInk.State(AvState.Caution) : tint;
            t.Bar.SetVerticesDirty();
        }
    }

    // Ported from VanillaMfdRebuild.Production.cs: 6-category +/- point distributor row.
    private sealed class StrCategoryAllocationRow : AvPart
    {
        private const float RowH = 50f, PadX = 6f;

        private readonly WarProductionCategory category;
        private readonly AvFrame frame, stepWell;
        private readonly Image rule;
        private readonly TMP_Text icon, name, sub, shareText, outputText, pointsText;
        private readonly AvGaugeGraphic shareBar;
        private readonly AvControl minus, plus;
        private int points;
        private bool hover;

        public StrCategoryAllocationRow(RectTransform parent, WarProductionCategory category, Action<int> onAdjust)
        {
            this.category = category;
            Rect = AvLay.Child(parent, "StrCategory_" + category);
            frame = AvFrame.Add(Rect, "Frame", default);
            frame.Radius = 0f;
            frame.Stroke = 0f;
            frame.Bracket = 0f;
            AvLay.Fill(frame.rectTransform);
            rule = AvLay.Solid(Rect, "Rule", Color.clear);

            icon = AvIcons.Make(Rect, ProductionCategoryIcon(category), 15f, Color.white);
            name = AvText.Make(Rect, "Name", AvTextRole.Head, StrGeneralSeatModel.CategoryDefaultName(category), TextAlignmentOptions.MidlineLeft);
            sub = AvText.Make(Rect, "Sub", AvTextRole.ProseSmall, string.Empty, TextAlignmentOptions.MidlineLeft);
            shareText = AvText.Make(Rect, "Share", AvTextRole.DataSmall, "0%", TextAlignmentOptions.MidlineRight);
            outputText = AvText.Make(Rect, "Output", AvTextRole.DataSmall, string.Empty, TextAlignmentOptions.MidlineRight);
            AvText.Fit(name, false);
            AvText.Fit(sub, false);
            AvText.Fit(shareText, false);
            AvText.Fit(outputText, false);

            var barGo = new GameObject("ShareBar", typeof(RectTransform), typeof(CanvasRenderer));
            barGo.transform.SetParent(Rect, false);
            shareBar = barGo.AddComponent<AvGaugeGraphic>();
            shareBar.Shape = AvGaugeShape.Bar;
            shareBar.raycastTarget = false;

            stepWell = AvFrame.Add(Rect, "Stepper", default);
            stepWell.Radius = 0f;
            stepWell.Stroke = 0f;
            stepWell.Bracket = 0f;

            minus = AvControl.Make(Rect, new AvControl.Spec("-", () => onAdjust?.Invoke(-1), AvButtonStyle.Quiet));
            plus = AvControl.Make(Rect, new AvControl.Spec("+", () => onAdjust?.Invoke(1), AvButtonStyle.Default));
            minus.Flat = plus.Flat = true;
            minus.SetLabelRole(AvTextRole.Title);
            plus.SetLabelRole(AvTextRole.Title);
            pointsText = AvText.Make(Rect, "Pts", AvTextRole.DataStrong, "0", TextAlignmentOptions.Center);
            AvText.Fit(pointsText, false);

            AvHit hit = AvHit.On(frame);
            hit.Hover = h => { hover = h; Restyle(); };
            Restyle();
        }

        public void Bind(in WarCategoryLineView line, bool canDec, bool canInc, bool seated)
        {
            points = line.Points;
            string titleStr = string.IsNullOrEmpty(line.Name) ? StrGeneralSeatModel.CategoryDefaultName(category) : line.Name;
            AvText.Set(name, titleStr);

            string subStr = category == WarProductionCategory.Economy ? "GDP & synthetic factory growth"
                : category == WarProductionCategory.Resources ? "Extraction & synthetic refining"
                : $"{line.UnitTypeCount} types · {line.StockTotal} in reserve";
            AvText.Set(sub, subStr);

            int pct = Mathf.RoundToInt(Mathf.Clamp01(line.Share) * 100f);
            AvText.Set(shareText, $"{pct}%");
            AvText.Set(outputText, string.IsNullOrEmpty(line.OutputSummary) ? "Idle" : line.OutputSummary);
            AvText.Set(pointsText, line.Points.ToString(CultureInfo.InvariantCulture));
            shareBar.Value = Mathf.Clamp01(line.Share);

            minus.Interactable = canDec;
            plus.Interactable = canInc;
            AvTip.Set(minus.Rect, seated ? $"Decrease {titleStr} allocation." : "Take Commander Seat to adjust production.");
            AvTip.Set(plus.Rect, seated ? $"Increase {titleStr} allocation." : "Take Commander Seat to adjust production.");

            string breakdown = string.IsNullOrEmpty(line.UnitBreakdown) ? subStr : line.UnitBreakdown;
            AvTip.Set(frame.rectTransform,
                $"{titleStr}\nShare: {pct}% ({line.Points} pts)\nOutput: {(string.IsNullOrEmpty(line.OutputSummary) ? "Idle" : line.OutputSummary)}\n{breakdown}");
            Restyle();
        }

        public override float Measure(float width) => RowH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float btnW = s.W < 360f ? 26f : 28f;
            float stepW = btnW * 3f;
            float stepX = s.W - stepW - 4f;
            float outW = s.W < 360f ? 96f : 124f;
            float textX = PadX + 20f;
            float textW = Mathf.Max(40f, stepX - outW - textX - 8f);

            AvLay.Place(icon.rectTransform, PadX, 7f, 15f, 15f);
            AvLay.Place(name.rectTransform, textX, 4f, textW, 18f);
            AvLay.Place(sub.rectTransform, textX, 22f, textW, 15f);

            AvLay.Place(outputText.rectTransform, stepX - outW - 6f, 5f, outW, 17f);
            AvLay.Place(shareText.rectTransform, stepX - 42f, 22f, 36f, 15f);
            AvLay.Place((RectTransform)shareBar.transform, textX, RowH - 8f, Mathf.Max(30f, stepX - textX - 46f), 4f);

            AvLay.Place(stepWell.rectTransform, stepX, 9f, stepW, 30f);
            AvLay.Place(minus.Rect, stepX, 9f, btnW, 30f);
            AvLay.Place(pointsText.rectTransform, stepX + btnW, 9f, btnW, 30f);
            AvLay.Place(plus.Rect, stepX + btnW * 2f, 9f, btnW, 30f);
            AvLay.Place(rule.rectTransform, PadX, RowH - 1f, Mathf.Max(0f, s.W - 2f * PadX), 1f);
        }

        public override void Restyle()
        {
            bool active = points > 0;
            frame.Paint(hover ? AvInk.Raised : AvInk.Surface, Color.clear);
            frame.SetLeftBar(active ? 2f : 0f, active ? AvInk.Select : Color.clear);
            icon.color = active ? AvInk.Select : AvInk.Dim;
            name.color = active ? AvInk.Ink : AvInk.Dim;
            sub.color = AvInk.Dim;
            outputText.color = active ? AvInk.Ink : AvInk.Muted;
            shareText.color = active ? AvInk.Select : AvInk.Muted;
            pointsText.color = active ? AvInk.Select : AvInk.Dim;
            stepWell.Paint(StrUiKit.SunkenSurface(), Color.clear);
            rule.color = AvInk.Hairline.WithAlpha(0.42f);
            shareBar.Track = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
            shareBar.FillColor = shareBar.FillEnd = active ? AvInk.Select : AvInk.Muted;
            shareBar.SetVerticesDirty();
            minus.Restyle();
            plus.Restyle();
        }
    }

    // Live Stockpile Ledger: unit code/name, category, stock count, active brigade deficit, cycle time.
    private sealed class StrStockpileLedgerDeck : AvPart
    {
        private const int MaxRows = 28;
        private const float HeadH = 20f, RowH = 28f;

        private readonly TMP_Text[] headers = new TMP_Text[5];
        private readonly Image headRule;
        private readonly StockRowSlot[] rows = new StockRowSlot[MaxRows];
        private readonly AvNote emptyNote;
        private int count;

        private sealed class StockRowSlot
        {
            public RectTransform Rect;
            public Image Hairline;
            public TMP_Text UnitText, CatText, StockText, DeficitText, CycleText;
            public bool HasDeficit, EmptyStock;
        }

        public StrStockpileLedgerDeck(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "StockpileLedger");
            string[] cols = { "UNIT", "CAT", "STOCK", "DEFICIT", "CYCLE" };
            for (int i = 0; i < 5; i++)
            {
                headers[i] = AvText.Make(Rect, "H" + i, AvTextRole.Label, cols[i],
                    i >= 2 ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.MidlineLeft);
                headers[i].fontStyle = FontStyles.UpperCase;
                AvText.Fit(headers[i], false);
            }
            headRule = AvLay.Solid(Rect, "HeadRule", Color.clear);

            for (int i = 0; i < MaxRows; i++)
            {
                var r = new StockRowSlot { Rect = AvLay.Child(Rect, "StockRow" + i) };
                r.Hairline = AvLay.Solid(r.Rect, "Rule", Color.clear);
                r.UnitText = AvText.Make(r.Rect, "Unit", AvTextRole.ProseSmall, string.Empty);
                r.CatText = AvText.Make(r.Rect, "Cat", AvTextRole.DataSmall, string.Empty);
                r.StockText = AvText.Make(r.Rect, "Stock", AvTextRole.DataStrong, string.Empty, TextAlignmentOptions.MidlineRight);
                r.DeficitText = AvText.Make(r.Rect, "Def", AvTextRole.DataStrong, string.Empty, TextAlignmentOptions.MidlineRight);
                r.CycleText = AvText.Make(r.Rect, "Cyc", AvTextRole.DataSmall, string.Empty, TextAlignmentOptions.MidlineRight);
                AvText.Fit(r.UnitText, false);
                AvText.Fit(r.CatText, false);
                AvText.Fit(r.StockText, false);
                AvText.Fit(r.DeficitText, false);
                AvText.Fit(r.CycleText, false);
                r.UnitText.overflowMode = TextOverflowModes.Ellipsis;
                r.Rect.gameObject.SetActive(false);
                rows[i] = r;
            }

            emptyNote = new AvNote(Rect, AvTextRole.ProseSmall) { MinHeight = 22f };
            emptyNote.Set("Stockpile ledger empty.");
            Restyle();
        }

        public void Bind(WarStockpileUnitView[] items)
        {
            int next = items != null ? Mathf.Min(items.Length, MaxRows) : 0;
            bool changed = next != count;
            count = next;
            emptyNote.SetShown(count == 0);

            for (int i = 0; i < MaxRows; i++)
            {
                StockRowSlot r = rows[i];
                bool show = i < count;
                AvBind.Active(r.Rect, show);
                if (!show) continue;

                WarStockpileUnitView u = items[i];
                string unitName = !string.IsNullOrEmpty(u.Code) && !string.IsNullOrEmpty(u.Name) && !string.Equals(u.Code, u.Name, StringComparison.OrdinalIgnoreCase)
                    ? u.Code + " · " + u.Name
                    : (!string.IsNullOrEmpty(u.Name) ? u.Name : u.Code);
                AvText.Set(r.UnitText, unitName);
                AvText.Set(r.CatText, StrGeneralSeatModel.CategoryShortLabel(u.Category));
                AvText.Set(r.StockText, u.Stock.ToString(CultureInfo.InvariantCulture));
                AvText.Set(r.DeficitText, u.DeficitCount > 0 ? "-" + u.DeficitCount.ToString(CultureInfo.InvariantCulture) : "—");
                string cycle = u.CycleSeconds > 0.5f
                    ? (u.CycleSeconds >= 90f ? StrGeneralSeatModel.FormatDurationMmSs(u.CycleSeconds) : Mathf.RoundToInt(u.CycleSeconds).ToString(CultureInfo.InvariantCulture) + "s")
                    : "—";
                AvText.Set(r.CycleText, cycle);

                r.HasDeficit = u.DeficitCount > 0;
                r.EmptyStock = u.Stock <= 0;
                PaintRow(r);
            }
            if (changed) Changed();
        }

        public override float Measure(float width) => HeadH + (count == 0 ? 24f : count * RowH);

        public override void Place(AvSlot s)
        {
            base.Place(s);
            const float pad = 6f, gap = 6f, wCat = 46f, wStock = 42f, wDef = 52f, wCyc = 54f;
            float wUnit = Mathf.Max(60f, s.W - wCat - wStock - wDef - wCyc - 2f * pad - 4f * gap);
            float x0 = pad, x1 = x0 + wUnit + gap, x2 = x1 + wCat + gap, x3 = x2 + wStock + gap, x4 = x3 + wDef + gap;

            AvLay.Place(headers[0].rectTransform, x0, 0f, wUnit, HeadH);
            AvLay.Place(headers[1].rectTransform, x1, 0f, wCat, HeadH);
            AvLay.Place(headers[2].rectTransform, x2, 0f, wStock, HeadH);
            AvLay.Place(headers[3].rectTransform, x3, 0f, wDef, HeadH);
            AvLay.Place(headers[4].rectTransform, x4, 0f, wCyc, HeadH);
            AvLay.Place(headRule.rectTransform, 0f, HeadH - 1f, s.W, 1f);

            if (count == 0)
            {
                emptyNote.Place(new AvSlot(pad, HeadH + 2f, s.W - 2f * pad, 20f));
                return;
            }
            for (int i = 0; i < count; i++)
            {
                StockRowSlot r = rows[i];
                AvLay.Place(r.Rect, 0f, HeadH + i * RowH, s.W, RowH);
                AvLay.Place(r.Hairline.rectTransform, 0f, RowH - 1f, s.W, 1f);
                AvLay.Place(r.UnitText.rectTransform, x0, 0f, wUnit, RowH);
                AvLay.Place(r.CatText.rectTransform, x1, 0f, wCat, RowH);
                AvLay.Place(r.StockText.rectTransform, x2, 0f, wStock, RowH);
                AvLay.Place(r.DeficitText.rectTransform, x3, 0f, wDef, RowH);
                AvLay.Place(r.CycleText.rectTransform, x4, 0f, wCyc, RowH);
            }
        }

        public override void Restyle()
        {
            for (int i = 0; i < 5; i++) headers[i].color = AvInk.Dim;
            headRule.color = AvInk.Hairline;
            emptyNote.Restyle();
            for (int i = 0; i < MaxRows; i++) PaintRow(rows[i]);
        }

        private static void PaintRow(StockRowSlot r)
        {
            r.Hairline.color = AvInk.Hairline.WithAlpha(0.38f);
            r.UnitText.color = AvInk.Ink;
            r.CatText.color = AvInk.Dim;
            r.StockText.color = r.EmptyStock ? AvInk.Muted : AvInk.Ink;
            r.DeficitText.color = r.HasDeficit ? AvInk.State(AvState.Caution) : AvInk.Muted;
            r.CycleText.color = AvInk.Dim;
        }
    }

    // 9 Brigade Templates Deployment Deck: DEPLOY (STOCK) vs RUSH BUY (FUNDS).
    private sealed class StrBrigadeTemplateDeck : AvPart
    {
        private const int MaxTemplates = 12;
        private const float RowH = 66f;

        private readonly Action<WarBrigadeTemplate, bool> onDeploy;
        private readonly TemplateSlot[] slots = new TemplateSlot[MaxTemplates];
        private readonly AvNote emptyNote;
        private int count;

        private sealed class TemplateSlot
        {
            public RectTransform Rect;
            public AvFrame Back;
            public Image Hairline;
            public TMP_Text TitleText, CompText, MissingText;
            public AvControl DeployStockBtn, RushBuyBtn;
            public WarBrigadeTemplate Template;
            public bool CanStock;
        }

        public StrBrigadeTemplateDeck(RectTransform parent, Action<WarBrigadeTemplate, bool> deployCallback)
        {
            onDeploy = deployCallback;
            Rect = AvLay.Child(parent, "BrigadeTemplateDeck");

            for (int i = 0; i < MaxTemplates; i++)
            {
                var t = new TemplateSlot { Rect = AvLay.Child(Rect, "TemplateRow" + i) };
                t.Back = AvFrame.Add(t.Rect, "Back", default);
                t.Back.Radius = 0f;
                t.Back.Stroke = 0f;
                AvLay.Fill(t.Back.rectTransform);
                t.Hairline = AvLay.Solid(t.Rect, "Rule", Color.clear);

                t.TitleText = AvText.Make(t.Rect, "Title", AvTextRole.Head, string.Empty);
                t.CompText = AvText.Make(t.Rect, "Comp", AvTextRole.ProseSmall, string.Empty);
                t.MissingText = AvText.Make(t.Rect, "Miss", AvTextRole.DataSmall, string.Empty);
                AvText.Fit(t.TitleText, false);
                AvText.Fit(t.CompText, false);
                AvText.Fit(t.MissingText, false);
                t.TitleText.overflowMode = TextOverflowModes.Ellipsis;
                t.CompText.overflowMode = TextOverflowModes.Ellipsis;
                t.MissingText.overflowMode = TextOverflowModes.Ellipsis;

                t.DeployStockBtn = AvControl.Make(t.Rect, new AvControl.Spec("DEPLOY (STOCK)", () =>
                {
                    onDeploy?.Invoke(t.Template, false);
                }, AvButtonStyle.Primary, AvIcon.Tank));
                t.DeployStockBtn.SingleLine();

                t.RushBuyBtn = AvControl.Make(t.Rect, new AvControl.Spec("RUSH BUY", () =>
                {
                    onDeploy?.Invoke(t.Template, true);
                }, AvButtonStyle.Default, AvIcon.Coins));
                t.RushBuyBtn.SingleLine();

                t.Rect.gameObject.SetActive(false);
                slots[i] = t;
            }

            emptyNote = new AvNote(Rect, AvTextRole.ProseSmall) { MinHeight = 24f };
            emptyNote.Set("No brigade templates available for this faction.");
            Restyle();
        }

        public void Bind(WarBrigadeTemplateStatusView[] templates, bool canSpawn, bool seated)
        {
            int next = templates != null ? Mathf.Min(templates.Length, MaxTemplates) : 0;
            bool changed = next != count;
            count = next;
            emptyNote.SetShown(count == 0);

            for (int i = 0; i < MaxTemplates; i++)
            {
                TemplateSlot slot = slots[i];
                bool show = i < count;
                AvBind.Active(slot.Rect, show);
                if (!show) continue;

                WarBrigadeTemplateStatusView item = templates[i];
                slot.Template = item.Template;
                slot.CanStock = item.CanDeployFromStock;

                string label = string.IsNullOrEmpty(item.Label)
                    ? StrGeneralSeatModel.BrigadeTemplateLabel(item.Template)
                    : item.Label;
                string countTag = item.UnitCount > 0 ? " (" + item.UnitCount.ToString(CultureInfo.InvariantCulture) + " veh)" : string.Empty;
                AvText.Set(slot.TitleText, label + countTag);
                AvText.Set(slot.CompText, string.IsNullOrEmpty(item.CompositionSummary) ? "Standard formation" : item.CompositionSummary);
                AvText.Set(slot.MissingText, item.CanDeployFromStock
                    ? "Stockpile ready"
                    : (string.IsNullOrEmpty(item.MissingSummary) ? "Short on stockpile" : "Missing: " + item.MissingSummary));

                slot.DeployStockBtn.Interactable = canSpawn && item.CanDeployFromStock;
                string costStr = item.EmergencyCost >= 1000f
                    ? "$" + (item.EmergencyCost / 1000f).ToString("0.#", CultureInfo.InvariantCulture) + "k"
                    : "$" + Mathf.RoundToInt(item.EmergencyCost).ToString(CultureInfo.InvariantCulture);
                slot.RushBuyBtn.Label = item.EmergencyCost > 0.5f ? "RUSH " + costStr : "RUSH BUY";
                slot.RushBuyBtn.Interactable = canSpawn && item.EmergencyCost > 0f;

                AvTip.Set(slot.DeployStockBtn.Rect, !seated
                    ? "Commander seat required to deploy brigades."
                    : item.CanDeployFromStock
                        ? "Deploy this brigade directly from reserve stockpile at the selected spawn zone."
                        : "Insufficient vehicles in stockpile. Wait for factories or use RUSH BUY.");
                AvTip.Set(slot.RushBuyBtn.Rect, !seated
                    ? "Commander seat required to rush-buy brigades."
                    : $"Purchase missing chassis from War Pool / funds ({costStr}) and deploy immediately.");

                PaintSlot(slot);
            }
            if (changed) Changed();
        }

        public override float Measure(float width) => count == 0 ? 26f : count * RowH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            if (count == 0)
            {
                emptyNote.Place(new AvSlot(6f, 2f, Mathf.Max(40f, s.W - 12f), 22f));
                return;
            }
            const float pad = 6f, gap = 6f, btnW = 122f, btnH = 26f;
            float textW = Mathf.Max(80f, s.W - btnW - 2f * pad - gap);
            float btnX = s.W - pad - btnW;

            for (int i = 0; i < count; i++)
            {
                TemplateSlot t = slots[i];
                AvLay.Place(t.Rect, 0f, i * RowH, s.W, RowH);
                AvLay.Place(t.Hairline.rectTransform, 0f, RowH - 1f, s.W, 1f);
                AvLay.Place(t.TitleText.rectTransform, pad, 4f, textW, 18f);
                AvLay.Place(t.CompText.rectTransform, pad, 23f, textW, 17f);
                AvLay.Place(t.MissingText.rectTransform, pad, 42f, textW, 17f);
                AvLay.Place(t.DeployStockBtn.Rect, btnX, 5f, btnW, btnH);
                AvLay.Place(t.RushBuyBtn.Rect, btnX, 35f, btnW, btnH);
            }
        }

        public override void Restyle()
        {
            emptyNote.Restyle();
            for (int i = 0; i < MaxTemplates; i++) PaintSlot(slots[i]);
        }

        private static void PaintSlot(TemplateSlot t)
        {
            t.Back.Paint(AvInk.Surface, Color.clear);
            t.Hairline.color = AvInk.Hairline.WithAlpha(0.45f);
            t.TitleText.color = AvInk.Ink;
            t.CompText.color = AvInk.Dim;
            t.MissingText.color = t.CanStock ? AvInk.State(AvState.Ready) : AvInk.State(AvState.Caution);
            t.DeployStockBtn.Restyle();
            t.RushBuyBtn.Restyle();
        }
    }
}
