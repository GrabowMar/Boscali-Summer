using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

internal static class Sv78Template
{
    internal const string Key = "BS_SV78Shearwater";
    internal const string Code = "SV-78";
    internal const string UnitName = "SV-78 Shearwater";
    internal const string DonorKey = "VTOLTrainer1";
    internal const string Subsystem = "sv78";
    internal const int PrefabHash = 0x42535337; // 'BSS7'

    internal const float EmptyMass = 5870f;           // Operating empty weight (2 pilots + fluids)
    internal const float FuelCapacity = 1900f;        // 1,100 kg wing box + 800 kg floor tank
    internal const float HoverMaxThrust = 128000f;    // Sized for 9.3 t VTO SL + agile control authority
    internal const float CruiseSpeedMetersPerSec = 236f; // 455 kt @ 15k ft / 445 kt SL
    internal const float SpawnOffsetY = 2.94f;        // Exact scaled wheel tread ground clearance (1.12x)

    private static GameObject prefabHolder;
    private static NetworkManagerNuclearOption registeredManager;
    private static bool registered;

    internal static AircraftDefinition Definition { get; private set; }

    internal static bool Is(Aircraft aircraft) =>
        aircraft != null &&
        aircraft.definition != null &&
        aircraft.definition.jsonKey == Key;

