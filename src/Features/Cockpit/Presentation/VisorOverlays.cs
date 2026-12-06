using System.Collections.Generic;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Presentation.Scope;
using BoscaliSummer.Features.Cockpit.Runtime;
using TMPro;
using UnityEngine.UI;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

internal sealed class VisorBootHud
{
    private const int Quads = 96;

    private const float Pt = 16.8f, TitlePt = 14f, OnlinePt = 19f, Row = 21f, TitleY = 600f, FirstY = 632f, Advance = Pt * ScopeText.DesignAdvance;
    private const string Title = "VISOR SELF-TEST · HMD-9";

    private readonly VisorBootClock clock = new VisorBootClock();
    private readonly BootLine[] lines = new BootLine[VisorBoot.MaxLines];
    private readonly char[] buf = new char[VisorBoot.Cols + 8];
    private readonly char[] online = new char[48];
    private RectTransform canvasRoot, root;
    private AvVector mesh;
    private ScopeText text;
    private int lineCount, onlineLen, resolvedHeard, startedHeard;
    private float lastK, t;
    private bool collapsedHeard, onlineBeat, alignHeard;

    public bool Active => clock.Active;
    public BootMode Mode => clock.Mode;

    public float Age => clock.Active ? t : 0f;
    internal int LineCount => lineCount;
    internal bool Shown => root != null && root.gameObject.activeSelf;

    public float Progress(BootGroup group) => clock.Active ? VisorBoot.Reveal(clock.Mode, group, t) : 1f;

    public float Alpha(BootGroup group) => clock.Active ? VisorBoot.Flicker(VisorBoot.Reveal(clock.Mode, group, t), t) : 1f;

    public bool TakeOnlineBeat() { bool b = onlineBeat; onlineBeat = false; return b; }

    public void Begin(BootMode mode, float time, in BootInputs inputs, string callsign)
    {
        lineCount = mode == BootMode.Full ? VisorBoot.BuildLines(inputs, lines) : 0;
        string tail = mode == BootMode.Full ? "VISOR ONLINE" : "VISOR RESYNC";
        string closing = string.IsNullOrEmpty(callsign) ? tail : tail + " · " + callsign;
        onlineLen = System.Math.Min(closing.Length, online.Length);
        closing.CopyTo(0, online, 0, onlineLen);
        resolvedHeard = startedHeard = 0;
        collapsedHeard = onlineBeat = alignHeard = false;
        clock.Start(mode, time);
        t = 0f;
        PlaySound(mode == BootMode.Full ? VisorClip.PowerUp : VisorClip.Resync);
    }

    public void Hold(float seconds, float time) => clock.Hold(seconds, time);

    public bool Step(float time, bool allowed, bool warning)
    {
        if (!clock.Step(time, allowed, warning)) { Hide(); return false; }
        t = clock.Age(time);
        if (Ensure()) Paint();
        return true;
    }

    public void Abort()
    {
        clock.Cut();
        Hide();
    }

    public void Hide()
    {
        if (root != null && root.gameObject.activeSelf) root.gameObject.SetActive(false);
    }

    private bool Ensure()
    {
        if (root != null && canvasRoot != null) return true;
        root = null;
        if (!NativeRefs.HudCanvas(out _, out Canvas canvas)) return false;
        canvasRoot = (RectTransform)canvas.transform;
        VanillaHudStyle.TryHudFont(out TMPro.TMP_FontAsset font, out Material fontMaterial);
        root = HudUi.CenterHolder(HudLayer.Ensure() ? HudLayer.Static : canvasRoot, "BoscaliBoot");
        mesh = AvVector.Create(root, "Boot", Quads, HudGlow.Stroke, HudGlow.Alpha);
        text = new ScopeText(HudUi.CenterHolder(root, "Words"), font, fontMaterial);
        lastK = 0f;
        return true;
    }

