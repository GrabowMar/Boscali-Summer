using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Multiplayer.Domain;
using BoscaliSummer.Features.Multiplayer.Runtime;

namespace BoscaliSummer.Features.Multiplayer.Presentation;

/// <summary>
/// The part of the Comms screen that builds the Board tab: ping kinds, team or all channel, drawing tools, pen colour and
/// width, label text, undo and clear buttons.
/// </summary>
internal sealed partial class CommsMfdPanel
{
    private static readonly CommsTool[] ToolRow =
    {
        CommsTool.Pen, CommsTool.Line, CommsTool.Arrow, CommsTool.Circle, CommsTool.Box,
        CommsTool.Eraser, CommsTool.Measure,
    };

    private static readonly AvIcon[] ToolIcons =
    {
        AvIcon.Pencil, AvIcon.Line, AvIcon.ArrowUpRight, AvIcon.Circle, AvIcon.Square,
        AvIcon.Eraser, AvIcon.Ruler2,
    };

    private static readonly AvIcon[] PingIcons =
        { AvIcon.MapPin, AvIcon.AlertTriangle, AvIcon.Radar2, AvIcon.Target, AvIcon.Shield, AvIcon.Flag };


    private static readonly string[] InkKeys = BuildInkKeys();
    private static readonly string[] LineKeys = BuildLineKeys();
    private static readonly string[] PingCaptions = BuildPingCaptions();

    private AvSection plotSection;
    private AvControl[] toolButtons;
    private AvControl toolOffButton;
    private PingGridPart pingGrid;
    private InkDeck penRow;
    private AvField labelField;
    private AvControl clearAllButton;
    private CommsTool shownTool = (CommsTool)255;
    private int shownPingKind = -1;
    private int shownPenInk = -1;
    private int shownPenWidth = -1;
    private int shownAllowDraw = -1;
    private int shownHasMeasure = -1;
    private int shownIsHost = -1;

    private void ResetMap()
    {
        plotSection = null;
        toolButtons = null;
        toolOffButton = null;
        pingGrid = null;
        penRow = null;
        labelField = null;
        clearAllButton = null;
        shownTool = (CommsTool)255;
        shownPingKind = shownPenInk = shownPenWidth = shownAllowDraw = shownHasMeasure = shownIsHost = -1;
    }

    private static string[] BuildInkKeys()
    {
        var keys = new string[CommsCatalog.Pens.Length];
        for (int i = 0; i < keys.Length; i++) keys[i] = MfdStrings.Comms.InkFormat(CommsCatalog.Pens[i].Name);
        return keys;
    }

    private static string[] BuildLineKeys()
    {
        var keys = new string[CommsCatalog.PenWidthNames.Length];
        for (int i = 0; i < keys.Length; i++) keys[i] = MfdStrings.Comms.LineFormat(CommsCatalog.PenWidthNames[i]);
        return keys;
    }

    private static string[] BuildPingCaptions()
    {
        var captions = new string[CommsCatalog.Pings.Length];
        for (int i = 0; i < captions.Length; i++) captions[i] = MfdStrings.Comms.ArmedPingFormat(CommsCatalog.Pings[i].Code);
        return captions;
    }

