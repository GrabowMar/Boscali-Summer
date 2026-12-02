using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;

namespace BoscaliSummer.Features.Megaplane
{
    internal sealed class MegaplaneBatteryMount : MonoBehaviour
    {
        [SerializeField] private AeroPart part;
        [SerializeField] private Turret turret;
        private Weapon[] localWeapons;

        internal Turret Turret => turret;
        // Capture the donor's own barrels before its station is merged with other turrets.
        // Each refit can then restore a previously unloaded sibling battery.
        internal Weapon[] LocalWeapons(WeaponStation station) => localWeapons ??=
            station.Weapons.Where(w => w != null && w.transform.IsChildOf(transform)).ToArray();
        internal bool Available => turret != null && part != null && part.hitPoints > 0f && !part.IsDetached() && !turret.stowed;

        internal void Bind(AeroPart owner, Turret mount)
        {
            part = owner;
            turret = mount;
        }

        internal bool AimsAt(Unit target) => turret.manual || (target != null && turret.GetTarget() == target);

        private static readonly RaycastHit[] Hits = new RaycastHit[32];
        // Weak keys: turrets die with their Groza, nothing to clear on rollback. Empty array = not a Groza battery turret.
        private static readonly ConditionalWeakTable<Turret, Weapon[]> Barrels = new ConditionalWeakTable<Turret, Weapon[]>();

        // Every weapon on this battery turret (BOTE TurretPatches.turretWeaponLookup).
        internal static Weapon[] BarrelsOf(Turret turret) => Barrels.GetValue(turret, t =>
            t.GetComponentInParent<MegaplaneBatteryMount>() != null ? t.GetComponentsInChildren<Weapon>(true) : Array.Empty<Weapon>());

        internal static Weapon AimWeapon(Turret turret, Weapon[] barrels) =>
            turret.aimSafetyWeapon != null ? turret.aimSafetyWeapon : barrels.Length > 0 ? barrels[0] : null;

        // True when the barrel line runs into our own hull within 230 m.
        internal static bool HullMasked(Unit owner, Weapon aim)
        {
            if (!(aim is Gun gun) || gun.muzzles == null) return false;
            foreach (Transform muzzle in gun.muzzles)
            {
                if (muzzle == null) continue;
                int hitCount = Physics.RaycastNonAlloc(muzzle.position, muzzle.forward, Hits, 230f,
                    ~(int)PhysicsLayers.ExclusionZonesMask, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < hitCount; i++)
                {
                    MegaplaneHitbox hull = Hits[i].collider.GetComponent<MegaplaneHitbox>();
                    if (hull != null && hull.Owner != null && hull.Owner.parentUnit == owner) return true;
                }
            }
            return false;
        }
    }

