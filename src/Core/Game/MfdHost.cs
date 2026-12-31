using System;
using System.Collections.Generic;
using BepInEx.Logging;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Game;

internal static class MfdSlots
{
    public const string Wmc = "WMC";
    public const string Ops = "OPS";
    public const string Sqd = "SQD";
    public const string Str = "STR";
    public const string Rad = "RAD";
    public const string Set = "SET";
    public const string Encyclopedia = "ENC";
    public const string Comms = "COM";
    public const string Weather = "ENV";
    public const string Misc = "MISC";
    public const string Drones = "DRN";
}

/// <summary>
/// Claims a free button on the edge of the game's map screen for one of our pages, binds the page to it, matches its label
/// to the game's font and frees it again.
/// </summary>
internal static class MfdBezel
{
    private static readonly HashSet<Button> boundButtons = new HashSet<Button>();
    private static readonly List<Button> deadButtons = new List<Button>(8);

    public static bool TryClaim(
        string id, bool preferLeft, VirtualMFD mfd,
        out List<Button> buttons, out List<MFDScreen> screens, out int slot, out bool left)
    {
        buttons = null;
        screens = null;
        slot = -1;
        left = preferLeft;
        if (mfd == null) return false;

        List<Button> leftButtons = GameAccess.GetLeftMfdButtons(mfd);
        List<Button> rightButtons = GameAccess.GetRightMfdButtons(mfd);
        List<MFDScreen> leftScreens = GameAccess.GetLeftMfdScreens(mfd);
        List<MFDScreen> rightScreens = GameAccess.GetRightMfdScreens(mfd);

        if (!BezelRegistry.TryClaim(
            id, preferLeft,
            leftButtons == null ? 0 : leftButtons.Count,
            rightButtons == null ? 0 : rightButtons.Count,
            (isLeft, index) => IsFree(
                isLeft ? leftButtons : rightButtons,
                isLeft ? leftScreens : rightScreens,
                index),
            out left, out slot))
            return false;

        buttons = left ? leftButtons : rightButtons;
        screens = left ? leftScreens : rightScreens;
        if (buttons != null && screens != null && IsFree(buttons, screens, slot)) return true;

        BezelRegistry.Release(id);
        buttons = null;
        screens = null;
        slot = -1;
        left = preferLeft;
        return false;
    }

    public static void Release(string id)
    {
        BezelRegistry.Release(id);
        PruneDeadButtons();
    }

    internal static void ClearBoundButtons()
    {
        boundButtons.Clear();
        deadButtons.Clear();
    }

    private static void PruneDeadButtons()
    {
        if (boundButtons.Count == 0) return;
        deadButtons.Clear();
        foreach (Button button in boundButtons)
            if (button == null) deadButtons.Add(button);
        for (int i = 0; i < deadButtons.Count; i++)
            boundButtons.Remove(deadButtons[i]);
        deadButtons.Clear();
    }

    public static bool Bind(VirtualMFD mfd, List<Button> buttons, List<MFDScreen> screens,
        int slot, bool left, MFDScreen screen)
    {
        if (mfd == null || screens == null || screen == null || !IsFree(buttons, screens, slot))
            return false;

        while (screens.Count <= slot) screens.Add(null);
        screens[slot] = screen;
        mfd.SetupButtons();

        Button bezel = buttons[slot];
        MatchLabel(bezel, buttons);
        AvInput.StripNavigation(bezel);
        bezel.gameObject.SetActive(DynamicMap.mapMaximized);
        bezel.enabled = true;
        bezel.interactable = true;
        PruneDeadButtons();
        if (bezel.onClick.GetPersistentEventCount() == 0 && boundButtons.Add(bezel))
        {
            VirtualMFD owner = mfd;
            bool onLeft = left;
            bezel.onClick.AddListener(() =>
            {
                if (onLeft) owner.PressLeftButton(bezel);
                else owner.PressRightButton(bezel);
            });
        }

        screen.CloseScreen(Screen.width * (left ? Vector3.left : Vector3.right));
        return true;
    }

