using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects.Fire;
using BoscaliSummer.Core.Effects.Fx;

namespace BoscaliSummer.Core.Effects.Immersion;

// GPU contrails. The CPU only appends: every emit interval a live trail writes one self-contained quad (4 vertices) into
// its slot's ring in one fixed mesh, and never touches old geometry again. The Boscali/Contrail shader ages, drifts,
// sinks, spreads and lights every vertex and turns it to the camera, so every contrail together costs one draw call and a
// few uniforms a frame. Vertices sit in the air-mass frame (global position minus the wind displacement so far) under
// Datum.origin, so floating-origin shifts and wind changes cost no CPU work either.
internal sealed class Contrails
{
    private const string BundleResource = "BoscaliSummer.Weather.weatherrain.bundle";
    private const string ShaderName = "Boscali/Contrail";
    private const int MaxSlots = ContrailMath.MaxSlots;
    private const int Segments = ContrailMath.SegmentsPerSlot;
    private const float MinEmitRpm = 0.05f; // engine running: idle reads ~0.2 and still leaves a thinner trail
    private const float MinAltitude = ContrailMath.MinAltitude;
    private const float HumidityRefresh = 2f;
    private const MeshUpdateFlags Quiet = MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontRecalculateBounds |
        MeshUpdateFlags.DontNotifyMeshUsers | MeshUpdateFlags.DontResetBoneBounds;

    private const float ExhaustCoolingSetbackM = 16.0f;

    private static readonly int NowId = Shader.PropertyToID("_Now");
    private static readonly int WindId = Shader.PropertyToID("_WindOffset");
    private static readonly int SunDirId = Shader.PropertyToID("_SunDir");
    private static readonly int FadeId = Shader.PropertyToID("_Fade");
    private static readonly int EpochId = Shader.PropertyToID("_SlotEpoch");

    [StructLayout(LayoutKind.Sequential)]
    private struct Vertex
    {
        public Vector3 Position;  // birth position in the air-mass frame
        public Vector3 Direction; // flight direction at birth
        public Vector4 Lateral;   // aircraft right at birth; w = ribbon edge (-1/+1)
        public Vector4 A;         // birth time, along-track metres, lifetime, strength
        public Vector4 B;         // vortex spacing, sink rate, engine half spacing, slot + seed
    }

    private struct Point
    {
        public Vector3 Position, Direction, Lateral;
        public float Time, Along, Life, Strength, Spacing, Sink, EngineHalf;
    }

    private sealed class Slot
    {
        public int Owner;
        public bool Own;
        public bool HasPoint;
        public Point Last;
        public int Head;
        public int Written;
        public int Seen;
        public float LastEmit = -100f;
        public float LiveUntil;
        public float Seed;
        public float Strength;
        public float Speed;
        public float Score;
    }

    private sealed class Tracked
    {
        public Aircraft Aircraft;
        public JetNozzle[] Nozzles;
        public int Seen;
        public float NextCheck;
        public float Humidity;
        public float HumidityAt = -100f;
    }

    private readonly Slot[] slots = new Slot[MaxSlots];
    private readonly Dictionary<int, int> slotByOwner = new Dictionary<int, int>(MaxSlots);
    private readonly Dictionary<int, Tracked> planes = new Dictionary<int, Tracked>(64);
    private readonly List<int> pruneKeys = new List<int>(16);
    private readonly Vertex[] quad = new Vertex[4];
    private readonly Vertex[] heads = new Vertex[MaxSlots * ContrailMath.VertsPerSegment];
    private readonly float[] epochs = new float[MaxSlots];

    private Material material;
    private Texture2D noise;
    private Mesh mesh;
    private GameObject root;
    private MeshRenderer meshRenderer;
    private Transform boundDatum;
    private bool shaderMissing;
    private bool headsDirty;
    private double windX, windY, windZ;
    private float timeBase = -1f;
    private float lastNow = -1f;
    private int frame;
    private int assignments;
    private int emitting;
    private int liveSegments;

    internal int Emitters => emitting;
    internal int Nodes => liveSegments;
    internal int Vertices => liveSegments * ContrailMath.VertsPerSegment;

