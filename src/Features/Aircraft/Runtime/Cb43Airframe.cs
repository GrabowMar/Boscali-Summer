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

internal static class Cb43Template
{
    internal const string Key = Cb43Domain.JsonKey;
    internal const string DonorKey = Cb43Domain.DonorKey;
    internal const string Subsystem = Cb43Domain.Subsystem;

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
        encyclopedia.weaponMounts.RemoveAll(Cb43Weapons.IsSpecialMount);
    }

    internal static void Register(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null || !MissionProfile.AllowsModule(Subsystem)) return;
        if (!Cb43Visuals.HasBundlePrefab) return;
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

        Cb43Weapons.RegisterSpecialMounts(encyclopedia);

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

        Debug.Log("[CB43] Registered " + Definition.unitName + " (" + Key + ") from donor " + DonorKey + ".");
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
        Cb43Weapons.Reset(catalogue);
        if (prefabHolder != null)
        {
            Object.Destroy(prefabHolder);
            prefabHolder = null;
        }
        catalogue = null;
        Cb43Visuals.Release();
    }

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
            prefabHolder = new GameObject("Cb43PrefabHolder");
            prefabHolder.SetActive(false);
            Object.DontDestroyOnLoad(prefabHolder);
        }

        GameObject prefab = Object.Instantiate(donor.unitPrefab, prefabHolder.transform, false);
        prefab.name = Key;
        NetworkIdentity identity = prefab.GetComponent<NetworkIdentity>();
        if (identity != null) identity.PrefabHash = Cb43Domain.PrefabHash;

        AircraftDefinition def = Object.Instantiate(donor);
        def.name = Key;
        def.jsonKey = Key;
        def.WorkshopTag = Key;
        def.unitName = Cb43Domain.UnitName;
        def.code = Cb43Domain.Code;
        def.bogeyName = "Heavy Strategic Swing-Wing Bomber";
        def.description =
            "Heavy variable-sweep Manta-BWB strategic standoff bomber with four adaptive-cycle afterburning turbofans, " +
            "three tandem roller-floor internal bays, and convertible Bay 3 SW-02 Skywell aerial tanker or contested-airspace cargo ramp.";
        def.radarSize = Cb43Domain.RadarSize;
        def.value = Cb43Domain.ValueCredits;
        def.armorTier = Cb43Domain.ArmorTier;
        def.spawnOffset = new Vector3(0f, Cb43Domain.SpawnOffsetY, 0f);
        def.length = Cb43Domain.LengthM;
        def.width = Cb43Domain.SpanUnsweptM;
        def.height = Cb43Domain.HeightM;
        def.unitPrefab = prefab;

        if (def.aircraftInfo != null)
        {
            def.aircraftInfo.emptyWeight = Cb43Domain.EmptyMassKg;
            def.aircraftInfo.maxWeight = Cb43Domain.MtowKg;
            def.aircraftInfo.maxSpeed = Cb43Domain.MaxSpeedKmh;
            def.aircraftInfo.stallSpeed = Cb43Domain.StallSpeedKmh;
            def.aircraftInfo.maneuverability = Cb43Domain.Maneuverability;
        }

        AircraftParameters parameters = Object.Instantiate(donor.aircraftParameters);
        parameters.name = Key + "_Parameters";
        parameters.aircraftName = Cb43Domain.UnitName;
        parameters.aircraftGLimit = Cb43Domain.AircraftGLimit;
        parameters.DefaultFuelLevel = 1f;
        parameters.maxSpeed = Cb43Domain.MaxSpeedMs;
        parameters.takeoffSpeed = Cb43Domain.TakeoffSpeedMs;
        parameters.takeoffDistance = 1010f;
        parameters.verticalLanding = false;
        parameters.approachSpeed = Cb43Domain.ApproachSpeedMs;
        parameters.landingSpeed = Cb43Domain.LandingSpeedMs;
        parameters.shortLandingSpeed = Cb43Domain.LandingSpeedMs;
        parameters.groundTurningRadius = 24f;
        parameters.airfoils = donor.aircraftParameters != null ? donor.aircraftParameters.airfoils : null;
        ConfigureLiveries(parameters, donor.aircraftParameters);
        def.aircraftParameters = parameters;

        Aircraft aircraft = prefab.GetComponent<Aircraft>();
        ((Unit)aircraft).definition = def;
        Definition = def;

        Dictionary<string, Transform> nodes = Cb43Visuals.InstallModel(aircraft);
        Dictionary<string, AeroPart> parts = RefitAirframe(aircraft, nodes);
        Cb43Visuals.RefitMaterials(aircraft, nodes);
        RefitPropulsion(aircraft, parts, nodes);
        RefitSwingWings(aircraft, parts, nodes);
        RefitGear(aircraft, parts, nodes);
        RefitSensorsAndLights(aircraft, parts, nodes, encyclopedia);
        Cb43Weapons.Refit(encyclopedia, aircraft, parameters, nodes, prefabHolder.transform);
        prefab.AddComponent<Cb43Systems>().Bind(aircraft, nodes);
        Cb43Cockpit.Refit(aircraft, parameters, nodes);
        AirframeEffects.ShowDonorParticles(aircraft);
        AeroPart rootPart = aircraft.GetComponent<AeroPart>();
        if (rootPart != null)
            AirframeEffects.RehomeVapour(aircraft, "vaporCone", rootPart.name, new Vector3(0.5f, 0.60f, 0.50f));
        AirframeEffects.RehomeVapour(aircraft, "wingtipvortex_L", "Wing_L", new Vector3(0.02f, 0.50f, 0.10f));
        AirframeEffects.RehomeVapour(aircraft, "wingtipvortex_R", "Wing_R", new Vector3(0.98f, 0.50f, 0.10f));
        AirframeEffects.RehomeVapour(aircraft, "wingVapor_L", "WingGlove_L", new Vector3(0.50f, 1.00f, 0.50f));
        AirframeEffects.RehomeVapour(aircraft, "wingVapor_R", "WingGlove_R", new Vector3(0.50f, 1.00f, 0.50f));
        AirframeHitboxes.Wire(aircraft);

        Cb43CollisionFilter collisionFilter = prefab.AddComponent<Cb43CollisionFilter>();
        collisionFilter.Configure(aircraft);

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
            new AircraftParameters.Livery { name = "BDF Tactical Slate", faction = bdf, assetReference = baseRef },
            new AircraftParameters.Livery { name = "PALA Obsidian RAM", faction = pala, assetReference = baseRef },
            new AircraftParameters.Livery { name = "PALA Desert Ochre", faction = pala, assetReference = baseRef },
            new AircraftParameters.Livery { name = "Columbia Maritime", faction = bdf, assetReference = baseRef },
            new AircraftParameters.Livery { name = "Halyard Prototype", faction = null, assetReference = baseRef },
        };
    }

    private static Dictionary<string, AeroPart> RefitAirframe(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        var donorParts = new List<AeroPart>(aircraft.GetComponentsInChildren<AeroPart>(true));
        AeroPart rootAero = aircraft.GetComponent<AeroPart>();
        if (rootAero == null && donorParts.Count > 0) rootAero = donorParts[0];
        if (rootAero == null) throw new InvalidOperationException("CB-43 donor FastBomber1 has no AeroPart.");

        PreserveSubsystemsOnRoot(aircraft, rootAero.transform);

        FuelTank templateTank = aircraft.GetComponentInChildren<FuelTank>(true);
        ControlSurface templateSurface = aircraft.GetComponentInChildren<ControlSurface>(true);
        AudioClip breakClip = null;
        GameObject[] fragMed = Array.Empty<GameObject>();
        GameObject[] fragSmall = Array.Empty<GameObject>();
        AudioClip canopyHit = null;
        for (int i = 0; i < donorParts.Count; i++)
        {
            AeroPart donor = donorParts[i];
            if (donor == null) continue;
            if (donor.name.IndexOf("cockpit", StringComparison.OrdinalIgnoreCase) >= 0) canopyHit = donor.hitSound;
            if (breakClip == null && donor.Joints != null)
            {
                for (int j = 0; j < donor.Joints.Length; j++)
                    if (donor.Joints[j].breakSound != null) { breakClip = donor.Joints[j].breakSound; break; }
            }
            if (donor.disintegrationEffects != null && donor.disintegrationEffects.Length > 0)
            {
                if (donor.name.IndexOf("engine", StringComparison.OrdinalIgnoreCase) >= 0) fragMed = donor.disintegrationEffects;
                else if (fragSmall.Length == 0) fragSmall = donor.disintegrationEffects;
            }
        }

        var partByName = new Dictionary<string, AeroPart>(Cb43Domain.ExteriorParts.Length, StringComparer.Ordinal);
        partByName[Cb43Domain.ExteriorParts[0].Name] = rootAero;
        rootAero.name = Cb43Domain.ExteriorParts[0].Name;
        rootAero.parentUnit = aircraft;
        rootAero.Joints = Array.Empty<PartJoint>();

        for (int i = 1; i < Cb43Domain.ExteriorParts.Length; i++)
        {
            Cb43Domain.PartSpec spec = Cb43Domain.ExteriorParts[i];
            var go = new GameObject(spec.Name) { layer = rootAero.gameObject.layer };
            go.transform.SetParent(rootAero.transform, false);
            AeroPart part = go.AddComponent<AeroPart>();
            part.parentUnit = aircraft;
            part.hitSound = spec.Name == "Fuselage_Fwd" && canopyHit != null ? canopyHit : rootAero.hitSound;
            part.disintegrationEffects = spec.Name.StartsWith("Nacelle_", StringComparison.Ordinal) ? fragMed
                : IsControlSurface(spec.Name) ? Array.Empty<GameObject>()
                : fragSmall;
            part.disintegrateObjects = Array.Empty<GameObject>();
            partByName[spec.Name] = part;
        }

        for (int i = 0; i < Cb43Domain.ExteriorParts.Length; i++)
        {
            Cb43Domain.PartSpec spec = Cb43Domain.ExteriorParts[i];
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
            part.criticalPart = part == rootAero || spec.Name == "Fuselage_Fwd";
            part.mass = spec.MassKg;
            part.baseMass = spec.MassKg;
            part.centerOfLift = Vector3.zero;
            part.airflowChanneling = 0f;
            part.structuralThreshold = part == rootAero ? 0f : spec.Critical ? 12f : IsControlSurface(spec.Name) ? 28f : 18f;
            part.integrityThreshold = -50f;
            part.collisionExtents = Vector3.one * 0.45f;

            ApplyAeroStats(spec.Name, part);
            ApplyDurability(spec, part, rootAero);

            Quaternion aeroFrame = ComputeAeroFrame(spec.Name, aircraft.transform);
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
                    hinge.transform.SetPositionAndRotation(vis.position, aeroFrame);
                    vis.SetParent(hinge.transform, true);
                    if (spec.Name == "Spoiler_L" || spec.Name == "Spoiler_R") hinge.AddComponent<Cb43SpoilerUpOnly>();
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

            if (part == rootAero || spec.Name == "Wing_L" || spec.Name == "Wing_R")
            {
                // Swing wings use HingeJoints created dynamically by SwingWingController via AeroPart.SetHingeJoint.
                part.Joints = Array.Empty<PartJoint>();
            }
            else
            {
                AeroPart parentPart = partByName[spec.ParentName];
                var anchorGo = new GameObject(spec.Name + "_JointAnchor");
                anchorGo.transform.SetParent(part.transform, false);
                anchorGo.transform.SetPositionAndRotation(part.transform.position, aircraft.transform.rotation);
                float breakForce = spec.Critical ? 12000000f : 5000000f;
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
                    },
                };
            }
        }

        ParentHelperNodes(partByName, nodes);
        for (int i = 0; i < Cb43Domain.ExteriorParts.Length; i++)
        {
            Cb43Domain.PartSpec spec = Cb43Domain.ExteriorParts[i];
            if (!string.IsNullOrEmpty(spec.ParentName))
                Cb43Fracture.Bind(nodes, spec.Name, partByName[spec.Name], partByName[spec.ParentName], breakClip);
        }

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

        InstallFuelTanks(partByName, templateTank, aircraft);
        BindSlatsAndFbw(aircraft, nodes);
        return partByName;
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
        Keep<Turbofan>();
        Keep<JetNozzle>();
        Keep<SwingWingController>();
        Keep<LandingGear>();
        Keep<TargetDetector>();
        Keep<TargetCam>();
        Keep<LaserDesignator>();
        Keep<RadarLocator>();
        Keep<NavLights>();
        Keep<Countermeasure>();
    }

    private static void ParentHelperNodes(Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        void Move(string nodeName, string partName)
        {
            if (nodes.TryGetValue(nodeName, out Transform t) && t != null &&
                parts.TryGetValue(partName, out AeroPart p) && p != null)
                t.SetParent(p.transform, true);
        }

        Move("WingPivot_L", "WingGlove_L");
        Move("WingPivot_R", "WingGlove_R");
        Move("Hardpoint_Bay1", "Fuselage_Mid");
        Move("Hardpoint_Bay2", "Fuselage_Mid");
        Move("Hardpoint_Bay3", "Fuselage_Mid");
        Move("Hardpoint_Bay3_Skywell", "Fuselage_Mid");
        Move("Hardpoint_Bay12_Combined", "Fuselage_Mid");
        Move("SkywellRamp_Hinge", "Fuselage_Mid");
        Move("Exhaust_1", "Nacelle_L");
        Move("Exhaust_2", "Nacelle_L");
        Move("Exhaust_3", "Nacelle_R");
        Move("Exhaust_4", "Nacelle_R");
        Move("VFin_Root_L", "Fuselage_Aft");
        Move("VFin_Root_R", "Fuselage_Aft");
        Move("CamPoint", "Fuselage_Fwd");
        Move("CopilotCamPoint", "Fuselage_Fwd");
        Move("Scanner", "Fuselage_Fwd");
        Move("EOTS_Sensor", "Fuselage_Fwd");
        Move("Cockpit_Ext", "Fuselage_Fwd");
        Move("HUD_Mount", "Fuselage_Fwd");
        Move("PilotSeat_1", "Fuselage_Fwd");
        Move("PilotSeat_2", "Fuselage_Fwd");
        Move("PilotSeat_3", "Fuselage_Fwd");
        Move("PilotSeat_4", "Fuselage_Fwd");
        Move("Stick_L", "Fuselage_Fwd");
        Move("Stick_R", "Fuselage_Fwd");
        Move("Throttle_Quad", "Fuselage_Fwd");
        Move("MFD_1", "Fuselage_Fwd");
        Move("MFD_2", "Fuselage_Fwd");
        Move("MFD_3", "Fuselage_Fwd");
        Move("MFD_4", "Fuselage_Fwd");
        Move("LG_Front_Mount", "Fuselage_Fwd");
        Move("LG_Main_Mount_L", "Fuselage_Mid");
        Move("LG_Main_Mount_R", "Fuselage_Mid");
    }

    private static void RefitPropulsion(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        Turbofan[] fans = aircraft.GetComponentsInChildren<Turbofan>(true);
        if (fans == null || fans.Length == 0) return;

        // Sort donor engines port-to-starboard (engine1..engine4 -> Exhaust_1..4).
        Array.Sort(fans, (a, b) => string.CompareOrdinal(a != null ? a.name : "", b != null ? b.name : ""));
        var exhaustAnchors = new List<Transform>(fans.Length);
        var boundEngines = new List<Turbofan>(fans.Length);
        var boundNozzles = new List<JetNozzle>(fans.Length);

        for (int i = 0; i < fans.Length; i++)
        {
            Turbofan fan = fans[i];
            if (fan == null) continue;
            bool isPort = i < 2;
            AeroPart hostPart = parts.TryGetValue(isPort ? "Nacelle_L" : "Nacelle_R", out AeroPart nac) ? nac : parts["Fuselage_Mid"];

            fan.staticThrust = Cb43Domain.EngineDryThrustN;
            GameRefs.AircraftRefs.TurbofanPart?.SetValue(fan, hostPart);
            GameRefs.AircraftRefs.TurbofanFuelMin?.SetValue(fan, 0.35f);
            GameRefs.AircraftRefs.TurbofanFuelMax?.SetValue(fan, 2.85f);

            // Rebind Turbofan.criticalParts onto the engine's owning dorsal nacelle AeroPart.
            if (GameRefs.AircraftRefs.TurbofanCriticalPartType != null && GameRefs.AircraftRefs.TurbofanCriticalParts != null)
            {
                object crit = Activator.CreateInstance(GameRefs.AircraftRefs.TurbofanCriticalPartType, true);
                GameRefs.AircraftRefs.TurbofanCritPart?.SetValue(crit, hostPart);
                GameRefs.AircraftRefs.TurbofanCritThreshold?.SetValue(crit, 0.25f);
                GameRefs.AircraftRefs.TurbofanCritWeight?.SetValue(crit, 1f);
                Array arr = Array.CreateInstance(GameRefs.AircraftRefs.TurbofanCriticalPartType, 1);
                arr.SetValue(crit, 0);
                GameRefs.AircraftRefs.TurbofanCriticalParts.SetValue(fan, arr);
            }

            string exhaustKey = "Exhaust_" + (i + 1);
            Transform exhaustTf = nodes.TryGetValue(exhaustKey, out Transform ex) && ex != null ? ex : hostPart.transform;
            if (exhaustTf != hostPart.transform)
                exhaustTf.rotation = aircraft.transform.rotation;
            exhaustAnchors.Add(exhaustTf);
            boundEngines.Add(fan);
            JetNozzle primaryNozzle = null;
            fan.transform.SetParent(hostPart.transform, false);
            fan.transform.SetPositionAndRotation(exhaustTf.position, aircraft.transform.rotation);

            if (GameRefs.AircraftRefs.TurbofanNozzles?.GetValue(fan) is JetNozzle[] nozzles)
            {
                for (int n = 0; n < nozzles.Length; n++)
                {
                    JetNozzle jn = nozzles[n];
                    if (jn == null) continue;
                    if (primaryNozzle == null) primaryNozzle = jn;
                    jn.transform.SetParent(hostPart.transform, false);
                    jn.transform.SetPositionAndRotation(exhaustTf.position, aircraft.transform.rotation);
                    GameRefs.AircraftRefs.JetNozzlePart?.SetValue(jn, hostPart);
                    GameRefs.AircraftRefs.JetNozzleThrustTransform?.SetValue(jn, exhaustTf);

                    if (GameRefs.AircraftRefs.JetNozzleAfterburners?.GetValue(jn) is Array abs)
                    {
                        for (int a = 0; a < abs.Length; a++)
                        {
                            object ab = abs.GetValue(a);
                            if (ab == null) continue;
                            GameRefs.AircraftRefs.JetAfterburnerThrust?.SetValue(ab, Cb43Domain.EngineAfterburnerExtraThrustN);
                            GameRefs.AircraftRefs.JetAfterburnerFuel?.SetValue(ab, 3.60f);
                            GameRefs.AircraftRefs.JetAfterburnerDirection?.SetValue(ab, exhaustTf);
                            if (GameRefs.AircraftRefs.JetAfterburnerFlame?.GetValue(ab) is Renderer flame && flame != null)
                            {
                                flame.transform.SetParent(exhaustTf, false);
                                flame.transform.localPosition = Vector3.zero;
                                flame.transform.localRotation = Quaternion.identity;
                                // Standardized AircraftThrustFx renders the 4x serrated-nozzle Mach-diamond plumes; hide donor cone.
                                flame.gameObject.SetActive(false);
                            }
                        }
                    }
                }
            }
            boundNozzles.Add(primaryNozzle);
        }

        if (exhaustAnchors.Count > 0)
            aircraft.gameObject.AddComponent<Cb43ThrustFxDriver>().Bind(
                exhaustAnchors.ToArray(),
                boundEngines.ToArray(),
                boundNozzles.ToArray());
    }

    private static void RefitSwingWings(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        // FastBomber1 carries two SwingWingControllers: primary wing sweep on root and secondary folding rudders on fuselage_R.
        // Keep ONLY the primary wing SwingWingController; destroy the secondary folding-rudder controller.
        SwingWingController[] controllers = aircraft.GetComponentsInChildren<SwingWingController>(true);
        SwingWingController primary = null;
        for (int i = 0; i < controllers.Length; i++)
        {
            SwingWingController sw = controllers[i];
            if (sw == null) continue;
            if (sw.gameObject == aircraft.gameObject && primary == null) primary = sw;
            else Object.DestroyImmediate(sw);
        }
        if (primary == null) primary = aircraft.gameObject.AddComponent<SwingWingController>();

        if (!parts.TryGetValue("Wing_L", out AeroPart wingL) || !parts.TryGetValue("Wing_R", out AeroPart wingR) ||
            !parts.TryGetValue("WingGlove_L", out AeroPart gloveL) || !parts.TryGetValue("WingGlove_R", out AeroPart gloveR))
            return;

        Transform pivotL = BuildSwingHingeAnchor(nodes, "WingPivot_L", gloveL.transform, aircraft.transform, +90f);
        Transform pivotR = BuildSwingHingeAnchor(nodes, "WingPivot_R", gloveR.transform, aircraft.transform, -90f);

        GameRefs.AircraftRefs.SwingAircraft?.SetValue(primary, aircraft);
        GameRefs.AircraftRefs.SwingForwardMach?.SetValue(primary, Cb43Domain.WingSweepForwardMach);
        GameRefs.AircraftRefs.SwingSweptMach?.SetValue(primary, Cb43Domain.WingSweepSweptMach);
        GameRefs.AircraftRefs.SwingDisplayAngleMin?.SetValue(primary, Cb43Domain.WingSweepMinDeg);
        GameRefs.AircraftRefs.SwingDisplayAngleMax?.SetValue(primary, Cb43Domain.WingSweepMaxDeg);

        if (GameRefs.AircraftRefs.SwingRotatorType != null && GameRefs.AircraftRefs.SwingRotators != null)
        {
            Array rotators = Array.CreateInstance(GameRefs.AircraftRefs.SwingRotatorType, 2);
            rotators.SetValue(BuildRotator(wingL, gloveL, pivotL), 0);
            rotators.SetValue(BuildRotator(wingR, gloveR, pivotR), 1);
            GameRefs.AircraftRefs.SwingRotators.SetValue(primary, rotators);
        }

        // Lock outboard Fowler flaps when wings sweep aft past 15 deg.
        var locking = new List<ControlSurface>(2);
        if (parts.TryGetValue("Flap_L", out AeroPart fl) && fl != null && fl.TryGetComponent(out ControlSurface csL)) locking.Add(csL);
        if (parts.TryGetValue("Flap_R", out AeroPart fr) && fr != null && fr.TryGetComponent(out ControlSurface csR)) locking.Add(csR);
        GameRefs.AircraftRefs.SwingLockingSurfaces?.SetValue(primary, locking.ToArray());
    }

    private static Transform BuildSwingHingeAnchor(
        Dictionary<string, Transform> nodes, string pivotKey, Transform gloveParent, Transform root, float localEulerX)
    {
        Vector3 worldPos = nodes != null && nodes.TryGetValue(pivotKey, out Transform pivotNode) && pivotNode != null
            ? pivotNode.position : gloveParent.position;

        // AeroPart.SetHingeJoint rotates anchorTransform about local +Z; orienting parent basis +/-90 deg around X maps
        // local +Z to -Y (port) and +Y (starboard) so positive 0..+52.5 deg sweeps both wings smoothly aft.
        Transform basis = new GameObject(pivotKey + "_Basis").transform;
        basis.SetParent(gloveParent, false);
        basis.SetPositionAndRotation(worldPos, root.rotation * Quaternion.Euler(localEulerX, 0f, 0f));

        Transform anchor = new GameObject(pivotKey + "_Anchor").transform;
        anchor.SetParent(basis, false);
        anchor.localPosition = Vector3.zero;
        anchor.localRotation = Quaternion.identity;
        return anchor;
    }

    private static object BuildRotator(AeroPart wing, AeroPart glove, Transform anchor)
    {
        object rot = Activator.CreateInstance(GameRefs.AircraftRefs.SwingRotatorType, true);
        GameRefs.AircraftRefs.SwingRotPart?.SetValue(rot, wing);
        GameRefs.AircraftRefs.SwingRotCriticalParts?.SetValue(rot, new[] { wing, glove });
        GameRefs.AircraftRefs.SwingRotAnchor?.SetValue(rot, anchor);
        GameRefs.AircraftRefs.SwingRotCounterRotators?.SetValue(rot, Array.Empty<Transform>());
        GameRefs.AircraftRefs.SwingRotConnectedParts?.SetValue(rot, new[] { glove });
        GameRefs.AircraftRefs.SwingRotMinAngle?.SetValue(rot, 0f);
        GameRefs.AircraftRefs.SwingRotMaxAngle?.SetValue(rot, Cb43Domain.WingSweepDeltaDeg);
        GameRefs.AircraftRefs.SwingRotSpeed?.SetValue(rot, Cb43Domain.WingSweepRateDegPerSec);
        GameRefs.AircraftRefs.SwingRotSpring?.SetValue(rot, 25000000f);
        GameRefs.AircraftRefs.SwingRotDamp?.SetValue(rot, 950000f);
        GameRefs.AircraftRefs.SwingRotBreakStrength?.SetValue(rot, 12000000f);

        if (GameRefs.AircraftRefs.SwingAeroPropType != null && GameRefs.AircraftRefs.SwingRotSweepAero != null)
        {
            object aero = Activator.CreateInstance(GameRefs.AircraftRefs.SwingAeroPropType, true);
            GameRefs.AircraftRefs.SwingAeroPart?.SetValue(aero, wing);
            GameRefs.AircraftRefs.SwingAeroAreaChange?.SetValue(aero, -16.0f);
            GameRefs.AircraftRefs.SwingAeroDragChange?.SetValue(aero, -0.58f);
            Array arr = Array.CreateInstance(GameRefs.AircraftRefs.SwingAeroPropType, 1);
            arr.SetValue(aero, 0);
            GameRefs.AircraftRefs.SwingRotSweepAero.SetValue(rot, arr);
        }
        return rot;
    }

    private static void RefitGear(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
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

        RebindGear(
            aircraft, noseGear, parts["Fuselage_Fwd"], nodes,
            "LG_Front_Mount", "LG_Nose_Strut", "LG_Nose_Lower",
            new[] { "Wheel_Nose" },
            new[] { ("GearDoor_Nose_L", -92f), ("GearDoor_Nose_R", +92f) },
            Cb43Domain.NoseGear, isNose: true);
        RebindGear(
            aircraft, leftGear, parts["Fuselage_Mid"], nodes,
            "LG_Main_Mount_L", "LG_Main_Strut_L", "LG_Main_Bogie_L",
            new[] { "Wheel_Main_Fwd_L", "Wheel_Main_Aft_L" },
            new[] { ("GearDoor_Main_L", -92f) },
            Cb43Domain.MainGear, isNose: false);
        RebindGear(
            aircraft, rightGear, parts["Fuselage_Mid"], nodes,
            "LG_Main_Mount_R", "LG_Main_Strut_R", "LG_Main_Bogie_R",
            new[] { "Wheel_Main_Fwd_R", "Wheel_Main_Aft_R" },
            new[] { ("GearDoor_Main_R", +92f) },
            Cb43Domain.MainGear, isNose: false);
    }

    private static void RebindGear(
        Aircraft aircraft,
        LandingGear lg,
        AeroPart ownerPart,
        Dictionary<string, Transform> nodes,
        string mountKey,
        string strutKey,
        string unsprungKey,
        string[] wheelKeys,
        (string doorKey, float openZDeg)[] doorSpecs,
        Cb43Domain.GearSpec spec,
        bool isNose)
    {
        if (lg == null || ownerPart == null) return;
        Transform mount = nodes.TryGetValue(mountKey, out Transform m) && m != null ? m : null;
        Transform strut = nodes.TryGetValue(strutKey, out Transform s) && s != null ? s : null;
        Transform unsprung = nodes.TryGetValue(unsprungKey, out Transform u) && u != null ? u : null;
        var wheels = new List<Transform>(wheelKeys.Length);
        for (int i = 0; i < wheelKeys.Length; i++)
            if (nodes.TryGetValue(wheelKeys[i], out Transform wt) && wt != null) wheels.Add(wt);
        if (mount == null || strut == null || unsprung == null || wheels.Count == 0) return;

        Transform root = aircraft.transform;
        lg.attachedPart = ownerPart;
        lg.transform.SetParent(mount, false);
        lg.transform.localPosition = Vector3.zero;
        lg.transform.localScale = Vector3.one;
        lg.transform.rotation = root.rotation;
        strut.SetParent(mount, true);

        foreach (Renderer r in lg.GetComponentsInChildren<Renderer>(true))
            if (r != null && r.transform.IsChildOf(lg.transform)) r.enabled = false;
        foreach (Collider old in lg.GetComponentsInChildren<Collider>(true))
            if (old != null) old.enabled = false;

        Vector3 axle = Vector3.zero;
        for (int i = 0; i < wheels.Count; i++) axle += wheels[i].position;
        axle /= wheels.Count;

        Transform pivot = new GameObject(unsprungKey + "_Axle").transform;
        pivot.SetParent(mount, false);
        pivot.SetPositionAndRotation(axle, root.rotation);
        unsprung.SetParent(pivot, true);

        pivot.gameObject.layer = lg.gearCollider != null ? lg.gearCollider.gameObject.layer : mount.gameObject.layer;
        BoxCollider debris = pivot.gameObject.AddComponent<BoxCollider>();
        debris.enabled = false;
        float diameter = 2f * spec.WheelRadius;
        float spacing = wheels.Count > 1 ? Vector3.Distance(wheels[0].position, wheels[wheels.Count - 1].position) : 0f;
        debris.size = new Vector3(isNose ? 1.10f : 1.25f, diameter, diameter + spacing);
        lg.gearCollider = debris;
        lg.unsprung = pivot.gameObject;
        lg.axle = pivot;
        lg.strutRotationTransform = pivot;
        lg.strutRotation = 0f;
        lg.wheels = wheels.ToArray();
        lg.joints = Array.Empty<LandingGear.IKJoint>();

        lg.steering = isNose;
        lg.steeringSpeed = isNose ? 60f : 0f;
        lg.steeringLock = 0f;
        lg.braked = !isNose;
        lg.wheelRadius = spec.WheelRadius;
        lg.suspensionTravel = spec.Travel;
        lg.maxCompression = spec.MaxCompression;
        lg.springRate = spec.SpringRate;
        lg.dampingRate = spec.DampingRate;
        lg.contactArea = spec.ContactArea;
        lg.extendedDrag = ownerPart.dragArea + (isNose ? 0.14f : 0.36f);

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

        // Pure-forward fold (FoldDegrees < 0): invert hinge basis by 180 deg Y so LandingGear drives positive X
        // angles from 0 (extended) to +|FoldDegrees| (stowed forward) without tripping Euler X > 10 touchdown guard.
        Transform body = mount.parent;
        Transform hinge = mount;
        if (spec.FoldDegrees < 0f)
        {
            Transform basis = new GameObject(mountKey + "_Basis").transform;
            basis.SetParent(body, false);
            basis.SetPositionAndRotation(mount.position, root.rotation * Quaternion.Euler(0f, 180f, 0f));
            hinge = new GameObject(mountKey + "_Hinge").transform;
            hinge.SetParent(basis, false);
            mount.SetParent(hinge, true);
        }
        lg.gearHinge = hinge;
        lg.foldDegrees = Mathf.Abs(spec.FoldDegrees);
        lg.foldSpeed = lg.foldDegrees / 3.5f;
        lg.hingeFoldMotion = !isNose
            ? hinge.parent.InverseTransformVector(root.TransformVector(new Vector3(0f, 0.25f, -0.35f)))
            : Vector3.zero;

        var moving = new List<GearPart>(1);
        if (!isNose)
            moving.Add(new GearPart { transform = unsprung, foldAngles = new Vector3(-spec.FoldDegrees, 0f, 0f) });
        lg.movingParts = moving.ToArray();

        // Gear doors are authored flush-closed at localRotation = identity; swing downward around local +Z.
        lg.gearDoors = new List<LandingGear.GearDoor>(doorSpecs.Length);
        for (int i = 0; i < doorSpecs.Length; i++)
        {
            if (!nodes.TryGetValue(doorSpecs[i].doorKey, out Transform door) || door == null) continue;
            door.SetParent(ownerPart.transform, true);
            lg.gearDoors.Add(new LandingGear.GearDoor
            {
                transform = door,
                closedAngle = Vector3.zero,
                openAngle = new Vector3(0f, 0f, doorSpecs[i].openZDeg),
            });
        }

        if (isNose)
            mount.gameObject.AddComponent<Cb43NoseSteerLimiter>().Bind(lg);
    }

    private static T EnsureEquipment<T>(Aircraft aircraft, Encyclopedia encyclopedia) where T : Component
    {
        T existing = aircraft.GetComponentInChildren<T>(true);
        if (existing != null) return existing;
        T template = null;
        if (encyclopedia != null && encyclopedia.aircraft != null)
        {
            foreach (AircraftDefinition def in encyclopedia.aircraft)
            {
                if (def == null || def.unitPrefab == null || def == Definition ||
                    (def.jsonKey != null && def.jsonKey.StartsWith("BS_", StringComparison.Ordinal))) continue;
                template = def.unitPrefab.GetComponentInChildren<T>(true);
                if (template != null) break;
            }
        }
        if (template == null && typeof(T) == typeof(RadarJammer) && encyclopedia != null && encyclopedia.weaponMounts != null)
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
            Debug.LogWarning("[CB43] No stock template available for " + typeof(T).Name);
            return null;
        }
        var host = new GameObject("CB43_" + typeof(T).Name);
        host.transform.SetParent(aircraft.transform, false);
        T fitted = host.AddComponent<T>();
        JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(template), fitted);
        return fitted;
    }

    private static void RefitSensorsAndLights(
        Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes, Encyclopedia encyclopedia)
    {
        AeroPart rootPart = parts["Fuselage_Mid"];
        AeroPart fwdPart = parts["Fuselage_Fwd"];
        AeroPart aftPart = parts.TryGetValue("Fuselage_Aft", out AeroPart aft) ? aft : rootPart;

        Transform scannerTf = nodes.TryGetValue("Scanner", out Transform sc) && sc != null ? sc : fwdPart.transform;
        Transform eotsTf = nodes.TryGetValue("EOTS_Sensor", out Transform eo) && eo != null ? eo : fwdPart.transform;

        Radar radar = EnsureEquipment<Radar>(aircraft, encyclopedia);
        EnsureEquipment<RadarJammer>(aircraft, encyclopedia);
        EnsureEquipment<FlareEjector>(aircraft, encyclopedia);

        foreach (TargetDetector detector in aircraft.GetComponentsInChildren<TargetDetector>(true))
        {
            if (detector == null) continue;
            bool isRadar = detector is Radar;
            detector.SetAttachedUnit(aircraft);
            detector.part = fwdPart;
            detector.scanner = isRadar ? scannerTf : eotsTf;
            detector.rotators = Array.Empty<TargetDetector.Rotator>();
        }
        if (radar != null) aircraft.radar = radar;

        TargetCam cam = aircraft.GetComponentInChildren<TargetCam>(true);
        if (cam != null)
        {
            cam.attachedPart = fwdPart;
            cam.transform.SetParent(eotsTf, false);
            cam.transform.localPosition = Vector3.zero;
            cam.transform.rotation = aircraft.transform.rotation;
            cam.camMountForward = eotsTf;
        }
        LaserDesignator ld = aircraft.GetComponentInChildren<LaserDesignator>(true);
        if (ld != null)
        {
            ld.unitPart = fwdPart;
            ld.transform.SetParent(eotsTf, false);
            ld.transform.localPosition = Vector3.zero;
        }
        RadarLocator rl = aircraft.GetComponentInChildren<RadarLocator>(true);
        if (rl != null)
            rl.essentialParts = new UnitPart[] { rootPart, fwdPart, aftPart };

        foreach (Countermeasure cm in aircraft.GetComponentsInChildren<Countermeasure>(true))
        {
            if (cm == null) continue;
            cm.aircraft = aircraft;
            if (cm is FlareEjector flare)
            {
                // Strategic standoff bomber dual-fin countermeasure magazines (120 flare cartridges).
                flare.ammo = 120;
                Transform lRoot = nodes.TryGetValue("VFin_Root_L", out Transform vl) && vl != null ? vl : aftPart.transform;
                Transform rRoot = nodes.TryGetValue("VFin_Root_R", out Transform vr) && vr != null ? vr : aftPart.transform;
                flare.ejectionPoints = new[]
                {
                    new FlareEjector.EjectionPoint { part = aftPart, transform = lRoot },
                    new FlareEjector.EjectionPoint { part = aftPart, transform = rRoot },
                };
                flare.flareDoors = Array.Empty<FlareEjector.FlareDoor>();
            }
        }
    }

    private static void InstallFuelTanks(Dictionary<string, AeroPart> parts, FuelTank donorTank, Aircraft aircraft)
    {
        if (donorTank == null) return;
        aircraft.GetFuelTanks()?.Clear();

        var created = new List<FuelTank>(Cb43Domain.FuelTanks.Length);
        for (int i = 0; i < Cb43Domain.FuelTanks.Length; i++)
        {
            Cb43Domain.TankSpec spec = Cb43Domain.FuelTanks[i];
            if (!parts.TryGetValue(spec.HostPartName, out AeroPart host) || host == null) continue;
            FuelTank ft = host.gameObject.AddComponent<FuelTank>();
            CopyFuelTankSettings(donorTank, ft);
            ft.aircraft = aircraft;
            ft.part = host;
            ft.fuelCapacity = spec.CapacityKg;
            ft.fuelMass = spec.CapacityKg;
            created.Add(ft);
        }

        foreach (FuelTank ft in aircraft.GetComponentsInChildren<FuelTank>(true))
            if (ft != null && !created.Contains(ft)) Object.DestroyImmediate(ft);
        aircraft.RecalcFuelCapacity();
    }

    private static void CopyFuelTankSettings(FuelTank src, FuelTank dst)
    {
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

    private static void ApplyDurability(Cb43Domain.PartSpec spec, AeroPart part, AeroPart core)
    {
        part.hitPoints = 100f;
        if (part == core) return;
        ArmorProperties baseline = core.armorProperties ?? new ArmorProperties();
        float factor = IsControlSurface(spec.Name) ? 0.65f : spec.Critical ? 1.15f : 0.88f;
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
        if (core.impactDamage != null)
            part.impactDamage = new ImpactDamage { threshold = core.impactDamage.threshold, multiplier = core.impactDamage.multiplier };
    }

    private static void ApplyAeroStats(string name, AeroPart part)
    {
        // Only true aerodynamic lifting/drag surfaces contribute wingArea & dragArea; flush doors, internal bays,
        // stowed landing gear, cockpit tub, glass, nozzles, and closed slats zero out phantom drag (matches SV-78).
        // Calibrated for M 1.40 AB dash at FL200 (67.5 deg swept) & ~122 kt unswept approach (15 deg).
        switch (name)
        {
            case "Fuselage_Mid": part.SetWingArea(68.0f); part.dragArea = 1.15f; part.streamlining = 1.25f; break;
            case "Fuselage_Fwd": part.SetWingArea(18.0f); part.dragArea = 0.38f; part.streamlining = 1.55f; break;
            case "Fuselage_Aft": part.SetWingArea(14.0f); part.dragArea = 0.30f; part.streamlining = 1.20f; break;
            case "WingGlove_L":
            case "WingGlove_R": part.SetWingArea(26.0f); part.dragArea = 0.34f; break;
            case "Wing_L":
            case "Wing_R": part.SetWingArea(44.0f); part.dragArea = 0.68f; break;
            case "Flap_L":
            case "Flap_R": part.SetWingArea(10.0f); part.dragArea = 0.08f; break;
            case "Spoiler_L":
            case "Spoiler_R": part.SetWingArea(4.0f); part.dragArea = 0.05f; break;
            case "VFin_L":
            case "VFin_R": part.SetWingArea(18.0f); part.dragArea = 0.24f; break;
            case "Ruddervator_L":
            case "Ruddervator_R": part.SetWingArea(7.0f); part.dragArea = 0.09f; break;
            case "Beaver_Elevon": part.SetWingArea(18.0f); part.dragArea = 0.16f; break;
            case "SMCS_Canard_L":
            case "SMCS_Canard_R": part.SetWingArea(1.6f); part.dragArea = 0.025f; break;
            case "Nacelle_L":
            case "Nacelle_R": part.SetWingArea(4.0f); part.dragArea = 0.36f; break;
            default: part.SetWingArea(0f); part.dragArea = 0f; break;
        }
    }

    private static bool IsControlSurface(string name) =>
        name == "SMCS_Canard_L" || name == "SMCS_Canard_R" ||
        name == "Flap_L" || name == "Flap_R" ||
        name == "Spoiler_L" || name == "Spoiler_R" ||
        name == "Ruddervator_L" || name == "Ruddervator_R" ||
        name == "Beaver_Elevon";

    private static Quaternion ComputeAeroFrame(string name, Transform root)
    {
        switch (name)
        {
            case "Flap_R":
                return FrameFromHinge(root, new Vector3(+0.9922f, -0.0173f, -0.1237f), Vector3.up);
            case "Flap_L":
                return FrameFromHinge(root, new Vector3(+0.9922f, +0.0173f, +0.1237f), Vector3.up);
            case "Spoiler_R":
                return FrameFromHinge(root, new Vector3(+0.9872f, -0.0264f, -0.1575f), Vector3.up);
            case "Spoiler_L":
                return FrameFromHinge(root, new Vector3(+0.9872f, +0.0264f, +0.1575f), Vector3.up);
            case "VFin_R":
            case "Ruddervator_R":
                return FrameFromHinge(root, new Vector3(+0.6683f, +0.6920f, -0.2729f), new Vector3(-0.7193f, +0.6947f, 0f));
            case "VFin_L":
            case "Ruddervator_L":
                return FrameFromHinge(root, new Vector3(+0.6683f, -0.6920f, +0.2729f), new Vector3(+0.7193f, +0.6947f, 0f));
            default:
                return root.rotation;
        }
    }

    private static Quaternion FrameFromHinge(Transform root, Vector3 localRight, Vector3 localUpHint)
    {
        Vector3 r = localRight.normalized;
        Vector3 f = Vector3.Cross(r, localUpHint).normalized;
        Vector3 u = Vector3.Cross(f, r).normalized;
        return root.rotation * Quaternion.LookRotation(f, u);
    }

    private static void ConfigureControlSurface(string name, ControlSurface surf)
    {
        surf.pitchRange = 0f;
        surf.rollRange = 0f;
        surf.yawRange = 0f;
        surf.brakeRange = 0f;
        surf.flap = false;
        surf.servoSpeed = 95f;

        switch (name)
        {
            case "Beaver_Elevon":
                surf.pitchRange = -15f;
                surf.servoSpeed = 120f;
                break;
            case "Ruddervator_L":
                surf.pitchRange = -18f;
                surf.yawRange = 22f;
                surf.servoSpeed = 120f;
                break;
            case "Ruddervator_R":
                surf.pitchRange = -18f;
                surf.yawRange = -22f;
                surf.servoSpeed = 120f;
                break;
            case "Flap_L":
            case "Flap_R":
                surf.flap = true;
                surf.pitchRange = 16f;
                surf.servoSpeed = 24f;
                break;
            case "Spoiler_L":
                surf.rollRange = -22f;
                surf.brakeRange = 45f;
                surf.servoSpeed = 110f;
                break;
            case "Spoiler_R":
                surf.rollRange = 22f;
                surf.brakeRange = 45f;
                surf.servoSpeed = 110f;
                break;
            case "SMCS_Canard_L":
            case "SMCS_Canard_R":
                surf.pitchRange = 10f;
                surf.servoSpeed = 180f;
                break;
        }
    }

    private static void BindSlatsAndFbw(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        ControlsFilter filter = aircraft.GetComponentInChildren<ControlsFilter>(true);
        if (filter != null && filter.flyByWire != null)
        {
            ControlsFilter.FlyByWire fbw = filter.flyByWire;
            fbw.Enabled = true;
            fbw.gLimitPositive = Cb43Domain.AircraftGLimit;
            fbw.cornerSpeed = 190f;
            fbw.maxRollSpeed = 240f;
            fbw.maxRollAngularVel = 1.6f;
            fbw.rollTightness = 0.75f;
            fbw.rollTrimRate = 0.04f;
            fbw.maxPitchAngularVel = 0.85f;
            fbw.pFactorFast = 11f;
            fbw.dFactorFast = 2.0f;
            fbw.yawTightness = 1.4f;
            fbw.alphaLimiter = 14f;
            fbw.alphaLimiterStrength = 0.14f;
        }

        var slats = new List<Transform>(2);
        if (nodes.TryGetValue("Slat_L", out Transform sl) && sl != null) slats.Add(sl);
        if (nodes.TryGetValue("Slat_R", out Transform sr) && sr != null) slats.Add(sr);
        if (slats.Count > 0)
            aircraft.gameObject.AddComponent<Cb43SlatsAnimator>().Bind(aircraft, slats.ToArray());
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

        Transform lodTf = nodes.TryGetValue(visualRoot.name + "_LOD", out Transform l0) && l0 != null ? l0
            : nodes.TryGetValue(visualRoot.name + "_LOD1", out Transform l1) ? l1 : null;
        if (lodTf != null && lodTf.TryGetComponent(out Renderer lodRen) && lodRen != null &&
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
                new LOD(0.002f, new[] { lodRen }),
            });
            group.RecalculateBounds();
        }
    }
}

