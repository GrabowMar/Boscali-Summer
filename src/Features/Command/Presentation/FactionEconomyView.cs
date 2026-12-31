using System;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>
/// The parts of the FAC page's economy view: GDP, treasury, factory and manpower tiles with sparklines, the industry and
/// resource ledger, and the bar for donating to the treasury.
/// </summary>
internal static class FactionEconomyUi
{
    internal sealed class SparklineGraphic : MaskableGraphic
    {
        private readonly float[] samples = new float[32];
        private int count;
        private Color lineColor = Color.white;
        private Color fillColor = Color.white;
        private Color gridColor = Color.clear;

        public void SetData(float[] source, Color line, Color fill, Color grid)
        {
            int nextCount = 0;
            bool changed = lineColor != line || fillColor != fill || gridColor != grid;
            if (source != null)
            {
                int start = Mathf.Max(0, source.Length - samples.Length);
                nextCount = source.Length - start;
                if (nextCount != count) changed = true;
                for (int i = 0; i < nextCount; i++)
                {
                    float v = source[start + i];
                    if (!float.IsFinite(v)) v = 0f;
                    if (!changed && !Mathf.Approximately(samples[i], v)) changed = true;
                    samples[i] = v;
                }
            }
            else if (count != 0)
            {
                changed = true;
            }
            count = nextCount;
            lineColor = line;
            fillColor = fill;
            gridColor = grid;
            if (changed) SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = GetPixelAdjustedRect();
            if (r.width <= 4f || r.height <= 4f) return;

            float x0 = r.xMin + 1f;
            float x1 = r.xMax - 2f;
            float y0 = r.yMin + 1f;
            float y1 = r.yMax - 2f;
            float w = Mathf.Max(1f, x1 - x0);
            float h = Mathf.Max(1f, y1 - y0);

            if (gridColor.a > 0.001f)
            {
                AddSegment(vh, x0, y0, x1, y0, 1f, gridColor);
                float midY = y0 + h * 0.5f;
                AddSegment(vh, x0, midY, x1, midY, 1f, gridColor.WithAlpha(gridColor.a * 0.55f));
            }

            if (count == 0) return;
            if (count == 1)
            {
                float cy = y0 + h * 0.5f;
                AddSegment(vh, x0, cy, x1, cy, 1.5f, lineColor);
                AddQuad(vh, x1 - 1.5f, cy - 1.5f, x1 + 1.5f, cy + 1.5f, lineColor);
                return;
            }

            float min = float.MaxValue, max = float.MinValue;
            for (int i = 0; i < count; i++)
            {
                if (samples[i] < min) min = samples[i];
                if (samples[i] > max) max = samples[i];
            }
            float span = max - min;
            if (span < 1e-4f)
            {
                min -= 1f;
                span = 2f;
            }
            else
            {
                float pad = span * 0.12f;
                min -= pad;
                span += 2f * pad;
            }

            Color areaTop = fillColor.WithAlpha(0.22f);
            Color areaBot = fillColor.WithAlpha(0.02f);

            float prevX = x0;
            float prevY = y0 + Mathf.Clamp01((samples[0] - min) / span) * h;
            for (int i = 1; i < count; i++)
            {
                float t = i / (float)(count - 1);
                float nx = x0 + t * w;
                float ny = y0 + Mathf.Clamp01((samples[i] - min) / span) * h;

                int c = vh.currentVertCount;
                vh.AddVert(new Vector3(prevX, y0), areaBot, Vector4.zero);
                vh.AddVert(new Vector3(prevX, prevY), areaTop, Vector4.zero);
                vh.AddVert(new Vector3(nx, ny), areaTop, Vector4.zero);
                vh.AddVert(new Vector3(nx, y0), areaBot, Vector4.zero);
                vh.AddTriangle(c, c + 1, c + 2);
                vh.AddTriangle(c, c + 2, c + 3);

                AddSegment(vh, prevX, prevY, nx, ny, 1.75f, lineColor);
                prevX = nx;
                prevY = ny;
            }

            AddQuad(vh, prevX - 2f, prevY - 2f, prevX + 2f, prevY + 2f, lineColor);
        }

        private static void AddSegment(VertexHelper vh, float ax, float ay, float bx, float by, float thickness, Color c)
        {
            Vector2 d = new Vector2(bx - ax, by - ay);
            float len = d.magnitude;
            if (len < 0.01f) return;
            Vector2 n = new Vector2(-d.y, d.x) * (thickness * 0.5f / len);
            int idx = vh.currentVertCount;
            vh.AddVert(new Vector3(ax - n.x, ay - n.y), c, Vector4.zero);
            vh.AddVert(new Vector3(ax + n.x, ay + n.y), c, Vector4.zero);
            vh.AddVert(new Vector3(bx + n.x, by + n.y), c, Vector4.zero);
            vh.AddVert(new Vector3(bx - n.x, by - n.y), c, Vector4.zero);
            vh.AddTriangle(idx, idx + 1, idx + 2);
            vh.AddTriangle(idx, idx + 2, idx + 3);
        }

        private static void AddQuad(VertexHelper vh, float x0, float y0, float x1, float y1, Color c)
        {
            int idx = vh.currentVertCount;
            vh.AddVert(new Vector3(x0, y0), c, Vector4.zero);
            vh.AddVert(new Vector3(x0, y1), c, Vector4.zero);
            vh.AddVert(new Vector3(x1, y1), c, Vector4.zero);
            vh.AddVert(new Vector3(x1, y0), c, Vector4.zero);
            vh.AddTriangle(idx, idx + 1, idx + 2);
            vh.AddTriangle(idx, idx + 2, idx + 3);
        }
    }

