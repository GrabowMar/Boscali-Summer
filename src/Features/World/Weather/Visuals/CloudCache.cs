using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace BoscaliSummer.Features.Weather.Visuals
{
    // The cloud renderer's cache (FlightCloud.shader, "the cloud cache"): three camera-centred volumes of the model's coarse shape and
    // three of its light. A few slices of each are re-baked every frame, round robin, so the volumes follow the camera and the weather
    // with about half a second of lag; a camera cut or a new sky bakes them whole at once.
    // Fixed size (about 33 MB), so it is not drawn from FxRtPool's screen-target budget.
    internal sealed class CloudCache : IDisposable
    {
        private static readonly int[] Across = { 256, 256, 192 }, Slices = { 96, 96, 64 }, PerFrame = { 4, 2, 1 };
        private static readonly Vector4 Spans = new Vector4(32000f, 128000f, 512000f, 0f);
        private static readonly int[] ShapeIds = { Shader.PropertyToID("_CloudCache0"), Shader.PropertyToID("_CloudCache1"), Shader.PropertyToID("_CloudCache2") };
        private static readonly int[] LightIds = { Shader.PropertyToID("_CloudLight0"), Shader.PropertyToID("_CloudLight1"), Shader.PropertyToID("_CloudLight2") };
        private static readonly int SpanId = Shader.PropertyToID("_CloudCacheSpan");
        private static readonly int CentreId = Shader.PropertyToID("_CloudCacheCentre");
        private static readonly int BakeId = Shader.PropertyToID("_CacheBake");

        private readonly RenderTexture[] shape = new RenderTexture[3], light = new RenderTexture[3];
        private readonly int[] shapeNext = new int[3], lightNext = new int[3];
        private CommandBuffer cmd;
        private Vector3 centre;
        private bool valid;

        internal void Invalidate() => valid = false;

        internal void Bake(Material march, Vector3 cameraGlobal, bool rebuild)
        {
            int shapePass = march.FindPass("CloudCacheShape"), lightPass = march.FindPass("CloudCacheLight");
            if (shapePass < 0 || lightPass < 0 || !Ensure()) return;
            // A cut moves the camera further than any aircraft flies in a frame.
            bool whole = rebuild || !valid || (cameraGlobal - centre).sqrMagnitude > 1500f * 1500f;
            centre = cameraGlobal;
            valid = true;
            Shader.SetGlobalVector(SpanId, Spans);
            Shader.SetGlobalVector(CentreId, centre);
            cmd.Clear();
            for (int c = 0; c < 3; c++)
                for (int n = whole ? Slices[c] : PerFrame[c]; n > 0; n--)
                    shapeNext[c] = Slice(march, shapePass, shape[c], Spans[c], shapeNext[c]);
            // The light reads the shapes, so it bakes after them; at half their size it gets round twice as often.
            for (int c = 0; c < 3; c++)
                for (int n = whole ? light[c].volumeDepth : PerFrame[c]; n > 0; n--)
                    lightNext[c] = Slice(march, lightPass, light[c], Spans[c], lightNext[c]);
            Graphics.ExecuteCommandBuffer(cmd);
        }

        private int Slice(Material march, int pass, RenderTexture target, float span, int slice)
        {
            cmd.SetRenderTarget(target, 0, CubemapFace.Unknown, slice);
            cmd.SetGlobalVector(BakeId, new Vector4(span, target.volumeDepth, slice, 1f / target.width));
            cmd.DrawProcedural(Matrix4x4.identity, march, pass, MeshTopology.Triangles, 3);
            return (slice + 1) % target.volumeDepth;
        }

        private bool Ensure()
        {
            if (shape[0] != null && shape[0].IsCreated() && light[2].IsCreated()) return true;
            Dispose();
            if (!SystemInfo.supports3DRenderTextures || !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RG16)) return false;
            cmd = new CommandBuffer { name = "Boscali Cloud Cache" };
            for (int c = 0; c < 3; c++)
            {
                shape[c] = Volume(Across[c], Slices[c], "Boscali Cloud Shape " + c);
                light[c] = Volume(Across[c] / 2, Slices[c] / 2, "Boscali Cloud Light " + c);
                Shader.SetGlobalTexture(ShapeIds[c], shape[c]);
                Shader.SetGlobalTexture(LightIds[c], light[c]);
            }
            return true;
        }

        private static RenderTexture Volume(int across, int slices, string name)
        {
            var texture = new RenderTexture(across, across, 0, RenderTextureFormat.RG16, RenderTextureReadWrite.Linear)
            {
                name = name, dimension = TextureDimension.Tex3D, volumeDepth = slices, filterMode = FilterMode.Bilinear,
                wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Repeat, wrapModeW = TextureWrapMode.Clamp,
                hideFlags = HideFlags.DontSave,
            };
            texture.Create();
            return texture;
        }

        public void Dispose()
        {
            for (int c = 0; c < 3; c++)
            {
                Free(ref shape[c]); Free(ref light[c]);
                shapeNext[c] = lightNext[c] = 0;
            }
            cmd?.Release();
            cmd = null;
            valid = false;
        }

        private static void Free(ref RenderTexture texture)
        {
            if (texture == null) return;
            texture.Release();
            UnityEngine.Object.Destroy(texture);
            texture = null;
        }
    }
}
