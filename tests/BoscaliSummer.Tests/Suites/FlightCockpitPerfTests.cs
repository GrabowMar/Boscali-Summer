using System;
using System.IO;
using System.Reflection;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Cockpit.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class FlightCockpitPerfTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Flight, cockpit & radio performance guards");

        TestRunner.Run("Uc48Domain adds zero lift and drag when flaps are retracted", () =>
        {
            float[] alphas = { -10f, 0f, 5f, 14f, 22f };
            float[] tcs = { 0f, 0.5f, 1.5f, 2.6f };
            float[] flaps = { 0f, -0.1f };
            for (int f = 0; f < flaps.Length; f++)
            {
                for (int a = 0; a < alphas.Length; a++)
                {
                    float clean = Uc48Domain.CleanLift(alphas[a]);
                    for (int t = 0; t < tcs.Length; t++)
                    {
                        float extraLift = Uc48Domain.ExtraLift(alphas[a], tcs[t], flaps[f]);
                        float extraDrag = Uc48Domain.ExtraDrag(clean, extraLift, tcs[t], flaps[f]);
                        TestRunner.AssertEqual(0f, extraLift, $"ExtraLift(a={alphas[a]}, tc={tcs[t]}, flap={flaps[f]})");
                        TestRunner.AssertEqual(0f, extraDrag, $"ExtraDrag(a={alphas[a]}, tc={tcs[t]}, flap={flaps[f]})");
                    }
                }
            }
        });

        TestRunner.Run("Every Vanguard missile/role key starts with VG_ so the articulation fast-path cannot miss one", () =>
        {
            FieldInfo[] fields = typeof(VanguardKeys).GetFields(BindingFlags.Public | BindingFlags.Static);
            int checkedKeys = 0;
            for (int i = 0; i < fields.Length; i++)
            {
                FieldInfo field = fields[i];
                if (!field.IsLiteral || field.FieldType != typeof(string)) continue;
                string value = (string)field.GetRawConstantValue();
                bool isRole = VanguardKeys.RoleOf(value) != VanguardRole.None;
                bool isExplicit = value == VanguardKeys.Crockett || value == VanguardKeys.Skyweb;
                if (!isRole && !isExplicit) continue;
                checkedKeys++;
                TestRunner.Assert(value.StartsWith("VG_", StringComparison.Ordinal),
                    $"{field.Name} = '{value}' must start with VG_ for VanguardArticulationPatch guard");
            }
            TestRunner.Assert(checkedKeys >= 16, $"expected >= 16 Vanguard missile keys, checked {checkedKeys}");
        });

        TestRunner.Run("SpeedbrakeRules.Managed and ThrottleOverride stay false whenever any gate is off", () =>
        {
            for (int mask = 0; mask < 32; mask++)
            {
                bool feature = (mask & 1) != 0;
                bool qol = (mask & 2) != 0;
                bool allowed = (mask & 4) != 0;
                bool local = (mask & 8) != 0;
                bool canHold = (mask & 16) != 0;
                bool expected = feature && qol && allowed && local && canHold;
                bool actual = SpeedbrakeRules.Managed(feature, qol, allowed, local, canHold);
                TestRunner.AssertEqual(expected, actual, $"Managed mask={mask}");
                if (!feature || !qol || !allowed || !canHold)
                {
                    bool changed = SpeedbrakeRules.ThrottleOverride(actual, true, 0.5f, out float replacement);
                    TestRunner.Assert(!changed, $"ThrottleOverride must not trigger when gate is off (mask={mask})");
                    TestRunner.AssertEqual(0.5f, replacement, $"ThrottleOverride replacement mask={mask}");
                }
            }
        });

        TestRunner.Run("HotasButtonBinding.TryParse handles valid, any-device, empty, and malformed inputs", () =>
        {
            TestRunner.Assert(HotasButtonBinding.TryParse("Joystick:3", out HotasButtonBinding b1), "valid device:button");
            TestRunner.AssertEqual("Joystick", b1.Device, "device name");
            TestRunner.AssertEqual(3, b1.Button, "button number");

            TestRunner.Assert(HotasButtonBinding.TryParse(" any : 12 ", out HotasButtonBinding b2), "any device with whitespace");
            TestRunner.Assert(b2.Device == null, "any device maps to null");
            TestRunner.AssertEqual(12, b2.Button, "button 12");
            TestRunner.Assert(b2.Matches("Throttle"), "any matches Throttle");

            TestRunner.Assert(!HotasButtonBinding.TryParse("", out _), "empty rejected");
            TestRunner.Assert(!HotasButtonBinding.TryParse("Joystick:0", out _), "button 0 rejected");
            TestRunner.Assert(!HotasButtonBinding.TryParse("Joystick:abc", out _), "non-numeric button rejected");
            TestRunner.Assert(!HotasButtonBinding.TryParse("NoColon", out _), "missing colon rejected");
        });

        TestRunner.Run("Leak, null-guard, hot-setting, and cache fixes remain wired", () =>
        {
            string liveryPage = Read("src/Features/Aircraft/Presentation/HangarLiveryPage.cs");
            TestRunner.Assert(liveryPage.Contains("CloseStudio();\r\n            ReleaseAtlas();", StringComparison.Ordinal)
                || liveryPage.Contains("CloseStudio();\n            ReleaseAtlas();", StringComparison.Ordinal),
                "HangarLiveryPage must call ReleaseAtlas() when studio/FxRtPool allocation fails");

            string chaff = Read("src/Features/Cockpit/Runtime/ChaffDispenser.cs");
            TestRunner.Assert(chaff.Contains("if (seeker == null) continue;", StringComparison.Ordinal),
                "ChaffDispenser.Seduce must null-guard m.seeker");
            TestRunner.Assert(chaff.Contains("staleTheirs", StringComparison.Ordinal),
                "ChaffDispenser.ServiceAll must prune stale entries from theirs");

            string kr37Weapons = Read("src/Features/Aircraft/Runtime/Kr37Weapons.cs");
            TestRunner.Assert(kr37Weapons.Contains("!ReferenceEquals(missile, null)", StringComparison.Ordinal) &&
                kr37Weapons.Contains("ReferenceEquals(cur, this)", StringComparison.Ordinal),
                "Kr37KanyukFlight.OnDestroy must use ReferenceEquals so destroyed missiles cannot leak in Active");

            string kr37Patch = Read("src/Features/Aircraft/Patches/Kr37Patches.cs");
            TestRunner.Assert(kr37Patch.Contains("Kr37KanyukFlight.TryGet(", StringComparison.Ordinal) &&
                !kr37Patch.Contains("TryGetComponent(out Kr37KanyukFlight", StringComparison.Ordinal),
                "Kr37MissileFixedUpdatePatch must use Kr37KanyukFlight.TryGet registry");

            string[] cachedSettingFiles =
            {
                "src/Features/Cockpit/Runtime/ClientSavings.cs",
                "src/Features/Cockpit/Presentation/AceRadialMenuUi.cs",
                "src/Features/Cockpit/Presentation/HudBoard.cs",
                "src/Features/Cockpit/Runtime/PerformanceMonitor.cs",
                "src/Features/Cockpit/Runtime/SpeedbrakeInput.cs",
                "src/Features/Radio/Domain/RadioSettings.cs",
            };
            for (int i = 0; i < cachedSettingFiles.Length; i++)
            {
                string src = Read(cachedSettingFiles[i]);
                TestRunner.Assert(src.Contains("SettingChanged +=", StringComparison.Ordinal),
                    $"{cachedSettingFiles[i]} must mirror hot settings via SettingChanged");
            }

            string catPatch = Read("src/Features/Aircraft/Patches/AirframeCataloguePatches.cs");
            string catUnit = Read("src/Features/Aircraft/Runtime/AirframeCatalogueUnit.cs");
            string megaStores = Read("src/Features/Aircraft/Runtime/MegaplaneStores.cs");
            TestRunner.Assert(catPatch.Contains("ConditionalWeakTable<Hangar, CacheEntry>", StringComparison.Ordinal),
                "AirframesHangarAvailabilityPatch must cache per-hangar state");
            TestRunner.Assert(catUnit.Contains("MissionProfile.Changed += AirframesHangarAvailabilityPatch.InvalidateCache;", StringComparison.Ordinal),
                "AirframeCatalogueUnit must invalidate hangar cache on MissionProfile.Changed");
            TestRunner.Assert(megaStores.Contains("ReferenceEquals(completedDef, definition)", StringComparison.Ordinal),
                "MegaplaneStores.CompletePreset must memoize completed prefab updates");

            string radioSettings = Read("src/Features/Radio/Domain/RadioSettings.cs");
            string radioModule = Read("src/Features/Radio/RadioModule.cs");
            TestRunner.Assert(radioSettings.Contains("public void Unsubscribe()", StringComparison.Ordinal) &&
                radioModule.Contains("ctx.BindState(null, settings.Unsubscribe);", StringComparison.Ordinal),
                "RadioSettings must unsubscribe SettingChanged handlers via RadioModule BindState teardown");

            string radioAsks = Read("src/Features/Radio/Runtime/RadioAsks.cs");
            TestRunner.Assert(radioAsks.Contains("private readonly List<string> gone =", StringComparison.Ordinal),
                "RadioAsks must reuse its gone list");

            string mapSymbology = Read("src/Features/Command/Presentation/MapSymbology.cs");
            TestRunner.Assert(mapSymbology.Contains("SymbologyPrefEnabled()", StringComparison.Ordinal) &&
                mapSymbology.Contains("if (symbols.Count > 0) Release(icon);", StringComparison.Ordinal),
                "MapSymbology must cache MapSymbology preference and skip Release when empty");

            string reliefMarkers = Read("src/Features/Command/Presentation/MfdTerrainRelief.Markers.cs");
            TestRunner.Assert(reliefMarkers.Contains("lastCamIndicatorValid", StringComparison.Ordinal) &&
                reliefMarkers.Contains("ReferenceEquals(marker, lastCamIndicatorMarker)", StringComparison.Ordinal) &&
                reliefMarkers.Contains("factor == lastCamIndicatorFactor", StringComparison.Ordinal) &&
                reliefMarkers.Contains("if (vector.localPosition != nextPos)", StringComparison.Ordinal),
                "MfdTerrainRelief must diff complete camera indicator key and waypoint transforms before mutating canvas");

            string reliefScene = Read("src/Features/Command/Presentation/MfdTerrainRelief.Scene.cs");
            TestRunner.Assert(reliefScene.Contains("if (!ReliefPrefsEnabled()) return;", StringComparison.Ordinal),
                "MfdTerrainRelief.Prewarm must reuse cached ReliefPrefsEnabled()");
        });

        TestRunner.Run("Wave 2 ClientTuningMath policies handle URP 6.3 caps, STP fallback, background throttling, and memory trims", () =>
        {
            TestRunner.AssertEqual(2, ClientTuningMath.PlanShadowCascades(4, 2), "4 -> 2 cascades");
            TestRunner.AssertEqual(2, ClientTuningMath.PlanShadowCascades(2, 4), "never raises cascades");
            TestRunner.AssertEqual(4, ClientTuningMath.RestoreShadowCascades(4, 2, 2), "restores original cascades");
            TestRunner.AssertEqual(1, ClientTuningMath.RestoreShadowCascades(4, 1, 2), "respects user override");

            TestRunner.AssertEqual(512, ClientTuningMath.PlanAdditionalLightShadowRes(2048, true), "caps additional shadow atlas");
            TestRunner.AssertEqual(256, ClientTuningMath.PlanAdditionalLightShadowRes(256, true), "never raises atlas");
            TestRunner.AssertEqual(2048, ClientTuningMath.RestoreAdditionalLightShadowRes(2048, 512), "restores atlas");

            TestRunner.AssertEqual(32, ClientTuningMath.PlanParticleRaycastBudget(256, true), "caps particle raycast budget");
            TestRunner.AssertEqual(16, ClientTuningMath.PlanParticleRaycastBudget(16, true), "never raises raycast budget");
            TestRunner.AssertEqual(256, ClientTuningMath.RestoreParticleRaycastBudget(256, 32), "restores raycast budget");

            TestRunner.AssertEqual(ClientTuningMath.UrpUpscalerStp, ClientTuningMath.PlanUpscalerFilter(0, UpscalerFilterCap.Stp, true), "STP selected when supported");
            TestRunner.AssertEqual(ClientTuningMath.UrpUpscalerFsr, ClientTuningMath.PlanUpscalerFilter(0, UpscalerFilterCap.Stp, false), "STP falls back to FSR");
            TestRunner.AssertEqual(ClientTuningMath.UrpUpscalerLinear, ClientTuningMath.PlanUpscalerFilter(4, UpscalerFilterCap.Linear, true), "Linear maps cleanly");
            TestRunner.AssertEqual(3, ClientTuningMath.PlanUpscalerFilter(3, UpscalerFilterCap.Auto, true), "Auto preserves current");

            TestRunner.AssertEqual(ClientTuningMath.BackgroundRenderFrameInterval, ClientTuningMath.PlanBackgroundFrameInterval(true, false), "unfocused throttles");
            TestRunner.AssertEqual(1, ClientTuningMath.PlanBackgroundFrameInterval(true, true), "focused runs full rate");
            TestRunner.AssertEqual(1, ClientTuningMath.PlanBackgroundFrameInterval(false, false), "disabled runs full rate");

            TestRunner.Assert(ClientTuningMath.ShouldTrimUnusedAssets(true, false), "trims on scene reset when flagged");
            TestRunner.Assert(!ClientTuningMath.ShouldTrimUnusedAssets(true, true), "never trims mid-mission");
            TestRunner.Assert(!ClientTuningMath.ShouldTrimUnusedAssets(false, false), "skips when not flagged");
        });

        TestRunner.Run("Wave 2 Unity 6.3, alloc, and throttling contracts remain wired", () =>
        {
            string tuning = Read("src/Features/Cockpit/Runtime/BaseGameTuning.cs");
            TestRunner.Assert(tuning.Contains("SyncShadowCascades(", StringComparison.Ordinal) &&
                tuning.Contains("SyncAdditionalLightShadows(", StringComparison.Ordinal) &&
                tuning.Contains("SyncUpscalingFilter(", StringComparison.Ordinal) &&
                tuning.Contains("SyncParticleRaycastBudget(", StringComparison.Ordinal) &&
                tuning.Contains("OnDemandRendering.renderFrameInterval", StringComparison.Ordinal) &&
                tuning.Contains("GarbageCollector.incrementalTimeSliceNanoseconds", StringComparison.Ordinal) &&
                tuning.Contains("Application.memoryUsageChanged", StringComparison.Ordinal),
                "BaseGameTuning must wire Wave 2 Unity 6.3 tuning and hygiene hooks");

            string settings = Read("src/Features/Cockpit/CockpitSettings.cs");
            TestRunner.Assert(settings.Contains("\"UpscalerFilter\"", StringComparison.Ordinal) &&
                settings.Contains("\"ShadowCascades\"", StringComparison.Ordinal) &&
                settings.Contains("\"BackgroundFpsCap\"", StringComparison.Ordinal),
                "CockpitSettings must expose UpscalerFilter, ShadowCascades, and BackgroundFpsCap");

            string hudPatches = Read("src/Features/Cockpit/Patches/HudPatches.cs");
            TestRunner.Assert(!hudPatches.Contains("AllowMarkerUpdate", StringComparison.Ordinal) &&
                hudPatches.Contains("class GlassOutsidePatch", StringComparison.Ordinal) &&
                hudPatches.Contains("class GlassMountPatch", StringComparison.Ordinal),
                "HudPatches must register GlassOutsidePatch/GlassMountPatch without AllowMarkerUpdate");

            string storePatches = Read("src/Features/Aircraft/Patches/StorePatches.cs");
            TestRunner.Assert(storePatches.Contains("ReadCached(", StringComparison.Ordinal) &&
                storePatches.Contains("string.Equals(___counterName.text, label", StringComparison.Ordinal),
                "Countermeasure3dPatch must use ReadCached and re-apply whenever vanilla overwrites indicator text/color");

            string pmcPatches = Read("src/Features/Mission/Patches/PmcPatches.cs");
            TestRunner.Assert(!pmcPatches.Contains("Before(object[] __args", StringComparison.Ordinal) &&
                pmcPatches.Contains("Before(Faction faction, ref FactionHQ __result)", StringComparison.Ordinal),
                "PmcPatches.HqFromFactionPatch must use typed Faction param instead of boxing object[] __args");

            string mapCursor = Read("src/Features/Command/Presentation/MapCursor.cs");
            TestRunner.Assert(mapCursor.Contains("CursorEnabled()", StringComparison.Ordinal) &&
                mapCursor.Contains("HoverMoveCooldown", StringComparison.Ordinal),
                "MapCursor must cache MapCursor pref and rate-limit hover scans");
        });

        TestRunner.Run("Wave 3 Cockpit and Radio lazy voice, GPU-only mask, cull pruning, and hot-setting contracts hold", () =>
        {
            string chatterVoices = Read("src/Features/Radio/Runtime/ChatterVoices.cs");
            TestRunner.Assert(!chatterVoices.Contains("PrewarmEvents", StringComparison.Ordinal) &&
                !chatterVoices.Contains("private void Prewarm()", StringComparison.Ordinal) &&
                chatterVoices.Contains("warmed = false;", StringComparison.Ordinal) &&
                chatterVoices.Contains("public void Want(", StringComparison.Ordinal) &&
                chatterVoices.Contains("public bool Resolve(", StringComparison.Ordinal),
                "ChatterVoices must load clips lazily via Want/Resolve without eager 17-pack Prewarm()");

            string radioSettings = Read("src/Features/Radio/Domain/RadioSettings.cs");
            string radioManager = Read("src/Features/Radio/Runtime/RadioManager.cs");
            string radioProgram = Read("src/Features/Radio/Runtime/RadioProgram.cs");
            TestRunner.Assert(radioSettings.Contains("Enabled.SettingChanged += OnHotChanged;", StringComparison.Ordinal) &&
                radioSettings.Contains("Volume.SettingChanged += OnHotChanged;", StringComparison.Ordinal) &&
                radioSettings.Contains("Enabled.SettingChanged -= OnHotChanged;", StringComparison.Ordinal) &&
                radioSettings.Contains("Volume.SettingChanged -= OnHotChanged;", StringComparison.Ordinal) &&
                radioManager.Contains("settings.IsEnabled", StringComparison.Ordinal) &&
                radioManager.Contains("settings?.CachedVolume", StringComparison.Ordinal) &&
                radioManager.Contains("if (!RadioAftermath.Active)", StringComparison.Ordinal) &&
                radioManager.Contains("if (settings == null || delta == 0f) return;", StringComparison.Ordinal) &&
                radioProgram.Contains("State != Transport.Stopped", StringComparison.Ordinal),
                "RadioSettings/RadioManager/RadioProgram must cache hot settings and skip idle mixer/aftermath pref reads");

            string chatterStrip = Read("src/Features/Radio/Presentation/ChatterStrip.cs");
            TestRunner.Assert(chatterStrip.Contains("if (pen != null && pen.Alive)", StringComparison.Ordinal),
                "ChatterStrip must guard null font");

            string storeIcons = Read("src/Features/Cockpit/Presentation/StoreIcons.cs");
            TestRunner.Assert(storeIcons.Contains("texture.Apply(false, true);", StringComparison.Ordinal),
                "StoreIcons.BakeOne must drop CPU shadow copies with makeNoLongerReadable: true");

            string baseGameTuning = Read("src/Features/Cockpit/Runtime/BaseGameTuning.cs");
            TestRunner.Assert(baseGameTuning.Contains("PruneExpiredSilent(", StringComparison.Ordinal) &&
                baseGameTuning.Contains("silentPruneAt = PruneFrom;", StringComparison.Ordinal),
                "BaseGameTuning.DistantAudioCuller must prune expired silentUntil entries over long wars");

            string chaff = Read("src/Features/Cockpit/Runtime/ChaffDispenser.cs");
            TestRunner.Assert(chaff.Contains("settings.ChaffKey.SettingChanged += OnChaffKeyChanged;", StringComparison.Ordinal) &&
                chaff.Contains("settings.ChaffKey.SettingChanged -= OnChaffKeyChanged;", StringComparison.Ordinal) &&
                chaff.Contains("incomingScanFrame != frame", StringComparison.Ordinal) &&
                chaff.Contains("incoming.Clear();", StringComparison.Ordinal),
                "ChaffDispenser must cache ChaffKey via SettingChanged, reuse per-frame remote missile scan, and clear static incoming list on ResetForScene");

            string markpoint = Read("src/Features/Cockpit/Runtime/ArMarkpointTracker.cs");
            string gunAssist = Read("src/Features/Cockpit/Patches/GunAimAssistPatch.cs");
            string qolUnit = Read("src/Features/Cockpit/Runtime/CockpitQolUnit.cs");
            string autopilot = Read("src/Features/Cockpit/Runtime/PlayerAutopilot.cs");
            TestRunner.Assert(markpoint.Contains("settings.MarkCameraKey.SettingChanged += OnSettingsChanged;", StringComparison.Ordinal) &&
                markpoint.Contains("UnsubscribeSettings();", StringComparison.Ordinal) &&
                gunAssist.Contains("BindSettings(", StringComparison.Ordinal) &&
                gunAssist.Contains("ClearSettings()", StringComparison.Ordinal) &&
                qolUnit.Contains("GunAimAssistPatch.BindSettings(", StringComparison.Ordinal) &&
                qolUnit.Contains("GunAimAssistPatch.ClearSettings();", StringComparison.Ordinal) &&
                autopilot.Contains("settings.Enabled.SettingChanged += OnEnabledChanged;", StringComparison.Ordinal) &&
                autopilot.Contains("settings.Enabled.SettingChanged -= OnEnabledChanged;", StringComparison.Ordinal),
                "ArMarkpointTracker, GunAimAssistPatch, CockpitQolUnit, and PlayerAutopilot must cache and unsubscribe hot settings");
        });

        TestRunner.Run("QUALITY/NORMAL/FAST preset overhaul contracts and additional-lights cap policy hold", () =>
        {
            TestRunner.AssertEqual(0, (int)FxQualityOverride.Game, "FxQualityOverride.Game == 0");
            TestRunner.AssertEqual(1, (int)FxQualityOverride.High, "FxQualityOverride.High == 1");
            TestRunner.AssertEqual(2, (int)FxQualityOverride.Medium, "FxQualityOverride.Medium == 2");
            TestRunner.AssertEqual(3, (int)FxQualityOverride.Low, "FxQualityOverride.Low == 3");

            TestRunner.AssertEqual(ClientTuningMath.AdditionalLightsCountCap, ClientTuningMath.PlanAdditionalLightsCount(8, true), "caps 8 -> 4 additional lights");
            TestRunner.AssertEqual(2, ClientTuningMath.PlanAdditionalLightsCount(2, true), "never raises additional lights count");
            TestRunner.AssertEqual(8, ClientTuningMath.PlanAdditionalLightsCount(8, false), "disabled keeps additional lights count");
            TestRunner.AssertEqual(0, ClientTuningMath.PlanAdditionalLightsCount(0, true), "zero stays zero");
            TestRunner.AssertEqual(8, ClientTuningMath.RestoreAdditionalLightsCount(8, 4), "restores original additional lights count");
            TestRunner.AssertEqual(2, ClientTuningMath.RestoreAdditionalLightsCount(8, 2), "respects user override on restore");

            string settings = Read("src/Features/Cockpit/CockpitSettings.cs");
            TestRunner.Assert(settings.Contains("\"FxQuality\"", StringComparison.Ordinal) &&
                settings.Contains("presets: new ShadowCascadeCap?[] { ShadowCascadeCap.Game, ShadowCascadeCap.Game, ShadowCascadeCap.One }", StringComparison.Ordinal) &&
                settings.Contains("presets: new float?[] { null, null, 0.75f }", StringComparison.Ordinal) &&
                (settings.Contains("MfdStrings.Options.CockpitQuietUnityLogsTip,\r\n            SettingsTab.Performance, \"BASE GAME\", ClientPreset.LastResort", StringComparison.Ordinal)
                || settings.Contains("MfdStrings.Options.CockpitQuietUnityLogsTip,\n            SettingsTab.Performance, \"BASE GAME\", ClientPreset.LastResort", StringComparison.Ordinal)),
                "CockpitSettings must wire QUALITY/NORMAL/FAST presets for ShadowCascades, RenderScale, and QuietUnityLogs");

            string tuning = Read("src/Features/Cockpit/Runtime/BaseGameTuning.cs");
            TestRunner.Assert(tuning.Contains("FxBus.SetUserQuality(", StringComparison.Ordinal) &&
                tuning.Contains("SyncFxQuality(FxQualityOverride.Game);", StringComparison.Ordinal) &&
                tuning.Contains("QualitySettings.softParticles", StringComparison.Ordinal) &&
                tuning.Contains("QualitySettings.realtimeReflectionProbes", StringComparison.Ordinal) &&
                tuning.Contains("QualitySettings.skinWeights", StringComparison.Ordinal) &&
                tuning.Contains("SyncDetailQualityExtras(false);", StringComparison.Ordinal) &&
                tuning.Contains("maxAdditionalLightsCount", StringComparison.Ordinal) &&
                tuning.Contains("SyncAdditionalLightsCount(false);", StringComparison.Ordinal),
                "BaseGameTuning must sync and restore FxBus user quality, softParticles, realtimeReflectionProbes, skinWeights, and maxAdditionalLightsCount");
        });
    }

    private static string Read(string relativePath) => File.ReadAllText(TestRepo.Path(relativePath));
}
