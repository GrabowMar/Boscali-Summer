using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Domain;

// The Boscalloon's numbers and air: a hot-air balloon with a fan on its basket. Axes: x right, y up, z forward; the origin is in the
// basket, HangHeight over the ground. Sizes come from the kit's aircraft/boscalloon/tools/build.py, which checks the two tables below.
internal static class BoscalloonDomain
{
    internal const string Subsystem = "boscalloon";
    internal const string JsonKey = "BS_Boscalloon";
    internal const string DonorKey = "COIN";
    internal const string UnitName = "Boscalloon";
    internal const int PrefabHash = 0x4253424C;

    internal const float Volume = 2180f, HangHeight = 1f, WidthM = 16.4f, HeightM = 21.8f;
    internal const float Mass = 480f, FuelMass = 120f;      // basket, burner, fan, cloth, pilot and full tanks
    internal const float AirMass = 3400f;                   // the air it holds and the air it pushes aside: heavy to move, but it has no weight
    internal const float MaxClimb = 6f, MaxSink = 3f, FanSpeed = 4.3f;
    internal const float Hottest = 393f;                    // K: 120 C, more ruins the cloth
    internal const float FuelFlow = .137f;                  // kg/s of propane while the burner is on, at 46 MJ/kg
    private const float G = 9.81f;

    // The envelope's outline from mouth to crown, at places equally far apart along the cloth: radius, and height over the mouth.
    internal const int Rows = 33, Gores = 20;
    internal const float Cloth = 25.59f;                    // metres of cloth from mouth to crown
    internal static readonly float[] Radius =
    {
        1.56f, 1.68f, 2.05f, 2.51f, 2.97f, 3.46f, 3.98f, 4.53f, 5.07f, 5.59f, 6.09f, 6.56f, 6.94f, 7.27f, 7.57f, 7.86f, 8.06f,
        8.18f, 8.17f, 8.06f, 7.84f, 7.54f, 7.15f, 6.68f, 6.11f, 5.45f, 4.73f, 3.96f, 3.18f, 2.39f, 1.60f, .80f, 0.00f
    };
    internal static readonly float[] Rise =
    {
        0.00f, .79f, 1.49f, 2.15f, 2.80f, 3.44f, 4.04f, 4.62f, 5.21f, 5.82f, 6.44f, 7.09f, 7.79f, 8.52f, 9.26f, 10.01f, 10.78f,
        11.57f, 12.37f, 13.16f, 13.93f, 14.66f, 15.36f, 16.01f, 16.57f, 17.02f, 17.35f, 17.59f, 17.77f, 17.89f, 17.97f, 18.00f, 18.02f
    };

    internal static float Mouth(float fill) => 1.95f + .8f * fill;

    // Where the rows of the cloth are while it fills: radius, height, how far it leans forward. The crown rises first. What still hangs
    // slack lies gathered in folds on the mouth ring, like a cushion.
    internal static void Sew(float fill, Vector3[] rows)
    {
        float y = Mouth(fill), before = 0f;
        for (int i = 0; i < Rows; i++)
        {
            float v = i / (Rows - 1f), full = Mathf.SmoothStep(0f, 1f, fill * 2.2f - 1.2f * (1f - v)), stretch = .045f + .955f * full;
            if (i > 0) y += (Rise[i] - Rise[i - 1]) * (stretch + before) * .5f;
            before = stretch;
            float slack = 1.56f * Mathf.Sqrt(1f - v * v * v) + (i == 0 || i == Rows - 1 ? 0f : .07f * Mathf.Sin(i * .85f));
            rows[i] = new Vector3(slack + (Radius[i] - slack) * full, y, .35f * (1f - fill) * v * v);
        }
    }

    // ---- the air inside

    internal static float Ambient(float density) => 288f * Mathf.Pow(density / 1.225f, 1f / 4.256f);

    // Heat is always how much warmer the air inside is than outside, K.
    internal static float Lift(float density, float heat, float fill) => G * Volume * fill * density * heat / (Ambient(density) + heat);

    internal static float LevelHeat(float density) => Ambient(density) * Mass / (Volume * density - Mass);

    private static float Drag(float density, float speed, float area) => .5f * density * area * speed * Mathf.Abs(speed);

    private const float Area = 107f;                        // m2, times its drag coefficient

    // The throttle asks for a climb: up to a quarter sinks, a third stays level, more climbs. In the air the brake pulls the vent.
    internal static float Climb(float throttle, float brake, float height, bool grounded)
    {
        float climb = throttle < .27f ? -MaxSink * (1f - throttle / .27f) : throttle > .33f ? MaxClimb * Mathf.Min((throttle - .33f) / .67f, 1f) : 0f;
        if (!grounded && brake > .5f) climb = -4.5f;
        return Mathf.Max(climb, -(.6f + .05f * Mathf.Max(height, 0f))); // and it flares by itself
    }

