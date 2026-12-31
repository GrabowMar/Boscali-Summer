using BoscaliSummer.Core.Math;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects.Fx;

namespace BoscaliSummer.Core.Effects.Immersion;

// One batched field for aerodynamic condensation: wingtip ropes, over-wing sheets and the transonic cloud.
// Everything comes from the same humidity gate; no per-aircraft particle systems and one streamed mesh.
internal sealed class Vapour
{
    private const int NodeRingCapacity = VapourMath.NodeRingCapacity;
    private const int MaxPackedTrails = VapourMath.MaxPackedTrails;
    private const int VertsPerNode = VapourMath.VertsPerNode;
    private const int IndicesPerSegment = VapourMath.IndicesPerSegment;
    private const int ConeRings = VapourMath.ConeRings;
    private const int ConeSegments = VapourMath.ConeSegments;
    private const int MaxConeCrafts = VapourMath.MaxConeCrafts;
    private const int ConeVerts = VapourMath.ConeVerts;
    private const int ConeIndices = VapourMath.ConeIndices;
    private const int MaxVertices = VapourMath.MaxVertices;
    private const int MaxIndices = VapourMath.MaxIndices;
    private const int MaxPooledTrails = 48;
    private const int MaxDetachedTrails = VapourMath.MaxDetachedTrails;
    private const int MaxPooledCrafts = 32;
    private const float TileMeters = 12f;
    private const float NearRebuildMeters = 1500f;
    private const float FarRebuildInterval = 0.033f;
    private const float MinEmit = 0.03f;
    private const float CabinFadeMeters = 1.2f;

    private static readonly float[] ConeT = { 0.04f, 0.16f, 0.34f, 0.58f, 0.82f, 0.98f };
    private static readonly float[] ConeRadiusScale = BuildConeRadiusScale();
    private static readonly System.Comparison<Candidate> CandidateOrder = CompareCandidates;

    private static float[] BuildConeRadiusScale()
    {
        var scales = new float[ConeT.Length];
        for (int i = 0; i < ConeT.Length; i++) scales[i] = (float)System.Math.Pow(ConeT[i], 0.9);
        return scales;
    }

    private enum TrailKind : byte
    {
        Tip = 0,
        Sheet = 1,
        Lex = 2,
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct VapourVertex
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
    }

    private struct Evaluated
    {
        public Vector3 Pos;
        public Vector3 Side;
        public float Age01;
        public float Strength;
        public float U;
        public float BirthTime;
    }

    private struct LoadState
    {
        public Vector3 PrevVelocity;
        public float PrevVelTime;
        public float Load;
        public int Seen;
        public bool HasPrev;
    }

    private struct Candidate
    {
        public Aircraft Plane;
        public int Id;
        public float Distance;
        public float Span;
        public float Length;
        public float Cone;
        public float Tip;
        public float Sheet;
        public float Lex;
        public float Score;
    }

    private sealed class VaporTrail
    {
        public readonly Node[] Nodes = new Node[NodeRingCapacity];
        public int Start;
        public int Count;
        public GlobalPosition Last;
        public GlobalPosition LiveHead;
        public float LiveHeadStrength;
        public bool HasLiveHead;
        public float LastBirth;
        public float LastU;
        public float Phase;
        public float Span = 14f;
        public float Life = 1.5f;
        public TrailKind Kind;
        public int Seen;
        public bool Fresh = true;
        public bool Active;
        public bool IsFocus;
    }

    private sealed class Craft
    {
        public Aircraft Plane;
        public readonly Transform[] TipPart = new Transform[2];
        public readonly Vector3[] TipLocal = new Vector3[2];
        public float Span = 14f;
        public float Length = 16f;
        public float Phase;
        public int Seen;
        public float ConeNow;
        public float TipNow;
        public float SheetNow;
        public float LexNow;
        public bool AnchorsReady;
    }

    private readonly Dictionary<int, Craft> crafts = new Dictionary<int, Craft>(32);
    private readonly Dictionary<long, VaporTrail> trails = new Dictionary<long, VaporTrail>(64);
    private readonly Dictionary<int, LoadState> loadStates = new Dictionary<int, LoadState>(32);
    private readonly List<Candidate> candidates = new List<Candidate>(32);
    private readonly List<int> loadGone = new List<int>(16);
    private readonly List<KeyValuePair<int, Craft>> craftGone = new List<KeyValuePair<int, Craft>>(8);
    private readonly List<KeyValuePair<long, VaporTrail>> trailGone = new List<KeyValuePair<long, VaporTrail>>(16);
    private readonly List<VaporTrail> detached = new List<VaporTrail>(16);
    private readonly Stack<VaporTrail> trailPool = new Stack<VaporTrail>(24);
    private readonly Stack<Craft> craftPool = new Stack<Craft>(12);
    private readonly Evaluated[] eval = new Evaluated[NodeRingCapacity + 1];
    private readonly Plane[] frustumPlanes = new Plane[6];

    private Material material;
    private Texture2D texture;
    private GameObject root;
    private Mesh mesh;
    private MeshFilter meshFilter;
    private MeshRenderer meshRenderer;
    private VapourVertex[] vertices;
    private ushort[] indices;
    private Transform boundDatum;

    private int frame;
    private int tipSearchFrame;
    private readonly List<Vector3> tipPoints = new List<Vector3>();
    private int activeCrafts;
    private int packedVertexCount;
    private int packedIndexCount;
    private int zeroVertFrames;
    private byte lastZeroReason;
    private float qualityScale = 1f;
    private int nodeCapacity = NodeRingCapacity;
    private float lastBuildTime = -100f;
    private bool shaderCameraFade;
    private bool orthographicCamera;
    private GlobalPosition eyeGlobal;
    private Vector3 eyeLocalWorld;
    private Vector3 eyeDatumLocal;
    private Vector3 toSunDatum = Vector3.up;
    private float pixelWorldScale;
    private float sunStrength;
    private float sunR, sunG, sunB;
    private float ambientR, ambientG, ambientB;

    internal int Tracked => activeCrafts;
    internal float PeakCone { get; private set; }
    internal float PeakTip { get; private set; }
    internal int Vertices => packedVertexCount;

