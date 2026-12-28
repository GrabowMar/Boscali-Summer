using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using NuclearOption.MissionEditorScripts;
using Rewired;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>A first step of the HELP page. Key is the live binding, null when the step needs no key.</summary>
internal readonly struct FirstStep
{
    public readonly int Bit;
    public readonly string Key, Do;
    public FirstStep(int bit, string key, string act) { Bit = bit; Key = key; Do = act; }
}

/// <summary>New-player help: the key list on the flight HUD and the progress of the HELP page's first steps.
/// Features are read through Core: their key rows on the settings board and their Core.State bindings.</summary>
internal sealed class KeyHints : MonoBehaviour, ISceneService
{
    private const float TickSeconds = 0.5f, NamesSeconds = 5f, RowPt = NativeType.Body, RowStep = 22f;
    private const string RadialAction = "Radial Menu", MapAction = "Map";
    private const int Menu = 0, QuickMap = 1, Map = 2, Panel = 3, Wingman = 4, Autopilot = 5, Support = 6, Mark = 7, TakeControl = 8;

    private static readonly string[] Panels =
    {
        MfdSlots.Wmc, MfdSlots.Ops, MfdSlots.Sqd, MfdSlots.Str, MfdSlots.Rad, MfdSlots.Comms, MfdSlots.Weather, MfdSlots.Drones,
    };

    internal static KeyHints Live { get; private set; }

    private SettingsRegistry registry;
    private ClientSettingsBoard board;
    private ConfigEntry<KeyHintMode> mode;
    private ConfigEntry<float> flownSaved;
    private ConfigEntry<int> done;
    private ConfigEntry<KeyCode> dismiss;

    private readonly List<KeyHint> candidates = new List<KeyHint>(12), rows = new List<KeyHint>(KeyHintRules.MaxRows);
    private float flown, nextTick, lastTick, nextNames;
    private bool unsaved;
    private KeyCode menuKey, supportKey;
    private bool padMenu, flying, visible, gameHud;

    private RectTransform panel;
    private CanvasGroup group;
    private TextMeshProUGUI head, keys, texts;
    private string drawnKeys, drawnTexts;

    internal void Configure(SettingsRegistry settings, ClientSettingsBoard clientBoard)
    {
        Live = this;
        registry = settings;
        board = clientBoard;
        mode = settings.File.Bind("KeyHints", "Mode", KeyHintMode.Auto,
            "Key list on the flight HUD. Auto shows it for your first ten minutes of flying, On always, Off never.");
        flownSaved = settings.File.Bind("KeyHints", "FlownSeconds", 0f,
            "Seconds flown with the Auto key hints so far. Set to 0 to see them again.");
        done = settings.File.Bind("KeyHints", "StepsDone", 0, "First steps of the HELP page already done (bit mask).");
        dismiss = settings.File.Bind("Keys", "KeyHintsDismissKey", KeyCode.F11,
            "Press while the HUD key list shows to turn it off. None disables the key.");
        clientBoard.AddKey(MfdStrings.Shell.HideKeyHintsLabel, MfdStrings.Shell.HideKeyHintsHelp, dismiss, false);
        flown = flownSaved.Value;
        AvFocusNav.DeviceChanged += OnDeviceChanged;
        clientBoard.Add(new ClientSettingChoice("FLIGHT AIDS", MfdStrings.Shell.KeyHintsChoiceLabel,
            MfdStrings.Shell.KeyHintsChoiceHelp,
            mode, new[] { MfdStrings.Shell.KeyHintsModeAuto, MfdStrings.Shell.KeyHintsModeOn, MfdStrings.Shell.KeyHintsModeOff }, null, tab: SettingsTab.Hud));
    }

    internal KeyHintMode Mode { get => mode.Value; set { mode.Value = value; nextTick = 0f; } }
    internal float Flown { get => flown; set { flown = value; flownSaved.Value = value; nextTick = 0f; } }
    internal bool Visible => visible;
    internal IReadOnlyList<KeyHint> Rows => rows;
    internal bool Wanted => KeyHintRules.Alpha(mode.Value, flown) > 0f;
    internal void Toggle() => Mode = KeyHintRules.Toggle(mode.Value, flown);
    internal bool IsDone(int bit) => (done.Value & (1 << bit)) != 0;

    private void Complete(int bit)
    {
        if (!IsDone(bit)) Keep(done, done.Value | 1 << bit);
    }

    public void ResetForScene()
    {
        visible = flying = false;
        Save();
    }

