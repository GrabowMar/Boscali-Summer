using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>Per-part marks for a HUD damage silhouette that has no per-part art: a soft spot over each part where it sits
/// on the airframe, named after the part so the game colours it as that part takes hits.</summary>
internal static class PartDamageMarks
{
    private const float MinSpan = .07f; // small parts still need a visible mark
    private static Sprite spot, schematic, schematicOf;

    internal static List<PartStatusDisplay> Build(Aircraft aircraft, Image silhouette, bool fromFront)
    {
        var marks = new List<PartStatusDisplay>();
        if (silhouette == null || silhouette.sprite == null) return marks;
        var areas = new Dictionary<string, Rect>();
        Rect all = Rect.zero;
        foreach (UnitPart part in aircraft.partLookup)
        {
            if (part == null || !Footprint(aircraft.transform, part, fromFront, out Rect area)) continue;
            all = areas.Count == 0 ? area : Union(all, area);
            areas[part.name] = areas.TryGetValue(part.name, out Rect have) ? Union(have, area) : area;
        }
        if (all.width <= 0f || all.height <= 0f) return marks;

        Rect drawn = Drawn(silhouette.sprite);
        var frame = new GameObject("PartMarks", typeof(RectTransform), typeof(AspectRatioFitter)) { layer = silhouette.gameObject.layer };
        frame.transform.SetParent(silhouette.transform, false);
        AspectRatioFitter fit = frame.GetComponent<AspectRatioFitter>();
        fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
        fit.aspectRatio = silhouette.sprite.rect.width / silhouette.sprite.rect.height;
        foreach (KeyValuePair<string, Rect> pair in areas)
        {
            Rect a = pair.Value;
            var centre = new Vector2(drawn.xMin + (a.center.x - all.xMin) / all.width * drawn.width,
                drawn.yMin + (a.center.y - all.yMin) / all.height * drawn.height);
            Vector2 half = new Vector2(Mathf.Max(MinSpan, a.width / all.width * drawn.width),
                Mathf.Max(MinSpan, a.height / all.height * drawn.height)) * .5f;
            Image image = new GameObject(pair.Key, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image)).GetComponent<Image>();
            image.gameObject.layer = frame.layer;
            RectTransform rect = image.rectTransform;
            rect.SetParent(frame.transform, false);
            rect.anchorMin = centre - half;
            rect.anchorMax = centre + half;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            image.sprite = Spot();
            image.raycastTarget = false;
            image.color = new Color(1f, 1f, 0f, 0f); // the game fades it in, yellow to red, as the part is hit
            marks.Add(new PartStatusDisplay { partImage = image, redStatusThreshold = 30f });
        }
        return marks;
    }

    private static Rect Union(Rect a, Rect b) =>
        Rect.MinMaxRect(Mathf.Min(a.xMin, b.xMin), Mathf.Min(a.yMin, b.yMin), Mathf.Max(a.xMax, b.xMax), Mathf.Max(a.yMax, b.yMax));

    // The part's solid shapes seen from above (x right, z forward) or from the front (x right, y up), in aircraft space.
    private static bool Footprint(Transform airframe, UnitPart part, bool fromFront, out Rect area)
    {
        bool any = false;
        Vector2 min = default, max = default;
        foreach (Collider shape in part.GetComponentsInChildren<Collider>(true))
        {
            if (!shape.enabled || shape.isTrigger || shape.GetComponentInParent<UnitPart>(true) != part || !LocalBounds(shape, out Bounds b)) continue;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1));
                Vector3 p = airframe.InverseTransformPoint(shape.transform.TransformPoint(corner));
                var flat = new Vector2(p.x, fromFront ? p.y : p.z);
                min = any ? Vector2.Min(min, flat) : flat;
                max = any ? Vector2.Max(max, flat) : flat;
                any = true;
            }
        }
        area = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        return any;
    }

    private static bool LocalBounds(Collider shape, out Bounds b)
    {
        switch (shape)
        {
            case BoxCollider box: b = new Bounds(box.center, box.size); return true;
            case SphereCollider ball: b = new Bounds(ball.center, Vector3.one * ball.radius * 2f); return true;
            case CapsuleCollider tube:
                Vector3 size = Vector3.one * tube.radius * 2f;
                size[tube.direction] = Mathf.Max(tube.height, tube.radius * 2f);
                b = new Bounds(tube.center, size);
                return true;
            case MeshCollider mesh when mesh.sharedMesh != null: b = mesh.sharedMesh.bounds; return true;
            default: b = default; return false;
        }
    }

    // A faint fill with a bright edge, drawn from a solid top-down icon, for an airframe with no schematic of its own.
    internal static Sprite Schematic(Sprite icon)
    {
        if (schematic != null && schematicOf == icon) return schematic;
        const int N = 256, Edge = 3;
        Color32[] solid = ReadBack(icon, N);
        bool Inside(int x, int y) => x >= 0 && y >= 0 && x < N && y < N && solid[y * N + x].a >= 128;
        var pixels = new Color32[N * N];
        for (int i = 0; i < pixels.Length; i++)
        {
            int x = i % N, y = i / N;
            if (!Inside(x, y)) continue;
            bool edge = !Inside(x - Edge, y) || !Inside(x + Edge, y) || !Inside(x, y - Edge) || !Inside(x, y + Edge);
            pixels[i] = new Color32(255, 255, 255, (byte)(edge ? 230 : 45));
        }
        var texture = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontUnloadUnusedAsset };
        texture.SetPixels32(pixels);
        texture.Apply();
        Sprite sprite = Sprite.Create(texture, new Rect(0f, 0f, N, N), new Vector2(.5f, .5f), 100f);
        sprite.hideFlags = HideFlags.DontUnloadUnusedAsset;
        schematicOf = icon;
        return schematic = sprite;
    }

    // Where the silhouette is drawn within its sprite, 0..1.
    private static Rect Drawn(Sprite sprite)
    {
        const int N = 128;
        Color32[] pixels = ReadBack(sprite, N);
        int x0 = N, y0 = N, x1 = -1, y1 = -1;
        for (int i = 0; i < pixels.Length; i++)
        {
            if (pixels[i].a < 40) continue;
            x0 = Mathf.Min(x0, i % N); x1 = Mathf.Max(x1, i % N);
            y0 = Mathf.Min(y0, i / N); y1 = Mathf.Max(y1, i / N);
        }
        return x1 < x0 ? new Rect(0f, 0f, 1f, 1f) : Rect.MinMaxRect(x0 / (float)N, y0 / (float)N, (x1 + 1) / (float)N, (y1 + 1) / (float)N);
    }

    // Bundle textures cannot be read directly: draw the sprite into a target and read that.
    private static Color32[] ReadBack(Sprite sprite, int size)
    {
        Texture2D texture = sprite.texture;
        Rect source = sprite.textureRect;
        RenderTexture target = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32);
        RenderTexture previous = RenderTexture.active;
        Graphics.Blit(texture, target, new Vector2(source.width / texture.width, source.height / texture.height),
            new Vector2(source.x / texture.width, source.y / texture.height));
        RenderTexture.active = target;
        var copy = new Texture2D(size, size, TextureFormat.RGBA32, false);
        copy.ReadPixels(new Rect(0f, 0f, size, size), 0, 0);
        RenderTexture.active = previous;
        RenderTexture.ReleaseTemporary(target);
        Color32[] pixels = copy.GetPixels32();
        Object.Destroy(copy);
        return pixels;
    }

    private static Sprite Spot()
    {
        if (spot != null) return spot;
        const int N = 32;
        var texture = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontUnloadUnusedAsset };
        var pixels = new Color32[N * N];
        for (int i = 0; i < pixels.Length; i++)
        {
            float d = new Vector2(i % N + .5f - N * .5f, i / N + .5f - N * .5f).magnitude / (N * .5f);
            pixels[i] = new Color32(255, 255, 255, (byte)(255f * Mathf.Clamp01((1f - d) * 2.5f)));
        }
        texture.SetPixels32(pixels);
        texture.Apply();
        spot = Sprite.Create(texture, new Rect(0f, 0f, N, N), new Vector2(.5f, .5f), 100f);
        spot.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return spot;
    }
}
