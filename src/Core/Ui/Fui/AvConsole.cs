using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

public static class AvConsoleLook
{
    public static bool Clock = true, Art = true;
    public static bool DockedInRail;
    public static float Opacity = 1f;
    public static int Revision { get; private set; }
    public static void Changed() => Revision++;

    public static void SetDockedInRail(bool docked)
    {
        if (DockedInRail == docked) return;
        DockedInRail = docked;
        Changed();
    }
}

/// <summary>
/// The frame of a cockpit panel (MFD page): header, tabs, status chips, scrolling pages and footer; also opens another
/// panel by its key and keeps unseen tabs from costing frame time.
/// </summary>
public sealed class AvConsole
{
    internal const float HeaderH = 58f;
    private const float HeaderPadX = 18f, TitleIconSize = 28f, ScrollBottomInset = 12f;
    private readonly float width;
    private float height;
    private readonly AvFrame frame;
    private readonly Image headerRule, edge;
    private readonly TMP_Text titleText, titleIcon;
    private readonly RectTransform live, bodyRect, viewport;
    private readonly CanvasGroup opacity;
    private readonly AvScrollView scrollView;
    private readonly RectTransform[] pageRects;
    private readonly Canvas[] pageCanvases;
    private readonly GraphicRaycaster[] pageRaycasters;
    private readonly AvFlow[] flows;
    private readonly string name;
    private string pageTitle;
    private string[] pageNames;
    private AvChip[] chips = Array.Empty<AvChip>();
    private bool chipsShown = true, flush;
    private AvIcon ownIcon = AvIcon.None;
    private AvMetric[] metrics = Array.Empty<AvMetric>();
    private AvTabBar tabs;
    private AvPart headerBand, headerRight;
    private float headerRightMaxW = 200f;
    private float bodyHeight, footerHeight;
    private readonly string id;

    private static readonly List<AvConsole> all = new List<AvConsole>(16);
    private static readonly List<MaskableGraphic> clipBuffer = new List<MaskableGraphic>(256);
    private bool parked, unparked;
    private readonly RectMask2D pageMask;
    private bool hiddenUnclipped;
    private int lookRevision = -1;
    private int motionRevision = -1;

    public RectTransform Root { get; }
    public AvTicker Ticker { get; }
    public AvFooter Footer { get; }
    public int PageCount { get; }
    public int CurrentPage { get; private set; } = -1;

    public event Action<int> PageChanged;

    private AvConsole(RectTransform host, string id, string title, int pages, float w, float h)
    {
        width = w; height = h; PageCount = System.Math.Max(1, pages);
        this.id = id ?? "";
        name = title ?? "";
        if (this.id.Length > 0) byId[this.id] = this;
        Root = AvLay.Child(host, "AvConsole " + id);
        AvLay.Place(Root, 0f, 0f, w, h);
        AvLay.Nest(Root, true);
        Ticker = Root.gameObject.AddComponent<AvTicker>();
        Ticker.Console = this;

        var surface = AvLay.Child(Root, "Surface");
        AvLay.Fill(surface);
        opacity = surface.gameObject.AddComponent<CanvasGroup>();
        opacity.blocksRaycasts = false;
        frame = AvFrame.Add(surface, "Frame", default);
        frame.Radius = 0f; frame.Stroke = 1f; frame.Shade = .3f; frame.Bracket = 0f;
        AvLay.Fill(frame.rectTransform);
        edge = AvLay.Solid(surface, "Edge", Color.clear);
        edge.raycastTarget = false;
        AvLay.Place(edge.rectTransform, w - 2f, 0f, 2f, h);

        headerRule = AvLay.Solid(Root, "HeaderRule", Color.clear);
        headerRule.raycastTarget = false;
        titleIcon = AvIcons.Make(Root, AvIcon.None, TitleIconSize, Color.clear);
        titleIcon.raycastTarget = false;
        titleText = AvText.Make(Root, "Title", AvTextRole.Headline, title ?? "");
        titleText.raycastTarget = false;
        AvText.Fit(titleText, false);

        live = AvLay.Child(Root, "Live");
        AvLay.Nest(live, false);

        bodyRect = AvLay.Child(Root, "Body");
        scrollView = new AvScrollView(bodyRect, false);
        viewport = scrollView.Viewport;
        pageMask = viewport.GetComponent<RectMask2D>();

        pageRects = new RectTransform[PageCount];
        pageCanvases = new Canvas[PageCount];
        pageRaycasters = new GraphicRaycaster[PageCount];
        flows = new AvFlow[PageCount];
        for (int i = 0; i < PageCount; i++)
        {
            pageRects[i] = AvLay.Child(viewport, "Page " + (i + 1));
            pageCanvases[i] = AvLay.Nest(pageRects[i], true);
            pageCanvases[i].enabled = false;
            pageRaycasters[i] = pageRects[i].GetComponent<GraphicRaycaster>();
            if (pageRaycasters[i] != null) pageRaycasters[i].enabled = false;
            flows[i] = new AvFlow(pageRects[i], Ticker, w, side: AvGridTokens.Side);
            flows[i].HeightChanged += SeatGround;
        }

        Footer = new AvFooter(Root);
        AvLay.Nest(Footer.Rect, false);
        Ticker.Register(Footer);
        Footer.SizeChanged += Layout;
        Ticker.Add(-1, AvTickRate.Slow, Footer.Tick);
        Ticker.Add(-1, AvTickRate.Slow, RefreshLook);
        Ticker.Add(-1, AvTickRate.Fast, Unpark);
        Ticker.Add(-1, AvTickRate.Fast, UnclipHidden);
        Ticker.Shown += () => hiddenUnclipped = false;
        if (Application.isPlaying && PageCount > 1) all.Add(this);
        Restyle();
        Ticker.Register(new AvRestyleHook(Restyle));
    }

