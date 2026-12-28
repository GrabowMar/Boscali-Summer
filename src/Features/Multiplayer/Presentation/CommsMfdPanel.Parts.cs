using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Multiplayer.Domain;

namespace BoscaliSummer.Features.Multiplayer.Presentation;

/// <summary>
/// The part of the Comms screen with its own controls: the team or all switch, the grid of quick call buttons, ink swatches
/// with pen widths, and the no-stations card.
/// </summary>
internal sealed partial class CommsMfdPanel
{
    private sealed class CommsAudienceCard : AvPart
    {
        private const float BarH = 40f, PadX = 10f, SegH = 34f, IconSz = 15f;
        private readonly AvFrame frame, teamBtn, allBtn;
        private readonly Image teamBar, allBar;
        private readonly TMP_Text eyebrow, teamIcon, teamText, allIcon, allText;
        private readonly AvHit teamHit, allHit;
        private bool isAll, allowAll = true;
        private bool hoverTeam, hoverAll;
        private int styledGen = -1;
        private bool styledAll, styledAllow = true, styledHoverTeam, styledHoverAll;

        public CommsAudienceCard(RectTransform parent, Action<bool> onSelect)
        {
            Rect = AvLay.Child(parent, "AudienceCard");
            frame = AvLay.Framed(Rect, "Frame", default, Color.clear, Color.clear, 0f);
            frame.Radius = 0f;
            AvLay.Fill(frame.rectTransform);

            eyebrow = AvText.Make(Rect, "Channel", AvTextRole.Label, MfdStrings.Comms.MarkChannel, TextAlignmentOptions.MidlineLeft);
            AvText.Fit(eyebrow, false);

            teamBtn = AvLay.Framed(Rect, "TeamBtn", default, Color.clear, Color.clear, 0f);
            teamBtn.Radius = 0f;
            teamBar = AvLay.Solid(teamBtn.rectTransform, "Bar", Color.clear);
            teamIcon = AvIcons.Make(teamBtn.rectTransform, AvIcon.UsersGroup, IconSz, Color.white);
            teamText = AvText.Make(teamBtn.rectTransform, "Label", AvTextRole.Label, MfdStrings.Comms.Team, TextAlignmentOptions.MidlineLeft);
            AvText.Fit(teamText, false);
            teamHit = AvHit.On(teamBtn);
            teamHit.Hover = h => { hoverTeam = h; Restyle(); };
            teamHit.Click = e => { if (e.button == PointerEventData.InputButton.Left) onSelect?.Invoke(false); };

            allBtn = AvLay.Framed(Rect, "AllBtn", default, Color.clear, Color.clear, 0f);
            allBtn.Radius = 0f;
            allBar = AvLay.Solid(allBtn.rectTransform, "Bar", Color.clear);
            allIcon = AvIcons.Make(allBtn.rectTransform, AvIcon.Broadcast, IconSz, Color.white);
            allText = AvText.Make(allBtn.rectTransform, "Label", AvTextRole.Label, MfdStrings.Comms.All, TextAlignmentOptions.MidlineLeft);
            AvText.Fit(allText, false);
            allHit = AvHit.On(allBtn);
            allHit.Hover = h => { hoverAll = h; Restyle(); };
            allHit.Click = e => { if (e.button == PointerEventData.InputButton.Left && allowAll) onSelect?.Invoke(true); };
            AvTip.Set(teamBtn.rectTransform, MfdStrings.Comms.TeamMarkTip);
            AvTip.Set(allBtn.rectTransform, MfdStrings.Comms.AllMarkTip);

            Restyle();
        }

        public void Set(bool allSelected, bool canAll)
        {
            if (isAll == allSelected && allowAll == canAll) return;
            isAll = allSelected;
            allowAll = canAll;
            allHit.Interactable = canAll;
            AvTip.Set(allBtn.rectTransform, canAll ? MfdStrings.Comms.AllMarkTip : MfdStrings.Comms.AllDisabledTip);
            Restyle();
        }

