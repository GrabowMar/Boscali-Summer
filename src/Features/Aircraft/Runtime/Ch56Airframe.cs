using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Immersion;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using NuclearOption.Networking;
using NuclearOption.PhysicalHUD;
using NuclearOption.SavedMission;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

internal static class Ch56Template
{
    internal const string Key = Ch56Domain.JsonKey;
    internal const string DonorKey = Ch56Domain.DonorKey;
    internal const string Subsystem = Ch56Domain.Subsystem;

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
        Ch56WeaponStores.Unlist(encyclopedia);
    }

    internal static void Register(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null || !MissionProfile.AllowsModule(Subsystem)) return;
        if (!Ch56BundleAssets.HasBundlePrefab) return;
        if (!Encyclopedia.Lookup.TryGetValue(DonorKey, out UnitDefinition donorDef) ||
            !(donorDef is AircraftDefinition donor) || donor.unitPrefab == null)
            return;

        if (!registered || Definition == null || Definition.unitPrefab == null)
        {
            Build(encyclopedia, donor);
            registered = Definition != null;
        }
        if (Definition == null) return;
        catalogue = encyclopedia;

        Ch56WeaponStores.RegisterInEncyclopedia(encyclopedia);

        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        if (manager != null && manager.ClientObjectManager != null && registeredManager != manager)
        {
            NetworkIdentity netId = Definition.unitPrefab.GetComponent<NetworkIdentity>();
            if (netId != null) manager.ClientObjectManager.RegisterPrefab(netId);
            registeredManager = manager;
        }

        if (!encyclopedia.aircraft.Contains(Definition)) encyclopedia.aircraft.Add(Definition);
        if (!encyclopedia.IndexLookup.Contains(Definition))
        {
            ((INetworkDefinition)Definition).LookupIndex = encyclopedia.IndexLookup.Count;
            encyclopedia.IndexLookup.Add(Definition);
        }
        Encyclopedia.Lookup[Key] = Definition;

        Debug.Log("[CH56] Registered " + Definition.unitName + " (" + Key + ") from donor " + DonorKey + ".");
    }

    internal static void Reset()
    {
        registered = false;
        if (catalogue != null)
        {
            Unlist(catalogue);
            catalogue.aircraftAndVehiclesCache = null;
            DropIndex(catalogue, Definition);
        }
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
        Ch56WeaponStores.Reset(catalogue);
        if (prefabHolder != null)
        {
            Object.Destroy(prefabHolder);
            prefabHolder = null;
        }
        catalogue = null;
        Ch56BundleAssets.Release();
    }

    internal static void DropIndex(Encyclopedia encyclopedia, Object definition)
    {
        if (encyclopedia == null || encyclopedia.IndexLookup == null || definition == null || !(definition is INetworkDefinition net))
            return;
        int index = encyclopedia.IndexLookup.IndexOf(net);
        if (index >= 0)
        {
            if (index == encyclopedia.IndexLookup.Count - 1) encyclopedia.IndexLookup.RemoveAt(index);
            else encyclopedia.IndexLookup[index] = null;
        }
        net.LookupIndex = null;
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
        part.collisionExtents = Vector3.Max(bounds.extents, Vector3.one * 0.30f);
    }

    private static void Build(Encyclopedia encyclopedia, AircraftDefinition donor)
    {
        if (prefabHolder == null)
        {
            prefabHolder = new GameObject("Ch56PrefabHolder");
            prefabHolder.SetActive(false);
            Object.DontDestroyOnLoad(prefabHolder);
        }

        GameObject prefab = Object.Instantiate(donor.unitPrefab, prefabHolder.transform, false);
        prefab.name = Key;
        NetworkIdentity identity = prefab.GetComponent<NetworkIdentity>();
        if (identity != null) identity.PrefabHash = Ch56Domain.PrefabHash;

        AircraftDefinition def = Object.Instantiate(donor);
        def.name = Key;
        def.jsonKey = Key;
        def.WorkshopTag = Key;
        def.unitName = Ch56Domain.UnitName;
        def.code = Ch56Domain.Code;
        def.bogeyName = "Heavy Tandem Skycrane";
        def.description =
            "Modular tandem-rotor heavy utility skycrane (3 crew: 2 pilots + 180° aft-facing crane operator). " +
            "Twin 4,650 kW FADEC turboshafts driving overlapping 17.60 m four-blade counter-rotating rotors (8,600 kW combining gearbox, " +
            "5,100 kW single-engine OEI hover), hydraulic kneeling quadricycle straddle gear (-0.85 m crane-free docking, cruise semi-tuck), " +
            "and an 8.60 m universal ISO-20 under-spine bay that swaps between Bare 11.5t Sling, Cargo RO-RO Hold (UnitCargo), 24-Troop Air-Assault/CSAR, " +
            "Mobile FARP & Tanker, 30mm Heavy Gunship, and 360° AESA EW / 12-Tube Drone Hive while dynamically unlocking matching stub-wing hardpoints.";
        def.radarSize = Ch56Domain.RadarSizeBare;
        def.armorTier = Ch56Domain.ArmorTier; // 1.0f mandatory (toughen via ArmorProperties only)
        def.value = Ch56Domain.ValueCredits;
        def.length = Ch56Domain.LengthHullM;
        def.width = Ch56Domain.WidthTurningM;
        def.height = Ch56Domain.HeightOverallM;
        def.restRotation = Vector3.zero;
        def.spawnOffset = new Vector3(0f, Ch56Domain.SpawnOffsetY + 0.03f, 0f);
        def.unitPrefab = prefab;

        if (def.aircraftInfo != null)
        {
            def.aircraftInfo.emptyWeight = Ch56Domain.EmptyMassKg;
            def.aircraftInfo.maxWeight = Ch56Domain.MtowKg;
            def.aircraftInfo.maxSpeed = Ch56Domain.MaxSpeedKmh;
            def.aircraftInfo.stallSpeed = 0f;
            def.aircraftInfo.maneuverability = Ch56Domain.Maneuverability;
        }

        AircraftParameters parameters = Object.Instantiate(donor.aircraftParameters);
        parameters.name = Key + "_Parameters";
        parameters.aircraftName = Ch56Domain.UnitName;
        parameters.rankRequired = Ch56Domain.RankRequired;
        parameters.aircraftGLimit = Ch56Domain.AircraftGLimit;
        parameters.DefaultFuelLevel = 1f;
        parameters.maxSpeed = Ch56Domain.MaxSpeedMs;
        parameters.takeoffSpeed = 0f;
        parameters.takeoffDistance = 0f;
        parameters.verticalLanding = true;
        parameters.approachSpeed = 30f;
        parameters.landingSpeed = 16f;
        parameters.shortLandingSpeed = 12f;
        parameters.minimumRadarAlt = 25f;
        parameters.cruiseThrottle = 0.72f;
        parameters.hoverTiltFactor = 0.60f;
        parameters.airfoils = donor.aircraftParameters != null ? donor.aircraftParameters.airfoils : null;
        ConfigureLiveries(parameters, donor.aircraftParameters);
        def.aircraftParameters = parameters;

        Aircraft aircraft = prefab.GetComponent<Aircraft>();
        ((Unit)aircraft).definition = def;
        Definition = def;

        Dictionary<string, Transform> nodes = Ch56BundleAssets.InstallModel(aircraft);
        Dictionary<string, AeroPart> parts = RefitAirframe(aircraft, nodes, out AudioClip breakClip, out GameObject detachSmokePrefab);
        Ch56BundleAssets.RefitMaterials(aircraft, nodes);
        (RotorShaft fwdShaft, RotorShaft aftShaft, Transmission xmsn, TurbineEngine[] engines, Renderer fwdBlur, Renderer aftBlur) =
            RefitTandemPropulsion(aircraft, parts, nodes);
        (LandingGear[] landingGears, Transform[] gearLegs, Transform[] gearCasts, AeroPart[] gearParts) =
            RefitStraddleGear(aircraft, parts, nodes);
        (Transform pilotCam, Transform craneCam) = RefitCockpitAndSensors(aircraft, parameters, parts, nodes);

        Ch56WeaponStores.EnsureBuilt(encyclopedia, prefabHolder.transform);
        Ch56WeaponStores.Refit(encyclopedia, aircraft, parameters, parts, nodes);

        TandemRotorMixer mixer = prefab.AddComponent<TandemRotorMixer>();
        mixer.Configure(
            aircraft, fwdShaft, aftShaft, xmsn, engines,
            landingGears, gearLegs, gearCasts, gearParts,
            pilotCam, craneCam, fwdBlur, aftBlur);
        mixer.ConfigureCockpitControls(
            ResolveFirstNode(nodes, "PilotCyclic_Pivot", "Stick"),
            ResolveFirstNode(nodes, "CopilotCyclic_Pivot"),
            ResolveFirstNode(nodes, "PilotCollective_Pivot", "Throttle"),
            ResolveFirstNode(nodes, "CopilotCollective_Pivot"),
            ResolveFirstNode(nodes, "PilotPedal_L"),
            ResolveFirstNode(nodes, "PilotPedal_R"),
            ResolveFirstNode(nodes, "CopilotPedal_L"),
            ResolveFirstNode(nodes, "CopilotPedal_R"),
            ResolveFirstNode(nodes, "CraneStick_Pivot", "CraneHoverStick"),
            ResolveFirstNode(nodes, "CraneHoistLever_Pivot"),
            ResolveFirstNode(nodes, "PowerLever_Pivot", "PowerLever_L", "FADEC_Lever_L", "PowerLeverL_Pivot"),
            ResolveFirstNode(nodes, "PowerLever_R", "FADEC_Lever_R", "PowerLeverR_Pivot"));

        nodes.TryGetValue("PodUmbilical", out Transform umbilical);
        nodes.TryGetValue("Hardpoint_PodBay", out Transform podBay);
        nodes.TryGetValue("SlingWinch_Hook", out Transform slingHookNode);
        Transform[] lockJaws = ResolveNodes(nodes, "PodLock_FL", "PodLock_FR", "PodLock_RL", "PodLock_RR");
        Ch56PodController podCtrl = prefab.AddComponent<Ch56PodController>();
        podCtrl.Configure(aircraft, umbilical, lockJaws, podBay, slingHookNode);

        Ch56Damage damageCtrl = prefab.AddComponent<Ch56Damage>();
        damageCtrl.Bind(aircraft, parts, nodes, engines, mixer, podCtrl, breakClip, detachSmokePrefab);

        AirframeEffects.ShowDonorParticles(aircraft);
        AirframeHitboxes.Wire(aircraft);
        prefab.AddComponent<Ch56CollisionFilter>().Configure(aircraft);

        float totalMass = 0f;
        foreach (UnitPart part in prefab.GetComponentsInChildren<UnitPart>(true))
            if (part != null) totalMass += part.mass;
        if (totalMass > 1000f) def.mass = totalMass;
    }

    private static void ConfigureLiveries(AircraftParameters parameters, AircraftParameters donor)
    {
        if (parameters == null) return;
        Faction bdf = null;
        Faction pala = null;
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
            new AircraftParameters.Livery { name = Ch56Domain.LiveryDisplayNames[0], faction = bdf, assetReference = baseRef },
            new AircraftParameters.Livery { name = Ch56Domain.LiveryDisplayNames[1], faction = pala, assetReference = baseRef },
            new AircraftParameters.Livery { name = Ch56Domain.LiveryDisplayNames[2], faction = pala, assetReference = baseRef },
            new AircraftParameters.Livery { name = Ch56Domain.LiveryDisplayNames[3], faction = null, assetReference = baseRef },
            new AircraftParameters.Livery { name = Ch56Domain.LiveryDisplayNames[4], faction = null, assetReference = baseRef },
            new AircraftParameters.Livery { name = Ch56Domain.LiveryDisplayNames[5], faction = null, assetReference = baseRef },
        };
    }

    private static Dictionary<string, AeroPart> RefitAirframe(
        Aircraft aircraft,
        Dictionary<string, Transform> nodes,
        out AudioClip breakClip,
        out GameObject detachSmokePrefab)
    {
        var donorParts = new List<AeroPart>(aircraft.GetComponentsInChildren<AeroPart>(true));
        AeroPart rootAero = aircraft.GetComponent<AeroPart>();
        if (rootAero == null && donorParts.Count > 0) rootAero = donorParts[0];
        if (rootAero == null) throw new InvalidOperationException("CH-56 donor UtilityHelo1 has no root AeroPart.");

        PreserveDonorSubsystems(aircraft, rootAero.transform);

        FuelTank donorTank = aircraft.GetComponentInChildren<FuelTank>(true);
        breakClip = null;
        detachSmokePrefab = null;
        GameObject[] fragMed = Array.Empty<GameObject>();
        GameObject[] fragSmall = Array.Empty<GameObject>();
        AudioClip canopyHit = null;
        for (int i = 0; i < donorParts.Count; i++)
        {
            AeroPart dp = donorParts[i];
            if (dp == null) continue;
            if (breakClip == null && dp.Joints != null)
            {
                for (int j = 0; j < dp.Joints.Length; j++)
                {
                    if (dp.Joints[j].breakSound != null) { breakClip = dp.Joints[j].breakSound; break; }
                }
            }
            if (dp.name.IndexOf("cockpit", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (canopyHit == null) canopyHit = dp.hitSound;
                if (fragSmall.Length == 0 && dp.disintegrationEffects != null && dp.disintegrationEffects.Length > 0)
                    fragSmall = dp.disintegrationEffects;
            }
            if (fragMed.Length == 0 && dp.disintegrationEffects != null && dp.disintegrationEffects.Length > 0 &&
                (dp.name.IndexOf("engine", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 dp.name.IndexOf("tail", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 dp.name.IndexOf("fuselage", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                fragMed = dp.disintegrationEffects;
            }
            if (fragSmall.Length == 0 && dp.disintegrationEffects != null && dp.disintegrationEffects.Length > 0)
                fragSmall = dp.disintegrationEffects;

            if (detachSmokePrefab == null && dp.damageEffects != null)
            {
                for (int e = 0; e < dp.damageEffects.Count; e++)
                {
                    DamageEffect de = dp.damageEffects[e];
                    if (de != null && de.prefab != null)
                    {
                        detachSmokePrefab = de.prefab;
                        break;
                    }
                }
            }
        }
        if (fragMed.Length == 0) fragMed = fragSmall;

        ArmorProperties baselineArmor = rootAero.armorProperties != null
            ? new ArmorProperties
            {
                pierceArmor = rootAero.armorProperties.pierceArmor,
                blastArmor = rootAero.armorProperties.blastArmor,
                fireArmor = rootAero.armorProperties.fireArmor,
                pierceTolerance = Mathf.Max(1f, rootAero.armorProperties.pierceTolerance),
                blastTolerance = Mathf.Max(1f, rootAero.armorProperties.blastTolerance),
                fireTolerance = Mathf.Max(1f, rootAero.armorProperties.fireTolerance),
                overpressureLimit = Mathf.Max(1f, rootAero.armorProperties.overpressureLimit),
            }
            : new ArmorProperties { pierceTolerance = 10f, blastTolerance = 10f, fireTolerance = 10f, overpressureLimit = 20f };

        var partByName = new Dictionary<string, AeroPart>(Ch56Domain.ExteriorParts.Length, StringComparer.Ordinal);
        partByName[Ch56Domain.ExteriorParts[0].Name] = rootAero;
        rootAero.name = Ch56Domain.ExteriorParts[0].Name;
        rootAero.parentUnit = aircraft;
        rootAero.Joints = Array.Empty<PartJoint>();

        for (int i = 1; i < Ch56Domain.ExteriorParts.Length; i++)
        {
            Ch56PartSpec spec = Ch56Domain.ExteriorParts[i];
            var go = new GameObject(spec.Name) { layer = rootAero.gameObject.layer };
            go.transform.SetParent(rootAero.transform, false);
            AeroPart part = go.AddComponent<AeroPart>();
            part.parentUnit = aircraft;
            part.hitSound = (spec.Name == "Fuselage_Cockpit" || spec.Name == "Canopy_Fwd") && canopyHit != null
                ? canopyHit
                : rootAero.hitSound;
            part.disintegrationEffects =
                spec.Name.StartsWith("EnginePod_", StringComparison.Ordinal) || spec.Name.StartsWith("Pylon_", StringComparison.Ordinal)
                    ? fragMed
                    : spec.Name.StartsWith("Gear_", StringComparison.Ordinal)
                        ? Array.Empty<GameObject>()
                        : fragSmall;
            part.disintegrateObjects = Array.Empty<GameObject>();
            partByName[spec.Name] = part;
        }

        for (int i = 0; i < Ch56Domain.ExteriorParts.Length; i++)
        {
            Ch56PartSpec spec = Ch56Domain.ExteriorParts[i];
            AeroPart part = partByName[spec.Name];
            Transform vis = nodes.TryGetValue(spec.Name, out Transform v) ? v : null;

            if (part != rootAero)
            {
                AeroPart parentPart = !string.IsNullOrEmpty(spec.ParentName) && partByName.TryGetValue(spec.ParentName, out AeroPart pr)
                    ? pr : rootAero;
                part.transform.SetParent(parentPart.transform, false);
                if (vis != null) part.transform.SetPositionAndRotation(vis.position, aircraft.transform.rotation);
            }

            part.parentUnit = aircraft;
            part.criticalPart = spec.Critical;
            part.mass = spec.MassKg;
            part.baseMass = spec.MassKg;
            part.hitPoints = 100f;
            part.centerOfLift = Vector3.zero;
            part.airflowChanneling = 0f;
            part.SetWingArea(spec.WingArea);
            part.dragArea = spec.DragArea;
            part.structuralThreshold = part == rootAero ? 0f : (spec.Critical ? 12f : 22f);
            part.integrityThreshold = -50f;
            part.collisionExtents = Vector3.one * 0.45f;

            // Selectively toughen cockpit/spine/sync-shaft/pylons/nacelles via pierceTolerance & blastTolerance (NEVER armorTier).
            part.armorProperties = new ArmorProperties
            {
                pierceArmor = baselineArmor.pierceArmor * spec.PierceFactor,
                blastArmor = baselineArmor.blastArmor,
                fireArmor = baselineArmor.fireArmor * spec.FireFactor,
                pierceTolerance = baselineArmor.pierceTolerance * spec.PierceFactor,
                blastTolerance = baselineArmor.blastTolerance * spec.BlastFactor,
                fireTolerance = baselineArmor.fireTolerance * spec.FireFactor,
                overpressureLimit = baselineArmor.overpressureLimit * spec.BlastFactor,
            };
            bool isGearPart = spec.Name.StartsWith("Gear_", StringComparison.Ordinal);
            if (isGearPart)
                part.impactDamage = null;
            else if (rootAero.impactDamage != null)
                part.impactDamage = new ImpactDamage
                {
                    threshold = Mathf.Max(rootAero.impactDamage.threshold, 14f),
                    multiplier = rootAero.impactDamage.multiplier,
                };

            if (vis != null && part != rootAero) vis.SetParent(part.transform, true);
            else if (vis != null && part == rootAero && vis.parent != rootAero.transform) vis.SetParent(rootAero.transform, true);

            part.liftNormal = CreateAlignedLiftNormal(part, aircraft.transform.rotation);
            if (vis != null) AttachCollidersAndLods(part, vis, nodes, upperStrutColliderOnly: isGearPart);

            if (part == rootAero)
            {
                part.Joints = Array.Empty<PartJoint>();
            }
            else
            {
                AeroPart parentPart = !string.IsNullOrEmpty(spec.ParentName) && partByName.TryGetValue(spec.ParentName, out AeroPart pr)
                    ? pr : rootAero;
                var anchorGo = new GameObject(spec.Name + "_JointAnchor");
                anchorGo.transform.SetParent(part.transform, false);
                anchorGo.transform.SetPositionAndRotation(part.transform.position, aircraft.transform.rotation);
                float breakForce = spec.Critical ? 3500000f : 1800000f;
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
                        breakSound = breakClip,
                    },
                };
            }
        }

        // Remove leftover donor ControlSurfacePhysics, ControlSurface, CargoRamp, BayDoor, Airbrake components
        // whose serialized part references belong to donor UtilityHelo1 parts we are removing below.
        foreach (ControlSurfacePhysics csp in aircraft.GetComponentsInChildren<ControlSurfacePhysics>(true))
            if (csp != null) Object.DestroyImmediate(csp);
        foreach (ControlSurface cs in aircraft.GetComponentsInChildren<ControlSurface>(true))
            if (cs != null) Object.DestroyImmediate(cs);
        foreach (CargoRamp cr in aircraft.GetComponentsInChildren<CargoRamp>(true))
            if (cr != null) Object.DestroyImmediate(cr);
        foreach (BayDoor bd in aircraft.GetComponentsInChildren<BayDoor>(true))
            if (bd != null) Object.DestroyImmediate(bd);
        foreach (Airbrake ab in aircraft.GetComponentsInChildren<Airbrake>(true))
            if (ab != null) Object.DestroyImmediate(ab);

        // Remove leftover donor AeroParts that are not part of our 23-part CH-56 hierarchy.
        for (int i = 0; i < donorParts.Count; i++)
        {
            AeroPart unused = donorParts[i];
            if (unused == null || unused == rootAero) continue;
            foreach (Collider c in unused.GetComponents<Collider>())
                if (c != null) Object.DestroyImmediate(c);
            Object.DestroyImmediate(unused);
        }

        ParentSpecEmpties(partByName, nodes);
        InstallFuelTanks(partByName, donorTank, aircraft);
        return partByName;
    }

    private static void PreserveDonorSubsystems(Aircraft aircraft, Transform root)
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

    private static void ParentSpecEmpties(Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        void Move(string nodeName, string partName)
        {
            if (nodes.TryGetValue(nodeName, out Transform t) && t != null &&
                parts.TryGetValue(partName, out AeroPart p) && p != null)
                t.SetParent(p.transform, true);
        }

        Move("Hardpoint_PodBay", "Fuselage_Spine");
        Move("PodLock_FL", "Fuselage_Spine");
        Move("PodLock_FR", "Fuselage_Spine");
        Move("PodLock_RL", "Fuselage_Spine");
        Move("PodLock_RR", "Fuselage_Spine");
        Move("PodUmbilical", "Fuselage_Spine");
        Move("SlingWinch_Hook", "Fuselage_Spine");
        Move("HoistDrum_Fwd", "Fuselage_Spine");
        Move("HoistDrum_Aft", "Fuselage_Spine");
        Move("Dorsal_DIRCM", "SyncShaft_Dorsal");
        Move("Hardpoint_StubL1", "StubWing_L");
        Move("Hardpoint_StubL2", "StubWing_L");
        Move("Hardpoint_StubR1", "StubWing_R");
        Move("Hardpoint_StubR2", "StubWing_R");
        Move("Chin_EOIR", "Fuselage_Cockpit");
        Move("CamPoint_Pilot", "Fuselage_Cockpit");
        Move("CamPoint_Crane", "Fuselage_Cockpit");
        Move("IRTransform_L", "EnginePod_L");
        Move("IRTransform_R", "EnginePod_R");
        Move("LG_FL_Mount", "Sponson_FL");
        Move("LG_FR_Mount", "Sponson_FR");
        Move("LG_RL_Mount", "Sponson_RL");
        Move("LG_RR_Mount", "Sponson_RR");
    }

    private static void InstallFuelTanks(Dictionary<string, AeroPart> parts, FuelTank donorTank, Aircraft aircraft)
    {
        if (donorTank == null) return;
        List<FuelTank> existingList = aircraft.GetFuelTanks();
        if (existingList != null) existingList.Clear();

        var created = new List<FuelTank>(Ch56Domain.FuelTanks.Length);
        for (int i = 0; i < Ch56Domain.FuelTanks.Length; i++)
        {
            Ch56TankSpec spec = Ch56Domain.FuelTanks[i];
            if (!parts.TryGetValue(spec.HostPartName, out AeroPart host) || host == null) continue;
            FuelTank ft = host.gameObject.AddComponent<FuelTank>();
            ft.leakThreshold = donorTank.leakThreshold;
            ft.leakPerHP = donorTank.leakPerHP;
            ft.maxLeakRate = donorTank.maxLeakRate;
            ft.ruptureGMin = donorTank.ruptureGMin;
            ft.ruptureGMax = donorTank.ruptureGMax;
            ft.ignitionGMin = donorTank.ignitionGMin;
            ft.ignitionGMax = donorTank.ignitionGMax;
            ft.ignitionBlastMin = donorTank.ignitionBlastMin;
            ft.ignitionBlastMax = donorTank.ignitionBlastMax;
            ft.ignitionPierceMin = donorTank.ignitionPierceMin;
            ft.ignitionPierceMax = donorTank.ignitionPierceMax;
            ft.fireIntensity = donorTank.fireIntensity;
            ft.fireEffect = donorTank.fireEffect;
            ft.fireball = donorTank.fireball;
            ft.leakEffect = donorTank.leakEffect;
            ft.aircraft = aircraft;
            ft.part = host;
            ft.fuelCapacity = spec.CapacityKg;
            ft.fuelMass = spec.CapacityKg;
            created.Add(ft);
        }

        foreach (FuelTank old in aircraft.GetComponentsInChildren<FuelTank>(true))
            if (old != null && !created.Contains(old)) Object.DestroyImmediate(old);
        aircraft.RecalcFuelCapacity();
    }

    private static (RotorShaft fwdShaft, RotorShaft aftShaft, Transmission xmsn, TurbineEngine[] engines, Renderer fwdBlur, Renderer aftBlur) RefitTandemPropulsion(
        Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        // Strip UtilityHelo1's compound pusher-prop controller and any tail ducted fan.
        foreach (CompoundHeloController chc in aircraft.GetComponentsInChildren<CompoundHeloController>(true))
            if (chc != null) Object.DestroyImmediate(chc);
        foreach (DuctedFan fan in aircraft.GetComponentsInChildren<DuctedFan>(true))
            if (fan != null) Object.DestroyImmediate(fan);

        AeroPart rootPart = parts["Fuselage_Spine"];
        AeroPart fwdPylon = parts.TryGetValue("Pylon_Fwd", out AeroPart pf) ? pf : rootPart;
        AeroPart aftPylon = parts.TryGetValue("Pylon_Aft", out AeroPart pa) ? pa : rootPart;
        AeroPart engPodL = parts.TryGetValue("EnginePod_L", out AeroPart el) ? el : aftPylon;
        AeroPart engPodR = parts.TryGetValue("EnginePod_R", out AeroPart er) ? er : aftPylon;

        // Twin 4,650 kW FADEC turboshafts mounted in EnginePod_L / EnginePod_R feeding the shared Transmission.
        TurbineEngine[] existingEngines = aircraft.GetComponentsInChildren<TurbineEngine>(true);
        var boundEngines = new List<TurbineEngine>(2);
        if (existingEngines != null && existingEngines.Length > 0)
        {
            boundEngines.Add(existingEngines[0]);
            if (existingEngines.Length > 1 && existingEngines[1] != null)
            {
                boundEngines.Add(existingEngines[1]);
            }
            else if (existingEngines[0] != null)
            {
                GameObject copy = Object.Instantiate(existingEngines[0].gameObject, aftPylon.transform, false);
                copy.name = "TurbineEngine_R";
                TurbineEngine second = copy.GetComponent<TurbineEngine>();
                if (second != null) boundEngines.Add(second);
            }
        }

        float maxFuelPerSecPerEngine = (Ch56Domain.EngineMaxKw * Ch56Domain.SfcKgPerKwh) / 3600f;
        for (int i = 0; i < boundEngines.Count; i++)
        {
            TurbineEngine eng = boundEngines[i];
            if (eng == null) continue;
            bool isPort = i == 0;
            AeroPart pod = isPort ? engPodL : engPodR;
            Transform irTf = nodes.TryGetValue(isPort ? "IRTransform_L" : "IRTransform_R", out Transform ir) && ir != null ? ir : pod.transform;
            if (i == 0)
            {
                Debug.Log("[CH56] Donor TurbineEngine: maxPower=" + eng.maxPower + " W, maxRPM=" + eng.maxRPM +
                          ", minRPM=" + eng.minRPM + ", startupTime=" + eng.startupTime + ", spoolUpTime=" + eng.spoolUpTime);
            }
            eng.transform.SetParent(pod.transform, false);
            eng.transform.SetPositionAndRotation(irTf.position, aircraft.transform.rotation);
            eng.aircraft = aircraft;
            // TurbineEngine.maxPower and RotorShaft.nominalPower are in SI WATTS (N*m = W / rad/s).
            eng.maxPower = Ch56Domain.EngineMaxKw * 1000f;
            eng.altAdjustedMaxPower = eng.maxPower;
            eng.hasFuel = true;
            eng.startupTime = Mathf.Min(eng.startupTime > 0f ? eng.startupTime : 5f, 5f);
            eng.spoolUpTime = Mathf.Min(eng.spoolUpTime > 0f ? eng.spoolUpTime : 2.5f, 2.5f);
            eng.maxFuelConsumption = maxFuelPerSecPerEngine;
            eng.IRSourceTransform = irTf;
            eng.failureTransform = irTf;
            eng.criticalParts = new UnitPart[] { pod, aftPylon };
            eng.powerAltitudeCurve = new AnimationCurve(
                new Keyframe(0f, 1.00f),
                new Keyframe(1.22f, 0.88f), // 4,000 ft hot-day HOGE retention
                new Keyframe(4.0f, 0.62f),
                new Keyframe(7.5f, 0.25f));
        }

        Transmission xmsn = aircraft.GetComponentInChildren<Transmission>(true);
        if (xmsn != null && boundEngines.Count > 0)
        {
            var srcObjs = new GameObject[boundEngines.Count];
            for (int i = 0; i < boundEngines.Count; i++) srcObjs[i] = boundEngines[i].gameObject;
            xmsn.powerSources = srcObjs;
            xmsn.transform.SetParent(aftPylon.transform, false);
        }

        // Dual counter-rotating tandem RotorShafts: Rotor_Fwd (+3.5 deg fwd tilt, CW) on Pylon_Fwd & Rotor_Aft (+2.5 deg, CCW) on Pylon_Aft.
        RotorShaft[] shafts = aircraft.GetComponentsInChildren<RotorShaft>(true);
        RotorShaft fwdShaft = null;
        RotorShaft aftShaft = null;
        if (shafts != null && shafts.Length > 0)
        {
            fwdShaft = shafts[0];
            if (shafts.Length > 1 && shafts[1] != null)
            {
                aftShaft = shafts[1];
            }
            else if (fwdShaft != null)
            {
                GameObject aftGo = Object.Instantiate(fwdShaft.gameObject, aftPylon.transform, false);
                aftGo.name = "RotorShaft_Aft";
                aftShaft = aftGo.GetComponent<RotorShaft>();
            }
        }

        // Synchronize identical aerodynamic parameters across coaxial donor shafts (hub_L & hub_U)
        // so forward CW and aft CCW tandem rotors produce symmetrical thrust at equal collective.
        float canonicalLift = 0f;
        if (fwdShaft != null && aftShaft != null)
        {
            canonicalLift = Mathf.Max(fwdShaft.liftNumber, aftShaft.liftNumber);
            RotorShaft refShaft = aftShaft.liftNumber >= fwdShaft.liftNumber ? aftShaft : fwdShaft;
            RotorShaft otherShaft = refShaft == aftShaft ? fwdShaft : aftShaft;
            otherShaft.collectiveTravel = refShaft.collectiveTravel;
            otherShaft.collectiveMin = refShaft.collectiveMin;
            otherShaft.cyclicTravel = refShaft.cyclicTravel;
            otherShaft.washout = refShaft.washout;
            otherShaft.stallAngle = refShaft.stallAngle;
            otherShaft.dragBase = refShaft.dragBase;
            otherShaft.dragExponent = refShaft.dragExponent;
            otherShaft.bladeMass = refShaft.bladeMass;
            otherShaft.flapSpringUp = refShaft.flapSpringUp;
            otherShaft.flapSpringDown = refShaft.flapSpringDown;
            otherShaft.flapDamp = refShaft.flapDamp;
            otherShaft.shaftFriction = refShaft.shaftFriction;
            otherShaft.maxInputRate = refShaft.maxInputRate;
        }
        else if (fwdShaft != null)
        {
            canonicalLift = fwdShaft.liftNumber;
        }

        ConfigureRotorShaft(aircraft, fwdShaft, fwdPylon, xmsn, nodes, "Rotor_Fwd", Ch56Domain.FwdHubTiltDeg, RotorShaft.TurnDirection.clockwise, 0f, 0f, canonicalLift);
        ConfigureRotorShaft(aircraft, aftShaft, aftPylon, xmsn, nodes, "Rotor_Aft", Ch56Domain.AftHubTiltDeg, RotorShaft.TurnDirection.anticlockwise, 0f, 45f, canonicalLift);

        HeloControlsFilter filter = aircraft.GetComponentInChildren<HeloControlsFilter>(true);
        if (filter != null)
        {
            filter.tailRotor = null;
            if (fwdShaft != null) filter.rotorShaft = fwdShaft;
            if (filter.heloFlyByWire != null)
            {
                filter.heloFlyByWire.Enabled = true;
                filter.heloFlyByWire.gLimit = Ch56Domain.AircraftGLimit;
                filter.heloFlyByWire.maxAngularVel = new Vector3(0.95f, 1.35f, 1.25f);
                filter.heloFlyByWire.dFactor = new Vector3(0.025f, 0.020f, 0.025f);
                filter.heloFlyByWire.yawWeathervaneStrength = 0.45f;
                filter.heloFlyByWire.yawWeathervaneMinSpeed = 30f;
                filter.heloFlyByWire.yawWeathervaneMaxSpeed = 65f;
            }
        }

        AutopilotHelo apHelo = aircraft.GetComponentInChildren<AutopilotHelo>(true);
        if (apHelo != null)
        {
            apHelo.compoundHelo = false;
            apHelo.tailRotor = null;
            apHelo.maxTilt = 0.36f;
            if (fwdShaft != null && aftShaft != null)
                apHelo.rotorShafts = new[] { fwdShaft, aftShaft };
            else if (fwdShaft != null)
                apHelo.rotorShafts = new[] { fwdShaft };
            if (apHelo.hoverController != null)
                apHelo.hoverController.hoverThrottle = 0.56f;
        }

        // Wire Downwash sources to both forward & aft rotor shafts when donor has Downwash.
        Downwash downwash = aircraft.GetComponentInChildren<Downwash>(true);
        if (downwash != null && fwdShaft != null && aftShaft != null && downwash.downwashSources != null && downwash.downwashSources.Length > 0)
        {
            var srcTemplate = downwash.downwashSources[0];
            if (srcTemplate != null)
            {
                var fwdCast = new GameObject("DownwashCast_Fwd").transform;
                fwdCast.SetParent(fwdShaft.transform, false);
                fwdCast.localRotation = Quaternion.Euler(-90f, 0f, 0f);

                var aftCast = new GameObject("DownwashCast_Aft").transform;
                aftCast.SetParent(aftShaft.transform, false);
                aftCast.localRotation = Quaternion.Euler(-90f, 0f, 0f);

                var s0 = new Downwash.DownwashSource
                {
                    thrustSourceObject = fwdShaft.gameObject,
                    castTransform = fwdCast,
                    maxThrust = 165000f,
                };
                var s1 = new Downwash.DownwashSource
                {
                    thrustSourceObject = aftShaft.gameObject,
                    castTransform = aftCast,
                    maxThrust = 165000f,
                };
                downwash.downwashSources = new[] { s0, s1 };
            }
        }

        Renderer fwdBlur = nodes.TryGetValue("Rotor_Fwd_Blur", out Transform fbt) && fbt != null ? fbt.GetComponent<Renderer>() : null;
        Renderer aftBlur = nodes.TryGetValue("Rotor_Aft_Blur", out Transform abt) && abt != null ? abt.GetComponent<Renderer>() : null;
        if (fwdBlur != null) fwdBlur.enabled = false;
        if (aftBlur != null) aftBlur.enabled = false;

        return (fwdShaft, aftShaft, xmsn, boundEngines.ToArray(), fwdBlur, aftBlur);
    }

    private static void ConfigureRotorShaft(
        Aircraft aircraft,
        RotorShaft shaft,
        AeroPart pylonPart,
        Transmission xmsn,
        Dictionary<string, Transform> nodes,
        string emptyName,
        float forwardTiltDeg,
        RotorShaft.TurnDirection dir,
        float yawCollective,
        float phaseOffsetDeg,
        float canonicalDonorLift)
    {
        if (shaft == null || pylonPart == null) return;
        RotorShaft.TurnDirection donorDir = shaft.turnDirection;
        float donorPhaseLag = shaft.phaseLag;
        float donorPower = shaft.nominalPower;
        float donorRpm = shaft.nominalRPM;
        float donorRadius = shaft.bladeLength;
        float donorLift = canonicalDonorLift > 0f ? canonicalDonorLift : shaft.liftNumber;
        int bladeCount = shaft.rotors != null ? shaft.rotors.Length : 0;
        Debug.Log("[CH56] Donor RotorShaft (" + emptyName + "/" + shaft.name + "): blades=" + bladeCount +
                  ", dir=" + donorDir + "->" + dir + ", phaseLag=" + donorPhaseLag +
                  ", power=" + donorPower + " W, rpm=" + donorRpm + ", R=" + donorRadius +
                  ", lift=" + shaft.liftNumber + " (canon=" + donorLift + "), collTravel=" + shaft.collectiveTravel +
                  ", collMin=" + shaft.collectiveMin + ", washout=" + shaft.washout + ", stall=" + shaft.stallAngle);

        shaft.aircraft = aircraft;
        shaft.unitPart = pylonPart;
        if (xmsn != null) shaft.transmission = xmsn;
        shaft.turnDirection = dir;
        // RotorShaft.Awake rotates swashPlate by (0, phaseLag, 0) without multiplying by directionMult;
        // negate phaseLag when reversing spin direction so CCW Rotor_Aft cyclic pitch & roll match CW Rotor_Fwd!
        if (dir != donorDir)
            shaft.phaseLag = -donorPhaseLag;
        shaft.bladeLength = Ch56Domain.RotorRadiusM;
        shaft.nominalRPM = Ch56Domain.NominalRpm;
        // RotorShaft.nominalPower is in SI WATTS (N*m = W / rad/s); 8,600 kW combining gearbox = 4.3 MW per shaft.
        shaft.nominalPower = Ch56Domain.TransmissionTakeoffKw * 1000f * 0.5f;
        shaft.torqueLimit = Mathf.Max(shaft.torqueLimit, 380000f);
        // SwashRotor.SampleForces normalizes radial samples by originalLength (bladeLength scales tip speed only, not chord/area).
        // Scale liftNumber to 1.60x donor UH-90 for 17.6 m heavy-lift BERP blades (~0.52 hover collective at 20 t, full climb to 26.5 t MTOW).
        if (donorLift > 0f)
            shaft.liftNumber = donorLift * 1.60f;
        shaft.yawCollective = yawCollective;
        shaft.rotorHinges = Array.Empty<RotorShaft.RotorHinge>();

        if (shaft.rotors != null)
        {
            for (int i = 0; i < shaft.rotors.Length; i++)
            {
                SwashRotor sw = shaft.rotors[i];
                if (sw == null) continue;
                sw.aircraft = aircraft;
                foreach (Renderer r in sw.GetComponentsInChildren<Renderer>(true))
                    if (r != null) r.enabled = false;
            }
        }

        Transform hubNode = nodes.TryGetValue(emptyName, out Transform h) ? h : null;
        shaft.transform.SetParent(pylonPart.transform, false);
        shaft.transform.localScale = Vector3.one;
        Vector3 worldPos = hubNode != null ? hubNode.position : pylonPart.transform.position;
        // Forward tilt (+X pitch forward in Unity: nose +Z, up +Y -> positive X rotation tilts +Y forward toward +Z).
        shaft.transform.SetPositionAndRotation(worldPos, aircraft.transform.rotation * Quaternion.Euler(forwardTiltDeg, 0f, 0f));

        // Attach authored hub/blade meshes onto shaft.hubRotator so native RotorShaft.AnimateRotor spins them smoothly.
        if (hubNode != null && shaft.hubRotator != null)
        {
            shaft.hubRotator.localScale = Vector3.one;
            if (Mathf.Abs(phaseOffsetDeg) > 0.01f)
                shaft.hubRotator.localEulerAngles = new Vector3(0f, phaseOffsetDeg, 0f);
            bool hasAuthoredRenderers = hubNode.GetComponentsInChildren<Renderer>(true).Length > 0;
            if (hasAuthoredRenderers)
            {
                foreach (Renderer r in shaft.hubRotator.GetComponentsInChildren<Renderer>(true))
                    if (r != null) r.enabled = false;
                hubNode.SetParent(shaft.hubRotator, true);
            }
        }
    }

    private static (LandingGear[] landingGears, Transform[] gearLegs, Transform[] gearCasts, AeroPart[] gearParts) RefitStraddleGear(
        Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        string[] gearNames = { "Gear_FL", "Gear_FR", "Gear_RL", "Gear_RR" };
        string[] mountNames = { "LG_FL_Mount", "LG_FR_Mount", "LG_RL_Mount", "LG_RR_Mount" };
        string[] sponsonNames = { "Sponson_FL", "Sponson_FR", "Sponson_RL", "Sponson_RR" };

        LandingGear[] donorGears = aircraft.GetComponentsInChildren<LandingGear>(true);
        var legs = new List<LandingGear>(4);
        if (donorGears != null)
        {
            for (int i = 0; i < donorGears.Length; i++)
            {
                LandingGear g = donorGears[i];
                if (g == null) continue;
                if (legs.Count < 4) legs.Add(g);
                else Object.DestroyImmediate(g.gameObject);
            }
            while (legs.Count > 0 && legs.Count < 4)
            {
                GameObject clone = Object.Instantiate(legs[legs.Count - 1].gameObject, aircraft.transform, false);
                clone.name = "CH56_Gear_" + legs.Count;
                LandingGear clonedLg = clone.GetComponent<LandingGear>();
                if (clonedLg != null) legs.Add(clonedLg);
                else break;
            }
        }

        const float wheelRadius = 0.42f;
        const float travel = 0.60f;
        var legTransforms = new Transform[4];
        var castTransforms = new Transform[4];
        var gearAeroList = new AeroPart[4];

        for (int i = 0; i < 4; i++)
        {
            parts.TryGetValue(gearNames[i], out AeroPart gearPart);
            parts.TryGetValue(sponsonNames[i], out AeroPart sponsonPart);
            nodes.TryGetValue(mountNames[i], out Transform mountTf);
            gearAeroList[i] = gearPart;
            legTransforms[i] = gearPart != null ? gearPart.transform : mountTf;

            if (i >= legs.Count || legs[i] == null) continue;
            LandingGear lg = legs[i];
            AeroPart owner = sponsonPart != null ? sponsonPart : parts["Fuselage_Spine"];
            Transform ownerTf = owner.transform;
            Vector3 mountWorld = mountTf != null ? mountTf.position : (gearPart != null ? gearPart.transform.position : ownerTf.position);

            // Destroy ALL donor colliders (including any mirrored negative-scale BoxCollider!) and hide donor meshes.
            foreach (Collider oldCol in lg.GetComponentsInChildren<Collider>(true))
                if (oldCol != null) Object.DestroyImmediate(oldCol);
            foreach (Renderer oldRen in lg.GetComponentsInChildren<Renderer>(true))
                if (oldRen != null) oldRen.enabled = false;

            // Measure exact wheel axle center in world space from the authored Gear_* mesh bounds (tires sit at -3.25 m).
            Vector3 wheelWorld = ResolveGearWheelCenter(aircraft, gearPart, mountWorld, wheelRadius);

            string tag = gearNames[i];
            int layer = ownerTf.gameObject.layer;

            var mountGo = new GameObject("Ch56GearMount_" + tag) { layer = layer };
            Transform mount = mountGo.transform;
            mount.SetParent(ownerTf, false);
            mount.localScale = Vector3.one;
            mount.SetPositionAndRotation(mountWorld, aircraft.transform.rotation);

            var hingeGo = new GameObject("Ch56GearHinge_" + tag) { layer = layer };
            Transform hinge = hingeGo.transform;
            hinge.SetParent(mount, false);
            hinge.localScale = Vector3.one;

            lg.transform.SetParent(hinge, false);
            lg.transform.localScale = Vector3.one;
            lg.transform.SetPositionAndRotation(hinge.position, aircraft.transform.rotation);

            // Cast point sits (travel - wheelRadius) above axle center so linecast of length `travel` touches exact tire bottom.
            var stopGo = new GameObject("Ch56BumpStop_" + tag) { layer = layer };
            Transform stop = stopGo.transform;
            stop.SetParent(hinge, false);
            stop.localScale = Vector3.one;
            stop.SetPositionAndRotation(wheelWorld + aircraft.transform.up * (travel - wheelRadius), aircraft.transform.rotation);

            var unsprungGo = new GameObject("Ch56Unsprung_" + tag) { layer = layer };
            Transform unsprung = unsprungGo.transform;
            unsprung.SetParent(hinge, false);
            unsprung.localScale = Vector3.one;
            unsprung.SetPositionAndRotation(wheelWorld, aircraft.transform.rotation);

            var axleGo = new GameObject("Ch56Axle_" + tag) { layer = layer };
            Transform axle = axleGo.transform;
            axle.SetParent(unsprung, false);
            axle.localScale = Vector3.one;
            axle.SetPositionAndRotation(wheelWorld, aircraft.transform.rotation);

            var spinGo = new GameObject("Ch56WheelSpin_" + tag) { layer = layer };
            Transform spin = spinGo.transform;
            spin.SetParent(axle, false);
            spin.localScale = Vector3.one;
            spin.SetPositionAndRotation(wheelWorld, aircraft.transform.rotation);

            BoxCollider breakCol = unsprungGo.AddComponent<BoxCollider>();
            breakCol.size = new Vector3(0.45f, wheelRadius * 2f, wheelRadius * 2f);
            breakCol.enabled = false;

            lg.aircraft = aircraft;
            lg.attachedPart = owner;
            lg.gearHinge = hinge;
            lg.bumpStop = stopGo;
            lg.castPoint = stop;
            lg.unsprung = unsprungGo;
            lg.axle = axle;
            lg.wheels = new[] { spin };
            lg.wheelRadius = wheelRadius;
            lg.suspensionTravel = travel;
            lg.maxCompression = 0.56f;
            lg.springRate = 340000f;
            lg.dampingRate = 76000f;
            lg.gearCollider = breakCol;
            lg.steering = i < 2; // Forward pair steers for tight ramp/deck maneuvering.
            lg.steeringLock = i < 2 ? 32f : 0f;
            lg.steeringSpeed = i < 2 ? 60f : 0f;
            lg.braked = i >= 2;
            lg.differentialBrakeFactor = (i == 0 || i == 2) ? -1f : 1f;
            lg.hingeFoldMotion = Vector3.zero;
            lg.foldDegrees = 0f;
            lg.foldSpeed = 90f;
            lg.strutRotationTransform = axle;
            lg.strutRotation = 0f;
            lg.extendedDrag = owner.dragArea + 0.08f;
            lg.joints = Array.Empty<LandingGear.IKJoint>();
            lg.movingParts = Array.Empty<GearPart>();
            lg.gearDoors = new List<LandingGear.GearDoor>();
            if (lg.dust != null)
            {
                lg.dust.transform.SetParent(unsprung, false);
                lg.dust.transform.localScale = Vector3.one;
                lg.dust.transform.localPosition = Vector3.down * wheelRadius;
                if (lg.dust.TryGetComponent(out ParticleSystemRenderer dustRen) && dustRen != null)
                    dustRen.enabled = true;
            }

            castTransforms[i] = stop;
        }

        return (legs.ToArray(), legTransforms, castTransforms, gearAeroList);
    }

    private static Vector3 ResolveGearWheelCenter(Aircraft aircraft, AeroPart gearPart, Vector3 mountWorld, float wheelRadius)
    {
        Vector3 localMount = aircraft.transform.InverseTransformPoint(mountWorld);
        float fallbackY = -Ch56Domain.SpawnOffsetY + wheelRadius;
        if (gearPart == null)
            return aircraft.transform.TransformPoint(new Vector3(localMount.x, fallbackY, localMount.z));

        bool found = false;
        float minY = float.MaxValue;
        float sumX = 0f;
        float sumZ = 0f;
        int samples = 0;
        foreach (MeshFilter mf in gearPart.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf == null || mf.sharedMesh == null) continue;
            string n = mf.name;
            if (n.EndsWith("_Collider", StringComparison.Ordinal) || n.EndsWith("_LOD", StringComparison.Ordinal)) continue;
            Bounds lb = mf.sharedMesh.bounds;
            Vector3 c = lb.center;
            Vector3 e = lb.extents;
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sy = -1; sy <= 1; sy += 2)
                    for (int sz = -1; sz <= 1; sz += 2)
                    {
                        Vector3 wp = mf.transform.TransformPoint(new Vector3(c.x + sx * e.x, c.y + sy * e.y, c.z + sz * e.z));
                        Vector3 ap = aircraft.transform.InverseTransformPoint(wp);
                        if (ap.y < minY) minY = ap.y;
                        found = true;
                    }
            Vector3 worldCenter = mf.transform.TransformPoint(c);
            Vector3 craftCenter = aircraft.transform.InverseTransformPoint(worldCenter);
            sumX += craftCenter.x;
            sumZ += craftCenter.z;
            samples++;
        }

        if (!found || samples == 0 || minY > -1.0f || minY < -5.0f)
            return aircraft.transform.TransformPoint(new Vector3(localMount.x, fallbackY, localMount.z));

        return aircraft.transform.TransformPoint(new Vector3(sumX / samples, minY + wheelRadius, sumZ / samples));
    }

    private static (Transform pilotCam, Transform craneCam) RefitCockpitAndSensors(
        Aircraft aircraft, AircraftParameters parameters, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        AeroPart cockpitPart = parts.TryGetValue("Fuselage_Cockpit", out AeroPart cp) ? cp : parts["Fuselage_Spine"];
        AeroPart canopyFwdPart = parts.TryGetValue("Canopy_Fwd", out AeroPart cfp) ? cfp : cockpitPart;
        AeroPart spinePart = parts["Fuselage_Spine"];
        aircraft.cockpit = cockpitPart;

        Transform pilotCam = nodes.TryGetValue("CamPoint_Pilot", out Transform pc) && pc != null ? pc : null;
        if (pilotCam != null)
        {
            // Preserve exact authored CamPoint_Pilot position & sightline rotation from BS_CH56Condor.
            aircraft.cockpitViewPoint = pilotCam;
            // Suppress Immersion's foreground 1st-person PilotBody overlay in cockpit view so TacScreen is 100% unobstructed.
            if (!pilotCam.TryGetComponent(out CockpitSeatControls pilotSeat) || pilotSeat == null)
                pilotSeat = pilotCam.gameObject.AddComponent<CockpitSeatControls>();
            pilotSeat.hasAuthoredBody = true;
        }
        Transform craneCam = nodes.TryGetValue("CamPoint_Crane", out Transform cc) && cc != null ? cc : null;
        if (craneCam != null)
        {
            if (Vector3.Dot(craneCam.forward, aircraft.transform.forward) > 0.5f)
            {
                // Fallback only if authored CamPoint_Crane was left forward-facing; otherwise preserve authored rotation.
                craneCam.rotation = aircraft.transform.rotation * Quaternion.Euler(25f, 180f, 0f);
            }
            if (!craneCam.TryGetComponent(out CockpitSeatControls craneSeat) || craneSeat == null)
                craneSeat = craneCam.gameObject.AddComponent<CockpitSeatControls>();
            craneSeat.hasAuthoredBody = true;
        }

        // Rebind every Pilot onto Fuselage_Cockpit so Pilot_OnAeroInputsApplied never hits a destroyed donor unitPart.
        // Seat the pilot snugly back against the quilted bucket seat (-0.20 m aft, -0.62 m down from CamPoint_Pilot)
        // so hands rest naturally near the cyclic/collective grips and never protrude into the instrument dash or TacScreen.
        var validPilots = new List<Pilot>(2);
        var seenPilots = new HashSet<Pilot>();
        Vector3 seatPos = pilotCam != null
            ? pilotCam.position - aircraft.transform.up * 0.62f - aircraft.transform.forward * 0.20f
            : cockpitPart.transform.position;
        if (aircraft.pilots != null)
        {
            for (int i = 0; i < aircraft.pilots.Length; i++)
                if (aircraft.pilots[i] != null && seenPilots.Add(aircraft.pilots[i])) validPilots.Add(aircraft.pilots[i]);
        }
        foreach (Pilot p in aircraft.GetComponentsInChildren<Pilot>(true))
            if (p != null && seenPilots.Add(p)) validPilots.Add(p);

        for (int i = 0; i < validPilots.Count; i++)
        {
            Pilot p = validPilots[i];
            p.aircraft = aircraft;
            p.unitPart = cockpitPart;
            p.transform.SetParent(cockpitPart.transform, false);
            p.transform.localScale = Vector3.one;
            float sideOffset = i == 0 ? 0f : (i == 1 ? -0.58f : 0.58f);
            p.transform.SetPositionAndRotation(seatPos + aircraft.transform.right * sideOffset, aircraft.transform.rotation);
            if (p.pilotCollider != null) p.pilotCollider.enabled = i == 0;
            foreach (Renderer r in p.GetComponentsInChildren<Renderer>(true))
                if (r != null) r.enabled = i == 0;
            if (i > 0) p.gameObject.SetActive(false);
        }
        aircraft.pilots = validPilots.Count > 0 ? new[] { validPilots[0] } : Array.Empty<Pilot>();

        // Rebind a single clean Canopy onto Canopy_Fwd and remove any leftover donor Canopy duplicates.
        Canopy[] donorCanopies = aircraft.GetComponentsInChildren<Canopy>(true);
        Canopy primaryCanopy = null;
        for (int i = 0; i < donorCanopies.Length; i++)
        {
            Canopy c = donorCanopies[i];
            if (c == null) continue;
            if (primaryCanopy == null) primaryCanopy = c;
            else Object.DestroyImmediate(c);
        }
        if (primaryCanopy != null)
        {
            primaryCanopy.transform.SetParent(canopyFwdPart.transform, false);
            primaryCanopy.transform.localPosition = Vector3.zero;
            primaryCanopy.transform.localRotation = Quaternion.identity;
            primaryCanopy.transform.localScale = Vector3.one;
            foreach (Renderer r in primaryCanopy.GetComponentsInChildren<Renderer>(true))
                if (r != null) r.enabled = false;

            var glassList = new List<Renderer>(2);
            if (nodes.TryGetValue("Canopy_Fwd", out Transform cfNode) && cfNode != null && cfNode.TryGetComponent(out Renderer cfRen) && cfRen != null)
                glassList.Add(cfRen);
            if (nodes.TryGetValue("Canopy_Crane", out Transform ccNode) && ccNode != null && ccNode.TryGetComponent(out Renderer ccRen) && ccRen != null)
                glassList.Add(ccRen);

            BoxCollider ejectCol = canopyFwdPart.GetComponent<BoxCollider>();
            if (ejectCol == null)
            {
                ejectCol = canopyFwdPart.gameObject.AddComponent<BoxCollider>();
                ejectCol.size = new Vector3(1.8f, 1.1f, 2.2f);
                ejectCol.enabled = false;
            }

            primaryCanopy.attachedPart = canopyFwdPart;
            primaryCanopy.ejectionTransform = canopyFwdPart.transform;
            primaryCanopy.ejectionCollider = ejectCol;
            primaryCanopy.canopyHinges = Array.Empty<Canopy.CanopyHinge>();
            primaryCanopy.glassRenderers = glassList.ToArray();
            aircraft.canopies = new[] { primaryCanopy };
        }
        else
        {
            aircraft.canopies = Array.Empty<Canopy>();
        }

        global::Cockpit cockpit = aircraft.GetComponentInChildren<global::Cockpit>(true);
        Renderer tacRenderer = nodes.TryGetValue("Tacscreen", out Transform tacNode) && tacNode != null
            ? tacNode.GetComponent<Renderer>()
            : null;
        if (cockpit != null)
        {
            Renderer donorTacScreen = cockpit.tacScreenRender;
            Material liveTacMat = donorTacScreen != null ? donorTacScreen.sharedMaterial : null;
            Material fallbackTacMat = tacRenderer != null ? tacRenderer.sharedMaterial : null;

            cockpit.aircraft = aircraft;
            cockpit.transform.SetParent(cockpitPart.transform, false);
            cockpit.transform.localPosition = Vector3.zero;
            cockpit.transform.localRotation = Quaternion.identity;
            cockpit.transform.localScale = Vector3.one;
            // Permanently hide all donor UtilityHelo1 cockpit meshes, canvases, TMP labels, cameras, and MFDs
            // so CameraCockpitState.EnterState -> SetCockpitRenderers(true) never re-enables donor cockpit walls or text!
            foreach (Renderer r in cockpit.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                r.enabled = false;
                r.forceRenderingOff = true;
            }
            foreach (Canvas cv in cockpit.GetComponentsInChildren<Canvas>(true))
                if (cv != null) cv.enabled = false;
            foreach (Graphic gr in cockpit.GetComponentsInChildren<Graphic>(true))
                if (gr != null) gr.enabled = false;
            foreach (TMP_Text tt in cockpit.GetComponentsInChildren<TMP_Text>(true))
                if (tt != null) tt.enabled = false;
            foreach (Camera camChild in cockpit.GetComponentsInChildren<Camera>(true))
                if (camChild != null) camChild.enabled = false;
            foreach (BuildingLights bl in cockpit.GetComponentsInChildren<BuildingLights>(true))
            {
                if (bl == null) continue;
                bl.renderers = Array.Empty<Renderer>();
                if (bl.lights != null)
                {
                    foreach (Light l in bl.lights)
                        if (l != null) l.enabled = false;
                    bl.lights = Array.Empty<Light>();
                }
            }
            // TandemRotorMixer owns all CH-56 cyclic/collective/pedal/crane control animations; strip donor arrays.
            cockpit.joysticks = Array.Empty<global::Cockpit.Joystick>();
            cockpit.throttles = Array.Empty<global::Cockpit.Throttle>();

            // Bind our sculpted CH-56 Tacscreen quad to Nuclear Option's live TacScreen RenderTexture while keeping
            // cockpit.tacScreenUIPrefab pristine (no pre-clone Canvas collapse!) and preserving CH56_Displays_Emit fallback
            // for Hangar previews, AI units, and headless runs.
            if (tacRenderer != null)
            {
                tacRenderer.enabled = true;
                tacRenderer.forceRenderingOff = false;
                cockpit.tacScreenRender = tacRenderer;
                Ch56LiveTacScreenBinder.Install(aircraft, cockpit, tacRenderer, liveTacMat, fallbackTacMat);
            }

            BindCockpitInteriorLighting(aircraft, cockpit, cockpitPart, pilotCam, craneCam, nodes);

            if (cockpit.engineSources != null)
            {
                var validSources = new List<GameObject>(cockpit.engineSources.Length);
                for (int i = 0; i < cockpit.engineSources.Length; i++)
                {
                    GameObject src = cockpit.engineSources[i];
                    if (src != null && src.GetComponent<IEngine>() != null)
                        validSources.Add(src);
                }
                cockpit.engineSources = validSources.ToArray();
            }
        }

        // Replace donor cockpitRenderers & exteriorRenderers with ONLY our authored CH-56 canopy interior/exterior glass
        // so 1st-person pilot & crane views look cleanly out the CH-56 windscreens with zero donor UH-90 obstruction.
        var ch56CockpitRenderers = new List<Renderer>(4);
        var ch56ExteriorRenderers = new List<Renderer>(4);
        string[] interiorGlassNames = { "Canopy_Int", "Canopy_Crane_Int", "Canopy_InternalView" };
        for (int i = 0; i < interiorGlassNames.Length; i++)
        {
            if (nodes.TryGetValue(interiorGlassNames[i], out Transform t) && t != null &&
                t.TryGetComponent(out Renderer r) && r != null)
            {
                r.enabled = false;
                ch56CockpitRenderers.Add(r);
            }
        }
        string[] exteriorGlassNames = { "Canopy_Fwd", "Canopy_Crane", "Canopy_Crane_Glass" };
        for (int i = 0; i < exteriorGlassNames.Length; i++)
        {
            if (nodes.TryGetValue(exteriorGlassNames[i], out Transform t) && t != null &&
                t.TryGetComponent(out Renderer r) && r != null)
            {
                r.enabled = true;
                ch56ExteriorRenderers.Add(r);
            }
        }
        aircraft.cockpitRenderers = ch56CockpitRenderers.ToArray();
        aircraft.exteriorRenderers = ch56ExteriorRenderers.ToArray();

        Sprite mapIcon = Ch56BundleAssets.LoadMapIcon();
        if (mapIcon != null && aircraft.definition != null)
        {
            aircraft.definition.friendlyIcon = mapIcon;
            aircraft.definition.hostileIcon = mapIcon;
            aircraft.definition.mapIcon = mapIcon;
            aircraft.definition.mapOrient = true;
        }

        Transform eoir = nodes.TryGetValue("Chin_EOIR", out Transform eo) && eo != null ? eo : cockpitPart.transform;
        foreach (TargetDetector det in aircraft.GetComponentsInChildren<TargetDetector>(true))
        {
            if (det == null) continue;
            det.SetAttachedUnit(aircraft);
            det.part = cockpitPart;
            det.scanner = eoir;
        }
        TargetCam cam = aircraft.GetComponentInChildren<TargetCam>(true);
        if (cam != null)
        {
            cam.attachedPart = cockpitPart;
            cam.transform.SetParent(eoir, false);
            cam.transform.localPosition = Vector3.zero;
            cam.camMountForward = eoir;
            if (nodes.TryGetValue("LandingCam", out Transform landNode) && landNode != null)
            {
                var landMount = new GameObject("Ch56CamLanding");
                landMount.transform.SetParent(cockpitPart.transform, false);
                landMount.transform.SetPositionAndRotation(landNode.position, aircraft.transform.rotation * Quaternion.Euler(90f, 0f, 0f));
                cam.camMountLanding = landMount.transform;
            }
            if (nodes.TryGetValue("RearCam", out Transform rearNode) && rearNode != null)
            {
                var rearMount = new GameObject("Ch56CamRear");
                rearMount.transform.SetParent(spinePart.transform, false);
                rearMount.transform.SetPositionAndRotation(rearNode.position, aircraft.transform.rotation * Quaternion.Euler(0f, 180f, 0f));
                cam.camMountRear = rearMount.transform;
            }
            if (tacRenderer != null)
                cam.targetScreenRenderer = tacRenderer;
            cam.vtolLandingCam = true;
        }
        LaserDesignator ld = aircraft.GetComponentInChildren<LaserDesignator>(true);
        if (ld != null)
        {
            ld.unitPart = cockpitPart;
            ld.transform.SetParent(eoir, false);
            ld.transform.localPosition = Vector3.zero;
        }

        foreach (Countermeasure cm in aircraft.GetComponentsInChildren<Countermeasure>(true))
        {
            if (cm == null) continue;
            cm.aircraft = aircraft;
            if (cm is FlareEjector flare)
            {
                flare.ammo = 96;
                flare.ejectionPoints = new[]
                {
                    new FlareEjector.EjectionPoint { part = spinePart, transform = spinePart.transform },
                };
            }
        }

        if (parameters != null && parameters.StatusDisplay != null && parameters.StatusDisplay.name != "BS_CH56_StatusDisplay")
        {
            GameObject statusPrefab = Object.Instantiate(parameters.StatusDisplay, aircraft.transform.parent);
            statusPrefab.name = "BS_CH56_StatusDisplay";
            StatusDisplay sd = statusPrefab.GetComponent<StatusDisplay>();
            if (sd != null)
            {
                Sprite profile = Ch56BundleAssets.LoadStoresProfile();
                if (sd.aircraftBackground != null && profile != null)
                {
                    sd.aircraftBackground.sprite = profile;
                    sd.aircraftBackground.preserveAspect = true;
                    sd.aircraftBackground.color = Color.white;
                }
                // Deactivate donor UtilityHelo1 PartStatusDisplay silhouette overlays so they don't overlap our CH-56 profile.
                if (sd.statusDisplays != null)
                {
                    for (int i = 0; i < sd.statusDisplays.Count; i++)
                    {
                        PartStatusDisplay psd = sd.statusDisplays[i];
                        if (psd != null && psd.partImage != null)
                            psd.partImage.gameObject.SetActive(false);
                    }
                }
                sd.statusDisplays = new List<PartStatusDisplay>();

                // Strip donor UH-90 compound tail-fan failure indicators ("L FAN FAIL" / "R FAN FAIL").
                if (sd.failureIndicators != null)
                {
                    for (int i = sd.failureIndicators.Count - 1; i >= 0; i--)
                    {
                        GameObject ind = sd.failureIndicators[i];
                        if (ind == null) { sd.failureIndicators.RemoveAt(i); continue; }
                        if (ind.name.IndexOf("FAN", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            ind.name.IndexOf("TAIL", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            ind.name.IndexOf("UtilityHelo", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            ind.SetActive(false);
                            sd.failureIndicators.RemoveAt(i);
                        }
                    }
                }
                foreach (TMP_Text txt in statusPrefab.GetComponentsInChildren<TMP_Text>(true))
                {
                    if (txt == null) continue;
                    string s = txt.text;
                    if (!string.IsNullOrEmpty(s) &&
                        (s.IndexOf("FAN", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         s.IndexOf("UH-90", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         s.IndexOf("IBIS", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         s.IndexOf("EH60", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        txt.gameObject.SetActive(false);
                    }
                }
            }
            parameters.StatusDisplay = statusPrefab;
        }

        // Clone and clean donor UtilityHelo1 HUDExtras & physicalHUDExtras:
        // remove compound UH-90 pusher-prop throttle bars (CustomAxis1Gauge / PhysicalCustomAxis1Gauge)
        // and donor VRSWarning whose hardcoded ["hub_L","hub_U"] names cause divide-by-zero NaN on CH-56.
        if (parameters != null && parameters.HUDExtras != null && parameters.HUDExtras.name != "BS_CH56_HUDExtras")
        {
            GameObject hudExtras = Object.Instantiate(parameters.HUDExtras, aircraft.transform.parent);
            hudExtras.name = "BS_CH56_HUDExtras";
            foreach (CustomAxis1Gauge pusherGauge in hudExtras.GetComponentsInChildren<CustomAxis1Gauge>(true))
                if (pusherGauge != null) Object.DestroyImmediate(pusherGauge.gameObject);
            foreach (VRSWarning vrs in hudExtras.GetComponentsInChildren<VRSWarning>(true))
                if (vrs != null) Object.DestroyImmediate(vrs.gameObject);
            StripDonorLabels(hudExtras);
            parameters.HUDExtras = hudExtras;
        }
        if (parameters != null && parameters.physicalHUDExtras != null && parameters.physicalHUDExtras.name != "BS_CH56_PhysicalHUDExtras")
        {
            GameObject physExtras = Object.Instantiate(parameters.physicalHUDExtras, aircraft.transform.parent);
            physExtras.name = "BS_CH56_PhysicalHUDExtras";
            foreach (PhysicalCustomAxis1Gauge pusherGauge in physExtras.GetComponentsInChildren<PhysicalCustomAxis1Gauge>(true))
                if (pusherGauge != null) Object.DestroyImmediate(pusherGauge.gameObject);
            StripDonorLabels(physExtras);
            parameters.physicalHUDExtras = physExtras;
        }

        return (pilotCam, craneCam);
    }

    internal static void StripDonorLabels(GameObject root)
    {
        if (root == null) return;
        foreach (TMP_Text txt in root.GetComponentsInChildren<TMP_Text>(true))
        {
            if (txt == null) continue;
            if (ContainsDonorText(txt.text))
                txt.gameObject.SetActive(false);
        }
        foreach (Text uiTxt in root.GetComponentsInChildren<Text>(true))
        {
            if (uiTxt == null) continue;
            if (ContainsDonorText(uiTxt.text))
                uiTxt.gameObject.SetActive(false);
        }
    }

    internal static bool ContainsDonorText(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        return text.IndexOf("FAN FAIL", StringComparison.OrdinalIgnoreCase) >= 0 ||
               text.IndexOf("UH-90", StringComparison.OrdinalIgnoreCase) >= 0 ||
               text.IndexOf("IBIS", StringComparison.OrdinalIgnoreCase) >= 0 ||
               text.IndexOf("EH60", StringComparison.OrdinalIgnoreCase) >= 0 ||
               text.IndexOf("VeryLongAndVeryCoolAppName", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static void BindCockpitInteriorLighting(
        Aircraft aircraft,
        global::Cockpit cockpit,
        UnitPart cockpitPart,
        Transform pilotCam,
        Transform craneCam,
        Dictionary<string, Transform> nodes)
    {
        if (aircraft == null || cockpit == null || cockpitPart == null) return;
        var lightList = new List<Light>(4);
        var baseIntensities = new List<float>(4);

        // Adopt any shadowless interior point lights authored directly inside BS_CH56Condor (Ch56Author.cs).
        void AdoptLight(Light authored)
        {
            if (authored == null || authored.transform.IsChildOf(cockpit.transform) || lightList.Contains(authored)) return;
            if (!authored.transform.IsChildOf(cockpitPart.transform))
                authored.transform.SetParent(cockpitPart.transform, true);
            authored.shadows = LightShadows.None;
            authored.enabled = false;
            lightList.Add(authored);
            baseIntensities.Add(Mathf.Clamp(authored.intensity, 0.25f, 1.50f));
        }

        if (nodes != null)
        {
            if (nodes.TryGetValue("Cockpit", out Transform ckRoot) && ckRoot != null)
            {
                foreach (Light authored in ckRoot.GetComponentsInChildren<Light>(true))
                    AdoptLight(authored);
            }
            foreach (KeyValuePair<string, Transform> kv in nodes)
            {
                Transform tf = kv.Value;
                if (tf == null) continue;
                if (kv.Key.StartsWith("CockpitLight", StringComparison.OrdinalIgnoreCase) &&
                    tf.TryGetComponent(out Light namedLight))
                {
                    AdoptLight(namedLight);
                }
            }
        }
        foreach (Light authored in cockpitPart.GetComponentsInChildren<Light>(true))
            AdoptLight(authored);

        // If the bundle does not author interior point lights, synthesize balanced forward + aft workstation bounce lights.
        if (lightList.Count == 0)
        {
            Light MakeFill(string name, Vector3 worldPos, Color tint, float range, float intensity)
            {
                var go = new GameObject(name) { layer = cockpitPart.gameObject.layer };
                go.transform.SetParent(cockpitPart.transform, false);
                go.transform.position = worldPos;
                Light l = go.AddComponent<Light>();
                l.type = LightType.Point;
                l.shadows = LightShadows.None;
                l.range = range;
                l.color = tint;
                l.intensity = intensity;
                l.enabled = false;
                return l;
            }

            Vector3 fwdPos = pilotCam != null
                ? pilotCam.position + aircraft.transform.TransformDirection(new Vector3(0.42f, -0.02f, 0.22f))
                : cockpitPart.transform.position + aircraft.transform.TransformDirection(new Vector3(0f, 0.10f, 0.40f));
            lightList.Add(MakeFill("Ch56CockpitFill_Fwd", fwdPos, new Color(0.84f, 0.93f, 1.0f), 1.85f, 0.68f));
            baseIntensities.Add(0.68f);

            if (craneCam != null)
            {
                Vector3 cranePos = craneCam.position + aircraft.transform.TransformDirection(new Vector3(0f, -0.06f, -0.22f));
                lightList.Add(MakeFill("Ch56CockpitFill_Crane", cranePos, new Color(0.96f, 0.86f, 0.72f), 1.55f, 0.54f));
                baseIntensities.Add(0.54f);
            }
        }

        Ch56CockpitLighting lighting = cockpit.gameObject.AddComponent<Ch56CockpitLighting>();
        lighting.Bind(aircraft, cockpitPart, lightList.ToArray(), baseIntensities.ToArray());
    }

    private static Transform ResolveFirstNode(Dictionary<string, Transform> nodes, params string[] names)
    {
        if (nodes == null || names == null) return null;
        for (int i = 0; i < names.Length; i++)
            if (nodes.TryGetValue(names[i], out Transform tf) && tf != null) return tf;
        return null;
    }

    private static Transform CreateAlignedLiftNormal(AeroPart part, Quaternion worldRot)
    {
        var go = new GameObject(part.name + "_LiftNormal");
        go.transform.SetParent(part.transform, false);
        go.transform.SetPositionAndRotation(part.transform.position, worldRot);
        return go.transform;
    }

    private static Transform[] ResolveNodes(Dictionary<string, Transform> nodes, params string[] names)
    {
        var list = new List<Transform>(names.Length);
        for (int i = 0; i < names.Length; i++)
            if (nodes.TryGetValue(names[i], out Transform tf) && tf != null) list.Add(tf);
        return list.ToArray();
    }

    private static void AttachCollidersAndLods(
        AeroPart part, Transform visualRoot, Dictionary<string, Transform> nodes, bool upperStrutColliderOnly = false)
    {
        if (part == null || visualRoot == null) return;
        Transform colliderNode = nodes.TryGetValue(visualRoot.name + "_Collider", out Transform colTf) ? colTf : null;
        Mesh colMesh = null;
        Mesh fallbackBoundsMesh = null;

        if (colliderNode != null && colliderNode.TryGetComponent(out MeshFilter cf) && cf != null && cf.sharedMesh != null)
        {
            if (cf.sharedMesh.isReadable) colMesh = cf.sharedMesh;
            else fallbackBoundsMesh = cf.sharedMesh;
        }
        if (colMesh == null && visualRoot.TryGetComponent(out MeshFilter vf) && vf != null && vf.sharedMesh != null)
        {
            if (vf.sharedMesh.isReadable) colMesh = vf.sharedMesh;
            else if (fallbackBoundsMesh == null) fallbackBoundsMesh = vf.sharedMesh;
        }

        if (upperStrutColliderOnly)
        {
            // Keep gear leg hitboxes confined to the upper oleo strut in Unity +Y-up part space so lower tires
            // ride strictly on LandingGear's suspension raycast and never hit tarmac during compression or -0.85 m kneel.
            Mesh boundsSrc = colMesh != null ? colMesh : fallbackBoundsMesh;
            if (boundsSrc != null && boundsSrc.vertexCount >= 4)
            {
                Bounds lb = boundsSrc.bounds;
                Vector3 c = lb.center;
                Vector3 e = lb.extents;
                Vector3 pMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                Vector3 pMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                for (int sx = -1; sx <= 1; sx += 2)
                    for (int sy = -1; sy <= 1; sy += 2)
                        for (int sz = -1; sz <= 1; sz += 2)
                        {
                            Vector3 wp = visualRoot.TransformPoint(new Vector3(c.x + sx * e.x, c.y + sy * e.y, c.z + sz * e.z));
                            Vector3 lp = part.transform.InverseTransformPoint(wp);
                            pMin = Vector3.Min(pMin, lp);
                            pMax = Vector3.Max(pMax, lp);
                        }

                Vector3 pSize = pMax - pMin;
                Vector3 pCenter = (pMin + pMax) * 0.5f;
                GameObject colHost = new GameObject(visualRoot.name + "_UpperStrutHitbox") { layer = part.gameObject.layer };
                colHost.transform.SetParent(part.transform, false);
                colHost.transform.localScale = Vector3.one;
                BoxCollider bc = colHost.AddComponent<BoxCollider>();
                float strutH = Mathf.Min(0.95f, Mathf.Max(0.35f, pSize.y * 0.34f));
                bc.center = new Vector3(pCenter.x, pMax.y - strutH * 0.5f, pCenter.z);
                bc.size = new Vector3(Mathf.Max(0.25f, pSize.x * 0.65f), strutH, Mathf.Max(0.30f, pSize.z * 0.65f));
                bc.enabled = true;
            }
        }
        else if (colMesh != null && colMesh.isReadable && colMesh.vertexCount >= 4)
        {
            GameObject colHost = colliderNode != null ? colliderNode.gameObject : new GameObject(visualRoot.name + "_Hitbox");
            if (colHost.transform.parent != visualRoot) colHost.transform.SetParent(visualRoot, false);
            colHost.layer = part.gameObject.layer;
            MeshCollider mc = colHost.GetComponent<MeshCollider>();
            if (mc == null) mc = colHost.AddComponent<MeshCollider>();
            mc.sharedMesh = colMesh;
            mc.convex = true;
            mc.enabled = true;
        }
        else if (fallbackBoundsMesh != null && fallbackBoundsMesh.vertexCount >= 4)
        {
            GameObject colHost = colliderNode != null ? colliderNode.gameObject : new GameObject(visualRoot.name + "_Hitbox");
            if (colHost.transform.parent != visualRoot) colHost.transform.SetParent(visualRoot, false);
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
            if (lodTf.parent != visualRoot) lodTf.SetParent(visualRoot, true);
            lodRen.enabled = true;
            lodRen.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            LODGroup group = visualRoot.GetComponent<LODGroup>();
            if (group == null) group = visualRoot.gameObject.AddComponent<LODGroup>();
            group.SetLODs(new[]
            {
                new LOD(0.05f, new[] { mainRen }),
                new LOD(0.001f, new[] { lodRen }),
            });
            group.RecalculateBounds();
        }
    }
}

internal static class Ch56BundleAssets
{
    private const string NativeSkinShader = "Shader Graphs/AircraftSkin";
    private const string SkinMatPrefix = "CH56_Skin";
    private const int MaxBundleBytes = 256 * 1024 * 1024;

    private static readonly int BaseColorId = ShaderIds.BaseColor;
    private static readonly int EmissionColorId = ShaderIds.EmissionColor;
    private static readonly int ColorId = Shader.PropertyToID("_Color");
    private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
    internal static readonly int GlossinessId = Shader.PropertyToID("_Glossiness");

    private static readonly string[] BundleTextureProperties =
    {
        "_BaseMap", "_MainTex", "_BumpMap", "_MetallicGlossMap", "_OcclusionMap", "_EmissionMap",
        "_Basecolor", "_Normal", "_Metallic", "_AO", "_BasecolorDmg", "_NormalDmg", "_Livery",
    };

    private static bool loaded;
    private static GameObject corePrefab;
    private static readonly Dictionary<string, GameObject> podPrefabs = new Dictionary<string, GameObject>(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Texture2D> bundleTextures = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Material> bundleMaterials = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);
    private static Material[] liveryMaterials;
    private static Material[] damageSkinMaterials;
    private static Texture2D[] liveryTextures;
    private static Sprite cachedMapIcon;
    private static Sprite cachedStoresProfile;

    internal static bool HasBundlePrefab
    {
        get
        {
            EnsureLoaded();
            return corePrefab != null;
        }
    }

    internal static void Release()
    {
        AssetStore.ReleaseBundle(Ch56Domain.BundleName, true);
        loaded = false;
        corePrefab = null;
        podPrefabs.Clear();
        bundleTextures.Clear();
        bundleMaterials.Clear();
        if (liveryMaterials != null)
        {
            for (int i = 0; i < liveryMaterials.Length; i++)
                if (liveryMaterials[i] != null) Object.Destroy(liveryMaterials[i]);
            liveryMaterials = null;
        }
        if (damageSkinMaterials != null)
        {
            for (int i = 0; i < damageSkinMaterials.Length; i++)
                if (damageSkinMaterials[i] != null) Object.Destroy(damageSkinMaterials[i]);
            damageSkinMaterials = null;
        }
        liveryTextures = null;
        cachedMapIcon = null;
        cachedStoresProfile = null;
    }

    internal static GameObject FindPodPrefab(Ch56PodKind kind)
    {
        EnsureLoaded();
        Ch56PodSpec spec = Ch56Domain.GetPodSpec(kind);
        if (!string.IsNullOrEmpty(spec.PrefabName) && podPrefabs.TryGetValue(spec.PrefabName, out GameObject p1) && p1 != null)
            return p1;
        if (!string.IsNullOrEmpty(spec.AltPrefabName) && podPrefabs.TryGetValue(spec.AltPrefabName, out GameObject p2) && p2 != null)
            return p2;
        return null;
    }

    internal static Sprite LoadMapIcon()
    {
        if (cachedMapIcon != null) return cachedMapIcon;
        cachedMapIcon = AssetStore.Sprite(Ch56Domain.MapIconAsset, 100f, 512 * 1024);
        if (cachedMapIcon != null) cachedMapIcon.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return cachedMapIcon;
    }

    internal static Sprite LoadStoresProfile()
    {
        if (cachedStoresProfile != null) return cachedStoresProfile;
        cachedStoresProfile = AssetStore.Sprite(Ch56Domain.StoresProfileAsset, 100f, 1024 * 1024);
        if (cachedStoresProfile != null) cachedStoresProfile.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return cachedStoresProfile;
    }

    internal static Material GetLiveryMaterial(Ch56LiveryKind kind)
    {
        int idx = (int)kind;
        if (liveryMaterials != null && idx >= 0 && idx < liveryMaterials.Length && liveryMaterials[idx] != null)
            return liveryMaterials[idx];
        return liveryMaterials != null && liveryMaterials.Length > 0 ? liveryMaterials[0] : null;
    }

    internal static Material GetDamageSkinMaterial(Ch56LiveryKind kind)
    {
        int idx = (int)kind;
        if (damageSkinMaterials != null && idx >= 0 && idx < damageSkinMaterials.Length && damageSkinMaterials[idx] != null)
            return damageSkinMaterials[idx];
        if (damageSkinMaterials != null && damageSkinMaterials.Length > 0 && damageSkinMaterials[0] != null)
            return damageSkinMaterials[0];
        return bundleMaterials.TryGetValue(Ch56Domain.DamageSkinMaterialName, out Material fallback) ? fallback : null;
    }

    internal static Texture2D GetLiveryTexture(Ch56LiveryKind kind)
    {
        int idx = (int)kind;
        return liveryTextures != null && idx >= 0 && idx < liveryTextures.Length ? liveryTextures[idx] : null;
    }

    private static void IndexMaterialTextures(Material mat)
    {
        if (mat == null) return;
        for (int i = 0; i < BundleTextureProperties.Length; i++)
        {
            string prop = BundleTextureProperties[i];
            if (!mat.HasTexture(prop)) continue;
            if (mat.GetTexture(prop) is Texture2D tex && !bundleTextures.ContainsKey(tex.name))
                bundleTextures[tex.name] = tex;
        }
    }

    private static void EnsureLoaded()
    {
        if (loaded) return;
        loaded = true;
        AssetBundle bundle = AssetStore.Bundle(Ch56Domain.BundleName, MaxBundleBytes);
        if (bundle == null)
        {
            Debug.LogWarning("[CH56] ch56.bundle is not present in AssetStore.");
            return;
        }

        foreach (GameObject go in bundle.LoadAllAssets<GameObject>())
        {
            if (go == null) continue;
            AssetStore.UseGameShaders(go);
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || r.sharedMaterials == null) continue;
                for (int i = 0; i < r.sharedMaterials.Length; i++)
                    IndexMaterialTextures(r.sharedMaterials[i]);
            }
            if (string.Equals(go.name, Ch56Domain.AirframePrefabName, StringComparison.OrdinalIgnoreCase))
                corePrefab = go;
            else if (go.name.StartsWith("BS_CH56", StringComparison.OrdinalIgnoreCase))
                podPrefabs[go.name] = go;
        }
        foreach (Texture2D tex in bundle.LoadAllAssets<Texture2D>())
            if (tex != null && !bundleTextures.ContainsKey(tex.name)) bundleTextures[tex.name] = tex;
        foreach (Material mat in bundle.LoadAllAssets<Material>())
        {
            if (mat == null) continue;
            AssetStore.UseGameShader(mat);
            IndexMaterialTextures(mat);
            if (!bundleMaterials.ContainsKey(mat.name)) bundleMaterials[mat.name] = mat;
        }

        if (corePrefab == null) corePrefab = bundle.LoadAsset<GameObject>(Ch56Domain.AirframePrefabName);
        if (corePrefab != null) AssetStore.UseGameShaders(corePrefab);

        Debug.Log("[CH56] Bundle loaded: core=" + (corePrefab != null) +
                  ", pods=" + podPrefabs.Count +
                  ", textures=" + bundleTextures.Count +
                  ", materials=" + bundleMaterials.Count);
    }

    internal static Dictionary<string, Transform> InstallModel(Aircraft aircraft)
    {
        var nodes = new Dictionary<string, Transform>(StringComparer.Ordinal);
        EnsureLoaded();
        if (corePrefab == null)
            throw new InvalidOperationException("CH-56 Condor bundle prefab 'BS_CH56Condor' could not be loaded.");

        Transform root = aircraft.transform;
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            if (r != null) r.enabled = false;
        foreach (LODGroup lod in root.GetComponentsInChildren<LODGroup>(true))
            if (lod != null) Object.DestroyImmediate(lod);
        foreach (Collider c in root.GetComponentsInChildren<Collider>(true))
            if (c != null) c.enabled = false;

        GameObject art = Object.Instantiate(corePrefab, root, false);
        art.name = "Ch56Art";
        art.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        art.transform.localScale = Vector3.one;
        foreach (LODGroup lod in art.GetComponentsInChildren<LODGroup>(true))
            if (lod != null) Object.DestroyImmediate(lod);
        foreach (Collider c in art.GetComponentsInChildren<Collider>(true))
            if (c != null) Object.DestroyImmediate(c);

        foreach (Transform t in art.GetComponentsInChildren<Transform>(true))
        {
            if (t == null) continue;
            t.gameObject.layer = root.gameObject.layer;
            if (!nodes.ContainsKey(t.name)) nodes.Add(t.name, t);
        }
        foreach (Transform t in nodes.Values)
        {
            if (t == null) continue;
            if (t.name.EndsWith("_Collider", StringComparison.Ordinal) || t.name.EndsWith("_LOD", StringComparison.Ordinal))
            {
                if (t.TryGetComponent(out Renderer r) && r != null) r.enabled = false;
            }
        }
        return nodes;
    }

    internal static void RefitMaterials(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        var skinList = new List<Renderer>();
        var skinSlots = new List<byte>();
        var skinSet = new HashSet<Renderer>();

        foreach (Transform t in nodes.Values)
        {
            if (t == null || t.name.EndsWith("_Collider", StringComparison.Ordinal) ||
                Ch56DamageRules.IsDamageOrFractureAuxNodeName(t.name))
                continue;
            if (!t.TryGetComponent(out Renderer r) || r == null) continue;
            int slot = FindSkinSlot(r);
            if (slot < 0 || slot > byte.MaxValue) continue;
            if (skinSet.Add(r))
            {
                skinList.Add(r);
                skinSlots.Add((byte)slot);
            }
        }

        if (skinList.Count > 0)
        {
            Material seed = skinList[0].sharedMaterials != null && skinSlots[0] < skinList[0].sharedMaterials.Length
                ? skinList[0].sharedMaterials[skinSlots[0]]
                : skinList[0].sharedMaterial;
            EnsureLiveryMaterials(aircraft, seed);
            Material defaultMat = GetLiveryMaterial(Ch56LiveryKind.BdfCoastalGrey);
            if (defaultMat != null)
            {
                for (int i = 0; i < skinList.Count; i++)
                    ReplaceSlot(skinList[i], skinSlots[i], defaultMat);
            }
        }

        var ownedByPart = new Dictionary<UnitPart, (List<Renderer> renderers, List<byte> slots)>();
        for (int i = 0; i < skinList.Count; i++)
        {
            UnitPart owner = skinList[i].GetComponentInParent<UnitPart>(true);
            if (owner == null) continue;
            if (!ownedByPart.TryGetValue(owner, out var entry))
                ownedByPart[owner] = entry = (new List<Renderer>(), new List<byte>());
            entry.renderers.Add(skinList[i]);
            entry.slots.Add(skinSlots[i]);
        }

        foreach (UnitPart part in aircraft.GetComponentsInChildren<UnitPart>(true))
        {
            if (part == null) continue;
            List<Renderer> list;
            byte[] slots;
            if (ownedByPart.TryGetValue(part, out var found))
            {
                list = found.renderers;
                slots = found.slots.ToArray();
            }
            else
            {
                list = new List<Renderer>();
                slots = Array.Empty<byte>();
            }
            part.damageMaterial = new DamageMaterial { threshold = 100f, renderers = list, indices = slots };
            part.gameObject.AddComponent<Ch56PartMaterials>().Configure(list.ToArray(), slots);
        }

        aircraft.gameObject.AddComponent<Ch56LiverySwapper>().Configure(skinList.ToArray(), skinSlots.ToArray());
    }

    private static int FindSkinSlot(Renderer r)
    {
        if (r == null || r.sharedMaterials == null) return -1;
        for (int i = 0; i < r.sharedMaterials.Length; i++)
            if (r.sharedMaterials[i] != null && r.sharedMaterials[i].name.StartsWith(SkinMatPrefix, StringComparison.OrdinalIgnoreCase))
                return i;
        return -1;
    }

    internal static void ReplaceSlot(Renderer r, int slot, Material mat)
    {
        if (r == null || mat == null) return;
        Material[] mats = r.sharedMaterials;
        if (mats == null || mats.Length == 0) return;
        if (mats.Length == 1 && slot == 0) { r.sharedMaterial = mat; return; }
        if (slot < 0 || slot >= mats.Length) return;
        mats[slot] = mat;
        r.sharedMaterials = mats;
    }

    internal static void ResetSkinScalars(Material mat)
    {
        if (mat == null) return;
        if (mat.HasProperty(BaseColorId)) mat.SetColor(BaseColorId, Color.white);
        if (mat.HasProperty(ColorId)) mat.SetColor(ColorId, Color.white);
        if (mat.HasProperty(EmissionColorId)) mat.SetColor(EmissionColorId, Color.black);
        if (mat.HasProperty(GlossinessId)) mat.SetFloat(GlossinessId, 0f);
        if (mat.HasProperty("_GlossMapScale")) mat.SetFloat("_GlossMapScale", 0f);
        if (mat.HasProperty("_GlossyReflections")) mat.SetFloat("_GlossyReflections", 0f);
        if (!mat.HasTexture("_MetallicGlossMap") && mat.HasFloat(ShaderIds.Metallic))
        {
            mat.SetFloat(ShaderIds.Metallic, 0f);
            if (mat.HasProperty(SmoothnessId)) mat.SetFloat(SmoothnessId, 0.45f);
        }
        if (mat.HasProperty("_BumpScale")) mat.SetFloat("_BumpScale", 1f);
        if (mat.HasProperty("_OcclusionStrength")) mat.SetFloat("_OcclusionStrength", 1f);
        if (mat.HasProperty("_HitPoints")) mat.SetFloat("_HitPoints", 100f);
    }

    private static Material FindDonorSkin(Aircraft aircraft)
    {
        if (aircraft == null) return null;
        foreach (Renderer r in aircraft.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null || r.sharedMaterials == null) continue;
            for (int i = 0; i < r.sharedMaterials.Length; i++)
            {
                Material m = r.sharedMaterials[i];
                if (m != null && m.shader != null && string.Equals(m.shader.name, NativeSkinShader, StringComparison.Ordinal))
                    return m;
            }
        }
        return null;
    }

    private static Texture ResolveTex(string name, Material fallbackMat, string prop)
    {
        if (!string.IsNullOrEmpty(name) && bundleTextures.TryGetValue(name, out Texture2D found) && found != null)
            return found;
        if (fallbackMat != null && fallbackMat.HasProperty(prop))
            return fallbackMat.GetTexture(prop);
        return null;
    }

    private static void EnsureLiveryMaterials(Aircraft aircraft, Material seedSkin)
    {
        int count = Ch56Domain.LiveryMaterialNames.Length;
        if (liveryMaterials != null && liveryMaterials.Length == count && liveryMaterials[0] != null) return;

        Material donor = FindDonorSkin(aircraft);
        bundleMaterials.TryGetValue(Ch56Domain.LiveryMaterialNames[0], out Material bdfMat);
        Material authoredSkin = bdfMat != null ? bdfMat : seedSkin;
        bundleMaterials.TryGetValue(Ch56Domain.DamageSkinMaterialName, out Material dmgMat);

        Texture baseTex = ResolveTex("CH56_Skin_BDF_Basecolor", authoredSkin, "_BaseMap");
        if (baseTex == null) baseTex = ResolveTex("CH56_Skin_Basecolor", authoredSkin, "_Basecolor");
        Texture normalTex = ResolveTex("CH56_Skin_Normal", authoredSkin, "_BumpMap");
        Texture metalTex = ResolveTex("CH56_Skin_Metallic", authoredSkin, "_MetallicGlossMap");
        Texture aoTex = ResolveTex("CH56_Skin_AO", authoredSkin, "_OcclusionMap");
        Texture dmgBase = ResolveTex("CH56_Skin_BasecolorDmg", dmgMat, "_BaseMap");
        if (dmgBase == null) dmgBase = baseTex;
        Texture dmgNorm = ResolveTex("CH56_Skin_NormalDmg", dmgMat, "_BumpMap");
        if (dmgNorm == null) dmgNorm = normalTex;

        liveryTextures = new Texture2D[count];
        liveryMaterials = new Material[count];
        damageSkinMaterials = new Material[count];

        for (int i = 0; i < count; i++)
        {
            string matName = Ch56Domain.LiveryMaterialNames[i];
            bundleMaterials.TryGetValue(matName, out Material livMat);
            Texture tex = ResolveTex(matName + "_Basecolor", livMat, "_BaseMap");
            if (tex == null) tex = ResolveTex(matName, livMat, "_Basecolor");
            if (tex == null) tex = baseTex;
            liveryTextures[i] = tex as Texture2D;

            // Resolve per-livery battle-damage albedo when authored, falling back cleanly to CH56_Skin_BasecolorDmg.
            string variantDmgKey = matName + "_BasecolorDmg";
            bundleMaterials.TryGetValue(variantDmgKey, out Material variantDmgMat);
            Texture variantDmgTex = ResolveTex(variantDmgKey, variantDmgMat, "_BaseMap");
            if (variantDmgTex == null) variantDmgTex = dmgBase;

            Material template = donor != null ? donor : (livMat != null ? livMat : authoredSkin);
            Material mat = template != null
                ? new Material(template) { name = matName, hideFlags = HideFlags.DontUnloadUnusedAsset }
                : new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = matName, hideFlags = HideFlags.DontUnloadUnusedAsset };

            if (donor != null)
            {
                if (tex != null) { mat.SetTexture("_Basecolor", tex); mat.SetTexture("_Livery", tex); }
                if (normalTex != null) mat.SetTexture("_Normal", normalTex);
                if (metalTex != null) mat.SetTexture("_Metallic", metalTex);
                if (aoTex != null) mat.SetTexture("_AO", aoTex);
                if (variantDmgTex != null) mat.SetTexture("_BasecolorDmg", variantDmgTex);
                if (dmgNorm != null) mat.SetTexture("_NormalDmg", dmgNorm);
                ResetSkinScalars(mat);
            }
            else if (tex != null && mat.HasProperty("_BaseMap"))
            {
                mat.SetTexture("_BaseMap", tex);
                ResetSkinScalars(mat);
            }
            liveryMaterials[i] = mat;

            // Build dedicated scorched/shrapnel-perforated CH56_Skin_Dmg material using matching lighting shader
            // so exterior AeroParts dropping below 65% HP visibly swap onto full 2048^2 combat-damage maps.
            Material dmgTemplate = donor != null ? donor : (dmgMat != null ? dmgMat : template);
            Material scorched = dmgTemplate != null
                ? new Material(dmgTemplate) { name = Ch56Domain.DamageSkinMaterialName, hideFlags = HideFlags.DontUnloadUnusedAsset }
                : new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = Ch56Domain.DamageSkinMaterialName, hideFlags = HideFlags.DontUnloadUnusedAsset };
            if (donor != null)
            {
                Texture scorchedAlbedo = variantDmgTex != null ? variantDmgTex : dmgBase;
                if (scorchedAlbedo != null)
                {
                    scorched.SetTexture("_Basecolor", scorchedAlbedo);
                    scorched.SetTexture("_Livery", scorchedAlbedo);
                    scorched.SetTexture("_BasecolorDmg", scorchedAlbedo);
                }
                if (dmgNorm != null)
                {
                    scorched.SetTexture("_Normal", dmgNorm);
                    scorched.SetTexture("_NormalDmg", dmgNorm);
                }
                if (metalTex != null) scorched.SetTexture("_Metallic", metalTex);
                if (aoTex != null) scorched.SetTexture("_AO", aoTex);
                ResetSkinScalars(scorched);
                if (scorched.HasProperty("_HitPoints")) scorched.SetFloat("_HitPoints", 0f);
            }
            else
            {
                Texture scorchedAlbedo = variantDmgTex != null ? variantDmgTex : dmgBase;
                if (scorchedAlbedo != null && scorched.HasProperty("_BaseMap"))
                    scorched.SetTexture("_BaseMap", scorchedAlbedo);
                if (dmgNorm != null && scorched.HasProperty("_BumpMap"))
                    scorched.SetTexture("_BumpMap", dmgNorm);
                ResetSkinScalars(scorched);
            }
            damageSkinMaterials[i] = scorched;
        }
    }
}

[DefaultExecutionOrder(100)]
internal sealed class Ch56PartMaterials : MonoBehaviour
{
    [SerializeField] private Renderer[] renderers;
    [SerializeField] private byte[] skinSlots;
    private readonly List<Material> owned = new List<Material>();
    private readonly List<Material> skinOwned = new List<Material>();
    private UnitPart part;
    private bool damageSkinApplied;

    internal bool IsDamageSkinApplied => damageSkinApplied;

    internal void Configure(Renderer[] value, byte[] slots)
    {
        renderers = value;
        skinSlots = slots;
    }

    private void Awake()
    {
        part = GetComponent<UnitPart>();
        if (part == null || renderers == null) return;
        part.damageMaterial.renderers = new List<Renderer>(renderers);
        part.damageMaterial.indices = skinSlots != null && skinSlots.Length == renderers.Length
            ? (byte[])skinSlots.Clone()
            : new byte[renderers.Length];
        RebuildOwned();
    }

    private void RebuildOwned()
    {
        ReleaseOwned();
        if (renderers == null || part == null) return;
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer r = renderers[i];
            if (r == null) continue;
            Material[] mats = r.materials;
            if (mats == null || mats.Length == 0) continue;
            int slot = skinSlots != null && i < skinSlots.Length ? skinSlots[i] : 0;
            if (slot < 0 || slot >= mats.Length) slot = 0;
            for (int m = 0; m < mats.Length; m++)
                if (mats[m] != null) owned.Add(mats[m]);
            Material skin = mats[slot];
            if (skin != null)
            {
                Ch56BundleAssets.ResetSkinScalars(skin);
                if (skin.HasProperty("_HitPoints")) skin.SetFloat("_HitPoints", part.hitPoints);
                skinOwned.Add(skin);
            }
        }
    }

    internal void ApplyLiveryTexture(Texture2D tex, Texture worn)
    {
        if (tex == null) return;
        Texture activeTex = damageSkinApplied && worn != null ? worn : tex;
        for (int i = 0; i < skinOwned.Count; i++)
        {
            Material m = skinOwned[i];
            if (m == null) continue;
            if (m.HasProperty("_Basecolor")) m.SetTexture("_Basecolor", activeTex);
            if (m.HasProperty("_Livery")) m.SetTexture("_Livery", activeTex);
            if (worn != null && m.HasTexture("_BasecolorDmg")) m.SetTexture("_BasecolorDmg", worn);
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", activeTex);
        }
    }

    internal bool ApplyDamageSkin(Material damageSkinTemplate)
    {
        if (damageSkinTemplate == null || renderers == null || renderers.Length == 0) return false;
        if (damageSkinApplied) return true;

        bool swappedAny = false;
        skinOwned.Clear();
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer r = renderers[i];
            if (r == null) continue;
            Material[] mats = r.sharedMaterials;
            if (mats == null || mats.Length == 0) continue;
            int slot = skinSlots != null && i < skinSlots.Length ? skinSlots[i] : 0;
            if (slot < 0 || slot >= mats.Length) slot = 0;

            Material instance = new Material(damageSkinTemplate) { name = Ch56Domain.DamageSkinMaterialName };
            if (part != null && instance.HasProperty("_HitPoints"))
                instance.SetFloat("_HitPoints", Mathf.Min(part.hitPoints, 25f));
            owned.Add(instance);
            skinOwned.Add(instance);

            if (mats.Length == 1 && slot == 0)
            {
                r.sharedMaterial = instance;
            }
            else
            {
                mats[slot] = instance;
                r.sharedMaterials = mats;
            }
            swappedAny = true;
        }
        if (swappedAny) damageSkinApplied = true;
        return swappedAny;
    }

    private void ReleaseOwned()
    {
        for (int i = 0; i < owned.Count; i++)
            if (owned[i] != null) Object.Destroy(owned[i]);
        owned.Clear();
        skinOwned.Clear();
    }

    private void OnDestroy() => ReleaseOwned();
}

internal sealed class Ch56LiverySwapper : MonoBehaviour
{
    [SerializeField] private Renderer[] skinRenderers;
    [SerializeField] private byte[] skinSlots;
    private Aircraft aircraft;
    private Ch56PartMaterials[] partMaterials;
    private bool resolved;
    private LiveryKey lastAppliedKey;

    internal Ch56LiveryKind Current { get; private set; } = Ch56LiveryKind.BdfCoastalGrey;

    internal void Configure(Renderer[] renderers, byte[] slots)
    {
        skinRenderers = renderers;
        skinSlots = slots;
    }

    private void Awake()
    {
        aircraft = GetComponent<Aircraft>();
        partMaterials = GetComponentsInChildren<Ch56PartMaterials>(true);
    }

    private void Start() => SyncFromNetworkKey();
    private void Update() => SyncFromNetworkKey();

    internal void SyncFromNetworkKey()
    {
        if (aircraft == null) return;
        LiveryKey key = aircraft.NetworkLiveryKey;
        if (resolved && key.Equals(lastAppliedKey)) return;
        string factionName = aircraft.NetworkHQ != null && aircraft.NetworkHQ.faction != null ? aircraft.NetworkHQ.faction.factionName : null;
        string liveryName = ResolveSelectedLiveryName(key);
        if (string.IsNullOrEmpty(factionName) && string.IsNullOrEmpty(liveryName)) return;
        Apply(Ch56Domain.ResolveLivery(factionName, liveryName));
    }

    private string ResolveSelectedLiveryName(LiveryKey key)
    {
        if (key.Type == LiveryKey.KeyType.AppData) return key.AppDataName;
        if (key.Type != LiveryKey.KeyType.Builtin || aircraft.definition == null || aircraft.definition.aircraftParameters == null) return null;
        var list = aircraft.definition.aircraftParameters.liveries;
        return list != null && key.Index >= 0 && key.Index < list.Count ? list[key.Index].name : null;
    }

    internal void Apply(Ch56LiveryKind kind)
    {
        if (aircraft != null)
        {
            lastAppliedKey = aircraft.NetworkLiveryKey;
            if (resolved && Current == kind) return;
            resolved = true;
        }
        Current = kind;
        Texture2D tex = Ch56BundleAssets.GetLiveryTexture(kind);
        Material shared = Ch56BundleAssets.GetLiveryMaterial(kind);
        if (tex != null && partMaterials != null && partMaterials.Length > 0)
        {
            Texture worn = shared != null && shared.HasTexture("_BasecolorDmg") ? shared.GetTexture("_BasecolorDmg") : null;
            for (int i = 0; i < partMaterials.Length; i++)
                if (partMaterials[i] != null) partMaterials[i].ApplyLiveryTexture(tex, worn);
            return;
        }
        if (shared != null && skinRenderers != null)
        {
            for (int i = 0; i < skinRenderers.Length; i++)
            {
                Renderer r = skinRenderers[i];
                if (r == null) continue;
                int slot = skinSlots != null && i < skinSlots.Length ? skinSlots[i] : 0;
                Material[] mats = r.sharedMaterials;
                if (mats != null && slot >= 0 && slot < mats.Length && mats[slot] != null &&
                    mats[slot].name.StartsWith(Ch56Domain.DamageSkinMaterialName, StringComparison.OrdinalIgnoreCase))
                    continue;
                Ch56BundleAssets.ReplaceSlot(r, slot, shared);
            }
        }
    }
}

internal static class Ch56WeaponStores
{
    // Interior cargo floor height relative to Hardpoint_PodBay (pod bottom zb = -2.30 m, lower ramp hinge = -2.06 m).
    // Seating UnitCargo at -2.02 m places CarriedUnit containers/vehicles squarely on the hold deck rails while
    // offsetting BS_CH56Pod_Cargo_Visual up +2.02 m keeps the exterior pod twistlocks locked flush to Hardpoint_PodBay.
    internal const float CargoDeckFloorOffsetY = -2.02f;

    private static WeaponMount slingRigMount;
    private static WeaponMount cargoPodMount;
    private static WeaponMount assaultPodMount;
    private static WeaponMount farpPodMount;
    private static WeaponMount gunshipPodMount;
    private static WeaponMount ewDronePodMount;
    private static WeaponInfo gunshipTurretInfo;

    internal static void EnsureBuilt(Encyclopedia encyclopedia, Transform holder)
    {
        if (encyclopedia == null || encyclopedia.weaponMounts == null || holder == null) return;
        List<WeaponMount> mounts = encyclopedia.weaponMounts;

        if (slingRigMount == null)
            slingRigMount = BuildSlingRigMount(mounts, holder);
        if (cargoPodMount == null)
            cargoPodMount = BuildCargoPodMount(mounts, holder);
        if (assaultPodMount == null)
            assaultPodMount = BuildAssaultPodMount(mounts, holder);
        if (farpPodMount == null)
            farpPodMount = BuildFarpPodMount(holder);
        if (gunshipPodMount == null)
            gunshipPodMount = BuildGunshipPodMount(mounts, holder, out gunshipTurretInfo);
        if (ewDronePodMount == null)
            ewDronePodMount = BuildEwDronePodMount(encyclopedia, mounts, holder);
    }

    internal static void RegisterInEncyclopedia(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null) return;
        RegisterMount(encyclopedia, slingRigMount);
        RegisterMount(encyclopedia, cargoPodMount);
        RegisterMount(encyclopedia, assaultPodMount);
        RegisterMount(encyclopedia, farpPodMount);
        RegisterMount(encyclopedia, gunshipPodMount);
        RegisterMount(encyclopedia, ewDronePodMount);
    }

    internal static void Unlist(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null) return;
        encyclopedia.weaponMounts.RemoveAll(m => m != null && Ch56PodRules.IsCustomPodMountKey(m.jsonKey));
    }

    internal static void Reset(Encyclopedia catalogue)
    {
        DestroyMount(catalogue, ref ewDronePodMount);
        DestroyMount(catalogue, ref gunshipPodMount);
        DestroyMount(catalogue, ref farpPodMount);
        DestroyMount(catalogue, ref assaultPodMount);
        DestroyMount(catalogue, ref cargoPodMount);
        DestroyMount(catalogue, ref slingRigMount);
        if (gunshipTurretInfo != null) { Object.Destroy(gunshipTurretInfo); gunshipTurretInfo = null; }
    }

    private static void RegisterMount(Encyclopedia encyclopedia, WeaponMount mount)
    {
        if (encyclopedia == null || mount == null) return;
        if (!encyclopedia.weaponMounts.Contains(mount)) encyclopedia.weaponMounts.Add(mount);
        if (!encyclopedia.IndexLookup.Contains(mount))
        {
            ((INetworkDefinition)mount).LookupIndex = encyclopedia.IndexLookup.Count;
            encyclopedia.IndexLookup.Add(mount);
        }
        if (!string.IsNullOrEmpty(mount.jsonKey)) Encyclopedia.WeaponLookup[mount.jsonKey] = mount;
    }

    private static void DestroyMount(Encyclopedia catalogue, ref WeaponMount mount)
    {
        if (mount == null) return;
        if (!string.IsNullOrEmpty(mount.jsonKey)) Encyclopedia.WeaponLookup.Remove(mount.jsonKey);
        if (catalogue != null)
        {
            catalogue.weaponMounts.Remove(mount);
            Ch56Template.DropIndex(catalogue, mount);
        }
        Object.Destroy(mount);
        mount = null;
    }

    internal static void Refit(
        Encyclopedia encyclopedia,
        Aircraft aircraft,
        AircraftParameters parameters,
        Dictionary<string, AeroPart> parts,
        Dictionary<string, Transform> nodes)
    {
        if (aircraft == null || aircraft.weaponManager == null) return;
        List<WeaponMount> allMounts = encyclopedia != null && encyclopedia.weaponMounts != null
            ? encyclopedia.weaponMounts
            : new List<WeaponMount>();

        AeroPart spinePart = parts["Fuselage_Spine"];
        Transform podBayTf = nodes.TryGetValue("Hardpoint_PodBay", out Transform pb) && pb != null ? pb : spinePart.transform;
        Transform l1 = nodes.TryGetValue("Hardpoint_StubL1", out Transform tl1) && tl1 != null ? tl1 : spinePart.transform;
        Transform l2 = nodes.TryGetValue("Hardpoint_StubL2", out Transform tl2) && tl2 != null ? tl2 : l1;
        Transform r1 = nodes.TryGetValue("Hardpoint_StubR1", out Transform tr1) && tr1 != null ? tr1 : spinePart.transform;
        Transform r2 = nodes.TryGetValue("Hardpoint_StubR2", out Transform tr2) && tr2 != null ? tr2 : r1;

        Hardpoint MakeHp(Transform tf, AeroPart part) => new Hardpoint
        {
            transform = tf,
            part = part != null ? part : tf.GetComponentInParent<UnitPart>(true),
            bayDoors = Array.Empty<BayDoor>(),
            doorOpenDuration = 0f,
            BuiltInWeapons = Array.Empty<Weapon>(),
            BuiltInTurrets = Array.Empty<Turret>(),
            pylonOptions = Array.Empty<Hardpoint.HardpointPylon>(),
        };

        // Slot 0: Spine Cargo Hold (dedicated Cargo==true HardpointSet, mutually precludes Slot 1).
        // Anchor UnitCargo at exact cargo-deck floor level (-2.02 m under Hardpoint_PodBay) so real Nuclear Option
        // containers/vehicles sit cleanly on the hold floor rails and deploy straight out the lowered RO-RO rear ramp.
        var cargoDeckOrigin = new GameObject("Ch56CargoDeckOrigin") { layer = spinePart.gameObject.layer }.transform;
        cargoDeckOrigin.SetParent(podBayTf, false);
        cargoDeckOrigin.SetLocalPositionAndRotation(new Vector3(0f, CargoDeckFloorOffsetY, 0f), Quaternion.identity);
        cargoDeckOrigin.localScale = Vector3.one;

        var rampDoorGo = new GameObject("Ch56CargoRampBayDoor") { layer = spinePart.gameObject.layer };
        rampDoorGo.transform.SetParent(podBayTf, false);
        rampDoorGo.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        Ch56CargoRampBayDoor cargoRampDoor = rampDoorGo.AddComponent<Ch56CargoRampBayDoor>();

        Hardpoint cargoHp = MakeHp(cargoDeckOrigin, spinePart);
        cargoHp.bayDoors = new BayDoor[] { cargoRampDoor };
        cargoHp.doorOpenDuration = 5.5f;

        var cargoCam = new GameObject("Ch56CargoEditorCam").transform;
        cargoCam.SetParent(podBayTf, false);
        cargoCam.localPosition = new Vector3(2.85f, -0.62f, -7.80f);
        cargoCam.LookAt(podBayTf.TransformPoint(new Vector3(0f, -1.08f, -0.35f)), aircraft.transform.up);
        cargoHp.editorCameraPoint = cargoCam;

        var slot0Opts = new List<WeaponMount>(2) { null };
        if (cargoPodMount != null) slot0Opts.Add(cargoPodMount);
        var set0 = new HardpointSet
        {
            name = Ch56PodRules.CargoBaySetName,
            precludingHardpointSets = new List<byte>(Ch56PodRules.PrecludedSets[Ch56Domain.CargoBaySlot]),
            weaponOptions = slot0Opts,
            dimensions = new Vector3(Ch56Domain.CargoHoldWidthM, Ch56Domain.CargoHoldHeightM, Ch56Domain.CargoHoldLengthM),
            massLimit = Ch56Domain.CargoHoldMassLimitKg,
            hardpoints = new List<Hardpoint> { cargoHp },
        };

        // Slot 1: Spine Modular Mission Pod (mutually precludes Slot 0).
        var slot1Opts = new List<WeaponMount>(6) { null };
        if (slingRigMount != null) slot1Opts.Add(slingRigMount);
        if (assaultPodMount != null) slot1Opts.Add(assaultPodMount);
        if (farpPodMount != null) slot1Opts.Add(farpPodMount);
        if (gunshipPodMount != null) slot1Opts.Add(gunshipPodMount);
        if (ewDronePodMount != null) slot1Opts.Add(ewDronePodMount);
        var set1 = new HardpointSet
        {
            name = Ch56PodRules.MissionPodSetName,
            precludingHardpointSets = new List<byte>(Ch56PodRules.PrecludedSets[Ch56Domain.MissionPodSlot]),
            weaponOptions = slot1Opts,
            hardpoints = new List<Hardpoint> { MakeHp(podBayTf, spinePart) },
        };

        // Slot 2: Stub Inboard (L1/R1) Utility / Escort (precludes Slots 3 & 4; per-pod store allowlist enforced).
        AeroPart stubL = parts.TryGetValue("StubWing_L", out AeroPart sl) ? sl : spinePart;
        AeroPart stubR = parts.TryGetValue("StubWing_R", out AeroPart sr) ? sr : spinePart;
        var set2 = new HardpointSet
        {
            name = Ch56PodRules.StubInboardSetName,
            precludingHardpointSets = new List<byte>(Ch56PodRules.PrecludedSets[Ch56Domain.StubInboardSlot]),
            weaponOptions = ResolveOptions(allMounts, Ch56PodRules.Slot2UnionKeys),
            hardpoints = new List<Hardpoint> { MakeHp(l1, stubL), MakeHp(r1, stubR) },
        };

        // Slot 3: Stub Heavy Ordnance (ALL 4 stubs L1/L2/R1/R2 — unlocked ONLY by Heavy Gunship Pod).
        var set3 = new HardpointSet
        {
            name = Ch56PodRules.StubGunshipSetName,
            precludingHardpointSets = new List<byte>(Ch56PodRules.PrecludedSets[Ch56Domain.StubGunshipSlot]),
            weaponOptions = ResolveOptions(allMounts, Ch56PodRules.GunshipAllStubKeys),
            hardpoints = new List<Hardpoint> { MakeHp(l1, stubL), MakeHp(l2, stubL), MakeHp(r1, stubR), MakeHp(r2, stubR) },
        };

        // Slot 4: Stub EW & Drone Rails (ALL 4 stubs L1/L2/R1/R2 — unlocked ONLY by EW / Drone Hive Pod).
        var set4 = new HardpointSet
        {
            name = Ch56PodRules.StubEwSetName,
            precludingHardpointSets = new List<byte>(Ch56PodRules.PrecludedSets[Ch56Domain.StubEwSlot]),
            weaponOptions = ResolveOptions(allMounts, Ch56PodRules.EwDroneAllStubKeys),
            hardpoints = new List<Hardpoint> { MakeHp(l1, stubL), MakeHp(l2, stubL), MakeHp(r1, stubR), MakeHp(r2, stubR) },
        };

        aircraft.weaponManager.hardpointSets = new[] { set0, set1, set2, set3, set4 };
        InstallPresets(aircraft.weaponManager, parameters);
    }

    private static void InstallPresets(WeaponManager wm, AircraftParameters parameters)
    {
        if (wm == null || parameters == null || wm.hardpointSets == null) return;

        Loadout MakeLoadout(WeaponMount s0, WeaponMount s1, WeaponMount s2, WeaponMount s3, WeaponMount s4)
        {
            var list = new List<Loadout.Mount>(5)
            {
                Loadout.Mount.FromWeaponMountSafe(s0),
                Loadout.Mount.FromWeaponMountSafe(s1),
                Loadout.Mount.FromWeaponMountSafe(s2),
                Loadout.Mount.FromWeaponMountSafe(s3),
                Loadout.Mount.FromWeaponMountSafe(s4),
            };
            return new Loadout(list);
        }

        WeaponMount FirstIn(int slot, params string[] keys)
        {
            if (slot < 0 || slot >= wm.hardpointSets.Length || wm.hardpointSets[slot].weaponOptions == null) return null;
            List<WeaponMount> opts = wm.hardpointSets[slot].weaponOptions;
            for (int k = 0; k < keys.Length; k++)
                for (int o = 0; o < opts.Count; o++)
                    if (opts[o] != null && string.Equals(opts[o].jsonKey, keys[k], StringComparison.OrdinalIgnoreCase))
                        return opts[o];
            return null;
        }

        Loadout bare = MakeLoadout(null, slingRigMount, FirstIn(2, "VG_DropTank_Light", "ECMPod1"), null, null);
        Loadout cargo = MakeLoadout(cargoPodMount, null, FirstIn(2, "ECMPod1", "VG_Aegis_Pod"), null, null);
        Loadout assault = MakeLoadout(null, assaultPodMount, FirstIn(2, "RocketPod1_single", "gunpod_20mm", "ECMPod1"), null, null);
        Loadout farp = MakeLoadout(null, farpPodMount, FirstIn(2, "VG_DropTank_Light", "VG_Hadrian_Single"), null, null);
        Loadout gunship = MakeLoadout(null, gunshipPodMount, null, FirstIn(3, "AGM1_quad", "RocketPod1_triple", "RocketPod1_single"), null);
        Loadout ewHive = MakeLoadout(null, ewDronePodMount, null, null, FirstIn(4, "JammingPod1", "VG_Kestrel_Sled", "ARM1_single", "ECMPod1"));

        parameters.DefaultPlayerLoadout = bare;
        parameters.StandardLoadouts = new[]
        {
            new StandardLoadout { Name = "0 · BARE SKYCRANE", loadout = bare, FuelRatio = 0.89f },
            new StandardLoadout { Name = "1 · CARGO HOLD", loadout = cargo, FuelRatio = 0.89f },
            new StandardLoadout { Name = "2 · AIR-ASSAULT / CSAR", loadout = assault, FuelRatio = 1.00f },
            new StandardLoadout { Name = "3 · MOBILE FARP", loadout = farp, FuelRatio = 1.00f },
            new StandardLoadout { Name = "4 · HEAVY GUNSHIP", loadout = gunship, FuelRatio = 1.00f },
            new StandardLoadout { Name = "5 · EW / DRONE HIVE", loadout = ewHive, FuelRatio = 1.00f },
        };
    }

    private static List<WeaponMount> ResolveOptions(List<WeaponMount> mounts, string[] keys)
    {
        var list = new List<WeaponMount>(keys.Length + 1) { null };
        for (int i = 0; i < keys.Length; i++)
        {
            WeaponMount found = FindMount(mounts, keys[i]);
            if (found != null && found.prefab != null && !list.Contains(found))
                list.Add(found);
        }
        return list;
    }

    private static WeaponMount FindMount(List<WeaponMount> mounts, string key)
    {
        if (mounts == null || string.IsNullOrEmpty(key)) return null;
        for (int i = 0; i < mounts.Count; i++)
            if (mounts[i] != null && (string.Equals(mounts[i].jsonKey, key, StringComparison.OrdinalIgnoreCase) ||
                                      string.Equals(mounts[i].name, key, StringComparison.OrdinalIgnoreCase)))
                return mounts[i];
        return null;
    }

    private static void AttachPodVisual(GameObject hostPrefab, Ch56PodKind kind, Vector3 localOffset = default)
    {
        GameObject visualPrefab = Ch56BundleAssets.FindPodPrefab(kind);
        if (hostPrefab == null || visualPrefab == null) return;
        GameObject vis = Object.Instantiate(visualPrefab, hostPrefab.transform, false);
        vis.name = visualPrefab.name + "_Visual";
        vis.transform.SetLocalPositionAndRotation(localOffset, Quaternion.identity);
        vis.transform.localScale = Vector3.one;
    }

    private static WeaponMount BuildSlingRigMount(List<WeaponMount> mounts, Transform holder)
    {
        WeaponMount donor = null;
        for (int i = 0; i < mounts.Count; i++)
            if (mounts[i] != null && mounts[i].slingloadHook && mounts[i].prefab != null) { donor = mounts[i]; break; }
        if (donor == null) return null;

        Ch56PodSpec spec = Ch56Domain.GetPodSpec(Ch56PodKind.Bare);
        WeaponMount mount = Object.Instantiate(donor);
        mount.name = mount.jsonKey = spec.MountKey;
        mount.mountName = spec.DisplayName;
        mount.disabled = false;
        mount.isEventContent = false;
        mount.slingloadHook = true;
        mount.emptyMass = spec.TareMassKg;
        mount.emptyDrag = spec.EmptyDragAdd;
        mount.emptyRCS = spec.RcsAdd;
        mount.emptyCost = spec.EmptyCost;

        GameObject copy = Object.Instantiate(donor.prefab, holder, false);
        copy.name = spec.MountKey + "_Prefab";
        SlingloadHook hook = copy.GetComponentInChildren<SlingloadHook>(true);
        if (hook != null)
        {
            hook.breakForce = Ch56Domain.SlingBreakForceN;
            hook.lineMaxLength = Ch56Domain.SlingMaxLengthM;
            hook.reelingSpeed = 4.0f;
            hook.breakAngle = 125f;
        }
        if (copy.GetComponent<Ch56SlingRigController>() == null)
            copy.AddComponent<Ch56SlingRigController>();
        mount.prefab = copy;
        return mount;
    }

    private static WeaponMount BuildCargoPodMount(List<WeaponMount> mounts, Transform holder)
    {
        WeaponMount donor = FindMount(mounts, "UnitCargo");
        if (donor == null)
        {
            for (int i = 0; i < mounts.Count; i++)
                if (mounts[i] != null && mounts[i].Cargo && mounts[i].prefab != null && mounts[i].prefab.GetComponent<UnitCargo>() != null)
                { donor = mounts[i]; break; }
        }
        if (donor == null) return null;

        Ch56PodSpec spec = Ch56Domain.GetPodSpec(Ch56PodKind.Cargo);
        WeaponMount mount = Object.Instantiate(donor);
        mount.name = mount.jsonKey = spec.MountKey;
        mount.mountName = spec.DisplayName;
        mount.disabled = false;
        mount.isEventContent = false;
        mount.Cargo = true;
        mount.emptyMass = spec.TareMassKg;
        mount.emptyDrag = spec.EmptyDragAdd;
        mount.emptyRCS = spec.RcsAdd;
        mount.emptyCost = spec.EmptyCost;

        GameObject copy = Object.Instantiate(donor.prefab, holder, false);
        copy.name = spec.MountKey + "_Prefab";
        AttachPodVisual(copy, Ch56PodKind.Cargo, new Vector3(0f, -CargoDeckFloorOffsetY, 0f));
        mount.prefab = copy;
        return mount;
    }

    private static WeaponMount BuildAssaultPodMount(List<WeaponMount> mounts, Transform holder)
    {
        WeaponMount donor = FindMount(mounts, "AB_Paratroopers_x16");
        if (donor == null) donor = FindMount(mounts, "Troopsx8_UtilityHelo1_R");
        if (donor == null)
        {
            for (int i = 0; i < mounts.Count; i++)
                if (mounts[i] != null && mounts[i].Troops && mounts[i].prefab != null) { donor = mounts[i]; break; }
        }
        if (donor == null) return null;

        Ch56PodSpec spec = Ch56Domain.GetPodSpec(Ch56PodKind.Assault);
        WeaponMount mount = Object.Instantiate(donor);
        mount.name = mount.jsonKey = spec.MountKey;
        mount.mountName = spec.DisplayName;
        mount.disabled = false;
        mount.isEventContent = false;
        mount.Troops = true;
        mount.Cargo = false;
        mount.ammo = Ch56Domain.AssaultTroopCount;
        mount.emptyMass = spec.TareMassKg;
        mount.mass = spec.TareMassKg + spec.PayloadMassKg;
        mount.emptyDrag = spec.EmptyDragAdd;
        mount.emptyRCS = spec.RcsAdd;
        mount.emptyCost = spec.EmptyCost;

        GameObject copy = Object.Instantiate(donor.prefab, holder, false);
        copy.name = spec.MountKey + "_Prefab";
        foreach (Renderer r in copy.GetComponentsInChildren<Renderer>(true))
            if (r != null) r.enabled = false;
        foreach (MountedTroops mt in copy.GetComponentsInChildren<MountedTroops>(true))
        {
            if (mt == null) continue;
            mt.captureStrength = Ch56Domain.AssaultTroopCount;
            mt.ammo = Ch56Domain.AssaultTroopCount;
        }
        AttachPodVisual(copy, Ch56PodKind.Assault);
        mount.prefab = copy;
        return mount;
    }

    private static WeaponMount BuildFarpPodMount(Transform holder)
    {
        Ch56PodSpec spec = Ch56Domain.GetPodSpec(Ch56PodKind.Farp);
        WeaponMount mount = ScriptableObject.CreateInstance<WeaponMount>();
        mount.name = mount.jsonKey = spec.MountKey;
        mount.mountName = spec.DisplayName;
        mount.disabled = false;
        mount.isEventContent = false;
        mount.description = "Mobile Forward Arming, Refueling & Repair Point pod (5,000 kg transferable fuel + 3,200 kg rearm/repair supply).";
        mount.emptyMass = spec.TareMassKg;
        mount.mass = spec.TareMassKg + spec.PayloadMassKg;
        mount.emptyDrag = spec.EmptyDragAdd;
        mount.drag = spec.EmptyDragAdd;
        mount.emptyRCS = spec.RcsAdd;
        mount.RCS = spec.RcsAdd;
        mount.emptyCost = spec.EmptyCost;
        mount.dontAutomaticallyAddToEncyclopedia = true;

        var prefab = new GameObject(spec.MountKey + "_Prefab");
        prefab.transform.SetParent(holder, false);
        prefab.AddComponent<SkycraneFarpPod>();
        AttachPodVisual(prefab, Ch56PodKind.Farp);
        mount.prefab = prefab;
        return mount;
    }

    private static WeaponMount BuildGunshipPodMount(List<WeaponMount> mounts, Transform holder, out WeaponInfo createdInfo)
    {
        createdInfo = null;
        WeaponMount donor = FindMount(mounts, "turret_30mm_chaingun");
        if (donor == null) donor = FindMount(mounts, "turret_20mm_rotary");
        if (donor == null) return null;

        Ch56PodSpec spec = Ch56Domain.GetPodSpec(Ch56PodKind.Gunship);
        WeaponMount mount = Object.Instantiate(donor);
        mount.name = mount.jsonKey = spec.MountKey;
        mount.mountName = spec.DisplayName;
        mount.disabled = false;
        mount.isEventContent = false;
        mount.turret = true;
        mount.ammo = 600;
        mount.emptyMass = spec.TareMassKg;
        mount.emptyDrag = spec.EmptyDragAdd;
        mount.emptyRCS = spec.RcsAdd;
        mount.emptyCost = spec.EmptyCost;

        if (donor.info != null)
        {
            createdInfo = Object.Instantiate(donor.info);
            createdInfo.name = "WI_" + spec.MountKey;
            createdInfo.weaponName = "CH-56 Ventral 30mm Autocannon";
            createdInfo.shortName = "30MM POD";
            mount.info = createdInfo;
        }

        GameObject copy = Object.Instantiate(donor.prefab, holder, false);
        copy.name = spec.MountKey + "_Prefab";
        foreach (Renderer r in copy.GetComponentsInChildren<Renderer>(true))
            if (r != null) r.enabled = false;
        Gun gun = copy.GetComponentInChildren<Gun>(true);
        if (gun != null)
        {
            if (createdInfo != null) gun.info = createdInfo;
            gun.magazineCapacity = 600;
            gun.magazines = 0;
        }
        Turret turret = copy.GetComponentInChildren<Turret>(true);
        if (turret != null)
        {
            // Hang cleanly below the Gunship canoe belly and clamp maxElevation <= -2 deg so rounds clear forward keel;
            // SkycraneGunshipTurretGuard additionally raycasts muzzles against own forward gear/hull colliders.
            turret.transform.localPosition = new Vector3(0f, -1.85f, 2.55f);
            turret.traverseRange = 160f;
            turret.minElevation = -65f;
            turret.maxElevation = -2f;
        }
        copy.AddComponent<SkycraneGunshipTurretGuard>();
        AttachPodVisual(copy, Ch56PodKind.Gunship);
        mount.prefab = copy;
        mount.Initialize();
        mount.mountName = spec.DisplayName;
        return mount;
    }

    private static WeaponMount BuildEwDronePodMount(Encyclopedia encyclopedia, List<WeaponMount> mounts, Transform holder)
    {
        Ch56PodSpec spec = Ch56Domain.GetPodSpec(Ch56PodKind.EwDrone);
        WeaponMount mount = ScriptableObject.CreateInstance<WeaponMount>();
        mount.name = mount.jsonKey = spec.MountKey;
        mount.mountName = spec.DisplayName;
        mount.disabled = false;
        mount.isEventContent = false;
        mount.description = "Retractable 360° AESA airborne picket radome, high-power RadarJammer bus, and 12-tube UAV hive (+4 EW/Drone stub rails).";
        mount.emptyMass = spec.TareMassKg;
        mount.mass = spec.TareMassKg + spec.PayloadMassKg;
        mount.emptyDrag = spec.EmptyDragAdd;
        mount.drag = spec.EmptyDragAdd;
        mount.emptyRCS = spec.RcsAdd;
        mount.RCS = spec.RcsAdd;
        mount.emptyCost = spec.EmptyCost;
        mount.dontAutomaticallyAddToEncyclopedia = true;

        var prefab = new GameObject(spec.MountKey + "_Prefab");
        prefab.transform.SetParent(holder, false);
        prefab.AddComponent<SkycraneEwHivePod>();

        // Clone donor Radar and RadarJammer so Hardpoint.SpawnMount natively attaches both to the CH-56.
        Radar donorRadar = FindComponentOnStock<Radar>(encyclopedia, mounts);
        if (donorRadar != null)
        {
            var rGo = new GameObject("CH56_EwRadar");
            rGo.transform.SetParent(prefab.transform, false);
            rGo.transform.localPosition = new Vector3(0f, -1.95f, 0.80f);
            Radar r = rGo.AddComponent<Radar>();
            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(donorRadar), r);
            r.RadarParameters.maxRange = Mathf.Max(r.RadarParameters.maxRange, Ch56EwHiveMath.BaseRadarRangeM);
            r.radarCone = 0f; // 360-deg omnidirectional AESA airborne picket coverage
            r.scanner = rGo.transform;
            r.rotators = Array.Empty<TargetDetector.Rotator>();
            r.shared = true;
            mount.radar = true;
        }

        RadarJammer donorJammer = FindComponentOnStock<RadarJammer>(encyclopedia, mounts);
        if (donorJammer != null)
        {
            var jGo = new GameObject("CH56_EwJammer");
            jGo.transform.SetParent(prefab.transform, false);
            RadarJammer j = jGo.AddComponent<RadarJammer>();
            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(donorJammer), j);
            j.capacitance = Ch56EwHiveMath.ExtraPowerCapacitance;
            j.extraGenPower = Ch56EwHiveMath.ExtraChargeRate;
            if (string.IsNullOrEmpty(j.displayName)) j.displayName = "EW HIVE JAMMER";
            mount.countermeasure = true;
        }

        AttachPodVisual(prefab, Ch56PodKind.EwDrone);
        mount.prefab = prefab;
        return mount;
    }

    private static T FindComponentOnStock<T>(Encyclopedia encyclopedia, List<WeaponMount> mounts) where T : Component
    {
        if (mounts != null)
        {
            for (int i = 0; i < mounts.Count; i++)
            {
                if (mounts[i] == null || mounts[i].prefab == null) continue;
                T found = mounts[i].prefab.GetComponentInChildren<T>(true);
                if (found != null) return found;
            }
        }
        if (encyclopedia != null && encyclopedia.aircraft != null)
        {
            for (int i = 0; i < encyclopedia.aircraft.Count; i++)
            {
                AircraftDefinition ad = encyclopedia.aircraft[i];
                if (ad == null || ad.unitPrefab == null || (ad.jsonKey != null && ad.jsonKey.StartsWith("BS_", StringComparison.Ordinal)))
                    continue;
                T found = ad.unitPrefab.GetComponentInChildren<T>(true);
                if (found != null) return found;
            }
        }
        return null;
    }
}

