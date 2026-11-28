using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Hud.Domain.Scope
{
    internal readonly struct ScopePalette
    {
        public static readonly Rgba PlateColor = new Rgba(0.043f, 0.110f, 0.157f), BgColor = new Rgba(0.020f, 0.051f, 0.078f);

        public const float HiLift = HudInk.HiLift;

        private readonly Rgba ink, hi, dim, amber, red;

        public ScopePalette(Rgba ink, Rgba amber, Rgba red)
        {
            this.ink = ink.WithAlpha(1f);
            this.amber = amber.WithAlpha(1f);
            this.red = red.WithAlpha(1f);
            hi = HudInk.Hi(this.ink);
            dim = HudInk.Dim(this.ink);
        }

        public Rgba Of(ScopeTone tone, float alpha = 1f)
        {
            Rgba c;
            switch (tone)
            {
                case ScopeTone.Hi: c = hi; break;
                case ScopeTone.Dim:
                case ScopeTone.Faint: c = dim; break;
                case ScopeTone.Amber: c = amber; break;
                case ScopeTone.Red: c = red; break;
                case ScopeTone.Plate: c = PlateColor; break;
                case ScopeTone.Bg: c = BgColor; break;
                case ScopeTone.White: c = new Rgba(1f, 1f, 1f); break;
                default: c = ink; break;
            }
            return alpha >= 1f ? c : c.WithAlpha(c.A * (alpha < 0f ? 0f : alpha));
        }
    }
}
