using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Features.Vanguard.Domain;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal sealed partial class VanguardFlight
    {
        private static readonly List<float> lockAngles = new List<float>();
        private float nextPilotLock;

        private void TickPilotWeapons()
        {
            DroneWeapon trigger = DronePilot.Trigger(missile, out Unit chosen);
            if (role == VanguardRole.Sentinel) { if (sentinel != null) sentinel.TickPiloted(trigger == DroneWeapon.Gun); return; }
            if (role == VanguardRole.Gunship) { if (gunDrone != null) gunDrone.TickPiloted(trigger == DroneWeapon.Gun); return; }
            if (role != VanguardRole.Drone) return;

            float now = Time.timeSinceLevelLoad;
            if (trigger == DroneWeapon.Gun && GunUsable &&
                RemoraArcher.CanGun(true, 0f, 0f, gunAmmo, now - lastGunShot, gunShots))
                FireRemoraGun(now, null);
            if (trigger != DroneWeapon.Guided || now < nextPilotLock) return;
            nextPilotLock = now + 0.2f;
            // The pilot's own pick wins; a missing or stale one falls back to the nearest target on the nose.
            Unit locked = chosen;
            if (!Lockable(missile, locked, out GlobalPosition known)) locked = FindPilotLock(missile, droneGrid, out known);
            if (locked != null) TryDroneShot(locked, known - missile.GlobalPosition(), manual: true);
        }

        private static float PilotRange(Missile drone) => RemoraBoard.IsManta(drone) ? MantaRules.FireRange : RemoraArcher.FireRange;

        internal static bool InPilotCone(Missile drone, Unit target, GlobalPosition known) =>
            Vector3.Angle(drone.transform.forward, known - drone.GlobalPosition()) <=
            (RemoraBoard.IsManta(drone) ? MantaRules.FireCone : target is Missile ? RemoraArcher.DefenceCone : RemoraArcher.FireCone);

        // One rule for what a piloted drone may shoot, shared by the pilot's HUD and the host that fires.
        internal static bool Lockable(Missile drone, Unit candidate, out GlobalPosition known)
        {
            known = default;
            FactionHQ faction = drone.NetworkHQ;
            if (faction == null || !Hostile(candidate, faction)) return false;
            bool fits = RemoraBoard.IsManta(drone) ? IsGroundTarget(candidate) : candidate is Aircraft || candidate is Missile;
            float range = PilotRange(drone);
            return fits && faction.TryGetKnownPosition(candidate, out known) &&
                (known - drone.GlobalPosition()).sqrMagnitude <= range * range;
        }

        // Leaves every lockable target in the list, nearest the nose first.
        internal static void PilotTargets(Missile drone, List<Unit> candidates)
        {
            GlobalPosition position = drone.GlobalPosition();
            Vector3 forward = drone.transform.forward;
            BattlefieldGrid.GetUnitsInRangeNonAlloc(position, PilotRange(drone), candidates);
            lockAngles.Clear();
            int kept = 0;
            for (int i = 0; i < candidates.Count; i++)
            {
                Unit candidate = candidates[i];
                if (!Lockable(drone, candidate, out GlobalPosition known)) continue;
                float angle = Vector3.Angle(forward, known - position);
                int at = kept;
                while (at > 0 && lockAngles[at - 1] > angle) at--;
                lockAngles.Insert(at, angle);
                for (int j = kept; j > at; j--) candidates[j] = candidates[j - 1];
                candidates[at] = candidate;
                kept++;
            }
            candidates.RemoveRange(kept, candidates.Count - kept);
        }

        internal static Unit FindPilotLock(Missile drone, List<Unit> candidates, out GlobalPosition aim)
        {
            PilotTargets(drone, candidates);
            return PickPilotLock(drone, candidates, out aim);
        }

        internal static Unit PickPilotLock(Missile drone, List<Unit> candidates, out GlobalPosition aim)
        {
            foreach (Unit candidate in candidates)
                if (Lockable(drone, candidate, out aim) && InPilotCone(drone, candidate, aim))
                    return candidate;
            aim = default;
            return null;
        }
    }
}