internal sealed class Ch56CollisionFilter : MonoBehaviour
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

    internal void IgnoreInternalContacts()
    {
        if (aircraft != null && (colliders == null || colliders.Length < 2))
            colliders = aircraft.GetComponentsInChildren<Collider>(true);
        var all = new HashSet<Collider>(colliders ?? Array.Empty<Collider>());
        if (aircraft != null && aircraft.partLookup != null)
        {
            for (int i = 0; i < aircraft.partLookup.Count; i++)
            {
                UnitPart part = aircraft.partLookup[i];
                if (part != null) all.UnionWith(part.GetComponentsInChildren<Collider>(true));
            }
        }
        all.Remove(null);
        if (all.Count < 2) return;
        var list = new List<Collider>(all);
        for (int i = 0; i < list.Count; i++)
            for (int j = i + 1; j < list.Count; j++)
                Physics.IgnoreCollision(list[i], list[j], true);
    }
}

internal static class Ch56Hangars
{
    internal static void Include(Hangar hangar)
    {
        AircraftDefinition def = Ch56Template.Definition;
        AircraftDefinition[] available = hangar != null ? hangar.availableAircraft : null;
        if (def == null || available == null) return;

        // Spawn alongside UtilityHelo1 (UH-90 Ibis) at medium helipads, FOBs, amphibious assault ships, and carrier decks.
        bool allowed = MissionProfile.AllowsModule(Ch56Domain.Subsystem) &&
                       Array.Exists(available, d => d != null && string.Equals(d.jsonKey, Ch56Domain.DonorKey, StringComparison.Ordinal));
        hangar.availableAircraft = AirframeAvailability.SetListed(available, def, allowed);
    }

