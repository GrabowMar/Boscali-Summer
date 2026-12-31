using BoscaliSummer.Features.Cockpit.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class HudBootTests
{
    private const int All = (1 << HudBootRules.Parts) - 1;
    private const float Tol = 1e-4f;

    private static int Bit(HudBootPart part) => 1 << (int)part;

    private static float[] NoGame()
    {
        var reveal = new float[HudBootRules.Parts];
        for (int i = 0; i < reveal.Length; i++) reveal[i] = -1f;
        return reveal;
    }

    public static void Run()
    {
        TestRunner.BeginSuite("HUD start-up timeline (follows the game's 0.35 helmet start-up)");

        TestRunner.Run("Unfold curve and landing pulse match the game's", () =>
        {
            TestRunner.AssertNear(0f, HudBootRules.Ease(0f), Tol, "ease starts folded");
            TestRunner.AssertNear(0.875f, HudBootRules.Ease(0.5f), Tol, "ease is 1-(1-p)^3");
            TestRunner.AssertNear(1f, HudBootRules.Ease(2f), Tol, "ease clamps");
            TestRunner.AssertNear(1f, HudBootRules.Pulse(0f), Tol, "pulse starts lit");
            TestRunner.AssertNear(0.25f, HudBootRules.Pulse(0.075f), Tol, "first dip");
            TestRunner.AssertNear(1f, HudBootRules.Pulse(0.15f), Tol, "back up");
            TestRunner.AssertNear(0.25f, HudBootRules.Pulse(0.225f), Tol, "second dip");
            TestRunner.AssertNear(1f, HudBootRules.Pulse(0.3f), Tol, "steady after two dips");
            TestRunner.AssertNear(1f, HudBootRules.Pulse(-1f), Tol, "no pulse before landing");
            TestRunner.AssertNear(0f, HudBootRules.RevealOfScale(HudBootRules.StartScale), Tol, "start scale is folded");
            TestRunner.AssertNear(1f, HudBootRules.RevealOfScale(1f), Tol, "rest scale is unfolded");
        });

        TestRunner.Run("A block draws itself on after the unfold has reached it, and is whole without a start-up", () =>
        {
            var t = new HudBootTimeline();
            t.Update(0f, true, 7, All, false, false, false, NoGame());
            TestRunner.AssertNear(0f, t.Drawn(HudBootPart.Cues, 0f), Tol, "nothing drawn during the lead");
            float reached = HudBootRules.SweepLeadS + HudBootRules.UnfoldS;
            t.Update(reached, true, 7, All, false, false, false, NoGame());
            TestRunner.AssertNear(HudBootRules.Ease(0.5f), t.Drawn(HudBootPart.Cues, reached + HudBootRules.DrawS * 0.5f), Tol, "half way through its time");
            TestRunner.AssertNear(1f, t.Drawn(HudBootPart.Cues, reached + HudBootRules.DrawS), Tol, "whole at the end");
            t.Update(reached, false, 7, All, false, false, false, NoGame());
            TestRunner.AssertNear(1f, t.Drawn(HudBootPart.Airframe, reached), Tol, "whole at once with the start-up off");
        });

        TestRunner.Run("Weapon switching passes over empty stations", () =>
        {
            bool[] spent = { false, true, true, false };
            TestRunner.Assert(StoresMath.Next(spent, 0, 1) == 3 && StoresMath.Next(spent, 3, 1) == 0, "forward");
            TestRunner.Assert(StoresMath.Next(spent, 0, -1) == 3 && StoresMath.Next(spent, 3, -1) == 0, "backward");
            TestRunner.Assert(StoresMath.Next(new[] { true, false, true }, 1, 1) == 1, "the only loaded one stays");
            TestRunner.Assert(StoresMath.Next(new[] { true, true, true }, 2, 1) == 0 && StoresMath.Next(new[] { true, true, true }, 0, -1) == 2, "all empty: one on, as in the game");
            TestRunner.Assert(!StoresMath.Empty(0, 0) && StoresMath.Empty(0, 2), "a laser counts no rounds and is never empty");
        });

        TestRunner.Run("Air start sweeps the blocks on clockwise, one after another", () =>
        {
            var t = new HudBootTimeline();
            float[] none = NoGame();
            t.Update(0f, true, 7, All, false, false, false, none);
            TestRunner.Assert(t.Mode == HudBootMode.Sweep, "a fresh aircraft starts the sweep");
            TestRunner.AssertNear(0f, t.Alpha(HudBootPart.Cues, 0f), Tol, "dark during the lead");
            TestRunner.AssertNear(0f, t.BoardReveal(), Tol, "board folded during the lead");

            float cuesDone = HudBootRules.SweepLeadS + HudBootRules.UnfoldS + 0.001f;
            t.Update(cuesDone, true, 7, All, false, false, false, none);
            TestRunner.Assert(t.Landed == Bit(HudBootPart.Cues), "the cue column lands first");
            TestRunner.Assert(t.Alpha(HudBootPart.Stores, cuesDone) < 1f, "the stores bar is still unfolding");
            TestRunner.Assert(t.BoardReveal() > 0f && t.BoardReveal() < 1f, "the board flies out with its first block");

            float end = HudBootRules.SweepLeadS + 4 * HudBootRules.SweepStaggerS + HudBootRules.UnfoldS + 0.001f;
            t.Update(end, true, 7, All, false, false, false, none);
            TestRunner.Assert(t.Mode == HudBootMode.Live, "live once every block landed");
            TestRunner.Assert((t.Landed & Bit(HudBootPart.Airframe)) != 0, "the airframe schematic lands last");
            TestRunner.AssertNear(1f, t.Alpha(HudBootPart.Airframe, end + 1f), Tol, "steady after its pulse");
            TestRunner.Assert(t.SymbologyUp, "an air start never holds the symbology");
        });

        TestRunner.Run("Cold start stays dark through the game's hold, then follows its unfold", () =>
        {
            var t = new HudBootTimeline();
            float[] game = NoGame();
            t.Update(0f, true, 7, All, true, false, false, game);
            TestRunner.Assert(t.Mode == HudBootMode.Dark, "dark while the game waits for the throttle");
            TestRunner.Assert(!t.SymbologyUp, "symbology waits with the game's HUD");
            TestRunner.AssertNear(0f, t.BoardReveal(), Tol, "board folded");
            t.Update(30f, true, 7, All, true, false, false, game);
            TestRunner.Assert(t.Mode == HudBootMode.Dark, "a long wait for the throttle stays dark");

            for (int i = 0; i < game.Length; i++) game[i] = 0f;
            t.Update(31f, true, 7, All, false, true, false, game);
            TestRunner.Assert(t.Mode == HudBootMode.Game, "follows the game's unfold");
            TestRunner.AssertNear(0f, t.Alpha(HudBootPart.Cues, 31f), Tol, "blocks wait for their proxy");

            game[(int)HudBootPart.Stores] = 0.5f;
            t.Update(31.1f, true, 7, All, false, true, false, game);
            TestRunner.AssertNear(0.5f, t.Alpha(HudBootPart.Stores, 31.1f), Tol, "a block shows as far as its proxy grew");
            TestRunner.AssertNear(0.5f, t.BoardReveal(), Tol, "the board flies with it");

            game[(int)HudBootPart.Stores] = 1f;
            t.Update(31.2f, true, 7, All, false, true, false, game);
            TestRunner.Assert(t.Landed == Bit(HudBootPart.Stores), "the stores bar lands with its proxy");
            TestRunner.AssertNear(0.25f, t.Alpha(HudBootPart.Stores, 31.2f + HudBootRules.PulseHalfS), Tol, "then pulses on");
            TestRunner.Assert(t.LampAge(31.2f) < 0f, "the lamp test waits for the systems block");

            t.Update(34f, true, 7, All, false, false, false, game);
            TestRunner.Assert(t.Mode == HudBootMode.Live, "live when the game's loading screen goes");
            TestRunner.Assert(t.SymbologyUp, "symbology back with the game's overlays");
            TestRunner.Assert((t.Landed & Bit(HudBootPart.Airframe)) != 0, "blocks still folded land at the end");
            TestRunner.AssertNear(0.5f, t.LampAge(34.5f), Tol, "the lamp test runs from the systems landing");
        });

        TestRunner.Run("EMP darkens the blocks, then sweeps them back", () =>
        {
            var t = new HudBootTimeline();
            float[] none = NoGame();
            t.Update(0f, true, 7, All, false, false, false, none);
            t.Update(5f, true, 7, All, false, false, false, none);
            TestRunner.Assert(t.Mode == HudBootMode.Live, "settled");
            t.Update(6f, true, 7, All, false, false, true, none);
            TestRunner.Assert(t.Mode == HudBootMode.Dark, "dark under the EMP");
            TestRunner.AssertNear(0f, t.Alpha(HudBootPart.Systems, 6f), Tol, "systems block out");
            TestRunner.Assert(t.SymbologyUp, "an EMP does not stand in for the game's start-up");
            t.Update(9f, true, 7, All, false, false, false, none);
            TestRunner.Assert(t.Mode == HudBootMode.Sweep, "recovery sweeps");
            t.Update(12f, true, 7, All, false, false, false, none);
            TestRunner.Assert(t.Mode == HudBootMode.Live, "back up");
            TestRunner.AssertNear(1f, t.Alpha(HudBootPart.Systems, 13f), Tol, "systems block lit");
        });

        TestRunner.Run("Boot off keeps every block lit, even through the game's hold", () =>
        {
            var t = new HudBootTimeline();
            t.Update(0f, false, 7, All, true, false, false, NoGame());
            TestRunner.Assert(t.Mode == HudBootMode.Live, "no start-up");
            TestRunner.AssertNear(1f, t.Alpha(HudBootPart.Cues, 0f), Tol, "cues lit");
            TestRunner.AssertNear(1f, t.BoardReveal(), Tol, "board in place");
            TestRunner.Assert(t.SymbologyUp, "symbology untouched");
            TestRunner.Assert(t.LampAge(1f) < 0f, "no lamp test");
        });

        TestRunner.Run("Blocks that are switched off neither wait nor leave gaps in the sweep", () =>
        {
            int noStores = All & ~Bit(HudBootPart.Stores);
            var t = new HudBootTimeline();
            float[] none = NoGame();
            t.Update(0f, true, 7, noStores, false, false, false, none);
            TestRunner.AssertNear(1f, t.Alpha(HudBootPart.Stores, 0f), Tol, "an absent block is never held back");
            float systemsDone = HudBootRules.SweepLeadS + HudBootRules.SweepStaggerS + HudBootRules.UnfoldS + 0.001f;
            t.Update(systemsDone, true, 7, noStores, false, false, false, none);
            TestRunner.Assert((t.Landed & Bit(HudBootPart.Systems)) != 0, "the systems block takes the free slot");
        });

        TestRunner.EndSuite();
    }
}
