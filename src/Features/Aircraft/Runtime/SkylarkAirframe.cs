using System.Collections.Generic;
using System;
using UnityEngine.Rendering;
using UnityEngine;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

internal static class SkylarkTemplate
{
    internal const string Key = "BS_Skylark";
    internal const int PrefabHash = 0x42534B31;
    private const string ArtRoot = "assets/blueprinter/mods/boscalisummer/skylark/";
    internal const float EmptyMass = 3100f, FuelCapacity = 1000f, MaxThrust = 62000f;
    // Ducted fans pull hardest standing still: T/W about 2 in the hover (hovers near half power), fading to MaxThrust by 90 m/s.
    internal const float StaticGain = 1.35f;

    private const float ReferenceArm = 5.7611f;

    internal static float Scale { get; private set; } = 1f;
    internal static AircraftDefinition Definition { get; private set; }
    internal static string LastError { get; private set; }
    private static GameObject holder;
    private static bool building, failed;

    internal static string ArtBundle => ContentPack.Bundle != null ? ContentPack.Bundle.name : null;
    internal static Texture2D LoadTexture(string filename) => ContentPack.Load<Texture2D>(ArtRoot + "textures/" + filename);

    internal static Transform Node(Transform root, string name)
    {
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == name) return t;
        return null;
    }

    private static readonly string[] Optional =
    {
        "GunTurret_Yaw", "GunTurret_Pitch", "GunBarrel", "GunMuzzle", "GunGlow", "GunBayDoor_R", "GunBayDoor_L",
        "GunCoil0", "GunCoil1", "GunCoil2", "GunCoil3", "GunCoil4", "GunCoil5", "Hardpoint_L3", "Hardpoint_R3", "Hardpoint_C", "Intake_Door_L", "Intake_Door_R",
        "Exhaust_Shutter_L", "Exhaust_Shutter_R", "C2_Mast", "Strobe_Top", "Strobe_Bottom"
    };

    internal static void Register(Encyclopedia encyclopedia)
    {
        if (building || failed || encyclopedia == null || Encyclopedia.Lookup == null || encyclopedia.IndexLookup == null) return;
        if (Encyclopedia.Lookup.ContainsKey(Key)) return;
        building = true;
        try
        {
            if (Definition == null) Definition = Build(encyclopedia);
            if (!encyclopedia.aircraft.Contains(Definition)) encyclopedia.aircraft.Add(Definition);
            ((INetworkDefinition)Definition).LookupIndex = encyclopedia.IndexLookup.Count;
            encyclopedia.IndexLookup.Add(Definition);
            Encyclopedia.Lookup.Add(Key, Definition);
            encyclopedia.aircraftAndVehiclesCache = null;
            WeaponMount turret = SkylarkWeapons.TurretMount;
            if (!encyclopedia.weaponMounts.Contains(turret)) encyclopedia.weaponMounts.Add(turret);
            ((INetworkDefinition)turret).LookupIndex = encyclopedia.IndexLookup.Count;
            encyclopedia.IndexLookup.Add(turret);
            Encyclopedia.WeaponLookup.Add(SkylarkWeapons.TurretKey, turret);
            float totalMass = 0f;
            foreach (UnitPart part in Definition.unitPrefab.GetComponentsInChildren<UnitPart>(true)) totalMass += part.mass;
            Definition.mass = totalMass;

            var manager = GameAccess.NetworkManagerOrNull;
            if (manager != null && manager.ClientObjectManager != null)
                manager.ClientObjectManager.RegisterPrefab(Definition.unitPrefab.GetComponent<NetworkIdentity>());
            Debug.Log("[Skylark] Registered " + Key + " native four-fan VTOL, empty mass " + Definition.mass + " kg, art scale " + Scale.ToString("0.000") + ", ground offset " + Definition.spawnOffset.y.ToString("0.000") + " m, " + Definition.unitPrefab.GetComponent<Aircraft>().weaponManager.hardpointSets.Length + " stations");
        }
        catch (Exception e)
        {
            failed = true;
            LastError = e.ToString();
            Debug.LogError("[Skylark] Registration failed: " + e);
        }
        finally { building = false; }
    }

    private static AircraftDefinition Build(Encyclopedia encyclopedia)
    {
        AircraftDefinition donor = null;
        for (int i = 0; i < encyclopedia.aircraft.Count; i++)
            if (encyclopedia.aircraft[i].jsonKey == "VTOLTrainer1") { donor = encyclopedia.aircraft[i]; break; }
        if (donor == null) throw new InvalidOperationException("VTOLTrainer1 donor aircraft not found.");
        GameObject art = ContentPack.Load<GameObject>(ArtRoot + "bs_skylark.prefab");
        if (art == null) throw new InvalidOperationException("The Boscali Summer content pack has no usable BS_Skylark prefab.");
        holder = new GameObject("SkylarkTemplates");
        holder.SetActive(false);
        Object.DontDestroyOnLoad(holder);
        GameObject go = Object.Instantiate(donor.unitPrefab, holder.transform);
        go.name = Key;
        go.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        go.transform.localScale = Vector3.one;
        go.GetComponent<NetworkIdentity>().PrefabHash = PrefabHash;
        Aircraft aircraft = go.GetComponent<Aircraft>();
        AircraftDefinition definition = Object.Instantiate(donor);
        definition.name = Key;
        definition.jsonKey = Key;
        definition.code = "VS-4";
        definition.unitName = "VS-4 Skylark";
        definition.description = "A low-observable single-seat quad-fan VTOL scout and precision attacker. Four vectoring fans give it the tightest turn and quickest hover of any VTOL, and its faceted airframe is hard to see on radar. It trades payload, endurance and top speed for surprise and access to small landing sites.";
        definition.value = 26f;
        definition.radarSize = 0.03f;
        definition.manpower = 1;
        definition.spawnOffset = new Vector3(0, 1.03f, 0);
        definition.restRotation = Vector3.zero;
        definition.unitPrefab = go;

        definition.aircraftInfo = new AircraftInfo { emptyWeight = EmptyMass, maxWeight = 6300f, maxSpeed = 753f, stallSpeed = 150f, maneuverability = 7.5f };
        definition.aircraftParameters = Object.Instantiate(donor.aircraftParameters);
        AircraftParameters p = definition.aircraftParameters;

        p.airfoils = donor.aircraftParameters.airfoils;

        p.liveries = new List<AircraftParameters.Livery> { new AircraftParameters.Livery
        {
            name = "Skylark tactical grey", faction = null,
            assetReference = donor.aircraftParameters.liveries[0].assetReference
        } };
        p.name = Key + "_Parameters";
        p.aircraftName = definition.unitName;
        p.rankRequired = 2;
        p.aircraftGLimit = 8f;
        p.maxSpeed = 205f;
        p.PIDReferenceAirspeed = 100f;
        p.takeoffSpeed = 30f;
        p.takeoffDistance = 35f;
        p.cornerSpeed = 95f;
        p.turningRadius = 350f;
        p.minimumRadarAlt = 35f;
        p.approachSpeed = 40f;
        p.landingSpeed = 45f;
        p.shortLandingSpeed = 20f;
        p.cruiseThrottle = 0.75f;
        p.DefaultFuelLevel = 0.7f;
        p.verticalLanding = true;
        ((Unit)aircraft).definition = definition;
        Transform model = Object.Instantiate(art, go.transform).transform;
        model.name = "SkylarkVisuals";
        model.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        model.localScale = Vector3.one;
        var nodes = new Dictionary<string, Transform>();
        foreach (Transform t in model.GetComponentsInChildren<Transform>(true))
            if (!nodes.ContainsKey(t.name)) nodes.Add(t.name, t);
        Scale = (Vector3.Distance(nodes["Duct_FL"].position, nodes["Duct_RL"].position) + Vector3.Distance(nodes["Duct_FR"].position, nodes["Duct_RR"].position)) * .5f / ReferenceArm;
        definition.width = 7.3f * Scale;
        definition.height = 2.55f * Scale;
        definition.length = 10.116f * Scale;
        SkylarkWreckArt.Result wreck = RefitAirframe(aircraft, model, nodes);
        SkylarkStatusDisplay.Refit(aircraft, p, nodes);
        SkylarkMaterials.Refit(aircraft, nodes);
        RefitControls(aircraft, nodes);
        SkylarkAerodynamics.Configure(aircraft, nodes);
        RefitPropulsion(aircraft, nodes);
        definition.spawnOffset = new Vector3(0, RefitGear(aircraft, nodes) + .03f, 0);
        SkylarkLights.Refit(aircraft, nodes);
        RefitSensors(aircraft, nodes);
        SkylarkWeapons.Refit(aircraft, p, nodes, holder.transform, encyclopedia.weaponMounts);
        SkylarkCockpit.Refit(aircraft, nodes);
        go.AddComponent<SkylarkAnimation>().Configure(nodes);
        go.AddComponent<SkylarkDrive>().Configure(nodes);
        go.AddComponent<SkylarkFlightMode>();
        go.AddComponent<SkylarkMast>().Configure(nodes);
        if (nodes.ContainsKey("GunTurret_Yaw") && nodes.ContainsKey("GunTurret_Pitch")) go.AddComponent<SkylarkTurret>().Configure(nodes);
        SkylarkGeometry.WireDisintegration(aircraft);
        go.AddComponent<SkylarkDamage>().Configure(aircraft, nodes, wreck);
        go.AddComponent<SkylarkCollisionFilter>().Configure(aircraft);
        var absentList = new List<string>();
        for (int i = 0; i < Optional.Length; i++)
            if (!nodes.ContainsKey(Optional[i])) absentList.Add(Optional[i]);
        if (absentList.Count > 0) Debug.Log("[Skylark] art without optional nodes (those features stay off): " + string.Join(", ", absentList));
        return definition;
    }

    private static SkylarkWreckArt.Result RefitAirframe(Aircraft aircraft, Transform model, Dictionary<string, Transform> nodes)
    {
        Transform root = aircraft.transform;
        AeroPart[] parts = root.GetComponentsInChildren<AeroPart>(true);
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            if (!r.transform.IsChildOf(model)) r.enabled = false;
        foreach (LODGroup lod in root.GetComponentsInChildren<LODGroup>(true)) Object.DestroyImmediate(lod);
        foreach (Collider c in root.GetComponentsInChildren<Collider>(true)) c.enabled = false;

        var mapping = new Dictionary<string, string>
        {
            { "fuselage_R", "Fuselage_Engine" }, { "cockpit_R", "Intake_L" }, { "elevator_R", "Intake_R" },
            { "cockpit_F", "Fuselage_Cockpit" }, { "nose", "Fuselage_Nose" }, { "nozzle_main", "Fuselage_Radome" },
            { "intake_L", "Canard_L" }, { "intake_R", "Canard_R" },
            { "tail", "Fuselage_Tail" }, { "vstab1", "Fin_L" }, { "vstab2", "Fin_R" },
            { "rudder", "Ruddervator_L" }, { "elevator_L", "Ruddervator_R" },
            { "wingroot_FL", "LERX_L" }, { "wingroot_FR", "LERX_R" },
            { "wingroot_RL", "Sidepod_L" }, { "wingroot_RR", "Sidepod_R" },
            { "wing1_L", "Wing_L" }, { "wing1_R", "Wing_R" }, { "flap_L", "Flap_L" }, { "flap_R", "Flap_R" },
            { "wing2_L", "Arm_RL" }, { "wing2_R", "Arm_RR" }, { "aileron_L", "Elevon_L" }, { "aileron_R", "Elevon_R" },
            { "wingtip_L", "Endplate_L" }, { "wingtip_R", "Endplate_R" }
        };
        var partParents = new Dictionary<string, string>
        {
            { "cockpit_F", Key }, { "wingroot_FL", "cockpit_F" }, { "wingroot_FR", "cockpit_F" },
            { "nose", "cockpit_F" }, { "nozzle_main", "nose" }, { "intake_L", "nose" }, { "intake_R", "nose" },
            { "fuselage_R", Key }, { "wing2_L", "fuselage_R" }, { "wing2_R", "fuselage_R" },
            { "tail", "fuselage_R" }, { "vstab1", "tail" }, { "rudder", "vstab1" }, { "vstab2", "tail" }, { "elevator_L", "vstab2" },
            { "cockpit_R", Key }, { "elevator_R", Key },
            { "wingroot_RL", Key }, { "wingroot_RR", Key },
            { "wing1_L", Key }, { "flap_L", "wing1_L" }, { "aileron_L", "wing1_L" }, { "wingtip_L", "wing1_L" },
            { "wing1_R", Key }, { "flap_R", "wing1_R" }, { "aileron_R", "wing1_R" }, { "wingtip_R", "wing1_R" }
        };

        // Keep Internal_Radar bolted to Fuselage_Nose so blowing off Fuselage_Radome reveals the AESA dish.
        if (nodes.TryGetValue("Internal_Radar", out Transform radarNode) && nodes.TryGetValue("Fuselage_Nose", out Transform noseNode))
            radarNode.SetParent(noseNode, true);

        var byName = new Dictionary<string, AeroPart>(parts.Length);
        var originalPositions = new Dictionary<AeroPart, Vector3>(parts.Length);
        for (int i = 0; i < parts.Length; i++)
        {
            AeroPart part = parts[i];
            if (!byName.ContainsKey(part.name)) byName.Add(part.name, part);
            originalPositions[part] = part.transform.position;
        }
        AeroPart rootPart = aircraft.GetComponent<AeroPart>();
        foreach (AeroPart part in parts)
        {
            if (part == rootPart) continue;
            AeroPart parentPart = partParents.TryGetValue(part.name, out string pName) && byName.TryGetValue(pName, out AeroPart found) ? found : rootPart;
            part.transform.SetParent(parentPart.transform, true);
        }

        // Place parents before children so world art positions stay exact across the rewired tree.
        var ordered = new List<AeroPart>(parts.Length);
        var queue = new Queue<AeroPart>();
        queue.Enqueue(rootPart);
        while (queue.Count > 0)
        {
            AeroPart current = queue.Dequeue();
            ordered.Add(current);
            foreach (AeroPart child in parts)
                if (child != current && child.transform.parent == current.transform) queue.Enqueue(child);
        }
        foreach (AeroPart part in parts)
            if (!ordered.Contains(part)) ordered.Add(part);

        foreach (AeroPart part in ordered)
        {
            if (part == rootPart) continue;
            part.transform.SetPositionAndRotation(mapping.TryGetValue(part.name, out string name) ? nodes[name].position : originalPositions[part] * 0.65f, root.rotation);
        }

        AudioClip fallbackBreakSound = null;
        for (int i = 0; i < parts.Length && fallbackBreakSound == null; i++)
        {
            PartJoint[] joints = parts[i].Joints;
            if (joints == null) continue;
            for (int j = 0; j < joints.Length; j++)
                if (joints[j] != null && joints[j].breakSound != null) { fallbackBreakSound = joints[j].breakSound; break; }
        }
        GameObject[] fallbackDisFx = byName.TryGetValue("nose", out AeroPart donorNose) ? donorNose.disintegrationEffects : Array.Empty<GameObject>();
        if (byName.TryGetValue("nozzle_main", out AeroPart radomePart) && donorNose != null)
            radomePart.armorProperties = donorNose.armorProperties;
        if (byName.TryGetValue("elevator_R", out AeroPart rightIntake) && byName.TryGetValue("cockpit_R", out AeroPart leftIntake))
            rightIntake.armorProperties = leftIntake.armorProperties;

        float rawPartMass = 0f;
        foreach (AeroPart part in parts)
        {
            if (mapping.TryGetValue(part.name, out string name)) nodes[name].SetParent(part.transform, true);
            part.SetWingArea(part.WingArea * 0.32f * Scale * Scale);
            part.dragArea *= 0.55f * Scale * Scale;

            part.centerOfLift = Vector3.zero;
            part.centerOfMass = null;
            if (part.name == "elevator_R" || part.name == "nozzle_main") part.SetWingArea(0);
            rawPartMass += part.mass;

            if (part == rootPart)
            {
                part.criticalPart = true;
                continue;
            }
            part.criticalPart = part.name == "cockpit_F";
            ConfigurePartDamage(part, fallbackDisFx);
            AeroPart parentPart = partParents.TryGetValue(part.name, out string pName) && byName.TryGetValue(pName, out AeroPart found) ? found : rootPart;
            RewireJoint(part, parentPart, fallbackBreakSound);
        }
        float scale = EmptyMass / rawPartMass;
        foreach (AeroPart part in parts) part.mass *= scale;

        void Reassign(string name, float mass, string recipient = Key)
        {
            AeroPart source = byName[name], target = byName[recipient];
            target.mass += source.mass - mass;
            source.mass = mass;
        }
        Reassign("cockpit_R", 50f); Reassign("elevator_R", 50f);
        Reassign("nozzle_main", 25f);
        Reassign("tail", 90f); Reassign("vstab1", 30f); Reassign("vstab2", 30f);
        Reassign("rudder", 25f); Reassign("elevator_L", 25f);
        Reassign("intake_L", 90f); Reassign("intake_R", 90f);
        Reassign("wing2_L", 90f); Reassign("wing2_R", 90f);
        foreach (FuelTank tank in root.GetComponentsInChildren<FuelTank>(true))
            if (tank.part != null && (tank.part.name == "nozzle_main" || tank.part.name == "cockpit_R" || tank.part.name == "elevator_R"))
                Object.DestroyImmediate(tank);
        FuelTank[] tanks = root.GetComponentsInChildren<FuelTank>(true);
        float capacity = 0f;
        for (int i = 0; i < tanks.Length; i++) capacity += tanks[i].FuelCapacity;
        foreach (FuelTank tank in tanks) tank.fuelCapacity = tank.FuelCapacity * FuelCapacity / capacity;
        foreach (Transform node in nodes.Values)
            if (node.name.EndsWith("_LOD") || node.name.EndsWith("_Blur"))
            {
                if (node.TryGetComponent<Renderer>(out var renderer)) renderer.enabled = false;
            }

        SkylarkAirframeMeshes.Apply(model, nodes);
        rootPart.centerOfMass = nodes["CenterOfMass"];
        SkylarkExterior.Refit(root, nodes);
        SkylarkDucts.Build(aircraft, nodes);
        SkylarkWreckArt.Result wreck = SkylarkWreckArt.Build(aircraft, nodes);
        SkylarkGeometry.Refit(aircraft, nodes);
        return wreck;
    }

    private static void ConfigurePartDamage(AeroPart part, GameObject[] fallbackDisFx)
    {
        if (part.disintegrationEffects == null || part.disintegrationEffects.Length == 0)
            part.disintegrationEffects = fallbackDisFx;
        if (part.name == "cockpit_F")
        {
            part.structuralThreshold = 0f;
            part.integrityThreshold = -40f;
            return;
        }
        bool primary = part.name == "fuselage_R" || part.name == "nose" || part.name == "tail"
            || part.name == "wing1_L" || part.name == "wing1_R"
            || part.name == "wingroot_RL" || part.name == "wingroot_RR"
            || part.name == "intake_L" || part.name == "intake_R"
            || part.name == "wing2_L" || part.name == "wing2_R";
        part.structuralThreshold = primary ? Mathf.Clamp(part.structuralThreshold, 15f, 25f) : Mathf.Clamp(part.structuralThreshold, 10f, 20f);
        if (part.integrityThreshold > -5f || part.integrityThreshold < -80f)
            part.integrityThreshold = primary ? -30f : -25f;
    }

    private static void RewireJoint(AeroPart part, AeroPart parentPart, AudioClip fallbackBreakSound)
    {
        PartJoint existing = part.Joints != null && part.Joints.Length > 0 ? part.Joints[0] : null;
        Transform anchor = existing != null && existing.anchor != null ? existing.anchor : Empty(part.name + "_JointAnchor", part.transform, part.transform.position);
        anchor.position = part.transform.position;

        float minStrength = part.name == "cockpit_F" || part.name == "fuselage_R" || part.name == "nose" || part.name == "tail" ? 18000f
            : part.name == "wing1_L" || part.name == "wing1_R" || part.name == "wingroot_RL" || part.name == "wingroot_RR"
            || part.name == "intake_L" || part.name == "intake_R" || part.name == "wing2_L" || part.name == "wing2_R" ? 10000f
            : 5000f;
        float FiniteOr(float value, float floor) => float.IsNaN(value) || float.IsInfinity(value) || value <= 0f ? floor : Mathf.Max(floor, value);

        part.Joints = new[]
        {
            new PartJoint
            {
                connectedPart = parentPart,
                tensor = null,
                solverIterations = 6,
                breakForce = FiniteOr(existing != null ? existing.breakForce : 0f, minStrength),
                breakTorque = FiniteOr(existing != null ? existing.breakTorque : 0f, minStrength),
                anchor = anchor,
                breakSound = existing != null && existing.breakSound != null ? existing.breakSound : fallbackBreakSound
            }
        };
    }

    internal static Bounds LocalBounds(Transform parent, IEnumerable<Renderer> renderers)
    {
        Bounds bounds = default;
        bool first = true;
        foreach (Renderer r in renderers)
        {
            Bounds b = r.localBounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 v = parent.InverseTransformPoint(r.transform.TransformPoint(b.center + Vector3.Scale(b.extents,
                    new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1))));
                if (first) { bounds = new Bounds(v, Vector3.zero); first = false; } else bounds.Encapsulate(v);
            }
        }
        return bounds;
    }

    private static void RefitControls(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        foreach (ControlSurface surface in aircraft.GetComponentsInChildren<ControlSurface>(true))
        {
            string mesh = surface.name == "rudder" ? "Ruddervator_L" : surface.name == "elevator_L" ? "Ruddervator_R"
                : surface.name == "aileron_L" ? "Elevon_L" : surface.name == "aileron_R" ? "Elevon_R" : null;
            if (mesh == null) { Object.DestroyImmediate(surface); continue; }
            Transform visual = nodes[mesh];
            AeroPart part = surface.attachedSurface as AeroPart;
            bool tail = mesh.StartsWith("Ruddervator");
            Transform motion;
            if (tail)
            {
                motion = Empty(mesh + "_NativeHinge", part.transform, visual.position);
                Vector3 axis = visual.TransformDirection(Vector3.forward);
                Vector3 forward = Vector3.ProjectOnPlane(aircraft.transform.forward, axis).normalized;
                if (Vector3.Cross(forward, axis).y < 0f) axis = -axis;
                motion.rotation = Quaternion.LookRotation(forward, Vector3.Cross(forward, axis));
                visual.SetParent(motion, true);
                surface.pitchRange = -29f;
                surface.yawRange = mesh.EndsWith("L") ? 26f : -26f;
                surface.rollRange = 0f;
                part.SetWingArea(.35f * Scale * Scale);
            }
            else
            {
                motion = visual;

                surface.rollRange = mesh.EndsWith("L") ? 26f : -26f;
                surface.pitchRange = 14.5f;
            }
            Transform lift = Empty(mesh + "_Lift", motion, visual.position);
            lift.rotation = tail ? motion.rotation : Quaternion.identity;
            part.liftNormal = lift;
            surface.visibleMesh = motion.gameObject;
            surface.servoSpeed = 120f;
        }
        foreach (string side in new[] { "L", "R" })
        {
            AeroPart fin = nodes["Fin_" + side].GetComponentInParent<AeroPart>(true);
            Vector3 normal = nodes["Ruddervator_" + side].TransformDirection(Vector3.right);
            if (normal.y < 0f) normal = -normal;
            Transform lift = Empty("Fin_" + side + "_Lift", fin.transform, nodes["Fin_" + side].position);
            lift.rotation = Quaternion.LookRotation(aircraft.transform.forward, normal);
            fin.liftNormal = lift;
            fin.SetWingArea(.8f * Scale * Scale);
        }
        ControlsFilter filter = aircraft.GetComponentInChildren<ControlsFilter>(true);
        ControlsFilter.FlyByWire fbw = filter.flyByWire;
        fbw.gLimitPositive = 7.5f;
        fbw.cornerSpeed = 95f;
        fbw.maxRollSpeed = 210f;
        fbw.maxRollAngularVel = 7f;
        fbw.maxPitchAngularVel = 2.1f;
        fbw.yawTightness = 1.8f;
        ControlsFilter.AutoHover hover = filter.autoHover;
        hover.hoverBaseThrottle = .5f;
        hover.customAxis1Position = 0f;
        hover.customAxisSlowDown = 0f;

        aircraft.GetComponentInChildren<global::Autopilot>(true).hoverController.hoverThrottle = .76f;
    }

    private static void RefitPropulsion(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        foreach (ReactionControlSystem rcs in aircraft.GetComponentsInChildren<ReactionControlSystem>(true)) Object.DestroyImmediate(rcs);
        DuctedThrustSystem system = aircraft.GetComponent<DuctedThrustSystem>();
        JetNozzle donor = system.nozzles[0];
        JetNozzle[] oldNozzles = system.nozzles;
        foreach (JetNozzle old in oldNozzles) old.enabled = false;
        JetNozzle[] nozzles = new JetNozzle[4];
        var swivels = new DuctedThrustSystem.SwivelTransform[4];
        string[] suffixes = { "FL", "FR", "RL", "RR" };
        string[] owners = { "intake_L", "intake_R", "wing2_L", "wing2_R" };
        for (int i = 0; i < 4; i++)
        {
            AeroPart part = Node(aircraft.transform, owners[i]).GetComponent<AeroPart>();
            JetNozzle nozzle = Object.Instantiate(donor, part.transform);
            nozzle.name = "SkylarkNozzle_" + suffixes[i];
            nozzle.enabled = true;
            nozzle.transform.SetPositionAndRotation(nodes["Duct_" + suffixes[i]].position, Quaternion.identity);
            Transform thrust = new GameObject("SkylarkThrust_" + suffixes[i]).transform;
            thrust.SetParent(nozzle.transform, false);
            nozzle.part = part;
            nozzle.thrustTransform = thrust;
            nozzle.thrustProportion = i < 2 ? .2403f : .2597f;
            nozzle.pitchThrust = i < 2 ? -.16f : .16f;
            nozzle.rollThrust = i % 2 == 0 ? .16f : -.16f;
            nozzle.thrustMaxVolume = .42f;
            nozzle.vectorTransforms = Array.Empty<Transform>();
            nozzle.afterburners = Array.Empty<JetNozzle.Afterburner>();
            nozzles[i] = nozzle;
            swivels[i] = new DuctedThrustSystem.SwivelTransform
            {
                transform = thrust,
                part = part,
                // The game clamps the thrust swivel to [0, swivelDegrees]: 180 lets SkylarkFlightMode's fan brake point it past
                // vertical toward reverse; the rate is a fraction of that span per second (270 deg/s as before).
                swivelRate = 1.5f,
                swivelDegrees = -180f,
                swivelGain = 1f,
                yawSwivel = i % 2 == 0 ? .22f : -.22f,
            };
        }
        system.nozzles = nozzles;
        foreach (JetNozzle old in oldNozzles) Object.DestroyImmediate(old);
        system.swivelTransforms = swivels;
        system.swivelLimit = 90f;
        system.minSpeedForForward = 45f;
        system.thrustAtAirspeed = new AnimationCurve(new Keyframe(0, StaticGain * MaxThrust), new Keyframe(90, MaxThrust), new Keyframe(180, .63f * MaxThrust), new Keyframe(230, .26f * MaxThrust));
        system.intakeDoors = Array.Empty<DuctedThrustSystem.IntakeDoor>();
        AeroPart engineBody = null, intakeL = null, intakeR = null;
        foreach (AeroPart part in aircraft.GetComponentsInChildren<AeroPart>(true))
        {
            if (part.name == "fuselage_R") engineBody = part;
            else if (part.name == "cockpit_R") intakeL = part;
            else if (part.name == "elevator_R") intakeR = part;
        }
        var crit = new List<Turbofan.CriticalPart>();
        if (engineBody != null) crit.Add(new Turbofan.CriticalPart { part = engineBody, threshold = 80f, weight = 1f });
        if (intakeL != null) crit.Add(new Turbofan.CriticalPart { part = intakeL, threshold = 50f, weight = .25f });
        if (intakeR != null) crit.Add(new Turbofan.CriticalPart { part = intakeR, threshold = 50f, weight = .25f });
        foreach (Turbofan engine in aircraft.GetComponentsInChildren<Turbofan>(true))
        {
            engine.nozzles = Array.Empty<JetNozzle>();
            engine.criticalParts = crit.ToArray();
            engine.staticThrust = MaxThrust;
            engine.fuelConsumptionMin = .10f;
            engine.fuelConsumptionMax = .65f;
            // Light to idle in ~1 s and idle to full in ~0.4 s (electric-assisted fans) instead of the donor jet's slow start and spool.
            engine.startupRate = Mathf.Max(engine.startupRate, engine.minRPM);
            engine.spoolRate = 2.5f * Mathf.Max(1100f, engine.maxRPM - engine.minRPM);
        }
    }

    internal static Transform Empty(string name, Transform parent, Vector3 position)
    {
        Transform t = new GameObject(name).transform;
        t.SetParent(parent, false);
        t.SetPositionAndRotation(position, Quaternion.identity);
        return t;
    }

    private static float RefitGear(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        float lowest = 0f;
        float size = Scale / 1.15f;
        SkylarkGear.BuildWheelWells(aircraft, nodes, size);
        var built = new List<(LandingGear Gear, string Side, Transform Hinge, Transform Unsprung, Transform Axle, Transform Spin, Transform Mount, string[] DoorNames)>();
        LandingGear[] gears = aircraft.GetComponentsInChildren<LandingGear>(true);
        foreach (LandingGear gear in gears)
        {
            bool front = gear.steering;
            string side = front ? "F" : gear.name.Contains("_L_") || gear.name.Contains("_L") ? "L" : "R";
            Transform visual = nodes["Gear_" + side];
            Transform wheel = nodes["Wheel_" + side];
            Transform mount = nodes.TryGetValue(front ? "LG_Front_Mount" : "LG_Main_Mount_" + side, out Transform m) ? m : null;
            AeroPart part = visual.GetComponentInParent<AeroPart>(true);
            Transform hinge = Empty("SkylarkGearHinge_" + side, part.transform, visual.position);
            visual.SetParent(hinge, true);
            gear.transform.SetParent(hinge, true);
            gear.transform.localRotation = Quaternion.identity;
            float radius = WheelRadius(aircraft.transform, wheel, (front ? .18f : .23f) * Scale), travel = .5f;
            lowest = Mathf.Min(lowest, aircraft.transform.InverseTransformPoint(wheel.position).y - radius);
            Transform stop = Empty("SkylarkBumpStop_" + side, hinge, wheel.position + Vector3.up * (travel - radius));
            Transform unsprung = Empty("SkylarkUnsprung_" + side, hinge, wheel.position);
            Transform axle = Empty("SkylarkAxle_" + side, unsprung, wheel.position);

            Transform spin = Empty("SkylarkWheelSpin_" + side, axle, wheel.position);
            wheel.SetParent(spin, true);
            BoxCollider collision = unsprung.gameObject.AddComponent<BoxCollider>();
            collision.size = new Vector3(.15f, radius * 2, radius * 2);
            collision.enabled = false;
            gear.attachedPart = part;
            gear.gearHinge = hinge;
            gear.bumpStop = stop.gameObject;
            gear.castPoint = stop;
            gear.unsprung = unsprung.gameObject;
            gear.axle = axle;
            gear.wheels = new[] { spin };
            gear.wheelRadius = radius;
            gear.suspensionTravel = travel;
            gear.springRate = front ? 150000f : 270000f;
            gear.dampingRate = front ? 14000f : 26000f;
            gear.maxCompression = travel * .78f;
            gear.gearCollider = collision;
            gear.foldDegrees = -90f;
            gear.foldSpeed = 45f;
            gear.hingeFoldMotion = Vector3.zero;
            gear.strutRotationTransform = axle;
            gear.strutRotation = 0f;
            gear.extendedDrag = .12f;
            gear.joints = Array.Empty<LandingGear.IKJoint>();
            gear.movingParts = Array.Empty<GearPart>();
            string[] doorNames = front ? new[] { "GearDoor_F_L", "GearDoor_F_R" }
                : new[] { "GearDoor_" + side, "GearDoor_Inboard_" + side };
            var doors = new List<LandingGear.GearDoor>();
            for (int i = 0; i < doorNames.Length; i++)
            {
                float open = (side == "R" || front && i == 1 ? 1f : -1f) * (front ? 75f : 80f);
                if (!front && i == 1) open = -open;
                doors.Add(new LandingGear.GearDoor { transform = nodes[doorNames[i]], closedAngle = Vector3.zero, openAngle = new Vector3(0, open, 0) });
            }
            gear.gearDoors = doors;
            gear.dust.transform.position = wheel.position;
            built.Add((gear, side, hinge, unsprung, axle, spin, mount, doorNames));
        }
        SkylarkGear.Install(aircraft, nodes).ConfigureLegs(aircraft, nodes, built, size);
        return -lowest;
    }

    private static float WheelRadius(Transform root, Transform wheel, float fallback)
    {
        Renderer[] tyres = wheel.GetComponentsInChildren<Renderer>(true);
        if (tyres.Length == 0) return fallback;
        Vector3 extents = LocalBounds(root, tyres).extents;
        float radius = (extents.y + extents.z) * .5f;
        return radius > .1f && radius < .6f ? radius : fallback;
    }

    private static void RefitSensors(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        UnitPart nose = nodes["Fuselage_Nose"].GetComponentInParent<UnitPart>(true);
        foreach (TargetDetector detector in aircraft.GetComponentsInChildren<TargetDetector>(true))
        {
            UnitPart owner = detector is Radar ? nose : nodes["Fuselage_Cockpit"].GetComponentInParent<UnitPart>(true);
            Transform mount = Empty(detector is Radar ? "SkylarkRadar" : "SkylarkPilotVision", owner.transform,
                detector is Radar ? nodes["Fuselage_Radome"].position : nodes["CamPoint"].position);
            detector.scanner = mount;
            detector.part = owner;

            detector.rotators = Array.Empty<TargetDetector.Rotator>();
        }
        TargetCam camera = aircraft.targetCam;
        camera.attachedPart = nose;
        camera.camMountForward = Empty("SkylarkCameraForward", nose.transform, nodes["Scanner"].position);
        Transform rear = Empty("SkylarkCameraRear", nodes["RearCam"].GetComponentInParent<UnitPart>(true).transform, nodes["RearCam"].position);
        rear.localRotation = Quaternion.Euler(0, 180f, 0);
        camera.camMountRear = rear;
        Transform landing = Empty("SkylarkCameraLanding", aircraft.transform, nodes["LandingCam"].position);
        landing.localRotation = Quaternion.Euler(90f, 0, 0);
        camera.camMountLanding = landing;
        camera.targetScreenRenderer = nodes["Tacscreen"].GetComponent<Renderer>();
        camera.vtolLandingCam = true;
        Transform ejectorL = nodes["FlareEjector_L"], ejectorR = nodes["FlareEjector_R"];
        UnitPart partL = ejectorL.GetComponentInParent<UnitPart>(true), partR = ejectorR.GetComponentInParent<UnitPart>(true);
        foreach (FlareEjector flare in aircraft.GetComponentsInChildren<FlareEjector>(true))
        {
            flare.ejectionPoints = new[]
            {
                new FlareEjector.EjectionPoint { part = partL, transform = ejectorL },
                new FlareEjector.EjectionPoint { part = partR, transform = ejectorR }
            };
            flare.flareDoors = Array.Empty<FlareEjector.FlareDoor>();
        }
        foreach (ChaffEjector chaff in aircraft.GetComponentsInChildren<ChaffEjector>(true))
        {
            chaff.ejectionPoints = new[]
            {
                new ChaffEjector.EjectionPoint { part = partL, transform = ejectorL },
                new ChaffEjector.EjectionPoint { part = partR, transform = ejectorR }
            };
            chaff.flareDoors = Array.Empty<ChaffEjector.ChaffDoor>();
        }
    }
}