    private void Paint()
    {
        float k = canvasRoot.rect.height / 1080f;
        if (!(k > 0.01f)) return;
        if (!root.gameObject.activeSelf) root.gameObject.SetActive(true);
        if (k != lastK) { root.localScale = new Vector3(k, k, 1f); lastK = k; }
        float refW = canvasRoot.rect.width / k;
        VanillaHudStyle.Palette palette = VanillaHudStyle.Colours;
        Color ink = palette.AllClear;
        Color bright = VanillaHudStyle.InkHi;
        BootMode mode = clock.Mode;

        AvQuadBuffer b = mesh.Buffer;
        b.Clear();

        float sweepAlpha = VisorBoot.SweepAlpha(mode, t);
        if (sweepAlpha > 0f)
        {
            float half = VisorBoot.SweepWidth(mode, t) * refW * 0.5f;
            AvStrokes.Line(b, -half, 0f, half, 0f, 2f, bright.ToRgba().WithAlpha(sweepAlpha));
            AvStrokes.Line(b, -half * 0.8f, 4f, half * 0.8f, 4f, 1f, ink.ToRgba().WithAlpha(sweepAlpha * 0.4f));
            AvStrokes.Line(b, -half * 0.8f, -4f, half * 0.8f, -4f, 1f, ink.ToRgba().WithAlpha(sweepAlpha * 0.4f));
        }

        VisorBoot.Align(mode, t, out float box, out float alignAlpha);
        if (!alignHeard && t >= VisorBoot.AlignLockS(mode)) { alignHeard = true; PlaySound(VisorClip.Align); }
        if (alignAlpha > 0f)
        {
            Rgba c = bright.ToRgba().WithAlpha(alignAlpha);
            const float arm = 12f;
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sy = -1; sy <= 1; sy += 2)
                {
                    float cx = sx * box, cy = sy * box;
                    AvStrokes.Line(b, cx, cy, cx - sx * arm, cy, 1.5f, c);
                    AvStrokes.Line(b, cx, cy, cx, cy - sy * arm, 1.5f, c);
                }
        }

