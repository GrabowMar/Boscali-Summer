using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Immersion;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>Cockpit of the FS-76: the game's seat, pilot, tactical screen and lamps in the model's own tub, and its pictures.</summary>
internal static class Fs76Cockpit
{
    internal static void Fit(Aircraft aircraft, AircraftParameters parameters, AeroPart nose, Dictionary<string, Transform> nodes, Fs76Flight flight)
    {
        Transform root = aircraft.transform;
        global::Cockpit cockpit = aircraft.GetComponentInChildren<global::Cockpit>(true);
        int inside = cockpit.tacScreenRender.gameObject.layer;
        aircraft.cockpit = nose;
        cockpit.aircraft = aircraft;
        cockpit.transform.SetParent(nose.transform, true);
        Transform eye = nodes["CamPoint"];
        eye.rotation = root.rotation;
        aircraft.cockpitViewPoint = eye;

        SeatPilot(aircraft, nose, nodes, eye);
        // The Ifrit draws its wide page in the top left three quarters of the picture. It keeps its shape on the glass.
        RenderTexture page = cockpit.tacScreenUIPrefab.GetComponent<TacScreen>().renderTexture;
        float wide = Mathf.Min(.290f, .206f * page.width / page.height);
        MeshRenderer screen = Pane(nodes["Tacscreen"], wide, wide * page.height / page.width, new Rect(0f, .25f, .75f, .75f));
        screen.sharedMaterial = cockpit.tacScreenRender.sharedMaterial;
        cockpit.tacScreenRender = screen;
        Transform stick = nodes["Stick"], motion = Fs76Template.Pivot("Stick_Motion",
            Fs76Template.Pivot("Stick_Frame", stick.parent, stick.position, root.rotation), stick.position, root.rotation);
        stick.SetParent(motion, true);
        cockpit.joysticks = new[] { new global::Cockpit.Joystick { transform = motion, range = 9f } };
        cockpit.throttles = Array.Empty<global::Cockpit.Throttle>(); // Fs76Rig moves it

        Lamps(aircraft, nodes);
        Lid(aircraft, nose, nodes);
        cockpit.gameObject.AddComponent<Fs76Readouts>().Bind(aircraft, flight,
            Text(nodes["Display_L"], 120f, 121f, 12f, TextAlignmentOptions.Left),
            Text(nodes["Display_R"], 120f, 121f, 12f, TextAlignmentOptions.Left),
            Text(nodes["Display_S"], 82f, 62f, 12f, TextAlignmentOptions.Center));
        Flood(aircraft, cockpit, nose, nodes, inside);
        SplitViews(aircraft, nodes, inside);

        if (GameManager.IsHeadless) return;
        Pictures(aircraft, parameters);
        StorePicture(aircraft, cockpit);
    }

    private static void SeatPilot(Aircraft aircraft, AeroPart nose, Dictionary<string, Transform> nodes, Transform eye)
    {
        Pilot pilot = aircraft.pilots[0];
        for (int i = 1; i < aircraft.pilots.Length; i++) aircraft.pilots[i].gameObject.SetActive(false);
        aircraft.pilots = new[] { pilot };
        pilot.transform.SetParent(nodes["pilot"], false);
        pilot.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        pilot.aircraft = aircraft;
        pilot.unitPart = nose;
        if (pilot.pilotCollider != null) pilot.pilotCollider.enabled = true;
        foreach (Renderer r in pilot.GetComponentsInChildren<Renderer>(true)) r.enabled = true;

        CockpitSeatControls hands = eye.gameObject.AddComponent<CockpitSeatControls>();
        hands.occupant = pilot;
        hands.stick = nodes["Stick"];
        hands.throttle = nodes["Throttle"];
        hands.stickOnRight = true;
        hands.stickPalm = new Vector3(0f, .100f, .008f);
        hands.throttlePalm = new Vector3(.030f, .368f, 0f);
        hands.stickElbow = new Vector3(.40f, -.52f, -.20f);
        hands.kneeRest = new Vector3(.17f, -.62f, .52f);
        hands.ankleRest = new Vector3(.17f, -.78f, .92f);
    }

