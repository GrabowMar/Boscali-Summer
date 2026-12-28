using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;

namespace BoscaliSummer.Features.Command.Presentation;

// POLITICS page: the morale strip, every modifier in force (the live theater event among them), the three focus lanes
// and the inspector for the selected focus.
internal static class FactionPoliticsUi
{
    private static readonly string[] BandNames =
    {
        MfdStrings.Faction.MobilizedHomeFront,
        MfdStrings.Faction.SteadfastMandate,
        MfdStrings.Faction.WarWeary,
        MfdStrings.Faction.CabinetInCrisis,
    };

    // In the war spine's lane order: industry, air, ground.
    private static readonly string[] LaneNames = { MfdStrings.CommandOverlay.LaneIndustry, MfdStrings.CommandOverlay.LaneAir, MfdStrings.CommandOverlay.LaneGround };
    private static readonly AvIcon[] LaneIcons = { AvIcon.BuildingFactory, AvIcon.Plane, AvIcon.Tank };
    private const int LaneCount = 3, MaxTiers = 8;

    private static int BandOf(float morale) => morale >= 80f ? 0 : morale >= 50f ? 1 : morale >= 25f ? 2 : 3;

    private static AvFrame Panel(RectTransform parent, string name)
    {
        AvFrame f = AvFrame.Add(parent, name, default);
        f.Radius = 0f;
        f.Stroke = 1f;
        f.Bracket = 0f;
        AvLay.Fill(f.rectTransform);
        return f;
    }

    /// <summary>The nation's morale at a glance; what it does is listed on the board below.</summary>
    internal sealed class MoraleStrip : AvPart
    {
        private const float PadX = 10f, PadY = 7f, LineH = 16f, BarY = 27f, LabelW = 62f;

        private readonly AvFrame frame;
        private readonly Image seal;
        private readonly TMP_Text moraleLabel, moraleBand, moraleVal;
        private readonly AvGaugeGraphic moraleBar;
        private AvState moraleState = AvState.Inert;
        private AvSlot lastSlot;
        private bool placed;

        public MoraleStrip(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "MoraleStrip");
            frame = Panel(Rect, "Frame");
            seal = AvLay.Solid(Rect, "Seal", Color.white);
            seal.preserveAspect = true;
            seal.enabled = false;

            moraleLabel = AvText.Make(Rect, "MoraleLabel", AvTextRole.Micro, MfdStrings.CommandOverlay.Morale);
            moraleBand = AvText.Make(Rect, "MoraleBand", AvTextRole.Label);
            moraleVal = AvText.Make(Rect, "MoraleVal", AvTextRole.DataSmall, "—", TextAlignmentOptions.MidlineRight);
            AvText.Fit(moraleBand, false);
            AvText.Fit(moraleVal, false);

            var barGo = new GameObject("MoraleBar", typeof(RectTransform), typeof(CanvasRenderer));
            barGo.transform.SetParent(Rect, false);
            moraleBar = barGo.AddComponent<AvGaugeGraphic>();
            moraleBar.Shape = AvGaugeShape.Bar;
            moraleBar.raycastTarget = false;
            Restyle();
        }

        public void Bind(FactionHQ hq, bool moraleKnown, float morale)
        {
            Sprite logo = hq != null && hq.faction != null ? hq.faction.factionColorLogo : null;
            bool replace = seal.enabled != (logo != null);
            seal.sprite = logo;
            seal.enabled = logo != null;

            string band = moraleKnown ? BandNames[BandOf(morale)] : MfdStrings.Faction.ReportUnavailable;
            moraleState = !moraleKnown ? AvState.Inert : morale >= 50f ? AvState.Ready : morale >= 25f ? AvState.Caution : AvState.Danger;
            AvText.Set(moraleBand, band);
            AvText.Set(moraleVal, moraleKnown ? AvNum.Fixed(morale, 1) + " / 100" : "—");
            moraleBar.Value = moraleKnown ? Mathf.Clamp01(morale / 100f) : 0f;
            string tip = moraleKnown ? MfdStrings.CommandOverlay.MoraleTip : MfdStrings.CommandOverlay.MoraleUnavailableTip;
            AvTip.Set(moraleLabel.rectTransform, tip);
            AvTip.Set(moraleBar.rectTransform, tip);
            Restyle();
            if (replace && placed) Place(lastSlot);
        }

