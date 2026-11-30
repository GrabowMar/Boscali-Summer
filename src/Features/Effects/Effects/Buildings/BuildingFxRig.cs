using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Fx;

namespace BoscaliSummer.Features.Effects.Buildings
{
    // One persistent, manually-emitted particle system per look, built from the mod's particle bundle prefabs.
    // Every building effect is Emit() calls on these: no per-event GameObjects.
    internal sealed class BuildingFxRig
    {
        internal enum Fx { Roll, Plume, Chunks, Curtain, Dark, Embers, Sparks, Puff, Glow, RuinPlume, RuinDark }

        private static readonly (string Prefab, string Child, int Capacity)[] Table =
        {
            ("fx-collapse-dust", "GroundRoll", 400),
            ("fx-collapse-dust", "Plume", 1200),
            ("fx-collapse-dust", "Chunks", 240),
            ("fx-collapse-dust", "Curtain", 240),
            ("fx-fuel-fireball", "BlackSmoke", 800),
            ("fx-fuel-fireball", "Embers", 200),
            ("fx-hit-sparks", "Sparks", 300),
            ("fx-hit-sparks", "SmokePuff", 240),
            ("fx-hit-sparks", "Pop", 48),
            // Background ruin smoke gets its own emitters so it can never starve event effects.
            ("fx-collapse-dust", "Plume", 1200),
            ("fx-fuel-fireball", "BlackSmoke", 800),
        };

        private static readonly Color32 DebrisDark = new Color32(0x3a, 0x34, 0x2e, 255), DebrisLight = new Color32(0x6a, 0x60, 0x54, 255);

        // Emit overrides the authored start colour, so debris needs its concrete tint passed explicitly.
        internal static Color32 Debris() => Color32.Lerp(DebrisDark, DebrisLight, Random.value);

        private readonly ParticleSystem[] systems = new ParticleSystem[Table.Length];
        private readonly List<ParticleSystem> found = new List<ParticleSystem>(8);
        private GameObject root;
        private bool failed;
        private ParticleSystem.EmitParams emit;

        internal int Live
        {
            get
            {
                int live = 0;
                foreach (ParticleSystem system in systems) if (system != null) live += system.particleCount;
                return live;
            }
        }

        internal bool Ensure(float particleScale)
        {
            if (root != null) return true;
            if (failed || GameManager.IsHeadless || Datum.origin == null) return false;
            root = new GameObject("BoscaliSummer.BuildingFx");
            root.transform.SetParent(Datum.origin, false);
            int built = 0;
            for (int i = 0; i < Table.Length; i++)
            {
                systems[i] = Build(Table[i].Prefab, Table[i].Child, Table[i].Capacity, particleScale);
                if (systems[i] != null) built++;
                else Debug.LogWarning("[BuildingFx] missing particle system " + Table[i].Prefab + "/" + Table[i].Child);
            }
            if (built == 0) { failed = true; Object.Destroy(root); root = null; return false; }
            return true;
        }

        private ParticleSystem Build(string prefabId, string child, int capacity, float particleScale)
        {
            GameObject prefab = ParticleFx.Prefab(prefabId);
            if (prefab == null) return null;
            found.Clear();
            prefab.GetComponentsInChildren(true, found);
            ParticleSystem source = null;
            foreach (ParticleSystem candidate in found) if (candidate.name == child) { source = candidate; break; }
            found.Clear();
            if (source == null) return null;

            ParticleSystem system = Object.Instantiate(source, root.transform, false);
            system.name = child;
            // Drop anything nested under the cloned child; each look is a single flat emitter.
            for (int i = system.transform.childCount - 1; i >= 0; i--) Object.Destroy(system.transform.GetChild(i).gameObject);
            system.transform.localPosition = Vector3.zero;
            system.transform.localRotation = Quaternion.identity;
            system.transform.localScale = Vector3.one;
            system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            ParticleSystem.MainModule main = system.main;
            main.loop = true;
            main.playOnAwake = false;
            main.duration = 1f;
            main.startDelay = 0f;
            main.simulationSpace = ParticleSystemSimulationSpace.Custom;
            main.customSimulationSpace = Datum.origin;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.maxParticles = Mathf.Max(8, Core.Contracts.FxBudget.ScaleCount(capacity, particleScale));
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
            ParticleSystem.EmissionModule emission = system.emission;
            emission.enabled = false;
            ParticleSystem.ShapeModule shape = system.shape;
            shape.enabled = false;
            ParticleSystem.CollisionModule collision = system.collision;
            collision.enabled = false;
            // Authored motion was tuned for short one-shot lifetimes; the velocity passed to Emit drives everything here.
            ParticleSystem.VelocityOverLifetimeModule drift = system.velocityOverLifetime;
            drift.enabled = false;
            ParticleSystem.NoiseModule noise = system.noise;
            if (noise.enabled) noise.strengthMultiplier *= 0.3f;
            if (system.TryGetComponent(out ParticleSystemRenderer renderer))
            {
                // A screen-size floor keeps far columns readable; the cap bounds overdraw in fly-throughs.
                renderer.minParticleSize = 0.002f;
                renderer.maxParticleSize = 0.5f;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            system.Play(false);
            return system;
        }

        // Position is a Datum.origin-local point, the same convention as ParticleEffectManager.EmitParticles.
        internal void Emit(Fx fx, Vector3 originLocal, Vector3 velocity, float size, float life, Color32 colour)
        {
            ParticleSystem system = systems[(int)fx];
            if (root == null || system == null || size <= 0f) return;
            emit.position = originLocal;
            emit.velocity = velocity;
            emit.startSize = size;
            emit.startLifetime = life;
            emit.startColor = colour;
            system.Emit(emit, 1);
        }

        internal void Clear()
        {
            foreach (ParticleSystem system in systems) if (system != null) system.Clear(false);
        }

        internal void Reset()
        {
            if (root != null) Object.Destroy(root);
            root = null;
            failed = false;
            System.Array.Clear(systems, 0, systems.Length);
        }
    }
}
