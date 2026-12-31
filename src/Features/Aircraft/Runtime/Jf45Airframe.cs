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

/// <summary>Makes the JF-45 Lanner out of the game's Revoker: own model, parts, surfaces, legs and stores, the donor's engine twice, its
/// sensors and its seat.</summary>
internal static class Jf45Template
{
    internal const string Key = Jf45Domain.JsonKey;

    private static NetworkManagerNuclearOption registeredManager;
    private static Encyclopedia catalogue;

    internal static AircraftDefinition Definition { get; private set; }

    internal static void Unlist(Encyclopedia encyclopedia) =>
        AirframePrefabBank.UnlistFromCatalogue(encyclopedia, Key, Definition);

    internal static void Register(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null || !MissionProfile.AllowsModule(Jf45Domain.Subsystem) || !Jf45Visuals.HasBundlePrefab) return;
        if (Definition == null || Definition.unitPrefab == null)
        {
            if (!AirframePrefabBank.TryResolveDonor(Jf45Domain.DonorKey, out AircraftDefinition donor)) return;
            Build(encyclopedia, donor);
        }
        if (Definition == null) return;
        catalogue = encyclopedia;

        AirframePrefabBank.RegisterInCatalogue(encyclopedia, Definition, ref registeredManager);
        Debug.Log("[JF45] Registered " + Definition.unitName + " (" + Key + ") from donor " + Jf45Domain.DonorKey + ".");
    }

    internal static void Reset()
    {
        AircraftDefinition def = Definition;
        AirframePrefabBank.Teardown(ref catalogue, ref def, Key, ref registeredManager);
        Definition = null;
        Jf45Visuals.Release();
    }

    private static void Build(Encyclopedia encyclopedia, AircraftDefinition donor)
    {
        GameObject prefab = Object.Instantiate(donor.unitPrefab, AirframePrefabBank.Root, false);
        prefab.name = Key;
        prefab.GetComponent<NetworkIdentity>().PrefabHash = Jf45Domain.PrefabHash;
        Aircraft aircraft = prefab.GetComponent<Aircraft>();
        AircraftDefinition definition = Describe(donor, prefab);
        AircraftParameters parameters = definition.aircraftParameters;
        ((Unit)aircraft).definition = definition;

        Dictionary<string, Transform> nodes = Jf45Visuals.InstallModel(aircraft);
        Jf45Systems systems = prefab.AddComponent<Jf45Systems>();
        Dictionary<string, AeroPart> parts = BuildParts(aircraft, parameters, nodes, Jf45Domain.Parts, Jf45Domain.Tanks);
        LandingGear nose = FitGear(aircraft, parts, nodes, systems);
        Turbojet[] jets = FitEngines(aircraft, parts, nodes, systems);
        FitSensors(aircraft, parts, nodes);
        TuneAutopilot(aircraft, nose);
        Jf45Weapons.Fit(encyclopedia, aircraft, parameters, parts, nodes, systems);
        systems.Bind(aircraft, parts, nodes);
        Jf45Cockpit.Fit(aircraft, parameters, parts["Fuselage_F"], nodes, jets);
        Jf45Visuals.Paint(aircraft, parameters);
        FitLamps(aircraft, nodes);

        AirframeSound.Give(aircraft, "jf45");
        AirframeEffects.ShowDonorParticles(aircraft);
        AirframeEffects.RehomeVapour(aircraft, "wingtipvortex_L", "WingTip_L", new Vector3(.02f, .5f, .2f));
        AirframeEffects.RehomeVapour(aircraft, "wingtipvortex_R", "WingTip_R", new Vector3(.98f, .5f, .2f));
        AirframeEffects.RehomeVapour(aircraft, "wingVapor_L", "Wing_L", new Vector3(.6f, .9f, .6f));
        AirframeEffects.RehomeVapour(aircraft, "wingVapor_R", "Wing_R", new Vector3(.4f, .9f, .6f));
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
        d.unitName = Jf45Domain.UnitName;
        d.code = Jf45Domain.Code;
        d.bogeyName = "Unknown Contact";
        d.description =
            "A twin-engine fighter-bomber that militias bought through brokers and kept alive with borrowed parts. BDF and PALA now both " +
            "fly it. It is built for short, broken strips: tall legs with thick tyres, foreplanes that stand on edge to brake, and " +
            "a brake chute in the tail. Clean, with missiles in the bay, it is hard to see on radar; with its six pylons loaded it carries " +
            "six tonnes and hides nothing. Flat nozzles turn the thrust up and down, a 27 mm gun sits in the port shoulder.";
        d.radarSize = Jf45Domain.RadarClean;
        d.value = Jf45Domain.ValueM;
        d.armorTier = Jf45Domain.ArmorTier;
        d.roleIdentity = new RoleIdentity { antiSurface = .7f, antiAir = .8f };
        d.spawnOffset = new Vector3(0f, Jf45Domain.OriginHeight + .05f, 0f);
        d.restRotation = Vector3.zero;
        d.length = Jf45Domain.LengthM;
        d.width = Jf45Domain.SpanM;
        d.height = Jf45Domain.HeightM;
        d.unitPrefab = prefab;
        d.aircraftInfo.emptyWeight = Jf45Domain.EmptyKg;
        d.aircraftInfo.maxWeight = Jf45Domain.MaxKg;
        d.aircraftInfo.maxSpeed = Jf45Domain.MaxSpeedMs * 3.6f;
        d.aircraftInfo.stallSpeed = Jf45Domain.StallKmh;
        d.aircraftInfo.maneuverability = Jf45Domain.Maneuverability;

        AircraftParameters p = Object.Instantiate(donor.aircraftParameters);
        p.name = Key + "_Parameters";
        p.aircraftName = Jf45Domain.UnitName;
        p.aircraftGLimit = Jf45Domain.GLimit;
        p.maxSpeed = Jf45Domain.MaxSpeedMs;
        p.takeoffSpeed = Jf45Domain.TakeoffSpeed;
        p.takeoffDistance = Jf45Domain.TakeoffDistance;
        p.approachSpeed = Jf45Domain.ApproachSpeed;
        p.landingSpeed = p.shortLandingSpeed = Jf45Domain.LandingSpeed;
        p.turningRadius = Jf45Domain.TurningRadius;
        p.cornerSpeed = Jf45Domain.AiCornerSpeed;
        p.PIDReferenceAirspeed = Jf45Domain.CornerSpeed;
        Array.Resize(ref p.airfoils, p.airfoils.Length + 1);
        p.airfoils[p.airfoils.Length - 1] = WingChart("JF45_wing", Jf45Domain.FoilDeg, Jf45Domain.FoilLift, Jf45Domain.FoilDrag);
        d.aircraftParameters = p;
        return d;
    }

    // The game reads its charts at minus the angle of attack and turns the sign of the lift again.
    internal static Airfoil WingChart(string name, float[] deg, float[] lifts, float[] drags)
    {
        var lift = new List<Keyframe>();
        var drag = new List<Keyframe>();
        for (int i = -deg.Length + 1; i < deg.Length; i++)
        {
            float x = Math.Sign(i) * deg[Math.Abs(i)] * Mathf.Deg2Rad;
            lift.Add(new Keyframe(x, Math.Sign(i) * lifts[Math.Abs(i)]));
            drag.Add(new Keyframe(x, drags[Math.Abs(i)]));
        }
        return new Airfoil { name = name, liftCoef = Lines(lift), dragCoef = Lines(drag) };
    }

    private static AnimationCurve Lines(List<Keyframe> points)
    {
        Keyframe[] keys = points.ToArray();
        for (int i = 1; i < keys.Length; i++)
            keys[i - 1].outTangent = keys[i].inTangent = (keys[i].value - keys[i - 1].value) / (keys[i].time - keys[i - 1].time);
        return new AnimationCurve(keys);
    }

    private static Transform Pivot(string name, Transform parent, Vector3 at, Quaternion turn) => Fs76Template.Pivot(name, parent, at, turn);

    /// <summary>A frame whose right is <paramref name="right"/> and whose up is as near to <paramref name="up"/> as that allows.</summary>
    internal static Quaternion Frame(Vector3 right, Vector3 up)
    {
        Vector3 forward = Vector3.Cross(right, up).normalized;
        return Quaternion.LookRotation(forward, Vector3.Cross(forward, right));
    }

    // ---- parts ----

    internal delegate void WingFitter(in Jf45Domain.PartSpec spec, AeroPart part, int chart, Dictionary<string, Transform> nodes);

    /// <summary>Takes the donor's parts away and builds those of <paramref name="layout"/>, the art of each on it. Hinged parts keep their
    /// art where it is: <paramref name="fitWing"/> hangs it on a hinge.</summary>
    internal static Dictionary<string, AeroPart> BuildParts(Aircraft aircraft, AircraftParameters parameters, Dictionary<string, Transform> nodes,
        Jf45Domain.PartSpec[] layout, (string part, float kg)[] tanks, Func<string, bool> hinged = null, WingFitter fitWing = null)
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
        DestroyAll<ControlSurface>(aircraft);
        DestroyAll<HighLiftDevice>(aircraft);
        DestroyAll<Airbrake>(aircraft);
        DestroyAll<BayDoor>(aircraft);
        foreach (Gun old in aircraft.GetComponentsInChildren<Gun>(true)) Object.DestroyImmediate(old.gameObject);

        bool Moves(in Jf45Domain.PartSpec part) => hinged != null ? hinged(part.Name) : Hinged(part);
        var parts = new Dictionary<string, AeroPart>(StringComparer.Ordinal);
        foreach (Jf45Domain.PartSpec spec in layout)
        {
            Vector3 spot = root.TransformPoint(new Vector3(spec.X, spec.Y, spec.Z));
            bool engine = spec.Name.StartsWith(Jf45Domain.EnginePart, StringComparison.Ordinal);
            AeroPart part = body;
            // The game moves loose parts about this point; without one it would take the middle of the hull meshes.
            if (spec.Parent == null) part.centerOfMass = Pivot("CenterOfMass", root, spot, root.rotation);
            else
            {
                Transform host = Pivot(spec.Name, parts[spec.Parent].transform, spot, root.rotation);
                part = host.gameObject.AddComponent<AeroPart>();
                part.centerOfMass = host;
                // The engine's own art is its nozzle, which leaves with it.
                Transform art = nodes[engine ? spec.Name.Replace(Jf45Domain.EnginePart, "Nozzle") : spec.Name];
                if (!Moves(spec)) art.SetParent(host, true);
            }
            parts.Add(spec.Name, part);

            AeroPart stock = Donor(spec.Name == "Fuselage_F" ? "cockpit" : engine || spec.Name == "Fuselage_A" ? "tail" : spec.X != 0f ? "wing" : body.name);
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
            (fitWing ?? FitWing)(spec, part, parameters.airfoils.Length - 1, nodes);
            Cb43Template.ApplyDurability(new Cb43Domain.PartSpec(spec.Name, spec.Parent, spec.Kg, part.criticalPart, spec.ArmourMm, 1.15f, 1.15f),
                part, body, Moves(spec) ? .65f : part.criticalPart ? 1.15f : .88f);
            part.structuralThreshold = 0f; // damage weakens a joint; it falls off when that breaks, not at a number of its own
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
        FitTanks(aircraft, parts, tanks);
        return parts;
    }

    private static void DestroyAll<T>(Aircraft aircraft) where T : Component
    {
        foreach (T old in aircraft.GetComponentsInChildren<T>(true)) Object.DestroyImmediate(old);
    }

    private static IEnumerable<Component> Kept(Aircraft aircraft)
    {
        var all = new List<Component>();
        void Keep<T>() where T : Component => all.AddRange(aircraft.GetComponentsInChildren<T>(true));
        Keep<global::Cockpit>();
        Keep<Canopy>();
        Keep<Pilot>();
        Keep<Turbojet>();
        Keep<LandingGear>();
        Keep<TargetDetector>();
        Keep<TargetCam>();
        Keep<LaserDesignator>();
        Keep<RadarLocator>();
        Keep<NavLights>();
        Keep<Countermeasure>();
        // A nozzle inside the engine stays there, so that both are copied together.
        foreach (JetNozzle nozzle in aircraft.GetComponentsInChildren<JetNozzle>(true))
            if (nozzle.GetComponentInParent<Turbojet>(true) == null) all.Add(nozzle);
        return all;
    }

    private static bool Hinged(in Jf45Domain.PartSpec part) => part.WingArea > 0f && (part.Name.StartsWith("Elevon", StringComparison.Ordinal) ||
        part.Name.StartsWith("Canard", StringComparison.Ordinal) || part.Name.StartsWith("VTail", StringComparison.Ordinal));

    // Hosts never turn: the game holds them together with rigid joints. Lift acts along the up of a frame that stands where the part
    // balances. On a control surface the game turns that frame, and a second one on the model's hinge copies the angle.
    internal static void SetChart(in Jf45Domain.PartSpec spec, AeroPart part, int chart)
    {
        part.SetWingArea(spec.WingArea);
        part.wingEffectiveness = 1f;
        part.dragArea = 0f; // the chart holds all of it
        part.streamlining = 0f;
        part.airflowChanneling = 0f;
        part.centerOfLift = Vector3.zero;
        part.airfoil = chart;
    }

    private static void FitWing(in Jf45Domain.PartSpec spec, AeroPart part, int chart, Dictionary<string, Transform> nodes)
    {
        SetChart(spec, part, chart);
        Transform balance = part.centerOfMass, root = part.parentUnit.transform;
        if (!Hinged(spec))
        {
            part.liftNormal = Pivot(spec.Name + "_Lift", balance, balance.position, root.rotation);
            return;
        }
        // The model's hinges run to starboard along their own right. A positive angle lifts the trailing edge.
        Transform art = nodes[spec.Name];
        Quaternion frame = Frame(art.right, root.up);
        Transform lift = Pivot(spec.Name + "_Lift", balance, balance.position, frame);
        art.SetParent(Pivot(spec.Name + "_Hinge", part.transform, art.position, frame), true);
        part.liftNormal = lift;

        ControlSurface surface = part.gameObject.AddComponent<ControlSurface>();
        surface.attachedSurface = part;
        surface.visibleMesh = lift.gameObject;
        surface.servoSpeed = 140f;
        float side = Math.Sign(spec.X);
        bool inner = spec.Name.StartsWith("ElevonIn", StringComparison.Ordinal);
        if (spec.Name.StartsWith("Elevon", StringComparison.Ordinal))
        {
            surface.pitchRange = inner ? -Jf45Domain.InnerPitch : -Jf45Domain.OuterPitch;
            surface.rollRange = (inner ? Jf45Domain.InnerRoll : Jf45Domain.OuterRoll) * side;
            surface.yawRange = 0f;
        }
        else if (spec.Name.StartsWith("Canard", StringComparison.Ordinal))
        {
            surface.pitchRange = Jf45Domain.CanardPitch; // ahead of the balance point: the nose comes up with the leading edge
            surface.rollRange = surface.yawRange = 0f;
        }
        else
        {
            surface.pitchRange = -Jf45Domain.FinPitch;
            surface.yawRange = -Jf45Domain.FinYaw * side;
            surface.rollRange = 0f;
        }
    }

    private static void FitTanks(Aircraft aircraft, Dictionary<string, AeroPart> parts, (string part, float kg)[] tanks)
    {
        FuelTank[] old = aircraft.GetComponentsInChildren<FuelTank>(true);
        string settings = JsonUtility.ToJson(old[0]);
        foreach ((string part, float kg) in tanks)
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

    private static LandingGear FitGear(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes, Jf45Systems systems)
    {
        Transform root = aircraft.transform;
        LandingGear nose = null;
        var main = new LandingGear[2];
        foreach (LandingGear leg in aircraft.GetComponentsInChildren<LandingGear>(true))
        {
            if (leg.steering || leg.name.IndexOf("_F", StringComparison.OrdinalIgnoreCase) >= 0) nose = leg;
            else main[leg.name.IndexOf("_L", StringComparison.OrdinalIgnoreCase) >= 0 ? 0 : 1] = leg;
        }
        if (nose == null || main[0] == null || main[1] == null) throw new InvalidOperationException("JF-45 donor has no nose and two main legs.");

        nose.steering = true;
        nose.braked = false;
        FitLeg(aircraft, nose, parts["Fuselage_F"], nodes["NoseLeg"], nodes["NoseWheel"], root.rotation, Jf45Domain.NoseGear);
        nose.extendedDrag = .3f;
        AddDoor(nose, nodes["NoseDoor_L"], -Jf45Domain.DoorDeg);
        AddDoor(nose, nodes["NoseDoor_R"], -Jf45Domain.DoorDeg);
        for (int i = 0; i < 2; i++)
        {
            string side = i == 0 ? "_L" : "_R";
            LandingGear leg = main[i];
            leg.steering = false;
            leg.braked = true;
            Transform art = nodes["MainLeg" + side];
            // The model's hinge folds the leg by a turn that counts the other way round in Unity; the game folds by a positive one.
            FitLeg(aircraft, leg, parts["Fuselage_M"], art, nodes["MainWheel" + side], Frame(-art.right, root.up), Jf45Domain.MainGear);
            leg.extendedDrag = .5f;
            AddDoor(leg, nodes["MainDoorOut" + side], -Jf45Domain.SlotDoorDeg);
        }
        systems.BindGear(nose, main[0], main[1], nodes);
        return nose;
    }

    internal static void FitLeg(Aircraft aircraft, LandingGear leg, AeroPart host, Transform art, Transform wheel, Quaternion hingeFrame, in Jf45Domain.GearSpec spec)
    {
        Transform root = aircraft.transform;
        Vector3 axle = wheel.position;
        // A wheel tears off when its hinge leans more than 10 degrees against its parent, so the lean belongs to the basis.
        Transform basis = Pivot(art.name + "_Basis", host.transform, art.position, hingeFrame);
        Transform hinge = Pivot(art.name + "_Hinge", basis, art.position, basis.rotation);
        hinge.localRotation = Quaternion.identity;
        Transform level = Pivot(art.name + "_Level", hinge, art.position, root.rotation);
        art.SetParent(hinge, true);
        Transform moving = Pivot(art.name + "_Axle", level, axle, root.rotation);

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
        leg.wheels = new[] { wheel }; // it stays on the model's piston or arm, which the aircraft's own systems move after the axle
        leg.joints = Array.Empty<LandingGear.IKJoint>();
        leg.movingParts = Array.Empty<GearPart>();
        leg.gearDoors = new List<LandingGear.GearDoor>();
        leg.wheelRadius = spec.Radius;
        leg.suspensionTravel = spec.Travel;
        leg.maxCompression = spec.MaxCompression;
        leg.springRate = spec.Spring;
        leg.dampingRate = spec.Damping;
        leg.contactArea = spec.ContactArea;
        leg.steeringSpeed = 60f;
        leg.steeringLock = 0f; // the aircraft's own systems open it by speed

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
        leg.foldDegrees = spec.FoldDeg;
        leg.foldSpeed = leg.foldDegrees / Jf45Domain.GearSeconds;
    }

    /// <summary>A frame that holds a joint's modelled pose, so that turns on it start at zero.</summary>
    internal static Transform Seat(Transform joint)
    {
        joint.SetParent(Pivot(joint.name + "_Frame", joint.parent, joint.position, joint.rotation), true);
        return joint;
    }

    internal static void AddDoor(LandingGear leg, Transform door, float turn) =>
        leg.gearDoors.Add(new LandingGear.GearDoor { transform = Seat(door), closedAngle = Vector3.zero, openAngle = new Vector3(turn, 0f, 0f) });

    // ---- engines ----

    /// <summary>The donor has one engine: it goes to port, and a copy of it to starboard.</summary>
    internal static Turbojet[] SplitEngine(Aircraft aircraft, Transform engineL, Transform engineR)
    {
        Turbojet[] stock = aircraft.GetComponentsInChildren<Turbojet>(true);
        JetNozzle[] loose = aircraft.GetComponentsInChildren<JetNozzle>(true);
        if (stock.Length == 0 || loose.Length == 0) throw new InvalidOperationException("The Revoker has no engine with a nozzle.");
        Turbojet port = stock[0];
        for (int i = 1; i < stock.Length; i++)
        {
            if (stock[i].gameObject != aircraft.gameObject) Object.DestroyImmediate(stock[i].gameObject);
            else Object.DestroyImmediate(stock[i]);
        }
        // On Fighter1 the single Turbojet can live on the aircraft root or an ancestor of the new engine parts:
        // stripping or cloning port.gameObject directly would destroy/clone the airframe itself.
        bool portShared = port.gameObject == aircraft.gameObject ||
            engineL.IsChildOf(port.transform) || engineR.IsChildOf(port.transform);
        JetNozzle outlet = loose[0];
        if (outlet.afterburners == null || outlet.afterburners.Length == 0) throw new InvalidOperationException("The Revoker's engine has no afterburner.");
        if (!portShared)
        {
            foreach (Collider old in port.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(old);
            if (!outlet.transform.IsChildOf(port.transform)) outlet.transform.SetParent(port.transform, true);
        }
        else
        {
            foreach (Collider old in outlet.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(old);
        }
        // The flame, the glowing liner and the heat haze can hang elsewhere on the donor: the copy needs its own.
        void Gather(Component piece)
        {
            if (piece != null && !piece.transform.IsChildOf(outlet.transform)) piece.transform.SetParent(outlet.transform, true);
        }
        foreach (JetNozzle.Afterburner stage in outlet.afterburners)
        {
            Gather(stage.flameRenderer);
            Gather(stage.nozzleGlowRenderer);
        }
        Gather(outlet.heatHaze.system);
        Turbojet starboard;
        if (portShared)
        {
            string settings = JsonUtility.ToJson(port);
            Turbojet CopyJet(string name, Transform parent)
            {
                var go = new GameObject(name);
                go.transform.SetParent(parent, false);
                Turbojet copy = go.AddComponent<Turbojet>();
                JsonUtility.FromJsonOverwrite(settings, copy);
                return copy;
            }
            Turbojet portCopy = CopyJet("Turbojet_L", engineL);
            starboard = CopyJet("Turbojet_R", engineR);
            // JsonUtility keeps the donor's AudioSource refs pointing at the shared root objects, which would double-register
            // Doppler sounds and fight over spool clip/volume between engines.
            AudioSource sharedSpool = GameRefs.AircraftRefs.TurbojetSpoolAudioRef(port);
            AudioSource sharedIntake = GameRefs.AircraftRefs.TurbojetIntakeAudioRef(port);
            AudioSource CloneAudio(AudioSource src, string name, Transform parent)
            {
                if (src == null) return null;
                var go = new GameObject(name);
                go.transform.SetParent(parent, false);
                go.transform.localPosition = src.gameObject == aircraft.gameObject
                    ? Vector3.zero
                    : parent.InverseTransformPoint(src.transform.position);
                AudioSource dst = go.AddComponent<AudioSource>();
                dst.clip = src.clip;
                dst.outputAudioMixerGroup = src.outputAudioMixerGroup;
                dst.enabled = src.enabled;
                dst.mute = src.mute;
                dst.bypassEffects = src.bypassEffects;
                dst.bypassListenerEffects = src.bypassListenerEffects;
                dst.bypassReverbZones = src.bypassReverbZones;
                dst.playOnAwake = src.playOnAwake;
                dst.loop = src.loop;
                dst.priority = src.priority;
                dst.volume = src.volume;
                dst.pitch = src.pitch;
                dst.panStereo = src.panStereo;
                dst.spatialBlend = src.spatialBlend;
                dst.reverbZoneMix = src.reverbZoneMix;
                dst.dopplerLevel = src.dopplerLevel;
                dst.spread = src.spread;
                dst.rolloffMode = src.rolloffMode;
                dst.minDistance = src.minDistance;
                dst.maxDistance = src.maxDistance;
                if (src.rolloffMode == AudioRolloffMode.Custom)
                    dst.SetCustomCurve(AudioSourceCurveType.CustomRolloff, src.GetCustomCurve(AudioSourceCurveType.CustomRolloff));
                return dst;
            }
            GameRefs.AircraftRefs.TurbojetSpoolAudioRef(portCopy) = CloneAudio(sharedSpool, "SpoolAudio_L", portCopy.transform);
            GameRefs.AircraftRefs.TurbojetIntakeAudioRef(portCopy) = CloneAudio(sharedIntake, "IntakeAudio_L", portCopy.transform);
            GameRefs.AircraftRefs.TurbojetSpoolAudioRef(starboard) = CloneAudio(sharedSpool, "SpoolAudio_R", starboard.transform);
            GameRefs.AircraftRefs.TurbojetIntakeAudioRef(starboard) = CloneAudio(sharedIntake, "IntakeAudio_R", starboard.transform);
            if (sharedSpool != null) Object.DestroyImmediate(sharedSpool);
            if (sharedIntake != null && sharedIntake != sharedSpool) Object.DestroyImmediate(sharedIntake);
            outlet.transform.SetParent(portCopy.transform, false);
            Object.Instantiate(outlet, starboard.transform, false);
            Object.DestroyImmediate(port);
            port = portCopy;
        }
        else
        {
            for (int i = port.transform.childCount - 1; i >= 0; i--)
            {
                Transform child = port.transform.GetChild(i);
                if (child.GetComponentInChildren<AudioSource>(true) == null && child.GetComponentInChildren<JetNozzle>(true) == null)
                    Object.DestroyImmediate(child.gameObject);
            }
            starboard = Object.Instantiate(port, engineR, false);
            port.transform.SetParent(engineL, false);
        }
        return new[] { port, starboard };
    }

    private static Turbojet[] FitEngines(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes, Jf45Systems systems)
    {
        Turbojet[] jets = SplitEngine(aircraft, parts[Jf45Domain.EnginePart + "_L"].transform, parts[Jf45Domain.EnginePart + "_R"].transform);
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
            Vector3 exit = nodes["thrust_direction" + side].position;
            Transform rest = Pivot("Jet" + side, engine.transform, exit, aircraft.transform.rotation);
            Transform thrust = aims[i] = Pivot("JetAim" + side, rest, exit, rest.rotation);
            nozzle.transform.SetParent(thrust, false);
            nozzle.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            nozzle.part = engine;
            nozzle.turbojet = jet;
            nozzle.engine = jet.gameObject;
            nozzle.thrustTransform = thrust;
            nozzle.thrustProportion = 1f;
            nozzle.vectorTransforms = Array.Empty<Transform>();
            if (nozzle.heatHaze.system != null && nozzle.heatHaze.system.TryGetComponent(out ParticleSystemRenderer haze)) haze.enabled = true;
            FitReheat(nozzle, thrust, Jf45Domain.WetThrustN - Jf45Domain.DryThrustN, new Vector2(Jf45Domain.NozzleW, Jf45Domain.NozzleH));

            // It burns as much for its thrust as the donor's engine does.
            float share = Jf45Domain.DryThrustN / Mathf.Max(1f, jet.maxThrust);
            jet.fuelConsumptionMin *= share;
            jet.fuelConsumptionMax *= share;
            jet.maxThrust = Jf45Domain.DryThrustN;
            jet.splitThrustFactor = 0f;
            jet.thrustVectoring = new Vector3(Jf45Domain.JetPitch, 0f, 0f);
            jet.nozzles = new[] { nozzle };
            jet.vectoringTransforms = new[] { thrust };
            jet.criticalParts = new UnitPart[] { engine, parts["Fuselage_A"] };
            jet.controlInputs = aircraft.GetInputs();
        }
        aircraft.nozzles = nozzles;
        PowerSupply power = aircraft.GetComponent<PowerSupply>();
        if (power != null) power.powerSources = Array.ConvertAll(jets, j => j.gameObject);
        systems.BindEngines(jets, nozzles, aims, nodes);
        return jets;
    }

    private const float StockNozzleExitM = 1.04f; // outer width of the Revoker's round nozzle, which its flame fills

    /// <summary>The donor's flame, pressed to the size of the nozzle's mouth. Its nozzle rewrites the flame's own scale, so the fit sits on a parent.</summary>
    internal static void FitReheat(JetNozzle nozzle, Transform thrust, float wet, Vector2 mouth)
    {
        JetNozzle.Afterburner stage = nozzle.afterburners[0];
        nozzle.afterburners = new[] { stage };
        stage.fuelConsumption *= wet / Mathf.Max(1f, stage.thrust);
        stage.thrust = wet;
        stage.thrustDirection = thrust;

        if (stage.flameRenderer != null)
        {
            SeatFlame(stage.flameRenderer.transform, thrust, new Vector3(mouth.x, mouth.y, StockNozzleExitM));
            stage.flameRenderer.enabled = false; // the nozzle shows it in reheat
        }
        // The model has a glowing duct of its own; the donor's round liner would stick out of the flat one.
        if (stage.nozzleGlowRenderer != null && stage.nozzleGlowRenderer.TryGetComponent(out MeshFilter liner)) liner.sharedMesh = null;
    }

    /// <summary>Puts a copy of the donor's flame in a nozzle; <paramref name="size"/> is the mouth, and the length as if for a round nozzle that wide.</summary>
    internal static void SeatFlame(Transform flame, Transform thrust, Vector3 size)
    {
        Transform fit = new GameObject("Flame_Fit").transform;
        fit.SetParent(thrust, false);
        fit.localPosition = new Vector3(0f, 0f, .35f * size.z / StockNozzleExitM); // the flame starts inside the nozzle, not behind it
        fit.localScale = size / StockNozzleExitM;
        flame.SetParent(fit, false);
        Bounds b = flame.TryGetComponent(out MeshFilter mesh) && mesh.sharedMesh != null ? mesh.sharedMesh.bounds : default;
        flame.SetLocalPositionAndRotation(new Vector3(-b.center.x, -b.center.y, -b.max.z), Quaternion.identity);
    }

    // ---- equipment ----

    private static void FitSensors(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        Transform root = aircraft.transform;
        AeroPart front = parts["Fuselage_F"], tail = parts["Fuselage_A"], body = parts["Fuselage_M"], radome = parts["Radome"];
        Transform At(string name, Transform parent, Vector3 at, float pitch = 0f, float turn = 0f) =>
            Pivot(name, parent, root.TransformPoint(at), root.rotation * Quaternion.Euler(pitch, turn, 0f));

        Transform scanner = At("Scanner", radome.transform, new Vector3(0f, -.40f, 7.0f));
        Transform eye = Pivot("SightEye", front.transform, nodes["CamForward"].position, root.rotation);
        foreach (TargetDetector detector in aircraft.GetComponentsInChildren<TargetDetector>(true))
        {
            detector.SetAttachedUnit(aircraft);
            detector.part = detector is Radar ? radome : front;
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
        camera.camMountLanding = At("CamLanding", front.transform, new Vector3(0f, -.98f, 3.6f), 10f);
        camera.camMountRear = At("CamRear", tail.transform, new Vector3(0f, .35f, -7.4f), 0f, 180f);

        LaserDesignator laser = aircraft.GetComponentInChildren<LaserDesignator>(true);
        if (laser != null)
        {
            laser.unitPart = front;
            laser.transform.SetParent(eye, false);
            laser.transform.localPosition = Vector3.zero;
        }
        RadarLocator locator = aircraft.GetComponentInChildren<RadarLocator>(true);
        if (locator != null) locator.essentialParts = new UnitPart[] { body, front };

        FlareEjector.EjectionPoint Point(string node, AeroPart part, Vector3 way) => new FlareEjector.EjectionPoint
        {
            part = part,
            transform = Pivot(node + "_Out", part.transform, nodes[node].position, Quaternion.LookRotation(root.TransformDirection(way), root.up)),
        };
        foreach (Countermeasure counter in aircraft.GetComponentsInChildren<Countermeasure>(true))
        {
            counter.aircraft = aircraft;
            if (!(counter is FlareEjector flares)) continue;
            flares.flareDoors = Array.Empty<FlareEjector.FlareDoor>();
            // out of the sides of the tail boom, and up from the shoulders
            flares.ejectionPoints = new[]
            {
                Point("Flare_L", tail, new Vector3(-.8f, -.3f, -.5f)), Point("Flare_R", tail, new Vector3(.8f, -.3f, -.5f)),
                Point("Chaff_L", body, new Vector3(-.5f, .8f, -.3f)), Point("Chaff_R", body, new Vector3(.5f, .8f, -.3f)),
            };
        }

        foreach (GameObject prop in aircraft.groundEquipment)
            if (prop != null) prop.SetActive(false);
        aircraft.groundEquipment = Array.Empty<GameObject>();
    }

    // The donor's own lamps, on the tip rails, the end of the tail boom and the nose leg.
    private static void FitLamps(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        nodes["NavLight_Port"] = nodes["NavLight_L"];
        nodes["NavLight_Stbd"] = nodes["NavLight_R"];
        Transform root = aircraft.transform;
        Vector3 On(string node) => root.InverseTransformPoint(nodes[node].position);
        AirframeLights.Refit(aircraft, nodes, On("NavLight_L") + new Vector3(-.045f, 0f, 0f), On("NavLight_Tail"), On("LandingLight") + new Vector3(0f, 0f, .06f));
    }

    private static void TuneAutopilot(Aircraft aircraft, LandingGear nose)
    {
        ControlsFilter.FlyByWire wire = aircraft.GetComponentInChildren<ControlsFilter>(true).flyByWire;
        wire.Enabled = true;
        wire.gLimitPositive = Jf45Domain.GLimit;
        wire.cornerSpeed = Jf45Domain.CornerSpeed;
        wire.takeoffSpeed = Jf45Domain.TakeoffSpeed - 10f;
        wire.alphaLimiter = Jf45Domain.AlphaLimit;
        wire.noseGear = nose;
    }
}
