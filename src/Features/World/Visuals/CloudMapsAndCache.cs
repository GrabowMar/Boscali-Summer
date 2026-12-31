using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Visuals;

/// <summary>
/// Paints the top-down weather maps the cloud shader reads (cover, cloud base and top, rain, snow), a fine one near the
/// centre and a coarse one far out, off the main thread.
/// </summary>
internal sealed class CloudMaps
{
    internal const int NearSize = 256;
    internal const int FarSize = 128;
    internal const float DriftRebuild = 150f;
    internal const int EnvelopeSize = 128;
    internal const float VolumeTop = 16000f;
    internal const float BaseRange = 4096f;
    // How far the lumps, billows, and pileus caps stand over the height a cloud is given (columnTop + 750 + 600 in FlightCloud.shader).
    internal const float BillowRise = 1350f;

    internal readonly byte[] Near = new byte[NearSize * NearSize * 4];
    internal readonly byte[] NearProfiles = new byte[NearSize * NearSize * 4];
    internal readonly byte[] Far = new byte[FarSize * FarSize * 4];
    internal readonly byte[] FarProfiles = new byte[FarSize * FarSize * 4];
    internal readonly byte[] Envelope = new byte[EnvelopeSize * EnvelopeSize * 4];

    internal float RainMaximum;
    // The highest any low cloud or storm in the maps reaches, billows included: what the 3D cache must hold.
    internal float Top;
    internal int Revision;

    private sealed class WorkerSlot
    {
        public readonly WeatherField Field = new WeatherField(256, 128);
        public int BuildGen;
    }

    private sealed class WorkerPool
    {
        public readonly ThreadLocal<WorkerSlot> Slots = new ThreadLocal<WorkerSlot>(() => new WorkerSlot(), trackAllValues: true);
        public int ActiveBuilds;
        public bool Retired;
        private int disposed;

