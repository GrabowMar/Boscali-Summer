using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Airframes.Domain;

// One car of the AT-86 armoured train: where its two bogies stand on straight track, in metres behind the front bogie of the
// first car (which is where the unit's root sits), how far a bogie's outer axles are from its pivot, and how far before and
// behind its middle the couplings hold it.
internal readonly struct TrainCar
{
    public const float DrawbarM = 0.62f;

    public readonly float Front, Rear, Axles, Pin;

    public TrainCar(float front, float rear, float axles, float pin)
    {
        Front = front;
        Rear = rear;
        Axles = axles;
        Pin = pin;
    }

    public static readonly TrainCar[] All =
    {
        new TrainCar(0f, 8.10f, 1.10f, 7.84f),
        new TrainCar(15.15f, 26.35f, 1.48f, 8.24f),
        new TrainCar(33.45f, 43.65f, 1.48f, 8.94f),
        new TrainCar(51.70f, 61.00f, 1.48f, 8.24f),
        new TrainCar(69.00f, 77.10f, 1.10f, 7.84f),
    };
}

// Where a car stands: its middle at rail height, the way it points, and how far behind the front bogie its own two are.
internal readonly struct TrainStand
{
    public readonly Vec3 Middle, Forward;
    public readonly float Front, Rear;

    public TrainStand(Vec3 middle, Vec3 forward, float front, float rear)
    {
        Middle = middle;
        Forward = forward;
        Front = front;
        Rear = rear;
    }
}

// The way of the train: where its front bogie has been, which is where it laid its track and what all other bogies run on. Every
// peer records it from the unit's own motion; one that was not there from the start is told it (Tail, Retrace). Metres of way
// only ever count up along the track, and stay with a place when the train backs up. All places are in a frame that does not
// move with the train.
internal sealed class TrainWay
{
    public const float PanelM = 6f;          // the length of one track panel
    public const int MostBent = 9;           // a panel is as good as straight or bent in one of so many steps to either side
    public const float BendStep = 1f / 140f; // of its curvature, per metre: four steps are a curve of 35 m, nine one of 16 m
    public const float AheadM = 4.5f;        // of the front bogie, the track comes out of the ground: just before the plough
    public const float BehindM = 84f;        // it is back in it, the last car being 81 m long that way
    public const float SinkM = 3f;           // of way while it comes out or goes back
    public const int Panels = 16;            // most that lie at a time
    public const float JumpM = 25f;          // a step this long was no driving: the unit was put somewhere else
    public const float WidestDeg = 8f;       // between the way and where the bogie points; the tightest curve needs 5.4
    public const float TailStepM = 3f;       // between the places another peer is told
    public const int TailPlaces = 32;

    private const float SlipM = 2f;          // nor was one this long to the side
    private const float SpunDeg = 60f;       // nor does a bogie ever point so far across the rails it stands on
    private const float SpacingM = 0.5f, SettledM = 0.05f;
    private const float KeepM = 200f;        // backing up, it runs on the track it came on
    private const float NeedM = BehindM + PanelM + 1f;
    private const float JoinM = 4f;          // backing up, the last metres before the bogie are drawn anew
    private const float LookM = 3f;          // of way behind the bogie tell which way it runs
    private const float ReachM = AheadM + SinkM, SlopeM = 1.5f; // how far ahead the track is out, and of way until it takes a new slope
    private const float StrangeM = 2f;       // what another peer tells lies this far off the way that was seen here
    private const float BackedM = 0.1f;      // less is a wobble, not a way back
    private const float BackStepM = 2f, SteepestTail = 0.25f, SteepestAhead = 0.3f;
    private const float TightestBend = 1f / TrainHelm.TightestM;
    private const int Capacity = 512, DrawPasses = 2;
    private const float MostDrawnM = 0.6f;   // by one coupling

    private readonly Vec3[] points = new Vec3[Capacity];
    private readonly double[] along = new double[Capacity];
    private int first, count;
    private Vec3 head;
    private float headingRad, bend, slope, backed;

    // Metres of way at the front bogie.
    public double Head { get; private set; }

    // How often the whole way was laid anew.
    public int Laid { get; private set; }

