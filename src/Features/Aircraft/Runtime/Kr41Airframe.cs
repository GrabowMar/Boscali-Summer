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

/// <summary>Makes the KR-41 Koshchei-II out of the game's Revoker: own model, parts, surfaces, legs and stores, the donor's engine,
/// sensors and seat.</summary>
internal static class Kr41Template
{
    internal const string Key = Kr41Domain.JsonKey;

    private static NetworkManagerNuclearOption registeredManager;
    private static Encyclopedia catalogue;

    internal static AircraftDefinition Definition { get; private set; }

    internal static void Unlist(Encyclopedia encyclopedia) =>
        AirframePrefabBank.UnlistFromCatalogue(encyclopedia, Key, Definition);

    internal static void Register(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null || !MissionProfile.AllowsModule(Kr41Domain.Subsystem) || !Kr41Visuals.HasBundlePrefab) return;
        if (Definition == null || Definition.unitPrefab == null)
        {
            if (!AirframePrefabBank.TryResolveDonor(Kr41Domain.DonorKey, out AircraftDefinition donor)) return;
            Build(encyclopedia, donor);
        }
        if (Definition == null) return;
        catalogue = encyclopedia;

        AirframePrefabBank.RegisterInCatalogue(encyclopedia, Definition, ref registeredManager);
        Debug.Log("[KR41] Registered " + Definition.unitName + " (" + Key + ") from donor " + Kr41Domain.DonorKey + ".");
    }

    internal static void Reset()
    {
        AircraftDefinition def = Definition;
        AirframePrefabBank.Teardown(ref catalogue, ref def, Key, ref registeredManager);
        Definition = null;
        Kr41Visuals.Release();
    }

    private static void Build(Encyclopedia encyclopedia, AircraftDefinition donor)
    {
        GameObject prefab = Object.Instantiate(donor.unitPrefab, AirframePrefabBank.Root, false);
        prefab.name = Key;
        prefab.GetComponent<NetworkIdentity>().PrefabHash = Kr41Domain.PrefabHash;
        Aircraft aircraft = prefab.GetComponent<Aircraft>();
        AircraftDefinition definition = Describe(donor, prefab);
        AircraftParameters parameters = definition.aircraftParameters;
        ((Unit)aircraft).definition = definition;

        Dictionary<string, Transform> nodes = Kr41Visuals.InstallModel(aircraft);
        Kr41Systems systems = prefab.AddComponent<Kr41Systems>();
        Dictionary<string, AeroPart> parts = BuildParts(aircraft, parameters, nodes);
        LandingGear nose = FitGear(aircraft, parts, nodes, systems);
        Turbojet jet = FitEngine(aircraft, parts, nodes, systems);
        FitAirbrake(aircraft, parts["Fuselage_M"], nodes["Airbrake"]);
        FitSensors(aircraft, parts, nodes);
        TuneAutopilot(aircraft, nose);
        Kr41Weapons.Fit(encyclopedia, aircraft, parameters, parts, nodes, systems);
        systems.Bind(aircraft, parts, nodes);
        Kr41Cockpit.Fit(aircraft, parameters, parts["Fuselage_F"], nodes, jet);
        Kr41Visuals.Paint(aircraft, parameters);
        FitLamps(aircraft, nodes);

        AirframeSound.Give(aircraft, "kr37"); // the same maker's big turbofan
        AirframeEffects.ShowDonorParticles(aircraft);
        AirframeEffects.RehomeVapour(aircraft, "wingtipvortex_L", "WingTip_L", new Vector3(.02f, .5f, .2f));
        AirframeEffects.RehomeVapour(aircraft, "wingtipvortex_R", "WingTip_R", new Vector3(.98f, .5f, .2f));
        AirframeEffects.RehomeVapour(aircraft, "wingVapor_L", "Wing_L", new Vector3(.6f, .9f, .6f));
        AirframeEffects.RehomeVapour(aircraft, "wingVapor_R", "Wing_R", new Vector3(.4f, .9f, .6f));
        AirframeDamage.Standard(aircraft, Kr41Domain.EnginePart);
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
        d.unitName = Kr41Domain.UnitName;
        d.code = Kr41Domain.Code;
        d.bogeyName = "Unknown Contact";
        d.description =
            "Kramenka's answer to Boscali's stealth fighters, built for PALA in one engine and one seat. It hunts aircraft and nothing else from " +
            "inside: long-range missiles in the belly bay, short-range ones behind doors under the cockpit, and a 27 mm gun in the port shoulder. " +
            "Fast, high and hard to see on radar until it opens a bay. Four pylons under the wings take more, and give it away.\n\n" +
            "Model contributed by GryphusOne.";
        d.radarSize = Kr41Domain.RadarClean;
        d.value = Kr41Domain.ValueM;
        d.armorTier = Kr41Domain.ArmorTier;
        d.roleIdentity = new RoleIdentity { antiSurface = .15f, antiAir = 1f };
        d.spawnOffset = new Vector3(0f, Kr41Domain.OriginHeight + .05f, 0f);
        d.restRotation = Vector3.zero;
        d.length = Kr41Domain.LengthM;
        d.width = Kr41Domain.SpanM;
        d.height = Kr41Domain.HeightM;
        d.unitPrefab = prefab;
        d.aircraftInfo.emptyWeight = Kr41Domain.EmptyKg;
        d.aircraftInfo.maxWeight = Kr41Domain.MaxKg;
        d.aircraftInfo.maxSpeed = Kr41Domain.MaxSpeedMs * 3.6f;
        d.aircraftInfo.stallSpeed = Kr41Domain.StallKmh;
        d.aircraftInfo.maneuverability = Kr41Domain.Maneuverability;

        AircraftParameters p = Object.Instantiate(donor.aircraftParameters);
        p.name = Key + "_Parameters";
        p.aircraftName = Kr41Domain.UnitName;
        p.rankRequired = Kr41Domain.Rank;
        p.aircraftGLimit = Kr41Domain.GLimit;
        p.maxSpeed = Kr41Domain.MaxSpeedMs;
        p.takeoffSpeed = Kr41Domain.TakeoffSpeed;
        p.takeoffDistance = Kr41Domain.TakeoffDistance;
        p.approachSpeed = Kr41Domain.ApproachSpeed;
        p.landingSpeed = p.shortLandingSpeed = Kr41Domain.LandingSpeed;
        p.turningRadius = Kr41Domain.TurningRadius;
        p.cornerSpeed = Kr41Domain.AiCornerSpeed;
        p.PIDReferenceAirspeed = Kr41Domain.CornerSpeed;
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
        for (int i = -Kr41Domain.FoilDeg.Length + 1; i < Kr41Domain.FoilDeg.Length; i++)
        {
            float x = Math.Sign(i) * Kr41Domain.FoilDeg[Math.Abs(i)] * Mathf.Deg2Rad;
            lift.Add(new Keyframe(x, Math.Sign(i) * Kr41Domain.FoilLift[Math.Abs(i)]));
            drag.Add(new Keyframe(x, Kr41Domain.FoilDrag[Math.Abs(i)]));
        }
        return new Airfoil { name = "KR41_wing", liftCoef = Lines(lift), dragCoef = Lines(drag) };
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
    private static Quaternion Frame(Vector3 right, Vector3 up)
    {
        Vector3 forward = Vector3.Cross(right, up).normalized;
        return Quaternion.LookRotation(forward, Vector3.Cross(forward, right));
    }

    // ---- parts ----

    private static Dictionary<string, AeroPart> BuildParts(Aircraft aircraft, AircraftParameters parameters, Dictionary<string, Transform> nodes)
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

        var parts = new Dictionary<string, AeroPart>(StringComparer.Ordinal);
        foreach (Kr41Domain.PartSpec spec in Kr41Domain.Parts)
        {
            Vector3 spot = root.TransformPoint(new Vector3(spec.X, spec.Y, spec.Z));
            bool engine = spec.Name == Kr41Domain.EnginePart;
            AeroPart part = body;
            // The game moves loose parts about this point; without one it would take the middle of the hull meshes.
            if (spec.Parent == null) part.centerOfMass = Pivot("CenterOfMass", root, spot, root.rotation);
            else
            {
                Transform host = Pivot(spec.Name, parts[spec.Parent].transform, spot, root.rotation);
                part = host.gameObject.AddComponent<AeroPart>();
                part.centerOfMass = host;
                // The engine's own art is its nozzle, which leaves with it.
                Transform art = nodes[engine ? "Nozzle" : spec.Name];
                if (!Hinged(spec.Name)) art.SetParent(host, true);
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
            FitWing(spec, part, parameters.airfoils.Length - 1, nodes);
            Cb43Template.ApplyDurability(new Cb43Domain.PartSpec(spec.Name, spec.Parent, spec.Kg, part.criticalPart, spec.ArmourMm, 1.15f, 1.15f),
                part, body, Hinged(spec.Name) ? .65f : part.criticalPart ? 1.15f : .88f);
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
        FitTanks(aircraft, parts);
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

    private static bool Hinged(string part) => part.StartsWith("Flap", StringComparison.Ordinal) || part.StartsWith("Aileron", StringComparison.Ordinal) ||
        part.StartsWith("Stab", StringComparison.Ordinal) || part.StartsWith("VTail", StringComparison.Ordinal);

    // Hosts never turn: the game holds them together with rigid joints. Lift acts along the up of a frame that stands where the part
    // balances. On a control surface the game turns that frame, and a second one on the model's hinge copies the angle.
    private static void FitWing(in Kr41Domain.PartSpec spec, AeroPart part, int chart, Dictionary<string, Transform> nodes)
    {
        part.SetWingArea(spec.WingArea);
        part.wingEffectiveness = 1f;
        part.dragArea = 0f; // the chart holds all of it
        part.streamlining = 0f;
        part.airflowChanneling = 0f;
        part.centerOfLift = Vector3.zero;
        part.airfoil = chart;

        Transform balance = part.centerOfMass, root = part.parentUnit.transform;
        if (!Hinged(spec.Name))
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
        surface.pitchRange = surface.rollRange = surface.yawRange = 0f;
        if (spec.Name.StartsWith("Flap", StringComparison.Ordinal))
        {
            surface.flap = true; // down with the wheels
            surface.pitchRange = Kr41Domain.FlapDeg;
            surface.servoSpeed = Kr41Domain.FlapSpeed;
        }
        else if (spec.Name.StartsWith("Aileron", StringComparison.Ordinal)) surface.rollRange = Kr41Domain.AileronRoll * side;
        else if (spec.Name.StartsWith("Stab", StringComparison.Ordinal))
        {
            surface.pitchRange = -Kr41Domain.StabPitch;
            surface.rollRange = Kr41Domain.StabRoll * side;
        }
        else
        {
            surface.pitchRange = -Kr41Domain.FinPitch;
            surface.yawRange = -Kr41Domain.FinYaw * side;
        }
    }

    private static void FitTanks(Aircraft aircraft, Dictionary<string, AeroPart> parts)
    {
        FuelTank[] old = aircraft.GetComponentsInChildren<FuelTank>(true);
        string settings = JsonUtility.ToJson(old[0]);
        foreach ((string part, float kg) in Kr41Domain.Tanks)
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

    private static LandingGear FitGear(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes, Kr41Systems systems)
    {
        Transform root = aircraft.transform;
        LandingGear nose = null;
        var main = new LandingGear[2];
        foreach (LandingGear leg in aircraft.GetComponentsInChildren<LandingGear>(true))
        {
            if (leg.steering || leg.name.IndexOf("_F", StringComparison.OrdinalIgnoreCase) >= 0) nose = leg;
            else main[leg.name.IndexOf("_L", StringComparison.OrdinalIgnoreCase) >= 0 ? 0 : 1] = leg;
        }
        if (nose == null || main[0] == null || main[1] == null) throw new InvalidOperationException("KR-41 donor has no nose and two main legs.");

        nose.steering = true;
        nose.braked = false;
        FitLeg(aircraft, nose, parts["Fuselage_F"], nodes["NoseLeg"], nodes["NoseWheel"], Frame(-root.right, root.up), Kr41Domain.NoseGear); // it folds forward
        nose.extendedDrag = .3f;
        AddDoor(nose, nodes["NoseDoor_L"], -Kr41Domain.DoorDeg);
        AddDoor(nose, nodes["NoseDoor_R"], -Kr41Domain.DoorDeg);
        for (int i = 0; i < 2; i++)
        {
            string side = i == 0 ? "_L" : "_R";
            LandingGear leg = main[i];
            leg.steering = false;
            leg.braked = true;
            Transform art = nodes["MainLeg" + side];
            // The model's hinge folds the leg by a turn that counts the other way round in Unity; the game folds by a positive one.
            FitLeg(aircraft, leg, parts["Fuselage_M"], art, nodes["MainWheel" + side], Frame(-art.right, root.up), Kr41Domain.MainGear);
            leg.extendedDrag = .5f;
            AddDoor(leg, nodes["MainDoorOut" + side], -Kr41Domain.SlotDoorDeg);
        }
        systems.BindGear(nose, main[0], main[1], nodes);
        return nose;
    }

    private static void FitLeg(Aircraft aircraft, LandingGear leg, AeroPart host, Transform art, Transform wheel, Quaternion hingeFrame, in Kr41Domain.GearSpec spec)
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
        leg.wheels = new[] { wheel }; // it stays on the model's piston or arm, which Kr41Systems moves after the axle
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
        leg.steeringLock = 0f; // Kr41Systems opens it by speed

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
        leg.foldSpeed = leg.foldDegrees / Kr41Domain.GearSeconds;
    }

    /// <summary>A frame that holds a joint's modelled pose, so that turns on it start at zero.</summary>
    internal static Transform Seat(Transform joint)
    {
        joint.SetParent(Pivot(joint.name + "_Frame", joint.parent, joint.position, joint.rotation), true);
        return joint;
    }

    private static void AddDoor(LandingGear leg, Transform door, float turn) =>
        leg.gearDoors.Add(new LandingGear.GearDoor { transform = Seat(door), closedAngle = Vector3.zero, openAngle = new Vector3(turn, 0f, 0f) });

    // ---- engines ----

    private static Turbojet FitEngine(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes, Kr41Systems systems)
    {
        Turbojet jet = aircraft.GetComponentInChildren<Turbojet>(true);
        JetNozzle nozzle = aircraft.GetComponentInChildren<JetNozzle>(true);
        if (jet == null || nozzle == null || nozzle.afterburners == null || nozzle.afterburners.Length == 0)
            throw new InvalidOperationException("KR-41 donor has no engine with reheat.");
        AeroPart engine = parts[Kr41Domain.EnginePart];
        Transform exit = Pivot("JetExit", engine.transform, nodes["thrust_direction"].position, aircraft.transform.rotation);
        nozzle.transform.SetParent(exit, false);
        nozzle.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        nozzle.part = engine;
        nozzle.turbojet = jet;
        nozzle.engine = jet.gameObject;
        nozzle.thrustTransform = exit;
        nozzle.thrustProportion = 1f;
        nozzle.vectorTransforms = Array.Empty<Transform>();
        if (nozzle.heatHaze.system != null)
        {
            nozzle.heatHaze.system.transform.SetParent(exit, false);
            nozzle.heatHaze.system.transform.localPosition = Vector3.zero;
            if (nozzle.heatHaze.system.TryGetComponent(out ParticleSystemRenderer haze)) haze.enabled = true;
        }
        FitReheat(nozzle, exit);

        // It burns as much for its thrust as the donor's engine does.
        float share = Kr41Domain.DryThrustN / Mathf.Max(1f, jet.maxThrust);
        jet.fuelConsumptionMin *= share;
        jet.fuelConsumptionMax *= share;
        jet.maxThrust = Kr41Domain.DryThrustN;
        jet.maxSpeed = Kr41Domain.ThrustFadeSpeed;
        jet.splitThrustFactor = 0f;
        jet.thrustVectoring = Vector3.zero;
        jet.vectoringTransforms = Array.Empty<Transform>();
        jet.nozzles = new[] { nozzle };
        jet.criticalParts = new UnitPart[] { engine, parts["Fuselage_A"] };
        jet.controlInputs = aircraft.GetInputs();
        aircraft.nozzles = new[] { nozzle };
        PowerSupply power = aircraft.GetComponent<PowerSupply>();
        if (power != null) power.powerSources = new[] { jet.gameObject };
        systems.BindEngine(jet, nozzle, nodes);
        return jet;
    }

    private const float StockNozzleExitM = 1.04f; // outer width of the Revoker's round nozzle, which its flame fills

    // The donor's flame. Its nozzle rewrites the flame's own scale, so the fit sits on a parent.
    private static void FitReheat(JetNozzle nozzle, Transform exit)
    {
        JetNozzle.Afterburner stage = nozzle.afterburners[0];
        nozzle.afterburners = new[] { stage };
        float wet = Kr41Domain.WetThrustN - Kr41Domain.DryThrustN;
        stage.fuelConsumption *= wet / Mathf.Max(1f, stage.thrust);
        stage.thrust = wet;
        stage.thrustDirection = exit;

        Transform fit = new GameObject("KR41_Flame").transform;
        fit.SetParent(exit, false);
        fit.localPosition = new Vector3(0f, 0f, .30f); // it starts inside the petals
        fit.localScale = Vector3.one * (Kr41Domain.NozzleOpenM * .92f / StockNozzleExitM);
        if (stage.flameRenderer != null)
        {
            Transform flame = stage.flameRenderer.transform;
            flame.SetParent(fit, false);
            Bounds b = flame.TryGetComponent(out MeshFilter mesh) && mesh.sharedMesh != null ? mesh.sharedMesh.bounds : default;
            flame.SetLocalPositionAndRotation(new Vector3(-b.center.x, -b.center.y, -b.max.z), Quaternion.identity);
            stage.flameRenderer.enabled = false; // the nozzle shows it in reheat
        }
        // The model's jet pipe glows by itself.
        if (stage.nozzleGlowRenderer != null && stage.nozzleGlowRenderer.TryGetComponent(out MeshFilter liner)) liner.sharedMesh = null;
    }

    // The game opens it when the throttle is shut. Its hinge is in front, so the panel stands up into the wind.
    private static void FitAirbrake(Aircraft aircraft, AeroPart body, Transform art)
    {
        Airbrake brake = body.gameObject.AddComponent<Airbrake>();
        brake.aircraft = aircraft;
        brake.part = body;
        brake.transforms = new[] { Seat(art) };
        brake.constraints = Array.Empty<UnityEngine.Animations.AimConstraint>();
        brake.maxAngle = -Kr41Domain.AirbrakeDeg;
        brake.openSpeed = .8f;
        brake.dragAmount = Kr41Domain.AirbrakeDrag;
    }

    // ---- equipment ----

    private static void FitSensors(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        Transform root = aircraft.transform;
        AeroPart front = parts["Fuselage_F"], tail = parts["Fuselage_A"], body = parts["Fuselage_M"], radome = parts["Radome"];
        Transform At(string name, Transform parent, Vector3 at, float pitch = 0f, float turn = 0f) =>
            Pivot(name, parent, root.TransformPoint(at), root.rotation * Quaternion.Euler(pitch, turn, 0f));

        Transform scanner = At("Scanner", radome.transform, new Vector3(0f, -.20f, 8.0f));
        Transform eye = Pivot("SightEye", front.transform, nodes["CamForward"].position, root.rotation);
        foreach (TargetDetector detector in aircraft.GetComponentsInChildren<TargetDetector>(true))
        {
            detector.SetAttachedUnit(aircraft);
            detector.part = detector is Radar ? radome : front;
            detector.scanner = detector is Radar ? scanner : eye;
            detector.rotators = Array.Empty<TargetDetector.Rotator>();
        }
        Radar radar = aircraft.GetComponentInChildren<Radar>(true);
        if (radar != null)
        {
            aircraft.radar = radar;
            radar.RadarParameters.maxRange = Kr41Domain.RadarRangeM;
        }

        TargetCam camera = aircraft.GetComponentInChildren<TargetCam>(true);
        camera.attachedPart = front;
        camera.transform.SetParent(eye, false);
        camera.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        camera.currentMount = camera.camMountForward = eye;
        camera.camMountLanding = At("CamLanding", front.transform, new Vector3(0f, -.95f, 5.4f), 10f);
        camera.camMountRear = At("CamRear", tail.transform, new Vector3(0f, .55f, -6.2f), 0f, 180f);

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
            // out of the sides of the tail booms, and up from the shoulders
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

    // The donor's own lamps, on the wing tips, the tail and the nose leg.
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
        wire.gLimitPositive = Kr41Domain.GLimit;
        wire.cornerSpeed = Kr41Domain.CornerSpeed;
        wire.takeoffSpeed = Kr41Domain.TakeoffSpeed - 10f;
        wire.alphaLimiter = Kr41Domain.AlphaLimit;
        wire.noseGear = nose;
    }
}