    internal void Tick(Camera eye, bool enabled, float humidity01, float light, float dt, float now, LevelInfo level)
    {
        if (eye == null) return;
        Transform datum = Datum.origin;
        if (datum == null) { DisableRenderer(); return; }
        if (boundDatum != null && boundDatum != datum) Reset();
        frame++;
        if (now < lastBuildTime) lastBuildTime = -100f;
        ref readonly VisualProfile vp = ref FxBus.Profile;
        byte tier = vp.VapourTier;
        bool activeEnabled = enabled && tier >= 1 && vp.VapourMaxCraft > 0;
        qualityScale = Mathf.Clamp(vp.ParticleScale, 0.5f, 1f);
        int budget = activeEnabled ? Mathf.Min(12, vp.VapourMaxCraft) : 0;
        int cap = activeEnabled ? Mathf.Clamp(vp.VapourMaxNodes, 16, NodeRingCapacity) : 48;
        float farInterval = vp.VapourRateHz > 1f ? Mathf.Max(FarRebuildInterval, 1f / (vp.VapourRateHz * 0.65f)) : FarRebuildInterval;
        nodeCapacity = cap;
        eyeLocalWorld = eye.transform.position;
        eyeGlobal = eyeLocalWorld.ToGlobalPosition();
        eyeDatumLocal = datum.InverseTransformPoint(eyeLocalWorld);
        bool nearGeometry = false;

        if (activeEnabled)
        {
            CollectCandidates(humidity01, dt, now, tier);
            if (candidates.Count > budget) candidates.Sort(CandidateOrder);
            int take = candidates.Count < budget ? candidates.Count : budget;
            for (int i = 0; i < take; i++) StepCraft(candidates[i], dt, now, level, tier, ref nearGeometry);
        }

        PeakCone = 0f;
        PeakTip = 0f;
        activeCrafts = 0;
        craftGone.Clear();
        float nearSq = NearRebuildMeters * NearRebuildMeters;
        foreach (KeyValuePair<int, Craft> pair in crafts)
        {
            Craft craft = pair.Value;
            bool seen = craft.Seen == frame;
            if (seen)
            {
                activeCrafts++;
                if (craft.ConeNow > PeakCone) PeakCone = craft.ConeNow;
                if (craft.TipNow > PeakTip) PeakTip = craft.TipNow;
            }
            else
            {
                craft.ConeNow = VapourMath.Onset(craft.ConeNow, 0f, dt, 0.06f, 0.25f);
                craft.TipNow = VapourMath.Onset(craft.TipNow, 0f, dt, 0.12f, 0.28f);
                craft.SheetNow = VapourMath.Onset(craft.SheetNow, 0f, dt, 0.10f, 0.22f);
                craft.LexNow = VapourMath.Onset(craft.LexNow, 0f, dt, 0.09f, 0.20f);
            }
            if (craft.Plane == null || (!seen && frame - craft.Seen > 600))
            {
                craftGone.Add(pair);
                continue;
            }
            if ((craft.ConeNow > 0.015f || craft.TipNow > 0.015f || craft.SheetNow > 0.015f || craft.LexNow > 0.015f) &&
                (craft.Plane.transform.position - eyeLocalWorld).sqrMagnitude < nearSq)
                nearGeometry = true;
        }
        for (int i = 0; i < craftGone.Count; i++)
        {
            crafts.Remove(craftGone[i].Key);
            if (craftPool.Count < MaxPooledCrafts)
            {
                ResetCraft(craftGone[i].Value);
                craftPool.Push(craftGone[i].Value);
            }
        }

        trailGone.Clear();
        foreach (KeyValuePair<long, VaporTrail> pair in trails)
        {
            VaporTrail trail = pair.Value;
            trail.Active = trail.Seen == frame;
            Expire(trail, now);
            if (trail.Count == 0 && !trail.Active) trailGone.Add(pair);
            else if (trail.Count > 0) nearGeometry = nearGeometry || EndpointNear(trail, nearSq);
        }
        for (int i = 0; i < trailGone.Count; i++)
        {
            trails.Remove(trailGone[i].Key);
            RecycleTrail(trailGone[i].Value);
        }
        for (int i = detached.Count - 1; i >= 0; i--)
        {
            VaporTrail trail = detached[i];
            trail.Active = false;
            Expire(trail, now);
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
        if ((frame & 255) == 0 && loadStates.Count > 0)
        {
            loadGone.Clear();
            foreach (KeyValuePair<int, LoadState> pair in loadStates)
                if (frame - pair.Value.Seen > 600) loadGone.Add(pair.Key);
            for (int i = 0; i < loadGone.Count; i++) loadStates.Remove(loadGone[i]);
        }

        bool hasGeometry = false;
        foreach (Craft craft in crafts.Values)
            if (craft.ConeNow > 0.015f) { hasGeometry = true; break; }
        if (!hasGeometry)
        {
            foreach (VaporTrail trail in trails.Values)
                if (HasRenderableNodes(trail)) { hasGeometry = true; break; }
        }
        if (!hasGeometry)
        {
            for (int i = 0; i < detached.Count; i++)
                if (detached[i].Count >= 2) { hasGeometry = true; break; }
        }
        if (!hasGeometry)
        {
            lastZeroReason = 3;
            DisableRenderer();
            lastBuildTime = now;
            CheckZeroVertexDiagnostic(trails.Count, false, nearGeometry);
            return;
        }
        if (!nearGeometry && now - lastBuildTime < farInterval)
        {
            lastZeroReason = 4;
            CheckZeroVertexDiagnostic(trails.Count, true, nearGeometry);
            return;
        }
        Build(eye, datum, light, now, level);
        CheckZeroVertexDiagnostic(trails.Count, true, nearGeometry);
    }

    private void CheckZeroVertexDiagnostic(int trailCount, bool hasGeometry, bool nearGeometry)
    {
        if (packedVertexCount > 0 || activeCrafts <= 0 || PeakTip < MinEmit)
        {
            zeroVertFrames = 0;
            return;
        }
        if (++zeroVertFrames != 15) return;
        int maxNodes = 0;
        float maxLiveGapSq = 0f;
        foreach (VaporTrail t in trails.Values)
        {
            if (t.Count > maxNodes) maxNodes = t.Count;
            if (t.HasLiveHead)
            {
                float g2 = (t.LiveHead - t.Last).sqrMagnitude;
                if (g2 > maxLiveGapSq) maxLiveGapSq = g2;
            }
        }
        ModLog.WarnOnce("vapour-zero-verts",
            $"Vapour diagnostic: active={activeCrafts} peakTip={PeakTip:0.000} trails={trailCount} maxNodes={maxNodes} liveGapSq={maxLiveGapSq:0.00} hasGeo={hasGeometry} near={nearGeometry} reason={lastZeroReason} mat={(material != null ? material.shader.name : "null")} root={(root != null)}");
    }

    private void CollectCandidates(float humidity01, float dt, float now, byte tier)
    {
        candidates.Clear();
        List<Aircraft> all = UnitRegistry.allAircraft;
        if (all == null) return;
        for (int i = 0; i < all.Count; i++)
        {
            Aircraft plane = all[i];
            if (plane == null || plane.disabled) continue;
            Vector3 at = plane.transform.position;
            float distSq = (at - eyeLocalWorld).sqrMagnitude;
            if (distSq > VapourMath.Reach * VapourMath.Reach) continue;
            float altitude = at.GlobalY();
            // Maritime/coastal baseline floor keeps clear-day high-G vapor & Mach cones visible without altering VapourMath.CondensationGate.
            float effectiveHumidity = SurfaceWakeMath.EffectiveVapourHumidity(humidity01, altitude);
            float gate = VapourMath.CondensationGate(effectiveHumidity, altitude);
            if (gate <= 0.005f) continue;
            float speed = plane.speed;
            float sound = LevelInfo.GetSpeedOfSound(altitude);
            float mach = sound > 1f ? speed / sound : 0f;
            float cone = VapourMath.ConeStrength(mach) * gate;
            int planeId = plane.GetInstanceID();
            float load = LoadFactor(plane, planeId, dt, now);
            float tip = VapourMath.TipStrength(load, speed) * gate;
            float alpha = AircraftReadout.AngleOfAttack(plane);
            float sheet = tier >= 2 ? VapourMath.SheetStrength(load, alpha, speed) * gate : 0f;
            float lexByLoad = VapourMath.TipStrength(load * 0.92f, speed) * 0.72f * gate;
            float lexBySheet = VapourMath.SheetStrength(load * 1.25f, alpha * 1.35f, speed) * gate;
            float lex = tier >= 2 ? (lexByLoad > lexBySheet ? lexByLoad : lexBySheet) : 0f;
            float strongest = cone;
            if (tip > strongest) strongest = tip;
            if (sheet > strongest) strongest = sheet;
            if (lex > strongest) strongest = lex;
            if (strongest < 0.015f) continue;
            float distance = Mathf.Sqrt(distSq);
            crafts.TryGetValue(planeId, out Craft existing);
            bool active = existing != null && existing.Seen >= frame - 2 && (existing.ConeNow + existing.TipNow + existing.SheetNow + existing.LexNow) > 0.03f;
            candidates.Add(new Candidate
            {
                Plane = plane,
                Id = planeId,
                Distance = distance,
                Span = ContrailMath.NormalizeSpan(plane.definition != null ? plane.definition.width : 0f, plane.maxRadius),
                Length = PlaneLength(plane),
                Cone = cone,
                Tip = tip,
                Sheet = sheet,
                Lex = lex,
                Score = VapourMath.SelectionScore(strongest, distance, active),
            });
        }
    }

    // Physics-synced load factor: local aircraft read exact FixedUpdate accel (avoiding >60 FPS velocity aliasing),
    // while remote/AI aircraft differentiate only when replicated/physics linearVelocity actually steps.
    private float LoadFactor(Aircraft plane, int id, float dt, float now)
    {
        Vector3 up = plane.transform.up;
        Rigidbody rb = plane.rb;
        float weight = up.y * (Scalar.Pull / Scalar.G);
        float fallback = weight;
        if (!loadStates.TryGetValue(id, out LoadState state)) state = new LoadState { Load = fallback, PrevVelTime = now };
        float load = state.Load;
        bool sampled = false;
        if (plane.LocalSim)
        {
            float direct = AircraftReadout.LoadFactor(plane);
            if (!float.IsNaN(direct) && !float.IsInfinity(direct))
            {
                load = direct;
                sampled = true;
            }
        }
        if (!sampled && rb != null)
        {
            Vector3 velocity = rb.linearVelocity;
            if (state.HasPrev && state.Seen == frame - 1)
            {
                Vector3 dv = velocity - state.PrevVelocity;
                float elapsed = now - state.PrevVelTime;
                if (dv.sqrMagnitude > 1e-8f && elapsed > 0.002f && elapsed < 0.25f)
                {
                    Vector3 accel = dv * (1f / (elapsed * 9.81f));
                    load = Vector3.Dot(accel, up) + weight;
                    state.PrevVelocity = velocity;
                    state.PrevVelTime = now;
                }
                else if (elapsed >= 0.06f)
                {
                    // Sustained straight flight with genuinely constant velocity decays cleanly back to 1G/bank-cosine.
                    load = fallback;
                    state.PrevVelocity = velocity;
                    state.PrevVelTime = now;
                }
            }
            else
            {
                Pilot pilot = plane.LocalSim && plane.pilots != null && plane.pilots.Length > 0 ? plane.pilots[0] : null;
                load = pilot != null ? pilot.gForce + weight : fallback;
                state.PrevVelocity = velocity;
                state.PrevVelTime = now;
            }
            state.HasPrev = true;
        }
        else if (!sampled && plane.LocalSim && plane.pilots != null && plane.pilots.Length > 0 && plane.pilots[0] != null)
        {
            load = plane.pilots[0].gForce + weight;
        }
        if (float.IsNaN(load) || float.IsInfinity(load)) load = 1f;
        state.Load = VapourMath.SmoothLoad(state.Load, VapourMath.Clamp(load, -2f, 15f), dt);
        state.Seen = frame;
        loadStates[id] = state;
        return state.Load;
    }

    private static float PlaneLength(Aircraft plane)
    {
        float length = plane.definition != null ? plane.definition.length : 0f;
        if (!(length > 2f)) length = plane.maxRadius * 2f;
        return VapourMath.Clamp(length, 6f, 80f);
    }

    private static int CompareCandidates(Candidate a, Candidate b)
    {
        int score = b.Score.CompareTo(a.Score);
        return score != 0 ? score : a.Id.CompareTo(b.Id);
    }

    private void StepCraft(Candidate candidate, float dt, float now, LevelInfo level, byte tier, ref bool nearGeometry)
    {
        Aircraft plane = candidate.Plane;
        if (!crafts.TryGetValue(candidate.Id, out Craft craft) || craft.Plane != plane)
        {
            if (craft != null)
            {
                ResetCraft(craft);
            }
            else if (craftPool.Count > 0)
            {
                craft = craftPool.Pop();
                ResetCraft(craft);
            }
            else
            {
                craft = new Craft();
            }
            craft.Plane = plane;
            craft.Phase = PhaseFor(candidate.Id);
            crafts[candidate.Id] = craft;
        }
        craft.Seen = frame;
        craft.Span = candidate.Span;
        craft.Length = candidate.Length;
        craft.ConeNow = VapourMath.Onset(craft.ConeNow, candidate.Cone, dt, 0.06f, 0.10f);
        craft.TipNow = VapourMath.Onset(craft.TipNow, candidate.Tip, dt, 0.12f, 0.22f);
        craft.SheetNow = VapourMath.Onset(craft.SheetNow, candidate.Sheet, dt, 0.10f, 0.18f);
        craft.LexNow = VapourMath.Onset(craft.LexNow, candidate.Lex, dt, 0.09f, 0.16f);
        if (candidate.Distance < NearRebuildMeters) nearGeometry = true;
        if (craft.TipNow < MinEmit && craft.SheetNow < MinEmit && craft.LexNow < MinEmit) return;
        if (!craft.AnchorsReady)
        {
            // One wing search a frame: aircraft that start to condense together begin their trails a frame apart.
            if (tipSearchFrame == frame) return;
            tipSearchFrame = frame;
            craft.AnchorsReady = true;
            FindTips(plane, craft);
        }
        int id = candidate.Id;
        Transform t = plane.transform;
        bool isFocus = ReferenceEquals(plane, FxFrame.FollowingUnit) || GameManager.IsLocalAircraft(plane);
        bool wantTip = craft.TipNow >= MinEmit, wantSheet = craft.SheetNow >= MinEmit, wantLex = tier >= 2 && craft.LexNow >= MinEmit;
        for (int i = 0; i < 2; i++)
        {
            Vector3 tip = TipAt(plane, t, craft, i);
            if (wantTip)
                EmitTrail(TrailKey(id, i), TrailKind.Tip, craft.Phase + i * 1.13f, craft, tip, craft.TipNow, now, level, candidate.Distance, isFocus);
            if (wantSheet)
            {
                Vector3 sheet = SheetAt(t, craft, i, tip);
                EmitTrail(TrailKey(id, 2 + i), TrailKind.Sheet, craft.Phase + 2.4f + i * 1.13f, craft, sheet, craft.SheetNow, now, level, candidate.Distance, isFocus);
            }
            if (wantLex)
            {
                EmitTrail(TrailKey(id, 4 + i), TrailKind.Lex, craft.Phase + 4.1f + i * 1.13f, craft, LexAt(plane, craft, i), craft.LexNow, now, level, candidate.Distance, isFocus);
            }
        }
    }

    private static long TrailKey(int aircraftId, int slot)
    {
        return ((long)(uint)aircraftId << 3) | (uint)slot;
    }

    private static float PhaseFor(int id)
    {
        uint hash = unchecked((uint)id * 2654435761u);
        return (hash & 0xFFFFu) * (6.2831853f / 65536f);
    }

    private static Vector3 TipAt(Aircraft plane, Transform t, Craft craft, int index)
    {
        Transform part = craft.TipPart[index];
        if (part != null && AircraftParts.OwnerOf(part) == plane) return part.TransformPoint(craft.TipLocal[index]);
        float half = craft.Span * 0.5f;
        return t.position + t.right * ((index == 0 ? -1f : 1f) * half * 0.97f) - t.forward * 1.5f;
    }

    private static Vector3 SheetAt(Transform t, Craft craft, int index, Vector3 tip)
    {
        float side = index == 0 ? -1f : 1f;
        float half = craft.Span * 0.5f;
        return tip - t.right * (side * half * 0.46f) + t.up * (half * 0.035f) + t.forward * (craft.Length * 0.04f);
    }

    // High-AoA LEX / wing-root strake vortex anchored inboard along the forward fuselage chine.
    private static Vector3 LexAt(Aircraft plane, Craft craft, int index)
    {
        Transform t = plane.transform;
        float side = index == 0 ? -1f : 1f;
        return t.position
            + t.right * (side * Mathf.Clamp(craft.Span * 0.12f, 0.85f, 3.2f))
            + t.up * Mathf.Clamp(craft.Span * 0.045f, 0.25f, 1.1f)
            + t.forward * (craft.Length * 0.12f);
    }

    private void EmitTrail(long key, TrailKind kind, float phase, Craft craft, Vector3 localAt, float strength,
        float now, LevelInfo level, float distance, bool isFocus)
    {
        if (!trails.TryGetValue(key, out VaporTrail trail))
        {
            trail = AcquireTrail(kind, phase);
            trails[key] = trail;
        }
        trail.Seen = frame;
        trail.Span = craft.Span;
        trail.IsFocus = isFocus;
        float life = kind == TrailKind.Tip ? VapourMath.TipLifetime(craft.Span) : VapourMath.SheetLifetime;
        trail.Life = life;
        GlobalPosition global = localAt.ToGlobalPosition();
        // Keep the moving wingtip/strake head pinned to the airframe every frame so high-FPS trails never detach.
        trail.LiveHead = global;
        trail.LiveHeadStrength = strength;
        trail.HasLiveHead = true;
        float spacing = VapourMath.NodeSpacing(craft.Span, distance, qualityScale);
        float nodeU = 0f;
        if (!trail.Fresh)
        {
            float gap = (global - trail.Last).magnitude;
            float since = now - trail.LastBirth;
            if (gap < spacing) return;
            if (gap > spacing * 8f || since > (kind == TrailKind.Tip ? 0.8f : 0.45f))
            {
                if (trail.Count >= 2)
                {
                    // Detach the existing trail so it finishes fading out naturally instead of popping in one frame.
                    trail.Active = false;
                    trail.HasLiveHead = false;
                    if (detached.Count >= MaxDetachedTrails)
                    {
                        RecycleTrail(detached[0]);
                        detached.RemoveAt(0);
                    }
                    detached.Add(trail);
                    trail = AcquireTrail(kind, phase);
                    trail.Seen = frame;
                    trail.Span = craft.Span;
                    trail.IsFocus = isFocus;
                    trail.Life = life;
                    trail.LiveHead = global;
                    trail.LiveHeadStrength = strength;
                    trail.HasLiveHead = true;
                    trails[key] = trail;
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
        Vector3 wind = level != null ? level.GetWind(global) : Vector3.zero;
        var node = new Node
        {
            Birth = global,
            Wind = wind,
            BirthTime = now,
            U = nodeU,
            Strength = strength,
        };
        ContrailMath.RingPush(ref trail.Start, ref trail.Count, nodeCapacity, NodeRingCapacity, out int writeIndex);
        trail.Nodes[writeIndex] = node;
        trail.Last = global;
        trail.LastBirth = now;
        trail.LastU = nodeU;
        trail.Fresh = false;
    }

    private static void Expire(VaporTrail trail, float now)
    {
        while (trail.Count > 0)
        {
            ref Node oldest = ref trail.Nodes[trail.Start];
            float age = now - oldest.BirthTime;
            if (age < trail.Life) break;
            trail.Start = (trail.Start + 1) % NodeRingCapacity;
            trail.Count--;
        }
    }

    private bool EndpointNear(VaporTrail trail, float nearSq)
    {
        ref Node head = ref trail.Nodes[(trail.Start + trail.Count - 1) % NodeRingCapacity];
        ref Node tail = ref trail.Nodes[trail.Start];
        ref Node mid = ref trail.Nodes[(trail.Start + trail.Count / 2) % NodeRingCapacity];
        return (head.Birth - eyeGlobal).sqrMagnitude < nearSq ||
               (tail.Birth - eyeGlobal).sqrMagnitude < nearSq ||
               (mid.Birth - eyeGlobal).sqrMagnitude < nearSq;
    }

    private void Build(Camera eye, Transform datum, float light, float now, LevelInfo level)
    {
        if (!EnsureRoot(datum)) { lastZeroReason = 5; return; }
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
            Vector3 toSun = datum.InverseTransformDirection(-sun.transform.forward);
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
            sunStrength = 0f;
            sunR = sunG = sunB = 0f;
        }

        GeometryUtility.CalculateFrustumPlanes(eye, frustumPlanes);
        Matrix4x4 datumWorld = datum.localToWorldMatrix;
        Matrix4x4 datumInv = datum.worldToLocalMatrix;
        packedVertexCount = 0;
        packedIndexCount = 0;
        Vector3 min = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
        Vector3 max = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);

        int cones = 0;
        foreach (Craft craft in crafts.Values)
        {
            if (craft.ConeNow <= 0.015f) continue;
            if (cones >= MaxConeCrafts) break;
            if (PackCone(craft, datum, in datumWorld, in datumInv, now, ref min, ref max)) cones++;
        }
        for (int pass = 0; pass < 2; pass++)
        {
            bool activePass = pass == 0;
            foreach (VaporTrail trail in trails.Values)
            {
                if (trail.Active != activePass || !HasRenderableNodes(trail)) continue;
                PackTrail(trail, in datumWorld, in datumInv, now, ref min, ref max);
            }
            if (!activePass)
            {
                for (int i = 0; i < detached.Count; i++)
                {
                    if (detached[i].Count >= 2) PackTrail(detached[i], in datumWorld, in datumInv, now, ref min, ref max);
                }
            }
        }

        if (packedVertexCount == 0 || packedIndexCount == 0)
        {
            if (lastZeroReason == 0) lastZeroReason = 6;
            DisableRenderer();
            lastBuildTime = now;
            return;
        }
        lastZeroReason = 0;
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

    private bool PackCone(Craft craft, Transform datum, in Matrix4x4 datumWorld, in Matrix4x4 datumInv, float now, ref Vector3 min, ref Vector3 max)
    {
        Aircraft plane = craft.Plane;
        if (plane == null) return false;
        Transform t = plane.transform;
        if (t == null) return false;
        if (!VapourMath.FitsBuffer(packedVertexCount, ConeVerts, packedIndexCount, ConeIndices)) return false;
        float span = craft.Span;
        float length = craft.Length;
        float baseRadius = VapourMath.ConeBaseRadius(span, length);
        Vector3 right = datum.InverseTransformDirection(t.right);
        Vector3 up = datum.InverseTransformDirection(t.up);
        Vector3 forward = datum.InverseTransformDirection(t.forward);
        Vector3 center = datumInv.MultiplyPoint3x4(t.position);
        Vector3 apexCenter = center + forward * (length * 0.10f);
        Vector3 baseCenter = center - forward * (length * 0.38f);
        float camDist = (center - eyeDatumLocal).magnitude;
        float clear = Mathf.Clamp01((camDist - CabinFadeMeters) / Mathf.Max(3f, baseRadius + length * 0.15f));
        if (clear <= 0.01f) return false;
        float bound = baseRadius + length * 0.55f;
        var pad = new Vector3(bound, bound, bound);
        Bounds worldBounds = DatumBounds(in datumWorld, center - pad, center + pad);
        if (!GeometryUtility.TestPlanesAABB(frustumPlanes, worldBounds)) return false;

        int baseVertex = packedVertexCount;
        // Crisper Prandtl-Glauert transonic condensation disc: sharp forward shock face tapering smoothly aft.
        float coneAlpha = 0.44f * craft.ConeNow * clear;
        for (int ring = 0; ring < ConeRings; ring++)
        {
            float tr = ConeT[ring];
            float ringRadius = baseRadius * ConeRadiusScale[ring];
            Vector3 ringCenter = apexCenter + (baseCenter - apexCenter) * tr;
            float axialFade = VapourMath.Smooth01(tr / 0.14f) * (1f - VapourMath.Smooth01((tr - 0.72f) / 0.28f));
            for (int seg = 0; seg <= ConeSegments; seg++)
            {
                float angle = (seg == ConeSegments ? 0f : seg) * (6.2831853f / ConeSegments);
                float wave = 1f + 0.05f * Mathf.Sin(angle * 3f + tr * 6.5f + now * 2.7f);
                float rr = ringRadius * wave;
                Vector3 p = ringCenter + right * (Mathf.Cos(angle) * rr) + up * (Mathf.Sin(angle) * rr * 0.82f);
                float angleVar = 0.88f + 0.12f * Mathf.Sin(angle * 2f + tr * 5f + now * 0.8f);
                float alpha = coneAlpha * axialFade * angleVar;
                float dist = (p - eyeDatumLocal).magnitude;
                float pixelWorld = orthographicCamera ? 0f : pixelWorldScale * dist;
                if (pixelWorld > 0.0001f && rr * 2f < pixelWorld * 1.1f) alpha *= 0.35f;
                Vector3 toNode = dist > 0.001f ? (p - eyeDatumLocal) * (1f / dist) : Vector3.forward;
                float forwardScatter = VapourMath.Clamp01(Vector3.Dot(toNode, toSunDatum));
                float scatter = forwardScatter * forwardScatter * forwardScatter;
                alpha = Mathf.Clamp01(alpha * (0.85f + 0.25f * scatter * sunStrength) * VapourMath.FarFade(dist));
                float lightTerm = sunStrength * (0.78f + 0.22f * scatter);
                ref VapourVertex vertex = ref vertices[packedVertexCount++];
                vertex.X = p.x; vertex.Y = p.y; vertex.Z = p.z;
                vertex.R = Byte(ambientR + sunR * lightTerm);
                vertex.G = Byte(ambientG + sunG * lightTerm);
                vertex.B = Byte(ambientB + sunB * lightTerm);
                vertex.A = Byte(alpha);
                vertex.U = ((float)seg / ConeSegments) * 3f + now * 0.07f;
                vertex.V = 0.03f + 0.44f * tr;
                if (p.x < min.x) min.x = p.x;
                if (p.y < min.y) min.y = p.y;
                if (p.z < min.z) min.z = p.z;
                if (p.x > max.x) max.x = p.x;
                if (p.y > max.y) max.y = p.y;
                if (p.z > max.z) max.z = p.z;
            }
        }
        int stride = ConeSegments + 1;
        for (int ring = 0; ring < ConeRings - 1; ring++)
        {
            int a = baseVertex + ring * stride;
            int b = a + stride;
            for (int seg = 0; seg < ConeSegments; seg++)
            {
                int i00 = a + seg;
                int i01 = i00 + 1;
                int i10 = b + seg;
                int i11 = i10 + 1;
                indices[packedIndexCount++] = (ushort)i00;
                indices[packedIndexCount++] = (ushort)i10;
                indices[packedIndexCount++] = (ushort)i11;
                indices[packedIndexCount++] = (ushort)i00;
                indices[packedIndexCount++] = (ushort)i11;
                indices[packedIndexCount++] = (ushort)i01;
            }
        }
        return true;
    }

    private static bool HasRenderableNodes(VaporTrail trail)
    {
        if (trail.Count >= 2) return true;
        return trail.Active && trail.Count == 1 && trail.HasLiveHead && (trail.LiveHead - trail.Last).sqrMagnitude > 0.04f;
    }

    private void PackTrail(VaporTrail trail, in Matrix4x4 datumWorld, in Matrix4x4 datumInv, float now, ref Vector3 min, ref Vector3 max)
    {
        int committed = trail.Count;
        if (committed > nodeCapacity) committed = nodeCapacity;
        bool appendLive = trail.Active && trail.HasLiveHead && committed > 0 && (trail.LiveHead - trail.Last).sqrMagnitude > 0.04f;
        int keep = committed + (appendLive ? 1 : 0);
        if (keep < 2) return;
        int neededVertices = keep * VertsPerNode;
        int neededIndices = (keep - 1) * IndicesPerSegment;
        if (!VapourMath.FitsBuffer(packedVertexCount, neededVertices, packedIndexCount, neededIndices)) return;
        int first = (trail.Start + (trail.Count - committed)) % NodeRingCapacity;
        Vector3 worldMin = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
        Vector3 worldMax = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
        bool tip = trail.Kind == TrailKind.Tip || trail.Kind == TrailKind.Lex;
        for (int i = 0; i < committed; i++)
        {
            Node node = trail.Nodes[(first + i) % NodeRingCapacity];
            float age = now - node.BirthTime;
            if (age < 0f) age = 0f;
            float u = trail.Life > 0f ? Mathf.Clamp01(age / trail.Life) : 1f;
            VapourMath.Wobble(node.BirthTime, age, trail.Phase, trail.Span, out float wx, out float wy, out float wz);
            float sink = VapourMath.VortexSink(age, trail.Span) * (tip ? 1f : 0.25f);
            Vector3 drift = node.Wind * age + new Vector3(wx, wy - sink, wz);
            GlobalPosition current = node.Birth + drift;
            Vector3 worldPos = current.ToLocalPosition();
            Vector3 local = datumInv.MultiplyPoint3x4(worldPos);
            eval[i] = new Evaluated
            {
                Pos = local,
                Age01 = u,
                Strength = node.Strength,
                U = node.U,
                BirthTime = node.BirthTime,
            };
            if (worldPos.x < worldMin.x) worldMin.x = worldPos.x;
            if (worldPos.y < worldMin.y) worldMin.y = worldPos.y;
            if (worldPos.z < worldMin.z) worldMin.z = worldPos.z;
            if (worldPos.x > worldMax.x) worldMax.x = worldPos.x;
            if (worldPos.y > worldMax.y) worldMax.y = worldPos.y;
            if (worldPos.z > worldMax.z) worldMax.z = worldPos.z;
        }
        if (appendLive)
        {
            float headGap = (trail.LiveHead - trail.Last).magnitude;
            Vector3 headWorld = trail.LiveHead.ToLocalPosition();
            Vector3 headLocal = datumInv.MultiplyPoint3x4(headWorld);
            // Tiny non-zero age keeps the moving wingtip head smoothly anchored without hitting TipDensity(0)==0.
            float headAge01 = trail.Life > 0f ? Mathf.Clamp(0.014f / trail.Life, 0.008f, 0.03f) : 0.012f;
            eval[committed] = new Evaluated
            {
                Pos = headLocal,
                Age01 = headAge01,
                Strength = trail.LiveHeadStrength,
                U = trail.LastU + headGap / TileMeters,
                BirthTime = now,
            };
            if (headWorld.x < worldMin.x) worldMin.x = headWorld.x;
            if (headWorld.y < worldMin.y) worldMin.y = headWorld.y;
            if (headWorld.z < worldMin.z) worldMin.z = headWorld.z;
            if (headWorld.x > worldMax.x) worldMax.x = headWorld.x;
            if (headWorld.y > worldMax.y) worldMax.y = headWorld.y;
            if (headWorld.z > worldMax.z) worldMax.z = headWorld.z;
        }
        float pad = (tip ? VapourMath.TipVeilWidth(trail.Span, 1f) : VapourMath.SheetVeilWidth(1f)) * 0.65f + 2.5f;
        var padVector = new Vector3(pad, pad, pad);
        var worldBounds = new Bounds();
        worldBounds.SetMinMax(worldMin - padVector, worldMax + padVector);
        if (!trail.IsFocus && worldBounds.SqrDistance(eyeLocalWorld) > 450f * 450f &&
            !GeometryUtility.TestPlanesAABB(frustumPlanes, worldBounds))
        {
            lastZeroReason = 7;
            return;
        }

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
        float headFade = VapourMath.HeadFade(trail.Active, now - trail.LastBirth);
        AppendStrip(keep, false, headFade, trail.Kind, trail.Span, ref min, ref max);
        AppendStrip(keep, true, headFade, trail.Kind, trail.Span, ref min, ref max);
    }

    private void AppendStrip(int keep, bool veil, float headFade, TrailKind kind, float span, ref Vector3 min, ref Vector3 max)
    {
        int baseVertex = packedVertexCount;
        bool tip = kind == TrailKind.Tip;
        bool lex = kind == TrailKind.Lex;
        float baseAlpha = tip ? (veil ? 0.42f : 0.82f) : lex ? (veil ? 0.36f : 0.66f) : (veil ? 0.36f : 0.28f);
        float vStart = veil ? 0.03f : 0.53f;
        float uOffset = veil ? 0.31f : 0f;
        for (int i = 0; i < keep; i++)
        {
            ref Evaluated node = ref eval[i];
            float u = node.Age01;
            float density = ((tip || lex) ? VapourMath.TipDensity(u) : VapourMath.SheetDensity(u)) *
                node.Strength * VapourMath.HeadTipFade(i, keep, headFade) * VapourMath.TailFade(i, keep);
            float width = tip
                ? (veil ? VapourMath.TipVeilWidth(span, u) : VapourMath.TipCoreWidth(span, u))
                : lex
                    ? (veil ? VapourMath.TipVeilWidth(span, u) * 0.85f : VapourMath.TipCoreWidth(span, u) * 0.80f)
                    : (veil ? VapourMath.SheetVeilWidth(u) : VapourMath.SheetCoreWidth(u));
            float dist = (node.Pos - eyeDatumLocal).magnitude;
            float pixelWorld = orthographicCamera ? 0f : pixelWorldScale * dist;
            float visibleWidth = VapourMath.MinWidth(width, pixelWorld, 1.0f, out float widthAlpha);
            float alpha = baseAlpha * density * widthAlpha * VapourMath.FarFade(dist);
            if (!shaderCameraFade) alpha *= ContrailMath.NearFade(dist);
            if (density <= 0f || visibleWidth <= 0f) alpha = 0f;
            Vector3 toNode = dist > 0.001f ? (node.Pos - eyeDatumLocal) * (1f / dist) : Vector3.forward;
            float forward = Mathf.Clamp01(Vector3.Dot(toNode, toSunDatum));
            float scatter = forward * forward * forward;
            alpha = Mathf.Clamp01(alpha * (0.85f + 0.25f * scatter * sunStrength));
            float sunSide = Vector3.Dot(node.Side, toSunDatum);
            float half = visibleWidth * 0.5f;
            float lightTerm = sunStrength * (0.78f + 0.22f * scatter);
            for (int col = 0; col < 3; col++)
            {
                float across = col - 1f;
                float edgeAlpha = col == 1 ? 1f : (veil ? 0.88f : 0.82f);
                float sunShade = 0.82f + 0.18f * across * sunSide;
                Vector3 p = node.Pos + node.Side * (half * across);
                ref VapourVertex vertex = ref vertices[packedVertexCount + col];
                vertex.X = p.x; vertex.Y = p.y; vertex.Z = p.z;
                vertex.R = Byte(ambientR + sunR * lightTerm * sunShade);
                vertex.G = Byte(ambientG + sunG * lightTerm * sunShade);
                vertex.B = Byte(ambientB + sunB * lightTerm * sunShade);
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

    private void FindTips(Aircraft a, Craft c)
    {
        Transform root = a.transform;
        float[] best = { 0.5f, 0.5f };
        List<AeroPart> wings = AircraftParts.Find<AeroPart>(a);
        for (int w = 0; w < wings.Count; w++)
        {
            AeroPart wing = wings[w];
            if (wing == null || wing.WingArea <= 0f) continue;
            filterScratch.Clear();
            wing.GetComponentsInChildren(true, filterScratch);
            for (int f = 0; f < filterScratch.Count; f++)
            {
                MeshFilter mf = filterScratch[f];
                if (mf == null || !mf.gameObject.activeInHierarchy) continue;
                MeshRenderer mr = mf.GetComponent<MeshRenderer>();
                if (mr != null && !mr.enabled) continue;
                Mesh mesh = mf.sharedMesh;
                if (mesh == null || mf.GetComponentInParent<UnitPart>() != wing) continue;
                Transform mt = mf.transform;
                Matrix4x4 m = root.worldToLocalMatrix * mt.localToWorldMatrix;
                Bounds b = mesh.bounds;
                // The box holds every vertex, so one that ends inboard of both tips found so far cannot move either.
                float x = m.MultiplyPoint3x4(b.center).x;
                float wide = Mathf.Abs(m.m00) * b.extents.x + Mathf.Abs(m.m01) * b.extents.y + Mathf.Abs(m.m02) * b.extents.z + 0.01f;
                if (wide - x <= best[0] && wide + x <= best[1]) continue;
                if (mesh.isReadable) mesh.GetVertices(tipPoints);
                else
                {
                    tipPoints.Clear();
                    for (int k = 0; k < 8; k++)
                        tipPoints.Add(b.center + Vector3.Scale(b.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1)));
                }
                for (int i = 0; i < 2; i++)
                {
                    float side = i == 0 ? -1f : 1f;
                    if (!Outer(tipPoints, m, side, out Vector3 tip, out float reach) || reach <= best[i]) continue;
                    best[i] = reach;
                    c.TipPart[i] = wing.transform;
                    c.TipLocal[i] = wing.transform.InverseTransformPoint(mt.TransformPoint(tip));
                }
            }
        }
    }

    private static bool Outer(List<Vector3> pts, Matrix4x4 m, float side, out Vector3 tip, out float reach)
    {
        tip = Vector3.zero;
        reach = 0f;
        if (pts.Count == 0) return false;
        float max = float.MinValue;
        for (int k = 0; k < pts.Count; k++) max = Mathf.Max(max, m.MultiplyPoint3x4(pts[k]).x * side);
        float aft = float.MaxValue;
        for (int k = 0; k < pts.Count; k++)
        {
            Vector3 p = m.MultiplyPoint3x4(pts[k]);
            if (p.x * side < max - 0.25f || p.z >= aft) continue;
            aft = p.z;
            tip = pts[k];
        }
        reach = max;
        return true;
    }

    private static byte Byte(float value)
    {
        return (byte)(Mathf.Clamp01(value) * 255f + 0.5f);
    }

    private static Bounds DatumBounds(in Matrix4x4 datumWorld, Vector3 localMin, Vector3 localMax)
    {
        Vector3 worldMin = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
        Vector3 worldMax = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
        for (int i = 0; i < 8; i++)
        {
            Vector3 corner = new Vector3(
                (i & 1) == 0 ? localMin.x : localMax.x,
                (i & 2) == 0 ? localMin.y : localMax.y,
                (i & 4) == 0 ? localMin.z : localMax.z);
            Vector3 world = datumWorld.MultiplyPoint3x4(corner);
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
        root = new GameObject("BoscaliVapour") { hideFlags = HideFlags.DontSave };
        root.transform.SetParent(datum, false);
        root.transform.localPosition = Vector3.zero;
        root.transform.localRotation = Quaternion.identity;
        root.transform.localScale = Vector3.one;
        root.layer = 0;
        meshFilter = root.AddComponent<MeshFilter>();
        meshRenderer = root.AddComponent<MeshRenderer>();
        mesh = new Mesh { name = "BoscaliVapour", hideFlags = HideFlags.HideAndDontSave };
        mesh.MarkDynamic();
        mesh.SetVertexBufferParams(MaxVertices,
            new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2));
        mesh.SetIndexBufferParams(MaxIndices, IndexFormat.UInt16);
        mesh.subMeshCount = 1;
        vertices = new VapourVertex[MaxVertices];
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
        Shader shader = Shader.Find("CloudAware/Particles/Unlit");
        if (shader == null) shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (shader == null) shader = Shader.Find("Particles/Standard Unlit");
        if (shader == null) shader = Shader.Find("Sprites/Default");
        if (!MaterialPool.IsUsable(shader))
        {
            ModLog.WarnOnce("vapour-shader", "Vapour: no supported transparent particle shader found; aerodynamic vapour is off.");
            return false;
        }
        if (texture == null) texture = BuildTexture();
        material = new Material(shader)
        {
            name = "BoscaliVapour",
            hideFlags = HideFlags.HideAndDontSave,
            renderQueue = (int)RenderQueue.Transparent,
        };
        material.SetOverrideTag("RenderType", "Transparent");
        Set(material, ShaderIds.Surface, 1f);
        Set(material, ShaderIds.Blend, 0f);
        Set(material, ShaderIds.SrcBlend, (float)BlendMode.SrcAlpha);
        Set(material, ShaderIds.DstBlend, (float)BlendMode.OneMinusSrcAlpha);
        Set(material, ShaderIds.SrcBlendAlpha, (float)BlendMode.SrcAlpha);
        Set(material, ShaderIds.DstBlendAlpha, (float)BlendMode.OneMinusSrcAlpha);
        Set(material, ShaderIds.ZWrite, 0f);
        Set(material, ShaderIds.ZTest, (float)CompareFunction.LessEqual);
        Set(material, ShaderIds.Cull, (float)CullMode.Off);
        Set(material, ShaderIds.AlphaClip, 0f);
        Set(material, ShaderIds.ColorMode, 0f);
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
        shaderCameraFade = material.HasProperty(ShaderIds.CameraFadingEnabled) && material.HasProperty(ShaderIds.CameraFadeParams);
        if (shaderCameraFade)
        {
            const float nearFade = 1.2f;
            const float farFade = 8f;
            Set(material, ShaderIds.CameraFadingEnabled, 1f);
            Set(material, ShaderIds.CameraNearFadeDistance, nearFade);
            Set(material, ShaderIds.CameraFarFadeDistance, farFade);
            material.SetVector(ShaderIds.CameraFadeParams, new Vector4(nearFade, 1f / (farFade - nearFade), 0f, 0f));
            material.EnableKeyword("_FADING_ON");
        }
        return true;
    }

    private readonly List<MeshFilter> filterScratch = new List<MeshFilter>(16);

    private static void Set(Material target, int propertyId, float value)
    {
        if (target.HasProperty(propertyId)) target.SetFloat(propertyId, value);
    }

    private static Texture2D BuildTexture()
    {
        const int width = 128;
        const int height = 64;
        var tex = new Texture2D(width, height, TextureFormat.RGBA32, true, false)
        {
            name = "BoscaliVapour",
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
            float profile = Mathf.Pow(Mathf.Sin(Mathf.PI * local), core ? 0.85f : 1.9f);
            for (int x = 0; x < width; x++)
            {
                float u = (x + 0.5f) / width;
                float wisp = 0.5f + 0.5f * (
                    0.40f * Mathf.Sin(4f * Mathf.PI * u + 0.4f) +
                    0.28f * Mathf.Sin(6f * Mathf.PI * u + 1.3f) +
                    0.20f * Mathf.Sin(10f * Mathf.PI * u + 2.1f) +
                    0.12f * Mathf.Sin(14f * Mathf.PI * u + 0.8f));
                float strand = core ? 0.85f + 0.15f * Mathf.Clamp01(wisp) : 0.50f + 0.50f * Mathf.Clamp01(wisp);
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

    private VaporTrail AcquireTrail(TrailKind kind, float phase)
    {
        VaporTrail trail = trailPool.Count > 0 ? trailPool.Pop() : new VaporTrail();
        ResetTrail(trail);
        trail.Kind = kind;
        trail.Phase = phase;
        return trail;
    }

    private void RecycleTrail(VaporTrail trail)
    {
        if (trailPool.Count >= MaxPooledTrails) return;
        ResetTrail(trail);
        trailPool.Push(trail);
    }

    private static void ResetTrail(VaporTrail trail)
    {
        trail.Start = 0;
        trail.Count = 0;
        trail.Last = default;
        trail.LiveHead = default;
        trail.LiveHeadStrength = 0f;
        trail.HasLiveHead = false;
        trail.LastBirth = 0f;
        trail.LastU = 0f;
        trail.Phase = 0f;
        trail.Span = 14f;
        trail.Life = 1.5f;
        trail.Kind = TrailKind.Tip;
        trail.Seen = 0;
        trail.Fresh = true;
        trail.Active = false;
        trail.IsFocus = false;
    }

    private static void ResetCraft(Craft craft)
    {
        craft.Plane = null;
        craft.TipPart[0] = null;
        craft.TipPart[1] = null;
        craft.TipLocal[0] = Vector3.zero;
        craft.TipLocal[1] = Vector3.zero;
        craft.Span = 14f;
        craft.Length = 16f;
        craft.Phase = 0f;
        craft.Seen = 0;
        craft.ConeNow = 0f;
        craft.TipNow = 0f;
        craft.SheetNow = 0f;
        craft.LexNow = 0f;
        craft.AnchorsReady = false;
    }

    internal void Reset()
    {
        ResetRoot();
        foreach (VaporTrail trail in trails.Values)
            RecycleTrail(trail);
        trails.Clear();
        for (int i = 0; i < detached.Count; i++)
            RecycleTrail(detached[i]);
        detached.Clear();
        foreach (Craft craft in crafts.Values)
        {
            if (craftPool.Count >= MaxPooledCrafts) break;
            ResetCraft(craft);
            craftPool.Push(craft);
        }
        crafts.Clear();
        loadStates.Clear();
        candidates.Clear();
        loadGone.Clear();
        craftGone.Clear();
        trailGone.Clear();
        frame = 0;
        tipSearchFrame = 0;
        activeCrafts = 0;
        PeakCone = 0f;
        PeakTip = 0f;
        packedVertexCount = 0;
        packedIndexCount = 0;
        zeroVertFrames = 0;
        lastZeroReason = 0;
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
        craftPool.Clear();
        if (material != null) UnityEngine.Object.Destroy(material);
        if (texture != null) UnityEngine.Object.Destroy(texture);
        material = null;
        texture = null;
    }
}
