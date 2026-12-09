using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

public static class AvAmbient
{
    public const int Lines = 3;

    public static Func<int, string> Status;

    internal static string Line(int index)
    {
        if (Status == null) return "";
        try { return Status(index) ?? ""; }
        catch (Exception ex) { ModLog.WarnOnce("AvAmbient.Line", ex); Status = null; return ""; }
    }
}

public sealed class AvHelpScope : MonoBehaviour
{
    internal AvFooter Footer;
    public void Show(string text, string controlName = null) => Footer?.SetHint(text, controlName);
    public void Clear() => Footer?.SetHint(null);
}

public sealed class AvHelpTip : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    private string text;
    private bool hovered;
    private AvHelpScope scope;

    public TMP_Text Label;

    public string Text
    {
        get => text;
        set { if (text == value) return; text = value; if (hovered && scope != null) { if (string.IsNullOrEmpty(value)) scope.Clear(); else Show(); } }
    }

    public static AvHelpTip Attach(GameObject target, string text, TMP_Text label = null)
    {
        if (target == null) return null;
        if (!string.IsNullOrEmpty(text) && target.TryGetComponent<Graphic>(out var graphic) && !graphic.raycastTarget)
            graphic.raycastTarget = true;
        if (!target.TryGetComponent<AvHelpTip>(out var tip)) tip = target.AddComponent<AvHelpTip>();
        if (label != null) tip.Label = label;
        tip.Text = text;
        return tip;
    }

    private void Show() => scope.Show(text, Label != null ? Label.text : null);

    public void OnPointerEnter(PointerEventData e)
    {
        hovered = true;
        if (scope == null) scope = GetComponentInParent<AvHelpScope>();
        if (string.IsNullOrEmpty(text)) return;
        if (scope != null) Show();
    }

    public void OnPointerExit(PointerEventData e)
    {
        hovered = false;
        if (scope != null) scope.Clear();
    }

    private void OnDisable()
    {
        hovered = false;
        if (scope != null) scope.Clear();
    }
}

public sealed class AvFooter : AvPart
{
    private const float TagW = 28f, StatusH = 17f, Top = 8f, Bottom = 6f, PadX = 14f;
    private const int Dwell = 16;

    private readonly Image back, topRule;
    private readonly AvFooterGraphic art;
    private readonly AvFrame tag;
    private readonly RectTransform badge;
    private readonly TMP_Text text, name, order, sop, tagText, statusIcon;
    private readonly TMP_Text[] status = new TMP_Text[AvAmbient.Lines];
    private AvState state;
    private string baseValue = "", baseText = "", hint, hintName = "";
    private string[] orders;
    private int orderIndex, orderTicks;
    private bool statusShown = true, statusAvailable, orderOnly, inRestyle;
    private float width = AvTokens.PanelWidth, height = AvGridTokens.Footer;

    public AvFooter(RectTransform parent)
    {
        Rect = AvLay.Child(parent, "Footer");
        back = AvLay.Solid(Rect, "Back", Color.clear); AvLay.Fill(back.rectTransform);
        topRule = AvLay.Solid(Rect, "TopRule", Color.clear);
        var artGo = new GameObject("Art", typeof(RectTransform), typeof(CanvasRenderer));
        artGo.transform.SetParent(Rect, false);
        AvLay.Fill((RectTransform)artGo.transform);
        art = artGo.AddComponent<AvFooterGraphic>();
        art.raycastTarget = false;

        badge = AvLay.Child(Rect, "TipBadge");
        tag = AvFrame.Add(badge, "TipTag", default); tag.Radius = 0f; tag.Stroke = 0f; AvLay.Fill(tag.rectTransform);
        tagText = AvText.Make(badge, "TipWord", AvTextRole.Micro, "SYS", TextAlignmentOptions.Center);
        AvText.Fit(tagText, false);
        AvLay.Fill(tagText.rectTransform);
        statusIcon = AvIcons.Make(badge, AvIcon.InfoCircle, 16f, Color.white);
        AvLay.Fill(statusIcon.rectTransform);

        name = AvText.Make(Rect, "TipName", AvTextRole.Label);
        AvText.Fit(name, false);
        text = AvText.Make(Rect, "Text", AvTextRole.Prose, "", TextAlignmentOptions.TopLeft, true);
        AvText.Fit(text, true);
        sop = AvText.Make(Rect, "OrdersTag", AvTextRole.Micro, "TIP");
        AvText.Fit(sop, false);
        order = AvText.Make(Rect, "Order", AvTextRole.ProseSmall, "", TextAlignmentOptions.TopLeft, true);
        for (int i = 0; i < status.Length; i++)
        {
            status[i] = AvText.Make(Rect, "Status" + i, AvTextRole.DataSmall, "",
                i == 0 ? TextAlignmentOptions.MidlineLeft : i == status.Length - 1 ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.Center);
            AvText.Fit(status[i], false);
        }
        ShowStatus(false);
        Arrange();
        Restyle();
    }

