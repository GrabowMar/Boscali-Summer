using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using Mirage;
using NuclearOption.Effects;
using NuclearOption.NetworkTransforms;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using NuclearOption.SceneLoading;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace BoscaliSummer.Core.Game;

internal static class GameRefs
{
    private static bool startupValidated;

    internal static class BepInExRefs
    {
        public static readonly PropertyInfo ConfigFileOrphanedEntries = typeof(ConfigFile).GetProperty(
            "OrphanedEntries", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        public static readonly FieldInfo ConfigEntryDescription = typeof(ConfigEntryBase).GetField(
            "<Description>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
    }

    internal static class MirageRefs
    {
        public static readonly FieldInfo NetworkIdentitySceneId = Reflect.Field(typeof(NetworkIdentity), "_sceneId");
        public static readonly FieldInfo NetworkIdentityHasSpawned = Reflect.Field(typeof(NetworkIdentity), "_hasSpawned");

        public static readonly MethodInfo ClientObjectManagerGetSpawnHandler = Reflect.TryMethod(
            typeof(ClientObjectManager), "GetSpawnHandler", new[] { typeof(int) });
    }

    internal static class UrpRefs
    {
        public static readonly FieldInfo CameraDataCachedVolumeStacks = typeof(UniversalAdditionalCameraData).GetField(
            "s_CachedVolumeStacks", BindingFlags.Static | BindingFlags.NonPublic);

        public static readonly FieldInfo VolumeManagerDefaultStack = typeof(VolumeManager).GetField(
            "m_DefaultStack", BindingFlags.Instance | BindingFlags.NonPublic);

        public static readonly MethodInfo CameraDataGetOrCreateVolumeStack = Reflect.TryMethod(
            typeof(UniversalAdditionalCameraData), "GetOrCreateVolumeStack");
    }

    internal static class NativeCore
    {
        public static readonly MethodInfo MapLoaderLoad = AccessTools.DeclaredMethod(
            typeof(MapLoader), "Load", new[] { typeof(MapKey), typeof(IProgress<float>), typeof(LoadingFade?) });

        public static readonly MethodInfo MessageManagerRpcKillMessage = FindMethodByPrefix(
            typeof(MessageManager), "UserCode_RpcKillMessage_");

        // The version without a cause only calls this one; the game reports flooded units here directly.
        public static readonly MethodInfo UnitReportKilled = AccessTools.DeclaredMethod(
            typeof(Unit), "ReportKilled", new[] { typeof(KillCause) });

        public static readonly MethodInfo UnitHasIRSignature = Reflect.TryMethod(
            typeof(Unit), nameof(Unit.HasIRSignature));

        public static readonly MethodInfo UnitGetCaptureStrength = Reflect.TryMethod(
            typeof(Unit), "get_CaptureStrength");

        public static readonly Type MissileMotorType = AccessTools.Inner(typeof(Missile), "Motor");

        public static readonly MethodInfo MissileMotorBurnout = Reflect.TryMethod(MissileMotorType, "Burnout");

        public static readonly AccessTools.FieldRef<object, ParticleSystem[]> MissileMotorParticleSystems =
            Reflect.FieldRef<ParticleSystem[]>(MissileMotorType, "particleSystems");

        public static readonly AccessTools.FieldRef<object, TrailEmitter[]> MissileMotorTrailEmitters =
            Reflect.FieldRef<TrailEmitter[]>(MissileMotorType, "trailEmitters");

        public static readonly AccessTools.FieldRef<object, AudioSource[]> MissileMotorAudioSources =
            Reflect.FieldRef<AudioSource[]>(MissileMotorType, "audioSources");

        public static readonly FieldInfo MissileMotorActivated = Reflect.Field(MissileMotorType, "activated");

        public static readonly FieldInfo MissileMotorDelayTimer = Reflect.Field(MissileMotorType, "delayTimer");

        public static readonly FieldInfo MissileMotorBurnTime = Reflect.Field(MissileMotorType, "burnTime");

        public static readonly MethodInfo MissileMotorActivate = Reflect.TryMethod(MissileMotorType, "Activate", new[] { typeof(Missile) });

        public static readonly FieldInfo MissileMotors = Reflect.Field(typeof(Missile), "motors");

        public static readonly AccessTools.FieldRef<object, float> PowerSupplyExtraCapacitance =
            Reflect.FieldRef<float>(typeof(PowerSupply), "extraCapacitance");

        public static readonly MethodInfo MissileRpcDetonate = FindMethodByPrefix(
            typeof(Missile), "UserCode_RpcDetonate_");

        public static readonly MethodInfo MissileStartMissile = Reflect.TryMethod(typeof(Missile), "StartMissile");

        public static readonly MethodInfo MissileOnStartClient = Reflect.TryMethod(typeof(Missile), "OnStartClient");

        public static readonly MethodInfo MissileLocalStart = Reflect.TryMethod(typeof(Missile), "LocalStart");

        public static readonly MethodInfo MissileFixedUpdate = Reflect.TryMethod(typeof(Missile), "FixedUpdate");

        public static readonly MethodInfo MissileInterceptPriority = Reflect.TryMethod(
            typeof(Missile), "InterceptPriority");

        public static readonly MethodInfo MissileArm = Reflect.TryMethod(typeof(Missile), "Arm");

        public static readonly MethodInfo MissileSteering = Reflect.TryMethod(
            typeof(Missile), "Steering", Type.EmptyTypes);

        public static readonly FieldInfo MissileInputs = Reflect.Field(typeof(Missile), "inputs");

        public static readonly FieldInfo MissileLocalAngularVel = Reflect.Field(typeof(Missile), "localAngularVel");

        public static readonly MethodInfo MissileDetonate = Reflect.TryMethod(
            typeof(Missile), nameof(Missile.Detonate), new[] { typeof(Vector3), typeof(bool), typeof(bool) });

        public static readonly MethodInfo PathfindingAgentPathfind = Reflect.TryMethod(
            typeof(PathfindingAgent), nameof(PathfindingAgent.Pathfind),
            new[] { typeof(RoadPathfinding.RoadNetwork), typeof(GlobalPosition), typeof(Transform) });

        public static readonly FieldInfo GroundVehiclePathfinder = Reflect.Field(typeof(GroundVehicle), "pathfinder");

        public static readonly FieldInfo PathfindingAgentUnit = Reflect.Field(typeof(PathfindingAgent), "unit");

        public static readonly FieldInfo MissileSeekerField = Reflect.Field(typeof(Missile), "seeker");

        public static readonly FieldInfo IrSeekerDazzleAmount = Reflect.Field(typeof(IRSeeker), "dazzleAmount");

        public static readonly FieldInfo IrSeekerIRTarget = Reflect.Field(typeof(IRSeeker), "IRTarget");

        public static readonly MethodInfo IrSeekerLoseLock = Reflect.TryMethod(typeof(IRSeeker), "LoseLock", Type.EmptyTypes);

        public static readonly MethodInfo MissileNetworkTransformApplySnapshot = Reflect.TryMethod(
            typeof(MissileNetworkTransform), "ApplySnapshot");

        public static readonly Type ThreatListMissileAlarmType = AccessTools.Inner(typeof(ThreatList), "MissileAlarm");

        public static readonly FieldInfo ThreatListMissileAlarmAlertClip = Reflect.Field(
            ThreatListMissileAlarmType, "alertClip");

        public static readonly MethodInfo ThreatListOnMissileWarning = Reflect.TryMethod(
            typeof(ThreatList), "ThreatList_OnMissileWarning");

        public static readonly Type NavLightType = AccessTools.Inner(typeof(NavLights), "NavLight");

        public static readonly FieldInfo NavLightsList = Reflect.Field(typeof(NavLights), "navLights");

        public static readonly FieldInfo NavLightPart = Reflect.Field(NavLightType, "part");

        public static readonly FieldInfo NavLightRenderer = Reflect.Field(NavLightType, "renderer");

        public static readonly MethodInfo NavLightToggle = Reflect.TryMethod(NavLightType, "Toggle");

        public static readonly MethodInfo SoundManagerPlayInterfaceOneShot = Reflect.TryMethod(
            typeof(SoundManager), nameof(SoundManager.PlayInterfaceOneShot));

        public static readonly MethodInfo SoundManagerPlayInterface = Reflect.TryMethod(
            typeof(SoundManager), nameof(SoundManager.PlayInterface));

        public static readonly MethodInfo SoundManagerPlayMenuOneShot = Reflect.TryMethod(
            typeof(SoundManager), nameof(SoundManager.PlayMenuOneShot));

        public static readonly MethodInfo SoundManagerPlayMenu = Reflect.TryMethod(
            typeof(SoundManager), nameof(SoundManager.PlayMenu));

        public static readonly MethodInfo BulletTrajectoryTrace = Reflect.TryMethod(
            typeof(BulletSim.Bullet), "TrajectoryTrace");

        public static readonly MethodInfo BulletSimAddBullet = Reflect.TryMethod(
            typeof(BulletSim), nameof(BulletSim.AddBullet));

        public static readonly MethodInfo GroundVehicleUnitDisabled = Reflect.TryMethod(
            typeof(GroundVehicle), nameof(GroundVehicle.UnitDisabled));

        public static readonly MethodInfo ShipUnitDisabled = Reflect.TryMethod(typeof(Ship), "UnitDisabled");

        public static readonly MethodInfo MapBuildingDestruct = Reflect.TryMethod(typeof(MapBuilding), "Destruct");

        public static readonly MethodInfo MapBuildingSpawnDestroyedPrefab = Reflect.TryMethod(
            typeof(MapBuilding), "SpawnDestroyedPrefab");

        public static readonly MethodInfo MapBuildingTakeShockwave = Reflect.TryMethod(
            typeof(MapBuilding), "TakeShockwave");

        public static readonly MethodInfo MapBuildingTakeDamage = Reflect.TryMethod(typeof(MapBuilding), "TakeDamage");

        public static readonly MethodInfo MapBuildingSetOnStartClient = Reflect.TryMethod(
            typeof(MapBuildingSet), "OnStartClient");

        public static readonly MethodInfo MapBuildingSetCmdDestroyBuilding = FindMethodByPrefix(
            typeof(MapBuildingSet), "UserCode_CmdDestroyBuilding_");

        public static readonly MethodInfo UnitPartApplyDamage = Reflect.TryMethod(typeof(UnitPart), "ApplyDamage");

        public static readonly MethodInfo UnitPartSetLivery = Reflect.TryMethod(
            typeof(UnitPart), nameof(UnitPart.SetLivery));

        public static readonly MethodInfo UnitPartTakeShockwave = Reflect.TryMethod(
            typeof(UnitPart), nameof(UnitPart.TakeShockwave));

        public static readonly MethodInfo AeroPartOnInitialize = Reflect.TryMethod(
            typeof(AeroPart), "AeroPart_OnInitialize");

        public static readonly MethodInfo AeroPartHasSimplePhysics = Reflect.TryMethod(
            typeof(AeroPart), nameof(AeroPart.HasSimplePhysics), Type.EmptyTypes);

        public static readonly MethodInfo AeroPartOnParentDetach = Reflect.TryMethod(
            typeof(AeroPart), "UnitPart_OnParentDetach", new[] { typeof(UnitPart) });

        public static readonly MethodInfo AeroPartTakeShockwave = Reflect.TryMethod(
            typeof(AeroPart), nameof(AeroPart.TakeShockwave));

        public static readonly MethodInfo BuildingUnitDisabled = Reflect.TryMethod(typeof(Building), "UnitDisabled");

        public static readonly MethodInfo BuildingOnStartClient = Reflect.TryMethod(typeof(Building), "OnStartClient");

        public static readonly MethodInfo BuildingOnStartServer = Reflect.TryMethod(typeof(Building), "OnStartServer");

        public static readonly MethodInfo FactionHqAddSupplyUnit = Reflect.TryMethod(
            typeof(FactionHQ), nameof(FactionHQ.AddSupplyUnit));

        public static readonly MethodInfo FactionHqOnMissionLoad = Reflect.TryMethod(
            typeof(FactionHQ), "OnMissionLoad");

        public static readonly MethodInfo FactionHqRpcUpdateTrackingInfo = Reflect.TryMethod(
            typeof(FactionHQ), nameof(FactionHQ.RpcUpdateTrackingInfo), new[] { typeof(PersistentID) });

        public static readonly MethodInfo NetworkManagerRegisterPrefabs = Reflect.TryMethod(
            typeof(NetworkManagerNuclearOption), "RegisterPrefabs");

        public static readonly MethodInfo DamageEffectsBlastFrag = Reflect.TryMethod(
            typeof(DamageEffects), nameof(DamageEffects.BlastFrag));

        public static readonly MethodInfo DamageEffectsFragTrace = Reflect.TryMethod(
            typeof(DamageEffects), nameof(DamageEffects.FragTrace));

        public static readonly MethodInfo BlastManagerAddBlast = Reflect.TryMethod(
            typeof(BlastManager), nameof(BlastManager.AddBlast));

        public static readonly MethodInfo SpawnerSpawnUnit = Reflect.TryMethod(
            typeof(Spawner), nameof(Spawner.SpawnUnit),
            new[] { typeof(UnitDefinition), typeof(Vector3), typeof(Quaternion), typeof(Vector3), typeof(Unit), typeof(NuclearOption.Networking.Player) });

        // Game 0.35: one Produce tick (every second) makes units and warheads; 0.34 had ProduceUnit and ProduceWarhead.
        public static readonly MethodInfo FactoryProduce = Reflect.TryMethod(typeof(Factory), "Produce");

        public static readonly MethodInfo MountedTroopsFire = Reflect.TryMethod(
            typeof(MountedTroops), nameof(MountedTroops.Fire));

        public static readonly MethodInfo RearmerOnInitialize = Reflect.TryMethod(
            typeof(Rearmer), "Rearmer_OnInitialize");

        public static readonly MethodInfo RearmerOnUnitDisabled = Reflect.TryMethod(
            typeof(Rearmer), "Rearmer_OnUnitDisabled");

        public static readonly MethodInfo RearmerOnChangeFaction = Reflect.TryMethod(
            typeof(Rearmer), "Rearmer_OnChangeFaction");

        // A rearm, seen on the server (the send, so dedicated too) and on each client (the RPC body).
        public static readonly MethodInfo UnitRpcRearm = Reflect.TryMethod(typeof(Unit), nameof(Unit.RpcRearm));

        public static readonly MethodInfo UnitRearmReceived = FindMethodByPrefix(typeof(Unit), "UserCode_RpcRearm_");

        public static readonly MethodInfo TargetDetectorDetectTarget = Reflect.TryMethod(
            typeof(TargetDetector), nameof(TargetDetector.DetectTarget), new[] { typeof(Unit) });

        public static readonly MethodInfo RadarGetRadarRange = Reflect.TryMethod(
            typeof(Radar), nameof(Radar.GetRadarRange), Type.EmptyTypes);

        public static readonly MethodInfo UnitAwake = Reflect.TryMethod(
            typeof(Unit), nameof(Unit.Awake), Type.EmptyTypes);

        public static readonly MethodInfo UnitInitializeUnit = Reflect.TryMethod(
            typeof(Unit), nameof(Unit.InitializeUnit), Type.EmptyTypes);

        public static readonly MethodInfo AudioSourcePlay = Reflect.TryMethod(
            typeof(AudioSource), nameof(AudioSource.Play), Type.EmptyTypes);

        public static readonly MethodInfo AudioSourcePlayDelayed = Reflect.TryMethod(
            typeof(AudioSource), nameof(AudioSource.PlayDelayed), new[] { typeof(float) });

        public static readonly MethodInfo AudioSourcePlayOneShot = Reflect.TryMethod(
            typeof(AudioSource), nameof(AudioSource.PlayOneShot), new[] { typeof(AudioClip), typeof(float) });

        public static readonly MethodInfo CameraCockpitStateUpdateState = Reflect.TryMethod(
            typeof(CameraCockpitState), "UpdateState");

        public static readonly MethodInfo CameraCockpitStateLeaveState = Reflect.TryMethod(
            typeof(CameraCockpitState), "LeaveState");

        public static readonly MethodInfo GunSpawnBullet = Reflect.TryMethod(
            typeof(Gun), "SpawnBullet");

        public static readonly MethodInfo RadarWarningStart = Reflect.TryMethod(
            typeof(RadarWarning), "Start");

        public static readonly MethodInfo ManagedExplosionPlay = Reflect.TryMethod(
            typeof(ExplosionAudioManager.ManagedExplosion), nameof(ExplosionAudioManager.ManagedExplosion.Play));

        public static readonly MethodInfo ShockwaveStart = Reflect.TryMethod(
            typeof(Shockwave), "Start");

        public static readonly MethodInfo UnitLineOfSight = Reflect.TryMethod(
            typeof(Unit), nameof(Unit.LineOfSight), new[] { typeof(Vector3), typeof(float) });

        public static readonly MethodInfo RadarCanSeeRadarReturn = Reflect.TryMethod(
            typeof(Radar), nameof(Radar.CanSeeRadarReturn), new[] { typeof(IRadarReturn), typeof(float), typeof(float) });

        public static readonly MethodInfo MissileDetectCollisions = Reflect.TryMethod(
            typeof(Missile), "DetectCollisions", Type.EmptyTypes);

        public static readonly MethodInfo MissilePenetrateObject = Reflect.TryMethod(
            typeof(Missile), "PenetrateObject", new[] { typeof(IDamageable), typeof(Vector3), typeof(Vector3) });

        public static readonly MethodInfo OpticalSeekerOpticalCheck = Reflect.TryMethod(
            typeof(OpticalSeeker), "OpticalCheck", Type.EmptyTypes);

        public static readonly MethodInfo LaserSeekerTrackLaser = Reflect.TryMethod(
            typeof(LaserSeeker), nameof(LaserSeeker.TrackLaser), Type.EmptyTypes);

        public static readonly MethodInfo IrSeekerIRLockCheck = Reflect.TryMethod(
            typeof(IRSeeker), "IRLockCheck", Type.EmptyTypes);

        public static readonly FieldInfo MushroomCloudYield = Reflect.Field(
            typeof(MushroomCloud), "yield");

        public static readonly FieldInfo MushroomCloudScaleAdjust = Reflect.Field(
            typeof(MushroomCloud), "scaleAdjust");

        public static readonly FieldInfo UnitPartArmorProperties = Reflect.Field(
            typeof(UnitPart), "armorProperties");
    }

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

        public static readonly MethodInfo LandingGearBreakWheel = Reflect.TryMethod(
            typeof(LandingGear), "BreakWheel");

        public static readonly MethodInfo NozzleGaugeInitialize = Reflect.TryMethod(
            typeof(NozzleGauge), nameof(NozzleGauge.Initialize));

        public static readonly MethodInfo NozzleGaugeRefresh = Reflect.TryMethod(
            typeof(NozzleGauge), nameof(NozzleGauge.Refresh));

        public static readonly FieldInfo NozzleGaugeSourceName = Reflect.Field(typeof(NozzleGauge), "sourceName");

        public static readonly MethodInfo LoadoutSelectorAssignAircraft = Reflect.TryMethod(
            typeof(LoadoutSelector), nameof(LoadoutSelector.AssignAircraft));

        public static readonly MethodInfo LoadoutSelectorUpdateWeapons = Reflect.TryMethod(
            typeof(LoadoutSelector), "UpdateWeapons", new[] { typeof(bool) });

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

        public static readonly FieldInfo MountedMissileRailDirection = Reflect.Field(
            typeof(MountedMissile), "railDirection");

        public static readonly FieldInfo MountedMissileRailVector = Reflect.Field(
            typeof(MountedMissile), "railVector");

        public static readonly MethodInfo MountedMissileRemoveFromHardpoint = Reflect.TryMethod(
            typeof(MountedMissile), "RemoveFromHardpoint");

        public static readonly MethodInfo MountedMissileRailLaunch = Reflect.TryMethod(
            typeof(MountedMissile), "RailLaunch", new[] { typeof(Unit), typeof(Unit) });

        public static readonly MethodInfo GunFire = Reflect.TryMethod(typeof(Gun), nameof(Gun.Fire));

        public static readonly MethodInfo LaserFire = Reflect.TryMethod(typeof(Laser), nameof(Laser.Fire));

        public static readonly MethodInfo GunSpawnBullet = Reflect.TryMethod(typeof(Gun), "SpawnBullet");

        public static readonly MethodInfo GunFixedUpdate = Reflect.TryMethod(typeof(Gun), "FixedUpdate");

        public static readonly MethodInfo TurretAimTurretPos = Reflect.TryMethod(
            typeof(Turret), "AimTurret", new[] { typeof(Vector3) });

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

        public static readonly Type SwivelDuctModeType = AccessTools.Inner(typeof(SwivelDuctSystem), "SwivelDuctMode");
        public static readonly Type SwivelBearingType = AccessTools.Inner(typeof(SwivelDuctSystem), "Bearing");
        public static readonly Type SwivelLiftFanType = AccessTools.Inner(typeof(SwivelDuctSystem), "LiftFan");
        public static readonly Type SwivelMovingPanelType = AccessTools.Inner(typeof(SwivelDuctSystem), "MovingPanel");
        public static readonly Type SwivelThrustDoorType = AccessTools.Inner(typeof(SwivelDuctSystem), "ThrustDoor");
        public static readonly Type SwivelThrusterType = AccessTools.Inner(typeof(SwivelDuctSystem), "Thruster");

        public static readonly FieldInfo SwivelAircraft = Reflect.Field(typeof(SwivelDuctSystem), "aircraft");
        public static readonly FieldInfo SwivelMode = Reflect.Field(typeof(SwivelDuctSystem), "swivelDuctMode");
        public static readonly FieldInfo SwivelBearings = Reflect.Field(typeof(SwivelDuctSystem), "bearings");
        public static readonly FieldInfo SwivelLiftFans = Reflect.Field(typeof(SwivelDuctSystem), "liftFans");
        public static readonly FieldInfo SwivelMovingPanels = Reflect.Field(typeof(SwivelDuctSystem), "movingPanels");
        public static readonly FieldInfo SwivelThrustDoors = Reflect.Field(typeof(SwivelDuctSystem), "thrustDoors");
        public static readonly FieldInfo SwivelThrusters = Reflect.Field(typeof(SwivelDuctSystem), "thrusters");
        public static readonly FieldInfo SwivelMaxAirspeed = Reflect.Field(typeof(SwivelDuctSystem), "maxSwivelAirspeed");
        public static readonly FieldInfo SwivelSpeed = Reflect.Field(typeof(SwivelDuctSystem), "swivelSpeed");
        public static readonly FieldInfo SwivelThrustDoorSpeed = Reflect.Field(typeof(SwivelDuctSystem), "thrustDoorSpeed");
        public static readonly FieldInfo SwivelShortLandingSpeed = Reflect.Field(typeof(SwivelDuctSystem), "shortLandingSpeed");
        public static readonly FieldInfo SwivelShortTakeoffSpeed = Reflect.Field(typeof(SwivelDuctSystem), "shortTakeoffSpeed");
        public static readonly FieldInfo SwivelPosition = Reflect.Field(typeof(SwivelDuctSystem), "swivelPosition");
        public static readonly FieldInfo SwivelPositionPrev = Reflect.Field(typeof(SwivelDuctSystem), "swivelPositionPrev");
        public static readonly FieldInfo SwivelThrustDoorPosition = Reflect.Field(typeof(SwivelDuctSystem), "thrustDoorPosition");
        public static readonly FieldInfo SwivelInputs = Reflect.Field(typeof(SwivelDuctSystem), "inputs");
        public static readonly MethodInfo SwivelLocalSimFixedUpdate = Reflect.TryMethod(typeof(SwivelDuctSystem), "LocalSimFixedUpdate", Type.EmptyTypes);
        public static readonly MethodInfo SwivelFixedUpdate = Reflect.TryMethod(typeof(SwivelDuctSystem), "FixedUpdate", Type.EmptyTypes);

        public static readonly FieldInfo BearingTransform = Reflect.Field(SwivelBearingType, "transform");
        public static readonly FieldInfo BearingMinAngles = Reflect.Field(SwivelBearingType, "minAngles");
        public static readonly FieldInfo BearingMaxAngles = Reflect.Field(SwivelBearingType, "maxAngles");
        public static readonly FieldInfo BearingYawFactor = Reflect.Field(SwivelBearingType, "yawFactor");
        public static readonly FieldInfo BearingAdjustmentCurve = Reflect.Field(SwivelBearingType, "adjustmentCurve");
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
        public static readonly FieldInfo MovingPanelMinPosition = Reflect.Field(SwivelMovingPanelType, "minPosition");
        public static readonly FieldInfo MovingPanelMaxPosition = Reflect.Field(SwivelMovingPanelType, "maxPosition");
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
        public static readonly FieldInfo TurbojetVectoringTransforms = Reflect.Field(typeof(Turbojet), "vectoringTransforms");
        public static readonly FieldInfo TurbojetCriticalParts = Reflect.Field(typeof(Turbojet), "criticalParts");
        public static readonly FieldInfo TurbojetThrottleRemap = Reflect.Field(typeof(Turbojet), "throttleRemap");
        public static readonly FieldInfo TurbojetThrustVectoring = Reflect.Field(typeof(Turbojet), "thrustVectoring");
        public static readonly FieldInfo TurbojetThrustVectoringGain = Reflect.Field(typeof(Turbojet), "thrustVectoringGain");
        public static readonly FieldInfo TurbojetThrustVectoringMaxAirspeed = Reflect.Field(typeof(Turbojet), "thrustVectoringMaxAirspeed");
        public static readonly FieldInfo TurbojetMinDensity = Reflect.Field(typeof(Turbojet), "minDensity");
        public static readonly FieldInfo TurbojetSplitThrustFactor = Reflect.Field(typeof(Turbojet), "splitThrustFactor");
        public static readonly FieldInfo TurbojetMinRPM = Reflect.Field(typeof(Turbojet), "minRPM");
        public static readonly FieldInfo TurbojetMaxRPM = Reflect.Field(typeof(Turbojet), "maxRPM");
        public static readonly FieldInfo TurbojetSpoolRate = Reflect.Field(typeof(Turbojet), "spoolRate");
        public static readonly FieldInfo TurbojetStartupRate = Reflect.Field(typeof(Turbojet), "startupRate");
        public static readonly FieldInfo TurbojetFuelConsumptionMin = Reflect.Field(typeof(Turbojet), "fuelConsumptionMin");
        public static readonly FieldInfo TurbojetFuelConsumptionMax = Reflect.Field(typeof(Turbojet), "fuelConsumptionMax");
        public static readonly FieldInfo TurbojetDamageThreshold = Reflect.Field(typeof(Turbojet), "damageThreshold");
        public static readonly FieldInfo TurbojetFailureMessage = Reflect.Field(typeof(Turbojet), "failureMessage");
        public static readonly FieldInfo TurbojetFailureMessageAudio = Reflect.Field(typeof(Turbojet), "failureMessageAudio");
        public static readonly FieldInfo TurbojetParasiticThrustLoss = Reflect.Field(typeof(Turbojet), "parasiticThrustLoss");
        public static readonly FieldInfo TurbojetAfterburnerOn = Reflect.Field(typeof(Turbojet), "afterburnerOn");
        public static readonly FieldInfo TurbojetControlInputs = Reflect.Field(typeof(Turbojet), "controlInputs");
        public static readonly FieldInfo TurbojetAircraft = Reflect.Field(typeof(Turbojet), "aircraft");
        public static readonly MethodInfo TurbojetFixedUpdate = Reflect.TryMethod(typeof(Turbojet), "FixedUpdate", Type.EmptyTypes);

        public static readonly FieldInfo MountedMissileRailLength = Reflect.Field(typeof(MountedMissile), "railLength");
        public static readonly FieldInfo MountedMissileRailSpeed = Reflect.Field(typeof(MountedMissile), "railSpeed");
        public static readonly FieldInfo MountedMissileRailDelay = Reflect.Field(typeof(MountedMissile), "railDelay");
        public static readonly FieldInfo MountedMissileDoorOpenDuration = Reflect.Field(typeof(MountedMissile), "doorOpenDuration");
        public static readonly FieldInfo MountedMissileBayDoors = Reflect.Field(typeof(MountedMissile), "bayDoors");
        public static readonly MethodInfo MountedMissileFire = Reflect.TryMethod(typeof(MountedMissile), nameof(MountedMissile.Fire));
        public static readonly MethodInfo MountedMissileRearm = Reflect.TryMethod(typeof(MountedMissile), nameof(MountedMissile.Rearm));

        public static readonly MethodInfo WeaponManagerSalvoFire = Reflect.TryMethod(
            typeof(WeaponManager), nameof(WeaponManager.SalvoFire), new[] { typeof(List<Unit>), typeof(float) });

        public static readonly FieldInfo LaserDesignatorMaxTargets = Reflect.Field(
            typeof(LaserDesignator), "maxTargets");

        public static readonly FieldInfo LaserDesignatorRange = Reflect.Field(
            typeof(LaserDesignator), "range");

        public static readonly FieldInfo LaserDesignatorLasedTargets = Reflect.Field(
            typeof(LaserDesignator), "lasedTargets");

        public static readonly FieldInfo TargetCamTargetFov = Reflect.Field(
            typeof(TargetCam), "targetFOV");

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
        public static readonly MethodInfo SwashRotorCheckCollisions = Reflect.TryMethod(
            typeof(SwashRotor), nameof(SwashRotor.CheckCollisions), Type.EmptyTypes);

        // SwingWingController, Turbofan, and JetNozzle internals (used by CB-43 Petrel swing-wing & 4x AB propulsion).
        public static readonly Type SwingRotatorType = AccessTools.Inner(typeof(SwingWingController), "RotatorInput");
        public static readonly Type SwingAeroPropType = AccessTools.Inner(SwingRotatorType, "SweepAeroProperties");
        public static readonly FieldInfo SwingAircraft = Reflect.Field(typeof(SwingWingController), "aircraft");
        public static readonly FieldInfo SwingRotators = Reflect.Field(typeof(SwingWingController), "rotators");
        public static readonly FieldInfo SwingLockingSurfaces = Reflect.Field(typeof(SwingWingController), "lockingControlSurfaces");
        public static readonly FieldInfo SwingForwardMach = Reflect.Field(typeof(SwingWingController), "forwardMach");
        public static readonly FieldInfo SwingSweptMach = Reflect.Field(typeof(SwingWingController), "sweptMach");
        public static readonly FieldInfo SwingDisplayAngleMin = Reflect.Field(typeof(SwingWingController), "displayAngleMin");
        public static readonly FieldInfo SwingDisplayAngleMax = Reflect.Field(typeof(SwingWingController), "displayAngleMax");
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
        public static readonly FieldInfo TurbofanNozzles = Reflect.Field(typeof(Turbofan), "nozzles");
        public static readonly FieldInfo TurbofanCriticalParts = Reflect.Field(typeof(Turbofan), "criticalParts");
        public static readonly FieldInfo TurbofanFuelMin = Reflect.Field(typeof(Turbofan), "fuelConsumptionMin");
        public static readonly FieldInfo TurbofanFuelMax = Reflect.Field(typeof(Turbofan), "fuelConsumptionMax");
        public static readonly FieldInfo TurbofanCritPart = Reflect.Field(TurbofanCriticalPartType, "part");
        public static readonly FieldInfo TurbofanCritThreshold = Reflect.Field(TurbofanCriticalPartType, "threshold");
        public static readonly FieldInfo TurbofanCritWeight = Reflect.Field(TurbofanCriticalPartType, "weight");

        public static readonly Type JetNozzleAfterburnerType = AccessTools.Inner(typeof(JetNozzle), "Afterburner");
        public static readonly FieldInfo JetNozzlePart = Reflect.Field(typeof(JetNozzle), "part");
        public static readonly FieldInfo JetNozzleThrustTransform = Reflect.Field(typeof(JetNozzle), "thrustTransform");
        public static readonly FieldInfo JetNozzleAfterburners = Reflect.Field(typeof(JetNozzle), "afterburners");
        public static readonly FieldInfo JetAfterburnerThrust = Reflect.Field(JetNozzleAfterburnerType, "thrust");
        public static readonly FieldInfo JetAfterburnerFuel = Reflect.Field(JetNozzleAfterburnerType, "fuelConsumption");
        public static readonly FieldInfo JetAfterburnerDirection = Reflect.Field(JetNozzleAfterburnerType, "thrustDirection");
        public static readonly FieldInfo JetAfterburnerFlame = Reflect.Field(JetNozzleAfterburnerType, "flameRenderer");
    }

