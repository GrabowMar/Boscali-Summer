using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation;

internal static class MapContextCard
{
    private const float Width = 304f, HeadH = 36f, CellH = 25f, RowH = 24f, GroupH = 15f, Gap = 2f, Inner = Width - 16f;
    private const float Lead = 22f;

    private const int HalfChars = 17;

    private sealed class Row
    {
        internal RectTransform Rect;
        internal AvFrame Back;
        internal TMP_Text Icon, Label;
        internal Action Invoke;
        internal bool Hover;
    }

    private static RectTransform root;
    private static AvFrame back, pin;
    private static Image rail, split, leader;
    private static TMP_Text title, kind;
    private static readonly List<TMP_Text> keys = new List<TMP_Text>(12), values = new List<TMP_Text>(12), groups = new List<TMP_Text>(4);
    private static readonly List<Row> rows = new List<Row>(16);
    private static readonly List<MapContextActionSpec> specScratch = new List<MapContextActionSpec>(12);

    internal static bool Visible => root != null && root.gameObject.activeSelf;

    internal static int ShownActions { get; private set; }
    internal static int ShownFacts { get; private set; }

    internal static bool Contains(Vector2 screen) => Visible && MapUiPointer.Contains(root, screen);

    internal static void CollectCommandActions(
        float worldX,
        float worldZ,
        int frontId,
        int brigadeId,
        List<MapMenuAction> dest,
        Func<Action, Action> wrap)
    {
        if (dest == null) return;
        specScratch.Clear();
        CommandOverlayState.CollectContextActions(worldX, worldZ, frontId, brigadeId, specScratch);
        for (int i = 0; i < specScratch.Count; i++)
        {
            MapContextActionSpec spec = specScratch[i];
            if (!spec.Enabled || string.IsNullOrEmpty(spec.Label) || spec.OnClick == null) continue;
            string label = !string.IsNullOrEmpty(spec.Subtitle) &&
                spec.Label.IndexOf(spec.Subtitle, StringComparison.OrdinalIgnoreCase) < 0
                ? spec.Label + "  ·  " + spec.Subtitle
                : spec.Label;
            dest.Add(new MapMenuAction
            {
                Label = label,
                Group = spec.Section ?? MfdStrings.Chrome.GroupCommand,
                Icon = ResolveSpecIcon(spec.Label, spec.Accent),
                Invoke = wrap != null ? wrap(spec.OnClick) : spec.OnClick,
                Half = spec.Section != null,
            });
        }
        specScratch.Clear();
    }

