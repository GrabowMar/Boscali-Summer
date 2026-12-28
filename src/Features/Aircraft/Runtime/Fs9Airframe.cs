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

/// <summary>Makes the FS-9B Lawin out of the game's Revoker: own model, parts, surfaces and stores on the stock engine, legs,
/// sensors and seat.</summary>
internal static class Fs9Template
{
    internal const string Key = Fs9Domain.JsonKey;

    private static GameObject prefabHolder;
    private static NetworkManagerNuclearOption registeredManager;
    private static Encyclopedia catalogue;

    internal static AircraftDefinition Definition { get; private set; }

    internal static bool Is(Aircraft aircraft) =>
        aircraft != null && aircraft.definition != null && aircraft.definition.jsonKey == Key;

    internal static void Unlist(Encyclopedia encyclopedia)
    {
        if (encyclopedia != null) encyclopedia.aircraft.RemoveAll(d => d != null && d.jsonKey == Key);
    }

    internal static void Register(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null || !MissionProfile.AllowsModule(Fs9Domain.Subsystem) || !Fs9Visuals.HasBundlePrefab) return;
        if (Definition == null || Definition.unitPrefab == null)
        {
            if (!Encyclopedia.Lookup.TryGetValue(Fs9Domain.DonorKey, out UnitDefinition stock) ||
                !(stock is AircraftDefinition donor) || donor.unitPrefab == null) return;
            Build(encyclopedia, donor);
        }
        catalogue = encyclopedia;

        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        if (manager != null && manager.ClientObjectManager != null && registeredManager != manager)
        {
            manager.ClientObjectManager.RegisterPrefab(Definition.unitPrefab.GetComponent<NetworkIdentity>());
            registeredManager = manager;
        }
        if (!encyclopedia.aircraft.Contains(Definition)) encyclopedia.aircraft.Add(Definition);
        if (!encyclopedia.IndexLookup.Contains(Definition))
        {
            ((INetworkDefinition)Definition).LookupIndex = encyclopedia.IndexLookup.Count;
            encyclopedia.IndexLookup.Add(Definition);
        }
        Encyclopedia.Lookup[Key] = Definition;
        Debug.Log("[FS9] Registered " + Definition.unitName + " (" + Key + ") from donor " + Fs9Domain.DonorKey + ".");
    }

    internal static void Reset()
    {
        if (catalogue != null)
        {
            Unlist(catalogue);
            catalogue.aircraftAndVehiclesCache = null;
            Cb43Template.DropIndex(catalogue, Definition);
        }
        if (Definition != null)
        {
            Encyclopedia.Lookup.Remove(Key);
            if (registeredManager != null && registeredManager.ClientObjectManager != null && Definition.unitPrefab != null)
                registeredManager.ClientObjectManager.UnregisterPrefab(Definition.unitPrefab.GetComponent<NetworkIdentity>());
            Object.Destroy(Definition.aircraftParameters);
            Object.Destroy(Definition);
            Definition = null;
        }
        if (prefabHolder != null) Object.Destroy(prefabHolder);
        prefabHolder = null;
        registeredManager = null;
        catalogue = null;
        Fs9Visuals.Release();
    }

    private static void Build(Encyclopedia encyclopedia, AircraftDefinition donor)
    {
        // A build that failed earlier leaves a half-made prefab behind.
        if (prefabHolder != null) Object.DestroyImmediate(prefabHolder);
        prefabHolder = new GameObject("Fs9PrefabHolder");
        prefabHolder.SetActive(false);
        Object.DontDestroyOnLoad(prefabHolder);

        GameObject prefab = Object.Instantiate(donor.unitPrefab, prefabHolder.transform, false);
        prefab.name = Key;
        prefab.GetComponent<NetworkIdentity>().PrefabHash = Fs9Domain.PrefabHash;
        Aircraft aircraft = prefab.GetComponent<Aircraft>();
        AircraftDefinition definition = Describe(donor, prefab);
        AircraftParameters parameters = definition.aircraftParameters;
        ((Unit)aircraft).definition = definition;

        Dictionary<string, Transform> nodes = Fs9Visuals.InstallModel(aircraft);
        Fs9Flight flight = prefab.AddComponent<Fs9Flight>();
        Dictionary<string, AeroPart> parts = BuildParts(aircraft, parameters, nodes, flight);
        LandingGear nose = FitGear(aircraft, parts, nodes, flight);
        FitEngine(aircraft, parts, nodes, flight);
        FitSensorsAndLights(aircraft, parts, nodes, nose);
        TuneAutopilot(aircraft, nose);
        Fs9Weapons.Fit(encyclopedia, aircraft, parameters, nodes);
        Fs9Cockpit.Fit(aircraft, parameters, parts, nodes);
        Fs9Visuals.Paint(aircraft, donor, parameters, parts, nodes);
        flight.Bind(aircraft, parts, nodes);

        AirframeEffects.ShowDonorParticles(aircraft);
        AirframeEffects.RehomeVapour(aircraft, "wingtipvortex_L", "Wing_Outer_L", new Vector3(.02f, .5f, .15f));
        AirframeEffects.RehomeVapour(aircraft, "wingtipvortex_R", "Wing_Outer_R", new Vector3(.98f, .5f, .15f));
        AirframeEffects.RehomeVapour(aircraft, "wingVapor_L", "Wing_L", new Vector3(.6f, .9f, .6f));
        AirframeEffects.RehomeVapour(aircraft, "wingVapor_R", "Wing_R", new Vector3(.4f, .9f, .6f));
        AirframeSound.Give(aircraft, "fs9");
        AirframeDamage.Standard(aircraft, "Fuselage_Engine");
        AirframeHitboxes.Wire(aircraft, balance: false);
        prefab.AddComponent<Cb43CollisionFilter>().Configure(aircraft);

        definition.mass = 0f;
        foreach (AeroPart part in parts.Values) definition.mass += part.mass;
        Definition = definition;
    }

    private static AircraftDefinition Describe(AircraftDefinition donor, GameObject prefab)
    {
        AircraftDefinition d = Object.Instantiate(donor);
        d.name = d.jsonKey = d.WorkshopTag = Key;
        d.unitName = Fs9Domain.UnitName;
        d.code = Fs9Domain.Code;
        d.bogeyName = "Unknown Contact";
        d.description =
            "Two-seat trainer of a 1970s Mach 2 fighter, bought second-hand, stolen or kept flying by people who should not have one. " +
            "Small, quick in a straight line and cheap to lose. It carries a gun pack under the belly, old heat-seekers, rockets and iron bombs, " +
            "but no radar for its missiles, little fuel and a fast landing: use the brake chute.";
        d.radarSize = Fs9Domain.RadarSize;
        d.value = Fs9Domain.ValueM;
        d.roleIdentity = new RoleIdentity { antiSurface = .35f, antiAir = .4f };
        d.spawnOffset = new Vector3(0f, Fs9Domain.AxisHeight + .05f, 0f);
        d.restRotation = Vector3.zero;
        d.length = Fs9Domain.LengthM;
        d.width = Fs9Domain.SpanM;
        d.height = Fs9Domain.HeightM;
        d.unitPrefab = prefab;
        d.aircraftInfo.emptyWeight = Fs9Domain.EmptyKg;
        d.aircraftInfo.maxWeight = Fs9Domain.MaxKg;
        d.aircraftInfo.maxSpeed = Fs9Domain.MaxSpeedMs * 3.6f;
        d.aircraftInfo.stallSpeed = Fs9Domain.StallKmh;
        d.aircraftInfo.maneuverability = Fs9Domain.Maneuverability;

        AircraftParameters p = Object.Instantiate(donor.aircraftParameters);
        p.name = Key + "_Parameters";
        p.aircraftName = Fs9Domain.UnitName;
        p.aircraftGLimit = Fs9Domain.LoadLimit;
        p.rankRequired = 1;
        p.maxSpeed = Fs9Domain.MaxSpeedMs;
        p.takeoffSpeed = Fs9Domain.TakeoffSpeed;
        p.takeoffDistance = Fs9Domain.TakeoffDistance;
        p.approachSpeed = Fs9Domain.ApproachSpeed;
        p.landingSpeed = p.shortLandingSpeed = Fs9Domain.LandingSpeed;
        p.turningRadius = Fs9Domain.TurningRadius;
        p.cornerSpeed = Fs9Domain.CornerSpeed;
        p.PIDReferenceAirspeed = Fs9Domain.CornerSpeed;
        Array.Resize(ref p.airfoils, p.airfoils.Length + 1);
        p.airfoils[p.airfoils.Length - 1] = BodyChart();
        d.aircraftParameters = p;
        return d;
    }

    // The game reads its charts at minus the angle of attack and turns the sign of the lift again.
    private static Airfoil BodyChart()
    {
        var lift = new List<Keyframe>();
        var drag = new List<Keyframe>();
        for (int i = -Fs9Domain.FoilDeg.Length + 1; i < Fs9Domain.FoilDeg.Length; i++)
        {
            float x = Math.Sign(i) * Fs9Domain.FoilDeg[Math.Abs(i)] * Mathf.Deg2Rad;
            lift.Add(new Keyframe(x, Math.Sign(i) * Fs9Domain.FoilLift[Math.Abs(i)]));
            drag.Add(new Keyframe(x, Fs9Domain.FoilDrag[Math.Abs(i)]));
        }
        return new Airfoil { name = "FS9_body", liftCoef = Lines(lift), dragCoef = Lines(drag) };
    }

    private static AnimationCurve Lines(List<Keyframe> points)
    {
        Keyframe[] keys = points.ToArray();
        for (int i = 1; i < keys.Length; i++)
            keys[i - 1].outTangent = keys[i].inTangent = (keys[i].value - keys[i - 1].value) / (keys[i].time - keys[i - 1].time);
        return new AnimationCurve(keys);
    }

    // ---- parts ----

    /// <summary>An empty node with the pose of <paramref name="like"/>, or level with the aircraft at its spot.</summary>
    internal static Transform Pivot(string name, Transform parent, Vector3 at, Quaternion turn)
    {
        Transform t = new GameObject(name) { layer = parent.gameObject.layer }.transform;
        t.SetParent(parent, false);
        t.SetPositionAndRotation(at, turn);
        return t;
    }

    private static Dictionary<string, AeroPart> BuildParts(Aircraft aircraft, AircraftParameters parameters,
        Dictionary<string, Transform> nodes, Fs9Flight flight)
    {
        Transform root = aircraft.transform;
        AeroPart body = aircraft.GetComponent<AeroPart>();
        AeroPart[] donorParts = aircraft.GetComponentsInChildren<AeroPart>(true);
        AeroPart Donor(string name)
        {
            AeroPart found = Array.Find(donorParts, p => p.name.StartsWith(name, StringComparison.OrdinalIgnoreCase));
            return found != null ? found : body;
        }
        AudioClip tear = null;
        foreach (AeroPart old in donorParts)
            if (tear == null && old.Joints != null && old.Joints.Length > 0) tear = old.Joints[0].breakSound;

        // What stays of the donor moves to the body before its parts go.
        foreach (Component keep in Kept(aircraft))
            if (keep.transform != root) keep.transform.SetParent(root, true);
        foreach (ControlSurface old in aircraft.GetComponentsInChildren<ControlSurface>(true)) Object.DestroyImmediate(old);
        foreach (HighLiftDevice old in aircraft.GetComponentsInChildren<HighLiftDevice>(true)) Object.DestroyImmediate(old);
        foreach (Airbrake old in aircraft.GetComponentsInChildren<Airbrake>(true)) Object.DestroyImmediate(old);
        foreach (Gun old in aircraft.GetComponentsInChildren<Gun>(true)) Object.DestroyImmediate(old.gameObject);

        var parts = new Dictionary<string, AeroPart>(StringComparer.Ordinal);
        foreach (Fs9Domain.PartSpec spec in Fs9Domain.Parts)
        {
            Vector3 spot = root.TransformPoint(new Vector3(spec.X, spec.Y, spec.Z));
            AeroPart part = body;
            // The game moves loose parts about this point; without one it would take the middle of the hull meshes.
            if (spec.Parent == null) part.centerOfMass = Pivot("CenterOfMass", root, spot, root.rotation);
            else
            {
                Transform host = Pivot(spec.Name, parts[spec.Parent].transform, spot, root.rotation);
                part = host.gameObject.AddComponent<AeroPart>();
                part.centerOfMass = host;
                nodes[spec.Name].SetParent(host, true);
            }
            parts.Add(spec.Name, part);

            AeroPart stock = Donor(spec.Name == "Fuselage_Cockpit" ? "cockpit" : spec.Name == "Fuselage_Nose" ? "nose" :
                spec.Name == "Fuselage_Engine" || spec.Name == "Fuselage_Tail" ? "tail" : spec.Parent != null ? "wing" : body.name);
            part.parentUnit = aircraft;
            part.criticalPart = part == body || spec.Name == "Fuselage_Cockpit";
            part.mass = part.baseMass = spec.Kg;
            part.hitPoints = 100f;
            part.integrityThreshold = -50f;
            part.armorProperties = stock.armorProperties;
            part.impactDamage = stock.impactDamage;
            part.hitSound = stock.hitSound;
            part.damageEffects = stock.damageEffects;
            part.disintegrationEffects = stock.disintegrationEffects;
            part.disintegrateObjects = Array.Empty<GameObject>();
            foreach (Collider old in part.GetComponents<Collider>()) Object.DestroyImmediate(old);
            flight.AddHull(part, AddHulls(spec.Name, part, nodes));
            FitWing(spec, part, parameters.airfoils.Length - 1, flight);
            part.structuralThreshold = part == body ? 0f : part.criticalPart ? 10f : part.GetComponent<ControlSurface>() != null ? 28f : 18f;
            part.Joints = part == body ? Array.Empty<PartJoint>() : new[]
            {
                new PartJoint
                {
                    connectedPart = parts[spec.Parent], solverIterations = 12, breakForce = spec.JointN, breakTorque = spec.JointN,
                    anchor = part.transform, breakSound = tear,
                },
            };
        }

        foreach (AeroPart old in donorParts)
        {
            if (parts.ContainsValue(old)) continue;
            foreach (Collider hull in old.GetComponents<Collider>()) Object.DestroyImmediate(hull);
            Object.DestroyImmediate(old);
        }
        FitTanks(aircraft, parts);
        return parts;
    }

    private static IEnumerable<Component> Kept(Aircraft aircraft)
    {
        var all = new List<Component>();
        void Keep<T>() where T : Component => all.AddRange(aircraft.GetComponentsInChildren<T>(true));
        Keep<global::Cockpit>();
        Keep<Canopy>();
        Keep<Pilot>();
        Keep<JetNozzle>();
        Keep<LandingGear>();
        Keep<TargetDetector>();
        Keep<TargetCam>();
        Keep<LaserDesignator>();
        Keep<RadarLocator>();
        Keep<NavLights>();
        Keep<Countermeasure>();
        return all;
    }

    // Hulls stay on the model's own nodes, so those of the steering surfaces and flaps turn with them.
    private static Vector3 AddHulls(string name, AeroPart part, Dictionary<string, Transform> nodes)
    {
        string[] hulls = name switch
        {
            "Fuselage_Mid" => new[] { name, "Intake_L", "Intake_R" },
            "Fuselage_Tail" => new[] { name, "Nozzle" },
            _ => new[] { name },
        };
        var box = new Bounds(part.transform.position, Vector3.zero);
        foreach (string hullName in hulls)
        {
            if (!nodes.TryGetValue(hullName + "_Collider", out Transform node)) continue;
            Mesh mesh = node.GetComponent<MeshFilter>().sharedMesh;
            MeshCollider hull = node.gameObject.AddComponent<MeshCollider>();
            hull.convex = true;
            hull.sharedMesh = mesh;
            for (int i = 0; i < 8; i++)
                box.Encapsulate(node.TransformPoint(mesh.bounds.center + Vector3.Scale(mesh.bounds.extents,
                    new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1))));
        }
        return Vector3.Max(box.extents, Vector3.one * .3f);
    }

    private static void FitWing(in Fs9Domain.PartSpec spec, AeroPart part, int chart, Fs9Flight flight)
    {
        bool upright = Fs9Domain.Upright(spec.Name);
        part.SetWingArea(spec.WingArea);
        part.wingEffectiveness = 1f;
        part.dragArea = 0f; // the chart holds all of it
        part.streamlining = 0f;
        part.airflowChanneling = 0f;
        part.centerOfLift = Vector3.zero;
        part.airfoil = upright ? 0 : chart;

        // Lift acts along this frame's up. On a steering surface the game turns it; the model's own swept hinge copies the angle.
        // It stands where the part balances: a merged body (an AI plane far from the camera) is lifted there, a part with its own body at its centre.
        Transform at = part.centerOfMass;
        Transform frame = Pivot(spec.Name + "_Lift", at, at.position, upright ? at.rotation * Quaternion.LookRotation(Vector3.forward, Vector3.left) : at.rotation);
        part.liftNormal = frame;

        float side = Math.Sign(spec.X), travel;
        Fs9Domain.Drive drive;
        bool tail = spec.Name.StartsWith("Tailplane", StringComparison.Ordinal), aileron = spec.Name.StartsWith("Aileron", StringComparison.Ordinal);
        if (tail) (travel, drive) = (Fs9Domain.TailplaneTravel, side < 0f ? Fs9Domain.Drive.TailplaneL : Fs9Domain.Drive.TailplaneR);
        else if (aileron) (travel, drive) = (Fs9Domain.AileronTravel, side < 0f ? Fs9Domain.Drive.AileronL : Fs9Domain.Drive.AileronR);
        else if (spec.Name == "Rudder") (travel, drive) = (Fs9Domain.RudderTravel, Fs9Domain.Drive.Rudder);
        else return;
        ControlSurface surface = part.gameObject.AddComponent<ControlSurface>();
        surface.attachedSurface = part;
        surface.visibleMesh = frame.gameObject;
        surface.servoSpeed = 90f;
        surface.pitchRange = tail ? -travel : 0f;
        surface.rollRange = aileron ? travel * side : 0f;
        surface.yawRange = tail || aileron ? 0f : -travel;
        flight.AddSurface(surface, drive, travel);
    }

    private static void FitTanks(Aircraft aircraft, Dictionary<string, AeroPart> parts)
    {
        FuelTank[] old = aircraft.GetComponentsInChildren<FuelTank>(true);
        string settings = JsonUtility.ToJson(old[0]);
        foreach ((string part, float kg) in Fs9Domain.Tanks)
        {
            FuelTank tank = parts[part].gameObject.AddComponent<FuelTank>();
            JsonUtility.FromJsonOverwrite(settings, tank);
            tank.aircraft = aircraft;
            tank.part = parts[part];
            tank.connectedTanks = Array.Empty<FuelTank>();
            tank.fuelCapacity = tank.fuelMass = kg;
        }
        foreach (FuelTank tank in old) Object.DestroyImmediate(tank);
        aircraft.GetFuelTanks()?.Clear();
        aircraft.RecalcFuelCapacity();
    }

    // ---- gear ----

    private static LandingGear FitGear(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes, Fs9Flight flight)
    {
        LandingGear nose = null;
        foreach (LandingGear leg in aircraft.GetComponentsInChildren<LandingGear>(true))
        {
            if (leg.steering || leg.name.IndexOf("_F", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                nose = leg;
                leg.steering = true;
                leg.braked = false;
                FitLeg(aircraft, leg, parts["Fuselage_Nose"], nodes, "Nose", "", Fs9Domain.NoseGear, Fs9Domain.NoseFold);
            }
            else
            {
                string side = leg.name.IndexOf("_L", StringComparison.OrdinalIgnoreCase) >= 0 ? "_L" : "_R";
                leg.steering = false;
                leg.braked = true;
                FitLeg(aircraft, leg, parts["Wing" + side], nodes, "Main", side, Fs9Domain.MainGear, Fs9Domain.MainFold);
            }
            flight.AddLeg(leg);
        }
        return nose;
    }

    private static void FitLeg(Aircraft aircraft, LandingGear leg, AeroPart host, Dictionary<string, Transform> nodes, string set, string side,
        Fs9Domain.GearSpec spec, float fold)
    {
        bool main = set == "Main";
        Transform root = aircraft.transform, art = nodes[set + "Leg" + side], wheel = nodes[set + "Wheel" + side];
        Vector3 axle = wheel.position;
        // The game folds a leg by a positive turn about its frame's X. The model's trunnions are skewed, and count the other way round.
        Transform basis = Pivot(art.name + "_Basis", host.transform, art.position, Facing(-art.right, root.forward));
        // A wheel tears off when its hinge leans more than 10 degrees, and -0.01 reads as 359.99.
        Transform hinge = Pivot(art.name + "_Hinge", basis, art.position, basis.rotation);
        hinge.localRotation = Quaternion.identity;
        Transform level = Pivot(art.name + "_Level", hinge, art.position, root.rotation);
        art.SetParent(hinge, true);
        Transform moving = Pivot(art.name + "_Axle", level, axle, root.rotation);
        // The main wheel turns by 30 degrees about its strut on the way up, to lie flat beside the intake duct.
        Transform strut = moving;
        if (main)
        {
            Transform oleo = nodes["MainOleo" + side];
            Transform frame = Pivot(oleo.name + "_Frame", moving, oleo.position, root.rotation * Quaternion.FromToRotation(Vector3.up, root.InverseTransformDirection(-oleo.right)));
            strut = Pivot(oleo.name + "_Twist", frame, oleo.position, frame.rotation);
            strut.localRotation = Quaternion.identity;
            oleo.SetParent(strut, true);
        }
        else wheel.SetParent(moving, true);

        foreach (Animator old in leg.GetComponentsInChildren<Animator>(true)) old.enabled = false;
        foreach (Collider old in leg.GetComponentsInChildren<Collider>(true)) old.enabled = false;
        leg.transform.SetParent(level, false);
        leg.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);

        BoxCollider wreck = moving.gameObject.AddComponent<BoxCollider>();
        wreck.size = new Vector3(spec.Width, 2f * spec.Radius, 2f * spec.Radius);
        wreck.enabled = false;
        leg.gearCollider = wreck;
        leg.attachedPart = host;
        leg.unsprung = moving.gameObject;
        leg.axle = moving;
        leg.strutRotationTransform = strut;
        leg.strutRotation = main ? Fs9Domain.OleoTwist : 0f;
        leg.wheels = new[] { wheel };
        leg.joints = Array.Empty<LandingGear.IKJoint>();
        string rod = !main ? "NoseJackRod" : side == "_R" ? "MainJack_RRod" : "MainJack_RR_L"; // the last name is a slip in the model
        leg.movingParts = Array.ConvertAll(new[] { set + "Jack" + side, rod },
            jack => new GearPart { transform = nodes[jack], target = nodes[jack + "_Target"] });
        leg.gearDoors = new List<LandingGear.GearDoor>();
        foreach (string name in main ? new[] { "MainDoor" + side } : new[] { "NoseDoor_L", "NoseDoor_R" })
        {
            Transform door = nodes[name];
            door.SetParent(Pivot(name + "_Frame", door.parent, door.position, door.rotation), true);
            leg.gearDoors.Add(new LandingGear.GearDoor { transform = door, closedAngle = Vector3.zero, openAngle = new Vector3(name == "NoseDoor_R" ? -95f : 95f, 0f, 0f) });
        }
        leg.wheelRadius = spec.Radius;
        leg.suspensionTravel = spec.Travel;
        leg.maxCompression = spec.MaxCompression;
        leg.springRate = spec.Spring;
        leg.dampingRate = spec.Damping;
        leg.contactArea = spec.ContactArea;
        leg.extendedDrag = main ? .45f : .25f;
        leg.steeringSpeed = 60f;
        leg.steeringLock = 0f; // Fs9Flight opens it by speed

        Transform stop = Pivot(art.name + "_Stop", level, axle + root.up * (spec.Travel - spec.Radius - spec.Sag), root.rotation);
        leg.bumpStop = stop.gameObject;
        leg.castPoint = stop;
        if (leg.dust != null)
        {
            leg.dust.transform.SetParent(moving, true);
            leg.dust.transform.position = axle - root.up * spec.Radius;
            if (leg.dust.TryGetComponent(out ParticleSystemRenderer dust)) dust.enabled = true;
        }

        leg.gearHinge = hinge;
        leg.hingeBaseAngles = Vector3.zero;
        leg.hingeFoldMotion = Vector3.zero;
        leg.foldDegrees = fold;
        leg.foldSpeed = leg.foldDegrees / Fs9Domain.GearSeconds;
    }

    private static Quaternion Facing(Vector3 right, Vector3 ahead)
    {
        Vector3 forward = Vector3.ProjectOnPlane(ahead, right).normalized;
        return Quaternion.LookRotation(forward, Vector3.Cross(forward, right));
    }

    // ---- engine ----

    private static void FitEngine(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes, Fs9Flight flight)
    {
        JetNozzle nozzle = aircraft.GetComponentInChildren<JetNozzle>(true);
        Turbojet jet = aircraft.GetComponentInChildren<Turbojet>(true);
        if (nozzle == null || jet == null || nozzle.afterburners.Length == 0) throw new InvalidOperationException("FS-9B donor needs an engine with reheat.");
        AeroPart engine = parts["Fuselage_Engine"], tail = parts["Fuselage_Tail"];
        Transform exit = Pivot("JetExit", tail.transform, nodes["NozzleExit"].position, aircraft.transform.rotation);
        nozzle.transform.SetParent(exit, false);
        nozzle.transform.SetLocalPositionAndRotation(new Vector3(0f, 0f, .45f), Quaternion.identity);
        nozzle.transform.localScale = Vector3.one * .82f; // the donor's flame is wider than this nozzle
        nozzle.part = engine;
        nozzle.turbojet = jet;
        nozzle.engine = jet.gameObject;
        nozzle.thrustTransform = Pivot("JetThrust", engine.transform, exit.position, exit.rotation);
        nozzle.thrustProportion = 1f;
        nozzle.vectorTransforms = Array.Empty<Transform>();
        JetNozzle.Afterburner burner = nozzle.afterburners[0];
        nozzle.afterburners = new[] { burner };
        burner.throttleStart = Fs9Domain.ReheatFrom;
        burner.throttleEnd = 1f;
        burner.nozzleGlowRenderer.enabled = true;
        nodes["Afterburner"].gameObject.SetActive(false); // the model's flame does not move; the game's own does
        if (nozzle.heatHaze.system != null)
        {
            nozzle.heatHaze.system.transform.SetParent(exit, false);
            nozzle.heatHaze.system.transform.localPosition = Vector3.zero;
            if (nozzle.heatHaze.system.TryGetComponent(out ParticleSystemRenderer haze)) haze.enabled = true;
        }

        jet.maxThrust = Fs9Domain.DryN; // Fs9Flight follows the Mach number and the height
        jet.maxSpeed = 2000f;
        jet.altitudeThrust = AnimationCurve.Constant(0f, 30000f, 1f);
        jet.throttleRemap = new Vector2(0f, Fs9Domain.ReheatFrom);
        jet.fuelConsumptionMin = Fs9Domain.FuelIdle;
        jet.fuelConsumptionMax = Fs9Domain.FuelDry;
        jet.minDensity = .05f;
        jet.splitThrustFactor = 0f;
        jet.thrustVectoring = Vector3.zero;
        jet.vectoringTransforms = Array.Empty<Transform>();
        jet.nozzles = new[] { nozzle };
        jet.criticalParts = new UnitPart[] { engine, tail };
        jet.controlInputs = aircraft.GetInputs();
        jet.startupRate = Mathf.Max(jet.startupRate, jet.maxRPM * .42f);
        jet.spoolRate = jet.maxRPM * .22f; // an old engine takes its time
        aircraft.nozzles = new[] { nozzle };
        flight.AddEngine(jet, nozzle);
    }

    // ---- equipment ----

    private static void FitSensorsAndLights(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes, LandingGear nose)
    {
        Transform root = aircraft.transform;
        AeroPart front = parts["Fuselage_Nose"], tail = parts["Fuselage_Tail"];
        Transform At(string name, Transform parent, Vector3 at, float pitch = 0f, float turn = 0f) =>
            Pivot(name, parent, root.TransformPoint(at), root.rotation * Quaternion.Euler(pitch, turn, 0f));

        Transform scanner = At("Scanner", front.transform, new Vector3(0f, 0f, 8.4f));
        Transform eye = At("CamForward", front.transform, new Vector3(0f, -.55f, 8.1f));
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
        camera.camMountLanding = At("CamLanding", front.transform, new Vector3(0f, -.75f, 7.3f), 10f);
        camera.camMountRear = At("CamRear", tail.transform, new Vector3(0f, 1.05f, -5.9f), 0f, 180f);

        LaserDesignator laser = aircraft.GetComponentInChildren<LaserDesignator>(true);
        if (laser != null)
        {
            laser.unitPart = front;
            laser.transform.SetParent(eye, false);
            laser.transform.localPosition = Vector3.zero;
        }
        RadarLocator locator = aircraft.GetComponentInChildren<RadarLocator>(true);
        if (locator != null) locator.essentialParts = new UnitPart[] { parts["Fuselage_Mid"], front };

        AeroPart body = parts["Fuselage_Engine"];
        Transform Flare(string name, float side) => Pivot(name, body.transform, nodes["FlareBoxes"].position + root.right * (side * .28f),
            Quaternion.LookRotation(root.TransformDirection(new Vector3(side * .55f, .75f, -.35f)), root.forward));
        foreach (Countermeasure counter in aircraft.GetComponentsInChildren<Countermeasure>(true))
        {
            counter.aircraft = aircraft;
            if (!(counter is FlareEjector flares)) continue;
            flares.ammo = flares.maxAmmo = Fs9Domain.Flares;
            flares.flareDoors = Array.Empty<FlareEjector.FlareDoor>();
            flares.ejectionPoints = new[]
            {
                new FlareEjector.EjectionPoint { part = body, transform = Flare("Flare_L", -1f) },
                new FlareEjector.EjectionPoint { part = body, transform = Flare("Flare_R", 1f) },
            };
        }

        NavLights lamps = aircraft.GetComponentInChildren<NavLights>(true);
        foreach (NavLights.NavLight old in lamps.navLights)
            foreach (GameObject shine in old.objects)
                if (shine != null) shine.SetActive(false);
        lamps.aircraft = aircraft;
        var lit = new List<NavLights.NavLight>
        {
            Lamp(nodes["NavLight_L"], parts["Wing_Outer_L"], new Color(1f, .08f, .04f), null),
            Lamp(nodes["NavLight_R"], parts["Wing_Outer_R"], new Color(.04f, 1f, .16f), null),
            Lamp(nodes["NavLight_Tail"], parts["Fin"], new Color(1f, .94f, .84f), null),
            Lamp(At("LandingLight", nose.transform, new Vector3(0f, -1.15f, 6.85f), 6f), front, Color.white, nose),
        };
        // The lenses in the skin go dark with the nav lights. Skin meshes only: the cockpit's lamps are lit by other things.
        foreach (Transform node in nodes.Values)
        {
            if (!node.TryGetComponent(out MeshRenderer art)) continue;
            Material[] worn = art.sharedMaterials;
            int slot = Array.FindIndex(worn, m => m != null && m.name == "FS9_Lamp");
            if (slot < 0 || !Array.Exists(worn, m => m != null && m.name.StartsWith("FS9_Skin", StringComparison.Ordinal))) continue;
            lit.Add(new NavLights.NavLight
            {
                objects = new[] { AirframeLampGlass.Fit(art, slot, Fs9Visuals.DarkLens(worn[slot])) },
                part = art.GetComponentInParent<UnitPart>(true),
                controlState = NavLights.ControlledState.Auto,
            });
        }
        lamps.navLights = lit.ToArray();

        foreach (GameObject prop in aircraft.groundEquipment)
            if (prop != null) prop.SetActive(false);
        aircraft.groundEquipment = Array.Empty<GameObject>();
    }

    private static NavLights.NavLight Lamp(Transform at, UnitPart part, Color colour, LandingGear gear)
    {
        var glow = new GameObject(at.name + "_Glow") { layer = at.gameObject.layer };
        glow.transform.SetParent(at, false);
        Light light = glow.AddComponent<Light>();
        light.type = gear == null ? LightType.Point : LightType.Spot;
        light.spotAngle = 36f;
        light.color = colour;
        light.intensity = gear == null ? .45f : 1.75f;
        light.range = gear == null ? 1.6f : 48f;
        light.shadows = LightShadows.None;
        glow.SetActive(false);
        return new NavLights.NavLight
        {
            objects = new[] { glow }, part = part, gear = gear,
            controlState = gear == null ? NavLights.ControlledState.Auto : NavLights.ControlledState.Never,
        };
    }

    private static void TuneAutopilot(Aircraft aircraft, LandingGear nose)
    {
        ControlsFilter.FlyByWire wire = aircraft.GetComponentInChildren<ControlsFilter>(true).flyByWire;
        wire.Enabled = true;
        wire.gLimitPositive = Fs9Domain.LoadLimit;
        wire.cornerSpeed = Fs9Domain.CornerSpeed;
        wire.takeoffSpeed = Fs9Domain.TakeoffSpeed - 20f;
        wire.alphaLimiter = Fs9Domain.AlphaLimit;
        wire.noseGear = nose;
        // With the donor's figures the computer pilots swung up and down all the way to the runway.
        aircraft.GetComponentInChildren<Autopilot>(true).forwardFlightController.pitchFlightPID = new PIDFactors(.15f, .02f, .06f);
    }
}

internal static class Fs9Hangars
{
    internal static void Include(Hangar hangar)
    {
        AircraftDefinition aircraft = Fs9Template.Definition;
        AircraftDefinition[] available = hangar != null ? hangar.availableAircraft : null;
        if (aircraft == null || available == null) return;
        // No tail hook: a Lawin launched from a ship could never land on it again.
        bool allowed = MissionProfile.AllowsModule(Fs9Domain.Subsystem) && !(hangar.attachedUnit is Ship) &&
            Array.Exists(available, d => d != null && d.jsonKey == Fs9Domain.DonorKey);
        hangar.availableAircraft = AirframeAvailability.SetListed(available, aircraft, allowed);
    }

    internal static void MatchSupply(FactionHQ hq)
    {
        if (MissionProfile.AllowsModule(Fs9Domain.Subsystem)) AirframeSupply.Match(hq, Fs9Template.Definition, Fs9Domain.DonorKey);
    }
}
