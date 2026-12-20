using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects.Fx;

namespace BoscaliSummer.Core.Effects.Immersion;

// Batched, camera-facing contrail ribbons modeled on the Trail Renderer settings: age-driven width,
// tiled UV0, colour/alpha by age, streamed into one dynamic mesh in Datum-local space.
internal sealed class Contrails
{
    private const int NodeRingCapacity = ContrailMath.NodeRingCapacity;
    private const int MaxPackedTrails = ContrailMath.MaxPackedTrails;
    private const int VertsPerNode = ContrailMath.VertsPerNode;      // two strips (core, veil) x three columns each
    private const int IndicesPerSegment = ContrailMath.IndicesPerSegment; // two strips x two quads x two triangles x three indices
    private const int MaxVertices = ContrailMath.MaxVertices;
    private const int MaxIndices = ContrailMath.MaxIndices;
    private const float TileMeters = 70f;
    private const int MaxPooledTrails = 48;
    private const int MaxDetachedTrails = ContrailMath.MaxDetachedTrails;
    private const float NearRebuildMeters = 1500f;
    private const float FarRebuildInterval = 0.033f;
    private const float MinEmitRpm = 0.2f;
    private const float EmitStateGap = 6f;

    private static readonly System.Comparison<Candidate> CandidateOrder = CompareCandidates;

    [StructLayout(LayoutKind.Sequential)]
    private struct ContrailVertex
    {
        public float X, Y, Z;
        public byte R, G, B, A;
        public float U, V;
    }

    private struct Node
    {
        public GlobalPosition Birth;
        public Vector3 Wind;
        public float BirthTime;
        public float U;
        public float Strength;
        public float Span;
    }

    private struct Evaluated
    {
        public Vector3 Pos;
        public Vector3 Side;
        public float Age01;
        public float Strength;
        public float Span;
        public float U;
        public float BirthTime;
    }

    private struct Candidate
    {
        public GlobalPosition Global;
        public int Id;
        public float Distance;
        public float Strength;
        public float Span;
        public float Score;
    }

    private sealed class Trail
    {
        public readonly Node[] Nodes = new Node[NodeRingCapacity];
        public int Start;
        public int Count;
        public GlobalPosition Last;
        public float LastBirth;
        public float LastU;
        public float Phase;
        public float Span = 14f;
        public int Seen;
        public bool Fresh = true;
        public bool Active;
    }

    private sealed class CachedNozzles
    {
        public Aircraft Plane;
        public JetNozzle[] Nozzles;
        public int Seen;
    }

    private readonly Dictionary<int, Trail> trails = new Dictionary<int, Trail>(48);
    private readonly Dictionary<int, CachedNozzles> nozzleCache = new Dictionary<int, CachedNozzles>(48);
    private readonly List<Candidate> candidates = new List<Candidate>(64);
    private readonly List<int> pruneKeys = new List<int>(16);
    private readonly List<KeyValuePair<int, Trail>> trailScratch = new List<KeyValuePair<int, Trail>>(48);
    private readonly List<Trail> detached = new List<Trail>(16);
    private readonly Stack<Trail> trailPool = new Stack<Trail>(24);
    private readonly Evaluated[] eval = new Evaluated[NodeRingCapacity];
    private readonly Plane[] frustumPlanes = new Plane[6];

    private Material material;
    private Texture2D texture;
    private GameObject root;
    private Mesh mesh;
    private MeshFilter meshFilter;
    private MeshRenderer meshRenderer;
    private ContrailVertex[] vertices;
    private ushort[] indices;
    private Transform boundDatum;

    private int frame;
    private int activeEmitters;
    private int packedVertexCount;
    private int packedIndexCount;
    private float qualityScale = 1f;
    private int nodeCapacity = NodeRingCapacity;
    private float lastBuildTime = -100f;
    private bool shaderCameraFade;
    private bool orthographicCamera;
    private GlobalPosition eyeGlobal;
    private Vector3 eyeDatumLocal;
    private Vector3 toSunDatum = Vector3.up;
    private float pixelWorldScale;
    private float sunStrength;
    private float sunElevationDeg = 45f;
    private float sunR, sunG, sunB;
    private float ambientR, ambientG, ambientB;
    private float trailSunStrength;
    private float trailSunR, trailSunG, trailSunB;
    private float trailAmbientR, trailAmbientG, trailAmbientB;

    internal int Emitters => activeEmitters;
    internal int Nodes
    {
        get
        {
            int count = 0;
            foreach (Trail trail in trails.Values) count += trail.Count;
            for (int i = 0; i < detached.Count; i++) count += detached[i].Count;
            return count;
        }
    }
    internal int Vertices => packedVertexCount;

