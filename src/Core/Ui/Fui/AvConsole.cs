using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

public static class AvConsoleLook
{
    public static bool Grid = true, Orders = true, Clock = true, HoverHelp = true, Art = true;
    public static float Opacity = 1f;
    public static int Revision { get; private set; }
    public static void Changed() => Revision++;
}

public sealed class AvConsole
{
    private readonly float width;
    private float height;
    private readonly AvFrame frame;
    private readonly Image headerBack, headerTopBar, headerRule, idRail;
    private readonly AvFrame idPlate, pagePlate;
    private readonly RectTransform idBadge, pageBadge;
    private readonly TMP_Text idText, titleText, pageText;
    private readonly RectTransform live, bodyRect, viewport;
    private readonly CanvasGroup opacity;
    private readonly AvScrollView scrollView;
    private readonly RectTransform[] pageRects;
    private readonly Canvas[] pageCanvases;
    private readonly GraphicRaycaster[] pageRaycasters;
    private readonly AvFlow[] flows;
    private readonly Image scanCover;
    private readonly string name;
    private string pageTitle;
    private string[] pageNames;
    private AvFx scanFx;
    private AvChip[] chips = Array.Empty<AvChip>();
    private bool chipsShown = true;
    private AvMetric[] metrics = Array.Empty<AvMetric>();
    private AvTabBar tabs;
    private AvPart headerBand;
    private AvPart pageBand;
    private int bandPage = -1;
    private readonly AvGroundGraphic graticule;
    private readonly RawImage consoleArt;
    private float bodyHeight;
    private readonly string[][] orders;
    private readonly string id;

    private static readonly List<AvConsole> all = new List<AvConsole>(16);
    private bool parked, unparked;
    private int lookRevision = -1, shownCounterPage = -2;
    private float scanUntil;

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
        orders = new string[PageCount][];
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
        AvLay.Fill(frame.rectTransform);

        AvFrost.Add(surface, "Frost", .14f, 1f);
        headerBack = AvLay.Solid(Root, "Header", Color.clear);
        headerTopBar = AvLay.Solid(Root, "HeaderAccent", Color.clear);
        headerRule = AvLay.Solid(Root, "HeaderRule", Color.clear);
        idRail = AvLay.Solid(Root, "IdRail", Color.clear);

        idBadge = AvLay.Child(Root, "IdBadge");
        idPlate = AvFrame.Add(idBadge, "IdPlate", AvChamfer.Diagonal(4f));
        AvLay.Fill(idPlate.rectTransform);
        idText = AvText.Make(idBadge, "Id", AvTextRole.DataStrong, id, TextAlignmentOptions.Center);
        AvText.Fit(idText, false);
        AvLay.Fill(idText.rectTransform);

        titleText = AvText.Make(Root, "Title", AvTextRole.Title, title);
        AvText.Fit(titleText, false);

        pageBadge = AvLay.Child(Root, "PageBadge");
        pagePlate = AvFrame.Add(pageBadge, "PagePlate", AvChamfer.Diagonal(3f));
        AvLay.Fill(pagePlate.rectTransform);
        pageText = AvText.Make(pageBadge, "PageIndex", AvTextRole.DataSmall, "", TextAlignmentOptions.Center);
        AvText.Fit(pageText, false);
        AvLay.Fill(pageText.rectTransform);
        AvBind.Active(pageBadge, PageCount > 1);

        live = AvLay.Child(Root, "Live");
        AvLay.Nest(live, true);

        bodyRect = AvLay.Child(Root, "Body");
        scrollView = new AvScrollView(bodyRect, false);
        viewport = scrollView.Viewport;
        var gridGo = new GameObject("Graticule", typeof(RectTransform), typeof(CanvasRenderer));
        gridGo.transform.SetParent(viewport, false);
        graticule = gridGo.AddComponent<AvGroundGraphic>();
        graticule.raycastTarget = false;

        Texture2D picture = AvBundle.ConsoleArt(this.id);
        if (picture != null)
        {
            var artGo = new GameObject("Art", typeof(RectTransform), typeof(CanvasRenderer));
            artGo.transform.SetParent(graticule.transform, false);
            consoleArt = artGo.AddComponent<RawImage>();
            consoleArt.texture = picture;
            consoleArt.raycastTarget = false;
            consoleArt.enabled = false;
        }

        pageRects = new RectTransform[PageCount];
        pageCanvases = new Canvas[PageCount];
        pageRaycasters = new GraphicRaycaster[PageCount];
        flows = new AvFlow[PageCount];
        for (int i = 0; i < PageCount; i++)
        {
            pageRects[i] = AvLay.Child(viewport, "Page " + (i + 1));
            pageCanvases[i] = AvLay.Nest(pageRects[i], true);
            pageRaycasters[i] = pageRects[i].GetComponent<GraphicRaycaster>();
            flows[i] = new AvFlow(pageRects[i], Ticker, w);
            flows[i].HeightChanged += SeatGround;
        }