internal sealed class Cb43SlatsAnimator : MonoBehaviour
{
    private static readonly Vector3 SlatAxisLeft = new Vector3(+0.9715f, +0.0170f, +0.2363f).normalized;
    private static readonly Vector3 SlatAxisRight = new Vector3(+0.9715f, -0.0170f, -0.2363f).normalized;

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Transform[] slats;
    [SerializeField] private Vector3[] parentAxes;
    private Quaternion[] rest;
    private float angle;

    internal void Bind(Aircraft ac, Transform[] nodes)
    {
        aircraft = ac;
        slats = nodes;
        parentAxes = new Vector3[nodes != null ? nodes.Length : 0];
        if (ac == null || nodes == null) return;
        for (int i = 0; i < nodes.Length; i++)
        {
            Transform s = nodes[i];
            if (s == null) continue;
            Vector3 unityAxis = string.Equals(s.name, "Slat_L", StringComparison.Ordinal) ? SlatAxisLeft : SlatAxisRight;
            Vector3 worldAxis = ac.transform.TransformDirection(unityAxis);
            parentAxes[i] = s.parent != null ? s.parent.InverseTransformDirection(worldAxis).normalized : unityAxis;
        }
    }

    private void Awake()
    {
        if (slats == null) return;
        rest = new Quaternion[slats.Length];
        for (int i = 0; i < slats.Length; i++)
            if (slats[i] != null) rest[i] = slats[i].localRotation;
    }

