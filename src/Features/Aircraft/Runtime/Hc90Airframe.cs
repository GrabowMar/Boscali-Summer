using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

internal static class Hc90Template
{
    internal static int LiveCount;
    internal const string Key = Hc90Domain.JsonKey;
    internal const string DonorKey = Hc90Domain.DonorKey;
    internal const string Subsystem = Hc90Domain.Subsystem;

    private static NetworkManagerNuclearOption registeredManager;
    private static Encyclopedia catalogue;

    internal static AircraftDefinition Definition { get; private set; }

    internal static bool Is(Aircraft aircraft) =>
        aircraft != null &&
        aircraft.definition != null &&
        aircraft.definition.jsonKey == Key;

    internal static void Unlist(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null) return;
        AirframePrefabBank.UnlistFromCatalogue(encyclopedia, Key, Definition);
    }

    internal static void Register(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null || !MissionProfile.AllowsModule(Subsystem) || !Hc90Visuals.HasBundlePrefab) return;
        if (!AirframePrefabBank.TryResolveDonor(DonorKey, out AircraftDefinition donor)) return;

        if (Definition == null || Definition.unitPrefab == null)
            Build(encyclopedia, donor);
        if (Definition == null) return;
        catalogue = encyclopedia;

        AirframePrefabBank.RegisterInCatalogue(encyclopedia, Definition, ref registeredManager);
        Debug.Log("[HC90] Registered " + Definition.unitName + " (" + Key + ") from donor " + DonorKey + ".");
    }

    internal static void Reset()
    {
        AircraftDefinition def = Definition;
        AirframePrefabBank.Teardown(ref catalogue, ref def, Key, ref registeredManager);
        Definition = null;
        Hc90Visuals.Release();
    }

    internal static void PrepareAeroPart(AeroPart part)
    {
        if (part == null) return;
        part.airflowChanneling = 0f;
        AirframeHitboxes.Measure(part);
    }

    private static void Build(Encyclopedia encyclopedia, AircraftDefinition donor)
    {
        if (!AirframePrefabBank.TryCloneDonor(donor, Key, Hc90Domain.PrefabHash,
                out GameObject prefab, out AircraftDefinition def, out AircraftParameters parameters, out Aircraft aircraft))
            return;

        def.unitName = Hc90Domain.UnitName;
        def.code = Hc90Domain.Code;
        def.bogeyName = "Heavy Tilt-Rotor Helicarrier";
        def.description =
            "Skeletal twin-hull amphibious tilt-rotor helicarrier (180 m length, 178 m rotor span, 950 t nominal). " +
            "Powered by eight 58 MW gas turbines feeding a 12 kV HVDC ring bus driving 16 counter-rotating 32 m open coaxial " +
            "tilt-rotors (0 deg hover / amphibious float to 24 deg compound cruise). Lands on eight self-levelling jack-up legs. Features a panoramic port command bridge, " +
            "twin 21 m spine decks, six 24x20 m cantilevered outboard VTOL bays, ventral UCAV launch/trapeze bay, and point defense.";
        def.radarSize = Hc90Domain.RadarSize;
        def.armorTier = Hc90Domain.ArmorTier; // 1.0f mandatory (toughen via ArmorProperties only)
        def.value = Hc90Domain.ValueCredits;
        def.manpower = 16;
        def.length = Hc90Domain.LengthM;
        def.width = Hc90Domain.WidthM;
        def.height = Hc90Domain.HeightM;
        def.restRotation = Vector3.zero;
        def.spawnOffset = new Vector3(0f, Hc90Domain.SpawnOffsetY, 0f);
        def.roleIdentity.antiMissile = 1f;
        def.roleIdentity.antiAir = 1f;
        def.roleIdentity.antiSurface = 0.8f;

        if (def.aircraftInfo != null)
        {
            def.aircraftInfo.emptyWeight = Hc90Domain.EmptyMassKg;
            def.aircraftInfo.maxWeight = Hc90Domain.MtowKg;
            def.aircraftInfo.maxSpeed = Hc90Domain.MaxSpeedKmh;
            def.aircraftInfo.stallSpeed = 0f;
            def.aircraftInfo.maneuverability = 0.9f;
        }

        parameters.aircraftName = Hc90Domain.UnitName;
        parameters.aircraftGLimit = 1.6f;
        parameters.DefaultFuelLevel = 1f;
        parameters.maxSpeed = Hc90Domain.MaxSpeedMs;
        parameters.takeoffSpeed = 0f;
        parameters.takeoffDistance = 0f;
        parameters.verticalLanding = true;
        parameters.approachSpeed = 28f;
        parameters.landingSpeed = 12f;
        parameters.shortLandingSpeed = 8f;
        parameters.minimumRadarAlt = 45f;
        parameters.cruiseThrottle = 0.72f;
        parameters.hoverTiltFactor = 0.35f;
        parameters.DefaultPlayerLoadout = new Loadout();
        parameters.StandardLoadouts = new[]
        {
            new StandardLoadout { Name = "Standard", loadout = new Loadout(), FuelRatio = 1f },
        };
        parameters.liveries = FactionCatalog.BuildLiveries(
            donor.aircraftParameters,
            (Hc90Domain.LiveryDisplayNames[0], FactionCatalog.Bdf),
            (Hc90Domain.LiveryDisplayNames[1], FactionCatalog.Pala));
        Definition = def;

        Dictionary<string, Transform> nodes = Hc90Visuals.InstallModel(aircraft);
        Dictionary<string, AeroPart> parts = RefitAirframe(aircraft, nodes);
        FitSensorsAndCounters(aircraft, parts, nodes);

        def.mass = Hc90Domain.EmptyMassKg;
        if (prefab.TryGetComponent(out Rigidbody rb) && rb != null) rb.mass = Hc90Domain.EmptyMassKg;

        Hc90Weapons.Fit(aircraft, parts, nodes);
        prefab.AddComponent<MegaplaneDefence>();
        prefab.AddComponent<Hc90Legs>();
        prefab.AddComponent<Hc90Flight>();
        prefab.AddComponent<Hc90DeckClamps>();
        prefab.AddComponent<Hc90Animator>();

        Hc90Cockpit.Refit(aircraft, parameters, nodes);
        Hc90Materials.Refit(aircraft, nodes);

        AirframeDamage.Standard(aircraft, Hc90Domain.PodNodeNames);
        AirframeHitboxes.Wire(aircraft);
        prefab.AddComponent<AirframeInternalCollisionFilter>().Configure(aircraft);

        FitLamps(aircraft, nodes);
        AirframeInternals.GroupLods(aircraft, "Rotor_", "RotorBlur_");
        AirframeSound.Give(aircraft, "ch56", rotors: true);
        Hc90AirWing.Fit(encyclopedia, aircraft, nodes);
    }

    private static void DestroyAll<T>(Aircraft aircraft) where T : Component
    {
        foreach (T c in aircraft.GetComponentsInChildren<T>(true))
            if (c != null) Object.DestroyImmediate(c);
    }

    private static void Silence(Component comp)
    {
        if (comp == null) return;
        foreach (AudioSource a in comp.GetComponentsInChildren<AudioSource>(true))
            if (a != null) a.enabled = false;
    }

    private static Transform Pivot(string name, Transform parent, Vector3 worldPos, Quaternion worldRot)
    {
        var go = new GameObject(name) { layer = parent.gameObject.layer };
        go.transform.SetParent(parent, false);
        go.transform.SetPositionAndRotation(worldPos, worldRot);
        return go.transform;
    }

    private static Dictionary<string, AeroPart> RefitAirframe(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        var donorParts = new List<AeroPart>(aircraft.GetComponentsInChildren<AeroPart>(true));
        AeroPart rootAero = aircraft.GetComponent<AeroPart>();
        if (rootAero == null && donorParts.Count > 0) rootAero = donorParts[0];
        if (rootAero == null) throw new InvalidOperationException("HC-90 donor QuadVTOL1 has no root AeroPart.");

        AeroPart donorCockpit = aircraft.cockpit as AeroPart;
        Transform cockpitHost = donorCockpit != null && donorCockpit != rootAero ? donorCockpit.transform : rootAero.transform;

        // Snapshot donor FuelTank config before destroying donor AeroParts.
        FuelTank[] oldTanks = aircraft.GetComponentsInChildren<FuelTank>(true);
        string tankSettings = oldTanks.Length > 0 ? JsonUtility.ToJson(oldTanks[0]) : null;

        // Cleanly silence and destroy donor propulsion, gear, canopy, tilt & control components so none bind to dead AeroParts.
        foreach (ConstantSpeedProp p in aircraft.GetComponentsInChildren<ConstantSpeedProp>(true)) Silence(p);
        foreach (TurbineEngine e in aircraft.GetComponentsInChildren<TurbineEngine>(true)) Silence(e);
        foreach (RotorShaft r in aircraft.GetComponentsInChildren<RotorShaft>(true)) Silence(r);
        DestroyAll<PropStrikeDetector>(aircraft);
        DestroyAll<ConstantSpeedProp>(aircraft);
        DestroyAll<TurbineEngine>(aircraft);
        DestroyAll<Transmission>(aircraft);
        DestroyAll<RotorShaft>(aircraft);
        DestroyAll<Downwash>(aircraft);
        DestroyAll<TiltWingController>(aircraft);
        DestroyAll<LandingGear>(aircraft);
        DestroyAll<Canopy>(aircraft);
        DestroyAll<CargoRamp>(aircraft);
        DestroyAll<BayDoor>(aircraft);
        DestroyAll<ControlSurface>(aircraft);
        DestroyAll<ControlSurfacePhysics>(aircraft);
        DestroyAll<Airbrake>(aircraft);
        DestroyAll<HighLiftDevice>(aircraft);

        aircraft.canopies = Array.Empty<Canopy>();
        aircraft.nozzles = Array.Empty<JetNozzle>();
        if (aircraft.controlSurfaces != null) aircraft.controlSurfaces.Clear();
        if (aircraft.weaponManager != null) aircraft.weaponManager.hardpointSets = Array.Empty<HardpointSet>();
        PowerSupply ps = aircraft.GetComponent<PowerSupply>();
        if (ps != null) ps.powerSources = Array.Empty<GameObject>();

        PreserveDonorSubsystems(aircraft, rootAero.transform, cockpitHost);

        AudioClip breakClip = null;
        for (int i = 0; i < donorParts.Count; i++)
        {
            AeroPart dp = donorParts[i];
            if (dp == null || dp.Joints == null) continue;
            for (int j = 0; j < dp.Joints.Length; j++)
                if (dp.Joints[j].breakSound != null) { breakClip = dp.Joints[j].breakSound; break; }
            if (breakClip != null) break;
        }

        ArmorProperties baseArmor = rootAero.armorProperties != null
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
            : new ArmorProperties { pierceTolerance = 12f, blastTolerance = 14f, fireTolerance = 12f, overpressureLimit = 24f };

        var partByName = new Dictionary<string, AeroPart>(Hc90Domain.ExteriorParts.Length, StringComparer.Ordinal);
        partByName[Hc90Domain.ExteriorParts[0].Name] = rootAero;
        rootAero.name = Hc90Domain.ExteriorParts[0].Name;
        rootAero.parentUnit = aircraft;
        rootAero.Joints = Array.Empty<PartJoint>();

        for (int i = 1; i < Hc90Domain.ExteriorParts.Length; i++)
        {
            Hc90PartSpec spec = Hc90Domain.ExteriorParts[i];
            AeroPart part;
            if (spec.Name == "Island_Port" && donorCockpit != null && donorCockpit != rootAero)
            {
                part = donorCockpit;
                part.name = spec.Name;
                foreach (Collider oldCol in part.GetComponents<Collider>())
                    if (oldCol != null) Object.DestroyImmediate(oldCol);
                part.transform.SetParent(rootAero.transform, false);
            }
            else
            {
                var go = new GameObject(spec.Name) { layer = rootAero.gameObject.layer };
                go.transform.SetParent(rootAero.transform, false);
                part = go.AddComponent<AeroPart>();
            }
            part.parentUnit = aircraft;
            part.hitSound = rootAero.hitSound;
            part.disintegrateObjects = Array.Empty<GameObject>();
            partByName[spec.Name] = part;
        }

        for (int i = 0; i < Hc90Domain.ExteriorParts.Length; i++)
        {
            Hc90PartSpec spec = Hc90Domain.ExteriorParts[i];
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
            part.SetWingArea(0f);
            part.dragArea = spec.DragArea;
            part.integrityThreshold = -60f;
            part.collisionExtents = Vector3.one * 1.2f;
            part.armorProperties = new ArmorProperties
            {
                pierceArmor = baseArmor.pierceArmor * spec.PierceFactor,
                blastArmor = baseArmor.blastArmor,
                fireArmor = baseArmor.fireArmor * spec.FireFactor,
                pierceTolerance = baseArmor.pierceTolerance * spec.PierceFactor,
                blastTolerance = baseArmor.blastTolerance * spec.BlastFactor,
                fireTolerance = baseArmor.fireTolerance * spec.FireFactor,
                overpressureLimit = baseArmor.overpressureLimit * spec.BlastFactor,
            };

            if (vis != null && part != rootAero) vis.SetParent(part.transform, true);
            // The model hangs each shape beside its part: under it, the shape moves with the part and the part takes its own hits
            if (part != rootAero && nodes.TryGetValue(spec.Name + "_Collider", out Transform shape)) shape.SetParent(part.transform, true);

            var liftGo = new GameObject("LiftNormal");
            liftGo.transform.SetParent(part.transform, false);
            liftGo.transform.rotation = aircraft.transform.rotation;
            part.liftNormal = liftGo.transform;

            if (part != rootAero)
            {
                AeroPart parentPart = !string.IsNullOrEmpty(spec.ParentName) && partByName.TryGetValue(spec.ParentName, out AeroPart pr)
                    ? pr : rootAero;
                var anchorGo = new GameObject(spec.Name + "_JointAnchor");
                anchorGo.transform.SetParent(part.transform, false);
                anchorGo.transform.SetPositionAndRotation(part.transform.position, aircraft.transform.rotation);
                float breakForce = spec.Critical ? 12000000f : 6000000f;
                part.Joints = new[]
                {
                    new PartJoint
                    {
                        connectedPart = parentPart,
                        tensor = null,
                        solverIterations = 8,
                        breakForce = breakForce,
                        breakTorque = breakForce,
                        anchor = anchorGo.transform,
                        breakSound = breakClip,
                    },
                };
            }
        }

        // Replace donor FuelTanks with two clean hull tanks (234 t total).
        foreach (string hullName in new[] { "Hull_Mid_L", "Hull_Mid_R" })
        {
            if (!partByName.TryGetValue(hullName, out AeroPart host)) continue;
            FuelTank tank = host.gameObject.AddComponent<FuelTank>();
            if (!string.IsNullOrEmpty(tankSettings)) JsonUtility.FromJsonOverwrite(tankSettings, tank);
            tank.aircraft = aircraft;
            tank.part = host;
            tank.connectedTanks = Array.Empty<FuelTank>();
            tank.fuelCapacity = tank.fuelMass = 117000f;
        }
        for (int i = 0; i < oldTanks.Length; i++)
            if (oldTanks[i] != null) Object.DestroyImmediate(oldTanks[i]);
        aircraft.GetFuelTanks()?.Clear();
        aircraft.RecalcFuelCapacity();

        for (int i = 0; i < donorParts.Count; i++)
        {
            AeroPart unused = donorParts[i];
            if (unused == null || partByName.ContainsValue(unused)) continue;
            foreach (Collider c in unused.GetComponents<Collider>())
                if (c != null) Object.DestroyImmediate(c);
            Object.DestroyImmediate(unused);
        }

        return partByName;
    }

    private static void FitSensorsAndCounters(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        Transform root = aircraft.transform;
        AeroPart island = parts.TryGetValue("Island_Port", out AeroPart isl) ? isl : aircraft.GetComponent<AeroPart>();
        AeroPart hullL = parts.TryGetValue("Hull_Mid_L", out AeroPart hl) ? hl : island;
        AeroPart hullR = parts.TryGetValue("Hull_Mid_R", out AeroPart hr) ? hr : island;

        Vector3 eyePos = nodes.TryGetValue("CamPoint_Pilot", out Transform cp) && cp != null
            ? cp.position
            : root.TransformPoint(new Vector3(-24f, 10.5f, 30f));
        Transform eye = Pivot("HC90_SensorEye", island.transform, eyePos, root.rotation);

        foreach (TargetDetector detector in aircraft.GetComponentsInChildren<TargetDetector>(true))
        {
            if (detector == null) continue;
            detector.SetAttachedUnit(aircraft);
            detector.part = island;
            detector.scanner = eye;
            detector.rotators = Array.Empty<TargetDetector.Rotator>();
        }
        foreach (LaserDesignator laser in aircraft.GetComponentsInChildren<LaserDesignator>(true))
        {
            if (laser == null) continue;
            laser.unitPart = island;
            laser.aircraft = aircraft;
        }
        foreach (TargetCam cam in aircraft.GetComponentsInChildren<TargetCam>(true))
        {
            if (cam == null) continue;
            cam.attachedPart = island;
            cam.currentMount = cam.camMountForward = eye;
            cam.camMountLanding = Pivot("HC90_CamLanding", island.transform, root.TransformPoint(new Vector3(0f, -8f, 40f)), root.rotation);
            cam.camMountRear = Pivot("HC90_CamRear", island.transform, root.TransformPoint(new Vector3(-24f, 12f, -15f)), root.rotation);
        }
        foreach (Countermeasure counter in aircraft.GetComponentsInChildren<Countermeasure>(true))
        {
            if (counter == null) continue;
            counter.aircraft = aircraft;
            if (counter is FlareEjector flares)
            {
                flares.flareDoors = Array.Empty<FlareEjector.FlareDoor>();
                flares.ejectionPoints = new[]
                {
                    new FlareEjector.EjectionPoint { part = hullL, transform = Pivot("HC90_Flare_L", hullL.transform, root.TransformPoint(new Vector3(-34f, 2f, 0f)), Quaternion.LookRotation(root.TransformDirection(new Vector3(-0.6f, -0.5f, -0.4f)), root.up)) },
                    new FlareEjector.EjectionPoint { part = hullR, transform = Pivot("HC90_Flare_R", hullR.transform, root.TransformPoint(new Vector3(34f, 2f, 0f)), Quaternion.LookRotation(root.TransformDirection(new Vector3(0.6f, -0.5f, -0.4f)), root.up)) },
                };
            }
        }
    }

    private static void FitLamps(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        NavLights lamps = aircraft.GetComponentInChildren<NavLights>(true);
        if (lamps != null && lamps.navLights != null)
        {
            foreach (NavLights.NavLight lamp in lamps.navLights)
            {
                if (lamp.renderer == null) continue;
                if (lamp.renderer.name == "navlight_FL") lamp.renderer.name = "navlight_L";
                if (lamp.renderer.name == "navlight_FR") lamp.renderer.name = "navlight_R";
            }
        }
        if (nodes.TryGetValue("NavLight_Stern", out Transform stern) && !nodes.ContainsKey("NavLight_Tail"))
            nodes["NavLight_Tail"] = stern;
        if (nodes.TryGetValue("NavLight_Port", out Transform portNode) && nodes.ContainsKey("NavLight_Stbd") && nodes.TryGetValue("NavLight_Tail", out Transform tailNode))
        {
            Transform root = aircraft.transform;
            AirframeLights.Refit(
                aircraft,
                nodes,
                root.InverseTransformPoint(portNode.position),
                root.InverseTransformPoint(tailNode.position),
                new Vector3(-24f, 10.5f, 31f),
                nodes.TryGetValue("Island_Port", out Transform isl) ? isl : null);
        }
    }

    private static void PreserveDonorSubsystems(Aircraft aircraft, Transform root, Transform cockpitHost)
    {
        void Keep<T>(Transform target) where T : Component
        {
            foreach (T c in aircraft.GetComponentsInChildren<T>(true))
                if (c != null && c.transform != target && c.transform != root) c.transform.SetParent(target, true);
        }
        Keep<global::Cockpit>(cockpitHost);
        Keep<Pilot>(cockpitHost);
        Keep<TargetDetector>(root);
        Keep<TargetCam>(root);
        Keep<LaserDesignator>(root);
        Keep<RadarLocator>(root);
        Keep<NavLights>(root);
        Keep<Countermeasure>(root);
    }
}