        scanCover = AvLay.Solid(Root, "HeaderSweep", Color.clear);
        scanCover.enabled = false;

        Footer = new AvFooter(Root);
        AvLay.Nest(Footer.Rect, false);
        Root.gameObject.AddComponent<AvHelpScope>().Footer = Footer;
        Ticker.Register(Footer);
        Ticker.Frame = Animate;
        Ticker.Add(-1, AvTickRate.Slow, Footer.Tick);
        Ticker.Add(-1, AvTickRate.Slow, RefreshLook);
        Ticker.Add(-1, AvTickRate.Fast, Unpark);
        Ticker.Shown = Wake;
        if (Application.isPlaying && PageCount > 1) { all.Add(this); AvFxDriver.EnsureRunning(); }
        Restyle();
        Ticker.Register(new AvRestyleHook(Restyle));
    }

    public static AvConsole Build(RectTransform host, string id, string title, int pages,
        float width = AvTokens.PanelWidth, float height = AvTokens.PanelHeight) =>
        new AvConsole(host, id, title, pages, width, height);

    public void SetTitle(string t) { pageTitle = t; ShowTitle(); }

    private void ShowTitle()
    {
        string t = !string.IsNullOrEmpty(pageTitle) ? pageTitle : KeyName?.Invoke(id) ?? name;
        AvText.Set(titleText, t);
        bool showId = id.Length > 0 && !string.Equals(t, id, StringComparison.OrdinalIgnoreCase);
        AvBind.Active(idBadge, showId);
        idPlate.enabled = idText.enabled = showId;
        float idW = showId ? Mathf.Clamp(AvText.Width(idText) + 14f, 48f, 68f) : 0f;
        if (showId) AvLay.Place(idBadge, 10f, 6f, idW, AvGridTokens.Header - 12f);

        bool showCounter = PageCount > 1;
        AvBind.Active(pageBadge, showCounter);
        const float counterW = 56f;
        if (showCounter)
        {
            AvLay.Place(pageBadge, width - AvGridTokens.Pad - counterW, 6f, counterW, AvGridTokens.Header - 12f);
            int pageIdx = Mathf.Clamp(CurrentPage, 0, PageCount - 1);
            if (shownCounterPage != pageIdx)
            {
                shownCounterPage = pageIdx;
                AvText.Set(pageText, string.Format("{0:00} / {1:00}", pageIdx + 1, PageCount));
            }
        }

        float left = showId ? 10f + idW + 10f : 14f;
        float right = showCounter ? AvGridTokens.Pad + counterW + 8f : AvGridTokens.Pad;
        AvLay.Place(titleText.rectTransform, left, 2f, Mathf.Max(0f, width - left - right), AvGridTokens.Header - 4f);
    }

    public static Func<string, string> KeyName;
    public static Func<string, bool> PressKey;

    private static readonly Dictionary<string, AvConsole> byId = new Dictionary<string, AvConsole>(16);
    private static readonly Dictionary<string, string> pendingPage = new Dictionary<string, string>(4);

    internal static void ClearRegistry()
    {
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

    public bool ShowPage(string page)
    {
        if (pageNames == null || string.IsNullOrEmpty(page)) return false;
        for (int i = 0; i < pageNames.Length; i++)
        {
            if (!string.Equals(pageNames[i], page, StringComparison.OrdinalIgnoreCase)) continue;
            if (tabs != null) tabs.Select(i); else SetPage(i);
            return true;
        }
        return false;
    }

    public AvChip[] Chips(int count)
    {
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

    internal void PageBand(int page, AvPart band)
    {
        bandPage = page;
        pageBand = band;
        Ticker.Register(band);
        Layout();
    }

    public void Relayout() => Layout();

    public void SetHeight(float value)
    {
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
            offset.y = Mathf.Clamp(offset.y, 0f, Mathf.Max(0f, flows[CurrentPage].ContentHeight - bodyHeight));
            pageRects[CurrentPage].anchoredPosition = offset;
        }
        SeatGround();
    }

    public void Orders(int page, params string[] lines)
    {
        if (page < 0 || page >= PageCount) return;
        orders[page] = lines;
        if (page == CurrentPage) Footer.SetOrders(lines);
    }

    public void SetPage(int index)
    {
        index = Mathf.Clamp(index, 0, PageCount - 1);
        if (!pageRects[index].gameObject.activeSelf) pageRects[index].gameObject.SetActive(true);
        for (int i = 0; i < PageCount; i++)
        {
            bool on = i == index;
            if (pageCanvases[i].enabled != on) pageCanvases[i].enabled = on;
            if (pageRaycasters[i] != null && pageRaycasters[i].enabled != on) pageRaycasters[i].enabled = on;
        }
        scrollView.Scroll.content = pageRects[index];
        Ticker.ActivePage = index;
        if (tabs != null && tabs.Selected != index) tabs.Select(index, false);
        bool changed = CurrentPage != index;
        CurrentPage = index;
        ShowTitle();
        if (changed)
        {
            Footer.SetOrders(orders[index]);
            if (pageBand != null) Layout();
            PageChanged?.Invoke(index);
        }

        flows[CurrentPage].Relayout();
        scrollView.Scroll.StopMovement();
        scrollView.Scroll.verticalNormalizedPosition = 1f;
        SeatGround();
    }

    private void RefreshLook()
    {
        if (lookRevision == AvConsoleLook.Revision) return;
        lookRevision = AvConsoleLook.Revision;
        Restyle();
        Footer.Relook();
    }

    private void SeatGround()
    {
        if (CurrentPage < 0) return;
        float room = bodyHeight - flows[CurrentPage].ContentHeight - 20f;
        bool visible = room >= 44f && (AvConsoleLook.Grid || (consoleArt != null && AvConsoleLook.Art));
        RectTransform band = graticule.rectTransform;
        band.gameObject.SetActive(visible);
        if (!visible) return;
        float h = Mathf.Min(room, 104f);
        float w = Mathf.Max(0f, width - 2f * AvGridTokens.Pad);
        AvLay.Place(band, AvGridTokens.Pad, bodyHeight - h - 8f, w, h);
        graticule.enabled = AvConsoleLook.Grid;
        if (consoleArt == null) return;
        consoleArt.enabled = AvConsoleLook.Art;
        float aspect = (float)consoleArt.texture.width / consoleArt.texture.height;
        float aw = Mathf.Min(w * .60f, h * aspect);
        AvLay.Place(consoleArt.rectTransform, w - aw, h - aw / aspect, aw, aw / aspect);
    }

    public void Finish()
    {
        Layout();
        foreach (AvFlow f in flows) f.Relayout();
        SetPage(CurrentPage < 0 ? 0 : CurrentPage);
        if (pendingPage.TryGetValue(id, out string wanted)) { pendingPage.Remove(id); ShowPage(wanted); }
    }

    private void Layout()
    {
        float pad = AvGridTokens.Pad, y = 0f, inner = width - 2f * pad;
        AvLay.Place(headerBack.rectTransform, 0f, 0f, width, AvGridTokens.Header);
        AvLay.Place(headerTopBar.rectTransform, 0f, 0f, width, 2f);
        AvLay.Place(headerRule.rectTransform, 0f, AvGridTokens.Header - 1f, width, 1f);
        AvLay.Place(idRail.rectTransform, 0f, 2f, 3f, AvGridTokens.Header - 3f);
        ShowTitle();
        y += AvGridTokens.Header + 6f;

        AvLay.Place(live, 0f, 0f, width, height);
        if (headerBand != null)
        {
            float bandH = headerBand.Measure(inner);
            headerBand.Place(new AvSlot(pad, y, inner, bandH));
            y += bandH + 4f;
        }
        if (tabs != null)
        {
            bool redundant = PageCount == 1 && pageNames != null &&
                (string.Equals(pageNames[0], name, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(pageNames[0], id, StringComparison.OrdinalIgnoreCase));
            tabs.Rect.gameObject.SetActive(!redundant);
            if (!redundant)
            {
                float th = tabs.Measure(inner);
                tabs.Place(new AvSlot(pad, y, inner, th));
                y += th + 5f;
            }
        }
        foreach (AvChip chip in chips) chip.Rect.gameObject.SetActive(chipsShown);
        if (chipsShown && chips.Length > 0)
        {
            float cw = AvFlowMath.ColumnWidth(inner, chips.Length, 4f);
            for (int i = 0; i < chips.Length; i++) chips[i].Place(new AvSlot(pad + i * (cw + 4f), y, cw, AvGridTokens.ChipStrip));
            y += AvGridTokens.ChipStrip + 6f;
        }
        bool usePageBand = pageBand != null && CurrentPage == bandPage;
        if (pageBand != null)
        {
            pageBand.SetShown(usePageBand);
            foreach (AvMetric metric in metrics) metric.SetShown(!usePageBand);
        }
        if (usePageBand)
        {
            float bandH = pageBand.Measure(inner);
            pageBand.Place(new AvSlot(pad, y, inner, bandH));
            y += bandH + 5f;
        }
        else if (metrics.Length > 0)
        {
            float mw = AvFlowMath.ColumnWidth(inner, metrics.Length, 4f);
            for (int i = 0; i < metrics.Length; i++) metrics[i].Place(new AvSlot(pad + i * (mw + 4f), y, mw, AvGridTokens.Metric));
            y += AvGridTokens.Metric + 6f;
        }

        float footerH = Footer.Measure(width);
        Footer.Place(new AvSlot(0f, height - footerH, width, footerH));
        float bodyH = Mathf.Max(0f, height - footerH - y);
        AvLay.Place(bodyRect, 0f, y, width, bodyH);
        bodyHeight = bodyH;
        scrollView.Place(width, bodyH);
        foreach (AvFlow f in flows) f.ViewportHeight = bodyH;
        AvLay.Place(scanCover.rectTransform, 0f, 0f, width, AvGridTokens.Header);
        SeatGround();
    }

    internal static void ParkHidden()
    {
        for (int i = all.Count - 1; i >= 0; i--)
        {
            AvConsole c = all[i];
            if (c.Root == null) { all.RemoveAt(i); continue; }
            if (c.unparked || c.parked || c.CurrentPage < 0 || c.Root.gameObject.activeInHierarchy) continue;
            c.parked = true;
            for (int p = 0; p < c.PageCount; p++)
                if (p != c.CurrentPage) c.pageRects[p].gameObject.SetActive(false);
        }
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
            return;
        }
        parked = false;
        unparked = true;
    }

    private void StartScan()
    {
        if (AvFxPacking.Resolve(AvFxKind.Scan, AvFxDriver.Tier, AvFxDriver.ReducedMotion) == AvFxKind.None) return;
        if (AvFxDriver.FxMaterial == null) return;
        if (scanFx == null) scanFx = AvFx.On(scanCover);
        scanCover.color = AvStyleHost.FuiBorder("id-plate", AvInk.Select).WithAlpha(.22f);
        scanCover.enabled = true;
        scanFx.Play(AvFxKind.Scan, .3f);
        scanUntil = Time.unscaledTime + AvFxPacking.DurationOf(AvFxKind.Scan);
    }

    private void Animate()
    {
        if (!scanCover.enabled) return;
        if (Time.unscaledTime >= scanUntil ||
            AvFxPacking.Resolve(AvFxKind.Scan, AvFxDriver.Tier, AvFxDriver.ReducedMotion) == AvFxKind.None)
        {
            scanCover.enabled = false;
            if (scanFx != null) scanFx.Clear();
        }
    }

    private void Wake() => StartScan();

    private void Restyle()
    {
        opacity.alpha = Mathf.Clamp(AvConsoleLook.Opacity, .1f, 1f);
        AvStyle c = AvStyleHost.FuiStyle("console");
        frame.Paint(AvStyleHost.Resolve(c.Background, AvTheme.Ground), AvStyleHost.Resolve(c.Border, AvTheme.Frame));
        AvStyle h = AvStyleHost.FuiStyle("header");
        headerBack.color = AvStyleHost.Resolve(h.Background, AvTheme.Surface);
        headerRule.color = AvStyleHost.Resolve(h.Border, AvTheme.Hairline);
        AvStyle p = AvStyleHost.FuiStyle("id-plate");
        Color plateBorder = AvStyleHost.Resolve(p.Border, AvInk.Select);
        headerTopBar.color = plateBorder;
        idPlate.Paint(AvStyleHost.Resolve(p.Background, AvTheme.SurfaceRaised), plateBorder);
        idText.color = AvStyleHost.Resolve(p.Color, AvTheme.TextPrimary);
        titleText.color = AvStyleHost.FuiInk("title", AvTheme.TextPrimary);
        idRail.color = plateBorder;
        AvStyle m = AvStyleHost.FuiStyle("metric");
        pagePlate.Paint(AvStyleHost.Resolve(m.Background, AvTheme.SurfaceInert), AvStyleHost.Resolve(m.Border, AvTheme.Hairline));
        pageText.color = AvStyleHost.FuiInk("page-index", AvTheme.Dim);
        Color grid = AvStyleHost.FuiFill("console-ground", AvTheme.Hairline.WithAlpha(0.3f));
        graticule.color = grid.WithAlpha(AvBundle.OverlayAlpha(grid.a));
        if (consoleArt != null)
        {
            Color ink = AvStyleHost.FuiInk("console-ground", AvTheme.RailInfo.WithAlpha(.32f));
            consoleArt.color = ink.WithAlpha(AvBundle.OverlayAlpha(ink.a));
        }
        SeatGround();
        scrollView.Restyle();
    }
}
