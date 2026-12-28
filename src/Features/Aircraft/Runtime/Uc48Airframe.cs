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

/// <summary>Makes the UC-48 Bustard out of the game's Cricket: own model and parts, a second engine, fixed gear and a hold.</summary>
internal static class Uc48Template
{
    internal const string Key = Uc48Domain.JsonKey;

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
        if (encyclopedia == null || !MissionProfile.AllowsModule(Uc48Domain.Subsystem) || !Uc48Visuals.HasBundlePrefab) return;
        if (Definition == null || Definition.unitPrefab == null)
        {
            if (!Encyclopedia.Lookup.TryGetValue(Uc48Domain.DonorKey, out UnitDefinition stock) ||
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
        Debug.Log("[UC48] Registered " + Definition.unitName + " (" + Key + ") from donor " + Uc48Domain.DonorKey + ".");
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
        Uc48Visuals.Release();
    }

    private static void Build(Encyclopedia encyclopedia, AircraftDefinition donor)
    {
        // A build that failed earlier leaves a half-made prefab behind.
        if (prefabHolder != null) Object.DestroyImmediate(prefabHolder);
        prefabHolder = new GameObject("Uc48PrefabHolder");
        prefabHolder.SetActive(false);
        Object.DontDestroyOnLoad(prefabHolder);

        GameObject prefab = Object.Instantiate(donor.unitPrefab, prefabHolder.transform, false);
        prefab.name = Key;
        prefab.GetComponent<NetworkIdentity>().PrefabHash = Uc48Domain.PrefabHash;
        Aircraft aircraft = prefab.GetComponent<Aircraft>();
        AircraftDefinition definition = Describe(donor, prefab);
        AircraftParameters parameters = definition.aircraftParameters;
        ((Unit)aircraft).definition = definition;

        Dictionary<string, Transform> nodes = Uc48Visuals.InstallModel(aircraft);
        Dictionary<string, AeroPart> parts = BuildParts(aircraft, parameters, nodes);
        LandingGear nose = FitGear(aircraft, parts, nodes);
        Uc48Flight flight = prefab.AddComponent<Uc48Flight>();
        ConstantSpeedProp[] props = Uc48Propulsion.Fit(aircraft, parts, nodes);
        FitSensorsAndLights(aircraft, parts, nodes, nose);
        TuneAutopilot(aircraft, nose);
        Uc48Weapons.Fit(encyclopedia, aircraft, parameters, nodes);
        Uc48Cockpit.Fit(encyclopedia, aircraft, parameters, parts, nodes, props);
        Uc48Visuals.Paint(aircraft, donor.aircraftParameters, parameters);
        flight.Bind(aircraft, parts, nodes, nose, props);

        AirframeEffects.ShowDonorParticles(aircraft);
        AirframeEffects.RehomeVapour(aircraft, "wingtipvortex_L", "Wing_Outer_L", new Vector3(.02f, .5f, .1f));
        AirframeEffects.RehomeVapour(aircraft, "wingtipvortex_R", "Wing_Outer_R", new Vector3(.98f, .5f, .1f));
        AirframeHitboxes.Wire(aircraft);
        prefab.AddComponent<Cb43CollisionFilter>().Configure(aircraft);

        definition.mass = 0f;
        foreach (AeroPart part in parts.Values) definition.mass += part.mass;
        Definition = definition;
    }

    private static AircraftDefinition Describe(AircraftDefinition donor, GameObject prefab)
    {
        AircraftDefinition d = Object.Instantiate(donor);
        d.name = d.jsonKey = d.WorkshopTag = Key;
        d.unitName = Uc48Domain.UnitName;
        d.code = Uc48Domain.Code;
        d.bogeyName = "Light Transport";
        d.description =
            "Light utility freighter that lives in a fighter shelter. Eight folding propellers blow the whole wing for take-offs and " +
            "landings on a few hundred metres of road. The hold takes sixteen paratroopers, supply pallets or a Hexhound over the rear " +
            "ramp, and four pylons and a pair of door guns let it fight for the strip it has just landed on.";
        d.radarSize = Uc48Domain.RadarSize;
        d.value = Uc48Domain.ValueM;
        d.captureCapacity = (int)Uc48Domain.CaptureCapacity;
        d.roleIdentity = new RoleIdentity { antiSurface = .7f, antiAir = .15f };
        d.spawnOffset = new Vector3(0f, Uc48Domain.OriginZ, Uc48Domain.SpawnForward);
        d.restRotation = Vector3.zero;
        d.length = Uc48Domain.LengthM;
        d.width = Uc48Domain.SpanM;
        d.height = Uc48Domain.HeightM;
        d.unitPrefab = prefab;
        d.aircraftInfo.emptyWeight = Uc48Domain.EmptyKg;
        d.aircraftInfo.maxWeight = Uc48Domain.MaxKg;
        d.aircraftInfo.maxSpeed = Uc48Domain.MaxSpeedMs * 3.6f;
        d.aircraftInfo.stallSpeed = Uc48Domain.StallKmh;
        d.aircraftInfo.maneuverability = Uc48Domain.Maneuverability;

        AircraftParameters p = Object.Instantiate(donor.aircraftParameters);
        p.name = Key + "_Parameters";
        p.aircraftName = Uc48Domain.UnitName;
        p.rankRequired = 0;
        p.aircraftGLimit = Uc48Domain.GLimit;
        p.DefaultFuelLevel = .5f;
        p.maxSpeed = Uc48Domain.MaxSpeedMs;
        p.takeoffSpeed = Uc48Domain.TakeoffSpeed;
        p.takeoffDistance = Uc48Domain.TakeoffDistance;
        p.approachSpeed = Uc48Domain.ApproachSpeed;
        p.landingSpeed = Uc48Domain.LandingSpeed;
        p.shortLandingSpeed = Uc48Domain.ShortLandingSpeed;
        p.turningRadius = Uc48Domain.TurningRadius;
        p.cornerSpeed = Uc48Domain.CornerSpeed;
        p.PIDReferenceAirspeed = Uc48Domain.CornerSpeed;
        p.groundTurningRadius = 12f;
        Array.Resize(ref p.airfoils, p.airfoils.Length + 1);
        p.airfoils[p.airfoils.Length - 1] = WingChart();
        d.aircraftParameters = p;
        return d;
    }

    // The game reads its charts at minus the angle of attack and turns the sign of the lift again.
    private static Airfoil WingChart()
    {
        var lift = new List<Keyframe>();
        var drag = new List<Keyframe>();
        for (int i = -Uc48Domain.FoilDeg.Length + 1; i < Uc48Domain.FoilDeg.Length; i++)
        {
            float x = Math.Sign(i) * Uc48Domain.FoilDeg[Math.Abs(i)] * Mathf.Deg2Rad;
            lift.Add(new Keyframe(x, Math.Sign(i) * Uc48Domain.FoilLift[Math.Abs(i)]));
            drag.Add(new Keyframe(x, Uc48Domain.FoilDrag[Math.Abs(i)]));
        }
        return new Airfoil { name = "UC48_wing", liftCoef = Lines(lift), dragCoef = Lines(drag) };
    }

    private static AnimationCurve Lines(List<Keyframe> points)
    {
        Keyframe[] keys = points.ToArray();
        for (int i = 1; i < keys.Length; i++)
            keys[i - 1].outTangent = keys[i].inTangent = (keys[i].value - keys[i - 1].value) / (keys[i].time - keys[i - 1].time);
        return new AnimationCurve(keys);
    }

    // ---- parts ----

    private static Vector3 Place(in Uc48Domain.PartSpec p) => new(p.Y, p.Z - Uc48Domain.OriginZ, Uc48Domain.OriginX - p.X);

    private static Dictionary<string, AeroPart> BuildParts(Aircraft aircraft, AircraftParameters parameters, Dictionary<string, Transform> nodes)
    {
        Transform root = aircraft.transform;
        AeroPart body = aircraft.GetComponent<AeroPart>();
        AeroPart[] donorParts = aircraft.GetComponentsInChildren<AeroPart>(true);
        AeroPart Donor(string name)
        {
            AeroPart found = Array.Find(donorParts, p => p.name == name);
            return found != null ? found : body;
        }
        AudioClip tear = Donor("nose").Joints[0].breakSound;
        GameObject hub = Donor("propHub").gameObject;
        foreach (ControlSurface old in aircraft.GetComponentsInChildren<ControlSurface>(true)) Object.DestroyImmediate(old);
        foreach (HighLiftDevice old in aircraft.GetComponentsInChildren<HighLiftDevice>(true)) Object.DestroyImmediate(old);

        var parts = new Dictionary<string, AeroPart>(StringComparer.Ordinal);
        foreach (Uc48Domain.PartSpec spec in Uc48Domain.Parts)
        {
            AeroPart part = body;
            if (spec.Parent != null)
            {
                Transform parent = parts[spec.Parent].transform;
                GameObject host;
                if (spec.Name.StartsWith("Prop_", StringComparison.Ordinal)) host = Object.Instantiate(hub, parent, false);
                else
                {
                    host = new GameObject { layer = body.gameObject.layer };
                    host.transform.SetParent(parent, false);
                }
                host.name = spec.Name;
                host.transform.SetPositionAndRotation(root.TransformPoint(Place(spec)), root.rotation);
                if (!host.TryGetComponent(out part)) part = host.AddComponent<AeroPart>();
                // The game moves loose parts about this point; without one it would take the middle of the hull meshes.
                part.centerOfMass = host.transform;
                nodes[ArtNode(spec.Name)].SetParent(host.transform, true);
            }
            else
            {
                part.centerOfMass = new GameObject("CenterOfMass").transform;
                part.centerOfMass.SetParent(root, false);
                part.centerOfMass.localPosition = Place(spec);
            }
            parts.Add(spec.Name, part);

            part.parentUnit = aircraft;
            part.criticalPart = spec.Name == "Fuselage_Cockpit";
            part.mass = part.baseMass = spec.Kg;
            part.hitPoints = 100f;
            part.integrityThreshold = -50f;
            AeroPart stock = Donor(spec.Toughness);
            part.armorProperties = stock.armorProperties;
            part.impactDamage = stock.impactDamage;
            part.hitSound = stock.hitSound;
            part.damageEffects = stock.damageEffects;
            part.disintegrationEffects = stock.disintegrationEffects;
            part.disintegrateObjects = Array.Empty<GameObject>();
            part.collisionExtents = AddHulls(spec.Name, part, nodes);
            FitWing(spec, part, parameters.airfoils.Length - 1);
            part.structuralThreshold = part == body ? 0f : part.criticalPart ? 12f : part.GetComponent<ControlSurface>() != null ? 28f : 18f;
            part.Joints = part == body ? Array.Empty<PartJoint>() : new[]
            {
                new PartJoint
                {
                    connectedPart = parts[spec.Parent], solverIterations = 12, breakForce = spec.JointN, breakTorque = spec.JointN,
                    anchor = part.transform, breakSound = tear,
                },
            };
        }

        foreach (Collider old in body.GetComponents<Collider>()) Object.DestroyImmediate(old);
        foreach (AeroPart old in donorParts)
        {
            if (old == body) continue;
            foreach (Collider hull in old.GetComponents<Collider>()) Object.DestroyImmediate(hull);
            Object.DestroyImmediate(old);
        }
        FitTanks(aircraft, parts);
        return parts;
    }

    // Two flaps and the propellers go by the name of the first joint that carries their art.
    private static string ArtNode(string part) =>
        part.StartsWith("Flap_", StringComparison.Ordinal) ? part.Insert(part.Length - 2, "_Fore")
        : part.StartsWith("Prop_", StringComparison.Ordinal) ? part.Replace("Prop_", "PropHub_")
        : part;

    // Hulls stay on the model's own nodes, so those of the ramp and the flaps turn with them.
    private static Vector3 AddHulls(string name, AeroPart part, Dictionary<string, Transform> nodes)
    {
        var box = new Bounds(part.transform.position, Vector3.zero);
        foreach (KeyValuePair<string, Transform> node in nodes)
        {
            if (!node.Key.StartsWith(name + "_Collider", StringComparison.Ordinal)) continue;
            Mesh mesh = node.Value.GetComponent<MeshFilter>().sharedMesh;
            MeshCollider hull = node.Value.gameObject.AddComponent<MeshCollider>();
            hull.convex = true;
            hull.sharedMesh = mesh;
            for (int i = 0; i < 8; i++)
                box.Encapsulate(node.Value.TransformPoint(mesh.bounds.center + Vector3.Scale(mesh.bounds.extents,
                    new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1))));
        }
        return Vector3.Max(box.extents, Vector3.one * .3f);
    }

