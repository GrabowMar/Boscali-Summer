using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Theater.Presentation.War;

internal sealed class WarPlanStrip
{
    private const float StripHeight = 24f;
    private const float DefaultTopOffset = -20f;
    private const float FrameClearance = -18f;
    private const float TickerGap = 8f;
    private const float PadLeft = 11f;
    private const float PadRight = 10f;
    private const float PillGap = 6f;
    private const float BarWidth = 56f;
    private const float BarHeight = 6f;

    private readonly Vector3[] tickerCorners = new Vector3[4];
    private RectTransform tickerRect;
    private RectTransform cachedViewport;
    private Canvas cachedCanvas;
    private float nextTickerLookupAt;

    private RectTransform root;
    private AvFrame planFrame;
    private Image accent;
    private TMP_Text label;

    private RectTransform statusRoot;
    private AvFrame statusFrame;
    private AvGaugeGraphic momentumBar;
    private TMP_Text poolLabel;
    private Image docAccent;
    private TMP_Text docLabel;

    private float lastViewportWidth = -1f;
    private Color lastAccent;
    private bool lastDocActive;
    private int lastThemeGen = -1;

    internal void Show(
        RectTransform viewport,
        string sentence,
        Color accentColor,
        string poolText,
        float blueShare01,
        string doctrineText,
        bool doctrineActive)
    {
        bool hasPlan = !string.IsNullOrWhiteSpace(sentence);
        bool hasStatus = !string.IsNullOrWhiteSpace(poolText) || !string.IsNullOrWhiteSpace(doctrineText);
        if (viewport == null || (!hasPlan && !hasStatus))
        {
            Hide();
            return;
        }

        if (root == null || root.parent != viewport || statusRoot == null || statusRoot.parent != viewport)
            Build(viewport);

        int themeGen = AvStyleHost.FuiGeneration;
        if (themeGen != lastThemeGen)
        {
            lastThemeGen = themeGen;
            ApplyPalette(doctrineActive);
        }

        float vpWidth = viewport.rect.width;
        bool vpChanged = Mathf.Abs(vpWidth - lastViewportWidth) >= 1f;
        float topOffset = ResolveTopOffset(viewport);

        float statusW = 0f;
        if (hasStatus)
        {
            AvBind.Active(statusRoot, true);
            momentumBar.Value = Mathf.Clamp01(blueShare01);

            bool poolChanged = AvText.Set(poolLabel, poolText ?? string.Empty);
            bool docChanged = AvText.Set(docLabel, doctrineText ?? string.Empty);
            if (doctrineActive != lastDocActive)
            {
                lastDocActive = doctrineActive;
                docLabel.color = doctrineActive ? AvInk.Select : AvInk.Dim;
                docAccent.color = doctrineActive ? AvInk.Select.WithAlpha(0.92f) : AvInk.Frame.WithAlpha(0.90f);
            }

            if (poolChanged || docChanged || vpChanged || statusRoot.sizeDelta.x <= 1f)
            {
                float poolW = string.IsNullOrEmpty(poolText) ? 0f : Mathf.Clamp(AvText.Width(poolLabel) + 10f, 68f, 155f);
                float docW = string.IsNullOrEmpty(doctrineText) ? 0f : Mathf.Clamp(AvText.Width(docLabel) + 14f, 54f, 108f);
                float x = 8f;
                SetAnchoredPos(momentumBar.rectTransform, x, 0f);
                x += BarWidth + 6f;

                if (poolW > 0f)
                {
                    SetAnchoredPos(poolLabel.rectTransform, x, 0f);
                    SetSizeDelta(poolLabel.rectTransform, poolW, StripHeight);
                    x += poolW + 4f;
                }
                else
                {
                    SetSizeDelta(poolLabel.rectTransform, 0f, StripHeight);
                }

                if (docW > 0f)
                {
                    AvBind.Active(docAccent, true);
                    AvBind.Active(docLabel, true);
                    SetAnchoredPos(docAccent.rectTransform, x, 0f);
                    SetAnchoredPos(docLabel.rectTransform, x + 5f, 0f);
                    SetSizeDelta(docLabel.rectTransform, docW - 5f, StripHeight);
                    x += docW;
                }
                else
                {
                    AvBind.Active(docAccent, false);
                    AvBind.Active(docLabel, false);
                }

                statusW = x + 6f;
                SetSizeDelta(statusRoot, statusW, StripHeight);
            }
            else
            {
                statusW = statusRoot.sizeDelta.x;
            }
        }
        else
        {
            AvBind.Active(statusRoot, false);
        }

        float planW = 0f;
        if (hasPlan)
        {
            AvBind.Active(root, true);
            bool textChanged = AvText.Set(label, sentence);
            if (textChanged || vpChanged || root.sizeDelta.x <= 1f)
            {
                float maxWidth = Mathf.Clamp(vpWidth * 0.40f, 150f, 440f);
                planW = Mathf.Clamp(AvText.Width(label) + PadLeft + PadRight, 130f, maxWidth);
            }
            else
            {
                planW = root.sizeDelta.x;
            }
            SetSizeDelta(root, planW, StripHeight);

            if (accent != null && accentColor != lastAccent)
            {
                lastAccent = accentColor;
                accent.color = accentColor;
            }
        }
        else
        {
            AvBind.Active(root, false);
        }

        lastViewportWidth = vpWidth;
        if (hasStatus && hasPlan)
        {
            float totalW = statusW + PillGap + planW;
            SetAnchoredPos(statusRoot, -totalW * 0.5f + statusW * 0.5f, topOffset);
            SetAnchoredPos(root, totalW * 0.5f - planW * 0.5f, topOffset);
        }
        else if (hasStatus)
        {
            SetAnchoredPos(statusRoot, 0f, topOffset);
        }
        else
        {
            SetAnchoredPos(root, 0f, topOffset);
        }
    }

