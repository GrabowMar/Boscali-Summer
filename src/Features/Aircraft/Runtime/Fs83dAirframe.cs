using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>Makes the SD-83 Fledgling out of the game's Hammerhead drone, the way the FS-83 is made. No hangar offers it: it only leaves the
/// back or the wing tips of an FS-83.</summary>
internal static class Fs83dTemplate
{
    internal const string Key = Fs83dDomain.JsonKey;

    private static NetworkManagerNuclearOption registeredManager;
    private static Encyclopedia catalogue;
    private static WeaponMount pair, missile;

    internal static AircraftDefinition Definition { get; private set; }

    /// <summary>The store that hangs a drone on each of two docks; null without the drone's pack.</summary>
    internal static WeaponMount Pair => pair;

    internal static void Unlist(Encyclopedia encyclopedia)
    {
        AirframePrefabBank.UnlistFromCatalogue(encyclopedia, Key, Definition);
        if (pair != null && encyclopedia != null) encyclopedia.weaponMounts?.Remove(pair);
    }

    internal static void Register(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null || !MissionProfile.AllowsModule(Fs83Domain.Subsystem) || !Fs83dVisuals.HasBundlePrefab) return;
        if (Definition == null || Definition.unitPrefab == null)
        {
            if (!AirframePrefabBank.TryResolveDonor(Fs83dDomain.DonorKey, out AircraftDefinition donor)) return;
            Build(encyclopedia, donor);
        }
        catalogue = encyclopedia;
        AirframePrefabBank.RegisterInCatalogue(encyclopedia, Definition, ref registeredManager);

