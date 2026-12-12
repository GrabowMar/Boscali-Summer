using System;

namespace BoscaliSummer.Features.Command.Domain;

internal enum SelectionResult { Idle, Preview, Commit, Cancel }

// Keep the anchor and radius in map metres. Zoom and camera movement only change the rendering.
internal struct SelectionGesture
{
    internal const float HoldSeconds = .35f;
    internal const float BaseRadius = 250f;
    internal const float MaxRadius = 25000f;
    internal const float ExpandSeconds = 2.5f;

    private double elapsed;
    internal bool Tracking { get; private set; }
    internal bool Previewing { get; private set; }
    internal double X { get; private set; }
    internal double Z { get; private set; }
    internal float Radius { get; private set; }

    internal void Begin(double x, double z)
    {
        this = default;
        if (double.IsNaN(x) || double.IsNaN(z) || double.IsInfinity(x) || double.IsInfinity(z)) return;
        X = x;
        Z = z;
        Tracking = true;
    }

    internal SelectionResult Step(bool allowed, bool moved, bool held, bool released, float dt)
    {
        if (!Tracking) return SelectionResult.Idle;
        if (!allowed || moved || (!held && !released))
        {
            Reset();
            return SelectionResult.Cancel;
        }
        if (released)
        {
            // Use the last displayed radius, never grow into another icon in the release frame.
            bool commit = Previewing;
            Tracking = Previewing = false;
            return commit ? SelectionResult.Commit : SelectionResult.Idle;
        }
        if (dt > 0f && !float.IsInfinity(dt)) elapsed = Math.Min((double)HoldSeconds + ExpandSeconds, elapsed + dt);
        if (elapsed < HoldSeconds) return SelectionResult.Idle;
        Previewing = true;
        // Grow slowly at neighbourhood scale, then accelerate out to a wider area.
        float progress = (float)((elapsed - HoldSeconds) / ExpandSeconds);
        Radius = BaseRadius + (MaxRadius - BaseRadius) * progress * progress;
        return SelectionResult.Preview;
    }

    internal bool Contains(double x, double z)
    {
        double dx = x - X, dz = z - Z;
        return Radius > 0f && dx * dx + dz * dz <= (double)Radius * Radius;
    }

    internal void Reset() => this = default;
}