    private static void MatchLabel(Button bezel, List<Button> buttons)
    {
        TMP_Text label = bezel.GetComponentInChildren<TMP_Text>(true);
        if (label == null) return;
        TMP_Text model = buttons.Count > 0 && buttons[0] != null && buttons[0] != bezel
            ? buttons[0].GetComponentInChildren<TMP_Text>(true)
            : null;
        if (model != null)
        {
            label.font = model.font;
            label.fontStyle = model.fontStyle;
            label.fontSizeMin = model.enableAutoSizing ? model.fontSizeMin : model.fontSize;
            label.fontSizeMax = model.enableAutoSizing ? model.fontSizeMax : model.fontSize;
            label.fontSize = model.fontSize;
        }
        label.enableAutoSizing = true;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.alignment = TextAlignmentOptions.Center;
    }

    public static MFDScreen FindTemplate(VirtualMFD mfd, bool preferNative = false)
    {
        MFDScreen left = FindTemplate(GameAccess.GetLeftMfdScreens(mfd), preferNative);
        return left != null ? left : FindTemplate(GameAccess.GetRightMfdScreens(mfd), preferNative);
    }

    public static MFDScreen FindTemplate(List<MFDScreen> screens, bool preferNative = false)
    {
        if (screens == null) return null;
        if (preferNative)
        {
            foreach (MFDScreen s in screens)
                if (IsNative(s) && (s.shortName == "MAP" || s.shortName == "HUD")) return s;
            foreach (MFDScreen s in screens)
                if (IsNative(s)) return s;
            return null;
        }
        for (int i = 0; i < screens.Count; i++)
            if (screens[i] != null && screens[i].transform.parent != null) return screens[i];
        return null;
    }

    private static bool IsNative(MFDScreen s) =>
        s != null && s.transform.parent != null && s.displayPanel != null && s.transform is RectTransform;

    internal static bool IsFree(List<Button> buttons, List<MFDScreen> screens, int index)
    {
        if (buttons == null || index < 0 || index >= buttons.Count || buttons[index] == null)
            return false;
        return screens == null || index >= screens.Count || screens[index] == null;
    }
}

/// <summary>
/// Adds an extra page button at the end of the map screen's left or right column, copied in looks from the first one, for
/// pages that do not take a free slot.
/// </summary>
internal static class MfdScreenHost
{
    private sealed class Hosted
    {
        public Button Button;
        public List<Button> Buttons;
        public List<MFDScreen> Screens;
    }

    private static readonly Dictionary<string, Hosted> hosted = new Dictionary<string, Hosted>();

    public static bool TryHost(
        string id, bool preferLeft, VirtualMFD mfd,
        out List<Button> buttons, out List<MFDScreen> screens, out int slot, out bool left)
    {
        buttons = null;
        screens = null;
        slot = -1;
        left = preferLeft;
        if (string.IsNullOrEmpty(id) || mfd == null) return false;
        if (hosted.ContainsKey(id)) return false;

        List<Button> column = preferLeft
            ? GameAccess.GetLeftMfdButtons(mfd)
            : GameAccess.GetRightMfdButtons(mfd);
        List<MFDScreen> columnScreens = preferLeft
            ? GameAccess.GetLeftMfdScreens(mfd)
            : GameAccess.GetRightMfdScreens(mfd);
        if (column == null || columnScreens == null) return false;

        Button button = CreateButton(id, column);
        column.Add(button);
        columnScreens.Add(null);

        buttons = column;
        screens = columnScreens;
        slot = column.Count - 1;
        hosted[id] = new Hosted { Button = button, Buttons = column, Screens = columnScreens };
        return true;
    }

    public static void Release(string id)
    {
        if (string.IsNullOrEmpty(id) || !hosted.TryGetValue(id, out Hosted entry)) return;
        hosted.Remove(id);

        if (entry.Buttons != null)
        {
            int index = entry.Button == null ? -1 : entry.Buttons.IndexOf(entry.Button);
            if (index >= 0)
            {
                entry.Buttons.RemoveAt(index);
                if (entry.Screens != null && index < entry.Screens.Count)
                    entry.Screens.RemoveAt(index);
            }
        }

        if (entry.Button != null) UnityEngine.Object.Destroy(entry.Button.gameObject);
    }