    private void Update()
    {
        if (aircraft == null || rest == null) return;
        ControlInputs inputs = aircraft.GetInputs();
        float sweepFrac = inputs != null ? inputs.customAxis1 : 0f;
        bool wantDeploy = !Cb43Domain.AreHighLiftSurfacesLocked(sweepFrac) && (aircraft.speed < 140f || aircraft.gearDeployed);
        float target = wantDeploy ? 22f : 0f;
        if (!Mathf.Approximately(angle, target))
        {
            angle = Mathf.MoveTowards(angle, target, 36f * Time.deltaTime);
            for (int i = 0; i < slats.Length; i++)
            {
                if (slats[i] == null) continue;
                Vector3 axis = parentAxes != null && i < parentAxes.Length && parentAxes[i].sqrMagnitude > 0.001f
                    ? parentAxes[i]
                    : (string.Equals(slats[i].name, "Slat_L", StringComparison.Ordinal) ? SlatAxisLeft : SlatAxisRight);
                slats[i].localRotation = Quaternion.AngleAxis(angle, axis) * rest[i];
            }
        }
    }
}

/// <summary>Spoilers only open upward. When roll input turns a spoiler's hinge trailing edge down, its mesh stays flush
/// with the wing; the hinge, and the lift it carries, still deflect.</summary>
internal sealed class Cb43SpoilerUpOnly : MonoBehaviour
{
    private Quaternion rest;
    private Transform[] kids;
    private Vector3[] kidPos;
    private Quaternion[] kidRot;
    private bool held;

