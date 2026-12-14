using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Support.Domain;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Visuals;

/// <summary>
/// Dresses every FOB this machine knows in its field kit. The props come from the shared procedural plan
/// (<see cref="OpsBaseLayout"/>) run on the replicated plots and seed over this machine's own terrain, so every peer
/// grows the same base without a single prop crossing the wire. Stores mark a delivery bay while the truck is
/// inbound. The module unpacks when it parks, stays through sorties, and leaves scattered stores when lost.
/// The perimeter grows with the core track. On a move, each plot reappears as its own truck arrives.
/// </summary>
internal sealed class OpsBaseVisual : MonoBehaviour, ISceneService
{
    internal static readonly string[] Prefabs = PrefabNames();
    private const float PollS = 0.5f, UnpackS = 1.4f, FoldS = 0.7f, StaggerS = 0.06f, MaxStaggerS = 1.5f;
    private const float CullHeight = 0.012f, MaxTiltDeg = 8f, SinkM = 0.04f, ForestWaitS = 30f;

    private sealed class Placed
    {
        public Transform T;
        public Vector3 Scale;
        public float Start;
        public bool Folding, Animating;
    }

    private sealed class Dressed
    {
        public long Signature;
        public Transform Root;
        public readonly Dictionary<long, Placed> Props = new Dictionary<long, Placed>(96);
    }

    private readonly Dictionary<int, Dressed> bases = new Dictionary<int, Dressed>(8);
    private readonly List<Placed> animating = new List<Placed>(96);
    private readonly List<OpsPiece> pieces = new List<OpsPiece>(256);
    private readonly List<OpsPlot> plots = new List<OpsPlot>(20);
    private readonly HashSet<long> wanted = new HashSet<long>();
    private readonly List<long> dropKeys = new List<long>(32);
    private readonly HashSet<int> seen = new HashSet<int>();
    private readonly List<int> goneIds = new List<int>(4);
    private readonly float[] corner = new float[4];
    private float nextPollAt, failedUntil;

    public void ResetForScene()
    {
        foreach (Dressed d in bases.Values) if (d.Root != null) Destroy(d.Root.gameObject);
        bases.Clear();
        animating.Clear();
        nextPollAt = failedUntil = 0f;
    }

    private void OnDestroy() => ResetForScene();

    private void Update()
    {
        if (GameManager.IsHeadless) return;
        float now = Time.unscaledTime;
        if (animating.Count > 0) Animate(now);
        if (now < nextPollAt || now < failedUntil) return;
        nextPollAt = now + PollS;
        try { Poll(now); }
        catch (Exception ex) { failedUntil = now + 5f; ModLog.WarnOnce("OpsBaseVisual.Poll", ex); }
    }

    private void Poll(float now)
    {
        OpsService svc = OpsService.Active;
        // Props drop out over trees, read from the forest index: wait for it as the host's planner does.
        bool live = svc != null && WarState.Available && Datum.origin != null &&
                    (ForestIndex.SharedCurrent || Time.timeSinceLevelLoad > ForestWaitS);
        IReadOnlyList<OpsBaseWire> wires = live ? svc.Bases : Array.Empty<OpsBaseWire>();
        seen.Clear();
        for (int i = 0; i < wires.Count; i++)
        {
            OpsBaseWire w = wires[i];
            seen.Add(w.Id);
            if (!bases.TryGetValue(w.Id, out Dressed d)) bases.Add(w.Id, d = new Dressed());
            long sig = Signature(w);
            if (d.Signature == sig && d.Root != null) continue;
            d.Signature = sig;
            Dress(w, d, now);
        }
        goneIds.Clear();
        foreach (KeyValuePair<int, Dressed> kv in bases) if (!seen.Contains(kv.Key)) goneIds.Add(kv.Key);
        for (int i = 0; i < goneIds.Count; i++)
        {
            Dressed d = bases[goneIds[i]];
            if (d.Root != null) Destroy(d.Root.gameObject);
            bases.Remove(goneIds[i]);
        }
    }

