using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects.Immersion;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>
/// Single-seat cockpit of the KR-77 Krechet: seated pilot in authored KR-67 seat mesh, panoramic 3-MFD suite
/// (Screen_Main_R live tactical screen + CockpitGlass on Screen_Main_L &amp; Screen_Center), rear-hinged +46 deg amber ITO canopy,
/// HOTAS stick/throttle, day/night flood lighting, and status/stores UI pictures.
/// </summary>
internal static class Kr77Cockpit
{
    private const string PageSuffix = "_Page";
    // Station markers on the rear-aspect stores profile (shares of width): gun (stbd shoulder), ventral 4x, ventral 2x, side bays, inner, outer.
    private static readonly float[] Markers = { 0.068f, 0.025f, 0.020f, 0.102f, 0.185f, 0.240f };

    internal static void Fit(Aircraft aircraft, AircraftParameters parameters, AeroPart cockpitPart,
        Dictionary<string, Transform> nodes, Turbojet engine)
    {
        Transform root = aircraft.transform;
        global::Cockpit cockpit = aircraft.GetComponentInChildren<global::Cockpit>(true);
        if (cockpit == null) throw new InvalidOperationException("KR-77 donor has no Cockpit component.");

        int inside = cockpit.tacScreenRender.gameObject.layer;
        aircraft.cockpit = cockpitPart;
        cockpit.aircraft = aircraft;
        cockpit.transform.SetParent(cockpitPart.transform, true);
        cockpit.engineSources = engine != null ? new[] { engine.gameObject } : Array.Empty<GameObject>();

        Transform eye = nodes["CamPoint"];
        eye.rotation = root.rotation;
        SeatPilot(aircraft, cockpitPart, nodes, eye);
        aircraft.cockpitViewPoint = eye;

        // Wire live Ifrit tactical map onto Screen_Main_R (24x18 cm) and CockpitGlass across all three unobstructed MFDs.
        MeshRenderer stockTac = (MeshRenderer)cockpit.tacScreenRender;
        TargetCam targetCam = aircraft.GetComponentInChildren<TargetCam>(true);
        bool sharedTargetScreen = targetCam != null && targetCam.targetScreenRenderer == stockTac;

        Transform tacAnchor = nodes["Screen_Main_R"];
        MeshRenderer tacPane = BuildTacticalPane(tacAnchor, eye, root, 0.240f, 0.180f, new Rect(0f, 0.25f, 0.75f, 0.75f), inside);
        tacPane.sharedMaterial = stockTac.sharedMaterial;
        cockpit.tacScreenRender = tacPane;
        if (sharedTargetScreen) targetCam.targetScreenRenderer = tacPane;

        foreach (string scr in new[] { "Screen_Main_L", "Screen_Main_R", "Screen_Center" })
            if (nodes.TryGetValue(scr, out Transform st) && st != null) st.gameObject.layer = inside;

        var glassNodes = new Dictionary<string, Transform>(StringComparer.Ordinal)
        {
            ["Screen_Main_L"] = nodes["Screen_Main_L"],
            ["Screen_Main_R"] = tacPane.transform,
            ["Screen_Center"] = nodes["Screen_Center"],
        };
        CockpitGlass.Install(aircraft, cockpitPart, glassNodes, Kr77Domain.JsonKey);

        // Sidestick motion pivot; throttle and pedals are driven smoothly by Kr77Systems.
        if (nodes.TryGetValue("HOTAS_Stick", out Transform stick) && stick != null)
        {
            Transform frame = Fs76Template.Pivot("HOTAS_Stick_Frame", stick.parent, stick.position, root.rotation);
            Transform motion = Fs76Template.Pivot("HOTAS_Stick_Motion", frame, stick.position, root.rotation);
            stick.SetParent(motion, true);
            cockpit.joysticks = new[] { new global::Cockpit.Joystick { transform = motion, range = 9f } };
        }
        else cockpit.joysticks = Array.Empty<global::Cockpit.Joystick>();
        cockpit.throttles = Array.Empty<global::Cockpit.Throttle>();

        BindWarningLights(aircraft, cockpit, inside);
        BindCanopy(aircraft, cockpitPart, nodes);
        BindFloodLight(aircraft, cockpit, cockpitPart, nodes, inside);
        SplitViews(aircraft, nodes, inside);

        if (GameManager.IsHeadless) return;
        Pictures(aircraft, parameters);
        StorePicture(aircraft, cockpit);
    }

