using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class AirDeckMotionTests
{
    // Written out by the kit's tools/air_deck.py, whose table moved both fighters through the finished model without a touch:
    // recovery?, second, FS-20?, hatch, belly, line, spine, claw, boom, car, arms, then station, height and pitch of the fighter (0 = gone).
    private static readonly float[,] fromModel =
    {
        { 0f, 0f, 0f, 0.0000f, 0.0000f, 0.0000f, 6.2000f, 1.0000f, 0.0000f, -51.2000f, 0.0000f, -25.3000f, 8.2950f, 0.0000f },
        { 0f, 4f, 0f, 0.8960f, 0.8438f, 0.0000f, 2.7525f, 1.0000f, 0.0000f, -51.2000f, 0.0000f, -25.3000f, 4.8475f, 0.0000f },
        { 0f, 7f, 0f, 1.0000f, 1.0000f, 0.4700f, 1.9000f, 1.0000f, 0.0000f, -51.2000f, 0.0000f, -30.0942f, 3.9950f, 0.0000f },
        { 0f, 12f, 0f, 1.0000f, 1.0000f, 1.0000f, -4.1077f, 1.0000f, 0.0000f, -51.2000f, 0.0000f, -35.5000f, -2.0127f, 0.0000f },
        { 0f, 16f, 0f, 1.0000f, 1.0000f, 1.0000f, -15.6000f, 1.0000f, 0.0000f, -51.2000f, 0.0000f, -35.5000f, -13.5050f, 0.0000f },
        { 0f, 17.5f, 0f, 1.0000f, 1.0000f, 1.0000f, -14.9999f, 0.0000f, 0.0000f, -51.2000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f },
        { 0f, 22f, 0f, 0.9657f, 0.1562f, 0.9570f, 1.9000f, 0.0000f, 0.0000f, -51.2000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f },
        { 0f, 24.5f, 0f, 0.2593f, 0.0000f, 0.1562f, 4.0500f, 0.5000f, 0.0000f, -51.2000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f },
        { 0f, 26f, 0f, 0.0000f, 0.0000f, 0.0000f, 6.2000f, 1.0000f, 0.0000f, -51.2000f, 0.0000f, 0.0000f, 0.0000f, 0.0000f },
        { 1f, 1f, 0f, 0.0000f, 0.0000f, 1.0000f, 1.9000f, 0.0000f, 1.0000f, -101.0000f, 0.9259f, -101.0000f, 0.6850f, 0.0000f },
        { 1f, 9f, 0f, 0.0000f, 0.0000f, 1.0000f, 1.9000f, 0.0000f, 1.0000f, -52.4815f, 1.0000f, -53.0222f, 1.3196f, 0.1203f },
        { 1f, 14f, 0f, 0.0000f, 0.0000f, 1.0000f, 0.9147f, 0.0000f, 0.0741f, -35.5000f, 1.0000f, -35.5000f, 2.3050f, 0.0000f },
        { 1f, 15.8f, 0f, 0.0000f, 0.0000f, 1.0000f, 0.2100f, 1.0000f, 0.0000f, -35.5000f, 0.3520f, -35.5000f, 2.3050f, 0.0000f },
        { 1f, 20f, 0f, 0.0000f, 0.0000f, 0.5300f, 1.9000f, 1.0000f, 0.0000f, -48.7469f, 0.0000f, -30.7058f, 3.9950f, 0.0000f },
        { 1f, 25f, 0f, 0.0000f, 0.0000f, 0.0000f, 6.2000f, 1.0000f, 0.0000f, -51.2000f, 0.0000f, -25.3000f, 8.2950f, 0.0000f },
        { 1f, 9f, 1f, 0.0000f, 0.0000f, 1.0000f, 1.9000f, 0.0000f, 1.0000f, -52.4815f, 1.0000f, -52.9212f, 0.4847f, 0.1203f },
        { 1f, 17f, 1f, 0.0000f, 0.0000f, 1.0000f, 1.0605f, 1.0000f, 0.0000f, -35.5000f, 0.0000f, -35.5000f, 2.0645f, 0.0000f },
        { 1f, 23f, 1f, 0.0000f, 0.0000f, 0.0000f, 3.5924f, 1.0000f, 0.0000f, -51.2000f, 0.0000f, -25.3000f, 4.5964f, 0.0000f },
    };

    public static void Run()
    {
        TestRunner.BeginSuite("Groza stern air deck motion");

        TestRunner.Run("The game moves the deck exactly as the checked model does", () =>
        {
            for (int row = 0; row < fromModel.GetLength(0); row++)
            {
                bool recovery = fromModel[row, 0] > 0f;
                float t = fromModel[row, 1];
                AirDeckFighter fighter = AirDeckFighter.Of(fromModel[row, 2] > 0f ? "SmallFighter1" : "Fighter1");
                AirDeckPose now = recovery ? AirDeckMotion.Recover(t, fighter) : AirDeckMotion.Launch(t);
                float[] pose = { now.Hatch, now.Belly, now.Line, now.Spine, now.Claw, now.Boom, now.Car, now.Arms };
                for (int i = 0; i < pose.Length; i++) TestRunner.AssertNear(fromModel[row, 3 + i], pose[i], .001f, $"row {row} value {i}");
                if (fromModel[row, 11] == 0f) continue;
                (float station, float height, float pitch) = AirDeckMotion.Seat(now, 0, recovery && t < AirDeckMotion.Grip, fighter);
                TestRunner.AssertNear(fromModel[row, 11], station, .001f, $"row {row} station");
                TestRunner.AssertNear(fromModel[row, 12], height, .001f, $"row {row} height");
                TestRunner.AssertNear(fromModel[row, 13], pitch, .001f, $"row {row} pitch");
            }
        });

        TestRunner.Run("One job starts where the one before it ends", () =>
        {
            foreach (string key in new[] { "Fighter1", "SmallFighter1" })
            {
                AirDeckFighter fighter = AirDeckFighter.Of(key);
                Same(AirDeckPose.Rest, AirDeckMotion.Launch(0f), "launch start");
                Same(AirDeckPose.Rest, AirDeckMotion.Launch(AirDeckMotion.LaunchEnd), "launch end");
                Same(AirDeckPose.Rest, AirDeckMotion.Prepare(0f), "prepare start");
                Same(AirDeckMotion.Prepare(AirDeckMotion.PrepareEnd), AirDeckMotion.Recover(0f, fighter), "catch");
                Same(AirDeckPose.Rest, AirDeckMotion.Recover(AirDeckMotion.RecoverEnd, fighter), "recover end");

                // The fighter changes hands without a jump: off the car, on to the crane.
                AirDeckPose grip = AirDeckMotion.Recover(AirDeckMotion.Grip, fighter);
                var car = AirDeckMotion.Seat(grip, 1, true, fighter);
                var crane = AirDeckMotion.Seat(grip, 1, false, fighter);
                TestRunner.AssertNear(car.Station, crane.Station, .001f, key + " station at the grip");
                TestRunner.AssertNear(car.Height, crane.Height, .001f, key + " height at the grip");
            }
        });
    }

    private static void Same(in AirDeckPose a, in AirDeckPose b, string label)
    {
        TestRunner.AssertNear(a.Hatch, b.Hatch, .001f, label + " hatch");
        TestRunner.AssertNear(a.Belly, b.Belly, .001f, label + " belly");
        TestRunner.AssertNear(a.Line, b.Line, .001f, label + " line");
        TestRunner.AssertNear(a.Spine, b.Spine, .001f, label + " spine");
        TestRunner.AssertNear(a.Claw, b.Claw, .001f, label + " claw");
        TestRunner.AssertNear(a.Boom, b.Boom, .001f, label + " boom");
        TestRunner.AssertNear(a.Car, b.Car, .001f, label + " car");
        TestRunner.AssertNear(a.Arms, b.Arms, .001f, label + " arms");
    }
}