    internal static void MatchSupply(FactionHQ hq)
    {
        if (!MissionProfile.AllowsModule(Ch56Domain.Subsystem)) return;
        AirframeSupply.Match(hq, Ch56Template.Definition, Ch56Domain.DonorKey);
    }
}

/// <summary>
/// Runtime live TacScreen binder attached on CH-56's native Cockpit component:
///  - Keeps donor tacScreenUIPrefab pristine (no pre-clone Canvas collapse under inactive prefabHolder)
///  - Leaves crisp CH56_Displays_Emit fallback art active on Hangar previews, AI units, and headless runs
///  - Synchronously activates Nuclear Option's live interactive TacScreen RenderTexture on the local player's
///    sculpted center Tacscreen quad, disables vanilla BootHandler blackout, strips donor UH-90 labels/pusher gauges,
///    and refits PylonIndicator to CH-56's stores profile and 5 modular HardpointSets.
/// </summary>
internal sealed class Ch56LiveTacScreenBinder : MonoBehaviour
{
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private global::Cockpit cockpit;
    [SerializeField] private Renderer tacRenderer;
    [SerializeField] private Material liveTacMaterial;
    [SerializeField] private Material fallbackMaterial;

    private TacScreen boundScreen;
    private bool boundLive;
    private bool checkedNonLocal;

