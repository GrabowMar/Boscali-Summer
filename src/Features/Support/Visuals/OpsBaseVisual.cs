using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Support.Domain;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Visuals;

/// <summary>
/// Dresses every FOB this machine knows in its field kit and continuous FOB-wide terrain-draped compound surface.
/// Newly built props play a smooth unpack animation individually, then collapse automatically via
/// <see cref="OpsBaseBatcher"/> into two static multi-submesh objects per FOB (hero shadow casters + detail clutter)
/// so a full 320-prop fortified fortress renders in ~3 MeshRenderers instead of 320 GameObjects. Destroyed module
/// plots display charred rubble craters, scorched ground, initial fireballs, and rising black smoke plumes.
/// </summary>
internal sealed class OpsBaseVisual : MonoBehaviour, ISceneService
{
    internal static OpsBaseVisual Active { get; private set; }
    internal static readonly string[] Prefabs = PrefabNames();

    internal const float PollIntervalS = 0.5f;
    private const float UnpackS = 1.4f, FoldS = 0.7f, StaggerS = 0.045f, MaxStaggerS = 1.2f;
    private const float MaxTiltDeg = 8f, MaxPadTiltDeg = 12f, MaxPadLiftM = 0.24f, SinkM = 0.04f, ForestWaitS = 30f;
    private const float NearM = 3000f, RetryS = 10f;
    private const int MaxRuinPlumesPerBase = 4;
    private const float RuinPlumeCullDistSq = 4500f * 4500f;

    private sealed class Placed
    {
        public int BaseId;
        public long Key;
        public OpsProp Prop;
        public Transform T;
        public Vector3 Scale;
        public GlobalPosition GlobalPos;
        public Quaternion WorldRot;
        public float Start;
        public bool Folding, Animating;
    }

    private sealed class RuinPlume
    {
        public byte Module;
        public GameObject Go;
        public GlobalPosition GlobalPos;
        public bool Sleeping;
    }

    private sealed class Dressed
    {
        public int BaseId;
        public long Pose;
        public long Signature;
        public long GroundSignature;
        public float RetryAt;
        public Transform Root;
        public GlobalPosition OriginGlobal;
        public OpsTerrain Terrain;
        public OpsBaseGround.Surface Ground;
        public OpsBaseBatcher.Baked StaticBatch;
        public bool NeedsBake;
        public bool HasInitializedLostMask;
        public uint KnownLostMask, StoodMask;
        public readonly Dictionary<long, OpsBaseBatcher.SettledSpec> Settled = new Dictionary<long, OpsBaseBatcher.SettledSpec>(256);
        public readonly Dictionary<long, Placed> Props = new Dictionary<long, Placed>(64);
        public readonly List<RuinPlume> Plumes = new List<RuinPlume>(MaxRuinPlumesPerBase);

        public void DisposeAll()
        {
            if (Ground != null) { Ground.Dispose(); Ground = null; }
            if (StaticBatch != null) { StaticBatch.Dispose(); StaticBatch = null; }
            ClearPlumes();
            Settled.Clear();
            Props.Clear();
            if (Root != null) { Destroy(Root.gameObject); Root = null; }
        }

        public void ClearPlumes()
        {
            for (int i = 0; i < Plumes.Count; i++)
                if (Plumes[i].Go != null) Destroy(Plumes[i].Go);
            Plumes.Clear();
        }
    }

    private readonly Dictionary<int, Dressed> bases = new Dictionary<int, Dressed>(8);
    private readonly List<Placed> animating = new List<Placed>(96);
    private readonly List<OpsPiece> pieces = new List<OpsPiece>(256);
    private readonly List<OpsPlot> plots = new List<OpsPlot>(20);
    private readonly HashSet<long> wanted = new HashSet<long>();
    private readonly List<long> dropKeys = new List<long>(32);
    private readonly HashSet<int> seen = new HashSet<int>();
    private readonly List<int> goneIds = new List<int>(4);
    private readonly List<OpsBaseBatcher.SettledSpec> bakeScratch = new List<OpsBaseBatcher.SettledSpec>(256);
    private readonly List<OpsBaseBatcher.SettledSpec> unbatchedScratch = new List<OpsBaseBatcher.SettledSpec>(16);
    private readonly List<MeshRenderer> rendererScratch = new List<MeshRenderer>(16);
    private readonly float[] corner = new float[4];
    private float failedUntil;

    private void Awake() => Active = this;

    internal int ActivePropCount(int baseId) =>
        bases.TryGetValue(baseId, out Dressed d) ? d.Settled.Count + d.Props.Count : 0;

    internal int ActiveRendererCount(int baseId)
    {
        if (!bases.TryGetValue(baseId, out Dressed d) || d.Root == null) return 0;
        rendererScratch.Clear();
        d.Root.GetComponentsInChildren(false, rendererScratch);
        int n = 0;
        for (int i = 0; i < rendererScratch.Count; i++)
            if (rendererScratch[i] != null && rendererScratch[i].enabled) n++;
        rendererScratch.Clear();
        return n;
    }