    // Runtime ground-vehicle templates (Features/Aircraft Ground*): config of stock vehicles, turrets, sensors and weapons.
    internal static class GroundRefs
    {
        public static readonly FieldInfo VehicleMobile = Reflect.Field(typeof(GroundVehicle), "mobile");
        public static readonly FieldInfo VehicleTopSpeedOnroad = Reflect.Field(typeof(GroundVehicle), "topSpeedOnroad");
        public static readonly FieldInfo VehicleTopSpeedOffroad = Reflect.Field(typeof(GroundVehicle), "topSpeedOffroad");
        public static readonly FieldInfo VehicleAcceleration = Reflect.Field(typeof(GroundVehicle), "acceleration");
        public static readonly FieldInfo VehicleSuspensionTravel = Reflect.Field(typeof(GroundVehicle), "suspensionTravel");
        public static readonly FieldInfo VehicleSpringRate = Reflect.Field(typeof(GroundVehicle), "springRate");
        public static readonly FieldInfo VehicleDampingRate = Reflect.Field(typeof(GroundVehicle), "dampingRate");
        public static readonly FieldInfo VehicleFrictionCoef = Reflect.Field(typeof(GroundVehicle), "frictionCoef");
        public static readonly FieldInfo VehicleWheels = Reflect.Field(typeof(GroundVehicle), "wheels");
        public static readonly FieldInfo VehicleWheelRadius = Reflect.Field(typeof(GroundVehicle), "wheelRadius");
        public static readonly FieldInfo VehicleTracks = Reflect.Field(typeof(GroundVehicle), "tracks");
        public static readonly FieldInfo VehicleWreckage = Reflect.Field(typeof(GroundVehicle), "wreckage");
        public static readonly FieldInfo VehicleDeployableParts = Reflect.Field(typeof(GroundVehicle), "deployableParts");

        public static readonly Type DeployablePartType = AccessTools.Inner(typeof(GroundVehicle), "DeployablePart");
        public static readonly FieldInfo DeployTransform = Reflect.Field(DeployablePartType, "transform");
        public static readonly FieldInfo DeployRate = Reflect.Field(DeployablePartType, "deployRate");
        public static readonly FieldInfo DeployAngleStowed = Reflect.Field(DeployablePartType, "angleStowed");
        public static readonly FieldInfo DeployAngleDeployed = Reflect.Field(DeployablePartType, "angleDeployed");
        public static readonly FieldInfo DeployPositionStowed = Reflect.Field(DeployablePartType, "positionStowed");
        public static readonly FieldInfo DeployPositionDeployed = Reflect.Field(DeployablePartType, "positionDeployed");
        public static readonly FieldInfo DeployDisableWhenStowed = Reflect.Field(DeployablePartType, "disableWhenStowed");
        public static readonly FieldInfo DeployStaysDeployed = Reflect.Field(DeployablePartType, "staysDeployed");
        public static readonly FieldInfo DeployRadar = Reflect.Field(DeployablePartType, "radar");
        public static readonly FieldInfo DeployTurret = Reflect.Field(DeployablePartType, "turret");
        public static readonly FieldInfo DeployCollider = Reflect.Field(DeployablePartType, "collider");

        public static readonly FieldInfo TurretAttachedUnit = Reflect.Field(typeof(Turret), "attachedUnit");
        public static readonly FieldInfo TurretFireControl = Reflect.Field(typeof(Turret), "fireControl");
        public static readonly FieldInfo TurretTargetDetectors = Reflect.Field(typeof(Turret), "targetDetectors");
        public static readonly FieldInfo TurretWeaponStations = Reflect.Field(typeof(Turret), "weaponStations");
        public static readonly FieldInfo TurretCriticalParts = Reflect.Field(typeof(Turret), "criticalParts");
        public static readonly FieldInfo TurretTraverseRate = Reflect.Field(typeof(Turret), "traverseRate");
        public static readonly FieldInfo TurretTraverseRange = Reflect.Field(typeof(Turret), "traverseRange");
        public static readonly FieldInfo TurretElevationRate = Reflect.Field(typeof(Turret), "elevationRate");
        public static readonly FieldInfo TurretMinElevation = Reflect.Field(typeof(Turret), "minElevation");
        public static readonly FieldInfo TurretMaxElevation = Reflect.Field(typeof(Turret), "maxElevation");
        public static readonly FieldInfo TurretElevationTransform = Reflect.Field(typeof(Turret), "elevationTransform");
        public static readonly FieldInfo TurretTargetRange = Reflect.Field(typeof(Turret), "targetRange");