    // The unit's heading reaches this peer later than its place does: the way itself tells better where the bogie points.
    public bool Lags { get; set; }

    public long NewestPanel => (long)Math.Floor((Head + AheadM) / PanelM);
    public long OldestPanel => (long)Math.Floor((Head - BehindM) / PanelM);

    // This panel's place no longer changes, whatever the train does next short of backing up over it.
    public bool Settled(long panel) => (panel + 1) * (double)PanelM <= Head - JoinM;

    // How deep a panel still is, or again, in the ground: 1 out of sight, 0 it lies as it should.
    public float Sunk(long panel)
    {
        double near = panel * (double)PanelM, before = Head + AheadM - near, behind = near + PanelM - (Head - BehindM);
        return 1f - Math.Clamp((float)(Math.Min(before, behind) / SinkM), 0f, 1f);
    }

    // The front bogie is now `at` and points `ahead`. `ground` gives the rail's height at a place next to the way, for the
    // stretch behind a train that has not come from anywhere.
    public void Step(Vec3 at, Vec3 ahead, Func<Vec3, float> ground)
    {
        Vec3 moved = at - head;
        float far = moved.Length;
        if (count == 0 || !(far <= JumpM) || (far > SlipM && Math.Abs(Vec3.Dot(moved, ahead)) < 0.7f * far) ||
            Math.Abs(AcrossDeg(ahead)) > SpunDeg)
        {
            Lay(at, ahead, ground);
            return;
        }
        backed = Math.Clamp(backed - Vec3.Dot(moved, ahead), 0f, BackedM);
        if (backed >= BackedM)
            while (count > 2 && (at - points[Slot(count - 1)]).Length < JoinM) count--;

        int last = Slot(count - 1);
        head = at;
        if ((at - points[last]).Horizontal.Length < SettledM)
            points[last] = new Vec3(points[last].X, at.Y, points[last].Z); // it settles on its springs
        Vec3 on = at - points[last];
        float gap = on.Length;
        Head = Vec3.Dot(on, ahead) < 0f ? along[last] - gap : along[last] + gap;
        if (gap >= SpacingM) Append(at, Head);
        while (count > 2 && Head - along[Slot(1)] > KeepM) DropOldest();
        Extend(ahead, ground);
        LookAhead(ahead, ground, far);
    }

    // It stands here and has not come from anywhere: a straight way behind it.
    public void Lay(Vec3 at, Vec3 ahead, Func<Vec3, float> ground)
    {
        first = count = 0;
        backed = bend = slope = 0f;
        headingRad = Heading(ahead);
        head = at;
        Head = 100.0 * PanelM;
        Append(at, Head);
        Extend(ahead, ground);
        LookAhead(ahead, ground, float.PositiveInfinity);
        Laid++;
    }

    // The way for a peer that has not seen the train come: places from the front bogie on backwards.
    public void Tail(Vec3[] places)
    {
        for (int i = 0; i < places.Length; i++) places[i] = Behind(i * TailStepM);
    }

    // Another peer tells the way it saw the train come. It is taken over behind the front bogie as it stands on this peer (which
    // may be some metres behind the other's), unless it is the way that was seen here too. True when it was not.
    public bool Retrace(Vec3[] places, Vec3 ahead, Func<Vec3, float> ground)
    {
        int from = 0;
        while (from < places.Length && Vec3.Dot(places[from] - head, ahead) > -SpacingM) from++; // it has not been there yet
        if (from == places.Length || (places[from] - head).Length > JumpM) return false;
        bool strange = false;
        float length = 0f;
        for (int i = from; i < places.Length; i++)
        {
            length += ((i == from ? head : places[i - 1]) - places[i]).Length;
            strange |= (Behind(length) - places[i]).Horizontal.Length > StrangeM;
        }
        if (!strange) return false;

        first = count = 0;
        backed = 0f;
        Head = 100.0 * PanelM;
        double way = Head - length;
        for (int i = places.Length - 1; i >= from; i--)
        {
            Append(places[i], way);
            way += ((i == from ? head : places[i - 1]) - places[i]).Length;
        }
        Append(head, Head);
        Extend(ahead, ground);
        LookAhead(ahead, ground, float.PositiveInfinity);
        Laid++;
        return true;
    }

