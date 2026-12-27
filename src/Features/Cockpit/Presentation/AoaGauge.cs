using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>The angle-of-attack limiter under the game's speed readouts: one quiet word in normal flight, a bar once the wing works hard.</summary>
internal sealed class AoaGauge
{
    // Right under the game's own angle readout, clear of the fuel arc.
    private const float Right = -204f, Top = 98f, BarW = 110f, BarShare = 0.36f;

    private GlassPen pen;
    private float nextPaint;

    public void Frame(bool want, BoardDeclutter declutter, float now)
    {
        AoaTelemetry t = default;
        bool show = want && AircraftCapabilityState.Aoa.TryRead(out t) && t.Fitted && AoaHudMath.ShowUnderDeclutter(declutter, t) &&
            GlassMount.Ready(GlassMount.Countermeasures, ref pen, "AngleOfAttack");
        if (pen != null && pen.Alive) pen.Show(show ? 1f : 0f);
        if (!show) { nextPaint = 0f; return; }

        float limit = AoaHudMath.SafeLimiter(t.LimiterDeg), ceiling = AoaHudMath.SafeCeiling(t.OverrideCeilingDeg, limit);
        float share = AoaHudMath.AlphaToFraction(t.AlphaDeg, limit, ceiling);
        bool working = t.OverrideEngaged || t.Recovering || t.InPostStall || share >= BarShare;
        if (!working && now < nextPaint) return;
        nextPaint = now + 0.1f;

        AoaHudTone level = AoaHudMath.ToneOf(t);
        ScopeTone tone = level == AoaHudTone.Alert ? ScopeTone.Red : level == AoaHudTone.Warning ? ScopeTone.Amber : working ? ScopeTone.Ink : ScopeTone.Dim;
        pen.Begin();
        string word = t.InPostStall ? MfdStrings.Hud.AoaStall : t.Recovering ? MfdStrings.Hud.AoaRecov : t.EnergyBleed01 >= 0.35f ? MfdStrings.Hud.AoaBleed : t.Buffet01 >= 0.25f ? MfdStrings.Hud.AoaBuffet : null;
        // What the wing does right now matters more than the number it may reach.
        if (word != null) pen.Text(word, Right, Top, GlassType.Label, tone, GlassAlign.Right);
        else pen.Text(ScopeStr.Cat(t.OverrideEngaged ? MfdStrings.Hud.AoaOverride : MfdStrings.Hud.AoaLimit, Mathf.RoundToInt(t.OverrideEngaged ? ceiling : limit), "°"), Right, Top, GlassType.Label, tone, GlassAlign.Right);
        if (working) pen.Bar(Right - BarW, Top + 19f * pen.K, BarW, 11f, share, tone, AoaHudMath.CarefreeShare);
        pen.End();
    }
}
