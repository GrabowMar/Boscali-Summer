using System;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>The pilot's link to the HX-42 airframe (nomodkit aircraft/hx42/art/COFFIN.md, "Sequence").</summary>
internal struct Hx42Link
{
    public float Wake;     // capsule screens: 0 dead glass .. 1 showing the world
    public float Front;    // link front: 0 armour all round .. 1 the armour gone
    public float Flash;    // runs 1 -> 0 while the link comes in, -1 -> 0 while it goes
    public bool Running;   // ship's power as last seen
    public bool Restart;   // ship's power came on: the screens drop dark once the lid is shut, then wake on it
}

/// <summary>The COFFIN's two-layer hatch (COFFIN.md, "Hatch"): the airframe's petals over the capsule's own lid, and the
/// breathing fluid the lid seals in.</summary>
internal struct Hx42Hatch
{
    public float Outer;   // airframe petals: 0 shut .. 1 rolled open
    public float Inner;   // capsule lid: 0 sealed .. 1 swung up
    public float Fluid;   // breathing fluid: 0 drained .. 1 full
}

/// <summary>
/// Pure step-by-step timing of the HX-42 pilot capsule: hatch and lid, breathing fluid, screens waking and the neural link
/// coming in, plus missile threat glow and pilot heart rate.
/// </summary>
internal static class Hx42LinkDomain
{
    public const float WakeSeconds = 1.5f, DarkSeconds = .35f;
    public const float FrontSeconds = 1.8f, ReleaseSeconds = .9f, DropSeconds = .3f;
    public const float FlashInSeconds = 1.2f, FlashOutSeconds = .5f;
    public const float LidShut = .04f;
    public const float PetalSeconds = 1f / .85f, LidLiftSeconds = 1.8f, LidDropSeconds = 1f;
    public const float FillSeconds = 4f, DumpSeconds = 1.1f, PetalsClear = .75f;
    public const float LidOpenDeg = 18f;   // coffin_bone.LID_DEG, HX42Coffin.cginc LID_RAD

    /// <summary>A spawn already flying comes in linked.</summary>
    public static Hx42Link Engaged() => new Hx42Link { Wake = 1f, Front = 1f, Running = true };

    /// <summary>A spawn already flying: everything shut and the capsule full.</summary>
    public static Hx42Hatch Sealed() => new Hx42Hatch { Fluid = 1f };

    /// <summary>Opening: the fluid dumps, the petals roll open, and once they are clear the lid swings up. Shutting: the lid
    /// drops, then the petals close over it while the sealed capsule fills.</summary>
    public static Hx42Hatch StepHatch(Hx42Hatch h, bool wantOpen, float dt)
    {
        dt = Finite(dt) ? Math.Max(0f, dt) : 0f;
        if (wantOpen)
        {
            h.Fluid = Toward(h.Fluid, 0f, dt / DumpSeconds);
            if (h.Fluid <= 0f) h.Outer = Toward(h.Outer, 1f, dt / PetalSeconds);
            if (h.Outer >= PetalsClear) h.Inner = Toward(h.Inner, 1f, dt / LidLiftSeconds);
        }
        else
        {
            h.Inner = Toward(h.Inner, 0f, dt / LidDropSeconds);
            if (h.Inner <= 0f)
            {
                h.Outer = Toward(h.Outer, 0f, dt / PetalSeconds);
                h.Fluid = Toward(h.Fluid, 1f, dt / FillSeconds);
            }
        }
        return h;
    }

    /// <summary>The lid's swing for its travel: it leaves the seal with a kick and comes down onto it hard.</summary>
    public static float LidAngleDeg(float inner01) =>
        LidOpenDeg * (float)Math.Sin(Math.PI / 2 * (Finite(inner01) ? Clamp01(inner01) : 0f));

