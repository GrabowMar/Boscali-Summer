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
        private const float TileH = 72f, Gap = 6f, PadX = 10f, PadY = 7f;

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
                t.Delta = AvText.Make(Rect, "Delta" + i, AvTextRole.DataSmall, "—", TextAlignmentOptions.MidlineRight);
                t.Value = AvText.Make(Rect, "Value" + i, AvTextRole.Display, "—", TextAlignmentOptions.MidlineLeft);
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
                SetTile(0, "—", MfdStrings.CommandOverlay.Offline, AvState.Inert, AvState.Inert, null, MfdStrings.CommandOverlay.WarSpineInactive);
                SetTile(1, hq != null ? UnitConverter.ValueReading(funds) : "—", MfdStrings.CommandOverlay.Treasury, hq != null && funds < 0f ? AvState.Caution : AvState.Ready, AvState.Inert, null,
                    hq != null ? MfdStrings.CommandOverlay.FactionTreasuryTip(UnitConverter.ValueReading(funds)) : MfdStrings.CommandOverlay.NoFactionData);
                SetTile(2, "—", MfdStrings.CommandOverlay.Offline, AvState.Inert, AvState.Inert, null, MfdStrings.CommandOverlay.WarSpineInactive);
                SetTile(3, "—", MfdStrings.CommandOverlay.Offline, AvState.Inert, AvState.Inert, null, MfdStrings.CommandOverlay.WarSpineInactive);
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
                AvLay.Place(t.Title.rectTransform, ix, y + PadY, Mathf.Max(20f, iw - deltaW - 4f), 16f);
                AvLay.Place(t.Delta.rectTransform, ix + iw - deltaW, y + PadY, deltaW, 16f);
                float valW = Mathf.Min(iw * 0.56f, 118f);
                AvLay.Place(t.Value.rectTransform, ix, y + PadY + 21f, valW, 34f);
                float sparkX = ix + valW + 8f;
                float sparkW = Mathf.Max(24f, ix + iw - sparkX);
                AvLay.Place((RectTransform)t.Spark.transform, sparkX, y + PadY + 24f, sparkW, TileH - PadY - 31f);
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
            t.Frame.Paint(AvInk.Surface, AvInk.Hairline.WithAlpha(0.45f));
            t.Frame.SetLeftBar(2f, stateColor.WithAlpha(t.State == AvState.Inert ? 0.35f : 0.85f));
            t.Title.color = AvInk.Dim;
            t.Value.color = t.State == AvState.Inert ? AvInk.Dim : AvInk.Ink;
            t.Delta.color = deltaColor;
            t.Spark.SetData(t.Samples, stateColor, stateColor, AvInk.Hairline.WithAlpha(0.28f));
        }
    }

    internal sealed class EconomyNerdLedger : AvPart
    {
        private const float HeaderH = 22f, RowH = 22f, SecGap = 10f, PadX = 6f;

        private sealed class KvRow
        {
            public TMP_Text Key, Value;
            public Image Rule;
            public AvState State = AvState.Inert;
        }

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

        private readonly AvScrollView scroll;
        private readonly TMP_Text[] sectionTitles = new TMP_Text[3];
        private readonly TMP_Text[] sectionIcons = new TMP_Text[3];
        private readonly Image[] sectionRules = new Image[3];
        private readonly KvRow[] industryRows = new KvRow[6];
        private readonly KvRow[] manpowerRows = new KvRow[5];
        private readonly TMP_Text[] resHeaders = new TMP_Text[4];
        private readonly Image resHeadRule;
        private readonly ResourceRow[] resourceRows = new ResourceRow[4];

        public EconomyNerdLedger(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "EconomyLedger");
            Grow = 1f;
            scroll = new AvScrollView(Rect, true);

            RectTransform c = scroll.Content;
            c.anchorMin = c.anchorMax = c.pivot = new Vector2(0f, 1f);

            MakeSectionHeader(c, 0, AvIcon.BuildingFactory, MfdStrings.CommandOverlay.IndustrialBase);
            string[] indLabels =
            {
                MfdStrings.CommandOverlay.IndIntact,
                MfdStrings.CommandOverlay.IndDamaged,
                MfdStrings.CommandOverlay.IndSynthetic,
                MfdStrings.CommandOverlay.IndTotalCap,
                MfdStrings.CommandOverlay.IndEfficiency,
                MfdStrings.CommandOverlay.IndReinvestment,
            };
            for (int i = 0; i < industryRows.Length; i++) industryRows[i] = MakeKv(c, indLabels[i]);

            MakeSectionHeader(c, 1, AvIcon.UsersGroup, MfdStrings.CommandOverlay.ManpowerLedger);
            string[] mpLabels =
            {
                MfdStrings.CommandOverlay.MpMobilized,
                MfdStrings.CommandOverlay.MpFielded,
                MfdStrings.CommandOverlay.MpReserve,
                MfdStrings.CommandOverlay.MpCasualties,
                MfdStrings.CommandOverlay.MpReplacement,
            };
            for (int i = 0; i < manpowerRows.Length; i++) manpowerRows[i] = MakeKv(c, mpLabels[i]);

            MakeSectionHeader(c, 2, AvIcon.Database, MfdStrings.CommandOverlay.StrategicResources);
            string[] cols = { MfdStrings.CommandOverlay.ColResource, MfdStrings.CommandOverlay.ColSupDem, MfdStrings.CommandOverlay.ColFlow, MfdStrings.CommandOverlay.ColEff };
            for (int i = 0; i < 4; i++)
            {
                resHeaders[i] = AvText.Make(c, "RH" + i, AvTextRole.Label, cols[i],
                    i == 0 || i == 2 ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.MidlineRight);
                AvText.Fit(resHeaders[i], false);
            }
            resHeadRule = AvLay.Solid(c, "ResHeadRule", Color.clear);

            for (int i = 0; i < 4; i++)
            {
                WarResource kind = (WarResource)i;
                var rr = new ResourceRow { Kind = kind, Rect = AvLay.Child(c, "ResRow_" + kind) };
                rr.Swatch = AvLay.Solid(rr.Rect, "Swatch", Color.white);
                rr.Name = AvText.Make(rr.Rect, "Name", AvTextRole.ProseSmall, WarResources.Label(kind), TextAlignmentOptions.MidlineLeft);
                rr.SupDem = AvText.Make(rr.Rect, "SupDem", AvTextRole.DataSmall, "—", TextAlignmentOptions.MidlineRight);
                rr.Eff = AvText.Make(rr.Rect, "Eff", AvTextRole.DataSmall, "—", TextAlignmentOptions.MidlineRight);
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

            Restyle();
        }

        private void MakeSectionHeader(RectTransform parent, int idx, AvIcon glyph, string title)
        {
            sectionIcons[idx] = AvIcons.Make(parent, glyph, 14f, Color.white);
            sectionTitles[idx] = AvText.Make(parent, "SecTitle" + idx, AvTextRole.Head, title, TextAlignmentOptions.MidlineLeft);
            AvText.Fit(sectionTitles[idx], false);
            sectionRules[idx] = AvLay.Solid(parent, "SecRule" + idx, Color.clear);
        }

        private static KvRow MakeKv(RectTransform parent, string label)
        {
            var r = new KvRow
            {
                Key = AvText.Make(parent, "K_" + label, AvTextRole.ProseSmall, label, TextAlignmentOptions.MidlineLeft),
                Value = AvText.Make(parent, "V_" + label, AvTextRole.DataSmall, "—", TextAlignmentOptions.MidlineRight),
                Rule = AvLay.Solid(parent, "R_" + label, Color.clear),
            };
            AvText.Fit(r.Key, false);
            AvText.Fit(r.Value, false);
            return r;
        }

        public void Bind(in WarEconomyTelemetryView econ, in WarCategoryProductionView catProd, bool hasWar)
        {
            if (!hasWar)
            {
                for (int i = 0; i < industryRows.Length; i++) SetKv(industryRows[i], "—", AvState.Inert);
                for (int i = 0; i < manpowerRows.Length; i++) SetKv(manpowerRows[i], "—", AvState.Inert);
                for (int i = 0; i < 4; i++)
                {
                    ResourceRow rr = resourceRows[i];
                    AvText.Set(rr.SupDem, "—");
                    AvText.Set(rr.Eff, "—");
                    rr.Ratio = 0f;
                    rr.Bottleneck = false;
                    rr.Bar.Value = 0f;
                    AvTip.Set(rr.Rect, MfdStrings.CommandOverlay.WarSpineInactive);
                }
                Restyle();
                return;
            }

            SetKv(industryRows[0], econ.IntactFactories.ToString(CultureInfo.InvariantCulture),
                econ.IntactFactories > 0 ? AvState.Ready : AvState.Caution);
            SetKv(industryRows[1], econ.DamagedFactories.ToString(CultureInfo.InvariantCulture),
                econ.DamagedFactories > 0 ? AvState.Caution : AvState.Inert);
            SetKv(industryRows[2], "+" + MfdStrings.CommandOverlay.FactoriesAmount(econ.SyntheticFactories.ToString("0.0", CultureInfo.InvariantCulture)),
                econ.SyntheticFactories > 0.05f ? AvState.Info : AvState.Inert);
            float totalCap = econ.IntactFactories + econ.SyntheticFactories;
            SetKv(industryRows[3], MfdStrings.CommandOverlay.FactoriesAmount(totalCap.ToString("0.0", CultureInfo.InvariantCulture)),
                totalCap > 0f ? AvState.Ready : AvState.Caution);
            SetKv(industryRows[4], Mathf.RoundToInt(econ.IndustrialEfficiencyPct).ToString(CultureInfo.InvariantCulture) + "%",
                econ.IndustrialEfficiencyPct >= 85f ? AvState.Ready : econ.IndustrialEfficiencyPct >= 55f ? AvState.Caution : AvState.Danger);
            float econGrowth = catProd.Enabled ? catProd.EconomyGrowthPerMin : econ.GdpGrowthPctPerMin;
            string reinvest = (econGrowth >= 0f ? "+" : "") + MfdStrings.CommandOverlay.FactoriesPerMin(econGrowth.ToString("0.00", CultureInfo.InvariantCulture)) +
                (catProd.ResourceBoostPct > 0.5f ? MfdStrings.CommandOverlay.ResourceBoostSuffix(catProd.ResourceBoostPct) : "");
            SetKv(industryRows[5], reinvest, econGrowth > 0.01f ? AvState.Ready : AvState.Info);

            SetKv(manpowerRows[0], AvNum.Thousands(econ.ManpowerTotal), AvState.Info);
            SetKv(manpowerRows[1], AvNum.Thousands(econ.ManpowerFielded), AvState.Info);
            SetKv(manpowerRows[2], AvNum.Thousands(econ.ManpowerReserve), econ.ManpowerReserve > 0 ? AvState.Ready : AvState.Caution);
            SetKv(manpowerRows[3], AvNum.Thousands(econ.ManpowerCasualties), econ.ManpowerCasualties > 0 ? AvState.Caution : AvState.Inert);
            SetKv(manpowerRows[4], "+" + econ.ManpowerReplenishPerMin.ToString("0.#", CultureInfo.InvariantCulture) + " / min",
                econ.ManpowerReplenishPerMin > 0f ? AvState.Ready : AvState.Inert);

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
            Restyle();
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

        private static void SetKv(KvRow r, string text, AvState state)
        {
            AvText.Set(r.Value, text);
            r.State = state;
        }

        private float TotalContentHeight()
        {
            float y = 2f;
            y += HeaderH + 2f + industryRows.Length * RowH + SecGap;
            y += HeaderH + 2f + manpowerRows.Length * RowH + SecGap;
            y += HeaderH + 2f + 18f + 4 * 26f + 6f;
            return y;
        }

        public override float Measure(float width) => 168f;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            scroll.Place(s.W, s.H);
            float contentH = TotalContentHeight();
            bool hasBar = contentH > s.H + 1f;
            float cw = Mathf.Max(80f, s.W - (hasBar ? 14f : 0f));
            scroll.Content.sizeDelta = new Vector2(s.W, contentH);

            float y = 2f;
            y = PlaceSection(0, cw, y);
            for (int i = 0; i < industryRows.Length; i++)
            {
                PlaceKv(industryRows[i], cw, y);
                y += RowH;
            }
            y += SecGap;

            y = PlaceSection(1, cw, y);
            for (int i = 0; i < manpowerRows.Length; i++)
            {
                PlaceKv(manpowerRows[i], cw, y);
                y += RowH;
            }
            y += SecGap;

            y = PlaceSection(2, cw, y);
            float wSup = 68f, wEff = 44f, wBar = Mathf.Clamp(cw * 0.24f, 64f, 110f), gap = 8f;
            float wName = Mathf.Max(60f, cw - 2f * PadX - wSup - wBar - wEff - 3f * gap);
            float x0 = PadX, x1 = x0 + wName + gap, x2 = x1 + wSup + gap, x3 = x2 + wBar + gap;
            AvLay.Place(resHeaders[0].rectTransform, x0, y, wName, 18f);
            AvLay.Place(resHeaders[1].rectTransform, x1, y, wSup, 18f);
            AvLay.Place(resHeaders[2].rectTransform, x2, y, wBar, 18f);
            AvLay.Place(resHeaders[3].rectTransform, x3, y, wEff, 18f);
            AvLay.Place(resHeadRule.rectTransform, 0f, y + 17f, cw, 1f);
            y += 18f;

            for (int i = 0; i < 4; i++)
            {
                ResourceRow rr = resourceRows[i];
                const float rh = 26f;
                AvLay.Place(rr.Rect, 0f, y, cw, rh);
                AvLay.Place(rr.Swatch.rectTransform, x0, (rh - 12f) * 0.5f, 4f, 12f);
                AvLay.Place(rr.Name.rectTransform, x0 + 9f, 0f, Mathf.Max(20f, wName - 9f), rh);
                AvLay.Place(rr.SupDem.rectTransform, x1, 0f, wSup, rh);
                AvLay.Place((RectTransform)rr.Bar.transform, x2, (rh - 6f) * 0.5f, wBar, 6f);
                AvLay.Place(rr.Eff.rectTransform, x3, 0f, wEff, rh);
                AvLay.Place(rr.Rule.rectTransform, PadX, rh - 1f, Mathf.Max(0f, cw - 2f * PadX), 1f);
                y += rh;
            }
        }

        private float PlaceSection(int idx, float cw, float y)
        {
            AvLay.Place(sectionIcons[idx].rectTransform, PadX, y + 4f, 14f, 14f);
            AvLay.Place(sectionTitles[idx].rectTransform, PadX + 20f, y, Mathf.Max(40f, cw - PadX - 24f), HeaderH);
            AvLay.Place(sectionRules[idx].rectTransform, PadX, y + HeaderH - 1f, Mathf.Max(0f, cw - 2f * PadX), 1f);
            return y + HeaderH + 2f;
        }

        private static void PlaceKv(KvRow r, float cw, float y)
        {
            float inner = Mathf.Max(40f, cw - 2f * PadX);
            float valW = Mathf.Min(inner * 0.52f, 190f);
            float keyW = Mathf.Max(40f, inner - valW - 8f);
            AvLay.Place(r.Key.rectTransform, PadX + 4f, y, keyW, RowH);
            AvLay.Place(r.Value.rectTransform, PadX + inner - valW, y, valW, RowH);
            AvLay.Place(r.Rule.rectTransform, PadX, y + RowH - 1f, inner, 1f);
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
            for (int i = 0; i < industryRows.Length; i++) RestyleKv(industryRows[i], rule);
            for (int i = 0; i < manpowerRows.Length; i++) RestyleKv(manpowerRows[i], rule);
            for (int i = 0; i < 4; i++) resHeaders[i].color = AvInk.Dim;
            resHeadRule.color = AvInk.Hairline.WithAlpha(0.55f);
            for (int i = 0; i < 4; i++)
            {
                ResourceRow rr = resourceRows[i];
                Color tint = WarResourceMarkers.Tint(rr.Kind);
                rr.Swatch.color = tint;
                rr.Name.color = AvInk.Ink;
                rr.SupDem.color = rr.Bottleneck ? AvInk.State(AvState.Caution) : AvInk.Ink;
                rr.Eff.color = rr.Bottleneck ? AvInk.State(AvState.Caution) : AvInk.State(AvState.Ready);
                rr.Bar.Track = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
                rr.Bar.FillColor = rr.Bar.FillEnd = rr.Bottleneck ? AvInk.State(AvState.Caution) : tint;
                rr.Bar.SetVerticesDirty();
                rr.Rule.color = rule;
            }
        }

        private static void RestyleKv(KvRow r, Color rule)
        {
            r.Key.color = AvInk.Dim;
            r.Value.color = r.State == AvState.Inert ? AvInk.Dim : AvInk.State(r.State);
            r.Rule.color = rule;
        }
    }

    internal sealed class EconomyBottomActionBar : AvPart
    {
        private const float BarH = 38f;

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

            statusNote = new AvNote(Rect, AvTextRole.ProseSmall) { MinHeight = 20f };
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
            frame.Paint(AvInk.Surface, Color.clear);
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
