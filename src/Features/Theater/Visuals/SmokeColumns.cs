using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects.Fx;

namespace BoscaliSummer.Features.Theater.Visuals;

/// <summary>
/// Keeps a small pool of tall black smoke pillars rising from damaged garrison buildings and hot street battles, so a town
/// under siege can be seen from far away.
/// </summary>
internal sealed class SmokeColumns
{
    public const int MaxColumns = 8;

    private sealed class Column
    {
        public GameObject Go;
        public ParticleSystem Ps;
        public ParticleSystemRenderer Renderer;
        public int NestId;
        public bool Active;
        public int LastStage;
        public float LastRate;
        public Transform LastOrigin;
        public Vector3 LastLocalPos;
    }

    private readonly Column[] pool = new Column[MaxColumns];
    private readonly int[] matchSlots = new int[MaxColumns];
    private Material smokeMat;
    private bool anyActive;

    public void SyncPositions(List<Vector3> globalAnchors, List<int> stages, List<int> keys, Vector3 originShift)
    {
        if (Datum.origin == null || globalAnchors == null || globalAnchors.Count == 0)
        {
            StopAll();
            return;
        }

        EnsureMaterial();
        if (smokeMat == null) return;

        uint usedMask = 0u;
        int count = Mathf.Min(MaxColumns, globalAnchors.Count);
        float scale = FxBus.Scales.Particles;

        for (int i = 0; i < count; i++)
        {
            int slot = FindColumnFor(keys[i]);
            matchSlots[i] = slot;
            if (slot >= 0)
            {
                usedMask |= 1u << slot;
                UpdateColumnPos(pool[slot], globalAnchors[i] + originShift, stages[i], scale);
                anyActive = true;
            }
        }

        for (int i = 0; i < count; i++)
        {
            if (matchSlots[i] >= 0) continue;
            int slot = FindFreeSlot(usedMask);
            if (slot < 0) break;
            usedMask |= 1u << slot;
            Column col = EnsureColumn(slot);
            col.NestId = keys[i];
            UpdateColumnPos(col, globalAnchors[i] + originShift, stages[i], scale);
            anyActive = true;
        }

        for (int s = 0; s < MaxColumns; s++)
        {
            Column col = pool[s];
            if (col == null || (usedMask & (1u << s)) != 0u) continue;
            if (col.Active || col.NestId != 0)
            {
                col.NestId = 0;
                col.Active = false;
                col.LastStage = 0;
                col.LastRate = -1f;
                col.LastOrigin = null;
                if (col.Ps != null)
                {
                    var emission = col.Ps.emission;
                    emission.enabled = false;
                }
            }
            if (!col.Active && col.Ps != null && col.Ps.isPlaying && col.Ps.particleCount == 0)
                col.Ps.Pause(true);
        }
    }

    public void StopAll()
    {
        if (!anyActive) return;
        for (int i = 0; i < MaxColumns; i++)
        {
            Column col = pool[i];
            if (col != null)
            {
                col.NestId = 0;
                col.Active = false;
                col.LastStage = 0;
                col.LastRate = -1f;
                col.LastOrigin = null;
                if (col.Ps != null)
                {
                    var emission = col.Ps.emission;
                    emission.enabled = false;
                    col.Ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                }
            }
        }
        anyActive = false;
    }

    public void Release()
    {
        for (int i = 0; i < MaxColumns; i++)
        {
            if (pool[i] != null)
            {
                if (pool[i].Go != null) Object.Destroy(pool[i].Go);
                pool[i] = null;
            }
        }
        anyActive = false;
        smokeMat = null;
    }

    private int FindColumnFor(int nestId)
    {
        for (int i = 0; i < MaxColumns; i++)
            if (pool[i] != null && pool[i].NestId == nestId) return i;
        return -1;
    }

    private static int FindFreeSlot(uint usedMask)
    {
        for (int i = 0; i < MaxColumns; i++)
            if ((usedMask & (1u << i)) == 0u) return i;
        return -1;
    }

