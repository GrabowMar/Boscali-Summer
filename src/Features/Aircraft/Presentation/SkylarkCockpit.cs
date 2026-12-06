using System.Collections.Generic;
using System.Reflection;
using System;
using UnityEngine.Rendering;
using UnityEngine.UI;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using HarmonyLib;
using TMPro;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

using Cockpit = global::Cockpit;

internal static class SkylarkCockpit
{
    // Seated pilot body's helmet eye in the cockpit frame; the view point and eye-relative cockpit placements use it.
    // The seat, pilot and eye sit SeatAft further back than the pack places them, for knee room to the panel and stick.
    internal const float SeatAft = .06f;
    internal static readonly Vector3 EyePoint = new Vector3(0f, .667f, 1.239f - SeatAft);

    internal static void Refit(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        Cockpit cockpit = aircraft.GetComponentInChildren<Cockpit>(true);
        UnitPart cockpitPart = nodes["Fuselage_Cockpit"].GetComponentInParent<UnitPart>(true);
        if (cockpit == null || cockpitPart == null || aircraft.pilots.Length == 0)
            throw new InvalidOperationException("Skylark requires the native cockpit, damage part and pilot.");
        aircraft.cockpit = cockpitPart;
        RefitDash(aircraft, nodes);

        Vector3 aft = -aircraft.transform.forward * (SeatAft * SkylarkTemplate.Scale / 1.15f);
        var seatParts = new List<Transform>(4);
        foreach (string sName in new[] { "EjectionSeat", "Seat_Pedestal", "pilot", "pilot_R" })
            if (nodes.TryGetValue(sName, out Transform foundPart)) seatParts.Add(foundPart);
        for (int i = 0; i < seatParts.Count; i++)
        {
            Transform part = seatParts[i];
            bool nested = false;
            for (int j = 0; j < seatParts.Count; j++)
                if (i != j && part.IsChildOf(seatParts[j])) { nested = true; break; }
            if (!nested) part.position += aft;
        }

        Pilot pilot = aircraft.pilots[0];

        Pilot[] crew = nodes.ContainsKey("pilot_R") && aircraft.pilots.Length >= 2
            ? new[] { aircraft.pilots[0], aircraft.pilots[1] }
            : new[] { pilot };
        for (int i = crew.Length; i < aircraft.pilots.Length; i++)
            aircraft.pilots[i].gameObject.SetActive(false);
        aircraft.pilots = crew;
        for (int seat = 0; seat < crew.Length; seat++)
        {
            Transform anchor = nodes[seat == 0 ? "pilot" : "pilot_R"];
            Pilot member = crew[seat];
            member.transform.SetParent(anchor, false);
            member.transform.SetPositionAndRotation(anchor.position, aircraft.transform.rotation);
            member.aircraft = aircraft;
            member.unitPart = cockpitPart;
            if (member.pilotCollider != null) member.pilotCollider.enabled = true;
            foreach (Renderer renderer in member.GetComponentsInChildren<Renderer>(true)) renderer.enabled = true;
        }
        aircraft.cockpitViewPoint = nodes["CamPoint"];
        aircraft.cockpitViewPoint.rotation = aircraft.transform.rotation;
        // The pack's CamPoint (y .6325) is 3.5 cm under the seated pilot body's helmet eye (y .667, .73 above the pelvis); using the
        // body's eye keeps the view, the over-nose line and the HUD framing the same with the pilot body on or off.
        aircraft.cockpitViewPoint.position = aircraft.transform.TransformPoint(EyePoint *(SkylarkTemplate.Scale / 1.15f));

        Renderer oldScreen = cockpit.tacScreenRender;
        Renderer screen = nodes["Tacscreen"].GetComponent<Renderer>();
        if (oldScreen == null || screen == null || oldScreen.sharedMaterial == null)
            throw new InvalidOperationException("Skylark tactical display is missing its native material binding.");
        int cockpitLayer = oldScreen.gameObject.layer;

        screen.sharedMaterial = oldScreen.sharedMaterial;
        cockpit.tacScreenRender = screen;
        cockpit.aircraft = aircraft;
        SkylarkStatusDisplay.RefitStores(aircraft, cockpit);
        SkylarkFlightStrip.Install(aircraft, cockpitPart, nodes["Tacscreen"]);

        // The stick node sits 5.35 cm above the boot (Stick_Base top, y -.021); pivoting there keeps the shaft foot in the boot.
        Transform stick = MotionPivot(nodes["Stick"], aircraft, "SkylarkStickMotion", -aircraft.transform.up * (.0535f * SkylarkTemplate.Scale / 1.15f));
        Upright(nodes["Stick"], aircraft.transform);
        cockpit.joysticks = new[] { new Cockpit.Joystick { transform = stick, range = 12f } };
        Transform throttle = MotionPivot(nodes["Throttle"], aircraft, "SkylarkThrottleMotion", Vector3.zero);

        // Travel .16 starts .08 aft of the modelled pose; SkylarkCockpitDetails' quadrant housing covers the lever foot over it.
        throttle.parent.position -= aircraft.transform.forward * .08f;
        cockpit.throttles = new[] { new Cockpit.Throttle { transform = throttle, rotation = false, motion = true, range = .16f } };

        BindWarning(aircraft, nodes["MissileWarning_Lamp"].GetComponent<Renderer>());
        BindCanopy(aircraft, cockpitPart, nodes);
        BindLighting(cockpit, cockpitPart, nodes, cockpitLayer);
        SkylarkCockpitDetails.Install(aircraft, cockpitPart, nodes, cockpitLayer);

        var insideList = new List<Renderer>();
        var insideSet = new HashSet<Renderer>();
        void AddInside(Renderer r) { if (r != null && insideSet.Add(r)) insideList.Add(r); }
        foreach (Renderer r in nodes["Cockpit"].GetComponentsInChildren<Renderer>(true))
        {
            if (r.name.EndsWith("_LOD") || r.name == "Cockpit_Ext" || r.name == "MissileWarning_Lamp") continue;
            bool inCrew = false;
            for (int c = 0; c < crew.Length; c++)
                if (r.transform.IsChildOf(crew[c].transform)) { inCrew = true; break; }
            if (!inCrew) AddInside(r);
        }
        foreach (string name in new[] { "Canopy_Int", "Canopy_InternalView" })
            AddInside(nodes[name].GetComponent<Renderer>());
        foreach (Renderer r in nodes["Canopy_Frame_Int"].GetComponentsInChildren<Renderer>(true))
            if (!r.name.EndsWith("_LOD")) AddInside(r);
        Renderer[] inside = insideList.ToArray();
        var exterior = new[]
        {
            nodes["Canopy"].GetComponent<Renderer>(),
            nodes["Canopy_Frame"].GetComponent<Renderer>(),
            nodes["Cockpit_Ext"].GetComponent<Renderer>()
        };

        foreach (Renderer renderer in inside) renderer.gameObject.layer = cockpitLayer;
        screen.gameObject.layer = cockpitLayer;
        nodes["MissileWarning_Lamp"].gameObject.layer = cockpitLayer;
        foreach (Renderer renderer in exterior) renderer.gameObject.layer = cockpitPart.gameObject.layer;
        aircraft.cockpitRenderers = inside;
        aircraft.exteriorRenderers = exterior;
        aircraft.groundEquipment = Array.Empty<GameObject>();
        foreach (Renderer renderer in inside) renderer.enabled = false;
        foreach (Renderer renderer in exterior) renderer.enabled = true;
    }

    // The pack's dash is one mesh. Its display housing (every piece inside PanelBox) rises PanelLift with the screen and warning
    // lamp, the glareshield hood above it is capped just over the raised screen tops instead of standing as a thick band over
    // them, and the HUD combiner frame on the hood (pieces wholly above HudFloor on the centreline) is dropped. Cockpit frame.
    private const float PanelLift = .035f, HoodCap = .462f, HoodFrom = 1.88f, HudFloor = .46f, HudHalfWidth = .13f;
    private static readonly Bounds PanelBox = new Bounds(new Vector3(0f, .295f, 1.905f), new Vector3(1.1f, .29f, .41f));

    private static void RefitDash(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        if (!nodes.TryGetValue("Cockpit_Interior", out Transform dash) || !dash.TryGetComponent(out MeshFilter filter)) return;
        Mesh source = filter.sharedMesh;
        if (source == null || !source.isReadable) return;
        float size = SkylarkTemplate.Scale / 1.15f;
        Matrix4x4 toCockpit = aircraft.transform.worldToLocalMatrix * dash.localToWorldMatrix, fromCockpit = toCockpit.inverse;
        Vector3[] vertices = source.vertices;
        var local = new Vector3[vertices.Length];
        var piece = new int[vertices.Length];
        for (int i = 0; i < vertices.Length; i++)
        {
            local[i] = toCockpit.MultiplyPoint3x4(vertices[i]) / size;
            piece[i] = i;
        }

        // Pieces: vertices joined by triangles, with UV-seam duplicates welded by position.
        int Find(int i) { while (piece[i] != i) i = piece[i] = piece[piece[i]]; return i; }
        void Join(int a, int b) { a = Find(a); b = Find(b); if (a != b) piece[a] = b; }
        var welded = new Dictionary<Vector3Int, int>();
        for (int i = 0; i < local.Length; i++)
        {
            Vector3Int key = Vector3Int.RoundToInt(local[i] * 10000f);
            if (welded.TryGetValue(key, out int other)) Join(i, other); else welded[key] = i;
        }
        var triangles = new int[source.subMeshCount][];
        for (int s = 0; s < source.subMeshCount; s++) triangles[s] = source.GetTriangles(s);
        foreach (int[] list in triangles)
            for (int t = 0; t < list.Length; t += 3) { Join(list[t], list[t + 1]); Join(list[t + 1], list[t + 2]); }
        var extent = new Dictionary<int, Bounds>();
        for (int i = 0; i < local.Length; i++)
        {
            int root = Find(i);
            if (extent.TryGetValue(root, out Bounds b)) { b.Encapsulate(local[i]); extent[root] = b; }
            else extent[root] = new Bounds(local[i], Vector3.zero);
        }
        bool Panel(Bounds b) => PanelBox.Contains(b.min) && PanelBox.Contains(b.max);
        bool Hud(Bounds b) => b.min.y > HudFloor && b.min.x > -HudHalfWidth && b.max.x < HudHalfWidth;

        for (int i = 0; i < local.Length; i++)
        {
            Bounds b = extent[Find(i)];
            Vector3 p = local[i];
            if (Panel(b)) p.y += PanelLift;
            else if (!Hud(b) && p.y > HoodCap && p.z > HoodFrom && Mathf.Abs(p.x) < .5f) p.y = HoodCap;
            else continue;
            vertices[i] = fromCockpit.MultiplyPoint3x4(p * size);
        }
        Mesh mesh = Object.Instantiate(source);
        mesh.name = source.name + "_Refit";
        mesh.vertices = vertices;
        for (int s = 0; s < triangles.Length; s++)
        {
            var kept = new List<int>(triangles[s].Length);
            for (int t = 0; t < triangles[s].Length; t += 3)
                if (!Hud(extent[Find(triangles[s][t])])) kept.AddRange(new[] { triangles[s][t], triangles[s][t + 1], triangles[s][t + 2] });
            mesh.SetTriangles(kept, s);
        }
        mesh.RecalculateBounds();
        filter.sharedMesh = mesh;
        var riders = new List<Transform>(3);
        foreach (string rName in new[] { "Tacscreen", "MissileWarning", "MissileWarning_Lamp" })
            if (nodes.TryGetValue(rName, out Transform rt)) riders.Add(rt);
        for (int i = 0; i < riders.Count; i++)
        {
            Transform rider = riders[i];
            bool nested = false;
            for (int j = 0; j < riders.Count; j++)
                if (i != j && rider.IsChildOf(riders[j])) { nested = true; break; }
            if (!nested) rider.position += aircraft.transform.up * (PanelLift * size);
        }
    }

