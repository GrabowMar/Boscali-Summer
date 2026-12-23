using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Presentation.MapUi;
using BoscaliSummer.Features.Command.Presentation.Str;

namespace BoscaliSummer.Features.Command.Presentation;

// Tab 1 — AIR & OPS:
//   1. STANDING AIR DOCTRINE: Priority (BAL | CAP | CAS | SEAD | HELO) + Flight Size (2x PAIR | 4x FLIGHT | 6x WING) + live readiness
//   2. FORMATION DISPATCH: Crisp Target Bar (TARGET: #7 · ... [MAP]) + 6 single LAUNCH buttons (click row to arm map pick)
//   3. LIVE AIR PACKAGES: Active friendly formations with phase, aircraft count, target, click-to-focus + tooltip
//   4. OPS QUICK LINK: Live OP points balance + 1-click OPEN OPS button (clears ActiveStrTool synchronously)
// Without the seat the doctrine is one line of text and the dispatch card is gone.
internal sealed partial class StrMfdPanel
{
    private static readonly string[] AirPriorityChoices = { "BALANCED", "CAP", "CAS", "SEAD", "HELO" };
    private static readonly string[] AirSizeChoices = { "2x PAIR", "4x FLIGHT", "6x WING" };
    private static readonly WarFormationSize[] AirSizeOrder =
    {
        WarFormationSize.Pair2,
        WarFormationSize.Flight4,
        WarFormationSize.Package6,
    };

    private static readonly (WarAirPackageKind Kind, AvIcon Icon, string Title, string Desc)[] AirDispatchSpecs =
    {
        (WarAirPackageKind.CapSweep, AvIcon.Plane, "CAP SWEEP", "Fighter sweep for air superiority over sector"),
        (WarAirPackageKind.CasStrike, AvIcon.Target, "CAS STRIKE", "Attack flight striking armored frontline targets"),
        (WarAirPackageKind.Sead, AvIcon.Radar2, "SEAD FLIGHT", "Anti-radiation flight suppressing enemy SAMs"),
        (WarAirPackageKind.HeloAttack, AvIcon.Helicopter, "HELO ATTACK", "Attack gunship flight supporting ground push"),
        (WarAirPackageKind.HeloAirAssault, AvIcon.Formation, "AIR ASSAULT", "Escorted rotary assault package onto front/zone"),
        (WarAirPackageKind.EscortedStrike, AvIcon.Swords, "ESCORTED STRIKE", "Deep strike package with fighter escort"),
    };

    private AvCard airDoctrineCard;
    private AvNote airReadinessNote;
    private AvSegmented airPriorityStrip;
    private AvSegmented airSizeStrip;

    private AvCard airDispatchCard;
    private StrAirTargetBar airTargetBar;
    private StrAirDispatchDeck airDispatchDeck;

    private AvCard airLiveCard;
    private StrLiveAirDeck airLiveDeck;
    private AvNote airLiveOverflowNote;

    private StrOpsLinkStrip airOpsStrip;
    private WarAirDoctrineView cachedAirDoctrine;

    // What the texts were last built from; the leading true tells them from "never built".
    private (bool Set, int Flying, int Max, int Packages, int Fixed, int Rotary, WarAirPriority Priority, WarFormationSize Size, bool Seated) airLineShown;
    private (bool Set, int Topology, int FrontId, bool Armed, WarAirPackageKind Kind) airTargetShown;
    private (bool Set, bool Known, int Balance, int Cap, int RateTenths) opsShown;
    private int airHiddenShown;