internal static class SkylarkGeometry
{
    internal static void Refit(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        string[] solidPrefixes = { "Fuselage_", "Wing_", "LERX_", "Sidepod_", "Intake_", "Canard_", "Arm_", "Fin_", "Ruddervator_", "Elevon_", "Flap_", "Endplate_" };
        foreach (Transform t in nodes.Values)
        {
            if (t.name.EndsWith("_LOD") || t.name.StartsWith("LodMid_")) continue;
            if (t.name != "SkylarkVisuals")
            {
                bool matched = false;
                for (int p = 0; p < solidPrefixes.Length; p++)
                    if (t.name.StartsWith(solidPrefixes[p])) { matched = true; break; }
                if (!matched) continue;
            }
            MeshFilter mesh = t.GetComponent<MeshFilter>();
            AeroPart owner = t.GetComponentInParent<AeroPart>(true);
            if (mesh == null || owner == null) continue;
            MeshCollider collider = t.gameObject.AddComponent<MeshCollider>();

            Mesh originalMesh = SkylarkAirframeMeshes.OriginalMeshes.TryGetValue(t, out Mesh saved) ? saved : mesh.sharedMesh;
            collider.sharedMesh = t.name == "Fuselage_Cockpit" ? nodes["Fuselage_Cockpit_LOD"].GetComponent<MeshFilter>().sharedMesh : originalMesh;
            collider.convex = true;
            t.gameObject.layer = owner.gameObject.layer;
            t.gameObject.AddComponent<SkylarkHitbox>().Owner = owner;
        }
        SkylarkAirframeMeshes.ClearOriginalMeshes();
        foreach (string suffix in new[] { "FL", "FR", "RL", "RR" })
        {
            Transform duct = nodes["Duct_" + suffix];
            AeroPart owner = duct.GetComponentInParent<AeroPart>(true);
            for (int i = 0; i < 16; i++)
            {
                float angle = i * Mathf.PI / 8f;
                float sector = Mathf.Repeat(angle + Mathf.PI / 8f, Mathf.PI / 4f) - Mathf.PI / 8f;
                float k = SkylarkTemplate.Scale, outside = .93f * k / Mathf.Cos(sector), radius = (.86f * k + outside) * .5f;
                GameObject segment = new GameObject("ShroudHitbox_" + suffix + "_" + i);
                segment.layer = owner.gameObject.layer;
                segment.transform.SetParent(duct, false);
                segment.transform.SetLocalPositionAndRotation(new Vector3(radius * Mathf.Cos(angle), radius * Mathf.Sin(angle), -.06f), Quaternion.AngleAxis(angle * Mathf.Rad2Deg, Vector3.forward));
                BoxCollider box = segment.AddComponent<BoxCollider>();
                box.size = new Vector3(outside - .86f * k, 2f * radius * Mathf.Tan(Mathf.PI / 16f), .44f); // duct space: SkylarkDucts' shroud spans z +.15..-.27
                segment.AddComponent<SkylarkHitbox>().Owner = owner;
            }
        }
        var groups = new Dictionary<AeroPart, List<SkylarkHitbox>>();
        foreach (SkylarkHitbox hitbox in aircraft.GetComponentsInChildren<SkylarkHitbox>(true))
        {
            if (hitbox.Owner == null) continue;
            if (!groups.TryGetValue(hitbox.Owner, out List<SkylarkHitbox> list))
                groups[hitbox.Owner] = list = new List<SkylarkHitbox>();
            list.Add(hitbox);
        }
        foreach (KeyValuePair<AeroPart, List<SkylarkHitbox>> group in groups)
        {
            SkylarkDamageGroup shared = group.Key.gameObject.AddComponent<SkylarkDamageGroup>();
            float share = 1f / group.Value.Count;
            for (int i = 0; i < group.Value.Count; i++)
            {
                group.Value[i].Group = shared;
                group.Value[i].BlastShare = share;
            }
        }
        RestoreLods(aircraft, nodes);
    }

