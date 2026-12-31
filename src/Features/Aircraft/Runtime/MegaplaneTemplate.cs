using System.Collections.Generic;
using System.IO;
using System;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

internal static class MegaplaneTemplate
{
    internal const string Key = "BS_Megaplane";
    internal static int LiveCount;
    internal static bool Is(Unit unit) => unit != null && unit.definition != null && unit.definition.jsonKey == Key;

    // Bumped when the prefab's networked shape changes (damageable parts, hardpoint sets): old and new peers never pair up.
    private const int NativeLayout = 10; // the longer hull with its stern air deck
    internal const int PrefabHash = 0x42534D50 + 4 * NativeLayout;
    internal const float Mass = 6500000f;
    internal static AircraftDefinition Definition { get; private set; }
    internal static string LastError { get; private set; }
    private static GameObject holder;
    private static bool building, failed;
    private static int failures;

    internal static void Register(Encyclopedia encyclopedia)
    {
        if (building || failed || encyclopedia == null || Encyclopedia.Lookup == null || encyclopedia.IndexLookup == null) return;
        if (!AssetStore.Has("BoscaliSummer.Megaplane.megaplane.bundle")) return;
        if (Encyclopedia.Lookup.ContainsKey(Key)) return;
        building = true;
        try
        {
            if (Definition == null) Definition = Build(encyclopedia);
            if (!encyclopedia.aircraft.Contains(Definition)) encyclopedia.aircraft.Add(Definition);
            ((INetworkDefinition)Definition).LookupIndex = encyclopedia.IndexLookup.Count;
            encyclopedia.IndexLookup.Add(Definition);
            Encyclopedia.Lookup.Add(Key, Definition);
            MegaplaneStores.RegisterSpecialMounts(encyclopedia);
            encyclopedia.aircraftAndVehiclesCache = null;
            var manager = GameAccess.NetworkManagerOrNull;
            if (manager != null && manager.ClientObjectManager != null)
                manager.ClientObjectManager.RegisterPrefab(Definition.unitPrefab.GetComponent<NetworkIdentity>());
            Debug.Log("[Megaplane] Registered " + Key + ", mass " + Definition.mass + " kg, " + Definition.width + " x " + Definition.length + " m");
        }
        catch (Exception e)
        {
            if (++failures >= 3) failed = true;
            LastError = e.ToString();
            Debug.LogError("[Megaplane] Registration failed: " + e);
        }
        finally { building = false; }
    }

    private static AeroPart FindPart(AeroPart[] parts, string name)
    {
        for (int i = 0; i < parts.Length; i++)
            if (parts[i].name == name) return parts[i];
        return null;
    }

