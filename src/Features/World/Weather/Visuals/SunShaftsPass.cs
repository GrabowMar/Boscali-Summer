using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Weather.Domain;

namespace BoscaliSummer.Features.Weather.Visuals
{
    internal sealed class SunShaftsPass : ScriptableRenderPass, IDisposable
    {
        internal static float Reach = 0.78f, Strength = 0.22f;

        internal static float GlowRadius = 0.32f;

        private static readonly int A = Shader.PropertyToID("_BoscaliShaftsA"), B = Shader.PropertyToID("_BoscaliShaftsB");
        private static readonly int SunId = Shader.PropertyToID("_ShaftSun"), ParamsId = Shader.PropertyToID("_ShaftParams");
        private static readonly int TintId = Shader.PropertyToID("_ShaftTint");

        private Material material;
        private Camera camera;
        private Vector3 toSun;
        private Color tint;
        private float fallbackTransmission = 1f, hazeScale = 1f;
        private bool active, hooked, shaderMissing;

        internal int ExecutedFrame { get; private set; } = -1;

        internal SunShaftsPass()
        {
            renderPassEvent = RenderPassEvent.AfterRenderingTransparents;
            ConfigureInput(ScriptableRenderPassInput.Depth);
        }

        internal void Tick(LevelInfo level, Camera view, bool enabled, float transmission = 1f, float haze = 0f)
        {
            active = enabled && view != null && level != null && level.sun != null && level.sunObject != null &&
                level.sunObject.activeInHierarchy && !shaderMissing &&
                !(GameAccess.TryGetNightVisionState(out bool selected, out bool on) && (selected || on));
            if (!active) return;
            if (material == null)
            {
                Shader shader = CanopyShaderBundle.GetSunShaftsShader();
                if (shader == null) { shaderMissing = true; active = false; return; }
                material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            }
            camera = view;
            fallbackTransmission = Mathf.Clamp01(transmission);
            toSun = -level.sun.transform.forward;

            float elevation = Mathf.Asin(Mathf.Clamp(toSun.y, -1f, 1f)) * Mathf.Rad2Deg;
            float golden = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-2f, 5f, elevation)) *
                (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(10f, 26f, elevation)));
            hazeScale = 1f + Mathf.Clamp01(haze) * (0.35f + 0.65f * golden);
            float altitude = view.transform.GlobalPosition().y;
            SunDiscMath.Transmission(elevation, altitude, out float r, out float g, out float b);
            // Fades to zero under a full deck (sun scale at its floor) so Execute's near-zero early-out skips the blits.
            float overcast = Mathf.InverseLerp(OvercastLook.SunFloor, 1f, RainAtmosphere.CurrentSunScale);
            tint = new Color(r, g, b) * (SunDiscMath.AboveHorizon(elevation) * SunDiscMath.AirDensity(altitude) * overcast);
            if (!hooked)
            {
                RenderPipelineManager.beginCameraRendering += OnBeginCamera;
                hooked = true;
            }
        }

        private void OnBeginCamera(ScriptableRenderContext context, Camera rendering)
        {
            if (!active || rendering == null || rendering != camera || material == null) return;
            UniversalAdditionalCameraData data = rendering.GetUniversalAdditionalCameraData();
            if (data == null || data.renderType != CameraRenderType.Base || data.scriptableRenderer == null) return;
            data.scriptableRenderer.EnqueuePass(this);
        }

        public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData)
        {
            if (!active || material == null || renderingData.cameraData.camera != camera || tint.maxColorComponent < 0.001f) return;
            Vector4 clip = renderingData.cameraData.GetProjectionMatrix() * camera.worldToCameraMatrix *
                new Vector4(toSun.x, toSun.y, toSun.z, 0f);
            if (clip.w <= 1e-4f) return;
            float u = clip.x / clip.w * 0.5f + 0.5f, v = clip.y / clip.w * 0.5f + 0.5f;
            float strength = Strength * hazeScale * SunDiscMath.ScreenFade(u, v);
            if (strength <= 0f) return;

            RenderTextureDescriptor frame = renderingData.cameraData.cameraTargetDescriptor;
            float aspect = frame.width / (float)frame.height;
            frame.width = Mathf.Max(1, frame.width / 4);
            frame.height = Mathf.Max(1, frame.height / 4);
            frame.depthBufferBits = 0;
            frame.msaaSamples = 1;

            CommandBuffer cmd = CommandBufferPool.Get("Boscali Sun Shafts");
            try
            {
                ScriptableRenderer renderer = renderingData.cameraData.renderer;
                cmd.GetTemporaryRT(A, frame, FilterMode.Bilinear);
                cmd.GetTemporaryRT(B, frame, FilterMode.Bilinear);
                cmd.SetGlobalVector(SunId, new Vector4(u, v, aspect, GlowRadius));
                cmd.SetGlobalColor(TintId, tint);
                cmd.SetGlobalVector(ParamsId, new Vector4(1f, fallbackTransmission, Reach, strength));
                cmd.Blit(Texture2D.blackTexture, A, material, 0);
                cmd.Blit(A, B, material, 1);

                cmd.SetGlobalVector(ParamsId, new Vector4(1f, fallbackTransmission, Reach * 0.25f, strength));
                cmd.Blit(B, A, material, 1);
                cmd.Blit(A, renderer.cameraColorTargetHandle, material, 2);

                cmd.SetRenderTarget(renderer.cameraColorTargetHandle, renderer.cameraDepthTargetHandle);
                cmd.ReleaseTemporaryRT(A);
                cmd.ReleaseTemporaryRT(B);
                context.ExecuteCommandBuffer(cmd);
                ExecutedFrame = Time.frameCount;
            }
            finally { CommandBufferPool.Release(cmd); }
        }

        public void Dispose()
        {
            if (hooked) RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
            hooked = active = false;
            camera = null;
            if (material != null) UnityEngine.Object.Destroy(material);
            material = null;
        }
    }
}