    internal static void WireDisintegration(Aircraft aircraft)
    {
        // Stock LandingGear.BreakWheel unparents gearHinge and destroys it 20 s later; a dead entry NREs UnitPart.SpawnFragments.
        LandingGear[] gears = aircraft.GetComponentsInChildren<LandingGear>(true);
        bool OnGear(Transform t)
        {
            for (int i = 0; i < gears.Length; i++)
                if (gears[i].gearHinge != null && t.IsChildOf(gears[i].gearHinge)) return true;
            return false;
        }
        foreach (AeroPart part in aircraft.GetComponentsInChildren<AeroPart>(true))
        {
            if (part.gameObject == aircraft.gameObject || part.name == "cockpit_F")
            {
                part.disintegrateObjects = Array.Empty<GameObject>();
                continue;
            }
            var objects = new List<GameObject>();
            var seen = new HashSet<GameObject>();
            foreach (SkylarkHitbox hitbox in part.GetComponentsInChildren<SkylarkHitbox>(true))
                if (hitbox.Owner == part && seen.Add(hitbox.gameObject)) objects.Add(hitbox.gameObject);
            foreach (Renderer renderer in part.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer.GetComponentInParent<AeroPart>(true) != part) continue;
                string n = renderer.name;
                if (n.StartsWith("Wreck_", StringComparison.Ordinal) || n.StartsWith("Internal_", StringComparison.Ordinal) || OnGear(renderer.transform)) continue;
                if (seen.Add(renderer.gameObject)) objects.Add(renderer.gameObject);
            }
            part.disintegrateObjects = objects.ToArray();
        }
    }

    private static void RestoreLods(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        var authored = new HashSet<Renderer>();
        foreach (Transform t in nodes.Values)
        {
            Renderer r = t.GetComponent<Renderer>();
            if (r != null) authored.Add(r);
        }
        bool Excluded(Renderer r) => r.name.StartsWith("Cockpit") || r.name.StartsWith("Canopy") || r.name.StartsWith("Rotor")
            || r.name.StartsWith("Internal_") || r.name.StartsWith("Wreck_")
            || r.name == "Tacscreen" || r.name == "Stick" || r.name == "Throttle" || r.name.StartsWith("MissileWarning");
        string FarName(string n) => n == "SkylarkVisuals" ? "BS_Skylark_LOD" : n + "_LOD";
        var partRenderers = new List<Renderer>();
        var nearList = new List<Renderer>();
        var nearSet = new HashSet<Renderer>();
        var midList = new List<Renderer>();
        var midSet = new HashSet<Renderer>();
        var farList = new List<Renderer>();
        var farSet = new HashSet<Renderer>();
        foreach (AeroPart part in aircraft.GetComponentsInChildren<AeroPart>(true))
        {
            partRenderers.Clear();
            nearList.Clear();
            nearSet.Clear();
            midList.Clear();
            midSet.Clear();
            farList.Clear();
            farSet.Clear();
            foreach (Renderer r in part.GetComponentsInChildren<Renderer>(true))
            {
                if (!authored.Contains(r) || r.GetComponentInParent<AeroPart>(true) != part || Excluded(r)) continue;
                partRenderers.Add(r);
                r.enabled = true;
                if (!r.name.EndsWith("_LOD") && !r.name.StartsWith("LodMid_"))
                {
                    nearList.Add(r);
                    nearSet.Add(r);
                }
            }
            if (nearList.Count == 0) continue;
            Renderer[] near = nearList.ToArray();

            for (int i = 0; i < near.Length; i++)
            {
                Renderer r = near[i];
                Renderer midR = nodes.TryGetValue("LodMid_" + r.name, out Transform midNode) && midNode != null ? midNode.GetComponent<Renderer>() : null;
                Renderer farR = nodes.TryGetValue(FarName(r.name), out Transform farNode) && farNode != null ? farNode.GetComponent<Renderer>() : null;
                bool fine = r.name.StartsWith("Fittings_") || r.name.StartsWith("GearBrace")
                    || r.name.StartsWith("ExitVane") || r.name.StartsWith("AirbrakePetal_");
                Renderer midPick = midR != null ? midR : !fine ? r : null;
                if (midPick != null && midSet.Add(midPick))
                {
                    midList.Add(midPick);
                    if (!nearSet.Contains(midPick)) midPick.shadowCastingMode = ShadowCastingMode.Off;
                }
                Renderer farPick = farR != null ? farR : !fine ? (midR != null ? midR : r) : null;
                if (farPick != null && farSet.Add(farPick))
                {
                    farList.Add(farPick);
                    if (!nearSet.Contains(farPick)) farPick.shadowCastingMode = ShadowCastingMode.Off;
                }
            }
            Renderer[] mid = midList.ToArray();
            Renderer[] far = farList.ToArray();

            LODGroup lod = part.gameObject.AddComponent<LODGroup>();
            lod.SetLODs(new[] { new LOD(.07f, near), new LOD(.02f, mid), new LOD(.001f, far) });
            lod.RecalculateBounds();
            float sizeRatio = Mathf.Max(.001f, lod.size / (10.116f * SkylarkTemplate.Scale));
            lod.SetLODs(new[] { new LOD(.07f * sizeRatio, near), new LOD(.02f * sizeRatio, mid), new LOD(.001f * sizeRatio, far) });
        }

        foreach (Transform t in nodes.Values)
        {
            if (!t.name.StartsWith("Internal_ExhaustDuct_") && !t.name.StartsWith("Internal_IntakeVanes_")) continue;
            if (!t.TryGetComponent<Renderer>(out var renderer)) continue;
            LODGroup lod = t.gameObject.AddComponent<LODGroup>();
            lod.SetLODs(new[] { new LOD(.08f, new[] { renderer }) });
            lod.RecalculateBounds();
        }
    }
}

