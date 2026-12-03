using System;

namespace BoscaliSummer.Features.CockpitControls.Domain.Menu
{
    internal readonly struct MenuHintParts
    {
        public MenuHintParts(string mode, string live, string back, bool warn) { Mode = mode; Live = live; Back = back; Warn = warn; }
        public string Mode { get; }
        public string Live { get; }
        public string Back { get; }

        public bool Warn { get; }
    }

    internal readonly struct MenuReadout
    {
        public MenuReadout(string title, string desc) { Title = title; Desc = desc; }
        public string Title { get; }
        public string Desc { get; }
    }

    internal static class MenuHint
    {
        public static string BackGlyph(MenuDevice d) => d == MenuDevice.Mouse ? "RMB" : d == MenuDevice.Pad ? "STICK" : "BKSP";

        public static string Press(MenuDevice d) => d == MenuDevice.Pad ? "PRESS" : d == MenuDevice.Mouse ? "CLICK" : "ENTER";

        public static string RowLabel(MenuRow r) => (r.Verb != null ? r.Verb + " " : "") + r.Label;

        public static string RootLine(MenuController c)
        {
            int count = c.Model != null ? c.Model.Categories.Count : 8;
            string keys = "1–" + Math.Min(9, count);
            if (c.Device == MenuDevice.Pad)
                return (c.PadSteps ? "HAT LEFT/RIGHT" : "STICK") + " · AIM CATEGORY · CANCEL CLOSE";
            if (c.Mode == MenuMode.Hold)
            {
                string rel = c.OpenKeyName.Length > 0 && c.OpenKeyName.Length <= 4 ? "RELEASE " + c.OpenKeyName : "RELEASE";
                return "POINT OR " + keys + " · " + rel + " LATCH · ESC CLOSE";
            }
            if (c.Recalled != null)
                return "CLICK OR " + keys + " · SPACE " + c.Recalled.Label + " · ESC CLOSE";
            return "CLICK OR " + keys + " · ESC CLOSE";
        }

        public static string DockFooter(MenuController c, out bool warn, out bool danger)
        {
            warn = false;
            danger = false;
            MenuRow row = c.FocusedRow;
            if (c.Hold != null)
            {
                danger = true;
                return "HOLDING " + c.Hold.Row.Label + " · RELEASE TO ARM";
            }
            if (c.Refusal != null)
            {
                warn = true;
                return c.Refusal;
            }
            if (row != null)
            {
                if (row == MenuRow.BackRow) return "BACK TO " + (c.Category != null ? c.Category.Label : "");
                if (row.IsBlocked) { warn = true; return row.BlockedText; }
                if (c.IsDangerArmed(row))
                {
                    danger = true;
                    return "ARMED · CLICK OR PRESS AGAIN NOW TO " + row.Label;
                }
                if (row.NeedsHold)
                {
                    warn = true;
                    return "CLICK TWICE OR HOLD 0.45S · " + row.Desc;
                }
                return row.Desc;
            }
            int n = Math.Min(c.Items.Count, c.Cap);
            string num = n > 1 ? "1–" + n : n == 1 ? "1" : "";
            if (c.Device == MenuDevice.Pad)
                return (c.PadSteps ? "HAT STEP · HAT UP" : "HOLD STICK") + " · RUN · CANCEL BACK";
            if (c.Device == MenuDevice.Key)
                return (num.Length > 0 ? "↑↓ ROW · " + num + " · " : "") + "←→ RING · BKSP BACK";
            return (num.Length > 0 ? "CLICK OR " + num + " · " : "CLICK · ") + "RMB BACK · ESC CLOSE";
        }

        public static MenuHintParts Parts(MenuController c)
        {
            bool hold = c.Mode == MenuMode.Hold, pad = c.Device == MenuDevice.Pad;
            bool warn = false, danger = false;
            string line = c.Cat < 0 ? RootLine(c) : DockFooter(c, out warn, out danger);
            string back = pad ? (c.Cat >= 0 ? "CANCEL · BACK" : "CANCEL · CLOSE")
                : BackGlyph(c.Device) + " BACK · ESC CLOSE";
            return new MenuHintParts(hold ? "HOLD" : "LATCHED", line, back, c.Cat >= 0 && (warn || danger));
        }

        public static string FooterLeft(MenuController c)
        {
            return c.Cat >= 0 ? DockFooter(c, out _, out _) : RootLine(c);
        }

        public static string FooterRight(MenuController c) => "";

        public static MenuReadout? Readout(MenuController c)
        {
            MenuRow row = c.FocusedRow;
            if (row == null) return null;
            if (row == MenuRow.BackRow) return new MenuReadout("BACK", "BACK TO " + (c.Category != null ? c.Category.Label : ""));
            return new MenuReadout(RowLabel(row), row.IsBlocked ? row.BlockedText : row.Desc);
        }

        public static string Crumb(MenuController c) => c.Sub != null ? c.Category.Crumb : "";

        public static string Title(MenuController c) => c.Sub != null ? c.Sub.Label : c.Category.Label;

        public static string Context(MenuController c)
        {
            MenuCategory cat = c.Category;
            if (cat == null || !cat.Available) return "";
            if (c.Sub == null) return cat.Context;
            if (c.Sub.Context != null) return c.Sub.ContextTail;
            int dot = cat.Context.LastIndexOf(" · ", StringComparison.Ordinal);
            return dot >= 0 ? cat.Context.Substring(dot + 3) : cat.Context;
        }
    }
}