    internal Contrails()
    {
        for (int i = 0; i < MaxSlots; i++) slots[i] = new Slot();
    }

    internal void Tick(Camera eye, bool enabled, float humidity01, float now, LevelInfo level)
    {
        if (eye == null) return;
        Transform datum = Datum.origin;
        if (datum == null) { Hide(); return; }
        if (boundDatum != null && boundDatum != datum) Reset();
        if (timeBase < 0f || now < lastNow) Reset(now);
        if (!EnsureMesh(datum)) return;
        frame++;
        float dt = lastNow < 0f ? 0f : now - lastNow;
        lastNow = now;
        Vector3 wind = level != null ? level.GetWind() : Vector3.zero;
        windX += wind.x * (double)dt;
        windY += wind.y * (double)dt;
        windZ += wind.z * (double)dt;
        float t = now - timeBase;

        if (enabled) Emit(eye.transform.position, humidity01, now, t);
        for (int i = 0; i < MaxSlots; i++)
            if (slots[i].Owner != 0 && (!enabled || slots[i].Seen != frame)) Stop(i, t);
        if (headsDirty)
        {
            mesh.SetVertexBufferData(heads, 0, ContrailMath.HeadBase, heads.Length, 0, Quiet);
            headsDirty = false;
        }
        if ((frame & 255) == 0) PrunePlanes();

        emitting = 0;
        liveSegments = 0;
        float interval = ContrailMath.EmitInterval(Mathf.Clamp(FxBus.Profile.ParticleScale, 0.5f, 1f));
        for (int i = 0; i < MaxSlots; i++)
        {
            Slot slot = slots[i];
            if (slot.Owner != 0) emitting++;
            if (t < slot.LiveUntil) liveSegments += Mathf.Min(slot.Written, (int)(slot.Last.Life / interval) + 1);
        }
        if (emitting == 0 && liveSegments == 0) { Hide(); return; }
        UpdateUniforms(level, t, eye.transform.position.y);
        meshRenderer.enabled = true;
    }

    private void Emit(Vector3 eyePos, float humidity01, float now, float t)
    {
        List<Aircraft> aircraft = UnitRegistry.allAircraft;
        if (aircraft == null) return;
        ref readonly VisualProfile vp = ref FxBus.Profile;
        if (vp.ContrailTier == 0 || vp.ContrailSlots <= 0) return;
        float quality = Mathf.Clamp(vp.ParticleScale, 0.5f, 1f);
        float interval = ContrailMath.EmitInterval(quality);
        int budget = Mathf.Min(MaxSlots, vp.ContrailSlots);
        float reach = vp.ContrailReachM > 1000f ? vp.ContrailReachM : ContrailMath.Reach;
        float reachSq = reach * reach;
        float seaY = Datum.LocalSeaY;
        GameManager.GetLocalAircraft(out Aircraft local);
        for (int i = 0; i < aircraft.Count; i++)
        {
            Aircraft plane = aircraft[i];
            if (plane == null || plane.disabled) continue;
            Vector3 pos = plane.transform.position;
            float altitude = pos.y - seaY;
            float distSq = (pos - eyePos).sqrMagnitude;
            if (altitude < MinAltitude || distSq > reachSq) continue;
            int id = plane.GetInstanceID();
            int index = slotByOwner.TryGetValue(id, out int found) ? found : -1;
            Tracked info = Info(plane, id);
            if (index >= 0 && now - slots[index].LastEmit < interval)
            {
                slots[index].Seen = frame;
                Head(index, plane, info.Nozzles, t, interval);
                continue;
            }
            if (index < 0 && now < info.NextCheck) continue;
            info.NextCheck = now + interval;
            if (!Engines(plane, info.Nozzles, out Vector3 exhaust, out float engineHalf, out float rpm)) continue;
            if (now - info.HumidityAt > HumidityRefresh)
            {
                GlobalPosition g = pos.ToGlobalPosition();
                info.Humidity = WeatherState.TrySample(g.x, g.z, out WeatherViewSample sky)
                    ? ContrailMath.CruiseHumidity(sky.Cover, sky.Rain01, altitude)
                    : ContrailMath.CruiseHumidity(humidity01, 0f, altitude);
                info.HumidityAt = now;
            }
            float target = ContrailMath.Formation01(ContrailMath.FormationMargin(altitude, info.Humidity)) * (0.45f + 0.55f * rpm);
            float distance = Mathf.Sqrt(distSq);
            bool own = plane == local;
            if (index < 0)
            {
                if (target < 0.02f) continue;
                index = Acquire(id, ContrailMath.SlotScore(target, distance, own), budget, t);
                if (index < 0) continue;
            }
            Slot slot = slots[index];
            slot.Seen = frame;
            slot.Own = own;
            slot.Strength += (target - slot.Strength) * (1f - Mathf.Exp(-interval / 0.6f));
            if (slot.Strength < 0.01f && target < 0.01f) { slot.Seen = 0; continue; } // left the layer: Stop tapers it
            slot.Score = ContrailMath.SlotScore(slot.Strength, distance, own);
            slot.LastEmit = now;
            slot.Speed = plane.speed;
            AddPoint(index, plane, exhaust, engineHalf, altitude, info.Humidity, t, interval);
        }
    }