    private void OnDeviceChanged(AvInputDevice _) => nextNames = 0f;

    private void OnDestroy()
    {
        AvFocusNav.DeviceChanged -= OnDeviceChanged;
        Save();
        if (panel != null) Destroy(panel.gameObject);
        if (Live == this) Live = null;
    }

    // Writing the settings file stops the game for 30 ms, so the flight only marks it: Save writes it on the next pause, change of scene or exit.
    private void Keep<T>(ConfigEntry<T> entry, T value)
    {
        ConfigFile file = entry.ConfigFile;
        bool save = file.SaveOnConfigSet;
        file.SaveOnConfigSet = false;
        try { entry.Value = value; }
        finally { file.SaveOnConfigSet = save; }
        unsaved = true;
    }

    private void Save()
    {
        if (flownSaved == null) return;
        if (flownSaved.Value != flown) Keep(flownSaved, flown);
        if (unsaved) flownSaved.ConfigFile.Save();
        unsaved = false;
    }

    private void Update()
    {
        if (mode == null) return;
        if (flying) WatchKeys();
        float now = Time.unscaledTime;
        if (now >= nextTick)
        {
            nextTick = now + TickSeconds;
            Tick(Mathf.Clamp(now - lastTick, 0f, 1f));
            lastTick = now;
        }
        bool show = panel != null && flying && !gameHud && rows.Count > 0 && Wanted && CockpitOverlayGate.Open() &&
            !MapTool.QuickMapActive && !UnitControlState.IsPossessing;
        if (panel != null && panel.gameObject.activeSelf != show) panel.gameObject.SetActive(show);
        visible = show;
    }

    // Key taps are too short for the slow tick. Only steps still open and a shown list are watched.
    private void WatchKeys()
    {
        if (GameplayUI.GameIsPaused || InputFieldChecker.InsideInputField) return;
        if (!IsDone(Menu) && (menuKey != KeyCode.None && Input.GetKeyDown(menuKey) ||
            padMenu && GameManager.playerInput != null && GameManager.playerInput.GetButtonDown(RadialAction))) Complete(Menu);
        if (!IsDone(Support) && supportKey != KeyCode.None && Input.GetKeyDown(supportKey)) Complete(Support);
        if (visible && dismiss.Value != KeyCode.None && Input.GetKeyDown(dismiss.Value)) Mode = KeyHintMode.Off;
    }

    private void Tick(float elapsed)
    {
        flying = !Application.isBatchMode && GameManager.GetLocalAircraft(out Aircraft aircraft) && aircraft != null && !aircraft.disabled;
        gameHud = TacBoardState.Look == 0; // MOD HUD set to GAME: nothing of the mod's on the glass
        // Looking all the bindings up makes 60 KB of garbage, so not on every tick.
        bool names = Time.unscaledTime >= nextNames;
        if (names)
        {
            nextNames = Time.unscaledTime + NamesSeconds;
            menuKey = ModKey("AceRadialKey");
            supportKey = ModKey("CallKey");
            padMenu = menuKey == KeyCode.None && PadMenu() != null;
        }

        if (flying && !GameplayUI.GameIsPaused && flown < KeyHintRules.AutoSeconds)
        {
            flown = Mathf.Min(KeyHintRules.AutoSeconds, flown + elapsed);
        }
        if (GameplayUI.GameIsPaused) Save();
        WatchState();
        if (flying && Wanted && HudLayer.Ensure()) Draw(names);
    }

    private void WatchState()
    {
        if (MapTool.QuickMapActive) Complete(QuickMap);
        if (DynamicMap.mapMaximized) Complete(Map);
        if (UnitControlState.IsPossessing) Complete(TakeControl);
        if (WingRosterState.WingOrders.Available && WingRosterState.WingOrders.Members > 0) Complete(Wingman);
        if (CockpitState.Autopilot.Engaged || CockpitState.Autopilot.LandingEngaged) Complete(Autopilot);
        if (CockpitState.Markpoint.Active) Complete(Mark);
        if (!DynamicMap.mapMaximized || IsDone(Panel)) return;
        for (int i = 0; i < Panels.Length; i++)
        {
            MfdPage page = MfdPages.Find(Panels[i]);
            if (page != null && page.Visible) { Complete(Panel); break; }
        }
    }

    // ---- bindings ----

    private KeyCode ModKey(string configKey)
    {
        IReadOnlyList<ClientKeySetting> list = board.Keys;
        for (int i = 0; i < list.Count; i++)
            if (list[i].Entry.Definition.Key == configKey) return list[i].Entry.Value;
        return KeyCode.None;
    }