    private void BuildMapPage(AvFlow p)
    {
        shownTool = (CommsTool)255;
        shownPingKind = shownPenInk = shownPenWidth = shownAllowDraw = shownHasMeasure = shownIsHost = -1;
        plotSection = p.Section(AvIcon.MapPin, MfdStrings.Comms.PingMarker, string.Empty);
        if (settings != null) AvTip.Set(plotSection.Rect, HoldHint());

        audienceCard = p.Add(new CommsAudienceCard(p.Content, isAll =>
        {
            if (comms == null) return;
            bool wantAll = comms.Channel == CommsChannel.All;
            if (wantAll != isAll)
            {
                comms.ToggleChannel();
                RefreshSoon();
            }
        }));

        pingGrid = p.Add(new PingGridPart(p.Content, CommsCatalog.PalettePings, kind =>
        {
            comms.PingKind = kind;
            comms.SetTool(CommsTool.Ping);
        }));

        p.Section(AvIcon.Pencil, MfdStrings.Comms.SketchAndLabel, string.Empty);

        var deck = p.Add(new AvButtonGrid(p.Content, 4, AvGridTokens.RowDense, 4f, minColumnWidth: 78f));
        toolButtons = new AvControl[ToolRow.Length];
        for (int i = 0; i < ToolRow.Length; i++)
        {
            CommsTool tool = ToolRow[i];
            toolButtons[i] = deck.Add(new AvControl.Spec(ToolLabel(tool), () => comms.ToggleTool(tool), AvButtonStyle.Default, ToolIcons[i]));
            toolButtons[i].SetGlyphSize(14f);
            toolButtons[i].SetRadius(0f);
            AvTip.Set(toolButtons[i].Rect, tool switch
            {
                CommsTool.Pen => MfdStrings.Comms.PenTip,
                CommsTool.Line => MfdStrings.Comms.LineTip,
                CommsTool.Arrow => MfdStrings.Comms.ArrowTip,
                CommsTool.Circle => MfdStrings.Comms.CircleTip,
                CommsTool.Box => MfdStrings.Comms.BoxTip,
                CommsTool.Eraser => MfdStrings.Comms.EraserTip,
                CommsTool.Measure => MfdStrings.Comms.MeasureTip,
                _ => null
            });
        }
        toolOffButton = deck.Add(new AvControl.Spec(MfdStrings.Comms.EndDrawing, () =>
        {
            comms.SetTool(CommsTool.None);
            comms.ClearMeasure();
        }, AvButtonStyle.Default, AvIcon.X));
        toolOffButton.SetGlyphSize(14f);
        toolOffButton.SetRadius(0f);
        AvTip.Set(toolOffButton.Rect, MfdStrings.Comms.EndDrawingTip);

        var inks = new Color[CommsCatalog.Pens.Length];
        for (int i = 0; i < inks.Length; i++) inks[i] = CommsMesh.Ink(i);
        penRow = p.Add(new InkDeck(p.Content, inks, ink => comms.PenInk = ink,
            CommsCatalog.PenWidthNames, w => comms.PenWidth = w, InkKeys, LineKeys));

        labelField = new AvField(p.Content, MfdStrings.Comms.LabelFarpHereCapEast, CommsText.MaxLabel, _ => ArmLabel());
        AvControl placeBtn = AvControl.Make(p.Content, new AvControl.Spec(MfdStrings.Comms.Place, ArmLabel, AvButtonStyle.Primary, AvIcon.MapPin));
        p.Add(new PlaceRowPart(p.Content, labelField, placeBtn));
        AvTip.Set(placeBtn.Rect, MfdStrings.Comms.PlaceTip);

        var clearRow = new AvButtons(p.Content,
            new[]
            {
                new AvControl.Spec(MfdStrings.Comms.Undo, () => comms.Undo(), AvButtonStyle.Default, AvIcon.ArrowBackUp),
                new AvControl.Spec(MfdStrings.Comms.ClearMine, () => comms.ClearMine(), AvButtonStyle.Default, AvIcon.Eraser),
                new AvControl.Spec(MfdStrings.Comms.ClearAll, () => comms.ClearAll(), AvButtonStyle.Danger, AvIcon.Trash),
            });
        clearAllButton = clearRow.Controls[2];
        AvTip.Set(clearRow.Controls[0].Rect, MfdStrings.Comms.UndoTip);
        AvTip.Set(clearRow.Controls[1].Rect, MfdStrings.Comms.ClearMineTip);
        AvTip.Set(clearAllButton.Rect, MfdStrings.Comms.ClearAllTip);
        p.Add(clearRow);
    }

    private void ArmLabel()
    {
        comms.LabelText = labelField != null ? labelField.Text : comms.LabelText;
        comms.SetTool(CommsTool.Label);
    }

    private void RefreshMap()
    {
        if (toolButtons == null || comms == null) return;
        CommsTool tool = comms.Tool;
        int pingKind = comms.PingKind;
        int penInk = comms.PenInk;
        int penWidth = comms.PenWidth;
        bool allowDraw = settings == null || settings.AllowDrawing.Value;
        int allowDrawFlag = allowDraw ? 1 : 0;
        int hasMeasureFlag = comms.HasMeasure ? 1 : 0;
        int isHostFlag = comms.IsHost ? 1 : 0;

        if (tool == shownTool && pingKind == shownPingKind && penInk == shownPenInk &&
            penWidth == shownPenWidth && allowDrawFlag == shownAllowDraw &&
            hasMeasureFlag == shownHasMeasure && isHostFlag == shownIsHost)
            return;

        for (int i = 0; i < ToolRow.Length; i++)
        {
            CommsTool t = ToolRow[i];
            bool drawBlocked = !allowDraw && CommsService.IsDrawTool(t) && t != CommsTool.Measure;
            toolButtons[i].Interactable = !drawBlocked;
            toolButtons[i].Latched = !drawBlocked && tool == t;
        }
        if (toolOffButton != null)
            toolOffButton.Interactable = tool != CommsTool.None || hasMeasureFlag != 0;
        if (pingGrid != null) pingGrid.SetSelected(tool == CommsTool.Ping ? pingKind : -1);
        penRow.SetInteractable(allowDraw);
        for (int i = 0; i < penRow.Swatches.Length; i++) penRow.Swatches[i].Selected = penInk == i;
        penRow.SetWidth(penWidth);

        if (tool != shownTool || (tool == CommsTool.Ping && pingKind != shownPingKind) || allowDrawFlag != shownAllowDraw)
        {
            string caption = tool == CommsTool.None && !allowDraw
                ? MfdStrings.Comms.DrawingDisabledByHost
                : ToolCaption(tool, pingKind);
            plotSection.SetCaption(caption);
        }

        if (penInk != shownPenInk || penWidth != shownPenWidth)
        {
            penRow.SetKeys(
                CommsCatalog.ValidPen(penInk) ? InkKeys[penInk] : MfdStrings.Comms.InkEmpty,
                CommsCatalog.ValidWidth(penWidth) ? LineKeys[penWidth] : MfdStrings.Comms.LineEmpty);
        }

        shownTool = tool;
        shownPingKind = pingKind;
        shownPenInk = penInk;
        shownPenWidth = penWidth;
        shownAllowDraw = allowDrawFlag;
        shownHasMeasure = hasMeasureFlag;
        shownIsHost = isHostFlag;

        clearAllButton.Interactable = isHostFlag != 0;
    }

