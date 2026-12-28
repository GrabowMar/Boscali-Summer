using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using UnityEngine;

namespace BoscaliSummer.Features.Multiplayer.Runtime;

/// <summary>
/// Shares the picture with NoAtmoFX, Kelly's effects, Expansion2082 and UIPlus: decides who draws clouds, rain and HUD,
/// sets their options and passes on the weather.
/// </summary>
internal sealed class CompatService : MonoBehaviour, ISceneService
{
    private static readonly string[] ExpansionTargetingKeys = { "OneShotPerMissile", "MindYourOwn", "ShellsArentMissiles" };
    private static readonly (string Section, string Key)[] NoAtmoMoveKeyTargets =
    {
        ("General", "ToggleKey"),
        ("General", "MenuKey"),
        ("Nuclear", "TestBlastKey"),
    };

    private CompatibilitySettings settings;
    private ClientSettingsBoard board;
    private ManualLogSource log;
    private readonly HashSet<KeyCode> ourKeys = new HashSet<KeyCode>();
    private (bool, RainOwner, bool, bool, bool, bool, OverlapOwner, bool, bool, bool, bool, bool, bool)? applied;
    private float nextLink;
    private bool linkWritten, fogSuppressed, apiLooked, pluginsLooked;
    private BaseUnityPlugin cachedNoAtmo, cachedKrop, cachedField, cachedBoom, cachedShaderNvg, cachedExpansion, cachedUiPlus;
    private Action<float> apiConditions, apiBase, apiTimeOfDay;
    private Action<Vector3> apiWind;
    private Action<string, bool, bool> apiSetFeature;
    private Action apiClear;
    private Func<bool> apiFollowingHost;
    private static bool kellyChecked, kellyInstalledCached;

    internal void Configure(CompatibilitySettings compat, ClientSettingsBoard keys, ManualLogSource logger)
    {
        settings = compat;
        board = keys;
        log = logger;
    }

    internal void Enable() => Application.quitting += Unlink;

    internal static bool KellyInstalled
    {
        get
        {
            if (!kellyChecked)
            {
                kellyChecked = true;
                kellyInstalledCached =
                    ForeignMods.Find(ForeignMods.KellyUnified) != null ||
                    ForeignMods.Find(ForeignMods.KellyKrop) != null || ForeignMods.Find(ForeignMods.KellyAirfield) != null ||
                    ForeignMods.Find(ForeignMods.KellyMissileBoom) != null || ForeignMods.Find(ForeignMods.KellyControls) != null;
            }
            return kellyInstalledCached;
        }
    }

    internal static float Conditions(float cover01, float rain01) => Mathf.Clamp01(cover01 * .72f + rain01 * .4f);

    private void EnsurePlugins()
    {
        if (pluginsLooked) return;
        pluginsLooked = true;
        cachedNoAtmo = ForeignMods.Find(ForeignMods.NoAtmoFx);
        cachedKrop = ForeignMods.Find(ForeignMods.KellyKrop);
        cachedField = ForeignMods.Find(ForeignMods.KellyAirfield);
        cachedBoom = ForeignMods.Find(ForeignMods.KellyMissileBoom);
        cachedShaderNvg = ForeignMods.Find(ForeignMods.ShaderNightVision);
        cachedExpansion = ForeignMods.Find(ForeignMods.Expansion2082);
        cachedUiPlus = ForeignMods.Find(ForeignMods.UiPlus);
    }

