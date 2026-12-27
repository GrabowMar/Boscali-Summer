using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.World.Domain;
using BoscaliSummer.Features.World.Runtime;

namespace BoscaliSummer.Tests.Suites;

internal static class ModularBaseTests
{
    private sealed class FakeBaseEntry : IBaseRuntimeEntry
    {
        public string BaseId { get; set; } = "b1";
        public byte Side { get; set; } = 1;
        public Vector3 GlobalPos { get; set; }
        public ModularBaseView View { get; set; }
        public ModularBaseView SnapshotView() => View;
        public bool TickRepair(float dtSeconds) => false;
        public bool TryAddExternalRepairReserve(float amount) => false;
    }

    private sealed class FakePort : IModularBasePort
    {
        public readonly List<ModularBaseView> Views = new List<ModularBaseView>();
        public int Count => Views.Count;
        public IReadOnlyList<ModularBaseView> Snapshot() => Views;
        public float SectorSlowdownFactor(byte side, float x, float z)
        {
            float combined = 0f;
            for (int i = 0; i < Views.Count; i++)
            {
                ModularBaseView v = Views[i];
                if (v.Destroyed || v.ActiveModules <= 0 || v.Side == 0 || v.Side == side) continue;
                float dx = v.X - x, dz = v.Z - z;
                float dist = MathF.Sqrt(dx * dx + dz * dz);
                combined = ModularBaseGeoRules.CombineSlowdowns(combined,
                    ModularBaseGeoRules.SlowdownContribution(v.SlowdownFactor, v.SlowdownRadiusM, v.FootprintRadius, v.Integrity01, v.CoreAlive, dist));
            }
            return combined;
        }
    }

    private static ModularBaseRepairState MakeStandardBase(BaseTier tier)
    {
        BaseTierSpec spec = ModularBaseCatalogDomain.SpecOf(tier);
        float m = spec.HpMultiplier;
        var modules = new List<BaseModuleState>
        {
            new BaseModuleState(0, BaseModuleRole.Foundation, false, 500f * m),
            new BaseModuleState(1, BaseModuleRole.CoreCitadel, true, 420f * m),
            new BaseModuleState(2, BaseModuleRole.PowerCore, false, 220f * m),
            new BaseModuleState(3, BaseModuleRole.RadarEw, false, 160f * m),
            new BaseModuleState(4, BaseModuleRole.RepairBay, false, 240f * m),
            new BaseModuleState(5, BaseModuleRole.MunitionsVault, false, 200f * m),
            new BaseModuleState(6, BaseModuleRole.SamVls, false, 210f * m),
            new BaseModuleState(7, BaseModuleRole.CiwsGun, false, 180f * m),
        };
        return new ModularBaseRepairState(spec, modules);
    }

    private static bool Near(float a, float b, float eps = 0.001f) => MathF.Abs(a - b) <= eps;