    // The pack's stick is authored Z-up under a turned transform, while the pilot body's grip finder (like the game's own sticks)
    // reads a Y-up handle from the mesh transform; bake the turn and scale into an upright copy on an aircraft-aligned transform.
    private static void Upright(Transform visual, Transform aircraft)
    {
        if (visual.childCount > 0 || !visual.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null || !filter.sharedMesh.isReadable) return;
        Matrix4x4 bake = Matrix4x4.TRS(Vector3.zero, Quaternion.Inverse(aircraft.rotation) * visual.rotation, visual.lossyScale);
        Matrix4x4 normals = bake.inverse.transpose;
        Mesh mesh = Object.Instantiate(filter.sharedMesh);
        mesh.name = "BS_Skylark_StickUpright";
        Vector3[] verts = mesh.vertices;
        for (int i = 0; i < verts.Length; i++) verts[i] = bake.MultiplyPoint3x4(verts[i]);
        mesh.vertices = verts;
        Vector3[] norms = mesh.normals;
        for (int i = 0; i < norms.Length; i++) norms[i] = normals.MultiplyVector(norms[i]).normalized;
        mesh.normals = norms;
        Vector4[] tangs = mesh.tangents;
        for (int i = 0; i < tangs.Length; i++)
        {
            Vector3 d = bake.MultiplyVector(tangs[i]).normalized;
            tangs[i] = new Vector4(d.x, d.y, d.z, tangs[i].w);
        }
        mesh.tangents = tangs;
        if (bake.determinant < 0f)
        {
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                int[] tris = mesh.GetTriangles(s);
                Array.Reverse(tris);
                mesh.SetTriangles(tris, s);
            }
        }
        mesh.RecalculateBounds();
        filter.sharedMesh = mesh;
        visual.rotation = aircraft.rotation;
        visual.localScale = Vector3.one;
    }

    private static Transform MotionPivot(Transform visual, Aircraft aircraft, string name, Vector3 pivotOffset)
    {
        Transform offset = new GameObject(name + "Offset").transform;
        offset.SetParent(visual.parent, false);
        offset.SetPositionAndRotation(visual.position + pivotOffset, aircraft.transform.rotation);
        Transform motion = new GameObject(name).transform;
        motion.SetParent(offset, false);

        visual.SetParent(motion, true);
        return motion;
    }

    private static void BindWarning(Aircraft aircraft, Renderer lamp)
    {
        if (lamp == null) throw new InvalidOperationException("Skylark requires a separate missile-warning lens.");
        CockpitWarningLights[] warnings = aircraft.GetComponentsInChildren<CockpitWarningLights>(true);
        CockpitWarningLights warning = warnings.Length > 0 ? warnings[0] : lamp.gameObject.AddComponent<CockpitWarningLights>();
        for (int i = 1; i < warnings.Length; i++) Object.DestroyImmediate(warnings[i]);
        warning.aircraft = aircraft;
        warning.lightRenderers = new[] { lamp };
        lamp.enabled = false;
    }

    private static void BindCanopy(Aircraft aircraft, UnitPart cockpitPart, Dictionary<string, Transform> nodes)
    {
        Canopy[] donors = aircraft.GetComponentsInChildren<Canopy>(true);
        Canopy canopy = null;
        if (aircraft.canopies != null)
        {
            for (int i = 0; i < aircraft.canopies.Length; i++)
                if (aircraft.canopies[i] != null) { canopy = aircraft.canopies[i]; break; }
        }
        if (canopy == null && donors.Length > 0) canopy = donors[0];
        if (canopy == null || !(cockpitPart is AeroPart part))
            throw new InvalidOperationException("Skylark requires the native canopy ejection system.");
        for (int i = 0; i < donors.Length; i++)
            if (donors[i] != canopy) Object.DestroyImmediate(donors[i]);
        Transform glass = nodes["Canopy"];
        glass.gameObject.layer = canopy.gameObject.layer;
        Transform hinge = MotionPivot(nodes["CanopyMount"], aircraft, "SkylarkCanopyHinge", Vector3.zero);

        canopy.transform.SetParent(glass, false);
        canopy.transform.localPosition = Vector3.zero;
        canopy.transform.rotation = aircraft.transform.rotation;
        foreach (Renderer hidden in canopy.GetComponentsInChildren<Renderer>(true)) hidden.enabled = false;
        canopy.ejectionTransform = glass;
        Vector3 launchForce = canopy.ejectionForce;
        canopy.ejectionForce = glass.InverseTransformDirection(aircraft.transform.TransformDirection(launchForce));
        canopy.attachedPart = part;
        Renderer[] shell =
        {
            nodes["Canopy"].GetComponent<Renderer>(),
            nodes["Canopy_Frame"].GetComponent<Renderer>(),
            nodes["Canopy_Int"].GetComponent<Renderer>(),
            nodes["Canopy_Frame_Int"].GetComponent<Renderer>()
        };
        Bounds bounds = SkylarkTemplate.LocalBounds(glass, shell);
        BoxCollider collider = glass.gameObject.AddComponent<BoxCollider>();
        collider.center = bounds.center;
        collider.size = bounds.size;
        collider.enabled = false;
        canopy.ejectionCollider = collider;
        canopy.canopyHinges = new[] { new Canopy.CanopyHinge { transform = hinge, hingeAngle = 55f } };

        var glassRenderers = new List<Renderer>(shell.Length);
        for (int i = 0; i < shell.Length; i++)
            if (shell[i].sharedMaterial != null && shell[i].sharedMaterial.HasProperty("_Cracked_Amount"))
                glassRenderers.Add(shell[i]);
        canopy.glassRenderers = glassRenderers.ToArray();
        aircraft.canopies = new[] { canopy };
    }

    private static void BindLighting(Cockpit cockpit, UnitPart cockpitPart, Dictionary<string, Transform> nodes, int cockpitLayer)
    {
        var anchorPairs = new List<KeyValuePair<string, Transform>>();
        foreach (KeyValuePair<string, Transform> pair in nodes)
            if (pair.Key.StartsWith("CockpitLighting_")) anchorPairs.Add(pair);
        anchorPairs.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
        var anchors = new Transform[anchorPairs.Count];
        for (int i = 0; i < anchorPairs.Count; i++) anchors[i] = anchorPairs[i].Value;
        int next = 0;
        foreach (BuildingLights lighting in cockpit.GetComponentsInChildren<BuildingLights>(true))
        {
            lighting.renderers = Array.Empty<Renderer>();
            lighting.dependentParts = new[] { cockpitPart };
            foreach (Light light in lighting.lights ?? Array.Empty<Light>())
            {
                if (light == null || anchors.Length == 0) continue;
                light.transform.SetParent(anchors[next++ % anchors.Length], false);
                light.transform.localPosition = Vector3.zero;
                light.type = LightType.Point;
                light.range = .8f;
                light.color = new Color(.71f, .83f, .92f);
                light.intensity *= .55f;

                light.cullingMask = 1 << cockpitLayer;
            }
        }
    }
}

internal sealed class SkylarkCockpitDetails : MonoBehaviour
{
    // EV, coil, C2 and gear already show on the dial, charge bar, TX lamp and gear lamps, so the block keeps only these four.
    private static readonly string[] AnnunciatorLabels = { "BST", "BAT", "FUL", "CNP" };
    private static readonly string[] KeypadLegends = { "1", "2", "3", "CLR", "4", "5", "6", "ENT", "7", "8", "9", "0" };
    private static readonly Color LedOff = new Color(.04f, .05f, .055f);
    private static readonly Color LedGreen = new Color(.14f, .95f, .34f);
    private static readonly Color LedAmber = new Color(1f, .62f, .12f);
    private static readonly Color LedRed = new Color(1f, .18f, .14f);
    private static readonly Color LedCyan = new Color(.18f, .86f, 1f);
    private static readonly Color LegendOnLamp = new Color(.03f, .04f, .04f);
    private static readonly Color LegendPowered = new Color(.64f, .72f, .74f);
    private static readonly Color LegendDark = new Color(.45f, .50f, .52f);
    private static readonly Color KeyBacklight = new Color(.40f, .72f, .54f);

    // Faces the parts sit on: cheek plates stand 3 mm proud of the fascia, deck and wall plates stand proud of the pack surfaces.
    private const float CheekFace = -.003f, DeckFace = -.003f, WallFace = -.0045f;
    // Lower dash fascia under the display, fitted to the pack's bezel lip (Cockpit_Interior): the lip edge runs at y .15 from
    // z 1.81 at x .50 to 1.869 at x .30, and every facet slopes along FasciaSlope, parallel to the flight strip's back plane.
    private static readonly Vector3 FasciaSlope = new Vector3(0f, -.135f, -.0844f);
    private const float FasciaDepth = .13f, FasciaSkirt = -.05f;
    private static readonly Vector3 Eye = SkylarkCockpit.EyePoint;
    // Pack side-console decks (Cockpit_Interior): y = -.057 + (|x| - .44) * .25, the aft decks .008 higher; walls x = .597 - .125 (z - 1.22).
    private const float DeckRoll = 14.04f, WallYaw = 82.87f;

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private UnitPart cockpitPart;
    [SerializeField] private Transform gearLever, modeSwitch, driveKnob, mastGuard, mastSwitch, armSwitch;
    [SerializeField] private Transform canopyLockHandle, thumbwheel, ecsToggle, navToggle, driveToggle, masterArmGuard, masterArmToggle;
    [SerializeField] private Transform pedalL, pedalR, pedalPlateL, pedalPlateR;
    [SerializeField] private Renderer gearKnobLed, hoverLed, landingLed, modeDrnLed, modePlnLed, c2TxLed, linkLed, coilReadyLed, coilLowLed;
    [SerializeField] private Renderer[] gearWheelLeds;
    [SerializeField] private Renderer[] coilChargeLeds;
    [SerializeField] private Renderer[] annunciatorLeds;
    [SerializeField] private Renderer[] legendLamps;
    [SerializeField] private TextMeshPro[] legendTexts;
    [SerializeField] private TextMeshPro[] keypadTexts;
    [SerializeField] private Light[] consoleFloods;
    private readonly List<Renderer> buildLamps = new List<Renderer>();
    private readonly List<TextMeshPro> buildLegends = new List<TextMeshPro>();
    private Dictionary<Renderer, TextMeshPro> lampLegends;
    private Vector3 pedalRestL, pedalRestR;
    private Quaternion plateRestL, plateRestR, thumbRest;
    private LandingGear[] gears;
    private NavLights navLights;
    private Renderer navSourceLens, landingLens;
    private Canopy canopy;
    private SkylarkFlightMode flight;
    private SkylarkDrive drive;
    private SkylarkMast mast;
    private SkylarkTurret turret;
    private ControlInputs inputs;
    private MaterialPropertyBlock mpb;
    private readonly Color[] annCols = new Color[4];
    private float gearPos, modePos, driveAngle, mastPos, armPos, canopyPos, shotFlash;
    private int lastShots = -1;
    private float nextSlow;
    private bool powered;

    internal static SkylarkCockpitDetails Install(Aircraft aircraft, UnitPart cockpitPart, Dictionary<string, Transform> nodes, int cockpitLayer)
    {
        Transform cockpitRoot = nodes["Cockpit"];
        float size = SkylarkTemplate.Scale / 1.15f;
        var host = new GameObject("SkylarkCockpitDetails") { layer = cockpitLayer };
        host.transform.SetParent(cockpitRoot, false);
        host.transform.SetPositionAndRotation(aircraft.transform.position, aircraft.transform.rotation);
        host.transform.localScale = Vector3.one * size;

        var details = host.AddComponent<SkylarkCockpitDetails>();
        details.aircraft = aircraft;
        details.cockpitPart = cockpitPart;
        details.BuildAll(aircraft, nodes, host.transform, cockpitLayer, size);
        return details;
    }