        public static readonly FieldInfo DetectorAttachedUnit = Reflect.Field(typeof(TargetDetector), "attachedUnit");
        public static readonly FieldInfo DetectorScanner = Reflect.Field(typeof(TargetDetector), "scanner");
        public static readonly FieldInfo DetectorPart = Reflect.Field(typeof(TargetDetector), "part");
        public static readonly FieldInfo DetectorVisualRange = Reflect.Field(typeof(TargetDetector), "visualRange");
        public static readonly FieldInfo DetectorRotators = Reflect.Field(typeof(TargetDetector), "rotators");
        public static readonly Type RotatorType = AccessTools.Inner(typeof(TargetDetector), "Rotator");
        public static readonly FieldInfo RotatorTransform = Reflect.Field(RotatorType, "transform");
        public static readonly FieldInfo RotatorAxis = Reflect.Field(RotatorType, "axis");

        public static readonly FieldInfo GunFireRate = Reflect.Field(typeof(Gun), "fireRate");
        public static readonly FieldInfo GunMuzzles = Reflect.Field(typeof(Gun), "muzzles");
        public static readonly FieldInfo GunMuzzleParticles = Reflect.Field(typeof(Gun), "muzzleParticles");

        public static readonly FieldInfo LauncherFireInterval = Reflect.Field(typeof(MissileLauncher), "fireInterval");
        public static readonly FieldInfo LauncherReloadTime = Reflect.Field(typeof(MissileLauncher), "reloadTime");
        public static readonly FieldInfo LauncherLaunchTransforms = Reflect.Field(typeof(MissileLauncher), "launchTransforms");
        public static readonly FieldInfo LauncherEjectionVelocity = Reflect.Field(typeof(MissileLauncher), "ejectionVelocity");

        public static object NewDeployablePart() =>
            DeployablePartType == null ? null : Activator.CreateInstance(DeployablePartType, true);

        // Returns a new array of the field's element type (null entries dropped) for arrays of private nested types.
        public static Array ToArray(FieldInfo arrayField, List<object> items)
        {
            Type element = arrayField?.FieldType.GetElementType();
            if (element == null) return null;
            int count = 0;
            for (int i = 0; i < items.Count; i++) if (items[i] != null) count++;
            Array array = Array.CreateInstance(element, count);
            for (int i = 0, at = 0; i < items.Count; i++) if (items[i] != null) array.SetValue(items[i], at++);
            return array;
        }
    }

    internal static class TheaterAndAiRefs
    {
        public static readonly MethodInfo HangarGetAvailableAircraft = Reflect.TryMethod(
            typeof(Hangar), nameof(Hangar.GetAvailableAircraft));

        public static readonly MethodInfo HangarCanSpawnAircraft = Reflect.TryMethod(
            typeof(Hangar), nameof(Hangar.CanSpawnAircraft));

        public static readonly MethodInfo HangarOnStartServer = Reflect.TryMethod(typeof(Hangar), "OnStartServer");

        public static readonly MethodInfo HangarOnStartClient = Reflect.TryMethod(typeof(Hangar), "OnStartClient");

        public static readonly MethodInfo AirbaseCaptureDefenseGetter =
            Reflect.TryMethod(typeof(Airbase), "ICapturable.get_CaptureDefense")
            ?? FindExplicitMethod(typeof(Airbase), ".get_CaptureDefense");

        public static readonly MethodInfo AirbaseCaptureFaction = Reflect.TryMethod(typeof(Airbase), "CaptureFaction");

        public static readonly MethodInfo CaptureApplyChange = Reflect.TryMethod(typeof(Capture), "ApplyChange");

        public static readonly MethodInfo MissionPositionTryGetClosestPosition = Reflect.TryMethod(
            typeof(MissionPosition), nameof(MissionPosition.TryGetClosestPosition),
            new[] { typeof(Unit), typeof(GlobalPosition).MakeByRefType() });

        public static readonly MethodInfo MissionPositionTryGetClosestDistance = Reflect.TryMethod(
            typeof(MissionPosition), "TryGetClosestDistance",
            new[] { typeof(FactionHQ), typeof(Transform), typeof(float).MakeByRefType() });

        public static readonly MethodInfo PilotPlayerStateEnterState = Reflect.TryMethod(
            typeof(PilotPlayerState), nameof(PilotPlayerState.EnterState), new[] { typeof(Pilot) });

        public static readonly MethodInfo PilotPlayerStateFixedUpdateState = Reflect.TryMethod(
            typeof(PilotPlayerState), nameof(PilotPlayerState.FixedUpdateState), new[] { typeof(Pilot) });

        public static readonly MethodInfo PilotPlayerStateUpdateState = Reflect.TryMethod(
            typeof(PilotPlayerState), nameof(PilotPlayerState.UpdateState), new[] { typeof(Pilot) });

        public static readonly MethodInfo PilotPlayerStatePlayerAxisControls = Reflect.TryMethod(
            typeof(PilotPlayerState), "PlayerAxisControls", Type.EmptyTypes);

        public static readonly MethodInfo AiPilotCombatUseMissiles = Reflect.TryMethod(
            typeof(AIPilotCombatModes), "UseMissiles");

        public static readonly MethodInfo AiPilotCombatFlyToTarget = Reflect.TryMethod(
            typeof(AIPilotCombatModes), "FlyToTarget");

        public static readonly MethodInfo AiPilotCombatRunEvadeMode = Reflect.TryMethod(
            typeof(AIPilotCombatModes), "RunEvadeMode");

        public static readonly MethodInfo AiPilotTaxiEjectCheck = Reflect.TryMethod(
            typeof(AIPilotTaxiState), "EjectCheck");

        public static readonly MethodInfo AiPilotTaxiSearchForAirbase = Reflect.TryMethod(
            typeof(AIPilotTaxiState), "SearchForAirbase");

        public static readonly MethodInfo ShipAiChooseTarget = Reflect.TryMethod(typeof(ShipAI), "ChooseTarget");

        public static readonly FieldInfo[] TreeRendererFields = typeof(TreeRenderer).GetFields(
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        public static readonly MethodInfo Vector3UpGetter = AccessTools.PropertyGetter(
            typeof(Vector3), nameof(Vector3.up));

        public static readonly MethodInfo UnitRbGetter = AccessTools.PropertyGetter(typeof(Unit), nameof(Unit.rb));

        public static readonly MethodInfo Vector3ZeroGetter = AccessTools.PropertyGetter(
            typeof(Vector3), nameof(Vector3.zero));

        public static readonly MethodInfo RigidbodyVelocitySetter = AccessTools.PropertySetter(
            typeof(Rigidbody), nameof(Rigidbody.linearVelocity));

        public static readonly MethodInfo RepairerSearchForRepair = Reflect.TryMethod(
            typeof(Repairer), "SearchForRepair", Type.EmptyTypes);

        public static readonly MethodInfo TurretSetTargetFromController = Reflect.TryMethod(
            typeof(Turret), nameof(Turret.SetTargetFromController), new[] { typeof(Unit) });

        public static readonly MethodInfo TurretOnCompleteScan = Reflect.TryMethod(
            typeof(Turret), "Turret_OnCompleteScan", Type.EmptyTypes);

        public static readonly Type FireControlQueuedAttackType = AccessTools.Inner(
            typeof(FireControl), "QueuedAttack");

        public static readonly MethodInfo FireControlQueuedAttackFire = Reflect.TryMethod(
            FireControlQueuedAttackType, "Fire", new[] { typeof(Unit) });

        public static readonly MethodInfo CombatAiAnalyzeTarget = Reflect.TryMethod(
            typeof(CombatAI), nameof(CombatAI.AnalyzeTarget),
            new[] { typeof(WeaponStation), typeof(Unit), typeof(TrackingInfo), typeof(bool).MakeByRefType(), typeof(float), typeof(float), typeof(float) });

        public static readonly MethodInfo CaptureUpdate = Reflect.TryMethod(
            typeof(Capture), "Update", Type.EmptyTypes);
    }

    // Isolated from TheaterAndAiRefs so CoreCLR offline probes (which cannot load Burst/SteeringInfo types
    // on GroundVehicle/PathfindingAgent) do not poison TheaterAndAiRefs..cctor().
    internal static class GroundPathingRefs
    {
        public static readonly MethodInfo PathfindingAgentGetSteerpoint = Reflect.TryMethod(
            typeof(PathfindingAgent), nameof(PathfindingAgent.GetSteerpoint),
            new[] { typeof(GlobalPosition), typeof(Vector3), typeof(float), typeof(bool) });

        public static readonly MethodInfo GroundVehicleUpdateJobFields = Reflect.TryMethod(
            typeof(GroundVehicle), nameof(GroundVehicle.UpdateJobFields), Type.EmptyTypes);

        public static readonly MethodInfo GroundVehicleJobSettingsSetArgsUpdate = Reflect.TryMethod(
            typeof(NuclearOption.Jobs.GroundVehicleJobSettings),
            nameof(NuclearOption.Jobs.GroundVehicleJobSettings.SetArgs_Update),
            new[] { typeof(NuclearOption.Jobs.Ptr<NuclearOption.Jobs.JobSharedFields>) });

        public static readonly MethodInfo GroundVehicleJobSettingsFinishJob = Reflect.TryMethod(
            typeof(NuclearOption.Jobs.GroundVehicleJobSettings),
            nameof(NuclearOption.Jobs.GroundVehicleJobSettings.FinishJob),
            Type.EmptyTypes);

        public static readonly FieldInfo GroundVehicleCommandedDestination = Reflect.Field(
            typeof(GroundVehicle), "commandedDestination");

        public static readonly MethodInfo GroundVehicleApplyJobFields = Reflect.TryMethod(
            typeof(GroundVehicle), nameof(GroundVehicle.ApplyJobFields), Type.EmptyTypes);

        public static readonly MethodInfo GroundVehicleCheckObstacles = Reflect.TryMethod(
            typeof(GroundVehicle), "CheckObstacles", Type.EmptyTypes);

        public static readonly MethodInfo RoadPathfinderTryPathfind = Reflect.TryMethod(
            typeof(RoadPathfinder), nameof(RoadPathfinder.TryPathfind),
            new[]
            {
                typeof(RoadPathfinding.RoadNetwork), typeof(GlobalPosition), typeof(GlobalPosition),
                typeof(List<RoadPathfinding.Node>), typeof(RoadPathfinder.PathfindResult).MakeByRefType()
            });

        public static readonly MethodInfo GroundVehicleUpdateJobFieldsPathfinder = Reflect.TryMethod(
            typeof(GroundVehicle), nameof(GroundVehicle.UpdateJobFields_Pathfinder), Type.EmptyTypes);

        public static readonly MethodInfo GroundVehicleUpdateJobFieldsObstacles = Reflect.TryMethod(
            typeof(GroundVehicle), nameof(GroundVehicle.UpdateJobFields_Obstacles), Type.EmptyTypes);

        public static readonly MethodInfo GroundVehicleUpdateObstacles = Reflect.TryMethod(
            typeof(GroundVehicle), "UpdateObstacles", Type.EmptyTypes);

        public static readonly FieldInfo GroundVehicleNetworkStationary = Reflect.Field(
            typeof(GroundVehicle), "networkStationary");

        public static readonly FieldInfo GroundVehicleHoldPosition = Reflect.Field(
            typeof(GroundVehicle), "holdPosition");

        public static readonly FieldInfo GroundVehicleDestination = Reflect.Field(
            typeof(GroundVehicle), "destination");

        public static readonly FieldInfo PathfindingAgentLastWaterCheck = Reflect.Field(
            typeof(PathfindingAgent), "lastWaterCheck");

        public static readonly FieldInfo PathfindingAgentWaypoints = Reflect.Field(
            typeof(PathfindingAgent), "waypoints");

        public static readonly FieldInfo PathfindingAgentNodes = Reflect.Field(
            typeof(PathfindingAgent), "nodes");

        public static readonly FieldInfo GroundVehicleWheels = Reflect.Field(typeof(GroundVehicle), "wheels");

        public static readonly FieldInfo GroundVehicleTracks = Reflect.Field(typeof(GroundVehicle), "tracks");

        public static readonly FieldInfo GroundVehicleSpringRate = Reflect.Field(typeof(GroundVehicle), "springRate");

        public static readonly FieldInfo GroundVehicleDampingRate = Reflect.Field(typeof(GroundVehicle), "dampingRate");

        public static readonly FieldInfo GroundVehicleSuspensionTravel = Reflect.Field(typeof(GroundVehicle), "suspensionTravel");

        public static readonly FieldInfo GroundVehicleTopSpeedOnroad = Reflect.Field(typeof(GroundVehicle), "topSpeedOnroad");

        public static readonly FieldInfo GroundVehicleTopSpeedOffroad = Reflect.Field(typeof(GroundVehicle), "topSpeedOffroad");
    }

    // Isolated from TheaterAndAiRefs for the same CoreCLR offline probe safety as GroundPathingRefs.
    internal static class LobotomyRefs
    {
        // NetworkTransform server cadence LOD (explicitly qualified against Mirage.NetworkTransformBase)
        public static readonly MethodInfo NetworkTransformTimeToUpdate = Reflect.TryMethod(
            typeof(NuclearOption.NetworkTransforms.NetworkTransformBase),
            nameof(NuclearOption.NetworkTransforms.NetworkTransformBase.TimeToUpdate),
            new[] { typeof(double) });

        public static readonly FieldInfo NetworkTransformNextUpdate = Reflect.Field(
            typeof(NuclearOption.NetworkTransforms.NetworkTransformBase), "nextUpdate");

        // Sensor, turret cone-scan, and vanilla dead ThreatTracker loop
        public static readonly MethodInfo TargetDetectorVisualCheck = Reflect.TryMethod(
            typeof(TargetDetector), "VisualCheck", Type.EmptyTypes);

        public static readonly FieldInfo TargetDetectorActivated = Reflect.Field(
            typeof(TargetDetector), "activated");

        public static readonly MethodInfo TurretFireSupportTargetSearch = Reflect.TryMethod(
            typeof(Turret), "FireSupportTargetSearch", Type.EmptyTypes);

        public static readonly FieldInfo TurretLastTargetAssessment = Reflect.Field(
            typeof(Turret), "lastTargetAssessment");

        public static readonly MethodInfo ThreatTrackerCheckThreats = Reflect.TryMethod(
            typeof(ThreatTracker), nameof(ThreatTracker.CheckThreats), Type.EmptyTypes);

        // AI Aircraft simple-physics bubble & FactionHQ auto-deploy intercept
        public static readonly MethodInfo AircraftCheckRadarAlt = Reflect.TryMethod(
            typeof(Aircraft), nameof(Aircraft.CheckRadarAlt), Type.EmptyTypes);

        public static readonly MethodInfo AircraftSetPhysicsMode = Reflect.TryMethod(
            typeof(Aircraft), nameof(Aircraft.SetPhysicsMode), new[] { typeof(bool) });

        public static readonly FieldInfo AircraftSimplePhysics = Reflect.Field(
            typeof(Aircraft), "simplePhysics");

        public static readonly FieldInfo AircraftPlayerRef = Reflect.Field(
            typeof(Aircraft), "playerRef");

        public static readonly MethodInfo FactionHqDeployAiAircraft = Reflect.TryMethod(
            typeof(FactionHQ), "DeployAIAircraft", Type.EmptyTypes);

        // Shared PilotBaseState fields (consolidated on base class instead of duplicating on subclasses)
        public static readonly FieldInfo PilotBaseStateAircraft = Reflect.Field(
            typeof(PilotBaseState), "aircraft");

        public static readonly FieldInfo PilotBaseStateDestination = Reflect.Field(
            typeof(PilotBaseState), "destination");

        public static readonly FieldInfo PilotBaseStateMissileWarning = Reflect.Field(
            typeof(PilotBaseState), "missileWarningSystem");

        public static readonly FieldInfo PilotBaseStateFuelChecker = Reflect.Field(
            typeof(PilotBaseState), "fuelChecker");

        public static readonly Type PilotBaseStateFuelCheckerType = AccessTools.Inner(
            typeof(PilotBaseState), "FuelChecker");

        public static readonly MethodInfo FuelCheckerHasEnoughFuel = Reflect.TryMethod(
            PilotBaseStateFuelCheckerType, "HasEnoughFuel", Type.EmptyTypes);

        public static readonly MethodInfo PilotBaseStateFindNearestAirbase = Reflect.TryMethod(
            typeof(PilotBaseState), "FindNearestAirbase", Type.EmptyTypes);

        public static readonly MethodInfo AiPilotCombatChooseEvadeMode = Reflect.TryMethod(
            typeof(AIPilotCombatModes), "ChooseEvadeMode", Type.EmptyTypes);

        // Fixed-wing AIPilotCombatModes hooks
        public static readonly MethodInfo AiPilotCombatOn10s = Reflect.TryMethod(
            typeof(AIPilotCombatModes), "AIPilotCombatState_On10sInterval", Type.EmptyTypes);

        public static readonly MethodInfo AiPilotCombatOn5s = Reflect.TryMethod(
            typeof(AIPilotCombatModes), "AIPilotCombatState_On5sInterval", Type.EmptyTypes);

        public static readonly MethodInfo AiPilotCombatOn1s = Reflect.TryMethod(
            typeof(AIPilotCombatModes), "AIPilotCombatState_On1sInterval", Type.EmptyTypes);

        public static readonly MethodInfo AiPilotCombatFixedUpdate = Reflect.TryMethod(
            typeof(AIPilotCombatModes), nameof(AIPilotCombatModes.FixedUpdateState), new[] { typeof(Pilot) });

        public static readonly MethodInfo AiPilotCombatAssessHqTargets = Reflect.TryMethod(
            typeof(AIPilotCombatModes), "AssessHQTargets", Type.EmptyTypes);

        public static readonly MethodInfo AiPilotCombatEjectionCheck = Reflect.TryMethod(
            typeof(AIPilotCombatModes), "EjectionCheck", Type.EmptyTypes);

        public static readonly FieldInfo AiPilotCombatCurrentTarget = Reflect.Field(
            typeof(AIPilotCombatModes), "currentTarget");