    private static void FitWing(in Uc48Domain.PartSpec spec, AeroPart part, int wingChart)
    {
        part.SetWingArea(spec.WingArea);
        part.dragArea = spec.DragArea;
        part.streamlining = 0f;
        part.airflowChanneling = 0f;
        part.centerOfLift = Vector3.zero;
        part.airfoil = spec.WingFoil ? wingChart : 0;

        // Lift acts along this frame's up. On a control surface it is the hinge, which the game turns; the rig copies its angle.
        Transform frame = new GameObject(spec.Name + "_Frame").transform;
        frame.SetParent(part.transform, false);
        frame.localRotation = spec.WingFoil ? Quaternion.Euler(-Uc48Domain.IncidenceDeg, 0f, 0f)
            : spec.Name == "Fin" || spec.Name == "Rudder" ? Quaternion.LookRotation(Vector3.forward, Vector3.left)
            : Quaternion.identity;
        part.liftNormal = frame;

        float pitch = 0f, roll = 0f, yaw = 0f;
        switch (spec.Name)
        {
            case "Elevator_L": case "Elevator_R": pitch = -Uc48Domain.TailTravel; break;
            case "Rudder": yaw = -Uc48Domain.TailTravel; break;
            case "Flap_Out_L": roll = -Uc48Domain.AileronTravel; break;
            case "Flap_Out_R": roll = Uc48Domain.AileronTravel; break;
            default: return;
        }
        ControlSurface surface = part.gameObject.AddComponent<ControlSurface>();
        surface.attachedSurface = part;
        surface.visibleMesh = frame.gameObject;
        surface.pitchRange = pitch;
        surface.rollRange = roll;
        surface.yawRange = yaw;
        surface.servoSpeed = 70f;
    }

