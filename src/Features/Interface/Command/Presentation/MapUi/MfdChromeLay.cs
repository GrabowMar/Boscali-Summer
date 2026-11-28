using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.MapUi
{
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
}
