using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using TMPro;
using UnityEngine;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Patches;

[HarmonyPatch(typeof(AeroPart), "AeroPart_OnInitialize")]
    internal static class MegaplaneAeroInitializePatch
    {
        private static void Prefix(AeroPart __instance, ref Vector3 ___collisionExtents, ref Vector3 ___centerOfLift)
        {
            if (!MegaplaneTemplate.Is(__instance.parentUnit)) return;
            var bounds = new Bounds(__instance.transform.position, Vector3.one * .02f);
            foreach (MegaplaneHitbox h in __instance.parentUnit.GetComponentsInChildren<MegaplaneHitbox>(true))
                if (h.Owner == __instance) bounds.Encapsulate(h.GetComponent<Collider>().bounds);
            ___collisionExtents = Vector3.Max(bounds.extents, Vector3.one * .01f);
            ___centerOfLift = Vector3.zero;
        }
    }

    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetComplexPhysics))]
    internal static class MegaplanePhysicsLodPatch
    {
        private static bool Prefix(Aircraft __instance)
        {
            if (!MegaplaneTemplate.Is(__instance)) return !MegaplaneCapture.FlyingCapture(__instance);
            __instance.simplePhysics = true;
            Rigidbody rb = __instance.GetComponent<Rigidbody>();
            rb.mass = __instance.definition.mass;
            rb.ResetCenterOfMass();
            rb.ResetInertiaTensor();
            return false;
        }
    }

    // Game 0.35 UnitPart.TakeDamage auto-breaks simplePhysics AeroParts with a double-subtracted threshold check
    // and parent-relative position, bypassing MegaplaneDamage.AfterHit / DisableUnit / LoseMounts.
    [HarmonyPatch]
    internal static class MegaplaneSimplePhysicsBreakGuardPatch
    {
        private static MethodBase TargetMethod() => GameRefs.NativeCore.AeroPartHasSimplePhysics;
        private static bool Prepare() => TargetMethod() != null;

        private static bool Prefix(AeroPart __instance, ref bool __result)
        {
            try
            {
                if (__instance == null || !MegaplaneTemplate.Is(__instance.parentUnit)) return true;
                __result = false;
                return false;
            }
            catch (Exception e)
            {
                PatchGuard.Report("Megaplane.SimplePhysicsBreakGuard", e);
                return true;
            }
        }
    }

    // Game 0.35 AeroPart.UnitPart_OnParentDetach recursively calls Break() on every simplePhysics child,
    // shattering a severed wing into dozens of rigidbodies instead of keeping the subtree intact like Mercator.
    [HarmonyPatch]
    internal static class MegaplaneParentDetachPatch
    {
        private static MethodBase TargetMethod() => GameRefs.NativeCore.AeroPartOnParentDetach;
        private static bool Prepare() => TargetMethod() != null;

        private static void Prefix(AeroPart __instance, ref bool ___simplePhysics, out bool __state)
        {
            __state = false;
            try
            {
                if (!___simplePhysics || __instance == null || !MegaplaneTemplate.Is(__instance.parentUnit)) return;
                ___simplePhysics = false;
                __state = true;
            }
            catch (Exception e) { PatchGuard.Report("Megaplane.ParentDetach", e); }
        }

        private static void Finalizer(ref bool ___simplePhysics, bool __state)
        {
            if (__state) ___simplePhysics = true;
        }
    }

    // Game 0.35 AeroPart.TakeShockwave auto-breaks simplePhysics parts when impulse exceeds attachInfo.Strength * 2;
    // Groza island parts have zero joint strength and ApplyDamage zeroes simplePhysics strength on the first graze.
    // Suppressing only the simplePhysics auto-break keeps physical shockwave impulse while letting damage govern breakup.
    [HarmonyPatch]
    internal static class MegaplaneShockwaveBreakGuardPatch
    {
        private static MethodBase TargetMethod() => GameRefs.NativeCore.AeroPartTakeShockwave;
        private static bool Prepare() => TargetMethod() != null;

        private static void Prefix(AeroPart __instance, ref bool ___simplePhysics, out bool __state)
        {
            __state = false;
            try
            {
                if (!___simplePhysics || __instance == null || !MegaplaneTemplate.Is(__instance.parentUnit)) return;
                ___simplePhysics = false;
                __state = true;
            }
            catch (Exception e) { PatchGuard.Report("Megaplane.ShockwaveBreakGuard", e); }
        }

        private static void Finalizer(ref bool ___simplePhysics, bool __state)
        {
            if (__state) ___simplePhysics = true;
        }
    }

    // DamageEffects.BlastFrag traces rays toward collider.transform.position; Groza wing/hull meshes have corner pivots
    // up to 47 m from their centre, so close missile blasts missed the struck panel. Aim at the struck surface and pass
    // blast context so MegaplaneHitbox normalizes area damage to the owning AeroPart once per explosion.
    [HarmonyPatch]
    internal static class MegaplaneFragTracePatch
    {
        private static MethodBase TargetMethod() => GameRefs.NativeCore.DamageEffectsFragTrace;
        private static bool Prepare() => TargetMethod() != null;

        private static bool Prefix(
            Vector3 __0,
            ref Vector3 __1,
            float __3,
            Collider __4,
            PersistentID __5,
            out (bool Pushed, MegaplaneHitbox.FragContext Previous) __state)
        {
            __state = default;
            try
            {
                if (__4 == null || !__4.TryGetComponent(out MegaplaneHitbox hitbox) || hitbox.Owner == null) return true;
                Vector3 center = __4 is MeshCollider mc && mc.sharedMesh != null
                    ? __4.transform.TransformPoint(mc.sharedMesh.bounds.center)
                    : __4.bounds.center;
                bool nonConvexMesh = __4 is MeshCollider meshCol && !meshCol.convex;
                Vector3 closest = nonConvexMesh ? center : __4.ClosestPoint(__0);
                if (!nonConvexMesh && (__0 - closest).sqrMagnitude < 1e-4f)
                {
                    // Blast originated inside this large convex Groza collider (e.g., delayed-fuse AP bomb/ASM):
                    // PhysX Linecast starting inside ignores backfaces, so deliver the zero-range hit directly.
                    ArmorProperties armor = hitbox.GetArmorProperties();
                    if (armor != null)
                    {
                        const float overpressure = 25000f;
                        if (__3 >= 0.5f) hitbox.TakeShockwave(__0, overpressure, __3);
                        float armorScale = armor.blastArmor > 0f
                            ? Mathf.Clamp01((__3 * 500f - armor.blastArmor) / (armor.blastArmor * 2f))
                            : 1f;
                        float blastDamage = overpressure * armorScale - armor.blastArmor;
                        if (blastDamage > 0f && NetworkManagerNuclearOption.i != null && NetworkManagerNuclearOption.i.Server.Active)
                        {
                            MegaplaneHitbox.FragContext prev = MegaplaneHitbox.PushFragContext(__0, __3, 0f);
                            try { hitbox.TakeDamage(0f, blastDamage, 1f, 0f, 0f, __5); }
                            finally { MegaplaneHitbox.PopFragContext(prev); }
                        }
                    }
                    return false;
                }
                Vector3 aim = Vector3.Lerp(closest, center, 0.25f);
                Vector3 toAim = aim - __0;
                if (toAim.sqrMagnitude > 1e-4f)
                    __1 = toAim.normalized * __1.magnitude;
                float dist = Vector3.Distance(__0, closest);
                __state = (true, MegaplaneHitbox.PushFragContext(__0, __3, dist));
                return true;
            }
            catch (Exception e)
            {
                PatchGuard.Report("Megaplane.FragTrace", e);
                return true;
            }
        }

        private static void Finalizer((bool Pushed, MegaplaneHitbox.FragContext Previous) __state)
        {
            if (__state.Pushed) MegaplaneHitbox.PopFragContext(__state.Previous);
        }
    }

    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.FilterInputs))]
    internal static class MegaplaneFilterPatch
    {
        private static bool Prefix(Aircraft __instance) => !MegaplaneTemplate.Is(__instance);
    }

