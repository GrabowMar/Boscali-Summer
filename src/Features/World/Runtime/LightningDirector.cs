using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.World.Domain;
using BoscaliSummer.Features.World.Visuals;

namespace BoscaliSummer.Features.World.Runtime;

/// <summary>
/// Shows storm lightning on each player's own screen: works out strikes from the shared weather and mission time,
/// draws forked CG and CC/anvil-crawler bolts in a single pooled dynamic ribbon mesh, drives transient shadowless
/// world illumination, feeds sheet &amp; distant horizon heat lightning to the cloud shader, and queues delayed thunder.
/// </summary>
internal sealed class LightningDirector : IClientEffect
{
    private const int Slots = 4;
    private const int MaxBoltQuads = Slots * (LightningBoltMath.MaxSegmentsPerBolt + 2);
    private const int MaxVertices = MaxBoltQuads * 4;
    private const int MaxIndices = MaxBoltQuads * 6;
    private const MeshUpdateFlags FastMeshFlags =
        MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontResetBoneBounds | MeshUpdateFlags.DontNotifyMeshUsers;

    private static readonly int IntensityId = Shader.PropertyToID("_Intensity");
    private static readonly Color WorldFlashColour = new Color(0.74f, 0.85f, 1f);
    private static Texture2D sharedBoltAtlas;

    // Dual-region 128x128 atlas UV bounds:
    // - Left region [0.06..0.42] x [0..1]: ionized bolt core + plasma sheath + corona ribbon
    // - Right region [0.515..0.985] x [0.265..0.735]: isotropic 64x64 circular radial glow (zero rectangular edges)
    private const float RibbonU0 = 0.12f, RibbonU1 = 0.36f;
    private const float HaloU0 = 0.515f, HaloU1 = 0.985f;
    private const float HaloV0 = 0.265f, HaloV1 = 0.735f;

    private sealed class ActiveStrike
    {
        internal LightningEvent Event;
        internal LightningKind Kind;
        internal bool Valid;
        internal byte BuiltTier;
        internal int SegmentCount;
        internal float TopOx, TopY, TopOz;
        internal float BotOx, BotY, BotOz;
        internal readonly LightningSegment[] Segments = new LightningSegment[LightningBoltMath.MaxSegmentsPerBolt];
    }

    private readonly ActiveStrike[] strikes = new ActiveStrike[Slots];
    // Field name 'thunder' is reflected by BoscaliSummer.SimHooks AudioSystemProbe — do not rename.
    private readonly ThunderSoundscape thunder = new ThunderSoundscape();
    private readonly WeatherField slotField = new WeatherField(128, 128);
    private readonly StormCell[] slotCells = new StormCell[StormLattice.EnumerateCap + Superstructures.MaxStorms];
    private readonly CloudDynamicLight[] sheetLightScratch = new CloudDynamicLight[2];

    // Preallocated single-mesh batch buffers (zero per-frame GC, 1 draw call for all active bolts & halos).
    private readonly Vector3[] meshVerts = new Vector3[MaxVertices];
    private readonly Vector2[] meshUvs = new Vector2[MaxVertices];
    private readonly Color32[] meshColors = new Color32[MaxVertices];
    private readonly int[] meshIndices = new int[MaxIndices];
    private bool indicesBuilt;

    private int slotCellCount;
    private int cachedSlot = -1;
    private WeatherKey builtKey;
    private float builtHalfX, builtHalfZ;
    private WeatherKey key;
    private float previousTime = -1f;

    private GameObject root;
    private Mesh boltMesh;
    private MeshFilter boltFilter;
    private MeshRenderer boltRenderer;
    private Material boltMaterial;
    private Light worldFlashLight;
    private int lastUploadedQuadCount = -1;
    private int lastSheetCount;

    public string EffectId => "lightning";

    internal SkyPhenomena Phenomena;
    internal float FlashNow { get; private set; }
    internal Vector4 FlashA { get; private set; }
    internal Vector4 FlashB { get; private set; }
    internal int Strikes { get; private set; }

    internal LightningDirector()
    {
        for (int i = 0; i < Slots; i++) strikes[i] = new ActiveStrike();
    }