        if (!encyclopedia.weaponMounts.Contains(pair)) encyclopedia.weaponMounts.Add(pair);
        if (!encyclopedia.IndexLookup.Contains(pair))
        {
            ((INetworkDefinition)pair).LookupIndex = encyclopedia.IndexLookup.Count;
            encyclopedia.IndexLookup.Add(pair);
        }
        Encyclopedia.WeaponLookup[pair.jsonKey] = pair;
    }

    internal static void Reset()
    {
        if (pair != null)
        {
            if (catalogue != null)
            {
                catalogue.weaponMounts.Remove(pair);
                AirframePrefabBank.DropNetworkIndex(catalogue, pair);
            }
            Encyclopedia.WeaponLookup.Remove(pair.jsonKey);
            Object.Destroy(pair.prefab);
            Object.Destroy(pair);
            pair = null;
        }
        AircraftDefinition def = Definition;
        AirframePrefabBank.Teardown(ref catalogue, ref def, Key, ref registeredManager);
        Definition = null;
        missile = null;
        Fs83dVisuals.Release();
    }

    /// <summary>What a drone leaves with: as many of its two missiles as it still has.</summary>
    internal static Loadout Armed(int missiles)
    {
        var mounts = new List<Loadout.Mount>(new Loadout.Mount[2]);
        for (int i = 0; i < 2 && i < missiles && missile != null; i++) mounts[i] = Loadout.Mount.FromWeaponMountSafe(missile);
        return new Loadout(mounts);
    }

    private static void Build(Encyclopedia encyclopedia, AircraftDefinition donor)
    {
        GameObject prefab = Object.Instantiate(donor.unitPrefab, AirframePrefabBank.Root, false);
        prefab.name = Key;
        prefab.GetComponent<NetworkIdentity>().PrefabHash = Fs83dDomain.PrefabHash;
        Aircraft aircraft = prefab.GetComponent<Aircraft>();
        AircraftDefinition definition = Describe(donor, prefab);
        AircraftParameters parameters = definition.aircraftParameters;
        ((Unit)aircraft).definition = definition;

        Dictionary<string, Transform> nodes = Fs83dVisuals.InstallModel(aircraft);
        Turbofan engine = aircraft.GetComponentInChildren<Turbofan>(true);
        engine.transform.SetParent(prefab.transform, true);
        Dictionary<string, AeroPart> parts = Jf45Template.BuildParts(aircraft, parameters, nodes, Fs83dDomain.Parts, Fs83dDomain.Tanks, Hinged, FitWing);
        foreach (FoldingWing stock in prefab.GetComponentsInChildren<FoldingWing>(true)) Object.DestroyImmediate(stock); // held the donor's wings, which are gone
        LandingGear[] legs = FitGear(aircraft, parts, nodes);
        JetNozzle nozzle = FitEngine(aircraft, engine, parts, nodes);
        FitEquipment(aircraft, parts, nodes);
        SeatBrain(aircraft, parts["Fuselage_F"], nodes, engine);
        TuneAutopilot(aircraft, legs[0]);
        Arm(encyclopedia, aircraft, parameters, parts["Fuselage_M"], nodes);
        // The flame is the one the fighter's own donor has.
        JetNozzle burner = AirframePrefabBank.TryResolveDonor(Fs83Domain.DonorKey, out AircraftDefinition fighter) ? fighter.unitPrefab.GetComponentInChildren<JetNozzle>(true) : null;
        JetNozzle.Afterburner stage = burner != null ? burner.afterburners[0] : null;
        prefab.AddComponent<Fs83dSystems>().Bind(aircraft, parts, nodes, legs, nozzle, engine, stage);
        Fs83dVisuals.Paint(aircraft, parameters);
        if (!GameManager.IsHeadless)
            Jf45Cockpit.Pictures(aircraft, parameters, Fs83Visuals.Picture(Fs83dDomain.MapIconAsset), Fs83Visuals.Picture(Fs83dDomain.AirframeDiagramAsset));

        AirframeSound.Give(aircraft, "hx42");
        AirframeEffects.ShowDonorParticles(aircraft);
        AirframeDamage.Standard(aircraft, Jf45Domain.EnginePart);
        AirframeHitboxes.Wire(aircraft, balance: false);
        prefab.AddComponent<AirframeInternalCollisionFilter>().Configure(aircraft);

        definition.mass = 0f;
        foreach (AeroPart part in parts.Values) definition.mass += part.mass;
        AirframeInternals.GroupLods(aircraft); // last: it replaces every LOD group
        Definition = definition;

        pair = ScriptableObject.CreateInstance<WeaponMount>();
        pair.name = pair.jsonKey = Fs83Domain.DronePairKey;
        pair.mountName = "SD-83 Fledgling";
        pair.description = "Two uncrewed wingmen with two missiles each. Joined, they push with your throttle and fire on your trigger; on your word they split off " +
            "together, and later come home to the wing tips. Their wings fold for taxi.";
        pair.prefab = Fs83dVisuals.BuildDocked(AirframePrefabBank.Root, missile, stage);
        pair.sortWeapons = false;
        pair.emptyCost = Fs83dDomain.ValueM;
        pair.emptyMass = pair.mass = Fs83Domain.DroneKg;
        if (missile != null)
        {
            pair.info = missile.info;
            pair.ammo = Fs83dDomain.Rails;
            pair.emptyMass -= pair.ammo * missile.info.massPerRound;
        }
        pair.emptyDrag = pair.drag = Fs83Domain.DroneDrag;
        pair.emptyRCS = pair.RCS = Fs83Domain.DroneRcs;
    }

    private static AircraftDefinition Describe(AircraftDefinition donor, GameObject prefab)
    {
        AircraftDefinition d = Object.Instantiate(donor);
        d.name = d.jsonKey = d.WorkshopTag = Key;
        d.unitName = Fs83dDomain.UnitName;
        d.code = Fs83dDomain.Code;
        d.bogeyName = "Small Drone";
        d.description =
            "The other half of the FS-83 Starling. It rides on the fighter's back or stands on edge against a wing tip, leaves in flight and fights " +
            "with two small missiles while its fuel lasts. It has wheels to land on, but would rather go home the way it came.";
        d.radarSize = Fs83dDomain.RadarSize;
        d.value = Fs83dDomain.ValueM;
        d.armorTier = Fs83dDomain.ArmorTier;
        d.roleIdentity = new RoleIdentity { antiSurface = 0f, antiAir = .7f };
        d.spawnOffset = new Vector3(0f, Fs83dDomain.OriginHeight + .05f, 0f);
        d.restRotation = Vector3.zero;
        d.length = Fs83dDomain.LengthM;
        d.width = Fs83dDomain.SpanM;
        d.height = Fs83dDomain.HeightM;
        d.unitPrefab = prefab;
        d.aircraftInfo.emptyWeight = Fs83dDomain.EmptyKg;
        d.aircraftInfo.maxWeight = Fs83dDomain.FullKg;
        d.aircraftInfo.maxSpeed = Fs83dDomain.MaxSpeedMs * 3.6f;
        d.aircraftInfo.stallSpeed = Fs83dDomain.StallKmh;

        AircraftParameters p = Object.Instantiate(donor.aircraftParameters);
        p.name = Key + "_Parameters";
        p.aircraftName = Fs83dDomain.UnitName;
        p.aircraftGLimit = Fs83dDomain.GLimit;
        p.maxSpeed = Fs83dDomain.MaxSpeedMs;
        p.takeoffSpeed = Fs83dDomain.TakeoffSpeed;
        p.takeoffDistance = Fs83dDomain.TakeoffDistance;
        p.approachSpeed = Fs83dDomain.ApproachSpeed;
        p.landingSpeed = p.shortLandingSpeed = Fs83dDomain.LandingSpeed;
        p.turningRadius = Fs83dDomain.TurningRadius;
        p.cornerSpeed = Fs83dDomain.AiCornerSpeed;
        p.PIDReferenceAirspeed = Fs83dDomain.CornerSpeed;
        Array.Resize(ref p.airfoils, p.airfoils.Length + 1);
        p.airfoils[p.airfoils.Length - 1] = Jf45Template.WingChart("FS83D_wing", Fs83Domain.FoilDeg, Fs83Domain.FoilLift, Fs83Domain.FoilDrag);
        d.aircraftParameters = p;
        return d;
    }

    private static Transform Pivot(string name, Transform parent, Vector3 at, Quaternion turn) => Fs76Template.Pivot(name, parent, at, turn);

    private static bool Hinged(string part) => part.StartsWith("Elevon", StringComparison.Ordinal) || part.StartsWith("Rudder", StringComparison.Ordinal);

    // As on the FS-83: the game turns the lift, and the model's swept hinge copies the angle (Fs83dSystems).
    private static void FitWing(in Jf45Domain.PartSpec spec, AeroPart part, int chart, Dictionary<string, Transform> nodes)
    {
        Fs83Template.FitLift(spec, part, chart, nodes);
        if (!Hinged(spec.Name)) return;
        float side = Math.Sign(spec.X);
        ControlSurface surface = part.GetComponent<ControlSurface>();
        bool elevon = spec.Name.StartsWith("Elevon", StringComparison.Ordinal);
        surface.pitchRange = elevon ? -Fs83dDomain.ElevonPitch : -Fs83dDomain.RudderPitch;
        surface.rollRange = elevon ? Fs83dDomain.ElevonRoll * side : 0f;
        surface.yawRange = elevon ? 0f : -Fs83dDomain.RudderYaw * side;
    }

    private static LandingGear[] FitGear(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        Transform root = aircraft.transform;
        LandingGear[] legs = Fs83Template.SortLegs(aircraft); // nose, port, starboard
        for (int i = 0; i < 3; i++)
        {
            string side = i == 1 ? "_L" : "_R", name = i == 0 ? "Nose" : "Main", tag = i == 0 ? "" : side;
            LandingGear leg = legs[i];
            leg.steering = i == 0;
            leg.braked = i != 0;
            Jf45Template.FitLeg(aircraft, leg, parts["Fuselage_M"], nodes[name + "Leg" + tag], nodes[name + "Wheel" + tag], root.rotation,
                i == 0 ? Fs83dDomain.NoseGear : Fs83dDomain.MainGear);
            leg.extendedDrag = .1f;
            if (i == 0)
            {
                Jf45Template.AddDoor(leg, nodes["NoseDoor_L"], -Fs83dDomain.NoseDoorDeg);
                Jf45Template.AddDoor(leg, nodes["NoseDoor_R"], -Fs83dDomain.NoseDoorDeg);
            }
            else Jf45Template.AddDoor(leg, nodes["MainDoor" + side], -Fs83dDomain.MainDoorDeg);
        }
        return legs;
    }

    private static JetNozzle FitEngine(Aircraft aircraft, Turbofan fan, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        AeroPart engine = parts[Jf45Domain.EnginePart];
        fan.transform.SetParent(engine.transform, false);
        fan.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        Transform aim = Pivot("JetAim", engine.transform, nodes["Nozzle"].position, aircraft.transform.rotation);
        Transform thrust = Pivot("Thrust", aim, nodes["thrust_direction"].position, aircraft.transform.rotation);

        JetNozzle nozzle = aircraft.GetComponentInChildren<JetNozzle>(true);
        nozzle.part = engine;
        nozzle.engine = fan.gameObject;
        nozzle.thrustTransform = thrust;
        nozzle.thrustProportion = 1f;
        nozzle.vectorTransforms = Array.Empty<Transform>();
        nozzle.afterburners = Array.Empty<JetNozzle.Afterburner>();
        if (nozzle.heatHaze.system != null)
        {
            nozzle.heatHaze.system.transform.SetParent(thrust, false);
            nozzle.heatHaze.system.transform.localPosition = Vector3.zero;
            if (nozzle.heatHaze.system.TryGetComponent(out ParticleSystemRenderer haze)) haze.enabled = true;
        }
        aircraft.nozzles = new[] { nozzle };

        // It burns as much for its thrust as the donor's engine does.
        float share = Fs83dDomain.ThrustN / Mathf.Max(1f, fan.staticThrust);
        fan.fuelConsumptionMin *= share;
        fan.fuelConsumptionMax *= share;
        fan.staticThrust = Fs83dDomain.ThrustN;
        fan.part = engine;
        fan.nozzles = new[] { nozzle };
        fan.vectoringTransforms = new[] { aim };
        fan.thrustVectoring = new Vector3(Fs83dDomain.JetPitch, Fs83dDomain.JetYaw, 0f);
        fan.splitThrustFactor = 0f;
        fan.rotators = Array.Empty<Turbofan.Rotator>();
        fan.criticalParts = new[] { new Turbofan.CriticalPart { part = engine, threshold = 40f, weight = 1f } };
        PowerSupply power = aircraft.GetComponent<PowerSupply>();
        if (power != null) power.powerSources = new[] { fan.gameObject };
        return nozzle;
    }

    private static void SeatBrain(Aircraft aircraft, AeroPart nose, Dictionary<string, Transform> nodes, Turbofan engine)
    {
        Pilot brain = aircraft.pilots[0]; // Pilot.Category.Mechanical: the game's drone picture comes with it
        brain.transform.SetParent(Pivot("Brain", nose.transform, nodes["droneBrain"].position, aircraft.transform.rotation), false);
        brain.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        brain.aircraft = aircraft;
        brain.unitPart = nose;
        aircraft.pilots = new[] { brain };
        aircraft.cockpit = nose;
        aircraft.cockpitViewPoint = Pivot("ViewPoint", nose.transform, nodes["CamForward"].position + aircraft.transform.forward * .1f, aircraft.transform.rotation);
        aircraft.cockpitRenderers = Array.Empty<Renderer>();
        aircraft.exteriorRenderers = Array.Empty<Renderer>();
        global::Cockpit cockpit = aircraft.GetComponentInChildren<global::Cockpit>(true);
        if (cockpit == null) return;
        cockpit.aircraft = aircraft;
        cockpit.joysticks = Array.Empty<global::Cockpit.Joystick>();
        cockpit.throttles = Array.Empty<global::Cockpit.Throttle>();
        cockpit.engineSources = new[] { engine.gameObject };
    }

    private static void FitEquipment(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        Transform root = aircraft.transform;
        AeroPart nose = parts["Fuselage_F"], body = parts["Fuselage_M"];
        Transform eye = Pivot("SightEye", nose.transform, nodes["CamForward"].position, root.rotation);
        foreach (TargetDetector detector in aircraft.GetComponentsInChildren<TargetDetector>(true))
        {
            detector.SetAttachedUnit(aircraft);
            detector.part = nose;
            detector.scanner = eye;
            detector.rotators = Array.Empty<TargetDetector.Rotator>();
        }
        TargetCam camera = aircraft.GetComponentInChildren<TargetCam>(true);
        if (camera != null)
        {
            camera.attachedPart = nose;
            camera.currentMount = camera.camMountForward = camera.camMountLanding = eye;
            camera.camMountRear = Pivot("CamRear", body.transform, root.TransformPoint(new Vector3(0f, .2f, -3.7f)), root.rotation * Quaternion.Euler(0f, 180f, 0f));
        }
        LaserDesignator laser = aircraft.GetComponentInChildren<LaserDesignator>(true);
        if (laser != null) laser.unitPart = nose;
        RadarLocator locator = aircraft.GetComponentInChildren<RadarLocator>(true);
        if (locator != null) locator.essentialParts = new UnitPart[] { body, nose };

        foreach (Countermeasure counter in aircraft.GetComponentsInChildren<Countermeasure>(true))
        {
            counter.aircraft = aircraft;
            if (!(counter is FlareEjector flares)) continue;
            flares.flareDoors = Array.Empty<FlareEjector.FlareDoor>();
            flares.ejectionPoints = Array.ConvertAll(new[] { -1f, 1f }, side => new FlareEjector.EjectionPoint
            {
                part = body,
                transform = Pivot("Flare_Out", body.transform, nodes[side < 0f ? "Flare_L" : "Flare_R"].position,
                    Quaternion.LookRotation(root.TransformDirection(new Vector3(.5f * side, -.7f, -.5f)), root.up)),
            });
        }

        // The lamps are part of the model; of the donor's only the switch stays.
        NavLights lamps = aircraft.GetComponentInChildren<NavLights>(true);
        if (lamps != null)
        {
            foreach (NavLights.NavLight old in lamps.navLights)
                foreach (GameObject shine in old.objects)
                    if (shine != null) shine.SetActive(false);
            lamps.aircraft = aircraft;
            lamps.navLights = new[]
            {
                Qv7Template.Lamp(nodes["NavLight_L"], parts["Wing_L"], new Color(1f, .08f, .04f)),
                Qv7Template.Lamp(nodes["NavLight_R"], parts["Wing_R"], new Color(.1f, .9f, .4f)),
                Qv7Template.Lamp(nodes["NavLight_Tail"], body, Color.white),
            };
        }
        if (aircraft.groundEquipment == null) return;
        foreach (GameObject prop in aircraft.groundEquipment)
            if (prop != null) prop.SetActive(false);
        aircraft.groundEquipment = Array.Empty<GameObject>();
    }

    private static void TuneAutopilot(Aircraft aircraft, LandingGear nose)
    {
        ControlsFilter.FlyByWire wire = aircraft.GetComponentInChildren<ControlsFilter>(true).flyByWire;
        wire.gLimitPositive = Fs83dDomain.GLimit;
        wire.cornerSpeed = Fs83dDomain.CornerSpeed;
        wire.takeoffSpeed = Fs83dDomain.TakeoffSpeed - 8f;
        wire.alphaLimiter = Fs83dDomain.AlphaLimit;
        wire.noseGear = nose;
    }

    private static void Arm(Encyclopedia encyclopedia, Aircraft aircraft, AircraftParameters parameters, AeroPart body, Dictionary<string, Transform> nodes)
    {
        missile = null;
        foreach (string key in Fs83dDomain.Missiles)
            if (missile == null) missile = encyclopedia.weaponMounts.Find(m => m != null && m.jsonKey == key);
        HardpointSet Rail(string side) => new HardpointSet
        {
            name = side == "_L" ? "Missile, left" : "Missile, right",
            weaponOptions = new List<WeaponMount> { null, missile },
            precludingHardpointSets = new List<byte>(),
            hardpoints = new List<Hardpoint>
            {
                new Hardpoint
                {
                    transform = Pivot("Rail_Mount" + side, body.transform, nodes["Rail" + side].position, aircraft.transform.rotation),
                    part = body, bayDoors = Array.Empty<BayDoor>(), BuiltInWeapons = Array.Empty<Weapon>(), BuiltInTurrets = Array.Empty<Turret>(),
                    pylonOptions = Array.Empty<Hardpoint.HardpointPylon>(),
                },
            },
        };
        aircraft.GetComponentInChildren<WeaponManager>(true).hardpointSets = new[] { Rail("_L"), Rail("_R") };
        parameters.DefaultPlayerLoadout = Armed(2);
        parameters.StandardLoadouts = new[] { new StandardLoadout { Name = "AIR TO AIR", loadout = Armed(2), FuelRatio = 1f } };
    }
}
