using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// A floating window with title bar, close button, scrolling body and footer that the player can drag; it shrinks to fit
/// the screen, as for the weather console or encyclopedia.
/// </summary>
public sealed class AvWindow
{
    private const float TitleH = 30f;

    private readonly AvFrame frame;
    private readonly Image titleBack, titleAccent, titleRule, titleRuleAccent;
    private readonly TMP_Text titleText;
    private readonly GameObject host;
    private readonly Canvas canvas;
    private Color? surfaceFill, surfaceBorder;
    private readonly AvScrollView scrollView;
    private readonly AvFocusScope focusScope;
    private bool visible, opaque;
    private Vector2 fittedCanvas;

    public RectTransform Root { get; }
    public AvTicker Ticker { get; }
    public AvFlow Body { get; }
    public AvFooter Footer { get; }

    public AvControl CloseControl { get; private set; }
    public bool Visible => visible;
    public event Action Closed;

    private AvWindow(Transform uiRoot, string id, string title, float w, float h, int order)
    {
        if (uiRoot == null || uiRoot.GetComponentInParent<Canvas>() == null)
        {
            var hostGo = new GameObject("AvWindowHost " + id, typeof(RectTransform));
            if (uiRoot != null) hostGo.transform.SetParent(uiRoot, false);
            var hostCanvas = hostGo.AddComponent<Canvas>();
            hostCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            hostCanvas.sortingOrder = order;
            var scaler = hostGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            uiRoot = hostGo.transform;
            host = hostGo;
        }

        w = Mathf.Min(w, 1880f); h = Mathf.Min(h, 1040f);
        var go = new GameObject("AvWindow " + id, typeof(RectTransform));
        Root = (RectTransform)go.transform;
        Root.SetParent(uiRoot, false);
        canvas = go.AddComponent<Canvas>();
        canvas.overrideSorting = true; canvas.sortingOrder = order;
        if (host != null) go.AddComponent<Reaper>().Target = host;
        go.AddComponent<GraphicRaycaster>();
        Root.anchorMin = Root.anchorMax = Root.pivot = new Vector2(0.5f, 0.5f);
        Root.sizeDelta = new Vector2(w, h);
        Ticker = go.AddComponent<AvTicker>();

        frame = AvFrame.Add(Root, "Frame", AvChamfer.Diagonal(6f)); AvLay.Fill(frame.rectTransform);
        frame.Stroke = 1f; frame.Shade = 0.045f; frame.Bracket = 8f; frame.raycastTarget = true;
        titleBack = AvLay.Solid(Root, "TitleBar", Color.clear);
        AvSurfaceGradient.ApplyHeader(titleBack);
        AvLay.Place(titleBack.rectTransform, 0f, 0f, w, TitleH);
        titleAccent = AvLay.Solid(Root, "TitleAccent", Color.clear);
        titleAccent.raycastTarget = false;
        AvLay.Place(titleAccent.rectTransform, 10f, 7f, 3f, TitleH - 14f);
        titleRule = AvLay.Solid(Root, "TitleRule", Color.clear);
        titleRule.raycastTarget = false;
        AvLay.Place(titleRule.rectTransform, 0f, TitleH - 1f, w, 1f);
        titleRuleAccent = AvLay.Solid(Root, "TitleRuleAccent", Color.clear);
        titleRuleAccent.raycastTarget = false;
        AvLay.Place(titleRuleAccent.rectTransform, 0f, TitleH - 1.5f, Mathf.Min(w * 0.25f, 56f), 2f);
        titleText = AvText.Make(Root, "Title", AvTextRole.Head, title);
        titleText.raycastTarget = false;
        AvText.Fit(titleText, false);
        AvLay.Place(titleText.rectTransform, AvGridTokens.Pad + 8f, 0f, w - 2f * AvGridTokens.Pad - 44f, TitleH);
        AvControl close = AvControl.Make(Root, new AvControl.Spec("", Hide, AvButtonStyle.Quiet, AvIcon.X));
        CloseControl = close;
        AvLay.Place(close.Rect, w - 34f, 3f, 30f, 24f);
        var drag = titleBack.gameObject.AddComponent<DragHandle>(); drag.Target = Root; titleBack.raycastTarget = true;

        focusScope = new AvFocusScope
        {
            Root = Root,
            Context = "window",
            OnCancel = Hide,
        };

        RectTransform body = AvLay.Child(Root, "Body");
        AvLay.Nest(body, true);
        scrollView = new AvScrollView(body, true);
        Body = new AvFlow(scrollView.Content, Ticker, w);
        Footer = new AvFooter(Root);
        AvLay.Nest(Footer.Rect, false);
        Ticker.Register(Footer);
        float footerH = AvGridTokens.Footer;
        AvLay.Place(body, 0f, TitleH, w, h - TitleH - footerH);
        scrollView.Place(w, h - TitleH - footerH);
        Footer.Place(new AvSlot(0f, h - footerH, w, footerH));
        Ticker.Add(-1, AvTickRate.Fast, Refresh);
        Ticker.Add(-1, AvTickRate.Slow, Footer.Tick);
        Ticker.Register(new AvRestyleHook(Restyle));
        Restyle();
        go.SetActive(false);
    }