    private static string ToolCaption(CommsTool tool, int pingKind)
    {
        switch (tool)
        {
            case CommsTool.None: return string.Empty;
            case CommsTool.Ping: return CommsCatalog.ValidPing(pingKind) ? PingCaptions[pingKind] : MfdStrings.Comms.ArmedPing;
            case CommsTool.Pen: return MfdStrings.Comms.ArmedPen;
            case CommsTool.Line: return MfdStrings.Comms.ArmedLine;
            case CommsTool.Arrow: return MfdStrings.Comms.ArmedArrow;
            case CommsTool.Circle: return MfdStrings.Comms.ArmedCircle;
            case CommsTool.Box: return MfdStrings.Comms.ArmedBox;
            case CommsTool.Label: return MfdStrings.Comms.ArmedText;
            case CommsTool.Eraser: return MfdStrings.Comms.ArmedEraser;
            case CommsTool.Measure: return MfdStrings.Comms.ArmedRuler;
            default: return MfdStrings.Comms.MapFree;
        }
    }

    private static Color ToneIconColor(CommsTone tone) => tone switch
    {
        CommsTone.Danger => AvInk.State(AvState.Danger),
        CommsTone.Caution => AvInk.State(AvState.Caution),
        CommsTone.Friendly => AvStyleHost.FuiColor("info", AvTheme.RailInfo),
        _ => AvInk.Ink,
    };

    // Neutral s3 ping marker buttons with semantic colored icons (no danger red border).
    private sealed class PingGridPart : AvPart
    {
        private const int Columns = 3;
        private const float CellH = 30f, Gap = 4f, IconSize = 15f;

        private sealed class Tile
        {
            public RectTransform Rect;
            public AvFrame Frame;
            public Image Rail;
            public TMP_Text Icon, Label;
            public CommsTone Tone;
            public bool Hover, Pressed, Latched;
        }

        private readonly Tile[] tiles;
        private int selected = -1;

        public PingGridPart(RectTransform parent, int count, Action<int> onPick)
        {
            Rect = AvLay.Child(parent, "PingGrid");
            tiles = new Tile[count];
            for (int i = 0; i < count; i++)
            {
                int idx = i;
                PingKind ping = CommsCatalog.Pings[i];
                var t = new Tile
                {
                    Rect = AvLay.Child(Rect, "Ping " + ping.Code),
                    Tone = ping.Tone,
                };
                t.Frame = AvFrame.Add(t.Rect, "Frame", default);
                t.Frame.Radius = 0f;
                t.Frame.Stroke = 0f;
                t.Frame.Bracket = 0f;
                AvLay.Fill(t.Frame.rectTransform);
                t.Rail = AvLay.Solid(t.Rect, "Rail", Color.clear);
                t.Icon = AvIcons.Make(t.Rect, PingIcons[i], IconSize, Color.white);
                t.Label = AvText.Make(t.Rect, "Label", AvTextRole.Label, ping.Code, TextAlignmentOptions.MidlineLeft);
                AvTip.Set(t.Rect, MfdStrings.Comms.PingTileTipCode(ping.Code));
                AvText.Fit(t.Label, false);

                AvHit hit = AvHit.On(t.Frame);
                hit.Refuses = true;
                hit.Hover = h => { t.Hover = h; PaintTile(t); };
                hit.Press = p => { t.Pressed = p; PaintTile(t); };
                hit.Click = e => { if (e.button == PointerEventData.InputButton.Left) onPick?.Invoke(idx); };
                tiles[i] = t;
            }
            Restyle();
        }