    public void ResetForScene()
    {
        foreach (Dressed d in bases.Values) d.DisposeAll();
        bases.Clear();
        animating.Clear();
        failedUntil = 0f;

        // Load the kit behind the mission's loading screen: the first base would stall a frame on it.
        OpsService svc = OpsService.Active;
        if (isActiveAndEnabled && !GameManager.IsHeadless && svc != null && svc.IsEnabled &&
            GameManager.gameState is GameState.SinglePlayer or GameState.Multiplayer)
            SpaceBundleCache.EnsureLoaded();
    }

    private void OnDestroy()
    {
        ResetForScene();
        if (ReferenceEquals(Active, this)) Active = null;
    }

    internal void TickAnimations()
    {
        if (GameManager.IsHeadless || animating.Count == 0) return;
        Animate(Time.unscaledTime);
    }

    internal void PollTick()
    {
        if (GameManager.IsHeadless) return;
        float now = Time.unscaledTime;
        if (now < failedUntil) return;
        try
        {
            if (!Poll(now)) FlushPendingBake();
            CullRuinPlumes();
        }
        catch (Exception ex) { failedUntil = now + 5f; ModLog.WarnOnce("OpsBaseVisual.Poll", ex); }
    }

    /// <summary>Dresses one changed base, the nearest first, so several never share a frame. False when none was due.</summary>
    private bool Poll(float now)
    {
        OpsService svc = OpsService.Active;
        // Props drop out over trees, read from the forest index: wait for it as the host's planner does.
        bool live = svc != null && WarState.Available && Datum.origin != null &&
                    (ForestIndex.SharedCurrent || Time.timeSinceLevelLoad > ForestWaitS);
        IReadOnlyList<OpsBaseWire> wires = live ? svc.Bases : Array.Empty<OpsBaseWire>();
        bool painterFree = OpsBaseGround.FinishPaint();
        OpsBaseWire next = null;
        float nextM = 0f;
        seen.Clear();
        for (int i = 0; i < wires.Count; i++)
        {
            OpsBaseWire w = wires[i];
            seen.Add(w.Id);
            if (!bases.TryGetValue(w.Id, out Dressed d)) bases.Add(w.Id, d = new Dressed { BaseId = w.Id });
            if (!painterFree || now < d.RetryAt || (d.Signature == Signature(w) && d.Root != null)) continue;
            GlobalPosition at = d.Root != null ? d.OriginGlobal : new GlobalPosition(w.X, 0f, w.Z);
            float m = WorldEffectCamera.DistanceTo(at.ToLocalPosition());
            if (next != null && m >= nextM) continue;
            next = w;
            nextM = m;
        }
        goneIds.Clear();
        foreach (KeyValuePair<int, Dressed> kv in bases) if (!seen.Contains(kv.Key)) goneIds.Add(kv.Key);
        for (int i = 0; i < goneIds.Count; i++)
        {
            Dressed d = bases[goneIds[i]];
            RemoveAnimatingForBase(goneIds[i]);
            d.DisposeAll();
            bases.Remove(goneIds[i]);
        }
        if (next == null) return false;

        // Per-base failure isolation: commit Signature ONLY after Dress succeeds so one exception never poisons a base.
        Dressed due = bases[next.Id];
        try
        {
            if (Dress(next, due, now)) due.Signature = Signature(next);
        }
        catch (Exception ex)
        {
            due.RetryAt = now + RetryS;
            ModLog.WarnOnce("OpsBaseVisual.Dress." + next.Id, ex);
        }
        return true;
    }

