using System;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Visuals;

internal sealed class CloudMaps
{
    internal const int NearSize = 256;
    internal const int FarSize = 128;
    internal const float DriftRebuild = 150f;
    internal const int EnvelopeSize = 128;
    internal const float VolumeTop = 16000f;
    internal const float BaseRange = 4096f;

    internal readonly byte[] Near = new byte[NearSize * NearSize * 4];
    internal readonly byte[] NearProfiles = new byte[NearSize * NearSize * 4];
    internal readonly byte[] Far = new byte[FarSize * FarSize * 4];
    internal readonly byte[] FarProfiles = new byte[FarSize * FarSize * 4];
    internal readonly byte[] Envelope = new byte[EnvelopeSize * EnvelopeSize * 4];

    internal float RainMaximum;
    internal int Revision;

    internal static CloudMaps Build(WeatherKey key, float time, float halfX, float halfZ, float hour,
        float nearHalf, float farHalf, TapeFixture fixture = null)
    {
        var snapshot = new WeatherField();
        snapshot.Build(key, time, halfX, halfZ, hour, moving: key.Dynamic);
        if (fixture != null) snapshot.UseFixtureTape(fixture.Sampler, fixture.Frame);
        var result = new CloudMaps();
        Fill(snapshot, nearHalf, NearSize, result.Near, result.NearProfiles, ref result.RainMaximum);
        Fill(snapshot, farHalf, FarSize, result.Far, result.FarProfiles, ref result.RainMaximum, areaMean: true);
        BuildEnvelope(result.Near, result.NearProfiles, result.Envelope);
        return result;
    }

    private static void Fill(WeatherField snapshot, float half, int size, byte[] pixels, byte[] profiles,
        ref float rainMaximum, bool areaMean = false)
    {
        float third = 2f * half / size / 3f;
        for (int z = 0; z < size; z++)
        for (int x = 0; x < size; x++)
        {
            float worldX = ((x + 0.5f) / size * 2f - 1f) * half;
            float worldZ = ((z + 0.5f) / size * 2f - 1f) * half;
            WeatherPoint p = snapshot.Sample(worldX, worldZ);
            float snow = SnowAt(p);
            if (areaMean) p = AreaMean(snapshot, worldX, worldZ, third, p, ref snow);

            float visualTop = Math.Max(p.LowTop, p.DeckTop) + p.BaseVariation;
            int i = (z * size + x) * 4;

            Word(visualTop / VolumeTop, out pixels[i + 3], out pixels[i + 1]);
            pixels[i] = Byte(p.BackgroundCover);
            pixels[i + 2] = Byte(p.CellShape);
            profiles[i] = Byte(snow);
            Word(p.CloudBase / BaseRange, out profiles[i + 2], out profiles[i + 1]);
            profiles[i + 3] = Byte(p.RainRate / 100f);
            rainMaximum = Math.Max(rainMaximum, profiles[i + 3] / 255f);
        }
    }

    private static WeatherPoint AreaMean(WeatherField snapshot, float x, float z, float third, WeatherPoint centre, ref float snow)
    {
        WeatherPoint mean = centre;
        float background = centre.BackgroundCover, shape = centre.CellShape;
        for (int k = 0; k < 9; k++)
        {
            if (k == 4) continue;
            WeatherPoint s = snapshot.Sample(x + (k % 3 - 1) * third, z + (k / 3 - 1) * third);
            background += s.BackgroundCover; shape += s.CellShape;
            mean.LowTop = Math.Max(mean.LowTop, s.LowTop);
            mean.DeckTop = Math.Max(mean.DeckTop, s.DeckTop);
            mean.RainRate = Math.Max(mean.RainRate, s.RainRate);
            mean.LowCover = Math.Max(mean.LowCover, s.LowCover);
            snow = Math.Max(snow, SnowAt(s));
        }
        mean.BackgroundCover = background / 9f;
        mean.CellShape = shape / 9f;
        return mean;
    }

    private static void BuildEnvelope(byte[] near, byte[] profiles, byte[] envelope)
    {
        const int reach = 3;
        int scale = NearSize / EnvelopeSize;
        for (int z = 0; z < EnvelopeSize; z++)
        for (int x = 0; x < EnvelopeSize; x++)
        {
            byte cover = 0, top = 0, bottom = 255;
            int x0 = Math.Max(0, x * scale - reach), x1 = Math.Min(NearSize - 1, x * scale + scale - 1 + reach);
            int z0 = Math.Max(0, z * scale - reach), z1 = Math.Min(NearSize - 1, z * scale + scale - 1 + reach);
            for (int zz = z0; zz <= z1; zz++)
            for (int xx = x0; xx <= x1; xx++)
            {
                int i = (zz * NearSize + xx) * 4;
                byte c = Math.Max(near[i], near[i + 2]);
                if (c > cover) cover = c;

                int crown = near[i + 3] + 6;
                top = (byte)Math.Max(top, Math.Min(255, crown));
                bottom = Math.Min(bottom, BaseToMapUnits(profiles[i + 2]));
            }
            int o = (z * EnvelopeSize + x) * 4;
            envelope[o] = cover;
            envelope[o + 1] = cover > 0 ? top : (byte)0;
            envelope[o + 2] = cover > 0 ? bottom : (byte)255;
            envelope[o + 3] = 255;
        }
    }

