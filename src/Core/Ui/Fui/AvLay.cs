using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

public static class AvLay
{
    public static RectTransform Child(RectTransform parent, string name)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var t = (RectTransform)go.transform;
        t.SetParent(parent, false);
        t.anchorMin = t.anchorMax = t.pivot = new Vector2(0f, 1f);
        return t;
    }

    public static void Place(RectTransform t, AvSlot s) => Place(t, s.X, s.Y, s.W, s.H);
    public static void Place(TMP_Text t, float x, float y, float w, float h) => Place(t.rectTransform, x, y, w, h);

    public static void Place(RectTransform t, float x, float y, float w, float h)
    {
        t.anchorMin = t.anchorMax = t.pivot = new Vector2(0f, 1f);
        t.anchoredPosition = new Vector2(x, -y);
        t.sizeDelta = new Vector2(w, h);
        t.localScale = Vector3.one;
    }

    public static void Fill(RectTransform t, float inset = 0f)
    {
        t.anchorMin = Vector2.zero; t.anchorMax = Vector2.one; t.pivot = new Vector2(0.5f, 0.5f);
        t.offsetMin = new Vector2(inset, inset); t.offsetMax = new Vector2(-inset, -inset);
        t.localScale = Vector3.one;
    }

    public static Canvas Nest(RectTransform t, bool interactive)
    {
        if (!t.TryGetComponent<Canvas>(out var c)) c = t.gameObject.AddComponent<Canvas>();
        c.overrideSorting = false;
        c.pixelPerfect = false;
        c.additionalShaderChannels |= AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.TexCoord2;
        Canvas root = c.rootCanvas;
        if (root != null) root.additionalShaderChannels |= AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.TexCoord2;
        if (interactive && t.GetComponent<GraphicRaycaster>() == null) t.gameObject.AddComponent<GraphicRaycaster>();
        return c;
    }

    public static float BayHeight(Transform inside)
    {
        Canvas canvas = null;
        for (Transform t = inside; t != null; t = t.parent)
            if (t.TryGetComponent(out Canvas c)) canvas = c;
        if (canvas == null) return AvTokens.PanelHeight;
        float available = canvas.renderMode == RenderMode.ScreenSpaceOverlay && canvas.scaleFactor > 0f && Screen.height > 1
            ? Screen.height / canvas.scaleFactor : ((RectTransform)canvas.transform).rect.height;
        return available <= 1f ? AvTokens.PanelHeight
            : Mathf.Clamp(Mathf.Floor(available - AvTokens.BayReserve), AvTokens.PanelHeight, AvTokens.PanelHeightMax);
    }

    public static void ClampIntoCanvas(RectTransform panel, float margin = 8f)
    {
        if (panel == null || panel.parent == null) return;
        Canvas canvas = panel.GetComponentInParent<Canvas>();
        if (canvas == null) return;
        var canvasRt = canvas.rootCanvas.transform as RectTransform;
        if (canvasRt == null) return;
        panel.GetWorldCorners(Corners);
        float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
        for (int i = 0; i < 4; i++)
        {
            Vector3 local = canvasRt.InverseTransformPoint(Corners[i]);
            minX = Mathf.Min(minX, local.x); maxX = Mathf.Max(maxX, local.x);
            minY = Mathf.Min(minY, local.y); maxY = Mathf.Max(maxY, local.y);
        }
        Rect bounds = canvasRt.rect;
        float dx = minX < bounds.xMin + margin ? bounds.xMin + margin - minX : maxX > bounds.xMax - margin ? bounds.xMax - margin - maxX : 0f;
        float dy = maxY > bounds.yMax - margin ? bounds.yMax - margin - maxY : minY < bounds.yMin + margin ? bounds.yMin + margin - minY : 0f;
        if (Mathf.Approximately(dx, 0f) && Mathf.Approximately(dy, 0f)) return;
        Vector3 world = canvasRt.TransformVector(new Vector3(dx, dy, 0f));
        Vector3 local2 = panel.parent.InverseTransformVector(world);
        panel.anchoredPosition += (Vector2)local2;
    }

    private static readonly Vector3[] Corners = new Vector3[4];

    public static Image Solid(RectTransform parent, string name, Color c)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
        go.transform.SetParent(parent, false);
        var img = go.AddComponent<Image>();
        img.color = c;
        img.raycastTarget = false;
        return img;
    }

    public static Image Rule(RectTransform parent, string name, float x, float y, float w, float h, Color color)
    {
        Image img = Solid(parent, name, color);
        Place(img.rectTransform, x, y, w, h);
        return img;
    }

    public static AvFrame Framed(RectTransform parent, string name, AvChamfer chamfer, Color fill, Color stroke, float strokeWidth = 1f)
    {
        AvFrame frame = AvFrame.Add(parent, name, chamfer);
        frame.Paint(fill, stroke);
        frame.Stroke = strokeWidth;
        return frame;
    }

    public static void Show(Component component, bool visible)
    {
        if (component != null && component.gameObject.activeSelf != visible)
            component.gameObject.SetActive(visible);
    }

    public static void Show(GameObject gameObject, bool visible)
    {
        if (gameObject != null && gameObject.activeSelf != visible)
            gameObject.SetActive(visible);
    }
}