    private static Button CreateButton(string id, List<Button> column)
    {
        Button sibling = column.Count > 0 ? column[0] : null;
        var go = new GameObject("BoscaliHost_" + id, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(sibling != null ? sibling.transform.parent : null, worldPositionStays: false);

        var rect = go.GetComponent<RectTransform>();
        var siblingRect = sibling != null ? sibling.transform as RectTransform : null;
        if (siblingRect != null)
        {
            rect.anchorMin = siblingRect.anchorMin;
            rect.anchorMax = siblingRect.anchorMax;
            rect.pivot = siblingRect.pivot;
            rect.sizeDelta = siblingRect.sizeDelta;
        }

        Image background = go.GetComponent<Image>();
        Image siblingImage = sibling != null ? sibling.GetComponent<Image>() : null;
        if (siblingImage != null)
        {
            background.sprite = siblingImage.sprite;
            background.type = siblingImage.type;
            background.color = siblingImage.color;
        }
        background.raycastTarget = true;

        var labelGo = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
        labelGo.transform.SetParent(go.transform, false);
        AvLay.Fill((RectTransform)labelGo.transform);
        TextMeshProUGUI label = labelGo.GetComponent<TextMeshProUGUI>();
        TMP_Text siblingLabel = sibling != null ? sibling.GetComponentInChildren<TMP_Text>(true) : null;
        if (siblingLabel != null)
        {
            label.font = siblingLabel.font;
            label.fontSizeMin = siblingLabel.enableAutoSizing ? siblingLabel.fontSizeMin : siblingLabel.fontSize;
            label.fontSizeMax = siblingLabel.enableAutoSizing ? siblingLabel.fontSizeMax : siblingLabel.fontSize;
            label.enableAutoSizing = true;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.fontStyle = siblingLabel.fontStyle;
            label.color = siblingLabel.color;
        }
        label.text = id;
        label.alignment = TextAlignmentOptions.Center;
        label.richText = true;
        label.raycastTarget = false;

        var highlightGo = new GameObject("Highlight", typeof(RectTransform), typeof(Image));
        highlightGo.transform.SetParent(go.transform, false);
        AvLay.Fill((RectTransform)highlightGo.transform);
        Image highlight = highlightGo.GetComponent<Image>();
        highlight.color = Color.clear;
        highlight.raycastTarget = false;

        Button button = go.GetComponent<Button>();
        button.targetGraphic = background;
        button.enabled = false;
        go.SetActive(false);
        return button;
    }
}

/// <summary>
/// Puts one mod page into the game's map screen: waits for that screen to exist, gets a button, builds the page beside a
/// stock one and removes it again on reset.
/// </summary>
internal sealed class MfdPanelInstaller
{
    public delegate RectTransform BuildFn(RectTransform host, float height);

    private readonly string id;
    private readonly string rootName;
    private readonly bool preferLeft;
    private float nextAttempt;

    public MfdPanelInstaller(string id, string rootName, bool preferLeft)
    {
        this.id = id;
        this.rootName = rootName;
        this.preferLeft = preferLeft;
    }

    public bool Host;
    public bool Wrap;
    public bool Clamp = true;
    public bool Plate;
    public string ShortName;
    public BuildFn Builder;
    public bool PreferNative;
    public Action Installed;

    public ManualLogSource Log;
    public MFDScreen Screen;
    public Button Bezel;
    public GameObject Root;
    public bool Failed;
    private List<MFDScreen> boundScreens;
    private int boundSlot = -1;

    public bool Tick()
    {
        if (Failed) return false;
        if (Application.isBatchMode) { Failed = true; return false; }
        if (Screen != null) return true;
        if (Time.unscaledTime < nextAttempt) return false;
        nextAttempt = Time.unscaledTime + 1f;
        Install();
        return false;
    }

    private static VirtualMFD sharedMfd;
    private static float nextScan;

    internal static void ClearSharedMfd()
    {
        sharedMfd = null;
        nextScan = 0f;
    }

    internal static VirtualMFD ResolveMfd(Canvas canvas = null)
    {
        if (sharedMfd != null) return sharedMfd;
        float now = Time.unscaledTime;
        if (now < nextScan) return null;
        nextScan = now + 1f;
        if (canvas == null)
        {
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            if (map != null) canvas = map.maximizedMapCanvas;
        }
        VirtualMFD mfd = canvas != null ? canvas.GetComponentInChildren<VirtualMFD>(true) : null;
        if (mfd == null) mfd = UnityEngine.Object.FindFirstObjectByType<VirtualMFD>(FindObjectsInactive.Include);
        return sharedMfd = mfd;
    }