    public static AvConsole Build(RectTransform host, string id, string title, int pages,
        float width = AvTokens.PanelWidth, float height = AvTokens.PanelHeight) =>
        new AvConsole(host, id, title, pages, width, height);

    public void SetTitle(string t) { pageTitle = t; ShowTitle(); }

    /// <summary>For a console outside the MFD rail that is still part of one pane: its own title icon, and no outline.</summary>
    public void SetFlush(AvIcon icon) { ownIcon = icon; flush = true; Restyle(); ShowTitle(); }

    public void SetEyebrow(string eyebrow)
    {
        _ = eyebrow;
    }

    public void HeaderRight(AvPart part, float maxWidth = 220f)
    {
        headerRight = part;
        headerRightMaxW = Mathf.Max(40f, maxWidth);
        if (part != null && part.Rect != null)
        {
            EnsureLiveRaycaster();
            part.Rect.SetParent(live, false);
        }
        Ticker.Register(part);
        Layout();
    }

    private void EnsureLiveRaycaster()
    {
        if (live != null && live.GetComponent<GraphicRaycaster>() == null)
            live.gameObject.AddComponent<GraphicRaycaster>();
    }

    private float ReservedHeaderRightWidth()
    {
        if (headerRight != null && headerRight.Shown) return Mathf.Min(headerRightMaxW, Mathf.Max(40f, width * .62f)) + 8f;
        if (chipsShown && chips.Length == 1) return Mathf.Min(172f, width * 0.36f) + 8f;
        return 0f;
    }

    private void ShowTitle()
    {
        string title = !string.IsNullOrEmpty(pageTitle) ? pageTitle : KeyName?.Invoke(id) ?? name;
        AvText.Set(titleText, title);
        AvIcon icon = ownIcon != AvIcon.None ? ownIcon : KeyIcon?.Invoke(id) ?? AvIcon.None;
        AvBind.Active(titleIcon, icon != AvIcon.None);
        if (icon != AvIcon.None)
        {
            AvIcons.Set(titleIcon, icon, TitleIconSize);
            AvLay.Place(titleIcon.rectTransform, HeaderPadX, (HeaderH - TitleIconSize) * .5f, TitleIconSize, TitleIconSize);
        }
        float titleLeft = HeaderPadX + (icon != AvIcon.None ? TitleIconSize + 10f : 0f);
        float available = Mathf.Max(1f, width - titleLeft - HeaderPadX - ReservedHeaderRightWidth());
        AvLay.Place(titleText.rectTransform, titleLeft, 0f, available, HeaderH);
    }

    public static Func<string, string> KeyName;
    public static Func<string, AvIcon> KeyIcon;
    public static Func<string, bool> PressKey;

    private static readonly Dictionary<string, AvConsole> byId = new Dictionary<string, AvConsole>(16);
    private static readonly Dictionary<string, string> pendingPage = new Dictionary<string, string>(4);

