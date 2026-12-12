using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using NuclearOption.Networking;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

internal static class Kr37AirframeMath
{
    internal static Bounds ComputeLocalBounds(Transform space, Renderer[] renderers)
    {
        if (space == null || renderers == null || renderers.Length == 0)
            return new Bounds(Vector3.zero, Vector3.one);

        bool initialized = false;
        Bounds result = default;
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer r = renderers[i];
            if (r == null) continue;
            Bounds wb = r.bounds;
            Vector3 c = wb.center;
            Vector3 e = wb.extents;
            for (int sx = -1; sx <= 1; sx += 2)
            for (int sy = -1; sy <= 1; sy += 2)
            for (int sz = -1; sz <= 1; sz += 2)
            {
                Vector3 localPt = space.InverseTransformPoint(c + new Vector3(sx * e.x, sy * e.y, sz * e.z));
                if (!initialized) { result = new Bounds(localPt, Vector3.zero); initialized = true; }
                else result.Encapsulate(localPt);
            }
        }
        return initialized ? result : new Bounds(Vector3.zero, Vector3.one);
    }
}

internal static class Kr37Template
{
    internal const string Key = Kr37Domain.JsonKey;
    internal const string DonorKey = "SmallFighter1";
    internal const string Subsystem = "kr37";

    private static GameObject prefabHolder;
    private static NetworkManagerNuclearOption registeredManager;
    private static bool registered;

    internal static AircraftDefinition Definition { get; private set; }

    internal static bool Is(Aircraft aircraft) =>
        aircraft != null && aircraft.definition != null && aircraft.definition.jsonKey == Key;