    private static void SeatPilot(Aircraft aircraft, AeroPart cockpitPart, Dictionary<string, Transform> nodes, Transform eye)
    {
        if (aircraft.pilots == null || aircraft.pilots.Length == 0 || aircraft.pilots[0] == null)
            throw new InvalidOperationException("KR-77 donor has no primary Pilot.");

        Pilot pilot = aircraft.pilots[0];
        if (aircraft.cockpitViewPoint != null)
        {
            Vector3 helmet = aircraft.transform.InverseTransformDirection(aircraft.cockpitViewPoint.position - pilot.transform.position);
            nodes["pilot"].position = eye.position - aircraft.transform.TransformDirection(new Vector3(0f, helmet.y, helmet.z));
        }
        for (int i = 1; i < aircraft.pilots.Length; i++)
            if (aircraft.pilots[i] != null) aircraft.pilots[i].gameObject.SetActive(false);
        aircraft.pilots = new[] { pilot };
        pilot.transform.SetParent(nodes["pilot"], false);
        pilot.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        pilot.aircraft = aircraft;
        pilot.unitPart = cockpitPart;
        if (pilot.pilotCollider != null) pilot.pilotCollider.enabled = true;
        foreach (Renderer r in pilot.GetComponentsInChildren<Renderer>(true))
            if (r != null && r.name.IndexOf("seat", StringComparison.OrdinalIgnoreCase) < 0)
                r.enabled = true; // EjectionSeat_Mesh in Cockpit_Interior provides the authored KR-67 seat

        if (nodes.TryGetValue("HOTAS_Stick", out Transform stick) && nodes.TryGetValue("HOTAS_Throttle", out Transform throttle))
        {
            CockpitSeatControls hands = eye.gameObject.AddComponent<CockpitSeatControls>();
            hands.occupant = pilot;
            hands.stick = stick;
            hands.throttle = throttle;
            hands.stickOnRight = true;
            hands.stickPalm = new Vector3(0f, 0.115f, 0.008f);
            hands.throttlePalm = new Vector3(0.010f, 0.095f, 0f);
            hands.stickElbow = new Vector3(0.38f, -0.50f, -0.18f);
            hands.kneeRest = new Vector3(0.16f, -0.60f, 0.50f);
            hands.ankleRest = new Vector3(0.16f, -0.76f, 0.88f);
        }
    }

    /// <summary>Builds a flat quad 1 mm in front of the screen mesh facing the pilot eye, carrying the donor TacScreen texture window.</summary>
    private static MeshRenderer BuildTacticalPane(Transform anchor, Transform eye, Transform root,
        float width, float height, Rect window, int layer)
    {
        Vector3 centre = anchor.position;
        Vector3 away = anchor.forward;
        Vector3 up = anchor.up;
        if (anchor.TryGetComponent(out MeshFilter mf) && mf.sharedMesh != null && mf.sharedMesh.isReadable && mf.sharedMesh.vertexCount >= 3)
        {
            Vector3[] verts = mf.sharedMesh.vertices;
            int[] tris = mf.sharedMesh.triangles;
            Vector3 normal = Vector3.zero;
            for (int i = 0; i + 2 < tris.Length; i += 3)
            {
                Vector3 a = anchor.TransformPoint(verts[tris[i]]);
                Vector3 b = anchor.TransformPoint(verts[tris[i + 1]]);
                Vector3 c = anchor.TransformPoint(verts[tris[i + 2]]);
                Vector3 n = Vector3.Cross(b - a, c - a);
                normal += Vector3.Dot(n, eye.position - a) < 0f ? -n : n;
            }
            if (normal.sqrMagnitude > 1e-10f)
            {
                away = -normal.normalized;
                up = Vector3.ProjectOnPlane(root.up, away).normalized;
                Vector3 right = Vector3.Cross(up, away);
                Vector3 origin = anchor.TransformPoint(verts[0]);
                float x0 = 0f, x1 = 0f, y0 = 0f, y1 = 0f, near = 0f;
                for (int i = 1; i < verts.Length; i++)
                {
                    Vector3 p = anchor.TransformPoint(verts[i]) - origin;
                    float x = Vector3.Dot(p, right), y = Vector3.Dot(p, up), z = Vector3.Dot(p, away);
                    x0 = Mathf.Min(x0, x); x1 = Mathf.Max(x1, x);
                    y0 = Mathf.Min(y0, y); y1 = Mathf.Max(y1, y);
                    near = Mathf.Min(near, z);
                }
                if (x1 - x0 > 0.04f && y1 - y0 > 0.04f)
                {
                    width = x1 - x0;
                    height = y1 - y0;
                    centre = origin + right * ((x0 + x1) * 0.5f) + up * ((y0 + y1) * 0.5f) + away * near;
                }
            }
        }
        else if (Vector3.Dot(away, eye.position - centre) > 0f)
        {
            away = -away;
            up = Vector3.ProjectOnPlane(root.up, away).normalized;
        }

        float hw = width * 0.5f, hh = height * 0.5f;
        var mesh = new Mesh
        {
            name = anchor.name + PageSuffix,
            vertices = new[] { new Vector3(-hw, -hh, 0f), new Vector3(-hw, hh, 0f), new Vector3(hw, hh, 0f), new Vector3(hw, -hh, 0f) },
            uv = new[] { window.min, new Vector2(window.xMin, window.yMax), window.max, new Vector2(window.xMax, window.yMin) },
            triangles = new[] { 0, 1, 2, 0, 2, 3 },
        };
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();

        var page = new GameObject(anchor.name + PageSuffix) { layer = layer };
        page.transform.SetParent(anchor, false);
        page.transform.SetPositionAndRotation(centre - away * 0.001f, Quaternion.LookRotation(away, up));
        page.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer renderer = page.AddComponent<MeshRenderer>();
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return renderer;
    }