    // The last bit of a landing: it stops flaring and lets its heat go, or it would hop.
    internal static bool Settles(float wanted, float height, bool grounded) => grounded || wanted < 0f && height < 2f;

    // How hot the burner has to keep it for that climb.
    internal static float Aim(float density, float climb, float wanted, float fill, bool grounded)
    {
        float level = LevelHeat(density), outside = Ambient(density);
        if (grounded && wanted <= 0f) return level - 12f;   // stays put, but light on its feet
        float newtons = G * Volume * density * outside / ((outside + level) * (outside + level));
        float aim = level + (Drag(density, wanted, Area) + 650f * (wanted - climb)) / newtons;
        return Mathf.Clamp(aim, 0f, fill < 1f ? level : Hottest - outside);
    }

    // Everything the air does to it, in the world's axes. The weight of the air it carries is taken back off here.
    internal static Vector3 Push(float density, float heat, float fill, Vector3 air, Vector3 fan, bool grounded, bool ripped)
    {
        float area = 105f * fill + 2f + (ripped ? 10f : 0f), side = area * (grounded ? .1f : 1f), speed = air.magnitude, q = -.5f * density * speed;
        return new Vector3(q * side * air.x + fan.x, q * area * air.y + fan.y + Lift(density, heat, fill) + G * AirMass * fill, q * side * air.z + fan.z);
    }

    // The fan pushes the basket, and gives up as the wind it makes for itself grows.
    internal static float Fan(float stick, float ahead) => 1500f * stick * Mathf.Clamp01(1.6f - Mathf.Abs(ahead) / 5f);

    internal const float Down = .3f;                        // m: under this it counts as landed, even when it still rocks on its castors

    internal static Vector3 Inertia(float fill) => Vector3.Lerp(new Vector3(250f, 150f, 250f), new Vector3(58000f, 8000f, 58000f), fill);

    // The balloon stands up straight, trails a little behind what pulls it, and swings. up: the world's up, wind: the drag, in the body's axes.
    internal static Vector3 Right(Vector3 up, Vector3 drag, Vector3 spin, float turn, float fill, bool grounded)
    {
        Vector3 way = up + Vector3.ClampMagnitude(new Vector3(drag.x, 0f, drag.z) / 13600f, .22f);
        float hold = 48500f * fill, damp = 26500f * fill + 100f, twist = Mathf.Lerp(300f, 6000f, fill);
        return new Vector3(way.z * hold - spin.x * damp, twist * (Mathf.Clamp(turn, -1f, 1f) * (grounded ? .6f : .21f) - spin.y), -way.x * hold - spin.z * damp);
    }

    // ---- four castors under the basket

    internal const float CastorRadius = .06f;
    internal static readonly Vector3[] Castors =
        { new Vector3(-.60f, CastorRadius - HangHeight, -.46f), new Vector3(.60f, CastorRadius - HangHeight, -.46f), new Vector3(-.60f, CastorRadius - HangHeight, .46f), new Vector3(.60f, CastorRadius - HangHeight, .46f) };

    // depth: how far it is pressed in; slip: how the ground moves past; normal: out of the ground. All in the same axes. The fuller the
    // envelope, the more there is to stop: with too little damping it bounces off, and nothing pulls it down again.
    internal static Vector3 Castor(float depth, Vector3 slip, Vector3 normal, bool braked, float fill)
    {
        float into = Vector3.Dot(slip, normal), load = Mathf.Max(80000f * depth - Mathf.Lerp(4500f, 30000f, fill) * into, 0f);
        Vector3 along = slip - normal * into;
        return normal * load - Vector3.ClampMagnitude(along * 5000f, load * (braked ? .8f : .05f));
    }

    // The box the physics wraps round the basket. It ends over the castors, whose rays start inside it and so do not see it.
    internal static Vector3[] Outline()
    {
        var at = new Vector3[8];
        for (int i = 0; i < 8; i++) at[i] = new Vector3((i & 1) == 0 ? -.76f : .76f, (i & 2) == 0 ? -.86f : .34f, (i & 4) == 0 ? -.62f : .62f);
        return at;
    }

    // ---- places on the cloth: x = way round from 0 to 1, the front is .5; y = metres from the mouth along the cloth

    private const float FullMouth = 2.75f, Middle = 14f;    // heights over the origin when full: Mouth(1), and about the widest place

    private static float RowAt(float y)
    {
        if (y <= 0f || y >= Rise[Rows - 1]) return -1f;
        int i = 1;
        while (Rise[i] < y) i++;
        return i - 1 + (y - Rise[i - 1]) / (Rise[i] - Rise[i - 1]);
    }

