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
        private readonly ModuleMetadata[] subSystems;
        public int InstallCount { get; private set; }
        public int RollbackCount { get; private set; }

        public MockFeatureModule(string id, string displayName, string[] dependencies = null, ModuleMetadata[] subSystems = null)
        {
            this.id = id;
            this.displayName = displayName;
            this.dependencies = dependencies ?? Array.Empty<string>();
            this.subSystems = subSystems ?? Array.Empty<ModuleMetadata>();
        }

        public override string Id => id;
        public override string DisplayName => displayName;
        public override string[] Dependencies => dependencies;
        public override ModuleMetadata[] SubSystems => subSystems;

        public override void Install(ModuleContext ctx)
        {
            InstallCount++;
            ctx.OnTeardown(() => RollbackCount++);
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

        TestRunner.Run("MissionProfile vanilla+ default keeps its battlefield set, not the living war; gamemodes keep their own", () =>
        {
            string[] off = MissionProfile.Parse(MissionProfile.VanillaPlusOff);
            TestRunner.AssertEqual(MissionProfile.BattlefieldModules.Length - MissionProfile.VanillaPlus.Length, off.Length, "every other battlefield system is off");
            foreach (string id in new[] { "strategic-command", "support", "weather", "sea", "player-spawn-priority", "squad", "vanguard", "skylark" })
                TestRunner.Assert(!off.Contains(id), id + " stays on");
            TestRunner.Assert(off.Contains("living-war") && off.Contains("trenches") && off.Contains("combat"), "the living war and the rest are off");

            var merged = MissionProfile.WithBattlefieldOf(new[] { "radio", "trenches" }, new[] { "weather", "autopilot" });
            TestRunner.AssertEqual("radio,weather", MissionProfile.Format(merged), "battlefield ids from the second list, the rest from the first");
            TestRunner.AssertEqual("radio", MissionProfile.Format(MissionProfile.WithBattlefieldOf(new[] { "radio", "trenches" }, null)),
                "a gamemode takes only the cockpit side of the default");
        });

        TestRunner.Run("MissionProfile.IsCore(\"maps\") & BoscaliMod multi-subsystem SubSystems lifecycle", () =>
        {
            TestRunner.Assert(MissionProfile.IsCore("maps"), "maps is Core in MissionProfile");
            TestRunner.Assert(!MissionProfile.IsCore("nation"), "nation is not Core (honors .scenario)");
            MissionProfile.SetDisabled(new[] { "maps", "nation" });
            TestRunner.Assert(MissionProfile.AllowsModule("maps"), "maps stays allowed even if passed to SetDisabled");
            TestRunner.Assert(!MissionProfile.AllowsModule("nation"), "nation can still be disabled by SetDisabled");
            TestRunner.AssertEqual("nation", MissionProfile.DisabledList, "DisabledList strips Core id maps");
            MissionProfile.SetDisabled(null);

            string cfgPath = Path.Combine(Path.GetTempPath(), "boscali_mod_" + Guid.NewGuid().ToString("N") + ".cfg");
            BoscaliMod mod = null;
            try
            {
                var config = new ConfigFile(cfgPath, true);
                var settings = new SettingsRegistry(config);
                var log = new ManualLogSource("ModTest");

                var wingSub = new ModuleMetadata("wing", "Wing Command");
                var squadSub = new ModuleMetadata("squad", "Squadron");
                var progSub = new ModuleMetadata("progression", "Progression", "squad");
                var wingMod = new MockFeatureModule("wing", "Wing", subSystems: new[] { wingSub, squadSub, progSub });

                var supportMod = new MockFeatureModule("support", "Support", dependencies: new[] { "wing" });
                var radioMod = new MockFeatureModule("radio", "Radio", subSystems: new[]
                {
                    new ModuleMetadata("radio", "Radio"),
                    new ModuleMetadata("chatter", "Chatter")
                });
                var worldMod = new MockFeatureModule("world", "World", subSystems: new[]
                {
                    new ModuleMetadata("maps", "Maps"),
                    new ModuleMetadata("weather", "Weather")
                });

                UnityEngine.Application.isBatchMode = false;
                mod = BoscaliMod.Start(log, settings, _ => new FeatureModule[] { wingMod, supportMod, radioMod, worldMod });

                string[] offeredIds = MissionPrompt.LastCreated.Offered.Select(m => m.Id).ToArray();
                TestRunner.Assert(!offeredIds.Contains("maps"), "IsCore('maps') excluded from MissionPrompt.Offered");
                TestRunner.Assert(offeredIds.Contains("wing") && offeredIds.Contains("squad") && offeredIds.Contains("progression"),
                    "all Wing subsystems offered");
                TestRunner.Assert(offeredIds.Contains("radio") && offeredIds.Contains("chatter") && offeredIds.Contains("weather") && offeredIds.Contains("support"),
                    "non-core subsystems and modules offered");

                TestRunner.AssertEqual(1, wingMod.InstallCount, "wing initially installed");
                TestRunner.AssertEqual(1, supportMod.InstallCount, "support initially installed");
                TestRunner.AssertEqual(1, radioMod.InstallCount, "radio initially installed");
                TestRunner.AssertEqual(1, worldMod.InstallCount, "world initially installed");

                SettingsMfdPanel settingsPanel = SettingsMfdPanel.LastCreated;
                MiscMfdPanel miscPanel = MiscMfdPanel.LastCreated;
                settingsPanel.Screen = new MfdScreenStub { isActive = true };
                int baseSettingsReset = settingsPanel.ResetCount;
                int baseMiscReset = miscPanel.ResetCount;

                MissionProfile.SetDisabled(new[] { "wing" });
                TestRunner.AssertEqual(0, wingMod.RollbackCount, "disabling 'wing' alone must NOT rollback multi-subsystem WingModule");
                TestRunner.AssertEqual(0, supportMod.RollbackCount, "disabling 'wing' alone must NOT rollback dependent SupportModule");
                TestRunner.Assert(!MissionProfile.AllowsModule("wing") && MissionProfile.AllowsModule("squad") && MissionProfile.AllowsModule("progression"),
                    "MissionProfile reflects fine-grained subsystem flags");
                TestRunner.AssertEqual(baseSettingsReset + 1, settingsPanel.ResetCount, "SettingsMfdPanel resets on profile change even with 0 additions");
                TestRunner.AssertEqual(baseMiscReset + 1, miscPanel.ResetCount, "MiscMfdPanel resets on profile change");
                TestRunner.Assert(!settingsPanel.Screen.isActive, "active MfdScreen closed on panel reset");

                MissionProfile.SetDisabled(new[] { "wing", "squad", "progression" });
                TestRunner.AssertEqual(1, wingMod.RollbackCount, "disabling all Wing subsystems rolls back WingModule");
                TestRunner.AssertEqual(1, supportMod.RollbackCount, "dependent SupportModule cascades rollback");
                TestRunner.AssertEqual(0, radioMod.RollbackCount, "unrelated RadioModule stays loaded");

                MissionProfile.SetDisabled(new[] { "wing", "squad", "progression", "weather" });
                TestRunner.AssertEqual(0, worldMod.RollbackCount, "WorldModule stays loaded via IsCore('maps') subsystem");

                MissionProfile.SetDisabled(new[] { "wing", "progression" });
                TestRunner.AssertEqual(2, wingMod.InstallCount, "WingModule reloads when 'squad' re-enabled");
                TestRunner.AssertEqual(2, supportMod.InstallCount, "SupportModule reloads when WingModule returns");
            }
            finally
            {
                mod?.Dispose();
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
                TestRunner.Assert(MissionProfile.IsBattlefield("weather"), "weather is a battlefield module");
                TestRunner.Assert(MissionProfile.IsBattlefield("squad"), "squad is a battlefield module");
                TestRunner.Assert(MissionProfile.IsBattlefield("kaiju") && MissionProfile.IsBattlefield("skylark"),
                    "kaiju and skylark follow the host's mask: clients must see the host's bosses and aircraft");
                TestRunner.Assert(!MissionProfile.IsBattlefield("maps"), "Core maps is not a battlefield module");
                TestRunner.Assert(!MissionProfile.IsBattlefield("nation"), "nation is not a battlefield module");

                MissionProfile.SetDisabled(new[] { "weather", "nation" });
                TestRunner.AssertEqual(1, changedEvents, "SetDisabled fires Changed once");
                TestRunner.Assert(!MissionProfile.AllowsModule("weather"), "local weather disabled");
                TestRunner.Assert(!MissionProfile.AllowsModule("nation"), "local nation disabled");
                TestRunner.Assert(MissionProfile.AllowsModule("squad"), "local squad enabled");
                TestRunner.Assert(MissionProfile.AllowsModule("wing"), "local wing enabled");
                TestRunner.AssertEqual("weather", MissionProfile.DisabledBattlefieldList, "local DisabledBattlefieldList");

                MissionProfile.ApplyRemoteBattlefieldOverrides(new[] { "squad", "vanguard", "maps", "wing", "unknown-mod" });
                TestRunner.Assert(MissionProfile.HasRemoteBattlefieldOverrides, "remote overrides active");
                TestRunner.AssertEqual(2, changedEvents, "ApplyRemoteBattlefieldOverrides fires Changed");

                TestRunner.Assert(!MissionProfile.AllowsModule("squad"), "host disabled squad restricts client");
                TestRunner.Assert(!MissionProfile.AllowsModule("vanguard"), "host disabled vanguard restricts client");
                TestRunner.Assert(MissionProfile.AllowsModule("weather"), "host enabled weather overrides local disable while remote active");

                TestRunner.Assert(MissionProfile.AllowsModule("maps"), "IsCore maps stays enabled even if included in host list");
                TestRunner.Assert(MissionProfile.AllowsModule("wing"), "non-battlefield wing ignores host battlefield list");
                TestRunner.Assert(!MissionProfile.AllowsModule("nation"), "locally disabled non-battlefield nation stays disabled");

                TestRunner.Assert(MissionProfile.IsLocallyDisabled("weather"), "local weather preference preserved");
                TestRunner.Assert(MissionProfile.IsLocallyDisabled("nation"), "local nation preference preserved");
                TestRunner.Assert(!MissionProfile.IsLocallyDisabled("squad"), "local squad remains locally enabled");
                TestRunner.AssertEqual("nation,weather", MissionProfile.DisabledList, "DisabledList still reflects local prefs");

                string[] remoteDisabledBf = MissionProfile.GetDisabledBattlefieldModules();
                TestRunner.AssertEqual(2, remoteDisabledBf.Length, "2 disabled battlefield modules under override");
                TestRunner.AssertEqual("squad,vanguard", MissionProfile.DisabledBattlefieldList, "DisabledBattlefieldList reflects host mask");

                MissionProfile.ApplyRemoteBattlefieldOverrides(new[] { "vanguard", "squad", "squad", "maps" });
                TestRunner.AssertEqual(2, changedEvents, "idempotent ApplyRemoteBattlefieldOverrides does not fire Changed");

                MissionProfile.SetRequiredDisabled(new[] { "trenches", "maps" });
                TestRunner.Assert(!MissionProfile.AllowsModule("trenches"), "RequiredDisabled disables trenches under remote override");
                TestRunner.Assert(MissionProfile.AllowsModule("maps"), "IsCore maps immune to RequiredDisabled");
                TestRunner.AssertEqual("squad,trenches,vanguard", MissionProfile.DisabledBattlefieldList, "DisabledBattlefieldList includes required off");
                MissionProfile.SetRequiredDisabled(null);

                int beforeClear = changedEvents;
                MissionProfile.ClearRemoteBattlefieldOverrides();
                TestRunner.Assert(!MissionProfile.HasRemoteBattlefieldOverrides, "remote overrides cleared");
                TestRunner.AssertEqual(beforeClear + 1, changedEvents, "ClearRemoteBattlefieldOverrides fires Changed");
                TestRunner.Assert(MissionProfile.AllowsModule("squad"), "local squad restored after clear");
                TestRunner.Assert(MissionProfile.AllowsModule("vanguard"), "local vanguard restored after clear");
                TestRunner.Assert(!MissionProfile.AllowsModule("weather"), "local weather disable restored after clear");
                TestRunner.Assert(!MissionProfile.AllowsModule("nation"), "local nation disable still intact after clear");
                TestRunner.Assert(MissionProfile.AllowsModule("maps"), "IsCore maps stays enabled after clear");
                TestRunner.AssertEqual("weather", MissionProfile.DisabledBattlefieldList, "DisabledBattlefieldList restored to local");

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
                settings.Core.MissionDisabledModules.Value = "weather";
                var log = new ManualLogSource("RemoteBfTest");

                var squadMod = new MockFeatureModule("squad", "Squadron");
                var supportMod = new MockFeatureModule("support", "Support", dependencies: new[] { "squad" });
                var weatherMod = new MockFeatureModule("weather", "Weather");
                var effectsCoreMod = new MockFeatureModule("effects", "Effects");

                UnityEngine.Application.isBatchMode = false;
                mod = BoscaliMod.Start(log, settings, _ => new FeatureModule[] { squadMod, supportMod, weatherMod, effectsCoreMod });

                TestRunner.AssertEqual(1, squadMod.InstallCount, "squad initially installed");
                TestRunner.AssertEqual(1, supportMod.InstallCount, "support initially installed");
                TestRunner.AssertEqual(1, effectsCoreMod.InstallCount, "IsCore effects initially installed");
                TestRunner.AssertEqual(0, weatherMod.InstallCount, "locally disabled weather not installed");

                MissionProfile.ApplyRemoteBattlefieldOverrides(new[] { "squad", "effects" });
                TestRunner.AssertEqual(1, squadMod.RollbackCount, "remote override rolls back squad");
                TestRunner.AssertEqual(1, supportMod.RollbackCount, "dependent support cascades rollback");
                TestRunner.AssertEqual(0, effectsCoreMod.RollbackCount, "IsCore effects never rolled back");
                TestRunner.AssertEqual(1, weatherMod.InstallCount, "host-enabled weather installs during remote session");
                TestRunner.AssertEqual("weather", MissionProfile.DisabledList, "local DisabledList unchanged by remote session");

                MissionProfile.ClearRemoteBattlefieldOverrides();
                TestRunner.AssertEqual(1, weatherMod.RollbackCount, "weather rolls back to local disabled on clear");
                TestRunner.AssertEqual(2, squadMod.InstallCount, "squad reloads on clear");
                TestRunner.AssertEqual(2, supportMod.InstallCount, "support reloads on clear");

                MissionProfile.ApplyRemoteBattlefieldOverrides(new[] { "squad" });
                TestRunner.Assert(MissionProfile.HasRemoteBattlefieldOverrides, "override active prior to Dispose");
                mod.Dispose();
                mod = null;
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

        TestRunner.EndSuite();
    }
}