        public void SetSelected(int index)
        {
            if (selected == index) return;
            selected = index;
            for (int i = 0; i < tiles.Length; i++)
            {
                bool on = i == selected;
                if (tiles[i].Latched == on) continue;
                tiles[i].Latched = on;
                PaintTile(tiles[i]);
            }
        }

        public override float Measure(float width)
        {
            int rows = Mathf.CeilToInt(tiles.Length / (float)Columns);
            return rows <= 0 ? 0f : rows * CellH + (rows - 1) * Gap;
        }

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float w = AvFlowMath.ColumnWidth(s.W, Columns, Gap);
            for (int i = 0; i < tiles.Length; i++)
            {
                int col = i % Columns;
                int row = i / Columns;
                Tile t = tiles[i];
                AvLay.Place(t.Rect, col * (w + Gap), row * (CellH + Gap), w, CellH);
                AvLay.Place(t.Rail.rectTransform, 0f, CellH - 2f, w, 2f);
                AvLay.Place(t.Icon.rectTransform, 12f, (CellH - IconSize) * 0.5f, IconSize, IconSize);
                AvLay.Place(t.Label.rectTransform, 36f, 0f, Mathf.Max(20f, w - 44f), CellH);
            }
        }

        public override void Restyle()
        {
            for (int i = 0; i < tiles.Length; i++) PaintTile(tiles[i]);
        }

        private static void PaintTile(Tile t)
        {
            string state = t.Pressed ? "pressed" : t.Latched ? "latched" : t.Hover ? "hover" : null;
            AvStyle s = AvStyleHost.FuiStyle("control", state);
            Color back = AvStyleHost.Resolve(s.Background, AvTheme.SurfaceRaised);
            float nextStroke = t.Latched || t.Hover || t.Pressed ? 1f : 0f;
            bool strokeChanged = !Mathf.Approximately(t.Frame.Stroke, nextStroke);
            t.Frame.Stroke = nextStroke;
            Color edge = t.Latched ? AvInk.Select : t.Hover || t.Pressed ? AvInk.Frame : Color.clear;
            t.Frame.Paint(back, edge);
            if (strokeChanged) t.Frame.SetVerticesDirty();
            t.Rail.color = t.Latched ? AvInk.Select : Color.clear;
            t.Label.color = AvStyleHost.Resolve(s.Color, AvTheme.TextPrimary);
            t.Icon.color = ToneIconColor(t.Tone);
        }
    }

    private string HoldHint()
    {
        KeyCode hold = settings.DrawHoldKey.Value;
        string draw = hold == KeyCode.None ? string.Empty : MfdStrings.Comms.HoldToDrawPrefix(KeyName(hold));
        return draw + MfdStrings.Comms.MarksFadeHint;
    }

    private sealed class PlaceRowPart : AvPart
    {
        private const float BtnW = 108f, Gap = 8f, H = 32f;
        private readonly AvField field;
        private readonly AvControl button;

        public PlaceRowPart(RectTransform parent, AvField field, AvControl button)
        {
            this.field = field;
            this.button = button;
            Rect = AvLay.Child(parent, "PlaceRow");
            field.Rect.SetParent(Rect, false);
            button.Rect.SetParent(Rect, false);
        }

        public override float Measure(float width) => H;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float bw = Mathf.Min(BtnW, s.W * 0.36f);
            float fw = Mathf.Max(80f, s.W - bw - Gap);
            field.Place(new AvSlot(0f, 0f, fw, s.H));
            AvLay.Place(button.Rect, fw + Gap, 0f, bw, s.H);
        }

        public override void Restyle()
        {
            field.Restyle();
            button.Restyle();
        }
    }

    private static string ToolLabel(CommsTool tool)
    {
        switch (tool)
        {
            case CommsTool.Ping: return MfdStrings.Comms.Ping;
            case CommsTool.Pen: return MfdStrings.Comms.Pen;
            case CommsTool.Line: return MfdStrings.Comms.Line;
            case CommsTool.Arrow: return MfdStrings.Comms.Arrow;
            case CommsTool.Circle: return MfdStrings.Comms.Circle;
            case CommsTool.Box: return MfdStrings.Comms.Box;
            case CommsTool.Label: return MfdStrings.Comms.Text;
            case CommsTool.Eraser: return MfdStrings.Comms.Erase;
            case CommsTool.Measure: return MfdStrings.Comms.Ruler;
            default: return string.Empty;
        }
    }
}
