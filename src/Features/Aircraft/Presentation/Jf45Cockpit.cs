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

/// <summary>Cockpit of the JF-45: the game's seat, pilot, display page and lamps in the model's own tub, and its pictures.</summary>
internal static class Jf45Cockpit
{
    // The Revoker's display page is one picture for three screens: these are the windows of it that each of ours
    // shows, at their own shape. The main glass is shared: the middle of the map to the right, a display of the mod's kit to the left.
    internal const string PageSuffix = "_Page";
    private static readonly (string node, float right, Vector2 size, Rect window)[] Screens =
    {
        ("Screen_Main", .122f, new Vector2(.256f, .185f), new Rect(.256f, .295f, .488f, .705f)),
        ("Screen_Target", 0f, new Vector2(.157f, .107f), new Rect(.778f, .003f, .181f, .283f)),
        ("Screen_Stores", 0f, new Vector2(.138f, .117f), new Rect(.434f, .001f, .148f, .290f)),
    };

    internal static void Fit(Aircraft aircraft, AircraftParameters parameters, AeroPart nose, Dictionary<string, Transform> nodes, Turbojet[] engines)
    {
        Transform root = aircraft.transform;
        global::Cockpit cockpit = aircraft.GetComponentInChildren<global::Cockpit>(true);
        int inside = cockpit.tacScreenRender.gameObject.layer;
        aircraft.cockpit = nose;
        cockpit.aircraft = aircraft;
        cockpit.transform.SetParent(nose.transform, true);
        cockpit.engineSources = Array.ConvertAll(engines, e => e.gameObject);
        Transform eye = nodes["CamPoint"];
        eye.rotation = root.rotation;
        SeatPilot(aircraft, nose, nodes, eye);
        aircraft.cockpitViewPoint = eye;
        MeshRenderer stock = (MeshRenderer)cockpit.tacScreenRender;
        TargetCam camera = aircraft.GetComponentInChildren<TargetCam>(true);
        bool shared = camera.targetScreenRenderer == stock;
        var glass = new Dictionary<string, Transform>(StringComparer.Ordinal);
        for (int i = 0; i < Screens.Length; i++)
        {
            MeshRenderer screen = Pane(nodes[Screens[i].node], Screens[i].right, Screens[i].size.x, Screens[i].size.y, Screens[i].window);
            screen.sharedMaterial = stock.sharedMaterial;
            if (i == 0) cockpit.tacScreenRender = screen;
            glass[Screens[i].node] = screen.transform;
        }
        Transform main = nodes["Screen_Main"], left = new GameObject("Screen_Left") { layer = inside }.transform;
        left.SetParent(main, false);
        left.localPosition = new Vector3(-.132f, 0f, 0f);
        glass["Screen_Left"] = left;
        CockpitGlass.Install(aircraft, nose, glass, Jf45Domain.JsonKey);
        if (shared) camera.targetScreenRenderer = cockpit.tacScreenRender;

        Transform stick = nodes["Stick"], motion = Fs76Template.Pivot("Stick_Motion",
            Fs76Template.Pivot("Stick_Frame", stick.parent, stick.position, root.rotation), stick.position, root.rotation);
        stick.SetParent(motion, true);
        cockpit.joysticks = new[] { new global::Cockpit.Joystick { transform = motion, range = 9f } };
        cockpit.throttles = Array.Empty<global::Cockpit.Throttle>(); // Jf45Systems moves it

        Lamps(aircraft, nodes);
        Lid(aircraft, nose, nodes, Jf45Domain.CanopyDeg);
        Flood(aircraft, cockpit, nose, nodes, inside, new Vector3(0f, .11f, .40f), new Vector3(0f, -1f, .25f), 1.5f);
        SplitViews(aircraft, nodes, inside, "Canopy", "Windscreen");

        if (GameManager.IsHeadless) return;
        Pictures(aircraft, parameters, Jf45Visuals.Picture(Jf45Domain.MapIconAsset), Jf45Visuals.Picture(Jf45Domain.AirframeDiagramAsset));
        StorePicture(aircraft, cockpit, Jf45Visuals.Picture(Jf45Domain.StoresProfileAsset), Markers);
    }