    private string ModName(string configKey)
    {
        KeyCode key = ModKey(configKey);
        return key == KeyCode.None ? null : KeyBindControl.Name(key);
    }

    private string Shortcut(string configKey)
    {
        if (!registry.TryGet("Keys", configKey, out ConfigEntry<KeyboardShortcut> entry) || entry.Value.MainKey == KeyCode.None) return null;
        string name = KeyBindControl.Name(entry.Value.MainKey);
        foreach (KeyCode modifier in entry.Value.Modifiers) name = KeyBindControl.Name(modifier) + "+" + name;
        return name;
    }

    /// <summary>The game action's binding, prioritizing the currently active input device family.</summary>
    private static string Game(string action)
    {
        Player player = GameManager.playerInput;
        if (player == null) return null;
        bool padActive = AvFocusNav.ActiveDevice != AvInputDevice.KeyboardMouse;
        ControllerType first = padActive ? ControllerType.Joystick : ControllerType.Keyboard;
        ControllerType second = padActive ? ControllerType.Keyboard : ControllerType.Mouse;
        ControllerType third = padActive ? ControllerType.Mouse : ControllerType.Joystick;
        for (int pass = 0; pass < 3; pass++)
        {
            ControllerType type = pass == 0 ? first : pass == 1 ? second : third;
            ActionElementMap map = player.controllers.maps.GetFirstElementMapWithAction(type, action, false);
            if (map != null)
                return (type == ControllerType.Joystick ? MfdStrings.Shell.JoyPrefix(map.elementIdentifierName.ToUpperInvariant())
                    : type == ControllerType.Mouse ? MfdStrings.Shell.MousePrefix(map.elementIdentifierName.ToUpperInvariant())
                    : map.elementIdentifierName.ToUpperInvariant());
        }
        return null;
    }

    // The game's wheel button opens the mod menu only while the cockpit setting says so.
    private string PadMenu() =>
        registry.TryGet("Autopilot", "InteractionMenuOnRadialBinding", out ConfigEntry<bool> on) && on.Value &&
        CockpitState.Autopilot.Available ? Game(RadialAction) : null;

    private string MenuName() => ModName("AceRadialKey") ?? PadMenu();

    private string WingName()
    {
        if (!WingRosterState.WingOrders.Available) return null;
        string key = Shortcut("WingKey");
        if (key != null) return key;
        if (!registry.TryGet("Hotas", "WingKey", out ConfigEntry<string> stick)) return null;
        string text = stick.Value ?? "";
        return int.TryParse(text.Substring(text.LastIndexOf(':') + 1), out int button) ? MfdStrings.Shell.JoyButton(button) : null;
    }

    private void Candidates()
    {
        bool cockpit = CockpitState.Autopilot.Available;
        candidates.Clear();
        candidates.Add(new KeyHint(MenuName(), MfdStrings.Shell.KeyHintModMenu));
        candidates.Add(new KeyHint(Game(MapAction), MfdStrings.Shell.KeyHintMapPanels));
        candidates.Add(new KeyHint(ModName("MiscMenuKey"), MfdStrings.Shell.KeyHintHelp));
        candidates.Add(new KeyHint(ModName("MapHoldKey"), MfdStrings.Shell.KeyHintQuickMap));
        candidates.Add(new KeyHint(WingName(), MfdStrings.Shell.KeyHintWingOrders));
        candidates.Add(new KeyHint(WingRosterState.WingOrders.Available ? Shortcut("CallWingman") : null, MfdStrings.Shell.KeyHintCallWingman));
        candidates.Add(new KeyHint(cockpit ? Shortcut("AutopilotLevel") : null, MfdStrings.Shell.KeyHintAutopilotLevel));
        candidates.Add(new KeyHint(ModName("CallKey"), MfdStrings.Shell.KeyHintCallSupport));
        candidates.Add(new KeyHint(ModName("MarkCameraKey"), MfdStrings.Shell.KeyHintMarkPoint));
        KeyHintRules.Select(candidates, rows);
    }

