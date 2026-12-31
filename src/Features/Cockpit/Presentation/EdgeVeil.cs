using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// The only shade behind the blocks: one soft dusk along the edges of the view, as deep down each side as its blocks reach.
/// The blocks themselves are pure light, like the game's own instruments.
/// </summary>
internal sealed class EdgeVeil
{
    private const int Cols = 32, Rows = 18;
    private const float Depth = 0.54f, Reach = 150f, Foot = 120f;

    private readonly float[] alpha = new float[(Cols + 1) * (Rows + 1)];
    private GlassPen pen;
    private float left = -1f, right = -1f, depth, width, barX, at;

    public bool Moving { get; private set; }

    /// <summary>Left and right are the lower edges of the two columns in the view.</summary>
    public void Frame(bool want, in HudPlan plan, float leftBottom, float rightBottom, float shown)
    {
        want = want && GlassPen.Ready(ref pen, HudLayer.Under, "Veil");
        if (pen != null && pen.Alive) pen.Show(want ? shown : 0f);
        if (!want) { left = -1f; Moving = false; return; }
        float deep = Mathf.Lerp(Depth, 0.95f, TacBoardState.Shade);
        // The shade follows its blocks softly, it never jumps.
        float now = Time.unscaledTime, pull = left < 0f || AvMotion.ReducedMotion ? 1f : 1f - Mathf.Exp(-Mathf.Min(now - at, 0.1f) / 0.12f);
        at = now;
        leftBottom = Mathf.Abs(leftBottom - left) < 2f ? leftBottom : Mathf.Lerp(left, leftBottom, pull);
        rightBottom = Mathf.Abs(rightBottom - right) < 2f ? rightBottom : Mathf.Lerp(right, rightBottom, pull);
        Moving = leftBottom != left || rightBottom != right;
        if (!Moving && depth == deep && width == plan.Width && barX == plan.Bar.X) return;
        left = leftBottom; right = rightBottom; depth = deep; width = plan.Width; barX = plan.Bar.X;

        float dx = width / Cols, dy = HudZones.RefHeight / Rows;
        for (int r = 0, i = 0; r <= Rows; r++)
            for (int c = 0; c <= Cols; c++) alpha[i++] = At(plan, c * dx, r * dy);
        pen.Place(0f, 0f, 1f);
        pen.Begin();
        for (int r = 0; r < Rows; r++)
            for (int c = 0; c < Cols; c++)
            {
                int i = r * (Cols + 1) + c, below = i + Cols + 1;
                pen.Dusk(c * dx, r * dy, dx, dy, alpha[i], alpha[i + 1], alpha[below + 1], alpha[below]);
            }
        pen.End();
    }

    private float At(in HudPlan plan, float x, float y)
    {
        float west = Ease(1f - (x - plan.Left) / (HudZones.RouteW * plan.LeftK + Reach)) * Ease((left + Foot - y) / Foot);
        float east = Ease(1f - (plan.Right - x) / (plan.Column.W + Reach)) * Ease((right + Foot - y) / Foot);
        float top = Ease((x - plan.Bar.X + Reach) / Reach) * Ease((plan.Bar.Bottom + Foot - y) / (plan.Bar.Bottom + Foot));
        return depth * (1f - (1f - west) * (1f - east) * (1f - top));
    }

    private static float Ease(float v) => Mathf.SmoothStep(0f, 1f, v);

    public void Hide()
    {
        left = -1f;
        if (pen != null && pen.Alive) pen.Show(0f);
    }
}