    private static float SnowAt(in WeatherPoint p) => WeatherClimate.Snow(p.Temperature);
    private static byte BaseToMapUnits(byte b) => (byte)(b * BaseRange / VolumeTop);
    private static byte Byte(float v) => (byte)(Math.Max(0f, Math.Min(1f, v)) * 255f + 0.5f);

    private static void Word(float v, out byte high, out byte low)
    {
        int word = (int)(Math.Max(0f, Math.Min(1f, v)) * 65535f + 0.5f);
        high = (byte)(word >> 8);
        low = (byte)(word & 255);
    }
}

internal sealed class CloudCache : IDisposable
{
    private const int Volumes = 4, Across = 256;
    private const float CacheTop = 16000f;
    private static readonly int[] Slices = { 96, 80, 64, 48 };
    private static readonly int[] FlightShapeCap = { 6, 3, 2, 1 }, FlightLightCap = { 4, 2, 1, 1 };
    private static readonly int[] WeatherShapeCap = { 16, 14, 12, 10 }, WeatherLightCap = { 10, 8, 8, 6 };
    private static readonly int[] CutBurstShape = { 96, 80, 32, 24 }, CutBurstLight = { 48, 40, 24, 16 };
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
    private readonly bool[] cutPending = new bool[Volumes];
    private readonly bool[] weatherPending = new bool[Volumes];
    private readonly bool[][] shapeZeroed = new bool[Volumes][], lightZeroed = new bool[Volumes][];
    private CommandBuffer cmd;
    private Vector3 centre, lastBakeCentre, lastSunDir = Vector3.up;
    private float lastTapeOffset, lastHeroSig;
    private int lastBlastRev = -1;
    private bool valid;

    internal void Invalidate()
    {
        valid = false;
        for (int c = 0; c < Volumes; c++)
        {
            shapeOwed[c] = lightOwed[c] = 0;
            moveAccum[c] = 0f;
            cutPending[c] = false;
            weatherPending[c] = false;
            if (shapeZeroed[c] != null) Array.Clear(shapeZeroed[c], 0, shapeZeroed[c].Length);
            if (lightZeroed[c] != null) Array.Clear(lightZeroed[c], 0, lightZeroed[c].Length);
        }
    }

