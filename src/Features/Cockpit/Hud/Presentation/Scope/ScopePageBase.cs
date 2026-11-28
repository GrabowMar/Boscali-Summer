using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Hud.Presentation.Scope
{
    internal readonly struct ScopeEnv
    {
        public readonly float Now;
        public readonly AvUnits Units;

        public readonly Action<string, HudTone, string, string> Notice;

        public ScopeEnv(float now, AvUnits units, Action<string, HudTone, string, string> notice)
        {
            Now = now;
            Units = units;
            Notice = notice;
        }
    }

    internal readonly struct PagePaint
    {
        public readonly float W, H;

        public readonly bool Compact;

        public readonly float SafeTop;

        public readonly float Now;
        public readonly AvUnits Units;

        public PagePaint(float w, float h, bool compact, float safeTop, float now, AvUnits units)
        {
            W = w; H = h; Compact = compact; SafeTop = safeTop; Now = now; Units = units;
        }
    }

    internal struct ScopeHeadline
    {
        public string Text;
        public ScopeTone Tone;

        public bool Flash;
    }

    internal abstract class ScopePageBase
    {
        public abstract ScopePage Id { get; }

        public abstract string Title { get; }

        public virtual bool Ready => true;

        public abstract bool Poll(in ScopeEnv env);

        public virtual string IdleWord => "STANDBY";

        public virtual string IdleHint => "NO DATA";

        public virtual void PaintIdle(ScopeCanvas g, in PagePaint p)
        {
            g.Text(IdleWord, p.W / 2f, p.H / 2f - 14f, ScopeTone.Ink, 16f, ScopeAlign.Center, true);
            g.Text(IdleHint, p.W / 2f, p.H / 2f + 10f, ScopeTone.Dim, 12f, ScopeAlign.Center);
        }

        public virtual bool Fast => false;

        public virtual ScopeHeadline Headline() => default;

        public abstract void Paint(ScopeCanvas g, in PagePaint p);

        public virtual bool HasStrip => false;

        public virtual void PaintStrip(ScopeCanvas g, in PagePaint p) { }

        public virtual int Gauges(GaugeSpec[] into) => 0;

        public virtual string OwnedGauge => null;

        public virtual bool Lamp(string legend, out LampState state, out bool flash, out string text)
        {
            state = LampState.Dark;
            flash = false;
            text = null;
            return false;
        }
    }
}
