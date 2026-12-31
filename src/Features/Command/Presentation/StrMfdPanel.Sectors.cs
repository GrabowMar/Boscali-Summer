using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation;

// Tab 0 - SECTORS (visual-first):
//   1. Frontline summary strip (BLU / RED sectors, POOL cash/m, contested count)
//   2. Scrollable Sector deck (anchor/archetype icon, ASCII name, status pill, single bonus tag, supply/cap bar)
//   3. Selected Sector visual card (header + 4-pill KPI row + non-zero resource chips + supply bar + valid-only orders)
internal sealed partial class StrMfdPanel
{
    private SectorFrontStrip sectorFrontStrip;
    private AvCard sectorsListCard;
    private SectorDeck sectorDeck;
    private AvCard selectedSectorCard;
    private SelectedSectorVisual selectedSectorView;
    private AvButtonGrid sectorActionGrid;
    private int lastOwnedSectorCount = -1;
    private byte lastOwnedSectorSide;

    private void ComposeSectorsTab(AvConsole console)
    {
        AvFlow page = console.Page(TabSectors);

        sectorFrontStrip = Live(TabSectors, page.Add(new SectorFrontStrip(page.Content)));

        sectorsListCard = Live(TabSectors, page.Add(new AvCard(page.Content, page.Ticker, page.Inner)));
        AvFlow lf = sectorsListCard.Flow;
        lf.Section(AvIcon.Territory, MfdStrings.StrPanel.Sectors);
        sectorDeck = lf.Add(new SectorDeck(lf.Content, id => SelectSector(id, focusMap: true)));

        selectedSectorCard = Live(TabSectors, page.Add(new AvCard(page.Content, page.Ticker, page.Inner)));
        AvFlow sf = selectedSectorCard.Flow;
        sf.Section(AvIcon.Flag, MfdStrings.StrPanel.SelectedSector);
        selectedSectorView = sf.Add(new SelectedSectorVisual(sf.Content));

        sectorActionGrid = sf.Add(new AvButtonGrid(sf.Content, 3, 28f));
        AddGridButton(sectorActionGrid, MfdStrings.StrPanel.SectorOrderGarrison, () => OnOrderSelectedGroupsToSector(WarSectorOrderKind.Garrison), AvButtonStyle.Primary, AvIcon.Shield, "Send selected groups to garrison this sector.");
        AddGridButton(sectorActionGrid, MfdStrings.StrPanel.SectorOrderAttack, () => OnOrderSelectedGroupsToSector(WarSectorOrderKind.Attack), AvButtonStyle.Danger, AvIcon.ArrowUpRight, "Send selected groups to attack this sector.");
        AddGridButton(sectorActionGrid, MfdStrings.StrPanel.SectorOrderReserve, () => OnOrderSelectedGroupsToSector(WarSectorOrderKind.Reserve), AvButtonStyle.Quiet, AvIcon.Clock, "Pull selected groups into reserve here.");
        AddGridButton(sectorActionGrid, MfdStrings.StrPanel.FortifySector, OnFortifySelectedSector, AvButtonStyle.Default, AvIcon.ShieldLock, MfdStrings.StrPanel.FortifySectorTip);
        AddGridButton(sectorActionGrid, "ASSIGN GEN", OnAssignGeneralToSelectedSector, AvButtonStyle.Default, AvIcon.Star, "Post first unassigned general to this sector.");
        AddGridButton(sectorActionGrid, "FOCUS MAP", () => SelectSector(selectedSectorId, focusMap: true), AvButtonStyle.Quiet, AvIcon.Focus2, MfdStrings.StrPanel.FocusSectorTip);
    }

    private void ClearSectorsParts()
    {
        sectorFrontStrip = null;
        sectorsListCard = null;
        sectorDeck = null;
        selectedSectorCard = null;
        selectedSectorView = null;
        sectorActionGrid = null;
        lastOwnedSectorCount = -1;
        lastOwnedSectorSide = 0;
    }