    internal bool IsLiveBound => boundLive && boundScreen != null && tacRenderer != null;
    internal TacScreen LiveTacScreen => boundScreen;
    internal Renderer TacRenderer => tacRenderer;

    internal static void Install(
        Aircraft owner,
        global::Cockpit ck,
        Renderer screenRenderer,
        Material liveMat,
        Material fallbackMat)
    {
        if (owner == null || ck == null || screenRenderer == null) return;
        Ch56LiveTacScreenBinder binder = ck.gameObject.AddComponent<Ch56LiveTacScreenBinder>();
        binder.aircraft = owner;
        binder.cockpit = ck;
        binder.tacRenderer = screenRenderer;
        binder.liveTacMaterial = liveMat;
        binder.fallbackMaterial = fallbackMat;
    }

    private void Awake()
    {
        if (cockpit == null) cockpit = GetComponent<global::Cockpit>();
        if (aircraft == null) aircraft = GetComponentInParent<Aircraft>();
        if (aircraft != null)
        {
            aircraft.onInitialize += TryBindLiveTacScreen;
            aircraft.onDisableUnit += HandleDisabled;
        }
    }

    private void OnDestroy()
    {
        if (aircraft != null)
        {
            aircraft.onInitialize -= TryBindLiveTacScreen;
            aircraft.onDisableUnit -= HandleDisabled;
        }
    }