        public void DisposeSlots()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            foreach (WorkerSlot slot in Slots.Values) slot?.Field.ReleaseCache();
            Slots.Dispose();
        }
    }

    private struct FillLocal
    {
        public WeatherField Field;
        public float MaxTop;
        public float MaxRain;
    }

    private static readonly object poolGate = new object();
    private static WorkerPool activePool;
    private static int buildSerial;

    private static WorkerPool AcquirePool()
    {
        lock (poolGate)
        {
            activePool ??= new WorkerPool();
            activePool.ActiveBuilds++;
            return activePool;
        }
    }

    private static void ReturnPool(WorkerPool pool)
    {
        bool dispose;
        lock (poolGate)
        {
            pool.ActiveBuilds--;
            dispose = pool.Retired && pool.ActiveBuilds == 0;
        }
        if (dispose) pool.DisposeSlots();
    }

    internal static void ReleasePool()
    {
        WorkerPool old;
        bool dispose = false;
        lock (poolGate)
        {
            old = activePool;
            activePool = null;
            if (old != null)
            {
                old.Retired = true;
                dispose = old.ActiveBuilds == 0;
            }
        }
        if (dispose) old.DisposeSlots();
    }

    internal static CloudMaps Build(WeatherKey key, float time, float halfX, float halfZ, float hour,
        float nearHalf, float farHalf, TapeFixture fixture = null)
    {
        // Warm the locked tape cache once before fanning out so cold workers do not duplicate WeatherTape.Generate.
        if (fixture == null) WeatherTape.For(key);
        int buildGen = Interlocked.Increment(ref buildSerial);
        if (buildGen == 0) buildGen = Interlocked.Increment(ref buildSerial);

        WorkerPool pool = AcquirePool();
        try
        {
            var result = new CloudMaps();
            Fill(pool, buildGen, key, time, halfX, halfZ, hour, fixture, nearHalf, NearSize, result.Near, result.NearProfiles, result);
            Fill(pool, buildGen, key, time, halfX, halfZ, hour, fixture, farHalf, FarSize, result.Far, result.FarProfiles, result, areaMean: true);
            BuildEnvelope(result.Near, result.NearProfiles, result.Envelope);
            return result;
        }
        finally
        {
            ReturnPool(pool);
        }
    }

    private static void Fill(WorkerPool pool, int buildGen, WeatherKey key, float time, float halfX, float halfZ, float hour,
        TapeFixture fixture, float half, int size, byte[] pixels, byte[] profiles,
        CloudMaps result, bool areaMean = false)
    {
        float third = 2f * half / size / 3f;
        var mergeLock = new object();
        Parallel.For(
            0,
            size,
            () =>
            {
                WorkerSlot slot = pool.Slots.Value;
                if (slot.BuildGen != buildGen)
                {
                    slot.Field.Build(key, time, halfX, halfZ, hour, moving: key.Dynamic);
                    if (fixture != null) slot.Field.UseFixtureTape(fixture.Sampler, fixture.Frame);
                    slot.BuildGen = buildGen;
                }
                return new FillLocal { Field = slot.Field };
            },
            (z, _, local) =>
            {
                WeatherField snapshot = local.Field;
                float worldZ = ((z + 0.5f) / size * 2f - 1f) * half;
                int rowOffset = z * size * 4;
                for (int x = 0; x < size; x++)
                {
                    float worldX = ((x + 0.5f) / size * 2f - 1f) * half;
                    WeatherPoint p = snapshot.Sample(worldX, worldZ);
                    float snow = SnowAt(p);
                    if (areaMean) p = AreaMean(snapshot, worldX, worldZ, third, p, ref snow);

                    float visualTop = Math.Max(p.LowTop, p.DeckTop) + p.BaseVariation;
                    if (p.BackgroundCover > 0f || p.CellShape > 0f)
                    {
                        float maxTop = Math.Max(visualTop + BillowRise, p.DeckTop * 1.22f + 600f);
                        if (maxTop > local.MaxTop) local.MaxTop = maxTop;
                    }
                    int i = rowOffset + x * 4;

                    Word(visualTop / VolumeTop, out pixels[i + 3], out pixels[i + 1]);
                    pixels[i] = Byte(p.BackgroundCover);
                    pixels[i + 2] = Byte(p.CellShape);
                    profiles[i] = Byte(snow);
                    Word(p.CloudBase / BaseRange, out profiles[i + 2], out profiles[i + 1]);
                    profiles[i + 3] = Byte(p.RainRate / 100f);
                    float rainByte = profiles[i + 3] / 255f;
                    if (rainByte > local.MaxRain) local.MaxRain = rainByte;
                }
                return local;
            },
            local =>
            {
                lock (mergeLock)
                {
                    if (local.MaxTop > result.Top) result.Top = local.MaxTop;
                    if (local.MaxRain > result.RainMaximum) result.RainMaximum = local.MaxRain;
                }
            });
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

/// <summary>
/// Keeps cloud shape and cloud light in 3D textures around the camera and redraws a few slices a frame as it moves, so
/// drawing clouds costs less GPU time.
/// </summary>
internal sealed class CloudCache : IDisposable
{
    private const int Volumes = 4, Across = 256, BillowSize = 128;
    private static readonly int[] BaseSlices = { 96, 80, 64, 48 };
    private readonly int[] slices = new int[Volumes];
    private static readonly int[] FlightShapeCap = { 6, 3, 2, 1 }, FlightLightCap = { 4, 2, 1, 1 };
    private static readonly int[] WeatherShapeCap = { 16, 14, 12, 10 }, WeatherLightCap = { 10, 8, 8, 6 };
    private static readonly int[] CutBurstShape = { 96, 80, 32, 24 }, CutBurstLight = { 48, 40, 24, 16 };
    private static readonly Vector4 Spans = new Vector4(24000f, 72000f, 216000f, 648000f);
    private static readonly int[] ShapeIds = { Shader.PropertyToID("_CloudCache0"), Shader.PropertyToID("_CloudCache1"), Shader.PropertyToID("_CloudCache2"), Shader.PropertyToID("_CloudCache3") };
    private static readonly int[] LightIds = { Shader.PropertyToID("_CloudLight0"), Shader.PropertyToID("_CloudLight1"), Shader.PropertyToID("_CloudLight2"), Shader.PropertyToID("_CloudLight3") };
    private static readonly int SpanId = Shader.PropertyToID("_CloudCacheSpan");
    private static readonly int CentreId = Shader.PropertyToID("_CloudCacheCentre");
    private static readonly int CacheYId = Shader.PropertyToID("_CloudCacheY");
    private static readonly int BakeId = Shader.PropertyToID("_CacheBake");
    private static readonly int BillowId = Shader.PropertyToID("_CloudBillowTex"), BillowSliceId = Shader.PropertyToID("_BillowSlice");

    private static readonly int ClearId = Shader.PropertyToID("_CloudClear"), ClearLayersId = Shader.PropertyToID("_CloudClearLayers");
    private static readonly int ClearSourceId = Shader.PropertyToID("_ClearSource"), ClearBakeId = Shader.PropertyToID("_ClearBake");

    private readonly RenderTexture[] shape = new RenderTexture[Volumes], light = new RenderTexture[Volumes];
    private readonly int[] shapeNext = new int[Volumes], lightNext = new int[Volumes];
    private readonly int[] shapeOwed = new int[Volumes], lightOwed = new int[Volumes];
    private readonly float[] moveAccum = new float[Volumes];
    private readonly bool[] cutPending = new bool[Volumes];
    private readonly bool[] weatherPending = new bool[Volumes];
    private readonly bool[][] shapeZeroed = new bool[Volumes][], lightZeroed = new bool[Volumes][];
    private readonly bool[] shapeDrawn = new bool[Volumes], sweepDone = new bool[Volumes];
    private RenderTexture billows, clearMap, clearA, clearB;
    private CommandBuffer cmd;
    private Vector3 centre, lastBakeCentre, lastSunDir = Vector3.up;
    private float lastTapeOffset, lastHeroSig, cacheSpan = CloudCacheAltitude.FullSpan;
    private int lastBlastRev = -1;
    private Material passOwner;
    private int shapePass = -1, lightPass = -1, billowPass = -1, clearPass = -1;
    private int allocatedStartLevel = -1;
    private float nextAllocateAttempt;
    private bool valid;

    // Bytes held by the four RG16 shape and four RG16 light volumes and the billow noise; reported with the rest of the cloud renderer's targets.
    internal long VramBytes { get; private set; }

    // The last Bake drew into a volume: what the march reads is changing.
    internal bool Drew { get; private set; }

    internal void Invalidate()
    {
        valid = false;
        Drew = false;
        cacheSpan = CloudCacheAltitude.FullSpan;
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
        float tapeOffset, int blastRevision, float heroSignature, Vector2 altitudeBounds, Vector2 heroBounds, float fog)
    {
        Drew = false;
        if (march == null) return;
        if (!ReferenceEquals(march, passOwner))
        {
            passOwner = march;
            shapePass = march.FindPass("CloudCacheShape");
            lightPass = march.FindPass("CloudCacheLight");
            billowPass = march.FindPass("CloudNoiseBake");
            clearPass = march.FindPass("CloudCacheClear");
            Free(ref billows);
        }
        if (shapePass < 0 || lightPass < 0 || billowPass < 0 || !Ensure() || !EnsureBillows(march)) return;
        bool whole = rebuild || !valid || (cameraGlobal - centre).sqrMagnitude > 1200f * 1200f;
        float moved = valid ? (cameraGlobal - lastBakeCentre).magnitude : 0f;
        bool sunTurned = valid && Vector3.Dot(sunDirection, lastSunDir) < 0.99996f;
        bool weatherChanged = valid && (Mathf.Abs(tapeOffset - lastTapeOffset) > 32f ||
            blastRevision != lastBlastRev || Mathf.Abs(heroSignature - lastHeroSig) > 0.012f);

        float minY = heroBounds.y > heroBounds.x ? Mathf.Min(altitudeBounds.x, heroBounds.x) : altitudeBounds.x;
        float rawMaxY = heroBounds.y > heroBounds.x ? Mathf.Max(altitudeBounds.y, heroBounds.y) : altitudeBounds.y;
        if (fog > 0.005f) { minY = Mathf.Min(minY, -30f); rawMaxY = Mathf.Max(rawMaxY, 360f); }
        float nextSpan = CloudCacheAltitude.ResolveSpan(cacheSpan, rawMaxY, whole);
        bool spanChanged = Mathf.Abs(nextSpan - cacheSpan) > 1f;
        if (spanChanged)
        {
            cacheSpan = nextSpan;
            whole = true;
        }
        // Nothing changed and no cascade owes work: skip shader global uploads and the command buffer pass.
        if (!whole && !weatherChanged && !sunTurned && moved <= 0f)
        {
            bool idle = true;
            for (int c = 0; c < Volumes; c++)
            {
                if (shapeOwed[c] != 0 || lightOwed[c] != 0 || cutPending[c] || weatherPending[c])
                {
                    idle = false;
                    break;
                }
            }
            if (idle) return;
        }
        minY -= 300f;
        float maxY = rawMaxY + 300f;

        if (whole)
        {
            centre = cameraGlobal;
            for (int c = 0; c < Volumes; c++)
            {
                cutPending[c] = true;
                weatherPending[c] = false;
                shapeOwed[c] = slices[c];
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
                    shapeOwed[c] = slices[c];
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
                    float texelStep = Spans[c] / Across * (c == 0 ? 1.25f : 0.65f);
                    if (moveAccum[c] >= texelStep)
                    {
                        shapeOwed[c] = slices[c];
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

        Shader.SetGlobalVector(SpanId, Spans);
        Shader.SetGlobalVector(CentreId, centre);
        Shader.SetGlobalVector(CacheYId, new Vector4(CloudCacheAltitude.FloorY, cacheSpan, CloudCacheAltitude.Power, 1f / cacheSpan));
        cmd.Clear();
        bool anyRecorded = false;
        for (int c = 0; c < Volumes; c++)
        {
            bool isCut = cutPending[c];
            bool wrapped = false;
            if (shapeOwed[c] > 0)
            {
                // Complete every overlapping slice in the same frame when the vertical ceiling changes so the new
                // _CloudCacheY mapping never reads stale slices from the old altitude span.
                int bakesLeft = spanChanged ? slices[c] : (isCut ? Math.Min(CutBurstShape[c], slices[c]) : (weatherPending[c] ? WeatherShapeCap[c] : (c == 0 && moved > 4f ? 8 : FlightShapeCap[c])));
                int clearsLeft = isCut ? slices[c] : 32;
                int depth = slices[c];
                while (shapeOwed[c] > 0 && bakesLeft > 0)
                {
                    int s = shapeNext[c];
                    wrapped |= s == depth - 1;
                    if (SliceOverlaps(s, depth, minY, maxY))
                    {
                        shapeZeroed[c][s] = false;
                        shapeNext[c] = Slice(march, shapePass, shape[c], Spans[c], s);
                        shapeOwed[c]--;
                        bakesLeft--;
                        anyRecorded = shapeDrawn[c] = true;
                    }
                    else
                    {
                        if (!shapeZeroed[c][s])
                        {
                            if (clearsLeft <= 0) break;
                            ClearSlice(shape[c], s);
                            shapeZeroed[c][s] = true;
                            clearsLeft--;
                            anyRecorded = shapeDrawn[c] = true;
                        }
                        shapeNext[c] = (s + 1) % depth;
                        shapeOwed[c]--;
                    }
                }
            }
            // A full pass over the slices, not every frame: what a flight draws anew lies in the rim no ray reads, and weather grows by less than the
            // map's one texel of slack a pass. After a cut nothing old is worth keeping.
            sweepDone[c] = shapeDrawn[c] && (isCut || wrapped || shapeOwed[c] == 0);
            if (sweepDone[c]) shapeDrawn[c] = false;
        }
        // The way to the sun leads through the wider volumes: after a cut the light waits until all of them hold the new weather,
        // or the clouds near by keep the shade of the old one for as long as the camera stands still.
        bool shaped = true;
        for (int c = 0; c < Volumes; c++) shaped &= shapeOwed[c] == 0;
        for (int c = 0; c < Volumes; c++)
        {
            bool isCut = cutPending[c];
            if (lightOwed[c] > 0 && (!isCut || shaped))
            {
                int depth = light[c].volumeDepth;
                int bakesLeft = spanChanged ? depth : (isCut ? Math.Min(CutBurstLight[c], depth) : (weatherPending[c] ? WeatherLightCap[c] : (c == 0 && moved > 4f ? 5 : FlightLightCap[c])));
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
        if (clearPass >= 0 && clearMap != null)
            for (int c = 0; c < Volumes; c++)
                if (sweepDone[c] || (c + 1 < Volumes && sweepDone[c + 1])) MeasureClear(march, c);
        if (anyRecorded) Graphics.ExecuteCommandBuffer(cmd);
        Drew = anyRecorded;
    }

    private void MeasureClear(Material march, int c)
    {
        CloudClearMap.RowsOf(c, slices[c], out int first, out int count);
        var rows = new Rect(0f, first * CloudClearMap.Tile, clearMap.width, count * CloudClearMap.Tile);
        for (int step = 0; step < 4; step++)
        {
            cmd.SetGlobalTexture(ClearSourceId, (step & 1) == 1 ? clearA : clearB);
            cmd.SetRenderTarget(step == 3 ? clearMap : step == 1 ? clearB : clearA);
            cmd.SetViewport(rows);
            cmd.SetGlobalVector(ClearBakeId, new Vector4(c, step, 0f, 0f));
            cmd.DrawProcedural(Matrix4x4.identity, march, clearPass, MeshTopology.Triangles, 3);
        }
    }

    private bool SliceOverlaps(int slice, int depth, float loY, float hiY)
    {
        CloudCacheAltitude.SliceBounds(slice, depth, CloudCacheAltitude.FloorY, cacheSpan, CloudCacheAltitude.Power, out float sLo, out float sHi);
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
        int startLevel = CloudCacheBudget.StartLevel(FxBus.Scales.RenderTargets);
        bool levelMatches = allocatedStartLevel == startLevel;
        if (levelMatches && shape[0] != null && shape[0].IsCreated() && light[Volumes - 1] != null && light[Volumes - 1].IsCreated()) return true;
        if (levelMatches && Time.unscaledTime < nextAllocateAttempt) return false;
        ReleaseVolumes();
        if (!SystemInfo.supports3DRenderTextures || !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RG16)) return false;
        // Start at full slice depth on Default and half depth on reduced/FAST RT budgets; if any 3D volume fails
        // (VRAM pressure or a driver limit), retry further reduced so clouds keep rendering instead of silently dropping out.
        for (int level = startLevel; level < 3; level++)
        {
            if (level > startLevel) ReleaseVolumes();
            bool ok = true;
            long bytes = (long)BillowSize * BillowSize * BillowSize * 4 * 8 / 7;
            int[] depths = new int[Volumes];
            for (int c = 0; c < Volumes; c++)
            {
                int d = Math.Max(8, BaseSlices[c] >> level);
                depths[c] = d;
                int ld = Math.Max(4, d >> 1);
                shape[c] = Volume(Across, d, "Boscali Cloud Shape " + c);
                light[c] = Volume(Across / 2, ld, "Boscali Cloud Light " + c);
                if (shape[c] == null || light[c] == null) { ok = false; break; }
                bytes += (long)Across * Across * d * 4 + (long)(Across / 2) * (Across / 2) * ld * 4;
            }
            if (!ok) continue;
            for (int c = 0; c < Volumes; c++)
            {
                slices[c] = depths[c];
                shapeZeroed[c] = new bool[depths[c]];
                lightZeroed[c] = new bool[light[c].volumeDepth];
                Shader.SetGlobalTexture(ShapeIds[c], shape[c]);
                Shader.SetGlobalTexture(LightIds[c], light[c]);
            }
            clearMap = ClearTarget("Boscali Cloud Clear"); clearA = ClearTarget("Boscali Cloud Clear A"); clearB = ClearTarget("Boscali Cloud Clear B");
            if (clearMap == null || clearA == null || clearB == null) FreeClear(); // the march then takes every step
            else bytes += 3L * clearMap.width * clearMap.height * 4;
            Shader.SetGlobalTexture(ClearId, clearMap);
            Shader.SetGlobalVector(ClearLayersId, clearMap == null ? Vector4.zero : new Vector4(CloudClearMap.Layers(depths[0]),
                CloudClearMap.Layers(depths[1]), CloudClearMap.Layers(depths[2]), CloudClearMap.Layers(depths[3])));
            cmd = new CommandBuffer { name = "Boscali Cloud Cache" };
            VramBytes = bytes;
            allocatedStartLevel = startLevel;
            nextAllocateAttempt = 0f;
            return true;
        }
        ReleaseVolumes();
        // Every level failed (VRAM/driver pressure): wait before trying 12 more 3D allocations rather than hitching every frame.
        nextAllocateAttempt = Time.unscaledTime + 2f;
        return false;
    }

    // The tileable noise the march carves billows with: drawn by the shader once, with the first clouds.
    private bool EnsureBillows(Material march)
    {
        if (billows != null && billows.IsCreated()) return true;
        Free(ref billows);
        billows = Volume(BillowSize, BillowSize, "Boscali Cloud Billows", RenderTextureFormat.ARGB32, true);
        if (billows == null) return false;
        cmd.Clear();
        for (int s = 0; s < BillowSize; s++)
        {
            cmd.SetRenderTarget(billows, 0, CubemapFace.Unknown, s);
            cmd.SetGlobalVector(BillowSliceId, new Vector4((s + 0.5f) / BillowSize, 1f / BillowSize, 0f, 0f));
            cmd.DrawProcedural(Matrix4x4.identity, march, billowPass, MeshTopology.Triangles, 3);
        }
        cmd.GenerateMips(billows);
        Graphics.ExecuteCommandBuffer(cmd);
        Shader.SetGlobalTexture(BillowId, billows);
        return true;
    }

    private static RenderTexture Volume(int across, int slices, string name, RenderTextureFormat format = RenderTextureFormat.RG16, bool mips = false)
    {
        var texture = new RenderTexture(across, across, 0, format, RenderTextureReadWrite.Linear)
        {
            name = name, dimension = TextureDimension.Tex3D, volumeDepth = slices, filterMode = FilterMode.Bilinear,
            useMipMap = mips, autoGenerateMips = false,
            wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Repeat, wrapModeW = TextureWrapMode.Clamp,
            hideFlags = HideFlags.DontSave,
        };
        if (texture.Create() && texture.IsCreated()) return texture;
        texture.Release();
        UnityEngine.Object.Destroy(texture);
        return null;
    }

    private static RenderTexture ClearTarget(string name)
    {
        var texture = new RenderTexture(CloudClearMap.Tile * CloudClearMap.TilesAcross, CloudClearMap.Tile * CloudClearMap.Rows, 0,
            RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear) { name = name, filterMode = FilterMode.Point, hideFlags = HideFlags.DontSave };
        if (texture.Create()) return texture;
        UnityEngine.Object.Destroy(texture);
        return null;
    }

    private void FreeClear()
    {
        Free(ref clearMap); Free(ref clearA); Free(ref clearB);
        Shader.SetGlobalVector(ClearLayersId, Vector4.zero);
    }

    private void ReleaseVolumes()
    {
        FreeClear();
        for (int c = 0; c < Volumes; c++)
        {
            Free(ref shape[c]); Free(ref light[c]);
            shapeZeroed[c] = null;
            lightZeroed[c] = null;
            shapeNext[c] = lightNext[c] = shapeOwed[c] = lightOwed[c] = 0;
            moveAccum[c] = 0f;
            cutPending[c] = false;
            weatherPending[c] = false;
            slices[c] = 0;
        }
        if (cmd != null) { cmd.Release(); cmd = null; }
        VramBytes = 0;
        allocatedStartLevel = -1;
        valid = false;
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
            slices[c] = 0;
        }
        Free(ref billows);
        FreeClear();
        if (cmd != null) { cmd.Release(); cmd = null; }
        VramBytes = 0;
        allocatedStartLevel = -1;
        nextAllocateAttempt = 0f;
        passOwner = null;
        shapePass = lightPass = billowPass = clearPass = -1;
        lastBlastRev = -1;
        lastTapeOffset = lastHeroSig = 0f;
        cacheSpan = CloudCacheAltitude.FullSpan;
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