    private static void BindWarningLights(Aircraft aircraft, global::Cockpit cockpit, int inside)
    {
        // Keep donor CockpitWarningLights alive for PhysicalTerrainWarning.Initialize(aircraft), but hide its stock lamp meshes.
        MeshRenderer sink = new GameObject("KR77_TerrainWarnSink") { layer = inside }.AddComponent<MeshRenderer>();
        sink.transform.SetParent(cockpit.transform, false);
        sink.shadowCastingMode = ShadowCastingMode.Off;
        sink.receiveShadows = false;
        sink.enabled = false;

        CockpitWarningLights[] stock = aircraft.GetComponentsInChildren<CockpitWarningLights>(true);
        CockpitWarningLights warning = stock.Length > 0 ? stock[0] : cockpit.gameObject.AddComponent<CockpitWarningLights>();
        for (int i = 1; i < stock.Length; i++)
            if (stock[i] != null) Object.DestroyImmediate(stock[i]);
        warning.aircraft = aircraft;
        warning.transform.SetParent(cockpit.transform, true);
        warning.lightRenderers = Array.Empty<Renderer>();
        warning.terrainWarningRenderer = sink;
        aircraft.cockpitWarningLights = warning;
    }

    // Rear-hinged frameless amber-gold canopy: opens +46 deg nose-up (-46 deg about Unity +X) and ejects cleanly.
    private static void BindCanopy(Aircraft aircraft, AeroPart cockpitPart, Dictionary<string, Transform> nodes)
    {
        Canopy[] stock = aircraft.GetComponentsInChildren<Canopy>(true);
        if (stock.Length == 0) throw new InvalidOperationException("KR-77 donor has no Canopy component.");
        for (int i = 1; i < stock.Length; i++) Object.DestroyImmediate(stock[i]);

        Transform lid = nodes["Canopy"];
        Transform frame = Fs76Template.Pivot("Canopy_Frame", lid.parent, lid.position, aircraft.transform.rotation);
        Transform hinge = Fs76Template.Pivot("Canopy_Hinge", frame, lid.position, frame.rotation);
        lid.SetParent(hinge, true);

        Bounds shell = lid.TryGetComponent(out MeshFilter mf) && mf.sharedMesh != null
            ? mf.sharedMesh.bounds
            : new Bounds(Vector3.zero, new Vector3(1.0f, 0.7f, 2.6f));
        BoxCollider box = lid.gameObject.AddComponent<BoxCollider>();
        box.center = shell.center;
        box.size = shell.size;
        box.enabled = false;

        Canopy canopy = stock[0];
        canopy.transform.SetParent(lid, false);
        canopy.transform.SetPositionAndRotation(lid.position, aircraft.transform.rotation);
        foreach (Renderer hidden in canopy.GetComponentsInChildren<Renderer>(true))
            if (hidden != null) hidden.enabled = false;
        canopy.attachedPart = cockpitPart;
        canopy.ejectionTransform = lid;
        canopy.ejectionForce = lid.InverseTransformDirection(aircraft.transform.TransformDirection(canopy.ejectionForce));
        canopy.ejectionCollider = box;
        canopy.canopyHinges = new[] { new Canopy.CanopyHinge { transform = hinge, hingeAngle = -Kr77Domain.CanopyOpenDeg } };
        canopy.glassRenderers = Array.Empty<Renderer>();
        aircraft.canopies = new[] { canopy };
    }

