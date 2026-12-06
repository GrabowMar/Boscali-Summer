using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace BoscaliSummer.Core.Ui;

public static class AvBlurSource
{
    private const float Interval = 1f / 30f;
    private static readonly int OffsetId = Shader.PropertyToID("_Offset");
    private static int users;
    private static bool hooked, grabOk, failed;
    private static float nextGrab;
    private static RenderTexture a, b, c;
    private static Material blur;
    private static CommandBuffer cmd;
    private static int frames;
    private static Recorder recorder;
    private static bool enabled;

    public static bool Enabled
    {
        get => enabled;
        set
        {
            if (enabled == value) return;
            enabled = value;
            if (!value) Unhook();
            else if (users > 0) Hook();
        }
    }

    public static RenderTexture Texture => grabOk ? a : null;

    public static void Acquire()
    {
        users++;
        Hook();
    }

    public static void Release()
    {
        if (users > 0) users--;
        if (users == 0) Unhook();
    }

    private static void Hook()
    {
        if (hooked || failed || !Enabled) return;
        Shader s = AvBundle.Shader("NOA/UI/Blur");
        if (s == null) { failed = true; return; }
        if (blur == null) blur = new Material(s) { name = "NOA UI Blur" };
        RenderPipelineManager.endCameraRendering += OnEndCamera;
        hooked = true;
    }

    private static void Unhook()
    {
        if (!hooked) return;
        RenderPipelineManager.endCameraRendering -= OnEndCamera;
        hooked = false;
        if (cmd != null) { cmd.Release(); cmd = null; }
        if (a != null) { a.Release(); Object.Destroy(a); a = null; }
        if (b != null) { b.Release(); Object.Destroy(b); b = null; }
        if (c != null) { c.Release(); Object.Destroy(c); c = null; }
        grabOk = false;
    }

    private static void OnEndCamera(ScriptableRenderContext ctx, Camera cam)
    {
        if (!Enabled || users == 0 || cam == null || cam.targetTexture != null || cam.cameraType != CameraType.Game) return;
        if (cam != LastScreenCamera()) return;
        if (Time.unscaledTime < nextGrab) return;
        nextGrab = Time.unscaledTime + Interval;
        try
        {
            int w = Mathf.Max(16, Screen.width / 4), h = Mathf.Max(16, Screen.height / 4);
            if (a == null || a.width != w || a.height != h)
            {
                if (a != null) { a.Release(); Object.Destroy(a); }
                if (b != null) { b.Release(); Object.Destroy(b); }
                if (c != null) { c.Release(); Object.Destroy(c); }
                a = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32) { name = "NOA Blur A" };
                b = new RenderTexture(Mathf.Max(8, w / 2), Mathf.Max(8, h / 2), 0, RenderTextureFormat.ARGB32) { name = "NOA Blur B" };
                c = new RenderTexture(Mathf.Max(4, w / 4), Mathf.Max(4, h / 4), 0, RenderTextureFormat.ARGB32) { name = "NOA Blur C" };
            }
            cmd ??= new CommandBuffer { name = "NOA.UI.Blur" };
            cmd.Clear();
            cmd.BeginSample("NOA.UI.Blur");
            cmd.Blit(BuiltinRenderTextureType.CameraTarget, a);

            blur.SetFloat(OffsetId, 2f);
            cmd.Blit(a, b, blur, 0);
            cmd.Blit(b, c, blur, 0);
            cmd.Blit(c, b, blur, 1);
            cmd.Blit(b, a, blur, 1);
            cmd.EndSample("NOA.UI.Blur");

            Graphics.ExecuteCommandBuffer(cmd);
            grabOk = true;
            frames++;
        }
        catch (System.Exception ex)
        {
            ModLog.WarnOnce("AvBlurSource.Grab", ex);
            failed = true;
            Unhook();
        }
    }

    private static Camera LastScreenCamera()
    {
        Camera best = null;
        foreach (Camera cam in Camera.allCameras)
            if (cam.enabled && cam.cameraType == CameraType.Game && cam.targetTexture == null && (best == null || cam.depth > best.depth)) best = cam;
        return best;
    }

    public static Dictionary<string, object> Probe()
    {
        if (recorder == null) { recorder = Recorder.Get("NOA.UI.Blur"); recorder.enabled = true; }
        return new Dictionary<string, object>
        {
            { "grabOk", grabOk }, { "failed", failed }, { "frames", frames },
            { "blurGpuMs", recorder.isValid ? recorder.gpuElapsedNanoseconds / 1e6 : -1.0 },
            { "meanLuma", MeanLuma(c) }, { "lumaA", MeanLuma(a) },
            { "frostLayers", CountFrost() },
        };
    }

    private static double MeanLuma(RenderTexture rt)
    {
        if (!grabOk || rt == null) return -1.0;
        RenderTexture prev = RenderTexture.active;
        var t = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
        RenderTexture.active = rt;
        t.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        RenderTexture.active = prev;
        double sum = 0;
        Color32[] px = t.GetPixels32();
        foreach (Color32 p in px) sum += (p.r + p.g + p.b) / 3.0;
        Object.Destroy(t);
        return px.Length > 0 ? sum / px.Length : -1.0;
    }

    private static string CountFrost() => AvFrost.CountText();
}