        float left = -VisorBoot.Cols * Advance * 0.5f;
        text.Begin();
        if (VisorBoot.ListShown(mode, t)) PaintList(b, left, ink, bright, palette);
        float onlineAlpha = VisorBoot.OnlineAlpha(mode, t);
        if (onlineAlpha > 0f)
        {
            if (!collapsedHeard)
            {
                collapsedHeard = true;
                onlineBeat = true;
                if (mode == BootMode.Full) PlaySound(VisorClip.Online);
            }

            text.Draw(new System.ReadOnlySpan<char>(online, 0, onlineLen), 0f, FirstY - 540f, OnlinePt, ScopeAlign.Center, ink.WithAlpha(onlineAlpha), false);
            float w = onlineLen * OnlinePt * ScopeText.DesignAdvance;
            AvStrokes.Line(b, -w * 0.5f, Y(FirstY + 13f), w * 0.5f, Y(FirstY + 13f), HudStroke.Hairline, ink.ToRgba().WithAlpha(onlineAlpha * 0.8f));
        }
        if (alignAlpha > 0f)
            text.Draw("ALIGN", 0f, -(box + 12f), 10f, ScopeAlign.Center, bright.WithAlpha(alignAlpha), false);
        text.End();
        mesh.Commit();
    }

    private void PaintList(AvQuadBuffer b, float left, Color ink, Color bright, VanillaHudStyle.Palette palette)
    {
        float width = VisorBoot.Cols * Advance;

        float typedTitle = Mathf.Clamp01((t - VisorBoot.ListStartS + 0.1f) / 0.2f);
        if (typedTitle > 0f)
        {
            int n = Mathf.Min(Title.Length, Mathf.CeilToInt(Title.Length * typedTitle));
            text.Draw(System.MemoryExtensions.AsSpan(Title, 0, n), left, TitleY - 540f, TitlePt, ScopeAlign.Left, bright, false);
            Rgba rule = ink.ToRgba().WithAlpha(0.6f);
            float ruleY = Y(TitleY + 13f), fill = VisorBoot.Progress(lines, lineCount, t) * width;
            AvStrokes.Line(b, left, ruleY, left + width, ruleY, 1f, ink.ToRgba().WithAlpha(0.3f));
            if (fill > 0f) AvStrokes.Line(b, left, ruleY, left + fill, ruleY, 2f, bright.ToRgba());

            float x0 = left - 9f, x1 = left + width + 9f, top = TitleY - 14f, bottom = FirstY + (lineCount - 1) * Row + 13f;
            const float arm = 9f;
            AvStrokes.Line(b, x0, Y(top), x0 + arm, Y(top), 1f, rule); AvStrokes.Line(b, x0, Y(top), x0, Y(top + arm), 1f, rule);
            AvStrokes.Line(b, x1, Y(top), x1 - arm, Y(top), 1f, rule); AvStrokes.Line(b, x1, Y(top), x1, Y(top + arm), 1f, rule);
            AvStrokes.Line(b, x0, Y(bottom), x0 + arm, Y(bottom), 1f, rule); AvStrokes.Line(b, x0, Y(bottom), x0, Y(bottom - arm), 1f, rule);
            AvStrokes.Line(b, x1, Y(bottom), x1 - arm, Y(bottom), 1f, rule); AvStrokes.Line(b, x1, Y(bottom), x1, Y(bottom - arm), 1f, rule);
        }
        int resolved = 0;
        for (int i = 0; i < lineCount; i++)
        {
            BootLine line = lines[i];
            int len = VisorBoot.Left(buf, line, t);
            if (len == 0) continue;
            float y = FirstY + i * Row - 540f;
            text.Draw(new System.ReadOnlySpan<char>(buf, 0, len), left, y, Pt, ScopeAlign.Left, ink.WithAlpha(0.92f), false);
            if (VisorBoot.Resolved(line, t))
            {
                resolved++;

                bool snap = t - line.ResolveS < VisorBoot.SnapS;
                Color word = snap ? Color.Lerp(bright, Color.white, 0.6f) : ToneColour(line.Tone, ink, bright, palette);
                text.Draw(line.Result, left + (VisorBoot.Cols - line.Result.Length) * Advance, y, Pt, ScopeAlign.Left, word, snap || line.Tone != BootTone.Ok);
            }
            else if (VisorBoot.Typed(line, t))
            {
                buf[0] = VisorBoot.Spin(t);
                text.Draw(new System.ReadOnlySpan<char>(buf, 0, 1), left + (VisorBoot.Cols - 1) * Advance, y, Pt, ScopeAlign.Left, bright, false);
            }
        }

        while (startedHeard < lineCount && t >= lines[startedHeard].StartS) { PlaySound(VisorClip.Tick); startedHeard++; }
        while (resolvedHeard < resolved)
        {
            BootLine line = lines[resolvedHeard];
            PlaySound(line.Tone == BootTone.Ok || line.Tone == BootTone.Info ? VisorClip.Ok : VisorClip.Fault);
            resolvedHeard++;
        }
    }

    private static Color ToneColour(BootTone tone, Color ink, Color bright, VanillaHudStyle.Palette p) =>
        tone == BootTone.Bad ? p.Alert : tone == BootTone.Warn ? p.Warning : tone == BootTone.Info ? bright : ink;

    private static float Y(float fromTop) => 540f - fromTop;

    private static void PlaySound(VisorClip clip) => VisorSound.Play(clip);

    public void Destroy()
    {
        clock.Cut();
        if (root != null) Object.Destroy(root.gameObject);
        root = null;
        canvasRoot = null;
    }
}

internal static class VisorGlitch
{
    public const string UiShader = "NOA/UI/VisorGlitch";
    private static readonly int FxId = ShaderIds.BH_Fx, Tear0Id = ShaderIds.BH_Tear0, Tear1Id = ShaderIds.BH_Tear1, Tear2Id = ShaderIds.BH_Tear2,
        ChromaId = ShaderIds.BH_Chroma, DropId = ShaderIds.BH_Drop, BarsId = ShaderIds.BH_Bars, Calm0Id = ShaderIds.BH_Calm0, Calm1Id = ShaderIds.BH_Calm1;
    private static readonly Vector4 NoRect = new Vector4(2f, 2f, -1f, -1f);
    private static readonly Vector3[] corners = new Vector3[4];
    private static readonly List<Transform> roots = new List<Transform>(8);
    private static readonly List<Graphic> graphics = new List<Graphic>(512);
    private static Material ui;
    private static float nextResolve, nextScan;
    private static bool live, dirty;
    private static RectTransform calmPage;