    internal void Poll()
    {
        if (settings == null) return;
        EnsurePlugins();

        BaseUnityPlugin noAtmo = settings.NoAtmoFxLink.Value && cachedNoAtmo != null ? cachedNoAtmo : null;
        bool kelly = settings.KellyLink.Value;
        BaseUnityPlugin krop = kelly && cachedKrop != null ? cachedKrop : null;
        BaseUnityPlugin field = kelly && cachedField != null ? cachedField : null;
        BaseUnityPlugin boom = kelly && cachedBoom != null ? cachedBoom : null;
        bool kellyDraws = settings.Overlaps.Value == OverlapOwner.Kelly;

        ForeignMods.SkyYielded = noAtmo != null && settings.NoAtmoFxSky.Value && Get(noAtmo, "General", "Enabled", true);
        ForeignMods.RainYielded = noAtmo != null && settings.Rain.Value == RainOwner.NoAtmoFx;
        ForeignMods.WorldFxYielded = krop != null && kellyDraws;
        ForeignMods.MuffleYielded = krop != null && Get(krop, "01 Audio filters", "First-person cockpit muffling", true);
        ForeignMods.AirfieldYielded = field != null && kellyDraws;
        ForeignMods.MissileBoomYielded = boom != null && kellyDraws;
        ForeignMods.NvgYielded = cachedShaderNvg != null;

        BaseUnityPlugin expansion = settings.Expansion2082Link.Value && cachedExpansion != null ? cachedExpansion : null;
        BaseUnityPlugin uiPlus = settings.UiPlusLink.Value && cachedUiPlus != null ? cachedUiPlus : null;
        ForeignMods.HudYielded = uiPlus != null && settings.UiPlusHud.Value;
        ForeignMods.HudOverlaysYielded = uiPlus != null && settings.UiPlusExtraOverlays.Value;

        var picture = (noAtmo != null, settings.Rain.Value, settings.MoveKeys.Value, krop != null, field != null, boom != null, settings.Overlaps.Value,
            expansion != null, settings.ShipHaze.Value, settings.ShipAaRules.Value, uiPlus != null, settings.UiPlusHud.Value, settings.UiPlusExtraOverlays.Value);
        if (picture != applied)
        {
            applied = picture;
            Push(noAtmo, krop, field, boom, kellyDraws);
            Set(expansion, "Haze", "Sweat", settings.ShipHaze.Value);
            for (int i = 0; i < ExpansionTargetingKeys.Length; i++)
                Set(expansion, "Targeting", ExpansionTargetingKeys[i], settings.ShipAaRules.Value);
            if (uiPlus != null) LogUiPlus(uiPlus);
        }
        Link(noAtmo);
    }

    private void Push(BaseUnityPlugin noAtmo, BaseUnityPlugin krop, BaseUnityPlugin field, BaseUnityPlugin boom, bool kellyDraws)
    {
        if (noAtmo != null)
        {
            int rain = settings.Rain.Value == RainOwner.Boscali ? 2 : 0;
            Set(noAtmo, "Atmosphere", "NearRain", rain);
            Set(noAtmo, "Glass", "RainSource", rain);
            if (settings.MoveKeys.Value) MoveKeys(noAtmo);
        }
        Set(krop, "05 Contrails", "Aircraft contrails", kellyDraws);
        Set(krop, "04 Low-flight wake", "Air wake effects", kellyDraws);
        Set(krop, "02 Bullet near misses", "Bullet cracks", kellyDraws);
        Set(field, "Airfield lighting", "Enabled", kellyDraws);
        Set(boom, "Audio", "Missile sonic boom", kellyDraws);
    }

    private void MoveKeys(BaseUnityPlugin plugin)
    {
        ourKeys.Clear();
        if (board != null)
        {
            IReadOnlyList<ClientKeySetting> keys = board.Keys;
            for (int i = 0; i < keys.Count; i++) ourKeys.Add(keys[i].Entry.Value);
        }
        for (int i = 0; i < NoAtmoMoveKeyTargets.Length; i++)
        {
            (string section, string key) = NoAtmoMoveKeyTargets[i];
            if (!plugin.Config.TryGetEntry(section, key, out ConfigEntry<KeyboardShortcut> entry)) continue;
            KeyboardShortcut shortcut = entry.Value;
            if (shortcut.MainKey == KeyCode.None || HasModifiers(shortcut) || !ourKeys.Contains(shortcut.MainKey)) continue;
            KeyCode modifier = shortcut.MainKey == KeyCode.F8 ? KeyCode.LeftAlt : KeyCode.LeftControl;
            entry.Value = new KeyboardShortcut(shortcut.MainKey, modifier);
            log?.LogInfo("[Compatibility] NoAtmoFX " + key + " clashed with a Boscali key; moved to " + entry.Value + ".");
        }
    }

