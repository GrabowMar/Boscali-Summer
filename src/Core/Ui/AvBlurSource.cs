using System.Collections.Generic;
using UnityEngine;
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
    private static Camera[] camBuf = new Camera[8];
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

    internal static void Teardown()
    {
        Unhook();
        users = 0;
        failed = false;
        nextGrab = 0f;
        if (blur != null) { Object.Destroy(blur); blur = null; }
    }

    private static void Hook()
    {
        if (hooked || failed || !Enabled) return;
        Shader s = AvBundle.Shader("NOA/UI/Blur");
        if (s == null) { failed = true; return; }
        if (blur == null) blur = new Material(s) { name = "NOA UI Blur", hideFlags = HideFlags.HideAndDontSave };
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
        if (Time.unscaledTime < nextGrab) return;
        if (cam != LastScreenCamera()) return;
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
        int total = Camera.allCamerasCount;
        if (total <= 0) return null;
        if (camBuf.Length < total) camBuf = new Camera[Mathf.NextPowerOfTwo(total)];
        int got = Camera.GetAllCameras(camBuf);
        Camera best = null;
        for (int i = 0; i < got; i++)
        {
            Camera cam = camBuf[i];
            if (cam != null && cam.enabled && cam.cameraType == CameraType.Game && cam.targetTexture == null &&
                (best == null || cam.depth > best.depth))
                best = cam;
        }
        return best;
    }
}

[RequireComponent(typeof(RawImage))]
public sealed class AvFrost : MonoBehaviour
{
    private RawImage img;
    private RawImage image => img != null ? img : img = GetComponent<RawImage>();
    private RectTransform rect => (RectTransform)transform;
    private readonly Vector3[] corners = new Vector3[4];
    private Image backdrop;
    private Color backdropTint;
    private Canvas hostCanvas;
    private float bleed;
    private bool leaseHeld;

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
    internal bool ActiveBlur => image != null && image.enabled && AvBlurSource.Enabled && AvBlurSource.Texture != null;

    public float Bleed
    {
        get => bleed;
        set
        {
            bleed = value;
            Color c = Color.white.WithAlpha(AvBundle.OverlayAlpha(value));
            if (image.color != c) image.color = c;
            bool want = bleed > 0.001f;
            if (enabled != want) enabled = want;
            SyncLease();
        }
    }

    public void SetBackdrop(Image surface, Color tint)
    {
        backdrop = surface;
        backdropTint = tint;
        SyncBackdrop(ActiveBlur);
    }

    private void SyncBackdrop(bool hasBlur)
    {
        if (backdrop == null) return;
        Color target = hasBlur ? backdropTint.WithAlpha(1f) : backdropTint;
        if (backdrop.color != target) backdrop.color = target;
    }

    private bool HostCanvasActive()
    {
        if (hostCanvas == null) hostCanvas = GetComponentInParent<Canvas>();
        return hostCanvas == null || hostCanvas.isActiveAndEnabled;
    }

    private void SyncLease()
    {
        bool want = isActiveAndEnabled && bleed > 0.001f && HostCanvasActive();
        if (want == leaseHeld) return;
        if (want) { leaseHeld = true; AvBlurSource.Acquire(); }
        else
        {
            leaseHeld = false;
            AvBlurSource.Release();
            if (image.enabled) { image.enabled = false; SyncBackdrop(false); }
        }
    }

    private void OnTransformParentChanged() => hostCanvas = null;
    private void OnEnable() => SyncLease();
    private void OnDisable()
    {
        if (leaseHeld) { leaseHeld = false; AvBlurSource.Release(); }
        if (image.enabled) image.enabled = false;
        SyncBackdrop(false);
    }

    private void LateUpdate()
    {
        if (bleed <= 0.001f || !HostCanvasActive())
        {
            SyncLease();
            if (bleed <= 0.001f) enabled = false;
            return;
        }
        SyncLease();
        RenderTexture rt = AvBlurSource.Enabled ? AvBlurSource.Texture : null;
        if (image.texture != rt) image.texture = rt;
        bool show = rt != null;
        if (image.enabled != show)
        {
            image.enabled = show;
            SyncBackdrop(show);
        }
        if (!show || Screen.width < 1 || Screen.height < 1) return;
        rect.GetWorldCorners(corners);
        var uv = new Rect(corners[0].x / Screen.width, corners[0].y / Screen.height,
            (corners[2].x - corners[0].x) / Screen.width, (corners[2].y - corners[0].y) / Screen.height);
        if (uv != image.uvRect) image.uvRect = uv;
    }
}