    private Column EnsureColumn(int slot)
    {
        if (pool[slot] != null && pool[slot].Go != null)
        {
            if (pool[slot].Go.transform.parent != Datum.origin)
                pool[slot].Go.transform.SetParent(Datum.origin, true);
            return pool[slot];
        }

        var go = new GameObject("BoscaliSummer.WarzoneSmokeColumn." + slot);
        go.transform.SetParent(Datum.origin, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.loop = true;
        main.playOnAwake = false;
        main.duration = 20f;
        main.startLifetime = 20f;
        main.startSpeed = 0f;
        main.startSize = 46f;
        main.maxParticles = 140;
        main.simulationSpace = ParticleSystemSimulationSpace.Custom;
        main.customSimulationSpace = Datum.origin;
        main.cullingMode = ParticleSystemCullingMode.Pause;

        var emission = ps.emission;
        emission.enabled = false;

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = 3.2f;
        shape.rotation = new Vector3(-90f, 0f, 0f);

        var vel = ps.velocityOverLifetime;
        vel.enabled = true;
        vel.space = ParticleSystemSimulationSpace.World;
        vel.x = new ParticleSystem.MinMaxCurve(1.0f, 2.2f);
        vel.y = new ParticleSystem.MinMaxCurve(4.2f, 5.6f);
        vel.z = new ParticleSystem.MinMaxCurve(-0.5f, 0.5f);

        var sizeCurve = new AnimationCurve(
            new Keyframe(0f, 8f / 46f),
            new Keyframe(1f, 1f));
        var sol = ps.sizeOverLifetime;
        sol.enabled = true;
        sol.size = new ParticleSystem.MinMaxCurve(1f, sizeCurve);

        var col = ps.colorOverLifetime;
        col.enabled = true;
        var grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.08f), new GradientAlphaKey(0.65f, 0.72f), new GradientAlphaKey(0f, 1f) });
        col.color = grad;

        var renderer = go.GetComponent<ParticleSystemRenderer>();
        if (renderer != null)
        {
            SmokeFx.Bind(renderer, smokeMat);
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
        }

        var c = new Column { Go = go, Ps = ps, Renderer = renderer, LastRate = -1f };
        pool[slot] = c;
        return c;
    }

    private static void UpdateColumnPos(Column col, Vector3 localPos, int stage, float scale)
    {
        if (col == null || col.Go == null || col.Ps == null) return;
        if (!col.Active || (col.LastLocalPos - localPos).sqrMagnitude > 1e-4f)
        {
            col.Go.transform.position = localPos;
            col.LastLocalPos = localPos;
        }

        int stageBucket = stage >= 2 ? 2 : 1;
        Transform origin = Datum.origin;
        if (!col.Active || col.LastStage != stageBucket || !ReferenceEquals(col.LastOrigin, origin))
        {
            var main = col.Ps.main;
            if (origin != null && main.customSimulationSpace != origin)
                main.customSimulationSpace = origin;
            col.LastOrigin = origin;
            if (!col.Active || col.LastStage != stageBucket)
            {
                main.startColor = stageBucket == 2
                    ? new Color(0.07f, 0.06f, 0.06f, 0.88f)
                    : new Color(0.22f, 0.21f, 0.20f, 0.68f);
                col.LastStage = stageBucket;
            }
        }

        float rate = (stageBucket == 2 ? 7.5f : 4.5f) * Mathf.Max(0.25f, scale);
        if (!col.Active || !Mathf.Approximately(col.LastRate, rate))
        {
            var emission = col.Ps.emission;
            emission.enabled = true;
            emission.rateOverTime = rate;
            col.LastRate = rate;
        }

        if (!col.Ps.isPlaying)
        {
            // Pre-warm so towering warzone smoke pillars are immediately readable when flying into a hot city.
            col.Ps.Simulate(10f, true, true);
            col.Ps.Play();
        }
        col.Active = true;
    }

    private void EnsureMaterial()
    {
        if (smokeMat == null) smokeMat = SmokeFx.Puff;
    }
}