    private void BuildAll(Aircraft owner, Dictionary<string, Transform> nodes, Transform root, int layer, float size)
    {
        TMP_FontAsset font = AvType.Face(AvFace.Mono);

        BuildFascia(root, layer);
        BuildLeftCheek(font, root, layer);
        BuildRightCheek(font, root, layer);
        BuildThrottleQuadrant(font, root, layer);
        BuildPedestal(font, root, layer);
        BuildLeftConsole(font, root, layer);
        BuildRightConsole(font, root, layer);

        Transform eject = Frame("EjectionHandle", root, new Vector3(0f, -.365f, 1.38f), Quaternion.Euler(-20f, 0f, 0f), layer);
        var ejYel = new SkylarkMeshKit.Builder();
        ejYel.HollowRing(Vector3.zero, Vector3.right, .032f, .044f, .016f, 24);
        ejYel.Attach("EjectPullLoop", eject, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.HazardYellow, layer, false);
        var ejBlk = new SkylarkMeshKit.Builder();
        ejBlk.Box(new Vector3(0f, .036f, 0f), new Vector3(.018f, .014f, .022f));
        ejBlk.Box(new Vector3(0f, -.036f, 0f), new Vector3(.018f, .014f, .022f));
        ejBlk.Attach("EjectPullStripes", eject, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.ConsoleDark, layer, false);

        // The pilot rig rests its ankles at z 1.70, y -.53, x +-.14, so the pedals stand 13 cm ahead of them (toe reach) at x +-.15.
        // Rails sit on feet down to the footwell floor (y = -.603 + (z - 1.735) * .078) instead of hanging above it.
        var rails = new SkylarkMeshKit.Builder();
        var railFeet = new SkylarkMeshKit.Builder();
        foreach (float sx in new[] { -.15f, .15f })
            foreach (float rx in new[] { sx - .04f, sx + .04f })
            {
                rails.Cylinder(new Vector3(rx, -.52f, 1.68f), new Vector3(rx, -.52f, 1.98f), .009f, .009f, 12);
                railFeet.Box(new Vector3(rx, -.5645f, 1.695f), new Vector3(.022f, .089f, .02f));
                railFeet.Box(new Vector3(rx, -.554f, 1.965f), new Vector3(.022f, .068f, .02f));
            }
        rails.Attach("PedalRails", root, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.Chrome, layer, false);
        railFeet.Attach("PedalRailFeet", root, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.DarkAlloy, layer, false);

        (Transform carriage, Transform plate) BuildPedal(string name, float sx)
        {
            Transform carriage = Frame(name + "Carriage", root, new Vector3(sx, -.51f, 1.83f), Quaternion.identity, layer);
            var cMesh = new SkylarkMeshKit.Builder();
            cMesh.Box(new Vector3(0f, .0125f, 0f), new Vector3(.096f, .028f, .06f));
            cMesh.Attach(name + "Base", carriage, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.DarkAlloy, layer, false);
            Transform plate = Frame(name + "Plate", carriage, new Vector3(0f, .0305f, 0f), Quaternion.Euler(-16f, 0f, 0f), layer);
            var pMesh = new SkylarkMeshKit.Builder();
            pMesh.BevelBox(new Vector3(0f, .055f, 0f), new Vector3(.10f, .11f, .014f), .003f);
            pMesh.BevelBox(new Vector3(0f, .005f, -.016f), new Vector3(.10f, .016f, .030f), .003f);
            pMesh.Attach(name + "Face", plate, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.ConsoleDark, layer, false);
            return (carriage, plate);
        }
        (pedalL, pedalPlateL) = BuildPedal("RudderPedalL", -.15f);
        (pedalR, pedalPlateR) = BuildPedal("RudderPedalR", .15f);

        if (nodes.TryGetValue("Throttle", out Transform throttleNode))
        {
            thumbwheel = new GameObject("ThrottleFanThumbwheel") { layer = layer }.transform;
            thumbwheel.SetParent(throttleNode, false);
            thumbwheel.SetLocalPositionAndRotation(new Vector3(-.02f, .02f, .09f), Quaternion.identity);
            var wheelMesh = new SkylarkMeshKit.Builder();
            wheelMesh.Cylinder(new Vector3(-.012f, 0f, 0f), new Vector3(.012f, 0f, 0f), .016f, .016f, 20);
            wheelMesh.Box(new Vector3(0f, .014f, 0f), new Vector3(.014f, .010f, .006f));
            wheelMesh.Attach("ThumbwheelGrip", thumbwheel, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.DarkAlloy, layer, false);
        }

        if (nodes.TryGetValue("Canopy_Frame_Int", out Transform bowInt))
        {
            Transform bowFrame = new GameObject("SkylarkBowDetails") { layer = layer }.transform;
            bowFrame.SetParent(bowInt, false);
            bowFrame.SetPositionAndRotation(owner.transform.position, owner.transform.rotation);
            bowFrame.localScale = Vector3.one * size;

            var bowKit = new SkylarkMeshKit.Builder();
            foreach (float hx in new[] { -.49f, .49f })
            {
                bowKit.Cylinder(new Vector3(hx, .42f, 1.38f), new Vector3(hx, .42f, 1.56f), .011f, .011f, 12);
                bowKit.Box(new Vector3(hx, .39f, 1.38f), new Vector3(.024f, .045f, .022f));
                bowKit.Box(new Vector3(hx, .39f, 1.56f), new Vector3(.024f, .045f, .022f));
                bowKit.Box(new Vector3(hx * 1.06f, .29f, 1.15f), new Vector3(.022f, .028f, .042f));
            }
            // Matte black: in metal the grab bars caught sky and flood highlights and became the brightest thing in the cockpit.
            bowKit.Attach("CanopyBowHardware", bowFrame, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.KnobBlack, layer, false);
        }

        // Dim warm floods: one per side console and one under the glareshield over the fascia and knee well, so the dash keeps
        // its shape at night instead of leaving the lit plates floating in black.
        // The centre one sits under the glareshield lip, out of the eye's direct view.
        Vector3[] floodAt = { new Vector3(-.30f, .16f, 1.46f), new Vector3(.30f, .16f, 1.46f), new Vector3(0f, .10f, 1.58f) };
        consoleFloods = new Light[floodAt.Length];
        for (int i = 0; i < floodAt.Length; i++)
        {
            var lgo = new GameObject("SkylarkConsoleFlood_" + i) { layer = layer };
            lgo.transform.SetParent(root, false);
            lgo.transform.localPosition = floodAt[i];
            Light flood = lgo.AddComponent<Light>();
            flood.type = LightType.Point;
            flood.range = .75f * size;
            flood.color = new Color(1f, .58f, .42f);
            flood.intensity = i < 2 ? .14f : .05f; // the centre one is only ~.2 from the fascia
            flood.shadows = LightShadows.None;
            flood.cullingMask = 1 << layer;
            flood.enabled = false;
            consoleFloods[i] = flood;
        }

        legendLamps = buildLamps.ToArray();
        legendTexts = buildLegends.ToArray();
    }

    private static Vector3 CheekTopOut(float side) => new Vector3(side * .50f, .15f, 1.81f);
    private static Vector3 CheekTopIn(float side) => new Vector3(side * .30f, .15f, 1.869f);

    // The fascia closes the gap between the bezel lip and the knee blocks: a centre facet behind the flight strip and a cheek
    // facet each side that turns toward the pilot, with a skirt down into the knee block. Hidden faces run inside the pack dash.
    // A lower skirt under the centre facet is the knee well's back wall, joined to the cheek skirts in one plane.
    // The facets map the DashTrim panel border; the skirts take its plain interior (the 0..1 border squashed onto them read as
    // smears), and dark shadow-gap strips mark every facet join.
    private static void BuildFascia(Transform root, int layer)
    {
        var body = new SkylarkMeshKit.Builder();
        var skirt = new SkylarkMeshKit.Builder();
        var seams = new SkylarkMeshKit.Builder();
        Vector3 back = new Vector3(0f, 0f, FasciaDepth);
        void Seam(Vector3 a, Vector3 b) => seams.Prism(a, b, .0025f, .0025f);
        foreach (float side in new[] { -1f, 1f })
        {
            Vector3 to = CheekTopOut(side), ti = CheekTopIn(side), bo = to + FasciaSlope, bi = ti + FasciaSlope;
            Vector3 biLow = new Vector3(bi.x, FasciaSkirt, bi.z);
            body.Slab(to, ti, bi, bo, back);
            skirt.Slab(bo, bi, biLow, new Vector3(bo.x, FasciaSkirt, bo.z), back);
            Seam(ti, bi);
            Seam(bo, bi);
            Seam(bi, biLow);
        }
        Vector3 tl = CheekTopIn(-1f), tr = CheekTopIn(1f);
        Vector3 bl = tl + FasciaSlope, br = tr + FasciaSlope;
        body.Slab(tl, tr, br, bl, back);
        skirt.Slab(bl, br, new Vector3(br.x, FasciaSkirt, br.z), new Vector3(bl.x, FasciaSkirt, bl.z), back);
        Seam(bl, br);
        body.FaceUvs();
        skirt.SolidUvs();
        body.Attach("DashFascia", root, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.DashTrim, layer);
        skirt.Attach("DashFasciaSkirt", root, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.DashTrim, layer);
        seams.Attach("DashFasciaSeams", root, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.KnobBlack, layer, false);
    }

    // Cheek frame: origin on the facet centre, local -z toward the pilot, local y up the slope, local x to the pilot's right.
    private static Panel CheekPanel(string name, Transform root, float side, int layer)
    {
        Vector3 to = CheekTopOut(side), ti = CheekTopIn(side), bo = to + FasciaSlope, bi = ti + FasciaSlope;
        Vector3 centre = (to + ti + bo + bi) * .25f;
        Vector3 normal = Vector3.Cross(ti - to, bo - to).normalized;
        if (Vector3.Dot(normal, Eye - centre) < 0f) normal = -normal;
        // The plate squares up to the facet's top edge (the facet is a parallelogram skewed ~15 deg off the slope), so its outboard
        // top corner no longer tucks under the display shelf, and sits 1.2 cm down from the facet centre, clear of the shelf lip.
        Vector3 across = (ti - to).normalized, up = Vector3.Cross(normal, across).normalized;
        if (up.y < 0f) up = -up;
        Quaternion facing = Quaternion.LookRotation(-normal, up);
        Vector3 inset = facing * new Vector3(-side * .006f, -.012f, 0f);
        Transform frame = Frame(name, root, centre + inset, facing, layer);
        var panel = new Panel(name, frame, CheekFace, layer);
        const float w = .152f, h = .112f, rim = .006f;
        panel.Plate(w, h, .001f);
        // Raised rounded surround, so the plate reads as a switch panel set into the dash.
        var surround = new SkylarkMeshKit.Builder();
        surround.Bezel(new Vector3(0f, 0f, -.0035f), new Vector2(w + 2f * rim, h + 2f * rim), new Vector2(w, h), .007f, .006f, .0015f);
        surround.Attach(name + "Surround", frame, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.DashFrame, layer);
        return panel;
    }

