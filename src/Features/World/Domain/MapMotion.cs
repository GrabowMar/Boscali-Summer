using System;

namespace BoscaliSummer.Features.World.Domain;

/// <summary>Where a map's trains and lifts are at a time of the mission: every player sees them in the same place with nothing sent over the network.</summary>
internal static class MapMotion
{
    public const double StandSeconds = 20;

    /// <summary>Degrees clockwise from where the train stands at time 0. A lap below 0 runs anticlockwise; with stops it stands at each and runs softly on to the next, without them it never slows down.</summary>
    public static float Turned(double clock, float lapSeconds, int stops)
    {
        double laps = clock / lapSeconds;
        if (stops > 0)
        {
            double leg = Math.Abs(lapSeconds) / stops, done = Math.Floor(clock / leg);
            double on = Math.Max(0, (clock - done * leg - StandSeconds) / (leg - StandSeconds));
            laps = Math.Sign(lapSeconds) * (done + on * on * (3 - 2 * on)) / stops;
        }
        return (float)((laps - Math.Floor(laps)) * 360);
    }

    /// <summary>Metres along a line for what was `start` metres along at time 0: it comes out at the beginning again when it has reached the end, or with `back` runs there and back, softly at both ends.</summary>
    public static float Along(double clock, float speed, float length, float start, bool back)
    {
        double way = (clock * speed + start) / length;
        if (!back) return (float)((way - Math.Floor(way)) * length);
        double on = 1 - Math.Abs(way - 2 * Math.Floor(way / 2) - 1);
        return (float)(on * on * (3 - 2 * on) * length);
    }
}