    internal static void Unlist(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null) return;
        if (Definition != null) encyclopedia.aircraft.Remove(Definition);
        encyclopedia.aircraft.RemoveAll(d => d != null && d.jsonKey == Key);
        Sv78TransportStores.Unlist(encyclopedia);
    }

    internal static void Register(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null || !MissionProfile.AllowsModule(Subsystem)) return;
        if (!Sv78Visuals.HasBundlePrefab) return;
        if (!Encyclopedia.Lookup.TryGetValue(DonorKey, out UnitDefinition donorDef) || !(donorDef is AircraftDefinition donor))
            return;

        if (!registered || Definition == null || Definition.unitPrefab == null)
        {
            Build(encyclopedia, donor);
            registered = Definition != null;
        }
        if (Definition == null) return;

        Sv78TransportStores.RegisterInEncyclopedia(encyclopedia);

        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        if (manager != null && manager.ClientObjectManager != null && registeredManager != manager)
        {
            manager.ClientObjectManager.RegisterPrefab(Definition.unitPrefab.GetComponent<NetworkIdentity>());
            registeredManager = manager;
        }

        if (!encyclopedia.aircraft.Contains(Definition))
            encyclopedia.aircraft.Add(Definition);
        if (!encyclopedia.IndexLookup.Contains(Definition))
        {
            ((INetworkDefinition)Definition).LookupIndex = encyclopedia.IndexLookup.Count;
            encyclopedia.IndexLookup.Add(Definition);
        }
        Encyclopedia.Lookup[Key] = Definition;

        Debug.Log("[SV78] Registered " + Definition.unitName + " (" + Key + ") from donor " + DonorKey + ".");
    }

    internal static void Reset()
    {
        registered = false;
        if (Definition != null)
        {
            Encyclopedia.Lookup.Remove(Key);
            if (registeredManager != null && registeredManager.ClientObjectManager != null && Definition.unitPrefab != null)
            {
                NetworkIdentity netId = Definition.unitPrefab.GetComponent<NetworkIdentity>();
                if (netId != null) registeredManager.ClientObjectManager.UnregisterPrefab(netId);
            }
            if (Definition.aircraftParameters != null) Object.Destroy(Definition.aircraftParameters);
            Object.Destroy(Definition);
            Definition = null;
        }
        registeredManager = null;
        if (prefabHolder != null)
        {
            Object.Destroy(prefabHolder);
            prefabHolder = null;
        }
        Sv78TransportStores.Reset();
        Sv78Propulsion.ResetStatic();
        Sv78Visuals.Release();
    }

    private static void Build(Encyclopedia encyclopedia, AircraftDefinition donor)
    {
        if (prefabHolder == null)
        {
            prefabHolder = new GameObject("Sv78PrefabHolder");
            prefabHolder.SetActive(false);
            Object.DontDestroyOnLoad(prefabHolder);
        }

        GameObject prefab = Object.Instantiate(donor.unitPrefab, prefabHolder.transform, false);
        prefab.name = Key;
        NetworkIdentity identity = prefab.GetComponent<NetworkIdentity>();
        if (identity != null) identity.PrefabHash = PrefabHash;

        AircraftDefinition def = Object.Instantiate(donor);
        def.name = Key;
        def.jsonKey = Key;
        def.WorkshopTag = Key;
        def.unitName = UnitName;
        def.code = Code;
        def.bogeyName = "Stealth Stop-Fold Transport";
        def.description =
            "Columbian 9.3-tonne ultra-stealth stop-fold light fast transport tiltrotor (2 crew + 8 operators). " +
            "Windowless FSS-RAM armor shell with inside-only 220° XVS panoramic synthetic-vision flight deck, " +
            "twin fixed convertible turbofans with cooled IR shelves (455 kt cruise), 4-blade synchronized stop-fold " +
            "proprotors, dual QCL DAIRCM anti-IR lasers, DRFM active radar cancellation (RCS 0.003), Q-Rotor quiet " +
            "hover, and 94 GHz DVEPS LiDAR / 35 m TFR nap-of-earth terrain following.";
        def.radarSize = Sv78StealthSuiteState.RcsStowedPassive;
        def.armorTier = 1.0f;
        def.value = 62f;
        def.spawnOffset = new Vector3(0f, SpawnOffsetY, 0f);
        def.unitPrefab = prefab;

        if (def.aircraftInfo != null)
        {
            def.aircraftInfo.emptyWeight = EmptyMass;
            def.aircraftInfo.maxWeight = 10800f;
            def.aircraftInfo.maxSpeed = CruiseSpeedMetersPerSec * 3.6f;
            def.aircraftInfo.stallSpeed = 0f;
            def.aircraftInfo.maneuverability = 4.5f;
        }

        AircraftParameters parameters = Object.Instantiate(donor.aircraftParameters);
        parameters.name = Key + "_Parameters";
        parameters.aircraftName = UnitName;
        parameters.maxSpeed = CruiseSpeedMetersPerSec;
        parameters.aircraftGLimit = 3.5f;
        parameters.verticalLanding = true;
        parameters.airfoils = donor.aircraftParameters != null ? donor.aircraftParameters.airfoils : null;
        ConfigureLiveries(parameters, donor.aircraftParameters);
        def.aircraftParameters = parameters;

        Aircraft aircraft = prefab.GetComponent<Aircraft>();
        ((Unit)aircraft).definition = def;
        Definition = def;

        Sv78TransportStores.EnsureBuilt(encyclopedia, prefabHolder.transform);

        Dictionary<string, Transform> nodes = Sv78Visuals.InstallModel(aircraft);
        Sv78Materials.Refit(aircraft, nodes);
        RefitAirframe(aircraft, nodes);
        RefitPropulsion(aircraft, parameters, nodes);
        RefitGear(aircraft, nodes);
        RefitSensors(aircraft, nodes);
        Sv78TransportStores.Refit(aircraft, parameters, nodes, encyclopedia.weaponMounts ?? new List<WeaponMount>());
        Sv78Lights.Refit(aircraft, nodes);
        Sv78Cockpit.Refit(aircraft, parameters, nodes);

        Sv78Damage damage = prefab.AddComponent<Sv78Damage>();
        damage.Configure(aircraft, nodes);

        Sv78DoorAndHoistOps ops = prefab.AddComponent<Sv78DoorAndHoistOps>();
        ops.Configure(FindUnitPart(aircraft, "fuselage_R"));

        Sv78StealthSystems stealth = prefab.AddComponent<Sv78StealthSystems>();
        stealth.Configure(aircraft, nodes);

        Sv78Propulsion propulsion = prefab.AddComponent<Sv78Propulsion>();
        JetNozzle rotL = nodes.TryGetValue("thrust_direction_L", out Transform rlt) && rlt != null ? rlt.GetComponentInChildren<JetNozzle>(true) : null;
        JetNozzle rotR = nodes.TryGetValue("thrust_direction_R", out Transform rrt) && rrt != null ? rrt.GetComponentInChildren<JetNozzle>(true) : null;
        JetNozzle fanL = nodes.TryGetValue("Nozzle_L", out Transform flt) && flt != null ? flt.GetComponentInChildren<JetNozzle>(true) : null;
        JetNozzle fanR = nodes.TryGetValue("Nozzle_R", out Transform frt) && frt != null ? frt.GetComponentInChildren<JetNozzle>(true) : null;
        propulsion.BindNozzles(rotL != null ? rotL.transform : null, rotR != null ? rotR.transform : null, fanL, fanR);
        propulsion.RefreshBaseDragSnapshot();

        Sv78Animator animator = prefab.AddComponent<Sv78Animator>();
        animator.Configure(nodes);

        Sv78CollisionFilter filter = prefab.AddComponent<Sv78CollisionFilter>();
        filter.Configure(aircraft);
    }

    private static void ConfigureLiveries(AircraftParameters parameters, AircraftParameters donor)
    {
        if (parameters == null) return;
        Faction pala = null;
        Faction bdf = null;
        foreach (Faction faction in Resources.FindObjectsOfTypeAll<Faction>())
        {
            if (faction == null) continue;
            if (faction.factionName.IndexOf("PALA", StringComparison.OrdinalIgnoreCase) >= 0) pala = faction;
            else if (faction.factionName.IndexOf("BDF", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     faction.factionName.IndexOf("Boscali", StringComparison.OrdinalIgnoreCase) >= 0) bdf = faction;
        }

        AssetReferenceLiveryData baseRef = donor != null && donor.liveries != null && donor.liveries.Count > 0
            ? donor.liveries[0].assetReference
            : default;

        parameters.liveries = new List<AircraftParameters.Livery>
        {
            new AircraftParameters.Livery { name = "Columbian Night Charcoal", faction = null, assetReference = baseRef },
            new AircraftParameters.Livery { name = "BDF Grey Hex", faction = bdf, assetReference = baseRef },
            new AircraftParameters.Livery { name = "PALA Matte Black", faction = pala, assetReference = baseRef },
            new AircraftParameters.Livery { name = "Halyard Sand", faction = null, assetReference = baseRef },
        };
    }

    private static void RefitAirframe(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        var partByDonorName = new Dictionary<string, AeroPart>(StringComparer.Ordinal);
        foreach (AeroPart p in aircraft.GetComponentsInChildren<AeroPart>(true))
        {
            if (p != null && !partByDonorName.ContainsKey(p.name))
                partByDonorName.Add(p.name, p);
        }

        if (!partByDonorName.TryGetValue("fuselage_R", out AeroPart centerPart))
            throw new InvalidOperationException("Donor VTOLTrainer1 is missing fuselage_R root AeroPart.");

        AeroPart rootAero = aircraft.GetComponent<AeroPart>();
        if (rootAero == null)
        {
            foreach (AeroPart p in partByDonorName.Values)
            {
                if (p != null && p.transform.parent == aircraft.transform && p.transform.parent.GetComponent<UnitPart>() == null)
                {
                    rootAero = p;
                    break;
                }
            }
        }
        if (rootAero == null) rootAero = centerPart;

        foreach (AeroPart p in partByDonorName.Values)
        {
            if (p != null && p != rootAero)
                p.transform.SetParent(rootAero.transform, true);
        }

        rootAero.criticalPart = true;
        rootAero.structuralThreshold = 0f;
        rootAero.integrityThreshold = -50f;
        rootAero.centerOfLift = Vector3.zero;
        rootAero.airflowChanneling = 0f;
        rootAero.SetWingArea(0f);
        rootAero.Joints = Array.Empty<PartJoint>();

        // 5,870 kg Operating Empty mass budget + 17.8 m^2 wing + 42 deg fin + all-moving T-tailplane
        (string donorName, string parentDonor, string nodeName, float hp, float wingArea, float dragArea, float mass, float breakForce)[] bindings =
        {
            ("fuselage_R", null, "BS_SV78_Fuselage_Center", 160f, 1.8f, 0.34f, 1980f, 190000f),
            ("cockpit_F", "fuselage_R", "BS_SV78_Fuselage_Cockpit", 130f, 0.30f, 0.14f, 680f, 130000f),
            ("nose", "cockpit_F", "BS_SV78_Fuselage_Nose", 80f, 0.10f, 0.08f, 260f, 95000f),
            ("cockpit_R", "nose", "BS_SV78_Fuselage_Radome", 40f, 0.04f, 0.05f, 80f, 16000f),
            ("nozzle_main", "fuselage_R", "BS_SV78_Fuselage_Tail", 110f, 0.55f, 0.16f, 440f, 130000f),
            ("vstab1", "nozzle_main", "BS_SV78_Fin", 85f, 2.8f, 0.06f, 110f, 95000f),
            ("rudder", "vstab1", "BS_SV78_Rudder", 40f, 0.9f, 0.02f, 25f, 50000f),
            ("elevator_L", "vstab1", "BS_SV78_Tailplane", 75f, 3.0f, 0.05f, 75f, 85000f),
            ("wing1_L", "fuselage_R", "BS_SV78_Wing_L", 130f, 7.6f, 0.11f, 340f, 135000f),
            ("flap_L", "wing1_L", "BS_SV78_Flaperon_In_L", 40f, 0.8f, 0.02f, 25f, 50000f),
            ("aileron_L", "wing1_L", "BS_SV78_Flaperon_Out_L", 40f, 0.7f, 0.02f, 25f, 50000f),
            ("wingtip_L", "wing1_L", "BS_SV78_Nacelle_L", 140f, 0.45f, 0.16f, 720f, 135000f),
            ("wing1_R", "fuselage_R", "BS_SV78_Wing_R", 130f, 7.6f, 0.11f, 340f, 135000f),
            ("flap_R", "wing1_R", "BS_SV78_Flaperon_In_R", 40f, 0.8f, 0.02f, 25f, 50000f),
            ("aileron_R", "wing1_R", "BS_SV78_Flaperon_Out_R", 40f, 0.7f, 0.02f, 25f, 50000f),
            ("wingtip_R", "wing1_R", "BS_SV78_Nacelle_R", 140f, 0.45f, 0.16f, 720f, 135000f),
        };

        var boundDonors = new HashSet<AeroPart> { rootAero };
        var resolvedVisuals = new Transform[bindings.Length];
        var resolvedParents = new AeroPart[bindings.Length];
        var resolvedParts = new AeroPart[bindings.Length];

        for (int i = 0; i < bindings.Length; i++)
        {
            (string donorName, string parentDonor, string nodeName, _, _, _, _, _) = bindings[i];
            if (!partByDonorName.TryGetValue(donorName, out AeroPart part)) continue;
            boundDonors.Add(part);
            resolvedParts[i] = part;
            if (nodes.TryGetValue(nodeName, out Transform visualRoot) && visualRoot != null)
                resolvedVisuals[i] = visualRoot;

            if (part != rootAero)
            {
                AeroPart parentPart = !string.IsNullOrEmpty(parentDonor) &&
                                      partByDonorName.TryGetValue(parentDonor, out AeroPart resolvedParent) &&
                                      resolvedParent != part
                    ? resolvedParent
                    : rootAero;
                resolvedParents[i] = parentPart;
                if (part.transform.parent != parentPart.transform)
                    part.transform.SetParent(parentPart.transform, true);
            }
        }

        for (int i = 0; i < bindings.Length; i++)
        {
            AeroPart part = resolvedParts[i];
            Transform visualRoot = resolvedVisuals[i];
            if (part == null || visualRoot == null) continue;
            if (part != rootAero && part != centerPart)
                part.transform.SetPositionAndRotation(visualRoot.position, aircraft.transform.rotation);
        }

        for (int i = 0; i < bindings.Length; i++)
        {
            AeroPart part = resolvedParts[i];
            if (part == null) continue;
            (_, _, _, float hp, float wingArea, float dragArea, float mass, float breakForce) = bindings[i];
            Transform visualRoot = resolvedVisuals[i];
            AeroPart parentPart = resolvedParents[i];

            bool isVerticalFin = part.name == "vstab1" || part.name == "rudder";
            Quaternion aeroFrame = isVerticalFin
                ? Quaternion.LookRotation(aircraft.transform.forward, aircraft.transform.right)
                : aircraft.transform.rotation;

            part.centerOfLift = Vector3.zero;
            part.airflowChanneling = 0f;

            ControlSurface surface = part.GetComponent<ControlSurface>();
            if (visualRoot != null)
            {
                if (surface != null && IsMappedControlPart(part.name))
                {
                    var hinge = new GameObject(part.name + "_SurfaceHinge");
                    hinge.transform.SetParent(part.transform, false);
                    hinge.transform.SetPositionAndRotation(visualRoot.position, aeroFrame);
                    visualRoot.SetParent(hinge.transform, true);
                    surface.visibleMesh = hinge.gameObject;
                    surface.attachedSurface = part;
                    part.liftNormal = hinge.transform;
                    ConfigureControlSurface(part.name, surface);
                }
                else
                {
                    if (surface != null) Object.DestroyImmediate(surface);
                    visualRoot.SetParent(part.transform, true);
                    Transform ln = CreateAlignedLiftNormal(part, aeroFrame);
                    if (part.name == "wing1_L" || part.name == "wing1_R")
                    {
                        float sideSign = part.name == "wing1_L" ? -1f : 1f;
                        ln.position = aircraft.transform.TransformPoint(new Vector3(sideSign * 2.63f, 0.0f, -0.35f));
                        ln.rotation = aeroFrame * Quaternion.Euler(-1.6f, 0f, 0f);
                    }
                    part.liftNormal = ln;
                }
                AttachCollidersAndLods(part, visualRoot, nodes);
            }
            else
            {
                if (surface != null) Object.DestroyImmediate(surface);
                part.liftNormal = CreateAlignedLiftNormal(part, aeroFrame);
            }

            part.hitPoints = hp;
            part.SetWingArea(wingArea);
            part.dragArea = dragArea;
            part.mass = mass;
            part.structuralThreshold = 15f;
            part.integrityThreshold = -50f;
            part.collisionSize = Vector3.one * 0.25f;

            // Armour properties on cockpit (armoured floor/seats) & fixed engine nacelles only (RESEARCH.md §4.4)
            if (part.name == "cockpit_F" || part.name == "wingtip_L" || part.name == "wingtip_R")
            {
                ArmorProperties armor = part.armorProperties;
                armor.pierceArmor = Mathf.Max(armor.pierceArmor, 14f);
                armor.blastArmor = Mathf.Max(armor.blastArmor, 12f);
                part.armorProperties = armor;
            }

            AudioClip oldSound = part.Joints != null && part.Joints.Length > 0 ? part.Joints[0].breakSound : null;
            if (part == rootAero || parentPart == null)
            {
                part.Joints = Array.Empty<PartJoint>();
            }
            else
            {
                var anchorGo = new GameObject(part.name + "_JointAnchor");
                anchorGo.transform.SetParent(part.transform, false);
                anchorGo.transform.SetPositionAndRotation(part.transform.position, aircraft.transform.rotation);
                part.Joints = new[]
                {
                    new PartJoint
                    {
                        connectedPart = parentPart,
                        tensor = null,
                        solverIterations = 10,
                        breakForce = breakForce,
                        breakTorque = breakForce,
                        anchor = anchorGo.transform,
                        breakSound = oldSound,
                    }
                };
            }
        }

        if (nodes.TryGetValue("Int_RadarDish", out Transform radarDish) && radarDish != null)
        {
            Transform parent = nodes.TryGetValue("BS_SV78_Fuselage_Nose", out Transform noseVisual) && noseVisual != null
                ? noseVisual
                : (partByDonorName.TryGetValue("nose", out AeroPart nosePart) ? nosePart.transform : rootAero.transform);
            radarDish.SetParent(parent, true);
            Sv78Damage.SetLayerRecursively(radarDish.gameObject, 0);
        }

        foreach (ControlSurface stray in aircraft.GetComponentsInChildren<ControlSurface>(true))
        {
            if (stray == null) continue;
            AeroPart ownerPart = stray.GetComponent<AeroPart>();
            if (ownerPart == null || !boundDonors.Contains(ownerPart) || !IsMappedControlPart(ownerPart.name))
                Object.DestroyImmediate(stray);
        }

        ControlsFilter filter = aircraft.GetComponentInChildren<ControlsFilter>(true);
        if (filter != null && filter.flyByWire != null)
        {
            filter.flyByWire.gLimitPositive = 3.5f;
            filter.flyByWire.cornerSpeed = 105f;
            filter.flyByWire.maxRollSpeed = 155f;
            filter.flyByWire.maxRollAngularVel = 4.2f;
            filter.flyByWire.maxPitchAngularVel = 1.9f;
            filter.flyByWire.pFactorFast = 12f;
            filter.flyByWire.yawTightness = 1.7f;
        }

        foreach (AeroPart part in partByDonorName.Values)
        {
            if (part == null || part == rootAero || boundDonors.Contains(part)) continue;
            part.transform.SetParent(rootAero.transform, false);
            part.transform.localPosition = Vector3.zero;
            part.transform.localRotation = Quaternion.identity;
            part.centerOfLift = Vector3.zero;
            part.airflowChanneling = 0f;
            part.liftNormal = part.transform;
            part.SetWingArea(0f);
            part.dragArea = 0f;
            part.mass = 1f;
            part.hitPoints = 200f;
            part.collisionSize = Vector3.one * 0.25f;
            part.structuralThreshold = -100f;
            part.integrityThreshold = -100f;
            part.Joints = new[]
            {
                new PartJoint
                {
                    connectedPart = rootAero,
                    tensor = null,
                    solverIterations = 8,
                    breakForce = 500000f,
                    breakTorque = 500000f,
                    anchor = part.transform,
                }
            };
            foreach (Collider stubCol in part.GetComponents<Collider>())
                if (stubCol != null) stubCol.enabled = false;
            foreach (FuelTank ft in part.GetComponents<FuelTank>())
                if (ft != null) Object.DestroyImmediate(ft);
        }

        foreach (FuelTank ft in aircraft.GetComponentsInChildren<FuelTank>(true))
        {
            if (ft != null && ft.part != null &&
                (ft.part.name == "nozzle_main" || ft.part.name == "cockpit_R" || ft.part.name == "elevator_R"))
            {
                Object.DestroyImmediate(ft);
            }
        }

        FuelTank[] tanks = aircraft.GetComponentsInChildren<FuelTank>(true);
        if (tanks != null && tanks.Length > 0)
        {
            float perTank = FuelCapacity / tanks.Length;
            for (int i = 0; i < tanks.Length; i++)
            {
                if (tanks[i] == null) continue;
                tanks[i].fuelCapacity = perTank;
                tanks[i].fuelMass = perTank;
            }
        }

        foreach (AeroPart p in partByDonorName.Values)
        {
            if (p != null && p != rootAero) p.centerOfMass = null;
        }
        if (nodes.TryGetValue("CenterOfMass", out Transform com) && com != null)
        {
            com.SetParent(rootAero.transform, true);
            rootAero.centerOfMass = com;
            Rigidbody rb = rootAero.GetComponent<Rigidbody>();
            if (rb != null)
                rb.centerOfMass = rootAero.transform.InverseTransformPoint(com.position);
        }
    }

    private static Transform CreateAlignedLiftNormal(AeroPart part, Quaternion worldRot)
    {
        var go = new GameObject(part.name + "_LiftNormal");
        go.transform.SetParent(part.transform, false);
        go.transform.SetPositionAndRotation(part.transform.position, worldRot);
        return go.transform;
    }

    private static bool IsMappedControlPart(string donorName) =>
        donorName == "elevator_L" ||
        donorName == "aileron_L" || donorName == "aileron_R" ||
        donorName == "flap_L" || donorName == "flap_R" ||
        donorName == "rudder";

    private static void ConfigureControlSurface(string donorName, ControlSurface surface)
    {
        surface.pitchRange = 0f;
        surface.rollRange = 0f;
        surface.yawRange = 0f;
        surface.brakeRange = 0f;
        surface.flap = false;
        surface.servoSpeed = 120f;
        switch (donorName)
        {
            case "elevator_L": // All-moving T-tailplane slab elevator
                surface.pitchRange = -22f;
                surface.servoSpeed = 150f;
                break;
            case "aileron_L": // Outboard flaperon (roll + flap droop)
                surface.rollRange = -22f;
                surface.flap = true;
                surface.servoSpeed = 140f;
                break;
            case "aileron_R":
                surface.rollRange = 22f;
                surface.flap = true;
                surface.servoSpeed = 140f;
                break;
            case "flap_L": // Inboard flaperon
                surface.flap = true;
                surface.rollRange = -10f;
                surface.servoSpeed = 95f;
                break;
            case "flap_R":
                surface.flap = true;
                surface.rollRange = 10f;
                surface.servoSpeed = 95f;
                break;
            case "rudder":
                surface.yawRange = 24f;
                break;
        }
    }

    private static void AttachCollidersAndLods(AeroPart part, Transform visualRoot, Dictionary<string, Transform> nodes)
    {
        if (part == null || visualRoot == null) return;
        Transform colliderNode = nodes.TryGetValue(visualRoot.name + "_Collider", out Transform colTf) ? colTf : null;
        Mesh colMesh = null;
        if (colliderNode != null && colliderNode.TryGetComponent(out MeshFilter colFilter) && colFilter != null)
            colMesh = colFilter.sharedMesh;
        if (colMesh == null && visualRoot.TryGetComponent(out MeshFilter visFilter) && visFilter != null)
            colMesh = visFilter.sharedMesh;

        if (colMesh != null && colMesh.vertexCount >= 4)
        {
            GameObject colHost = colliderNode != null ? colliderNode.gameObject : new GameObject(visualRoot.name + "_Hitbox");
            if (colHost.transform.parent != visualRoot)
                colHost.transform.SetParent(visualRoot, false);
            colHost.layer = part.gameObject.layer;
            MeshCollider mc = colHost.GetComponent<MeshCollider>();
            if (mc == null) mc = colHost.AddComponent<MeshCollider>();
            mc.sharedMesh = colMesh;
            mc.convex = true;
            mc.enabled = true;
        }

        if (nodes.TryGetValue(visualRoot.name + "_LOD", out Transform lodTf) && lodTf != null &&
            lodTf.TryGetComponent(out Renderer lodRen) && lodRen != null &&
            visualRoot.TryGetComponent(out Renderer mainRen) && mainRen != null)
        {
            LODGroup group = visualRoot.GetComponent<LODGroup>();
            if (group == null) group = visualRoot.gameObject.AddComponent<LODGroup>();
            group.SetLODs(new[]
            {
                new LOD(0.06f, new[] { mainRen }),
                new LOD(0.002f, new[] { lodRen }),
            });
            group.RecalculateBounds();
        }
    }

    private static void RefitPropulsion(Aircraft aircraft, AircraftParameters parameters, Dictionary<string, Transform> nodes)
    {
        foreach (ReactionControlSystem rcs in aircraft.GetComponentsInChildren<ReactionControlSystem>(true))
            if (rcs != null) Object.DestroyImmediate(rcs);

        Turbofan engine = aircraft.GetComponentInChildren<Turbofan>(true);
        DuctedThrustSystem duct = aircraft.GetComponent<DuctedThrustSystem>();
        if (engine != null)
        {
            engine.nozzles = Array.Empty<JetNozzle>();
            engine.vectoringTransforms = Array.Empty<Transform>();
            engine.staticThrust = HoverMaxThrust;
            engine.fuelConsumptionMin = 0.05f;
            engine.fuelConsumptionMax = 0.42f; // 953 kg/h @ 400 kt cruise
        }

        if (duct != null)
        {
            duct.intakeDoors = Array.Empty<DuctedThrustSystem.IntakeDoor>();
            // High thrust in hover (9.3 t VTO + control margin), tapering naturally to 455 kt cruise equilibrium
            duct.thrustAtAirspeed = new AnimationCurve(
                new Keyframe(0f, HoverMaxThrust),
                new Keyframe(95f, HoverMaxThrust * 0.92f),
                new Keyframe(215f, HoverMaxThrust * 0.84f),
                new Keyframe(242f, HoverMaxThrust * 0.48f),
                new Keyframe(268f, 0f));

            JetNozzle[] existing = duct.nozzles;
            JetNozzle template = existing != null && existing.Length > 0 ? existing[0] : null;
            duct.swivelTransforms = Array.Empty<DuctedThrustSystem.SwivelTransform>();
            if (template != null)
            {
                Vector3 comWorld = nodes.TryGetValue("CenterOfMass", out Transform comTf) && comTf != null
                    ? comTf.position
                    : aircraft.transform.position;
                var nozzleList = new List<JetNozzle>(4);
                nozzleList.Add(BuildNozzle(aircraft, template, nodes, "thrust_direction_L", "Sv78RotorNozzle_L", comWorld, swivel: true, initShare: 0.5f));
                nozzleList.Add(BuildNozzle(aircraft, template, nodes, "thrust_direction_R", "Sv78RotorNozzle_R", comWorld, swivel: true, initShare: 0.5f));
                nozzleList.Add(BuildNozzle(aircraft, template, nodes, "Nozzle_L", "Sv78FanNozzle_L", comWorld, swivel: false, initShare: 0f));
                nozzleList.Add(BuildNozzle(aircraft, template, nodes, "Nozzle_R", "Sv78FanNozzle_R", comWorld, swivel: false, initShare: 0f));
                nozzleList.RemoveAll(n => n == null);
                if (nozzleList.Count > 0) duct.nozzles = nozzleList.ToArray();

                for (int i = 0; i < existing.Length; i++)
                {
                    if (existing[i] != null && !nozzleList.Contains(existing[i]))
                    {
                        existing[i].enabled = false;
                        existing[i].thrustProportion = 0f;
                        Object.DestroyImmediate(existing[i]);
                    }
                }
            }
        }

        if (parameters != null) parameters.maxSpeed = CruiseSpeedMetersPerSec;
    }

    private static JetNozzle BuildNozzle(
        Aircraft aircraft, JetNozzle template, Dictionary<string, Transform> nodes,
        string anchorKey, string name, Vector3 comWorld, bool swivel, float initShare)
    {
        if (!nodes.TryGetValue(anchorKey, out Transform anchor) || anchor == null) return null;
        anchor.rotation = aircraft.transform.rotation;
        JetNozzle existing = anchor.GetComponentInChildren<JetNozzle>(true);
        if (existing != null) return existing;

        GameObject go = Object.Instantiate(template.gameObject, anchor, false);
        go.name = name;
        if (swivel)
        {
            Vector3 localPos = anchor.InverseTransformPoint(comWorld);
            go.transform.SetLocalPositionAndRotation(new Vector3(0f, 0f, localPos.z), Quaternion.AngleAxis(-90f, Vector3.right));
        }
        else
        {
            go.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        }
        foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
            if (r != null) r.enabled = false;

        JetNozzle nozzle = go.GetComponent<JetNozzle>();
        if (nozzle != null)
        {
            UnitPart ownerPart = anchor.GetComponentInParent<UnitPart>(true);
            if (ownerPart != null) nozzle.part = ownerPart;
            nozzle.thrustProportion = initShare;
            nozzle.pitchThrust = 0f;
            nozzle.rollThrust = 0f;
            nozzle.thrustTransform = go.transform;
            nozzle.vectorTransforms = Array.Empty<Transform>();
        }
        return nozzle;
    }

    private static void RefitGear(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        LandingGear[] gears = aircraft.GetComponentsInChildren<LandingGear>(true);
        LandingGear gearF = null, gearL = null, gearR = null;
        for (int i = 0; i < gears.Length; i++)
        {
            LandingGear g = gears[i];
            if (g == null) continue;
            if (g.steering) gearF = g;
            else
            {
                float localX = aircraft.transform.InverseTransformPoint(g.transform.position).x;
                if (localX < 0f && gearL == null) gearL = g;
                else if (gearR == null) gearR = g;
                else if (gearL == null) gearL = g;
            }
        }

        // Nose retracts AFT (-88 deg around X); Mains swing FORWARD (+90 deg around X) & twist flat into slim sponsons
        RebindGear(aircraft, gearF, FindUnitPart(aircraft, "cockpit_F") as AeroPart, nodes, "Gear_F", "Wheel_F", 0, 88f,
            new[] { ("GearDoor_F_L", 88f), ("GearDoor_F_R", -88f) });
        RebindGear(aircraft, gearL, FindUnitPart(aircraft, "fuselage_R") as AeroPart, nodes, "Gear_L", "Wheel_L", -1, -88f,
            new[] { ("GearDoor_L", 88f) });
        RebindGear(aircraft, gearR, FindUnitPart(aircraft, "fuselage_R") as AeroPart, nodes, "Gear_R", "Wheel_R", 1, -88f,
            new[] { ("GearDoor_R", -88f) });

        for (int i = 0; i < gears.Length; i++)
        {
            if (gears[i] == null) continue;
            foreach (Collider col in gears[i].GetComponentsInChildren<Collider>(true))
                if (col != null) col.enabled = true;
        }

        Sv78GearRig rig = aircraft.gameObject.AddComponent<Sv78GearRig>();
        Transform hingeF = gearF != null && gearF.gearHinge != null ? gearF.gearHinge : (gearF != null ? gearF.transform : null);
        Transform hingeL = gearL != null && gearL.gearHinge != null ? gearL.gearHinge : (gearL != null ? gearL.transform : null);
        Transform hingeR = gearR != null && gearR.gearHinge != null ? gearR.gearHinge : (gearR != null ? gearR.transform : null);
        Transform unsprungF = gearF != null && gearF.unsprung != null ? gearF.unsprung.transform : (nodes.TryGetValue("Gear_F", out Transform gf) ? gf : null);
        Transform unsprungL = gearL != null && gearL.unsprung != null ? gearL.unsprung.transform : (nodes.TryGetValue("Gear_L", out Transform gl) ? gl : null);
        Transform unsprungR = gearR != null && gearR.unsprung != null ? gearR.unsprung.transform : (nodes.TryGetValue("Gear_R", out Transform gr) ? gr : null);
        rig.Configure(aircraft, new[] { gearF, gearL, gearR }, new[] { hingeF, hingeL, hingeR }, new[] { unsprungF, unsprungL, unsprungR }, nodes);
    }

    private static void RebindGear(
        Aircraft aircraft, LandingGear gear, AeroPart ownerPart, Dictionary<string, Transform> nodes,
        string strutName, string wheelName, int sideSign, float foldDegrees, (string name, float closedDegZ)[] doorSpecs)
    {
        if (gear == null) return;
        if (ownerPart != null)
        {
            gear.attachedPart = ownerPart;
            if (gear.transform.parent != ownerPart.transform)
                gear.transform.SetParent(ownerPart.transform, true);
        }
        gear.joints = Array.Empty<LandingGear.IKJoint>();
        gear.hingeFoldMotion = Vector3.zero;
        gear.strutRotation = 0f;

        Transform hinge = gear.gearHinge != null ? gear.gearHinge : gear.transform;
        Transform wheelNode = nodes.TryGetValue(wheelName, out Transform wn) ? wn : null;
        if (nodes.TryGetValue(strutName, out Transform strut) && strut != null)
        {
            if (hinge != gear.transform)
            {
                var basis = new GameObject("Sv78GearBasis_" + strutName) { layer = gear.gameObject.layer };
                basis.transform.SetParent(gear.transform, false);
                basis.transform.SetPositionAndRotation(strut.position, aircraft.transform.rotation);
                hinge.SetParent(basis.transform, false);
                hinge.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            }
            else
            {
                hinge.SetPositionAndRotation(strut.position, aircraft.transform.rotation);
            }

            gear.hingeBaseAngles = Vector3.zero;
            gear.hingeBasePos = Vector3.zero;
            gear.foldDegrees = foldDegrees;
            gear.wheelRadius = sideSign == 0 ? 0.22f : 0.30f;
            gear.suspensionTravel = gear.wheelRadius + 0.16f;
            strut.SetParent(hinge, true);

            if (gear.unsprung != null)
            {
                Transform ut = gear.unsprung.transform;
                ut.SetParent(hinge, true);
                if (wheelNode != null) ut.position = wheelNode.position;
                ut.rotation = aircraft.transform.rotation;
            }
            Vector3 wheelWorld = wheelNode != null ? wheelNode.position : strut.position - aircraft.transform.up * 0.45f;
            Vector3 btPos = wheelWorld + aircraft.transform.up * (gear.suspensionTravel - gear.wheelRadius);
            if (gear.bumpStop != null)
            {
                Transform bt = gear.bumpStop.transform;
                bt.SetParent(hinge, true);
                bt.position = btPos;
                bt.rotation = aircraft.transform.rotation;
            }
            if (gear.castPoint != null)
            {
                gear.castPoint.SetParent(hinge, true);
                gear.castPoint.position = btPos;
            }
        }
        if (wheelNode != null)
        {
            Transform wheelParent = gear.wheels != null && gear.wheels.Length > 0 && gear.wheels[0] != null
                ? gear.wheels[0]
                : (gear.unsprung != null ? gear.unsprung.transform : hinge);
            if (wheelParent.parent != (gear.unsprung != null ? gear.unsprung.transform : hinge))
                wheelParent.SetParent(gear.unsprung != null ? gear.unsprung.transform : hinge, true);
            wheelParent.position = wheelNode.position;
            wheelNode.SetParent(wheelParent, true);
        }

        var doorList = new List<LandingGear.GearDoor>(doorSpecs.Length);
        Transform doorHost = gear.transform.parent != null ? gear.transform.parent : aircraft.transform;
        for (int i = 0; i < doorSpecs.Length; i++)
        {
            if (!nodes.TryGetValue(doorSpecs[i].name, out Transform door) || door == null) continue;
            var basis = new GameObject("Sv78DoorBasis_" + doorSpecs[i].name) { layer = door.gameObject.layer };
            basis.transform.SetParent(doorHost, false);
            basis.transform.SetPositionAndRotation(door.position, aircraft.transform.rotation * Quaternion.Euler(0f, 0f, doorSpecs[i].closedDegZ));

            var pivot = new GameObject("Sv78DoorPivot_" + doorSpecs[i].name) { layer = door.gameObject.layer };
            pivot.transform.SetParent(basis.transform, false);
            pivot.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.Euler(0f, 0f, -doorSpecs[i].closedDegZ));
            door.SetParent(pivot.transform, true);
            doorList.Add(new LandingGear.GearDoor
            {
                transform = pivot.transform,
                openAngle = new Vector3(0f, 0f, -doorSpecs[i].closedDegZ),
                closedAngle = Vector3.zero,
            });
        }
        if (doorList.Count > 0) gear.gearDoors = doorList;
    }

    private static void RefitSensors(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        UnitPart nosePart = FindUnitPart(aircraft, "nose");
        UnitPart cockpitPart = FindUnitPart(aircraft, "cockpit_F");
        UnitPart centerPart = FindUnitPart(aircraft, "fuselage_R");
        Transform fallbackOwner = centerPart != null ? centerPart.transform : aircraft.transform;

        Transform turretPitch = nodes.TryGetValue("BS_SV78_EOIR_Pitch", out Transform tp) && tp != null ? tp : null;
        Transform scannerNode = nodes.TryGetValue("Scanner", out Transform sc) && sc != null ? sc : null;
        Transform camNode = nodes.TryGetValue("CamPoint", out Transform cp) && cp != null ? cp : null;
        Transform radomeNode = nodes.TryGetValue("BS_SV78_Fuselage_Radome", out Transform rv) && rv != null ? rv : null;

        foreach (TargetDetector detector in aircraft.GetComponentsInChildren<TargetDetector>(true))
        {
            if (detector == null) continue;
            bool isRadar = detector is Radar;
            UnitPart owner = isRadar
                ? (nosePart != null ? nosePart : centerPart)
                : (cockpitPart != null ? cockpitPart : centerPart);
            Transform mountParent = owner != null ? owner.transform : aircraft.transform;
            Vector3 mountPos = isRadar
                ? (radomeNode != null ? radomeNode.position : mountParent.position)
                : (turretPitch != null ? turretPitch.position : (scannerNode != null ? scannerNode.position : (camNode != null ? camNode.position : mountParent.position)));
            var mount = new GameObject(isRadar ? "Sv78RadarMount" : "Sv78VisionMount");
            mount.transform.SetParent(mountParent, false);
            mount.transform.SetPositionAndRotation(mountPos, aircraft.transform.rotation);
            detector.scanner = mount.transform;
            if (owner != null) detector.part = owner;
            detector.rotators = Array.Empty<TargetDetector.Rotator>();
        }

        TargetCam cam = aircraft.targetCam != null ? aircraft.targetCam : aircraft.GetComponentInChildren<TargetCam>(true);
        if (cam != null)
        {
            UnitPart camOwner = nosePart != null ? nosePart : (cockpitPart != null ? cockpitPart : centerPart);
            if (camOwner != null) cam.attachedPart = camOwner;
            Transform fwdParent = turretPitch != null ? turretPitch : (camOwner != null ? camOwner.transform : fallbackOwner);
            Vector3 fwdPos = turretPitch != null ? turretPitch.position : (scannerNode != null ? scannerNode.position : fwdParent.position);
            var fwdMount = new GameObject("Sv78CamForward");
            fwdMount.transform.SetParent(fwdParent, false);
            fwdMount.transform.SetPositionAndRotation(fwdPos, aircraft.transform.rotation);
            cam.camMountForward = fwdMount.transform;
            cam.vtolLandingCam = true;
        }
    }

    internal static Bounds ComputeLocalBounds(Transform space, Renderer[] renderers)
    {
        Bounds result = new Bounds(Vector3.zero, Vector3.one * 0.4f);
        bool hasAny = false;
        if (space == null || renderers == null) return result;
        Matrix4x4 inv = space.worldToLocalMatrix;
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer r = renderers[i];
            if (r == null) continue;
            Bounds b = r.bounds;
            Vector3 c = inv.MultiplyPoint3x4(b.center);
            Vector3 ext = b.extents;
            if (!hasAny) { result = new Bounds(c, ext * 2f); hasAny = true; }
            else { result.Encapsulate(c - ext); result.Encapsulate(c + ext); }
        }
        return result;
    }

    private static UnitPart FindUnitPart(Aircraft aircraft, string partName)
    {
        if (aircraft == null) return null;
        foreach (UnitPart part in aircraft.GetComponentsInChildren<UnitPart>(true))
            if (part != null && part.name == partName) return part;
        return null;
    }

    internal static void PrepareAeroPart(AeroPart part)
    {
        if (part == null) return;
        part.airflowChanneling = 0f;
        Bounds bounds = new Bounds(part.transform.position, Vector3.one * 0.5f);
        MeshCollider[] colliders = part.GetComponentsInChildren<MeshCollider>(true);
        for (int i = 0; i < colliders.Length; i++)
        {
            MeshCollider mc = colliders[i];
            if (mc != null && mc.enabled) bounds.Encapsulate(mc.bounds);
        }
        part.collisionSize = Vector3.Max(bounds.extents, Vector3.one * 0.25f);
        if (part.rb != null && part.LiftNormal != null)
        {
            Vector3 center = part.rb.transform.TransformPoint(part.rb.centerOfMass);
            part.centerOfLift = part.LiftNormal.InverseTransformDirection(part.LiftNormal.position - center);
        }
    }
}

