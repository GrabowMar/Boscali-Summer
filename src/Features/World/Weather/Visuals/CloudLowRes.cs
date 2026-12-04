using System;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Fx;

namespace BoscaliSummer.Features.Weather.Visuals
{
    // The half-resolution sky: every texel marched every frame (the cloud cache makes that cheap) with the depth the composite
    // upsamples against, then blended into the reprojected sky of the frames before so the march's sample offsets average out.
    internal sealed class CloudLowRes : IDisposable
    {
        private const int MarchPass = 1, ResolvePass = 1;
        private static readonly int ColourId = Shader.PropertyToID("_CloudLowResColour");

        internal static readonly int CoverId = Shader.PropertyToID("_BoscaliCloudCover");
        internal static readonly int CoverFrameId = Shader.PropertyToID("_BoscaliCloudCoverFrame");
        internal static readonly int LayerDepthId = Shader.PropertyToID("_BoscaliCloudLayerDepth");
        private static readonly int DepthId = Shader.PropertyToID("_CloudLowResDepth");
        private static readonly int PrevDepthId = Shader.PropertyToID("_CloudPrevDepth");
        private static readonly int SizeId = Shader.PropertyToID("_CloudLowResSize");
        private static readonly int FreshId = Shader.PropertyToID("_CloudFreshColour");
        private static readonly int HistoryId = Shader.PropertyToID("_CloudHistoryTex");
        private static readonly int HistoryValidId = Shader.PropertyToID("_CloudHistoryValid");
        private static readonly int FrameId = Shader.PropertyToID("_CloudFrame");

        private readonly RenderTargetIdentifier[] targets = new RenderTargetIdentifier[2];
        private RenderTexture fresh, colour, history, depth, prevDepth;
        private int recordedFrame = -2;
        private float bluePhase;
        private int requestedWidth, requestedHeight;
        private float requestedScale;
        private bool allocationRefused;
        private long refusedPoolBytes;
        private float retryAt;
        internal long TargetBytes => (long)Width * Height * 40L;

        internal int Width { get; private set; }
        internal int Height { get; private set; }

        internal bool Ensure(int fullWidth, int fullHeight)
        {
            float quality = Mathf.Clamp(FxBus.Scales.RenderTargets, 0.25f, 1f);
            bool sameRequest = requestedWidth == fullWidth && requestedHeight == fullHeight && requestedScale == quality;
            if (colour != null && sameRequest && fresh.IsCreated() && colour.IsCreated() && history.IsCreated() && depth.IsCreated() && prevDepth.IsCreated()) return true;

            if (allocationRefused && sameRequest && refusedPoolBytes == FxRtPool.UsedBytes && Time.unscaledTime < retryAt)
                return false;
            Release();
            requestedWidth = fullWidth; requestedHeight = fullHeight; requestedScale = quality;
            float scale = Math.Min(1f, Math.Min(1920f / Math.Max(1, fullWidth), 1080f / Math.Max(1, fullHeight))) * quality;
            for (int attempt = 0; attempt < 3; attempt++, scale *= 0.7f)
            {
                int w = Math.Max(2, (int)Math.Ceiling(fullWidth * scale / 2f));
                int h = Math.Max(2, (int)Math.Ceiling(fullHeight * scale / 2f));
                Width = w; Height = h;
                fresh = Target(w, h, RenderTextureFormat.ARGBHalf, FilterMode.Bilinear, "Boscali Clouds Fresh");
                colour = Target(w, h, RenderTextureFormat.ARGBHalf, FilterMode.Bilinear, "Boscali Clouds");
                history = Target(w, h, RenderTextureFormat.ARGBHalf, FilterMode.Bilinear, "Boscali Clouds History");
                depth = Target(w, h, RenderTextureFormat.RGFloat, FilterMode.Point, "Boscali Clouds Depth");
                prevDepth = Target(w, h, RenderTextureFormat.RGFloat, FilterMode.Point, "Boscali Clouds Prev Depth");
                if (Acquire(fresh) && Acquire(colour) && Acquire(history) && Acquire(depth) && Acquire(prevDepth)) { allocationRefused = false; return true; }
                Release();
            }
            allocationRefused = true; refusedPoolBytes = FxRtPool.UsedBytes;
            retryAt = Time.unscaledTime + 0.5f;
            return false;
        }

        internal void Record(CommandBuffer cmd, Material march, Material composite, bool temporal)
        {
            cmd.SetGlobalFloat(CoverFrameId, 1f);
            var half = new Vector4(Width, Height, 1f / Width, 1f / Height);
            march.SetVector(SizeId, half);
            composite.SetVector(SizeId, half);
            composite.SetTexture(FreshId, fresh);
            composite.SetTexture(HistoryId, history);
            composite.SetTexture(PrevDepthId, prevDepth);
            composite.SetTexture(ColourId, colour);
            composite.SetTexture(DepthId, depth);
            // History is last frame's sky: a frame without the pass (a cut to another camera and back) breaks it.
            composite.SetFloat(HistoryValidId, temporal && recordedFrame == Time.frameCount - 1 ? 1f : 0f);
            recordedFrame = Time.frameCount;
            // Without the history the sample offsets stay put: a still grain instead of a boiling one.
            bluePhase = temporal ? (bluePhase + 0.61803398875f) % 1f : 0f;
            cmd.SetGlobalFloat(FrameId, bluePhase);
            cmd.SetGlobalTexture(CoverId, colour);
            cmd.SetGlobalTexture(LayerDepthId, depth);
            targets[0] = fresh;
            targets[1] = depth;
            cmd.SetRenderTarget(targets, targets[0]);
            cmd.SetViewport(new Rect(0f, 0f, Width, Height));
            cmd.DrawProcedural(Matrix4x4.identity, march, MarchPass, MeshTopology.Triangles, 3);
            cmd.SetRenderTarget(colour);
            cmd.DrawProcedural(Matrix4x4.identity, composite, ResolvePass, MeshTopology.Triangles, 3);
            // Ping-pong: every bind above already points at the texture just written, so swapping the fields makes it next
            // frame's history and previous depth with no copy.
            (colour, history) = (history, colour);
            (depth, prevDepth) = (prevDepth, depth);
        }

        private static bool Acquire(RenderTexture target) => target.Create() && FxRtPool.Own(target);

        private static RenderTexture Target(int w, int h, RenderTextureFormat format, FilterMode filter, string name) =>
            new RenderTexture(w, h, 0, format, RenderTextureReadWrite.Linear)
            { name = name, filterMode = filter, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };

        private void Release()
        {
            Free(ref fresh); Free(ref colour); Free(ref history); Free(ref depth); Free(ref prevDepth);
            Width = Height = 0;
            recordedFrame = -2;
            bluePhase = 0f;
        }

        private static void Free(ref RenderTexture texture)
        {
            if (texture == null) return;
            FxRtPool.Disown(texture);
            texture.Release();
            UnityEngine.Object.Destroy(texture);
            texture = null;
        }

        public void Dispose() { Release(); allocationRefused = false; retryAt = 0f; }
    }
}
