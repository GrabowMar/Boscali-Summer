using UnityEngine;
using BoscaliSummer.Core.Fx;

namespace BoscaliSummer.Features.SeaStructures.Runtime
{
    internal sealed class SeaFire
    {

        private readonly GameObject fire, smoke, ball;

        private SeaFire(GameObject fire, GameObject smoke, GameObject ball)
        {
            this.fire = fire;
            this.smoke = smoke;
            this.ball = ball;
        }

        internal static SeaFire Bind(GameObject structure)
        {
            GameObject fire = null, smoke = null, ball = null;
            foreach (FuelTank tank in structure.GetComponentsInChildren<FuelTank>(true))
            {
                fire = fire != null ? fire : tank.fireEffect;
                smoke = smoke != null ? smoke : tank.leakEffect;
                ball = ball != null ? ball : tank.fireball;
            }
            return new SeaFire(fire, smoke, ball);
        }

        internal GameObject Attach(Transform parent, Vector3 local, float scale, bool flame, UnitPart part = null)
        {
            GameObject prefab = flame ? fire : smoke;
            if (prefab == null || parent == null) return null;
            GameObject fx = Object.Instantiate(prefab, parent, false);
            fx.name = flame ? "BS_SeaFlame" : "BS_SeaSmoke";
            fx.transform.localPosition = local;
            fx.transform.localRotation = Quaternion.identity;
            fx.transform.localScale = Vector3.one * scale;
            foreach (ParticleSystem system in fx.GetComponentsInChildren<ParticleSystem>(true))
            {
                ParticleSystem.MainModule main = system.main;
                main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            }
            if (fx.TryGetComponent(out DamageParticles damage)) damage.fireDamage = 0f;
            damage = fx.GetComponentInChildren<DamageParticles>(true);
            if (damage != null)
            {
                damage.fireDamage = 0f;
                if (part != null) part.AddHostedParticles(damage);
            }
            return fx;
        }

        internal GameObject Ball(Vector3 world, float scale)
        {
            if (ball != null && Datum.origin != null)
            {
                GameObject fx = Object.Instantiate(ball, Datum.origin, false);
                fx.name = "BS_SeaFireball";
                fx.transform.SetPositionAndRotation(world, Quaternion.identity);
                fx.transform.localScale = Vector3.one * scale;
                foreach (DamageParticles damage in fx.GetComponentsInChildren<DamageParticles>(true))
                    damage.fireDamage = 0f;
                Object.Destroy(fx, 12f);
                return fx;
            }
            GameObject spawned = ParticleFx.Spawn("fx-fuel-fireball", world, Quaternion.identity, scale);
            if (spawned != null)
                foreach (DamageParticles damage in spawned.GetComponentsInChildren<DamageParticles>(true))
                    damage.fireDamage = 0f;
            return spawned;
        }
    }
}
