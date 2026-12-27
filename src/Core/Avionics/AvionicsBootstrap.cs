using System;
using NuclearOption.UIStyleSystem;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Avionics;

/// <summary>
/// Thin Boscali Core binder connecting <see cref="AssetStore"/>, <see cref="ThemeManager"/>, <see cref="MFDScreen"/>,
/// <see cref="Rewired.ReInput"/>, and <see cref="DynamicMap"/>/<see cref="CommandOverlayState.MapProjection"/>
/// into the zero-game-coupled <c>AvionicsLib</c> host hooks.
/// </summary>
internal static class AvionicsBootstrap
{
    private static readonly TacticalMapProjector ReliefProjector = CommandOverlayState.MapProjection.TryProject;
    private static bool providersInstalled;

    public static void InstallProviders()
    {
        if (providersInstalled) return;
        providersInstalled = true;

        AvStyleHost.TextAssetProvider = name => AssetStore.Text(name);
        AvStyleHost.TabCaptionResolver = MfdStrings.TabCaption;
        AvStyleHost.SectionToggleTipResolver = MfdStrings.Avionics.SectionToggleTip;
        AvStyleHost.OnWordResolver = () => MfdStrings.Console.On;
        AvStyleHost.OffWordResolver = () => MfdStrings.Console.Off;
        AvStyleHost.NavPromptResolver = key => key switch
        {
            "move" => MfdStrings.Chrome.NavPromptMove,
            "select" => MfdStrings.Chrome.NavPromptSelect,
            "back" => MfdStrings.Chrome.NavPromptBack,
            "page" => MfdStrings.Chrome.NavPromptPage,
            "tab" => MfdStrings.Chrome.NavPromptTab,
            "adjust" => MfdStrings.Chrome.NavPromptAdjust,
            "scroll" => MfdStrings.Chrome.NavPromptScroll,
            "fly" => MfdStrings.Chrome.NavPromptFly,
            "station" => MfdStrings.Chrome.NavPromptStation,
            "fold" => MfdStrings.Chrome.NavPromptFold,
            _ => key,
        };
        AvStyleHost.DeviceLabelResolver = dev => dev switch
        {
            AvInputDevice.Gamepad => MfdStrings.Chrome.DeviceGamepad,
            AvInputDevice.Hotas => MfdStrings.Chrome.DeviceHotas,
            _ => MfdStrings.Chrome.DeviceKbm,
        };
        AvFocusNav.InputSampler = AvionicsInputDriver.Sample;
        MapPicker.DefaultPromptResolver = () => MfdStrings.Console.ArmedClickMap;
        AirfieldLook.WhyResolver = MfdStrings.Avionics.AirfieldUseWhy;
        AvBundle.BundleProvider = AssetStore.Bundle;
        AvBundle.BytesProvider = AssetStore.Bytes;
        AvTextures.BytesProvider = AssetStore.Bytes;
        AvTheme.ReadLiveTheme = TryReadLiveTheme;
        AvType.FallbackFontProvider = ResolveFallbackFont;
        AvInput.KeyboardGuard.ReadKeyboardEnabled = ReadKeyboardEnabled;
        AvInput.KeyboardGuard.WriteKeyboardEnabled = WriteKeyboardEnabled;
        TacticalMapHost.ReadViewport = TryReadMapViewport;
    }

    public static void Configure(string bepInExConfigDir, Action<string> info, Action<string> warning)
    {
        InstallProviders();
        AvStyleHost.Configure(bepInExConfigDir, info, warning);
        AvBundle.Load(info);
    }

    private static bool TryReadLiveTheme(
        out object themeKey,
        out Color accent,
        out Color friendly,
        out Color warning,
        out Color alert,
        out Color hostile,
        out Color neutral,
        out Color selected)
    {
        ThemeGroup active = ThemeManager.Active;
        ColorTheme theme = active != null ? active.ColorTheme : null;
        if (theme == null)
        {
            themeKey = null;
            accent = friendly = warning = alert = hostile = neutral = selected = default;
            return false;
        }

        themeKey = theme;
        accent = theme.AllClear;
        friendly = theme.MapIconFriendly;
        warning = theme.Warning;
        alert = theme.Alert;
        hostile = theme.HudUnitHostile;
        neutral = theme.HudUnitNeutral;
        selected = theme.HudUnitSelected;
        return true;
    }

    private static TMP_FontAsset ResolveFallbackFont()
    {
        MFDScreen screen = UnityEngine.Object.FindFirstObjectByType<MFDScreen>();
        return screen != null && screen.label != null ? screen.label.font : null;
    }

    private static bool? ReadKeyboardEnabled()
    {
        if (!Rewired.ReInput.isReady || Rewired.ReInput.controllers == null) return null;
        Rewired.Keyboard keyboard = Rewired.ReInput.controllers.Keyboard;
        return keyboard != null ? keyboard.enabled : null;
    }

    private static void WriteKeyboardEnabled(bool enabled)
    {
        if (!Rewired.ReInput.isReady || Rewired.ReInput.controllers == null) return;
        Rewired.Keyboard keyboard = Rewired.ReInput.controllers.Keyboard;
        if (keyboard != null) keyboard.enabled = enabled;
    }

    private static bool TryReadMapViewport(out TacticalMapViewport viewport)
    {
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null || map.mapImage == null)
        {
            viewport = default;
            return false;
        }

        RectTransform mapImage = map.mapImage.transform as RectTransform;
        if (mapImage == null)
        {
            viewport = default;
            return false;
        }

        bool projActive = CommandOverlayState.MapProjection.IsActive;
        viewport = new TacticalMapViewport(
            mapImage,
            map.mapDisplayFactor,
            DynamicMap.mapMaximized,
            projActive,
            projActive ? CommandOverlayState.MapProjection.Revision : 0,
            CommandOverlayState.MapProjection.ReliefMode,
            ReliefProjector,
            CommandOverlayState.MapProjection.TheaterVectorHost,
            CommandOverlayState.MapProjection.HostsRevision);
        return true;
    }
}
