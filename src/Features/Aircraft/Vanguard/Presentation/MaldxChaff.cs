using UnityEngine;
using BoscaliSummer.Core.Fx;
using BoscaliSummer.Features.Vanguard.Domain;

namespace BoscaliSummer.Features.Vanguard.Presentation
{
    internal static class MaldxChaff
    {
        private static readonly ChaffVisuals Visuals = new ChaffVisuals();

        public static void Clear() => Visuals.Clear();

        public static void Attach(Missile missile)
        {
            if (VanguardKeys.RoleOf(missile.definition.jsonKey) != VanguardRole.Decoy || Datum.origin == null) return;

            var go = new GameObject("Vanguard / Bait Chaff");
            go.SetActive(false);
            go.transform.SetParent(missile.transform, false);
            ParticleSystem particles = go.AddComponent<ParticleSystem>();
            if (!Visuals.Configure(particles, Datum.origin, MaldxRules.ChaffSeconds, ribbon: true))
            {
                UnityEngine.Object.Destroy(go);
                return;
            }
            go.SetActive(true);

            missile.onDisableUnit += _ =>
            {
                if (go == null) return;
                go.transform.SetParent(Datum.origin, true);
                ParticleSystem.EmissionModule stop = particles.emission;
                stop.enabled = false;
                UnityEngine.Object.Destroy(go, particles.main.startLifetime.constantMax);
            };
        }
    }
}