    internal void Unregister()
    {
        // A replacement may have claimed this id before Unity destroys its previous root.
        if (byId.TryGetValue(id, out AvConsole current) && ReferenceEquals(current, this))
            byId.Remove(id);
        all.Remove(this);
        PageChanged = null;
    }

    internal static void ClearRegistry()
    {
        AvControl.ClearPendingSeats();
        byId.Clear();
        all.Clear();
        pendingPage.Clear();
    }

    public static AvConsole Find(string id) =>
        id != null && byId.TryGetValue(id, out AvConsole c) && c.Root != null ? c : null;

    public static void Open(string key, string page = null)
    {
        if (string.IsNullOrEmpty(key)) return;
        PressKey?.Invoke(key);
        if (string.IsNullOrEmpty(page)) return;
        AvConsole c = Find(key);
        if (c == null) pendingPage[key] = page;
        else c.ShowPage(page);
    }

    public bool StepPage(int delta)
    {
        if (PageCount <= 1 || delta == 0) return false;
        int start = CurrentPage < 0 ? 0 : CurrentPage;
        int dir = delta > 0 ? 1 : -1;
        for (int step = 1; step < PageCount; step++)
        {
            int next = (start + dir * step + PageCount * 4) % PageCount;
            if (tabs?.IsHidden(next) == true) continue;
            if (tabs != null) tabs.Select(next); else SetPage(next);
            return true;
        }
        return false;
    }

    public bool ShowPage(string page)
    {
        if (pageNames == null || string.IsNullOrEmpty(page)) return false;
        for (int i = 0; i < pageNames.Length; i++)
        {
            if (!string.Equals(pageNames[i], page, StringComparison.OrdinalIgnoreCase)) continue;
            if (tabs?.IsHidden(i) == true) return false;
            if (tabs != null) tabs.Select(i); else SetPage(i);
            return true;
        }
        return false;
    }

    public AvChip[] Chips(int count)
    {
        EnsureLiveRaycaster();
        chips = new AvChip[Mathf.Clamp(count, 1, 3)];
        for (int i = 0; i < chips.Length; i++) { chips[i] = new AvChip(live); Ticker.Register(chips[i]); }
        Layout();
        return chips;
    }

    public void SetChipsShown(bool shown)
    {
        if (chipsShown == shown) return;
        chipsShown = shown;
        Layout();
    }

    public AvMetric[] Metrics(params string[] keys)
    {
        int n = Mathf.Clamp(keys.Length, 1, 4);
        metrics = new AvMetric[n];
        for (int i = 0; i < n; i++) { metrics[i] = new AvMetric(live, keys[i]); Ticker.Register(metrics[i]); }
        Layout();
        return metrics;
    }

    public AvTabBar Tabs(params (AvIcon icon, string label)[] items)
    {
        tabs = new AvTabBar(Root, items, SetPage);
        tabs.HeightChanged += Layout;
        if (items.Length == PageCount)
        {
            pageNames = new string[items.Length];
            for (int i = 0; i < items.Length; i++) pageNames[i] = items[i].label ?? "";
        }
        Ticker.Register(tabs);
        Layout();
        return tabs;
    }

    public AvFlow Page(int index) => flows[Mathf.Clamp(index, 0, PageCount - 1)];

    public void HeaderBand(AvPart band)
    {
        headerBand = band;
        Ticker.Register(band);
        Layout();
    }

    public void Relayout() => Layout();

    public void SetHeight(float value)
    {
        if (lookRevision != AvConsoleLook.Revision) RefreshLook();
        if (float.IsNaN(value) || float.IsInfinity(value)) return;
        value = Mathf.Max(0f, value);
        if (Mathf.Abs(value - height) < .5f) return;
        Vector2 offset = CurrentPage >= 0 ? pageRects[CurrentPage].anchoredPosition : Vector2.zero;
        height = value;
        Root.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
        Layout();
        if (CurrentPage >= 0 && Root.gameObject.activeInHierarchy) flows[CurrentPage].Relayout();
        scrollView.Scroll.StopMovement();
        if (CurrentPage >= 0)
        {
            float viewH = ScrollViewportHeight(flows[CurrentPage]);
            offset.y = Mathf.Clamp(offset.y, 0f, Mathf.Max(0f, flows[CurrentPage].ContentHeight - viewH));
            pageRects[CurrentPage].anchoredPosition = offset;
        }
        SeatGround();
    }


    public void SetTabTip(int index, string text) => tabs?.SetTip(index, text);