    private static bool Holds(Vector3 p)
    {
        float row = RowAt(p.y - FullMouth);
        if (row < 0f) return false;
        int i = Mathf.Min((int)row, Rows - 2);
        float r = Mathf.Lerp(Radius[i], Radius[i + 1], row - i);
        return p.x * p.x + p.z * p.z < r * r;
    }

    private static Vector2 Place(Vector3 p) =>
        new Vector2(Mathf.Repeat(.5f - Mathf.Atan2(p.x, p.z) / (2f * Mathf.PI), 1f), Mathf.Max(RowAt(p.y - FullMouth), 0f) / (Rows - 1f) * Cloth);

    // And back: where such a place is on the full envelope.
    internal static Vector3 Spot(Vector2 at)
    {
        float row = Mathf.Clamp01(at.y / Cloth) * (Rows - 1f), turn = (.5f - at.x) * 2f * Mathf.PI;
        int i = Mathf.Min((int)row, Rows - 2);
        float r = Mathf.Lerp(Radius[i], Radius[i + 1], row - i);
        return new Vector3(Mathf.Sin(turn) * r, FullMouth + Mathf.Lerp(Rise[i], Rise[i + 1], row - i), Mathf.Cos(turn) * r);
    }

    // Where a straight line goes through the full envelope. false: past it.
    internal static bool Pierce(Vector3 from, Vector3 way, float reach, out Vector2 enters, out Vector2 leaves)
    {
        const float Step = .2f;
        enters = leaves = default;
        way = way.normalized;
        bool inside = Holds(from), found = false;
        if (inside) { found = true; enters = Place(from); }
        for (float at = Step; at < reach; at += Step)
        {
            Vector3 p = from + way * at;
            bool now = Holds(p);
            if (now == inside) continue;
            inside = now;
            if (now) { found = true; enters = Place(p); }
            else { leaves = Place(p - way * Step); return true; }
        }
        return found;
    }

    // The cloth nearest to a blast, more or less: on the line to the middle.
    internal static Vector2 Facing(Vector3 blast)
    {
        var middle = new Vector3(0f, Middle, 0f);
        Vector3 out_ = blast - middle;
        if (out_.sqrMagnitude < .01f) out_ = Vector3.up;
        Pierce(middle, out_, 20f, out _, out Vector2 at);
        return at;
    }

    // ---- damage

    // Half the width of what a round of this punch leaves in the cloth: the fabric is no armour at all.
    internal static float ShotHole(float punch) => Mathf.Clamp(.015f + .0006f * punch, .02f, .12f);

    // Half the size of what a blast tears out. strength: the cube root of its yield, as the game counts it; away: metres to the cloth.
    internal static float BlastHole(float strength, float away) => Mathf.Min(.7f * strength, 3.2f) * Mathf.Clamp01(1.4f - away / (4f * strength + .01f));
}

// What is inside the envelope.
internal struct BoscalloonAir
{
    internal float Fill, Heat, Vent;                        // 0 packed to 1 full; K over the outside; vent open 0 to 1
    internal bool Fire;

    // leak: share of the hot air that goes out through holes each second.
    internal void Step(float density, float aim, float leak, bool lit, float dt)
    {
        const float Burner = 6.3e6f, AirHeat = 1005f, Cooling = .003f, VentRate = 3f; // W; J/kg K; share lost through the cloth each second; K/s
        Fire = lit && Heat < aim + (Fire ? .5f : -1.5f);
        Vent = Mathf.MoveTowards(Vent, Mathf.Clamp01((Heat - aim - 3f) / 6f), dt / .6f);
        float gain = Fire ? Burner / (AirHeat * density * BoscalloonDomain.Volume * Mathf.Max(Fill, .2f)) : 0f;
        Heat = Mathf.Clamp(Heat + (gain - Heat * (Cooling + leak) - Vent * VentRate) * dt, 0f, BoscalloonDomain.Hottest - BoscalloonDomain.Ambient(density));
    }
}

// The holes in the envelope, in the form the shader (BoscalloonCloth.shader) reads them: way round, metres from the mouth, half the
// width, half the height; the last one is below 0 where a blast burnt the cloth.
internal sealed class BoscalloonHoles
{
    internal const int Room = 32;                           // HOLES in the shader
    private const float Panel = 1.2795f, Gore = 2.57f;      // from one tape to the next, up and across at the widest place
    private const float Runs = .10f, RunSpeed = .16f;       // a tear longer than twice this runs on by itself; m/s
    private const float Shape = 2.56f;                      // area of a hole over the product of its two half sizes

    internal readonly Vector4[] All = new Vector4[Room];
    internal int Count { get; private set; }

