using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Patches;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

internal static class MfdRail
{
    public const string RailName = "NOAvionics.Rail";

    private static RectTransform rail;
    private static RectTransform stowage;
    private static Chrome chrome;
    private static Vector2 laidSize;
    private static readonly List<MfdRailKey> keys = new List<MfdRailKey>();
    private static readonly List<Slot> slots = new List<Slot>(16);

    public static IReadOnlyList<MfdRailKey> Keys => keys;

    public static RectTransform Stowage => stowage;

    public static bool TryGetRail(out RectTransform rect)
    {
        rect = rail;
        return rail != null && rail.gameObject.activeInHierarchy;
    }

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

    public static bool Fits(float railHeight, int keyCount) => MfdRailPlan.Resolve(railHeight, keyCount, 0).Fits;

    public static int Count(List<Button> buttons, List<MFDScreen> screens)
    {
        if (buttons == null || screens == null) return 0;
        int count = 0;
        int length = Mathf.Min(buttons.Count, screens.Count);
        for (int i = 0; i < length; i++)
            if (buttons[i] != null && screens[i] != null) count++;
        return count;
    }

    public static RectTransform Ensure(Canvas canvas, MfdLayout.Columns columns)
    {
        if (canvas == null) return null;

        if (rail == null)
        {
            Transform stale = canvas.transform.Find(RailName);
            if (stale != null) Kill(stale.gameObject);

            var go = new GameObject(RailName, typeof(RectTransform));
            rail = go.GetComponent<RectTransform>();
            rail.SetParent(canvas.transform, worldPositionStays: false);
            AvLay.Nest(rail, true);
            chrome = new Chrome(rail);
            stowage = AvLay.Child(rail, "Stowed bezel");
            stowage.gameObject.SetActive(false);

            AvTicker ticker = go.AddComponent<AvTicker>();
            ticker.Register(chrome);
            ticker.Add(-1, AvTickRate.Fast, Refresh);
        }

        if (!rail.gameObject.activeSelf) rail.gameObject.SetActive(true);
        rail.anchorMin = rail.anchorMax = rail.pivot = new Vector2(0.5f, 0.5f);
        rail.sizeDelta = new Vector2(columns.Rail.width, columns.Rail.height);
        rail.anchoredPosition = MfdLayout.CentreOf(columns.Rail);
        rail.localScale = Vector3.one;
        rail.SetAsLastSibling();

        if (rail.sizeDelta != laidSize) Lay();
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
        for (int i = 0; i < keys.Count; i++)
        {
            keys[i].RefreshAvailability();
            keys[i].SetLatched(keys[i].Screen != null && keys[i].Screen.isActive);
        }
    }

    private static void Lay()
    {
        if (rail == null) return;

        float width = rail.sizeDelta.x;
        float height = rail.sizeDelta.y;
        int groups = 0;
        for (int i = 0; i < keys.Count; i++)
            if (i == 0 || keys[i].Entry.Group != keys[i - 1].Entry.Group) groups++;

        MfdRailPlan plan = MfdRailPlan.Resolve(height, keys.Count, groups);
        float y = MfdRailPlan.Pad;

        int count = keys.Count;
        bool pinned = count > 1 && keys[count - 1].Entry.Code == "MISC";
        float pinTop = height - MfdRailPlan.Pad - plan.KeyHeight;
        if (pinned && plan.Groups && keys[count - 1].Entry.Group != keys[count - 2].Entry.Group) pinTop -= MfdRailPlan.GroupHeight;

        int labels = 0;
        for (int i = 0; i < count; i++)
        {
            if (pinned && i == count - 1) y = Mathf.Max(y, pinTop);
            if (plan.Groups && (i == 0 || keys[i].Entry.Group != keys[i - 1].Entry.Group))
            {
                chrome.LayGroup(labels++, MfdRailCatalog.GroupName(keys[i].Entry.Group), y, width);
                y += MfdRailPlan.GroupHeight;
            }
            keys[i].Lay(new Rect(MfdRailPlan.Pad, -y, width - MfdRailPlan.Pad * 2f, plan.KeyHeight));
            y += plan.KeyHeight + MfdRailPlan.Gap;
        }
        chrome.HideGroupsFrom(labels);
        laidSize = rail.sizeDelta;
    }