        private static void PlaceChannel(TMP_Text icon, TMP_Text label, float width, float height)
        {
            float left = Mathf.Max(4f, (width - IconSz - 6f - AvText.Width(label)) * .5f);
            AvLay.Place(icon, left, (height - IconSz) * .5f, IconSz, IconSz);
            AvLay.Place(label, left + IconSz + 6f, 0f, Mathf.Max(1f, width - left - IconSz - 9f), height);
        }

        public override float Measure(float width) => BarH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float segW = Mathf.Min(s.W * .63f, 256f);
            float sx = s.W - PadX - segW;
            float sy = (s.H - SegH) * 0.5f;
            AvLay.Place(eyebrow.rectTransform, PadX, 0f, Mathf.Max(40f, sx - PadX - 8f), s.H);
            float bw = (segW - 6f) * 0.5f;
            float bh = SegH - 4f;
            AvLay.Place(teamBtn.rectTransform, sx + 2f, sy + 2f, bw, bh);
            AvLay.Place(allBtn.rectTransform, sx + 4f + bw, sy + 2f, bw, bh);
            PlaceChannel(teamIcon, teamText, bw, bh);
            PlaceChannel(allIcon, allText, bw, bh);
            AvLay.Place(teamBar.rectTransform, 0f, bh - 2f, bw, 2f);
            AvLay.Place(allBar.rectTransform, 0f, bh - 2f, bw, 2f);
        }

