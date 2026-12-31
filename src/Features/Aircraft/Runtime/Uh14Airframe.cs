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

/// <summary>Makes the UH-14 Heron out of the game's UH-90 Ibis: own model and parts, one engine, one rotor with a tail rotor, skids on
/// dampers, sensors, door guns and stores.</summary>
internal static class Uh14Template
{
    internal const string Key = Uh14Domain.JsonKey;

    private static NetworkManagerNuclearOption registeredManager;
    private static Encyclopedia catalogue;

    internal static AircraftDefinition Definition { get; private set; }

    internal static bool Is(Aircraft aircraft) =>
        aircraft != null && aircraft.definition != null && aircraft.definition.jsonKey == Key;

    internal static void Unlist(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null) return;
        AirframePrefabBank.UnlistFromCatalogue(encyclopedia, Key, Definition);
        encyclopedia.weaponMounts.RemoveAll(Uh14Weapons.IsSpecialMount);
    }

    internal static void Register(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null || !MissionProfile.AllowsModule(Uh14Domain.Subsystem) || !Uh14Visuals.HasBundlePrefab) return;
        if (Definition == null || Definition.unitPrefab == null)
        {
            if (!AirframePrefabBank.TryResolveDonor(Uh14Domain.DonorKey, out AircraftDefinition donor)) return;
            Build(encyclopedia, donor);
        }
        if (Definition == null) return;
        catalogue = encyclopedia;

        Uh14Weapons.Register(encyclopedia); // before the aircraft, as in the first build: host and client must count alike
        AirframePrefabBank.RegisterInCatalogue(encyclopedia, Definition, ref registeredManager);
        Debug.Log("[UH14] Registered " + Definition.unitName + " (" + Key + ") from donor " + Uh14Domain.DonorKey + ".");
    }

    internal static void Reset()
    {
        Encyclopedia prevCatalogue = catalogue;
        AircraftDefinition def = Definition;
        if (prevCatalogue != null) prevCatalogue.weaponMounts.RemoveAll(Uh14Weapons.IsSpecialMount);
        AirframePrefabBank.Teardown(ref catalogue, ref def, Key, ref registeredManager);
        Definition = null;
        Uh14Weapons.Reset(prevCatalogue);
        Uh14Visuals.Release();
    }

    private static void Build(Encyclopedia encyclopedia, AircraftDefinition donor)
    {
        GameObject prefab = Object.Instantiate(donor.unitPrefab, AirframePrefabBank.Root, false);
        prefab.name = Key;
        prefab.GetComponent<NetworkIdentity>().PrefabHash = Uh14Domain.PrefabHash;
        Aircraft aircraft = prefab.GetComponent<Aircraft>();
        AircraftDefinition definition = Describe(donor, prefab);
        AircraftParameters parameters = definition.aircraftParameters;
        ((Unit)aircraft).definition = definition;

        Dictionary<string, Transform> nodes = Uh14Visuals.InstallModel(aircraft);
        Dictionary<string, AeroPart> parts = BuildParts(aircraft, nodes);
        AirframeDamage.Standard(aircraft, "Fuselage_Engine"); // before the rotors move in: their blades would count as the engine deck's size
        TurbineEngine engine = FitEngine(aircraft, parts, nodes);
        RotorShaft[] shafts = FitRotor(aircraft, parts, nodes);
        LandingGear[] gear = FitSkids(aircraft, parts);
        FitSensors(encyclopedia, aircraft, parts, nodes);
        Uh14Systems systems = prefab.AddComponent<Uh14Systems>();
        systems.Bind(aircraft, parts, nodes, shafts, gear);
        Uh14Weapons.Fit(encyclopedia, aircraft, parameters, nodes);
        Uh14Cockpit.Fit(aircraft, parameters, parts, nodes, engine);
        Uh14Visuals.Paint(aircraft, parameters, nodes);

        AirframeSound.Give(aircraft, "uh14", rotors: true);
        AirframeEffects.ShowDonorParticles(aircraft);
        AirframeHitboxes.Wire(aircraft);
        prefab.AddComponent<AirframeInternalCollisionFilter>().Configure(aircraft);

        definition.mass = 0f;
        foreach (AeroPart part in parts.Values) definition.mass += part.mass;
        Transform root = aircraft.transform;
        AirframeLights.Refit(aircraft, nodes, root.InverseTransformPoint(nodes["NavLight_Port"].position),
            root.InverseTransformPoint(nodes["NavLight_Tail"].position), root.InverseTransformPoint(nodes["LandingLight_R"].position),
            parts["Fuselage_Nose"].transform);
        AirframeInternals.GroupLods(aircraft, "Blade_", "RotorBlur", "TailRotorBlades", "TailRotorBlur"); // last: it replaces every LOD group
        Definition = definition;
    }

    private static AircraftDefinition Describe(AircraftDefinition donor, GameObject prefab)
    {
        AircraftDefinition d = Object.Instantiate(donor);
        d.name = d.jsonKey = d.WorkshopTag = Key;
        d.unitName = Uh14Domain.UnitName;
        d.code = Uh14Domain.Code;
        d.bogeyName = "Light Utility Helicopter";
        d.description =
            "A light helicopter for everything: eight people in and out through the two big sliding doors, a machine gun in each of them, " +
            "and rocket pods or guided missiles on outriggers when it has to fight. One engine, skids on dampers, no armour worth the name. " +
            "It is cheap, it is patched, and it is always there.";
        d.radarSize = Uh14Domain.RadarSize;
        d.value = Uh14Domain.ValueCredits;
        d.armorTier = Uh14Domain.ArmorTier;
        d.roleIdentity = new RoleIdentity { antiSurface = .4f, antiAir = 0f };
        d.spawnOffset = new Vector3(0f, Uh14Domain.SpawnOffsetY + .03f, 0f);
        d.restRotation = Vector3.zero;
        d.length = Uh14Domain.LengthM;
        d.width = Uh14Domain.WidthM;
        d.height = Uh14Domain.HeightM;
        d.unitPrefab = prefab;
        d.aircraftInfo.emptyWeight = Uh14Domain.EmptyMassKg;
        d.aircraftInfo.maxWeight = Uh14Domain.MaxMassKg;
        d.aircraftInfo.maxSpeed = Uh14Domain.MaxSpeedMs * 3.6f;

        AircraftParameters p = Object.Instantiate(donor.aircraftParameters);
        p.name = Key + "_Parameters";
        p.aircraftName = Uh14Domain.UnitName;
        p.rankRequired = Uh14Domain.RankRequired;
        p.aircraftGLimit = Uh14Domain.GLimit;
        p.maxSpeed = Uh14Domain.MaxSpeedMs;
        p.DefaultFuelLevel = 1f;
        p.takeoffDistance = 0f;
        p.verticalLanding = true;
        d.aircraftParameters = p;
        return d;
    }

    // ---- parts ----

    private static Dictionary<string, AeroPart> BuildParts(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        Transform root = aircraft.transform;
        AeroPart body = aircraft.GetComponent<AeroPart>();
        if (body == null) throw new InvalidOperationException("UH-14 donor has no root part.");
        var cockpit = aircraft.cockpit as AeroPart;
        AeroPart[] donorParts = aircraft.GetComponentsInChildren<AeroPart>(true);
        AudioClip tear = null;
        foreach (AeroPart old in donorParts)
            if (tear == null && old.Joints != null && old.Joints.Length > 0) tear = old.Joints[0].breakSound;

        // The donor's pushers, ramp, doors and rudders go first: they hold on to the parts that follow.
        DestroyAll<CompoundHeloController>(aircraft);
        foreach (DuctedFan fan in aircraft.GetComponentsInChildren<DuctedFan>(true))
            foreach (AudioSource sound in fan.GetComponentsInChildren<AudioSource>(true)) sound.enabled = false;
        DestroyAll<DuctedFan>(aircraft);
        DestroyAll<ControlSurfacePhysics>(aircraft);
        DestroyAll<ControlSurface>(aircraft);
        DestroyAll<CargoRamp>(aircraft);
        DestroyAll<BayDoor>(aircraft);
        DestroyAll<Airbrake>(aircraft);

        var parts = new Dictionary<string, AeroPart>(StringComparer.Ordinal);
        foreach (Cb43Domain.PartSpec spec in Uh14Domain.ExteriorParts)
        {
            Transform art = nodes[spec.Name];
            AeroPart part = spec.ParentName == null ? body : spec.Name == "Fuselage_Cockpit" ? cockpit : null;
            AeroPart stock = part != null ? part : body;
            if (part == null)
            {
                var added = new GameObject(spec.Name) { layer = body.gameObject.layer };
                added.transform.SetParent(parts[spec.ParentName].transform, false); // under the switched-off prefab first: a part that wakes without its aircraft throws
                part = added.AddComponent<AeroPart>();
            }
            part.name = spec.Name;
            if (part != body)
            {
                part.transform.SetParent(parts[spec.ParentName].transform, false);
                part.transform.SetPositionAndRotation(art.position, root.rotation);
            }
            parts.Add(spec.Name, part);

            part.parentUnit = aircraft;
            part.criticalPart = spec.Critical;
            part.mass = part.baseMass = spec.MassKg;
            part.hitPoints = 100f;
            part.integrityThreshold = -50f;
            part.structuralThreshold = part == body ? 0f : spec.Critical ? 10f : 24f;
            part.impactDamage = stock.impactDamage;
            part.hitSound = stock.hitSound;
            part.damageEffects = stock.damageEffects;
            part.disintegrationEffects = stock.disintegrationEffects;
            part.disintegrateObjects = Array.Empty<GameObject>();
            part.centerOfMass = part.transform; // AirframeHitboxes moves it to the middle of the hit shapes
            Cb43Template.ApplyDurability(spec, part, body, spec.Critical ? 1f : .7f);
            FitAero(spec.Name, part, body);
            foreach (Collider old in part.GetComponents<Collider>()) Object.DestroyImmediate(old);
            if (part != body) art.SetParent(part.transform, true);
            part.liftNormal = Pivot(spec.Name + "_Lift", part.transform, part.transform.position, LiftFrame(root, spec.Name));

            float hold = spec.Critical ? 9e5f : 4.5e5f;
            part.Joints = part == body ? Array.Empty<PartJoint>() : new[]
            {
                new PartJoint
                {
                    connectedPart = parts[spec.ParentName], solverIterations = 10, breakForce = hold, breakTorque = hold,
                    anchor = Pivot(spec.Name + "_JointAnchor", part.transform, part.transform.position, root.rotation), breakSound = tear,
                },
            };
        }

        FitTanks(aircraft, parts);
        // The game's own equipment still hangs on the donor's parts; it stays with the hull when they go.
        foreach (AeroPart old in donorParts)
        {
            if (parts.ContainsValue(old)) continue;
            foreach (Collider hull in old.GetComponents<Collider>()) Object.DestroyImmediate(hull);
            Object.DestroyImmediate(old);
        }
        return parts;
    }

    private static void DestroyAll<T>(Aircraft aircraft) where T : Component
    {
        foreach (T old in aircraft.GetComponentsInChildren<T>(true)) Object.DestroyImmediate(old);
    }

    // Lift acts along the frame's up: the fin's points sideways, the stabilizers lean down by twelve degrees.
    private static Quaternion LiftFrame(Transform root, string name)
    {
        if (name == "Fin" || name == "TailBumper") return root.rotation * Quaternion.Euler(0f, 0f, -90f);
        if (name == "Stabilizer_R") return root.rotation * Quaternion.Euler(0f, 0f, -12f);
        if (name == "Stabilizer_L") return root.rotation * Quaternion.Euler(0f, 0f, 12f);
        return root.rotation;
    }

    // Flat plate of the whole aircraft: 1.26 m2, as in the design.
    private static void FitAero(string name, AeroPart part, AeroPart stock)
    {
        (float wing, float drag) = name switch
        {
            "Fuselage_Cabin" => (1.5f, .36f),
            "Fuselage_Cockpit" => (.8f, .20f),
            "Fuselage_Nose" => (.4f, .10f),
            "Fuselage_Engine" => (.4f, .11f),
            "Fuselage_Aft" => (.3f, .05f),
            "Tailboom" => (.8f, .06f),
            "Rotor_Mast" => (0f, .14f),
            "TailRotorHub" => (0f, .04f),
            "Fin" => (2.1f, .02f),
            "TailBumper" => (.4f, .01f),
            "Stabilizer_L" or "Stabilizer_R" => (.8f, .01f),
            "Skid_L" or "Skid_R" => (0f, .06f),
            _ => (0f, .01f),
        };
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
        if (old.Length == 0) throw new InvalidOperationException("UH-14 donor has no fuel tank.");
        string settings = JsonUtility.ToJson(old[0]);
        foreach (Cb43Domain.TankSpec spec in Uh14Domain.FuelTanks)
        {
            AeroPart part = parts[spec.HostPartName];
            foreach (FuelTank stale in part.GetComponents<FuelTank>()) Object.DestroyImmediate(stale);
            FuelTank tank = part.gameObject.AddComponent<FuelTank>();
            JsonUtility.FromJsonOverwrite(settings, tank);
            tank.aircraft = aircraft;
            tank.part = part;
            tank.connectedTanks = Array.Empty<FuelTank>();
            tank.fuelCapacity = tank.fuelMass = spec.CapacityKg;
        }
        foreach (FuelTank tank in old)
            if (tank != null) Object.DestroyImmediate(tank);
        aircraft.GetFuelTanks()?.Clear();
        aircraft.RecalcFuelCapacity();
    }

    // ---- engine and rotor ----

    private static TurbineEngine FitEngine(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        TurbineEngine[] stock = aircraft.GetComponentsInChildren<TurbineEngine>(true);
        if (stock.Length == 0) throw new InvalidOperationException("UH-14 donor has no turbine.");
        AeroPart deck = parts["Fuselage_Engine"];
        for (int i = 1; i < stock.Length; i++)
        {
            foreach (AudioSource sound in stock[i].GetComponentsInChildren<AudioSource>(true)) sound.enabled = false;
            Object.DestroyImmediate(stock[i]);
        }
        TurbineEngine engine = stock[0];
        Transform hot = nodes["IRTransform"];
        engine.transform.SetParent(deck.transform, false);
        engine.transform.SetPositionAndRotation(nodes["Internal_Engine"].position, aircraft.transform.rotation);
        engine.aircraft = aircraft;
        engine.maxPower = engine.altAdjustedMaxPower = Uh14Domain.EnginePowerW;
        engine.maxFuelConsumption = Uh14Domain.FuelMaxKgS;
        engine.IRSourceTransform = hot;
        engine.failureTransform = hot;
        engine.criticalParts = new UnitPart[] { deck };
        engine.powerAltitudeCurve = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, Uh14Domain.HotPowerAt1Km), new Keyframe(4f, .56f), new Keyframe(7f, .28f));

        Transmission gearbox = aircraft.GetComponentInChildren<Transmission>(true);
        if (gearbox == null) throw new InvalidOperationException("UH-14 donor has no gearbox.");
        gearbox.powerSources = new[] { engine.gameObject };
        if (gearbox.transform != aircraft.transform) gearbox.transform.SetParent(deck.transform, false);
        PowerSupply power = aircraft.GetComponent<PowerSupply>();
        if (power != null) power.powerSources = new[] { engine.gameObject };
        return engine;
    }

    // The flight model keeps the donor's coaxial pair, both halves on one axis: their torques cancel, which is what the tail rotor is for.
    // The first turns the way the Heron's rotor does and carries its hub; the second is only felt. Uh14Systems steers with the tail rotor
    // and lets the hull spin once that is gone.
    private static RotorShaft[] FitRotor(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        RotorShaft[] stock = aircraft.GetComponentsInChildren<RotorShaft>(true);
        if (stock.Length < 2) throw new InvalidOperationException("UH-14 donor has no pair of rotors.");
        RotorShaft shown = Array.Find(stock, s => s.turnDirection == RotorShaft.TurnDirection.anticlockwise);
        if (shown == null) shown = stock[0];
        RotorShaft felt = Array.Find(stock, s => s != shown);
        AeroPart mast = parts["Rotor_Mast"];
        Transform root = aircraft.transform, hub = nodes["Rotor_Thrust"];
        float lift = Mathf.Max(shown.liftNumber, felt.liftNumber) * Uh14Domain.LiftScale;
        foreach (RotorShaft shaft in new[] { shown, felt })
        {
            shaft.aircraft = aircraft;
            shaft.unitPart = mast;
            shaft.transmission = aircraft.GetComponentInChildren<Transmission>(true);
            shaft.bladeLength = Uh14Domain.RotorRadiusM;
            shaft.nominalRPM = Uh14Domain.RotorRpm;
            shaft.pitch = 1.12f; // three blades pass 15.2 times a second; the recording has 13.5 beats
            shaft.nominalPower = Uh14Domain.GearboxPowerW * .5f;
            shaft.liftNumber = lift;
            shaft.yawCollective = 0f;
            shaft.rotorHinges = Array.Empty<RotorShaft.RotorHinge>();
            foreach (SwashRotor blade in shaft.rotors ?? Array.Empty<SwashRotor>())
                if (blade != null) blade.aircraft = aircraft;
            foreach (Renderer r in shaft.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
            shaft.transform.SetParent(mast.transform, false);
            shaft.transform.localScale = Vector3.one;
            shaft.transform.SetPositionAndRotation(hub.position, root.rotation * Quaternion.Euler(Uh14Domain.RotorTiltDeg, 0f, 0f));
        }
        // A narrower blade drags less as it lifts less: with the donor's drag the rotor takes more power than the engine has, and runs down.
        shown.dragBase *= Uh14Domain.LiftScale;
        shown.dragExponent *= Uh14Domain.LiftScale;
        // Both halves alike, or the pair would pull to one side.
        felt.collectiveTravel = shown.collectiveTravel;
        felt.collectiveMin = shown.collectiveMin;
        felt.cyclicTravel = shown.cyclicTravel;
        felt.washout = shown.washout;
        felt.stallAngle = shown.stallAngle;
        felt.dragBase = shown.dragBase;
        felt.dragExponent = shown.dragExponent;
        felt.bladeMass = shown.bladeMass;
        felt.flapSpringUp = shown.flapSpringUp;
        felt.flapSpringDown = shown.flapSpringDown;
        felt.flapDamp = shown.flapDamp;
        felt.shaftFriction = shown.shaftFriction;
        felt.maxInputRate = shown.maxInputRate;
        foreach (AudioSource sound in felt.GetComponentsInChildren<AudioSource>(true)) sound.volume = 0f;

        if (shown.hubRotator == null) throw new InvalidOperationException("UH-14 donor's rotor has nothing that turns.");
        shown.hubRotator.localScale = Vector3.one;
        nodes["Rotor_Shaft"].SetParent(shown.hubRotator, true);

        HeloControlsFilter filter = aircraft.GetComponentInChildren<HeloControlsFilter>(true);
        if (filter != null)
        {
            filter.tailRotor = null;
            filter.rotorShaft = shown;
            if (filter.heloFlyByWire != null)
            {
                filter.heloFlyByWire.Enabled = true;
                filter.heloFlyByWire.gLimit = Uh14Domain.GLimit;
                filter.heloFlyByWire.maxAngularVel = new Vector3(.8f, .9f, 1.3f); // light, and without much between stick and rotor
            }
        }
        AutopilotHelo pilot = aircraft.GetComponentInChildren<AutopilotHelo>(true);
        if (pilot != null)
        {
            pilot.compoundHelo = false;
            pilot.tailRotor = null;
            pilot.rotorShafts = new[] { shown, felt };
        }

        Downwash wash = aircraft.GetComponentInChildren<Downwash>(true);
        if (wash != null)
        {
            // On the hull, not on the shaft: a rotor torn off is destroyed, and the game goes on asking where it blows.
            Transform cast = Pivot("DownwashCast", wash.transform, hub.position, shown.transform.rotation * Quaternion.Euler(-90f, 0f, 0f));
            wash.downwashSources = new[]
            {
                new Downwash.DownwashSource { thrustSourceObject = shown.gameObject, castTransform = cast, maxThrust = Uh14Domain.MaxMassKg * 9.81f * .8f },
            };
        }
        return new[] { shown, felt };
    }

    // ---- skids ----

    // The game's gear knows wheels only: four small ones stand where the shoes touch the ground. Uh14Systems keeps their brakes on, and
    // turns the legs of the skids by what the wheels give way.
    private static LandingGear[] FitSkids(Aircraft aircraft, Dictionary<string, AeroPart> parts)
    {
        var legs = new List<LandingGear>(4);
        foreach (LandingGear stock in aircraft.GetComponentsInChildren<LandingGear>(true))
        {
            if (legs.Count < 4) legs.Add(stock);
            else Object.DestroyImmediate(stock.gameObject);
        }
        if (legs.Count == 0) throw new InvalidOperationException("UH-14 donor has no landing gear.");
        while (legs.Count < 4)
        {
            GameObject copy = Object.Instantiate(legs[legs.Count - 1].gameObject, aircraft.transform, false);
            legs.Add(copy.GetComponent<LandingGear>());
        }

        const float radius = .06f, travel = .26f;
        Transform root = aircraft.transform;
        float sag = (Uh14Domain.EmptyMassKg + Uh14Domain.FuelInternalKg) * 9.81f / (4f * Uh14Domain.SkidSpringN);
        for (int i = 0; i < 4; i++)
        {
            bool front = i < 2;
            float side = i % 2 == 0 ? -1f : 1f;
            AeroPart host = parts["Fuselage_Cabin"];
            LandingGear leg = legs[i];
            leg.name = "Skid_" + (front ? "Front" : "Rear") + (side < 0f ? "_L" : "_R");
            Vector3 axle = root.TransformPoint(new Vector3(side * Uh14Domain.SkidContactHalfM,
                radius - Uh14Domain.SpawnOffsetY, front ? Uh14Domain.SkidContactFrontM : Uh14Domain.SkidContactRearM));
            foreach (Animator old in leg.GetComponentsInChildren<Animator>(true)) old.enabled = false;
            foreach (Collider old in leg.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(old);
            foreach (Renderer old in leg.GetComponentsInChildren<Renderer>(true)) old.enabled = false;

            Transform hinge = Pivot(leg.name + "_Hinge", Pivot(leg.name + "_Mount", host.transform, axle, root.rotation), axle, root.rotation);
            leg.transform.SetParent(hinge, false);
            leg.transform.localScale = Vector3.one;
            leg.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            Transform stop = Pivot(leg.name + "_Stop", hinge, axle + root.up * (travel - radius - sag), root.rotation);
            Transform moving = Pivot(leg.name + "_Shoe", hinge, axle, root.rotation);
            Transform wheel = Pivot(leg.name + "_Spin", Pivot(leg.name + "_Axle", moving, axle, root.rotation), axle, root.rotation);
            BoxCollider wreck = moving.gameObject.AddComponent<BoxCollider>();
            wreck.size = new Vector3(.12f, 2f * radius, .5f);
            wreck.enabled = false;

            leg.aircraft = aircraft;
            leg.attachedPart = host;
            leg.gearHinge = hinge;
            leg.bumpStop = stop.gameObject;
            leg.castPoint = stop;
            leg.unsprung = moving.gameObject;
            leg.axle = leg.strutRotationTransform = wheel.parent;
            leg.strutRotation = 0f;
            leg.wheels = new[] { wheel };
            leg.wheelRadius = radius;
            leg.suspensionTravel = travel;
            leg.maxCompression = sag + Uh14Domain.SkidTravelM;
            leg.springRate = Uh14Domain.SkidSpringN;
            leg.dampingRate = Uh14Domain.SkidDampN;
            leg.gearCollider = wreck;
            leg.steering = false;
            leg.steeringLock = leg.steeringSpeed = 0f;
            leg.braked = true;
            leg.differentialBrakeFactor = side;
            leg.hingeFoldMotion = Vector3.zero;
            leg.foldDegrees = 0f;
            leg.foldSpeed = 90f;
            leg.extendedDrag = .02f;
            leg.joints = Array.Empty<LandingGear.IKJoint>();
            leg.movingParts = Array.Empty<GearPart>();
            leg.gearDoors = new List<LandingGear.GearDoor>();
            if (leg.dust != null)
            {
                leg.dust.transform.SetParent(moving, false);
                leg.dust.transform.localPosition = Vector3.down * radius;
                if (leg.dust.TryGetComponent(out ParticleSystemRenderer dust)) dust.enabled = true;
            }
        }
        return legs.ToArray();
    }

    private static Transform Pivot(string name, Transform parent, Vector3 at, Quaternion turn) => Fs76Template.Pivot(name, parent, at, turn);

    // ---- sensors ----

    private static void FitSensors(Encyclopedia encyclopedia, Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        Transform root = aircraft.transform;
        AeroPart nose = parts["Fuselage_Nose"], tail = parts["Tailboom"];
        Transform eye = Pivot("CamForward", nose.transform, nodes["CamPoint_Flir"].position, root.rotation);
        Transform scan = Pivot("Scanner", nose.transform, nodes["CamPoint_Flir"].position, root.rotation);
        foreach (TargetDetector detector in aircraft.GetComponentsInChildren<TargetDetector>(true))
        {
            detector.SetAttachedUnit(aircraft);
            detector.part = nose;
            detector.scanner = scan;
            detector.rotators = Array.Empty<TargetDetector.Rotator>();
        }
        LaserDesignator laser = Cb43Template.EnsureEquipment<LaserDesignator>(aircraft, encyclopedia, "UH14");
        if (laser != null)
        {
            laser.unitPart = nose;
            laser.aircraft = aircraft;
            laser.transform.SetParent(eye, false);
            laser.transform.localPosition = Vector3.zero;
        }
        TargetCam camera = aircraft.GetComponentInChildren<TargetCam>(true);
        if (camera != null)
        {
            camera.attachedPart = nose;
            camera.currentMount = camera.camMountForward = eye;
            camera.camMountLanding = Pivot("CamLanding", nose.transform, nodes["CamPoint_Landing"].position, root.rotation * Quaternion.Euler(70f, 0f, 0f));
            camera.camMountRear = Pivot("CamRear", tail.transform, nodes["CamPoint_Rear"].position, root.rotation);
        }

        foreach (Countermeasure counter in aircraft.GetComponentsInChildren<Countermeasure>(true))
        {
            counter.aircraft = aircraft;
            if (!(counter is FlareEjector flares)) continue;
            flares.flareDoors = Array.Empty<FlareEjector.FlareDoor>();
            var points = new List<FlareEjector.EjectionPoint>(2);
            foreach (string side in new[] { "_L", "_R" })
                points.Add(new FlareEjector.EjectionPoint
                {
                    part = tail,
                    transform = Pivot("Flare" + side, tail.transform, nodes["FlareEjector" + side].position,
                        Quaternion.LookRotation(root.TransformDirection(new Vector3(side == "_L" ? -.8f : .8f, -.45f, -.4f)), root.up)),
                });
            flares.ejectionPoints = points.ToArray();
        }
        foreach (GameObject prop in aircraft.groundEquipment)
            if (prop != null) prop.SetActive(false);
        aircraft.groundEquipment = Array.Empty<GameObject>();
    }
}