    public static void Park()
    {
        if (rail == null) return;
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
        if (rail != null)
        {
            ReleaseStowed();
            Kill(rail.gameObject);
        }
        rail = null;
        stowage = null;
        chrome = null;
        laidSize = Vector2.zero;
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
        private readonly AvFrame plate;
        private readonly List<TMP_Text> groupTexts = new List<TMP_Text>();
        private readonly List<Image> groupRules = new List<Image>();
        private readonly List<Image> groupTicks = new List<Image>();

        public Chrome(RectTransform root)
        {
            Rect = root;
            plate = AvFrame.Add(root, "Plate", AvChamfer.Diagonal(8f));
            AvLay.Fill(plate.rectTransform);
            plate.Stroke = 1f;
            plate.Bracket = 8f;

            Restyle();
        }

        public void LayGroup(int slot, string name, float y, float width)
        {
            while (groupTexts.Count <= slot)
            {
                groupTicks.Add(AvLay.Solid(Rect, "Group tick", Color.clear));
                groupTexts.Add(AvText.Make(Rect, "Group", AvTextRole.Micro));
                groupRules.Add(AvLay.Solid(Rect, "Group rule", Color.clear));
                Restyle();
            }

            Image tick = groupTicks[slot];
            TMP_Text text = groupTexts[slot];
            tick.gameObject.SetActive(true);
            text.gameObject.SetActive(true);
            groupRules[slot].gameObject.SetActive(true);
            AvText.Set(text, name);
            float pad = MfdRailPlan.Pad;
            MfdChromeLay.Place(tick.rectTransform, new Rect(pad, -(y + 3f), 3f, MfdRailPlan.GroupHeight - 6f));
            float left = pad + 6f;
            MfdChromeLay.Place(text.rectTransform, new Rect(left, -y, Mathf.Max(0f, width - left - pad), MfdRailPlan.GroupHeight));
            float ruleLeft = left + AvText.Width(text) + 6f;
            MfdChromeLay.Place(groupRules[slot].rectTransform,
                new Rect(ruleLeft, -(y + MfdRailPlan.GroupHeight * 0.5f), Mathf.Max(0f, width - pad - 2f - ruleLeft), 1f));
        }

        public void HideGroupsFrom(int slot)
        {
            for (int i = slot; i < groupTexts.Count; i++)
            {
                groupTicks[i].gameObject.SetActive(false);
                groupTexts[i].gameObject.SetActive(false);
                groupRules[i].gameObject.SetActive(false);
            }
        }

        public override void Restyle()
        {
            plate.Paint(AvStyleHost.FuiFill("console", AvTheme.Ground), AvStyleHost.FuiBorder("console", AvTheme.Frame));
            plate.BracketColor = MfdRail.Role("select", AvTheme.Accent).WithAlpha(0.6f);
            plate.SetVerticesDirty();
            Color key = MfdRail.Role("key", AvTheme.RailInfo);
            Color ruleColor = MfdRail.Role("frame", AvTheme.Frame).WithAlpha(0.55f);
            for (int i = 0; i < groupTexts.Count; i++)
            {
                groupTicks[i].color = key.WithAlpha(0.85f);
                groupTexts[i].color = key;
                groupRules[i].color = ruleColor;
            }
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
    private bool hover;
    private bool pressed;
    private bool available = true;

    public RectTransform Rect { get; }
    public bool Latched { get; private set; }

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
        AvText.Fit(code, false);
        AvText.Fit(name, false);
        name.gameObject.SetActive(entry.HasName && entry.Name != entry.Code);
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

    public void Lay(Rect slot)
    {
        float w = slot.width, h = slot.height;
        MfdChromeLay.Place(Rect, slot);
        MfdChromeLay.Place(selection.rectTransform, new Rect(0f, -2f, 4f, Mathf.Max(0f, h - 4f)));
        MfdChromeLay.Place(icon.rectTransform, new Rect((IconBay - IconSize) * 0.5f + 2f, -(h - IconSize) * 0.5f, IconSize, IconSize));
        MfdChromeLay.Place(divider.rectTransform, new Rect(TextLeft, -(h - 1f), w - TextLeft - 4f, 1f));

        float textWidth = w - TextLeft - 6f;
        if (Entry.HasName && Entry.Name != Entry.Code)
        {
            MfdChromeLay.Place(name.rectTransform, new Rect(TextLeft, -h * .10f, textWidth, h * .46f));
            MfdChromeLay.Place(code.rectTransform, new Rect(TextLeft, -h * .55f, textWidth, h * .34f));
        }
        else
        {
            code.fontSizeMax = 18f;
            MfdChromeLay.Place(code.rectTransform, new Rect(TextLeft, 0f, textWidth, h));
        }
    }

    public void Restyle()
    {
        string state = !available ? "disabled" : pressed ? "pressed" : Latched ? "latched" : hover ? "hover" : null;
        AvStyle style = AvStyleHost.FuiStyle(Class, state);
        Color hairline = MfdRail.Role("hairline", AvTheme.Hairline);
        Color edge = AvStyleHost.Resolve(style.Border, hairline);
        Color ink = MfdRail.Role("ink", AvTheme.TextPrimary);
        Color dim = MfdRail.Role("ink-dim", AvTheme.Dim);
        Color quiet = AvStyleHost.Resolve(style.Color, dim);
        Color accent = AvStyleHost.Resolve(AvStyleHost.FuiStyle(Class, "latched").Rail, MfdRail.Role("select", AvTheme.Accent));

        bool active = available && (Latched || hover || pressed);
        Color restFill = MfdRail.Role("surface-inert", AvTheme.SurfaceInert).WithAlpha(available ? 0.6f : 0.25f);
        Color fill = active ? AvStyleHost.Resolve(style.Background, MfdRail.Role("surface-raised", AvTheme.Surface)) : restFill;

        if (Latched && hover && available) edge = Color.Lerp(edge, ink, .25f);
        frame.Paint(fill, active ? edge : hairline.WithAlpha(available ? 0.5f : 0.25f));
        frame.Bracket = !available ? 0f : Latched ? 5f : hover ? 4f : 0f;
        frame.BracketColor = Latched ? accent : accent.WithAlpha(0.65f);
        frame.SetVerticesDirty();
        selection.color = Latched ? accent.WithAlpha(available ? accent.a : accent.a * .4f)
            : hover && available ? accent.WithAlpha(accent.a * .55f) : Color.clear;
        divider.color = Color.clear;
        icon.color = !available ? quiet : Latched ? accent : dim;
        code.color = !available ? quiet : name.gameObject.activeSelf ? dim : Latched ? accent : ink;
        name.color = !available ? quiet : Latched ? Color.Lerp(ink, accent, 0.2f) : ink;
    }
}