    // How far to the right of the rails it stands on the front bogie points.
    public float AcrossDeg(Vec3 ahead) => Wrap(Heading(ahead) - Heading(head - At(Head - LookM))) * (180f / MathF.PI);

    // Straight on behind the oldest place that is known, over the ground.
    private void Extend(Vec3 ahead, Func<Vec3, float> ground)
    {
        while (Head - along[Slot(0)] < NeedM && count < Capacity)
        {
            Vec3 tail = points[Slot(0)];
            Vec3 back = count > 1 ? (tail - At(along[Slot(0)] + 2.0 * BackStepM)).Horizontal : -ahead.Horizontal;
            back = back.Length > 1e-3f ? back.Normalized : new Vec3(0f, 0f, -1f);
            Vec3 next = tail + back * BackStepM;
            float most = SteepestTail * BackStepM;
            next = new Vec3(next.X, Math.Clamp(ground(next), tail.Y - most, tail.Y + most), next.Z);
            first = Slot(Capacity - 1);
            count++;
            points[first] = next;
            along[first] = along[Slot(1)] - (tail - next).Length;
        }
    }

    // Where the track goes on that is not laid yet: on in the same bend, from where the bogie points, and over the ground there.
    private void LookAhead(Vec3 ahead, Func<Vec3, float> ground, float moved)
    {
        Vec3 near = At(Head - LookM), far = At(Head - 2.0 * LookM);
        float way = Heading(head - near), before = Heading(near - far), turn = Wrap(way - before);
        bend = Math.Clamp(turn / LookM, -TightestBend, TightestBend);
        headingRad = way + (Lags ? turn * 0.5f : Math.Clamp(AcrossDeg(ahead), -WidestDeg, WidestDeg) * (MathF.PI / 180f));
        float rise = Math.Clamp((ground(At(Head + ReachM)) - head.Y) / ReachM, -SteepestAhead, SteepestAhead);
        slope += (rise - slope) * (1f - MathF.Exp(-moved / SlopeM));
    }

    // The place at this many metres of way, as the front bogie went over it.
    public Vec3 At(double way)
    {
        if (way >= Head)
        {
            float on = (float)(way - Head);
            float to = headingRad + bend * on * 0.5f; // the chord of the bend
            return head + new Vec3(MathF.Sin(to) * on, slope * on, MathF.Cos(to) * on);
        }
        int low = 0, high = count - 1;
        if (way <= along[Slot(0)])
        {
            Vec3 tail = points[Slot(0)];
            if (count < 2) return tail;
            Vec3 back = tail - points[Slot(1)];
            return back.Length > 1e-3f ? tail + back.Normalized * (float)(along[Slot(0)] - way) : tail;
        }
        if (way >= along[Slot(high)]) return Between(points[Slot(high)], along[Slot(high)], head, Head, way);
        while (high - low > 1)
        {
            int middle = (low + high) / 2;
            if (along[Slot(middle)] <= way) low = middle;
            else high = middle;
        }
        return Between(points[Slot(low)], along[Slot(low)], points[Slot(high)], along[Slot(high)], way);
    }

    // The place on the rails this far behind the front bogie (ahead of it when negative).
    public Vec3 Behind(float metres) => At(Head - metres);

    // Stands every car on its two bogies, nose to tail. In a curve the couplings swing out and apart, so each car is drawn up
    // to the one before it until the drawbar reaches again.
    public void Stand(TrainStand[] cars)
    {
        float drawn = 0f;
        for (int i = 0; i < cars.Length; i++)
        {
            TrainCar car = TrainCar.All[i];
            for (int pass = i == 0 ? DrawPasses : 0; pass <= DrawPasses; pass++)
            {
                Vec3 front = Behind(car.Front - drawn), rear = Behind(car.Rear - drawn);
                cars[i] = new TrainStand((front + rear) * 0.5f, (front - rear).Normalized, car.Front - drawn, car.Rear - drawn);
                if (pass == DrawPasses) break;
                float apart = (cars[i - 1].Middle - cars[i - 1].Forward * TrainCar.All[i - 1].Pin - cars[i].Middle - cars[i].Forward * car.Pin).Length;
                drawn = Math.Clamp(drawn + apart - TrainCar.DrawbarM, 0f, MostDrawnM * i);
            }
        }
    }