        public override void Restyle()
        {
            int gen = AvStyleHost.FuiGeneration;
            if (gen == styledGen && isAll == styledAll && allowAll == styledAllow &&
                hoverTeam == styledHoverTeam && hoverAll == styledHoverAll)
                return;
            styledGen = gen;
            styledAll = isAll;
            styledAllow = allowAll;
            styledHoverTeam = hoverTeam;
            styledHoverAll = hoverAll;

            Color s2 = AvStyleHost.FuiColor("surface", AvTheme.Surface);
            Color s3 = AvStyleHost.FuiColor("surface-raised", AvTheme.SurfaceRaised);
            Color s4 = AvStyleHost.FuiColor("inert", AvTheme.Frame);
            Color ink = AvInk.Ink;
            Color dim = AvInk.Dim;
            Color muted = AvInk.Muted;
            Color cy = AvInk.Select;

            frame.Paint(s2, Color.clear);

            eyebrow.color = dim;

            bool teamOn = !isAll;
            teamBtn.Paint(teamOn ? s4.WithAlpha(1f) : hoverTeam ? s3 : Color.clear, Color.clear);
            teamBar.color = teamOn ? cy : Color.clear;
            teamText.color = teamOn ? ink : dim;
            teamIcon.color = teamOn ? cy : dim;

            allBtn.Paint(isAll ? s4.WithAlpha(1f) : hoverAll && allowAll ? s3 : Color.clear, Color.clear);
            allBar.color = isAll ? cy : Color.clear;
            Color allCol = !allowAll ? muted : isAll ? ink : dim;
            allText.color = allCol;
            allIcon.color = !allowAll ? muted : isAll ? cy : dim;
        }
    }

    private sealed class CommsBrevityGrid : AvPart
    {
        private const float CellH = 48f, Gap = 4f, GroupGap = 6f, IconSize = 18f, PinSize = 11f;

        private static readonly AvIcon[] BrevityIcons =
        {
            AvIcon.FlightPath,
            AvIcon.AlertTriangle,
            AvIcon.Swords,
            AvIcon.Radar2,
            AvIcon.Bomb,
            AvIcon.Gauge,
            AvIcon.Runway,
            AvIcon.Burst,
            AvIcon.Check,
            AvIcon.X,
            AvIcon.Star,
            AvIcon.Crest,
        };

        private sealed class Tile
        {
            public int Index;
            public RectTransform Rect;
            public AvFrame Frame;
            public TMP_Text Icon, Call, Pin;
            public AvHit Hit;
            public CommsTone Tone;
            public bool Hover, Pressed, HasPin;
        }

        private readonly Tile[] tiles;
        private readonly TMP_Text[] groupLabels;

        public CommsBrevityGrid(RectTransform parent, Action<int> onCall)
        {
            Rect = AvLay.Child(parent, "BrevityGrid");
            BrevityCall[] calls = CommsCatalog.Calls;
            groupLabels = new[] {
                AvText.Make(Rect, "Position", AvTextRole.Label, MfdStrings.Comms.PositionCalls),
                AvText.Make(Rect, "Status", AvTextRole.Label, MfdStrings.Comms.FlightStatus),
                AvText.Make(Rect, "Replies", AvTextRole.Label, MfdStrings.Comms.Replies)
            };
            tiles = new Tile[calls.Length];
            for (int i = 0; i < calls.Length; i++)
            {
                int callIndex = i;
                BrevityCall b = calls[i];
                var t = new Tile
                {
                    Index = i,
                    Rect = AvLay.Child(Rect, "Call " + b.Code),
                    Tone = b.Tone,
                    HasPin = b.MarksPosition,
                };
                t.Frame = AvLay.Framed(t.Rect, "Frame", default, Color.clear, Color.clear, 0f);
                t.Frame.Radius = 0f;
                t.Frame.Shade = .06f;
                AvLay.Fill(t.Frame.rectTransform);
                AvIcon iconKind = i < BrevityIcons.Length ? BrevityIcons[i] : AvIcon.Message2;
                t.Icon = AvIcons.Make(t.Rect, iconKind, IconSize, Color.white);
                t.Call = AvText.Make(t.Rect, "Call", AvTextRole.Head, MfdStrings.Comms.CallLabel(b.Code), TextAlignmentOptions.Center);
                AvText.Fit(t.Call, true);
                if (t.HasPin)
                    t.Pin = AvIcons.Make(t.Rect, AvIcon.MapPin, PinSize, Color.white);

                t.Hit = AvHit.On(t.Frame);
                AvTip.Set(t.Rect, b.MarksPosition ? b.Meaning + MfdStrings.Comms.SharesPositionSuffix : b.Meaning);
                t.Hit.Hover = h => { t.Hover = h; PaintTile(t); };
                t.Hit.Press = p => { t.Pressed = p; PaintTile(t); };
                t.Hit.Click = e => { if (e.button == PointerEventData.InputButton.Left) onCall?.Invoke(callIndex); };
                tiles[i] = t;
            }
            Restyle();
        }

        private static int Columns(float width) => width >= 380f ? 4 : width >= 200f ? 2 : 1;
        private static float GroupHeight(int columns) => 20f + (4 / columns) * (CellH + Gap) + GroupGap;

        public override float Measure(float width)
        {
            return groupLabels.Length * GroupHeight(Columns(width)) - Gap - GroupGap;
        }

        public override void Place(AvSlot s)
        {
            base.Place(s);
            int columns = Columns(s.W);
            float colW = AvFlowMath.ColumnWidth(s.W, columns, Gap);
            float groupH = GroupHeight(columns);
            for (int i = 0; i < groupLabels.Length; i++)
                AvLay.Place(groupLabels[i], 0f, i * groupH + 2f, s.W, 16f);
            for (int i = 0; i < tiles.Length; i++)
            {
                int col = i % columns;
                int row = (i % 4) / columns;
                Tile t = tiles[i];
                AvLay.Place(t.Rect, col * (colW + Gap), (i / 4) * groupH + 20f + row * (CellH + Gap), colW, CellH);
                AvLay.Place(t.Icon.rectTransform, (colW - IconSize) * .5f, 5f, IconSize, IconSize);
                AvLay.Place(t.Call.rectTransform, 4f, 24f, Mathf.Max(1f, colW - 8f), CellH - 27f);
                if (t.Pin != null)
                    AvLay.Place(t.Pin.rectTransform, colW - 5f - PinSize, 5f, PinSize, PinSize);
            }
        }

        public override void Restyle()
        {
            foreach (TMP_Text group in groupLabels) group.color = AvInk.Dim;
            for (int i = 0; i < tiles.Length; i++) PaintTile(tiles[i]);
        }

        private static Color SemanticTint(Tile t)
        {
            switch (t.Index)
            {
                case 4: // WINCHESTER
                case 5: // BINGO FUEL
                    return AvInk.State(AvState.Caution);
                case 6: // RTB
                case 8: // COPY
                    return AvStyleHost.FuiColor("select", AvTheme.Accent);
                case 9: // NEGATIVE
                    return AvInk.State(AvState.Danger);
                case 10: // THANKS
                case 11: // GG
                    return AvInk.State(AvState.Ready);
            }
            if (t.Tone == CommsTone.Friendly) return AvInk.State(AvState.Ready);
            if (t.Tone == CommsTone.Caution) return AvInk.State(AvState.Caution);
            if (t.Tone == CommsTone.Danger) return AvInk.State(AvState.Danger);
            return AvStyleHost.FuiColor("select", AvTheme.Accent);
        }

        private static void PaintTile(Tile t)
        {
            Color s2 = AvStyleHost.FuiColor("surface", AvTheme.Surface);
            Color s3 = AvStyleHost.FuiColor("surface-raised", AvTheme.SurfaceRaised);
            Color s4 = AvStyleHost.FuiColor("inert", AvTheme.Frame);
            Color fill = t.Pressed ? s2 : t.Hover ? s4.WithAlpha(1f) : s3;
            Color semanticColor = SemanticTint(t);
            float nextStroke = t.Hover || t.Pressed ? 1f : 0f;
            bool strokeChanged = !Mathf.Approximately(t.Frame.Stroke, nextStroke);
            t.Frame.Stroke = nextStroke;
            Color edge = t.Hover || t.Pressed ? semanticColor.WithAlpha(0.70f) : Color.clear;
            t.Frame.Paint(fill, edge);
            if (strokeChanged) t.Frame.SetVerticesDirty();
            t.Frame.SetBottomBar(t.Hover || t.Pressed ? 3f : 0f, semanticColor);

            t.Icon.color = semanticColor.WithAlpha(Mathf.Max(0.90f, semanticColor.a));
            t.Call.color = AvInk.Ink;
            if (t.Pin != null) t.Pin.color = t.Hover ? AvInk.Ink : AvInk.Muted;
        }
    }

    private sealed class InkDeck : AvPart
    {
        private const float SwatchW = 28f, Gap = 6f, Between = 14f, KeyH = 15f;

        public readonly PenSwatch[] Swatches;
        public readonly AvControl[] Widths;
        private readonly Image[] widthBars;
        private readonly TMP_Text inkKey, lineKey;
        private bool interactable = true;

        public InkDeck(RectTransform parent, Color[] inks, Action<int> pickInk, string[] widthNames, Action<int> pickWidth, string[] inkTips, string[] widthTips)
        {
            Rect = AvLay.Child(parent, "Ink Deck");
            inkKey = AvText.Make(Rect, "InkKey", AvTextRole.Micro);
            lineKey = AvText.Make(Rect, "LineKey", AvTextRole.Micro);
            AvText.Fit(inkKey, false); AvText.Fit(lineKey, false);
            Swatches = new PenSwatch[inks.Length];
            for (int i = 0; i < inks.Length; i++)
            {
                int ink = i;
                Swatches[i] = new PenSwatch(Rect, inks[i]);
                Swatches[i].Clicked += () => pickInk(ink);
                if (inkTips != null && i < inkTips.Length) AvTip.Set(Swatches[i].Rect, inkTips[i]);
            }
            Widths = new AvControl[widthNames.Length];
            widthBars = new Image[widthNames.Length];
            for (int i = 0; i < widthNames.Length; i++)
            {
                int w = i;
                Widths[i] = AvControl.Make(Rect, new AvControl.Spec("", () => pickWidth(w)));
                Widths[i].SetRadius(0f);
                if (widthTips != null && i < widthTips.Length) AvTip.Set(Widths[i].Rect, widthTips[i]);
                Image bar = AvLay.Solid(Widths[i].Rect, "StrokeBar", Color.white);
                bar.raycastTarget = false;
                float strokeH = i == 0 ? 1.5f : i == 1 ? 3f : 5f;
                RectTransform br = bar.rectTransform;
                br.anchorMin = br.anchorMax = br.pivot = new Vector2(0.5f, 0.5f);
                br.sizeDelta = new Vector2(18f, strokeH);
                br.anchoredPosition = Vector2.zero;
                widthBars[i] = bar;
            }
            Restyle();
        }

        public void SetKeys(string ink, string line)
        {
            AvText.Set(inkKey, ink);
            AvText.Set(lineKey, line);
        }

        private const float GroupHeight = KeyH + 3f + AvGridTokens.Row;

        private bool StackWidths(float width) =>
            width < Swatches.Length * (SwatchW + Gap) - Gap + Between + Widths.Length * 44f;

        public override float Measure(float width) => StackWidths(width) ? 2f * GroupHeight + Gap : GroupHeight;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            bool stacked = StackWidths(s.W);
            float swatchWidth = Mathf.Min(SwatchW, AvFlowMath.ColumnWidth(s.W, Swatches.Length, Gap));
            float swatchesEnd = 0f;
            for (int i = 0; i < Swatches.Length; i++)
            {
                float x = i * (swatchWidth + Gap);
                Swatches[i].Place(new AvSlot(x, KeyH + 3f, swatchWidth, AvGridTokens.Row));
                swatchesEnd = x + swatchWidth;
            }
            float widthsX = stacked ? 0f : swatchesEnd + Between;
            float lineY = stacked ? GroupHeight + Gap : 0f;
            float groupWidth = Mathf.Max(0f, s.W - widthsX);
            float cell = AvFlowMath.ColumnWidth(groupWidth, Widths.Length, Gap);
            for (int i = 0; i < Widths.Length; i++)
                AvLay.Place(Widths[i].Rect, widthsX + i * (cell + Gap), lineY + KeyH + 3f, cell, AvGridTokens.Row);
            AvLay.Place(inkKey.rectTransform, 0f, 0f, swatchesEnd, KeyH);
            AvLay.Place(lineKey.rectTransform, widthsX, lineY, groupWidth, KeyH);
        }

        public void SetInteractable(bool enabled)
        {
            if (interactable == enabled) return;
            interactable = enabled;
            if (Swatches != null)
                for (int i = 0; i < Swatches.Length; i++) Swatches[i].Interactable = enabled;
            if (Widths != null)
                for (int i = 0; i < Widths.Length; i++) Widths[i].Interactable = enabled;
            Restyle();
        }

        public void SetWidth(int selected)
        {
            if (Widths == null) return;
            for (int i = 0; i < Widths.Length; i++)
            {
                bool on = i == selected;
                Widths[i].Latched = on;
                if (widthBars[i] != null)
                    widthBars[i].color = !interactable ? AvInk.Muted : on ? AvInk.Select : AvInk.Ink;
            }
        }

        public override void Restyle()
        {
            inkKey.color = lineKey.color = AvInk.Muted;
            if (Swatches == null) return;
            foreach (PenSwatch s in Swatches) s.Restyle();
            for (int i = 0; i < Widths.Length; i++)
            {
                Widths[i].Restyle();
                if (widthBars[i] != null)
                    widthBars[i].color = !interactable ? AvInk.Muted : Widths[i].Latched ? AvInk.Select : AvInk.Ink;
            }
        }
    }

    private sealed class PenSwatch : AvPart
    {
        private readonly AvFrame frame;
        private readonly AvHit hit;
        private readonly Color ink;
        private readonly TMP_Text tick;
        private bool selected;
        private bool interactable = true;

        public event Action Clicked;

        public PenSwatch(RectTransform parent, Color inkColor)
        {
            ink = inkColor;
            Rect = AvLay.Child(parent, "Pen Swatch");
            frame = AvFrame.Add(Rect, "Frame", default);
            frame.Radius = 0f;
            AvLay.Fill(frame.rectTransform);
            hit = AvHit.On(frame);
            hit.Click = _ => { if (interactable) Clicked?.Invoke(); };
            tick = AvIcons.Make(Rect, AvIcon.Check, 14f, Color.clear);
            Restyle();
        }

        public bool Selected { get => selected; set { if (selected == value) return; selected = value; Restyle(); } }

        public bool Interactable
        {
            get => interactable;
            set { if (interactable == value) return; interactable = value; hit.Interactable = value; Restyle(); }
        }


        public override float Measure(float width) => AvGridTokens.Row;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            AvLay.Place(tick.rectTransform, (s.W - 14f) * 0.5f, (s.H - 14f) * 0.5f, 14f, 14f);
        }

        public override void Restyle()
        {
            Color stroke = selected && interactable
                ? AvStyleHost.FuiColor("select", AvTheme.Accent)
                : AvStyleHost.FuiFill("card-bracket", AvTheme.Frame);
            float nextStroke = selected && interactable ? 2f : 0.75f;
            bool strokeChanged = !Mathf.Approximately(frame.Stroke, nextStroke);
            frame.Stroke = nextStroke;
            frame.Paint(interactable ? ink : ink.WithAlpha(0.30f), stroke);
            if (strokeChanged) frame.SetVerticesDirty();

            AvBind.Color(tick, AvStyleHost.FuiColor("ground", AvTheme.Ground));
            bool showTick = selected && interactable;
            if (tick.enabled != showTick) tick.enabled = showTick;
        }
    }

    private sealed class StationsEmptyCard : AvPart
    {
        private const float PadX = 12f, PadY = 10f, DotSize = 8f, TextGap = 10f;
        private readonly AvFrame frame, dot;
        private readonly TMP_Text headline, detail;
        private bool online, hostSilent, hasState;
        private int styledGen = -1;

        public StationsEmptyCard(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "StationsEmptyCard");
            frame = AvLay.Framed(Rect, "Frame", default, Color.clear, Color.clear, 0f);
            frame.Radius = 0f;
            AvLay.Fill(frame.rectTransform);

            dot = AvLay.Framed(Rect, "Dot", default, Color.clear, Color.clear, 0f);
            dot.Radius = 0f;

            headline = AvText.Make(Rect, "Headline", AvTextRole.Head, MfdStrings.Comms.LocalStationOffline, TextAlignmentOptions.MidlineLeft);
            AvText.Fit(headline, false);
            detail = AvText.Make(Rect, "Detail", AvTextRole.ProseSmall, string.Empty, TextAlignmentOptions.TopLeft, true);

            Restyle();
        }

        public void Set(bool isOnline, bool silent)
        {
            if (hasState && online == isOnline && hostSilent == silent) return;
            hasState = true;
            online = isOnline;
            hostSilent = silent;

            string title = silent
                ? MfdStrings.Comms.HostSilentTitle
                : MfdStrings.Comms.LocalStationOffline;
            string sub = silent
                ? MfdStrings.Comms.HostSilentSub
                : !isOnline
                    ? MfdStrings.Comms.WaitingForNetworkLink
                    : string.Empty;

            AvText.Set(headline, title);
            bool detailChanged = AvText.Set(detail, sub);
            styledGen = -1;
            Restyle();
            if (detailChanged) Changed();
        }

        public override float Measure(float width)
        {
            bool hasSub = !string.IsNullOrEmpty(detail.text);
            if (!hasSub) return 46f;
            float textW = Mathf.Max(80f, width - 2f * PadX - DotSize - TextGap);
            float h = 18f + 2f + AvText.Height(detail, textW);
            return Mathf.Max(54f, h + 2f * PadY);
        }

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float tx = PadX + DotSize + TextGap;
            float textW = Mathf.Max(80f, s.W - tx - PadX);
            bool hasSub = !string.IsNullOrEmpty(detail.text);
            detail.gameObject.SetActive(hasSub);
            float dh = hasSub ? AvText.Height(detail, textW) : 0f;
            float contentH = hasSub ? 18f + 2f + dh : 18f;
            float top = (s.H - contentH) * 0.5f;
            AvLay.Place(dot.rectTransform, PadX, top + (18f - DotSize) * 0.5f, DotSize, DotSize);
            AvLay.Place(headline.rectTransform, tx, top, textW, 18f);
            if (hasSub) AvLay.Place(detail.rectTransform, tx, top + 20f, textW, dh);
        }

        public override void Restyle()
        {
            int gen = AvStyleHost.FuiGeneration;
            if (gen == styledGen) return;
            styledGen = gen;

            Color s2 = AvStyleHost.FuiColor("surface", AvTheme.Surface);
            AvState st = hostSilent ? AvState.Caution : online ? AvState.Ready : AvState.Inert;
            Color dotCol = st == AvState.Inert ? AvInk.Muted : AvInk.State(st);

            frame.Paint(s2, Color.clear);
            dot.Paint(dotCol, Color.clear);
            headline.color = AvInk.Ink;
            detail.color = AvInk.Dim;
        }
    }
}