    internal static void SeatPilot(Aircraft aircraft, AeroPart nose, Dictionary<string, Transform> nodes, Transform eye)
    {
        Pilot pilot = aircraft.pilots[0];
        // The donor's camera sits at its pilot's helmet: the same offset puts this one's head behind our eye point.
        Vector3 helmet = aircraft.transform.InverseTransformDirection(aircraft.cockpitViewPoint.position - pilot.transform.position);
        nodes["pilot"].position = eye.position - aircraft.transform.TransformDirection(new Vector3(0f, helmet.y, helmet.z));
        for (int i = 1; i < aircraft.pilots.Length; i++) aircraft.pilots[i].gameObject.SetActive(false);
        aircraft.pilots = new[] { pilot };
        pilot.transform.SetParent(nodes["pilot"], false);
        pilot.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        pilot.aircraft = aircraft;
        pilot.unitPart = nose;
        if (pilot.pilotCollider != null) pilot.pilotCollider.enabled = true;
        foreach (Renderer r in pilot.GetComponentsInChildren<Renderer>(true))
            if (r.name.IndexOf("seat", StringComparison.OrdinalIgnoreCase) < 0) r.enabled = true; // the model has its own

        CockpitSeatControls hands = eye.gameObject.AddComponent<CockpitSeatControls>();
        hands.occupant = pilot;
        hands.stick = nodes["Stick"];
        hands.throttle = nodes["Throttle"];
        hands.stickOnRight = true;
        hands.stickPalm = new Vector3(0f, .115f, .008f);
        hands.throttlePalm = new Vector3(.010f, .095f, 0f);
        hands.stickElbow = new Vector3(.40f, -.52f, -.20f);
        hands.kneeRest = new Vector3(.17f, -.62f, .52f);
        hands.ankleRest = new Vector3(.17f, -.78f, .92f);
    }

    /// <summary>A flat pane in front of a screen of the model, seen along the anchor's forward axis, with one window of a picture on it.</summary>
    internal static MeshRenderer Pane(Transform at, float right, float width, float height, Rect window)
    {
        float x = width * .5f, y = height * .5f;
        var mesh = new Mesh
        {
            name = at.name,
            vertices = new[] { new Vector3(-x, -y), new Vector3(-x, y), new Vector3(x, y), new Vector3(x, -y) },
            uv = new[] { window.min, new Vector2(window.xMin, window.yMax), window.max, new Vector2(window.xMax, window.yMin) },
            triangles = new[] { 0, 1, 2, 0, 2, 3 },
        };
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        var page = new GameObject(at.name + PageSuffix) { layer = at.gameObject.layer }; // the model's own dark glass stays behind it, for whoever looks in from outside
        page.transform.SetParent(at, false);
        page.transform.localPosition = new Vector3(right, 0f, -.001f);
        page.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer pane = page.AddComponent<MeshRenderer>();
        pane.shadowCastingMode = ShadowCastingMode.Off;
        pane.receiveShadows = false;
        return pane;
    }

    internal static void Lamps(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        CockpitWarningLights[] stock = aircraft.GetComponentsInChildren<CockpitWarningLights>(true);
        CockpitWarningLights lamps = stock.Length > 0 ? stock[0] : nodes["Lamp_Missile"].gameObject.AddComponent<CockpitWarningLights>();
        for (int i = 1; i < stock.Length; i++) Object.DestroyImmediate(stock[i]);
        lamps.aircraft = aircraft;
        lamps.lightRenderers = new[] { nodes["Lamp_Missile"].GetComponent<Renderer>() };
        lamps.terrainWarningRenderer = nodes["Lamp_Terrain"].GetComponent<Renderer>();
    }

