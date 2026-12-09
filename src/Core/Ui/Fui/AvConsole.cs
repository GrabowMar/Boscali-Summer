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

public sealed class AvConsole
{
    private const float HeaderPadX = 16f, ScrollBottomInset = 12f;
    private readonly float width;
    private float height;
    private readonly AvFrame frame;
    private readonly Image headerBack, headerRule, headerRuleAccent, idPlate, idRail;
    private readonly TMP_Text idText, eyebrowText, titleText;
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
    private AvPart headerBand, headerRight;
    private float headerRightMaxW = 200f;
    private AvPart pageBand;
    private int bandPage = -1;
    private readonly AvGroundGraphic graticule;
    private readonly RawImage consoleArt;
    private readonly RawImage glassCoat;
    private readonly RawImage headerCarbon;
    private float bodyHeight, bodyTop, footerHeight;

    // A console whose page sizes its rows to the viewport: a host gives it the full height, never its content height.
    public bool FillHeight;
    private readonly string[][] orders;
    private readonly string id;

    private static readonly List<AvConsole> all = new List<AvConsole>(16);
    private bool parked, unparked;
    private int lookRevision = -1;
    private int fxRevision = -1;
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
        frame.Radius = 0f; frame.Stroke = 1f; frame.Bracket = 0f;
        AvLay.Fill(frame.rectTransform);

        AvFrost.Add(surface, "Frost", .14f, 1f);
        glassCoat = AvTextures.AttachBacking(surface, "GlassCoat", AvTextures.GlassCoat, Color.clear);
        if (glassCoat != null) glassCoat.rectTransform.SetAsLastSibling();
        headerBack = AvLay.Solid(Root, "Header", Color.clear);
        headerCarbon = AvTextures.AttachBacking(headerBack.rectTransform, "TexHeaderCarbon", AvTextures.HeaderCarbon, Color.clear, 0f, new Vector2(1.1f, 1f));
        headerRule = AvLay.Solid(Root, "HeaderRule", Color.clear);
        headerRuleAccent = AvLay.Solid(Root, "HeaderRuleAccent", Color.clear);
        idPlate = AvLay.Solid(Root, "IdPlate", Color.clear);
        idRail = AvLay.Solid(Root, "IdRail", Color.clear);
        idText = AvText.Make(Root, "Id", AvTextRole.DataStrong, id, TextAlignmentOptions.Center);
        AvText.Fit(idText, false);
        idPlate.enabled = idRail.enabled = idText.enabled = false;
        eyebrowText = AvText.Make(Root, "Eyebrow", AvTextRole.Label, "");
        AvText.Fit(eyebrowText, false);
        eyebrowText.enabled = false;
        titleText = AvText.Make(Root, "Title", AvTextRole.Headline, (title ?? "").ToUpperInvariant());
        AvText.Fit(titleText, false);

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

    public void SetEyebrow(string eyebrow)
    {
        _ = eyebrow;
    }

    public void HeaderRight(AvPart part, float maxWidth = 220f)
    {
        headerRight = part;
        headerRightMaxW = Mathf.Max(40f, maxWidth);
        if (part != null && part.Rect != null) part.Rect.SetParent(live, false);
        Ticker.Register(part);
        Layout();
    }

    private float ReservedHeaderRightWidth()
    {
        if (headerRight != null && headerRight.Shown) return headerRightMaxW + 8f;
        if (chipsShown && chips.Length == 1) return Mathf.Min(172f, width * 0.36f) + 8f;
        return 0f;
    }

    private void ShowTitle()
    {
        eyebrowText.enabled = false;
        AvText.Set(eyebrowText, "");
        string raw = !string.IsNullOrEmpty(pageTitle) ? pageTitle : KeyName?.Invoke(id) ?? name;
        AvText.Set(titleText, (raw ?? "").ToUpperInvariant());
        idPlate.enabled = idText.enabled = false;
        idRail.enabled = true;
        const float railW = 3f, railH = 18f, railGap = 8f;
        float rightReserve = ReservedHeaderRightWidth();
        float titleW = Mathf.Max(60f, width - 2f * HeaderPadX - railW - railGap - rightReserve);
        AvLay.Place(idRail.rectTransform, HeaderPadX, (40f - railH) * 0.5f, railW, railH);
        AvLay.Place(titleText.rectTransform, HeaderPadX + railW + railGap, 6f, titleW, 28f);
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

    // The height that shows the open page whole, chrome included, capped at room. A page with grow parts and a
    // FillHeight console take all of the room.
    public float FitHeight(float room)
    {
        if (FillHeight || CurrentPage < 0) return room;
        AvFlow page = flows[CurrentPage];
        page.Settle();
        return page.Grows ? room : Mathf.Min(room, bodyTop + page.ContentHeight + footerHeight);
    }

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
        bool lookChanged = lookRevision != AvConsoleLook.Revision;
        bool fxChanged = fxRevision != AvFxDriver.Revision;
        if (!lookChanged && !fxChanged) return;
        lookRevision = AvConsoleLook.Revision;
        fxRevision = AvFxDriver.Revision;
        Restyle();
        if (fxChanged) Ticker.RestyleAll();
        Footer.Relook();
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
        bool cleanGround = AvStyleHost.Theme == AvThemeId.Tactical || AvConsoleLook.DockedInRail;
        float room = viewH - flows[CurrentPage].ContentHeight - 20f;
        bool showGrid = !cleanGround && room >= 44f && AvConsoleLook.Grid;
        bool showArt = consoleArt != null && AvConsoleLook.Art && AvFxDriver.Tier != AvFxTier.Off &&
            (cleanGround ? viewH >= 80f : room >= 44f);
        bool visible = showGrid || showArt;
        RectTransform band = graticule.rectTransform;
        band.gameObject.SetActive(visible);
        if (!visible)
        {
            graticule.enabled = false;
            if (consoleArt != null) consoleArt.enabled = false;
            return;
        }
        float h = cleanGround ? Mathf.Min(Mathf.Max(room, 140f), Mathf.Min(200f, viewH - 16f)) : Mathf.Min(room, 104f);
        float w = Mathf.Max(0f, width - 2f * AvGridTokens.Pad);
        AvLay.Place(band, AvGridTokens.Pad, viewH - h - 8f, w, h);
        graticule.enabled = showGrid;
        if (consoleArt == null) return;
        consoleArt.enabled = showArt;
        if (!showArt || consoleArt.texture == null) return;
        ApplyConsoleArtTint(cleanGround);
        float aspect = (float)consoleArt.texture.width / consoleArt.texture.height;
        float aw = Mathf.Min(w * (cleanGround ? .64f : .60f), h * aspect);
        AvLay.Place(consoleArt.rectTransform, w - aw, h - aw / aspect, aw, aw / aspect);
    }

