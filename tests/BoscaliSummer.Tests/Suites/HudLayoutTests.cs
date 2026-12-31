using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class HudLayoutTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("HUD label layout");

        // The dial and page bounds are the threat dial's; 2 units cover whole-pixel snapping, inside the text's own 4 of padding.
        TestRunner.Run("An RWR tag never prints across the dial's rim", () =>
        {
            const float cx = 220f, cy = 164f, r = 130f;
            foreach (float w in new[] { 40f, 56f, 80f })
                for (int bearing = 0; bearing < 360; bearing += 5)
                {
                    var keep = new KeepOut();
                    keep.PlaceRadar(cx, cy, r, bearing, w, 36f, ReadOnlySpan<float>.Empty, 2f, 436f, 30f, 296f, out float x, out float y);
                    float nx = Math.Clamp(cx, x, x + w) - cx, ny = Math.Clamp(cy, y, y + 36f) - cy;
                    TestRunner.Assert(Math.Sqrt(nx * nx + ny * ny) >= r - 2f, $"bearing {bearing}, width {w}: tag at {x},{y}");
                }
        });

        TestRunner.Run("The HUD steps aside for the quick map, never while a missile comes in", () =>
        {
            TestRunner.Assert(HudCurtain.Hides(false, true, false, false), "the quick map has the view to itself");
            TestRunner.Assert(!HudCurtain.Hides(false, true, true, false), "an incoming missile brings the HUD back");
            TestRunner.Assert(!HudCurtain.Hides(true, true, true, false), "also when the pilot had switched it off");
            TestRunner.Assert(HudCurtain.Hides(true, false, true, false), "without the map the pilot's own choice stands");
            TestRunner.Assert(!HudCurtain.Hides(true, true, false, true), "a unit's own view shows as always");
            TestRunner.Assert(!HudCurtain.Hides(false, false, false, false), "normally the HUD is there");
        });

        TestRunner.Run("The line from a radar's name never crosses the dial", () =>
        {
            foreach (float bearing in new[] { 20f, 45f, 135f, 150f, 175f })
            {
                float y = bearing < 90f ? -95f : 79f, touch = ThreatMath.Touch(-109f, y, 102f, bearing, out float along), a = touch * MathF.PI / 180f;
                TestRunner.Assert(ThreatMath.ClearOfDial(-109f, y, MathF.Sin(a) * 102f, -MathF.Cos(a) * 102f, 101.9f), $"bearing {bearing}: the straight part only touches the rim");
                TestRunner.AssertNear(0f, ThreatMath.Norm180(touch + along - bearing), 0.01f, $"bearing {bearing}: it ends at the mark");
                TestRunner.Assert(Math.Abs(along) < 90f, $"bearing {bearing}: the short way round, {along}");
            }
            TestRunner.Assert(ThreatMath.ClearOfDial(-109f, 0f, -102f, 0f, 91f), "a radar at the left");
            TestRunner.Assert(!ThreatMath.ClearOfDial(-109f, 0f, 102f, 0f, 91f), "a radar at the right");
            TestRunner.Assert(!ThreatMath.ClearOfDial(0f, 0f, 0f, 0f, 91f), "no line at all in the middle");
        });

        TestRunner.Run("The left column starts level with the right one", () =>
        {
            LeftColumn.Reset();
            TestRunner.Assert(LeftColumn.Top(LeftBlock.Route) == new HudPlan(1920f, 0f, 1f, false).Column.Y, "the route is level with the radar warning");
        });

        TestRunner.Run("News steps back with age", () =>
        {
            TestRunner.AssertNear(1f, HudFocus.Settle(5f), 0.001f, "new");
            TestRunner.AssertNear(HudFocus.Low, HudFocus.Settle(60f), 0.001f, "old");
        });

        TestRunner.Run("No two blocks of the visor stand on each other, on any screen shape and text size", () =>
        {
            foreach (float width in new[] { 1440f, 1728f, 1920f, 2520f, 3840f })
                foreach (float k in new[] { 0.78f, 1f, 1.5f })
                    foreach (bool stack in new[] { false, true })
                    foreach (float hurt in new[] { 0f, 1f })
                    {
                        var plan = new HudPlan(width, 0f, k, stack);
                        string at = $"width {width}, size {k}, stack {stack}, hurt {hurt}: ";
                        var blocks = new (string, ZoneRect)[]
                        {
                            ("bar", plan.Bar), ("warning lane", plan.Lane), ("log", plan.Log),
                            ("column", new ZoneRect(plan.Column.X, plan.Column.Y, plan.Column.W, (HudZones.ShotTop + plan.ShotRows(true, hurt) * HudZones.ShotRow + HudZones.ShotPad) * plan.ColumnK - 0.5f)),
                            ("first card", plan.Card(0)), ("second card", plan.Card(1)), ("damage picture", plan.Airframe(true, hurt)),
                        };
                        TestRunner.Assert(plan.RouteW == HudZones.RouteW || plan.Left + plan.RouteW * plan.LeftK <= HudZones.KeepLeft(width), at + "the route covers the fuel arc");
                        for (int i = 0; i < blocks.Length; i++)
                        {
                            ZoneRect a = blocks[i].Item2;
                            TestRunner.Assert(a.X >= 0f && a.Right <= width && a.Y >= 0f && a.Bottom <= 1080f, at + blocks[i].Item1 + " leaves the screen");
                            for (int j = i + 1; j < blocks.Length; j++)
                                TestRunner.Assert(!a.Overlaps(blocks[j].Item2), at + blocks[i].Item1 + " covers " + blocks[j].Item1);
                        }
                    }
        });

        TestRunner.Run("A block glides to its new place, a new one lights up there, and without movement both happen at once", () =>
        {
            var g = new BlockGlide();
            TestRunner.AssertNear(100f, g.Step(100f, 0.02f, false), 0.001f, "a new block starts in its place");
            TestRunner.AssertNear(0f, g.Alpha, 0.001f, "and dark");
            g.Land(true);
            TestRunner.Assert(g.Moving, "it still has to light up");
            float y = g.Step(200f, 0.02f, false);
            TestRunner.Assert(y > 100f && y < 200f, "it glides: " + y);
            g.Land(true);
            for (int i = 0; i < 50; i++) { y = g.Step(200f, 0.02f, false); g.Land(true); }
            TestRunner.Assert(y == 200f && g.Alpha == 1f && !g.Moving, "it arrives, is bright and rests");
            TestRunner.AssertNear(50f, g.Step(50f, 0.02f, true), 0.001f, "reduced motion jumps");
            g.Land(false);
            TestRunner.Assert(!g.Moving, "a block that is gone does not move");
        });

        TestRunner.Run("News leaves once it is read: others' first, the pilot's own later, and the game's own bar stays away", () =>
        {
            var log = new EventLog();
            var into = new EventRow[EventLog.Capacity];
            EventLine Line(bool own) => new EventLine { Class = EventClass.Kill, Own = own, Spans = new[] { new EventSpan { Text = "A" } } };
            log.Add(Line(false), "theirs", "", 0f, 60f);
            log.Add(Line(true), "mine", "", 0f, 60f);
            TestRunner.AssertEqual(2, log.Select(5f, BoardDeclutter.Full, into), "both are news");
            TestRunner.AssertEqual(1, log.Select(EventLog.OtherSeconds + 0.1f, BoardDeclutter.Full, into), "one is left");
            TestRunner.Assert(into[0].Line.Own, "the pilot's own");
            TestRunner.AssertEqual(0, log.Select(EventLog.OwnSeconds + 0.1f, BoardDeclutter.Full, into), "none");
            TestRunner.Assert(log.Healthy(30f, true) && log.Healthy(40f, true), "the log still answers for the game's lines");
        });

        TestRunner.Run("Own missiles are counted at their target, soonest first, and each tells its end once", () =>
        {
            var g = new ShotGroups();
            void Frame(float now, params (int id, int target, float tti, bool free)[] air)
            {
                g.Begin();
                foreach (var m in air) g.Fly(m.id, m.target, "T" + m.target, m.tti, m.free, now);
                g.End(now);
            }
            Frame(0f, (1, 50, 12f, false), (2, 50, 8f, true), (3, 60, float.NaN, true));
            TestRunner.Assert(g[0].Flying == 2 && g[0].Pending == 2 && g[0].Tti == 8f && !g[0].Free, "two at the first target, one still guided by the pilot");
            TestRunner.Assert(g[1].Flying == 1 && float.IsNaN(g[1].Tti) && g[1].Share == 1f, "one that does not close in has no time");
            Frame(4f, (1, 50, 8f, true), (2, 50, 4f, true), (3, 60, 5f, true));
            TestRunner.AssertNear(0.5f, g[0].Share, 0.001f, "half the ring is left");
            TestRunner.Assert(g[0].Free && g[0].FreeAt == 4f, "free from now on");
            g.Tell(2, ShotVerdict.Hit, 8f);
            g.Tell(2, ShotVerdict.Miss, 8f);
            g.Tell(1, ShotVerdict.Lost, 8.1f);
            TestRunner.Assert(g[0].Verdict == ShotVerdict.Hit && g[0].Hits == 1, "a hit stands, told once; the rest of the salvo has nothing left to find");
            TestRunner.Assert(g.Knows(2) && !g.Knows(9), "what is told here is not told again in the middle");
            g.Tell(3, ShotVerdict.Decoy, 8f);
            Frame(8f + ShotGroups.HoldS);
            TestRunner.Assert(g[1].Verdict == ShotVerdict.Decoy && g[1].Pending == 0, "the word stays a moment");
            Frame(9f + ShotGroups.HoldS);
            TestRunner.Assert(g[0].Target == 0 && g[1].Target == 0, "then the target is free");
            for (int i = 0; i < 9; i++) g.Fly(100 + i, 200 + i, "", 5f, true, 20f);
            TestRunner.AssertEqual(-1, g.Fly(120, 220, "", 5f, true, 20f), "no more targets than there is room for");
        });

        TestRunner.Run("A missile's bar fills its gauge until impact, and the ring stays clear of the compass, the figures and the side gauges", () =>
        {
            TestRunner.AssertNear(ThreatRing.FarDeg, ThreatRing.Half(30f), 0.001f, "short while far");
            TestRunner.AssertNear(ThreatRing.FarDeg, ThreatRing.Half(float.NaN), 0.001f, "unknown counts as far");
            TestRunner.AssertNear(ThreatRing.FullDeg, ThreatRing.Half(0f), 0.001f, "full at impact");
            TestRunner.Assert(ThreatRing.Half(3f) > ThreatRing.Half(6f), "grows as the time runs out");
            for (int deg = 0; deg < 360; deg += 5)
            {
                ThreatRing.At(deg, ThreatRing.Rx, ThreatRing.Ry, out float x, out float y);
                double back = (System.Math.Atan2(x, -y) * 180.0 / System.Math.PI + 360.0) % 360.0;
                TestRunner.Assert(System.Math.Abs(back - deg) < 0.01, "at its true angle, " + deg);
                TestRunner.Assert(540f + y - 15f > 280f, "under the compass at " + deg);
                TestRunner.Assert(System.Math.Abs(x) + 15f < 350f, "inside the side gauges at " + deg);
            }
        });

        TestRunner.Run("What only informs steps back in a fight and returns some seconds after it", () =>
        {
            HudFocus.Reset();
            HudFocus.Step(true, 0f, 1f);
            TestRunner.AssertNear(HudFocus.Low, HudFocus.Quiet, 0.001f, "low in a fight");
            HudFocus.Step(false, HudFocus.HoldS - 1f, 1f);
            TestRunner.AssertNear(HudFocus.Low, HudFocus.Quiet, 0.001f, "still low right after it");
            HudFocus.Step(false, HudFocus.HoldS + 1f, 1f);
            TestRunner.AssertNear(1f, HudFocus.Quiet, 0.001f, "full again");
            HudFocus.Reset();
        });

        TestRunner.Run("Two targets side by side each keep a readable reading", () =>
        {
            ZoneRect[] taken = { new ZoneRect(480f, -17f, 34f, 34f), new ZoneRect(535f, -10f, 34f, 34f) };
            int hand = 1;
            ZoneRect at = ShotLabels.Place(taken, 497f, 0f, 17f, ref hand, 90f, 13f, 17f, 34f, out float shift);
            TestRunner.Assert(!at.Overlaps(taken[0]) && !at.Overlaps(taken[1]), "the reading lies on a ring");
            TestRunner.Assert(hand == 1 && shift == -34f, "a row up comes before the other side");
            at = ShotLabels.Place(ReadOnlySpan<ZoneRect>.Empty, 0f, 0f, 17f, ref hand, 90f, 13f, 17f, 34f, out shift);
            TestRunner.Assert(shift == 0f && at.X == 21f, "with room it stays beside its ring");
            at = ShotLabels.Place(new[] { new ZoneRect(-900f, -900f, 1800f, 1800f) }, 0f, 0f, 17f, ref hand, 90f, 13f, 17f, 34f, out shift);
            TestRunner.Assert(shift == 0f && hand == 1 && at.X == 21f, "without any room it stays there too");
        });

        TestRunner.Run("The menu ring has room for every sign and stays on the screen with its words", () =>
        {
            float apart = 2f * MenuLayout.Signs * MathF.Sin(MathF.PI / MenuLayout.Slots);
            TestRunner.Assert(apart > 38f + 3f * 24f, "a sign and three lines of words fit between two neighbours");
            foreach ((int w, int h) in new[] { (1280, 720), (1440, 1080), (1920, 1080), (3840, 1080), (3840, 2160) })
            {
                MenuLayout l = MenuLayout.Compute(w, h, new List<MenuCategory>());
                TestRunner.Assert((MenuLayout.Words + MenuLayout.WordW) * l.Rho <= w * 0.5f, $"too wide at {w}x{h}");
                TestRunner.Assert(l.ToastTop + 40f * l.Rho < h, $"too high at {w}x{h}");
            }
        });

        TestRunner.Run("Menu words read as sentences, names of kit keep their capitals", () =>
        {
            TestRunner.AssertEqual("Clear my six", MenuText.Sentence("CLEAR MY SIX"));
            TestRunner.AssertEqual("Fire AGM-48 at SAM", MenuText.Sentence("FIRE AGM-48 AT SAM"));
            TestRunner.AssertEqual("Already Written", MenuText.Sentence("Already Written"));
        });
    }
}
