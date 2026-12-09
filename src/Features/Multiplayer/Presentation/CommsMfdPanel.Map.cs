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

internal sealed partial class CommsMfdPanel
{
    private static readonly CommsTool[] ToolRow =
    {
        CommsTool.Ping, CommsTool.Pen, CommsTool.Line, CommsTool.Arrow, CommsTool.Circle, CommsTool.Box,
        CommsTool.Label, CommsTool.Eraser, CommsTool.Measure,
    };

    private static readonly AvIcon[] ToolIcons =
    {
        AvIcon.MapPin, AvIcon.Pencil, AvIcon.Line, AvIcon.ArrowUpRight, AvIcon.Circle, AvIcon.Square,
        AvIcon.Typography, AvIcon.Eraser, AvIcon.Ruler2,
    };

    private static readonly AvIcon[] PingIcons =
        { AvIcon.MapPin, AvIcon.AlertTriangle, AvIcon.Radar2, AvIcon.Target, AvIcon.Shield, AvIcon.Flag };

    private static readonly string[] ToolTips =
    {
        "Ping: right-click the map to drop the selected ping. Middle-click does the same without arming anything.",
        "Pen: right-drag on the map to draw freehand. Holding the draw key does this without opening COM.",
        "Line: right-drag from start to end.",
        "Arrow: right-drag from the tail to the tip — an attack axis or a route.",
        "Circle: right-drag from the centre out to the edge — a threat ring or a CAP station.",
        "Box: right-drag corner to corner — a kill box or an area to avoid.",
        "Text: type the words in the field below, press PLACE, then right-click the map where they belong.",
        "Erase: right-click one of your own marks to remove it (the host can erase any mark).",
        "Ruler: right-drag for range and true bearing. Only you see it.",
    };

    private static readonly string[] InkKeys = BuildInkKeys();
    private static readonly string[] LineKeys = BuildLineKeys();
    private static readonly string[] PingCaptions = BuildPingCaptions();

    private AvSection plotSection;
    private AvControl[] toolButtons;
    private PingGridPart pingGrid;
    private InkDeck penRow;
    private AvField labelField;
    private AvControl clearAllButton;
    private CommsTool shownTool = (CommsTool)255;
    private int shownPingKind = -1;
    private int shownPenInk = -1;
    private int shownPenWidth = -1;

    private static string[] BuildInkKeys()
    {
        var keys = new string[CommsCatalog.Pens.Length];
        for (int i = 0; i < keys.Length; i++) keys[i] = "Ink · " + CommsCatalog.Pens[i].Name;
        return keys;
    }

    private static string[] BuildLineKeys()
    {
        var keys = new string[CommsCatalog.PenWidthNames.Length];
        for (int i = 0; i < keys.Length; i++) keys[i] = "Line · " + CommsCatalog.PenWidthNames[i];
        return keys;
    }

    private static string[] BuildPingCaptions()
    {
        var captions = new string[CommsCatalog.Pings.Length];
        for (int i = 0; i < captions.Length; i++) captions[i] = "Armed · Ping · " + CommsCatalog.Pings[i].Code;
        return captions;
    }