    private void AddPoint(int index, Aircraft plane, Vector3 exhaust, float engineHalf, float altitude, float humidity, float t, float interval)
    {
        Slot slot = slots[index];
        Rigidbody body = plane.rb;
        Transform frame = plane.transform;
        Vector3 velocity = body != null ? body.linearVelocity : frame.forward * plane.speed;
        Vector3 dir = velocity.sqrMagnitude > 1f ? velocity.normalized : frame.forward;
        Vector3 lat = Vector3.ProjectOnPlane(frame.right, dir);
        lat = lat.sqrMagnitude > 1e-6f ? lat.normalized : Vector3.Cross(Vector3.up, dir).normalized;
        float span = ContrailMath.NormalizeSpan(plane.definition != null ? plane.definition.width : 0f, plane.maxRadius);
        // Exhaust cools and condenses roughly one fuselage length behind the nozzle lip, preventing dark-lip clipping.
        Vector3 cooledExhaust = exhaust - dir * ExhaustCoolingSetbackM;
        Vector3 at = AirMass(cooledExhaust.ToGlobalPosition().AsVector3());
        var point = new Point
        {
            Position = at,
            Direction = dir,
            Lateral = lat,
            Time = t,
            Life = ContrailMath.Lifetime(ContrailMath.IceSaturation(altitude, humidity)),
            Strength = slot.Strength,
            Spacing = ContrailMath.VortexSpacing(span),
            Sink = ContrailMath.SinkRate(body != null ? body.mass : 0f, plane.airDensity, plane.speed, span),
            EngineHalf = Mathf.Min(engineHalf, span * 0.45f),
        };
        if (slot.HasPoint)
        {
            float gap = (at - slot.Last.Position).magnitude;
            if (ContrailMath.IsBreak(t - slot.Last.Time, gap, plane.speed, interval)) slot.HasPoint = false;
            else point.Along = slot.Last.Along + gap;
        }
        if (slot.HasPoint) Segment(index, slot.Last, point);
        else point.Strength = 0f; // a new run starts thin instead of popping in at full density
        slot.Last = point;
        slot.HasPoint = true;
        ClearHead(index); // the newest point is at the exhaust now; Head regrows from it next frame
    }

    // Live head: one quad from the newest committed point to where the exhaust is this frame, so the visible start of
    // the trail follows the jet smoothly between emit intervals instead of stepping forward a segment at a time.
    private void Head(int index, Aircraft plane, JetNozzle[] nozzles, float t, float interval)
    {
        Slot slot = slots[index];
        if (!slot.HasPoint || !Engines(plane, nozzles, out Vector3 exhaust, out _, out _)) { ClearHead(index); return; }
        Point head = slot.Last;
        Rigidbody body = plane.rb;
        Vector3 velocity = body != null ? body.linearVelocity : plane.transform.forward * plane.speed;
        Vector3 liveDir = velocity.sqrMagnitude > 1f ? velocity.normalized : plane.transform.forward;
        Vector3 cooledExhaust = exhaust - liveDir * ExhaustCoolingSetbackM;
        head.Position = AirMass(cooledExhaust.ToGlobalPosition().AsVector3());
        head.Direction = liveDir;
        float gap = (head.Position - slot.Last.Position).magnitude;
        if (ContrailMath.IsBreak(t - slot.Last.Time, gap, plane.speed, interval)) { ClearHead(index); return; }
        head.Time = t;
        head.Along = slot.Last.Along + gap;
        float tag = index + slot.Seed;
        int first = index * ContrailMath.VertsPerSegment;
        heads[first] = Corner(slot.Last, -1f, tag);
        heads[first + 1] = Corner(slot.Last, 1f, tag);
        heads[first + 2] = Corner(head, -1f, tag);
        heads[first + 3] = Corner(head, 1f, tag);
        headsDirty = true;
    }

