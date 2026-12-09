using UnityEngine;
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
    private AvControl[] pingButtons;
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
        for (int i = 0; i < keys.Length; i++) keys[i] = "INK · " + CommsCatalog.Pens[i].Name;
        return keys;
    }

    private static string[] BuildLineKeys()
    {
        var keys = new string[CommsCatalog.PenWidthNames.Length];
        for (int i = 0; i < keys.Length; i++) keys[i] = "LINE · " + CommsCatalog.PenWidthNames[i];
        return keys;
    }

    private static string[] BuildPingCaptions()
    {
        var captions = new string[CommsCatalog.Pings.Length];
        for (int i = 0; i < captions.Length; i++) captions[i] = "ARMED · PING · " + CommsCatalog.Pings[i].Code;
        return captions;
    }

    private AvPart[] BuildMapPage(AvFlow p)
    {
        shownTool = (CommsTool)255;
        shownPingKind = shownPenInk = shownPenWidth = -1;

        AvCard plotCard = p.Add(new AvCard(p.Content, p.Ticker, p.Inner, "TACTICAL PLOT & DRAWING"));
        AvFlow pf = plotCard.Flow;
        plotSection = pf.Section(AvIcon.Pencil, "PLOT", "MAP FREE");
        var deck = pf.Add(new AvButtonGrid(pf.Content, 4));
        toolButtons = new AvControl[ToolRow.Length + 2];
        for (int i = 0; i < ToolRow.Length; i++)
        {
            CommsTool tool = ToolRow[i];
            toolButtons[i] = deck.Add(new AvControl.Spec(ToolLabel(tool), () => comms.ToggleTool(tool), AvButtonStyle.Default, ToolIcons[i]));
            toolButtons[i].Help = ToolTips[i];
        }
        toolButtons[ToolRow.Length] = deck.Add(new AvControl.Spec("UNDO", () => comms.Undo(), AvButtonStyle.Quiet, AvIcon.ArrowBackUp));
        toolButtons[ToolRow.Length].Help = "Undo: take back your most recent mark.";
        toolButtons[ToolRow.Length + 1] = deck.Add(new AvControl.Spec("TOOL OFF", () =>
        {
            comms.SetTool(CommsTool.None);
            comms.ClearMeasure();
        }, AvButtonStyle.Quiet, AvIcon.X), span: 2);
        toolButtons[ToolRow.Length + 1].Help = "Tool off: give the map back its normal clicks. ESC does the same.";

        var inks = new Color[CommsCatalog.Pens.Length];
        for (int i = 0; i < inks.Length; i++) inks[i] = CommsMesh.Ink(i);
        penRow = pf.Add(new InkDeck(pf.Content, inks, ink => comms.PenInk = ink,
            CommsCatalog.PenWidthNames, w => comms.PenWidth = w));
        for (int i = 0; i < penRow.Swatches.Length; i++)
            penRow.Swatches[i].Help = CommsCatalog.Pens[i].Name + " ink, for the pen and the shapes.";
        for (int i = 0; i < penRow.Widths.Length; i++) penRow.Widths[i].Help = "Stroke width for the pen and shapes. " + HoldHint();

        AvCard markCard = p.Add(new AvCard(p.Content, p.Ticker, p.Inner, "MAP MARKERS & TEXT"));
        AvFlow mf = markCard.Flow;
        mf.Section(AvIcon.MapPin, "MARKERS", "RIGHT-CLICK THE MAP");
        var pingGrid = mf.Add(new AvButtonGrid(mf.Content, 3));
        pingButtons = new AvControl[CommsCatalog.PalettePings];
        for (int i = 0; i < pingButtons.Length; i++)
        {
            int kind = i;
            PingKind ping = CommsCatalog.Pings[i];
            pingButtons[i] = pingGrid.Add(new AvControl.Spec(ping.Code, () =>
            {
                comms.PingKind = kind;
                comms.SetTool(CommsTool.Ping);
            }, ToneStyle(ping.Tone), PingIcons[i]));
            pingButtons[i].Help = ping.Code + " ping: " + ping.Phrase + ". Pick it, then right-click the map.";
        }

        labelField = new AvField(mf.Content, "TEXT: FARP HERE, CAP EAST…", CommsText.MaxLabel, _ => ArmLabel());
        Tip(labelField, "Words for the map, up to " + CommsText.MaxLabel + " characters. Press PLACE, then right-click where they go.");
        var placeRow = new AvButtons(mf.Content, new[] { new AvControl.Spec("PLACE", ArmLabel, AvButtonStyle.Primary, AvIcon.MapPin) });
        placeRow.Controls[0].Help = "Arm the text label, then right-click the map where it belongs.";
        mf.Row(labelField, placeRow);

        var clearRow = new AvButtons(mf.Content,
            new[]
            {
                new AvControl.Spec("CLEAR MY MARKS", () => comms.ClearMine(), AvButtonStyle.Quiet, AvIcon.Eraser),
                new AvControl.Spec("CLEAR ALL MARKS", () => comms.ClearAll(), AvButtonStyle.Danger, AvIcon.Eraser),
            });
        clearAllButton = clearRow.Controls[1];
        clearRow.Controls[0].Help = "Clear yours: remove everything you have put on the map.";
        clearAllButton.Help = "Clear all (host only): wipe every mark from the shared map.";
        mf.Add(clearRow);
        return new AvPart[] { plotCard, markCard };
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
        for (int i = 0; i < pingButtons.Length; i++)
            pingButtons[i].Latched = pingKind == i && tool == CommsTool.Ping;
        for (int i = 0; i < penRow.Swatches.Length; i++) penRow.Swatches[i].Selected = penInk == i;
        for (int i = 0; i < penRow.Widths.Length; i++) penRow.Widths[i].Latched = penWidth == i;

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
                CommsCatalog.ValidPen(penInk) ? InkKeys[penInk] : "INK · —",
                CommsCatalog.ValidWidth(penWidth) ? LineKeys[penWidth] : "LINE · —");
        }

        clearAllButton.Interactable = comms.IsHost;
    }

    private static string ToolCaption(CommsTool tool, int pingKind)
    {
        switch (tool)
        {
            case CommsTool.None: return "MAP FREE";
            case CommsTool.Ping: return CommsCatalog.ValidPing(pingKind) ? PingCaptions[pingKind] : "ARMED · PING";
            case CommsTool.Pen: return "ARMED · PEN";
            case CommsTool.Line: return "ARMED · LINE";
            case CommsTool.Arrow: return "ARMED · ARROW";
            case CommsTool.Circle: return "ARMED · CIRCLE";
            case CommsTool.Box: return "ARMED · BOX";
            case CommsTool.Label: return "ARMED · TEXT";
            case CommsTool.Eraser: return "ARMED · ERASER";
            case CommsTool.Measure: return "ARMED · MEASURE";
            default: return "MAP FREE";
        }
    }

    private static AvButtonStyle ToneStyle(CommsTone tone) => tone == CommsTone.Danger ? AvButtonStyle.Danger : AvButtonStyle.Default;

    private string HoldHint()
    {
        KeyCode hold = settings.DrawHoldKey.Value;
        string draw = hold == KeyCode.None ? "" : "Hold " + KeyName(hold) + " and drag on the map to draw at any time. ";
        return draw + "Marks fade on their own; the host sets how long they last.";
    }

    private static string ToolLabel(CommsTool tool)
    {
        switch (tool)
        {
            case CommsTool.Ping: return "PING";
            case CommsTool.Pen: return "PEN";
            case CommsTool.Line: return "LINE";
            case CommsTool.Arrow: return "ARROW";
            case CommsTool.Circle: return "CIRCLE";
            case CommsTool.Box: return "BOX";
            case CommsTool.Label: return "TEXT";
            case CommsTool.Eraser: return "ERASE";
            case CommsTool.Measure: return "RULER";
            default: return string.Empty;
        }
    }
}