    /// <summary>A flat pane in front of a screen of the model, seen along the anchor's forward axis, with one window of a picture on it.</summary>
    private static MeshRenderer Pane(Transform at, float width, float height, Rect window)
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
        at.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer pane = at.gameObject.AddComponent<MeshRenderer>();
        pane.shadowCastingMode = ShadowCastingMode.Off;
        pane.receiveShadows = false;
        return pane;
    }

    private static TextMeshPro Text(Transform at, float width, float height, float size, TextAlignmentOptions align)
    {
        var go = new GameObject(at.name + "_Text", typeof(RectTransform), typeof(TextMeshPro)) { layer = at.gameObject.layer };
        TextMeshPro text = go.GetComponent<TextMeshPro>();
        text.rectTransform.SetParent(at, false);
        text.rectTransform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        text.rectTransform.localScale = Vector3.one * .001f; // millimetres
        text.rectTransform.sizeDelta = new Vector2(width - 12f, height - 10f);
        TMP_FontAsset face = AvType.Face(AvFace.MonoStrong);
        if (face != null) text.font = face;
        text.fontSize = size;
        text.enableAutoSizing = false;
        text.color = new Color(.78f, .90f, .84f, 1f);
        text.isOrthographic = true;
        text.alignment = align;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.text = string.Empty;
        text.renderer.shadowCastingMode = ShadowCastingMode.Off;
        return text;
    }

    private static void Lamps(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        CockpitWarningLights[] stock = aircraft.GetComponentsInChildren<CockpitWarningLights>(true);
        CockpitWarningLights lamps = stock.Length > 0 ? stock[0] : nodes["Lamp_Missile"].gameObject.AddComponent<CockpitWarningLights>();
        for (int i = 1; i < stock.Length; i++) Object.DestroyImmediate(stock[i]);
        lamps.aircraft = aircraft;
        lamps.lightRenderers = new[] { nodes["Lamp_Missile"].GetComponent<Renderer>() };
        lamps.terrainWarningRenderer = nodes["Lamp_Terrain"].GetComponent<Renderer>();
    }

    // The canopy opens on its front hinge and leaves in one piece when the pilot ejects.
    private static void Lid(Aircraft aircraft, AeroPart nose, Dictionary<string, Transform> nodes)
    {
        Canopy[] stock = aircraft.GetComponentsInChildren<Canopy>(true);
        for (int i = 1; i < stock.Length; i++) Object.DestroyImmediate(stock[i]);
        Transform lid = nodes["Canopy"];
        lid.SetParent(Fs76Template.Pivot("Canopy_Frame", lid.parent, lid.position, lid.rotation), true);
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
        canopy.ejectionCollider = box;
        canopy.canopyHinges = new[] { new Canopy.CanopyHinge { transform = lid, hingeAngle = 42f } };
        // shortcut: the glass shows no cracks; give the panes the game's glass shader once they have texture coordinates.
        canopy.glassRenderers = Array.Empty<Renderer>();
        aircraft.canopies = new[] { canopy };
    }

    // Skylight by day, panel light by night, switched with the aircraft's power by the KR-37's script. The lamp hangs under the
    // canopy's front bar and shines down: closer to the pilot it bleaches the chest and makes the frame glow at night.
    private static void Flood(Aircraft aircraft, global::Cockpit cockpit, AeroPart nose, Dictionary<string, Transform> nodes, int inside)
    {
        foreach (BuildingLights stock in cockpit.GetComponentsInChildren<BuildingLights>(true))
        {
            foreach (Light old in stock.lights)
                if (old != null) old.enabled = false;
            Object.DestroyImmediate(stock);
        }
        Light lamp = new GameObject("Flood") { layer = inside }.AddComponent<Light>();
        lamp.transform.SetParent(nodes["CamPoint"], false);
        lamp.transform.localPosition = new Vector3(0f, .06f, .40f); // under the compass and mirrors on the bow
        lamp.transform.localRotation = Quaternion.LookRotation(new Vector3(0f, -1f, .25f));
        lamp.type = LightType.Spot;
        lamp.spotAngle = 140f;
        lamp.innerSpotAngle = 70f;
        lamp.range = 1.5f;
        lamp.shadows = LightShadows.None;
        lamp.cullingMask = 1 << inside;
        cockpit.gameObject.AddComponent<Kr37CockpitNightLights>().Bind(aircraft, nose, new[] { lamp }, nodes);
    }

    // The pilot's own view draws the cockpit on its own layer; from outside a copy of it shows through the glass.
    private static void SplitViews(Aircraft aircraft, Dictionary<string, Transform> nodes, int inside)
    {
        var pilotSees = new List<Renderer>();
        var othersSee = new List<Renderer>();
        int body = aircraft.gameObject.layer;
        foreach (Renderer r in nodes["Cockpit_Interior"].GetComponentsInChildren<Renderer>(true))
        {
            // Text and the tactical screen cannot be read from outside; the lamps are switched by the game.
            if (!(r is MeshRenderer) || !r.TryGetComponent(out MeshFilter shape)) { pilotSees.Add(r); continue; }
            if (!r.name.StartsWith("Lamp_", StringComparison.Ordinal) && r.name != "Tacscreen") othersSee.Add(Twin(r, shape, body));
            pilotSees.Add(r);
        }
        // Frame and panes are two objects. The main camera cuts off whatever is within 0.2 m of the eye, so it must draw neither.
        Renderer frame = nodes["Canopy"].GetComponent<Renderer>(), film = nodes["CanopyGlass"].GetComponent<Renderer>();
        MeshRenderer clear = Twin(film, film.GetComponent<MeshFilter>(), inside);
        clear.sharedMaterial = Fs76Visuals.InnerGlass();
        clear.shadowCastingMode = film.shadowCastingMode = ShadowCastingMode.Off; // glass lets the sun in
        pilotSees.Add(Twin(frame, frame.GetComponent<MeshFilter>(), inside));
        pilotSees.Add(clear);

        LODGroup group = nodes["Canopy"].GetComponentInParent<LODGroup>(true);
        if (group == null) group = aircraft.GetComponentInChildren<LODGroup>(true);
        LOD[] levels = group.GetLODs();
        levels[0].renderers = new List<Renderer>(levels[0].renderers).FindAll(r => !pilotSees.Contains(r)).ToArray();
        int own = levels[0].renderers.Length;
        Array.Resize(ref levels[0].renderers, own + othersSee.Count);
        othersSee.CopyTo(levels[0].renderers, own);
        group.SetLODs(levels);

        othersSee.Add(frame);
        othersSee.Add(film);
        foreach (Renderer r in pilotSees)
        {
            r.gameObject.layer = inside;
            r.enabled = false;
        }
        aircraft.cockpitRenderers = pilotSees.FindAll(r => !r.name.StartsWith("Lamp_", StringComparison.Ordinal)).ToArray();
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

    // ---- pictures ----

    private static void Pictures(Aircraft aircraft, AircraftParameters parameters)
    {
        Sprite icon = Fs76Visuals.Picture(Fs76Domain.MapIconAsset);
        if (icon != null)
        {
            aircraft.definition.friendlyIcon = aircraft.definition.hostileIcon = aircraft.definition.mapIcon = icon;
            aircraft.definition.mapOrient = true;
        }

        GameObject display = Object.Instantiate(parameters.StatusDisplay, aircraft.transform.parent);
        display.name = Fs76Domain.JsonKey + "_StatusDisplay";
        StatusDisplay status = display.GetComponent<StatusDisplay>();
        Image back = status.aircraftBackground;
        foreach (PartStatusDisplay old in status.statusDisplays)
            if (old != null && old.partImage != null && old.partImage != back) Object.DestroyImmediate(old.partImage.gameObject);
        back.sprite = Fs76Visuals.Picture(Fs76Domain.AirframeDiagramAsset);
        back.type = Image.Type.Simple;
        back.preserveAspect = true;
        back.color = Color.white;
        status.statusDisplays = new List<PartStatusDisplay>();
        foreach (Fs76Domain.PartSpec part in Fs76Domain.Parts)
        {
            Sprite outline = Fs76Visuals.PartPicture(part.Name);
            if (outline == null) continue; // the engines sit inside the tail
            // The game finds a part's picture by the name of its object; the body is the aircraft itself.
            Image image = Picture(part.Parent == null ? aircraft.gameObject.name : part.Name, back.rectTransform, outline);
            image.color = new Color(1f, 1f, 0f, 0f);
            status.statusDisplays.Add(new PartStatusDisplay { partImage = image });
        }
        parameters.StatusDisplay = display;
    }

    private static Image Picture(string name, RectTransform over, Sprite sprite)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image)) { layer = over.gameObject.layer };
        Image image = go.GetComponent<Image>();
        image.rectTransform.SetParent(over, false);
        image.rectTransform.anchorMin = Vector2.zero;
        image.rectTransform.anchorMax = Vector2.one;
        image.rectTransform.offsetMin = image.rectTransform.offsetMax = Vector2.zero;
        image.sprite = sprite;
        image.preserveAspect = true;
        image.raycastTarget = false;
        return image;
    }

    private static void StorePicture(Aircraft aircraft, global::Cockpit cockpit)
    {
        GameObject display = Object.Instantiate(cockpit.tacScreenUIPrefab, aircraft.transform.parent);
        display.name = Fs76Domain.JsonKey + "_TacScreen";
        cockpit.tacScreenUIPrefab = display;
        PylonIndicator pylons = display.GetComponentInChildren<PylonIndicator>(true);
        if (pylons == null) return;
        PylonIndicator.PylonElementSet[] stock = pylons.pylonElementSets;
        // The outline is the one picture on the page that is not a marker.
        Image profile = Array.Find(pylons.GetComponentsInChildren<Image>(true), image => !Array.Exists(stock, s => Array.IndexOf(s.pylonImages, image) >= 0));
        if (profile != null)
        {
            profile.sprite = Fs76Visuals.Picture(Fs76Domain.StoresProfileAsset);
            profile.color = Color.white;
            profile.preserveAspect = true;
        }

        // One marker for each set: the bay in the middle, the rails beside it. The donor's boxes go.
        for (int i = 0; i < stock.Length; i++)
        {
            foreach (Image image in stock[i].pylonImages)
            {
                bool mark = profile != null && image.transform.parent == profile.transform;
                if (i >= 2 || !mark) { image.gameObject.SetActive(false); continue; }
                image.rectTransform.anchoredPosition = new Vector2(i == Fs76Domain.BaySet ? 0f : 26f, -6f);
                image.rectTransform.sizeDelta = new Vector2(9f, 8f);
            }
            stock[i].pylonTexts ??= Array.Empty<TextMeshProUGUI>();
            foreach (TextMeshProUGUI text in stock[i].pylonTexts)
                if (text != null) text.gameObject.SetActive(false);
        }
        Array.Resize(ref stock, 2);
        pylons.pylonElementSets = stock;
        AircraftCockpitUiKit.NumberStations(aircraft.weaponManager != null ? aircraft.weaponManager.hardpointSets : null, stock.Length);
    }
}

