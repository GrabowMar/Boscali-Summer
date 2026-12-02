using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Megaplane
{
    internal static class MegaplaneRailShot
    {
        // The destroyer's Gun plays sparks and movingEmitter. The latter owns its
        // smoke, flame and spark subemitters. Keep each complete tree so Unity
        // remaps those references when the Groza template and aircraft are cloned.
        internal static void Fit(Gun gun, Gun stock, Transform muzzle, bool trident)
        {
            if (muzzle == null) return;
            ParticleSystem[] previous = gun.muzzleParticles ?? Array.Empty<ParticleSystem>();
            if (GameManager.IsHeadless)
            {
                gun.muzzleParticles = Array.Empty<ParticleSystem>();
                return;
            }
            if (stock == null || stock.muzzleParticles == null || stock.muzzleParticles.Length == 0)
            {
                if (trident)
                    foreach (ParticleSystem effect in previous)
                        if (effect != null)
                        {
                            effect.transform.SetParent(muzzle, true);
                            effect.transform.SetPositionAndRotation(muzzle.position, muzzle.rotation);
                        }
                return;
            }

            gun.fireSounds = stock.fireSounds;
            gun.tracerColor = stock.tracerColor;
            gun.tracerSize = stock.tracerSize * (trident ? 1.15f : 1.04f);
            gun.impactEffectGround = stock.impactEffectGround;
            gun.impactEffectArmor = stock.impactEffectArmor;
            gun.impactEffectWater = stock.impactEffectWater;
            gun.selfDestructEffect = stock.selfDestructEffect;

            var holder = new GameObject("GrozaRailDischarge");
            holder.transform.SetParent(muzzle, false);
            Vector3 scale = muzzle.lossyScale;
            holder.transform.localScale = new Vector3(1f / scale.x, 1f / scale.y, 1f / scale.z);
            var effects = new List<ParticleSystem>(stock.muzzleParticles.Length);
            var global = new List<ParticleSystem>();
            Transform stockMuzzle = stock.muzzles[0];
            bool nativeTrees = trident && previous.Any(p => p != null && p.name == "movingEmitter");
            foreach (ParticleSystem source in stock.muzzleParticles)
            {
                ParticleSystem effect = nativeTrees ? previous.FirstOrDefault(p => p != null && p.name == source.name) : null;
                if (effect == null)
                    effect = Object.Instantiate(source, holder.transform, false);
                else
                    effect.transform.SetParent(holder.transform, false);
                effect.name = source.name;
                effect.transform.localPosition = stockMuzzle.InverseTransformPoint(source.transform.position);
                effect.transform.localRotation = Quaternion.Inverse(stockMuzzle.rotation) * source.transform.rotation;
                effect.transform.localScale = source.transform.lossyScale;
                foreach (ParticleSystem system in effect.GetComponentsInChildren<ParticleSystem>(true))
                {
                    ParticleSystem.MainModule main = system.main;
                    main.playOnAwake = false;
                    main.startSizeMultiplier *= trident ? 1.12f : 1.04f;
                    if (!trident && system.name == "smokeLine") main.startLifetimeMultiplier *= .65f;
                    global.Add(system);
                }
                effects.Add(effect);
            }
            foreach (ParticleSystem unused in previous.Except(effects))
                if (unused != null)
                {
                    // A naval muzzle can itself be the ballistic transform. Leave that
                    // transform intact when retiring the smaller gun's original flash.
                    unused.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                    foreach (ParticleSystemRenderer renderer in unused.GetComponentsInChildren<ParticleSystemRenderer>(true))
                        if (!renderer.transform.IsChildOf(holder.transform)) renderer.enabled = false;
                }
            holder.AddComponent<SetGlobalParticles>().systems = global;
            gun.muzzleParticles = effects.ToArray();
        }
    }
}
