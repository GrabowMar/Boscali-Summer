using System;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>What tells a piloted drone from an aircraft: the corners of its camera picture and the strength of the link. The corners break up as the link fades.</summary>
internal sealed class DroneLinkFrame : MonoBehaviour, ISceneService
{
    private const float HalfW = 450f, Top = -372f, Bottom = 262f, Arm = 48f, Weak = 0.3f;

    private GlassPen pen;
    private Aircraft drawnFor;
    private new string name = "";
    private int drawn = -1;

    private void OnEnable() => HudLayer.Paint += Paint;
    private void OnDisable() => HudLayer.Paint -= Paint;

    public void ResetForScene()
    {
        pen?.Destroy();
        pen = null;
        drawnFor = null;
        drawn = -1;
    }

    private void Paint(HudView view)
    {
        Aircraft frame = DroneAirframeView.Frame;
        DronePilot pilot = DronePilot.Active;
        if (frame == null || pilot == null || HudLayer.Data == null)
        {
            pen?.Show(0f);
            return;
        }
        bool fresh = pen == null || !pen.Alive;
        if (!GlassPen.Ready(ref pen, HudLayer.Data, "DroneLink")) return;
        pen.Show(1f);
        int percent = Mathf.RoundToInt(Mathf.Clamp01(pilot.LinkQuality) * 100f);
        if (!fresh && percent == drawn && frame == drawnFor) return;
        if (frame != drawnFor) name = frame.definition != null ? frame.definition.unitName.ToUpperInvariant() : "";
        drawn = percent;
        drawnFor = frame;
        Draw(percent);
    }

    private void Draw(int percent)
    {
        bool weak = percent < Weak * 100f;
        ScopeTone tone = weak ? ScopeTone.Amber : ScopeTone.Ink;
        float gap = 14f * (1f - Mathf.Clamp01((percent - 10f) / 60f));
        pen.Begin();
        for (int side = -1; side <= 1; side += 2)
        {
            Edge(side * HalfW, Top, -side, 1, gap, tone);
            Edge(side * HalfW, Bottom, -side, -1, gap, tone);
        }
        for (int i = 0; i < 5; i++)
        {
            float h = 5f + i * 3f;
            bool lit = percent > i * 20;
            pen.Fill(-HalfW + 14f + i * 6f, Top + 30f - h, 3f, h, lit ? tone : ScopeTone.Faint);
        }
        Span<char> text = stackalloc char[12];
        (weak ? "WEAK " : "LINK ").AsSpan().CopyTo(text);
        percent.TryFormat(text.Slice(5), out int digits);
        text[5 + digits] = '%';
        pen.Text(text.Slice(0, 6 + digits), -HalfW + 52f, Top + 22f, GlassType.Label, weak ? ScopeTone.Amber : ScopeTone.White);
        pen.Text(name.AsSpan(), HalfW - 14f, Top + 22f, GlassType.Label, ScopeTone.Ink, HudAlign.Right);
        pen.End();
    }

    private void Edge(float x, float y, int dx, int dy, float gap, ScopeTone tone)
    {
        if (gap < 1f)
        {
            pen.Line(x, y, x + dx * Arm, y, tone);
            pen.Line(x, y, x, y + dy * Arm, tone);
            return;
        }
        pen.Dashes(x, y, x + dx * Arm, y, 16f - gap * 0.7f, gap, tone);
        pen.Dashes(x, y, x, y + dy * Arm, 16f - gap * 0.7f, gap, tone);
    }
}