    private void RenderSectorsPage(in WarSnapshotView snap, WarSeatView seat, byte side, bool canCommand)
    {
        IReadOnlyList<WarSectorView> sectors = snap.Sectors;
        int blu = 0, red = 0, contested = 0;
        for (int i = 0; i < sectors.Count; i++)
        {
            WarSectorView s = sectors[i];
            if (s.Owner == side) blu++;
            else if (s.Owner != 0) red++;
            if (s.IsContested) contested++;
        }

        if (lastOwnedSectorSide != side)
        {
            lastOwnedSectorSide = side;
            lastOwnedSectorCount = blu;
        }
        else if (lastOwnedSectorCount >= 0 && blu != lastOwnedSectorCount)
        {
            AvUiSound.Play(blu > lastOwnedSectorCount ? AvUiCue.Confirm : AvUiCue.Caution);
            lastOwnedSectorCount = blu;
        }

        bool hasPool = WarState.TryGetPool(side, out WarPoolView pool);
        sectorFrontStrip.Bind(blu, red, contested, hasPool ? Mathf.RoundToInt(pool.IncomePerMin) : -1, hasPool ? Mathf.RoundToInt(pool.Balance) : -1);
        sectorDeck.Bind(sectors, side, selectedSectorId);

        WarSectorView sel = default;
        bool hasSelected = selectedSectorId > 0 && snap.TryGetSector(selectedSectorId, out sel);
        selectedSectorCard.SetShown(hasSelected);
        if (hasSelected)
        {
            bool ours = sel.Owner == side;
            string genName = FindGeneralName(WarState.ReadGenerals(side), sel.AssignedGeneralId);
            selectedSectorView.Bind(in sel, side, genName);

            CollectActiveSelectedGroups(in snap, side, selectedGroupScratch);
            bool hasGroups = selectedGroupScratch.Count > 0;
            bool showGarrison = canCommand && ours && hasGroups;
            bool showAttack = canCommand && !ours && hasGroups;
            bool showReserve = canCommand && ours && hasGroups;
            bool showFortify = canCommand && ours;
            bool showAssignGen = canCommand && ours && FindAssignableGeneralId(WarState.ReadGenerals(side), side) > 0;

            bool layoutChanged = false;
            layoutChanged |= AvBind.Active(sectorActionGrid[0], showGarrison);
            layoutChanged |= AvBind.Active(sectorActionGrid[1], showAttack);
            layoutChanged |= AvBind.Active(sectorActionGrid[2], showReserve);
            layoutChanged |= AvBind.Active(sectorActionGrid[3], showFortify);
            layoutChanged |= AvBind.Active(sectorActionGrid[4], showAssignGen);
            layoutChanged |= AvBind.Active(sectorActionGrid[5], true);
            if (layoutChanged) selectedSectorCard.Flow.RequestRelayout();
        }

        SetFooterWithFeedback(
            canCommand ? string.Empty : ReadOnlyFooter(seat),
            canCommand ? AvState.Ready : AvState.Inert);
    }

    private void OnOrderSelectedGroupsToSector(WarSectorOrderKind order)
    {
        byte side = WarState.LocalSide;
        if (side == 0 || selectedSectorId <= 0) return;
        WarSnapshotView snap = WarState.ViewerSnapshot;
        CollectActiveSelectedGroups(in snap, side, selectedGroupScratch);
        if (selectedGroupScratch.Count == 0)
        {
            Feedback(new WarOrderResult(false, "Select army group first"), AvUiCue.Caution);
            Refresh();
            return;
        }
        Feedback(WarState.CommandGroupsToSector(selectedGroupScratch.ToArray(), selectedSectorId, order, null), AvUiCue.Confirm);
        Refresh();
    }

    private void OnFortifySelectedSector()
    {
        if (selectedSectorId <= 0) return;
        Feedback(WarState.FortifySector(selectedSectorId), AvUiCue.Confirm);
        Refresh();
    }

    private void OnAssignGeneralToSelectedSector()
    {
        byte side = WarState.LocalSide;
        if (side == 0 || selectedSectorId <= 0) return;
        int genId = FindAssignableGeneralId(WarState.ReadGenerals(side), side);
        if (genId <= 0)
        {
            Feedback(new WarOrderResult(false, "No available general"), AvUiCue.Caution);
            Refresh();
            return;
        }
        Feedback(WarState.AssignGeneral(genId, WarGeneralAttachmentKind.Sector, selectedSectorId), AvUiCue.Confirm);
        Refresh();
    }