    private static AircraftDefinition Build(Encyclopedia encyclopedia)
    {
        AircraftDefinition donor = null;
        for (int i = 0; i < encyclopedia.aircraft.Count; i++)
        {
            AircraftDefinition d = encyclopedia.aircraft[i];
            if (d != null && (d.jsonKey == "Darkreach" || d.unitName == "SFB-81 Darkreach")) { donor = d; break; }
        }
        if (donor == null) throw new InvalidOperationException("Darkreach donor aircraft not found");
        holder = new GameObject("MegaplaneTemplates");
        holder.SetActive(false);
        Object.DontDestroyOnLoad(holder);
        GameObject go = Object.Instantiate(donor.unitPrefab, holder.transform);
        go.name = Key;
        go.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        go.transform.localScale = Vector3.one;
        go.GetComponent<NetworkIdentity>().PrefabHash = PrefabHash;
        Aircraft aircraft = go.GetComponent<Aircraft>();
        AircraftDefinition definition = Object.Instantiate(donor);
        definition.name = Key;
        definition.jsonKey = Key;
        definition.code = "KY-44";
        definition.unitName = "KY-44 Groza";
        definition.value = 400f;
        definition.radarSize = 3f;
        definition.manpower = 12;
        definition.damageTolerance = MegaplaneDamageDomain.DamageTolerance;
        definition.spawnOffset = new Vector3(0, 18f, 0);
        definition.restRotation = Vector3.zero;

        Debug.Log("[Megaplane] donor role antiAir " + donor.roleIdentity.antiAir + " antiMissile " + donor.roleIdentity.antiMissile);
        definition.roleIdentity.antiMissile = 1f;
        definition.roleIdentity.antiAir = Mathf.Max(definition.roleIdentity.antiAir, .5f);
        // Every Groza station's target score is multiplied by this; without it the guns ignore ground units.
        definition.roleIdentity.antiSurface = 1f;
        definition.unitPrefab = go;
        // Full tanks alone bring it to Mass; the rest is for stores and cargo.
        definition.aircraftInfo = new AircraftInfo { emptyWeight = Mass * .8f, maxWeight = Mass * 1.08f, maxSpeed = MegaplaneFlight.MaxSpeed * 3.6f, stallSpeed = MegaplaneFlight.MinSpeed * 3.6f, maneuverability = 1f };
        definition.aircraftParameters = Object.Instantiate(donor.aircraftParameters);
        AircraftParameters p = definition.aircraftParameters;
        p.StatusDisplay = MegaplaneStatusDisplay.Build(p.StatusDisplay, holder.transform);
        Sprite icon = AssetStore.Sprite("BoscaliSummer.Megaplane.BS_Megaplane_Icon.png", 100f, 256 * 1024);
        if (icon != null) definition.mapIcon = icon;
        p.airfoils = donor.aircraftParameters.airfoils;
        p.name = Key + "_Parameters";
        p.aircraftName = definition.unitName;
        p.liveries = FactionCatalog.BuildLiveries(p, ("BDF", FactionCatalog.Bdf), ("PALA", FactionCatalog.Pala));
        p.aircraftGLimit = 1.5f;
        p.maxSpeed = MegaplaneFlight.MaxSpeed;
        p.cornerSpeed = 120f;
        p.turningRadius = 5000f;
        p.minimumRadarAlt = 300f;
        ((Unit)aircraft).definition = definition;

        AddIsland(go.transform, "body_F", null);
        AddIsland(go.transform, "hump", null);
        AddIsland(go.transform, "pod1_L", "engine_L");
        AddIsland(go.transform, "pod1_R", "engine_R");
        Transform model = MegaplaneArt.Build(go.transform);
        model.name = "MegaplaneVisuals";

        var envelope = new Bounds(Vector3.zero, Vector3.zero);
        foreach (MeshFilter mesh in model.GetComponentsInChildren<MeshFilter>(true))
        {
            Bounds bounds = mesh.sharedMesh.bounds;
            Vector3 origin = model.InverseTransformPoint(mesh.transform.position);
            envelope.Encapsulate(origin + bounds.min);
            envelope.Encapsulate(origin + bounds.max);
        }
        definition.width = envelope.size.x;
        definition.height = envelope.size.y;
        definition.length = envelope.size.z;
        var nodes = new Dictionary<string, Transform>();
        foreach (Transform t in model.GetComponentsInChildren<Transform>(true))
            if (!nodes.ContainsKey(t.name)) nodes.Add(t.name, t);

        foreach (string side in new[] { "L", "R" })
            if (nodes.ContainsKey("NoseAssist_" + side)) AddIsland(go.transform, "noseAssist_" + side, null);

        foreach (string island in new[] { "pod4_L", "pod4_R", "reactor", "coolant_L", "coolant_R" })
            AddIsland(go.transform, island, null);

        AeroPart center = go.GetComponent<AeroPart>();
        AeroPart[] goParts = go.GetComponentsInChildren<AeroPart>(true);
        float plateMass = center.mass * .008f;
        foreach (string side in new[] { "L", "R" })
        {
            AeroPart inner = FindPart(goParts, "gearbay_" + side);
            AeroPart flap = AddIsland(go.transform, "innerFlap_" + side, null);
            flap.mass = inner.mass * .09f;
            inner.mass -= flap.mass;
            AeroPart plate = AddIsland(go.transform, "hullPlate_" + side, null);
            plate.gameObject.AddComponent<MegaplaneForebodyPanel>().SetFace(side == "L" ? Vector3.left : Vector3.right);
            plate.mass = plateMass;
            center.mass -= plateMass;
        }

        AeroPart bridge = FindPart(goParts, "fuselage_F");
        float bridgeMass = bridge.mass;
        foreach (var section in MegaplaneForebodyPanel.Sections)
        {
            AeroPart skin = AddIsland(go.transform, section.name, null);
            skin.mass = bridgeMass * section.share;
            bridge.mass -= skin.mass;
            skin.gameObject.AddComponent<MegaplaneForebodyPanel>().SetFace(section.face);
        }
        // Seats, crew and eye sit further from the panel and higher than the bundle's layout: more knee room, a view over the glareshield.
        foreach (string seat in new[] { "pilot", "FlightDeck_SeatMount_Pilot", "FlightDeck_SeatMount_Copilot", "FlightDeck_Seat_Pilot", "FlightDeck_Seat_Copilot" })
            if (nodes.TryGetValue(seat, out Transform station)) station.position += go.transform.TransformVector(SeatShift);
        RefitAirframe(aircraft, model, nodes);
        SplitFragments(aircraft, nodes);
        ApplyArmorAndTanks(aircraft);
        GroupHitboxes(aircraft);
        MegaplaneCountermeasures.Install(aircraft, nodes);
        foreach (string side in new[] { "L", "R" })
            if (nodes.TryGetValue("NoseAssist_" + side, out Transform housing))
                housing.gameObject.AddComponent<MegaplaneNoseFan>().Bind(nodes, side);
        MegaplaneHoldLights.Install(aircraft, nodes);
        FitCockpit(aircraft, nodes);
        MegaplaneBridge.Install(aircraft, bridge, nodes);
        MegaplaneGlazing.Install(aircraft, donor.unitPrefab, nodes);
        var cockpitFittings = new List<Renderer>();
        if (!GameManager.IsHeadless) MegaplaneCrewSeats.Fit(encyclopedia, aircraft, nodes, cockpitFittings);
        MegaplaneLod.Install(nodes, cockpitFittings);
        definition.description = $"A fission-powered heavy aircraft with a {definition.width:0} m span, flown as a cargo lifter, " +
            "fighter carrier or destroyer. Fighters drop from the belly bay and the stern deck and come home in flight. " +
            "Starts airborne; at low speed lower the gear, add throttle and pull back.";
        MegaplaneGuns.Graft(encyclopedia, aircraft, nodes);
        MegaplaneBayTemplate.Build(encyclopedia, aircraft, nodes);
        go.AddComponent<MegaplaneBayOperations>();
        go.AddComponent<MegaplaneOutfit>();
        MegaplaneStores.Build(encyclopedia, aircraft, p, nodes);
        go.AddComponent<MegaplaneDefence>();
        go.AddComponent<MegaplaneFireControl>();
        definition.mass = Mass;
        go.GetComponent<Rigidbody>().mass = Mass;
        go.AddComponent<MegaplaneDamage>();
        go.AddComponent<MegaplaneAirframeSeams>();
        go.AddComponent<MegaplaneFx>();
        go.AddComponent<MegaplaneReactor>();
        go.AddComponent<MegaplaneFlight>();
        go.AddComponent<MegaplaneGear>();
        go.AddComponent<MegaplaneFans>();
        go.AddComponent<MegaplaneLivery>();
        go.AddComponent<MegaplaneSurfaces>();
        go.AddComponent<MegaplaneLights>();
        if (!GameManager.IsHeadless) go.AddComponent<MegaplaneRooms>();
        AirframeSound.Give(aircraft, "megaplane");
        return definition;
    }