    /// <summary>
    /// Plans the base's kit, updates the FOB-wide terrain ground, animates new/removed kit, and schedules static batching.
    /// False when striking the old site or sampling the ground took this frame's share: the next poll carries on.
    /// </summary>
    private bool Dress(OpsBaseWire w, Dressed d, float now)
    {
        if (d.Root == null)
        {
            d.Root = new GameObject("BoscaliSummer FOB #" + w.Id).transform;
            d.Root.SetParent(Datum.origin, false);
        }
        long pose = Mix(Mix(Mix(Mix(Seed, w.X), w.Z), w.Heading), w.Seed);
        bool moved = d.Pose != pose;
        OpsTerrain ground = d.Terrain;
        if (moved || ground == null)
        {
            ground = new OpsTerrain(w.X, w.Z, w.Heading);
            // Cells sampled before the forest index is ready know nothing of the trees, so those are not kept.
            d.Terrain = ForestIndex.SharedCurrent ? ground : null;
        }
        if (moved)
        {
            bool struck = Strike(d, now);
            d.Pose = pose;
            d.OriginGlobal = ground.TryExactSurfaceHeight(0f, 0f, out float originY)
                ? new GlobalPosition(w.X, originY, w.Z)
                : OpsService.World(w.X, w.Z, w.Heading, 0f, 0f);
            if (struck) return false;
        }

        Plan(w, ground, plots, pieces);

        // Site wear overlay only depends on plot coordinates/seed — NEVER on breaches, losses, arrival or repair!
        long gSig = GroundSignature(w);
        if (d.Ground == null || d.GroundSignature != gSig)
        {
            bool sampled = OpsBaseGround.Refresh(w, plots, ground, d.OriginGlobal, d.Root, ref d.Ground);
            d.GroundSignature = gSig;
            if (sampled) return false;
        }

        bool near = Near(d);
        wanted.Clear();
        int fresh = 0;
        bool hadAny = d.Settled.Count > 0 || d.Props.Count > 0;
        float start = !hadAny ? now : now + FoldS * 0.5f;

        for (int i = 0; i < pieces.Count; i++)
        {
            OpsPiece p = pieces[i];
            long key = Key(pose, in p);
            if (!wanted.Add(key) || d.Settled.ContainsKey(key) || d.Props.ContainsKey(key)) continue;

            // Fast-path: a base nobody is near, bulk compound init, or battle-damage rubble bake straight into static batch.
            if (!near || (!hadAny && pieces.Count > 30) || p.Prop is OpsProp.RubbleCrater or OpsProp.WreckedWall)
            {
                Pose(w, ground, in p, out GlobalPosition gPos, out Quaternion rot);
                d.Settled[key] = new OpsBaseBatcher.SettledSpec(key, p.Prop, gPos, rot);
                d.NeedsBake = true;
                continue;
            }

            Placed placed = Spawn(w, ground, d.BaseId, key, d.Root, in p, start + UnpackDelay(p.Prop) + MathF.Min(fresh++ * StaggerS, MaxStaggerS));
            if (placed == null) continue;
            d.Props.Add(key, placed);
            Track(placed);
        }

        // Remove dropped props from the static batch (e.g. breached walls or destroyed module structures).
        dropKeys.Clear();
        foreach (KeyValuePair<long, OpsBaseBatcher.SettledSpec> kv in d.Settled)
            if (!wanted.Contains(kv.Key)) dropKeys.Add(kv.Key);
        if (dropKeys.Count > 0)
        {
            for (int i = 0; i < dropKeys.Count; i++) d.Settled.Remove(dropKeys[i]);
            d.NeedsBake = true;
        }

        // Fold any still-individual props no longer planned.
        dropKeys.Clear();
        foreach (KeyValuePair<long, Placed> kv in d.Props)
            if (!wanted.Contains(kv.Key)) dropKeys.Add(kv.Key);
        for (int i = 0; i < dropKeys.Count; i++)
        {
            Fold(d.Props[dropKeys[i]], now);
            d.Props.Remove(dropKeys[i]);
        }

        // Immediate rebake when walls/modules were removed or bulk-initialized so gaps/ruins appear cleanly right away.
        if (d.NeedsBake && !HasAnimatingUnpack(d.BaseId))
            BakeBase(d);

        SyncRuinFx(w, d, ground);
        return true;
    }

    private static bool Near(Dressed d) => WorldEffectCamera.DistanceTo(d.OriginGlobal.ToLocalPosition()) < NearM;

    /// <summary>Clears the site a base has left. False when none stood there.</summary>
    private bool Strike(Dressed d, float now)
    {
        bool stood = d.Settled.Count > 0 || d.Props.Count > 0;
        // The merged kit just goes: folding it would spawn a hundred props in one frame, behind the map the move was ordered on.
        foreach (Placed p in d.Props.Values) Fold(p, now);
        d.Settled.Clear();
        d.Props.Clear();
        if (d.StaticBatch != null) { d.StaticBatch.Dispose(); d.StaticBatch = null; }
        if (d.Ground != null) { d.Ground.Dispose(); d.Ground = null; }
        return stood;
    }

    private void Fold(Placed p, float now)
    {
        if (p.T == null) return;
        p.T.gameObject.SetActive(true);
        p.Folding = true;
        p.Start = now;
        Track(p);
    }

    /// <summary>A merged prop as its own object again, where it stands. Null when its prefab is missing.</summary>
    private static Placed Unmerge(Dressed d, in OpsBaseBatcher.SettledSpec spec)
    {
        GameObject go = SpaceBundleCache.Spawn(OpsBaseLayout.PrefabName(spec.Prop), d.Root, null);
        if (go == null) return null;
        go.transform.SetPositionAndRotation(spec.GlobalPos.ToLocalPosition(), spec.WorldRot);
        return new Placed
        {
            BaseId = d.BaseId, Key = spec.Key, Prop = spec.Prop, T = go.transform,
            Scale = go.transform.localScale, GlobalPos = spec.GlobalPos, WorldRot = spec.WorldRot,
        };
    }

