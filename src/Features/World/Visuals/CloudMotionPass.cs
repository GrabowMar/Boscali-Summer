using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace BoscaliSummer.Features.World.Visuals;

// Writes how the clouds moved on screen into the camera's motion vectors, where cloud is what a pixel mostly shows. Clouds have no
// depth, so DLSS, frame generation and URP's own temporal passes would otherwise follow the sky or ground behind them and smear
// the cloud in flight. Does nothing when no one asked for motion vectors. CloudReducedPass enqueues it and says each frame
// whether there is anything to write.
internal sealed class CloudMotionPass : ScriptableRenderPass
{
    private sealed class Data
    {
        internal CloudMotionPass Pass;
    }

    private static readonly BaseRenderFunc<Data, RasterGraphContext> Run = (data, context) => data.Pass.Draw(context.cmd);

    private Material material, passOwner;
    private int pass = -1, drawnFrame = -1;

    // After the clouds are on the screen and before DLSS reads the vectors (BeforeRenderingPostProcessing).
    internal CloudMotionPass() => renderPassEvent = RenderPassEvent.AfterRenderingTransparents;

    // The cloud image of this frame is drawn; known: last frame's view may be compared with this one's.
    internal void Drawn(Material composite, bool known)
    {
        material = composite;
        drawnFrame = known ? Time.frameCount : -1;
        if (ReferenceEquals(composite, passOwner)) return;
        passOwner = composite;
        pass = composite != null ? composite.FindPass("CloudMotion") : -1;
    }

    public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
    {
        UniversalResourceData resources = frameData.Get<UniversalResourceData>();
        if (!resources.motionVectorColor.IsValid() || !resources.cameraDepthTexture.IsValid()) return;
        using IRasterRenderGraphBuilder builder = renderGraph.AddRasterRenderPass("Boscali Cloud Motion", out Data data);
        data.Pass = this;
        // Not UseAllGlobalTextures: the motion texture is one of them, and a pass may not read what it draws into.
        builder.UseTexture(resources.cameraDepthTexture, AccessFlags.Read);
        builder.SetRenderAttachment(resources.motionVectorColor, 0, AccessFlags.ReadWrite);
        builder.AllowPassCulling(false);
        builder.SetRenderFunc(Run);
    }

    private void Draw(RasterCommandBuffer cmd)
    {
        if (material == null || pass < 0 || drawnFrame != Time.frameCount) return;
        cmd.DrawProcedural(Matrix4x4.identity, material, pass, MeshTopology.Triangles, 3);
    }
}