// UnitPart.ModifyMass (guns, fuel, stores) writes the part's own mass into the shared body: right for native parts
    // with their own rigidbody, but it turns the 6500 t Groza into a ~26 t one until the next physics step, and a
    // falling wing into the weight of its leaking tank.
    [HarmonyPatch(typeof(UnitPart), nameof(UnitPart.ModifyMass))]
    internal static class MegaplaneMassPatch
    {
        private static void Postfix(UnitPart __instance)
        {
            Unit unit = __instance.parentUnit;
            Rigidbody body = __instance.rb;
            if (unit == null || body == null || !MegaplaneTemplate.Is(unit)) return;
            if (body == unit.rb) { if (unit.TryGetComponent(out MegaplaneDamage damage)) body.mass = damage.AirframeMass; }
            else if (body.TryGetComponent(out MegaplaneDebris piece) && piece.Mass > 0f) body.mass = piece.Mass;
        }
    }

    [HarmonyPatch(typeof(Unit), nameof(Unit.RegisterHit))]
    internal static class MegaplaneSelfHitPatch
    {
        // The host scores battery rounds itself (MegaplaneBatteryBulletPatch); a client only draws its hit marker.
        private static bool Prefix(Unit __instance, Unit hitUnit, WeaponInfo weaponInfo) => !MegaplaneTemplate.Is(__instance) ||
            hitUnit != __instance && (__instance.IsServer || !MegaplaneGuns.IsBattery(weaponInfo));
    }