    internal void Tick(Camera eye, bool enabled, float light, float humidity01, float now, LevelInfo level)
    {
        if (eye == null) return;
        Transform datum = Datum.origin;
        if (datum == null) { DisableRenderer(); return; }
        if (boundDatum != null && boundDatum != datum) Reset();
        frame++;
        if (now < lastBuildTime) lastBuildTime = -100f;
        qualityScale = Mathf.Clamp(FxBus.Scales.Particles, 0.5f, 1f);
        int budget = ContrailMath.EmitterBudget(qualityScale);
        int cap = ContrailMath.NodeCapacity(qualityScale);
        nodeCapacity = cap;
        float life = ContrailMath.Lifetime(humidity01);
        Vector3 eyeLocal = eye.transform.position;
        eyeGlobal = eyeLocal.ToGlobalPosition();
        eyeDatumLocal = datum.InverseTransformPoint(eyeLocal);
        bool nearGeometry = false;

        if (enabled)
        {
            CollectCandidates(eyeLocal, ref nearGeometry);
            if (candidates.Count > budget) candidates.Sort(CandidateOrder);
            int take = candidates.Count < budget ? candidates.Count : budget;
            for (int i = 0; i < take; i++) Step(candidates[i], level, now, cap);
        }

        activeEmitters = 0;
        trailScratch.Clear();
        foreach (KeyValuePair<int, Trail> pair in trails)
        {
            Trail trail = pair.Value;
            trail.Active = trail.Seen == frame;
            Expire(trail, now, life);
            if (trail.Active) activeEmitters++;
            if (trail.Count == 0 && !trail.Active) trailScratch.Add(pair);
            else if (trail.Count > 0)
            {
                nearGeometry = nearGeometry || EndpointNear(trail, NearRebuildMeters * NearRebuildMeters);
            }
        }
        for (int i = 0; i < trailScratch.Count; i++)
        {
            int key = trailScratch[i].Key;
            Trail trail = trailScratch[i].Value;
            if (trail.Count != 0 || trail.Active) continue;
            trails.Remove(key);
            RecycleTrail(trail);
        }
        float nearSq = NearRebuildMeters * NearRebuildMeters;
        for (int i = detached.Count - 1; i >= 0; i--)
        {
            Trail trail = detached[i];
            trail.Active = false;
            Expire(trail, now, life);
            if (trail.Count == 0)
            {
                detached.RemoveAt(i);
                RecycleTrail(trail);
            }
            else
            {
                nearGeometry = nearGeometry || EndpointNear(trail, nearSq);
            }
        }
        if ((frame & 255) == 0 && nozzleCache.Count > 0) PruneNozzles();

        bool hasGeometry = false;
        foreach (Trail trail in trails.Values)
            if (trail.Count >= 2) { hasGeometry = true; break; }
        if (!hasGeometry)
        {
            for (int i = 0; i < detached.Count; i++)
                if (detached[i].Count >= 2) { hasGeometry = true; break; }
        }
        if (!hasGeometry)
        {
            DisableRenderer();
            lastBuildTime = now;
            return;
        }
        if (!nearGeometry && now - lastBuildTime < FarRebuildInterval) return;
        Build(eye, datum, light, now, life, level);
    }

    private void CollectCandidates(Vector3 eyeLocal, ref bool nearGeometry)
    {
        candidates.Clear();
        List<Aircraft> aircraft = UnitRegistry.allAircraft;
        if (aircraft == null) return;
        float seaY = Datum.LocalSeaY;
        float nearSq = NearRebuildMeters * NearRebuildMeters;
        for (int i = 0; i < aircraft.Count; i++)
        {
            Aircraft plane = aircraft[i];
            if (plane == null || plane.disabled) continue;
            Vector3 at = plane.transform.position;
            float altitude = at.y - seaY;
            float strength = ContrailMath.AltitudeStrength(altitude);
            if (strength <= 0f) continue;
            if ((at - eyeLocal).sqrMagnitude > ContrailMath.Reach * ContrailMath.Reach) continue;
            float width = plane.definition != null ? plane.definition.width : 0f;
            float span = ContrailMath.NormalizeSpan(width, plane.maxRadius);
            JetNozzle[] jets = Nozzles(plane);
            for (int j = 0; j < jets.Length; j++)
            {
                JetNozzle nozzle = jets[j];
                if (nozzle == null || !nozzle.isActiveAndEnabled || nozzle.rpmRatio < MinEmitRpm) continue;
                Transform exhaust = nozzle.thrustTransform;
                Vector3 pos = exhaust != null ? exhaust.position : nozzle.transform.position;
                float distSq = (pos - eyeLocal).sqrMagnitude;
                if (distSq > ContrailMath.Reach * ContrailMath.Reach) continue;
                int id = nozzle.GetInstanceID();
                bool active = trails.TryGetValue(id, out Trail existing) && existing.Active;
                float distance = Mathf.Sqrt(distSq);
                candidates.Add(new Candidate
                {
                    Global = pos.ToGlobalPosition(),
                    Id = id,
                    Distance = distance,
                    Strength = strength,
                    Span = span,
                    Score = ContrailMath.SelectionScore(strength, distance, active),
                });
                if (distSq <= nearSq) nearGeometry = true;
            }
        }
    }

