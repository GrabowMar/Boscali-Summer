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
    public readonly string Key, Do, Why;
    public FirstStep(int bit, string key, string act, string why) { Bit = bit; Key = key; Do = act; Why = why; }
}

/// <summary>New-player help: the key list on the flight HUD and the progress of the HELP page's first steps.
/// Features are read through Core: their key rows on the settings board and their Core.State bindings.</summary>
internal sealed class KeyHints : MonoBehaviour, ISceneService
{
    private const float TickSeconds = 0.5f, SaveSeconds = 15f, RowPt = NativeType.Body, RowStep = 22f;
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
    private float flown, nextTick, lastTick;
    private KeyCode menuKey, supportKey;
    private bool padMenu, flying, visible;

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
        clientBoard.AddKey("HIDE KEY HINTS", "Press while the key list shows to turn it off. SET > HUD brings it back.", dismiss, false);
        flown = flownSaved.Value;
        clientBoard.Add(new ClientSettingChoice("FLIGHT AIDS", "KEY HINTS",
            "Keys for the mod, listed on the left of the flight HUD. AUTO: your first 10 minutes of flying. ON: always. OFF: never.",
            mode, new[] { "AUTO", "ON", "OFF" }, null, tab: SettingsTab.Hud));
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
        if (!IsDone(bit)) done.Value |= 1 << bit;
    }

    public void ResetForScene()
    {
        visible = flying = false;
        Save();
    }

    private void OnDestroy()
    {
        Save();
        if (panel != null) Destroy(panel.gameObject);
        if (Live == this) Live = null;
    }

    private void Save()
    {
        if (flownSaved != null && flownSaved.Value != flown) flownSaved.Value = flown;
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
        bool show = panel != null && flying && rows.Count > 0 && Wanted && CockpitOverlayGate.Open() &&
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
        menuKey = ModKey("AceRadialKey");
        supportKey = ModKey("CallKey");
        padMenu = menuKey == KeyCode.None && PadMenu() != null;

        if (flying && !GameplayUI.GameIsPaused && flown < KeyHintRules.AutoSeconds)
        {
            flown = Mathf.Min(KeyHintRules.AutoSeconds, flown + elapsed);
            if (flown - flownSaved.Value >= SaveSeconds || flown >= KeyHintRules.AutoSeconds) Save();
        }
        WatchState();
        if (flying && Wanted && HudLayer.Ensure()) Draw();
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

    /// <summary>The game action's binding: keyboard first, then mouse, then a joystick button.</summary>
    private static string Game(string action)
    {
        Player player = GameManager.playerInput;
        if (player == null) return null;
        for (ControllerType type = ControllerType.Keyboard; ; )
        {
            ActionElementMap map = player.controllers.maps.GetFirstElementMapWithAction(type, action, false);
            if (map != null)
                return (type == ControllerType.Joystick ? "JOY " : type == ControllerType.Mouse ? "MOUSE " : "") +
                    map.elementIdentifierName.ToUpperInvariant();
            if (type == ControllerType.Joystick) return null;
            type = type == ControllerType.Keyboard ? ControllerType.Mouse : ControllerType.Joystick;
        }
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
        return int.TryParse(text.Substring(text.LastIndexOf(':') + 1), out int button) ? "JOY BUTTON " + button : null;
    }

    private void Candidates()
    {
        bool cockpit = CockpitState.Autopilot.Available;
        candidates.Clear();
        candidates.Add(new KeyHint(MenuName(), "Mod menu"));
        candidates.Add(new KeyHint(Game(MapAction), "Map and mod panels"));
        candidates.Add(new KeyHint(ModName("MiscMenuKey"), "Help"));
        candidates.Add(new KeyHint(ModName("MapHoldKey"), "Quick map (hold)"));
        candidates.Add(new KeyHint(WingName(), "Wing orders (hold)"));
        candidates.Add(new KeyHint(WingRosterState.WingOrders.Available ? Shortcut("CallWingman") : null, "Call a wingman"));
        candidates.Add(new KeyHint(cockpit ? Shortcut("AutopilotLevel") : null, "Autopilot: level"));
        candidates.Add(new KeyHint(ModName("CallKey"), "Call support"));
        candidates.Add(new KeyHint(ModName("MarkCameraKey"), "Mark a point"));
        KeyHintRules.Select(candidates, rows);
    }

    /// <summary>The HELP page's steps for the features that are running, with the keys bound now.</summary>
    internal void Steps(List<FirstStep> into)
    {
        into.Clear();
        string menu = MenuName(), map = Game(MapAction);
        if (menu != null)
            into.Add(new FirstStep(Menu, menu, "In flight, open the mod menu",
                "Wingman orders, radio, sensors and aircraft switches in one place. Tap to keep it open, or hold and release on a row."));
        string quick = ModName("MapHoldKey");
        if (quick != null)
            into.Add(new FirstStep(QuickMap, quick, "Hold it for the quick map", "See friends, enemies and airfields without leaving the cockpit."));
        if (map != null)
        {
            into.Add(new FirstStep(Map, map, "Open the big map", "Its panels open from the edges. Flying goes on meanwhile, so level off first."));
            into.Add(new FirstStep(Panel, map, "Open a mod panel on the map",
                "Buttons down the sides open them: Wing for wingmen, Ops for support, Theater for the war."));
        }
        if (WingRosterState.WingOrders.Available && map != null)
            into.Add(new FirstStep(Wingman, Shortcut("CallWingman") ?? map, "Call a wingman: open the map, then Wing",
                "An AI pilot who flies with you, attacks your target and covers you."));
        if (CockpitState.Autopilot.Available && map != null)
            into.Add(WingRosterState.WingOrders.Available
                ? new FirstStep(Autopilot, map, "Let the autopilot fly: map, Wing, Route, then NAV",
                    "Right-click to draw waypoints. It flies them while you read the map; move the stick to take control back.")
                : new FirstStep(Autopilot, menu, "Try AUTOLAND (FLIGHT in the mod menu) near an airfield",
                    "The autopilot lands for you. Move the stick to take control back."));
        string support = ModName("CallKey");
        if (support != null)
            into.Add(new FirstStep(Support, support, "Tap the support key with a target locked",
                "Needs a forward base (built on the Ops page): then it offers artillery, recon and more on your target. Hold to send."));
        string mark = ModName("MarkCameraKey");
        if (mark != null)
            into.Add(new FirstStep(Mark, mark, "Mark the point under your sight", "Leaves a marker on the ground that support calls can aim at."));
        if (UnitControlState.Available)
            into.Add(new FirstStep(TakeControl, map, "Pick a friendly unit on the map, press TAKE CONTROL",
                "Drive a tank, a ship or a gun yourself, then jump back to your aircraft."));
    }

    // ---- HUD ----

    private void Draw()
    {
        Candidates();
        if (!VanillaHudStyle.TryHudFont(out TMP_FontAsset font, out Material material)) return;
        if (panel == null) Build(font, material);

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
            actionText.Append("Hide this list");
        }

        Vector2 canvas = ((RectTransform)HudLayer.HudCanvas.transform).rect.size;
        ZoneRect zone = HudZones.Of(HudZone.Keys, canvas.x, canvas.y);
        panel.anchoredPosition = new Vector2(zone.X, -zone.Y);
        panel.localScale = Vector3.one * (canvas.y / HudZones.RefHeight);
        group.alpha = KeyHintRules.Alpha(mode.Value, flown);

        Color ink = VanillaHudStyle.Colours.AllClear;
        head.color = keys.color = texts.color = ink;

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
        head.text = "KEYS";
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