    /// <summary>The HELP page's steps for the features that are running, with the keys bound now.</summary>
    internal void Steps(List<FirstStep> into)
    {
        into.Clear();
        string menu = MenuName(), map = Game(MapAction);
        if (menu != null)
            into.Add(new FirstStep(Menu, menu, MfdStrings.Shell.StepOpenModMenu));
        string quick = ModName("MapHoldKey");
        if (quick != null)
            into.Add(new FirstStep(QuickMap, quick, MfdStrings.Shell.StepHoldQuickMap));
        if (map != null)
        {
            into.Add(new FirstStep(Map, map, MfdStrings.Shell.StepOpenBigMap));
            into.Add(new FirstStep(Panel, map, MfdStrings.Shell.StepOpenModPanel));
        }
        if (WingRosterState.WingOrders.Available && map != null)
            into.Add(Shortcut("CallWingman") is string call
                ? new FirstStep(Wingman, call, MfdStrings.Shell.StepCallWingman)
                : new FirstStep(Wingman, map, MfdStrings.Shell.StepCallWingmanViaMap));
        if (CockpitState.Autopilot.Available && map != null)
            into.Add(WingRosterState.WingOrders.Available
                ? new FirstStep(Autopilot, map, MfdStrings.Shell.StepAutopilotNav)
                : new FirstStep(Autopilot, menu, MfdStrings.Shell.StepAutopilotAutoland));
        string support = ModName("CallKey");
        if (support != null)
            into.Add(new FirstStep(Support, support, MfdStrings.Shell.StepCallSupport));
        string mark = ModName("MarkCameraKey");
        if (mark != null)
            into.Add(new FirstStep(Mark, mark, MfdStrings.Shell.StepMarkPoint));
        if (UnitControlState.Available)
            into.Add(new FirstStep(TakeControl, map, MfdStrings.Shell.StepTakeControl));
    }

    // ---- HUD ----

    private void Draw(bool names)
    {
        if (!VanillaHudStyle.TryHudFont(out TMP_FontAsset font, out Material material)) return;
        if (panel == null) Build(font, material);

        Vector2 canvas = ((RectTransform)HudLayer.HudCanvas.transform).rect.size;
        ZoneRect zone = HudZones.Of(HudZone.Keys, canvas.x, canvas.y);
        panel.anchoredPosition = new Vector2(zone.X, -zone.Y);
        panel.localScale = Vector3.one * (canvas.y / HudZones.RefHeight);
        group.alpha = KeyHintRules.Alpha(mode.Value, flown);

        Color ink = VanillaHudStyle.Colours.AllClear;
        head.color = keys.color = texts.color = ink;
        if (!names && drawnKeys != null) return;

        Candidates();
        var keyText = new System.Text.StringBuilder(128);
        var actionText = new System.Text.StringBuilder(192);
        foreach (KeyHint row in rows)
        {
            keyText.Append(row.Key).Append('\n');
            actionText.Append(row.Text).Append('\n');
        }
        if (dismiss.Value != KeyCode.None)
        {
            keyText.Append(KeyBindControl.Name(dismiss.Value));
            actionText.Append(MfdStrings.Shell.KeyHintsHideRow);
        }

        string nextKeys = keyText.ToString().TrimEnd(), nextTexts = actionText.ToString().TrimEnd();
        if (nextKeys == drawnKeys && nextTexts == drawnTexts) return;
        drawnKeys = keys.text = nextKeys;
        drawnTexts = texts.text = nextTexts;

        // The longest key sets the second column.
        float column = Mathf.Ceil(keys.GetPreferredValues(nextKeys).x) + 14f;
        texts.rectTransform.anchoredPosition = new Vector2(column, -RowStep);
    }

    private void Build(TMP_FontAsset font, Material material)
    {
        var go = new GameObject("BoscaliKeyHints", typeof(RectTransform), typeof(CanvasGroup));
        panel = (RectTransform)go.transform;
        panel.SetParent(HudLayer.Static, false);
        panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0f, 1f);
        group = go.GetComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        head = Line("Head", font, material, NativeType.Label, 0f);
        head.text = MfdStrings.Shell.KeysHeader;
        head.fontStyle = FontStyles.Bold;
        keys = Line("Keys", font, material, RowPt, RowStep);
        keys.fontStyle = FontStyles.Bold;
        texts = Line("Texts", font, material, RowPt, RowStep);
        drawnKeys = drawnTexts = null;
    }

    private TextMeshProUGUI Line(string name, TMP_FontAsset font, Material material, float size, float top)
    {
        TextMeshProUGUI text = HudText.Make(panel, name, font, material, TextAlignmentOptions.TopLeft, size);
        RectTransform rect = text.rectTransform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(0f, -top);
        rect.sizeDelta = new Vector2(420f, 20f);
        return text;
    }
}
