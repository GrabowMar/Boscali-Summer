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
    }
}
