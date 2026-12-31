using System;
using System.Collections.Generic;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace BoscaliSummer.Core.Effects.Fx;

// Pools AsyncGPUReadback callbacks while keeping each request's generation immutable until Unity invokes it on the main
// thread, avoiding per-probe closure allocations without wraparound or stale-generation races.
internal sealed class AsyncReadbackTickets
{
    private sealed class Ticket
    {
        internal readonly AsyncReadbackTickets Owner;
        internal readonly Action<AsyncGPUReadbackRequest> Callback;
        internal int Generation;

        internal Ticket(AsyncReadbackTickets owner)
        {
            Owner = owner;
            Callback = Invoke;
        }

        private void Invoke(AsyncGPUReadbackRequest request)
        {
            int gen = Generation;
            Owner.Return(this);
            Owner.handler(request, gen);
        }
    }

    private const int MaxPooled = 8;
    private readonly Action<AsyncGPUReadbackRequest, int> handler;
    private readonly Stack<Ticket> free = new Stack<Ticket>(4);

    internal AsyncReadbackTickets(Action<AsyncGPUReadbackRequest, int> handler) => this.handler = handler;

    internal Action<AsyncGPUReadbackRequest> Rent(int generation)
    {
        Ticket ticket = free.Count > 0 ? free.Pop() : new Ticket(this);
        ticket.Generation = generation;
        return ticket.Callback;
    }

    private void Return(Ticket ticket)
    {
        if (free.Count < MaxPooled) free.Push(ticket);
    }
}

// A pass that draws with a plain command buffer against the camera's colour and depth.
internal interface ICommandBufferPass
{
    void Draw(CommandBuffer cmd, RTHandle color, RTHandle depth);
}

// Records a command-buffer pass into URP's render graph as an unsafe pass: the one kind that allows the temporary targets,
// blits, SetRenderTarget calls and async readbacks these passes use. Unlike the old Execute path nothing is bound for it,
// so a pass that draws to the camera sets the targets itself. A pass that reads the camera colour sets
// requiresIntermediateTexture, so that colour is never the swap chain. Every global texture stays alive for it (the cloud
// shaders read _CameraDepthTexture).
internal static class UnsafeFxPass
{
    private sealed class Data
    {
        internal ICommandBufferPass Pass;
        internal TextureHandle Color, Depth;
    }

    private static readonly BaseRenderFunc<Data, UnsafeGraphContext> Run = (data, context) =>
        data.Pass.Draw(CommandBufferHelpers.GetNativeCommandBuffer(context.cmd), data.Color, data.Depth);

    internal static void Record(RenderGraph graph, ContextContainer frame, string name, ICommandBufferPass pass)
    {
        UniversalResourceData resources = frame.Get<UniversalResourceData>();
        if (!resources.activeColorTexture.IsValid() || !resources.activeDepthTexture.IsValid()) return;
        using IUnsafeRenderGraphBuilder builder = graph.AddUnsafePass(name, out Data data);
        data.Pass = pass;
        data.Color = resources.activeColorTexture;
        data.Depth = resources.activeDepthTexture;
        builder.UseTexture(data.Color, AccessFlags.ReadWrite);
        builder.UseTexture(data.Depth, AccessFlags.ReadWrite);
        builder.UseAllGlobalTextures(true);
        builder.AllowGlobalStateModification(true);
        builder.AllowPassCulling(false);
        builder.SetRenderFunc(Run);
    }
}
