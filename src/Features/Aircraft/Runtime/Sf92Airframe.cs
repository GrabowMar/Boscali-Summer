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

/// <summary>Makes the SF-92 Dagger out of the game's Revoker, with the JF-45's fitting code and a flight law of its own.</summary>
internal static class Sf92Template
{
    internal static readonly SpaceshipArt Art = new(Sf92Domain.JsonKey, "SF92_Skin", Sf92Domain.BundleName, Sf92Domain.InternalsBundleName);

    private static NetworkManagerNuclearOption registeredManager;
    private static Encyclopedia catalogue;

    internal static AircraftDefinition Definition { get; private set; }

    internal static void Unlist(Encyclopedia encyclopedia) => AirframePrefabBank.UnlistFromCatalogue(encyclopedia, Sf92Domain.JsonKey, Definition);

    internal static void Register(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null || !MissionProfile.AllowsModule(Sf92Domain.Subsystem) || !Art.HasPrefab) return;
        if (Definition == null || Definition.unitPrefab == null)
        {
            if (!AirframePrefabBank.TryResolveDonor(Sf92Domain.DonorKey, out AircraftDefinition donor)) return;
            Build(encyclopedia, donor);
        }
        if (Definition == null) return;
        catalogue = encyclopedia;
        AirframePrefabBank.RegisterInCatalogue(encyclopedia, Definition, ref registeredManager);
        Debug.Log("[SF92] Registered " + Definition.unitName + " from donor " + Sf92Domain.DonorKey + ".");
    }

    internal static void Reset()
    {
        AircraftDefinition def = Definition;
        AirframePrefabBank.Teardown(ref catalogue, ref def, Sf92Domain.JsonKey, ref registeredManager);
        Definition = null;
        Art.Release();
    }

    private static void Build(Encyclopedia encyclopedia, AircraftDefinition donor)
    {
        GameObject prefab = Object.Instantiate(donor.unitPrefab, AirframePrefabBank.Root, false);
        prefab.name = Sf92Domain.JsonKey;
        prefab.GetComponent<NetworkIdentity>().PrefabHash = Sf92Domain.PrefabHash;
        Aircraft aircraft = prefab.GetComponent<Aircraft>();
        AircraftDefinition definition = Describe(donor, prefab);
        AircraftParameters parameters = definition.aircraftParameters;
        ((Unit)aircraft).definition = definition;

        Dictionary<string, Transform> nodes = Art.Install(aircraft);
        SpaceFlight flight = prefab.AddComponent<SpaceFlight>();
        Sf92Systems systems = prefab.AddComponent<Sf92Systems>();
        Dictionary<string, AeroPart> parts = Jf45Template.BuildParts(aircraft, parameters, nodes, Sf92Domain.Parts, Sf92Domain.Tanks);
        LandingGear[] legs = FitGear(aircraft, parts, nodes);
        Turbojet[] jets = FitEngines(aircraft, parts, nodes, Sf92Domain.BalanceY);
        FitSensors(aircraft, parts, new Vector3(0f, -.55f, 11.75f), new Vector3(0f, -1.45f, 6.2f), new Vector3(0f, .95f, -5.8f), new Vector3(2.25f, .17f, -4.60f));
        BayDoor[] bay = Sf92Weapons.Fit(encyclopedia, aircraft, parameters, parts, nodes);
        flight.Bind(aircraft, parts.Values, parts["Fuselage_M"], jets, new[] { legs[1], legs[2] }, Sf92Domain.Hull, Sf92Domain.BurnKgS, Sf92Domain.ExhaustMs);
        systems.Bind(aircraft, flight, legs[0], bay, nodes);
        SpaceshipCockpit.Fit(aircraft, parameters, parts["Fuselage_F"], nodes, jets, SpaceshipCockpit.Dagger);
        Art.Paint(aircraft, parameters);
        FitLamps(aircraft, parts, nodes);
        FitFlames(aircraft, flight, parts, nodes);

        AirframeSound.Give(aircraft, "hx42");
        AirframeEffects.DropVapour(aircraft);
        AirframeEffects.ShowDonorParticles(aircraft);
        AirframeDamage.Standard(aircraft, Sf92Domain.EnginePart + "_L", Sf92Domain.EnginePart + "_R");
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
        d.name = d.jsonKey = d.WorkshopTag = Sf92Domain.JsonKey;
        d.unitName = Sf92Domain.UnitName;
        d.code = Sf92Domain.Code;
        d.bogeyName = "Unknown Contact";
        d.description =
            "A single-seat fighter for places without air. Methane engines, twenty-four steering jets and a heat shield under its belly: it can " +
            "come home through an atmosphere, but it fights where wings do nothing. Bays in both shoulders hold six interceptors or two torpedoes, " +
            "and a gun sits in the port shoulder. The radiators on its back open to cruise and shut to fight. Flight assist holds the speed the " +
            "throttle asks for; the auto hover key switches it off, and then nothing stops the ship but its own engines.";
        d.radarSize = Sf92Domain.RadarSize;
        d.value = Sf92Domain.ValueM;
        d.armorTier = Sf92Domain.ArmorTier;
        d.roleIdentity = new RoleIdentity { antiSurface = .6f, antiAir = .9f };
        d.spawnOffset = new Vector3(0f, Sf92Domain.OriginHeight + .05f, 0f);
        d.restRotation = Vector3.zero;
        d.length = Sf92Domain.LengthM;
        d.width = Sf92Domain.SpanM;
        d.height = Sf92Domain.HeightM;
        d.unitPrefab = prefab;
        d.aircraftInfo.emptyWeight = Sf92Domain.EmptyKg;
        d.aircraftInfo.maxWeight = Sf92Domain.MaxKg;
        d.aircraftInfo.maxSpeed = Sf92Domain.Hull.TopMs * 3.6f;
        d.aircraftInfo.stallSpeed = 0f;
        d.aircraftInfo.maneuverability = 9f;

        AircraftParameters p = Object.Instantiate(donor.aircraftParameters);
        p.name = Sf92Domain.JsonKey + "_Parameters";
        p.aircraftName = Sf92Domain.UnitName;
        p.maxSpeed = Sf92Domain.Hull.TopMs;
        p.takeoffSpeed = Sf92Domain.Hull.LiftMs + 6f;
        p.takeoffDistance = 250f;
        p.approachSpeed = 60f;
        p.landingSpeed = p.shortLandingSpeed = 45f;
        p.turningRadius = 900f;
        p.cornerSpeed = 160f;
        d.aircraftParameters = p;
        return d;
    }

    internal static Transform At(string name, Transform root, Transform parent, Vector3 at, Quaternion turn) =>
        Fs76Template.Pivot(name, parent, root.TransformPoint(at), root.rotation * turn);

    // Nose leg, left, right. All three fold forwards.
    private static LandingGear[] FitGear(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        Transform root = aircraft.transform;
        var legs = new LandingGear[3];
        foreach (LandingGear leg in aircraft.GetComponentsInChildren<LandingGear>(true))
            legs[leg.steering || leg.name.IndexOf("_F", StringComparison.OrdinalIgnoreCase) >= 0 ? 0
                : leg.name.IndexOf("_L", StringComparison.OrdinalIgnoreCase) >= 0 ? 1 : 2] = leg;
        for (int i = 0; i < 3; i++)
        {
            LandingGear leg = legs[i];
            if (leg == null) throw new InvalidOperationException("The Revoker has no nose and two main legs.");
            string side = i == 0 ? "" : i == 1 ? "_L" : "_R", which = i == 0 ? "Nose" : "Main";
            Transform wheel = nodes[which + "Wheel" + side];
            leg.steering = i == 0;
            leg.braked = i != 0;
            Jf45Template.FitLeg(aircraft, leg, parts[i == 0 ? "Fuselage_F" : "Fuselage_A"], nodes[which + "Leg" + side], wheel,
                Jf45Template.Frame(-root.right, root.up), i == 0 ? Sf92Domain.NoseGear : Sf92Domain.MainGear);
            wheel.SetParent(leg.axle, true); // it rides on the axle the game moves and steers
            leg.extendedDrag = 0f;
            foreach (string door in i == 0 ? new[] { "NoseDoor_L", "NoseDoor_R" } : new[] { "MainDoor" + side })
                Jf45Template.AddDoor(leg, nodes[door], -Sf92Domain.DoorDeg);
        }
        return legs;
    }

    /// <summary>The game's two jets, one per part of the engine block, pushing at the height of the balance point.</summary>
    internal static Turbojet[] FitEngines(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes, float balanceY)
    {
        Transform root = aircraft.transform;
        Turbojet[] jets = Jf45Template.SplitEngine(aircraft, parts[Sf92Domain.EnginePart + "_L"].transform, parts[Sf92Domain.EnginePart + "_R"].transform);
        var nozzles = new JetNozzle[2];
        for (int i = 0; i < 2; i++)
        {
            string side = i == 0 ? "_L" : "_R";
            Turbojet jet = jets[i];
            AeroPart engine = parts[Sf92Domain.EnginePart + side];
            jet.name = "Turbojet" + side;
            jet.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            JetNozzle nozzle = nozzles[i] = jet.GetComponentInChildren<JetNozzle>(true);
            // It pushes through the balance point: the bells are trimmed to it as the tanks empty.
            Vector3 bell = root.InverseTransformPoint(nodes["Nozzle" + side].position);
            Transform thrust = At("Jet" + side, root, engine.transform, new Vector3(bell.x, balanceY, bell.z), Quaternion.identity);
            nozzle.transform.SetParent(thrust, false);
            nozzle.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            nozzle.part = engine;
            nozzle.turbojet = jet;
            nozzle.engine = jet.gameObject;
            nozzle.thrustTransform = thrust;
            nozzle.thrustProportion = 1f;
            nozzle.vectorTransforms = Array.Empty<Transform>();
            nozzle.afterburners = Array.Empty<JetNozzle.Afterburner>();
            jet.nozzles = new[] { nozzle };
            jet.vectoringTransforms = Array.Empty<Transform>();
            jet.criticalParts = new UnitPart[] { engine, parts["Fuselage_A"] };
            jet.controlInputs = aircraft.GetInputs();
        }
        aircraft.nozzles = nozzles;
        PowerSupply power = aircraft.GetComponent<PowerSupply>();
        if (power != null) power.powerSources = Array.ConvertAll(jets, j => j.gameObject);
        return jets;
    }

    // Where the sight looks out, the two other cameras of the target page, and the decoy launchers (the starboard one).
    internal static void FitSensors(Aircraft aircraft, Dictionary<string, AeroPart> parts, Vector3 sight, Vector3 below, Vector3 behind, Vector3 decoys)
    {
        Transform root = aircraft.transform;
        AeroPart front = parts["Fuselage_F"], tail = parts["Fuselage_A"], body = parts["Fuselage_M"];
        Transform eye = At("SightEye", root, front.transform, sight, Quaternion.identity);
        foreach (TargetDetector detector in aircraft.GetComponentsInChildren<TargetDetector>(true))
        {
            detector.SetAttachedUnit(aircraft);
            detector.part = front;
            detector.scanner = eye;
            detector.rotators = Array.Empty<TargetDetector.Rotator>();
        }
        Radar radar = aircraft.GetComponentInChildren<Radar>(true);
        if (radar != null) aircraft.radar = radar;

        TargetCam camera = aircraft.GetComponentInChildren<TargetCam>(true);
        camera.attachedPart = front;
        camera.transform.SetParent(eye, false);
        camera.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        camera.currentMount = camera.camMountForward = eye;
        camera.camMountLanding = At("CamLanding", root, front.transform, below, Quaternion.Euler(12f, 0f, 0f));
        camera.camMountRear = At("CamRear", root, tail.transform, behind, Quaternion.Euler(0f, 180f, 0f));

        LaserDesignator laser = aircraft.GetComponentInChildren<LaserDesignator>(true);
        if (laser != null)
        {
            laser.unitPart = front;
            laser.transform.SetParent(eye, false);
            laser.transform.localPosition = Vector3.zero;
        }
        RadarLocator locator = aircraft.GetComponentInChildren<RadarLocator>(true);
        if (locator != null) locator.essentialParts = new UnitPart[] { body, front };

        foreach (Countermeasure counter in aircraft.GetComponentsInChildren<Countermeasure>(true))
        {
            counter.aircraft = aircraft;
            if (!(counter is FlareEjector flares)) continue;
            flares.flareDoors = Array.Empty<FlareEjector.FlareDoor>();
            flares.ejectionPoints = Array.ConvertAll(new[] { -1f, 1f }, side => new FlareEjector.EjectionPoint
            {
                part = tail,
                transform = At("Decoys_" + (side < 0f ? "L" : "R"), root, tail.transform, new Vector3(side * decoys.x, decoys.y, decoys.z),
                    Quaternion.LookRotation(new Vector3(side, .15f, -.2f))),
            });
        }
        foreach (GameObject prop in aircraft.groundEquipment)
            if (prop != null) prop.SetActive(false);
        aircraft.groundEquipment = Array.Empty<GameObject>();
    }

    private static void FitLamps(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        Transform root = aircraft.transform;
        var tail = new Vector3(0f, .78f, -5.55f); // above the body flap, between the engine blocks
        nodes["NavLight_Port"] = nodes["NavLight_L"];
        nodes["NavLight_Stbd"] = nodes["NavLight_R"];
        nodes["NavLight_Tail"] = At("NavLight_Tail", root, parts["Fuselage_A"].transform, tail, Quaternion.identity);
        AirframeLights.Refit(aircraft, nodes, root.InverseTransformPoint(nodes["NavLight_L"].position), tail,
            root.InverseTransformPoint(nodes["LandingLight"].position) + new Vector3(0f, 0f, .06f));
    }

    private static void FitFlames(Aircraft aircraft, SpaceFlight flight, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        Transform root = aircraft.transform;
        Transform[] bells = Array.ConvertAll(new[] { "_L", "_R" }, side => At("Flame" + side, root, nodes["Nozzle" + side],
            root.InverseTransformPoint(nodes["Nozzle" + side].position) + new Vector3(0f, 0f, -Sf92Domain.BellLength), Quaternion.identity));
        var mouths = new List<Transform>();
        foreach ((float x, float y, float z, float dx, float dy, float dz) in Sf92Domain.Jets)
            foreach (float side in new[] { 1f, -1f })
                mouths.Add(At("SteeringJet_" + mouths.Count, root, parts[z > 0f ? "Fuselage_F" : "Fuselage_A"].transform, new Vector3(side * x, y, z),
                    Quaternion.LookRotation(-new Vector3(side * dx, dy, dz)))); // the ship is pushed the other way
        SpaceshipFlames.Fit(aircraft, flight, bells, mouths.ToArray(), Sf92Domain.FlameScale, Sf92Domain.PuffScale);
    }
}
