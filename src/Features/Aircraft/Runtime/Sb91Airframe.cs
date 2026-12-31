using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using HarmonyLib;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Cached private reflection handles for Nuclear Option's native SwingWingController so the
/// SB-91 Needletail retains real variable-sweep wing physics, HUD sweep gauge, and aero changes.
/// </summary>
internal static class Sb91SwingRefs
{
    internal static readonly Type RotatorType = AccessTools.Inner(typeof(SwingWingController), "RotatorInput");
    internal static readonly Type AeroPropType = RotatorType != null ? AccessTools.Inner(RotatorType, "SweepAeroProperties") : null;

    internal static readonly FieldInfo Aircraft = Reflect.Field(typeof(SwingWingController), "aircraft");
    internal static readonly AccessTools.FieldRef<SwingWingController, Aircraft> AircraftRef = Reflect.FieldRef<SwingWingController, Aircraft>(Aircraft);
    internal static readonly FieldInfo Rotators = Reflect.Field(typeof(SwingWingController), "rotators");
    internal static readonly FieldInfo LockingSurfaces = Reflect.Field(typeof(SwingWingController), "lockingControlSurfaces");
    internal static readonly AccessTools.FieldRef<SwingWingController, ControlSurface[]> LockingSurfacesRef = Reflect.FieldRef<SwingWingController, ControlSurface[]>(LockingSurfaces);
    internal static readonly FieldInfo ForwardMach = Reflect.Field(typeof(SwingWingController), "forwardMach");
    internal static readonly AccessTools.FieldRef<SwingWingController, float> ForwardMachRef = Reflect.FieldRef<SwingWingController, float>(ForwardMach);
    internal static readonly FieldInfo SweptMach = Reflect.Field(typeof(SwingWingController), "sweptMach");
    internal static readonly AccessTools.FieldRef<SwingWingController, float> SweptMachRef = Reflect.FieldRef<SwingWingController, float>(SweptMach);
    internal static readonly FieldInfo AxisRemapLower = Reflect.Field(typeof(SwingWingController), "axisRemapLower");
    internal static readonly AccessTools.FieldRef<SwingWingController, float> AxisRemapLowerRef = Reflect.FieldRef<SwingWingController, float>(AxisRemapLower);
    internal static readonly FieldInfo AxisRemapUpper = Reflect.Field(typeof(SwingWingController), "axisRemapUpper");
    internal static readonly AccessTools.FieldRef<SwingWingController, float> AxisRemapUpperRef = Reflect.FieldRef<SwingWingController, float>(AxisRemapUpper);
    internal static readonly FieldInfo SwingMode = Reflect.Field(typeof(SwingWingController), "swingWingMode");
    internal static readonly AccessTools.FieldRef<SwingWingController, SwingWingController.SwingWingMode> SwingModeRef =
        Reflect.FieldRef<SwingWingController, SwingWingController.SwingWingMode>(SwingMode);
    internal static readonly FieldInfo DisplayAngleMin = Reflect.Field(typeof(SwingWingController), "displayAngleMin");
    internal static readonly AccessTools.FieldRef<SwingWingController, float> DisplayAngleMinRef = Reflect.FieldRef<SwingWingController, float>(DisplayAngleMin);
    internal static readonly FieldInfo DisplayAngleMax = Reflect.Field(typeof(SwingWingController), "displayAngleMax");
    internal static readonly AccessTools.FieldRef<SwingWingController, float> DisplayAngleMaxRef = Reflect.FieldRef<SwingWingController, float>(DisplayAngleMax);

    internal static readonly FieldInfo RotPart = RotatorType != null ? Reflect.Field(RotatorType, "part") : null;
    internal static readonly FieldInfo RotCriticalParts = RotatorType != null ? Reflect.Field(RotatorType, "criticalParts") : null;
    internal static readonly FieldInfo RotAnchor = RotatorType != null ? Reflect.Field(RotatorType, "anchor") : null;
    internal static readonly FieldInfo RotCounterRotators = RotatorType != null ? Reflect.Field(RotatorType, "counterRotators") : null;
    internal static readonly FieldInfo RotConnectedParts = RotatorType != null ? Reflect.Field(RotatorType, "connectedParts") : null;
    internal static readonly FieldInfo RotSolverIterations = RotatorType != null ? Reflect.Field(RotatorType, "solverIterations") : null;
    internal static readonly FieldInfo RotMinAngle = RotatorType != null ? Reflect.Field(RotatorType, "minAngle") : null;
    internal static readonly FieldInfo RotMaxAngle = RotatorType != null ? Reflect.Field(RotatorType, "maxAngle") : null;
    internal static readonly FieldInfo RotSpeed = RotatorType != null ? Reflect.Field(RotatorType, "rotationSpeed") : null;
    internal static readonly FieldInfo RotSpring = RotatorType != null ? Reflect.Field(RotatorType, "spring") : null;
    internal static readonly FieldInfo RotDamp = RotatorType != null ? Reflect.Field(RotatorType, "damp") : null;
    internal static readonly FieldInfo RotBreakStrength = RotatorType != null ? Reflect.Field(RotatorType, "breakStrength") : null;
    internal static readonly FieldInfo RotSweepAero = RotatorType != null ? Reflect.Field(RotatorType, "sweepAeroProperties") : null;

    internal static readonly FieldInfo AeroPart = AeroPropType != null ? Reflect.Field(AeroPropType, "part") : null;
    internal static readonly FieldInfo AeroAreaChange = AeroPropType != null ? Reflect.Field(AeroPropType, "swingAreaChange") : null;
    internal static readonly FieldInfo AeroDragChange = AeroPropType != null ? Reflect.Field(AeroPropType, "swingDragChange") : null;
}

internal static class Sb91Template
{
    internal const string Key = Sb91Domain.JsonKey;
    internal const string DonorKey = Sb91Domain.DonorKey;
    internal const string Subsystem = Sb91Domain.Subsystem;

    private static readonly Regex HiddenParasiteMesh = new Regex(
        "gear|wheel|strut|lg_|tyre|tire|damage|destroy|broken|debris|pilot|ladder|chock",
        RegexOptions.IgnoreCase);

    private static NetworkManagerNuclearOption registeredManager;
    private static Encyclopedia catalogue;

    internal static AircraftDefinition Definition { get; private set; }

    internal static bool Is(Aircraft aircraft) =>
        aircraft != null &&
        aircraft.definition != null &&
        aircraft.definition.jsonKey == Key;