    internal static bool Disabled { get; private set; }

    internal static void SetDisabled(bool disabled)
    {
        if (Disabled == disabled) return;
        Disabled = disabled;
        Off();
        if (ui != null)
        {
            for (int r = 0; r < roots.Count; r++)
            {
                if (roots[r] == null) continue;
                roots[r].GetComponentsInChildren(true, graphics);
                for (int i = 0; i < graphics.Count; i++) if (IsLineArt(graphics[i]) && graphics[i].material == ui) graphics[i].material = null;
            }
            graphics.Clear();
            nextScan = 0f;
            dirty = true;
        }
        VanillaHudStyle.UseStockText(disabled);
    }

    public static bool Ready
    {
        get
        {
            if (Disabled) return false;
            if (ui != null) return true;
            if (Time.unscaledTime < nextResolve) return false;
            nextResolve = Time.unscaledTime + 5f;
            Shader shader = AvBundle.Shader(UiShader);
            if (shader == null || AvBundle.Shader(VanillaHudStyle.GlitchTextShader) == null) return false;
            ui = MaterialPool.GetOrCreate("Boscali visor glitch", shader);
            return true;
        }
    }

    internal static Material LineArt => ui;

    public static void Attach(Transform root)
    {
        if (root == null || roots.Contains(root)) return;
        roots.Add(root);
        dirty = true;
    }

    public static void Rescan() => dirty = true;

    private static bool IsLineArt(Graphic graphic) =>
        graphic != null && !(graphic is TMP_Text) && !(graphic is TMP_SubMeshUI) &&
        graphic.GetComponentInParent<VisorGlitchExempt>() == null;

    public static void Scan(float now)
    {
        if (!Ready || (!dirty && !live) || now < nextScan) return;
        nextScan = now + 0.5f;
        dirty = false;
        Material stock = Graphic.defaultGraphicMaterial;
        for (int r = roots.Count - 1; r >= 0; r--)
        {
            Transform root = roots[r];
            if (root == null) { roots.RemoveAt(r); continue; }
            root.GetComponentsInChildren(true, graphics);
            for (int i = 0; i < graphics.Count; i++)
            {
                Graphic g = graphics[i];
                if (!IsLineArt(g)) continue;
                if (g.material == stock) g.material = ui;
            }
        }
        graphics.Clear();
    }

    public static void Drive(VisorFx fx)
    {
        if (!Ready) return;
        if (!fx.Glitching)
        {
            if (live) { Shader.SetGlobalVector(FxId, Vector4.zero); live = false; }
            return;
        }
        if (!live) nextScan = 0f;
        live = true;
        ApplyCalm();
        float[] t = fx.Tear;
        Shader.SetGlobalVector(FxId, new Vector4(1f, fx.Clock, fx.Seed, 0f));
        Shader.SetGlobalVector(Tear0Id, new Vector4(t[0], t[1], t[2], t[3]));
        Shader.SetGlobalVector(Tear1Id, new Vector4(t[4], t[5], t[6], t[7]));
        Shader.SetGlobalVector(Tear2Id, new Vector4(t[8], t[9], t[10], t[11]));
        Shader.SetGlobalVector(ChromaId, new Vector4(fx.Split, fx.Fine, fx.Roll, 0f));
        Shader.SetGlobalVector(DropId, new Vector4(fx.DropDensity, fx.DropFloor, fx.Flick, fx.Seed * 0.37f));
        Shader.SetGlobalVector(BarsId, new Vector4(fx.BarStrength, fx.BarPos, fx.BarGap, fx.BarJitter));
    }

    private static readonly Vector4 CentreCalm = new Vector4(0.31f, 0.10f, 0.71f, 0.62f);

    public static void SetCalm(RectTransform scopePage) => calmPage = scopePage;

    private static void ApplyCalm()
    {
        Shader.SetGlobalVector(Calm0Id, CentreCalm);
        Shader.SetGlobalVector(Calm1Id, ScreenRect(calmPage));
    }

