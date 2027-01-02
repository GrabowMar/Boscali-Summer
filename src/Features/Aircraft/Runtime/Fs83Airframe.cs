using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using NuclearOption.Networking;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>Makes the FS-83 Starling out of the game's Revoker, the way the JF-45 is made: own model, parts, surfaces, legs and stores, the
/// donor's engine twice, its sensors and its seat.</summary>
internal static class Fs83Template
{
    internal const string Key = Fs83Domain.JsonKey;

    private static NetworkManagerNuclearOption registeredManager;
    private static Encyclopedia catalogue;

    internal static AircraftDefinition Definition { get; private set; }

    internal static void Unlist(Encyclopedia encyclopedia) =>
        AirframePrefabBank.UnlistFromCatalogue(encyclopedia, Key, Definition);

    internal static void Register(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null || !MissionProfile.AllowsModule(Fs83Domain.Subsystem) || !Fs83Visuals.HasBundlePrefab) return;
        if (Definition == null || Definition.unitPrefab == null)
        {
            if (!AirframePrefabBank.TryResolveDonor(Fs83Domain.DonorKey, out AircraftDefinition donor)) return;
            Build(encyclopedia, donor);
        }
        if (Definition == null) return;
        catalogue = encyclopedia;

        AirframePrefabBank.RegisterInCatalogue(encyclopedia, Definition, ref registeredManager);
        Debug.Log("[FS83] Registered " + Definition.unitName + " (" + Key + ") from donor " + Fs83Domain.DonorKey + ".");
    }

    internal static void Reset()
    {
        AircraftDefinition def = Definition;
        AirframePrefabBank.Teardown(ref catalogue, ref def, Key, ref registeredManager);
        Definition = null;
        Fs83Visuals.Release();
    }

    private static void Build(Encyclopedia encyclopedia, AircraftDefinition donor)
    {
        GameObject prefab = Object.Instantiate(donor.unitPrefab, AirframePrefabBank.Root, false);
        prefab.name = Key;
        prefab.GetComponent<NetworkIdentity>().PrefabHash = Fs83Domain.PrefabHash;
        Aircraft aircraft = prefab.GetComponent<Aircraft>();
        AircraftDefinition definition = Describe(donor, prefab);
        AircraftParameters parameters = definition.aircraftParameters;
        ((Unit)aircraft).definition = definition;

        Dictionary<string, Transform> nodes = Fs83Visuals.InstallModel(aircraft);
        Fs83Systems systems = prefab.AddComponent<Fs83Systems>();
        Dictionary<string, AeroPart> parts = Jf45Template.BuildParts(aircraft, parameters, nodes, Fs83Domain.Parts, Fs83Domain.Tanks, Fs83Domain.Hinged, FitWing);
        LandingGear nose = FitGear(aircraft, parts, nodes, systems);
        Turbojet[] jets = FitEngines(aircraft, parts, nodes, systems);
        FitSensors(aircraft, parts, nodes);
        TuneAutopilot(aircraft, nose);
        Fs83Weapons.Fit(encyclopedia, aircraft, parameters, parts, nodes, systems);
        prefab.AddComponent<Fs83Drones>().Bind(aircraft);
        systems.Bind(aircraft, parts, nodes);
        Fs83Cockpit.Fit(aircraft, parameters, parts["Fuselage_F"], nodes, jets);
        Fs83Visuals.Paint(aircraft, parameters);
        FitLamps(aircraft, nodes);

        AirframeSound.Give(aircraft, "hx42");
        AirframeEffects.ShowDonorParticles(aircraft);
        AirframeEffects.RehomeVapour(aircraft, "wingtipvortex_L", "Wing_L", new Vector3(.02f, .5f, .7f));
        AirframeEffects.RehomeVapour(aircraft, "wingtipvortex_R", "Wing_R", new Vector3(.98f, .5f, .7f));
        AirframeEffects.RehomeVapour(aircraft, "wingVapor_L", "Wing_L", new Vector3(.7f, .9f, .7f));
        AirframeEffects.RehomeVapour(aircraft, "wingVapor_R", "Wing_R", new Vector3(.3f, .9f, .7f));
        AirframeDamage.Standard(aircraft, Jf45Domain.EnginePart + "_L", Jf45Domain.EnginePart + "_R");
        AirframeHitboxes.Wire(aircraft, balance: false);
        prefab.AddComponent<AirframeInternalCollisionFilter>().Configure(aircraft);

        definition.mass = 0f;
        foreach (AeroPart part in parts.Values) definition.mass += part.mass;
        AirframeInternals.GroupLods(aircraft); // last: it replaces every LOD group
        Definition = definition;
    }

    private static AircraftDefinition Describe(AircraftDefinition donor, GameObject prefab)
    {
        AircraftDefinition d = Object.Instantiate(donor);
        d.name = d.jsonKey = d.WorkshopTag = Key;
        d.unitName = Fs83Domain.UnitName;
        d.code = Fs83Domain.Code;
        d.bogeyName = "Unknown Contact";
        d.description =
            "The Valen Federation's answer to having fewer pilots than aircraft. The Starling is a light, very agile fighter with a joined wing " +
            "and gilded canopy: four missiles and a gun, hidden in smooth skin. Its fuel is short and its bay is small, because it was never " +
            "meant to fight alone: two or four SD-83 drones ride on its back and wing tips, let go in flight, and can come home to the tips.";
        d.radarSize = Fs83Domain.RadarClean;
        d.value = Fs83Domain.ValueM;
        d.armorTier = Fs83Domain.ArmorTier;
        d.roleIdentity = new RoleIdentity { antiSurface = .3f, antiAir = 1f };
        d.spawnOffset = new Vector3(0f, Fs83Domain.OriginHeight + .05f, Fs83Domain.SpawnForward);
        d.restRotation = Vector3.zero;
        d.length = Fs83Domain.LengthM;
        d.width = Fs83Domain.SpanM;
        d.height = Fs83Domain.HeightM;
        d.unitPrefab = prefab;
        d.aircraftInfo.emptyWeight = Fs83Domain.EmptyKg;
        d.aircraftInfo.maxWeight = Fs83Domain.MaxKg;
        d.aircraftInfo.maxSpeed = Fs83Domain.MaxSpeedMs * 3.6f;
        d.aircraftInfo.stallSpeed = Fs83Domain.StallKmh;
        d.aircraftInfo.maneuverability = Fs83Domain.Maneuverability;

        AircraftParameters p = Object.Instantiate(donor.aircraftParameters);
        p.name = Key + "_Parameters";
        p.aircraftName = Fs83Domain.UnitName;
        p.aircraftGLimit = Fs83Domain.GLimit;
        p.maxSpeed = Fs83Domain.MaxSpeedMs;
        p.takeoffSpeed = Fs83Domain.TakeoffSpeed;
        p.takeoffDistance = Fs83Domain.TakeoffDistance;
        p.approachSpeed = Fs83Domain.ApproachSpeed;
        p.landingSpeed = p.shortLandingSpeed = Fs83Domain.LandingSpeed;
        p.turningRadius = Fs83Domain.TurningRadius;
        p.cornerSpeed = Fs83Domain.AiCornerSpeed;
        p.PIDReferenceAirspeed = Fs83Domain.CornerSpeed;
        Array.Resize(ref p.airfoils, p.airfoils.Length + 1);
        p.airfoils[p.airfoils.Length - 1] = Jf45Template.WingChart("FS83_wing", Fs83Domain.FoilDeg, Fs83Domain.FoilLift, Fs83Domain.FoilDrag);
        d.aircraftParameters = p;
        return d;
    }

    private static Transform Pivot(string name, Transform parent, Vector3 at, Quaternion turn) => Fs76Template.Pivot(name, parent, at, turn);

    // The game turns the lift of a surface about its own right, which must lie across the wind: the swept hinge of the model is a second
    // frame that copies the angle (Fs83Systems).
    internal static void FitLift(in Jf45Domain.PartSpec spec, AeroPart part, int chart, Dictionary<string, Transform> nodes)
    {
        Jf45Template.SetChart(spec, part, chart);
        Transform balance = part.centerOfMass, root = part.parentUnit.transform;
        bool fin = spec.Name.StartsWith("VTail", StringComparison.Ordinal);
        if (!fin && !Fs83Domain.Hinged(spec.Name))
        {
            part.liftNormal = Pivot(spec.Name + "_Lift", balance, balance.position, root.rotation);
            return;
        }
        float side = Math.Sign(spec.X);
        Transform rudder = nodes[side > 0f ? "Rudder_R" : "Rudder_L"];
        Vector3 across = fin || spec.Name.StartsWith("Rudder", StringComparison.Ordinal)
            ? Vector3.ProjectOnPlane(rudder.right, root.forward).normalized
            : root.right;
        Transform lift = Pivot(spec.Name + "_Lift", balance, balance.position, Jf45Template.Frame(across, root.up));
        part.liftNormal = lift;
        if (fin) return;

        Transform art = nodes[spec.Name];
        art.SetParent(Pivot(spec.Name + "_Hinge", part.transform, art.position, Jf45Template.Frame(art.right, root.up)), true);
        ControlSurface surface = part.gameObject.AddComponent<ControlSurface>();
        surface.attachedSurface = part;
        surface.visibleMesh = lift.gameObject;
        surface.servoSpeed = 140f;
    }

    private static void FitWing(in Jf45Domain.PartSpec spec, AeroPart part, int chart, Dictionary<string, Transform> nodes)
    {
        FitLift(spec, part, chart, nodes);
        if (!Fs83Domain.Hinged(spec.Name)) return;
        float side = Math.Sign(spec.X);
        ControlSurface surface = part.GetComponent<ControlSurface>();
        if (spec.Name.StartsWith("Elevon", StringComparison.Ordinal))
        {
            bool inner = spec.Name.StartsWith("ElevonIn", StringComparison.Ordinal);
            surface.pitchRange = inner ? -Fs83Domain.InnerPitch : -Fs83Domain.OuterPitch;
            surface.rollRange = (inner ? Fs83Domain.InnerRoll : Fs83Domain.OuterRoll) * side;
            surface.yawRange = 0f;
        }
        else
        {
            surface.pitchRange = -Fs83Domain.RudderPitch;
            surface.yawRange = -Fs83Domain.RudderYaw * side;
            surface.rollRange = 0f;
        }
    }

    // ---- gear ----

    /// <summary>The donor's legs: nose, port, starboard.</summary>
    internal static LandingGear[] SortLegs(Aircraft aircraft)
    {
        var sorted = new LandingGear[3];
        foreach (LandingGear leg in aircraft.GetComponentsInChildren<LandingGear>(true))
        {
            if (leg.steering || leg.name.IndexOf("_F", StringComparison.OrdinalIgnoreCase) >= 0) sorted[0] = leg;
            else sorted[leg.name.IndexOf("_L", StringComparison.OrdinalIgnoreCase) >= 0 ? 1 : 2] = leg;
        }
        if (Array.IndexOf(sorted, null) >= 0) throw new InvalidOperationException(aircraft.name + ": its donor has no nose and two main legs.");
        return sorted;
    }

    private static LandingGear FitGear(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes, Fs83Systems systems)
    {
        Transform root = aircraft.transform;
        LandingGear[] sorted = SortLegs(aircraft);
        LandingGear nose = sorted[0];
        var main = new[] { sorted[1], sorted[2] };
        nose.steering = true;
        nose.braked = false;
        Jf45Template.FitLeg(aircraft, nose, parts["Fuselage_F"], nodes["NoseLeg"], nodes["NoseWheel"], root.rotation, Fs83Domain.NoseGear);
        nose.extendedDrag = .3f;
        Jf45Template.AddDoor(nose, nodes["NoseDoor_L"], -Fs83Domain.NoseDoorDeg);
        Jf45Template.AddDoor(nose, nodes["NoseDoor_R"], -Fs83Domain.NoseDoorDeg);
        for (int i = 0; i < 2; i++)
        {
            string side = i == 0 ? "_L" : "_R";
            LandingGear leg = main[i];
            leg.steering = false;
            leg.braked = true;
            Jf45Template.FitLeg(aircraft, leg, parts["Fuselage_M"], nodes["MainLeg" + side], nodes["MainWheel" + side], root.rotation, Fs83Domain.MainGear);
            leg.extendedDrag = .5f;
            Jf45Template.AddDoor(leg, nodes["MainDoorIn" + side], -Fs83Domain.MainDoorDeg);
            Jf45Template.AddDoor(leg, nodes["MainDoorOut" + side], -Fs83Domain.MainDoorDeg);
        }
        systems.BindGear(nose, main[0], main[1], nodes);
        return nose;
    }

    // ---- engines ----

    private static Turbojet[] FitEngines(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes, Fs83Systems systems)
    {
        Turbojet[] jets = Jf45Template.SplitEngine(aircraft, parts[Jf45Domain.EnginePart + "_L"].transform, parts[Jf45Domain.EnginePart + "_R"].transform);
        var nozzles = new JetNozzle[2];
        var aims = new Transform[2];
        for (int i = 0; i < 2; i++)
        {
            string side = i == 0 ? "_L" : "_R";
            Turbojet jet = jets[i];
            AeroPart engine = parts[Jf45Domain.EnginePart + side];
            jet.name = "Turbojet" + side;
            jet.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            JetNozzle nozzle = nozzles[i] = jet.GetComponentInChildren<JetNozzle>(true);
            // The jet leaves from the nozzle's own joint, so that flame, thrust and petals turn together.
            Vector3 joint = nodes["Nozzle" + side].position, exit = nodes["thrust_direction" + side].position;
            Transform rest = Pivot("Jet" + side, engine.transform, joint, aircraft.transform.rotation);
            Transform aim = aims[i] = Pivot("JetAim" + side, rest, joint, rest.rotation);
            Transform thrust = Pivot("Thrust" + side, aim, exit, rest.rotation);
            nozzle.transform.SetParent(thrust, false);
            nozzle.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            nozzle.part = engine;
            nozzle.turbojet = jet;
            nozzle.engine = jet.gameObject;
            nozzle.thrustTransform = thrust;
            nozzle.thrustProportion = 1f;
            nozzle.vectorTransforms = Array.Empty<Transform>();
            if (nozzle.heatHaze.system != null && nozzle.heatHaze.system.TryGetComponent(out ParticleSystemRenderer haze)) haze.enabled = true;
            Jf45Template.FitReheat(nozzle, thrust, Fs83Domain.WetThrustN - Fs83Domain.DryThrustN, new Vector2(Fs83Domain.NozzleM, Fs83Domain.NozzleM));

            // It burns as much for its thrust as the donor's engine does.
            float share = Fs83Domain.DryThrustN / Mathf.Max(1f, jet.maxThrust);
            jet.fuelConsumptionMin *= share;
            jet.fuelConsumptionMax *= share;
            jet.maxThrust = Fs83Domain.DryThrustN;
            jet.splitThrustFactor = 0f;
            jet.thrustVectoring = new Vector3(Fs83Domain.JetPitch, Fs83Domain.JetYaw, 0f);
            jet.nozzles = new[] { nozzle };
            jet.vectoringTransforms = new[] { aim };
            jet.criticalParts = new UnitPart[] { engine, parts["Fuselage_A"] };
            jet.controlInputs = aircraft.GetInputs();
        }
        aircraft.nozzles = nozzles;
        PowerSupply power = aircraft.GetComponent<PowerSupply>();
        if (power != null) power.powerSources = Array.ConvertAll(jets, j => j.gameObject);
        Downwash wash = aircraft.GetComponentInChildren<Downwash>(true);
        if (wash != null)
            wash.downwashSources = Array.ConvertAll(nozzles, n => new Downwash.DownwashSource
            {
                thrustSourceObject = n.engine, castTransform = n.thrustTransform, maxThrust = Fs83Domain.WetThrustN,
            });
        systems.BindEngines(jets, nozzles, aims, nodes);
        return jets;
    }

    // ---- equipment ----

    private static void FitSensors(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        Transform root = aircraft.transform;
        AeroPart front = parts["Fuselage_F"], tail = parts["Fuselage_A"], body = parts["Fuselage_M"];
        Transform At(string name, Transform parent, Vector3 at, float pitch = 0f, float turn = 0f) =>
            Pivot(name, parent, root.TransformPoint(at), root.rotation * Quaternion.Euler(pitch, turn, 0f));

        Transform scanner = At("Scanner", front.transform, new Vector3(0f, 0f, 7.4f));
        Transform eye = Pivot("SightEye", front.transform, nodes["CamForward"].position, root.rotation);
        foreach (TargetDetector detector in aircraft.GetComponentsInChildren<TargetDetector>(true))
        {
            detector.SetAttachedUnit(aircraft);
            detector.part = front;
            detector.scanner = detector is Radar ? scanner : eye;
            detector.rotators = Array.Empty<TargetDetector.Rotator>();
        }
        Radar radar = aircraft.GetComponentInChildren<Radar>(true);
        if (radar != null) aircraft.radar = radar;

        TargetCam camera = aircraft.GetComponentInChildren<TargetCam>(true);
        camera.attachedPart = front;
        camera.transform.SetParent(eye, false);
        camera.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        camera.currentMount = camera.camMountForward = eye;
        camera.camMountLanding = At("CamLanding", front.transform, new Vector3(0f, -.75f, 4.9f), 10f);
        camera.camMountRear = At("CamRear", tail.transform, new Vector3(0f, .15f, -7.95f), 0f, 180f);

        LaserDesignator laser = aircraft.GetComponentInChildren<LaserDesignator>(true);
        if (laser != null)
        {
            laser.unitPart = front;
            laser.transform.SetParent(eye, false);
            laser.transform.localPosition = Vector3.zero;
        }
        RadarLocator locator = aircraft.GetComponentInChildren<RadarLocator>(true);
        if (locator != null) locator.essentialParts = new UnitPart[] { body, front };

        FlareEjector.EjectionPoint Point(string node, Vector3 way) => new FlareEjector.EjectionPoint
        {
            part = tail,
            transform = Pivot(node + "_Out", tail.transform, nodes[node].position, Quaternion.LookRotation(root.TransformDirection(way), root.up)),
        };
        foreach (Countermeasure counter in aircraft.GetComponentsInChildren<Countermeasure>(true))
        {
            counter.aircraft = aircraft;
            if (!(counter is FlareEjector flares)) continue;
            flares.flareDoors = Array.Empty<FlareEjector.FlareDoor>();
            flares.ejectionPoints = new[]
            {
                Point("Flare_L", new Vector3(-.5f, -.7f, -.5f)), Point("Flare_R", new Vector3(.5f, -.7f, -.5f)),
                Point("Chaff_L", new Vector3(-.5f, .8f, -.3f)), Point("Chaff_R", new Vector3(.5f, .8f, -.3f)),
            };
        }

        foreach (GameObject prop in aircraft.groundEquipment)
            if (prop != null) prop.SetActive(false);
        aircraft.groundEquipment = Array.Empty<GameObject>();
    }

    private static void FitLamps(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        nodes["NavLight_Port"] = nodes["NavLight_L"];
        nodes["NavLight_Stbd"] = nodes["NavLight_R"];
        Transform root = aircraft.transform;
        Vector3 On(string node) => root.InverseTransformPoint(nodes[node].position);
        AirframeLights.Refit(aircraft, nodes, On("NavLight_L") + new Vector3(0f, 0f, .04f), On("NavLight_Tail"), On("LandingLight") + new Vector3(0f, 0f, .06f));
    }

    private static void TuneAutopilot(Aircraft aircraft, LandingGear nose)
    {
        ControlsFilter.FlyByWire wire = aircraft.GetComponentInChildren<ControlsFilter>(true).flyByWire;
        wire.Enabled = true;
        wire.gLimitPositive = Fs83Domain.GLimit;
        wire.cornerSpeed = Fs83Domain.CornerSpeed;
        wire.takeoffSpeed = Fs83Domain.TakeoffSpeed - 10f;
        wire.alphaLimiter = Fs83Domain.AlphaLimit;
        wire.noseGear = nose;
    }
}
