using System;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// The angle of attack below the game's speed block: how far the wing works, where the limiter stands and what lies beyond it.
/// While the limiter is overridden a dashed line ties the nose to where the aircraft really flies.
/// </summary>
internal sealed class AoaGauge
{
    private const float ArcX = -191f, ArcY = 167f, R = AoaHudMath.ArcRadius, Right = -206f, BarW = 74f, WordShare = 0.25f;

    private readonly char[] buf = new char[16];
    private GlassPen pen, tether;
    private AoaTelemetry t;
    private bool shown;
    private float nextPaint;

    public void Frame(bool want, BoardDeclutter declutter, float now)
    {
        shown = want && AircraftCapabilityState.Aoa.TryRead(out t) && t.Fitted;
        bool show = shown && AoaHudMath.ShowUnderDeclutter(declutter, t) && GlassMount.Ready(ref pen, "AngleOfAttack");
        if (pen != null && pen.Alive) pen.Show(show ? 1f : 0f);
        if (!show) { nextPaint = 0f; return; }
        if (now < nextPaint) return;
        nextPaint = now + 0.05f;

        float limit = AoaHudMath.SafeLimiter(t.LimiterDeg), ceiling = AoaHudMath.SafeCeiling(t.OverrideCeilingDeg, limit), critical = AoaHudMath.SafeCrit(t.AlphaCritDeg, limit);
        float alpha = float.IsFinite(t.AlphaDeg) ? t.AlphaDeg : 0f, share = AoaHudMath.AlphaToFraction(alpha, limit, ceiling);
        AoaHudTone level = AoaHudMath.ToneOf(t);
        ScopeTone tone = level == AoaHudTone.Alert ? ScopeTone.Red : level == AoaHudTone.Warning ? ScopeTone.Amber : ScopeTone.Ink;
        pen.Begin();

        pen.Arc(ArcX, ArcY, R, Compass(0f), Compass(AoaHudMath.CarefreeShare), ScopeTone.Dim, 0.7f, GlassType.Thin);
        // Dashes say "beyond the limiter" without the colour.
        const int dashes = 5;
        float over = (1f - AoaHudMath.CarefreeShare) / dashes;
        for (int i = 0; i < dashes; i++)
        {
            float from = AoaHudMath.CarefreeShare + (i + 0.3f) * over;
            pen.Arc(ArcX, ArcY, R, Compass(from), Compass(from + over * 0.7f), t.OverrideEngaged ? ScopeTone.Red : ScopeTone.Amber, 1f, t.OverrideEngaged ? GlassType.Bold : GlassType.Line);
        }
        if (share > 0.005f) pen.Arc(ArcX, ArcY, R, Compass(0f), Compass(share), tone, 1f, 4f);
        Tick(AoaHudMath.CarefreeShare, 12f, ScopeTone.Hi);
        Tick(AoaHudMath.AlphaToFraction(critical, limit, ceiling), 7f, ScopeTone.Amber);
        Tick(AoaHudMath.AlphaToFraction(AoaHudMath.OptimalLiftDeg, limit, ceiling), 7f, ScopeTone.Ink);
        GlassPen.Polar(Compass(share), R - 11f, out float px, out float py);
        pen.Arrow(ArcX + px, ArcY + py, Compass(share), 6f, ScopeTone.White, 1f, 0f, fill: true);
        if (alpha < -1f)
        {
            GlassPen.Polar(Compass(0f), R, out float bx, out float by);
            pen.Shape(GlassShapes.Triangle, ArcX + bx, ArcY + by + 9f, 5f, 5f, 180f, ScopeTone.Hi);
        }

        // The words stand between the arc and the pitch ladder, so they stop growing before they fill that gap.
        float size = Mathf.Min(1f, 1.15f / pen.K), k = pen.K * size;
        pen.Text(ScopeStr.Cat(t.OverrideEngaged ? "MAX " : "LIM ", Mathf.RoundToInt(t.OverrideEngaged ? ceiling : limit)), Right, ArcY - 38f * k, GlassType.Label * size, ScopeTone.Dim, HudAlign.Right);
        int n = AvNumFormat.Write(buf, 0, alpha, 1);
        pen.Text(buf.AsSpan(0, n), Right, ArcY - 13f * k, GlassType.Value * size, level == AoaHudTone.Normal ? ScopeTone.Hi : tone, HudAlign.Right);
        pen.Text(t.Recovering || t.InPostStall ? "RECOV" : t.OverrideEngaged ? "OVRD" : "AOA LIM", Right, ArcY + 13f * k, GlassType.Label * size, t.OverrideEngaged || t.Recovering || t.InPostStall ? tone : ScopeTone.Dim, HudAlign.Right);
        float bar = 0f;
        string word = null;
        if (t.Recovery01 >= WordShare && t.Recovering) { bar = t.Recovery01; word = MfdStrings.Hud.AoaRecov; }
        else if (t.EnergyBleed01 >= WordShare) { bar = t.EnergyBleed01; word = MfdStrings.Hud.AoaBleed; }
        else if (t.Buffet01 >= WordShare) { bar = t.Buffet01; word = MfdStrings.Hud.AoaBuffet; }
        if (word != null)
        {
            pen.Progress(Right - BarW, ArcY + 27f * k, BarW, bar, tone, 4f);
            pen.Text(word, Right, ArcY + 43f * k, GlassType.Label * size, tone, HudAlign.Right);
        }
        pen.End();
    }

