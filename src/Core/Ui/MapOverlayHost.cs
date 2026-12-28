using UnityEngine;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Creates a full-size nested canvas on the map, with an optional buffer for vector lines, for one overlay to draw on, and
/// shows, hides, reorders or destroys it.
/// </summary>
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

    public void SetVisible(bool visible)
    {
        AvBind.Active(Root, visible);
        if (Canvas != null && Canvas.enabled != visible) Canvas.enabled = visible;
    }

    public void ToFirst() => AvBind.SiblingFirst(Root);

    public void Destroy()
    {
        if (Root != null) Object.Destroy(Root.gameObject);
    }
}
