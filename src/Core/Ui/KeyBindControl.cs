using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// One key binding row: click it, press a key to rebind, Delete to clear, Esc to cancel; a key that another control already
/// uses must be pressed again to share it.
/// </summary>
internal sealed class KeyBindControl : MonoBehaviour
{
    private static KeyCode[] keyboard;
    private static readonly string[] Digits = { "0", "1", "2", "3", "4", "5", "6", "7", "8", "9" };
    private static readonly Dictionary<KeyCode, string> keyNameCache = new Dictionary<KeyCode, string>(64, KeyCodeComparer.Instance);

    private sealed class KeyCodeComparer : IEqualityComparer<KeyCode>
    {
        public static readonly KeyCodeComparer Instance = new KeyCodeComparer();
        public bool Equals(KeyCode x, KeyCode y) => (int)x == (int)y;
        public int GetHashCode(KeyCode obj) => (int)obj;
    }
    private ConfigEntry<KeyCode> entry;
    private KeyBindingReview review;
    private AvButtons row;
    private AvControl control;
    private AvFrame keycap;
    private TMP_Text keyName;
    private AvNote note;
    private string label, help;
    private bool showOwners = true;
    private string pauseOwner;
    private bool listening;
    private int listenFrame;
    private KeyCode pending;
    private int consumedFrame = -1;

    internal bool ConsumingKeyboard => listening || consumedFrame == Time.frameCount;
    internal bool Shared { get; private set; }
    internal bool Unbound => entry.Value == KeyCode.None;

    public static AvButtons Add(AvFlow flow, ClientKeySetting key)
    {
        KeyBindControl bind = null;
        AvButtons row = flow.Buttons(new AvControl.Spec(key.Label, () => bind.Toggle(), AvButtonStyle.Quiet));
        row.MinHeight = 36f;
        bind = row.Controls[0].gameObject.AddComponent<KeyBindControl>();
        bind.entry = key.Entry;
        bind.row = row;
        bind.control = row.Controls[0];
        bind.label = key.Label;
        bind.help = key.Help;
        bind.control.SetLabelRole(AvTextRole.Prose);
        bind.control.GetComponentInChildren<TMP_Text>(true).alignment = TextAlignmentOptions.MidlineLeft;
        bind.keycap = AvLay.Framed(bind.control.Rect, "Keycap", default, Color.clear, Color.clear, 0f);
        RectTransform cap = bind.keycap.rectTransform;
        cap.anchorMin = cap.anchorMax = cap.pivot = new Vector2(1f, .5f);
        cap.anchoredPosition = new Vector2(-6f, 0f);
        bind.keyName = AvText.Make(cap, "Binding", AvTextRole.DataStrong, "", TextAlignmentOptions.Center);
        AvText.Fit(bind.keyName, false);
        AvLay.Fill(bind.keyName.rectTransform, 2f);
        if (flow.Ticker != null) flow.Ticker.Register(new AvRestyleHook(bind.PaintKey));
        bind.note = flow.Add(new AvNote(flow.Content, AvTextRole.ProseSmall) { CollapseEmpty = true });
        bind.review = KeyBindingReview.For(flow, key.Entry.ConfigFile);
        bind.enabled = false;
        bind.review.Register(bind);
        return row;
    }

    public static string Name(KeyCode key)
    {
        if (key == KeyCode.None) return MfdStrings.Console.None;
        if (key >= KeyCode.Alpha0 && key <= KeyCode.Alpha9) return Digits[(int)(key - KeyCode.Alpha0)];
        if (key == KeyCode.Mouse0) return MfdStrings.Chrome.KeyLmb;
        if (key == KeyCode.Mouse1) return MfdStrings.Chrome.KeyRmb;
        if (key == KeyCode.Mouse2) return MfdStrings.Chrome.KeyMmb;
        if (key >= KeyCode.Mouse3 && key <= KeyCode.Mouse6) return MfdStrings.Chrome.KeyMouseN((int)(key - KeyCode.Mouse0) + 1);
        if (key >= KeyCode.JoystickButton0 && key <= KeyCode.JoystickButton19)
            return MfdStrings.Chrome.KeyJoyButton(0, (int)(key - KeyCode.JoystickButton0) + 1);
        if (key >= KeyCode.Joystick1Button0 && key <= KeyCode.Joystick8Button19)
        {
            int offset = (int)(key - KeyCode.Joystick1Button0);
            return MfdStrings.Chrome.KeyJoyButton(offset / 20 + 1, offset % 20 + 1);
        }
        if (keyNameCache.TryGetValue(key, out string cached)) return cached;
        string upper = key.ToString().ToUpperInvariant();
        keyNameCache[key] = upper;
        return upper;
    }

    internal void SetShown(bool shown, bool showShared = false)
    {
        showOwners = showShared;
        row.SetShown(shown);
        ShowNote();
    }

