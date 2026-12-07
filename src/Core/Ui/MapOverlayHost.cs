using UnityEngine;

namespace BoscaliSummer.Core.Ui;

public sealed class MapOverlayHost
{
    public RectTransform Root { get; }
    public Canvas Canvas { get; }
    public AvVector Vector { get; }

    private MapOverlayHost(RectTransform root, Canvas canvas, AvVector vector)
    {
        Root = root;
        Canvas = canvas;
        Vector = vector;
    }

    public static MapOverlayHost Create(
        RectTransform parent,
        string name,
        bool interactive = false,
        int vectorCapacity = 0,
        float glow = 0f,
        float glowAlpha = 0.3f,
        bool firstSibling = false,
        bool lastSibling = false)
    {
        if (parent == null) return null;
        RectTransform root = AvLay.Child(parent, name);
        AvLay.Fill(root);
        Canvas canvas = AvLay.Nest(root, interactive);
        if (firstSibling) AvBind.SiblingFirst(root);
        else if (lastSibling) AvBind.SiblingLast(root);

        AvVector vec = null;
        if (vectorCapacity > 0)
            vec = glow > 0f
                ? AvVector.Create(root, name + "Vector", vectorCapacity, glow, glowAlpha)
                : AvVector.Create(root, name + "Vector", vectorCapacity);

        return new MapOverlayHost(root, canvas, vec);
    }

    public static MapOverlayHost AttachToMap(
        DynamicMap map,
        string name,
        bool interactive = false,
        int vectorCapacity = 0,
        float glow = 0f,
        float glowAlpha = 0.3f,
        bool firstSibling = false,
        bool lastSibling = false)
    {
        if (map == null || map.mapImage == null) return null;
        return Create((RectTransform)map.mapImage.transform, name, interactive, vectorCapacity, glow, glowAlpha, firstSibling, lastSibling);
    }

    public void SetVisible(bool visible)
    {
        AvBind.Active(Root, visible);
        if (Canvas != null && Canvas.enabled != visible) Canvas.enabled = visible;
    }

    public void ToFirst() => AvBind.SiblingFirst(Root);
    public void ToLast() => AvBind.SiblingLast(Root);

    public void Destroy()
    {
        if (Root != null) Object.Destroy(Root.gameObject);
    }
}
