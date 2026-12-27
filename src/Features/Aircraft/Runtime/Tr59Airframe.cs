using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using NuclearOption.Networking;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>Makes the TR-59 Thunderhead out of the game's VT-7 trainer: own model, parts, gear, sensors and stores, the donor's swivelling
/// thrust shared between two proprotors and the tail pushers, and a flight computer in the pilot's place, as in the game's Hammerhead.</summary>
internal static class Tr59Template
{
    internal const string Key = Tr59Domain.JsonKey;

    private static NetworkManagerNuclearOption registeredManager;
    private static Encyclopedia catalogue;

    internal static AircraftDefinition Definition { get; private set; }

    internal static bool Is(Aircraft aircraft) =>
        aircraft != null && aircraft.definition != null && aircraft.definition.jsonKey == Key;

    internal static void Unlist(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null) return;
        AirframePrefabBank.UnlistFromCatalogue(encyclopedia, Key, Definition);
        encyclopedia.weaponMounts.RemoveAll(Tr59Weapons.IsOwnMount);
    }

    internal static void Register(Encyclopedia encyclopedia)
    {
        // Without its pack there is no model: the aircraft stays away and everything else starts as before.
        if (encyclopedia == null || !MissionProfile.AllowsModule(Tr59Domain.Subsystem) || !Tr59Visuals.HasBundlePrefab) return;
        if (Definition == null || Definition.unitPrefab == null)
        {
            if (!AirframePrefabBank.TryResolveDonor(Tr59Domain.DonorKey, out AircraftDefinition donor)) return;
            Build(encyclopedia, donor);
        }
        if (Definition == null) return;
        catalogue = encyclopedia;
        Tr59Weapons.Register(encyclopedia); // before the aircraft, as in the first build: host and client must count alike
        AirframePrefabBank.RegisterInCatalogue(encyclopedia, Definition, ref registeredManager);
        Debug.Log("[TR59] Registered " + Definition.unitName + " (" + Key + ") from donor " + Tr59Domain.DonorKey + ".");
    }

    internal static void Reset()
    {
        Encyclopedia prevCatalogue = catalogue;
        AircraftDefinition def = Definition;
        if (prevCatalogue != null) prevCatalogue.weaponMounts.RemoveAll(Tr59Weapons.IsOwnMount);
        AirframePrefabBank.Teardown(ref catalogue, ref def, Key, ref registeredManager);
        Definition = null;
        Tr59Weapons.Reset(prevCatalogue);
        Tr59Visuals.Release();
    }

    private static void Build(Encyclopedia encyclopedia, AircraftDefinition donor)
    {
        if (!AirframePrefabBank.TryCloneDonor(donor, Key, Tr59Domain.PrefabHash,
                out GameObject prefab, out AircraftDefinition definition, out AircraftParameters parameters, out Aircraft aircraft)) return;
        Describe(definition, parameters);

        Dictionary<string, Transform> nodes = Tr59Visuals.InstallModel(aircraft);
        Dictionary<string, AeroPart> parts = FitParts(aircraft, nodes);
        FitFilter(aircraft);
        Tr59Propulsion propulsion = prefab.AddComponent<Tr59Propulsion>();
        FitThrust(aircraft, parts, nodes, propulsion);
        FitGear(aircraft, parts, nodes);
        FitSensors(aircraft, parts, nodes);
        SeatComputer(aircraft, parts, nodes);
        Tr59Systems systems = prefab.AddComponent<Tr59Systems>();
        systems.Bind(aircraft, parts, nodes);
        Tr59Weapons.Fit(encyclopedia, aircraft, parameters, nodes);
        Tr59Visuals.Paint(aircraft, parameters, nodes);
        if (!GameManager.IsHeadless) Tr59Visuals.Pictures(aircraft, parameters);

        definition.mass = 0f;
        foreach (UnitPart part in prefab.GetComponentsInChildren<UnitPart>(true)) definition.mass += part.mass;

        AirframeEffects.ShowDonorParticles(aircraft);
        AirframeEffects.RehomeVapour(aircraft, "wingVapor_L", "wing1_L", new Vector3(.5f, 1f, .5f));
        AirframeEffects.RehomeVapour(aircraft, "wingVapor_R", "wing1_R", new Vector3(.5f, 1f, .5f));
        AirframeDamage.Standard(aircraft, "cockpit_R", "wingtip_L", "wingtip_R");
        AirframeHitboxes.Wire(aircraft);
        prefab.AddComponent<AirframeInternalCollisionFilter>().Configure(aircraft);
        Transform root = aircraft.transform;
        AirframeLights.Refit(aircraft, nodes, root.InverseTransformPoint(nodes["NavLight_Port"].position),
            root.InverseTransformPoint(nodes["NavLight_Tail"].position), new Vector3(0f, -2.10f, 2.62f), strips: "LampStrips");
        AirframeInternals.GroupLods(aircraft, "Blade_", "Cuff_", "PusherBlades", "RotorBlur_", "PusherBlur"); // last: it replaces every LOD group
        AirframeSound.Give(aircraft, "rh68", rotors: true);
        Definition = definition;
    }

    private static void Describe(AircraftDefinition d, AircraftParameters p)
    {
        d.unitName = Tr59Domain.UnitName;
        d.code = Tr59Domain.Code;
        d.bogeyName = "Uncrewed Attack Tiltrotor";
        d.description =
            "An uncrewed gunship on two tilting rotors. It rises and hovers like a helicopter, then lays its rotor pods flat, and four small " +
            "pushers on the tail take over. The outer wings turn with the pods. A 30 mm gun follows the target under the chin, four missiles " +
            "wait under a lid in the nose, and behind a door in each flank stands a wall of eighteen launch cells.";
        d.radarSize = Tr59Domain.RadarSize;
        d.armorTier = Tr59Domain.ArmorTier;
        d.value = Tr59Domain.ValueCredits;
        d.width = Tr59Domain.SpanM;
        d.height = Tr59Domain.HeightM;
        d.length = Tr59Domain.LengthM;
        d.restRotation = Vector3.zero;
        d.spawnOffset = new Vector3(0f, Tr59Domain.SpawnOffsetY, 0f);
        d.roleIdentity = new RoleIdentity { antiSurface = .85f, antiAir = .25f };
        if (d.aircraftInfo != null)
        {
            d.aircraftInfo.emptyWeight = Tr59Domain.EmptyMassKg;
            d.aircraftInfo.maxWeight = Tr59Domain.MaxMassKg;
            d.aircraftInfo.maxSpeed = Tr59Domain.MaxSpeedMs * 3.6f;
            d.aircraftInfo.stallSpeed = 0f;
        }

        p.aircraftName = Tr59Domain.UnitName;
        p.maxSpeed = Tr59Domain.MaxSpeedMs;
        p.aircraftGLimit = Tr59Domain.GLimit;
        p.takeoffDistance = 0f;
        p.takeoffSpeed = 0f;
        p.verticalLanding = true;
        p.cornerSpeed = 90f;
        p.turningRadius = 260f;
        p.approachSpeed = 38f;
        p.landingSpeed = 24f;
        p.shortLandingSpeed = 16f;
        p.minimumRadarAlt = 30f;
        p.cruiseThrottle = .74f;
        p.hoverTiltFactor = .65f;
    }

    // ---- parts ----

    private static Transform Pivot(string name, Transform parent, Vector3 at, Quaternion turn) => Fs76Template.Pivot(name, parent, at, turn);

    private static bool IsSurface(string donor) =>
        donor is "rudder" or "elevator_L" or "aileron_L" or "aileron_R" or "flap_L" or "flap_R";

    // The donor's damage parts stay, each with the place, the weight and the art of the TR-59's own part.
    private static Dictionary<string, AeroPart> FitParts(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        AeroPart root = aircraft.GetComponent<AeroPart>();
        if (root == null) throw new InvalidOperationException("TR-59 donor has no root part.");
        var parts = new Dictionary<string, AeroPart>(StringComparer.Ordinal);
        AeroPart[] all = aircraft.GetComponentsInChildren<AeroPart>(true);
        foreach (AeroPart part in all)
        {
            if (part != root) part.transform.SetParent(root.transform, true);
            if (!parts.ContainsKey(part.name)) parts.Add(part.name, part);
        }
        foreach (Airbrake brake in aircraft.GetComponentsInChildren<Airbrake>(true)) Object.DestroyImmediate(brake); // throws without its donor's parts

        Quaternion level = aircraft.transform.rotation;
        Vector3 centre = aircraft.transform.InverseTransformPoint(nodes["CenterOfMass"].position);
        nodes["Fuselage_Center"].SetParent(root.transform, true);
        nodes["CenterOfMass"].SetParent(root.transform, true);
        root.criticalPart = true;
        root.structuralThreshold = 0f;
        root.integrityThreshold = -50f;
        root.centerOfLift = Vector3.zero;
        root.airflowChanneling = 0f;
        root.liftNormal = Pivot("Fuselage_Center_Lift", root.transform, root.transform.position, level);
        root.SetWingArea(1.6f);
        root.dragArea = .32f;
        root.mass = Tr59Domain.RootMassKg;
        root.Joints = Array.Empty<PartJoint>();
        Toughen(root, 1.35f);

        foreach (Tr59Domain.PartSpec spec in Tr59Domain.Parts) // parents first: the art still hangs together here
        {
            if (!parts.TryGetValue(spec.Donor, out AeroPart part)) throw new InvalidOperationException("TR-59 donor lacks the part " + spec.Donor + ".");
            AeroPart parent = spec.Parent != null ? parts[spec.Parent] : root;
            part.transform.SetParent(parent.transform, true);
            part.transform.SetPositionAndRotation(nodes[spec.Node].position, level);
        }
        var bound = new HashSet<AeroPart> { root };
        foreach (Tr59Domain.PartSpec spec in Tr59Domain.Parts)
        {
            AeroPart part = parts[spec.Donor], parent = spec.Parent != null ? parts[spec.Parent] : root;
            Transform art = nodes[spec.Node];
            bound.Add(part);
            part.centerOfLift = Vector3.zero;
            part.airflowChanneling = 0f;
            Quaternion frame = LiftFrame(spec.Donor, aircraft.transform);
            ControlSurface surface = part.GetComponent<ControlSurface>();
            if (IsSurface(spec.Donor))
            {
                if (surface == null) surface = part.gameObject.AddComponent<ControlSurface>();
                Transform hinge = Pivot(spec.Node + "_Hinge", part.transform, art.position, frame);
                art.SetParent(hinge, true);
                surface.attachedSurface = part;
                surface.visibleMesh = hinge.gameObject;
                part.liftNormal = hinge;
                Rig(spec.Donor, surface);
            }
            else
            {
                if (surface != null) Object.DestroyImmediate(surface);
                art.SetParent(part.transform, true);
                Transform lift = Pivot(spec.Node + "_Lift", part.transform, part.transform.position, frame);
                if (spec.Donor is "wing1_L" or "wing1_R")
                {
                    // The wing's lift a little ahead of the centre of gravity, and two and a half degrees of incidence: level at full speed.
                    lift.position = aircraft.transform.TransformPoint(new Vector3(spec.Donor == "wing1_L" ? -2.9f : 2.9f, centre.y, centre.z + .04f));
                    lift.rotation = frame * Quaternion.Euler(-2.5f, 0f, 0f);
                }
                else if (spec.Donor is "vstab1" or "vstab2") lift.rotation = frame * Quaternion.Euler(1.5f, 0f, 0f);
                part.liftNormal = lift;
            }
            Toughen(part, spec.Toughness);
            part.SetWingArea(spec.WingArea);
            part.dragArea = spec.DragArea;
            part.mass = spec.MassKg;
            part.integrityThreshold = -50f;
            if (spec.Donor == "cockpit_F") part.criticalPart = true; // the flight computer sits in it
            if (root.impactDamage != null)
                part.impactDamage = new ImpactDamage { threshold = root.impactDamage.threshold, multiplier = root.impactDamage.multiplier };
            AudioClip tear = part.Joints != null && part.Joints.Length > 0 ? part.Joints[0].breakSound : null;
            part.Joints = new[]
            {
                new PartJoint
                {
                    connectedPart = parent, tensor = null, solverIterations = 10, breakForce = spec.BreakForce, breakTorque = spec.BreakForce,
                    anchor = Pivot(spec.Node + "_JointAnchor", part.transform, part.transform.position, level), breakSound = tear,
                },
            };
        }
        foreach (AeroPart part in all)
        {
            if (bound.Contains(part)) continue;
            // Parts of the trainer nobody needs: weightless in the middle of the hull, held for good.
            foreach (ControlSurface stray in part.GetComponents<ControlSurface>()) Object.DestroyImmediate(stray);
            foreach (Collider hull in part.GetComponents<Collider>()) hull.enabled = false;
            foreach (FuelTank tank in part.GetComponents<FuelTank>()) Object.DestroyImmediate(tank);
            part.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            part.centerOfLift = Vector3.zero;
            part.airflowChanneling = 0f;
            part.liftNormal = part.transform;
            part.SetWingArea(0f);
            part.dragArea = 0f;
            part.mass = 1f;
            part.structuralThreshold = part.integrityThreshold = -100f;
            part.Joints = new[]
            {
                new PartJoint { connectedPart = root, tensor = null, solverIterations = 8, breakForce = 500000f, breakTorque = 500000f, anchor = part.transform },
            };
        }
        foreach (FuelTank tank in aircraft.GetComponentsInChildren<FuelTank>(true))
            if (tank.part != null && tank.part.name is "nozzle_main" or "cockpit_R") Object.DestroyImmediate(tank);
        FuelTank[] tanks = aircraft.GetComponentsInChildren<FuelTank>(true);
        foreach (FuelTank tank in tanks) tank.fuelCapacity = tank.fuelMass = Tr59Domain.FuelCapacityKg / tanks.Length;
        return parts;
    }

    // Lift acts along the frame's up. The tail's upper struts lean outward and carry the scythe fins, so together they work as a
    // steeper V-tail than they look; the surfaces turn about their own hinge lines.
    private static Quaternion LiftFrame(string donor, Transform root)
    {
        switch (donor)
        {
            case "vstab1": return Frame(root, new Vector3(.766f, -.643f, 0f), new Vector3(.643f, .766f, 0f));
            case "vstab2": return Frame(root, new Vector3(.766f, .643f, 0f), new Vector3(-.643f, .766f, 0f));
            case "rudder": return Frame(root, new Vector3(.8811f, -.4599f, .1100f), new Vector3(.46f, .88f, 0f));
            case "elevator_L": return Frame(root, new Vector3(.8811f, .4599f, -.1100f), new Vector3(-.46f, .88f, 0f));
            case "flap_L": return Frame(root, new Vector3(.9888f, -.1375f, -.0580f), Vector3.up);
            case "flap_R": return Frame(root, new Vector3(.9888f, .1375f, .0580f), Vector3.up);
            case "aileron_L": return Frame(root, new Vector3(.9971f, -.0540f, -.0537f), Vector3.up);
            case "aileron_R": return Frame(root, new Vector3(.9971f, .0540f, .0537f), Vector3.up);
            default: return root.rotation;
        }
    }

    private static Quaternion Frame(Transform root, Vector3 hinge, Vector3 up)
    {
        Vector3 right = root.TransformDirection(hinge).normalized;
        Vector3 forward = Vector3.Cross(right, root.TransformDirection(up)).normalized;
        return Quaternion.LookRotation(forward, Vector3.Cross(forward, right));
    }

    private static void Rig(string donor, ControlSurface surface)
    {
        surface.pitchRange = surface.rollRange = surface.yawRange = surface.brakeRange = 0f;
        surface.flap = false;
        surface.servoSpeed = 190f;
        switch (donor)
        {
            case "rudder":
                surface.pitchRange = -25f;
                surface.yawRange = 22f;
                break;
            case "elevator_L":
                surface.pitchRange = -25f;
                surface.yawRange = -22f;
                break;
            case "aileron_L":
            case "aileron_R":
                surface.rollRange = donor == "aileron_L" ? -22f : 22f;
                break;
            default:
                surface.flap = true;
                surface.pitchRange = 16f;
                surface.servoSpeed = 28f;
                break;
        }
    }

    private static void Toughen(UnitPart part, float factor)
    {
        ArmorProperties armor = part.armorProperties;
        if (armor == null) return;
        armor.pierceTolerance *= factor;
        armor.blastTolerance *= factor;
        armor.fireTolerance *= factor;
    }

    private static void FitFilter(Aircraft aircraft)
    {
        ControlsFilter filter = aircraft.GetComponentInChildren<ControlsFilter>(true);
        if (filter != null && filter.flyByWire != null)
        {
            filter.flyByWire.gLimitPositive = Tr59Domain.GLimit;
            filter.flyByWire.cornerSpeed = 90f;
            filter.flyByWire.maxRollSpeed = 175f;
            filter.flyByWire.maxRollAngularVel = 2.4f;
            filter.flyByWire.rollTightness = 2.4f;
            filter.flyByWire.maxPitchAngularVel = 2f;
            filter.flyByWire.pFactorFast = 13f;
            filter.flyByWire.yawTightness = 1.9f;
        }
        if (filter != null && filter.autoHover != null)
        {
            filter.autoHover.hoverBaseThrottle = .5f;
            filter.autoHover.customAxis1Position = 0f;
            filter.autoHover.customAxisSlowDown = 0f;
        }
        global::Autopilot autopilot = aircraft.GetComponentInChildren<global::Autopilot>(true);
        if (autopilot != null && autopilot.hoverController != null) autopilot.hoverController.hoverThrottle = .68f;
    }

    // ---- thrust ----

    // One engine makes the power; three nozzles push: a proprotor on each wing tip and one for the four pushers. Tr59Propulsion shares it out.
    private static void FitThrust(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes, Tr59Propulsion propulsion)
    {
        foreach (ReactionControlSystem jets in aircraft.GetComponentsInChildren<ReactionControlSystem>(true)) Object.DestroyImmediate(jets);
        AeroPart root = aircraft.GetComponent<AeroPart>(), left = parts["wingtip_L"], right = parts["wingtip_R"], tail = parts["nozzle_main"], spine = parts["cockpit_R"];
        var critical = new[]
        {
            new Turbofan.CriticalPart { part = root, threshold = 60f, weight = .30f },
            new Turbofan.CriticalPart { part = spine, threshold = 40f, weight = .70f },
        };
        foreach (Turbofan engine in aircraft.GetComponentsInChildren<Turbofan>(true))
        {
            engine.nozzles = Array.Empty<JetNozzle>();
            engine.vectoringTransforms = Array.Empty<Transform>();
            engine.criticalParts = critical;
            engine.staticThrust = Tr59Domain.HoverMaxThrustN;
            engine.fuelConsumptionMin = Tr59Domain.FuelMinKgS;
            engine.fuelConsumptionMax = Tr59Domain.FuelMaxKgS;
            engine.startupRate = Mathf.Max(engine.startupRate, engine.minRPM);
            engine.spoolRate = 2.6f * Mathf.Max(1100f, engine.maxRPM - engine.minRPM);
        }
        DuctedThrustSystem duct = aircraft.GetComponent<DuctedThrustSystem>();
        if (duct == null || duct.nozzles == null || duct.nozzles.Length == 0) throw new InvalidOperationException("TR-59 donor has no swivelling thrust.");
        duct.intakeDoors = Array.Empty<DuctedThrustSystem.IntakeDoor>();
        duct.swivelTransforms = Array.Empty<DuctedThrustSystem.SwivelTransform>();
        duct.swivelLimit = 90f;
        duct.minSpeedForForward = 38f;
        duct.angle = 90f;
        duct.mode = DuctedThrustSystem.DuctedThrustMode.Manual;
        duct.thrustAtAirspeed = new AnimationCurve(Array.ConvertAll(Tr59Thrust.AtSpeed, k => new Keyframe(k.SpeedMs, k.Share * Tr59Domain.HoverMaxThrustN)));

        JetNozzle[] old = duct.nozzles;
        Transform frame = aircraft.transform;
        Vector3 centre = frame.InverseTransformPoint(nodes["CenterOfMass"].position);
        Quaternion up = frame.rotation * Quaternion.AngleAxis(-90f, Vector3.right);
        // On the fixed wing tips and the hull, never under the pods that tilt.
        JetNozzle rotorL = Nozzle(old[0], left, "Tr59Rotor_L", frame, new Vector3(-5.54f, centre.y, centre.z), up, .5f);
        JetNozzle rotorR = Nozzle(old[0], right, "Tr59Rotor_R", frame, new Vector3(5.54f, centre.y, centre.z), up, .5f);
        JetNozzle pushers = Nozzle(old[0], tail, "Tr59Pushers", frame, new Vector3(0f, centre.y, -6.62f), frame.rotation, 0f);
        duct.nozzles = aircraft.nozzles = new[] { rotorL, rotorR, pushers };
        foreach (JetNozzle spent in old)
        {
            if (spent == null) continue;
            spent.enabled = false;
            spent.thrustProportion = 0f;
            Object.DestroyImmediate(spent);
        }
        propulsion.Bind(rotorL.transform, rotorR.transform, pushers.transform, left, right, tail, spine);
    }

    private static JetNozzle Nozzle(JetNozzle stock, UnitPart part, string name, Transform frame, Vector3 at, Quaternion turn, float share)
    {
        GameObject copy = Object.Instantiate(stock.gameObject, part.transform, false);
        copy.name = name;
        copy.transform.SetPositionAndRotation(frame.TransformPoint(at), turn);
        foreach (Renderer r in copy.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
        JetNozzle nozzle = copy.GetComponent<JetNozzle>();
        nozzle.part = part;
        nozzle.enabled = true;
        nozzle.thrustProportion = share;
        nozzle.pitchThrust = nozzle.rollThrust = 0f;
        nozzle.thrustTransform = copy.transform;
        nozzle.vectorTransforms = Array.Empty<Transform>();
        nozzle.afterburners = Array.Empty<JetNozzle.Afterburner>();
        nozzle.engine = null;
        return nozzle;
    }

    // ---- gear ----

    private static void FitGear(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        LandingGear nose = null, left = null, right = null;
        foreach (LandingGear leg in aircraft.GetComponentsInChildren<LandingGear>(true))
        {
            if (leg.steering || leg.name.Contains("_F_")) nose = leg;
            else if (aircraft.transform.InverseTransformPoint(leg.transform.position).x < 0f) left = leg;
            else right = leg;
        }
        if (nose == null || left == null || right == null) throw new InvalidOperationException("TR-59 donor has no nose and two main legs.");
        AeroPart root = aircraft.GetComponent<AeroPart>(), tail = parts["nozzle_main"];
        FitLeg(aircraft, nose, root, nodes, 0, "Front", Tr59Domain.NoseLeg);
        FitLeg(aircraft, left, tail, nodes, -1, "Left", Tr59Domain.LeftLeg);
        FitLeg(aircraft, right, tail, nodes, 1, "Right", Tr59Domain.RightLeg);
    }

    private static void FitLeg(Aircraft aircraft, LandingGear gear, AeroPart owner, Dictionary<string, Transform> nodes, int side, string tag, Tr59Domain.HingeSpec fold)
    {
        Transform root = aircraft.transform, strut = nodes["LG_" + tag + "_Strut"], wheel = nodes["LG_" + tag + "_Wheel"];
        bool nose = side == 0;
        foreach (Collider old in gear.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(old);
        foreach (Renderer old in gear.GetComponentsInChildren<Renderer>(true)) old.enabled = false;
        Bounds tyre = wheel.GetComponent<MeshFilter>().sharedMesh.bounds;
        float radius = Mathf.Max(tyre.extents.y, tyre.extents.z);
        const float travel = Tr59Domain.GearTravelM;
        Vector3 hub = wheel.position;

        // The game folds a leg by turning its hinge about the hinge's own right, so the mount lays that axis along the leg's.
        Transform mount = Pivot("Tr59GearMount_" + tag, owner.transform, strut.position,
            root.rotation * Quaternion.FromToRotation(Vector3.right, new Vector3(fold.X, fold.Y, fold.Z).normalized));
        Transform hinge = Pivot("Tr59GearHinge_" + tag, mount, strut.position, mount.rotation);
        hinge.localRotation = Quaternion.identity; // a wheel tears off when this leans, and -0.01 reads as 359.99
        gear.transform.SetParent(hinge, false);
        gear.transform.localScale = Vector3.one;
        gear.transform.SetPositionAndRotation(hinge.position, root.rotation);
        Transform stop = Pivot("Tr59BumpStop_" + tag, hinge, hub + root.up * (travel - radius), root.rotation);
        Transform unsprung = Pivot("Tr59Unsprung_" + tag, hinge, hub, root.rotation);
        Transform axle = Pivot("Tr59Axle_" + tag, unsprung, hub, root.rotation);
        Transform swivel = Pivot("Tr59Swivel_" + tag, axle, hub, root.rotation); // turns the bogie flat along the bay
        Transform spin = Pivot("Tr59WheelSpin_" + tag, swivel, hub, root.rotation);
        strut.SetParent(hinge, true);
        wheel.SetParent(spin, true);
        nodes["LG_" + tag + "_Piston"].SetParent(unsprung, true);

        BoxCollider wreck = unsprung.gameObject.AddComponent<BoxCollider>();
        wreck.size = new Vector3(tyre.size.x, radius * 2f, radius * 2f);
        wreck.enabled = false;

        gear.attachedPart = owner;
        gear.gearHinge = hinge;
        gear.bumpStop = stop.gameObject;
        gear.castPoint = stop;
        gear.unsprung = unsprung.gameObject;
        gear.axle = axle;
        gear.wheels = new[] { spin };
        gear.wheelRadius = radius;
        gear.suspensionTravel = travel;
        gear.springRate = nose ? Tr59Domain.NoseSpringRate : Tr59Domain.MainSpringRate;
        gear.dampingRate = nose ? Tr59Domain.NoseDampingRate : Tr59Domain.MainDampingRate;
        gear.maxCompression = travel * .9f;
        gear.contactArea = nose ? .04f : .085f; // the trainer's tyres are too small for this weight: they sink in on grass until the leg breaks
        gear.gearCollider = wreck;
        gear.steering = nose;
        gear.braked = !nose;
        gear.differentialBrakeFactor = side;
        gear.steeringSpeed = nose ? 90f : 0f;
        gear.steeringLock = nose ? Tr59GearRig.MaxSteerDeg : 0f;
        gear.hingeFoldMotion = Vector3.zero;
        gear.foldDegrees = fold.Degrees;
        gear.foldSpeed = fold.Degrees / Tr59GearSequence.LegSec;
        gear.strutRotationTransform = axle;
        gear.strutRotation = 0f;
        gear.extendedDrag = owner.dragArea + (nose ? .03f : .09f);
        gear.joints = Array.Empty<LandingGear.IKJoint>();
        gear.movingParts = Array.Empty<GearPart>();
        if (gear.dust != null)
        {
            gear.dust.transform.SetParent(unsprung, false);
            gear.dust.transform.localPosition = Vector3.down * radius;
            if (gear.dust.TryGetComponent(out ParticleSystemRenderer dust)) dust.enabled = true;
        }
        gear.gearDoors = new List<LandingGear.GearDoor>();
        foreach (Tr59Domain.HingeSpec door in Tr59Domain.StandingDoors)
        {
            if (!door.Node.StartsWith("LG_" + tag, StringComparison.Ordinal)) continue;
            Transform leaf = nodes[door.Node];
            // The basis holds the shut pose with its forward along the hinge, so the game only ever turns the pivot about one axis.
            Quaternion along = Quaternion.LookRotation(new Vector3(door.X, door.Y, door.Z), Vector3.up);
            Transform basis = Pivot(door.Node + "_Basis", owner.transform, leaf.position, root.rotation * along * Quaternion.Euler(0f, 0f, door.Degrees));
            Transform pivot = Pivot(door.Node + "_Pivot", basis, leaf.position, basis.rotation);
            pivot.localRotation = Quaternion.Euler(0f, 0f, -door.Degrees);
            leaf.SetParent(pivot, true);
            gear.gearDoors.Add(new LandingGear.GearDoor { transform = pivot, openAngle = new Vector3(0f, 0f, -door.Degrees), closedAngle = Vector3.zero });
        }
        hinge.gameObject.AddComponent<Tr59GearRig>().Configure(aircraft, gear, side, tag, fold, swivel, nodes);
    }

    // ---- sensors ----

    private static void FitSensors(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        Quaternion level = aircraft.transform.rotation;
        AeroPart nose = parts["nose"], tail = parts["nozzle_main"];
        Transform eye = Pivot("Tr59CamForward", nodes["EoIrPitch"], nodes["TargetCam"].position, level);
        Transform scanner = Pivot("Tr59Scanner", nose.transform, nodes["Scanner"].position, level);
        foreach (TargetDetector detector in aircraft.GetComponentsInChildren<TargetDetector>(true))
        {
            detector.scanner = scanner;
            detector.part = nose;
            detector.rotators = Array.Empty<TargetDetector.Rotator>();
        }
        TargetCam camera = aircraft.targetCam != null ? aircraft.targetCam : aircraft.GetComponentInChildren<TargetCam>(true);
        if (camera != null)
        {
            camera.attachedPart = nose;
            camera.camMountForward = eye;
            camera.camMountRear = Pivot("Tr59CamRear", tail.transform, nodes["RearCam"].position, level * Quaternion.Euler(0f, 180f, 0f));
            camera.camMountLanding = Pivot("Tr59CamLanding", parts["cockpit_F"].transform, nodes["LandingCam"].position, level * Quaternion.Euler(90f, 0f, 0f));
            camera.vtolLandingCam = true;
        }

        Transform flareL = nodes["FlareEjector_L"], flareR = nodes["FlareEjector_R"];
        foreach (Transform box in new[] { flareL, flareR })
            box.rotation = Quaternion.LookRotation(aircraft.transform.TransformDirection(new Vector3(box == flareL ? -.7f : .7f, -.6f, -.4f)), aircraft.transform.up);
        foreach (FlareEjector flares in aircraft.GetComponentsInChildren<FlareEjector>(true))
        {
            flares.ejectionPoints = new[]
            {
                new FlareEjector.EjectionPoint { part = tail, transform = flareL }, new FlareEjector.EjectionPoint { part = tail, transform = flareR },
            };
            flares.flareDoors = Array.Empty<FlareEjector.FlareDoor>();
        }
        foreach (ChaffEjector chaff in aircraft.GetComponentsInChildren<ChaffEjector>(true))
        {
            chaff.ejectionPoints = new[]
            {
                new ChaffEjector.EjectionPoint { part = tail, transform = flareL }, new ChaffEjector.EjectionPoint { part = tail, transform = flareR },
            };
            chaff.flareDoors = Array.Empty<ChaffEjector.ChaffDoor>();
        }
    }

    // ---- nobody aboard ----

    // The trainer's two pilots become one flight computer: the game then treats the aircraft as it treats its own drone.
    private static void SeatComputer(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        if (aircraft.pilots == null || aircraft.pilots.Length == 0 || aircraft.pilots[0] == null) throw new InvalidOperationException("TR-59 donor has no pilot.");
        AeroPart fore = parts["cockpit_F"];
        Pilot computer = aircraft.pilots[0];
        for (int i = 1; i < aircraft.pilots.Length; i++)
            if (aircraft.pilots[i] != null) aircraft.pilots[i].gameObject.SetActive(false);
        aircraft.pilots = new[] { computer };
        computer.category = Pilot.Category.Mechanical;
        computer.aircraft = aircraft;
        computer.unitPart = fore;
        computer.transform.SetParent(nodes["droneBrain"], false);
        computer.transform.SetPositionAndRotation(nodes["droneBrain"].position, aircraft.transform.rotation);
        foreach (Renderer r in computer.GetComponentsInChildren<Renderer>(true)) r.enabled = false;

        aircraft.cockpit = fore;
        nodes["CamPoint"].rotation = aircraft.transform.rotation;
        aircraft.cockpitViewPoint = nodes["CamPoint"];
        global::Cockpit cockpit = aircraft.GetComponentInChildren<global::Cockpit>(true);
        if (cockpit != null)
        {
            cockpit.aircraft = aircraft;
            cockpit.joysticks = Array.Empty<global::Cockpit.Joystick>(); // meshes of the trainer's cockpit, hidden with it
            cockpit.throttles = Array.Empty<global::Cockpit.Throttle>();
        }
        foreach (Canopy canopy in aircraft.GetComponentsInChildren<Canopy>(true)) Object.DestroyImmediate(canopy);
        aircraft.canopies = Array.Empty<Canopy>();
        MeshRenderer sink = new GameObject("Tr59WarnSink") { layer = fore.gameObject.layer }.AddComponent<MeshRenderer>();
        sink.transform.SetParent(fore.transform, false);
        sink.enabled = false;
        foreach (CockpitWarningLights warning in aircraft.GetComponentsInChildren<CockpitWarningLights>(true))
        {
            warning.lightRenderers = Array.Empty<Renderer>();
            warning.terrainWarningRenderer = sink;
        }
        aircraft.cockpitRenderers = Array.Empty<Renderer>();
        aircraft.exteriorRenderers = Array.Empty<Renderer>(); // seen from its own camera the hull stays visible, as it is outside
    }

    internal static void PrepareAeroPart(AeroPart part)
    {
        if (part == null) return;
        part.airflowChanneling = 0f;
        AirframeHitboxes.Measure(part);
        if (part.rb != null && part.LiftNormal != null && AirframeHitboxes.Marked(part))
            part.centerOfLift = part.LiftNormal.InverseTransformDirection(part.LiftNormal.position - AirframeHitboxes.Centre(part));
    }
}
