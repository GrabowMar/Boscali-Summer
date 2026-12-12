using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using Rewired;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

// A single snapshot for the controls on one card. The mission prompt only displays
// a subset of the keys, but a change there must still check the full pilot board.
internal sealed class KeyBindingReview : MonoBehaviour
{
    private enum View { All, Shared, Unbound }

    private readonly List<KeyBindControl> rows = new();
    private readonly Dictionary<KeyCode, List<string>> game = new();
    private readonly List<ConfigEntry<KeyboardShortcut>> shortcuts = new();
    private ConfigFile file;
    private ConfigEntry<bool> weatherCtrl;
    private AvConsole console;
    private IReadOnlyList<ClientKeySetting> keys;
    private AvSegmented strip;
    private AvNote status;
    private View view;
    private bool gameReady;

    public static void AddList(AvFlow flow, IReadOnlyList<ClientKeySetting> keys)
    {
        var review = For(flow, keys[0].Entry.ConfigFile);
        review.keys = keys;
        review.strip = flow.Add(AvSegmented.Strip(flow.Content, new[] { "ALL", "SHARED", "UNBOUND" },
            () => (int)review.view, review.Select));
        review.status = flow.Add(new AvNote(flow.Content) { CollapseEmpty = true });
        AvTip.Set(review.strip.Options[1].Rect, "Show keys assigned to more than one action.");
        AvTip.Set(review.strip.Options[2].Rect, "Show actions without a key.");
        foreach (ClientKeySetting key in keys) KeyBindControl.Add(flow, key);
        review.Refresh();
    }

    internal static KeyBindingReview For(AvFlow flow, ConfigFile file)
    {
        var review = flow.Content.GetComponent<KeyBindingReview>();
        if (review != null) return review;
        review = flow.Content.gameObject.AddComponent<KeyBindingReview>();
        review.file = file;
        file.TryGetEntry("Weather", "ConsoleKeyRequiresCtrl", out review.weatherCtrl);
        review.keys = ClientSettingsBoard.Live?.Keys;
        review.console = flow.Ticker != null ? flow.Ticker.Console : null;
        foreach (var pair in file)
            if (pair.Value is ConfigEntry<KeyboardShortcut> shortcut) review.shortcuts.Add(shortcut);
        if (review.isActiveAndEnabled) review.Watch();
        return review;
    }

    private void OnEnable()
    {
        if (file != null) Watch();
    }

    private void Watch()
    {
        file.SettingChanged += Changed;
        if (console != null) console.PageChanged += PageChanged;
        ReadGame();
        Refresh();
    }

    private void OnDisable()
    {
        if (file != null) file.SettingChanged -= Changed;
        if (console != null) console.PageChanged -= PageChanged;
    }

    // AvConsole can switch pages by disabling a Canvas, leaving this component active.
    private void PageChanged(int page)
    {
        foreach (KeyBindControl row in rows) row.Cancel();
    }

    private void Changed(object sender, SettingChangedEventArgs args)
    {
        if (args.ChangedSetting is ConfigEntry<KeyCode> or ConfigEntry<KeyboardShortcut> ||
            args.ChangedSetting == weatherCtrl) Refresh();
    }

    internal void Register(KeyBindControl row)
    {
        rows.Add(row);
        row.Show();
    }

    internal void ResetCapture()
    {
        foreach (KeyBindControl row in rows) row.Cancel();
        ReadGame();
    }

    private void Select(int index)
    {
        view = (View)index;
        ResetCapture();
        Refresh();
    }

    private void Refresh()
    {
        int shared = 0, unbound = 0;
        foreach (KeyBindControl row in rows)
        {
            row.Show();
            if (row.Shared) shared++;
            if (row.Unbound) unbound++;
            row.SetShown(view == View.All || (view == View.Shared ? row.Shared : row.Unbound), view == View.Shared);
        }
        if (strip == null) return;
        strip.Options[0].Label = "ALL  " + rows.Count;
        strip.Options[1].Label = "SHARED  " + shared;
        strip.Options[2].Label = "UNBOUND  " + unbound;
        strip.Changed();
        string hint = view == View.Unbound && unbound == 0 ? "All controls have a key."
            : view == View.Shared && shared == 0 ? "No shared keys found."
            : "";
        if (!gameReady) hint = "Game controls unavailable. Checking Boscali keys only.";
        status.Set(hint, gameReady ? AvState.Inert : AvState.Caution);
    }