internal sealed class SkylarkCollisionFilter : MonoBehaviour
{
    private static WaitForSeconds _waitForSeconds1 = new WaitForSeconds(1f);
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Collider[] colliders;
    [SerializeField] private UnitPart[] owners;
    private UnitPart[] uniqueOwners;
    private Coroutine restoreContacts;

    internal void Configure(Aircraft source)
    {
        aircraft = source;
        colliders = source.GetComponentsInChildren<Collider>(true);
        owners = new UnitPart[colliders.Length];
        for (int i = 0; i < colliders.Length; i++)
            owners[i] = colliders[i].GetComponentInParent<UnitPart>(true);
    }

    private void Awake()
    {
        aircraft.onInitialize += IgnoreInternalContacts;
        var seen = new HashSet<UnitPart>();
        var unique = new List<UnitPart>();
        if (owners != null)
        {
            for (int i = 0; i < owners.Length; i++)
            {
                UnitPart part = owners[i];
                if (part != null && seen.Add(part))
                {
                    unique.Add(part);
                    part.onParentDetached += Detached;
                }
            }
        }
        uniqueOwners = unique.ToArray();
    }

    private void IgnoreInternalContacts()
    {
        if (colliders == null || owners == null) return;
        for (int i = 0; i < colliders.Length; i++)
            for (int j = i + 1; j < colliders.Length; j++)
                if (colliders[i] != null && colliders[j] != null && colliders[i].enabled && colliders[j].enabled && owners[i] != owners[j])
                    Physics.IgnoreCollision(colliders[i], colliders[j]);
    }

