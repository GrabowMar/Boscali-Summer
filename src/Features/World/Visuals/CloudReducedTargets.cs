using System;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Visuals;

// What one frame of the reduced-resolution march needs the resolve to blend: the camera's own movement and whether last
// frame's image may be reused at all. The numbers a shader would otherwise have to guess.
internal struct CloudResolveInputs
{
    public bool HistoryUsable, Temporal;
    public int HistoryFrames;
    public Matrix4x4 PreviousViewProjection;
    public Vector3 CameraDelta;
    public float JitterPhase;
    public Vector2 MarchShift;
    public Vector2 ScreenShift; // how far a temporal upscaler moved the screen this frame (CloudJitter.ScreenShift); the image stays put
    public bool Still; // nothing the picture depends on changed: keep it (CloudStillGate)
}

// The reduced-resolution cloud image: the march (colour, and beside it the scene depth it stopped at and where the cloud
// starts, both log-encoded into a half-precision pair), the resolved image the composite and the sun read with the same pair at
// its own size, and with the temporal blend last frame's image and pair. All of it is owned by the render-target pool's sky
// budget, so an allocation can still be refused: Ensure then retries a little smaller and, if the pool stays full, backs off
// instead of trying every frame.
internal sealed class CloudReducedTargets : IDisposable
{
    internal static readonly int CoverId = Shader.PropertyToID("_BoscaliCloudCover");
    internal static readonly int CoverFrameId = Shader.PropertyToID("_BoscaliCloudCoverFrame");
    internal static readonly int LayerDepthId = Shader.PropertyToID("_BoscaliCloudLayerDepth");
    internal static readonly int JitterId = Shader.PropertyToID("_CloudFrame");
    private static readonly int SizeId = Shader.PropertyToID("_CloudReducedSize");
    private static readonly int MarchSizeId = Shader.PropertyToID("_CloudMarchSize");
    private static readonly int MarchShiftId = Shader.PropertyToID("_CloudMarchShift");
    private static readonly int FreshId = Shader.PropertyToID("_CloudFreshTex");
    private static readonly int FreshInfoId = Shader.PropertyToID("_CloudFreshInfo");
    private static readonly int HistoryId = Shader.PropertyToID("_CloudHistoryTex");
    private static readonly int HistoryInfoId = Shader.PropertyToID("_CloudHistoryInfo");
    private static readonly int ScreenShiftId = Shader.PropertyToID("_CloudScreenShift");
    private static readonly int ResolveId = Shader.PropertyToID("_CloudResolve");
    private static readonly int PreviousViewProjectionId = Shader.PropertyToID("_CloudPrevViewProj");
    private static readonly int CameraDeltaId = Shader.PropertyToID("_CloudCamDelta");
    private static readonly int StillId = Shader.PropertyToID("_CloudStill");

    // Blend tuning, handed to the resolve as one vector: still-camera weight of the new frame, moving-camera weight, and how
    // many standard deviations of the new frame's neighbourhood the history may stray before it is clipped back.
    internal static Vector3 Blend = new Vector3(0.08f, 0.5f, 1.25f);

    private const float RetrySeconds = 0.5f;

    private readonly RenderTargetIdentifier[] pair = new RenderTargetIdentifier[2];
    private RenderTexture fresh, freshInfo, resolved, resolvedInfo, history, historyInfo;
    private int requestedWidth, requestedHeight, marchWidth, marchHeight;
    private bool requestedTemporal, refused, needsClear;
    private long refusedPoolBytes;
    private float retryAt;

    // The resolved image's size; the march's is CloudReducedPlan.Plan.
    internal int Width { get; private set; }
    internal int Height { get; private set; }
    internal long TargetBytes { get; private set; }

    // Counts every (re)allocation: a new set of targets holds nothing worth blending.
    internal int Generation { get; private set; }