    private static readonly Dictionary<string, string> Mapping = new Dictionary<string, string>
    {
        { "fuselage_F", "Fuselage_Cockpit" }, { "nose", "Fuselage_Cockpit" }, { "fuselage_R", "Fuselage_Aft" }, { "tail", "Fuselage_TailCone" },
        { "hstab", "Tailplane" }, { "intake_L", "Strongback_L" }, { "intake_R", "Strongback_R" },
        { "engine_L", "Wing_Root_L" }, { "engine_R", "Wing_Root_R" }, { "nacelle_L", "Pod_L2" }, { "nacelle_R", "Pod_R2" },
        { "gearbay_L", "Wing_Inner_L" }, { "gearbay_R", "Wing_Inner_R" }, { "wing1b_L", "Wing_Mid_L" }, { "wing1b_R", "Wing_Mid_R" },
        { "flap_L", "Pod_L3" }, { "flap_R", "Pod_R3" }, { "wing1a_L", "Flap_Outer_L" }, { "wing1a_R", "Flap_Outer_R" },
        { "wing2_L", "Wing_Outer_L" }, { "wing2_R", "Wing_Outer_R" }, { "wingtip_L", "Wing_Tip_L" }, { "wingtip_R", "Wing_Tip_R" },
        { "aileron_L", "Aileron_L" }, { "aileron_R", "Aileron_R" }, { "nozzle_L", "Boom_L" }, { "nozzle_R", "Boom_R" },
        { "vstab1_L", "Fin_L" }, { "vstab1_R", "Fin_R" }, { "vstab2_L", "Rudder_L" }, { "vstab2_R", "Rudder_R" },
        { "rudder_L", "Rudder_L" }, { "rudder_R", "Rudder_R" },
        { "body_F", "Fuselage_Forward" }, { "hump", "Fuselage_Hump" }, { "pod1_L", "Pod_L1" }, { "pod1_R", "Pod_R1" },
        { "noseAssist_L", "NoseAssist_L" }, { "noseAssist_R", "NoseAssist_R" },
        { "pod4_L", "Pod_L4" }, { "pod4_R", "Pod_R4" }, { "reactor", "ReactorCore" },
        { "coolant_L", "CoolantPack_L" }, { "coolant_R", "CoolantPack_R" },
        { "innerFlap_L", "Flap_Inner_L" }, { "innerFlap_R", "Flap_Inner_R" },
        { "hullPlate_L", "HullPlate_L" }, { "hullPlate_R", "HullPlate_R" },
        { "foreCheek_L", "ForeCheek_L" }, { "foreCheek_R", "ForeCheek_R" },
        { "bridgeCrown", "BridgeCrown" }, { "noseChin", "NoseChin" },
    };
    private static readonly Dictionary<string, string> ExtraArt = new Dictionary<string, string>();

    private static readonly HashSet<string> NoArt = new HashSet<string> { "nose", "vstab2_L", "vstab2_R" };

    private const float ScreenTilt = 20f;
    private const float BodySetback = .06f;
    private static readonly Vector3 SeatShift = new Vector3(0f, .10f, -.18f);

    private static void FitCockpit(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        Transform pilot = nodes["pilot"];

        // The donor hangs the eye on the pilot's head bone, which settles after spawn and tilted the view until the
        // next camera switch re-levelled it (CameraCockpitState.EnterState). Fix it to the cockpit instead.
        aircraft.cockpitViewPoint.SetParent(aircraft.cockpit.transform, false);
        aircraft.cockpitViewPoint.SetPositionAndRotation(pilot.TransformPoint(new Vector3(0f, .26f, .30f)), aircraft.cockpit.transform.rotation);
        aircraft.cockpitViewPoint.localScale = Vector3.one;
        // The eye sits ahead of the seated head (a closer, lower view of the panel than the donor's). The game hides the
        // pilot's own head only by its 0.2 m near plane, so from there a downward look met the mask hose and collar.
        // The crew sit back by the same amount, which puts both behind the camera again.
        foreach (Pilot crew in aircraft.GetComponentsInChildren<Pilot>(true))
            crew.transform.position -= aircraft.cockpit.transform.forward * BodySetback;

        aircraft.exteriorRenderers = Array.Empty<Renderer>();
        // The main panel leans back to face the eye (nomodkit mods/boscalisummer/aircraft/megaplane/tools/flightdeck.py TILT); sockets carry no rotation.
        foreach (string socket in new[] { "TacticalScreen", "SystemsScreen" })
            if (nodes.TryGetValue(socket, out Transform face)) face.localRotation = Quaternion.Euler(ScreenTilt, 0f, 0f);
        var displays = new List<Renderer>(15);
        var equipment = aircraft.GetComponentInChildren<global::Cockpit>(true);
        Renderer donor = equipment != null ? equipment.tacScreenRender : null;
        if (donor != null && donor.sharedMaterial != null)
        {
            // The game assigns a per-aircraft render texture to this renderer on
            // seat entry. Copying the prefab material alone leaves the new glass blank.
            equipment.tacScreenRender = BuildTacticalDisplay(donor, pilot, nodes);
            displays.Add(equipment.tacScreenRender);
            donor.enabled = false;
        }
        int panelLayer = donor != null ? donor.gameObject.layer : pilot.gameObject.layer;
        MegaplanePilotReadouts.Install(aircraft, nodes, displays, panelLayer);
        MegaplanePrimaryFlightDisplay.Install(aircraft, nodes, displays, panelLayer);
        aircraft.cockpitRenderers = displays.ToArray();
        MegaplaneGlassFeed.Install(aircraft, nodes, equipment != null ? equipment.tacScreenRender : null);
        MegaplanePilotControls.Install(aircraft, nodes);
    }

    private static Renderer BuildTacticalDisplay(Renderer donor, Transform pilot, Dictionary<string, Transform> nodes)
    {
        var face = new GameObject("GrozaTacticalDisplay");
        face.layer = donor.gameObject.layer;
        bool hasLocator = nodes.TryGetValue("TacticalScreen", out Transform locator);
        face.transform.SetParent(hasLocator ? locator : pilot, false);
        face.transform.localPosition = hasLocator ? new Vector3(0f, 0f, -.003f) : new Vector3(0f, -.52f, 1.126f);

        var mesh = new Mesh
        {
            name = "GrozaTacticalDisplay",
            vertices = new[] { new Vector3(-.186f, -.18f), new Vector3(-.186f, .18f), new Vector3(.186f, .18f), new Vector3(.186f, -.18f) },
            uv = new[] { new Vector2(0f, .28f), new Vector2(0f, 1f), new Vector2(.574f, 1f), new Vector2(.574f, .28f) },
            triangles = new[] { 0, 1, 2, 0, 2, 3 },
        };
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        face.AddComponent<MeshFilter>().sharedMesh = mesh;
        Renderer display = face.AddComponent<MeshRenderer>();
        display.sharedMaterial = donor.sharedMaterial;
        display.enabled = false;
        display.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        display.receiveShadows = false;
        return display;
    }

    private static AeroPart AddIsland(Transform root, string name, string parent)
    {
        AeroPart[] parts = root.GetComponentsInChildren<AeroPart>(true);
        AeroPart donor = FindPart(parts, "tail");
        Transform under = parent == null ? root : FindPart(parts, parent).transform;
        GameObject go = Object.Instantiate(donor.gameObject, under);
        go.name = name;
        go.layer = PhysicsLayers.Default;   // the donor's CockpitAndExternal is painted over the cabin by the cockpit camera, up to 5 m ahead of the eye
        for (int i = go.transform.childCount - 1; i >= 0; i--) Object.DestroyImmediate(go.transform.GetChild(i).gameObject);
        foreach (Component c in go.GetComponents<Component>())
            if (c is Collider || c is Renderer || c is MeshFilter || c is FuelTank || c is AudioSource || c is LODGroup) Object.DestroyImmediate(c);
        AeroPart part = go.GetComponent<AeroPart>();
        part.Joints = Array.Empty<PartJoint>();
        part.disintegrateObjects = Array.Empty<GameObject>();

        part.damageMaterial = new DamageMaterial();
        return part;
    }