    private static AvIcon SectorAnchorIcon(in WarSectorView s)
    {
        if (s.AnchorKind == WarSectorAnchorKind.Fortress)
            return s.FortressIntact ? AvIcon.ShieldLock : AvIcon.Shield;
        return s.Archetype == WarSectorArchetype.CivicCenter ? AvIcon.UsersGroup : ArchetypeIcon(s.Archetype);
    }

    private static string SingleSectorTag(in WarSectorView s)
    {
        if (s.AnchorKind == WarSectorAnchorKind.Fortress)
        {
            if (!s.FortressIntact) return MfdStrings.StrPanel.FortTag + " DOWN";
            return MfdStrings.StrPanel.FortTag + " +35%";
        }
        if (!string.IsNullOrEmpty(s.BonusTag)) return s.BonusTag;
        return s.AirbaseCount > 1
            ? MfdStrings.StrPanel.AirTag + ":" + s.AirbaseCount.ToString(CultureInfo.InvariantCulture)
            : MfdStrings.StrPanel.AirTag;
    }

    private static string FindGeneralName(WarGeneralView[] generals, int generalId)
    {
        if (generals == null || generalId <= 0) return string.Empty;
        for (int i = 0; i < generals.Length; i++)
            if (generals[i].Id == generalId) return generals[i].Name.ToUpperInvariant();
        return string.Empty;
    }

    private static int FindAssignableGeneralId(WarGeneralView[] generals, byte side)
    {
        if (generals == null) return 0;
        for (int i = 0; i < generals.Length; i++)
            if (generals[i].Side == side && generals[i].IsAlive && generals[i].AttachmentKind == WarGeneralAttachmentKind.Unassigned)
                return generals[i].Id;
        for (int i = 0; i < generals.Length; i++)
            if (generals[i].Side == side && generals[i].IsAlive)
                return generals[i].Id;
        return 0;
    }

    private static void AddGridButton(AvButtonGrid grid, string label, Action onClick, AvButtonStyle style, AvIcon icon, string tip)
    {
        AvControl c = grid.Add(new AvControl.Spec(label, onClick, style, icon));
        c.SingleLine();
        c.SetLabelRole(AvTextRole.Micro);
        AvTip.Set(c.Rect, tip);
    }

    private sealed class SelectedSectorVisual : AvPart
    {
        private const float HeadH = 26f, KpiH = 30f, ChipH = 24f, MetaH = 22f, Gap = 4f;

        private sealed class Pill
        {
            public RectTransform Rect;
            public AvFrame Frame;
            public TMP_Text Icon, Value;
        }

        private readonly TMP_Text headIcon, headName, ownerText, supLabel, metaLine;
        private readonly AvFrame ownerPill;
        private readonly Pill[] kpis = new Pill[4];
        private readonly Pill[] resChips = new Pill[4];
        private readonly AvGaugeGraphic supBar;
        private bool hasMeta;
        private int shownChips;
        private AvSlot slot;

        public SelectedSectorVisual(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "SelectedSectorVisual");
            headIcon = AvIcons.Make(Rect, AvIcon.Runway, 18f, AvInk.Ink);
            headName = AvText.Make(Rect, "Name", AvTextRole.DataStrong, string.Empty, TextAlignmentOptions.MidlineLeft);
            AvText.Fit(headName, false);
            headName.overflowMode = TextOverflowModes.Ellipsis;

            ownerPill = AvFrame.Add(Rect, "OwnerPill", default);
            ownerPill.Radius = 0f;
            ownerPill.Stroke = 1f;
            ownerText = AvText.Make(ownerPill.rectTransform, "Text", AvTextRole.Micro, string.Empty, TextAlignmentOptions.Center);
            AvText.Fit(ownerText, false);

            for (int i = 0; i < 4; i++)
            {
                kpis[i] = MakePill("Kpi" + i, AvIcon.Coins, 14f, AvTextRole.DataSmall);
                resChips[i] = MakePill("Res" + i, AvIcon.Fuel, 13f, AvTextRole.Micro);
            }

            supLabel = AvText.Make(Rect, "Sup", AvTextRole.Micro, string.Empty, TextAlignmentOptions.MidlineRight);
            AvText.Fit(supLabel, false);

