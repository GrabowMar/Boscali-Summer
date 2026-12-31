// Optional HDR-safe AMD FidelityFX RCAS sharpening pass for non-RTX / RenderScaleCap + STP/FSR1 users.
// Reuses Boscali/DlssPrepareInputs pass 2 ("RcasSharpen") already packed in dlss.bundle via AssetStore.Shader
// without calling DlssNativeLoader.BeginPreload() (zero native DLL load, zero VRAM spike).
//
// STP + dual-camera cockpit overlay audit (Unity 6000.3.28f1 / URP 17):
// - Cockpit view (cameraStack.Count > 0): stock URP's UniversalCameraData.IsTemporalAAEnabled() disables
//   temporal AA/jitter when renderType == Overlay or cameraStack.Count > 0, so STP temporal accumulation
//   does not execute on cockpitCamRender (Overlay) or mainCamera (Base) without DlssIsTemporalAAEnabledPatch.
//   This pass strictly guards cameraData.renderType == CameraRenderType.Base so cockpit MFDs, gauges, and HUD
//   are never sharpened/haloed.
// - RenderScaleCap caveat when !DlssService.IsSrActive: DlssInitializeAdditionalCameraDataPatch is inactive,
//   so stock URP inherits the Base camera's reduced renderScale onto cockpitCamRender (Overlay). Pinning the
//   cockpit overlay camera to renderScale = 1f under non-DLSS RenderScaleCap requires a separate camera patch;
//   this pass intentionally does not mutate renderScale or Overlay cameras.
// - External view (cameraStack.Count == 0, resolveFinalTarget == true): URP's RenderSTP / RenderFSR runs
//   after BeforeRenderingPostProcessing and applies its own upscaling sharpening, so keep sharpness modest
//   (e.g. 0.15f-0.25f) to avoid over-sharpening when STP or FSR is active.

using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace BoscaliSummer.Core.Effects.Dlss;

internal sealed class NonRtxUpscalerPass : ScriptableRenderPass, IDisposable
{
    internal const string ShaderName = "Boscali/DlssPrepareInputs";
    internal const int RcasPassIndex = 2;
    internal const float MinSharpness = 0.01f;

    private const float SubNativeScaleEpsilon = 0.999f;
    private const int MinCameraWidth = 320;
    private const int MinCameraHeight = 180;
    private const string PassName = "Boscali Non-RTX RCAS";
    private const string OutputTextureName = "_BoscaliNonRtxRcasOut";

    private sealed class RcasPassData
    {
        internal TextureHandle Source;
        internal TextureHandle Dest;
        internal Material Material;
        internal MaterialPropertyBlock Mpb;
        internal float Sharpness;
    }

    private readonly MaterialPropertyBlock mpb = new MaterialPropertyBlock();
    private Material rcasMaterial;
    private bool shaderAttempted;
    private bool warnedInvalidPass;
    private bool cameraHooked;
    private float sharpness;
    private bool requireSubNativeScale = true;

    internal NonRtxUpscalerPass()
    {
        renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing;
        requiresIntermediateTexture = true;
    }

    internal float Sharpness => sharpness;
    internal bool RequireSubNativeScale => requireSubNativeScale;
    internal bool IsReady => rcasMaterial != null && rcasMaterial.passCount > RcasPassIndex;
    internal bool IsHooked => cameraHooked;

    /// <summary>
    /// Enables or disables the non-RTX RCAS pass. Never triggers <see cref="DlssNativeLoader"/>; the shader bundle
    /// is loaded lazily only when a supported primary Base camera is actually rendering below native scale (or
    /// unconditionally when <paramref name="onlyWhenUpscaling"/> is <c>false</c>).
    /// </summary>
    internal void SetActive(bool enabled, float rcasSharpness, bool onlyWhenUpscaling = true)
    {
        sharpness = Mathf.Clamp01(rcasSharpness);
        requireSubNativeScale = onlyWhenUpscaling;

        bool wantHook = enabled &&
                        sharpness > MinSharpness &&
                        !DlssService.IsSrActive &&
                        IsSupportedGraphicsApi();

        SetCameraHook(wantHook);
    }

