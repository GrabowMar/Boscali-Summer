using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Patches;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

// The page keys as a centred top nav; system and spare pages fold into a SYSTEM menu under it.
internal static class MfdRail
{
    public const string RailName = "NOAvionics.Rail";
    private const string MenuName = "NOAvionics.RailMenu";
    private const float Pad = 8f, KeyGap = 4f, KeyHeight = 32f, IconKey = 36f, RuleStep = 9f;
    private const float MenuWidth = 224f, MenuKey = 44f, MenuGap = 2f, MenuPad = 6f;

    private static RectTransform rail;
    private static RectTransform menu;
    private static RectTransform stowage;
    private static Chrome chrome;
    private static AvControl more;
    private static float available = -1f, centreX, top;
    private static bool menuOpen;
    private static readonly List<MfdRailKey> keys = new List<MfdRailKey>();
    private static readonly List<Slot> slots = new List<Slot>(16);

    public static IReadOnlyList<MfdRailKey> Keys => keys;

    public static RectTransform Stowage => stowage;

    public static bool TryGetRail(out RectTransform rect)
    {
        rect = rail;
        return rail != null && rail.gameObject.activeInHierarchy;
    }

    internal static bool MenuContains(Vector2 screenPoint) => menuOpen && MapUiPointer.Contains(menu, screenPoint);

    public static bool Open(string code)
    {
        for (int i = 0; i < keys.Count; i++)
        {
            if (keys[i].Entry.Code != code) continue;
            if (!keys[i].Latched) keys[i].Press();
            return true;
        }
        return false;
    }

    // Worst case: every bar key as an icon, plus the SYSTEM key and a rule between each group.
    public static bool Fits(float width, int barKeys) =>
        Pad * 2f + barKeys * (IconKey + KeyGap) + IconKey + 12f + 4f * RuleStep <= width;

    // Keys that land on the bar itself; system and spare pages go to the SYSTEM menu.
    public static int Count(List<Button> buttons, List<MFDScreen> screens)
    {
        if (buttons == null || screens == null) return 0;
        int count = 0;
        int length = Mathf.Min(buttons.Count, screens.Count);
        for (int i = 0; i < length; i++)
        {
            if (buttons[i] == null || screens[i] == null) continue;
            MfdRailEntry entry = MfdRailCatalog.For(CodeOf(buttons[i], screens[i]));
            if (!MfdRailCatalog.OffRail(entry.Code) && !InMenu(entry)) count++;
        }
        return count;
    }

    private static bool InMenu(MfdRailEntry entry) => entry.Group == MfdRailGroup.System || entry.Group == MfdRailGroup.Aux;

    public static RectTransform Ensure(Canvas canvas, MfdLayout.Columns columns)
    {
        if (canvas == null) return null;

        if (rail == null)
        {
            Transform stale = canvas.transform.Find(RailName);
            if (stale != null) Kill(stale.gameObject);
            Transform staleMenu = canvas.transform.Find(MenuName);
            if (staleMenu != null) Kill(staleMenu.gameObject);

            var go = new GameObject(RailName, typeof(RectTransform));
            rail = go.GetComponent<RectTransform>();
            rail.SetParent(canvas.transform, worldPositionStays: false);
            AvLay.Nest(rail, true);
            menu = AvLay.Child((RectTransform)canvas.transform, MenuName);
            AvLay.Nest(menu, true);
            menu.anchorMin = menu.anchorMax = new Vector2(0.5f, 0.5f);
            menu.pivot = new Vector2(0f, 1f);
            menu.gameObject.SetActive(false);
            chrome = new Chrome(rail, menu);
            more = AvControl.Make(rail, new AvControl.Spec("SYSTEM", ToggleMenu, AvButtonStyle.Quiet, AvIcon.ChevronDown, iconRight: true));
            more.Rect.name = "Key SYSTEM";
            more.Bracket = 0f;
            more.SingleLine();
            more.Help = "Settings, display, weather, radio and the other system pages.";
            stowage = AvLay.Child(rail, "Stowed bezel");
            stowage.gameObject.SetActive(false);

            AvTicker ticker = go.AddComponent<AvTicker>();
            ticker.Register(chrome);
            ticker.Add(-1, AvTickRate.Fast, Refresh);
            ticker.Frame = WatchMenu;
        }

        if (!rail.gameObject.activeSelf) rail.gameObject.SetActive(true);
        centreX = columns.Rail.x + columns.Rail.width * 0.5f;
        top = columns.Rail.y;
        rail.anchorMin = rail.anchorMax = new Vector2(0.5f, 0.5f);
        rail.pivot = new Vector2(0.5f, 1f);
        rail.anchoredPosition = new Vector2(centreX, top);
        rail.localScale = Vector3.one;
        rail.SetAsLastSibling();
        menu.SetAsLastSibling();

        if (Mathf.Abs(columns.Rail.width - available) > 0.5f)
        {
            available = columns.Rail.width;
            Lay();
        }
        else PlaceMenu();
        return rail;
    }

