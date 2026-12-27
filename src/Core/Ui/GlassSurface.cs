using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Puts a <see cref="GlassPainter"/> on a canvas: two layers of lines and areas, still and moving, and the letters on top. Labels are made
/// once and used again; a label that did not change is not touched.
/// </summary>
public sealed class GlassSurface
{
    private struct Shown
    {
        public uint Hash;
        public int Length;
        public float X, Y, Cap;
        public Rgba Ink;
        public GlassFace Face;
        public GlassAlign Align;
        public bool On;
    }

    public readonly GlassPainter Page, Live;

    private readonly RectTransform root;
    private readonly AvVector page, live;
    private readonly RectTransform letters;
    private readonly TextMeshProUGUI[] labels = new TextMeshProUGUI[GlassRules.MaxRuns];
    private readonly Shown[] shown = new Shown[GlassRules.MaxRuns];
    private int made, used;

    /// <summary>The canvas must be as large as the page in units, with its origin where the canvas has it: this fills it.</summary>
    public GlassSurface(RectTransform canvas, string name, int layer)
    {
        var go = new GameObject(name, typeof(RectTransform)) { layer = layer };
        root = (RectTransform)go.transform;
        root.SetParent(canvas, false);
        Fill(root);
        page = Layer("Page", GlassRules.MaxQuads, layer);
        live = Layer("Live", GlassRules.MaxLiveQuads, layer);
        var text = new GameObject("Letters", typeof(RectTransform)) { layer = layer };
        letters = (RectTransform)text.transform;
        letters.SetParent(root, false);
        Fill(letters);
        Page = new GlassPainter(page.Buffer);
        Live = new GlassPainter(live.Buffer, 1);
    }

    private AvVector Layer(string name, int quads, int layer)
    {
        AvVector v = AvVector.Create(root, name, quads);
        v.gameObject.layer = layer;
        return v;
    }

    private static void Fill(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = Vector2.zero;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        rt.localScale = Vector3.one;
    }

    /// <summary>Makes the labels ahead of time, so that the first picture costs nothing.</summary>
    public void Prepare(int count)
    {
        while (made < count && made < labels.Length) Make();
    }

    public void ShowLive() => live.Commit();

    public void ShowPage()
    {
        page.Commit();
        int n = Page.RunCount;
        for (int i = 0; i < n; i++) Set(i, in Page.Runs[i]);
        for (int i = n; i < used; i++)
        {
            if (!shown[i].On) continue;
            labels[i].enabled = false;
            shown[i].On = false;
        }
        used = n;
    }

    private void Make()
    {
        var go = new GameObject("T" + made, typeof(RectTransform), typeof(CanvasRenderer)) { layer = root.gameObject.layer };
        go.transform.SetParent(letters, false);
        TextMeshProUGUI t = go.AddComponent<TextMeshProUGUI>();
        t.raycastTarget = false;
        t.enableAutoSizing = false;
        t.richText = false;
        t.characterSpacing = 0f;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.overflowMode = TextOverflowModes.Overflow;
        t.enabled = false;
        t.rectTransform.anchorMin = t.rectTransform.anchorMax = Vector2.zero;
        t.rectTransform.sizeDelta = new Vector2(10f, 10f);
        labels[made++] = t;
    }

    private void Set(int i, in GlassRun run)
    {
        while (made <= i) Make();
        TextMeshProUGUI t = labels[i];
        ref Shown was = ref shown[i];
        bool fresh = !was.On;
        if (fresh) t.enabled = true;
        if (fresh || was.Face != run.Face)
        {
            TMP_FontAsset font = AvType.Face(run.Face == GlassFace.Label ? AvFace.CondStrong : AvFace.MonoStrong);
            if (font != null && t.font != font) t.font = font;
            was.Cap = -1f;
        }
        if (was.Cap != run.Cap) t.fontSize = run.Cap / GlassFont.CapHeight(run.Face);
        if (fresh || was.Align != run.Align)
        {
            float px = run.Align == GlassAlign.Left ? 0f : run.Align == GlassAlign.Right ? 1f : 0.5f;
            t.rectTransform.pivot = new Vector2(px, 0.5f);
            // Capline: the middle of the capitals stands at the middle of the box.
            t.alignment = run.Align == GlassAlign.Left ? TextAlignmentOptions.CaplineLeft
                : run.Align == GlassAlign.Right ? TextAlignmentOptions.CaplineRight : TextAlignmentOptions.Capline;
        }
        if (fresh || was.X != run.X || was.Y != run.Y) t.rectTransform.anchoredPosition = new Vector2(run.X, Page.H - run.Y);
        if (fresh || was.Ink.R != run.Ink.R || was.Ink.G != run.Ink.G || was.Ink.B != run.Ink.B || was.Ink.A != run.Ink.A)
            t.color = new Color(run.Ink.R, run.Ink.G, run.Ink.B, run.Ink.A);
        if (was.Hash != run.Hash || was.Length != run.Length) t.SetCharArray(Page.Chars, run.Start, run.Length);
        was.Hash = run.Hash;
        was.Length = run.Length;
        was.X = run.X;
        was.Y = run.Y;
        was.Cap = run.Cap;
        was.Ink = run.Ink;
        was.Face = run.Face;
        was.Align = run.Align;
        was.On = true;
    }
}
