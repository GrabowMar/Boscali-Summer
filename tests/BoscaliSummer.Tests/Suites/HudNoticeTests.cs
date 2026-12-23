using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui.Pure;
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

        TestRunner.Run("A new radar spike does not push another caution off the line", () =>
        {
            var queue = new NoticeTicker();
            queue.Push("fuel", HudTone.Caution, "BINGO", null, 0f);
            queue.Push("rwr", HudTone.Caution, "SA-10 SPIKE", null, 1f);
            TestRunner.Assert(queue.Peek(1f, out TickerLine line) && line.Text == "BINGO", "the call stays");
            queue.Push("rwr", HudTone.Warning, "SA-10 LOCK", null, 2f);
            TestRunner.Assert(queue.Peek(2f, out line) && line.Text == "SA-10 LOCK", "a lock is a warning and still comes first");
        });

        TestRunner.Run("A fuel call says how long and how far home", () =>
        {
            TestRunner.AssertEqual("BINGO - 6 MIN AT CRUISE", HudCalls.WithMinutes("BINGO", 395f), "whole minutes, rounded down");
            TestRunner.AssertEqual("BINGO - 1 MIN AT CRUISE", HudCalls.WithMinutes("BINGO", 20f), "never zero");
            TestRunner.AssertEqual("BINGO", HudCalls.WithMinutes("BINGO", float.PositiveInfinity), "no burn rate yet, no number");
            TestRunner.AssertEqual("RTB HOME BASE 34KM", HudCalls.Home(" Home Base ", 34000f, AvUnits.Metric), "field and distance");
            TestRunner.AssertEqual("RTB HOME BASE", HudCalls.Home("Home Base", float.NaN, AvUnits.Metric), "no distance, only the field");
            TestRunner.AssertEqual(null, HudCalls.Home(null, 34000f, AvUnits.Metric), "no field, no line");
        });

        TestRunner.Run("Weapons are empty only when nothing left can be fired", () =>
        {
            ArmsState empty = HudCalls.Arms(ArmsState.None, false, false, 0, 4, false);
            TestRunner.AssertEqual(ArmsState.Empty, empty, "a fired-out rack");
            TestRunner.AssertEqual(ArmsState.Armed, HudCalls.Arms(empty, false, false, 200, 600, false), "the gun still has rounds");
            TestRunner.AssertEqual(ArmsState.Armed, HudCalls.Arms(empty, false, false, 0, 2, true), "a rack that is reloading");
            TestRunner.AssertEqual(ArmsState.Armed, HudCalls.Arms(empty, false, true, 0, 0, false), "an energy weapon needs no rounds");
            TestRunner.AssertEqual(ArmsState.Empty, HudCalls.Arms(empty, true, false, 4, 4, false), "a full cargo bay does not count");
            TestRunner.AssertEqual(ArmsState.None, HudCalls.Arms(ArmsState.None, true, false, 1, 1, false), "kit alone is not a weapon");
        });

        TestRunner.Run("A dry countermeasure is named for what it throws", () =>
        {
            TestRunner.AssertEqual("FLARES OUT", HudCalls.CountermeasureOut("IR"), "flares");
            TestRunner.AssertEqual("CHAFF OUT", HudCalls.CountermeasureOut("RDR"), "chaff");
            TestRunner.AssertEqual("SMOKE OUT", HudCalls.CountermeasureOut("SMK"), "smoke");
            TestRunner.AssertEqual("CM OUT", HudCalls.CountermeasureOut("CM"), "anything else keeps its tag");
        });

        TestRunner.Run("A landing reports the flight once, when the aircraft has stopped", () =>
        {
            var log = new SortieLog();
            TestRunner.Assert(!log.Landed(0f, 0f, 0f, 3, 100f, 20f, out _), "standing before the first take-off");
            log.Landed(10f, 300f, 200f, 3, 100f, 20f, out _);
            log.Landed(50f, 4f, 70f, 4, 106f, 22f, out _); // a touch-and-go
            log.Landed(55f, 100f, 90f, 5, 112f, 23f, out _);
            TestRunner.Assert(!log.Landed(90f, 1f, 65f, 5, 112f, 23f, out _), "still rolling");
            TestRunner.Assert(log.Landed(100f, 0f, 1f, 5, 112f, 23f, out Sortie s), "stopped");
            TestRunner.AssertEqual("65.0 2 12.0 3.0", System.FormattableString.Invariant($"{s.TouchMps:0.0} {s.Kills} {s.Score:0.0} {s.Funds:0.0}"), "the last touch, and what was earned since take-off");
            TestRunner.Assert(!log.Landed(101f, 0f, 0f, 5, 112f, 23f, out _), "only once");
            log.Landed(120f, 30f, 10f, 5, 112f, 23f, out _);
            TestRunner.Assert(!log.Landed(130f, 0f, 0f, 5, 112f, 23f, out _), "a ten-second hop is not a sortie");
            TestRunner.AssertEqual("LANDED 234KM/H - 1 KILL", SortieLog.Title(new Sortie(65f, 1, 0f, 0f), AvUnits.Metric), "title");
            TestRunner.AssertEqual("SCORE +12.4 · FUNDS +$4.2m", SortieLog.Detail(new Sortie(0f, 0, 12.4f, 4.2f), "+$4.2m"), "detail");
        });

        TestRunner.EndSuite();
    }
}