    private void FlushPendingBake()
    {
        foreach (Dressed d in bases.Values)
        {
            if (d.Root == null || !d.NeedsBake || HasAnimatingForBase(d.BaseId)) continue;
            BakeBase(d);
            return;
        }
    }

    private void BakeBase(Dressed d)
    {
        if (d.Root == null) { d.NeedsBake = false; return; }

        // Promote every settled individual prop into d.Settled and destroy its temporary GameObject.
        if (d.Props.Count > 0)
        {
            dropKeys.Clear();
            foreach (KeyValuePair<long, Placed> kv in d.Props)
            {
                Placed p = kv.Value;
                if (p.Animating || p.Folding) continue;
                d.Settled[p.Key] = new OpsBaseBatcher.SettledSpec(p.Key, p.Prop, p.GlobalPos, p.WorldRot);
                if (p.T != null) Destroy(p.T.gameObject);
                dropKeys.Add(kv.Key);
            }
            for (int i = 0; i < dropKeys.Count; i++) d.Props.Remove(dropKeys[i]);
        }

        OpsBaseBatcher.Baked nextBatch = null;
        unbatchedScratch.Clear();
        if (d.Settled.Count > 0)
        {
            bakeScratch.Clear();
            foreach (OpsBaseBatcher.SettledSpec spec in d.Settled.Values) bakeScratch.Add(spec);
            nextBatch = OpsBaseBatcher.Bake(d.BaseId, d.Root, d.OriginGlobal, bakeScratch, unbatchedScratch);
        }
        if (d.StaticBatch != null) d.StaticBatch.Dispose();
        d.StaticBatch = nextBatch;
        d.NeedsBake = false;

        // Fallback: if any prop mesh wasn't readable, keep it rendered as a standalone GameObject so nothing disappears.
        for (int i = 0; i < unbatchedScratch.Count; i++)
        {
            OpsBaseBatcher.SettledSpec u = unbatchedScratch[i];
            d.Settled.Remove(u.Key);
            Placed p = Unmerge(d, in u);
            if (p != null) d.Props[u.Key] = p;
        }
    }

    private void SyncRuinFx(OpsBaseWire w, Dressed d, OpsTerrain ground)
    {
        if (d.Root == null || w.Modules == null) return;
        uint lostMask = 0u, upMask = 0u;
        for (int i = 0; i < w.Modules.Length; i++)
        {
            if (w.Modules[i].Module >= OpsDoctrine.ModuleCount) continue;
            uint bit = 1u << w.Modules[i].Module;
            if (w.Modules[i].State == OpsService.ModuleLost) lostMask |= bit;
            else if (w.Modules[i].State != OpsService.ModuleEnRoute) upMask |= bit;
        }
        // A module whose truck died on the road never stood here and leaves no ruin.
        d.StoodMask = ((d.HasInitializedLostMask ? d.StoodMask : uint.MaxValue) & lostMask) | upMask;
        lostMask &= d.StoodMask;

        // On first observation (e.g. late join), seed KnownLostMask without firing old explosion fireballs.
        uint newlyLost = d.HasInitializedLostMask ? (lostMask & ~d.KnownLostMask) : 0u;
        d.HasInitializedLostMask = true;
        d.KnownLostMask = lostMask;

        if (newlyLost != 0u)
        {
            for (int i = 0; i < w.Modules.Length; i++)
            {
                OpsModuleWire m = w.Modules[i];
                if (m.Module >= OpsDoctrine.ModuleCount || ((newlyLost >> m.Module) & 1u) == 0u) continue;
                OpsPlot plot = m.Plot;
                OpsBaseLayout.CargoSpot(in plot, out float rx, out float rz);
                GlobalPosition at = BaseGlobalPosition(w, ground, rx, rz);
                Fireball(at, 1.3f);
                if (OpsService.IsVolatileModule((OpsModule)m.Module)) StartCoroutine(Cookoff(at));
            }
        }

        // Remove plumes whose modules were rebuilt or cleared.
        for (int i = d.Plumes.Count - 1; i >= 0; i--)
        {
            if (d.Plumes[i].Module < OpsDoctrine.ModuleCount && ((lostMask >> d.Plumes[i].Module) & 1u) != 0u) continue;
            if (d.Plumes[i].Go != null) Destroy(d.Plumes[i].Go);
            d.Plumes.RemoveAt(i);
        }

        // Keep existing plumes aligned after base relocation; spawn up to MaxRuinPlumesPerBase.
        for (int i = 0; i < w.Modules.Length && d.Plumes.Count <= MaxRuinPlumesPerBase; i++)
        {
            OpsModuleWire m = w.Modules[i];
            if (m.Module >= OpsDoctrine.ModuleCount || ((lostMask >> m.Module) & 1u) == 0u) continue;
            OpsPlot plot = m.Plot;
            OpsBaseLayout.CargoSpot(in plot, out float rx, out float rz);
            GlobalPosition gAt = BaseGlobalPosition(w, ground, rx, rz);
            gAt.y += 0.35f;

            RuinPlume existing = null;
            for (int p = 0; p < d.Plumes.Count; p++)
                if (d.Plumes[p].Module == m.Module) { existing = d.Plumes[p]; break; }
            if (existing != null)
            {
                existing.GlobalPos = gAt;
                if (existing.Go != null) existing.Go.transform.position = gAt.ToLocalPosition();
                continue;
            }
            if (d.Plumes.Count >= MaxRuinPlumesPerBase) continue;
            GameObject plumeGo = CreateRuinSmokePlume(d.Root, gAt.ToLocalPosition(), "FOB_RuinSmoke_" + m.Module);
            if (plumeGo != null) d.Plumes.Add(new RuinPlume { Module = m.Module, Go = plumeGo, GlobalPos = gAt });
        }
    }