        public static readonly FieldInfo AiPilotCombatTargetHeight = Reflect.Field(
            typeof(AIPilotCombatModes), "targetHeight");

        public static readonly FieldInfo AiPilotCombatMissileAlerts = Reflect.Field(
            typeof(AIPilotCombatModes), "missileAlerts");

        // Rotary AIHeloCombatState hooks
        public static readonly MethodInfo AiHeloCombatOn10s = Reflect.TryMethod(
            typeof(AIHeloCombatState), "AIHeloCombatState_On10sInterval", Type.EmptyTypes);

        public static readonly MethodInfo AiHeloCombatOn5s = Reflect.TryMethod(
            typeof(AIHeloCombatState), "AIHeloCombatState_On5sInterval", Type.EmptyTypes);

        public static readonly MethodInfo AiHeloCombatOn1s = Reflect.TryMethod(
            typeof(AIHeloCombatState), "AIHeloCombatState_On1sInterval", Type.EmptyTypes);

        public static readonly MethodInfo AiHeloCombatFixedUpdate = Reflect.TryMethod(
            typeof(AIHeloCombatState), nameof(AIHeloCombatState.FixedUpdateState), new[] { typeof(Pilot) });

        public static readonly MethodInfo AiHeloCombatAssessHqTargets = Reflect.TryMethod(
            typeof(AIHeloCombatState), "AssessHQTargets", Type.EmptyTypes);

        public static readonly MethodInfo AiHeloCombatEjectionCheck = Reflect.TryMethod(
            typeof(AIHeloCombatState), "EjectionCheck", Type.EmptyTypes);

        public static readonly FieldInfo AiHeloCombatCurrentTarget = Reflect.Field(
            typeof(AIHeloCombatState), "currentTarget");

        public static readonly FieldInfo AiHeloCombatDesiredHeight = Reflect.Field(
            typeof(AIHeloCombatState), "desiredHeight");

        public static readonly FieldInfo AiHeloCombatTargetVel = Reflect.Field(
            typeof(AIHeloCombatState), "targetVel");

        public static readonly MethodInfo AutopilotHeloAutoAim = Reflect.TryMethod(
            typeof(AutopilotHelo), nameof(AutopilotHelo.AutoAim),
            new[] { typeof(GlobalPosition), typeof(float), typeof(Vector3), typeof(Vector3), typeof(bool) });

        /// <summary>FixedUpdateState of the airborne AI pilot states that only fly somewhere.</summary>
        public static readonly MethodInfo[] AiFlightStates =
        {
            AiHeloCombatFixedUpdate, FlightState(typeof(AIHeloTransportState)), FlightState(typeof(AIHeloLandingState)),
            FlightState(typeof(AIPilotTransportState)), FlightState(typeof(AIPilotLandingState)), FlightState(typeof(AIPilotShortLandingState))
        };

        private static MethodInfo FlightState(Type state) =>
            Reflect.TryMethod(state, nameof(PilotBaseState.FixedUpdateState), new[] { typeof(Pilot) });
    }

    internal static class UiRefs
    {
        public static readonly MethodInfo CombatHudDisplayCountermeasureAmmo = Reflect.TryMethod(
            typeof(CombatHUD), nameof(CombatHUD.DisplayCountermeasureAmmo));

        public static readonly FieldInfo CombatHudCountermeasureName = Reflect.Field(
            typeof(CombatHUD), "countermeasureName");

        public static readonly FieldInfo CombatHudCountermeasureAmmo = Reflect.Field(
            typeof(CombatHUD), "countermeasureAmmo");

        public static readonly MethodInfo CombatHudTargetSelect = Reflect.TryMethod(
            typeof(CombatHUD), "TargetSelect", new[] { typeof(bool) });

        public static readonly FieldInfo CombatHudDrawUnitMarkers = Reflect.Field(
            typeof(CombatHUD), "_drawUnitMarkers");

        public static readonly MethodInfo StatusDisplayInitialize = Reflect.TryMethod(
            typeof(StatusDisplay), nameof(StatusDisplay.Initialize), new[] { typeof(Aircraft) });

        public static readonly MethodInfo StatusDisplayOnReportDamage = Reflect.TryMethod(
            typeof(StatusDisplay), "StatusDisplay_OnReportDamage");

        public static readonly MethodInfo MapIconUpdateColor = Reflect.TryMethod(
            typeof(MapIcon), nameof(MapIcon.UpdateColor));

        public static readonly MethodInfo UnitMapIconUpdateColor = AccessTools.DeclaredMethod(
            typeof(UnitMapIcon), nameof(UnitMapIcon.UpdateColor), Type.EmptyTypes);

        public static readonly MethodInfo UnitMapIconSetIcon = Reflect.TryMethod(
            typeof(UnitMapIcon), nameof(UnitMapIcon.SetIcon));

        public static readonly MethodInfo UnitMapIconUpdateIcon = Reflect.TryMethod(
            typeof(UnitMapIcon), nameof(UnitMapIcon.UpdateIcon));

        public static readonly MethodInfo AircraftActionsReportText = Reflect.TryMethod(
            typeof(AircraftActionsReport), "ReportText");

        public static readonly MethodInfo GridLabelsUpdateMinorGridLabels = Reflect.TryMethod(
            typeof(GridLabels), "UpdateMinorGridLabels");

        public static readonly MethodInfo GridLabelsOnMapChanged = Reflect.TryMethod(
            typeof(GridLabels), nameof(GridLabels.GridLabels_OnMapChanged));

        public static readonly MethodInfo DynamicMapJumpCameraTo = Reflect.TryMethod(
            typeof(DynamicMap), "JumpCameraTo", new[] { typeof(GlobalPosition) });

        public static readonly MethodInfo AirbaseMapIconClickIcon = Reflect.TryMethod(
            typeof(AirbaseMapIcon), nameof(AirbaseMapIcon.ClickIcon), new[] { typeof(MapIcon.ClickSource) });
    }

    // Non-public 0.35 members used by direct ground/naval/emplacement/aircraft unit possession.
    // Reuses existing GroundRefs, GroundPathingRefs, AircraftRefs, TheaterAndAiRefs, and UiRefs without duplication.
    internal static class UnitControlRefs
    {
        // GroundVehicle & sidecar ground AI internals
        public static readonly FieldInfo GroundVehicleAnchored = Reflect.Field(typeof(GroundVehicle), "anchored");
        public static readonly FieldInfo GroundVehicleResetStationary = Reflect.Field(typeof(GroundVehicle), "resetStationary");
        public static readonly FieldInfo GroundVehicleCommandedDestination = Reflect.Field(typeof(GroundVehicle), "commandedDestination");
        public static readonly FieldInfo GroundVehicleNavigateToObjectives = Reflect.Field(typeof(GroundVehicle), "navigateToObjectives");
        public static readonly FieldInfo GroundVehicleHoldAtPlayerDestination = Reflect.Field(typeof(GroundVehicle), "holdAtPlayerCommandedDestination");
        public static readonly MethodInfo GroundVehicleDeployParts = Reflect.TryMethod(typeof(GroundVehicle), "DeployParts", new[] { typeof(bool) });

        public static readonly Type MobileArtilleryAiStateType = AccessTools.Inner(typeof(MobileArtilleryAI), "AIState");
        public static readonly FieldInfo MobileArtilleryCurrentState = Reflect.Field(typeof(MobileArtilleryAI), "currentState");
        public static readonly FieldInfo MobileArtilleryVehicle = Reflect.Field(typeof(MobileArtilleryAI), "vehicle");
        public static readonly MethodInfo MobileArtilleryTargetSearch = Reflect.TryMethod(typeof(MobileArtilleryAI), "TargetSearch", Type.EmptyTypes);
        public static readonly MethodInfo MobileArtilleryDriveToDestination = Reflect.TryMethod(typeof(MobileArtilleryAI), "DriveToDestination", Type.EmptyTypes);
        public static readonly MethodInfo MobileArtilleryAttack = Reflect.TryMethod(typeof(MobileArtilleryAI), "Attack", Type.EmptyTypes);

        public static readonly FieldInfo RearmVehicleAiVehicle = Reflect.Field(typeof(RearmVehicleAI), "vehicle");
        public static readonly MethodInfo RearmVehicleAiDriveMission = Reflect.TryMethod(typeof(RearmVehicleAI), "DriveRearmMission", Type.EmptyTypes);

        public static readonly FieldInfo WreckCollectorAttachedUnit = Reflect.Field(typeof(WreckCollector), "attachedUnit");
        public static readonly MethodInfo WreckCollectorFindWreck = Reflect.TryMethod(typeof(WreckCollector), "FindWreck", Type.EmptyTypes);
        public static readonly MethodInfo WreckCollectorFindDepot = Reflect.TryMethod(typeof(WreckCollector), "FindDepot", Type.EmptyTypes);

        public static readonly FieldInfo UnitCommandTarget = Reflect.Field(typeof(UnitCommand), "target");

        // Naval ShipAI & AssaultCarrierAI internals
        public static readonly FieldInfo ShipAiShip = Reflect.Field(typeof(ShipAI), "ship");
        public static readonly FieldInfo ShipAiInputs = Reflect.Field(typeof(ShipAI), "inputs");
        public static readonly MethodInfo ShipAiSteer = Reflect.TryMethod(typeof(ShipAI), "Steer", Type.EmptyTypes);
        public static readonly MethodInfo ShipAiDelayedUpdate = Reflect.TryMethod(typeof(ShipAI), "ShipAI_DelayedUpdate", Type.EmptyTypes);
        public static readonly MethodInfo ShipAiUpdateUnitGroupState = Reflect.TryMethod(typeof(ShipAI), "UpdateUnitGroupState", Type.EmptyTypes);

        public static readonly FieldInfo AssaultCarrierAiUnitStorage = Reflect.Field(typeof(AssaultCarrierAI), "unitStorage");
        public static readonly MethodInfo AssaultCarrierAiUpdate = Reflect.TryMethod(typeof(AssaultCarrierAI), "Update", Type.EmptyTypes);
        public static readonly MethodInfo AssaultCarrierAiChooseDestination = Reflect.TryMethod(typeof(AssaultCarrierAI), "ChooseDestination", Type.EmptyTypes);
        public static readonly MethodInfo AssaultCarrierAiDeployCargo = Reflect.TryMethod(typeof(AssaultCarrierAI), "DeployCargo", Type.EmptyTypes);

        // Turret, FireControl, Radar & Unit combat internals
        public static readonly FieldInfo TurretManual = Reflect.Field(typeof(Turret), "manual");
        public static readonly FieldInfo TurretReady = Reflect.Field(typeof(Turret), "ready");
        public static readonly FieldInfo TurretOnTarget = Reflect.Field(typeof(Turret), "onTarget");
        public static readonly FieldInfo TurretStowed = Reflect.Field(typeof(Turret), "stowed");
        public static readonly FieldInfo TurretOnlyDefensive = Reflect.Field(typeof(Turret), "onlyDefensive");
        public static readonly FieldInfo TurretFiresWithoutAiming = Reflect.Field(typeof(Turret), "firesWithoutAiming");
        public static readonly FieldInfo TurretAimSafetyWeapon = Reflect.Field(typeof(Turret), "aimSafetyWeapon");
        public static readonly FieldInfo TurretFiringCones = Reflect.Field(typeof(Turret), "firingCones");
        public static readonly FieldInfo TurretAimSolver = Reflect.Field(typeof(Turret), "aimSolver");
        public static readonly FieldInfo TurretAircraft = Reflect.Field(typeof(Turret), "aircraft");
        public static readonly FieldInfo TurretManualVector = Reflect.Field(typeof(Turret), "manualVector");
        public static readonly FieldInfo TurretTarget = Reflect.Field(typeof(Turret), "target");
        public static readonly FieldInfo TurretCurrentWeaponStation = Reflect.Field(typeof(Turret), "currentWeaponStation");
        public static readonly MethodInfo TurretSearchForRadar = Reflect.TryMethod(typeof(Turret), "SearchForRadar", Type.EmptyTypes);
        public static readonly MethodInfo TurretDatalinkTargetSearch = Reflect.TryMethod(typeof(Turret), "DatalinkTargetSearch", Type.EmptyTypes);

        public static readonly FieldInfo FireControlAttachedUnit = Reflect.Field(typeof(FireControl), "attachedUnit");
        public static readonly FieldInfo FireControlQueuedAttacks = Reflect.Field(typeof(FireControl), "queuedAttacks");
        public static readonly MethodInfo FireControlHqTargetAssessment = Reflect.TryMethod(typeof(FireControl), "HQTargetAssessment", Type.EmptyTypes);
        public static readonly MethodInfo FireControlDistributeTurretTargets = Reflect.TryMethod(typeof(FireControl), "DistributeTurretTargets", Type.EmptyTypes);
        public static readonly MethodInfo FireControlStrategicTargetCheck = Reflect.TryMethod(typeof(FireControl), "StrategicTargetCheck", Type.EmptyTypes);
        public static readonly MethodInfo FireControlPlanSalvo = Reflect.TryMethod(typeof(FireControl), "PlanSalvo", Type.EmptyTypes);
        public static readonly MethodInfo FireControlLaunchSalvo = Reflect.TryMethod(typeof(FireControl), "LaunchSalvo", Type.EmptyTypes);
        public static readonly MethodInfo FireControlRegisterRadar = Reflect.TryMethod(typeof(FireControl), "RegisterRadar", new[] { typeof(Radar) });

        public static readonly FieldInfo RadarGuidedMissiles = Reflect.Field(typeof(Radar), "guidedMissiles");

        public static readonly MethodInfo UnitHitOnPhysicsFrame = Reflect.TryMethod(
            typeof(Unit), "HitOnPhysicsFrame",
            new[] { typeof(Unit), typeof(Vector3), typeof(Vector3), typeof(byte) });

        // Camera, HUD, Map, Radial & Player/Pilot internals
        public static readonly MethodInfo CameraStateManagerLateUpdate = Reflect.TryMethod(typeof(CameraStateManager), "LateUpdate", Type.EmptyTypes);
        public static readonly MethodInfo CameraStateManagerOnFollowingUnitDisabled = Reflect.TryMethod(
            typeof(CameraStateManager), "Cam_OnFollowingUnitDisabled", new[] { typeof(Unit) });

        public static readonly MethodInfo CameraOrbitStateAnyMoveInput = Reflect.TryMethod(typeof(CameraOrbitState), "AnyMoveInput", Type.EmptyTypes);
        public static readonly MethodInfo CameraChaseStateAnyMoveInput = Reflect.TryMethod(typeof(CameraChaseState), "AnyMoveInput", Type.EmptyTypes);
        public static readonly MethodInfo CameraOrbitStateInputs = Reflect.TryMethod(
            typeof(CameraOrbitState), "Inputs", new[] { typeof(CameraStateManager) });
        public static readonly FieldInfo CameraOrbitStatePanView = Reflect.Field(typeof(CameraOrbitState), "panView");
        public static readonly FieldInfo CameraOrbitStateTiltView = Reflect.Field(typeof(CameraOrbitState), "tiltView");

        public static readonly MethodInfo CombatHudLateUpdate = Reflect.TryMethod(typeof(CombatHUD), "LateUpdate", Type.EmptyTypes);
        public static readonly FieldInfo CombatHudTargetList = Reflect.Field(typeof(CombatHUD), "targetList");
        public static readonly FieldInfo CombatHudTopRightPanel = Reflect.Field(typeof(CombatHUD), "topRightPanel");
        public static readonly FieldInfo CombatHudWeaponStatus = Reflect.Field(typeof(CombatHUD), "weaponStatus");
        public static readonly FieldInfo CombatHudThreatList = Reflect.Field(typeof(CombatHUD), "threatList");
        public static readonly FieldInfo CombatHudTargetText = Reflect.Field(typeof(CombatHUD), "targetText");
        public static readonly FieldInfo CombatHudTargetInfo = Reflect.Field(typeof(CombatHUD), "targetInfo");

        public static readonly MethodInfo ExtraUiInputUpdate = Reflect.TryMethod(typeof(ExtraUiInput), "Update", Type.EmptyTypes);
        public static readonly FieldInfo HudUnitMarkerHidden = Reflect.Field(typeof(HUDUnitMarker), "hidden");

        public static readonly MethodInfo DynamicMapCenterMinimizedMap = Reflect.TryMethod(typeof(DynamicMap), "CenterMinimizedMap", Type.EmptyTypes);
        public static readonly MethodInfo DynamicMapMapControls = Reflect.TryMethod(typeof(DynamicMap), "MapControls", Type.EmptyTypes);
        public static readonly MethodInfo DynamicMapShouldShowAirbase = Reflect.TryMethod(typeof(DynamicMap), "ShouldShowAirbase", Type.EmptyTypes);
        public static readonly FieldInfo DynamicMapIconLookup = Reflect.Field(typeof(DynamicMap), "iconLookup");

        public static readonly MethodInfo RadialMenuMainSetupMain = Reflect.TryMethod(typeof(RadialMenuMain), "SetupMain", Type.EmptyTypes);
        public static readonly MethodInfo RadialMenuMainUpdate = Reflect.TryMethod(typeof(RadialMenuMain), "Update", Type.EmptyTypes);

        public static readonly MethodInfo PilotPlayerStatePlayerControls = Reflect.TryMethod(typeof(PilotPlayerState), "PlayerControls", Type.EmptyTypes);
        public static readonly MethodInfo PlayerRemoveAircraftAuthority = Reflect.TryMethod(
            typeof(NuclearOption.Networking.Player), "RemoveAircraftAuthority", new[] { typeof(Aircraft) });

        public static readonly FieldInfo GameplayUiSelectAirbasePanel = Reflect.Field(typeof(GameplayUI), "selectAirbasePanel");
        public static readonly FieldInfo GameplayUiSpectatorPanel = Reflect.Field(typeof(GameplayUI), "spectatorPanel");

        public static readonly MethodInfo UnitDebugOnFollowingUnitSet = Reflect.TryMethod(typeof(UnitDebug), "UnitDebug_OnFollowingUnitSet", new[] { typeof(Unit) });
        public static readonly MethodInfo UnitDebugUpdate = Reflect.TryMethod(typeof(UnitDebug), "Update", Type.EmptyTypes);
        public static readonly FieldInfo UnitDebugMainPanel = Reflect.Field(typeof(UnitDebug), "mainPanel");
        public static readonly FieldInfo UnitDebugWeaponStationsPanel = Reflect.Field(typeof(UnitDebug), "weaponStationsPanel");
        public static readonly FieldInfo UnitDebugLookAtPanel = Reflect.Field(typeof(UnitDebug), "lookAtPanel");
    }

