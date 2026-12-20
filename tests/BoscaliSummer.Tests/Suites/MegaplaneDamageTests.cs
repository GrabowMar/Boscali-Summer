using System;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class MegaplaneDamageTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Megaplane (KY-44 Groza) Damage Calibration & Mercator Parity");

        TestRunner.Run("Left/right paired Groza sections receive identical symmetric armor specs", () =>
        {
            string[] bases =
            {
                "engine", "gearbay", "wing1b", "wing2", "wingtip", "aileron",
                "flap", "wing1a", "nacelle", "pod1", "pod4", "nozzle",
                "vstab1", "rudder", "intake", "coolant", "noseAssist", "innerFlap",
            };
            foreach (string stem in bases)
            {
                MegaplaneArmorSpec left = MegaplaneDamageDomain.ClassifyPart(stem + "_L", false, false, false);
                MegaplaneArmorSpec right = MegaplaneDamageDomain.ClassifyPart(stem + "_R", false, false, false);
                TestRunner.AssertEqual(left.PierceArmor, right.PierceArmor, stem + " PierceArmor symmetry");
                TestRunner.AssertEqual(left.PierceTolerance, right.PierceTolerance, stem + " PierceTolerance symmetry");
                TestRunner.AssertEqual(left.BlastArmor, right.BlastArmor, stem + " BlastArmor symmetry");
                TestRunner.AssertEqual(left.BlastTolerance, right.BlastTolerance, stem + " BlastTolerance symmetry");
                TestRunner.AssertEqual(left.FireTolerance, right.FireTolerance, stem + " FireTolerance symmetry");
            }
        });

        TestRunner.Run("Cannons penetrate Groza hull & wings like Mercator while small arms bounce", () =>
        {
            MegaplaneArmorSpec hull = MegaplaneDamageDomain.ClassifyPart("body_F", false, false, false);
            MegaplaneArmorSpec wingRoot = MegaplaneDamageDomain.ClassifyPart("engine_L", false, false, false);
            MegaplaneArmorSpec outerWing = MegaplaneDamageDomain.ClassifyPart("wing2_L", false, false, false);
            MegaplaneArmorSpec skin = MegaplaneDamageDomain.ClassifyPart("hullPlate_L", false, false, true);

            // Small-caliber rounds below armor threshold bounce
            TestRunner.AssertEqual(0f, MegaplaneDamageDomain.ComputeNetPierceDamage(15f, hull), "15 pierce blocked by hull");
            TestRunner.AssertEqual(0f, MegaplaneDamageDomain.ComputeNetPierceDamage(15f, wingRoot), "15 pierce blocked by wing root");

            // 25/30mm cannon (pierce 40) deals steady damage comparable to Mercator (0.5..2.5 HP/hit)
            float hull30 = MegaplaneDamageDomain.ComputeNetPierceDamage(40f, hull);
            float root30 = MegaplaneDamageDomain.ComputeNetPierceDamage(40f, wingRoot);
            float outer30 = MegaplaneDamageDomain.ComputeNetPierceDamage(40f, outerWing);
            float skin30 = MegaplaneDamageDomain.ComputeNetPierceDamage(40f, skin);
            TestRunner.Assert(hull30 > 0.5f && hull30 < 2f, $"30mm hull damage in range (got {hull30})");
            TestRunner.Assert(root30 > 0.4f && root30 < 1.5f, $"30mm wing root damage in range (got {root30})");
            TestRunner.Assert(outer30 >= root30, $"outer wing takes >= wing root damage ({outer30} vs {root30})");
            TestRunner.Assert(skin30 > hull30, $"breakaway skin takes more than primary hull ({skin30} vs {hull30})");

            // Heavy 57mm AP cannon (pierce 100) deals strong piercing damage
            float hull57 = MegaplaneDamageDomain.ComputeNetPierceDamage(100f, hull);
            TestRunner.Assert(hull57 > 2.5f && hull57 < 5f, $"57mm hull damage in range (got {hull57})");
        });

        TestRunner.Run("Missiles and bombs scale realistically from AAM1 to 250 kg bomb", () =>
        {
            MegaplaneArmorSpec hull = MegaplaneDamageDomain.ClassifyPart("BS_Megaplane", true, false, false);
            MegaplaneArmorSpec outerWing = MegaplaneDamageDomain.ClassifyPart("wing2_L", false, false, false);
            MegaplaneArmorSpec pod4 = MegaplaneDamageDomain.ClassifyPart("pod4_L", false, false, false);

            // Outer wing (14 m avg radius): AAM2 (15 kg) wounds heavily (2-3 hits), AAM3/4 (40 kg) near-breaks (1-2 hits), 250 kg bomb breaks in 1
            float aam2Wing = MegaplaneDamageDomain.ComputeFragBlastDamage(15f, 3f, 14f, outerWing);
            float aam3Wing = MegaplaneDamageDomain.ComputeFragBlastDamage(40f, 3f, 14f, outerWing);
            float bombWing = MegaplaneDamageDomain.ComputeFragBlastDamage(250f, 3f, 14f, outerWing);
            TestRunner.Assert(aam2Wing > 25f && aam2Wing < 65f, $"AAM2 outer wing damage 25..65 HP (got {aam2Wing})");
            TestRunner.Assert(aam3Wing > 70f && aam3Wing < 140f, $"AAM3/4 outer wing damage 70..140 HP (got {aam3Wing})");
            TestRunner.Assert(bombWing > 150f, $"250kg bomb breaks outer wing in 1 hit (got {bombWing})");

            // Center hull (25 m actual radius capped at MaxBlastExtentRadius): takes multiple AAM2s or ~2 AAM3/4s or 1 bomb
            float aam2Hull = MegaplaneDamageDomain.ComputeFragBlastDamage(15f, 3f, 25f, hull);
            float aam3Hull = MegaplaneDamageDomain.ComputeFragBlastDamage(40f, 3f, 25f, hull);
            float bombHull = MegaplaneDamageDomain.ComputeFragBlastDamage(250f, 3f, 25f, hull);
            TestRunner.Assert(aam2Hull > 20f && aam2Hull < 50f, $"AAM2 center hull damage 20..50 HP (got {aam2Hull})");
            TestRunner.Assert(aam3Hull > 55f && aam3Hull < 110f, $"AAM3/4 center hull damage 55..110 HP (got {aam3Hull})");
            TestRunner.Assert(bombHull > 150f, $"250kg bomb kills center hull in 1 hit (got {bombHull})");

            // Outer engine pod (7.6 m avg radius, Mercator blastTolerance=7): 1 close AAM2 knocks it out
            float aam2Pod = MegaplaneDamageDomain.ComputeFragBlastDamage(15f, 3f, 7.6f, pod4);
            TestRunner.Assert(aam2Pod > 80f, $"AAM2 knocks out outer engine pod (got {aam2Pod})");
        });

        TestRunner.Run("Multi-collider high-water-mark delta never double-counts or loses stronger sub-hits", () =>
        {
            float peak = 0f;
            float d1 = MegaplaneDamageDomain.ComputeBlastDelta(peak, 25f, out peak);
            float d2 = MegaplaneDamageDomain.ComputeBlastDelta(peak, 18f, out peak);
            float d3 = MegaplaneDamageDomain.ComputeBlastDelta(peak, 42f, out peak);
            float d4 = MegaplaneDamageDomain.ComputeBlastDelta(peak, 42f, out peak);
            float d5 = MegaplaneDamageDomain.ComputeBlastDelta(peak, -5f, out peak);

            TestRunner.AssertNear(25f, d1, 1e-4f, "first hit applies full");
            TestRunner.AssertNear(0f, d2, 1e-4f, "weaker sub-hit adds zero");
            TestRunner.AssertNear(17f, d3, 1e-4f, "stronger sub-hit applies only delta");
            TestRunner.AssertNear(0f, d4, 1e-4f, "duplicate peak adds zero");
            TestRunner.AssertNear(0f, d5, 1e-4f, "negative input ignored");
            TestRunner.AssertNear(42f, d1 + d2 + d3 + d4 + d5, 1e-4f, "total applied equals single strongest hit");
            TestRunner.AssertNear(42f, peak, 1e-4f, "final peak preserved");
        });

        TestRunner.Run("Fuel tank ignition thresholds match C-75 Mercator", () =>
        {
            TestRunner.AssertEqual(10f, MegaplaneDamageDomain.FuelIgnitionPierceMin, "ignitionPierceMin");
            TestRunner.AssertEqual(400f, MegaplaneDamageDomain.FuelIgnitionPierceMax, "ignitionPierceMax");
            TestRunner.AssertEqual(20f, MegaplaneDamageDomain.FuelIgnitionBlastMin, "ignitionBlastMin");
            TestRunner.AssertEqual(1000f, MegaplaneDamageDomain.FuelIgnitionBlastMax, "ignitionBlastMax");
        });

        TestRunner.EndSuite();
    }
}