    internal static void Unlist(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null) return;
        AirframePrefabBank.UnlistFromCatalogue(encyclopedia, Key, Definition);
    }

    internal static void Register(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null || !MissionProfile.AllowsModule(Subsystem) || !Sb91Visuals.HasBundlePrefab) return;
        if (!AirframePrefabBank.TryResolveDonor(DonorKey, out AircraftDefinition donor)) return;

        if (Definition == null || Definition.unitPrefab == null)
            Build(encyclopedia, donor);
        if (Definition == null) return;
        catalogue = encyclopedia;

        AirframePrefabBank.RegisterInCatalogue(encyclopedia, Definition, ref registeredManager);
        Debug.Log("[SB91] Registered " + Definition.unitName + " (" + Key + ") from donor " + DonorKey + ".");
    }

    internal static void Reset()
    {
        AircraftDefinition def = Definition;
        AirframePrefabBank.Teardown(ref catalogue, ref def, Key, ref registeredManager);
        Definition = null;
        Sb91Visuals.Release();
    }

    internal static void PrepareAeroPart(AeroPart part)
    {
        if (part == null) return;
        part.airflowChanneling = 0f;
        AirframeHitboxes.Measure(part);
    }

    private static void Build(Encyclopedia encyclopedia, AircraftDefinition donor)
    {
        if (!AirframePrefabBank.TryCloneDonor(donor, Key, Sb91Domain.PrefabHash,
                out GameObject prefab, out AircraftDefinition def, out AircraftParameters parameters, out Aircraft aircraft))
            return;

        def.unitName = Sb91Domain.UnitName;
        def.code = Sb91Domain.Code;
        def.bogeyName = "Light Air Carrier";
        def.description =
            "Variable-sweep light airborne aircraft carrier (70.4 m length, 75.0 m span, 232.6 t empty, 520 t MTOW). " +
            "Powered by four 250/360 kN afterburning turbofans in twin dorsal pods with inner-engine cruise sleep shutters. " +
            "Carries two belly parasite fighters (FS-12 Revoker or FS-20 Vortex) on folding two-link catch arms with 36 contour " +
            "fingers and boarding hoods, two stern UCAV drone bays with 22 m drogue reels, and dual point-defense IR lasers.";
        def.radarSize = Sb91Domain.RadarSize;
        def.armorTier = Sb91Domain.ArmorTier;
        def.value = Sb91Domain.ValueCredits;
        def.manpower = 8;
        def.length = Sb91Domain.LengthM;
        def.width = Sb91Domain.SpanM;
        def.height = Sb91Domain.HeightM;
        def.restRotation = Vector3.zero;
        def.spawnOffset = new Vector3(0f, Sb91Domain.SpawnOffsetY, 0f);
        def.roleIdentity.antiAir = 0.6f;
        def.roleIdentity.antiSurface = 0.5f;
        def.roleIdentity.antiMissile = 0.8f;

        if (def.aircraftInfo != null)
        {
            def.aircraftInfo.emptyWeight = Sb91Domain.EmptyMassKg;
            def.aircraftInfo.maxWeight = Sb91Domain.MtowKg;
            def.aircraftInfo.maxSpeed = Sb91Domain.MaxSpeedKmh;
            def.aircraftInfo.stallSpeed = Sb91Domain.StallSpeedKmh;
            def.aircraftInfo.maneuverability = Sb91Domain.Maneuverability;
        }

        parameters.aircraftName = Sb91Domain.UnitName;
        parameters.aircraftGLimit = Sb91Domain.AircraftGLimit;
        parameters.DefaultFuelLevel = Sb91Domain.DefaultFuelLevel;
        parameters.maxSpeed = Sb91Domain.MaxSpeedMs;
        parameters.takeoffSpeed = Sb91Domain.TakeoffSpeedMs;
        parameters.takeoffDistance = 1910f;
        parameters.verticalLanding = false;
        parameters.approachSpeed = Sb91Domain.ApproachSpeedMs;
        parameters.landingSpeed = Sb91Domain.LandingSpeedMs;
        parameters.shortLandingSpeed = Sb91Domain.LandingSpeedMs;
        parameters.groundTurningRadius = 38f;
        parameters.minimumRadarAlt = 80f;
        parameters.cruiseThrottle = 0.72f;
        parameters.DefaultPlayerLoadout = new Loadout();
        parameters.StandardLoadouts = new[]
        {
            new StandardLoadout { Name = "Carrier Complement", loadout = new Loadout(), FuelRatio = Sb91Domain.DefaultFuelLevel },
            new StandardLoadout { Name = "Long-Range Tanker", loadout = new Loadout(), FuelRatio = 1.0f },
        };
        parameters.liveries = FactionCatalog.BuildLiveries(
            donor.aircraftParameters,
            (Sb91Domain.LiveryKeys[0], FactionCatalog.Bdf),
            (Sb91Domain.LiveryKeys[1], FactionCatalog.Pala));
        Definition = def;

        Dictionary<string, Transform> nodes = Sb91Visuals.InstallModel(aircraft);
        Dictionary<string, AeroPart> parts = RefitAirframe(aircraft, nodes);
        RefitPropulsion(aircraft, parts, nodes);
        RefitSwingWings(aircraft, parts, nodes);
        RefitGear(aircraft, parts, nodes);
        RefitSensorsAndCounters(aircraft, parts, nodes, encyclopedia);
        InstallCarriedVisuals(encyclopedia, nodes);

        Sb91Systems systems = prefab.AddComponent<Sb91Systems>();
        systems.Bind(aircraft, nodes);

        Sb91Cockpit.Refit(aircraft, parameters, nodes);
        Sb91Visuals.RefitMaterials(aircraft, nodes);

        AirframeEffects.ShowDonorParticles(aircraft);
        FixParticleMaterials(aircraft);
        AeroPart rootPart = aircraft.GetComponent<AeroPart>();
        if (rootPart != null)
            AirframeEffects.RehomeVapour(aircraft, "vaporCone", rootPart.name, new Vector3(0.5f, 0.60f, 0.50f));
        AirframeEffects.RehomeVapour(aircraft, "wingtipvortex_L", "WingTip_L", new Vector3(0.02f, 0.50f, 0.15f));
        AirframeEffects.RehomeVapour(aircraft, "wingtipvortex_R", "WingTip_R", new Vector3(0.98f, 0.50f, 0.15f));
        AirframeEffects.RehomeVapour(aircraft, "wingVapor_L", "WingGlove_L", new Vector3(0.50f, 1.00f, 0.50f));
        AirframeEffects.RehomeVapour(aircraft, "wingVapor_R", "WingGlove_R", new Vector3(0.50f, 1.00f, 0.50f));

        AirframeDamage.Standard(aircraft, "Nacelle_L", "Nacelle_R");
        // Wings kept a PartJoint until here for torn faces and debris; in flight SwingWingController hinges them instead.
        if (parts.TryGetValue("Wing_L", out AeroPart wl)) wl.Joints = Array.Empty<PartJoint>();
        if (parts.TryGetValue("Wing_R", out AeroPart wr)) wr.Joints = Array.Empty<PartJoint>();

        AirframeHitboxes.Wire(aircraft);
        prefab.AddComponent<AirframeInternalCollisionFilter>().Configure(aircraft);

        float totalMass = 0f;
        foreach (UnitPart part in prefab.GetComponentsInChildren<UnitPart>(true))
            if (part != null) totalMass += part.mass;
        if (totalMass > 1000f) def.mass = totalMass;

        RefitLights(aircraft, nodes, systems);
        AirframeInternals.GroupLods(aircraft);
        AirframeSound.Give(aircraft, "sb91");
    }

    private static void FixParticleMaterials(Aircraft aircraft)
    {
        // Trail-only donor vortices (wingtipvortex_L/R) leave sharedMaterial null with renderMode == None,
        // which AirframeStudio.Broken flags as a null slot in sharedMaterials. Mirror trailMaterial safely.
        foreach (ParticleSystemRenderer psr in aircraft.GetComponentsInChildren<ParticleSystemRenderer>(true))
        {
            if (psr == null || !psr.enabled) continue;
            Material main = psr.sharedMaterial;
            Material trail = psr.trailMaterial;
            if (main == null && trail != null) psr.sharedMaterial = trail;
            else if (trail == null && main != null && psr.sharedMaterials.Length > 1) psr.trailMaterial = main;
            else if (main == null && trail == null) psr.enabled = false;
        }
    }

    private static Dictionary<string, AeroPart> RefitAirframe(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        var donorParts = new List<AeroPart>(aircraft.GetComponentsInChildren<AeroPart>(true));
        AeroPart rootAero = aircraft.GetComponent<AeroPart>();
        if (rootAero == null && donorParts.Count > 0) rootAero = donorParts[0];
        if (rootAero == null) throw new InvalidOperationException("SB-91 donor FastBomber1 has no root AeroPart.");

        PreserveSubsystemsOnRoot(aircraft, rootAero.transform);
        foreach (HighLiftDevice hld in aircraft.GetComponentsInChildren<HighLiftDevice>(true))
            if (hld != null) Object.DestroyImmediate(hld);
        foreach (Airbrake ab in aircraft.GetComponentsInChildren<Airbrake>(true))
            if (ab != null) Object.DestroyImmediate(ab);
        foreach (BayDoor bd in aircraft.GetComponentsInChildren<BayDoor>(true))
            if (bd != null) Object.DestroyImmediate(bd);

        // Approved spec: no guns or hardpoint weapons on the Needletail itself.
        if (aircraft.weaponManager != null)
            aircraft.weaponManager.hardpointSets = Array.Empty<HardpointSet>();

        FuelTank templateTank = aircraft.GetComponentInChildren<FuelTank>(true);
        ControlSurface templateSurface = aircraft.GetComponentInChildren<ControlSurface>(true);
        AudioClip breakClip = null;
        AudioClip canopyHit = null;
        for (int i = 0; i < donorParts.Count; i++)
        {
            AeroPart donor = donorParts[i];
            if (donor == null) continue;
            if (donor.name.IndexOf("cockpit", StringComparison.OrdinalIgnoreCase) >= 0) canopyHit = donor.hitSound;
            if (breakClip == null && donor.Joints != null)
            {
                for (int j = 0; j < donor.Joints.Length; j++)
                    if (donor.Joints[j].breakSound != null) { breakClip = donor.Joints[j].breakSound; break; }
            }
        }

        var partByName = new Dictionary<string, AeroPart>(Sb91Domain.ExteriorParts.Length, StringComparer.Ordinal);
        partByName[Sb91Domain.ExteriorParts[0].Name] = rootAero;
        rootAero.name = Sb91Domain.ExteriorParts[0].Name;
        rootAero.parentUnit = aircraft;
        rootAero.Joints = Array.Empty<PartJoint>();

        for (int i = 1; i < Sb91Domain.ExteriorParts.Length; i++)
        {
            Cb43Domain.PartSpec spec = Sb91Domain.ExteriorParts[i];
            var go = new GameObject(spec.Name) { layer = rootAero.gameObject.layer };
            go.transform.SetParent(rootAero.transform, false);
            AeroPart part = go.AddComponent<AeroPart>();
            part.parentUnit = aircraft;
            part.hitSound = spec.Name == "Fuselage_Fwd" && canopyHit != null ? canopyHit : rootAero.hitSound;
            part.disintegrateObjects = Array.Empty<GameObject>();
            partByName[spec.Name] = part;
        }

        for (int i = 0; i < Sb91Domain.ExteriorParts.Length; i++)
        {
            Cb43Domain.PartSpec spec = Sb91Domain.ExteriorParts[i];
            AeroPart part = partByName[spec.Name];
            Transform vis = nodes.TryGetValue(spec.Name, out Transform v) ? v : null;

            if (part != rootAero)
            {
                AeroPart parentPart = !string.IsNullOrEmpty(spec.ParentName) && partByName.TryGetValue(spec.ParentName, out AeroPart pr)
                    ? pr : rootAero;
                part.transform.SetParent(parentPart.transform, false);
                if (vis != null) part.transform.SetPositionAndRotation(vis.position, aircraft.transform.rotation);
            }

            part.parentUnit = aircraft;
            part.criticalPart = spec.Critical;
            part.mass = spec.MassKg;
            part.baseMass = spec.MassKg;
            part.hitPoints = 100f;
            part.structuralThreshold = 0f;
            part.integrityThreshold = -50f;
            part.centerOfLift = Vector3.zero;
            part.airflowChanneling = 0f;
            part.collisionExtents = Vector3.one * 0.65f;

            ApplyAeroStats(spec.Name, part);
            Cb43Template.ApplyDurability(spec, part, rootAero, IsControlSurface(spec.Name) ? 0.70f : spec.Critical ? 1.20f : 0.92f);

            Quaternion aeroFrame = ComputeAeroFrame(spec.Name, aircraft.transform);
            ControlSurface existingSurf = part.GetComponent<ControlSurface>();
            if (IsControlSurface(spec.Name))
            {
                if (existingSurf == null)
                {
                    existingSurf = part.gameObject.AddComponent<ControlSurface>();
                    if (templateSurface != null) existingSurf.servoSpeed = templateSurface.servoSpeed;
                }
                if (vis != null)
                {
                    var hinge = new GameObject(spec.Name + "_Hinge");
                    hinge.transform.SetParent(part.transform, false);
                    hinge.transform.SetPositionAndRotation(vis.position, aeroFrame);
                    vis.SetParent(hinge.transform, true);
                    existingSurf.visibleMesh = hinge;
                    existingSurf.attachedSurface = part;
                    part.liftNormal = hinge.transform;
                }
                else
                {
                    part.liftNormal = CreateAlignedLiftNormal(part, aeroFrame);
                }
                ConfigureControlSurface(spec.Name, existingSurf);
            }
            else
            {
                if (existingSurf != null) Object.DestroyImmediate(existingSurf);
                if (vis != null && part != rootAero) vis.SetParent(part.transform, true);
                part.liftNormal = CreateAlignedLiftNormal(part, aeroFrame);
            }

            if (part != rootAero)
            {
                AeroPart parentPart = partByName[spec.ParentName];
                var anchorGo = new GameObject(spec.Name + "_JointAnchor");
                anchorGo.transform.SetParent(part.transform, false);
                anchorGo.transform.SetPositionAndRotation(part.transform.position, aircraft.transform.rotation);
                float breakForce = spec.Critical ? 45000000f : 25000000f;
                part.Joints = new[]
                {
                    new PartJoint
                    {
                        connectedPart = parentPart,
                        tensor = null,
                        // Strictly < 20 so AeroPart.CreateJoints builds a FixedJoint (not a floppy HingeJoint).
                        solverIterations = 18,
                        breakForce = breakForce,
                        breakTorque = breakForce,
                        anchor = anchorGo.transform,
                        breakSound = breakClip,
                    },
                };
            }
        }

        ParentHelperNodes(partByName, nodes);

        for (int i = 0; i < donorParts.Count; i++)
        {
            AeroPart unused = donorParts[i];
            if (unused == null || unused == rootAero) continue;
            foreach (Collider c in unused.GetComponents<Collider>())
                if (c != null) Object.DestroyImmediate(c);
            foreach (ControlSurface cs in unused.GetComponents<ControlSurface>())
                if (cs != null) Object.DestroyImmediate(cs);
            Object.DestroyImmediate(unused);
        }

        InstallFuelTanks(partByName, templateTank, aircraft);
        ConfigureFbwAndAutopilot(aircraft);
        return partByName;
    }

    private static void PreserveSubsystemsOnRoot(Aircraft aircraft, Transform root)
    {
        void Keep<T>() where T : Component
        {
            foreach (T c in aircraft.GetComponentsInChildren<T>(true))
                if (c != null && c.transform != root) c.transform.SetParent(root, true);
        }
        Keep<global::Cockpit>();
        Keep<Canopy>();
        Keep<Pilot>();
        Keep<Turbofan>();
        Keep<JetNozzle>();
        Keep<SwingWingController>();
        Keep<LandingGear>();
        Keep<TargetDetector>();
        Keep<TargetCam>();
        Keep<LaserDesignator>();
        Keep<RadarLocator>();
        Keep<NavLights>();
        Keep<Countermeasure>();
    }

    private static void ParentHelperNodes(Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        void Move(string nodeName, string partName)
        {
            if (nodes.TryGetValue(nodeName, out Transform t) && t != null &&
                parts.TryGetValue(partName, out AeroPart p) && p != null &&
                !t.IsChildOf(p.transform))
                t.SetParent(p.transform, true);
        }

        // Gondola_Glass sits at FBX root; keep it on Fuselage_Fwd so it detaches/moves with the nose.
        Move("Gondola_Glass", "Fuselage_Fwd");
        Move("WingPivot_L", "Fuselage_Box");
        Move("WingPivot_R", "Fuselage_Box");
        Move("Exhaust_1", "Nacelle_L");
        Move("Exhaust_2", "Nacelle_L");
        Move("Exhaust_3", "Nacelle_R");
        Move("Exhaust_4", "Nacelle_R");
        Move("Laser_B", "Fuselage_Box");
        Move("Laser_N", "Fuselage_Fwd");
        Move("CamPoint", "Fuselage_Fwd");
        Move("CamPoint_2", "Fuselage_Fwd");
        Move("CamPoint_Chief", "Fuselage_Fwd");
        Move("PilotSeat_1", "Fuselage_Fwd");
        Move("PilotSeat_2", "Fuselage_Fwd");
        Move("PilotSeat_3", "Fuselage_Fwd");
        Move("HUD_Mount", "Fuselage_Fwd");
        Move("LG_Front_Mount", "Fuselage_Fwd");
        Move("LG_Main_Mount_L", "Boom_L");
        Move("LG_Main_Mount_R", "Boom_R");
        Move("NavLight_Port", "WingTip_L");
        Move("NavLight_Stbd", "WingTip_R");
        Move("NavLight_Tail", "Tail_Flap");
        Move("ReceiverPoint", "Fuselage_Fwd");
    }

    private static void RefitPropulsion(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        Turbofan[] fans = aircraft.GetComponentsInChildren<Turbofan>(true);
        if (fans == null || fans.Length == 0) return;

        Array.Sort(fans, (a, b) => string.CompareOrdinal(a != null ? a.name : "", b != null ? b.name : ""));
        var exhaustAnchors = new List<Transform>(fans.Length);
        var boundEngines = new List<Turbofan>(fans.Length);

        for (int i = 0; i < fans.Length; i++)
        {
            Turbofan fan = fans[i];
            if (fan == null) continue;
            bool isPort = i < 2;
            AeroPart hostPart = parts.TryGetValue(isPort ? "Nacelle_L" : "Nacelle_R", out AeroPart nac) ? nac : parts["Fuselage_Mid"];

            fan.staticThrust = Sb91Domain.EngineDryThrustN;
            if (GameRefs.AircraftRefs.TurbofanPartRef != null)
                GameRefs.AircraftRefs.TurbofanPartRef(fan) = hostPart;
            if (GameRefs.AircraftRefs.TurbofanFuelMinRef != null)
                GameRefs.AircraftRefs.TurbofanFuelMinRef(fan) = 0.22f;
            if (GameRefs.AircraftRefs.TurbofanFuelMaxRef != null)
                GameRefs.AircraftRefs.TurbofanFuelMaxRef(fan) = 2.60f;

            if (GameRefs.AircraftRefs.TurbofanCriticalPartType != null && GameRefs.AircraftRefs.TurbofanCriticalParts != null)
            {
                object crit = Activator.CreateInstance(GameRefs.AircraftRefs.TurbofanCriticalPartType, true);
                GameRefs.AircraftRefs.TurbofanCritPart?.SetValue(crit, hostPart);
                GameRefs.AircraftRefs.TurbofanCritThreshold?.SetValue(crit, 0.25f);
                GameRefs.AircraftRefs.TurbofanCritWeight?.SetValue(crit, 1f);
                Array arr = Array.CreateInstance(GameRefs.AircraftRefs.TurbofanCriticalPartType, 1);
                arr.SetValue(crit, 0);
                GameRefs.AircraftRefs.TurbofanCriticalParts.SetValue(fan, arr);
            }

            string exhaustKey = "Exhaust_" + (i + 1);
            Transform exhaustTf = nodes.TryGetValue(exhaustKey, out Transform ex) && ex != null ? ex : hostPart.transform;
            if (exhaustTf != hostPart.transform)
                exhaustTf.rotation = aircraft.transform.rotation;
            exhaustAnchors.Add(exhaustTf);
            boundEngines.Add(fan);
            fan.transform.SetParent(hostPart.transform, false);
            fan.transform.SetPositionAndRotation(exhaustTf.position, aircraft.transform.rotation);

            JetNozzle[] nozzles = GameRefs.AircraftRefs.TurbofanNozzlesRef != null
                ? GameRefs.AircraftRefs.TurbofanNozzlesRef(fan)
                : null;
            if (nozzles != null)
            {
                for (int n = 0; n < nozzles.Length; n++)
                {
                    JetNozzle jn = nozzles[n];
                    if (jn == null) continue;
                    jn.transform.SetParent(hostPart.transform, false);
                    jn.transform.SetPositionAndRotation(exhaustTf.position, aircraft.transform.rotation);
                    if (GameRefs.AircraftRefs.JetNozzlePartRef != null)
                        GameRefs.AircraftRefs.JetNozzlePartRef(jn) = hostPart;
                    if (GameRefs.AircraftRefs.JetNozzleThrustTransformRef != null)
                        GameRefs.AircraftRefs.JetNozzleThrustTransformRef(jn) = exhaustTf;

                    Array abs = GameRefs.AircraftRefs.JetNozzleAfterburnersGetter != null
                        ? GameRefs.AircraftRefs.JetNozzleAfterburnersGetter(jn)
                        : null;
                    if (abs != null)
                    {
                        for (int a = 0; a < abs.Length; a++)
                        {
                            object ab = abs.GetValue(a);
                            if (ab == null) continue;
                            GameRefs.AircraftRefs.JetAfterburnerThrust?.SetValue(ab, Sb91Domain.EngineWetExtraThrustN);
                            GameRefs.AircraftRefs.JetAfterburnerFuel?.SetValue(ab, 0.85f);
                            GameRefs.AircraftRefs.JetAfterburnerDirection?.SetValue(ab, exhaustTf);
                            if (GameRefs.AircraftRefs.JetAfterburnerFlame?.GetValue(ab) is Renderer flame && flame != null)
                            {
                                flame.transform.SetParent(exhaustTf, false);
                                flame.transform.localPosition = Vector3.zero;
                                flame.transform.localRotation = Quaternion.identity;
                                flame.gameObject.SetActive(false);
                            }
                        }
                    }
                }
            }
        }

        if (exhaustAnchors.Count > 0)
            aircraft.gameObject.AddComponent<Sb91ThrustFxDriver>().Bind(
                exhaustAnchors.ToArray(),
                boundEngines.ToArray());
    }

    private static void RefitSwingWings(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        // FastBomber1 carries two SwingWingControllers: primary wing sweep on root and secondary folding rudders.
        // Keep ONLY primary on root; destroy secondary.
        SwingWingController[] controllers = aircraft.GetComponentsInChildren<SwingWingController>(true);
        SwingWingController primary = null;
        for (int i = 0; i < controllers.Length; i++)
        {
            SwingWingController sw = controllers[i];
            if (sw == null) continue;
            if (sw.gameObject == aircraft.gameObject && primary == null) primary = sw;
            else Object.DestroyImmediate(sw);
        }
        if (primary == null) primary = aircraft.gameObject.AddComponent<SwingWingController>();

        if (!parts.TryGetValue("Wing_L", out AeroPart wingL) || !parts.TryGetValue("Wing_R", out AeroPart wingR) ||
            !parts.TryGetValue("WingGlove_L", out AeroPart gloveL) || !parts.TryGetValue("WingGlove_R", out AeroPart gloveR) ||
            !parts.TryGetValue("Fuselage_Box", out AeroPart wingBox))
            return;

        // Read FastBomber1's tuned HingeJoint spring/damper/break before overwriting rotators,
        // then scale for SB-91's ~10x wing inertia and 520 t bending loads (SetHingeJoint does NOT apply a 10x break multiplier).
        float swingSpring = 8000000f;
        float swingDamp = 1800000f;
        float swingBreak = 600000000f;
        if (Sb91SwingRefs.Rotators?.GetValue(primary) is Array donorRots && donorRots.Length > 0)
        {
            object dr = donorRots.GetValue(0);
            if (dr != null)
            {
                float ds = Sb91SwingRefs.RotSpring != null ? (float)Sb91SwingRefs.RotSpring.GetValue(dr) : 0f;
                float dd = Sb91SwingRefs.RotDamp != null ? (float)Sb91SwingRefs.RotDamp.GetValue(dr) : 0f;
                float db = Sb91SwingRefs.RotBreakStrength != null ? (float)Sb91SwingRefs.RotBreakStrength.GetValue(dr) : 0f;
                Debug.Log($"[SB91] Donor swing rotator: spring={ds:F0}, damp={dd:F0}, break={db:F0}");
                if (ds > 100f) swingSpring = Mathf.Clamp(ds * 10f, 50000f, 50000000f);
                if (dd > 10f) swingDamp = Mathf.Clamp(dd * 10f, 5000f, 10000000f);
                if (db > 1000f) swingBreak = Mathf.Max(600000000f, db * 10f);
            }
        }

        // Bolt the swing-wing HingeJoints directly onto the 127 t titanium carry-through Fuselage_Box (heavy->light 6:1 ratio)
        // instead of chaining through 5.2 t WingGlove fairings; WingGlove remains in criticalParts so glove hits jam sweep.
        Transform pivotL = BuildSwingHingeAnchor(nodes, "WingPivot_L", wingBox.transform, aircraft.transform, +90f);
        Transform pivotR = BuildSwingHingeAnchor(nodes, "WingPivot_R", wingBox.transform, aircraft.transform, -90f);

        if (Sb91SwingRefs.AircraftRef != null) Sb91SwingRefs.AircraftRef(primary) = aircraft;
        if (Sb91SwingRefs.ForwardMachRef != null) Sb91SwingRefs.ForwardMachRef(primary) = Sb91Domain.WingSweepForwardMach;
        if (Sb91SwingRefs.SweptMachRef != null) Sb91SwingRefs.SweptMachRef(primary) = Sb91Domain.WingSweepSweptMach;
        if (Sb91SwingRefs.AxisRemapLowerRef != null) Sb91SwingRefs.AxisRemapLowerRef(primary) = 0f;
        if (Sb91SwingRefs.AxisRemapUpperRef != null) Sb91SwingRefs.AxisRemapUpperRef(primary) = 1f;
        if (Sb91SwingRefs.DisplayAngleMinRef != null) Sb91SwingRefs.DisplayAngleMinRef(primary) = Sb91Domain.WingSweepMinDeg;
        if (Sb91SwingRefs.DisplayAngleMaxRef != null) Sb91SwingRefs.DisplayAngleMaxRef(primary) = Sb91Domain.WingSweepMaxDeg;

        if (Sb91SwingRefs.RotatorType != null && Sb91SwingRefs.Rotators != null)
        {
            Array rotators = Array.CreateInstance(Sb91SwingRefs.RotatorType, 2);
            rotators.SetValue(BuildRotatorInput(wingL, wingBox, gloveL, pivotL, swingSpring, swingDamp, swingBreak), 0);
            rotators.SetValue(BuildRotatorInput(wingR, wingBox, gloveR, pivotR, swingSpring, swingDamp, swingBreak), 1);
            Sb91SwingRefs.Rotators.SetValue(primary, rotators);
        }

        // Lock inner blown flaps when wings sweep aft past 15 deg.
        var locking = new List<ControlSurface>(2);
        if (parts.TryGetValue("Flap_L", out AeroPart fl) && fl != null && fl.TryGetComponent(out ControlSurface csL)) locking.Add(csL);
        if (parts.TryGetValue("Flap_R", out AeroPart fr) && fr != null && fr.TryGetComponent(out ControlSurface csR)) locking.Add(csR);
        if (Sb91SwingRefs.LockingSurfacesRef != null)
            Sb91SwingRefs.LockingSurfacesRef(primary) = locking.ToArray();
    }

    private static Transform BuildSwingHingeAnchor(
        Dictionary<string, Transform> nodes, string pivotKey, Transform boxParent, Transform root, float localEulerX)
    {
        Vector3 worldPos = nodes.TryGetValue(pivotKey, out Transform p) && p != null ? p.position : boxParent.position;
        // AeroPart.SetHingeJoint rotates anchorTransform about local +Z; orienting basis +/-90 deg X maps
        // local +Z to -Y (port) and +Y (starboard) so positive 0..+47.5 deg sweeps both wings smoothly aft.
        Transform basis = new GameObject(pivotKey + "_Basis").transform;
        basis.SetParent(boxParent, false);
        basis.SetPositionAndRotation(worldPos, root.rotation * Quaternion.Euler(localEulerX, 0f, 0f));

        Transform anchor = new GameObject(pivotKey + "_Anchor").transform;
        anchor.SetParent(basis, false);
        anchor.localPosition = Vector3.zero;
        anchor.localRotation = Quaternion.identity;
        return anchor;
    }

    private static object BuildRotatorInput(
        AeroPart wing, AeroPart wingBox, AeroPart glove, Transform anchor, float spring, float damp, float breakStrength)
    {
        object rot = Activator.CreateInstance(Sb91SwingRefs.RotatorType, true);
        Sb91SwingRefs.RotPart?.SetValue(rot, wing);
        Sb91SwingRefs.RotCriticalParts?.SetValue(rot, new[] { glove });
        Sb91SwingRefs.RotAnchor?.SetValue(rot, anchor);
        Sb91SwingRefs.RotCounterRotators?.SetValue(rot, Array.Empty<Transform>());
        Sb91SwingRefs.RotConnectedParts?.SetValue(rot, new[] { wingBox });
        Sb91SwingRefs.RotSolverIterations?.SetValue(rot, 24);
        Sb91SwingRefs.RotMinAngle?.SetValue(rot, 0f);
        Sb91SwingRefs.RotMaxAngle?.SetValue(rot, Sb91Domain.WingSweepDeltaDeg);
        Sb91SwingRefs.RotSpeed?.SetValue(rot, Sb91Domain.WingSweepRateDegPerSec);
        Sb91SwingRefs.RotSpring?.SetValue(rot, spring);
        Sb91SwingRefs.RotDamp?.SetValue(rot, damp);
        Sb91SwingRefs.RotBreakStrength?.SetValue(rot, breakStrength);

        if (Sb91SwingRefs.AeroPropType != null && Sb91SwingRefs.RotSweepAero != null)
        {
            object aero = Activator.CreateInstance(Sb91SwingRefs.AeroPropType, true);
            Sb91SwingRefs.AeroPart?.SetValue(aero, wing);
            Sb91SwingRefs.AeroAreaChange?.SetValue(aero, -32.0f);
            Sb91SwingRefs.AeroDragChange?.SetValue(aero, -0.90f);
            Array arr = Array.CreateInstance(Sb91SwingRefs.AeroPropType, 1);
            arr.SetValue(aero, 0);
            Sb91SwingRefs.RotSweepAero.SetValue(rot, arr);
        }
        return rot;
    }

    private static void RefitGear(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        LandingGear[] gears = aircraft.GetComponentsInChildren<LandingGear>(true);
        if (gears == null || gears.Length < 3) return;

        LandingGear noseGear = null;
        LandingGear leftGear = null;
        LandingGear rightGear = null;
        for (int i = 0; i < gears.Length; i++)
        {
            LandingGear lg = gears[i];
            if (lg == null) continue;
            if (lg.steering || lg.name.IndexOf("_F", StringComparison.OrdinalIgnoreCase) >= 0) noseGear = lg;
            else if (lg.name.IndexOf("_L", StringComparison.OrdinalIgnoreCase) >= 0) leftGear = lg;
            else if (lg.name.IndexOf("_R", StringComparison.OrdinalIgnoreCase) >= 0) rightGear = lg;
        }

        RebindGear(
            aircraft, noseGear, parts["Fuselage_Fwd"], nodes,
            "LG_Front_Mount", "Gear_N", "Gear_N_Slide",
            new[] { "Wheel_N" },
            new[] { ("GearDoor_N_L", -Sb91Domain.NoseDoorOpenDeg), ("GearDoor_N_R", +Sb91Domain.NoseDoorOpenDeg) },
            Sb91Domain.NoseGear, isNose: true);

        RebindGear(
            aircraft, leftGear, parts["Boom_L"], nodes,
            "LG_Main_Mount_L", "Gear_L", "Bogie_L",
            new[] { "Wheel_1_L", "Wheel_2_L", "Wheel_3_L", "Wheel_4_L" },
            new[] { ("GearDoor_Out_L", -Sb91Domain.MainDoorOutOpenDeg), ("GearDoor_In_L", +Sb91Domain.MainDoorInOpenDeg) },
            Sb91Domain.MainGear, isNose: false);

        RebindGear(
            aircraft, rightGear, parts["Boom_R"], nodes,
            "LG_Main_Mount_R", "Gear_R", "Bogie_R",
            new[] { "Wheel_1_R", "Wheel_2_R", "Wheel_3_R", "Wheel_4_R" },
            new[] { ("GearDoor_Out_R", +Sb91Domain.MainDoorOutOpenDeg), ("GearDoor_In_R", -Sb91Domain.MainDoorInOpenDeg) },
            Sb91Domain.MainGear, isNose: false);
    }

    private static void RebindGear(
        Aircraft aircraft,
        LandingGear lg,
        AeroPart ownerPart,
        Dictionary<string, Transform> nodes,
        string mountKey,
        string strutKey,
        string unsprungKey,
        string[] wheelKeys,
        (string doorKey, float openZDeg)[] doorSpecs,
        Cb43Domain.GearSpec spec,
        bool isNose)
    {
        if (lg == null || ownerPart == null) return;
        Transform mount = nodes.TryGetValue(mountKey, out Transform m) && m != null ? m : null;
        Transform strut = nodes.TryGetValue(strutKey, out Transform s) && s != null ? s : null;
        Transform unsprung = nodes.TryGetValue(unsprungKey, out Transform u) && u != null ? u : null;
        var wheels = new List<Transform>(wheelKeys.Length);
        for (int i = 0; i < wheelKeys.Length; i++)
            if (nodes.TryGetValue(wheelKeys[i], out Transform wt) && wt != null) wheels.Add(wt);
        if (mount == null || strut == null || unsprung == null || wheels.Count == 0) return;

        Transform root = aircraft.transform;
        lg.attachedPart = ownerPart;
        lg.transform.SetParent(mount, false);
        lg.transform.localPosition = Vector3.zero;
        lg.transform.localScale = Vector3.one;
        lg.transform.rotation = root.rotation;
        strut.SetParent(mount, true);

        foreach (Renderer r in lg.GetComponentsInChildren<Renderer>(true))
            if (r != null && r.transform.IsChildOf(lg.transform)) r.enabled = false;
        foreach (Collider old in lg.GetComponentsInChildren<Collider>(true))
            if (old != null) old.enabled = false;

        Vector3 axle = Vector3.zero;
        for (int i = 0; i < wheels.Count; i++) axle += wheels[i].position;
        axle /= wheels.Count;

        Transform pivot = new GameObject(unsprungKey + "_Axle").transform;
        pivot.SetParent(mount, false);
        pivot.SetPositionAndRotation(axle, root.rotation);
        unsprung.SetParent(pivot, true);

        pivot.gameObject.layer = lg.gearCollider != null ? lg.gearCollider.gameObject.layer : mount.gameObject.layer;
        BoxCollider debris = pivot.gameObject.AddComponent<BoxCollider>();
        debris.enabled = false;
        float diameter = 2f * spec.WheelRadius;
        float spacing = wheels.Count > 1 ? Vector3.Distance(wheels[0].position, wheels[wheels.Count - 1].position) : 0f;
        debris.size = new Vector3(isNose ? 1.15f : 1.75f, diameter, diameter + spacing);
        lg.gearCollider = debris;
        lg.unsprung = pivot.gameObject;
        lg.axle = pivot;
        lg.strutRotationTransform = pivot;
        lg.strutRotation = 0f;
        lg.wheels = wheels.ToArray();
        lg.joints = Array.Empty<LandingGear.IKJoint>();

        lg.steering = isNose;
        lg.steeringSpeed = isNose ? 60f : 0f;
        lg.steeringLock = 0f;
        lg.braked = !isNose;
        lg.wheelRadius = spec.WheelRadius;
        lg.suspensionTravel = spec.Travel;
        lg.maxCompression = spec.MaxCompression;
        lg.springRate = spec.SpringRate;
        lg.dampingRate = spec.DampingRate;
        lg.contactArea = spec.ContactArea;
        lg.extendedDrag = ownerPart.dragArea + (isNose ? 0.35f : 1.25f);

        Vector3 stop = axle + root.up * (spec.Travel - spec.WheelRadius);
        if (lg.bumpStop != null)
        {
            lg.bumpStop.transform.SetParent(mount, true);
            lg.bumpStop.transform.SetPositionAndRotation(stop, root.rotation);
        }
        if (lg.castPoint != null)
        {
            lg.castPoint.SetParent(mount, true);
            lg.castPoint.SetPositionAndRotation(stop, root.rotation);
        }
        if (lg.dust != null)
        {
            lg.dust.transform.SetParent(pivot, true);
            lg.dust.transform.position = axle - root.up * spec.WheelRadius;
            if (lg.dust.TryGetComponent(out ParticleSystemRenderer dustRenderer)) dustRenderer.enabled = true;
        }

        // Pure-forward fold (FoldDegrees < 0): invert hinge basis by 180 deg Y so LandingGear drives positive X
        // angles from 0 (extended) to +|FoldDegrees| (stowed forward) without tripping touchdown guards.
        Transform body = mount.parent;
        Transform hinge = mount;
        if (spec.FoldDegrees < 0f)
        {
            Transform basis = new GameObject(mountKey + "_Basis").transform;
            basis.SetParent(body, false);
            basis.SetPositionAndRotation(mount.position, root.rotation * Quaternion.Euler(0f, 180f, 0f));
            hinge = new GameObject(mountKey + "_Hinge").transform;
            hinge.SetParent(basis, false);
            mount.SetParent(hinge, true);
        }
        lg.gearHinge = hinge;
        lg.foldDegrees = Mathf.Abs(spec.FoldDegrees);
        lg.foldSpeed = lg.foldDegrees / 5.5f;
        lg.hingeFoldMotion = Vector3.zero;

        var moving = new List<GearPart>(1);
        if (!isNose)
            moving.Add(new GearPart { transform = unsprung, foldAngles = new Vector3(-spec.FoldDegrees, 0f, 0f) });
        lg.movingParts = moving.ToArray();

        lg.gearDoors = new List<LandingGear.GearDoor>(doorSpecs.Length);
        for (int i = 0; i < doorSpecs.Length; i++)
        {
            if (!nodes.TryGetValue(doorSpecs[i].doorKey, out Transform door) || door == null) continue;
            door.SetParent(ownerPart.transform, true);
            lg.gearDoors.Add(new LandingGear.GearDoor
            {
                transform = door,
                closedAngle = Vector3.zero,
                openAngle = new Vector3(0f, 0f, doorSpecs[i].openZDeg),
            });
        }

        if (isNose)
        {
            float wheelbase = nodes.TryGetValue("Wheel_1_L", out Transform fwd) && nodes.TryGetValue("Wheel_4_L", out Transform aft)
                ? root.InverseTransformPoint(axle).z - root.InverseTransformPoint((fwd.position + aft.position) * 0.5f).z
                : Sb91Domain.WheelbaseM;
            mount.gameObject.AddComponent<Sb91NoseSteerLimiter>().Bind(lg, wheelbase);
        }
    }

    private static void RefitSensorsAndCounters(
        Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes, Encyclopedia encyclopedia)
    {
        AeroPart rootPart = parts["Fuselage_Box"];
        AeroPart fwdPart = parts["Fuselage_Fwd"];
        AeroPart boomL = parts.TryGetValue("Boom_L", out AeroPart bl) ? bl : rootPart;
        AeroPart boomR = parts.TryGetValue("Boom_R", out AeroPart br) ? br : rootPart;

        Transform scannerTf = nodes.TryGetValue("Scanner", out Transform sc) && sc != null ? sc : fwdPart.transform;
        Transform eotsTf = nodes.TryGetValue("EOTS_Sensor", out Transform eo) && eo != null ? eo : fwdPart.transform;

        Radar radar = Cb43Template.EnsureEquipment<Radar>(aircraft, encyclopedia, "SB91");
        Cb43Template.EnsureEquipment<RadarJammer>(aircraft, encyclopedia, "SB91");
        Cb43Template.EnsureEquipment<FlareEjector>(aircraft, encyclopedia, "SB91");

        foreach (TargetDetector detector in aircraft.GetComponentsInChildren<TargetDetector>(true))
        {
            if (detector == null) continue;
            bool isRadar = detector is Radar;
            detector.SetAttachedUnit(aircraft);
            detector.part = fwdPart;
            detector.scanner = isRadar ? scannerTf : eotsTf;
            detector.rotators = Array.Empty<TargetDetector.Rotator>();
        }
        if (radar != null) aircraft.radar = radar;

        TargetCam cam = aircraft.GetComponentInChildren<TargetCam>(true);
        if (cam != null)
        {
            cam.attachedPart = fwdPart;
            cam.transform.SetParent(eotsTf, false);
            cam.transform.localPosition = Vector3.zero;
            cam.transform.rotation = aircraft.transform.rotation;
            cam.camMountForward = eotsTf;
        }
        LaserDesignator ld = aircraft.GetComponentInChildren<LaserDesignator>(true);
        if (ld != null)
        {
            ld.unitPart = fwdPart;
            ld.transform.SetParent(eotsTf, false);
            ld.transform.localPosition = Vector3.zero;
        }
        RadarLocator rl = aircraft.GetComponentInChildren<RadarLocator>(true);
        if (rl != null)
            rl.essentialParts = new UnitPart[] { rootPart, fwdPart, parts["Fuselage_Mid"] };

        foreach (Countermeasure cm in aircraft.GetComponentsInChildren<Countermeasure>(true))
        {
            if (cm == null) continue;
            cm.aircraft = aircraft;
            if (cm is FlareEjector flare)
            {
                flare.ammo = 240;
                Transform MakeMouth(AeroPart host, Vector3 localOffset, Vector3 localDir)
                {
                    var mouth = new GameObject("SB91_FlareMouth").transform;
                    mouth.SetParent(host.transform, false);
                    mouth.position = aircraft.transform.TransformPoint(localOffset);
                    mouth.rotation = Quaternion.LookRotation(aircraft.transform.TransformDirection(localDir), aircraft.transform.up);
                    return mouth;
                }
                // Decoy dispensers on the outer faces of Boom_L and Boom_R (x_gen = 59.5 -> z_unity = -22.5).
                flare.ejectionPoints = new[]
                {
                    new FlareEjector.EjectionPoint { part = boomL, transform = MakeMouth(boomL, new Vector3(-7.55f, 0.9f, -22.5f), new Vector3(-0.75f, -0.45f, -0.48f)) },
                    new FlareEjector.EjectionPoint { part = boomR, transform = MakeMouth(boomR, new Vector3(+7.55f, 0.9f, -22.5f), new Vector3(+0.75f, -0.45f, -0.48f)) },
                };
                flare.flareDoors = Array.Empty<FlareEjector.FlareDoor>();
            }
        }
    }

    private static void InstallCarriedVisuals(Encyclopedia encyclopedia, Dictionary<string, Transform> nodes)
    {
        if (encyclopedia == null || encyclopedia.aircraft == null) return;

        AircraftDefinition FindDef(string key)
        {
            for (int i = 0; i < encyclopedia.aircraft.Count; i++)
            {
                AircraftDefinition d = encyclopedia.aircraft[i];
                if (d != null && d.unitPrefab != null &&
                    (string.Equals(d.jsonKey, key, StringComparison.Ordinal) ||
                     string.Equals(d.unitPrefab.name, key, StringComparison.Ordinal)))
                    return d;
            }
            return null;
        }

        for (int f = 0; f < Sb91Domain.FighterKeys.Length; f++)
        {
            AircraftDefinition def = FindDef(Sb91Domain.FighterKeys[f]);
            if (def == null) continue;
            bool isFs20 = f == 1;
            float hook = isFs20 ? Sb91Domain.Fs20HookM : Sb91Domain.Fs12HookM;
            float topAboveHook = (isFs20 ? Sb91Domain.Fs20SinkM : Sb91Domain.Fs12SinkM) -
                                 (isFs20 ? Sb91Domain.Fs20SpineM : Sb91Domain.Fs12SpineM);
            foreach (string bay in new[] { "F", "A" })
            {
                Transform anchor = nodes.TryGetValue("HookPoint_" + bay, out Transform hp) && hp != null
                    ? hp
                    : (nodes.TryGetValue("FighterSlot_" + bay, out Transform fs) ? fs : null);
                if (anchor != null)
                    BuildParasiteVisual(def.unitPrefab, anchor, "SB91BayFighter_" + def.jsonKey + "_" + bay,
                        alignToHook: true, hookFromNoseM: hook, topAboveHookM: topAboveHook);
            }
        }

        AircraftDefinition droneDef = FindDef(Sb91Domain.DroneKey);
        if (droneDef != null)
        {
            foreach (string side in new[] { "L", "R" })
                if (nodes.TryGetValue("DroneSlot_" + side, out Transform slot) && slot != null)
                    BuildParasiteVisual(droneDef.unitPrefab, slot, "SB91SternDrone_" + side,
                        alignToHook: false, hookFromNoseM: 0f, topAboveHookM: 0f);
        }
    }

    private static void BuildParasiteVisual(
        GameObject prefab, Transform slot, string name, bool alignToHook, float hookFromNoseM, float topAboveHookM)
    {
        if (prefab == null || slot == null) return;

        var excluded = new HashSet<Renderer>();
        foreach (JetNozzle nozzle in prefab.GetComponentsInChildren<JetNozzle>(true))
        {
            if (nozzle.afterburners == null) continue;
            foreach (JetNozzle.Afterburner stage in nozzle.afterburners)
            {
                if (stage == null) continue;
                if (stage.flameRenderer != null) excluded.Add(stage.flameRenderer);
                if (stage.nozzleGlowRenderer != null) excluded.Add(stage.nozzleGlowRenderer);
            }
        }

        var topLod = new HashSet<Renderer>();
        var lowerLod = new HashSet<Renderer>();
        foreach (LODGroup lg in prefab.GetComponentsInChildren<LODGroup>(true))
        {
            LOD[] levels = lg.GetLODs();
            if (levels.Length == 0) continue;
            if (levels[0].renderers != null)
                for (int k = 0; k < levels[0].renderers.Length; k++)
                    if (levels[0].renderers[k] != null) topLod.Add(levels[0].renderers[k]);
            for (int l = 1; l < levels.Length; l++)
            {
                if (levels[l].renderers == null) continue;
                for (int k = 0; k < levels[l].renderers.Length; k++)
                    if (levels[l].renderers[k] != null) lowerLod.Add(levels[l].renderers[k]);
            }
        }

        bool Shown(Transform t)
        {
            for (; t != null; t = t == prefab.transform ? null : t.parent)
                if (!t.gameObject.activeSelf || HiddenParasiteMesh.IsMatch(t.name)) return false;
            return true;
        }

        var root = new GameObject(name).transform;
        root.SetParent(slot, false);
        root.gameObject.SetActive(false);

        bool draw = !GameManager.IsHeadless;
        Matrix4x4 toRoot = prefab.transform.worldToLocalMatrix;
        var bounds = new Bounds();
        bool any = false;

        foreach (MeshRenderer r in prefab.GetComponentsInChildren<MeshRenderer>(true))
        {
            MeshFilter mf = r.GetComponent<MeshFilter>();
            if (excluded.Contains(r) || !r.enabled || mf == null || mf.sharedMesh == null || !Shown(r.transform)) continue;
            if (lowerLod.Contains(r) && !topLod.Contains(r)) continue;
            Matrix4x4 m = toRoot * r.transform.localToWorldMatrix;
            if (draw)
            {
                var go = new GameObject(r.name) { layer = slot.gameObject.layer };
                go.transform.SetParent(root, false);
                go.transform.SetLocalPositionAndRotation(m.GetColumn(3), m.rotation);
                go.transform.localScale = m.lossyScale;
                go.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                MeshRenderer copy = go.AddComponent<MeshRenderer>();
                copy.sharedMaterials = r.sharedMaterials;
            }
            Bounds b = mf.sharedMesh.bounds;
            for (int c = 0; c < 8; c++)
            {
                Vector3 p = m.MultiplyPoint3x4(b.center + Vector3.Scale(b.extents, new Vector3((c & 1) * 2 - 1, (c & 2) - 1, (c & 4) / 2 - 1)));
                if (!any) { bounds = new Bounds(p, Vector3.zero); any = true; }
                else bounds.Encapsulate(p);
            }
        }

        if (any)
        {
            // Align fighter dorsal spine at its exact hook station (hookFromNoseM aft of nose) directly onto HookPoint_(F|A)
            // so the four talons grip the spine and the fighter rides smoothly down 9.55 m with the arm.
            root.localPosition = alignToHook
                ? new Vector3(-bounds.center.x, -(bounds.max.y - topAboveHookM), -(bounds.max.z - hookFromNoseM))
                : -new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
        }
    }

    private static void InstallFuelTanks(Dictionary<string, AeroPart> parts, FuelTank donorTank, Aircraft aircraft)
    {
        if (donorTank == null) return;
        aircraft.GetFuelTanks()?.Clear();

        var created = new List<FuelTank>(Sb91Domain.FuelTanks.Length);
        for (int i = 0; i < Sb91Domain.FuelTanks.Length; i++)
        {
            Cb43Domain.TankSpec spec = Sb91Domain.FuelTanks[i];
            if (!parts.TryGetValue(spec.HostPartName, out AeroPart host) || host == null) continue;
            FuelTank ft = host.gameObject.AddComponent<FuelTank>();
            CopyFuelTankSettings(donorTank, ft);
            ft.aircraft = aircraft;
            ft.part = host;
            ft.fuelCapacity = spec.CapacityKg;
            ft.fuelMass = spec.CapacityKg;
            created.Add(ft);
        }

        foreach (FuelTank ft in aircraft.GetComponentsInChildren<FuelTank>(true))
            if (ft != null && !created.Contains(ft)) Object.DestroyImmediate(ft);
        aircraft.RecalcFuelCapacity();
    }

    private static void CopyFuelTankSettings(FuelTank src, FuelTank dst)
    {
        dst.leakThreshold = src.leakThreshold;
        dst.leakPerHP = src.leakPerHP;
        dst.maxLeakRate = src.maxLeakRate;
        dst.ruptureGMin = src.ruptureGMin;
        dst.ruptureGMax = src.ruptureGMax;
        dst.ignitionGMin = src.ignitionGMin;
        dst.ignitionGMax = src.ignitionGMax;
        dst.ignitionBlastMin = src.ignitionBlastMin;
        dst.ignitionBlastMax = src.ignitionBlastMax;
        dst.ignitionPierceMin = src.ignitionPierceMin;
        dst.ignitionPierceMax = src.ignitionPierceMax;
        dst.fireIntensity = src.fireIntensity;
        dst.fireEffect = src.fireEffect;
        dst.fireball = src.fireball;
        dst.leakEffect = src.leakEffect;
    }

    private static void ConfigureFbwAndAutopilot(Aircraft aircraft)
    {
        ControlsFilter filter = aircraft.GetComponentInChildren<ControlsFilter>(true);
        if (filter != null && filter.flyByWire != null)
        {
            ControlsFilter.FlyByWire fbw = filter.flyByWire;
            fbw.Enabled = true;
            fbw.gLimitPositive = Sb91Domain.AircraftGLimit;
            fbw.cornerSpeed = 160f;
            fbw.maxRollSpeed = 250f;
            fbw.maxRollAngularVel = 0.58f;
            fbw.rollTightness = 0.72f;
            fbw.rollTrimRate = 0.04f;
            fbw.maxPitchAngularVel = 0.30f;
            fbw.pFactorFast = 6.5f;
            fbw.dFactorFast = 1.25f;
            fbw.yawTightness = 1.5f;
            fbw.alphaLimiter = 14f;
            fbw.alphaLimiterStrength = 0.14f;
        }
        Autopilot ap = aircraft.GetComponentInChildren<Autopilot>(true);
        if (ap != null && ap.forwardFlightController != null)
            ap.forwardFlightController.pitchFlightPID = new PIDFactors(0.14f, 0.02f, 0.06f);
    }

    private static void RefitLights(Aircraft aircraft, Dictionary<string, Transform> nodes, Sb91Systems systems)
    {
        Transform root = aircraft.transform;
        Vector3 port = nodes.TryGetValue("NavLight_Port", out Transform p) && p != null
            ? root.InverseTransformPoint(p.position) : new Vector3(-35.50f, 0.44f, -5.94f);
        Vector3 tail = nodes.TryGetValue("NavLight_Tail", out Transform t) && t != null
            ? root.InverseTransformPoint(t.position) : new Vector3(0f, 1.73f, -32.80f);
        Vector3 landing = new Vector3(0f, -1.65f, 25.55f);
        GameObject landingLight = AirframeLights.Refit(aircraft, nodes, port, tail, landing);
        if (systems != null) systems.BindLandingLight(landingLight);
    }

    private static void ApplyAeroStats(string name, AeroPart part)
    {
        switch (name)
        {
            case "Fuselage_Box": part.SetWingArea(48.0f); part.dragArea = 1.45f; part.streamlining = 1.30f; break;
            case "Fuselage_Fwd_Bay": part.SetWingArea(32.0f); part.dragArea = 1.15f; part.streamlining = 1.35f; break;
            case "Fuselage_Fwd": part.SetWingArea(18.0f); part.dragArea = 0.75f; part.streamlining = 1.50f; break;
            case "Fuselage_Mid": part.SetWingArea(30.0f); part.dragArea = 1.05f; part.streamlining = 1.25f; break;
            case "Fuselage_Aft": part.SetWingArea(14.0f); part.dragArea = 0.55f; part.streamlining = 1.20f; break;
            case "WingGlove_L":
            case "WingGlove_R": part.SetWingArea(38.0f); part.dragArea = 0.62f; break;
            case "Wing_L":
            case "Wing_R": part.SetWingArea(92.0f); part.dragArea = 0.72f; break;
            case "WingTip_L":
            case "WingTip_R": part.SetWingArea(34.0f); part.dragArea = 0.28f; break;
            case "Flap_L":
            case "Flap_R": part.SetWingArea(16.0f); part.dragArea = 0.11f; break;
            case "Flap_Out_L":
            case "Flap_Out_R": part.SetWingArea(11.0f); part.dragArea = 0.08f; break;
            case "Nacelle_L":
            case "Nacelle_R": part.SetWingArea(14.0f); part.dragArea = 0.60f; break;
            case "Boom_L":
            case "Boom_R": part.SetWingArea(10.0f); part.dragArea = 0.38f; break;
            case "VFin_L":
            case "VFin_R": part.SetWingArea(22.0f); part.dragArea = 0.32f; break;
            case "Rudder_L":
            case "Rudder_R": part.SetWingArea(6.5f); part.dragArea = 0.09f; break;
            case "Tail_Flap": part.SetWingArea(26.0f); part.dragArea = 0.14f; break;
            case "Vane_L":
            case "Vane_R": part.SetWingArea(4.0f); part.dragArea = 0.05f; break;
            default: part.SetWingArea(0f); part.dragArea = 0f; break;
        }
    }

    private static bool IsControlSurface(string name) =>
        name == "Flap_L" || name == "Flap_R" ||
        name == "Flap_Out_L" || name == "Flap_Out_R" ||
        name == "Rudder_L" || name == "Rudder_R" ||
        name == "Tail_Flap" ||
        name == "Vane_L" || name == "Vane_R";

    private static Quaternion ComputeAeroFrame(string name, Transform root)
    {
        switch (name)
        {
            case "Flap_R":
            case "Flap_Out_R":
                return FrameFromHinge(root, new Vector3(+0.9903f, -0.0190f, -0.1377f), Vector3.up);
            case "Flap_L":
            case "Flap_Out_L":
                return FrameFromHinge(root, new Vector3(+0.9903f, +0.0190f, +0.1377f), Vector3.up);
            case "VFin_R":
            case "Rudder_R":
                return FrameFromHinge(root, new Vector3(+0.6238f, +0.6460f, -0.4382f), new Vector3(-0.7071f, +0.7071f, 0f));
            case "VFin_L":
            case "Rudder_L":
                // Flip hinge right vector so Cross(r, upHint) points forward (+Z) with inboard-up normal (+X, +Y).
                return FrameFromHinge(root, new Vector3(+0.6238f, -0.6460f, +0.4382f), new Vector3(+0.7071f, +0.7071f, 0f));
            case "Vane_R":
                return FrameFromHinge(root, new Vector3(+0.9703f, -0.2419f, 0f), Vector3.up);
            case "Vane_L":
                return FrameFromHinge(root, new Vector3(+0.9703f, +0.2419f, 0f), Vector3.up);
            default:
                return root.rotation;
        }
    }

    private static Quaternion FrameFromHinge(Transform root, Vector3 localRight, Vector3 localUpHint)
    {
        Vector3 r = localRight.normalized;
        Vector3 f = Vector3.Cross(r, localUpHint).normalized;
        Vector3 u = Vector3.Cross(f, r).normalized;
        return root.rotation * Quaternion.LookRotation(f, u);
    }

    private static void ConfigureControlSurface(string name, ControlSurface surf)
    {
        surf.pitchRange = 0f;
        surf.rollRange = 0f;
        surf.yawRange = 0f;
        surf.brakeRange = 0f;
        surf.flap = false;
        surf.servoSpeed = 75f;

        switch (name)
        {
            case "Tail_Flap":
                surf.pitchRange = -22f;
                surf.servoSpeed = 65f;
                break;
            case "Vane_L":
            case "Vane_R":
                // Forward of CG: trailing edge down pitches nose up.
                surf.pitchRange = +15f;
                surf.servoSpeed = 90f;
                break;
            case "Rudder_L":
                // Reversed hinge right vector on port fin -> positive yawRange matches starboard rudder deflection.
                surf.yawRange = +Sb91Domain.RudderMaxDeg;
                surf.servoSpeed = 70f;
                break;
            case "Rudder_R":
                surf.yawRange = -Sb91Domain.RudderMaxDeg;
                surf.servoSpeed = 70f;
                break;
            case "Flap_L":
            case "Flap_R":
                surf.flap = true;
                surf.pitchRange = Sb91Domain.FlapMaxDeg * 0.85f;
                surf.servoSpeed = 12f;
                break;
            case "Flap_Out_L":
                surf.flap = true;
                surf.pitchRange = Sb91Domain.FlapMaxDeg * 0.65f;
                surf.rollRange = -20f;
                surf.servoSpeed = 75f;
                break;
            case "Flap_Out_R":
                surf.flap = true;
                surf.pitchRange = Sb91Domain.FlapMaxDeg * 0.65f;
                surf.rollRange = +20f;
                surf.servoSpeed = 75f;
                break;
        }
    }

    private static Transform CreateAlignedLiftNormal(AeroPart part, Quaternion worldRot)
    {
        var go = new GameObject(part.name + "_LiftNormal");
        go.transform.SetParent(part.transform, false);
        go.transform.SetPositionAndRotation(part.transform.position, worldRot);
        return go.transform;
    }
}

internal sealed class Sb91NoseSteerLimiter : MonoBehaviour
{
    [SerializeField] private LandingGear gear;
    [SerializeField] private float rotationArm;

    internal void Bind(LandingGear leg, float wheelbaseM)
    {
        gear = leg;
        rotationArm = Sb91Domain.RotationAssistShare * Sb91Domain.NoseGear.LoadShare * wheelbaseM;
    }

    private void FixedUpdate()
    {
        if (gear == null || !gear.enabled || !gear.steering) return;
        RotationAssist.LiftNose(gear, rotationArm, 50f, 82f);
        gear.steeringLock = gear.compressionDistance > 0f && gear.foldAmount <= 0f
            ? Sb91Domain.NoseSteerLockDeg(gear.groundSpeed)
            : 0f;
    }
}
