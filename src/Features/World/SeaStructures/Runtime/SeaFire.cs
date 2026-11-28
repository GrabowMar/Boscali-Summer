using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Fx;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Features.SeaStructures.Runtime
{
    internal sealed class SeaFire
    {
        private static readonly AccessTools.FieldRef<FuelTank, GameObject> FireFx = AccessTools.FieldRefAccess<FuelTank, GameObject>("fireEffect");
        private static readonly AccessTools.FieldRef<FuelTank, GameObject> LeakFx = AccessTools.FieldRefAccess<FuelTank, GameObject>("leakEffect");
        private static readonly AccessTools.FieldRef<FuelTank, GameObject> BallFx = AccessTools.FieldRefAccess<FuelTank, GameObject>("fireball");
        private static readonly AccessTools.FieldRef<DamageParticles, float> FireDamage = AccessTools.FieldRefAccess<DamageParticles, float>("fireDamage");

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
                fire = fire != null ? fire : FireFx(tank);
                smoke = smoke != null ? smoke : LeakFx(tank);
                ball = ball != null ? ball : BallFx(tank);
            }
            return new SeaFire(fire, smoke, ball);
        }

        internal bool HasFire => fire != null || smoke != null;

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
            if (fx.TryGetComponent(out DamageParticles damage)) FireDamage(damage) = 0f;
            damage = fx.GetComponentInChildren<DamageParticles>(true);
            if (damage != null)
            {
                FireDamage(damage) = 0f;
                part?.AddHostedParticles(damage);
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
                    FireDamage(damage) = 0f;
                Object.Destroy(fx, 12f);
                return fx;
            }
            GameObject spawned = ParticleFx.Spawn("fx-fuel-fireball", world, Quaternion.identity, scale);
            if (spawned != null)
                foreach (DamageParticles damage in spawned.GetComponentsInChildren<DamageParticles>(true))
                    FireDamage(damage) = 0f;
            return spawned;
        }
    }
}