    public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
    {
        if (DlssService.IsSrActive || sharpness <= MinSharpness || !IsSupportedGraphicsApi())
            return;
        if (rcasMaterial == null || rcasMaterial.passCount <= RcasPassIndex)
            return;

        UniversalCameraData cameraData = frameData.Get<UniversalCameraData>();
        if (cameraData == null || cameraData.camera == null)
            return;

        // Guard dual-camera cockpit stack: sharpen only the primary Game Base camera, never Overlay cameras.
        if (cameraData.renderType != CameraRenderType.Base)
            return;
        if (cameraData.cameraType != CameraType.Game ||
            cameraData.targetTexture != null ||
            cameraData.xrRendering ||
            !cameraData.isDefaultViewport)
            return;
        if (cameraData.camera.pixelWidth < MinCameraWidth || cameraData.camera.pixelHeight < MinCameraHeight)
            return;
        if (requireSubNativeScale && cameraData.renderScale >= SubNativeScaleEpsilon)
            return;

        Camera primary = DlssService.ResolvePrimaryWorldCamera();
        if (primary == null || !ReferenceEquals(cameraData.camera, primary))
            return;

        UniversalResourceData resources = frameData.Get<UniversalResourceData>();
        if (resources == null || resources.isActiveTargetBackBuffer || !resources.activeColorTexture.IsValid())
            return;

        TextureHandle source = resources.activeColorTexture;
        TextureDesc srcDesc = source.GetDescriptor(renderGraph);
        if (srcDesc.width <= 0 || srcDesc.height <= 0 ||
            srcDesc.msaaSamples != MSAASamples.None || srcDesc.bindTextureMS)
            return;

        TextureDesc outDesc = srcDesc;
        outDesc.useMipMap = false;
        outDesc.autoGenerateMips = false;
        outDesc.clearBuffer = false;
        outDesc.discardBuffer = false;
        outDesc.filterMode = FilterMode.Bilinear;
        outDesc.name = OutputTextureName;
        TextureHandle dest = renderGraph.CreateTexture(in outDesc);

        using IRasterRenderGraphBuilder builder = renderGraph.AddRasterRenderPass<RcasPassData>(PassName, out RcasPassData data);
        data.Source = source;
        data.Dest = dest;
        data.Material = rcasMaterial;
        data.Mpb = mpb;
        data.Sharpness = sharpness;
        builder.UseTexture(source, AccessFlags.Read);
        builder.SetRenderAttachment(dest, 0, AccessFlags.WriteAll);
        builder.AllowPassCulling(false);
        builder.SetRenderFunc(static (RcasPassData d, RasterGraphContext ctx) =>
        {
            d.Mpb.Clear();
            d.Mpb.SetTexture(ShaderIds.DlssCopySource, d.Source);
            d.Mpb.SetVector(ShaderIds.DlssCopyScaleBias, GetScaleBias(in ctx, in d.Source, in d.Dest));
            d.Mpb.SetFloat(ShaderIds.DlssSharpness, d.Sharpness);
            ctx.cmd.DrawProcedural(Matrix4x4.identity, d.Material, RcasPassIndex, MeshTopology.Triangles, 3, 1, d.Mpb);
        });

        resources.cameraColor = dest;
    }

    internal void Release()
    {
        SetCameraHook(false);
        if (rcasMaterial != null)
        {
            CoreUtils.Destroy(rcasMaterial);
            rcasMaterial = null;
        }
        shaderAttempted = false;
        warnedInvalidPass = false;
        sharpness = 0f;
    }

    public void Dispose() => Release();

    private void OnBeginCamera(ScriptableRenderContext context, Camera rendering)
    {
        if (rendering == null ||
            rendering.cameraType != CameraType.Game ||
            rendering.targetTexture != null)
            return;
        if (DlssService.IsSrActive || sharpness <= MinSharpness)
            return;
        if (rendering.pixelWidth < MinCameraWidth || rendering.pixelHeight < MinCameraHeight)
            return;

        Camera main = DlssService.ResolvePrimaryWorldCamera();
        if (main == null || !ReferenceEquals(rendering, main))
            return;

        UniversalAdditionalCameraData data = rendering.GetUniversalAdditionalCameraData();
        if (data == null || data.renderType != CameraRenderType.Base || data.scriptableRenderer == null)
            return;

        if (requireSubNativeScale)
        {
            var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (urp == null || urp.renderScale >= SubNativeScaleEpsilon)
                return;
        }

        if (!TryEnsureMaterial())
            return;

        data.scriptableRenderer.EnqueuePass(this);
    }

    private bool TryEnsureMaterial()
    {
        if (rcasMaterial != null)
            return rcasMaterial.passCount > RcasPassIndex;
        if (shaderAttempted)
            return false;

        shaderAttempted = true;
        if (!IsSupportedGraphicsApi())
            return false;

        // Strictly reuse the shader bundle via AssetStore; never invoke DlssNativeLoader.BeginPreload().
        Shader shader = AssetStore.Shader(DlssService.BundleName, ShaderName);
        if (shader == null)
        {
            Plugin.Logger?.LogWarning("[NonRtxRcas] Missing " + ShaderName + " shader in " + DlssService.BundleName + ".");
            return false;
        }

        Material created = CoreUtils.CreateEngineMaterial(shader);
        if (created == null || created.passCount <= RcasPassIndex)
        {
            if (created != null) CoreUtils.Destroy(created);
            if (!warnedInvalidPass)
            {
                warnedInvalidPass = true;
                Plugin.Logger?.LogWarning("[NonRtxRcas] Shader " + ShaderName + " lacks RCAS pass index " + RcasPassIndex + ".");
            }
            return false;
        }

        rcasMaterial = created;
        return true;
    }

    private void SetCameraHook(bool enable)
    {
        if (enable == cameraHooked) return;
        cameraHooked = enable;
        if (enable) RenderPipelineManager.beginCameraRendering += OnBeginCamera;
        else RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
    }

    // DlssPrepareInputs VertFullscreen produces TopLeft UVs on D3D11/D3D12 (clip Y=+1 is texel row 0).
    // Flip V whenever source and destination RenderGraph textures report different UV origins.
    private static Vector4 GetScaleBias(in RasterGraphContext context, in TextureHandle source, in TextureHandle dest)
    {
        bool flipY = context.GetTextureUVOrigin(in source) != context.GetTextureUVOrigin(in dest);
        return flipY ? new Vector4(1f, -1f, 0f, 1f) : new Vector4(1f, 1f, 0f, 0f);
    }

    private static bool IsSupportedGraphicsApi()
    {
        GraphicsDeviceType api = SystemInfo.graphicsDeviceType;
        return api == GraphicsDeviceType.Direct3D11 || api == GraphicsDeviceType.Direct3D12;
    }
}