    public void ReleaseFx() => Reset();

    public void DescribeFx(IDictionary<string, object> state)
    {
        state["fx.lightning.strikes"] = Strikes;
        state["fx.lightning.active"] = (FlashA.w > 0f ? 1 : 0) + (FlashB.w > 0f ? 1 : 0);
        state["fx.lightning.queuedThunder"] = thunder.Queued;
        state["fx.lightning.voices"] = thunder.Playing;
        state["fx.lightning.sheets"] = lastSheetCount;
    }

    /// <summary>
    /// Copies active in-cloud sheet &amp; distant horizon heat lightning lights into <paramref name="dest"/> (zero GC)
    /// for <c>WeatherVolumeDressing</c> -&gt; <c>CloudDynamicLights</c>.
    /// </summary>
    internal int FillSheetLights(CloudDynamicLight[] dest, int maxCount)
    {
        if (dest == null || maxCount <= 0 || lastSheetCount <= 0) return 0;
        int n = Mathf.Min(Mathf.Min(lastSheetCount, dest.Length), maxCount);
        for (int i = 0; i < n; i++) dest[i] = sheetLightScratch[i];
        return n;
    }

    internal void Tick(WeatherField field, float missionTime, GlobalPosition observer,
        Camera camera, bool reducedFlashes, bool audioEnabled, bool cockpit)
    {
        if (Application.isBatchMode || field == null || !field.IsBuilt || camera == null) { Reset(); return; }

        ref readonly VisualProfile profile = ref FxBus.Profile;
        byte tier = reducedFlashes || profile.ReducedFlashes ? (byte)0 : profile.LightningTier;
        bool visualsOn = tier > 0 && !reducedFlashes && !profile.ReducedFlashes;

        Vector3 observerGlobal = new Vector3(observer.x, observer.y, observer.z);
        bool fieldHasStormPotential = !field.Lattice.NoStorms || field.SetStormCount > 0 || field.SuperstructureCount > 0;
        // Proactively prewarm bolt mesh, atlas texture, material & disabled flash light BEFORE the first strike lands
        // so the initial storm bolt incurs zero shader/buffer/light creation spike.
        if (visualsOn && fieldHasStormPotential && root == null)
            EnsureMeshHost(tier >= 2);

        bool discontinuity = key == null || !field.Key.SameTape(key) || previousTime < 0f ||
            missionTime < previousTime || missionTime - previousTime > 2.5f;
        if (discontinuity)
        {
            ClearEvents();
            key = field.Key;
            previousTime = missionTime;
        }
        else if (missionTime > previousTime)
        {
            if (fieldHasStormPotential)
            {
                int firstSlot = Mathf.Max(0, Mathf.FloorToInt(previousTime / StormLightning.SlotSeconds));
                int lastSlot = Mathf.FloorToInt(missionTime / StormLightning.SlotSeconds);
                for (int slot = firstSlot; slot <= lastSlot; slot++)
                {
                    if (cachedSlot != slot)
                    {
                        if (field.Key.Dynamic || !ReferenceEquals(builtKey, field.Key) || builtHalfX != field.HalfX || builtHalfZ != field.HalfZ)
                        {
                            slotField.Build(field.Key, slot * StormLightning.SlotSeconds, field.HalfX, field.HalfZ, field.HourOfDay, moving: field.Key.Dynamic);
                            builtKey = field.Key; builtHalfX = field.HalfX; builtHalfZ = field.HalfZ;
                        }

                        slotCellCount = 0;
                        if (!slotField.Lattice.NoStorms)
                        {
                            slotField.Frame.ToTape(observerGlobal.x, observerGlobal.z, out float qx, out float qz);
                            slotCellCount = StormLattice.Enumerate(slotField.Lattice, qx, qz, StormLattice.EnumerateRange, slotCells, StormLattice.EnumerateCap);
                        }
                        for (int i = 0; i < slotField.SetStormCount; i++) slotCells[slotCellCount++] = slotField.SetStormAt(i);
                        cachedSlot = slot;
                    }

                    int totalSources = slotCellCount + slotField.SuperstructureCount;
                    for (int source = 0; source < totalSources; source++)
                    {
                        LightningEvent strike;
                        bool has = source < slotCellCount
                            ? StormLightning.TryCell(slotCells[source], slotField.Frame, slot, out strike)
                            : StormLightning.TryHero(slotField.SuperstructureAt(source - slotCellCount), slotField.Key.LayoutSeed, slot, out strike);
                        if (!has || strike.Time <= previousTime || strike.Time > missionTime) continue;

                        float dx = strike.X - observerGlobal.x;
                        float dy = strike.Y - observerGlobal.y;
                        float dz = strike.Z - observerGlobal.z;
                        float distance = Mathf.Sqrt(dx * dx + dy * dy + dz * dz);
                        if (distance > 180000f) continue;

                        int free = -1;
                        for (int i = 0; i < Slots && free < 0; i++)
                            if (!strikes[i].Valid || missionTime - strikes[i].Event.Time > LightningBoltMath.BoltLifetimeSeconds) free = i;
                        if (free < 0) continue;

                        ActiveStrike slotObj = strikes[free];
                        slotObj.Event = strike;
                        slotObj.Kind = LightningBoltMath.Classify(in strike, tier);
                        slotObj.Valid = true;
                        slotObj.BuiltTier = tier;
                        slotObj.SegmentCount = visualsOn && slotObj.Kind != LightningKind.SheetFlash
                            ? LightningBoltMath.BuildBoltGeometry(in strike, slotObj.Kind, tier, slotObj.Segments,
                                out slotObj.TopOx, out slotObj.TopY, out slotObj.TopOz,
                                out slotObj.BotOx, out slotObj.BotY, out slotObj.BotOz)
                            : 0;
                        Strikes++;

                        if (visualsOn && tier >= 2 && slotObj.Kind == LightningKind.CloudToGround && distance < 8000f)
                        {
                            Vector3 impactLocal = new GlobalPosition(strike.X + slotObj.BotOx, slotObj.BotY, strike.Z + slotObj.BotOz).ToLocalPosition();
                            if (!FxFrame.ShouldCull(impactLocal, 8000f, checkBehind: true, behindMarginM: 600f))
                                ParticleFx.Spawn("wx-lightning-strike", impactLocal, Quaternion.identity);
                        }
                        if (visualsOn) Phenomena?.Strike(observerGlobal, strike);
                        if (audioEnabled && distance <= ThunderSoundscape.MaxDistance)
                        {
                            float invDist = distance > 1f ? 1f / distance : 0f;
                            float pan = Vector3.Dot(new Vector3(dx * invDist, dy * invDist, dz * invDist), camera.transform.right);
                            thunder.Enqueue(strike.Time + LightningMath.ThunderDelay(distance), distance, strike.Seed, pan);
                        }
                    }
                }
            }
            previousTime = missionTime;
        }

        FlashA = FlashB = Vector4.zero;
        lastSheetCount = 0;

        float pixelAngle = 2f * Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad) / Mathf.Max(1, camera.pixelHeight);
        Vector3 camLocal = camera.transform.position;
        Vector3 camRight = camera.transform.right;
        Vector3 camUp = camera.transform.up;
        Vector3 worldOffset = new Vector3(observerGlobal.x - camLocal.x, observerGlobal.y - camLocal.y, observerGlobal.z - camLocal.z);

