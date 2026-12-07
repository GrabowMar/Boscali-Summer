using System;
using BepInEx.Configuration;
using Rewired;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

internal sealed class KeyBindControl : MonoBehaviour
{
    private static KeyCode[] keyboard;
    private ConfigEntry<KeyCode> entry;
    private AvControl control;
    private AvNote note;
    private string label;
    private bool listening;
    private int listenFrame;
    private bool awaitingMouse0Release;
    private int mouse0ReleasedFrame = -10;
    private KeyCode shown = (KeyCode)(-1);
    private int consumedFrame = -1;

    internal bool ConsumingKeyboard => listening || consumedFrame == Time.frameCount;

    public static void Add(AvFlow flow, ClientKeySetting key)
    {
        KeyBindControl bind = null;
        AvButtons row = flow.Buttons(new AvControl.Spec(key.Label, () => bind.Toggle(), icon: AvIcon.AdjustmentsHorizontal));
        bind = row.Controls[0].gameObject.AddComponent<KeyBindControl>();
        bind.entry = key.Entry;
        bind.control = row.Controls[0];
        bind.label = key.Label;
        bind.control.Help = key.Help + " Click, then press a key or mouse button. Esc keeps the current key; Delete leaves it unbound.";
        bind.note = flow.Add(new AvNote(flow.Content, AvTextRole.DataSmall));
        bind.entry.SettingChanged += bind.OnEntryChanged;
        bind.enabled = false;
        bind.Show();
    }

    public static string Name(KeyCode key) => key == KeyCode.None ? "NONE"
        : key >= KeyCode.Alpha0 && key <= KeyCode.Alpha9 ? ((int)(key - KeyCode.Alpha0)).ToString()
        : key.ToString().ToUpperInvariant();

    public static string GameActionOn(KeyCode key)
    {
        if (key == KeyCode.None) return null;
        try
        {
            Player player = GameManager.playerInput;
            if (player == null || player.controllers == null || player.controllers.maps == null) return null;
            foreach (ControllerMap map in player.controllers.maps.GetAllMaps(ControllerType.Keyboard))
            {
                if (map == null || !map.enabled) continue;
                foreach (ActionElementMap element in map.AllMaps)
                    if (element != null && element.enabled && element.keyCode == key) return element.actionDescriptiveName;
            }
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("KeyBindControl.GameActionOn", ex);
        }
        return null;
    }

    private void OnEntryChanged(object sender, EventArgs e)
    {
        if (!listening && entry != null && entry.Value != shown) Show();
    }

    private void OnDestroy()
    {
        if (entry != null) entry.SettingChanged -= OnEntryChanged;
    }

    private void Toggle()
    {
        if (awaitingMouse0Release || Time.frameCount == mouse0ReleasedFrame) return;
        consumedFrame = Time.frameCount;
        listening = !listening;
        listenFrame = Time.frameCount;
        enabled = listening || awaitingMouse0Release;
        Show();
    }

    private void OnDisable()
    {
        awaitingMouse0Release = false;
        if (listening)
        {
            listening = false;
            Show();
        }
        enabled = false;
    }

    private void Update()
    {
        if (entry == null) { enabled = false; return; }
        if (awaitingMouse0Release && !Input.GetMouseButton(0))
        {
            awaitingMouse0Release = false;
            mouse0ReleasedFrame = Time.frameCount;
        }
        if (listening && Time.frameCount != listenFrame) Listen();
        if (!listening && entry.Value != shown) Show();
        if (!listening && !awaitingMouse0Release) enabled = false;
    }

    private void Listen()
    {
        if (!Input.anyKeyDown) return;
        consumedFrame = Time.frameCount;
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            listening = false;
            if (!awaitingMouse0Release) enabled = false;
            Show();
            return;
        }
        if (Input.GetKeyDown(KeyCode.Delete)) { Bind(KeyCode.None); return; }
        keyboard ??= Keyboard();
        foreach (KeyCode key in keyboard)
            if (Input.GetKeyDown(key)) { Bind(key); return; }
    }

    private void Bind(KeyCode key)
    {
        listening = false;
        if (key == KeyCode.Mouse0) awaitingMouse0Release = true;
        entry.Value = key;
        if (!awaitingMouse0Release) enabled = false;
        Show();
    }

    private void Show()
    {
        shown = entry.Value;
        string key = Name(shown);
        control.Label = listening ? "PRESS A KEY (ESC KEEPS " + key + ")" : label + "  " + key;
        control.Latched = listening;
        string game = listening ? null : GameActionOn(shown);
        note.Set(listening ? "Esc keeps the current key; Delete leaves it unbound."
            : shown == KeyCode.None ? "Unbound: this key does nothing until you set one."
            : game != null ? key + " is also " + game.ToUpperInvariant() + " in the game's controls: a press does both. Pick another key if that gets in the way."
            : "", game != null ? AvState.Caution : AvState.Inert);
    }

    private static KeyCode[] Keyboard()
    {
        var keys = new System.Collections.Generic.List<KeyCode>();
        foreach (KeyCode key in (KeyCode[])Enum.GetValues(typeof(KeyCode)))
            if ((key > KeyCode.None && key < KeyCode.Mouse0) || (key >= KeyCode.Mouse0 && key <= KeyCode.Mouse6))
                keys.Add(key);
        return keys.ToArray();
    }
}