            var barGo = new GameObject("SupBar", typeof(RectTransform), typeof(CanvasRenderer));
            barGo.transform.SetParent(Rect, false);
            supBar = barGo.AddComponent<AvGaugeGraphic>();
            supBar.Shape = AvGaugeShape.Bar;
            supBar.raycastTarget = false;

            metaLine = AvText.Make(Rect, "Meta", AvTextRole.Micro, string.Empty, TextAlignmentOptions.MidlineLeft);
            AvText.Fit(metaLine, false);
            metaLine.overflowMode = TextOverflowModes.Ellipsis;
        }

        private Pill MakePill(string name, AvIcon icon, float iconSize, AvTextRole role)
        {
            RectTransform rt = AvLay.Child(Rect, name);
            AvFrame frame = AvFrame.Add(rt, "Frame", default);
            frame.Radius = 0f;
            frame.Stroke = 1f;
            AvLay.Fill(frame.rectTransform);
            TMP_Text ic = AvIcons.Make(rt, icon, iconSize, AvInk.Ink);
            ic.raycastTarget = false;
            TMP_Text val = AvText.Make(rt, "Val", role, string.Empty, TextAlignmentOptions.MidlineLeft);
            AvText.Fit(val, false);
            val.textWrappingMode = TextWrappingModes.NoWrap;
            val.overflowMode = TextOverflowModes.Ellipsis;
            val.raycastTarget = false;
            return new Pill { Rect = rt, Frame = frame, Icon = ic, Value = val };
        }