    private static void FitTanks(Aircraft aircraft, Dictionary<string, AeroPart> parts)
    {
        FuelTank[] old = aircraft.GetComponentsInChildren<FuelTank>(true);
        string settings = JsonUtility.ToJson(aircraft.GetComponent<FuelTank>());
        foreach ((string part, float kg) in Uc48Domain.Tanks)
        {
            FuelTank tank = parts[part].gameObject.AddComponent<FuelTank>();
            JsonUtility.FromJsonOverwrite(settings, tank);
            tank.aircraft = aircraft;
            tank.part = parts[part];
            tank.connectedTanks = Array.Empty<FuelTank>();
            tank.fuelCapacity = tank.fuelMass = kg;
        }
        foreach (FuelTank tank in old) Object.DestroyImmediate(tank);
        aircraft.GetFuelTanks().Clear();
        aircraft.RecalcFuelCapacity();
    }

    // ---- gear ----

    private static LandingGear FitGear(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        LandingGear nose = null;
        foreach (LandingGear leg in aircraft.GetComponentsInChildren<LandingGear>(true))
        {
            if (leg.steering) nose = leg;
            string side = leg.name.Substring(leg.name.Length - 2);
            FitLeg(aircraft, leg, parts[leg.steering ? "Fuselage_Nose" : "Stub" + side], nodes[leg.steering ? "NoseFork" : "MainAxle" + side],
                nodes[leg.steering ? "NoseWheel" : "MainWheel" + side], leg.steering ? Uc48Domain.NoseGear : Uc48Domain.MainGear);
        }
        return nose;
    }

