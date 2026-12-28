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
    private CompatibilitySettings settings;
    private ManualLogSource log;
    private (bool, bool, bool)? applied;
    private bool pluginsLooked;
    private BaseUnityPlugin cachedUiPlus;

    internal void Configure(CompatibilitySettings compat, ManualLogSource logger)
    {
        settings = compat;
        log = logger;
    }

    private void EnsurePlugins()
    {
        if (pluginsLooked) return;
        pluginsLooked = true;
        cachedUiPlus = ForeignMods.Find(ForeignMods.UiPlus);
    }

    internal void Poll()
    {
        if (settings == null) return;
        EnsurePlugins();

        BaseUnityPlugin uiPlus = settings.UiPlusLink.Value && cachedUiPlus != null ? cachedUiPlus : null;
        ForeignMods.HudYielded = uiPlus != null && settings.UiPlusHud.Value;
        ForeignMods.HudOverlaysYielded = uiPlus != null && settings.UiPlusExtraOverlays.Value;

        var picture = (uiPlus != null, settings.UiPlusHud.Value, settings.UiPlusExtraOverlays.Value);
        if (picture != applied)
        {
            applied = picture;
            if (uiPlus != null) LogUiPlus(uiPlus);
        }
    }

    private void LogUiPlus(BaseUnityPlugin uiPlus)
    {
        var def = new ConfigDefinition("HUD Layout", "HudStyle");
        string style = uiPlus.Config.ContainsKey(def) ? uiPlus.Config[def].BoxedValue?.ToString() ?? "Unknown" : "Unknown";
        log?.LogInfo("[Compatibility] UIPlus v" + uiPlus.Info.Metadata.Version + " detected (HudStyle=" + style +
            "); HudYielded=" + ForeignMods.HudYielded + ", HudOverlaysYielded=" + ForeignMods.HudOverlaysYielded + ".");
    }

    public void ResetForScene() { }

    internal void Teardown()
    {
        ForeignMods.ClearYields();
        applied = null;
        pluginsLooked = false;
        cachedUiPlus = null;
        settings = null;
        log = null;
    }
}
