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

        public static readonly MethodInfo ClientObjectManagerGetSpawnHandler = Reflect.TryMethod(
            typeof(ClientObjectManager), "GetSpawnHandler", new[] { typeof(int) });
    }

    internal static class UrpRefs
    {
        public static readonly FieldInfo CameraDataCachedVolumeStacks = typeof(UniversalAdditionalCameraData).GetField(
            "s_CachedVolumeStacks", BindingFlags.Static | BindingFlags.NonPublic);

        public static readonly FieldInfo VolumeManagerDefaultStack = typeof(VolumeManager).GetField(
            "m_DefaultStack", BindingFlags.Instance | BindingFlags.NonPublic);

        public static readonly PropertyInfo UniversalRendererPostProcessPass = Reflect.Property(
            typeof(UniversalRenderer), "postProcessPass");

        public static readonly FieldInfo PostProcessPassData = UniversalRendererPostProcessPass != null
            ? Reflect.Field(UniversalRendererPostProcessPass.PropertyType, "m_Data")
            : null;

        public static readonly MethodInfo CameraDataGetOrCreateVolumeStack = Reflect.TryMethod(
            typeof(UniversalAdditionalCameraData), "GetOrCreateVolumeStack");
    }

    internal static class NativeCore
    {
        public static readonly MethodInfo MapLoaderLoad = AccessTools.DeclaredMethod(
            typeof(MapLoader), "Load", new[] { typeof(MapKey), typeof(IProgress<float>), typeof(LoadingFade?) });

        public static readonly MethodInfo MessageManagerRpcKillMessage = FindMethodByPrefix(
            typeof(MessageManager), "UserCode_RpcKillMessage_");

        public static readonly MethodInfo UnitReportKilled = AccessTools.DeclaredMethod(
            typeof(Unit), "ReportKilled", Type.EmptyTypes);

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

        public static readonly MethodInfo MissileNetworkTransformApplySnapshot = Reflect.TryMethod(
            typeof(MissileNetworkTransform), "ApplySnapshot");

        public static readonly Type ThreatListMissileAlarmType = AccessTools.Inner(typeof(ThreatList), "MissileAlarm");

        public static readonly MethodInfo ThreatListMissileAlarmSetup = Reflect.TryMethod(
            ThreatListMissileAlarmType, "Setup");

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

        public static readonly MethodInfo BlastManagerAddBlast = Reflect.TryMethod(
            typeof(BlastManager), nameof(BlastManager.AddBlast));

        public static readonly MethodInfo SpawnerSpawnUnit = Reflect.TryMethod(
            typeof(Spawner), nameof(Spawner.SpawnUnit),
            new[] { typeof(UnitDefinition), typeof(Vector3), typeof(Quaternion), typeof(Vector3), typeof(Unit), typeof(NuclearOption.Networking.Player) });

        public static readonly MethodInfo FactoryProduceUnit = Reflect.TryMethod(typeof(Factory), "ProduceUnit");

        public static readonly MethodInfo FactoryProduceWarhead = Reflect.TryMethod(typeof(Factory), "ProduceWarhead");

        public static readonly MethodInfo MountedTroopsFire = Reflect.TryMethod(
            typeof(MountedTroops), nameof(MountedTroops.Fire));

        public static readonly MethodInfo RearmerOnInitialize = Reflect.TryMethod(
            typeof(Rearmer), "Rearmer_OnInitialize");

        public static readonly MethodInfo RearmerOnUnitDisabled = Reflect.TryMethod(
            typeof(Rearmer), "Rearmer_OnUnitDisabled");

        public static readonly MethodInfo RearmerOnChangeFaction = Reflect.TryMethod(
            typeof(Rearmer), "Rearmer_OnChangeFaction");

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

        public static readonly MethodInfo AircraftUseFuel = Reflect.TryMethod(
            typeof(Aircraft), nameof(Aircraft.UseFuel));

        public static readonly MethodInfo AircraftSetTurretVector = Reflect.TryMethod(
            typeof(Aircraft), nameof(Aircraft.SetTurretVector));

        public static readonly MethodInfo AircraftSelectionMenuSpawnPreview = Reflect.TryMethod(
            typeof(AircraftSelectionMenu), "SpawnPreview");

        public static readonly MethodInfo ControlsFilterFilter = Reflect.TryMethod(typeof(ControlsFilter), "Filter");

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

        public static readonly MethodInfo WeaponManagerSetActiveStation = Reflect.TryMethod(
            typeof(WeaponManager), nameof(WeaponManager.SetActiveStation));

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

        public static readonly MethodInfo MountedCargoRailLaunch = AccessTools.DeclaredMethod(
            typeof(MountedCargo), "RailLaunch", new[] { typeof(Unit), typeof(Unit) });

        public static readonly MethodInfo MountedCargoOnPartDetached = Reflect.TryMethod(
            typeof(MountedCargo), "MountedCargo_OnPartDetached");

        public static readonly MethodInfo MountedCargoRearm = Reflect.TryMethod(
            typeof(MountedCargo), nameof(MountedCargo.Rearm));

        public static readonly MethodInfo GunFire = Reflect.TryMethod(typeof(Gun), nameof(Gun.Fire));

        public static readonly MethodInfo GunSpawnBullet = Reflect.TryMethod(typeof(Gun), "SpawnBullet");

        public static readonly MethodInfo GunFixedUpdate = Reflect.TryMethod(typeof(Gun), "FixedUpdate");

        public static readonly MethodInfo TurretAimTurretPos = Reflect.TryMethod(
            typeof(Turret), "AimTurret", new[] { typeof(Vector3) });

        public static readonly MethodInfo TurretAimTurretStation = Reflect.TryMethod(
            typeof(Turret), "AimTurret", new[] { typeof(WeaponStation) });

        public static readonly MethodInfo TurretSetTarget = Reflect.TryMethod(typeof(Turret), nameof(Turret.SetTarget));

        public static readonly MethodInfo TurretDatalinkTargetSearch = Reflect.TryMethod(
            typeof(Turret), "DatalinkTargetSearch");

        public static readonly MethodInfo TurretAssessTargetPriority = Reflect.TryMethod(
            typeof(Turret), "AssessTargetPriority");

        public static readonly MethodInfo TurretFixedUpdate = Reflect.TryMethod(typeof(Turret), "FixedUpdate");

        public static readonly MethodInfo TurretChooseTarget = Reflect.TryMethod(
            typeof(Turret), "ChooseTarget", new[] { typeof(bool) });

        public static readonly MethodInfo MissileLauncherFire = Reflect.TryMethod(
            typeof(MissileLauncher), nameof(MissileLauncher.Fire));

        public static readonly FieldInfo MissileLauncherMaxAmmo = Reflect.Field(typeof(MissileLauncher), "maxAmmo");

        public static readonly MethodInfo HardpointSpawnMount = Reflect.TryMethod(
            typeof(Hardpoint), nameof(Hardpoint.SpawnMount), new[] { typeof(Aircraft), typeof(WeaponMount) });

        public static readonly MethodInfo AutopilotPlaneAutoAim = Reflect.TryMethod(
            typeof(AutopilotPlane), nameof(AutopilotPlane.AutoAim),
            new[]
            {
                typeof(GlobalPosition), typeof(bool), typeof(bool), typeof(bool),
                typeof(float), typeof(float), typeof(bool), typeof(float), typeof(Vector3)
            });

        public static readonly FieldInfo SarhSeekerTargetTransform = Reflect.Field(
            typeof(SARHSeeker), "targetTransform");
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
            typeof(Rigidbody), nameof(Rigidbody.velocity));
    }

    internal static class UiRefs
    {
        public static readonly MethodInfo CombatHudDisplayCountermeasureAmmo = Reflect.TryMethod(
            typeof(CombatHUD), nameof(CombatHUD.DisplayCountermeasureAmmo));

        public static readonly MethodInfo CombatHudToggleAutoControl = Reflect.TryMethod(
            typeof(CombatHUD), nameof(CombatHUD.ToggleAutoControl));

        public static readonly FieldInfo CombatHudCountermeasureName = Reflect.Field(
            typeof(CombatHUD), "countermeasureName");

        public static readonly FieldInfo CombatHudCountermeasureAmmo = Reflect.Field(
            typeof(CombatHUD), "countermeasureAmmo");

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
        Check(MirageRefs.ClientObjectManagerGetSpawnHandler, "ClientObjectManager.GetSpawnHandler", missing);

        if (!Application.isBatchMode)
        {
            Check(UrpRefs.CameraDataCachedVolumeStacks, "UniversalAdditionalCameraData.s_CachedVolumeStacks", missing);
            Check(UrpRefs.VolumeManagerDefaultStack, "VolumeManager.m_DefaultStack", missing);
            Check(UrpRefs.UniversalRendererPostProcessPass, "UniversalRenderer.postProcessPass", missing);
            Check(UrpRefs.PostProcessPassData, "PostProcessPass.m_Data", missing);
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
        Check(NativeCore.MissileNetworkTransformApplySnapshot, "MissileNetworkTransform.ApplySnapshot", missing);
        Check(NativeCore.ThreatListMissileAlarmSetup, "ThreatList.MissileAlarm.Setup", missing);
        Check(NativeCore.NavLightToggle, "NavLights.NavLight.Toggle", missing);
        Check(NativeCore.SoundManagerPlayInterfaceOneShot, "SoundManager.PlayInterfaceOneShot", missing);
        Check(NativeCore.SoundManagerPlayInterface, "SoundManager.PlayInterface", missing);
        Check(NativeCore.SoundManagerPlayMenuOneShot, "SoundManager.PlayMenuOneShot", missing);
        Check(NativeCore.SoundManagerPlayMenu, "SoundManager.PlayMenu", missing);
        Check(NativeCore.BulletTrajectoryTrace, "BulletSim.Bullet.TrajectoryTrace", missing);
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
        Check(NativeCore.AeroPartTakeShockwave, "AeroPart.TakeShockwave", missing);
        Check(NativeCore.BuildingUnitDisabled, "Building.UnitDisabled", missing);
        Check(NativeCore.BuildingOnStartClient, "Building.OnStartClient", missing);
        Check(NativeCore.BuildingOnStartServer, "Building.OnStartServer", missing);
        Check(NativeCore.FactionHqAddSupplyUnit, "FactionHQ.AddSupplyUnit", missing);
        Check(NativeCore.FactionHqOnMissionLoad, "FactionHQ.OnMissionLoad", missing);
        Check(NativeCore.FactionHqRpcUpdateTrackingInfo, "FactionHQ.RpcUpdateTrackingInfo", missing);
        Check(NativeCore.NetworkManagerRegisterPrefabs, "NetworkManagerNuclearOption.RegisterPrefabs", missing);
        Check(NativeCore.DamageEffectsBlastFrag, "DamageEffects.BlastFrag", missing);
        Check(NativeCore.BlastManagerAddBlast, "BlastManager.AddBlast", missing);
        Check(NativeCore.SpawnerSpawnUnit, "Spawner.SpawnUnit", missing);
        Check(NativeCore.FactoryProduceUnit, "Factory.ProduceUnit", missing);
        Check(NativeCore.FactoryProduceWarhead, "Factory.ProduceWarhead", missing);
        Check(NativeCore.MountedTroopsFire, "MountedTroops.Fire", missing);
        Check(NativeCore.RearmerOnInitialize, "Rearmer.Rearmer_OnInitialize", missing);
        Check(NativeCore.RearmerOnUnitDisabled, "Rearmer.Rearmer_OnUnitDisabled", missing);
        Check(NativeCore.RearmerOnChangeFaction, "Rearmer.Rearmer_OnChangeFaction", missing);
        Check(NativeCore.TargetDetectorDetectTarget, "TargetDetector.DetectTarget", missing);
        Check(NativeCore.RadarGetRadarRange, "Radar.GetRadarRange", missing);
        Check(NativeCore.UnitAwake, "Unit.Awake", missing);
        Check(NativeCore.UnitInitializeUnit, "Unit.InitializeUnit", missing);
        Check(NativeCore.AudioSourcePlay, "AudioSource.Play", missing);
        Check(NativeCore.AudioSourcePlayDelayed, "AudioSource.PlayDelayed", missing);
        Check(NativeCore.AudioSourcePlayOneShot, "AudioSource.PlayOneShot", missing);

        Check(AircraftRefs.AircraftRpcDamage, "Aircraft.UserCode_RpcDamage_*", missing);
        Check(AircraftRefs.AircraftRpcJettisonCanopy, "Aircraft.UserCode_RpcJettisonCanopy_*", missing);
        Check(AircraftRefs.AircraftUnitDisabled, "Aircraft.UnitDisabled", missing);
        Check(AircraftRefs.AircraftUseFuel, "Aircraft.UseFuel", missing);
        Check(AircraftRefs.AircraftSetTurretVector, "Aircraft.SetTurretVector", missing);
        Check(AircraftRefs.AircraftSelectionMenuSpawnPreview, "AircraftSelectionMenu.SpawnPreview", missing);
        Check(AircraftRefs.ControlsFilterFilter, "ControlsFilter.Filter", missing);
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
        Check(AircraftRefs.WeaponManagerSetActiveStation, "WeaponManager.SetActiveStation", missing);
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
        Check(AircraftRefs.MountedCargoRailLaunch, "MountedCargo.RailLaunch", missing);
        Check(AircraftRefs.MountedCargoOnPartDetached, "MountedCargo.MountedCargo_OnPartDetached", missing);
        Check(AircraftRefs.MountedCargoRearm, "MountedCargo.Rearm", missing);
        Check(AircraftRefs.GunFire, "Gun.Fire", missing);
        Check(AircraftRefs.GunSpawnBullet, "Gun.SpawnBullet", missing);
        Check(AircraftRefs.GunFixedUpdate, "Gun.FixedUpdate", missing);
        Check(AircraftRefs.TurretAimTurretPos, "Turret.AimTurret(Vector3)", missing);
        Check(AircraftRefs.TurretAimTurretStation, "Turret.AimTurret(WeaponStation)", missing);
        Check(AircraftRefs.TurretSetTarget, "Turret.SetTarget", missing);
        Check(AircraftRefs.TurretDatalinkTargetSearch, "Turret.DatalinkTargetSearch", missing);
        Check(AircraftRefs.TurretAssessTargetPriority, "Turret.AssessTargetPriority", missing);
        Check(AircraftRefs.TurretFixedUpdate, "Turret.FixedUpdate", missing);
        Check(AircraftRefs.TurretChooseTarget, "Turret.ChooseTarget", missing);
        Check(AircraftRefs.MissileLauncherFire, "MissileLauncher.Fire", missing);
        Check(AircraftRefs.MissileLauncherMaxAmmo, "MissileLauncher.maxAmmo", missing);
        Check(AircraftRefs.HardpointSpawnMount, "Hardpoint.SpawnMount", missing);
        Check(AircraftRefs.AutopilotPlaneAutoAim, "AutopilotPlane.AutoAim", missing);
        Check(AircraftRefs.SarhSeekerTargetTransform, "SARHSeeker.targetTransform", missing);

        Check(TheaterAndAiRefs.HangarGetAvailableAircraft, "Hangar.GetAvailableAircraft", missing);
        Check(TheaterAndAiRefs.HangarCanSpawnAircraft, "Hangar.CanSpawnAircraft", missing);
        Check(TheaterAndAiRefs.HangarOnStartServer, "Hangar.OnStartServer", missing);
        Check(TheaterAndAiRefs.HangarOnStartClient, "Hangar.OnStartClient", missing);
        Check(TheaterAndAiRefs.AirbaseCaptureDefenseGetter, "Airbase.ICapturable.get_CaptureDefense", missing);
        Check(TheaterAndAiRefs.AirbaseCaptureFaction, "Airbase.CaptureFaction", missing);
        Check(TheaterAndAiRefs.CaptureApplyChange, "Capture.ApplyChange", missing);
        Check(TheaterAndAiRefs.MissionPositionTryGetClosestPosition, "MissionPosition.TryGetClosestPosition", missing);
        Check(TheaterAndAiRefs.MissionPositionTryGetClosestDistance, "MissionPosition.TryGetClosestDistance", missing);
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
        Check(TheaterAndAiRefs.RigidbodyVelocitySetter, "Rigidbody.set_velocity", missing);

        Check(UiRefs.CombatHudDisplayCountermeasureAmmo, "CombatHUD.DisplayCountermeasureAmmo", missing);
        Check(UiRefs.CombatHudToggleAutoControl, "CombatHUD.ToggleAutoControl", missing);
        CheckFieldType(UiRefs.CombatHudCountermeasureName, typeof(TextMeshProUGUI), "CombatHUD.countermeasureName", missing);
        CheckFieldType(UiRefs.CombatHudCountermeasureAmmo, typeof(TextMeshProUGUI), "CombatHUD.countermeasureAmmo", missing);
        Check(UiRefs.MapIconUpdateColor, "MapIcon.UpdateColor", missing);
        Check(UiRefs.UnitMapIconUpdateColor, "UnitMapIcon.UpdateColor", missing);
        Check(UiRefs.UnitMapIconSetIcon, "UnitMapIcon.SetIcon", missing);
        Check(UiRefs.UnitMapIconUpdateIcon, "UnitMapIcon.UpdateIcon", missing);
        Check(UiRefs.AircraftActionsReportText, "AircraftActionsReport.ReportText", missing);
        Check(UiRefs.GridLabelsUpdateMinorGridLabels, "GridLabels.UpdateMinorGridLabels", missing);
        Check(UiRefs.GridLabelsOnMapChanged, "GridLabels.GridLabels_OnMapChanged", missing);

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