    private static void RefitAirframe(Aircraft aircraft, Transform model, Dictionary<string, Transform> nodes)
    {
        Transform root = aircraft.transform;

        MeshFilter[] art = model.GetComponentsInChildren<MeshFilter>(true);
        AeroPart[] parts = root.GetComponentsInChildren<AeroPart>(true);
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            if (!r.transform.IsChildOf(model)) r.enabled = false;
        foreach (LODGroup lod in root.GetComponentsInChildren<LODGroup>(true)) Object.DestroyImmediate(lod);
        foreach (Collider c in root.GetComponentsInChildren<Collider>(true)) c.enabled = false;
        int Depth(Transform t) { int d = 0; for (; t != root; t = t.parent) d++; return d; }
        var ordered = new List<AeroPart>(parts.Length);
        for (int i = 0; i < parts.Length; i++)
            if (parts[i].gameObject != aircraft.gameObject) ordered.Add(parts[i]);
        ordered.Sort((a, b) => Depth(a.transform).CompareTo(Depth(b.transform)));

        Transform captain = aircraft.pilots[0].transform;
        if (!nodes.TryGetValue("FlightDeck_SeatMount_Pilot", out Transform captainSeat)) captainSeat = nodes["pilot"];
        Transform cockpit = FindPart(parts, "cockpit").transform;
        for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i < ordered.Count; i++)
            {
                AeroPart part = ordered[i];
                part.transform.rotation = root.rotation;
                if (Mapping.TryGetValue(part.name, out string node)) part.transform.position = nodes[node].position;
                else if (part.transform == cockpit) cockpit.position += captainSeat.position - captain.position;
            }