    /// <summary>Plans the base's kit and brings the scene to it: new props unpack, props no longer planned fold away.</summary>
    private void Dress(OpsBaseWire w, Dressed d, float now)
    {
        if (d.Root == null)
        {
            d.Root = new GameObject("BoscaliSummer FOB #" + w.Id).transform;
            d.Root.SetParent(Datum.origin, false);
        }
        Plan(w, plots, pieces);

        long pose = Mix(Mix(Mix(Mix(Seed, w.X), w.Z), w.Heading), w.Seed);
        wanted.Clear();
        int fresh = 0;
        // Clear out staged stores before the structures occupying their footprint rise.
        float start = d.Props.Count == 0 ? now : now + FoldS;
        for (int i = 0; i < pieces.Count; i++)
        {
            OpsPiece p = pieces[i];
            long key = Key(pose, in p);
            if (!wanted.Add(key) || d.Props.ContainsKey(key)) continue;
            Placed placed = Spawn(w, d.Root, in p, start + UnpackDelay(p.Prop) + MathF.Min(fresh++ * StaggerS, MaxStaggerS));
            if (placed == null) continue;
            d.Props.Add(key, placed);
            Track(placed);
        }
        dropKeys.Clear();
        foreach (KeyValuePair<long, Placed> kv in d.Props) if (!wanted.Contains(kv.Key)) dropKeys.Add(kv.Key);
        for (int i = 0; i < dropKeys.Count; i++)
        {
            Placed p = d.Props[dropKeys[i]];
            d.Props.Remove(dropKeys[i]);
            if (p.T == null) continue;
            p.T.gameObject.SetActive(true);
            p.Folding = true;
            p.Start = now;
            Track(p);
        }
    }

    internal static void Plan(OpsBaseWire w, List<OpsPlot> plots, List<OpsPiece> pieces)
    {
        pieces.Clear();
        plots.Clear();
        var ground = new OpsTerrain(w.X, w.Z, w.Heading);
        // Host build order, so neighbouring plots settle shared edges identically on every peer.
        for (int i = 0; i < w.Modules.Length; i++)
        {
            OpsModuleWire m = w.Modules[i];
            plots.Add(m.Plot);
            if (m.State == OpsService.ModuleStanding || m.State == OpsService.ModuleOut)
                OpsBaseLayout.Expand(m.Plot, w.Seed, ground, pieces);
            else if (!w.Moving && (w.Doctrine.Core > 0 || m.State == OpsService.ModuleLost))
                OpsBaseLayout.Stores(m.Plot, m.State == OpsService.ModuleLost, ground, pieces);
        }
        OpsBaseLayout.Perimeter(plots, w.Doctrine.Core, w.Doctrine.Fortify, w.Doctrine.Security, ground, pieces);
    }

    // Ground pads appear first, then supplies, shelters/walls/bunkers, then tall masts and towers.
    private static float UnpackDelay(OpsProp prop) => prop switch
    {
        OpsProp.HubPad or OpsProp.PadGravel or OpsProp.HelipadMat or OpsProp.LzPanels => 0f,
        OpsProp.TentS or OpsProp.TentM or OpsProp.TentMNet or OpsProp.TentL or OpsProp.TentLNet or
            OpsProp.ShelterIso or OpsProp.TarpShade or OpsProp.NetSmall or
            OpsProp.BunkerCmd or OpsProp.BunkerGuard or OpsProp.Twall4 or OpsProp.TwallCorner or
            OpsProp.BarrierHesco6 or OpsProp.CheckpointHeavy or OpsProp.RevetmentHeavy => 0.4f,
        OpsProp.Watchtower or OpsProp.LightTower or OpsProp.MastLpda or OpsProp.MastWhips or
            OpsProp.MastLattice or OpsProp.DishTripod or OpsProp.LightPole or OpsProp.Windsock or
            OpsProp.Flagpole or OpsProp.RadarMastAd => 0.9f,
        _ => 0.15f,
    };