    // Left cheek: gear handle with its N/L/R lamps, landing-light and hover lamps, the vector-mode toggle and the drive dial.
    private void BuildLeftCheek(TMP_FontAsset font, Transform root, int layer)
    {
        Panel panel = CheekPanel("LeftCheekPanel", root, -1f, layer);
        Transform frame = panel.Frame;
        float f = panel.Face;

        // Gear handle in a gated slot (UP above, DN below): a short chrome lever ending in a dull off-white wheel; only the small
        // red lens in its hub lights, while the gear is in transit. Short and inboard so the wheel stays over the plate from the eye.
        const float gx = -.045f;
        panel.Black.Box(new Vector3(gx, 0f, f - .0003f), new Vector3(.007f, .058f, .001f));
        foreach (float rx in new[] { -.0065f, .0065f })
            panel.Hardware.Box(new Vector3(gx + rx, 0f, f - .003f), new Vector3(.004f, .062f, .006f));
        gearLever = Frame("GearHandle", frame, new Vector3(gx, .000f, f - .003f), Quaternion.identity, layer);
        var leverMesh = new SkylarkMeshKit.Builder();
        leverMesh.Cylinder(Vector3.zero, new Vector3(0f, 0f, -.025f), .0045f, .0045f, 12);
        leverMesh.Attach("GearShaft", gearLever, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.Chrome, layer);
        var wheel = new SkylarkMeshKit.Builder();
        wheel.HollowRing(new Vector3(0f, 0f, -.031f), Vector3.forward, .006f, .012f, .010f, 20);
        wheel.Attach("GearWheel", gearLever, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.HandleWhite, layer);
        var hub = new SkylarkMeshKit.Builder();
        hub.Cylinder(new Vector3(0f, 0f, -.025f), new Vector3(0f, 0f, -.0345f), .0065f, .0065f, 20);
        hub.Attach("GearWheelHub", gearLever, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.KnobBlack, layer);
        var lamp = new SkylarkMeshKit.Builder();
        lamp.Cylinder(new Vector3(0f, 0f, -.0343f), new Vector3(0f, 0f, -.0357f), .0045f, .0045f, 16);
        gearKnobLed = lamp.Attach("GearKnob", gearLever, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.LampBase, layer, false).GetComponent<Renderer>();
        panel.Caption(font, "UP", new Vector2(gx, .040f), .00055f);
        panel.Caption(font, "DN", new Vector2(gx, -.040f), .00055f);

        gearWheelLeds = new Renderer[3];
        Vector2[] wheelAt = { new Vector2(-.020f, .029f), new Vector2(-.027f, .015f), new Vector2(-.013f, .015f) };
        string[] wheelNames = { "N", "L", "R" };
        for (int i = 0; i < 3; i++)
            gearWheelLeds[i] = MakeLed("GearLed_" + i, panel, wheelAt[i], new Vector2(.012f, .010f), font, wheelNames[i], .00050f);
        landingLed = MakeLed("LandingLightLed", panel, new Vector2(-.020f, -.010f), new Vector2(.022f, .011f), font, "LDG", .00050f);
        hoverLed = MakeLed("HoverLed", panel, new Vector2(-.020f, -.028f), new Vector2(.022f, .011f), font, "HVR", .00050f);
        panel.Hardware.Box(new Vector3(.002f, 0f, f - .0005f), new Vector3(.0015f, .096f, .001f));

        // Vector mode: the bat stands up for PLANE and down for DRONE, so the PLN lamp sits above it and DRN below.
        modeSwitch = MakeToggle("ModeSwitch", panel, new Vector2(.019f, .004f));
        modePlnLed = MakeLed("ModePlnLed", panel, new Vector2(.019f, .029f), new Vector2(.020f, .010f), font, "PLN", .00048f);
        modeDrnLed = MakeLed("ModeDrnLed", panel, new Vector2(.019f, -.021f), new Vector2(.020f, .010f), font, "DRN", .00048f);

        driveKnob = Frame("DriveDial", frame, new Vector3(.052f, .000f, f + .0005f), Quaternion.identity, layer);
        var dialMesh = new SkylarkMeshKit.Builder();
        dialMesh.Cylinder(Vector3.zero, new Vector3(0f, 0f, -.018f), .016f, .014f, 20);
        dialMesh.Attach("DriveDialKnob", driveKnob, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.KnobBlack, layer);
        var dialMark = new SkylarkMeshKit.Builder();
        dialMark.Box(new Vector3(0f, .008f, -.0185f), new Vector3(.003f, .012f, .002f));
        dialMark.Attach("DriveDialPointer", driveKnob, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.ConsoleWhite, layer, false);

        panel.Caption(font, "GEAR", new Vector2(-.022f, .047f), .00072f);
        panel.Caption(font, "VEC", new Vector2(.019f, -.045f), .00072f);
        panel.Caption(font, "DRIVE", new Vector2(.052f, -.045f), .00066f);
        panel.Caption(font, "AUTO", new Vector2(.036f, .022f), .00048f);
        panel.Caption(font, "EV", new Vector2(.052f, .029f), .00048f);
        panel.Caption(font, "HYB", new Vector2(.069f, .022f), .00048f);
        panel.Finish();
    }

    // Right cheek: weapon arm toggle and coil charge bar, the guarded C2 mast switch with its TX lamp, and the annunciator block.
    private void BuildRightCheek(TMP_FontAsset font, Transform root, int layer)
    {
        Panel panel = CheekPanel("RightCheekPanel", root, 1f, layer);

        armSwitch = MakeToggle("HalberdArmSwitch", panel, new Vector2(-.060f, .018f));
        // Coil charge bar: five segments in one dark bezel.
        panel.Black.Box(new Vector3(-.021f, .018f, panel.Face - .0006f), new Vector3(.054f, .021f, .0012f));
        coilChargeLeds = new Renderer[5];
        for (int i = 0; i < 5; i++)
            coilChargeLeds[i] = MakeLed("CoilCapLed_" + i, panel, new Vector2(-.040f + i * .0095f, .018f), new Vector2(.0078f, .013f));
        panel.Caption(font, "ARM", new Vector2(-.060f, .045f), .00072f);
        panel.Caption(font, "COIL CHG", new Vector2(-.021f, .045f), .00066f);

        mastSwitch = MakeToggle("C2MastSwitch", panel, new Vector2(.032f, .014f));
        mastGuard = MakeGuard("C2MastGuard", panel, new Vector2(.032f, .014f), SkylarkMeshKit.SwitchRed);
        c2TxLed = MakeLed("C2TxLed", panel, new Vector2(.061f, .014f), new Vector2(.018f, .011f), font, "TX", .00050f);
        panel.Caption(font, "C2 MAST", new Vector2(.046f, .045f), .00066f);

        annunciatorLeds = new Renderer[AnnunciatorLabels.Length];
        for (int i = 0; i < AnnunciatorLabels.Length; i++)
            annunciatorLeds[i] = MakeLed("Ann_" + AnnunciatorLabels[i], panel, new Vector2(-.054f + i * .036f, -.033f), new Vector2(.032f, .018f),
                font, AnnunciatorLabels[i], .00072f);
        panel.Hardware.Box(new Vector3(0f, -.011f, panel.Face - .0005f), new Vector3(.140f, .0015f, .001f));
        panel.Finish();
    }

    // Throttle quadrant over the lever's whole travel (rest z 1.22-1.28 after Refit's -.08 shift, full 1.38-1.44): the pack's
    // base block is only z 1.30-1.39, so without it the lever foot pierces the deck at both ends of the slot.
    private static void BuildThrottleQuadrant(TMP_FontAsset font, Transform root, int layer)
    {
        Transform quad = Frame("ThrottleQuadrant", root, new Vector3(-.4725f, -.012f, 1.33f), Quaternion.Euler(90f, 0f, 0f), layer);
        var panel = new Panel("ThrottleQuadrant", quad, 0f, layer);
        var housing = new SkylarkMeshKit.Builder();
        housing.BevelBox(new Vector3(0f, 0f, .024f), new Vector3(.134f, .28f, .048f), .005f);
        housing.Attach("ThrottleQuadrantHousing", quad, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.ConsoleDark, layer);
        // Slot along the lever line (x -.448) with brush strips either side; tick marks at idle, mid and full travel.
        panel.Black.Box(new Vector3(.0245f, 0f, -.0004f), new Vector3(.012f, .25f, .001f));
        panel.Hardware.Box(new Vector3(.0165f, 0f, -.0008f), new Vector3(.004f, .25f, .0016f));
        panel.Hardware.Box(new Vector3(.0325f, 0f, -.0008f), new Vector3(.004f, .25f, .0016f));
        foreach (float tick in new[] { -.078f, .002f, .082f })
            panel.White.Box(new Vector3(-.012f, tick, -.0006f), new Vector3(.018f, .0025f, .0012f));
        panel.Caption(font, "IDLE", new Vector2(-.040f, -.078f), .00045f);
        panel.Caption(font, "MAX", new Vector2(-.040f, .082f), .00045f);
        panel.Caption(font, "THR", new Vector2(-.040f, .002f), .00045f);
        panel.Finish();
    }

    private void BuildPedestal(TMP_FontAsset font, Transform root, int layer)
    {
        Transform ped = Frame("CenterPedestal", root, new Vector3(0f, -.175f, 1.63f), Quaternion.Euler(38f, 0f, 0f), layer);
        var pedBox = new SkylarkMeshKit.Builder();
        pedBox.BevelBox(Vector3.zero, new Vector3(.18f, .24f, .08f), .006f);
        pedBox.Attach("PedestalHousing", ped, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.ConsoleDark, layer);
        // Stem from the housing underside to the floor (-.611 at z 1.6), so the pedestal no longer floats between the knees.
        var stem = new SkylarkMeshKit.Builder();
        stem.Box(new Vector3(0f, -.4275f, 1.595f), new Vector3(.10f, .375f, .06f));
        stem.Attach("PedestalStem", root, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.ConsoleDark, layer);

        // Data-entry keypad: unlit black stepped caps; only the legends are backlit, dimly, when the jet has power.
        var keys = new SkylarkMeshKit.Builder();
        keypadTexts = new TextMeshPro[KeypadLegends.Length];
        for (int r = 0; r < 3; r++)
            for (int c = 0; c < 4; c++)
            {
                var at = new Vector3((c - 1.5f) * .028f, .055f - r * .025f, 0f);
                keys.Box(at + new Vector3(0f, 0f, -.0415f), new Vector3(.019f, .016f, .003f));
                keys.Box(at + new Vector3(0f, 0f, -.04425f), new Vector3(.016f, .013f, .0025f));
                keypadTexts[r * 4 + c] = AddCaption(font, ped, KeypadLegends[r * 4 + c], at + new Vector3(0f, 0f, -.0460f), .00050f, layer);
            }
        keys.Attach("UfcKeys", ped, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.KnobBlack, layer);

        var tHandle = new SkylarkMeshKit.Builder();
        tHandle.Cylinder(new Vector3(.055f, -.05f, -.042f), new Vector3(.055f, -.05f, -.068f), .005f, .005f, 12);
        tHandle.Box(new Vector3(.055f, -.05f, -.072f), new Vector3(.042f, .012f, .012f));
        tHandle.Attach("EmergencyGearHandle", ped, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.HazardYellow, layer);
    }