    internal void Bake(Material march, Vector3 cameraGlobal, bool rebuild, Vector3 sunDirection,
        float tapeOffset, int blastRevision, float heroSignature, Vector2 altitudeBounds, Vector2 heroBounds, bool fogActive)
    {
        int shapePass = march.FindPass("CloudCacheShape"), lightPass = march.FindPass("CloudCacheLight");
        if (shapePass < 0 || lightPass < 0 || !Ensure()) return;
        bool whole = rebuild || !valid || (cameraGlobal - centre).sqrMagnitude > 1200f * 1200f;
        float moved = valid ? (cameraGlobal - lastBakeCentre).magnitude : 0f;
        bool sunTurned = valid && Vector3.Dot(sunDirection, lastSunDir) < 0.99996f;
        bool weatherChanged = valid && (Mathf.Abs(tapeOffset - lastTapeOffset) > 4f ||
            blastRevision != lastBlastRev || Mathf.Abs(heroSignature - lastHeroSig) > 0.012f);

        if (whole)
        {
            centre = cameraGlobal;
            for (int c = 0; c < Volumes; c++)
            {
                cutPending[c] = true;
                weatherPending[c] = false;
                shapeOwed[c] = Slices[c];
                lightOwed[c] = light[c].volumeDepth;
                shapeNext[c] = lightNext[c] = 0;
                moveAccum[c] = 0f;
                if (shapeZeroed[c] != null) Array.Clear(shapeZeroed[c], 0, shapeZeroed[c].Length);
                if (lightZeroed[c] != null) Array.Clear(lightZeroed[c], 0, lightZeroed[c].Length);
            }
        }
        else
        {
            if (weatherChanged)
            {
                for (int c = 0; c < Volumes; c++)
                {
                    weatherPending[c] = true;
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
        if (whole || sunTurned) lastSunDir = sunDirection;
        if (whole || weatherChanged)
        {
            lastTapeOffset = tapeOffset;
            lastBlastRev = blastRevision;
            lastHeroSig = heroSignature;
        }

        float minY = heroBounds.y > heroBounds.x ? Mathf.Min(altitudeBounds.x, heroBounds.x) : altitudeBounds.x;
        float maxY = heroBounds.y > heroBounds.x ? Mathf.Max(altitudeBounds.y, heroBounds.y) : altitudeBounds.y;
        if (fogActive) { minY = Mathf.Min(minY, -30f); maxY = Mathf.Max(maxY, 360f); }
        minY -= 300f;
        maxY += 300f;

        Shader.SetGlobalVector(SpanId, Spans);
        Shader.SetGlobalVector(CentreId, centre);
        cmd.Clear();
        bool anyRecorded = false;
        for (int c = 0; c < Volumes; c++)
        {
            bool isCut = cutPending[c];
            if (shapeOwed[c] > 0)
            {
                int bakesLeft = isCut ? CutBurstShape[c] : (weatherPending[c] ? WeatherShapeCap[c] : (c == 0 && moved > 4f ? 8 : FlightShapeCap[c]));
                int clearsLeft = isCut ? Slices[c] : 32;
                int depth = Slices[c];
                while (shapeOwed[c] > 0 && bakesLeft > 0)
                {
                    int s = shapeNext[c];
                    if (SliceOverlaps(s, depth, minY, maxY))
                    {
                        shapeZeroed[c][s] = false;
                        shapeNext[c] = Slice(march, shapePass, shape[c], Spans[c], s);
                        shapeOwed[c]--;
                        bakesLeft--;
                        anyRecorded = true;
                    }
                    else
                    {
                        if (!shapeZeroed[c][s])
                        {
                            if (clearsLeft <= 0) break;
                            ClearSlice(shape[c], s);
                            shapeZeroed[c][s] = true;
                            clearsLeft--;
                            anyRecorded = true;
                        }
                        shapeNext[c] = (s + 1) % depth;
                        shapeOwed[c]--;
                    }
                }
            }
            if (lightOwed[c] > 0 && (!isCut || shapeOwed[c] == 0))
            {
                int depth = light[c].volumeDepth;
                int bakesLeft = isCut ? CutBurstLight[c] : (weatherPending[c] ? WeatherLightCap[c] : (c == 0 && moved > 4f ? 5 : FlightLightCap[c]));
                int clearsLeft = isCut ? depth : 32;
                while (lightOwed[c] > 0 && bakesLeft > 0)
                {
                    int s = lightNext[c];
                    if (SliceOverlaps(s, depth, minY, maxY))
                    {
                        lightZeroed[c][s] = false;
                        lightNext[c] = Slice(march, lightPass, light[c], Spans[c], s);
                        lightOwed[c]--;
                        bakesLeft--;
                        anyRecorded = true;
                    }
                    else
                    {
                        if (!lightZeroed[c][s])
                        {
                            if (clearsLeft <= 0) break;
                            ClearSlice(light[c], s);
                            lightZeroed[c][s] = true;
                            clearsLeft--;
                            anyRecorded = true;
                        }
                        lightNext[c] = (s + 1) % depth;
                        lightOwed[c]--;
                    }
                }
            }
            if (shapeOwed[c] == 0 && lightOwed[c] == 0) { cutPending[c] = false; weatherPending[c] = false; }
        }
        if (anyRecorded) Graphics.ExecuteCommandBuffer(cmd);
    }

    private static bool SliceOverlaps(int slice, int depth, float loY, float hiY)
    {
        float v0 = (float)slice / depth;
        float v1 = (float)(slice + 1) / depth;
        float sLo = CacheTop * v0 * v0 - 250f;
        float sHi = CacheTop * v1 * v1 + 250f;
        return sHi >= loY && sLo <= hiY;
    }

    private void ClearSlice(RenderTexture target, int slice)
    {
        cmd.SetRenderTarget(target, 0, CubemapFace.Unknown, slice);
        cmd.ClearRenderTarget(false, true, Color.clear);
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
            shapeZeroed[c] = new bool[Slices[c]];
            lightZeroed[c] = new bool[light[c].volumeDepth];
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
            cutPending[c] = false;
            weatherPending[c] = false;
            shapeZeroed[c] = null;
            lightZeroed[c] = null;
        }
        if (cmd != null) { cmd.Release(); cmd = null; }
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
        composite.SetFloat(HistoryValidId, temporal && recordedFrame == Time.frameCount - 1 ? 1f : 0f);
        recordedFrame = Time.frameCount;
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
