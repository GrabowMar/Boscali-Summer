using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace BoscaliSummer.Core.Game;

internal static partial class GameRefs
{
    internal static class AircraftRefs
    {
        public static readonly MethodInfo AircraftRpcDamage = FindMethodByPrefix(
            typeof(Aircraft), "UserCode_RpcDamage_");

        public static readonly MethodInfo AircraftRpcJettisonCanopy = FindMethodByPrefix(
            typeof(Aircraft), "UserCode_RpcJettisonCanopy_");

        public static readonly MethodInfo AircraftUnitDisabled =
            Reflect.TryMethod(typeof(Aircraft), "UnitDisabled", new[] { typeof(bool), typeof(bool) })
            ?? Reflect.TryMethod(typeof(Aircraft), "UnitDisabled");

        public static readonly MethodInfo PilotOnInitialize = Reflect.TryMethod(
            typeof(Pilot), "Pilot_OnInitialize", Type.EmptyTypes);

        public static readonly MethodInfo PilotDismountedOnStartClient = Reflect.TryMethod(
            typeof(PilotDismounted), "OnStartClient", Type.EmptyTypes);

        public static readonly MethodInfo AircraftSetComplexPhysics = Reflect.TryMethod(
            typeof(Aircraft), nameof(Aircraft.SetComplexPhysics), Type.EmptyTypes);

        public static readonly MethodInfo AircraftUseFuel = Reflect.TryMethod(
            typeof(Aircraft), nameof(Aircraft.UseFuel));

        public static readonly MethodInfo AircraftSetTurretVector = Reflect.TryMethod(
            typeof(Aircraft), nameof(Aircraft.SetTurretVector));

        public static readonly MethodInfo AircraftSelectionMenuSpawnPreview = Reflect.TryMethod(
            typeof(AircraftSelectionMenu), "SpawnPreview");

        public static readonly MethodInfo AircraftSelectionMenuInitialize = Reflect.TryMethod(
            typeof(AircraftSelectionMenu), nameof(AircraftSelectionMenu.Initialize),
            new[] { typeof(NuclearOption.Networking.Player), typeof(Airbase) });

        public static readonly MethodInfo AircraftSelectionMenuDisplayInfo = Reflect.TryMethod(
            typeof(AircraftSelectionMenu), nameof(AircraftSelectionMenu.DisplayInfo),
            new[] { typeof(WeaponMount) });

        public static readonly MethodInfo CombatHudSetAircraft = Reflect.TryMethod(
            typeof(CombatHUD), nameof(CombatHUD.SetAircraft), new[] { typeof(Aircraft) });

        public static readonly MethodInfo ControlsFilterFilter = Reflect.TryMethod(typeof(ControlsFilter), "Filter");

        public static readonly Type ControlsFilterFlyByWireType = AccessTools.Inner(
            typeof(ControlsFilter), "FlyByWire");

        public static readonly MethodInfo ControlsFilterFlyByWireFilter = Reflect.TryMethod(
            ControlsFilterFlyByWireType, "Filter",
            new[] { typeof(Aircraft), typeof(ControlInputs), typeof(Vector3), typeof(bool) });

        public static readonly MethodInfo ControlsFilterToggleAutoHover = Reflect.TryMethod(
            typeof(ControlsFilter), "ToggleAutoHover");

        public static readonly FieldInfo ControlsFilterAircraft = Reflect.Field(typeof(ControlsFilter), "aircraft");

        public static readonly AccessTools.FieldRef<ControlsFilter, Aircraft> ControlsFilterAircraftRef =
            Reflect.FieldRef<ControlsFilter, Aircraft>(ControlsFilterAircraft);

        public static readonly MethodInfo LandingGearBreakWheel = Reflect.TryMethod(
            typeof(LandingGear), "BreakWheel");

        public static readonly MethodInfo NozzleGaugeInitialize = Reflect.TryMethod(
            typeof(NozzleGauge), nameof(NozzleGauge.Initialize));

        public static readonly MethodInfo NozzleGaugeRefresh = Reflect.TryMethod(
            typeof(NozzleGauge), nameof(NozzleGauge.Refresh));

        public static readonly FieldInfo NozzleGaugeSourceName = Reflect.Field(typeof(NozzleGauge), "sourceName");

        public static readonly AccessTools.FieldRef<NozzleGauge, string> NozzleGaugeSourceNameRef =
            Reflect.FieldRef<NozzleGauge, string>(NozzleGaugeSourceName);

        public static readonly MethodInfo LoadoutSelectorAssignAircraft = Reflect.TryMethod(
            typeof(LoadoutSelector), nameof(LoadoutSelector.AssignAircraft));