    private void LateUpdate()
    {
        if (aircraft == null || cockpit == null) return;
        if (!boundLive)
        {
            if (checkedNonLocal) return;
            if (GameManager.IsHeadless)
            {
                RestoreFallback();
                checkedNonLocal = true;
                return;
            }
            TryBindLiveTacScreen();
            if (!boundLive && aircraft.networked && !GameManager.IsLocalAircraft(aircraft))
            {
                RestoreFallback();
                checkedNonLocal = true;
            }
            return;
        }

        // Nuclear Option pauses TacScreen's RenderTexture camera outside CameraMode.cockpit; swap smoothly
        // back to crisp CH56_Displays_Emit art in 3rd-person / cabin-wide shots so the MFD never appears blank.
        if (tacRenderer == null || liveTacMaterial == null || fallbackMaterial == null) return;
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        bool inCockpit = cam != null && CameraStateManager.cameraMode == CameraMode.cockpit && cam.followingUnit == aircraft;
        Material desired = inCockpit ? liveTacMaterial : fallbackMaterial;
        if (tacRenderer.sharedMaterial != desired)
            tacRenderer.sharedMaterial = desired;
    }

    private void HandleDisabled(Unit _)
    {
        boundLive = false;
        boundScreen = null;
        RestoreFallback();
    }