    internal static class EditorRefs
    {
        public static readonly Type EditorCursorType = AccessTools.TypeByName(
            "NuclearOption.MissionEditorScripts.EditorCursor");

        public static readonly MethodInfo EditorCursorSetUnitColor = Reflect.TryMethod(
            EditorCursorType, "SetUnitColor");
    }

    // Member access by name for ContentPack fix-ups: the type and member names come from the pack manifest, not from code.
    internal static class ContentRefs
    {
        private const BindingFlags Declared =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        public static Type TypeByName(string assemblyQualifiedName) =>
            string.IsNullOrEmpty(assemblyQualifiedName) ? null : Type.GetType(assemblyQualifiedName, false);

        public static bool TryGet(object target, string name, out object value)
        {
            value = null;
            if (target == null || string.IsNullOrEmpty(name)) return false;
            for (Type type = target.GetType(); type != null; type = type.BaseType)
            {
                FieldInfo field = type.GetField(name, Declared);
                if (field != null) { value = field.GetValue(target); return true; }
                PropertyInfo property = type.GetProperty(name, Declared);
                if (property != null && property.CanRead) { value = property.GetValue(target); return true; }
            }
            return false;
        }

        public static bool TrySet(object target, string name, object value)
        {
            if (target == null || string.IsNullOrEmpty(name)) return false;
            for (Type type = target.GetType(); type != null; type = type.BaseType)
            {
                FieldInfo field = type.GetField(name, Declared);
                if (field != null) { field.SetValue(target, value); return true; }
                PropertyInfo property = type.GetProperty(name, Declared);
                if (property != null && property.CanWrite) { property.SetValue(target, value); return true; }
            }
            return false;
        }
    }

    public static MethodInfo FindMethodByPrefix(Type type, string prefix)
    {
        if (type == null || string.IsNullOrEmpty(prefix)) return null;
        return AccessTools.FirstMethod(type, method => method.Name.StartsWith(prefix, StringComparison.Ordinal));
    }

    public static MethodInfo FindExplicitMethod(Type type, string suffix)
    {
        if (type == null || string.IsNullOrEmpty(suffix)) return null;
        foreach (MethodInfo candidate in type.GetMethods(BindingFlags.Instance | BindingFlags.NonPublic))
        {
            if (candidate.Name.EndsWith(suffix, StringComparison.Ordinal))
                return candidate;
        }
        return null;
    }

