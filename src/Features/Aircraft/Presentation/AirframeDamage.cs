using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>
/// The damage every aircraft shows, by the rules of the stock ones: an engine smokes and then burns, and a part that comes off tears with
/// a sound and throws debris of its size (standard: nomodkit's aircraft/QUALITY.md).
/// </summary>
internal static class AirframeDamage
{
    private const float SmokesBelow = 50f, BurnsBelow = 20f;
    private static readonly Dictionary<string, GameObject> stock = new Dictionary<string, GameObject>(StringComparer.Ordinal);

    /// <summary>Template time, once the parts have their joints and their art. Bind joints with torn faces first.</summary>
    /// <param name="engines">The parts that carry an engine or a lift fan.</param>
    internal static void Standard(Aircraft aircraft, params string[] engines)
    {
        AeroPart[] parts = aircraft.GetComponentsInChildren<AeroPart>(true);
        foreach (AeroPart part in parts)
        {
            if (part.Joints == null || part.Joints.Length == 0) continue;
            if (!part.TryGetComponent(out AirframeFracture _)) AirframeFracture.Bind(part);
            if (!AirframeEffects.TryArtBounds(aircraft.transform, part, out Bounds art)) continue;
            float size = art.size.x * art.size.y * art.size.z;
            GameObject debris = size < .5f ? null : Stock(size < 8f ? "fragments_small" : size < 150f ? "fragments_med" : "fragments_large");
            part.disintegrationEffects = debris != null ? new[] { debris } : Array.Empty<GameObject>();
        }
        Engines(aircraft, engines);
    }

    /// <summary>Only the smoke and the fire, for an aircraft that tears its own way.</summary>
    internal static void Engines(Aircraft aircraft, params string[] engines)
    {
        foreach (AeroPart part in aircraft.GetComponentsInChildren<AeroPart>(true))
        {
            if (Array.IndexOf(engines, part.name) < 0 || !AirframeEffects.TryArtBounds(aircraft.transform, part, out Bounds art)) continue;
            float size = art.size.x * art.size.y * art.size.z;
            Vector3 at = part.transform.InverseTransformPoint(aircraft.transform.TransformPoint(art.center));
            part.damageEffects = new List<DamageEffect>
            {
                new DamageEffect { threshold = SmokesBelow, prefab = Offset(aircraft, "smoulder_small", at) },
                new DamageEffect { threshold = BurnsBelow, prefab = Offset(aircraft, size < 8f ? "fire_tiny" : "fire_med", at) },
            };
            part.damageEffects.RemoveAll(e => e.prefab == null);
        }
    }

    // The game spawns an effect on the part's pivot, which is a joint or a hinge here: a copy that carries its own offset burns in the art.
    // It lives beside the aircraft's template, under the same inactive holder.
    private static GameObject Offset(Aircraft aircraft, string name, Vector3 at)
    {
        GameObject effect = Stock(name);
        if (effect == null) return null;
        GameObject copy = Object.Instantiate(effect, aircraft.transform.parent, false);
        copy.name = name;
        copy.transform.localPosition = at;
        // The stock smoulder lists none of its particle systems, so the game takes it away after a second. Here it lasts until repair, with the
        // trail numbers of fire_tiny's smoke; a looping system out of view would otherwise pause, and an empty one counts as burnt out.
        DamageParticles particles = copy.GetComponent<DamageParticles>();
        if (particles.systemBehaviours.Length > 0) return copy;
        particles.systemBehaviours = Array.ConvertAll(copy.GetComponentsInChildren<ParticleSystem>(true), system =>
        {
            ParticleSystem.MainModule main = system.main;
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
            return new DamageParticles.SystemBehaviour
                { system = system, increaseRateWithSpeed = .075f, reduceOpacityWithSpeed = 2f, reduceLifeWithSpeed = .02f };
        });
        return copy;
    }

    // The game's own effects, taken from the first stock aircraft that uses them.
    private static GameObject Stock(string name)
    {
        if (stock.TryGetValue(name, out GameObject known) && known != null) return known;
        foreach (UnitDefinition definition in Encyclopedia.Lookup.Values)
        {
            if (!(definition is AircraftDefinition) || definition.unitPrefab == null) continue;
            foreach (UnitPart part in definition.unitPrefab.GetComponentsInChildren<UnitPart>(true))
            {
                foreach (GameObject debris in part.disintegrationEffects ?? Array.Empty<GameObject>())
                    if (debris != null && debris.name == name) return stock[name] = debris;
                foreach (DamageEffect effect in part.damageEffects ?? new List<DamageEffect>())
                    if (effect.prefab != null && effect.prefab.name == name) return stock[name] = effect.prefab;
            }
        }
        ModLog.WarnOnce("damage-" + name, "No stock aircraft uses " + name + ", so ours go without it.");
        return null;
    }
}
