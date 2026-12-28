using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using HarmonyLib;
using NuclearOption.Effects;
using NuclearOption.NetworkTransforms;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using NuclearOption.SceneLoading;
using UnityEngine;

namespace BoscaliSummer.Core.Game;

/// <summary>
/// The part of the private game member lookups for missiles and seekers, damage, blasts, buildings, unit spawning,
/// factories, rearming and sounds, plus access by name for content packs.
/// </summary>
internal static partial class GameRefs
{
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
}