    public static void ValidateStartup()
    {
        if (startupValidated) return;
        startupValidated = true;

        var missing = new List<string>();
        Check(BepInExRefs.ConfigFileOrphanedEntries, "ConfigFile.OrphanedEntries", missing);
        Check(BepInExRefs.ConfigEntryDescription, "ConfigEntryBase.<Description>k__BackingField", missing);

        Check(MirageRefs.NetworkIdentitySceneId, "NetworkIdentity._sceneId", missing);
        CheckFieldType(MirageRefs.NetworkIdentityHasSpawned, typeof(bool), "NetworkIdentity._hasSpawned", missing);
        Check(MirageRefs.ClientObjectManagerGetSpawnHandler, "ClientObjectManager.GetSpawnHandler", missing);

        if (!Application.isBatchMode)
        {
            Check(UrpRefs.CameraDataCachedVolumeStacks, "UniversalAdditionalCameraData.s_CachedVolumeStacks", missing);
            Check(UrpRefs.VolumeManagerDefaultStack, "VolumeManager.m_DefaultStack", missing);
        }

        CheckReturnType(NativeCore.MapLoaderLoad, typeof(UniTask<MapLoader.LoadResult>), "MapLoader.Load", missing);
        Check(NativeCore.MessageManagerRpcKillMessage, "MessageManager.UserCode_RpcKillMessage_*", missing);
        Check(NativeCore.UnitReportKilled, "Unit.ReportKilled", missing);
        Check(NativeCore.UnitHasIRSignature, "Unit.HasIRSignature", missing);
        Check(NativeCore.UnitGetCaptureStrength, "Unit.get_CaptureStrength", missing);
        Check(NativeCore.MissileMotorType, "Missile.Motor", missing);
        Check(NativeCore.MissileMotorBurnout, "Missile.Motor.Burnout", missing);
        Check(NativeCore.MissileMotorParticleSystems, "Missile.Motor.particleSystems", missing);
        Check(NativeCore.MissileMotorTrailEmitters, "Missile.Motor.trailEmitters", missing);
        Check(NativeCore.MissileMotorAudioSources, "Missile.Motor.audioSources", missing);
        CheckFieldType(NativeCore.MissileMotorActivated, typeof(bool), "Missile.Motor.activated", missing);
        CheckFieldType(NativeCore.MissileMotorDelayTimer, typeof(float), "Missile.Motor.delayTimer", missing);
        CheckFieldType(NativeCore.MissileMotorBurnTime, typeof(float), "Missile.Motor.burnTime", missing);
        Check(NativeCore.MissileMotorActivate, "Missile.Motor.Activate", missing);
        Check(NativeCore.MissileMotors, "Missile.motors", missing);
        Check(NativeCore.MissileRpcDetonate, "Missile.UserCode_RpcDetonate_*", missing);
        Check(NativeCore.MissileStartMissile, "Missile.StartMissile", missing);
        Check(NativeCore.MissileOnStartClient, "Missile.OnStartClient", missing);
        Check(NativeCore.MissileLocalStart, "Missile.LocalStart", missing);
        Check(NativeCore.MissileFixedUpdate, "Missile.FixedUpdate", missing);
        Check(NativeCore.MissileInterceptPriority, "Missile.InterceptPriority", missing);
        Check(NativeCore.MissileArm, "Missile.Arm", missing);
        Check(NativeCore.MissileSteering, "Missile.Steering", missing);
        CheckFieldType(NativeCore.MissileInputs, typeof(Vector3), "Missile.inputs", missing);
        CheckFieldType(NativeCore.MissileLocalAngularVel, typeof(Vector3), "Missile.localAngularVel", missing);
        Check(NativeCore.MissileDetonate, "Missile.Detonate", missing);
        Check(NativeCore.PathfindingAgentPathfind, "PathfindingAgent.Pathfind", missing);
        Check(NativeCore.GroundVehiclePathfinder, "GroundVehicle.pathfinder", missing);
        Check(NativeCore.PathfindingAgentUnit, "PathfindingAgent.unit", missing);
        Check(NativeCore.MissileSeekerField, "Missile.seeker", missing);
        CheckFieldType(NativeCore.IrSeekerDazzleAmount, typeof(float), "IRSeeker.dazzleAmount", missing);
        Check(NativeCore.IrSeekerIRTarget, "IRSeeker.IRTarget", missing);
        Check(NativeCore.IrSeekerLoseLock, "IRSeeker.LoseLock", missing);
        Check(NativeCore.MissileNetworkTransformApplySnapshot, "MissileNetworkTransform.ApplySnapshot", missing);
        CheckFieldType(NativeCore.ThreatListMissileAlarmAlertClip, typeof(AudioClip), "ThreatList.MissileAlarm.alertClip", missing);
        Check(NativeCore.ThreatListOnMissileWarning, "ThreatList.ThreatList_OnMissileWarning", missing);
        Check(NativeCore.NavLightToggle, "NavLights.NavLight.Toggle", missing);
        Check(NativeCore.NavLightsList, "NavLights.navLights", missing);
        CheckFieldType(NativeCore.NavLightPart, typeof(UnitPart), "NavLights.NavLight.part", missing);
        CheckFieldType(NativeCore.NavLightRenderer, typeof(Renderer), "NavLights.NavLight.renderer", missing);
        Check(NativeCore.SoundManagerPlayInterfaceOneShot, "SoundManager.PlayInterfaceOneShot", missing);
        Check(NativeCore.SoundManagerPlayInterface, "SoundManager.PlayInterface", missing);
        Check(NativeCore.SoundManagerPlayMenuOneShot, "SoundManager.PlayMenuOneShot", missing);
        Check(NativeCore.SoundManagerPlayMenu, "SoundManager.PlayMenu", missing);
        Check(NativeCore.BulletTrajectoryTrace, "BulletSim.Bullet.TrajectoryTrace", missing);
        Check(NativeCore.BulletSimAddBullet, "BulletSim.AddBullet", missing);
        Check(NativeCore.GroundVehicleUnitDisabled, "GroundVehicle.UnitDisabled", missing);
        Check(NativeCore.ShipUnitDisabled, "Ship.UnitDisabled", missing);
        Check(NativeCore.MapBuildingDestruct, "MapBuilding.Destruct", missing);
        Check(NativeCore.MapBuildingSpawnDestroyedPrefab, "MapBuilding.SpawnDestroyedPrefab", missing);
        Check(NativeCore.MapBuildingTakeShockwave, "MapBuilding.TakeShockwave", missing);
        Check(NativeCore.MapBuildingTakeDamage, "MapBuilding.TakeDamage", missing);
        Check(NativeCore.MapBuildingSetOnStartClient, "MapBuildingSet.OnStartClient", missing);
        Check(NativeCore.MapBuildingSetCmdDestroyBuilding, "MapBuildingSet.UserCode_CmdDestroyBuilding_*", missing);
        Check(NativeCore.UnitPartApplyDamage, "UnitPart.ApplyDamage", missing);
        Check(NativeCore.UnitPartSetLivery, "UnitPart.SetLivery", missing);
        Check(NativeCore.UnitPartTakeShockwave, "UnitPart.TakeShockwave", missing);
        Check(NativeCore.AeroPartOnInitialize, "AeroPart.AeroPart_OnInitialize", missing);
        CheckReturnType(NativeCore.AeroPartHasSimplePhysics, typeof(bool), "AeroPart.HasSimplePhysics", missing);
        Check(NativeCore.AeroPartOnParentDetach, "AeroPart.UnitPart_OnParentDetach", missing);
        Check(NativeCore.AeroPartTakeShockwave, "AeroPart.TakeShockwave", missing);
        Check(NativeCore.BuildingUnitDisabled, "Building.UnitDisabled", missing);
        Check(NativeCore.BuildingOnStartClient, "Building.OnStartClient", missing);
        Check(NativeCore.BuildingOnStartServer, "Building.OnStartServer", missing);
        Check(NativeCore.FactionHqAddSupplyUnit, "FactionHQ.AddSupplyUnit", missing);
        Check(NativeCore.FactionHqOnMissionLoad, "FactionHQ.OnMissionLoad", missing);
        Check(NativeCore.FactionHqRpcUpdateTrackingInfo, "FactionHQ.RpcUpdateTrackingInfo", missing);
        Check(NativeCore.NetworkManagerRegisterPrefabs, "NetworkManagerNuclearOption.RegisterPrefabs", missing);
        Check(NativeCore.DamageEffectsBlastFrag, "DamageEffects.BlastFrag", missing);
        Check(NativeCore.DamageEffectsFragTrace, "DamageEffects.FragTrace", missing);
        Check(NativeCore.BlastManagerAddBlast, "BlastManager.AddBlast", missing);
        Check(NativeCore.SpawnerSpawnUnit, "Spawner.SpawnUnit", missing);
        Check(NativeCore.FactoryProduce, "Factory.Produce", missing);
        Check(NativeCore.MountedTroopsFire, "MountedTroops.Fire", missing);
        Check(NativeCore.RearmerOnInitialize, "Rearmer.Rearmer_OnInitialize", missing);
        Check(NativeCore.RearmerOnUnitDisabled, "Rearmer.Rearmer_OnUnitDisabled", missing);
        Check(NativeCore.RearmerOnChangeFaction, "Rearmer.Rearmer_OnChangeFaction", missing);
        Check(NativeCore.UnitRpcRearm, "Unit.RpcRearm", missing);
        Check(NativeCore.UnitRearmReceived, "Unit.UserCode_RpcRearm_*", missing);
        Check(NativeCore.TargetDetectorDetectTarget, "TargetDetector.DetectTarget", missing);
        Check(NativeCore.RadarGetRadarRange, "Radar.GetRadarRange", missing);
        Check(NativeCore.UnitAwake, "Unit.Awake", missing);
        Check(NativeCore.UnitInitializeUnit, "Unit.InitializeUnit", missing);
        Check(NativeCore.AudioSourcePlay, "AudioSource.Play", missing);
        Check(NativeCore.AudioSourcePlayDelayed, "AudioSource.PlayDelayed", missing);
        Check(NativeCore.AudioSourcePlayOneShot, "AudioSource.PlayOneShot", missing);
        Check(NativeCore.UnitLineOfSight, "Unit.LineOfSight", missing);
        Check(NativeCore.RadarCanSeeRadarReturn, "Radar.CanSeeRadarReturn", missing);
        Check(NativeCore.MissileDetectCollisions, "Missile.DetectCollisions", missing);
        CheckReturnType(NativeCore.MissilePenetrateObject, typeof(bool), "Missile.PenetrateObject", missing);
        Check(NativeCore.OpticalSeekerOpticalCheck, "OpticalSeeker.OpticalCheck", missing);
        CheckReturnType(NativeCore.LaserSeekerTrackLaser, typeof(bool), "LaserSeeker.TrackLaser", missing);
        CheckReturnType(NativeCore.IrSeekerIRLockCheck, typeof(bool), "IRSeeker.IRLockCheck", missing);
        CheckFieldType(NativeCore.MushroomCloudYield, typeof(float), "MushroomCloud.yield", missing);
        CheckFieldType(NativeCore.MushroomCloudScaleAdjust, typeof(float), "MushroomCloud.scaleAdjust", missing);
        CheckFieldType(NativeCore.UnitPartArmorProperties, typeof(ArmorProperties), "UnitPart.armorProperties", missing);

        Check(AircraftRefs.AircraftRpcDamage, "Aircraft.UserCode_RpcDamage_*", missing);
        Check(AircraftRefs.AircraftRpcJettisonCanopy, "Aircraft.UserCode_RpcJettisonCanopy_*", missing);
        Check(AircraftRefs.AircraftUnitDisabled, "Aircraft.UnitDisabled", missing);
        Check(AircraftRefs.PilotOnInitialize, "Pilot.Pilot_OnInitialize", missing);
        Check(AircraftRefs.PilotDismountedOnStartClient, "PilotDismounted.OnStartClient", missing);
        Check(AircraftRefs.AircraftSetComplexPhysics, "Aircraft.SetComplexPhysics", missing);
        Check(AircraftRefs.AircraftUseFuel, "Aircraft.UseFuel", missing);
        Check(AircraftRefs.AircraftSetTurretVector, "Aircraft.SetTurretVector", missing);
        Check(AircraftRefs.AircraftSelectionMenuSpawnPreview, "AircraftSelectionMenu.SpawnPreview", missing);
        Check(AircraftRefs.AircraftSelectionMenuInitialize, "AircraftSelectionMenu.Initialize", missing);
        Check(AircraftRefs.AircraftSelectionMenuDisplayInfo, "AircraftSelectionMenu.DisplayInfo", missing);
        Check(AircraftRefs.CombatHudSetAircraft, "CombatHUD.SetAircraft", missing);
        Check(AircraftRefs.ControlsFilterFilter, "ControlsFilter.Filter", missing);
        Check(AircraftRefs.ControlsFilterFlyByWireType, "ControlsFilter.FlyByWire", missing);
        Check(AircraftRefs.ControlsFilterFlyByWireFilter, "ControlsFilter.FlyByWire.Filter", missing);
        Check(AircraftRefs.ControlsFilterToggleAutoHover, "ControlsFilter.ToggleAutoHover", missing);
        CheckFieldType(AircraftRefs.ControlsFilterAircraft, typeof(Aircraft), "ControlsFilter.aircraft", missing);
        Check(AircraftRefs.LandingGearBreakWheel, "LandingGear.BreakWheel", missing);
        Check(AircraftRefs.NozzleGaugeInitialize, "NozzleGauge.Initialize", missing);
        Check(AircraftRefs.NozzleGaugeRefresh, "NozzleGauge.Refresh", missing);
        CheckFieldType(AircraftRefs.NozzleGaugeSourceName, typeof(string), "NozzleGauge.sourceName", missing);
        Check(AircraftRefs.LoadoutSelectorAssignAircraft, "LoadoutSelector.AssignAircraft", missing);
        Check(AircraftRefs.LoadoutSelectorUpdateWeapons, "LoadoutSelector.UpdateWeapons", missing);
        Check(AircraftRefs.WeaponSelectorDropdownChanged, "WeaponSelector.DropdownChanged", missing);
        Check(AircraftRefs.WeaponManagerRegisterWeapon, "WeaponManager.RegisterWeapon", missing);
        Check(AircraftRefs.WeaponManagerSpawnWeapons, "WeaponManager.SpawnWeapons", missing);
        Check(AircraftRefs.WeaponStationRemoteFireSingle, "WeaponStation.RemoteFireSingle", missing);
        Check(AircraftRefs.WeaponStationLaunchMount, "WeaponStation.LaunchMount", missing);
        Check(AircraftRefs.WeaponStationFire, "WeaponStation.Fire", missing);
        Check(AircraftRefs.WeaponStationUpdateLastFired, "WeaponStation.UpdateLastFired", missing);
        Check(AircraftRefs.CountermeasureManagerRegister, "CountermeasureManager.RegisterCountermeasure", missing);
        Check(AircraftRefs.CountermeasureManagerDeregister, "CountermeasureManager.DeregisterCountermeasure", missing);
        Check(AircraftRefs.CountermeasureManagerRearm, "CountermeasureManager.Rearm", missing);
        Check(AircraftRefs.CountermeasureIndicatorRefresh, "CountermeasureIndicator.Refresh", missing);
        CheckFieldType(AircraftRefs.CountermeasureIndicatorAircraft, typeof(Aircraft), "CountermeasureIndicator.aircraft", missing);
        CheckFieldType(AircraftRefs.CountermeasureIndicatorCounterImage, typeof(Image), "CountermeasureIndicator.counterImage", missing);
        CheckFieldType(AircraftRefs.CountermeasureIndicatorCounterName, typeof(Text), "CountermeasureIndicator.counterName", missing);
        CheckFieldType(AircraftRefs.CountermeasureIndicatorCounterAmmo, typeof(Text), "CountermeasureIndicator.counterAmmo", missing);
        CheckFieldType(AircraftRefs.MountedMissileFired, typeof(bool), "MountedMissile.fired", missing);
        CheckFieldType(AircraftRefs.MountedMissileRailDirection, typeof(MountedMissile.RailDirection), "MountedMissile.railDirection", missing);
        CheckFieldType(AircraftRefs.MountedMissileRailVector, typeof(Vector3), "MountedMissile.railVector", missing);
        Check(AircraftRefs.MountedMissileRemoveFromHardpoint, "MountedMissile.RemoveFromHardpoint", missing);
        CheckReturnType(AircraftRefs.MountedMissileRailLaunch, typeof(UniTask), "MountedMissile.RailLaunch", missing);
        Check(AircraftRefs.GunFire, "Gun.Fire", missing);
        Check(AircraftRefs.LaserFire, "Laser.Fire", missing);
        Check(AircraftRefs.GunSpawnBullet, "Gun.SpawnBullet", missing);
        Check(AircraftRefs.GunFixedUpdate, "Gun.FixedUpdate", missing);
        Check(AircraftRefs.TurretAimTurretPos, "Turret.AimTurret(Vector3)", missing);
        Check(AircraftRefs.TurretAimTurretStation, "Turret.AimTurret(WeaponStation)", missing);
        Check(AircraftRefs.TurretSetTarget, "Turret.SetTarget", missing);
        Check(AircraftRefs.TurretAssessTargetPriority, "Turret.AssessTargetPriority", missing);
        Check(AircraftRefs.TurretFixedUpdate, "Turret.FixedUpdate", missing);
        Check(AircraftRefs.TurretChooseTarget, "Turret.ChooseTarget", missing);
        Check(AircraftRefs.MissileLauncherFire, "MissileLauncher.Fire", missing);
        Check(AircraftRefs.MissileLauncherMaxAmmo, "MissileLauncher.maxAmmo", missing);
        Check(AircraftRefs.HardpointSpawnMount, "Hardpoint.SpawnMount", missing);
        Check(AircraftRefs.AutopilotPlaneAutoAim, "AutopilotPlane.AutoAim", missing);
        Check(AircraftRefs.SarhSeekerTargetTransform, "SARHSeeker.targetTransform", missing);

        Check(AircraftRefs.SwivelDuctModeType, "SwivelDuctSystem.SwivelDuctMode", missing);
        CheckFieldType(AircraftRefs.SwivelMode, AircraftRefs.SwivelDuctModeType, "SwivelDuctSystem.swivelDuctMode", missing);
        Check(AircraftRefs.SwivelBearingType, "SwivelDuctSystem.Bearing", missing);
        Check(AircraftRefs.SwivelLiftFanType, "SwivelDuctSystem.LiftFan", missing);
        Check(AircraftRefs.SwivelMovingPanelType, "SwivelDuctSystem.MovingPanel", missing);
        Check(AircraftRefs.SwivelThrustDoorType, "SwivelDuctSystem.ThrustDoor", missing);
        Check(AircraftRefs.SwivelThrusterType, "SwivelDuctSystem.Thruster", missing);
        CheckFieldType(AircraftRefs.SwivelAircraft, typeof(Aircraft), "SwivelDuctSystem.aircraft", missing);
        Check(AircraftRefs.SwivelBearings, "SwivelDuctSystem.bearings", missing);
        Check(AircraftRefs.SwivelLiftFans, "SwivelDuctSystem.liftFans", missing);
        Check(AircraftRefs.SwivelMovingPanels, "SwivelDuctSystem.movingPanels", missing);
        Check(AircraftRefs.SwivelThrustDoors, "SwivelDuctSystem.thrustDoors", missing);
        Check(AircraftRefs.SwivelThrusters, "SwivelDuctSystem.thrusters", missing);
        CheckFieldType(AircraftRefs.SwivelMaxAirspeed, typeof(float), "SwivelDuctSystem.maxSwivelAirspeed", missing);
        CheckFieldType(AircraftRefs.SwivelSpeed, typeof(float), "SwivelDuctSystem.swivelSpeed", missing);
        CheckFieldType(AircraftRefs.SwivelThrustDoorSpeed, typeof(float), "SwivelDuctSystem.thrustDoorSpeed", missing);
        CheckFieldType(AircraftRefs.SwivelShortLandingSpeed, typeof(float), "SwivelDuctSystem.shortLandingSpeed", missing);
        CheckFieldType(AircraftRefs.SwivelShortTakeoffSpeed, typeof(float), "SwivelDuctSystem.shortTakeoffSpeed", missing);
        CheckFieldType(AircraftRefs.SwivelPosition, typeof(float), "SwivelDuctSystem.swivelPosition", missing);
        CheckFieldType(AircraftRefs.SwivelPositionPrev, typeof(float), "SwivelDuctSystem.swivelPositionPrev", missing);
        CheckFieldType(AircraftRefs.SwivelThrustDoorPosition, typeof(float), "SwivelDuctSystem.thrustDoorPosition", missing);
        Check(AircraftRefs.SwivelInputs, "SwivelDuctSystem.inputs", missing);
        Check(AircraftRefs.SwivelLocalSimFixedUpdate, "SwivelDuctSystem.LocalSimFixedUpdate", missing);
        Check(AircraftRefs.SwivelFixedUpdate, "SwivelDuctSystem.FixedUpdate", missing);

        CheckFieldType(AircraftRefs.BearingTransform, typeof(Transform), "SwivelDuctSystem.Bearing.transform", missing);
        CheckFieldType(AircraftRefs.BearingMinAngles, typeof(Vector3), "SwivelDuctSystem.Bearing.minAngles", missing);
        CheckFieldType(AircraftRefs.BearingMaxAngles, typeof(Vector3), "SwivelDuctSystem.Bearing.maxAngles", missing);
        CheckFieldType(AircraftRefs.BearingYawFactor, typeof(Vector3), "SwivelDuctSystem.Bearing.yawFactor", missing);
        CheckFieldType(AircraftRefs.BearingAdjustmentCurve, typeof(AnimationCurve), "SwivelDuctSystem.Bearing.adjustmentCurve", missing);
        CheckFieldType(AircraftRefs.BearingUseCurve, typeof(bool), "SwivelDuctSystem.Bearing.useCurve", missing);

        CheckFieldType(AircraftRefs.LiftFanPart, typeof(UnitPart), "SwivelDuctSystem.LiftFan.part", missing);
        CheckFieldType(AircraftRefs.LiftFanThrustTransform, typeof(Transform), "SwivelDuctSystem.LiftFan.thrustTransform", missing);
        CheckFieldType(AircraftRefs.LiftFanNozzleThrustTransform, typeof(Transform), "SwivelDuctSystem.LiftFan.nozzleThrustTransform", missing);
        CheckFieldType(AircraftRefs.LiftFanBladeTransform, typeof(Transform), "SwivelDuctSystem.LiftFan.bladeTransform", missing);
        CheckFieldType(AircraftRefs.LiftFanJet, typeof(Turbojet), "SwivelDuctSystem.LiftFan.jet", missing);
        CheckFieldType(AircraftRefs.LiftFanThrustProportion, typeof(float), "SwivelDuctSystem.LiftFan.thrustProportion", missing);
        CheckFieldType(AircraftRefs.LiftFanPitchFactor, typeof(float), "SwivelDuctSystem.LiftFan.pitchFactor", missing);
        CheckFieldType(AircraftRefs.LiftFanParasiticLoss, typeof(float), "SwivelDuctSystem.LiftFan.parasiticLoss", missing);
        CheckFieldType(AircraftRefs.LiftFanRotateSpeed, typeof(float), "SwivelDuctSystem.LiftFan.rotateSpeed", missing);

        CheckFieldType(AircraftRefs.MovingPanelTransform, typeof(Transform), "SwivelDuctSystem.MovingPanel.transform", missing);
        CheckFieldType(AircraftRefs.MovingPanelMinPosition, typeof(Vector3), "SwivelDuctSystem.MovingPanel.minPosition", missing);
        CheckFieldType(AircraftRefs.MovingPanelMaxPosition, typeof(Vector3), "SwivelDuctSystem.MovingPanel.maxPosition", missing);
        CheckFieldType(AircraftRefs.MovingPanelMinRotation, typeof(Vector3), "SwivelDuctSystem.MovingPanel.minRotation", missing);
        CheckFieldType(AircraftRefs.MovingPanelMaxRotation, typeof(Vector3), "SwivelDuctSystem.MovingPanel.maxRotation", missing);
        CheckFieldType(AircraftRefs.MovingPanelExtraDrag, typeof(float), "SwivelDuctSystem.MovingPanel.extraDrag", missing);
        CheckFieldType(AircraftRefs.MovingPanelUnitPart, typeof(UnitPart), "SwivelDuctSystem.MovingPanel.unitPart", missing);

        CheckFieldType(AircraftRefs.ThrustDoorTransform, typeof(Transform), "SwivelDuctSystem.ThrustDoor.transform", missing);
        CheckFieldType(AircraftRefs.ThrustDoorMinAngle, typeof(Vector3), "SwivelDuctSystem.ThrustDoor.minAngle", missing);
        CheckFieldType(AircraftRefs.ThrustDoorMaxAngle, typeof(Vector3), "SwivelDuctSystem.ThrustDoor.maxAngle", missing);

        CheckFieldType(AircraftRefs.ThrusterJet, typeof(Turbojet), "SwivelDuctSystem.Thruster.jet", missing);
        CheckFieldType(AircraftRefs.ThrusterPart, typeof(UnitPart), "SwivelDuctSystem.Thruster.part", missing);
        CheckFieldType(AircraftRefs.ThrusterThrustTransform, typeof(Transform), "SwivelDuctSystem.Thruster.thrustTransform", missing);
        CheckFieldType(AircraftRefs.ThrusterMaxThrust, typeof(float), "SwivelDuctSystem.Thruster.maxThrust", missing);
        CheckFieldType(AircraftRefs.ThrusterRollFactor, typeof(float), "SwivelDuctSystem.Thruster.rollFactor", missing);
        CheckFieldType(AircraftRefs.ThrusterMinSwivel, typeof(float), "SwivelDuctSystem.Thruster.minSwivel", missing);
        CheckFieldType(AircraftRefs.ThrusterMinAlt, typeof(float), "SwivelDuctSystem.Thruster.minAlt", missing);
        CheckFieldType(AircraftRefs.ThrusterMaxSpeed, typeof(float), "SwivelDuctSystem.Thruster.maxSpeed", missing);

        Check(AircraftRefs.TurbojetNozzles, "Turbojet.nozzles", missing);
        Check(AircraftRefs.TurbojetVectoringTransforms, "Turbojet.vectoringTransforms", missing);
        Check(AircraftRefs.TurbojetCriticalParts, "Turbojet.criticalParts", missing);
        CheckFieldType(AircraftRefs.TurbojetThrottleRemap, typeof(Vector2), "Turbojet.throttleRemap", missing);
        CheckFieldType(AircraftRefs.TurbojetThrustVectoring, typeof(Vector3), "Turbojet.thrustVectoring", missing);
        CheckFieldType(AircraftRefs.TurbojetThrustVectoringGain, typeof(Vector3), "Turbojet.thrustVectoringGain", missing);
        CheckFieldType(AircraftRefs.TurbojetThrustVectoringMaxAirspeed, typeof(float), "Turbojet.thrustVectoringMaxAirspeed", missing);
        CheckFieldType(AircraftRefs.TurbojetMinDensity, typeof(float), "Turbojet.minDensity", missing);
        CheckFieldType(AircraftRefs.TurbojetSplitThrustFactor, typeof(float), "Turbojet.splitThrustFactor", missing);
        CheckFieldType(AircraftRefs.TurbojetMinRPM, typeof(float), "Turbojet.minRPM", missing);
        CheckFieldType(AircraftRefs.TurbojetMaxRPM, typeof(float), "Turbojet.maxRPM", missing);
        CheckFieldType(AircraftRefs.TurbojetSpoolRate, typeof(float), "Turbojet.spoolRate", missing);
        CheckFieldType(AircraftRefs.TurbojetStartupRate, typeof(float), "Turbojet.startupRate", missing);
        CheckFieldType(AircraftRefs.TurbojetFuelConsumptionMin, typeof(float), "Turbojet.fuelConsumptionMin", missing);
        CheckFieldType(AircraftRefs.TurbojetFuelConsumptionMax, typeof(float), "Turbojet.fuelConsumptionMax", missing);
        CheckFieldType(AircraftRefs.TurbojetDamageThreshold, typeof(float), "Turbojet.damageThreshold", missing);
        CheckFieldType(AircraftRefs.TurbojetFailureMessage, typeof(string), "Turbojet.failureMessage", missing);
        CheckFieldType(AircraftRefs.TurbojetFailureMessageAudio, typeof(AudioClip), "Turbojet.failureMessageAudio", missing);
        CheckFieldType(AircraftRefs.TurbojetParasiticThrustLoss, typeof(float), "Turbojet.parasiticThrustLoss", missing);
        CheckFieldType(AircraftRefs.TurbojetAfterburnerOn, typeof(bool), "Turbojet.afterburnerOn", missing);
        Check(AircraftRefs.TurbojetControlInputs, "Turbojet.controlInputs", missing);
        CheckFieldType(AircraftRefs.TurbojetAircraft, typeof(Aircraft), "Turbojet.aircraft", missing);
        Check(AircraftRefs.TurbojetFixedUpdate, "Turbojet.FixedUpdate", missing);

        CheckFieldType(AircraftRefs.MountedMissileRailLength, typeof(float), "MountedMissile.railLength", missing);
        CheckFieldType(AircraftRefs.MountedMissileRailSpeed, typeof(float), "MountedMissile.railSpeed", missing);
        CheckFieldType(AircraftRefs.MountedMissileRailDelay, typeof(float), "MountedMissile.railDelay", missing);
        CheckFieldType(AircraftRefs.MountedMissileDoorOpenDuration, typeof(float), "MountedMissile.doorOpenDuration", missing);
        CheckFieldType(AircraftRefs.MountedMissileBayDoors, typeof(BayDoor[]), "MountedMissile.bayDoors", missing);
        Check(AircraftRefs.MountedMissileFire, "MountedMissile.Fire", missing);

        Check(AircraftRefs.SwingRotatorType, "SwingWingController.RotatorInput", missing);
        Check(AircraftRefs.SwingAeroPropType, "SwingWingController.RotatorInput.SweepAeroProperties", missing);
        CheckFieldType(AircraftRefs.SwingAircraft, typeof(Aircraft), "SwingWingController.aircraft", missing);
        Check(AircraftRefs.SwingRotators, "SwingWingController.rotators", missing);
        Check(AircraftRefs.SwingLockingSurfaces, "SwingWingController.lockingControlSurfaces", missing);
        CheckFieldType(AircraftRefs.SwingForwardMach, typeof(float), "SwingWingController.forwardMach", missing);
        CheckFieldType(AircraftRefs.SwingSweptMach, typeof(float), "SwingWingController.sweptMach", missing);
        CheckFieldType(AircraftRefs.SwingDisplayAngleMin, typeof(float), "SwingWingController.displayAngleMin", missing);
        CheckFieldType(AircraftRefs.SwingDisplayAngleMax, typeof(float), "SwingWingController.displayAngleMax", missing);
        CheckFieldType(AircraftRefs.SwingRotPart, typeof(AeroPart), "SwingWingController.RotatorInput.part", missing);
        Check(AircraftRefs.SwingRotCriticalParts, "SwingWingController.RotatorInput.criticalParts", missing);
        CheckFieldType(AircraftRefs.SwingRotAnchor, typeof(Transform), "SwingWingController.RotatorInput.anchor", missing);
        Check(AircraftRefs.SwingRotCounterRotators, "SwingWingController.RotatorInput.counterRotators", missing);
        Check(AircraftRefs.SwingRotConnectedParts, "SwingWingController.RotatorInput.connectedParts", missing);
        CheckFieldType(AircraftRefs.SwingRotMinAngle, typeof(float), "SwingWingController.RotatorInput.minAngle", missing);
        CheckFieldType(AircraftRefs.SwingRotMaxAngle, typeof(float), "SwingWingController.RotatorInput.maxAngle", missing);
        CheckFieldType(AircraftRefs.SwingRotSpeed, typeof(float), "SwingWingController.RotatorInput.rotationSpeed", missing);
        CheckFieldType(AircraftRefs.SwingRotSpring, typeof(float), "SwingWingController.RotatorInput.spring", missing);
        CheckFieldType(AircraftRefs.SwingRotDamp, typeof(float), "SwingWingController.RotatorInput.damp", missing);
        CheckFieldType(AircraftRefs.SwingRotBreakStrength, typeof(float), "SwingWingController.RotatorInput.breakStrength", missing);
        Check(AircraftRefs.SwingRotSweepAero, "SwingWingController.RotatorInput.sweepAeroProperties", missing);
        CheckFieldType(AircraftRefs.SwingAeroPart, typeof(AeroPart), "SwingWingController.SweepAeroProperties.part", missing);
        CheckFieldType(AircraftRefs.SwingAeroAreaChange, typeof(float), "SwingWingController.SweepAeroProperties.swingAreaChange", missing);
        CheckFieldType(AircraftRefs.SwingAeroDragChange, typeof(float), "SwingWingController.SweepAeroProperties.swingDragChange", missing);
        Check(AircraftRefs.TurbofanCriticalPartType, "Turbofan.CriticalPart", missing);
        CheckFieldType(AircraftRefs.TurbofanPart, typeof(UnitPart), "Turbofan.part", missing);
        Check(AircraftRefs.TurbofanNozzles, "Turbofan.nozzles", missing);
        Check(AircraftRefs.TurbofanCriticalParts, "Turbofan.criticalParts", missing);
        CheckFieldType(AircraftRefs.TurbofanFuelMin, typeof(float), "Turbofan.fuelConsumptionMin", missing);
        CheckFieldType(AircraftRefs.TurbofanFuelMax, typeof(float), "Turbofan.fuelConsumptionMax", missing);
        CheckFieldType(AircraftRefs.TurbofanCritPart, typeof(UnitPart), "Turbofan.CriticalPart.part", missing);
        CheckFieldType(AircraftRefs.TurbofanCritThreshold, typeof(float), "Turbofan.CriticalPart.threshold", missing);
        CheckFieldType(AircraftRefs.TurbofanCritWeight, typeof(float), "Turbofan.CriticalPart.weight", missing);
        Check(AircraftRefs.JetNozzleAfterburnerType, "JetNozzle.Afterburner", missing);
        CheckFieldType(AircraftRefs.JetNozzlePart, typeof(UnitPart), "JetNozzle.part", missing);
        CheckFieldType(AircraftRefs.JetNozzleThrustTransform, typeof(Transform), "JetNozzle.thrustTransform", missing);
        Check(AircraftRefs.JetNozzleAfterburners, "JetNozzle.afterburners", missing);
        CheckFieldType(AircraftRefs.JetAfterburnerThrust, typeof(float), "JetNozzle.Afterburner.thrust", missing);
        CheckFieldType(AircraftRefs.JetAfterburnerFuel, typeof(float), "JetNozzle.Afterburner.fuelConsumption", missing);
        CheckFieldType(AircraftRefs.JetAfterburnerDirection, typeof(Transform), "JetNozzle.Afterburner.thrustDirection", missing);
        CheckFieldType(AircraftRefs.JetAfterburnerFlame, typeof(Renderer), "JetNozzle.Afterburner.flameRenderer", missing);
        Check(AircraftRefs.MountedMissileRearm, "MountedMissile.Rearm", missing);
        CheckReturnType(AircraftRefs.WeaponManagerSalvoFire, typeof(UniTask), "WeaponManager.SalvoFire", missing);
        CheckFieldType(AircraftRefs.LaserDesignatorMaxTargets, typeof(int), "LaserDesignator.maxTargets", missing);
        CheckFieldType(AircraftRefs.LaserDesignatorRange, typeof(float), "LaserDesignator.range", missing);
        CheckFieldType(AircraftRefs.LaserDesignatorLasedTargets, typeof(List<Unit>), "LaserDesignator.lasedTargets", missing);
        CheckFieldType(AircraftRefs.TargetCamTargetFov, typeof(float), "TargetCam.targetFOV", missing);
        Check(AircraftRefs.TargetCamAimCamera, "TargetCam.AimCamera", missing);
        Check(AircraftRefs.AirbrakeUpdate, "Airbrake.Update", missing);
        Check(AircraftRefs.ControlSurfaceUpdateJobFields, "ControlSurface.UpdateJobFields", missing);
        Check(AircraftRefs.RotorShaftRotorPhysics, "RotorShaft.RotorPhysics", missing);
        Check(AircraftRefs.HardpointSetBlockedByOtherHardpoint, "HardpointSet.BlockedByOtherHardpoint", missing);
        Check(AircraftRefs.WeaponManagerSelectAiAircraftWeapons, "WeaponManager.SelectAIAircraftWeapons", missing);
        Check(AircraftRefs.PhysicalRpmGaugeInitialize, "PhysicalRPMGauge.Initialize", missing);
        Check(AircraftRefs.RpmGaugeInitialize, "RPMGauge.Initialize", missing);
        Check(AircraftRefs.SwashRotorCheckCollisions, "SwashRotor.CheckCollisions", missing);

        CheckFieldType(GroundRefs.VehicleMobile, typeof(bool), "GroundVehicle.mobile", missing);
        CheckFieldType(GroundRefs.VehicleTopSpeedOnroad, typeof(float), "GroundVehicle.topSpeedOnroad", missing);
        CheckFieldType(GroundRefs.VehicleTopSpeedOffroad, typeof(float), "GroundVehicle.topSpeedOffroad", missing);
        CheckFieldType(GroundRefs.VehicleAcceleration, typeof(float), "GroundVehicle.acceleration", missing);
        CheckFieldType(GroundRefs.VehicleSuspensionTravel, typeof(float), "GroundVehicle.suspensionTravel", missing);
        CheckFieldType(GroundRefs.VehicleSpringRate, typeof(float), "GroundVehicle.springRate", missing);
        CheckFieldType(GroundRefs.VehicleDampingRate, typeof(float), "GroundVehicle.dampingRate", missing);
        CheckFieldType(GroundRefs.VehicleFrictionCoef, typeof(float), "GroundVehicle.frictionCoef", missing);
        CheckFieldType(GroundRefs.VehicleWheels, typeof(GameObject[]), "GroundVehicle.wheels", missing);
        CheckFieldType(GroundRefs.VehicleWheelRadius, typeof(float), "GroundVehicle.wheelRadius", missing);
        CheckFieldType(GroundRefs.VehicleTracks, typeof(Renderer), "GroundVehicle.tracks", missing);
        CheckFieldType(GroundRefs.VehicleWreckage, typeof(GameObject), "GroundVehicle.wreckage", missing);
        Check(GroundRefs.DeployablePartType, "GroundVehicle.DeployablePart", missing);
        CheckFieldType(GroundRefs.VehicleDeployableParts, GroundRefs.DeployablePartType?.MakeArrayType(),
            "GroundVehicle.deployableParts", missing);
        CheckFieldType(GroundRefs.DeployTransform, typeof(Transform), "DeployablePart.transform", missing);
        CheckFieldType(GroundRefs.DeployRate, typeof(float), "DeployablePart.deployRate", missing);
        CheckFieldType(GroundRefs.DeployAngleStowed, typeof(Vector3), "DeployablePart.angleStowed", missing);
        CheckFieldType(GroundRefs.DeployAngleDeployed, typeof(Vector3), "DeployablePart.angleDeployed", missing);
        CheckFieldType(GroundRefs.DeployPositionStowed, typeof(Vector3), "DeployablePart.positionStowed", missing);
        CheckFieldType(GroundRefs.DeployPositionDeployed, typeof(Vector3), "DeployablePart.positionDeployed", missing);
        CheckFieldType(GroundRefs.DeployDisableWhenStowed, typeof(bool), "DeployablePart.disableWhenStowed", missing);
        CheckFieldType(GroundRefs.DeployStaysDeployed, typeof(bool), "DeployablePart.staysDeployed", missing);
        CheckFieldType(GroundRefs.DeployRadar, typeof(Radar), "DeployablePart.radar", missing);
        CheckFieldType(GroundRefs.DeployTurret, typeof(Turret), "DeployablePart.turret", missing);
        CheckFieldType(GroundRefs.DeployCollider, typeof(Collider), "DeployablePart.collider", missing);
        CheckFieldType(GroundRefs.TurretAttachedUnit, typeof(Unit), "Turret.attachedUnit", missing);
        CheckFieldType(GroundRefs.TurretFireControl, typeof(FireControl), "Turret.fireControl", missing);
        CheckFieldType(GroundRefs.TurretTargetDetectors, typeof(List<TargetDetector>), "Turret.targetDetectors", missing);
        CheckFieldType(GroundRefs.TurretWeaponStations, typeof(WeaponStation[]), "Turret.weaponStations", missing);
        CheckFieldType(GroundRefs.TurretCriticalParts, typeof(UnitPart[]), "Turret.criticalParts", missing);
        CheckFieldType(GroundRefs.TurretTraverseRate, typeof(float), "Turret.traverseRate", missing);
        CheckFieldType(GroundRefs.TurretTraverseRange, typeof(float), "Turret.traverseRange", missing);
        CheckFieldType(GroundRefs.TurretElevationRate, typeof(float), "Turret.elevationRate", missing);
        CheckFieldType(GroundRefs.TurretMinElevation, typeof(float), "Turret.minElevation", missing);
        CheckFieldType(GroundRefs.TurretMaxElevation, typeof(float), "Turret.maxElevation", missing);
        CheckFieldType(GroundRefs.TurretElevationTransform, typeof(Transform), "Turret.elevationTransform", missing);
        CheckFieldType(GroundRefs.TurretTargetRange, typeof(float), "Turret.targetRange", missing);
        CheckFieldType(GroundRefs.DetectorAttachedUnit, typeof(Unit), "TargetDetector.attachedUnit", missing);
        CheckFieldType(GroundRefs.DetectorScanner, typeof(Transform), "TargetDetector.scanner", missing);
        CheckFieldType(GroundRefs.DetectorPart, typeof(UnitPart), "TargetDetector.part", missing);
        CheckFieldType(GroundRefs.DetectorVisualRange, typeof(float), "TargetDetector.visualRange", missing);
        Check(GroundRefs.RotatorType, "TargetDetector.Rotator", missing);
        CheckFieldType(GroundRefs.DetectorRotators, GroundRefs.RotatorType?.MakeArrayType(), "TargetDetector.rotators", missing);
        CheckFieldType(GroundRefs.RotatorTransform, typeof(Transform), "TargetDetector.Rotator.transform", missing);
        CheckFieldType(GroundRefs.RotatorAxis, typeof(Vector3), "TargetDetector.Rotator.axis", missing);
        Check(NativeCore.PowerSupplyExtraCapacitance, "PowerSupply.extraCapacitance", missing);

        CheckFieldType(GroundRefs.GunFireRate, typeof(float), "Gun.fireRate", missing);
        CheckFieldType(GroundRefs.GunMuzzles, typeof(Transform[]), "Gun.muzzles", missing);
        CheckFieldType(GroundRefs.GunMuzzleParticles, typeof(ParticleSystem[]), "Gun.muzzleParticles", missing);
        CheckFieldType(GroundRefs.LauncherFireInterval, typeof(float), "MissileLauncher.fireInterval", missing);
        CheckFieldType(GroundRefs.LauncherReloadTime, typeof(float), "MissileLauncher.reloadTime", missing);
        CheckFieldType(GroundRefs.LauncherLaunchTransforms, typeof(Transform[]), "MissileLauncher.launchTransforms", missing);
        CheckFieldType(GroundRefs.LauncherEjectionVelocity, typeof(Vector3), "MissileLauncher.ejectionVelocity", missing);

        Check(TheaterAndAiRefs.HangarGetAvailableAircraft, "Hangar.GetAvailableAircraft", missing);
        Check(TheaterAndAiRefs.HangarCanSpawnAircraft, "Hangar.CanSpawnAircraft", missing);
        Check(TheaterAndAiRefs.HangarOnStartServer, "Hangar.OnStartServer", missing);
        Check(TheaterAndAiRefs.HangarOnStartClient, "Hangar.OnStartClient", missing);
        Check(TheaterAndAiRefs.AirbaseCaptureDefenseGetter, "Airbase.ICapturable.get_CaptureDefense", missing);
        Check(TheaterAndAiRefs.AirbaseCaptureFaction, "Airbase.CaptureFaction", missing);
        Check(TheaterAndAiRefs.CaptureApplyChange, "Capture.ApplyChange", missing);
        Check(TheaterAndAiRefs.MissionPositionTryGetClosestPosition, "MissionPosition.TryGetClosestPosition", missing);
        Check(TheaterAndAiRefs.MissionPositionTryGetClosestDistance, "MissionPosition.TryGetClosestDistance", missing);
        Check(TheaterAndAiRefs.PilotPlayerStateEnterState, "PilotPlayerState.EnterState", missing);
        Check(TheaterAndAiRefs.PilotPlayerStateFixedUpdateState, "PilotPlayerState.FixedUpdateState", missing);
        Check(TheaterAndAiRefs.PilotPlayerStateUpdateState, "PilotPlayerState.UpdateState", missing);
        Check(TheaterAndAiRefs.PilotPlayerStatePlayerAxisControls, "PilotPlayerState.PlayerAxisControls", missing);
        Check(TheaterAndAiRefs.AiPilotCombatUseMissiles, "AIPilotCombatModes.UseMissiles", missing);
        Check(TheaterAndAiRefs.AiPilotCombatFlyToTarget, "AIPilotCombatModes.FlyToTarget", missing);
        Check(TheaterAndAiRefs.AiPilotCombatRunEvadeMode, "AIPilotCombatModes.RunEvadeMode", missing);
        Check(TheaterAndAiRefs.AiPilotTaxiEjectCheck, "AIPilotTaxiState.EjectCheck", missing);
        Check(TheaterAndAiRefs.AiPilotTaxiSearchForAirbase, "AIPilotTaxiState.SearchForAirbase", missing);
        Check(TheaterAndAiRefs.ShipAiChooseTarget, "ShipAI.ChooseTarget", missing);
        Check(TheaterAndAiRefs.Vector3UpGetter, "Vector3.get_up", missing);
        Check(TheaterAndAiRefs.UnitRbGetter, "Unit.get_rb", missing);
        Check(TheaterAndAiRefs.Vector3ZeroGetter, "Vector3.get_zero", missing);
        Check(TheaterAndAiRefs.RigidbodyVelocitySetter, "Rigidbody.set_linearVelocity", missing);
        Check(TheaterAndAiRefs.RepairerSearchForRepair, "Repairer.SearchForRepair", missing);
        Check(TheaterAndAiRefs.TurretSetTargetFromController, "Turret.SetTargetFromController", missing);
        Check(TheaterAndAiRefs.TurretOnCompleteScan, "Turret.Turret_OnCompleteScan", missing);
        Check(TheaterAndAiRefs.FireControlQueuedAttackType, "FireControl.QueuedAttack", missing);
        Check(TheaterAndAiRefs.FireControlQueuedAttackFire, "FireControl.QueuedAttack.Fire", missing);
        Check(TheaterAndAiRefs.CombatAiAnalyzeTarget, "CombatAI.AnalyzeTarget", missing);
        Check(TheaterAndAiRefs.CaptureUpdate, "Capture.Update", missing);

        try
        {
            Check(GroundPathingRefs.PathfindingAgentGetSteerpoint, "PathfindingAgent.GetSteerpoint", missing);
            Check(GroundPathingRefs.GroundVehicleUpdateJobFields, "GroundVehicle.UpdateJobFields", missing);
            Check(GroundPathingRefs.GroundVehicleJobSettingsSetArgsUpdate, "GroundVehicleJobSettings.SetArgs_Update", missing);
            Check(GroundPathingRefs.GroundVehicleJobSettingsFinishJob, "GroundVehicleJobSettings.FinishJob", missing);
            CheckFieldType(GroundPathingRefs.GroundVehicleCommandedDestination, typeof(bool), "GroundVehicle.commandedDestination", missing);
            Check(GroundPathingRefs.GroundVehicleApplyJobFields, "GroundVehicle.ApplyJobFields", missing);
            Check(GroundPathingRefs.GroundVehicleCheckObstacles, "GroundVehicle.CheckObstacles", missing);
            Check(GroundPathingRefs.RoadPathfinderTryPathfind, "RoadPathfinder.TryPathfind", missing);
            Check(GroundPathingRefs.GroundVehicleUpdateJobFieldsPathfinder, "GroundVehicle.UpdateJobFields_Pathfinder", missing);
            Check(GroundPathingRefs.GroundVehicleUpdateJobFieldsObstacles, "GroundVehicle.UpdateJobFields_Obstacles", missing);
            Check(GroundPathingRefs.GroundVehicleUpdateObstacles, "GroundVehicle.UpdateObstacles", missing);
            CheckFieldType(GroundPathingRefs.GroundVehicleNetworkStationary, typeof(bool), "GroundVehicle.networkStationary", missing);
            CheckFieldType(GroundPathingRefs.GroundVehicleHoldPosition, typeof(bool), "GroundVehicle.holdPosition", missing);
            CheckFieldType(GroundPathingRefs.GroundVehicleDestination, typeof(GlobalPosition), "GroundVehicle.destination", missing);
            CheckFieldType(GroundPathingRefs.PathfindingAgentLastWaterCheck, typeof(float), "PathfindingAgent.lastWaterCheck", missing);
            CheckFieldType(GroundPathingRefs.PathfindingAgentWaypoints, typeof(List<GlobalPosition>), "PathfindingAgent.waypoints", missing);
            CheckFieldType(GroundPathingRefs.PathfindingAgentNodes, typeof(List<RoadPathfinding.Node>), "PathfindingAgent.nodes", missing);
        }
        catch (TypeLoadException ex)
        {
            ModLog.WarnOnce("GameRefs.GroundPathingRefs", ex);
        }

        try
        {
            CheckReturnType(LobotomyRefs.NetworkTransformTimeToUpdate, typeof(bool), "NetworkTransformBase.TimeToUpdate", missing);
            CheckFieldType(LobotomyRefs.NetworkTransformNextUpdate, typeof(double), "NetworkTransformBase.nextUpdate", missing);
            Check(LobotomyRefs.TargetDetectorVisualCheck, "TargetDetector.VisualCheck", missing);
            CheckFieldType(LobotomyRefs.TargetDetectorActivated, typeof(bool), "TargetDetector.activated", missing);
            Check(LobotomyRefs.TurretFireSupportTargetSearch, "Turret.FireSupportTargetSearch", missing);
            CheckFieldType(LobotomyRefs.TurretLastTargetAssessment, typeof(float), "Turret.lastTargetAssessment", missing);
            Check(LobotomyRefs.ThreatTrackerCheckThreats, "ThreatTracker.CheckThreats", missing);
            Check(LobotomyRefs.AircraftCheckRadarAlt, "Aircraft.CheckRadarAlt", missing);
            CheckReturnType(LobotomyRefs.AircraftSetPhysicsMode, typeof(UniTask), "Aircraft.SetPhysicsMode", missing);
            CheckFieldType(LobotomyRefs.AircraftSimplePhysics, typeof(bool), "Aircraft.simplePhysics", missing);
            CheckFieldType(LobotomyRefs.AircraftPlayerRef, typeof(PlayerRef), "Aircraft.playerRef", missing);
            Check(LobotomyRefs.FactionHqDeployAiAircraft, "FactionHQ.DeployAIAircraft", missing);

            CheckFieldType(LobotomyRefs.PilotBaseStateAircraft, typeof(Aircraft), "PilotBaseState.aircraft", missing);
            CheckFieldType(LobotomyRefs.PilotBaseStateDestination, typeof(GlobalPosition), "PilotBaseState.destination", missing);
            CheckFieldType(LobotomyRefs.PilotBaseStateMissileWarning, typeof(MissileWarning), "PilotBaseState.missileWarningSystem", missing);
            Check(LobotomyRefs.PilotBaseStateFuelCheckerType, "PilotBaseState.FuelChecker", missing);
            CheckFieldType(LobotomyRefs.PilotBaseStateFuelChecker, LobotomyRefs.PilotBaseStateFuelCheckerType, "PilotBaseState.fuelChecker", missing);
            CheckReturnType(LobotomyRefs.FuelCheckerHasEnoughFuel, typeof(bool), "PilotBaseState.FuelChecker.HasEnoughFuel", missing);
            Check(LobotomyRefs.PilotBaseStateFindNearestAirbase, "PilotBaseState.FindNearestAirbase", missing);
            Check(LobotomyRefs.AiPilotCombatChooseEvadeMode, "AIPilotCombatModes.ChooseEvadeMode", missing);

            Check(LobotomyRefs.AiPilotCombatOn10s, "AIPilotCombatModes.AIPilotCombatState_On10sInterval", missing);
            Check(LobotomyRefs.AiPilotCombatOn5s, "AIPilotCombatModes.AIPilotCombatState_On5sInterval", missing);
            Check(LobotomyRefs.AiPilotCombatOn1s, "AIPilotCombatModes.AIPilotCombatState_On1sInterval", missing);
            Check(LobotomyRefs.AiPilotCombatFixedUpdate, "AIPilotCombatModes.FixedUpdateState", missing);
            Check(LobotomyRefs.AiPilotCombatAssessHqTargets, "AIPilotCombatModes.AssessHQTargets", missing);
            Check(LobotomyRefs.AiPilotCombatEjectionCheck, "AIPilotCombatModes.EjectionCheck", missing);
            CheckFieldType(LobotomyRefs.AiPilotCombatCurrentTarget, typeof(Unit), "AIPilotCombatModes.currentTarget", missing);
            CheckFieldType(LobotomyRefs.AiPilotCombatTargetHeight, typeof(float), "AIPilotCombatModes.targetHeight", missing);
            CheckFieldType(LobotomyRefs.AiPilotCombatMissileAlerts, typeof(List<Missile>), "AIPilotCombatModes.missileAlerts", missing);

            Check(LobotomyRefs.AiHeloCombatOn10s, "AIHeloCombatState.AIHeloCombatState_On10sInterval", missing);
            Check(LobotomyRefs.AiHeloCombatOn5s, "AIHeloCombatState.AIHeloCombatState_On5sInterval", missing);
            Check(LobotomyRefs.AiHeloCombatOn1s, "AIHeloCombatState.AIHeloCombatState_On1sInterval", missing);
            Check(LobotomyRefs.AiHeloCombatFixedUpdate, "AIHeloCombatState.FixedUpdateState", missing);
            Check(LobotomyRefs.AiHeloCombatAssessHqTargets, "AIHeloCombatState.AssessHQTargets", missing);
            Check(LobotomyRefs.AiHeloCombatEjectionCheck, "AIHeloCombatState.EjectionCheck", missing);
            CheckFieldType(LobotomyRefs.AiHeloCombatCurrentTarget, typeof(Unit), "AIHeloCombatState.currentTarget", missing);
            CheckFieldType(LobotomyRefs.AiHeloCombatDesiredHeight, typeof(float), "AIHeloCombatState.desiredHeight", missing);
            CheckFieldType(LobotomyRefs.AiHeloCombatTargetVel, typeof(Vector3), "AIHeloCombatState.targetVel", missing);
            Check(LobotomyRefs.AutopilotHeloAutoAim, "AutopilotHelo.AutoAim", missing);
            foreach (MethodInfo step in LobotomyRefs.AiFlightStates) Check(step, "AI pilot state FixedUpdateState", missing);
        }
        catch (TypeLoadException ex)
        {
            ModLog.WarnOnce("GameRefs.LobotomyRefs", ex);
        }

        try
        {
            CheckFieldType(GroundPathingRefs.GroundVehicleWheels, typeof(GameObject[]), "GroundVehicle.wheels", missing);
            CheckFieldType(GroundPathingRefs.GroundVehicleTracks, typeof(Renderer), "GroundVehicle.tracks", missing);
            CheckFieldType(GroundPathingRefs.GroundVehicleSpringRate, typeof(float), "GroundVehicle.springRate", missing);
            CheckFieldType(GroundPathingRefs.GroundVehicleDampingRate, typeof(float), "GroundVehicle.dampingRate", missing);
            CheckFieldType(GroundPathingRefs.GroundVehicleSuspensionTravel, typeof(float), "GroundVehicle.suspensionTravel", missing);
            CheckFieldType(GroundPathingRefs.GroundVehicleTopSpeedOnroad, typeof(float), "GroundVehicle.topSpeedOnroad", missing);
            CheckFieldType(GroundPathingRefs.GroundVehicleTopSpeedOffroad, typeof(float), "GroundVehicle.topSpeedOffroad", missing);
        }
        catch (TypeLoadException ex)
        {
            ModLog.WarnOnce("GameRefs.GroundPathingRefs", ex);
        }

        Check(UiRefs.CombatHudDisplayCountermeasureAmmo, "CombatHUD.DisplayCountermeasureAmmo", missing);
        CheckFieldType(UiRefs.CombatHudCountermeasureName, typeof(TextMeshProUGUI), "CombatHUD.countermeasureName", missing);
        CheckFieldType(UiRefs.CombatHudCountermeasureAmmo, typeof(TextMeshProUGUI), "CombatHUD.countermeasureAmmo", missing);
        Check(UiRefs.CombatHudTargetSelect, "CombatHUD.TargetSelect", missing);
        CheckFieldType(UiRefs.CombatHudDrawUnitMarkers, typeof(bool), "CombatHUD._drawUnitMarkers", missing);
        Check(UiRefs.StatusDisplayInitialize, "StatusDisplay.Initialize", missing);
        Check(UiRefs.StatusDisplayOnReportDamage, "StatusDisplay.StatusDisplay_OnReportDamage", missing);
        Check(UiRefs.MapIconUpdateColor, "MapIcon.UpdateColor", missing);
        Check(UiRefs.UnitMapIconUpdateColor, "UnitMapIcon.UpdateColor", missing);
        Check(UiRefs.UnitMapIconSetIcon, "UnitMapIcon.SetIcon", missing);
        Check(UiRefs.UnitMapIconUpdateIcon, "UnitMapIcon.UpdateIcon", missing);
        Check(UiRefs.AircraftActionsReportText, "AircraftActionsReport.ReportText", missing);
        Check(UiRefs.GridLabelsUpdateMinorGridLabels, "GridLabels.UpdateMinorGridLabels", missing);
        Check(UiRefs.GridLabelsOnMapChanged, "GridLabels.GridLabels_OnMapChanged", missing);
        Check(UiRefs.DynamicMapJumpCameraTo, "DynamicMap.JumpCameraTo", missing);
        Check(UiRefs.AirbaseMapIconClickIcon, "AirbaseMapIcon.ClickIcon", missing);

        try
        {
            CheckFieldType(UnitControlRefs.GroundVehicleAnchored, typeof(bool), "GroundVehicle.anchored", missing);
            CheckFieldType(UnitControlRefs.GroundVehicleResetStationary, typeof(bool), "GroundVehicle.resetStationary", missing);
            CheckFieldType(UnitControlRefs.GroundVehicleCommandedDestination, typeof(bool), "GroundVehicle.commandedDestination", missing);
            CheckFieldType(UnitControlRefs.GroundVehicleNavigateToObjectives, typeof(bool), "GroundVehicle.navigateToObjectives", missing);
            CheckFieldType(UnitControlRefs.GroundVehicleHoldAtPlayerDestination, typeof(bool), "GroundVehicle.holdAtPlayerCommandedDestination", missing);
            CheckReturnType(UnitControlRefs.GroundVehicleDeployParts, typeof(UniTask), "GroundVehicle.DeployParts", missing);

            Check(UnitControlRefs.MobileArtilleryAiStateType, "MobileArtilleryAI.AIState", missing);
            CheckFieldType(UnitControlRefs.MobileArtilleryCurrentState, UnitControlRefs.MobileArtilleryAiStateType, "MobileArtilleryAI.currentState", missing);
            CheckFieldType(UnitControlRefs.MobileArtilleryVehicle, typeof(GroundVehicle), "MobileArtilleryAI.vehicle", missing);
            CheckReturnType(UnitControlRefs.MobileArtilleryTargetSearch, typeof(UniTask), "MobileArtilleryAI.TargetSearch", missing);
            CheckReturnType(UnitControlRefs.MobileArtilleryDriveToDestination, typeof(UniTask), "MobileArtilleryAI.DriveToDestination", missing);
            CheckReturnType(UnitControlRefs.MobileArtilleryAttack, typeof(UniTask), "MobileArtilleryAI.Attack", missing);

            CheckFieldType(UnitControlRefs.RearmVehicleAiVehicle, typeof(GroundVehicle), "RearmVehicleAI.vehicle", missing);
            CheckReturnType(UnitControlRefs.RearmVehicleAiDriveMission, typeof(UniTask), "RearmVehicleAI.DriveRearmMission", missing);

            CheckFieldType(UnitControlRefs.WreckCollectorAttachedUnit, typeof(Unit), "WreckCollector.attachedUnit", missing);
            Check(UnitControlRefs.WreckCollectorFindWreck, "WreckCollector.FindWreck", missing);
            Check(UnitControlRefs.WreckCollectorFindDepot, "WreckCollector.FindDepot", missing);
            CheckFieldType(UnitControlRefs.UnitCommandTarget, typeof(ICommandable), "UnitCommand.target", missing);

            CheckFieldType(UnitControlRefs.ShipAiShip, typeof(Ship), "ShipAI.ship", missing);
            CheckFieldType(UnitControlRefs.ShipAiInputs, typeof(ShipInputs), "ShipAI.inputs", missing);
            Check(UnitControlRefs.ShipAiSteer, "ShipAI.Steer", missing);
            Check(UnitControlRefs.ShipAiDelayedUpdate, "ShipAI.ShipAI_DelayedUpdate", missing);
            Check(UnitControlRefs.ShipAiUpdateUnitGroupState, "ShipAI.UpdateUnitGroupState", missing);

            CheckFieldType(UnitControlRefs.AssaultCarrierAiUnitStorage, typeof(UnitStorage), "AssaultCarrierAI.unitStorage", missing);
            Check(UnitControlRefs.AssaultCarrierAiUpdate, "AssaultCarrierAI.Update", missing);
            Check(UnitControlRefs.AssaultCarrierAiChooseDestination, "AssaultCarrierAI.ChooseDestination", missing);
            Check(UnitControlRefs.AssaultCarrierAiDeployCargo, "AssaultCarrierAI.DeployCargo", missing);

            CheckFieldType(UnitControlRefs.TurretManual, typeof(bool), "Turret.manual", missing);
            CheckFieldType(UnitControlRefs.TurretReady, typeof(bool), "Turret.ready", missing);
            CheckFieldType(UnitControlRefs.TurretOnTarget, typeof(bool), "Turret.onTarget", missing);
            CheckFieldType(UnitControlRefs.TurretStowed, typeof(bool), "Turret.stowed", missing);
            CheckFieldType(UnitControlRefs.TurretOnlyDefensive, typeof(bool), "Turret.onlyDefensive", missing);
            CheckFieldType(UnitControlRefs.TurretFiresWithoutAiming, typeof(bool), "Turret.firesWithoutAiming", missing);
            CheckFieldType(UnitControlRefs.TurretAimSafetyWeapon, typeof(Weapon), "Turret.aimSafetyWeapon", missing);
            CheckFieldType(UnitControlRefs.TurretFiringCones, typeof(FiringCone[]), "Turret.firingCones", missing);
            CheckFieldType(UnitControlRefs.TurretAimSolver, typeof(AimSolver), "Turret.aimSolver", missing);
            CheckFieldType(UnitControlRefs.TurretAircraft, typeof(Aircraft), "Turret.aircraft", missing);
            CheckFieldType(UnitControlRefs.TurretManualVector, typeof(Vector3), "Turret.manualVector", missing);
            CheckFieldType(UnitControlRefs.TurretTarget, typeof(Unit), "Turret.target", missing);
            CheckFieldType(UnitControlRefs.TurretCurrentWeaponStation, typeof(WeaponStation), "Turret.currentWeaponStation", missing);
            CheckReturnType(UnitControlRefs.TurretSearchForRadar, typeof(UniTask), "Turret.SearchForRadar", missing);
            Check(UnitControlRefs.TurretDatalinkTargetSearch, "Turret.DatalinkTargetSearch", missing);

            CheckFieldType(UnitControlRefs.FireControlAttachedUnit, typeof(Unit), "FireControl.attachedUnit", missing);
            Type queuedListType = TheaterAndAiRefs.FireControlQueuedAttackType != null
                ? typeof(List<>).MakeGenericType(TheaterAndAiRefs.FireControlQueuedAttackType)
                : null;
            CheckFieldType(UnitControlRefs.FireControlQueuedAttacks, queuedListType, "FireControl.queuedAttacks", missing);
            Check(UnitControlRefs.FireControlHqTargetAssessment, "FireControl.HQTargetAssessment", missing);
            Check(UnitControlRefs.FireControlDistributeTurretTargets, "FireControl.DistributeTurretTargets", missing);
            CheckReturnType(UnitControlRefs.FireControlStrategicTargetCheck, typeof(UniTask), "FireControl.StrategicTargetCheck", missing);
            CheckReturnType(UnitControlRefs.FireControlPlanSalvo, typeof(UniTask), "FireControl.PlanSalvo", missing);
            CheckReturnType(UnitControlRefs.FireControlLaunchSalvo, typeof(UniTask), "FireControl.LaunchSalvo", missing);
            Check(UnitControlRefs.FireControlRegisterRadar, "FireControl.RegisterRadar", missing);

            CheckFieldType(UnitControlRefs.RadarGuidedMissiles, typeof(List<Missile>), "Radar.guidedMissiles", missing);
            CheckReturnType(UnitControlRefs.UnitHitOnPhysicsFrame, typeof(UniTask), "Unit.HitOnPhysicsFrame", missing);

            Check(UnitControlRefs.CameraStateManagerLateUpdate, "CameraStateManager.LateUpdate", missing);
            Check(UnitControlRefs.CameraStateManagerOnFollowingUnitDisabled, "CameraStateManager.Cam_OnFollowingUnitDisabled", missing);
            CheckReturnType(UnitControlRefs.CameraOrbitStateAnyMoveInput, typeof(bool), "CameraOrbitState.AnyMoveInput", missing);
            CheckReturnType(UnitControlRefs.CameraChaseStateAnyMoveInput, typeof(bool), "CameraChaseState.AnyMoveInput", missing);
            Check(UnitControlRefs.CameraOrbitStateInputs, "CameraOrbitState.Inputs", missing);
            CheckFieldType(UnitControlRefs.CameraOrbitStatePanView, typeof(float), "CameraOrbitState.panView", missing);
            CheckFieldType(UnitControlRefs.CameraOrbitStateTiltView, typeof(float), "CameraOrbitState.tiltView", missing);

            Check(UnitControlRefs.CombatHudLateUpdate, "CombatHUD.LateUpdate", missing);
            CheckFieldType(UnitControlRefs.CombatHudTargetList, typeof(List<Unit>), "CombatHUD.targetList", missing);
            CheckFieldType(UnitControlRefs.CombatHudTopRightPanel, typeof(GameObject), "CombatHUD.topRightPanel", missing);
            CheckFieldType(UnitControlRefs.CombatHudWeaponStatus, typeof(WeaponStatus), "CombatHUD.weaponStatus", missing);
            CheckFieldType(UnitControlRefs.CombatHudThreatList, typeof(ThreatList), "CombatHUD.threatList", missing);
            CheckFieldType(UnitControlRefs.CombatHudTargetText, typeof(TextMeshProUGUI), "CombatHUD.targetText", missing);
            CheckFieldType(UnitControlRefs.CombatHudTargetInfo, typeof(TextMeshProUGUI), "CombatHUD.targetInfo", missing);

            Check(UnitControlRefs.ExtraUiInputUpdate, "ExtraUiInput.Update", missing);
            CheckFieldType(UnitControlRefs.HudUnitMarkerHidden, typeof(bool), "HUDUnitMarker.hidden", missing);

            Check(UnitControlRefs.DynamicMapCenterMinimizedMap, "DynamicMap.CenterMinimizedMap", missing);
            Check(UnitControlRefs.DynamicMapMapControls, "DynamicMap.MapControls", missing);
            CheckReturnType(UnitControlRefs.DynamicMapShouldShowAirbase, typeof(bool), "DynamicMap.ShouldShowAirbase", missing);
            CheckFieldType(UnitControlRefs.DynamicMapIconLookup, typeof(Dictionary<Unit, UnitMapIcon>), "DynamicMap.iconLookup", missing);

            Check(UnitControlRefs.RadialMenuMainSetupMain, "RadialMenuMain.SetupMain", missing);
            Check(UnitControlRefs.RadialMenuMainUpdate, "RadialMenuMain.Update", missing);

            Check(UnitControlRefs.PilotPlayerStatePlayerControls, "PilotPlayerState.PlayerControls", missing);
            Check(UnitControlRefs.PlayerRemoveAircraftAuthority, "Player.RemoveAircraftAuthority", missing);

            CheckFieldType(UnitControlRefs.GameplayUiSelectAirbasePanel, typeof(GameObject), "GameplayUI.selectAirbasePanel", missing);
            CheckFieldType(UnitControlRefs.GameplayUiSpectatorPanel, typeof(GameObject), "GameplayUI.spectatorPanel", missing);

            Check(UnitControlRefs.UnitDebugOnFollowingUnitSet, "UnitDebug.UnitDebug_OnFollowingUnitSet", missing);
            Check(UnitControlRefs.UnitDebugUpdate, "UnitDebug.Update", missing);
            CheckFieldType(UnitControlRefs.UnitDebugMainPanel, typeof(GameObject), "UnitDebug.mainPanel", missing);
            CheckFieldType(UnitControlRefs.UnitDebugWeaponStationsPanel, typeof(GameObject), "UnitDebug.weaponStationsPanel", missing);
            CheckFieldType(UnitControlRefs.UnitDebugLookAtPanel, typeof(GameObject), "UnitDebug.lookAtPanel", missing);
        }
        catch (TypeLoadException ex)
        {
            ModLog.WarnOnce("GameRefs.UnitControlRefs", ex);
        }

        if (missing.Count > 0)
            ModLog.WarnOnce("GameRefs.Missing",
                "Reflected member(s) missing or signature changed (" + missing.Count + "): " + string.Join(", ", missing));
    }

    private static void Check(object member, string name, List<string> missing)
    {
        if (member == null) missing.Add(name);
    }

    private static void CheckFieldType(FieldInfo field, Type expected, string name, List<string> missing)
    {
        if (field == null || field.FieldType != expected) missing.Add(name);
    }

    private static void CheckReturnType(MethodInfo method, Type expected, string name, List<string> missing)
    {
        if (method == null || method.ReturnType != expected) missing.Add(name);
    }
}