    private void ShowNote() => note.SetShown(row.Shown && (listening || showOwners) && note.Text.Length != 0);

    private void PaintKey()
    {
        Color ink = pending != KeyCode.None ? AvInk.State(AvState.Caution) :
            listening ? AvInk.Select : Shared ? AvInk.State(AvState.Caution) : Unbound ? AvInk.Muted : AvInk.Ink;
        keycap.Paint(listening ? Color.Lerp(AvInk.Ground, ink, .15f) : AvInk.Ground, Color.clear);
        keycap.SetBottomBar(2f, listening || Shared ? ink : AvInk.Frame);
        keyName.color = ink;
    }

    private void Toggle()
    {
        consumedFrame = Time.frameCount;
        // Only a second click on this row assigns the primary mouse button.
        // Clicking another row or switching filters must never rebind it.
        if (listening) { Offer(KeyCode.Mouse0); return; }
        review.ResetCapture();
        pauseOwner ??= "Bind." + GetInstanceID();
        PauseKey.Hold(pauseOwner, true);
        AvInput.KeyboardGuard.Acquire();
        listening = true;
        listenFrame = Time.frameCount;
        enabled = true;
        Show();
    }

    internal void Cancel()
    {
        if (!listening) return;
        listening = false;
        pending = KeyCode.None;
        AvInput.KeyboardGuard.Release();
        PauseKey.Hold(pauseOwner, false);
        enabled = false;
        Show();
    }

    private void OnDisable() => Cancel();

    private void OnApplicationFocus(bool focused)
    {
        if (!focused) Cancel();
    }

    private void Update()
    {
        if (!listening || Time.frameCount == listenFrame || !Input.anyKeyDown) return;
        consumedFrame = Time.frameCount;
        if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.JoystickButton1)) { Cancel(); return; }
        if (Input.GetKeyDown(KeyCode.Delete)) { Offer(KeyCode.None); return; }
        keyboard ??= Keyboard();
        foreach (KeyCode key in keyboard)
            if (key != KeyCode.Mouse0 && Input.GetKeyDown(key)) { Offer(key); return; }
    }

    private void Offer(KeyCode key)
    {
        if (key != pending && key != entry.Value && review.Owners(entry, key) != null)
        {
            pending = key;
            Show();
            return;
        }
        Cancel();
        entry.Value = key;
    }

    internal void Show()
    {
        bool ctrl = review.WithCtrl(entry);
        string key = (ctrl && !Unbound ? MfdStrings.Shell.KeysCtrlPrefix : "") + Name(entry.Value);
        string owners = review.Owners(entry, entry.Value);
        Shared = owners != null;
        control.Latched = listening;
        if (pending != KeyCode.None)
        {
            string candidate = Name(pending);
            key = (ctrl ? MfdStrings.Shell.KeysCtrlPrefix : "") + candidate;
            control.Label = MfdStrings.Shell.KeysSharePrompt(label);
            string retryAction = pending == KeyCode.Mouse0 ? MfdStrings.Shell.KeysClickHereAgain : MfdStrings.Shell.KeysPressAgainToShare(candidate);
            note.Set(MfdStrings.Shell.KeysShareConfirm(review.Owners(entry, pending), retryAction), AvState.Caution);
        }
        else if (listening)
        {
            control.Label = label;
            note.Set(MfdStrings.Settings.PressAKeyEscKeeps(key) + "\n" + (ctrl ? MfdStrings.Shell.KeysCtrlAuto : "") +
                MfdStrings.Shell.KeysClearAndMouseHint, AvState.Info);
        }
        else
        {
            control.Label = label;
            note.Set(Shared ? MfdStrings.Shell.KeysSharedWith(owners) : "", Shared ? AvState.Caution : AvState.Inert);
        }
        if (AvText.Set(keyName, key))
        {
            float width = Mathf.Clamp(AvText.Width(keyName) + 22f, 76f, 168f);
            keycap.rectTransform.sizeDelta = new Vector2(width, 24f);
            control.SetLabelInsets(12f, 0f, width + 16f, 0f);
        }
        PaintKey();
        AvTip.Set(control.Rect, listening ? null : Shared ? help + "\n" + note.Text : help);
        ShowNote();
        row.Changed();
    }

    private static KeyCode[] Keyboard()
    {
        var keys = new System.Collections.Generic.List<KeyCode>();
        foreach (KeyCode key in (KeyCode[])Enum.GetValues(typeof(KeyCode)))
        {
            if ((key > KeyCode.None && key < KeyCode.Mouse0) ||
                (key >= KeyCode.Mouse0 && key <= KeyCode.Mouse6) ||
                (key >= KeyCode.JoystickButton0 && key <= KeyCode.JoystickButton19) ||
                (key >= KeyCode.Joystick1Button0 && key <= KeyCode.Joystick8Button19))
                keys.Add(key);
        }
        return keys.ToArray();
    }
}