    internal static void Unlist(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null) return;
        if (Definition != null) encyclopedia.aircraft.Remove(Definition);
        encyclopedia.aircraft.RemoveAll(d => d != null && d.jsonKey == Key);
        Kr37Krd9Store.Unlist(encyclopedia);
    }

    internal static void Register(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null || !MissionProfile.AllowsModule(Subsystem)) return;
        if (!Kr37Visuals.HasBundlePrefab) return;
        if (!Encyclopedia.Lookup.TryGetValue(DonorKey, out UnitDefinition donorDef) || !(donorDef is AircraftDefinition donor) || donor.unitPrefab == null)
            return;

        if (!registered || Definition == null || Definition.unitPrefab == null)
        {
            Build(encyclopedia, donor);
            registered = Definition != null;
        }
        if (Definition == null) return;

        Kr37Krd9Store.RegisterInEncyclopedia(encyclopedia);

        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        if (manager != null && manager.ClientObjectManager != null && registeredManager != manager)
        {
            manager.ClientObjectManager.RegisterPrefab(Definition.unitPrefab.GetComponent<NetworkIdentity>());
            registeredManager = manager;
        }

        if (!encyclopedia.aircraft.Contains(Definition)) encyclopedia.aircraft.Add(Definition);
        if (!encyclopedia.IndexLookup.Contains(Definition))
        {
            ((INetworkDefinition)Definition).LookupIndex = encyclopedia.IndexLookup.Count;
            encyclopedia.IndexLookup.Add(Definition);
        }
        Encyclopedia.Lookup[Key] = Definition;

        Debug.Log("[KR37] Registered " + Definition.unitName + " (" + Key + ") from donor " + DonorKey + ".");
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
        Kr37Krd9Store.Reset();
        Kr37Visuals.Release();
    }

    private static void Build(Encyclopedia encyclopedia, AircraftDefinition donor)
    {
        if (prefabHolder == null)
        {
            prefabHolder = new GameObject("Kr37PrefabHolder");
            prefabHolder.SetActive(false);
            Object.DontDestroyOnLoad(prefabHolder);
        }

        GameObject prefab = Object.Instantiate(donor.unitPrefab, prefabHolder.transform, false);
        prefab.name = Key;
        NetworkIdentity identity = prefab.GetComponent<NetworkIdentity>();
        if (identity != null) identity.PrefabHash = Kr37Domain.PrefabHash;

        AircraftDefinition def = Object.Instantiate(donor);
        def.name = Key;
        def.jsonKey = Key;
        def.WorkshopTag = Key;
        def.unitName = Kr37Domain.UnitName;
        def.code = Kr37Domain.Code;
        def.bogeyName = "Heavy STOVL Strike Fighter";
        def.description =
            "Two-seat STOVL heavy strike fighter with forward-swept wings, twin tail booms, 17mm titanium cockpit tub, " +
            "four lift jets + twin 3-bearing swivel main nozzles (28.1 t VTO / 42.0 t STO), 30mm keel rotary cannon, " +
            "and 8 dorsal VLS cells firing KRD-9 Kanyuk loitering munitions. " +
            "For a vertical takeoff, select the VAL preset and engage Vertical Lift in the Flight menu.";
        def.radarSize = Kr37Domain.RadarSize;
        def.value = Kr37Domain.ValueCredits;
        def.armorTier = Kr37Domain.ArmorTier;
        def.spawnOffset = new Vector3(0f, Kr37Domain.SpawnOffsetY, 0f);
        def.unitPrefab = prefab;

        if (def.aircraftInfo != null)
        {
            def.aircraftInfo.emptyWeight = Kr37Domain.EmptyMassKg;
            def.aircraftInfo.maxWeight = Kr37Domain.StoMtowKg;
            def.aircraftInfo.maxSpeed = 1950f;
            def.aircraftInfo.stallSpeed = 0f;
            def.aircraftInfo.maneuverability = 8.5f;
        }

        AircraftParameters parameters = Object.Instantiate(donor.aircraftParameters);
        parameters.name = Key + "_Parameters";
        parameters.aircraftName = Kr37Domain.UnitName;
        parameters.aircraftGLimit = Kr37Domain.AircraftGLimit;
        parameters.DefaultFuelLevel = 1f;
        parameters.maxSpeed = 540f;
        parameters.takeoffSpeed = 62f;
        parameters.takeoffDistance = 120f;
        parameters.verticalLanding = true;
        parameters.shortLandingSpeed = 52f;
        parameters.airfoils = donor.aircraftParameters != null ? donor.aircraftParameters.airfoils : null;
        ConfigureLiveries(parameters, donor.aircraftParameters);
        def.aircraftParameters = parameters;

        Aircraft aircraft = prefab.GetComponent<Aircraft>();
        ((Unit)aircraft).definition = def;
        Definition = def;

        Kr37Krd9Store.EnsureBuilt(encyclopedia, aircraft);

        Dictionary<string, Transform> nodes = Kr37Visuals.InstallModel(aircraft);
        RefitAirframe(aircraft, nodes);
        Kr37Visuals.RefitMaterials(aircraft, nodes);
        Kr37Propulsion.Refit(aircraft, parameters, nodes);
        RefitGear(aircraft, nodes);
        RefitSensorsAndLights(aircraft, nodes);
        Kr37Weapons.Refit(aircraft, parameters, nodes, encyclopedia.weaponMounts ?? new List<WeaponMount>());
        Kr37Cockpit.Refit(aircraft, parameters, nodes);

        Kr37CollisionFilter collisionFilter = prefab.AddComponent<Kr37CollisionFilter>();
        collisionFilter.Configure(aircraft);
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
            new AircraftParameters.Livery { name = "BDF Digital Grey", faction = bdf, assetReference = baseRef },
            new AircraftParameters.Livery { name = "PALA Matte Black", faction = pala, assetReference = baseRef },
            new AircraftParameters.Livery { name = "Factory Grey", faction = null, assetReference = baseRef },
        };
    }

    private static void RefitAirframe(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        var donorParts = new List<AeroPart>(aircraft.GetComponentsInChildren<AeroPart>(true));
        AeroPart rootAero = aircraft.GetComponent<AeroPart>();
        if (rootAero == null && donorParts.Count > 0) rootAero = donorParts[0];
        if (rootAero == null) throw new InvalidOperationException("KR-37 donor SmallFighter1 has no AeroPart.");

        // Detach persistent donor subsystem hosts onto rootAero before rebuilding AeroParts so nothing gets moved or destroyed with old AeroParts.
        PreserveSubsystemsOnRoot(aircraft, rootAero.transform);

        FuelTank templateTank = aircraft.GetComponentInChildren<FuelTank>(true);
        ControlSurface templateSurface = aircraft.GetComponentInChildren<ControlSurface>(true);
        AudioClip breakClip = rootAero.Joints != null && rootAero.Joints.Length > 0 ? rootAero.Joints[0].breakSound : null;

        // Build clean 32 AeroParts: rootAero stays on root GameObject as BS_KR37_Fuselage_Center; parts 1..31 get fresh clean GameObjects.
        var partByName = new Dictionary<string, AeroPart>(Kr37Domain.ExteriorParts.Length, StringComparer.Ordinal);
        partByName[Kr37Domain.ExteriorParts[0].Name] = rootAero;
        rootAero.name = Kr37Domain.ExteriorParts[0].Name;
        rootAero.parentUnit = aircraft;
        rootAero.Joints = Array.Empty<PartJoint>();

        for (int i = 1; i < Kr37Domain.ExteriorParts.Length; i++)
        {
            var spec = Kr37Domain.ExteriorParts[i];
            var go = new GameObject(spec.Name);
            go.layer = rootAero.gameObject.layer;
            go.transform.SetParent(rootAero.transform, false);
            AeroPart part = go.AddComponent<AeroPart>();
            part.parentUnit = aircraft;
            part.hitSound = rootAero.hitSound;
            part.hitSource = rootAero.hitSource;
            part.disintegrationEffects = rootAero.disintegrationEffects;
            partByName[spec.Name] = part;
        }

        for (int i = 0; i < Kr37Domain.ExteriorParts.Length; i++)
        {
            var spec = Kr37Domain.ExteriorParts[i];
            AeroPart part = partByName[spec.Name];
            Transform vis = nodes.TryGetValue(spec.Name, out Transform v) ? v : null;

            if (part != rootAero)
            {
                AeroPart parentPart = !string.IsNullOrEmpty(spec.ParentName) && partByName.TryGetValue(spec.ParentName, out AeroPart pr)
                    ? pr
                    : rootAero;
                part.transform.SetParent(parentPart.transform, false);
                if (vis != null) part.transform.SetPositionAndRotation(vis.position, aircraft.transform.rotation);
            }

            part.parentUnit = aircraft;
            part.criticalPart = spec.Critical;
            part.mass = spec.MassKg;
            part.baseMass = spec.MassKg;
            part.centerOfLift = Vector3.zero;
            part.airflowChanneling = 0f;
            part.structuralThreshold = spec.Name == Kr37Domain.ExteriorParts[0].Name ? 0f : 18f;
            part.integrityThreshold = -50f;
            part.collisionSize = Vector3.one * 0.35f;

            ApplyAeroStats(spec.Name, part);
            ApplyArmorAndHitPoints(spec, part);

            bool isFin = spec.Name == "BS_KR37_Fin_L" || spec.Name == "BS_KR37_Fin_R" ||
                         spec.Name == "BS_KR37_Rudder_L" || spec.Name == "BS_KR37_Rudder_R";
            Quaternion aeroFrame = isFin
                ? Quaternion.LookRotation(aircraft.transform.forward, aircraft.transform.right)
                : aircraft.transform.rotation;

            ControlSurface existingSurf = part.GetComponent<ControlSurface>();
            if (IsControlSurface(spec.Name))
            {
                if (existingSurf == null)
                {
                    existingSurf = part.gameObject.AddComponent<ControlSurface>();
                    if (templateSurface != null) existingSurf.servoSpeed = templateSurface.servoSpeed;
                }
                if (vis != null)
                {
                    var hinge = new GameObject(spec.Name + "_Hinge");
                    hinge.transform.SetParent(part.transform, false);
                    if (spec.Name.StartsWith("BS_KR37_Flap_", StringComparison.Ordinal) ||
                        spec.Name.StartsWith("BS_KR37_Aileron_", StringComparison.Ordinal))
                    {
                        Vector3 axis = vis.right;
                        if (Vector3.Dot(axis, aircraft.transform.right) < 0f) axis = -axis;
                        aeroFrame = Quaternion.FromToRotation(aircraft.transform.right, axis) * aircraft.transform.rotation;
                    }
                    hinge.transform.SetPositionAndRotation(vis.position, aeroFrame);
                    vis.SetParent(hinge.transform, true);
                    existingSurf.visibleMesh = hinge;
                    existingSurf.attachedSurface = part;
                    part.liftNormal = hinge.transform;
                }
                else
                {
                    part.liftNormal = CreateAlignedLiftNormal(part, aeroFrame);
                }
                ConfigureControlSurface(spec.Name, existingSurf);
            }
            else
            {
                if (existingSurf != null) Object.DestroyImmediate(existingSurf);
                if (vis != null && part != rootAero) vis.SetParent(part.transform, true);
                part.liftNormal = CreateAlignedLiftNormal(part, aeroFrame);
            }

            if (vis != null) AttachCollidersAndLods(part, vis, nodes);

            if (part == rootAero)
            {
                part.Joints = Array.Empty<PartJoint>();
            }
            else
            {
                AeroPart parentPart = partByName[spec.ParentName];
                var anchorGo = new GameObject(spec.Name + "_JointAnchor");
                anchorGo.transform.SetParent(part.transform, false);
                anchorGo.transform.SetPositionAndRotation(part.transform.position, aircraft.transform.rotation);
                float breakForce = spec.Critical ? 850000f : 550000f;
                part.Joints = new[]
                {
                    new PartJoint
                    {
                        connectedPart = parentPart,
                        tensor = null,
                        solverIterations = 12,
                        breakForce = breakForce,
                        breakTorque = breakForce,
                        anchor = anchorGo.transform,
                        breakSound = breakClip,
                    }
                };
            }
        }

        // Parent non-AeroPart bundle anchors (slats, gun barrels, nozzle collars, lift fans/doors/louvres, dorsal bay hatches/hardpoints, gear, cockpit) under their owning AeroParts.
        ParentHelperNodes(partByName, nodes);

        // Strip unused donor HighLiftDevice, Airbrake, FuelTanks, ControlSurfaces & AeroPart components so only our 32 AeroParts remain.
        foreach (HighLiftDevice hld in aircraft.GetComponentsInChildren<HighLiftDevice>(true))
            if (hld != null) Object.DestroyImmediate(hld);
        foreach (Airbrake ab in aircraft.GetComponentsInChildren<Airbrake>(true))
            if (ab != null) Object.DestroyImmediate(ab);
        foreach (FuelTank ft in aircraft.GetComponentsInChildren<FuelTank>(true))
            if (ft != null && ft != templateTank) Object.DestroyImmediate(ft);

        for (int i = 0; i < donorParts.Count; i++)
        {
            AeroPart unused = donorParts[i];
            if (unused == null || unused == rootAero) continue;
            foreach (Collider c in unused.GetComponents<Collider>())
                if (c != null) Object.DestroyImmediate(c);
            foreach (ControlSurface cs in unused.GetComponents<ControlSurface>())
                if (cs != null) Object.DestroyImmediate(cs);
            Object.DestroyImmediate(unused);
        }

        InstallFuelTanks(partByName, templateTank, aircraft);
        BindSlatsAndFbw(aircraft, nodes);

        foreach (AeroPart p in partByName.Values)
        {
            if (p == rootAero) continue;
            p.centerOfMass = null;
            if (p.name == "BS_KR37_Wing_In_L" || p.name == "BS_KR37_Wing_In_R")
                p.centerOfLift = new Vector3(0f, 0f, -0.65f * Kr37Domain.AirframeScale);
        }
        if (nodes.TryGetValue("CenterOfMass", out Transform com) && com != null)
        {
            com.SetParent(rootAero.transform, true);
            rootAero.centerOfMass = com;
            Rigidbody rb = rootAero.GetComponent<Rigidbody>();
            if (rb != null) rb.centerOfMass = rootAero.transform.InverseTransformPoint(com.position);
        }
    }

    private static void PreserveSubsystemsOnRoot(Aircraft aircraft, Transform root)
    {
        void Keep<T>() where T : Component
        {
            foreach (T c in aircraft.GetComponentsInChildren<T>(true))
                if (c != null && c.transform != root) c.transform.SetParent(root, true);
        }
        Keep<global::Cockpit>();
        Keep<Canopy>();
        Keep<Pilot>();
        Keep<Turbojet>();
        Keep<Gun>();
        Keep<LandingGear>();
        Keep<Radar>();
        Keep<TargetCam>();
        Keep<LaserDesignator>();
        Keep<RadarLocator>();
        Keep<NavLights>();
        Keep<Countermeasure>();
        Keep<SwivelDuctSystem>();
    }

    private static void ParentHelperNodes(Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        void Move(string nodeName, string partName)
        {
            if (nodes.TryGetValue(nodeName, out Transform t) && t != null && parts.TryGetValue(partName, out AeroPart p) && p != null)
                t.SetParent(p.transform, true);
        }
        Move("BS_KR37_Slat_In_L", "BS_KR37_Wing_In_L");
        Move("BS_KR37_Slat_In_R", "BS_KR37_Wing_In_R");
        Move("BS_KR37_GunBarrels", "BS_KR37_GunPod");
        Move("GunPosition", "BS_KR37_GunPod");
        Move("BS_KR37_NozzleCollar_L", "BS_KR37_Engine_L");
        Move("BS_KR37_NozzleCollar_R", "BS_KR37_Engine_R");
        for (int i = 1; i <= 4; i++)
        {
            Move("BS_KR37_LiftFan_" + i, "BS_KR37_LiftBay");
            Move("LiftJet_Thrust_" + i, "BS_KR37_LiftBay");
            Move("BS_KR37_LiftVane_" + i, "BS_KR37_LiftBay");
        }
        for (int i = 1; i <= 6; i++) Move("BS_KR37_LiftLouvre_" + i, "BS_KR37_LiftBay");
        Move("BS_KR37_LiftDoor_L", "BS_KR37_LiftBay");
        Move("BS_KR37_LiftDoor_R", "BS_KR37_LiftBay");
        for (int i = 1; i <= 8; i++)
        {
            Move("BS_KR37_DorsalHatch_" + i, "BS_KR37_DorsalBay");
            Move("Hardpoint_D" + i, "BS_KR37_DorsalBay");
        }
        Move("BS_KR37_Pylon_ST2", "BS_KR37_Wing_In_L");
        Move("BS_KR37_Pylon_ST3", "BS_KR37_Wing_In_L");
        Move("BS_KR37_Pylon_ST4", "BS_KR37_Nacelle_L");
        Move("BS_KR37_Pylon_ST5", "BS_KR37_Fuselage_Center");
        Move("BS_KR37_Pylon_ST6", "BS_KR37_Fuselage_Center");
        Move("BS_KR37_Pylon_ST7", "BS_KR37_Nacelle_R");
        Move("BS_KR37_Pylon_ST8", "BS_KR37_Wing_In_R");
        Move("BS_KR37_Pylon_ST9", "BS_KR37_Wing_In_R");
        Move("LG_Front_Mount", "BS_KR37_Fuselage_Cockpit");
        Move("GearDoor_F_L", "BS_KR37_Fuselage_Cockpit");
        Move("GearDoor_F_R", "BS_KR37_Fuselage_Cockpit");
        Move("LG_Main_Mount_L", "BS_KR37_Fuselage_Center");
        Move("LG_Main_Mount_R", "BS_KR37_Fuselage_Center");
        Move("CanopyMount", "BS_KR37_Fuselage_Cockpit");
        Move("Cockpit", "BS_KR37_Fuselage_Cockpit");
        Move("Scanner", "BS_KR37_Fuselage_Radome");
        Move("FrontCam", "BS_KR37_Fuselage_Cockpit");
        Move("LandingCam", "BS_KR37_Fuselage_Cockpit");
        Move("RearCam", "BS_KR37_Boom_R");
        Move("FlareEjector_L", "BS_KR37_Boom_L");
        Move("FlareEjector_R", "BS_KR37_Boom_R");
        Move("RCS_Nose", "BS_KR37_Fuselage_Radome");
        Move("RCS_Boom_L", "BS_KR37_Boom_L");
        Move("RCS_Boom_R", "BS_KR37_Boom_R");

        // Parent entire outboard visual assembly (Slat_Out, Aileron hinge, WingtipRod, ST1/ST10, tip RCS/lights) under Wing_Out_L/R visual pivot so 95 deg wing fold pivots everything outboard of ±5.90 m together while keeping AeroPart FixedJoints intact.
        ParentOuterWingFoldAssembly(parts, nodes, isPort: true);
        ParentOuterWingFoldAssembly(parts, nodes, isPort: false);
    }

    private static void ParentOuterWingFoldAssembly(Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes, bool isPort)
    {
        string side = isPort ? "_L" : "_R";
        if (!nodes.TryGetValue("BS_KR37_Wing_Out" + side, out Transform wingOutVis) || wingOutVis == null) return;

        if (nodes.TryGetValue("BS_KR37_Slat_Out" + side, out Transform slatOut) && slatOut != null)
            slatOut.SetParent(wingOutVis, true);

        if (parts.TryGetValue("BS_KR37_Aileron" + side, out AeroPart ailPart) && ailPart != null)
        {
            ControlSurface ailCtrl = ailPart.GetComponent<ControlSurface>();
            if (ailCtrl != null && ailCtrl.visibleMesh != null)
                ailCtrl.visibleMesh.transform.SetParent(wingOutVis, true);
        }

        Transform rodParent = wingOutVis;
        if (nodes.TryGetValue("BS_KR37_WingtipRod" + side, out Transform rodVis) && rodVis != null)
        {
            rodVis.SetParent(wingOutVis, true);
            rodParent = rodVis;
        }

        string hpKey = isPort ? "Hardpoint_ST1" : "Hardpoint_ST10";
        if (nodes.TryGetValue(hpKey, out Transform hp) && hp != null)
            hp.SetParent(rodParent, true);

        if (nodes.TryGetValue("RCS_Wing" + side, out Transform rcsWing) && rcsWing != null)
            rcsWing.SetParent(rodParent, true);

        string navKey = isPort ? "NavLight_Port" : "NavLight_Stbd";
        if (nodes.TryGetValue(navKey, out Transform nav) && nav != null)
            nav.SetParent(rodParent, true);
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
    }

    private static void InstallFuelTanks(Dictionary<string, AeroPart> parts, FuelTank template, Aircraft aircraft)
    {
        if (template == null) return;
        aircraft.GetFuelTanks()?.Clear();

        // Split wing (T3) and tail-boom (T4) tank groups symmetrically across L/R AeroParts to prevent lateral fuel imbalance.
        (AeroPart host, float capacityKg)[] tankAllocations =
        {
            (parts["BS_KR37_LiftBay"], Kr37Domain.FuelTankGroups[0].CapacityKg),
            (parts["BS_KR37_Fuselage_Center"], Kr37Domain.FuelTankGroups[1].CapacityKg),
            (parts["BS_KR37_Wing_In_L"], Kr37Domain.FuelTankGroups[2].CapacityKg * 0.5f),
            (parts["BS_KR37_Wing_In_R"], Kr37Domain.FuelTankGroups[2].CapacityKg * 0.5f),
            (parts["BS_KR37_Boom_L"], Kr37Domain.FuelTankGroups[3].CapacityKg * 0.5f),
            (parts["BS_KR37_Boom_R"], Kr37Domain.FuelTankGroups[3].CapacityKg * 0.5f),
        };

        FuelTank donorTemplate = null;
        for (int i = 0; i < tankAllocations.Length; i++)
        {
            (AeroPart host, float capacityKg) = tankAllocations[i];
            FuelTank ft;
            if (i == 0)
            {
                if (template.transform == host.transform)
                {
                    ft = template;
                }
                else
                {
                    ft = host.gameObject.AddComponent<FuelTank>();
                    CopyFuelTankSettings(template, ft);
                    Object.DestroyImmediate(template);
                }
                donorTemplate = ft;
            }
            else
            {
                ft = host.gameObject.AddComponent<FuelTank>();
                CopyFuelTankSettings(donorTemplate, ft);
            }
            ft.aircraft = aircraft;
            ft.part = host;
            ft.fuelCapacity = capacityKg;
            ft.fuelMass = capacityKg;
        }
        aircraft.RecalcFuelCapacity();
    }

    private static void CopyFuelTankSettings(FuelTank src, FuelTank dst)
    {
        if (src == null || dst == null) return;
        dst.leakThreshold = src.leakThreshold;
        dst.leakPerHP = src.leakPerHP;
        dst.maxLeakRate = src.maxLeakRate;
        dst.ignitionBlastMin = src.ignitionBlastMin;
        dst.ignitionBlastMax = src.ignitionBlastMax;
        dst.ignitionPierceMin = src.ignitionPierceMin;
        dst.ignitionPierceMax = src.ignitionPierceMax;
        dst.fireEffect = src.fireEffect;
        dst.fireball = src.fireball;
        dst.leakEffect = src.leakEffect;
    }

    private static void ApplyArmorAndHitPoints(Kr37Domain.PartSpec spec, AeroPart part)
    {
        if (spec.Name == "BS_KR37_Fuselage_Cockpit") part.hitPoints = 260f;
        else if (spec.Name == "BS_KR37_Fuselage_Center") part.hitPoints = 320f;
        else if (spec.Name == "BS_KR37_Engine_L" || spec.Name == "BS_KR37_Engine_R") part.hitPoints = 200f;
        else if (spec.Name == "BS_KR37_LiftBay") part.hitPoints = 190f;
        else part.hitPoints = spec.Critical ? 150f : 85f;

        if (spec.ArmorThicknessMm > 0f)
        {
            part.armorProperties = new ArmorProperties
            {
                pierceArmor = spec.ArmorThicknessMm * spec.PierceResistance,
                blastArmor = spec.ArmorThicknessMm * spec.BlastResistance,
                fireArmor = spec.ArmorThicknessMm * 1.2f,
                pierceTolerance = 180f * spec.PierceResistance,
                blastTolerance = 260f * spec.BlastResistance,
                fireTolerance = 220f,
                overpressureLimit = 280f * spec.BlastResistance,
            };
        }
    }

    private static void ApplyAeroStats(string name, AeroPart part)
    {
        switch (name)
        {
            case "BS_KR37_Fuselage_Center": part.SetWingArea(3.5f); part.dragArea = 0.55f; break;
            case "BS_KR37_Wing_In_L":
            case "BS_KR37_Wing_In_R": part.SetWingArea(14.0f); part.dragArea = 0.22f; break;
            case "BS_KR37_Wing_Out_L":
            case "BS_KR37_Wing_Out_R": part.SetWingArea(5.5f); part.dragArea = 0.12f; break;
            case "BS_KR37_LERX_L":
            case "BS_KR37_LERX_R": part.SetWingArea(1.6f); part.dragArea = 0.08f; break;
            case "BS_KR37_Canard_L":
            case "BS_KR37_Canard_R": part.SetWingArea(1.6f); part.dragArea = 0.05f; break;
            case "BS_KR37_Flap_L":
            case "BS_KR37_Flap_R": part.SetWingArea(2.0f); part.dragArea = 0.04f; break;
            case "BS_KR37_Aileron_L":
            case "BS_KR37_Aileron_R": part.SetWingArea(1.4f); part.dragArea = 0.03f; break;
            case "BS_KR37_Fin_L":
            case "BS_KR37_Fin_R": part.SetWingArea(3.9f); part.dragArea = 0.07f; break;
            case "BS_KR37_Rudder_L":
            case "BS_KR37_Rudder_R": part.SetWingArea(1.1f); part.dragArea = 0.03f; break;
            case "BS_KR37_Tailplane_L":
            case "BS_KR37_Tailplane_R": part.SetWingArea(4.6f); part.dragArea = 0.05f; break;
            default: part.SetWingArea(0.4f); part.dragArea = 0.08f; break;
        }
    }

    private static bool IsControlSurface(string name) =>
        name == "BS_KR37_Canard_L" || name == "BS_KR37_Canard_R" ||
        name == "BS_KR37_Flap_L" || name == "BS_KR37_Flap_R" ||
        name == "BS_KR37_Aileron_L" || name == "BS_KR37_Aileron_R" ||
        name == "BS_KR37_Tailplane_L" || name == "BS_KR37_Tailplane_R" ||
        name == "BS_KR37_Rudder_L" || name == "BS_KR37_Rudder_R";

    private static void ConfigureControlSurface(string name, ControlSurface surf)
    {
        surf.pitchRange = 0f;
        surf.rollRange = 0f;
        surf.yawRange = 0f;
        surf.brakeRange = 0f;
        surf.flap = false;
        surf.servoSpeed = 140f;
        switch (name)
        {
            case "BS_KR37_Canard_L":
            case "BS_KR37_Canard_R": surf.pitchRange = 25f; surf.servoSpeed = 180f; break;
            case "BS_KR37_Tailplane_L": surf.pitchRange = -24f; surf.rollRange = -10f; surf.servoSpeed = 180f; break;
            case "BS_KR37_Tailplane_R": surf.pitchRange = -24f; surf.rollRange = 10f; surf.servoSpeed = 180f; break;
            case "BS_KR37_Flap_L":
            case "BS_KR37_Flap_R": surf.flap = true; surf.pitchRange = 35f; surf.servoSpeed = 80f; break;
            case "BS_KR37_Aileron_L": surf.rollRange = -22f; break;
            case "BS_KR37_Aileron_R": surf.rollRange = 22f; break;
            case "BS_KR37_Rudder_L":
            case "BS_KR37_Rudder_R": surf.yawRange = 28f; break;
        }
    }

    private static void BindSlatsAndFbw(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        ControlsFilter filter = aircraft.GetComponentInChildren<ControlsFilter>(true);
        if (filter != null && filter.flyByWire != null)
        {
            filter.flyByWire.gLimitPositive = Kr37Domain.AircraftGLimit;
            filter.flyByWire.cornerSpeed = 135f;
            filter.flyByWire.maxRollSpeed = 210f;
            filter.flyByWire.maxRollAngularVel = 6.5f;
            filter.flyByWire.maxPitchAngularVel = 2.8f;
            filter.flyByWire.pFactorFast = 16f;
            filter.flyByWire.yawTightness = 2.2f;
        }

        string[] slatNames = { "BS_KR37_Slat_In_L", "BS_KR37_Slat_In_R", "BS_KR37_Slat_Out_L", "BS_KR37_Slat_Out_R" };
        var slats = new List<Transform>(4);
        for (int i = 0; i < slatNames.Length; i++)
            if (nodes.TryGetValue(slatNames[i], out Transform st) && st != null) slats.Add(st);
        if (slats.Count > 0)
            aircraft.gameObject.AddComponent<Kr37SlatsAnimator>().Bind(aircraft, slats.ToArray());
    }

    private static Transform CreateAlignedLiftNormal(AeroPart part, Quaternion worldRot)
    {
        var go = new GameObject(part.name + "_LiftNormal");
        go.transform.SetParent(part.transform, false);
        go.transform.SetPositionAndRotation(part.transform.position, worldRot);
        return go.transform;
    }

    private static void AttachCollidersAndLods(AeroPart part, Transform visualRoot, Dictionary<string, Transform> nodes)
    {
        Transform colliderNode = nodes.TryGetValue(visualRoot.name + "_Collider", out Transform colTf) ? colTf : null;
        Mesh colMesh = null;
        if (colliderNode != null && colliderNode.TryGetComponent(out MeshFilter colFilter) && colFilter != null)
            colMesh = colFilter.sharedMesh;
        if (colMesh == null && visualRoot.TryGetComponent(out MeshFilter visFilter) && visFilter != null)
            colMesh = visFilter.sharedMesh;

        if (colMesh != null && colMesh.vertexCount >= 4)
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

    private static void RefitGear(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        LandingGear[] gears = aircraft.GetComponentsInChildren<LandingGear>(true);
        if (gears == null || gears.Length < 3) return;

        LandingGear noseGear = null;
        LandingGear leftGear = null;
        LandingGear rightGear = null;
        for (int i = 0; i < gears.Length; i++)
        {
            LandingGear lg = gears[i];
            if (lg == null) continue;
            if (lg.steering || lg.name.IndexOf("_F", StringComparison.OrdinalIgnoreCase) >= 0) noseGear = lg;
            else if (lg.name.IndexOf("_L", StringComparison.OrdinalIgnoreCase) >= 0) leftGear = lg;
            else if (lg.name.IndexOf("_R", StringComparison.OrdinalIgnoreCase) >= 0) rightGear = lg;
        }

        RebindGear(aircraft, noseGear, nodes, "LG_Front_Mount", "Gear_F", "Gear_F_Lower", new[] { "Wheel_F" }, "GearArm_F",
            "GearDoor_F_L", "GearDoor_F_R", Kr37Domain.NoseGear, true);
        RebindGear(aircraft, leftGear, nodes, "LG_Main_Mount_L", "Gear_L", "Bogie_L", new[] { "Wheel_L", "Wheel_L_Aft" }, "GearArm_L",
            "GearDoor_L", "GearDoor_Inboard_L", Kr37Domain.MainGear, false);
        RebindGear(aircraft, rightGear, nodes, "LG_Main_Mount_R", "Gear_R", "Bogie_R", new[] { "Wheel_R", "Wheel_R_Aft" }, "GearArm_R",
            "GearDoor_R", "GearDoor_Inboard_R", Kr37Domain.MainGear, false);
    }

    private static void RebindGear(
        Aircraft aircraft,
        LandingGear lg,
        Dictionary<string, Transform> nodes,
        string mountKey, string strutKey, string unsprungKey, string[] wheelKeys, string braceKey,
        string doorKey, string partnerDoorKey, Kr37Domain.GearSpec spec, bool isNose)
    {
        if (lg == null) return;
        Transform mount = nodes.TryGetValue(mountKey, out Transform m) ? m : null;
        Transform strut = nodes.TryGetValue(strutKey, out Transform s) ? s : null;
        Transform unsprung = nodes.TryGetValue(unsprungKey, out Transform u) ? u : null;
        var wheels = new List<Transform>(wheelKeys.Length);
        for (int i = 0; i < wheelKeys.Length; i++)
            if (nodes.TryGetValue(wheelKeys[i], out Transform wt) && wt != null) wheels.Add(wt);
        if (mount == null || strut == null || unsprung == null || wheels.Count == 0) return;
        Transform root = aircraft.transform;

        AeroPart part = mount.GetComponentInParent<AeroPart>(true);
        if (part != null) lg.attachedPart = part;

        lg.transform.SetParent(mount, false);
        lg.transform.localPosition = Vector3.zero;
        lg.transform.localScale = Vector3.one;
        lg.transform.rotation = root.rotation;
        strut.SetParent(mount, true);
        foreach (Renderer r in lg.GetComponentsInChildren<Renderer>(true))
            if (r != null && r.transform.IsChildOf(lg.transform)) r.enabled = false;
        foreach (BoxCollider bc in lg.GetComponentsInChildren<BoxCollider>(true))
            if (bc != null) bc.enabled = false;

        // The game slides the unsprung pivot along the strut and steers it, so it has to sit on the axle (bogie centre).
        Vector3 axle = Vector3.zero;
        for (int i = 0; i < wheels.Count; i++) axle += wheels[i].position;
        axle /= wheels.Count;
        Transform pivot = new GameObject(unsprungKey + "_Axle").transform;
        pivot.SetParent(mount, false);
        pivot.position = axle;
        unsprung.SetParent(pivot, true);
        lg.unsprung = pivot.gameObject;
        lg.axle = pivot;
        lg.strutRotationTransform = pivot;
        lg.strutRotation = 0f;
        lg.wheels = wheels.ToArray();
        lg.joints = Array.Empty<LandingGear.IKJoint>();
        lg.steering = isNose;

        lg.wheelRadius = spec.WheelRadius;
        lg.suspensionTravel = spec.Travel;
        lg.maxCompression = spec.MaxCompression;
        lg.springRate = spec.SpringRate;
        lg.dampingRate = spec.DampingRate;
        lg.contactArea = spec.ContactArea;

        // Zero compression is the modelled pose: weight strokes the oleo into its cylinder instead of hanging a gap below it.
        Vector3 stop = axle + root.up * (spec.Travel - spec.WheelRadius);
        if (lg.bumpStop != null)
        {
            lg.bumpStop.transform.SetParent(mount, true);
            lg.bumpStop.transform.SetPositionAndRotation(stop, root.rotation);
        }
        if (lg.castPoint != null)
        {
            lg.castPoint.SetParent(mount, true);
            lg.castPoint.SetPositionAndRotation(stop, root.rotation);
        }
        if (lg.dust != null)
        {
            lg.dust.transform.SetParent(pivot, true);
            lg.dust.transform.position = axle - root.up * spec.WheelRadius;
            if (lg.dust.TryGetComponent(out ParticleSystemRenderer dustRenderer)) dustRenderer.enabled = true;
        }

        lg.gearHinge = mount;
        lg.foldDegrees = spec.FoldDegrees;
        lg.hingeFoldMotion = mount.parent.InverseTransformVector(root.TransformVector(new Vector3(0f, spec.FoldLift, spec.FoldShift)));
        var moving = new List<GearPart>(2);
        // The main bogie counter-rotates against the fold so it stows level instead of standing its wheels on end.
        if (!isNose) moving.Add(new GearPart { transform = unsprung, foldAngles = new Vector3(-spec.FoldDegrees, 0f, 0f) });
        Transform brace = nodes.TryGetValue(braceKey, out Transform b) ? b : null;
        if (brace != null && brace.TryGetComponent(out MeshFilter braceMesh) && braceMesh.sharedMesh != null)
        {
            // The drag brace keeps its fuselage pivot and swings after the leg instead of folding out through the skin.
            Vector3 legEnd = brace.TransformPoint(2f * braceMesh.sharedMesh.bounds.center);
            Transform aim = new GameObject(braceKey + "_Aim").transform;
            aim.SetParent(mount.parent, false);
            aim.SetPositionAndRotation(brace.position, Quaternion.LookRotation(legEnd - brace.position, root.up));
            brace.SetParent(aim, true);
            Transform target = new GameObject(braceKey + "_Target").transform;
            target.SetParent(mount, false);
            target.position = legEnd;
            moving.Add(new GearPart { transform = aim, target = target });
        }
        lg.movingParts = moving.ToArray();

        Transform door = nodes.TryGetValue(doorKey, out Transform d) ? d : null;
        Transform partner = nodes.TryGetValue(partnerDoorKey, out Transform pd) ? pd : null;
        lg.gearDoors = new List<LandingGear.GearDoor>(2);
        if (door != null && partner != null)
        {
            Vector3 doorHinge = door.position;
            lg.gearDoors.Add(BindDoor(door, partner.position, root));
            lg.gearDoors.Add(BindDoor(partner, doorHinge, root));
        }

        var art = new List<Renderer>();
        foreach (Renderer r in mount.GetComponentsInChildren<Renderer>(true))
            if (r != null && r.enabled) art.Add(r);
        if (brace != null) art.AddRange(brace.GetComponentsInChildren<Renderer>(true));
        mount.gameObject.AddComponent<Kr37GearLeg>().Bind(lg, art.ToArray(), isNose ? lg.steeringLock : 0f);
    }

    // Doors are modelled open, hanging straight down from their hinge line, and the game snaps a closing door to
    // localEulerAngles zero, so each door hangs from a hinge posed shut (panel swung onto the line to its partner door's
    // hinge) and opens from zero. The mesh bounds are no guide: the actuator horn pulls them inboard.
    private static LandingGear.GearDoor BindDoor(Transform door, Vector3 partnerHinge, Transform root)
    {
        Vector3 axis = root.forward;
        float swing = Vector3.SignedAngle(-root.up, Vector3.ProjectOnPlane(partnerHinge - door.position, axis), axis);
        Transform hinge = new GameObject(door.name + "_Hinge").transform;
        hinge.SetParent(door.parent, false);
        hinge.SetPositionAndRotation(door.position, Quaternion.AngleAxis(swing, axis) * door.rotation);
        door.SetParent(hinge, true);
        Vector3 open = door.localEulerAngles;
        return new LandingGear.GearDoor
        {
            transform = door,
            closedAngle = Vector3.zero,
            openAngle = new Vector3(Mathf.DeltaAngle(0f, open.x), Mathf.DeltaAngle(0f, open.y), Mathf.DeltaAngle(0f, open.z)),
        };
    }

    private static void RefitSensorsAndLights(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        AeroPart rootPart = aircraft.GetComponent<AeroPart>();
        AeroPart cockpitPart = ResolveNodePart(nodes, "BS_KR37_Fuselage_Cockpit", rootPart);
        AeroPart radomePart = ResolveNodePart(nodes, "BS_KR37_Fuselage_Radome", rootPart);
        AeroPart boomRPart = ResolveNodePart(nodes, "BS_KR37_Boom_R", rootPart);

        Radar radar = aircraft.GetComponentInChildren<Radar>(true);
        if (radar != null && nodes.TryGetValue("Scanner", out Transform scan) && scan != null)
        {
            radar.transform.SetParent(scan, false);
            radar.transform.localPosition = Vector3.zero;
            radar.transform.rotation = aircraft.transform.rotation;
        }
        TargetCam cam = aircraft.GetComponentInChildren<TargetCam>(true);
        if (cam != null)
        {
            cam.attachedPart = cockpitPart;
            if (nodes.TryGetValue("FrontCam", out Transform fcam) && fcam != null)
            {
                cam.transform.SetParent(fcam, false);
                cam.transform.localPosition = Vector3.zero;
                cam.transform.rotation = aircraft.transform.rotation;
                cam.camMountForward = fcam;
            }
            if (nodes.TryGetValue("LandingCam", out Transform lcam) && lcam != null) cam.camMountLanding = lcam;
            if (nodes.TryGetValue("RearCam", out Transform rcam) && rcam != null) cam.camMountRear = rcam;
        }

        LaserDesignator ld = aircraft.GetComponentInChildren<LaserDesignator>(true);
        if (ld != null)
        {
            ld.unitPart = cockpitPart;
            if (nodes.TryGetValue("FrontCam", out Transform fcam2) && fcam2 != null)
            {
                ld.transform.SetParent(fcam2, false);
                ld.transform.localPosition = Vector3.zero;
            }
        }

        RadarLocator rl = aircraft.GetComponentInChildren<RadarLocator>(true);
        if (rl != null)
        {
            rl.essentialParts = new UnitPart[] { rootPart, radomePart, boomRPart };
        }

        NavLights nav = aircraft.GetComponentInChildren<NavLights>(true);
        if (nav != null && GameRefs.NativeCore.NavLightsList != null)
        {
            if (GameRefs.NativeCore.NavLightsList.GetValue(nav) is Array arr && GameRefs.NativeCore.NavLightType != null)
            {
                var valid = new List<object>(arr.Length);
                for (int i = 0; i < arr.Length; i++)
                {
                    object item = arr.GetValue(i);
                    if (item == null) continue;
                    Renderer r = GameRefs.NativeCore.NavLightRenderer?.GetValue(item) as Renderer;
                    if (r == null) continue;
                    GameRefs.NativeCore.NavLightPart?.SetValue(item, rootPart);
                    valid.Add(item);
                }
                Array clean = Array.CreateInstance(GameRefs.NativeCore.NavLightType, valid.Count);
                for (int i = 0; i < valid.Count; i++) clean.SetValue(valid[i], i);
                GameRefs.NativeCore.NavLightsList.SetValue(nav, clean);
            }
        }

        Countermeasure[] cms = aircraft.GetComponentsInChildren<Countermeasure>(true);
        Transform fl = nodes.TryGetValue("FlareEjector_L", out Transform tfl) ? tfl : null;
        Transform fr = nodes.TryGetValue("FlareEjector_R", out Transform tfr) ? tfr : null;
        for (int i = 0; i < cms.Length; i++)
        {
            if (cms[i] == null) continue;
            Transform dst = (i % 2 == 0) ? fl : fr;
            if (dst == null) dst = fl != null ? fl : fr;
            if (dst == null) continue;
            cms[i].transform.SetParent(dst, false);
            cms[i].transform.localPosition = Vector3.zero;
            cms[i].transform.rotation = aircraft.transform.rotation;
        }
    }

    private static AeroPart ResolveNodePart(Dictionary<string, Transform> nodes, string name, AeroPart fallback)
    {
        if (nodes != null && nodes.TryGetValue(name, out Transform t) && t != null)
        {
            AeroPart p = t.GetComponentInParent<AeroPart>(true);
            if (p != null) return p;
        }
        return fallback;
    }
}