    private static void FitLeg(Aircraft aircraft, LandingGear leg, AeroPart host, Transform art, Transform wheel, Uc48Domain.GearSpec spec)
    {
        Transform root = aircraft.transform;
        Vector3 axle = wheel.position;
        Transform Pivot(string name, Transform parent, Vector3 at)
        {
            Transform t = new GameObject(name) { layer = host.gameObject.layer }.transform;
            t.SetParent(parent, false);
            t.SetPositionAndRotation(at, root.rotation);
            return t;
        }

        // A wheel tears off when its hinge leans more than 10 degrees, and -0.01 reads as 359.99.
        Transform mount = Pivot(art.name + "_Mount", host.transform, axle);
        mount.localRotation = Quaternion.identity;
        Transform moving = Pivot(art.name + "_Axle", mount, axle);
        foreach (Animator old in leg.GetComponentsInChildren<Animator>(true)) old.enabled = false;
        leg.transform.SetParent(mount, false);
        leg.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        art.SetParent(moving, true);

        BoxCollider wreck = moving.gameObject.AddComponent<BoxCollider>();
        wreck.size = new Vector3(.25f, 2f * spec.Radius, 2f * spec.Radius);
        wreck.enabled = false;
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
        leg.wheelRadius = spec.Radius;
        leg.suspensionTravel = spec.Travel;
        leg.maxCompression = spec.MaxCompression;
        leg.springRate = spec.Spring;
        leg.dampingRate = spec.Damping;
        leg.contactArea = spec.ContactArea;
        leg.extendedDrag = host.dragArea;
        leg.steeringLock = 0f; // Uc48Flight opens it by speed

        Transform stop = Pivot(art.name + "_Stop", mount, axle + root.up * (spec.Travel - spec.Radius - spec.Sag));
        leg.bumpStop = stop.gameObject;
        leg.castPoint = stop;
        leg.dust.transform.SetParent(moving, true);
        leg.dust.transform.position = axle - root.up * spec.Radius;
        if (leg.dust.TryGetComponent(out ParticleSystemRenderer dust)) dust.enabled = true;

        // The legs never fold (Uc48FixedGearPatch); the angle only times the switch between the landing and the cruise state.
        leg.gearHinge = mount;
        leg.hingeBaseAngles = Vector3.zero;
        leg.hingeFoldMotion = Vector3.zero;
        leg.foldDegrees = .01f;
        leg.foldSpeed = 1f;
    }