    private void RestoreFallback()
    {
        if (tacRenderer != null && fallbackMaterial != null && tacRenderer.sharedMaterial != fallbackMaterial)
            tacRenderer.sharedMaterial = fallbackMaterial;
    }

    private void TryBindLiveTacScreen()
    {
        if (GameManager.IsHeadless || cockpit == null || aircraft == null || aircraft.disabled) return;
        TacScreen live = cockpit.GetComponentInChildren<TacScreen>(true);
        if (live == null || live == boundScreen) return;
        boundScreen = live;

        // Disable vanilla BootHandler synchronously before Start() can zero out CanvasGroups or show donor boot text.
        foreach (BootHandler bh in live.GetComponentsInChildren<BootHandler>(true))
            if (bh != null) bh.enabled = false;
        foreach (CanvasGroup cg in live.GetComponentsInChildren<CanvasGroup>(true))
            if (cg != null && cg.alpha < 0.99f) cg.alpha = 1f;

        PhysicalHUDRoot physRoot = SceneSingleton<PhysicalHUDRoot>.i;
        if (physRoot != null && physRoot.LoadingScreen != null)
        {
            PhysicalLoadingScreen loading = physRoot.LoadingScreen;
            if (!loading.IsPlaying && loading.gameObject.activeSelf)
                loading.gameObject.SetActive(false);
        }

        // Strip donor UH-90 compound pusher-prop / VRS gauges and any donor text inside TacScreen.
        foreach (CustomAxis1Gauge pusher in live.GetComponentsInChildren<CustomAxis1Gauge>(true))
            if (pusher != null) pusher.gameObject.SetActive(false);
        foreach (VRSWarning vrs in live.GetComponentsInChildren<VRSWarning>(true))
            if (vrs != null) vrs.gameObject.SetActive(false);
        Ch56Template.StripDonorLabels(live.gameObject);

        // Refit live PylonIndicator onto CH-56's silhouette and exact 5-slot HardpointSet layout.
        PylonIndicator indicator = live.GetComponentInChildren<PylonIndicator>(true);
        if (indicator != null)
            RefitPylonIndicator(aircraft, indicator);

        // Bind live RenderTexture material onto the sculpted center Tacscreen quad (fallback-safe if material missing).
        if (tacRenderer != null && liveTacMaterial != null)
        {
            tacRenderer.sharedMaterial = liveTacMaterial;
            tacRenderer.enabled = true;
            tacRenderer.forceRenderingOff = false;
            cockpit.tacScreenRender = tacRenderer;
            boundLive = true;
        }
        else
        {
            RestoreFallback();
        }
    }