    private void Detached(UnitPart part)
    {
        if (restoreContacts != null) StopCoroutine(restoreContacts);
        restoreContacts = StartCoroutine(RestoreDebrisContacts());
    }

    private System.Collections.IEnumerator RestoreDebrisContacts()
    {
        yield return _waitForSeconds1;
        if (colliders == null || owners == null) { restoreContacts = null; yield break; }
        var assemblies = new UnitPart[owners.Length];
        for (int i = 0; i < owners.Length; i++) assemblies[i] = AssemblyRoot(owners[i]);
        for (int i = 0; i < colliders.Length; i++)
            if (colliders[i] != null && colliders[i].enabled && owners[i] != null)
                for (int j = i + 1; j < colliders.Length; j++)
                    if (colliders[j] != null && colliders[j].enabled && owners[j] != null && owners[i] != owners[j])
                        Physics.IgnoreCollision(colliders[i], colliders[j], assemblies[i] == assemblies[j]);
        restoreContacts = null;
    }

    private static UnitPart AssemblyRoot(UnitPart part)
    {
        while (part != null)
        {
            UnitPart.AttachInfo attachment = part.attachInfo;
            if (attachment == null || attachment.detachedFromParentPart) return part;
            UnitPart parent = attachment.parentPart;
            if (parent == null) return part;
            part = parent;
        }
        return null;
    }