internal sealed class Sv78Damage : MonoBehaviour
{
    [SerializeField] private UnitPart nacelleL;
    [SerializeField] private UnitPart nacelleR;
    [SerializeField] private UnitPart tailPart;
    [SerializeField] private UnitPart radomePart;
    [SerializeField] private Transform radarDish;
    private float healthL = 1f;
    private float healthR = 1f;

    internal bool TailLost { get; private set; }
    internal bool RadomeLost { get; private set; }
    internal float RotorThrustCapacity => 0.5f * (healthL + healthR);
    internal float HoverStability => healthL > 0.05f && healthR > 0.05f ? 1f : 0.45f;

    internal bool IsNacelleDetached(int side)
    {
        UnitPart p = side == 0 ? nacelleL : nacelleR;
        return p == null || p.IsDetached();
    }

    internal float NacelleHealth(int side) => side == 0 ? healthL : healthR;

    internal void Configure(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        if (aircraft == null) return;
        foreach (UnitPart part in aircraft.GetComponentsInChildren<UnitPart>(true))
        {
            if (part == null) continue;
            if (part.name == "wingtip_L") nacelleL = part;
            else if (part.name == "wingtip_R") nacelleR = part;
            else if (part.name == "nozzle_main") tailPart = part;
            else if (part.name == "cockpit_R") radomePart = part;
        }
        if (nodes != null && nodes.TryGetValue("Int_RadarDish", out Transform dish))
            radarDish = dish;
    }

