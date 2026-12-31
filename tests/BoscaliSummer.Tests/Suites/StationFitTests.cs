using System;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class StationFitTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("18. Vanguard Station Fit");

        TestRunner.Run("Only VG_ keys are Vanguard stores", () =>
        {
            TestRunner.Assert(StationFit.IsVanguard("VG_Tecton_Mount"), "VG_ prefix");
            TestRunner.Assert(!StationFit.IsVanguard("AGM_heavy_single"), "stock key");
            TestRunner.Assert(!StationFit.IsVanguard(null), "null key");
        });

        TestRunner.Run("Folded Manta and Remora enforce wide-rack spacing without blocking normal stores", () =>
        {
            TestRunner.Assert(StationFit.RackSpacingM("VG_Manta_Wing") == 3.0f, "spacing between folded Mantas (2.84 m wide)");
            TestRunner.Assert(StationFit.RackSpacingM("VG_Remora_ARM1_single") == 1.80f, "spacing between flattened Remoras (1.70 m wide)");
            TestRunner.Assert(StationFit.RackSpacingM("ARM1_single") == 0f, "normal stores remain unblocked");
            TestRunner.Assert(StationFit.RackSpacingM(null) == 0f, "empty station");
        });

        TestRunner.Run("Wide-rack clash check catches narrow-pylon overlaps past 4 cm without blocking clear neighbours", () =>
        {
            var remora = new StoreBox(-6.60f, -0.35f, -1.0f, -4.90f, +0.20f, +3.4f);   // HX-42 outer pylon at X=-5.75
            var inner = new StoreBox(-5.19f, -0.68f, -1.9f, -4.41f, +0.06f, +3.0f);    // HX-42 inner pylon at X=-4.80 (overlaps 0.29 m)
            var clear = new StoreBox(-4.47f, -0.70f, -1.6f, -3.39f, +0.05f, +2.8f);    // KR-67 adjacent pylon cleanly clear
            TestRunner.Assert(StationFit.Clashes(remora, inner), "Remora on HX-42 outer blocks colliding inner pylon store");
            TestRunner.Assert(!StationFit.Clashes(remora, clear), "non-overlapping adjacent pylon stays free");
            var grazing = new StoreBox(-4.92f, -0.50f, -1.0f, -4.00f, +0.10f, +2.0f);  // 2 cm grazing touch <= 4 cm margin
            TestRunner.Assert(!StationFit.Clashes(remora, grazing), "grazing <= 4 cm does not false-block");
        });

        TestRunner.Run("Flattened Remora fighter-carriage policy adds verified fighters and prunes narrow Vortex outboard", () =>
        {
            TestRunner.Assert(RemoraCarrierRules.IsAddedFighterStation("BS_KR37Rosomakha", 3), "KR-37 port outer wing (ST2)");
            TestRunner.Assert(RemoraCarrierRules.IsAddedFighterStation("BS_KR37Rosomakha", 10), "KR-37 stbd outer wing (ST9)");
            TestRunner.Assert(!RemoraCarrierRules.IsAddedFighterStation("BS_KR37Rosomakha", 1), "KR-37 dorsal VLS excluded");
            TestRunner.Assert(RemoraCarrierRules.IsAddedFighterStation("BS_HX42Lingfeng", 8), "HX-42 port outer wing");
            TestRunner.Assert(RemoraCarrierRules.IsAddedFighterStation("BS_HX42Lingfeng", 9), "HX-42 stbd outer wing");
            TestRunner.Assert(RemoraCarrierRules.IsAddedFighterStation("CAS1", 4), "A-19 Brawler inner wing pylons");
            TestRunner.Assert(RemoraCarrierRules.IsAddedFighterStation("trainer", 1), "T/A-30 Compass inner wing pylons");
            TestRunner.Assert(RemoraCarrierRules.ShouldPruneStation("SmallFighter1", 4), "FS-20 Vortex narrow outboard pylon pruned");
            TestRunner.Assert(!RemoraCarrierRules.ShouldPruneStation("SmallFighter1", 3), "FS-20 Vortex inner wing pylons kept");
            TestRunner.Assert(RemoraCarrierRules.SakerTailSlideM == 0.63f, "Saker telescoping tail slide matches model contract");
            TestRunner.Assert(RemoraCarrierRules.SakerCanardFoldDeg == 82f, "Saker canard unfold matches model contract");
        });

        TestRunner.Run("A store may weigh up to 1.7x the heaviest stock store on the station", () =>
        {
            TestRunner.Assert(StationFit.MassFits(665f, 400f), "light tank on a 400 kg helo pylon");
            TestRunner.Assert(!StationFit.MassFits(1010f, 425f), "Tecton on a 425 kg Skylark station");
            TestRunner.Assert(!StationFit.MassFits(2925f, 1000f), "Manta on a fighter wing pylon");
            TestRunner.Assert(StationFit.MassFits(5000f, 0f), "no stock store to compare with");
        });

        TestRunner.Run("Ground clearance is judged only against trusted gear", () =>
        {
            const float ground = -1.5f;
            TestRunner.Assert(!StationFit.ClearsGround(-2.2f, -1.49f, ground), "Hadrian under a Skylark digs in");
            TestRunner.Assert(!StationFit.ClearsGround(-1.4f, -1.2f, ground), "deeper than stock and only 0.1 m clear");
            TestRunner.Assert(StationFit.ClearsGround(-1.2f, -1.4f, ground), "no deeper than stock");
            TestRunner.Assert(StationFit.ClearsGround(-1.2f, -0.5f, ground), "deeper than stock, 0.3 m clear");
            TestRunner.Assert(StationFit.ClearsGround(-9f, -1f, float.NaN), "untrusted gear never blocks");
            TestRunner.Assert(!StationFit.GearTrusted(0.79f, -2.0f), "stock below the tyres: gear is stowed on the prefab");
            TestRunner.Assert(StationFit.GearTrusted(-1.5f, -1.49f), "stock clears the tyres");
        });

        TestRunner.Run("A closed bay holds only what fits its stock envelope", () =>
        {
            var bay = new StoreBox(-0.97f, -0.83f, -2.2f, 0.97f, 0.58f, 2.2f);
            TestRunner.Assert(!StationFit.FitsBay(new StoreBox(-2.2f, -1.5f, -4.1f, 2.2f, 0f, 4.1f), bay), "Manta in a Darkreach inner bay");
            TestRunner.Assert(StationFit.FitsBay(new StoreBox(-1.04f, -0.15f, -1.8f, 1.04f, 1.12f, 1.8f), bay), "Hadrian bay pod; rising into the fuselage is hidden");
            TestRunner.Assert(!StationFit.FitsBay(new StoreBox(-0.5f, -1.4f, -1.5f, 0.5f, 0f, 1.5f), bay), "hangs out below the doors");
        });
        TestRunner.Run("Automatic fitting stays inside the stock stores' space and weight", () =>
        {
            var pylon = new StoreBox(-0.35f, -0.70f, -1.7f, 0.35f, 0.02f, 1.7f);
            var pod = new StoreBox(-0.21f, -0.34f, -1.06f, 0.21f, 0f, 1.22f);
            TestRunner.Assert(StationFit.AutoFits(pod, 75f, pylon, 250f, false, true), "Aegis pod on a 250 kg pylon");
            TestRunner.Assert(StationFit.AutoFits(pod, 425f, pylon, 250f, false, true) && !StationFit.AutoFits(pod, 426f, pylon, 250f, false, true), "1.7 times the heaviest stock store at most");
            TestRunner.Assert(!StationFit.AutoFits(pod, 75f, pylon, 0f, false, true), "a station whose stock stores weigh nothing");
            TestRunner.Assert(!StationFit.AutoFits(new StoreBox(-0.6f, -0.07f, -1.7f, 0.6f, 0.41f, 1.2f), 160f, pylon, 250f, false, true), "bay rack would stand up into the wing");
            TestRunner.Assert(!StationFit.AutoFits(new StoreBox(-0.2f, -0.95f, -1f, 0.2f, 0f, 1f), 75f, pylon, 250f, true, true), "0.25 m too deep for a closed bay");
            TestRunner.Assert(StationFit.AutoFits(new StoreBox(-0.2f, -0.95f, -1f, 0.2f, 0f, 1f), 75f, pylon, 250f, false, true), "the same store on an open pylon");
            TestRunner.Assert(!StationFit.AutoFits(new StoreBox(-0.2f, -0.95f, -1f, 0.2f, 0f, 1f), 75f, pylon, 250f, false, false), "not where the height above the runway is unknown");
            TestRunner.Assert(StationFit.AutoFits(new StoreBox(-0.2f, -0.3f, -2.15f, 0.2f, 0f, 1f), 75f, pylon, 250f, false, true), "0.45 m longer than stock, open pylon");
            TestRunner.Assert(!StationFit.AutoFits(new StoreBox(-0.2f, -0.3f, -2.15f, 0.2f, 0f, 1f), 75f, pylon, 250f, true, true), "0.45 m longer than stock, closed bay");
        });

        TestRunner.Run("No gun pod goes behind the Brawler's own nose", () =>
        {
            TestRunner.Assert(StationFit.ShootsItsOwnNose("VG_Lance_Pod", "CAS1", 1) && StationFit.ShootsItsOwnNose("VG_Hailstorm_Pod", "CAS1", 1), "both pods, centre");
            TestRunner.Assert(!StationFit.ShootsItsOwnNose("VG_Lance_Pod", "CAS1", 2) && !StationFit.ShootsItsOwnNose("VG_Hailstorm_Pod", "COIN", 1), "the other pylons and aircraft keep them");
            TestRunner.Assert(!StationFit.ShootsItsOwnNose("VG_Sunspear", "CAS1", 1), "a laser looks past it");
        });

        TestRunner.Run("Stores with carrier rules of their own are never fitted automatically", () =>
        {
            foreach (string key in new[] { "VG_Remora_ARM1_single", "VG_Manta_Wing", "VG_Kestrel_Sled", "VG_Skywell_CB43", "VG_Hamilcar_AGM_heavy_single", "VG_Hadrian_Pallet" })
                TestRunner.Assert(StationFit.HasOwnRule(key), key);
            TestRunner.Assert(!StationFit.HasOwnRule("VG_Hadrian_Single"), "single Fenrir glider");
            TestRunner.Assert(StationFit.NeedsPower("VG_Sunspear") && !StationFit.NeedsPower("VG_Wasp_Pod"), "laser needs power, rockets do not");
        });

        TestRunner.Run("Boxes overlap only past 0.25 m on every axis", () =>
        {
            var wing = new StoreBox(1.59f, -1.78f, -8.96f, 5.93f, -0.24f, -0.76f);
            TestRunner.Assert(StationFit.Overlaps(wing, new StoreBox(-2.64f, -0.82f, -9.69f, 2.64f, -0.34f, -3.81f)), "XF-72 Manta wing over the special module");
            TestRunner.Assert(!StationFit.Overlaps(wing, new StoreBox(0.99f, 0.17f, -0.88f, 1.21f, 0.4f, 1.68f)), "clear of the side bay");
            TestRunner.Assert(!StationFit.Overlaps(wing, new StoreBox(5.8f, -1.0f, -5f, 7f, 0f, 0f)), "touching by 0.13 m");
        });
    }
}
