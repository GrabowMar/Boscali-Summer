using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Weather.Visuals
{
    internal sealed class SunDisc
    {
        private static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");
        private static readonly int CloudMaskId = Shader.PropertyToID("_SunCloudMask");
        private static readonly int FallbackId = Shader.PropertyToID("_SunFallbackTransmission");
        private const float Peak = 12000f;

        private GameObject owner;
        private MeshRenderer renderer;
        private Material original, material;
        private Camera camera;
        private bool hooked;

        internal Color Shown { get; private set; }

        internal void Tick(LevelInfo level, Camera view, float cloudTransmission)
        {
            GameObject disc = level != null ? level.sunObject : null;
            if (disc == null || level.sun == null || view == null) { Release(); return; }
            if (disc != owner)
            {
                Release();
                owner = disc;
                renderer = disc.GetComponent<MeshRenderer>();
                original = renderer != null ? renderer.sharedMaterial : null;
                Shader shader = CanopyShaderBundle.GetSunDiscShader();
                if (original != null && shader != null)
                {
                    material = new Material(shader) { name = "Boscali Sun Disc", hideFlags = HideFlags.HideAndDontSave };
                    renderer.sharedMaterial = material;
                    RenderPipelineManager.beginCameraRendering += OnBeginCamera;
                    hooked = true;
                }
            }
            camera = view;
            if (original == null || !disc.activeInHierarchy) { Shown = Color.black; return; }

            float elevation = Mathf.Asin(Mathf.Clamp(-level.sun.transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            SunDiscMath.Transmission(elevation, view.transform.GlobalPosition().y, out float r, out float g, out float b);

            float scale = Peak * SunDiscMath.AboveHorizon(elevation);
            if (material == null) scale *= Mathf.Pow(Mathf.Clamp01(cloudTransmission), 8f);
            Shown = new Color(r * scale, g * scale, b * scale, 1f);
            (material != null ? material : original).SetColor(EmissionId, Shown);
            if (material != null) material.SetFloat(FallbackId, Mathf.Pow(Mathf.Clamp01(cloudTransmission), 8f));
        }

        private void OnBeginCamera(ScriptableRenderContext context, Camera rendering)
        {
            if (material == null) return;

            material.SetFloat(CloudMaskId, rendering == camera ? 1f : 0f);
        }

        internal void Release()
        {
            if (hooked) RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
            hooked = false;
            if (renderer != null && material != null && renderer.sharedMaterial == material) renderer.sharedMaterial = original;
            if (material != null) Object.Destroy(material);
            owner = null;
            renderer = null;
            original = material = null;
            camera = null;
            Shown = Color.black;
        }
    }
}