    // The hood swings up to starboard about its sill and leaves in one piece when the pilot ejects.
    internal static void Lid(Aircraft aircraft, AeroPart nose, Dictionary<string, Transform> nodes, float degrees)
    {
        Canopy[] stock = aircraft.GetComponentsInChildren<Canopy>(true);
        for (int i = 1; i < stock.Length; i++) Object.DestroyImmediate(stock[i]);
        Transform lid = Jf45Template.Seat(nodes["Canopy"]);
        Bounds shell = lid.GetComponent<MeshFilter>().sharedMesh.bounds;
        BoxCollider box = lid.gameObject.AddComponent<BoxCollider>();
        box.center = shell.center;
        box.size = shell.size;
        box.enabled = false;

        Canopy canopy = stock[0];
        canopy.transform.SetParent(lid, false);
        canopy.transform.SetPositionAndRotation(lid.position, aircraft.transform.rotation);
        canopy.attachedPart = nose;
        canopy.ejectionTransform = lid;
        // The game pushes along the hood's own axes, and those of ours are turned: keep the way the donor's hood flies, up and off.
        canopy.ejectionForce = lid.InverseTransformDirection(aircraft.transform.TransformDirection(canopy.ejectionForce));
        canopy.ejectionCollider = box;
        canopy.canopyHinges = new[] { new Canopy.CanopyHinge { transform = lid, hingeAngle = -degrees } };
        // The glass shows no cracks, as on the FS-76: its panes have no texture coordinates for the game's glass shader.
        canopy.glassRenderers = Array.Empty<Renderer>();
        aircraft.canopies = new[] { canopy };
    }

    // Skylight by day, panel light by night, switched with the aircraft's power by the KR-37's script. The lamp hangs under the
    // canopy's front bar and shines down: closer to the pilot it bleaches the chest and makes the frame glow at night.
    internal static void Flood(Aircraft aircraft, global::Cockpit cockpit, AeroPart nose, Dictionary<string, Transform> nodes, int inside, Vector3 fromEye, Vector3 towards, float range)
    {
        foreach (BuildingLights stock in cockpit.GetComponentsInChildren<BuildingLights>(true))
        {
            foreach (Light old in stock.lights)
                if (old != null) old.enabled = false;
            Object.DestroyImmediate(stock);
        }
        Light lamp = new GameObject("Flood") { layer = inside }.AddComponent<Light>();
        lamp.transform.SetParent(nodes["CamPoint"], false);
        lamp.transform.localPosition = fromEye;
        lamp.transform.localRotation = Quaternion.LookRotation(towards);
        lamp.type = LightType.Spot;
        lamp.spotAngle = 140f;
        lamp.innerSpotAngle = 70f;
        lamp.range = range;
        lamp.shadows = LightShadows.None;
        lamp.cullingMask = 1 << inside;
        cockpit.gameObject.AddComponent<Kr37CockpitNightLights>().Bind(aircraft, nose, new[] { lamp }, nodes);
    }

    // The pilot's own view draws the cockpit on its own layer; from outside a copy of it shows through the glass.
    internal static void SplitViews(Aircraft aircraft, Dictionary<string, Transform> nodes, int inside, params string[] hoods)
    {
        var pilotSees = new List<Renderer>();
        var othersSee = new List<Renderer>();
        int body = aircraft.gameObject.layer;
        foreach (Renderer r in nodes["Cockpit_Interior"].GetComponentsInChildren<Renderer>(true))
        {
            if (r.GetComponentInParent<Pilot>(true) != null) continue; // the game shows and hides its own pilot
            // The display page cannot be read from outside; the lamps are switched by the game.
            if (r is MeshRenderer && r.TryGetComponent(out MeshFilter shape) && !r.name.StartsWith("Lamp_", StringComparison.Ordinal) &&
                !r.name.EndsWith(PageSuffix, StringComparison.Ordinal)) othersSee.Add(Twin(r, shape, body));
            pilotSees.Add(r);
        }
        // The main camera cuts off whatever is within 0.2 m of the eye, so the frames and the glass are drawn with the cockpit instead.
        foreach (string hood in hoods)
        {
            Renderer frame = nodes[hood].GetComponent<Renderer>(), film = nodes[hood + "Glass"].GetComponent<Renderer>();
            MeshRenderer clear = Twin(film, film.GetComponent<MeshFilter>(), inside);
            clear.sharedMaterial = Jf45Visuals.InnerGlass(film.sharedMaterial);
            clear.shadowCastingMode = film.shadowCastingMode = ShadowCastingMode.Off; // glass lets the sun in
            pilotSees.Add(Twin(frame, frame.GetComponent<MeshFilter>(), inside));
            pilotSees.Add(clear);
            othersSee.Add(frame);
            othersSee.Add(film);
        }
        foreach (Renderer r in pilotSees)
        {
            r.gameObject.layer = inside;
            r.enabled = false;
        }
        aircraft.cockpitRenderers = pilotSees.FindAll(r => !r.name.StartsWith("Lamp_", StringComparison.Ordinal)).ToArray();
        aircraft.exteriorRenderers = othersSee.ToArray();
    }