    private static void BindFloodLight(Aircraft aircraft, global::Cockpit cockpit, AeroPart cockpitPart,
        Dictionary<string, Transform> nodes, int inside)
    {
        foreach (BuildingLights stock in cockpit.GetComponentsInChildren<BuildingLights>(true))
        {
            if (stock.lights != null)
                foreach (Light old in stock.lights)
                    if (old != null) old.enabled = false;
            Object.DestroyImmediate(stock);
        }
        Light lamp = new GameObject("KR77_CockpitFlood") { layer = inside }.AddComponent<Light>();
        lamp.transform.SetParent(nodes["CamPoint"], false);
        lamp.transform.localPosition = new Vector3(0f, 0.14f, 0.36f);
        lamp.transform.localRotation = Quaternion.LookRotation(new Vector3(0f, -1f, 0.30f));
        lamp.type = LightType.Spot;
        lamp.spotAngle = 142f;
        lamp.innerSpotAngle = 72f;
        lamp.range = 1.6f;
        lamp.shadows = LightShadows.None;
        lamp.cullingMask = 1 << inside;
        cockpit.gameObject.AddComponent<Kr37CockpitNightLights>().Bind(aircraft, cockpitPart, new[] { lamp }, nodes);
    }

    private static void SplitViews(Aircraft aircraft, Dictionary<string, Transform> nodes, int inside)
    {
        var pilotSees = new List<Renderer>(32);
        var othersSee = new List<Renderer>(32);
        int body = aircraft.gameObject.layer;

        if (nodes.TryGetValue("Cockpit_Interior", out Transform tub) && tub != null)
        {
            foreach (Renderer r in tub.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || r.GetComponentInParent<Pilot>(true) != null) continue;
                if (r.name == "Cockpit_ExtTub") continue;
                // Only twin the ejection seat onto the exterior layer; twinning the 37.8k-tri detailed cockpit tub blows the 20 m LOD0 cost budget.
                if (r.name == "EjectionSeat_Mesh" && r is MeshRenderer && r.TryGetComponent(out MeshFilter shape) && shape.sharedMesh != null)
                    othersSee.Add(Twin(r, shape, body));
                pilotSees.Add(r);
            }
        }
        if (nodes.TryGetValue("Cockpit_ExtTub", out Transform extTub) && extTub != null && extTub.TryGetComponent(out Renderer extTubR))
            othersSee.Add(extTubR);

        // Doubled canopy: outer amber-gold Canopy is exterior-only; inner Canopy_InternalView & Canopy_Int arch are pilot-only.
        if (nodes.TryGetValue("Canopy", out Transform outerCan) && outerCan != null && outerCan.TryGetComponent(out Renderer outerR))
            othersSee.Add(outerR);
        if (nodes.TryGetValue("Canopy_InternalView", out Transform ivCan) && ivCan != null && ivCan.TryGetComponent(out Renderer ivR))
            pilotSees.Add(ivR);
        if (nodes.TryGetValue("Canopy_Int", out Transform intCan) && intCan != null && intCan.TryGetComponent(out Renderer intR))
            pilotSees.Add(intR);

        for (int i = 0; i < pilotSees.Count; i++)
        {
            pilotSees[i].gameObject.layer = inside;
            pilotSees[i].enabled = false;
        }
        for (int i = 0; i < othersSee.Count; i++)
        {
            othersSee[i].gameObject.layer = body;
            othersSee[i].enabled = true;
        }