    // Left (throttle) console: plates on the deck band |x| .40-.545, clear of the throttle base (x -.542..-.405, z 1.30-1.39),
    // the throttle rod (z up to 1.445 at full travel) and the grip (above y .05).
    private void BuildLeftConsole(TMP_FontAsset font, Transform root, int layer)
    {
        const float side = -1f, across = .4725f;

        Panel lights = DeckPanel("ConsoleLights", root, side, across, .90f, true, .140f, .110f, layer);
        navToggle = MakeToggle("NavLightsToggle", lights, new Vector2(-.045f, .008f));
        MakeToggle("StrobeToggle", lights, new Vector2(-.015f, .008f)).localRotation = Quaternion.Euler(-24f, 0f, 0f);
        MakeToggle("FloodToggle", lights, new Vector2(.015f, .008f)).localRotation = Quaternion.Euler(24f, 0f, 0f);
        Knob(lights, new Vector2(.050f, .006f), .010f);
        lights.Caption(font, "LIGHTS", new Vector2(0f, .042f), .00060f);
        lights.Caption(font, "NAV", new Vector2(-.045f, -.022f), .00038f);
        lights.Caption(font, "STRB", new Vector2(-.015f, -.022f), .00038f);
        lights.Caption(font, "FLOOD", new Vector2(.015f, -.022f), .00038f);
        lights.Caption(font, "PNL", new Vector2(.050f, -.022f), .00038f);
        lights.Finish();

        Panel fans = DeckPanel("ConsoleFans", root, side, across, 1.05f, true, .140f, .100f, layer);
        string[] fanNames = { "FL", "FR", "RL", "RR" };
        for (int i = 0; i < 4; i++)
        {
            float x = -.048f + i * .032f;
            MakeToggle("FanToggle" + fanNames[i], fans, new Vector2(x, 0f)).localRotation = Quaternion.Euler(24f, 0f, 0f);
            fans.Caption(font, fanNames[i], new Vector2(x, -.026f), .00040f);
        }
        for (int i = 0; i < 5; i++)
            fans.Hardware.Box(new Vector3(-.064f + i * .032f, 0f, fans.Face - .009f), new Vector3(.002f, .026f, .019f));
        fans.Caption(font, "FANS", new Vector2(0f, .036f), .00060f);
        fans.Finish();

        // Forward of the throttle: the deck carries a 5 mm pad up to z 1.49 and an edge lip at x -.54, z 1.59-1.61; plates fit around both.
        Panel display = DeckPanel("ConsoleDisplay", root, side, across, 1.535f, false, .140f, .060f, layer);
        Knob(display, new Vector2(-.050f, -.004f), .009f);
        Knob(display, new Vector2(.005f, -.004f), .009f);
        display.Caption(font, "DISPLAY", new Vector2(-.020f, .019f), .00045f);
        display.Caption(font, "HUD", new Vector2(-.028f, -.004f), .00038f);
        display.Caption(font, "MFD", new Vector2(.027f, -.004f), .00038f);
        display.Finish();

        Panel driveDeck = DeckPanel("ConsoleDrive", root, side, .4625f, 1.62f, false, .120f, .100f, layer);
        driveToggle = MakeToggle("DriveModeToggle", driveDeck, new Vector2(-.045f, .006f));
        ecsToggle = MakeToggle("EcsToggle", driveDeck, new Vector2(-.012f, .006f));
        MakeToggle("CoilPrechargeToggle", driveDeck, new Vector2(.030f, .006f)).localRotation = Quaternion.Euler(26f, 0f, 0f);
        MakeGuard("CoilPrechargeGuard", driveDeck, new Vector2(.030f, .006f), SkylarkMeshKit.HazardYellow);
        driveDeck.Caption(font, "DRIVE", new Vector2(0f, .038f), .00060f);
        driveDeck.Caption(font, "EV/HYB", new Vector2(-.045f, -.024f), .00038f);
        driveDeck.Caption(font, "ECS", new Vector2(-.012f, -.024f), .00038f);
        driveDeck.Caption(font, "COIL", new Vector2(.030f, -.024f), .00038f);
        driveDeck.Finish();

        // Canopy lock: a fore-aft lever on the outboard deck edge aft of the throttle base; it lifts its front end when the canopy opens.
        float lockAcross = .556f;
        Transform lockFrame = Frame("CanopyLock", root, new Vector3(side * lockAcross, -.057f + (lockAcross - .44f) * .25f, 1.17f),
            Quaternion.Euler(0f, 0f, side * DeckRoll) * Quaternion.Euler(90f, 0f, 0f), layer);
        var hinge = new SkylarkMeshKit.Builder();
        hinge.Box(new Vector3(0f, 0f, -.006f), new Vector3(.020f, .016f, .013f));
        hinge.Attach("CanopyLockHinge", lockFrame, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.DarkAlloy, layer, false);
        canopyLockHandle = Frame("CanopyLockHandle", lockFrame, Vector3.zero, Quaternion.identity, layer);
        var lockMesh = new SkylarkMeshKit.Builder();
        lockMesh.BevelBox(new Vector3(0f, .045f, -.007f), new Vector3(.012f, .09f, .014f), .002f);
        lockMesh.BevelBox(new Vector3(0f, .085f, -.009f), new Vector3(.018f, .016f, .018f), .003f);
        lockMesh.Attach("CanopyLockBar", canopyLockHandle, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.HazardYellow, layer, false);

        // Wall plates fill the frame bay between the pack's wall ribs at z 1.24-1.26 and 1.59-1.61.
        Panel breakers = WallPanel("WallBreakers", root, side, 1.425f, .09f, .29f, .12f, layer);
        for (int r = 0; r < 2; r++)
            for (int c = 0; c < 6; c++)
                Breaker(breakers, new Vector2(-.1125f + c * .045f, .018f - r * .040f));
        breakers.Caption(font, "CIRCUIT BREAKERS", new Vector2(0f, .048f), .00060f);
        breakers.Finish();
    }

    // Right (stick) console: deck band |x| .44-.545 outboard of the arm rest (x .34-.43, z .96-1.36);
    // the ARM plate keeps x > .473, clear of the stick base (x .343-.456, z 1.49-1.59), and stands 9 mm proud over the deck's 5 mm pad there.
    private void BuildRightConsole(TMP_FontAsset font, Transform root, int layer)
    {
        const float side = 1f, across = .4925f;

        Panel gear = DeckPanel("ConsoleGear", root, side, across, .84f, true, .100f, .110f, layer);
        MakeToggle("SteerToggle", gear, new Vector2(-.022f, .008f)).localRotation = Quaternion.Euler(24f, 0f, 0f);
        MakeToggle("ParkBrakeToggle", gear, new Vector2(.022f, .008f)).localRotation = Quaternion.Euler(-24f, 0f, 0f);
        gear.Caption(font, "GEAR", new Vector2(0f, .040f), .00060f);
        gear.Caption(font, "STEER", new Vector2(-.022f, -.022f), .00038f);
        gear.Caption(font, "BRAKE", new Vector2(.022f, -.022f), .00038f);
        gear.Finish();

        Panel elec = DeckPanel("ConsoleElec", root, side, across, .975f, true, .100f, .100f, layer);
        string[] elecNames = { "BATT", "GEN", "BUS" };
        for (int i = 0; i < 3; i++)
        {
            MakeToggle("Elec" + elecNames[i] + "Toggle", elec, new Vector2(-.030f + i * .030f, .006f)).localRotation = Quaternion.Euler(24f, 0f, 0f);
            elec.Caption(font, elecNames[i], new Vector2(-.030f + i * .030f, -.022f), .00038f);
        }
        elec.Caption(font, "ELEC", new Vector2(0f, .036f), .00060f);
        elec.Finish();

        Panel coil = DeckPanel("ConsoleCoil", root, side, across, 1.25f, false, .100f, .220f, layer);
        MakeToggle("CoilChargeToggle", coil, new Vector2(-.020f, .045f)).localRotation = Quaternion.Euler(26f, 0f, 0f);
        MakeGuard("CoilChargeGuard", coil, new Vector2(-.020f, .045f), SkylarkMeshKit.HazardYellow);
        MakeToggle("CoilDumpToggle", coil, new Vector2(.022f, .045f)).localRotation = Quaternion.Euler(26f, 0f, 0f);
        MakeGuard("CoilDumpGuard", coil, new Vector2(.022f, .045f), SkylarkMeshKit.SwitchRed);
        Knob(coil, new Vector2(0f, -.020f), .012f);
        coilReadyLed = MakeLed("CoilReadyLed", coil, new Vector2(-.018f, -.075f), new Vector2(.018f, .009f), font, "RDY", .00030f);
        coilLowLed = MakeLed("CoilLowLed", coil, new Vector2(.018f, -.075f), new Vector2(.018f, .009f), font, "LOW", .00030f);
        coil.Caption(font, "COIL", new Vector2(0f, .095f), .00060f);
        coil.Caption(font, "CHG", new Vector2(-.020f, .014f), .00038f);
        coil.Caption(font, "DUMP", new Vector2(.022f, .014f), .00038f);
        coil.Caption(font, "RATE", new Vector2(0f, -.045f), .00038f);
        coil.Finish();

        Panel arm = DeckPanel("ConsoleArm", root, side, .505f, 1.54f, false, .066f, .220f, layer, .006f);
        masterArmToggle = MakeToggle("MasterArmToggle", arm, new Vector2(0f, .050f));
        masterArmGuard = MakeGuard("MasterArmGuard", arm, new Vector2(0f, .050f), SkylarkMeshKit.SwitchRed);
        MakeToggle("JettisonToggle", arm, new Vector2(0f, -.035f)).localRotation = Quaternion.Euler(26f, 0f, 0f);
        MakeGuard("JettisonGuard", arm, new Vector2(0f, -.035f), SkylarkMeshKit.HazardYellow);
        arm.Caption(font, "ARM", new Vector2(0f, .095f), .00060f);
        arm.Caption(font, "MASTER", new Vector2(0f, .020f), .00038f);
        arm.Caption(font, "JETT", new Vector2(0f, -.065f), .00038f);
        arm.Finish();

        Panel link = WallPanel("WallC2Link", root, side, 1.425f, .09f, .26f, .10f, layer);
        Knob(link, new Vector2(-.090f, -.004f), .013f);
        Knob(link, new Vector2(-.045f, -.004f), .013f);
        MakeToggle("C2XmitToggle", link, new Vector2(.010f, -.004f)).localRotation = Quaternion.Euler(24f, 0f, 0f);
        MakeToggle("C2SquelchToggle", link, new Vector2(.045f, -.004f)).localRotation = Quaternion.Euler(-24f, 0f, 0f);
        linkLed = MakeLed("C2LinkLed", link, new Vector2(.095f, -.004f), new Vector2(.022f, .012f), font, "LINK", .00038f);
        link.Caption(font, "C2 LINK", new Vector2(0f, .038f), .00060f);
        link.Caption(font, "CHAN", new Vector2(-.090f, -.034f), .00038f);
        link.Caption(font, "VOL", new Vector2(-.045f, -.034f), .00038f);
        link.Caption(font, "XMIT", new Vector2(.010f, -.034f), .00038f);
        link.Caption(font, "SQL", new Vector2(.045f, -.034f), .00038f);
        link.Finish();
    }

    private static Panel DeckPanel(string name, Transform root, float side, float across, float z, bool aftDeck, float width, float length, int layer, float raise = 0f)
    {
        float y = -.057f + (across - .44f) * .25f + (aftDeck ? .008f : 0f);
        Transform frame = Frame(name, root, new Vector3(side * across, y, z), Quaternion.Euler(0f, 0f, side * DeckRoll) * Quaternion.Euler(90f, 0f, 0f), layer);
        var panel = new Panel(name, frame, DeckFace - raise, layer);
        panel.Plate(width, length, .001f);
        return panel;
    }

    private static Panel WallPanel(string name, Transform root, float side, float z, float y, float width, float height, int layer)
    {
        float x = .597f - .125f * (z - 1.22f);
        Transform frame = Frame(name, root, new Vector3(side * x, y, z), Quaternion.Euler(0f, side * WallYaw, 0f), layer);
        var panel = new Panel(name, frame, WallFace, layer);
        panel.Plate(width, height, .0025f);
        return panel;
    }

    private static Transform Frame(string name, Transform parent, Vector3 localPos, Quaternion localRot, int layer)
    {
        var go = new GameObject(name) { layer = layer };
        go.transform.SetParent(parent, false);
        go.transform.SetLocalPositionAndRotation(localPos, localRot);
        return go.transform;
    }

    // Lamp: a lens recessed 1.25 mm inside a dark bezel; only the lens is emissive, and an optional legend sits on it.
    private Renderer MakeLed(string name, Panel panel, Vector2 at, Vector2 size, TMP_FontAsset font = null, string legend = null, float legendScale = 0f)
    {
        const float rim = .0015f;
        panel.Hardware.Bezel(new Vector3(at.x, at.y, panel.Face - .001f), size + Vector2.one * (2f * rim), size, .003f, .0012f, .0006f, 1);
        var lens = new SkylarkMeshKit.Builder();
        lens.Box(Vector3.zero, new Vector3(size.x, size.y, .0015f));
        Renderer renderer = lens.Attach(name, panel.Frame, new Vector3(at.x, at.y, panel.Face - .0005f), Quaternion.identity, Vector3.one,
            SkylarkMeshKit.LampBase, panel.Layer, false).GetComponent<Renderer>();
        if (legend != null)
        {
            TextMeshPro text = AddCaption(font, panel.Frame, legend, new Vector3(at.x, at.y, panel.Face - .0018f), legendScale, panel.Layer);
            if (text != null)
            {
                buildLamps.Add(renderer);
                buildLegends.Add(text);
            }
        }
        return renderer;
    }