        public static readonly MethodInfo LoadoutSelectorUpdateWeapons = Reflect.TryMethod(
            typeof(LoadoutSelector), "UpdateWeapons", new[] { typeof(bool) });

        public static readonly Action<LoadoutSelector, bool> LoadoutSelectorUpdateWeaponsFn =
            Reflect.OpenAction<LoadoutSelector, bool>(LoadoutSelectorUpdateWeapons);

        public static readonly Action<LoadoutSelector, bool> LoadoutSelectorSaveDefaultsFn =
            LoadoutSelectorUpdateWeaponsFn;

        public static readonly MethodInfo WeaponSelectorDropdownChanged = Reflect.TryMethod(
            typeof(WeaponSelector), nameof(WeaponSelector.DropdownChanged), new[] { typeof(int) });

        public static readonly MethodInfo WeaponManagerRegisterWeapon = Reflect.TryMethod(
            typeof(WeaponManager), nameof(WeaponManager.RegisterWeapon));

        public static readonly MethodInfo WeaponManagerSpawnWeapons = Reflect.TryMethod(
            typeof(WeaponManager), nameof(WeaponManager.SpawnWeapons), Type.EmptyTypes);

        public static readonly MethodInfo WeaponStationRemoteFireSingle = Reflect.TryMethod(
            typeof(WeaponStation), nameof(WeaponStation.RemoteFireSingle));

        public static readonly MethodInfo WeaponStationLaunchMount = Reflect.TryMethod(
            typeof(WeaponStation), nameof(WeaponStation.LaunchMount));

        public static readonly MethodInfo WeaponStationFire = Reflect.TryMethod(
            typeof(WeaponStation), nameof(WeaponStation.Fire), new[] { typeof(Unit), typeof(Unit) });

        public static readonly MethodInfo WeaponStationUpdateLastFired = Reflect.TryMethod(
            typeof(WeaponStation), nameof(WeaponStation.UpdateLastFired));

        public static readonly MethodInfo CountermeasureManagerRegister = Reflect.TryMethod(
            typeof(CountermeasureManager), nameof(CountermeasureManager.RegisterCountermeasure));

        public static readonly MethodInfo CountermeasureManagerDeregister = Reflect.TryMethod(
            typeof(CountermeasureManager), "DeregisterCountermeasure");

        public static readonly MethodInfo CountermeasureManagerRearm = Reflect.TryMethod(
            typeof(CountermeasureManager), "Rearm");

        public static readonly MethodInfo CountermeasureIndicatorRefresh = Reflect.TryMethod(
            typeof(CountermeasureIndicator), nameof(CountermeasureIndicator.Refresh));

        public static readonly FieldInfo CountermeasureIndicatorAircraft = Reflect.Field(
            typeof(CountermeasureIndicator), "aircraft");

        public static readonly FieldInfo CountermeasureIndicatorCounterImage = Reflect.Field(
            typeof(CountermeasureIndicator), "counterImage");

        public static readonly FieldInfo CountermeasureIndicatorCounterName = Reflect.Field(
            typeof(CountermeasureIndicator), "counterName");

        public static readonly FieldInfo CountermeasureIndicatorCounterAmmo = Reflect.Field(
            typeof(CountermeasureIndicator), "counterAmmo");

        public static readonly FieldInfo MountedMissileFired = Reflect.Field(typeof(MountedMissile), "fired");

        public static readonly AccessTools.FieldRef<MountedMissile, bool> MountedMissileFiredRef =
            Reflect.FieldRef<MountedMissile, bool>(MountedMissileFired);

        public static readonly FieldInfo MountedMissileRailDirection = Reflect.Field(
            typeof(MountedMissile), "railDirection");

        public static readonly AccessTools.FieldRef<MountedMissile, MountedMissile.RailDirection> MountedMissileRailDirectionRef =
            Reflect.FieldRef<MountedMissile, MountedMissile.RailDirection>(MountedMissileRailDirection);

        public static readonly FieldInfo MountedMissileRailVector = Reflect.Field(
            typeof(MountedMissile), "railVector");

        public static readonly AccessTools.FieldRef<MountedMissile, Vector3> MountedMissileRailVectorRef =
            Reflect.FieldRef<MountedMissile, Vector3>(MountedMissileRailVector);

        public static readonly MethodInfo MountedMissileRemoveFromHardpoint = Reflect.TryMethod(
            typeof(MountedMissile), "RemoveFromHardpoint");

        public static readonly MethodInfo MountedMissileRailLaunch = Reflect.TryMethod(
            typeof(MountedMissile), "RailLaunch", new[] { typeof(Unit), typeof(Unit) });

        public static readonly MethodInfo GunFire = Reflect.TryMethod(typeof(Gun), nameof(Gun.Fire));