    private void Awake()
    {
        if (nacelleL == null || nacelleR == null || tailPart == null || radomePart == null)
        {
            foreach (UnitPart part in GetComponentsInChildren<UnitPart>(true))
            {
                if (part == null) continue;
                if (part.name == "wingtip_L") nacelleL = part;
                else if (part.name == "wingtip_R") nacelleR = part;
                else if (part.name == "nozzle_main") tailPart = part;
                else if (part.name == "cockpit_R") radomePart = part;
            }
        }
        if (radarDish == null)
        {
            foreach (Transform t in GetComponentsInChildren<Transform>(true))
                if (t != null && t.name == "Int_RadarDish") { radarDish = t; break; }
        }
        if (radarDish != null)
        {
            SetLayerRecursively(radarDish.gameObject, 0);
            foreach (Renderer r in radarDish.GetComponentsInChildren<Renderer>(true))
                if (r != null) { r.enabled = true; r.forceRenderingOff = false; }
        }
    }

    internal static void SetLayerRecursively(GameObject go, int layer)
    {
        if (go == null) return;
        foreach (Transform t in go.GetComponentsInChildren<Transform>(true))
            if (t != null) t.gameObject.layer = layer;
    }

    private void FixedUpdate()
    {
        healthL = PartRatio(nacelleL);
        healthR = PartRatio(nacelleR);
        TailLost = tailPart == null || tailPart.IsDetached();
        bool radomeGone = radomePart == null || radomePart.IsDetached();
        if (radomeGone && !RadomeLost)
        {
            RadomeLost = true;
            if (radarDish != null && !radarDish.gameObject.activeSelf)
                radarDish.gameObject.SetActive(true);
        }
    }