    internal void Hide()
    {
        AvBind.Active(root, false);
        AvBind.Active(statusRoot, false);
    }

    internal void Dispose()
    {
        if (root != null) Object.Destroy(root.gameObject);
        if (statusRoot != null) Object.Destroy(statusRoot.gameObject);
        root = null;
        planFrame = null;
        accent = null;
        label = null;
        statusRoot = null;
        statusFrame = null;
        momentumBar = null;
        poolLabel = null;
        docAccent = null;
        docLabel = null;
        tickerRect = null;
        cachedViewport = null;
        cachedCanvas = null;
        nextTickerLookupAt = 0f;
        lastViewportWidth = -1f;
        lastThemeGen = -1;
    }

    private void Build(RectTransform viewport)
    {
        Dispose();
        FindTicker(viewport);
        root = CreatePill(viewport, "Boscali War Plan Strip", 220f, out planFrame);
        accent = AvLay.Rule(root, "Accent", 2f, 3f, 3f, StripHeight - 6f, AvInk.Friendly);
        label = CreateLabel(root, "PlanText", PadLeft, PadRight, TextAlignmentOptions.MidlineLeft, AvInk.Ink);

        statusRoot = CreatePill(viewport, "Boscali War Status Pill", 240f, out statusFrame);
        var barGo = new GameObject("MomentumBar", typeof(RectTransform), typeof(CanvasRenderer));
        barGo.transform.SetParent(statusRoot, false);
        momentumBar = barGo.AddComponent<AvGaugeGraphic>();
        momentumBar.Shape = AvGaugeShape.Bar;
        momentumBar.raycastTarget = false;
        momentumBar.Track = AvInk.Hostile.WithAlpha(0.92f);
        momentumBar.FillColor = momentumBar.FillEnd = AvInk.Friendly;
        momentumBar.Value = 0.5f;
        RectTransform br = momentumBar.rectTransform;
        br.anchorMin = br.anchorMax = new Vector2(0f, 0.5f);
        br.pivot = new Vector2(0f, 0.5f);
        br.anchoredPosition = new Vector2(8f, 0f);
        br.sizeDelta = new Vector2(BarWidth, BarHeight);

        poolLabel = CreateLeftLabel(statusRoot, "PoolText", TextAlignmentOptions.MidlineLeft, AvInk.Ink);
        docAccent = AvLay.Solid(statusRoot, "DocSep", AvInk.Frame.WithAlpha(0.90f));
        docAccent.raycastTarget = false;
        RectTransform dr = docAccent.rectTransform;
        dr.anchorMin = dr.anchorMax = new Vector2(0f, 0.5f);
        dr.pivot = new Vector2(0f, 0.5f);
        dr.sizeDelta = new Vector2(2f, StripHeight - 8f);
        docLabel = CreateLeftLabel(statusRoot, "DoctrineText", TextAlignmentOptions.MidlineLeft, AvInk.Dim);
        lastDocActive = false;
        lastThemeGen = AvStyleHost.FuiGeneration;
    }

    private void FindTicker(RectTransform viewport)
    {
        if (viewport == null) return;
        if (cachedCanvas == null || cachedViewport != viewport)
        {
            cachedViewport = viewport;
            Canvas canvas = viewport.GetComponentInParent<Canvas>();
            cachedCanvas = canvas != null && canvas.rootCanvas != null ? canvas.rootCanvas : canvas;
        }
        if (cachedCanvas != null)
            tickerRect = cachedCanvas.transform.Find("NOAvionics.NewsTicker") as RectTransform;
    }

