using System;

namespace BoscaliSummer.Features.Airframes.Domain;

// Where every part of the stern air deck stands at one moment. Heights and stations are metres in the ship's frame, the rest shares.
internal struct AirDeckPose
{
    internal float Hatch, Belly, Line, Spine, Claw, Boom, Car, Arms;

    internal static AirDeckPose Rest => new AirDeckPose { Spine = AirDeckMotion.Stow, Claw = 1f, Car = AirDeckMotion.Park };
}

// A fighter the deck can carry, measured from the ground under its middle: belly, spine (where the claws hold) and highest point.
internal readonly struct AirDeckFighter
{
    internal readonly float Belly, Spine, Top;
    private AirDeckFighter(float belly, float spine, float top) { Belly = belly; Spine = spine; Top = top; }

    internal static AirDeckFighter Of(string key) => key == "SmallFighter1"
        ? new AirDeckFighter(1.04f, 3.12f, 4.124f)      // FS-20
        : new AirDeckFighter(1.39f, 3.22f, 5.315f);     // FS-12
}

// How a fighter moves through the stern bay, second by second. The kit's tools/air_deck.py holds the same table and runs it
// against the model, so the two change together (AirDeckMotionTests compares them).
internal static class AirDeckMotion
{
    internal const float Drop = 16.2f, Grip = 15.3f, RampFree = 16f, LaunchEnd = 26f, PrepareEnd = 11f, RecoverEnd = 25f;
    internal const float Deck = -2.2f, Hub = -35.5f, BerthForward = -25.3f, BerthAft = -45.7f;
    internal const float Catch = -101f, Park = -51.2f, Stow = 6.2f, Reach = 13.8f, RampTurn = 23.6f;
    private const float Transit = 1.9f, Release = -15.6f, Level = -3.82f, Crest = -44.6f, Foot = -58f, Wheels = 2.45f, Cushion = .58f;
    private const float OnCar = float.NaN; // the spine's height while the fighter lies on the car

    // Four numbers a step: from second, to second, from value, to value; every step eased at both ends.
    private static readonly float[]
        launchHatch = { 0f, 5f, 0f, 1f, 21.5f, 26f, 1f, 0f },
        launchBelly = { 1f, 5f, 0f, 1f, 19f, 23f, 1f, 0f },
        launchLine = { 4.6f, 9.6f, 0f, 1f, 21.5f, 25.5f, 1f, 0f },
        launchSpine = { 1.5f, 5f, Stow, Transit, 9.4f, 16f, Transit, Release, 17f, 21.5f, Release, Transit, 23f, 26f, Transit, Stow },
        launchClaw = { 16f, 16.4f, 1f, 0f, 24f, 25f, 0f, 1f },
        prepareBoom = { 0f, 6f, 0f, 1f },
        prepareCar = { 1f, 11f, Park, Catch },
        prepareLine = { 2.5f, 7.5f, 0f, 1f },
        prepareSpine = { 0f, 3f, Stow, Transit },
        prepareClaw = { 0f, 1f, 1f, 0f },
        recoverArms = { 0f, 1.2f, 0f, 1f, 15.2f, 16.2f, 1f, 0f },
        recoverCar = { 1f, 13f, Catch, Hub, 17f, 21f, Hub, Park },
        recoverBoom = { 9f, 15f, 1f, 0f },
        recoverClaw = { 14.8f, 15.3f, 0f, 1f },
        recoverLine = { 17.6f, 22.6f, 1f, 0f },
        recoverSpine = { 13f, 14.8f, Transit, OnCar, 16.2f, 18f, OnCar, Transit, 21.5f, 25f, Transit, Stow };

    private static float At(float[] steps, float t, float onCar = 0f)
    {
        float value = 0f;
        for (int i = 0; i < steps.Length; i += 4)
        {
            if (i > 0 && t < steps[i]) break;
            float a = float.IsNaN(steps[i + 2]) ? onCar : steps[i + 2], b = float.IsNaN(steps[i + 3]) ? onCar : steps[i + 3];
            float k = Math.Min(1f, Math.Max(0f, (t - steps[i]) / (steps[i + 1] - steps[i])));
            value = a + (b - a) * k * k * (3f - 2f * k);
        }
        return value;
    }

    internal static AirDeckPose Launch(float t) => new AirDeckPose
    {
        Hatch = At(launchHatch, t), Belly = At(launchBelly, t), Line = At(launchLine, t), Spine = At(launchSpine, t),
        Claw = At(launchClaw, t), Car = Park,
    };

    // The car runs out and waits for a fighter.
    internal static AirDeckPose Prepare(float t) => new AirDeckPose
    {
        Boom = At(prepareBoom, t), Car = At(prepareCar, t), Line = At(prepareLine, t), Spine = At(prepareSpine, t), Claw = At(prepareClaw, t),
    };

    // From the catch until the fighter hangs in its berth.
    internal static AirDeckPose Recover(float t, AirDeckFighter fighter) => new AirDeckPose
    {
        Arms = At(recoverArms, t), Car = At(recoverCar, t), Boom = At(recoverBoom, t), Claw = At(recoverClaw, t), Line = At(recoverLine, t),
        Spine = At(recoverSpine, t, Deck + Cushion + fighter.Spine - fighter.Belly),
    };

    private static float Rail(float station) => Deck + (Level - Deck) * Math.Min(1f, Math.Max(0f, (station - Crest) / (Foot - Crest)));

    // The car follows the slope of the rails: height of its middle, pitch in radians, nose up.
    internal static (float Height, float Pitch) Ride(float station)
    {
        float aft = Rail(station - Wheels), fore = Rail(station + Wheels);
        return ((aft + fore) * .5f, (float)Math.Atan2(fore - aft, 2f * Wheels));
    }

    internal static float Berth(int berth) => berth == 0 ? BerthForward : BerthAft;
    internal static float LineShift(int berth, float line) => (Hub - Berth(berth)) * line;

    // Station and height of the fighter's highest point over its middle, and its pitch: hanging from its crane, or on the car.
    internal static (float Station, float Height, float Pitch) Seat(in AirDeckPose now, int berth, bool onCar, AirDeckFighter fighter)
    {
        if (!onCar) return (Berth(berth) + LineShift(berth, now.Line), now.Spine - fighter.Spine + fighter.Top, 0f);
        (float height, float pitch) = Ride(now.Car);
        float up = Cushion - fighter.Belly + fighter.Top;
        return (now.Car - (float)Math.Sin(pitch) * up, height + (float)Math.Cos(pitch) * up, pitch);
    }
}