    internal static MeshRenderer Twin(Renderer of, MeshFilter shape, int layer)
    {
        var go = new GameObject(of.name + "_Twin") { layer = layer };
        go.transform.SetParent(of.transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = shape.sharedMesh;
        MeshRenderer twin = go.AddComponent<MeshRenderer>();
        twin.sharedMaterials = of.sharedMaterials;
        return twin;
    }

    // ---- pictures ----

    internal static void Pictures(Aircraft aircraft, AircraftParameters parameters, Sprite icon, Sprite diagram)
    {
        if (icon != null)
        {
            aircraft.definition.friendlyIcon = aircraft.definition.hostileIcon = aircraft.definition.mapIcon = icon;
            aircraft.definition.mapOrient = true;
        }

        GameObject display = Object.Instantiate(parameters.StatusDisplay, aircraft.transform.parent);
        display.name = aircraft.name + "_StatusDisplay";
        StatusDisplay status = display.GetComponent<StatusDisplay>();
        Image back = status.aircraftBackground;
        foreach (PartStatusDisplay old in status.statusDisplays)
            if (old != null && old.partImage != null && old.partImage != back) Object.DestroyImmediate(old.partImage.gameObject);
        back.sprite = diagram;
        back.type = Image.Type.Simple;
        back.preserveAspect = true;
        back.color = Color.white;
        status.statusDisplays = new List<PartStatusDisplay>(); // the hook spec draws the marks over it
        parameters.StatusDisplay = display;
    }

    // Where each station's marker sits on the stores picture (the aircraft from behind), as shares of its width.
    private static readonly float[] Markers = { -.076f, .018f, .019f, .173f, .249f, .330f, .444f };

    internal static void StorePicture(Aircraft aircraft, global::Cockpit cockpit, Sprite outline, float[] markers)
    {
        GameObject display = Object.Instantiate(cockpit.tacScreenUIPrefab, aircraft.transform.parent);
        display.name = aircraft.name + "_TacScreen";
        cockpit.tacScreenUIPrefab = display;
        PylonIndicator pylons = display.GetComponentInChildren<PylonIndicator>(true);
        if (pylons == null) return;
        PylonIndicator.PylonElementSet[] stock = pylons.pylonElementSets;
        // The outline is the one picture on the page that is not a marker.
        Image profile = Array.Find(pylons.GetComponentsInChildren<Image>(true), image => !Array.Exists(stock, s => Array.IndexOf(s.pylonImages, image) >= 0));
        if (profile == null) return;
        profile.sprite = outline;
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

        // The donor has fewer stations: ours get copies of its first marker, a pair for every pair of pylons.
        float width = profile.rectTransform.rect.width;
        pylons.pylonElementSets = Array.ConvertAll(markers, at =>
        {
            Image One(float side)
            {
                Image image = Object.Instantiate(mark, profile.rectTransform, false);
                image.rectTransform.anchorMin = image.rectTransform.anchorMax = new Vector2(.5f, .5f);
                image.rectTransform.anchoredPosition = new Vector2(side * at * width, -.03f * width);
                image.rectTransform.sizeDelta = new Vector2(7f, 7f);
                image.gameObject.SetActive(true);
                return image;
            }
            return new PylonIndicator.PylonElementSet
            {
                pylonImages = at < 0f ? new[] { One(1f) } : new[] { One(-1f), One(1f) },
                pylonTexts = Array.Empty<TextMeshProUGUI>(),
            };
        });
        AircraftCockpitUiKit.NumberStations(aircraft.weaponManager != null ? aircraft.weaponManager.hardpointSets : null, markers.Length);
    }
}
