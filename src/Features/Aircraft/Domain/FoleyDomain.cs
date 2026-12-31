using System;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>How loud the machinery, the wheels and the brakes of an aircraft are. Pure maths: AirframeFoley plays it.</summary>
internal static class FoleyDomain
{
    internal const float SlabMetres = 7.5f, JointGap = .4f, JointsEndMps = 38f, SettledSeconds = 1f;

    /// <summary>Whose cockpit an airframe has: "fighter", "heavy" or "rotor". Null for one without a seat.</summary>
    internal static string Cockpit(string id) => id switch
    {
        "drone" or "qv7" or "tr59" => null,
        "cb43" or "megaplane" or "uc48" or "vx77" or "sv78" => "heavy",
        "ch56" or "km24" or "rh68" or "uh14" => "rotor",
        _ => "fighter",
    };

    /// <summary>Big wheels, doors and struts, or small ones.</summary>
    internal static string Heft(string id) => Cockpit(id) == "heavy" || id is "ch56" or "tr59" ? "heavy" : "fighter";

    /// <summary>The hydraulics answer a moving stick at once and run down in a third of a second.</summary>
    internal static float Servo(float level, float stickPerSecond, float dt) =>
        Math.Max(Unit(stickPerSecond / 3f), level - dt / .35f);

    /// <summary>Tyres heard through the airframe: there from walking pace, full at a fast taxi.</summary>
    internal static float Rumble(float mps) => mps < .3f ? 0f : (float)Math.Sqrt(Unit(mps / 25f));

    /// <summary>Brakes sing only in the last metres per second before a stop.</summary>
    internal static float Squeal(float mps, float brake) =>
        mps < .4f || mps > 9f ? 0f : Unit(brake) * Math.Min(Unit((mps - .4f) / 1.5f), Unit((9f - mps) / 5f));

    /// <summary>A gentle landing is a chirp, 4 m/s down is a slam.</summary>
    internal static float Touchdown(float sinkMps) => .25f + .75f * Unit(sinkMps / 4f);

    private static float Unit(float x) => Math.Max(0f, Math.Min(1f, x));
}

/// <summary>Counts the concrete slabs that pass under the wheels.</summary>
internal struct SlabJoints
{
    private float travelled, wait;

    /// <summary>True when a joint is heard: every slab at a walk, thinned out once they would run together.</summary>
    internal bool Step(float mps, float dt)
    {
        travelled += mps * dt;
        wait -= dt;
        if (travelled < FoleyDomain.SlabMetres || wait > 0f || mps > FoleyDomain.JointsEndMps) return false;
        travelled %= FoleyDomain.SlabMetres;
        wait = FoleyDomain.JointGap;
        return true;
    }
}

/// <summary>Tells when a door driven by its own code leaves one end of its travel.</summary>
internal struct DoorCue
{
    private float last;

    /// <returns>1 as it starts to open, -1 as it starts to close, else 0.</returns>
    internal int Step(float open01)
    {
        float before = last;
        last = open01;
        return before <= 0f && open01 > 0f ? 1 : before >= 1f && open01 < 1f ? -1 : 0;
    }
}