    private static Transform MakeToggle(string name, Panel panel, Vector2 at)
    {
        panel.Hardware.Cylinder(new Vector3(at.x, at.y, panel.Face + .0005f), new Vector3(at.x, at.y, panel.Face - .0075f), .007f, .0065f, 16);
        Transform pivot = Frame(name + "Pivot", panel.Frame, new Vector3(at.x, at.y, panel.Face - .0055f), Quaternion.identity, panel.Layer);
        var batMesh = new SkylarkMeshKit.Builder();
        batMesh.Cylinder(Vector3.zero, new Vector3(0f, 0f, -.021f), .0025f, .004f, 16);
        // Ball tip from two frustums; it ends at face -.0305, just short of the guard frames (face -.0315).
        batMesh.Cylinder(new Vector3(0f, 0f, -.021f), new Vector3(0f, 0f, -.023f), .004f, .0045f, 12);
        batMesh.Cylinder(new Vector3(0f, 0f, -.023f), new Vector3(0f, 0f, -.025f), .0045f, .0025f, 12);
        batMesh.Attach(name + "Bat", pivot, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.Chrome, panel.Layer);
        return pivot;
    }

    // Flip guard over a toggle at `at`: hinged 18 mm above it, a thin U-cover (two cheeks down to the plate and a top frame open
    // in the middle) clears the bat tip (z face-.034), so the switch stays visible through the cover.
    private static Transform MakeGuard(string name, Panel panel, Vector2 at, Material material)
    {
        float hingeZ = panel.Face - .001f;
        panel.Hardware.Cylinder(new Vector3(at.x - .012f, at.y + .018f, hingeZ - .002f), new Vector3(at.x + .012f, at.y + .018f, hingeZ - .002f), .0025f, .0025f, 12);
        Transform hinge = Frame(name, panel.Frame, new Vector3(at.x, at.y + .018f, hingeZ), Quaternion.identity, panel.Layer);
        var guard = new SkylarkMeshKit.Builder();
        foreach (float sx in new[] { -1f, 1f })
        {
            guard.Box(new Vector3(sx * .0085f, -.018f, -.015f), new Vector3(.002f, .034f, .034f));
            guard.Box(new Vector3(sx * .0075f, -.018f, -.032f), new Vector3(.005f, .034f, .003f));
        }
        guard.Box(new Vector3(0f, -.0015f, -.032f), new Vector3(.020f, .003f, .003f));
        guard.Box(new Vector3(0f, -.0335f, -.032f), new Vector3(.020f, .003f, .003f));
        guard.Attach(name + "Cap", hinge, Vector3.zero, Quaternion.identity, Vector3.one, material, panel.Layer);
        return hinge;
    }

    private static void Knob(Panel panel, Vector2 at, float radius)
    {
        float f = panel.Face;
        panel.Black.Cylinder(new Vector3(at.x, at.y, f + .0005f), new Vector3(at.x, at.y, f - .004f), radius * 1.2f, radius * 1.2f, 20);
        panel.Black.Cylinder(new Vector3(at.x, at.y, f - .004f), new Vector3(at.x, at.y, f - .013f), radius, radius * .9f, 20);
        panel.White.Box(new Vector3(at.x, at.y + radius * .45f, f - .0135f), new Vector3(.0022f, radius * .8f, .0015f));
    }

    private static void Breaker(Panel panel, Vector2 at)
    {
        float f = panel.Face;
        panel.Black.Cylinder(new Vector3(at.x, at.y, f + .0005f), new Vector3(at.x, at.y, f - .013f), .0055f, .005f, 12);
        panel.White.HollowRing(new Vector3(at.x, at.y, f - .0045f), Vector3.forward, .0055f, .0072f, .003f, 12);
    }

    private static TextMeshPro AddCaption(TMP_FontAsset font, Transform parent, string textValue, Vector3 localPos, float scale, int layer)
    {
        if (font == null) return null;
        var go = new GameObject("Lbl_" + textValue, typeof(RectTransform), typeof(TextMeshPro)) { layer = layer };
        var tmp = go.GetComponent<TextMeshPro>();
        tmp.rectTransform.SetParent(parent, false);
        tmp.rectTransform.SetLocalPositionAndRotation(localPos, Quaternion.identity);
        tmp.rectTransform.localScale = Vector3.one * scale;
        tmp.rectTransform.sizeDelta = new Vector2(80f, 18f);
        tmp.font = font;
        tmp.fontSize = 14f;
        tmp.isOrthographic = true;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.enableWordWrapping = false;
        tmp.color = new Color(.68f, .76f, .78f);
        tmp.text = textValue;
        tmp.renderer.shadowCastingMode = ShadowCastingMode.Off;
        return tmp;
    }

    private void Awake()
    {
        mpb = new MaterialPropertyBlock();
        lampLegends = new Dictionary<Renderer, TextMeshPro>();
        if (legendLamps != null && legendTexts != null)
            for (int i = 0; i < legendLamps.Length && i < legendTexts.Length; i++)
                if (legendLamps[i] != null) lampLegends[legendLamps[i]] = legendTexts[i];
        if (pedalL != null) pedalRestL = pedalL.localPosition;
        if (pedalR != null) pedalRestR = pedalR.localPosition;
        if (pedalPlateL != null) plateRestL = pedalPlateL.localRotation;
        if (pedalPlateR != null) plateRestR = pedalPlateR.localRotation;
        if (thumbwheel != null) thumbRest = thumbwheel.localRotation;
        if (aircraft == null) return;
        LandingGear[] allGears = aircraft.GetComponentsInChildren<LandingGear>(true);
        gears = new LandingGear[3];
        foreach (LandingGear g in allGears)
        {
            if (g.steering) gears[0] = g;
            else if (g.name.Contains("_L_") || g.name.Contains("_L")) gears[1] = g;
            else gears[2] = g;
        }
        Canopy[] canopies = aircraft.canopies;
        if (canopies != null && canopies.Length > 0) canopy = canopies[0];
        flight = aircraft.GetComponent<SkylarkFlightMode>();
        drive = aircraft.GetComponent<SkylarkDrive>();
        mast = aircraft.GetComponent<SkylarkMast>();
        turret = aircraft.GetComponent<SkylarkTurret>();
        navLights = aircraft.GetComponentInChildren<NavLights>(true);
        if (navLights != null)
        {
            NavLights.NavLight[] navArr = navLights.navLights;
            if (navArr != null && navArr.Length > 0) navSourceLens = navArr[0].renderer;
            // SkylarkLights binds the gear-mounted landing lamp as record 3.
            if (navArr != null && navArr.Length > 3) landingLens = navArr[3].renderer;
        }
        inputs = aircraft.GetInputs();
    }

    private void LateUpdate()
    {
        if (aircraft == null || gearKnobLed == null) return;
        bool visible = gearKnobLed.enabled && gearKnobLed.gameObject.activeInHierarchy;
        if (consoleFloods != null)
        {
            // Night only: by day the warm floods only tinted the whole cockpit.
            LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
            bool night = level != null && WeatherViewSample.IsNightHour(Mathf.Repeat(level.timeOfDay, 24f));
            bool floodOn = night && visible && !aircraft.disabled && aircraft.Ignition && cockpitPart != null && !cockpitPart.IsDetached();
            for (int i = 0; i < consoleFloods.Length; i++)
                if (consoleFloods[i] != null && consoleFloods[i].enabled != floodOn) consoleFloods[i].enabled = floodOn;
        }
        if (!visible) return;

        float dt = Time.deltaTime;
        bool hasPower = !aircraft.disabled && aircraft.Ignition && cockpitPart != null && !cockpitPart.IsDetached();

        bool gearDown = aircraft.gearState == LandingGear.GearState.LockedExtended || aircraft.gearState == LandingGear.GearState.Extending;
        gearPos = Mathf.MoveTowards(gearPos, gearDown ? 1f : 0f, dt * 6f);
        // +x tips the lever up the plate, so gear down (gearPos 1) puts the wheel low, as on every gear handle.
        if (gearLever != null) gearLever.localRotation = Quaternion.Euler(Mathf.Lerp(26f, -26f, gearPos), 0f, 0f);

        bool plane = flight != null && flight.Mode == VectorMode.Plane;
        modePos = Mathf.MoveTowards(modePos, plane ? 1f : 0f, dt * 8f);
        if (modeSwitch != null) modeSwitch.localRotation = Quaternion.Euler(Mathf.Lerp(-26f, 26f, modePos), 0f, 0f);

        float targetDial = drive == null ? 0f : drive.Mode == DriveMode.Auto ? -42f : drive.Mode == DriveMode.Ev ? 0f : 42f;
        driveAngle = Mathf.MoveTowards(driveAngle, targetDial, dt * 240f);
        if (driveKnob != null) driveKnob.localRotation = Quaternion.Euler(0f, 0f, -driveAngle);

        bool mastUp = mast != null && mast.Deployed;
        mastPos = Mathf.MoveTowards(mastPos, mastUp ? 1f : 0f, dt * 7f);
        if (mastGuard != null) mastGuard.localRotation = Quaternion.Euler(Mathf.Lerp(0f, 72f, mastPos), 0f, 0f);
        if (mastSwitch != null) mastSwitch.localRotation = Quaternion.Euler(Mathf.Lerp(26f, -26f, mastPos), 0f, 0f);

        bool armed = aircraft.weaponStations.Count > 0 && aircraft.weaponManager.currentWeaponStation == aircraft.weaponStations[0];
        armPos = Mathf.MoveTowards(armPos, armed ? 1f : 0f, dt * 8f);
        if (armSwitch != null) armSwitch.localRotation = Quaternion.Euler(Mathf.Lerp(26f, -26f, armPos), 0f, 0f);
        if (masterArmGuard != null) masterArmGuard.localRotation = Quaternion.Euler(Mathf.Lerp(0f, 72f, armPos), 0f, 0f);
        if (masterArmToggle != null) masterArmToggle.localRotation = Quaternion.Euler(Mathf.Lerp(26f, -26f, armPos), 0f, 0f);

        float openAmt = canopy != null ? canopy.openAmount : 0f;
        canopyPos = Mathf.MoveTowards(canopyPos, openAmt > .05f ? 1f : 0f, dt * 5f);
        if (canopyLockHandle != null) canopyLockHandle.localRotation = Quaternion.Euler(canopyPos * -30f, 0f, 0f);
        if (ecsToggle != null) ecsToggle.localRotation = Quaternion.Euler(aircraft.Ignition ? 24f : -24f, 0f, 0f);
        if (driveToggle != null) driveToggle.localRotation = Quaternion.Euler(drive != null && drive.Electric ? 24f : -24f, 0f, 0f);
        if (navToggle != null)
        {
            bool navOn = navSourceLens != null && navSourceLens.sharedMaterial != null && navSourceLens.sharedMaterial.name.Contains("Lit");
            navToggle.localRotation = Quaternion.Euler(navOn ? 24f : -24f, 0f, 0f);
        }

        if (inputs != null)
        {
            // Right rudder (positive yaw) pushes the right pedal forward (+z) and brings the left one back.
            if (pedalL != null) pedalL.localPosition = pedalRestL + new Vector3(0f, 0f, -inputs.yaw * .05f);
            if (pedalR != null) pedalR.localPosition = pedalRestR + new Vector3(0f, 0f, inputs.yaw * .05f);
            Quaternion toe = Quaternion.Euler(inputs.brake * 18f, 0f, 0f);
            if (pedalPlateL != null) pedalPlateL.localRotation = plateRestL * toe;
            if (pedalPlateR != null) pedalPlateR.localRotation = plateRestR * toe;
        }
        if (thumbwheel != null && flight != null)
            thumbwheel.localRotation = thumbRest * Quaternion.Euler(flight.Angle, 0f, 0f);

        if (turret != null)
        {
            if (lastShots >= 0 && turret.Shots > lastShots) shotFlash = .08f;
            lastShots = turret.Shots;
            if (shotFlash > 0f) shotFlash = Mathf.Max(0f, shotFlash - dt);
        }

        if (Time.unscaledTime < nextSlow && shotFlash <= 0f) return;
        nextSlow = Time.unscaledTime + .10f;

        if (!hasPower)
        {
            SetAllDark();
            return;
        }
        powered = true;

        bool blink = Mathf.FloorToInt(Time.unscaledTime * 3.5f) % 2 == 0;
        bool transit = aircraft.gearState == LandingGear.GearState.Extending || aircraft.gearState == LandingGear.GearState.Retracting;
        SetLed(gearKnobLed, transit ? LedRed : LedOff, transit ? 1.2f : 0f);

        if (gearWheelLeds != null)
        {
            for (int i = 0; i < gearWheelLeds.Length; i++)
            {
                bool missing = gears == null || i >= gears.Length || gears[i] == null || !gears[i].enabled && gearDown;
                Color col = missing ? LedRed : transit ? (blink ? LedAmber : LedOff) : gearDown ? LedGreen : LedOff;
                float mul = missing ? 1.1f : transit ? (blink ? 1.1f : 0f) : gearDown ? 1.1f : 0f;
                SetLed(gearWheelLeds[i], col, mul);
            }
        }
        bool hover = flight != null && flight.Angle >= 85f;
        SetLed(hoverLed, hover ? LedCyan : LedOff, hover ? .95f : 0f);
        bool landingLit = landingLens != null && landingLens.sharedMaterial != null && landingLens.sharedMaterial.name.Contains("Lit");
        SetLed(landingLed, landingLit ? LedGreen : LedOff, landingLit ? 1.0f : 0f);
        SetLed(modeDrnLed, !plane ? LedCyan : LedOff, !plane ? 1.0f : 0f);
        SetLed(modePlnLed, plane ? LedGreen : LedOff, plane ? 1.0f : 0f);
        SetLed(c2TxLed, mastUp ? (blink ? LedAmber : LedAmber * .35f) : LedOff, mastUp ? 1.1f : 0f);
        SetLed(linkLed, mastUp ? LedGreen : LedOff, mastUp ? .9f : 0f);

        float charge = drive != null ? drive.Charge : 0f;
        bool lowCoil = charge < SkylarkDrive.Floor;
        SetLed(coilReadyLed, lowCoil ? LedOff : LedCyan, lowCoil ? 0f : .8f);
        SetLed(coilLowLed, lowCoil && blink ? LedRed : LedOff, lowCoil && blink ? 1.1f : 0f);
        if (coilChargeLeds != null)
        {
            for (int i = 0; i < coilChargeLeds.Length; i++)
            {
                bool segLit = charge >= (i + .5f) / coilChargeLeds.Length;
                Color c = lowCoil ? (i == 0 && blink ? LedRed : LedOff)
                    : segLit ? (shotFlash > 0f ? LedCyan * 1.4f : (drive != null && drive.Electric ? LedCyan * .65f : LedCyan))
                    : LedOff;
                float mul = lowCoil ? (i == 0 && blink ? 1.2f : 0f) : segLit ? (shotFlash > 0f ? 1.6f : 1.0f) : 0f;
                SetLed(coilChargeLeds[i], c, mul);
            }
        }

        bool boost = drive != null && drive.Boost;
        bool battLow = charge < .15f;
        bool dry = drive != null && drive.Dry;
        bool canopyOpen = openAmt > .05f;
        // Same order as AnnunciatorLabels: BST, BAT, FUL, CNP.
        annCols[0] = boost ? LedAmber : LedOff;
        annCols[1] = battLow ? (blink ? LedAmber : LedOff) : LedOff;
        annCols[2] = dry ? LedAmber : LedOff;
        annCols[3] = canopyOpen ? LedRed : LedOff;
        if (annunciatorLeds != null)
            for (int i = 0; i < annunciatorLeds.Length; i++)
                SetLed(annunciatorLeds[i], annCols[i], annCols[i] != LedOff ? 1.05f : 0f);
        SetKeypad(KeyBacklight);
    }