/// <summary>Figures on the FS-76's two side screens and its standby screen. Only the pilot's own view draws them.</summary>
internal sealed class Fs76Readouts : MonoBehaviour
{
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Fs76Flight flight;
    [SerializeField] private TextMeshPro left, right, standby;
    private float nextAt;

    internal void Bind(Aircraft owner, Fs76Flight owned, TextMeshPro flightText, TextMeshPro systems, TextMeshPro spare)
    {
        aircraft = owner;
        flight = owned;
        left = flightText;
        right = systems;
        standby = spare;
    }

    private void Update()
    {
        if (left == null || !left.renderer.enabled || Time.time < nextAt) return;
        nextAt = Time.time + .1f;
        Transform t = aircraft.transform;
        Vector3 v = t.InverseTransformDirection(aircraft.CockpitRB().linearVelocity);
        float alpha = v.sqrMagnitude > 100f ? Mathf.Atan2(-v.y, v.z) * Mathf.Rad2Deg : 0f;
        float height = aircraft.GlobalPosition().y;
        string speed = UnitConverter.SpeedReading(aircraft.speed), altitude = UnitConverter.AltitudeReading(height);
        left.text = Row("SPD", speed) + Row("MACH", (aircraft.speed / LevelInfo.GetSpeedOfSound(height)).ToString("0.00")) + Row("ALT", altitude) +
            Row("G", Vector3.Dot(aircraft.accel + Vector3.up, t.up).ToString("0.0")) + Row("AOA", alpha.ToString("0.0")) + Row("FUEL", (aircraft.GetFuelLevel() * 100f).ToString("0") + "%");
        float fins = flight.Fins, door = flight.Door;
        string pose = fins > .99f ? "UP" : fins < .01f ? "FLAT" : "MOVING";
        right.text = Row("FINS", flight.Manual ? pose + "*" : pose) + Row("GLIM", Fs76Domain.LoadLimit(fins).ToString("0.0")) +
            Row("RCS", flight.RadarSize.ToString("0.0000")) + Row("DOOR", door < .01f ? "SHUT" : door > .99f ? "TURNED" : "MOVING") +
            Row("GEAR", aircraft.gearState switch
            {
                LandingGear.GearState.LockedRetracted => "UP", LandingGear.GearState.LockedExtended => "DOWN", _ => "MOVING",
            }) + Row("ENG", (aircraft.GetInputs().throttle * 100f).ToString("0") + "%");
        standby.text = speed + "\n" + altitude + "\n" + t.eulerAngles.y.ToString("000") + "°";
    }

    private static string Row(string label, string value) => "<color=#6E8F8A>" + label.PadRight(5) + "</color>" + value + "\n";
}