    private void ComposeAirOpsTab(AvConsole console)
    {
        AvFlow page = console.Page(TabAirOps);

        // 1. Standing Air Doctrine card.
        airDoctrineCard = Live(TabAirOps, page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "STANDING AIR DOCTRINE", brackets: false)));
        AvFlow df = airDoctrineCard.Flow;

        airReadinessNote = df.Add(new AvNote(df.Content, AvTextRole.DataSmall, emphasize: true) { CollapseEmpty = true });

        airPriorityStrip = df.Add(new AvSegmented(
            df.Content,
            "PRIORITY",
            AirPriorityChoices,
            GetAirPriorityIndex,
            OnAirPriorityChanged));
        AvTip.Set(airPriorityStrip.Options[0].Rect, "Balanced mix of CAP, CAS, and helicopter support.");
        AvTip.Set(airPriorityStrip.Options[1].Rect, "Prioritize fighter sweeps to contest airspace.");
        AvTip.Set(airPriorityStrip.Options[2].Rect, "Prioritize close air support against ground columns.");
        AvTip.Set(airPriorityStrip.Options[3].Rect, "Prioritize enemy radar and SAM suppression.");
        AvTip.Set(airPriorityStrip.Options[4].Rect, "Prioritize helicopter gunships and rotary air assaults.");

        airSizeStrip = df.Add(new AvSegmented(
            df.Content,
            "FLIGHT SIZE",
            AirSizeChoices,
            GetAirSizeIndex,
            OnAirSizeChanged));
        AvTip.Set(airSizeStrip.Options[0].Rect, "2-ship pairs: fast turnaround, broad coverage.");
        AvTip.Set(airSizeStrip.Options[1].Rect, "4-ship flights: standard tactical combat package.");
        AvTip.Set(airSizeStrip.Options[2].Rect, "6-ship strike wings: heavy escorted mass.");

        // 2. Streamlined 1-Click Formation Dispatch card (Target Header + 6 single LAUNCH buttons).
        airDispatchCard = Live(TabAirOps, page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "FORMATION DISPATCH", brackets: false)));
        AvFlow sf = airDispatchCard.Flow;
        airTargetBar = sf.Add(new StrAirTargetBar(sf.Content, OnToggleAirMapPick));
        airDispatchDeck = sf.Add(new StrAirDispatchDeck(
            sf.Content,
            OnLaunchAirPackageNow,
            OnArmAirPackageMapTool));

        // 3. Live Air Packages card.
        airLiveCard = Live(TabAirOps, page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "LIVE AIR PACKAGES", brackets: false)));
        AvFlow lf = airLiveCard.Flow;
        airLiveDeck = lf.Add(new StrLiveAirDeck(lf.Content, OnSelectAirPackageRow));
        airLiveOverflowNote = lf.Add(new AvNote(lf.Content, AvTextRole.Micro) { CollapseEmpty = true });

        // 4. OPS Quick Link bar.
        airOpsStrip = Live(TabAirOps, page.Add(new StrOpsLinkStrip(page.Content, OnOpenOpsConsoleClicked)));
    }

    private void ClearAirOpsParts()
    {
        airDoctrineCard = null;
        airReadinessNote = null;
        airPriorityStrip = null;
        airSizeStrip = null;
        airDispatchCard = null;
        airTargetBar = null;
        airDispatchDeck = null;
        airLiveCard = null;
        airLiveDeck = null;
        airLiveOverflowNote = null;
        airOpsStrip = null;
        cachedAirDoctrine = default;
        airLineShown = default;
        airTargetShown = default;
        opsShown = default;
        airHiddenShown = 0;
    }

    private void RenderAirOpsPage(in WarSnapshotView snap, WarSeatView seat, byte side, bool canCommand)
    {
        cachedAirDoctrine = WarState.ReadAirDoctrine(side);
        WarAirDoctrineView air = cachedAirDoctrine;
        var line = (true, air.ActiveAircraft, Math.Max(air.ActiveAircraft, air.MaxAircraft), Math.Max(air.ActivePackages, scratch.AirPackages.Count),
            air.ReadyAirframesFixed, air.ReadyAirframesRotary, air.Priority, air.FormationSize, canCommand);
        if (airLineShown != line)
        {
            airLineShown = line;
            airReadinessNote.Set(
                airLineShown.Flying.ToString(CultureInfo.InvariantCulture) + " OF " + airLineShown.Max.ToString(CultureInfo.InvariantCulture) +
                " AIRBORNE · " + airLineShown.Packages.ToString(CultureInfo.InvariantCulture) + (airLineShown.Packages == 1 ? " PACKAGE" : " PACKAGES") +
                "\nREADY: " + airLineShown.Fixed.ToString(CultureInfo.InvariantCulture) + " PLANES · " +
                airLineShown.Rotary.ToString(CultureInfo.InvariantCulture) + " HELICOPTERS" +
                (canCommand ? string.Empty : "\nPRIORITY " + AirPriorityChoices[GetAirPriorityIndex()] + " · " + AirSizeChoices[GetAirSizeIndex()]),
                air.ActiveAircraft > 0 ? AvState.Ready : AvState.Info);
        }

        airPriorityStrip.SetShown(canCommand);
        airSizeStrip.SetShown(canCommand);
        airDispatchCard.SetShown(canCommand);
        bool airToolArmed = CommandOverlayState.ActiveStrTool == StrMapTool.AirPackage;
        if (canCommand)
        {
            airPriorityStrip.Refresh();
            airSizeStrip.Refresh();

            // Dispatch target header + 6 single LAUNCH buttons.
            WarAirPackageKind pendingKind = CommandOverlayState.PendingAirPackageKind;
            WarFrontView selFront = FindFront(selectedFrontId);
            bool hasFront = selFront.Id != 0;
            var target = (true, WarState.TopologyRevision, selFront.Id, airToolArmed, pendingKind);
            if (airTargetShown != target)
            {
                airTargetShown = target;
                airTargetBar.Bind(
                    airToolArmed
                        ? "MAP PICK: CLICK FRONT/ZONE FOR " + StrGeneralSeatModel.AirPackageKindShort(pendingKind)
                        : hasFront
                            ? "TARGET: " + StrGeneralSeatModel.FrontLabel(in snap, selFront)
                            : "TARGET: CLICK MAP OR ANY PACKAGE TO PICK",
                    airToolArmed);
                airDispatchDeck.Bind(hasFront, airToolArmed, pendingKind);
            }
        }

        // Live Air Packages card.
        int selAirId = CommandOverlayState.SelectedAirPackageId;
        int hiddenAir = airLiveDeck.Bind(in snap, scratch.AirPackages, selAirId);
        if (hiddenAir != airHiddenShown)
        {
            airHiddenShown = hiddenAir;
            airLiveOverflowNote.Set(
                hiddenAir > 0 ? "+" + hiddenAir.ToString(CultureInfo.InvariantCulture) + " more airborne packages on map" : string.Empty,
                AvState.Inert);
        }

        // OPS Quick Link bar.
        BindOpsStrip(side);

        string footer = !canCommand
            ? ReadOnlyFooter(seat, "Air doctrine & dispatch read-only until Commander Seat is taken.")
            : airToolArmed
                ? "Click any front or zone on the map to launch · Right-click or Esc cancels."
                : "Click LAUNCH to dispatch to active front · Click any package row to pick a target on the map.";
        SetFooterWithFeedback(footer, airToolArmed ? AvState.Caution : canCommand ? AvState.Ready : AvState.Inert);
    }

    private void BindOpsStrip(byte side)
    {
        if (airOpsStrip == null) return;
        bool known = WarState.TryGetOpsPoints(side, ResolveLocalPlayerId(), out WarOpsOpView op);
        var next = (true, known, Mathf.FloorToInt(op.Balance), Mathf.RoundToInt(op.Cap), Mathf.RoundToInt(op.TotalPerMin * 10f));
        if (opsShown == next) return;
        opsShown = next;
        airOpsStrip.Bind(
            known
                ? "OPS POINTS " + opsShown.Balance.ToString(CultureInfo.InvariantCulture) + " / " + opsShown.Cap.ToString(CultureInfo.InvariantCulture) +
                  "  (+" + AvNum.Fixed(op.TotalPerMin, 1) + " per min)"
                : "Tactical fires, recon satellites, EW & SOF strikes",
            known);
    }

    private int GetAirPriorityIndex() => Math.Clamp((int)cachedAirDoctrine.Priority, 0, AirPriorityChoices.Length - 1);

    private void OnAirPriorityChanged(int index)
    {
        if (index < 0 || index >= AirPriorityChoices.Length) return;
        byte side = WarState.LocalSide;
        if (side == 0) return;
        WarFormationSize curSize = cachedAirDoctrine.FormationSize != 0 ? cachedAirDoctrine.FormationSize : WarFormationSize.Flight4;
        Feedback(WarState.SetAirDoctrine(side, (WarAirPriority)index, curSize), AvUiCue.Confirm);
        Refresh();
    }

    private int GetAirSizeIndex()
    {
        for (int i = 0; i < AirSizeOrder.Length; i++)
            if (AirSizeOrder[i] == cachedAirDoctrine.FormationSize) return i;
        return 1;
    }

    private void OnAirSizeChanged(int index)
    {
        if (index < 0 || index >= AirSizeOrder.Length) return;
        byte side = WarState.LocalSide;
        if (side == 0) return;
        Feedback(WarState.SetAirDoctrine(side, cachedAirDoctrine.Priority, AirSizeOrder[index]), AvUiCue.Confirm);
        Refresh();
    }

    private void OnToggleAirMapPick()
    {
        OnArmAirPackageMapTool(CommandOverlayState.PendingAirPackageKind);
    }

    private void OnLaunchAirPackageNow(WarAirPackageKind kind)
    {
        CommandOverlayState.SetPendingAirPackageKind(kind);
        WarFrontView f = FindFront(selectedFrontId);
        if (f.Id == 0)
        {
            OnArmAirPackageMapTool(kind);
            return;
        }
        WarOrderResult res = WarState.LaunchAirPackage(kind, f.Id, 0);
        Feedback(res, AvUiCue.Engage);
        Refresh();
    }

    private void OnArmAirPackageMapTool(WarAirPackageKind kind)
    {
        bool sameArmed = CommandOverlayState.ActiveStrTool == StrMapTool.AirPackage &&
                         CommandOverlayState.PendingAirPackageKind == kind;
        CommandOverlayState.SetPendingAirPackageKind(kind);
        if (sameArmed)
        {
            CommandOverlayState.SetActiveStrTool(StrMapTool.None);
            AvUiSound.Play(AvUiCue.Release);
            Refresh();
            return;
        }
        byte side = WarState.LocalSide;
        if (side == 0 || !WarState.Available) return;
        WarSeatView seat = WarState.GetSeat(side);
        bool seated = seat.HasPlayerSeat && seat.LocalCanTake;
        if (!CanCommandNow(seat, seated))
        {
            Feedback(new WarOrderResult(false, "Take Commander Seat to launch air packages."), AvUiCue.Caution);
            Refresh();
            return;
        }
        CommandOverlayState.SetCommanderMode(true);
        CommandOverlayState.SetActiveStrTool(StrMapTool.AirPackage);
        AvUiSound.Play(AvUiCue.Engage);
        Refresh();
    }

    private void OnSelectAirPackageRow(int packageId)
    {
        if (packageId <= 0) return;
        CommandOverlayState.SetSelectedAirPackage(packageId);
        for (int i = 0; i < scratch.AirPackages.Count; i++)
        {
            if (scratch.AirPackages[i].Id == packageId)
            {
                WarAirPackageView p = scratch.AirPackages[i];
                if (Mathf.Abs(p.X) > 0.1f || Mathf.Abs(p.Z) > 0.1f)
                    CommandOverlayState.MapProjection.Focus(p.X, p.Z);
                break;
            }
        }
        AvUiSound.Play(AvUiCue.Press);
        Refresh();
    }

    private void OnOpenOpsConsoleClicked()
    {
        // Clear any armed STR tool synchronously before switching to OPS so input never leaks across screens.
        if (CommandOverlayState.ActiveStrTool != StrMapTool.None)
            CommandOverlayState.SetActiveStrTool(StrMapTool.None);
        AvUiSound.Play(AvUiCue.Press);
        if (!MfdRail.Open(MfdSlots.Ops))
        {
            MfdPage ops = MfdPages.Find(MfdSlots.Ops);
            if (ops != null) ops.Open();
        }
    }

    // Crisp target indicator strip with a single MAP PICK toggle button.
    private sealed class StrAirTargetBar : AvPart
    {
        private const float BarH = 28f;
        private readonly AvFrame frame;
        private readonly TMP_Text label;
        private readonly AvControl pickBtn;
        private bool armed;

        public StrAirTargetBar(RectTransform parent, Action onMapPick)
        {
            Rect = AvLay.Child(parent, "AirTargetBar");
            frame = AvFrame.Add(Rect, "Frame", default);
            frame.Radius = 0f;
            frame.Stroke = 0f;
            frame.Bracket = 0f;
            AvLay.Fill(frame.rectTransform);

            label = AvText.Make(Rect, "TargetLabel", AvTextRole.Micro, string.Empty, TextAlignmentOptions.MidlineLeft);
            AvText.Fit(label, false);
            label.overflowMode = TextOverflowModes.Ellipsis;

            pickBtn = AvControl.Make(Rect, new AvControl.Spec("MAP PICK", onMapPick, AvButtonStyle.Toggle, AvIcon.Crosshair));
            pickBtn.SingleLine();
            pickBtn.SetLabelRole(AvTextRole.Micro);
            AvTip.Set(pickBtn.Rect, "Click any front or zone on the map to launch the selected air package.");
            Restyle();
        }

        public void Bind(string text, bool isArmed)
        {
            armed = isArmed;
            AvText.Set(label, text ?? string.Empty);
            pickBtn.Latched = isArmed;
            Paint();
        }

        public override float Measure(float width) => BarH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float btnW = 86f;
            AvLay.Place(label.rectTransform, 6f, 0f, Mathf.Max(40f, s.W - btnW - 14f), BarH);
            AvLay.Place(pickBtn.Rect, s.W - btnW - 4f, (BarH - 22f) * 0.5f, btnW, 22f);
        }

        public override void Restyle()
        {
            pickBtn.Restyle();
            Paint();
        }

        private void Paint()
        {
            frame.Paint(armed ? AvInk.State(AvState.Caution).WithAlpha(0.12f) : StrUiKit.SunkenSurface(), Color.clear);
            frame.SetLeftBar(2f, armed ? AvInk.State(AvState.Caution) : AvInk.Select);
            label.color = armed ? AvInk.State(AvState.Caution) : AvInk.Ink;
        }
    }

    // 6-Card Formation Dispatch Deck: single LAUNCH CTA per row; clicking the row body arms map pick for that kind.
    private sealed class StrAirDispatchDeck : AvPart
    {
        private const float RowH = 38f, RowGap = 4f;

        private sealed class Row
        {
            public RectTransform Rect;
            public AvFrame Frame;
            public TMP_Text Icon;
            public TMP_Text Title;
            public TMP_Text Desc;
            public AvControl LaunchBtn;
            public WarAirPackageKind Kind;
            public bool Armed;
            public bool SelectedKind;
            public bool Hover;
        }

        private readonly Row[] rows = new Row[AirDispatchSpecs.Length];

        public StrAirDispatchDeck(
            RectTransform parent,
            Action<WarAirPackageKind> onLaunch,
            Action<WarAirPackageKind> onPickOnMap)
        {
            Rect = AvLay.Child(parent, "AirDispatchDeck");
            for (int i = 0; i < AirDispatchSpecs.Length; i++)
            {
                var spec = AirDispatchSpecs[i];
                RectTransform rt = AvLay.Child(Rect, "AirSpec_" + spec.Kind);
                AvFrame frame = AvFrame.Add(rt, "Frame", default);
                frame.Radius = 0f;
                frame.Stroke = 1f;
                frame.Bracket = 0f;
                AvLay.Fill(frame.rectTransform);

                TMP_Text icon = AvIcons.Make(rt, spec.Icon, 15f, AvInk.Select);
                TMP_Text title = AvText.Make(rt, "Title", AvTextRole.DataStrong, spec.Title, TextAlignmentOptions.MidlineLeft);
                TMP_Text desc = AvText.Make(rt, "Desc", AvTextRole.Micro, spec.Desc, TextAlignmentOptions.MidlineLeft);
                AvText.Fit(title, false);
                AvText.Fit(desc, false);
                title.overflowMode = TextOverflowModes.Ellipsis;
                desc.overflowMode = TextOverflowModes.Ellipsis;

                WarAirPackageKind kind = spec.Kind;
                AvControl launchBtn = AvControl.Make(rt, new AvControl.Spec("LAUNCH", () => onLaunch?.Invoke(kind), AvButtonStyle.Primary));
                launchBtn.SingleLine();
                launchBtn.SetLabelRole(AvTextRole.Micro);
                AvTip.Set(launchBtn.Rect, "Launch " + spec.Title + " immediately to the active front.");
                AvTip.Set(frame.rectTransform, "Click row to pick a target on the map for " + spec.Title + ".");

                var row = new Row
                {
                    Rect = rt,
                    Frame = frame,
                    Icon = icon,
                    Title = title,
                    Desc = desc,
                    LaunchBtn = launchBtn,
                    Kind = kind,
                };
                AvHit hit = AvHit.On(frame);
                hit.Hover = h => { row.Hover = h; PaintRow(row); };
                hit.Click = e =>
                {
                    if (e.button == PointerEventData.InputButton.Left)
                        onPickOnMap?.Invoke(kind);
                };

                rows[i] = row;
            }
            Restyle();
        }

        public void Bind(bool hasFront, bool airToolArmed, WarAirPackageKind pendingKind)
        {
            for (int i = 0; i < rows.Length; i++)
            {
                Row r = rows[i];
                r.SelectedKind = r.Kind == pendingKind;
                r.Armed = airToolArmed && r.SelectedKind;
                AvBind.Active(r.LaunchBtn, hasFront);
                PaintRow(r);
            }
        }

        public override float Measure(float width) => rows.Length * RowH + (rows.Length - 1) * RowGap;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float y = 0f;
            float launchW = 72f;
            for (int i = 0; i < rows.Length; i++)
            {
                Row r = rows[i];
                AvLay.Place(r.Rect, 0f, y, s.W, RowH);
                AvLay.Place(r.Icon.rectTransform, 8f, (RowH - 15f) * 0.5f, 15f, 15f);
                float textX = 28f;
                float textW = Mathf.Max(40f, s.W - textX - launchW - 14f);
                AvLay.Place(r.Title.rectTransform, textX, 4f, textW, 16f);
                AvLay.Place(r.Desc.rectTransform, textX, 20f, textW, 16f);
                AvLay.Place(r.LaunchBtn.Rect, s.W - launchW - 6f, (RowH - 24f) * 0.5f, launchW, 24f);
                y += RowH + RowGap;
            }
        }

        public override void Restyle()
        {
            for (int i = 0; i < rows.Length; i++)
            {
                rows[i].LaunchBtn.Restyle();
                PaintRow(rows[i]);
            }
        }

        private static void PaintRow(Row r)
        {
            Color sel = AvInk.Select;
            Color bg = r.Armed ? Color.Lerp(AvInk.Surface, sel, 0.16f)
                : r.Hover ? AvInk.Raised : AvInk.Surface;
            r.Frame.Paint(bg, r.Armed ? sel : AvInk.Hairline.WithAlpha(0.42f));
            r.Frame.SetLeftBar(r.Armed ? 3f : r.SelectedKind ? 2f : 0f, sel);
            r.Icon.color = r.Armed ? sel : AvInk.Friendly;
            r.Title.color = r.Armed ? sel : AvInk.Ink;
            r.Desc.color = AvInk.Dim;
        }
    }

    // Live Air Packages deck.
    private sealed class StrLiveAirDeck : AvPart
    {
        private const int MaxRows = 8;
        private const float RowH = 34f, RowGap = 3f;

        private sealed class Row
        {
            public RectTransform Rect;
            public AvFrame Frame;
            public TMP_Text Icon;
            public TMP_Text Title;
            public TMP_Text Phase;
            public WarAirPackageView Package;
            public bool Selected;
            public bool Hover;
        }

        private readonly Row[] rows = new Row[MaxRows];
        private readonly TMP_Text emptyText;
        private int count;

        public StrLiveAirDeck(RectTransform parent, Action<int> onSelect)
        {
            Rect = AvLay.Child(parent, "LiveAirDeck");
            emptyText = AvText.Make(Rect, "Empty", AvTextRole.ProseSmall, "No active air formations airborne.", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(emptyText, false);

            for (int i = 0; i < MaxRows; i++)
            {
                RectTransform rt = AvLay.Child(Rect, "AirRow" + i);
                AvFrame frame = AvFrame.Add(rt, "Frame", default);
                frame.Radius = 0f;
                frame.Stroke = 1f;
                frame.Bracket = 0f;
                AvLay.Fill(frame.rectTransform);
                AvTip.Set(frame.rectTransform, "Click to focus on map.");

                TMP_Text icon = AvIcons.Make(rt, AvIcon.Plane, 14f, AvInk.Friendly);
                TMP_Text title = AvText.Make(rt, "Title", AvTextRole.DataSmall, string.Empty, TextAlignmentOptions.MidlineLeft);
                TMP_Text phase = AvText.Make(rt, "Phase", AvTextRole.Micro, string.Empty, TextAlignmentOptions.MidlineRight);
                AvText.Fit(title, false);
                AvText.Fit(phase, false);
                title.overflowMode = TextOverflowModes.Ellipsis;

                var row = new Row
                {
                    Rect = rt,
                    Frame = frame,
                    Icon = icon,
                    Title = title,
                    Phase = phase,
                };
                AvHit hit = AvHit.On(frame);
                hit.Hover = h => { row.Hover = h; PaintRow(row); };
                hit.Click = e =>
                {
                    if (e.button == PointerEventData.InputButton.Left && row.Package.Id > 0)
                        onSelect?.Invoke(row.Package.Id);
                };

                rt.gameObject.SetActive(false);
                rows[i] = row;
            }
            Restyle();
        }

        public int Bind(in WarSnapshotView snap, List<WarAirPackageView> packages, int selectedAirId)
        {
            int total = packages != null ? packages.Count : 0;
            int prevCount = count;
            count = Math.Min(total, MaxRows);
            AvBind.Active(emptyText, count == 0);

            for (int i = 0; i < MaxRows; i++)
            {
                Row r = rows[i];
                bool active = i < count;
                AvBind.Active(r.Rect, active);
                if (!active) continue;

                WarAirPackageView p = packages[i];
                bool selected = p.Id == selectedAirId;
                if (selected == r.Selected && SameRow(in p, in r.Package)) continue;
                r.Package = p;
                r.Selected = selected;

                AvIcons.Set(r.Icon, p.IsRotary ? AvIcon.Helicopter : AvIcon.Plane, 14f);
                string tgt = p.TargetZoneId > 0
                    ? " → " + StrGeneralSeatModel.ZoneName(in snap, p.TargetZoneId)
                    : p.TargetFrontId > 0 ? " → F#" + p.TargetFrontId.ToString(CultureInfo.InvariantCulture) : string.Empty;
                string cs = string.IsNullOrEmpty(p.Callsign) ? "PKG #" + p.Id.ToString(CultureInfo.InvariantCulture) : p.Callsign.ToUpperInvariant();
                AvText.Set(r.Title,
                    cs + " · " + p.AliveCount.ToString(CultureInfo.InvariantCulture) + "/" +
                    Math.Max(p.AliveCount, p.PlannedCount).ToString(CultureInfo.InvariantCulture) + " " +
                    StrGeneralSeatModel.AirPackageKindShort(p.Kind) + tgt);
                AvText.Set(r.Phase, StrGeneralSeatModel.AirPhaseLabel(p.Phase));
                PaintRow(r);
            }

            if (count != prevCount) Changed();
            return Math.Max(0, total - count);
        }

        private static bool SameRow(in WarAirPackageView a, in WarAirPackageView b) =>
            a.Id == b.Id && a.Phase == b.Phase && a.AliveCount == b.AliveCount && a.PlannedCount == b.PlannedCount && a.Kind == b.Kind &&
            a.IsRotary == b.IsRotary && a.TargetZoneId == b.TargetZoneId && a.TargetFrontId == b.TargetFrontId && a.Callsign == b.Callsign;

        public override float Measure(float width)
        {
            if (count == 0) return 22f;
            return count * RowH + (count - 1) * RowGap;
        }

        public override void Place(AvSlot s)
        {
            base.Place(s);
            if (count == 0)
            {
                AvLay.Place(emptyText.rectTransform, 4f, 0f, s.W - 8f, 22f);
                return;
            }
            float y = 0f;
            float phaseW = 78f;
            for (int i = 0; i < count; i++)
            {
                Row r = rows[i];
                AvLay.Place(r.Rect, 0f, y, s.W, RowH);
                AvLay.Place(r.Icon.rectTransform, 7f, (RowH - 14f) * 0.5f, 14f, 14f);
                AvLay.Place(r.Title.rectTransform, 26f, 0f, Mathf.Max(40f, s.W - 26f - phaseW - 10f), RowH);
                AvLay.Place(r.Phase.rectTransform, s.W - phaseW - 6f, 0f, phaseW, RowH);
                y += RowH + RowGap;
            }
        }

        public override void Restyle()
        {
            emptyText.color = AvInk.Dim;
            for (int i = 0; i < MaxRows; i++) PaintRow(rows[i]);
        }

        private static void PaintRow(Row r)
        {
            Color sel = AvInk.Select;
            Color bg = r.Selected ? Color.Lerp(AvInk.Surface, sel, 0.14f)
                : r.Hover ? AvInk.Raised : AvInk.Surface;
            r.Frame.Paint(bg, r.Selected ? sel : AvInk.Hairline.WithAlpha(0.42f));
            r.Frame.SetLeftBar(r.Selected ? 3f : 0f, sel);
            r.Icon.color = r.Selected ? sel : AvInk.Friendly;
            r.Title.color = r.Selected ? sel : AvInk.Ink;
            r.Phase.color = r.Package.Phase == WarAirPhase.Engaging ? AvInk.Hostile
                : r.Package.Phase == WarAirPhase.OnStation ? AvInk.Friendly
                : r.Package.Phase == WarAirPhase.Rtb ? AvInk.Dim : AvInk.State(AvState.Caution);
        }
    }

    // Compact OPS Console quick-link bar at the bottom of AIR & OPS.
    private sealed class StrOpsLinkStrip : AvPart
    {
        private const float BarH = 44f, Pad = 8f;
        private readonly AvFrame frame;
        private readonly TMP_Text icon, title, summary;
        private readonly AvControl openBtn;
        private bool hasOp;

        public StrOpsLinkStrip(RectTransform parent, Action onOpenOps)
        {
            Rect = AvLay.Child(parent, "OpsLinkStrip");
            frame = AvFrame.Add(Rect, "Frame", default);
            frame.Radius = 0f;
            frame.Stroke = 1f;
            frame.Bracket = 0f;
            AvLay.Fill(frame.rectTransform);

            icon = AvIcons.Make(Rect, AvIcon.Bolt, 16f, AvInk.Select);
            title = AvText.Make(Rect, "Title", AvTextRole.Head, "SPECIAL OPERATIONS (OPS)", TextAlignmentOptions.MidlineLeft);
            summary = AvText.Make(Rect, "Summary", AvTextRole.Micro, string.Empty, TextAlignmentOptions.MidlineLeft);
            AvText.Fit(title, false);
            AvText.Fit(summary, false);

            openBtn = AvControl.Make(Rect, new AvControl.Spec("OPEN OPS", onOpenOps, AvButtonStyle.Primary, AvIcon.ArrowUpRight));
            openBtn.SingleLine();
            openBtn.SetLabelRole(AvTextRole.Micro);
            AvTip.Set(openBtn.Rect, "Switch to the OPS console for tactical fires, recon satellites, EW, and SOF.");
            Restyle();
        }

        public void Bind(string text, bool known)
        {
            hasOp = known;
            AvText.Set(summary, text ?? string.Empty);
            summary.color = hasOp ? AvInk.Friendly : AvInk.Dim;
        }

        public override float Measure(float width) => BarH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float btnW = 96f;
            AvLay.Place(icon.rectTransform, Pad, (BarH - 16f) * 0.5f, 16f, 16f);
            float tx = Pad + 22f;
            float tw = Mathf.Max(40f, s.W - tx - btnW - Pad - 8f);
            AvLay.Place(title.rectTransform, tx, 5f, tw, 17f);
            AvLay.Place(summary.rectTransform, tx, 22f, tw, 15f);
            AvLay.Place(openBtn.Rect, s.W - btnW - Pad, (BarH - 26f) * 0.5f, btnW, 26f);
        }

        public override void Restyle()
        {
            frame.Paint(AvInk.Surface, AvInk.Hairline.WithAlpha(0.55f));
            frame.SetLeftBar(2f, AvInk.Select);
            icon.color = AvInk.Select;
            title.color = AvInk.Ink;
            summary.color = hasOp ? AvInk.Friendly : AvInk.Dim;
            openBtn.Restyle();
        }
    }
}
