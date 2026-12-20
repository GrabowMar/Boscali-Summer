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

internal static class Rh68Template
{
    internal const string Key = Rh68Specs.JsonKey;
    internal const string Code = Rh68Specs.Code;
    internal const string UnitName = Rh68Specs.UnitName;
    internal const string DonorKey = Rh68Specs.DonorKey;
    internal const string Subsystem = Rh68Specs.Subsystem;
    internal const int PrefabHash = Rh68Specs.PrefabHash;

    internal const float EmptyMass = Rh68Specs.OewMannedKg;
    internal const float FuelCapacity = Rh68Specs.FuelCapacityKg;
    internal const float HoverMaxThrust = Rh68Specs.HoverMaxThrustN;
    internal const float DashSpeedMetersPerSec = Rh68Specs.MaxDashSpeedMs;
    internal const float SpawnOffsetY = Rh68Specs.SpawnOffsetY;

    private static GameObject prefabHolder;
    private static NetworkManagerNuclearOption registeredManager;
    private static Encyclopedia catalogue;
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
        Rh68WeaponStores.Unlist(encyclopedia);
    }

    internal static void Register(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null || !MissionProfile.AllowsModule(Subsystem)) return;
        if (!Rh68Visuals.HasBundlePrefab) return;
        if (!Encyclopedia.Lookup.TryGetValue(DonorKey, out UnitDefinition donorDef) || !(donorDef is AircraftDefinition donor))
            return;

        if (!registered || Definition == null || Definition.unitPrefab == null)
        {
            Build(encyclopedia, donor);
            registered = Definition != null;
        }
        if (Definition == null) return;
        catalogue = encyclopedia;

        Rh68WeaponStores.RegisterInEncyclopedia(encyclopedia);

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

        Debug.Log("[RH68] Registered " + Definition.unitName + " (" + Key + ") from donor " + DonorKey + ".");
    }

    internal static void Reset()
    {
        registered = false;
        if (Definition != null)
        {
            Encyclopedia.Lookup.Remove(Key);
            if (catalogue != null)
            {
                catalogue.aircraft.Remove(Definition);
                catalogue.aircraftAndVehiclesCache = null;
                Unindex(catalogue, Definition);
            }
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
        Rh68WeaponStores.Reset(catalogue);
        catalogue = null;
        Rh68Propulsion.ResetStatic();
        Rh68Visuals.Release();
    }

    // Null the slot instead of shifting the list, so later definitions keep their network index.
    internal static void Unindex(Encyclopedia encyclopedia, INetworkDefinition definition)
    {
        int index = encyclopedia.IndexLookup.IndexOf(definition);
        if (index < 0) return;
        if (index == encyclopedia.IndexLookup.Count - 1) encyclopedia.IndexLookup.RemoveAt(index);
        else encyclopedia.IndexLookup[index] = null;
        definition.LookupIndex = null;
    }

    private static void Build(Encyclopedia encyclopedia, AircraftDefinition donor)
    {
        if (prefabHolder == null)
        {
            prefabHolder = new GameObject("Rh68PrefabHolder");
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
        def.bogeyName = "Stealth Attack Tiltrotor";
        def.description =
            "Series hybrid-electric Shuriken-class stealth attack & armed-reconnaissance tiltrotor (1 crew / optionally-manned CCA lead). " +
            "Windowless FSS-RAM armored XVS-4K panoramic cockpit with 6-plate segmented mecha-iris entry canopy, 2,200 kW buried " +
            "turbogenerator + 205 kWh high-C EV stealth battery (silent EV sprint & TG-out limp-home) feeding a copper-amber oval IR diffuser, " +
            "variable-RPM OSTR 3-blade folding proprotors (307 kt dash), 4 concealed internal weapon zones (180°-retractable 30 mm AP / 20 mm " +
            "rotary chin cannon, twin dual-rail 88° gull-flap flank bays, 98° drop-trapeze ventral bay, 12-cell dorsal-nose micro-VLS) plus " +
            "4 optional swept-anhedral Shuriken stub-wing stations for Beast Mode overkill, dorsal QCL DIRCM, and 30 m NOE terrain following.";
        def.radarSize = Rh68StealthSuiteState.RcsCleanCruise;
        def.armorTier = Rh68Specs.ArmorTier;
        def.value = Rh68Specs.ValueCredits;
        def.manpower = Rh68Specs.Manpower;
        def.width = Rh68Specs.WidthTurningM;
        def.height = Rh68Specs.HeightVtailM;
        def.length = Rh68Specs.LengthHullM;
        def.restRotation = Vector3.zero;
        def.spawnOffset = new Vector3(0f, SpawnOffsetY, 0f);
        def.unitPrefab = prefab;

        if (def.aircraftInfo != null)
        {
            def.aircraftInfo.emptyWeight = EmptyMass;
            def.aircraftInfo.maxWeight = Rh68Specs.MaxStoMassKg;
            def.aircraftInfo.maxSpeed = DashSpeedMetersPerSec * 3.6f;
            def.aircraftInfo.stallSpeed = 0f;
            def.aircraftInfo.maneuverability = Rh68Specs.Maneuverability;
        }

        AircraftParameters parameters = Object.Instantiate(donor.aircraftParameters);
        parameters.name = Key + "_Parameters";
        parameters.aircraftName = UnitName;
        parameters.maxSpeed = DashSpeedMetersPerSec;
        parameters.aircraftGLimit = Rh68Specs.AircraftGLimit;
        parameters.takeoffDistance = 0f;
        parameters.takeoffSpeed = 0f;
        parameters.verticalLanding = true;
        parameters.cornerSpeed = 88f;
        parameters.turningRadius = 240f;
        parameters.approachSpeed = 38f;
        parameters.landingSpeed = 24f;
        parameters.shortLandingSpeed = 16f;
        parameters.minimumRadarAlt = 30f;
        parameters.cruiseThrottle = 0.74f;
        parameters.hoverTiltFactor = 0.65f;
        parameters.airfoils = donor.aircraftParameters != null ? donor.aircraftParameters.airfoils : null;
        ConfigureLiveries(parameters, donor.aircraftParameters);
        def.aircraftParameters = parameters;

        Aircraft aircraft = prefab.GetComponent<Aircraft>();
        ((Unit)aircraft).definition = def;
        Definition = def;

        Dictionary<string, Transform> nodes = Rh68Visuals.InstallModel(aircraft);
        AeroPart rootAero = RefitAirframe(aircraft, nodes);
        (Transform rotorNozzleL, Transform rotorNozzleR) = RefitPropulsion(aircraft, rootAero, parameters, nodes);
        float gearDrop = RefitGear(aircraft, nodes);
        if (gearDrop > 1.5f && gearDrop < 4.5f)
            def.spawnOffset = new Vector3(0f, gearDrop + 0.03f, 0f);
        RefitSensors(aircraft, nodes);

        Rh68WeaponStores.EnsureBuilt(encyclopedia, prefabHolder.transform, nodes);
        Rh68WeaponStores.Refit(aircraft, parameters, nodes, encyclopedia.weaponMounts != null ? encyclopedia.weaponMounts : new List<WeaponMount>());
        Rh68Lights.Refit(aircraft, nodes);
        Rh68Cockpit.Refit(aircraft, parameters, nodes);
        // Scorch ownership follows the final part hierarchy, so assign materials after every refit re-parents art.
        Rh68Materials.Refit(aircraft, nodes);

        float totalMass = 0f;
        foreach (UnitPart part in prefab.GetComponentsInChildren<UnitPart>(true))
            if (part != null) totalMass += part.mass;
        if (totalMass > 1000f) def.mass = totalMass;

        Rh68Damage damage = prefab.AddComponent<Rh68Damage>();
        damage.Configure(aircraft, nodes);

        UnitPart nosePart = FindUnitPart(aircraft, "nose");
        Rh68WeaponBays bays = prefab.AddComponent<Rh68WeaponBays>();
        bays.Configure(rootAero, nosePart != null ? nosePart : rootAero, nodes);

        Rh68StealthSystems stealth = prefab.AddComponent<Rh68StealthSystems>();
        stealth.Configure(aircraft, nodes);

        Rh68Propulsion propulsion = prefab.AddComponent<Rh68Propulsion>();
        nodes.TryGetValue("Nozzle_Exhaust", out Transform dorsalExhaust);
        propulsion.BindNozzles(rotorNozzleL, rotorNozzleR, dorsalExhaust);

        Rh68Animator animator = prefab.AddComponent<Rh68Animator>();
        animator.Configure(nodes);

        AirframeEffects.ShowDonorParticles(aircraft);
        AirframeEffects.RehomeVapour(aircraft, "wingVapor_L", "wing1_L", new Vector3(0.5f, 1f, 0.5f));
        AirframeEffects.RehomeVapour(aircraft, "wingVapor_R", "wing1_R", new Vector3(0.5f, 1f, 0.5f));
        foreach (AeroPart part in aircraft.GetComponentsInChildren<AeroPart>(true))
            if (part != null && part.gameObject != aircraft.gameObject) AirframeBreakSound.Bind(part);
        AirframeHitboxes.Wire(aircraft);
        prefab.AddComponent<SkylarkCollisionFilter>().Configure(aircraft);
    }

    private static void ConfigureLiveries(AircraftParameters parameters, AircraftParameters donor)
    {
        if (parameters == null) return;
        Faction pala = null;
        Faction bdf = null;
        foreach (Faction faction in Resources.FindObjectsOfTypeAll<Faction>())
        {
            if (faction == null || string.IsNullOrEmpty(faction.factionName)) continue;
            if (faction.factionName.IndexOf("PALA", StringComparison.OrdinalIgnoreCase) >= 0 ||
                faction.factionName.IndexOf("Primeva", StringComparison.OrdinalIgnoreCase) >= 0) pala = faction;
            else if (faction.factionName.IndexOf("BDF", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     faction.factionName.IndexOf("Boscali", StringComparison.OrdinalIgnoreCase) >= 0) bdf = faction;
        }

        AssetReferenceLiveryData baseRef = donor != null && donor.liveries != null && donor.liveries.Count > 0
            ? donor.liveries[0].assetReference
            : default;

        parameters.liveries = new List<AircraftParameters.Livery>
        {
            new AircraftParameters.Livery { name = "Columbian Night Slate", faction = null, assetReference = baseRef },
            new AircraftParameters.Livery { name = "BDF Maritime Ghost Hex", faction = bdf, assetReference = baseRef },
            new AircraftParameters.Livery { name = "PALA Matte Obsidian", faction = pala, assetReference = baseRef },
            new AircraftParameters.Livery { name = "PALA Sere Desert Splinter", faction = pala, assetReference = baseRef },
            new AircraftParameters.Livery { name = "Halyard Two-Tone Ghost & Charcoal", faction = null, assetReference = baseRef },
        };
    }

    private static AeroPart RefitAirframe(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        var partByDonorName = new Dictionary<string, AeroPart>(StringComparer.Ordinal);
        foreach (AeroPart p in aircraft.GetComponentsInChildren<AeroPart>(true))
        {
            if (p != null && !partByDonorName.ContainsKey(p.name))
                partByDonorName.Add(p.name, p);
        }

        AeroPart rootAero = aircraft.GetComponent<AeroPart>();
        if (rootAero == null && partByDonorName.TryGetValue("fuselage_R", out AeroPart fallbackRoot))
            rootAero = fallbackRoot;
        if (rootAero == null)
            throw new InvalidOperationException("Donor VTOLTrainer1 is missing root AeroPart.");

        foreach (AeroPart p in partByDonorName.Values)
        {
            if (p != null && p != rootAero)
                p.transform.SetParent(rootAero.transform, true);
        }

        // Center fuselage carries the armored 650 kg battery spine, wingbox, and internal weapon bays.
        rootAero.criticalPart = true;
        rootAero.structuralThreshold = 0f;
        rootAero.integrityThreshold = -50f;
        rootAero.centerOfLift = Vector3.zero;
        rootAero.airflowChanneling = 0f;
        Toughen(rootAero, 1.30f);
        rootAero.SetWingArea(1.40f);
        rootAero.dragArea = 0.28f;
        rootAero.mass = 2050f;
        rootAero.Joints = Array.Empty<PartJoint>();
        if (nodes.TryGetValue("BS_RH68_Fuselage_Center", out Transform centerVis) && centerVis != null)
        {
            centerVis.SetParent(rootAero.transform, true);
            rootAero.liftNormal = CreateAlignedLiftNormal(rootAero, aircraft.transform.rotation);
            AttachCollidersAndLods(rootAero, centerVis, nodes);
        }
        else
        {
            rootAero.liftNormal = CreateAlignedLiftNormal(rootAero, aircraft.transform.rotation);
        }

        // Selective toughening only on armored XVS crew tub (1.6x), center core (1.3x), TG bay (1.3x), and HV wingbox (1.2x).
        (string donorName, string parentDonor, string nodeName, float toughness, float wingArea, float dragArea, float mass, float breakForce)[] bindings =
        {
            ("cockpit_F", null, "BS_RH68_Fuselage_Cockpit", 160f, 0.25f, 0.11f, 540f, 750000f),
            ("nose", "cockpit_F", "BS_RH68_Fuselage_Nose", 100f, 0.10f, 0.07f, 260f, 550000f),
            ("cockpit_R", "nose", "BS_RH68_Radome", 55f, 0.04f, 0.04f, 55f, 220000f),
            ("nozzle_main", null, "BS_RH68_Fuselage_Tail", 130f, 0.40f, 0.13f, 650f, 720000f),
            ("vstab1", "nozzle_main", "BS_RH68_VTail_L", 90f, 1.15f, 0.045f, 65f, 500000f),
            ("vstab2", "nozzle_main", "BS_RH68_VTail_R", 90f, 1.15f, 0.045f, 65f, 500000f),
            ("rudder", "vstab1", "BS_RH68_Ruddervator_L", 55f, 1.60f, 0.015f, 18f, 320000f),
            ("elevator_L", "vstab2", "BS_RH68_Ruddervator_R", 55f, 1.60f, 0.015f, 18f, 320000f),
            ("wing1_L", null, "BS_RH68_Wing_L", 120f, 5.70f, 0.095f, 240f, 800000f),
            ("flap_L", "wing1_L", "BS_RH68_Flaperon_In_L", 55f, 0.55f, 0.015f, 18f, 320000f),
            ("aileron_L", "wing1_L", "BS_RH68_Flaperon_Out_L", 55f, 0.75f, 0.015f, 18f, 320000f),
            ("wingtip_L", "wing1_L", "BS_RH68_WingtipStub_L", 95f, 0.35f, 0.12f, 160f, 750000f),
            ("wing1_R", null, "BS_RH68_Wing_R", 120f, 5.70f, 0.095f, 240f, 800000f),
            ("flap_R", "wing1_R", "BS_RH68_Flaperon_In_R", 55f, 0.55f, 0.015f, 18f, 320000f),
            ("aileron_R", "wing1_R", "BS_RH68_Flaperon_Out_R", 55f, 0.75f, 0.015f, 18f, 320000f),
            ("wingtip_R", "wing1_R", "BS_RH68_WingtipStub_R", 95f, 0.35f, 0.12f, 160f, 750000f),
        };

        GameObject nacelleFire = CoinNacelleFire();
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
            if (part == null || visualRoot == null || part == rootAero) continue;
            part.transform.SetPositionAndRotation(visualRoot.position, aircraft.transform.rotation);
        }

        // Exact 40 deg V-tail aero frames (SkylarkAirframe convention: axis oriented so Cross(forward, axis).y > 0)
        float dihedralRad = 40f * Mathf.Deg2Rad;
        float cosD = Mathf.Cos(dihedralRad);
        float sinD = Mathf.Sin(dihedralRad);
        Vector3 vTailNormalL = (sinD * aircraft.transform.right + cosD * aircraft.transform.up).normalized;
        Vector3 vTailNormalR = (-sinD * aircraft.transform.right + cosD * aircraft.transform.up).normalized;
        Quaternion vTailFrameL = Quaternion.LookRotation(aircraft.transform.forward, vTailNormalL);
        Quaternion vTailFrameR = Quaternion.LookRotation(aircraft.transform.forward, vTailNormalR);

        for (int i = 0; i < bindings.Length; i++)
        {
            AeroPart part = resolvedParts[i];
            if (part == null) continue;
            (_, _, _, float toughness, float wingArea, float dragArea, float mass, float breakForce) = bindings[i];
            Transform visualRoot = resolvedVisuals[i];
            AeroPart parentPart = resolvedParents[i];

            Quaternion aeroFrame = part.name == "vstab1" || part.name == "rudder"
                ? vTailFrameL
                : (part.name == "vstab2" || part.name == "elevator_L" ? vTailFrameR : aircraft.transform.rotation);

            part.centerOfLift = Vector3.zero;
            part.airflowChanneling = 0f;

            ControlSurface surface = part.GetComponent<ControlSurface>();
            if (visualRoot != null)
            {
                if (IsMappedControlPart(part.name))
                {
                    if (surface == null) surface = part.gameObject.AddComponent<ControlSurface>();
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
                        Vector3 comLocal = nodes.TryGetValue("CenterOfMass", out Transform comNode) && comNode != null
                            ? aircraft.transform.InverseTransformPoint(comNode.position)
                            : new Vector3(0f, -0.784f, 0f);
                        // Place main wing CP slightly forward of CG to balance aft flaperons and trim level to 307 kt dash.
                        ln.position = aircraft.transform.TransformPoint(new Vector3(sideSign * 3.08f, comLocal.y, comLocal.z + 0.04f));
                        // +2.5 deg wing incidence per spec.json for level 307 kt dash trim.
                        ln.rotation = aeroFrame * Quaternion.Euler(-2.5f, 0f, 0f);
                    }
                    else if (part.name == "vstab1" || part.name == "vstab2")
                    {
                        // -1.5 deg tailplane decalage (gentle tail downforce) for positive static stability & level cruise trim.
                        ln.rotation = aeroFrame * Quaternion.Euler(1.5f, 0f, 0f);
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

            Toughen(part, toughness / 100f);
            part.SetWingArea(wingArea);
            part.dragArea = dragArea;
            part.mass = mass;
            bool cockpit = part.name == "cockpit_F";
            bool nacelle = part.name == "wingtip_L" || part.name == "wingtip_R";
            if (cockpit) part.criticalPart = true;
            part.structuralThreshold = cockpit ? 0f : 15f;
            part.integrityThreshold = -50f;
            if ((cockpit || nacelle || part.name == "wing1_L" || part.name == "wing1_R") && rootAero.impactDamage != null)
                part.impactDamage = new ImpactDamage { threshold = rootAero.impactDamage.threshold, multiplier = rootAero.impactDamage.multiplier };
            if (part.name == "nose" || part.name == "nozzle_main") part.streamlining = 0.28f;
            else if (part.name == "cockpit_R") part.streamlining = 0.14f;
            else if (nacelle) part.streamlining = 0.42f;
            if ((nacelle || part.name == "nozzle_main") && nacelleFire != null)
                part.damageEffects = new List<DamageEffect> { new DamageEffect { threshold = 35f, prefab = nacelleFire } };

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

        // Authored extra hitboxes & LODs: dorsal satcom dome, Shuriken lower stub wings, copper-amber oval diffuser, tilting nacelles.
        partByDonorName.TryGetValue("wingtip_L", out AeroPart wingtipL);
        partByDonorName.TryGetValue("wingtip_R", out AeroPart wingtipR);
        partByDonorName.TryGetValue("nozzle_main", out AeroPart tailAero);
        foreach ((string nodeName, AeroPart owner) in new[]
                 {
                     ("BS_RH68_SatcomDome", rootAero),
                     ("BS_RH68_StubWing_L", rootAero),
                     ("BS_RH68_StubWing_R", rootAero),
                     ("BS_RH68_TailOval", tailAero != null ? tailAero : rootAero),
                     ("BS_RH68_Nacelle_L", wingtipL),
                     ("BS_RH68_Nacelle_R", wingtipR),
                 })
        {
            if (owner != null && nodes.TryGetValue(nodeName, out Transform extraVisual) && extraVisual != null)
                AttachCollidersAndLods(owner, extraVisual, nodes);
        }

        if (nodes.TryGetValue("Int_RadarDish", out Transform radarDish) && radarDish != null)
        {
            Transform parent = nodes.TryGetValue("BS_RH68_Fuselage_Nose", out Transform noseVisual) && noseVisual != null
                ? noseVisual
                : (partByDonorName.TryGetValue("nose", out AeroPart nosePart) ? nosePart.transform : rootAero.transform);
            radarDish.SetParent(parent, true);
            Rh68Damage.SetLayerRecursively(radarDish.gameObject, 0);
        }

        foreach (ControlSurface stray in aircraft.GetComponentsInChildren<ControlSurface>(true))
        {
            if (stray == null) continue;
            AeroPart ownerPart = stray.GetComponent<AeroPart>();
            if (ownerPart == null || !boundDonors.Contains(ownerPart) || !IsMappedControlPart(ownerPart.name))
                Object.DestroyImmediate(stray);
        }

        // Donor VTOLTrainer1 airbrake is unused on RH-68 and throws NRE in FixedUpdate during preview/spawn transitions.
        foreach (Airbrake ab in aircraft.GetComponentsInChildren<Airbrake>(true))
            if (ab != null) Object.DestroyImmediate(ab);

        ControlsFilter filter = aircraft.GetComponentInChildren<ControlsFilter>(true);
        if (filter != null)
        {
            if (filter.flyByWire != null)
            {
                filter.flyByWire.gLimitPositive = Rh68Specs.AircraftGLimit;
                filter.flyByWire.cornerSpeed = 88f;
                filter.flyByWire.maxRollSpeed = 185f;
                filter.flyByWire.maxRollAngularVel = 2.8f;
                filter.flyByWire.rollTightness = 2.6f;
                filter.flyByWire.maxPitchAngularVel = 2.2f;
                filter.flyByWire.pFactorFast = 13f;
                filter.flyByWire.yawTightness = 1.9f;
            }
            if (filter.autoHover != null)
            {
                filter.autoHover.hoverBaseThrottle = 0.5f;
                filter.autoHover.customAxis1Position = 0f;
                filter.autoHover.customAxisSlowDown = 0f;
            }
        }
        global::Autopilot ap = aircraft.GetComponentInChildren<global::Autopilot>(true);
        if (ap != null && ap.hoverController != null)
            ap.hoverController.hoverThrottle = 0.72f;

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
            if (p != null && p != rootAero) p.centerOfMass = null;

        if (nodes.TryGetValue("CenterOfMass", out Transform com) && com != null)
        {
            com.SetParent(rootAero.transform, true);
            rootAero.centerOfMass = com;
            Rigidbody rb = rootAero.GetComponent<Rigidbody>();
            if (rb != null)
                rb.centerOfMass = rootAero.transform.InverseTransformPoint(com.position);
        }
        return rootAero;
    }

    private static Transform CreateAlignedLiftNormal(AeroPart part, Quaternion worldRot)
    {
        var go = new GameObject(part.name + "_LiftNormal");
        go.transform.SetParent(part.transform, false);
        go.transform.SetPositionAndRotation(part.transform.position, worldRot);
        return go.transform;
    }

    private static bool IsMappedControlPart(string donorName) =>
        donorName == "rudder" || donorName == "elevator_L" ||
        donorName == "aileron_L" || donorName == "aileron_R" ||
        donorName == "flap_L" || donorName == "flap_R";

    private static void ConfigureControlSurface(string donorName, ControlSurface surface)
    {
        surface.pitchRange = 0f;
        surface.rollRange = 0f;
        surface.yawRange = 0f;
        surface.brakeRange = 0f;
        surface.flap = false;
        surface.servoSpeed = 140f;
        switch (donorName)
        {
            case "rudder": // Left 40 deg V-tail ruddervator
                surface.pitchRange = -34f;
                surface.yawRange = 28f;
                surface.servoSpeed = 180f;
                break;
            case "elevator_L": // Right 40 deg V-tail ruddervator
                surface.pitchRange = -34f;
                surface.yawRange = -28f;
                surface.servoSpeed = 180f;
                break;
            case "aileron_L":
            case "aileron_R":
                surface.rollRange = donorName == "aileron_L" ? -24f : 24f;
                surface.servoSpeed = 200f;
                break;
            case "flap_L":
            case "flap_R":
                surface.flap = true;
                surface.pitchRange = 16f;
                surface.servoSpeed = 28f;
                break;
        }
    }

    private static void Toughen(UnitPart part, float factor)
    {
        ArmorProperties armor = part.armorProperties;
        if (armor == null) return;
        armor.pierceTolerance *= factor;
        armor.blastTolerance *= factor;
        armor.fireTolerance *= factor;
    }

    private static GameObject CoinNacelleFire()
    {
        if (!Encyclopedia.Lookup.TryGetValue("COIN", out UnitDefinition coin) || coin == null || coin.unitPrefab == null) return null;
        foreach (UnitPart part in coin.unitPrefab.GetComponentsInChildren<UnitPart>(true))
        {
            if (part == null || part.name != "nacelle_L" || part.damageEffects == null) continue;
            foreach (DamageEffect effect in part.damageEffects)
                if (effect != null && effect.prefab != null && effect.prefab.GetComponent<DamageParticles>() != null)
                    return effect.prefab;
        }
        return null;
    }

    private static void AttachCollidersAndLods(AeroPart part, Transform visualRoot, Dictionary<string, Transform> nodes)
    {
        if (part == null || visualRoot == null) return;
        Transform colliderNode = nodes.TryGetValue(visualRoot.name + "_Collider", out Transform colTf) ? colTf : null;
        Mesh colMesh = null;
        Mesh fallbackBoundsMesh = null;
        if (colliderNode != null && colliderNode.TryGetComponent(out MeshFilter colFilter) && colFilter != null && colFilter.sharedMesh != null)
        {
            if (colFilter.sharedMesh.isReadable) colMesh = colFilter.sharedMesh;
            else fallbackBoundsMesh = colFilter.sharedMesh;
        }
        if (colMesh == null && visualRoot.TryGetComponent(out MeshFilter visFilter) && visFilter != null && visFilter.sharedMesh != null)
        {
            if (visFilter.sharedMesh.isReadable) colMesh = visFilter.sharedMesh;
            else if (fallbackBoundsMesh == null) fallbackBoundsMesh = visFilter.sharedMesh;
        }

        if (colMesh != null && colMesh.isReadable && colMesh.vertexCount >= 4)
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
        else if (fallbackBoundsMesh != null && fallbackBoundsMesh.vertexCount >= 4)
        {
            // Non-readable mesh without a readable _Collider (e.g. BS_RH68_TailOval): attach a BoxCollider from bounds
            // so PhysX never logs CollisionMeshData bake errors while keeping a valid damage hitbox.
            GameObject colHost = colliderNode != null ? colliderNode.gameObject : new GameObject(visualRoot.name + "_Hitbox");
            if (colHost.transform.parent != visualRoot)
                colHost.transform.SetParent(visualRoot, false);
            colHost.layer = part.gameObject.layer;
            BoxCollider bc = colHost.GetComponent<BoxCollider>();
            if (bc == null) bc = colHost.AddComponent<BoxCollider>();
            Bounds b = fallbackBoundsMesh.bounds;
            bc.center = b.center;
            bc.size = new Vector3(Mathf.Max(0.05f, b.size.x), Mathf.Max(0.05f, b.size.y), Mathf.Max(0.05f, b.size.z));
            bc.enabled = true;
        }

        if (nodes.TryGetValue(visualRoot.name + "_LOD", out Transform lodTf) && lodTf != null &&
            lodTf.TryGetComponent(out Renderer lodRen) && lodRen != null &&
            visualRoot.TryGetComponent(out Renderer mainRen) && mainRen != null)
        {
            LODGroup group = visualRoot.GetComponent<LODGroup>();
            if (group == null) group = visualRoot.gameObject.AddComponent<LODGroup>();
            lodRen.enabled = true;
            lodRen.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            group.SetLODs(new[]
            {
                new LOD(0.05f, new[] { mainRen }),
                new LOD(0.001f, new[] { lodRen }),
            });
            group.RecalculateBounds();
            group.size = Definition != null ? Definition.length : 11.8f;
        }
    }

    private static (Transform rotorL, Transform rotorR) RefitPropulsion(
        Aircraft aircraft, AeroPart rootAero, AircraftParameters parameters, Dictionary<string, Transform> nodes)
    {
        foreach (ReactionControlSystem rcs in aircraft.GetComponentsInChildren<ReactionControlSystem>(true))
            if (rcs != null) Object.DestroyImmediate(rcs);

        UnitPart nacPartL = FindUnitPart(aircraft, "wingtip_L");
        if (nacPartL == null) nacPartL = rootAero;
        UnitPart nacPartR = FindUnitPart(aircraft, "wingtip_R");
        if (nacPartR == null) nacPartR = rootAero;
        UnitPart tgPart = FindUnitPart(aircraft, "nozzle_main");

        var crit = new List<Turbofan.CriticalPart>(4);
        if (rootAero != null) crit.Add(new Turbofan.CriticalPart { part = rootAero, threshold = 75f, weight = 0.45f });
        if (tgPart != null && tgPart != rootAero) crit.Add(new Turbofan.CriticalPart { part = tgPart, threshold = 40f, weight = 0.25f });
        if (nacPartL != null && nacPartL != rootAero) crit.Add(new Turbofan.CriticalPart { part = nacPartL, threshold = 45f, weight = 0.30f });
        if (nacPartR != null && nacPartR != rootAero) crit.Add(new Turbofan.CriticalPart { part = nacPartR, threshold = 45f, weight = 0.30f });

        foreach (Turbofan engine in aircraft.GetComponentsInChildren<Turbofan>(true))
        {
            if (engine == null) continue;
            engine.nozzles = Array.Empty<JetNozzle>();
            engine.vectoringTransforms = Array.Empty<Transform>();
            if (crit.Count > 0) engine.criticalParts = crit.ToArray();
            engine.staticThrust = HoverMaxThrust;
            // Real 2,200 kW TG SFC (0.235 kg/kW*h -> 0.144 kg/s peak -> ~2.1 h JP-8 endurance on 1,100 kg)
            engine.fuelConsumptionMin = 0.032f;
            engine.fuelConsumptionMax = 0.145f;
            engine.startupRate = Mathf.Max(engine.startupRate, engine.minRPM);
            engine.spoolRate = 2.6f * Mathf.Max(1100f, engine.maxRPM - engine.minRPM);
        }

        Transform rotorNozzleL = null, rotorNozzleR = null;
        DuctedThrustSystem duct = aircraft.GetComponent<DuctedThrustSystem>();
        if (duct != null)
        {
            duct.intakeDoors = Array.Empty<DuctedThrustSystem.IntakeDoor>();
            duct.swivelLimit = 90f;
            duct.minSpeedForForward = 38f;
            duct.angle = 90f;
            duct.mode = DuctedThrustSystem.DuctedThrustMode.Manual;
            // OSTR variable-RPM proprotor thrust curve: strong VTO margin tapering naturally to 307 kt (158 m/s) dash
            duct.thrustAtAirspeed = new AnimationCurve(
                new Keyframe(0f, HoverMaxThrust),
                new Keyframe(65f, HoverMaxThrust * 0.90f),
                new Keyframe(130f, HoverMaxThrust * 0.68f),
                new Keyframe(158f, HoverMaxThrust * 0.36f),
                new Keyframe(180f, 0f));

            JetNozzle[] existing = duct.nozzles;
            JetNozzle template = existing != null && existing.Length > 0 ? existing[0] : null;
            duct.swivelTransforms = Array.Empty<DuctedThrustSystem.SwivelTransform>();
            if (template != null)
            {
                Vector3 comWorld = nodes.TryGetValue("CenterOfMass", out Transform comTf) && comTf != null
                    ? comTf.position
                    : aircraft.transform.position;
                var nozzleList = new List<JetNozzle>(2);
                // Parent thrust nozzles directly to NON-ROTATING wingtip trunnions (never under tilting nacelles!)
                JetNozzle rL = BuildNozzle(aircraft, template, nacPartL, nodes, "thrust_direction_L", "Rh68RotorNozzle_L", comWorld);
                JetNozzle rR = BuildNozzle(aircraft, template, nacPartR, nodes, "thrust_direction_R", "Rh68RotorNozzle_R", comWorld);
                if (rL != null) { rotorNozzleL = rL.transform; nozzleList.Add(rL); }
                if (rR != null) { rotorNozzleR = rR.transform; nozzleList.Add(rR); }
                if (nozzleList.Count > 0) duct.nozzles = nozzleList.ToArray();
                aircraft.nozzles = duct.nozzles;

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

        if (parameters != null) parameters.maxSpeed = DashSpeedMetersPerSec;
        return (rotorNozzleL, rotorNozzleR);
    }

    private static JetNozzle BuildNozzle(
        Aircraft aircraft, JetNozzle template, UnitPart ownerPart, Dictionary<string, Transform> nodes,
        string anchorKey, string name, Vector3 comWorld)
    {
        if (!nodes.TryGetValue(anchorKey, out Transform anchor) || anchor == null) return null;
        Transform parentTf = ownerPart != null ? ownerPart.transform : aircraft.transform;

        GameObject go = Object.Instantiate(template.gameObject, parentTf, false);
        go.name = name;
        Vector3 localAc = aircraft.transform.InverseTransformPoint(anchor.position);
        Vector3 comAc = aircraft.transform.InverseTransformPoint(comWorld);
        // Align thrust vector vertically (Y) and longitudinally (Z) with CG for zero pitch trim offset across tilt angles!
        localAc.y = comAc.y;
        localAc.z = comAc.z;
        go.transform.SetPositionAndRotation(
            aircraft.transform.TransformPoint(localAc),
            aircraft.transform.rotation * Quaternion.AngleAxis(-90f, Vector3.right));

        foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
            if (r != null) r.enabled = false;

        JetNozzle nozzle = go.GetComponent<JetNozzle>();
        if (nozzle != null)
        {
            if (ownerPart != null) nozzle.part = ownerPart;
            nozzle.enabled = true;
            nozzle.thrustProportion = 0.5f;
            nozzle.pitchThrust = 0f;
            nozzle.rollThrust = 0f;
            nozzle.thrustTransform = go.transform;
            nozzle.vectorTransforms = Array.Empty<Transform>();
            nozzle.afterburners = Array.Empty<JetNozzle.Afterburner>();
            nozzle.engine = null;
        }
        return nozzle;
    }

    private static float RefitGear(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        AeroPart rootAero = aircraft.GetComponent<AeroPart>();
        AeroPart noseAero = FindUnitPart(aircraft, "nose") as AeroPart;
        if (noseAero == null) noseAero = rootAero;
        AeroPart tailAero = FindUnitPart(aircraft, "nozzle_main") as AeroPart;
        if (tailAero == null) tailAero = rootAero;

        LandingGear[] gears = aircraft.GetComponentsInChildren<LandingGear>(true);
        LandingGear gearF = null, gearL = null, gearR = null;
        for (int i = 0; i < gears.Length; i++)
        {
            LandingGear g = gears[i];
            if (g == null) continue;
            if (g.steering || g.name.Contains("_F_")) gearF = g;
            else if (g.name.Contains("_L_")) gearL = g;
            else if (g.name.Contains("_R_")) gearR = g;
            else if (aircraft.transform.InverseTransformPoint(g.transform.position).x < 0f && gearL == null) gearL = g;
            else if (gearR == null) gearR = g;
            else if (gearL == null) gearL = g;
        }

        float lowest = 0f;
        // Exact inverse of Blender open-baked door angles converted into Unity's LH +Z frame.
        lowest = Mathf.Min(lowest, RebindGear(aircraft, gearF, noseAero, nodes, 0, "Front",
            new[] { ("LG_Front_Door_L", 86f), ("LG_Front_Door_R", -86f) }));
        lowest = Mathf.Min(lowest, RebindGear(aircraft, gearL, tailAero, nodes, -1, "Left",
            new[] { ("LG_Left_Door", 82f) }));
        lowest = Mathf.Min(lowest, RebindGear(aircraft, gearR, tailAero, nodes, 1, "Right",
            new[] { ("LG_Right_Door", -82f) }));
        return -lowest;
    }

    private static float RebindGear(
        Aircraft aircraft, LandingGear gear, AeroPart ownerPart, Dictionary<string, Transform> nodes,
        int sideSign, string tag, (string name, float closedDegZ)[] doorSpecs)
    {
        if (gear == null) return 0f;
        bool nose = sideSign == 0;
        Transform ownerTf = ownerPart != null ? ownerPart.transform : aircraft.transform;
        if (!nodes.TryGetValue("LG_" + tag + "_Strut", out Transform strut) || strut == null ||
            !nodes.TryGetValue("LG_" + tag + "_Wheel", out Transform wheelNode) || wheelNode == null)
            throw new InvalidOperationException("Missing RH-68 landing gear mesh for " + tag);

        foreach (Collider oldCol in gear.GetComponentsInChildren<Collider>(true))
            if (oldCol != null) Object.DestroyImmediate(oldCol);
        foreach (Renderer oldRen in gear.GetComponentsInChildren<Renderer>(true))
            if (oldRen != null) oldRen.enabled = false;

        Vector3 wheelPos = wheelNode.position;
        // Dynamically read actual wheel radius & bogie width from mesh bounds so 1.00x single-wheel AND 1.12x Shuriken
        // twin-wheel bogies sit 100% planted on tarmac with zero floating or sinking.
        float radius = nose ? 0.2408f : 0.3024f;
        float bogieWidth = nose ? 0.34f : 0.32f;
        if (wheelNode.TryGetComponent(out MeshFilter wf) && wf != null && wf.sharedMesh != null)
        {
            Bounds wb = wf.sharedMesh.bounds;
            float measuredR = Mathf.Max(wb.extents.y, wb.extents.z);
            if (measuredR > 0.14f && measuredR < 0.42f) radius = measuredR;
            float measuredW = wb.size.x;
            if (measuredW > 0.14f && measuredW < 0.60f) bogieWidth = measuredW;
        }
        const float travel = Rh68Specs.GearSuspensionTravelM;

        var mount = new GameObject("Rh68GearMount_" + tag) { layer = ownerTf.gameObject.layer }.transform;
        mount.SetParent(ownerTf, false);
        // Nose folds straight aft (+92 deg around +X); wide-splayed main struts fold INWARD & AFT on a 42 deg skew trunnion
        // so wheels swing completely inside GearWell_L/R instead of sticking outside the lower hull flank.
        mount.SetPositionAndRotation(strut.position, aircraft.transform.rotation *
            (nose ? Quaternion.identity : Quaternion.Euler(0f, sideSign * 42f, 0f)));
        var hingeGo = new GameObject("Rh68GearHinge_" + tag) { layer = ownerTf.gameObject.layer };
        Transform hinge = hingeGo.transform;
        hinge.SetParent(mount, false);

        gear.transform.SetParent(hinge, false);
        gear.transform.localScale = Vector3.one;
        gear.transform.SetPositionAndRotation(hinge.position, aircraft.transform.rotation);

        var stopGo = new GameObject("Rh68BumpStop_" + tag) { layer = ownerTf.gameObject.layer };
        Transform stop = stopGo.transform;
        stop.SetParent(hinge, false);
        stop.SetPositionAndRotation(wheelPos + aircraft.transform.up * (travel - radius), aircraft.transform.rotation);

        var unsprungGo = new GameObject("Rh68Unsprung_" + tag) { layer = ownerTf.gameObject.layer };
        Transform unsprung = unsprungGo.transform;
        unsprung.SetParent(hinge, false);
        unsprung.SetPositionAndRotation(wheelPos, aircraft.transform.rotation);

        var axleGo = new GameObject("Rh68Axle_" + tag) { layer = ownerTf.gameObject.layer };
        Transform axle = axleGo.transform;
        axle.SetParent(unsprung, false);
        axle.SetPositionAndRotation(wheelPos, aircraft.transform.rotation);

        var spinGo = new GameObject("Rh68WheelSpin_" + tag) { layer = ownerTf.gameObject.layer };
        Transform spin = spinGo.transform;
        spin.SetParent(axle, false);
        spin.SetPositionAndRotation(wheelPos, aircraft.transform.rotation);

        strut.SetParent(hinge, true);
        wheelNode.SetParent(spin, true);
        if (nodes.TryGetValue("LG_" + tag + "_Piston", out Transform piston) && piston != null)
            piston.SetParent(unsprung, true);

        BoxCollider breakCol = unsprungGo.AddComponent<BoxCollider>();
        breakCol.size = new Vector3(bogieWidth, radius * 2f, radius * 2f);
        breakCol.enabled = false;

        if (ownerPart != null) gear.attachedPart = ownerPart;
        gear.gearHinge = hinge;
        gear.bumpStop = stopGo;
        gear.castPoint = stop;
        gear.unsprung = unsprungGo;
        gear.axle = axle;
        gear.wheels = new[] { spin };
        gear.wheelRadius = radius;
        gear.suspensionTravel = travel;
        gear.springRate = nose ? Rh68Specs.GearNoseSpringRate : Rh68Specs.GearMainSpringRate;
        gear.dampingRate = nose ? Rh68Specs.GearNoseDampingRate : Rh68Specs.GearMainDampingRate;
        gear.maxCompression = travel * Rh68Specs.GearMaxCompressionRatio;
        gear.gearCollider = breakCol;
        gear.steering = nose;
        gear.braked = !nose;
        gear.differentialBrakeFactor = sideSign;
        gear.steeringSpeed = nose ? 90f : 0f;
        gear.steeringLock = nose ? Rh68GearRig.MaxSteerDeg : 0f;
        gear.hingeFoldMotion = nose ? Vector3.zero : Vector3.up * 0.12f;
        gear.foldDegrees = nose ? 92f : 122f;
        gear.foldSpeed = gear.foldDegrees / 0.85f;
        gear.strutRotationTransform = axle;
        gear.strutRotation = sideSign * 90f;
        gear.extendedDrag = gear.attachedPart.dragArea + (nose ? 0.03f : 0.09f);
        gear.joints = Array.Empty<LandingGear.IKJoint>();
        gear.movingParts = Array.Empty<GearPart>();
        if (gear.dust != null)
        {
            gear.dust.transform.SetParent(unsprung, false);
            gear.dust.transform.localPosition = Vector3.down * radius;
            if (gear.dust.TryGetComponent(out ParticleSystemRenderer dustRenderer))
                dustRenderer.enabled = true;
        }

        var doorList = new List<LandingGear.GearDoor>(doorSpecs.Length);
        for (int i = 0; i < doorSpecs.Length; i++)
        {
            if (!nodes.TryGetValue(doorSpecs[i].name, out Transform door) || door == null) continue;
            var basis = new GameObject("Rh68DoorBasis_" + doorSpecs[i].name) { layer = door.gameObject.layer };
            basis.transform.SetParent(ownerTf, false);
            basis.transform.SetPositionAndRotation(door.position, aircraft.transform.rotation * Quaternion.Euler(0f, 0f, doorSpecs[i].closedDegZ));

            var pivot = new GameObject("Rh68DoorPivot_" + doorSpecs[i].name) { layer = door.gameObject.layer };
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
        gear.gearDoors = doorList;
        hingeGo.AddComponent<Rh68GearRig>().Configure(gear, sideSign, tag, nodes);
        return aircraft.transform.InverseTransformPoint(wheelPos).y - radius;
    }

    private static void RefitSensors(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        UnitPart rootPart = aircraft.GetComponent<UnitPart>();
        UnitPart nosePart = FindUnitPart(aircraft, "nose");
        if (nosePart == null) nosePart = rootPart;
        UnitPart cockpitPart = FindUnitPart(aircraft, "cockpit_F");
        if (cockpitPart == null) cockpitPart = rootPart;
        UnitPart tailPart = FindUnitPart(aircraft, "nozzle_main");
        if (tailPart == null) tailPart = rootPart;
        Transform fallbackOwner = rootPart != null ? rootPart.transform : aircraft.transform;

        Transform eoirPitch = nodes.TryGetValue("EoIrPitch", out Transform ep) && ep != null ? ep : null;
        Transform targetCamNode = nodes.TryGetValue("TargetCam", out Transform tc) && tc != null ? tc : null;
        Transform scannerNode = nodes.TryGetValue("Scanner", out Transform sc) && sc != null ? sc : null;
        Transform camNode = nodes.TryGetValue("CamPoint", out Transform cp) && cp != null ? cp : null;
        Transform radomeNode = nodes.TryGetValue("BS_RH68_Radome", out Transform rv) && rv != null ? rv : null;

        foreach (TargetDetector detector in aircraft.GetComponentsInChildren<TargetDetector>(true))
        {
            if (detector == null) continue;
            bool isRadar = detector is Radar;
            UnitPart owner = isRadar ? nosePart : cockpitPart;
            Transform mountParent = owner != null ? owner.transform : aircraft.transform;
            Vector3 mountPos = isRadar
                ? (radomeNode != null ? radomeNode.position : (scannerNode != null ? scannerNode.position : mountParent.position))
                : (eoirPitch != null ? eoirPitch.position : (scannerNode != null ? scannerNode.position : (camNode != null ? camNode.position : mountParent.position)));
            var mount = new GameObject(isRadar ? "Rh68RadarMount" : "Rh68VisionMount");
            mount.transform.SetParent(mountParent, false);
            mount.transform.SetPositionAndRotation(mountPos, aircraft.transform.rotation);
            detector.scanner = mount.transform;
            if (owner != null) detector.part = owner;
            detector.rotators = Array.Empty<TargetDetector.Rotator>();
        }

        TargetCam cam = aircraft.targetCam != null ? aircraft.targetCam : aircraft.GetComponentInChildren<TargetCam>(true);
        if (cam != null)
        {
            if (nosePart != null) cam.attachedPart = nosePart;
            Transform fwdParent = targetCamNode != null ? targetCamNode : (eoirPitch != null ? eoirPitch : (nosePart != null ? nosePart.transform : fallbackOwner));
            Vector3 fwdPos = targetCamNode != null ? targetCamNode.position : (eoirPitch != null ? eoirPitch.position : (scannerNode != null ? scannerNode.position : fwdParent.position));
            var fwdMount = new GameObject("Rh68CamForward");
            fwdMount.transform.SetParent(fwdParent, false);
            fwdMount.transform.SetPositionAndRotation(fwdPos, aircraft.transform.rotation);
            cam.camMountForward = fwdMount.transform;
            if (nodes.TryGetValue("RearCam", out Transform rearNode) && rearNode != null)
            {
                var rearMount = new GameObject("Rh68CamRear");
                rearMount.transform.SetParent(tailPart != null ? tailPart.transform : fallbackOwner, false);
                rearMount.transform.SetPositionAndRotation(rearNode.position, aircraft.transform.rotation * Quaternion.Euler(0f, 180f, 0f));
                cam.camMountRear = rearMount.transform;
            }
            if (nodes.TryGetValue("LandingCam", out Transform landNode) && landNode != null)
            {
                var landMount = new GameObject("Rh68CamLanding");
                landMount.transform.SetParent(cockpitPart != null ? cockpitPart.transform : fallbackOwner, false);
                landMount.transform.SetPositionAndRotation(landNode.position, aircraft.transform.rotation * Quaternion.Euler(90f, 0f, 0f));
                cam.camMountLanding = landMount.transform;
            }
            if (nodes.TryGetValue("Tacscreen", out Transform tacNode) && tacNode != null)
                cam.targetScreenRenderer = tacNode.GetComponent<Renderer>();
            cam.vtolLandingCam = true;
        }

        if (nodes.TryGetValue("FlareEjector_L", out Transform ejL) && ejL != null &&
            nodes.TryGetValue("FlareEjector_R", out Transform ejR) && ejR != null)
        {
            UnitPart partL = ejL.GetComponentInParent<UnitPart>(true);
            if (partL == null) partL = tailPart;
            UnitPart partR = ejR.GetComponentInParent<UnitPart>(true);
            if (partR == null) partR = tailPart;
            foreach (FlareEjector flare in aircraft.GetComponentsInChildren<FlareEjector>(true))
            {
                if (flare == null) continue;
                flare.ejectionPoints = new[]
                {
                    new FlareEjector.EjectionPoint { part = partL, transform = ejL },
                    new FlareEjector.EjectionPoint { part = partR, transform = ejR },
                };
                flare.flareDoors = Array.Empty<FlareEjector.FlareDoor>();
            }
            foreach (ChaffEjector chaff in aircraft.GetComponentsInChildren<ChaffEjector>(true))
            {
                if (chaff == null) continue;
                chaff.ejectionPoints = new[]
                {
                    new ChaffEjector.EjectionPoint { part = partL, transform = ejL },
                    new ChaffEjector.EjectionPoint { part = partR, transform = ejR },
                };
                chaff.flareDoors = Array.Empty<ChaffEjector.ChaffDoor>();
            }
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
            if (mc != null && mc.enabled && mc.GetComponentInParent<AeroPart>(true) == part) bounds.Encapsulate(mc.bounds);
        }
        part.collisionExtents = Vector3.Max(bounds.extents, Vector3.one * 0.25f);
        if (part.rb != null && part.LiftNormal != null)
        {
            Vector3 center = part.rb.transform.TransformPoint(part.rb.centerOfMass);
            part.centerOfLift = part.LiftNormal.InverseTransformDirection(part.LiftNormal.position - center);
        }
    }
}

internal sealed class Rh68Damage : MonoBehaviour
{
    [SerializeField] private UnitPart nacelleL;
    [SerializeField] private UnitPart nacelleR;
    [SerializeField] private UnitPart tailPart;
    [SerializeField] private UnitPart nosePart;
    [SerializeField] private UnitPart radomePart;
    [SerializeField] private Transform radarDish;
    private float healthL = 1f;
    private float healthR = 1f;
    private float tailHealth = 1f;

    internal bool RadomeLost { get; private set; }
    internal bool NoseLost => nosePart == null || nosePart.IsDetached() || nosePart.hitPoints <= 15f;
    internal bool TailDetached => tailPart == null || tailPart.IsDetached();
    internal bool TurbogeneratorLost => TailDetached || tailHealth <= 0.20f;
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
            else if (part.name == "nose") nosePart = part;
            else if (part.name == "cockpit_R") radomePart = part;
        }
        if (nodes != null && nodes.TryGetValue("Int_RadarDish", out Transform dish))
            radarDish = dish;
    }

    private void Awake()
    {
        if (nacelleL == null || nacelleR == null || tailPart == null || nosePart == null || radomePart == null)
        {
            foreach (UnitPart part in GetComponentsInChildren<UnitPart>(true))
            {
                if (part == null) continue;
                if (part.name == "wingtip_L") nacelleL = part;
                else if (part.name == "wingtip_R") nacelleR = part;
                else if (part.name == "nozzle_main") tailPart = part;
                else if (part.name == "nose") nosePart = part;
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
        tailHealth = PartRatio(tailPart);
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

internal static class Rh68Hangars
{
    private const string HelipadReferenceKey = Rh68Specs.HangarReferenceKey;

    internal static void Include(Hangar hangar)
    {
        if (hangar == null || Rh68Template.Definition == null || !MissionProfile.AllowsModule(Rh68Template.Subsystem))
            return;
        AircraftDefinition[] available = hangar.availableAircraft;
        if (available == null || Array.IndexOf(available, Rh68Template.Definition) >= 0) return;
        // Spawn alongside attack helicopters at helipads, FOBs, oil rigs, Cursor LHDs, and carrier decks.
        if (!Array.Exists(available, d => d != null && string.Equals(d.jsonKey, HelipadReferenceKey, StringComparison.Ordinal))) return;

        var expanded = new AircraftDefinition[available.Length + 1];
        Array.Copy(available, expanded, available.Length);
        expanded[available.Length] = Rh68Template.Definition;
        hangar.availableAircraft = expanded;
    }

    internal static void MatchSupply(FactionHQ hq)
    {
        if (!MissionProfile.AllowsModule(Rh68Template.Subsystem)) return;
        AirframeSupply.Match(hq, Rh68Template.Definition, HelipadReferenceKey, Rh68Template.DonorKey, Rh68Specs.SupplyLimit);
    }
}

internal sealed class Rh68Control : MonoBehaviour, ISceneService
{
    private Aircraft trackedAircraft;
    private Rh68Propulsion propulsion;
    private Rh68WeaponBays bays;
    private Rh68StealthSystems stealth;

    internal bool Active => trackedAircraft != null && !trackedAircraft.disabled && propulsion != null;

    internal byte FlightMode => propulsion != null ? (byte)propulsion.RequestMode : (byte)0;
    internal string PhaseText => propulsion != null ? Rh68Propulsion.PhaseLabel(propulsion.Phase) : string.Empty;
    internal byte DriveMode => propulsion != null ? (byte)propulsion.RequestDriveMode : (byte)0;
    internal float BatterySoc => propulsion != null ? propulsion.BatterySoc : 1f;
    internal string DriveStatusText
    {
        get
        {
            if (propulsion == null) return string.Empty;
            int pct = Mathf.Clamp(Mathf.RoundToInt(propulsion.BatterySoc * 100f), 0, 100);
            if (propulsion.LimpHomeActive) return "LIMP EV " + pct + "%";
            if (propulsion.BoostActive) return "BOOST " + pct + "%";
            if (propulsion.EvActive) return "EV " + pct + "%";
            return (propulsion.CurrentBatteryPowerKw < -25f ? "CHG " : "HYB ") + pct + "%";
        }
    }
    internal byte EmconMode => stealth != null ? (byte)stealth.EmconMode : (byte)0;
    internal string EmconStatus => stealth != null ? Rh68StealthSystems.EmconLabel(stealth.EmconMode) : string.Empty;
    internal bool AlphaBaysOpen => bays != null && bays.AlphaStrikeHold;
    internal bool TfrNoe => stealth != null && stealth.TfrNoe;
    internal bool CcaLink => stealth != null && stealth.CcaLink;
    internal bool DeckFolded => propulsion != null &&
        (propulsion.RequestMode == Rh68FlightRequestMode.DeckFold || propulsion.Phase == Rh68TiltPhase.DeckFolded);
    internal bool HatchOpen => bays != null && bays.HatchRequested;
    internal string DeckFoldBlock => propulsion != null && (!propulsion.OnGround || (trackedAircraft != null && trackedAircraft.speed > 2.5f))
        ? "GROUND ONLY"
        : null;
    internal string HatchBlock => propulsion != null && trackedAircraft != null &&
                                  !Rh68WeaponBaysState.CanOpenCockpitHatch(propulsion.OnGround, propulsion.RotorRpmRatio, trackedAircraft.speed)
        ? "STOPPED ONLY"
        : null;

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
        propulsion = null;
        bays = null;
        stealth = null;
    }

    private void Update()
    {
        Aircraft local = SceneSingleton<CombatHUD>.i != null ? SceneSingleton<CombatHUD>.i.aircraft : null;
        if (local == null || local.disabled || local.definition == null || local.definition.jsonKey != Rh68Template.Key)
        {
            trackedAircraft = null;
            propulsion = null;
            bays = null;
            stealth = null;
            return;
        }
        if (local != trackedAircraft)
        {
            trackedAircraft = local;
            propulsion = local.GetComponent<Rh68Propulsion>();
            bays = local.GetComponent<Rh68WeaponBays>();
            stealth = local.GetComponent<Rh68StealthSystems>();
        }
    }

    internal void SetFlightMode(byte modeIndex)
    {
        if (trackedAircraft == null || modeIndex > (byte)Rh68FlightRequestMode.DeckFold) return;
        Rh68Net.Request(trackedAircraft, Rh68Net.FlightModeAction, modeIndex);
    }

    internal void ToggleDeckFold()
    {
        if (trackedAircraft == null || propulsion == null) return;
        byte next = DeckFolded ? (byte)Rh68FlightRequestMode.Auto : (byte)Rh68FlightRequestMode.DeckFold;
        Rh68Net.Request(trackedAircraft, Rh68Net.FlightModeAction, next);
    }

    internal void SetDriveMode(byte driveIndex)
    {
        if (trackedAircraft == null || driveIndex > (byte)Rh68DriveMode.Boost) return;
        Rh68Net.Request(trackedAircraft, Rh68Net.DriveModeAction, driveIndex);
    }

    internal void SetEmcon(byte emconIndex)
    {
        if (trackedAircraft == null || emconIndex > (byte)Rh68EmconMode.EmconSilent) return;
        Rh68Net.Request(trackedAircraft, Rh68Net.EmconAction, emconIndex);
    }

    internal void ToggleAlphaBays()
    {
        if (trackedAircraft == null || bays == null) return;
        Rh68Net.Request(trackedAircraft, Rh68Net.AlphaBaysAction, (byte)(bays.AlphaStrikeHold ? 0 : 1));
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

    internal void ToggleHatch()
    {
        if (trackedAircraft == null || bays == null) return;
        Rh68Net.Request(trackedAircraft, Rh68Net.HatchAction, (byte)(bays.HatchRequested ? 0 : 1));
    }
}