    public static int Build(
        List<Button> left, List<MFDScreen> leftScreens,
        List<Button> right, List<MFDScreen> rightScreens)
    {
        if (rail == null) return 0;

        slots.Clear();
        Collect(slots, left, leftScreens);
        Collect(slots, right, rightScreens);

        for (int i = 1; i < slots.Count; i++)
        {
            Slot slot = slots[i];
            int j = i - 1;
            while (j >= 0 && slots[j].Entry.Rank > slot.Entry.Rank)
            {
                slots[j + 1] = slots[j];
                j--;
            }
            slots[j + 1] = slot;
        }

        bool same = slots.Count == keys.Count;
        for (int i = 0; same && i < slots.Count; i++)
            same = keys[i].Source == slots[i].Button && keys[i].Screen == slots[i].Screen && keys[i].Entry.Code == slots[i].Entry.Code;
        if (same)
        {
            Refresh();
            return keys.Count;
        }

        for (int i = 0; i < keys.Count; i++) Kill(keys[i].Rect.gameObject);
        keys.Clear();
        for (int i = 0; i < slots.Count; i++)
            keys.Add(new MfdRailKey(rail, slots[i].Entry, slots[i].Button, slots[i].Screen));

        Lay();
        Refresh();
        return keys.Count;
    }

    private struct Slot
    {
        public Button Button;
        public MFDScreen Screen;
        public MfdRailEntry Entry;
    }

    private static void Collect(List<Slot> into, List<Button> buttons, List<MFDScreen> screens)
    {
        if (buttons == null || screens == null) return;

        for (int i = 0; i < buttons.Count && i < screens.Count; i++)
        {
            if (buttons[i] == null || screens[i] == null) continue;
            MfdRailEntry entry = MfdRailCatalog.For(CodeOf(buttons[i], screens[i]));
            if (MfdRailCatalog.OffRail(entry.Code)) continue;
            into.Add(new Slot { Button = buttons[i], Screen = screens[i], Entry = entry });
        }
    }

    private static string CodeOf(Button button, MFDScreen screen)
    {
        if (screen == FactionMfdMergePatch.Screen) return "FAC";
        if (!string.IsNullOrEmpty(screen.shortName)) return screen.shortName;
        TMP_Text label = button.GetComponentInChildren<TMP_Text>(true);
        return label == null ? null : label.text;
    }

    public static void Refresh()
    {
        bool menuLit = false;
        for (int i = 0; i < keys.Count; i++)
        {
            keys[i].RefreshAvailability();
            keys[i].SetLatched(keys[i].Screen != null && keys[i].Screen.isActive);
            if (keys[i].Latched && InMenu(keys[i].Entry)) menuLit = true;
        }
        if (more != null) more.Latched = menuLit || menuOpen;
    }

    // Every frame, so a click outside the open SYSTEM menu is never missed.
    private static void WatchMenu()
    {
        if (!menuOpen || !Input.GetMouseButtonDown(0)) return;
        Vector2 mouse = Input.mousePosition;
        if (!MapUiPointer.Contains(menu, mouse) && !MapUiPointer.Contains(more.Rect, mouse)) CloseMenu();
    }

    private static void Lay()
    {
        if (rail == null) return;
        CloseMenu();
        float words = Run(true, false);
        bool fitsWords = words <= available;
        float width = Run(fitsWords, true);
        rail.sizeDelta = new Vector2(width, MfdLayout.BarHeight);

        int listed = 0;
        for (int i = 0; i < keys.Count; i++)
        {
            if (!InMenu(keys[i].Entry)) continue;
            if (keys[i].Rect.parent != menu) keys[i].Rect.SetParent(menu, false);
            keys[i].LayMenu(new Rect(MenuPad, -(MenuPad + listed * (MenuKey + MenuGap)), MenuWidth - MenuPad * 2f, MenuKey));
            listed++;
        }
        menu.sizeDelta = new Vector2(MenuWidth, MenuPad * 2f + listed * MenuKey + Mathf.Max(0, listed - 1) * MenuGap);
        PlaceMenu();
        chrome.Restyle();
    }