    private void SetAllDark()
    {
        powered = false;
        SetLed(gearKnobLed, LedOff, 0f);
        SetLed(hoverLed, LedOff, 0f);
        SetLed(landingLed, LedOff, 0f);
        SetLed(modeDrnLed, LedOff, 0f);
        SetLed(modePlnLed, LedOff, 0f);
        SetLed(c2TxLed, LedOff, 0f);
        SetLed(linkLed, LedOff, 0f);
        SetLed(coilReadyLed, LedOff, 0f);
        SetLed(coilLowLed, LedOff, 0f);
        if (gearWheelLeds != null) foreach (Renderer r in gearWheelLeds) SetLed(r, LedOff, 0f);
        if (coilChargeLeds != null) foreach (Renderer r in coilChargeLeds) SetLed(r, LedOff, 0f);
        if (annunciatorLeds != null) foreach (Renderer r in annunciatorLeds) SetLed(r, LedOff, 0f);
        SetKeypad(LegendDark);
    }

    private void SetKeypad(Color legend)
    {
        if (keypadTexts == null) return;
        foreach (TextMeshPro key in keypadTexts)
            if (key != null && key.color != legend) key.color = legend;
    }

    private void SetLed(Renderer renderer, Color color, float emissionMultiplier)
    {
        if (renderer == null) return;
        SkylarkMeshKit.SetLamp(renderer, mpb, color == LedOff ? LedOff : color * .45f, color * emissionMultiplier);
        if (lampLegends != null && lampLegends.TryGetValue(renderer, out TextMeshPro legend) && legend != null)
            legend.color = color != LedOff ? LegendOnLamp : powered ? LegendPowered : LegendDark;
    }

    // One panel's shared meshes: plate, then dark hardware (screws, bezels, toggle bases), black knobs and white marks.
    private sealed class Panel
    {
        internal readonly Transform Frame;
        internal readonly float Face;
        internal readonly int Layer;
        internal readonly SkylarkMeshKit.Builder Hardware = new SkylarkMeshKit.Builder();
        internal readonly SkylarkMeshKit.Builder Black = new SkylarkMeshKit.Builder();
        internal readonly SkylarkMeshKit.Builder White = new SkylarkMeshKit.Builder();
        private readonly string name;

        internal Panel(string name, Transform frame, float face, int layer)
        {
            this.name = name;
            Frame = frame;
            Face = face;
            Layer = layer;
        }

        // Plate from `back` (sunk into the host surface) to the face, with a screw head in each corner.
        internal void Plate(float width, float height, float back)
        {
            var plate = new SkylarkMeshKit.Builder();
            plate.Box(new Vector3(0f, 0f, (Face + back) * .5f), new Vector3(width, height, back - Face));
            plate.Attach(name + "Plate", Frame, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.PanelGrey, Layer);
            foreach (float sx in new[] { -1f, 1f })
                foreach (float sy in new[] { -1f, 1f })
                {
                    var at = new Vector3(sx * (width * .5f - .006f), sy * (height * .5f - .006f), 0f);
                    Hardware.Cylinder(at + new Vector3(0f, 0f, Face + .0005f), at + new Vector3(0f, 0f, Face - .0012f), .0022f, .0022f, 12);
                }
        }

        internal void Caption(TMP_FontAsset font, string text, Vector2 at, float scale) =>
            AddCaption(font, Frame, text, new Vector3(at.x, at.y, Face - .0005f), scale, Layer);

        internal void Finish()
        {
            if (!Hardware.IsEmpty) Hardware.Attach(name + "Hardware", Frame, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.DarkAlloy, Layer);
            if (!Black.IsEmpty) Black.Attach(name + "Knobs", Frame, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.KnobBlack, Layer);
            if (!White.IsEmpty) White.Attach(name + "Marks", Frame, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.ConsoleWhite, Layer, false);
        }
    }
}

internal sealed class SkylarkFlightStrip : MonoBehaviour
{
    private static Material glassMaterial, bezelMaterial;
    private static Mesh glassMesh;

    private static readonly Color Normal = new Color(.66f, .84f, .83f);
    private static readonly Color Standby = new Color(.63f, .72f, .76f);
    private static readonly Color Caution = new Color(1f, .68f, .31f);
    private static readonly string[] Headers = { "FLIGHT", "FANS DEG", "DRIVE / PACK", "C2 MAST" };

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private UnitPart cockpit;
    [SerializeField] private MeshRenderer housing;
    [SerializeField] private TextMeshPro[] readouts;
    [SerializeField] private Transform batteryBar;
    [SerializeField] private MeshRenderer batteryBarRenderer;
    private MaterialPropertyBlock barBlock;
    private SkylarkFlightMode flight;
    private SkylarkDrive drive;
    private SkylarkMast mast;
    private float nextSample;
    private int angleShown = -1, chargeShown = -1, mastShown = -1;
    private string modeShown, driveShown;
    private bool dark, cautionShown;

    internal static void Install(Aircraft aircraft, UnitPart cockpit, Transform screen)
    {
        if (GameManager.IsHeadless || !screen.TryGetComponent(out MeshFilter screenMesh) || screenMesh.sharedMesh == null) return;
        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        TMP_FontAsset font = AvType.Face(AvFace.Mono);
        if (lit == null || font == null) return;

        Bounds bounds = screenMesh.sharedMesh.bounds;

        float size = bounds.size.x / .98139f;
        var panel = new GameObject("SkylarkFlightStrip", typeof(MeshFilter), typeof(MeshRenderer), typeof(SkylarkFlightStrip));
        Transform mount = panel.transform;
        mount.SetParent(screen, false);
        mount.SetLocalPositionAndRotation(bounds.center + new Vector3(0f, -.103f, -.196f) * size, Quaternion.LookRotation(new Vector3(0f, .848f, -.53f), new Vector3(0f, .53f, .848f)));
        mount.localScale = Vector3.one * (.92f * size);
        panel.GetComponent<MeshFilter>().sharedMesh = MakeGlass();
        var surface = panel.GetComponent<MeshRenderer>();
        if (glassMaterial == null) glassMaterial = Finish(lit, "Skylark anti-glare instrument glass", new Color(.018f, .029f, .033f), .55f);
        if (bezelMaterial == null) bezelMaterial = Finish(lit, "Skylark graphite bezel", new Color(.09f, .105f, .112f), .24f);
        surface.sharedMaterial = glassMaterial;
        surface.shadowCastingMode = ShadowCastingMode.Off;
        var bezel = new SkylarkMeshKit.Builder();
        bezel.Bezel(new Vector3(0f, 0f, -.0015f), new Vector2(.620f, .072f), new Vector2(.596f, .054f), .027f, .010f, .002f, 5);
        bezel.Attach("FlightStripBezel", mount, Vector3.zero, Quaternion.identity, Vector3.one,
            bezelMaterial, mount.gameObject.layer, castShadows: false);

        var strip = panel.GetComponent<SkylarkFlightStrip>();
        strip.aircraft = aircraft;
        strip.cockpit = cockpit;
        strip.housing = surface;
        strip.readouts = new TextMeshPro[Headers.Length];
        for (int i = 0; i < strip.readouts.Length; i++)
        {
            var field = new GameObject(Headers[i], typeof(RectTransform), typeof(TextMeshPro));
            var text = field.GetComponent<TextMeshPro>();
            text.rectTransform.SetParent(mount, false);
            text.rectTransform.localPosition = new Vector3((i - 1.5f) * .151f, .001f, -.013f);
            text.rectTransform.localScale = Vector3.one * .00155f;
            text.rectTransform.sizeDelta = new Vector2(94f, 38f);
            text.font = font;
            text.fontSize = 17f;
            text.isOrthographic = true;
            text.alignment = TextAlignmentOptions.Center;
            text.enableWordWrapping = false;
            text.color = Normal;
            text.text = string.Empty;
            text.renderer.shadowCastingMode = ShadowCastingMode.Off;
            strip.readouts[i] = text;
        }

        var trim = new SkylarkMeshKit.Builder();
        for (int d = 0; d < 3; d++)
            trim.Box(new Vector3((d - 1f) * .151f, 0f, -.0126f), new Vector3(.0022f, .048f, .002f));
        foreach (float cx in new[] { -.298f, .298f })
            foreach (float cy in new[] { -.024f, .024f })
                trim.Cylinder(new Vector3(cx, cy, -.016f), new Vector3(cx, cy, -.013f), .004f, .004f, 12);
        trim.Attach("FlightStripTrim", mount, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.DarkAlloy, mount.gameObject.layer, castShadows: false);

        var barMesh = new SkylarkMeshKit.Builder();
        barMesh.Box(new Vector3(.052f, 0f, 0f), new Vector3(.104f, .0045f, .0018f));
        Transform bar = barMesh.Attach("FlightStripBattBar", mount, new Vector3(1.5f * .151f - .203f, -.0275f, -.0132f), Quaternion.identity, Vector3.one, SkylarkMeshKit.LampBase, mount.gameObject.layer, castShadows: false);
        strip.batteryBar = bar;
        strip.batteryBarRenderer = bar.GetComponent<MeshRenderer>();
    }