        public static readonly MethodInfo LaserFire = Reflect.TryMethod(typeof(Laser), nameof(Laser.Fire));

        public static readonly MethodInfo GunSpawnBullet = NativeCore.GunSpawnBullet;

        public static readonly MethodInfo GunFixedUpdate = Reflect.TryMethod(typeof(Gun), "FixedUpdate");

        public static readonly MethodInfo TurretAimTurretPos = Reflect.TryMethod(
            typeof(Turret), "AimTurret", new[] { typeof(Vector3) });

        public static readonly Action<Turret, Vector3> TurretAimTurretPosFn =
            Reflect.OpenAction<Turret, Vector3>(TurretAimTurretPos);

        public static readonly MethodInfo TurretAimTurretStation = Reflect.TryMethod(
            typeof(Turret), "AimTurret", new[] { typeof(WeaponStation) });

        public static readonly MethodInfo TurretSetTarget = Reflect.TryMethod(typeof(Turret), nameof(Turret.SetTarget));

        public static readonly MethodInfo TurretAssessTargetPriority = Reflect.TryMethod(
            typeof(Turret), "AssessTargetPriority");

        public static readonly MethodInfo TurretFixedUpdate = Reflect.TryMethod(typeof(Turret), "FixedUpdate");

        public static readonly MethodInfo TurretChooseTarget = Reflect.TryMethod(
            typeof(Turret), "ChooseTarget", new[] { typeof(bool) });

        public static readonly MethodInfo MissileLauncherFire = Reflect.TryMethod(
            typeof(MissileLauncher), nameof(MissileLauncher.Fire));

        public static readonly FieldInfo MissileLauncherMaxAmmo = Reflect.Field(typeof(MissileLauncher), "maxAmmo");

        public static readonly AccessTools.FieldRef<MissileLauncher, int> MissileLauncherMaxAmmoRef =
            Reflect.FieldRef<MissileLauncher, int>(MissileLauncherMaxAmmo);

        public static readonly MethodInfo HardpointSpawnMount = Reflect.TryMethod(
            typeof(Hardpoint), nameof(Hardpoint.SpawnMount), new[] { typeof(Aircraft), typeof(Loadout.Mount), typeof(HardpointSet) });

        public static readonly MethodInfo AutopilotPlaneAutoAim = Reflect.TryMethod(
            typeof(AutopilotPlane), nameof(AutopilotPlane.AutoAim),
            new[]
            {
                typeof(GlobalPosition), typeof(bool), typeof(bool), typeof(bool),
                typeof(float), typeof(float), typeof(bool), typeof(float), typeof(Vector3)
            });

        public static readonly FieldInfo SarhSeekerTargetTransform = Reflect.Field(
            typeof(SARHSeeker), "targetTransform");

        public static readonly AccessTools.FieldRef<SARHSeeker, Transform> SarhSeekerTargetTransformRef =
            Reflect.FieldRef<SARHSeeker, Transform>(SarhSeekerTargetTransform);

        public static readonly Type SwivelDuctModeType = AccessTools.Inner(typeof(SwivelDuctSystem), "SwivelDuctMode");
        public static readonly Type SwivelBearingType = AccessTools.Inner(typeof(SwivelDuctSystem), "Bearing");
        public static readonly Type SwivelLiftFanType = AccessTools.Inner(typeof(SwivelDuctSystem), "LiftFan");
        public static readonly Type SwivelMovingPanelType = AccessTools.Inner(typeof(SwivelDuctSystem), "MovingPanel");
        public static readonly Type SwivelThrustDoorType = AccessTools.Inner(typeof(SwivelDuctSystem), "ThrustDoor");
        public static readonly Type SwivelThrusterType = AccessTools.Inner(typeof(SwivelDuctSystem), "Thruster");

