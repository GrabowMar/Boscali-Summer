using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

internal static class X76Template
{
    internal const string Key = "BS_X76Sprint";
    internal const string Code = "X-76";
    internal const string UnitName = "X-76 Sprint";
    internal const string DonorKey = "VTOLTrainer1";
    internal const string Subsystem = "x76";
    internal const int PrefabHash = 0x42535837;

    internal const float EmptyMass = 8500f;
    internal const float FuelCapacity = 2400f;
    internal const float MaxThrust = 168000f;
    internal const float CruiseSpeedMetersPerSec = 270f;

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
    }

    internal static void Register(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null || !MissionProfile.AllowsModule(Subsystem)) return;
        if (!Encyclopedia.Lookup.TryGetValue(DonorKey, out UnitDefinition donorDef) || !(donorDef is AircraftDefinition donor))
            return;

        if (!registered || Definition == null || Definition.unitPrefab == null)
        {
            Build(donor, encyclopedia.weaponMounts);
            registered = Definition != null;
        }
        if (Definition == null) return;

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

        Debug.Log("[X76] Registered " + Definition.unitName + " (" + Key + ") from donor " + DonorKey + ".");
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
        X76Propulsion.ResetStatic();
        X76Visuals.Release();
    }

    private static void Build(AircraftDefinition donor, List<WeaponMount> mounts)
    {
        if (prefabHolder == null)
        {
            prefabHolder = new GameObject("X76PrefabHolder");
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
        def.bogeyName = "High-speed Stop-Fold tiltrotor";
        def.description =
            "DARPA/Sikorsky-inspired high-speed Stop-Fold VTOL tactical transport & combat utility tiltrotor. " +
            "Twin 5-blade proprotors vector for VTOL hover, index to 72° phase symmetry, feather and fold flush into " +
            "wingtip pod troughs as the convertible turbofan accelerates above 450 kt.";
        def.unitPrefab = prefab;
        if (def.aircraftInfo != null)
            def.aircraftInfo.maxSpeed = CruiseSpeedMetersPerSec * 3.6f;

        AircraftParameters parameters = Object.Instantiate(donor.aircraftParameters);
        parameters.name = Key + "_Parameters";
        parameters.aircraftName = UnitName;
        parameters.maxSpeed = CruiseSpeedMetersPerSec;
        parameters.airfoils = donor.aircraftParameters.airfoils;
        ConfigureLiveries(parameters, donor.aircraftParameters);
        def.aircraftParameters = parameters;

        Aircraft aircraft = prefab.GetComponent<Aircraft>();
        ((Unit)aircraft).definition = def;

        Definition = def;

        Dictionary<string, Transform> nodes = X76Visuals.InstallModel(aircraft);
        X76Materials.Refit(aircraft, nodes);
        RefitAirframe(aircraft, nodes);
        RefitPropulsion(aircraft, parameters, nodes);
        RefitGear(aircraft, nodes);
        RefitSensors(aircraft, nodes);
        X76Weapons.Refit(aircraft, parameters, nodes, mounts ?? new List<WeaponMount>());
        X76Lights.Refit(aircraft, nodes);
        X76Cockpit.Refit(aircraft, parameters, nodes);

        X76Damage damage = prefab.AddComponent<X76Damage>();
        damage.Configure(aircraft, nodes);

        X76RescueAndRampOps ops = prefab.AddComponent<X76RescueAndRampOps>();
        UnitPart centerPart = FindUnitPart(aircraft, "fuselage_R");
        UnitPart tailPart = FindUnitPart(aircraft, "nozzle_main");
        ops.Configure(centerPart, tailPart);

        X76Propulsion propulsion = prefab.AddComponent<X76Propulsion>();
        JetNozzle nL = nodes.TryGetValue("thrust_direction_L", out Transform nlt) && nlt != null
            ? nlt.GetComponentInChildren<JetNozzle>(true)
            : null;
        JetNozzle nR = nodes.TryGetValue("thrust_direction_R", out Transform nrt) && nrt != null
            ? nrt.GetComponentInChildren<JetNozzle>(true)
            : null;
        JetNozzle centerJet = nodes.TryGetValue("Nozzle_Center", out Transform centerNozzleTf) && centerNozzleTf != null
            ? centerNozzleTf.GetComponentInChildren<JetNozzle>(true)
            : null;
        propulsion.BindNozzles(nL != null ? nL.transform : null, nR != null ? nR.transform : null, centerJet);
        propulsion.RefreshBaseDragSnapshot();

        X76Animator animator = prefab.AddComponent<X76Animator>();
        animator.Configure(nodes);

        X76CollisionFilter filter = prefab.AddComponent<X76CollisionFilter>();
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
            new AircraftParameters.Livery { name = "DARPA Charcoal", faction = null, assetReference = baseRef },
            new AircraftParameters.Livery { name = "BDF Maritime", faction = bdf, assetReference = baseRef },
            new AircraftParameters.Livery { name = "PALA Splinter", faction = pala, assetReference = baseRef },
            new AircraftParameters.Livery { name = "SOF Tactical Slate", faction = null, assetReference = baseRef },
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

        // Flatten all non-root AeroParts onto rootAero first so re-parenting cannot hit ancestor/descendant cycles.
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

        (string donorName, string parentDonor, string nodeName, float hp, float wingArea, float dragArea, float mass, float breakForce)[] bindings =
        {
            ("fuselage_R", null, "BS_X76_Fuselage_Center", 220f, 2.2f, 0.48f, 2850f, 220000f),
            ("cockpit_F", "fuselage_R", "BS_X76_Fuselage_Cockpit", 140f, 0.35f, 0.22f, 950f, 140000f),
            ("nose", "cockpit_F", "BS_X76_Fuselage_Nose", 100f, 0.15f, 0.14f, 420f, 110000f),
            ("cockpit_R", "nose", "BS_X76_Fuselage_Radome", 45f, 0.05f, 0.08f, 100f, 18000f),
            ("nozzle_main", "fuselage_R", "BS_X76_Fuselage_Tail", 150f, 0.8f, 0.24f, 880f, 150000f),
            ("vstab1", "nozzle_main", "BS_X76_VFin", 95f, 3.2f, 0.08f, 140f, 110000f),
            ("rudder", "vstab1", "BS_X76_Rudder", 45f, 1.0f, 0.03f, 35f, 60000f),
            ("vstab2", "nozzle_main", "BS_X76_VTail_L", 75f, 1.65f, 0.05f, 90f, 95000f),
            ("tail", "nozzle_main", "BS_X76_VTail_R", 75f, 1.65f, 0.05f, 90f, 95000f),
            ("elevator_L", "vstab2", "BS_X76_Ruddervator_L", 45f, 1.25f, 0.025f, 30f, 55000f),
            ("elevator_R", "tail", "BS_X76_Ruddervator_R", 45f, 1.25f, 0.025f, 30f, 55000f),
            ("wing1_L", "fuselage_R", "BS_X76_Wing_L", 160f, 11.5f, 0.14f, 460f, 150000f),
            ("flap_L", "wing1_L", "BS_X76_Flap_L", 45f, 1.4f, 0.03f, 40f, 55000f),
            ("aileron_L", "wing1_L", "BS_X76_Aileron_L", 40f, 1.1f, 0.025f, 30f, 55000f),
            ("wingtip_L", "wing1_L", "BS_X76_WingtipSpindle_L", 130f, 0.6f, 0.26f, 310f, 120000f),
            ("wing1_R", "fuselage_R", "BS_X76_Wing_R", 160f, 11.5f, 0.14f, 460f, 150000f),
            ("flap_R", "wing1_R", "BS_X76_Flap_R", 45f, 1.4f, 0.03f, 40f, 55000f),
            ("aileron_R", "wing1_R", "BS_X76_Aileron_R", 40f, 1.1f, 0.025f, 30f, 55000f),
            ("wingtip_R", "wing1_R", "BS_X76_WingtipSpindle_R", 130f, 0.6f, 0.26f, 310f, 120000f),
        };

        var boundDonors = new HashSet<AeroPart> { rootAero };
        var resolvedVisuals = new Transform[bindings.Length];
        var resolvedParents = new AeroPart[bindings.Length];
        var resolvedParts = new AeroPart[bindings.Length];

        // Pass 1: resolve donor AeroParts and rewire AeroPart parent-child hierarchy before moving transforms.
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

        // Pass 2: place every AeroPart cleanly at its untouched art pivot (parents first) before parenting visuals.
        for (int i = 0; i < bindings.Length; i++)
        {
            AeroPart part = resolvedParts[i];
            Transform visualRoot = resolvedVisuals[i];
            if (part == null || visualRoot == null) continue;
            if (part != rootAero && part != centerPart)
                part.transform.SetPositionAndRotation(visualRoot.position, aircraft.transform.rotation);
        }

        // Pass 3: bind visible art, colliders, LODs, aero stats, and structural PartJoints.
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
                if (surface != null)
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
                    visualRoot.SetParent(part.transform, true);
                    Transform ln = CreateAlignedLiftNormal(part, aeroFrame);
                    if (part.name == "wing1_L" || part.name == "wing1_R")
                    {
                        float sideSign = part.name == "wing1_L" ? -1f : 1f;
                        ln.position = aircraft.transform.TransformPoint(new Vector3(sideSign * 3.60f, 0.56f, -0.58f));
                        ln.rotation = aeroFrame * Quaternion.Euler(-1.8f, 0f, 0f);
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
            Transform parent = nodes.TryGetValue("BS_X76_Fuselage_Nose", out Transform noseVisual) && noseVisual != null
                ? noseVisual
                : (partByDonorName.TryGetValue("nose", out AeroPart nosePart) ? nosePart.transform : rootAero.transform);
            radarDish.SetParent(parent, true);
            radarDish.SetPositionAndRotation(
                aircraft.transform.TransformPoint(new Vector3(0f, -0.22f, 5.68f)),
                aircraft.transform.rotation);
            radarDish.localScale = Vector3.one;
            X76Damage.SetLayerRecursively(radarDish.gameObject, 0);
        }

        Vector3 LocalOf(Transform t) => t != null ? aircraft.transform.InverseTransformPoint(t.position) : new Vector3(999f, 999f, 999f);
        partByDonorName.TryGetValue("cockpit_F", out AeroPart dbgCockpit);
        partByDonorName.TryGetValue("nose", out AeroPart dbgNose);
        partByDonorName.TryGetValue("cockpit_R", out AeroPart dbgRadome);
        nodes.TryGetValue("BS_X76_Fuselage_Nose", out Transform dbgNoseVis);
        nodes.TryGetValue("BS_X76_Fuselage_Radome", out Transform dbgRadomeVis);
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
            filter.flyByWire.gLimitPositive = 6.5f;
            filter.flyByWire.cornerSpeed = 110f;
            filter.flyByWire.maxRollSpeed = 180f;
            filter.flyByWire.maxRollAngularVel = 6f;
            filter.flyByWire.maxPitchAngularVel = 2.4f;
            filter.flyByWire.pFactorFast = 14f;
            filter.flyByWire.yawTightness = 1.8f;
        }

        AircraftModule.Log?.LogInfo("[X76] BuildForwardRig rootAero=" + rootAero.name +
            " cockpit_F=" + LocalOf(dbgCockpit != null ? dbgCockpit.transform : null) +
            " nose=" + LocalOf(dbgNose != null ? dbgNose.transform : null) +
            " cockpit_R=" + LocalOf(dbgRadome != null ? dbgRadome.transform : null) +
            " noseVis=" + LocalOf(dbgNoseVis) +
            " radomeVis=" + LocalOf(dbgRadomeVis) +
            " dish=" + LocalOf(radarDish));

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
        donorName == "elevator_L" || donorName == "elevator_R" ||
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
            case "elevator_L":
            case "elevator_R":
                surface.pitchRange = -28f;
                surface.servoSpeed = 160f;
                break;
            case "aileron_L":
                surface.rollRange = -22f;
                surface.servoSpeed = 140f;
                break;
            case "aileron_R":
                surface.rollRange = 22f;
                surface.servoSpeed = 140f;
                break;
            case "flap_L":
            case "flap_R":
                surface.flap = true;
                surface.servoSpeed = 90f;
                break;
            case "rudder":
                surface.yawRange = 22f;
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
        {
            if (rcs != null) Object.DestroyImmediate(rcs);
        }

        Turbofan engine = aircraft.GetComponentInChildren<Turbofan>(true);
        DuctedThrustSystem duct = aircraft.GetComponent<DuctedThrustSystem>();
        if (engine != null)
        {
            engine.nozzles = Array.Empty<JetNozzle>();
            engine.vectoringTransforms = Array.Empty<Transform>();
            engine.staticThrust = MaxThrust;
            engine.fuelConsumptionMin = 0.08f;
            engine.fuelConsumptionMax = 0.78f;
        }

        if (duct != null)
        {
            duct.intakeDoors = Array.Empty<DuctedThrustSystem.IntakeDoor>();
            duct.thrustAtAirspeed = new AnimationCurve(
                new Keyframe(0f, MaxThrust),
                new Keyframe(140f, MaxThrust),
                new Keyframe(255f, MaxThrust * 0.98f),
                new Keyframe(290f, MaxThrust * 0.55f),
                new Keyframe(325f, 0f));

            JetNozzle[] existing = duct.nozzles;
            JetNozzle template = existing != null && existing.Length > 0 ? existing[0] : null;
            duct.swivelTransforms = Array.Empty<DuctedThrustSystem.SwivelTransform>();
            if (template != null)
            {
                Vector3 comWorld = nodes.TryGetValue("CenterOfMass", out Transform comTf) && comTf != null
                    ? comTf.position
                    : aircraft.transform.position;
                var nozzleList = new List<JetNozzle>(3);
                nozzleList.Add(BuildNozzle(aircraft, template, nodes, "thrust_direction_L", "X76Nozzle_L", comWorld, swivel: true, halfThrust: true));
                nozzleList.Add(BuildNozzle(aircraft, template, nodes, "thrust_direction_R", "X76Nozzle_R", comWorld, swivel: true, halfThrust: true));
                nozzleList.Add(BuildNozzle(aircraft, template, nodes, "Nozzle_Center", "X76Nozzle_Center", comWorld, swivel: false, halfThrust: false));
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
        Aircraft aircraft,
        JetNozzle template,
        Dictionary<string, Transform> nodes,
        string anchorKey,
        string name,
        Vector3 comWorld,
        bool swivel,
        bool halfThrust)
    {
        if (!nodes.TryGetValue(anchorKey, out Transform anchor) || anchor == null) return null;
        anchor.rotation = aircraft.transform.rotation;
        JetNozzle existing = anchor.GetComponentInChildren<JetNozzle>(true);
        if (existing != null) return existing;

        GameObject go = Object.Instantiate(template.gameObject, anchor, false);
        go.name = name;
        if (swivel)
        {
            // Keep proprotor vertical lift near wingtip CG plane to avoid a 200+ kN*m nose-up pitch flip in hover.
            Vector3 localPos = anchor.InverseTransformPoint(comWorld);
            go.transform.SetLocalPositionAndRotation(new Vector3(0f, 0f, localPos.z + 0.10f), Quaternion.AngleAxis(-90f, Vector3.right));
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
            nozzle.thrustProportion = halfThrust ? 0.5f : 0f;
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

        RebindGear(aircraft, gearF, FindUnitPart(aircraft, "nose") as AeroPart, nodes, "Gear_F", "Wheel_F", 0, 82f,
            new[] { ("GearDoor_F_L", 98f), ("GearDoor_F_R", -98f) });
        RebindGear(aircraft, gearL, FindUnitPart(aircraft, "fuselage_R") as AeroPart, nodes, "Gear_L", "Wheel_L", -1, 86f,
            new[] { ("GearDoor_L", 98f), ("GearDoor_Inboard_L", -96f) });
        RebindGear(aircraft, gearR, FindUnitPart(aircraft, "fuselage_R") as AeroPart, nodes, "Gear_R", "Wheel_R", 1, 86f,
            new[] { ("GearDoor_R", -98f), ("GearDoor_Inboard_R", 96f) });

        for (int i = 0; i < gears.Length; i++)
        {
            if (gears[i] == null) continue;
            foreach (Collider col in gears[i].GetComponentsInChildren<Collider>(true))
                if (col != null) col.enabled = true;
        }

        X76GearRig rig = aircraft.gameObject.AddComponent<X76GearRig>();
        Transform hingeF = gearF != null && gearF.gearHinge != null ? gearF.gearHinge : (gearF != null ? gearF.transform : null);
        Transform hingeL = gearL != null && gearL.gearHinge != null ? gearL.gearHinge : (gearL != null ? gearL.transform : null);
        Transform hingeR = gearR != null && gearR.gearHinge != null ? gearR.gearHinge : (gearR != null ? gearR.transform : null);
        Transform unsprungF = gearF != null && gearF.unsprung != null ? gearF.unsprung.transform : (nodes.TryGetValue("Gear_F", out Transform gf) ? gf : null);
        Transform unsprungL = gearL != null && gearL.unsprung != null ? gearL.unsprung.transform : (nodes.TryGetValue("Gear_L", out Transform gl) ? gl : null);
        Transform unsprungR = gearR != null && gearR.unsprung != null ? gearR.unsprung.transform : (nodes.TryGetValue("Gear_R", out Transform gr) ? gr : null);

        rig.Configure(aircraft, new[] { gearF, gearL, gearR }, new[] { hingeF, hingeL, hingeR }, new[] { unsprungF, unsprungL, unsprungR }, nodes);
    }

    private static void RebindGear(
        Aircraft aircraft,
        LandingGear gear,
        AeroPart ownerPart,
        Dictionary<string, Transform> nodes,
        string strutName,
        string wheelName,
        int sideSign,
        float foldDegrees,
        (string name, float closedDegZ)[] doorSpecs)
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
            Quaternion basisRot = sideSign == 0
                ? aircraft.transform.rotation
                : Quaternion.LookRotation((sideSign < 0 ? -1f : 1f) * aircraft.transform.right, aircraft.transform.up);

            if (hinge != gear.transform)
            {
                var basis = new GameObject("X76GearBasis_" + strutName) { layer = gear.gameObject.layer };
                basis.transform.SetParent(gear.transform, false);
                basis.transform.SetPositionAndRotation(strut.position, basisRot);
                hinge.SetParent(basis.transform, false);
                hinge.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            }
            else
            {
                hinge.SetPositionAndRotation(strut.position, basisRot);
            }

            gear.hingeBaseAngles = Vector3.zero;
            gear.hingeBasePos = Vector3.zero;
            gear.foldDegrees = foldDegrees;
            gear.wheelRadius = sideSign == 0 ? 0.24f : 0.35f;
            gear.suspensionTravel = gear.wheelRadius + 0.22f;
            strut.SetParent(hinge, true);

            if (gear.unsprung != null)
            {
                Transform ut = gear.unsprung.transform;
                ut.SetParent(hinge, true);
                if (wheelNode != null) ut.position = wheelNode.position;
                ut.rotation = aircraft.transform.rotation;
            }
            Vector3 wheelWorld = wheelNode != null ? wheelNode.position : strut.position - aircraft.transform.up * 0.65f;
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
            var basis = new GameObject("X76DoorBasis_" + doorSpecs[i].name) { layer = door.gameObject.layer };
            basis.transform.SetParent(doorHost, false);
            basis.transform.SetPositionAndRotation(
                door.position,
                aircraft.transform.rotation * Quaternion.Euler(0f, 0f, doorSpecs[i].closedDegZ));

            var pivot = new GameObject("X76DoorPivot_" + doorSpecs[i].name) { layer = door.gameObject.layer };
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

        Transform turretPitch = nodes.TryGetValue("BS_X76_SensorTurret_Pitch", out Transform tp) && tp != null ? tp : null;
        Transform scannerNode = nodes.TryGetValue("Scanner", out Transform sc) && sc != null ? sc : null;
        Transform camNode = nodes.TryGetValue("CamPoint", out Transform cp) && cp != null ? cp : null;
        Transform radomeNode = nodes.TryGetValue("BS_X76_Fuselage_Radome", out Transform rv) && rv != null ? rv : null;

        // Wire TargetDetector.scanner and .part without reparenting detector.transform, since donor Radar sits on the nose AeroPart.
        foreach (TargetDetector detector in aircraft.GetComponentsInChildren<TargetDetector>(true))
        {
            if (detector == null) continue;
            bool isRadar = detector is Radar;
            UnitPart owner = isRadar
                ? (nosePart != null ? nosePart : (centerPart != null ? centerPart : null))
                : (cockpitPart != null ? cockpitPart : (centerPart != null ? centerPart : null));
            Transform mountParent = owner != null ? owner.transform : aircraft.transform;
            Vector3 mountPos = isRadar
                ? (radomeNode != null ? radomeNode.position : aircraft.transform.TransformPoint(new Vector3(0f, -0.22f, 5.68f)))
                : (turretPitch != null ? turretPitch.position : (scannerNode != null ? scannerNode.position : (camNode != null ? camNode.position : mountParent.position)));
            var mount = new GameObject(isRadar ? "X76RadarMount" : "X76VisionMount");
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
            var fwdMount = new GameObject("X76CamForward");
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
            if (!hasAny)
            {
                result = new Bounds(c, ext * 2f);
                hasAny = true;
            }
            else
            {
                result.Encapsulate(c - ext);
                result.Encapsulate(c + ext);
            }
        }
        return result;
    }

    private static UnitPart FindUnitPart(Aircraft aircraft, string partName)
    {
        if (aircraft == null) return null;
        foreach (UnitPart part in aircraft.GetComponentsInChildren<UnitPart>(true))
        {
            if (part != null && part.name == partName) return part;
        }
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

internal sealed class X76Damage : MonoBehaviour
{
    [SerializeField] private UnitPart wingtipL;
    [SerializeField] private UnitPart wingtipR;
    [SerializeField] private UnitPart tailPart;
    [SerializeField] private UnitPart radomePart;
    [SerializeField] private Transform radarDish;
    private float healthL = 1f;
    private float healthR = 1f;

    internal bool TailLost { get; private set; }
    internal bool RadomeLost { get; private set; }
    internal float RotorThrustCapacity => 0.5f * (healthL + healthR);
    internal float HoverStability => healthL > 0.05f && healthR > 0.05f ? 1f : 0.35f;

    internal bool IsRotorDetached(int side)
    {
        UnitPart p = side == 0 ? wingtipL : wingtipR;
        return p == null || p.IsDetached();
    }

    internal float RotorHealth(int side) => side == 0 ? healthL : healthR;

    internal void Configure(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        if (aircraft == null) return;
        foreach (UnitPart part in aircraft.GetComponentsInChildren<UnitPart>(true))
        {
            if (part == null) continue;
            if (part.name == "wingtip_L") wingtipL = part;
            else if (part.name == "wingtip_R") wingtipR = part;
            else if (part.name == "nozzle_main") tailPart = part;
            else if (part.name == "cockpit_R") radomePart = part;
        }
        if (nodes != null && nodes.TryGetValue("Int_RadarDish", out Transform dish))
            radarDish = dish;
    }

    private void Awake()
    {
        if (wingtipL == null || wingtipR == null || tailPart == null || radomePart == null)
        {
            foreach (UnitPart part in GetComponentsInChildren<UnitPart>(true))
            {
                if (part == null) continue;
                if (part.name == "wingtip_L") wingtipL = part;
                else if (part.name == "wingtip_R") wingtipR = part;
                else if (part.name == "nozzle_main") tailPart = part;
                else if (part.name == "cockpit_R") radomePart = part;
            }
        }
        if (radarDish == null)
        {
            foreach (Transform t in GetComponentsInChildren<Transform>(true))
            {
                if (t != null && t.name == "Int_RadarDish") { radarDish = t; break; }
            }
        }
        if (radarDish != null)
        {
            radarDish.SetPositionAndRotation(
                transform.TransformPoint(new Vector3(0f, -0.22f, 5.68f)),
                transform.rotation);
            radarDish.localScale = Vector3.one;
            X76Damage.SetLayerRecursively(radarDish.gameObject, 0);
            foreach (Renderer r in radarDish.GetComponentsInChildren<Renderer>(true))
            {
                if (r != null)
                {
                    r.enabled = true;
                    r.forceRenderingOff = false;
                }
            }
        }
    }

    internal static void SetLayerRecursively(GameObject go, int layer)
    {
        if (go == null) return;
        foreach (Transform t in go.GetComponentsInChildren<Transform>(true))
        {
            if (t != null) t.gameObject.layer = layer;
        }
    }

    private void FixedUpdate()
    {
        healthL = PartRatio(wingtipL);
        healthR = PartRatio(wingtipR);
        TailLost = tailPart == null || tailPart.IsDetached();
        bool radomeGone = radomePart == null || radomePart.IsDetached();
        if (radomeGone && !RadomeLost)
        {
            RadomeLost = true;
            if (radarDish != null && !radarDish.gameObject.activeSelf)
                radarDish.gameObject.SetActive(true);
        }
    }

    private static float PartRatio(UnitPart part)
    {
        if (part == null || part.IsDetached()) return 0f;
        return Mathf.Clamp01(part.hitPoints / 100f);
    }
}

internal sealed class X76CollisionFilter : MonoBehaviour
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
        if (colliders == null || colliders.Length < 2)
            colliders = GetComponentsInChildren<Collider>(true);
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

internal static class X76Hangars
{
    internal static void Include(Hangar hangar)
    {
        if (hangar == null || X76Template.Definition == null || !MissionProfile.AllowsModule(X76Template.Subsystem))
            return;
        AircraftDefinition[] available = hangar.availableAircraft;
        if (available == null || Array.IndexOf(available, X76Template.Definition) >= 0) return;
        if (!Array.Exists(available, d => d != null && d.jsonKey == X76Template.DonorKey)) return;

        var expanded = new AircraftDefinition[available.Length + 1];
        Array.Copy(available, expanded, available.Length);
        expanded[available.Length] = X76Template.Definition;
        hangar.availableAircraft = expanded;
    }

    internal static void MatchSupply(FactionHQ hq)
    {
        if (hq == null || X76Template.Definition == null || !MissionProfile.AllowsModule(X76Template.Subsystem))
            return;
        if (hq.restrictedAircraft != null &&
            (hq.restrictedAircraft.Contains(X76Template.Key) || hq.restrictedAircraft.Contains(X76Template.DonorKey)))
            return;

        if (Encyclopedia.Lookup.TryGetValue(X76Template.DonorKey, out UnitDefinition donor) &&
            donor != null &&
            hq.GetUnitSupply(donor) > 0 &&
            hq.GetUnitSupply(X76Template.Definition) <= 0)
        {
            hq.AddSupplyUnit(X76Template.Definition, hq.GetUnitSupply(donor));
        }
    }
}

internal sealed class X76Control : MonoBehaviour, ISceneService
{
    private static X76Control instance;
    private Aircraft trackedAircraft;
    private X76Propulsion propulsion;
    private X76RescueAndRampOps ops;

    internal bool Active => trackedAircraft != null && !trackedAircraft.disabled && propulsion != null;

    internal byte RequestMode => propulsion != null ? (byte)propulsion.RequestMode : (byte)0;
    internal byte Phase => propulsion != null ? (byte)propulsion.Phase : (byte)0;
    internal string PhaseText => propulsion != null ? X76Propulsion.PhaseLabel(propulsion.Phase) : string.Empty;
    internal bool HoistDeployed => ops != null && ops.HoistDeployed;
    internal string HoistBlock => ops != null ? ops.HoistBlockedReason : null;
    internal bool RampOpen => ops != null && ops.RampOpen;
    internal string RampBlock => ops != null ? ops.RampBlockedReason : null;

    internal static void Say(string text, float seconds = 4f)
    {
        if (string.IsNullOrEmpty(text)) return;
        Debug.Log("[X76] " + text);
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
    }

    private void Update()
    {
        Aircraft local = SceneSingleton<CombatHUD>.i != null ? SceneSingleton<CombatHUD>.i.aircraft : null;
        if (local == null || local.disabled || local.definition == null || local.definition.jsonKey != X76Template.Key)
        {
            trackedAircraft = null;
            propulsion = null;
            ops = null;
            return;
        }
        if (local != trackedAircraft)
        {
            trackedAircraft = local;
            propulsion = local.GetComponent<X76Propulsion>();
            ops = local.GetComponent<X76RescueAndRampOps>();
        }
    }

    internal void SetMode(byte modeIndex)
    {
        if (propulsion == null || modeIndex > (byte)X76FlightRequestMode.JetCruise) return;
        propulsion.SetRequestMode((X76FlightRequestMode)modeIndex);
    }

    internal void ToggleHoist()
    {
        if (ops == null) return;
        ops.RequestToggleHoist();
    }

    internal void ToggleRamp()
    {
        if (ops == null) return;
        ops.RequestToggleRamp();
    }
}