        public override float Measure(float width) => BarY + 5f + PadY;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            lastSlot = s;
            placed = true;
            float left = PadX;
            if (seal.enabled)
            {
                AvLay.Place(seal.rectTransform, PadX, PadY - 1f, 26f, 26f);
                left += 34f;
            }
            float iw = Mathf.Max(40f, s.W - left - PadX);
            const float valW = 80f;
            AvLay.Place(moraleLabel, left, PadY, LabelW, LineH);
            AvLay.Place(moraleBand, left + LabelW, PadY, Mathf.Max(20f, iw - LabelW - valW - 6f), LineH);
            AvLay.Place(moraleVal, s.W - PadX - valW, PadY, valW, LineH);
            AvLay.Place((RectTransform)moraleBar.transform, left, BarY, iw, 5f);
        }

        public override void Restyle()
        {
            Color ink = moraleState == AvState.Inert ? AvInk.Dim : AvInk.State(moraleState);
            frame.Paint(AvInk.Surface, AvInk.Hairline.WithAlpha(0.45f));
            frame.SetLeftBar(moraleState == AvState.Inert ? 0f : 3f, ink);
            moraleLabel.color = AvInk.Dim;
            moraleBand.color = ink;
            moraleVal.color = AvInk.Ink;
            moraleBar.Track = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
            moraleBar.FillColor = moraleBar.FillEnd = ink;
            moraleBar.SetVerticesDirty();
        }
    }

    /// <summary>Every modifier in force on the side, one row per source like HOI4's national spirits. The live theater
    /// event is one of the rows, with its countdown; hover a row for its full list.</summary>
    internal sealed class NationBoard : AvPart
    {
        private const float PadX = 10f, PadY = 6f, HeadH = 16f, RowH = 18f, IconW = 16f, NameW = 140f, TimeW = 40f, Gap = 6f;
        private const int MaxRows = 10;

        private sealed class Row
        {
            public RectTransform Rect;
            public TMP_Text Icon, Name, Terms, Time;
            public NationModifierKind Kind = (NationModifierKind)255;
        }

        private readonly AvFrame frame;
        private readonly TMP_Text head;
        private readonly Row[] rows = new Row[MaxRows];
        private readonly StringBuilder sb = new StringBuilder(256);
        private int count;

        public NationBoard(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "NationBoard");
            frame = Panel(Rect, "Frame");
            head = AvText.Make(Rect, "Head", AvTextRole.Micro, MfdStrings.CommandOverlay.InForce);
            AvTip.Set(head.rectTransform, MfdStrings.CommandOverlay.InForceTip);
            for (int i = 0; i < MaxRows; i++)
            {
                var r = new Row { Rect = AvLay.Child(Rect, "Row" + i) };
                r.Icon = AvIcons.Make(r.Rect, AvIcon.Star, 12f, Color.white);
                r.Name = AvText.Make(r.Rect, "Name", AvTextRole.Label);
                r.Terms = AvText.Make(r.Rect, "Terms", AvTextRole.DataSmall, "", TextAlignmentOptions.TopLeft, true);
                r.Time = AvText.Make(r.Rect, "Time", AvTextRole.DataSmall, "", TextAlignmentOptions.TopRight);
                r.Terms.richText = true;
                AvText.Fit(r.Name, false);
                AvLay.Show(r.Rect, false);
                rows[i] = r;
            }
            Restyle();
        }

        public void Bind(List<NationModifier> mods, List<NationModifierTerm> terms, float now)
        {
            int n = Mathf.Min(mods.Count, MaxRows);
            bool resize = n != count;
            for (int i = 0; i < MaxRows; i++)
            {
                Row r = rows[i];
                bool on = i < n;
                resize |= on != r.Rect.gameObject.activeSelf;
                AvLay.Show(r.Rect, on);
                if (!on) continue;
                NationModifier m = mods[i];
                if (r.Kind != m.Kind)
                {
                    r.Kind = m.Kind;
                    AvIcons.Set(r.Icon, KindIcon(m.Kind), 12f);
                    r.Icon.color = m.Kind == NationModifierKind.Event ? AvInk.State(AvState.Caution) : AvInk.Dim;
                }
                AvText.Set(r.Name, m.Source);
                resize |= AvText.Set(r.Terms, TermsText(terms, m, true));
                bool timed = m.Until > 0f && !float.IsInfinity(m.Until);
                AvText.Set(r.Time, timed ? AvNum.Clock(Mathf.Ceil(Mathf.Max(0f, m.Until - now))) : "");
                string full = TermsText(terms, m, false).Replace(", ", "\n");
                AvTip.Set(r.Rect, m.Detail.Length > 0 ? m.Source + "\n" + full + "\n\n" + m.Detail : m.Source + "\n" + full);
            }
            count = n;
            if (resize) Changed();
        }

        private string TermsText(List<NationModifierTerm> terms, in NationModifier m, bool rich)
        {
            sb.Clear();
            for (int k = 0; k < m.Count; k++)
            {
                NationModifierTerm t = terms[m.First + k];
                if (k > 0) sb.Append(", ");
                if (rich && t.Tone != 0)
                    sb.Append("<color=#").Append(ColorUtility.ToHtmlStringRGB(AvInk.State(t.Tone > 0 ? AvState.Ready : AvState.Danger)))
                        .Append('>').Append(t.Text).Append("</color>");
                else sb.Append(t.Text);
            }
            return sb.ToString();
        }

        private static AvIcon KindIcon(NationModifierKind kind) => kind switch
        {
            NationModifierKind.Trait => AvIcon.Flag,
            NationModifierKind.Focus => AvIcon.Star,
            NationModifierKind.Doctrine => AvIcon.Swords,
            NationModifierKind.General => AvIcon.Crown,
            NationModifierKind.Event => AvIcon.Broadcast,
            NationModifierKind.Morale => AvIcon.Heart,
            NationModifierKind.Local => AvIcon.Map2,
            _ => AvIcon.Bolt,
        };

        private static float TermsWidth(float width) => Mathf.Max(40f, width - 2f * PadX - IconW - NameW - TimeW - 3f * Gap);
        private static float RowHeight(Row r, float width) => Mathf.Max(RowH, AvText.Height(r.Terms, TermsWidth(width)) + 2f);

        public override float Measure(float width)
        {
            float h = PadY + HeadH;
            for (int i = 0; i < count; i++) h += RowHeight(rows[i], width);
            return h + PadY;
        }

        public override void Place(AvSlot s)
        {
            base.Place(s);
            AvLay.Place(head, PadX, PadY, s.W - 2f * PadX, HeadH);
            float y = PadY + HeadH, tw = TermsWidth(s.W);
            float nameX = PadX + IconW + Gap, termsX = nameX + NameW + Gap;
            for (int i = 0; i < count; i++)
            {
                Row r = rows[i];
                float h = RowHeight(r, s.W);
                AvLay.Place(r.Rect, 0f, y, s.W, h);
                AvLay.Place(r.Icon, PadX, 1f, IconW, RowH - 2f);
                AvLay.Place(r.Name, nameX, 1f, NameW, RowH - 2f);
                AvLay.Place(r.Terms, termsX, 2f, tw, Mathf.Max(RowH, AvText.Height(r.Terms, tw)));
                AvLay.Place(r.Time, s.W - PadX - TimeW, 2f, TimeW, RowH - 2f);
                y += h;
            }
        }

        public override void Restyle()
        {
            frame.Paint(AvInk.Surface, AvInk.Hairline.WithAlpha(0.45f));
            head.color = AvInk.Dim;
            for (int i = 0; i < MaxRows; i++)
            {
                Row r = rows[i];
                r.Icon.color = r.Kind == NationModifierKind.Event ? AvInk.State(AvState.Caution) : AvInk.Dim;
                r.Name.color = AvInk.Ink;
                r.Terms.color = AvInk.Dim;
                r.Time.color = AvInk.Dim;
            }
        }
    }

    /// <summary>The focus tree as three lanes of tiers. Two focuses in one tier are an either-or pick;
    /// the tier below opens once either is done.</summary>
    internal sealed class FocusLanes : AvPart
    {
        private const float HeaderH = 22f, HeaderGap = 6f, ColGap = 8f, TierGap = 8f, ForkGap = 3f,
            MinSlot = 40f, MaxSlot = 72f, ClockW = 36f, TextX = 10f;

        private sealed class Cell
        {
            public RectTransform Rect;
            public AvFrame Frame;
            public TMP_Text Title, Clock, Check;
            public Image Strike;
            public AvGaugeGraphic Progress;
            public int NodeId;
            public byte Lane, Tier;
            public bool Fork, Lower, Selected, Hover;
            public WarFocusStatus Status;
        }

        private readonly TMP_Text[] laneIcons = new TMP_Text[LaneCount], laneNames = new TMP_Text[LaneCount];
        private readonly Image[] laneRules = new Image[LaneCount];
        private readonly Image[] ticks = new Image[LaneCount * MaxTiers];
        private readonly int[] laneTiers = new int[LaneCount];
        private readonly bool[] tierDone = new bool[LaneCount * MaxTiers];
        private readonly List<Cell> cells = new List<Cell>(24);
        private readonly AvNote emptyNote;
        private readonly Action<int> onSelect;
        private int used, tiers;
        private AvSlot lastSlot;
        private bool placed;

        public FocusLanes(RectTransform parent, Action<int> select)
        {
            onSelect = select;
            Rect = AvLay.Child(parent, "FocusLanes");
            Grow = 1f;
            for (int l = 0; l < LaneCount; l++)
            {
                laneIcons[l] = AvIcons.Make(Rect, LaneIcons[l], 14f, Color.white);
                laneNames[l] = AvText.Make(Rect, "Lane " + LaneNames[l], AvTextRole.Head, LaneNames[l]);
                AvText.Fit(laneNames[l], false);
                laneRules[l] = AvLay.Solid(Rect, "LaneRule " + l, Color.clear);
            }
            for (int i = 0; i < ticks.Length; i++)
                ticks[i] = AvLay.Solid(Rect, "Tick " + i, Color.clear);
            emptyNote = new AvNote(Rect, AvTextRole.ProseSmall) { MinHeight = 24f };
            emptyNote.Set(MfdStrings.CommandOverlay.FocusTreeOffline);
            emptyNote.SetShown(false);
            Restyle();
        }

        public void Bind(in WarFocusTreeView tree, int selectedId)
        {
            WarFocusNodeView[] nodes = tree.Nodes;
            int count = nodes != null ? nodes.Length : 0;
            bool relayout = count != used;
            Array.Clear(laneTiers, 0, laneTiers.Length);
            Array.Clear(tierDone, 0, tierDone.Length);
            while (cells.Count < count) cells.Add(MakeCell(cells.Count));

            for (int i = 0; i < cells.Count; i++)
            {
                Cell c = cells[i];
                bool on = i < count && nodes[i].Lane < LaneCount && nodes[i].Tier < MaxTiers;
                AvLay.Show(c.Rect, on);
                if (!on)
                {
                    c.NodeId = 0;
                    continue;
                }

                WarFocusNodeView n = nodes[i];
                bool fork = false, lower = false;
                for (int j = 0; j < count; j++)
                {
                    if (j == i || nodes[j].Lane != n.Lane || nodes[j].Tier != n.Tier) continue;
                    fork = true;
                    lower |= j < i;
                }
                relayout |= c.NodeId != n.Id || c.Lane != n.Lane || c.Tier != n.Tier || c.Fork != fork || c.Lower != lower || c.Status != n.Status;
                c.NodeId = n.Id;
                c.Lane = n.Lane;
                c.Tier = n.Tier;
                c.Fork = fork;
                c.Lower = lower;
                c.Status = n.Status;
                c.Selected = n.Id == selectedId;
                laneTiers[n.Lane] = Mathf.Max(laneTiers[n.Lane], n.Tier + 1);
                if (n.Status == WarFocusStatus.Completed) tierDone[n.Lane * MaxTiers + n.Tier] = true;

                c.Title.textWrappingMode = fork ? TextWrappingModes.NoWrap : TextWrappingModes.Normal;
                AvText.Set(c.Title, n.Title);
                bool active = n.Status == WarFocusStatus.Active;
                AvLay.Show(c.Clock, active);
                AvLay.Show(c.Progress, active);
                AvLay.Show(c.Check, n.Status == WarFocusStatus.Completed);
                c.Strike.enabled = n.Status == WarFocusStatus.MutuallyExcluded;
                if (active)
                {
                    AvText.Set(c.Clock, AvNum.Clock(Mathf.Ceil(Mathf.Max(0f, tree.RemainingSeconds))));
                    c.Progress.Value = Mathf.Clamp01(tree.ActiveProgress01);
                }
                Paint(c);
            }
            used = count;

            int deepest = 0;
            for (int l = 0; l < LaneCount; l++)
            {
                deepest = Mathf.Max(deepest, laneTiers[l]);
                bool lane = laneTiers[l] > 0;
                AvLay.Show(laneIcons[l], lane);
                AvLay.Show(laneNames[l], lane);
                AvLay.Show(laneRules[l], lane);
                for (int t = 0; t < MaxTiers; t++)
                    AvLay.Show(ticks[l * MaxTiers + t], t + 1 < laneTiers[l]);
            }
            relayout |= deepest != tiers;
            tiers = deepest;
            emptyNote.SetShown(count == 0);
            PaintTicks();
            if (!relayout) return;
            if (placed) Place(lastSlot);
            Changed();
        }

        public override float Measure(float width) =>
            used == 0 ? 72f : HeaderH + HeaderGap + tiers * MinSlot + Mathf.Max(0, tiers - 1) * TierGap;

        private float SlotHeight(float height) =>
            Mathf.Clamp((height - HeaderH - HeaderGap - Mathf.Max(0, tiers - 1) * TierGap) / Mathf.Max(1, tiers), MinSlot, MaxSlot);

        private static float TierTop(int tier, float slot) => HeaderH + HeaderGap + tier * (slot + TierGap);

        public override void Place(AvSlot s)
        {
            base.Place(s);
            lastSlot = s;
            placed = true;
            if (used == 0)
            {
                emptyNote.Place(new AvSlot(12f, Mathf.Max(0f, (s.H - 24f) * 0.5f), Mathf.Max(40f, s.W - 24f), 24f));
                return;
            }

            float colW = (s.W - (LaneCount - 1) * ColGap) / LaneCount;
            float slot = SlotHeight(s.H);
            for (int l = 0; l < LaneCount; l++)
            {
                float x = l * (colW + ColGap);
                AvLay.Place(laneIcons[l].rectTransform, x, 2f, 16f, 16f);
                AvLay.Place(laneNames[l], x + 21f, 0f, colW - 21f, 18f);
                AvLay.Place(laneRules[l].rectTransform, x, HeaderH - 1f, colW, 1f);
                for (int t = 0; t + 1 < MaxTiers; t++)
                    AvLay.Place(ticks[l * MaxTiers + t].rectTransform, x + colW * 0.5f - 1f, TierTop(t, slot) + slot, 2f, TierGap);
            }
            for (int i = 0; i < used && i < cells.Count; i++)
                if (cells[i].NodeId != 0) PlaceCell(cells[i], colW, slot);
        }

        private static void PlaceCell(Cell c, float colW, float slot)
        {
            float h = c.Fork ? (slot - ForkGap) * 0.5f : slot;
            AvLay.Place(c.Rect, c.Lane * (colW + ColGap), TierTop(c.Tier, slot) + (c.Lower ? h + ForkGap : 0f), colW, h);
            float tag = c.Status == WarFocusStatus.Active ? ClockW : c.Status == WarFocusStatus.Completed ? 18f : 0f;
            float tw = Mathf.Max(20f, colW - TextX - tag - 6f);
            AvLay.Place(c.Title, TextX, 0f, tw, h);
            AvLay.Place(c.Clock, colW - 6f - ClockW, 0f, ClockW, h);
            AvLay.Place(c.Check.rectTransform, colW - 20f, (h - 14f) * 0.5f, 14f, 14f);
            AvLay.Place(c.Strike.rectTransform, TextX, Mathf.Round(h * 0.5f), Mathf.Min(tw, AvText.Width(c.Title)), 1f);
            AvLay.Place((RectTransform)c.Progress.transform, 2f, h - 4f, colW - 4f, 3f);
        }

        private Cell MakeCell(int index)
        {
            var c = new Cell { Rect = AvLay.Child(Rect, "Focus " + index) };
            c.Frame = Panel(c.Rect, "Frame");
            c.Title = AvText.Make(c.Rect, "Title", AvTextRole.Label, "", TextAlignmentOptions.MidlineLeft, true);
            AvText.Fit(c.Title, true);
            c.Clock = AvText.Make(c.Rect, "Clock", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight);
            c.Check = AvIcons.Make(c.Rect, AvIcon.Check, 13f, Color.white);
            c.Strike = AvLay.Solid(c.Rect, "Strike", Color.clear);
            c.Strike.enabled = false;
            var progGo = new GameObject("Progress", typeof(RectTransform), typeof(CanvasRenderer));
            progGo.transform.SetParent(c.Rect, false);
            c.Progress = progGo.AddComponent<AvGaugeGraphic>();
            c.Progress.Shape = AvGaugeShape.Bar;
            c.Progress.raycastTarget = false;

            AvHit hit = AvHit.On(c.Frame);
            hit.Hover = h =>
            {
                c.Hover = h;
                Paint(c);
            };
            hit.Click = e =>
            {
                if (e.button == PointerEventData.InputButton.Left && c.NodeId != 0) onSelect?.Invoke(c.NodeId);
            };
            return c;
        }

        public override void Restyle()
        {
            for (int l = 0; l < LaneCount; l++)
            {
                laneIcons[l].color = AvInk.Dim;
                laneNames[l].color = AvInk.Ink;
                laneRules[l].color = AvInk.Hairline.WithAlpha(0.45f);
            }
            emptyNote.Restyle();
            for (int i = 0; i < cells.Count; i++)
                if (cells[i].NodeId != 0) Paint(cells[i]);
            PaintTicks();
        }

        // A walked step is green: the tier above it is done.
        private void PaintTicks()
        {
            Color done = AvInk.State(AvState.Ready), open = AvInk.Hairline.WithAlpha(0.5f);
            for (int i = 0; i < ticks.Length; i++) ticks[i].color = tierDone[i] ? done : open;
        }

        private static void Paint(Cell c)
        {
            Color fill, border, bar, title;
            switch (c.Status)
            {
                case WarFocusStatus.Completed:
                    Color ready = AvInk.State(AvState.Ready);
                    fill = Color.Lerp(AvInk.Surface, ready, c.Hover ? 0.16f : 0.10f);
                    border = ready.WithAlpha(0.55f);
                    bar = ready;
                    title = AvInk.Ink;
                    break;
                case WarFocusStatus.Active:
                    fill = Color.Lerp(AvInk.Raised, AvInk.Select, c.Hover ? 0.20f : 0.14f);
                    border = AvInk.Select;
                    bar = AvInk.Select;
                    title = AvInk.Ink;
                    break;
                case WarFocusStatus.Available:
                    fill = c.Hover ? AvInk.Raised : AvInk.Surface;
                    border = c.Hover ? AvInk.Select : AvInk.Frame;
                    bar = AvInk.Select;
                    title = AvInk.Ink;
                    break;
                case WarFocusStatus.MutuallyExcluded:
                    fill = AvInk.Inert.WithAlpha(0.6f);
                    border = AvInk.Hairline.WithAlpha(c.Hover ? 0.5f : 0.25f);
                    bar = Color.clear;
                    title = AvInk.Muted;
                    break;
                default: // Locked
                    fill = AvInk.Ground.WithAlpha(0.85f);
                    border = AvInk.Hairline.WithAlpha(c.Hover ? 0.6f : 0.35f);
                    bar = Color.clear;
                    title = AvInk.Dim;
                    break;
            }
            if (c.Selected)
            {
                border = AvTheme.Picked;
                bar = AvTheme.Picked;
            }
            c.Frame.Paint(fill, border);
            c.Frame.SetLeftBar(bar.a > 0.01f ? 3f : 0f, bar);
            c.Title.color = title;
            c.Clock.color = AvInk.Select;
            c.Check.color = AvInk.State(AvState.Ready);
            c.Strike.color = AvInk.Muted.WithAlpha(0.7f);
            c.Progress.Track = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
            c.Progress.FillColor = c.Progress.FillEnd = AvInk.Select;
            c.Progress.SetVerticesDirty();
        }
    }

    /// <summary>The selected focus: what it gives, why it can or cannot start, and the one action that applies.</summary>
    internal sealed class FocusInspector : AvPart
    {
        private const float PanelH = 80f, PadX = 10f, PadY = 7f, MetaW = 110f, SideW = 160f, FootH = 24f;

        private readonly AvFrame frame;
        private readonly TMP_Text title, meta, effects, rule, decider;
        private readonly AvControl action;
        private int nodeId, shownId = -1, shownActive = -1;
        private byte shownSide;
        private WarFocusStatus shownStatus;
        private bool takeSeat;
        private AvState tone = AvState.Inert;

        public FocusInspector(RectTransform parent, Action<int> onStart, Action onTakeSeat)
        {
            Rect = AvLay.Child(parent, "FocusInspector");
            frame = Panel(Rect, "Frame");
            title = AvText.Make(Rect, "Title", AvTextRole.Head);
            meta = AvText.Make(Rect, "Meta", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight);
            effects = AvText.Make(Rect, "Effects", AvTextRole.ProseSmall);
            rule = AvText.Make(Rect, "Rule", AvTextRole.ProseSmall);
            decider = AvText.Make(Rect, "Decider", AvTextRole.ProseSmall, "", TextAlignmentOptions.MidlineRight);
            AvText.Fit(title, false);
            AvText.Fit(meta, false);
            AvText.Fit(effects, false);
            AvText.Fit(rule, false);
            AvText.Fit(decider, false);
            action = AvControl.Make(Rect, new AvControl.Spec("", () =>
            {
                if (takeSeat) onTakeSeat?.Invoke();
                else if (nodeId > 0) onStart?.Invoke(nodeId);
            }, AvButtonStyle.Primary));
            action.SingleLine();
            Restyle();
        }

        public void Bind(in WarFocusTreeView tree, in WarFocusNodeView node, bool ownFaction, in WarSeatView seat, bool seated)
        {
            nodeId = node.Id;
            if (node.Id != shownId || node.Status != shownStatus || tree.ActiveFocusId != shownActive || tree.Side != shownSide)
            {
                shownId = node.Id;
                shownStatus = node.Status;
                shownActive = tree.ActiveFocusId;
                shownSide = tree.Side;
                string lane = node.Lane < LaneCount ? LaneNames[node.Lane] : "";
                AvText.Set(title, node.Title);
                AvText.Set(meta, node.Status == WarFocusStatus.Completed ? lane : lane + " · " + node.DurationSec + " s");
                AvText.Set(effects, node.Effects);
                AvText.Set(rule, Rule(in tree, in node, out tone));
            }

            // Hide what the viewer cannot do: START only when it would start, TAKE SEAT only when the seat is free.
            bool canTake = ownFaction && !seated && !seat.HasPlayerSeat && seat.LocalCanTake;
            bool canStart = ownFaction && seated && node.Status == WarFocusStatus.Available && tree.ActiveFocusId == 0;
            takeSeat = canTake;
            AvLay.Show(action, canTake || canStart);
            if (canTake || canStart)
            {
                action.Label = canTake ? MfdStrings.Theater.TakeSeat : MfdStrings.CommandOverlay.FocusStart;
                action.SetStyle(canTake ? AvButtonStyle.Default : AvButtonStyle.Primary);
                AvTip.Set(action.Rect, canTake ? MfdStrings.CommandOverlay.FocusTakeSeatTip : null);
            }
            AvText.Set(decider, seated || canTake || canStart ? ""
                : seat.HasPlayerSeat ? MfdStrings.CommandOverlay.DecidesLabel(string.IsNullOrEmpty(seat.HolderName) ? MfdStrings.CommandOverlay.Commander : seat.HolderName)
                : MfdStrings.CommandOverlay.AiGeneralDecides);
            Restyle();
        }

        private static string Rule(in WarFocusTreeView tree, in WarFocusNodeView node, out AvState tone)
        {
            WarFocusNodeView[] nodes = tree.Nodes;
            switch (node.Status)
            {
                case WarFocusStatus.Completed:
                    tone = AvState.Ready;
                    return MfdStrings.CommandOverlay.FocusCompleted;
                case WarFocusStatus.Active:
                    tone = AvState.Info;
                    return MfdStrings.CommandOverlay.FocusInProgress;
                case WarFocusStatus.MutuallyExcluded:
                    tone = AvState.Inert;
                    return MfdStrings.CommandOverlay.FocusWasChosen(Titles(nodes, in node, node.Tier, true, MfdStrings.CommandOverlay.JoinAnd));
                case WarFocusStatus.Locked:
                    tone = AvState.Inert;
                    return MfdStrings.CommandOverlay.FocusOpensAfter(Titles(nodes, in node, node.Tier - 1, false, MfdStrings.CommandOverlay.JoinOr));
            }
            if (tree.ActiveFocusId > 0)
            {
                tone = AvState.Inert;
                for (int i = 0; i < nodes.Length; i++)
                    if (nodes[i].Id == tree.ActiveFocusId) return MfdStrings.CommandOverlay.FocusMustFinishFirst(nodes[i].Title);
                return MfdStrings.CommandOverlay.AnotherFocusFirst;
            }
            string rivals = Titles(nodes, in node, node.Tier, false, MfdStrings.CommandOverlay.JoinAnd);
            tone = rivals.Length > 0 ? AvState.Caution : AvState.Inert;
            return rivals.Length > 0 ? MfdStrings.CommandOverlay.FocusCloses(rivals) : "";
        }

        // Titles in the node's lane at the given tier: the picked ones, or the ones still open.
        private static string Titles(WarFocusNodeView[] nodes, in WarFocusNodeView node, int tier, bool picked, string joiner)
        {
            string s = "";
            for (int i = 0; nodes != null && i < nodes.Length; i++)
            {
                WarFocusNodeView n = nodes[i];
                if (n.Id == node.Id || n.Lane != node.Lane || n.Tier != tier) continue;
                bool chosen = n.Status == WarFocusStatus.Completed || n.Status == WarFocusStatus.Active;
                if (picked ? !chosen : n.Status == WarFocusStatus.MutuallyExcluded) continue;
                s = s.Length == 0 ? n.Title : s + joiner + n.Title;
            }
            return s;
        }

        public override float Measure(float width) => PanelH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float iw = Mathf.Max(40f, s.W - 2f * PadX);
            AvLay.Place(title, PadX, PadY, Mathf.Max(40f, iw - MetaW - 6f), 18f);
            AvLay.Place(meta, s.W - PadX - MetaW, PadY, MetaW, 18f);
            AvLay.Place(effects, PadX, PadY + 20f, iw, 16f);
            float footY = s.H - PadY - FootH;
            AvLay.Place(rule, PadX, footY, Mathf.Max(40f, iw - SideW - 8f), FootH);
            AvLay.Place(decider, s.W - PadX - SideW, footY, SideW, FootH);
            AvLay.Place(action.Rect, s.W - PadX - 116f, footY, 116f, FootH);
        }

        public override void Restyle()
        {
            frame.Paint(AvInk.Surface, AvInk.Hairline.WithAlpha(0.45f));
            frame.SetLeftBar(3f, AvTheme.Picked);
            title.color = AvInk.Ink;
            meta.color = AvInk.Dim;
            effects.color = AvInk.Select;
            rule.color = tone == AvState.Inert ? AvInk.Dim : AvInk.State(tone);
            decider.color = AvInk.Muted;
            action.Restyle();
        }
    }
}
