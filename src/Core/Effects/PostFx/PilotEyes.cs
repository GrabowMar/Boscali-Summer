using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core.Effects.Fx;

namespace BoscaliSummer.Core.Effects.PostFx;

/// <summary>
/// What a badly stressed or concussed pilot sees: a field of view that narrows, greys and blurs at its rim and closes in
/// with each heartbeat; after a blow also double vision, lost focus, pain from bright light and seeing stars. The HUD is
/// drawn later and stays readable. Nothing is hooked and nothing runs while the pilot is well.
/// </summary>
internal sealed class PilotEyes : ScriptableRenderPass, ICommandBufferPass
{
    private const float Unnoticed = .02f;
    private static readonly PilotEyes Pass = new PilotEyes();
    private static bool on;
    private static Material material;
    private static Vector4 state;
    private RenderTextureDescriptor target;

    /// <summary>The last frame the eyes were drawn, for the test automation.</summary>
    internal static int DrawnFrame { get; private set; } = -1;

    internal static bool Ready
    {
        get
        {
            if (material != null) return true;
            // shortcut: the shader travels in the command pack's small bundle, move it to core-fx when that pack is next built
            Shader shader = AssetStore.Shader("BoscaliSummer.Command.relief.bundle", "Boscali/PilotEyes", 256 * 1024);
            if (shader != null) material = new Material(shader) { name = "BoscaliPilotEyes", hideFlags = HideFlags.HideAndDontSave };
            return material != null;
        }
    }

    private PilotEyes()
    {
        renderPassEvent = RenderPassEvent.AfterRenderingTransparents;
        requiresIntermediateTexture = true;
    }

    /// <param name="calm">The player asked for fewer flashes or less motion: no throb, no stars, no drifting double image.</param>
    internal static void Set(float tunnel, float daze, float beat, bool calm)
    {
        state = new Vector4(tunnel, daze, calm ? 0f : beat, calm ? 0f : 1f);
        Hook(Mathf.Max(tunnel, daze) > Unnoticed && Ready);
    }

    internal static void Rest() => Hook(false);

    private static void Hook(bool value)
    {
        if (value == on) return;
        on = value;
        if (value) RenderPipelineManager.beginCameraRendering += Pass.Enqueue;
        else RenderPipelineManager.beginCameraRendering -= Pass.Enqueue;
    }

    private void Enqueue(ScriptableRenderContext context, Camera rendering)
    {
        if (rendering == BackdropBlur.LastOnScreen() && rendering.TryGetComponent(out UniversalAdditionalCameraData data))
            data.scriptableRenderer?.EnqueuePass(this);
    }

    public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
    {
        if (material == null) return;
        target = frameData.Get<UniversalCameraData>().cameraTargetDescriptor;
        UnsafeFxPass.Record(renderGraph, frameData, "Boscali Pilot Eyes", this);
    }

    void ICommandBufferPass.Draw(CommandBuffer cmd, RTHandle color, RTHandle depth)
    {
        RenderTextureDescriptor frame = target;
        frame.depthBufferBits = 0;
        frame.msaaSamples = 1;
        frame.useMipMap = true;
        frame.autoGenerateMips = false;
        cmd.GetTemporaryRT(ShaderIds.BoscaliEyeFrame, frame, FilterMode.Trilinear);
        cmd.Blit(color, ShaderIds.BoscaliEyeFrame);
        cmd.GenerateMips(ShaderIds.BoscaliEyeFrame);
        cmd.SetGlobalVector(ShaderIds.PilotEye, state);
        cmd.Blit(ShaderIds.BoscaliEyeFrame, color, material, 0);
        cmd.SetRenderTarget(color, depth);
        cmd.ReleaseTemporaryRT(ShaderIds.BoscaliEyeFrame);
        DrawnFrame = Time.frameCount;
    }
}