    // Lays (or only measures) the bar: keys left to right, a hairline between groups, the SYSTEM key last.
    private static float Run(bool words, bool place)
    {
        float x = Pad;
        int rules = 0, inMenu = 0;
        bool any = false;
        MfdRailGroup group = MfdRailGroup.Sortie;
        for (int i = 0; i < keys.Count; i++)
        {
            MfdRailKey key = keys[i];
            if (InMenu(key.Entry)) { inMenu++; continue; }
            if (any && key.Entry.Group != group)
            {
                if (place) chrome.Rule(rules++, x + 2f, Pad, KeyHeight);
                x += RuleStep;
            }
            any = true;
            group = key.Entry.Group;
            float w = words ? key.NavWidth : IconKey;
            if (place)
            {
                if (key.Rect.parent != rail) key.Rect.SetParent(rail, false);
                key.LayNav(new Rect(x, -Pad, w, KeyHeight), words);
            }
            x += w + KeyGap;
        }

        bool showMore = inMenu > 0;
        if (place) more.gameObject.SetActive(showMore);
        if (showMore)
        {
            if (any)
            {
                if (place) chrome.Rule(rules++, x + 2f, Pad, KeyHeight);
                x += RuleStep;
            }
            float w = words ? Mathf.Ceil(more.PreferredWidth) + 40f : IconKey + 12f;
            if (place)
            {
                MfdChromeLay.Place(more.Rect, new Rect(x, -Pad, w, KeyHeight));
                more.Label = words ? "SYSTEM" : "";
            }
            x += w + KeyGap;
        }
        if (place) chrome.HideRulesFrom(rules);
        return x - KeyGap + Pad;
    }

    private static void PlaceMenu()
    {
        if (menu == null || rail == null || more == null) return;
        float railLeft = centreX - rail.sizeDelta.x * 0.5f;
        RectTransform key = more.Rect;
        float right = railLeft + key.anchoredPosition.x + key.sizeDelta.x;
        menu.anchoredPosition = new Vector2(right - MenuWidth, top - MfdLayout.BarHeight - 8f);
    }

    private static void ToggleMenu()
    {
        if (menuOpen) { CloseMenu(); return; }
        menuOpen = true;
        PlaceMenu();
        menu.gameObject.SetActive(true);
        menu.SetAsLastSibling();
        MapUiPointer.Register(menu);
        Refresh();
    }

    internal static void CloseMenu()
    {
        if (!menuOpen) return;
        menuOpen = false;
        if (menu != null)
        {
            menu.gameObject.SetActive(false);
            MapUiPointer.Unregister(menu);
        }
        if (more != null) Refresh();
    }

    public static void Park()
    {
        if (rail == null) return;
        CloseMenu();
        ReleaseStowed();
        rail.gameObject.SetActive(false);
    }

    private static void ReleaseStowed()
    {
        while (stowage != null && stowage.childCount > 0)
            stowage.GetChild(0).SetParent(rail.parent, worldPositionStays: false);
    }

    public static void Reset()
    {
        CloseMenu();
        if (rail != null)
        {
            ReleaseStowed();
            Kill(rail.gameObject);
        }
        if (menu != null) Kill(menu.gameObject);
        rail = null;
        menu = null;
        stowage = null;
        chrome = null;
        more = null;
        available = -1f;
        keys.Clear();
        slots.Clear();
    }

    private static void Kill(GameObject go)
    {
        go.SetActive(false);
        if (Application.isPlaying) Object.Destroy(go);
        else Object.DestroyImmediate(go);
    }

    internal static Color Role(string role, Color fallback) => AvStyleHost.FuiColor(role, fallback);

    private sealed class Chrome : AvPart
    {
        private readonly AvFrame plate, menuPlate;
        private readonly List<Image> rules = new List<Image>();

        public Chrome(RectTransform root, RectTransform menuRoot)
        {
            Rect = root;
            plate = MfdChromeLay.Glass(root, "Plate");
            AvLay.Fill(plate.rectTransform);
            plate.raycastTarget = true;
            menuPlate = MfdChromeLay.Glass(menuRoot, "Plate");
            AvLay.Fill(menuPlate.rectTransform);
            menuPlate.raycastTarget = true;
            Restyle();
        }

