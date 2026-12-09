using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Multiplayer.Domain;

namespace BoscaliSummer.Features.Multiplayer.Presentation;

internal sealed partial class CommsMfdPanel
{
    private sealed class CommsAudienceCard : AvPart
    {
        private const float PadX = 12f, PadY = 10f, SegW = 160f, SegH = 32f, Gap = 12f, IconSz = 13f;
        private readonly AvFrame frame, well, teamBtn, allBtn;
        private readonly Image teamBar, allBar;
        private readonly TMP_Text eyebrow, uhfReadout, desc, teamIcon, teamText, allIcon, allText;
        private readonly AvHit teamHit, allHit;
        private bool isAll, allowAll = true;
        private bool hoverTeam, hoverAll;
        private int styledGen = -1;
        private bool styledAll, styledAllow = true, styledHoverTeam, styledHoverAll;

        public CommsAudienceCard(RectTransform parent, Action<bool> onSelect)
        {
            Rect = AvLay.Child(parent, "AudienceCard");
            frame = AvLay.Framed(Rect, "Frame", default, Color.clear, Color.clear, 0f);
            frame.Radius = 4f;
            AvLay.Fill(frame.rectTransform);

            eyebrow = AvText.Make(Rect, "Eyebrow", AvTextRole.Micro, "AUDIENCE", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(eyebrow, false);
            uhfReadout = AvText.Make(Rect, "UhfReadout", AvTextRole.Micro, "[UHF // CH-1 TACTICAL · TX READY]", TextAlignmentOptions.MidlineRight);
            AvText.Fit(uhfReadout, false);
            desc = AvText.Make(Rect, "Description", AvTextRole.ProseSmall,
                "All reaches both sides for one post, then goes back to Team.", TextAlignmentOptions.TopLeft, true);

            well = AvLay.Framed(Rect, "SegWell", default, Color.clear, Color.clear, 0f);
            well.Radius = 4f;

            teamBtn = AvLay.Framed(Rect, "TeamBtn", default, Color.clear, Color.clear, 0f);
            teamBtn.Radius = 3f;
            teamBar = AvLay.Solid(teamBtn.rectTransform, "Bar", Color.clear);
            teamIcon = AvIcons.Make(teamBtn.rectTransform, AvIcon.UsersGroup, IconSz, Color.white);
            teamText = AvText.Make(teamBtn.rectTransform, "Label", AvTextRole.Label, "TEAM", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(teamText, false);
            teamHit = AvHit.On(teamBtn);
            teamHit.Hover = h => { hoverTeam = h; Restyle(); };
            teamHit.Click = e => { if (e.button == PointerEventData.InputButton.Left) onSelect?.Invoke(false); };

            allBtn = AvLay.Framed(Rect, "AllBtn", default, Color.clear, Color.clear, 0f);
            allBtn.Radius = 3f;
            allBar = AvLay.Solid(allBtn.rectTransform, "Bar", Color.clear);
            allIcon = AvIcons.Make(allBtn.rectTransform, AvIcon.Broadcast, IconSz, Color.white);
            allText = AvText.Make(allBtn.rectTransform, "Label", AvTextRole.Label, "ALL", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(allText, false);
            allHit = AvHit.On(allBtn);
            allHit.Hover = h => { hoverAll = h; Restyle(); };
            allHit.Click = e => { if (e.button == PointerEventData.InputButton.Left && allowAll) onSelect?.Invoke(true); };

            AvHelpTip.Attach(teamBtn.gameObject, "Send to your team only.", teamText);
            AvHelpTip.Attach(allBtn.gameObject, "Send to both sides for one post, then return to Team.", allText);
            Restyle();
        }

        public void Set(bool allSelected, bool canAll)
        {
            if (isAll == allSelected && allowAll == canAll) return;
            isAll = allSelected;
            allowAll = canAll;
            allHit.Interactable = canAll;
            AvText.Set(uhfReadout, allSelected ? "[UHF // CH-ALL GUARD · TX READY]" : "[UHF // CH-1 TACTICAL · TX READY]");
            Restyle();
        }

        public override float Measure(float width)
        {
            float textW = Mathf.Max(80f, width - 2f * PadX - SegW - Gap);
            float bodyH = Mathf.Max(SegH, AvText.Height(desc, textW));
            return 2f * PadY + 15f + 6f + bodyH;
        }

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float innerW = Mathf.Max(80f, s.W - 2f * PadX);
            AvLay.Place(eyebrow.rectTransform, PadX, PadY, 96f, 15f);
            AvLay.Place(uhfReadout.rectTransform, PadX + 96f, PadY, Mathf.Max(40f, innerW - 96f), 15f);

            float bodyY = PadY + 21f;
            float textW = Mathf.Max(80f, innerW - SegW - Gap);
            float dh = AvText.Height(desc, textW);
            float bodyH = Mathf.Max(SegH, dh);
            AvLay.Place(desc.rectTransform, PadX, bodyY + (bodyH - dh) * 0.5f, textW, dh);

            float sx = s.W - PadX - SegW;
            float sy = bodyY + (bodyH - SegH) * 0.5f;
            AvLay.Place(well.rectTransform, sx, sy, SegW, SegH);
            float bw = (SegW - 6f) * 0.5f;
            float bh = SegH - 4f;
            AvLay.Place(teamBtn.rectTransform, sx + 2f, sy + 2f, bw, bh);
            AvLay.Place(allBtn.rectTransform, sx + 4f + bw, sy + 2f, bw, bh);
            AvLay.Place(teamIcon.rectTransform, 10f, (bh - IconSz) * 0.5f, IconSz, IconSz);
            AvLay.Place(teamText.rectTransform, 27f, 0f, Mathf.Max(16f, bw - 31f), bh);
            AvLay.Place(allIcon.rectTransform, 14f, (bh - IconSz) * 0.5f, IconSz, IconSz);
            AvLay.Place(allText.rectTransform, 31f, 0f, Mathf.Max(16f, bw - 35f), bh);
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

            Color s0 = AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground);
            Color s2 = AvStyleHost.FuiColor("surface", AvTheme.Surface);
            Color s3 = AvStyleHost.FuiColor("surface-raised", AvTheme.SurfaceRaised);
            Color s4 = AvStyleHost.FuiColor("inert", AvTheme.Frame);
            Color ink = AvInk.Ink;
            Color dim = AvInk.Dim;
            Color muted = AvInk.Muted;
            Color cy = AvInk.Select;
            Color ready = AvInk.State(AvState.Ready);

            frame.Paint(s2, AvInk.Hairline.WithAlpha(0.45f));
            frame.SetBracket(3.5f, cy.WithAlpha(0.35f));
            well.Paint(s0, Color.clear);
            eyebrow.color = muted;
            uhfReadout.color = (isAll ? AvInk.State(AvState.Caution) : ready).WithAlpha(0.90f);
            desc.color = dim;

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
        private const float CellH = 60f, Gap = 6f, BarW = 3f, IconSize = 15f, PinSize = 12f;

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

        private static readonly string[] Subtitles =
        {
            "Moving to support",
            "Help at my position",
            "Targets near me",
            "Enemy radar on me",
            "Out of weapons",
            "Heading home soon",
            "Returning to base",
            "Target destroyed",
            "Understood",
            "No / unable",
            "For the help",
            "Good game",
        };

        private sealed class Tile
        {
            public int Index;
            public RectTransform Rect;
            public AvFrame Frame, Bar;
            public TMP_Text Icon, Call, Sub, Pin;
            public AvHit Hit;
            public CommsTone Tone;
            public bool Hover, Pressed, HasPin;
        }

        private readonly Tile[] tiles;

        public CommsBrevityGrid(RectTransform parent, Action<int> onCall)
        {
            Rect = AvLay.Child(parent, "BrevityGrid");
            BrevityCall[] calls = CommsCatalog.Calls;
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
                t.Frame.Radius = 4f;
                AvLay.Fill(t.Frame.rectTransform);
                t.Bar = AvLay.Framed(t.Rect, "Bar", default, Color.clear, Color.clear, 0f);
                t.Bar.Radius = 1.5f;
                AvIcon iconKind = i < BrevityIcons.Length ? BrevityIcons[i] : AvIcon.Message2;
                t.Icon = AvIcons.Make(t.Rect, iconKind, IconSize, Color.white);
                t.Call = AvText.Make(t.Rect, "Call", AvTextRole.Head, b.Code, TextAlignmentOptions.MidlineLeft);
                AvText.Fit(t.Call, false);
                string subText = i < Subtitles.Length ? Subtitles[i] : b.Meaning;
                t.Sub = AvText.Make(t.Rect, "Sub", AvTextRole.ProseSmall, subText, TextAlignmentOptions.MidlineLeft);
                AvText.Fit(t.Sub, false);
                if (t.HasPin)
                    t.Pin = AvIcons.Make(t.Rect, AvIcon.MapPin, PinSize, Color.white);

                t.Hit = AvHit.On(t.Frame);
                t.Hit.Hover = h => { t.Hover = h; PaintTile(t); };
                t.Hit.Press = p => { t.Pressed = p; PaintTile(t); };
                t.Hit.Click = e => { if (e.button == PointerEventData.InputButton.Left) onCall?.Invoke(callIndex); };
                AvHelpTip.Attach(t.Frame.gameObject,
                    b.Code + ": " + b.Meaning + (b.MarksPosition ? " Also pins a ping to your aircraft." : "") + " Always goes to your team.",
                    t.Call);
                tiles[i] = t;
            }
            Restyle();
        }

        public override float Measure(float width)
        {
            int rows = Mathf.CeilToInt(tiles.Length / 3f);
            return rows * CellH + Mathf.Max(0, rows - 1) * Gap;
        }

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float colW = AvFlowMath.ColumnWidth(s.W, 3, Gap);
            for (int i = 0; i < tiles.Length; i++)
            {
                int col = i % 3;
                int row = i / 3;
                Tile t = tiles[i];
                AvLay.Place(t.Rect, col * (colW + Gap), row * (CellH + Gap), colW, CellH);
                AvLay.Place(t.Bar.rectTransform, 0f, 8f, BarW, CellH - 16f);
                AvLay.Place(t.Icon.rectTransform, 10f, 11f, IconSize, IconSize);
                float textW = Mathf.Max(20f, colW - 36f - (t.HasPin ? PinSize + 4f : 0f));
                AvLay.Place(t.Call.rectTransform, 29f, 10f, textW, 18f);
                AvLay.Place(t.Sub.rectTransform, 11f, 32f, Mathf.Max(20f, colW - 20f), 16f);
                if (t.Pin != null)
                    AvLay.Place(t.Pin.rectTransform, colW - 7f - PinSize, 8f, PinSize, PinSize);
            }
        }

