using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class VanguardOrdnanceTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Vanguard Ordnance FX & Mount Metadata");

        TestRunner.Run("Every known Vanguard missile resolves to a complete warhead FX class", () =>
        {
            var validKeys = new HashSet<string>
            {
                "VG_AegisDart", "VG_GlaiveMicro", "VG_Wasp", "VG_WaspER", "VG_Hornet", "VG_AleX", "VG_MaldX", "VG_Hamilcar",
                "VG_Blackout", "VG_Glaive2D", "VG_Kestrel", "VG_Apogee", "VG_BaitChute", "VG_Sa74N",
                "VG_Hadrian", "VG_Veil", "VG_DropTank", "VG_Skyweb", "VG_FenrirAT",
                "VG_Remora", "VG_Manta", "VG_HawcX", "VG_Orca", "VG_Tecton", "VG_Tempest",
                "VG_Kraken", "VG_KrakenDart",
            };
            TestRunner.Assert(validKeys.Count == VanguardWarheadFxPolicy.KnownKeys.Length, "known key list covers all rules");
            foreach (string key in validKeys)
            {
                WarheadFxResolution resolution = VanguardWarheadFxPolicy.Resolve(key, 0f, out WarheadFxSpec spec, out string className);
                TestRunner.Assert(resolution == WarheadFxResolution.Known, key + " resolves as known");
                TestRunner.Assert(spec != null && !string.IsNullOrEmpty(className), key + " has spec and class");
                TestRunner.Assert(VanguardWarheadFxPolicy.FieldsPresent(key, spec.Air, spec.Armor, spec.Terrain, spec.Water, spec.Underwater, spec.Fizzle),
                    key + " has all six effect fields");
            }
            TestRunner.Assert(VanguardWarheadFxPolicy.Resolve("VG_Crockett", 50000f, out _, out _) == WarheadFxResolution.Custom,
                "Crockett keeps its cloned nuclear FX");
            TestRunner.Assert(VanguardWarheadFxPolicy.Resolve("VG_Sa74N", 0f, out WarheadFxSpec zero, out _) == WarheadFxResolution.Known &&
                zero == VanguardWarheadFxPolicy.Zero, "Sa74N marker missile uses zero-yield debris pop");
        });

        TestRunner.Run("Warhead FX yields follow basegame blast classes and water pairing", () =>
        {
            TestRunner.Assert(VanguardWarheadFxPolicy.Micro == VanguardWarheadFxPolicy.ForYield(0.8f), "sub-2 kg -> 1 kg");
            TestRunner.Assert(VanguardWarheadFxPolicy.Zero == VanguardWarheadFxPolicy.ForYield(0f), "zero yield -> fragments");
            TestRunner.Assert(VanguardWarheadFxPolicy.Light == VanguardWarheadFxPolicy.ForYield(14f), "10-18 kg -> 10 kg");
            TestRunner.Assert(VanguardWarheadFxPolicy.Medium == VanguardWarheadFxPolicy.ForYield(150f), "60-150 kg -> 100 kg");
            TestRunner.Assert(VanguardWarheadFxPolicy.Heavy == VanguardWarheadFxPolicy.ForYield(1400f), "450-2500 kg -> 1000 kg");
            TestRunner.Assert(VanguardWarheadFxPolicy.Micro.Underwater == "WaterSurfaceExplosion_1kg", "micro underwater is 1 kg splash");
            TestRunner.Assert(VanguardWarheadFxPolicy.Light.Underwater == "WaterSurfaceExplosion_10kg", "light underwater is 10 kg splash");
            TestRunner.Assert(VanguardWarheadFxPolicy.Medium.Underwater == "WaterSurfaceExplosion_100kg", "medium underwater is 100 kg splash");
            TestRunner.Assert(VanguardWarheadFxPolicy.Heavy.Underwater == "UnderwaterExplosion_1000kg", "heavy underwater is 1000 kg depth blast");
            TestRunner.Assert(VanguardWarheadFxPolicy.Tempest.Underwater == "UnderwaterExplosion_1000kg" &&
                VanguardWarheadFxPolicy.Tempest.Air == "explosion_100kg_thermobaric", "Tempest keeps thermobaric air and 1000 kg underwater");
            TestRunner.Assert(VanguardWarheadFxPolicy.Zero.TerrainFallback == "explosion_1kg_dusty", "zero-yield terrain fallback");
            TestRunner.Assert(VanguardWarheadFxPolicy.Resolve("VG_FutureDart", 0.5f, out WarheadFxSpec fallback, out _) ==
                WarheadFxResolution.YieldFallback && fallback == VanguardWarheadFxPolicy.Micro, "unknown low-yield VG store falls back to micro");
            TestRunner.Assert(VanguardWarheadFxPolicy.Resolve("VG_FutureBomb", 400f, out WarheadFxSpec heavyFallback, out _) ==
                WarheadFxResolution.YieldFallback && heavyFallback == VanguardWarheadFxPolicy.Heavy, "unknown heavy VG store falls back to heavy class");
            TestRunner.Assert(VanguardWarheadFxPolicy.Resolve("VG_FutureNuke", 50000f, out _, out _) == WarheadFxResolution.None,
                "unknown nuclear-yield store is not overwritten silently");
            TestRunner.Assert(VanguardWarheadFxPolicy.Matches(VanguardWarheadFxPolicy.Micro,
                "explosion_1kg", "explosion_1kg_armor", "explosion_1kg_dusty", "WaterSurfaceExplosion_1kg",
                "WaterSurfaceExplosion_1kg", "fizzle_small"), "micro spec matches expected prefab names");
            TestRunner.Assert(!VanguardWarheadFxPolicy.Matches(VanguardWarheadFxPolicy.Micro,
                "explosion_1kg", "explosion_1kg_armor", "explosion_1kg_dusty", "WaterSurfaceExplosion_1kg",
                "UnderwaterExplosion_1000kg", "fizzle_small"), "wrong underwater prefab is rejected");
        });

        TestRunner.Run("Mount mass/cost metadata validates and Hailstorm totals $0.35M", () =>
        {
            TestRunner.Assert(Math.Abs(VanguardMountMetadata.ExpectedMass("VG_Wasp_Pod", 65f, 3.8f, 16) - 125.8f) < 0.01f,
                "normal mount mass = empty + per-round * ammo");
            TestRunner.Assert(Math.Abs(VanguardMountMetadata.ExpectedMass(VanguardMountMetadata.HailstormKey, 145f, 0f, 24) - 188f) < 0.01f,
                "Hailstorm uses tracked loaded mass, not zero massPerRound");
            TestRunner.Assert(Math.Abs(VanguardMountMetadata.HailstormShellMassKg - (43f / 24f)) < 0.001f, "Hailstorm shell mass is 43/24 kg");
            TestRunner.Assert(Math.Abs(VanguardMountMetadata.HailstormEmptyCost - (0.35f - 0.35f / 12f)) < 0.0001f,
                "Hailstorm empty cost leaves exactly the per-shell fraction for loadout accounting");
            float loadedCost = VanguardMountMetadata.DisplayedCost(VanguardMountMetadata.HailstormEmptyCost,
                VanguardMountMetadata.HailstormShellCostPerMuzzle, 24);
            TestRunner.Assert(Math.Abs(loadedCost - 0.35f) < 0.0001f, "WeaponChecker loadout cost totals $0.35M");
            TestRunner.Assert(Math.Abs(VanguardMountMetadata.HailstormShellCostPerMuzzle * 24 * 12 - 0.35f) < 0.0001f,
                "firing 24 shells x 12 muzzles bills the same $0.35M");
            TestRunner.Assert(VanguardMountMetadata.Validate("VG_Wasp_Pod", "MGR-40 Wasp x16", 125.8f, 65f, 3.8f, 0f, 0.015f, 16) == null,
                "valid mount passes audit");
            TestRunner.Assert(VanguardMountMetadata.Validate("VG_Wasp_Pod", "MGR-40 Wasp x16", 130f, 65f, 3.8f, 0f, 0.015f, 16) != null,
                "stale mass fails audit");
            TestRunner.Assert(VanguardMountMetadata.Validate(VanguardMountMetadata.HailstormKey, "SC-70 Hailstorm (24 rounds)",
                188f, 145f, 0f, 0.35f, VanguardMountMetadata.HailstormShellCostPerMuzzle, 24) != null,
                "Hailstorm with overpriced empty cost fails audit");
            TestRunner.Assert(VanguardMountMetadata.Validate(VanguardMountMetadata.HailstormKey, "SC-70 Hailstorm (24 rounds)",
                188f, 145f, 0f, VanguardMountMetadata.HailstormEmptyCost, VanguardMountMetadata.HailstormShellCostPerMuzzle, 24) == null,
                "Hailstorm with aligned cost passes audit");
            TestRunner.Assert(VanguardMountMetadata.Validate("VG_Veil_Pod", VeilProfile.PodName,
                VeilProfile.LoadedPodMassKg, VeilProfile.LoadedPodMassKg, 0f, VeilProfile.PodCost, 0f, VeilProfile.TubeCount) == null,
                "Veil countermeasure pod mass/cost aligns cleanly with zero per-round weapon charge");
        });

        TestRunner.Run("Veil IR smoke countermeasure pops behind plane with valid tube vectors and bloom envelope", () =>
        {
            TestRunner.Assert(VeilProfile.DisplayName.Length <= 12, "countermeasure display name fits HUD and C-menu");
            TestRunner.AssertNear(90f, VeilProfile.CloudRadiusM, 0.01f, "180 m smoke cloud diameter = 90 m radius");

            // Burst offset always lands aft and below the aircraft at both hover and jet cruise speeds.
            UnityEngine.Vector3 hoverOff = VeilProfile.ComputeBurstOffset(UnityEngine.Vector3.forward, UnityEngine.Vector3.zero);
            TestRunner.Assert(hoverOff.z <= -VeilProfile.MinAftOffsetM + 0.01f && hoverOff.y < 0f,
                "hover pop places cloud aft and below aircraft");

            UnityEngine.Vector3 jetOff = VeilProfile.ComputeBurstOffset(UnityEngine.Vector3.forward, new UnityEngine.Vector3(0f, 0f, 220f));
            TestRunner.Assert(jetOff.z < hoverOff.z && jetOff.z >= -VeilProfile.MaxAftOffsetM - 0.01f && jetOff.y < 0f,
                "high-speed pop places cloud further aft within clamped envelope");

            // All 8 mortar tubes alternate port/starboard and aim down-aft-outward.
            for (int i = 0; i < VeilProfile.TubeCount; i++)
            {
                UnityEngine.Vector3 pos = VeilProfile.TubeLocalPosition(i);
                UnityEngine.Vector3 dir = VeilProfile.TubeLocalDirection(i);
                float expectedSide = (i & 1) == 0 ? -1f : 1f;
                TestRunner.Assert(Math.Sign(pos.x) == Math.Sign(expectedSide), "tube " + i + " side matches alternating pair");
                TestRunner.Assert(pos.y < 0f, "tube " + i + " sits on ventral underside");
                TestRunner.Assert(dir.y < -0.5f && dir.z < 0f && Math.Sign(dir.x) == Math.Sign(expectedSide),
                    "tube " + i + " discharges down-aft-outward");
            }

            // Effective radius opens immediately, reaches full radius after bloom, and dissipates to zero.
            float r0 = VeilProfile.EffectiveRadius(0f);
            float rFull = VeilProfile.EffectiveRadius(VeilProfile.BloomRampS);
            float rTail = VeilProfile.EffectiveRadius(VeilProfile.CloudDurationS - 1f);
            float rDone = VeilProfile.EffectiveRadius(VeilProfile.CloudDurationS);
            TestRunner.Assert(r0 > 45f && r0 < rFull, "immediate initial bloom smaller than steady cloud");
            TestRunner.AssertNear(VeilProfile.CloudRadiusM, rFull, 0.01f, "reaches full radius after bloom ramp");
            TestRunner.Assert(rTail > 0f && rTail < rFull, "dissipates smoothly in final tail");
            TestRunner.AssertNear(0f, rDone, 0.001f, "zero radius at expiry");

            // Ray-sphere occlusion blocks rays through the smoke cloud and leaves clear lines unblocked.
            var center = new UnityEngine.Vector3(0f, 0f, 500f);
            TestRunner.Assert(VeilProfile.SegmentIntersectsSphere(UnityEngine.Vector3.zero, new UnityEngine.Vector3(0f, 0f, 1000f), center, VeilProfile.CloudRadiusM),
                "ray through cloud center is obscured");
            TestRunner.Assert(!VeilProfile.SegmentIntersectsSphere(UnityEngine.Vector3.zero, new UnityEngine.Vector3(250f, 0f, 1000f), center, VeilProfile.CloudRadiusM),
                "ray outside cloud radius stays clear");
            TestRunner.Assert(VeilProfile.SegmentIntersectsSphere(new UnityEngine.Vector3(0f, 0f, 470f), new UnityEngine.Vector3(0f, 0f, 1200f), center, VeilProfile.CloudRadiusM),
                "target inside cloud is obscured");
        });

        TestRunner.Run("Kraken opens once armed and close enough, and shares its eight darts out", () =>
        {
            TestRunner.Assert(!KrakenProfile.CanOpen(1.4f, 500f), "too young to open");
            TestRunner.Assert(!KrakenProfile.CanOpen(20f, 2201f), "too far to open");
            TestRunner.Assert(KrakenProfile.CanOpen(1.5f, 2200f), "opens at the limits");

            TestRunner.Assert(KrakenProfile.Share(0, 0) == -1, "no contact, no target");
            TestRunner.Assert(Shares(1) == "00000000", "a lone target takes all eight");
            TestRunner.Assert(Shares(2) == "00011111", "two targets: three and five");
            TestRunner.Assert(Shares(4) == "00012312", "the rest go round the others");
            TestRunner.Assert(Shares(KrakenProfile.MaxTargets) == "00012345", "a full list gives every other target one dart");

            TestRunner.Assert(KrakenProfile.Rank(399f, false) < KrakenProfile.Rank(1f, true), "buildings come after vehicles and ships");
            TestRunner.Assert(KrakenProfile.Rank(10f, true) < KrakenProfile.Rank(20f, true), "nearest building first");

            var angles = new HashSet<float>();
            for (int i = 0; i < KrakenProfile.DartCount; i++) angles.Add(KrakenProfile.RingAngleDeg(i) % 360f);
            TestRunner.Assert(angles.Count == KrakenProfile.DartCount, "every dart has its own place in the ring");
            TestRunner.AssertNear(KrakenProfile.BlastYield, 40f, 0.01f, "the closed missile carries the darts' charge as well as its own");
        });

        TestRunner.Run("Every Vanguard prefab hash is unique and listed, and the Kraken has no Vanguard role", () =>
        {
            TestRunner.Assert(new HashSet<int>(VanguardPrefabHashes.All).Count == VanguardPrefabHashes.All.Length, "no hash is used twice");
            TestRunner.Assert(Array.IndexOf(VanguardPrefabHashes.All, VanguardPrefabHashes.Kraken) >= 0 &&
                Array.IndexOf(VanguardPrefabHashes.All, VanguardPrefabHashes.KrakenDart) >= 0, "both Kraken hashes are listed");
            TestRunner.Assert(VanguardKeys.RoleOf(VanguardKeys.Kraken) == VanguardRole.None &&
                VanguardKeys.RoleOf(VanguardKeys.KrakenDart) == VanguardRole.None, "the stock seeker flies the carrier");
        });

        TestRunner.Run("Cathode beam reaches further in thin air", () =>
        {
            const float sea = 1.225f;
            TestRunner.AssertNear(2500f, CathodeProfile.ReachM(sea, sea), 1f, "sea level");
            TestRunner.AssertNear(3500f, CathodeProfile.ReachM(0.736f, sea), 150f, "5 km up");
            TestRunner.AssertNear(5500f, CathodeProfile.ReachM(0.4135f, sea), 250f, "10 km up");
            TestRunner.AssertNear(CathodeProfile.MaxReachM, CathodeProfile.ReachM(0.05f, sea), 0.1f, "capped in near vacuum");
            TestRunner.AssertNear(CathodeProfile.MaxReachM, CathodeProfile.ReachM(0f, sea), 0.1f, "no air at all does not divide by zero");
            TestRunner.AssertNear(0.7f, CathodeProfile.MeanDensity(0.7f, 0.7f, 0.7f), 0.0001f, "level shot keeps its density");
            TestRunner.Assert(CathodeProfile.MeanDensity(0.4f, 0.7f, 1.2f) > 0.4f && CathodeProfile.MeanDensity(0.4f, 0.7f, 1.2f) < 1.2f,
                "a dive lies between the two ends");

            UnityEngine.Vector3 axis = UnityEngine.Vector3.forward;
            UnityEngine.Vector3 near = new UnityEngine.Vector3((float)Math.Sin(7d * Math.PI / 180d), 0f, (float)Math.Cos(7d * Math.PI / 180d));
            UnityEngine.Vector3 wide = new UnityEngine.Vector3((float)Math.Sin(40d * Math.PI / 180d), 0f, (float)Math.Cos(40d * Math.PI / 180d));
            TestRunner.AssertNear(0f, UnityEngine.Vector3.Angle(near, CathodeProfile.Steer(axis, near * 900f)), 0.1f, "bends onto a target inside the cone");
            TestRunner.AssertNear(CathodeProfile.SteerDeg, UnityEngine.Vector3.Angle(axis, CathodeProfile.Steer(axis, wide)), 0.1f, "stops at the magnet limit");
        });

        TestRunner.Run("Cathode cycle bores, bursts, recharges and lets go early", () =>
        {
            const float dt = 0.02f;
            var cycle = new CathodeCycle();
            TestRunner.Assert(cycle.Step(false, dt, 1f) == 0 && cycle.Phase == CathodePhase.Ready, "idle without the trigger");

            cycle.Step(true, dt, 1f);
            for (int i = 0; i < 20; i++) cycle.Step(true, dt, 1f);
            TestRunner.Assert(cycle.Phase == CathodePhase.Boring && cycle.Progress > 0.4f, "holding bores the channel");
            cycle.Step(false, dt, 1f);
            TestRunner.Assert(cycle.Phase == CathodePhase.Ready, "letting go early aborts without a recharge");

            float Until(CathodePhase phase, bool trigger, float power, out int pulses)
            {
                float t = 0f;
                pulses = 0;
                while (cycle.Phase != phase && t < 60f) { pulses += cycle.Step(trigger, dt, power); t += dt; }
                return t;
            }
            TestRunner.AssertNear(CathodeProfile.BoreSeconds, Until(CathodePhase.Burst, true, 1f, out int early), 0.06f, "bore time");
            TestRunner.Assert(early == 0, "no burst pulse while boring");
            TestRunner.AssertNear(CathodeProfile.BurstSeconds, Until(CathodePhase.Recharge, false, 1f, out int fired), 0.06f, "a started burst finishes without the trigger");
            TestRunner.Assert(fired == CathodeProfile.Pulses, "burst fires every pulse, got " + fired);
            float powered = Until(CathodePhase.Ready, true, 1f, out _);
            TestRunner.AssertNear(CathodeProfile.RechargeSeconds, powered, 0.06f, "full power recharge");
            Until(CathodePhase.Recharge, true, 1f, out _);
            TestRunner.Assert(Until(CathodePhase.Ready, false, 0f, out _) > powered * 2f, "without aircraft power it still recharges, slowly");
        });

        TestRunner.Run("Cathode damage falls with depth and distance", () =>
        {
            float muzzle = CathodeProfile.DamageShare(0f, 2500f, 0f);
            TestRunner.AssertNear(1f, muzzle, 0.001f, "full pulse at the muzzle");
            TestRunner.Assert(CathodeProfile.DamageShare(0f, 2500f, 1f) < muzzle
                && CathodeProfile.DamageShare(0f, 2500f, 4f) < CathodeProfile.DamageShare(0f, 2500f, 1f), "deeper parts take less");
            TestRunner.Assert(CathodeProfile.DamageShare(0f, 2500f, 1f) > 0.5f, "the part behind the skin still takes most of it");
            TestRunner.Assert(CathodeProfile.DamageShare(2000f, 2500f, 0f) < CathodeProfile.DamageShare(500f, 2500f, 0f), "spreads with distance");
            TestRunner.AssertNear(0f, CathodeProfile.DamageShare(2500f, 2500f, 0f), 0.0001f, "nothing past the reach");
            TestRunner.Assert(CathodeProfile.PulseGlow(0f, false) > CathodeProfile.PulseGlow(0.19f, false), "each pulse fades");
            TestRunner.AssertNear(CathodeProfile.PulseGlow(0f, true), CathodeProfile.PulseGlow(0.13f, true), 0.0001f, "no flicker with reduced flashes");
        });

        TestRunner.Run("Hawc runs level under its carrier before it climbs", () =>
        {
            TestRunner.AssertNear(5000f, GlideProfile.Plan(0.5f, 200000f, 5000f).Altitude, 0.1f, "level at first");
            TestRunner.AssertNear(GlideProfile.Ceiling, GlideProfile.Plan(GlideProfile.ClearTime, 200000f, 5000f).Altitude, 0.1f, "then up");
        });
    }

    private static string Shares(int contacts)
    {
        string shares = "";
        for (int i = 0; i < KrakenProfile.DartCount; i++) shares += KrakenProfile.Share(i, contacts);
        return shares;
    }
}