        if (aircraft.pilots.Length > 1 && aircraft.pilots[1] != null &&
            nodes.TryGetValue("FlightDeck_SeatMount_Copilot", out Transform copilotSeat))
            aircraft.pilots[1].transform.position = copilotSeat.position;
        float totalPartMass = 0f;
        foreach (AeroPart part in parts)
        {
            if (Mapping.TryGetValue(part.name, out string node) && !NoArt.Contains(part.name)) nodes[node].SetParent(part.transform, true);
            if (ExtraArt.TryGetValue(part.name, out string extra)) nodes[extra].SetParent(part.transform, true);
            part.centerOfLift = Vector3.zero;
            part.centerOfMass = null;
            part.SetWingArea(0f);
            if (part.Joints != null)
                foreach (PartJoint joint in part.Joints)
                    if (joint.anchor != null) joint.anchor.position = part.transform.position;
            totalPartMass += part.mass;
        }
        // The donor's pod camera mounts land inside the Groza hull and film its interior: move them just outside the airframe's bottom corners.
        TargetCam pod = aircraft.GetComponentInChildren<TargetCam>(true);
        if (pod != null)
        {
            var hull = new Bounds(Vector3.zero, Vector3.zero);
            foreach (MeshFilter mesh in art)
            {
                if (mesh.sharedMesh == null) continue;
                Bounds b = mesh.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                    hull.Encapsulate(root.InverseTransformPoint(mesh.transform.TransformPoint(b.center +
                        Vector3.Scale(b.extents, new Vector3((i & 1) * 2 - 1, (i >> 1 & 1) * 2 - 1, (i >> 2) * 2 - 1)))));
            }
            if (pod.camMountForward != null) pod.camMountForward.position = root.TransformPoint(0f, hull.min.y - .3f, hull.max.z + .3f);
            if (pod.camMountRear != null) pod.camMountRear.position = root.TransformPoint(0f, hull.min.y - .3f, hull.min.z - .3f);
        }
        float scale = Mass / totalPartMass;
        foreach (AeroPart part in parts)
        {
            part.mass *= scale;
            part.baseMass = part.mass;
        }
        int hitboxes = 0;
        foreach (MeshFilter mesh in art)
        {
            AeroPart owner = mesh.GetComponentInParent<AeroPart>(true);

            if (mesh.name == "Fuselage_Center" || mesh.name == "Fuselage_Cockpit")
            {   // hollow shells: the ReactorHull_ and ForeHullProxy_ pieces below stand in for them
                if (mesh.TryGetComponent(out MeshCollider shell)) Object.DestroyImmediate(shell);
                continue;
            }
            if (mesh.name.StartsWith("ReactorHull_", StringComparison.Ordinal) ||
                mesh.name.StartsWith("ForeHullProxy_", StringComparison.Ordinal))
                Object.DestroyImmediate(mesh.GetComponent<MeshRenderer>());

            // The bundle gives every mesh a disabled collider on a small convex hull (MegaplaneAuthor.Hull): cooking the
            // render mesh instead hitched the first spawn and left PhysX with partial hulls past its 256-polygon limit.
            MeshCollider collider = mesh.GetComponent<MeshCollider>();
            if (owner == null || mesh.name == "Dorsal_ServiceTrunks" || mesh.name == "CrownArray" ||
                mesh.name.Contains("Canopy") || mesh.name.StartsWith("Int_") || mesh.name.StartsWith("FlightDeck_") ||
                mesh.name.StartsWith("Detail_") || mesh.name.StartsWith("Det_lights_") || mesh.name.StartsWith("CruiseRack_") ||
                mesh.name.StartsWith("GrozaWingBay_") || mesh.name.StartsWith("WingBayDoor_") || mesh.name.StartsWith("WingBayIndicator_") ||
                mesh.name.StartsWith("LiftFan_") || mesh.name.StartsWith("LiftShut_") ||
                mesh.name.StartsWith("AirDeck_") || mesh.name.StartsWith("Hold_") && mesh.name != "Hold_Floor")
            {
                if (collider != null) Object.DestroyImmediate(collider);
                continue;
            }
            if (collider == null)
            {   // too few distinct corners for a hull: the render mesh, as before
                collider = mesh.gameObject.AddComponent<MeshCollider>();
                collider.sharedMesh = mesh.sharedMesh;
                collider.convex = true;
            }
            collider.enabled = true;
            hitboxes++;
            mesh.gameObject.layer = owner.gameObject.layer;
            mesh.gameObject.AddComponent<MegaplaneHitbox>().Owner = owner;
        }
        Debug.Log("[Megaplane] " + hitboxes + " hull colliders");
    }

    // Breakaway pieces cut from existing art: spoilers, fairings, tracks, strakes and caps become sections of their
    // own that hang off their host section ({s} = L and R). A local wound weakens the
    // individual attachment. An intact piece stays on its host when the host separates.
    private static readonly (string island, string host, string mesh)[] Fragments =
    {
        ("rootFairing_{s}", "engine_{s}", "Fairing_WingRootUp_{s}"), ("loopTrunk_{s}", "engine_{s}", "LoopTrunk_{s}"),
        ("spoilerIn1_{s}", "engine_{s}", "Spoiler_Inner_1_{s}"),
        ("flapTracksIn_{s}", "gearbay_{s}", "FlapTracks_Inner_{s}"), ("hingeIn_{s}", "gearbay_{s}", "HingeFairing_Inner_{s}"),
        ("spoilerIn2_{s}", "gearbay_{s}", "Spoiler_Inner_2_{s}"), ("spoilerIn3_{s}", "gearbay_{s}", "Spoiler_Inner_3_{s}"),
        ("flapTracksMid_{s}", "wing1b_{s}", "FlapTracks_Mid_{s}"), ("hingeMid_{s}", "wing1b_{s}", "HingeFairing_Mid_{s}"),
        ("spoilerMid1_{s}", "wing1b_{s}", "Spoiler_Mid_1_{s}"), ("spoilerMid2_{s}", "wing1b_{s}", "Spoiler_Mid_2_{s}"),
        ("spoilerMid3_{s}", "wing1b_{s}", "Spoiler_Mid_3_{s}"), ("spoilerMid4_{s}", "wing1b_{s}", "Spoiler_Mid_4_{s}"),
        ("flapTracksOut_{s}", "wing2_{s}", "FlapTracks_Outer_{s}"), ("hingeOut_{s}", "wing2_{s}", "HingeFairing_Outer_{s}"),
        ("fence_{s}", "wing2_{s}", "WingFence_Outer_{s}"),
        ("boomFillet_{s}", "nozzle_{s}", "BoomFillet_{s}"), ("tailCap_{s}", "hstab", "TailCap_{s}"),
        ("aftStrake_{s}", "fuselage_R", "Aft_Strake_{s}"), ("aftGunFairing_{s}", "fuselage_R", "GunFairing_A_{s}"),
        ("apuExhaust_{s}", "fuselage_R", "APU_Exhaust_{s}"), ("foreStrake_{s}", "body_F", "Strake_Fuselage_Forward_{s}"),
        ("cockpitStrake_{s}", "fuselage_F", "Strake_Fuselage_Cockpit_{s}"), ("foreGunFairing_{s}", "fuselage_F", "GunFairing_F_{s}"),
        ("elevator", "hstab", "Elevator"),
    };

    private static void SplitFragments(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        Transform root = aircraft.transform;
        static float Volume(MeshFilter m)
        {
            Vector3 s = Vector3.Scale(m.sharedMesh.bounds.size, m.transform.lossyScale);
            return Mathf.Max(Mathf.Abs(s.x), .5f) * Mathf.Max(Mathf.Abs(s.y), .5f) * Mathf.Max(Mathf.Abs(s.z), .5f);
        }
        foreach ((string island, string host, string mesh) in Fragments)
            foreach (string side in mesh.Contains("{s}") ? new[] { "L", "R" } : new[] { "" })
            {
                if (!nodes.TryGetValue(mesh.Replace("{s}", side), out Transform art) || !art.TryGetComponent(out MeshFilter mf) ||
                    mf.sharedMesh == null || art.GetComponent<MegaplaneHitbox>() == null) continue;
                AeroPart owner = art.GetComponentInParent<AeroPart>(true);
                string hostName = host.Replace("{s}", side);
                if (owner == null || owner.name != hostName) continue;
                float hostVolume = 0f;
                foreach (MegaplaneHitbox h in owner.GetComponentsInChildren<MegaplaneHitbox>(true))
                    if (h.Owner == owner) hostVolume += Volume(h.GetComponent<MeshFilter>());
                AeroPart piece = AddIsland(root, island.Replace("{s}", side), hostName);
                piece.transform.SetPositionAndRotation(art.TransformPoint(mf.sharedMesh.bounds.center), root.rotation);
                art.SetParent(piece.transform, true);
                piece.mass = owner.mass * Mathf.Clamp(Volume(mf) / Mathf.Max(hostVolume, 1f), .01f, .25f);
                owner.mass -= piece.mass;
                owner.baseMass = owner.mass;
                piece.baseMass = piece.mass;
                piece.gameObject.AddComponent<MegaplaneFragment>();
            }
        // A split can carry child meshes along: every hitbox belongs to the section above it.
        foreach (MegaplaneHitbox hitbox in root.GetComponentsInChildren<MegaplaneHitbox>(true))
        {
            hitbox.Owner = hitbox.transform.parent.GetComponentInParent<AeroPart>(true);
            hitbox.gameObject.layer = hitbox.Owner.gameObject.layer;
        }
    }

    private static void ApplyArmorAndTanks(Aircraft aircraft)
    {
        foreach (AeroPart part in aircraft.GetComponentsInChildren<AeroPart>(true))
        {
            if (part == null) continue;
            bool isRoot = part.gameObject == aircraft.gameObject;
            bool isFragment = part.GetComponent<MegaplaneFragment>() != null;
            bool isForebody = part.GetComponent<MegaplaneForebodyPanel>() != null;
            MegaplaneArmorSpec spec = MegaplaneDamageDomain.ClassifyPart(part.name, isRoot, isFragment, isForebody);
            var armor = new ArmorProperties
            {
                pierceArmor = spec.PierceArmor,
                pierceTolerance = spec.PierceTolerance,
                blastArmor = spec.BlastArmor,
                blastTolerance = spec.BlastTolerance,
                fireArmor = spec.FireArmor,
                fireTolerance = spec.FireTolerance,
                overpressureLimit = spec.OverpressureLimit,
            };
            if (GameRefs.NativeCore.UnitPartArmorPropertiesRef != null)
                GameRefs.NativeCore.UnitPartArmorPropertiesRef(part) = armor;
        }

        // Donor Darkreach tanks ignite at 2..10 pierce/blast; use Mercator thresholds so grazes do not flash-ignite.
        foreach (FuelTank tank in aircraft.GetComponentsInChildren<FuelTank>(true))
        {
            if (tank == null) continue;
            tank.ignitionPierceMin = MegaplaneDamageDomain.FuelIgnitionPierceMin;
            tank.ignitionPierceMax = MegaplaneDamageDomain.FuelIgnitionPierceMax;
            tank.ignitionBlastMin = MegaplaneDamageDomain.FuelIgnitionBlastMin;
            tank.ignitionBlastMax = MegaplaneDamageDomain.FuelIgnitionBlastMax;
        }
    }

    private static void GroupHitboxes(Aircraft aircraft)
    {
        var groups = new Dictionary<AeroPart, List<MegaplaneHitbox>>();
        foreach (MegaplaneHitbox hitbox in aircraft.GetComponentsInChildren<MegaplaneHitbox>(true))
        {
            if (!groups.TryGetValue(hitbox.Owner, out List<MegaplaneHitbox> list))
                groups[hitbox.Owner] = list = new List<MegaplaneHitbox>();
            list.Add(hitbox);
        }
        foreach (KeyValuePair<AeroPart, List<MegaplaneHitbox>> group in groups)
        {
            MegaplaneDamageGroup shared = group.Key.gameObject.AddComponent<MegaplaneDamageGroup>();
            float share = 1f / group.Value.Count;
            for (int i = 0; i < group.Value.Count; i++)
            {
                group.Value[i].Group = shared;
                group.Value[i].BlastShare = share;
            }
        }
    }
}

