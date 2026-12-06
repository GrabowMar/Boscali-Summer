using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Patches;

[HarmonyPatch(typeof(AeroPart), "AeroPart_OnInitialize")]
    internal static class MegaplaneAeroInitializePatch
    {
        private static void Prefix(AeroPart __instance, ref Vector3 ___collisionSize, ref Vector3 ___centerOfLift)
        {
            if (!MegaplaneTemplate.Is(__instance.parentUnit)) return;
            var bounds = new Bounds(__instance.transform.position, Vector3.one * .02f);
            foreach (MegaplaneHitbox h in __instance.parentUnit.GetComponentsInChildren<MegaplaneHitbox>(true))
                if (h.Owner == __instance) bounds.Encapsulate(h.GetComponent<Collider>().bounds);
            ___collisionSize = Vector3.Max(bounds.extents, Vector3.one * .01f);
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

    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.FilterInputs))]
    internal static class MegaplaneFilterPatch
    {
        private static bool Prefix(Aircraft __instance) => !MegaplaneTemplate.Is(__instance);
    }

// UnitPart.ModifyMass (guns, fuel, stores) writes the part's own mass into the shared body: right for native parts
    // with their own rigidbody, but it turns the 6500 t Groza into a ~26 t one until the next physics step.
    [HarmonyPatch(typeof(UnitPart), nameof(UnitPart.ModifyMass))]
    internal static class MegaplaneMassPatch
    {
        private static void Postfix(UnitPart __instance)
        {
            Unit unit = __instance.parentUnit;
            if (unit == null || __instance.rb == null || __instance.rb != unit.rb || !MegaplaneTemplate.Is(unit)) return;
            if (unit.TryGetComponent(out MegaplaneDamage damage)) __instance.rb.mass = damage.AirframeMass;
        }
    }

    [HarmonyPatch(typeof(Unit), nameof(Unit.RegisterHit))]
    internal static class MegaplaneSelfHitPatch
    {
        private static bool Prefix(Unit __instance, Unit hitUnit) => !(hitUnit == __instance && MegaplaneTemplate.Is(__instance));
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

// The three berths converge on one ramp. Native RailLaunch reads railDelay
    // before its first await. Restore the normal value for the next rearm.
    [HarmonyPatch]
    internal static class MegaplaneCargoReleasePatch
    {
        // Fire calls RailLaunch once, after checking fired and the hardpoint's
        // attached part. Repeated fire and detached stores never reserve a slot.
        private static MethodBase TargetMethod() => AccessTools.DeclaredMethod(typeof(MountedCargo), "RailLaunch",
            new[] { typeof(Unit), typeof(Unit) });
        private static bool Prepare() => TargetMethod() != null;

        private static void Prefix(MountedCargo __instance, Unit owner, out float? __state)
        {
            __state = null;
            if (owner is not Aircraft aircraft || !MegaplaneTemplate.Is(aircraft)) return;
            try
            {
                if (!aircraft.TryGetComponent(out MegaplaneRamp ramp)) return;
                __state = __instance.railDelay;
                ramp.ReserveCargoRail(__instance);
            }
            catch (Exception e) { PatchGuard.Report("Megaplane.CargoRail", e); }
        }

        private static void Postfix(MountedCargo __instance, float? __state)
        {
            if (__state.HasValue && __instance != null) __instance.railDelay = __state.Value;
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
                List<SavedLoadout.SelectedMount> normalized = MegaplaneStores.UpgradeSaved(__instance.Selected, weaponManager.hardpointSets.Length);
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
        private static bool Prefix(WeaponManager __instance, WeaponInfo weaponInfo, ref WeaponStation existingStation, ref bool __result)
        {
            Aircraft aircraft = __instance.aircraft;
            if (!MegaplaneTemplate.Is(aircraft)) return true;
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
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(Gun), nameof(Gun.Fire));
        private static bool Prepare() => TargetMethod() != null;

        private static bool Prefix(Gun __instance, Unit firingUnit, Unit target, WeaponStation weaponStation)
        {
            if (!MegaplaneTemplate.Is(firingUnit)) return true;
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
        private static IEnumerable<MethodBase> TargetMethods()
        {
            MethodBase byPos = AccessTools.Method(typeof(Turret), "AimTurret", new[] { typeof(Vector3) });
            if (byPos != null) yield return byPos;
            MethodBase byStation = AccessTools.Method(typeof(Turret), "AimTurret", new[] { typeof(WeaponStation) });
            if (byStation != null) yield return byStation;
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
            if (!MegaplaneTemplate.Is(__instance.attachedUnit)) return;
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
            if (!MegaplaneTemplate.Is(owner) || __instance.Weapons == null || __instance.Weapons.Count < 2) return true;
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
            if (!MegaplaneTemplate.Is(owner) || owner.disabled) return;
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

[HarmonyPatch]

    [HarmonyAfter("com.marci.boscalisummer.module.support")]
    internal static class MegaplaneSiloSelectPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(WeaponStation), nameof(WeaponStation.LaunchMount));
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

        private static MethodBase TargetMethod() => AccessTools.Method(typeof(AircraftSelectionMenu), "SpawnPreview");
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
                    if (displaced) SceneSingleton<CameraStateManager>.i.FocusAirbase(airbase, false);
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