    private static float PartRatio(UnitPart part) =>
        part == null || part.IsDetached() ? 0f : Mathf.Clamp01(part.hitPoints / 100f);
}

internal sealed class Sv78CollisionFilter : MonoBehaviour
{
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Collider[] colliders;

    internal void Configure(Aircraft owner)
    {
        aircraft = owner;
        colliders = owner != null ? owner.GetComponentsInChildren<Collider>(true) : Array.Empty<Collider>();
        IgnoreInternalContacts();
    }

    private void Awake()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        if (colliders == null || colliders.Length < 2) colliders = GetComponentsInChildren<Collider>(true);
        if (aircraft != null) aircraft.onInitialize += IgnoreInternalContacts;
        IgnoreInternalContacts();
    }

    private void OnDestroy()
    {
        if (aircraft != null) aircraft.onInitialize -= IgnoreInternalContacts;
    }

    private void IgnoreInternalContacts()
    {
        if (colliders == null || colliders.Length < 2) return;
        for (int i = 0; i < colliders.Length; i++)
        {
            Collider a = colliders[i];
            if (a == null) continue;
            for (int j = i + 1; j < colliders.Length; j++)
            {
                Collider b = colliders[j];
                if (b != null && a != b) Physics.IgnoreCollision(a, b, true);
            }
        }
    }
}