    public void Install()
    {
        try
        {
            VirtualMFD mfd = ResolveMfd();
            if (mfd == null) return;

            List<Button> buttons;
            List<MFDScreen> screens;
            int slot;
            bool left;
            bool claimed = Host
                ? MfdScreenHost.TryHost(id, preferLeft, mfd, out buttons, out screens, out slot, out left)
                : MfdBezel.TryClaim(id, preferLeft, mfd, out buttons, out screens, out slot, out left);
            if (!claimed)
            {
                Failed = true;
                Log?.LogWarning(id + " MFD unavailable: " + (Host ? "could not add a host button." : "no free bezel slot."));
                return;
            }

            MFDScreen template = MfdBezel.FindTemplate(screens, PreferNative);
            if (template == null) template = MfdBezel.FindTemplate(mfd, PreferNative);
            if (template == null)
            {
                Release();
                return;
            }

            Screen = Build(template, buttons[slot]);
            Bezel = buttons[slot];
            if (Screen == null)
            {
                Reset();
                Failed = true;
                return;
            }

            boundScreens = screens;
            boundSlot = slot;
            if (!MfdBezel.Bind(mfd, buttons, screens, slot, left, Screen))
            {
                Reset();
                Failed = true;
                Log?.LogWarning(id + " MFD unavailable: bezel changed during installation.");
                return;
            }

            Log?.LogInfo(id + " MFD installed on " + (left ? "left" : "right") + " bezel slot " + (slot + 1) + ".");
            Installed?.Invoke();
        }
        catch (Exception e)
        {
            Reset();
            Failed = true;
            Log?.LogError(id + " MFD install failed: " + e);
        }
    }

    public MFDScreen Build(MFDScreen template, Button bezel)
    {
        TextMeshProUGUI label = bezel != null ? bezel.GetComponentInChildren<TextMeshProUGUI>(true) : null;
        Image highlight = FindHighlight(bezel);
        if (label == null || highlight == null) return null;

        RectTransform rootRect = MakeRoot(template, rootName, Clamp, Plate, out GameObject root, out float height);
        Root = root;

        RectTransform host = rootRect;
        if (Wrap)
        {
            var wrapper = new GameObject("Content", typeof(RectTransform));
            host = (RectTransform)wrapper.transform;
            host.SetParent(rootRect, false);
            AvLay.Fill(host);
        }

        RectTransform display = Builder(host, height);
        if (display == null) display = host;
        MFDScreen screen = root.AddComponent<MFDScreen>();
        screen.shortName = ShortName ?? id;
        screen.displayPanel = display.gameObject;
        screen.aircraftOnly = false;
        screen.label = label;
        screen.highlight = highlight;
        return screen;
    }

    public void Reset()
    {
        Release();
        if (boundScreens != null && boundSlot >= 0 && boundSlot < boundScreens.Count && boundScreens[boundSlot] == Screen)
            boundScreens[boundSlot] = null;
        boundScreens = null;
        boundSlot = -1;
        if (Root != null)
        {
            Root.SetActive(false);
            UnityEngine.Object.Destroy(Root);
        }
        Root = null;
        Screen = null;
        Bezel = null;
        Failed = false;
        nextAttempt = 0f;
    }

    private void Release()
    {
        if (Host) MfdScreenHost.Release(id);
        else MfdBezel.Release(id);
    }

    public static RectTransform MakeRoot(
        MFDScreen template, string name, bool clamp, bool plate,
        out GameObject root, out float height)
    {
        root = new GameObject(name, typeof(RectTransform));
        var rect = (RectTransform)root.transform;
        rect.SetParent(template.transform.parent, false);

        var templateRect = (RectTransform)template.transform;
        rect.anchorMin = templateRect.anchorMin;
        rect.anchorMax = templateRect.anchorMax;
        rect.pivot = templateRect.pivot;
        rect.localScale = templateRect.localScale;

        height = AvLay.BayHeight(templateRect);
        rect.sizeDelta = new Vector2(AvTokens.PanelWidth, height);
        if (clamp) AvLay.ClampIntoCanvas(rect);

        if (plate)
        {
            Image blocker = root.AddComponent<Image>();
            blocker.color = Color.clear;
            blocker.raycastTarget = true;
        }
        return rect;
    }

    public static Image FindHighlight(Button button)
    {
        if (button == null) return null;
        Image[] images = button.GetComponentsInChildren<Image>(true);
        for (int i = 0; i < images.Length; i++)
            if (images[i] != null && images[i].gameObject != button.gameObject) return images[i];
        return button.GetComponent<Image>();
    }
}