        public void Bind(in WarSectorView s, byte side, string genName)
        {
            bool ours = s.Owner == side;
            bool isFort = s.AnchorKind == WarSectorAnchorKind.Fortress;
            bool fortIntact = isFort && s.FortressIntact;
            bool cut = s.UnderInterdiction || (s.Owner != 0 && s.Supply01 <= 0.10f);
            int supPct = Mathf.RoundToInt(Mathf.Clamp01(s.Supply01) * 100f);
            int capPct = Mathf.RoundToInt(Mathf.Clamp01(s.CaptureProgress01) * 100f);

            Color ownerCol = s.IsContested ? AvInk.State(AvState.Caution)
                : cut ? AvInk.State(AvState.Danger)
                : ours ? AvInk.Friendly
                : s.Owner == 0 ? AvInk.Dim
                : AvInk.Hostile;

            AvIcons.Set(headIcon, isFort ? (fortIntact ? AvIcon.ShieldLock : AvIcon.Shield) : AvIcon.Runway, 18f);
            headIcon.color = ownerCol;
            AvText.Set(headName, s.Name.ToUpperInvariant());
            headName.color = AvInk.Ink;

            string pillLabel = s.IsContested
                ? (capPct <= 0 ? "CLASH" : "CONT " + capPct.ToString(CultureInfo.InvariantCulture) + "%")
                : cut ? "CUT"
                : ours ? "BLU"
                : s.Owner == 0 ? "NEU"
                : "RED";
            AvText.Set(ownerText, pillLabel);
            ownerPill.Paint(ownerCol.WithAlpha(0.18f), ownerCol.WithAlpha(0.85f));
            ownerText.color = ownerCol;

            // 4-Pill KPI row
            Color readyCol = AvInk.State(AvState.Ready);
            Color pickedCol = AvTheme.Unity(AvTheme.Picked.ToRgba());
            Color cautionCol = AvInk.State(AvState.Caution);
            SetPill(kpis[0], AvIcon.Coins, "+$" + s.CashPerMin.ToString(CultureInfo.InvariantCulture) + "M", ours ? readyCol : pickedCol);
            if (isFort)
            {
                string fTxt = fortIntact ? "FORT +35%" : (s.FortressRebuildSec > 0 ? (s.FortressRebuildSec / 60).ToString(CultureInfo.InvariantCulture) + ":" + (s.FortressRebuildSec % 60).ToString("00", CultureInfo.InvariantCulture) : "DOWN");
                SetPill(kpis[1], fortIntact ? AvIcon.ShieldLock : AvIcon.Shield, fTxt, fortIntact ? AvInk.Friendly : cautionCol);
            }
            else
            {
                SetPill(kpis[1], AvIcon.Runway, MfdStrings.StrPanel.AirTag + " " + s.AirbaseCount.ToString(CultureInfo.InvariantCulture), AvInk.Ink);
            }
            int fac = s.FactoryIntact > 0 ? s.FactoryIntact : s.FactoryCount;
            SetPill(kpis[2], AvIcon.BuildingFactory, fac.ToString(CultureInfo.InvariantCulture) + " FAC", AvInk.Ink);
            SetPill(kpis[3], AvIcon.UsersGroup, "+" + s.ManpowerPerMin.ToString(CultureInfo.InvariantCulture) + "/m", AvInk.Ink);

            // Non-zero resource chips (strictly hide zeros).
            int chipIdx = 0;
            if (s.Fuel > 0) SetPill(resChips[chipIdx++], AvIcon.Fuel, s.Fuel.ToString(CultureInfo.InvariantCulture), cautionCol);
            if (s.Munitions > 0) SetPill(resChips[chipIdx++], AvIcon.Bomb, s.Munitions.ToString(CultureInfo.InvariantCulture), AvInk.Hostile);
            if (s.Components > 0) SetPill(resChips[chipIdx++], AvIcon.Modules, s.Components.ToString(CultureInfo.InvariantCulture), AvInk.Friendly);
            if (s.Nuclear > 0) SetPill(resChips[chipIdx++], AvIcon.Bolt, s.Nuclear.ToString(CultureInfo.InvariantCulture), pickedCol);
            for (int i = chipIdx; i < 4; i++) AvBind.Active(resChips[i].Rect, false);

            AvText.Set(supLabel, cut ? "SUP CUT" : "SUP " + supPct.ToString(CultureInfo.InvariantCulture) + "%");
            supLabel.color = cut ? cautionCol : AvInk.Dim;
            supBar.Value = s.IsContested ? Mathf.Clamp01(s.CaptureProgress01) : Mathf.Clamp01(s.Supply01);
            supBar.Track = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
            supBar.FillColor = supBar.FillEnd = s.IsContested ? cautionCol : cut ? AvInk.State(AvState.Danger) : ownerCol;
            supBar.SetVerticesDirty();

            int plantTotal = CountBits(s.PlantMask);
            int plantUp = CountBits(s.PlantStandingMask);
            string meta = genName.Length > 0 ? "GEN: " + genName : string.Empty;
            if (plantTotal > 0)
            {
                string pl = "PLNT " + plantUp.ToString(CultureInfo.InvariantCulture) + "/" + plantTotal.ToString(CultureInfo.InvariantCulture);
                meta = meta.Length > 0 ? meta + " | " + pl : pl;
            }
            bool nextMeta = meta.Length > 0;
            AvText.Set(metaLine, meta);
            metaLine.color = AvInk.Dim;
            AvBind.Active(metaLine.rectTransform, nextMeta);

            bool sizeChanged = nextMeta != hasMeta || chipIdx != shownChips;
            hasMeta = nextMeta;
            shownChips = chipIdx;
            if (slot.W > 0f) Place(slot);
            if (sizeChanged) Changed();
        }

        private static void SetPill(Pill p, AvIcon icon, string text, Color accent)
        {
            AvBind.Active(p.Rect, true);
            AvIcons.Set(p.Icon, icon, 13f);
            p.Icon.color = accent;
            AvText.Set(p.Value, text);
            p.Value.color = AvInk.Ink;
            p.Frame.Paint(AvInk.Ground.WithAlpha(0.75f), accent.WithAlpha(0.45f));
            p.Frame.SetLeftBar(2f, accent);
        }

        public override float Measure(float width) =>
            HeadH + Gap + KpiH + Gap + ChipH + (hasMeta ? Gap + MetaH : 0f) + 2f;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            slot = s;
            float y = 0f;
            float pillW = Mathf.Clamp(AvText.Width(ownerText) + 14f, 44f, 88f);
            AvLay.Place(headIcon.rectTransform, 2f, y + 4f, 18f, 18f);
            AvLay.Place(headName.rectTransform, 24f, y, Mathf.Max(40f, s.W - pillW - 30f), 24f);
            AvLay.Place(ownerPill.rectTransform, s.W - pillW, y + 1f, pillW, 22f);
            AvLay.Fill(ownerText.rectTransform);
            y += HeadH + Gap;

