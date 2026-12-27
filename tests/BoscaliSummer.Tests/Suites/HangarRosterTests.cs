using System.Collections.Generic;
using System.Globalization;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class HangarRosterTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Hangar aircraft picker (HangarRoles, HangarStats, HangarStores, HangarMap, HangarRules, TuningKits)");

        TestRunner.Run("Listed aircraft use the hand-made table, unknown ones their figures", () =>
        {
            TestRunner.AssertEqual(HangarRole.Fighter | HangarRole.Attack, HangarRoles.Of("Multirole1", 0f, 0f, 0f, false), "KR-67");
            TestRunner.AssertEqual(HangarRole.Attack, HangarRoles.Of("BS_KR37Rosomakha", 1950f, 8.5f, 42000f, true), "KR-37 is ground attack");
            TestRunner.AssertEqual("Rotor / Support", HangarRoles.Label(HangarRoles.Of("UtilityHelo1", 482f, 3.5f, 15500f, true)), "UH-90 label");
            TestRunner.AssertEqual(HangarRole.Fighter, HangarRoles.Of("New1", 2100f, 9f, 18000f, false), "fast and agile");
            TestRunner.AssertEqual(HangarRole.Bomber, HangarRoles.Of("New2", 1100f, 4f, 120000f, false), "fast and heavy");
            TestRunner.AssertEqual(HangarRole.Support, HangarRoles.Of("New3", 800f, 3f, 150000f, false), "slow and heavy");
            TestRunner.AssertEqual(HangarRole.Rotor, HangarRoles.Of("New4", 330f, 3f, 12000f, true), "slow and vertical");
            TestRunner.AssertEqual(HangarRole.Attack, HangarRoles.Of(null, 700f, 7f, 15000f, false), "everything else");
            TestRunner.AssertEqual("", HangarRoles.Label(HangarRole.None), "no role, no text");
        });

        TestRunner.Run("Stat bars stay inside the track and rank aircraft the right way round", () =>
        {
            foreach (HangarStat stat in new[] { HangarStat.Speed, HangarStat.Agility, HangarStat.Load, HangarStat.Stealth })
                foreach (float value in new[] { float.NaN, -1f, 0f, .0001f, 1f, 9f, 5220f, 1e9f })
                {
                    float bar = HangarStats.Fraction(stat, value);
                    TestRunner.Assert(bar >= 0f && bar <= 1f, stat + " " + value + " gave " + bar);
                }
            TestRunner.Assert(HangarStats.Fraction(HangarStat.Stealth, .001f) > HangarStats.Fraction(HangarStat.Stealth, .08f), "less return, longer bar");
            TestRunner.Assert(HangarStats.Fraction(HangarStat.Load, 370000f) > HangarStats.Fraction(HangarStat.Load, 9000f), "more payload, longer bar");
        });

        TestRunner.Run("Differences read as a percentage, then as a multiple, and know which way is better", () =>
        {
            CultureInfo before = CultureInfo.CurrentCulture;
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("pl-PL");
            try
            {
                TestRunner.AssertEqual("+35%", HangarStats.Delta(1350f, 1000f, false, out int better), "faster");
                TestRunner.AssertEqual(1, better, "faster is better");
                TestRunner.AssertEqual("3.4x more", HangarStats.Delta(34f, 10f, false, out _), "large gap");
                TestRunner.AssertEqual("80x less", HangarStats.Delta(.001f, .08f, true, out better), "far smaller return");
                TestRunner.AssertEqual(1, better, "a smaller return is better");
                TestRunner.AssertEqual("-20%", HangarStats.Delta(8f, 10f, false, out better), "less agile");
                TestRunner.AssertEqual(-1, better, "less agile is worse");
                TestRunner.AssertEqual("same", HangarStats.Delta(1000f, 1001f, false, out better), "rounds to nothing");
                TestRunner.AssertEqual(0, better, "same is neither");
                TestRunner.AssertEqual("", HangarStats.Delta(0f, 10f, false, out _), "unknown figure");
            }
            finally { CultureInfo.CurrentCulture = before; }
        });

        TestRunner.Run("One-click saves are named after what the setup carries", () =>
        {
            TestRunner.AssertEqual("Clean", new HangarStores().Purpose);
            TestRunner.AssertEqual("Guns only", new HangarStores { Guns = 1 }.Purpose);
            TestRunner.AssertEqual("Air to air", new HangarStores { Guns = 1, Air = 2 }.Purpose);
            TestRunner.AssertEqual("Bombing", new HangarStores { Bombs = 2 }.Purpose);
            TestRunner.AssertEqual("Strike", new HangarStores { Bombs = 2, Ground = 1 }.Purpose);
            TestRunner.AssertEqual("Multirole", new HangarStores { Air = 1, Bombs = 2 }.Purpose);
            TestRunner.AssertEqual("Nuclear strike", new HangarStores { Nuclear = true, Air = 2, Bombs = 1 }.Purpose);
            TestRunner.AssertEqual("2 AAM, 1 bomb, gun", new HangarStores { Guns = 2, Air = 2, Bombs = 1 }.Text);
            TestRunner.AssertEqual("no stores", new HangarStores().Text);
        });

        TestRunner.Run("An airfield's map window stays on the map and keeps the mark on the airfield", () =>
        {
            HangarMap.Window(.5f, .2f, out float from, out float mark);
            TestRunner.AssertNear(.4f, from, 1e-5f, "centred window");
            TestRunner.AssertNear(.5f, mark, 1e-5f, "centred mark");
            HangarMap.Window(.03f, .2f, out from, out mark);
            TestRunner.AssertNear(0f, from, 1e-5f, "held at the edge");
            TestRunner.AssertNear(.15f, mark, 1e-5f, "mark moves off centre");
            HangarMap.Window(.98f, .2f, out from, out mark);
            TestRunner.AssertNear(.8f, from, 1e-5f, "held at the far edge");
            TestRunner.AssertNear(.9f, mark, 1e-5f, "far mark");
            HangarMap.Window(1.4f, 3f, out from, out mark);
            TestRunner.AssertNear(0f, from, 1e-5f, "window larger than the map");
            TestRunner.AssertNear(1f, mark, 1e-5f, "mark held on the map");
        });

        TestRunner.Run("The theatre map zooms to the airfields and never leaves the picture", () =>
        {
            foreach (float mapAspect in new[] { 1f, 2f })
                foreach ((float lo, float hi) in new[] { (.5f, .5f), (.1f, .4f), (0f, 1f), (.9f, 1.2f) })
                {
                    HangarMap.Fit(lo, lo, hi, hi, mapAspect, 2.2f, out float x, out float y, out float w, out float h);
                    string label = mapAspect + " " + lo + ".." + hi;
                    TestRunner.Assert(x >= 0f && y >= 0f && x + w <= 1.0001f && y + h <= 1.0001f && w > 0f && h > 0f, label + " inside the picture");
                    TestRunner.Assert(x <= lo + 1e-4f && y <= lo + 1e-4f, label + " holds the south-west airfield");
                    if (hi <= 1f) TestRunner.Assert(x + w >= hi - 1e-4f && y + h >= hi - 1e-4f, label + " holds the north-east airfield");
                    TestRunner.Assert(w * mapAspect / h <= 2.2001f, label + " never wider than the frame");
                }
            HangarMap.Fit(.5f, .5f, .5f, .5f, 2f, 2.2f, out _, out _, out float narrow, out float low);
            TestRunner.AssertNear(2.2f, narrow * 2f / low, 1e-3f, "one airfield fills the frame");
        });

        TestRunner.Run("Tuning kits fit the budget and leave out parts that do nothing", () =>
        {
            for (int i = 0; i < TuningKits.All.Length; i++)
            {
                List<string> ids = TuningKits.For(i, _ => true);
                TestRunner.AssertEqual(ids.Count, TuningRules.Sanitize(ids).Count, TuningKits.All[i].Name + " fits whole");
            }
            List<string> glider = TuningKits.For(0, part => part.Id != TuningCatalog.AoaPartId);
            TestRunner.Assert(!glider.Contains(TuningCatalog.AoaPartId) && glider.Count == 3, "part without effect left out");
            TestRunner.Assert(TuningKits.Same(new[] { "GLM", "RRU" }, new[] { "RRU", "GLM" }), "order does not matter");
            TestRunner.Assert(!TuningKits.Same(new[] { "GLM" }, new[] { "GLM", "RRU" }), "extra part");
        });

        TestRunner.Run("Weapon stations share the bottom edge in even rows and never spill out of it", () =>
        {
            for (int count = 1; count <= 12; count++)
                foreach (float span in new[] { 60f, 414f, 504f, 984f, 1584f })
                {
                    var tiles = new HangarTiles(count, span);
                    string at = count + " stations in " + span;
                    TestRunner.Assert(tiles.Columns * tiles.Rows >= count && tiles.Columns * (tiles.Rows - 1) < count, at + " needs every row");
                    TestRunner.Assert(tiles.Columns * (tiles.Width + HangarTiles.Gap) - HangarTiles.Gap <= span + .01f, at + " fits");
                }
            TestRunner.AssertEqual(4, new HangarTiles(8, 984f).Columns, "eight stations are two rows of four, not six and two");
            TestRunner.AssertEqual(1, new HangarTiles(6, 984f).Rows, "six stations are one row");
        });

        TestRunner.Run("Adaptive hardpoint dock scales cleanly from 0 to 24+ stations without exceeding two visible rows", () =>
        {
            var zero = new HangarDockLayout(0, 1296f);
            TestRunner.AssertEqual(0, zero.TotalRows, "zero stations need zero rows");
            TestRunner.AssertEqual(0, zero.VisibleRows, "zero stations show zero rows");
            TestRunner.Assert(!zero.Scrollable, "zero stations are not scrollable");

            foreach (int count in new[] { 1, 4, 6, 8 })
            {
                var oneRow = new HangarDockLayout(count, 1296f);
                TestRunner.AssertEqual(1, oneRow.TotalRows, count + " on 1296f fits in 1 row");
                TestRunner.AssertEqual(1, oneRow.VisibleRows, count + " visible rows");
                TestRunner.Assert(!oneRow.Scrollable, count + " not scrollable");
                TestRunner.AssertEqual(HangarDockLayout.SingleRowTileHeight, oneRow.TileHeight, count + " single-row height");
                TestRunner.Assert(oneRow.BarWidth <= 1296.01f, count + " bar fits");
            }

            var elevenWide = new HangarDockLayout(11, 1296f);
            TestRunner.AssertEqual(2, elevenWide.TotalRows, "11 on 1296f uses 2 rows");
            TestRunner.AssertEqual(2, elevenWide.VisibleRows, "11 on 1296f visible rows");
            TestRunner.AssertEqual(6, elevenWide.Columns, "11 on 1296f balances as 6 + 5");
            TestRunner.Assert(!elevenWide.Scrollable, "11 on 1296f fits without scroll");
            TestRunner.AssertEqual(HangarDockLayout.MultiRowTileHeight, elevenWide.TileHeight, "11 on 1296f compact height");

            var elevenNarrow = new HangarDockLayout(11, 726f);
            TestRunner.AssertEqual(2, elevenNarrow.VisibleRows, "11 on 726f caps visible rows at 2");
            TestRunner.Assert(elevenNarrow.Scrollable, "11 on 726f scrolls");
            TestRunner.Assert(elevenNarrow.Columns * elevenNarrow.TotalRows >= 11, "11 on 726f covers all stations");
            TestRunner.Assert(elevenNarrow.BarWidth <= 726.01f, "11 on 726f bar fits");

            foreach (int count in new[] { 16, 24 })
            {
                foreach (float span in new[] { 726f, 1104f, 1296f, 1440f })
                {
                    var d = new HangarDockLayout(count, span);
                    string label = count + " in " + span;
                    TestRunner.Assert(d.Columns * d.TotalRows >= count, label + " covers all stations");
                    TestRunner.Assert(d.VisibleRows <= HangarDockLayout.MaxVisibleRows, label + " caps visible rows");
                    TestRunner.Assert(d.BarWidth <= span + 0.01f, label + " bar fits");
                    if (d.Scrollable)
                        TestRunner.Assert(d.ContentWidth + HangarDockLayout.ScrollbarGutter <= span + 0.01f, label + " scroll gutter fits");
                }
            }
            var sixteenWide = new HangarDockLayout(16, 1296f);
            TestRunner.AssertEqual(2, sixteenWide.TotalRows, "16 on 1296f fits in 2 rows of 8");
            var twentyFourWide = new HangarDockLayout(24, 1296f);
            TestRunner.Assert(twentyFourWide.Scrollable, "24 on 1296f scrolls");
            TestRunner.AssertEqual(2, twentyFourWide.VisibleRows, "24 on 1296f shows 2 rows");
        });

        TestRunner.Run("Every store has one group in the weapon list", () =>
        {
            TestRunner.AssertEqual(HangarStore.Cargo, HangarStoreRules.Of(true, true, true, true, true, true, 1f, 0f), "cargo first");
            TestRunner.AssertEqual(HangarStore.Pod, HangarStoreRules.Of(false, false, false, false, false, false, 0f, 0f), "a tank hits nothing");
            TestRunner.AssertEqual(HangarStore.Pod, HangarStoreRules.Of(false, false, false, false, true, false, 0f, 0f), "a smoke pod works like a gun but hits nothing");
            TestRunner.AssertEqual(HangarStore.Bomb, HangarStoreRules.Of(false, false, false, false, false, true, 0f, 0f), "another mod's bomb without ratings is still a bomb");
            TestRunner.AssertEqual(HangarStore.Nuclear, HangarStoreRules.Of(false, true, true, false, false, true, 0f, 1f), "a nuclear bomb is nuclear");
            TestRunner.AssertEqual(HangarStore.Air, HangarStoreRules.Of(false, true, false, false, false, false, 1f, .2f), "better against aircraft");
            TestRunner.AssertEqual(HangarStore.Ground, HangarStoreRules.Of(false, true, false, false, false, false, .5f, .5f), "a tie is ground attack");
            TestRunner.AssertEqual((int)HangarStore.Cargo + 1, HangarStoreRules.Labels.Length, "one label per group");
        });

        TestRunner.Run("The aircraft card says how the player gets the aircraft", () =>
        {
            TestRunner.AssertEqual(HangarAccess.OnLoan, HangarAccessRules.Of(1, true, 60f, 0f, 5, 5), "a loan counts before ownership");
            TestRunner.AssertEqual(HangarAccess.Buy, HangarAccessRules.Of(0, false, 60f, 61f, 0, 5), "money needs no rank");
            TestRunner.AssertEqual(HangarAccess.Request, HangarAccessRules.Of(0, false, 60f, 60f, 5, 5), "the exact price does not buy it");
            TestRunner.AssertEqual(HangarAccess.Rank, HangarAccessRules.Of(0, false, 60f, 0f, 4, 5), "no money, no rank");
            TestRunner.AssertEqual("Owned x3", HangarAccessRules.Text(HangarAccess.Owned, 3, "$60m", 5), "count");
            TestRunner.AssertEqual("$60m", HangarAccessRules.Text(HangarAccess.Buy, 0, "$60m", 5), "price");
            TestRunner.AssertEqual("Rank 5", HangarAccessRules.Text(HangarAccess.Rank, 0, "$60m", 5), "rank needed");
        });

        TestRunner.Run("HangarCardFormat trims aircraft subtitles and maps concise seeker badges", () =>
        {
            TestRunner.AssertEqual("Revoker", HangarCardFormat.AircraftSubtitle("FS-12 Revoker", "FS-12"), "strip matching code prefix");
            TestRunner.AssertEqual("", HangarCardFormat.AircraftSubtitle("Palaglider", "Palaglider"), "identical name gives empty subtitle");
            TestRunner.AssertEqual("Darkreach", HangarCardFormat.AircraftSubtitle("SFB-81  Darkreach", "SFB-81"), "trims extra whitespace");
            TestRunner.AssertEqual("", HangarCardFormat.AircraftSubtitle("", "FS-12"), "empty name");
            TestRunner.AssertEqual("NUKE", HangarCardFormat.SeekerBadge("GPS", true, false, false, true, false), "nuclear takes priority");
            TestRunner.AssertEqual("CGO", HangarCardFormat.SeekerBadge("", false, false, false, false, true), "cargo badge");
            TestRunner.AssertEqual("ARH", HangarCardFormat.SeekerBadge("Active Radar", false, false, false, false, false), "ARH");
            TestRunner.AssertEqual("IR", HangarCardFormat.SeekerBadge("Heat / IR", false, false, false, false, false), "IR");
            TestRunner.AssertEqual("ECM", HangarCardFormat.SeekerBadge("", false, true, false, false, false), "ECM pod");
            TestRunner.AssertEqual("GUN", HangarCardFormat.SeekerBadge("", false, false, true, false, false), "gun");
            TestRunner.AssertEqual("BMB", HangarCardFormat.SeekerBadge("", false, false, false, true, false), "bomb");
            TestRunner.AssertEqual("", HangarCardFormat.SeekerBadge("", false, false, false, false, false), "none");
        });
    }
}