    public static void Run()
    {
        TestRunner.BeginSuite("90. Modular Fortified Bases & PaddleGameSO");

        TestRunner.Run("Tier 1-3 specs match canonical contract and progress monotonically", () =>
        {
            BaseTierSpec t1 = ModularBaseCatalogDomain.SpecOf(BaseTier.T1);
            BaseTierSpec t2 = ModularBaseCatalogDomain.SpecOf(BaseTier.T2);
            BaseTierSpec t3 = ModularBaseCatalogDomain.SpecOf(BaseTier.T3);

            TestRunner.AssertEqual(4, t1.ExpectedOuterModules, "T1 outer modules");
            TestRunner.Assert(Near(t1.HpMultiplier, 1.0f) && Near(t1.ArmorMultiplier, 1.35f) && Near(t1.RepairReserveMultiplier, 1.5f), "T1 mults");
            TestRunner.AssertEqual(2, t1.MaxRebuilds, "T1 rebuilds");
            TestRunner.Assert(Near(t1.RebuildCeilings[0], 0.85f) && Near(t1.RebuildCeilings[1], 0.65f), "T1 ceilings");
            TestRunner.AssertEqual(350, t1.Value, "T1 value");
            TestRunner.Assert(Near(t1.Slowdown, 0.25f), "T1 slowdown");

            TestRunner.AssertEqual(7, t2.ExpectedOuterModules, "T2 outer modules");
            TestRunner.Assert(Near(t2.HpMultiplier, 2.2f) && Near(t2.ArmorMultiplier, 1.85f) && Near(t2.RepairReserveMultiplier, 2.5f), "T2 mults");
            TestRunner.AssertEqual(4, t2.MaxRebuilds, "T2 rebuilds");
            TestRunner.AssertEqual(4, t2.RebuildCeilings.Length, "T2 ceiling count");
            TestRunner.AssertEqual(850, t2.Value, "T2 value");
            TestRunner.Assert(Near(t2.Slowdown, 0.55f), "T2 slowdown");

            TestRunner.Assert(t3.ExpectedOuterModules >= 10 && t3.ExpectedOuterModules <= 12, "T3 outer modules");
            TestRunner.Assert(Near(t3.HpMultiplier, 4.0f) && Near(t3.ArmorMultiplier, 2.50f) && Near(t3.RepairReserveMultiplier, 3.5f), "T3 mults");
            TestRunner.AssertEqual(6, t3.MaxRebuilds, "T3 rebuilds");
            TestRunner.Assert(Near(t3.RebuildCeilings[0], 0.85f) && Near(t3.RebuildCeilings[5], 0.25f), "T3 ceilings");
            TestRunner.AssertEqual(2000, t3.Value, "T3 value");
            TestRunner.Assert(Near(t3.Slowdown, 1.00f), "T3 slowdown");

            TestRunner.Assert(t1.HpMultiplier < t2.HpMultiplier && t2.HpMultiplier < t3.HpMultiplier, "monotonic HP");
            TestRunner.Assert(t1.ArmorMultiplier < t2.ArmorMultiplier && t2.ArmorMultiplier < t3.ArmorMultiplier, "monotonic armor");
            TestRunner.Assert(t1.Value < t2.Value && t2.Value < t3.Value, "monotonic value");
            TestRunner.Assert(t1.Slowdown < t2.Slowdown && t2.Slowdown < t3.Slowdown, "monotonic slowdown");

            TestRunner.AssertEqual("BS_Base_Sea_T1", ModularBaseCatalogDomain.PrefabKey(BaseGeography.Sea, BaseTier.T1), "Sea T1 key");
            TestRunner.AssertEqual(0x42534D11, ModularBaseCatalogDomain.PrefabHash(BaseGeography.Sea, BaseTier.T1), "Sea T1 hash");
            TestRunner.AssertEqual(0x42534D13, ModularBaseCatalogDomain.PrefabHash(BaseGeography.Sea, BaseTier.T3), "Sea T3 hash");
            TestRunner.AssertEqual(0x42534D22, ModularBaseCatalogDomain.PrefabHash(BaseGeography.Flat, BaseTier.T2), "Flat T2 hash");
            TestRunner.AssertEqual(0x42534D33, ModularBaseCatalogDomain.PrefabHash(BaseGeography.Mountain, BaseTier.T3), "Mountain T3 hash");
            TestRunner.AssertEqual(0x42534631, ModularBaseCatalogDomain.SeaFortPrefabHash, "BS_SeaFort hash preserved");
        });

        TestRunner.Run("Section tag parser reads [T<n>:<ROLE>] DisplayName and filters tiers cleanly", () =>
        {
            BaseSectionTag t1 = ModularBaseCatalogDomain.ParseSectionTag("[T1:FOUNDATION] Rock Piers");
            TestRunner.Assert(t1.HasTag && t1.MinTier == 1 && t1.Role == BaseModuleRole.Foundation && t1.DisplayName == "Rock Piers", "foundation tag");

            BaseSectionTag t2 = ModularBaseCatalogDomain.ParseSectionTag("[T2:REPAIR] Service Bay");
            TestRunner.Assert(t2.HasTag && t2.MinTier == 2 && t2.Role == BaseModuleRole.RepairBay && t2.DisplayName == "Service Bay", "repair tag");

            BaseSectionTag t3 = ModularBaseCatalogDomain.ParseSectionTag("[t3:munitions] Deep Magazine");
            TestRunner.Assert(t3.HasTag && t3.MinTier == 3 && t3.Role == BaseModuleRole.MunitionsVault && t3.DisplayName == "Deep Magazine", "munitions tag");

            BaseSectionTag untagged = ModularBaseCatalogDomain.ParseSectionTag("LEGACY HULL", isRoot: false, isPad: true, isSensor: false, isCritical: false);
            TestRunner.Assert(!untagged.HasTag && untagged.MinTier == 1 && untagged.Role == BaseModuleRole.VtolPad, "untagged fallback");

            var master = new SeaLayout
            {
                Kind = (SeaKind)2,
                Key = "BS_ModBase_Mountain",
                Palette = new byte[] { 128, 128, 128 },
                Sections = new[]
                {
                    new SeaSection { Name = "[T1:FOUNDATION] Piers", Parent = -1, Boxes = Array.Empty<SeaBox>(), Pieces = Array.Empty<SeaPiece>() },
                    new SeaSection { Name = "[T1:CORE] Citadel", Parent = 0, Critical = true, Boxes = Array.Empty<SeaBox>(), Pieces = Array.Empty<SeaPiece>() },
                    new SeaSection { Name = "[T2:REPAIR] Gallery", Parent = 1, Boxes = Array.Empty<SeaBox>(), Pieces = Array.Empty<SeaPiece>() },
                    new SeaSection { Name = "[T3:SAM] Summit VLS", Parent = 2, Boxes = Array.Empty<SeaBox>(), Pieces = Array.Empty<SeaPiece>() },
                },
                Mounts = new[]
                {
                    new SeaMount(1, Vector3.zero, 0f, MountKind.Gun),
                    new SeaMount(2, Vector3.zero, 0f, MountKind.Gun),
                    new SeaMount(3, Vector3.zero, 0f, MountKind.Missile),
                },
            };

            SeaLayout f1 = ModularBaseCatalogDomain.FilterLayoutForTier(master, BaseGeography.Mountain, BaseTier.T1, out _, out _);
            TestRunner.AssertEqual(2, f1.Sections.Length, "T1 keeps 2 sections");
            TestRunner.AssertEqual(1, f1.Mounts.Length, "T1 keeps 1 mount");

            SeaLayout f2 = ModularBaseCatalogDomain.FilterLayoutForTier(master, BaseGeography.Mountain, BaseTier.T2, out _, out _);
            TestRunner.AssertEqual(3, f2.Sections.Length, "T2 keeps 3 sections");
            TestRunner.AssertEqual(2, f2.Mounts.Length, "T2 keeps 2 mounts");

            SeaLayout f3 = ModularBaseCatalogDomain.FilterLayoutForTier(master, BaseGeography.Mountain, BaseTier.T3, out _, out _);
            TestRunner.AssertEqual(4, f3.Sections.Length, "T3 keeps 4 sections");
            TestRunner.AssertEqual(3, f3.Mounts.Length, "T3 keeps 3 mounts");
        });

        TestRunner.Run("Repair enforces 35 s cooldown, finite reserve depletion, and fatigue cap ratchet", () =>
        {
            ModularBaseRepairState state = MakeStandardBase(BaseTier.T1);
            var rebuilt = new List<int>();

            state.OnDamage(7, 0f, isNowBroken: true); // Break CIWS
            TestRunner.Assert(!state.Tick(10f, rebuilt, out _), "no repair at 10 s cooldown");
            TestRunner.Assert(!state.Tick(24f, rebuilt, out _), "no repair at 34 s cooldown");

            TestRunner.Assert(state.Tick(2f, rebuilt, out _), "rebuilds once cooldown reaches 36 s");
            TestRunner.AssertEqual(1, rebuilt.Count, "1 module rebuilt");
            TestRunner.AssertEqual(7, rebuilt[0], "CIWS rebuilt");
            TestRunner.Assert(Near(state.Modules[7].StructuralCap01, 0.85f), "1st rebuild cap 0.85");
            TestRunner.Assert(Near(state.Modules[7].Hp, 180f * 0.85f, 0.5f), "rebuilt HP equals capped max");
            TestRunner.Assert(state.RepairReserveRemaining < state.RepairReserveMax, "reserve consumed");

            // Break again -> 2nd rebuild ratchets down to 0.65.
            state.OnDamage(7, 0f, isNowBroken: true);
            TestRunner.Assert(state.Tick(36f, rebuilt, out _), "2nd rebuild succeeds after cooldown");
            TestRunner.Assert(Near(state.Modules[7].StructuralCap01, 0.65f), "2nd rebuild cap 0.65");
            TestRunner.AssertEqual(2, state.TotalRebuildsUsed, "2 rebuilds used");

            // Break 3rd time -> T1 MaxRebuilds (2) reached, cannot rebuild again.
            state.OnDamage(7, 0f, isNowBroken: true);
            TestRunner.Assert(!state.Tick(36f, rebuilt, out bool exhausted), "3rd rebuild refused at MaxRebuilds");
            TestRunner.Assert(exhausted && state.RepairExhausted, "base marks repair exhausted");
            TestRunner.Assert(state.Modules[7].Broken, "CIWS remains destroyed");
            TestRunner.Assert(!state.TryAddExternalRepairReserve(500f), "exhausted base refuses external top-up");
        });

        TestRunner.Run("Power, Radar, RepairBay, and Munitions synergies degrade correctly", () =>
        {
            ModularBaseRepairState state = MakeStandardBase(BaseTier.T2);
            TestRunner.Assert(state.Synergy.HasPower && state.Synergy.HasRadar && state.Synergy.HasRepairBay && state.Synergy.HasMunitions, "all online");
            TestRunner.Assert(Near(state.Synergy.RepairRateMultiplier, 1.0f), "full repair rate");

            state.OnDamage(4, 0f, true); // RepairBay destroyed
            TestRunner.Assert(!state.Synergy.HasRepairBay && Near(state.Synergy.RepairRateMultiplier, 0.35f), "emergency repair rate without bay");

            state.OnDamage(5, 0f, true); // MunitionsVault destroyed
            TestRunner.Assert(!state.Synergy.HasMunitions && Near(state.Synergy.WeaponAmmoMultiplier, 0.60f), "ammo penalty");

            state.OnDamage(2, 0f, true); // PowerCore destroyed -> radar + repair go offline!
            TestRunner.Assert(!state.Synergy.HasPower && !state.Synergy.HasRadar && !state.Synergy.HasRepairBay, "cascade loss without power");
            TestRunner.Assert(Near(state.Synergy.RepairRateMultiplier, 0f), "zero repair without power");
            TestRunner.Assert(Near(state.Synergy.RadarRangeMultiplier, 0.40f), "degraded radar");
            TestRunner.Assert(Near(state.Synergy.WeaponReloadMultiplier, 1.85f), "worst reload without power+munitions");
            var rebuilt = new List<int>();
            TestRunner.Assert(!state.Tick(40f, rebuilt, out _), "no repair ticks while unpowered");
        });

        TestRunner.Run("Modules destroy independently, Foundation ignores damage, Core loss halves slowdown without neutralization", () =>
        {
            ModularBaseRepairState state = MakeStandardBase(BaseTier.T3);
            var rebuilt = new List<int>();

            // 1. Damaging/breaking Foundation is ignored and never affects siblings.
            state.OnDamage(0, 0f, isNowBroken: true);
            TestRunner.Assert(!state.Modules[0].Broken && !state.BaseNeutralized, "foundation ignores destruction");
            TestRunner.AssertEqual(7, state.ActiveModuleCount, "all 7 active modules still standing");

            // 2. Destroying SAM (6) leaves every sibling at 100% HP and active.
            float coreMax = state.Modules[1].MaxHp;
            float ciwsMax = state.Modules[7].MaxHp;
            state.OnDamage(6, 0f, isNowBroken: true);
            TestRunner.Assert(state.Modules[6].Broken && !state.Modules[7].Broken && !state.Modules[1].Broken, "SAM broken independently");
            TestRunner.Assert(Near(state.Modules[1].Hp, coreMax) && Near(state.Modules[7].Hp, ciwsMax), "siblings at 100% HP");

            // 3. Destroying Core (1) marks CoreDestroyed, cuts slowdown to 50%, leaves base active & repairable for outer modules.
            state.OnDamage(1, 0f, isNowBroken: true);
            TestRunner.Assert(state.CoreDestroyed, "Core destroyed");
            TestRunner.Assert(!state.BaseNeutralized, "Core alone does NOT neutralize base");
            TestRunner.Assert(state.Integrity01 > 0.1f, "surviving modules retain integrity");
            float fullSlow = ModularBaseGeoRules.SlowdownContribution(1.0f, 9000f, 78f, 1.0f, coreAlive: true, distanceM: 0f);
            float noCoreSlow = ModularBaseGeoRules.SlowdownContribution(1.0f, 9000f, 78f, 1.0f, coreAlive: false, distanceM: 0f);
            TestRunner.Assert(Near(noCoreSlow, fullSlow * 0.5f), "Core loss halves slowdown");

            // Surviving PowerCore + RepairBay rebuild SAM (6) but never rebuild Core (1).
            TestRunner.Assert(state.Tick(40f, rebuilt, out _), "surviving bay rebuilds non-core module");
            TestRunner.Assert(rebuilt.Contains(6) && !rebuilt.Contains(1), "SAM rebuilt, Core stays destroyed");
            TestRunner.Assert(state.Modules[1].Broken && !state.Modules[6].Broken, "Core remains non-reconstructible");

            // 4. Neutralization happens only once every non-foundation module is destroyed.
            for (int i = 2; i <= 7; i++)
            {
                state.OnDamage(i, 0f, isNowBroken: true);
                if (i < 7) TestRunner.Assert(!state.BaseNeutralized, "not neutralized while module remains");
            }
            TestRunner.Assert(state.AllModulesDestroyed && state.BaseNeutralized, "neutralized once all modules destroyed");
            TestRunner.Assert(Near(state.Integrity01, 0f), "integrity zero when neutralized");
            TestRunner.Assert(!state.Tick(120f, rebuilt, out _), "never repairs after full neutralization");
            TestRunner.Assert(!state.TryAddExternalRepairReserve(1000f), "never accepts reserve after full neutralization");
        });

        TestRunner.Run("PaddleGameSO graph, RuntimeSet, EventChannels, and delegates function offline", () =>
        {
            ModularBaseSoGraph graph = ModularBaseSoGraph.CreateDefault();
            try
            {
                int setChanges = 0;
                graph.RuntimeSet.Changed += () => setChanges++;
                var fake = new FakeBaseEntry();
                graph.RuntimeSet.Add(fake);
                graph.RuntimeSet.Add(fake); // duplicate ignored
                TestRunner.AssertEqual(1, graph.RuntimeSet.Count, "RuntimeSet unique add");
                TestRunner.AssertEqual(1, setChanges, "RuntimeSet Changed fired once");
                graph.RuntimeSet.Remove(fake);
                TestRunner.AssertEqual(0, graph.RuntimeSet.Count, "RuntimeSet remove");

                BaseDestroyedEvent received = default;
                graph.DestroyedChannel.Subscribe(e => received = e);
                graph.DestroyedChannel.Subscribe(_ => throw new InvalidOperationException("fault isolated"));
                graph.DestroyedChannel.Raise(new BaseDestroyedEvent("id1", "Ironpeak", BaseGeography.Mountain, BaseTier.T3, 2, 2000, 1f, 500f, 2f));
                TestRunner.AssertEqual("Ironpeak", received.DisplayName, "EventChannel delivered despite sibling throw");

                ModularBaseRepairState repair = MakeStandardBase(BaseTier.T1);
                repair.OnDamage(1, 0f, isNowBroken: true); // Core down only
                TestRunner.Assert(!graph.DestructionPolicy.ShouldDestroy(repair, 1, graph.RoleTagOf(BaseModuleRole.CoreCitadel)), "default policy does not destroy on Core alone");
                for (int i = 2; i <= 7; i++) repair.OnDamage(i, 0f, isNowBroken: true);
                TestRunner.Assert(graph.DestructionPolicy.ShouldDestroy(repair, 7, graph.RoleTagOf(BaseModuleRole.CiwsGun)), "default policy destroys when all modules gone");

                var legacy = UnityEngine.ScriptableObject.CreateInstance<CoreCitadelDestructionPolicySO>();
                try
                {
                    TestRunner.Assert(legacy.ShouldDestroy(1, 1, graph.RoleTagOf(BaseModuleRole.CoreCitadel)), "legacy policy destroys on core");
                    TestRunner.Assert(!legacy.ShouldDestroy(6, 1, graph.RoleTagOf(BaseModuleRole.SamVls)), "legacy policy ignores outer module");
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(legacy);
                }

                ModularBaseRepairState healthy = MakeStandardBase(BaseTier.T1);
                TestRunner.Assert(Near(graph.SynergyPolicy.Evaluate(healthy.Modules).RepairRateMultiplier, 1f), "SynergyPolicySO live");
            }
            finally
            {
                graph.Dispose();
            }
        });

        TestRunner.Run("Grounding rules, slowdown falloff, and ModularBaseState port binding", () =>
        {
            TestRunner.Assert(Near(ModularBaseGeoRules.GroundElevation(BaseGeography.Sea, 120f, 0f), 0f), "Sea pinned to 0");
            TestRunner.Assert(Near(ModularBaseGeoRules.GroundElevation(BaseGeography.Mountain, 642.5f, 0f), 642.5f), "Mountain grounded to terrain Y");
            TestRunner.Assert(ModularBaseGeoRules.ValidateSkirtGrounding(BaseGeography.Sea, 0f, 75f, 60f), "valid sea depth");
            TestRunner.Assert(!ModularBaseGeoRules.ValidateSkirtGrounding(BaseGeography.Sea, 0f, 75f, 4f), "shallow sea rejected");
            TestRunner.Assert(ModularBaseGeoRules.ValidateSkirtGrounding(BaseGeography.Flat, 3.5f, 105f, 0f), "valid flat slope");
            TestRunner.Assert(!ModularBaseGeoRules.ValidateSkirtGrounding(BaseGeography.Flat, 18f, 105f, 0f), "steep flat slope rejected");
            TestRunner.Assert(ModularBaseGeoRules.ValidateSkirtGrounding(BaseGeography.Mountain, 42f, 42f, 0f), "mountain bench grounded on -48 m piers");

            var port = new FakePort();
            port.Views.Add(new ModularBaseView(
                "mb_red_t3", "Ironpeak Citadel", ModularBaseGeography.Mountain, 3, 2,
                1000f, 600f, 1000f, 78f, 1f, 1f, 1f, 0, 6, 8, 8,
                coreAlive: true, destroyed: false, repairExhausted: false,
                true, true, true, true, 9000f, 1.0f));
            Action unbind = ModularBaseState.PortSlot.Bind(port, "test");
            try
            {
                float onBase = ModularBaseState.SectorSlowdownFactor(1, 1000f, 1000f);
                float friendly = ModularBaseState.SectorSlowdownFactor(2, 1000f, 1000f);
                float far = ModularBaseState.SectorSlowdownFactor(1, 20000f, 1000f);
                TestRunner.Assert(Near(onBase, 1.0f), "full slowdown on hostile T3");
                TestRunner.Assert(Near(friendly, 0f), "zero slowdown on friendly side");
                TestRunner.Assert(Near(far, 0f), "zero slowdown outside radius");
            }
            finally
            {
                unbind();
            }
        });

        TestRunner.Run("MapManifest parses modularBases[] JSON schema cleanly", () =>
        {
            const string json = @"{
                ""id"": ""testmap"",
                ""modularBases"": [
                    {
                        ""id"": ""mb_blue_mountain_t3_1"",
                        ""name"": ""Ironpeak Citadel"",
                        ""archetype"": ""mountain"",
                        ""tier"": 3,
                        ""x"": 12450.0,
                        ""y"": 642.5,
                        ""z"": -8120.0,
                        ""heading"": 135.0,
                        ""side"": ""blue"",
                        ""seed"": 41092,
                        ""slopeDeg"": 24.5,
                        ""waterDepth"": 0.0,
                        ""footprintRadius"": 78.0,
                        ""modules"": [""core_citadel"", ""radar_ew"", ""power_core"", ""repair_bay"", ""sam_vls"", ""ciws_gun"", ""vtol_pad"", ""munitions_vault""]
                    }
                ]
            }";
            MapManifest parsed = MapManifest.Parse(json);
            TestRunner.Assert(parsed != null && parsed.modularBases != null && parsed.modularBases.Length == 1, "parsed 1 base");
            MapManifest.ModularBase mb = parsed.modularBases[0];
            TestRunner.AssertEqual("mb_blue_mountain_t3_1", mb.id, "id");
            TestRunner.AssertEqual("Ironpeak Citadel", mb.name, "name");
            TestRunner.AssertEqual("mountain", mb.archetype, "archetype");
            TestRunner.AssertEqual(3, mb.tier, "tier");
            TestRunner.Assert(Near(mb.y, 642.5f) && Near(mb.slopeDeg, 24.5f), "elevation and slope");
            TestRunner.AssertEqual(8, mb.modules.Length, "8 role modules");
            TestRunner.AssertEqual((byte)1, ModularBaseCatalogDomain.ResolveSide(mb.side), "blue resolves to side 1");

            var presets = ModularBaseCatalogDomain.BuildVanillaMissionStartPresets("Heartland", new[]
            {
                ("AirbaseA", (byte)1, 0f, 0f),
                ("AirbaseB", (byte)2, 20000f, 0f),
            });
            TestRunner.AssertEqual(2, presets.Count, "1 deterministic preset per faction");
        });