            float kw = AvFlowMath.ColumnWidth(s.W, 4, Gap);
            for (int i = 0; i < 4; i++)
            {
                Pill p = kpis[i];
                AvLay.Place(p.Rect, i * (kw + Gap), y, kw, KpiH);
                AvLay.Place(p.Icon.rectTransform, 6f, 8f, 14f, 14f);
                AvLay.Place(p.Value.rectTransform, 23f, 4f, Mathf.Max(16f, kw - 26f), 22f);
            }
            y += KpiH + Gap;

            float cx = 0f;
            for (int i = 0; i < shownChips; i++)
            {
                Pill c = resChips[i];
                float cw = Mathf.Clamp(Mathf.Ceil(AvText.Width(c.Value)) + 28f, 42f, 68f);
                AvLay.Place(c.Rect, cx, y, cw, ChipH);
                AvLay.Place(c.Icon.rectTransform, 6f, 5.5f, 13f, 13f);
                AvLay.Place(c.Value.rectTransform, 22f, 1f, cw - 25f, 22f);
                cx += cw + Gap;
            }
            float supBarW = 54f;
            float supTxtW = 56f;
            AvLay.Place(supLabel.rectTransform, s.W - supBarW - supTxtW - 6f, y + 1f, supTxtW, 22f);
            AvLay.Place((RectTransform)supBar.transform, s.W - supBarW, y + 9f, supBarW, 6f);
            y += ChipH;

