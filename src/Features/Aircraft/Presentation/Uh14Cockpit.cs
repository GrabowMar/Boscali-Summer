using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects.Immersion;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>Cockpit of the UH-14: the game's two pilots and its tactical page in the model's own cabin, the shared displays beside it,
/// and the aircraft's pictures. The standby dials belong to <see cref="Uh14Systems"/>.</summary>
internal static class Uh14Cockpit
{
    // Faces of the screens: width and height in metres, and how far the dash leans back.
    private static readonly Vector2 Screen = new Vector2(.300f, .210f);
    private const float DashTiltDeg = 12f;

    internal static void Fit(Aircraft aircraft, AircraftParameters parameters, Dictionary<string, AeroPart> parts,
        Dictionary<string, Transform> nodes, TurbineEngine engine)
    {
        Transform root = aircraft.transform;
        AeroPart tub = parts["Fuselage_Cockpit"];
        global::Cockpit cockpit = aircraft.GetComponentInChildren<global::Cockpit>(true);
        aircraft.cockpit = tub;
        cockpit.aircraft = aircraft;
        cockpit.joysticks = Array.Empty<global::Cockpit.Joystick>(); // Uh14Systems moves the model's own
        cockpit.throttles = Array.Empty<global::Cockpit.Throttle>();
        cockpit.engineSources = new[] { engine.gameObject };
        nodes["CamPoint"].rotation = root.rotation;
        SeatCrew(aircraft, tub, nodes);
        aircraft.cockpitViewPoint = nodes["CamPoint"];

        int inside = cockpit.tacScreenRender.gameObject.layer;
        Quaternion facing = root.rotation * Quaternion.Euler(DashTiltDeg, 0f, 0f); // seen from the seats, leaning back
        Transform Glass(string name)
        {
            Transform glass = Fs76Template.Pivot(name + "_Page", nodes[name], nodes[name].position - facing * Vector3.forward * .0015f, facing);
            glass.gameObject.layer = inside;
            return glass;
        }

        // The game's page keeps its shape on the middle screen, below what the hood hides.
        RenderTexture page = cockpit.tacScreenUIPrefab.GetComponent<TacScreen>().renderTexture;
        const float hidden = Uh14Domain.GlassUnderHood;
        float wide = Mathf.Min(Screen.x, Screen.y * (1f - hidden) * page.width / page.height);
        Transform seen = Glass("Screen_Center");
        seen.position -= seen.up * (Screen.y * hidden * .5f);
        MeshRenderer middle = Pane(seen, wide, wide * page.height / page.width);
        middle.sharedMaterial = cockpit.tacScreenRender.sharedMaterial;
        cockpit.tacScreenRender = middle;
        TargetCam camera = aircraft.GetComponentInChildren<TargetCam>(true);
        if (camera != null) camera.targetScreenRenderer = middle;

        // The shared displays: boot and pages on the outer screens; on the middle one they cover the game's page while it boots.
        // The model's own panes carry a painted page for pictures only: without them the dark glass of the bezel shows.
        var panes = new Dictionary<string, Transform>(StringComparer.Ordinal)
        {
            ["Screen_Center"] = Glass("Screen_Center"), ["Screen_Pilot"] = Glass("Screen_Pilot"), ["Screen_Copilot"] = Glass("Screen_Copilot"),
        };
        foreach (string name in panes.Keys) nodes[name].GetComponent<Renderer>().enabled = false;
        CockpitGlass.Install(aircraft, tub, panes, Uh14Domain.JsonKey);

        // The donor's warning lamps are meshes of its own cockpit: the warnings stay, on the red lamp in front of each pilot.
        MeshRenderer sink = new GameObject("TerrainWarnSink") { layer = inside }.AddComponent<MeshRenderer>();
        sink.transform.SetParent(cockpit.transform, false);
        sink.enabled = false;
        foreach (CockpitWarningLights warning in aircraft.GetComponentsInChildren<CockpitWarningLights>(true))
        {
            warning.aircraft = aircraft;
            warning.lightRenderers = new[] { nodes["Warning_Lamps"].GetComponent<Renderer>() };
            warning.terrainWarningRenderer = sink;
        }
        aircraft.cockpitRenderers = Array.Empty<Renderer>();
        aircraft.exteriorRenderers = Array.Empty<Renderer>();

        FitDoors(aircraft, tub, nodes);
        if (!GameManager.IsHeadless) Pictures(aircraft, parameters);
    }

