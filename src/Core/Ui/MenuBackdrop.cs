using NuclearOption.PhysicalHUD;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// While a ring menu is open the view behind it turns grey, darker and soft. The HUD glass is added after the game's picture effects, so
/// it is turned down to a trace that no word of the menu has to fight; the game's flat panels, such as the map, fade.
/// </summary>
internal static class MenuBackdrop
{
    private const float Saturation = -80f, Exposure = -1.1f, FlatAlpha = 0.2f, Core = 0.035f, Glow = 0.09f;

    private static object owner;
    private static GameObject holder;
    private static VolumeProfile profile;
    private static Volume volume;
    private static CanvasGroup flat;
    private static PhysicalHUDRoot glass;
    private static float core, glow;

    /// <summary>How far the view has stepped back, 0 to 1.</summary>
    public static float Amount { get; private set; }

    /// <summary>What is left of a flat panel of the HUD.</summary>
    public static float Left => 1f - (1f - FlatAlpha) * Amount;

    /// <summary>A menu says every frame how far it is open; the last one that was open also closes the view again.</summary>
    public static void Set(object menu, float amount)
    {
        if (amount > 0f) owner = menu;
        else if (owner != menu) return;
        else owner = null;
        Amount = Mathf.Clamp01(amount);
        Flat();
        Glass();
        if (Amount > 0f && Build()) volume.weight = Amount;
        else if (Amount <= 0f) Release();
    }

    private static void Flat()
    {
        FlightHud hud = SceneSingleton<FlightHud>.i;
        if (flat == null && Amount > 0f && hud != null && hud.canvas != null && !hud.canvas.TryGetComponent(out flat)) flat = hud.canvas.gameObject.AddComponent<CanvasGroup>();
        if (flat != null) flat.alpha = Left;
    }

    private static void Glass()
    {
        PhysicalHUDRoot now = SceneSingleton<PhysicalHUDRoot>.i;
        if (glass == null && Amount > 0f && now != null)
        {
            glass = now;
            core = now.unifiedCoreIntensity;
            glow = now.unifiedGlowIntensity;
        }
        if (glass == null) return;
        glass.unifiedCoreIntensity = core * Mathf.Lerp(1f, Core, Amount);
        glass.unifiedGlowIntensity = glow * Mathf.Lerp(1f, Glow, Amount);
    }

    private static bool Build()
    {
        if (holder != null) return true;
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        if (level == null || level.PostProcessing == null) return false;
        holder = new GameObject("BoscaliSummer.MenuBackdrop") { layer = level.PostProcessing.gameObject.layer };
        profile = ScriptableObject.CreateInstance<VolumeProfile>();
        ColorAdjustments color = profile.Add<ColorAdjustments>();
        color.saturation.Override(Saturation);
        color.postExposure.Override(Exposure);
        DepthOfField blur = profile.Add<DepthOfField>();
        blur.mode.Override(DepthOfFieldMode.Gaussian);
        blur.gaussianStart.Override(0f);
        blur.gaussianEnd.Override(0.01f);
        blur.gaussianMaxRadius.Override(1.5f);
        volume = holder.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = 60f;
        volume.sharedProfile = profile;
        return true;
    }

    private static void Release()
    {
        if (holder != null) Object.Destroy(holder);
        if (profile != null) Object.Destroy(profile);
        holder = null;
        profile = null;
        volume = null;
        flat = null;
        glass = null;
    }
}
