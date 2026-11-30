using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace BoscaliSummer.Features.Effects.Buildings
{
    // Two recycled rings of URP decal projectors: breaches/scars, and gun pocks (so strafing never evicts breaches).
    // Marks fade in, and the mark about to be recycled fades out first, so nothing pops.
    internal sealed class DamageDecals
    {
        private struct Slot
        {
            internal DecalProjector Projector;
            internal float From, To, Start, Duration;
            internal bool Fading;
        }

        internal const int MainCount = 64, GunCount = 24;
        private readonly Slot[] main = new Slot[MainCount];
        private readonly Slot[] gun = new Slot[GunCount];
        private int mainHead, gunHead, fading;
        private Material material;
        private bool warmed;

        internal int Active
        {
            get
            {
                int active = 0;
                foreach (Slot slot in main) if (slot.Projector != null && slot.Projector.enabled) active++;
                foreach (Slot slot in gun) if (slot.Projector != null && slot.Projector.enabled) active++;
                return active;
            }
        }

        // centre is a Unity world position (GlobalPosition.ToLocalPosition()); outward points away from the surface.
        internal void Place(bool isGun, Vector3 centre, Vector3 outward, float width, float height, float opacity,
            float rollDegrees, float fadeIn)
        {
            Slot[] ring = isGun ? gun : main;
            ref int head = ref isGun ? ref gunHead : ref mainHead;
            int index = head;
            head = (head + 1) % ring.Length;
            // Look further ahead than one event places marks, so the mark about to be reused has begun fading.
            int next = (index + 8) % ring.Length;
            if (ring[next].Projector != null && ring[next].Projector.enabled)
                FadeTo(ref ring[next], 0f, 1f);

            ref Slot slot = ref ring[index];
            if (slot.Projector == null && !Create(ref slot)) return;
            DecalProjector projector = slot.Projector;
            Vector3 forward = -outward.normalized;
            Vector3 up = Vector3.ProjectOnPlane(Vector3.up, forward);
            if (up.sqrMagnitude < 0.01f) up = Vector3.ProjectOnPlane(Vector3.forward, forward);
            float largest = Mathf.Max(width, height);
            float depth = Mathf.Clamp(largest * 0.4f, 1f, 6f);
            projector.transform.SetPositionAndRotation(centre - forward * (depth * 0.45f),
                Quaternion.AngleAxis(rollDegrees, forward) * Quaternion.LookRotation(forward, up));
            projector.size = new Vector3(width, height, depth);
            projector.drawDistance = HitEscalation.DecalDrawDistance(largest);
            projector.startAngleFade = 60f;
            projector.endAngleFade = 80f;
            projector.renderingLayerMask = ~0u;
            if (material != null) projector.material = material;
            projector.enabled = true;
            if (slot.Fading) { slot.Fading = false; fading--; }
            projector.fadeFactor = fadeIn > 0f ? 0f : opacity;
            if (fadeIn > 0f) FadeTo(ref slot, opacity, fadeIn);
        }

        private static bool Create(ref Slot slot)
        {
            if (GameAssets.i == null || GameAssets.i.scorchMarkDecal == null || Datum.origin == null) return false;
            GameObject mark = Object.Instantiate(GameAssets.i.scorchMarkDecal, Datum.origin, false);
            mark.name = "BoscaliSummer.BuildingDamageMark";
            if (mark.TryGetComponent(out MeshRenderer renderer)) renderer.enabled = false;
            if (!mark.TryGetComponent(out slot.Projector)) { Object.Destroy(mark); return false; }
            mark.SetActive(true);
            return true;
        }

        private void FadeTo(ref Slot slot, float to, float duration)
        {
            slot.From = slot.Projector.fadeFactor;
            slot.To = to;
            slot.Start = Time.timeSinceLevelLoad;
            slot.Duration = Mathf.Max(0.01f, duration);
            if (!slot.Fading) { slot.Fading = true; fading++; }
        }

        internal void Tick()
        {
            if (!warmed && ScorchDecalMaterialResolver.Step())
            {
                material = ScorchDecalMaterialResolver.Resolve();
                warmed = true;
            }
            if (fading == 0) return;
            float now = Time.timeSinceLevelLoad;
            Advance(main, now);
            Advance(gun, now);
        }

        private void Advance(Slot[] ring, float now)
        {
            for (int i = 0; i < ring.Length; i++)
            {
                ref Slot slot = ref ring[i];
                if (!slot.Fading) continue;
                if (slot.Projector == null) { slot.Fading = false; fading--; continue; }
                float u = Mathf.Clamp01((now - slot.Start) / slot.Duration);
                slot.Projector.fadeFactor = Mathf.Lerp(slot.From, slot.To, u);
                if (u < 1f) continue;
                slot.Fading = false; fading--;
                if (slot.To <= 0f) slot.Projector.enabled = false;
            }
        }

        internal void Clear()
        {
            Disable(main);
            Disable(gun);
            mainHead = gunHead = fading = 0;
            warmed = false;
            material = null;
        }

        private static void Disable(Slot[] ring)
        {
            for (int i = 0; i < ring.Length; i++)
            {
                if (ring[i].Projector != null) ring[i].Projector.enabled = false;
                ring[i].Fading = false;
            }
        }
    }
}