    public void SetPage(int index)
    {
        index = Mathf.Clamp(index, 0, PageCount - 1);
        if (tabs?.IsHidden(index) == true) return;
        if (!pageRects[index].gameObject.activeSelf) pageRects[index].gameObject.SetActive(true);
        for (int i = 0; i < PageCount; i++)
        {
            bool on = i == index;
            if (pageCanvases[i].enabled != on)
            {
                pageCanvases[i].enabled = on;
                if (on) Reclip(i);
            }
            if (pageRaycasters[i] != null && pageRaycasters[i].enabled != on) pageRaycasters[i].enabled = on;
        }
        hiddenUnclipped = false;
        scrollView.Scroll.content = pageRects[index];
        Ticker.ActivePage = index;
        if (tabs != null && tabs.Selected != index) tabs.Select(index, false);
        bool changed = CurrentPage != index;
        CurrentPage = index;
        ShowTitle();
        if (changed)
        {
            AvTip.Dismiss();
            PageChanged?.Invoke(index);
        }

        flows[CurrentPage].Relayout();
        scrollView.Scroll.StopMovement();
        scrollView.Scroll.verticalNormalizedPosition = 1f;
        SeatGround();
        if (Application.isPlaying && Root.gameObject.activeInHierarchy) Ticker.TickNow(slow: false);
    }

    private void RefreshLook()
    {
        bool lookChanged = lookRevision != AvConsoleLook.Revision;
        bool motionChanged = motionRevision != AvMotion.Revision;
        if (!lookChanged && !motionChanged) return;
        lookRevision = AvConsoleLook.Revision;
        motionRevision = AvMotion.Revision;
        Restyle();
        if (motionChanged) Ticker.RestyleAll();
        Footer.Restyle();
    }

    private float ScrollViewportHeight(AvFlow flow)
    {
        if (flow == null) return bodyHeight;
        bool scrollable = bodyHeight > ScrollBottomInset && flow.ContentHeight > bodyHeight + 0.5f;
        return scrollable ? bodyHeight - ScrollBottomInset : bodyHeight;
    }

    private void SeatGround()
    {
        if (CurrentPage < 0) return;
        float viewH = ScrollViewportHeight(flows[CurrentPage]);
        scrollView.Place(width, viewH);
    }

    public void Finish()
    {
        if (lookRevision != AvConsoleLook.Revision) RefreshLook();
        Layout();
        foreach (AvFlow f in flows) f.Relayout();
        SetPage(CurrentPage < 0 ? 0 : CurrentPage);
        if (pendingPage.TryGetValue(id, out string wanted)) { pendingPage.Remove(id); ShowPage(wanted); }
    }