    internal string Owners(ConfigEntry<KeyCode> own, KeyCode key)
    {
        if (key == KeyCode.None) return null;
        var names = new List<string>();
        if (keys != null)
            foreach (ClientKeySetting other in keys)
                if (other.Entry != own && other.Entry.Value == key && Overlap(own.Definition, other.Entry.Definition))
                    names.Add(WithCtrl(other.Entry) ? other.Label + " (CTRL)" : other.Label);
        foreach (var shortcut in shortcuts)
        {
            if (shortcut.Value.MainKey != key) continue;
            if (ExcludesModifiers(own.Definition) && RequiresModifier(shortcut.Value)) continue;
            names.Add(shortcut.Definition.Section + " / " + shortcut.Definition.Key + " (" + shortcut.Value + ")");
        }
        if (game.TryGetValue(key, out var actions)) names.Add("GAME  " + string.Join(" / ", actions));
        return names.Count == 0 ? null : string.Join("  ·  ", names);
    }

    internal bool WithCtrl(ConfigEntry<KeyCode> entry) => weatherCtrl?.Value == true && WeatherKey(entry.Definition);

    private static bool WeatherKey(ConfigDefinition key) => key.Section == "Weather" && key.Key == "ConsoleKey";

    // ForeignMods.KeyDown ignores Ctrl and Alt chords for these commands.
    private static bool ExcludesModifiers(ConfigDefinition key) =>
        key.Key is "MarkCameraKey" or "TargetPresetKey1" or "TargetPresetKey2" or "TargetPresetKey3";

    private static bool RequiresModifier(KeyboardShortcut shortcut)
    {
        foreach (KeyCode modifier in shortcut.Modifiers)
            if (modifier is KeyCode.LeftControl or KeyCode.RightControl or KeyCode.LeftAlt or KeyCode.RightAlt) return true;
        return false;
    }

    private bool Overlap(ConfigDefinition a, ConfigDefinition b)
    {
        if (weatherCtrl?.Value == true &&
            (WeatherKey(a) && ExcludesModifiers(b) || WeatherKey(b) && ExcludesModifiers(a))) return false;
        // Drawing requires the expanded map. Drone return is also available on it.
        static bool MapOnly(ConfigDefinition k) => k.Section == "Comms" && k.Key == "DrawHoldKey";
        static bool MapClosed(ConfigDefinition k) => k.Key is "MapHoldKey" or "AceRadialKey" ||
            k.Section == "DroneControls" && k.Key != "Release";
        return !(MapOnly(a) && MapClosed(b) || MapOnly(b) && MapClosed(a));
    }

    private void ReadGame()
    {
        game.Clear();
        gameReady = false;
        try
        {
            Player player = GameManager.playerInput;
            if (player == null || player.controllers == null || player.controllers.maps == null) return;
            ReadMaps(player, ControllerType.Keyboard);
            ReadMaps(player, ControllerType.Mouse);
            gameReady = true;
        }
        catch (Exception ex)
        {
            game.Clear();
            ModLog.WarnOnce("KeyBindingReview.ReadGame", ex);
        }
    }

    private void ReadMaps(Player player, ControllerType device)
    {
        foreach (ControllerMap map in player.controllers.maps.GetAllMaps(device))
        {
            if (map == null || !map.enabled) continue;
            foreach (ActionElementMap element in map.AllMaps)
            {
                if (element == null || !element.enabled) continue;
                KeyCode key;
                if (device == ControllerType.Mouse)
                {
                    // Rewired's first three mouse elements are axes.
                    int button = element.elementIdentifierId - 3;
                    if (element.elementType != ControllerElementType.Button || button < 0 || button > 6) continue;
                    key = KeyCode.Mouse0 + button;
                }
                else key = element.keyCode;
                string action = element.actionDescriptiveName;
                if (key == KeyCode.None || string.IsNullOrEmpty(action)) continue;
                if (!game.TryGetValue(key, out var actions)) game[key] = actions = new List<string>();
                if (!actions.Contains(action)) actions.Add(action);
            }
        }
    }
}
