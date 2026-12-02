using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace BoscaliSummer.Features.Weather.Visuals
{
    // The cloud renderer's cache (FlightCloud.shader, "the cloud cache"): four camera-centred volumes of the model's coarse shape and
    // four of its light. A few slices of each are re-baked every frame, round robin, so the volumes follow the camera and the weather
    // with about half a second of lag; a camera cut or a new sky bakes the two
    // nearest whole at once and the two far ones over the next few frames (they are behind 33 km of haze).
    // Fixed size (about 42 MB), so it is not drawn from FxRtPool's screen-target budget.
    internal sealed class CloudCache : IDisposable
    {
        private const int Volumes = 4, Across = 256;
        // Burst: amortized per-frame slice cap on cuts/rebuilds so camera cuts never stall a frame.
        private static readonly int[] Slices = { 96, 80, 64, 48 }, PerFrame = { 4, 2, 1, 1 }, Burst = { 32, 28, 16, 16 };
        private static readonly Vector4 Spans = new Vector4(24000f, 72000f, 216000f, 648000f);
        private static readonly int[] ShapeIds = { Shader.PropertyToID("_CloudCache0"), Shader.PropertyToID("_CloudCache1"), Shader.PropertyToID("_CloudCache2"), Shader.PropertyToID("_CloudCache3") };
        private static readonly int[] LightIds = { Shader.PropertyToID("_CloudLight0"), Shader.PropertyToID("_CloudLight1"), Shader.PropertyToID("_CloudLight2"), Shader.PropertyToID("_CloudLight3") };
        private static readonly int SpanId = Shader.PropertyToID("_CloudCacheSpan");
        private static readonly int CentreId = Shader.PropertyToID("_CloudCacheCentre");
        private static readonly int BakeId = Shader.PropertyToID("_CacheBake");

        private readonly RenderTexture[] shape = new RenderTexture[Volumes], light = new RenderTexture[Volumes];
        private readonly int[] shapeNext = new int[Volumes], lightNext = new int[Volumes];
        private readonly int[] shapeOwed = new int[Volumes], lightOwed = new int[Volumes];
        private readonly float[] moveAccum = new float[Volumes];
        private CommandBuffer cmd;
        private Vector3 centre, lastBakeCentre, lastSunDir = Vector3.up;
        private float lastTapeOffset, lastHeroSig;
        private int lastBlastRev = -1;
        private bool valid;

        internal void Invalidate()
        {
            valid = false;
            for (int c = 0; c < Volumes; c++) { shapeOwed[c] = lightOwed[c] = 0; moveAccum[c] = 0f; }
        }

        internal void Bake(Material march, Vector3 cameraGlobal, bool rebuild, Vector3 sunDirection,
            float tapeOffset, int blastRevision, float heroSignature)
        {
            int shapePass = march.FindPass("CloudCacheShape"), lightPass = march.FindPass("CloudCacheLight");
            if (shapePass < 0 || lightPass < 0 || !Ensure()) return;
            // A cut moves the camera further than any aircraft flies in a frame.
            bool whole = rebuild || !valid || (cameraGlobal - centre).sqrMagnitude > 1500f * 1500f;
            float moved = valid ? (cameraGlobal - lastBakeCentre).magnitude : 0f;
            bool sunTurned = valid && Vector3.Dot(sunDirection, lastSunDir) < 0.99996f;
            bool weatherChanged = valid && (Mathf.Abs(tapeOffset - lastTapeOffset) > 4f ||
                blastRevision != lastBlastRev || Mathf.Abs(heroSignature - lastHeroSig) > 0.001f);

            if (whole)
            {
                centre = cameraGlobal;
                for (int c = 0; c < Volumes; c++)
                {
                    shapeOwed[c] = Slices[c];
                    lightOwed[c] = light[c].volumeDepth;
                    moveAccum[c] = 0f;
                }
            }
            else
            {
                if (weatherChanged)
                {
                    for (int c = 0; c < Volumes; c++)
                    {
                        shapeOwed[c] = Slices[c];
                        lightOwed[c] = light[c].volumeDepth;
                    }
                }
                else if (sunTurned)
                {
                    for (int c = 0; c < Volumes; c++)
                        lightOwed[c] = light[c].volumeDepth;
                }

                if (moved > 0f)
                {
                    centre = cameraGlobal;
                    for (int c = 0; c < Volumes; c++)
                    {
                        moveAccum[c] += moved;
                        float texelHalf = Spans[c] / Across * 0.5f;
                        if (moveAccum[c] >= texelHalf)
                        {
                            shapeOwed[c] = Slices[c];
                            lightOwed[c] = light[c].volumeDepth;
                            moveAccum[c] = 0f;
                        }
                    }
                }
            }

            valid = true;
            lastBakeCentre = cameraGlobal;
            lastSunDir = sunDirection;
            lastTapeOffset = tapeOffset;
            lastBlastRev = blastRevision;
            lastHeroSig = heroSignature;

            Shader.SetGlobalVector(SpanId, Spans);
            Shader.SetGlobalVector(CentreId, centre);
            cmd.Clear();
            bool anyRecorded = false;
            int minNear = moved > 4f ? 6 : PerFrame[0];
            for (int c = 0; c < Volumes; c++)
            {
                int minPer = c == 0 ? minNear : PerFrame[c];
                if (shapeOwed[c] > 0)
                {
                    int sCount = Mathf.Max(minPer, Mathf.Min(shapeOwed[c], Burst[c]));
                    sCount = Mathf.Min(sCount, shapeOwed[c]);
                    shapeOwed[c] -= sCount;
                    for (int n = sCount; n > 0; n--)
                        shapeNext[c] = Slice(march, shapePass, shape[c], Spans[c], shapeNext[c]);
                    anyRecorded = true;
                }
                // The light reads the shapes, so it bakes after them; at half their size it gets round twice as often.
                if (lightOwed[c] > 0)
                {
                    int lCap = Mathf.Min(Burst[c], light[c].volumeDepth);
                    int lCount = Mathf.Max(minPer, Mathf.Min(lightOwed[c], lCap));
                    lCount = Mathf.Min(lCount, lightOwed[c]);
                    lightOwed[c] -= lCount;
                    for (int n = lCount; n > 0; n--)
                        lightNext[c] = Slice(march, lightPass, light[c], Spans[c], lightNext[c]);
                    anyRecorded = true;
                }
            }
            if (anyRecorded) Graphics.ExecuteCommandBuffer(cmd);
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
            if (shape[0] != null && shape[0].IsCreated() && light[Volumes - 1].IsCreated()) return true;
            Dispose();
            if (!SystemInfo.supports3DRenderTextures || !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RG16)) return false;
            cmd = new CommandBuffer { name = "Boscali Cloud Cache" };
            for (int c = 0; c < Volumes; c++)
            {
                shape[c] = Volume(Across, Slices[c], "Boscali Cloud Shape " + c);
                light[c] = Volume(Across / 2, Slices[c] / 2, "Boscali Cloud Light " + c);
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
            for (int c = 0; c < Volumes; c++)
            {
                Free(ref shape[c]); Free(ref light[c]);
                shapeNext[c] = lightNext[c] = shapeOwed[c] = lightOwed[c] = 0;
                moveAccum[c] = 0f;
            }
            cmd?.Release();
            cmd = null;
            lastBlastRev = -1;
            lastTapeOffset = lastHeroSig = 0f;
            lastSunDir = Vector3.up;
            lastBakeCentre = centre = Vector3.zero;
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
