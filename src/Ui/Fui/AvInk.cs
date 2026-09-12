using UnityEngine;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Ui.Fui
{
    public static class AvInk
    {
        public static Color Ink => AvStyleHost.FuiColor("ink", AvTheme.TextPrimary);
        public static Color Dim => AvStyleHost.FuiColor("ink-dim", AvTheme.Dim);
        public static Color Muted => AvStyleHost.FuiColor("ink-muted", AvTheme.Disabled);
        public static Color Hairline => AvStyleHost.FuiColor("hairline", AvTheme.Hairline);
        public static Color Frame => AvStyleHost.FuiColor("frame", AvTheme.Frame);
        public static Color Select => AvStyleHost.FuiColor("select", AvTheme.Accent);
        public static Color Friendly => AvStyleHost.FuiColor("friendly", AvTheme.Friendly);
        public static Color Hostile => AvStyleHost.FuiColor("hostile", AvTheme.Hostile);
        public static Color Inert => AvStyleHost.FuiColor("surface-inert", AvTheme.SurfaceInert);
        public static Color Raised => AvStyleHost.FuiColor("surface-raised", AvTheme.SurfaceRaised);
        public static Color Surface => AvStyleHost.FuiColor("surface", AvTheme.Surface);
        public static Color Ground => AvStyleHost.FuiColor("ground", AvTheme.Ground);
        public static Color Key => AvStyleHost.FuiColor("key", AvTheme.RailInfo);

        public static Color Effort => AvStyleHost.FuiColor("effort", AvTheme.RailCaution);

        public static Color State(AvState s)
        {
            switch (s)
            {
                case AvState.Ready: return AvStyleHost.FuiColor("ready", AvTheme.RailReady);
                case AvState.Caution: return AvStyleHost.FuiColor("caution", AvTheme.RailCaution);
                case AvState.Danger: return AvStyleHost.FuiColor("danger", AvTheme.RailDanger);
                case AvState.Info: return AvStyleHost.FuiColor("info", AvTheme.RailInfo);
                default: return AvStyleHost.FuiColor("inert", AvTheme.RailInert).WithAlpha(1f);
            }
        }
    }
}