        aircraft.cockpitRenderers = pilotSees.ToArray();
        aircraft.exteriorRenderers = othersSee.ToArray();
    }

    private static MeshRenderer Twin(Renderer of, MeshFilter shape, int layer)
    {
        var go = new GameObject(of.name + "_Twin") { layer = layer };
        go.transform.SetParent(of.transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = shape.sharedMesh;
        MeshRenderer twin = go.AddComponent<MeshRenderer>();
        twin.sharedMaterials = of.sharedMaterials;
        return twin;
    }

    private static void Pictures(Aircraft aircraft, AircraftParameters parameters)
    {
        Sprite icon = Kr77Visuals.Picture(Kr77Domain.MapIconAsset);
        if (icon != null)
        {
            aircraft.definition.friendlyIcon = aircraft.definition.hostileIcon = aircraft.definition.mapIcon = icon;
            aircraft.definition.mapOrient = true;
        }

        if (parameters.StatusDisplay == null) return;
        GameObject display = Object.Instantiate(parameters.StatusDisplay, aircraft.transform.parent);
        display.name = Kr77Domain.JsonKey + "_StatusDisplay";
        StatusDisplay status = display.GetComponent<StatusDisplay>();
        Image back = status.aircraftBackground;
        foreach (PartStatusDisplay old in status.statusDisplays)
            if (old != null && old.partImage != null && old.partImage != back) Object.DestroyImmediate(old.partImage.gameObject);
        Sprite diag = Kr77Visuals.Picture(Kr77Domain.AirframeDiagramAsset);
        if (diag != null) back.sprite = diag;
        back.type = Image.Type.Simple;
        back.preserveAspect = true;
        back.color = Color.white;
        status.statusDisplays = new List<PartStatusDisplay>(); // filled on spawn by BuildSilhouetteDamageMarks
        parameters.StatusDisplay = display;
    }

    private static void StorePicture(Aircraft aircraft, global::Cockpit cockpit)
    {
        if (cockpit.tacScreenUIPrefab == null) return;
        GameObject display = Object.Instantiate(cockpit.tacScreenUIPrefab, aircraft.transform.parent);
        display.name = Kr77Domain.JsonKey + "_TacScreen";
        cockpit.tacScreenUIPrefab = display;
        PylonIndicator pylons = display.GetComponentInChildren<PylonIndicator>(true);
        if (pylons == null) return;
        PylonIndicator.PylonElementSet[] stock = pylons.pylonElementSets;
        Image profile = Array.Find(pylons.GetComponentsInChildren<Image>(true),
            image => !Array.Exists(stock, s => Array.IndexOf(s.pylonImages, image) >= 0));
        if (profile == null) return;

        Sprite stores = Kr77Visuals.Picture(Kr77Domain.StoresProfileAsset);
        if (stores != null) profile.sprite = stores;
        profile.color = Color.white;
        profile.preserveAspect = true;

        Image mark = null;
        foreach (PylonIndicator.PylonElementSet set in stock)
        {
            foreach (Image image in set.pylonImages)
            {
                if (mark == null) mark = image;
                image.gameObject.SetActive(false);
            }
            foreach (TextMeshProUGUI text in set.pylonTexts ?? Array.Empty<TextMeshProUGUI>())
                if (text != null) text.gameObject.SetActive(false);
        }
        if (mark == null) return;

        float width = profile.rectTransform.rect.width;
        pylons.pylonElementSets = new PylonIndicator.PylonElementSet[Markers.Length];
        for (int i = 0; i < Markers.Length; i++)
        {
            float at = Markers[i];
            Image One(float xShare, float yShare)
            {
                Image image = Object.Instantiate(mark, profile.rectTransform, false);
                image.rectTransform.anchorMin = image.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
                image.rectTransform.anchoredPosition = new Vector2(xShare * width, yShare * width);
                image.rectTransform.sizeDelta = new Vector2(7f, 7f);
                image.gameObject.SetActive(true);
                return image;
            }
            Image[] imgs = i == Kr77Domain.GunSet
                ? new[] { One(at, 0.01f) }
                : i == Kr77Domain.VentralAamSet
                    ? new[] { One(-at * 1.4f, -0.05f), One(-at * 0.5f, -0.05f), One(at * 0.5f, -0.05f), One(at * 1.4f, -0.05f) }
                    : new[] { One(-at, -0.04f), One(at, -0.04f) };
            pylons.pylonElementSets[i] = new PylonIndicator.PylonElementSet
            {
                pylonImages = imgs,
                pylonTexts = Array.Empty<TextMeshProUGUI>(),
            };
        }
        AircraftCockpitUiKit.NumberStations(aircraft.weaponManager != null ? aircraft.weaponManager.hardpointSets : null, Markers.Length);
    }
}
