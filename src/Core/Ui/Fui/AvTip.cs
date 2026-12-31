using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

// Keep help independent of AvHit. Disabled controls can still explain why they are unavailable.
internal sealed class AvTip : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    private static AvTipSurface surface;
    internal static bool Enabled = true;
    /// <summary>Set by the settings bridge, so a switch on a panel also saves the choice.</summary>
    internal static System.Action<bool> ChangeRequested;
    internal string Message { get; private set; }
    private Graphic passive;
    private bool inside;

    internal static void Set(RectTransform anchor, string text)
    {
        if (anchor == null) return;
        bool hasText = !string.IsNullOrWhiteSpace(text);
        if (!anchor.TryGetComponent(out AvTip tip))
        {
            if (!hasText) return;
            tip = anchor.gameObject.AddComponent<AvTip>();
            // Existing controls already have a raycastable face. Passive rows need a hit area
            // behind their children so buttons, sliders and scroll views retain the original hit.
            if (anchor.TryGetComponent(out Graphic face))
            {
                if (!face.raycastTarget) tip.passive = face;
            }
            else if (!anchor.TryGetComponent<AvControl>(out _))
            {
                var area = anchor.gameObject.AddComponent<Image>();
                area.color = Color.clear;
                tip.passive = area;
            }
        }
        if (tip.Message == text) return;
        tip.Message = hasText ? text : null;
        if (tip.passive != null) tip.passive.raycastTarget = hasText;
        if (!hasText) tip.Leave();
    }

    public void OnPointerEnter(PointerEventData e)
    {
        if (Message == null || !Enabled) return;
        inside = true;
        // Unity sends enter to the inner control followed by each of its ancestors.
        if (surface != null && surface.Owner != null && surface.Owner.transform.IsChildOf(transform)) return;
        Canvas canvas = GetComponentInParent<Canvas>();
        if (canvas == null) return;
        RectTransform root = (RectTransform)canvas.rootCanvas.transform;
        if (surface == null || surface.transform.parent != root)
        {
            Clear();
            surface = AvTipSurface.Create(root);
        }
        surface.Begin(this, e);
    }

    public void OnPointerExit(PointerEventData e)
    {
        inside = false;
        if (surface == null || surface.Owner != this) return;
        surface.Hide();
        if (!Enabled || transform.parent == null) return;
        AvTip outer = transform.parent.GetComponentInParent<AvTip>();
        if (outer != null && outer.inside) surface.Begin(outer, e);
    }

    private void Leave()
    {
        inside = false;
        if (surface != null && surface.Owner == this) surface.Hide();
    }

    private void OnDisable() => Leave();

    internal static void Dismiss()
    {
        if (surface != null) surface.Hide();
    }

    internal static void ShowForFocus(AvTip owner)
    {
        if (owner == null || owner.Message == null || !Enabled || !owner.isActiveAndEnabled) return;
        Canvas canvas = owner.GetComponentInParent<Canvas>();
        if (canvas == null) return;
        RectTransform root = (RectTransform)canvas.rootCanvas.transform;
        if (surface == null || surface.transform.parent != root)
        {
            Clear();
            surface = AvTipSurface.Create(root);
        }
        surface.BeginFocus(owner);
    }

    internal static void Clear()
    {
        if (surface != null)
        {
            surface.Hide();
            Destroy(surface.gameObject);
        }
        surface = null;
    }
}

// One non-interactive overlay for the whole map, outside page masks. Only ticks during a hover.
internal sealed class AvTipSurface : MonoBehaviour
{
    private const float Delay = .24f;
    private RectTransform root, panel;
    private RectTransform console;
    private Rect previousAnchor, previousCanvas;
    private TMP_Text copy;
    private AvFrame frame;
    private PointerEventData pointer;
    private bool focusMode;
    private float showAt;
    private int style;
    internal AvTip Owner { get; private set; }

    internal static AvTipSurface Create(RectTransform parent)
    {
        var host = AvLay.Child(parent, "MFD hover help");
        AvLay.Fill(host);
        Canvas layer = AvLay.Nest(host, false);
        layer.overrideSorting = true;
        layer.sortingOrder = Mathf.Min(32766, layer.rootCanvas.sortingOrder + 1);
        var tip = host.gameObject.AddComponent<AvTipSurface>();
        tip.root = parent;
        tip.panel = AvLay.Child(host, "Tip");
        tip.frame = AvFrame.Add(tip.panel, "Surface", default);
        tip.frame.Stroke = 1f;
        tip.frame.Shadow = 4f;
        AvLay.Fill(tip.frame.rectTransform);
        tip.copy = AvText.Make(tip.panel, "Help", AvTextRole.Prose, "", TextAlignmentOptions.MidlineLeft, true);
        tip.copy.raycastTarget = false;
        tip.copy.richText = false;
        tip.Hide();
        return tip;
    }

