using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects.Immersion;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>Cockpit of the FS-83: the game's seat, pilot, display page and lamps in the model's own tub, and its pictures.</summary>
internal static class Fs83Cockpit
{
    // The Revoker's display page is one picture for three screens: these are the windows of it that each of ours shows, at their own
    // shape. All of them share one wide glass in three even columns: a display of the mod's kit to port, the map (or the target camera)
    // in the middle, to starboard the stores with the engines over the gun and the horizon.
    private const string PageSuffix = "_Page";
    private static readonly (string node, Vector2 at, Vector2 size, Rect window)[] Screens =
    {
        ("Screen_Main", new Vector2(0f, 0f), new Vector2(.232f, .232f), new Rect(.0986f, .3086f, .3350f, .6758f)),
        ("Screen_Stores", new Vector2(.214f, .041f), new Vector2(.184f, .150f), new Rect(.5801f, .3066f, .4141f, .6758f)),
        ("Screen_Gun", new Vector2(.172f, -.078f), new Vector2(.0996f, .0754f), new Rect(.7793f, .0156f, .1768f, .2676f)),
        ("Screen_Horizon", new Vector2(.275f, -.078f), new Vector2(.0623f, .0754f), new Rect(.4521f, .0039f, .1162f, .2813f)),
        ("Screen_Left", new Vector2(-.214f, 0f), default, default),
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
        foreach ((string node, Vector2 at, Vector2 size, Rect window) in Screens)
        {
            Transform spot = new GameObject(node + "_Spot") { layer = inside }.transform;
            spot.SetParent(nodes["Screen_Main"], false);
            spot.localPosition = new Vector3(at.x, at.y, 0f);
            glass[node] = spot;
            if (size == default) continue;
            MeshRenderer screen = Jf45Cockpit.Pane(spot, 0f, size.x, size.y, window);
            screen.sharedMaterial = stock.sharedMaterial;
            if (node == "Screen_Main") cockpit.tacScreenRender = screen;
            glass[node] = screen.transform;
        }
        CockpitGlass.Install(aircraft, nose, glass, Fs83Domain.JsonKey);
        if (shared) camera.targetScreenRenderer = cockpit.tacScreenRender;

        Transform stick = nodes["Stick"], motion = Fs76Template.Pivot("Stick_Motion",
            Fs76Template.Pivot("Stick_Frame", stick.parent, stick.position, root.rotation), stick.position, root.rotation);
        stick.SetParent(motion, true);
        cockpit.joysticks = new[] { new global::Cockpit.Joystick { transform = motion, range = 9f } };
        cockpit.throttles = Array.Empty<global::Cockpit.Throttle>(); // Fs83Systems moves it

        Jf45Cockpit.Lamps(aircraft, nodes);
        Lid(aircraft, nose, nodes);
        Jf45Cockpit.Flood(aircraft, cockpit, nose, nodes, inside, new Vector3(0f, .30f, 0f), new Vector3(0f, -1f, .8f), 4f); // so high that its mirror image falls above the black glass
        SplitViews(aircraft, nodes, inside);

        if (GameManager.IsHeadless) return;
        Jf45Cockpit.Pictures(aircraft, parameters, Fs83Visuals.Picture(Fs83Domain.MapIconAsset), Fs83Visuals.Picture(Fs83Domain.AirframeDiagramAsset));
        Jf45Cockpit.StorePicture(aircraft, cockpit, Fs83Visuals.Picture(Fs83Domain.StoresProfileAsset), Markers);
    }

    private static void SeatPilot(Aircraft aircraft, AeroPart nose, Dictionary<string, Transform> nodes, Transform eye)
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
        hands.stickPalm = new Vector3(0f, .120f, .008f);
        hands.throttlePalm = new Vector3(.010f, .095f, 0f);
        hands.stickElbow = new Vector3(.40f, -.52f, -.20f);
        hands.kneeRest = new Vector3(.17f, -.62f, .52f);
        hands.ankleRest = new Vector3(.17f, -.78f, .92f);
    }

    // The hood swings up about its rear edge and leaves in one piece when the pilot ejects.
    private static void Lid(Aircraft aircraft, AeroPart nose, Dictionary<string, Transform> nodes)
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
        canopy.canopyHinges = new[] { new Canopy.CanopyHinge { transform = lid, hingeAngle = -Fs83Domain.CanopyDeg } };
        // The glass shows no cracks, as on the FS-76: its panes have no texture coordinates for the game's glass shader.
        canopy.glassRenderers = Array.Empty<Renderer>();
        aircraft.canopies = new[] { canopy };
    }

    // The pilot's own view draws the cockpit on its own layer; from outside a copy of it shows through the glass.
    private static void SplitViews(Aircraft aircraft, Dictionary<string, Transform> nodes, int inside)
    {
        var pilotSees = new List<Renderer>();
        var othersSee = new List<Renderer>();
        int body = aircraft.gameObject.layer;
        foreach (Renderer r in nodes["Cockpit_Interior"].GetComponentsInChildren<Renderer>(true))
        {
            if (r.GetComponentInParent<Pilot>(true) != null) continue; // the game shows and hides its own pilot
            // The display page cannot be read from outside; the lamps are switched by the game.
            if (r is MeshRenderer && r.TryGetComponent(out MeshFilter shape) && !r.name.StartsWith("Lamp_", StringComparison.Ordinal) &&
                !r.name.StartsWith("DroneLight_", StringComparison.Ordinal) && !r.name.EndsWith(PageSuffix, StringComparison.Ordinal)) othersSee.Add(Jf45Cockpit.Twin(r, shape, body));
            pilotSees.Add(r);
        }
        // The main camera cuts off whatever is within 0.2 m of the eye, so the frame and the glass are drawn with the cockpit instead.
        foreach (string node in new[] { "Canopy", "CanopyGlass" })
        {
            Renderer shell = nodes[node].GetComponent<Renderer>();
            MeshRenderer twin = Jf45Cockpit.Twin(shell, shell.GetComponent<MeshFilter>(), inside);
            if (node == "CanopyGlass") twin.shadowCastingMode = shell.shadowCastingMode = ShadowCastingMode.Off; // glass lets the sun in
            pilotSees.Add(twin);
            othersSee.Add(shell);
        }
        foreach (Renderer r in pilotSees)
        {
            r.gameObject.layer = inside;
            r.enabled = false;
        }
        aircraft.cockpitRenderers = pilotSees.FindAll(r => !r.name.StartsWith("Lamp_", StringComparison.Ordinal)).ToArray();
        aircraft.exteriorRenderers = othersSee.ToArray();
    }

    // Where each station's marker sits on the stores picture (the aircraft from behind), as shares of its width; a lone one left of zero.
    private static readonly float[] Markers = { -.002f, .014f, .036f, .164f, .417f };
}
