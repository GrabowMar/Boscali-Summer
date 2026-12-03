using System.Globalization;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Presentation.Fronts;
using BoscaliSummer.Features.Support.Presentation.Ops;
using BoscaliSummer.Features.Support.Runtime;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Support.Presentation.Space
{
    internal sealed partial class SpaceMapLayer
    {
        private const float PlotInset = 12f, LegendBottom = 44f, LegendCell = 81f, LegendRow = 18f;
        private static readonly string[] LegendNames = { "OWN", "PAD", "HOSTILE", "TRACK", "FOOTPRINT", "ASAT", "CORRIDOR" };

        private RectTransform plot, plotHead, plotLegend, plotPick, quickBar;
        private AvVector plotEdge, plotSwatches;
        private TMP_Text plotTitle, plotMode, plotDetail, plotInstruction, quickLabel;
        private readonly TMP_Text[] plotKeys = new TMP_Text[LegendNames.Length];
        private readonly AvControl[] quickBtns = new AvControl[3];
        private readonly System.Action[] quickActs = new System.Action[3];
        private bool quickRegistered;
        private Vector2 plotBounds, plotTheatre;
        private (int Slot, int Pad, int Track, int Serial) plotFocus = (-2, -2, -1, -1);

        private void DrawPlot(DynamicMap map, bool relief)
        {
            RectTransform viewport = map.mapBackground != null ? map.mapBackground.rectTransform : null;
            if (!active || viewport == null || viewport.rect.width < 144f || viewport.rect.height < 116f)
            {
                HidePlot();
                return;
            }
            if (plot == null) BuildPlot(viewport);
            if (plot.parent != viewport) plot.SetParent(viewport, false);
            if (!plot.gameObject.activeSelf) plot.gameObject.SetActive(true);
            Vector2 bounds = viewport.rect.size;
            if (plotBounds != bounds) LayoutPlot(bounds);

            AvText.Set(plotMode, relief ? "RELIEF" : "PLAN");
            UpdatePlotDetail();
            UpdateQuickBar(bounds);
            string instruction = desk.Banner ?? "";
            bool picking = instruction.Length > 0;
            if (plotPick.gameObject.activeSelf != picking) plotPick.gameObject.SetActive(picking);
            if (picking) AvText.Set(plotInstruction, instruction);
        }

        private void BuildPlot(RectTransform viewport)
        {
            plot = AvLay.Child(viewport, "Orbital plot chrome");
            AvLay.Fill(plot);
            CanvasGroup group = plot.gameObject.AddComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            group.interactable = false;
            plotEdge = AvVector.Create(plot, "Chart border", 64);

            plotHead = PlotPanel("Plot heading", PlotRule);
            plotTitle = PlotLabel(plotHead, "ORBITAL PLOT", AvTextRole.Title, PlotText);
            plotTitle.overflowMode = TextOverflowModes.Overflow;
            plotMode = PlotLabel(plotHead, "", AvTextRole.DataSmall, FocusInk, TextAlignmentOptions.MidlineRight);
            plotDetail = PlotLabel(plotHead, "", AvTextRole.DataSmall, MutedInk);
            AvText.Fit(plotDetail, false);

            plotLegend = PlotPanel("Plot key", PlotRule);
            plotSwatches = AvVector.Create(plotLegend, "Symbols", 80);
            for (int i = 0; i < LegendNames.Length; i++)
                plotKeys[i] = PlotLabel(plotLegend, LegendNames[i], AvTextRole.Micro, PlotText);

            plotPick = PlotPanel("Map pick", FocusInk);
            plotInstruction = PlotLabel(plotPick, "", AvTextRole.DataStrong, FocusInk);
            AvText.Fit(plotInstruction, false);
            plotPick.gameObject.SetActive(false);

            quickBar = PlotPanel("Quick action bar", FocusInk);
            CanvasGroup qg = quickBar.gameObject.AddComponent<CanvasGroup>();
            qg.ignoreParentGroups = true;
            qg.interactable = true;
            qg.blocksRaycasts = true;
            quickLabel = PlotLabel(quickBar, "", AvTextRole.DataSmall, FocusInk);
            for (int i = 0; i < quickBtns.Length; i++)
            {
                int idx = i;
                quickBtns[i] = AvControl.Make(quickBar, new AvControl.Spec("", () => quickActs[idx]?.Invoke(), AvButtonStyle.Default));
                quickBtns[i].Accent = FocusInk;
                quickBtns[i].SingleLine();
            }
            quickBar.gameObject.SetActive(false);
            quickRegistered = false;

            plotBounds = Vector2.zero;
            plotTheatre = Vector2.zero;
            plotFocus = (-2, -2, -1, -1);
        }

        private RectTransform PlotPanel(string name, Color edge)
        {
            RectTransform panel = AvLay.Child(plot, name);
            AvFrame frame = AvFrame.Add(panel, "Plate", AvChamfer.All(0f));
            AvLay.Fill(frame.rectTransform);
            frame.Bracket = 7f;
            frame.BracketColor = edge;
            frame.Paint(PlotPlate, edge.WithAlpha(0.7f));
            return panel;
        }

        private static TMP_Text PlotLabel(RectTransform parent, string value, AvTextRole role, Color color,
            TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft)
        {
            TMP_Text label = AvText.Make(parent, value.Length > 0 ? value : "Readout", role, value, align);
            label.raycastTarget = false;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.color = color;
            return label;
        }

        private void LayoutPlot(Vector2 bounds)
        {
            plotBounds = bounds;
            float available = bounds.x - PlotInset * 2f;
            float headerWidth = Mathf.Min(available, 218f);
            AvLay.Place(plotHead, PlotInset, PlotInset, headerWidth, 54f);
            AvText.Set(plotTitle, headerWidth < 174f ? "PLOT" : "ORBITAL PLOT");
            AvLay.Place(plotTitle, 11f, 3f, headerWidth - 65f, 26f);
            AvLay.Place(plotMode, headerWidth - 63f, 3f, 52f, 26f);
            AvLay.Place(plotDetail, 11f, 28f, headerWidth - 22f, 22f);

            float pickWidth = Mathf.Min(available, 530f);
            AvLay.Place(plotPick, PlotInset, PlotInset + 60f, pickWidth, 32f);
            AvLay.Place(plotInstruction, 10f, 3f, pickWidth - 20f, 26f);

            int columns = Mathf.Clamp(Mathf.FloorToInt((available - 14f) / LegendCell), 1, 2);
            int rows = (LegendNames.Length + columns - 1) / columns;
            float legendHeight = rows * LegendRow + 8f;
            plotLegend.gameObject.SetActive(legendHeight + 110f + LegendBottom < bounds.y);
            AvLay.Place(plotLegend, PlotInset, bounds.y - LegendBottom - legendHeight, columns * LegendCell + 14f, legendHeight);
            AvQuadBuffer keys = plotSwatches.Buffer;
            keys.Clear();
            for (int i = 0; i < LegendNames.Length; i++)
            {
                float x = 9f + i % columns * LegendCell, y = 4f + i / columns * LegendRow;
                AvLay.Place(plotKeys[i], x + 17f, y, LegendCell - 19f, LegendRow);
                LegendSymbol(keys, i, x + 7f, legendHeight - y - LegendRow * 0.5f);
            }
            plotSwatches.Commit();

            AvQuadBuffer edge = plotEdge.Buffer;
            edge.Clear();
            AvStrokes.Bracket(edge, 5f, 5f, bounds.x - 10f, bounds.y - 10f, 22f, 1.2f, FocusInk.ToRgba().WithAlpha(0.65f));
            for (int i = 1; i < 10; i++)
            {
                float x = i * bounds.x / 10f, y = i * bounds.y / 10f;
                float tick = i == 5 ? 7f : 4f;
                Rgba ink = PlotRule.ToRgba().WithAlpha(i == 5 ? 0.9f : 0.52f);
                AvStrokes.Line(edge, x, bounds.y - 5f, x, bounds.y - 5f - tick, 1f, ink);
                AvStrokes.Line(edge, x, 5f, x, 5f + tick, 1f, ink);
                AvStrokes.Line(edge, 5f, y, 5f + tick, y, 1f, ink);
                AvStrokes.Line(edge, bounds.x - 5f, y, bounds.x - 5f - tick, y, 1f, ink);
            }
            plotEdge.Commit();
        }

        private static void LegendSymbol(AvQuadBuffer b, int i, float x, float y)
        {
            Rgba ally = Own.ToRgba(), foe = Foe.ToRgba();
            switch (i)
            {
                case 0:
                    AvStrokes.Bracket(b, x - 4f, y - 4f, 8f, 8f, 4f, 1.2f, ally);
                    AvStrokes.Line(b, x - 7f, y, x + 7f, y, 1f, ally);
                    break;
                case 1: AvStrokes.Chevron(b, x, y, 5f, 90f, 1.4f, ally); break;
                case 2: AvStrokes.Diamond(b, x, y, 5f, 1.3f, foe); break;
                case 3: AvStrokes.DashedLine(b, x - 6f, y, x + 6f, y, 3f, 2f, 1.4f, FocusInk.ToRgba()); break;
                case 4: AvStrokes.Ring(b, x, y, 5f, 12, 1.2f, ally); break;
                case 5:
                    AvStrokes.Line(b, x - 4f, y - 4f, x + 4f, y + 4f, 1.4f, foe);
                    AvStrokes.Line(b, x - 4f, y + 4f, x + 4f, y - 4f, 1.4f, foe);
                    break;
                case 6: AvStrokes.DashedRing(b, x, y, 5f, 6, 0.5f, 1.3f, CorridorInk.ToRgba()); break;
            }
        }

        private void UpdatePlotDetail()
        {
            int slot = desk.Slot;
            bool ownFocus = slot >= 0 && slot < Slots && present[slot];
            OpsSlotRow row = ownFocus ? ops.Slots[slot] : default;
            var selection = (ownFocus ? slot : -1, desk.Pad, desk.Hostile, ownFocus ? (row.Serial << 2) | (int)row.Kind : -1);
            var theatre = new Vector2(width, height);
            if (plotFocus == selection && plotTheatre == theatre) return;
            plotFocus = selection;
            plotTheatre = theatre;
            string scale = (width / 1000f).ToString("0", CultureInfo.InvariantCulture) + " × " +
                (height / 1000f).ToString("0", CultureInfo.InvariantCulture) + " KM";
            string focus = ownFocus ? SpaceProgression.SatName(row.Kind, row.Serial) : desk.Hostile != 0 ? "TRK T" + desk.Hostile :
                desk.Pad >= 0 ? SpaceProgression.PadName(desk.Pad) : "THEATRE";
            AvText.Set(plotDetail, focus + "  /  " + scale);
        }

        private void UpdateQuickBar(Vector2 bounds)
        {
            if (quickBar == null || desk == null || !active || ops == null || bounds.x < 520f)
            {
                SetQuickShown(false);
                return;
            }
            string head = "";
            int n = 0;
            int slot = desk.Slot;
            if (slot >= 0 && slot < Slots && present[slot])
            {
                OpsSlotRow row = ops.Slots[slot];
                head = SpaceProgression.SatName(row.Kind, row.Serial);
                bool ready = !darkMark[slot] && row.BusyUntil <= now && row.RechargeEnd <= now;
                if (row.Kind == BirdKind.Radar)
                {
                    SetQuickBtn(n++, "RECON", AvButtonStyle.Primary, ready, () => desk.FireAbility?.Invoke(SupportActionId.Recon), "Arm RECON SWEEP (0 AP) on the map.");
                    SetQuickBtn(n++, "OVERWATCH", AvButtonStyle.Default, ready, () => desk.FireAbility?.Invoke(SupportActionId.Overwatch), "Arm GMTI OVERWATCH (0 AP) on the map.");
                    SetQuickBtn(n++, "PIP FEED", AvButtonStyle.Default, true, () => desk.OpenPip?.Invoke(slot), "Open compact PIP downlink for " + head + ".");
                }
                else if (row.Kind == BirdKind.Optical)
                {
                    SetQuickBtn(n++, "CAMERA", AvButtonStyle.Primary, ready, () => desk.FireAbility?.Invoke(SupportActionId.SatCamera), "Arm LIVE CAMERA (0 AP) on the map.");
                    SetQuickBtn(n++, "PIP FEED", AvButtonStyle.Default, true, () => desk.OpenPip?.Invoke(slot), "Open compact PIP downlink for " + head + ".");
                }
                else
                {
                    bool armedRounds = ready && row.Rounds > 0;
                    SetQuickBtn(n++, "STARFALL", AvButtonStyle.Primary, armedRounds, () => desk.FireAbility?.Invoke(SupportActionId.Starfall), "Arm STARFALL salvo (0 AP) on the map.");
                    SetQuickBtn(n++, "ORBITAL ROD", AvButtonStyle.Danger, armedRounds, () => desk.FireAbility?.Invoke(SupportActionId.Artillery), "Arm ORBITAL ROD strike (0 AP) on the map.");
                }
            }
            else if (desk.Pad >= 0 && desk.Pad < Pads && (padsLive & (1 << desk.Pad)) != 0)
            {
                OpsSiteRow padRow = pads[desk.Pad];
                int tier = Mathf.Clamp(padRow.Tier > 0 ? padRow.Tier : 1, 1, SpaceProgression.MaxPadTier);
                head = SpaceProgression.PadName(desk.Pad) + " · T" + tier;
                if (tier < SpaceProgression.MaxPadTier && !padRow.Upgrading)
                    SetQuickBtn(n++, "UPGRADE T" + (tier + 1), AvButtonStyle.Primary, true, () => desk.UpgradePad?.Invoke(desk.Pad), "Upgrade " + SpaceProgression.PadName(desk.Pad) + " to Tier " + (tier + 1) + ".");
                SetQuickBtn(n++, "LAUNCH ->", AvButtonStyle.Default, true, () => desk.OpenLaunchFromPad?.Invoke(desk.Pad), "Open 2 · LAUNCH on " + SpaceProgression.PadName(desk.Pad) + ".");
            }
            else if (desk.Hostile > 0)
            {
                head = "TRK T" + desk.Hostile;
                SetQuickBtn(n++, "LAUNCH ASAT", AvButtonStyle.Danger, true, () => desk.InterceptTrack?.Invoke(desk.Hostile), "Stage a pad-launched ASAT interceptor for T" + desk.Hostile + ".");
            }

            if (n == 0)
            {
                SetQuickShown(false);
                return;
            }
            SetQuickShown(true);
            for (int i = n; i < quickBtns.Length; i++) quickBtns[i].Rect.gameObject.SetActive(false);

            AvText.Set(quickLabel, head);
            float labelW = Mathf.Clamp(AvText.Width(quickLabel) + 12f, 64f, 128f);
            float btnW = 98f, gap = 6f;
            float totalW = Mathf.Min(bounds.x - PlotInset * 2f - 230f, 12f + labelW + n * (btnW + gap));
            float barX = Mathf.Max(PlotInset + 226f, (bounds.x - totalW) * 0.5f);
            AvLay.Place(quickBar, barX, PlotInset, totalW, 34f);
            AvLay.Place(quickLabel, 10f, 4f, labelW, 26f);
            float bx = 10f + labelW;
            float eachW = Mathf.Max(64f, (totalW - bx - 8f - (n - 1) * gap) / n);
            for (int i = 0; i < n; i++)
                AvLay.Place(quickBtns[i].Rect, bx + i * (eachW + gap), 4f, eachW, 26f);
        }

        private void SetQuickBtn(int index, string label, AvButtonStyle style, bool enabled, System.Action act, string help)
        {
            AvControl c = quickBtns[index];
            c.Rect.gameObject.SetActive(true);
            c.SetStyle(style);
            OpsKit.Label(c, label);
            OpsKit.Enable(c, enabled);
            c.Help = help;
            quickActs[index] = act;
        }

        private void SetQuickShown(bool show)
        {
            if (quickBar == null) return;
            if (quickBar.gameObject.activeSelf != show) quickBar.gameObject.SetActive(show);
            if (show && !quickRegistered) { MapControlRects.Register(quickBar); quickRegistered = true; }
            else if (!show && quickRegistered) { MapControlRects.Unregister(quickBar); quickRegistered = false; }
        }

        private void HidePlot()
        {
            SetQuickShown(false);
            if (plot != null && plot.gameObject.activeSelf) plot.gameObject.SetActive(false);
        }

        private void ResetPlot()
        {
            SetQuickShown(false);
            if (plot != null) Destroy(plot.gameObject);
            plot = plotHead = plotLegend = plotPick = quickBar = null;
            quickLabel = null;
            System.Array.Clear(quickBtns, 0, quickBtns.Length);
            System.Array.Clear(quickActs, 0, quickActs.Length);
            plotEdge = plotSwatches = null;
            plotTitle = plotMode = plotDetail = plotInstruction = null;
            System.Array.Clear(plotKeys, 0, plotKeys.Length);
        }
    }
}
