using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>Builds the RH-68 on the UH-90, the game's own compound helicopter. Ch56Airframe is the other one on that donor.</summary>
internal static class Rh68Template
{
    internal const string Key = Rh68Specs.JsonKey;
    internal const string DonorKey = Rh68Specs.DonorKey;
    internal const string Subsystem = Rh68Specs.Subsystem;
    internal const string Art = "BS_RH68_";

    private static NetworkManagerNuclearOption registeredManager;
    private static Encyclopedia catalogue;

    internal static AircraftDefinition Definition { get; private set; }

    internal static bool Is(Aircraft aircraft) =>
        aircraft != null &&
        aircraft.definition != null &&
        aircraft.definition.jsonKey == Key;

    internal static void Unlist(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null) return;
        AirframePrefabBank.UnlistFromCatalogue(encyclopedia, Key, Definition);
        Rh68WeaponStores.Unlist(encyclopedia);
    }

    internal static void Register(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null || !MissionProfile.AllowsModule(Subsystem) || !Rh68Visuals.HasBundlePrefab) return;
        if (!AirframePrefabBank.TryResolveDonor(DonorKey, out AircraftDefinition donor)) return;

        if (Definition == null || Definition.unitPrefab == null)
            Build(encyclopedia, donor);
        if (Definition == null) return;
        catalogue = encyclopedia;

        Rh68WeaponStores.RegisterInEncyclopedia(encyclopedia);
        AirframePrefabBank.RegisterInCatalogue(encyclopedia, Definition, ref registeredManager);
        Debug.Log("[RH68] Registered " + Definition.unitName + " (" + Key + ") from donor " + DonorKey + ".");
    }

    internal static void Reset()
    {
        Encyclopedia prevCatalogue = catalogue;
        AircraftDefinition def = Definition;
        if (prevCatalogue != null) Rh68WeaponStores.Unlist(prevCatalogue);
        AirframePrefabBank.Teardown(ref catalogue, ref def, Key, ref registeredManager);
        Definition = null;
        Rh68WeaponStores.Reset(prevCatalogue);
        Rh68Net.ResetStatic();
        Rh68Visuals.Release();
    }

    internal static void PrepareAeroPart(AeroPart part)
    {
        if (part == null) return;
        part.airflowChanneling = 0f;
        AirframeHitboxes.Measure(part);
    }

    private static void Build(Encyclopedia encyclopedia, AircraftDefinition donor)
    {
        if (!AirframePrefabBank.TryCloneDonor(donor, Key, Rh68Specs.PrefabHash,
                out GameObject prefab, out AircraftDefinition def, out AircraftParameters parameters, out Aircraft aircraft))
            return;

        def.unitName = Rh68Specs.UnitName;
        def.code = Rh68Specs.Code;
        def.bogeyName = "Fast Raid Helicopter";
        def.description =
            "Light compound helicopter for fast raids (2 crew: pilot and gunner side by side). One five-blade rotor lifts, two pusher propellers " +
            "behind a box wing drive it to 400 km/h and hold the rotor's torque, so there is no tail rotor. It comes in low, empties twelve small " +
            "missiles from its nose at a convoy, a radar site or parked aircraft, and is gone before anyone aims: 30 mm chin gun on the gunner's " +
            "helmet, four missiles in tubes on the propeller pods, two pylons, a laser against heat seekers, flares and terrain following. " +
            "Thin skin: it is no match for armour and no place to hover.";
        def.radarSize = Rh68StealthSuiteState.RcsCleanCruise;
        def.armorTier = Rh68Specs.ArmorTier;
        def.value = Rh68Specs.ValueCredits;
        def.manpower = Rh68Specs.Manpower;
        def.width = Rh68Specs.RotorDiameterM;
        def.height = Rh68Specs.HeightM;
        def.length = Rh68Specs.LengthM;
        def.restRotation = Vector3.zero;
        def.spawnOffset = new Vector3(0f, Rh68Specs.SpawnOffsetY, 0f);

        if (def.aircraftInfo != null)
        {
            def.aircraftInfo.emptyWeight = Rh68Specs.EmptyMassKg + Rh68Specs.CrewKg;
            def.aircraftInfo.maxWeight = Rh68Specs.MaxMassKg;
            def.aircraftInfo.maxSpeed = Rh68Specs.MaxSpeedMs * 3.6f;
            def.aircraftInfo.stallSpeed = 0f;
            def.aircraftInfo.maneuverability = Rh68Specs.Maneuverability;
        }

        parameters.aircraftName = Rh68Specs.UnitName;
        parameters.maxSpeed = Rh68Specs.MaxSpeedMs;
        parameters.aircraftGLimit = Rh68Specs.AircraftGLimit;
        parameters.takeoffDistance = 0f;
        parameters.takeoffSpeed = 0f;
        parameters.verticalLanding = true;
        parameters.approachSpeed = 30f;
        parameters.landingSpeed = 16f;
        parameters.shortLandingSpeed = 12f;
        parameters.minimumRadarAlt = 25f;
        parameters.cruiseThrottle = 0.72f;
        parameters.hoverTiltFactor = 0.60f;
        parameters.liveries = FactionCatalog.BuildLiveries(donor.aircraftParameters, ("BDF", FactionCatalog.Bdf), ("PALA", FactionCatalog.Pala));
        Definition = def;

        Dictionary<string, Transform> nodes = Rh68Visuals.InstallModel(aircraft);
        Dictionary<string, AeroPart> parts = RefitAirframe(aircraft, nodes);
        // Before the rotor moves off its part: its blades would count as the size of what it stands on.
        AirframeDamage.Standard(aircraft, "Fuselage_Engines", "Pod_L", "Pod_R");

        Rh68Propulsion propulsion = prefab.AddComponent<Rh68Propulsion>();
        propulsion.Fit(aircraft, parts, nodes);
        float ground = RefitGear(aircraft, parts, nodes);
        if (ground > 1.5f && ground < 4.5f) def.spawnOffset = new Vector3(0f, ground + 0.03f, 0f);
        RefitSensors(encyclopedia, aircraft, parts, nodes);

        Rh68WeaponStores.EnsureBuilt(encyclopedia, AirframePrefabBank.Root, nodes);
        Rh68WeaponStores.Refit(aircraft, parameters, nodes, encyclopedia.weaponMounts != null ? encyclopedia.weaponMounts : new List<WeaponMount>());
        Rh68Cockpit.Refit(aircraft, parameters, nodes);
        Rh68Materials.Refit(aircraft, nodes);

        float totalMass = 0f;
        foreach (UnitPart part in prefab.GetComponentsInChildren<UnitPart>(true))
            if (part != null) totalMass += part.mass;
        if (totalMass > 1000f) def.mass = totalMass;

        prefab.AddComponent<Rh68Damage>().Configure(parts);
        prefab.AddComponent<Rh68NoseCells>().Configure(aircraft, nodes);
        prefab.AddComponent<Rh68StealthSystems>().Configure(aircraft, nodes);
        prefab.AddComponent<Rh68GunAim>().Configure(aircraft, nodes);

        AirframeSound.Give(aircraft, "rh68", rotors: true);
        AirframeEffects.ShowDonorParticles(aircraft);
        AirframeEffects.RehomeVapour(aircraft, "wingVapor_L", "WingUp_L", new Vector3(0.5f, 1f, 0.5f));
        AirframeEffects.RehomeVapour(aircraft, "wingVapor_R", "WingUp_R", new Vector3(0.5f, 1f, 0.5f));
        AirframeHitboxes.Wire(aircraft);
        // After Wire, which puts every centre of mass in the middle of the hit shapes. The other name keeps it: see MassCentrePatches.
        Transform nose = Array.Find(aircraft.GetComponentsInChildren<AeroPart>(true), p => p.name == "Fuselage_Nose").transform;
        nose.GetComponent<AeroPart>().centerOfMass = Fs76Template.Pivot("Rh68NoseMass", nose,
            nose.position + aircraft.transform.forward * (Rh68Specs.NoseMassAheadM - aircraft.transform.InverseTransformPoint(nose.position).z), aircraft.transform.rotation);
        prefab.AddComponent<SkylarkCollisionFilter>().Configure(aircraft);
        Vector3 At(string node) => aircraft.transform.InverseTransformPoint(nodes[node].position);
        GameObject beam = AirframeLights.Refit(aircraft, nodes, At("NavLight_Port"), At("NavLight_Tail"), At("LandingLight"));
        Rh68GearRig noseLeg = beam != null ? beam.GetComponentInParent<Rh68GearRig>(true) : null;
        if (noseLeg != null) noseLeg.BindLandingLight(beam.GetComponent<Renderer>(), beam.GetComponent<Light>());
        AirframeInternals.GroupLods(aircraft, Art + "Blade_", Art + "Cuff_", Art + "RotorBlur", Art + "PropBlades_", Art + "PropBlur_");
    }

    // ---- parts ----

    private static Dictionary<string, AeroPart> RefitAirframe(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        Transform root = aircraft.transform;
        var donorParts = new List<AeroPart>(aircraft.GetComponentsInChildren<AeroPart>(true));
        AeroPart body = aircraft.GetComponent<AeroPart>();
        if (body == null && donorParts.Count > 0) body = donorParts[0];
        if (body == null) throw new InvalidOperationException("RH-68 donor " + DonorKey + " has no root AeroPart.");

        KeepDonorSystems(aircraft, body.transform);

        FuelTank tank = aircraft.GetComponentInChildren<FuelTank>(true);
        AudioClip tear = null, glassHit = null;
        foreach (AeroPart old in donorParts)
        {
            if (old == null) continue;
            if (tear == null && old.Joints != null)
                foreach (PartJoint joint in old.Joints)
                    if (joint.breakSound != null) { tear = joint.breakSound; break; }
            if (glassHit == null && old.name.IndexOf("cockpit", StringComparison.OrdinalIgnoreCase) >= 0) glassHit = old.hitSound;
        }
        ArmorProperties stock = body.armorProperties;

        var parts = new Dictionary<string, AeroPart>(Rh68Parts.All.Length, StringComparer.Ordinal);
        foreach (Rh68PartSpec spec in Rh68Parts.All)
        {
            nodes.TryGetValue(Art + spec.Name, out Transform art);
            AeroPart part, parent = null;
            if (spec.Parent == null) part = body;
            else
            {
                parent = parts[spec.Parent];
                var host = new GameObject(spec.Name) { layer = body.gameObject.layer };
                host.transform.SetParent(parent.transform, false);
                host.transform.SetPositionAndRotation(art != null ? art.position : parent.transform.position, root.rotation);
                part = host.AddComponent<AeroPart>();
                part.hitSound = spec.Name == "Fuselage_Cockpit" && glassHit != null ? glassHit : body.hitSound;
                part.disintegrateObjects = Array.Empty<GameObject>();
            }
            part.name = spec.Name;
            parts[spec.Name] = part;

            part.parentUnit = aircraft;
            part.criticalPart = spec.Critical;
            part.mass = part.baseMass = spec.MassKg;
            part.hitPoints = 100f;
            part.integrityThreshold = -50f;
            part.structuralThreshold = 0f;
            part.collisionExtents = Vector3.one * 0.3f;
            part.centerOfLift = Vector3.zero;
            part.airflowChanneling = 0f;
            part.airfoil = body.airfoil;
            part.wingEffectiveness = 1f;
            part.SetWingArea(spec.WingArea);
            part.dragArea = spec.DragArea;
            part.streamlining = spec.Name.StartsWith("Fuselage_", StringComparison.Ordinal) ? 0.4f : body.streamlining;
            if (stock != null)
                part.armorProperties = new ArmorProperties
                {
                    pierceArmor = stock.pierceArmor * spec.Toughness,
                    blastArmor = stock.blastArmor,
                    fireArmor = stock.fireArmor,
                    pierceTolerance = Mathf.Max(1f, stock.pierceTolerance) * spec.Toughness,
                    blastTolerance = Mathf.Max(1f, stock.blastTolerance) * spec.Toughness,
                    fireTolerance = Mathf.Max(1f, stock.fireTolerance) * spec.Toughness,
                    overpressureLimit = Mathf.Max(1f, stock.overpressureLimit),
                };
            if (body.impactDamage != null && part != body)
                part.impactDamage = new ImpactDamage { threshold = body.impactDamage.threshold, multiplier = body.impactDamage.multiplier };

            if (art != null)
            {
                art.SetParent(part.transform, true);
                if (IsSurface(spec.Name)) FitSurface(root, part, art);
            }
            if (!IsSurface(spec.Name)) part.liftNormal = Fs76Template.Pivot(spec.Name + "_LiftNormal", part.transform, part.transform.position, LiftFrame(root, spec.Name));
            if (spec.Name.StartsWith("Wing", StringComparison.Ordinal) || spec.Name.StartsWith("VTail", StringComparison.Ordinal))
                part.liftNormal.position = LiftPoint(root, spec.Name);

            if (parent == null)
            {
                part.Joints = Array.Empty<PartJoint>();
                continue;
            }
            Transform anchor = Fs76Template.Pivot(spec.Name + "_JointAnchor", part.transform, part.transform.position, root.rotation);
            float strength = spec.Critical ? 1500000f : IsSurface(spec.Name) ? 250000f : 700000f;
            part.Joints = new[]
            {
                new PartJoint
                {
                    connectedPart = parent,
                    tensor = null,
                    solverIterations = 10,
                    breakForce = strength,
                    breakTorque = strength,
                    anchor = anchor,
                    breakSound = tear,
                },
            };
            AirframeFracture.Bind(part, nodes, Art + spec.Name, art);
        }

        // What still belongs to the donor's own parts goes with them.
        var mine = new HashSet<AeroPart>(parts.Values);
        foreach (ControlSurfacePhysics old in aircraft.GetComponentsInChildren<ControlSurfacePhysics>(true)) Object.DestroyImmediate(old);
        foreach (ControlSurface old in aircraft.GetComponentsInChildren<ControlSurface>(true))
            if (!(old.attachedSurface is AeroPart owner && mine.Contains(owner))) Object.DestroyImmediate(old);
        foreach (CargoRamp old in aircraft.GetComponentsInChildren<CargoRamp>(true)) Object.DestroyImmediate(old);
        foreach (SlingloadHook old in aircraft.GetComponentsInChildren<SlingloadHook>(true)) Object.DestroyImmediate(old);
        foreach (BayDoor old in aircraft.GetComponentsInChildren<BayDoor>(true)) Object.DestroyImmediate(old);
        foreach (Airbrake old in aircraft.GetComponentsInChildren<Airbrake>(true)) Object.DestroyImmediate(old);
        foreach (AeroPart old in donorParts)
        {
            if (old == null || old == body) continue;
            foreach (Collider c in old.GetComponents<Collider>()) Object.DestroyImmediate(c);
            Object.DestroyImmediate(old);
        }

        if (nodes.TryGetValue("CenterOfMass", out Transform centre)) centre.SetParent(body.transform, true);
        FitFuel(aircraft, parts[Rh68Parts.Root], tank);
        return parts;
    }

    private static bool IsSurface(string name) =>
        name.StartsWith("Flap_", StringComparison.Ordinal) || name.StartsWith("Ruddervator_", StringComparison.Ordinal);

    // Lift acts along the frame's up. The upper wing falls outwards by 17.6 degrees, the lower one rises by 17.2, the fins stand 30.3 off the upright.
    private static Quaternion LiftFrame(Transform root, string name)
    {
        float side = name.EndsWith("_R", StringComparison.Ordinal) ? 1f : -1f;
        if (name.StartsWith("WingUp", StringComparison.Ordinal))
            return FrameFromHinge(root, new Vector3(.953f, -.303f * side, 0f), new Vector3(.303f * side, .953f, 0f)) * Quaternion.Euler(-2f, 0f, 0f);
        if (name.StartsWith("WingLow", StringComparison.Ordinal))
            return FrameFromHinge(root, new Vector3(.955f, .296f * side, 0f), new Vector3(-.296f * side, .955f, 0f)) * Quaternion.Euler(-2f, 0f, 0f);
        if (name.StartsWith("VTail", StringComparison.Ordinal))
            return FrameFromHinge(root, new Vector3(.864f, .504f * side, 0f), new Vector3(-.504f * side, .864f, 0f)) * Quaternion.Euler(1f, 0f, 0f);
        return root.rotation;
    }

    // A third of the chord behind the leading edge, half way out: taken from spec.py.
    private static Vector3 LiftPoint(Transform root, string name)
    {
        float side = name.EndsWith("_R", StringComparison.Ordinal) ? 1f : -1f;
        Vector3 at = name.StartsWith("WingUp", StringComparison.Ordinal) ? new Vector3(1.48f, .12f, -.76f)
            : name.StartsWith("WingLow", StringComparison.Ordinal) ? new Vector3(1.46f, -.60f, -1.16f) : new Vector3(.94f, .61f, -5.38f);
        at.x *= side;
        return root.TransformPoint(at);
    }

    private static Quaternion FrameFromHinge(Transform root, Vector3 localRight, Vector3 localUp)
    {
        Vector3 right = root.TransformDirection(localRight).normalized;
        Vector3 forward = Vector3.Cross(right, root.TransformDirection(localUp)).normalized;
        return Quaternion.LookRotation(forward, Vector3.Cross(forward, right));
    }

    // The game turns a surface about its hinge's right axis; a positive angle lifts the trailing edge. The axes are the swept hinge lines of the model.
    private static void FitSurface(Transform root, AeroPart part, Transform art)
    {
        bool tail = part.name.StartsWith("Ruddervator", StringComparison.Ordinal);
        float side = part.name.EndsWith("_R", StringComparison.Ordinal) ? 1f : -1f;
        Quaternion frame = tail
            ? FrameFromHinge(root, new Vector3(.828f, .483f * side, -.286f * side), new Vector3(-.504f * side, .864f, 0f))
            : FrameFromHinge(root, new Vector3(.936f, -.298f * side, -.188f * side), new Vector3(.303f * side, .953f, 0f));
        Transform hinge = Fs76Template.Pivot(part.name + "_Hinge", part.transform, art.position, frame);
        art.SetParent(hinge, true);
        ControlSurface surface = part.gameObject.AddComponent<ControlSurface>();
        surface.attachedSurface = part;
        surface.visibleMesh = hinge.gameObject;
        surface.flap = false;
        surface.servoSpeed = tail ? 140f : 120f;
        surface.pitchRange = tail ? -16f : 0f;
        surface.rollRange = tail ? 0f : 10f * side;             // -10 is as far down as the cove lets it go the other way
        surface.yawRange = tail ? -16f * side : 0f;
        surface.brakeRange = 0f;
        part.liftNormal = hinge;
    }

    private static void KeepDonorSystems(Aircraft aircraft, Transform root)
    {
        void Keep<T>() where T : Component
        {
            foreach (T c in aircraft.GetComponentsInChildren<T>(true))
                if (c != null && c.transform != root) c.transform.SetParent(root, true);
        }
        Keep<global::Cockpit>();
        Keep<Canopy>();
        Keep<Pilot>();
        Keep<RotorShaft>();
        Keep<TurbineEngine>();
        Keep<Transmission>();
        Keep<Downwash>();
        Keep<LandingGear>();
        Keep<TargetDetector>();
        Keep<TargetCam>();
        Keep<LaserDesignator>();
        Keep<RadarLocator>();
        Keep<NavLights>();
        Keep<Countermeasure>();
    }

    private static void FitFuel(Aircraft aircraft, AeroPart host, FuelTank donor)
    {
        if (donor == null) return;
        List<FuelTank> known = aircraft.GetFuelTanks();
        if (known != null) known.Clear();
        FuelTank tank = host.gameObject.AddComponent<FuelTank>();
        tank.leakThreshold = donor.leakThreshold;
        tank.leakPerHP = donor.leakPerHP;
        tank.maxLeakRate = donor.maxLeakRate;
        tank.ruptureGMin = donor.ruptureGMin;
        tank.ruptureGMax = donor.ruptureGMax;
        tank.ignitionGMin = donor.ignitionGMin;
        tank.ignitionGMax = donor.ignitionGMax;
        tank.ignitionBlastMin = donor.ignitionBlastMin;
        tank.ignitionBlastMax = donor.ignitionBlastMax;
        tank.ignitionPierceMin = donor.ignitionPierceMin;
        tank.ignitionPierceMax = donor.ignitionPierceMax;
        tank.fireIntensity = donor.fireIntensity;
        tank.fireEffect = donor.fireEffect;
        tank.fireball = donor.fireball;
        tank.leakEffect = donor.leakEffect;
        tank.aircraft = aircraft;
        tank.part = host;
        tank.fuelCapacity = tank.fuelMass = Rh68Specs.FuelCapacityKg;
        foreach (FuelTank old in aircraft.GetComponentsInChildren<FuelTank>(true))
            if (old != null && old != tank) Object.DestroyImmediate(old);
        aircraft.RecalcFuelCapacity();
    }

    // ---- gear ----

    private static float RefitGear(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        LandingGear nose = null, left = null, right = null;
        foreach (LandingGear leg in aircraft.GetComponentsInChildren<LandingGear>(true))
        {
            float x = aircraft.transform.InverseTransformPoint(leg.transform.position).x;
            if (leg.steering && nose == null) nose = leg;
            else if (x < 0f && left == null) left = leg;
            else if (x >= 0f && right == null) right = leg;
            else Object.DestroyImmediate(leg.gameObject);
        }
        if (nose == null || left == null || right == null) throw new InvalidOperationException("RH-68 donor " + DonorKey + " has no nose leg and two main legs.");

        float lowest = Mathf.Min(FitLeg(aircraft, nose, parts["Fuselage_Cockpit"], nodes, "Front", 0),
            Mathf.Min(FitLeg(aircraft, left, parts["Sponson_L"], nodes, "Left", -1), FitLeg(aircraft, right, parts["Sponson_R"], nodes, "Right", 1)));
        AddDoor(aircraft, nose, parts["Fuselage_Cockpit"].transform, nodes, "LG_Front_Door_L", 94f);
        AddDoor(aircraft, nose, parts["Fuselage_Cockpit"].transform, nodes, "LG_Front_Door_R", -94f);
        return -lowest;
    }

    private static float FitLeg(Aircraft aircraft, LandingGear leg, AeroPart host, Dictionary<string, Transform> nodes, string tag, int side)
    {
        Transform root = aircraft.transform;
        bool nose = side == 0;
        Transform strut = nodes["LG_" + tag + "_Strut"], piston = nodes["LG_" + tag + "_Piston"], wheel = nodes["LG_" + tag + "_Wheel"];
        foreach (Collider old in leg.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(old);
        foreach (Renderer old in leg.GetComponentsInChildren<Renderer>(true)) old.enabled = false;
        foreach (Animator old in leg.GetComponentsInChildren<Animator>(true)) old.enabled = false;

        Vector3 axleAt = wheel.position;
        Bounds tyre = wheel.GetComponent<MeshFilter>().sharedMesh.bounds;
        float radius = Mathf.Max(tyre.extents.y, tyre.extents.z);
        float share = nose ? Rh68Specs.NoseLoadShare : Rh68Specs.MainLoadShare, spring = nose ? Rh68Specs.NoseSpringRate : Rh68Specs.MainSpringRate;

        // The game folds a leg by a positive turn about its hinge's right axis: aft, as both kinds of leg go here.
        Transform mount = Fs76Template.Pivot("Rh68GearMount_" + tag, host.transform, strut.position, root.rotation);
        Transform hinge = Fs76Template.Pivot("Rh68GearHinge_" + tag, mount, strut.position, root.rotation);
        hinge.localRotation = Quaternion.identity;
        leg.transform.SetParent(hinge, false);
        leg.transform.localScale = Vector3.one;
        leg.transform.SetPositionAndRotation(hinge.position, root.rotation);

        // The model stands on its wheels, so the spring already carries the weight there.
        float sag = Rh68Specs.MaxMassKg * share * 9.81f / spring;
        Transform stop = Fs76Template.Pivot("Rh68BumpStop_" + tag, hinge, axleAt + root.up * (Rh68Specs.GearTravelM - radius - sag), root.rotation);
        Transform unsprung = Fs76Template.Pivot("Rh68Unsprung_" + tag, hinge, axleAt, root.rotation);
        Transform axle = Fs76Template.Pivot("Rh68Axle_" + tag, unsprung, axleAt, root.rotation);
        Transform spin;
        Transform arm = null;
        if (nose)
        {
            strut.SetParent(hinge, true);
            spin = Fs76Template.Pivot("Rh68WheelSpin_" + tag, axle, axleAt, root.rotation);
            wheel.SetParent(spin, true);
            piston.SetParent(axle, true);                       // the fork steers with its wheel
        }
        else
        {
            // Arm, fork and wheel are one lever: the rig turns it as far as the spring gives way.
            arm = Fs76Template.Pivot("Rh68Arm_" + tag, hinge, strut.position, root.rotation);
            strut.SetParent(arm, true);
            spin = Fs76Template.Pivot("Rh68WheelSpin_" + tag, arm, axleAt, root.rotation);
            wheel.SetParent(spin, true);
            piston.SetParent(arm, true);
        }

        BoxCollider wreck = unsprung.gameObject.AddComponent<BoxCollider>();
        wreck.size = new Vector3(tyre.size.x, radius * 2f, radius * 2f);
        wreck.enabled = false;

        leg.aircraft = aircraft;
        leg.attachedPart = host;
        leg.gearHinge = hinge;
        leg.bumpStop = stop.gameObject;
        leg.castPoint = stop;
        leg.unsprung = unsprung.gameObject;
        leg.axle = axle;
        leg.wheels = new[] { spin };
        leg.wheelRadius = radius;
        leg.suspensionTravel = Rh68Specs.GearTravelM;
        leg.maxCompression = Rh68Specs.GearMaxCompressionM;
        leg.springRate = spring;
        leg.dampingRate = nose ? Rh68Specs.NoseDampingRate : Rh68Specs.MainDampingRate;
        leg.contactArea = nose ? 0.03f : 0.06f;
        leg.gearCollider = wreck;
        leg.steering = nose;
        leg.braked = !nose;
        leg.differentialBrakeFactor = side;
        leg.steeringSpeed = nose ? 90f : 0f;
        leg.steeringLock = nose ? Rh68GearRig.MaxSteerDeg : 0f;
        leg.hingeBaseAngles = Vector3.zero;
        leg.hingeFoldMotion = Vector3.zero;
        leg.foldDegrees = nose ? Rh68Specs.NoseFoldDeg : Rh68Specs.MainFoldDeg;
        leg.foldSpeed = leg.foldDegrees / 1.6f;
        leg.strutRotationTransform = axle;
        leg.strutRotation = 0f;
        leg.extendedDrag = host.dragArea + (nose ? 0.03f : 0.06f);
        leg.joints = Array.Empty<LandingGear.IKJoint>();
        leg.movingParts = Array.Empty<GearPart>();
        leg.gearDoors = new List<LandingGear.GearDoor>();
        if (leg.dust != null)
        {
            leg.dust.transform.SetParent(unsprung, false);
            leg.dust.transform.localPosition = Vector3.down * radius;
            if (leg.dust.TryGetComponent(out ParticleSystemRenderer dust)) dust.enabled = true;
        }

        Transform cylinder = nose ? null : nodes["LG_" + tag + "_Cylinder"];
        hinge.gameObject.AddComponent<Rh68GearRig>().Configure(leg, arm, cylinder, nose ? null : piston, nose);
        return root.InverseTransformPoint(axleAt).y - radius;
    }

    private static void AddDoor(Aircraft aircraft, LandingGear leg, Transform host, Dictionary<string, Transform> nodes, string name, float shutDeg)
    {
        Transform door = nodes[name];
        Transform basis = Fs76Template.Pivot("Rh68DoorBasis_" + name, host, door.position, aircraft.transform.rotation * Quaternion.Euler(0f, 0f, shutDeg));
        Transform pivot = Fs76Template.Pivot("Rh68DoorPivot_" + name, basis, door.position, aircraft.transform.rotation);
        pivot.localRotation = Quaternion.Euler(0f, 0f, -shutDeg);
        door.SetParent(pivot, true);
        leg.gearDoors.Add(new LandingGear.GearDoor { transform = pivot, openAngle = new Vector3(0f, 0f, -shutDeg), closedAngle = Vector3.zero });
    }

    // ---- sensors ----

    private static void RefitSensors(Encyclopedia encyclopedia, Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        Transform root = aircraft.transform;
        AeroPart nose = parts["Fuselage_Nose"], cockpit = parts["Fuselage_Cockpit"], tail = parts["Fuselage_Tail"];
        Transform eye = Fs76Template.Pivot("Rh68Scanner", nose.transform, nodes["Scanner"].position, root.rotation);

        Radar radar = Cb43Template.EnsureEquipment<Radar>(aircraft, encyclopedia, "RH68");
        LaserDesignator laser = Cb43Template.EnsureEquipment<LaserDesignator>(aircraft, encyclopedia, "RH68");
        foreach (TargetDetector detector in aircraft.GetComponentsInChildren<TargetDetector>(true))
        {
            detector.SetAttachedUnit(aircraft);
            detector.part = nose;
            detector.scanner = eye;
            detector.rotators = Array.Empty<TargetDetector.Rotator>();
        }
        if (radar != null) aircraft.radar = radar;
        if (laser != null)
        {
            laser.unitPart = nose;
            laser.aircraft = aircraft;
            laser.transform.SetParent(eye, false);
            laser.transform.localPosition = Vector3.zero;
        }

        TargetCam cam = aircraft.targetCam != null ? aircraft.targetCam : aircraft.GetComponentInChildren<TargetCam>(true);
        if (cam != null)
        {
            cam.attachedPart = nose;
            cam.currentMount = cam.camMountForward = Fs76Template.Pivot("Rh68CamForward", nose.transform, nodes["TargetCam"].position, root.rotation);
            cam.camMountRear = Fs76Template.Pivot("Rh68CamRear", tail.transform, nodes["RearCam"].position, root.rotation * Quaternion.Euler(0f, 180f, 0f));
            cam.camMountLanding = Fs76Template.Pivot("Rh68CamLanding", cockpit.transform, nodes["LandingCam"].position, root.rotation * Quaternion.Euler(90f, 0f, 0f));
            cam.targetScreenRenderer = nodes["Tacscreen"].GetComponent<Renderer>();
            cam.vtolLandingCam = true;
        }

        Transform left = nodes["FlareEjector_L"], right = nodes["FlareEjector_R"];
        foreach (Countermeasure counter in aircraft.GetComponentsInChildren<Countermeasure>(true))
        {
            counter.aircraft = aircraft;
            if (counter is FlareEjector flares)
            {
                flares.flareDoors = Array.Empty<FlareEjector.FlareDoor>();
                flares.ejectionPoints = new[]
                {
                    new FlareEjector.EjectionPoint { part = tail, transform = left },
                    new FlareEjector.EjectionPoint { part = tail, transform = right },
                };
            }
            else if (counter is ChaffEjector chaff)
            {
                chaff.flareDoors = Array.Empty<ChaffEjector.ChaffDoor>();
                chaff.ejectionPoints = new[]
                {
                    new ChaffEjector.EjectionPoint { part = tail, transform = left },
                    new ChaffEjector.EjectionPoint { part = tail, transform = right },
                };
            }
        }

        foreach (GameObject prop in aircraft.groundEquipment)
            if (prop != null) prop.SetActive(false);
        aircraft.groundEquipment = Array.Empty<GameObject>();
    }

    internal static Bounds ComputeLocalBounds(Transform space, Renderer[] renderers)
    {
        var result = new Bounds(Vector3.zero, Vector3.one * 0.4f);
        bool any = false;
        foreach (Renderer r in renderers)
        {
            if (r == null) continue;
            Vector3 centre = space.InverseTransformPoint(r.bounds.center), half = r.bounds.extents;
            if (!any) { result = new Bounds(centre, half * 2f); any = true; }
            else { result.Encapsulate(centre - half); result.Encapsulate(centre + half); }
        }
        return result;
    }
}

