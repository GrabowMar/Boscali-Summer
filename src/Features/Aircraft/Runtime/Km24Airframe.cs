using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using NuclearOption.Networking;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>Makes the KM-24 Kaiman out of the game's SAH-46 Chicane: own model and parts, the stock rotor and engines at our size, a tail
/// rotor of our own in place of the ducted fan, a nose leg in place of the tail wheel, gun, stores and a bay for eight.</summary>
internal static class Km24Template
{
    internal const string Key = Km24Domain.JsonKey;
    private const float GearSeconds = 6f;

    private static NetworkManagerNuclearOption registeredManager;
    private static Encyclopedia catalogue;

    internal static AircraftDefinition Definition { get; private set; }

    internal static void Unlist(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null) return;
        AirframePrefabBank.UnlistFromCatalogue(encyclopedia, Key, Definition);
        encyclopedia.weaponMounts.RemoveAll(Km24Weapons.IsSpecialMount);
    }

    internal static void Register(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null || !MissionProfile.AllowsModule(Km24Domain.Subsystem) || !Km24Visuals.HasBundlePrefab) return;
        if (Definition == null || Definition.unitPrefab == null)
        {
            if (!AirframePrefabBank.TryResolveDonor(Km24Domain.DonorKey, out AircraftDefinition donor)) return;
            Build(encyclopedia, donor);
        }
        if (Definition == null) return;
        catalogue = encyclopedia;

        Km24Weapons.Register(encyclopedia); // before the aircraft, as in the first build: host and client must count alike
        AirframePrefabBank.RegisterInCatalogue(encyclopedia, Definition, ref registeredManager);
        Debug.Log("[KM24] Registered " + Definition.unitName + " (" + Key + ") from donor " + Km24Domain.DonorKey + ".");
    }

    internal static void Reset()
    {
        Encyclopedia prevCatalogue = catalogue;
        AircraftDefinition def = Definition;
        if (prevCatalogue != null) prevCatalogue.weaponMounts.RemoveAll(Km24Weapons.IsSpecialMount);
        AirframePrefabBank.Teardown(ref catalogue, ref def, Key, ref registeredManager);
        Definition = null;
        Km24Weapons.Reset(prevCatalogue);
        Km24Visuals.Release();
    }

    private static void Build(Encyclopedia encyclopedia, AircraftDefinition donor)
    {
        if (!AirframePrefabBank.TryCloneDonor(donor, Key, Km24Domain.PrefabHash,
                out GameObject prefab, out AircraftDefinition definition, out AircraftParameters parameters, out Aircraft aircraft)) return;
        Describe(definition, parameters);

        Dictionary<string, Transform> nodes = Km24Visuals.InstallModel(aircraft);
        RemoveDonorGuns(aircraft);
        Dictionary<string, AeroPart> parts = BuildParts(aircraft, nodes);
        AirframeDamage.Standard(aircraft, "Engine_Deck"); // before the rotor moves onto the deck: its blades would count as the deck's size
        Km24Systems systems = prefab.AddComponent<Km24Systems>();
        TurbineEngine[] engines = FitEngines(aircraft, parts, nodes);
        RotorShaft shaft = FitRotor(aircraft, donor, parts, nodes);
        FitControls(aircraft, shaft);
        LandingGear nose = FitGear(aircraft, parts, nodes);
        FitSensors(encyclopedia, aircraft, parts, nodes);
        systems.Bind(aircraft, parts, nodes, shaft);
        Km24Weapons.Fit(encyclopedia, aircraft, parameters, nodes, systems);
        Km24Cockpit.Fit(aircraft, parameters, parts, nodes, engines, systems);
        Km24Visuals.Paint(aircraft, parameters, nodes);

        Transform root = aircraft.transform;
        AirframeLights.Refit(aircraft, nodes, root.InverseTransformPoint(nodes["NavLight_Port"].position),
            root.InverseTransformPoint(nodes["NavLight_Tail"].position), root.InverseTransformPoint(nodes["LandingLight"].position), nose.gearHinge);
        AirframeEffects.ShowDonorParticles(aircraft);
        AirframeHitboxes.Wire(aircraft);
        prefab.AddComponent<AirframeInternalCollisionFilter>().Configure(aircraft);

        definition.mass = 0f;
        foreach (AeroPart part in parts.Values) definition.mass += part.mass;
        AirframeInternals.GroupLods(aircraft, "Blade_", "RotorBlur_"); // last but for the sound: it replaces every LOD group
        AirframeSound.Give(aircraft, "km24", rotors: true);
        // Five blades at 247 rpm pass 20.6 times a second; the recording has 20.1 beats.
        shaft.pitch = 1.025f;
        Definition = definition;
    }

    private static void Describe(AircraftDefinition d, AircraftParameters p)
    {
        d.unitName = Km24Domain.UnitName;
        d.code = Km24Domain.Code;
        d.bogeyName = "Heavy Assault Helicopter";
        d.description =
            "An armoured helicopter that brings its own infantry. The gunner sits low in the nose behind a four-barrel 12.7 mm gun, the pilot " +
            "above and behind, and eight soldiers ride in the bay between the engines and the wheels. Stub wings carry rockets, missiles and, " +
            "at speed, a quarter of the weight. Heavy, loud and hard to kill.";
        d.radarSize = Km24Domain.RadarSize;
        d.value = Km24Domain.ValueCredits;
        d.armorTier = Km24Domain.ArmorTier;
        d.roleIdentity = new RoleIdentity { antiSurface = .85f, antiAir = .15f };
        d.spawnOffset = new Vector3(0f, Km24Domain.SpawnOffsetY + .03f, 0f);
        d.restRotation = Vector3.zero;
        d.length = Km24Domain.LengthM;
        d.width = Km24Domain.SpanM;
        d.height = Km24Domain.HeightM;
        d.aircraftInfo.emptyWeight = Km24Domain.EmptyMassKg;
        d.aircraftInfo.maxWeight = Km24Domain.MaxMassKg;
        d.aircraftInfo.maxSpeed = Km24Domain.MaxSpeedMs * 3.6f;

        p.aircraftName = Km24Domain.UnitName;
        p.aircraftGLimit = Km24Domain.GLimit;
        p.maxSpeed = Km24Domain.MaxSpeedMs;
        p.DefaultFuelLevel = Km24Domain.DefaultFuelLevel;
        p.verticalLanding = true;
    }

    // ---- parts ----

    // The Chicane's chin gun is built into its hardpoint and would go on firing from an empty nose.
    private static void RemoveDonorGuns(Aircraft aircraft)
    {
        foreach (Turret turret in aircraft.GetComponentsInChildren<Turret>(true)) Remove(turret);
        foreach (Weapon weapon in aircraft.GetComponentsInChildren<Weapon>(true)) Remove(weapon);

        void Remove(Component gun)
        {
            if (gun == null) return;
            bool shared = gun.GetComponentInChildren<UnitPart>(true) != null; // it sits on or above a part of the airframe: only the gun goes
            Object.DestroyImmediate(shared ? gun : (Object)gun.gameObject);
        }
    }

    private static Dictionary<string, AeroPart> BuildParts(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        Transform root = aircraft.transform;
        AeroPart body = aircraft.GetComponent<AeroPart>();
        var cockpit = aircraft.cockpit as AeroPart;
        if (body == null || cockpit == null || cockpit == body) throw new InvalidOperationException("KM-24 donor has no cockpit part of its own.");
        AeroPart[] donorParts = aircraft.GetComponentsInChildren<AeroPart>(true);
        AeroPart Donor(string name)
        {
            AeroPart found = Array.Find(donorParts, p => p.name == name);
            return found != null ? found : body;
        }
        AeroPart wing = Donor("wing_L"), engine = Donor("engine_L"), surface = Donor("elevator_L");
        AudioClip tear = null;
        foreach (AeroPart old in donorParts)
            if (tear == null && old.Joints != null && old.Joints.Length > 0) tear = old.Joints[0].breakSound;

        // The donor's fan in the tail, its doors, canopies' surfaces and elevators go first: they hold on to parts that follow.
        DestroyAll<DuctedFan>(aircraft);
        DestroyAll<BayDoor>(aircraft);
        DestroyAll<ControlSurface>(aircraft);

        var parts = new Dictionary<string, AeroPart>(StringComparer.Ordinal);
        foreach (Cb43Domain.PartSpec spec in Km24Domain.ExteriorParts)
        {
            Transform art = nodes[spec.Name];
            bool plane = IsPlane(spec.Name);
            AeroPart part = spec.Name == "Fuselage_Cabin" ? body : spec.Name == "Fuselage_Cockpit" ? cockpit : null;
            AeroPart stock = part != null ? part
                : spec.Name.StartsWith("StubWing", StringComparison.Ordinal) ? wing
                : spec.Name == "Engine_Deck" ? engine
                : plane ? surface : body;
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
                art.SetParent(part.transform, true);
            }
            parts.Add(spec.Name, part);

            part.parentUnit = aircraft;
            part.criticalPart = spec.Critical;
            part.mass = part.baseMass = spec.MassKg;
            part.hitPoints = 100f;
            part.integrityThreshold = -50f;
            part.structuralThreshold = 0f; // no part falls off while it still has hit points
            part.impactDamage = stock.impactDamage;
            part.hitSound = stock.hitSound;
            part.damageEffects = stock.damageEffects;
            part.disintegrationEffects = stock.disintegrationEffects;
            part.disintegrateObjects = Array.Empty<GameObject>();
            part.centerOfMass = part.transform; // AirframeHitboxes moves it to the middle of the hit shapes
            Cb43Template.ApplyDurability(spec, part, body, plane ? .7f : spec.Critical ? 1.25f : .95f);
            foreach (Collider old in part.GetComponents<Collider>()) Object.DestroyImmediate(old);

            (float area, float drag) = Km24Domain.Aero(spec.Name);
            part.SetWingArea(area);
            part.dragArea = drag;
            part.streamlining = stock.streamlining;
            part.wingEffectiveness = 1f;
            part.airflowChanneling = 0f;
            part.centerOfLift = Vector3.zero;
            part.airfoil = stock.airfoil;
            // Lift acts along the frame's up: the fin lifts sideways, and the stub wings are set nose-up on the hull, so that they carry at speed.
            Quaternion frame = spec.Name == "TailFin" ? Quaternion.LookRotation(root.forward, root.right)
                : spec.Name.StartsWith("StubWing", StringComparison.Ordinal) ? root.rotation * Quaternion.Euler(-Km24Domain.WingIncidenceDeg, 0f, 0f)
                : root.rotation;
            part.liftNormal = Pivot(spec.Name + "_Lift", part.transform, part.transform.position, frame);

            part.Joints = part == body ? Array.Empty<PartJoint>() : new[]
            {
                new PartJoint
                {
                    connectedPart = parts[spec.ParentName], solverIterations = 12,
                    breakForce = spec.Critical ? 3.5e6f : 1.6e6f, breakTorque = spec.Critical ? 3.5e6f : 1.6e6f,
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

    private static bool IsPlane(string name) =>
        name.StartsWith("HStab", StringComparison.Ordinal) || name == "TailFin" || name.StartsWith("WingtipPod", StringComparison.Ordinal);

    private static void DestroyAll<T>(Aircraft aircraft) where T : Component
    {
        foreach (T old in aircraft.GetComponentsInChildren<T>(true)) Object.DestroyImmediate(old);
    }

    private static void FitTanks(Aircraft aircraft, Dictionary<string, AeroPart> parts)
    {
        FuelTank[] old = aircraft.GetComponentsInChildren<FuelTank>(true);
        string settings = JsonUtility.ToJson(old[0]);
        foreach (FuelTank tank in old) Object.DestroyImmediate(tank);
        foreach (Cb43Domain.TankSpec spec in Km24Domain.FuelTanks)
        {
            AeroPart part = parts[spec.HostPartName];
            FuelTank tank = part.gameObject.AddComponent<FuelTank>();
            JsonUtility.FromJsonOverwrite(settings, tank);
            tank.aircraft = aircraft;
            tank.part = part;
            tank.connectedTanks = Array.Empty<FuelTank>();
            tank.fuelCapacity = tank.fuelMass = spec.CapacityKg;
        }
        aircraft.GetFuelTanks()?.Clear();
        aircraft.RecalcFuelCapacity();
    }

    // ---- engines and rotor ----

    private static TurbineEngine[] FitEngines(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        AeroPart deck = parts["Engine_Deck"];
        TurbineEngine[] engines = aircraft.GetComponentsInChildren<TurbineEngine>(true);
        if (engines.Length != Km24Domain.EngineCount) throw new InvalidOperationException("KM-24 needs a donor with two turbine engines, not " + engines.Length + ".");
        Array.Sort(engines, (a, b) => string.CompareOrdinal(a.name, b.name)); // left first
        for (int i = 0; i < engines.Length; i++)
        {
            string side = i == 0 ? "_L" : "_R";
            TurbineEngine engine = engines[i];
            Transform hot = nodes["IRTransform" + side];
            engine.transform.SetParent(deck.transform, false);
            engine.transform.SetPositionAndRotation(hot.position, aircraft.transform.rotation);
            engine.aircraft = aircraft;
            engine.maxPower = Km24Domain.EngineMaxWatts; // watts
            engine.altAdjustedMaxPower = engine.maxPower;
            engine.maxFuelConsumption = Km24Domain.FuelMaxKgS;
            engine.IRSourceTransform = hot;
            engine.failureTransform = hot;
            engine.criticalParts = new UnitPart[] { deck };
        }
        // The hot air over the donor's exhausts, over ours.
        foreach (ParticleSystem haze in aircraft.GetComponentsInChildren<ParticleSystem>(true))
        {
            if (!haze.name.StartsWith("HeatBlur_", StringComparison.Ordinal)) continue;
            Transform mouth = nodes["Exhaust" + haze.name.Substring("HeatBlur".Length)];
            haze.transform.SetParent(mouth, false);
            haze.transform.SetPositionAndRotation(mouth.position, aircraft.transform.rotation);
            if (haze.TryGetComponent(out ParticleSystemRenderer shown)) shown.enabled = true;
        }
        return engines;
    }

    private static RotorShaft FitRotor(Aircraft aircraft, AircraftDefinition donor, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        AeroPart deck = parts["Engine_Deck"];
        RotorShaft shaft = aircraft.GetComponentInChildren<RotorShaft>(true);
        Transmission gearbox = aircraft.GetComponentInChildren<Transmission>(true);
        if (shaft == null || gearbox == null) throw new InvalidOperationException("KM-24 donor has no rotor or no gearbox.");
        gearbox.powerSources = Array.ConvertAll(aircraft.GetComponentsInChildren<TurbineEngine>(true), e => e.gameObject);

        float donorTip = shaft.nominalRPM * Mathf.PI / 30f * shaft.bladeLength;
        float lift = Km24Domain.LiftScale(donor.mass, donorTip);
        Debug.Log("[KM24] Donor rotor: lift " + shaft.liftNumber + ", radius " + shaft.bladeLength + ", rpm " + shaft.nominalRPM + ", power " +
                  shaft.nominalPower + " W, turns " + shaft.turnDirection + ", aircraft " + donor.mass + " kg; our lift factor " + lift + ".");
        shaft.aircraft = aircraft;
        shaft.unitPart = deck;
        shaft.transmission = gearbox;
        // The game sets the swash plate's lead without asking which way the rotor turns: turned round, it takes the other sign.
        if (shaft.turnDirection != RotorShaft.TurnDirection.clockwise) shaft.phaseLag = -shaft.phaseLag;
        shaft.turnDirection = RotorShaft.TurnDirection.clockwise;
        // The game measures a blade from its hinge, which stands out from the mast: the whole radius would reach into the tail.
        float hinge = shaft.rotors[0].GetDistanceFromAxis();
        shaft.bladeLength = Km24Domain.RotorRadiusM - hinge;
        shaft.flapSpringDown = Km24Domain.DroopSpringNmPerRad;
        shaft.nominalRPM = Km24Domain.RotorRpm;
        shaft.nominalPower = Km24Domain.MainRotorMaxWatts;
        shaft.torqueLimit = Mathf.Max(shaft.torqueLimit, 2f * Km24Domain.MainRotorMaxWatts / (Km24Domain.RotorRpm * Mathf.PI / 30f));
        shaft.liftNumber *= lift * Km24Domain.HingeLift(hinge);
        shaft.yawCollective = 0f;
        shaft.rotorHinges = Array.Empty<RotorShaft.RotorHinge>();
        foreach (SwashRotor blade in shaft.rotors) blade.aircraft = aircraft;

        // The mast leans ahead and to starboard; the head and its blades turn with the game's hub.
        Transform head = nodes["Rotor_Main"];
        Vector3 mast = Quaternion.Euler(Km24Domain.MastLeanDeg, 0f, -Km24Domain.MastLeanDeg) * Vector3.up;
        shaft.transform.SetParent(deck.transform, false);
        shaft.transform.localScale = Vector3.one;
        shaft.transform.SetPositionAndRotation(head.position, aircraft.transform.rotation * Quaternion.FromToRotation(Vector3.up, mast));
        shaft.hubRotator.localScale = Vector3.one;
        // The donor's blades hinge below its hub; ours go up to the plane of the model's, as far from the deck as they look.
        float sunk = shaft.transform.InverseTransformPoint(shaft.rotors[0].hinge.position).y;
        shaft.transform.position -= shaft.transform.up * sunk;
        head.SetParent(shaft.hubRotator, true);

        Downwash wash = aircraft.GetComponentInChildren<Downwash>(true);
        if (wash != null)
        {
            // On the hull, not on the shaft: a rotor torn off is destroyed, and the game goes on asking where it blows.
            Transform cast = Pivot("DownwashCast", wash.transform, head.position, shaft.transform.rotation * Quaternion.Euler(-90f, 0f, 0f));
            wash.downwashSources = new[]
            {
                new Downwash.DownwashSource { thrustSourceObject = shaft.gameObject, castTransform = cast, maxThrust = Km24Domain.MaxMassKg * 9.81f },
            };
            foreach (Transform dust in new[] { wash.transform, wash.dustTransform, wash.waterSprayTransform })
                if (dust != null)
                    foreach (ParticleSystemRenderer spray in dust.GetComponentsInChildren<ParticleSystemRenderer>(true)) spray.enabled = true;
        }
        return shaft;
    }

    // The fan in the donor's tail is gone: the game's filter and autopilot pass over a missing tail rotor, and Km24Systems pushes the tail.
    private static void FitControls(Aircraft aircraft, RotorShaft shaft)
    {
        HeloControlsFilter filter = aircraft.GetComponentInChildren<HeloControlsFilter>(true);
        if (filter != null)
        {
            filter.tailRotor = null;
            filter.rotorShaft = shaft;
            HeloControlsFilter.HeloFlyByWire wire = filter.heloFlyByWire;
            if (wire != null)
            {
                wire.Enabled = true;
                wire.gLimit = Km24Domain.GLimit;
                // Pitch and roll keep the donor's tuning at the pace of a heavier machine, the pitch damped a quarter harder and trimmed three
                // quarters faster for the longer rotor, so that the nose stops where the stick lets go; the yaw figures are the CH-56's,
                // which pushes its tail round in the same way.
                Vector3 rate = wire.maxAngularVel, direct = wire.directControlFactor, p = wire.pFactor, d = wire.dFactor;
                wire.maxAngularVel = new Vector3(Mathf.Min(rate.x, .7f), .7f, Mathf.Min(rate.z, 1f));
                wire.directControlFactor = new Vector3(direct.x * 1.25f, 3f, direct.z);
                wire.pFactor = new Vector3(p.x * 1.75f, .8f, p.z);
                wire.dFactor = new Vector3(d.x, .02f, d.z);
                wire.yawWeathervaneStrength = .45f;
                wire.yawWeathervaneMinSpeed = 30f;
                wire.yawWeathervaneMaxSpeed = 65f;
            }
        }
        AutopilotHelo autopilot = aircraft.GetComponentInChildren<AutopilotHelo>(true);
        if (autopilot == null) return;
        autopilot.tailRotor = null;
        autopilot.rotorShafts = new[] { shaft };
    }

    // ---- gear ----

    private static LandingGear FitGear(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        Transform root = aircraft.transform;
        LandingGear nose = null;
        var main = new LandingGear[2];
        foreach (LandingGear leg in aircraft.GetComponentsInChildren<LandingGear>(true))
        {
            Vector3 at = root.InverseTransformPoint(leg.axle != null ? leg.axle.position : leg.transform.position);
            if (Mathf.Abs(at.x) < .3f) nose = leg; // the donor's tail wheel, ours goes under the nose
            else main[at.x < 0f ? 0 : 1] = leg;
        }
        if (nose == null || main[0] == null || main[1] == null) throw new InvalidOperationException("KM-24 donor has no three legs, one of them on the centre line.");
        float mass = Km24Domain.EmptyMassKg + Km24Domain.FuelInternalKg * Km24Domain.DefaultFuelLevel;

        for (int i = 0; i < 2; i++)
        {
            string side = i == 0 ? "_L" : "_R", name = i == 0 ? "LG_Left" : "LG_Right";
            float mirror = i == 0 ? -1f : 1f; // a turn about a mirrored pin keeps its sign when the pin's other two figures change theirs
            LandingGear leg = main[i];
            leg.steering = false;
            leg.braked = true;
            leg.differentialBrakeFactor = mirror;
            var pin = new Vector3(Km24Domain.MainPin[0], mirror * Km24Domain.MainPin[1], mirror * Km24Domain.MainPin[2]);
            FitLeg(aircraft, leg, parts["Sponson" + side], nodes[name + "_Strut"], nodes[name + "_Wheel"], null,
                root.rotation * Quaternion.FromToRotation(Vector3.right, pin), Km24Domain.MainGear, .26f, mass);
            leg.extendedDrag = .20f;
            AddDoor(leg, nodes["GearDoor" + side], 94f * mirror);
        }
        nose.steering = true;
        nose.braked = false;
        FitLeg(aircraft, nose, parts["Fuselage_Cockpit"], nodes["LG_Front_Strut"], nodes["LG_Front_Wheels"], nodes["LG_Front_Piston"],
            root.rotation, Km24Domain.NoseGear, .42f, mass);
        nose.extendedDrag = .10f;
        AddDoor(nose, nodes["LG_Front_Door_L"], 96f);
        AddDoor(nose, nodes["LG_Front_Door_R"], -96f);
        float wheelbase = root.InverseTransformVector(nodes["LG_Front_Wheels"].position - nodes["LG_Right_Wheel"].position).z;
        nose.gameObject.AddComponent<Cb43NoseSteerLimiter>().Bind(nose, wheelbase);
        return nose;
    }

    // As Vx77Template.FitLeg, for a leg on any pin with one wheel body: the game folds a leg by a positive turn about the basis's right axis.
    private static void FitLeg(Aircraft aircraft, LandingGear leg, AeroPart host, Transform art, Transform wheel, Transform slide,
        Quaternion basisTurn, Cb43Domain.GearSpec spec, float width, float mass)
    {
        Transform root = aircraft.transform;
        Vector3 axle = wheel.position;
        Transform basis = Pivot(art.name + "_Basis", host.transform, art.position, basisTurn);
        // A wheel tears off when its hinge leans more than 10 degrees, and -0.01 reads as 359.99.
        Transform hinge = Pivot(art.name + "_Hinge", basis, art.position, basis.rotation);
        hinge.localRotation = Quaternion.identity;
        Transform level = Pivot(art.name + "_Level", hinge, art.position, root.rotation);
        art.SetParent(hinge, true);
        Transform moving = Pivot(art.name + "_Axle", level, axle, root.rotation);
        wheel.SetParent(moving, true);
        if (slide != null) slide.SetParent(moving, true);

        foreach (Animator old in leg.GetComponentsInChildren<Animator>(true)) old.enabled = false;
        foreach (Collider old in leg.GetComponentsInChildren<Collider>(true)) old.enabled = false;
        leg.transform.SetParent(level, false);
        leg.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);

        BoxCollider wreck = moving.gameObject.AddComponent<BoxCollider>();
        wreck.size = new Vector3(width, 2f * spec.WheelRadius, 2f * spec.WheelRadius);
        wreck.enabled = false;
        leg.aircraft = aircraft;
        leg.gearCollider = wreck;
        leg.attachedPart = host;
        leg.unsprung = moving.gameObject;
        leg.axle = moving;
        leg.strutRotationTransform = moving;
        leg.strutRotation = 0f;
        leg.wheels = new[] { wheel };
        leg.joints = Array.Empty<LandingGear.IKJoint>();
        leg.movingParts = Array.Empty<GearPart>();
        leg.gearDoors = new List<LandingGear.GearDoor>();
        leg.wheelRadius = spec.WheelRadius;
        leg.suspensionTravel = spec.Travel;
        leg.maxCompression = spec.MaxCompression;
        leg.springRate = spec.SpringRate;
        leg.dampingRate = spec.DampingRate;
        leg.contactArea = spec.ContactArea;
        leg.steeringSpeed = 60f;
        leg.steeringLock = 0f; // Cb43NoseSteerLimiter opens the nose leg's by speed

        float sag = mass * spec.LoadShare * 9.81f / spec.SpringRate;
        Transform stop = Pivot(art.name + "_Stop", level, axle + root.up * (spec.Travel - spec.WheelRadius - sag), root.rotation);
        leg.bumpStop = stop.gameObject;
        leg.castPoint = stop;
        if (leg.dust != null)
        {
            leg.dust.transform.SetParent(moving, true);
            leg.dust.transform.position = axle - root.up * spec.WheelRadius;
            if (leg.dust.TryGetComponent(out ParticleSystemRenderer dust)) dust.enabled = true;
        }

        leg.gearHinge = hinge;
        leg.hingeBaseAngles = Vector3.zero;
        leg.hingeFoldMotion = Vector3.zero;
        leg.foldDegrees = spec.FoldDegrees;
        leg.foldSpeed = leg.foldDegrees / GearSeconds;
    }

    // The model shows the doors open; `shut` turns one about the aircraft's length until it is closed.
    private static void AddDoor(LandingGear leg, Transform door, float shut)
    {
        door.SetParent(Pivot(door.name + "_Frame", door.parent, door.position, door.rotation), true);
        leg.gearDoors.Add(new LandingGear.GearDoor { transform = door, closedAngle = new Vector3(0f, 0f, shut), openAngle = Vector3.zero });
    }

    internal static Transform Pivot(string name, Transform parent, Vector3 at, Quaternion turn) => Fs76Template.Pivot(name, parent, at, turn);

    // ---- sensors ----

    private static void FitSensors(Encyclopedia encyclopedia, Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        Transform root = aircraft.transform;
        AeroPart body = parts["Fuselage_Cabin"], nose = parts["Fuselage_Cockpit"], boom = parts["TailBoom"];
        Transform eye = Pivot("CamForward", nose.transform, nodes["TargetCam"].position, root.rotation);

        LaserDesignator laser = Cb43Template.EnsureEquipment<LaserDesignator>(aircraft, encyclopedia, "KM24");
        foreach (TargetDetector detector in aircraft.GetComponentsInChildren<TargetDetector>(true))
        {
            detector.SetAttachedUnit(aircraft);
            detector.part = nose;
            detector.scanner = eye;
            detector.rotators = Array.Empty<TargetDetector.Rotator>();
        }
        if (laser != null)
        {
            laser.unitPart = nose;
            laser.aircraft = aircraft;
            laser.transform.SetParent(eye, false);
            laser.transform.localPosition = Vector3.zero;
        }

        TargetCam camera = aircraft.GetComponentInChildren<TargetCam>(true);
        camera.attachedPart = nose;
        camera.currentMount = camera.camMountForward = eye;
        camera.camMountLanding = Pivot("CamLanding", nose.transform, nodes["LandingCam"].position, root.rotation * Quaternion.Euler(5f, 0f, 0f));
        camera.camMountRear = Pivot("CamRear", boom.transform, nodes["RearCam"].position, root.rotation);

        foreach (Countermeasure counter in aircraft.GetComponentsInChildren<Countermeasure>(true))
        {
            counter.aircraft = aircraft;
            if (!(counter is FlareEjector flares)) continue;
            flares.flareDoors = Array.Empty<FlareEjector.FlareDoor>();
            var points = new List<FlareEjector.EjectionPoint>(2);
            foreach (string side in new[] { "_L", "_R" })
            {
                Transform box = nodes["FlareEjector" + side];
                Vector3 out_ = new Vector3(side == "_L" ? -.85f : .85f, -.35f, -.4f);
                points.Add(new FlareEjector.EjectionPoint
                {
                    part = body,
                    transform = Pivot("Flare" + side, body.transform, box.position, Quaternion.LookRotation(root.TransformDirection(out_), root.up)),
                });
            }
            flares.ejectionPoints = points.ToArray();
        }

        foreach (GameObject prop in aircraft.groundEquipment)
            if (prop != null) prop.SetActive(false);
        aircraft.groundEquipment = Array.Empty<GameObject>();
    }
}
