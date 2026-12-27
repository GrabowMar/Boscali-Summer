using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using NuclearOption.SceneLoading;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace BoscaliSummer.Core.Game;

internal static partial class GameRefs
{
    private static bool startupValidated;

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
        CheckFieldType(AircraftRefs.ColorableMountColorableRenderers, typeof(Renderer[]), "ColorableMount.colorableRenderers", missing);
        Check(AircraftRefs.ColorableMountColorableRenderersRef, "ColorableMount.colorableRenderers(ref)", missing);
        CheckFieldType(AircraftRefs.ColorableMountSkinnableRenderers, typeof(Renderer[]), "ColorableMount.skinnableRenderers", missing);
        Check(AircraftRefs.ColorableMountSkinnableRenderersRef, "ColorableMount.skinnableRenderers(ref)", missing);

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