    // ---- equipment ----

    private static void FitSensorsAndLights(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes, LandingGear nose)
    {
        AeroPart front = parts["Fuselage_Nose"];
        Transform eye = nodes["CamForward"];
        eye.rotation = aircraft.transform.rotation;
        foreach (TargetDetector detector in aircraft.GetComponentsInChildren<TargetDetector>(true))
        {
            detector.part = front;
            detector.scanner = eye;
        }

        TargetCam camera = aircraft.GetComponentInChildren<TargetCam>(true);
        Transform landing = camera.camMountLanding, rear = camera.camMountRear;
        camera.transform.SetParent(eye, false);
        camera.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        camera.attachedPart = front;
        camera.currentMount = camera.camMountForward = eye;
        landing.SetParent(front.transform, false);
        landing.SetPositionAndRotation(eye.position, aircraft.transform.rotation * Quaternion.Euler(10f, 0f, 0f));
        rear.SetParent(nodes["CamRear"], false);
        rear.localPosition = Vector3.zero;
        rear.rotation = aircraft.transform.rotation * Quaternion.Euler(0f, 180f, 0f);
        aircraft.GetComponentInChildren<LaserDesignator>(true).unitPart = front;

        FlareEjector flares = aircraft.GetComponentInChildren<FlareEjector>(true);
        flares.ammo = Uc48Domain.Flares;
        flares.ejectionPoints = new[]
        {
            new FlareEjector.EjectionPoint { part = parts["Nacelle_L"], transform = nodes["Flare_L"] },
            new FlareEjector.EjectionPoint { part = parts["Nacelle_R"], transform = nodes["Flare_R"] },
        };

        foreach (NavLights.NavLight lamp in aircraft.GetComponentInChildren<NavLights>(true).navLights)
        {
            GameObject shine = lamp.objects[0];
            if (shine.name == "gearlight_F")
            {
                Mount(shine, nodes["LandingLight"]);
                lamp.renderer.enabled = true;
                lamp.part = front;
                lamp.gear = nose;
                continue;
            }
            // The model has its own lenses, so only the glow of the stock lamps moves over.
            string side = lamp.renderer.name == "navLight_L" ? "_L" : "_R";
            Transform glow = lamp.renderer.transform.Find(side == "_L" ? "navlight_L_effects" : "navlight_R_effects");
            Mount(glow.gameObject, nodes["NavLight" + side]);
            foreach (ParticleSystemRenderer r in glow.GetComponentsInChildren<ParticleSystemRenderer>(true)) r.enabled = true;
            lamp.renderer = null;
            lamp.objects = new[] { glow.gameObject };
            lamp.part = parts["Wing_Outer" + side];
        }

        static void Mount(GameObject lamp, Transform anchor)
        {
            Quaternion aim = lamp.transform.rotation;
            lamp.transform.SetParent(anchor, false);
            lamp.transform.localPosition = Vector3.zero;
            lamp.transform.rotation = aim;
        }

        foreach (GameObject prop in aircraft.groundEquipment) prop.SetActive(false);
        aircraft.groundEquipment = Array.Empty<GameObject>();
    }