        LevelInfo level = LevelInfo.i;
        float sunHeight = level != null && level.sun != null ? -level.sun.transform.forward.y : 1f;
        bool wantWorldFlash = visualsOn && tier >= 2;
        float worldFlashScale = tier >= 3 ? 0.92f : 0.56f;
        bool wantSheetLights = visualsOn && tier >= 2 && profile.CloudDynLightCap > 0;
        float bestWorldFlash = 0f;
        Vector3 bestWorldFlashDir = Vector3.down;

        int quadCount = 0;
        for (int i = 0; i < strikes.Length; i++)
        {
            ActiveStrike active = strikes[i];
            if (!active.Valid) continue;

            float age = missionTime - active.Event.Time;
            float maxLife = LightningBoltMath.LifetimeOf(active.Kind);
            if (age > maxLife || age < 0f)
            {
                active.Valid = false;
                continue;
            }

            if (!visualsOn) continue;

            LightningPulse pulse = LightningBoltMath.EvaluatePulse(age, active.Event.Seed, active.Kind);
            if (pulse.SheetGain <= 0.01f && pulse.CoreGain <= 0.01f) continue;

            bool ground = active.Kind == LightningKind.CloudToGround;
            var flash = new Vector4(active.Event.X, ground ? active.Event.Base : active.Event.Y, active.Event.Z, pulse.SheetGain);
            if (pulse.SheetGain > FlashA.w)
            {
                if (tier >= 2) FlashB = FlashA;
                FlashA = flash;
            }
            else if (tier >= 2 && pulse.SheetGain > FlashB.w)
            {
                FlashB = flash;
            }

            float dx = active.Event.X - observerGlobal.x;
            float dy = (ground ? active.Event.Base : active.Event.Y) - observerGlobal.y;
            float dz = active.Event.Z - observerGlobal.z;
            float dist = Mathf.Sqrt(dx * dx + dy * dy + dz * dz);

            // Export in-cloud sheet & distant horizon heat lightning to CloudDynamicLights
            // (nearby strikes < 9 km always light surrounding cloud cells even for CG bolts on Balanced+)
            if (wantSheetLights && lastSheetCount < sheetLightScratch.Length &&
                (active.Kind != LightningKind.CloudToGround || tier >= 4 || dist < 9000f) &&
                LightningBoltMath.TryBuildSheetLight(in active.Event, active.Kind, pulse.SheetGain,
                    observerGlobal.x, observerGlobal.y, observerGlobal.z, sunHeight, out CloudDynamicLight sheetLight))
            {
                sheetLightScratch[lastSheetCount++] = sheetLight;
            }

            // Compute strongest nearby transient directional world flash
            if (wantWorldFlash && pulse.WorldFlashGain > 0.02f)
            {
                float wf = LightningBoltMath.WorldFlashIntensity(dist, pulse.WorldFlashGain, sunHeight, ground);
                if (wf > bestWorldFlash)
                {
                    bestWorldFlash = wf;
                    Vector3 fromStrike = new Vector3(-dx, -Mathf.Max(350f, dy), -dz);
                    bestWorldFlashDir = fromStrike.sqrMagnitude > 1f ? fromStrike.normalized : Vector3.down;
                }
            }

            // Rebuild geometry lazily if user slid visual tier up mid-strike
            if (active.Kind != LightningKind.SheetFlash && active.BuiltTier != tier)
            {
                active.BuiltTier = tier;
                active.SegmentCount = LightningBoltMath.BuildBoltGeometry(in active.Event, active.Kind, tier, active.Segments,
                    out active.TopOx, out active.TopY, out active.TopOz,
                    out active.BotOx, out active.BotY, out active.BotOz);
            }

            if (active.SegmentCount <= 0 || pulse.CoreGain <= 0.015f) continue;

            // Visibility fade when high above a ground bolt; CC crawlers stay fully visible at any altitude!
            float visibility = 1f;
            if (ground && observerGlobal.y > active.Event.Base)
            {
                float aboveBase = observerGlobal.y - active.Event.Base;
                // Keep ground bolts visible through gaps/near edges up to ~2.5 km above cloud base
                visibility = 1f - Scalar.SmoothStep(400f, 2600f, aboveBase);
            }
            if (visibility <= 0.03f) continue;

            float metresPerPixel = dist * pixelAngle;
            AppendBoltToMesh(active, in pulse, visibility, metresPerPixel, worldOffset, camLocal, camRight, camUp, tier, ref quadCount);
        }

