using System;
using System.IO;
using System.Linq;
using BepInEx.Configuration;
using BepInEx.Logging;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Core.Settings;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Tests.Suites;

internal static class ModuleGraphTests
{
    private sealed class MockFeatureModule : FeatureModule
    {
        private readonly string id;
        private readonly string displayName;
        private readonly string[] dependencies;
        public int InstallCount { get; private set; }
        public int RollbackCount { get; private set; }
        public int ShutdownCount { get; private set; }

        public MockFeatureModule(string id, string displayName, string[] dependencies = null)
        {
            this.id = id;
            this.displayName = displayName;
            this.dependencies = dependencies ?? Array.Empty<string>();
        }

        public override string Id => id;
        public override string DisplayName => displayName;
        public override string[] Dependencies => dependencies;

        public override void Install(ModuleContext ctx)
        {
            InstallCount++;
            ctx.OnTeardown(() => RollbackCount++);
            ctx.OnShutdown(() => ShutdownCount++);
        }
    }

    public static void Run()
    {
        TestRunner.BeginSuite("1. ModuleGraph, ModuleMetadata, BoscaliMod & MissionProfile");

        TestRunner.Run("Topological sort multi-hop A -> B -> C across permutations", () =>
        {
            var a = new ModuleMetadata("mod-a", "Module A", "mod-b");
            var b = new ModuleMetadata("mod-b", "Module B", "mod-c");
            var c = new ModuleMetadata("mod-c", "Module C");

            var order1 = ModuleGraph.Sort(new[] { a, b, c });
            TestRunner.AssertEqual(3, order1.Length, "order1 length");
            TestRunner.AssertEqual("mod-c", new[] { a, b, c }[order1[0]].Id, "first must be mod-c");
            TestRunner.AssertEqual("mod-b", new[] { a, b, c }[order1[1]].Id, "second must be mod-b");
            TestRunner.AssertEqual("mod-a", new[] { a, b, c }[order1[2]].Id, "third must be mod-a");

            var input2 = new[] { b, c, a };
            var order2 = ModuleGraph.Sort(input2);
            TestRunner.AssertEqual("mod-c", input2[order2[0]].Id, "perm first");
            TestRunner.AssertEqual("mod-b", input2[order2[1]].Id, "perm second");
            TestRunner.AssertEqual("mod-a", input2[order2[2]].Id, "perm third");
        });

        TestRunner.Run("Topological sort diamond DAG & external available deps", () =>
        {
            var core = new ModuleMetadata("base-core", "Base", "already-loaded");
            var left = new ModuleMetadata("left-wing", "Left", "base-core");
            var right = new ModuleMetadata("right-wing", "Right", "base-core");
            var top = new ModuleMetadata("top-cmd", "Top", "left-wing", "right-wing");

            var mods = new[] { top, right, left, core };
            var order = ModuleGraph.Sort(mods, new[] { "already-loaded" });
            int pos(string id)
            {
                for (int i = 0; i < order.Length; i++)
                    if (mods[order[i]].Id == id) return i;
                return -1;
            }
            TestRunner.Assert(pos("base-core") < pos("left-wing"), "core before left");
            TestRunner.Assert(pos("base-core") < pos("right-wing"), "core before right");
            TestRunner.Assert(pos("left-wing") < pos("top-cmd"), "left before top");
            TestRunner.Assert(pos("right-wing") < pos("top-cmd"), "right before top");
        });

        TestRunner.Run("Cycle detection throws InvalidOperationException (2-node and 3-node)", () =>
        {
            var a2 = new ModuleMetadata("mod-a", "A", "mod-b");
            var b2 = new ModuleMetadata("mod-b", "B", "mod-a");
            var ex2 = TestRunner.AssertThrows<InvalidOperationException>(() => ModuleGraph.Sort(new[] { a2, b2 }), "2-node cycle");
            TestRunner.Assert(ex2.Message.Contains("cycle", StringComparison.OrdinalIgnoreCase), "cycle message");

            var a3 = new ModuleMetadata("mod-a", "A", "mod-b");
            var b3 = new ModuleMetadata("mod-b", "B", "mod-c");
            var c3 = new ModuleMetadata("mod-c", "C", "mod-a");
            TestRunner.AssertThrows<InvalidOperationException>(() => ModuleGraph.Sort(new[] { a3, b3, c3 }), "3-node cycle");
        });

        TestRunner.Run("Self-dependency rejected by ModuleMetadata", () =>
        {
            TestRunner.AssertThrows<ArgumentException>(() => new ModuleMetadata("self-mod", "Self", "self-mod"), "self dep");
        });

        TestRunner.Run("Duplicate ID detection throws InvalidOperationException in Sort & MissingDependencies", () =>
        {
            var d1 = new ModuleMetadata("dup-id", "First");
            var d2 = new ModuleMetadata("dup-id", "Second");
            var ex1 = TestRunner.AssertThrows<InvalidOperationException>(() => ModuleGraph.Sort(new[] { d1, d2 }), "Sort dup");
            TestRunner.Assert(ex1.Message.Contains("Duplicate", StringComparison.OrdinalIgnoreCase), "dup msg Sort");

            var ex2 = TestRunner.AssertThrows<InvalidOperationException>(() => ModuleGraph.MissingDependencies(new[] { d1, d2 }), "MissingDependencies dup");
            TestRunner.Assert(ex2.Message.Contains("Duplicate", StringComparison.OrdinalIgnoreCase), "dup msg MissingDependencies");

            TestRunner.AssertThrows<InvalidOperationException>(() => ModuleGraph.MissingDependencies(new[] { d1 }, new[] { "dup-id" }), "available collision");
        });

        TestRunner.Run("Sort throws InvalidOperationException on missing dependency", () =>
        {
            var a = new ModuleMetadata("mod-a", "A", "ghost");
            TestRunner.AssertThrows<InvalidOperationException>(() => ModuleGraph.Sort(new[] { a }), "missing dep in Sort");
        });

        TestRunner.Run("MissingDependencies cascades transitive skips cleanly", () =>
        {
            var a = new ModuleMetadata("mod-a", "A", "mod-b");
            var b = new ModuleMetadata("mod-b", "B", "mod-c");
            var healthy = new ModuleMetadata("healthy", "Healthy", "preloaded");
            var diamond = new ModuleMetadata("diamond", "Diamond", "healthy", "mod-b");

            string[] missing = ModuleGraph.MissingDependencies(new[] { a, b, healthy, diamond }, new[] { "preloaded" });
            TestRunner.AssertEqual("mod-b", missing[0], "mod-a skipped due to mod-b");
            TestRunner.AssertEqual("mod-c", missing[1], "mod-b skipped due to missing mod-c");
            TestRunner.Assert(missing[2] == null, "healthy stays loadable");
            TestRunner.AssertEqual("mod-b", missing[3], "diamond skipped due to cascaded mod-b");
        });

        TestRunner.Run("ModuleId.IsValid and ModuleMetadata validation edge cases", () =>
        {
            TestRunner.Assert(ModuleId.IsValid("a"), "single char valid");
            TestRunner.Assert(ModuleId.IsValid("wing-command-2"), "alnum and single hyphens valid");
            TestRunner.Assert(ModuleId.IsValid(new string('a', 48)), "48 chars valid");

            TestRunner.Assert(!ModuleId.IsValid(null), "null invalid");
            TestRunner.Assert(!ModuleId.IsValid(""), "empty invalid");
            TestRunner.Assert(!ModuleId.IsValid(new string('a', 49)), "49 chars invalid");
            TestRunner.Assert(!ModuleId.IsValid("-abc"), "leading hyphen invalid");
            TestRunner.Assert(!ModuleId.IsValid("abc-"), "trailing hyphen invalid");
            TestRunner.Assert(!ModuleId.IsValid("a--b"), "double hyphen invalid");
            TestRunner.Assert(!ModuleId.IsValid("ModA"), "uppercase invalid");
            TestRunner.Assert(!ModuleId.IsValid("mod_a"), "underscore invalid");
            TestRunner.Assert(!ModuleId.IsValid("mod a"), "space invalid");
            TestRunner.Assert(!ModuleId.IsValid("mod.a"), "dot invalid");

            TestRunner.AssertThrows<ArgumentException>(() => new ModuleMetadata("BadId", "Display"), "invalid id ctor");
            TestRunner.AssertThrows<ArgumentException>(() => new ModuleMetadata("good-id", "   "), "blank displayName ctor");
            TestRunner.AssertThrows<ArgumentException>(() => new ModuleMetadata("good-id", "Good", "Bad_Dep"), "invalid dep ctor");
        });

        TestRunner.Run("MissionProfile vanilla+ default keeps its module set, not theater or fire-and-destruction; gamemodes keep their own", () =>
        {
            string[] off = MissionProfile.Parse(MissionProfile.VanillaPlusOff);
            TestRunner.AssertEqual(MissionProfile.BattlefieldModules.Length - MissionProfile.VanillaPlus.Length, off.Length, "every other battlefield module is off");
            TestRunner.AssertEqual("fire-and-destruction,theater", MissionProfile.VanillaPlusOff, "exact vanilla+ off list");
            foreach (string id in new[] { "command", "support", "world", "multiplayer", "wing", "aircraft", "mission" })
                TestRunner.Assert(!off.Contains(id), id + " stays on");
            TestRunner.Assert(off.Contains("theater") && off.Contains("fire-and-destruction"), "theater and fire-and-destruction are off");

            var merged = MissionProfile.WithBattlefieldOf(new[] { "radio", "theater" }, new[] { "world", "cockpit" });
            TestRunner.AssertEqual("radio,world", MissionProfile.Format(merged), "battlefield ids from the second list, the rest from the first");
            TestRunner.AssertEqual("radio", MissionProfile.Format(MissionProfile.WithBattlefieldOf(new[] { "radio", "theater" }, null)),
                "a gamemode takes only the cockpit side of the default");
        });

        TestRunner.Run("MissionProfile.IsCore scope, LegacyParentById cascade & BoscaliMod module-level lifecycle", () =>
        {
            TestRunner.Assert(MissionProfile.IsCore("mission-profile"), "mission-profile is Core");
            TestRunner.Assert(MissionProfile.IsCore("effects"), "effects is Core");
            foreach (string nonCore in new[]
            {
                "aircraft", "cockpit", "command", "mission", "multiplayer", "radio",
                "support", "theater", "wing", "world", "fire-and-destruction", "immersion"
            })
                TestRunner.Assert(!MissionProfile.IsCore(nonCore), nonCore + " is not Core");

            MissionProfile.SetDisabled(new[] { "effects", "theater" });
            TestRunner.Assert(MissionProfile.AllowsModule("effects"), "effects stays allowed even if passed to SetDisabled");
            TestRunner.Assert(!MissionProfile.AllowsModule("theater"), "theater disabled");
            TestRunner.Assert(!MissionProfile.AllowsModule("living-war") && !MissionProfile.AllowsModule("urban-combat") && !MissionProfile.AllowsModule("trenches"),
                "disabling theater cascades to legacy theater sub-ids");
            TestRunner.Assert(MissionProfile.BlocksContent("AB_Paratroopers_x16"), "theater cascade blocks AB_Paratroopers_x16");
            TestRunner.AssertEqual("theater", MissionProfile.DisabledList, "DisabledList strips Core id effects");

            MissionProfile.SetDisabled(new[] { "aircraft" });
            TestRunner.Assert(!MissionProfile.AllowsModule("aircraft") && !MissionProfile.AllowsModule("vanguard") && !MissionProfile.AllowsModule("skylark"),
                "disabling aircraft cascades to legacy aircraft sub-ids");
            TestRunner.Assert(MissionProfile.BlocksContent("VG_Pod"), "aircraft cascade blocks VG_Pod");

            MissionProfile.SetDisabled(null);
            MissionProfile.SetRequiredDisabled(new[] { "combat" });
            TestRunner.Assert(!MissionProfile.AllowsModule("combat"), "RequiredDisabled disables combat");
            TestRunner.Assert(MissionProfile.AllowsModule("theater"), "RequiredDisabled=['combat'] keeps theater enabled");
            MissionProfile.SetRequiredDisabled(null);

            string cfgPath = Path.Combine(Path.GetTempPath(), "boscali_mod_" + Guid.NewGuid().ToString("N") + ".cfg");
            BoscaliMod mod = null;
            try
            {
                var config = new ConfigFile(cfgPath, true);
                var settings = new SettingsRegistry(config);
                var log = new ManualLogSource("ModTest");

                var wingMod = new MockFeatureModule("wing", "Wing");
                var supportMod = new MockFeatureModule("support", "Support");
                var radioMod = new MockFeatureModule("radio", "Radio");
                var effectsMod = new MockFeatureModule("effects", "Effects");

                UnityEngine.Application.isBatchMode = false;
                mod = BoscaliMod.Start(log, settings, _ => new FeatureModule[] { wingMod, supportMod, radioMod, effectsMod });

                string[] offeredIds = MissionPrompt.LastCreated.Offered.Select(m => m.Id).ToArray();
                TestRunner.Assert(!offeredIds.Contains("effects"), "IsCore('effects') excluded from MissionPrompt.Offered");
                TestRunner.Assert(offeredIds.Contains("wing") && offeredIds.Contains("support") && offeredIds.Contains("radio"),
                    "top-level non-core modules offered");

                TestRunner.AssertEqual(1, wingMod.InstallCount, "wing initially installed");
                TestRunner.AssertEqual(1, supportMod.InstallCount, "support initially installed");
                TestRunner.AssertEqual(1, radioMod.InstallCount, "radio initially installed");
                TestRunner.AssertEqual(1, effectsMod.InstallCount, "effects initially installed");

                SettingsMfdPanel settingsPanel = SettingsMfdPanel.LastCreated;
                MiscMfdPanel miscPanel = MiscMfdPanel.LastCreated;
                settingsPanel.Screen = new MfdScreenStub { isActive = true };
                int baseSettingsReset = settingsPanel.ResetCount;
                int baseMiscReset = miscPanel.ResetCount;

                MissionProfile.SetDisabled(new[] { "wing" });
                TestRunner.AssertEqual(1, wingMod.RollbackCount, "disabling 'wing' rolls back WingModule");
                TestRunner.AssertEqual(0, supportMod.RollbackCount, "independent SupportModule stays loaded when wing is off");
                TestRunner.AssertEqual(0, radioMod.RollbackCount, "unrelated RadioModule stays loaded");
                TestRunner.AssertEqual(baseSettingsReset + 1, settingsPanel.ResetCount, "SettingsMfdPanel resets on profile change");
                TestRunner.AssertEqual(baseMiscReset + 1, miscPanel.ResetCount, "MiscMfdPanel resets on profile change");
                TestRunner.Assert(!settingsPanel.Screen.isActive, "active MfdScreen closed on panel reset");

                MissionProfile.SetDisabled(new[] { "wing", "effects" });
                TestRunner.AssertEqual(0, effectsMod.RollbackCount, "IsCore('effects') never rolls back");

                MissionProfile.SetDisabled(null);
                TestRunner.AssertEqual(2, wingMod.InstallCount, "WingModule reloads when re-enabled");
                TestRunner.AssertEqual(1, supportMod.InstallCount, "SupportModule never needed reload");
            }
            finally
            {
                mod?.Dispose();
                MissionProfile.SetRequiredDisabled(null);
                MissionProfile.SetDisabled(null);
                if (File.Exists(cfgPath)) File.Delete(cfgPath);
            }
        });

        TestRunner.Run("MissionProfile.ApplyRemoteBattlefieldOverrides & ClearRemoteBattlefieldOverrides preserve local prefs and Core modules", () =>
        {
            int changedEvents = 0;
            void OnChanged() => changedEvents++;

            MissionProfile.ClearRemoteBattlefieldOverrides();
            MissionProfile.SetRequiredDisabled(null);
            MissionProfile.SetDisabled(null);
            MissionProfile.Changed += OnChanged;
            try
            {
                TestRunner.Assert(!MissionProfile.HasRemoteBattlefieldOverrides, "starts without remote overrides");
                foreach (string bf in new[] { "world", "theater", "wing", "support", "aircraft", "mission", "fire-and-destruction" })
                    TestRunner.Assert(MissionProfile.IsBattlefield(bf), bf + " is a battlefield module");
                foreach (string local in new[] { "radio", "cockpit", "command", "multiplayer", "immersion", "effects" })
                    TestRunner.Assert(!MissionProfile.IsBattlefield(local), local + " is not a battlefield module");

                MissionProfile.SetDisabled(new[] { "world", "radio" });
                TestRunner.AssertEqual(1, changedEvents, "SetDisabled fires Changed once");
                TestRunner.Assert(!MissionProfile.AllowsModule("world"), "local world disabled");
                TestRunner.Assert(!MissionProfile.AllowsModule("radio"), "local radio disabled");
                TestRunner.Assert(MissionProfile.AllowsModule("wing"), "local wing enabled");
                TestRunner.Assert(MissionProfile.AllowsModule("command"), "local command enabled");
                TestRunner.AssertEqual("world", MissionProfile.DisabledBattlefieldList, "local DisabledBattlefieldList");

                MissionProfile.ApplyRemoteBattlefieldOverrides(new[] { "wing", "aircraft", "effects", "cockpit", "unknown-mod" });
                TestRunner.Assert(MissionProfile.HasRemoteBattlefieldOverrides, "remote overrides active");
                TestRunner.AssertEqual(2, changedEvents, "ApplyRemoteBattlefieldOverrides fires Changed");

                TestRunner.Assert(!MissionProfile.AllowsModule("wing"), "host disabled wing restricts client");
                TestRunner.Assert(!MissionProfile.AllowsModule("aircraft"), "host disabled aircraft restricts client");
                TestRunner.Assert(MissionProfile.AllowsModule("world"), "host enabled world overrides local disable while remote active");

                TestRunner.Assert(MissionProfile.AllowsModule("effects"), "IsCore effects stays enabled even if included in host list");
                TestRunner.Assert(MissionProfile.AllowsModule("cockpit"), "non-battlefield cockpit ignores host battlefield list");
                TestRunner.Assert(MissionProfile.AllowsModule("command") && MissionProfile.AllowsModule("multiplayer") && MissionProfile.AllowsModule("immersion"),
                    "other non-battlefield modules unaffected by host mask");
                TestRunner.Assert(!MissionProfile.AllowsModule("radio"), "locally disabled non-battlefield radio stays disabled");

                TestRunner.Assert(MissionProfile.IsLocallyDisabled("world"), "local world preference preserved");
                TestRunner.Assert(MissionProfile.IsLocallyDisabled("radio"), "local radio preference preserved");
                TestRunner.Assert(!MissionProfile.IsLocallyDisabled("wing"), "local wing remains locally enabled");
                TestRunner.AssertEqual("radio,world", MissionProfile.DisabledList, "DisabledList still reflects local prefs");

                string[] remoteDisabledBf = MissionProfile.GetDisabledBattlefieldModules();
                TestRunner.AssertEqual(2, remoteDisabledBf.Length, "2 disabled battlefield modules under override");
                TestRunner.AssertEqual("aircraft,wing", MissionProfile.DisabledBattlefieldList, "DisabledBattlefieldList reflects host mask");

                MissionProfile.ApplyRemoteBattlefieldOverrides(new[] { "aircraft", "wing", "wing", "effects" });
                TestRunner.AssertEqual(2, changedEvents, "idempotent ApplyRemoteBattlefieldOverrides does not fire Changed");

                MissionProfile.SetRequiredDisabled(new[] { "theater", "effects" });
                TestRunner.Assert(!MissionProfile.AllowsModule("theater"), "RequiredDisabled disables theater under remote override");
                TestRunner.Assert(MissionProfile.AllowsModule("effects"), "IsCore effects immune to RequiredDisabled");
                TestRunner.AssertEqual("aircraft,theater,wing", MissionProfile.DisabledBattlefieldList, "DisabledBattlefieldList includes required off");
                MissionProfile.SetRequiredDisabled(null);

                int beforeClear = changedEvents;
                MissionProfile.ClearRemoteBattlefieldOverrides();
                TestRunner.Assert(!MissionProfile.HasRemoteBattlefieldOverrides, "remote overrides cleared");
                TestRunner.AssertEqual(beforeClear + 1, changedEvents, "ClearRemoteBattlefieldOverrides fires Changed");
                TestRunner.Assert(MissionProfile.AllowsModule("wing"), "local wing restored after clear");
                TestRunner.Assert(MissionProfile.AllowsModule("aircraft"), "local aircraft restored after clear");
                TestRunner.Assert(!MissionProfile.AllowsModule("world"), "local world disable restored after clear");
                TestRunner.Assert(!MissionProfile.AllowsModule("radio"), "local radio disable still intact after clear");
                TestRunner.Assert(MissionProfile.AllowsModule("effects"), "IsCore effects stays enabled after clear");
                TestRunner.AssertEqual("world", MissionProfile.DisabledBattlefieldList, "DisabledBattlefieldList restored to local");

                MissionProfile.ClearRemoteBattlefieldOverrides();
                TestRunner.AssertEqual(beforeClear + 1, changedEvents, "redundant ClearRemoteBattlefieldOverrides does not fire Changed");

                MissionProfile.SetDisabled(null);
                int baseCount = changedEvents;
                MissionProfile.ApplyRemoteBattlefieldOverrides(null);
                TestRunner.Assert(MissionProfile.HasRemoteBattlefieldOverrides, "empty remote override marks active");
                TestRunner.AssertEqual(baseCount, changedEvents, "no-op empty ApplyRemoteBattlefieldOverrides does not fire Changed");
                MissionProfile.ClearRemoteBattlefieldOverrides();
                TestRunner.Assert(!MissionProfile.HasRemoteBattlefieldOverrides, "empty remote override cleared");
                TestRunner.AssertEqual(baseCount, changedEvents, "no-op ClearRemoteBattlefieldOverrides does not fire Changed");
            }
            finally
            {
                MissionProfile.Changed -= OnChanged;
                MissionProfile.ClearRemoteBattlefieldOverrides();
                MissionProfile.SetRequiredDisabled(null);
                MissionProfile.SetDisabled(null);
            }
        });

        TestRunner.Run("MissionProfile remote overrides drive BoscaliMod reload/rollback & Dispose clears overrides", () =>
        {
            string cfgPath = Path.Combine(Path.GetTempPath(), "boscali_remote_bf_" + Guid.NewGuid().ToString("N") + ".cfg");
            BoscaliMod mod = null;
            try
            {
                var config = new ConfigFile(cfgPath, true);
                var settings = new SettingsRegistry(config);
                settings.Core.MissionDisabledModules.Value = "world";
                var log = new ManualLogSource("RemoteBfTest");

                var wingMod = new MockFeatureModule("wing", "Wing");
                var supportMod = new MockFeatureModule("support", "Support");
                var worldMod = new MockFeatureModule("world", "World");
                var effectsCoreMod = new MockFeatureModule("effects", "Effects");

                UnityEngine.Application.isBatchMode = false;
                mod = BoscaliMod.Start(log, settings, _ => new FeatureModule[] { wingMod, supportMod, worldMod, effectsCoreMod });

                TestRunner.AssertEqual(1, wingMod.InstallCount, "wing initially installed");
                TestRunner.AssertEqual(1, supportMod.InstallCount, "support initially installed");
                TestRunner.AssertEqual(1, effectsCoreMod.InstallCount, "IsCore effects initially installed");
                TestRunner.AssertEqual(0, worldMod.InstallCount, "locally disabled world not installed");

                MissionProfile.ApplyRemoteBattlefieldOverrides(new[] { "wing", "effects" });
                TestRunner.AssertEqual(1, wingMod.RollbackCount, "remote override rolls back wing");
                TestRunner.AssertEqual(0, supportMod.RollbackCount, "independent support stays loaded when wing is off");
                TestRunner.AssertEqual(0, effectsCoreMod.RollbackCount, "IsCore effects never rolled back");
                TestRunner.AssertEqual(1, worldMod.InstallCount, "host-enabled world installs during remote session");
                TestRunner.AssertEqual("world", MissionProfile.DisabledList, "local DisabledList unchanged by remote session");

                MissionProfile.ClearRemoteBattlefieldOverrides();
                TestRunner.AssertEqual(1, worldMod.RollbackCount, "world rolls back to local disabled on clear");
                TestRunner.AssertEqual(2, wingMod.InstallCount, "wing reloads on clear");
                TestRunner.AssertEqual(1, supportMod.InstallCount, "support stayed loaded across override");

                MissionProfile.ApplyRemoteBattlefieldOverrides(new[] { "wing" });
                TestRunner.Assert(MissionProfile.HasRemoteBattlefieldOverrides, "override active prior to Dispose");
                TestRunner.AssertEqual(0, wingMod.ShutdownCount + worldMod.ShutdownCount, "switching a module off for a mission keeps what the game registers once");
                mod.Dispose();
                mod = null;
                TestRunner.AssertEqual(1, supportMod.ShutdownCount, "Dispose releases it");
                TestRunner.Assert(!ModuleContext.ShuttingDown, "the shutdown mark does not outlive Dispose");
                TestRunner.Assert(!MissionProfile.HasRemoteBattlefieldOverrides, "BoscaliMod.Dispose clears remote overrides");
                TestRunner.AssertEqual("", MissionProfile.DisabledList, "BoscaliMod.Dispose clears local DisabledList");
            }
            finally
            {
                mod?.Dispose();
                MissionProfile.ClearRemoteBattlefieldOverrides();
                MissionProfile.SetRequiredDisabled(null);
                MissionProfile.SetDisabled(null);
                if (File.Exists(cfgPath)) File.Delete(cfgPath);
            }
        });

        TestRunner.Run("MissionProfile arcade gamemode preset & SetRequiredDisabled keep mission/gamemodes/scenario alive while disabling other battlefield modules", () =>
        {
            MissionProfile.ClearRemoteBattlefieldOverrides();
            MissionProfile.SetDisabled(null);
            MissionProfile.SetRequiredDisabled(null);
            try
            {
                // A mode's required-disabled list must never unload its own host or rules.
                MissionProfile.SetRequiredDisabled(new[] { "support", "gamemodes", "mission", "scenario" });
                TestRunner.Assert(!MissionProfile.AllowsModule("support"), "required-disabled blocks support");
                TestRunner.Assert(MissionProfile.AllowsModule("mission"), "SetRequiredDisabled protects mission");
                TestRunner.Assert(MissionProfile.AllowsModule("gamemodes"), "SetRequiredDisabled protects gamemodes");
                TestRunner.Assert(MissionProfile.AllowsModule("scenario"), "SetRequiredDisabled protects scenario");
                TestRunner.Assert(!MissionProfile.RequiredOff("gamemodes"), "RequiredOff false for gamemodes");

                // Arcade preset (Fuzzball / Heavyweight) disables all other battlefield modules plus kaiju/spooktober, keeping mission/gamemodes active.
                string[] arcadeOff = MissionProfile.GetArcadePresetDisabled();
                MissionProfile.SetRequiredDisabled(arcadeOff);
                TestRunner.Assert(MissionProfile.AllowsModule("mission"), "arcade preset keeps mission module loaded");
                TestRunner.Assert(MissionProfile.AllowsModule("gamemodes"), "arcade preset keeps gamemodes enabled");
                foreach (string offId in new[] { "aircraft", "fire-and-destruction", "support", "theater", "wing", "world", "kaiju", "spooktober" })
                    TestRunner.Assert(!MissionProfile.AllowsModule(offId), "arcade preset disables " + offId);
                string[] syncedBf = MissionProfile.GetDisabledBattlefieldModules();
                TestRunner.Assert(!syncedBf.Contains("mission"), "host battlefield mask keeps mission enabled for clients during arcade gamemodes");
                TestRunner.AssertEqual(6, syncedBf.Length, "all 6 other battlefield modules disabled in host mask");

                // World builds the mod's own maps, so a mission on one keeps it whatever the mode or the player switched off.
                int changes = 0;
                Action count = () => changes++;
                MissionProfile.Changed += count;
                try
                {
                    MissionProfile.HoldMaps(true);
                    TestRunner.Assert(MissionProfile.AllowsModule("world"), "own map keeps World in an arcade mode");
                    TestRunner.Assert(!MissionProfile.AllowsModule("weather") && !MissionProfile.AllowsModule("sea"), "weather and sea stay off");
                    TestRunner.AssertEqual(6, MissionProfile.GetDisabledBattlefieldModules().Length, "host mask unchanged by the hold");
                    MissionProfile.HoldMaps(false);
                    TestRunner.Assert(!MissionProfile.AllowsModule("world"), "World is off again on a stock map");
                    TestRunner.AssertEqual(2, changes, "modules reload when the hold starts and ends");
                }
                finally { MissionProfile.Changed -= count; MissionProfile.HoldMaps(false); }

                // Player-level SetDisabled still honors disabling mission explicitly.
                MissionProfile.SetRequiredDisabled(null);
                MissionProfile.SetDisabled(new[] { "mission" });
                TestRunner.Assert(!MissionProfile.AllowsModule("mission"), "player SetDisabled can still disable mission");
                TestRunner.Assert(!MissionProfile.AllowsModule("gamemodes"), "player disabling mission cascades to gamemodes");
            }
            finally
            {
                MissionProfile.SetRequiredDisabled(null);
                MissionProfile.SetDisabled(null);
            }
        });

        TestRunner.EndSuite();
    }
}