        public static readonly FieldInfo SwivelAircraft = Reflect.Field(typeof(SwivelDuctSystem), "aircraft");
        public static readonly AccessTools.FieldRef<SwivelDuctSystem, Aircraft> SwivelAircraftRef =
            Reflect.FieldRef<SwivelDuctSystem, Aircraft>(SwivelAircraft);
        public static readonly FieldInfo SwivelMode = Reflect.Field(typeof(SwivelDuctSystem), "swivelDuctMode");
        public static readonly FieldInfo SwivelBearings = Reflect.Field(typeof(SwivelDuctSystem), "bearings");
        public static readonly FieldInfo SwivelLiftFans = Reflect.Field(typeof(SwivelDuctSystem), "liftFans");
        public static readonly FieldInfo SwivelMovingPanels = Reflect.Field(typeof(SwivelDuctSystem), "movingPanels");
        public static readonly FieldInfo SwivelThrustDoors = Reflect.Field(typeof(SwivelDuctSystem), "thrustDoors");
        public static readonly FieldInfo SwivelThrusters = Reflect.Field(typeof(SwivelDuctSystem), "thrusters");
        public static readonly FieldInfo SwivelMaxAirspeed = Reflect.Field(typeof(SwivelDuctSystem), "maxSwivelAirspeed");
        public static readonly AccessTools.FieldRef<SwivelDuctSystem, float> SwivelMaxAirspeedRef =
            Reflect.FieldRef<SwivelDuctSystem, float>(SwivelMaxAirspeed);
        public static readonly FieldInfo SwivelSpeed = Reflect.Field(typeof(SwivelDuctSystem), "swivelSpeed");
        public static readonly AccessTools.FieldRef<SwivelDuctSystem, float> SwivelSpeedRef =
            Reflect.FieldRef<SwivelDuctSystem, float>(SwivelSpeed);
        public static readonly FieldInfo SwivelThrustDoorSpeed = Reflect.Field(typeof(SwivelDuctSystem), "thrustDoorSpeed");
        public static readonly AccessTools.FieldRef<SwivelDuctSystem, float> SwivelThrustDoorSpeedRef =
            Reflect.FieldRef<SwivelDuctSystem, float>(SwivelThrustDoorSpeed);
        public static readonly FieldInfo SwivelShortLandingSpeed = Reflect.Field(typeof(SwivelDuctSystem), "shortLandingSpeed");
        public static readonly AccessTools.FieldRef<SwivelDuctSystem, float> SwivelShortLandingSpeedRef =
            Reflect.FieldRef<SwivelDuctSystem, float>(SwivelShortLandingSpeed);
        public static readonly FieldInfo SwivelShortTakeoffSpeed = Reflect.Field(typeof(SwivelDuctSystem), "shortTakeoffSpeed");
        public static readonly AccessTools.FieldRef<SwivelDuctSystem, float> SwivelShortTakeoffSpeedRef =
            Reflect.FieldRef<SwivelDuctSystem, float>(SwivelShortTakeoffSpeed);
        public static readonly FieldInfo SwivelPosition = Reflect.Field(typeof(SwivelDuctSystem), "swivelPosition");
        public static readonly AccessTools.FieldRef<SwivelDuctSystem, float> SwivelPositionRef =
            Reflect.FieldRef<SwivelDuctSystem, float>(SwivelPosition);
        public static readonly FieldInfo SwivelPositionPrev = Reflect.Field(typeof(SwivelDuctSystem), "swivelPositionPrev");
        public static readonly AccessTools.FieldRef<SwivelDuctSystem, float> SwivelPositionPrevRef =
            Reflect.FieldRef<SwivelDuctSystem, float>(SwivelPositionPrev);
        public static readonly FieldInfo SwivelThrustDoorPosition = Reflect.Field(typeof(SwivelDuctSystem), "thrustDoorPosition");
        public static readonly AccessTools.FieldRef<SwivelDuctSystem, float> SwivelThrustDoorPositionRef =
            Reflect.FieldRef<SwivelDuctSystem, float>(SwivelThrustDoorPosition);
        public static readonly MethodInfo SwivelLocalSimFixedUpdate = Reflect.TryMethod(typeof(SwivelDuctSystem), "LocalSimFixedUpdate", Type.EmptyTypes);
        public static readonly Action<SwivelDuctSystem> SwivelLocalSimFixedUpdateFn =
            Reflect.OpenAction<SwivelDuctSystem>(SwivelLocalSimFixedUpdate);
        public static readonly MethodInfo SwivelFixedUpdate = Reflect.TryMethod(typeof(SwivelDuctSystem), "FixedUpdate", Type.EmptyTypes);

        public static readonly FieldInfo BearingTransform = Reflect.Field(SwivelBearingType, "transform");
        public static readonly FieldInfo BearingMinAngles = Reflect.Field(SwivelBearingType, "minAngles");
        public static readonly FieldInfo BearingMaxAngles = Reflect.Field(SwivelBearingType, "maxAngles");
        public static readonly FieldInfo BearingYawFactor = Reflect.Field(SwivelBearingType, "yawFactor");
        public static readonly FieldInfo BearingUseCurve = Reflect.Field(SwivelBearingType, "useCurve");