    private Placed Spawn(OpsBaseWire w, Transform root, in OpsPiece p, float start)
    {
        GameObject go = SpaceBundleCache.Spawn(OpsBaseLayout.PrefabName(p.Prop), root, null);
        if (go == null) return null;
        Transform t = go.transform;
        Pose(w, in p, out Vector3 pos, out Quaternion rot);
        t.SetPositionAndRotation(pos, rot);
        Renderer[] renderers = go.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length > 0)
        {
            LODGroup lod = go.AddComponent<LODGroup>();
            lod.SetLODs(new[] { new LOD(CullHeight, renderers) });
            lod.RecalculateBounds();
        }
        var placed = new Placed { T = t, Scale = t.localScale, Start = start };
        t.localScale = Unpacked(placed.Scale, 0f);
        go.SetActive(false);
        return placed;
    }

    /// <summary>
    /// Ground-hugging kit (tents, sandbags, wire, nets) lies on the slope under it; masts, towers and poles stand
    /// plumb on their lowest corner so nothing floats.
    /// </summary>
    private void Pose(OpsBaseWire w, in OpsPiece p, out Vector3 pos, out Quaternion rot)
    {
        (float wd, float dd) = OpsBaseLayout.Foot(p.Prop);
        float r = p.Yaw * Mathf.Deg2Rad, c = MathF.Cos(r), s = MathF.Sin(r);
        GlobalPosition centre = OpsService.World(w.X, w.Z, w.Heading, p.X, p.Z);
        float lo = centre.y, sum = 0f;
        for (int i = 0; i < 4; i++)
        {
            float px = ((i & 1) == 0 ? -0.4f : 0.4f) * wd, pz = ((i & 2) == 0 ? -0.4f : 0.4f) * dd;
            corner[i] = OpsService.World(w.X, w.Z, w.Heading, p.X + px * c + pz * s, p.Z - px * s + pz * c).y;
            lo = MathF.Min(lo, corner[i]);
            sum += corner[i];
        }
        float yaw = w.Heading + p.Yaw;
        if (Upright(p.Prop))
        {
            centre.y = lo;
            rot = Quaternion.Euler(0f, yaw, 0f);
        }
        else
        {
            float sx = (corner[1] + corner[3] - corner[0] - corner[2]) * 0.5f / MathF.Max(0.8f * wd, 0.5f);
            float sz = (corner[2] + corner[3] - corner[0] - corner[1]) * 0.5f / MathF.Max(0.8f * dd, 0.5f);
            float roll = Mathf.Clamp(MathF.Atan(sx) * Mathf.Rad2Deg, -MaxTiltDeg, MaxTiltDeg);
            float pitch = Mathf.Clamp(-MathF.Atan(sz) * Mathf.Rad2Deg, -MaxTiltDeg, MaxTiltDeg);
            float sink = OpsBaseLayout.IsGroundPad(p.Prop) ? 0.01f : SinkM;
            centre.y = sum * 0.25f - sink;
            rot = Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(pitch, 0f, roll);
        }
        pos = centre.ToLocalPosition();
    }

    private static bool Upright(OpsProp prop) => prop switch
    {
        OpsProp.Watchtower or OpsProp.LightTower or OpsProp.MastLpda or OpsProp.MastWhips or OpsProp.MastLattice or
            OpsProp.DishTripod or OpsProp.AsatErector or OpsProp.Windsock or OpsProp.LightPole or OpsProp.Genset or
            OpsProp.Flagpole or OpsProp.RadarMastAd or OpsProp.Twall4 or OpsProp.TwallCorner or
            OpsProp.BunkerCmd or OpsProp.BunkerGuard or OpsProp.CheckpointHeavy or OpsProp.BarrierHesco6 => true,
        _ => false,
    };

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
            else p.T.localScale = p.Scale;
        }
    }

    /// <summary>Kit goes up from the ground: height leads, the footprint follows.</summary>
    private static Vector3 Unpacked(Vector3 full, float k) =>
        new Vector3(full.x * (0.55f + 0.45f * k), full.y * Mathf.Max(k, 0.02f), full.z * (0.55f + 0.45f * k));

    private static long Signature(OpsBaseWire w)
    {
        long h = Mix(Mix(Mix(Mix(Mix(Mix(Mix(Mix(Seed, w.X), w.Z), w.Heading), w.Seed),
            w.Doctrine.Core), w.Doctrine.Fortify), w.Doctrine.Security), w.Moving ? 1 : 0);
        for (int i = 0; i < w.Modules.Length; i++)
        {
            OpsModuleWire m = w.Modules[i];
            byte state = m.State == OpsService.ModuleOut ? OpsService.ModuleStanding : m.State;
            h = Mix(Mix(Mix(Mix(Mix(Mix(Mix(h, m.Module), state), m.PlotRing), m.PlotSide), m.PlotX), m.PlotZ), m.PlotYaw);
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
