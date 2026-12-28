using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

/// <summary>
/// The display standard, held against every page of every aircraft in the real proportions of its screens. With BS_PAGES=folder in the
/// environment the same pages are written out as lines and letters; nomodkit-modelling's tools/pages.py makes pictures of them.
/// </summary>
internal static class CockpitGlassTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Cockpit displays: one standard for every aircraft");

        TestRunner.Run("Every aircraft hands over outline, self-test, one tactical screen and its pages", () =>
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (CockpitGlassSpec s in CockpitGlassCatalog.All)
            {
                TestRunner.Assert(keys.Add(s.Key), s.Key + " is entered twice");
                TestRunner.Assert(s.Outline.Top.Length >= 40 && s.Outline.Side.Length >= 25 && s.Outline.Front.Length >= 25, s.Designation + " has an outline from three sides");
                TestRunner.Assert(s.Outline.Top.Length + s.Outline.Side.Length + s.Outline.Front.Length <= 900, s.Designation + ": outline too fine to draw every frame of the boot");
                TestRunner.Assert(s.SelfTest.Length >= 6 && s.SelfTest.Length <= 8, s.Designation + " tests six to eight systems");
                foreach (string line in s.SelfTest) TestRunner.Assert(line.IndexOf('|') > 1 && line.IndexOf('|') < line.Length - 2, s.Designation + ": self-test line '" + line + "'");
                GlassPage[] pages = s.MakePages();
                var codes = new HashSet<string>(StringComparer.Ordinal);
                foreach (GlassPage p in pages) TestRunner.Assert(codes.Add(p.Code) && p.Code.Length is 3 or 4, s.Designation + ": page code " + p.Code);
                foreach (string must in new[] { "FLT", "ENG", "STO", "SYS" }) TestRunner.Assert(codes.Contains(must), s.Designation + " lacks " + must);
                int tactical = 0;
                var shown = new HashSet<string>(StringComparer.Ordinal);
                foreach (CockpitGlassScreen screen in s.Screens)
                {
                    if (screen.Tactical) tactical++;
                    foreach (string code in screen.Pages) { TestRunner.Assert(codes.Contains(code), s.Designation + " " + screen.Node + ": no page " + code); shown.Add(code); }
                }
                TestRunner.Assert(tactical >= 1 || s.Screens.Length == 1, s.Designation + " keeps the game's map on a screen, unless it has only one");
                foreach (GlassPage p in pages)
                    if (Array.IndexOf(new[] { "FLT", "ENG", "STO", "SYS" }, p.Code) < 0) TestRunner.Assert(shown.Contains(p.Code), s.Designation + ": special page " + p.Code + " is on no screen");
            }
        });

        TestRunner.Run("Every aircraft of the hangar has the standard displays and their boot", () =>
        {
            foreach (string key in HangarRoles.Keys)
                if (key.StartsWith("BS_", StringComparison.Ordinal) &&
                    Array.IndexOf(CockpitGlassCatalog.NoCockpit, key) < 0 &&
                    Array.IndexOf(CockpitGlassCatalog.LegacyCockpit, key) < 0)
                    TestRunner.Assert(CockpitGlassCatalog.Find(key) != null, key + " is in the hangar but not in CockpitGlassCatalog");
        });

        TestRunner.Run("No page clips, overlaps or uses letters below the minimum, calm, in trouble and at its largest values", () =>
        {
            var faults = new List<string>();
            var g = new GlassPainter { Audit = new List<string>() };
            var live = new GlassPainter(GlassRules.MaxLiveQuads, 8) { Audit = new List<string>() };
            foreach (CockpitGlassSpec s in CockpitGlassCatalog.All)
                foreach (CockpitGlassScreen screen in s.Screens)
                    foreach (string code in screen.Pages)
                        for (int state = 0; state < 3; state++)
                        {
                            Page(g, live, CockpitGlassSample.Make(s, state), screen, code);
                            g.Check();
                            live.Check();
                            if (live.RunCount > 0) live.Audit.Add("text in DrawLive");
                            Collect(faults, g.Audit, $"{s.Designation} {screen.Node} {code} state {state}");
                            Collect(faults, live.Audit, $"{s.Designation} {screen.Node} {code} live {state}");
                        }
            g.Begin(165f, 94f);
            NightjarTaxiInk.Draw(g, new GlassData(), 359f, 22f);
            g.Check();
            Collect(faults, g.Audit, "XF-72 nose camera");
            foreach (string f in faults) Console.WriteLine("    " + f);
            TestRunner.AssertEqual(0, faults.Count, "breaches of the display standard");
        });

        TestRunner.Run("The standard pages and the boot hold on screens of any size a cockpit has", () =>
        {
            var faults = new List<string>();
            var g = new GlassPainter { Audit = new List<string>() };
            var live = new GlassPainter(GlassRules.MaxLiveQuads, 8) { Audit = new List<string>() };
            float per = GlassRules.UnitsPerMetre(0.85f) / 100f;
            foreach (CockpitGlassSpec s in new[] { Kr37Glass.Spec, Cb43Glass.Spec })
                foreach ((float w, float h) in new[] { (60f, 62f), (75f, 80f), (84f, 101f), (94f, 75f), (100f, 90f), (110f, 85f), (131f, 104f), (138f, 107f), (150f, 110f), (175f, 125f), (204f, 139f), (206f, 141f), (250f, 180f), (310f, 107f), (330f, 66f) })
                    foreach (string code in new[] { "FLT", "ENG", "STO", "SYS" })
                    {
                        if (code == "STO" && w < 75f) continue; // a store's name needs that much, DISPLAYS.md says so
                        var screen = new CockpitGlassScreen("test", w / per, h / per, 85f, code, code == "FLT" ? "SYS" : "FLT");
                        for (int state = 0; state < 3; state++)
                        {
                            GlassData d = CockpitGlassSample.Make(s, state);
                            Page(g, live, d, screen, code);
                            if (code == "FLT" && w >= 138f) TestRunner.Assert(live.Quads.Count > 20, $"{w}x{h}: a flight page this wide has its horizon");
                            g.Check();
                            live.Check();
                            Collect(faults, g.Audit, $"{s.Designation} {w}x{h} {code} state {state}");
                            Collect(faults, live.Audit, $"{s.Designation} {w}x{h} {code} live {state}");
                        }
                    }
            foreach (string f in faults) Console.WriteLine("    " + f);
            TestRunner.AssertEqual(0, faults.Count, "breaches of the display standard");
        });

        TestRunner.Run("The boot runs on every screen: power, mark, outline, self-test, pages", () =>
        {
            var faults = new List<string>();
            var g = new GlassPainter { Audit = new List<string>() };
            foreach (CockpitGlassSpec s in CockpitGlassCatalog.All)
                for (int i = 0; i < s.Screens.Length; i++)
                {
                    GlassData d = CockpitGlassSample.Make(s, 0, (byte)(i & 1));
                    int most = 0;
                    for (float t = 0f; t < GlassBoot.End; t += 0.05f)
                    {
                        Boot(g, d, s.Screens[i], i, t);
                        g.Check();
                        most = Math.Max(most, g.RunCount);
                        Collect(faults, g.Audit, $"{s.Designation} {s.Screens[i].Node} boot {t:0.00} s");
                    }
                    TestRunner.Assert(most >= 1, s.Designation + " " + s.Screens[i].Node + " boots with text on it");
                }
            foreach (string f in faults) Console.WriteLine("    " + f);
            TestRunner.AssertEqual(0, faults.Count, "faults in the boot");
            TestRunner.Assert(GlassBoot.PageAlpha(GlassBoot.End) > 0.999f, "pages are in when the boot ends");
            TestRunner.Assert(GlassBoot.PageAlpha(GlassBoot.FlightInAir(1.5f)) > 0.999f, "in the air the flight display is readable after 1.5 s");
            TestRunner.Assert(GlassBoot.InAirSeconds <= 4f, "in the air the boot takes four seconds at most");
            float last = -1f;
            for (float t = 0f; t < 2f; t += 0.01f) { float at = GlassBoot.FlightInAir(t); TestRunner.Assert(at >= last, "the boot never runs backwards"); last = at; }
            TestRunner.Assert(Math.Abs(GlassBoot.End - BootProfile.Standard.TotalBootDuration) < 0.001f, "the boot and its clock end together");
        });

        TestRunner.Run("The mark of PALA is the game's: a large triangle that points down, with six white ones that point up", () =>
        {
            var g = new GlassPainter();
            g.Begin(100f, 100f);
            GlassMark.Draw(g, 1, 50f, 50f, 40f, 1f, 1f);
            AvQuadBuffer b = g.Quads; // y upwards
            float largest = 0f, tip = 0f, foot = 0f;
            int up = 0;
            for (int i = 0; i < b.Count * 4; i += 4)
            {
                float area = Math.Abs((b.X[i + 1] - b.X[i]) * (b.Y[i + 2] - b.Y[i]) - (b.Y[i + 1] - b.Y[i]) * (b.X[i + 2] - b.X[i]));
                float low = Math.Min(b.Y[i], Math.Min(b.Y[i + 1], b.Y[i + 2])), high = Math.Max(b.Y[i], Math.Max(b.Y[i + 1], b.Y[i + 2]));
                float mean = (b.Y[i] + b.Y[i + 1] + b.Y[i + 2]) / 3f;
                Rgba c = b.C[i];
                if (c.R > 2f * c.G && area > largest) { largest = area; tip = mean - low; foot = high - mean; }
                // Inside the ring, light in colour, its middle nearer to the foot: it points up.
                if (c.G > 0.7f && Math.Abs(mean - 50f) < 20f && Math.Abs(b.X[i] - 50f) < 20f && mean - low < high - mean) up++;
            }
            TestRunner.Assert(tip > foot * 1.5f, "the large triangle points down");
            TestRunner.AssertEqual(6, up, "white triangles that point up");
        });

        TestRunner.Run("A page that is drawn again allocates nothing", () =>
        {
            var g = new GlassPainter();
            var live = new GlassPainter(GlassRules.MaxLiveQuads, 8);
            foreach (CockpitGlassSpec s in CockpitGlassCatalog.All)
            {
                GlassData d = CockpitGlassSample.Make(s, 0);
                foreach (CockpitGlassScreen screen in s.Screens)
                    foreach (string code in screen.Pages)
                    {
                        Page(g, live, d, screen, code);
                        Boot(g, d, screen, 0, 3f);
                        // .NET itself allocates now and then while it recompiles busy code; a page that allocates does so in every round.
                        long least = long.MaxValue;
                        for (int round = 0; round < 4 && least > 0; round++)
                        {
                            long before = GC.GetAllocatedBytesForCurrentThread();
                            for (int k = 0; k < 5; k++) { Page(g, live, d, screen, code); Boot(g, d, screen, 0, 3f); }
                            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
                        }
                        TestRunner.Assert(least == 0, $"{s.Designation} {code} allocates {least} bytes");
                    }
            }
        });

        TestRunner.Run("Alerts: warnings stand before cautions, the first one named first", () =>
        {
            GlassData d = CockpitGlassSample.Make(CockpitGlassCatalog.All[0], 1);
            TestRunner.AssertEqual("MISSILE", d.Alerts[0].Text, "first warning first");
            TestRunner.AssertEqual("ENGINE OUT", d.Alerts[1].Text, "second warning");
            TestRunner.AssertEqual("FUEL LOW", d.Alerts[2].Text, "then the cautions");
        });

        string folder = Environment.GetEnvironmentVariable("BS_PAGES");
        if (!string.IsNullOrEmpty(folder)) Write(folder);
    }

    private static readonly string[] None = Array.Empty<string>();

    private static void Size(CockpitGlassScreen s, out float w, out float h)
    {
        float per = GlassRules.UnitsPerMetre(s.DistanceCm / 100f);
        w = s.WidthCm / 100f * per;
        h = s.HeightCm / 100f * (1f - s.Clear) * per;
    }

    private static void Page(GlassPainter g, GlassPainter live, GlassData d, CockpitGlassScreen screen, string code)
    {
        Size(screen, out float w, out float h);
        GlassPage page = d.Find(code);
        g.AccentColour = live.AccentColour = d.Spec.Accent;
        g.Begin(w, h);
        live.Begin(w, h);
        GlassFrame.Draw(g, d, page, screen.Pages);
        GlassRect area = GlassFrame.Area(w, h, screen.Pages.Length);
        page.Draw(g, d, area);
        page.DrawLive(live, d, area);
    }

    private static void Boot(GlassPainter g, GlassData d, CockpitGlassScreen screen, int index, float t)
    {
        Size(screen, out float w, out float h);
        g.AccentColour = d.Spec.Accent;
        g.Begin(w, h);
        GlassBoot.Draw(g, d, t, index, screen.Tactical ? "TACTICAL" : d.Find(screen.Pages[0]).Title);
    }

    private static void Collect(List<string> all, List<string> some, string where)
    {
        // The same fault in every step of the boot or on every row counts once.
        string place = where.Contains(" boot ") ? where.Substring(0, where.IndexOf(" boot ", StringComparison.Ordinal) + 5) : where;
        foreach (string s in some) if (all.Count < 80 && !all.Exists(a => a.StartsWith(place, StringComparison.Ordinal) && a.EndsWith(s, StringComparison.Ordinal))) all.Add(where + ": " + s);
        some.Clear();
    }

    private static void Write(string folder)
    {
        Directory.CreateDirectory(folder);
        string only = Environment.GetEnvironmentVariable("BS_PAGES_ONLY") ?? "";
        var g = new GlassPainter();
        var live = new GlassPainter(GlassRules.MaxLiveQuads, 8);
        foreach (CockpitGlassSpec s in CockpitGlassCatalog.All)
        {
            if (only.Length > 0 && only.IndexOf(s.Designation, StringComparison.OrdinalIgnoreCase) < 0) continue;
            int most = 0;
            for (int i = 0; i < s.Screens.Length; i++)
            {
                CockpitGlassScreen screen = s.Screens[i];
                foreach (string code in screen.Pages)
                    for (int state = 0; state < 3; state++)
                    {
                        Page(g, live, CockpitGlassSample.Make(s, state), screen, code);
                        most = Math.Max(most, g.Quads.Count);
                        // The moving layer lies on the still one, all letters on top, as in the game.
                        File.WriteAllText(Path.Combine(folder, $"{s.Designation}_{i}_{code}_{state}.txt"), Text(g, live));
                    }
                foreach (float t in new[] { 0.3f, 1.15f, 1.75f, 2.4f, 3.1f, 3.95f })
                {
                    Boot(g, CockpitGlassSample.Make(s, 0, (byte)(i & 1)), screen, i, t - GlassBoot.Delay(i, s.Screens.Length));
                    File.WriteAllText(Path.Combine(folder, $"{s.Designation}_{i}_boot{t.ToString("0.00", CultureInfo.InvariantCulture)}.txt"), Text(g, null));
                }
            }
            Console.WriteLine($"    {s.Designation}: pages written, at most {most} areas");
        }
    }

    private static string Text(GlassPainter g, GlassPainter live)
    {
        CultureInfo c = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.Append("size ").Append(g.W.ToString(c)).Append(' ').Append(g.H.ToString(c)).Append('\n');
        foreach (GlassPainter p in new[] { g, live })
        {
            if (p == null) continue;
            AvQuadBuffer b = p.Quads;
            for (int i = 0; i < b.Count * 4; i += 4)
            {
                sb.Append('q');
                for (int k = 0; k < 4; k++) sb.Append(' ').Append(b.X[i + k].ToString("0.##", c)).Append(' ').Append(b.Y[i + k].ToString("0.##", c));
                for (int k = 0; k < 4; k++) { Rgba q = b.C[i + k]; sb.Append(' ').Append(q.R.ToString("0.###", c)).Append(' ').Append(q.G.ToString("0.###", c)).Append(' ').Append(q.B.ToString("0.###", c)).Append(' ').Append(q.A.ToString("0.###", c)); }
                sb.Append('\n');
            }
        }
        for (int i = 0; i < g.RunCount; i++)
        {
            GlassRun r = g.Runs[i];
            sb.Append("t ").Append(r.Left.ToString("0.##", c)).Append(' ').Append(r.Y.ToString("0.##", c)).Append(' ').Append(r.Cap.ToString("0.##", c)).Append(' ')
                .Append(r.Face == GlassFace.Label ? 'L' : 'N').Append(' ').Append(r.Ink.R.ToString("0.###", c)).Append(' ').Append(r.Ink.G.ToString("0.###", c)).Append(' ')
                .Append(r.Ink.B.ToString("0.###", c)).Append(' ').Append(r.Ink.A.ToString("0.###", c)).Append(' ').Append(new string(g.Chars, r.Start, r.Length)).Append('\n');
        }
        return sb.ToString();
    }
}