internal sealed class MegaplaneHitbox : MonoBehaviour, IDamageable
{
    internal readonly struct FragContext
    {
        internal readonly bool Active;
        internal readonly Vector3 Origin;
        internal readonly float BlastPower;
        internal readonly float Distance;

        internal FragContext(bool active, Vector3 origin, float blastPower, float distance)
        {
            Active = active;
            Origin = origin;
            BlastPower = blastPower;
            Distance = distance;
        }
    }

    private static FragContext currentFrag;

    internal static FragContext PushFragContext(Vector3 origin, float blastPower, float distance)
    {
        FragContext previous = currentFrag;
        currentFrag = new FragContext(true, origin, blastPower, distance);
        return previous;
    }

    internal static void PopFragContext(FragContext previous) => currentFrag = previous;

    [SerializeField] internal AeroPart Owner;
    [SerializeField] internal MegaplaneDamageGroup Group;
    [SerializeField] internal float BlastShare = 1f;

    public void TakeDamage(float pierce, float blast, float affected, float fire, float impact, PersistentID dealer)
    {
        if (Owner == null) return;
        bool areaOnly = pierce == 0f && impact == 0f;
        if (areaOnly && fire > 0f && blast == 0f)
        {
            // Fire spheres hit every collider inside the radius each tick; apply once per section per frame.
            if (Group != null && !Group.AcceptFire()) return;
            Owner.TakeDamage(0f, 0f, affected, fire, 0f, dealer);
        }
        else if (areaOnly && blast > 0f && fire == 0f)
        {
            if (currentFrag.Active)
            {
                ArmorProperties armor = Owner.GetArmorProperties();
                float blastArmor = armor != null ? armor.blastArmor : 0f;
                float ownerAffected = MegaplaneDamageDomain.ComputeBlastAffected(
                    currentFrag.Distance, currentFrag.BlastPower, Owner.GetAverageRadius(), blastArmor);
                float effectiveBlast = blast * ownerAffected;
                float delta = Group != null ? Group.AcceptFragBlast(currentFrag.Origin, effectiveBlast) : effectiveBlast;
                if (delta <= 0f) return;
                Owner.TakeDamage(0f, delta, 1f, 0f, 0f, dealer);
            }
            else
            {
                // Nuclear / large-bomb Shockwave crosses an AeroPart's sub-colliders across a short wave window;
                // take only the peak hit per section instead of multiplying by sub-collider count.
                float effectiveBlast = blast * affected;
                float delta = Group != null ? Group.AcceptShockwaveBlast(effectiveBlast) : effectiveBlast;
                if (delta <= 0f) return;
                Owner.TakeDamage(0f, delta, 1f, 0f, 0f, dealer);
            }
        }
        else
        {
            // Cannons (pierce), lasers (blast + fire on a single hit point), and raw impact land natively.
            Owner.TakeDamage(pierce, blast, affected, fire, impact, dealer);
        }

        if (damage == null && Owner.parentUnit != null) damage = Owner.parentUnit.GetComponent<MegaplaneDamage>();
        if (damage != null) damage.AfterHit(Owner);
    }

    private MegaplaneDamage damage;

    public void ApplyDamage(float pierce, float blast, float fire, float impact)
    {
        if (Owner != null) Owner.ApplyDamage(pierce, blast, fire, impact);
    }

    public void TakeShockwave(Vector3 origin, float overpressure, float blastPower)
    {
        if (Owner != null && (Group == null || Group.AcceptShockwave(origin)))
            Owner.TakeShockwave(origin, overpressure, blastPower);
    }

    public void Break(Vector3 velocity, Vector3 relativePos)
    {
        if (Owner != null) Owner.Break(velocity, relativePos);
    }

    public ArmorProperties GetArmorProperties() => Owner != null ? Owner.GetArmorProperties() : default;
    public Unit GetUnit() => Owner != null ? Owner.GetUnit() : null;
    public float GetMass() => Owner != null ? Owner.GetMass() : 0f;
    public Transform GetTransform() => Owner != null ? Owner.GetTransform() : transform;
}

internal sealed class MegaplaneDamageGroup : MonoBehaviour
{
    private const float ShockwaveWindowSeconds = 0.25f;

    private int lastFrame = -1;
    private Vector3 lastOrigin;
    private int lastFireFrame = -1;
    private int lastFragFrame = -1;
    private Vector3 lastFragOrigin;
    private float peakFragBlast;
    private float lastShockTime = float.NegativeInfinity;
    private float peakShockBlast;

    internal bool AcceptShockwave(Vector3 origin)
    {
        if (lastFrame == Time.frameCount && lastOrigin == origin) return false;
        lastFrame = Time.frameCount;
        lastOrigin = origin;
        return true;
    }

    internal bool AcceptFire()
    {
        if (lastFireFrame == Time.frameCount) return false;
        lastFireFrame = Time.frameCount;
        return true;
    }

