using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Chatter;
using BoscaliSummer.Features.Wing.Domain.Combat;
using BoscaliSummer.Features.Wing.Domain.Diagnostics;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Flight;
using BoscaliSummer.Features.Wing.Domain.Formation;
using BoscaliSummer.Features.Wing.Domain.Ground;
using BoscaliSummer.Features.Wing.Domain.Orders;
using BoscaliSummer.Features.Wing.Domain.Personnel;
using BoscaliSummer.Features.Wing.Domain.Plans;
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Domain.Ui;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;
using BoscaliSummer.Features.Wing.Runtime;
using BoscaliSummer.Features.Wing.Runtime.Chatter;
using BoscaliSummer.Features.Wing.Runtime.Personnel;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Wing.Presentation.Wmc
{
    internal static class WmcDraw
    {
        public static void Place(RectTransform t, Rect r) => AvLay.Place(t, r.x, -r.y, r.width, r.height);

        public static AvFrame FillFrame(RectTransform parent, AvChamfer chamfer = default)
        {
            AvFrame f = AvFrame.Add(parent, "Frame", chamfer);
            AvLay.Fill(f.rectTransform);
            return f;
        }

        public static AvFrame Panel(RectTransform parent, Rect r, Color fill)
        {
            AvFrame f = AvFrame.Add(parent, "Panel", default);
            Place(f.rectTransform, r);
            f.Paint(fill, Color.clear);
            f.raycastTarget = false;
            return f;
        }

        public static AvFrame Outline(RectTransform parent, Rect r, Color color)
        {
            AvFrame f = AvFrame.Add(parent, "Outline", default);
            Place(f.rectTransform, r);
            f.Fill = false;
            f.Paint(Color.clear, color);
            f.raycastTarget = false;
            return f;
        }

        public static void PaintCard(AvFrame frame, string classes, Color fill, bool brackets = false)
        {
            AvStyle c = AvStyleHost.FuiStyle(classes);
            frame.Paint(AvStyleHost.Resolve(c.Background, fill), AvStyleHost.Resolve(c.Border, AvTheme.Hairline));
            if (!brackets) return;
            frame.BracketColor = AvStyleHost.FuiFill("card-bracket", AvTheme.Frame);
            frame.SetVerticesDirty();
        }

        public static void PaintRow(AvFrame frame, AvStyle row) =>
            frame.Paint(AvStyleHost.Resolve(row.Background, AvTheme.SurfaceInert), row.Border.HasValue ? AvStyleHost.Resolve(row.Border, Color.clear) : Color.clear);

        public static TMP_Text Label(RectTransform parent, Rect r, string text, AvTextRole role, string classes, Color fallback,
            TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft)
        {
            TMP_Text t = AvText.Make(parent, "Label", role, text ?? "", align);
            t.enableWordWrapping = false;
            t.overflowMode = TextOverflowModes.Overflow;
            Place(t.rectTransform, r);
            t.color = AvStyleHost.FuiInk(classes, fallback);
            return t;
        }

        public static Color RailColor(string railClass)
        {
            switch (railClass)
            {
                case "ready":
                case "live": return AvInk.State(AvState.Ready);
                case "caution":
                case "armed":
                case "warn": return AvInk.State(AvState.Caution);
                case "danger": return AvInk.State(AvState.Danger);
                case "info": return AvInk.State(AvState.Info);
                default: return AvStyleHost.FuiColor("hairline", AvTheme.RailInert);
            }
        }
    }

    internal static class WmcKit
    {
        public static TMP_Text Text(RectTransform parent, Rect r, string classes, TextAlignmentOptions? align = null) =>
            WmcDraw.Label(parent, r, "", RoleFor(classes), classes, ColorFor(classes), align ?? TextAlignmentOptions.MidlineLeft);

        internal static AvTextRole RoleFor(string classes)
        {
            switch (classes)
            {
                case "section-title":
                case "section-title-note":
                case "metric-key":
                case "kv-key":
                    return AvTextRole.Label;
                case "row-name":
                    return AvTextRole.Label;
                case "kv-value":
                    return AvTextRole.DataStrong;
                default:
                    return AvTextRole.ProseSmall;
            }
        }

        internal static Color ColorFor(string classes)
        {
            switch (classes)
            {
                case "section-title":
                case "section-title-note":
                    return AvTheme.RailInfo;
                case "metric-key":
                case "kv-key":
                    return AvTheme.Dim;
                case "row-name":
                case "kv-value":
                    return AvTheme.TextPrimary;
                case "hint":
                    return AvTheme.Dim;
                default:
                    return AvTheme.Dim;
            }
        }

        public static Rect RectIn(RectTransform root, RectTransform target)
        {
            var corners = new Vector3[4];
            target.GetWorldCorners(corners);
            Vector3 tl = root.InverseTransformPoint(corners[1]);
            Rect r = root.rect;
            return new Rect(tl.x - r.xMin, tl.y - r.yMax, target.rect.width, target.rect.height);
        }
    }

    internal sealed class WmcPortrait
    {
        private Image image;
        private WingPilot shown;
        private int look = int.MinValue;
        private int faction = int.MinValue;
        private bool set;

        public static WmcPortrait Build(RectTransform p, Rect r)
        {
            AvFrame frame = WmcDraw.Panel(p, r, AvStyleHost.FuiColor("surface-inert", AvTheme.SurfaceInert));
            WmcDraw.Outline(p, r, AvStyleHost.FuiColor("frame", AvTheme.Frame));
            RectTransform go = AvLay.Child(frame.rectTransform, "Portrait");
            AvLay.Fill(go, 1f);
            var img = go.gameObject.AddComponent<Image>();
            img.color = Color.white;
            var w = new WmcPortrait { image = img };
            w.image.preserveAspect = true;
            w.image.raycastTarget = false;
            return w;
        }

        public void Set(WingPilot pilot)
        {
            int currentFaction = pilot != null && pilot.PortraitFaction >= 0 ? pilot.PortraitFaction : PortraitFactions.Local;
            if (set && ReferenceEquals(pilot, shown) && look == WingPilotRoster.LookVersion && faction == currentFaction) return;
            set = true;
            shown = pilot;
            look = WingPilotRoster.LookVersion;
            faction = currentFaction;
            image.sprite = PilotPortrait.For(pilot);
            image.enabled = image.sprite != null;
            image.color = pilot != null ? Color.white : Color.white.WithAlpha(0.3f);
        }
    }
}
