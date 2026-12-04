using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Services;

namespace BoscaliSummer.Features.Weather.Visuals
{
    internal sealed class WeatherCloudPass : ScriptableRenderPass, IDisposable
    {
        private readonly CloudLowRes targets = new CloudLowRes();
        private Material march, composite;
        private Camera camera;
        private Renderer volume;
        private Action<Camera, Matrix4x4, Matrix4x4, CommandBuffer> beforeRender;
        private bool reduced;
        internal bool Temporal = true;
        private bool hooked;
        private static Camera resolvedCamera;
        private static int resolvedFrame = -1;
        internal static bool HasResolved(Camera view) => resolvedCamera == view && resolvedFrame == Time.frameCount;

        internal int ExecutedFrame { get; private set; } = -1;
        internal int Height => targets.Height;
        internal int Width => targets.Width;
        internal long TargetBytes => targets.TargetBytes;
        internal static bool IsWeatherExcluded(Camera view) =>
            ModuleServices.TryGet(out IWeatherCameraExclusion exclusion) && exclusion.Contains(view);

        internal WeatherCloudPass()
        {
            renderPassEvent = (RenderPassEvent)((int)RenderPassEvent.BeforeRenderingTransparents - 2);
            ConfigureInput(ScriptableRenderPassInput.Depth);
        }

        internal void Bind(Camera target, Renderer volumeRenderer, Material marchMaterial, Material compositeMaterial,
            bool halfResolution, Action<Camera, Matrix4x4, Matrix4x4, CommandBuffer> onRender)
        {
            if (camera != target || reduced != halfResolution)
            {
                targets.Dispose();
                ExecutedFrame = -1;
            }
            camera = target;
            volume = volumeRenderer;
            march = marchMaterial;
            composite = compositeMaterial;
            reduced = halfResolution;
            beforeRender = onRender;
            if (!hooked && target != null)
            {
                RenderPipelineManager.beginCameraRendering += OnBeginCamera;
                hooked = true;
            }
        }

        private void OnBeginCamera(ScriptableRenderContext context, Camera rendering)
        {
            if (rendering == null)
            {
                Shader.SetGlobalFloat(CloudLowRes.CoverFrameId, 0f);
                resolvedCamera = null; resolvedFrame = -1;
                return;
            }
            UniversalAdditionalCameraData data = rendering.GetUniversalAdditionalCameraData();
            bool isOverlay = data != null && data.renderType == CameraRenderType.Overlay;
            if (!isOverlay)
            {
                Shader.SetGlobalFloat(CloudLowRes.CoverFrameId, 0f);
                resolvedCamera = null; resolvedFrame = -1;
            }
            bool excluded = IsWeatherExcluded(rendering);
            if (volume != null) volume.forceRenderingOff = rendering != camera || excluded;
            if (rendering != camera) return;
            if (excluded) { ExecutedFrame = -1; return; }
            if (!reduced) { beforeRender?.Invoke(rendering, rendering.worldToCameraMatrix, rendering.projectionMatrix, null); return; }

            if (volume != null) volume.transform.position = rendering.worldToCameraMatrix.inverse.GetColumn(3);
            if (march == null || composite == null) return;
            if (data == null || data.renderType != CameraRenderType.Base || data.scriptableRenderer == null) return;
            data.scriptableRenderer.EnqueuePass(this);
        }

        public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData)
        {
            if (march == null || composite == null || renderingData.cameraData.camera != camera) return;
            if (IsWeatherExcluded(camera))
            {
                if (volume != null) volume.forceRenderingOff = true;
                ExecutedFrame = -1;
                return;
            }
            RenderTextureDescriptor screen = renderingData.cameraData.cameraTargetDescriptor;
            if (!targets.Ensure(screen.width, screen.height)) { ExecutedFrame = -1; return; }

            CommandBuffer cmd = CommandBufferPool.Get("Boscali Clouds");
            try
            {
                cmd.DisableScissorRect();
                beforeRender?.Invoke(camera, camera.worldToCameraMatrix, renderingData.cameraData.GetProjectionMatrix(), cmd);
                targets.Record(cmd, march, composite, Temporal);

                ScriptableRenderer renderer = renderingData.cameraData.renderer;
                cmd.SetRenderTarget(renderer.cameraColorTargetHandle, renderer.cameraDepthTargetHandle);
                cmd.SetViewport(new Rect(0f, 0f, screen.width, screen.height));
                context.ExecuteCommandBuffer(cmd);
                ExecutedFrame = Time.frameCount;
                resolvedCamera = camera; resolvedFrame = Time.frameCount;
            }
            finally { CommandBufferPool.Release(cmd); }
        }

        public void Dispose()
        {
            if (resolvedCamera == camera) { resolvedCamera = null; resolvedFrame = -1; }
            Shader.SetGlobalFloat(CloudLowRes.CoverFrameId, 0f);
            if (hooked) RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
            hooked = false;
            if (volume != null) volume.forceRenderingOff = false;
            camera = null;
            volume = null;
            beforeRender = null;
            march = composite = null;
            targets.Dispose();
            ExecutedFrame = -1;
        }
    }
}