    private static void SeatCrew(Aircraft aircraft, AeroPart tub, Dictionary<string, Transform> nodes)
    {
        if (aircraft.pilots.Length < 2) throw new InvalidOperationException("UH-14 donor has no two pilots.");
        Transform root = aircraft.transform;
        Pilot left = aircraft.pilots[0], right = aircraft.pilots[1];
        // The donor's camera sits at its first pilot's helmet: the same offset holds on the new seats.
        Vector3 helmet = aircraft.cockpitViewPoint.position - left.transform.position;
        helmet -= root.right * Vector3.Dot(helmet, root.right);
        for (int i = 2; i < aircraft.pilots.Length; i++) aircraft.pilots[i].gameObject.SetActive(false);
        aircraft.pilots = new[] { left, right };

        foreach ((Pilot pilot, string eye) in new[] { (left, "CamPoint"), (right, "CamPoint_2") })
        {
            Transform seat = Fs76Template.Pivot("Seat_" + eye, tub.transform, nodes[eye].position - helmet, root.rotation);
            pilot.transform.SetParent(seat, false);
            pilot.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            pilot.aircraft = aircraft;
            pilot.unitPart = tub;
            if (pilot.pilotCollider != null) pilot.pilotCollider.enabled = true;
            foreach (Renderer r in pilot.GetComponentsInChildren<Renderer>(true))
                if (r.name.IndexOf("seat", StringComparison.OrdinalIgnoreCase) < 0) r.enabled = true;
        }

        // Hands on the cyclic and on the collective.
        CockpitSeatControls hands = nodes["CamPoint"].gameObject.AddComponent<CockpitSeatControls>();
        hands.occupant = left;
        hands.stick = nodes["Cyclic_1"];
        hands.throttle = nodes["Collective_1"];
        hands.stickOnRight = hands.centreStick = true;
        hands.stickPalm = new Vector3(0f, .57f, .02f);
        hands.throttlePalm = new Vector3(0f, .16f, .39f);
    }

    /// <summary>A flat pane in front of a screen of the model, seen along the anchor's forward axis, with the whole of a picture on it.</summary>
    private static MeshRenderer Pane(Transform at, float width, float height)
    {
        float x = width * .5f, y = height * .5f;
        var mesh = new Mesh
        {
            name = at.name,
            vertices = new[] { new Vector3(-x, -y), new Vector3(-x, y), new Vector3(x, y), new Vector3(x, -y) },
            uv = new[] { Vector2.zero, Vector2.up, Vector2.one, Vector2.right },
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

    // No ejection seats and no canopy to blow: each pilot's door is what the game throws off when they leave.
    private static void FitDoors(Aircraft aircraft, AeroPart tub, Dictionary<string, Transform> nodes)
    {
        Canopy[] stock = aircraft.GetComponentsInChildren<Canopy>(true);
        AudioClip bang = stock.Length > 0 ? stock[0].ejectSound : null;
        foreach (Canopy old in stock) Object.DestroyImmediate(old);
        aircraft.canopies = new[] { Lid(aircraft.transform, tub, nodes["CrewDoor_L"], -1f, bang), Lid(aircraft.transform, tub, nodes["CrewDoor_R"], 1f, bang) };
    }

    private static Canopy Lid(Transform root, AeroPart tub, Transform door, float side, AudioClip bang)
    {
        Transform basis = Fs76Template.Pivot(door.name + "_Lid", door.parent, door.position, root.rotation);
        BoxCollider loose = basis.gameObject.AddComponent<BoxCollider>(); // what the blown door lands on
        loose.size = new Vector3(.12f, 1.2f, .9f);
        loose.center = new Vector3(0f, 0f, -.45f);
        loose.enabled = false;
        Canopy canopy = basis.gameObject.AddComponent<Canopy>();
        canopy.attachedPart = tub;
        canopy.ejectionTransform = basis;
        canopy.ejectionCollider = loose;
        canopy.mass = 15f;
        canopy.ejectionForce = new Vector3(side * 600f, 0f, 0f);
        canopy.fireTime = .1f;
        canopy.openSpeed = 1f;
        canopy.glassDamageThreshold = 100f;
        canopy.glassDamageLimit = 50f;
        canopy.ejectSound = bang;
        canopy.canopyHinges = Array.Empty<Canopy.CanopyHinge>();
        canopy.glassRenderers = Array.Empty<Renderer>();
        return canopy;
    }

    private static void Pictures(Aircraft aircraft, AircraftParameters parameters)
    {
        Sprite icon = Uh14Visuals.Picture(Uh14Domain.MapIconAsset);
        if (icon != null)
        {
            aircraft.definition.friendlyIcon = aircraft.definition.hostileIcon = aircraft.definition.mapIcon = icon;
            aircraft.definition.mapOrient = true;
        }

        GameObject display = Object.Instantiate(parameters.StatusDisplay, aircraft.transform.parent);
        display.name = Uh14Domain.JsonKey + "_StatusDisplay";
        StatusDisplay status = display.GetComponent<StatusDisplay>();
        Image back = status.aircraftBackground;
        foreach (PartStatusDisplay old in status.statusDisplays)
            if (old != null && old.partImage != null && old.partImage != back) Object.DestroyImmediate(old.partImage.gameObject);
        back.sprite = Uh14Visuals.Picture(Uh14Domain.AirframeDiagramAsset);
        back.type = Image.Type.Simple;
        back.preserveAspect = true;
        back.color = Color.white;
        status.statusDisplays = new List<PartStatusDisplay>();
        parameters.StatusDisplay = display;
    }
}