    private static bool HasModifiers(KeyboardShortcut shortcut)
    {
        foreach (KeyCode _ in shortcut.Modifiers) return true;
        return false;
    }

    private void Link(BaseUnityPlugin noAtmo)
    {
        if (Time.unscaledTime < nextLink) return;
        nextLink = Time.unscaledTime + 5f;
        if (noAtmo == null || !FindApi(noAtmo)) { Unlink(); return; }

        // Prevent RenderSettings.fog fighting when Boscali owns rain/atmosphere (NoAtmoFX only detects Kelly's GUID).
        bool wantFogYield = settings.Rain.Value == RainOwner.Boscali && WeatherState.TryGetEnvironment(out FlightEnvironmentSnapshot env) && env.ValidWeather;
        if (apiSetFeature != null && wantFogYield != fogSuppressed)
        {
            if (CallSetFeature("Fog", !wantFogYield, false)) fogSuppressed = wantFogYield;
        }

        bool followingHost = apiFollowingHost != null && ReadFollowingHost();
        if (!followingHost && settings.WeatherLink.Value && TrySky(out WeatherViewSample sky) &&
            CallRequired(apiConditions, Conditions(sky.Cover, sky.Rain01), "SetConditions") &&
            CallRequired(apiBase, sky.CloudBase, "SetCloudBase"))
        {
            if (apiWind != null && WeatherState.TryGetEnvironment(out FlightEnvironmentSnapshot snap) && snap.ValidWeather)
                CallOptional(apiWind, snap.WindWorldMps, "SetWind");
            LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
            if (apiTimeOfDay != null && level != null) CallOptional(apiTimeOfDay, level.timeOfDay, "SetTimeOfDay");
            linkWritten = true;
            return;
        }
        UnlinkWeather();
    }

    private static bool TrySky(out WeatherViewSample sky)
    {
        sky = default;
        CameraStateManager camState = SceneSingleton<CameraStateManager>.i;
        Camera cam = camState != null ? camState.mainCamera : null;
        if (cam == null) return false;
        GlobalPosition at = cam.transform.position.ToGlobalPosition();
        return WeatherState.TrySample(at.x, at.z, out sky);
    }

    private static T BindStatic<T>(MethodInfo method) where T : Delegate =>
        method != null ? Delegate.CreateDelegate(typeof(T), method, throwOnBindFailure: false) as T : null;

    private bool FindApi(BaseUnityPlugin noAtmo)
    {
        if (apiLooked) return apiConditions != null;
        apiLooked = true;
        Type api = noAtmo.GetType().Assembly.GetType("NoAtmoFX.NoAtmoFXApi");
        apiConditions = BindStatic<Action<float>>(Reflect.TryMethod(api, "SetConditions", new[] { typeof(float) }));
        apiBase = BindStatic<Action<float>>(Reflect.TryMethod(api, "SetCloudBase", new[] { typeof(float) }));
        apiWind = BindStatic<Action<Vector3>>(Reflect.TryMethod(api, "SetWind", new[] { typeof(Vector3) }));
        apiTimeOfDay = BindStatic<Action<float>>(Reflect.TryMethod(api, "SetTimeOfDay", new[] { typeof(float) }));
        apiSetFeature = BindStatic<Action<string, bool, bool>>(Reflect.TryMethod(api, "SetFeature", new[] { typeof(string), typeof(bool), typeof(bool) }));
        apiClear = BindStatic<Action>(Reflect.TryMethod(api, "ClearWeather", Type.EmptyTypes));
        PropertyInfo prop = api != null ? api.GetProperty("FollowingHost", BindingFlags.Public | BindingFlags.Static) : null;
        apiFollowingHost = BindStatic<Func<bool>>(prop != null ? prop.GetGetMethod(false) : null);
        if (apiConditions == null || apiBase == null || apiClear == null)
        {
            apiConditions = null;
            log?.LogInfo("[Compatibility] NoAtmoFX has no integration API (older than 1.3.0); weather link off.");
        }
        return apiConditions != null;
    }

