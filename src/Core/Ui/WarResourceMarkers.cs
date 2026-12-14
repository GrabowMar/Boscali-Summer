using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

// Passive geography. Nothing in this layer claims a pointer, selects a unit or reads
// another faction's production. One plate per resource plant: the border follows ownership, the colour stays fixed.
internal sealed class WarResourceMarkers
{
    internal const int Capacity = WarResources.Count;
    internal const float Width = 45f, Height = 21f;

    internal static Color Tint(WarResource kind) => kind switch
    {
        WarResource.Oil => new Color32(255, 189, 79, 255),
        WarResource.Metals => new Color32(213, 223, 229, 255),
        WarResource.RareEarths => new Color32(209, 146, 255, 255),
        _ => new Color32(156, 232, 92, 255),
    };

    private sealed class Marker
    {
        internal readonly TMP_Text Number;
        internal Rect Bounds;
        internal WarResource Kind;
        internal string Owner;
        internal bool Down;
        internal int Amount = -1;

        internal Marker(RectTransform parent)
        {
            Number = AvText.Make(parent, "Yield", AvTextRole.DataSmall, "", TextAlignmentOptions.Center);
            Number.raycastTarget = false;
        }
    }

    private readonly RectTransform root;
    private readonly Canvas canvas;
    private readonly AvVector ink;
    private readonly Marker[] markers = new Marker[Capacity];
    private readonly Image tip;
    private readonly TMP_Text caption;
    private int count, previous;
    private (WarResource kind, string owner, bool down, int theme) lastTip;
    private float tipWidth;

    internal WarResourceMarkers(RectTransform parent)
    {
        root = AvLay.Child(parent, "Resource plants");
        AvLay.Fill(root);
        canvas = parent.GetComponentInParent<Canvas>();
        // Two leader strokes, two plate fills and up to four quads for the pictogram.
        ink = AvVector.Create(root, "Resource symbols", Capacity * 8);
        tip = AvLay.Solid(root, "Resource key", AvInk.Ground);
        caption = AvText.Make(tip.rectTransform, "Plant and owner", AvTextRole.DataSmall, "", TextAlignmentOptions.Center);
        caption.raycastTarget = false;
        AvLay.Fill(caption.rectTransform);
    }

    internal bool Full => count == Capacity;
    internal void Hide() => AvBind.Active(root, false);

    internal void Begin()
    {
        AvBind.Active(root, true);
        previous = count;
        count = 0;
        ink.Buffer.Clear();
        AvBind.Color(tip, AvInk.Ground.WithAlpha(.98f));
        AvBind.Color(caption, AvInk.Ink);
    }

    /// <summary><paramref name="amount"/> is the plant's output; 0 marks it destroyed.</summary>
    internal void Draw(Vector2 at, Rect bounds, WarResource kind, int amount, byte owner, byte side)
    {
        Marker m = markers[count] ??= new Marker(root);
        count++;
        m.Bounds = bounds;
        m.Kind = kind;
        m.Down = amount <= 0;
        m.Owner = owner == 0 ? "Neutral" : owner == side ? "Friendly" : owner <= 2 ? "Hostile" : "Other faction";
        AvBind.Active(m.Number, true);
        AvBind.Int(m.Number, amount, ref m.Amount);
        AvBind.Color(m.Number, AvInk.Ink);
        AvBind.Place(m.Number.rectTransform, bounds.x + 21f, root.rect.height - bounds.yMax, Width - 23f, Height);

        AvQuadBuffer b = ink.Buffer;
        Rgba team = (owner == 0 ? AvInk.Dim : owner == side ? AvInk.Friendly :
            owner <= 2 ? AvInk.Hostile : AvTheme.Warning).ToRgba();
        Rgba baseInk = AvInk.Ground.ToRgba().WithAlpha(.96f);
        Vector2 end = new Vector2(Mathf.Clamp(at.x, bounds.xMin, bounds.xMax), Mathf.Clamp(at.y, bounds.yMin, bounds.yMax));
        Vector2 start = at + (end - at).normalized * 7f;
        AvStrokes.Line(b, start.x, start.y, end.x, end.y, 3f, baseInk);
        AvStrokes.Line(b, start.x, start.y, end.x, end.y, 1.5f, team);
        AvStrokes.Fill(b, bounds.x, bounds.y, Width, Height, team.WithAlpha(.85f));
        AvStrokes.Fill(b, bounds.x + 3f, bounds.y + 1f, Width - 4f, Height - 2f, baseInk);
        Symbol(b, bounds.x + 13f, bounds.center.y, kind, baseInk);
    }

