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

internal static class Hx42AirframeMath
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

internal static class Hx42Template
{
    internal const string Key = Hx42Domain.JsonKey;
    internal const string DonorKey = Hx42Domain.DonorKey;
    internal const string Subsystem = Hx42Domain.Subsystem;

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
        Hx42GunStore.Unlist(encyclopedia);
    }

    internal static void Register(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null || !MissionProfile.AllowsModule(Subsystem)) return;
        if (!Hx42Visuals.HasBundlePrefab) return;
        if (!Encyclopedia.Lookup.TryGetValue(DonorKey, out UnitDefinition donorDef) ||
            !(donorDef is AircraftDefinition donor) ||
            donor.unitPrefab == null)
            return;

        if (!registered || Definition == null || Definition.unitPrefab == null)
        {
            Build(encyclopedia, donor);
            registered = Definition != null;
        }
        if (Definition == null) return;
        catalogue = encyclopedia;

        Hx42GunStore.RegisterInEncyclopedia(encyclopedia);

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

        Debug.Log("[HX42] Registered " + Definition.unitName + " (" + Key + ") from donor " + DonorKey + ".");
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
        if (prefabHolder != null)
        {
            Object.Destroy(prefabHolder);
            prefabHolder = null;
        }
        Hx42GunStore.Reset(catalogue);
        Hx42CoilgunGuidance.Reset();
        catalogue = null;
        Hx42Visuals.Release();
        Hx42StatusDisplay.Release();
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

    private static void Build(Encyclopedia encyclopedia, AircraftDefinition donor)
    {
        if (prefabHolder == null)
        {
            prefabHolder = new GameObject("Hx42PrefabHolder");
            prefabHolder.SetActive(false);
            Object.DontDestroyOnLoad(prefabHolder);
        }

        GameObject prefab = Object.Instantiate(donor.unitPrefab, prefabHolder.transform, false);
        prefab.name = Key;
        NetworkIdentity identity = prefab.GetComponent<NetworkIdentity>();
        if (identity != null) identity.PrefabHash = Hx42Domain.PrefabHash;

        AircraftDefinition def = Object.Instantiate(donor);
        def.name = Key;
        def.jsonKey = Key;
        def.WorkshopTag = Key;
        def.unitName = Hx42Domain.UnitName;
        def.code = Hx42Domain.Code;
        def.bogeyName = "XXII-Century DARPA Stealth Air-Dominance Fighter";
        def.description =
            "XXII-century Block IV split-butterfly full-immersion 360° COFFIN forward-swept stealth air-dominance fighter with twin WS-24C MHD-bypass " +
            "3-stream adaptive turbofans (Mach 2.07 dry supercruise, Mach 2.35 dash), DARPA CRANE-AFC & DBD Plasma flow control (12.5 G / 95° Herbst authority), " +
            "dorsal AFRL SHiELD 150 kW self-defense laser, ±28°/±20° 3D TVC nozzles, twin conformal 35mm EM-42 «Tempest» guided flak coilguns, " +
            "6 internal BVR + 4 lateral IR missiles, and 4 optional external Beast-Mode pylons.";
        def.radarSize = Hx42Domain.RcsClean;
        def.value = Hx42Domain.ValueCredits;
        def.armorTier = Hx42Domain.ArmorTier;
        def.spawnOffset = new Vector3(0f, Hx42Domain.SpawnOffsetY, 0f);
        def.length = Hx42Domain.LengthM;
        def.width = Hx42Domain.SpanM;
        def.height = Hx42Domain.HeightM;
        def.unitPrefab = prefab;

        if (def.aircraftInfo != null)
        {
            def.aircraftInfo.emptyWeight = Hx42Domain.EmptyMassKg;
            def.aircraftInfo.maxWeight = Hx42Domain.MtowKg;
            def.aircraftInfo.maxSpeed = 2500f;
            def.aircraftInfo.stallSpeed = 195f;
            def.aircraftInfo.maneuverability = 10f;
        }

        AircraftParameters parameters = Object.Instantiate(donor.aircraftParameters);
        parameters.name = Key + "_Parameters";
        parameters.aircraftName = Hx42Domain.UnitName;
        parameters.aircraftGLimit = Hx42Domain.AircraftGLimit;
        parameters.DefaultFuelLevel = 1f;
        parameters.maxSpeed = Hx42Domain.MaxAirspeedMps;
        parameters.takeoffSpeed = 72f;
        parameters.takeoffDistance = 380f;
        parameters.verticalLanding = false;
        parameters.airfoils = donor.aircraftParameters != null ? donor.aircraftParameters.airfoils : null;
        ConfigureLiveries(parameters, donor.aircraftParameters);
        def.aircraftParameters = parameters;

        Aircraft aircraft = prefab.GetComponent<Aircraft>();
        ((Unit)aircraft).definition = def;
        Definition = def;

        Hx42GunStore.EnsureBuilt(encyclopedia);

        Dictionary<string, Transform> nodes = Hx42Visuals.InstallModel(aircraft);
        Dictionary<string, AeroPart> parts = RefitAirframe(aircraft, nodes);
        Hx42Materials.Refit(aircraft, nodes);
        RefitGear(aircraft, def, nodes);
        Hx42Propulsion.Refit(aircraft, parameters, nodes);
        RefitSensorsAndLights(aircraft, nodes, parts, encyclopedia);
        Hx42Weapons.Refit(aircraft, parameters, nodes, encyclopedia.weaponMounts ?? new List<WeaponMount>());
        Hx42Cockpit.Refit(aircraft, parameters, nodes);

        Hx42Systems systems = aircraft.gameObject.AddComponent<Hx42Systems>();
        parts.TryGetValue("BS_HX42_Strake_L", out AeroPart strakeL);
        parts.TryGetValue("BS_HX42_Strake_R", out AeroPart strakeR);
        nodes.TryGetValue("BS_HX42_ShieldTurret", out Transform shieldTurret);
        nodes.TryGetValue("SHiELD_LaserAperture", out Transform shieldAperture);
        systems.Bind(aircraft, strakeL, strakeR, shieldTurret, shieldAperture);

        AirframeEffects.ShowDonorParticles(aircraft);
        AeroPart rootPart = aircraft.GetComponent<AeroPart>();
        if (rootPart != null)
            AirframeEffects.RehomeVapour(aircraft, "vaporCone", rootPart.name, new Vector3(0.5f, 0.56f, 0.44f));
        AirframeEffects.RehomeVapour(aircraft, "wingtipvortex_L", "BS_HX42_WingOuter_L_Aero", new Vector3(0f, 0.5f, 1f));
        AirframeEffects.RehomeVapour(aircraft, "wingtipvortex_R", "BS_HX42_WingOuter_R_Aero", new Vector3(1f, 0.5f, 1f));
        AirframeEffects.RehomeVapour(aircraft, "wingVapor_L", "BS_HX42_WingSaddle_L_Aero", new Vector3(0.5f, 1f, 0.5f));
        AirframeEffects.RehomeVapour(aircraft, "wingVapor_R", "BS_HX42_WingSaddle_R_Aero", new Vector3(0.5f, 1f, 0.5f));
        AirframeHitboxes.Wire(aircraft);

        Hx42CollisionFilter collisionFilter = prefab.AddComponent<Hx42CollisionFilter>();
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
            new AircraftParameters.Livery { name = Hx42Materials.LiveryDisplayNames[0], faction = null, assetReference = baseRef },
            new AircraftParameters.Livery { name = Hx42Materials.LiveryDisplayNames[1], faction = pala, assetReference = baseRef },
            new AircraftParameters.Livery { name = Hx42Materials.LiveryDisplayNames[2], faction = bdf, assetReference = baseRef },
            new AircraftParameters.Livery { name = Hx42Materials.LiveryDisplayNames[3], faction = null, assetReference = baseRef },
        };
    }

    private static Dictionary<string, AeroPart> RefitAirframe(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        var donorParts = new List<AeroPart>(aircraft.GetComponentsInChildren<AeroPart>(true));
        AeroPart rootAero = aircraft.GetComponent<AeroPart>();
        if (rootAero == null && donorParts.Count > 0) rootAero = donorParts[0];
        if (rootAero == null)
            throw new InvalidOperationException("HX-42 donor Multirole1 has no AeroPart.");

        PreserveSubsystemsOnRoot(aircraft, rootAero.transform);

        FuelTank templateTank = aircraft.GetComponentInChildren<FuelTank>(true);
        ControlSurface templateSurface = aircraft.GetComponentInChildren<ControlSurface>(true);
        ControlSurface templateSplitSurface = null;
        foreach (ControlSurface cs in aircraft.GetComponentsInChildren<ControlSurface>(true))
        {
            if (cs != null && cs.splitSound != null) { templateSplitSurface = cs; break; }
        }

        AudioClip breakClip = null;
        GameObject[] fragMed = Array.Empty<GameObject>();
        GameObject[] fragSmall = Array.Empty<GameObject>();
        AudioClip canopyHit = null;
        int wingAirfoil = -1;
        int tailAirfoil = -1;
        int finAirfoil = -1;
        foreach (AeroPart donor in donorParts)
        {
            if (donor == null) continue;
            if (wingAirfoil < 0 && donor.airfoil >= 0 && donor.name.IndexOf("wing", StringComparison.OrdinalIgnoreCase) >= 0)
                wingAirfoil = donor.airfoil;
            if (tailAirfoil < 0 && donor.airfoil >= 0 &&
                (donor.name.IndexOf("tail", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 donor.name.IndexOf("elev", StringComparison.OrdinalIgnoreCase) >= 0))
                tailAirfoil = donor.airfoil;
            if (finAirfoil < 0 && donor.airfoil >= 0 &&
                (donor.name.IndexOf("fin", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 donor.name.IndexOf("rudder", StringComparison.OrdinalIgnoreCase) >= 0))
                finAirfoil = donor.airfoil;
            if (breakClip == null && donor.Joints != null)
            {
                for (int j = 0; j < donor.Joints.Length; j++)
                    if (donor.Joints[j].breakSound != null) { breakClip = donor.Joints[j].breakSound; break; }
            }
            if (donor.name.IndexOf("cockpit", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (canopyHit == null) canopyHit = donor.hitSound;
                if (fragSmall.Length == 0 && donor.disintegrationEffects != null && donor.disintegrationEffects.Length > 0)
                    fragSmall = donor.disintegrationEffects;
            }
            if (fragMed.Length == 0 && donor.name.IndexOf("engine", StringComparison.OrdinalIgnoreCase) >= 0 &&
                donor.disintegrationEffects != null && donor.disintegrationEffects.Length > 0)
            {
                fragMed = donor.disintegrationEffects;
            }
        }

        var partByName = new Dictionary<string, AeroPart>(Hx42Domain.ExteriorParts.Length, StringComparer.Ordinal);
        partByName[Hx42Domain.ExteriorParts[0].Name] = rootAero;
        rootAero.parentUnit = aircraft;
        rootAero.Joints = Array.Empty<PartJoint>();

        // Name non-root AeroPart wrappers "<SpecName>_Aero" so lookups by art node name always resolve
        // to the exact visual mesh Transform with its Renderer, bounds, and animated localRotation.
        for (int i = 1; i < Hx42Domain.ExteriorParts.Length; i++)
        {
            var spec = Hx42Domain.ExteriorParts[i];
            var go = new GameObject(spec.Name + "_Aero") { layer = rootAero.gameObject.layer };
            go.transform.SetParent(rootAero.transform, false);
            AeroPart part = go.AddComponent<AeroPart>();
            part.parentUnit = aircraft;
            part.hitSound = spec.Name == "BS_HX42_Fuselage_Cockpit" && canopyHit != null ? canopyHit : rootAero.hitSound;
            part.disintegrationEffects = spec.Name.StartsWith("BS_HX42_Engine_", StringComparison.Ordinal) ? fragMed
                : IsControlSurface(spec.Name) ? Array.Empty<GameObject>()
                : fragSmall;
            part.disintegrateObjects = Array.Empty<GameObject>();
            partByName[spec.Name] = part;
        }

        for (int i = 0; i < Hx42Domain.ExteriorParts.Length; i++)
        {
            var spec = Hx42Domain.ExteriorParts[i];
            AeroPart part = partByName[spec.Name];
            bool isSplitDrag = spec.Name == "BS_HX42_DragRudder_L" || spec.Name == "BS_HX42_DragRudder_R";
            string side = spec.Name.EndsWith("_L", StringComparison.Ordinal) ? "_L" : "_R";

            Transform vis = null;
            Transform splitUp = null;
            Transform splitLo = null;
            if (isSplitDrag)
            {
                nodes.TryGetValue("BS_HX42_DragRudder_Up" + side, out splitUp);
                nodes.TryGetValue("BS_HX42_DragRudder_Lo" + side, out splitLo);
                vis = splitUp != null ? splitUp : splitLo;
            }
            else
            {
                nodes.TryGetValue(spec.Name, out vis);
            }

            if (part != rootAero)
            {
                AeroPart parentPart = !string.IsNullOrEmpty(spec.ParentName) && partByName.TryGetValue(spec.ParentName, out AeroPart pr)
                    ? pr
                    : rootAero;
                part.transform.SetParent(parentPart.transform, false);
                if (vis != null)
                {
                    Vector3 anchorPos = isSplitDrag && splitUp != null && splitLo != null
                        ? 0.5f * (splitUp.position + splitLo.position)
                        : vis.position;
                    part.transform.SetPositionAndRotation(anchorPos, aircraft.transform.rotation);
                }
            }

            part.parentUnit = aircraft;
            part.criticalPart = part == rootAero || spec.Name == "BS_HX42_Fuselage_Cockpit";
            part.mass = spec.MassKg;
            part.baseMass = spec.MassKg;
            part.SetWingArea(spec.WingAreaM2);
            part.dragArea = spec.DragAreaM2;
            if (spec.Name == "BS_HX42_Fuselage_Radome") part.streamlining = 1.35f;
            bool isMainWingOrStrake =
                spec.Name.StartsWith("BS_HX42_WingSaddle_", StringComparison.Ordinal) ||
                spec.Name.StartsWith("BS_HX42_WingOuter_", StringComparison.Ordinal) ||
                spec.Name.StartsWith("BS_HX42_Strake_", StringComparison.Ordinal);
            bool isTaileron = spec.Name.StartsWith("BS_HX42_Taileron_", StringComparison.Ordinal);
            bool isCantedRudder = spec.Name == "BS_HX42_Rudder_L" || spec.Name == "BS_HX42_Rudder_R";
            bool isVentralFin = spec.Name == "BS_HX42_VentralFin";

            if (isMainWingOrStrake && wingAirfoil >= 0) part.airfoil = wingAirfoil;
            else if (isTaileron && tailAirfoil >= 0) part.airfoil = tailAirfoil;
            else if ((isCantedRudder || isVentralFin) && finAirfoil >= 0) part.airfoil = finAirfoil;

            // Forward-swept supercritical root-inward flow + CRANE strake vortex coupling raises effective CL_max cleanly.
            part.wingEffectiveness = isMainWingOrStrake ? 1.28f : (isTaileron ? 1.18f : 1.0f);
            part.centerOfLift = Vector3.zero;
            part.airflowChanneling = 0f;
            part.structuralThreshold = part == rootAero ? 0f : spec.Critical ? 10f : IsControlSurface(spec.Name) ? 28f : 18f;
            part.integrityThreshold = -50f;
            part.collisionExtents = Vector3.one * 0.35f;

            ApplyDurability(spec, part, rootAero);

            Quaternion aeroFrame = (isVentralFin || isCantedRudder)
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

                if (isSplitDrag)
                {
                    var hinge = new GameObject(spec.Name + "_SplitHinge");
                    hinge.transform.SetParent(part.transform, false);
                    hinge.transform.SetPositionAndRotation(part.transform.position, aircraft.transform.rotation);
                    if (splitUp != null) splitUp.SetParent(hinge.transform, true);
                    if (splitLo != null) splitLo.SetParent(hinge.transform, true);
                    existingSurf.visibleMesh = hinge;
                    existingSurf.attachedSurface = part;
                    existingSurf.splitUpper = splitUp;
                    existingSurf.splitLower = splitLo;
                    if (templateSplitSurface != null)
                    {
                        existingSurf.splitSound = templateSplitSurface.splitSound;
                        existingSurf.splitVolumeMultiplier = templateSplitSurface.splitVolumeMultiplier;
                    }
                    part.liftNormal = hinge.transform;
                }
                else if (vis != null)
                {
                    var hinge = new GameObject(spec.Name + "_Hinge");
                    hinge.transform.SetParent(part.transform, false);
                    if (isCantedRudder)
                    {
                        // Align ControlSurface's local X rotation axis along the 42-deg canted twin-fin rudder hinge line
                        // pointing downward on both port & stbd so positive pedal deflects both tails identically.
                        Vector3 hingeAxis;
                        if (Mathf.Abs(Vector3.Dot(vis.right, aircraft.transform.up)) > 0.35f)
                        {
                            hingeAxis = vis.right;
                        }
                        else if (Mathf.Abs(Vector3.Dot(vis.up, aircraft.transform.up)) < 0.99f)
                        {
                            hingeAxis = vis.up;
                        }
                        else
                        {
                            float cantSign = spec.Name == "BS_HX42_Rudder_L" ? 1f : -1f;
                            hingeAxis = aircraft.transform.rotation * (Quaternion.Euler(0f, 0f, cantSign * 42f) * Vector3.down);
                        }
                        if (Vector3.Dot(hingeAxis, -aircraft.transform.up) < 0f) hingeAxis = -hingeAxis;
                        Vector3 fwdProj = Vector3.ProjectOnPlane(aircraft.transform.forward, hingeAxis);
                        if (fwdProj.sqrMagnitude < 1e-4f) fwdProj = aircraft.transform.forward;
                        aeroFrame = Quaternion.LookRotation(fwdProj.normalized, Vector3.Cross(fwdProj.normalized, hingeAxis));
                    }
                    else if (spec.Name.StartsWith("BS_HX42_Flaperon_", StringComparison.Ordinal))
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
                    var fallbackHinge = new GameObject(spec.Name + "_Hinge");
                    fallbackHinge.transform.SetParent(part.transform, false);
                    fallbackHinge.transform.SetPositionAndRotation(part.transform.position, aeroFrame);
                    existingSurf.visibleMesh = fallbackHinge;
                    existingSurf.attachedSurface = part;
                    part.liftNormal = fallbackHinge.transform;
                }
                ConfigureControlSurface(spec.Name, existingSurf);
            }
            else
            {
                if (existingSurf != null) Object.DestroyImmediate(existingSurf);
                if (vis != null && part != rootAero) vis.SetParent(part.transform, true);
                part.liftNormal = CreateAlignedLiftNormal(part, aeroFrame);
            }

            if (isSplitDrag)
            {
                if (splitUp != null) AttachCollidersAndLods(part, splitUp, nodes);
                if (splitLo != null) AttachCollidersAndLods(part, splitLo, nodes);
            }
            else if (vis != null)
            {
                AttachCollidersAndLods(part, vis, nodes);
            }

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
                float breakForce = spec.Critical ? 980000f : 620000f;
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
                // Bind paired 3D structural fracture faces (HX42Breaks.fbx) + guaranteed tear audio on separation.
                Hx42Fracture.Bind(nodes, spec.Name, part, parentPart, breakClip);
            }
        }

        ParentHelperNodes(partByName, nodes);
        SanitizeHelperCollidersAndLods(nodes);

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
        ConfigureFbw(aircraft);

        foreach (AeroPart p in partByName.Values)
        {
            if (p == rootAero) continue;
            p.centerOfMass = null;
            // Relaxed-static-stability aerodynamic center tuning for razor-instant 6th/7th-gen pitch onset with deadbeat cruise damping.
            if (p.name == "BS_HX42_WingSaddle_L_Aero" || p.name == "BS_HX42_WingSaddle_R_Aero")
                p.centerOfLift = new Vector3(0f, 0f, -0.10f);
            else if (p.name == "BS_HX42_WingOuter_L_Aero" || p.name == "BS_HX42_WingOuter_R_Aero")
                p.centerOfLift = new Vector3(0f, 0f, -0.04f);
        }

        if (nodes.TryGetValue("CenterOfMass", out Transform com) && com != null)
        {
            com.SetParent(rootAero.transform, true);
            rootAero.centerOfMass = com;
            Rigidbody rb = rootAero.GetComponent<Rigidbody>();
            if (rb != null) rb.centerOfMass = rootAero.transform.InverseTransformPoint(com.position);
        }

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
        Keep<Turbojet>();
        Keep<JetNozzle>();
        Keep<Gun>();
        Keep<LandingGear>();
        Keep<BayDoor>();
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
            {
                t.SetParent(p.transform, true);
            }
        }

        Move("Int_RadarDish", "BS_HX42_Fuselage_Radome");
        Move("Scanner", "BS_HX42_Fuselage_Radome");
        Move("Canopy", "BS_HX42_Fuselage_Cockpit");
        Move("Canopy_Int", "BS_HX42_Fuselage_Cockpit");
        Move("Canopy_Frame_Int", "BS_HX42_Fuselage_Cockpit");
        Move("EODAS_Apertures", "BS_HX42_Fuselage_Cockpit");
        Move("Cockpit_Interior", "BS_HX42_Fuselage_Cockpit");
        Move("Cockpit_AmbientRibs", "BS_HX42_Fuselage_Cockpit");
        Move("HoloProjector", "BS_HX42_Fuselage_Cockpit");
        Move("HoloHudGlass", "BS_HX42_Fuselage_Cockpit");
        Move("EjectionSeat", "BS_HX42_Fuselage_Cockpit");
        Move("Tacscreen", "BS_HX42_Fuselage_Cockpit");
        Move("CenterSysDisplay", "BS_HX42_Fuselage_Cockpit");
        Move("LeftSysDisplay", "BS_HX42_Fuselage_Cockpit");
        Move("RightSysDisplay", "BS_HX42_Fuselage_Cockpit");
        Move("MissileWarning_Lamp", "BS_HX42_Fuselage_Cockpit");
        Move("Cockpit_Clock", "BS_HX42_Fuselage_Cockpit");
        Move("Cockpit_Emit_Gauges", "BS_HX42_Fuselage_Cockpit");
        Move("Cockpit_GearLock_F", "BS_HX42_Fuselage_Cockpit");
        Move("Cockpit_GearLock_L", "BS_HX42_Fuselage_Cockpit");
        Move("Cockpit_GearLock_R", "BS_HX42_Fuselage_Cockpit");
        Move("Stick", "BS_HX42_Fuselage_Cockpit");
        Move("Throttle", "BS_HX42_Fuselage_Cockpit");
        Move("CamPoint", "BS_HX42_Fuselage_Cockpit");
        Move("pilot", "BS_HX42_Fuselage_Cockpit");
        Move("GunMount_Port", "BS_HX42_Fuselage_Cockpit");
        Move("GunPosition", "BS_HX42_Fuselage_Cockpit");
        Move("BS_HX42_CoilgunDoor_L", "BS_HX42_Fuselage_Cockpit");
        Move("BS_HX42_CoilgunDoor_R", "BS_HX42_Fuselage_Cockpit");
        Move("CoilgunMuzzle_L", "BS_HX42_Fuselage_Cockpit");
        Move("CoilgunMuzzle_R", "BS_HX42_Fuselage_Cockpit");

        Move("BS_HX42_ShieldTurret", "BS_HX42_Fuselage_Mid");
        Move("BS_HX42_PlasmaAFC_L", "BS_HX42_Strake_L");
        Move("BS_HX42_PlasmaAFC_R", "BS_HX42_Strake_R");

        for (int i = 1; i <= 5; i++)
        {
            Move("BS_HX42_VortexVane_L" + i, "BS_HX42_Strake_L");
            Move("BS_HX42_VortexVane_R" + i, "BS_HX42_Strake_R");
        }

        Move("BS_HX42_LEFlap_L", "BS_HX42_WingOuter_L");
        Move("BS_HX42_LEFlap_R", "BS_HX42_WingOuter_R");

        Move("BS_HX42_NozzlePaddle_Up_L", "BS_HX42_Engine_L");
        Move("BS_HX42_NozzlePaddle_Lo_L", "BS_HX42_Engine_L");
        Move("BS_HX42_NozzleYaw_L", "BS_HX42_Engine_L");
        Move("BS_HX42_Afterburner_L", "BS_HX42_Engine_L");
        Move("Nozzle_L", "BS_HX42_Engine_L");
        Move("thrust_direction_L", "BS_HX42_Engine_L");
        Move("IRTransform_L", "BS_HX42_Engine_L");

        Move("BS_HX42_NozzlePaddle_Up_R", "BS_HX42_Engine_R");
        Move("BS_HX42_NozzlePaddle_Lo_R", "BS_HX42_Engine_R");
        Move("BS_HX42_NozzleYaw_R", "BS_HX42_Engine_R");
        Move("BS_HX42_Afterburner_R", "BS_HX42_Engine_R");
        Move("Nozzle_R", "BS_HX42_Engine_R");
        Move("thrust_direction_R", "BS_HX42_Engine_R");
        Move("IRTransform_R", "BS_HX42_Engine_R");

        Move("BS_HX42_BayDoor_Main_L", "BS_HX42_Fuselage_Mid");
        Move("BS_HX42_BayDoor_Main_R", "BS_HX42_Fuselage_Mid");
        Move("BS_HX42_BayDoor_Side_L", "BS_HX42_Fuselage_Mid");
        Move("BS_HX42_BayDoor_Side_R", "BS_HX42_Fuselage_Mid");
        Move("BS_HX42_Trapeze_L", "BS_HX42_Fuselage_Mid");
        Move("BS_HX42_Trapeze_R", "BS_HX42_Fuselage_Mid");

        for (int i = 1; i <= 6; i++) Move("Hardpoint_Main_" + i, "BS_HX42_Fuselage_Mid");
        Move("Hardpoint_Side_L1", "BS_HX42_Fuselage_Mid");
        Move("Hardpoint_Side_L2", "BS_HX42_Fuselage_Mid");
        Move("Hardpoint_Side_R1", "BS_HX42_Fuselage_Mid");
        Move("Hardpoint_Side_R2", "BS_HX42_Fuselage_Mid");

        Move("BS_HX42_ExtPylon_In_L", "BS_HX42_WingSaddle_L");
        Move("Hardpoint_Wing_L1", "BS_HX42_WingSaddle_L");
        Move("BS_HX42_ExtPylon_In_R", "BS_HX42_WingSaddle_R");
        Move("Hardpoint_Wing_R1", "BS_HX42_WingSaddle_R");
        Move("BS_HX42_ExtPylon_Out_L", "BS_HX42_WingOuter_L");
        Move("Hardpoint_Wing_L2", "BS_HX42_WingOuter_L");
        Move("BS_HX42_ExtPylon_Out_R", "BS_HX42_WingOuter_R");
        Move("Hardpoint_Wing_R2", "BS_HX42_WingOuter_R");

        Move("Gear_F", "BS_HX42_Fuselage_Cockpit");
        Move("Gear_F_Lower", "BS_HX42_Fuselage_Cockpit");
        Move("GearArm_F", "BS_HX42_Fuselage_Cockpit");
        Move("GearDoor_F", "BS_HX42_Fuselage_Cockpit");
        Move("GearDoor_F_R", "BS_HX42_Fuselage_Cockpit");
        Move("Gear_L", "BS_HX42_Fuselage_Mid");
        Move("Gear_L_Lower", "BS_HX42_Fuselage_Mid");
        Move("GearArm_L", "BS_HX42_Fuselage_Mid");
        Move("GearDoor_L", "BS_HX42_Fuselage_Mid");
        Move("GearDoor_Inboard_L", "BS_HX42_Fuselage_Mid");
        Move("Gear_R", "BS_HX42_Fuselage_Mid");
        Move("Gear_R_Lower", "BS_HX42_Fuselage_Mid");
        Move("GearArm_R", "BS_HX42_Fuselage_Mid");
        Move("GearDoor_R", "BS_HX42_Fuselage_Mid");
        Move("GearDoor_Inboard_R", "BS_HX42_Fuselage_Mid");

        Move("FrontCam", "BS_HX42_Fuselage_Cockpit");
        Move("LandingCam", "BS_HX42_Fuselage_Cockpit");
        Move("RearCam", "BS_HX42_Fuselage_Aft");
        Move("FlareEjector_L", "BS_HX42_DorsalPod_L");
        Move("FlareEjector_R", "BS_HX42_DorsalPod_R");
        Move("NavLight_Port", "BS_HX42_WingOuter_L");
        Move("NavLight_Stbd", "BS_HX42_WingOuter_R");
        Move("NavLight_Tail", "BS_HX42_Fuselage_Aft");
        Move("Strobe_Top", "BS_HX42_Fuselage_Cockpit");
        Move("Strobe_Bottom", "BS_HX42_Fuselage_Mid");
    }

    internal static void PrepareAeroPart(AeroPart part)
    {
        if (part == null) return;
        part.airflowChanneling = 0f;
        Bounds bounds = new Bounds(part.transform.position, Vector3.one * 0.45f);
        MeshCollider[] colliders = part.GetComponentsInChildren<MeshCollider>(true);
        for (int i = 0; i < colliders.Length; i++)
        {
            MeshCollider mc = colliders[i];
            if (mc != null && mc.enabled) bounds.Encapsulate(mc.bounds);
        }
        part.collisionExtents = Vector3.Max(bounds.extents, Vector3.one * 0.25f);
    }

    private static void InstallFuelTanks(Dictionary<string, AeroPart> parts, FuelTank templateTank, Aircraft aircraft)
    {
        if (templateTank == null) return;
        aircraft.GetFuelTanks()?.Clear();

        // 7,300 kg internal across 4 fuel groups (symmetric split across L/R wing box).
        (AeroPart host, float capacityKg)[] allocations =
        {
            (parts["BS_HX42_Fuselage_Cockpit"], Hx42Domain.FuelTankGroups[0].CapacityKg),
            (parts["BS_HX42_Fuselage_Mid"], Hx42Domain.FuelTankGroups[1].CapacityKg),
            (parts["BS_HX42_WingSaddle_L"], Hx42Domain.FuelTankGroups[2].CapacityKg * 0.5f),
            (parts["BS_HX42_WingSaddle_R"], Hx42Domain.FuelTankGroups[2].CapacityKg * 0.5f),
            (parts["BS_HX42_Fuselage_Aft"], Hx42Domain.FuelTankGroups[3].CapacityKg),
        };

        var tanks = new FuelTank[allocations.Length];
        for (int i = 0; i < allocations.Length; i++)
        {
            AeroPart host = allocations[i].host;
            float capacityKg = allocations[i].capacityKg;
            FuelTank ft = host.gameObject.AddComponent<FuelTank>();
            CopyFuelTankSettings(templateTank, ft);
            ft.aircraft = aircraft;
            ft.part = host;
            ft.fuelCapacity = capacityKg;
            ft.fuelMass = capacityKg;
            tanks[i] = ft;
        }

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

    private static void ApplyDurability(Hx42Domain.PartSpec spec, AeroPart part, AeroPart core)
    {
        part.hitPoints = 100f;
        if (part == core) return;
        ArmorProperties baseline = core.armorProperties ?? new ArmorProperties();
        float factor = IsControlSurface(spec.Name) ? 0.65f : spec.Critical ? 1.0f : 0.80f;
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

    private static bool IsControlSurface(string name) =>
        name == "BS_HX42_Flaperon_L" || name == "BS_HX42_Flaperon_R" ||
        name == "BS_HX42_DragRudder_L" || name == "BS_HX42_DragRudder_R" ||
        name == "BS_HX42_Taileron_L" || name == "BS_HX42_Taileron_R" ||
        name == "BS_HX42_Rudder_L" || name == "BS_HX42_Rudder_R";

    private static void ConfigureControlSurface(string name, ControlSurface surf)
    {
        surf.pitchRange = 0f;
        surf.rollRange = 0f;
        surf.yawRange = 0f;
        surf.brakeRange = 0f;
        surf.flap = false;
        surf.maxSplit = 0f;
        surf.splitDrag = 0f;
        surf.yawSplitFactor = 0f;
        surf.servoSpeed = 220f;

        switch (name)
        {
            case "BS_HX42_Taileron_L":
                surf.pitchRange = -Hx42Domain.TaileronMaxDeg;
                surf.rollRange = -16f;
                surf.servoSpeed = 320f;
                break;
            case "BS_HX42_Taileron_R":
                surf.pitchRange = -Hx42Domain.TaileronMaxDeg;
                surf.rollRange = 16f;
                surf.servoSpeed = 320f;
                break;
            case "BS_HX42_Flaperon_L":
                surf.rollRange = -Hx42Domain.FlaperonMaxDeg;
                surf.servoSpeed = 300f;
                break;
            case "BS_HX42_Flaperon_R":
                surf.rollRange = Hx42Domain.FlaperonMaxDeg;
                surf.servoSpeed = 300f;
                break;
            case "BS_HX42_Rudder_L":
            case "BS_HX42_Rudder_R":
                surf.yawRange = Hx42Domain.CantedRudderMaxDeg;
                surf.servoSpeed = 280f;
                break;
            case "BS_HX42_DragRudder_L":
                // Positive yaw = yaw right -> port drag rudder opens on negative yaw (-1) and as symmetric airbrake.
                surf.maxSplit = Hx42Domain.DragRudderMaxSplitDeg;
                surf.splitDrag = 0.44f;
                surf.yawSplitFactor = -1f;
                surf.servoSpeed = 260f;
                break;
            case "BS_HX42_DragRudder_R":
                // Positive yaw = yaw right -> starboard drag rudder opens on positive yaw (+1) and as symmetric airbrake.
                surf.maxSplit = Hx42Domain.DragRudderMaxSplitDeg;
                surf.splitDrag = 0.44f;
                surf.yawSplitFactor = 1f;
                surf.servoSpeed = 260f;
                break;
        }
    }

    private static void ConfigureFbw(Aircraft aircraft)
    {
        ControlsFilter filter = aircraft.GetComponentInChildren<ControlsFilter>(true);
        if (filter == null || filter.flyByWire == null) return;
        ControlsFilter.FlyByWire fbw = filter.flyByWire;
        fbw.Enabled = true;
        fbw.gLimitPositive = Hx42Domain.AircraftGLimit;
        fbw.cornerSpeed = 140f;
        // ControlsFilter compares maxRollSpeed against dimensionless dynamic-pressure ratio (q / q_corner), NOT m/s!
        fbw.maxRollSpeed = 2.35f;
        fbw.maxRollAngularVel = 9.2f;
        fbw.rollTightness = 1.80f;
        fbw.rollTrimRate = 0.025f;
        fbw.maxPitchAngularVel = 3.65f;
        // In Nuclear Option's FlyByWire, pitchAdjuster integrates (pFactorFast*err + dFactorFast*dErr), so pFactorFast acts
        // as integral gain and dFactorFast as proportional rate damping. Keep P/D critically damped for deadbeat zero-PIO stopping.
        fbw.pFactorFast = 9.0f;
        fbw.iFactor = 0.005f;
        fbw.dFactorFast = 3.6f;
        fbw.yawTightness = 2.85f;
        fbw.yawWeathervaning = 0.05f;
        fbw.alphaLimiter = Hx42Domain.CarefreeAoaLimitDeg;
        fbw.alphaLimiterStrength = 0.07f;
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
            if (colHost != visualRoot.gameObject)
            {
                if (colHost.TryGetComponent(out Renderer colRen) && colRen != null)
                    Object.DestroyImmediate(colRen);
                if (colHost.TryGetComponent(out MeshFilter hostMf) && hostMf != null)
                    Object.DestroyImmediate(hostMf);
            }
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
            if (colHost != visualRoot.gameObject)
            {
                if (colHost.TryGetComponent(out Renderer colRen) && colRen != null)
                    Object.DestroyImmediate(colRen);
                if (colHost.TryGetComponent(out MeshFilter hostMf) && hostMf != null)
                    Object.DestroyImmediate(hostMf);
            }
            BoxCollider bc = colHost.GetComponent<BoxCollider>();
            if (bc == null) bc = colHost.AddComponent<BoxCollider>();
            Bounds b = fallbackBoundsMesh.bounds;
            bc.center = b.center;
            bc.size = new Vector3(Mathf.Max(0.05f, b.size.x), Mathf.Max(0.05f, b.size.y), Mathf.Max(0.05f, b.size.z));
            bc.enabled = true;
        }

        // Never add per-part LODGroup components on child AeroParts (prevents LOD0/LOD1 popping and 1P exteriorRenderers fights).
        if (visualRoot.TryGetComponent(out LODGroup strayGroup) && strayGroup != null)
            Object.DestroyImmediate(strayGroup);

        if (nodes.TryGetValue(visualRoot.name + "_LOD", out Transform lodTf) && lodTf != null)
        {
            if (lodTf.parent != visualRoot) lodTf.SetParent(visualRoot, true);
            if (lodTf.TryGetComponent(out Renderer lodRen) && lodRen != null)
            {
                lodRen.enabled = false;
                lodRen.forceRenderingOff = true;
                lodRen.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            lodTf.gameObject.SetActive(false);
        }
    }

    private static void SanitizeHelperCollidersAndLods(Dictionary<string, Transform> nodes)
    {
        if (nodes == null) return;
        foreach (Transform t in nodes.Values)
        {
            if (t == null) continue;
            if (t.name.EndsWith("_Collider", StringComparison.Ordinal))
            {
                if (t.TryGetComponent(out Renderer colRen) && colRen != null)
                    Object.DestroyImmediate(colRen);
                if (t.TryGetComponent(out MeshFilter colMf) && colMf != null)
                    Object.DestroyImmediate(colMf);
            }
            else if (t.name.EndsWith("_LOD", StringComparison.Ordinal))
            {
                if (t.TryGetComponent(out LODGroup lg) && lg != null)
                    Object.DestroyImmediate(lg);
                if (t.TryGetComponent(out Renderer lodRen) && lodRen != null)
                {
                    lodRen.enabled = false;
                    lodRen.forceRenderingOff = true;
                }
                t.gameObject.SetActive(false);
            }
        }
    }

    private static void RefitGear(Aircraft aircraft, AircraftDefinition def, Dictionary<string, Transform> nodes)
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

        float lowestTireY = float.PositiveInfinity;
        lowestTireY = Mathf.Min(lowestTireY, RebindGear(aircraft, noseGear, nodes,
            "Gear_F", "Gear_F_Lower", "Wheel_F", "GearArm_F", "GearDoor_F", "GearDoor_F_R", Hx42Domain.NoseGear, isNose: true, sideSign: 0f));
        lowestTireY = Mathf.Min(lowestTireY, RebindGear(aircraft, leftGear, nodes,
            "Gear_L", "Gear_L_Lower", "Wheel_L", "GearArm_L", "GearDoor_L", "GearDoor_Inboard_L", Hx42Domain.MainGear, isNose: false, sideSign: -1f));
        lowestTireY = Mathf.Min(lowestTireY, RebindGear(aircraft, rightGear, nodes,
            "Gear_R", "Gear_R_Lower", "Wheel_R", "GearArm_R", "GearDoor_R", "GearDoor_Inboard_R", Hx42Domain.MainGear, isNose: false, sideSign: 1f));

        if (!float.IsInfinity(lowestTireY) && lowestTireY < -0.5f)
        {
            // Place spawnOffset cleanly above actual wheel contact bottom (+0.05 m settles smoothly onto oleo stroke).
            def.spawnOffset = new Vector3(0f, -lowestTireY + 0.05f, 0f);
        }
    }

    private static float RebindGear(
        Aircraft aircraft,
        LandingGear lg,
        Dictionary<string, Transform> nodes,
        string strutKey,
        string lowerKey,
        string wheelKey,
        string braceKey,
        string doorKey,
        string partnerDoorKey,
        Hx42Domain.GearSpec spec,
        bool isNose,
        float sideSign)
    {
        if (lg == null) return float.PositiveInfinity;
        Transform strut = nodes.TryGetValue(strutKey, out Transform s) ? s : null;
        Transform wheel = nodes.TryGetValue(wheelKey, out Transform w) ? w : null;
        if (strut == null || wheel == null) return float.PositiveInfinity;

        Transform root = aircraft.transform;
        AeroPart part = strut.GetComponentInParent<AeroPart>(true);
        if (part == null) part = aircraft.GetComponent<AeroPart>();
        if (part == null) return float.PositiveInfinity;
        lg.attachedPart = part;

        Transform mount = new GameObject(strutKey + "_Mount").transform;
        mount.SetParent(part.transform, false);
        mount.SetPositionAndRotation(strut.position, root.rotation);

        lg.transform.SetParent(mount, false);
        lg.transform.localPosition = Vector3.zero;
        lg.transform.localScale = Vector3.one;
        lg.transform.rotation = root.rotation;
        strut.SetParent(mount, true);

        foreach (Renderer r in lg.GetComponentsInChildren<Renderer>(true))
            if (r != null && r.transform.IsChildOf(lg.transform)) r.enabled = false;
        foreach (Collider old in lg.GetComponentsInChildren<Collider>(true))
            if (old != null) old.enabled = false;

        Vector3 axlePos = wheel.position;
        Transform pivot = new GameObject(wheelKey + "_Axle").transform;
        pivot.SetParent(mount, false);
        pivot.position = axlePos;
        pivot.rotation = root.rotation;
        wheel.SetParent(pivot, true);
        // Telescoping chrome lower oleo + yoke + calipers travel directly with unsprung suspension stroke!
        if (nodes.TryGetValue(lowerKey, out Transform lower) && lower != null)
            lower.SetParent(pivot, true);

        pivot.gameObject.layer = lg.gearCollider != null ? lg.gearCollider.gameObject.layer : mount.gameObject.layer;
        BoxCollider debris = pivot.gameObject.AddComponent<BoxCollider>();
        debris.enabled = false;
        float diameter = 2f * spec.WheelRadius;
        debris.size = new Vector3(isNose ? 0.36f : 0.34f, diameter, diameter);
        lg.gearCollider = debris;
        lg.unsprung = pivot.gameObject;
        lg.axle = pivot;
        lg.strutRotationTransform = pivot;
        lg.strutRotation = 0f;
        lg.wheels = new[] { wheel };
        lg.joints = Array.Empty<LandingGear.IKJoint>();
        lg.steering = isNose;
        lg.steeringSpeed = isNose ? 78f : 0f;
        lg.steeringLock = 0f;
        lg.braked = !isNose;
        lg.extendedDrag = lg.attachedPart.dragArea + (isNose ? 0.05f : 0.14f);

        lg.wheelRadius = spec.WheelRadius;
        lg.suspensionTravel = spec.Travel;
        lg.maxCompression = spec.MaxCompression;
        lg.springRate = spec.SpringRate;
        lg.dampingRate = spec.DampingRate;
        lg.contactArea = spec.ContactArea;

        Vector3 stop = axlePos + root.up * (spec.Travel - spec.WheelRadius);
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
            lg.dust.transform.position = axlePos - root.up * spec.WheelRadius;
            if (lg.dust.TryGetComponent(out ParticleSystemRenderer dustRenderer) && dustRenderer != null)
                dustRenderer.enabled = true;
        }

        Transform body = mount.parent;
        Transform hinge = mount;
        if (spec.FoldDegrees < 0f)
        {
            Transform basis = new GameObject(strutKey + "_Basis").transform;
            basis.SetParent(body, false);
            basis.SetPositionAndRotation(mount.position, root.rotation * Quaternion.Euler(0f, 180f, 0f));
            hinge = new GameObject(strutKey + "_Hinge").transform;
            hinge.SetParent(basis, false);
            mount.SetParent(hinge, true);
        }

        lg.gearHinge = hinge;
        lg.foldDegrees = Mathf.Abs(spec.FoldDegrees);
        lg.foldSpeed = lg.foldDegrees / 2.2f;
        lg.hingeFoldMotion = hinge.parent.InverseTransformVector(root.TransformVector(new Vector3(0f, spec.FoldLift, spec.FoldShift)));

        // Folding drag/side-stay brace tracks the leg cleanly on retraction without poking through skin!
        var moving = new List<GearPart>(1);
        Transform brace = nodes.TryGetValue(braceKey, out Transform b) ? b : null;
        Transform aim = null;
        if (brace != null && brace.TryGetComponent(out MeshFilter braceMesh) && braceMesh.sharedMesh != null)
        {
            Vector3 legEnd = brace.TransformPoint(2f * braceMesh.sharedMesh.bounds.center);
            Vector3 aimDir = legEnd - brace.position;
            if (aimDir.sqrMagnitude > 1e-5f)
            {
                aim = new GameObject(braceKey + "_Aim").transform;
                aim.SetParent(body, false);
                aim.SetPositionAndRotation(brace.position, Quaternion.LookRotation(aimDir, root.up));
                brace.SetParent(aim, true);
                Transform target = new GameObject(braceKey + "_Target").transform;
                target.SetParent(mount, false);
                target.position = legEnd;
                moving.Add(new GearPart { transform = aim, target = target });
            }
        }
        lg.movingParts = moving.ToArray();

        // Bind paired compact sawtooth clamshell gear doors (fold flush inboard in flight, hang vertical open on ground).
        Transform door = nodes.TryGetValue(doorKey, out Transform d) ? d : null;
        Transform partner = nodes.TryGetValue(partnerDoorKey, out Transform pd) ? pd : null;
        lg.gearDoors = new List<LandingGear.GearDoor>(2);
        if (door != null && partner != null)
        {
            Vector3 doorHinge = door.position;
            lg.gearDoors.Add(BindDoor(door, partner.position, root));
            lg.gearDoors.Add(BindDoor(partner, doorHinge, root));
        }
        else if (door != null)
        {
            float closedDegZ = isNose ? 90f : sideSign < 0f ? 90f : -90f;
            Transform doorOwner = door.parent != null ? door.parent : part.transform;
            var doorBasis = new GameObject("Hx42DoorBasis_" + doorKey) { layer = door.gameObject.layer };
            doorBasis.transform.SetParent(doorOwner, false);
            doorBasis.transform.SetPositionAndRotation(door.position, root.rotation * Quaternion.Euler(0f, 0f, closedDegZ));
            var doorPivot = new GameObject("Hx42DoorPivot_" + doorKey) { layer = door.gameObject.layer };
            doorPivot.transform.SetParent(doorBasis.transform, false);
            doorPivot.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.Euler(0f, 0f, -closedDegZ));
            door.SetParent(doorPivot.transform, true);
            lg.gearDoors.Add(new LandingGear.GearDoor
            {
                transform = doorPivot.transform,
                closedAngle = Vector3.zero,
                openAngle = new Vector3(0f, 0f, -closedDegZ),
            });
        }

        var art = new List<Renderer>();
        foreach (Renderer r in mount.GetComponentsInChildren<Renderer>(true))
            if (r != null && r.enabled) art.Add(r);
        if (brace != null)
        {
            foreach (Renderer r in brace.GetComponentsInChildren<Renderer>(true))
                if (r != null && r.enabled) art.Add(r);
        }
        mount.gameObject.AddComponent<Hx42GearLeg>().Bind(lg, art.ToArray(), aim);

        Vector3 localTireBottom = root.InverseTransformPoint(axlePos - root.up * spec.WheelRadius);
        return localTireBottom.y;
    }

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

    private static void RefitSensorsAndLights(
        Aircraft aircraft,
        Dictionary<string, Transform> nodes,
        Dictionary<string, AeroPart> parts,
        Encyclopedia encyclopedia)
    {
        AeroPart rootPart = aircraft.GetComponent<AeroPart>();
        AeroPart cockpitPart = parts.TryGetValue("BS_HX42_Fuselage_Cockpit", out AeroPart cp) ? cp : rootPart;
        AeroPart radomePart = parts.TryGetValue("BS_HX42_Fuselage_Radome", out AeroPart rp) ? rp : rootPart;
        AeroPart aftPart = parts.TryGetValue("BS_HX42_Fuselage_Aft", out AeroPart ap) ? ap : rootPart;
        AeroPart podL = parts.TryGetValue("BS_HX42_DorsalPod_L", out AeroPart pl) ? pl : rootPart;
        AeroPart podR = parts.TryGetValue("BS_HX42_DorsalPod_R", out AeroPart pr) ? pr : rootPart;

        Transform scanner = EnsureAnchor(aircraft, nodes, "Scanner", radomePart.transform, new Vector3(0f, -0.10f, 10.80f));
        Transform frontCam = EnsureAnchor(aircraft, nodes, "FrontCam", cockpitPart.transform, new Vector3(0f, -0.35f, 6.20f));
        Transform landCam = EnsureAnchor(aircraft, nodes, "LandingCam", cockpitPart.transform, new Vector3(0f, -0.55f, 5.20f));
        Transform rearCam = EnsureAnchor(aircraft, nodes, "RearCam", aftPart.transform, new Vector3(0f, -0.08f, -7.85f));

        Radar radar = aircraft.GetComponentInChildren<Radar>(true);
        foreach (TargetDetector detector in aircraft.GetComponentsInChildren<TargetDetector>(true))
        {
            if (detector == null) continue;
            bool isRadar = detector is Radar;
            detector.SetAttachedUnit(aircraft);
            detector.part = isRadar ? radomePart : cockpitPart;
            detector.scanner = isRadar ? scanner : frontCam;
            detector.rotators = Array.Empty<TargetDetector.Rotator>();
        }
        if (radar != null) aircraft.radar = radar;

        TargetCam cam = aircraft.GetComponentInChildren<TargetCam>(true);
        if (cam != null)
        {
            cam.attachedPart = cockpitPart;
            cam.transform.SetParent(frontCam, false);
            cam.transform.localPosition = Vector3.zero;
            cam.transform.rotation = aircraft.transform.rotation;
            cam.camMountForward = frontCam;
            cam.camMountLanding = landCam;
            cam.camMountRear = rearCam;
        }

        LaserDesignator ld = aircraft.GetComponentInChildren<LaserDesignator>(true);
        if (ld != null)
        {
            ld.unitPart = cockpitPart;
            ld.transform.SetParent(frontCam, false);
            ld.transform.localPosition = Vector3.zero;
        }

        RadarLocator rl = aircraft.GetComponentInChildren<RadarLocator>(true);
        if (rl != null)
            rl.essentialParts = new UnitPart[] { rootPart, radomePart, aftPart };

        Hx42Lights.Refit(aircraft, nodes);

        // Twin high-cadence countermeasure flare ejectors at the aft cones of BS_HX42_DorsalPod_L/R
        // oriented aft-outward-downward to stream in a dramatic symmetric twin-boom curtain.
        Transform flareL = EnsureFlareAnchor(aircraft, nodes, "FlareEjector_L", podL.transform,
            new Vector3(-3.28f, 0.40f, -5.85f), new Vector3(-0.42f, -0.56f, -0.71f));
        Transform flareR = EnsureFlareAnchor(aircraft, nodes, "FlareEjector_R", podR.transform,
            new Vector3(3.28f, 0.40f, -5.85f), new Vector3(0.42f, -0.56f, -0.71f));

        foreach (Countermeasure cm in aircraft.GetComponentsInChildren<Countermeasure>(true))
        {
            if (cm == null) continue;
            cm.aircraft = aircraft;
            if (!(cm is FlareEjector flare)) continue;
            flare.ejectionPoints = new[]
            {
                new FlareEjector.EjectionPoint { part = podL, transform = flareL },
                new FlareEjector.EjectionPoint { part = podR, transform = flareR },
            };
            flare.flareDoors = Array.Empty<FlareEjector.FlareDoor>();
            flare.ejectionGrouping = 2;
            flare.ejectionInterval = 0.085f;
            flare.ejectionVelocity = 26f;
            flare.ejectionVelocityVariance = 0.14f;
            flare.ammo = 96;
            flare.maxAmmo = 96;
        }
    }

    private static Transform EnsureAnchor(
        Aircraft aircraft,
        Dictionary<string, Transform> nodes,
        string key,
        Transform parent,
        Vector3 localPos)
    {
        if (nodes.TryGetValue(key, out Transform existing) && existing != null) return existing;
        var go = new GameObject(key) { layer = parent.gameObject.layer };
        go.transform.SetParent(parent, false);
        go.transform.position = aircraft.transform.TransformPoint(localPos);
        go.transform.rotation = aircraft.transform.rotation;
        nodes[key] = go.transform;
        return go.transform;
    }

    private static Transform EnsureFlareAnchor(
        Aircraft aircraft,
        Dictionary<string, Transform> nodes,
        string key,
        Transform podParent,
        Vector3 localPos,
        Vector3 localDir)
    {
        Transform anchor = EnsureAnchor(aircraft, nodes, key, podParent, localPos);
        Vector3 worldDir = aircraft.transform.TransformDirection(localDir.normalized);
        anchor.rotation = Quaternion.LookRotation(worldDir, aircraft.transform.up);
        return anchor;
    }
}