    private static void Fireball(GlobalPosition at, float scale)
    {
        if (Datum.origin != null) ParticleFx.Spawn("fx-fuel-fireball", at.ToLocalPosition() + Vector3.up * 0.5f, Quaternion.identity, scale, Datum.origin);
    }

    private static IEnumerator Cookoff(GlobalPosition at)
    {
        yield return new WaitForSeconds(OpsService.CookoffDelayS);
        Fireball(at, 1.55f);
    }

    private void CullRuinPlumes()
    {
        bool anyPlumes = false;
        foreach (Dressed d in bases.Values)
            if (d.Plumes.Count > 0) { anyPlumes = true; break; }
        if (!anyPlumes) return;

        Camera cam = Camera.main;
        if (cam == null) return;
        Vector3 eye = cam.transform.position;
        foreach (Dressed d in bases.Values)
        {
            for (int i = 0; i < d.Plumes.Count; i++)
            {
                RuinPlume p = d.Plumes[i];
                if (p.Go == null) continue;
                bool sleep = (p.GlobalPos.ToLocalPosition() - eye).sqrMagnitude > RuinPlumeCullDistSq;
                if (p.Sleeping == sleep) continue;
                p.Sleeping = sleep;
                p.Go.SetActive(!sleep);
            }
        }
    }

