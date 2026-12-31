using System;
using BoscaliSummer.Core.Ai.Chatter;

namespace BoscaliSummer.Tests.Suites;

internal static class RadioVoiceChainTests
{
    private const float Rate = 48000f;

    public static void Run()
    {
        TestRunner.BeginSuite("Radio voice chain");

        TestRunner.Run("Every channel keeps quiet and loud callers audible, level and inside full scale", () =>
        {
            foreach (ChatterChannel channel in Enum.GetValues(typeof(ChatterChannel)))
                foreach (float strain in new[] { 0f, 1f })
                {
                    float loud = Tone(channel, strain, 1000f, 0.8f), quiet = Tone(channel, strain, 1000f, 0.08f);
                    TestRunner.Assert(loud > 0.12f && loud < 0.6f, channel + " loud level " + loud);
                    TestRunner.Assert(quiet > loud * 0.3f, channel + " a quiet caller is levelled up: " + quiet + " of " + loud);
                }
        });

        TestRunner.Run("The channel's band is cut on both sides", () =>
        {
            float voice = Tone(ChatterChannel.Tower, 0f, 1000f, 0.02f);
            TestRunner.Assert(Tone(ChatterChannel.Tower, 0f, 60f, 0.02f) < voice * 0.35f, "rumble");
            TestRunner.Assert(Tone(ChatterChannel.Tower, 0f, 9000f, 0.02f) < voice * 0.35f, "treble");
        });

        TestRunner.Run("An unkeyed radio is silent", () =>
        {
            var chain = new RadioVoiceChain();
            chain.Set(ChatterBusProfile.For(ChatterChannel.Enemy), 1f, Rate);
            chain.Clear();
            for (int i = 0; i < 4800; i++) TestRunner.AssertEqual(0f, chain.Next(0f), "before the call");
            for (int i = 0; i < 4800; i++) chain.Next((float)Math.Sin(i * 0.13) * 0.5f);
            float last = 1f;
            for (int i = 0; i < 48000; i++) last = chain.Next(0f);
            TestRunner.Assert(Math.Abs(last) < 1e-4f, "after the call: " + last);
        });

        TestRunner.Run("Only calls from a dying transmitter break up", () =>
        {
            TestRunner.AssertEqual(1f, ChatterBusProfile.Strain("allied.lastwords"), "last words");
            TestRunner.AssertEqual(0f, ChatterBusProfile.Strain("wing.splash"), "a kill call");
            TestRunner.AssertEqual(0f, ChatterBusProfile.Strain(null), "no event");
        });
    }

    // RMS of the last of two seconds.
    private static float Tone(ChatterChannel channel, float strain, float hz, float amplitude)
    {
        var chain = new RadioVoiceChain();
        chain.Set(ChatterBusProfile.For(channel), strain, Rate);
        chain.Clear();
        double sum = 0;
        for (int i = 0; i < 96000; i++)
        {
            float y = chain.Next(amplitude * (float)Math.Sin(2 * Math.PI * hz * i / Rate));
            if (float.IsNaN(y) || Math.Abs(y) > 1f) throw new InvalidOperationException(channel + " left full scale");
            if (i >= 48000) sum += y * y;
        }
        return (float)Math.Sqrt(sum / 48000);
    }
}