    private static Material Finish(Shader shader, string name, Color color, float smoothness)
    {
        var material = new Material(shader) { name = name, hideFlags = HideFlags.DontUnloadUnusedAsset };
        material.SetColor("_BaseColor", color);
        material.SetFloat("_Smoothness", smoothness);
        return material;
    }

    // Glass face only, set back 3 mm behind the bezel lip and a little larger than its opening; this renderer is the
    // strip's visibility probe, so it stays on the SkylarkFlightStrip object.
    private static Mesh MakeGlass()
    {
        if (glassMesh != null) return glassMesh;
        const float x = .301f, y = .029f, z = -.012f;
        glassMesh = new Mesh
        {
            name = "Skylark flight strip glass",
            hideFlags = HideFlags.DontUnloadUnusedAsset,
            vertices = new[] { new Vector3(-x, -y, z), new Vector3(x, -y, z), new Vector3(x, y, z), new Vector3(-x, y, z) },
            normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back },
            uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up },
            triangles = new[] { 0, 3, 2, 0, 2, 1 }
        };
        glassMesh.RecalculateTangents();
        return glassMesh;
    }

    private void Start()
    {
        if (aircraft == null) return;
        flight = aircraft.GetComponent<SkylarkFlightMode>();
        drive = aircraft.GetComponent<SkylarkDrive>();
        mast = aircraft.GetComponent<SkylarkMast>();
        barBlock = new MaterialPropertyBlock();
    }

    private void LateUpdate()
    {
        if (housing == null || !housing.enabled || Time.unscaledTime < nextSample) return;
        nextSample = Time.unscaledTime + .15f;
        bool offline = aircraft == null || cockpit == null || flight == null || drive == null || mast == null
            || aircraft.disabled || !aircraft.Ignition || cockpit.IsDetached();
        if (offline)
        {
            if (!dark)
            {
                foreach (TextMeshPro readout in readouts) readout.text = string.Empty;
                SkylarkMeshKit.SetLamp(batteryBarRenderer, barBlock, new Color(.03f, .04f, .04f), Color.black);
            }
            dark = true;
            return;
        }

        string modeText = flight.Holding ? "HOLD" : flight.DroneArmed ? "ARM" : SkylarkFlightMode.Name(flight.Mode);
        int angle = Mathf.RoundToInt(flight.Angle);
        int charge = Mathf.RoundToInt(drive.Charge * 100f);
        string power = drive.Electric ? "EV" : drive.Dry ? "DRY" : drive.Boost ? "BST" : "HYB";
        bool caution = drive.Boost || drive.Charge <= SkylarkDrive.Floor;
        int mastState = mast.Deployed ? 1 : 0;
        if (dark || modeShown != modeText) Write(0, modeText, Normal);
        if (dark || angleShown != angle) Write(1, angle.ToString("00"), Standby);
        if (dark || chargeShown != charge || driveShown != power || cautionShown != caution)
        {
            Write(2, power + " " + charge + "%", caution ? Caution : Normal);
            if (batteryBar != null)
            {
                batteryBar.localScale = new Vector3(Mathf.Max(.04f, drive.Charge), 1f, 1f);
                Color barColor = caution ? Caution : Normal;
                SkylarkMeshKit.SetLamp(batteryBarRenderer, barBlock, barColor * .35f, barColor * .95f);
            }
        }
        if (dark || mastShown != mastState) Write(3, mast.Deployed ? "DEPLOYED" : "STOWED", mast.Deployed ? Caution : Standby);
        modeShown = modeText;
        angleShown = angle;
        chargeShown = charge;
        driveShown = power;
        mastShown = mastState;
        cautionShown = caution;
        dark = false;
    }

    private void Write(int index, string value, Color color)
    {
        readouts[index].color = color;
        readouts[index].text = "<size=62%>" + Headers[index] + "</size>\n" + value;
    }

}

internal static class SkylarkStatusDisplay
{
    private static readonly Dictionary<string, Sprite> sprites = new Dictionary<string, Sprite>();
    internal static int BoundParts { get; private set; }

    internal static void RefitStores(Aircraft aircraft, Cockpit cockpit)
    {
        if (GameManager.IsHeadless) return;
        GameObject source = cockpit.tacScreenUIPrefab;
        if (source == null || source.GetComponentInChildren<PylonIndicator>(true) == null) return;
        Texture2D texture = AssetStore.Texture("BoscaliSummer.Skylark.FrontProfile.png", maxBytes: 1024 * 1024);
        if (texture == null) return;

        GameObject display = Object.Instantiate(source, aircraft.transform.parent);
        display.name = "BS_Skylark_TacScreen";
        PylonIndicator indicator = display.GetComponentInChildren<PylonIndicator>(true);
        Image profile = indicator.GetComponent<Image>();
        PylonIndicator.PylonElementSet[] oldSets = indicator.pylonElementSets;
        HardpointSet[] stations = aircraft.weaponManager.hardpointSets;
        if (profile == null || oldSets == null || stations == null || oldSets.Length < stations.Length)
        {
            Object.DestroyImmediate(display);
            return;
        }
        profile.sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect);
        profile.sprite.name = "BS_Skylark_StoresProfile";
        profile.color = Color.white;
        profile.preserveAspect = true;

        var sets = new PylonIndicator.PylonElementSet[stations.Length];
        for (int i = 0; i < oldSets.Length; i++)
        {
            PylonIndicator.PylonElementSet set = oldSets[i];
            Image[] markers = set.pylonImages;
            if (i >= stations.Length)
            {
                foreach (Image marker in markers) marker.gameObject.SetActive(false);
                continue;
            }
            sets[i] = set;
            Vector3 location = aircraft.transform.InverseTransformPoint(stations[i].hardpoints[0].transform.position);

            float x = -location.x * 47f / SkylarkTemplate.Scale;
            if (Mathf.Abs(x) < 1f) x = i == 0 ? -10f : 10f;
            foreach (Image marker in markers)
            {
                marker.rectTransform.anchoredPosition = new Vector2(x, -46f);
                marker.rectTransform.sizeDelta = new Vector2(11f, 8f);
            }
        }
        indicator.pylonElementSets = sets;
        SkylarkTacticalVector.Install(display);
        cockpit.tacScreenUIPrefab = display;
    }

    internal static void Refit(Aircraft aircraft, AircraftParameters parameters, Dictionary<string, Transform> nodes)
    {
        Sprite outline = LoadSprite("BS_Skylark_Status", true);

        UnitPart[] rawParts = aircraft.GetComponentsInChildren<UnitPart>(true);
        var parts = new List<UnitPart>(rawParts.Length);
        var masks = new Dictionary<UnitPart, Sprite>(rawParts.Length);
        for (int i = 0; i < rawParts.Length; i++)
        {
            UnitPart part = rawParts[i];
            if (part.name == "elevator_R" || part.name == "nozzle_main") continue;
            parts.Add(part);
            masks[part] = LoadSprite("BS_Skylark_Status_" + part.name, true);
        }
        if (parameters.StatusDisplay == null) throw new InvalidOperationException("Native status display is unavailable.");

        GameObject prefab = Object.Instantiate(parameters.StatusDisplay, aircraft.transform.parent);
        prefab.name = "BS_Skylark_StatusDisplay";
        StatusDisplay status = prefab.GetComponent<StatusDisplay>();
        Image background = status.aircraftBackground;
        var oldParts = status.statusDisplays;
        var thresholds = new Dictionary<string, float>(oldParts.Count);
        var seenImages = new HashSet<Image>();
        for (int i = 0; i < oldParts.Count; i++)
        {
            Image image = oldParts[i].partImage;
            if (image == null) continue;
            if (!thresholds.ContainsKey(image.name)) thresholds.Add(image.name, oldParts[i].redStatusThreshold);
            if (image != background && seenImages.Add(image)) Object.DestroyImmediate(image.gameObject);
        }
        background.sprite = outline;
        background.preserveAspect = true;
        background.raycastTarget = false;
        var displays = new List<PartStatusDisplay>();
        foreach (UnitPart part in parts)
        {
            Sprite mask = masks[part];
            GameObject go = new GameObject(part.name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.transform.SetParent(background.transform.parent, false);
            RectTransform rect = (RectTransform)go.transform, source = background.rectTransform;
            rect.anchorMin = source.anchorMin; rect.anchorMax = source.anchorMax; rect.pivot = source.pivot;
            rect.sizeDelta = source.sizeDelta; rect.anchoredPosition3D = source.anchoredPosition3D;
            rect.localRotation = source.localRotation; rect.localScale = source.localScale;
            rect.SetSiblingIndex(background.transform.GetSiblingIndex() + 1 + displays.Count);
            Image image = go.GetComponent<Image>();
            image.sprite = mask; image.preserveAspect = true; image.raycastTarget = false;
            image.color = new Color(1f, 1f, 0f, 0f);
            displays.Add(new PartStatusDisplay
            {
                partImage = image, redStatusThreshold = thresholds.TryGetValue(part.name, out float threshold) ? threshold : 30f,
                displayCondition = 1f
            });
        }
        status.statusDisplays = displays;
        parameters.StatusDisplay = prefab;
        BoundParts = displays.Count;
        Sprite map = LoadSprite("BS_Skylark_Icon", false);
        if (map != null)
        {
            ((Unit)aircraft).definition.mapIcon = map;
            ((Unit)aircraft).definition.mapOrient = true;
        }
    }

    private static Sprite LoadSprite(string name, bool required)
    {
        if (sprites.TryGetValue(name, out Sprite cached) && cached != null) return cached;
        Texture2D texture = SkylarkTemplate.LoadTexture(name.ToLowerInvariant() + ".png");
        if (texture == null)
        {
            if (required) throw new InvalidOperationException("Skylark status artwork is missing: " + name);
            return null;
        }
        Sprite sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect);
        sprite.name = name; sprite.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return sprites[name] = sprite;
    }
}

internal sealed class SkylarkTacticalVector : MonoBehaviour
{
    [SerializeField] private TextMeshProUGUI label;
    private SkylarkFlightMode flight;
    private VectorMode shownMode;
    private int shownAngle = -1;
    private string caption;

    internal static void Install(GameObject display)
    {
        NozzleGauge gauge = display.GetComponentInChildren<NozzleGauge>(true);
        if (gauge == null) return;
        TextMeshProUGUI label = gauge.label;
        if (label == null) return;
        gauge.gameObject.AddComponent<SkylarkTacticalVector>().label = label;
    }

    internal void Bind(Aircraft aircraft) => flight = aircraft.GetComponent<SkylarkFlightMode>();

    internal void RefreshCaption()
    {
        if (flight == null || label == null || !label.isActiveAndEnabled) return;
        VectorMode mode = flight.Mode;
        int angle = Mathf.RoundToInt(flight.Angle);
        if (shownMode != mode || shownAngle != angle)
        {
            shownMode = mode;
            shownAngle = angle;
            caption = SkylarkFlightMode.Name(mode) + " " + angle + "°";
        }
        if (label.text != caption) label.text = caption;
    }

}