    private JetNozzle[] Nozzles(Aircraft plane)
    {
        int id = plane.GetInstanceID();
        if (!nozzleCache.TryGetValue(id, out CachedNozzles cached))
        {
            cached = new CachedNozzles();
            nozzleCache[id] = cached;
        }
        if (cached.Nozzles == null || cached.Plane != plane)
        {
            cached.Plane = plane;
            cached.Nozzles = plane.GetComponentsInChildren<JetNozzle>(true);
        }
        cached.Seen = frame;
        return cached.Nozzles;
    }

    private void PruneNozzles()
    {
        pruneKeys.Clear();
        foreach (KeyValuePair<int, CachedNozzles> pair in nozzleCache)
            if (frame - pair.Value.Seen > 600) pruneKeys.Add(pair.Key);
        for (int i = 0; i < pruneKeys.Count; i++) nozzleCache.Remove(pruneKeys[i]);
    }

    private static int CompareCandidates(Candidate a, Candidate b)
    {
        int score = b.Score.CompareTo(a.Score);
        return score != 0 ? score : a.Id.CompareTo(b.Id);
    }

    private void Step(Candidate candidate, LevelInfo level, float now, int cap)
    {
        int id = candidate.Id;
        if (!trails.TryGetValue(id, out Trail trail))
        {
            trail = AcquireTrail(PhaseFor(id), candidate.Span);
            trails[id] = trail;
        }
        trail.Seen = frame;
        float spacing = ContrailMath.Spacing(candidate.Span, candidate.Distance, qualityScale);
        float nodeU = 0f;
        if (!trail.Fresh)
        {
            float gap = (candidate.Global - trail.Last).magnitude;
            float since = now - trail.LastBirth;
            if (gap < spacing)
            {
                trail.Span = candidate.Span;
                return;
            }
            if (gap > spacing * 8f || since > EmitStateGap)
            {
                if (trail.Count >= 2)
                {
                    // Detach the existing ribbon so it fades naturally instead of popping out in one frame.
                    trail.Active = false;
                    if (detached.Count >= MaxDetachedTrails)
                    {
                        RecycleTrail(detached[0]);
                        detached.RemoveAt(0);
                    }
                    detached.Add(trail);
                    trail = AcquireTrail(PhaseFor(id), candidate.Span);
                    trail.Seen = frame;
                    trails[id] = trail;
                }
                else
                {
                    trail.Count = 0;
                    trail.Start = 0;
                    trail.Fresh = true;
                }
            }
            else
            {
                nodeU = trail.LastU + gap / TileMeters;
            }
        }
        Vector3 wind = level != null ? level.GetWind(candidate.Global) : Vector3.zero;
        var node = new Node
        {
            Birth = candidate.Global,
            Wind = wind,
            BirthTime = now,
            U = nodeU,
            Strength = candidate.Strength,
            Span = candidate.Span,
        };
        ContrailMath.RingPush(ref trail.Start, ref trail.Count, cap, NodeRingCapacity, out int writeIndex);
        trail.Nodes[writeIndex] = node;
        trail.Last = candidate.Global;
        trail.LastBirth = now;
        trail.LastU = nodeU;
        trail.Span = candidate.Span;
        trail.Fresh = false;
    }

    private Trail AcquireTrail(float phase, float span)
    {
        Trail trail = trailPool.Count > 0 ? trailPool.Pop() : new Trail();
        ResetTrail(trail);
        trail.Phase = phase;
        trail.Span = span;
        return trail;
    }

    private void RecycleTrail(Trail trail)
    {
        if (trailPool.Count >= MaxPooledTrails) return;
        ResetTrail(trail);
        trailPool.Push(trail);
    }