    internal sealed class MacroSparklineDeck : AvPart
    {
        private const float TileH = 88f, Gap = 6f, PadX = 10f, PadY = 6f;

        private sealed class Tile
        {
            public AvFrame Frame;
            public TMP_Text Title, Delta, Value;
            public SparklineGraphic Spark;
            public AvState State = AvState.Info;
            public AvState DeltaState = AvState.Inert;
            public float[] Samples;
        }

        private readonly Tile[] tiles = new Tile[4];

        public MacroSparklineDeck(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "EconomyMacroDeck");
            string[] names = { MfdStrings.CommandOverlay.Gdp, MfdStrings.CommandOverlay.Treasury, MfdStrings.CommandOverlay.Factories, MfdStrings.CommandOverlay.ManpowerPool };
            for (int i = 0; i < 4; i++)
            {
                var t = new Tile();
                t.Frame = AvFrame.Add(Rect, "Tile" + i, default);
                t.Frame.Radius = 0f;
                t.Frame.Stroke = 1f;
                t.Frame.Bracket = 0f;
                t.Title = AvText.Make(Rect, "Title" + i, AvTextRole.Label, names[i], TextAlignmentOptions.MidlineLeft);
                t.Delta = AvText.Make(Rect, "Delta" + i, AvTextRole.DataSmall, "--", TextAlignmentOptions.MidlineRight);
                t.Value = AvText.Make(Rect, "Value" + i, AvTextRole.Display, "--", TextAlignmentOptions.MidlineLeft);
                AvText.Fit(t.Title, false);
                AvText.Fit(t.Delta, false);
                AvText.Fit(t.Value, false);

                var spGo = new GameObject("Spark" + i, typeof(RectTransform), typeof(CanvasRenderer));
                spGo.transform.SetParent(Rect, false);
                t.Spark = spGo.AddComponent<SparklineGraphic>();
                t.Spark.raycastTarget = false;
                tiles[i] = t;
            }
            Restyle();
        }

        public void Bind(FactionHQ hq, in WarEconomyTelemetryView econ, bool hasWar)
        {
            float funds = hq != null ? hq.factionFunds : econ.Funds;
            if (!hasWar)
            {
                SetTile(0, "--", MfdStrings.CommandOverlay.Offline, AvState.Inert, AvState.Inert, null, MfdStrings.CommandOverlay.WarSpineInactive);
                SetTile(1, hq != null ? UnitConverter.ValueReading(funds) : "--", MfdStrings.CommandOverlay.Treasury, hq != null && funds < 0f ? AvState.Caution : AvState.Ready, AvState.Inert, null,
                    hq != null ? MfdStrings.CommandOverlay.FactionTreasuryTip(UnitConverter.ValueReading(funds)) : MfdStrings.CommandOverlay.NoFactionData);
                SetTile(2, "--", MfdStrings.CommandOverlay.Offline, AvState.Inert, AvState.Inert, null, MfdStrings.CommandOverlay.WarSpineInactive);
                SetTile(3, "--", MfdStrings.CommandOverlay.Offline, AvState.Inert, AvState.Inert, null, MfdStrings.CommandOverlay.WarSpineInactive);
                return;
            }

            // 0: GDP ($M)
            string gdpText = UnitConverter.ValueReading(econ.GdpMillions);
            string gdpDelta = (econ.GdpGrowthPctPerMin >= 0f ? "+" : "") + econ.GdpGrowthPctPerMin.ToString("0.0", CultureInfo.InvariantCulture) + "%/m";
            AvState gdpDeltaSt = econ.GdpGrowthPctPerMin > 0.05f ? AvState.Ready : econ.GdpGrowthPctPerMin < -0.05f ? AvState.Danger : AvState.Inert;
            SetTile(0, gdpText, gdpDelta, AvState.Info, gdpDeltaSt, econ.GdpHistory,
                MfdStrings.CommandOverlay.GdpTip(gdpText, gdpDelta));

            // 1: Treasury & Cashflow
            float net = econ.NetCashflowPerMin;
            string netText = (net >= 0f ? "+" : "-") + UnitConverter.ValueReading(Mathf.Abs(net)) + "/m";
            AvState fundsSt = funds < 0f ? AvState.Caution : AvState.Ready;
            AvState netSt = net > 0.5f ? AvState.Ready : net < -0.5f ? AvState.Danger : AvState.Inert;
            SetTile(1, UnitConverter.ValueReading(funds), netText, fundsSt, netSt, econ.FundsHistory,
                MfdStrings.CommandOverlay.TreasuryTip(UnitConverter.ValueReading(funds), UnitConverter.ValueReading(econ.IncomePerMin)));

            // 2: Industrial Output
            float cap = econ.IntactFactories + econ.SyntheticFactories;
            string capText = cap.ToString("0.#", CultureInfo.InvariantCulture);
            string effPct = Mathf.RoundToInt(econ.IndustrialEfficiencyPct).ToString(CultureInfo.InvariantCulture) + "%";
            string effText = MfdStrings.CommandOverlay.EfficiencyBadge(effPct);
            AvState effSt = econ.IndustrialEfficiencyPct >= 85f ? AvState.Ready
                : econ.IndustrialEfficiencyPct >= 55f ? AvState.Caution : AvState.Danger;
            SetTile(2, capText, effText, effSt, effSt, econ.IndustryHistory,
                MfdStrings.CommandOverlay.FactoriesTip(econ.IntactFactories, econ.TotalFactories, econ.DamagedFactories, econ.SyntheticFactories, effPct));

            // 3: Manpower Pool
            string mpText = AvNum.Compact(econ.ManpowerReserve);
            string mpDelta = "+" + Mathf.RoundToInt(econ.ManpowerReplenishPerMin).ToString(CultureInfo.InvariantCulture) + "/m";
            AvState mpSt = econ.ManpowerReserve > 0 ? AvState.Ready : AvState.Caution;
            SetTile(3, mpText, mpDelta, mpSt, econ.ManpowerReplenishPerMin > 0f ? AvState.Info : AvState.Inert, econ.ManpowerHistory,
                MfdStrings.CommandOverlay.ManpowerTip(AvNum.Thousands(econ.ManpowerReserve), AvNum.Thousands(econ.ManpowerFielded), AvNum.Thousands(econ.ManpowerTotal), AvNum.Thousands(econ.ManpowerCasualties), mpDelta));
        }

