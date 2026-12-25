using System;
using System.Collections.Generic;
using System.Linq.Expressions;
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

        public static readonly AccessTools.FieldRef<ConfigFile, Dictionary<ConfigDefinition, string>> ConfigFileOrphanedEntriesRef =
            Reflect.FieldRef<ConfigFile, Dictionary<ConfigDefinition, string>>("<OrphanedEntries>k__BackingField");

        public static readonly FieldInfo ConfigEntryDescription = typeof(ConfigEntryBase).GetField(
            "<Description>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);

        public static readonly AccessTools.FieldRef<ConfigEntryBase, ConfigDescription> ConfigEntryDescriptionRef =
            Reflect.FieldRef<ConfigEntryBase, ConfigDescription>(ConfigEntryDescription);
    }

    internal static class MirageRefs
    {
        public static readonly FieldInfo NetworkIdentitySceneId = Reflect.Field(typeof(NetworkIdentity), "_sceneId");

        public static readonly AccessTools.FieldRef<NetworkIdentity, ulong> NetworkIdentitySceneIdRef =
            Reflect.FieldRef<NetworkIdentity, ulong>(NetworkIdentitySceneId);

        public static readonly FieldInfo NetworkIdentityHasSpawned = Reflect.Field(typeof(NetworkIdentity), "_hasSpawned");

        public static readonly AccessTools.FieldRef<NetworkIdentity, bool> NetworkIdentityHasSpawnedRef =
            Reflect.FieldRef<NetworkIdentity, bool>(NetworkIdentityHasSpawned);

        public static readonly MethodInfo ClientObjectManagerGetSpawnHandler = Reflect.TryMethod(
            typeof(ClientObjectManager), "GetSpawnHandler", new[] { typeof(int) });
    }

    internal static class UrpRefs
    {
        public static readonly FieldInfo CameraDataCachedVolumeStacks = typeof(UniversalAdditionalCameraData).GetField(
            "s_CachedVolumeStacks", BindingFlags.Static | BindingFlags.NonPublic);

        public static readonly AccessTools.FieldRef<List<VolumeStack>> CameraDataCachedVolumeStacksRef =
            StaticFieldRef<List<VolumeStack>>(CameraDataCachedVolumeStacks);

        public static readonly Func<List<VolumeStack>> ReadCachedVolumeStacks =
            CompileStaticFieldGetter<List<VolumeStack>>(CameraDataCachedVolumeStacks);

        public static readonly FieldInfo VolumeManagerDefaultStack = typeof(VolumeManager).GetField(
            "m_DefaultStack", BindingFlags.Instance | BindingFlags.NonPublic);

        public static readonly AccessTools.FieldRef<VolumeManager, VolumeStack> VolumeManagerDefaultStackRef =
            Reflect.FieldRef<VolumeManager, VolumeStack>(VolumeManagerDefaultStack);

        public static readonly Func<object, VolumeStack> ReadVolumeManagerDefaultStack =
            CompileObjectFieldGetter<VolumeStack>(typeof(VolumeManager), VolumeManagerDefaultStack);

        public static readonly MethodInfo CameraDataGetOrCreateVolumeStack = Reflect.TryMethod(
            typeof(UniversalAdditionalCameraData), "GetOrCreateVolumeStack");
    }

    internal static class NativeCore
    {
        public delegate void UnitSetStationTargetsDelegate(Unit unit, byte station, ReadOnlySpan<PersistentID> targets);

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

        public static readonly MethodInfo UnitRpcSetStationTargets = Reflect.TryMethod(
            typeof(Unit), "RpcSetStationTargets");

        public static readonly UnitSetStationTargetsDelegate UnitRpcSetStationTargetsFn =
            Reflect.OpenDelegate<UnitSetStationTargetsDelegate>(UnitRpcSetStationTargets);

        public static readonly AccessTools.FieldRef<LevelInfo, LevelInfo.SkyAnimData> LevelInfoSkyAnimDataRef =
            Reflect.FieldRef<LevelInfo, LevelInfo.SkyAnimData>("skyAnimData");

        public static readonly Type MissileMotorType = AccessTools.Inner(typeof(Missile), "Motor");

        public static readonly MethodInfo MissileMotorBurnout = Reflect.TryMethod(MissileMotorType, "Burnout");

        public static readonly AccessTools.FieldRef<object, ParticleSystem[]> MissileMotorParticleSystems =
            Reflect.FieldRef<ParticleSystem[]>(MissileMotorType, "particleSystems");

        public static readonly AccessTools.FieldRef<object, TrailEmitter[]> MissileMotorTrailEmitters =
            Reflect.FieldRef<TrailEmitter[]>(MissileMotorType, "trailEmitters");

        public static readonly AccessTools.FieldRef<object, AudioSource[]> MissileMotorAudioSources =
            Reflect.FieldRef<AudioSource[]>(MissileMotorType, "audioSources");

        public static readonly FieldInfo MissileMotorActivated = Reflect.Field(MissileMotorType, "activated");

        public static readonly AccessTools.FieldRef<object, bool> MissileMotorActivatedRef =
            Reflect.FieldRef<bool>(MissileMotorType, "activated");

        public static readonly FieldInfo MissileMotorDelayTimer = Reflect.Field(MissileMotorType, "delayTimer");

        public static readonly AccessTools.FieldRef<object, float> MissileMotorDelayTimerRef =
            Reflect.FieldRef<float>(MissileMotorType, "delayTimer");

        public static readonly FieldInfo MissileMotors = Reflect.Field(typeof(Missile), "motors");

        public static readonly Func<Missile, Array> MissileMotorsGetter =
            CompileTypedFieldGetter<Missile, Array>(MissileMotors);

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

        public static readonly AccessTools.FieldRef<Missile, MissileSeeker> MissileSeekerFieldRef =
            Reflect.FieldRef<Missile, MissileSeeker>(MissileSeekerField);

        public static readonly FieldInfo IrSeekerDazzleAmount = Reflect.Field(typeof(IRSeeker), "dazzleAmount");

        public static readonly AccessTools.FieldRef<IRSeeker, float> IrSeekerDazzleAmountRef =
            Reflect.FieldRef<IRSeeker, float>(IrSeekerDazzleAmount);

        public static readonly FieldInfo IrSeekerIRTarget = Reflect.Field(typeof(IRSeeker), "IRTarget");

        public static readonly AccessTools.FieldRef<IRSeeker, IRSource> IrSeekerIRTargetRef =
            Reflect.FieldRef<IRSeeker, IRSource>(IrSeekerIRTarget);

        public static readonly MethodInfo IrSeekerLoseLock = Reflect.TryMethod(typeof(IRSeeker), "LoseLock", Type.EmptyTypes);

        public static readonly Action<IRSeeker> IrSeekerLoseLockFn = Reflect.OpenAction<IRSeeker>(IrSeekerLoseLock);

        public static readonly MethodInfo MissileNetworkTransformApplySnapshot = Reflect.TryMethod(
            typeof(MissileNetworkTransform), "ApplySnapshot");

        public static readonly Type ThreatListMissileAlarmType = AccessTools.Inner(typeof(ThreatList), "MissileAlarm");

        public static readonly FieldInfo ThreatListMissileAlarmAlertClip = Reflect.Field(
            ThreatListMissileAlarmType, "alertClip");

        public static readonly Func<object, object> ThreatAlertInfoAlertFn =
            CompileObjectFieldGetter<object>(ThreatListMissileAlarmType, ThreatListMissileAlarmAlertClip);

        public static readonly MethodInfo ThreatListOnMissileWarning = Reflect.TryMethod(
            typeof(ThreatList), "ThreatList_OnMissileWarning");

        public static readonly Type NavLightType = AccessTools.Inner(typeof(NavLights), "NavLight");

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

        public static readonly Action<MapBuilding> MapBuildingSpawnDestroyedPrefabFn =
            Reflect.OpenAction<MapBuilding>(MapBuildingSpawnDestroyedPrefab);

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

        public static readonly AccessTools.FieldRef<MushroomCloud, float> MushroomCloudYieldRef =
            Reflect.FieldRef<MushroomCloud, float>(MushroomCloudYield);

        public static readonly FieldInfo MushroomCloudScaleAdjust = Reflect.Field(
            typeof(MushroomCloud), "scaleAdjust");

        public static readonly AccessTools.FieldRef<MushroomCloud, float> MushroomCloudScaleAdjustRef =
            Reflect.FieldRef<MushroomCloud, float>(MushroomCloudScaleAdjust);

        public static readonly FieldInfo UnitPartArmorProperties = Reflect.Field(
            typeof(UnitPart), "armorProperties");

        public static readonly AccessTools.FieldRef<UnitPart, ArmorProperties> UnitPartArmorPropertiesRef =
            Reflect.FieldRef<UnitPart, ArmorProperties>(UnitPartArmorProperties);

        public static readonly MethodInfo ReflectionProbeRenderProbe = Reflect.TryMethod(
            typeof(ReflectionProbe), nameof(ReflectionProbe.RenderProbe), Type.EmptyTypes);

        public static readonly MethodInfo FuelTankIgnitionEffects = Reflect.TryMethod(
            typeof(FuelTank), nameof(FuelTank.IgnitionEffects));

        public static readonly MethodInfo FuelTankFireball = Reflect.TryMethod(
            typeof(FuelTank), nameof(FuelTank.Fireball));

        public static readonly MethodInfo FuelTankPunctureTank = Reflect.TryMethod(
            typeof(FuelTank), nameof(FuelTank.PunctureTank));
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
    }

    // Runtime ground-vehicle templates (Features/Aircraft Ground*): config of stock vehicles, turrets, sensors and weapons.
    internal static class GroundRefs
    {
        public static readonly FieldInfo VehicleMobile = Reflect.Field(typeof(GroundVehicle), "mobile");
        public static readonly AccessTools.FieldRef<GroundVehicle, bool> VehicleMobileRef =
            Reflect.FieldRef<GroundVehicle, bool>(VehicleMobile);
        public static readonly FieldInfo VehicleTopSpeedOnroad = GroundPathingRefs.GroundVehicleTopSpeedOnroad;
        public static readonly AccessTools.FieldRef<GroundVehicle, float> VehicleTopSpeedOnroadRef =
            GroundPathingRefs.GroundVehicleTopSpeedOnroadRef;
        public static readonly FieldInfo VehicleTopSpeedOffroad = GroundPathingRefs.GroundVehicleTopSpeedOffroad;
        public static readonly AccessTools.FieldRef<GroundVehicle, float> VehicleTopSpeedOffroadRef =
            GroundPathingRefs.GroundVehicleTopSpeedOffroadRef;
        public static readonly FieldInfo VehicleAcceleration = Reflect.Field(typeof(GroundVehicle), "acceleration");
        public static readonly AccessTools.FieldRef<GroundVehicle, float> VehicleAccelerationRef =
            Reflect.FieldRef<GroundVehicle, float>(VehicleAcceleration);
        public static readonly FieldInfo VehicleSuspensionTravel = GroundPathingRefs.GroundVehicleSuspensionTravel;
        public static readonly AccessTools.FieldRef<GroundVehicle, float> VehicleSuspensionTravelRef =
            GroundPathingRefs.GroundVehicleSuspensionTravelRef;
        public static readonly FieldInfo VehicleSpringRate = GroundPathingRefs.GroundVehicleSpringRate;
        public static readonly AccessTools.FieldRef<GroundVehicle, float> VehicleSpringRateRef =
            GroundPathingRefs.GroundVehicleSpringRateRef;
        public static readonly FieldInfo VehicleDampingRate = GroundPathingRefs.GroundVehicleDampingRate;
        public static readonly AccessTools.FieldRef<GroundVehicle, float> VehicleDampingRateRef =
            GroundPathingRefs.GroundVehicleDampingRateRef;
        public static readonly FieldInfo VehicleWheels = GroundPathingRefs.GroundVehicleWheels;
        public static readonly AccessTools.FieldRef<GroundVehicle, GameObject[]> VehicleWheelsRef =
            GroundPathingRefs.GroundVehicleWheelsRef;
        public static readonly FieldInfo VehicleWheelRadius = Reflect.Field(typeof(GroundVehicle), "wheelRadius");
        public static readonly AccessTools.FieldRef<GroundVehicle, float> VehicleWheelRadiusRef =
            Reflect.FieldRef<GroundVehicle, float>(VehicleWheelRadius);
        public static readonly FieldInfo VehicleTracks = GroundPathingRefs.GroundVehicleTracks;
        public static readonly AccessTools.FieldRef<GroundVehicle, Renderer> VehicleTracksRef =
            GroundPathingRefs.GroundVehicleTracksRef;
        public static readonly FieldInfo VehicleWreckage = Reflect.Field(typeof(GroundVehicle), "wreckage");
        public static readonly AccessTools.FieldRef<GroundVehicle, GameObject> VehicleWreckageRef =
            Reflect.FieldRef<GroundVehicle, GameObject>(VehicleWreckage);
        public static readonly FieldInfo VehicleDeployableParts = Reflect.Field(typeof(GroundVehicle), "deployableParts");
        public static readonly Func<GroundVehicle, Array> VehicleDeployablePartsGetter =
            CompileTypedFieldGetter<GroundVehicle, Array>(VehicleDeployableParts);

        public static readonly Type DeployablePartType = AccessTools.Inner(typeof(GroundVehicle), "DeployablePart");
        public static readonly FieldInfo DeployTransform = Reflect.Field(DeployablePartType, "transform");
        public static readonly FieldInfo DeployRate = Reflect.Field(DeployablePartType, "deployRate");
        public static readonly FieldInfo DeployAngleStowed = Reflect.Field(DeployablePartType, "angleStowed");
        public static readonly FieldInfo DeployAngleDeployed = Reflect.Field(DeployablePartType, "angleDeployed");
        public static readonly FieldInfo DeployPositionStowed = Reflect.Field(DeployablePartType, "positionStowed");
        public static readonly FieldInfo DeployPositionDeployed = Reflect.Field(DeployablePartType, "positionDeployed");
        public static readonly FieldInfo DeployDisableWhenStowed = Reflect.Field(DeployablePartType, "disableWhenStowed");
        public static readonly FieldInfo DeployRadar = Reflect.Field(DeployablePartType, "radar");
        public static readonly FieldInfo DeployTurret = Reflect.Field(DeployablePartType, "turret");
        public static readonly FieldInfo DeployCollider = Reflect.Field(DeployablePartType, "collider");

        public static readonly FieldInfo TurretTargetDetectors = Reflect.Field(typeof(Turret), "targetDetectors");
        public static readonly AccessTools.FieldRef<Turret, List<TargetDetector>> TurretTargetDetectorsRef =
            Reflect.FieldRef<Turret, List<TargetDetector>>(TurretTargetDetectors);
        public static readonly FieldInfo TurretWeaponStations = Reflect.Field(typeof(Turret), "weaponStations");
        public static readonly AccessTools.FieldRef<Turret, WeaponStation[]> TurretWeaponStationsRef =
            Reflect.FieldRef<Turret, WeaponStation[]>(TurretWeaponStations);
        public static readonly FieldInfo TurretTraverseRate = Reflect.Field(typeof(Turret), "traverseRate");
        public static readonly AccessTools.FieldRef<Turret, float> TurretTraverseRateRef =
            Reflect.FieldRef<Turret, float>(TurretTraverseRate);
        public static readonly FieldInfo TurretTraverseRange = Reflect.Field(typeof(Turret), "traverseRange");
        public static readonly AccessTools.FieldRef<Turret, float> TurretTraverseRangeRef =
            Reflect.FieldRef<Turret, float>(TurretTraverseRange);
        public static readonly FieldInfo TurretMinElevation = Reflect.Field(typeof(Turret), "minElevation");
        public static readonly AccessTools.FieldRef<Turret, float> TurretMinElevationRef =
            Reflect.FieldRef<Turret, float>(TurretMinElevation);
        public static readonly FieldInfo TurretMaxElevation = Reflect.Field(typeof(Turret), "maxElevation");
        public static readonly AccessTools.FieldRef<Turret, float> TurretMaxElevationRef =
            Reflect.FieldRef<Turret, float>(TurretMaxElevation);
        public static readonly FieldInfo TurretElevationTransform = Reflect.Field(typeof(Turret), "elevationTransform");
        public static readonly AccessTools.FieldRef<Turret, Transform> TurretElevationTransformRef =
            Reflect.FieldRef<Turret, Transform>(TurretElevationTransform);
        public static readonly FieldInfo TurretTargetRange = Reflect.Field(typeof(Turret), "targetRange");
        public static readonly AccessTools.FieldRef<Turret, float> TurretTargetRangeRef =
            Reflect.FieldRef<Turret, float>(TurretTargetRange);

        public static readonly FieldInfo DetectorScanner = Reflect.Field(typeof(TargetDetector), "scanner");
        public static readonly AccessTools.FieldRef<TargetDetector, Transform> DetectorScannerRef =
            Reflect.FieldRef<TargetDetector, Transform>(DetectorScanner);
        public static readonly FieldInfo DetectorVisualRange = Reflect.Field(typeof(TargetDetector), "visualRange");
        public static readonly AccessTools.FieldRef<TargetDetector, float> DetectorVisualRangeRef =
            Reflect.FieldRef<TargetDetector, float>(DetectorVisualRange);
        public static readonly FieldInfo DetectorRotators = Reflect.Field(typeof(TargetDetector), "rotators");
        public static readonly Type RotatorType = AccessTools.Inner(typeof(TargetDetector), "Rotator");
        public static readonly FieldInfo RotatorTransform = Reflect.Field(RotatorType, "transform");

        public static readonly FieldInfo GunFireRate = Reflect.Field(typeof(Gun), "fireRate");
        public static readonly AccessTools.FieldRef<Gun, float> GunFireRateRef =
            Reflect.FieldRef<Gun, float>(GunFireRate);
        public static readonly FieldInfo GunMuzzles = Reflect.Field(typeof(Gun), "muzzles");
        public static readonly AccessTools.FieldRef<Gun, Transform[]> GunMuzzlesRef =
            Reflect.FieldRef<Gun, Transform[]>(GunMuzzles);
        public static readonly FieldInfo GunMuzzleParticles = Reflect.Field(typeof(Gun), "muzzleParticles");
        public static readonly AccessTools.FieldRef<Gun, ParticleSystem[]> GunMuzzleParticlesRef =
            Reflect.FieldRef<Gun, ParticleSystem[]>(GunMuzzleParticles);

        public static readonly FieldInfo LauncherFireInterval = Reflect.Field(typeof(MissileLauncher), "fireInterval");
        public static readonly AccessTools.FieldRef<MissileLauncher, float> LauncherFireIntervalRef =
            Reflect.FieldRef<MissileLauncher, float>(LauncherFireInterval);
        public static readonly FieldInfo LauncherReloadTime = Reflect.Field(typeof(MissileLauncher), "reloadTime");
        public static readonly AccessTools.FieldRef<MissileLauncher, float> LauncherReloadTimeRef =
            Reflect.FieldRef<MissileLauncher, float>(LauncherReloadTime);
        public static readonly FieldInfo LauncherLaunchTransforms = Reflect.Field(typeof(MissileLauncher), "launchTransforms");
        public static readonly AccessTools.FieldRef<MissileLauncher, Transform[]> LauncherLaunchTransformsRef =
            Reflect.FieldRef<MissileLauncher, Transform[]>(LauncherLaunchTransforms);
        public static readonly FieldInfo LauncherEjectionVelocity = Reflect.Field(typeof(MissileLauncher), "ejectionVelocity");
        public static readonly AccessTools.FieldRef<MissileLauncher, Vector3> LauncherEjectionVelocityRef =
            Reflect.FieldRef<MissileLauncher, Vector3>(LauncherEjectionVelocity);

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

        public static readonly MethodInfo FactionHqGetTargetsWithinCone = Reflect.TryMethod(
            typeof(FactionHQ), nameof(FactionHQ.GetTargetsWithinCone));

        public static readonly MethodInfo CaptureCheckForCapture = Reflect.TryMethod(
            typeof(Capture), nameof(Capture.CheckForCapture), new[] { typeof(float) });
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

        public static readonly AccessTools.FieldRef<GroundVehicle, bool> GroundVehicleCommandedDestinationRef =
            Reflect.FieldRef<GroundVehicle, bool>(GroundVehicleCommandedDestination);

        public static readonly AccessTools.FieldRef<GroundVehicle, bool> GroundVehicleNetworkStationaryRef =
            Reflect.FieldRef<GroundVehicle, bool>("networkStationary");

        public static readonly AccessTools.FieldRef<GroundVehicle, bool> GroundVehicleHoldPositionRef =
            Reflect.FieldRef<GroundVehicle, bool>("holdPosition");

        public static readonly AccessTools.FieldRef<GroundVehicle, bool> GroundVehicleResetStationaryRef =
            Reflect.FieldRef<GroundVehicle, bool>("resetStationary");

        public static readonly AccessTools.FieldRef<GroundVehicle, bool> GroundVehicleSlungRef =
            Reflect.FieldRef<GroundVehicle, bool>("slung");

        public static readonly AccessTools.FieldRef<GroundVehicle, PathfindingAgent> GroundVehiclePathfinderRef =
            Reflect.FieldRef<GroundVehicle, PathfindingAgent>("pathfinder");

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

        public static readonly Action<GroundVehicle> GroundVehicleUpdateObstaclesFn =
            Reflect.OpenAction<GroundVehicle>(GroundVehicleUpdateObstacles);

        public static readonly FieldInfo GroundVehicleWheels = Reflect.Field(typeof(GroundVehicle), "wheels");

        public static readonly AccessTools.FieldRef<GroundVehicle, GameObject[]> GroundVehicleWheelsRef =
            Reflect.FieldRef<GroundVehicle, GameObject[]>(GroundVehicleWheels);

        public static readonly FieldInfo GroundVehicleTracks = Reflect.Field(typeof(GroundVehicle), "tracks");

        public static readonly AccessTools.FieldRef<GroundVehicle, Renderer> GroundVehicleTracksRef =
            Reflect.FieldRef<GroundVehicle, Renderer>(GroundVehicleTracks);

        public static readonly FieldInfo GroundVehicleSpringRate = Reflect.Field(typeof(GroundVehicle), "springRate");

        public static readonly AccessTools.FieldRef<GroundVehicle, float> GroundVehicleSpringRateRef =
            Reflect.FieldRef<GroundVehicle, float>(GroundVehicleSpringRate);

        public static readonly FieldInfo GroundVehicleDampingRate = Reflect.Field(typeof(GroundVehicle), "dampingRate");

        public static readonly AccessTools.FieldRef<GroundVehicle, float> GroundVehicleDampingRateRef =
            Reflect.FieldRef<GroundVehicle, float>(GroundVehicleDampingRate);

        public static readonly FieldInfo GroundVehicleSuspensionTravel = Reflect.Field(typeof(GroundVehicle), "suspensionTravel");

        public static readonly AccessTools.FieldRef<GroundVehicle, float> GroundVehicleSuspensionTravelRef =
            Reflect.FieldRef<GroundVehicle, float>(GroundVehicleSuspensionTravel);

        public static readonly FieldInfo GroundVehicleTopSpeedOnroad = Reflect.Field(typeof(GroundVehicle), "topSpeedOnroad");

        public static readonly AccessTools.FieldRef<GroundVehicle, float> GroundVehicleTopSpeedOnroadRef =
            Reflect.FieldRef<GroundVehicle, float>(GroundVehicleTopSpeedOnroad);

        public static readonly FieldInfo GroundVehicleTopSpeedOffroad = Reflect.Field(typeof(GroundVehicle), "topSpeedOffroad");

        public static readonly AccessTools.FieldRef<GroundVehicle, float> GroundVehicleTopSpeedOffroadRef =
            Reflect.FieldRef<GroundVehicle, float>(GroundVehicleTopSpeedOffroad);
    }

    // Isolated from TheaterAndAiRefs for the same CoreCLR offline probe safety as GroundPathingRefs.
    internal static class LobotomyRefs
    {
        // NetworkTransform server cadence LOD (explicitly qualified against Mirage.NetworkTransformBase)
        public static readonly MethodInfo NetworkTransformTimeToUpdate = Reflect.TryMethod(
            typeof(NuclearOption.NetworkTransforms.NetworkTransformBase),
            nameof(NuclearOption.NetworkTransforms.NetworkTransformBase.TimeToUpdate),
            new[] { typeof(double) });

        public static readonly AccessTools.FieldRef<NuclearOption.NetworkTransforms.NetworkTransformBase, double> NetworkTransformNextUpdateRef =
            Reflect.FieldRef<NuclearOption.NetworkTransforms.NetworkTransformBase, double>("nextUpdate");

        // Sensor, turret cone-scan, and vanilla dead ThreatTracker loop
        public static readonly MethodInfo TargetDetectorVisualCheck = Reflect.TryMethod(
            typeof(TargetDetector), "VisualCheck", Type.EmptyTypes);

        public static readonly AccessTools.FieldRef<TargetDetector, bool> TargetDetectorActivatedRef =
            Reflect.FieldRef<TargetDetector, bool>("activated");

        public static readonly MethodInfo TurretFireSupportTargetSearch = Reflect.TryMethod(
            typeof(Turret), "FireSupportTargetSearch", Type.EmptyTypes);

        public static readonly MethodInfo ThreatTrackerCheckThreats = Reflect.TryMethod(
            typeof(ThreatTracker), nameof(ThreatTracker.CheckThreats), Type.EmptyTypes);

        // AI Aircraft simple-physics bubble & FactionHQ auto-deploy intercept
        public static readonly MethodInfo AircraftCheckRadarAlt = Reflect.TryMethod(
            typeof(Aircraft), nameof(Aircraft.CheckRadarAlt), Type.EmptyTypes);

        public static readonly MethodInfo AircraftSetPhysicsMode = Reflect.TryMethod(
            typeof(Aircraft), nameof(Aircraft.SetPhysicsMode), new[] { typeof(bool) });

        public static readonly MethodInfo FactionHqDeployAiAircraft = Reflect.TryMethod(
            typeof(FactionHQ), "DeployAIAircraft", Type.EmptyTypes);

        // Shared PilotBaseState zero-boxing accessors & delegates
        public static readonly AccessTools.FieldRef<PilotBaseState, Aircraft> PilotBaseStateAircraftRef =
            Reflect.FieldRef<PilotBaseState, Aircraft>("aircraft");

        public static readonly AccessTools.FieldRef<PilotBaseState, MissileWarning> PilotBaseStateMissileWarningRef =
            Reflect.FieldRef<PilotBaseState, MissileWarning>("missileWarningSystem");

        public static readonly AccessTools.FieldRef<PilotBaseState, PilotBaseState.FuelChecker> PilotBaseStateFuelCheckerRef =
            Reflect.FieldRef<PilotBaseState, PilotBaseState.FuelChecker>("fuelChecker");

        public static readonly Type PilotBaseStateFuelCheckerType = AccessTools.Inner(
            typeof(PilotBaseState), "FuelChecker");

        public static readonly MethodInfo FuelCheckerHasEnoughFuel = Reflect.TryMethod(
            PilotBaseStateFuelCheckerType, "HasEnoughFuel", Type.EmptyTypes);

        public static readonly Func<PilotBaseState.FuelChecker, bool> FuelCheckerHasEnoughFuelFn =
            Reflect.OpenDelegate<Func<PilotBaseState.FuelChecker, bool>>(FuelCheckerHasEnoughFuel);

        public static readonly MethodInfo PilotBaseStateFindNearestAirbase = Reflect.TryMethod(
            typeof(PilotBaseState), "FindNearestAirbase", Type.EmptyTypes);

        public static readonly Action<PilotBaseState> PilotBaseStateFindNearestAirbaseFn =
            Reflect.OpenAction<PilotBaseState>(PilotBaseStateFindNearestAirbase);

        public static readonly MethodInfo AiPilotCombatChooseEvadeMode = Reflect.TryMethod(
            typeof(AIPilotCombatModes), "ChooseEvadeMode", Type.EmptyTypes);

        public static readonly Action<AIPilotCombatModes> AiPilotCombatChooseEvadeModeFn =
            Reflect.OpenAction<AIPilotCombatModes>(AiPilotCombatChooseEvadeMode);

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

        public static readonly Action<AIPilotCombatModes> AiPilotCombatEjectionCheckFn =
            Reflect.OpenAction<AIPilotCombatModes>(AiPilotCombatEjectionCheck);

        public static readonly AccessTools.FieldRef<AIPilotCombatModes, List<Missile>> AiPilotCombatMissileAlertsRef =
            Reflect.FieldRef<AIPilotCombatModes, List<Missile>>("missileAlerts");

        // Rotary AIHeloCombatState hooks
        public static readonly MethodInfo AiHeloCombatOn10s = Reflect.TryMethod(
            typeof(AIHeloCombatState), "AIHeloCombatState_On10sInterval", Type.EmptyTypes);

        public static readonly MethodInfo AiHeloCombatOn5s = Reflect.TryMethod(
            typeof(AIHeloCombatState), "AIHeloCombatState_On5sInterval", Type.EmptyTypes);

        public static readonly MethodInfo AiHeloCombatOn1s = Reflect.TryMethod(
            typeof(AIHeloCombatState), "AIHeloCombatState_On1sInterval", Type.EmptyTypes);

        public static readonly Action<AIHeloCombatState> AiHeloCombatOn1sFn =
            Reflect.OpenAction<AIHeloCombatState>(AiHeloCombatOn1s);

        public static readonly MethodInfo AiHeloCombatFixedUpdate = Reflect.TryMethod(
            typeof(AIHeloCombatState), nameof(AIHeloCombatState.FixedUpdateState), new[] { typeof(Pilot) });

        public static readonly MethodInfo AiHeloCombatAssessHqTargets = Reflect.TryMethod(
            typeof(AIHeloCombatState), "AssessHQTargets", Type.EmptyTypes);

        public static readonly MethodInfo AiHeloCombatEjectionCheck = Reflect.TryMethod(
            typeof(AIHeloCombatState), "EjectionCheck", Type.EmptyTypes);

        public static readonly Action<AIHeloCombatState> AiHeloCombatEjectionCheckFn =
            Reflect.OpenAction<AIHeloCombatState>(AiHeloCombatEjectionCheck);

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

        public static readonly AccessTools.FieldRef<CombatHUD, TextMeshProUGUI> CombatHudCountermeasureNameRef =
            Reflect.FieldRef<CombatHUD, TextMeshProUGUI>(CombatHudCountermeasureName);

        public static readonly FieldInfo CombatHudCountermeasureAmmo = Reflect.Field(
            typeof(CombatHUD), "countermeasureAmmo");

        public static readonly AccessTools.FieldRef<CombatHUD, TextMeshProUGUI> CombatHudCountermeasureAmmoRef =
            Reflect.FieldRef<CombatHUD, TextMeshProUGUI>(CombatHudCountermeasureAmmo);

        public static readonly MethodInfo CombatHudTargetSelect = Reflect.TryMethod(
            typeof(CombatHUD), "TargetSelect", new[] { typeof(bool) });

        public static readonly FieldInfo CombatHudDrawUnitMarkers = Reflect.Field(
            typeof(CombatHUD), "_drawUnitMarkers");

        public static readonly AccessTools.FieldRef<CombatHUD, bool> CombatHudDrawUnitMarkersRef =
            Reflect.FieldRef<CombatHUD, bool>(CombatHudDrawUnitMarkers);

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
        public static readonly AccessTools.FieldRef<GroundVehicle, bool> GroundVehicleAnchoredRef =
            Reflect.FieldRef<GroundVehicle, bool>(GroundVehicleAnchored);
        public static readonly FieldInfo GroundVehicleResetStationary = Reflect.Field(typeof(GroundVehicle), "resetStationary");
        public static readonly AccessTools.FieldRef<GroundVehicle, bool> GroundVehicleResetStationaryRef =
            GroundPathingRefs.GroundVehicleResetStationaryRef;
        public static readonly FieldInfo GroundVehicleCommandedDestination = GroundPathingRefs.GroundVehicleCommandedDestination;
        public static readonly AccessTools.FieldRef<GroundVehicle, bool> GroundVehicleCommandedDestinationRef =
            GroundPathingRefs.GroundVehicleCommandedDestinationRef;
        public static readonly FieldInfo GroundVehicleNavigateToObjectives = Reflect.Field(typeof(GroundVehicle), "navigateToObjectives");
        public static readonly AccessTools.FieldRef<GroundVehicle, bool> GroundVehicleNavigateToObjectivesRef =
            Reflect.FieldRef<GroundVehicle, bool>(GroundVehicleNavigateToObjectives);
        public static readonly MethodInfo GroundVehicleDeployParts = Reflect.TryMethod(typeof(GroundVehicle), "DeployParts", new[] { typeof(bool) });
        public static readonly Func<GroundVehicle, bool, UniTask> GroundVehicleDeployPartsFn =
            Reflect.OpenDelegate<Func<GroundVehicle, bool, UniTask>>(GroundVehicleDeployParts);

        public static readonly Type MobileArtilleryAiStateType = AccessTools.Inner(typeof(MobileArtilleryAI), "AIState");
        public static readonly FieldInfo MobileArtilleryCurrentState = Reflect.Field(typeof(MobileArtilleryAI), "currentState");
        public static readonly AccessTools.FieldRef<MobileArtilleryAI, GroundVehicle> MobileArtilleryVehicleRef =
            Reflect.FieldRef<MobileArtilleryAI, GroundVehicle>("vehicle");
        public static readonly MethodInfo MobileArtilleryTargetSearch = Reflect.TryMethod(typeof(MobileArtilleryAI), "TargetSearch", Type.EmptyTypes);
        public static readonly Func<MobileArtilleryAI, UniTask> MobileArtilleryTargetSearchFn =
            Reflect.OpenDelegate<Func<MobileArtilleryAI, UniTask>>(MobileArtilleryTargetSearch);
        public static readonly MethodInfo MobileArtilleryDriveToDestination = Reflect.TryMethod(typeof(MobileArtilleryAI), "DriveToDestination", Type.EmptyTypes);

        public static readonly AccessTools.FieldRef<RearmVehicleAI, GroundVehicle> RearmVehicleAiVehicleRef =
            Reflect.FieldRef<RearmVehicleAI, GroundVehicle>("vehicle");
        public static readonly MethodInfo RearmVehicleAiDriveMission = Reflect.TryMethod(typeof(RearmVehicleAI), "DriveRearmMission", Type.EmptyTypes);

        public static readonly AccessTools.FieldRef<WreckCollector, Unit> WreckCollectorAttachedUnitRef =
            Reflect.FieldRef<WreckCollector, Unit>("attachedUnit");
        public static readonly MethodInfo WreckCollectorFindWreck = Reflect.TryMethod(typeof(WreckCollector), "FindWreck", Type.EmptyTypes);
        public static readonly MethodInfo WreckCollectorFindDepot = Reflect.TryMethod(typeof(WreckCollector), "FindDepot", Type.EmptyTypes);

        public static readonly FieldInfo UnitCommandTarget = Reflect.Field(typeof(UnitCommand), "target");
        public static readonly AccessTools.FieldRef<UnitCommand, ICommandable> UnitCommandTargetRef =
            Reflect.FieldRef<UnitCommand, ICommandable>(UnitCommandTarget);

        // Naval ShipAI & AssaultCarrierAI internals
        public static readonly FieldInfo ShipAiShip = Reflect.Field(typeof(ShipAI), "ship");
        public static readonly AccessTools.FieldRef<ShipAI, Ship> ShipAiShipRef =
            Reflect.FieldRef<ShipAI, Ship>(ShipAiShip);
        public static readonly MethodInfo ShipAiSteer = Reflect.TryMethod(typeof(ShipAI), "Steer", Type.EmptyTypes);
        public static readonly MethodInfo ShipAiDelayedUpdate = Reflect.TryMethod(typeof(ShipAI), "ShipAI_DelayedUpdate", Type.EmptyTypes);

        public static readonly MethodInfo AssaultCarrierAiUpdate = Reflect.TryMethod(typeof(AssaultCarrierAI), "Update", Type.EmptyTypes);

        // Turret, FireControl, Radar & Unit combat internals
        public static readonly FieldInfo TurretManual = Reflect.Field(typeof(Turret), "manual");
        public static readonly AccessTools.FieldRef<Turret, bool> TurretManualRef =
            Reflect.FieldRef<Turret, bool>(TurretManual);
        public static readonly FieldInfo TurretStowed = Reflect.Field(typeof(Turret), "stowed");
        public static readonly AccessTools.FieldRef<Turret, bool> TurretStowedRef =
            Reflect.FieldRef<Turret, bool>(TurretStowed);
        public static readonly FieldInfo TurretOnlyDefensive = Reflect.Field(typeof(Turret), "onlyDefensive");
        public static readonly AccessTools.FieldRef<Turret, bool> TurretOnlyDefensiveRef =
            Reflect.FieldRef<Turret, bool>(TurretOnlyDefensive);
        public static readonly FieldInfo TurretFiresWithoutAiming = Reflect.Field(typeof(Turret), "firesWithoutAiming");
        public static readonly AccessTools.FieldRef<Turret, bool> TurretFiresWithoutAimingRef =
            Reflect.FieldRef<Turret, bool>(TurretFiresWithoutAiming);
        public static readonly FieldInfo TurretAimSafetyWeapon = Reflect.Field(typeof(Turret), "aimSafetyWeapon");
        public static readonly AccessTools.FieldRef<Turret, Weapon> TurretAimSafetyWeaponRef =
            Reflect.FieldRef<Turret, Weapon>(TurretAimSafetyWeapon);
        public static readonly MethodInfo TurretDatalinkTargetSearch = Reflect.TryMethod(typeof(Turret), "DatalinkTargetSearch", Type.EmptyTypes);

        public static readonly FieldInfo FireControlAttachedUnit = Reflect.Field(typeof(FireControl), "attachedUnit");
        public static readonly AccessTools.FieldRef<FireControl, Unit> FireControlAttachedUnitRef =
            Reflect.FieldRef<FireControl, Unit>(FireControlAttachedUnit);
        public static readonly MethodInfo FireControlHqTargetAssessment = Reflect.TryMethod(typeof(FireControl), "HQTargetAssessment", Type.EmptyTypes);
        public static readonly MethodInfo FireControlDistributeTurretTargets = Reflect.TryMethod(typeof(FireControl), "DistributeTurretTargets", Type.EmptyTypes);
        public static readonly MethodInfo FireControlStrategicTargetCheck = Reflect.TryMethod(typeof(FireControl), "StrategicTargetCheck", Type.EmptyTypes);
        public static readonly MethodInfo FireControlPlanSalvo = Reflect.TryMethod(typeof(FireControl), "PlanSalvo", Type.EmptyTypes);

        public static readonly FieldInfo RadarGuidedMissiles = Reflect.Field(typeof(Radar), "guidedMissiles");
        public static readonly AccessTools.FieldRef<Radar, List<Missile>> RadarGuidedMissilesRef =
            Reflect.FieldRef<Radar, List<Missile>>(RadarGuidedMissiles);

        public static readonly MethodInfo UnitHitOnPhysicsFrame = Reflect.TryMethod(
            typeof(Unit), "HitOnPhysicsFrame",
            new[] { typeof(Unit), typeof(Vector3), typeof(Vector3), typeof(byte) });

        // Camera, HUD, Map, Radial & Player/Pilot internals
        public static readonly MethodInfo CameraOrbitStateAnyMoveInput = Reflect.TryMethod(typeof(CameraOrbitState), "AnyMoveInput", Type.EmptyTypes);
        public static readonly MethodInfo CameraChaseStateAnyMoveInput = Reflect.TryMethod(typeof(CameraChaseState), "AnyMoveInput", Type.EmptyTypes);

        public static readonly MethodInfo ExtraUiInputUpdate = Reflect.TryMethod(typeof(ExtraUiInput), "Update", Type.EmptyTypes);

        public static readonly MethodInfo PlayerRemoveAircraftAuthority = Reflect.TryMethod(
            typeof(NuclearOption.Networking.Player), "RemoveAircraftAuthority", new[] { typeof(Aircraft) });
        public static readonly Action<NuclearOption.Networking.Player, Aircraft> PlayerRemoveAircraftAuthorityFn =
            Reflect.OpenAction<NuclearOption.Networking.Player, Aircraft>(PlayerRemoveAircraftAuthority);

        public static readonly MethodInfo UnitDebugOnFollowingUnitSet = Reflect.TryMethod(typeof(UnitDebug), "UnitDebug_OnFollowingUnitSet", new[] { typeof(Unit) });
        public static readonly MethodInfo UnitDebugUpdate = Reflect.TryMethod(typeof(UnitDebug), "Update", Type.EmptyTypes);
        public static readonly FieldInfo UnitDebugMainPanel = Reflect.Field(typeof(UnitDebug), "mainPanel");
        public static readonly AccessTools.FieldRef<UnitDebug, GameObject> UnitDebugMainPanelRef =
            Reflect.FieldRef<UnitDebug, GameObject>(UnitDebugMainPanel);
        public static readonly FieldInfo UnitDebugWeaponStationsPanel = Reflect.Field(typeof(UnitDebug), "weaponStationsPanel");
        public static readonly AccessTools.FieldRef<UnitDebug, GameObject> UnitDebugWeaponStationsPanelRef =
            Reflect.FieldRef<UnitDebug, GameObject>(UnitDebugWeaponStationsPanel);
        public static readonly FieldInfo UnitDebugLookAtPanel = Reflect.Field(typeof(UnitDebug), "lookAtPanel");
        public static readonly AccessTools.FieldRef<UnitDebug, GameObject> UnitDebugLookAtPanelRef =
            Reflect.FieldRef<UnitDebug, GameObject>(UnitDebugLookAtPanel);
    }

    internal static class EditorRefs
    {
        public static readonly Type EditorCursorType = AccessTools.TypeByName(
            "NuclearOption.MissionEditorScripts.EditorCursor");

        public static readonly MethodInfo EditorCursorSetUnitColor = Reflect.TryMethod(
            EditorCursorType, "SetUnitColor");
    }

    // Member access by name for ContentPack fix-ups: the type and member names come from the pack manifest, not from code.
    // Compiled (Type, memberName) getter and setter delegates eliminate repeated BaseType reflection walks across fixup targets.
    internal static class ContentRefs
    {
        private const BindingFlags Declared =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        private const int MaxCachedAccessors = 1024;

        private readonly struct MemberKey : IEquatable<MemberKey>
        {
            public readonly Type Type;
            public readonly string Name;

            public MemberKey(Type type, string name)
            {
                Type = type;
                Name = name;
            }

            public bool Equals(MemberKey other) =>
                ReferenceEquals(Type, other.Type) && string.Equals(Name, other.Name, StringComparison.Ordinal);

            public override bool Equals(object obj) => obj is MemberKey other && Equals(other);

            public override int GetHashCode() =>
                unchecked(((Type != null ? Type.GetHashCode() : 0) * 397) ^ StringComparer.Ordinal.GetHashCode(Name));
        }

        private static readonly object CacheSync = new object();
        private static readonly Dictionary<MemberKey, Func<object, object>> Getters =
            new Dictionary<MemberKey, Func<object, object>>(128);
        private static readonly Dictionary<MemberKey, Action<object, object>> Setters =
            new Dictionary<MemberKey, Action<object, object>>(128);

        public static Type TypeByName(string assemblyQualifiedName) =>
            string.IsNullOrEmpty(assemblyQualifiedName) ? null : Type.GetType(assemblyQualifiedName, false);

        public static bool TryGet(object target, string name, out object value)
        {
            value = null;
            if (target == null || string.IsNullOrEmpty(name)) return false;
            var key = new MemberKey(target.GetType(), name);
            Func<object, object> getter;
            lock (CacheSync)
            {
                if (!Getters.TryGetValue(key, out getter))
                {
                    if (Getters.Count >= MaxCachedAccessors) Getters.Clear();
                    Getters[key] = getter = BuildGetter(key.Type, name);
                }
            }
            if (getter == null) return false;
            value = getter(target);
            return true;
        }

        public static bool TrySet(object target, string name, object value)
        {
            if (target == null || string.IsNullOrEmpty(name)) return false;
            var key = new MemberKey(target.GetType(), name);
            Action<object, object> setter;
            lock (CacheSync)
            {
                if (!Setters.TryGetValue(key, out setter))
                {
                    if (Setters.Count >= MaxCachedAccessors) Setters.Clear();
                    Setters[key] = setter = BuildSetter(key.Type, name);
                }
            }
            if (setter == null) return false;
            setter(target, value);
            return true;
        }

        private static Func<object, object> BuildGetter(Type targetType, string name)
        {
            for (Type type = targetType; type != null; type = type.BaseType)
            {
                FieldInfo field = type.GetField(name, Declared);
                if (field != null) return CompileFieldGetter(type, field);
                PropertyInfo property = type.GetProperty(name, Declared);
                if (property != null && property.CanRead && property.GetIndexParameters().Length == 0)
                    return CompilePropertyGetter(type, property);
            }
            return null;
        }

        private static Action<object, object> BuildSetter(Type targetType, string name)
        {
            for (Type type = targetType; type != null; type = type.BaseType)
            {
                FieldInfo field = type.GetField(name, Declared);
                if (field != null) return CompileFieldSetter(type, field);
                PropertyInfo property = type.GetProperty(name, Declared);
                if (property != null && property.CanWrite && property.GetIndexParameters().Length == 0)
                    return CompilePropertySetter(type, property);
            }
            return null;
        }

        private static Func<object, object> CompileFieldGetter(Type declaringType, FieldInfo field)
        {
            if (!declaringType.IsValueType && !field.FieldType.IsByRef)
            {
                try
                {
                    ParameterExpression target = Expression.Parameter(typeof(object), "t");
                    MemberExpression access = Expression.Field(Expression.Convert(target, declaringType), field);
                    return Expression.Lambda<Func<object, object>>(Expression.Convert(access, typeof(object)), target).Compile();
                }
                catch (Exception ex)
                {
                    ModLog.WarnOnce("ContentRefs.FieldGetter:" + declaringType.Name + "." + field.Name, ex);
                }
            }
            return field.GetValue;
        }

        private static Action<object, object> CompileFieldSetter(Type declaringType, FieldInfo field)
        {
            if (!declaringType.IsValueType && !field.IsInitOnly && !field.FieldType.IsByRef)
            {
                try
                {
                    ParameterExpression target = Expression.Parameter(typeof(object), "t");
                    ParameterExpression val = Expression.Parameter(typeof(object), "v");
                    MemberExpression access = Expression.Field(Expression.Convert(target, declaringType), field);
                    BinaryExpression assign = Expression.Assign(access, Expression.Convert(val, field.FieldType));
                    return Expression.Lambda<Action<object, object>>(assign, target, val).Compile();
                }
                catch (Exception ex)
                {
                    ModLog.WarnOnce("ContentRefs.FieldSetter:" + declaringType.Name + "." + field.Name, ex);
                }
            }
            return field.SetValue;
        }

        private static Func<object, object> CompilePropertyGetter(Type declaringType, PropertyInfo property)
        {
            if (!declaringType.IsValueType && !property.PropertyType.IsByRef)
            {
                try
                {
                    ParameterExpression target = Expression.Parameter(typeof(object), "t");
                    MemberExpression access = Expression.Property(Expression.Convert(target, declaringType), property);
                    return Expression.Lambda<Func<object, object>>(Expression.Convert(access, typeof(object)), target).Compile();
                }
                catch (Exception ex)
                {
                    ModLog.WarnOnce("ContentRefs.PropGetter:" + declaringType.Name + "." + property.Name, ex);
                }
            }
            return t => property.GetValue(t);
        }

        private static Action<object, object> CompilePropertySetter(Type declaringType, PropertyInfo property)
        {
            if (!declaringType.IsValueType && !property.PropertyType.IsByRef)
            {
                try
                {
                    ParameterExpression target = Expression.Parameter(typeof(object), "t");
                    ParameterExpression val = Expression.Parameter(typeof(object), "v");
                    MemberExpression access = Expression.Property(Expression.Convert(target, declaringType), property);
                    BinaryExpression assign = Expression.Assign(access, Expression.Convert(val, property.PropertyType));
                    return Expression.Lambda<Action<object, object>>(assign, target, val).Compile();
                }
                catch (Exception ex)
                {
                    ModLog.WarnOnce("ContentRefs.PropSetter:" + declaringType.Name + "." + property.Name, ex);
                }
            }
            return (t, v) => property.SetValue(t, v);
        }
    }

    private static AccessTools.FieldRef<TField> StaticFieldRef<TField>(FieldInfo field)
    {
        if (field == null || !field.IsStatic) return null;
        try { return AccessTools.StaticFieldRefAccess<TField>(field); }
        catch (Exception ex)
        {
            string owner = field.DeclaringType != null ? field.DeclaringType.Name : "?";
            ModLog.WarnOnce("GameRefs.StaticFieldRef:" + owner + "." + field.Name, ex);
            return null;
        }
    }

    private static Func<TField> CompileStaticFieldGetter<TField>(FieldInfo field)
    {
        if (field == null || !field.IsStatic || !typeof(TField).IsAssignableFrom(field.FieldType)) return null;
        try
        {
            Expression access = Expression.Field(null, field);
            if (field.FieldType != typeof(TField)) access = Expression.Convert(access, typeof(TField));
            return Expression.Lambda<Func<TField>>(access).Compile();
        }
        catch (Exception ex)
        {
            string owner = field.DeclaringType != null ? field.DeclaringType.Name : "?";
            ModLog.WarnOnce("GameRefs.StaticGetter:" + owner + "." + field.Name, ex);
            return null;
        }
    }

    private static Func<object, TField> CompileObjectFieldGetter<TField>(Type declaringType, FieldInfo field)
    {
        if (declaringType == null || field == null || field.IsStatic || !typeof(TField).IsAssignableFrom(field.FieldType))
            return null;
        try
        {
            ParameterExpression target = Expression.Parameter(typeof(object), "t");
            Expression access = Expression.Field(Expression.Convert(target, declaringType), field);
            if (field.FieldType != typeof(TField)) access = Expression.Convert(access, typeof(TField));
            return Expression.Lambda<Func<object, TField>>(access, target).Compile();
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("GameRefs.ObjectGetter:" + declaringType.Name + "." + field.Name, ex);
            return null;
        }
    }

    private static Func<TTarget, TField> CompileTypedFieldGetter<TTarget, TField>(FieldInfo field) where TTarget : class
    {
        if (field == null || field.IsStatic || !typeof(TField).IsAssignableFrom(field.FieldType)) return null;
        try
        {
            ParameterExpression target = Expression.Parameter(typeof(TTarget), "t");
            Expression instance = field.DeclaringType != null && field.DeclaringType != typeof(TTarget)
                ? (Expression)Expression.Convert(target, field.DeclaringType)
                : target;
            Expression access = Expression.Field(instance, field);
            if (field.FieldType != typeof(TField)) access = Expression.Convert(access, typeof(TField));
            return Expression.Lambda<Func<TTarget, TField>>(access, target).Compile();
        }
        catch (Exception ex)
        {
            string owner = field.DeclaringType != null ? field.DeclaringType.Name : typeof(TTarget).Name;
            ModLog.WarnOnce("GameRefs.TypedGetter:" + owner + "." + field.Name, ex);
            return null;
        }
    }

    public static MethodInfo FindMethodByPrefix(Type type, string prefix)
    {
        if (type == null || string.IsNullOrEmpty(prefix)) return null;
        return AccessTools.FirstMethod(type, method => method.Name.StartsWith(prefix, StringComparison.Ordinal));
    }

    private static MethodInfo FindExplicitMethod(Type type, string suffix)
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
        Check(BepInExRefs.ConfigFileOrphanedEntriesRef, "ConfigFile.<OrphanedEntries>k__BackingField(ref)", missing);
        Check(BepInExRefs.ConfigEntryDescription, "ConfigEntryBase.<Description>k__BackingField", missing);
        Check(BepInExRefs.ConfigEntryDescriptionRef, "ConfigEntryBase.<Description>k__BackingField(ref)", missing);

        CheckFieldType(MirageRefs.NetworkIdentitySceneId, typeof(ulong), "NetworkIdentity._sceneId", missing);
        Check(MirageRefs.NetworkIdentitySceneIdRef, "NetworkIdentity._sceneId(ref)", missing);
        CheckFieldType(MirageRefs.NetworkIdentityHasSpawned, typeof(bool), "NetworkIdentity._hasSpawned", missing);
        Check(MirageRefs.NetworkIdentityHasSpawnedRef, "NetworkIdentity._hasSpawned(ref)", missing);
        Check(MirageRefs.ClientObjectManagerGetSpawnHandler, "ClientObjectManager.GetSpawnHandler", missing);

        if (!Application.isBatchMode)
        {
            Check(UrpRefs.CameraDataCachedVolumeStacks, "UniversalAdditionalCameraData.s_CachedVolumeStacks", missing);
            Check(UrpRefs.CameraDataCachedVolumeStacksRef, "UniversalAdditionalCameraData.s_CachedVolumeStacks(ref)", missing);
            Check(UrpRefs.ReadCachedVolumeStacks, "UniversalAdditionalCameraData.s_CachedVolumeStacks(getter)", missing);
            Check(UrpRefs.VolumeManagerDefaultStack, "VolumeManager.m_DefaultStack", missing);
            Check(UrpRefs.VolumeManagerDefaultStackRef, "VolumeManager.m_DefaultStack(ref)", missing);
            Check(UrpRefs.ReadVolumeManagerDefaultStack, "VolumeManager.m_DefaultStack(getter)", missing);
            Check(UrpRefs.CameraDataGetOrCreateVolumeStack, "UniversalAdditionalCameraData.GetOrCreateVolumeStack", missing);
        }

        CheckReturnType(NativeCore.MapLoaderLoad, typeof(UniTask<MapLoader.LoadResult>), "MapLoader.Load", missing);
        Check(NativeCore.MessageManagerRpcKillMessage, "MessageManager.UserCode_RpcKillMessage_*", missing);
        Check(NativeCore.UnitReportKilled, "Unit.ReportKilled", missing);
        Check(NativeCore.UnitHasIRSignature, "Unit.HasIRSignature", missing);
        Check(NativeCore.UnitGetCaptureStrength, "Unit.get_CaptureStrength", missing);
        Check(NativeCore.UnitRpcSetStationTargets, "Unit.RpcSetStationTargets", missing);
        Check(NativeCore.UnitRpcSetStationTargetsFn, "Unit.RpcSetStationTargets(delegate)", missing);
        Check(NativeCore.LevelInfoSkyAnimDataRef, "LevelInfo.skyAnimData", missing);
        Check(NativeCore.MissileMotorType, "Missile.Motor", missing);
        Check(NativeCore.MissileMotorBurnout, "Missile.Motor.Burnout", missing);
        Check(NativeCore.MissileMotorParticleSystems, "Missile.Motor.particleSystems", missing);
        Check(NativeCore.MissileMotorTrailEmitters, "Missile.Motor.trailEmitters", missing);
        Check(NativeCore.MissileMotorAudioSources, "Missile.Motor.audioSources", missing);
        CheckFieldType(NativeCore.MissileMotorActivated, typeof(bool), "Missile.Motor.activated", missing);
        Check(NativeCore.MissileMotorActivatedRef, "Missile.Motor.activated(ref)", missing);
        CheckFieldType(NativeCore.MissileMotorDelayTimer, typeof(float), "Missile.Motor.delayTimer", missing);
        Check(NativeCore.MissileMotorDelayTimerRef, "Missile.Motor.delayTimer(ref)", missing);
        Check(NativeCore.MissileMotors, "Missile.motors", missing);
        Check(NativeCore.MissileMotorsGetter, "Missile.motors(getter)", missing);
        Check(NativeCore.PowerSupplyExtraCapacitance, "PowerSupply.extraCapacitance", missing);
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
        CheckFieldType(NativeCore.MissileSeekerField, typeof(MissileSeeker), "Missile.seeker", missing);
        Check(NativeCore.MissileSeekerFieldRef, "Missile.seeker(ref)", missing);
        CheckFieldType(NativeCore.IrSeekerDazzleAmount, typeof(float), "IRSeeker.dazzleAmount", missing);
        Check(NativeCore.IrSeekerDazzleAmountRef, "IRSeeker.dazzleAmount(ref)", missing);
        Check(NativeCore.IrSeekerIRTarget, "IRSeeker.IRTarget", missing);
        Check(NativeCore.IrSeekerIRTargetRef, "IRSeeker.IRTarget(ref)", missing);
        Check(NativeCore.IrSeekerLoseLock, "IRSeeker.LoseLock", missing);
        Check(NativeCore.IrSeekerLoseLockFn, "IRSeeker.LoseLock(delegate)", missing);
        Check(NativeCore.MissileNetworkTransformApplySnapshot, "MissileNetworkTransform.ApplySnapshot", missing);
        CheckFieldType(NativeCore.ThreatListMissileAlarmAlertClip, typeof(AudioClip), "ThreatList.MissileAlarm.alertClip", missing);
        Check(NativeCore.ThreatAlertInfoAlertFn, "ThreatList.MissileAlarm.alertClip(getter)", missing);
        Check(NativeCore.ThreatListOnMissileWarning, "ThreatList.ThreatList_OnMissileWarning", missing);
        Check(NativeCore.NavLightToggle, "NavLights.NavLight.Toggle", missing);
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
        Check(NativeCore.MapBuildingSpawnDestroyedPrefabFn, "MapBuilding.SpawnDestroyedPrefab(delegate)", missing);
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
        Check(NativeCore.AudioSourcePlayOneShot, "AudioSource.PlayOneShot", missing);
        Check(NativeCore.CameraCockpitStateUpdateState, "CameraCockpitState.UpdateState", missing);
        Check(NativeCore.CameraCockpitStateLeaveState, "CameraCockpitState.LeaveState", missing);
        Check(NativeCore.GunSpawnBullet, "Gun.SpawnBullet", missing);
        Check(NativeCore.RadarWarningStart, "RadarWarning.Start", missing);
        Check(NativeCore.ManagedExplosionPlay, "ManagedExplosion.Play", missing);
        Check(NativeCore.ShockwaveStart, "Shockwave.Start", missing);
        Check(NativeCore.UnitLineOfSight, "Unit.LineOfSight", missing);
        Check(NativeCore.RadarCanSeeRadarReturn, "Radar.CanSeeRadarReturn", missing);
        Check(NativeCore.MissileDetectCollisions, "Missile.DetectCollisions", missing);
        CheckReturnType(NativeCore.MissilePenetrateObject, typeof(bool), "Missile.PenetrateObject", missing);
        Check(NativeCore.OpticalSeekerOpticalCheck, "OpticalSeeker.OpticalCheck", missing);
        CheckReturnType(NativeCore.LaserSeekerTrackLaser, typeof(bool), "LaserSeeker.TrackLaser", missing);
        CheckReturnType(NativeCore.IrSeekerIRLockCheck, typeof(bool), "IRSeeker.IRLockCheck", missing);
        CheckFieldType(NativeCore.MushroomCloudYield, typeof(float), "MushroomCloud.yield", missing);
        Check(NativeCore.MushroomCloudYieldRef, "MushroomCloud.yield(ref)", missing);
        CheckFieldType(NativeCore.MushroomCloudScaleAdjust, typeof(float), "MushroomCloud.scaleAdjust", missing);
        Check(NativeCore.MushroomCloudScaleAdjustRef, "MushroomCloud.scaleAdjust(ref)", missing);
        CheckFieldType(NativeCore.UnitPartArmorProperties, typeof(ArmorProperties), "UnitPart.armorProperties", missing);
        Check(NativeCore.UnitPartArmorPropertiesRef, "UnitPart.armorProperties(ref)", missing);
        Check(NativeCore.ReflectionProbeRenderProbe, "ReflectionProbe.RenderProbe", missing);
        Check(NativeCore.FuelTankIgnitionEffects, "FuelTank.IgnitionEffects", missing);
        Check(NativeCore.FuelTankFireball, "FuelTank.Fireball", missing);
        Check(NativeCore.FuelTankPunctureTank, "FuelTank.PunctureTank", missing);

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
        Check(AircraftRefs.ControlsFilterAircraftRef, "ControlsFilter.aircraft(ref)", missing);
        Check(AircraftRefs.LandingGearBreakWheel, "LandingGear.BreakWheel", missing);
        Check(AircraftRefs.NozzleGaugeInitialize, "NozzleGauge.Initialize", missing);
        Check(AircraftRefs.NozzleGaugeRefresh, "NozzleGauge.Refresh", missing);
        CheckFieldType(AircraftRefs.NozzleGaugeSourceName, typeof(string), "NozzleGauge.sourceName", missing);
        Check(AircraftRefs.NozzleGaugeSourceNameRef, "NozzleGauge.sourceName(ref)", missing);
        Check(AircraftRefs.LoadoutSelectorAssignAircraft, "LoadoutSelector.AssignAircraft", missing);
        Check(AircraftRefs.LoadoutSelectorUpdateWeapons, "LoadoutSelector.UpdateWeapons", missing);
        Check(AircraftRefs.LoadoutSelectorUpdateWeaponsFn, "LoadoutSelector.UpdateWeapons(delegate)", missing);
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
        Check(AircraftRefs.MountedMissileFiredRef, "MountedMissile.fired(ref)", missing);
        CheckFieldType(AircraftRefs.MountedMissileRailDirection, typeof(MountedMissile.RailDirection), "MountedMissile.railDirection", missing);
        Check(AircraftRefs.MountedMissileRailDirectionRef, "MountedMissile.railDirection(ref)", missing);
        CheckFieldType(AircraftRefs.MountedMissileRailVector, typeof(Vector3), "MountedMissile.railVector", missing);
        Check(AircraftRefs.MountedMissileRailVectorRef, "MountedMissile.railVector(ref)", missing);
        Check(AircraftRefs.MountedMissileRemoveFromHardpoint, "MountedMissile.RemoveFromHardpoint", missing);
        CheckReturnType(AircraftRefs.MountedMissileRailLaunch, typeof(UniTask), "MountedMissile.RailLaunch", missing);
        Check(AircraftRefs.GunFire, "Gun.Fire", missing);
        Check(AircraftRefs.LaserFire, "Laser.Fire", missing);
        Check(AircraftRefs.GunFixedUpdate, "Gun.FixedUpdate", missing);
        Check(AircraftRefs.TurretAimTurretPos, "Turret.AimTurret(Vector3)", missing);
        Check(AircraftRefs.TurretAimTurretPosFn, "Turret.AimTurret(Vector3,delegate)", missing);
        Check(AircraftRefs.TurretAimTurretStation, "Turret.AimTurret(WeaponStation)", missing);
        Check(AircraftRefs.TurretSetTarget, "Turret.SetTarget", missing);
        Check(AircraftRefs.TurretAssessTargetPriority, "Turret.AssessTargetPriority", missing);
        Check(AircraftRefs.TurretFixedUpdate, "Turret.FixedUpdate", missing);
        Check(AircraftRefs.TurretChooseTarget, "Turret.ChooseTarget", missing);
        Check(AircraftRefs.MissileLauncherFire, "MissileLauncher.Fire", missing);
        CheckFieldType(AircraftRefs.MissileLauncherMaxAmmo, typeof(int), "MissileLauncher.maxAmmo", missing);
        Check(AircraftRefs.MissileLauncherMaxAmmoRef, "MissileLauncher.maxAmmo(ref)", missing);
        Check(AircraftRefs.HardpointSpawnMount, "Hardpoint.SpawnMount", missing);
        Check(AircraftRefs.AutopilotPlaneAutoAim, "AutopilotPlane.AutoAim", missing);
        CheckFieldType(AircraftRefs.SarhSeekerTargetTransform, typeof(Transform), "SARHSeeker.targetTransform", missing);
        Check(AircraftRefs.SarhSeekerTargetTransformRef, "SARHSeeker.targetTransform(ref)", missing);

        Check(AircraftRefs.SwivelDuctModeType, "SwivelDuctSystem.SwivelDuctMode", missing);
        CheckFieldType(AircraftRefs.SwivelMode, AircraftRefs.SwivelDuctModeType, "SwivelDuctSystem.swivelDuctMode", missing);
        Check(AircraftRefs.SwivelBearingType, "SwivelDuctSystem.Bearing", missing);
        Check(AircraftRefs.SwivelLiftFanType, "SwivelDuctSystem.LiftFan", missing);
        Check(AircraftRefs.SwivelMovingPanelType, "SwivelDuctSystem.MovingPanel", missing);
        Check(AircraftRefs.SwivelThrustDoorType, "SwivelDuctSystem.ThrustDoor", missing);
        Check(AircraftRefs.SwivelThrusterType, "SwivelDuctSystem.Thruster", missing);
        CheckFieldType(AircraftRefs.SwivelAircraft, typeof(Aircraft), "SwivelDuctSystem.aircraft", missing);
        Check(AircraftRefs.SwivelAircraftRef, "SwivelDuctSystem.aircraft(ref)", missing);
        Check(AircraftRefs.SwivelBearings, "SwivelDuctSystem.bearings", missing);
        Check(AircraftRefs.SwivelLiftFans, "SwivelDuctSystem.liftFans", missing);
        Check(AircraftRefs.SwivelMovingPanels, "SwivelDuctSystem.movingPanels", missing);
        Check(AircraftRefs.SwivelThrustDoors, "SwivelDuctSystem.thrustDoors", missing);
        Check(AircraftRefs.SwivelThrusters, "SwivelDuctSystem.thrusters", missing);
        CheckFieldType(AircraftRefs.SwivelMaxAirspeed, typeof(float), "SwivelDuctSystem.maxSwivelAirspeed", missing);
        Check(AircraftRefs.SwivelMaxAirspeedRef, "SwivelDuctSystem.maxSwivelAirspeed(ref)", missing);
        CheckFieldType(AircraftRefs.SwivelSpeed, typeof(float), "SwivelDuctSystem.swivelSpeed", missing);
        Check(AircraftRefs.SwivelSpeedRef, "SwivelDuctSystem.swivelSpeed(ref)", missing);
        CheckFieldType(AircraftRefs.SwivelThrustDoorSpeed, typeof(float), "SwivelDuctSystem.thrustDoorSpeed", missing);
        Check(AircraftRefs.SwivelThrustDoorSpeedRef, "SwivelDuctSystem.thrustDoorSpeed(ref)", missing);
        CheckFieldType(AircraftRefs.SwivelShortLandingSpeed, typeof(float), "SwivelDuctSystem.shortLandingSpeed", missing);
        Check(AircraftRefs.SwivelShortLandingSpeedRef, "SwivelDuctSystem.shortLandingSpeed(ref)", missing);
        CheckFieldType(AircraftRefs.SwivelShortTakeoffSpeed, typeof(float), "SwivelDuctSystem.shortTakeoffSpeed", missing);
        Check(AircraftRefs.SwivelShortTakeoffSpeedRef, "SwivelDuctSystem.shortTakeoffSpeed(ref)", missing);
        CheckFieldType(AircraftRefs.SwivelPosition, typeof(float), "SwivelDuctSystem.swivelPosition", missing);
        Check(AircraftRefs.SwivelPositionRef, "SwivelDuctSystem.swivelPosition(ref)", missing);
        CheckFieldType(AircraftRefs.SwivelPositionPrev, typeof(float), "SwivelDuctSystem.swivelPositionPrev", missing);
        Check(AircraftRefs.SwivelPositionPrevRef, "SwivelDuctSystem.swivelPositionPrev(ref)", missing);
        CheckFieldType(AircraftRefs.SwivelThrustDoorPosition, typeof(float), "SwivelDuctSystem.thrustDoorPosition", missing);
        Check(AircraftRefs.SwivelThrustDoorPositionRef, "SwivelDuctSystem.thrustDoorPosition(ref)", missing);
        Check(AircraftRefs.SwivelLocalSimFixedUpdate, "SwivelDuctSystem.LocalSimFixedUpdate", missing);
        Check(AircraftRefs.SwivelLocalSimFixedUpdateFn, "SwivelDuctSystem.LocalSimFixedUpdate(delegate)", missing);
        Check(AircraftRefs.SwivelFixedUpdate, "SwivelDuctSystem.FixedUpdate", missing);

        CheckFieldType(AircraftRefs.BearingTransform, typeof(Transform), "SwivelDuctSystem.Bearing.transform", missing);
        CheckFieldType(AircraftRefs.BearingMinAngles, typeof(Vector3), "SwivelDuctSystem.Bearing.minAngles", missing);
        CheckFieldType(AircraftRefs.BearingMaxAngles, typeof(Vector3), "SwivelDuctSystem.Bearing.maxAngles", missing);
        CheckFieldType(AircraftRefs.BearingYawFactor, typeof(Vector3), "SwivelDuctSystem.Bearing.yawFactor", missing);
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
        Check(AircraftRefs.TurbojetNozzlesRef, "Turbojet.nozzles(ref)", missing);
        CheckFieldType(AircraftRefs.TurbojetVectoringTransforms, typeof(Transform[]), "Turbojet.vectoringTransforms", missing);
        Check(AircraftRefs.TurbojetVectoringTransformsRef, "Turbojet.vectoringTransforms(ref)", missing);
        Check(AircraftRefs.TurbojetCriticalParts, "Turbojet.criticalParts", missing);
        CheckFieldType(AircraftRefs.TurbojetSpoolRate, typeof(float), "Turbojet.spoolRate", missing);
        Check(AircraftRefs.TurbojetSpoolRateRef, "Turbojet.spoolRate(ref)", missing);
        CheckFieldType(AircraftRefs.TurbojetStartupRate, typeof(float), "Turbojet.startupRate", missing);
        Check(AircraftRefs.TurbojetStartupRateRef, "Turbojet.startupRate(ref)", missing);
        CheckFieldType(AircraftRefs.TurbojetAfterburnerOn, typeof(bool), "Turbojet.afterburnerOn", missing);
        Check(AircraftRefs.TurbojetAfterburnerOnRef, "Turbojet.afterburnerOn(ref)", missing);
        Check(AircraftRefs.TurbojetControlInputs, "Turbojet.controlInputs", missing);
        Check(AircraftRefs.TurbojetControlInputsRef, "Turbojet.controlInputs(ref)", missing);
        CheckFieldType(AircraftRefs.TurbojetAircraft, typeof(Aircraft), "Turbojet.aircraft", missing);
        Check(AircraftRefs.TurbojetAircraftRef, "Turbojet.aircraft(ref)", missing);
        Check(AircraftRefs.TurbojetFixedUpdate, "Turbojet.FixedUpdate", missing);

        CheckFieldType(AircraftRefs.MountedMissileRailLength, typeof(float), "MountedMissile.railLength", missing);
        Check(AircraftRefs.MountedMissileRailLengthRef, "MountedMissile.railLength(ref)", missing);
        CheckFieldType(AircraftRefs.MountedMissileRailSpeed, typeof(float), "MountedMissile.railSpeed", missing);
        Check(AircraftRefs.MountedMissileRailSpeedRef, "MountedMissile.railSpeed(ref)", missing);
        CheckFieldType(AircraftRefs.MountedMissileRailDelay, typeof(float), "MountedMissile.railDelay", missing);
        Check(AircraftRefs.MountedMissileRailDelayRef, "MountedMissile.railDelay(ref)", missing);
        CheckFieldType(AircraftRefs.MountedMissileDoorOpenDuration, typeof(float), "MountedMissile.doorOpenDuration", missing);
        Check(AircraftRefs.MountedMissileDoorOpenDurationRef, "MountedMissile.doorOpenDuration(ref)", missing);
        Check(AircraftRefs.MountedMissileFire, "MountedMissile.Fire", missing);

        Check(AircraftRefs.SwingRotatorType, "SwingWingController.RotatorInput", missing);
        Check(AircraftRefs.SwingAeroPropType, "SwingWingController.RotatorInput.SweepAeroProperties", missing);
        CheckFieldType(AircraftRefs.SwingAircraft, typeof(Aircraft), "SwingWingController.aircraft", missing);
        Check(AircraftRefs.SwingAircraftRef, "SwingWingController.aircraft(ref)", missing);
        Check(AircraftRefs.SwingRotators, "SwingWingController.rotators", missing);
        CheckFieldType(AircraftRefs.SwingLockingSurfaces, typeof(ControlSurface[]), "SwingWingController.lockingControlSurfaces", missing);
        Check(AircraftRefs.SwingLockingSurfacesRef, "SwingWingController.lockingControlSurfaces(ref)", missing);
        CheckFieldType(AircraftRefs.SwingForwardMach, typeof(float), "SwingWingController.forwardMach", missing);
        Check(AircraftRefs.SwingForwardMachRef, "SwingWingController.forwardMach(ref)", missing);
        CheckFieldType(AircraftRefs.SwingSweptMach, typeof(float), "SwingWingController.sweptMach", missing);
        Check(AircraftRefs.SwingSweptMachRef, "SwingWingController.sweptMach(ref)", missing);
        CheckFieldType(AircraftRefs.SwingDisplayAngleMin, typeof(float), "SwingWingController.displayAngleMin", missing);
        Check(AircraftRefs.SwingDisplayAngleMinRef, "SwingWingController.displayAngleMin(ref)", missing);
        CheckFieldType(AircraftRefs.SwingDisplayAngleMax, typeof(float), "SwingWingController.displayAngleMax", missing);
        Check(AircraftRefs.SwingDisplayAngleMaxRef, "SwingWingController.displayAngleMax(ref)", missing);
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
        Check(AircraftRefs.TurbofanPartRef, "Turbofan.part(ref)", missing);
        Check(AircraftRefs.TurbofanNozzles, "Turbofan.nozzles", missing);
        Check(AircraftRefs.TurbofanNozzlesRef, "Turbofan.nozzles(ref)", missing);
        Check(AircraftRefs.TurbofanCriticalParts, "Turbofan.criticalParts", missing);
        CheckFieldType(AircraftRefs.TurbofanFuelMin, typeof(float), "Turbofan.fuelConsumptionMin", missing);
        Check(AircraftRefs.TurbofanFuelMinRef, "Turbofan.fuelConsumptionMin(ref)", missing);
        CheckFieldType(AircraftRefs.TurbofanFuelMax, typeof(float), "Turbofan.fuelConsumptionMax", missing);
        Check(AircraftRefs.TurbofanFuelMaxRef, "Turbofan.fuelConsumptionMax(ref)", missing);
        CheckFieldType(AircraftRefs.TurbofanCritPart, typeof(UnitPart), "Turbofan.CriticalPart.part", missing);
        CheckFieldType(AircraftRefs.TurbofanCritThreshold, typeof(float), "Turbofan.CriticalPart.threshold", missing);
        CheckFieldType(AircraftRefs.TurbofanCritWeight, typeof(float), "Turbofan.CriticalPart.weight", missing);
        Check(AircraftRefs.JetNozzleAfterburnerType, "JetNozzle.Afterburner", missing);
        CheckFieldType(AircraftRefs.JetNozzlePart, typeof(UnitPart), "JetNozzle.part", missing);
        Check(AircraftRefs.JetNozzlePartRef, "JetNozzle.part(ref)", missing);
        CheckFieldType(AircraftRefs.JetNozzleThrustTransform, typeof(Transform), "JetNozzle.thrustTransform", missing);
        Check(AircraftRefs.JetNozzleThrustTransformRef, "JetNozzle.thrustTransform(ref)", missing);
        Check(AircraftRefs.JetNozzleAfterburners, "JetNozzle.afterburners", missing);
        Check(AircraftRefs.JetNozzleAfterburnersGetter, "JetNozzle.afterburners(getter)", missing);
        CheckFieldType(AircraftRefs.JetAfterburnerThrust, typeof(float), "JetNozzle.Afterburner.thrust", missing);
        CheckFieldType(AircraftRefs.JetAfterburnerFuel, typeof(float), "JetNozzle.Afterburner.fuelConsumption", missing);
        CheckFieldType(AircraftRefs.JetAfterburnerDirection, typeof(Transform), "JetNozzle.Afterburner.thrustDirection", missing);
        CheckFieldType(AircraftRefs.JetAfterburnerFlame, typeof(Renderer), "JetNozzle.Afterburner.flameRenderer", missing);
        CheckReturnType(AircraftRefs.WeaponManagerSalvoFire, typeof(UniTask), "WeaponManager.SalvoFire", missing);
        CheckFieldType(AircraftRefs.LaserDesignatorMaxTargets, typeof(int), "LaserDesignator.maxTargets", missing);
        Check(AircraftRefs.LaserDesignatorMaxTargetsRef, "LaserDesignator.maxTargets(ref)", missing);
        CheckFieldType(AircraftRefs.LaserDesignatorRange, typeof(float), "LaserDesignator.range", missing);
        Check(AircraftRefs.LaserDesignatorRangeRef, "LaserDesignator.range(ref)", missing);
        CheckFieldType(AircraftRefs.LaserDesignatorLasedTargets, typeof(List<Unit>), "LaserDesignator.lasedTargets", missing);
        Check(AircraftRefs.LaserDesignatorLasedTargetsRef, "LaserDesignator.lasedTargets(ref)", missing);
        CheckFieldType(AircraftRefs.TargetCamTargetFov, typeof(float), "TargetCam.targetFOV", missing);
        Check(AircraftRefs.TargetCamTargetFovRef, "TargetCam.targetFOV(ref)", missing);
        Check(AircraftRefs.TargetCamAimCamera, "TargetCam.AimCamera", missing);
        Check(AircraftRefs.AirbrakeUpdate, "Airbrake.Update", missing);
        Check(AircraftRefs.ControlSurfaceUpdateJobFields, "ControlSurface.UpdateJobFields", missing);
        Check(AircraftRefs.RotorShaftRotorPhysics, "RotorShaft.RotorPhysics", missing);
        Check(AircraftRefs.HardpointSetBlockedByOtherHardpoint, "HardpointSet.BlockedByOtherHardpoint", missing);
        Check(AircraftRefs.WeaponManagerSelectAiAircraftWeapons, "WeaponManager.SelectAIAircraftWeapons", missing);
        Check(AircraftRefs.PhysicalRpmGaugeInitialize, "PhysicalRPMGauge.Initialize", missing);
        Check(AircraftRefs.RpmGaugeInitialize, "RPMGauge.Initialize", missing);
        Check(AircraftRefs.EngineTelemetryStart, "EngineTelemetry.Start", missing);
        Check(AircraftRefs.SwashRotorCheckCollisions, "SwashRotor.CheckCollisions", missing);

        try
        {
            CheckFieldType(GroundRefs.VehicleMobile, typeof(bool), "GroundVehicle.mobile", missing);
            Check(GroundRefs.VehicleMobileRef, "GroundVehicle.mobile(ref)", missing);
            CheckFieldType(GroundRefs.VehicleAcceleration, typeof(float), "GroundVehicle.acceleration", missing);
            Check(GroundRefs.VehicleAccelerationRef, "GroundVehicle.acceleration(ref)", missing);
            CheckFieldType(GroundRefs.VehicleWheelRadius, typeof(float), "GroundVehicle.wheelRadius", missing);
            Check(GroundRefs.VehicleWheelRadiusRef, "GroundVehicle.wheelRadius(ref)", missing);
            CheckFieldType(GroundRefs.VehicleWreckage, typeof(GameObject), "GroundVehicle.wreckage", missing);
            Check(GroundRefs.VehicleWreckageRef, "GroundVehicle.wreckage(ref)", missing);
            Check(GroundRefs.DeployablePartType, "GroundVehicle.DeployablePart", missing);
            CheckFieldType(GroundRefs.VehicleDeployableParts, GroundRefs.DeployablePartType?.MakeArrayType(),
                "GroundVehicle.deployableParts", missing);
            Check(GroundRefs.VehicleDeployablePartsGetter, "GroundVehicle.deployableParts(getter)", missing);
            CheckFieldType(GroundRefs.DeployTransform, typeof(Transform), "DeployablePart.transform", missing);
            CheckFieldType(GroundRefs.DeployRate, typeof(float), "DeployablePart.deployRate", missing);
            CheckFieldType(GroundRefs.DeployAngleStowed, typeof(Vector3), "DeployablePart.angleStowed", missing);
            CheckFieldType(GroundRefs.DeployAngleDeployed, typeof(Vector3), "DeployablePart.angleDeployed", missing);
            CheckFieldType(GroundRefs.DeployPositionStowed, typeof(Vector3), "DeployablePart.positionStowed", missing);
            CheckFieldType(GroundRefs.DeployPositionDeployed, typeof(Vector3), "DeployablePart.positionDeployed", missing);
            CheckFieldType(GroundRefs.DeployDisableWhenStowed, typeof(bool), "DeployablePart.disableWhenStowed", missing);
            CheckFieldType(GroundRefs.DeployRadar, typeof(Radar), "DeployablePart.radar", missing);
            CheckFieldType(GroundRefs.DeployTurret, typeof(Turret), "DeployablePart.turret", missing);
            CheckFieldType(GroundRefs.DeployCollider, typeof(Collider), "DeployablePart.collider", missing);
            CheckFieldType(GroundRefs.TurretTargetDetectors, typeof(List<TargetDetector>), "Turret.targetDetectors", missing);
            Check(GroundRefs.TurretTargetDetectorsRef, "Turret.targetDetectors(ref)", missing);
            CheckFieldType(GroundRefs.TurretWeaponStations, typeof(WeaponStation[]), "Turret.weaponStations", missing);
            Check(GroundRefs.TurretWeaponStationsRef, "Turret.weaponStations(ref)", missing);
            CheckFieldType(GroundRefs.TurretTraverseRate, typeof(float), "Turret.traverseRate", missing);
            Check(GroundRefs.TurretTraverseRateRef, "Turret.traverseRate(ref)", missing);
            CheckFieldType(GroundRefs.TurretTraverseRange, typeof(float), "Turret.traverseRange", missing);
            Check(GroundRefs.TurretTraverseRangeRef, "Turret.traverseRange(ref)", missing);
            CheckFieldType(GroundRefs.TurretMinElevation, typeof(float), "Turret.minElevation", missing);
            Check(GroundRefs.TurretMinElevationRef, "Turret.minElevation(ref)", missing);
            CheckFieldType(GroundRefs.TurretMaxElevation, typeof(float), "Turret.maxElevation", missing);
            Check(GroundRefs.TurretMaxElevationRef, "Turret.maxElevation(ref)", missing);
            CheckFieldType(GroundRefs.TurretElevationTransform, typeof(Transform), "Turret.elevationTransform", missing);
            Check(GroundRefs.TurretElevationTransformRef, "Turret.elevationTransform(ref)", missing);
            CheckFieldType(GroundRefs.TurretTargetRange, typeof(float), "Turret.targetRange", missing);
            Check(GroundRefs.TurretTargetRangeRef, "Turret.targetRange(ref)", missing);
            CheckFieldType(GroundRefs.DetectorScanner, typeof(Transform), "TargetDetector.scanner", missing);
            Check(GroundRefs.DetectorScannerRef, "TargetDetector.scanner(ref)", missing);
            CheckFieldType(GroundRefs.DetectorVisualRange, typeof(float), "TargetDetector.visualRange", missing);
            Check(GroundRefs.DetectorVisualRangeRef, "TargetDetector.visualRange(ref)", missing);
            Check(GroundRefs.RotatorType, "TargetDetector.Rotator", missing);
            CheckFieldType(GroundRefs.DetectorRotators, GroundRefs.RotatorType?.MakeArrayType(), "TargetDetector.rotators", missing);
            CheckFieldType(GroundRefs.RotatorTransform, typeof(Transform), "TargetDetector.Rotator.transform", missing);

            CheckFieldType(GroundRefs.GunFireRate, typeof(float), "Gun.fireRate", missing);
            Check(GroundRefs.GunFireRateRef, "Gun.fireRate(ref)", missing);
            CheckFieldType(GroundRefs.GunMuzzles, typeof(Transform[]), "Gun.muzzles", missing);
            Check(GroundRefs.GunMuzzlesRef, "Gun.muzzles(ref)", missing);
            CheckFieldType(GroundRefs.GunMuzzleParticles, typeof(ParticleSystem[]), "Gun.muzzleParticles", missing);
            Check(GroundRefs.GunMuzzleParticlesRef, "Gun.muzzleParticles(ref)", missing);
            CheckFieldType(GroundRefs.LauncherFireInterval, typeof(float), "MissileLauncher.fireInterval", missing);
            Check(GroundRefs.LauncherFireIntervalRef, "MissileLauncher.fireInterval(ref)", missing);
            CheckFieldType(GroundRefs.LauncherReloadTime, typeof(float), "MissileLauncher.reloadTime", missing);
            Check(GroundRefs.LauncherReloadTimeRef, "MissileLauncher.reloadTime(ref)", missing);
            CheckFieldType(GroundRefs.LauncherLaunchTransforms, typeof(Transform[]), "MissileLauncher.launchTransforms", missing);
            Check(GroundRefs.LauncherLaunchTransformsRef, "MissileLauncher.launchTransforms(ref)", missing);
            CheckFieldType(GroundRefs.LauncherEjectionVelocity, typeof(Vector3), "MissileLauncher.ejectionVelocity", missing);
            Check(GroundRefs.LauncherEjectionVelocityRef, "MissileLauncher.ejectionVelocity(ref)", missing);
        }
        catch (TypeLoadException ex)
        {
            ModLog.WarnOnce("GameRefs.GroundRefs", ex);
        }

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
        Check(TheaterAndAiRefs.FactionHqGetTargetsWithinCone, "FactionHQ.GetTargetsWithinCone", missing);
        Check(TheaterAndAiRefs.CaptureCheckForCapture, "Capture.CheckForCapture", missing);

        try
        {
            Check(GroundPathingRefs.PathfindingAgentGetSteerpoint, "PathfindingAgent.GetSteerpoint", missing);
            Check(GroundPathingRefs.GroundVehicleUpdateJobFields, "GroundVehicle.UpdateJobFields", missing);
            Check(GroundPathingRefs.GroundVehicleJobSettingsSetArgsUpdate, "GroundVehicleJobSettings.SetArgs_Update", missing);
            Check(GroundPathingRefs.GroundVehicleJobSettingsFinishJob, "GroundVehicleJobSettings.FinishJob", missing);
            CheckFieldType(GroundPathingRefs.GroundVehicleCommandedDestination, typeof(bool), "GroundVehicle.commandedDestination", missing);
            Check(GroundPathingRefs.GroundVehicleCommandedDestinationRef, "GroundVehicle.commandedDestination(ref)", missing);
            Check(GroundPathingRefs.GroundVehicleNetworkStationaryRef, "GroundVehicle.networkStationary(ref)", missing);
            Check(GroundPathingRefs.GroundVehicleHoldPositionRef, "GroundVehicle.holdPosition(ref)", missing);
            Check(GroundPathingRefs.GroundVehicleResetStationaryRef, "GroundVehicle.resetStationary(ref)", missing);
            Check(GroundPathingRefs.GroundVehicleSlungRef, "GroundVehicle.slung(ref)", missing);
            Check(GroundPathingRefs.GroundVehiclePathfinderRef, "GroundVehicle.pathfinder(ref)", missing);
            Check(GroundPathingRefs.GroundVehicleApplyJobFields, "GroundVehicle.ApplyJobFields", missing);
            Check(GroundPathingRefs.GroundVehicleCheckObstacles, "GroundVehicle.CheckObstacles", missing);
            Check(GroundPathingRefs.RoadPathfinderTryPathfind, "RoadPathfinder.TryPathfind", missing);
            Check(GroundPathingRefs.GroundVehicleUpdateJobFieldsPathfinder, "GroundVehicle.UpdateJobFields_Pathfinder", missing);
            Check(GroundPathingRefs.GroundVehicleUpdateJobFieldsObstacles, "GroundVehicle.UpdateJobFields_Obstacles", missing);
            Check(GroundPathingRefs.GroundVehicleUpdateObstacles, "GroundVehicle.UpdateObstacles", missing);
            Check(GroundPathingRefs.GroundVehicleUpdateObstaclesFn, "GroundVehicle.UpdateObstacles(delegate)", missing);
            CheckFieldType(GroundPathingRefs.GroundVehicleWheels, typeof(GameObject[]), "GroundVehicle.wheels", missing);
            Check(GroundPathingRefs.GroundVehicleWheelsRef, "GroundVehicle.wheels(ref)", missing);
            CheckFieldType(GroundPathingRefs.GroundVehicleTracks, typeof(Renderer), "GroundVehicle.tracks", missing);
            Check(GroundPathingRefs.GroundVehicleTracksRef, "GroundVehicle.tracks(ref)", missing);
            CheckFieldType(GroundPathingRefs.GroundVehicleSpringRate, typeof(float), "GroundVehicle.springRate", missing);
            Check(GroundPathingRefs.GroundVehicleSpringRateRef, "GroundVehicle.springRate(ref)", missing);
            CheckFieldType(GroundPathingRefs.GroundVehicleDampingRate, typeof(float), "GroundVehicle.dampingRate", missing);
            Check(GroundPathingRefs.GroundVehicleDampingRateRef, "GroundVehicle.dampingRate(ref)", missing);
            CheckFieldType(GroundPathingRefs.GroundVehicleSuspensionTravel, typeof(float), "GroundVehicle.suspensionTravel", missing);
            Check(GroundPathingRefs.GroundVehicleSuspensionTravelRef, "GroundVehicle.suspensionTravel(ref)", missing);
            CheckFieldType(GroundPathingRefs.GroundVehicleTopSpeedOnroad, typeof(float), "GroundVehicle.topSpeedOnroad", missing);
            Check(GroundPathingRefs.GroundVehicleTopSpeedOnroadRef, "GroundVehicle.topSpeedOnroad(ref)", missing);
            CheckFieldType(GroundPathingRefs.GroundVehicleTopSpeedOffroad, typeof(float), "GroundVehicle.topSpeedOffroad", missing);
            Check(GroundPathingRefs.GroundVehicleTopSpeedOffroadRef, "GroundVehicle.topSpeedOffroad(ref)", missing);
        }
        catch (TypeLoadException ex)
        {
            ModLog.WarnOnce("GameRefs.GroundPathingRefs", ex);
        }

        try
        {
            CheckReturnType(LobotomyRefs.NetworkTransformTimeToUpdate, typeof(bool), "NetworkTransformBase.TimeToUpdate", missing);
            Check(LobotomyRefs.NetworkTransformNextUpdateRef, "NetworkTransformBase.nextUpdate(ref)", missing);
            Check(LobotomyRefs.TargetDetectorVisualCheck, "TargetDetector.VisualCheck", missing);
            Check(LobotomyRefs.TargetDetectorActivatedRef, "TargetDetector.activated(ref)", missing);
            Check(LobotomyRefs.TurretFireSupportTargetSearch, "Turret.FireSupportTargetSearch", missing);
            Check(LobotomyRefs.ThreatTrackerCheckThreats, "ThreatTracker.CheckThreats", missing);
            Check(LobotomyRefs.AircraftCheckRadarAlt, "Aircraft.CheckRadarAlt", missing);
            CheckReturnType(LobotomyRefs.AircraftSetPhysicsMode, typeof(UniTask), "Aircraft.SetPhysicsMode", missing);
            Check(LobotomyRefs.FactionHqDeployAiAircraft, "FactionHQ.DeployAIAircraft", missing);

            Check(LobotomyRefs.PilotBaseStateAircraftRef, "PilotBaseState.aircraft(ref)", missing);
            Check(LobotomyRefs.PilotBaseStateMissileWarningRef, "PilotBaseState.missileWarningSystem(ref)", missing);
            Check(LobotomyRefs.PilotBaseStateFuelCheckerType, "PilotBaseState.FuelChecker", missing);
            Check(LobotomyRefs.PilotBaseStateFuelCheckerRef, "PilotBaseState.fuelChecker(ref)", missing);
            CheckReturnType(LobotomyRefs.FuelCheckerHasEnoughFuel, typeof(bool), "PilotBaseState.FuelChecker.HasEnoughFuel", missing);
            Check(LobotomyRefs.FuelCheckerHasEnoughFuelFn, "PilotBaseState.FuelChecker.HasEnoughFuel(delegate)", missing);
            Check(LobotomyRefs.PilotBaseStateFindNearestAirbase, "PilotBaseState.FindNearestAirbase", missing);
            Check(LobotomyRefs.PilotBaseStateFindNearestAirbaseFn, "PilotBaseState.FindNearestAirbase(delegate)", missing);
            Check(LobotomyRefs.AiPilotCombatChooseEvadeMode, "AIPilotCombatModes.ChooseEvadeMode", missing);
            Check(LobotomyRefs.AiPilotCombatChooseEvadeModeFn, "AIPilotCombatModes.ChooseEvadeMode(delegate)", missing);

            Check(LobotomyRefs.AiPilotCombatOn10s, "AIPilotCombatModes.AIPilotCombatState_On10sInterval", missing);
            Check(LobotomyRefs.AiPilotCombatOn5s, "AIPilotCombatModes.AIPilotCombatState_On5sInterval", missing);
            Check(LobotomyRefs.AiPilotCombatOn1s, "AIPilotCombatModes.AIPilotCombatState_On1sInterval", missing);
            Check(LobotomyRefs.AiPilotCombatFixedUpdate, "AIPilotCombatModes.FixedUpdateState", missing);
            Check(LobotomyRefs.AiPilotCombatAssessHqTargets, "AIPilotCombatModes.AssessHQTargets", missing);
            Check(LobotomyRefs.AiPilotCombatEjectionCheck, "AIPilotCombatModes.EjectionCheck", missing);
            Check(LobotomyRefs.AiPilotCombatEjectionCheckFn, "AIPilotCombatModes.EjectionCheck(delegate)", missing);
            Check(LobotomyRefs.AiPilotCombatMissileAlertsRef, "AIPilotCombatModes.missileAlerts(ref)", missing);

            Check(LobotomyRefs.AiHeloCombatOn10s, "AIHeloCombatState.AIHeloCombatState_On10sInterval", missing);
            Check(LobotomyRefs.AiHeloCombatOn5s, "AIHeloCombatState.AIHeloCombatState_On5sInterval", missing);
            Check(LobotomyRefs.AiHeloCombatOn1s, "AIHeloCombatState.AIHeloCombatState_On1sInterval", missing);
            Check(LobotomyRefs.AiHeloCombatOn1sFn, "AIHeloCombatState.AIHeloCombatState_On1sInterval(delegate)", missing);
            Check(LobotomyRefs.AiHeloCombatFixedUpdate, "AIHeloCombatState.FixedUpdateState", missing);
            Check(LobotomyRefs.AiHeloCombatAssessHqTargets, "AIHeloCombatState.AssessHQTargets", missing);
            Check(LobotomyRefs.AiHeloCombatEjectionCheck, "AIHeloCombatState.EjectionCheck", missing);
            Check(LobotomyRefs.AiHeloCombatEjectionCheckFn, "AIHeloCombatState.EjectionCheck(delegate)", missing);
            foreach (MethodInfo step in LobotomyRefs.AiFlightStates) Check(step, "AI pilot state FixedUpdateState", missing);
        }
        catch (TypeLoadException ex)
        {
            ModLog.WarnOnce("GameRefs.LobotomyRefs", ex);
        }

        Check(UiRefs.CombatHudDisplayCountermeasureAmmo, "CombatHUD.DisplayCountermeasureAmmo", missing);
        CheckFieldType(UiRefs.CombatHudCountermeasureName, typeof(TextMeshProUGUI), "CombatHUD.countermeasureName", missing);
        Check(UiRefs.CombatHudCountermeasureNameRef, "CombatHUD.countermeasureName(ref)", missing);
        CheckFieldType(UiRefs.CombatHudCountermeasureAmmo, typeof(TextMeshProUGUI), "CombatHUD.countermeasureAmmo", missing);
        Check(UiRefs.CombatHudCountermeasureAmmoRef, "CombatHUD.countermeasureAmmo(ref)", missing);
        Check(UiRefs.CombatHudTargetSelect, "CombatHUD.TargetSelect", missing);
        CheckFieldType(UiRefs.CombatHudDrawUnitMarkers, typeof(bool), "CombatHUD._drawUnitMarkers", missing);
        Check(UiRefs.CombatHudDrawUnitMarkersRef, "CombatHUD._drawUnitMarkers(ref)", missing);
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
            Check(UnitControlRefs.GroundVehicleAnchoredRef, "GroundVehicle.anchored(ref)", missing);
            CheckFieldType(UnitControlRefs.GroundVehicleResetStationary, typeof(bool), "GroundVehicle.resetStationary", missing);
            CheckFieldType(UnitControlRefs.GroundVehicleNavigateToObjectives, typeof(bool), "GroundVehicle.navigateToObjectives", missing);
            Check(UnitControlRefs.GroundVehicleNavigateToObjectivesRef, "GroundVehicle.navigateToObjectives(ref)", missing);
            CheckReturnType(UnitControlRefs.GroundVehicleDeployParts, typeof(UniTask), "GroundVehicle.DeployParts", missing);
            Check(UnitControlRefs.GroundVehicleDeployPartsFn, "GroundVehicle.DeployParts(delegate)", missing);

            Check(UnitControlRefs.MobileArtilleryAiStateType, "MobileArtilleryAI.AIState", missing);
            CheckFieldType(UnitControlRefs.MobileArtilleryCurrentState, UnitControlRefs.MobileArtilleryAiStateType, "MobileArtilleryAI.currentState", missing);
            Check(UnitControlRefs.MobileArtilleryVehicleRef, "MobileArtilleryAI.vehicle(ref)", missing);
            CheckReturnType(UnitControlRefs.MobileArtilleryTargetSearch, typeof(UniTask), "MobileArtilleryAI.TargetSearch", missing);
            Check(UnitControlRefs.MobileArtilleryTargetSearchFn, "MobileArtilleryAI.TargetSearch(delegate)", missing);
            CheckReturnType(UnitControlRefs.MobileArtilleryDriveToDestination, typeof(UniTask), "MobileArtilleryAI.DriveToDestination", missing);

            Check(UnitControlRefs.RearmVehicleAiVehicleRef, "RearmVehicleAI.vehicle(ref)", missing);
            CheckReturnType(UnitControlRefs.RearmVehicleAiDriveMission, typeof(UniTask), "RearmVehicleAI.DriveRearmMission", missing);

            Check(UnitControlRefs.WreckCollectorAttachedUnitRef, "WreckCollector.attachedUnit(ref)", missing);
            Check(UnitControlRefs.WreckCollectorFindWreck, "WreckCollector.FindWreck", missing);
            Check(UnitControlRefs.WreckCollectorFindDepot, "WreckCollector.FindDepot", missing);
            CheckFieldType(UnitControlRefs.UnitCommandTarget, typeof(ICommandable), "UnitCommand.target", missing);
            Check(UnitControlRefs.UnitCommandTargetRef, "UnitCommand.target(ref)", missing);

            CheckFieldType(UnitControlRefs.ShipAiShip, typeof(Ship), "ShipAI.ship", missing);
            Check(UnitControlRefs.ShipAiShipRef, "ShipAI.ship(ref)", missing);
            Check(UnitControlRefs.ShipAiSteer, "ShipAI.Steer", missing);
            Check(UnitControlRefs.ShipAiDelayedUpdate, "ShipAI.ShipAI_DelayedUpdate", missing);

            Check(UnitControlRefs.AssaultCarrierAiUpdate, "AssaultCarrierAI.Update", missing);

            CheckFieldType(UnitControlRefs.TurretManual, typeof(bool), "Turret.manual", missing);
            Check(UnitControlRefs.TurretManualRef, "Turret.manual(ref)", missing);
            CheckFieldType(UnitControlRefs.TurretStowed, typeof(bool), "Turret.stowed", missing);
            Check(UnitControlRefs.TurretStowedRef, "Turret.stowed(ref)", missing);
            CheckFieldType(UnitControlRefs.TurretOnlyDefensive, typeof(bool), "Turret.onlyDefensive", missing);
            Check(UnitControlRefs.TurretOnlyDefensiveRef, "Turret.onlyDefensive(ref)", missing);
            CheckFieldType(UnitControlRefs.TurretFiresWithoutAiming, typeof(bool), "Turret.firesWithoutAiming", missing);
            Check(UnitControlRefs.TurretFiresWithoutAimingRef, "Turret.firesWithoutAiming(ref)", missing);
            CheckFieldType(UnitControlRefs.TurretAimSafetyWeapon, typeof(Weapon), "Turret.aimSafetyWeapon", missing);
            Check(UnitControlRefs.TurretAimSafetyWeaponRef, "Turret.aimSafetyWeapon(ref)", missing);
            Check(UnitControlRefs.TurretDatalinkTargetSearch, "Turret.DatalinkTargetSearch", missing);

            CheckFieldType(UnitControlRefs.FireControlAttachedUnit, typeof(Unit), "FireControl.attachedUnit", missing);
            Check(UnitControlRefs.FireControlAttachedUnitRef, "FireControl.attachedUnit(ref)", missing);
            Check(UnitControlRefs.FireControlHqTargetAssessment, "FireControl.HQTargetAssessment", missing);
            Check(UnitControlRefs.FireControlDistributeTurretTargets, "FireControl.DistributeTurretTargets", missing);
            CheckReturnType(UnitControlRefs.FireControlStrategicTargetCheck, typeof(UniTask), "FireControl.StrategicTargetCheck", missing);
            CheckReturnType(UnitControlRefs.FireControlPlanSalvo, typeof(UniTask), "FireControl.PlanSalvo", missing);

            CheckFieldType(UnitControlRefs.RadarGuidedMissiles, typeof(List<Missile>), "Radar.guidedMissiles", missing);
            Check(UnitControlRefs.RadarGuidedMissilesRef, "Radar.guidedMissiles(ref)", missing);
            CheckReturnType(UnitControlRefs.UnitHitOnPhysicsFrame, typeof(UniTask), "Unit.HitOnPhysicsFrame", missing);

            CheckReturnType(UnitControlRefs.CameraOrbitStateAnyMoveInput, typeof(bool), "CameraOrbitState.AnyMoveInput", missing);
            CheckReturnType(UnitControlRefs.CameraChaseStateAnyMoveInput, typeof(bool), "CameraChaseState.AnyMoveInput", missing);

            Check(UnitControlRefs.ExtraUiInputUpdate, "ExtraUiInput.Update", missing);

            Check(UnitControlRefs.PlayerRemoveAircraftAuthority, "Player.RemoveAircraftAuthority", missing);
            Check(UnitControlRefs.PlayerRemoveAircraftAuthorityFn, "Player.RemoveAircraftAuthority(delegate)", missing);

            Check(UnitControlRefs.UnitDebugOnFollowingUnitSet, "UnitDebug.UnitDebug_OnFollowingUnitSet", missing);
            Check(UnitControlRefs.UnitDebugUpdate, "UnitDebug.Update", missing);
            CheckFieldType(UnitControlRefs.UnitDebugMainPanel, typeof(GameObject), "UnitDebug.mainPanel", missing);
            Check(UnitControlRefs.UnitDebugMainPanelRef, "UnitDebug.mainPanel(ref)", missing);
            CheckFieldType(UnitControlRefs.UnitDebugWeaponStationsPanel, typeof(GameObject), "UnitDebug.weaponStationsPanel", missing);
            Check(UnitControlRefs.UnitDebugWeaponStationsPanelRef, "UnitDebug.weaponStationsPanel(ref)", missing);
            CheckFieldType(UnitControlRefs.UnitDebugLookAtPanel, typeof(GameObject), "UnitDebug.lookAtPanel", missing);
            Check(UnitControlRefs.UnitDebugLookAtPanelRef, "UnitDebug.lookAtPanel(ref)", missing);
        }
        catch (TypeLoadException ex)
        {
            ModLog.WarnOnce("GameRefs.UnitControlRefs", ex);
        }

        Check(EditorRefs.EditorCursorType, "EditorCursor", missing);
        Check(EditorRefs.EditorCursorSetUnitColor, "EditorCursor.SetUnitColor", missing);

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