internal static class Sv78Hangars
{
    internal static void Include(Hangar hangar)
    {
        if (hangar == null || Sv78Template.Definition == null || !MissionProfile.AllowsModule(Sv78Template.Subsystem))
            return;
        AircraftDefinition[] available = hangar.availableAircraft;
        if (available == null || Array.IndexOf(available, Sv78Template.Definition) >= 0) return;
        if (!Array.Exists(available, d => d != null && (d.jsonKey == Sv78Template.DonorKey || d.jsonKey == "UtilityHelo1"))) return;

        var expanded = new AircraftDefinition[available.Length + 1];
        Array.Copy(available, expanded, available.Length);
        expanded[available.Length] = Sv78Template.Definition;
        hangar.availableAircraft = expanded;
    }

    internal static void MatchSupply(FactionHQ hq)
    {
        if (hq == null || Sv78Template.Definition == null || !MissionProfile.AllowsModule(Sv78Template.Subsystem))
            return;
        if (hq.restrictedAircraft != null && hq.restrictedAircraft.Contains(Sv78Template.Key))
            return;

        if (Encyclopedia.Lookup.TryGetValue(Sv78Template.DonorKey, out UnitDefinition donor) &&
            donor != null &&
            hq.GetUnitSupply(donor) > 0 &&
            hq.GetUnitSupply(Sv78Template.Definition) <= 0)
        {
            hq.AddSupplyUnit(Sv78Template.Definition, hq.GetUnitSupply(donor));
        }
    }
}