            if (hasMeta)
            {
                y += Gap;
                AvLay.Place(metaLine.rectTransform, 2f, y, Mathf.Max(40f, s.W - 4f), MetaH);
            }
        }

        public override void Restyle()
        {
            headName.color = AvInk.Ink;
            metaLine.color = AvInk.Dim;
        }
    }

    private sealed class SectorFrontStrip : AvPart
    {
        private const float StripH = 68f, Pad = 8f;
        private readonly TMP_Text leftVal, rightVal, metaVal, poolVal;
        private readonly AvGaugeGraphic bar;
        private (bool Set, int Blu, int Red, int Contested, int Income, int Balance) shown;

        public SectorFrontStrip(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "SectorFrontStrip");
            leftVal = AvText.Make(Rect, "Blu", AvTextRole.DataStrong, MfdStrings.StrPanel.BluZero, TextAlignmentOptions.MidlineLeft);
            rightVal = AvText.Make(Rect, "Red", AvTextRole.DataStrong, MfdStrings.StrPanel.RedZero, TextAlignmentOptions.MidlineRight);
            metaVal = AvText.Make(Rect, "Meta", AvTextRole.Micro, MfdStrings.StrPanel.ZeroContested, TextAlignmentOptions.MidlineLeft);
            poolVal = AvText.Make(Rect, "Pool", AvTextRole.DataSmall, "--", TextAlignmentOptions.MidlineRight);
            AvText.Fit(leftVal, false); AvText.Fit(rightVal, false);
            AvText.Fit(metaVal, false); AvText.Fit(poolVal, false);

            var barGo = new GameObject("FrontBar", typeof(RectTransform), typeof(CanvasRenderer));
            barGo.transform.SetParent(Rect, false);
            bar = barGo.AddComponent<AvGaugeGraphic>();
            bar.Shape = AvGaugeShape.Bar;
            bar.raycastTarget = false;
            Restyle();
        }

        public void Bind(int blu, int red, int contested, int income, int balance)
        {
            int total = Math.Max(1, blu + red);
            float share = (float)blu / total;
            if (Mathf.Abs(bar.Value - share) > 0.002f) bar.Value = share;
            var next = (true, blu, red, contested, income, balance);
            if (shown == next) return;
            shown = next;
            AvText.Set(leftVal, "BLU " + blu.ToString(CultureInfo.InvariantCulture));
            AvText.Set(rightVal, "RED " + red.ToString(CultureInfo.InvariantCulture));
            AvText.Set(metaVal, contested.ToString(CultureInfo.InvariantCulture) + " CONTESTED");
            AvText.Set(poolVal, balance < 0 ? "POOL --" : "POOL $" + balance.ToString(CultureInfo.InvariantCulture) + "M (+" + Math.Max(0, income).ToString(CultureInfo.InvariantCulture) + "/m)");
            metaVal.color = contested > 0 ? AvInk.State(AvState.Caution) : AvInk.Dim;
        }

        public override float Measure(float width) => StripH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float inner = Mathf.Max(80f, s.W - 2f * Pad);
            AvLay.Place(leftVal.rectTransform, Pad, 2f, inner * 0.5f, 24f);
            AvLay.Place(rightVal.rectTransform, Pad + inner * 0.5f, 2f, inner * 0.5f, 24f);
            AvLay.Place((RectTransform)bar.transform, Pad, 29f, inner, 8f);
            AvLay.Place(metaVal.rectTransform, Pad, 41f, inner * 0.42f, 22f);
            AvLay.Place(poolVal.rectTransform, Pad + inner * 0.42f, 41f, inner * 0.58f, 22f);
        }

        public override void Restyle()
        {
            leftVal.color = AvInk.Friendly;
            rightVal.color = AvInk.Hostile;
            poolVal.color = AvInk.Ink;
            metaVal.color = shown.Contested > 0 ? AvInk.State(AvState.Caution) : AvInk.Dim;
            bar.Track = AvInk.Hostile;
            bar.FillColor = bar.FillEnd = AvInk.Friendly;
            bar.SetVerticesDirty();
        }
    }

    private sealed class SectorDeck : AvPart
    {
        private const int VisibleRows = 6;
        private const float RowH = 48f;

        private sealed class Row
        {
            public RectTransform Rect;
            public AvFrame Frame;
            public TMP_Text Icon, Name, Sub, Tag;
            public AvGaugeGraphic Bar;
            public int SectorId;
            public bool Selected, Hover;
            public byte Owner;
            public bool Contested, Cut;
        }

        private readonly List<Row> rows = new List<Row>(20);
        private readonly AvScrollView scroll;
        private readonly AvNote emptyNote;
        private readonly Action<int> onSelect;
        private AvSlot slot;
        private int count;

        public SectorDeck(RectTransform parent, Action<int> onSelect)
        {
            this.onSelect = onSelect;
            Rect = AvLay.Child(parent, "SectorDeck");
            scroll = new AvScrollView(Rect, true);
            scroll.Content.anchorMin = scroll.Content.anchorMax = scroll.Content.pivot = new Vector2(0f, 1f);
            emptyNote = new AvNote(Rect, AvTextRole.ProseSmall) { MinHeight = 24f };
            emptyNote.Set(MfdStrings.StrPanel.NoSectors, AvState.Inert);
            Restyle();
        }

        private Row MakeRow()
        {
            RectTransform rt = AvLay.Child(scroll.Content, "SectorRow" + rows.Count.ToString(CultureInfo.InvariantCulture));
            AvFrame frame = AvFrame.Add(rt, "Frame", default);
            frame.Radius = 0f; frame.Bracket = 0f;
            AvLay.Fill(frame.rectTransform);
            TMP_Text icon = AvIcons.Make(rt, AvIcon.Territory, 20f, AvInk.Ink);
            TMP_Text name = AvText.Make(rt, "Name", AvTextRole.DataStrong, string.Empty, TextAlignmentOptions.MidlineLeft);
            TMP_Text sub = AvText.Make(rt, "Sub", AvTextRole.Micro, string.Empty, TextAlignmentOptions.MidlineLeft);
            TMP_Text tag = AvText.Make(rt, "Tag", AvTextRole.Micro, string.Empty, TextAlignmentOptions.MidlineRight);
            AvText.Fit(name, false); AvText.Fit(sub, false); AvText.Fit(tag, false);
            name.overflowMode = TextOverflowModes.Ellipsis;
            sub.overflowMode = TextOverflowModes.Ellipsis;
            var barGo = new GameObject("Bar", typeof(RectTransform), typeof(CanvasRenderer));
            barGo.transform.SetParent(rt, false);
            AvGaugeGraphic bar = barGo.AddComponent<AvGaugeGraphic>();
            bar.Shape = AvGaugeShape.Bar;
            bar.raycastTarget = false;

            var row = new Row { Rect = rt, Frame = frame, Icon = icon, Name = name, Sub = sub, Tag = tag, Bar = bar };
            AvHit hit = AvHit.On(frame);
            hit.Hover = h => { row.Hover = h; PaintRow(row); };
            hit.Click = e => { if (e.button == PointerEventData.InputButton.Left && row.SectorId > 0) onSelect?.Invoke(row.SectorId); };
            return row;
        }

        public void Bind(IReadOnlyList<WarSectorView> sectors, byte side, int selectedId)
        {
            int next = sectors != null ? sectors.Count : 0;
            while (rows.Count < next) rows.Add(MakeRow());
            emptyNote.SetShown(next == 0);
            for (int i = 0; i < rows.Count; i++)
            {
                bool active = i < next;
                AvBind.Active(rows[i].Rect, active);
                if (!active) continue;
                WarSectorView s = sectors[i];
                Row r = rows[i];
                r.SectorId = s.Id;
                r.Selected = s.Id == selectedId;
                r.Owner = s.Owner == 0 ? (byte)0 : s.Owner == side ? (byte)1 : (byte)2;
                r.Contested = s.IsContested;
                r.Cut = s.UnderInterdiction || (s.Owner != 0 && s.Supply01 <= 0.10f);

                AvIcons.Set(r.Icon, SectorAnchorIcon(in s), 20f);
                AvText.Set(r.Name, s.Name.ToUpperInvariant());
                string singleTag = SingleSectorTag(in s);
                AvText.Set(r.Sub, "+$" + s.CashPerMin.ToString(CultureInfo.InvariantCulture) + "M  " + singleTag);
                string ownerTag = r.Contested ? "CONT" : r.Cut ? "CUT" : r.Owner == 1 ? "BLU" : r.Owner == 2 ? "RED" : "NEU";
                AvText.Set(r.Tag, ownerTag);
                r.Bar.Value = r.Contested ? Mathf.Clamp01(s.CaptureProgress01) : Mathf.Clamp01(s.Supply01);
                PaintRow(r);
            }
            if (next != count)
            {
                count = next;
                if (slot.W > 0f) Place(slot);
                Changed();
            }
        }

        public override float Measure(float width) => count == 0 ? 28f : Math.Min(count, VisibleRows) * RowH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            slot = s;
            if (count == 0)
            {
                emptyNote.Place(new AvSlot(4f, 0f, s.W - 8f, 24f));
                return;
            }
            bool overflow = count > VisibleRows;
            scroll.Scroll.enabled = overflow;
            AvLay.Show(scroll.Bar, overflow);
            scroll.Place(s.W, s.H);
            scroll.Content.sizeDelta = new Vector2(s.W, count * RowH);
            float w = overflow ? s.W - 14f : s.W;
            for (int i = 0; i < count; i++)
            {
                Row r = rows[i];
                AvLay.Place(r.Rect, 0f, i * RowH, w, RowH);
                AvLay.Place(r.Icon.rectTransform, 8f, (RowH - 20f) * 0.5f, 20f, 20f);
                float tagW = 54f;
                float tx = 34f;
                float tw = Mathf.Max(40f, w - tx - tagW - 12f);
                AvLay.Place(r.Name.rectTransform, tx, 2f, tw, 24f);
                AvLay.Place(r.Sub.rectTransform, tx, 24f, tw, 22f);
                AvLay.Place(r.Tag.rectTransform, w - tagW - 6f, 2f, tagW, 24f);
                AvLay.Place((RectTransform)r.Bar.transform, w - tagW - 6f, 32f, tagW, 5f);
            }
        }

        public override void Restyle()
        {
            scroll.Restyle();
            emptyNote.Restyle();
            for (int i = 0; i < rows.Count; i++) PaintRow(rows[i]);
        }

        private static void PaintRow(Row r)
        {
            AvRowChrome.Flat(r.Frame, r.Selected, r.Hover);
            Color tone = r.Contested ? AvInk.State(AvState.Caution)
                : r.Cut ? AvInk.State(AvState.Danger)
                : r.Owner == 1 ? AvInk.Friendly
                : r.Owner == 2 ? AvInk.Hostile
                : AvInk.Dim;
            r.Icon.color = tone;
            r.Tag.color = tone;
            r.Name.color = AvInk.Ink;
            r.Sub.color = AvInk.Dim;
            r.Bar.Track = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
            r.Bar.FillColor = r.Bar.FillEnd = tone;
            r.Bar.SetVerticesDirty();
        }
    }
}