    internal void Commit()
    {
        for (int i = count; i < previous; i++) AvBind.Active(markers[i].Number, false);
        ink.Commit();
    }

    internal void Hover(WarMapPins map)
    {
        Camera camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
        Vector2 screen = Input.mousePosition;
        if (count > 0 && !MapPicker.IsBusy &&
            RectTransformUtility.ScreenPointToLocalPointInRectangle(root, screen, camera, out Vector2 local))
        {
            local -= root.rect.min;
            for (int i = 0; i < count; i++)
            {
                Marker m = markers[i];
                if (!m.Bounds.Contains(local)) continue;
                if (MapControlRects.OverRects(screen)) break;
                var key = (m.Kind, m.Owner, m.Down, AvStyleHost.FuiGeneration);
                if (lastTip != key)
                {
                    lastTip = key;
                    AvText.Set(caption, WarResources.PlantName(m.Kind) + "  ·  " + m.Owner + (m.Down ? "  ·  Destroyed" : ""));
                    tipWidth = AvText.Width(caption) + 18f;
                }
                if (!map.TryPlace(m.Bounds.center, tipWidth, out Rect rect)) break;
                AvBind.Active(tip, true);
                AvBind.Place(tip.rectTransform, rect.x, root.rect.height - rect.yMax, rect.width, rect.height);
                return;
            }
        }
        AvBind.Active(tip, false);
    }

    // Draw the four silhouettes in one mesh, at a constant size on both map surfaces.
    private static void Symbol(AvQuadBuffer b, float x, float y, WarResource kind, Rgba ground)
    {
        Rgba c = Tint(kind).ToRgba();
        Rgba shade = c.WithAlpha(.60f);
        switch (kind)
        {
            case WarResource.Oil:
                // Drop with a cut-out glint.
                b.Add(x - 5, y - 1, x + 5, y - 1, x + 1, y + 6, x, y + 8, c, c, c, c);
                b.Add(x - 4, y - 5, x + 4, y - 5, x + 5, y - 1, x - 5, y - 1, c, c, c, c);
                b.Add(x - 1, y - 7, x + 1, y - 7, x + 4, y - 5, x - 4, y - 5, c, c, c, c);
                AvStrokes.Line(b, x - 2.5f, y - 1, x - 1.5f, y - 4, 1.5f, ground);
                break;
            case WarResource.Metals:
                // Stacked ingots.
                for (int i = 0; i < 2; i++)
                {
                    float bottom = y - 6 + i * 7;
                    b.Add(x - 7, bottom, x + 7, bottom, x + 5, bottom + 5, x - 5, bottom + 5, shade, shade, c, c);
                    AvStrokes.Fill(b, x - 5, bottom + 3, 10, 2, c);
                }
                break;
            case WarResource.RareEarths:
                // Faceted crystal and a smaller side growth.
                b.Add(x - 4, y - 6, x, y - 7, x, y + 8, x - 6, y + 3, c, c, c, c);
                b.Add(x, y - 7, x + 3, y - 3, x + 4, y + 4, x, y + 8, shade, shade, shade, shade);
                b.Add(x + 1, y - 7, x + 5, y - 5, x + 7, y + 2, x + 4, y, c, c, c, c);
                break;
            default:
                // Trefoil: three blades round a hub, one pointing down.
                for (int i = 0; i < 3; i++)
                {
                    float a = i * 2.0944f - 1.5708f, l = a - .5f, r = a + .5f;
                    b.Add(x + Mathf.Cos(l) * 3f, y + Mathf.Sin(l) * 3f, x + Mathf.Cos(l) * 8f, y + Mathf.Sin(l) * 8f,
                        x + Mathf.Cos(r) * 8f, y + Mathf.Sin(r) * 8f, x + Mathf.Cos(r) * 3f, y + Mathf.Sin(r) * 3f, c, c, c, c);
                }
                AvStrokes.Fill(b, x - 1.5f, y - 1.5f, 3, 3, c);
                break;
        }
    }
}
