using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

internal static class MfdChromeLay
{
    public static void Place(RectTransform target, Rect area)
    {
        target.anchorMin = target.anchorMax = new Vector2(0f, 1f);
        target.pivot = new Vector2(0f, 1f);
        target.anchoredPosition = new Vector2(area.x, area.y);
        target.sizeDelta = new Vector2(area.width, area.height);
        target.localScale = Vector3.one;
    }

    public static Image Rule(RectTransform parent, string name, Rect area, Color color)
    {
        Image img = AvLay.Solid(parent, name, color);
        Place(img.rectTransform, area);
        return img;
    }

    public static AvFrame Outline(RectTransform parent, string name, Rect area, Color color, AvChamfer chamfer, float stroke = 1f)
    {
        AvFrame frame = AvFrame.Add(parent, name, chamfer);
        Place(frame.rectTransform, area);
        frame.Fill = false;
        frame.Stroke = stroke;
        frame.StrokeColor = color;
        return frame;
    }

    public static AvFrame Panel(RectTransform parent, string name, Rect area, Color fill, Color stroke, AvChamfer chamfer, float strokeWidth = 1f)
    {
        AvFrame frame = AvFrame.Add(parent, name, chamfer);
        Place(frame.rectTransform, area);
        frame.Fill = true;
        frame.FillColor = fill;
        frame.Stroke = strokeWidth;
        frame.StrokeColor = stroke;
        return frame;
    }

    public static string TwoDigits(int value)
    {
        string s = AvNum.Fixed(value, 0);
        return s.Length < 2 ? "0" + s : s;
    }
}

internal static class MfdChromeIcon
{
    public static AvIcon For(string text)
    {
        string key = (text ?? "").ToUpperInvariant().Split(' ')[0];
        switch (key)
        {
            case "SEAD": case "EW": case "JAMMING": case "LASER": case "SENSOR": return AvIcon.Radar2;
            case "THEATER": case "FRONTAGE": case "STR": return AvIcon.Map2;
            case "CONTROL": case "SECTOR": return AvIcon.Scale;
            case "FRONT": case "FRONTLINE": return AvIcon.WaveSine;
            case "GRID": case "COORDINATES": case "LAYERS": return AvIcon.LayersSubtract;
            case "RECON": case "SURVEY": case "SCOUT": case "EYE": return AvIcon.Eye;
            case "REPAIR": case "ENGINEER": case "ENGINEERS": return AvIcon.Bolt;
            case "FRIENDLY": case "FORCES": case "BDF": case "PALA": case "SHIELD": case "FACTION": return AvIcon.Shield;
            case "ENEMY": case "HOSTILE": case "TARGETS": case "SELECTED": case "TARGET": return AvIcon.Target;
            case "RESET": return AvIcon.Refresh;
            case "CLEAR": case "HIDE": return AvIcon.X;
            case "LEDGER": case "VALUE": case "RESERVES": case "LOSSES": case "CHART": return AvIcon.ChartLine;
            case "FUNDS": case "FUND": case "CREDITS": case "RESOURCES": return AvIcon.Coins;
            case "PILOTS": case "PLAYERS": case "MANPOWER": case "SQD": case "SQUAD": case "PERSON": return AvIcon.UsersGroup;
            case "MORALE": case "GAUGE": return AvIcon.Gauge;
            case "NAV": case "ORDERS": return AvIcon.ArrowUpRight;
            case "HUD": case "MODE": case "SMALL": case "MEDIUM": case "LARGE": case "READABILITY": return AvIcon.Focus2;
            case "MISSION": case "OBJECTIVES": case "FLAG": return AvIcon.Flag;
            case "FILTERS": case "PRESETS": case "FILTER": return AvIcon.Filter;
            case "MAP": return AvIcon.Map2;
            case "RAD": case "RADIO": return AvIcon.Radio;
            case "COM": case "COMMS": case "CHAT": return AvIcon.Message2;
            case "ENV": case "WEATHER": return AvIcon.Cloud;
            case "SET": case "SETTINGS": case "CONFIG": return AvIcon.Settings;
            case "OPS": case "SUPPORT": case "AIRDROP": return AvIcon.Shield;
            case "PULSE": case "ACTIVITY": return AvIcon.Activity;
            case "DOT": return AvIcon.Circle;
            default: return AvIcon.None;
        }
    }
}