        FlashNow = Mathf.Max(FlashA.w, FlashB.w);
        FlushBoltMesh(quadCount, camLocal);
        UpdateWorldFlashLight(bestWorldFlash * worldFlashScale, bestWorldFlashDir);
        thunder.Tick(missionTime, audioEnabled, cockpit);
    }

    private void AppendBoltToMesh(
        ActiveStrike active,
        in LightningPulse pulse,
        float visibility,
        float metresPerPixel,
        Vector3 worldOffset,
        Vector3 camLocal,
        Vector3 camRight,
        Vector3 camUp,
        byte tier,
        ref int quadCount)
    {
        float originX = active.Event.X - worldOffset.x;
        float originZ = active.Event.Z - worldOffset.z;
        float originYOffset = -worldOffset.y;

        // Clamp ribbon half-width so distant 15-40 km bolts remain crisp & photographic instead of fat beams.
        float baseHalfWidth = Mathf.Clamp(Mathf.Max(3.6f, metresPerPixel * 1.40f) * 2.85f * pulse.WidthScale, 6f, 64f);
        float alphaGain = Mathf.Clamp01(pulse.CoreGain * visibility);

        // White-hot return stroke shifts toward ionized cyan-violet during afterglow
        float cool = pulse.Afterglow01;
        float coreR = Mathf.Lerp(1.00f, 0.56f, cool);
        float coreG = Mathf.Lerp(0.98f, 0.66f, cool);
        float coreB = 1.00f;

        int segCount = active.SegmentCount;
        LightningSegment[] segs = active.Segments;

        for (int s = 0; s < segCount && quadCount < MaxBoltQuads; s++)
        {
            LightningSegment seg = segs[s];
            if (seg.RevealStart > pulse.Reveal01) continue;

            float tipFrac = seg.RevealEnd <= pulse.Reveal01
                ? 1f
                : Mathf.Clamp01((pulse.Reveal01 - seg.RevealStart) / Mathf.Max(0.001f, seg.RevealEnd - seg.RevealStart));

            Vector3 a = new Vector3(originX + seg.Ax, seg.Ay + originYOffset, originZ + seg.Az);
            Vector3 b = new Vector3(originX + seg.Bx, seg.By + originYOffset, originZ + seg.Bz);
            if (tipFrac < 0.999f) b = Vector3.Lerp(a, b, tipFrac);

            Vector3 dir = b - a;
            float lenSq = dir.sqrMagnitude;
            if (lenSq < 1e-4f) continue;

            Vector3 mid = (a + b) * 0.5f;
            Vector3 toCam = camLocal - mid;
            Vector3 side = Vector3.Cross(dir, toCam);
            float sideLenSq = side.sqrMagnitude;
            if (sideLenSq < 1e-6f) side = camRight;
            else side *= 1f / Mathf.Sqrt(sideLenSq);

            float halfW = baseHalfWidth * seg.WidthScale;
            // Extend endcaps slightly so joints never show hairline cracks at sharp kinks
            Vector3 pad = dir * (halfW * 0.12f / Mathf.Sqrt(lenSq));
            Vector3 pa = a - pad;
            Vector3 pb = b + pad;
            Vector3 off = side * halfW;

            float segAlpha = alphaGain * seg.BrightScale;
            if (seg.Depth > 0) segAlpha *= Mathf.Pow(alphaGain, 0.35f);
            byte rB = (byte)(Mathf.Clamp01(coreR) * 255f);
            byte gB = (byte)(Mathf.Clamp01(coreG) * 255f);
            byte bB = (byte)(Mathf.Clamp01(coreB) * 255f);
            byte aB = (byte)(Mathf.Clamp01(segAlpha) * 255f);
            var col = new Color32(rB, gB, bB, aB);

            int v = quadCount * 4;
            meshVerts[v] = pa - off;
            meshVerts[v + 1] = pa + off;
            meshVerts[v + 2] = pb + off;
            meshVerts[v + 3] = pb - off;
            meshUvs[v] = new Vector2(RibbonU0, 0f);
            meshUvs[v + 1] = new Vector2(RibbonU0, 1f);
            meshUvs[v + 2] = new Vector2(RibbonU1, 1f);
            meshUvs[v + 3] = new Vector2(RibbonU1, 0f);
            meshColors[v] = meshColors[v + 1] = meshColors[v + 2] = meshColors[v + 3] = col;
            quadCount++;
        }

        // Cloud-exit & ground-impact circular ionized corona billboards (High+ tiers, right atlas region, same 1 draw call).
        if (tier >= 3 && pulse.HaloGain > 0.08f && pulse.Reveal01 > 0.95f && quadCount + 2 <= MaxBoltQuads)
        {
            float exitRadius = Mathf.Clamp(baseHalfWidth * 3.1f, 55f, 210f);
            Vector3 exitPos = new Vector3(originX + active.TopOx, active.TopY + originYOffset, originZ + active.TopOz);
            AppendGlowQuad(exitPos, camRight, camUp, exitRadius,
                new Color32(155, 200, 255, (byte)(Mathf.Clamp01(pulse.HaloGain * visibility * 0.28f) * 255f)), ref quadCount);

            if (active.Kind == LightningKind.CloudToGround)
            {
                float hitRadius = Mathf.Clamp(baseHalfWidth * 1.9f, 24f, 84f);
                Vector3 hitPos = new Vector3(originX + active.BotOx, active.BotY + originYOffset + 10f, originZ + active.BotOz);
                AppendGlowQuad(hitPos, camRight, camUp, hitRadius,
                    new Color32(235, 245, 255, (byte)(Mathf.Clamp01(pulse.CoreGain * visibility * 0.42f) * 255f)), ref quadCount);
            }
        }
    }

    private void AppendGlowQuad(Vector3 center, Vector3 right, Vector3 up, float radius, Color32 col, ref int quadCount)
    {
        Vector3 rx = right * radius;
        Vector3 uy = up * radius;
        int v = quadCount * 4;
        meshVerts[v] = center - rx - uy;
        meshVerts[v + 1] = center + rx - uy;
        meshVerts[v + 2] = center + rx + uy;
        meshVerts[v + 3] = center - rx + uy;
        // Sample the isotropic 64x64 circular radial glow sub-region (zero rectangular edge artifacts).
        meshUvs[v] = new Vector2(HaloU0, HaloV0);
        meshUvs[v + 1] = new Vector2(HaloU1, HaloV0);
        meshUvs[v + 2] = new Vector2(HaloU1, HaloV1);
        meshUvs[v + 3] = new Vector2(HaloU0, HaloV1);
        meshColors[v] = meshColors[v + 1] = meshColors[v + 2] = meshColors[v + 3] = col;
        quadCount++;
    }

    private void FlushBoltMesh(int quadCount, Vector3 camLocal)
    {
        if (quadCount <= 0)
        {
            if (boltRenderer != null && boltRenderer.enabled) boltRenderer.enabled = false;
            return;
        }
        if (!EnsureMeshHost(false)) return;

        int vertCount = quadCount * 4;
        int idxCount = quadCount * 6;
        // Unity refuses fewer vertices than the old triangles point at, and then keeps the last strike's bolt.
        if (quadCount < lastUploadedQuadCount) boltMesh.Clear(true);
        boltMesh.SetVertices(meshVerts, 0, vertCount, FastMeshFlags);
        boltMesh.SetUVs(0, meshUvs, 0, vertCount, FastMeshFlags);
        boltMesh.SetColors(meshColors, 0, vertCount, FastMeshFlags);
        if (quadCount != lastUploadedQuadCount)
        {
            boltMesh.SetIndices(meshIndices, 0, idxCount, MeshTopology.Triangles, 0, calculateBounds: false);
            lastUploadedQuadCount = quadCount;
        }
        // Keep bounds centred on camera so frustum culling never drops distant 40 km bolts
        boltMesh.bounds = new Bounds(camLocal, new Vector3(400000f, 100000f, 400000f));
        if (!boltRenderer.enabled) boltRenderer.enabled = true;
    }

    private void UpdateWorldFlashLight(float intensity01, Vector3 direction)
    {
        if (intensity01 <= 0.01f)
        {
            if (worldFlashLight != null && worldFlashLight.enabled) worldFlashLight.enabled = false;
            return;
        }
        if (!EnsureMeshHost(true) || worldFlashLight == null) return;
        worldFlashLight.transform.rotation = Quaternion.LookRotation(direction, Vector3.up);
        worldFlashLight.intensity = Mathf.Clamp(intensity01, 0f, 0.95f);
        if (!worldFlashLight.enabled) worldFlashLight.enabled = true;
    }

    private bool EnsureMeshHost(bool wantFlashLight)
    {
        if (root != null && boltMesh != null && boltRenderer != null)
        {
            if (wantFlashLight && worldFlashLight == null) EnsureWorldFlashLight();
            return true;
        }
        Shader shader = CanopyShaderBundle.GetSkyGlowShader();
        if (shader == null) shader = Shader.Find("Sprites/Default");
        if (shader == null || !shader.isSupported) return false;

        if (!indicesBuilt)
        {
            for (int q = 0; q < MaxBoltQuads; q++)
            {
                int v = q * 4;
                int t = q * 6;
                meshIndices[t] = v;
                meshIndices[t + 1] = v + 1;
                meshIndices[t + 2] = v + 2;
                meshIndices[t + 3] = v;
                meshIndices[t + 4] = v + 2;
                meshIndices[t + 5] = v + 3;
            }
            indicesBuilt = true;
        }

        if (sharedBoltAtlas == null) sharedBoltAtlas = BoltAtlasTexture();

        root = new GameObject("BoscaliStormBolts") { hideFlags = HideFlags.DontSave };
        boltMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave, renderQueue = 2998 };
        boltMaterial.SetTexture(ShaderIds.MainTex, sharedBoltAtlas);
        if (boltMaterial.HasProperty(IntensityId)) boltMaterial.SetFloat(IntensityId, 5.2f);
        if (boltMaterial.HasProperty(ShaderIds.Color)) boltMaterial.SetColor(ShaderIds.Color, new Color(4.5f, 4.5f, 4.5f, 1f));

        boltMesh = new Mesh { name = "BoscaliStormBoltBatch", hideFlags = HideFlags.HideAndDontSave };
        boltMesh.MarkDynamic();
        // Pre-warm dynamic GPU vertex/index buffers once with 1 degenerate quad so the first strike incurs zero alloc spike.
        boltMesh.SetVertices(meshVerts, 0, 4, FastMeshFlags);
        boltMesh.SetUVs(0, meshUvs, 0, 4, FastMeshFlags);
        boltMesh.SetColors(meshColors, 0, 4, FastMeshFlags);
        boltMesh.SetIndices(meshIndices, 0, 6, MeshTopology.Triangles, 0, calculateBounds: false);
        lastUploadedQuadCount = 1;

        boltFilter = root.AddComponent<MeshFilter>();
        boltFilter.sharedMesh = boltMesh;
        boltRenderer = root.AddComponent<MeshRenderer>();
        boltRenderer.sharedMaterial = boltMaterial;
        boltRenderer.shadowCastingMode = ShadowCastingMode.Off;
        boltRenderer.receiveShadows = false;
        boltRenderer.lightProbeUsage = LightProbeUsage.Off;
        boltRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        boltRenderer.enabled = false;

        if (wantFlashLight) EnsureWorldFlashLight();
        return true;
    }

    private void EnsureWorldFlashLight()
    {
        if (root == null || worldFlashLight != null) return;
        var lightGo = new GameObject("BoscaliStormWorldFlash");
        lightGo.transform.SetParent(root.transform, false);
        worldFlashLight = lightGo.AddComponent<Light>();
        worldFlashLight.type = LightType.Directional;
        worldFlashLight.color = WorldFlashColour;
        worldFlashLight.shadows = LightShadows.None;
        worldFlashLight.renderMode = LightRenderMode.Auto;
        worldFlashLight.enabled = false;
    }

    // 128x128 dual-region packed atlas (64 KB, cached statically across scenes):
    // - Left half [0..61]: ionized white-hot core + electric blue plasma sheath + soft violet corona ribbon
    // - Guard seam [62..63]: transparent zero-alpha border preventing bilinear cross-bleed
    // - Right 64x64 patch [64..127] x [32..95]: isotropic circular Gaussian+inverse-square radial halo (zero box edges)
    private static Texture2D BoltAtlasTexture()
    {
        const int size = 128;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "StormBoltAtlas",
            hideFlags = HideFlags.HideAndDontSave,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };
        var pixels = new Color32[size * size];

        // 1. Left ribbon cross-section (x: 0..61, y: 0..127)
        for (int y = 0; y < size; y++)
        {
            float cy = (y + 0.5f) / size * 2f - 1f;
            float ay = Mathf.Abs(cy);
            float coreY = Mathf.Exp(-cy * cy * 64f);
            float sheathY = Mathf.Exp(-cy * cy * 16f) * 0.42f;
            float haloY = Mathf.Exp(-cy * cy * 5.0f) * 0.16f;
            float edgeY = 1f - Scalar.SmoothStep(0.78f, 1f, ay);

            Color baseCol = Color.Lerp(
                new Color(0.28f, 0.46f, 1.0f),
                Color.Lerp(new Color(0.66f, 0.85f, 1.0f), Color.white, Mathf.Exp(-cy * cy * 40f)),
                Mathf.Exp(-cy * cy * 11f));
            float aY = Mathf.Clamp01((coreY + sheathY + haloY) * edgeY);

            byte rB = (byte)(baseCol.r * 255f);
            byte gB = (byte)(baseCol.g * 255f);
            byte bB = (byte)(baseCol.b * 255f);
            int row = y * size;
            for (int x = 0; x < 62; x++)
            {
                // Soften extreme outer X margins slightly while keeping interior [RibbonU0..RibbonU1] uniform
                float u = (x + 0.5f) / 62f;
                float edgeX = Scalar.SmoothStep(0f, 0.08f, u) * (1f - Scalar.SmoothStep(0.92f, 1f, u));
                pixels[row + x] = new Color32(rB, gB, bB, (byte)(aY * edgeX * 255f));
            }
        }

        // 2. Right circular radial halo (x: 64..127, y: 32..95, centered at (95.5, 63.5), radius 28 px)
        const float cx = 95.5f, cy0 = 63.5f, invRad = 1f / 28f;
        for (int y = 32; y < 96; y++)
        {
            float dy = (y - cy0) * invRad;
            int row = y * size;
            for (int x = 64; x < 128; x++)
            {
                float dx = (x - cx) * invRad;
                float r2 = dx * dx + dy * dy;
                if (r2 >= 1f) continue;
                float r = Mathf.Sqrt(r2);
                float bell = 0.36f * Mathf.Exp(-r2 * 14f) + 0.64f * Mathf.Exp(-r2 * 4.2f);
                float fade = 1f - Scalar.SmoothStep(0.58f, 1f, r);
                float a = Mathf.Clamp01(bell * fade);
                float hot = Mathf.Exp(-r2 * 9f);
                byte rB = (byte)(Mathf.Lerp(0.45f, 1f, hot) * 255f);
                byte gB = (byte)(Mathf.Lerp(0.68f, 0.99f, hot) * 255f);
                byte bB = 255;
                pixels[row + x] = new Color32(rB, gB, bB, (byte)(a * 255f));
            }
        }

        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        return texture;
    }

    private void ClearEvents()
    {
        for (int i = 0; i < strikes.Length; i++)
        {
            strikes[i].Valid = false;
            strikes[i].SegmentCount = 0;
        }
        FlashA = FlashB = Vector4.zero;
        FlashNow = 0f;
        lastSheetCount = 0;
        if (boltRenderer != null) boltRenderer.enabled = false;
        if (worldFlashLight != null) worldFlashLight.enabled = false;
        thunder.Clear();
        cachedSlot = -1;
        slotCellCount = 0;
    }

    internal void Suspend()
    {
        ClearEvents();
        previousTime = -1f;
        key = null;
    }

    internal void Reset()
    {
        ClearEvents();
        previousTime = -1f;
        key = null;
        thunder.Dispose();
        if (root != null) Object.Destroy(root);
        if (boltMesh != null) Object.Destroy(boltMesh);
        if (boltMaterial != null) Object.Destroy(boltMaterial);
        root = null;
        boltMesh = null;
        boltFilter = null;
        boltRenderer = null;
        boltMaterial = null;
        worldFlashLight = null;
        lastUploadedQuadCount = -1;
    }
}