    private void ClearHead(int index)
    {
        int first = index * ContrailMath.VertsPerSegment;
        if (heads[first].A.z == 0f) return; // already collapsed (zero lifetime)
        for (int k = 0; k < ContrailMath.VertsPerSegment; k++) heads[first + k] = default;
        headsDirty = true;
    }

    // Ends a trail: one last quad tapers it to nothing ahead of its newest point, then the slot drains.
    private void Stop(int index, float t)
    {
        Slot slot = slots[index];
        if (slot.HasPoint && slot.Last.Strength > 0.01f)
        {
            Point end = slot.Last;
            float step = Mathf.Max(t - end.Time, 0.05f) * Mathf.Max(slot.Speed, 50f);
            end.Position += end.Direction * step;
            end.Along += step;
            end.Time = Mathf.Max(t, end.Time);
            end.Strength = 0f;
            Segment(index, slot.Last, end);
        }
        ClearHead(index);
        slotByOwner.Remove(slot.Owner);
        slot.Owner = 0;
        slot.HasPoint = false;
    }

    private int Acquire(int owner, float score, int budget, float t)
    {
        int free = -1, live = 0, weakest = -1;
        float weakestScore = float.MaxValue;
        for (int i = 0; i < MaxSlots; i++)
        {
            Slot slot = slots[i];
            if (slot.Owner == 0 && t >= slot.LiveUntil)
            {
                if (free < 0) free = i;
                continue;
            }
            live++;
            float s = slot.Owner != 0 ? slot.Score : slot.Score * 0.5f;
            if (!slot.Own && s < weakestScore) { weakest = i; weakestScore = s; }
        }
        int index = free >= 0 && live < budget ? free : -1;
        if (index < 0)
        {
            if (weakest < 0 || score <= 1.5f * weakestScore) return -1;
            index = weakest;
            if (slots[index].Owner != 0) slotByOwner.Remove(slots[index].Owner);
            epochs[index] = t; // the shader drops every quad this slot wrote before now
            material.SetFloatArray(EpochId, epochs);
        }
        Slot taken = slots[index];
        taken.Owner = owner;
        taken.HasPoint = false;
        taken.Strength = 0f;
        taken.Written = 0;
        taken.LiveUntil = 0f;
        taken.LastEmit = -100f;
        taken.Score = score;
        taken.Seed = (unchecked((uint)(owner * 73856093) ^ (uint)(++assignments * 19349663)) & 0xFFFFu) / 65536f;
        slotByOwner[owner] = index;
        return index;
    }

    private void Segment(int index, in Point a, in Point b)
    {
        Slot slot = slots[index];
        int first = (index * Segments + slot.Head) * ContrailMath.VertsPerSegment;
        slot.Head = (slot.Head + 1) % Segments;
        if (slot.Written < Segments) slot.Written++;
        float tag = index + slot.Seed;
        quad[0] = Corner(a, -1f, tag);
        quad[1] = Corner(a, 1f, tag);
        quad[2] = Corner(b, -1f, tag);
        quad[3] = Corner(b, 1f, tag);
        mesh.SetVertexBufferData(quad, 0, first, ContrailMath.VertsPerSegment, 0, Quiet);
        slot.LiveUntil = Mathf.Max(slot.LiveUntil, Mathf.Max(a.Time + a.Life, b.Time + b.Life));
    }