    private static GameObject CreateRuinSmokePlume(Transform parent, Vector3 worldPos, string name)
    {
        Material mat = SmokeFx.Puff;
        if (mat == null) return null;

        var go = new GameObject(name);
        go.SetActive(false); // a playing system refuses a new duration
        go.transform.SetParent(parent, false);
        go.transform.SetPositionAndRotation(worldPos, Quaternion.Euler(-90f, 0f, 0f));

        ParticleSystem ps = go.AddComponent<ParticleSystem>();
        ParticleSystem.MainModule main = ps.main;
        main.playOnAwake = true;
        main.loop = true;
        main.duration = 6f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(5.5f, 8.5f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(2.2f, 3.6f);
        main.startSize = new ParticleSystem.MinMaxCurve(3.0f, 5.2f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(0.14f, 0.13f, 0.12f, 0.72f),
            new Color(0.24f, 0.21f, 0.18f, 0.62f));
        main.gravityModifier = -0.06f;
        main.maxParticles = 28;
        main.simulationSpace = ParticleSystemSimulationSpace.Custom;
        main.customSimulationSpace = Datum.origin;

        ParticleSystem.EmissionModule emission = ps.emission;
        emission.rateOverTime = 4.2f;

        ParticleSystem.ShapeModule shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 12f;
        shape.radius = 2.0f;

        ParticleSystem.SizeOverLifetimeModule size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, 0.55f), new Keyframe(0.35f, 1.35f), new Keyframe(1f, 2.4f)));

        ParticleSystem.ColorOverLifetimeModule col = ps.colorOverLifetime;
        col.enabled = true;
        var grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(new Color(0.28f, 0.18f, 0.10f), 0f), new GradientColorKey(new Color(0.12f, 0.12f, 0.12f), 0.18f), new GradientColorKey(new Color(0.22f, 0.22f, 0.22f), 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.75f, 0.12f), new GradientAlphaKey(0.45f, 0.65f), new GradientAlphaKey(0f, 1f) });
        col.color = grad;

        ParticleSystemRenderer pr = go.GetComponent<ParticleSystemRenderer>();
        pr.renderMode = ParticleSystemRenderMode.Billboard;
        SmokeFx.Bind(pr, mat);
        pr.shadowCastingMode = ShadowCastingMode.Off;
        pr.receiveShadows = false;
        go.SetActive(true);
        return go;
    }

    internal static void Plan(OpsBaseWire w, OpsTerrain ground, List<OpsPlot> plots, List<OpsPiece> pieces)
    {
        pieces.Clear();
        plots.Clear();
        // Host build order, so neighbouring plots settle shared edges identically on every peer.
        for (int i = 0; i < w.Modules.Length; i++)
        {
            OpsModuleWire m = w.Modules[i];
            plots.Add(m.Plot);
            if (w.Moving) continue;
            if (m.State == OpsService.ModuleStanding || m.State == OpsService.ModuleOut)
                OpsBaseLayout.Expand(m.Plot, w.Seed, ground, pieces);
            else if (w.Doctrine.Core > 0 || m.State == OpsService.ModuleLost)
                OpsBaseLayout.Stores(m.Plot, m.State == OpsService.ModuleLost, ground, pieces);
        }
        if (!w.Moving)
            OpsBaseLayout.FieldWorks(plots, w.Doctrine.Core, w.Doctrine.Fortify, w.Doctrine.Security, ground, pieces, w.BreachedMask, w.Seed);
    }

    // Ground mats, craters & loose field gear appear first; shelters/screens next; masts & poles last.
    private static float UnpackDelay(OpsProp prop) => prop switch
    {
        OpsProp.HubPad or OpsProp.PadGravel or OpsProp.HelipadMat or OpsProp.LzPanels or OpsProp.RoadPlate or
            OpsProp.PlotApron or OpsProp.RubbleCrater or OpsProp.WreckedWall => 0f,
        OpsProp.TentS or OpsProp.TentM or OpsProp.TentMNet or OpsProp.TentL or OpsProp.TentLNet or
            OpsProp.NetVehicle or OpsProp.CamoScreen or
            OpsProp.ShelterIso or OpsProp.TarpShade or OpsProp.NetSmall or
            OpsProp.BunkerCmd or OpsProp.BunkerGuard or OpsProp.Twall4 or OpsProp.TwallCorner or
            OpsProp.BarrierHesco6 or OpsProp.CheckpointHeavy or OpsProp.RevetmentHeavy or
            OpsProp.HescoDivider or OpsProp.ConexStack or OpsProp.JerseyBarrier6 or OpsProp.ScrapBarricade or
            OpsProp.FuelFarm or OpsProp.MotorPool or OpsProp.CommsShelter or OpsProp.HeliPadFuel => 0.35f,
        OpsProp.Watchtower or OpsProp.LightTower or OpsProp.MastLpda or OpsProp.MastWhips or
            OpsProp.MastLattice or OpsProp.DishTripod or OpsProp.LightPole or OpsProp.Windsock or
            OpsProp.Flagpole or OpsProp.RadarMastAd => 0.75f,
        _ => 0.15f,
    };

    private Placed Spawn(OpsBaseWire w, OpsTerrain ground, int baseId, long key, Transform root, in OpsPiece p, float start)
    {
        GameObject go = SpaceBundleCache.Spawn(OpsBaseLayout.PrefabName(p.Prop), root, null);
        if (go == null) return null;
        Transform t = go.transform;
        Pose(w, ground, in p, out GlobalPosition gPos, out Quaternion rot);
        t.SetPositionAndRotation(gPos.ToLocalPosition(), rot);
        var placed = new Placed
        {
            BaseId = baseId, Key = key, Prop = p.Prop, T = t,
            Scale = t.localScale, GlobalPos = gPos, WorldRot = rot, Start = start,
        };
        t.localScale = Unpacked(placed.Scale, 0f);
        go.SetActive(false);
        return placed;
    }

    /// <summary>
    /// Ground-hugging kit lies on the slope under it; masts, towers, barriers and rigid shelters stand plumb.
    /// Uses bilinearly interpolated global heights from <see cref="OpsTerrain"/> so posing avoids redundant raycasts
    /// and remains 100% floating-origin invariant at any player altitude.
    /// </summary>
    private void Pose(OpsBaseWire w, OpsTerrain ground, in OpsPiece p, out GlobalPosition pos, out Quaternion rot)
    {
        (float wd, float dd) = OpsBaseLayout.Foot(p.Prop);
        float r = p.Yaw * Mathf.Deg2Rad, c = MathF.Cos(r), s = MathF.Sin(r);
        GlobalPosition centre = BaseGlobalPosition(w, ground, p.X, p.Z);
        float lo = centre.y, sum = 0f;
        for (int i = 0; i < 4; i++)
        {
            float px = ((i & 1) == 0 ? -0.4f : 0.4f) * wd, pz = ((i & 2) == 0 ? -0.4f : 0.4f) * dd;
            float cx = p.X + px * c + pz * s, cz = p.Z - px * s + pz * c;
            corner[i] = SampleGlobalY(w, ground, cx, cz);
            lo = MathF.Min(lo, corner[i]);
            sum += corner[i];
        }
        float yaw = w.Heading + p.Yaw;
        if (Upright(p.Prop))
        {
            centre.y = lo;
            rot = Quaternion.Euler(0f, yaw, 0f);
        }
        else if (OpsBaseLayout.IsGroundPad(p.Prop))
        {
            float sx = (corner[1] + corner[3] - corner[0] - corner[2]) * 0.5f / MathF.Max(0.8f * wd, 0.5f);
            float sz = (corner[2] + corner[3] - corner[0] - corner[1]) * 0.5f / MathF.Max(0.8f * dd, 0.5f);
            float roll = Mathf.Clamp(MathF.Atan(sx) * Mathf.Rad2Deg, -MaxPadTiltDeg, MaxPadTiltDeg);
            float pitch = Mathf.Clamp(-MathF.Atan(sz) * Mathf.Rad2Deg, -MaxPadTiltDeg, MaxPadTiltDeg);
            Quaternion tilt = Quaternion.Euler(pitch, 0f, roll);
            float avgY = sum * 0.25f;

            float maxDev = MathF.Max(0f, centre.y - avgY);
            for (int i = 0; i < 4; i++)
            {
                float px = ((i & 1) == 0 ? -0.4f : 0.4f) * wd, pz = ((i & 2) == 0 ? -0.4f : 0.4f) * dd;
                float dy = (tilt * new Vector3(px, 0f, pz)).y;
                float dev = corner[i] - (avgY + dy);
                if (dev > maxDev) maxDev = dev;
            }
            for (int i = 0; i < 4; i++)
            {
                float px = i == 0 ? -0.4f * wd : i == 1 ? 0.4f * wd : 0f;
                float pz = i == 2 ? -0.4f * dd : i == 3 ? 0.4f * dd : 0f;
                float my = SampleGlobalY(w, ground, p.X + px * c + pz * s, p.Z - px * s + pz * c);
                float dy = (tilt * new Vector3(px, 0f, pz)).y;
                float dev = my - (avgY + dy);
                if (dev > maxDev) maxDev = dev;
            }
            float liftOverHump = MathF.Min(maxDev, MaxPadLiftM);
            float layerLift = p.Prop switch
            {
                OpsProp.PlotApron => 0.16f,
                OpsProp.HubPad => 0.16f,
                OpsProp.HelipadMat => 0.06f,
                OpsProp.LzPanels => 0.07f,
                _ => 0.07f,
            };
            centre.y = avgY + liftOverHump * 0.45f + layerLift;
            rot = Quaternion.Euler(0f, yaw, 0f) * tilt;
        }
        else
        {
            float sx = (corner[1] + corner[3] - corner[0] - corner[2]) * 0.5f / MathF.Max(0.8f * wd, 0.5f);
            float sz = (corner[2] + corner[3] - corner[0] - corner[1]) * 0.5f / MathF.Max(0.8f * dd, 0.5f);
            float roll = Mathf.Clamp(MathF.Atan(sx) * Mathf.Rad2Deg, -MaxTiltDeg, MaxTiltDeg);
            float pitch = Mathf.Clamp(-MathF.Atan(sz) * Mathf.Rad2Deg, -MaxTiltDeg, MaxTiltDeg);
            float avgY = sum * 0.25f;
            if (HasGroundSkirt(p.Prop))
            {
                float sink = p.Prop is OpsProp.Wire6 or OpsProp.Berm6 or OpsProp.SandbagArc or OpsProp.Sandbag2 or OpsProp.Sandbag4 or OpsProp.SandbagCorner
                    ? SinkM
                    : 0.02f;
                centre.y = MathF.Min(avgY, centre.y) - sink;
            }
            else
            {
                centre.y = avgY;
            }
            rot = Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(pitch, 0f, roll);
        }
        pos = centre;
    }

    private static GlobalPosition BaseGlobalPosition(OpsBaseWire w, OpsTerrain ground, float x, float z)
    {
        float r = w.Heading * Mathf.Deg2Rad, c = MathF.Cos(r), s = MathF.Sin(r);
        float wx = w.X + x * c + z * s;
        float wz = w.Z - x * s + z * c;
        return new GlobalPosition(wx, SampleGlobalY(w, ground, x, z), wz);
    }

    private static float SampleGlobalY(OpsBaseWire w, OpsTerrain ground, float x, float z)
    {
        if (ground != null && ground.TrySurfaceHeight(x, z, out float gy)) return gy;
        return OpsService.World(w.X, w.Z, w.Heading, x, z).y;
    }

    private static bool HasGroundSkirt(OpsProp prop) => prop switch
    {
        OpsProp.CratesS or OpsProp.Pallets or OpsProp.Drums or OpsProp.GearPile or OpsProp.Jerrycans or
            OpsProp.CableDrums or OpsProp.FieldTable or OpsProp.TableRadio or OpsProp.AmmoRows or
            OpsProp.DishTrailer or OpsProp.RadarTrailer or OpsProp.AimingCircle => false,
        _ => true,
    };

    private static bool Upright(OpsProp prop) => prop switch
    {
        OpsProp.Watchtower or OpsProp.LightTower or OpsProp.MastLpda or OpsProp.MastWhips or OpsProp.MastLattice or
            OpsProp.DishTripod or OpsProp.AsatErector or OpsProp.Windsock or OpsProp.LightPole or OpsProp.Genset or
            OpsProp.Flagpole or OpsProp.RadarMastAd or OpsProp.Twall4 or OpsProp.TwallCorner or
            OpsProp.BunkerCmd or OpsProp.BunkerGuard or OpsProp.CheckpointHeavy or OpsProp.BarrierHesco6 or
            OpsProp.HescoDivider or OpsProp.ConexStack or OpsProp.JerseyBarrier6 or OpsProp.ScrapBarricade or OpsProp.CamoScreen or
            OpsProp.FuelFarm or OpsProp.MotorPool or OpsProp.CommsShelter or OpsProp.HeliPadFuel or OpsProp.WreckedWall => true,
        _ => false,
    };

    private bool HasAnimatingForBase(int baseId)
    {
        for (int i = 0; i < animating.Count; i++)
            if (animating[i].BaseId == baseId) return true;
        return false;
    }

    private bool HasAnimatingUnpack(int baseId)
    {
        for (int i = 0; i < animating.Count; i++)
            if (animating[i].BaseId == baseId && !animating[i].Folding) return true;
        return false;
    }

    private void RemoveAnimatingForBase(int baseId)
    {
        for (int i = animating.Count - 1; i >= 0; i--)
            if (animating[i].BaseId == baseId) animating.RemoveAt(i);
    }

    private void Track(Placed p)
    {
        if (p.Animating) return;
        p.Animating = true;
        animating.Add(p);
    }

    private void Animate(float now)
    {
        for (int i = animating.Count - 1; i >= 0; i--)
        {
            Placed p = animating[i];
            if (p.T == null) { animating.RemoveAt(i); continue; }
            float k = (now - p.Start) / (p.Folding ? FoldS : UnpackS);
            if (k < 0f) continue;
            if (!p.T.gameObject.activeSelf) p.T.gameObject.SetActive(true);
            if (k < 1f)
            {
                float e = 1f - (1f - k) * (1f - k) * (1f - k);
                p.T.localScale = Unpacked(p.Scale, p.Folding ? 1f - e : e);
                continue;
            }
            animating.RemoveAt(i);
            p.Animating = false;
            if (p.Folding) Destroy(p.T.gameObject);
            else
            {
                p.T.localScale = p.Scale;
                if (bases.TryGetValue(p.BaseId, out Dressed d)) d.NeedsBake = true;
            }
        }
    }

    /// <summary>Kit goes up from the ground: height leads, the footprint follows.</summary>
    private static Vector3 Unpacked(Vector3 full, float k) =>
        new Vector3(full.x * (0.55f + 0.45f * k), full.y * Mathf.Max(k, 0.02f), full.z * (0.55f + 0.45f * k));

    private static long Signature(OpsBaseWire w)
    {
        long h = Mix(Mix(Mix(Mix(Mix(Mix(Mix(Mix(Mix(Seed, w.X), w.Z), w.Heading), w.Seed),
            w.Doctrine.Core), w.Doctrine.Fortify), w.Doctrine.Security), w.Moving ? 1 : 0), w.BreachedMask);
        for (int i = 0; i < w.Modules.Length; i++)
        {
            OpsModuleWire m = w.Modules[i];
            byte state = m.State == OpsService.ModuleOut ? OpsService.ModuleStanding : m.State;
            h = Mix(Mix(Mix(Mix(Mix(Mix(Mix(h, m.Module), state), m.PlotRing), m.PlotSide), m.PlotX), m.PlotZ), m.PlotYaw);
        }
        return h;
    }

    // Static site wear overlay depends ONLY on site pose + plot coordinates — never on breach/loss/arrival/repair.
    private static long GroundSignature(OpsBaseWire w)
    {
        long h = Mix(Mix(Mix(Mix(Seed, w.X), w.Z), w.Heading), w.Seed);
        for (int i = 0; i < w.Modules.Length; i++)
        {
            OpsModuleWire m = w.Modules[i];
            h = Mix(Mix(Mix(Mix(Mix(h, m.PlotRing), m.PlotSide), m.PlotX), m.PlotZ), m.PlotYaw);
        }
        return h;
    }

    private static long Key(long pose, in OpsPiece p) =>
        Mix(Mix(Mix(Mix(pose, (int)p.Prop), (int)MathF.Round(p.X * 8f)), (int)MathF.Round(p.Z * 8f)), (int)MathF.Round(p.Yaw));

    private const long Seed = unchecked((long)14695981039346656037UL);

    private static long Mix(long h, int v) => unchecked((h ^ v) * 1099511628211L);

    private static long Mix(long h, float v) => Mix(h, BitConverter.SingleToInt32Bits(v));

    private static string[] PrefabNames()
    {
        var names = new string[OpsBaseLayout.PropCount];
        for (int i = 0; i < names.Length; i++) names[i] = OpsBaseLayout.PrefabName((OpsProp)i);
        return names;
    }
}