[HarmonyPatch(typeof(WeaponManager), "OrganizeWeaponStations")]
    internal static class MegaplaneTurretPatch
    {
        private static void Prefix(WeaponManager __instance)
        {
            if (!MegaplaneTemplate.Is(__instance.aircraft)) return;
            if (__instance.aircraft.TryGetComponent(out MegaplaneOutfit outfit)) outfit.ClearEmptyRows(__instance.hardpointSets);
            MegaplaneGuns.Register(__instance.aircraft);
        }
    }

    [HarmonyPatch(typeof(WeaponManager), nameof(WeaponManager.InitializeWeaponManager))]
    internal static class MegaplaneLoadoutPatch
    {
        private static void Prefix(WeaponManager __instance)
        {
            Aircraft aircraft = __instance.aircraft;
            if (!MegaplaneTemplate.Is(aircraft)) return;
            MegaplaneStores.CompletePreset(aircraft.definition, __instance);
            Loadout fit = MegaplaneStores.UpgradeLoadout(aircraft.loadout, __instance.hardpointSets.Length);
            if (fit != aircraft.loadout) aircraft.Networkloadout = fit;
        }
    }

    [HarmonyPatch(typeof(WeaponManager), nameof(WeaponManager.SelectAIAircraftWeapons))]
    internal static class MegaplaneAiLoadoutPatch
    {
        private static void Postfix(WeaponManager __instance, Airbase parentAirbase, ref Loadout __result)
        {
            if (!MegaplaneTemplate.Is(__instance.aircraft)) return;
            try
            {
                Loadout preset = MegaplaneStores.AiPreset(__instance, parentAirbase);
                if (preset != null) __result = preset;
            }
            catch (Exception error) { PatchGuard.Report("Megaplane.AiLoadout", error); }
        }
    }

    [HarmonyPatch(typeof(SavedLoadout), nameof(SavedLoadout.CreateLoadout), typeof(WeaponManager))]
    internal static class MegaplaneSavedLoadoutPatch
    {
        private static bool Prefix(SavedLoadout __instance, WeaponManager weaponManager, ref Loadout __result)
        {
            try
            {
                Aircraft aircraft = weaponManager.GetComponentInParent<Aircraft>(true);
                if (!MegaplaneTemplate.Is(aircraft)) return true;
                List<SavedMount> normalized = MegaplaneStores.UpgradeSaved(__instance.Selected, weaponManager.hardpointSets.Length);
                if (ReferenceEquals(normalized, __instance.Selected)) return true;
                __result = new SavedLoadout { Selected = normalized }.CreateLoadout(weaponManager);
                return false;
            }
            catch (Exception error)
            {
                PatchGuard.Report("Megaplane.SavedLoadout", error);
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(WeaponManager), "StationExistsForWeaponInfo")]
    internal static class MegaplaneCargoStationPatch
    {
        private static bool Prefix(WeaponManager __instance, WeaponInfo weaponInfo, bool cargo, ref WeaponStation existingStation, ref bool __result)
        {
            Aircraft aircraft = __instance.aircraft;
            // Game 0.35 puts every cargo hold in one station; only weapons share by info here.
            if (cargo || !MegaplaneTemplate.Is(aircraft)) return true;
            existingStation = null;
            if (weaponInfo != null)
            {
                List<WeaponStation> stations = aircraft.weaponStations;
                for (int i = 0; i < stations.Count; i++)
                    if (stations[i].WeaponInfo == weaponInfo) { existingStation = stations[i]; break; }
            }
            __result = existingStation != null;
            return false;
        }
    }

[HarmonyPatch]
    internal static class MegaplaneBatteryFirePatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            if (GameRefs.AircraftRefs.GunFire != null) yield return GameRefs.AircraftRefs.GunFire;
            if (GameRefs.AircraftRefs.LaserFire != null) yield return GameRefs.AircraftRefs.LaserFire;
        }
        private static bool Prepare()
        {
            foreach (MethodBase _ in TargetMethods()) return true;
            return false;
        }

        // Positional: the two Fire methods name their parameters differently.
        private static bool Prefix(Weapon __instance, Unit __0, Unit __1, WeaponStation __3)
        {
            Unit firingUnit = __0, target = __1;
            if (!MegaplaneTemplate.Is(firingUnit)) return true;
            try
            {
                MegaplaneBatteryMount mount = __instance.GetComponentInParent<MegaplaneBatteryMount>();
                if (mount == null) return true;
                if (firingUnit.disabled || !mount.Available) return false;

                // During an auto-turret tick, restrict fire strictly to the turret requesting the shot and enforce Groza ROE.
                if (MegaplaneAutoAim.AutoFiringTurret != null)
                {
                    if (MegaplaneAutoAim.AutoFiringTurret != mount.Turret) return false;
                    if (firingUnit.TryGetComponent(out MegaplaneFireControl fc) && !fc.AllowsAutoEngagement(mount.Turret, target))
                        return false;
                }

                // Hull masking sets Safety in MegaplaneBatterySafetyPatch. The game's Gun.Fire honours it, its Laser.Fire does not.
                if (__instance is Laser)
                    return !(firingUnit.LocalSim && __instance.Safety) && firingUnit.TryGetComponent(out MegaplaneBellyGun belly) && !belly.Drained;
                return !(__3.TurretCount() > 1 && (!mount.Turret.IsOnTarget() || firingUnit.LocalSim && !mount.AimsAt(target)));
            }
            catch (Exception e) { PatchGuard.Report("Megaplane.BatteryGunFire", e); return false; }
        }
    }

    // BOTE TurretPatches.AimTurret + CourierFireInterlock: after each aim tick, every barrel on the turret shares
    // one safety state, closed while off target or while the barrel points into our own hull, terrain, or friendlies.
    [HarmonyPatch]
    internal static class MegaplaneBatterySafetyPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            if (GameRefs.AircraftRefs.TurretAimTurretPos != null) yield return GameRefs.AircraftRefs.TurretAimTurretPos;
            if (GameRefs.AircraftRefs.TurretAimTurretStation != null) yield return GameRefs.AircraftRefs.TurretAimTurretStation;
        }
        private static bool Prepare()
        {
            foreach (MethodBase _ in TargetMethods()) return true;
            return false;
        }

        private static void Postfix(Turret __instance)
        {
            if (__instance.firesWithoutAiming) return;
            Unit owner = __instance.GetAttachedUnit();
            if (!MegaplaneTemplate.Is(owner) || !owner.LocalSim) return;
            try
            {
                Weapon[] barrels = MegaplaneBatteryMount.BarrelsOf(__instance);
                if (barrels.Length == 0) return;
                float obstacleCheck = __instance.target != null && __instance.targetRange > 0f
                    ? Mathf.Max(0f, __instance.targetRange - (__instance.target.maxRadius + 50f))
                    : 0f;
                bool safe = (__instance.aimSafetyWeapon != null && !__instance.onTarget) ||
                            MegaplaneBatteryMount.HullMasked(owner, MegaplaneBatteryMount.AimWeapon(__instance, barrels), obstacleCheck);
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
        private static MethodBase TargetMethod() => GameRefs.AircraftRefs.GunSpawnBullet;
        private static bool Prepare() => TargetMethod() != null;

        private static void Prefix(Gun __instance)
        {
            if (!MegaplaneTemplate.Is(__instance.attachedUnit)) return;
            // Template-time AttachToUnit saw rb == null, so rounds left without the aircraft's speed while the aim solver
            // assumed they had it: every shot landed ~130 m/s x flight time behind the target.
            if (__instance.velocityInherit == null) __instance.velocityInherit = __instance.attachedUnit.rb;
            if (__instance.bulletSim != null) return;
            try
            {
                Turret own = __instance.GetComponentInParent<Turret>();
                if (own == null || MegaplaneBatteryMount.BarrelsOf(own).Length == 0) return;
                Unit owner = __instance.attachedUnit;
                __instance.bulletSim = BulletSim.Create(owner, __instance, own);
                // The host scores every round: it refuses client claims past 3 km, and eleven Coils hitting at once
                // run through the claim rate limit in seconds.
                __instance.bulletSim.visualOnly = !owner.IsServer && !owner.LocalSim;
            }
            catch (Exception e) { PatchGuard.Report("Megaplane.BatteryBullet", e); }
        }
    }

    // A slow gun sends one remote shot per round, and the game replays each one on every gun of the station: four
    // Bastions shot 16 rounds on the host and the other clients. One message is one round, from the first gun that is
    // laid and past its own reload.
    [HarmonyPatch]
    internal static class MegaplaneBatteryVolleyPatch
    {
        private static MethodBase TargetMethod() => GameRefs.AircraftRefs.WeaponStationRemoteFireSingle;
        private static bool Prepare() => TargetMethod() != null;

        private static bool Prefix(WeaponStation __instance, Unit owner)
        {
            if (!MegaplaneTemplate.Is(owner) || __instance.Weapons == null || __instance.Weapons.Count < 2 ||
                !MegaplaneGuns.IsBattery(__instance.WeaponInfo)) return true;
            try
            {
                float now = Time.timeSinceLevelLoad;
                for (int i = 0; i < __instance.Weapons.Count; i++)
                {
                    if (!(__instance.Weapons[i] is Gun gun) || now - gun.lastFired < gun.fireInterval * .9f) continue;
                    MegaplaneBatteryMount mount = gun.GetComponentInParent<MegaplaneBatteryMount>();
                    if (mount == null || !mount.Available || !mount.Turret.IsOnTarget()) continue;
                    gun.RemoteSingleFire(owner, null, owner.rb.linearVelocity, __instance, default);
                    gun.lastFired = now;
                    break;
                }
            }
            catch (Exception e) { PatchGuard.Report("Megaplane.BatteryVolley", e); }
            return false;
        }
    }

    // Free aim: the barrels converge on the point the pilot looks at (MegaplaneFireControl.LayOnView).
    [HarmonyPatch]
    internal static class MegaplaneFreeAimPatch
    {
        private static MethodBase TargetMethod() => GameRefs.AircraftRefs.TurretAimTurretPos;
        private static bool Prepare() => TargetMethod() != null;

        private static void Prefix(Turret __instance, ref Vector3 __0)
        {
            if (!MegaplaneTemplate.Is(__instance.GetAttachedUnit())) return;
            try
            {
                if (__0 != Vector3.zero && __instance.GetWeapon() is Weapon weapon && MegaplaneGuns.IsBattery(weapon.info) &&
                    __instance.GetAttachedUnit().TryGetComponent(out MegaplaneFireControl control))
                    __0 = control.LayOnView(__instance, weapon.info, __0);
            }
            catch (Exception e) { PatchGuard.Report("Megaplane.FreeAim", e); }
        }
    }

    // The turret crosshair marks where the round lands; the game marks a point 10 km along the barrel.
    [HarmonyPatch(typeof(Turret), nameof(Turret.GetDirection))]
    internal static class MegaplaneCrosshairPatch
    {
        private static void Postfix(Turret __instance, ref Vector3 __result)
        {
            Unit owner = __instance.GetAttachedUnit();
            if (!MegaplaneTemplate.Is(owner) || __instance.targetRange <= 1f || !(__instance.GetWeapon() is Weapon weapon) || !MegaplaneGuns.IsBattery(weapon.info)) return;
            Transform barrel = __instance.elevationTransform;
            WeaponInfo info = weapon.info;
            __result = barrel.position + GunLay.Reach(barrel.forward, __instance.targetRange, owner.rb.linearVelocity, info.muzzleVelocity, info.dragCoef, info.gravMult);
        }
    }

    // The game finds its lead by stepping a round's flight in ever longer jumps every two seconds, then steers by where the
    // last shot fell. That is metres off at 4 km, and a rail round has to hit its target itself.
    [HarmonyPatch(typeof(AimSolver), nameof(AimSolver.GetAimVector))]
    internal static class MegaplaneGunLayPatch
    {
        private static bool Prefix(AimSolver __instance, ref float __0, ref Vector3 __result)
        {
            WeaponInfo info = __instance.weaponInfo;
            Unit target = __instance.currentTarget, owner = __instance.attachedUnit;
            if (!MegaplaneGuns.IsBattery(info) || target == null || owner == null) return true;
            // Like every gun of the game: at where the side last saw it, and not at all when it lost it.
            if (target.disabled || owner.NetworkHQ == null || !owner.NetworkHQ.TryGetKnownPosition(target, out GlobalPosition known))
            {
                __0 = 0f;
                __result = Vector3.zero;
                return false;
            }
            Vector3 way = known - __instance.firingTransform.GlobalPosition();
            Vector3 pace = target.speed < 1f ? Vector3.zero : target.rb.linearVelocity;
            if (__instance.lastSim < 0f) // a new target: the last one's speed is no sign of a turn
            {
                __instance.lastSim = 0f;
                __instance.targetVelPrev = pace;
                __instance.targetAccelSmoothingVel = Vector3.zero;
            }
            Vector3 turn = (pace - __instance.targetVelPrev) / Time.fixedDeltaTime;
            __instance.targetVelPrev = pace;
            __instance.targetAccelSmoothed = Vector3.SmoothDamp(__instance.targetAccelSmoothed, turn, ref __instance.targetAccelSmoothingVel, .5f);
            __0 = way.magnitude;
            __result = GunLay.Aim(way, pace, __instance.targetAccelSmoothed, owner.rb.linearVelocity, info.muzzleVelocity, info.dragCoef, info.gravMult);
            return false;
        }
    }

    [HarmonyPatch]
    internal static class MegaplaneBatteryAimPatch
    {
        private static MethodBase TargetMethod() => GameRefs.AircraftRefs.TurretSetTarget;
        private static bool Prepare() => TargetMethod() != null;

        private static void Prefix(AimSolver ___aimSolver, out Unit __state)
        {
            __state = ___aimSolver != null ? ___aimSolver.currentTarget : null;
        }

        private static void Postfix(Turret __instance, AimSolver ___aimSolver, bool ___manual, ref float ___timeOnTarget, Unit __state)
        {
            Unit owner = __instance.GetAttachedUnit();
            if (!MegaplaneTemplate.Is(owner) || owner.disabled) return;
            try
            {
                Weapon[] barrels = MegaplaneBatteryMount.BarrelsOf(__instance);
                if (barrels.Length == 0) return;
                Weapon aim = MegaplaneBatteryMount.AimWeapon(__instance, barrels);
                if (aim == null) return;
                // BOTE TurretPatches.SetTarget + Courier TurretTargetPatch: every barrel gets the target,
                // the solver leads from the gun itself, and switching targets in auto mode resets timeOnTarget + Safety.
                Unit target = __instance.GetTarget();
                foreach (Weapon w in barrels) if (w != null) w.SetTarget(target);
                Transform from = aim is Gun gun && gun.muzzles != null && gun.muzzles.Length > 0 ? gun.muzzles[0] : aim.transform;
                if (___aimSolver != null) ___aimSolver.SetTarget(owner, target, from, aim.info);
                if (!___manual && target != __state && owner.LocalSim)
                {
                    ___timeOnTarget = 0f;
                    foreach (Weapon w in barrels) if (w != null) w.Safety = true;
                }
            }
            catch (Exception e) { PatchGuard.Report("Megaplane.BatteryAim", e); }
        }
    }

[HarmonyPatch]

    [HarmonyAfter("com.marci.boscalisummer.module.support")]
    internal static class MegaplaneSiloSelectPatch
    {
        private static MethodBase TargetMethod() => GameRefs.AircraftRefs.WeaponStationLaunchMount;
        private static bool Prepare() => TargetMethod() != null;

        private static bool Prefix(WeaponStation __instance, Unit owner, Unit target, GlobalPosition aimpoint, bool __runOriginal)
        {
            if (!(owner is Aircraft aircraft) || !MegaplaneTemplate.Is(aircraft) || !MegaplaneSiloBattery.IsSilo(__instance)) return true;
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
                    launcher.Fire(aircraft, target, aircraft.rb.linearVelocity, __instance, aimpoint);
                    if (MegaplaneAutoAim.AutoFiringTurret == null)
                        MegaplaneTargetCycle.OnStoreLaunched(aircraft, __instance);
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

        private static MethodBase TargetMethod() => GameRefs.AircraftRefs.MissileLauncherFire;
        private static bool Prepare() => TargetMethod() != null;

        private static bool Prefix(MissileLauncher __instance, Unit owner, Unit target, WeaponStation weaponStation, GlobalPosition aimpoint,
            out (int LauncherAmmo, int StationAmmo)? __state)
        {
            __state = null;
            if (!(owner is Aircraft aircraft) || !MegaplaneTemplate.Is(aircraft) || !MegaplaneSiloBattery.IsSilo(weaponStation)) return true;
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

// BOTE AircraftSelectionMenuPatches.SpawnPreview: the Groza does not fit on an airbase's selection pad, so it is
    // previewed on a temporary pad far from the base, and the camera is brought back for the next aircraft.
    [HarmonyPatch]
    internal static class MegaplanePreviewPatch
    {
        private static bool displaced;

        internal static void ClearDisplaced() => displaced = false;

        private static MethodBase TargetMethod() => GameRefs.AircraftRefs.AircraftSelectionMenuSpawnPreview;
        private static bool Prepare() => TargetMethod() != null;

        private static void Prefix(AircraftSelectionMenu __instance, out (Transform Pad, GameObject Temp) __state)
        {
            __state = default;
            try
            {
                Airbase airbase = __instance.airbase;
                if (airbase == null) return;
                int index = __instance.selectionIndex;
                AircraftDefinition selected = index >= 0 && index < __instance.aircraftSelection.Count ? __instance.aircraftSelection[index] : null;
                if (selected == null || selected.jsonKey != MegaplaneTemplate.Key)
                {
                    if (displaced && SceneSingleton<CameraStateManager>.i != null)
                        SceneSingleton<CameraStateManager>.i.FocusAirbase(airbase, false);
                    displaced = false;
                    return;
                }
                var temp = new GameObject("BS_GrozaPreviewPad") { layer = PhysicsLayers.Statics };
                GlobalPosition padPos = airbase.aircraftSelectionTransform.GlobalPosition();
                padPos.y = Mathf.Max(padPos.y, 0f) + 2500f;
                temp.transform.SetPositionAndRotation(padPos.ToLocalPosition(), airbase.aircraftSelectionTransform.rotation);
                BoxCollider pad = temp.AddComponent<BoxCollider>();
                pad.isTrigger = true;
                pad.size = new Vector3(400f, 1f, 400f);
                __state = (airbase.aircraftSelectionTransform, temp);
                airbase.aircraftSelectionTransform = temp.transform;
                displaced = true;
                if (SceneSingleton<CameraStateManager>.i != null)
                    SceneSingleton<CameraStateManager>.i.FocusAirbase(airbase, false);
            }
            catch (Exception e) { PatchGuard.Report("Megaplane.Preview", e); }
        }

        private static void Postfix(AircraftSelectionMenu __instance, (Transform Pad, GameObject Temp) __state)
        {
            if (__state.Temp == null) return;
            __instance.airbase.aircraftSelectionTransform = __state.Pad;
            // The temporary pad is a trigger over open sea: nothing holds the airframe up, so it sank into the water.
            // Pin it at its spawnOffset height instead (the preview is local-only and destroyed on the next pick).
            Aircraft preview = __instance.previewAircraft;
            if (preview != null)
                foreach (Rigidbody rb in preview.GetComponentsInChildren<Rigidbody>(true)) rb.isKinematic = true;
            UnityEngine.Object.Destroy(__state.Temp);
        }
    }

    [HarmonyPatch(typeof(AircraftSelectionMenu), "HideSelection")]
    internal static class MegaplaneHideSelectionPatch
    {
        private static void Postfix() => MegaplanePreviewPatch.ClearDisplaced();
    }

    // AircraftSelectionMenu.OnDestroy unconditionally resets mainCamera.nearClipPlane to 1 m at end-of-frame.
    // Because the Groza air-start spawns synchronously inside RequestSpawnAtAirbase before HideSelection destroys
    // the menu, OnDestroy runs after CameraCockpitState.EnterState (0.2 m) and slices the Layer-0 flight-deck roof.
    [HarmonyPatch(typeof(AircraftSelectionMenu), "OnDestroy")]
    internal static class MegaplaneSelectionDestroyPatch
    {
        private static void Postfix()
        {
            CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
            if (cam == null || cam.mainCamera == null) return;
            if (cam.currentState == cam.cockpitState || cam.currentState == cam.chaseState)
                cam.mainCamera.nearClipPlane = MegaplaneHangars.NearViewClip;
        }
    }

    [HarmonyPatch(typeof(Hangar), "SpawnAircraft")]
    internal static class MegaplaneHangarAirStartPatch
    {
        [HarmonyAfter("com.marci.boscalisummer.module.mission")]
        private static bool Prefix(Hangar __instance, NuclearOption.Networking.Player player, AircraftDefinition definition, Loadout loadout, float fuelLevel,
            LiveryKey livery, Transform ___spawnTransform, ref GameObject ___spawnedObject, bool __runOriginal)
        {
            if (!__runOriginal || definition == null || definition.jsonKey != MegaplaneTemplate.Key) return true;
            MegaplanePreviewPatch.ClearDisplaced();
            Transform at = ___spawnTransform != null ? ___spawnTransform : __instance.transform;
            Vector3 forward = Vector3.ProjectOnPlane(at.forward, Vector3.up);
            Quaternion rotation = Quaternion.LookRotation(forward.sqrMagnitude > 1e-4f ? forward.normalized : Vector3.forward, Vector3.up);

            GlobalPosition spawnGlobal = at.GlobalPosition();
            spawnGlobal.y = Mathf.Max(spawnGlobal.y, 0f) + MegaplaneHangars.AirStartHeight;
            if (player != null && player.IsLocalPlayer && FloatingOrigin.Instance != null)
                FloatingOrigin.Instance.OriginShift(spawnGlobal.ToLocalPosition());
            float speed = (MegaplaneFlight.MinSpeed + MegaplaneFlight.MaxSpeed) * .5f;
            Aircraft aircraft = NetworkSceneSingleton<Spawner>.i.SpawnAircraft(player, definition.unitPrefab, loadout, fuelLevel, livery,
                spawnGlobal, rotation, rotation * Vector3.forward * speed, null, __instance.attachedUnit.NetworkHQ, null, 1f, .5f);
            if (aircraft == null) return false;
            if (loadout == null) aircraft.Networkloadout = aircraft.weaponManager.SelectAIAircraftWeapons(__instance.parentAirbase);
            ___spawnedObject = aircraft.gameObject;
            return false;
        }
    }

[HarmonyPatch(typeof(StatusDisplay), nameof(StatusDisplay.Initialize))]
    internal static class MegaplaneStatusInitializePatch
    {
        private static void Postfix(StatusDisplay __instance, Aircraft aircraft)
        {
            if (!MegaplaneTemplate.Is(aircraft)) return;
            bool damaged = false;
            foreach (PartStatusDisplay tile in __instance.statusDisplays)
            {
                UnitPart part = aircraft.partLookup.Find(p => p != null && p.name == tile.partImage.name);
                if (part == null || !part.IsDetached() && part.hitPoints >= 100f) continue;
                if (part.IsDetached())
                {
                    tile.DamageUnsubscribe();
                    tile.displayCondition = 0f;
                    tile.partImage.color = new Color(.7f, 0f, .25f, 1f);
                }
                else
                {
                    tile.displayCondition = Mathf.InverseLerp(tile.redStatusThreshold, 100f, part.hitPoints);
                    tile.partImage.color = new Color(1f, Mathf.Min(1f, tile.displayCondition * 2f), 0f, 1f - tile.displayCondition);
                }
                damaged = true;
            }
            if (damaged) __instance.DisplayDamage();
        }
    }

    // Selectable Cargo / Carrier / Destroyer Groza preset strip inside the native LoadoutSelector.
    [HarmonyPatch]
    internal static class MegaplanePresetMenuPatch
    {
        private static MethodBase TargetMethod() => GameRefs.AircraftRefs.LoadoutSelectorAssignAircraft;
        private static bool Prepare() => TargetMethod() != null;

        private static void Postfix(LoadoutSelector __instance, Aircraft ___aircraft, Transform ___backgroundTransform,
            List<WeaponSelector> ___weaponSelectors)
        {
            try
            {
                MegaplanePresets.AttachToLoadoutSelector(__instance, ___aircraft, ___backgroundTransform,
                    ___weaponSelectors);
            }
            catch (Exception e) { PatchGuard.Report("Megaplane.PresetMenu", e); }
        }
    }

    [HarmonyPatch]
    internal static class MegaplanePresetDropdownPatch
    {
        private static MethodBase TargetMethod() => GameRefs.AircraftRefs.WeaponSelectorDropdownChanged;
        private static bool Prepare() => TargetMethod() != null;

        private static void Postfix(WeaponSelector __instance, Aircraft ___aircraft)
        {
            try
            {
                MegaplanePresets.OnWeaponDropdownChanged(__instance, ___aircraft);
            }
            catch (Exception e) { PatchGuard.Report("Megaplane.PresetDropdown", e); }
        }
    }

    // CourierFireInterlock: last-line firing cut-out before Gun.FixedUpdate queues bullets while a barrel points into the Groza hull.
    [HarmonyPatch]
    internal static class MegaplaneGunInterlockPatch
    {
        private static MethodBase TargetMethod() => GameRefs.AircraftRefs.GunFixedUpdate;
        private static bool Prepare() => TargetMethod() != null;

        private static void Prefix(Gun __instance, ref int ___ticksSinceTriggerPull, ref float ___queuedBullets)
        {
            if (___ticksSinceTriggerPull > 2 && ___queuedBullets <= 0f) return;
            Unit owner = __instance.attachedUnit;
            if (!MegaplaneTemplate.Is(owner) || !owner.LocalSim) return;
            try
            {
                if (MegaplaneBatteryMount.HullMasked(owner, __instance))
                {
                    ___ticksSinceTriggerPull = int.MaxValue / 2;
                    ___queuedBullets = 0f;
                }
            }
            catch (Exception e) { PatchGuard.Report("Megaplane.GunInterlock", e); }
        }
    }

    // Missile warnings and the pilot's selected targets join every automatic search. ChooseTarget is where the Coils'
    // datalink search and the Bastions' fire-support search meet; a second pass after it dropped the target the first had picked.
    [HarmonyPatch]
    internal static class MegaplaneTurretSearchPatch
    {
        private static MethodBase TargetMethod() => GameRefs.AircraftRefs.TurretChooseTarget;
        private static bool Prepare() => TargetMethod() != null;

        internal static bool Searching { get; private set; }

        private static void Prefix(Turret __instance, bool __0, List<Unit> ___potentialTargets)
        {
            Searching = MegaplaneTemplate.Is(__instance.GetAttachedUnit());
            if (!__0 || !Searching) return;
            try { MegaplaneAutoAim.InjectPriorityTargets(__instance, ___potentialTargets); }
            catch (Exception e) { PatchGuard.Report("Megaplane.TurretSearch", e); }
        }

        private static void Finalizer() => Searching = false;
    }

    // A turret's pick is broadcast at once on a listen host and replaced the joined pilot's selected targets, which the
    // bay and fire control read.
    [HarmonyPatch(typeof(WeaponManager), nameof(WeaponManager.SetTargetList))]
    internal static class MegaplaneKeepSelectionPatch
    {
        private static bool Prefix() => !MegaplaneTurretSearchPatch.Searching;
    }

    // Coordinated multi-turret target spreading and priority ranking across Groza auto-aiming turrets.
    [HarmonyPatch]
    internal static class MegaplaneTurretPriorityPatch
    {
        private static MethodBase TargetMethod() => GameRefs.AircraftRefs.TurretAssessTargetPriority;
        private static bool Prepare() => TargetMethod() != null;

        private static bool Prefix(Turret __instance, Unit __0, ref float __1, Unit ___target, bool ___manual, out float __state)
        {
            __state = 0f;
            if (___manual || !MegaplaneTemplate.Is(__instance.GetAttachedUnit())) return true;
            try
            {
                if (!MegaplaneAutoAim.EvaluatePriority(__instance, __0, ___target, out bool outranksCurrent))
                    return false;
                if (outranksCurrent)
                {
                    __state = __1;
                    __1 = 0f;
                }
            }
            catch (Exception e) { PatchGuard.Report("Megaplane.TurretPriority", e); }
            return true;
        }

        private static void Postfix(ref float __1, float __state)
        {
            if (__state > 0f && __1 == 0f) __1 = __state;
        }
    }

    // Track which Groza turret is requesting automatic fire so grouped stations only fire that turret and obey ROE.
    [HarmonyPatch]
    internal static class MegaplaneTurretScopePatch
    {
        private static MethodBase TargetMethod() => GameRefs.AircraftRefs.TurretFixedUpdate;
        private static bool Prepare() => TargetMethod() != null;

        private static void Prefix(Turret __instance, bool ___manual, out (Turret Turret, WeaponStation Station, float Fired) __state)
        {
            __state = (MegaplaneAutoAim.AutoFiringTurret, null, 0f);
            MegaplaneAutoAim.AutoFiringTurret = null;
            if (___manual || !MegaplaneTemplate.Is(__instance.GetAttachedUnit())) return;
            MegaplaneAutoAim.AutoFiringTurret = __instance;
            // The guns of a merged station share its clock, so one shot held the others back. Each turret reads its own gun's.
            WeaponStation station = __instance.GetWeaponStation();
            if (station == null || station.TurretCount() < 2 || !(__instance.GetWeapon() is Gun gun)) return;
            __state = (__state.Turret, station, station.LastFiredTime);
            station.LastFiredTime = gun.lastFired;
        }

        private static void Finalizer((Turret Turret, WeaponStation Station, float Fired) __state)
        {
            MegaplaneAutoAim.AutoFiringTurret = __state.Turret;
            if (__state.Station != null) __state.Station.LastFiredTime = __state.Fired;
        }
    }

    // BOTE AircraftPatches.SetTurretVector: deduplicate per-turret manual aim RPCs on multi-turret Groza stations.
    [HarmonyPatch]
    internal static class MegaplaneTurretRpcPatch
    {
        private sealed class RpcState
        {
            public readonly Dictionary<byte, float> LastFixedTime = new Dictionary<byte, float>(8);
        }

        private static readonly ConditionalWeakTable<Aircraft, RpcState> States = new ConditionalWeakTable<Aircraft, RpcState>();

        private static MethodBase TargetMethod() => GameRefs.AircraftRefs.AircraftSetTurretVector;
        private static bool Prepare() => TargetMethod() != null;

        private static bool Prefix(Aircraft __instance, byte weaponStationIndex)
        {
            if (__instance.IsServer || !__instance.HasAuthority || !MegaplaneTemplate.Is(__instance)) return true;
            RpcState state = States.GetOrCreateValue(__instance);
            float now = Time.fixedTime;
            if (state.LastFixedTime.TryGetValue(weaponStationIndex, out float last) && last == now)
                return false;
            state.LastFixedTime[weaponStationIndex] = now;
            return true;
        }
    }

    // Cycle selected HUD targets after firing stores (missiles, bombs, AGMs, rockets) when enabled in the radial menu.
    [HarmonyPatch]
    internal static class MegaplaneTargetCycleLaunchPatch
    {
        private static MethodBase TargetMethod() => GameRefs.AircraftRefs.WeaponStationLaunchMount;
        private static bool Prepare() => TargetMethod() != null;

        private static void Prefix(WeaponStation __instance, Unit owner, out (int Ammo, float LastFired)? __state)
        {
            __state = null;
            if (!MegaplaneTargetCycle.Enabled || MegaplaneAutoAim.AutoFiringTurret != null ||
                __instance == null || __instance.Cargo || !(owner is Aircraft aircraft) || !GameManager.IsLocalAircraft(aircraft))
                return;
            __state = (__instance.Ammo, __instance.LastFiredTime);
        }

        private static void Postfix(WeaponStation __instance, Unit owner, (int Ammo, float LastFired)? __state)
        {
            if (!__state.HasValue || __instance == null || !(owner is Aircraft aircraft)) return;
            try
            {
                if (__instance.Ammo < __state.Value.Ammo || __instance.LastFiredTime > __state.Value.LastFired)
                    MegaplaneTargetCycle.OnStoreLaunched(aircraft, __instance);
            }
            catch (Exception e) { PatchGuard.Report("Megaplane.TargetCycleLaunch", e); }
        }
    }

    // Cycle selected HUD targets after firing active gun / railgun / turret stations when enabled in the radial menu.
    [HarmonyPatch]
    internal static class MegaplaneTargetCycleGunPatch
    {
        private static MethodBase TargetMethod() => GameRefs.AircraftRefs.WeaponStationUpdateLastFired;
        private static bool Prepare() => TargetMethod() != null;

        private static void Postfix(WeaponStation __instance, int roundsFired)
        {
            if (!MegaplaneTargetCycle.Enabled || MegaplaneAutoAim.AutoFiringTurret != null ||
                roundsFired <= 0 || __instance == null || __instance.Cargo ||
                __instance.WeaponInfo == null || !__instance.WeaponInfo.gun)
                return;
            if (!GameManager.GetLocalAircraft(out Aircraft local) || local == null || local.disabled) return;
            if (local.weaponManager == null || local.weaponManager.currentWeaponStation != __instance) return;
            try { MegaplaneTargetCycle.OnGunShot(local, __instance, roundsFired); }
            catch (Exception e) { PatchGuard.Report("Megaplane.TargetCycleGun", e); }
        }
    }

    [HarmonyPatch(typeof(CarriedUnit), nameof(CarriedUnit.Deploy))]
    internal static class MegaplaneCargoRollPatch
    {
        private static bool Prefix(CarriedUnit __instance, ref UniTask __result)
        {
            if (!MegaplaneTemplate.Is(__instance.attachedUnit)) return true;
            __result = MegaplaneRamp.RollOut(__instance);
            return false;
        }
    }

    // Brief aft-hull collision corridor so dropped vehicles/containers clear the Groza cargo ramp smoothly.
    [HarmonyPatch]
    internal static class MegaplaneCargoSpawnCorridorPatch
    {
        private static MethodBase TargetMethod() => GameRefs.NativeCore.SpawnerSpawnUnit;
        private static bool Prepare() => TargetMethod() != null;

        private static void Postfix(Unit __result, Unit owner)
        {
            if (__result == null || !(owner is Aircraft aircraft) || !MegaplaneTemplate.Is(aircraft)) return;
            try { MegaplaneRamp.BeginExitCorridor(aircraft, __result); }
            catch (Exception e) { PatchGuard.Report("Megaplane.CargoCorridor", e); }
        }
    }