    private static void RefitPylonIndicator(Aircraft owner, PylonIndicator indicator)
    {
        if (owner == null || indicator == null) return;
        Sprite profileSprite = Ch56BundleAssets.LoadStoresProfile();
        Image profile = indicator.GetComponent<Image>();
        if (profile != null && profileSprite != null)
        {
            profile.sprite = profileSprite;
            profile.color = Color.white;
            profile.preserveAspect = true;
        }

        if (indicator.pylonElementSets == null) return;
        int count = owner.weaponManager != null && owner.weaponManager.hardpointSets != null
            ? owner.weaponManager.hardpointSets.Length
            : Ch56Domain.HardpointSetCount;
        if (count <= 0) return;

        // 0: Spine Cargo Bay, 1: Spine Mission Pod, 2: Stub Inboard L1/R1, 3: Stub Gunship 4x, 4: Stub EW 4x.
        Vector2[] positions =
        {
            new Vector2(0f, 4f),
            new Vector2(0f, -10f),
            new Vector2(0f, -24f),
            new Vector2(-28f, -12f),
            new Vector2(28f, -12f),
        };

        PylonIndicator.PylonElementSet[] oldSets = indicator.pylonElementSets;
        Image markerStyle = null;
        for (int i = oldSets.Length - 1; i >= 0; i--)
        {
            if (oldSets[i] != null && oldSets[i].pylonImages != null && oldSets[i].pylonImages.Length > 0 && oldSets[i].pylonImages[0] != null)
            {
                markerStyle = oldSets[i].pylonImages[0];
                break;
            }
        }

        var kept = new PylonIndicator.PylonElementSet[count];
        for (int i = 0; i < count; i++)
        {
            PylonIndicator.PylonElementSet set = i < oldSets.Length && oldSets[i] != null
                ? oldSets[i]
                : CreateMarkerSet(profile, markerStyle, i);
            kept[i] = set;
            Vector2 pos = i < positions.Length ? positions[i] : new Vector2(0f, -30f);
            if (set.pylonImages != null)
            {
                for (int m = 0; m < set.pylonImages.Length; m++)
                {
                    Image img = set.pylonImages[m];
                    if (img == null) continue;
                    img.rectTransform.anchoredPosition = pos;
                    img.rectTransform.sizeDelta = new Vector2(9f, 8f);
                }
            }
        }
        for (int i = count; i < oldSets.Length; i++)
        {
            if (oldSets[i] == null) continue;
            if (oldSets[i].pylonImages != null)
                for (int m = 0; m < oldSets[i].pylonImages.Length; m++)
                    if (oldSets[i].pylonImages[m] != null) oldSets[i].pylonImages[m].gameObject.SetActive(false);
            if (oldSets[i].pylonTexts != null)
                for (int m = 0; m < oldSets[i].pylonTexts.Length; m++)
                    if (oldSets[i].pylonTexts[m] != null) oldSets[i].pylonTexts[m].gameObject.SetActive(false);
        }
        indicator.pylonElementSets = kept;
    }

