using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Fx;

namespace BoscaliSummer.Features.UrbanCombat.Visuals.Warzone
{
    internal sealed class SmokeColumns
    {
        public const int MaxColumns = 6;

        private sealed class Column
        {
            public GameObject Go;
            public ParticleSystem Ps;
            public ParticleSystemRenderer Renderer;
            public int NestId;
        }

        private readonly Column[] pool = new Column[MaxColumns];
        private Material smokeMat;
        private readonly HashSet<int> usedSlots = new HashSet<int>(MaxColumns);

        public void Sync(List<Building> damagedNests, List<int> damagedStages)
        {
            if (Datum.origin == null || damagedNests == null || damagedNests.Count == 0)
            {
                StopAll();
                return;
            }

            EnsureMaterial();
            if (smokeMat == null) return;

            usedSlots.Clear();
            int count = Mathf.Min(MaxColumns, damagedNests.Count);
            float scale = FxBus.Scales.Particles;

            // Reuse already-assigned columns first to keep particle trails continuous.
            for (int i = 0; i < count; i++)
            {
                Building nest = damagedNests[i];
                if (nest == null || nest.disabled) continue;
                int id = nest.GetInstanceID();
                int slot = FindColumnFor(id);
                if (slot >= 0)
                {
                    usedSlots.Add(slot);
                    UpdateColumn(pool[slot], nest, damagedStages[i], scale);
                }
            }

            // Assign remaining damaged nests to free slots.
            for (int i = 0; i < count; i++)
            {
                Building nest = damagedNests[i];
                if (nest == null || nest.disabled) continue;
                int id = nest.GetInstanceID();
                if (FindColumnFor(id) >= 0) continue;
                int slot = FindFreeSlot();
                if (slot < 0) break;
                usedSlots.Add(slot);
                Column col = EnsureColumn(slot);
                col.NestId = id;
                UpdateColumn(col, nest, damagedStages[i], scale);
            }

            for (int s = 0; s < MaxColumns; s++)
            {
                if (!usedSlots.Contains(s) && pool[s] != null && pool[s].Ps != null)
                {
                    pool[s].NestId = 0;
                    var emission = pool[s].Ps.emission;
                    emission.enabled = false;
                }
            }
        }

        public void StopAll()
        {
            for (int i = 0; i < MaxColumns; i++)
            {
                if (pool[i] != null && pool[i].Ps != null)
                {
                    pool[i].NestId = 0;
                    var emission = pool[i].Ps.emission;
                    emission.enabled = false;
                    pool[i].Ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                }
            }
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
            if (smokeMat != null)
            {
                Object.Destroy(smokeMat);
                smokeMat = null;
            }
        }

        private int FindColumnFor(int nestId)
        {
            for (int i = 0; i < MaxColumns; i++)
                if (pool[i] != null && pool[i].NestId == nestId) return i;
            return -1;
        }

        private int FindFreeSlot()
        {
            for (int i = 0; i < MaxColumns; i++)
                if (!usedSlots.Contains(i)) return i;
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
            main.duration = 14f;
            main.startLifetime = 14f;
            main.startSpeed = 0f;
            main.startSize = 26f;
            main.maxParticles = 96;
            main.simulationSpace = ParticleSystemSimulationSpace.Custom;
            main.customSimulationSpace = Datum.origin;

            var emission = ps.emission;
            emission.enabled = false;

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Circle;
            shape.radius = 2.5f;
            shape.rotation = new Vector3(-90f, 0f, 0f);

            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(-0.6f, 0.6f);
            vel.y = new ParticleSystem.MinMaxCurve(2.6f, 3.4f);
            vel.z = new ParticleSystem.MinMaxCurve(-0.6f, 0.6f);

            var sizeCurve = new AnimationCurve(
                new Keyframe(0f, 6f / 26f),
                new Keyframe(1f, 1f));
            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, sizeCurve);

            var col = ps.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.08f), new GradientAlphaKey(0.6f, 0.7f), new GradientAlphaKey(0f, 1f) });
            col.color = grad;

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            if (renderer != null)
            {
                renderer.sharedMaterial = smokeMat;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                renderer.renderMode = ParticleSystemRenderMode.Billboard;
            }

            var c = new Column { Go = go, Ps = ps, Renderer = renderer };
            pool[slot] = c;
            return c;
        }

        private static void UpdateColumn(Column col, Building nest, int stage, float scale)
        {
            if (col == null || col.Go == null || col.Ps == null) return;
            col.Go.transform.position = nest.transform.position;
            var main = col.Ps.main;
            if (main.customSimulationSpace != Datum.origin && Datum.origin != null)
                main.customSimulationSpace = Datum.origin;

            bool heavy = stage >= 2;
            main.startColor = heavy
                ? new Color(0.14f, 0.13f, 0.12f, 0.72f)
                : new Color(0.45f, 0.45f, 0.44f, 0.45f);

            var emission = col.Ps.emission;
            emission.enabled = true;
            emission.rateOverTime = (heavy ? 6f : 2f) * Mathf.Max(0.25f, scale);

            if (!col.Ps.isPlaying) col.Ps.Play();
        }

        private void EnsureMaterial()
        {
            if (smokeMat == null && SmokeFx.Puff != null)
            {
                smokeMat = new Material(SmokeFx.Puff)
                {
                    name = "BoscaliSummer.WarzoneSmokeColumnMat",
                    hideFlags = HideFlags.HideAndDontSave
                };
            }
        }
    }
}