    // How this panel lies: its two ends, and in which step it is bent (positive: to the right going forward).
    public void Panel(long panel, out Vec3 from, out Vec3 to, out int bent)
    {
        double joint = panel * (double)PanelM;
        from = At(joint);
        to = At(joint + PanelM);
        Vec3 chord = (to - from).Horizontal.Normalized, middle = At(joint + PanelM * 0.5) - (from + to) * 0.5f;
        float toRight = middle.X * chord.Z - middle.Z * chord.X; // a right-hand bend bulges to the left of its chord
        float curvature = -toRight * 8f / (PanelM * PanelM);
        bent = Math.Clamp((int)MathF.Round(curvature / BendStep), -MostBent, MostBent);
    }

    // Where a point of the straight panel goes when it is bent; x to the right and z forward of its middle. Its two ends
    // stay on their joints and stand square to the curve, so that neighbours meet.
    public static void Bend(int bent, ref float x, ref float z)
    {
        const float half = PanelM * 0.5f;
        float curvature = bent * BendStep, turn = curvature * z, across = x;
        x = curvature * (z * z - half * half) * 0.5f + across * MathF.Cos(turn);
        z -= across * MathF.Sin(turn);
    }

    private void Append(Vec3 at, double way)
    {
        if (count == Capacity) DropOldest();
        int slot = Slot(count++);
        points[slot] = at;
        along[slot] = way;
    }

    private void DropOldest()
    {
        first = Slot(1);
        count--;
    }

    private int Slot(int index) => (first + index) % Capacity;

    private static Vec3 Between(Vec3 a, double from, Vec3 b, double to, double way) =>
        to - from > 1e-6 ? Vec3.Lerp(a, b, (float)((way - from) / (to - from))) : a;

    internal static float Heading(Vec3 v) => MathF.Atan2(v.X, v.Z);

    internal static float Wrap(float rad)
    {
        while (rad > MathF.PI) rad -= 2f * MathF.PI;
        while (rad < -MathF.PI) rad += 2f * MathF.PI;
        return rad;
    }
}

// How fast the front bogie turns, on the peer that drives the train. The game steers every vehicle as if it could turn on the
// spot, by a torque that knows no speed; a train takes its curves wider, and wider still the faster it goes. But its drivers
// steer at a point and take it as reached within 20 m, so held to one radius they would circle it for ever: after most of a
// turn the curve tightens.
internal sealed class TrainHelm
{
    public const float RadiusM = 35f;         // the bogies turn 10 degrees under their cars
    public const float TightestM = 16f;
    public const float SidewaysMps2 = 5f;
    public const float CreepDegPerS = 1.5f;   // at a standstill
    private const float PatienceDeg = 200f, GiveInDeg = 120f, ForgetDegPerM = 0.4f, MostSidewaysMps2 = 12f;
    private const float BackDegPerS = 25f, BackLookM = 5f, DegPerRad = 180f / MathF.PI;
    private const float FullLock = DegPerRad / RadiusM; // degrees a metre
    private const float EaseM = 8f, EaseMinMs = 4f; // of way into a full curve and out of it; no longer when slower
    private const float PushDegPerS = 8f, PushEase = 0.2f; // more than the game's torque can add in one step was a blow

    private float turned; // one way, less what it has driven since
    private float curve;  // degrees a metre
    private float push;   // degrees a second that the game adds in one physics step
    private float set = float.NaN;

    public float LimitDegPerS(float speedMs)
    {
        float speed = Math.Abs(speedMs);
        float give = Math.Clamp((Math.Abs(turned) - PatienceDeg) / GiveInDeg, 0f, 1f);
        float radius = MathF.Max(RadiusM + (TightestM - RadiusM) * give,
            speed * speed / (SidewaysMps2 + (MostSidewaysMps2 - SidewaysMps2) * give));
        return MathF.Max(CreepDegPerS, speed / radius * DegPerRad);
    }