internal sealed class Sv78Control : MonoBehaviour, ISceneService
{
    private static Sv78Control instance;
    private Aircraft trackedAircraft;
    private Sv78Propulsion propulsion;
    private Sv78DoorAndHoistOps ops;
    private Sv78StealthSystems stealth;

    internal bool Active => trackedAircraft != null && !trackedAircraft.disabled && propulsion != null;

    internal byte RequestMode => propulsion != null ? (byte)propulsion.RequestMode : (byte)0;
    internal string PhaseText => propulsion != null ? Sv78Propulsion.PhaseLabel(propulsion.Phase) : string.Empty;
    internal bool DoorsOpen => ops != null && ops.DoorsOpen;
    internal string DoorsBlock => ops != null ? ops.DoorsBlockedReason : null;
    internal bool HoistDeployed => ops != null && ops.HoistDeployed;
    internal string HoistBlock => ops != null ? ops.HoistBlockedReason : null;
    internal byte EmconMode => stealth != null ? (byte)stealth.RequestedEmcon : (byte)0;
    internal string EmconStatus => stealth != null
        ? (stealth.DrfmOverheated ? "COOLING" : Sv78StealthSystems.EmconLabel(stealth.EffectiveEmcon))
        : string.Empty;
    internal bool QuietRotor => stealth != null && stealth.QuietRotor;
    internal bool TfrNoe => stealth != null && stealth.TfrNoe;

