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
    private static Encyclopedia catalogue;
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
        catalogue = encyclopedia;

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
        // Take the definitions out of the catalogue lists before destroying them, as NightjarTemplate.Reset does.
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
        if (prefabHolder != null)
        {
            Object.Destroy(prefabHolder);
            prefabHolder = null;
        }
        Kr37Krd9Store.Reset(catalogue);
        catalogue = null;
        Kr37Visuals.Release();
    }

    // LookupIndex is the network id: null a middle slot so later entries keep theirs, trim a trailing one.
    internal static void DropIndex(Encyclopedia encyclopedia, Object definition)
    {
        if (encyclopedia == null || encyclopedia.IndexLookup == null || definition == null || !(definition is INetworkDefinition net)) return;
        int index = encyclopedia.IndexLookup.IndexOf(net);
        if (index >= 0)
        {
            if (index == encyclopedia.IndexLookup.Count - 1) encyclopedia.IndexLookup.RemoveAt(index);
            else encyclopedia.IndexLookup[index] = null;
        }
        net.LookupIndex = null;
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
            "four lift jets and twin swivel nozzles for short landings. " +
            $"The extended dorsal bay carries up to {Kr37Domain.DorsalCellCount} KRD-9 Kanyuks in three rows.";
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
        RefitSensorsAndLights(aircraft, nodes, encyclopedia);
        Kr37Weapons.Refit(aircraft, parameters, nodes, encyclopedia.weaponMounts ?? new List<WeaponMount>());
        Kr37Cockpit.Refit(aircraft, parameters, nodes);
        AirframeEffects.ShowDonorParticles(aircraft);
        // The FS-20 vortex and wing-vapour points sit mid-span on the KR-37's much longer wing.
        AirframeEffects.RehomeVapour(aircraft, "wingtipvortex_L", "BS_KR37_WingtipRod_L", new Vector3(.5f, .5f, 0f));
        AirframeEffects.RehomeVapour(aircraft, "wingtipvortex_R", "BS_KR37_WingtipRod_R", new Vector3(.5f, .5f, 0f));
        AirframeEffects.RehomeVapour(aircraft, "wingVapor_L", "BS_KR37_Wing_In_L", new Vector3(.5f, 1f, .5f));
        AirframeEffects.RehomeVapour(aircraft, "wingVapor_R", "BS_KR37_Wing_In_R", new Vector3(.5f, 1f, .5f));
        AirframeHitboxes.Wire(aircraft);

        Kr37CollisionFilter collisionFilter = prefab.AddComponent<Kr37CollisionFilter>();
        collisionFilter.Configure(aircraft);

        // Far and remote copies fly definition.mass (SetSimplePhysics); the clone still carries the light FS-20's.
        float totalMass = 0f;
        foreach (UnitPart part in prefab.GetComponentsInChildren<UnitPart>(true))
            if (part != null) totalMass += part.mass;
        if (totalMass > 1000f) def.mass = totalMass;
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
        AudioClip breakClip = null;
        foreach (AeroPart donor in donorParts)
        {
            if (donor == null || donor.Joints == null) continue;
            foreach (PartJoint joint in donor.Joints)
                if (joint.breakSound != null) { breakClip = joint.breakSound; break; }
            if (breakClip != null) break;
        }

        // Debris bursts, the canopy hit sound and tank roles come from the matching FS-20 parts before they are destroyed.
        GameObject[] fragMed = Array.Empty<GameObject>(), fragSmall = Array.Empty<GameObject>();
        AudioClip canopyHit = null;
        foreach (AeroPart donor in donorParts)
        {
            if (donor == null) continue;
            if (donor.name == "cockpit") canopyHit = donor.hitSound;
            if (donor.disintegrationEffects == null || donor.disintegrationEffects.Length == 0) continue;
            if (donor.name == "liftFan" || donor.name == "engine") fragMed = donor.disintegrationEffects;
            else if (donor.name == "cockpit") fragSmall = donor.disintegrationEffects;
        }
        FuelTank wingTank = null, boomTank = null;
        foreach (FuelTank tank in aircraft.GetComponentsInChildren<FuelTank>(true))
        {
            if (tank == null) continue;
            string host = tank.part != null ? tank.part.name : tank.name;
            if (host == "wingRoot_L") wingTank = tank;
            else if (host == "tail_L") boomTank = tank;
        }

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
            part.hitSound = spec.Name == "BS_KR37_Fuselage_Cockpit" && canopyHit != null ? canopyHit : rootAero.hitSound;
            // As on the FS-20: lift fan and engines throw fragments_med, structure fragments_small, control surfaces nothing.
            part.disintegrationEffects = spec.Name == "BS_KR37_LiftBay" || spec.Name.StartsWith("BS_KR37_Engine_", StringComparison.Ordinal) ? fragMed
                : IsControlSurface(spec.Name) || spec.Name.StartsWith("BS_KR37_WingtipRod_", StringComparison.Ordinal) ? Array.Empty<GameObject>()
                : fragSmall;
            part.disintegrateObjects = Array.Empty<GameObject>();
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
            // A destroyed engine, wing or lift bay should fail locally. Critical in
            // PartSpec describes a load-bearing joint, independent of the unit kill.
            part.criticalPart = part == rootAero || spec.Name == "BS_KR37_Fuselage_Cockpit";
            part.mass = spec.MassKg;
            part.baseMass = spec.MassKg;
            part.centerOfLift = Vector3.zero;
            part.airflowChanneling = 0f;
            part.structuralThreshold = part == rootAero ? 0f : spec.Critical ? 10f : IsControlSurface(spec.Name) ? 28f : 18f;
            part.integrityThreshold = -50f;
            part.collisionSize = Vector3.one * 0.35f;

            ApplyAeroStats(spec.Name, part);
            ApplyDurability(spec, part, rootAero);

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
                    if (isFin)
                    {
                        // The imported rudder's up vector follows the swept, canted hinge. The game
                        // turns about local X. Point that axis down the hinge on both sides so a
                        // positive pedal still pushes the tail left and neutral has no side force.
                        Vector3 down = -vis.up;
                        aeroFrame = Quaternion.LookRotation(Vector3.ProjectOnPlane(aircraft.transform.forward, down),
                            Vector3.Cross(aircraft.transform.forward, down));
                    }
                    else if (spec.Name.StartsWith("BS_KR37_Flap_", StringComparison.Ordinal) ||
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
        foreach (Kr37Domain.PartSpec spec in Kr37Domain.ExteriorParts)
            if (spec.ParentName != null)
                Kr37Fracture.Bind(nodes, spec.Name, partByName[spec.Name], partByName[spec.ParentName], breakClip);

        // Strip unused donor HighLiftDevice, Airbrake, ControlSurfaces & AeroPart components so only our 32 AeroParts remain.
        // The donor FuelTanks go in InstallFuelTanks, once they have been copied.
        foreach (HighLiftDevice hld in aircraft.GetComponentsInChildren<HighLiftDevice>(true))
            if (hld != null) Object.DestroyImmediate(hld);
        foreach (Airbrake ab in aircraft.GetComponentsInChildren<Airbrake>(true))
            if (ab != null) Object.DestroyImmediate(ab);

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

        InstallFuelTanks(partByName, templateTank, wingTank, boomTank, aircraft);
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
        Keep<TargetDetector>();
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
        for (int i = 1; i <= Kr37Domain.DorsalCellCount; i++)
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
        Move("NavLight_Tail", "BS_KR37_Boom_L"); // sits on the port boom end, so it leaves with that boom

        // Share the fold axis across the outer wing, aileron and tip while preserving native part ownership.
        ParentOuterWingFoldAssembly(parts, nodes, isPort: true);
        ParentOuterWingFoldAssembly(parts, nodes, isPort: false);
    }

    private static void ParentOuterWingFoldAssembly(Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes, bool isPort)
    {
        string side = isPort ? "_L" : "_R";
        if (!nodes.TryGetValue("BS_KR37_Wing_Out" + side, out Transform wingOutVis) || wingOutVis == null) return;

        if (nodes.TryGetValue("BS_KR37_Slat_Out" + side, out Transform slatOut) && slatOut != null)
            slatOut.SetParent(wingOutVis, true);

        // The wing, aileron and tip have separate native bodies. Each needs its own
        // copy of the fold pivot above its art, collider and LODs. Keep the servo's
        // local rotation independent of the fold and never move a physics joint.
        void AddFoldPivot(AeroPart owner, Transform visual)
        {
            Transform pivot = new GameObject(owner.name + "_FoldPivot").transform;
            pivot.SetParent(owner.transform, false);
            pivot.SetPositionAndRotation(wingOutVis.position, wingOutVis.rotation);
            visual.SetParent(pivot, true);
        }

        if (parts.TryGetValue("BS_KR37_Aileron" + side, out AeroPart ailPart) && ailPart != null)
        {
            ControlSurface ailCtrl = ailPart.GetComponent<ControlSurface>();
            if (ailCtrl != null && ailCtrl.visibleMesh != null)
                AddFoldPivot(ailPart, ailCtrl.visibleMesh.transform);
        }

        Transform rodParent = wingOutVis;
        if (nodes.TryGetValue("BS_KR37_WingtipRod" + side, out Transform rodVis) && rodVis != null &&
            parts.TryGetValue(rodVis.name, out AeroPart rodPart) && rodPart != null)
        {
            AddFoldPivot(rodPart, rodVis);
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

    private static void InstallFuelTanks(Dictionary<string, AeroPart> parts, FuelTank coreTank, FuelTank wingTank, FuelTank boomTank, Aircraft aircraft)
    {
        if (coreTank == null) return;
        if (wingTank == null) wingTank = coreTank;
        if (boomTank == null) boomTank = coreTank;
        aircraft.GetFuelTanks()?.Clear();

        // Split wing (T3) and tail-boom (T4) tank groups symmetrically across L/R AeroParts to prevent lateral fuel imbalance.
        // Each copies the FS-20 tank in the same place: fuselage, wing root or tail.
        (AeroPart host, float capacityKg, FuelTank donor)[] tankAllocations =
        {
            (parts["BS_KR37_LiftBay"], Kr37Domain.FuelTankGroups[0].CapacityKg, coreTank),
            (parts["BS_KR37_Fuselage_Center"], Kr37Domain.FuelTankGroups[1].CapacityKg, coreTank),
            (parts["BS_KR37_Wing_In_L"], Kr37Domain.FuelTankGroups[2].CapacityKg * 0.5f, wingTank),
            (parts["BS_KR37_Wing_In_R"], Kr37Domain.FuelTankGroups[2].CapacityKg * 0.5f, wingTank),
            (parts["BS_KR37_Boom_L"], Kr37Domain.FuelTankGroups[3].CapacityKg * 0.5f, boomTank),
            (parts["BS_KR37_Boom_R"], Kr37Domain.FuelTankGroups[3].CapacityKg * 0.5f, boomTank),
        };

        var tanks = new FuelTank[tankAllocations.Length];
        for (int i = 0; i < tankAllocations.Length; i++)
        {
            (AeroPart host, float capacityKg, FuelTank donor) = tankAllocations[i];
            FuelTank ft = host.gameObject.AddComponent<FuelTank>();
            CopyFuelTankSettings(donor, ft);
            ft.aircraft = aircraft;
            ft.part = host;
            ft.fuelCapacity = capacityKg;
            ft.fuelMass = capacityKg;
            tanks[i] = ft;
        }
        // No connectedTanks: FS-20 tanks have none, and a link to the tank on the critical root would add a kill path.
        foreach (FuelTank ft in aircraft.GetComponentsInChildren<FuelTank>(true))
            if (ft != null && Array.IndexOf(tanks, ft) < 0) Object.DestroyImmediate(ft);
        aircraft.RecalcFuelCapacity();
    }

    private static void CopyFuelTankSettings(FuelTank src, FuelTank dst)
    {
        if (src == null || dst == null) return;
        dst.leakThreshold = src.leakThreshold;
        dst.leakPerHP = src.leakPerHP;
        dst.maxLeakRate = src.maxLeakRate;
        dst.ruptureGMin = src.ruptureGMin;
        dst.ruptureGMax = src.ruptureGMax;
        dst.ignitionGMin = src.ignitionGMin;
        dst.ignitionGMax = src.ignitionGMax;
        dst.ignitionBlastMin = src.ignitionBlastMin;
        dst.ignitionBlastMax = src.ignitionBlastMax;
        dst.ignitionPierceMin = src.ignitionPierceMin;
        dst.ignitionPierceMax = src.ignitionPierceMax;
        dst.fireIntensity = src.fireIntensity;
        dst.fireEffect = src.fireEffect;
        dst.fireball = src.fireball;
        dst.leakEffect = src.leakEffect;
    }

    private static void ApplyDurability(Kr37Domain.PartSpec spec, AeroPart part, AeroPart core)
    {
        // UnitPart resets HP on spawn and repair. Keep its 0..100 scale for the
        // shared skin shader, joints and cockpit readouts. Tolerance sets durability.
        part.hitPoints = 100f;
        if (part == core) return;
        ArmorProperties baseline = core.armorProperties ?? new ArmorProperties();
        float factor = IsControlSurface(spec.Name) ? .65f : spec.Critical ? 1f : .82f;
        // Plating adds to the donor's stock armor (FS-20 panels: pierce 15, blast 60); the factor scales tolerance only.
        part.armorProperties = new ArmorProperties
        {
            pierceArmor = baseline.pierceArmor + spec.ArmorThicknessMm * spec.PierceResistance,
            blastArmor = baseline.blastArmor + spec.ArmorThicknessMm * spec.BlastResistance,
            fireArmor = baseline.fireArmor + spec.ArmorThicknessMm * 1.2f,
            pierceTolerance = Mathf.Max(1f, baseline.pierceTolerance) * factor * spec.PierceResistance,
            blastTolerance = Mathf.Max(1f, baseline.blastTolerance) * factor * spec.BlastResistance,
            fireTolerance = Mathf.Max(1f, baseline.fireTolerance * factor),
            overpressureLimit = Mathf.Max(1f, baseline.overpressureLimit) * factor * spec.BlastResistance,
        };
        // Give the new parts the game's existing contact response, even on a
        // simplified aircraft. Landing gear retains its own suspension and tyre logic.
        if (core.impactDamage != null)
            part.impactDamage = new ImpactDamage { threshold = core.impactDamage.threshold, multiplier = core.impactDamage.multiplier };
    }

    private static void ApplyAeroStats(string name, AeroPart part)
    {
        switch (name)
        {
            case "BS_KR37_Fuselage_Center": part.SetWingArea(3.5f); part.dragArea = 0.55f; break;
            // Losing the nose cone leaves a blunt front, as the FS-20 nose (streamlining 1.3).
            case "BS_KR37_Fuselage_Radome": part.SetWingArea(0.4f); part.dragArea = 0.08f; part.streamlining = 1.3f; break;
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
        // These AeroParts use the game's default airfoil. It peaks at 18 degrees and reverses
        // lift by 36. Leave room for approach AoA on the flaps and for combined pitch + roll
        // on the tailplanes. The center section moves the unchanged tails farther from the CG.
        surf.pitchRange = 0f;
        surf.rollRange = 0f;
        surf.yawRange = 0f;
        surf.brakeRange = 0f;
        surf.flap = false;
        surf.servoSpeed = 140f;
        switch (name)
        {
            case "BS_KR37_Canard_L":
            case "BS_KR37_Canard_R": surf.pitchRange = 14f; surf.servoSpeed = 180f; break;
            case "BS_KR37_Tailplane_L": surf.pitchRange = -15f; surf.rollRange = -6f; surf.servoSpeed = 180f; break;
            case "BS_KR37_Tailplane_R": surf.pitchRange = -15f; surf.rollRange = 6f; surf.servoSpeed = 180f; break;
            case "BS_KR37_Flap_L":
            case "BS_KR37_Flap_R": surf.flap = true; surf.pitchRange = 14f; surf.servoSpeed = 32f; break;
            case "BS_KR37_Aileron_L": surf.rollRange = -17f; break;
            case "BS_KR37_Aileron_R": surf.rollRange = 17f; break;
            case "BS_KR37_Rudder_L":
            case "BS_KR37_Rudder_R": surf.yawRange = 18f; break;
        }
    }

    private static void BindSlatsAndFbw(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        ControlsFilter filter = aircraft.GetComponentInChildren<ControlsFilter>(true);
        if (filter != null && filter.flyByWire != null)
        {
            ControlsFilter.FlyByWire fbw = filter.flyByWire;
            fbw.Enabled = true;
            fbw.gLimitPositive = Kr37Domain.AircraftGLimit;
            fbw.cornerSpeed = 135f;
            fbw.maxRollSpeed = 210f;
            fbw.maxRollAngularVel = 5f;
            fbw.rollTightness = 0.9f;
            // Let brief stick reversals pass before building significant persistent roll trim.
            // Retain full trim authority for sustained asymmetric loads.
            fbw.rollTrimRate = 0.03f;
            fbw.maxPitchAngularVel = 1.35f;
            fbw.pFactorFast = 15f;
            fbw.dFactorFast = 1.7f;
            fbw.yawTightness = 1.65f;
            // Start easing a slow pull before the main wings cross peak lift.
            fbw.alphaLimiter = 14f;
            fbw.alphaLimiterStrength = 0.1f;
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
            // InstallModel hides all proxies. Unity can cull an enabled renderer
            // but cannot show a disabled one when the group switches levels.
            if (lodTf.parent != visualRoot) lodTf.SetParent(visualRoot, true);
            lodRen.enabled = true;
            lodRen.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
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

        BindTailWheel("L", leftGear);
        BindTailWheel("R", rightGear);

        void BindTailWheel(string side, LandingGear main)
        {
            AeroPart boom = ResolveNodePart(nodes, "BS_KR37_Boom_" + side, null);
            if (boom == null || main == null ||
                !nodes.TryGetValue("TailGear_" + side, out Transform arm) || arm == null ||
                !nodes.TryGetValue("TailWheel_" + side, out Transform wheel) || wheel == null ||
                !wheel.TryGetComponent(out MeshFilter tyre) || tyre.sharedMesh == null) return;
            arm.SetParent(boom.transform, true);
            wheel.SetParent(arm, true);
            float radius = wheel.TransformVector(Vector3.up * tyre.sharedMesh.bounds.extents.y).magnitude;
            arm.gameObject.AddComponent<Kr37TailWheel>().Bind(aircraft, boom, main, wheel, radius);
        }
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
        if (part == null) return; // as for a missing node: lg.attachedPart still names a destroyed donor part, so skip the leg
        lg.attachedPart = part;

        lg.transform.SetParent(mount, false);
        lg.transform.localPosition = Vector3.zero;
        lg.transform.localScale = Vector3.one;
        lg.transform.rotation = root.rotation;
        strut.SetParent(mount, true);
        foreach (Renderer r in lg.GetComponentsInChildren<Renderer>(true))
            if (r != null && r.transform.IsChildOf(lg.transform)) r.enabled = false;
        foreach (Collider old in lg.GetComponentsInChildren<Collider>(true))
            if (old != null) old.enabled = false;

        // The game slides the unsprung pivot along the strut and steers it, so it has to sit on the axle (bogie centre).
        Vector3 axle = Vector3.zero;
        for (int i = 0; i < wheels.Count; i++) axle += wheels[i].position;
        axle /= wheels.Count;
        Transform pivot = new GameObject(unsprungKey + "_Axle").transform;
        pivot.SetParent(mount, false);
        pivot.position = axle;
        unsprung.SetParent(pivot, true);
        // The piston follows the suspension stroke, independently of the walking beam's pitch.
        if (!isNose && nodes.TryGetValue(strutKey + "_Lower", out Transform piston) && piston != null)
            piston.SetParent(pivot, true);
        // Only a broken leg uses a solid collider. Keep it on the detached axle so a donor
        // collider cannot be re-enabled on the fuselage when the game drops a wheel.
        pivot.gameObject.layer = lg.gearCollider != null ? lg.gearCollider.gameObject.layer : mount.gameObject.layer;
        BoxCollider debris = pivot.gameObject.AddComponent<BoxCollider>();
        debris.enabled = false;
        float diameter = 2f * spec.WheelRadius / Kr37Domain.AirframeScale;
        float spacing = Vector3.Distance(wheels[0].position, wheels[wheels.Count - 1].position) / Kr37Domain.AirframeScale;
        debris.size = new Vector3(isNose ? 0.60f : 0.28f, diameter, diameter + spacing);
        lg.gearCollider = debris;
        lg.unsprung = pivot.gameObject;
        lg.axle = pivot;
        lg.strutRotationTransform = pivot;
        lg.strutRotation = 0f;
        lg.wheels = wheels.ToArray();
        lg.joints = Array.Empty<LandingGear.IKJoint>();
        lg.steering = isNose;
        lg.steeringSpeed = isNose ? 78f : 0f;
        lg.steeringLock = 0f;
        lg.braked = !isNose;
        // Both mains share one AeroPart, and the game assigns this area rather than adding to it.
        lg.extendedDrag = lg.attachedPart.dragArea + (isNose ? 0.06f : 0.18f);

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

        Transform body = mount.parent;
        Transform hinge = mount;
        if (spec.FoldDegrees < 0f)
        {
            // LandingGear tests local Euler X > 10 at touchdown. A forward fold of even -0.1°
            // reads as 359.9°. Reverse the hinge axis, keeping the wheel and cast frames forward.
            Transform basis = new GameObject(mountKey + "_Basis").transform;
            basis.SetParent(body, false);
            basis.SetPositionAndRotation(mount.position, root.rotation * Quaternion.Euler(0f, 180f, 0f));
            hinge = new GameObject(mountKey + "_Hinge").transform;
            hinge.SetParent(basis, false);
            mount.SetParent(hinge, true);
        }
        lg.gearHinge = hinge;
        lg.foldDegrees = Mathf.Abs(spec.FoldDegrees);
        // Whichever leg latches first ends the cycle for all three.
        lg.foldSpeed = lg.foldDegrees / 2.4f;
        lg.hingeFoldMotion = hinge.parent.InverseTransformVector(root.TransformVector(new Vector3(0f, spec.FoldLift, spec.FoldShift)));
        var moving = new List<GearPart>(2);
        // The main bogie counter-rotates against the fold so it stows level instead of standing its wheels on end.
        if (!isNose) moving.Add(new GearPart { transform = unsprung, foldAngles = new Vector3(-spec.FoldDegrees, 0f, 0f) });
        Transform brace = nodes.TryGetValue(braceKey, out Transform b) ? b : null;
        Transform aim = null;
        if (brace != null && brace.TryGetComponent(out MeshFilter braceMesh) && braceMesh.sharedMesh != null)
        {
            // The drag brace keeps its fuselage pivot and swings after the leg instead of folding out through the skin.
            Vector3 legEnd = brace.TransformPoint(2f * braceMesh.sharedMesh.bounds.center);
            aim = new GameObject(braceKey + "_Aim").transform;
            aim.SetParent(body, false);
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
        mount.gameObject.AddComponent<Kr37GearLeg>().Bind(lg, art.ToArray(), isNose ? null : unsprung, aim);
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

    // Install a stock game component on the inactive prefab. Copy only its serialized
    // settings and rebind references below, without copying a donor hierarchy or
    // requiring the player to choose a particular preset.
    private static T EnsureEquipment<T>(Aircraft aircraft, Encyclopedia encyclopedia) where T : Component
    {
        T existing = aircraft.GetComponentInChildren<T>(true);
        if (existing != null) return existing;
        T template = null;
        foreach (AircraftDefinition def in encyclopedia.aircraft)
        {
            if (def == null || def.unitPrefab == null || def == Definition ||
                (def.jsonKey != null && def.jsonKey.StartsWith("BS_", StringComparison.Ordinal))) continue;
            template = def.unitPrefab.GetComponentInChildren<T>(true);
            if (template != null) break;
        }
        if (template == null && typeof(T) == typeof(RadarJammer) && encyclopedia.weaponMounts != null)
        {
            foreach (WeaponMount mount in encyclopedia.weaponMounts)
            {
                if (mount == null || mount.prefab == null) continue;
                template = mount.prefab.GetComponentInChildren<T>(true);
                if (template != null) break;
            }
        }
        if (template == null)
        {
            Debug.LogWarning("[KR37] No stock template available for " + typeof(T).Name);
            return null;
        }
        var host = new GameObject("KR37_" + typeof(T).Name);
        host.transform.SetParent(aircraft.transform, false);
        T fitted = host.AddComponent<T>();
        JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(template), fitted);
        return fitted;
    }

    private static void RefitSensorsAndLights(Aircraft aircraft, Dictionary<string, Transform> nodes, Encyclopedia encyclopedia)
    {
        AeroPart rootPart = aircraft.GetComponent<AeroPart>();
        AeroPart cockpitPart = ResolveNodePart(nodes, "BS_KR37_Fuselage_Cockpit", rootPart);
        AeroPart radomePart = ResolveNodePart(nodes, "BS_KR37_Fuselage_Radome", rootPart);
        AeroPart boomRPart = ResolveNodePart(nodes, "BS_KR37_Boom_R", rootPart);

        Radar radar = EnsureEquipment<Radar>(aircraft, encyclopedia);
        EnsureEquipment<RadarJammer>(aircraft, encyclopedia);
        EnsureEquipment<FlareEjector>(aircraft, encyclopedia);
        foreach (TargetDetector detector in aircraft.GetComponentsInChildren<TargetDetector>(true))
        {
            if (detector == null) continue;
            bool isRadar = detector is Radar;
            detector.SetAttachedUnit(aircraft);
            detector.part = isRadar ? radomePart : cockpitPart;
            detector.scanner = nodes.TryGetValue(isRadar ? "Scanner" : "FrontCam", out Transform mount) && mount != null
                ? mount : detector.part.transform;
            detector.rotators = Array.Empty<TargetDetector.Rotator>();
        }
        if (radar != null) aircraft.radar = radar;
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

        Kr37Lights.Refit(aircraft, nodes);

        // Keep the controllers on the aircraft. Only the two visual attachment
        // points belong to the independently detachable booms.
        AeroPart boomLPart = ResolveNodePart(nodes, "BS_KR37_Boom_L", rootPart);
        Transform flareL = nodes.TryGetValue("FlareEjector_L", out Transform fl) && fl != null ? fl : boomLPart.transform;
        Transform flareR = nodes.TryGetValue("FlareEjector_R", out Transform fr) && fr != null ? fr : boomRPart.transform;
        foreach (Countermeasure cm in aircraft.GetComponentsInChildren<Countermeasure>(true))
        {
            if (cm == null) continue;
            cm.aircraft = aircraft;
            if (!(cm is FlareEjector flare)) continue;
            flare.ejectionPoints = new[]
            {
                new FlareEjector.EjectionPoint { part = boomLPart, transform = flareL },
                new FlareEjector.EjectionPoint { part = boomRPart, transform = flareR },
            };
            flare.flareDoors = Array.Empty<FlareEjector.FlareDoor>();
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
    [SerializeField] private Transform bogie;
    [SerializeField] private Transform brace;
    private float bogiePitch;
    private bool hidden;

    internal void Bind(LandingGear leg, Renderer[] renderers, Transform walkingBeam, Transform dragBrace)
    {
        gear = leg;
        art = renderers;
        bogie = walkingBeam;
        brace = dragBrace;
    }

    private void OnEnable()
    {
        if (gear != null) gear.onGearBreak += OnBreak;
    }

    private void OnDisable()
    {
        if (gear != null) gear.onGearBreak -= OnBreak;
    }

    private void OnBreak(LandingGear broken)
    {
        if (brace != null) brace.SetParent(broken.gearHinge, true);
        SetHidden(false);
        enabled = false;
    }

    private void FixedUpdate()
    {
        if (gear == null || !gear.enabled || !gear.steering) return;
        // Native groundSpeed is stale after liftoff. Centre the fork when the tyre unloads so
        // rudder commands in flight cannot steer it into the doors or pre-steer a landing.
        gear.steeringLock = gear.compressionDistance > 0f && gear.foldAmount <= 0f
            ? Kr37Domain.NoseSteerLockDeg(gear.groundSpeed, Kr37Domain.NoseSteerMaxDeg)
            : 0f;
    }

    private void LateUpdate()
    {
        if (gear == null) return;
        // The native suspension has a single contact at the beam centre. Pitch the tandem
        // wheels to the same contact plane. Native movingParts takes over during retraction.
        if (bogie != null && gear.foldAmount <= 0f)
        {
            float pitch = 0f;
            if (gear.compressionDistance > 0f)
            {
                Vector3 normal = transform.InverseTransformDirection(gear.hit.normal);
                pitch = Mathf.Clamp(Mathf.Atan2(normal.z, normal.y) * Mathf.Rad2Deg, -16f, 16f);
            }
            bogiePitch = Mathf.MoveTowards(bogiePitch, pitch, 100f * Time.deltaTime);
            bogie.localRotation = Quaternion.Euler(bogiePitch, 0f, 0f);
        }
        else bogiePitch = 0f;
        SetHidden(gear.foldAmount >= 0.98f);
    }

    private void SetHidden(bool stowed)
    {
        if (stowed == hidden) return;
        hidden = stowed;
        for (int i = 0; i < art.Length; i++)
            if (art[i] != null) art[i].enabled = !stowed;
    }
}

// A free-rolling tail guard follows its main leg. It must never enter LandingGear's shared
// latch, steering or weight-on-wheels logic, even if a boom separates during a landing.
[DefaultExecutionOrder(-50)]
internal sealed class Kr37TailWheel : MonoBehaviour
{
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private AeroPart boom;
    [SerializeField] private LandingGear main;
    [SerializeField] private Transform wheel;
    [SerializeField] private float radiusM;
    [SerializeField] private Vector3 restHub;
    [SerializeField] private Quaternion restArm;
    [SerializeField] private Quaternion restWheel;
    [SerializeField] private Vector3 spinAxis;
    [SerializeField] private Renderer[] art;
    private float compressionM, normalLoadN, fold, strokeAngle, spin, spinRate;
    private bool hidden;

    internal void Bind(Aircraft owner, AeroPart tail, LandingGear primary, Transform tyre, float radius)
    {
        aircraft = owner;
        boom = tail;
        main = primary;
        wheel = tyre;
        radiusM = radius;
        restHub = tail.transform.InverseTransformPoint(tyre.position);
        restArm = transform.localRotation;
        restWheel = tyre.localRotation;
        spinAxis = transform.InverseTransformDirection(tail.transform.right);
        art = GetComponentsInChildren<MeshRenderer>(true);
    }

    private float FoldAmount() => main != null ? Mathf.Clamp01(main.foldAmount) : aircraft.gearDeployed ? 0f : 1f;

    private void FixedUpdate()
    {
        compressionM = normalLoadN = strokeAngle = 0f;
        if (aircraft == null || boom == null || boom.IsDetached() || aircraft.rb == null || radiusM <= 0f) return;
        spinRate = Mathf.MoveTowards(spinRate, 0f, 24f * Time.fixedDeltaTime);
        if (FoldAmount() > 0.001f) return;
        UpdateContact();
        // Several physics steps can run between rendered frames. Keep the hub on the
        // runway in the same step that produced the suspension reaction.
        transform.localRotation = Quaternion.AngleAxis(strokeAngle, Vector3.right) * restArm;
    }

    private void UpdateContact()
    {
        // Sweep to the unloaded hub, independent of last frame's arm angle. Only runway/deck
        // surfaces can support the tail. The full stroke remains available on the first hit.
        Vector3 hub = boom.transform.TransformPoint(restHub);
        const float reach = Kr37Domain.TailWheelTravelM + 0.12f;
        int mask = PhysicsLayers.StaticsMask.value | PhysicsLayers.ShipsMask.value | PhysicsLayers.DefaultMask.value;
        if (!Physics.SphereCast(hub + Vector3.up * reach, radiusM, Vector3.down, out RaycastHit hit,
                reach, mask, QueryTriggerInteraction.Ignore) || hit.normal.y < 0.55f) return;
        Rigidbody deck = hit.rigidbody;
        if (deck != null && (deck == aircraft.rb || deck == boom.rb ||
            (deck.TryGetComponent(out UnitPart part) && part.parentUnit == aircraft))) return;
        compressionM = Mathf.Clamp((reach - hit.distance) * hit.normal.y, 0f, Kr37Domain.TailWheelTravelM);
        if (compressionM <= 0f) return;

        Vector3 arm = hub - transform.position;
        Vector3 axis = boom.transform.right;
        strokeAngle = Kr37Domain.TailArmAngleDeg(Vector3.Dot(arm, hit.normal),
            Vector3.Dot(Vector3.Cross(axis, arm), hit.normal), compressionM);
        Vector3 velocity = aircraft.rb.GetPointVelocity(hit.point);
        if (deck != null)
        {
            velocity -= deck.GetPointVelocity(hit.point);
            if (hit.collider.TryGetComponent(out AnimatedPhysicsSurface surface)) velocity -= surface.GetVelocity();
        }
        Vector3 rolling = Vector3.Cross(axis, hit.normal).normalized;
        float speed = Vector3.Dot(velocity, rolling);
        spinRate = speed / radiusM;
        if (!aircraft.LocalSim || aircraft.rb.isKinematic) return;

        // Apply the reaction at the tread to the assembled aircraft, avoiding a shock through
        // the light boom joint. The roller has only a small rolling resistance and no brake.
        normalLoadN = Kr37Domain.TailWheelLoadN(compressionM, -Vector3.Dot(velocity, hit.normal));
        Vector3 force = normalLoadN * (hit.normal - rolling * (0.008f * Mathf.Clamp(speed, -1f, 1f)));
        aircraft.rb.AddForceAtPosition(force, hit.point);
        if (deck != null && !deck.isKinematic && GameAccess.IsServer()) deck.AddForceAtPosition(-force, hit.point);
    }

    private void LateUpdate()
    {
        if (aircraft == null || boom == null || boom.IsDetached() || wheel == null) return;
        fold = FoldAmount();
        bool stowed = fold >= 0.995f;
        if (hidden != stowed)
        {
            hidden = stowed;
            foreach (Renderer renderer in art)
                if (renderer != null) renderer.enabled = !hidden;
        }
        float angle = fold > 0f ? -Kr37Domain.TailWheelFoldDeg * fold : strokeAngle;
        transform.localRotation = Quaternion.AngleAxis(angle, Vector3.right) * restArm;
        spin = Mathf.Repeat(spin + spinRate * Mathf.Rad2Deg * Time.deltaTime, 360f);
        wheel.localRotation = Quaternion.AngleAxis(spin, spinAxis) * restWheel;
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
    internal static void Include(Hangar hangar)
    {
        AircraftDefinition aircraft = Kr37Template.Definition;
        AircraftDefinition[] available = hangar != null ? hangar.availableAircraft : null;
        if (aircraft == null || available == null) return;

        bool allowed = MissionProfile.AllowsModule(Kr37Template.Subsystem) &&
                       Array.Exists(available, d => d != null && Kr37Domain.IsHangarHostKey(d.jsonKey));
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
            hq.restrictedAircraft.Contains(aircraft.jsonKey) || hq.restrictedAircraft.Contains(Kr37Domain.IfritKey)) return;
        if (Encyclopedia.Lookup.TryGetValue(Kr37Domain.IfritKey, out UnitDefinition ifrit) && hq.GetUnitSupply(ifrit) > 0)
            hq.ModifyUnitSupply(aircraft, hq.GetUnitSupply(ifrit));
    }
}