    // Matches English prefixes emitted upstream by CommandOverlayState.CollectContextActions for icon selection.
    private static AvIcon ResolveSpecIcon(string label, bool accent)
    {
        if (label.StartsWith("Set Objective", StringComparison.OrdinalIgnoreCase)) return AvIcon.Target;
        if (label.StartsWith("Call ", StringComparison.OrdinalIgnoreCase)) return AvIcon.Burst;
        if (label.StartsWith("Let Staff", StringComparison.OrdinalIgnoreCase)) return AvIcon.UsersGroup;
        if (label.StartsWith("Posture: Hold", StringComparison.OrdinalIgnoreCase)) return AvIcon.Shield;
        if (label.StartsWith("Posture: Advance", StringComparison.OrdinalIgnoreCase)) return AvIcon.ArrowUpRight;
        if (label.StartsWith("Posture: Breakthrough", StringComparison.OrdinalIgnoreCase)) return AvIcon.Swords;
        if (label.StartsWith("Posture: Fall Back", StringComparison.OrdinalIgnoreCase)) return AvIcon.ArrowBackUp;
        if (label.StartsWith("Set Main Effort", StringComparison.OrdinalIgnoreCase) ||
            label.StartsWith("Clear Main Effort", StringComparison.OrdinalIgnoreCase)) return AvIcon.Star;
        if (label.StartsWith("Launch CAP", StringComparison.OrdinalIgnoreCase)) return AvIcon.Formation;
        if (label.StartsWith("Launch Air Strike", StringComparison.OrdinalIgnoreCase)) return AvIcon.Bomb;
        if (label.StartsWith("Launch SEAD", StringComparison.OrdinalIgnoreCase)) return AvIcon.Radar2;
        if (label.StartsWith("Launch Air Assault", StringComparison.OrdinalIgnoreCase)) return AvIcon.Helicopter;
        if (label.StartsWith("Execute", StringComparison.OrdinalIgnoreCase)) return AvIcon.PlayerPlay;
        if (label.StartsWith("Halt", StringComparison.OrdinalIgnoreCase)) return AvIcon.PlayerPause;
        if (label.StartsWith("Fortify", StringComparison.OrdinalIgnoreCase)) return AvIcon.Shield;
        if (label.StartsWith("Garrison", StringComparison.OrdinalIgnoreCase)) return AvIcon.Building;
        if (label.StartsWith("Assign Officer", StringComparison.OrdinalIgnoreCase) ||
            label.StartsWith("Assign General", StringComparison.OrdinalIgnoreCase)) return AvIcon.Star;
        if (label.StartsWith("Deploy", StringComparison.OrdinalIgnoreCase)) return AvIcon.BuildingFactory;
        if (label.StartsWith("To Reserve", StringComparison.OrdinalIgnoreCase)) return AvIcon.Clock;
        if (label.StartsWith("Aggressive", StringComparison.OrdinalIgnoreCase)) return AvIcon.ArrowUpRight;
        if (label.StartsWith("Defensive", StringComparison.OrdinalIgnoreCase)) return AvIcon.Shield;
        if (label.StartsWith("Balanced", StringComparison.OrdinalIgnoreCase)) return AvIcon.Scale;
        if (label.StartsWith("Weapons Free", StringComparison.OrdinalIgnoreCase)) return AvIcon.Crosshair;
        if (label.StartsWith("Rejoin", StringComparison.OrdinalIgnoreCase)) return AvIcon.ArrowBackUp;
        if (label.StartsWith("Delete", StringComparison.OrdinalIgnoreCase)) return AvIcon.Trash;
        if (label.StartsWith("Take Command", StringComparison.OrdinalIgnoreCase)) return AvIcon.Crown;
        if (label.StartsWith("Hold Fire", StringComparison.OrdinalIgnoreCase)) return AvIcon.ShieldLock;
        return accent ? AvIcon.Flag : AvIcon.Swords;
    }

    internal static void Show(RectTransform parent, Vector2 screen, string head, string kindText, Color tone,
        List<MapMenuRow> facts, List<MapMenuAction> actions)
    {
        if (parent == null) return;
        if (root == null || root.parent != parent) Build(parent);
        root.gameObject.SetActive(true);

        Color ink = AvStyleHost.FuiColor("ink", AvTheme.TextPrimary), key = AvStyleHost.FuiColor("key", AvTheme.RailInfo);
        AvText.Set(title, head);
        AvText.Set(kind, kindText);
        kind.color = tone;
        rail.color = tone;

        float column = (Inner - 8f) * .5f, row = HeadH;
        int col = 0;
        for (int i = 0; i < facts.Count; i++)
        {
            TMP_Text k = Slot(keys, i, AvTextRole.Micro), v = Slot(values, i, AvTextRole.DataSmall);
            bool wide = (facts[i].Value?.Length ?? 0) > HalfChars;
            if (wide && col == 1) { row += CellH; col = 0; }
            float x = 12f + col * (column + 8f), width = wide ? Inner - 4f : column;
            MfdChromeLay.Place(k.rectTransform, new Rect(x, -row, width, 11f));
            MfdChromeLay.Place(v.rectTransform, new Rect(x, -(row + 10f), width, 14f));
            AvText.Set(k, facts[i].Key);
            k.color = key;
            AvText.Set(v, facts[i].Value);
            v.color = facts[i].Tone.a > 0f ? facts[i].Tone : ink;
            if (wide || col == 1) { row += CellH; col = 0; }
            else col = 1;
        }
        if (col == 1) row += CellH;
        Park(keys, facts.Count);
        Park(values, facts.Count);

        float top = row + 4f;
        MfdChromeLay.Place(split.rectTransform, new Rect(8f, -top, Inner, 1f));
        top += 4f;
        int used = 0, labels = 0;
        string group = null;
        for (int i = 0; i < actions.Count; i++)
        {
            MapMenuAction a = actions[i];
            if (!string.IsNullOrEmpty(a.Group) && a.Group != group)
            {
                group = a.Group;
                TMP_Text g = Slot(groups, labels++, AvTextRole.Micro);
                AvText.Set(g, group);
                g.color = AvStyleHost.FuiColor("ink-muted", AvTheme.Dim);
                MfdChromeLay.Place(g.rectTransform, new Rect(12f, -top, Inner - 4f, GroupH - 2f));
                top += GroupH;
            }
            bool pair = a.Half && i + 1 < actions.Count && actions[i + 1].Half && actions[i + 1].Group == a.Group;
            float width = pair ? (Inner - Gap) * .5f : Inner;
            Fill(RowAt(used++), a, 8f, top, width);
            if (pair) Fill(RowAt(used++), actions[++i], 8f + width + Gap, top, width);
            top += RowH + Gap;
        }
        Park(groups, labels);
        for (int i = used; i < rows.Count; i++) rows[i].Rect.gameObject.SetActive(false);
        ShownActions = actions.Count;
        ShownFacts = facts.Count;

        float height = top + 5f;
        root.sizeDelta = new Vector2(Width, height);
        MfdChromeLay.Place(back.rectTransform, new Rect(0f, 0f, Width, height));
        MfdChromeLay.Place(rail.rectTransform, new Rect(1f, -10f, 3f, height - 20f));
        AvBind.Active(leader, true);
        AvBind.Active(pin, true);
        if (ToCanvas(parent, screen, out Vector2 at))
        {
            bool flip = at.x + Lead + Width + 6f > parent.rect.width;
            float maxX = Mathf.Max(6f, parent.rect.width - Width - 6f);
            float minY = height + 6f;
            float maxY = Mathf.Max(minY, parent.rect.height - 6f);
            var corner = new Vector2(Mathf.Clamp(flip ? at.x - Lead - Width : at.x + Lead, 6f, maxX),
                Mathf.Clamp(at.y - Lead, minY, maxY));
            root.anchoredPosition = corner;
            Pin(at - corner, new Vector2(flip ? Width : 0f, 0f), tone);
        }
        MapUiPointer.Register(root);
        root.SetAsLastSibling();
    }