internal sealed class Kr37SlatsAnimator : MonoBehaviour
{
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Transform[] slats;
    private Quaternion[] rest;
    private float[] direction;
    private float angle;

    internal void Bind(Aircraft ac, Transform[] nodes)
    {
        aircraft = ac;
        slats = nodes;
    }

    private void Awake()
    {
        if (aircraft == null || slats == null) return;
        rest = new Quaternion[slats.Length];
        direction = new float[slats.Length];
        for (int i = 0; i < slats.Length; i++)
        {
            if (slats[i] == null) continue;
            rest[i] = slats[i].localRotation;
            direction[i] = Vector3.Dot(slats[i].right, aircraft.transform.right) < 0f ? -1f : 1f;
        }
    }

    private void Update()
    {
        if (aircraft == null || rest == null) return;
        bool wantDeploy = aircraft.speed < 145f || aircraft.gearDeployed;
        float target = wantDeploy ? 22f : 0f;
        if (!Mathf.Approximately(angle, target))
        {
            angle = Mathf.MoveTowards(angle, target, 45f * Time.deltaTime);
            for (int i = 0; i < slats.Length; i++)
                if (slats[i] != null) slats[i].localRotation = rest[i] * Quaternion.AngleAxis(angle * direction[i], Vector3.right);
        }
    }
}