    private void Tick(float share, float length, ScopeTone tone)
    {
        GlassPen.Polar(Compass(share), 1f, out float x, out float y);
        pen.Line(ArcX + x * (R - 2f), ArcY + y * (R - 2f), ArcX + x * (R + length), ArcY + y * (R + length), tone);
    }

    // The arc's own numbers count anticlockwise from the right.
    private static float Compass(float share) => 450f - AoaHudMath.FractionToAngleDeg(share);

    /// <summary>Every frame: the line from the nose to the flight path, while the two are far apart on purpose.</summary>
    public void PaintTether(in HudView view, Aircraft aircraft, float now)
    {
        float away = shown && float.IsFinite(t.AlphaDeg) ? Mathf.Abs(t.AlphaDeg) : 0f;
        Rigidbody rb = aircraft != null ? aircraft.rb : null;
        bool show = shown && t.OverrideEngaged && away > AoaHudMath.TetherMinAlphaDeg && rb != null && view.Valid &&
            rb.linearVelocity.sqrMagnitude > AoaHudMath.TetherMinSpeedMps * AoaHudMath.TetherMinSpeedMps;
        Vector2 a = default, b = default;
        if (show)
        {
            Vector3 at = aircraft.transform.position;
            show = view.Clip(at + aircraft.transform.forward * 4000f, at + rb.linearVelocity.normalized * 4000f, out a, out b);
        }
        show = show && GlassPen.Ready(ref tether, HudLayer.Motion, "Tether");
        if (tether != null && tether.Alive) tether.Show(show ? 1f : 0f);
        if (!show) return;
        tether.Begin();
        float x = b.x, y = b.y, halfW = view.CanvasSize.x * 0.5f - 20f, halfH = view.CanvasSize.y * 0.5f - 20f;
        bool outside = Mathf.Abs(x) > halfW || Mathf.Abs(y) > halfH;
        if (outside) AoaHudMath.ClampEndpointToBox(a.x, a.y, ref x, ref y, halfW, halfH);
        ScopeTone tone = t.InPostStall || away >= AoaHudMath.SafeLimiter(t.LimiterDeg) ? ScopeTone.Red : ScopeTone.Amber;
        float alpha = AoaHudMath.TetherAlpha(away);
        if (AoaHudMath.TrimSegment(a.x, a.y, x, y, AoaHudMath.TetherNoseTrimPx, AoaHudMath.TetherFpvTrimPx, out float x0, out float y0, out float x1, out float y1))
            tether.Dashes(x0, -y0, x1, -y1, 9f, 6f, tone, alpha);
        // The game marks the flight path itself as long as it is in the view.
        if (outside) tether.Arrow(x, -y, Mathf.Atan2(x - a.x, y - a.y) * Mathf.Rad2Deg, 10f, tone, alpha);
        tether.End();
    }

    public void Hide()
    {
        shown = false;
        if (pen != null && pen.Alive) pen.Show(0f);
        if (tether != null && tether.Alive) tether.Show(0f);
    }
}