    private static PylonIndicator.PylonElementSet CreateMarkerSet(Image profile, Image style, int index)
    {
        var go = new GameObject("Ch56Station_" + index, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        Image marker = go.GetComponent<Image>();
        go.layer = style != null ? style.gameObject.layer : (profile != null ? profile.gameObject.layer : 0);
        Transform parent = style != null ? style.transform.parent : (profile != null ? profile.rectTransform : null);
        if (parent != null) marker.rectTransform.SetParent(parent, false);
        if (style != null)
        {
            marker.rectTransform.anchorMin = style.rectTransform.anchorMin;
            marker.rectTransform.anchorMax = style.rectTransform.anchorMax;
            marker.rectTransform.pivot = style.rectTransform.pivot;
            marker.sprite = style.sprite;
            marker.type = style.type;
            marker.color = style.color;
            marker.material = style.material;
        }
        marker.raycastTarget = false;
        return new PylonIndicator.PylonElementSet { pylonImages = new[] { marker }, pylonTexts = Array.Empty<TextMeshProUGUI>() };
    }
}

/// <summary>
/// Day/dusk/night adaptive cockpit interior point-light controller for CH-56 Condor (zero GC allocations).
/// Scales gently across sun elevation so bright sunlight never blows out and night auto-exposure stays rich.
/// </summary>
internal sealed class Ch56CockpitLighting : MonoBehaviour
{
    private const float NearCameraDistSq = 6.5f * 6.5f;

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private UnitPart cockpitPart;
    [SerializeField] private Light[] lights;
    [SerializeField] private float[] baseIntensities;

    internal int LightCount => lights != null ? lights.Length : 0;

    internal void Bind(Aircraft owner, UnitPart part, Light[] interiorLights, float[] intensities)
    {
        aircraft = owner;
        cockpitPart = part;
        lights = interiorLights;
        baseIntensities = intensities;
        Apply(false, 1f);
    }

    private static float DaylightFactor()
    {
        LevelInfo level = LevelInfo.i;
        if (level == null || level.sun == null) return 1f;
        return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.06f, 0.22f, -level.sun.transform.forward.y));
    }

    private void OnDisable() => Apply(false, 1f);

    private void LateUpdate()
    {
        if (aircraft == null || lights == null || lights.Length == 0) return;
        bool powered = !aircraft.disabled && aircraft.Ignition && (cockpitPart == null || !cockpitPart.IsDetached());
        bool nearView = false;
        if (powered)
        {
            CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
            if (cam != null)
            {
                if (CameraStateManager.cameraMode == CameraMode.cockpit && cam.followingUnit == aircraft)
                {
                    nearView = true;
                }
                else if (cockpitPart != null)
                {
                    Vector3 delta = cam.transform.position - cockpitPart.transform.position;
                    nearView = delta.sqrMagnitude <= NearCameraDistSq;
                }
            }
        }
        Apply(powered && nearView, DaylightFactor());
    }

    private void Apply(bool on, float daylight)
    {
        if (lights == null) return;
        // Modulate softly across night (0.42x) to day (0.85x) so auto-exposure never clips speculars at dusk/night.
        float scale = Mathf.Lerp(0.42f, 0.85f, daylight);
        for (int i = 0; i < lights.Length; i++)
        {
            Light l = lights[i];
            if (l == null) continue;
            float baseI = baseIntensities != null && i < baseIntensities.Length ? baseIntensities[i] : 0.60f;
            float targetI = on ? baseI * scale : 0f;
            if (on && Mathf.Abs(l.intensity - targetI) > 0.005f) l.intensity = targetI;
            if (l.enabled != on) l.enabled = on;
        }
    }
}
