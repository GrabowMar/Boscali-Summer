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

internal readonly struct MapContextChip
{
    internal readonly AvIcon Icon;
    internal readonly string Text;
    internal readonly Color Color;

    internal MapContextChip(AvIcon icon, string text, Color color)
    {
        Icon = icon;
        Text = text;
        Color = color;
    }
}

internal readonly struct MapContextActionItem
{
    internal readonly string Label;
    internal readonly AvIcon Icon;
    internal readonly Color Tint;
    internal readonly bool Primary;
    internal readonly Action Invoke;

    internal MapContextActionItem(string label, AvIcon icon, Color tint, bool primary, Action invoke)
    {
        Label = label;
        Icon = icon;
        Tint = tint;
        Primary = primary;
        Invoke = invoke;
    }
}

internal readonly struct MapContextStanceItem
{
    internal readonly string Label;
    internal readonly bool Active;
    internal readonly Action Invoke;

    internal MapContextStanceItem(string label, bool active, Action invoke)
    {
        Label = label;
        Active = active;
        Invoke = invoke;
    }
}

internal sealed class MapContextCardVisual
{
    internal AvIcon AnchorIcon;
    internal string Title;
    internal string Subline;
    internal string StatusPill;
    internal Color Tone;
    internal Color StatusPillColor;
    internal float BarValue01;
    internal Color BarColor;
    internal readonly List<MapContextChip> Chips = new List<MapContextChip>(10);
    internal bool HasHero;
    internal MapContextActionItem Hero;
    internal readonly List<MapContextActionItem> Secondary = new List<MapContextActionItem>(6);
    internal readonly List<MapContextStanceItem> Stances = new List<MapContextStanceItem>(3);
    internal readonly List<MapContextActionItem> Footer = new List<MapContextActionItem>(3);

    internal void Clear()
    {
        AnchorIcon = AvIcon.Territory;
        Title = string.Empty;
        Subline = string.Empty;
        StatusPill = string.Empty;
        Tone = default;
        StatusPillColor = default;
        BarValue01 = 0f;
        BarColor = default;
        Chips.Clear();
        HasHero = false;
        Hero = default;
        Secondary.Clear();
        Stances.Clear();
        Footer.Clear();
    }
}

/// <summary>
/// Draws the right-click popover of the big map: compact visual-first card (<see cref="ShowVisual"/>) for Strategic
/// Sectors, and the classic fact/action list (<see cref="Show"/>) for aircraft contacts, drones, airbases, and ground.
/// </summary>
internal static class MapContextCard
{
    private const float Width = 312f, HeadH = 52f, CellH = 44f, RowH = 26f, GroupH = 22f, Gap = 2f, Inner = Width - 16f;
    private const float VisWidth = 344f, VisInner = VisWidth - 16f, VisHeadH = 48f, VisChipH = 24f, VisChipGap = 3f;
    private const float VisHeroH = 30f, VisSecH = 26f, VisStanceH = 24f, VisFootH = 24f;
    private const float Lead = 22f;
    private const float Margin = 16f;
    private const int HalfChars = 17;
    private const int MaxChips = 10;
    private const int MaxSecButtons = 6;
    private const int MaxStanceButtons = 3;
    private const int MaxFooterButtons = 3;
    private const float FadeSeconds = 0.085f;
    private const float GlidePx = 4f;

    private sealed class Row
    {
        internal RectTransform Rect;
        internal AvFrame Back;
        internal TMP_Text Icon, Label;
        internal Action Invoke;
        internal Color Tint;
        internal bool Hover, ActiveStyle, PrimaryStyle, QuietStyle;
        internal string TextValue = string.Empty;
    }

    private sealed class ChipSlot
    {
        internal RectTransform Rect;
        internal AvFrame Back;
        internal TMP_Text Icon, Label;
    }

    private sealed class CardMotion : MonoBehaviour
    {
        private RectTransform target;
        private CanvasGroup group;
        private Vector2 finalPos;
        private float elapsed;
        private bool animating;

        internal void Init(RectTransform rt, CanvasGroup cg)
        {
            target = rt;
            group = cg;
        }

        internal void Play(Vector2 corner)
        {
            finalPos = corner;
            if (target == null || group == null) return;
            if (AvMotion.ReducedMotion)
            {
                animating = false;
                group.alpha = 1f;
                target.anchoredPosition = finalPos;
                return;
            }
            elapsed = 0f;
            animating = true;
            group.alpha = 0f;
            target.anchoredPosition = new Vector2(finalPos.x, finalPos.y - GlidePx);
        }