internal sealed class Hx42GearLeg : MonoBehaviour
{
    [SerializeField] private LandingGear gear;
    [SerializeField] private Renderer[] art;
    [SerializeField] private Transform braceAim;
    private Quaternion braceRest;
    private bool hidden;

    internal void Bind(LandingGear leg, Renderer[] renderers, Transform brace)
    {
        gear = leg;
        art = renderers;
        braceAim = brace;
        if (braceAim != null) braceRest = braceAim.localRotation;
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
        SetHidden(false);
        if (braceAim != null) braceAim.localRotation = braceRest;
        enabled = false;
    }

    private void FixedUpdate()
    {
        if (gear == null || !gear.enabled || !gear.steering) return;
        gear.steeringLock = gear.compressionDistance > 0f && gear.foldAmount <= 0f
            ? Hx42Domain.NoseSteerLockDeg(gear.groundSpeed, Hx42Domain.NoseSteerMaxDeg)
            : 0f;
    }

    private void LateUpdate()
    {
        if (gear == null) return;
        SetHidden(gear.foldAmount >= 0.98f);
    }

    private void SetHidden(bool stowed)
    {
        if (stowed == hidden) return;
        hidden = stowed;
        if (art == null) return;
        for (int i = 0; i < art.Length; i++)
            if (art[i] != null) art[i].enabled = !stowed;
    }
}

