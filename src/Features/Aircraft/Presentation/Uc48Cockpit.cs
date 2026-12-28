using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects.Immersion;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>Cockpit of the UC-48: the game's two pilots side by side on fixed seats, its tactical page on the model's screen, two crew doors.</summary>
internal static class Uc48Cockpit
{
    internal static void Fit(Encyclopedia encyclopedia, Aircraft aircraft, AircraftParameters parameters, Dictionary<string, AeroPart> parts,
        Dictionary<string, Transform> nodes, ConstantSpeedProp[] props)
    {
        Transform root = aircraft.transform;
        AeroPart cabin = parts["Fuselage_Cockpit"];
        global::Cockpit cockpit = aircraft.GetComponentInChildren<global::Cockpit>(true);
        aircraft.cockpit = cabin;
        cockpit.aircraft = aircraft;
        cockpit.joysticks = Array.Empty<global::Cockpit.Joystick>(); // Uc48Flight moves the model's own
        cockpit.throttles = Array.Empty<global::Cockpit.Throttle>();
        cockpit.engineSources = new[] { parts["Nacelle_L"].gameObject, parts["Nacelle_R"].gameObject, props[0].gameObject, props[1].gameObject };

        SeatCrew(encyclopedia, aircraft, cabin, nodes);
        nodes["CamPoint"].rotation = nodes["CopilotCamPoint"].rotation = root.rotation;
        aircraft.cockpitViewPoint = nodes["CamPoint"];

        MeshRenderer screen = Page(root, nodes["TacScreen"], nodes["CamPoint"].position);
        screen.sharedMaterial = cockpit.tacScreenRender.sharedMaterial;
        screen.gameObject.layer = cockpit.tacScreenRender.gameObject.layer;
        cockpit.tacScreenRender = screen;
        aircraft.GetComponentInChildren<TargetCam>(true).targetScreenRenderer = screen;

        // The donor's warning lamps are meshes of its own canopy: the warnings stay, nothing of it shows.
        MeshRenderer sink = new GameObject("TerrainWarnSink") { layer = screen.gameObject.layer }.AddComponent<MeshRenderer>();
        sink.transform.SetParent(cockpit.transform, false);
        sink.enabled = false;
        foreach (CockpitWarningLights warning in aircraft.GetComponentsInChildren<CockpitWarningLights>(true))
        {
            warning.transform.SetParent(cockpit.transform, true); // it hangs under a canopy that goes
            warning.lightRenderers = Array.Empty<Renderer>();
            warning.terrainWarningRenderer = sink;
        }
        aircraft.cockpitRenderers = new Renderer[] { screen }; // only read from the seat, and tells the panel light the pilot is in it
        aircraft.exteriorRenderers = Array.Empty<Renderer>();

        FitDoors(aircraft, cabin, nodes);
        PanelLight(aircraft, cockpit, cabin, nodes);
        if (!GameManager.IsHeadless) Pictures(aircraft, parameters);
    }

    // The game's page on the model's dark glass. The hood hides the top of the glass from the captain's eye, so the page keeps below it.
    // The right fifth of the page is left out: it lies on its side for a second screen of the donor, and the HUD and the dials show the same.
    private static MeshRenderer Page(Transform root, Transform glass, Vector3 eye)
    {
        const float visible = .85f, share = .785f;
        Bounds b = glass.GetComponent<MeshFilter>().sharedMesh.bounds;
        Vector3 size = Vector3.Scale(b.size, glass.lossyScale), middle = glass.TransformPoint(b.center);
        Vector3 normal = size.x <= size.y && size.x <= size.z ? glass.right : size.y <= size.z ? glass.up : glass.forward;
        if (Vector3.Dot(normal, eye - middle) < 0f) normal = -normal;
        Transform pane = Fs76Template.Pivot("TacPage", glass, middle + normal * .001f, Quaternion.LookRotation(-normal, root.up));
        Vector3 across = glass.InverseTransformDirection(pane.right), upward = glass.InverseTransformDirection(pane.up);
        float x = Mathf.Abs(Vector3.Dot(across, size)) * .5f, y = Mathf.Abs(Vector3.Dot(upward, size)) * .5f;
        var mesh = new Mesh
        {
            name = "UC48_TacPage",
            vertices = new[] { new Vector3(-x, -y), new Vector3(-x, y * (2f * visible - 1f)), new Vector3(x, y * (2f * visible - 1f)), new Vector3(x, -y) },
            uv = new[] { Vector2.zero, Vector2.up, new Vector2(share, 1f), new Vector2(share, 0f) },
            triangles = new[] { 0, 1, 2, 0, 2, 3 },
        };
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        pane.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer page = pane.gameObject.AddComponent<MeshRenderer>();
        page.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        page.receiveShadows = false;
        return page;
    }

