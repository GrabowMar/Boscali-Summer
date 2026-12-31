using System;

namespace BoscaliSummer.Features.Command.Domain;

/// <summary>Where a contact sits on the scope of the Targets page: ahead is up, and what is behind lies below, at its true bearing.</summary>
public static class TargetScope
{
    private static readonly float[] Steps = { 5f, 10f, 25f, 50f, 100f, 200f, 400f };

    /// <summary>
    /// The range of the outer arc: the chosen one, or with none chosen the first step that holds a contact this far away.
    /// It steps down only when the contact is well inside the smaller step, so the scope does not flicker between two.
    /// </summary>
    public static float Range(float chosenKm, float farthestKm, float currentKm = 0f)
    {
        if (chosenKm > 0f) return chosenKm;
        foreach (float step in Steps)
            if (farthestKm <= step) return step < currentKm && farthestKm > step * .85f ? currentKm : step;
        return farthestKm < float.MaxValue ? farthestKm : Steps[Steps.Length - 1];
    }

    /// <summary>Offset from the own aircraft, x to the right and y up, for a scope of this radius with this much room below. A contact below that room slides in along its bearing.</summary>
    public static (float X, float Y) Place(float bearingDeg, float headingDeg, float km, float rangeKm, float radius, float below)
    {
        double turn = (bearingDeg - headingDeg) * Math.PI / 180.0;
        float reach = radius * Math.Min(1f, Math.Max(0f, km / Math.Max(.001f, rangeKm)));
        float x = (float)Math.Sin(turn) * reach, y = (float)Math.Cos(turn) * reach;
        float pull = y < -below ? below / -y : 1f;
        return (x * pull, y * pull);
    }

    /// <summary>Whether two numbered marks would cover each other.</summary>
    public static bool Covers(float ax, float ay, float bx, float by, float size) =>
        Math.Abs(ax - bx) < size && Math.Abs(ay - by) < size;
}