    internal float AcceptFragBlast(Vector3 origin, float effectiveBlast)
    {
        if (lastFragFrame != Time.frameCount || (origin - lastFragOrigin).sqrMagnitude > 1e-4f)
        {
            lastFragFrame = Time.frameCount;
            lastFragOrigin = origin;
            peakFragBlast = 0f;
        }
        return MegaplaneDamageDomain.ComputeBlastDelta(peakFragBlast, effectiveBlast, out peakFragBlast);
    }

    internal float AcceptShockwaveBlast(float effectiveBlast)
    {
        float now = Time.time;
        if (now - lastShockTime > ShockwaveWindowSeconds)
        {
            lastShockTime = now;
            peakShockBlast = 0f;
        }
        return MegaplaneDamageDomain.ComputeBlastDelta(peakShockBlast, effectiveBlast, out peakShockBlast);
    }
}

internal static class MegaplaneLod
{
    private sealed class Levels
    {
        internal readonly List<Renderer> Near = new List<Renderer>();
        internal readonly List<Renderer> Far = new List<Renderer>();
    }

    private static readonly string[] InteriorPrefixes =
    {
        "FlightDeck_", "GrozaDeck", "Hold_", "Int_", "FighterBay_", "Detail_FighterBay_", "Detail_Bay_",
        "Detail_ForeBay_", "Detail_HullServiceBay_", "GearWell_", "Trapeze", "CoolantPack_", "ReactorHull_",
        "CruiseRack_"
    };

    private static bool Inside(string name)
    {
        if (name == "ReactorCore" || name == "Detail_ReactorWell") return true;
        // The recovery car and its boom work outside the hull; the rest of the air deck stays in its room.
        if (name.StartsWith("AirDeck_", StringComparison.Ordinal)) return !name.StartsWith("AirDeck_Car", StringComparison.Ordinal) && !name.StartsWith("AirDeck_Boom", StringComparison.Ordinal);
        for (int i = 0; i < InteriorPrefixes.Length; i++)
            if (name.StartsWith(InteriorPrefixes[i], StringComparison.Ordinal)) return true;
        return false;
    }

    internal static void FitCargoBerth(Transform berth, GameObject mount)
    {
        berth.TryGetComponent(out LODGroup group);
        if (mount == null)
        {
            if (group != null) group.SetLODs(Array.Empty<LOD>());
            return;
        }
        AeroPart owner = berth.GetComponentInParent<AeroPart>(true);
        Transform room = owner != null ? owner.transform.Find("GrozaInteriorLOD") : null;
        if (room == null || !room.TryGetComponent(out LODGroup roomLod)) return;
        Renderer[] mountRenderers = mount.GetComponentsInChildren<Renderer>(true);
        var models = new List<Renderer>(mountRenderers.Length);
        var hidden = new HashSet<Renderer>();
        if (group == null) group = berth.gameObject.AddComponent<LODGroup>();
        // Some stock cargo mounts include lower-detail duplicates. Only the
        // mounted instance is in this hierarchy; release spawns a fresh unit.
        foreach (LODGroup donor in mount.GetComponentsInChildren<LODGroup>(true))
        {
            LOD[] levels = donor.GetLODs();
            if (levels.Length == 0) continue;
            donor.enabled = false;
            var lod0 = new HashSet<Renderer>(levels[0].renderers);
            for (int l = 1; l < levels.Length; l++)
            {
                Renderer[] rl = levels[l].renderers;
                if (rl == null) continue;
                for (int rIdx = 0; rIdx < rl.Length; rIdx++)
                {
                    Renderer low = rl[rIdx];
                    if (low != null && !lod0.Contains(low))
                    {
                        low.forceRenderingOff = true;
                        hidden.Add(low);
                    }
                }
            }
        }
        for (int i = 0; i < mountRenderers.Length; i++)
        {
            Renderer r = mountRenderers[i];
            if (r != null && !hidden.Contains(r)) models.Add(r);
        }
        float threshold = roomLod.GetLODs()[0].screenRelativeTransitionHeight;
        group.SetLODs(new[] { new LOD(threshold, models.ToArray()) });
        group.localReferencePoint = berth.InverseTransformPoint(room.TransformPoint(roomLod.localReferencePoint));
        group.size = roomLod.size * room.lossyScale.x / berth.lossyScale.x;
    }

    internal static void Install(Dictionary<string, Transform> nodes, List<Renderer> cockpitFittings)
    {
        var islands = new Dictionary<AeroPart, Levels>();
        var originals = new Dictionary<string, Levels>();
        foreach (KeyValuePair<string, Transform> node in nodes)
        {
            if (!node.Value.TryGetComponent(out MeshRenderer renderer)) continue;
            if (MegaplaneLights.IsFixture(node.Key) || node.Key.StartsWith("LiftGlow_", StringComparison.Ordinal)) continue;
            AeroPart owner = node.Value.GetComponentInParent<AeroPart>(true);
            if (owner == null) continue;
            if (!islands.TryGetValue(owner, out Levels levels)) islands.Add(owner, levels = new Levels());
            // Exclude Glass_Canopy from LOD0 so LODGroup does not overwrite Aircraft.SetCockpitRenderers in cockpit view,
            // while still keeping it in originals so GrozaLOD_Glass_Canopy mounts on LOD1.
            if (node.Key != "Glass_Canopy") levels.Near.Add(renderer);
            originals.Add(node.Key, levels);
        }
        foreach (Transform lod in MegaplaneArt.Prefab("GrozaLOD").transform)
        {
            string name = lod.name.Substring("GrozaLOD_".Length);
            if (!originals.TryGetValue(name, out Levels levels)) throw new InvalidDataException("Unowned Groza distant mesh " + name);
            Transform pivot = nodes[name];
            GameObject go = Object.Instantiate(lod.gameObject, pivot, false);
            go.name = lod.name;
            go.layer = pivot.gameObject.layer;
            levels.Far.Add(go.GetComponent<MeshRenderer>());
        }
        if (originals.TryGetValue("Fuselage_Cockpit", out Levels cockpit))
        {
            MegaplaneDeckMesh.Batch(nodes, cockpit.Near);
            cockpit.Near.AddRange(cockpitFittings);
        }
        var interiorList = new List<Renderer>();
        var shellList = new List<Renderer>();
        int joined = 0;
        foreach (KeyValuePair<AeroPart, Levels> island in islands)
        {
            Transform pivot = island.Key.transform;
            var group = pivot.gameObject.AddComponent<LODGroup>();
            var levels = island.Value;
            interiorList.Clear();
            shellList.Clear();
            for (int i = 0; i < levels.Near.Count; i++)
            {
                Renderer r = levels.Near[i];
                if (Inside(r.name) || cockpitFittings.Contains(r)) interiorList.Add(r);
                else shellList.Add(r);
            }
            MeshRenderer whole = Join(pivot, levels.Far);
            if (whole != null) joined++;
            group.SetLODs(whole == null
                ? new[] { new LOD(.14f, shellList.ToArray()), new LOD(.0001f, levels.Far.ToArray()) }
                : new[] { new LOD(.14f, shellList.ToArray()), new LOD(.07f, levels.Far.ToArray()), new LOD(.0001f, new Renderer[] { whole }) });
            group.RecalculateBounds();
            group.size = 342f;
            if (interiorList.Count == 0) continue;

            // Share the shell's reference point so a distant camera always culls the room first.
            var room = new GameObject("GrozaInteriorLOD").AddComponent<LODGroup>();
            room.transform.SetParent(pivot, false);
            room.SetLODs(new[] { new LOD(.25f, interiorList.ToArray()) });
            room.localReferencePoint = group.localReferencePoint;
            room.size = 130f;
        }
        Debug.Log("[Megaplane] farthest view: " + joined + " joined meshes");
    }

