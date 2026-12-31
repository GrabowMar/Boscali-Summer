using System;
using System.IO;
using System.Linq;
using BepInEx.Configuration;
using BepInEx.Logging;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Core.Net;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Core.Settings;
using UnityEngine;

namespace BoscaliSummer.Tests.Suites;

internal static class SettingsTests
{
    private enum TestChoiceMode { Alpha, Beta, Gamma }

    private sealed class TestSceneService : MonoBehaviour, ISceneService
    {
        public int ResetCalls { get; private set; }
        public void ResetForScene() => ResetCalls++;
    }

    private sealed class DummyService { public int Value = 42; }

    private static string TempConfigPath() =>
        Path.Combine(Path.GetTempPath(), "boscali_tests_" + Guid.NewGuid().ToString("N") + ".cfg");

    private static void CleanupConfig(string path)
    {
        if (File.Exists(path)) File.Delete(path);
        string bak = path + ".factory-reset.bak";
        if (File.Exists(bak)) File.Delete(bak);
    }

    public static void Run()
    {
        TestRunner.BeginSuite("2. SettingsRegistry, SettingsSection & SettingsMaintenance");

        TestRunner.Run("The HX42 and FS83 config sections are titled HX-42 and FS-83", () =>
        {
            TestRunner.AssertEqual("HX-42", BoscaliSummer.Core.Ui.MfdStrings.SectionCaption("HX42"), "caption");
            TestRunner.AssertEqual("FS-83", BoscaliSummer.Core.Ui.MfdStrings.SectionCaption("FS83"), "caption");
        });

        TestRunner.Run("SettingsSection binds Entry, Toggle, Switch, Client*, Host* and TryGet<T>", () =>
        {
            string path = TempConfigPath();
            try
            {
                var config = new ConfigFile(path, true);
                var clientBoard = new ClientSettingsBoard();
                var hostBoard = new HostSettingsBoard();
                var registry = new SettingsRegistry(config);
                int baseSwitches = registry.SwitchEntries.Count; // the registry's own (Intel.Enabled)
                int baselineHost = registry.HostEntries.Count;
                TestRunner.Assert(baselineHost >= 2, "baseline diagnostic host entries present");

                SettingsSection sec = registry.Section("TestFeature");
                ConfigEntry<int> intEntry = sec.Entry("MaxItems", 5, "max items", new AcceptableValueRange<int>(1, 10));
                ConfigEntry<bool> toggleEntry = sec.Toggle("PlainToggle", true, "plain toggle");
                ConfigEntry<bool> switchEntry = sec.Switch("Enabled", true, "feature switch");

                bool callbackFired = false;
                ConfigEntry<bool> clientToggle = sec.ClientToggle(
                    "ClientOpt", false, "client opt", "CLIENT OPT", "help",
                    out ClientSettingToggle toggleRow, SettingsTab.Visuals,
                    onChanged: v => callbackFired = v);
                ConfigEntry<float> clientLevel = sec.ClientLevel(
                    "ClientSlider", 0.5f, "slider", 0f, 1f, 0.1f, "SLIDER", "help");
                ConfigEntry<TestChoiceMode> clientChoice = sec.ClientChoice(
                    "ClientEnum", TestChoiceMode.Alpha, "choice", "CHOICE", "help",
                    new[] { "ALPHA", "BETA", "GAMMA" });

                bool gateBlocked = false;
                ConfigEntry<bool> hostToggle = sec.HostToggle(
                    1, "HostFlag", false, "host flag", "HOST FLAG", "help",
                    unavailable: () => gateBlocked ? "LOCKED" : null);
                ConfigEntry<float> hostFloat = sec.HostNumber(
                    2, "HostFloat", 2.0f, 1.0f, 5.0f, 0.5f, "host float", "HOST FLOAT", "help");
                ConfigEntry<int> hostInt = sec.HostNumber(
                    3, "HostInt", 10, 0, 20, 5, "host int", "HOST INT", "help");

                TestRunner.Assert(registry.TryGet("TestFeature", "MaxItems", out ConfigEntry<int> gotInt), "TryGet<int> hits");
                TestRunner.Assert(ReferenceEquals(intEntry, gotInt), "TryGet returns same ConfigEntry<int>");
                TestRunner.Assert(!registry.TryGet("TestFeature", "MaxItems", out ConfigEntry<bool> _), "TryGet wrong type fails");
                TestRunner.Assert(!registry.TryGet("TestFeature", "MissingKey", out ConfigEntry<int> _), "TryGet missing fails");
                TestRunner.AssertEqual("TestFeature/PlainToggle", SettingsRegistry.Key(toggleEntry), "SettingsRegistry.Key format");

                TestRunner.AssertEqual(baseSwitches + 1, registry.SwitchEntries.Count, "1 switch registered");
                TestRunner.Assert(ReferenceEquals(switchEntry, registry.SwitchEntries[baseSwitches]), "switch entry matches");
                TestRunner.AssertEqual(baselineHost + 3, registry.HostEntries.Count, "3 host entries added");

                TestRunner.AssertEqual(3, clientBoard.Rows.Count, "3 client rows on board");
                toggleRow.Set(true);
                TestRunner.Assert(clientToggle.Value && callbackFired, "ClientToggle.Set updates entry & fires callback");

                var levelRow = (ClientSettingLevel)clientBoard.Rows[1];
                TestRunner.AssertNear(0.5f, levelRow.Level01, 1e-4f, "ClientLevel Level01");
                TestRunner.AssertEqual("50%", levelRow.Text, "ClientLevel default % text");
                levelRow.Nudge(1);
                TestRunner.AssertNear(0.6f, clientLevel.Value, 1e-4f, "ClientLevel Nudge +1");
                levelRow.SetNormalized(0.24f);
                TestRunner.AssertNear(0.2f, clientLevel.Value, 1e-4f, "ClientLevel SetNormalized snaps to nearest step");
                levelRow.SetNormalized(1.5f);
                TestRunner.AssertNear(1.0f, clientLevel.Value, 1e-4f, "ClientLevel SetNormalized clamps high");
                levelRow.SetNormalized(float.NaN);
                TestRunner.AssertNear(1.0f, clientLevel.Value, 1e-4f, "ClientLevel SetNormalized ignores NaN");

                var choiceRow = (ClientSettingChoice)clientBoard.Rows[2];
                TestRunner.AssertEqual(0, choiceRow.Index, "ClientChoice initial index");
                choiceRow.Select(2);
                TestRunner.AssertEqual(TestChoiceMode.Gamma, clientChoice.Value, "ClientChoice Select(2)");

                sec.ClientToggle("PresetHeavy", true, "heavy", "HEAVY", "help", out ClientSettingToggle heavyRow, presets: ClientPreset.Heavy);
                clientBoard.ApplyPreset(2);
                TestRunner.Assert(!heavyRow.Value, "FAST preset disables Heavy toggle");
                TestRunner.Assert(clientBoard.MatchesPreset(2), "board matches FAST preset");
                clientBoard.ApplyPreset(0);
                TestRunner.Assert(heavyRow.Value && clientBoard.MatchesPreset(0), "QUALITY preset enables Heavy toggle");

                TestRunner.AssertEqual(1, hostBoard.Tables.Count, "1 host table on board");
                HostSettingsTable table = hostBoard.Tables[0];
                table.Refresh();
                TestRunner.AssertEqual("OFF", table.Rows[0].ValueText, "host toggle OFF");
                table.Toggle(1);
                TestRunner.Assert(hostToggle.Value, "host toggle flipped to true");

                table.Step(2, 1);
                TestRunner.AssertNear(2.5f, hostFloat.Value, 1e-4f, "host float step +1");
                table.Step(3, -1);
                TestRunner.AssertEqual(5, hostInt.Value, "host int step -1");
                table.SetNormalized(2, 0.5f);
                TestRunner.AssertNear(3.0f, hostFloat.Value, 1e-4f, "host float SetNormalized 0.5 -> 3.0");
                table.SetNormalized(3, 0.74f);
                TestRunner.AssertEqual(15, hostInt.Value, "host int SetNormalized snaps to step 5 -> 15");

                gateBlocked = true;
                table.Refresh();
                TestRunner.Assert(!table.Rows[0].Interactive && table.Rows[0].Reason == "LOCKED", "host row respects unavailable gate");
                table.Toggle(1);
                TestRunner.Assert(hostToggle.Value, "locked host row ignores Toggle");
            }
            finally
            {
                CleanupConfig(path);
            }
        });

        TestRunner.Run("ModuleContext Settings tracking & Rollback unregisters all entries/boards/services", () =>
        {
            string path = TempConfigPath();
            try
            {
                var config = new ConfigFile(path, true);
                var clientBoard = new ClientSettingsBoard();
                var hostBoard = new HostSettingsBoard();
                var registry = new SettingsRegistry(config);
                int baseSwitches = registry.SwitchEntries.Count;
                var services = new ServiceRegistry();
                var root = new GameObject("RuntimeRoot");
                var lifecycle = root.AddComponent<SceneLifecycle>();
                var net = root.AddComponent<NetHub>();
                var log = new ManualLogSource("TestMod");
                int baseHostCount = registry.HostEntries.Count;

                var ctx = new ModuleContext("alpha-mod", root, lifecycle, log, registry, services, hostBoard, clientBoard, net);
                SettingsSection sec = ctx.Settings();

                ConfigEntry<bool> sw = sec.Switch("Enabled", true, "switch");
                ConfigEntry<bool> ht = sec.HostToggle(10, "HostFlag", false, "host", "HOST", "help");
                ConfigEntry<int> hn = sec.HostNumber(11, "HostNum", 3, 1, 5, 1, "num", "NUM", "help");
                sec.ClientToggle("ClientOpt", true, "copt", "COPT", "help");
                sec.Key("Hotkey", KeyCode.F8, "hotkey", "HOTKEY", "help");

                ctx.AddService(new DummyService());
                var sceneSvc = ctx.AddSceneService<TestSceneService>(10);
                bool teardownRan = false;
                ctx.OnTeardown(() => teardownRan = true);

                TestRunner.AssertEqual(baseSwitches + 1, registry.SwitchEntries.Count, "switch registered via ModuleContext");
                TestRunner.AssertEqual(baseHostCount + 2, registry.HostEntries.Count, "host entries registered via ModuleContext");
                TestRunner.AssertEqual(1, hostBoard.Tables.Count, "host table registered");
                TestRunner.AssertEqual(1, clientBoard.Rows.Count, "client row registered");
                TestRunner.AssertEqual(1, clientBoard.Keys.Count, "client key registered");
                TestRunner.Assert(services.TryGet<DummyService>(out _), "service registered");

                ctx.Rollback();

                TestRunner.Assert(teardownRan, "teardown action ran on Rollback");
                TestRunner.AssertEqual(baseSwitches, registry.SwitchEntries.Count, "switch unregistered on Rollback");
                TestRunner.AssertEqual(baseHostCount, registry.HostEntries.Count, "host entries restored to baseline on Rollback");
                TestRunner.Assert(!registry.HostEntries.Contains<ConfigEntryBase>(ht) && !registry.HostEntries.Contains<ConfigEntryBase>(hn), "module host entries removed");
                TestRunner.Assert(!registry.SwitchEntries.Contains<ConfigEntryBase>(sw), "module switch entry removed");
                TestRunner.AssertEqual(0, hostBoard.Tables.Count, "host table removed on Rollback");
                TestRunner.AssertEqual(0, clientBoard.Rows.Count, "client row removed on Rollback");
                TestRunner.AssertEqual(0, clientBoard.Keys.Count, "client key removed on Rollback");
                TestRunner.Assert(!services.TryGet<DummyService>(out _), "service removed on Rollback");
                TestRunner.Assert(sceneSvc.Destroyed, "installed MonoBehaviour destroyed on Rollback");
                TestRunner.AssertEqual(1, sceneSvc.ResetCalls, "ISceneService.ResetForScene called on Rollback");
            }
            finally
            {
                CleanupConfig(path);
            }
        });

        TestRunner.Run("CoreSettings moves an older Mission/DisabledModules to the vanilla+ default once", () =>
        {
            string path = TempConfigPath();
            try
            {
                File.WriteAllText(path, "[Mission]\nDisabledModules = radio\nRememberedMissions = {\"Escalation\":\"weather\",\"Free Flight\":\"\"}\n");
                var registry = new SettingsRegistry(new ConfigFile(path, true));
                string expected = MissionProfile.Format(
                    MissionProfile.Parse("radio," + MissionProfile.VanillaPlusOff));
                TestRunner.AssertEqual(expected, registry.Core.MissionDisabledModules.Value, "old file gains the vanilla+ list, keeps radio off");
                TestRunner.AssertEqual("{\"Escalation\":\"theater,weather\",\"Free Flight\":\"theater\"}",
                    registry.Core.MissionRemembered.Value, "remembered missions take theater off, keep their own choices");

                registry.Core.MissionDisabledModules.Value = "";
                registry.File.Save();
                var again = new SettingsRegistry(new ConfigFile(path, true));
                TestRunner.AssertEqual("", again.Core.MissionDisabledModules.Value, "a choice made after the move is kept");

                string fresh = TempConfigPath();
                try
                {
                    var registryFresh = new SettingsRegistry(new ConfigFile(fresh, true));
                    TestRunner.AssertEqual(MissionProfile.VanillaPlusOff, registryFresh.Core.MissionDisabledModules.Value,
                        "a new file starts vanilla+");
                }
                finally { CleanupConfig(fresh); }
            }
            finally
            {
                CleanupConfig(path);
            }
        });

        TestRunner.Run("SettingsMaintenance.FactoryReset preserves all 7 SavedContent keys while resetting regular settings", () =>
        {
            string path = TempConfigPath();
            try
            {
                File.WriteAllText(path,
                    "[OrphanSection]\nOldJunk = drop_me\n\n" +
                    "[Squadron]\nEmblem = ORPHAN_SQUAD_DATA\n");

                var config = new ConfigFile(path, true);
                var registry = new SettingsRegistry(config);

                var spook = config.Bind("Spooktober", "Progress", "default", "saved");
                var gigafly = config.Bind("Spooktober", "GigaflyBeaten", false, "saved");
                var presets = config.Bind("Command", "TargetPresets", "default", "saved");
                var slots = config.Bind("Command", "TargetPresetSlots", "default", "saved");
                var templates = config.Bind("Loadout", "SavedTemplates", "default", "saved");
                var liveries = config.Bind("Loadout", "Liveries", "default", "saved");

                spook.Value = "ACT_3_COMPLETE";
                gigafly.Value = true;
                presets.Value = "SAM_HUNT_PRESET";
                slots.Value = "SLOT_1_2";
                templates.Value = "A2G_HEAVY";
                liveries.Value = "DESERT_CAMO";

                registry.Core.MissionAskAtStart.Value = false;
                registry.Core.MiscMenuKey.Value = KeyCode.F10;
                registry.Ui.DeckOpacity.Value = 0.25f;
                ConfigEntry<int> customNum = registry.Section("Custom").Entry("Count", 7, "count");
                customNum.Value = 99;

                MaintenanceResult result = SettingsMaintenance.FactoryReset(config);
                TestRunner.Assert(result.Success, "FactoryReset success: " + result.Message);
                TestRunner.Assert(result.RestartRequired, "RestartRequired set");
                TestRunner.AssertEqual(4, result.ResetSettings, "4 modified regular settings counted");

                TestRunner.AssertEqual(true, registry.Core.MissionAskAtStart.Value, "MissionAskAtStart reset");
                TestRunner.AssertEqual(KeyCode.F7, registry.Core.MiscMenuKey.Value, "MiscMenuKey reset");
                TestRunner.AssertNear(0.95f, registry.Ui.DeckOpacity.Value, 1e-4f, "DeckOpacity reset");
                TestRunner.AssertEqual(7, customNum.Value, "Custom/Count reset");

                TestRunner.AssertEqual("ACT_3_COMPLETE", spook.Value, "Spooktober/Progress preserved");
                TestRunner.AssertEqual(true, gigafly.Value, "Spooktober/GigaflyBeaten preserved");
                TestRunner.AssertEqual("SAM_HUNT_PRESET", presets.Value, "Command/TargetPresets preserved");
                TestRunner.AssertEqual("SLOT_1_2", slots.Value, "Command/TargetPresetSlots preserved");
                TestRunner.AssertEqual("A2G_HEAVY", templates.Value, "Loadout/SavedTemplates preserved");
                TestRunner.AssertEqual("DESERT_CAMO", liveries.Value, "Loadout/Liveries preserved");

                TestRunner.Assert(File.Exists(path + ".factory-reset.bak"), "backup file created");

                var reloaded = new ConfigFile(path, false);
                var emblemBound = reloaded.Bind("Squadron", "Emblem", "default", "saved");
                TestRunner.AssertEqual("ORPHAN_SQUAD_DATA", emblemBound.Value, "Squadron/Emblem preserved across orphan & disk reload");
                var junkCheck = reloaded.Bind("OrphanSection", "OldJunk", "default_junk", "test");
                TestRunner.AssertEqual("default_junk", junkCheck.Value, "regular orphan purged from disk");
                TestRunner.AssertEqual("ACT_3_COMPLETE", reloaded.Bind("Spooktober", "Progress", "default", "s").Value, "Spooktober persisted on disk");
                TestRunner.AssertEqual(true, reloaded.Bind("Spooktober", "GigaflyBeaten", false, "s").Value, "Spooktober/GigaflyBeaten persisted on disk");

                emblemBound.Value = "BOUND_EMBLEM_SVG";
                MaintenanceResult secondReset = SettingsMaintenance.FactoryReset(reloaded);
                TestRunner.Assert(secondReset.Success, "second FactoryReset success");
                TestRunner.AssertEqual("BOUND_EMBLEM_SVG", emblemBound.Value, "bound Squadron/Emblem preserved");

                MaintenanceResult nullResult = SettingsMaintenance.FactoryReset(null);
                TestRunner.Assert(!nullResult.Success && nullResult.Failures == 1, "null config fails cleanly");
            }
            finally
            {
                CleanupConfig(path);
            }
        });

        TestRunner.Run("SettingsRegistry & SettingsMaintenance.RetireKeys strip dead Display/Avionics orphans while keeping SavedContent", () =>
        {
            string path = TempConfigPath();
            try
            {
                File.WriteAllText(path,
                    "[Avionics]\nFxTier = Full\nFrostedGlass = true\nPanelOrders = false\nPanelGrid = false\nReducedMotion = true\n\n" +
                    "[Command]\nDisplayLife = 0.9\nDisplayEffects = false\nDisplayAutoLight = false\nDisplayGlass = 0.8\nDisplayScanlines = 0.4\nDisplayVignette = 0.7\nDeckOpacity = 0.65\n\n" +
                    "[Compatibility]\nNoAtmoFxLink = false\nNoAtmoFxSky = false\nWeatherLink = false\nRain = Boscali\nKellyLink = false\nOverlaps = Boscali\nMoveKeys = false\nExpansion2082Link = false\nShipHaze = false\nShipAaRules = false\nUiPlusLink = false\n\n" +
                    "[Squadron]\nEmblem = KEEP_ME\n");

                var config = new ConfigFile(path, true);
                var registry = new SettingsRegistry(config);
                TestRunner.AssertEqual(true, registry.Ui.AvionicsReducedMotion.Value, "live ReducedMotion preserved");
                TestRunner.AssertNear(0.65f, registry.Ui.DeckOpacity.Value, 1e-4f, "live DeckOpacity preserved");

                // RetireKeys refuses to strip SavedContent keys
                int savedStripped = SettingsMaintenance.RetireKeys(config, new ConfigDefinition("Squadron", "Emblem"));
                TestRunner.AssertEqual(0, savedStripped, "RetireKeys never strips SavedContent");

                string onDisk = File.ReadAllText(path);
                string[] retired =
                {
                    "FxTier", "FrostedGlass", "PanelOrders", "PanelGrid", "DisplayLife", "DisplayEffects", "DisplayAutoLight", "DisplayGlass", "DisplayScanlines", "DisplayVignette",
                    "NoAtmoFxLink", "NoAtmoFxSky", "WeatherLink", "Rain", "KellyLink", "Overlaps", "MoveKeys", "Expansion2082Link", "ShipHaze", "ShipAaRules",
                };
                foreach (string key in retired)
                    TestRunner.Assert(!onDisk.Contains(key + " ="), $"retired key '{key}' removed from .cfg on startup");
                TestRunner.Assert(onDisk.Contains("UiPlusLink = false"), "active UIPlus orphan remains intact on disk");
                TestRunner.Assert(onDisk.Contains("Emblem = KEEP_ME"), "SavedContent orphan remains intact on disk");
            }
            finally
            {
                CleanupConfig(path);
            }
        });

        TestRunner.Run("ClientPreset names, ClientSettingLevel presets, and FxBus userQuality/adaptiveCap precedence hold", () =>
        {
            TestRunner.AssertEqual(3, ClientPreset.Names.Length, "ClientPreset.Names length");
            TestRunner.AssertEqual("QUALITY", ClientPreset.Names[0], "preset 0");
            TestRunner.AssertEqual("NORMAL", ClientPreset.Names[1], "preset 1");
            TestRunner.AssertEqual("FAST", ClientPreset.Names[2], "preset 2");
            TestRunner.Assert(ReferenceEquals(ClientPreset.OffOnQualityBalanced, ClientPreset.OffOnQualityNormal), "OffOnQualityBalanced aliases OffOnQualityNormal");
            TestRunner.AssertEqual(3, ClientPreset.OffOnQualityNormal.Length, "OffOnQualityNormal length");
            TestRunner.Assert(ClientPreset.OffOnQualityNormal[0] == false && ClientPreset.OffOnQualityNormal[1] == false && ClientPreset.OffOnQualityNormal[2] == false,
                "OffOnQualityNormal values");

            string path = TempConfigPath();
            try
            {
                var config = new ConfigFile(path, true);
                var clientBoard = new ClientSettingsBoard();
                var registry = new SettingsRegistry(config);
                SettingsSection sec = registry.Section("PresetLevels");

                ConfigEntry<float> haze = sec.ClientLevel("Haze", 0.45f, "haze", 0f, 1f, 0.05f, "Haze", "help",
                    presets: new float?[] { 0.65f, 0.45f, 0f });
                ConfigEntry<float> scale = sec.ClientLevel("Scale", 1.0f, "scale", 0.5f, 1.0f, 0.05f, "Scale", "help",
                    presets: new float?[] { null, null, 0.75f });

                TestRunner.Assert(clientBoard.MatchesPreset(1), "defaults match NORMAL");
                TestRunner.Assert(!clientBoard.MatchesPreset(0), "defaults do not match QUALITY");
                TestRunner.Assert(!clientBoard.MatchesPreset(2), "defaults do not match FAST");

                clientBoard.ApplyPreset(0);
                TestRunner.AssertNear(0.65f, haze.Value, 1e-4f, "QUALITY sets Haze 0.65");
                TestRunner.AssertNear(1.0f, scale.Value, 1e-4f, "QUALITY null wildcard preserves Scale");
                TestRunner.Assert(clientBoard.MatchesPreset(0), "board matches QUALITY after ApplyPreset(0)");

                clientBoard.ApplyPreset(2);
                TestRunner.AssertNear(0f, haze.Value, 1e-4f, "FAST sets Haze 0.0");
                TestRunner.AssertNear(0.75f, scale.Value, 1e-4f, "FAST sets Scale 0.75");
                TestRunner.Assert(clientBoard.MatchesPreset(2), "board matches FAST after ApplyPreset(2)");

                clientBoard.ApplyPreset(1);
                TestRunner.AssertNear(0.45f, haze.Value, 1e-4f, "NORMAL restores Haze 0.45");
                TestRunner.AssertNear(0.75f, scale.Value, 1e-4f, "NORMAL null wildcard leaves Scale untouched");
                TestRunner.Assert(clientBoard.MatchesPreset(1), "board matches NORMAL after ApplyPreset(1)");

                haze.Value = 0.45005f;
                TestRunner.Assert(clientBoard.MatchesPreset(1), "MatchesPreset tolerates <= 1e-4f");
                haze.Value = 0.50f;
                TestRunner.Assert(!clientBoard.MatchesPreset(1), "MatchesPreset detects drift > 1e-4f");
            }
            finally
            {
                CleanupConfig(path);
            }

            try
            {
                FxBus.Shutdown();
                FxBus.Quality = FxQuality.Medium;
                TestRunner.AssertEqual(FxQuality.Medium, FxBus.EffectiveQuality, "Game quality followed when userQuality is null");

                FxBus.SetUserQuality(FxQuality.High);
                TestRunner.AssertEqual(FxQuality.High, FxBus.EffectiveQuality, "userQuality overrides game quality upward");

                FxBus.SetAdaptiveCap(FxQuality.Low);
                TestRunner.AssertEqual(FxQuality.Low, FxBus.EffectiveQuality, "adaptiveCap caps below userQuality");

                FxBus.SetUserQuality(FxQuality.Low);
                FxBus.SetAdaptiveCap(FxQuality.Medium);
                TestRunner.AssertEqual(FxQuality.Low, FxBus.EffectiveQuality, "adaptiveCap never raises above userQuality");

                FxBus.SetAdaptiveCap(null);
                FxBus.SetUserQuality(null);
                TestRunner.AssertEqual(FxQuality.Medium, FxBus.EffectiveQuality, "clearing userQuality returns to game quality");

                FxBus.SetUserQuality(FxQuality.Low);
                FxBus.Shutdown();
                TestRunner.AssertEqual(FxQuality.High, FxBus.EffectiveQuality, "Shutdown clears userQuality");
            }
            finally
            {
                FxBus.Shutdown();
            }

            string fxBusSrc = File.ReadAllText(TestRepo.Path("src", "Core", "Effects", "Fx", "FxBus.cs"));
            TestRunner.Assert(fxBusSrc.Contains("internal static void SetUserQuality(FxQuality? quality) => userQuality = quality;", StringComparison.Ordinal), "FxBus exposes SetUserQuality");
            TestRunner.Assert(fxBusSrc.Contains("FxQuality selected = userQuality ?? (hasExplicitTiers", StringComparison.Ordinal), "FxBus EffectiveQuality resolves userQuality ?? Quality");
            TestRunner.Assert(fxBusSrc.Contains("state[\"fxUserQuality\"]", StringComparison.Ordinal), "FxBus Describe reports fxUserQuality");
            TestRunner.Assert(fxBusSrc.Contains("userQuality = null;", StringComparison.Ordinal), "FxBus Shutdown resets userQuality");
        });

        TestRunner.EndSuite();
    }
}