    /// <param name="alive">airframe intact, cockpit attached, pilot aboard</param>
    /// <param name="running">engines lit: the link needs ship's power, the screens run on the battery</param>
    /// <param name="lidOpen01">the capsule's lid, 0 sealed .. 1 open</param>
    /// <param name="fill01">breathing fluid, 0 drained .. 1 full: the link waits for a full capsule</param>
    public static Hx42Link Step(Hx42Link s, bool alive, bool running, float lidOpen01, float fill01, float dt)
    {
        dt = Finite(dt) ? Math.Max(0f, dt) : 0f;
        bool shut = !Finite(lidOpen01) || lidOpen01 <= LidShut;
        bool full = !Finite(fill01) || fill01 >= 1f;
        if (running && !s.Running) s.Restart = true;
        s.Running = running;
        if (!alive || !running) s.Restart = false;

        float wake = alive && !(s.Restart && shut) ? 1f : 0f;
        s.Wake = Toward(s.Wake, wake, dt / (wake > s.Wake ? WakeSeconds : DarkSeconds));
        if (s.Restart && shut && s.Wake <= 0f) s.Restart = false;

        bool link = alive && running && shut && full && !s.Restart && s.Wake >= 1f;
        float was = s.Front;
        s.Front = Toward(s.Front, link ? 1f : 0f, dt / (link ? FrontSeconds : alive ? ReleaseSeconds : DropSeconds));
        if (was <= 0f && s.Front > 0f) s.Flash = 1f;
        else if (was >= 1f && s.Front < 1f) s.Flash = -1f;
        else s.Flash = s.Flash > 0f ? Math.Max(0f, s.Flash - dt / FlashInSeconds) : Math.Min(0f, s.Flash + dt / FlashOutSeconds);
        return s;
    }

    /// <summary>How near an inbound missile is for the sphere's threat glow, 0.15 (far or going away) .. 1 (seconds out).</summary>
    public static float ThreatCloseness(float rangeM, float closingMps)
    {
        if (!Finite(rangeM) || !Finite(closingMps)) return .15f;
        float tti = Math.Max(0f, rangeM) / Math.Max(closingMps, 150f);
        return Math.Max(.15f, Clamp01(1.05f - tti / 14f));
    }

    /// <summary>The pilot's pulse in beats a minute, carried by the nerve lines: resting in the capsule, up with the g on the
    /// body, a missile coming and the link being torn; held between a calm 58 and a straining 150.</summary>
    public static float HeartRate(float g, float threat01, float jam01)
    {
        float gx = Finite(g) ? Math.Max(0f, Math.Abs(g) - 1f) : 0f;
        float bpm = 64f + 9f * gx + 34f * (Finite(threat01) ? Clamp01(threat01) : 0f) + 12f * (Finite(jam01) ? Clamp01(jam01) : 0f);
        return bpm < 58f ? 58f : bpm > 150f ? 150f : bpm;
    }

    /// <summary>How much of the link a damaged part takes with it: sensors in its skin are gone.</summary>
    public static float PartLoss(float hitPoints01, bool detached)
    {
        if (detached) return .55f;
        float hp = Finite(hitPoints01) ? Clamp01(hitPoints01) : 1f;
        return hp >= .7f ? 0f : .38f * (.7f - hp) / .7f;
    }

    /// <summary>Where something is off the nose on a clock face, 1..12 (12 dead ahead), from its place in the aircraft's frame.</summary>
    public static int ClockHour(float right, float forward)
    {
        int hour = (int)Math.Round(Math.Atan2(right, forward) * 6.0 / Math.PI);
        return hour <= 0 ? hour + 12 : hour;
    }

    private static float Toward(float v, float target, float step) =>
        v < target ? Math.Min(target, v + step) : Math.Max(target, v - step);

    private static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;

    private static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
}

/// <summary>The couch's two-bone reach (Hx42Couch in Presentation/Hx42Cockpit.cs).</summary>
internal static class Hx42CouchMath
{
    /// <summary>Elbow of an arm with upper length a and forearm b, from `root` toward `target`, bent toward `pole`. `wrist` is
    /// where the hand lands: the target, or as near to it as the arm reaches.</summary>
    public static Vector3 Elbow(Vector3 root, Vector3 target, float a, float b, Vector3 pole, out Vector3 wrist)
    {
        Vector3 to = target - root;
        wrist = target;
        if (a < .001f || b < .001f || to.sqrMagnitude < 1e-8f) return root + pole.normalized * a;
        float d = Mathf.Clamp(to.magnitude, Mathf.Abs(a - b) + .001f, a + b - .001f);
        Vector3 dir = to.normalized;
        Vector3 bend = pole - dir * Vector3.Dot(pole, dir);
        bend = bend.sqrMagnitude > 1e-8f ? bend.normalized : Vector3.Cross(dir, new Vector3(1f, 0f, 0f)).normalized;
        float x = (a * a - b * b + d * d) / (2f * d);
        wrist = root + dir * d;
        return root + dir * x + bend * Mathf.Sqrt(Mathf.Max(0f, a * a - x * x));
    }
}
