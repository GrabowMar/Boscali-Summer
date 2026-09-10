using TMPro;
using UnityEngine;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Presentation.Str;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.MapUi
{
    internal sealed class StrMapChrome
    {
        private const float PlateH = 28f, ToggleH = 20f, LegendRow = 18f, LegendPad = 6f, SwatchW = 24f;

        private readonly StrMapOverlay owner;
        private readonly StrControls controls;
        private readonly RectTransform plate, legend;
        private readonly RectTransform mapChrome;
        private readonly AvFrame plateFrame, legendFrame;
        private readonly TMP_Text plateTitle, plateLine;
        private readonly StrButton fronts, operation, sorties;
        private readonly AvVector[] swatches = new AvVector[StrOverlayPlan.MaxLegend];
        private readonly TMP_Text[] labels = new TMP_Text[StrOverlayPlan.MaxLegend];
        private string lastLine = "";
        private int legendSignature;
        private bool legendBuilt;
        private int legendCount;
        private float viewportWidth = -1f, legendHeight;
        private float plateWidth = -1f;
        private bool embedded, shown = true;

        internal StrMapChrome(RectTransform viewport, StrMapOverlay owner, StrControls controls)
        {
            this.owner = owner;
            this.controls = controls;
            mapChrome = viewport;

            plate = Panel(viewport, "StrLayerPlate", new Vector2(0f, 1f), new Vector2(12f, -8f), out plateFrame);
            plateTitle = AvText.Make(plate, "Title", AvTextRole.Micro, "STR", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(plateTitle, false);
            plateTitle.raycastTarget = false;
            plateLine = AvText.Make(plate, "Line", AvTextRole.Micro, "", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(plateLine, false);
            plateLine.raycastTarget = false;
            fronts = Toggle(StrLayers.Fronts);
            operation = Toggle(StrLayers.Operation);
            sorties = Toggle(StrLayers.Sorties);

            legend = Panel(viewport, "StrLegend", new Vector2(0f, 0f), new Vector2(12f, 10f), out legendFrame);
            for (int i = 0; i < swatches.Length; i++)
            {
                swatches[i] = AvVector.Create(legend, "Swatch " + i, 8);
                RectTransform sw = swatches[i].rectTransform;
                sw.anchorMin = sw.anchorMax = new Vector2(0f, 1f);
                sw.pivot = Vector2.zero;
                sw.sizeDelta = new Vector2(SwatchW, LegendRow);
                labels[i] = AvText.Make(legend, "Label " + i, AvTextRole.Micro, "", TextAlignmentOptions.MidlineLeft);
                AvText.Fit(labels[i], false);
                labels[i].raycastTarget = false;
            }
            legend.gameObject.SetActive(false);
        }

        internal float BottomReserve => legend.gameObject.activeSelf ? legendHeight + 10f + 6f : 0f;

        internal RectTransform Plate => plate;
        internal RectTransform Legend => legend;

        internal void SetShown(bool on)
        {
            shown = on;
            if (plate.gameObject.activeSelf != on) plate.gameObject.SetActive(on);
            bool legendOn = on && legendCount > 0;
            if (legend.gameObject.activeSelf != legendOn) legend.gameObject.SetActive(legendOn);
        }

        private static RectTransform Panel(RectTransform viewport, string name, Vector2 corner, Vector2 offset, out AvFrame frame)
        {
            var rect = AvLay.Child(viewport, name);
            rect.anchorMin = rect.anchorMax = corner;
            rect.pivot = corner;
            rect.anchoredPosition = offset;
            frame = AvFrame.Add(rect, "Frame", AvChamfer.Diagonal(5f));
            AvLay.Fill(frame.rectTransform);
            frame.Stroke = 1f;
            frame.raycastTarget = true;
            return rect;
        }

        private StrButton Toggle(StrLayers layer)
        {
            var toggle = new StrButton(plate, layer.ToString().ToUpperInvariant(), AvButtonStyle.Quiet, () =>
            {
                IStrHub hub = owner.Hub;
                if (hub == null) return new StrAct(StrWhy.NoBoard, "NO BOARD YET");
                StrUiState ui = hub.Ui;
                bool on = layer == StrLayers.Fronts ? ui.ShowFronts : layer == StrLayers.Operation ? ui.ShowOperation : ui.ShowSorties;
                hub.SetLayer(layer, !on);
                return new StrAct(StrWhy.None, "", true);
            });
            toggle.Control.Bracket = 0f;
            return toggle;
        }

        internal void BindPlate(StrViewModel vm, in StrUiState ui)
        {
            Bind(fronts, "layer.fronts", "FRONTS", ui.ShowFronts, "STR layer: platform badges and lane bars of every front. Lit = shown.");
            Bind(operation, "layer.operation", "OPERATION", ui.ShowOperation, "STR layer: the main effort, its axis, groups and wave route, and the proposals. Lit = shown.");
            Bind(sorties, "layer.sorties", "SORTIES", ui.ShowSorties, "STR layer: sortie markers and zones, and the enemy command posts when the host reports any. Lit = shown.");
            string line = StrPanelText.LayerLine(vm);

            if (line != lastLine)
            {
                lastLine = line;
                AvText.Set(plateLine, line);
            }
            plateLine.color = AvInk.Dim;
            plateTitle.color = AvInk.Key;
            RefreshLayout(true);
        }

        internal void RefreshLayout(bool force = false)
        {
            if (plate == null) return;
            bool docked = MfdMapControls.Shown;
            RectTransform host = docked ? MfdMapControls.TheaterSlot : mapChrome;
            if (host == null)
            {
                if (plate.gameObject.activeSelf) plate.gameObject.SetActive(false);
                return;
            }
            float width = docked ? host.rect.width : -1f;
            bool moved = plate.parent != host;
            if (moved)
            {
                MapUiPointer.Unregister(plate);
                plate.SetParent(host, false);

                if (!docked) MapUiPointer.Register(plate);
            }
            if (plate.gameObject.activeSelf != shown) plate.gameObject.SetActive(shown);
            if (!force && !moved && embedded == docked && Mathf.Abs(plateWidth - width) < .5f) return;
            embedded = docked;
            plateWidth = width;
            plateFrame.gameObject.SetActive(!docked);
            if (docked)
            {
                AvLay.Fill(plate);
                AvLay.Place(plateTitle.rectTransform, 0f, 0f, 34f, 28f);
                float available = Mathf.Max(4f, width - 42f);
                float total = fronts.Control.PreferredWidth + operation.Control.PreferredWidth + sorties.Control.PreferredWidth + 36f;
                float scale = Mathf.Min(1f, available / total), x = 42f;
                x = PlaceDocked(fronts, x, scale);
                x = PlaceDocked(operation, x, scale);
                x = PlaceDocked(sorties, x, scale);
                AvLay.Place(plateLine.rectTransform, x + 4f, 0f, Mathf.Max(1f, width - x - 4f), 28f);
                plateLine.overflowMode = TextOverflowModes.Ellipsis;
                return;
            }
            plate.anchorMin = plate.anchorMax = plate.pivot = new Vector2(0f, 1f);
            plate.anchoredPosition = new Vector2(12f, -8f);
            float stockX = 8f, y = (PlateH - ToggleH) * .5f;
            float titleW = Mathf.Ceil(AvText.Width(plateTitle)) + 5f;
            AvLay.Place(plateTitle.rectTransform, stockX, y, titleW, ToggleH);
            stockX += titleW;
            stockX = Place(fronts, stockX, y);
            stockX = Place(operation, stockX, y);
            stockX = Place(sorties, stockX, y);
            float lineW = Mathf.Ceil(AvText.Width(plateLine));
            AvLay.Place(plateLine.rectTransform, stockX + 8f, y, Mathf.Max(lineW, 20f), ToggleH);
            plate.sizeDelta = new Vector2(stockX + 8f + lineW + 10f, PlateH);
            plateFrame.Paint(AvInk.Ground.WithAlpha(0.9f), AvInk.Frame.WithAlpha(0.9f));
        }

        private static float PlaceDocked(StrButton button, float x, float scale)
        {
            float width = (button.Control.PreferredWidth + 8f) * scale;
            button.Place(x, 0f, width, 28f);
            return x + width + 4f * scale;
        }

        private void Bind(StrButton button, string id, string text, bool on, string help) =>
            button.Bind(controls, id, text, () => new StrAct(StrWhy.None, ""), help, on);

        private static float Place(StrButton button, float x, float y)
        {
            float w = Mathf.Ceil(button.Control.PreferredWidth) + 4f;
            button.Place(x, y, w, ToggleH);
            return x + w + 2f;
        }

        internal void BindLegend(StrOverlayPlan plan, float width)
        {
            int signature = plan.LegendCount;
            for (int i = 0; i < plan.LegendCount; i++)
                signature = signature * 31 + plan.Legend[i].Label.GetHashCode() * 7 + (int)plan.Legend[i].Shape * 3 + (int)plan.Legend[i].Ink;
            if (legendBuilt && signature == legendSignature && Mathf.Abs(width - viewportWidth) < 1f) return;
            legendBuilt = true; legendSignature = signature; viewportWidth = width;

            legendCount = plan.LegendCount;
            legend.gameObject.SetActive(legendCount > 0 && plate.gameObject.activeSelf);
            float room = Mathf.Max(200f, width - 24f - 2f * LegendPad), x = LegendPad, row = 0f, widest = 0f;
            for (int i = 0; i < swatches.Length; i++)
            {
                bool on = i < plan.LegendCount;
                swatches[i].gameObject.SetActive(on);
                labels[i].gameObject.SetActive(on);
                if (!on) continue;
                StrLegendEntry e = plan.Legend[i];
                AvText.Set(labels[i], e.Label);
                labels[i].color = AvInk.Dim;
                float labelW = Mathf.Ceil(AvText.Width(labels[i])), entryW = SwatchW + 4f + labelW + 12f;
                if (x > LegendPad && x + entryW > room) { x = LegendPad; row += LegendRow + 2f; }
                swatches[i].rectTransform.anchoredPosition = new Vector2(x, -(LegendPad + row + LegendRow));
                AvLay.Place(labels[i].rectTransform, x + SwatchW + 4f, LegendPad + row, labelW + 2f, LegendRow);
                DrawSwatch(swatches[i], e);
                x += entryW;
                widest = Mathf.Max(widest, x);
            }
            legendHeight = LegendPad * 2f + row + LegendRow;
            legend.sizeDelta = new Vector2(Mathf.Min(room + 2f * LegendPad, widest + LegendPad - 6f), legendHeight);
            legendFrame.Paint(AvInk.Ground.WithAlpha(0.88f), AvInk.Frame.WithAlpha(0.8f));
        }

        private static readonly float[] swatchX = new float[3], swatchY = new float[3];

        private static void DrawSwatch(AvVector v, StrLegendEntry e)
        {
            AvQuadBuffer b = v.Buffer;
            b.Clear();
            Rgba ink = StrInk.RgbaOf(e.Ink), under = AvInk.Ground.WithAlpha(0.9f).ToRgba();
            float cx = SwatchW * 0.5f, cy = LegendRow * 0.5f;
            switch (e.Shape)
            {
                case StrShape.DashedArrow:
                case StrShape.Arrow:
                    StrStrokes.DashedArrow(b, 1f, cy, SwatchW - 1f, cy, 4f, 2.5f, 0f, StrShapeInk.StrokeWidth, 6f, ink);
                    break;
                case StrShape.DashedLine:
                    StrStrokes.DashedLine(b, 1f, cy, SwatchW - 1f, cy, 4f, 2.5f, 0f, StrShapeInk.StrokeWidth, ink);
                    break;
                case StrShape.Offensive:
                    swatchX[0] = 1f; swatchX[1] = SwatchW * 0.5f; swatchX[2] = SwatchW - 1f;
                    swatchY[0] = swatchY[1] = swatchY[2] = cy;
                    StrStrokes.Offensive(b, swatchX, swatchY, 3, 1.6f, 2.2f, 5f, 0.8f, new Rgba(ink.R, ink.G, ink.B, ink.A * 0.92f), new Rgba(0f, 0f, 0f, ink.A * 0.55f));
                    break;
                case StrShape.DashedRing:
                    AvStrokes.DashedRing(b, cx, cy, 6.5f, 8, 0.6f, StrShapeInk.StrokeWidth, ink);
                    break;
                case StrShape.Ring:
                    AvStrokes.Ring(b, cx, cy, 6.5f, 16, StrShapeInk.StrokeWidth, ink);
                    break;
                default:
                    StrShapeInk.Glyph(b, e.Shape, cx, cy, 1f, ink, under);
                    break;
            }
            v.Commit();
        }
    }
}
