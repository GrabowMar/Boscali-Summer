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

/// <summary>Makes the VX-77 Stargazer out of the game's VL-49 Tarantula: own model and parts, two tilting pods on the stock tilt
/// controller with the CargoJet1's engines in them, its own gear, sensors, guns and stores.</summary>
internal static class Vx77Template
{
    internal const string Key = Vx77Domain.JsonKey;
    private const string EngineDonorKey = "CargoJet1";
    private const float GearSeconds = 7f;

    private static GameObject prefabHolder;
    private static NetworkManagerNuclearOption registeredManager;
    private static Encyclopedia catalogue;

    internal static AircraftDefinition Definition { get; private set; }

    internal static bool Is(Aircraft aircraft) =>
        aircraft != null && aircraft.definition != null && aircraft.definition.jsonKey == Key;

    internal static void Unlist(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null) return;
        encyclopedia.aircraft.RemoveAll(d => d != null && d.jsonKey == Key);
        encyclopedia.weaponMounts.RemoveAll(Vx77Weapons.IsSpecialMount);
    }

    internal static void Register(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null || !MissionProfile.AllowsModule(Vx77Domain.Subsystem) || !Vx77Visuals.HasBundlePrefab) return;
        if (Definition == null || Definition.unitPrefab == null)
        {
            if (!Encyclopedia.Lookup.TryGetValue(Vx77Domain.DonorKey, out UnitDefinition stock) ||
                !(stock is AircraftDefinition donor) || donor.unitPrefab == null ||
                !Encyclopedia.Lookup.TryGetValue(EngineDonorKey, out UnitDefinition other) ||
                !(other is AircraftDefinition engines) || engines.unitPrefab == null) return;
            Build(encyclopedia, donor, engines);
        }
        catalogue = encyclopedia;

        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        if (manager != null && manager.ClientObjectManager != null && registeredManager != manager)
        {
            manager.ClientObjectManager.RegisterPrefab(Definition.unitPrefab.GetComponent<NetworkIdentity>());
            registeredManager = manager;
        }
        Vx77Weapons.Register(encyclopedia); // before the aircraft, as in the first build: host and client must count alike
        if (!encyclopedia.aircraft.Contains(Definition)) encyclopedia.aircraft.Add(Definition);
        if (!encyclopedia.IndexLookup.Contains(Definition))
        {
            ((INetworkDefinition)Definition).LookupIndex = encyclopedia.IndexLookup.Count;
            encyclopedia.IndexLookup.Add(Definition);
        }
        Encyclopedia.Lookup[Key] = Definition;
        Debug.Log("[VX77] Registered " + Definition.unitName + " (" + Key + ") from donor " + Vx77Domain.DonorKey + ".");
    }

    internal static void Reset()
    {
        if (catalogue != null)
        {
            Unlist(catalogue);
            catalogue.aircraftAndVehiclesCache = null;
            Cb43Template.DropIndex(catalogue, Definition);
        }
        Vx77Weapons.Reset(catalogue);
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
        Vx77Visuals.Release();
    }

    private static void Build(Encyclopedia encyclopedia, AircraftDefinition donor, AircraftDefinition engineDonor)
    {
        // A build that failed earlier leaves a half-made prefab behind.
        if (prefabHolder != null) Object.DestroyImmediate(prefabHolder);
        prefabHolder = new GameObject("Vx77PrefabHolder");
        prefabHolder.SetActive(false);
        Object.DontDestroyOnLoad(prefabHolder);

        GameObject prefab = Object.Instantiate(donor.unitPrefab, prefabHolder.transform, false);
        prefab.name = Key;
        prefab.GetComponent<NetworkIdentity>().PrefabHash = Vx77Domain.PrefabHash;
        Aircraft aircraft = prefab.GetComponent<Aircraft>();
        AircraftDefinition definition = Describe(donor, prefab);
        AircraftParameters parameters = definition.aircraftParameters;
        ((Unit)aircraft).definition = definition;

        Dictionary<string, Transform> nodes = Vx77Visuals.InstallModel(aircraft);
        Dictionary<string, AeroPart> parts = BuildParts(aircraft, nodes);
        FitPods(aircraft, parts);
        Turbofan[] engines = FitEngines(aircraft, engineDonor, parts, out JetNozzle[] nozzles);
        FitGear(aircraft, parts, nodes);
        FitSensors(encyclopedia, aircraft, parts, nodes);
        Vx77Systems systems = prefab.AddComponent<Vx77Systems>();
        systems.Bind(aircraft, parts, nodes, engines, nozzles);
        Vx77Weapons.Fit(encyclopedia, aircraft, parameters, parts, nodes, systems);
        Vx77Cockpit.Fit(aircraft, parameters, parts, nodes, engines);
        Vx77Visuals.Paint(aircraft, parameters, nodes);
        FitLamps(aircraft, nodes);

        AirframeEffects.ShowDonorParticles(aircraft);
        AirframeEffects.RehomeVapour(aircraft, "wingtipvortex_L", "Wing_L", new Vector3(0f, .5f, .2f));
        AirframeEffects.RehomeVapour(aircraft, "wingtipvortex_R", "Wing_R", new Vector3(1f, .5f, .2f));
        AirframeEffects.RehomeVapour(aircraft, "wingVapor_L", "Wing_L", new Vector3(.5f, .9f, .6f));
        AirframeEffects.RehomeVapour(aircraft, "wingVapor_R", "Wing_R", new Vector3(.5f, .9f, .6f));
        AirframeDamage.Standard(aircraft, "Pod_L", "Pod_R", "TailFan");
        AirframeHitboxes.Wire(aircraft);
        prefab.AddComponent<Cb43CollisionFilter>().Configure(aircraft);

        definition.mass = 0f;
        foreach (AeroPart part in parts.Values) definition.mass += part.mass;
        AirframeInternals.GroupLods(aircraft); // last: it replaces every LOD group
        Definition = definition;
    }

    private static AircraftDefinition Describe(AircraftDefinition donor, GameObject prefab)
    {
        AircraftDefinition d = Object.Instantiate(donor);
        d.name = d.jsonKey = d.WorkshopTag = Key;
        d.unitName = Vx77Domain.UnitName;
        d.code = Vx77Domain.Code;
        d.bogeyName = "Heavy VTOL Gunship";
        d.description =
            "A two-seat VTOL gunship. Each wing tip carries a tilting pod with two jet engines on one shared shaft, and a fan in the " +
            "tail holds the nose up in the hover. A 30 mm gun follows the crew's eyes under the nose, and once the wheels are up a " +
            "railgun drops out of the belly. Missiles and bombs ride in the sponson bays and on the wing pylons.";
        d.radarSize = Vx77Domain.RadarSize;
        d.value = Vx77Domain.ValueCredits;
        d.armorTier = Vx77Domain.ArmorTier;
        d.roleIdentity = new RoleIdentity { antiSurface = .9f, antiAir = .2f };
        d.spawnOffset = new Vector3(0f, Vx77Domain.SpawnOffsetY, 0f);
        d.restRotation = Vector3.zero;
        d.length = Vx77Domain.LengthM;
        d.width = Vx77Domain.SpanM;
        d.height = Vx77Domain.HeightM;
        d.unitPrefab = prefab;
        d.aircraftInfo.emptyWeight = Vx77Domain.EmptyMassKg;
        d.aircraftInfo.maxWeight = Vx77Domain.MaxMassKg;
        d.aircraftInfo.maxSpeed = Vx77Domain.MaxSpeedMs * 3.6f;

        AircraftParameters p = Object.Instantiate(donor.aircraftParameters);
        p.name = Key + "_Parameters";
        p.aircraftName = Vx77Domain.UnitName;
        p.aircraftGLimit = Vx77Domain.GLimit;
        p.maxSpeed = Vx77Domain.MaxSpeedMs;
        p.DefaultFuelLevel = Vx77Domain.DefaultFuelLevel;
        d.aircraftParameters = p;
        return d;
    }

    // ---- parts ----

    private static Dictionary<string, AeroPart> BuildParts(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        Transform root = aircraft.transform;
        AeroPart body = aircraft.GetComponent<AeroPart>();
        var cockpit = aircraft.cockpit as AeroPart;
        AeroPart[] donorParts = aircraft.GetComponentsInChildren<AeroPart>(true);
        AeroPart Donor(string name)
        {
            AeroPart found = Array.Find(donorParts, p => p.name == name);
            return found != null ? found : body;
        }
        AeroPart nose = Donor("nose");
        AeroPart wing = Donor("wing1_FL"), engine = Donor("engine_FL"), surface = Donor("flap_FL"), sponson = Donor("sponson_L");
        if (cockpit == null || nose == body) throw new InvalidOperationException("VX-77 donor has no cockpit or nose part.");
        AudioClip tear = null;
        foreach (AeroPart old in donorParts)
            if (tear == null && old.Joints != null && old.Joints.Length > 0) tear = old.Joints[0].breakSound;

        // The donor's rotors, drive, ramp, doors and canopies go first: they hold on to the parts that follow.
        DestroyAll<PropStrikeDetector>(aircraft);
        foreach (ConstantSpeedProp prop in aircraft.GetComponentsInChildren<ConstantSpeedProp>(true)) Silence(prop);
        DestroyAll<ConstantSpeedProp>(aircraft);
        foreach (TurbineEngine turbine in aircraft.GetComponentsInChildren<TurbineEngine>(true)) Silence(turbine);
        DestroyAll<TurbineEngine>(aircraft);
        DestroyAll<Transmission>(aircraft);
        DestroyAll<CargoRamp>(aircraft);
        DestroyAll<BayDoor>(aircraft);
        DestroyAll<ControlSurface>(aircraft);

        var parts = new Dictionary<string, AeroPart>(StringComparer.Ordinal);
        foreach (Cb43Domain.PartSpec spec in Vx77Domain.ExteriorParts)
        {
            Transform art = nodes[spec.Name];
            bool pod = spec.Name.StartsWith("Pod", StringComparison.Ordinal);
            AeroPart part = spec.Name == "Fuselage_Mid" ? body : spec.Name == "Cockpit" ? cockpit : spec.Name == "Fuselage_Nose" ? nose : null;
            AeroPart stock = part != null ? part
                : spec.Name.StartsWith("Wing", StringComparison.Ordinal) ? wing
                : pod ? engine
                : spec.Name.StartsWith("Sponson", StringComparison.Ordinal) ? sponson
                : IsSurface(spec.Name) ? surface : body;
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
                // A pod's art looks forward; its part stands it upright for the hover, and the tilt controller turns it from there.
                part.transform.SetPositionAndRotation(art.position, root.rotation * Quaternion.Euler(pod ? -90f : 0f, 0f, 0f));
            }
            parts.Add(spec.Name, part);

            part.parentUnit = aircraft;
            part.criticalPart = spec.Critical;
            part.mass = part.baseMass = spec.MassKg;
            part.hitPoints = 100f;
            part.integrityThreshold = -50f;
            part.structuralThreshold = part == body ? 0f : spec.Critical ? 10f : IsSurface(spec.Name) ? 28f : 18f;
            part.impactDamage = stock.impactDamage;
            part.hitSound = stock.hitSound;
            part.damageEffects = stock.damageEffects;
            part.disintegrationEffects = stock.disintegrationEffects;
            part.disintegrateObjects = Array.Empty<GameObject>();
            part.centerOfMass = part.transform; // AirframeHitboxes moves it to the middle of the hit shapes
            Cb43Template.ApplyDurability(spec, part, body, IsSurface(spec.Name) ? .65f : spec.Critical ? 1.15f : .88f);
            FitAero(spec.Name, part, stock);
            foreach (Collider old in part.GetComponents<Collider>()) Object.DestroyImmediate(old);

            if (pod)
            {
                art.SetParent(part.transform, false);
                art.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            }
            else if (IsSurface(spec.Name) && !spec.Name.StartsWith("VTail", StringComparison.Ordinal) &&
                     !spec.Name.StartsWith("Ventral", StringComparison.Ordinal)) FitSurface(root, part, art);
            else
            {
                if (part != body) art.SetParent(part.transform, true);
                part.liftNormal = Pivot(spec.Name + "_Lift", part.transform, part.transform.position, FinFrame(root, spec.Name));
            }

            // The pods hang on the tilt controller's hinges instead.
            part.Joints = part == body || pod ? Array.Empty<PartJoint>() : new[]
            {
                new PartJoint
                {
                    connectedPart = parts[spec.ParentName], solverIterations = 12,
                    breakForce = spec.Critical ? 12e6f : 5e6f, breakTorque = spec.Critical ? 12e6f : 5e6f,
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

    private static void DestroyAll<T>(Aircraft aircraft) where T : Component
    {
        foreach (T old in aircraft.GetComponentsInChildren<T>(true)) Object.DestroyImmediate(old);
    }

    private static void Silence(Component engine)
    {
        foreach (AudioSource sound in engine.GetComponentsInChildren<AudioSource>(true)) sound.enabled = false;
    }

    private static bool IsSurface(string name) =>
        name.StartsWith("Flap", StringComparison.Ordinal) || name.StartsWith("Aileron", StringComparison.Ordinal) ||
        name.StartsWith("Stab", StringComparison.Ordinal) || name.StartsWith("Ruddervator", StringComparison.Ordinal) ||
        name.StartsWith("VTail", StringComparison.Ordinal) || name.StartsWith("Ventral", StringComparison.Ordinal);

    // Lift acts along the frame's up: the fins lean, everything else is level.
    private static Quaternion FinFrame(Transform root, string name)
    {
        bool right = name.EndsWith("_R", StringComparison.Ordinal);
        if (name.StartsWith("VTail", StringComparison.Ordinal))
            return FrameFromHinge(root, right ? new Vector3(.78f, .57f, -.25f) : new Vector3(.78f, -.57f, .25f),
                right ? new Vector3(-.57f, .78f, 0f) : new Vector3(.57f, .78f, 0f));
        if (name.StartsWith("Ventral", StringComparison.Ordinal))
            return FrameFromHinge(root, right ? new Vector3(.45f, -.89f, 0f) : new Vector3(.45f, .89f, 0f),
                right ? new Vector3(.89f, .45f, 0f) : new Vector3(-.89f, .45f, 0f));
        return root.rotation;
    }

    private static Quaternion FrameFromHinge(Transform root, Vector3 localRight, Vector3 localUp)
    {
        Vector3 right = root.TransformDirection(localRight).normalized;
        Vector3 forward = Vector3.Cross(right, root.TransformDirection(localUp)).normalized;
        return Quaternion.LookRotation(forward, Vector3.Cross(forward, right));
    }

    private static void FitSurface(Transform root, AeroPart part, Transform art)
    {
        bool right = part.name.EndsWith("_R", StringComparison.Ordinal);
        bool flap = part.name.StartsWith("Flap", StringComparison.Ordinal), aileron = part.name.StartsWith("Aileron", StringComparison.Ordinal);
        bool tail = part.name.StartsWith("Ruddervator", StringComparison.Ordinal);
        Quaternion frame = tail
            ? FrameFromHinge(root, right ? new Vector3(.78f, .57f, -.25f) : new Vector3(.78f, -.57f, .25f),
                right ? new Vector3(-.57f, .78f, 0f) : new Vector3(.57f, .78f, 0f))
            : flap || aileron ? FrameFromHinge(root, new Vector3(.978f, 0f, right ? .204f : -.204f), Vector3.up) : root.rotation;
        // The game turns the hinge about its right axis; a positive angle lifts the trailing edge.
        Transform hinge = Pivot(part.name + "_Hinge", part.transform, art.position, frame);
        art.SetParent(hinge, true);
        ControlSurface surface = part.gameObject.AddComponent<ControlSurface>();
        surface.attachedSurface = part;
        surface.visibleMesh = hinge.gameObject;
        surface.flap = flap;
        surface.servoSpeed = flap ? 24f : aileron ? 110f : 120f;
        surface.pitchRange = flap ? 45f : aileron ? 0f : tail ? -18f : -15f;
        surface.rollRange = aileron ? (right ? 20f : -20f) : 0f;
        surface.yawRange = tail ? (right ? -22f : 22f) : 0f;
        part.liftNormal = hinge;
    }

    private static void FitAero(string name, AeroPart part, AeroPart stock)
    {
        string kind = name.EndsWith("_L", StringComparison.Ordinal) || name.EndsWith("_R", StringComparison.Ordinal) ? name.Substring(0, name.Length - 2) : name;
        (float wing, float drag) = kind switch
        {
            "Fuselage_Mid" => (20f, 1.1f),
            "Cockpit" => (4f, .4f),
            "Fuselage_Nose" => (2f, .35f),
            "Radar_Dome" => (0f, .2f),
            "TailFan" => (0f, .2f),
            "Sponson" => (3f, .45f),
            "Wing" => (35f, .5f),
            "Pod" => (3f, .35f),
            "Flap" => (8f, .05f),
            "Aileron" => (5f, .05f),
            "VTail" => (6f, .1f),
            "Ruddervator" => (3f, .05f),
            "Ventral" => (1.5f, .08f),
            "Stab" => (9f, .1f),
            _ => (0f, .05f),
        };
        part.SetWingArea(wing);
        part.dragArea = drag;
        part.streamlining = kind == "Fuselage_Mid" ? 1.2f : stock.streamlining;
        part.wingEffectiveness = 1f;
        part.airflowChanneling = 0f;
        part.centerOfLift = Vector3.zero;
        part.airfoil = stock.airfoil;
    }

    private static void FitTanks(Aircraft aircraft, Dictionary<string, AeroPart> parts)
    {
        FuelTank[] old = aircraft.GetComponentsInChildren<FuelTank>(true);
        string settings = JsonUtility.ToJson(old[0]);
        foreach (Cb43Domain.TankSpec spec in Vx77Domain.FuelTanks)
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

    // ---- pods and engines ----

    // The stock tilt controller turns the pods on their hinges, as it turns the Tarantula's wings.
    private static void FitPods(Aircraft aircraft, Dictionary<string, AeroPart> parts)
    {
        Transform root = aircraft.transform;
        TiltWingController tilt = aircraft.GetComponent<TiltWingController>();
        var joints = new TiltWingController.RotatorInput[2];
        for (int i = 0; i < 2; i++)
        {
            string side = i == 0 ? "_L" : "_R";
            AeroPart pod = parts["Pod" + side], wing = parts["Wing" + side];
            // The controller turns the anchor about its own forward, here the aircraft's right: a positive turn tips the thrust forward.
            Transform basis = Pivot("Tilt_Basis" + side, wing.transform, pod.transform.position, root.rotation * Quaternion.Euler(0f, 90f, 0f));
            Transform anchor = Pivot("Tilt_Anchor" + side, basis, pod.transform.position, basis.rotation);
            anchor.localRotation = Quaternion.identity;
            joints[i] = new TiltWingController.RotatorInput
            {
                part = pod, anchor = anchor, connectedParts = new[] { wing }, links = Array.Empty<TiltWingController.RotatorLinkage>(),
                minAngle = Vx77Domain.TiltMinDeg, maxAngle = Vx77Domain.TiltMaxDeg, rotationSpeed = Vx77Domain.TiltRateDegPerSec,
                spring = 2.5e7f, damp = 9.5e5f, breakStrength = 1.2e7f, currentAngle = 0f,
            };
        }
        tilt.rotatingJoints = joints;
        tilt.tiltTransitionRate = Vx77Domain.TiltTransitionRate;
        tilt.tiltAtSpeed = new AnimationCurve(Array.ConvertAll(Vx77Domain.TiltAtSpeed, k => new Keyframe(k.SpeedMs, k.Command)));
    }

    // Four of the CargoJet1's turbofans make the thrust and the noise; one of its nozzles on each pod pushes what Vx77Systems shares out.
    private static Turbofan[] FitEngines(Aircraft aircraft, AircraftDefinition engineDonor, Dictionary<string, AeroPart> parts, out JetNozzle[] nozzles)
    {
        Turbofan stockFan = engineDonor.unitPrefab.GetComponentInChildren<Turbofan>(true);
        JetNozzle stockNozzle = engineDonor.unitPrefab.GetComponentInChildren<JetNozzle>(true);
        if (stockFan == null || stockNozzle == null) throw new InvalidOperationException("VX-77 needs the CargoJet1's engines.");

        var engines = new Turbofan[Vx77Domain.EngineCount];
        for (int i = 0; i < engines.Length; i++)
        {
            AeroPart pod = parts[i < 2 ? "Pod_L" : "Pod_R"];
            Turbofan fan = engines[i] = Clone(stockFan.gameObject, pod.transform, "Engine_" + (i + 1)).GetComponent<Turbofan>();
            fan.transform.SetLocalPositionAndRotation(new Vector3(0f, i % 2 == 0 ? .7f : -.7f, 0f), Quaternion.identity);
            fan.part = pod;
            fan.nozzles = Array.Empty<JetNozzle>();
            fan.vectoringTransforms = Array.Empty<Transform>();
            fan.rotators = Array.Empty<Turbofan.Rotator>();
            fan.criticalParts = new[] { new Turbofan.CriticalPart { part = pod, threshold = 40f, weight = 1f } };
            fan.reverseThrustEfficiency = 0f;
            fan.reverseThrustAnimators = Array.Empty<Turbofan.ReverseThrustAnimator>();
            fan.reverseThrustTransform = null;
            fan.thrustVectoring = Vector3.zero;
            fan.splitThrustFactor = 0f;
            fan.staticThrust = Vx77Domain.EngineThrustN;
            fan.speedThrust = new AnimationCurve(Array.ConvertAll(fan.speedThrust.keys, k => new Keyframe(
                k.time * Vx77Domain.FanSpeedScale, k.value, k.inTangent / Vx77Domain.FanSpeedScale, k.outTangent / Vx77Domain.FanSpeedScale)));
            fan.fuelConsumptionMin = Vx77Domain.FuelMinKgS;
            fan.fuelConsumptionMax = Vx77Domain.FuelMaxKgS;
            fan.failureMessage = "ENGINE " + (i + 1) + " FIRE";
        }

        nozzles = new JetNozzle[2];
        for (int i = 0; i < 2; i++)
        {
            AeroPart pod = parts[i == 0 ? "Pod_L" : "Pod_R"];
            Transform aim = Pivot("PodThrust", pod.transform, pod.transform.TransformPoint(new Vector3(0f, 0f, -2.3f)), pod.transform.rotation);
            GameObject exit = Clone(stockNozzle.gameObject, aim, "PodNozzle");
            exit.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            JetNozzle nozzle = nozzles[i] = exit.GetComponent<JetNozzle>();
            nozzle.part = pod;
            nozzle.turbojet = null;
            nozzle.engine = null;
            nozzle.thrustTransform = aim;
            nozzle.thrustProportion = 1f;
            nozzle.vectorTransforms = Array.Empty<Transform>();
            nozzle.afterburners = Array.Empty<JetNozzle.Afterburner>();
        }
        aircraft.nozzles = nozzles;

        PowerSupply power = aircraft.GetComponent<PowerSupply>();
        power.powerSources = Array.ConvertAll(engines, e => e.gameObject);

        Downwash wash = aircraft.GetComponentInChildren<Downwash>(true);
        if (wash != null)
        {
            wash.downwashSources = new[]
            {
                new Downwash.DownwashSource { thrustSourceObject = engines[0].gameObject, castTransform = nozzles[0].thrustTransform, maxThrust = Vx77Domain.EngineThrustN },
                new Downwash.DownwashSource { thrustSourceObject = engines[2].gameObject, castTransform = nozzles[1].thrustTransform, maxThrust = Vx77Domain.EngineThrustN },
            };
            foreach (Transform dust in new[] { wash.transform, wash.dustTransform, wash.waterSprayTransform })
                if (dust != null)
                    foreach (ParticleSystemRenderer spray in dust.GetComponentsInChildren<ParticleSystemRenderer>(true)) spray.enabled = true;
        }
        return engines;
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

    // ---- gear ----

    private static void FitGear(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        LandingGear nose = null;
        var main = new LandingGear[2];
        foreach (LandingGear leg in aircraft.GetComponentsInChildren<LandingGear>(true))
        {
            if (leg.name.StartsWith("gear_F", StringComparison.OrdinalIgnoreCase))
            {
                if (nose == null) nose = leg;
                else Object.DestroyImmediate(leg); // the Tarantula has two nose legs
            }
            else main[leg.name.EndsWith("_L", StringComparison.OrdinalIgnoreCase) ? 0 : 1] = leg;
        }
        if (nose == null || main[0] == null || main[1] == null) throw new InvalidOperationException("VX-77 donor has no nose and two main legs.");
        float mass = Vx77Domain.EmptyMassKg + Vx77Domain.FuelInternalKg * Vx77Domain.DefaultFuelLevel;

        for (int i = 0; i < 2; i++)
        {
            string side = i == 0 ? "_L" : "_R";
            LandingGear leg = main[i];
            leg.steering = false;
            leg.braked = true;
            FitLeg(aircraft, leg, parts["Sponson" + side], nodes["Gear_Main" + side],
                new[] { nodes["Wheel_Main_In" + side], nodes["Wheel_Main_Out" + side] }, null, false, Vx77Domain.MainGear, 1.1f, mass);
            FitStrut(leg, nodes["Strut_Main" + side], nodes["StrutRod_Main" + side]);
            leg.extendedDrag = .6f;
        }

        nose.steering = true;
        nose.braked = false;
        FitLeg(aircraft, nose, parts["Fuselage_Nose"], nodes["Gear_Nose"],
            new[] { nodes["Wheel_Nose_L"], nodes["Wheel_Nose_R"] }, nodes["Gear_Nose_Lower"], true, Vx77Domain.NoseGear, .7f, mass);
        FitStrut(nose, nodes["NoseJack"], nodes["NoseJackRod"]);
        nose.extendedDrag = .3f;
        Vector3 rearAxis = new Vector3(0f, -.13f, .99f);
        AddDoor(nose, nodes["GearDoor_Nose_Flap"], new Vector3(100f, 0f, 0f));
        AddDoor(nose, nodes["GearDoor_Nose_Rear_L"], Wrap(Quaternion.AngleAxis(-100f, rearAxis).eulerAngles));
        AddDoor(nose, nodes["GearDoor_Nose_Rear_R"], Wrap(Quaternion.AngleAxis(-100f, -rearAxis).eulerAngles));
        float wheelbase = aircraft.transform.InverseTransformVector(nodes["Wheel_Nose_L"].position - nodes["Wheel_Main_In_L"].position).z;
        nose.gameObject.AddComponent<Cb43NoseSteerLimiter>().Bind(nose, wheelbase);
        // The front doors open only while the leg moves: Vx77Systems turns them.
        foreach (string name in new[] { "GearDoor_Nose_Front_L", "GearDoor_Nose_Front_R" }) Frame(nodes[name]);
    }

    private static void FitLeg(Aircraft aircraft, LandingGear leg, AeroPart host, Transform art, Transform[] wheels, Transform slide,
        bool forward, Cb43Domain.GearSpec spec, float width, float mass)
    {
        Transform root = aircraft.transform;
        Vector3 axle = (wheels[0].position + wheels[1].position) * .5f;
        // The game only folds a leg by a positive turn, which swings it aft. A basis facing backwards makes that forward.
        Transform basis = Pivot(art.name + "_Basis", host.transform, art.position, root.rotation * Quaternion.Euler(0f, forward ? 180f : 0f, 0f));
        // A wheel tears off when its hinge leans more than 10 degrees, and -0.01 reads as 359.99.
        Transform hinge = Pivot(art.name + "_Hinge", basis, art.position, basis.rotation);
        hinge.localRotation = Quaternion.identity;
        Transform level = Pivot(art.name + "_Level", hinge, art.position, root.rotation);
        art.SetParent(hinge, true);
        Transform moving = Pivot(art.name + "_Axle", level, axle, root.rotation);
        foreach (Transform wheel in wheels) wheel.SetParent(moving, true);
        if (slide != null) slide.SetParent(moving, true);

        foreach (Animator old in leg.GetComponentsInChildren<Animator>(true)) old.enabled = false;
        foreach (Collider old in leg.GetComponentsInChildren<Collider>(true)) old.enabled = false;
        leg.transform.SetParent(level, false);
        leg.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);

        BoxCollider wreck = moving.gameObject.AddComponent<BoxCollider>();
        wreck.size = new Vector3(width, 2f * spec.WheelRadius, 2f * spec.WheelRadius);
        wreck.enabled = false;
        leg.gearCollider = wreck;
        leg.attachedPart = host;
        leg.unsprung = moving.gameObject;
        leg.axle = moving;
        leg.strutRotationTransform = moving;
        leg.strutRotation = 0f;
        leg.wheels = wheels;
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
        leg.foldDegrees = Mathf.Abs(spec.FoldDegrees);
        leg.foldSpeed = leg.foldDegrees / GearSeconds;
    }

    // Two halves of a strut that look at each other as the leg folds. The game turns a GearPart's forward to its target.
    private static void FitStrut(LandingGear leg, Transform upper, Transform lower)
    {
        Transform a = Aim(upper, lower.position), b = Aim(lower, upper.position);
        leg.movingParts = new[] { new GearPart { transform = a, target = b }, new GearPart { transform = b, target = a } };
    }

    internal static Transform Aim(Transform art, Vector3 at)
    {
        Transform pivot = Fs76Template.Pivot(art.name + "_Aim", art.parent, art.position, Quaternion.LookRotation(at - art.position, art.up));
        art.SetParent(pivot, true);
        return pivot;
    }

    // A frame that holds the door's closed pose, so the game's turns start at zero.
    private static void Frame(Transform door) => door.SetParent(Pivot(door.name + "_Frame", door.parent, door.position, door.rotation), true);

    private static void AddDoor(LandingGear leg, Transform door, Vector3 open)
    {
        Frame(door);
        leg.gearDoors.Add(new LandingGear.GearDoor { transform = door, closedAngle = Vector3.zero, openAngle = open });
    }

    private static Vector3 Wrap(Vector3 euler) =>
        new Vector3(Mathf.DeltaAngle(0f, euler.x), Mathf.DeltaAngle(0f, euler.y), Mathf.DeltaAngle(0f, euler.z));

    private static Transform Pivot(string name, Transform parent, Vector3 at, Quaternion turn) => Fs76Template.Pivot(name, parent, at, turn);

    // ---- sensors and lamps ----

    private static void FitSensors(Encyclopedia encyclopedia, Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        Transform root = aircraft.transform;
        AeroPart body = parts["Fuselage_Mid"], nose = parts["Fuselage_Nose"];
        Transform At(string name, AeroPart part, Vector3 at, float pitch = 0f) =>
            Pivot(name, part.transform, root.TransformPoint(at), root.rotation * Quaternion.Euler(pitch, 0f, 0f));
        Transform eye = Pivot("CamForward", nose.transform, nodes["EOTS_Sensor"].position, root.rotation);
        Transform dome = Pivot("RadarScanner", body.transform, nodes["Radar_Dome"].position, root.rotation);

        Radar radar = Cb43Template.EnsureEquipment<Radar>(aircraft, encyclopedia, "VX77");
        LaserDesignator laser = Cb43Template.EnsureEquipment<LaserDesignator>(aircraft, encyclopedia, "VX77");
        foreach (TargetDetector detector in aircraft.GetComponentsInChildren<TargetDetector>(true))
        {
            detector.SetAttachedUnit(aircraft);
            detector.part = detector is Radar ? body : nose;
            detector.scanner = detector is Radar ? dome : eye;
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

        TargetCam camera = aircraft.GetComponentInChildren<TargetCam>(true);
        camera.attachedPart = nose;
        camera.currentMount = camera.camMountForward = eye;
        camera.camMountLanding = At("CamLanding", body, new Vector3(0f, -3f, -4f), 5f);
        camera.camMountRear = At("CamRear", body, new Vector3(0f, -.9f, -13.5f));

        Transform Flare(AeroPart part, Vector3 at, float side) => Pivot("Flare", part.transform, root.TransformPoint(at),
            Quaternion.LookRotation(root.TransformDirection(new Vector3(side * .45f, -.75f, -.5f)), root.up));
        foreach (Countermeasure counter in aircraft.GetComponentsInChildren<Countermeasure>(true))
        {
            counter.aircraft = aircraft;
            if (!(counter is FlareEjector flares)) continue;
            flares.flareDoors = Array.Empty<FlareEjector.FlareDoor>();
            var points = new List<FlareEjector.EjectionPoint>(4);
            foreach (float side in new[] { -1f, 1f })
            {
                points.Add(new FlareEjector.EjectionPoint { part = body, transform = Flare(body, new Vector3(side * 1.2f, -2.2f, -3f), side) });
                points.Add(new FlareEjector.EjectionPoint { part = body, transform = Flare(body, new Vector3(side * .8f, -1.2f, -10.5f), side) });
            }
            flares.ejectionPoints = points.ToArray();
        }

        foreach (GameObject prop in aircraft.groundEquipment)
            if (prop != null) prop.SetActive(false);
        aircraft.groundEquipment = Array.Empty<GameObject>();
    }

    // The donor's wingtip lamps and searchlight, on the pods and the nose leg.
    private static void FitLamps(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        NavLights lamps = aircraft.GetComponentInChildren<NavLights>(true);
        if (lamps == null) return;
        foreach (NavLights.NavLight lamp in lamps.navLights)
        {
            if (lamp.renderer == null) continue;
            if (lamp.renderer.name == "navlight_FL") lamp.renderer.name = "navlight_L";
            if (lamp.renderer.name == "navlight_FR") lamp.renderer.name = "navlight_R";
        }
        Transform root = aircraft.transform;
        AirframeLights.Refit(aircraft, nodes, root.InverseTransformPoint(nodes["NavLight_Port"].position),
            root.InverseTransformPoint(nodes["NavLight_Tail"].position), new Vector3(0f, -3f, 7f));
    }
}

internal static class Vx77Hangars
{
    internal static void Include(Hangar hangar)
    {
        AircraftDefinition aircraft = Vx77Template.Definition;
        AircraftDefinition[] available = hangar != null ? hangar.availableAircraft : null;
        if (aircraft == null || available == null) return;
        // Only hangar_large1, where the CargoJet1 waits, is high enough.
        bool allowed = MissionProfile.AllowsModule(Vx77Domain.Subsystem) &&
            Array.Exists(available, d => d != null && Vx77Domain.IsHangarHostKey(d.jsonKey));
        hangar.availableAircraft = AirframeAvailability.SetListed(available, aircraft, allowed);
    }
}