// Per-leg runtime for the KR-37 gear. Hides the leg's art while it is folded away: nothing of a stowed leg shows behind
// shut doors anyway. On the nose leg it also narrows the steering lock with speed so a full-lock taxi turn cannot tip it.
// shortcut: stowed legs are hidden, not fitted (the twin nose wheels stand taller than their well is deep and would poke
// through the cockpit floor); deepen the nose well in the art if stowed gear ever has to be seen.
internal sealed class Kr37GearLeg : MonoBehaviour
{
    [SerializeField] private LandingGear gear;
    [SerializeField] private Renderer[] art;
    [SerializeField] private float maxSteerLock;
    private bool hidden;

    internal void Bind(LandingGear leg, Renderer[] renderers, float steerLock)
    {
        gear = leg;
        art = renderers;
        maxSteerLock = steerLock;
    }

    private void LateUpdate()
    {
        if (gear != null && maxSteerLock != 0f)
            gear.steeringLock = Mathf.Sign(maxSteerLock) *
                Kr37Domain.NoseSteerLockDeg(Mathf.Abs(gear.groundSpeed), Mathf.Abs(maxSteerLock));
        bool stowed = gear != null && gear.foldAmount >= 0.98f;
        if (stowed == hidden) return;
        hidden = stowed;
        for (int i = 0; i < art.Length; i++)
            if (art[i] != null) art[i].enabled = !stowed;
    }
}