        public static readonly FieldInfo LiftFanPart = Reflect.Field(SwivelLiftFanType, "part");
        public static readonly FieldInfo LiftFanThrustTransform = Reflect.Field(SwivelLiftFanType, "thrustTransform");
        public static readonly FieldInfo LiftFanNozzleThrustTransform = Reflect.Field(SwivelLiftFanType, "nozzleThrustTransform");
        public static readonly FieldInfo LiftFanBladeTransform = Reflect.Field(SwivelLiftFanType, "bladeTransform");
        public static readonly FieldInfo LiftFanJet = Reflect.Field(SwivelLiftFanType, "jet");
        public static readonly FieldInfo LiftFanThrustProportion = Reflect.Field(SwivelLiftFanType, "thrustProportion");
        public static readonly FieldInfo LiftFanPitchFactor = Reflect.Field(SwivelLiftFanType, "pitchFactor");
        public static readonly FieldInfo LiftFanParasiticLoss = Reflect.Field(SwivelLiftFanType, "parasiticLoss");
        public static readonly FieldInfo LiftFanRotateSpeed = Reflect.Field(SwivelLiftFanType, "rotateSpeed");

        public static readonly FieldInfo MovingPanelTransform = Reflect.Field(SwivelMovingPanelType, "transform");
        public static readonly FieldInfo MovingPanelMinRotation = Reflect.Field(SwivelMovingPanelType, "minRotation");
        public static readonly FieldInfo MovingPanelMaxRotation = Reflect.Field(SwivelMovingPanelType, "maxRotation");
        public static readonly FieldInfo MovingPanelExtraDrag = Reflect.Field(SwivelMovingPanelType, "extraDrag");
        public static readonly FieldInfo MovingPanelUnitPart = Reflect.Field(SwivelMovingPanelType, "unitPart");

        public static readonly FieldInfo ThrustDoorTransform = Reflect.Field(SwivelThrustDoorType, "transform");
        public static readonly FieldInfo ThrustDoorMinAngle = Reflect.Field(SwivelThrustDoorType, "minAngle");
        public static readonly FieldInfo ThrustDoorMaxAngle = Reflect.Field(SwivelThrustDoorType, "maxAngle");

        public static readonly FieldInfo ThrusterJet = Reflect.Field(SwivelThrusterType, "jet");
        public static readonly FieldInfo ThrusterPart = Reflect.Field(SwivelThrusterType, "part");
        public static readonly FieldInfo ThrusterThrustTransform = Reflect.Field(SwivelThrusterType, "thrustTransform");
        public static readonly FieldInfo ThrusterMaxThrust = Reflect.Field(SwivelThrusterType, "maxThrust");
        public static readonly FieldInfo ThrusterRollFactor = Reflect.Field(SwivelThrusterType, "rollFactor");
        public static readonly FieldInfo ThrusterMinSwivel = Reflect.Field(SwivelThrusterType, "minSwivel");
        public static readonly FieldInfo ThrusterMinAlt = Reflect.Field(SwivelThrusterType, "minAlt");
        public static readonly FieldInfo ThrusterMaxSpeed = Reflect.Field(SwivelThrusterType, "maxSpeed");

        public static readonly FieldInfo TurbojetNozzles = Reflect.Field(typeof(Turbojet), "nozzles");
        public static readonly AccessTools.FieldRef<Turbojet, JetNozzle[]> TurbojetNozzlesRef =
            Reflect.FieldRef<Turbojet, JetNozzle[]>(TurbojetNozzles);
        public static readonly FieldInfo TurbojetVectoringTransforms = Reflect.Field(typeof(Turbojet), "vectoringTransforms");
        public static readonly AccessTools.FieldRef<Turbojet, Transform[]> TurbojetVectoringTransformsRef =
            Reflect.FieldRef<Turbojet, Transform[]>(TurbojetVectoringTransforms);
        public static readonly FieldInfo TurbojetCriticalParts = Reflect.Field(typeof(Turbojet), "criticalParts");
        public static readonly FieldInfo TurbojetSpoolRate = Reflect.Field(typeof(Turbojet), "spoolRate");
        public static readonly AccessTools.FieldRef<Turbojet, float> TurbojetSpoolRateRef =
            Reflect.FieldRef<Turbojet, float>(TurbojetSpoolRate);
        public static readonly FieldInfo TurbojetStartupRate = Reflect.Field(typeof(Turbojet), "startupRate");
        public static readonly AccessTools.FieldRef<Turbojet, float> TurbojetStartupRateRef =
            Reflect.FieldRef<Turbojet, float>(TurbojetStartupRate);
        public static readonly FieldInfo TurbojetAfterburnerOn = Reflect.Field(typeof(Turbojet), "afterburnerOn");
        public static readonly AccessTools.FieldRef<Turbojet, bool> TurbojetAfterburnerOnRef =
            Reflect.FieldRef<Turbojet, bool>(TurbojetAfterburnerOn);
        public static readonly FieldInfo TurbojetControlInputs = Reflect.Field(typeof(Turbojet), "controlInputs");
        public static readonly AccessTools.FieldRef<Turbojet, ControlInputs> TurbojetControlInputsRef =
            Reflect.FieldRef<Turbojet, ControlInputs>(TurbojetControlInputs);
        public static readonly FieldInfo TurbojetAircraft = Reflect.Field(typeof(Turbojet), "aircraft");
        public static readonly AccessTools.FieldRef<Turbojet, Aircraft> TurbojetAircraftRef =
            Reflect.FieldRef<Turbojet, Aircraft>(TurbojetAircraft);
        public static readonly MethodInfo TurbojetFixedUpdate = Reflect.TryMethod(typeof(Turbojet), "FixedUpdate", Type.EmptyTypes);