    // The turn rate for the wheel's position (-1 hard left, 1 hard right), or, backing up, the one that keeps the train on its
    // own track whatever the driver does.
    public float Hold(float wheel, float speedMs, Vec3 at, Vec3 ahead, TrainWay way, float seconds)
    {
        float rate;
        if (speedMs < -0.2f)
        {
            // the arc from here to its track a few metres back
            Vec3 track = (at - way.At(way.Head - BackLookM)).Horizontal;
            float off = TrainWay.Wrap(TrainWay.Heading(track) - TrainWay.Heading(ahead));
            float most = MathF.Max(BackDegPerS, -speedMs / TightestM * DegPerRad);
            rate = Math.Clamp(-speedMs * 2f * MathF.Sin(off) / MathF.Max(track.Length, 1f) * DegPerRad, -most, most);
            curve = Math.Clamp(rate / speedMs, -FullLock, FullLock); // from which it eases into the wheel when it drives on
        }
        else
        {
            float across = way.AcrossDeg(ahead);
            if (Math.Abs(across) > TrainWay.WidestDeg && across * wheel > 0f) wheel = 0f; // turning at a standstill
            float limit = LimitDegPerS(speedMs), speed = MathF.Max(speedMs, EaseMinMs);
            float ease = FullLock * speed * seconds / EaseM;
            curve = Math.Clamp(Math.Clamp(wheel, -1f, 1f) * limit / speed, curve - ease, curve + ease);
            rate = Math.Clamp(curve * speed, -limit, limit);
        }
        turned += rate * seconds;
        float forget = MathF.Min(Math.Abs(turned), ForgetDegPerM * Math.Abs(speedMs) * seconds);
        turned -= turned < 0f ? -forget : forget;
        return rate;
    }

    // What to give the body before a physics step so that it turns at `rate` in it: the game's own steering torque comes on top,
    // as much as it did in the step before (`spin` is what the body does now).
    public float Before(float rate, float spin)
    {
        if (!float.IsNaN(set)) push += (Math.Clamp(spin - set, -PushDegPerS, PushDegPerS) - push) * PushEase;
        return set = rate - push;
    }

    // It has been moved by others since.
    public void LetGo()
    {
        set = float.NaN;
        push = curve = turned = 0f;
    }
}

/// <summary>
/// Pure-domain hysteresis lock and spline guidance keeping an AT-86 armoured train centered on permanent map rails
/// and suppressing its pop-up track panels while riding real tracks.
/// </summary>
internal sealed class TrainRailLock
{
    public const float SnapEnterM = 4.5f;
    public const float SnapExitM = 7.5f;
    public const float EnterHeadingDeg = 35f;
    public const float ExitHeadingDeg = 55f;
    public const float FullSnapM = 1.5f;

    private const float BlendRatePerS = 2.5f;
    private const float HeadingGainPerM = 0.14f;     // critically damped with LateralGainPerM2 (zeta = 1.0)
    private const float LateralGainPerM2 = 0.0049f;  // natural spatial frequency 0.07 rad/m (~14 m settling)
    private const float MaxSteerCurvature = 1f / TrainHelm.RadiusM;
    private const float ElevatedAuthority = 0.95f;
    private const float GroundAuthority = 0.85f;
    private const float OverrideAuthority = 0.35f;
    private const float HandsFreeWheelThreshold = 0.05f;
    private const float OverrideWheelThreshold = 0.75f;
    private const float OverrideDiffThreshold = 0.85f;
    private const float EaseMinMs = 4f;
    private const float DegPerRad = 180f / MathF.PI;

    private static readonly float EnterMinCos = MathF.Cos(EnterHeadingDeg * (MathF.PI / 180f));
    private static readonly float ExitMinCos = MathF.Cos(ExitHeadingDeg * (MathF.PI / 180f));

    public bool Locked { get; private set; }
    public float SnapBlend { get; private set; }
    public MapRailSample Current { get; private set; }
    public bool SuppressTrackBed => Locked;
    public bool IsBlending => Locked ? SnapBlend < 0.999f : SnapBlend > 0.001f;
    public float SearchRadiusM => Locked ? SnapExitM : SnapEnterM;

    public void Reset()
    {
        Locked = false;
        SnapBlend = 0f;
        Current = default;
    }