    private bool CallRequired(Action<float> fn, float arg, string name)
    {
        try { fn(arg); return true; }
        catch (Exception e)
        {
            log?.LogWarning("[Compatibility] NoAtmoFX " + name + " failed; weather link off: " + (e.InnerException ?? e).Message);
            apiConditions = null;
            return false;
        }
    }

    private void CallClear()
    {
        try { apiClear(); }
        catch (Exception e)
        {
            log?.LogWarning("[Compatibility] NoAtmoFX ClearWeather failed; weather link off: " + (e.InnerException ?? e).Message);
            apiConditions = null;
        }
    }

    private void CallOptional<T>(Action<T> fn, T arg, string name)
    {
        try { fn(arg); }
        catch (Exception e) { log?.LogWarning("[Compatibility] NoAtmoFX " + name + " failed: " + (e.InnerException ?? e).Message); }
    }

    private bool CallSetFeature(string feature, bool enabled, bool persist)
    {
        try { apiSetFeature(feature, enabled, persist); return true; }
        catch (Exception e)
        {
            log?.LogWarning("[Compatibility] NoAtmoFX SetFeature failed: " + (e.InnerException ?? e).Message);
            return false;
        }
    }

    private bool ReadFollowingHost()
    {
        try { return apiFollowingHost(); }
        catch (Exception ex) { ModLog.WarnOnce("CompatService.FollowingHost", ex); return false; }
    }

    private void UnlinkWeather()
    {
        if (!linkWritten) return;
        linkWritten = false;
        if (apiClear != null) CallClear();
    }

    private void Unlink()
    {
        UnlinkWeather();
        if (fogSuppressed && apiSetFeature != null)
        {
            CallSetFeature("Fog", true, false);
            fogSuppressed = false;
        }
    }

    private void LogUiPlus(BaseUnityPlugin uiPlus)
    {
        var def = new ConfigDefinition("HUD Layout", "HudStyle");
        string style = uiPlus.Config.ContainsKey(def) ? uiPlus.Config[def].BoxedValue?.ToString() ?? "Unknown" : "Unknown";
        log?.LogInfo("[Compatibility] UIPlus v" + uiPlus.Info.Metadata.Version + " detected (HudStyle=" + style +
            "); HudYielded=" + ForeignMods.HudYielded + ", HudOverlaysYielded=" + ForeignMods.HudOverlaysYielded + ".");
    }

    private static bool Get(BaseUnityPlugin plugin, string section, string key, bool fallback) =>
        plugin != null && plugin.Config.TryGetEntry(section, key, out ConfigEntry<bool> e) ? e.Value : fallback;

    private void Set<T>(BaseUnityPlugin plugin, string section, string key, T value)
    {
        if (plugin == null) return;
        if (!plugin.Config.TryGetEntry(section, key, out ConfigEntry<T> entry))
        {
            log?.LogInfo("[Compatibility] " + plugin.Info.Metadata.GUID + " has no " + section + "/" + key + "; left alone.");
            return;
        }
        if (EqualityComparer<T>.Default.Equals(entry.Value, value)) return;
        entry.Value = value;
        log?.LogInfo("[Compatibility] " + plugin.Info.Metadata.GUID + " " + section + "/" + key + " = " + value + ".");
    }

    public void ResetForScene() => nextLink = 0f;

    internal void Teardown()
    {
        Application.quitting -= Unlink;
        Unlink();
        ForeignMods.ClearYields();
        ourKeys.Clear();
        applied = null;
        pluginsLooked = false;
        cachedNoAtmo = cachedKrop = cachedField = cachedBoom = cachedShaderNvg = cachedExpansion = cachedUiPlus = null;
        settings = null;
        board = null;
        log = null;
    }
}
