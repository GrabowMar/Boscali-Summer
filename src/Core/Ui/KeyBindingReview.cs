using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using Rewired;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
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
    private KeyFilterHeader header;
    private AvNote status;
    private View view;
    private bool gameReady;

    public static void AddList(AvFlow flow, IReadOnlyList<ClientKeySetting> keys)
    {
        var review = For(flow, keys[0].Entry.ConfigFile);
        review.keys = keys;
        review.header = flow.Add(new KeyFilterHeader(flow.Content, MfdStrings.Settings.Keys, review.Select));
        review.status = flow.Add(new AvNote(flow.Content) { CollapseEmpty = true });
        AvTip.Set(review.header.Chips[1].Rect, MfdStrings.Shell.KeysSharedTip);
        AvTip.Set(review.header.Chips[2].Rect, MfdStrings.Shell.KeysUnboundTip);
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
        if (header == null) return;
        header.UpdateCounts((int)view, rows.Count, shared, unbound);
        string hint = view == View.Unbound && unbound == 0 ? MfdStrings.Shell.KeysAllBound
            : view == View.Shared && shared == 0 ? MfdStrings.Shell.KeysNoShared
            : "";
        if (!gameReady) hint = MfdStrings.Shell.KeysGameUnavailable;
        status.Set(hint, gameReady ? AvState.Inert : AvState.Caution);
    }

    internal string Owners(ConfigEntry<KeyCode> own, KeyCode key)
    {
        if (key == KeyCode.None) return null;
        var names = new List<string>();
        if (keys != null)
            foreach (ClientKeySetting other in keys)
                if (other.Entry != own && other.Entry.Value == key && Overlap(own.Definition, other.Entry.Definition))
                    names.Add(WithCtrl(other.Entry) ? other.Label + MfdStrings.Shell.KeysCtrlSuffix : other.Label);
        foreach (var shortcut in shortcuts)
        {
            if (shortcut.Value.MainKey != key) continue;
            if (ExcludesModifiers(own.Definition) && RequiresModifier(shortcut.Value)) continue;
            names.Add(shortcut.Definition.Section + " / " + shortcut.Definition.Key + " (" + shortcut.Value + ")");
        }
        if (game.TryGetValue(key, out var actions)) names.Add(MfdStrings.Shell.KeysGameOwners(string.Join(" / ", actions)));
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
            ReadMaps(player, ControllerType.Joystick);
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
                else if (device == ControllerType.Joystick)
                {
                    if (element.elementType != ControllerElementType.Button) continue;
                    int btn = element.elementIdentifierId;
                    if (btn < 0 || btn >= 20) continue;
                    key = KeyCode.JoystickButton0 + btn;
                }
                else key = element.keyCode;
                string action = element.actionDescriptiveName;
                if (key == KeyCode.None || string.IsNullOrEmpty(action)) continue;
                if (!game.TryGetValue(key, out var actions)) game[key] = actions = new List<string>();
                if (!actions.Contains(action)) actions.Add(action);
            }
        }
    }

    private sealed class KeyFilterHeader : AvPart
    {
        private const float TopPad = 6f, HeaderH = 26f, ChipH = 22f, ChipGap = 4f;
        private readonly TMP_Text icon, title;
        private readonly Image rule, cap;
        public readonly AvControl[] Chips = new AvControl[3];
        private float placedW = -1f, placedH;

        public KeyFilterHeader(RectTransform parent, string titleText, Action<int> onPick)
        {
            Rect = AvLay.Child(parent, "KeysHeader");
            icon = AvIcons.Make(Rect, AvIcon.Keyboard, 16f, Color.white);
            title = AvText.Make(Rect, "Title", AvTextRole.Head, titleText, TextAlignmentOptions.MidlineLeft);
            AvText.Fit(title, false);
            rule = AvLay.Solid(Rect, "Rule", Color.clear);
            cap = AvLay.Solid(Rect, "Cap", Color.clear);
            string[] names = { MfdStrings.Shell.KeysFilterAll, MfdStrings.Shell.KeysFilterShared, MfdStrings.Shell.KeysFilterUnbound };
            for (int i = 0; i < Chips.Length; i++)
            {
                int idx = i;
                Chips[i] = AvControl.Make(Rect, new AvControl.Spec(names[i], () => onPick(idx), AvButtonStyle.Quiet));
                Chips[i].SingleLine();
            }
            Restyle();
        }

        public void UpdateCounts(int active, int all, int shared, int unbound)
        {
            Chips[0].Label = MfdStrings.Shell.KeysFilterCount(MfdStrings.Shell.KeysFilterAll, all);
            Chips[1].Label = MfdStrings.Shell.KeysFilterCount(MfdStrings.Shell.KeysFilterShared, shared);
            Chips[2].Label = MfdStrings.Shell.KeysFilterCount(MfdStrings.Shell.KeysFilterUnbound, unbound);
            for (int i = 0; i < Chips.Length; i++) Chips[i].Latched = i == active;
            if (placedW > 0f) Arrange();
            Changed();
        }

        private float ChipWidth(AvControl c) => Mathf.Max(52f, c.PreferredWidth + 4f);

        private float StripWidth()
        {
            float w = 0f;
            for (int i = 0; i < Chips.Length; i++) w += ChipWidth(Chips[i]) + (i > 0 ? ChipGap : 0f);
            return w;
        }

        private bool Stacks(float width) => 24f + AvText.Width(title) + 12f + StripWidth() > width;

        public override float Measure(float width) => TopPad + HeaderH + (Stacks(width) ? ChipH + 6f : 0f);

        public override void Place(AvSlot s)
        {
            base.Place(s);
            placedW = s.W;
            placedH = s.H;
            Arrange();
        }

        private void Arrange()
        {
            if (placedW <= 0f) return;
            bool stack = Stacks(placedW);
            AvLay.Place(icon.rectTransform, 1f, TopPad + 4f, 16f, 16f);
            float stripW = StripWidth();
            float titleW = stack ? Mathf.Max(20f, placedW - 24f) : Mathf.Max(20f, placedW - 24f - stripW - 8f);
            AvLay.Place(title.rectTransform, 24f, TopPad, titleW, HeaderH - 2f);
            float chipY = stack ? TopPad + HeaderH : TopPad + (HeaderH - ChipH) * 0.5f - 1f;
            float x = stack ? 0f : placedW - stripW;
            for (int i = 0; i < Chips.Length; i++)
            {
                float cw = ChipWidth(Chips[i]);
                AvLay.Place(Chips[i].Rect, x, chipY, cw, ChipH);
                x += cw + ChipGap;
            }
            AvLay.Place(rule.rectTransform, 0f, placedH - 1f, placedW, 1f);
            AvLay.Place(cap.rectTransform, 0f, placedH - 2f, 28f, 2f);
        }

        public override void Restyle()
        {
            title.color = AvStyleHost.FuiInk("section-title", AvTheme.TextPrimary);
            icon.color = AvStyleHost.FuiInk("section-icon", AvTheme.Dim);
            rule.color = AvInk.Hairline;
            cap.color = AvInk.Select;
            for (int i = 0; i < Chips.Length; i++) Chips[i].Restyle();
        }
    }
}