internal sealed class Kr37CollisionFilter : MonoBehaviour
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

    internal void IgnoreInternalContacts()
    {
        if (aircraft != null && (colliders == null || colliders.Length < 2))
            colliders = aircraft.GetComponentsInChildren<Collider>(true);
        // Stores (drop tanks, bay missiles) spawn after the prefab and parts unparent at runtime, so gather from every live part too.
        var all = new HashSet<Collider>(colliders ?? Array.Empty<Collider>());
        if (aircraft != null && aircraft.partLookup != null)
            foreach (UnitPart part in aircraft.partLookup)
                if (part != null) all.UnionWith(part.GetComponentsInChildren<Collider>(true));
        all.Remove(null);
        if (all.Count < 2) return;
        var list = new List<Collider>(all);
        for (int i = 0; i < list.Count; i++)
            for (int j = i + 1; j < list.Count; j++)
                Physics.IgnoreCollision(list[i], list[j], true);
    }
}

internal static class Kr37Hangars
{
    private static readonly string[] BayKeys = { "Darkreach", "QuadVTOL1" };

    internal static void Include(Hangar hangar)
    {
        AircraftDefinition aircraft = Kr37Template.Definition;
        AircraftDefinition[] available = hangar != null ? hangar.availableAircraft : null;
        if (aircraft == null || available == null) return;

        // Fighter shelter doors close on the 19 m hull and snap the radome and booms, so only bays sized for a Darkreach or a Tarantula take it.
        bool allowed = MissionProfile.AllowsModule(Kr37Template.Subsystem) &&
                       Array.Exists(available, d => d != null && Array.IndexOf(BayKeys, d.jsonKey) >= 0);
        int index = Array.IndexOf(available, aircraft);
        if (allowed)
        {
            if (index >= 0) return;
            Array.Resize(ref available, available.Length + 1);
            available[available.Length - 1] = aircraft;
            hangar.availableAircraft = available;
        }
        else if (index >= 0)
        {
            var trimmed = new AircraftDefinition[available.Length - 1];
            if (index > 0) Array.Copy(available, 0, trimmed, 0, index);
            if (index < available.Length - 1) Array.Copy(available, index + 1, trimmed, index, available.Length - index - 1);
            hangar.availableAircraft = trimmed;
        }
    }

    internal static void MatchSupply(FactionHQ hq)
    {
        if (!MissionProfile.AllowsModule(Kr37Template.Subsystem)) return;
        AircraftDefinition aircraft = Kr37Template.Definition;
        if (hq == null || aircraft == null || hq.AircraftSupply.ContainsKey(aircraft) ||
            hq.restrictedAircraft.Contains(aircraft.jsonKey) || hq.restrictedAircraft.Contains(Kr37Template.DonorKey)) return;
        if (Encyclopedia.Lookup.TryGetValue(Kr37Template.DonorKey, out UnitDefinition donor) && hq.GetUnitSupply(donor) > 0)
            hq.ModifyUnitSupply(aircraft, hq.GetUnitSupply(donor));
    }
}