    private static void TuneAutopilot(Aircraft aircraft, LandingGear nose)
    {
        ControlsFilter.FlyByWire wire = aircraft.GetComponentInChildren<ControlsFilter>(true).flyByWire;
        wire.gLimitPositive = 3.5f;
        wire.cornerSpeed = Uc48Domain.CornerSpeed;
        wire.takeoffSpeed = Uc48Domain.TakeoffSpeed - 2f;
        wire.alphaLimiter = 11f;
        wire.noseGear = nose;
        aircraft.GetComponentInChildren<AutopilotPlane>(true).bankLimit = 60f;
    }
}

internal static class Uc48Hangars
{
    internal static void Include(Hangar hangar)
    {
        AircraftDefinition aircraft = Uc48Template.Definition;
        AircraftDefinition[] available = hangar != null ? hangar.availableAircraft : null;
        if (aircraft == null || available == null) return;
        bool allowed = MissionProfile.AllowsModule(Uc48Domain.Subsystem) &&
            Array.Exists(available, d => d != null && d.jsonKey == Uc48Domain.ShelterGuestKey);
        hangar.availableAircraft = AirframeAvailability.SetListed(available, aircraft, allowed);
    }

    internal static void MatchSupply(FactionHQ hq)
    {
        if (MissionProfile.AllowsModule(Uc48Domain.Subsystem)) AirframeSupply.Match(hq, Uc48Template.Definition, Uc48Domain.DonorKey);
    }
}