    private AvPart[] BuildMapPage(AvFlow p)
    {
        shownTool = (CommsTool)255;
        shownPingKind = shownPenInk = shownPenWidth = -1;
        plotSection = p.Section(AvIcon.Pencil, "Draw", "map free");

        var drawCard = p.Add(new AvCard(p.Content, p.Ticker, p.Inner, brackets: false));
        AvFlow f = drawCard.Flow;

        var deck = f.Add(new AvButtonGrid(f.Content, 11, AvGridTokens.Row, 2f));
        toolButtons = new AvControl[ToolRow.Length + 2];
        for (int i = 0; i < ToolRow.Length; i++)
        {
            CommsTool tool = ToolRow[i];
            toolButtons[i] = deck.Add(new AvControl.Spec("", () => comms.ToggleTool(tool), AvButtonStyle.Default, ToolIcons[i]));
            toolButtons[i].SetGlyphSize(15f);
            toolButtons[i].SetRadius(0f);
            toolButtons[i].Help = ToolTips[i];
        }
        toolButtons[ToolRow.Length] = deck.Add(new AvControl.Spec("", () => comms.Undo(), AvButtonStyle.Quiet, AvIcon.ArrowBackUp));
        toolButtons[ToolRow.Length].SetGlyphSize(15f);
        toolButtons[ToolRow.Length].SetRadius(0f);
        toolButtons[ToolRow.Length].Help = "Undo: take back your most recent mark.";
        toolButtons[ToolRow.Length + 1] = deck.Add(new AvControl.Spec("", () =>
        {
            comms.SetTool(CommsTool.None);
            comms.ClearMeasure();
        }, AvButtonStyle.Quiet, AvIcon.X));
        toolButtons[ToolRow.Length + 1].SetGlyphSize(15f);
        toolButtons[ToolRow.Length + 1].SetRadius(0f);
        toolButtons[ToolRow.Length + 1].Help = "Tool off: give the map back its normal clicks. ESC does the same.";

        var inks = new Color[CommsCatalog.Pens.Length];
        for (int i = 0; i < inks.Length; i++) inks[i] = CommsMesh.Ink(i);
        penRow = f.Add(new InkDeck(f.Content, inks, ink => comms.PenInk = ink,
            CommsCatalog.PenWidthNames, w => comms.PenWidth = w));
        for (int i = 0; i < penRow.Swatches.Length; i++)
            penRow.Swatches[i].Help = CommsCatalog.Pens[i].Name + " ink, for the pen and the shapes.";
        for (int i = 0; i < penRow.Widths.Length; i++) penRow.Widths[i].Help = "Stroke width for the pen and shapes. " + HoldHint();

        labelField = new AvField(f.Content, "Label: FARP here, CAP east…", CommsText.MaxLabel, _ => ArmLabel());
        Tip(labelField, "Words for the map, up to " + CommsText.MaxLabel + " characters. Press PLACE, then right-click where they go.");
        AvControl placeBtn = AvControl.Make(f.Content, new AvControl.Spec("Place", ArmLabel, AvButtonStyle.Primary, AvIcon.MapPin));
        placeBtn.Help = "Arm the text label, then right-click the map where it belongs.";
        f.Add(new PlaceRowPart(f.Content, labelField, placeBtn));

        AvSection markers = p.Section(AvIcon.MapPin, "Ping marker", "right-click the map");
        pingGrid = p.Add(new PingGridPart(p.Content, CommsCatalog.PalettePings, kind =>
        {
            comms.PingKind = kind;
            comms.SetTool(CommsTool.Ping);
        }));

        var clearRow = new AvButtons(p.Content,
            new[]
            {
                new AvControl.Spec("Clear my marks", () => comms.ClearMine(), AvButtonStyle.Quiet, AvIcon.Eraser),
                new AvControl.Spec("Clear all marks", () => comms.ClearAll(), AvButtonStyle.Danger, AvIcon.Trash),
            });
        clearAllButton = clearRow.Controls[1];
        clearRow.Controls[0].Help = "Clear yours: remove everything you have put on the map.";
        clearAllButton.Help = "Clear all (host only): wipe every mark from the shared map.";
        p.Add(clearRow);
        return new AvPart[] { plotSection, drawCard, markers, pingGrid, clearRow };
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

        for (int i = 0; i < ToolRow.Length; i++) toolButtons[i].Latched = tool == ToolRow[i];
        if (pingGrid != null) pingGrid.SetSelected(tool == CommsTool.Ping ? pingKind : -1);
        for (int i = 0; i < penRow.Swatches.Length; i++) penRow.Swatches[i].Selected = penInk == i;
        penRow.SetWidth(penWidth);

        if (tool != shownTool || (tool == CommsTool.Ping && pingKind != shownPingKind))
        {
            shownTool = tool;
            shownPingKind = pingKind;
            plotSection.SetCaption(ToolCaption(tool, pingKind));
        }

        if (penInk != shownPenInk || penWidth != shownPenWidth)
        {
            shownPenInk = penInk;
            shownPenWidth = penWidth;
            penRow.SetKeys(
                CommsCatalog.ValidPen(penInk) ? InkKeys[penInk] : "Ink · —",
                CommsCatalog.ValidWidth(penWidth) ? LineKeys[penWidth] : "Line · —");
        }

        clearAllButton.Interactable = comms.IsHost;
    }

    private static string ToolCaption(CommsTool tool, int pingKind)
    {
        switch (tool)
        {
            case CommsTool.None: return "map free";
            case CommsTool.Ping: return CommsCatalog.ValidPing(pingKind) ? PingCaptions[pingKind] : "Armed · Ping";
            case CommsTool.Pen: return "Armed · Pen";
            case CommsTool.Line: return "Armed · Line";
            case CommsTool.Arrow: return "Armed · Arrow";
            case CommsTool.Circle: return "Armed · Circle";
            case CommsTool.Box: return "Armed · Box";
            case CommsTool.Label: return "Armed · Text";
            case CommsTool.Eraser: return "Armed · Eraser";
            case CommsTool.Measure: return "Armed · Ruler";
            default: return "map free";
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
        private const int Columns = 4;
        private const float CellH = 32f, Gap = 6f, IconSize = 14f;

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
                t.Label.fontSize = 12f;
                AvText.Fit(t.Label, false);

                AvHit hit = AvHit.On(t.Frame);
                hit.Refuses = true;
                hit.Hover = h => { t.Hover = h; PaintTile(t); };
                hit.Press = p => { t.Pressed = p; PaintTile(t); };
                hit.Click = e => { if (e.button == PointerEventData.InputButton.Left) onPick?.Invoke(idx); };
                AvHelpTip.Attach(t.Frame.gameObject,
                    ping.Code + " ping: " + ping.Phrase + ". Pick it, then right-click the map.", t.Label);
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
                AvLay.Place(t.Icon.rectTransform, 10f, (CellH - 16f) * 0.5f, 16f, 16f);
                AvLay.Place(t.Label.rectTransform, 28f, 0f, Mathf.Max(20f, w - 34f), CellH);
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
            t.Frame.Paint(back, Color.clear);
            t.Rail.color = t.Latched ? AvInk.Select : Color.clear;
            t.Label.color = AvStyleHost.Resolve(s.Color, AvTheme.TextPrimary);
            t.Icon.color = ToneIconColor(t.Tone);
        }
    }

    private string HoldHint()
    {
        KeyCode hold = settings.DrawHoldKey.Value;
        string draw = hold == KeyCode.None ? "" : "Hold " + KeyName(hold) + " and drag on the map to draw at any time. ";
        return draw + "Marks fade on their own; the host sets how long they last.";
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
            case CommsTool.Ping: return "Ping";
            case CommsTool.Pen: return "Pen";
            case CommsTool.Line: return "Line";
            case CommsTool.Arrow: return "Arrow";
            case CommsTool.Circle: return "Circle";
            case CommsTool.Box: return "Box";
            case CommsTool.Label: return "Text";
            case CommsTool.Eraser: return "Erase";
            case CommsTool.Measure: return "Ruler";
            default: return string.Empty;
        }
    }
}