    // Past a few kilometres nothing on the ship is seen to move, so each section becomes one mesh in one paint: a draw a section
    // instead of one for every door, flap and leg.
    private static MeshRenderer Join(Transform pivot, List<Renderer> far)
    {
        var pieces = new List<CombineInstance>();
        Material paint = null;
        foreach (Renderer r in far)
        {
            if (r.name == "GrozaLOD_CrownArray") continue;   // only there while the big radar is fitted
            Material[] mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
            {
                if (mats[i] == null || mats[i].name != MegaplaneArt.Skin) continue;
                paint = mats[i];
                pieces.Add(new CombineInstance
                {
                    mesh = r.GetComponent<MeshFilter>().sharedMesh, subMeshIndex = i, transform = pivot.worldToLocalMatrix * r.transform.localToWorldMatrix,
                });
            }
        }
        if (paint == null) return null;
        var mesh = new Mesh { name = "GrozaFar_" + pivot.name };
        mesh.CombineMeshes(pieces.ToArray(), true, true);
        mesh.UploadMeshData(true);
        var go = new GameObject(mesh.name) { layer = pivot.gameObject.layer };
        go.transform.SetParent(pivot, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = paint;
        return renderer;
    }
}

internal static class MegaplaneWreckArt
{
    private static Transform fractures;

    internal static void Add(Transform nativeArtFrame, string artNode, bool foreExposed, bool aftExposed)
    {
        if (!foreExposed && !aftExposed) return;
        if (fractures == null)
        {
            Transform prefab = MegaplaneTemplate.Definition.unitPrefab.transform;
            fractures = MegaplaneArt.BuildWreck(prefab.parent);
            fractures.gameObject.SetActive(false);
        }
        if (foreExposed) Attach(nativeArtFrame, artNode + "__Fore");
        if (aftExposed) Attach(nativeArtFrame, artNode + "__Aft");
    }

    private static void Attach(Transform frame, string name)
    {
        Transform source = fractures.Find(name);
        if (source != null)
        {
            Transform instance = Object.Instantiate(source, frame, false);
            instance.name = name;
        }
    }
}

internal static class MegaplaneCountermeasures
{
    private const int FlareCapacity = 480;
    private const float FlareInterval = .32f;
    private const float FlareVelocity = 42f;

    internal static void Install(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        FlareEjector[] flares = aircraft.GetComponentsInChildren<FlareEjector>(true);
        ChaffEjector[] chaff = aircraft.GetComponentsInChildren<ChaffEjector>(true);
        if (flares.Length == 0 && chaff.Length == 0) return;

        AeroPart bow = nodes["Fuselage_Forward"].GetComponentInParent<AeroPart>(true);
        AeroPart stern = nodes["Fuselage_Aft"].GetComponentInParent<AeroPart>(true);

        Vector3 bowPosition = new Vector3(16f, -8.4f, 40f);   // on the side of the gear housing
        Vector3 sternPosition = new Vector3(14f, -6.85f, -53.2f);
        Vector3 bowDirection = new Vector3(.84f, -.48f, -.25f);
        Vector3 sternDirection = new Vector3(.43f, -.35f, -.83f);
        Transform bowLeft = Outlet(aircraft.transform, bow, "Bow", -1, bowPosition, bowDirection);
        Transform bowRight = Outlet(aircraft.transform, bow, "Bow", 1, bowPosition, bowDirection);
        Transform sternLeft = Outlet(aircraft.transform, stern, "Stern", -1, sternPosition, sternDirection);
        Transform sternRight = Outlet(aircraft.transform, stern, "Stern", 1, sternPosition, sternDirection);

        var flarePoints = new[]
        {
            new FlareEjector.EjectionPoint { part = bow, transform = bowLeft },
            new FlareEjector.EjectionPoint { part = bow, transform = bowRight },
            new FlareEjector.EjectionPoint { part = stern, transform = sternLeft },
            new FlareEjector.EjectionPoint { part = stern, transform = sternRight },
        };
        foreach (FlareEjector ejector in flares)
        {
            ejector.ejectionPoints = flarePoints;
            ejector.flareDoors = Array.Empty<FlareEjector.FlareDoor>();
            ejector.ammo = FlareCapacity;
            ejector.ejectionGrouping = flarePoints.Length;
            ejector.ejectionInterval = FlareInterval;
            ejector.ejectionVelocity = FlareVelocity;
        }

        var chaffPoints = new[]
        {
            new ChaffEjector.EjectionPoint { part = stern, transform = sternLeft },
            new ChaffEjector.EjectionPoint { part = stern, transform = sternRight },
        };
        foreach (ChaffEjector ejector in chaff)
        {
            ejector.ejectionPoints = chaffPoints;
            ejector.flareDoors = Array.Empty<ChaffEjector.ChaffDoor>();
        }
    }

    private static Transform Outlet(Transform root, AeroPart owner, string bank, int side, Vector3 position, Vector3 direction)
    {
        var outlet = new GameObject("GrozaCountermeasure_" + bank + (side < 0 ? "_L" : "_R")).transform;
        outlet.SetParent(owner.transform, false);
        position.x *= side;
        direction.x *= side;
        outlet.SetPositionAndRotation(root.TransformPoint(position), root.rotation * Quaternion.LookRotation(direction));
        return outlet;
    }
}
