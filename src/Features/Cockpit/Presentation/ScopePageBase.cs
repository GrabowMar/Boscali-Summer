using System;
using static BoscaliSummer.Core.Ui.ScopeTone;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;

namespace BoscaliSummer.Features.Cockpit.Presentation;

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

/// <summary>
/// The contract every HUD scope page fulfils: poll its data, give title, headline and idle text, paint itself, and
/// optionally add a strip, gauges or override a warning lamp.
/// </summary>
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

    public virtual void Paint(ScopeCanvas g, in PagePaint p) { }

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

internal static class ScopePages
{
    public static ScopePageBase[] Create() => new ScopePageBase[CuePriority.PageCount]
    {
        new ThreatPage(), new ShotPage(), null, new ApproachPage(), new WingPage(),
        new StrikePage(), new DockPage(), new ObjectivePage(), new SystemsPage(), null,
    };
}

internal static class ScopeShapes
{
    public const int JetPoints = 28;

    public static readonly float[] JetHalf =
    {
        0f, -1f, 0.045f, -0.9f, 0.085f, -0.66f, 0.11f, -0.42f, 0.14f, -0.22f, 0.76f, 0.2f, 0.78f, 0.33f, 0.7f, 0.4f,
        0.24f, 0.36f, 0.25f, 0.6f, 0.5f, 0.82f, 0.52f, 0.93f, 0.24f, 0.91f, 0.14f, 1f, 0f, 0.96f,
    };

    public static readonly float[] Jet = BuildJet();

    public static readonly float[] Chevron = { 0f, -1f, 0.62f, 0.7f, 0f, 0.3f, -0.62f, 0.7f };

    public static readonly float[] Diamond = { 0f, -1f, 1f, 0f, 0f, 1f, -1f, 0f };

    public static readonly float[] Triangle = { 0f, -1f, 0.8f, 0.6f, -0.8f, 0.6f };

    private static float[] BuildJet()
    {
        float[] full = new float[JetPoints * 2];
        for (int i = 0; i < 30; i++) full[i] = JetHalf[i];
        int at = 15;
        for (int i = 13; i >= 1; i--)
        {
            full[2 * at] = -JetHalf[2 * i];
            full[2 * at + 1] = JetHalf[2 * i + 1];
            at++;
        }
        return full;
    }
}

internal static class GaugePainter
{
    public static void Glyph(ScopeCanvas g, in GaugeSpec s, float cx, float cy, float r, float alpha = 1f)
    {
        ScopeTone tone = s.Tone == Dim ? Ink : s.Tone, fig = tone == Amber || tone == Red ? tone : Hi;
        float v = Scalar.Clamp01(s.Value);
        switch (s.Kind)
        {
            case GaugeKind.Arc:
                g.Arc(cx, cy, r, 225f, 135f, Faint, alpha, 1f);
                if (v > 0.005f) g.Arc(cx, cy, r, 225f, 225f + 270f * v, fig, alpha, 2f);
                break;
            case GaugeKind.Ring when s.TickCount > 1:

                int segs = s.TickCount, litSeg = (int)System.Math.Round(v * segs);
                for (int i = 0; i < segs; i++)
                {
                    float a0 = i * 360f / segs + 9f, a1 = (i + 1) * 360f / segs - 9f;
                    g.Arc(cx, cy, r, a0, a1, i >= litSeg ? Faint : i == litSeg - 1 ? fig : tone, alpha, i >= litSeg ? 1f : 2f);
                }
                break;
            case GaugeKind.Ring:
                g.Ring(cx, cy, r, Faint, alpha, 1f);
                if (v > 0.005f) g.Arc(cx, cy, r, 0f, 360f * v - 0.01f, v >= 1f ? Hi : tone, alpha, 2f);
                break;
            case GaugeKind.Needle:
                g.Ring(cx, cy, r, Faint, alpha, 1f);
                ScopeCanvas.Polar(s.Angle, r - 1f, out float tx, out float ty);
                ScopeCanvas.Polar(s.Angle + 180f, 2f, out float bx, out float by);
                g.Line(cx + bx, cy + by, cx + tx, cy + ty, tone, alpha, 2f);
                break;
            case GaugeKind.Bars:
                int lit = (int)(v * 4f + 0.5f);
                for (int i = 0; i < 4; i++)
                {
                    float h = 3f + i * 3f, x = cx - r + 1f + i * 4f;
                    if (i < lit) g.Fill(x, cy + r - h, 3f, h, tone, alpha);
                    else g.Fill(x, cy + r - 1f, 3f, 1f, Faint, alpha);
                }
                break;
            case GaugeKind.Bar:
                g.Bar(cx - r, cy - 1f, r * 2f, 3f, v, tone);
                for (int i = 0; i < s.TickCount && s.Ticks != null && i < s.Ticks.Length; i++)
                    g.Fill((float)System.Math.Round(cx - r + r * 2f * Scalar.Clamp01(s.Ticks[i])), cy - 1f, 1f, 3f, s.TickTone, alpha);
                break;
            default:
                g.Line(cx - r, cy, cx + r, cy, Faint, alpha, 1f, 3f, 2f);
                g.Chevron(cx - r + r * 2f * (v * 3f % 1f), cy, 90f, 3f, tone, true, alpha);
                break;
        }
    }
}