    internal static void Say(string text, float seconds = 4f)
    {
        if (string.IsNullOrEmpty(text)) return;
        Debug.Log("[SV78] " + text);
        if (SceneSingleton<GameplayUI>.i != null)
            SceneSingleton<GameplayUI>.i.GameMessage(text, seconds);
    }

    private void OnEnable() => instance = this;
    private void OnDisable() => ResetForScene();

    public void ResetForScene()
    {
        if (instance == this) instance = null;
        trackedAircraft = null;
        propulsion = null;
        ops = null;
        stealth = null;
    }

    private void Update()
    {
        Aircraft local = SceneSingleton<CombatHUD>.i != null ? SceneSingleton<CombatHUD>.i.aircraft : null;
        if (local == null || local.disabled || local.definition == null || local.definition.jsonKey != Sv78Template.Key)
        {
            trackedAircraft = null;
            propulsion = null;
            ops = null;
            stealth = null;
            return;
        }
        if (local != trackedAircraft)
        {
            trackedAircraft = local;
            propulsion = local.GetComponent<Sv78Propulsion>();
            ops = local.GetComponent<Sv78DoorAndHoistOps>();
            stealth = local.GetComponent<Sv78StealthSystems>();
        }
    }

    internal void SetMode(byte modeIndex)
    {
        if (trackedAircraft == null || modeIndex > (byte)Sv78FlightRequestMode.JetCruise) return;
        Sv78Net.Request(trackedAircraft, Sv78Net.ModeAction, modeIndex);
    }

    internal void ToggleDoors()
    {
        if (ops != null) ops.RequestToggleDoors();
    }

    internal void ToggleHoist()
    {
        if (ops != null) ops.RequestToggleHoist();
    }

    internal void SetEmcon(byte emconIndex)
    {
        if (trackedAircraft == null || emconIndex > (byte)Sv78EmconMode.DrfmGhost) return;
        Sv78Net.Request(trackedAircraft, Sv78Net.EmconAction, emconIndex);
    }

    internal void ToggleQuietRotor()
    {
        if (trackedAircraft == null || stealth == null) return;
        Sv78Net.Request(trackedAircraft, Sv78Net.QuietRotorAction, (byte)(stealth.QuietRotor ? 0 : 1));
    }

    internal void ToggleTfrNoe()
    {
        if (trackedAircraft == null || stealth == null) return;
        Sv78Net.Request(trackedAircraft, Sv78Net.TfrNoeAction, (byte)(stealth.TfrNoe ? 0 : 1));
    }
}