    private static Vector4 ScreenRect(RectTransform rt)
    {
        if (rt == null || !rt.gameObject.activeInHierarchy || Screen.width <= 0) return NoRect;
        rt.GetWorldCorners(corners);
        float w = Screen.width, h = Screen.height;
        return new Vector4(corners[0].x / w, 1f - corners[1].y / h, corners[2].x / w, 1f - corners[0].y / h);
    }

    private static Material staticMat;
    private static GameObject staticGo;

    public static void ShowStatic(bool on)
    {
        if (!Ready) return;
        if (!on)
        {
            if (staticGo != null && staticGo.activeSelf) staticGo.SetActive(false);
            return;
        }
        if (staticGo == null)
        {
            if (!NativeRefs.HudCanvas(out _, out Canvas canvas)) return;
            if (staticMat == null)
            {
                staticMat = MaterialPool.Clone("Boscali visor static", ui);
                if (staticMat != null) staticMat.SetFloat(ShaderIds.BH_Static, 1f);
            }
            staticGo = new GameObject("BoscaliVisorStatic", typeof(RectTransform), typeof(CanvasRenderer), typeof(VisorStaticGraphic));
            var rt = (RectTransform)staticGo.transform;
            rt.SetParent(canvas.transform, false);
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero; rt.localScale = Vector3.one;
            Graphic g = staticGo.GetComponent<Graphic>();
            g.raycastTarget = false;
            g.material = staticMat;
        }
        if (!staticGo.activeSelf) staticGo.SetActive(true);
        Transform tr = staticGo.transform;
        if (tr.parent != null && tr.GetSiblingIndex() != tr.parent.childCount - 1) tr.SetAsLastSibling();
    }

    public static void Off()
    {
        if (live) { Shader.SetGlobalVector(FxId, Vector4.zero); live = false; }
        if (staticGo != null && staticGo.activeSelf) staticGo.SetActive(false);
    }

    public static void Reset()
    {
        SetDisabled(false);
        Off();
        if (staticGo != null) Object.Destroy(staticGo);
        staticGo = null;
        staticMat = null;
        ui = null;
        calmPage = null;
        roots.Clear();
        graphics.Clear();
        dirty = false;
        nextScan = nextResolve = 0f;
    }
}

internal static class HudUi
{
    public static RectTransform CenterHolder(RectTransform parent, string name)
    {
        var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = Vector2.zero;
        return rect;
    }

    public static CanvasGroup QuietGroup(GameObject go)
    {
        CanvasGroup group = go.AddComponent<CanvasGroup>();
        group.interactable = group.blocksRaycasts = false;
        return group;
    }
}

internal sealed class VisorGlitchExempt : MonoBehaviour { }

internal sealed class VisorStaticGraphic : MaskableGraphic
{
    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        Rect r = GetPixelAdjustedRect();
        var v = UIVertex.simpleVert;
        v.color = Color.white;
        v.position = new Vector3(r.xMin, r.yMin); vh.AddVert(v);
        v.position = new Vector3(r.xMin, r.yMax); vh.AddVert(v);
        v.position = new Vector3(r.xMax, r.yMax); vh.AddVert(v);
        v.position = new Vector3(r.xMax, r.yMin); vh.AddVert(v);
        vh.AddTriangle(0, 1, 2);
        vh.AddTriangle(2, 3, 0);
    }
}

internal sealed class VisorRim
{
    private const float TextAlpha = 1f, TextPt = HudType.Label, TextY = 1073f, TextInset = 34f;

    private RectTransform canvasRoot, root;

    internal Transform Root => root;
    private ScopeText text;
    private int drawnSig = int.MinValue;
    private bool on;
    private float lastK, drawnRefW;
    private string airframe = "";
    private Color drawnInk;

    public float Boot = 1f;

    private CanvasGroup group;
    private int flashStep, drawnFlash;
    private FlashKind flashKind;

    public void ApplyFx(float alpha, float flash, FlashKind kind)
    {
        if (group != null && group.alpha != alpha) group.alpha = alpha;
        flashStep = VisorTone.Step(flash);
        flashKind = kind;
    }