    private static void SeatCrew(Encyclopedia encyclopedia, Aircraft aircraft, AeroPart cabin, Dictionary<string, Transform> nodes)
    {
        Transform root = aircraft.transform;
        Pilot captain = aircraft.pilots[0], mate = aircraft.pilots[1];
        // The donor's camera sits at its pilot's helmet: the same offset holds on the new seats.
        Vector3 helmet = aircraft.cockpitViewPoint.position - captain.transform.position;
        helmet -= root.right * Vector3.Dot(helmet, root.right);
        MeshFilter fixedSeat = FixedSeat(encyclopedia);

        foreach ((Pilot pilot, string side, string eyeName) in new[] { (captain, "_L", "CamPoint"), (mate, "_R", "CopilotCamPoint") })
        {
            Transform eye = nodes[eyeName];
            Transform seat = Fs76Template.Pivot("Crew" + side, cabin.transform, eye.position - helmet, root.rotation);
            pilot.transform.SetParent(seat, false);
            pilot.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            pilot.aircraft = aircraft;
            pilot.unitPart = cabin;
            pilot.ejectionSeat = false;
            pilot.exitDirection = side == "_L" ? Pilot.ExitDirection.Left : Pilot.ExitDirection.Right;
            if (pilot.pilotCollider != null) pilot.pilotCollider.enabled = true;
            foreach (Renderer r in pilot.GetComponentsInChildren<Renderer>(true))
            {
                r.enabled = true;
                if (fixedSeat == null || r.name != "EjectionSeat") continue;
                r.GetComponent<MeshFilter>().sharedMesh = fixedSeat.sharedMesh;
                r.sharedMaterials = fixedSeat.GetComponent<Renderer>().sharedMaterials;
            }

            CockpitSeatControls hands = eye.gameObject.AddComponent<CockpitSeatControls>();
            hands.occupant = pilot;
            hands.stick = nodes["Yoke" + side];
            hands.throttle = nodes["Throttles"];
            hands.stickOnRight = side == "_R"; // the throttles stand between the seats
            hands.centreStick = true;
            hands.stickPalm = new Vector3(side == "_L" ? -.149f : .149f, .08f, 0f);
            hands.throttlePalm = new Vector3(0f, .221f, 0f);
            hands.kneeRest = new Vector3(.16f, -.73f, .47f);
            hands.ankleRest = new Vector3(.17f, -1.11f, .65f);
        }
    }

    private static MeshFilter FixedSeat(Encyclopedia encyclopedia)
    {
        AircraftDefinition helicopter = encyclopedia.aircraft.Find(d => d != null && d.jsonKey == Uc48Domain.SeatDonorKey);
        return helicopter == null || helicopter.unitPrefab == null ? null : Array.Find(helicopter.unitPrefab.GetComponentsInChildren<MeshFilter>(true),
            f => f.sharedMesh != null && f.sharedMesh.name == "fixedSeat_armor");
    }

    // Skylight by day, dim blue by night. It hangs behind the windscreen and shines on the panel, away from the outer skin.
    private static void PanelLight(Aircraft aircraft, global::Cockpit cockpit, AeroPart cabin, Dictionary<string, Transform> nodes)
    {
        foreach (Light old in cockpit.GetComponentsInChildren<Light>(true)) old.enabled = false;
        Vector3 between = (nodes["CamPoint"].position + nodes["CopilotCamPoint"].position) * .5f;
        var lamps = new Light[2];
        for (int i = 0; i < lamps.Length; i++)
        {
            Transform root = aircraft.transform;
            Transform at = Fs76Template.Pivot("PanelLight_" + i, cabin.transform, between + root.right * (i == 0 ? -.4f : .4f) + root.up * .16f + root.forward * .1f,
                Quaternion.LookRotation(root.forward - root.up * 1.1f, root.up));
            Light lamp = lamps[i] = at.gameObject.AddComponent<Light>();
            lamp.type = LightType.Spot;
            lamp.spotAngle = 130f;
            lamp.innerSpotAngle = 60f;
            lamp.range = 2.2f;
            lamp.shadows = LightShadows.None;
        }
        cockpit.gameObject.AddComponent<Kr37CockpitNightLights>().Bind(aircraft, cabin, lamps, nodes);
    }

    // The game's canopy only keeps the time: Uc48Rig swings the doors, and nothing is blown off.
    private static void FitDoors(Aircraft aircraft, AeroPart cabin, Dictionary<string, Transform> nodes)
    {
        foreach (Canopy old in aircraft.GetComponentsInChildren<Canopy>(true)) Object.DestroyImmediate(old);
        aircraft.canopies = Array.ConvertAll(new[] { "_L", "_R" }, side =>
        {
            Transform host = Fs76Template.Pivot("CrewDoor" + side + "_Clock", cabin.transform, nodes["CrewDoor" + side].position, aircraft.transform.rotation);
            BoxCollider loose = host.gameObject.AddComponent<BoxCollider>();
            loose.enabled = false;
            Canopy door = host.gameObject.AddComponent<Canopy>();
            door.attachedPart = cabin;
            door.ejectionCollider = loose;
            door.canopyHinges = Array.Empty<Canopy.CanopyHinge>();
            door.glassRenderers = Array.Empty<Renderer>();
            door.openSpeed = 1f;
            door.glassDamageThreshold = 100f;
            door.glassDamageLimit = 50f;
            return door;
        });
    }

    private static void Pictures(Aircraft aircraft, AircraftParameters parameters)
    {
        Sprite icon = Uc48Visuals.Picture(Uc48Domain.MapIconAsset);
        if (icon != null)
        {
            aircraft.definition.friendlyIcon = aircraft.definition.hostileIcon = aircraft.definition.mapIcon = icon;
            aircraft.definition.mapOrient = true;
        }

        GameObject display = Object.Instantiate(parameters.StatusDisplay, aircraft.transform.parent);
        display.name = Uc48Domain.JsonKey + "_StatusDisplay";
        StatusDisplay status = display.GetComponent<StatusDisplay>();
        Image back = status.aircraftBackground;
        foreach (PartStatusDisplay old in status.statusDisplays)
            if (old != null && old.partImage != null && old.partImage != back) Object.DestroyImmediate(old.partImage.gameObject);
        back.sprite = Uc48Visuals.Picture(Uc48Domain.AirframeDiagramAsset);
        back.type = Image.Type.Simple;
        back.preserveAspect = true;
        back.color = Color.white;
        status.statusDisplays = new List<PartStatusDisplay>();
        parameters.StatusDisplay = display;
    }
}
