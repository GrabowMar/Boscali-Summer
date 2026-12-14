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
        catalogue = encyclopedia;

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
            // As NightjarTemplate.Reset: a destroyed definition left in these lists breaks the next catalogue walk.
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
        Sv78TransportStores.Reset(catalogue);
        catalogue = null;
        Sv78Propulsion.ResetStatic();
        Sv78Visuals.Release();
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
            "Columbian 9.3-tonne ultra-stealth stop-fold special-operations light fast transport tiltrotor (2 crew + 8 operators). " +
            "Windowless FSS-RAM armor shell with inside-only 220° XVS panoramic virtual flight deck, twin convertible turbofans " +
            "(455 kt stowed jet cruise), 4-blade synchronized stop-fold proprotors, faceted 30 mm stealth chin chaingun turret, " +
            "4 low-observable wing weapon stations, dual QCL DAIRCM lasers, DRFM-ACS radar cancellation (RCS 0.003), Q-Rotor quiet " +
            "hover, and 94 GHz DVEPS LiDAR / 35 m TFR nap-of-earth terrain following.";
        def.radarSize = Sv78StealthSuiteState.RcsStowedPassive;
        def.armorTier = 1.0f;
        def.value = 62f;
        def.manpower = 2;
        def.width = 12.8f;
        def.height = 4.6f;
        def.length = 13.78f;
        def.restRotation = Vector3.zero;
        def.spawnOffset = new Vector3(0f, SpawnOffsetY, 0f);
        def.unitPrefab = prefab;

        if (def.aircraftInfo != null)
        {
            def.aircraftInfo.emptyWeight = EmptyMass;
            def.aircraftInfo.maxWeight = 11200f;
            def.aircraftInfo.maxSpeed = CruiseSpeedMetersPerSec * 3.6f;
            def.aircraftInfo.stallSpeed = 0f;
            def.aircraftInfo.maneuverability = 4.5f;
        }

        AircraftParameters parameters = Object.Instantiate(donor.aircraftParameters);
        parameters.name = Key + "_Parameters";
        parameters.aircraftName = UnitName;
        parameters.maxSpeed = CruiseSpeedMetersPerSec;
        parameters.aircraftGLimit = 3.5f;
        parameters.takeoffDistance = 0f; // Helipad VTOL vertical takeoff + collective mode
        parameters.takeoffSpeed = 0f;
        parameters.verticalLanding = true;
        parameters.cornerSpeed = 105f;
        parameters.turningRadius = 380f;
        parameters.approachSpeed = 45f;
        parameters.landingSpeed = 30f;
        parameters.shortLandingSpeed = 20f;
        parameters.minimumRadarAlt = 35f;
        parameters.cruiseThrottle = 0.78f;
        parameters.hoverTiltFactor = 0.6f;
        parameters.airfoils = donor.aircraftParameters != null ? donor.aircraftParameters.airfoils : null;
        ConfigureLiveries(parameters, donor.aircraftParameters);
        def.aircraftParameters = parameters;

        Aircraft aircraft = prefab.GetComponent<Aircraft>();
        ((Unit)aircraft).definition = def;
        Definition = def;

        Dictionary<string, Transform> nodes = Sv78Visuals.InstallModel(aircraft);
        AeroPart rootAero = RefitAirframe(aircraft, nodes);
        (Transform rotorNozzleL, Transform rotorNozzleR, JetNozzle fanNozzleL, JetNozzle fanNozzleR) =
            RefitPropulsion(aircraft, rootAero, parameters, nodes);
        float gearDrop = RefitGear(aircraft, nodes);
        if (gearDrop > 1.5f && gearDrop < 4.5f)
            def.spawnOffset = new Vector3(0f, gearDrop + 0.03f, 0f);
        RefitSensors(aircraft, nodes);

        Sv78TransportStores.EnsureBuilt(encyclopedia, prefabHolder.transform, nodes);
        Sv78TransportStores.Refit(aircraft, parameters, nodes, encyclopedia.weaponMounts ?? new List<WeaponMount>());
        Sv78Lights.Refit(aircraft, nodes);
        Sv78Cockpit.Refit(aircraft, parameters, nodes);
        // Scorch ownership follows the hierarchy, so assign it only once every refit above has re-parented its art.
        Sv78Materials.Refit(aircraft, nodes);

        float totalMass = 0f;
        foreach (UnitPart part in prefab.GetComponentsInChildren<UnitPart>(true))
            if (part != null) totalMass += part.mass;
        if (totalMass > 1000f) def.mass = totalMass;

        Sv78Damage damage = prefab.AddComponent<Sv78Damage>();
        damage.Configure(aircraft, nodes);

        Sv78DoorAndHoistOps ops = prefab.AddComponent<Sv78DoorAndHoistOps>();
        ops.Configure(rootAero);

        Sv78StealthSystems stealth = prefab.AddComponent<Sv78StealthSystems>();
        stealth.Configure(aircraft, nodes);

        Sv78Propulsion propulsion = prefab.AddComponent<Sv78Propulsion>();
        nodes.TryGetValue("Nozzle_L", out Transform exhaustL);
        nodes.TryGetValue("Nozzle_R", out Transform exhaustR);
        propulsion.BindNozzles(rotorNozzleL, rotorNozzleR, fanNozzleL, fanNozzleR, exhaustL, exhaustR);

        Sv78Animator animator = prefab.AddComponent<Sv78Animator>();
        animator.Configure(nodes);

        AirframeEffects.ShowDonorParticles(aircraft);
        // The donor wing-vapour points sit on root stubs at the centreline.
        AirframeEffects.RehomeVapour(aircraft, "wingVapor_L", "wing1_L", new Vector3(.5f, 1f, .5f));
        AirframeEffects.RehomeVapour(aircraft, "wingVapor_R", "wing1_R", new Vector3(.5f, 1f, .5f));
        foreach (AeroPart part in aircraft.GetComponentsInChildren<AeroPart>(true))
            if (part.gameObject != aircraft.gameObject) AirframeBreakSound.Bind(part);
        AirframeHitboxes.Wire(aircraft);
        // Restores contacts between pieces 1 s after a detach, so shot-off parts no longer pass through the hull.
        prefab.AddComponent<SkylarkCollisionFilter>().Configure(aircraft);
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

        // Bind center fuselage directly to rootAero (holds aircraft.rb at (0,0,0)!) so joints, CG & physics stay rock-solid.
        rootAero.criticalPart = true;
        rootAero.structuralThreshold = 0f;
        rootAero.integrityThreshold = -50f;
        rootAero.centerOfLift = Vector3.zero;
        rootAero.airflowChanneling = 0f;
        Toughen(rootAero, 1.8f);
        rootAero.SetWingArea(1.8f);
        rootAero.dragArea = 0.34f;
        rootAero.mass = 1980f;
        rootAero.Joints = Array.Empty<PartJoint>();
        if (nodes.TryGetValue("BS_SV78_Fuselage_Center", out Transform centerVis) && centerVis != null)
        {
            centerVis.SetParent(rootAero.transform, true);
            rootAero.liftNormal = CreateAlignedLiftNormal(rootAero, aircraft.transform.rotation);
            AttachCollidersAndLods(rootAero, centerVis, nodes);
        }
        else
        {
            rootAero.liftNormal = CreateAlignedLiftNormal(rootAero, aircraft.transform.rotation);
        }

        // The wing model allocates 9.1 m² per side. The outboard panel's effective area
        // includes the wing section whose lift changes with its deflection.
        // toughness: % of the donor's damage tolerance (UnitPart.Awake pins every part at 100 hp).
        (string donorName, string parentDonor, string nodeName, float toughness, float wingArea, float dragArea, float mass, float breakForce)[] bindings =
        {
            ("cockpit_F", null, "BS_SV78_Fuselage_Cockpit", 140f, 0.30f, 0.14f, 680f, 750000f),
            ("nose", "cockpit_F", "BS_SV78_Fuselage_Nose", 85f, 0.10f, 0.08f, 260f, 550000f),
            ("cockpit_R", "nose", "BS_SV78_Fuselage_Radome", 45f, 0.04f, 0.05f, 80f, 250000f),
            ("nozzle_main", null, "BS_SV78_Fuselage_Tail", 120f, 0.55f, 0.16f, 440f, 750000f),
            ("vstab1", "nozzle_main", "BS_SV78_Fin", 90f, 2.8f, 0.06f, 110f, 550000f),
            ("rudder", "vstab1", "BS_SV78_Rudder", 45f, 0.9f, 0.02f, 25f, 350000f),
            ("elevator_L", "vstab1", "BS_SV78_Tailplane", 80f, 3.6f, 0.05f, 75f, 450000f),
            ("wing1_L", null, "BS_SV78_Wing_L", 140f, 7.05f, 0.11f, 340f, 850000f),
            ("flap_L", "wing1_L", "BS_SV78_Flaperon_In_L", 45f, 0.8f, 0.02f, 25f, 350000f),
            ("aileron_L", "wing1_L", "BS_SV78_Flaperon_Out_L", 45f, 1.25f, 0.02f, 25f, 350000f),
            ("wingtip_L", "wing1_L", "BS_SV78_Nacelle_L", 150f, 0.45f, 0.16f, 720f, 850000f),
            ("wing1_R", null, "BS_SV78_Wing_R", 140f, 7.05f, 0.11f, 340f, 850000f),
            ("flap_R", "wing1_R", "BS_SV78_Flaperon_In_R", 45f, 0.8f, 0.02f, 25f, 350000f),
            ("aileron_R", "wing1_R", "BS_SV78_Flaperon_Out_R", 45f, 1.25f, 0.02f, 25f, 350000f),
            ("wingtip_R", "wing1_R", "BS_SV78_Nacelle_R", 150f, 0.45f, 0.16f, 720f, 850000f),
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

        for (int i = 0; i < bindings.Length; i++)
        {
            AeroPart part = resolvedParts[i];
            if (part == null) continue;
            (_, _, _, float toughness, float wingArea, float dragArea, float mass, float breakForce) = bindings[i];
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
                            : new Vector3(0f, -0.74f, 0f);
                        ln.position = aircraft.transform.TransformPoint(new Vector3(sideSign * 2.63f, comLocal.y, comLocal.z - 0.08f));
                        // The transport needs positive wing incidence to trim near level in jet cruise.
                        ln.rotation = aeroFrame * Quaternion.Euler(-3.25f, 0f, 0f);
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
            // The crew section is critical; its joint holds to 0 hp so it cannot tear off before the kill registers.
            if (cockpit) part.criticalPart = true;
            part.structuralThreshold = cockpit ? 0f : 15f;
            part.integrityThreshold = -50f;
            // Wings, nacelles and the crew section take crash damage like the donor hull.
            if ((cockpit || nacelle || part.name == "wing1_L" || part.name == "wing1_R") && rootAero.impactDamage != null)
                part.impactDamage = new ImpactDamage { threshold = rootAero.impactDamage.threshold, multiplier = rootAero.impactDamage.multiplier };
            // Drag the parent gains when this piece is shot off: sized to the SV-78 fairings, not the donor's nose cone.
            if (part.name == "nose" || part.name == "nozzle_main") part.streamlining = 0.3f;
            else if (part.name == "cockpit_R") part.streamlining = 0.15f;
            else if (nacelle) part.streamlining = 0.5f;
            // Engine fire before the nacelle's joint lets go (structural 15).
            if (nacelle && nacelleFire != null)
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

        // Authored hitboxes and LODs outside the binding visuals: the gear sponsons (hull) and rotor pylons (nacelles).
        // They must exist before AirframeHitboxes.Wire runs at the end of Build.
        partByDonorName.TryGetValue("wingtip_L", out AeroPart pylonOwnerL);
        partByDonorName.TryGetValue("wingtip_R", out AeroPart pylonOwnerR);
        foreach ((string nodeName, AeroPart owner) in new[]
                 {
                     ("BS_SV78_Sponson_L", rootAero), ("BS_SV78_Sponson_R", rootAero),
                     ("BS_SV78_Pylon_L", pylonOwnerL), ("BS_SV78_Pylon_R", pylonOwnerR),
                 })
        {
            if (nodes.TryGetValue(nodeName, out Transform extraVisual))
                AttachCollidersAndLods(owner, extraVisual, nodes);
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
        if (filter != null)
        {
            if (filter.flyByWire != null)
            {
                filter.flyByWire.gLimitPositive = 3.5f;
                filter.flyByWire.cornerSpeed = 105f;
                filter.flyByWire.maxRollSpeed = 155f;
                filter.flyByWire.maxRollAngularVel = 2.2f;
                filter.flyByWire.rollTightness = 2.2f;
                filter.flyByWire.maxPitchAngularVel = 1.9f;
                filter.flyByWire.pFactorFast = 12f;
                filter.flyByWire.yawTightness = 1.7f;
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
                surface.pitchRange = -28f;
                surface.servoSpeed = 160f;
                break;
            // ControlSurfaceJob_Math ignores all stick inputs on a flap. Keep both outboards
            // on the roll channel, including with gear down, and droop only the inboards.
            case "aileron_L":
            case "aileron_R":
                surface.rollRange = donorName == "aileron_L" ? -22f : 22f;
                surface.servoSpeed = 200f;
                break;
            case "flap_L":
            case "flap_R":
                surface.flap = true;
                surface.pitchRange = 12f;
                surface.servoSpeed = 25f;
                break;
            case "rudder":
                surface.yawRange = 24f;
                break;
        }
    }

    // Durability lives in the damage tolerances: UnitPart.Awake resets every part to 100 hp.
    private static void Toughen(UnitPart part, float factor)
    {
        ArmorProperties armor = part.armorProperties;
        if (armor == null) return;
        armor.pierceTolerance *= factor;
        armor.blastTolerance *= factor;
        armor.fireTolerance *= factor;
    }

    // The stock COIN's nacelle fire; DamageParticles keeps it on the part instead of dropping it into the world.
    private static GameObject CoinNacelleFire()
    {
        if (!Encyclopedia.Lookup.TryGetValue("COIN", out UnitDefinition coin) || coin == null || coin.unitPrefab == null) return null;
        foreach (UnitPart part in coin.unitPrefab.GetComponentsInChildren<UnitPart>(true))
        {
            if (part.name != "nacelle_L" || part.damageEffects == null) continue;
            foreach (DamageEffect effect in part.damageEffects)
                if (effect != null && effect.prefab != null && effect.prefab.GetComponent<DamageParticles>() != null) return effect.prefab;
        }
        return null;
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
            // InstallModel hides every proxy. Unity's LOD selection only culls renderers,
            // so opt this registered pair back in and leave unpaired proxies hidden.
            lodRen.enabled = true;
            lodRen.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            group.SetLODs(new[]
            {
                new LOD(0.05f, new[] { mainRen }),
                new LOD(0.001f, new[] { lodRen }),
            });
            group.RecalculateBounds();
            // Use the aircraft envelope for the switch distance. A rudder or flap
            // measured in isolation would disappear long before the rest of the tail.
            group.size = Definition.length;
        }
    }

    private static (Transform rotorL, Transform rotorR, JetNozzle fanL, JetNozzle fanR) RefitPropulsion(
        Aircraft aircraft, AeroPart rootAero, AircraftParameters parameters, Dictionary<string, Transform> nodes)
    {
        foreach (ReactionControlSystem rcs in aircraft.GetComponentsInChildren<ReactionControlSystem>(true))
            if (rcs != null) Object.DestroyImmediate(rcs);

        UnitPart nacPartL = FindUnitPart(aircraft, "wingtip_L");
        if (nacPartL == null) nacPartL = rootAero;
        UnitPart nacPartR = FindUnitPart(aircraft, "wingtip_R");
        if (nacPartR == null) nacPartR = rootAero;

        var crit = new List<Turbofan.CriticalPart>(3);
        if (rootAero != null) crit.Add(new Turbofan.CriticalPart { part = rootAero, threshold = 80f, weight = 0.6f });
        if (nacPartL != null && nacPartL != rootAero) crit.Add(new Turbofan.CriticalPart { part = nacPartL, threshold = 50f, weight = 0.35f });
        if (nacPartR != null && nacPartR != rootAero) crit.Add(new Turbofan.CriticalPart { part = nacPartR, threshold = 50f, weight = 0.35f });

        foreach (Turbofan engine in aircraft.GetComponentsInChildren<Turbofan>(true))
        {
            if (engine == null) continue;
            engine.nozzles = Array.Empty<JetNozzle>();
            engine.vectoringTransforms = Array.Empty<Transform>();
            if (crit.Count > 0) engine.criticalParts = crit.ToArray();
            engine.staticThrust = HoverMaxThrust;
            engine.fuelConsumptionMin = 0.05f;
            engine.fuelConsumptionMax = 0.42f; // 953 kg/h @ 400 kt cruise
            engine.startupRate = Mathf.Max(engine.startupRate, engine.minRPM);
            engine.spoolRate = 2.2f * Mathf.Max(1100f, engine.maxRPM - engine.minRPM);
        }

        Transform rotorNozzleL = null, rotorNozzleR = null;
        JetNozzle fanNozzleL = null, fanNozzleR = null;

        DuctedThrustSystem duct = aircraft.GetComponent<DuctedThrustSystem>();
        if (duct != null)
        {
            duct.intakeDoors = Array.Empty<DuctedThrustSystem.IntakeDoor>();
            duct.swivelLimit = 90f;
            duct.minSpeedForForward = 45f;
            duct.angle = 90f;
            duct.mode = DuctedThrustSystem.DuctedThrustMode.Manual;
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
                // Parent rotor nozzles directly to NON-ROTATING nacelle AeroParts (NEVER under tilting pylons!)
                JetNozzle rL = BuildNozzle(aircraft, template, nacPartL, nodes, "thrust_direction_L", "Sv78RotorNozzle_L", comWorld, swivel: true, initShare: 0.5f);
                JetNozzle rR = BuildNozzle(aircraft, template, nacPartR, nodes, "thrust_direction_R", "Sv78RotorNozzle_R", comWorld, swivel: true, initShare: 0.5f);
                fanNozzleL = BuildNozzle(aircraft, template, nacPartL, nodes, "Nozzle_L", "Sv78FanNozzle_L", comWorld, swivel: false, initShare: 0f);
                fanNozzleR = BuildNozzle(aircraft, template, nacPartR, nodes, "Nozzle_R", "Sv78FanNozzle_R", comWorld, swivel: false, initShare: 0f);
                if (rL != null) { rotorNozzleL = rL.transform; nozzleList.Add(rL); }
                if (rR != null) { rotorNozzleR = rR.transform; nozzleList.Add(rR); }
                if (fanNozzleL != null) nozzleList.Add(fanNozzleL);
                if (fanNozzleR != null) nozzleList.Add(fanNozzleR);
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
        return (rotorNozzleL, rotorNozzleR, fanNozzleL, fanNozzleR);
    }

    private static JetNozzle BuildNozzle(
        Aircraft aircraft, JetNozzle template, UnitPart ownerPart, Dictionary<string, Transform> nodes,
        string anchorKey, string name, Vector3 comWorld, bool swivel, float initShare)
    {
        if (!nodes.TryGetValue(anchorKey, out Transform anchor) || anchor == null) return null;
        Transform parentTf = ownerPart != null ? ownerPart.transform : aircraft.transform;

        GameObject go = Object.Instantiate(template.gameObject, parentTf, false);
        go.name = name;
        Vector3 localAc = aircraft.transform.InverseTransformPoint(anchor.position);
        Vector3 comAc = aircraft.transform.InverseTransformPoint(comWorld);
        // Align thrust line vertically (Y) with CG so high-wing nacelle thrust never pitches the nose down in cruise/transition!
        localAc.y = comAc.y;
        if (swivel)
        {
            // Also align rotor thrust line longitudinally (Z) with CG for zero hover pitch moment across all fuel/payload states
            localAc.z = comAc.z;
            go.transform.SetPositionAndRotation(aircraft.transform.TransformPoint(localAc), aircraft.transform.rotation * Quaternion.AngleAxis(-90f, Vector3.right));
        }
        else
        {
            go.transform.SetPositionAndRotation(aircraft.transform.TransformPoint(localAc), aircraft.transform.rotation);
        }
        foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
            if (r != null) r.enabled = false;

        JetNozzle nozzle = go.GetComponent<JetNozzle>();
        if (nozzle != null)
        {
            if (ownerPart != null) nozzle.part = ownerPart;
            nozzle.enabled = true;
            nozzle.thrustProportion = initShare;
            nozzle.pitchThrust = 0f;
            nozzle.rollThrust = 0f;
            nozzle.thrustTransform = go.transform;
            nozzle.vectorTransforms = Array.Empty<Transform>();
            nozzle.afterburners = Array.Empty<JetNozzle.Afterburner>();
            // thrustTransform sits on the CG line, so stock failure smoke would start under the hull;
            // Sv78Propulsion.OnEngineDisable spawns it at the exhausts instead.
            nozzle.engine = null;
        }
        return nozzle;
    }

    private static float RefitGear(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        AeroPart rootAero = aircraft.GetComponent<AeroPart>();
        LandingGear[] gears = aircraft.GetComponentsInChildren<LandingGear>(true);
        LandingGear gearF = null, gearL = null, gearR = null;
        for (int i = 0; i < gears.Length; i++)
        {
            LandingGear g = gears[i];
            if (g == null) continue;
            if (g.steering || g.name.Contains("_F_")) gearF = g;
            else
            {
                // The refit puts unused donor wing roots at the origin. Keep each side's brake
                // and audio assignment even when both donor pivots now have the same x.
                if (g.name.Contains("_L_")) gearL = g;
                else if (g.name.Contains("_R_")) gearR = g;
                else if (aircraft.transform.InverseTransformPoint(g.transform.position).x < 0f && gearL == null) gearL = g;
                else if (gearR == null) gearR = g;
                else if (gearL == null) gearL = g;
            }
        }

        // Angles from the Blender Gear_Cycle action, converted from Z-up into Unity's Y-up frame.
        float lowest = 0f;
        AeroPart cockpitAero = FindUnitPart(aircraft, "cockpit_F") as AeroPart;
        if (cockpitAero == null) cockpitAero = rootAero;
        lowest = Mathf.Min(lowest, RebindGear(aircraft, gearF, cockpitAero, nodes, 0,
            new[] { ("GearDoor_F_L", 84.5f), ("GearDoor_F_R", -84.5f) }));
        lowest = Mathf.Min(lowest, RebindGear(aircraft, gearL, rootAero, nodes, -1,
            new[] { ("GearDoor_L", -89f), ("GearDoorOuter_L", 122f) }));
        lowest = Mathf.Min(lowest, RebindGear(aircraft, gearR, rootAero, nodes, 1,
            new[] { ("GearDoor_R", 89f), ("GearDoorOuter_R", -122f) }));
        return -lowest;
    }

    private static float RebindGear(
        Aircraft aircraft, LandingGear gear, AeroPart ownerPart, Dictionary<string, Transform> nodes,
        int sideSign, (string name, float closedDegZ)[] doorSpecs)
    {
        if (gear == null) return 0f;
        bool nose = sideSign == 0;
        string suffix = nose ? "F" : (sideSign < 0 ? "L" : "R");
        Transform ownerTf = ownerPart != null ? ownerPart.transform : aircraft.transform;
        if (!nodes.TryGetValue("Gear_" + suffix, out Transform strut) || strut == null ||
            !nodes.TryGetValue("Wheel_" + suffix, out Transform wheelNode) || wheelNode == null)
            throw new InvalidOperationException("Missing SV-78 landing gear mesh for " + suffix);

        // Strip ALL negative-scale / donor BoxColliders on the old donor gear hierarchy before creating clean positive-scale gear!
        foreach (Collider oldCol in gear.GetComponentsInChildren<Collider>(true))
            if (oldCol != null) Object.DestroyImmediate(oldCol);
        foreach (Renderer oldRen in gear.GetComponentsInChildren<Renderer>(true))
            if (oldRen != null) oldRen.enabled = false;

        Vector3 wheelPos = wheelNode.position;
        float radius = nose ? 0.2464f : 0.336f;
        // The sponson underside is only 0.515 m above the tread. Keep the linecast below
        // the convex hull, including the first few degrees of movement under load.
        const float travel = 0.36f;

        // The game treats local Euler X > 10 as a partially deployed leg at touchdown.
        // Reverse the main hinge frame so forward retraction never wraps through 359 degrees.
        var mount = new GameObject("Sv78GearMount_" + suffix) { layer = ownerTf.gameObject.layer }.transform;
        mount.SetParent(ownerTf, false);
        mount.SetPositionAndRotation(strut.position, aircraft.transform.rotation *
            (nose ? Quaternion.identity : Quaternion.Euler(0f, 180f, 0f)));
        var hingeGo = new GameObject("Sv78GearHinge_" + suffix) { layer = ownerTf.gameObject.layer };
        Transform hinge = hingeGo.transform;
        hinge.SetParent(mount, false);

        gear.transform.SetParent(hinge, false);
        gear.transform.localScale = Vector3.one;
        gear.transform.SetPositionAndRotation(hinge.position, aircraft.transform.rotation);

        var stopGo = new GameObject("Sv78BumpStop_" + suffix) { layer = ownerTf.gameObject.layer };
        Transform stop = stopGo.transform;
        stop.SetParent(hinge, false);
        stop.SetPositionAndRotation(wheelPos + aircraft.transform.up * (travel - radius), aircraft.transform.rotation);

        var unsprungGo = new GameObject("Sv78Unsprung_" + suffix) { layer = ownerTf.gameObject.layer };
        Transform unsprung = unsprungGo.transform;
        unsprung.SetParent(hinge, false);
        unsprung.SetPositionAndRotation(wheelPos, aircraft.transform.rotation);

        var axleGo = new GameObject("Sv78Axle_" + suffix) { layer = ownerTf.gameObject.layer };
        Transform axle = axleGo.transform;
        axle.SetParent(unsprung, false);
        axle.SetPositionAndRotation(wheelPos, aircraft.transform.rotation);

        var spinGo = new GameObject("Sv78WheelSpin_" + suffix) { layer = ownerTf.gameObject.layer };
        Transform spin = spinGo.transform;
        spin.SetParent(axle, false);
        spin.SetPositionAndRotation(wheelPos, aircraft.transform.rotation);

        strut.SetParent(hinge, true);
        wheelNode.SetParent(spin, true);
        if (nodes.TryGetValue("GearOleoPiston_" + suffix, out Transform piston) && piston != null)
            piston.SetParent(unsprung, true);

        // Clean positive-scale breakaway collider (stays disabled until LandingGear.BreakWheel() detaches the strut!)
        BoxCollider breakCol = unsprungGo.AddComponent<BoxCollider>();
        breakCol.size = new Vector3(nose ? 0.41f : 0.224f, radius * 2f, radius * 2f);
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
        // Roughly 60 mm of static stroke, with 16.5% of the weight on the nose.
        gear.springRate = nose ? 220000f : 510000f;
        gear.dampingRate = nose ? 22000f : 51000f;
        gear.maxCompression = travel * 0.84f;
        gear.gearCollider = breakCol;
        gear.steering = nose;
        gear.braked = !nose;
        gear.differentialBrakeFactor = sideSign;
        gear.steeringSpeed = nose ? 90f : 0f;
        gear.steeringLock = nose ? Sv78GearRig.MaxSteerDeg : 0f;
        gear.hingeFoldMotion = nose ? Vector3.zero : Vector3.up * 0.1512f;
        gear.foldDegrees = nose ? 93.8f : 90f;
        // Any leg reaching the latch tells the aircraft to lock all three.
        gear.foldSpeed = gear.foldDegrees / 1.875f;
        // Roll about the axle after turning it flat. Turning the spinning mesh itself
        // makes the tyre precess and leaves its orientation dependent on taxi distance.
        gear.strutRotationTransform = axle;
        gear.strutRotation = sideSign * 90f;
        gear.extendedDrag = gear.attachedPart.dragArea + (nose ? 0.04f : 0.12f);
        gear.joints = Array.Empty<LandingGear.IKJoint>();
        gear.movingParts = Array.Empty<GearPart>();
        if (gear.dust != null)
        {
            // The donor's tyre sounds and dust emitter share a transform.
            gear.dust.transform.SetParent(unsprung, false);
            gear.dust.transform.localPosition = Vector3.down * radius;
            if (gear.dust.TryGetComponent(out ParticleSystemRenderer dustRenderer))
                dustRenderer.enabled = true;
        }

        var doorList = new List<LandingGear.GearDoor>(doorSpecs.Length);
        for (int i = 0; i < doorSpecs.Length; i++)
        {
            if (!nodes.TryGetValue(doorSpecs[i].name, out Transform door) || door == null) continue;
            var basis = new GameObject("Sv78DoorBasis_" + doorSpecs[i].name) { layer = door.gameObject.layer };
            basis.transform.SetParent(ownerTf, false);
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
        gear.gearDoors = doorList;
        hingeGo.AddComponent<Sv78GearRig>().Configure(gear, sideSign, suffix, nodes);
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

        Transform turretPitch = nodes.TryGetValue("BS_SV78_EOIR_Pitch", out Transform tp) && tp != null ? tp : null;
        Transform scannerNode = nodes.TryGetValue("Scanner", out Transform sc) && sc != null ? sc : null;
        Transform camNode = nodes.TryGetValue("CamPoint", out Transform cp) && cp != null ? cp : null;
        Transform radomeNode = nodes.TryGetValue("BS_SV78_Fuselage_Radome", out Transform rv) && rv != null ? rv : null;

        foreach (TargetDetector detector in aircraft.GetComponentsInChildren<TargetDetector>(true))
        {
            if (detector == null) continue;
            bool isRadar = detector is Radar;
            UnitPart owner = isRadar ? nosePart : cockpitPart;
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
            if (nosePart != null) cam.attachedPart = nosePart;
            Transform fwdParent = turretPitch != null ? turretPitch : (nosePart != null ? nosePart.transform : fallbackOwner);
            Vector3 fwdPos = turretPitch != null ? turretPitch.position : (scannerNode != null ? scannerNode.position : fwdParent.position);
            var fwdMount = new GameObject("Sv78CamForward");
            fwdMount.transform.SetParent(fwdParent, false);
            fwdMount.transform.SetPositionAndRotation(fwdPos, aircraft.transform.rotation);
            cam.camMountForward = fwdMount.transform;
            if (nodes.TryGetValue("RearCam", out Transform rearNode) && rearNode != null)
            {
                var rearMount = new GameObject("Sv78CamRear");
                rearMount.transform.SetParent(tailPart != null ? tailPart.transform : fallbackOwner, false);
                rearMount.transform.SetPositionAndRotation(rearNode.position, aircraft.transform.rotation * Quaternion.Euler(0f, 180f, 0f));
                cam.camMountRear = rearMount.transform;
            }
            if (nodes.TryGetValue("LandingCam", out Transform landNode) && landNode != null)
            {
                var landMount = new GameObject("Sv78CamLanding");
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
            // Own colliders only: on a remote peer the child parts are still nested under this one.
            if (mc != null && mc.enabled && mc.GetComponentInParent<AeroPart>(true) == part) bounds.Encapsulate(mc.bounds);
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
    [SerializeField] private UnitPart radomePart;
    [SerializeField] private Transform radarDish;
    private float healthL = 1f;
    private float healthR = 1f;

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
            else if (part.name == "cockpit_R") radomePart = part;
        }
        if (nodes != null && nodes.TryGetValue("Int_RadarDish", out Transform dish))
            radarDish = dish;
    }

    private void Awake()
    {
        if (nacelleL == null || nacelleR == null || radomePart == null)
        {
            foreach (UnitPart part in GetComponentsInChildren<UnitPart>(true))
            {
                if (part == null) continue;
                if (part.name == "wingtip_L") nacelleL = part;
                else if (part.name == "wingtip_R") nacelleR = part;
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

internal static class Sv78Hangars
{
    private const string HelipadReferenceKey = "UtilityHelo1";

    internal static void Include(Hangar hangar)
    {
        if (hangar == null || Sv78Template.Definition == null || !MissionProfile.AllowsModule(Sv78Template.Subsystem))
            return;
        AircraftDefinition[] available = hangar.availableAircraft;
        if (available == null || Array.IndexOf(available, Sv78Template.Definition) >= 0) return;
        // Spawn EXCLUSIVELY on helipads, carrier decks, LHDs, oil rigs & sea forts (never runway fighter shelters!).
        if (!Array.Exists(available, d => d != null && string.Equals(d.jsonKey, HelipadReferenceKey, StringComparison.Ordinal))) return;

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

        UnitDefinition refDef = null;
        if (Encyclopedia.Lookup.TryGetValue(HelipadReferenceKey, out UnitDefinition heloDef) && heloDef != null && hq.GetUnitSupply(heloDef) > 0)
            refDef = heloDef;
        else if (Encyclopedia.Lookup.TryGetValue(Sv78Template.DonorKey, out UnitDefinition donorDef) && donorDef != null && hq.GetUnitSupply(donorDef) > 0)
            refDef = donorDef;

        if (refDef != null && hq.GetUnitSupply(Sv78Template.Definition) <= 0)
            hq.AddSupplyUnit(Sv78Template.Definition, hq.GetUnitSupply(refDef));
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