    public void Set(string value, AvState s = AvState.Inert)
    {
        string next = value ?? "";
        if (baseValue == next && state == s) return;
        baseValue = next;
        state = s;
        baseText = CleanFooter ? next : AvStates.Glyph(s) + next;
        if (hint == null && AvText.Set(text, baseText)) Arrange();
        Restyle();
    }

    public void SetHint(string value, string controlName = null)
    {
        string next = string.IsNullOrEmpty(value) || !AvConsoleLook.HoverHelp ? null : value;
        string nextName = next == null ? "" : Clean(controlName);
        if (hint == next && hintName == nextName) return;
        hint = next; hintName = nextName;
        AvText.Set(text, hint ?? baseText);
        AvText.Set(name, hintName);
        ShowStatus(statusAvailable);
        Arrange();
        Restyle();
    }

    public void SetOrders(string[] lines)
    {
        if (lines != null && lines.Length == 0) lines = null;
        if (ReferenceEquals(lines, orders)) return;
        orders = lines; orderIndex = 0; orderTicks = 0;
        Arrange();
    }

    public void Tick()
    {
        bool any = false, turned = false;

        for (int i = 0; i < status.Length; i++)
        {
            string line = AvAmbient.Line(i);
            AvText.Set(status[i], line);
            any |= line.Length > 0;
        }
        if (hint == null)
        {
            if (orders != null && orders.Length > 1 && ++orderTicks >= Dwell)
            {
                orderTicks = 0;
                orderIndex = (orderIndex + 1) % orders.Length;
                turned = true;
            }
        }
        if (ShowStatus(any) | turned) Arrange();
    }

    private static bool CleanFooter => AvStyleHost.Theme == AvThemeId.Tactical || AvConsoleLook.DockedInRail;

    private bool ShowStatus(bool on)
    {
        statusAvailable = on;
        on &= hint == null && AvConsoleLook.Clock && width >= 300f && height >= AvGridTokens.Footer
            && !CleanFooter;
        if (on == statusShown) return false;
        statusShown = on;
        foreach (TMP_Text line in status) line.enabled = on;
        return true;
    }

    public void Relook()
    {
        if (!AvConsoleLook.HoverHelp && hint != null) SetHint(null);
        Restyle();
    }

    public override void Place(AvSlot slot)
    {
        base.Place(slot);
        width = slot.W; height = slot.H;
        bool compact = height < 36f;
        text.enableWordWrapping = !compact;
        text.alignment = compact ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.TopLeft;
        ShowStatus(statusAvailable);
        Arrange();
    }