        public override void Restyle()
        {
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
            t.Frame.Paint(fill, Color.clear);

            Color semanticColor = SemanticTint(t);
            Color barColor = t.Tone == CommsTone.Friendly ? AvInk.State(AvState.Ready)
                : t.Tone == CommsTone.Caution ? AvInk.State(AvState.Caution)
                : t.Tone == CommsTone.Danger ? AvInk.State(AvState.Danger)
                : semanticColor.WithAlpha(0.75f);
            t.Bar.Paint(barColor, Color.clear);
            t.Frame.SetBracket(4f, semanticColor.WithAlpha(t.Pressed ? 0.85f : t.Hover ? 0.72f : 0.42f));
            t.Icon.color = semanticColor.WithAlpha(Mathf.Max(0.90f, semanticColor.a));
            t.Call.color = AvInk.Ink;
            t.Sub.color = AvInk.Dim;
            if (t.Pin != null) t.Pin.color = AvInk.Muted;
        }
    }

    private sealed class InkDeck : AvPart
    {
        private const float SwatchW = 28f, Gap = 6f, Between = 14f, KeyH = 15f;

        public readonly PenSwatch[] Swatches;
        public readonly AvControl[] Widths;
        private readonly TMP_Text inkKey, lineKey;
        private float widthsX;

