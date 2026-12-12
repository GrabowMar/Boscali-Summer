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
        plotSection = p.Section(AvIcon.Pencil, MfdStrings.Comms.Draw, string.Empty);
        if (settings != null) AvTip.Set(plotSection.Rect, HoldHint());

        var drawCard = p.Add(new AvCard(p.Content, p.Ticker, p.Inner, brackets: false));
        AvFlow f = drawCard.Flow;

        var deck = f.Add(new AvButtonGrid(f.Content, 3, AvGridTokens.Row, 4f, minColumnWidth: 88f));
        toolButtons = new AvControl[ToolRow.Length + 2];
        for (int i = 0; i < ToolRow.Length; i++)
        {
            CommsTool tool = ToolRow[i];
            toolButtons[i] = deck.Add(new AvControl.Spec(ToolLabel(tool), () => comms.ToggleTool(tool), AvButtonStyle.Default, ToolIcons[i]));
            toolButtons[i].SetGlyphSize(15f);
            toolButtons[i].SetRadius(0f);
            AvTip.Set(toolButtons[i].Rect, tool switch
            {
                CommsTool.Ping => "Right-click the map to place the selected marker.",
                CommsTool.Pen => "Hold the right mouse button and drag to draw.",
                CommsTool.Line => "Right-drag from the start to the end of the line.",
                CommsTool.Arrow => "Right-drag from the tail to the arrowhead.",
                CommsTool.Circle => "Right-drag from the center to the edge.",
                CommsTool.Box => "Right-drag from corner to corner.",
                CommsTool.Label => "Enter your label and right-click the map to place it.",
                CommsTool.Eraser => "Right-click a mark to erase it. Only the host can erase other players’ marks.",
                CommsTool.Measure => "Right-drag to measure distance and bearing. Only you see this line.",
                _ => null
            });
        }

        var inks = new Color[CommsCatalog.Pens.Length];
        for (int i = 0; i < inks.Length; i++) inks[i] = CommsMesh.Ink(i);
        penRow = f.Add(new InkDeck(f.Content, inks, ink => comms.PenInk = ink,
            CommsCatalog.PenWidthNames, w => comms.PenWidth = w));

        labelField = new AvField(f.Content, MfdStrings.Comms.LabelFarpHereCapEast, CommsText.MaxLabel, _ => ArmLabel());
        AvControl placeBtn = AvControl.Make(f.Content, new AvControl.Spec(MfdStrings.Comms.Place, ArmLabel, AvButtonStyle.Primary, AvIcon.MapPin));
        f.Add(new PlaceRowPart(f.Content, labelField, placeBtn));
        AvTip.Set(placeBtn.Rect, "Use your text as a label. Right-click the map to place it.");

        AvSection markers = p.Section(AvIcon.MapPin, MfdStrings.Comms.PingMarker, string.Empty);
        pingGrid = p.Add(new PingGridPart(p.Content, CommsCatalog.PalettePings, kind =>
        {
            comms.PingKind = kind;
            comms.SetTool(CommsTool.Ping);
        }));

        var clearRow = new AvButtons(p.Content,
            new[]
            {
                new AvControl.Spec(MfdStrings.Comms.Undo, () => comms.Undo(), AvButtonStyle.Quiet, AvIcon.ArrowBackUp),
                new AvControl.Spec(MfdStrings.Comms.EndDrawing, () =>
                {
                    comms.SetTool(CommsTool.None);
                    comms.ClearMeasure();
                }, AvButtonStyle.Quiet, AvIcon.X),
                new AvControl.Spec("Clear mine", () => comms.ClearMine(), AvButtonStyle.Quiet, AvIcon.Eraser),
                new AvControl.Spec("Clear all", () => comms.ClearAll(), AvButtonStyle.Danger, AvIcon.Trash),
            });
        toolButtons[ToolRow.Length] = clearRow.Controls[0];
        toolButtons[ToolRow.Length + 1] = clearRow.Controls[1];
        clearAllButton = clearRow.Controls[3];
        AvTip.Set(clearRow.Controls[0].Rect, "Undo your last map mark.");
        AvTip.Set(clearRow.Controls[1].Rect, "Stop drawing and clear your measurement.");
        AvTip.Set(clearRow.Controls[2].Rect, "Clear only the marks you placed.");
        AvTip.Set(clearAllButton.Rect, "Clear every player's marks. Only the host can do this.");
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
        private const float CellH = 36f, Gap = 4f, IconSize = 16f;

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
                AvTip.Set(t.Rect, "Select this marker, then right-click the map to place it.");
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
