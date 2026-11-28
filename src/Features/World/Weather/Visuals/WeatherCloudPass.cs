using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Services;

namespace BoscaliSummer.Features.Weather.Visuals
{
    internal sealed class WeatherCloudPass : ScriptableRenderPass, IDisposable
    {
        private readonly CloudLowRes targets = new CloudLowRes();
        private Material march, composite;
        private Camera camera;
        private Renderer volume;
        private Action<Camera, Matrix4x4, Matrix4x4> beforeRender;
        private bool reduced, temporal;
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
            bool halfResolution, bool temporalUpdate, Action<Camera, Matrix4x4, Matrix4x4> onRender)
        {
            if (camera != target || temporal != temporalUpdate || reduced != halfResolution)
            {
                targets.Dispose();
                ExecutedFrame = -1;
            }
            camera = target;
            volume = volumeRenderer;
            march = marchMaterial;
            composite = compositeMaterial;
            reduced = halfResolution;
            temporal = temporalUpdate;
            beforeRender = onRender;
            if (!hooked && target != null)
            {
                RenderPipelineManager.beginCameraRendering += OnBeginCamera;
                hooked = true;
            }
        }

        private void OnBeginCamera(ScriptableRenderContext context, Camera rendering)
        {
            Shader.SetGlobalFloat(CloudLowRes.CoverFrameId, 0f);
            resolvedCamera = null; resolvedFrame = -1;
            if (rendering == null) return;
            bool excluded = IsWeatherExcluded(rendering);
            if (volume != null) volume.forceRenderingOff = rendering != camera || excluded;
            if (rendering != camera) return;
            if (excluded) { ExecutedFrame = -1; targets.InvalidateHistory(); return; }
            if (!reduced) { beforeRender?.Invoke(rendering, rendering.worldToCameraMatrix, rendering.projectionMatrix); return; }

            if (volume != null) volume.transform.position = rendering.worldToCameraMatrix.inverse.GetColumn(3);
            if (march == null || composite == null) return;
            UniversalAdditionalCameraData data = rendering.GetUniversalAdditionalCameraData();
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
                targets.InvalidateHistory();
                return;
            }
            RenderTextureDescriptor screen = renderingData.cameraData.cameraTargetDescriptor;
            if (!targets.Ensure(screen.width, screen.height)) { ExecutedFrame = -1; return; }

            if (ExecutedFrame != Time.frameCount - 1) targets.InvalidateHistory();

            beforeRender?.Invoke(camera, camera.worldToCameraMatrix, renderingData.cameraData.GetProjectionMatrix());

            CommandBuffer cmd = CommandBufferPool.Get("Boscali Clouds");
            try
            {
                cmd.DisableScissorRect();
                targets.Record(cmd, march, composite, temporal);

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