    private static Vertex Corner(in Point p, float edge, float tag) => new Vertex
    {
        Position = p.Position,
        Direction = p.Direction,
        Lateral = new Vector4(p.Lateral.x, p.Lateral.y, p.Lateral.z, edge),
        A = new Vector4(p.Time, p.Along, p.Life, p.Strength),
        B = new Vector4(p.Spacing, p.Sink, p.EngineHalf, tag),
    };

    private Vector3 AirMass(Vector3 global) =>
        new Vector3((float)(global.x - windX), (float)(global.y - windY), (float)(global.z - windZ));

    // Mean exhaust point, mean lateral engine offset and mean rpm of the running jets; false when none run.
    private static bool Engines(Aircraft plane, JetNozzle[] jets, out Vector3 exhaust, out float engineHalf, out float rpm)
    {
        exhaust = Vector3.zero;
        engineHalf = 0f;
        rpm = 0f;
        int running = 0;
        Transform frame = plane.transform;
        Vector3 framePos = frame.position;
        Vector3 frameRight = frame.right;
        for (int j = 0; j < jets.Length; j++)
        {
            JetNozzle nozzle = jets[j];
            if (nozzle == null || !nozzle.isActiveAndEnabled || nozzle.rpmRatio < MinEmitRpm) continue;
            Transform outlet = nozzle.thrustTransform != null ? nozzle.thrustTransform : nozzle.transform;
            Vector3 at = outlet.position;
            exhaust += at;
            engineHalf += Mathf.Abs(Vector3.Dot(at - framePos, frameRight));
            rpm += Mathf.Clamp01(nozzle.rpmRatio);
            running++;
        }
        if (running == 0) return false;
        exhaust /= running;
        engineHalf /= running;
        rpm /= running;
        return true;
    }

    private Tracked Info(Aircraft plane, int id)
    {
        if (!planes.TryGetValue(id, out Tracked info))
        {
            info = new Tracked();
            planes[id] = info;
        }
        if (info.Nozzles == null || info.Aircraft != plane)
        {
            info.Aircraft = plane;
            // The aircraft's own list: in complex physics (the player's jet) parts are un-parented, so a child search misses them.
            info.Nozzles = plane.nozzles is { Length: > 0 } listed ? listed : plane.GetComponentsInChildren<JetNozzle>(true);
            info.HumidityAt = -100f;
        }
        info.Seen = frame;
        return info;
    }

    private void PrunePlanes()
    {
        pruneKeys.Clear();
        foreach (KeyValuePair<int, Tracked> pair in planes)
            if (frame - pair.Value.Seen > 600) pruneKeys.Add(pair.Key);
        for (int i = 0; i < pruneKeys.Count; i++) planes.Remove(pruneKeys[i]);
    }

