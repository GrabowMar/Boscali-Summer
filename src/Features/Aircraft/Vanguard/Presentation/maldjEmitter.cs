using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Features.Vanguard.Domain;

namespace BoscaliSummer.Features.Vanguard.Presentation
{
    internal sealed class MaldjEmitter : MonoBehaviour
    {
        private static readonly int EmissionColor = Shader.PropertyToID("_EmissionColor");
        private static readonly List<MaldjEmitter> Live = new List<MaldjEmitter>();
        private readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        private Missile missile;
        private Renderer[] glows;
        private Color glowBase = new Color(0.06f, 0.53f, 0.75f);
        private float nextCheck;
        private bool jamming;

        public static void Attach(Missile missile)
        {
            if (VanguardKeys.RoleOf(missile.definition.jsonKey) != VanguardRole.Jammer ||
                missile.TryGetComponent<MaldjEmitter>(out _)) return;
            var emitter = missile.gameObject.AddComponent<MaldjEmitter>();
            emitter.missile = missile;
            Live.Add(emitter);
            emitter.Bind();
        }

        public static void ResetScene() => Live.Clear();

        internal static MaldjEmitter FindOwned(Unit owner)
        {
            MaldjEmitter newest = null;
            foreach (MaldjEmitter emitter in Live)
            {
                if (emitter == null || emitter.missile == null || emitter.missile.disabled || emitter.missile.owner != owner) continue;
                if (newest == null || emitter.missile.timeSinceSpawn < newest.missile.timeSinceSpawn) newest = emitter;
            }
            return newest;
        }

        public bool Jamming => jamming;

        public Unit LockedTarget()
        {
            if (missile == null || !UnitRegistry.TryGetUnit(missile.targetID, out Unit target) ||
                target == null || target.disabled || target is Missile || target.NetworkHQ == null ||
                target.NetworkHQ == missile.NetworkHQ) return null;
            return target;
        }

        public float RangeTo(Unit target) => FastMath.Distance(missile.GlobalPosition(), target.GlobalPosition());

        private void Bind()
        {
            Transform visual = missile.transform.Find("VanguardVisual");
            if (visual == null) return;
            var lamps = new List<Renderer>();
            foreach (Renderer renderer in visual.GetComponentsInChildren<Renderer>(true))
                if (renderer.name.StartsWith("Glow", StringComparison.Ordinal)) lamps.Add(renderer);
            glows = lamps.ToArray();
            if (glows.Length > 0 && glows[0].sharedMaterial != null && glows[0].sharedMaterial.HasProperty(EmissionColor))
            {
                Color authored = glows[0].sharedMaterial.GetColor(EmissionColor);
                if (authored.maxColorComponent > 0.01f) glowBase = authored;
            }
        }

        private void Update()
        {
            if (missile == null || missile.disabled)
            {
                Live.Remove(this);
                enabled = false;
                return;
            }
            if (Time.time >= nextCheck)
            {
                nextCheck = Time.time + 0.15f;
                Unit target = LockedTarget();
                jamming = target != null && MaldjShadow.Jamming(missile.timeSinceSpawn,
                    (target.GlobalPosition() - missile.GlobalPosition()).sqrMagnitude) &&
                    target.LineOfSight(missile.transform.position, 1000f);
            }
            if (glows == null) return;
            Color glow = glowBase * MaldjShadow.Glow(jamming, Time.time);
            foreach (Renderer renderer in glows)
            {
                if (renderer == null) continue;
                renderer.GetPropertyBlock(block);
                block.SetColor(EmissionColor, glow);
                renderer.SetPropertyBlock(block);
            }
        }

        private void OnDestroy() => Live.Remove(this);
    }
}