    private void Arrange()
    {
        bool compact = height < 36f, hovering = hint != null;
        bool tactical = CleanFooter;
        float badgeW = tactical ? 16f : TagW;
        float indent = PadX + badgeW + 8f;
        float colW = Mathf.Max(0f, width - indent - PadX);
        float readingHeight = height - (statusShown ? StatusH : 0f);
        AvLay.Place(topRule.rectTransform, 0f, 0f, width, 1f);
        if (statusShown)
        {
            float statusW = (width - 2f * PadX) / status.Length;
            for (int i = 0; i < status.Length; i++)
                AvLay.Place(status[i].rectTransform, PadX + i * statusW, height - StatusH, statusW, StatusH);
        }
        float tagH = Mathf.Min(16f, Mathf.Max(0f, height));
        AvLay.Place(badge, PadX, compact ? (height - tagH) * .5f : Top + 1f, badgeW, tagH);

        bool named = hovering && !compact && hintName.Length > 0;
        name.enabled = named;
        float y = compact ? 0f : Top;
        if (named) { AvLay.Place(name.rectTransform, indent, Top, colW, 14f); y = Top + 15f; }
        float room = compact ? height : Mathf.Max(0f, readingHeight - y - Bottom);

        float textH = room;
        bool showOrder = false;
        if (!tactical && !compact && !hovering && orders != null && AvConsoleLook.Orders)
        {
            float statusH = baseText.Length > 0 ? Mathf.Min(AvText.Height(text, colW), room) : 0f;
            float oy = y + statusH + (statusH > 0f ? 3f : 0f), oroom = readingHeight - Bottom - oy;
            for (int k = 0; k < orders.Length && !showOrder && oroom >= 14f; k++)
            {
                int i = (orderIndex + k) % orders.Length;
                if (string.IsNullOrWhiteSpace(orders[i])) continue;
                AvText.Set(order, orders[i]);
                if (AvText.Height(order, colW) <= oroom + 1f) { orderIndex = i; showOrder = true; }
            }
            if (showOrder)
            {
                textH = statusH;
                AvLay.Place(order.rectTransform, indent, oy, colW, oroom);
                float gy = Mathf.Max(oy + 1f, Top + 20f);
                AvLay.Place(sop.rectTransform, PadX, gy, TagW, 16f);
                art.SetPips(orders.Length, orderIndex, PadX, Mathf.Min(gy + 17f, readingHeight - 3f), TagW);
            }
        }
        order.enabled = showOrder;
        bool nextOrderOnly = showOrder && baseText.Length == 0;
        bool showBadge = hovering || showOrder || baseValue.Length > 0;
        AvBind.Active(badge, showBadge);
        sop.enabled = showOrder && !nextOrderOnly && !tactical;
        if (!showOrder) art.SetPips(0, 0, 0f, 0f, 0f);
        bool singleTactical = tactical && !compact && !hovering && !showOrder && !named && baseText.Length > 0 && AvText.Height(text, colW) <= 22f;
        if (singleTactical)
        {
            float th = Mathf.Min(room, Mathf.Max(18f, AvText.Height(text, colW)));
            float centerY = (height - th) * 0.5f;
            AvLay.Place(badge, PadX, (height - tagH) * 0.5f, badgeW, tagH);
            AvLay.Place(text.rectTransform, indent, centerY, colW, th);
        }
        else
        {
            AvLay.Place(text.rectTransform, indent, y, colW, compact ? height : textH);
        }
        art.SetLayout(tactical ? 0f : (showBadge ? TagW : 0f), statusShown ? readingHeight : -1f);

        if (orderOnly != nextOrderOnly) { orderOnly = nextOrderOnly; Restyle(); }
    }

    private static string Clean(string label)
    {
        if (string.IsNullOrEmpty(label)) return "";
        string s = label.Replace('\n', ' ').Trim();
        return s.StartsWith("//") ? s.Substring(2).TrimStart() : s;
    }

    public override float Measure(float width) =>
        CleanFooter ? 26f : AvGridTokens.Footer;