    internal static void Hide()
    {
        if (root == null || !root.gameObject.activeSelf) return;
        MapUiPointer.Unregister(root);
        root.gameObject.SetActive(false);
        for (int i = 0; i < rows.Count; i++) rows[i].Invoke = null;
    }

    internal static void Destroy()
    {
        if (root != null)
        {
            MapUiPointer.Unregister(root);
            Object.Destroy(root.gameObject);
        }
        root = null;
        keys.Clear();
        values.Clear();
        groups.Clear();
        rows.Clear();
    }

    private static void Build(RectTransform parent)
    {
        Destroy();
        var go = new GameObject("NOAvionics.MapContext", typeof(RectTransform));
        root = go.GetComponent<RectTransform>();
        root.SetParent(parent, false);
        AvLay.Nest(root, true);
        root.anchorMin = root.anchorMax = Vector2.zero;
        root.pivot = new Vector2(0f, 1f);
        leader = AvLay.Solid(root, "Leader", Color.clear);
        pin = AvFrame.Add(root, "Pin", default);
        pin.Radius = 0f;
        pin.Stroke = 1.5f;
        pin.Fill = false;
        back = MfdChromeLay.SmokedGlass(root, "Back");
        back.raycastTarget = true;
        MfdChromeLay.Place(back.rectTransform, new Rect(0f, 0f, Width, 100f));
        MfdChromeLay.PaintSmoked(back, solid: true);
        rail = MfdChromeLay.Rule(root, "Tone", new Rect(1f, -6f, 3f, 80f), Color.clear);
        title = AvText.Make(root, "Title", AvTextRole.Head, "", TextAlignmentOptions.MidlineLeft);
        MfdChromeLay.Place(title.rectTransform, new Rect(12f, -4f, Inner - 4f, 18f));
        title.color = AvStyleHost.FuiColor("ink", AvTheme.TextPrimary);
        AvText.Fit(title, false);
        kind = AvText.Make(root, "Kind", AvTextRole.Micro, "", TextAlignmentOptions.MidlineLeft);
        MfdChromeLay.Place(kind.rectTransform, new Rect(12f, -21f, Inner - 4f, 12f));
        AvText.Fit(kind, false);
        split = MfdChromeLay.Rule(root, "Split", new Rect(8f, -40f, Inner, 1f), AvStyleHost.FuiColor("hairline", AvTheme.Hairline));
        title.raycastTarget = kind.raycastTarget = rail.raycastTarget = split.raycastTarget = leader.raycastTarget = false;
    }

