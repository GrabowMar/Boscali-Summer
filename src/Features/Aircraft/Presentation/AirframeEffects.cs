using BoscaliSummer.Core.Effects.Fx;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Presentation;

// Airframes that hide every donor renderer also hide the donor's particle renderers, so wingtip vortices, wing vapour, the
// transonic cone, contrails and scrape sparks never show. Template time only: the spawned copies inherit the result.
internal static class AirframeEffects
{
    /// <summary>Re-enables the donor VaporEffect and scrape-spark particle renderers (call after the donor renderers are hidden).</summary>
    internal static void ShowDonorParticles(Aircraft aircraft)
    {
        foreach (VaporEffect effect in aircraft.GetComponentsInChildren<VaporEffect>(true))
        {
            if (effect.emitters == null) continue;
            foreach (VaporEmitter emitter in effect.emitters)
                if (emitter != null && emitter.particles != null) Show(emitter.particles);
        }
        if (aircraft.sparksEmitter != null) Show(aircraft.sparksEmitter);
    }

    /// <summary>Takes the donor's vapour off an aircraft that flies where there is no air (call before <see cref="ShowDonorParticles"/>).</summary>
    internal static void DropVapour(Aircraft aircraft)
    {
        foreach (VaporEffect effect in aircraft.GetComponentsInChildren<VaporEffect>(true)) Object.DestroyImmediate(effect);
    }

    /// <summary>
    /// Moves the donor vapour emitter <paramref name="system"/> (wingtipvortex_L, wingVapor_R, vaporCone...) onto the visible
    /// art of the part named <paramref name="hostPart"/>, at <paramref name="t"/> across its root-space bounds per axis (0 min, .5 centre,
    /// 1 max), so it emits from the new art and leaves with that part. The donor emit transform is the particle object itself.
    /// </summary>
    internal static void RehomeVapour(Aircraft aircraft, string system, string hostPart, Vector3 t)
    {
        AeroPart host = null;
        foreach (AeroPart part in aircraft.GetComponentsInChildren<AeroPart>(true))
            if (part.name == hostPart) { host = part; break; }
        if (host == null || !TryArtBounds(aircraft.transform, host, out Bounds art))
        {
            ModLog.WarnOnce($"vapour-anchor-{aircraft.name}-{system}", $"{aircraft.name}: no visible art to anchor {system} on; left at the donor spot.");
            return;
        }
        Vector3 at = aircraft.transform.TransformPoint(art.min + Vector3.Scale(art.size, t));
        foreach (VaporEffect effect in aircraft.GetComponentsInChildren<VaporEffect>(true))
        {
            if (effect.emitters == null) continue;
            foreach (VaporEmitter emitter in effect.emitters)
            {
                if (emitter == null || emitter.particles == null || emitter.particles.name != system) continue;
                Move(emitter.particles.transform, host.transform, at);
                if (emitter.emitTransforms == null) continue;
                foreach (Transform emit in emitter.emitTransforms)
                    if (emit != null && !emit.IsChildOf(emitter.particles.transform)) Move(emit, host.transform, at);
            }
        }
    }

    /// <summary>
    /// Plays a part's joint tear sound on separation. The game plays PartJoint.breakSound only for tensor joints
    /// (AeroPart.Part_OnTensorBreak), and rebuilt airframes have none. Call from OnDetach once attachInfo.Broken, which fires on every peer.
    /// </summary>
    internal static void PlayBreakSound(UnitPart part, AudioClip clip)
    {
        if (part == null || clip == null || part.parentUnit == null || part.parentUnit.displayDetail < 1f || SoundManager.i == null) return;
        // Same source settings as AeroPart.Part_OnTensorBreak.
        AudioSource source = part.gameObject.AddComponent<AudioSource>();
        AudioKit.Route(source, AudioMixerKind.Effects);
        source.bypassListenerEffects = true;
        source.clip = clip;
        source.pitch = Random.Range(0.7f, 1.5f);
        source.spatialBlend = 1f;
        source.dopplerLevel = 1f;
        source.spread = 5f;
        source.maxDistance = 500f;
        source.minDistance = 5f;
        source.volume = 0.8f;
        source.Play();
        Object.Destroy(source, 3f);
    }

    private static void Show(ParticleSystem particles)
    {
        if (particles.TryGetComponent(out ParticleSystemRenderer renderer)) renderer.enabled = true;
    }

    private static void Move(Transform t, Transform host, Vector3 world)
    {
        t.SetParent(host, true);
        t.position = world;
    }

    // Root-space bounds of the visible meshes the host part owns itself: child parts and the rotor that turns on it excluded.
    internal static bool TryArtBounds(Transform root, AeroPart host, out Bounds bounds)
    {
        bounds = default;
        bool any = false;
        foreach (MeshFilter filter in host.GetComponentsInChildren<MeshFilter>(true))
        {
            if (filter.sharedMesh == null || filter.GetComponentInParent<AeroPart>(true) != host) continue;
            if (!filter.TryGetComponent(out MeshRenderer renderer) || !renderer.enabled || filter.name.Contains("Blade") || filter.name.Contains("Blur")) continue;
            Grow(ref bounds, ref any, root, filter);
        }
        return any;
    }

    /// <summary>Takes a mesh into bounds measured in the frame of <paramref name="root"/>.</summary>
    internal static void Grow(ref Bounds bounds, ref bool any, Transform root, MeshFilter filter)
    {
        Bounds mesh = filter.sharedMesh.bounds;
        for (int i = 0; i < 8; i++)
        {
            Vector3 corner = mesh.center + Vector3.Scale(mesh.extents, new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
            Vector3 p = root.InverseTransformPoint(filter.transform.TransformPoint(corner));
            if (any) bounds.Encapsulate(p);
            else { bounds = new Bounds(p, Vector3.zero); any = true; }
        }
    }
}