internal sealed class Hx42CollisionFilter : MonoBehaviour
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
        {
            foreach (UnitPart part in aircraft.partLookup)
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

internal static class Hx42Hangars
{
    internal static void Include(Hangar hangar)
    {
        AircraftDefinition aircraft = Hx42Template.Definition;
        AircraftDefinition[] available = hangar != null ? hangar.availableAircraft : null;
        if (aircraft == null || available == null) return;

        bool allowed = MissionProfile.AllowsModule(Hx42Template.Subsystem) &&
                       Array.Exists(available, d => d != null && Hx42Domain.IsHangarHostKey(d.jsonKey));
        if (allowed)
        {
            float maxHostLen = 0f;
            for (int i = 0; i < available.Length; i++)
            {
                AircraftDefinition d = available[i];
                if (d == null || d == aircraft) continue;
                // Exclude modded Boscali Summer / custom airframes (e.g. KR-37 24 m injected into Multirole1 shelters)
                // so the shelter-length gate measures true vanilla hangar capacity.
                if (!string.IsNullOrEmpty(d.jsonKey) && d.jsonKey.StartsWith("BS_", StringComparison.Ordinal)) continue;
                if (!string.IsNullOrEmpty(d.WorkshopTag)) continue;
                if (d.length > maxHostLen) maxHostLen = d.length;
            }
            if (!Hx42Domain.FitsHangarLength(maxHostLen)) allowed = false;
        }
        hangar.availableAircraft = AirframeAvailability.SetListed(available, aircraft, allowed);
    }

    internal static void MatchSupply(FactionHQ hq)
    {
        if (!MissionProfile.AllowsModule(Hx42Template.Subsystem)) return;
        AirframeSupply.Match(hq, Hx42Template.Definition, Hx42Domain.DonorKey, limit: Hx42Domain.SupplyLimit);
    }
}