    private void OnDestroy()
    {
        if (aircraft != null) aircraft.onInitialize -= IgnoreInternalContacts;
        if (uniqueOwners != null)
            for (int i = 0; i < uniqueOwners.Length; i++)
                if (uniqueOwners[i] != null) uniqueOwners[i].onParentDetached -= Detached;
    }
}

internal sealed class SkylarkHitbox : MonoBehaviour, IDamageable
{
    [SerializeField] internal AeroPart Owner;
    [SerializeField] internal SkylarkDamageGroup Group;
    [SerializeField] internal float BlastShare = 1f;
    public void TakeDamage(float pierce, float blast, float affected, float fire, float impact, PersistentID dealer)
    {
        if (Owner == null) return;
        bool areaHit = pierce == 0f && impact == 0f;
        float scaledAffected = areaHit && blast > 0f ? affected * BlastShare : affected;
        float scaledFire = areaHit && fire > 0f ? fire * BlastShare : fire;
        Owner.TakeDamage(pierce, blast, scaledAffected, scaledFire, impact, dealer);
    }
    public void ApplyDamage(float pierce, float blast, float fire, float impact)
    {
        if (Owner != null) Owner.ApplyDamage(pierce, blast, fire, impact);
    }
    public void TakeShockwave(Vector3 origin, float overpressure, float blastPower)
    {
        if (Owner != null && (Group == null || Group.AcceptShockwave(origin))) Owner.TakeShockwave(origin, overpressure, blastPower);
    }
    public void Detach(Vector3 velocity, Vector3 relativePos)
    {
        if (Owner != null) Owner.Detach(velocity, relativePos);
    }
    public ArmorProperties GetArmorProperties() => Owner != null ? Owner.GetArmorProperties() : default;
    public Unit GetUnit() => Owner != null ? Owner.GetUnit() : null;
    public float GetMass() => Owner != null ? Owner.GetMass() : 0f;
    public Transform GetTransform() => Owner != null ? Owner.GetTransform() : transform;
}

