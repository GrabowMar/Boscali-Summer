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

    private static NetworkManagerNuclearOption registeredManager;
    private static Encyclopedia catalogue;

    internal static AircraftDefinition Definition { get; private set; }

    internal static bool Is(Aircraft aircraft) =>
        aircraft != null && aircraft.definition != null && aircraft.definition.jsonKey == Key;

    internal static void Unlist(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null) return;
        AirframePrefabBank.UnlistFromCatalogue(encyclopedia, Key, Definition);
        encyclopedia.weaponMounts.RemoveAll(Cb43Weapons.IsSpecialMount);
    }

    internal static void Register(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null || !MissionProfile.AllowsModule(Subsystem) || !Cb43Visuals.HasBundlePrefab) return;
        if (!AirframePrefabBank.TryResolveDonor(DonorKey, out AircraftDefinition donor)) return;

        if (Definition == null || Definition.unitPrefab == null)
            Build(encyclopedia, donor);
        if (Definition == null) return;
        catalogue = encyclopedia;

        Cb43Weapons.RegisterSpecialMounts(encyclopedia);
        AirframePrefabBank.RegisterInCatalogue(encyclopedia, Definition, ref registeredManager);
        Debug.Log("[CB43] Registered " + Definition.unitName + " (" + Key + ") from donor " + DonorKey + ".");
    }

    internal static void Reset()
    {
        Encyclopedia prevCatalogue = catalogue;
        AircraftDefinition def = Definition;
        if (prevCatalogue != null) prevCatalogue.weaponMounts.RemoveAll(Cb43Weapons.IsSpecialMount);
        AirframePrefabBank.Teardown(ref catalogue, ref def, Key, ref registeredManager);
        Definition = null;
        Cb43Weapons.Reset(prevCatalogue);
        Cb43Visuals.Release();
    }

    internal static void PrepareAeroPart(AeroPart part)
    {
        if (part == null) return;
        part.airflowChanneling = 0f;
        AirframeHitboxes.Measure(part);
    }

    private static void Build(Encyclopedia encyclopedia, AircraftDefinition donor)
    {
        if (!AirframePrefabBank.TryCloneDonor(donor, Key, Cb43Domain.PrefabHash,
                out GameObject prefab, out AircraftDefinition def, out AircraftParameters parameters, out Aircraft aircraft))
            return;

        def.unitName = Cb43Domain.UnitName;
        def.code = Cb43Domain.Code;
        def.bogeyName = "Heavy Strategic Bomber / Airlifter / Tanker";
        def.description =
            "Columbian Federation heavy aircraft for three trades. A crescent wing with four buried turbofans carries a pressurised flight deck, " +
            "two bomb bays with two racks each and a 15 m hold with a loading ramp: aft bomb bay, Skywell tanker and rearming station with " +
            "hose pods under the wings, or 62 tonnes of vehicles, pallets and paratroops. It carries more and flies farther than anything else on the field.";
        def.radarSize = Cb43Domain.RadarSize;
        def.value = Cb43Domain.ValueCredits;
        def.armorTier = Cb43Domain.ArmorTier;
        def.spawnOffset = new Vector3(0f, Cb43Domain.SpawnOffsetY, 0f);
        def.length = Cb43Domain.LengthM;
        def.width = Cb43Domain.SpanM;
        def.height = Cb43Domain.HeightM;

        if (def.aircraftInfo != null)
        {
            def.aircraftInfo.emptyWeight = Cb43Domain.EmptyMassKg;
            def.aircraftInfo.maxWeight = Cb43Domain.MtowKg;
            def.aircraftInfo.maxSpeed = Cb43Domain.MaxSpeedKmh;
            def.aircraftInfo.stallSpeed = Cb43Domain.StallSpeedKmh;
            def.aircraftInfo.maneuverability = Cb43Domain.Maneuverability;
        }

        parameters.aircraftName = Cb43Domain.UnitName;
        parameters.aircraftGLimit = Cb43Domain.AircraftGLimit;
        parameters.DefaultFuelLevel = 1f;
        parameters.maxSpeed = Cb43Domain.MaxSpeedMs;
        parameters.takeoffSpeed = Cb43Domain.TakeoffSpeedMs;
        parameters.takeoffDistance = 1650f;
        parameters.verticalLanding = false;
        parameters.approachSpeed = Cb43Domain.ApproachSpeedMs;
        parameters.landingSpeed = Cb43Domain.LandingSpeedMs;
        parameters.shortLandingSpeed = Cb43Domain.LandingSpeedMs;
        parameters.groundTurningRadius = 34f;
        ConfigureLiveries(parameters, donor.aircraftParameters);
        Definition = def;

        Dictionary<string, Transform> nodes = Cb43Visuals.InstallModel(aircraft);
        Dictionary<string, AeroPart> parts = RefitAirframe(aircraft, nodes);
        RefitPropulsion(aircraft, parts, nodes);
        RefitGear(aircraft, parts, nodes);
        RefitSensorsAndLights(aircraft, parts, nodes, encyclopedia);
        Cb43Weapons.Refit(encyclopedia, aircraft, parameters, nodes, AirframePrefabBank.Root);
        prefab.AddComponent<Cb43Systems>().Bind(aircraft, nodes);
        Cb43Cockpit.Refit(aircraft, parameters, nodes);
        // Scorch ownership follows the final part hierarchy, so assign materials after every refit re-parents art.
        Cb43Visuals.RefitMaterials(aircraft, nodes);
        AirframeEffects.ShowDonorParticles(aircraft);
        AeroPart rootPart = aircraft.GetComponent<AeroPart>();
        if (rootPart != null)
            AirframeEffects.RehomeVapour(aircraft, "vaporCone", rootPart.name, new Vector3(0.5f, 0.60f, 0.50f));
        AirframeEffects.RehomeVapour(aircraft, "wingtipvortex_L", "Wing_L", new Vector3(0.02f, 0.50f, 0.10f));
        AirframeEffects.RehomeVapour(aircraft, "wingtipvortex_R", "Wing_R", new Vector3(0.98f, 0.50f, 0.10f));
        AirframeEffects.RehomeVapour(aircraft, "wingVapor_L", "WingGlove_L", new Vector3(0.50f, 1.00f, 0.50f));
        AirframeEffects.RehomeVapour(aircraft, "wingVapor_R", "WingGlove_R", new Vector3(0.50f, 1.00f, 0.50f));
        AirframeDamage.Standard(aircraft, "Nacelle_L", "Nacelle_R");
        AirframeHitboxes.Wire(aircraft);

        prefab.AddComponent<AirframeInternalCollisionFilter>().Configure(aircraft);

        float totalMass = 0f;
        foreach (UnitPart part in prefab.GetComponentsInChildren<UnitPart>(true))
            if (part != null) totalMass += part.mass;
        if (totalMass > 1000f) def.mass = totalMass;
        // The tail lamp sits in the end of the hull, under the rudder.
        nodes["NavLight_Tail"].SetParent(nodes["Fuselage_Aft"], true);
        AirframeLights.Refit(aircraft, nodes,
            new Vector3(-35.62f, 1.34f, -13.2f), new Vector3(0f, 2.12f, -32.8f), new Vector3(0f, -3.0f, 24.0f));
        AirframeInternals.GroupLods(aircraft);
        AirframeSound.Give(aircraft, "cb43");
    }

    private static void ConfigureLiveries(AircraftParameters parameters, AircraftParameters donor)
    {
        if (parameters == null) return;
        Faction bdf = FactionCatalog.Bdf;
        Faction pala = FactionCatalog.Pala;
        parameters.liveries = FactionCatalog.BuildLiveries(
            donor,
            ("BDF Northern Grey", bdf),
            ("PALA Steppe Ochre", pala));
    }

    private static Dictionary<string, AeroPart> RefitAirframe(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        var donorParts = new List<AeroPart>(aircraft.GetComponentsInChildren<AeroPart>(true));
        AeroPart rootAero = aircraft.GetComponent<AeroPart>();
        if (rootAero == null && donorParts.Count > 0) rootAero = donorParts[0];
        if (rootAero == null) throw new InvalidOperationException("CB-43 donor FastBomber1 has no AeroPart.");

        // The donor sweeps its wings and folds its rudders; this wing is fixed.
        foreach (SwingWingController swing in aircraft.GetComponentsInChildren<SwingWingController>(true))
            if (swing != null) Object.DestroyImmediate(swing);
        PreserveSubsystemsOnRoot(aircraft, rootAero.transform);
        foreach (HighLiftDevice hld in aircraft.GetComponentsInChildren<HighLiftDevice>(true))
            if (hld != null) Object.DestroyImmediate(hld);
        foreach (Airbrake ab in aircraft.GetComponentsInChildren<Airbrake>(true))
            if (ab != null) Object.DestroyImmediate(ab);

        FuelTank templateTank = aircraft.GetComponentInChildren<FuelTank>(true);
        ControlSurface templateSurface = aircraft.GetComponentInChildren<ControlSurface>(true);
        AudioClip breakClip = null;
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
            part.integrityThreshold = -50f;
            part.collisionExtents = Vector3.one * 0.45f;

            ApplyAeroStats(spec.Name, part);
            ApplyDurability(spec, part, rootAero, IsControlSurface(spec.Name) ? 0.65f : spec.Critical ? 1.15f : 0.88f);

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
                    bool spoiler = spec.Name == "Spoiler_L" || spec.Name == "Spoiler_R";
                    vis.SetParent(spoiler ? FitAirbrake(hinge.transform, partByName[spec.ParentName], aircraft, Cb43Domain.AirbrakeDrag / 2f, 45f) : hinge.transform, true);
                    if (spoiler) hinge.AddComponent<Cb43SpoilerUpOnly>();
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

            if (part != rootAero)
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
        foreach (string bay in new[] { "Hardpoint_Bay1", "Hardpoint_Bay2", "Hardpoint_Bay3", "Hardpoint_Bay12_Combined" })
        {
            Move(bay, "Fuselage_Mid");
            Move(bay + "_L", "Fuselage_Mid");
            Move(bay + "_R", "Fuselage_Mid");
        }
        Move("Hardpoint_Bay3_Cargo", "Fuselage_Mid");
        Move("Hardpoint_Bay3_Skywell", "Fuselage_Mid");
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
        Move("MFD_3", "Fuselage_Fwd");
        Move("MFD_4", "Fuselage_Fwd");
        Move("LG_Front_Mount", "Fuselage_Fwd");
        Move("LG_Main_Mount_L", "Sponson_L");
        Move("LG_Main_Mount_R", "Sponson_R");
    }

    private static void RefitPropulsion(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        Turbofan[] fans = aircraft.GetComponentsInChildren<Turbofan>(true);
        if (fans == null || fans.Length == 0) return;

        // Sort donor engines port-to-starboard (engine1..engine4 -> Exhaust_1..4).
        Array.Sort(fans, (a, b) => string.CompareOrdinal(a != null ? a.name : "", b != null ? b.name : ""));
        var exhaustAnchors = new List<Transform>(fans.Length);
        var boundEngines = new List<Turbofan>(fans.Length);

        for (int i = 0; i < fans.Length; i++)
        {
            Turbofan fan = fans[i];
            if (fan == null) continue;
            bool isPort = i < 2;
            AeroPart hostPart = parts.TryGetValue(isPort ? "Nacelle_L" : "Nacelle_R", out AeroPart nac) ? nac : parts["Fuselage_Mid"];

            fan.staticThrust = Cb43Domain.EngineDryThrustN;
            if (GameRefs.AircraftRefs.TurbofanPartRef != null)
                GameRefs.AircraftRefs.TurbofanPartRef(fan) = hostPart;
            if (GameRefs.AircraftRefs.TurbofanFuelMinRef != null)
                GameRefs.AircraftRefs.TurbofanFuelMinRef(fan) = 0.18f;
            if (GameRefs.AircraftRefs.TurbofanFuelMaxRef != null)
                GameRefs.AircraftRefs.TurbofanFuelMaxRef(fan) = 2.30f;

            // Rebind Turbofan.criticalParts onto the engine's owning wing root.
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
            fan.transform.SetParent(hostPart.transform, false);
            fan.transform.SetPositionAndRotation(exhaustTf.position, aircraft.transform.rotation);

            JetNozzle[] nozzles = GameRefs.AircraftRefs.TurbofanNozzlesRef != null
                ? GameRefs.AircraftRefs.TurbofanNozzlesRef(fan)
                : null;
            if (nozzles != null)
            {
                for (int n = 0; n < nozzles.Length; n++)
                {
                    JetNozzle jn = nozzles[n];
                    if (jn == null) continue;
                    jn.transform.SetParent(hostPart.transform, false);
                    jn.transform.SetPositionAndRotation(exhaustTf.position, aircraft.transform.rotation);
                    if (GameRefs.AircraftRefs.JetNozzlePartRef != null)
                        GameRefs.AircraftRefs.JetNozzlePartRef(jn) = hostPart;
                    if (GameRefs.AircraftRefs.JetNozzleThrustTransformRef != null)
                        GameRefs.AircraftRefs.JetNozzleThrustTransformRef(jn) = exhaustTf;

                    Array abs = GameRefs.AircraftRefs.JetNozzleAfterburnersGetter != null
                        ? GameRefs.AircraftRefs.JetNozzleAfterburnersGetter(jn)
                        : null;
                    if (abs != null)
                    {
                        for (int a = 0; a < abs.Length; a++)
                        {
                            object ab = abs.GetValue(a);
                            if (ab == null) continue;
                            GameRefs.AircraftRefs.JetAfterburnerThrust?.SetValue(ab, Cb43Domain.EngineWetExtraThrustN);
                            GameRefs.AircraftRefs.JetAfterburnerFuel?.SetValue(ab, 0.40f);
                            GameRefs.AircraftRefs.JetAfterburnerDirection?.SetValue(ab, exhaustTf);
                            if (GameRefs.AircraftRefs.JetAfterburnerFlame?.GetValue(ab) is Renderer flame && flame != null)
                            {
                                flame.transform.SetParent(exhaustTf, false);
                                flame.transform.localPosition = Vector3.zero;
                                flame.transform.localRotation = Quaternion.identity;
                                // Water injection drives the donor's afterburner stage: thrust, but no flame.
                                flame.gameObject.SetActive(false);
                            }
                        }
                    }
                }
            }
        }

        if (exhaustAnchors.Count > 0)
            aircraft.gameObject.AddComponent<Cb43ThrustFxDriver>().Bind(
                exhaustAnchors.ToArray(),
                boundEngines.ToArray());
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
            aircraft, leftGear, parts["Sponson_L"], nodes,
            "LG_Main_Mount_L", "LG_Main_Strut_L", "LG_Main_Bogie_L",
            new[] { "Wheel_Main_Fwd_L", "Wheel_Main_Mid_L", "Wheel_Main_Aft_L" },
            new[] { ("GearDoor_Main_L", -95f), ("GearDoor_MainIn_L", +95f) },
            Cb43Domain.MainGear, isNose: false);
        RebindGear(
            aircraft, rightGear, parts["Sponson_R"], nodes,
            "LG_Main_Mount_R", "LG_Main_Strut_R", "LG_Main_Bogie_R",
            new[] { "Wheel_Main_Fwd_R", "Wheel_Main_Mid_R", "Wheel_Main_Aft_R" },
            new[] { ("GearDoor_Main_R", +95f), ("GearDoor_MainIn_R", -95f) },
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
        debris.size = new Vector3(isNose ? 1.10f : 1.90f, diameter, diameter + spacing);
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
        lg.extendedDrag = ownerPart.dragArea + (isNose ? 0.35f : 1.10f);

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
            ? hinge.parent.InverseTransformVector(root.TransformVector(new Vector3(0f, -0.08f, -0.35f)))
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
        {
            float wheelbase = nodes.TryGetValue("Wheel_Main_Fwd_L", out Transform fwd) && nodes.TryGetValue("Wheel_Main_Aft_L", out Transform aft)
                ? root.InverseTransformPoint(axle).z - root.InverseTransformPoint((fwd.position + aft.position) * 0.5f).z : 0f;
            mount.gameObject.AddComponent<Cb43NoseSteerLimiter>().Bind(lg, wheelbase, Cb43Domain.NoseGear.LoadShare, Cb43Domain.NoseSteerMaxDeg, Cb43Domain.WheelbaseM);
        }
    }

    internal static T EnsureEquipment<T>(Aircraft aircraft, Encyclopedia encyclopedia, string prefix = "CB43") where T : Component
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
            Debug.LogWarning("[" + prefix + "] No stock template available for " + typeof(T).Name);
            return null;
        }
        var host = new GameObject(prefix + "_" + typeof(T).Name);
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
                // Magazines on both sides of the fin root (180 cartridges).
                flare.ammo = 180;
                Transform lRoot = nodes.TryGetValue("VFin_Root_L", out Transform vl) && vl != null ? vl : aftPart.transform;
                Transform rRoot = nodes.TryGetValue("VFin_Root_R", out Transform vr) && vr != null ? vr : aftPart.transform;
                // A flare leaves along its transform's forward, and the fin roots face the nose.
                Transform Aim(Transform root, float side)
                {
                    Transform mouth = new GameObject("FlareMouth").transform;
                    mouth.SetParent(root, false);
                    mouth.rotation = Quaternion.LookRotation(aircraft.transform.TransformDirection(new Vector3(side * .45f, -.75f, -.5f)), aircraft.transform.up);
                    return mouth;
                }
                lRoot = Aim(lRoot, -1f);
                rRoot = Aim(rRoot, 1f);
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

    internal static void ApplyDurability(Cb43Domain.PartSpec spec, AeroPart part, AeroPart core, float factor)
    {
        part.hitPoints = 100f;
        if (part == core) return;
        ArmorProperties baseline = core.armorProperties ?? new ArmorProperties();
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
        // Areas follow the 762 m2 planform; the tailplane counts for half its 129 m2, because it flies in the wing's downwash,
        // which the game does not know. That puts the lift 3.0 m behind the balance point. Drag closes the M 0.92 dash with 4 x 232 kN at height.
        switch (name)
        {
            case "Fuselage_Mid": part.SetWingArea(95.0f); part.dragArea = 2.10f; part.streamlining = 1.25f; break;
            case "Fuselage_Fwd": part.SetWingArea(42.0f); part.dragArea = 0.80f; part.streamlining = 1.55f; break;
            case "Fuselage_Aft": part.SetWingArea(12.0f); part.dragArea = 0.55f; part.streamlining = 1.20f; break;
            case "WingGlove_L":
            case "WingGlove_R": part.SetWingArea(142.0f); part.dragArea = 1.05f; break;
            case "Nacelle_L":
            case "Nacelle_R": part.SetWingArea(45.0f); part.dragArea = 0.75f; break;
            case "Wing_L":
            case "Wing_R": part.SetWingArea(100.0f); part.dragArea = 0.95f; break;
            case "Flap_L":
            case "Flap_R": part.SetWingArea(21.0f); part.dragArea = 0.14f; break;
            case "Aileron_L":
            case "Aileron_R": part.SetWingArea(13.0f); part.dragArea = 0.09f; break;
            case "Spoiler_L":
            case "Spoiler_R": part.SetWingArea(10.0f); part.dragArea = 0.06f; break;
            case "VFin": part.SetWingArea(65.0f); part.dragArea = 0.55f; break;
            case "Rudder": part.SetWingArea(19.0f); part.dragArea = 0.13f; break;
            case "Tailplane_L":
            case "Tailplane_R": part.SetWingArea(13.0f); part.dragArea = 0.36f; break;
            case "Elevator_L":
            case "Elevator_R": part.SetWingArea(20.0f); part.dragArea = 0.12f; break;
            default: part.SetWingArea(0f); part.dragArea = 0f; break;
        }
    }

    private static bool IsControlSurface(string name) =>
        name == "Flap_L" || name == "Flap_R" ||
        name == "Aileron_L" || name == "Aileron_R" ||
        name == "Spoiler_L" || name == "Spoiler_R" ||
        name == "Elevator_L" || name == "Elevator_R" ||
        name == "Rudder";

    private static Quaternion ComputeAeroFrame(string name, Transform root)
    {
        switch (name)
        {
            case "Flap_R":
                return FrameFromHinge(root, new Vector3(+0.9119f, -0.0057f, -0.4104f), Vector3.up);
            case "Flap_L":
                return FrameFromHinge(root, new Vector3(+0.9119f, +0.0057f, +0.4104f), Vector3.up);
            case "Aileron_R":
                return FrameFromHinge(root, new Vector3(+0.9393f, -0.0352f, -0.3414f), Vector3.up);
            case "Aileron_L":
                return FrameFromHinge(root, new Vector3(+0.9393f, +0.0352f, +0.3414f), Vector3.up);
            case "Spoiler_R":
                return FrameFromHinge(root, new Vector3(+0.8839f, -0.0317f, -0.4667f), Vector3.up);
            case "Spoiler_L":
                return FrameFromHinge(root, new Vector3(+0.8839f, +0.0317f, +0.4667f), Vector3.up);
            case "Elevator_R":
                return FrameFromHinge(root, new Vector3(+0.9492f, +0.0593f, -0.3090f), Vector3.up);
            case "Elevator_L":
                return FrameFromHinge(root, new Vector3(+0.9492f, -0.0593f, +0.3090f), Vector3.up);
            case "VFin":
            case "Rudder":
                return FrameFromHinge(root, new Vector3(0f, +0.8986f, -0.4388f), Vector3.left);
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

    // A panel that opens at idle throttle, as the game's own air brakes do. The drag pulls on the heavy part it belongs to, not on its own joint.
    // Cb43SpoilerUpOnly holds the pivot in between flush.
    internal static Transform FitAirbrake(Transform hinge, AeroPart slowed, Aircraft aircraft, float drag, float angle)
    {
        Transform flush = new GameObject("Flush").transform, panel = new GameObject("Airbrake").transform;
        flush.SetParent(hinge, false);
        panel.SetParent(flush, false);
        Airbrake brake = hinge.gameObject.AddComponent<Airbrake>();
        brake.transforms = new[] { panel };
        brake.constraints = Array.Empty<UnityEngine.Animations.AimConstraint>();
        brake.part = slowed;
        brake.aircraft = aircraft;
        brake.dragAmount = drag;
        brake.maxAngle = angle;
        brake.openSpeed = 0.8f;
        return panel;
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
            case "Elevator_L":
            case "Elevator_R":
                surf.pitchRange = -28f;
                surf.servoSpeed = 70f;
                break;
            case "Rudder":
                surf.yawRange = -25f;
                surf.servoSpeed = 70f;
                break;
            case "Flap_L":
            case "Flap_R":
                surf.flap = true;
                surf.pitchRange = 24f;
                surf.servoSpeed = 14f;
                break;
            case "Aileron_L":
                surf.rollRange = -18f;
                surf.servoSpeed = 80f;
                break;
            case "Aileron_R":
                surf.rollRange = 18f;
                surf.servoSpeed = 80f;
                break;
            case "Spoiler_L":
                surf.rollRange = -30f;
                surf.servoSpeed = 80f;
                break;
            case "Spoiler_R":
                surf.rollRange = 30f;
                surf.servoSpeed = 80f;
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
            fbw.cornerSpeed = 150f;
            fbw.maxRollSpeed = 240f;
            fbw.maxRollAngularVel = 0.7f;
            fbw.rollTightness = 0.75f;
            fbw.rollTrimRate = 0.04f;
            fbw.maxPitchAngularVel = 0.35f;
            fbw.pFactorFast = 6.7f;
            fbw.dFactorFast = 1.2f;
            fbw.yawTightness = 1.4f;
            fbw.alphaLimiter = 14f;
            fbw.alphaLimiterStrength = 0.14f;
        }
        // With the donor's gains the AI wanders off the glide path and comes down short of the runway.
        aircraft.GetComponentInChildren<Autopilot>(true).forwardFlightController.pitchFlightPID = new PIDFactors(.15f, .02f, .06f);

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
}

internal sealed class Cb43SlatsAnimator : MonoBehaviour
{
    private static readonly Vector3 SlatAxisLeft = new Vector3(+0.8462f, +0.0214f, +0.5324f).normalized;
    private static readonly Vector3 SlatAxisRight = new Vector3(+0.8462f, -0.0214f, -0.5324f).normalized;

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
        bool wantDeploy = Cb43Domain.HighLiftOut(aircraft.speed, aircraft.gearDeployed);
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
    [SerializeField] private float rotationArm, lockDeg, steerBase;

    // The defaults are the VX-77's.
    internal void Bind(LandingGear leg, float wheelbaseM, float noseShare = .16f, float maxLockDeg = 48f, float steerWheelbaseM = 20.8f)
    {
        gear = leg;
        rotationArm = Cb43Domain.RotationAssistShare * noseShare * wheelbaseM;
        lockDeg = maxLockDeg;
        steerBase = steerWheelbaseM;
    }

    private void FixedUpdate()
    {
        if (gear == null || !gear.enabled || !gear.steering) return;
        RotationAssist.LiftNose(gear, rotationArm, 45f, 70f);
        gear.steeringLock = gear.compressionDistance > 0f && gear.foldAmount <= 0f
            ? Cb43Domain.NoseSteerLockDeg(gear.groundSpeed, lockDeg, steerBase)
            : 0f;
    }
}
