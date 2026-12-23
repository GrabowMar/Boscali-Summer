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

/// <summary>Makes the FS-76 Black Kite out of the game's Ifrit: own model, parts, surfaces and stores on the stock engines, legs,
/// sensors and seat.</summary>
internal static class Fs76Template
{
    internal const string Key = Fs76Domain.JsonKey;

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
        if (encyclopedia == null || !MissionProfile.AllowsModule(Fs76Domain.Subsystem) || !Fs76Visuals.HasBundlePrefab) return;
        if (Definition == null || Definition.unitPrefab == null)
        {
            if (!Encyclopedia.Lookup.TryGetValue(Fs76Domain.DonorKey, out UnitDefinition stock) ||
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
        Debug.Log("[FS76] Registered " + Definition.unitName + " (" + Key + ") from donor " + Fs76Domain.DonorKey + ".");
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
        Fs76Visuals.Release();
    }

    private static void Build(Encyclopedia encyclopedia, AircraftDefinition donor)
    {
        // A build that failed earlier leaves a half-made prefab behind.
        if (prefabHolder != null) Object.DestroyImmediate(prefabHolder);
        prefabHolder = new GameObject("Fs76PrefabHolder");
        prefabHolder.SetActive(false);
        Object.DontDestroyOnLoad(prefabHolder);

        GameObject prefab = Object.Instantiate(donor.unitPrefab, prefabHolder.transform, false);
        prefab.name = Key;
        prefab.GetComponent<NetworkIdentity>().PrefabHash = Fs76Domain.PrefabHash;
        Aircraft aircraft = prefab.GetComponent<Aircraft>();
        AircraftDefinition definition = Describe(donor, prefab);
        AircraftParameters parameters = definition.aircraftParameters;
        ((Unit)aircraft).definition = definition;

        Dictionary<string, Transform> nodes = Fs76Visuals.InstallModel(aircraft);
        Fs76Flight flight = prefab.AddComponent<Fs76Flight>();
        Dictionary<string, AeroPart> parts = BuildParts(aircraft, parameters, nodes, flight);
        LandingGear nose = FitGear(aircraft, parts, nodes, flight);
        FitEngines(aircraft, parts, nodes, flight);
        FitSensorsAndLights(aircraft, parts, nodes, nose);
        TuneAutopilot(aircraft, nose);
        Fs76Weapons.Fit(encyclopedia, aircraft, parameters, parts, nodes, flight);
        Fs76Cockpit.Fit(aircraft, parameters, parts["Fuselage_F"], nodes, flight);
        Fs76Visuals.Paint(aircraft, donor, parameters, parts, nodes);
        flight.Bind(aircraft, parts, nodes);

        AirframeEffects.ShowDonorParticles(aircraft);
        AirframeEffects.RehomeVapour(aircraft, "wingtipvortex_L", "Wing_L", new Vector3(.02f, .5f, .15f));
        AirframeEffects.RehomeVapour(aircraft, "wingtipvortex_R", "Wing_R", new Vector3(.98f, .5f, .15f));
        AirframeEffects.RehomeVapour(aircraft, "wingVapor_L", "Wing_L", new Vector3(.6f, .9f, .6f));
        AirframeEffects.RehomeVapour(aircraft, "wingVapor_R", "Wing_R", new Vector3(.4f, .9f, .6f));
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
        d.unitName = Fs76Domain.UnitName;
        d.code = Fs76Domain.Code;
        d.bogeyName = "Unknown Contact";
        d.description =
            "Columbian stealth fighter, lent to the Republic a handful at a time. Its flat facets throw radar into four narrow beams, and " +
            "its fins fold flush with the tail: flat, it has the radar size of a pebble but may only pull 4 g; raised, it fights at 9 g. " +
            "The weapon bay has no gaping doors. One panel turns over in 1.4 seconds and brings the stores out on its other face, " +
            "so the aircraft shows for a moment instead of a whole attack run. No gun, no afterburner, no pylons.";
        d.radarSize = Fs76Domain.RadarFlat;
        d.value = Fs76Domain.ValueM;
        d.roleIdentity = new RoleIdentity { antiSurface = .8f, antiAir = .7f };
        d.spawnOffset = new Vector3(0f, Fs76Domain.ChineHeight + .05f, 0f);
        d.restRotation = Vector3.zero;
        d.length = Fs76Domain.LengthM;
        d.width = Fs76Domain.SpanM;
        d.height = Fs76Domain.HeightM;
        d.unitPrefab = prefab;
        d.aircraftInfo.emptyWeight = Fs76Domain.EmptyKg;
        d.aircraftInfo.maxWeight = Fs76Domain.MaxKg;
        d.aircraftInfo.maxSpeed = Fs76Domain.MaxSpeedMs * 3.6f;
        d.aircraftInfo.stallSpeed = Fs76Domain.StallKmh;
        d.aircraftInfo.maneuverability = Fs76Domain.Maneuverability;

        AircraftParameters p = Object.Instantiate(donor.aircraftParameters);
        p.name = Key + "_Parameters";
        p.aircraftName = Fs76Domain.UnitName;
        p.aircraftGLimit = Fs76Domain.FightG;
        p.maxSpeed = Fs76Domain.MaxSpeedMs;
        p.takeoffSpeed = Fs76Domain.TakeoffSpeed;
        p.takeoffDistance = Fs76Domain.TakeoffDistance;
        p.approachSpeed = Fs76Domain.ApproachSpeed;
        p.landingSpeed = p.shortLandingSpeed = Fs76Domain.LandingSpeed;
        p.turningRadius = Fs76Domain.TurningRadius;
        p.cornerSpeed = Fs76Domain.AiCornerSpeed;
        p.PIDReferenceAirspeed = Fs76Domain.CornerSpeed;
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
        for (int i = -Fs76Domain.FoilDeg.Length + 1; i < Fs76Domain.FoilDeg.Length; i++)
        {
            float x = Math.Sign(i) * Fs76Domain.FoilDeg[Math.Abs(i)] * Mathf.Deg2Rad;
            lift.Add(new Keyframe(x, Math.Sign(i) * Fs76Domain.FoilLift[Math.Abs(i)]));
            drag.Add(new Keyframe(x, Fs76Domain.FoilDrag[Math.Abs(i)]));
        }
        return new Airfoil { name = "FS76_body", liftCoef = Lines(lift), dragCoef = Lines(drag) };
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
        Dictionary<string, Transform> nodes, Fs76Flight flight)
    {
        Transform root = aircraft.transform;
        AeroPart body = aircraft.GetComponent<AeroPart>();
        AeroPart[] donorParts = aircraft.GetComponentsInChildren<AeroPart>(true);
        AeroPart Donor(string word)
        {
            AeroPart found = Array.Find(donorParts, p => p.name.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0);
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
        foreach (BayDoor old in aircraft.GetComponentsInChildren<BayDoor>(true)) Object.DestroyImmediate(old);
        foreach (Gun old in aircraft.GetComponentsInChildren<Gun>(true)) Object.DestroyImmediate(old.gameObject);

        var parts = new Dictionary<string, AeroPart>(StringComparer.Ordinal);
        foreach (Fs76Domain.PartSpec spec in Fs76Domain.Parts)
        {
            Vector3 spot = root.TransformPoint(new Vector3(spec.X, spec.Y, spec.Z));
            bool engine = spec.Name.StartsWith(Fs76Domain.EnginePart, StringComparison.Ordinal);
            AeroPart part = body;
            // The game moves loose parts about this point; without one it would take the middle of the hull meshes.
            if (spec.Parent == null) part.centerOfMass = Pivot("CenterOfMass", root, spot, root.rotation);
            else if (engine)
            {
                part = Array.Find(donorParts, p => p.name == spec.Name && p.GetComponent<Turbojet>() != null);
                if (part == null) throw new InvalidOperationException("FS-76 donor has no part " + spec.Name + ".");
                part.transform.SetParent(parts[spec.Parent].transform, false);
                part.transform.SetPositionAndRotation(spot, root.rotation);
                part.centerOfMass = part.transform;
            }
            else
            {
                Transform host = Pivot(spec.Name, parts[spec.Parent].transform, spot, root.rotation);
                part = host.gameObject.AddComponent<AeroPart>();
                part.centerOfMass = host;
                PlaceArt(spec.Name, host, nodes);
            }
            parts.Add(spec.Name, part);

            AeroPart stock = Donor(spec.Name == "Fuselage_F" ? "cockpit" : engine || spec.Name == "Fuselage_A" ? "engine" : spec.X != 0f ? "wing" : body.name);
            part.parentUnit = aircraft;
            part.criticalPart = part == body || spec.Name == "Fuselage_F";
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
            flight.AddHull(part, engine ? AddEngineHull(part) : AddHulls(spec.Name, part, nodes));
            FitWing(spec, part, parameters.airfoils.Length - 1, flight);
            part.structuralThreshold = part == body ? 0f : part.criticalPart || engine ? 10f : part.GetComponent<ControlSurface>() != null ? 28f : 18f;
            part.Joints = part == body ? Array.Empty<PartJoint>() : new[]
            {
                new PartJoint
                {
                    connectedPart = parts[spec.Parent], solverIterations = 12, breakForce = spec.JointN, breakTorque = spec.JointN,
                    anchor = part.transform, breakSound = tear,
                },
            };
            AirframeFracture.Bind(part);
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
        Keep<Turbojet>();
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

    // Hosts never turn: the game holds them together with rigid joints. Only the art below them moves. The trailing edge of a fin is
    // a part of its own, so it folds about its own copy of the fin's hinge.
    private static void PlaceArt(string part, Transform host, Dictionary<string, Transform> nodes)
    {
        string side = part.Substring(part.Length - 2);
        if (part.StartsWith("Elevon", StringComparison.Ordinal))
        {
            nodes["ElevonUp" + side].SetParent(host, true);
            nodes["ElevonLo" + side].SetParent(host, true);
        }
        else if (part.StartsWith("Ruddervator", StringComparison.Ordinal))
        {
            Transform fin = nodes["Fin" + side];
            Transform hinge = Pivot("RuddervatorFold" + side, host, fin.position, fin.rotation);
            nodes.Add(hinge.name, hinge);
            nodes[part].SetParent(hinge, true);
        }
        else nodes[part].SetParent(host, true);
    }

    // Hulls stay on the model's own nodes, so those of the fins, the elevons and the bay door turn with them.
    private static Vector3 AddHulls(string name, AeroPart part, Dictionary<string, Transform> nodes)
    {
        string[] hulls = name.StartsWith("Elevon", StringComparison.Ordinal)
            ? new[] { name.Replace("Elevon", "ElevonUp"), name.Replace("Elevon", "ElevonLo") }
            : name == "Fuselage_M" ? new[] { name, "BayDoor" }
            : name == "Fuselage_A" ? new[] { name, "DeckFlap_L", "DeckFlap_R" }
            : new[] { name };
        var box = new Bounds(part.transform.position, Vector3.zero);
        foreach (string hullName in hulls)
        {
            Transform node = nodes[hullName + "_Collider"];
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

    private static Vector3 AddEngineHull(AeroPart part)
    {
        BoxCollider hull = part.gameObject.AddComponent<BoxCollider>();
        hull.size = new Vector3(.8f, .8f, 2.1f);
        return hull.size * .5f;
    }

    private static void FitWing(in Fs76Domain.PartSpec spec, AeroPart part, int chart, Fs76Flight flight)
    {
        part.SetWingArea(spec.WingArea);
        part.wingEffectiveness = 1f;
        part.dragArea = 0f; // the chart holds all of it
        part.streamlining = 0f;
        part.airflowChanneling = 0f;
        part.centerOfLift = Vector3.zero;
        part.airfoil = chart;

        // Lift acts along this frame's up. On a control surface the game turns it; the model's hinge copies the angle.
        // It stands where the part balances: a merged body (an AI plane far from the camera) is lifted there, a part with its own body at its centre.
        Transform frame = part.centerOfMass;
        bool fin = spec.Name.StartsWith("Fin", StringComparison.Ordinal), tail = spec.Name.StartsWith("Ruddervator", StringComparison.Ordinal);
        bool elevon = spec.Name.StartsWith("Elevon", StringComparison.Ordinal);
        if (fin || tail) flight.AddFold(frame = Pivot(spec.Name + "_Fold", frame, frame.position, frame.rotation), Math.Sign(spec.X));
        frame = Pivot(spec.Name + "_Lift", frame, frame.position, frame.rotation);
        part.liftNormal = frame;
        if (!elevon && !tail) return;

        ControlSurface surface = part.gameObject.AddComponent<ControlSurface>();
        surface.attachedSurface = part;
        surface.visibleMesh = frame.gameObject;
        surface.servoSpeed = 140f;
        float side = Math.Sign(spec.X);
        surface.pitchRange = elevon ? -Fs76Domain.ElevonPitch : -Fs76Domain.SurfaceTravel;
        surface.rollRange = elevon ? Fs76Domain.ElevonRoll * side : 0f;
        surface.yawRange = 0f; // Fs76Flight opens it on the ruddervators as the fins come up
        if (elevon)
        {
            surface.splitUpper = Pivot(spec.Name + "_SplitUp", frame, frame.position, frame.rotation);
            surface.splitLower = Pivot(spec.Name + "_SplitLo", frame, frame.position, frame.rotation);
            surface.maxSplit = Fs76Domain.SplitTravel;
            surface.splitDrag = Fs76Domain.SplitDrag;
            surface.yawSplitFactor = side;
        }
        flight.AddSurface(surface, elevon, side);
    }

    private static void FitTanks(Aircraft aircraft, Dictionary<string, AeroPart> parts)
    {
        FuelTank[] old = aircraft.GetComponentsInChildren<FuelTank>(true);
        string settings = JsonUtility.ToJson(old[0]);
        foreach ((string part, float kg) in Fs76Domain.Tanks)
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

    private static LandingGear FitGear(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes, Fs76Flight flight)
    {
        LandingGear nose = null;
        foreach (LandingGear leg in aircraft.GetComponentsInChildren<LandingGear>(true))
        {
            if (leg.steering || leg.name.IndexOf("_F", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                nose = leg;
                leg.steering = true;
                leg.braked = false;
                FitLeg(aircraft, leg, parts["Fuselage_F"], nodes, "Nose", "", new[] { "NoseDoor_L", "NoseDoor_R" }, -95f, Fs76Domain.NoseGear);
            }
            else
            {
                string side = leg.name.IndexOf("_L", StringComparison.OrdinalIgnoreCase) >= 0 ? "_L" : "_R";
                leg.steering = false;
                leg.braked = true;
                FitLeg(aircraft, leg, parts["Fuselage_A"], nodes, "Main", side, new[] { "MainDoor" + side }, -118f, Fs76Domain.MainGear);
            }
            flight.AddLeg(leg);
        }
        return nose;
    }

    private static void FitLeg(Aircraft aircraft, LandingGear leg, AeroPart host, Dictionary<string, Transform> nodes, string set, string side,
        string[] doors, float doorTurn, Fs76Domain.GearSpec spec)
    {
        Transform root = aircraft.transform, art = nodes[set + "Leg" + side], wheel = nodes[set + "Wheel" + side];
        Vector3 axle = wheel.position;
        // The game only folds a leg by a positive turn, which swings it aft. A basis facing backwards makes that forward.
        Transform basis = Pivot(art.name + "_Basis", host.transform, art.position, root.rotation * Quaternion.Euler(0f, spec.FoldDeg < 0f ? 180f : 0f, 0f));
        // A wheel tears off when its hinge leans more than 10 degrees, and -0.01 reads as 359.99.
        Transform hinge = Pivot(art.name + "_Hinge", basis, art.position, basis.rotation);
        hinge.localRotation = Quaternion.identity;
        Transform level = Pivot(art.name + "_Level", hinge, art.position, root.rotation);
        art.SetParent(hinge, true);
        Transform moving = Pivot(art.name + "_Axle", level, axle, root.rotation);
        nodes[set + "Piston" + side].SetParent(moving, true);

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
        leg.strutRotationTransform = moving;
        leg.strutRotation = 0f;
        leg.wheels = new[] { wheel };
        leg.joints = Array.Empty<LandingGear.IKJoint>();
        leg.movingParts = new[]
        {
            new GearPart { transform = nodes[set + "Jack" + side], target = nodes[set + "Jack" + side + "_Target"] },
            new GearPart { transform = nodes[set + "JackRod" + side], target = nodes[set + "JackRod" + side + "_Target"] },
        };
        leg.gearDoors = new List<LandingGear.GearDoor>();
        foreach (string name in doors)
        {
            Transform door = nodes[name];
            door.SetParent(Pivot(name + "_Frame", door.parent, door.position, door.rotation), true);
            leg.gearDoors.Add(new LandingGear.GearDoor { transform = door, closedAngle = Vector3.zero, openAngle = new Vector3(doorTurn, 0f, 0f) });
        }
        leg.wheelRadius = spec.Radius;
        leg.suspensionTravel = spec.Travel;
        leg.maxCompression = spec.MaxCompression;
        leg.springRate = spec.Spring;
        leg.dampingRate = spec.Damping;
        leg.contactArea = spec.ContactArea;
        leg.extendedDrag = set == "Nose" ? .3f : .5f;
        leg.steeringSpeed = 60f;
        leg.steeringLock = 0f; // Fs76Flight opens it by speed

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
        leg.foldDegrees = Mathf.Abs(spec.FoldDeg);
        leg.foldSpeed = leg.foldDegrees / Fs76Domain.GearSeconds;
    }

    // ---- engines ----

    private static void FitEngines(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes, Fs76Flight flight)
    {
        JetNozzle[] stock = aircraft.GetComponentsInChildren<JetNozzle>(true);
        if (stock.Length < 2) throw new InvalidOperationException("FS-76 donor needs two engines with a nozzle each.");
        var jets = new Turbojet[2];
        var nozzles = new JetNozzle[2];
        var glow = new Renderer[2];
        for (int i = 0; i < 2; i++)
        {
            string side = i == 0 ? "_L" : "_R";
            AeroPart engine = parts[Fs76Domain.EnginePart + side], tail = parts["Fuselage_A"];
            Turbojet jet = jets[i] = engine.GetComponent<Turbojet>();
            JetNozzle nozzle = nozzles[i] = stock[i];
            Vector3 exit = nodes["thrust_direction" + side].position;
            Transform rest = Pivot("Jet" + side, engine.transform, exit, aircraft.transform.rotation);
            Transform thrust = Pivot("JetAim" + side, rest, exit, rest.rotation);
            nozzle.transform.SetParent(thrust, false);
            nozzle.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            nozzle.part = engine;
            nozzle.turbojet = jet;
            nozzle.engine = jet.gameObject;
            nozzle.thrustTransform = thrust;
            nozzle.thrustProportion = 1f;
            nozzle.vectorTransforms = Array.Empty<Transform>();
            nozzle.afterburners = Array.Empty<JetNozzle.Afterburner>();
            // The donor's heat shimmer rode along with its nozzle, but was hidden with the rest of the donor's art.
            if (nozzle.heatHaze.system != null && nozzle.heatHaze.system.TryGetComponent(out ParticleSystemRenderer haze))
                haze.enabled = true;
            // The slot mixes the exhaust with cold bypass air over a wide, flat mouth.
            nozzle.IRMin *= .4f;
            nozzle.IRMax *= .4f;

            jet.maxThrust = Fs76Domain.ThrustN;
            jet.maxSpeed = Fs76Domain.ThrustFadeSpeed;
            jet.throttleRemap = new Vector2(0f, 1f);
            jet.fuelConsumptionMin = Fs76Domain.FuelIdle;
            jet.fuelConsumptionMax = Fs76Domain.FuelFull;
            jet.minDensity = .05f;
            jet.splitThrustFactor = 0f;
            jet.thrustVectoring = new Vector3(Fs76Domain.JetPitch, Fs76Domain.JetYaw, 0f);
            jet.thrustVectoringMaxAirspeed = 400f;
            var share = new List<Keyframe>();
            for (int k = 0; k < Fs76Domain.ThrustAltitude.Length; k++) share.Add(new Keyframe(Fs76Domain.ThrustAltitude[k], Fs76Domain.ThrustShare[k]));
            jet.altitudeThrust = Lines(share);
            jet.nozzles = new[] { nozzle };
            jet.vectoringTransforms = new[] { thrust };
            jet.criticalParts = new UnitPart[] { engine, tail };
            jet.controlInputs = aircraft.GetInputs();
            jet.startupRate = Mathf.Max(jet.startupRate, jet.maxRPM * .42f);
            jet.spoolRate = Mathf.Max(jet.spoolRate, jet.maxRPM * .8f);
            glow[i] = nodes["ExhaustGlow" + side].GetComponent<Renderer>();
        }
        aircraft.nozzles = nozzles;
        flight.AddEngines(jets[0], jets[1], glow);
    }

    // ---- equipment ----

    private static void FitSensorsAndLights(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes, LandingGear nose)
    {
        Transform root = aircraft.transform;
        AeroPart front = parts["Fuselage_F"], tail = parts["Fuselage_A"];
        Transform At(string name, Transform parent, Vector3 at, float pitch = 0f, float turn = 0f) =>
            Pivot(name, parent, root.TransformPoint(at), root.rotation * Quaternion.Euler(pitch, turn, 0f));

        Transform scanner = At("Scanner", front.transform, new Vector3(0f, 0f, 8.9f));
        Transform eye = Pivot("CamForward", front.transform, nodes["IRST"].position, root.rotation);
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
        camera.camMountLanding = At("CamLanding", front.transform, new Vector3(0f, -.62f, 5.2f), 10f);
        camera.camMountRear = At("CamRear", tail.transform, new Vector3(0f, .12f, -9.0f), 0f, 180f);

        LaserDesignator laser = aircraft.GetComponentInChildren<LaserDesignator>(true);
        if (laser != null)
        {
            laser.unitPart = front;
            laser.transform.SetParent(eye, false);
            laser.transform.localPosition = Vector3.zero;
        }
        RadarLocator locator = aircraft.GetComponentInChildren<RadarLocator>(true);
        if (locator != null) locator.essentialParts = new UnitPart[] { parts["Fuselage_M"], front };

        Transform Flare(string name, float side) => Pivot(name, tail.transform, root.TransformPoint(new Vector3(side * 1.1f, -.28f, -5.2f)),
            Quaternion.LookRotation(root.TransformDirection(new Vector3(side * .45f, -.75f, -.5f)), root.up));
        foreach (Countermeasure counter in aircraft.GetComponentsInChildren<Countermeasure>(true))
        {
            counter.aircraft = aircraft;
            if (!(counter is FlareEjector flares)) continue;
            flares.ammo = flares.maxAmmo = Fs76Domain.Flares;
            flares.flareDoors = Array.Empty<FlareEjector.FlareDoor>();
            flares.ejectionPoints = new[]
            {
                new FlareEjector.EjectionPoint { part = tail, transform = Flare("Flare_L", -1f) },
                new FlareEjector.EjectionPoint { part = tail, transform = Flare("Flare_R", 1f) },
            };
        }

        NavLights lamps = aircraft.GetComponentInChildren<NavLights>(true);
        foreach (NavLights.NavLight old in lamps.navLights)
            foreach (GameObject shine in old.objects)
                if (shine != null) shine.SetActive(false);
        lamps.aircraft = aircraft;
        var lit = new List<NavLights.NavLight>
        {
            Lamp(nodes["NavLight_L"], parts["Wing_L"], new Color(1f, .08f, .04f), null),
            Lamp(nodes["NavLight_R"], parts["Wing_R"], new Color(.04f, 1f, .16f), null),
            Lamp(nodes["NavLight_Tail"], tail, new Color(1f, .94f, .84f), null),
            Lamp(At("LandingLight", nose.transform, new Vector3(0f, -.95f, 3.85f), 6f), front, Color.white, nose),
        };
        // The lenses in the skin go dark with the nav lights. Skin meshes only: the cockpit's lamps are lit by other things.
        foreach (Transform node in nodes.Values)
        {
            if (!node.TryGetComponent(out MeshRenderer art)) continue;
            Material[] worn = art.sharedMaterials;
            int slot = Array.FindIndex(worn, m => m != null && m.name == "FS76_Lamp");
            if (slot < 0 || !Array.Exists(worn, m => m != null && m.name == "FS76_Skin")) continue;
            lit.Add(new NavLights.NavLight
            {
                objects = new[] { AirframeLampGlass.Fit(art, slot, Fs76Visuals.DarkLens(worn[slot])) },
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
        wire.gLimitPositive = Fs76Domain.FightG;
        wire.cornerSpeed = Fs76Domain.CornerSpeed;
        wire.takeoffSpeed = Fs76Domain.TakeoffSpeed - 10f;
        wire.alphaLimiter = 24f;
        wire.noseGear = nose;
        // This wide body answers a change of pitch twice as late as the donor; with its gains the AI swings around the glide path into the runway.
        aircraft.GetComponentInChildren<Autopilot>(true).forwardFlightController.pitchFlightPID = new PIDFactors(.15f, .02f, .06f);
    }
}

internal static class Fs76Hangars
{
    internal static void Include(Hangar hangar)
    {
        AircraftDefinition aircraft = Fs76Template.Definition;
        AircraftDefinition[] available = hangar != null ? hangar.availableAircraft : null;
        if (aircraft == null || available == null) return;
        // No tail hook: an FS-76 launched from a ship could never land on it again.
        bool allowed = MissionProfile.AllowsModule(Fs76Domain.Subsystem) && !(hangar.attachedUnit is Ship) &&
            Array.Exists(available, d => d != null && d.jsonKey == Fs76Domain.DonorKey);
        hangar.availableAircraft = AirframeAvailability.SetListed(available, aircraft, allowed);
    }

    internal static void MatchSupply(FactionHQ hq)
    {
        if (MissionProfile.AllowsModule(Fs76Domain.Subsystem)) AirframeSupply.Match(hq, Fs76Template.Definition, Fs76Domain.DonorKey);
    }
}