        internal void Stop()
        {
            animating = false;
            if (group != null) group.alpha = 1f;
        }

        private void Update()
        {
            if (!animating || target == null || group == null) return;
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / FadeSeconds);
            float inv = 1f - t;
            float eased = 1f - inv * inv * inv;
            group.alpha = eased;
            target.anchoredPosition = new Vector2(finalPos.x, Mathf.Lerp(finalPos.y - GlidePx, finalPos.y, eased));
            if (t >= 1f)
            {
                animating = false;
                group.alpha = 1f;
                target.anchoredPosition = finalPos;
            }
        }
    }

    private static RectTransform root, legacyRoot, visualRoot;
    private static CanvasGroup rootGroup;
    private static CardMotion motion;
    private static AvFrame back, pin;
    private static Image rail, split, leader;
    private static TMP_Text title, kind;
    private static readonly List<TMP_Text> keys = new List<TMP_Text>(12), values = new List<TMP_Text>(12), groups = new List<TMP_Text>(4);
    private static readonly List<Row> rows = new List<Row>(16);
    private static readonly List<MapContextActionSpec> specScratch = new List<MapContextActionSpec>(12);

    private static TMP_Text vAnchorIcon, vTitle, vSub, vPillText;
    private static AvFrame vPillFrame;
    private static AvGaugeGraphic vBar;
    private static Image vFootRule;
    private static readonly ChipSlot[] vChips = new ChipSlot[MaxChips];
    private static Row vHero;
    private static readonly Row[] vSec = new Row[MaxSecButtons];
    private static readonly Row[] vStances = new Row[MaxStanceButtons];
    private static readonly Row[] vFooter = new Row[MaxFooterButtons];
    private static int vShownChips, vShownSec, vShownStances, vShownFooter;
    private static bool vHeroShown;

    internal static bool Visible => root != null && root.gameObject.activeSelf;
    internal static bool IsVisualMode { get; private set; }
    internal static float ShownHeight { get; private set; }
    internal static int ShownActions { get; private set; }
    internal static int ShownFacts { get; private set; }
    internal static int ShownSecondaryCount { get; private set; }

    internal static bool Contains(Vector2 screen) => Visible && MapUiPointer.Contains(root, screen);

    internal static bool HasActionLabel(string contains)
    {
        if (!Visible || string.IsNullOrEmpty(contains)) return false;
        if (IsVisualMode)
        {
            if (vHeroShown && Matches(vHero.TextValue, contains)) return true;
            for (int i = 0; i < vShownSec; i++)
                if (Matches(vSec[i].TextValue, contains)) return true;
            for (int i = 0; i < vShownStances; i++)
                if (Matches(vStances[i].TextValue, contains)) return true;
            for (int i = 0; i < vShownFooter; i++)
                if (Matches(vFooter[i].TextValue, contains)) return true;
            return false;
        }
        for (int i = 0; i < ShownActions && i < rows.Count; i++)
            if (rows[i].Rect.gameObject.activeSelf && Matches(rows[i].TextValue, contains)) return true;
        return false;
    }

    private static bool Matches(string value, string token) =>
        !string.IsNullOrEmpty(value) && value.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0;

    internal static void CollectCommandActions(
        float worldX,
        float worldZ,
        int groupId,
        List<MapMenuAction> dest,
        Func<Action, Action> wrap)
    {
        if (dest == null) return;
        specScratch.Clear();
        CommandOverlayState.CollectContextActions(worldX, worldZ, groupId, specScratch);
        for (int i = 0; i < specScratch.Count; i++)
        {
            MapContextActionSpec spec = specScratch[i];
            if (!spec.Enabled || string.IsNullOrEmpty(spec.Label) || spec.OnClick == null) continue;
            string label = !string.IsNullOrEmpty(spec.Subtitle) &&
                spec.Label.IndexOf(spec.Subtitle, StringComparison.OrdinalIgnoreCase) < 0
                ? spec.Label + " - " + spec.Subtitle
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
        if (label.StartsWith("Attack", StringComparison.OrdinalIgnoreCase)) return AvIcon.ArrowUpRight;
        if (label.StartsWith("Defend", StringComparison.OrdinalIgnoreCase) ||
            label.StartsWith("Defensive", StringComparison.OrdinalIgnoreCase)) return AvIcon.Shield;
        if (label.StartsWith("Garrison", StringComparison.OrdinalIgnoreCase)) return AvIcon.Building;
        if (label.StartsWith("Reserve", StringComparison.OrdinalIgnoreCase) ||
            label.StartsWith("To Reserve", StringComparison.OrdinalIgnoreCase)) return AvIcon.Clock;
        if (label.StartsWith("Fortify", StringComparison.OrdinalIgnoreCase)) return AvIcon.ShieldLock;
        if (label.StartsWith("Assign General", StringComparison.OrdinalIgnoreCase)) return AvIcon.Star;
        if (label.StartsWith("Deploy", StringComparison.OrdinalIgnoreCase)) return AvIcon.BuildingFactory;
        if (label.StartsWith("Accept Contract", StringComparison.OrdinalIgnoreCase)) return AvIcon.Clipboard;
        if (label.StartsWith("Aggressive", StringComparison.OrdinalIgnoreCase)) return AvIcon.ArrowUpRight;
        if (label.StartsWith("Balanced", StringComparison.OrdinalIgnoreCase)) return AvIcon.Scale;
        if (label.StartsWith("Take Command", StringComparison.OrdinalIgnoreCase)) return AvIcon.Crown;
        return accent ? AvIcon.Flag : AvIcon.Swords;
    }

    internal static void ShowVisual(RectTransform parent, Vector2 screen, MapContextCardVisual visual)
    {
        if (parent == null || visual == null) return;
        if (root == null || root.parent != parent) Build(parent);
        IsVisualMode = true;
        AvBind.Active(legacyRoot, false);
        AvBind.Active(visualRoot, true);
        root.gameObject.SetActive(true);

        Color ink = AvStyleHost.FuiColor("ink", AvTheme.TextPrimary);
        Color dim = AvStyleHost.FuiColor("ink-muted", AvTheme.Dim);
        Color hairline = AvStyleHost.FuiColor("hairline", AvTheme.Hairline);
        Color tone = visual.Tone.a > 0f ? visual.Tone : AvStyleHost.FuiColor("friendly", AvTheme.Friendly);
        Color ground = AvStyleHost.FuiColor("ground", AvTheme.Ground);

        rail.color = tone;
        AvIcons.Set(vAnchorIcon, visual.AnchorIcon, 20f);
        vAnchorIcon.color = tone;
        MfdChromeLay.Place(vAnchorIcon.rectTransform, new Rect(10f, -13f, 20f, 20f));

        bool hasPill = !string.IsNullOrEmpty(visual.StatusPill);
        float pillW = 0f;
        AvBind.Active(vPillFrame.rectTransform, hasPill);
        if (hasPill)
        {
            Color pillCol = visual.StatusPillColor.a > 0f ? visual.StatusPillColor : tone;
            AvText.Set(vPillText, visual.StatusPill);
            pillW = Mathf.Clamp(Mathf.Ceil(AvText.Width(vPillText)) + 14f, 52f, 102f);
            MfdChromeLay.Place(vPillFrame.rectTransform, new Rect(VisWidth - 8f - pillW, -4f, pillW, 22f));
            MfdChromeLay.Place(vPillText.rectTransform, new Rect(0f, 0f, pillW, 22f));
            vPillFrame.Paint(pillCol.WithAlpha(0.18f), pillCol.WithAlpha(0.85f));
            vPillText.color = pillCol;
        }

        float titleW = VisWidth - 36f - (hasPill ? pillW + 14f : 10f);
        AvText.Set(vTitle, visual.Title ?? string.Empty);
        vTitle.color = ink;
        MfdChromeLay.Place(vTitle.rectTransform, new Rect(35f, -2f, Mathf.Max(60f, titleW), 24f));

        AvText.Set(vSub, visual.Subline ?? string.Empty);
        vSub.color = dim;
        MfdChromeLay.Place(vSub.rectTransform, new Rect(35f, -23f, VisWidth - 45f, 22f));

        vBar.Value = Mathf.Clamp01(visual.BarValue01);
        vBar.Track = hairline.WithAlpha(0.45f);
        Color barCol = visual.BarColor.a > 0f ? visual.BarColor : tone;
        vBar.FillColor = vBar.FillEnd = barCol;
        vBar.SetVerticesDirty();
        MfdChromeLay.Place((RectTransform)vBar.transform, new Rect(8f, -VisHeadH + 3f, VisInner, 3f));

        float y = VisHeadH + 6f;

        // Pooled icon-chip strip (max 2 wrapped rows, zero-value chips are omitted by caller).
        int chipCount = Mathf.Min(visual.Chips.Count, MaxChips);
        vShownChips = 0;
        if (chipCount > 0)
        {
            float cx = 8f;
            float maxX = VisWidth - 8f;
            int chipRow = 0;
            for (int i = 0; i < chipCount; i++)
            {
                MapContextChip ch = visual.Chips[i];
                ChipSlot slot = vChips[i];
                AvIcons.Set(slot.Icon, ch.Icon, 13f);
                slot.Icon.color = ch.Color.a > 0f ? ch.Color : ink;
                AvText.Set(slot.Label, ch.Text ?? string.Empty);
                slot.Label.color = ink;
                float cw = Mathf.Clamp(Mathf.Ceil(AvText.Width(slot.Label)) + 24f, 38f, 114f);
                if (cx + cw > maxX && cx > 8.5f)
                {
                    if (chipRow >= 1) break;
                    chipRow++;
                    cx = 8f;
                    y += VisChipH + VisChipGap;
                }
                AvBind.Active(slot.Rect, true);
                MfdChromeLay.Place(slot.Rect, new Rect(cx, -y, cw, VisChipH));
                MfdChromeLay.Place(slot.Icon.rectTransform, new Rect(5f, -5.5f, 13f, 13f));
                MfdChromeLay.Place(slot.Label.rectTransform, new Rect(20f, -1f, cw - 23f, 22f));
                Color cBorder = ch.Color.a > 0f ? ch.Color.WithAlpha(0.55f) : hairline;
                slot.Back.Paint(ground.WithAlpha(0.75f), cBorder);
                slot.Back.SetLeftBar(2f, ch.Color.a > 0f ? ch.Color : tone);
                cx += cw + VisChipGap;
                vShownChips++;
            }
            y += VisChipH + 6f;
        }
        for (int i = vShownChips; i < MaxChips; i++) AvBind.Active(vChips[i].Rect, false);

        // Hero Primary CTA (full width, 30px).
        vHeroShown = visual.HasHero && !string.IsNullOrEmpty(visual.Hero.Label);
        AvBind.Active(vHero.Rect, vHeroShown);
        if (vHeroShown)
        {
            FillVisualRow(vHero, visual.Hero, 8f, y, VisInner, VisHeroH, primary: true, quiet: false);
            y += VisHeroH + 4f;
        }
        else
        {
            vHero.Invoke = null;
            vHero.TextValue = string.Empty;
        }

        // Compact 2-column secondary grid (26px).
        int secCount = Mathf.Min(visual.Secondary.Count, MaxSecButtons);
        vShownSec = secCount;
        float colW = (VisInner - VisChipGap) * 0.5f;
        for (int i = 0; i < secCount; i += 2)
        {
            bool single = i + 1 >= secCount;
            float w = single ? VisInner : colW;
            FillVisualRow(vSec[i], visual.Secondary[i], 8f, y, w, VisSecH, primary: false, quiet: false);
            if (!single)
                FillVisualRow(vSec[i + 1], visual.Secondary[i + 1], 8f + colW + VisChipGap, y, colW, VisSecH, primary: false, quiet: false);
            y += VisSecH + VisChipGap;
        }
        for (int i = secCount; i < MaxSecButtons; i++)
        {
            AvBind.Active(vSec[i].Rect, false);
            vSec[i].Invoke = null;
            vSec[i].TextValue = string.Empty;
        }
        if (secCount > 0) y += 2f;

        // Optional horizontal stance bar (only when 1+ friendly Army Groups selected).
        int stanceCount = Mathf.Min(visual.Stances.Count, MaxStanceButtons);
        vShownStances = stanceCount;
        if (stanceCount > 0)
        {
            float sw = (VisInner - (stanceCount - 1) * VisChipGap) / stanceCount;
            Color select = AvStyleHost.FuiColor("select", AvTheme.Accent);
            for (int i = 0; i < stanceCount; i++)
            {
                MapContextStanceItem st = visual.Stances[i];
                Row r = vStances[i];
                AvBind.Active(r.Rect, true);
                MfdChromeLay.Place(r.Rect, new Rect(8f + i * (sw + VisChipGap), -y, sw, VisStanceH));
                AvBind.Active(r.Icon.rectTransform, false);
                MfdChromeLay.Place(r.Label.rectTransform, new Rect(2f, -1f, sw - 4f, 22f));
                r.Label.alignment = TextAlignmentOptions.Center;
                AvText.Set(r.Label, st.Label ?? string.Empty);
                r.TextValue = st.Label ?? string.Empty;
                r.Invoke = st.Invoke;
                r.Tint = select;
                r.ActiveStyle = st.Active;
                r.PrimaryStyle = false;
                r.QuietStyle = false;
                r.Hover = false;
                PaintVisualRow(r);
            }
            y += VisStanceH + 5f;
        }
        for (int i = stanceCount; i < MaxStanceButtons; i++)
        {
            AvBind.Active(vStances[i].Rect, false);
            vStances[i].Invoke = null;
            vStances[i].TextValue = string.Empty;
        }

        // Single-row map utility footer (Center | Zoom | LZ).
        int footCount = Mathf.Min(visual.Footer.Count, MaxFooterButtons);
        vShownFooter = footCount;
        AvBind.Active(vFootRule.rectTransform, footCount > 0);
        if (footCount > 0)
        {
            vFootRule.color = hairline.WithAlpha(0.55f);
            MfdChromeLay.Place(vFootRule.rectTransform, new Rect(8f, -y, VisInner, 1f));
            y += 4f;
            float fw = (VisInner - (footCount - 1) * VisChipGap) / footCount;
            for (int i = 0; i < footCount; i++)
            {
                FillVisualRow(vFooter[i], visual.Footer[i], 8f + i * (fw + VisChipGap), y, fw, VisFootH, primary: false, quiet: true);
            }
            y += VisFootH + 5f;
        }
        else
        {
            y += 2f;
        }
        for (int i = footCount; i < MaxFooterButtons; i++)
        {
            AvBind.Active(vFooter[i].Rect, false);
            vFooter[i].Invoke = null;
            vFooter[i].TextValue = string.Empty;
        }

        ShownFacts = vShownChips;
        ShownSecondaryCount = vShownSec;
        ShownActions = (vHeroShown ? 1 : 0) + vShownSec + vShownStances + vShownFooter;
        ShownHeight = y;

        FinalizePlacement(parent, screen, VisWidth, y, tone);
    }

    internal static void Show(RectTransform parent, Vector2 screen, string head, string kindText, Color tone,
        List<MapMenuRow> facts, List<MapMenuAction> actions)
    {
        if (parent == null) return;
        if (root == null || root.parent != parent) Build(parent);
        IsVisualMode = false;
        AvBind.Active(visualRoot, false);
        AvBind.Active(legacyRoot, true);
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
            MfdChromeLay.Place(k.rectTransform, new Rect(x, -row, width, 22f));
            MfdChromeLay.Place(v.rectTransform, new Rect(x, -(row + 20f), width, 22f));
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
                MfdChromeLay.Place(g.rectTransform, new Rect(12f, -top, Inner - 4f, GroupH));
                top += GroupH;
            }
            bool pair = a.Half && i + 1 < actions.Count && actions[i + 1].Half && actions[i + 1].Group == a.Group;
            float width = pair ? (Inner - Gap) * .5f : Inner;
            Fill(RowAt(used++), a, 8f, top, width);
            if (pair) Fill(RowAt(used++), actions[++i], 8f + width + Gap, top, width);
            top += RowH + Gap;
        }
        Park(groups, labels);
        for (int i = used; i < rows.Count; i++)
        {
            rows[i].Rect.gameObject.SetActive(false);
            rows[i].TextValue = string.Empty;
        }
        ShownActions = actions.Count;
        ShownFacts = facts.Count;
        ShownSecondaryCount = 0;
        ShownHeight = top + 5f;

        FinalizePlacement(parent, screen, Width, ShownHeight, tone);
    }

    private static void FinalizePlacement(RectTransform parent, Vector2 screen, float width, float height, Color tone)
    {
        root.sizeDelta = new Vector2(width, height);
        MfdChromeLay.Place(back.rectTransform, new Rect(0f, 0f, width, height));
        MfdChromeLay.Place(rail.rectTransform, new Rect(1f, -8f, 3f, Mathf.Max(8f, height - 16f)));
        AvBind.Active(leader, true);
        AvBind.Active(pin, true);
        if (ToCanvas(parent, screen, out Vector2 at))
        {
            bool flip = at.x + Lead + width + Margin > parent.rect.width;
            float maxX = Mathf.Max(Margin, parent.rect.width - width - Margin);
            float minY = height + Margin;
            float maxY = Mathf.Max(minY, parent.rect.height - Margin);
            var corner = new Vector2(
                Mathf.Clamp(flip ? at.x - Lead - width : at.x + Lead, Margin, maxX),
                Mathf.Clamp(at.y - Lead, minY, maxY));
            Pin(at - corner, new Vector2(flip ? width : 0f, 0f), tone);
            motion.Play(corner);
        }
        MapUiPointer.Register(root);
        root.SetAsLastSibling();
    }

    internal static void Hide()
    {
        if (root == null || !root.gameObject.activeSelf) return;
        if (motion != null) motion.Stop();
        MapUiPointer.Unregister(root);
        root.gameObject.SetActive(false);
        for (int i = 0; i < rows.Count; i++) rows[i].Invoke = null;
        if (vHero != null) vHero.Invoke = null;
        for (int i = 0; i < MaxSecButtons; i++) if (vSec[i] != null) vSec[i].Invoke = null;
        for (int i = 0; i < MaxStanceButtons; i++) if (vStances[i] != null) vStances[i].Invoke = null;
        for (int i = 0; i < MaxFooterButtons; i++) if (vFooter[i] != null) vFooter[i].Invoke = null;
    }

    internal static void Destroy()
    {
        if (root != null)
        {
            MapUiPointer.Unregister(root);
            Object.Destroy(root.gameObject);
        }
        root = null;
        legacyRoot = null;
        visualRoot = null;
        rootGroup = null;
        motion = null;
        vHero = null;
        keys.Clear();
        values.Clear();
        groups.Clear();
        rows.Clear();
        Array.Clear(vChips, 0, vChips.Length);
        Array.Clear(vSec, 0, vSec.Length);
        Array.Clear(vStances, 0, vStances.Length);
        Array.Clear(vFooter, 0, vFooter.Length);
        ShownHeight = 0f;
        ShownActions = 0;
        ShownFacts = 0;
        ShownSecondaryCount = 0;
        IsVisualMode = false;
    }

    private static void Build(RectTransform parent)
    {
        Destroy();
        var go = new GameObject("NOAvionics.MapContext", typeof(RectTransform), typeof(CanvasGroup));
        root = go.GetComponent<RectTransform>();
        root.SetParent(parent, false);
        AvLay.Nest(root, true);
        root.anchorMin = root.anchorMax = Vector2.zero;
        root.pivot = new Vector2(0f, 1f);
        rootGroup = go.GetComponent<CanvasGroup>();
        rootGroup.alpha = 1f;
        rootGroup.blocksRaycasts = true;
        rootGroup.interactable = true;
        motion = go.AddComponent<CardMotion>();
        motion.Init(root, rootGroup);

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
        leader.raycastTarget = rail.raycastTarget = false;

        // Legacy container (non-Sector clicks).
        legacyRoot = AvLay.Child(root, "Legacy");
        AvLay.Fill(legacyRoot);
        title = AvText.Make(legacyRoot, "Title", AvTextRole.Head, "", TextAlignmentOptions.MidlineLeft);
        MfdChromeLay.Place(title.rectTransform, new Rect(12f, -4f, Inner - 4f, 24f));
        title.color = AvStyleHost.FuiColor("ink", AvTheme.TextPrimary);
        AvText.Fit(title, false);
        kind = AvText.Make(legacyRoot, "Kind", AvTextRole.Micro, "", TextAlignmentOptions.MidlineLeft);
        MfdChromeLay.Place(kind.rectTransform, new Rect(12f, -27f, Inner - 4f, 22f));
        AvText.Fit(kind, false);
        split = MfdChromeLay.Rule(legacyRoot, "Split", new Rect(8f, -50f, Inner, 1f), AvStyleHost.FuiColor("hairline", AvTheme.Hairline));
        title.raycastTarget = kind.raycastTarget = split.raycastTarget = false;

        // Visual-first Sector container.
        visualRoot = AvLay.Child(root, "Visual");
        AvLay.Fill(visualRoot);
        vAnchorIcon = AvIcons.Make(visualRoot, AvIcon.Territory, 20f, Color.white);
        vAnchorIcon.raycastTarget = false;

        vTitle = AvText.Make(visualRoot, "VTitle", AvTextRole.Head, "", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(vTitle, false);
        vTitle.textWrappingMode = TextWrappingModes.NoWrap;
        vTitle.overflowMode = TextOverflowModes.Ellipsis;
        vTitle.raycastTarget = false;

        vSub = AvText.Make(visualRoot, "VSub", AvTextRole.Micro, "", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(vSub, false);
        vSub.textWrappingMode = TextWrappingModes.NoWrap;
        vSub.overflowMode = TextOverflowModes.Ellipsis;
        vSub.raycastTarget = false;

        vPillFrame = AvFrame.Add(visualRoot, "VPill", default);
        vPillFrame.Radius = 0f;
        vPillFrame.Stroke = 1f;
        vPillFrame.raycastTarget = false;
        vPillText = AvText.Make(vPillFrame.rectTransform, "Text", AvTextRole.Micro, "", TextAlignmentOptions.Center);
        AvText.Fit(vPillText, false);
        vPillText.textWrappingMode = TextWrappingModes.NoWrap;
        vPillText.raycastTarget = false;

        var barGo = new GameObject("VBar", typeof(RectTransform), typeof(CanvasRenderer));
        barGo.transform.SetParent(visualRoot, false);
        vBar = barGo.AddComponent<AvGaugeGraphic>();
        vBar.Shape = AvGaugeShape.Bar;
        vBar.raycastTarget = false;

        for (int i = 0; i < MaxChips; i++)
        {
            RectTransform rt = AvLay.Child(visualRoot, "Chip" + i);
            AvFrame frame = AvFrame.Add(rt, "Back", default);
            frame.Radius = 0f;
            frame.Stroke = 1f;
            frame.raycastTarget = false;
            AvLay.Fill(frame.rectTransform);
            TMP_Text ic = AvIcons.Make(rt, AvIcon.Coins, 13f, Color.white);
            ic.raycastTarget = false;
            TMP_Text lb = AvText.Make(rt, "Label", AvTextRole.Micro, "", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(lb, false);
            lb.textWrappingMode = TextWrappingModes.NoWrap;
            lb.raycastTarget = false;
            AvBind.Active(rt, false);
            vChips[i] = new ChipSlot { Rect = rt, Back = frame, Icon = ic, Label = lb };
        }

        vHero = MakeVisualRow(visualRoot, "VHero", AvTextRole.Label);
        for (int i = 0; i < MaxSecButtons; i++) vSec[i] = MakeVisualRow(visualRoot, "VSec" + i, AvTextRole.Micro);
        for (int i = 0; i < MaxStanceButtons; i++) vStances[i] = MakeVisualRow(visualRoot, "VStance" + i, AvTextRole.Micro);
        vFootRule = MfdChromeLay.Rule(visualRoot, "VFootRule", new Rect(8f, 0f, VisInner, 1f), AvStyleHost.FuiColor("hairline", AvTheme.Hairline));
        vFootRule.raycastTarget = false;
        for (int i = 0; i < MaxFooterButtons; i++) vFooter[i] = MakeVisualRow(visualRoot, "VFoot" + i, AvTextRole.Micro);

        AvBind.Active(visualRoot, false);
    }

    private static Row MakeVisualRow(RectTransform parent, string name, AvTextRole role)
    {
        var row = new Row();
        row.Rect = AvLay.Child(parent, name);
        row.Back = AvFrame.Add(row.Rect, "Back", default);
        row.Back.Radius = 0f;
        row.Back.Stroke = 1f;
        AvLay.Fill(row.Back.rectTransform);
        row.Icon = AvIcons.Make(row.Rect, AvIcon.Target, 14f, Color.white);
        row.Icon.raycastTarget = false;
        row.Label = AvText.Make(row.Rect, "Label", role, "", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(row.Label, false);
        row.Label.textWrappingMode = TextWrappingModes.NoWrap;
        row.Label.overflowMode = TextOverflowModes.Ellipsis;
        row.Label.raycastTarget = false;
        AvHit hit = AvHit.On(row.Back);
        Row captured = row;
        hit.Hover = h => { captured.Hover = h; PaintVisualRow(captured); };
        hit.Click = e =>
        {
            if (e.button != PointerEventData.InputButton.Left || captured.Invoke == null) return;
            AvInput.Deselect();
            captured.Invoke.Invoke();
        };
        AvBind.Active(row.Rect, false);
        return row;
    }

    private static void FillVisualRow(Row r, MapContextActionItem item, float x, float y, float w, float h, bool primary, bool quiet)
    {
        AvBind.Active(r.Rect, true);
        MfdChromeLay.Place(r.Rect, new Rect(x, -y, w, h));
        float icSize = primary ? 16f : 13f;
        AvIcons.Set(r.Icon, item.Icon, icSize);
        AvBind.Active(r.Icon.rectTransform, true);
        AvText.Set(r.Label, item.Label ?? string.Empty);
        r.TextValue = item.Label ?? string.Empty;
        r.Invoke = item.Invoke;
        r.Tint = item.Tint.a > 0f ? item.Tint : AvStyleHost.FuiColor("select", AvTheme.Accent);
        r.PrimaryStyle = primary;
        r.ActiveStyle = false;
        r.QuietStyle = quiet;
        r.Hover = false;

        if (primary || quiet)
        {
            float contentW = icSize + 5f + Mathf.Min(AvText.Width(r.Label), w - icSize - 16f);
            float startX = Mathf.Max(6f, (w - contentW) * 0.5f);
            MfdChromeLay.Place(r.Icon.rectTransform, new Rect(startX, -(h - icSize) * 0.5f, icSize, icSize));
            MfdChromeLay.Place(r.Label.rectTransform, new Rect(startX + icSize + 5f, -(h - 22f) * 0.5f, Mathf.Max(20f, w - startX - icSize - 9f), 22f));
            r.Label.alignment = TextAlignmentOptions.MidlineLeft;
        }
        else
        {
            MfdChromeLay.Place(r.Icon.rectTransform, new Rect(7f, -(h - icSize) * 0.5f, icSize, icSize));
            MfdChromeLay.Place(r.Label.rectTransform, new Rect(25f, -(h - 22f) * 0.5f, Mathf.Max(20f, w - 29f), 22f));
            r.Label.alignment = TextAlignmentOptions.MidlineLeft;
        }
        PaintVisualRow(r);
    }

    private static void PaintVisualRow(Row r)
    {
        Color ink = AvStyleHost.FuiColor("ink", AvTheme.TextPrimary);
        Color dim = AvStyleHost.FuiColor("ink-muted", AvTheme.Dim);
        Color hairline = AvStyleHost.FuiColor("hairline", AvTheme.Hairline);
        Color ground = AvStyleHost.FuiColor("ground", AvTheme.Ground);
        Color select = r.Tint.a > 0f ? r.Tint : AvStyleHost.FuiColor("select", AvTheme.Accent);
        bool disabled = r.Invoke == null;

        if (disabled)
        {
            r.Back.Paint(ground.WithAlpha(0.50f), hairline.WithAlpha(0.40f));
            r.Back.SetLeftBar(0f, Color.clear);
            r.Icon.color = dim;
            r.Label.color = dim;
            return;
        }

        if (r.PrimaryStyle)
        {
            r.Back.Paint(select.WithAlpha(r.Hover ? 0.40f : 0.24f), select.WithAlpha(r.Hover ? 1f : 0.85f));
            r.Back.SetLeftBar(3f, select);
            r.Icon.color = Color.white;
            r.Label.color = Color.white;
        }
        else if (r.ActiveStyle)
        {
            r.Back.Paint(select.WithAlpha(0.32f), select.WithAlpha(0.95f));
            r.Back.SetLeftBar(0f, Color.clear);
            r.Label.color = Color.white;
        }
        else if (r.QuietStyle)
        {
            r.Back.Paint(r.Hover ? select.WithAlpha(0.22f) : Color.clear, r.Hover ? select.WithAlpha(0.60f) : Color.clear);
            r.Back.SetLeftBar(0f, Color.clear);
            r.Icon.color = r.Hover ? Color.white : dim;
            r.Label.color = r.Hover ? Color.white : ink;
        }
        else
        {
            AvRowChrome.Flat(r.Back, r.Hover);
            r.Icon.color = r.Hover ? Color.white : select;
            r.Label.color = r.Hover ? Color.white : ink;
        }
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
            TMP_Text t = AvText.Make(legacyRoot, role + " " + pool.Count, role, "", TextAlignmentOptions.MidlineLeft);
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
            row.Rect = AvLay.Child(legacyRoot, "Action " + rows.Count);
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
        row.TextValue = action.Label ?? string.Empty;
        row.Invoke = action.Invoke;
        row.Hover = false;
        Paint(row);
    }

    private static void Paint(Row row)
    {
        Color select = AvStyleHost.FuiColor("select", AvTheme.Accent);
        AvRowChrome.Flat(row.Back, row.Hover);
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