/// <summary>What a hit costs: a pod its propeller, the deck its engines, the nose gun and sight.</summary>
internal sealed class Rh68Damage : MonoBehaviour
{
    [SerializeField] private UnitPart podLeft, podRight, engines, nose, hub;

    internal bool NoseLost => Lost(nose) || nose.hitPoints <= 15f;
    internal bool HubLost => Lost(hub) || Lost(engines);
    internal float PropHealth(bool left) => Health(left ? podLeft : podRight);

    internal void Configure(Dictionary<string, AeroPart> parts)
    {
        podLeft = parts["Pod_L"];
        podRight = parts["Pod_R"];
        engines = parts["Fuselage_Engines"];
        nose = parts["Fuselage_Nose"];
        hub = parts["RotorHub"];
    }

    private static bool Lost(UnitPart part) => part == null || part.IsDetached();

    // The propeller turns as long as its gearbox does: down to 30 per cent of the pod it gives all it has.
    private static float Health(UnitPart part) => Lost(part) ? 0f : Mathf.InverseLerp(5f, 30f, part.hitPoints);
}

/// <summary>What the menu asks of the player's own RH-68.</summary>
internal sealed class Rh68Control : MonoBehaviour, ISceneService
{
    private Aircraft trackedAircraft;
    private Rh68StealthSystems stealth;