        public static readonly FieldInfo MountedMissileRailLength = Reflect.Field(typeof(MountedMissile), "railLength");
        public static readonly AccessTools.FieldRef<MountedMissile, float> MountedMissileRailLengthRef =
            Reflect.FieldRef<MountedMissile, float>(MountedMissileRailLength);
        public static readonly FieldInfo MountedMissileRailSpeed = Reflect.Field(typeof(MountedMissile), "railSpeed");
        public static readonly AccessTools.FieldRef<MountedMissile, float> MountedMissileRailSpeedRef =
            Reflect.FieldRef<MountedMissile, float>(MountedMissileRailSpeed);
        public static readonly FieldInfo MountedMissileRailDelay = Reflect.Field(typeof(MountedMissile), "railDelay");
        public static readonly AccessTools.FieldRef<MountedMissile, float> MountedMissileRailDelayRef =
            Reflect.FieldRef<MountedMissile, float>(MountedMissileRailDelay);
        public static readonly FieldInfo MountedMissileDoorOpenDuration = Reflect.Field(typeof(MountedMissile), "doorOpenDuration");
        public static readonly AccessTools.FieldRef<MountedMissile, float> MountedMissileDoorOpenDurationRef =
            Reflect.FieldRef<MountedMissile, float>(MountedMissileDoorOpenDuration);
        public static readonly MethodInfo MountedMissileFire = Reflect.TryMethod(typeof(MountedMissile), nameof(MountedMissile.Fire));

        public static readonly MethodInfo WeaponManagerSalvoFire = Reflect.TryMethod(
            typeof(WeaponManager), nameof(WeaponManager.SalvoFire), new[] { typeof(List<Unit>), typeof(float) });

        public static readonly FieldInfo LaserDesignatorMaxTargets = Reflect.Field(
            typeof(LaserDesignator), "maxTargets");
        public static readonly AccessTools.FieldRef<LaserDesignator, int> LaserDesignatorMaxTargetsRef =
            Reflect.FieldRef<LaserDesignator, int>(LaserDesignatorMaxTargets);

        public static readonly FieldInfo LaserDesignatorRange = Reflect.Field(
            typeof(LaserDesignator), "range");
        public static readonly AccessTools.FieldRef<LaserDesignator, float> LaserDesignatorRangeRef =
            Reflect.FieldRef<LaserDesignator, float>(LaserDesignatorRange);

        public static readonly FieldInfo LaserDesignatorLasedTargets = Reflect.Field(
            typeof(LaserDesignator), "lasedTargets");
        public static readonly AccessTools.FieldRef<LaserDesignator, List<Unit>> LaserDesignatorLasedTargetsRef =
            Reflect.FieldRef<LaserDesignator, List<Unit>>(LaserDesignatorLasedTargets);

        public static readonly FieldInfo TargetCamTargetFov = Reflect.Field(
            typeof(TargetCam), "targetFOV");
        public static readonly AccessTools.FieldRef<TargetCam, float> TargetCamTargetFovRef =
            Reflect.FieldRef<TargetCam, float>(TargetCamTargetFov);

        public static readonly MethodInfo TargetCamAimCamera = Reflect.TryMethod(
            typeof(TargetCam), "AimCamera", Type.EmptyTypes);

        public static readonly MethodInfo AirbrakeUpdate = Reflect.TryMethod(
            typeof(Airbrake), "Update", Type.EmptyTypes);

        public static readonly MethodInfo ControlSurfaceUpdateJobFields = Reflect.TryMethod(
            typeof(ControlSurface), nameof(ControlSurface.UpdateJobFields), Type.EmptyTypes);