    private void Awake()
    {
        rest = transform.localRotation;
        kids = new Transform[transform.childCount];
        kidPos = new Vector3[kids.Length];
        kidRot = new Quaternion[kids.Length];
        for (int i = 0; i < kids.Length; i++)
        {
            kids[i] = transform.GetChild(i);
            kidPos[i] = kids[i].localPosition;
            kidRot[i] = kids[i].localRotation;
        }
    }

    private void LateUpdate()
    {
        // ControlSurface sets localRotation = rest * AngleAxis(deg, right); positive deg lifts the trailing edge.
        Quaternion q = Quaternion.Inverse(rest) * transform.localRotation;
        float deg = 2f * Mathf.Atan2(q.x, q.w) * Mathf.Rad2Deg;
        if (deg >= 0f && !held) return;
        Quaternion undo = deg < 0f ? Quaternion.AngleAxis(-deg, Vector3.right) : Quaternion.identity;
        for (int i = 0; i < kids.Length; i++)
        {
            if (kids[i] == null) continue;
            kids[i].localPosition = undo * kidPos[i];
            kids[i].localRotation = undo * kidRot[i];
        }
        held = deg < 0f;
    }
}

internal sealed class Cb43NoseSteerLimiter : MonoBehaviour
{
    [SerializeField] private LandingGear gear;

