using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Vanguard.Domain;
using BoscaliSummer.Features.Vanguard.Networking;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal sealed partial class VanguardFlight
    {
        private float shadowNextJam;
        private float shadowNextPlan;

        private void TickShadow()
        {
            if (!missile.IsServer) return;
            float age = missile.timeSinceSpawn;
            GlobalPosition here = missile.GlobalPosition();
            if (target is Missile || missile.NetworkHQ == null || !Hostile(target, missile.NetworkHQ))
            {
                if (age >= MaldjShadow.ArmDelay)
                {
                    MaldjNet.Send(MaldjNet.TargetLost, launcher, target, here);
                    RemoveQuietly(missile);
                }
                return;
            }

            GlobalPosition targetAt = target.GlobalPosition();
            Vector3 relative = targetAt - here;
            Vector3 targetVelocity = target.rb != null ? target.rb.velocity : Vector3.zero;
            float now = Time.timeSinceLevelLoad;
            float rangeSquared = relative.sqrMagnitude;
            bool terminal = rangeSquared <= MaldjShadow.TerminalRange * MaldjShadow.TerminalRange;
            bool inJamRange = MaldjShadow.Jamming(age, rangeSquared);
            Vector3 step = (missile.rb.velocity - targetVelocity) * Time.fixedDeltaTime;

            if (inJamRange && MaldjShadow.TryBurst(relative, step, out float fraction) && CanSeeShadowTarget())
            {
                GlobalPosition burstAt = here + missile.rb.velocity * (fraction * Time.fixedDeltaTime);
                MaldjService.Discharge(target, launcher);
                MaldjNet.Send(MaldjNet.Burst, launcher, target, burstAt);
                RemoveQuietly(missile);
                return;
            }

            if (inJamRange && now >= shadowNextJam)
            {
                shadowNextJam = now + MaldjShadow.JamInterval;
                if (CanSeeShadowTarget()) MaldjService.Jam(target, missile);
            }

            if (terminal)
            {
                missile.SetThrottle(MaldjShadow.Throttle(missile.speed));
                missile.SetAimpoint(targetAt + targetVelocity * Mathf.Min(1.2f,
                    Mathf.Sqrt(rangeSquared) / Mathf.Max(missile.speed, 100f)), targetVelocity);
            }
            else if (now >= shadowNextPlan)
            {
                shadowNextPlan = now + PlanInterval;
                GlobalPosition aim = TargetPosition(out _);
                if (missile.TryGetComponent(out OpticalSeekerCruiseMissile seeker)) aim = seeker.TerrainWaypoint(aim);
                missile.SetThrottle(MaldjShadow.Throttle(missile.speed));
                missile.SetAimpoint(aim, Vector3.zero);
            }
        }

        private bool CanSeeShadowTarget() => target.LineOfSight(missile.transform.position, 1000f);
    }

    internal sealed class MaldjService : MonoBehaviour, ISceneService
    {
        private sealed class Pulse
        {
            public Unit Target, Source;
            public float Until;
        }

        private static readonly List<Pulse> Bursts = new List<Pulse>();
        private float next;

        internal static void Configure(WeaponInfo info)
        {
            TargetRequirements limits = info.targetRequirements;
            limits.maxAltitude = 12000f;
            limits.maxSpeed = 450f;
            info.targetRequirements = limits;
            var roles = info.effectiveness;
            roles.antiRadar = 1f;
            roles.antiAir = 0.25f;
            info.effectiveness = roles;
        }

        public void ResetForScene()
        {
            Bursts.Clear();
            next = 0f;
        }

        private void OnDestroy() => Bursts.Clear();

        public static void Jam(Unit target, Unit source) => target.Jam(new Unit.JamEventArgs
        {
            jammingUnit = source,
            jamAmount = MaldjShadow.JamAmount,
        });

        public static void Discharge(Unit target, Unit source)
        {
            if (!GameAccess.IsServer()) return;
            Jam(target, source);
            Pulse pulse = Bursts.Find(active => active.Target == target);
            if (pulse == null)
            {
                pulse = new Pulse { Target = target };
                Bursts.Add(pulse);
            }
            pulse.Source = source;
            pulse.Until = Time.timeSinceLevelLoad + MaldjShadow.BurstSeconds;
        }

        private void Update()
        {
            if (Bursts.Count == 0 || !GameAccess.IsServer()) return;
            float now = Time.timeSinceLevelLoad;
            if (now < next) return;
            next = now + MaldjShadow.JamInterval;
            for (int i = Bursts.Count - 1; i >= 0; i--)
            {
                Pulse pulse = Bursts[i];
                if (pulse.Target == null || pulse.Target.disabled || now >= pulse.Until)
                    Bursts.RemoveAt(i);
                else Jam(pulse.Target, pulse.Source != null ? pulse.Source : null);
            }
        }
    }
}