    private void ApplyConsoleArtTint(bool cleanGround)
    {
        if (consoleArt == null) return;
        Color ink = AvStyleHost.FuiInk("console-ground", AvTheme.RailInfo.WithAlpha(.32f));
        float a = cleanGround ? 0.095f : ink.a;
        consoleArt.color = ink.WithAlpha(AvBundle.OverlayAlpha(a));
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
        float pad = AvGridTokens.Pad, inner = width - 2f * pad;
        const float headerH = 40f;
        AvLay.Place(headerBack.rectTransform, 0f, 0f, width, headerH);
        ShowTitle();
        headerRule.enabled = true;
        headerRuleAccent.enabled = true;
        AvLay.Place(headerRule.rectTransform, 0f, headerH - 1f, width, 1f);
        AvLay.Place(headerRuleAccent.rectTransform, 0f, headerH - 2f, 48f, 2f);
        float y = headerH + 4f;

        AvLay.Place(live, 0f, 0f, width, height);
        if (headerRight != null && headerRight.Shown)
        {
            float hrW = Mathf.Min(headerRightMaxW, Mathf.Max(40f, width * 0.48f));
            float hrH = headerRight.Measure(hrW);
            headerRight.Place(new AvSlot(width - HeaderPadX - hrW, (headerH - hrH) * 0.5f, hrW, hrH));
        }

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
            bool showTabs = !redundant;
            tabs.Rect.gameObject.SetActive(showTabs);
            if (showTabs)
            {
                float tabW = width - 2f * HeaderPadX;
                float th = tabs.Measure(tabW);
                tabs.Place(new AvSlot(HeaderPadX, y, tabW, th));
                y += th + 4f;
            }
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
        bodyTop = y;
        footerHeight = footerH;
        scrollView.Place(width, bodyH);
        foreach (AvFlow f in flows) f.ViewportHeight = bodyH;
        AvLay.Place(scanCover.rectTransform, 0f, 0f, width, headerH);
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
        Color select = AvStyleHost.FuiColor("select", AvTheme.Accent);
        AvStyle c = AvStyleHost.FuiStyle("console");
        frame.Stroke = AvConsoleLook.DockedInRail ? 0f : 1f;
        frame.SetBracket(AvConsoleLook.DockedInRail ? 0f : 6f, select.WithAlpha(0.28f));
        frame.Paint(AvStyleHost.Resolve(c.Background, AvTheme.SurfaceInert), AvStyleHost.Resolve(c.Border, AvTheme.Hairline));
        headerBack.color = Color.white;
        AvSurfaceGradient.Apply(headerBack, new Color(0.10f, 0.19f, 0.28f, 0.95f), new Color(0.04f, 0.08f, 0.12f, 0.95f));
        headerRule.color = AvStyleHost.FuiColor("hairline", AvTheme.Hairline);
        headerRuleAccent.color = select;
        idRail.color = select;
        eyebrowText.color = AvStyleHost.FuiInk("page-index", AvTheme.Disabled);
        titleText.color = AvStyleHost.FuiInk("title", AvTheme.TextPrimary);
        Color grid = AvStyleHost.FuiFill("console-ground", AvTheme.Hairline.WithAlpha(0.3f));
        graticule.color = grid.WithAlpha(AvBundle.OverlayAlpha(grid.a));
        bool fxOn = AvFxDriver.Tier != AvFxTier.Off;
        if (glassCoat != null)
        {
            Texture2D coatTex = AvTextures.GlassCoat;
            Color coatTint = Color.Lerp(Color.white, select, 0.25f).WithAlpha(0.05f);
            glassCoat.texture = coatTex;
            glassCoat.color = fxOn ? coatTint : Color.clear;
            glassCoat.enabled = fxOn && coatTex != null;
        }
        if (headerCarbon != null)
        {
            Texture2D carbonTex = AvTextures.HeaderCarbon;
            Color carbonTint = Color.Lerp(Color.white, select, 0.2f).WithAlpha(0.055f);
            headerCarbon.texture = carbonTex;
            headerCarbon.color = fxOn ? carbonTint : Color.clear;
            headerCarbon.enabled = fxOn && carbonTex != null;
        }
        ApplyConsoleArtTint(AvStyleHost.Theme == AvThemeId.Tactical || AvConsoleLook.DockedInRail);
        SeatGround();
        scrollView.Restyle();
        if (footerHeight > 0f && Mathf.Abs(Footer.Measure(width) - footerHeight) > 0.5f) Layout();
    }
}