    internal static bool Supported =>
        SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf) &&
        SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RGHalf);

    // The targets are there, whole, and suit this request: the size the plan gives, so a screen that plans the same size needs no new ones.
    internal bool Fits(int fullWidth, int fullHeight, bool temporal)
    {
        CloudReducedSize plan = CloudReducedPlan.Plan(fullWidth, fullHeight, Quality(), temporal);
        return requestedWidth == plan.Width && requestedHeight == plan.Height && requestedTemporal == temporal && Alive();
    }

    internal bool Usable => Alive();

    internal bool Ensure(int fullWidth, int fullHeight, bool temporal)
    {
        float quality = Quality();
        CloudReducedSize wanted = CloudReducedPlan.Plan(fullWidth, fullHeight, quality, temporal);
        if (Fits(fullWidth, fullHeight, temporal)) return true;
        bool same = requestedWidth == wanted.Width && requestedHeight == wanted.Height && requestedTemporal == temporal;
        if (refused && same && refusedPoolBytes == FxRtPool.SkyBytes && Time.unscaledTime < retryAt) return false;

        Release();
        if (!Supported) { MarkRefused(); return false; }
        requestedWidth = wanted.Width; requestedHeight = wanted.Height; requestedTemporal = temporal;
        for (int attempt = 0; attempt < CloudReducedPlan.MaxAttempts; attempt++)
        {
            CloudReducedSize rays = CloudReducedPlan.Plan(fullWidth, fullHeight, quality, temporal, attempt);
            CloudReducedSize image = CloudReducedPlan.Image(rays, temporal);
            marchWidth = rays.Width; marchHeight = rays.Height;
            Width = image.Width; Height = image.Height;
            bool ok = AcquirePair(rays, "Boscali Clouds Fresh", out fresh, out freshInfo) && AcquirePair(image, "Boscali Clouds", out resolved, out resolvedInfo) &&
                (!temporal || AcquirePair(image, "Boscali Clouds History", out history, out historyInfo));
            if (ok)
            {
                TargetBytes = CloudReducedPlan.Bytes(rays, temporal);
                refused = false;
                needsClear = true;
                Generation++;
                return true;
            }
            Release();
        }
        MarkRefused();
        return false;
    }

    internal void Record(CommandBuffer cmd, Material march, int marchPass, Material composite, int resolvePass,
        in CloudResolveInputs inputs)
    {
        var rays = new Vector4(marchWidth, marchHeight, 1f / marchWidth, 1f / marchHeight);
        march.SetVector(SizeId, rays);
        composite.SetVector(MarchSizeId, rays);
        composite.SetVector(SizeId, new Vector4(Width, Height, 1f / Width, 1f / Height));
        composite.SetTexture(FreshId, fresh);
        composite.SetTexture(FreshInfoId, freshInfo);
        composite.SetTexture(HistoryId, history != null ? history : fresh);
        composite.SetTexture(HistoryInfoId, historyInfo != null ? historyInfo : freshInfo);
        march.SetTexture(HistoryInfoId, historyInfo != null ? historyInfo : freshInfo);
        bool blend = inputs.Temporal && inputs.HistoryUsable && history != null;
        float looks = inputs.HistoryFrames / (float)CloudJitter.Cycle;
        composite.SetVector(ResolveId, new Vector4(blend ? 1f : 0f, CloudBlend.NewFrameWeight(Blend.x, looks), CloudBlend.NewFrameWeight(Blend.y, looks), Blend.z));
        composite.SetVector(CameraDeltaId, inputs.CameraDelta);
        cmd.SetGlobalMatrix(PreviousViewProjectionId, inputs.PreviousViewProjection);

        if (needsClear)
        {
            ClearTarget(cmd, history); ClearTarget(cmd, historyInfo);
            ClearTarget(cmd, resolved); ClearTarget(cmd, resolvedInfo); ClearTarget(cmd, freshInfo);
            needsClear = false;
        }
        cmd.SetGlobalFloat(StillId, inputs.Still ? 1f : 0f);
        cmd.SetGlobalFloat(JitterId, inputs.JitterPhase);
        cmd.SetGlobalVector(MarchShiftId, inputs.MarchShift);
        cmd.SetGlobalVector(ScreenShiftId, inputs.ScreenShift);
        cmd.SetGlobalTexture(CoverId, resolved);
        cmd.SetGlobalTexture(LayerDepthId, resolvedInfo);
        cmd.SetGlobalFloat(CoverFrameId, 1f);

        Draw(cmd, fresh, freshInfo, march, marchPass);
        Draw(cmd, resolved, resolvedInfo, composite, resolvePass);

        if (history != null)
        {
            (resolved, history) = (history, resolved);
            (resolvedInfo, historyInfo) = (historyInfo, resolvedInfo);
        }
    }

    private void Draw(CommandBuffer cmd, RenderTexture colour, RenderTexture info, Material material, int pass)
    {
        pair[0] = colour;
        pair[1] = info;
        cmd.SetRenderTarget(pair, pair[0]);
        cmd.SetViewport(new Rect(0f, 0f, colour.width, colour.height));
        cmd.DrawProcedural(Matrix4x4.identity, material, pass, MeshTopology.Triangles, 3);
    }

    private static float Quality() =>
        Mathf.Clamp(FxBus.Scales.RenderTargets, CloudReducedPlan.MinQuality, CloudReducedPlan.MaxQuality);

    private bool Alive() =>
        fresh != null && fresh.IsCreated() && freshInfo.IsCreated() && resolved.IsCreated() && resolvedInfo.IsCreated() &&
        (history == null || (history.IsCreated() && historyInfo.IsCreated()));

    private void MarkRefused()
    {
        refused = true;
        refusedPoolBytes = FxRtPool.SkyBytes;
        retryAt = Time.unscaledTime + RetrySeconds;
    }

    private static bool Acquire(RenderTexture target) => target.Create() && FxRtPool.Own(target, true);

    private static bool AcquirePair(CloudReducedSize size, string name, out RenderTexture colour, out RenderTexture info)
    {
        colour = Target(size.Width, size.Height, RenderTextureFormat.ARGBHalf, FilterMode.Bilinear, name);
        info = Target(size.Width, size.Height, RenderTextureFormat.RGHalf, FilterMode.Point, name + " Info");
        return Acquire(colour) && Acquire(info);
    }

    private static void ClearTarget(CommandBuffer cmd, RenderTexture target)
    {
        if (target == null) return;
        cmd.SetRenderTarget(target);
        cmd.ClearRenderTarget(false, true, Color.clear);
    }

    private static RenderTexture Target(int w, int h, RenderTextureFormat format, FilterMode filter, string name) =>
        new RenderTexture(w, h, 0, format, RenderTextureReadWrite.Linear)
        { name = name, filterMode = filter, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };

    private void Release()
    {
        Free(ref fresh); Free(ref freshInfo); Free(ref resolved); Free(ref resolvedInfo); Free(ref history); Free(ref historyInfo);
        Width = Height = marchWidth = marchHeight = 0;
        TargetBytes = 0;
        needsClear = false;
    }

    private static void Free(ref RenderTexture texture)
    {
        if (texture == null) return;
        FxRtPool.Disown(texture);
        texture.Release();
        UnityEngine.Object.Destroy(texture);
        texture = null;
    }

    public void Dispose()
    {
        Release();
        refused = false;
        retryAt = 0f;
        requestedWidth = requestedHeight = 0;
    }
}