    private float ResolveTopOffset(RectTransform viewport)
    {
        if (tickerRect == null)
        {
            float now = Time.unscaledTime;
            if (now >= nextTickerLookupAt)
            {
                nextTickerLookupAt = now + 1f;
                FindTicker(viewport);
            }
        }
        if (tickerRect == null || !tickerRect.gameObject.activeInHierarchy)
            return FrameClearance;

        tickerRect.GetWorldCorners(tickerCorners);
        Vector3 localBottom = viewport.InverseTransformPoint(tickerCorners[0]);
        float belowTicker = localBottom.y - viewport.rect.yMax - TickerGap;
        return float.IsFinite(belowTicker) ? Mathf.Min(FrameClearance, belowTicker) : DefaultTopOffset;
    }

    private void ApplyPalette(bool doctrineActive)
    {
        Color ground = AvInk.Ground.WithAlpha(0.95f);
        Color border = AvInk.Frame.WithAlpha(0.95f);
        Color bracket = AvInk.Select.WithAlpha(0.85f);
        if (planFrame != null)
        {
            planFrame.Paint(ground, border);
            if (planFrame.BracketColor != bracket) { planFrame.BracketColor = bracket; planFrame.SetVerticesDirty(); }
        }
        if (statusFrame != null)
        {
            statusFrame.Paint(ground, border);
            if (statusFrame.BracketColor != bracket) { statusFrame.BracketColor = bracket; statusFrame.SetVerticesDirty(); }
        }
        if (label != null) label.color = AvInk.Ink;
        if (poolLabel != null) poolLabel.color = AvInk.Ink;
        if (docLabel != null) docLabel.color = doctrineActive ? AvInk.Select : AvInk.Dim;
        if (docAccent != null) docAccent.color = doctrineActive ? AvInk.Select.WithAlpha(0.92f) : AvInk.Frame.WithAlpha(0.90f);
        if (momentumBar != null)
        {
            Color track = AvInk.Hostile.WithAlpha(0.92f);
            Color fill = AvInk.Friendly;
            if (momentumBar.Track != track || momentumBar.FillColor != fill || momentumBar.FillEnd != fill)
            {
                momentumBar.Track = track;
                momentumBar.FillColor = momentumBar.FillEnd = fill;
                momentumBar.SetVerticesDirty();
            }
        }
    }

    private static void SetSizeDelta(RectTransform rt, float w, float h)
    {
        if (rt == null) return;
        Vector2 next = new Vector2(w, h);
        if (rt.sizeDelta != next) rt.sizeDelta = next;
    }

    private static void SetAnchoredPos(RectTransform rt, float x, float y)
    {
        if (rt == null) return;
        Vector2 next = new Vector2(x, y);
        if (rt.anchoredPosition != next) rt.anchoredPosition = next;
    }

    private static RectTransform CreatePill(RectTransform viewport, string name, float initialWidth, out AvFrame frame)
    {
        RectTransform pill = AvLay.Child(viewport, name);
        pill.anchorMin = new Vector2(0.5f, 1f);
        pill.anchorMax = new Vector2(0.5f, 1f);
        pill.pivot = new Vector2(0.5f, 1f);
        pill.anchoredPosition = new Vector2(0f, DefaultTopOffset);
        pill.sizeDelta = new Vector2(initialWidth, StripHeight);
        pill.SetAsLastSibling();

        CanvasGroup group = pill.gameObject.AddComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;

        frame = AvFrame.Add(pill, "Frame", AvChamfer.Diagonal(4f));
        AvLay.Fill(frame.rectTransform);
        frame.Stroke = 1.25f;
        frame.Bracket = 6f;
        frame.BracketColor = AvInk.Select.WithAlpha(0.85f);
        frame.raycastTarget = false;
        frame.Paint(AvInk.Ground.WithAlpha(0.95f), AvInk.Frame.WithAlpha(0.95f));
        return pill;
    }

    private static TMP_Text CreateLabel(
        RectTransform parent,
        string name,
        float padLeft,
        float padRight,
        TextAlignmentOptions align,
        Color color)
    {
        TMP_Text t = AvText.Make(parent, name, AvTextRole.Micro, string.Empty, align, false);
        t.raycastTarget = false;
        t.overflowMode = TextOverflowModes.Ellipsis;
        t.color = color;
        RectTransform tr = t.rectTransform;
        tr.anchorMin = Vector2.zero;
        tr.anchorMax = Vector2.one;
        tr.pivot = new Vector2(0f, 0.5f);
        tr.offsetMin = new Vector2(padLeft, 0f);
        tr.offsetMax = new Vector2(-padRight, 0f);
        return t;
    }

    private static TMP_Text CreateLeftLabel(RectTransform parent, string name, TextAlignmentOptions align, Color color)
    {
        TMP_Text t = AvText.Make(parent, name, AvTextRole.Micro, string.Empty, align, false);
        t.raycastTarget = false;
        t.overflowMode = TextOverflowModes.Ellipsis;
        t.color = color;
        RectTransform tr = t.rectTransform;
        tr.anchorMin = tr.anchorMax = new Vector2(0f, 0.5f);
        tr.pivot = new Vector2(0f, 0.5f);
        return t;
    }
}