    private void UpdateUniforms(LevelInfo level, float t, float eyeY)
    {
        // Seen from under the cloud deck, trails (all above MinAltitude) must draw before the deck so it hides them.
        float seaY = Datum.LocalSeaY;
        int queue = level != null && CloudDeckPolicy.IsBehindDeck(eyeY, seaY + MinAltitude, seaY + level.cloudHeight)
            ? CloudDeckPolicy.BehindDeckQueue : (int)RenderQueue.Transparent;
        if (material.renderQueue != queue) material.renderQueue = queue;
        // HDR light from the scene's own sun (intensity ~5.5 at noon) and the clouds' sky fill: the shader lights each
        // tube as a cylinder. Clamped to 1, trails tonemapped to the grey of the haze behind them and all but vanished.
        Color ambient = RenderSettings.ambientSkyColor * (RenderSettings.ambientIntensity * 0.45f) + RenderSettings.fogColor * 0.30f;
        Color sunColor = Color.black;
        Vector4 sunDir = new Vector4(0f, 1f, 0f, 0f);
        Light sun = level != null ? level.sun : null;
        if (sun != null)
        {
            Vector3 toSun = -sun.transform.forward;
            float elevation = Mathf.Asin(Mathf.Clamp(toSun.y, -1f, 1f)) * Mathf.Rad2Deg + ContrailMath.HorizonDipDeg(10000f);
            Color direct = sun.color * Mathf.Max(0f, sun.intensity);
            if (direct.maxColorComponent > 8f) direct *= 8f / direct.maxColorComponent;
            // Low sun: cruise height sees a redder sun, and keeps it a while after the ground's sunset.
            ContrailMath.SunColorAtContrail(elevation, out float r, out float g, out float b);
            float low = Mathf.Max(direct.maxColorComponent, ContrailMath.TwilightLift(elevation));
            float ramp = ContrailMath.Smooth01((15f - elevation) / 10f);
            if (elevation > -3.5f) sunColor = Color.Lerp(direct, new Color(r, g, b) * low, ramp);
            sunDir = new Vector4(toSun.x, toSun.y, toSun.z, sunColor.maxColorComponent > 0f ? 1f : 0f);
            ambient = Color.Lerp(ambient, new Color(0.22f, 0.27f, 0.36f), ContrailMath.SilhouetteMix(elevation));
        }
        material.SetFloat(NowId, t);
        material.SetVector(WindId, new Vector4((float)windX, (float)windY, (float)windZ, 0f));
        material.SetVector(SunDirId, sunDir);
        material.SetColor(ShaderIds.SunColor, sunColor);
        material.SetColor(ShaderIds.Ambient, ambient);
        float reach = FxBus.Profile.ContrailReachM > 1000f ? FxBus.Profile.ContrailReachM : ContrailMath.Reach;
        material.SetVector(FadeId, new Vector4(reach * 0.72f, reach, 0f, 0f));
    }

