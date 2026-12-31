using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core.Effects.Fx;

namespace BoscaliSummer.Core.Effects.PostFx;

/// <summary>
/// A blur of the game's picture behind a window: halved twice (three times on 4K) and stretched back with bilinear
/// filtering, plain blits and no shader of our own. Screen-space overlay canvases draw after the cameras, so the
/// window stays sharp. Nothing is hooked and nothing runs while it is off.
/// </summary>
internal sealed class BackdropBlur : ScriptableRenderPass, ICommandBufferPass
{
    private static readonly BackdropBlur Pass = new BackdropBlur();
    private static bool on;
    private RenderTextureDescriptor target;

    /// <summary>The last frame the blur was drawn, for the test automation.</summary>
    internal static int DrawnFrame { get; private set; } = -1;

    private BackdropBlur()
    {
        renderPassEvent = RenderPassEvent.AfterRenderingTransparents;
        requiresIntermediateTexture = true;
    }

    internal static void Set(bool value)
    {
        if (value == on) return;
        on = value;
        if (value) RenderPipelineManager.beginCameraRendering += Pass.Enqueue;
        else RenderPipelineManager.beginCameraRendering -= Pass.Enqueue;
    }

    private void Enqueue(ScriptableRenderContext context, Camera rendering)
    {
        if (rendering == LastOnScreen() && rendering.TryGetComponent(out UniversalAdditionalCameraData data))
            data.scriptableRenderer?.EnqueuePass(this);
    }

    // The camera whose picture reaches the screen: the last live overlay on the main camera (the cockpit), else itself.
    internal static Camera LastOnScreen()
    {
        CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
        Camera main = cameras != null ? cameras.mainCamera : null;
        if (main == null || !main.TryGetComponent(out UniversalAdditionalCameraData data)) return main;
        List<Camera> stack = data.cameraStack;
        for (int i = (stack?.Count ?? 0) - 1; i >= 0; i--)
            if (stack[i] != null && stack[i].isActiveAndEnabled) return stack[i];
        return main;
    }

    public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
    {
        target = frameData.Get<UniversalCameraData>().cameraTargetDescriptor;
        UnsafeFxPass.Record(renderGraph, frameData, "Boscali Backdrop Blur", this);
    }

    void ICommandBufferPass.Draw(CommandBuffer cmd, RTHandle color, RTHandle depth)
    {
        RenderTextureDescriptor small = target;
        small.depthBufferBits = 0;
        small.msaaSamples = 1;
        small.width = Mathf.Max(1, target.width / 2);
        small.height = Mathf.Max(1, target.height / 2);
        cmd.GetTemporaryRT(ShaderIds.BoscaliBlurHalf, small, FilterMode.Bilinear);
        cmd.Blit(color, ShaderIds.BoscaliBlurHalf);
        small.width = Mathf.Max(1, small.width / 2);
        small.height = Mathf.Max(1, small.height / 2);
        cmd.GetTemporaryRT(ShaderIds.BoscaliBlurQuarter, small, FilterMode.Bilinear);
        cmd.Blit(ShaderIds.BoscaliBlurHalf, ShaderIds.BoscaliBlurQuarter);
        if (target.height > 1600) // once more on 4K, where it would look weaker
        {
            small.width = Mathf.Max(1, small.width / 2);
            small.height = Mathf.Max(1, small.height / 2);
            cmd.GetTemporaryRT(ShaderIds.BoscaliBlurEighth, small, FilterMode.Bilinear);
            cmd.Blit(ShaderIds.BoscaliBlurQuarter, ShaderIds.BoscaliBlurEighth);
            cmd.Blit(ShaderIds.BoscaliBlurEighth, ShaderIds.BoscaliBlurQuarter);
            cmd.ReleaseTemporaryRT(ShaderIds.BoscaliBlurEighth);
        }
        cmd.Blit(ShaderIds.BoscaliBlurQuarter, ShaderIds.BoscaliBlurHalf); // back through half: no blocks
        cmd.Blit(ShaderIds.BoscaliBlurHalf, color);
        cmd.SetRenderTarget(color, depth);
        cmd.ReleaseTemporaryRT(ShaderIds.BoscaliBlurHalf);
        cmd.ReleaseTemporaryRT(ShaderIds.BoscaliBlurQuarter);
        DrawnFrame = Time.frameCount;
    }
}