        public void Rule(int slot, float x, float y, float height)
        {
            while (rules.Count <= slot)
            {
                Image rule = AvLay.Solid(Rect, "Group rule", Role("hairline", AvTheme.Hairline));
                rule.raycastTarget = false;
                rules.Add(rule);
            }
            rules[slot].gameObject.SetActive(true);
            MfdChromeLay.Place(rules[slot].rectTransform, new Rect(x, -(y + 6f), 1f, height - 12f));
        }

        public void HideRulesFrom(int slot)
        {
            for (int i = slot; i < rules.Count; i++) rules[i].gameObject.SetActive(false);
        }

        public override void Restyle()
        {
            MfdChromeLay.PaintGlass(plate);
            MfdChromeLay.PaintGlass(menuPlate, solid: true);
            for (int i = 0; i < rules.Count; i++) rules[i].color = Role("hairline", AvTheme.Hairline);
            for (int i = 0; i < keys.Count; i++) keys[i].Restyle();
        }
    }
}

internal sealed class MfdRailKey
{
    private const string Class = "rail-key";
    private const float IconSize = 20f;
    private const float IconBay = 34f;
    private const float TextLeft = 40f;

    public readonly MfdRailEntry Entry;
    public readonly Button Source;
    public readonly MFDScreen Screen;

    private readonly AvFrame frame;
    private readonly AvFx fx;
    private readonly AvHit hit;
    private readonly Image selection;
    private readonly Image divider;
    private readonly TMP_Text icon;
    private readonly TMP_Text code;
    private readonly TMP_Text name;
    private readonly TMP_Text tab;
    private bool hover;
    private bool pressed;
    private bool available = true;
    private bool nav;

    public RectTransform Rect { get; }
    public bool Latched { get; private set; }

    public float NavWidth => Mathf.Ceil(AvText.Width(tab)) + 22f;

    public MfdRailKey(RectTransform parent, MfdRailEntry entry, Button source, MFDScreen screen)
    {
        Entry = entry;
        Source = source;
        Screen = screen;

        Rect = AvLay.Child(parent, "Key " + entry.Code);
        frame = AvFrame.Add(Rect, "Frame", AvChamfer.Diagonal(5f));
        AvLay.Fill(frame.rectTransform);
        frame.Stroke = 1f;
        frame.Bracket = 0f;
        selection = AvLay.Solid(Rect, "Selection", Color.clear);
        divider = AvLay.Solid(Rect, "Divider", Color.clear);
        icon = AvIcons.Make(Rect, entry.Glyph, IconSize, Color.white);
        code = AvText.Make(Rect, "Code", AvTextRole.DataSmall, entry.Code);
        name = AvText.Make(Rect, "Name", AvTextRole.Title, entry.Name);
        tab = AvText.Make(Rect, "Tab", AvTextRole.Label, entry.HasName ? entry.Name : entry.Code, TextAlignmentOptions.Center);
        AvText.Fit(code, false);
        AvText.Fit(name, false);
        AvText.Fit(tab, false);
        selection.raycastTarget = divider.raycastTarget = false;
        icon.raycastTarget = code.raycastTarget = name.raycastTarget = tab.raycastTarget = false;
        hit = AvHit.On(frame);
        hit.Cue = AvUiCue.Open;
        hit.Refuses = true;
        hit.Hover = on => { hover = on; Restyle(); };
        hit.Press = on => { pressed = on; Restyle(); };
        hit.Click = e => { if (e.button == PointerEventData.InputButton.Left) Press(); };
        fx = AvFx.On(frame);
        Restyle();
    }

    public void Press()
    {
        RefreshAvailability();
        if (!available) return;
        MfdRail.CloseMenu();
        Source.onClick.Invoke();
        MfdRail.Refresh();
    }

    public void RefreshAvailability()
    {
        bool next = Source != null && Source.enabled && Source.interactable;
        if (available == next) return;
        available = next;
        hit.Interactable = next;
        Restyle();
    }

    public void SetLatched(bool on)
    {
        if (Latched == on) return;
        Latched = on;
        if (on) fx.Play(AvFxKind.Shine, 0.2f);
        Restyle();
    }

