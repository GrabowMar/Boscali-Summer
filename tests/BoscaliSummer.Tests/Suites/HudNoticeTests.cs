using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Cockpit.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class HudNoticeTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("HUD notice queue");

        TestRunner.Run("The answer to a key shows at once, one at a time, and hands the line back", () =>
        {
            var queue = new NoticeTicker();
            string Shown(float now) => queue.Peek(now, out TickerLine line) ? line.Text : null;

            queue.Push("missile", HudTone.Warning, "MISSILE", null, 0f);
            TestRunner.AssertEqual("MISSILE", Shown(0f), "a warning holds the line");
            queue.Push(HudBus.Prompt, HudTone.Info, "FIRST OFFER", null, 1f);
            TestRunner.AssertEqual("FIRST OFFER", Shown(1f), "the pilot's own key goes ahead of it");
            queue.Push(HudBus.Prompt, HudTone.Info, "SECOND OFFER", null, 2f);
            queue.Push("sys", HudTone.Caution, "LATER", null, 3f);
            TestRunner.AssertEqual("SECOND OFFER", Shown(3f), "the next press takes the place of the last, and a later notice waits");
            TestRunner.AssertEqual("MISSILE", Shown(2f + NoticeTicker.PromptSeconds), "the offer is over: the warning is back, not the first offer");
        });

        TestRunner.Run("The answer to a key gets in when the queue is full of warnings", () =>
        {
            var queue = new NoticeTicker();
            for (int i = 0; i < NoticeTicker.Capacity; i++) queue.Push("missile", HudTone.Warning, "WARNING " + i, null, 0f);
            queue.Push("sys", HudTone.Info, "NOTE", null, 0f);
            queue.Push(HudBus.Prompt, HudTone.Info, "OFFER", null, 0f);
            TestRunner.Assert(queue.Peek(0f, out TickerLine line) && line.Text == "OFFER", "the offer is on the line");
            TestRunner.Assert(queue.Peek(NoticeTicker.PromptSeconds, out line) && line.Tone == HudTone.Warning, "the warnings follow it");
        });

        TestRunner.Run("A long answer to a key stays until its last page was read", () =>
        {
            var queue = new NoticeTicker();
            string refusal = string.Join(" ", System.Linq.Enumerable.Repeat("NO SAFE APPROACH", 7));
            int pages = NoticeTicker.PageCount(refusal);
            queue.Push(HudBus.Prompt, HudTone.Caution, refusal, null, 0f);
            TestRunner.Assert(pages > 2, "the line has more pages than fit the shortest stay");
            TestRunner.Assert(queue.Peek(pages * NoticeTicker.PhaseSeconds - 0.1f, out TickerLine line) && NoticeTicker.Phase(line) == pages - 1, "the last page is on the line");
            TestRunner.Assert(!queue.Peek(pages * NoticeTicker.PhaseSeconds, out _), "then it is gone");
        });

        TestRunner.EndSuite();
    }
}