    /// <summary>
    /// Updates rail-lock hysteresis from the nearest permanent rail sample (if any) and returns the smoothly snapped
    /// railhead position and forward direction for <see cref="TrainWay"/>.
    /// </summary>
    public Vec3 Update(Vec3 globalPos, Vec3 forward, bool hasSample, in MapRailSample sample, float dt, bool immediate, out Vec3 snappedForward)
    {
        Vec3 fwdH = forward.Horizontal;
        float fwdLen = fwdH.Length;
        Vec3 fwdUnit = fwdLen > 1e-4f ? fwdH / fwdLen : Vec3.Forward;

        bool valid = false;
        if (hasSample)
        {
            float maxDist = Locked ? SnapExitM : SnapEnterM;
            float minCos = Locked ? ExitMinCos : EnterMinCos;
            Vec3 tanH = sample.Forward.Horizontal;
            float tanLen = tanH.Length;
            if (tanLen > 1e-4f)
            {
                float cos = MathF.Abs(Vec3.Dot(fwdUnit, tanH / tanLen));
                valid = sample.DistanceM <= maxDist && cos >= minCos;
            }
        }

        if (valid)
        {
            Locked = true;
            Current = sample;
            float targetBlend = sample.DistanceM <= FullSnapM
                ? 1f
                : Math.Clamp(1f - (sample.DistanceM - FullSnapM) / (SnapExitM - FullSnapM) * 0.65f, 0.25f, 1f);
            SnapBlend = immediate ? targetBlend : MoveTowards(SnapBlend, targetBlend, MathF.Max(dt, 0f) * BlendRatePerS);
        }
        else
        {
            Locked = false;
            Current = default;
            SnapBlend = immediate ? 0f : MoveTowards(SnapBlend, 0f, MathF.Max(dt, 0f) * BlendRatePerS);
        }

        if (!valid || SnapBlend <= 1e-4f)
        {
            snappedForward = forward;
            return globalPos;
        }

        Vec3 blendedPos = Vec3.Lerp(globalPos, sample.Position, SnapBlend);
        Vec3 blendedFwd = Vec3.Lerp(forward, sample.Forward, SnapBlend).Normalized;
        snappedForward = blendedFwd.Length > 1e-4f ? blendedFwd : forward;
        return blendedPos;
    }

    /// <summary>
    /// Computes steering wheel input in [-1, 1] blending driver intent with critically damped permanent-rail guidance.
    /// </summary>
    public static float GuideWheel(float driverWheel, float speedMs, Vec3 forward, in MapRailSample sample, float limitDegPerS)
    {
        float absSpeed = MathF.Abs(speedMs);
        float maxDegPerM = limitDegPerS / MathF.Max(absSpeed, EaseMinMs);
        if (maxDegPerM <= 1e-4f) return Math.Clamp(driverWheel, -1f, 1f);

        float trackHeading = TrainWay.Heading(sample.Forward);
        float trainHeading = TrainWay.Heading(forward);
        float headingErrRad = TrainWay.Wrap(trackHeading - trainHeading);

        float desiredCurvature = Math.Clamp(
            sample.Curvature + HeadingGainPerM * headingErrRad - LateralGainPerM2 * sample.LateralM,
            -MaxSteerCurvature,
            MaxSteerCurvature);
        float guideWheel = Math.Clamp(desiredCurvature * DegPerRad / maxDegPerM, -1f, 1f);

        float clampedDriver = Math.Clamp(driverWheel, -1f, 1f);
        float authority;
        if (MathF.Abs(clampedDriver) < HandsFreeWheelThreshold)
        {
            authority = 1f;
        }
        else if (sample.Elevated)
        {
            authority = ElevatedAuthority;
        }
        else if (MathF.Abs(clampedDriver) >= OverrideWheelThreshold &&
                 MathF.Abs(clampedDriver - guideWheel) >= OverrideDiffThreshold)
        {
            authority = OverrideAuthority;
        }
        else
        {
            authority = GroundAuthority;
        }

        return Math.Clamp(guideWheel * authority + clampedDriver * (1f - authority), -1f, 1f);
    }

    private static float MoveTowards(float current, float target, float maxDelta) =>
        current < target ? MathF.Min(current + maxDelta, target) : MathF.Max(current - maxDelta, target);
}