        // CH-56 Condor tandem rotor & modular loadout hooks.
        public static readonly MethodInfo RotorShaftRotorPhysics = Reflect.TryMethod(
            typeof(RotorShaft), "RotorPhysics", Type.EmptyTypes);
        public static readonly MethodInfo HardpointSetBlockedByOtherHardpoint = Reflect.TryMethod(
            typeof(HardpointSet), nameof(HardpointSet.BlockedByOtherHardpoint), new[] { typeof(Loadout) });
        public static readonly MethodInfo WeaponManagerSelectAiAircraftWeapons = Reflect.TryMethod(
            typeof(WeaponManager), nameof(WeaponManager.SelectAIAircraftWeapons));
        public static readonly MethodInfo PhysicalRpmGaugeInitialize = Reflect.TryMethod(
            typeof(NuclearOption.PhysicalHUD.PhysicalRPMGauge), nameof(NuclearOption.PhysicalHUD.PhysicalRPMGauge.Initialize), new[] { typeof(Aircraft) });
        public static readonly MethodInfo RpmGaugeInitialize = Reflect.TryMethod(
            typeof(RPMGauge), nameof(RPMGauge.Initialize), new[] { typeof(Aircraft) });
        public static readonly MethodInfo EngineTelemetryStart = Reflect.TryMethod(
            typeof(EngineTelemetry), "Start", Type.EmptyTypes);
        public static readonly MethodInfo SwashRotorCheckCollisions = Reflect.TryMethod(
            typeof(SwashRotor), nameof(SwashRotor.CheckCollisions), Type.EmptyTypes);

        // SwingWingController, Turbofan, and JetNozzle internals (used by CB-43 Petrel swing-wing & 4x AB propulsion).
        public static readonly Type SwingRotatorType = AccessTools.Inner(typeof(SwingWingController), "RotatorInput");
        public static readonly Type SwingAeroPropType = AccessTools.Inner(SwingRotatorType, "SweepAeroProperties");
        public static readonly FieldInfo SwingAircraft = Reflect.Field(typeof(SwingWingController), "aircraft");
        public static readonly AccessTools.FieldRef<SwingWingController, Aircraft> SwingAircraftRef =
            Reflect.FieldRef<SwingWingController, Aircraft>(SwingAircraft);
        public static readonly FieldInfo SwingRotators = Reflect.Field(typeof(SwingWingController), "rotators");
        public static readonly FieldInfo SwingLockingSurfaces = Reflect.Field(typeof(SwingWingController), "lockingControlSurfaces");
        public static readonly AccessTools.FieldRef<SwingWingController, ControlSurface[]> SwingLockingSurfacesRef =
            Reflect.FieldRef<SwingWingController, ControlSurface[]>(SwingLockingSurfaces);
        public static readonly FieldInfo SwingForwardMach = Reflect.Field(typeof(SwingWingController), "forwardMach");
        public static readonly AccessTools.FieldRef<SwingWingController, float> SwingForwardMachRef =
            Reflect.FieldRef<SwingWingController, float>(SwingForwardMach);
        public static readonly FieldInfo SwingSweptMach = Reflect.Field(typeof(SwingWingController), "sweptMach");
        public static readonly AccessTools.FieldRef<SwingWingController, float> SwingSweptMachRef =
            Reflect.FieldRef<SwingWingController, float>(SwingSweptMach);
        public static readonly FieldInfo SwingDisplayAngleMin = Reflect.Field(typeof(SwingWingController), "displayAngleMin");
        public static readonly AccessTools.FieldRef<SwingWingController, float> SwingDisplayAngleMinRef =
            Reflect.FieldRef<SwingWingController, float>(SwingDisplayAngleMin);
        public static readonly FieldInfo SwingDisplayAngleMax = Reflect.Field(typeof(SwingWingController), "displayAngleMax");
        public static readonly AccessTools.FieldRef<SwingWingController, float> SwingDisplayAngleMaxRef =
            Reflect.FieldRef<SwingWingController, float>(SwingDisplayAngleMax);
        public static readonly FieldInfo SwingRotPart = Reflect.Field(SwingRotatorType, "part");
        public static readonly FieldInfo SwingRotCriticalParts = Reflect.Field(SwingRotatorType, "criticalParts");
        public static readonly FieldInfo SwingRotAnchor = Reflect.Field(SwingRotatorType, "anchor");
        public static readonly FieldInfo SwingRotCounterRotators = Reflect.Field(SwingRotatorType, "counterRotators");
        public static readonly FieldInfo SwingRotConnectedParts = Reflect.Field(SwingRotatorType, "connectedParts");
        public static readonly FieldInfo SwingRotMinAngle = Reflect.Field(SwingRotatorType, "minAngle");
        public static readonly FieldInfo SwingRotMaxAngle = Reflect.Field(SwingRotatorType, "maxAngle");
        public static readonly FieldInfo SwingRotSpeed = Reflect.Field(SwingRotatorType, "rotationSpeed");
        public static readonly FieldInfo SwingRotSpring = Reflect.Field(SwingRotatorType, "spring");
        public static readonly FieldInfo SwingRotDamp = Reflect.Field(SwingRotatorType, "damp");
        public static readonly FieldInfo SwingRotBreakStrength = Reflect.Field(SwingRotatorType, "breakStrength");
        public static readonly FieldInfo SwingRotSweepAero = Reflect.Field(SwingRotatorType, "sweepAeroProperties");
        public static readonly FieldInfo SwingAeroPart = Reflect.Field(SwingAeroPropType, "part");
        public static readonly FieldInfo SwingAeroAreaChange = Reflect.Field(SwingAeroPropType, "swingAreaChange");
        public static readonly FieldInfo SwingAeroDragChange = Reflect.Field(SwingAeroPropType, "swingDragChange");