    private bool EnsureMesh(Transform datum)
    {
        if (root != null && boundDatum == datum) return true;
        if (!EnsureMaterial()) return false;
        ResetRoot();
        root = new GameObject("BoscaliContrails") { hideFlags = HideFlags.DontSave };
        root.transform.SetParent(datum, false);
        root.layer = 0;
        mesh = new Mesh { name = "BoscaliContrails", hideFlags = HideFlags.HideAndDontSave };
        mesh.MarkDynamic();
        mesh.SetVertexBufferParams(ContrailMath.MaxVertices,
            new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.Tangent, VertexAttributeFormat.Float32, 4),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 4),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.Float32, 4));
        // Zeroed vertices have no lifetime, so the shader collapses every quad until it is written.
        mesh.SetVertexBufferData(new Vertex[ContrailMath.MaxVertices], 0, 0, ContrailMath.MaxVertices, 0, Quiet);
        int quads = ContrailMath.MaxVertices / ContrailMath.VertsPerSegment;
        var indices = new ushort[quads * 6];
        for (int q = 0; q < quads; q++)
        {
            int v = q * 4, k = q * 6;
            indices[k] = (ushort)v;
            indices[k + 1] = (ushort)(v + 2);
            indices[k + 2] = (ushort)(v + 1);
            indices[k + 3] = (ushort)(v + 1);
            indices[k + 4] = (ushort)(v + 2);
            indices[k + 5] = (ushort)(v + 3);
        }
        mesh.SetIndexBufferParams(indices.Length, IndexFormat.UInt16);
        mesh.SetIndexBufferData(indices, 0, 0, indices.Length, Quiet);
        // Trails are spread over the whole map and shaped on the GPU: never cull, the vertex work is tiny.
        var bounds = new Bounds(Vector3.zero, new Vector3(2e6f, 2e5f, 2e6f));
        mesh.subMeshCount = 1;
        mesh.SetSubMesh(0, new SubMeshDescriptor(0, indices.Length) { bounds = bounds, vertexCount = ContrailMath.MaxVertices }, Quiet);
        mesh.bounds = bounds;
        root.AddComponent<MeshFilter>().sharedMesh = mesh;
        meshRenderer = root.AddComponent<MeshRenderer>();
        meshRenderer.sharedMaterial = material;
        meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
        meshRenderer.receiveShadows = false;
        meshRenderer.lightProbeUsage = LightProbeUsage.Off;
        meshRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        meshRenderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
        meshRenderer.allowOcclusionWhenDynamic = false;
        meshRenderer.enabled = false;
        boundDatum = datum;
        return true;
    }

    private bool EnsureMaterial()
    {
        if (material != null) return true;
        if (shaderMissing) return false;
        Shader shader = AssetStore.Shader(BundleResource, ShaderName);
        if (shader == null)
        {
            shaderMissing = true;
            ModLog.WarnOnce("contrail-shader", "Contrails: shader " + ShaderName + " not found in " + BundleResource + "; contrails are off.");
            return false;
        }
        if (noise == null) noise = BuildNoise();
        material = new Material(shader) { name = "BoscaliContrails", hideFlags = HideFlags.HideAndDontSave, renderQueue = (int)RenderQueue.Transparent };
        material.SetTexture(ShaderIds.NoiseTex, noise);
        material.SetFloatArray(EpochId, epochs);
        return true;
    }

    // Tileable value-noise octaves the shader uses to break older trails into puffs and streaks.
    private static Texture2D BuildNoise()
    {
        const int size = 128;
        var px = new byte[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = (float)x / size, v = (float)y / size;
                float n = 0.5f * Lattice(u, v, 6) + 0.3f * Lattice(u, v, 13) + 0.2f * Lattice(u, v, 29);
                px[y * size + x] = (byte)(Mathf.Clamp01(n) * 255f + 0.5f);
            }
        var tex = new Texture2D(size, size, TextureFormat.Alpha8, true, true)
        {
            name = "BoscaliContrailNoise",
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Trilinear,
            hideFlags = HideFlags.HideAndDontSave,
        };
        tex.SetPixelData(px, 0);
        tex.Apply(true, true);
        return tex;
    }

    private static float Lattice(float u, float v, int cells)
    {
        float fx = u * cells, fy = v * cells;
        int x0 = (int)fx, y0 = (int)fy;
        float tx = fx - x0, ty = fy - y0;
        tx = tx * tx * (3f - 2f * tx);
        ty = ty * ty * (3f - 2f * ty);
        float a = Hash(x0 % cells, y0 % cells), b = Hash((x0 + 1) % cells, y0 % cells);
        float c = Hash(x0 % cells, (y0 + 1) % cells), d = Hash((x0 + 1) % cells, (y0 + 1) % cells);
        return Mathf.Lerp(Mathf.Lerp(a, b, tx), Mathf.Lerp(c, d, tx), ty);
    }

    private static float Hash(int x, int y)
    {
        uint h = unchecked((uint)(x * 374761393 + y * 668265263));
        h = unchecked((h ^ (h >> 13)) * 1274126177u);
        return ((h ^ (h >> 16)) & 0xFFFFu) / 65535f;
    }

    private void Hide()
    {
        if (meshRenderer != null) meshRenderer.enabled = false;
        emitting = 0;
        liveSegments = 0;
    }

    internal void Reset() => Reset(-1f);

    private void Reset(float now)
    {
        ResetRoot();
        for (int i = 0; i < MaxSlots; i++)
        {
            Slot slot = slots[i];
            slot.Owner = 0;
            slot.Own = false;
            slot.HasPoint = false;
            slot.Last = default;
            slot.Head = 0;
            slot.Written = 0;
            slot.Seen = 0;
            slot.LastEmit = -100f;
            slot.LiveUntil = 0f;
            slot.Seed = 0f;
            slot.Strength = 0f;
            slot.Speed = 0f;
            slot.Score = 0f;
            epochs[i] = 0f;
        }
        if (material != null) material.SetFloatArray(EpochId, epochs);
        System.Array.Clear(heads, 0, heads.Length);
        headsDirty = false;
        slotByOwner.Clear();
        planes.Clear();
        pruneKeys.Clear();
        windX = windY = windZ = 0.0;
        timeBase = now;
        lastNow = now;
        frame = 0;
        emitting = 0;
        liveSegments = 0;
    }

    private void ResetRoot()
    {
        if (mesh != null) Object.Destroy(mesh);
        if (root != null) Object.Destroy(root);
        mesh = null;
        root = null;
        meshRenderer = null;
        boundDatum = null;
    }

    internal void ReleaseResources()
    {
        Reset();
        if (material != null) Object.Destroy(material);
        if (noise != null) Object.Destroy(noise);
        material = null;
        noise = null;
        shaderMissing = false;
    }
}
