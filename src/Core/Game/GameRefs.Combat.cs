using System;
using System.Collections.Generic;
using System.Reflection;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using NuclearOption.Effects;
using UnityEngine;

namespace BoscaliSummer.Core.Game;

internal static partial class GameRefs
{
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
}