        private void SetTile(int index, string value, string delta, AvState state, AvState deltaState, float[] samples, string tip)
        {
            Tile t = tiles[index];
            AvText.Set(t.Value, value);
            AvText.Set(t.Delta, delta);
            t.State = state;
            t.DeltaState = deltaState;
            t.Samples = samples;
            AvTip.Set(t.Frame.rectTransform, tip);
            PaintTile(t);
        }

        public override float Measure(float width) => TileH * 2f + Gap;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float colW = AvFlowMath.ColumnWidth(s.W, 2, Gap);
            for (int i = 0; i < 4; i++)
            {
                int col = i & 1;
                int row = i >> 1;
                float x = col * (colW + Gap);
                float y = row * (TileH + Gap);
                float ix = x + PadX;
                float iw = Mathf.Max(20f, colW - 2f * PadX);
                Tile t = tiles[i];
                AvLay.Place(t.Frame.rectTransform, x, y, colW, TileH);
                float deltaW = Mathf.Min(iw * 0.48f, 84f);
                AvLay.Place(t.Title.rectTransform, ix, y + PadY, Mathf.Max(20f, iw - deltaW - 4f), 22f);
                AvLay.Place(t.Delta.rectTransform, ix + iw - deltaW, y + PadY, deltaW, 22f);
                float valW = Mathf.Min(iw * 0.56f, 118f);
                AvLay.Place(t.Value.rectTransform, ix, y + PadY + 26f, valW, 40f);
                float sparkX = ix + valW + 8f;
                float sparkW = Mathf.Max(24f, ix + iw - sparkX);
                AvLay.Place((RectTransform)t.Spark.transform, sparkX, y + PadY + 28f, sparkW, TileH - PadY - 36f);
            }
        }

        public override void Restyle()
        {
            for (int i = 0; i < 4; i++) PaintTile(tiles[i]);
        }

        private static void PaintTile(Tile t)
        {
            Color stateColor = t.State == AvState.Inert ? AvInk.Dim : AvInk.State(t.State);
            Color deltaColor = t.DeltaState == AvState.Inert ? AvInk.Dim : AvInk.State(t.DeltaState);
            AvRowChrome.Flat(t.Frame);
            t.Title.color = AvInk.Dim;
            t.Value.color = t.State == AvState.Inert ? AvInk.Dim : AvInk.Ink;
            t.Delta.color = deltaColor;
            t.Spark.SetData(t.Samples, stateColor, stateColor, AvInk.Hairline.WithAlpha(0.28f));
        }
    }

    internal sealed class EconomyNerdLedger : AvPart
    {
        private const float HeaderH = 30f, RowH = 26f, PresetH = 28f, SecGap = 10f, ColumnsH = 22f, PadX = 6f, SignSize = 18f;
        private const int MaxSectorRows = 16;

        private sealed class ResourceRow
        {
            public RectTransform Rect;
            public Image Swatch, Rule;
            public TMP_Text Name, SupDem, Eff;
            public AvGaugeGraphic Bar;
            public WarResource Kind;
            public float Ratio;
            public bool Bottleneck;
        }

        private sealed class SectorOutRow
        {
            public RectTransform Rect;
            public AvFrame Frame;
            public Image Rule;
            public TMP_Text Name, Bonus, Yield, FacSup;
            public int SectorId;
            public float CenterX, CenterZ;
            public bool Caution;
        }

        private readonly AvScrollView scroll;
        private readonly TMP_Text[] sectionTitles = new TMP_Text[3];
        private readonly TMP_Text[] sectionIcons = new TMP_Text[3];
        private readonly Image[] sectionRules = new Image[3];
        private readonly AvControl[] presetButtons = new AvControl[4];
        private readonly TMP_Text prodSummary;
        private readonly TMP_Text[] resHeaders = new TMP_Text[4];
        private readonly Image resHeadRule;
        private readonly ResourceRow[] resourceRows = new ResourceRow[4];
        private readonly TMP_Text[] secHeaders = new TMP_Text[4];
        private readonly Image secHeadRule;
        private readonly SectorOutRow[] sectorRows = new SectorOutRow[MaxSectorRows];
        private readonly TMP_Text sectorEmpty;
        private int sectorCount;
        private bool presetsShown;

        public EconomyNerdLedger(RectTransform parent, Action<WarEconomyPreset> onPreset = null)
        {
            Rect = AvLay.Child(parent, "EconomyLedger");
            Grow = 1f;
            scroll = new AvScrollView(Rect, true);

            RectTransform c = scroll.Content;
            c.anchorMin = c.anchorMax = c.pivot = new Vector2(0f, 1f);

            MakeSectionHeader(c, 0, AvIcon.BuildingFactory, MfdStrings.StrPanel.FactoryPriority);
            prodSummary = AvText.Make(c, "ProdSum", AvTextRole.DataSmall, "--", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(prodSummary, false);

            WarEconomyPreset[] presets = { WarEconomyPreset.Balanced, WarEconomyPreset.ArmorSurge, WarEconomyPreset.AirBlitz, WarEconomyPreset.Defense };
            string[] presetLabels = { "BALANCED", "ARMOR", "AIR BLITZ", "DEFENSE" };
            for (int i = 0; i < 4; i++)
            {
                WarEconomyPreset p = presets[i];
                presetButtons[i] = AvControl.Make(c, new AvControl.Spec(presetLabels[i], () => onPreset?.Invoke(p), AvButtonStyle.Default));
                presetButtons[i].SingleLine();
                presetButtons[i].SetLabelRole(AvTextRole.Micro);
            }

            MakeSectionHeader(c, 1, AvIcon.Database, MfdStrings.CommandOverlay.StrategicResources);
            string[] cols = { MfdStrings.CommandOverlay.ColResource, MfdStrings.CommandOverlay.ColSupDem, MfdStrings.CommandOverlay.ColFlow, MfdStrings.CommandOverlay.ColEff };
            for (int i = 0; i < 4; i++)
            {
                resHeaders[i] = AvText.Make(c, "RH" + i.ToString(CultureInfo.InvariantCulture), AvTextRole.Label, cols[i],
                    i == 0 || i == 2 ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.MidlineRight);
                AvText.Fit(resHeaders[i], false);
            }
            resHeadRule = AvLay.Solid(c, "ResHeadRule", Color.clear);

            for (int i = 0; i < 4; i++)
            {
                WarResource kind = (WarResource)i;
                var rr = new ResourceRow { Kind = kind, Rect = AvLay.Child(c, "ResRow_" + kind) };
                rr.Swatch = AvLay.Solid(rr.Rect, "Swatch", Color.white);
                rr.Name = AvText.Make(rr.Rect, "Name", AvTextRole.Prose, WarResources.Label(kind), TextAlignmentOptions.MidlineLeft);
                rr.SupDem = AvText.Make(rr.Rect, "SupDem", AvTextRole.DataStrong, "--", TextAlignmentOptions.MidlineRight);
                rr.Eff = AvText.Make(rr.Rect, "Eff", AvTextRole.DataStrong, "--", TextAlignmentOptions.MidlineRight);
                AvText.Fit(rr.Name, false);
                AvText.Fit(rr.SupDem, false);
                AvText.Fit(rr.Eff, false);
                var barGo = new GameObject("Bar", typeof(RectTransform), typeof(CanvasRenderer));
                barGo.transform.SetParent(rr.Rect, false);
                rr.Bar = barGo.AddComponent<AvGaugeGraphic>();
                rr.Bar.Shape = AvGaugeShape.Bar;
                rr.Bar.raycastTarget = false;
                rr.Rule = AvLay.Solid(rr.Rect, "Rule", Color.clear);
                resourceRows[i] = rr;
            }

            MakeSectionHeader(c, 2, AvIcon.Territory, "SECTOR OUTPUT");
            string[] sCols = { "SECTOR", "BONUS", "F/M/C/N", "FAC | SUP" };
            for (int i = 0; i < 4; i++)
            {
                secHeaders[i] = AvText.Make(c, "SH" + i.ToString(CultureInfo.InvariantCulture), AvTextRole.Label, sCols[i],
                    i < 2 ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.MidlineRight);
                AvText.Fit(secHeaders[i], false);
            }
            secHeadRule = AvLay.Solid(c, "SecHeadRule", Color.clear);
            sectorEmpty = AvText.Make(c, "SecEmpty", AvTextRole.ProseSmall, MfdStrings.StrPanel.NoOwnedSectors, TextAlignmentOptions.MidlineLeft);
            AvText.Fit(sectorEmpty, false);

            for (int i = 0; i < MaxSectorRows; i++)
            {
                var sr = new SectorOutRow { Rect = AvLay.Child(c, "SecRow_" + i.ToString(CultureInfo.InvariantCulture)) };
                sr.Frame = AvFrame.Add(sr.Rect, "Frame", default);
                sr.Frame.Radius = 0f; sr.Frame.Stroke = 0f; sr.Frame.Bracket = 0f;
                AvLay.Fill(sr.Frame.rectTransform);
                sr.Name = AvText.Make(sr.Rect, "Name", AvTextRole.ProseSmall, string.Empty, TextAlignmentOptions.MidlineLeft);
                sr.Bonus = AvText.Make(sr.Rect, "Bonus", AvTextRole.Micro, string.Empty, TextAlignmentOptions.MidlineLeft);
                sr.Yield = AvText.Make(sr.Rect, "Yield", AvTextRole.DataSmall, string.Empty, TextAlignmentOptions.MidlineRight);
                sr.FacSup = AvText.Make(sr.Rect, "FacSup", AvTextRole.DataSmall, string.Empty, TextAlignmentOptions.MidlineRight);
                AvText.Fit(sr.Name, false); AvText.Fit(sr.Bonus, false);
                AvText.Fit(sr.Yield, false); AvText.Fit(sr.FacSup, false);
                sr.Name.overflowMode = TextOverflowModes.Ellipsis;
                sr.Bonus.overflowMode = TextOverflowModes.Ellipsis;
                sr.Rule = AvLay.Solid(sr.Rect, "Rule", Color.clear);
                AvHit hit = AvHit.On(sr.Frame);
                hit.Click = e =>
                {
                    if (e.button == UnityEngine.EventSystems.PointerEventData.InputButton.Left && sr.SectorId > 0)
                    {
                        CommandOverlayState.SetSelectedSector(sr.SectorId);
                        CommandOverlayState.MapProjection.Focus(sr.CenterX, sr.CenterZ);
                        AvUiSound.Play(AvUiCue.Press);
                    }
                };
                sr.Rect.gameObject.SetActive(false);
                sectorRows[i] = sr;
            }

            Restyle();
        }

        private void MakeSectionHeader(RectTransform parent, int idx, AvIcon glyph, string title)
        {
            sectionIcons[idx] = AvIcons.Make(parent, glyph, SignSize, Color.white);
            sectionTitles[idx] = AvText.Make(parent, "SecTitle" + idx.ToString(CultureInfo.InvariantCulture), AvTextRole.Head, title, TextAlignmentOptions.MidlineLeft);
            AvText.Fit(sectionTitles[idx], false);
            sectionRules[idx] = AvLay.Solid(parent, "SecRule" + idx.ToString(CultureInfo.InvariantCulture), Color.clear);
        }

        public void Bind(
            in WarEconomyTelemetryView econ,
            in WarCategoryProductionView catProd,
            System.Collections.Generic.IReadOnlyList<WarSectorView> sectors,
            byte side,
            bool hasWar,
            bool canSetPreset)
        {
            bool presetsChanged = presetsShown != canSetPreset;
            presetsShown = canSetPreset;
            for (int i = 0; i < 4; i++) AvLay.Show(presetButtons[i], canSetPreset);

            if (!hasWar)
            {
                AvText.Set(prodSummary, "War economy offline.");
                for (int i = 0; i < 4; i++)
                {
                    ResourceRow rr = resourceRows[i];
                    AvText.Set(rr.SupDem, "--");
                    AvText.Set(rr.Eff, "--");
                    rr.Ratio = 0f;
                    rr.Bottleneck = false;
                    rr.Bar.Value = 0f;
                    AvTip.Set(rr.Rect, MfdStrings.CommandOverlay.WarSpineInactive);
                }
                sectorCount = 0;
                for (int i = 0; i < MaxSectorRows; i++) AvLay.Show(sectorRows[i].Rect, false);
                AvLay.Show(sectorEmpty, true);
                Restyle();
                if (presetsChanged) Changed();
                return;
            }

            string facText = econ.IntactFactories.ToString(CultureInfo.InvariantCulture) + "/" + econ.TotalFactories.ToString(CultureInfo.InvariantCulture) + " FAC UP" +
                " | EFF " + Mathf.RoundToInt(econ.IndustrialEfficiencyPct).ToString(CultureInfo.InvariantCulture) + "%" +
                " | MP " + AvNum.Compact(econ.ManpowerReserve) + " (+" + Mathf.RoundToInt(econ.ManpowerReplenishPerMin).ToString(CultureInfo.InvariantCulture) + "/m)";
            AvText.Set(prodSummary, facText);

            for (int i = 0; i < 4; i++)
            {
                ResourceRow rr = resourceRows[i];
                WarResourceBalanceView bal = FindResource(econ.Resources, rr.Kind);
                int sup = bal.TotalSupply;
                int dem = bal.Demand;
                float effPct = bal.Efficiency > 1.5f ? bal.Efficiency : bal.Efficiency * 100f;
                if (dem == 0 && sup > 0 && effPct <= 0f) effPct = 100f;
                rr.Ratio = Mathf.Clamp01(effPct / 100f);
                rr.Bottleneck = dem > sup && dem > 0;
                AvText.Set(rr.SupDem, sup.ToString(CultureInfo.InvariantCulture) + " / " + dem.ToString(CultureInfo.InvariantCulture));
                AvText.Set(rr.Eff, Mathf.RoundToInt(effPct).ToString(CultureInfo.InvariantCulture) + "%");
                rr.Bar.Value = rr.Ratio;
                string label = WarResources.Label(rr.Kind);
                AvTip.Set(rr.Rect, MfdStrings.CommandOverlay.ResourceTip(label, bal.BaseSupply, bal.SyntheticBonus, sup, dem, effPct));
            }

            int nextSec = 0;
            if (sectors != null)
            {
                for (int i = 0; i < sectors.Count && nextSec < MaxSectorRows; i++)
                {
                    WarSectorView s = sectors[i];
                    if (s.Owner != side) continue;
                    SectorOutRow sr = sectorRows[nextSec++];
                    sr.SectorId = s.Id;
                    sr.CenterX = s.CenterX;
                    sr.CenterZ = s.CenterZ;
                    sr.Caution = s.UnderInterdiction || s.PlantStandingMask < s.PlantMask || s.Supply01 <= 0.15f;
                    string sName = s.Name.ToUpperInvariant();
                    if (sName.Length > 18)
                    {
                        int sp = sName.LastIndexOf(' ', 18);
                        sName = (sp >= 4 ? sName.Substring(0, sp) : sName.Substring(0, 18)).TrimEnd();
                    }
                    AvText.Set(sr.Name, sName);

                    string bTag = string.IsNullOrEmpty(s.BonusTag) ? "--" : s.BonusTag;
                    int bSpace = bTag.IndexOf(' ');
                    if (bSpace > 0) bTag = bTag.Substring(0, bSpace);
                    AvText.Set(sr.Bonus, bTag);

                    AvText.Set(sr.Yield,
                        s.Fuel.ToString(CultureInfo.InvariantCulture) + "/" +
                        s.Munitions.ToString(CultureInfo.InvariantCulture) + "/" +
                        s.Components.ToString(CultureInfo.InvariantCulture) + "/" +
                        s.Nuclear.ToString(CultureInfo.InvariantCulture));

                    int supPct = Mathf.RoundToInt(Mathf.Clamp01(s.Supply01) * 100f);
                    string facSup = s.FactoryIntact.ToString(CultureInfo.InvariantCulture) + "F | " +
                        (s.UnderInterdiction ? "CUT" : supPct.ToString(CultureInfo.InvariantCulture) + "%");
                    AvText.Set(sr.FacSup, facSup);
                    AvLay.Show(sr.Rect, true);
                }
            }
            for (int i = nextSec; i < MaxSectorRows; i++) AvLay.Show(sectorRows[i].Rect, false);
            AvLay.Show(sectorEmpty, nextSec == 0);
            bool countChanged = nextSec != sectorCount;
            sectorCount = nextSec;
            Restyle();
            if (countChanged || presetsChanged) Changed();
        }

        private static WarResourceBalanceView FindResource(WarResourceBalanceView[] arr, WarResource kind)
        {
            if (arr != null)
            {
                for (int i = 0; i < arr.Length; i++)
                    if (arr[i].Resource == kind) return arr[i];
            }
            return new WarResourceBalanceView { Resource = kind, Efficiency = 100f };
        }

        private float ContentHeight()
        {
            float presetBlock = presetsShown ? PresetH + 6f : 0f;
            float secBody = sectorCount == 0 ? RowH : sectorCount * RowH;
            return 2f + 3f * (HeaderH + 2f) + RowH + presetBlock + 2f * SecGap + 2f * ColumnsH + 4f * RowH + secBody + 8f;
        }

        public override float Measure(float width) => 220f;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            scroll.Place(s.W, s.H);
            float contentH = ContentHeight();
            bool hasBar = contentH > s.H + 1f;
            float cw = Mathf.Max(80f, s.W - (hasBar ? 14f : 0f));
            scroll.Content.sizeDelta = new Vector2(s.W, contentH);

            float y = 2f;
            y = PlaceSection(0, cw, y);
            AvLay.Place(prodSummary.rectTransform, PadX, y, Mathf.Max(40f, cw - 2f * PadX), RowH);
            y += RowH;
            if (presetsShown)
            {
                float pw = AvFlowMath.ColumnWidth(cw - 2f * PadX, 4, 4f);
                for (int i = 0; i < 4; i++)
                    AvLay.Place(presetButtons[i].Rect, PadX + i * (pw + 4f), y + 2f, pw, PresetH - 4f);
                y += PresetH + 6f;
            }
            y += SecGap;

            y = PlaceSection(1, cw, y);
            float wSup = 68f, wEff = 44f, wBar = Mathf.Clamp(cw * 0.24f, 64f, 110f), gap = 8f;
            float wName = Mathf.Max(60f, cw - 2f * PadX - wSup - wBar - wEff - 3f * gap);
            float x0 = PadX, x1 = x0 + wName + gap, x2 = x1 + wSup + gap, x3 = x2 + wBar + gap;
            AvLay.Place(resHeaders[0].rectTransform, x0, y, wName, ColumnsH);
            AvLay.Place(resHeaders[1].rectTransform, x1, y, wSup, ColumnsH);
            AvLay.Place(resHeaders[2].rectTransform, x2, y, wBar, ColumnsH);
            AvLay.Place(resHeaders[3].rectTransform, x3, y, wEff, ColumnsH);
            AvLay.Place(resHeadRule.rectTransform, 0f, y + ColumnsH - 1f, cw, 1f);
            y += ColumnsH;

            for (int i = 0; i < 4; i++)
            {
                ResourceRow rr = resourceRows[i];
                AvLay.Place(rr.Rect, 0f, y, cw, RowH);
                AvLay.Place(rr.Swatch.rectTransform, x0, (RowH - 16f) * 0.5f, 4f, 16f);
                AvLay.Place(rr.Name.rectTransform, x0 + 9f, 0f, Mathf.Max(20f, wName - 9f), RowH);
                AvLay.Place(rr.SupDem.rectTransform, x1, 0f, wSup, RowH);
                AvLay.Place((RectTransform)rr.Bar.transform, x2, (RowH - 6f) * 0.5f, wBar, 6f);
                AvLay.Place(rr.Eff.rectTransform, x3, 0f, wEff, RowH);
                AvLay.Place(rr.Rule.rectTransform, PadX, RowH - 1f, Mathf.Max(0f, cw - 2f * PadX), 1f);
                y += RowH;
            }
            y += SecGap;

            y = PlaceSection(2, cw, y);
            float wBonus = 48f, wYield = 74f, wFac = 74f, sg = 4f;
            float wSec = Mathf.Max(60f, cw - 2f * PadX - wBonus - wYield - wFac - 3f * sg);
            float sx0 = PadX, sx1 = sx0 + wSec + sg, sx2 = sx1 + wBonus + sg, sx3 = sx2 + wYield + sg;
            AvLay.Place(secHeaders[0].rectTransform, sx0, y, wSec, ColumnsH);
            AvLay.Place(secHeaders[1].rectTransform, sx1, y, wBonus, ColumnsH);
            AvLay.Place(secHeaders[2].rectTransform, sx2, y, wYield, ColumnsH);
            AvLay.Place(secHeaders[3].rectTransform, sx3, y, wFac, ColumnsH);
            AvLay.Place(secHeadRule.rectTransform, 0f, y + ColumnsH - 1f, cw, 1f);
            y += ColumnsH;

            if (sectorCount == 0)
            {
                AvLay.Place(sectorEmpty.rectTransform, PadX, y, cw - 2f * PadX, RowH);
            }
            else
            {
                for (int i = 0; i < sectorCount; i++)
                {
                    SectorOutRow sr = sectorRows[i];
                    AvLay.Place(sr.Rect, 0f, y, cw, RowH);
                    AvLay.Place(sr.Name.rectTransform, sx0, 0f, wSec, RowH);
                    AvLay.Place(sr.Bonus.rectTransform, sx1, 0f, wBonus, RowH);
                    AvLay.Place(sr.Yield.rectTransform, sx2, 0f, wYield, RowH);
                    AvLay.Place(sr.FacSup.rectTransform, sx3, 0f, wFac, RowH);
                    AvLay.Place(sr.Rule.rectTransform, PadX, RowH - 1f, Mathf.Max(0f, cw - 2f * PadX), 1f);
                    y += RowH;
                }
            }
        }

        private float PlaceSection(int idx, float cw, float y)
        {
            AvLay.Place(sectionIcons[idx].rectTransform, PadX, y + 5f, SignSize, SignSize);
            AvLay.Place(sectionTitles[idx].rectTransform, PadX + 26f, y, Mathf.Max(40f, cw - PadX - 30f), HeaderH - 2f);
            AvLay.Place(sectionRules[idx].rectTransform, PadX, y + HeaderH - 1f, Mathf.Max(0f, cw - 2f * PadX), 1f);
            return y + HeaderH + 2f;
        }

        public override void Restyle()
        {
            scroll.Restyle();
            Color rule = AvInk.Hairline.WithAlpha(0.35f);
            for (int i = 0; i < 3; i++)
            {
                sectionIcons[i].color = AvInk.Select;
                sectionTitles[i].color = AvInk.Ink;
                sectionRules[i].color = AvInk.Hairline.WithAlpha(0.55f);
            }
            prodSummary.color = AvInk.Ink;
            for (int i = 0; i < 4; i++)
            {
                presetButtons[i].Restyle();
                resHeaders[i].color = AvInk.Dim;
                secHeaders[i].color = AvInk.Dim;
            }
            resHeadRule.color = AvInk.Hairline.WithAlpha(0.55f);
            secHeadRule.color = AvInk.Hairline.WithAlpha(0.55f);
            sectorEmpty.color = AvInk.Dim;
            for (int i = 0; i < 4; i++)
            {
                ResourceRow rr = resourceRows[i];
                Color tint = WarResourceMarkers.Tint(rr.Kind);
                rr.Swatch.color = tint;
                rr.Name.color = AvInk.Ink;
                rr.SupDem.color = rr.Bottleneck ? AvInk.State(AvState.Caution) : AvInk.Ink;
                rr.Eff.color = rr.Bottleneck ? AvInk.State(AvState.Caution) : AvInk.Ink;
                rr.Bar.Track = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
                rr.Bar.FillColor = rr.Bar.FillEnd = rr.Bottleneck ? AvInk.State(AvState.Caution) : tint;
                rr.Bar.SetVerticesDirty();
                rr.Rule.color = rule;
            }
            for (int i = 0; i < MaxSectorRows; i++)
            {
                SectorOutRow sr = sectorRows[i];
                AvRowChrome.Flat(sr.Frame);
                sr.Name.color = AvInk.Ink;
                sr.Bonus.color = AvInk.Friendly;
                sr.Yield.color = AvInk.Dim;
                sr.FacSup.color = sr.Caution ? AvInk.State(AvState.Caution) : AvInk.Ink;
                sr.Rule.color = rule;
            }
        }
    }

    internal sealed class EconomyBottomActionBar : AvPart
    {
        private const float BarH = 44f;

        private readonly AvFrame frame;
        private readonly Image topRule;
        private readonly TMP_Text allocTitle, allocValue, cooldownNote;
        private readonly AvControl donate25, donateAll;
        private readonly AvNote statusNote;
        private bool controlsShown = true;

        public EconomyBottomActionBar(RectTransform parent, Action<int> onDonateShare)
        {
            Rect = AvLay.Child(parent, "EconomyBottomBar");
            frame = AvFrame.Add(Rect, "Back", default);
            frame.Radius = 0f;
            frame.Stroke = 0f;
            frame.Bracket = 0f;
            AvLay.Fill(frame.rectTransform);
            topRule = AvLay.Solid(Rect, "TopRule", Color.clear);

            allocTitle = AvText.Make(Rect, "AllocTitle", AvTextRole.Label, MfdStrings.CommandOverlay.Donate, TextAlignmentOptions.MidlineLeft);
            allocValue = AvText.Make(Rect, "Alloc", AvTextRole.DataSmall, "$0", TextAlignmentOptions.MidlineLeft);
            cooldownNote = AvText.Make(Rect, "Cooldown", AvTextRole.ProseSmall, "", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(allocTitle, false);
            AvText.Fit(allocValue, false);
            AvText.Fit(cooldownNote, false);
            AvTip.Set(allocValue.rectTransform, MfdStrings.CommandOverlay.DonateAllocTip);

            donate25 = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.CommandOverlay.Donate25, () => onDonateShare?.Invoke(25), AvButtonStyle.Default));
            donateAll = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.CommandOverlay.DonateAll, () => onDonateShare?.Invoke(100), AvButtonStyle.Default));
            donate25.SingleLine();
            donateAll.SingleLine();
            AvTip.Set(donate25.Rect, MfdStrings.CommandOverlay.Donate25Tip);
            AvTip.Set(donateAll.Rect, MfdStrings.CommandOverlay.DonateAllTip);

            statusNote = new AvNote(Rect, AvTextRole.ProseSmall) { MinHeight = 22f };
            statusNote.SetShown(false);
            Restyle();
        }

        public void Bind(bool ownFaction, bool hasDonor, float allocation, int cooldownSec)
        {
            if (!ownFaction || !hasDonor)
            {
                SetControlsShown(false);
                statusNote.SetShown(true);
                statusNote.Set(!ownFaction
                    ? MfdStrings.CommandOverlay.DonationsLocked
                    : MfdStrings.CommandOverlay.JoinFactionToDonate, AvState.Inert);
                return;
            }

            SetControlsShown(true);
            statusNote.SetShown(false);

            float safeAlloc = float.IsFinite(allocation) && allocation > 0f ? allocation : 0f;
            AvText.Set(allocValue, UnitConverter.ValueReading(safeAlloc));

            bool hasFunds = safeAlloc > 0f;
            bool pending = cooldownSec < 0;
            bool cooling = cooldownSec > 0;
            bool canDonate = hasFunds && !pending && !cooling;

            donate25.Interactable = canDonate;
            donateAll.Interactable = canDonate;

            string hint = !hasFunds ? MfdStrings.CommandOverlay.NoAllocation
                : pending ? MfdStrings.CommandOverlay.CheckingCooldown
                : cooling ? MfdStrings.CommandOverlay.NextDonationIn(cooldownSec)
                : MfdStrings.CommandOverlay.ToFactionTreasury;
            AvText.Set(cooldownNote, hint);

            string tip25 = canDonate ? MfdStrings.CommandOverlay.Donate25Tip
                : !hasFunds ? MfdStrings.CommandOverlay.NoAllocToDonate
                : cooling ? MfdStrings.CommandOverlay.DonationCooldownTip(cooldownSec)
                : MfdStrings.CommandOverlay.CheckingCooldownTip;
            string tipAll = canDonate ? MfdStrings.CommandOverlay.DonateAllTip : tip25;
            AvTip.Set(donate25.Rect, tip25);
            AvTip.Set(donateAll.Rect, tipAll);
        }

        private void SetControlsShown(bool show)
        {
            if (controlsShown == show) return;
            controlsShown = show;
            AvLay.Show(allocTitle, show);
            AvLay.Show(allocValue, show);
            AvLay.Show(cooldownNote, show);
            AvLay.Show(donate25, show);
            AvLay.Show(donateAll, show);
        }

        public override float Measure(float width) => BarH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            AvLay.Place(topRule.rectTransform, 0f, 0f, s.W, 1f);
            if (!controlsShown)
            {
                statusNote.Place(new AvSlot(8f, 9f, Mathf.Max(20f, s.W - 16f), s.H - 14f));
                return;
            }

            float y = 6f, h = s.H - 10f, gap = 6f;
            float d25W = 58f, dAllW = 58f;
            float allX = s.W - 8f - dAllW;
            float d25X = allX - gap - d25W;

            AvLay.Place(donate25.Rect, d25X, y, d25W, h);
            AvLay.Place(donateAll.Rect, allX, y, dAllW, h);

            float titleW = 54f;
            float allocW = Mathf.Clamp(AvText.Width(allocValue) + 8f, 44f, 84f);
            AvLay.Place(allocTitle.rectTransform, 8f, y, titleW, h);
            AvLay.Place(allocValue.rectTransform, 8f + titleW + 4f, y, allocW, h);

            float noteX = 8f + titleW + 4f + allocW + 8f;
            float noteW = Mathf.Max(0f, d25X - noteX - 8f);
            AvLay.Show(cooldownNote, noteW >= 36f);
            if (noteW >= 36f)
                AvLay.Place(cooldownNote.rectTransform, noteX, y, noteW, h);
        }

        public override void Restyle()
        {
            frame.Paint(Color.clear, Color.clear);
            topRule.color = AvInk.Hairline.WithAlpha(0.55f);
            allocTitle.color = AvInk.Dim;
            allocValue.color = AvInk.Ink;
            cooldownNote.color = AvInk.Muted;
            donate25.Restyle();
            donateAll.Restyle();
            statusNote.Restyle();
        }
    }
}