    internal void Bind(LandingGear leg) => gear = leg;

    private void FixedUpdate()
    {
        if (gear == null || !gear.enabled || !gear.steering) return;
        gear.steeringLock = gear.compressionDistance > 0f && gear.foldAmount <= 0f
            ? Cb43Domain.NoseSteerLockDeg(gear.groundSpeed)
            : 0f;
    }
}

internal sealed class Cb43CollisionFilter : MonoBehaviour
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
        var all = new HashSet<Collider>(colliders ?? Array.Empty<Collider>());
        if (aircraft != null && aircraft.partLookup != null)
            for (int p = 0; p < aircraft.partLookup.Count; p++)
            {
                UnitPart part = aircraft.partLookup[p];
                if (part != null) all.UnionWith(part.GetComponentsInChildren<Collider>(true));
            }
        all.Remove(null);
        if (all.Count < 2) return;
        var list = new List<Collider>(all);
        for (int i = 0; i < list.Count; i++)
            for (int j = i + 1; j < list.Count; j++)
                Physics.IgnoreCollision(list[i], list[j], true);
    }
}

internal static class Cb43Hangars
{
    internal static void Include(Hangar hangar)
    {
        AircraftDefinition aircraft = Cb43Template.Definition;
        AircraftDefinition[] available = hangar != null ? hangar.availableAircraft : null;
        if (aircraft == null || available == null) return;

        // Register exclusively inside hangar_large1 (where C-75 Mercator / CargoJet1 spawns; 80x20 m door).
        bool allowed = MissionProfile.AllowsModule(Cb43Template.Subsystem) &&
                       Array.Exists(available, d => d != null && Cb43Domain.IsLargeHangarHostKey(d.jsonKey));
        hangar.availableAircraft = AirframeAvailability.SetListed(available, aircraft, allowed);
    }

    internal static void MatchSupply(FactionHQ hq)
    {
        if (!MissionProfile.AllowsModule(Cb43Template.Subsystem)) return;
        AirframeSupply.Match(hq, Cb43Template.Definition, Cb43Domain.DonorKey);
    }
}
