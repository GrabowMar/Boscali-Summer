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

/// <summary>Makes the QV-7 Lancehead out of the game's Q-4D Hammerhead: own model and parts, four propellers on an X of pylons fed by one
/// of the CargoJet1's turbofans, four feet for wheels, a belly bay. Its pilot stays the donor's: a machine.</summary>
internal static class Qv7Template
{
    internal const string Key = Qv7Domain.JsonKey;

    private static NetworkManagerNuclearOption registeredManager;
    private static Encyclopedia catalogue;

    internal static AircraftDefinition Definition { get; private set; }

    internal static bool Is(Aircraft aircraft) =>
        aircraft != null && aircraft.definition != null && aircraft.definition.jsonKey == Key;

    internal static void Unlist(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null) return;
        AirframePrefabBank.UnlistFromCatalogue(encyclopedia, Key, Definition);
    }

    // Without its pack (the kit has not built it yet) the mod starts as before, only this aircraft is missing.
    internal static void Register(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null || !MissionProfile.AllowsModule(Qv7Domain.Subsystem) || !Qv7Visuals.HasBundlePrefab) return;
        if (Definition == null || Definition.unitPrefab == null)
        {
            if (!AirframePrefabBank.TryResolveDonor(Qv7Domain.DonorKey, out AircraftDefinition donor) ||
                !AirframePrefabBank.TryResolveDonor(Qv7Domain.EngineDonorKey, out AircraftDefinition engines)) return;
            Build(encyclopedia, donor, engines);
        }
        if (Definition == null) return;
        catalogue = encyclopedia;
        AirframePrefabBank.RegisterInCatalogue(encyclopedia, Definition, ref registeredManager);
        Debug.Log("[QV7] Registered " + Definition.unitName + " (" + Key + ") from donor " + Qv7Domain.DonorKey + ".");
    }

    internal static void Reset()
    {
        AircraftDefinition def = Definition;
        AirframePrefabBank.Teardown(ref catalogue, ref def, Key, ref registeredManager);
        Definition = null;
        Qv7Visuals.Release();
    }

    private static void Build(Encyclopedia encyclopedia, AircraftDefinition donor, AircraftDefinition engineDonor)
    {
        GameObject prefab = Object.Instantiate(donor.unitPrefab, AirframePrefabBank.Root, false);
        prefab.name = Key;
        prefab.GetComponent<NetworkIdentity>().PrefabHash = Qv7Domain.PrefabHash;
        Aircraft aircraft = prefab.GetComponent<Aircraft>();
        AircraftDefinition definition = Describe(donor, prefab);
        AircraftParameters parameters = definition.aircraftParameters;
        ((Unit)aircraft).definition = definition;

        Dictionary<string, Transform> nodes = Qv7Visuals.InstallModel(aircraft);
        Dictionary<string, AeroPart> parts = BuildParts(aircraft, nodes);
        Turbofan turbine = FitTurbine(aircraft, engineDonor, parts["Fuselage_Tail"], nodes["Nozzle"], out JetNozzle exhaust);
        LandingGear[] feet = FitFeet(aircraft, parts["Fuselage_Tail"], nodes);
        FitSensors(encyclopedia, aircraft, parts, nodes);
        Qv7Weapons.Fit(encyclopedia, aircraft, parameters, parts, nodes);
        SeatBrain(aircraft, parts["Fuselage_Nose"], nodes, turbine);
        TuneFlyByWire(aircraft);
        prefab.AddComponent<Qv7Flight>().Bind(aircraft, parts, nodes, turbine, exhaust);
        prefab.AddComponent<Qv7Systems>().Bind(aircraft, parts["Fuselage_Tail"].transform, nodes, turbine, feet);
        Qv7Visuals.Paint(aircraft, parameters, nodes);
        if (!GameManager.IsHeadless) Qv7Visuals.Pictures(aircraft, parameters);

        AirframeSound.Give(aircraft, "qv7", rotors: true);
        AirframeEffects.ShowDonorParticles(aircraft);
        AirframeDamage.Standard(aircraft, "Fuselage_Tail", "PodUp_R", "PodUp_L", "PodLow_R", "PodLow_L");
        AirframeHitboxes.Wire(aircraft);
        prefab.AddComponent<AirframeInternalCollisionFilter>().Configure(aircraft);

        definition.mass = 0f;
        foreach (AeroPart part in parts.Values) definition.mass += part.mass;
        AirframeInternals.GroupLods(aircraft); // last: it replaces every LOD group. Far off the blades are not drawn
        Definition = definition;
    }

    private static AircraftDefinition Describe(AircraftDefinition donor, GameObject prefab)
    {
        AircraftDefinition d = Object.Instantiate(donor);
        d.name = d.jsonKey = d.WorkshopTag = Key;
        d.unitName = Qv7Domain.UnitName;
        d.code = Qv7Domain.Code;
        d.bogeyName = "Tail-Sitter Drone";
        d.description =
            "An uncrewed interceptor that needs no runway. It waits upright on four legs, rises on four propellers, tips over and flies on " +
            "like a winged rocket. A turbine in the tail feeds the motors. Two missiles or a pack of glide bombs ride in the belly bay, " +
            "which opens in level flight only. To land, it stands up again and comes down on its feet.";
        d.radarSize = Qv7Domain.RadarSize;
        d.value = Qv7Domain.ValueCredits;
        d.armorTier = Qv7Domain.ArmorTier;
        d.roleIdentity = new RoleIdentity { antiSurface = .2f, antiAir = .8f };
        d.spawnOffset = new Vector3(0f, Qv7Domain.SoleM, 0f);
        d.restRotation = new Vector3(Qv7Domain.RestPitchDeg, 0f, 0f);
        d.length = Qv7Domain.LengthM;
        d.width = Qv7Domain.SpanM;
        d.height = Qv7Domain.HeightM;
        d.unitPrefab = prefab;
        d.aircraftInfo.emptyWeight = Qv7Domain.EmptyMassKg;
        d.aircraftInfo.maxWeight = Qv7Domain.MaxMassKg;
        d.aircraftInfo.maxSpeed = Qv7Domain.MaxSpeedMs * 3.6f;

        AircraftParameters p = Object.Instantiate(donor.aircraftParameters);
        p.name = Key + "_Parameters";
        p.aircraftName = Qv7Domain.UnitName;
        p.airfoils = donor.aircraftParameters.airfoils; // their IDs belong to the donor's own instances
        p.aircraftGLimit = Qv7Domain.GLimit;
        p.maxSpeed = Qv7Domain.MaxSpeedMs;
        p.DefaultFuelLevel = Qv7Domain.DefaultFuelLevel;
        d.aircraftParameters = p;
        return d;
    }

    // In flight the game's fly-by-wire steers it, with the donor's gains. A g demand the small wings cannot meet winds the pitch up past
    // where it can stay (the donor asks for 12 g), and the donor's soft roll hold (.2) lets it swing on after the stick is let go.
    private static void TuneFlyByWire(Aircraft aircraft)
    {
        ControlsFilter.FlyByWire wire = aircraft.GetComponentInChildren<ControlsFilter>(true).flyByWire;
        wire.gLimitPositive = Qv7Domain.FlyByWireG;
        wire.rollTightness = 1f;
    }

    // ---- parts ----

    private static Dictionary<string, AeroPart> BuildParts(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        Transform root = aircraft.transform;
        AeroPart body = aircraft.GetComponent<AeroPart>();
        AeroPart[] donorParts = aircraft.GetComponentsInChildren<AeroPart>(true);
        AeroPart Donor(string name)
        {
            AeroPart found = Array.Find(donorParts, p => p.name == name);
            return found != null ? found : body;
        }
        AeroPart nose = Donor("nose"), tail = Donor("tail"), wing = Donor("wing_L"), surface = Donor("aileron_L");
        AudioClip tear = null;
        foreach (AeroPart old in donorParts)
            if (tear == null && old.Joints != null && old.Joints.Length > 0) tear = old.Joints[0].breakSound;

        // What stays of the donor moves to the body, the rest of its machinery goes before the parts it holds on to.
        foreach (Component keep in Kept(aircraft))
            if (keep.transform != root) keep.transform.SetParent(root, true);
        foreach (AudioSource sound in Sounds(aircraft)) sound.enabled = false;
        DestroyAll<JetNozzle>(aircraft);
        DestroyAll<Turbojet>(aircraft);
        DestroyAll<Turbofan>(aircraft);
        DestroyAll<BayDoor>(aircraft);
        DestroyAll<ControlSurface>(aircraft);
        DestroyAll<HighLiftDevice>(aircraft);
        DestroyAll<Airbrake>(aircraft);
        DestroyAll<FoldingWing>(aircraft);

        var parts = new Dictionary<string, AeroPart>(StringComparer.Ordinal);
        foreach (Cb43Domain.PartSpec spec in Qv7Domain.ExteriorParts)
        {
            Transform art = nodes[spec.Name];
            bool elevon = spec.Name.StartsWith("Elevon", StringComparison.Ordinal), pylon = spec.Name.StartsWith("Pylon", StringComparison.Ordinal);
            AeroPart part = body;
            if (spec.ParentName != null)
            {
                Transform host = Pivot(spec.Name, parts[spec.ParentName].transform, art.position, root.rotation);
                part = host.gameObject.AddComponent<AeroPart>();
            }
            parts.Add(spec.Name, part);

            AeroPart stock = spec.Name == "Fuselage_Nose" ? nose : spec.Name == "Fuselage_Tail" ? tail : pylon ? wing : elevon ? surface : body;
            part.parentUnit = aircraft;
            part.criticalPart = spec.Critical;
            part.mass = part.baseMass = spec.MassKg;
            part.hitPoints = 100f;
            part.integrityThreshold = -50f;
            part.structuralThreshold = 0f; // as on the stock aircraft: a part stays on as long as it has hit points
            part.impactDamage = stock.impactDamage;
            part.hitSound = stock.hitSound;
            part.damageEffects = stock.damageEffects;
            part.disintegrationEffects = stock.disintegrationEffects;
            part.disintegrateObjects = Array.Empty<GameObject>();
            part.centerOfMass = part.transform; // AirframeHitboxes moves it to the middle of the hit shapes
            Cb43Template.ApplyDurability(spec, part, body, elevon ? .65f : spec.Critical ? 1.1f : .9f);
            foreach (Collider old in part.GetComponents<Collider>()) Object.DestroyImmediate(old);

            int corner = Array.FindIndex(Qv7Domain.Corners, c => spec.Name.EndsWith(c, StringComparison.Ordinal));
            Quaternion frame = elevon || pylon ? PylonFrame(root, corner) : root.rotation;
            bool forebody = spec.Name == "Fuselage_Nose";
            FitAero(part, forebody ? body : stock, pylon ? Qv7Domain.PylonWingArea : elevon ? Qv7Domain.ElevonWingArea
                    : part == body ? Qv7Domain.BodyWingArea : forebody ? Qv7Domain.NoseWingArea : 0f,
                part == body ? .16f : pylon ? .05f : elevon ? .01f : .06f);
            if (elevon) FitElevon(part, art, frame, corner);
            else
            {
                art.SetParent(part.transform, true);
                part.liftNormal = Pivot(spec.Name + "_Lift", part.transform, part.transform.position, frame);
            }

            float strength = spec.Name.StartsWith("Fuselage", StringComparison.Ordinal) ? 6e6f : elevon ? 6e5f : 2.5e6f;
            part.Joints = part == body ? Array.Empty<PartJoint>() : new[]
            {
                new PartJoint
                {
                    connectedPart = parts[spec.ParentName], solverIterations = 12, breakForce = strength, breakTorque = strength,
                    anchor = Pivot(spec.Name + "_JointAnchor", part.transform, part.transform.position, root.rotation), breakSound = tear,
                },
            };
        }

        FitTanks(aircraft, parts);
        foreach (AeroPart old in donorParts)
        {
            if (parts.ContainsValue(old)) continue;
            foreach (Collider hull in old.GetComponents<Collider>()) Object.DestroyImmediate(hull);
            Object.DestroyImmediate(old);
        }
        return parts;
    }

    private static List<Component> Kept(Aircraft aircraft)
    {
        var all = new List<Component>();
        void Keep<T>() where T : Component => all.AddRange(aircraft.GetComponentsInChildren<T>(true));
        Keep<global::Cockpit>();
        Keep<Pilot>();
        Keep<LandingGear>();
        Keep<TargetDetector>();
        Keep<TargetCam>();
        Keep<LaserDesignator>();
        Keep<RadarLocator>();
        Keep<NavLights>();
        Keep<Countermeasure>();
        return all;
    }

    private static List<AudioSource> Sounds(Aircraft aircraft)
    {
        var all = new List<AudioSource>();
        foreach (Turbojet jet in aircraft.GetComponentsInChildren<Turbojet>(true)) all.AddRange(jet.GetComponentsInChildren<AudioSource>(true));
        foreach (Turbofan fan in aircraft.GetComponentsInChildren<Turbofan>(true)) all.AddRange(fan.GetComponentsInChildren<AudioSource>(true));
        return all;
    }

    private static void DestroyAll<T>(Aircraft aircraft) where T : Component
    {
        foreach (T old in aircraft.GetComponentsInChildren<T>(true)) Object.DestroyImmediate(old);
    }

    // The pylons stand at 45 degrees. Right runs along the span to starboard, up along the pylon's normal that points up.
    private static Quaternion PylonFrame(Transform root, int corner)
    {
        bool rising = corner == 0 || corner == 3; // from lower port to upper starboard
        Vector3 up = root.TransformDirection(new Vector3(rising ? -.7071f : .7071f, .7071f, 0f));
        return Quaternion.LookRotation(root.forward, up);
    }

    private static void FitElevon(AeroPart part, Transform art, Quaternion frame, int corner)
    {
        // The game turns the hinge about its right axis; a positive angle lifts the trailing edge.
        Transform hinge = Pivot(part.name + "_Hinge", part.transform, art.position, frame);
        art.SetParent(hinge, true);
        ControlSurface surface = part.gameObject.AddComponent<ControlSurface>();
        surface.attachedSurface = part;
        surface.visibleMesh = hinge.gameObject;
        surface.servoSpeed = 140f;
        (surface.pitchRange, surface.yawRange, surface.rollRange) = Qv7Domain.ElevonRanges(corner);
        part.liftNormal = hinge;
    }

    private static void FitAero(AeroPart part, AeroPart stock, float wing, float drag)
    {
        part.SetWingArea(wing);
        part.dragArea = drag;
        part.streamlining = stock.streamlining;
        part.wingEffectiveness = 1f;
        part.airflowChanneling = 0f;
        part.centerOfLift = Vector3.zero;
        part.airfoil = stock.airfoil;
    }

    private static void FitTanks(Aircraft aircraft, Dictionary<string, AeroPart> parts)
    {
        FuelTank[] old = aircraft.GetComponentsInChildren<FuelTank>(true);
        string settings = JsonUtility.ToJson(old[0]);
        foreach (FuelTank tank in old) Object.DestroyImmediate(tank);
        foreach (Cb43Domain.TankSpec spec in Qv7Domain.FuelTanks)
        {
            FuelTank tank = parts[spec.HostPartName].gameObject.AddComponent<FuelTank>();
            JsonUtility.FromJsonOverwrite(settings, tank);
            tank.aircraft = aircraft;
            tank.part = parts[spec.HostPartName];
            tank.connectedTanks = Array.Empty<FuelTank>();
            tank.fuelCapacity = tank.fuelMass = spec.CapacityKg;
        }
        aircraft.GetFuelTanks()?.Clear();
        aircraft.RecalcFuelCapacity();
    }

    // ---- turbine ----

    // One turbofan gives sound, fuel burn, spool-up and damage; Qv7Flight turns its speed into the propellers' and the exhaust's thrust.
    private static Turbofan FitTurbine(Aircraft aircraft, AircraftDefinition engineDonor, AeroPart tail, Transform exit, out JetNozzle exhaust)
    {
        Turbofan stockFan = engineDonor.unitPrefab.GetComponentInChildren<Turbofan>(true);
        JetNozzle stockNozzle = engineDonor.unitPrefab.GetComponentInChildren<JetNozzle>(true);
        if (stockFan == null || stockNozzle == null) throw new InvalidOperationException("QV-7 needs the CargoJet1's engine.");

        Turbofan fan = Clone(stockFan.gameObject, tail.transform, "engine").GetComponent<Turbofan>();
        fan.transform.SetLocalPositionAndRotation(new Vector3(0f, 0f, -1.6f), Quaternion.identity);
        fan.part = tail;
        fan.nozzles = Array.Empty<JetNozzle>();
        fan.vectoringTransforms = Array.Empty<Transform>();
        fan.rotators = Array.Empty<Turbofan.Rotator>();
        fan.criticalParts = new[] { new Turbofan.CriticalPart { part = tail, threshold = 40f, weight = 1f } };
        fan.reverseThrustEfficiency = 0f;
        fan.reverseThrustAnimators = Array.Empty<Turbofan.ReverseThrustAnimator>();
        fan.reverseThrustTransform = null;
        fan.thrustVectoring = Vector3.zero;
        fan.splitThrustFactor = 0f;
        fan.staticThrust = Qv7Domain.PropStaticN;
        fan.fuelConsumptionMin = Qv7Domain.FuelMinKgS;
        fan.fuelConsumptionMax = Qv7Domain.FuelMaxKgS;
        fan.failureMessage = "TURBINE FIRE";

        Transform aim = Pivot("Exhaust", tail.transform, exit.position, aircraft.transform.rotation);
        GameObject pipe = Clone(stockNozzle.gameObject, aim, "ExhaustNozzle");
        pipe.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        exhaust = pipe.GetComponent<JetNozzle>();
        exhaust.part = tail;
        exhaust.turbojet = null;
        exhaust.engine = null;
        exhaust.thrustTransform = aim;
        exhaust.thrustProportion = 1f;
        exhaust.vectorTransforms = Array.Empty<Transform>();
        exhaust.afterburners = Array.Empty<JetNozzle.Afterburner>();
        aircraft.nozzles = new[] { exhaust };

        PowerSupply power = aircraft.GetComponent<PowerSupply>();
        if (power != null) power.powerSources = new[] { fan.gameObject };
        return fan;
    }

    // The donor art is hidden, so a clone of another aircraft's equipment must not bring its meshes back.
    private static GameObject Clone(GameObject stock, Transform parent, string name)
    {
        GameObject copy = Object.Instantiate(stock, parent, false);
        copy.name = name;
        foreach (Renderer r in copy.GetComponentsInChildren<Renderer>(true))
            if (!(r is ParticleSystemRenderer)) r.enabled = false;
        foreach (Collider c in copy.GetComponentsInChildren<Collider>(true)) c.enabled = false;
        foreach (Transform t in copy.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = parent.gameObject.layer;
        return copy;
    }

    // ---- feet ----

    // Four of the game's landing gears without wheels. Each stands in a frame whose up is the aircraft's nose, so its spring works along the hull.
    // The game folds that unseen frame; Qv7Systems shows the leg.
    private static LandingGear[] FitFeet(Aircraft aircraft, AeroPart tail, Dictionary<string, Transform> nodes)
    {
        var legs = new List<LandingGear>(aircraft.GetComponentsInChildren<LandingGear>(true));
        if (legs.Count == 0) throw new InvalidOperationException("QV-7 donor has no landing gear.");
        LandingGear pattern = legs.Find(l => l.braked);
        if (pattern == null) pattern = legs[0];
        while (legs.Count < Qv7Domain.Legs.Length) legs.Add(Object.Instantiate(pattern.gameObject, aircraft.transform, false).GetComponent<LandingGear>());
        while (legs.Count > Qv7Domain.Legs.Length)
        {
            Object.DestroyImmediate(legs[legs.Count - 1]);
            legs.RemoveAt(legs.Count - 1);
        }

        Cb43Domain.GearSpec spec = Qv7Domain.Foot;
        Quaternion stand = aircraft.transform.rotation * Quaternion.Euler(90f, 0f, 0f); // its up is the aircraft's forward
        Vector3 up = stand * Vector3.up;
        float mass = Qv7Domain.EmptyMassKg + Qv7Domain.FuelInternalKg;
        float sag = mass * spec.LoadShare * 9.81f / spec.SpringRate;
        for (int i = 0; i < legs.Count; i++)
        {
            LandingGear leg = legs[i];
            string name = "Foot_" + Qv7Domain.Legs[i];
            leg.name = name;
            leg.enabled = true;
            leg.gameObject.SetActive(true);
            // Origin to sole is a length along the hull: the ankle only says where beside it the foot stands.
            Vector3 ankle = aircraft.transform.InverseTransformPoint(nodes["LG_" + Qv7Domain.Legs[i] + "_Pad"].position);
            Vector3 axle = aircraft.transform.TransformPoint(new Vector3(ankle.x, ankle.y, -Qv7Domain.SoleM + spec.WheelRadius));
            Transform basis = Pivot(name + "_Basis", tail.transform, axle, stand);
            // A wheel tears off when its hinge leans more than 10 degrees, and -0.01 reads as 359.99.
            Transform hinge = Pivot(name + "_Hinge", basis, axle, stand);
            hinge.localRotation = Quaternion.identity;
            Transform level = Pivot(name + "_Level", hinge, axle, stand);
            Transform moving = Pivot(name + "_Axle", level, axle, stand);

            foreach (Animator old in leg.GetComponentsInChildren<Animator>(true)) old.enabled = false;
            foreach (Collider old in leg.GetComponentsInChildren<Collider>(true)) old.enabled = false;
            foreach (Renderer old in leg.GetComponentsInChildren<Renderer>(true))
                if (!(old is ParticleSystemRenderer)) old.enabled = false;
            leg.transform.SetParent(level, false);
            leg.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);

            BoxCollider wreck = moving.gameObject.AddComponent<BoxCollider>();
            wreck.size = new Vector3(.4f, .1f, .4f);
            wreck.enabled = false;
            leg.gearCollider = wreck;
            leg.attachedPart = tail;
            leg.unsprung = moving.gameObject;
            leg.axle = moving;
            leg.strutRotationTransform = moving;
            leg.strutRotation = 0f;
            leg.wheels = new[] { Pivot(name + "_Wheel", moving, axle, stand) };
            leg.joints = Array.Empty<LandingGear.IKJoint>();
            leg.movingParts = Array.Empty<GearPart>();
            leg.gearDoors = new List<LandingGear.GearDoor>();
            leg.steering = false;
            leg.braked = true;
            leg.steeringLock = 0f;
            leg.wheelRadius = spec.WheelRadius;
            leg.suspensionTravel = spec.Travel;
            leg.maxCompression = spec.MaxCompression;
            leg.springRate = spec.SpringRate;
            leg.dampingRate = spec.DampingRate;
            leg.contactArea = spec.ContactArea;
            leg.extendedDrag = .15f;

            Transform stop = Pivot(name + "_Stop", level, axle + up * (spec.Travel - spec.WheelRadius - sag), stand);
            leg.bumpStop = stop.gameObject;
            leg.castPoint = stop;
            if (leg.dust != null)
            {
                leg.dust.transform.SetParent(moving, true);
                leg.dust.transform.position = axle - up * spec.WheelRadius;
            }
            leg.gearHinge = hinge;
            leg.hingeBaseAngles = Vector3.zero;
            leg.hingeFoldMotion = Vector3.zero;
            leg.foldDegrees = spec.FoldDegrees;
            leg.foldSpeed = spec.FoldDegrees / Qv7Domain.LegSeconds;
        }
        return legs.ToArray();
    }

    internal static Transform Pivot(string name, Transform parent, Vector3 at, Quaternion turn) => Fs76Template.Pivot(name, parent, at, turn);

    // ---- brain, eyes, equipment ----

    private static void SeatBrain(Aircraft aircraft, AeroPart nose, Dictionary<string, Transform> nodes, Turbofan turbine)
    {
        if (aircraft.pilots.Length == 0) throw new InvalidOperationException("QV-7 donor has no pilot object.");
        Pilot brain = aircraft.pilots[0]; // Pilot.Category.Mechanical: the game's drone picture comes with it
        for (int i = 1; i < aircraft.pilots.Length; i++) aircraft.pilots[i].gameObject.SetActive(false);
        aircraft.pilots = new[] { brain };
        brain.transform.SetParent(Pivot("Brain", nose.transform, nodes["droneBrain"].position, aircraft.transform.rotation), false);
        brain.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        brain.aircraft = aircraft;
        brain.unitPart = nose;

        aircraft.cockpit = nose;
        nodes["CamPoint"].rotation = nodes["HoverCamPoint"].rotation = aircraft.transform.rotation;
        aircraft.cockpitViewPoint = nodes["CamPoint"];
        aircraft.cockpitRenderers = Array.Empty<Renderer>();
        aircraft.exteriorRenderers = Array.Empty<Renderer>();
        global::Cockpit cockpit = aircraft.GetComponentInChildren<global::Cockpit>(true);
        if (cockpit == null) return;
        cockpit.aircraft = aircraft;
        cockpit.joysticks = Array.Empty<global::Cockpit.Joystick>();
        cockpit.throttles = Array.Empty<global::Cockpit.Throttle>();
        cockpit.engineSources = new[] { turbine.gameObject };
    }

    private static void FitSensors(Encyclopedia encyclopedia, Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        Transform root = aircraft.transform;
        AeroPart nose = parts["Fuselage_Nose"], tail = parts["Fuselage_Tail"];
        Transform scanner = Pivot("RadarScanner", nose.transform, nodes["Scanner"].position, root.rotation);
        Transform eye = Pivot("CamForward", nodes["NoseTurret"], nodes["TargetCam"].position, root.rotation); // turns with the seeker

        Radar radar = Cb43Template.EnsureEquipment<Radar>(aircraft, encyclopedia, "QV7");
        foreach (TargetDetector detector in aircraft.GetComponentsInChildren<TargetDetector>(true))
        {
            detector.SetAttachedUnit(aircraft);
            detector.part = nose;
            detector.scanner = scanner;
            detector.rotators = Array.Empty<TargetDetector.Rotator>();
        }
        if (radar != null) aircraft.radar = radar;
        LaserDesignator laser = aircraft.GetComponentInChildren<LaserDesignator>(true);
        if (laser != null)
        {
            laser.unitPart = nose;
            laser.transform.SetParent(scanner, false);
            laser.transform.localPosition = Vector3.zero;
        }
        RadarLocator locator = aircraft.GetComponentInChildren<RadarLocator>(true);
        if (locator != null) locator.essentialParts = new UnitPart[] { parts["Fuselage_Center"], nose };

        TargetCam camera = aircraft.GetComponentInChildren<TargetCam>(true);
        if (camera != null)
        {
            camera.attachedPart = nose;
            camera.currentMount = camera.camMountForward = eye;
            // Looks down past the tail: what is under the feet while it comes down.
            camera.camMountLanding = Pivot("CamLanding", tail.transform, nodes["camMountLanding"].position, root.rotation * Quaternion.Euler(0f, 180f, 0f));
            camera.camMountRear = camera.camMountLanding;
        }

        foreach (Countermeasure counter in aircraft.GetComponentsInChildren<Countermeasure>(true))
        {
            counter.aircraft = aircraft;
            if (!(counter is FlareEjector flares)) continue;
            flares.flareDoors = Array.Empty<FlareEjector.FlareDoor>();
            flares.ejectionPoints = Array.ConvertAll(new[] { "FlareEjector_L", "FlareEjector_R" }, name => new FlareEjector.EjectionPoint
            {
                part = tail,
                transform = Pivot(name + "_Aim", tail.transform, nodes[name].position,
                    Quaternion.LookRotation(root.TransformDirection(new Vector3(name.EndsWith("_R", StringComparison.Ordinal) ? .75f : -.75f, -.5f, -.4f)), root.up)),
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
            lamps.navLights = Array.ConvertAll(Qv7Domain.Corners, corner => Lamp(nodes["NavLight" + corner], parts["Pod" + corner],
                corner.EndsWith("_R", StringComparison.Ordinal) ? new Color(.1f, .9f, .85f) : new Color(1f, .08f, .04f)));
        }

        if (aircraft.groundEquipment == null) return;
        foreach (GameObject prop in aircraft.groundEquipment)
            if (prop != null) prop.SetActive(false);
        aircraft.groundEquipment = Array.Empty<GameObject>();
    }

    internal static NavLights.NavLight Lamp(Transform at, UnitPart part, Color colour)
    {
        var glow = new GameObject(at.name + "_Glow") { layer = at.gameObject.layer };
        glow.transform.SetParent(at, false);
        Light light = glow.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = colour;
        light.intensity = .45f;
        light.range = 1.6f;
        light.shadows = LightShadows.None;
        glow.SetActive(false);
        return new NavLights.NavLight { objects = new[] { glow }, part = part, controlState = NavLights.ControlledState.Auto };
    }
}