        TestRunner.Run("Pregenerated grid catalog validates all 9 (Geography, Tier) layouts with zero overlaps", () =>
        {
            var knownAssets = new HashSet<string>(ModularBaseGridCatalog.CanonicalAssetKeys, StringComparer.Ordinal);
            TestRunner.AssertEqual(27, knownAssets.Count, "27 canonical pregenerated assets (9 fnd + 9 mod + 9 ruin)");

            foreach (BaseGeography geo in new[] { BaseGeography.Sea, BaseGeography.Flat, BaseGeography.Mountain })
            {
                int prevMods = 0;
                foreach (BaseTier tier in new[] { BaseTier.T1, BaseTier.T2, BaseTier.T3 })
                {
                    BaseGridPlan plan = ModularBaseGridCatalog.Build(geo, tier);
                    TestRunner.Assert(plan != null && plan.Cells != null && plan.Cells.Length > 0, geo + " T" + (int)tier + " non-empty");
                    TestRunner.AssertEqual(ModularBaseCatalogDomain.PrefabKey(geo, tier), plan.Key, "key matches");

                    var fnds = new List<BaseGridCell>();
                    var mods = new List<BaseGridCell>();
                    var roles = new HashSet<BaseModuleRole>();
                    float expectedY = geo == BaseGeography.Sea ? ModularBaseGridCatalog.SeaDeckHeightM : 0f;

                    for (int i = 0; i < plan.Cells.Length; i++)
                    {
                        BaseGridCell c = plan.Cells[i];
                        TestRunner.Assert(knownAssets.Contains(c.AssetKey), "known asset " + c.AssetKey);
                        if (c.Role == BaseModuleRole.Foundation)
                        {
                            fnds.Add(c);
                        }
                        else
                        {
                            mods.Add(c);
                            roles.Add(c.Role);
                            TestRunner.Assert(Near(c.Y, expectedY, 0.05f), geo + " module Y matches datum (" + c.DisplayName + ")");
                            TestRunner.Assert(!string.IsNullOrEmpty(c.RuinAssetKey) && knownAssets.Contains(c.RuinAssetKey),
                                "module has valid ruin asset " + c.RuinAssetKey);
                        }
                    }

                    TestRunner.Assert(fnds.Count > 0, geo + " T" + (int)tier + " has foundation tiles");
                    TestRunner.Assert(mods.Count > prevMods, geo + " T" + (int)tier + " monotonic module growth");
                    TestRunner.Assert(mods.Count + 1 < 200, geo + " T" + (int)tier + " well under 255 UnitPart byte ID limit");
                    TestRunner.Assert(roles.Contains(BaseModuleRole.CoreCitadel) &&
                                      roles.Contains(BaseModuleRole.PowerCore) &&
                                      roles.Contains(BaseModuleRole.RadarEw),
                        geo + " T" + (int)tier + " has Core/Power/Radar");
                    prevMods = mods.Count;

                    for (int i = 0; i < mods.Count; i++)
                    {
                        BaseGridCell a = mods[i];
                        double ra = a.UnityYawDeg * Math.PI / 180.0;
                        float ahx = 0.5f * ((float)Math.Abs(Math.Cos(ra)) * a.FootprintSx + (float)Math.Abs(Math.Sin(ra)) * a.FootprintSz);
                        float ahz = 0.5f * ((float)Math.Abs(Math.Sin(ra)) * a.FootprintSx + (float)Math.Abs(Math.Cos(ra)) * a.FootprintSz);
                        for (int j = i + 1; j < mods.Count; j++)
                        {
                            BaseGridCell b = mods[j];
                            double rb = b.UnityYawDeg * Math.PI / 180.0;
                            float bhx = 0.5f * ((float)Math.Abs(Math.Cos(rb)) * b.FootprintSx + (float)Math.Abs(Math.Sin(rb)) * b.FootprintSz);
                            float bhz = 0.5f * ((float)Math.Abs(Math.Sin(rb)) * b.FootprintSx + (float)Math.Abs(Math.Cos(rb)) * b.FootprintSz);
                            bool overlaps = Math.Abs(a.X - b.X) < (ahx + bhx - 0.15f) &&
                                            Math.Abs(a.Z - b.Z) < (ahz + bhz - 0.15f);
                            TestRunner.Assert(!overlaps,
                                "no overlap in " + geo + " T" + (int)tier + ": " + a.DisplayName + " vs " + b.DisplayName);
                        }
                    }
                }
            }
        });

        TestRunner.EndSuite();
    }
}