    [HarmonyPatch]
    internal static class MegaplaneBatteryFirePatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(Gun), nameof(Gun.Fire));
        private static bool Prepare() => TargetMethod() != null;

        private static bool Prefix(Gun __instance, Unit firingUnit, Unit target, WeaponStation weaponStation)
        {
            if (!MegaplaneModule.Is(firingUnit)) return true;
            try
            {
                MegaplaneBatteryMount mount = __instance.GetComponentInParent<MegaplaneBatteryMount>();
                if (mount == null) return true;
                if (firingUnit.disabled || !mount.Available) return false;

                // Hull masking now sets Safety in MegaplaneBatterySafetyPatch, which the game's Gun.Fire already honours.
                return !(weaponStation.TurretCount() > 1 && (!mount.Turret.IsOnTarget() || firingUnit.LocalSim && !mount.AimsAt(target)));
            }
            catch (Exception e) { PatchGuard.Report("Megaplane.BatteryGunFire", e); return false; }
        }
    }

    // BOTE TurretPatches.AimTurret: after each aim tick, every barrel on the turret shares one safety state, closed
    // while off target (vanilla only gates aimSafetyWeapon) or while the barrel points into our own hull.
    [HarmonyPatch]
    internal static class MegaplaneBatterySafetyPatch
    {
        private static IEnumerable<MethodBase> TargetMethods() => new MethodBase[]
        {
            AccessTools.Method(typeof(Turret), "AimTurret", new[] { typeof(Vector3) }),
            AccessTools.Method(typeof(Turret), "AimTurret", new[] { typeof(WeaponStation) }),
        }.Where(m => m != null);
        private static bool Prepare() => TargetMethods().Any();

        private static void Postfix(Turret __instance)
        {
            if (__instance.firesWithoutAiming) return;
            Unit owner = __instance.GetAttachedUnit();
            if (!MegaplaneModule.Is(owner) || !owner.LocalSim) return;
            try
            {
                Weapon[] barrels = MegaplaneBatteryMount.BarrelsOf(__instance);
                if (barrels.Length == 0) return;
                bool safe = (__instance.aimSafetyWeapon != null && !__instance.onTarget) ||
                            MegaplaneBatteryMount.HullMasked(owner, MegaplaneBatteryMount.AimWeapon(__instance, barrels));
                foreach (Weapon w in barrels) if (w != null) w.Safety = safe;
            }
            catch (Exception e) { PatchGuard.Report("Megaplane.BatterySafety", e); }
        }
    }

    // BOTE GunPatches.SpawnBullet: merged stations hand every gun the station's first turret, so observed-bullet
    // fire correction lands on the wrong mount. Give each gun a BulletSim bound to its own turret.
    [HarmonyPatch]
    internal static class MegaplaneBatteryBulletPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(Gun), "SpawnBullet");
        private static bool Prepare() => TargetMethod() != null;

        private static void Prefix(Gun __instance)
        {
            if (!MegaplaneModule.Is(__instance.attachedUnit)) return;
            // Template-time AttachToUnit saw rb == null, so rounds left without the aircraft's speed while the aim solver
            // assumed they had it: every shot landed ~130 m/s x flight time behind the target.
            if (__instance.velocityInherit == null) __instance.velocityInherit = __instance.attachedUnit.rb;
            if (__instance.bulletSim != null) return;
            try
            {
                Turret own = __instance.GetComponentInParent<Turret>();
                if (own != null && MegaplaneBatteryMount.BarrelsOf(own).Length > 0)
                    __instance.bulletSim = BulletSim.Create(__instance.attachedUnit, __instance, own);
            }
            catch (Exception e) { PatchGuard.Report("Megaplane.BatteryBullet", e); }
        }
    }

    // BOTE WeaponStationPatches.RemoteFireSingle: Gun.SpawnBullet sends one remote-fire per slow gun, and every
    // remote-fire replays every gun on the station, so four Bastions shot 16 rounds on the host and remote clients.
    // Collapse them into one volley per fire interval (BOTE uses a fixed 0.15 s for its sequential guns).
    [HarmonyPatch]
    internal static class MegaplaneBatteryVolleyPatch
    {
        private sealed class Volley { public float Last = float.NegativeInfinity; }
        private static readonly ConditionalWeakTable<WeaponStation, Volley> Volleys = new ConditionalWeakTable<WeaponStation, Volley>();

        private static MethodBase TargetMethod() => AccessTools.Method(typeof(WeaponStation), nameof(WeaponStation.RemoteFireSingle));
        private static bool Prepare() => TargetMethod() != null;

        private static bool Prefix(WeaponStation __instance, Unit owner)
        {
            if (!MegaplaneModule.Is(owner) || __instance.Weapons == null || __instance.Weapons.Count < 2) return true;
            try
            {
                float window = Mathf.Max(.15f, __instance.WeaponInfo != null ? __instance.WeaponInfo.fireInterval * .9f : 0f);
                Volley volley = Volleys.GetOrCreateValue(__instance);
                float now = Time.realtimeSinceStartup;
                if (now - volley.Last < window) return false;
                volley.Last = now;
                return true;
            }
            catch (Exception e) { PatchGuard.Report("Megaplane.BatteryVolley", e); return true; }
        }
    }

    [HarmonyPatch]
    internal static class MegaplaneBatteryAimPatch
    {

        private static MethodBase TargetMethod() => AccessTools.Method(typeof(Turret), nameof(Turret.SetTarget));
        private static bool Prepare() => TargetMethod() != null;

        private static void Postfix(Turret __instance)
        {
            Unit owner = __instance.GetAttachedUnit();
            if (!MegaplaneModule.Is(owner) || owner.disabled) return;
            try
            {
                Weapon[] barrels = MegaplaneBatteryMount.BarrelsOf(__instance);
                if (barrels.Length == 0) return;
                Weapon aim = MegaplaneBatteryMount.AimWeapon(__instance, barrels);
                if (aim == null) return;
                // BOTE TurretPatches.SetTarget: every barrel gets the target, and the solver leads from the gun itself.
                Unit target = __instance.GetTarget();
                foreach (Weapon w in barrels) if (w != null) w.SetTarget(target);
                __instance.aimSolver.SetTarget(owner, target, aim.transform, aim.info);
            }
            catch (Exception e) { PatchGuard.Report("Megaplane.BatteryAim", e); }
        }
    }

    internal static class MegaplaneSiloBattery
    {

        internal static bool IsSilo(WeaponStation station) => station != null && station.Weapons.Count > 0 && station.Weapons[0] is MissileLauncher;

        internal static bool CanLaunch(Aircraft aircraft, Unit target, WeaponStation station, bool replay)
        {
            // The pilot's own trigger on the selected silo station fires without a lock and at any range; the turrets' automatic fire keeps both checks.
            bool manual = aircraft.Player != null && aircraft.weaponManager != null && aircraft.weaponManager.currentWeaponStation == station;
            if (aircraft.disabled || station.SafetyIsOn(aircraft) || (target == null ? !manual : target.disabled || target.NetworkHQ == aircraft.NetworkHQ)) return false;
            if (replay) return true;
            if (manual) return station.Ready();
            float distance = Vector3.Distance(target.transform.position, aircraft.transform.position);
            TargetRequirements range = station.WeaponInfo.targetRequirements;
            return distance >= range.minRange && distance <= range.maxRange && station.Ready();
        }

        internal static bool CanUse(Aircraft aircraft, Unit target, WeaponStation station, MissileLauncher launcher)
        {
            if (launcher.ammo <= 0 || Time.timeSinceLevelLoad - launcher.lastFired < launcher.fireInterval) return false;
            MegaplaneBatteryMount mount = launcher.GetComponentInParent<MegaplaneBatteryMount>();

            return mount != null && mount.Available && (!aircraft.LocalSim || mount.AimsAt(target) || aircraft.weaponManager.currentWeaponStation == station);
        }
    }

    [HarmonyPatch]

    [HarmonyAfter("com.marci.boscalisummer.module.support")]
    internal static class MegaplaneSiloSelectPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(WeaponStation), nameof(WeaponStation.LaunchMount));
        private static bool Prepare() => TargetMethod() != null;

        private static bool Prefix(WeaponStation __instance, Unit owner, Unit target, GlobalPosition aimpoint, bool __runOriginal)
        {
            if (!(owner is Aircraft aircraft) || !MegaplaneModule.Is(aircraft) || !MegaplaneSiloBattery.IsSilo(__instance)) return true;
            if (!__runOriginal) return false;
            try
            {
                bool replay = !aircraft.IsServer && !aircraft.LocalSim;
                if (!MegaplaneSiloBattery.CanLaunch(aircraft, target, __instance, replay)) return false;
                int count = __instance.Weapons.Count;
                int next = Mathf.Max(__instance.weaponIndex, 0) % count;
                for (int step = 0; step < count; step++)
                {
                    int index = (next + step) % count;
                    if (!(__instance.Weapons[index] is MissileLauncher launcher) || launcher == null ||
                        !MegaplaneSiloBattery.CanUse(aircraft, target, __instance, launcher)) continue;
                    launcher.Fire(aircraft, target, aircraft.rb.velocity, __instance, aimpoint);
                    break;
                }
            }
            catch (Exception e) { PatchGuard.Report("Megaplane.SiloSelection", e); }
            return false;
        }
    }

    [HarmonyPatch]
    internal static class MegaplaneSiloFirePatch
    {

        private static MethodBase TargetMethod() => AccessTools.Method(typeof(MissileLauncher), nameof(MissileLauncher.Fire));
        private static bool Prepare() => TargetMethod() != null;

        private static bool Prefix(MissileLauncher __instance, Unit owner, Unit target, WeaponStation weaponStation, GlobalPosition aimpoint,
            out (int LauncherAmmo, int StationAmmo)? __state)
        {
            __state = null;
            if (!(owner is Aircraft aircraft) || !MegaplaneModule.Is(aircraft) || !MegaplaneSiloBattery.IsSilo(weaponStation)) return true;
            try
            {
                bool replay = !aircraft.IsServer && !aircraft.LocalSim;
                if (!MegaplaneSiloBattery.CanLaunch(aircraft, target, weaponStation, replay) ||
                    !MegaplaneSiloBattery.CanUse(aircraft, target, weaponStation, __instance)) return false;
                if (!aircraft.IsServer && aircraft.LocalSim)
                {
                    if (!aircraft.HasAuthority) return false;
                    aircraft.CmdLaunchMissile(weaponStation.Number, target, aimpoint);
                    weaponStation.LastFiredTime = Time.timeSinceLevelLoad;
                    return false;
                }
                __state = (__instance.ammo, weaponStation.Ammo);
                return true;
            }
            catch (Exception e) { PatchGuard.Report("Megaplane.SiloFire", e); return false; }
        }

        private static void Postfix(MissileLauncher __instance, Unit owner, Unit target, Vector3 inheritedVelocity,
            WeaponStation weaponStation, GlobalPosition aimpoint, (int LauncherAmmo, int StationAmmo)? __state)
        {
            if (!__state.HasValue || __instance.ammo >= __state.Value.LauncherAmmo || !(owner is Aircraft aircraft)) return;
            try
            {
                weaponStation.weaponIndex = (weaponStation.Weapons.IndexOf(__instance) + 1) % weaponStation.Weapons.Count;
                if (!aircraft.IsServer)
                {
                    weaponStation.Ammo = __state.Value.StationAmmo;
                    weaponStation.Updated();
                    return;
                }
                if (!aircraft.LocalSim)
                {
                    Transform cell = __instance.launchTransform;
                    Vector3 velocity = inheritedVelocity + cell.TransformDirection(__instance.ejectionVelocity);
                    NetworkSceneSingleton<Spawner>.i.SpawnMissile(__instance.missile, cell.position, cell.rotation, velocity, target, aircraft);
                }
                aircraft.RpcLaunchMissile(weaponStation.Number, target, aimpoint);
            }
            catch (Exception e) { PatchGuard.Report("Megaplane.SiloReplication", e); }
        }
    }
}