    internal bool Active => trackedAircraft != null && !trackedAircraft.disabled && stealth != null;
    internal byte EmconMode => stealth != null ? (byte)stealth.EmconMode : (byte)0;
    internal bool TfrNoe => stealth != null && stealth.TfrNoe;
    internal bool CcaLink => stealth != null && stealth.CcaLink;

    internal static void Say(string text, float seconds = 4f)
    {
        if (string.IsNullOrEmpty(text)) return;
        if (SceneSingleton<GameplayUI>.i != null)
            SceneSingleton<GameplayUI>.i.GameMessage(text, seconds);
    }

    private void OnDisable() => ResetForScene();

    public void ResetForScene()
    {
        trackedAircraft = null;
        stealth = null;
    }

    private void Update()
    {
        Aircraft local = SceneSingleton<CombatHUD>.i != null ? SceneSingleton<CombatHUD>.i.aircraft : null;
        if (local == null || local.disabled || !Rh68Template.Is(local))
        {
            ResetForScene();
            return;
        }
        if (local == trackedAircraft) return;
        trackedAircraft = local;
        stealth = local.GetComponent<Rh68StealthSystems>();
    }

    internal void SetEmcon(byte mode)
    {
        if (trackedAircraft == null || mode > (byte)Rh68EmconMode.EmconSilent) return;
        Rh68Net.Request(trackedAircraft, Rh68Net.EmconAction, mode);
    }

    internal void ToggleTfrNoe()
    {
        if (trackedAircraft == null || stealth == null) return;
        Rh68Net.Request(trackedAircraft, Rh68Net.TfrNoeAction, (byte)(stealth.TfrNoe ? 0 : 1));
    }

    internal void ToggleCcaLink()
    {
        if (trackedAircraft == null || stealth == null) return;
        Rh68Net.Request(trackedAircraft, Rh68Net.CcaLinkAction, (byte)(stealth.CcaLink ? 0 : 1));
    }
}