    // Top-bar look: the page name (or its icon when the bar is short), lit with an underline when open.
    public void LayNav(Rect slot, bool words)
    {
        nav = true;
        float w = slot.width, h = slot.height;
        MfdChromeLay.Place(Rect, slot);
        frame.Radius = 5f;
        MfdChromeLay.Place(selection.rectTransform, new Rect(6f, -(h - 2f), w - 12f, 2f));
        tab.gameObject.SetActive(words);
        icon.gameObject.SetActive(!words);
        code.gameObject.SetActive(false);
        name.gameObject.SetActive(false);
        divider.gameObject.SetActive(false);
        if (words) MfdChromeLay.Place(tab.rectTransform, new Rect(0f, 0f, w, h));
        else MfdChromeLay.Place(icon.rectTransform, new Rect((w - IconSize) * 0.5f, -(h - IconSize) * 0.5f, IconSize, IconSize));
        Restyle();
    }

    // SYSTEM-menu look: icon, name and code in a list row.
    public void LayMenu(Rect slot)
    {
        nav = false;
        float w = slot.width, h = slot.height;
        MfdChromeLay.Place(Rect, slot);
        frame.Radius = 4f;
        tab.gameObject.SetActive(false);
        icon.gameObject.SetActive(true);
        code.gameObject.SetActive(true);
        divider.gameObject.SetActive(true);
        bool named = Entry.HasName && Entry.Name != Entry.Code;
        name.gameObject.SetActive(named);
        MfdChromeLay.Place(selection.rectTransform, new Rect(0f, 0f, 3f, h));
        MfdChromeLay.Place(icon.rectTransform, new Rect((IconBay - IconSize) * 0.5f + 2f, -(h - IconSize) * 0.5f, IconSize, IconSize));
        MfdChromeLay.Place(divider.rectTransform, new Rect(TextLeft, -(h - 1f), w - TextLeft - 4f, 1f));

        float textWidth = w - TextLeft - 6f;
        if (named)
        {
            MfdChromeLay.Place(name.rectTransform, new Rect(TextLeft, -h * .10f, textWidth, h * .46f));
            MfdChromeLay.Place(code.rectTransform, new Rect(TextLeft, -h * .55f, textWidth, h * .34f));
        }
        else
        {
            code.fontSizeMax = 18f;
            MfdChromeLay.Place(code.rectTransform, new Rect(TextLeft, 0f, textWidth, h));
        }
        Restyle();
    }

    public void Restyle()
    {
        Color ink = MfdRail.Role("ink", AvTheme.TextPrimary);
        Color quiet = MfdRail.Role("ink-dim", AvTheme.Dim);
        Color muted = MfdRail.Role("ink-muted", AvTheme.Dim);
        Color accent = MfdRail.Role("select", AvTheme.Accent);
        bool active = available && (Latched || hover || pressed);
        if (nav)
        {
            Color fill = !available ? Color.clear
                : pressed ? accent.WithAlpha(.28f)
                : Latched ? accent.WithAlpha(.16f)
                : hover ? MfdRail.Role("surface-raised", AvTheme.Surface) : Color.clear;
            frame.Paint(fill, Color.clear);
            selection.color = Latched ? accent.WithAlpha(available ? accent.a : accent.a * .4f) : Color.clear;
            Color text = !available ? muted : active ? ink : quiet;
            tab.color = text;
            icon.color = available && Latched ? accent : text;
            return;
        }

        string state = !available ? "disabled" : pressed ? "pressed" : Latched ? "latched" : hover ? "hover" : null;
        AvStyle style = AvStyleHost.FuiStyle(Class, state);
        Color hairline = MfdRail.Role("hairline", AvTheme.Hairline);
        Color edge = AvStyleHost.Resolve(style.Border, hairline);
        quiet = AvStyleHost.Resolve(style.Color, quiet);
        accent = AvStyleHost.Resolve(AvStyleHost.FuiStyle(Class, "latched").Rail, accent);
        Color back = active ? AvStyleHost.Resolve(style.Background, MfdRail.Role("surface-raised", AvTheme.Surface)) : Color.clear;

        if (Latched && hover && available) edge = Color.Lerp(edge, ink, .25f);
        frame.Paint(back, active ? edge : Color.clear);
        selection.color = Latched ? accent.WithAlpha(available ? accent.a : accent.a * .4f)
            : hover && available ? accent.WithAlpha(accent.a * .45f) : Color.clear;
        divider.color = active ? Color.clear : hairline;
        icon.color = available && Latched ? accent : quiet;
        code.color = name.gameObject.activeSelf || !available ? quiet : ink;
        name.color = available ? Latched ? accent : ink : quiet;
    }
}