    internal void Mend() => Count = 0;

    // A round goes in on one side, tumbles, and leaves a bigger hole on the other.
    internal void Shot(Vector2 at, float half) => Add(new Vector4(at.x, at.y, half, half * 2.2f));

    // A blast tears one big piece out and its splinters make a ring of small holes, the same ones on every computer.
    internal void Burst(Vector2 at, float half)
    {
        if (half < .03f) return;
        Add(new Vector4(at.x, at.y, half, -half * 1.15f));
        int splinters = half < .3f ? 0 : Mathf.Min(3 + (int)(half * 3f), 9);
        for (int i = 0; i < splinters; i++)
        {
            float turn = i * 2.4f + at.x * 40f, away = half * (1.7f + 1.6f * Mathf.Repeat(i * .618f + at.y, 1f)), size = .03f + .09f * Mathf.Repeat(i * .37f + at.x * 13f, 1f);
            Add(new Vector4(Mathf.Repeat(at.x + Mathf.Cos(turn) * away / Girth(at.y), 1f), Mathf.Clamp(at.y + Mathf.Sin(turn) * away, .3f, BoscalloonDomain.Cloth - .3f), size, size * 1.8f));
        }
    }

    private void Add(Vector4 hole)
    {
        int near = -1;
        float nearest = float.MaxValue;
        for (int i = 0; i < Count; i++)
        {
            Vector4 h = All[i];
            float turn = h.x - hole.x, x = (turn - Mathf.Round(turn)) * Girth(hole.y), y = h.y - hole.y, away = Mathf.Sqrt(x * x + y * y);
            // through a hole that is there already, or so close to one that the two become one
            if (away < Mathf.Min(h.z, Mathf.Abs(h.w)) + Mathf.Min(hole.z, Mathf.Abs(hole.w)) * .5f) { Join(i, hole, away); return; }
            if (away < nearest) { nearest = away; near = i; }
        }
        if (Count < Room) All[Count++] = hole;
        else Join(near, hole, float.MaxValue);              // shortcut: past 32 holes a new one only widens its neighbour, raise Room if that ever shows
    }

    private void Join(int i, Vector4 hole, float away)
    {
        Vector4 h = All[i];
        float had = h.z * Mathf.Abs(h.w), more = hole.z * Mathf.Abs(hole.w);
        if (more < had && away < h.z * .6f) return;         // nothing left to hit there
        float grow = Mathf.Min(Mathf.Sqrt((had + more) / had), Mathf.Max(3.5f / Mathf.Max(h.z, Mathf.Abs(h.w)), 1f));
        All[i] = new Vector4(h.x, h.y, h.z * grow, h.w * grow * (hole.w < 0f && h.w > 0f ? -1f : 1f));
    }

    // Under load a long tear runs up and down until a tape stops it. taut: 0 slack to 1 flying. Says whether anything moved.
    internal bool Tear(float taut, float dt)
    {
        bool moved = false;
        for (int i = 0; i < Count; i++)
        {
            Vector4 h = All[i];
            if (h.w < Runs || h.w >= Panel * .5f || taut <= 0f) continue;
            float high = Mathf.Min(h.w + RunSpeed * taut * dt, Panel * .5f);
            All[i] = new Vector4(h.x, h.y, Mathf.Max(h.z, Mathf.Min(high * .36f, Gore * .4f)), high);
            moved = true;
        }
        return moved;
    }

    internal float Area
    {
        get
        {
            float area = 0f;
            for (int i = 0; i < Count; i++) area += Shape * All[i].z * Mathf.Abs(All[i].w);
            return area;
        }
    }

    // Share of the hot air that leaves each second. It pushes out harder the higher the hole is: near the mouth it hardly leaks at all.
    internal float Leak(float density, float heat)
    {
        float inside = BoscalloonDomain.Ambient(density) + heat, out_ = 0f;
        for (int i = 0; i < Count; i++)
        {
            float row = Mathf.Clamp01(All[i].y / BoscalloonDomain.Cloth) * (BoscalloonDomain.Rows - 1);
            float high = BoscalloonDomain.Rise[Mathf.RoundToInt(row)];
            out_ += .6f * Shape * All[i].z * Mathf.Abs(All[i].w) * Mathf.Sqrt(2f * 9.81f * high * heat / inside);
        }
        return out_ / BoscalloonDomain.Volume;
    }

    private static float Girth(float along)
    {
        float row = Mathf.Clamp01(along / BoscalloonDomain.Cloth) * (BoscalloonDomain.Rows - 1);
        return 2f * Mathf.PI * Mathf.Max(BoscalloonDomain.Radius[Mathf.RoundToInt(row)], .5f);
    }
}