    public static AvWindow Build(Transform uiRoot, string id, string title, float width, float height, int sortingOrder = 200) =>
        new AvWindow(uiRoot, id, title, width, height, sortingOrder);

    public void Show()
    {
        if (visible) return;
        visible = true;
        Root.gameObject.SetActive(true);
        FitIntoCanvas(true);
        Body.Relayout();
        AvFocusNav.PushScope(focusScope);
    }

    public void Hide()
    {
        if (!visible) return;
        visible = false;
        AvFocusNav.PopScope(focusScope);
        AvInput.ReleaseKeyboardGuard();
        Root.gameObject.SetActive(false);
        Closed?.Invoke();
    }

    public void SetTitle(string title) => AvText.Set(titleText, title ?? "");

    public bool Opaque { get => opaque; set { if (opaque == value) return; opaque = value; Restyle(); } }

    public void SetSurface(Color fill, Color border)
    {
        surfaceFill = fill;
        surfaceBorder = border;
        Restyle();
    }

    public void TickFocus()
    {
        if (visible) AvFocusNav.Tick(focusScope);
    }

    public AvFocusScope FocusScope => focusScope;

    private void Refresh()
    {
        FitIntoCanvas();
        if (visible) AvFocusNav.Tick(focusScope);
    }

    private void FitIntoCanvas(bool force = false)
    {
        var bounds = canvas.rootCanvas.transform as RectTransform;
        if (bounds == null || Root.parent == null) return;
        Vector2 size = bounds.rect.size;
        if (size.x <= 1f || size.y <= 1f) return;
        Vector3 x = bounds.InverseTransformVector(Root.parent.TransformVector(Vector3.right));
        Vector3 y = bounds.InverseTransformVector(Root.parent.TransformVector(Vector3.up));
        Vector2 authored = Root.rect.size;
        float scale = Mathf.Min(1f, Mathf.Min(Mathf.Max(1f, size.x - 16f) / Mathf.Max(1f, authored.x * x.magnitude),
            Mathf.Max(1f, size.y - 16f) / Mathf.Max(1f, authored.y * y.magnitude)));
        if (!force && size == fittedCanvas && Mathf.Approximately(Root.localScale.x, scale)) return;
        fittedCanvas = size;
        Root.localScale = new Vector3(scale, scale, 1f);
        AvLay.ClampIntoCanvas(Root);
    }

    private void Restyle()
    {
        AvStyle w = AvStyleHost.FuiStyle("window");

        Color fill = surfaceFill ?? AvStyleHost.Resolve(w.Background, AvTheme.Ground);
        float alpha = opaque ? 1f : surfaceFill.HasValue ? Mathf.Max(fill.a, .96f) : .96f;
        Color select = AvInk.Select;
        frame.SetBracket(8f, select.WithAlpha(0.55f));
        frame.SetTopSpecular(AvInk.Ink.WithAlpha(0.08f));
        frame.Paint(fill.WithAlpha(alpha), surfaceBorder ?? AvStyleHost.Resolve(w.Border, AvTheme.Frame));
        scrollView?.Restyle();
        titleAccent.color = select.WithAlpha(0.90f);
        titleRule.color = AvStyleHost.FuiColor("hairline", AvTheme.Hairline);
        titleRuleAccent.color = select.WithAlpha(0.85f);
        AvStyle t = AvStyleHost.FuiStyle("window-title");
        titleBack.color = surfaceFill.HasValue ? fill.WithAlpha(Mathf.Max(.85f, fill.a)) : AvStyleHost.Resolve(t.Background, AvTheme.SurfaceRaised).WithAlpha(1f);
        titleText.color = AvStyleHost.Resolve(t.Color, AvTheme.TextPrimary);
    }

    private sealed class DragHandle : MonoBehaviour, IDragHandler
    {
        public RectTransform Target;
        public void OnDrag(PointerEventData e)
        {
            var parent = Target.parent as RectTransform;
            if (parent != null && RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, e.position, e.pressEventCamera, out Vector2 now) &&
                RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, e.position - e.delta, e.pressEventCamera, out Vector2 before))
                Target.anchoredPosition += now - before;
            AvLay.ClampIntoCanvas(Target);
        }
    }

    private sealed class Reaper : MonoBehaviour
    {
        public UnityEngine.Object Target;
        private void OnDestroy() { if (Target != null) UnityEngine.Object.Destroy(Target); }
    }
}