    public bool Ensure()
    {
        if (root != null && canvasRoot != null) return true;
        root = null;
        if (!NativeRefs.HudCanvas(out _, out Canvas canvas)) return false;
        canvasRoot = (RectTransform)canvas.transform;
        VanillaHudStyle.TryHudFont(out TMPro.TMP_FontAsset font, out Material fontMaterial);
        root = HudUi.CenterHolder(HudLayer.Ensure() ? HudLayer.Static : canvasRoot, "BoscaliRim");
        group = HudUi.QuietGroup(root.gameObject);
        text = new ScopeText(HudUi.CenterHolder(root, "Words"), font, fontMaterial);
        root.gameObject.SetActive(false);
        lastK = 0f;
        drawnSig = int.MinValue;
        drawnRefW = 0f;
        return true;
    }

    public void Read(bool show, string type)
    {
        on = show;
        if (!on) return;
        airframe = type ?? "";
    }

    public void Frame()
    {
        if (root == null) return;
        if (root.gameObject.activeSelf != on) root.gameObject.SetActive(on);
        if (!on) return;
        float k = canvasRoot.rect.height / 1080f;
        if (!(k > 0.01f)) return;
        if (k != lastK) { root.localScale = new Vector3(k, k, 1f); lastK = k; }
        float refW = canvasRoot.rect.width / k;
        Color ink = VisorTone.Ink(VanillaHudStyle.Colours.AllClear, flashKind, flashStep);
        int step = Boot >= 1f ? 31 : Mathf.Clamp((int)(Boot * 30f), 0, 30);
        int sig = step * 31 + airframe.GetHashCode() * 17;
        if (sig == drawnSig && refW == drawnRefW && ink == drawnInk && flashStep == drawnFlash) return;
        drawnFlash = flashStep;
        Paint(refW, step);
        drawnSig = sig;
        drawnRefW = refW;
        drawnInk = ink;
    }

    private void Paint(float refW, int step)
    {
        float p = step > 30 ? 1f : step / 30f;
        float cx = refW * 0.5f;

        text.Begin();
        if (p >= 0.55f && airframe.Length > 0)
        {
            float shown = Mathf.Clamp01((p - 0.55f) / 0.45f);
            Color tc = VanillaHudStyle.InkDim.WithAlpha(VisorTone.Alpha(TextAlpha, flashStep));
            int n = Mathf.Min(airframe.Length, Mathf.CeilToInt(airframe.Length * shown));
            if (n > 0) text.Draw(System.MemoryExtensions.AsSpan(airframe, 0, n), cx - TextInset, TextY - 540f, TextPt, ScopeAlign.Right, tc, false);
        }
        text.End();
    }

    public void Hide()
    {
        on = false;
        if (root != null) root.gameObject.SetActive(false);
    }

    public void Destroy()
    {
        if (root != null) Object.Destroy(root.gameObject);
        root = null;
        canvasRoot = null;
        group = null;
        on = false;
    }
}

internal static class VisorTone
{
    public const int Steps = 3;

    public static int Step(float flash) => flash <= 0f ? 0 : Mathf.Clamp(Mathf.RoundToInt(flash * Steps), 1, Steps);

    public static Color Ink(Color baseInk, FlashKind kind, int step)
    {
        if (step <= 0 || kind == FlashKind.None) return baseInk;
        float k = step / (float)Steps;
        return kind == FlashKind.Warning
            ? Color.Lerp(baseInk, VanillaHudStyle.Colours.Alert, k)
            : Color.Lerp(baseInk, Color.white, 0.85f * k);
    }

    public static float Alpha(float baseAlpha, int step) => baseAlpha + (1f - baseAlpha) * (step / (float)Steps);
}

internal static class BufferGuard
{
    private static readonly HashSet<string> Warned = new HashSet<string>();

    public static void Check(AvQuadBuffer buffer, string surface)
    {
        if (buffer == null || !buffer.Overflowed || !Warned.Add(surface)) return;
        Plugin.Logger?.LogWarning("[Hud] " + surface + " vector buffer full (" + buffer.Capacity + " quads); some strokes were dropped.");
    }
}
