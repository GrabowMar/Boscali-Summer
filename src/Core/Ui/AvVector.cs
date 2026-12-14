using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

public sealed class AvVector : MaskableGraphic
{
    public AvQuadBuffer Buffer { get; private set; }

    public static AvVector Create(RectTransform parent, string name, int capacity, float glow, float glowAlpha)
    {
        AvVector v = Create(parent, name, glow > 0f ? capacity * 3 : capacity);
        v.Buffer.Glow = glow;
        v.Buffer.GlowAlpha = glowAlpha;
        return v;
    }

    /// <summary>A HUD vector whose halo follows the HUD style (HudGlow) at every Clear; room for the halo quads is always reserved.</summary>
    public static AvVector CreateHud(RectTransform parent, string name, int capacity)
    {
        AvVector v = Create(parent, name, capacity * 3);
        v.Buffer.FollowStyle = true;
        v.Buffer.Glow = HudGlow.Stroke;
        v.Buffer.GlowAlpha = HudGlow.Alpha;
        return v;
    }

    public static AvVector Create(RectTransform parent, string name, int capacity)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(AvVector));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, worldPositionStays: false);
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = Vector2.zero;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        rt.localScale = Vector3.one;

        var vector = go.GetComponent<AvVector>();
        vector.raycastTarget = false;
        vector.Buffer = new AvQuadBuffer(capacity);
        return vector;
    }

    private ulong committedHash;
    private int committedCount = -1;
    private bool geometryDirty;

    public void Commit(bool force = false)
    {
        AvQuadBuffer b = Buffer;
        if (force)
        {
            committedCount = -1;
            SetVerticesDirty();
            return;
        }
        if (b != null && b.Count == committedCount && b.ContentHash == committedHash) return;
        committedCount = b != null ? b.Count : -1;
        committedHash = b != null ? b.ContentHash : 0;
        SetVerticesDirty();
    }

    public override void SetVerticesDirty()
    {
        base.SetVerticesDirty();
        geometryDirty = true;
        HudLayer.TrackDirtyVector(this);
    }

    internal void FlushGeometryIfDirty()
    {
        if (!geometryDirty || !isActiveAndEnabled) return;
        UpdateGeometry();
    }

    private Mesh mesh;
    private Vector3[] verts;
    private Color32[] cols;
    private Vector2[] uvs;
    private int[] tris;
    private int meshQuads = -1;

    protected override void UpdateGeometry()
    {
        geometryDirty = false;
        AvQuadBuffer b = Buffer;
        int n = b != null ? b.Count : 0;
        if (mesh == null)
        {
            mesh = new Mesh { name = "AvVector", hideFlags = HideFlags.HideAndDontSave };
            mesh.MarkDynamic();
        }
        if (n <= 0)
        {
            if (meshQuads != 0) mesh.Clear();
            meshQuads = 0;
            canvasRenderer.SetMesh(mesh);
            return;
        }

        int needQuads = 1;
        while (needQuads < n && needQuads < b.Capacity) needQuads <<= 1;
        if (needQuads > b.Capacity) needQuads = b.Capacity;

        int cap = 4 * needQuads;
        if (verts == null || verts.Length < cap)
        {
            verts = new Vector3[cap];
            cols = new Color32[cap];
            uvs = new Vector2[cap];
            tris = new int[6 * needQuads];
            for (int q = 0, t = 0; q < needQuads; q++, t += 6)
            {
                int i = q * 4;
                tris[t] = i; tris[t + 1] = i + 1; tris[t + 2] = i + 2;
                tris[t + 3] = i + 2; tris[t + 4] = i + 3; tris[t + 5] = i;
            }
            meshQuads = -1;
        }

        Color tint = color;
        bool plain = tint == Color.white;
        float[] x = b.X, y = b.Y;
        Rgba[] c = b.C;
        int nv = n * 4;
        for (int i = 0; i < nv; i++)
        {
            verts[i] = new Vector3(x[i], y[i], 0f);
            Rgba s = c[i];
            cols[i] = plain
                ? new Color32(Byte(s.R), Byte(s.G), Byte(s.B), Byte(s.A))
                : new Color32(Byte(s.R * tint.r), Byte(s.G * tint.g), Byte(s.B * tint.b), Byte(s.A * tint.a));
        }

        if (n != meshQuads)
        {
            mesh.Clear();
            mesh.SetVertices(verts, 0, nv);
            mesh.SetColors(cols, 0, nv);
            mesh.SetUVs(0, uvs, 0, nv);
            mesh.SetTriangles(tris, 0, n * 6, 0);
            meshQuads = n;
        }
        else
        {
            mesh.SetVertices(verts, 0, nv);
            mesh.SetColors(cols, 0, nv);
        }
        canvasRenderer.SetMesh(mesh);
    }

    private static byte Byte(float v) => v <= 0f ? (byte)0 : v >= 1f ? (byte)255 : (byte)(v * 255f + 0.5f);

    protected override void OnDestroy()
    {
        HudLayer.UntrackDirtyVector(this);
        if (mesh != null) Destroy(mesh);
        mesh = null;
        base.OnDestroy();
    }
}