    // A ring on the picked point and a hairline leader from it to the card's near corner.
    private static void Pin(Vector2 point, Vector2 corner, Color tone)
    {
        Vector2 run = corner - point;
        RectTransform line = leader.rectTransform;
        line.anchorMin = line.anchorMax = new Vector2(0f, 1f);
        line.pivot = new Vector2(0f, .5f);
        line.anchoredPosition = point;
        line.sizeDelta = new Vector2(run.magnitude, 1.5f);
        line.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(run.y, run.x) * Mathf.Rad2Deg);
        leader.color = tone.WithAlpha(.85f);
        RectTransform ring = pin.rectTransform;
        ring.anchorMin = ring.anchorMax = new Vector2(0f, 1f);
        ring.pivot = new Vector2(.5f, .5f);
        ring.anchoredPosition = point;
        ring.sizeDelta = new Vector2(10f, 10f);
        pin.Paint(Color.clear, tone);
    }

    private static TMP_Text Slot(List<TMP_Text> pool, int index, AvTextRole role)
    {
        while (pool.Count <= index)
        {
            TMP_Text t = AvText.Make(root, role + " " + pool.Count, role, "", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(t, false);
            t.raycastTarget = false;
            pool.Add(t);
        }
        TMP_Text slot = pool[index];
        if (!slot.gameObject.activeSelf) slot.gameObject.SetActive(true);
        return slot;
    }

    private static void Park(List<TMP_Text> pool, int from)
    {
        for (int i = from; i < pool.Count; i++)
            if (pool[i].gameObject.activeSelf) pool[i].gameObject.SetActive(false);
    }

    private static Row RowAt(int index)
    {
        while (rows.Count <= index)
        {
            var row = new Row();
            row.Rect = AvLay.Child(root, "Action " + rows.Count);
            row.Back = AvFrame.Add(row.Rect, "Back", default);
            row.Back.Radius = 0f;
            AvLay.Fill(row.Back.rectTransform);
            row.Icon = AvIcons.Make(row.Rect, AvIcon.Target, 15f, Color.white);
            MfdChromeLay.Place(row.Icon.rectTransform, new Rect(6f, -4f, 16f, 16f));
            row.Icon.raycastTarget = false;
            row.Label = AvText.Make(row.Rect, "Label", AvTextRole.Label, "", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(row.Label, false);
            row.Label.overflowMode = TextOverflowModes.Ellipsis;
            row.Label.raycastTarget = false;
            AvHit hit = AvHit.On(row.Back);
            Row captured = row;
            hit.Hover = h => { captured.Hover = h; Paint(captured); };
            hit.Click = e =>
            {
                if (e.button != PointerEventData.InputButton.Left) return;
                AvInput.Deselect();
                captured.Invoke?.Invoke();
            };
            rows.Add(row);
        }
        return rows[index];
    }

    private static void Fill(Row row, MapMenuAction action, float x, float y, float width)
    {
        row.Rect.gameObject.SetActive(true);
        MfdChromeLay.Place(row.Rect, new Rect(x, -y, width, RowH));
        MfdChromeLay.Place(row.Label.rectTransform, new Rect(26f, 0f, width - 30f, RowH));
        AvIcons.Set(row.Icon, action.Icon, 15f);
        AvText.Set(row.Label, action.Label);
        row.Invoke = action.Invoke;
        row.Hover = false;
        Paint(row);
    }

    private static void Paint(Row row)
    {
        Color select = AvStyleHost.FuiColor("select", AvTheme.Accent);
        row.Back.Paint(row.Hover ? select.WithAlpha(.2f) : AvStyleHost.FuiColor("surface", AvTheme.Surface).WithAlpha(.55f),
            row.Hover ? select : AvStyleHost.FuiColor("hairline", AvTheme.Hairline));
        row.Back.SetLeftBar(row.Hover ? 2f : 0f, select);
        Color ink = row.Hover ? Color.white : AvStyleHost.FuiColor("ink", AvTheme.TextPrimary);
        row.Label.color = ink;
        row.Icon.color = row.Hover ? Color.white : select;
    }

    private static bool ToCanvas(RectTransform parent, Vector2 screen, out Vector2 point)
    {
        Camera camera = MapUiPointer.UiCamera(parent.GetComponentInParent<Canvas>());
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, screen, camera, out Vector2 local))
        {
            point = default;
            return false;
        }
        point = local + Vector2.Scale(parent.rect.size, parent.pivot);
        return true;
    }
}