        public static readonly Type TurbofanCriticalPartType = AccessTools.Inner(typeof(Turbofan), "CriticalPart");
        public static readonly FieldInfo TurbofanPart = Reflect.Field(typeof(Turbofan), "part");
        public static readonly AccessTools.FieldRef<Turbofan, UnitPart> TurbofanPartRef =
            Reflect.FieldRef<Turbofan, UnitPart>(TurbofanPart);
        public static readonly FieldInfo TurbofanNozzles = Reflect.Field(typeof(Turbofan), "nozzles");
        public static readonly AccessTools.FieldRef<Turbofan, JetNozzle[]> TurbofanNozzlesRef =
            Reflect.FieldRef<Turbofan, JetNozzle[]>(TurbofanNozzles);
        public static readonly FieldInfo TurbofanCriticalParts = Reflect.Field(typeof(Turbofan), "criticalParts");
        public static readonly FieldInfo TurbofanFuelMin = Reflect.Field(typeof(Turbofan), "fuelConsumptionMin");
        public static readonly AccessTools.FieldRef<Turbofan, float> TurbofanFuelMinRef =
            Reflect.FieldRef<Turbofan, float>(TurbofanFuelMin);
        public static readonly FieldInfo TurbofanFuelMax = Reflect.Field(typeof(Turbofan), "fuelConsumptionMax");
        public static readonly AccessTools.FieldRef<Turbofan, float> TurbofanFuelMaxRef =
            Reflect.FieldRef<Turbofan, float>(TurbofanFuelMax);
        public static readonly FieldInfo TurbofanCritPart = Reflect.Field(TurbofanCriticalPartType, "part");
        public static readonly FieldInfo TurbofanCritThreshold = Reflect.Field(TurbofanCriticalPartType, "threshold");
        public static readonly FieldInfo TurbofanCritWeight = Reflect.Field(TurbofanCriticalPartType, "weight");

        public static readonly Type JetNozzleAfterburnerType = AccessTools.Inner(typeof(JetNozzle), "Afterburner");
        public static readonly FieldInfo JetNozzlePart = Reflect.Field(typeof(JetNozzle), "part");
        public static readonly AccessTools.FieldRef<JetNozzle, UnitPart> JetNozzlePartRef =
            Reflect.FieldRef<JetNozzle, UnitPart>(JetNozzlePart);
        public static readonly FieldInfo JetNozzleThrustTransform = Reflect.Field(typeof(JetNozzle), "thrustTransform");
        public static readonly AccessTools.FieldRef<JetNozzle, Transform> JetNozzleThrustTransformRef =
            Reflect.FieldRef<JetNozzle, Transform>(JetNozzleThrustTransform);
        public static readonly FieldInfo JetNozzleAfterburners = Reflect.Field(typeof(JetNozzle), "afterburners");
        public static readonly Func<JetNozzle, Array> JetNozzleAfterburnersGetter =
            CompileTypedFieldGetter<JetNozzle, Array>(JetNozzleAfterburners);
        public static readonly FieldInfo JetAfterburnerThrust = Reflect.Field(JetNozzleAfterburnerType, "thrust");
        public static readonly FieldInfo JetAfterburnerFuel = Reflect.Field(JetNozzleAfterburnerType, "fuelConsumption");
        public static readonly FieldInfo JetAfterburnerDirection = Reflect.Field(JetNozzleAfterburnerType, "thrustDirection");
        public static readonly FieldInfo JetAfterburnerFlame = Reflect.Field(JetNozzleAfterburnerType, "flameRenderer");

        public static readonly FieldInfo ColorableMountColorableRenderers = Reflect.Field(
            typeof(ColorableMount), "colorableRenderers");
        public static readonly AccessTools.FieldRef<ColorableMount, Renderer[]> ColorableMountColorableRenderersRef =
            Reflect.FieldRef<ColorableMount, Renderer[]>(ColorableMountColorableRenderers);
        public static readonly FieldInfo ColorableMountSkinnableRenderers = Reflect.Field(
            typeof(ColorableMount), "skinnableRenderers");
        public static readonly AccessTools.FieldRef<ColorableMount, Renderer[]> ColorableMountSkinnableRenderersRef =
            Reflect.FieldRef<ColorableMount, Renderer[]>(ColorableMountSkinnableRenderers);
    }
}