    internal void Begin(AvTip owner, PointerEventData data)
    {
        Owner = owner;
        focusMode = false;
        AvTicker ticker = owner.GetComponentInParent<AvTicker>();
        console = ticker != null ? ticker.Console?.Root : null;
        pointer = data;
        showAt = Time.unscaledTime + Delay;
        panel.gameObject.SetActive(false);
        gameObject.SetActive(true);
    }

    internal void BeginFocus(AvTip owner)
    {
        Owner = owner;
        focusMode = true;
        AvTicker ticker = owner.GetComponentInParent<AvTicker>();
        console = ticker != null ? ticker.Console?.Root : null;
        pointer = null;
        showAt = Time.unscaledTime;
        panel.gameObject.SetActive(false);
        gameObject.SetActive(true);
    }

    internal void Hide()
    {
        Owner = null;
        pointer = null;
        focusMode = false;
        gameObject.SetActive(false);
    }

    private void OnDisable()
    {
        Owner = null;
        console = null;
        pointer = null;
        focusMode = false;
    }

    private void LateUpdate()
    {
        if (!AvTip.Enabled || Owner == null || !Owner.isActiveAndEnabled || Owner.Message == null ||
            (!focusMode && (pointer == null || pointer.dragging || pointer.pointerPress != null || pointer.scrollDelta.sqrMagnitude > 0f)))
        {
            Hide();
            return;
        }
        if (Time.unscaledTime < showAt) return;
        RectTransform target = (RectTransform)Owner.transform;
        for (Transform node = target; node != null; node = node.parent)
            if (node.TryGetComponent(out Canvas canvas) && !canvas.enabled) { Hide(); return; }
        Rect r = target.rect;
        Vector3 right = root.InverseTransformPoint(target.TransformPoint(r.xMax, r.center.y, 0f));
        Vector3 left = root.InverseTransformPoint(target.TransformPoint(r.xMin, r.center.y, 0f));
        var anchor = new Rect(left.x, left.y, right.x - left.x, r.height);
        if (panel.gameObject.activeSelf && anchor == previousAnchor && root.rect == previousCanvas &&
            copy.text == AvStyleHost.Wording(Owner.Message) && style == AvStyleHost.FuiGeneration) return;
        previousAnchor = anchor;
        previousCanvas = root.rect;
        style = AvStyleHost.FuiGeneration;
        panel.gameObject.SetActive(true);
        frame.Paint(AvInk.Ground.WithAlpha(.99f), AvInk.Frame);
        frame.SetLeftBar(3f, AvInk.Select);
        frame.SetBracket(5f, AvInk.Select.WithAlpha(0.65f));
        frame.SetTopSpecular(AvInk.Ink.WithAlpha(0.08f));
        copy.color = AvInk.Ink;
        AvText.Set(copy, Owner.Message);

        float scale = Mathf.Clamp(root.rect.width / Mathf.Max(Screen.width, 1), 1f, 1.5f);
        float limit = Mathf.Max(60f, root.rect.width / scale - 48f);
        float w = Mathf.Min(Mathf.Min(310f, limit), AvText.Width(copy) + 2f);
        float h = AvText.Height(copy, w) + 2f;
        AvLay.Place(copy, 14f, 9f, w, h);
        w += 26f;
        h += 18f;
        // Keep adjacent actions legible while the pointer moves across a row of controls.
        if (console != null)
        {
            right.x = root.InverseTransformPoint(console.TransformPoint(console.rect.xMax, 0f, 0f)).x;
            left.x = root.InverseTransformPoint(console.TransformPoint(console.rect.xMin, 0f, 0f)).x;
        }
        float x = right.x + 10f * scale;
        if (x + w * scale > root.rect.xMax - 8f) x = left.x - (w + 10f) * scale;
        float y = right.y + .5f * h * scale;
        if (x < root.rect.xMin + 8f)
        {
            x = left.x;
            y = root.InverseTransformPoint(target.TransformPoint(r.center.x, r.yMin, 0f)).y - 8f * scale;
        }
        AvLay.Place(panel, x - root.rect.xMin, root.rect.yMax - y, w, h);
        panel.localScale = new Vector3(scale, scale, 1f);
        AvLay.ClampIntoCanvas(panel);
    }
}