    public override void Restyle()
    {
        if (inRestyle) return;
        inRestyle = true;
        try
        {
            bool tactical = CleanFooter;
            string expectedBase = tactical ? baseValue : AvStates.Glyph(state) + baseValue;
            if (baseText != expectedBase)
            {
                baseText = expectedBase;
                if (hint == null) AvText.Set(text, baseText);
            }
            bool isAlert = state == AvState.Danger || state == AvState.Caution;
            bool isHover = hint != null;
            bool quietRest = tactical && !isHover && !isAlert;
            AvStyle s = AvStyleHost.FuiStyle("footer", state);
            Color restBg = AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground).WithAlpha(0.95f);
            back.color = quietRest ? restBg : AvStyleHost.Resolve(s.Background, AvTheme.SurfaceInert).WithAlpha(1f);
            Color hairline = AvStyleHost.FuiColor("hairline", AvTheme.Hairline);
            topRule.color = quietRest ? hairline.WithAlpha(0.55f) : hairline;
            Color muted = AvStyleHost.FuiColor("ink-muted", AvTheme.Disabled);
            text.color = quietRest
                ? muted
                : AvStyleHost.Resolve(isHover ? AvStyleHost.FuiStyle("title").Color : s.Color, AvTheme.Dim);

            bool tip = isHover || orderOnly;
            AvState slabState = tip ? AvState.Info : state == AvState.Inert ? AvState.Ready : state;
            Color slab = AvStyleHost.FuiFill("slab", slabState, AvTheme.Accent);
            AvIcon glyph = state == AvState.Danger ? AvIcon.AlertCircle : state == AvState.Caution ? AvIcon.AlertTriangle : AvIcon.InfoCircle;
            AvIcons.Set(statusIcon, glyph, 16f);
            statusIcon.enabled = tactical;
            statusIcon.color = isAlert ? slab : isHover ? AvStyleHost.FuiColor("select", AvTheme.Accent) : muted;
            tag.Fill = !tactical;
            tag.Paint(slab.WithAlpha(.16f), Color.clear);
            tagText.color = tactical ? Color.clear : slab;
            AvText.Set(tagText, tip ? "TIP" : "SYS");
            name.color = AvStyleHost.FuiInk("title", AvTheme.TextPrimary);
            order.color = AvStyleHost.FuiInk("page-index", AvTheme.Dim);
            sop.color = AvStyleHost.FuiInk("section-caption", AvTheme.Disabled);
            art.Paint(slab, AvStyleHost.FuiFill("decor", AvTheme.Hairline), AvStyleHost.FuiFill("slab", AvState.Info, AvTheme.RailInfo));
            status[0].color = AvStyleHost.FuiInk("title", AvTheme.TextPrimary);
            for (int i = 1; i < status.Length; i++) status[i].color = AvStyleHost.FuiInk("page-index", AvTheme.Dim);
            ShowStatus(statusAvailable);
            Arrange();
        }
        finally { inRestyle = false; }
    }
}

public sealed class AvFooterGraphic : MaskableGraphic
{
    private const float PipW = 5f, PipH = 2f, PipGap = 2f;
    private Color accent = Color.white, rule = Color.white, pipOn = Color.white;
    private float tagW, telemetryTop = -1f, pipX, pipTop, pipRoom;
    private int pips, pipIndex;

    public void Paint(Color accentColor, Color ruleColor, Color pipColor)
    {
        if (accentColor == accent && ruleColor == rule && pipColor == pipOn) return;
        accent = accentColor; rule = ruleColor; pipOn = pipColor;
        SetVerticesDirty();
    }

    public void SetLayout(float tagWidth, float telemetryTop)
    {
        if (Mathf.Approximately(tagWidth, tagW) && Mathf.Approximately(this.telemetryTop, telemetryTop)) return;
        tagW = tagWidth; this.telemetryTop = telemetryTop;
        SetVerticesDirty();
    }

    public void SetPips(int count, int index, float x, float top, float room)
    {
        if (count == pips && index == pipIndex && Mathf.Approximately(x, pipX) && Mathf.Approximately(top, pipTop) && Mathf.Approximately(room, pipRoom)) return;
        pips = count; pipIndex = index; pipX = x; pipTop = top; pipRoom = room;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        Rect r = GetPixelAdjustedRect();
        if (r.width < 40f || r.height < 4f) return;
        float x0 = r.xMin + AvGridTokens.Pad;
        if (tagW > 0f) AvMesh.Quad(vh, x0, r.yMax - 2f, x0 + tagW, r.yMax, accent);
        if (telemetryTop >= 0f && r.height > 24f)
        {
            float y = r.yMax - telemetryTop;
            AvMesh.Quad(vh, x0, y, r.xMax - AvGridTokens.Pad, y + .65f, rule);
        }
        if (pips < 2) return;
        int shown = Mathf.Min(pips, Mathf.FloorToInt((pipRoom + PipGap) / (PipW + PipGap)));
        if (shown < 2) return;
        float y1 = r.yMax - pipTop, y0 = y1 - PipH;
        Color off = rule;
        off.a *= 0.4f;
        for (int i = 0; i < shown; i++)
        {
            float px = r.xMin + pipX + i * (PipW + PipGap);
            AvMesh.Quad(vh, px, y0, px + PipW, y1, i == pipIndex % shown ? pipOn : off);
        }
    }
}