    private static void ResetTrail(Trail trail)
    {
        trail.Start = 0;
        trail.Count = 0;
        trail.Last = default;
        trail.LastBirth = 0f;
        trail.LastU = 0f;
        trail.Phase = 0f;
        trail.Span = 14f;
        trail.Seen = 0;
        trail.Fresh = true;
        trail.Active = false;
    }

    private static void Expire(Trail trail, float now, float life)
    {
        while (trail.Count > 0)
        {
            ref Node oldest = ref trail.Nodes[trail.Start];
            float age = now - oldest.BirthTime;
            if (age < life) break;
            trail.Start = (trail.Start + 1) % NodeRingCapacity;
            trail.Count--;
        }
    }

    private bool EndpointNear(Trail trail, float nearSq)
    {
        ref Node head = ref trail.Nodes[(trail.Start + trail.Count - 1) % NodeRingCapacity];
        ref Node tail = ref trail.Nodes[trail.Start];
        ref Node mid = ref trail.Nodes[(trail.Start + trail.Count / 2) % NodeRingCapacity];
        return (head.Birth - eyeGlobal).sqrMagnitude < nearSq ||
               (tail.Birth - eyeGlobal).sqrMagnitude < nearSq ||
               (mid.Birth - eyeGlobal).sqrMagnitude < nearSq;
    }

    private static float PhaseFor(int id)
    {
        uint hash = unchecked((uint)id * 2654435761u);
        return (hash & 0xFFFFu) * (6.2831853f / 65536f);
    }

    private void Build(Camera eye, Transform datum, float light, float now, float life, LevelInfo level)
    {
        if (!EnsureRoot(datum)) return;
        orthographicCamera = eye.orthographic;
        float fov = eye.fieldOfView;
        if (!(fov > 1f) || fov >= 170f) fov = 60f;
        float screenHeight = eye.pixelHeight > 0 ? eye.pixelHeight : 1080f;
        pixelWorldScale = 2f * Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad) / screenHeight;
        float ambientGain = 0.30f + 0.70f * Mathf.Clamp01(light);
        ambientR = 0.92f * ambientGain;
        ambientG = 0.95f * ambientGain;
        ambientB = 1.0f * ambientGain;
        Light sun = level != null ? level.sun : null;
        if (sun != null)
        {
            Vector3 toSunWorld = -sun.transform.forward;
            sunElevationDeg = Mathf.Asin(Mathf.Clamp(toSunWorld.y, -1f, 1f)) * Mathf.Rad2Deg;
            Vector3 toSun = datum.InverseTransformDirection(toSunWorld);
            toSunDatum = toSun.sqrMagnitude > 0.0001f ? toSun.normalized : Vector3.up;
            sunStrength = Mathf.Clamp01(Mathf.Clamp(sun.intensity, 0f, 2f) * 0.46f);
            Color shade = sun.color;
            sunR = Mathf.Clamp01(shade.r);
            sunG = Mathf.Clamp01(shade.g);
            sunB = Mathf.Clamp01(shade.b);
        }
        else
        {
            toSunDatum = Vector3.up;
            sunElevationDeg = -90f;
            sunStrength = 0f;
            sunR = sunG = sunB = 0f;
        }

        GeometryUtility.CalculateFrustumPlanes(eye, frustumPlanes);
        packedVertexCount = 0;
        packedIndexCount = 0;
        Vector3 min = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
        Vector3 max = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
        for (int pass = 0; pass < 2; pass++)
        {
            bool activePass = pass == 0;
            foreach (Trail trail in trails.Values)
            {
                if (trail.Active != activePass || trail.Count < 2) continue;
                PackTrail(trail, datum, now, life, ref min, ref max);
            }
            if (!activePass)
            {
                for (int i = 0; i < detached.Count; i++)
                {
                    if (detached[i].Count >= 2) PackTrail(detached[i], datum, now, life, ref min, ref max);
                }
            }
        }