[RequireComponent(typeof(RawImage))]
public sealed class AvFrost : MonoBehaviour
{
    private static readonly List<AvFrost> all = new List<AvFrost>(16);

    internal static string CountText()
    {
        int total = 0, shown = 0;
        for (int i = all.Count - 1; i >= 0; i--)
        {
            AvFrost f = all[i];
            if (f == null) { all.RemoveAt(i); continue; }
            if (!f.gameObject.activeInHierarchy) continue;
            total++;
            RawImage img = f.image;
            if (img != null && img.enabled && img.texture != null) shown++;
        }
        return shown + "/" + total;
    }

    private RawImage img;
    private RawImage image => img != null ? img : img = GetComponent<RawImage>();
    private RectTransform rect => (RectTransform)transform;
    private readonly Vector3[] corners = new Vector3[4];
    private Image backdrop;
    private Color backdropTint;

    public static AvFrost Add(RectTransform parent, string name, float bleed, float inset = 0f)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
        go.transform.SetParent(parent, false);
        var r = (RectTransform)go.transform;
        r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one;
        r.offsetMin = new Vector2(inset, inset); r.offsetMax = new Vector2(-inset, -inset);
        var frost = go.AddComponent<AvFrost>();
        frost.image.raycastTarget = false;
        frost.image.enabled = false;
        frost.Bleed = bleed;
        AvSurfaceGradient.Apply(frost.image, Color.white, new Color(.55f, .55f, .55f, 1f));
        return frost;
    }

    public RectTransform Rect => rect;

    public float Bleed { set => image.color = Color.white.WithAlpha(AvBundle.OverlayAlpha(value)); }

    public void SetBackdrop(Image surface, Color tint)
    {
        backdrop = surface;
        backdropTint = tint;
        SyncBackdrop(image.enabled && AvBlurSource.Enabled && AvBlurSource.Texture != null);
    }

    private void SyncBackdrop(bool hasBlur)
    {
        if (backdrop != null) backdrop.color = hasBlur ? backdropTint.WithAlpha(1f) : backdropTint;
    }

    private void Awake() { if (!all.Contains(this)) all.Add(this); }
    private void OnDestroy() => all.Remove(this);
    private void OnEnable() => AvBlurSource.Acquire();
    private void OnDisable() { AvBlurSource.Release(); image.enabled = false; SyncBackdrop(false); }

    private void LateUpdate()
    {
        RenderTexture rt = AvBlurSource.Enabled ? AvBlurSource.Texture : null;
        if (image.texture != rt) image.texture = rt;
        if (image.enabled != (rt != null))
        {
            image.enabled = rt != null;
            SyncBackdrop(image.enabled);
        }
        if (rt == null || Screen.width < 1 || Screen.height < 1) return;
        rect.GetWorldCorners(corners);
        var uv = new Rect(corners[0].x / Screen.width, corners[0].y / Screen.height,
            (corners[2].x - corners[0].x) / Screen.width, (corners[2].y - corners[0].y) / Screen.height);
        if (uv != image.uvRect) image.uvRect = uv;
    }
}