    private void Layout()
    {
        float pad = AvGridTokens.Side, inner = width - 2f * pad;
        const float headerH = HeaderH;
        ShowTitle();
        AvLay.Place(headerRule.rectTransform, 0f, headerH - 1f, width, 1f);
        float y = headerH;

        AvLay.Place(live, 0f, 0f, width, height);
        if (headerRight != null && headerRight.Shown)
        {
            float hrW = Mathf.Min(headerRightMaxW, Mathf.Max(40f, width * 0.62f));
            float hrH = Mathf.Min(headerH - 12f, headerRight.Measure(hrW));
            headerRight.Place(new AvSlot(width - HeaderPadX - hrW, (headerH - hrH) * 0.5f, hrW, hrH));
        }

        bool showTabs = false;
        if (tabs != null)
        {
            bool redundant = PageCount == 1 && pageNames != null &&
                (string.Equals(pageNames[0], name, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(pageNames[0], id, StringComparison.OrdinalIgnoreCase));
            showTabs = !redundant;
            tabs.Rect.gameObject.SetActive(showTabs);
            if (showTabs)
            {
                float tabW = inner;
                float th = tabs.Measure(tabW);
                tabs.Place(new AvSlot(pad, y, tabW, th));
                y += th;
            }
        }
        headerRule.enabled = !showTabs;
        y += 8f;
        if (headerBand != null && headerBand.Shown)
        {
            float bandH = headerBand.Measure(inner);
            headerBand.Place(new AvSlot(pad, y, inner, bandH));
            y += bandH + 4f;
        }

        foreach (AvChip chip in chips) chip.Rect.gameObject.SetActive(chipsShown);
        if (chipsShown && chips.Length == 1 && headerRight == null)
        {
            float cw = Mathf.Min(172f, width * 0.36f);
            chips[0].RightAlignPill = true;
            chips[0].Place(new AvSlot(width - HeaderPadX - cw, (headerH - 22f) * 0.5f, cw, 22f));
        }
        else if (chipsShown && chips.Length > 0)
        {
            float cw = AvFlowMath.ColumnWidth(inner, chips.Length, 4f);
            for (int i = 0; i < chips.Length; i++)
            {
                chips[i].RightAlignPill = false;
                chips[i].Place(new AvSlot(pad + i * (cw + 4f), y, cw, 22f));
            }
            y += 22f + 6f;
        }

        if (metrics.Length > 0)
        {
            float mw = AvFlowMath.ColumnWidth(inner, metrics.Length, 6f);
            float mh = metrics[0].Measure(mw);
            for (int i = 0; i < metrics.Length; i++) metrics[i].Place(new AvSlot(pad + i * (mw + 6f), y, mw, mh));
            y += mh + 6f;
        }

        float footerH = Footer.Measure(width);
        Footer.Place(new AvSlot(0f, height - footerH, width, footerH));
        float bodyH = Mathf.Max(0f, height - footerH - y);
        AvLay.Place(bodyRect, 0f, y, width, bodyH);
        bodyHeight = bodyH;
        footerHeight = footerH;
        scrollView.Place(width, bodyH);
        foreach (AvFlow f in flows) f.ViewportHeight = bodyH;
        SeatGround();
    }

    internal static void ParkHidden()
    {
        for (int i = all.Count - 1; i >= 0; i--)
        {
            AvConsole c = all[i];
            if (c.Root == null) { all.RemoveAt(i); continue; }
            if (c.parked || c.unparked || c.CurrentPage < 0 || c.Root.gameObject.activeInHierarchy) continue;
            c.parked = true;
            for (int p = 0; p < c.PageCount; p++)
                if (p != c.CurrentPage) c.pageRects[p].gameObject.SetActive(false);
        }
    }

    // A hidden page's canvas is disabled, so its graphics need no clipping, yet registered with the viewport's
    // RectMask2D they are culled every frame. UGUI registers them again on enable, so this re-runs after a show.
    private void UnclipHidden()
    {
        if (hiddenUnclipped || CurrentPage < 0) return;
        hiddenUnclipped = true;
        for (int i = 0; i < PageCount; i++)
            if (i != CurrentPage && !pageCanvases[i].enabled) Unclip(i);
    }

    private void Unclip(int page)
    {
        if (pageMask == null) return;
        pageRects[page].GetComponentsInChildren(clipBuffer);
        for (int g = 0; g < clipBuffer.Count; g++) pageMask.RemoveClippable(clipBuffer[g]);
        clipBuffer.Clear();
    }

    // Puts a shown page's graphics back under their masks now, so it is clipped on its first frame.
    private void Reclip(int page)
    {
        pageRects[page].GetComponentsInChildren(clipBuffer);
        for (int g = 0; g < clipBuffer.Count; g++) clipBuffer[g].RecalculateClipping();
        clipBuffer.Clear();
    }

    private void Unpark()
    {
        if (unparked) return;
        if (!parked)
        {
            unparked = true;
            return;
        }
        for (int i = 0; i < PageCount; i++)
        {
            if (pageRects[i].gameObject.activeSelf) continue;
            pageRects[i].gameObject.SetActive(true);
            hiddenUnclipped = false;
            return;
        }
        parked = false;
        unparked = true;
    }

    private void Restyle()
    {
        opacity.alpha = Mathf.Clamp(AvConsoleLook.Opacity, .1f, 1f);
        AvStyle c = AvStyleHost.FuiStyle("console");
        frame.Stroke = flush || AvConsoleLook.DockedInRail ? 0f : 1f;
        frame.Paint(AvStyleHost.Resolve(c.Background, AvTheme.SurfaceInert), AvStyleHost.Resolve(c.Border, AvTheme.Hairline));
        edge.color = AvStyleHost.FuiColor("select", AvTheme.Accent).WithAlpha(.4f);
        headerRule.color = AvStyleHost.FuiColor("hairline", AvTheme.Hairline);
        titleIcon.color = AvInk.Ink;
        titleText.color = AvStyleHost.FuiInk("title", AvTheme.TextPrimary);
        SeatGround();
        scrollView.Restyle();
        if (footerHeight > 0f && Mathf.Abs(Footer.Measure(width) - footerHeight) > 0.5f) Layout();
    }
}