        public InkDeck(RectTransform parent, Color[] inks, Action<int> pickInk, string[] widthNames, Action<int> pickWidth)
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
            }
            Widths = new AvControl[widthNames.Length];
            for (int i = 0; i < widthNames.Length; i++)
            {
                int w = i;
                Widths[i] = AvControl.Make(Rect, new AvControl.Spec(widthNames[i], () => pickWidth(w)));
            }
            Restyle();
        }

        public void SetKeys(string ink, string line)
        {
            AvText.Set(inkKey, ink);
            AvText.Set(lineKey, line);
        }

        public override float Measure(float width) => KeyH + 3f + AvGridTokens.Row;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float y = KeyH + 3f, x = 0f;
            for (int i = 0; i < Swatches.Length; i++)
            {
                Swatches[i].Place(new AvSlot(x, y, SwatchW, AvGridTokens.Row));
                x += SwatchW + Gap;
            }
            widthsX = x - Gap + Between;
            float ow = AvFlowMath.ColumnWidth(Mathf.Max(0f, s.W - widthsX), Widths.Length, Gap);
            for (int i = 0; i < Widths.Length; i++) AvLay.Place(Widths[i].Rect, widthsX + i * (ow + Gap), y, ow, AvGridTokens.Row);
            AvLay.Place(inkKey.rectTransform, 0f, 0f, Mathf.Max(0f, widthsX - Between), KeyH);
            AvLay.Place(lineKey.rectTransform, widthsX, 0f, Mathf.Max(0f, s.W - widthsX), KeyH);
        }

        public override void Restyle()
        {
            inkKey.color = lineKey.color = AvInk.Muted;
            if (Swatches == null) return;
            foreach (PenSwatch s in Swatches) s.Restyle();
            foreach (AvControl w in Widths) w.Restyle();
        }
    }

    private sealed class PenSwatch : AvPart
    {
        private readonly AvFrame frame;
        private readonly Color ink;
        private readonly TMP_Text tick;
        private bool selected;

        public event Action Clicked;

        public PenSwatch(RectTransform parent, Color inkColor)
        {
            ink = inkColor;
            Rect = AvLay.Child(parent, "Pen Swatch");
            frame = AvFrame.Add(Rect, "Frame", default);
            frame.Radius = 14f;
            AvLay.Fill(frame.rectTransform);
            AvHit hit = AvHit.On(frame);
            hit.Click = _ => Clicked?.Invoke();
            tick = AvIcons.Make(Rect, AvIcon.Check, 14f, Color.black);
            Restyle();
        }

        public bool Selected { get => selected; set { if (selected == value) return; selected = value; Restyle(); } }

        public string Help { set => AvHelpTip.Attach(frame.gameObject, value); }

        public override float Measure(float width) => AvGridTokens.Row;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            AvLay.Place(tick.rectTransform, (s.W - 14f) * 0.5f, (s.H - 14f) * 0.5f, 14f, 14f);
        }

        public override void Restyle()
        {
            Color stroke = selected
                ? AvStyleHost.FuiColor("select", AvTheme.Accent)
                : AvStyleHost.FuiFill("card-bracket", AvTheme.Frame);
            float nextStroke = selected ? 2f : 0.75f;
            bool strokeChanged = !Mathf.Approximately(frame.Stroke, nextStroke);
            frame.Stroke = nextStroke;
            frame.Paint(ink, stroke);
            if (strokeChanged) frame.SetVerticesDirty();

            AvBind.Color(tick, AvStyleHost.FuiColor("ground", AvTheme.Ground));
            if (tick.enabled != selected) tick.enabled = selected;
        }
    }

    private sealed class StationsEmptyCard : AvPart
    {
        private const float PadX = 12f, PadY = 10f, DotSize = 8f, TextGap = 10f;
        private readonly AvFrame frame, dot;
        private readonly TMP_Text headline, detail;
        private bool online, isHost, hostSilent, hasState;
        private int styledGen = -1;

        public StationsEmptyCard(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "StationsEmptyCard");
            frame = AvLay.Framed(Rect, "Frame", default, Color.clear, Color.clear, 0f);
            frame.Radius = 4f;
            AvLay.Fill(frame.rectTransform);

            dot = AvLay.Framed(Rect, "Dot", default, Color.clear, Color.clear, 0f);
            dot.Radius = DotSize * 0.5f;

            headline = AvText.Make(Rect, "Headline", AvTextRole.Head, "Local station online", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(headline, false);
            detail = AvText.Make(Rect, "Detail", AvTextRole.ProseSmall,
                "Connected pilots appear here with mute controls.", TextAlignmentOptions.TopLeft, true);

            AvHelpTip.Attach(frame.gameObject, "Shows your local station link status. Other pilots appear here as they join or transmit.", headline);
            Restyle();
        }

        public void Set(bool isOnline, bool host, bool silent)
        {
            if (hasState && online == isOnline && isHost == host && hostSilent == silent) return;
            hasState = true;
            online = isOnline;
            isHost = host;
            hostSilent = silent;

            string title = silent
                ? "Host silent — Boscali Summer required on host"
                : !isOnline
                    ? "Local station offline"
                    : host
                        ? "Local station online (Host)"
                        : "Local station online (Client)";
            string sub = silent
                ? "Local map marks only · remote stations unavailable"
                : !isOnline
                    ? "Waiting for network link · connected pilots appear here with mute controls"
                    : "Connected pilots appear here with mute controls";

            AvText.Set(headline, title);
            AvText.Set(detail, sub);
            styledGen = -1;
            Restyle();
        }

        public override float Measure(float width)
        {
            float textW = Mathf.Max(80f, width - 2f * PadX - DotSize - TextGap);
            float h = 18f + 2f + AvText.Height(detail, textW);
            return Mathf.Max(54f, h + 2f * PadY);
        }

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float tx = PadX + DotSize + TextGap;
            float textW = Mathf.Max(80f, s.W - tx - PadX);
            float dh = AvText.Height(detail, textW);
            float contentH = 18f + 2f + dh;
            float top = (s.H - contentH) * 0.5f;
            AvLay.Place(dot.rectTransform, PadX, top + (18f - DotSize) * 0.5f, DotSize, DotSize);
            AvLay.Place(headline.rectTransform, tx, top, textW, 18f);
            AvLay.Place(detail.rectTransform, tx, top + 20f, textW, dh);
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
