using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Features.Effects.Runtime
{
    internal sealed class CinematicStreakPass : ScriptableRenderPass, IDisposable
    {
        private static readonly int Frame = Shader.PropertyToID("_BoscaliStreakFrame");
        private static readonly int Extract = Shader.PropertyToID("_BoscaliStreakExtract");
        private static readonly int Blur = Shader.PropertyToID("_BoscaliStreakBlur");
        private static readonly int StreakTexture = Shader.PropertyToID("_BoscaliStreakTex");
        private static readonly int Parameters = Shader.PropertyToID("_StreakParams");
        private Camera camera;
        private Material material;
        private float strength, exposure;
        private bool hooked, optimize;

        internal int ExecutedFrame { get; private set; } = -1;
        internal bool OptimizedLastFrame { get; private set; }

        internal CinematicStreakPass() { renderPassEvent = RenderPassEvent.AfterRenderingTransparents; }

        internal void Bind(Camera target, Material streakMaterial, float amount, float postExposure, bool optimize = false)
        {
            if (target == null || streakMaterial == null || !(amount > 0f))
            {
                Dispose();
                return;
            }
            if (camera != target) { ExecutedFrame = -1; OptimizedLastFrame = false; }
            camera = target;
            material = streakMaterial;
            this.optimize = optimize;
            strength = Mathf.Clamp01(amount);
            exposure = float.IsNaN(postExposure) || float.IsInfinity(postExposure) ? 0f : Mathf.Clamp(postExposure, -16f, 16f);
            if (hooked) return;
            RenderPipelineManager.beginCameraRendering += OnBeginCamera;
            hooked = true;
        }

        private void OnBeginCamera(ScriptableRenderContext context, Camera rendering)
        {
            if (rendering == null || rendering != camera || material == null || strength <= 0f) return;
            if (GameAccess.TryGetNightVisionState(out bool selected, out bool active) && (selected || active)) return;
            UniversalAdditionalCameraData data = rendering.GetUniversalAdditionalCameraData();

            if (data == null || data.renderType != CameraRenderType.Base || !rendering.allowHDR ||
                data.scriptableRenderer == null) return;
            data.scriptableRenderer.EnqueuePass(this);
        }

        public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData)
        {
            OptimizedLastFrame = false;
            if (material == null || renderingData.cameraData.camera != camera || strength <= 0f ||
                !renderingData.cameraData.isHdrEnabled) return;
            RenderTextureDescriptor frame = renderingData.cameraData.cameraTargetDescriptor;
            frame.depthBufferBits = 0;
            frame.msaaSamples = 1;
            frame.bindMS = false;
            frame.useMipMap = false;
            frame.autoGenerateMips = false;
            RenderTextureDescriptor low = frame;
            low.width = Mathf.Max(1, (frame.width + 3) / 4);
            low.height = Mathf.Max(1, (frame.height + 3) / 4);

            float threshold = 4f * Mathf.Pow(2f, -exposure);
            material.SetVector(Parameters, new Vector4(threshold, threshold * 8f, strength, 1.5f));
            CommandBuffer cmd = CommandBufferPool.Get("Boscali Cinematic Light Streaks");
            try
            {
                ScriptableRenderer renderer = renderingData.cameraData.renderer;
                RenderTexture source = renderer.cameraColorTargetHandle.rt;

                bool direct = optimize && material.passCount >= 4 && source != null &&
                    source.IsCreated() && !source.bindTextureMS && !source.useDynamicScale && !source.useMipMap &&
                    source.memorylessMode == RenderTextureMemoryless.None &&
                    source.filterMode == FilterMode.Bilinear && source.wrapModeU == TextureWrapMode.Clamp &&
                    source.wrapModeV == TextureWrapMode.Clamp &&
                    source.graphicsFormat == frame.graphicsFormat &&
                    source.dimension == TextureDimension.Tex2D && source.volumeDepth == 1 &&
                    (frame.width & 3) == 0 && (frame.height & 3) == 0 &&
                    source.width == frame.width && source.height == frame.height &&
                    !camera.stereoEnabled && camera.rect == new Rect(0f, 0f, 1f, 1f);
                if (!direct) cmd.GetTemporaryRT(Frame, frame, FilterMode.Bilinear);
                cmd.GetTemporaryRT(Extract, low, FilterMode.Bilinear);
                cmd.GetTemporaryRT(Blur, low, FilterMode.Bilinear);
                if (direct)
                {
                    if (source.antiAliasing > 1) cmd.ResolveAntiAliasedSurface(source);
                    cmd.Blit(source, Extract, material, 0);
                }
                else
                {
                    cmd.Blit(renderer.cameraColorTargetHandle, Frame);
                    cmd.Blit(Frame, Extract, material, 0);
                }
                cmd.Blit(Extract, Blur, material, 1);
                cmd.SetGlobalTexture(StreakTexture, Blur);
                if (direct)
                {
                    cmd.SetRenderTarget(renderer.cameraColorTargetHandle, RenderBufferLoadAction.Load, RenderBufferStoreAction.Store);
                    cmd.SetViewport(new Rect(0f, 0f, frame.width, frame.height));
                    cmd.DrawProcedural(Matrix4x4.identity, material, 3, MeshTopology.Triangles, 3);
                }
                else cmd.Blit(Frame, renderer.cameraColorTargetHandle, material, 2);
                cmd.SetRenderTarget(renderer.cameraColorTargetHandle, renderer.cameraDepthTargetHandle);
                cmd.ReleaseTemporaryRT(Blur);
                cmd.ReleaseTemporaryRT(Extract);
                if (!direct) cmd.ReleaseTemporaryRT(Frame);
                context.ExecuteCommandBuffer(cmd);
                ExecutedFrame = Time.frameCount;
                OptimizedLastFrame = direct;
            }
            finally { CommandBufferPool.Release(cmd); }
        }

        public void Dispose()
        {
            if (hooked) RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
            hooked = false;
            camera = null;
            material = null;
            strength = 0f;
            optimize = false;
            ExecutedFrame = -1;
            OptimizedLastFrame = false;
        }
    }
}