internal sealed class SkylarkDamageGroup : MonoBehaviour
{
    private int lastFrame = -1;
    private Vector3 lastOrigin;
    internal bool AcceptShockwave(Vector3 origin)
    {
        if (lastFrame == Time.frameCount && lastOrigin == origin) return false;
        lastFrame = Time.frameCount;
        lastOrigin = origin;
        return true;
    }
}

internal static class SkylarkHangars
{
    private const string ReferenceKey = "AttackHelo1";

    internal static void Include(Hangar hangar)
    {
        if (!MissionProfile.AllowsModule("skylark")) return;
        AircraftDefinition skylark = SkylarkTemplate.Definition;
        if (hangar == null || skylark == null) return;
        var aircraft = hangar.availableAircraft;
        if (aircraft == null) return;
        bool compatible = false;
        for (int i = 0; i < aircraft.Length; i++)
        {
            if (aircraft[i] == skylark) return;
            if (IsCompatible(aircraft[i])) compatible = true;
        }
        if (!compatible) return;
        var expanded = new AircraftDefinition[aircraft.Length + 1];
        Array.Copy(aircraft, expanded, aircraft.Length);
        expanded[aircraft.Length] = skylark;

        hangar.availableAircraft = expanded;
    }

    internal static void MatchSupply(FactionHQ hq)
    {
        if (!MissionProfile.AllowsModule("skylark")) return;
        AircraftDefinition skylark = SkylarkTemplate.Definition;
        if (hq == null || skylark == null || Encyclopedia.Lookup == null) return;
        if (hq.AircraftSupply.ContainsKey(skylark)) return;
        if (!Encyclopedia.Lookup.TryGetValue(ReferenceKey, out UnitDefinition donor) || donor is not AircraftDefinition reference) return;
        int count = hq.GetUnitSupply(reference);
        if (count > 0) hq.ModifyUnitSupply(skylark, count);
    }

    private static bool IsCompatible(AircraftDefinition definition) =>
        definition != null && string.Equals(definition.jsonKey, ReferenceKey, StringComparison.Ordinal);
}