        if (packedVertexCount == 0 || packedIndexCount == 0)
        {
            DisableRenderer();
            lastBuildTime = now;
            return;
        }
        var bounds = new Bounds();
        bounds.SetMinMax(min, max);
        MeshUpdateFlags flags = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;
        mesh.SetVertexBufferData(vertices, 0, 0, packedVertexCount, 0, flags);
        mesh.SetIndexBufferData(indices, 0, 0, packedIndexCount, flags);
        mesh.SetSubMesh(0, new SubMeshDescriptor(0, packedIndexCount, MeshTopology.Triangles)
        {
            firstVertex = 0,
            vertexCount = packedVertexCount,
            bounds = bounds,
        }, flags);
        mesh.bounds = bounds;
        meshFilter.sharedMesh = mesh;
        meshRenderer.sharedMaterial = material;
        meshRenderer.enabled = true;
        lastBuildTime = now;
    }

    private void PackTrail(Trail trail, Transform datum, float now, float life, ref Vector3 min, ref Vector3 max)
    {
        int keep = trail.Count;
        if (keep > nodeCapacity) keep = nodeCapacity;
        float headDistance = (trail.Last - eyeGlobal).magnitude;
        float tailKeep = ContrailMath.TailKeep(headDistance);
        int keepByLod = (int)(keep * tailKeep + 0.999f);
        if (keepByLod < 2) keepByLod = 2;
        if (keepByLod < keep) keep = keepByLod;
        int neededVertices = keep * VertsPerNode;
        int neededIndices = (keep - 1) * IndicesPerSegment;
        if (!ContrailMath.FitsBuffer(packedVertexCount, neededVertices, packedIndexCount, neededIndices)) return;

        int first = (trail.Start + (trail.Count - keep)) % NodeRingCapacity;
        Vector3 localMin = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
        Vector3 localMax = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
        float maxSpan = trail.Span;
        for (int i = 0; i < keep; i++)
        {
            Node node = trail.Nodes[(first + i) % NodeRingCapacity];
            float age = now - node.BirthTime;
            if (age < 0f) age = 0f;
            float u = life > 0f ? Mathf.Clamp01(age / life) : 1f;
            ContrailMath.Turbulence(node.BirthTime, age, trail.Phase, node.Span, out float tx, out float ty, out float tz);
            ContrailMath.CrowMeander(node.U * TileMeters, age, trail.Phase, node.Span, out float cx, out float cy, out float cz);
            float sink = ContrailMath.Sink(age, node.Span);
            Vector3 drift = node.Wind * age + new Vector3(tx + cx, ty + cy - sink, tz + cz);
            GlobalPosition current = node.Birth + drift;
            Vector3 local = datum.InverseTransformPoint(current.ToLocalPosition());
            eval[i] = new Evaluated
            {
                Pos = local,
                Age01 = u,
                Strength = node.Strength,
                Span = node.Span,
                U = node.U,
                BirthTime = node.BirthTime,
            };
            if (local.x < localMin.x) localMin.x = local.x;
            if (local.y < localMin.y) localMin.y = local.y;
            if (local.z < localMin.z) localMin.z = local.z;
            if (local.x > localMax.x) localMax.x = local.x;
            if (local.y > localMax.y) localMax.y = local.y;
            if (local.z > localMax.z) localMax.z = local.z;
            if (node.Span > maxSpan) maxSpan = node.Span;
        }
        float pad = ContrailMath.Width(maxSpan, true, 1f) * 0.65f + 2f;
        var padVector = new Vector3(pad, pad, pad);
        // Camera frustum planes are world-space while mesh vertices are Datum-local.
        Bounds worldBounds = DatumBounds(datum, localMin - padVector, localMax + padVector);
        if (!GeometryUtility.TestPlanesAABB(frustumPlanes, worldBounds)) return;

        Vector3 lastTangent = Vector3.forward;
        Vector3 lastSide = Vector3.zero;
        for (int i = 0; i < keep; i++)
        {
            Vector3 prev = eval[i > 0 ? i - 1 : 0].Pos;
            Vector3 next = eval[i < keep - 1 ? i + 1 : keep - 1].Pos;
            Vector3 tangent = next - prev;
            if (tangent.sqrMagnitude > 0.000001f) lastTangent = tangent.normalized;
            Vector3 toCam = eyeDatumLocal - eval[i].Pos;
            Vector3 side = Vector3.Cross(lastTangent, toCam);
            if (side.sqrMagnitude > 0.00000001f)
            {
                side = side.normalized;
                if (lastSide.sqrMagnitude > 0.5f && Vector3.Dot(side, lastSide) < 0f) side = -side;
            }
            else if (lastSide.sqrMagnitude > 0.5f)
            {
                side = lastSide - lastTangent * Vector3.Dot(lastSide, lastTangent);
                side = side.sqrMagnitude > 0.00000001f ? side.normalized : lastSide;
            }
            else
            {
                side = Vector3.Cross(lastTangent, Vector3.up);
                if (side.sqrMagnitude <= 0.00000001f) side = Vector3.Cross(lastTangent, Vector3.right);
                side = side.sqrMagnitude > 0.00000001f ? side.normalized : Vector3.right;
            }
            lastSide = side;
            eval[i].Side = side;
        }

        float elevAtAlt = sunElevationDeg + ContrailMath.HorizonDipDeg(trail.Last.y);
        ContrailMath.SunColorAtContrail(elevAtAlt, out float rampR, out float rampG, out float rampB);
        float rampMix = ContrailMath.Smooth01((15f - elevAtAlt) / 10f);
        trailSunR = Mathf.Lerp(sunR, rampR, rampMix);
        trailSunG = Mathf.Lerp(sunG, rampG, rampMix);
        trailSunB = Mathf.Lerp(sunB, rampB, rampMix);
        trailSunStrength = elevAtAlt <= -3.5f ? 0f : Mathf.Max(sunStrength, ContrailMath.TwilightLift(elevAtAlt));
        float silhouetteMix = ContrailMath.SilhouetteMix(elevAtAlt);
        trailAmbientR = Mathf.Lerp(ambientR, 0.22f, silhouetteMix);
        trailAmbientG = Mathf.Lerp(ambientG, 0.27f, silhouetteMix);
        trailAmbientB = Mathf.Lerp(ambientB, 0.36f, silhouetteMix);

        float headFade = ContrailMath.HeadFade(trail.Active, now - trail.LastBirth);
        AppendStrip(keep, false, headFade, ref min, ref max);
        AppendStrip(keep, true, headFade, ref min, ref max);
    }

    private void AppendStrip(int keep, bool veil, float headFade, ref Vector3 min, ref Vector3 max)
    {
        int baseVertex = packedVertexCount;
        float baseAlpha = veil ? 0.36f : 0.78f;
        float vStart = veil ? 0.03f : 0.53f;
        float uOffset = veil ? 0.37f : 0f;
        for (int i = 0; i < keep; i++)
        {
            ref Evaluated node = ref eval[i];
            float u = node.Age01;
            float density = (veil ? ContrailMath.DensityVeil(u) : ContrailMath.DensityCore(u)) *
                node.Strength * ContrailMath.HeadTipFade(i, keep, headFade) * ContrailMath.TailFade(i, keep);
            float width = ContrailMath.Width(node.Span, veil, u);
            float refWidth = ContrailMath.Width(node.Span, veil, 0.15f);
            density *= Mathf.Lerp(1f, ContrailMath.OpticalDepthScale(refWidth, width), ContrailMath.Smooth01((u - 0.15f) / 0.20f));
            float dist = (node.Pos - eyeDatumLocal).magnitude;
            float pixelWorld = orthographicCamera ? 0f : pixelWorldScale * dist;
            float visibleWidth = ContrailMath.MinWidth(width, pixelWorld, ContrailMath.MinScreenPixels, out float widthAlpha);
            float alpha = baseAlpha * density * widthAlpha * ContrailMath.FarFade(dist);
            if (!shaderCameraFade) alpha *= ContrailMath.NearFade(dist);
            if (density <= 0f || visibleWidth <= 0f) alpha = 0f;
            Vector3 toNode = dist > 0.001f ? (node.Pos - eyeDatumLocal) * (1f / dist) : Vector3.forward;
            float forward = Mathf.Clamp01(Vector3.Dot(toNode, toSunDatum));
            float scatter = forward * forward * forward;
            alpha = Mathf.Clamp01(alpha * (0.82f + 0.30f * scatter * trailSunStrength));
            float sunSide = Vector3.Dot(node.Side, toSunDatum);
            float acrossCenter = veil ? Mathf.Sin(node.U * 0.9f + node.BirthTime * 0.13f) * width * 0.12f : 0f;
            Vector3 center = node.Pos + node.Side * acrossCenter;
            float half = visibleWidth * 0.5f;
            float lightTerm = trailSunStrength * (0.74f + 0.26f * scatter);
            for (int col = 0; col < 3; col++)
            {
                float across = col - 1f;
                float edgeAlpha = col == 1 ? 1f : (veil ? 0.88f : 0.82f);
                float sunShade = 0.82f + 0.18f * across * sunSide;
                Vector3 p = center + node.Side * (half * across);
                ref ContrailVertex vertex = ref vertices[packedVertexCount + col];
                vertex.X = p.x; vertex.Y = p.y; vertex.Z = p.z;
                vertex.R = Byte(trailAmbientR + trailSunR * lightTerm * sunShade);
                vertex.G = Byte(trailAmbientG + trailSunG * lightTerm * sunShade);
                vertex.B = Byte(trailAmbientB + trailSunB * lightTerm * sunShade);
                vertex.A = Byte(alpha * edgeAlpha);
                vertex.U = node.U + uOffset;
                vertex.V = vStart + (col * 0.5f) * 0.44f;
                if (p.x < min.x) min.x = p.x;
                if (p.y < min.y) min.y = p.y;
                if (p.z < min.z) min.z = p.z;
                if (p.x > max.x) max.x = p.x;
                if (p.y > max.y) max.y = p.y;
                if (p.z > max.z) max.z = p.z;
            }
            packedVertexCount += 3;
        }
        for (int i = 0; i < keep - 1; i++)
        {
            int a = baseVertex + i * 3;
            int b = a + 3;
            for (int col = 0; col < 2; col++)
            {
                ushort v00 = (ushort)(a + col);
                ushort v01 = (ushort)(a + col + 1);
                ushort v10 = (ushort)(b + col);
                ushort v11 = (ushort)(b + col + 1);
                indices[packedIndexCount++] = v00;
                indices[packedIndexCount++] = v10;
                indices[packedIndexCount++] = v11;
                indices[packedIndexCount++] = v00;
                indices[packedIndexCount++] = v11;
                indices[packedIndexCount++] = v01;
            }
        }
    }

    private static byte Byte(float value)
    {
        return (byte)(Mathf.Clamp01(value) * 255f + 0.5f);
    }

    private static Bounds DatumBounds(Transform datum, Vector3 localMin, Vector3 localMax)
    {
        Vector3 worldMin = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
        Vector3 worldMax = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
        for (int i = 0; i < 8; i++)
        {
            Vector3 corner = new Vector3(
                (i & 1) == 0 ? localMin.x : localMax.x,
                (i & 2) == 0 ? localMin.y : localMax.y,
                (i & 4) == 0 ? localMin.z : localMax.z);
            Vector3 world = datum.TransformPoint(corner);
            if (world.x < worldMin.x) worldMin.x = world.x;
            if (world.y < worldMin.y) worldMin.y = world.y;
            if (world.z < worldMin.z) worldMin.z = world.z;
            if (world.x > worldMax.x) worldMax.x = world.x;
            if (world.y > worldMax.y) worldMax.y = world.y;
            if (world.z > worldMax.z) worldMax.z = world.z;
        }
        var bounds = new Bounds();
        bounds.SetMinMax(worldMin, worldMax);
        return bounds;
    }

    private bool EnsureRoot(Transform datum)
    {
        if (root != null && boundDatum == datum) return true;
        if (!EnsureMaterial()) return false;
        ResetRoot();
        if (Datum.origin == null) return false;
        root = new GameObject("BoscaliContrails") { hideFlags = HideFlags.DontSave };
        root.transform.SetParent(datum, false);
        root.transform.localPosition = Vector3.zero;
        root.transform.localRotation = Quaternion.identity;
        root.transform.localScale = Vector3.one;
        root.layer = 0;
        meshFilter = root.AddComponent<MeshFilter>();
        meshRenderer = root.AddComponent<MeshRenderer>();
        mesh = new Mesh { name = "BoscaliContrails", hideFlags = HideFlags.HideAndDontSave };
        mesh.MarkDynamic();
        mesh.SetVertexBufferParams(MaxVertices,
            new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2));
        mesh.SetIndexBufferParams(MaxIndices, IndexFormat.UInt16);
        mesh.subMeshCount = 1;
        vertices = new ContrailVertex[MaxVertices];
        indices = new ushort[MaxIndices];
        meshFilter.sharedMesh = mesh;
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
        Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (shader == null) shader = Shader.Find("Particles/Standard Unlit");
        if (shader == null) shader = Shader.Find("Sprites/Default");
        if (shader == null || !shader.isSupported) return false;
        if (texture == null) texture = BuildTexture();
        material = new Material(shader)
        {
            name = "BoscaliContrails",
            hideFlags = HideFlags.HideAndDontSave,
            renderQueue = (int)RenderQueue.Transparent,
        };
        material.SetOverrideTag("RenderType", "Transparent");
        Set(material, "_Surface", 1f);
        Set(material, "_Blend", 0f);
        Set(material, "_SrcBlend", (float)BlendMode.SrcAlpha);
        Set(material, "_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        Set(material, "_SrcBlendAlpha", (float)BlendMode.SrcAlpha);
        Set(material, "_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
        Set(material, "_ZWrite", 0f);
        Set(material, "_ZTest", (float)CompareFunction.LessEqual);
        Set(material, "_Cull", (float)CullMode.Off);
        Set(material, "_AlphaClip", 0f);
        Set(material, "_ColorMode", 0f);
        if (material.HasProperty(ShaderIds.BaseMap)) material.SetTexture(ShaderIds.BaseMap, texture);
        if (material.HasProperty(ShaderIds.MainTex)) material.SetTexture(ShaderIds.MainTex, texture);
        if (material.HasProperty(ShaderIds.BaseColor)) material.SetColor(ShaderIds.BaseColor, Color.white);
        if (material.HasProperty(ShaderIds.Color)) material.SetColor(ShaderIds.Color, Color.white);
        material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        material.EnableKeyword("_ALPHABLEND_ON");
        material.DisableKeyword("_ALPHAPREMULTIPLY_ON");
        material.DisableKeyword("_ALPHAMODULATE_ON");
        material.DisableKeyword("_COLOROVERLAY_ON");
        material.DisableKeyword("_COLORCOLOR_ON");
        material.DisableKeyword("_COLORADDSUBDIFF_ON");
        shaderCameraFade = material.HasProperty("_CameraFadingEnabled") && material.HasProperty("_CameraFadeParams");
        if (shaderCameraFade)
        {
            const float nearFade = 2f;
            const float farFade = 34f;
            Set(material, "_CameraFadingEnabled", 1f);
            Set(material, "_CameraNearFadeDistance", nearFade);
            Set(material, "_CameraFarFadeDistance", farFade);
            if (material.HasProperty("_CameraFadeParams"))
                material.SetVector("_CameraFadeParams", new Vector4(nearFade, 1f / (farFade - nearFade), 0f, 0f));
            material.EnableKeyword("_FADING_ON");
        }
        return true;
    }

    private static void Set(Material target, string property, float value)
    {
        if (target.HasProperty(property)) target.SetFloat(property, value);
    }

    private static Texture2D BuildTexture()
    {
        const int width = 128;
        const int height = 64;
        var tex = new Texture2D(width, height, TextureFormat.RGBA32, true, false)
        {
            name = "BoscaliContrails",
            wrapModeU = TextureWrapMode.Repeat,
            wrapModeV = TextureWrapMode.Clamp,
            filterMode = FilterMode.Trilinear,
            anisoLevel = 2,
            hideFlags = HideFlags.HideAndDontSave,
        };
        var px = new Color32[width * height];
        for (int y = 0; y < height; y++)
        {
            float v = (y + 0.5f) / height;
            bool core = v >= 0.5f;
            float local = (v * 2f) % 1f;
            float profile = Mathf.Pow(Mathf.Sin(Mathf.PI * local), core ? 0.9f : 1.8f);
            for (int x = 0; x < width; x++)
            {
                float u = (x + 0.5f) / width;
                float wisp = 0.5f + 0.5f * (
                    0.48f * Mathf.Sin(2f * Mathf.PI * u + 0.7f) +
                    0.27f * Mathf.Sin(4f * Mathf.PI * u + 1.9f) +
                    0.17f * Mathf.Sin(6f * Mathf.PI * u + 0.3f) +
                    0.08f * Mathf.Sin(10f * Mathf.PI * u + 2.2f));
                float strand = core ? 0.82f + 0.18f * Mathf.Clamp01(wisp) : 0.55f + 0.45f * Mathf.Clamp01(wisp);
                float alpha = core ? profile * strand : profile * strand * strand;
                px[y * width + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(alpha) * 255f + 0.5f));
            }
        }
        tex.SetPixels32(px);
        tex.Apply(true, true);
        return tex;
    }

    private void DisableRenderer()
    {
        if (meshRenderer != null) meshRenderer.enabled = false;
        packedVertexCount = 0;
        packedIndexCount = 0;
    }

    internal void Reset()
    {
        ResetRoot();
        foreach (Trail trail in trails.Values)
            RecycleTrail(trail);
        trails.Clear();
        for (int i = 0; i < detached.Count; i++)
            RecycleTrail(detached[i]);
        detached.Clear();
        nozzleCache.Clear();
        candidates.Clear();
        pruneKeys.Clear();
        trailScratch.Clear();
        frame = 0;
        activeEmitters = 0;
        packedVertexCount = 0;
        packedIndexCount = 0;
        lastBuildTime = -100f;
    }

    private void ResetRoot()
    {
        if (mesh != null) UnityEngine.Object.Destroy(mesh);
        if (root != null) UnityEngine.Object.Destroy(root);
        mesh = null;
        root = null;
        meshFilter = null;
        meshRenderer = null;
        vertices = null;
        indices = null;
        boundDatum = null;
    }

    internal void ReleaseResources()
    {
        Reset();
        trailPool.Clear();
        if (material != null) UnityEngine.Object.Destroy(material);
        if (texture != null) UnityEngine.Object.Destroy(texture);
        material = null;
        texture = null;
    }
}
