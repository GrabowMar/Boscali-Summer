using UnityEngine;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.CockpitControls.Presentation
{
    internal sealed class MenuPalette
    {
        private static MenuPalette cached, cachedDim;
        private static Color cachedInk, cachedWarn, cachedAlert, cachedReady;
        private static int frame = -1, generation = -1;

        public readonly Rgba Ink, InkHi, Ink2, InkDim, Hair, Txt, OnInk, OnInk2, Line, Plate, PlateHi, Panel, Scrim,
            Amber, Red, Ready, Casing, Hub, Glow, Flash, FocusFill, DangerFill, DangerArmedFill, PillBg;

        private MenuPalette(Color ink, Color warn, Color alert, Color ready, float dim)
        {
            Color inkHi = Scale(ink, 0.99f / Mathf.Max(0.001f, Mathf.Max(ink.r, Mathf.Max(ink.g, ink.b))));
            Ink = Rgb(ink, dim); InkHi = Rgb(inkHi, 1f); Ink2 = Rgb(AvInk.Dim, dim);
            InkDim = Rgb(AvInk.Muted, 1f);
            Hair = Rgb(AvInk.Hairline, 1f).WithAlpha(0.45f);
            Txt = Rgb(AvInk.Ink, dim);

            OnInk = Rgb(AvInk.Ground, 1f);
            OnInk2 = new Rgba(OnInk.R + (inkHi.r - OnInk.R) * 0.15f, OnInk.G + (inkHi.g - OnInk.G) * 0.15f, OnInk.B + (inkHi.b - OnInk.B) * 0.15f);
            Line = Rgb(AvInk.Frame, dim).WithAlpha(0.75f);
            Plate = Rgb(AvInk.Surface, 1f); PlateHi = Rgb(AvInk.Raised, 1f);

            Panel = Plate.WithAlpha(0.93f);
            Scrim = Rgb(AvInk.Ground, 1f).WithAlpha(0.38f);
            Amber = Rgb(warn, 1f); Red = Rgb(alert, 1f); Ready = Rgb(ready, 1f);
            Casing = Rgb(AvInk.Ground, 1f).WithAlpha(0.92f);
            Hub = Rgb(AvInk.Ground, 1f).WithAlpha(0.96f);
            Glow = Rgb(inkHi, 1f).WithAlpha(0.35f);
            Flash = Rgb(AvInk.Ink, 1f);
            FocusFill = InkHi.WithAlpha(0.16f);
            DangerFill = Red.WithAlpha(0.14f);
            DangerArmedFill = Red.WithAlpha(0.30f);
            PillBg = Rgb(AvInk.Inert, 1f).WithAlpha(0.90f);
        }

        public static MenuPalette Get(bool dimmed = false)
        {
            if (frame != Time.frameCount || cached == null || generation != AvStyleHost.FuiGeneration)
            {
                frame = Time.frameCount;
                Color ink = AvInk.Select, warn = AvInk.State(AvState.Caution), alert = AvInk.State(AvState.Danger), ready = AvInk.State(AvState.Ready);
                if (cached == null || generation != AvStyleHost.FuiGeneration || ink != cachedInk || warn != cachedWarn || alert != cachedAlert || ready != cachedReady)
                {
                    generation = AvStyleHost.FuiGeneration;
                    cachedInk = ink; cachedWarn = warn; cachedAlert = alert; cachedReady = ready;
                    cached = new MenuPalette(ink, warn, alert, ready, 1f);
                    cachedDim = new MenuPalette(ink, warn, alert, ready, 0.78f);
                }
            }
            return dimmed ? cachedDim : cached;
        }

        public static Color ToColor(Rgba c) => new Color(c.R, c.G, c.B, c.A);

        private static Rgba Rgb(Color c, float scale) => new Rgba(c.r * scale, c.g * scale, c.b * scale, 1f);

        private static Color Scale(Color c, float k) => new Color(Mathf.Min(1f, c.r * k), Mathf.Min(1f, c.g * k), Mathf.Min(1f, c.b * k), 1f);

        public Rgba Fade(Rgba c, float opacity) =>
            new Rgba(Plate.R + (c.R - Plate.R) * opacity, Plate.G + (c.G - Plate.G) * opacity, Plate.B + (c.B - Plate.B) * opacity, 1f);
    }
}
