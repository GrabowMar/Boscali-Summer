using BoscaliSummer.Core.Effects.Immersion;

namespace BoscaliSummer.Tests.Suites;

internal static class PilotEyesTests
{
    private const float Dt = 1f / 60f;

    private static PilotCue Fly(PilotPhysiology p, float seconds, float injury = 0f, bool blast = false)
    {
        PilotCue cues = PilotCue.None;
        for (float t = 0f; t < seconds; t += Dt)
            cues |= p.Step(new PilotVitalsSample { G = 1f, HasVanilla = true, BloodPressure = 1f, Stamina = 1f, Conscious = true, Injury = injury, Blast = blast && t == 0f }, Dt);
        return cues;
    }

    public static void Run()
    {
        TestRunner.BeginSuite("The pilot's eyes");

        TestRunner.Run("A calm pilot sees clearly", () =>
        {
            var p = new PilotPhysiology();
            Fly(p, 5f);
            TestRunner.Assert(p.Daze01 == 0f && p.Tunnel01 == 0f && p.Beat01 == 0f, "nothing on the eyes");
        });

        TestRunner.Run("A wound dazes, throbs and clears, but a hurt pilot keeps a narrower view", () =>
        {
            var p = new PilotPhysiology();
            Fly(p, 1f);
            PilotCue cues = Fly(p, 1f, .2f);
            TestRunner.Assert(p.Daze01 > .35f && p.Tunnel01 > .35f, $"dazed {p.Daze01}, tunnel {p.Tunnel01}");
            TestRunner.Assert((cues & PilotCue.Heartbeat) != 0, "the heart is heard");
            Fly(p, 60f, .2f);
            TestRunner.Assert(p.Daze01 == 0f, "the daze has gone");
            TestRunner.Assert(p.Tunnel01 > .05f && p.Tunnel01 < .15f, $"the wound stays: {p.Tunnel01}");
        });

        TestRunner.Run("A near blast dazes without a wound, and an old wound does not strike again on boarding", () =>
        {
            var p = new PilotPhysiology();
            Fly(p, .5f, 0f, true);
            TestRunner.Assert(p.Daze01 > .25f, "dazed by the blast");
            p.Reset();
            Fly(p, .5f, .6f);
            TestRunner.Assert(p.Daze01 == 0f, "no new blow");
        });
    }
}
