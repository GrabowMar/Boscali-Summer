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

/// <summary>Cockpit of the FS-9B: two of the game's pilots in tandem on its ejection seats, two hoods hinged at the rear, and the
/// game's tactical page on the GPS that is strapped to the front panel.</summary>
internal static class Fs9Cockpit
{
    private static readonly string[] Shell = { "Canopy_F", "Canopy_R", "Canopy_Arch", "Windscreen" };

    // Face of the GPS on the model, in the aircraft's frame.
    private static readonly Vector3 PageAt = new(-.2131f, .7339f, 6.1505f), PageFacing = new(.3535f, .3969f, -.8471f), PageUp = new(-.0089f, .0532f, .0212f);
    private const float PageWidth = .042f, PageHeight = .058f;

    internal static void Fit(Aircraft aircraft, AircraftParameters parameters, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        Transform root = aircraft.transform;
        AeroPart tub = parts["Fuselage_Cockpit"];
        global::Cockpit cockpit = aircraft.GetComponentInChildren<global::Cockpit>(true);
        int inside = cockpit.tacScreenRender.gameObject.layer;
        aircraft.cockpit = tub;
        cockpit.aircraft = aircraft;
        cockpit.transform.SetParent(tub.transform, true);
        nodes["CamPoint"].rotation = nodes["CamPoint_Rear"].rotation = root.rotation;
        aircraft.cockpitViewPoint = nodes["CamPoint"];

        SeatCrew(aircraft, tub, nodes);
        cockpit.joysticks = new[] { Stick(root, nodes["Stick"]), Stick(root, nodes["Stick_WSO"]) };
        cockpit.throttles = Array.Empty<global::Cockpit.Throttle>(); // Fs9Rig moves them

        MeshRenderer page = Page(root, nodes["Cockpit_Interior"], inside);
        page.sharedMaterial = cockpit.tacScreenRender.sharedMaterial;
        cockpit.tacScreenRender = page;
        aircraft.GetComponentInChildren<TargetCam>(true).targetScreenRenderer = page;

        // The donor's warning lamps are meshes of its own panel: the warnings stay, nothing of it shows.
        MeshRenderer sink = new GameObject("TerrainWarnSink") { layer = inside }.AddComponent<MeshRenderer>();
        sink.transform.SetParent(cockpit.transform, false);
        sink.enabled = false;
        foreach (CockpitWarningLights warning in aircraft.GetComponentsInChildren<CockpitWarningLights>(true))
        {
            warning.aircraft = aircraft;
            warning.transform.SetParent(cockpit.transform, true);
            warning.lightRenderers = Array.Empty<Renderer>();
            warning.terrainWarningRenderer = sink;
        }

        Hoods(aircraft, tub, nodes);
        PanelLight(aircraft, cockpit, tub, nodes, inside);
        SplitViews(aircraft, nodes, page, inside);
        if (!GameManager.IsHeadless) Pictures(aircraft, parameters);
    }

    private static global::Cockpit.Joystick Stick(Transform root, Transform stick)
    {
        Transform motion = Fs76Template.Pivot(stick.name + "_Motion",
            Fs76Template.Pivot(stick.name + "_Frame", stick.parent, stick.position, root.rotation), stick.position, root.rotation);
        stick.SetParent(motion, true);
        return new global::Cockpit.Joystick { transform = motion, range = 12f };
    }

    private static void SeatCrew(Aircraft aircraft, AeroPart tub, Dictionary<string, Transform> nodes)
    {
        Pilot front = aircraft.pilots[0], rear = Object.Instantiate(front, front.transform.parent, false);
        rear.name = "pilot_WSO";
        for (int i = 1; i < aircraft.pilots.Length; i++) aircraft.pilots[i].gameObject.SetActive(false);
        aircraft.pilots = new[] { front, rear };
        foreach ((Pilot pilot, string seat, string eye, string tag) in new[] { (front, "pilot", "CamPoint", ""), (rear, "WSO", "CamPoint_Rear", "_WSO") })
        {
            pilot.transform.SetParent(nodes[seat], false);
            pilot.transform.SetPositionAndRotation(nodes[seat].position, aircraft.transform.rotation);
            pilot.aircraft = aircraft;
            pilot.unitPart = tub;
            if (pilot.pilotCollider != null) pilot.pilotCollider.enabled = true;
            foreach (Renderer r in pilot.GetComponentsInChildren<Renderer>(true)) r.enabled = true;

            CockpitSeatControls hands = nodes[eye].gameObject.AddComponent<CockpitSeatControls>();
            hands.occupant = pilot;
            hands.stick = nodes["Stick" + tag];
            hands.throttle = nodes["Throttle" + tag];
            hands.stickOnRight = true;
            hands.centreStick = true;
            hands.stickPalm = new Vector3(0f, .50f, -.07f);
            hands.throttlePalm = new Vector3(.03f, .17f, -.05f);
            hands.kneeRest = new Vector3(.16f, -.70f, .47f);
            hands.ankleRest = new Vector3(.17f, -1.10f, .62f);
        }
    }

    private static MeshRenderer Page(Transform root, Transform panel, int inside)
    {
        Vector3 facing = root.TransformDirection(PageFacing.normalized);
        Transform at = Fs76Template.Pivot("TacPage", panel, root.TransformPoint(PageAt) + facing * .0012f, Quaternion.LookRotation(-facing, root.TransformDirection(PageUp)));
        at.gameObject.layer = inside;
        const float x = PageWidth * .5f, y = PageHeight * .5f;
        var mesh = new Mesh
        {
            name = "FS9_TacPage",
            vertices = new[] { new Vector3(-x, -y), new Vector3(-x, y), new Vector3(x, y), new Vector3(x, -y) },
            uv = new[] { Vector2.zero, Vector2.up, Vector2.one, Vector2.right },
            triangles = new[] { 0, 1, 2, 0, 2, 3 },
        };
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        at.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer page = at.gameObject.AddComponent<MeshRenderer>();
        page.shadowCastingMode = ShadowCastingMode.Off;
        page.receiveShadows = false;
        return page;
    }

    // Each hood swings up on its rear hinge, and leaves in one piece when its man ejects.
    private static void Hoods(Aircraft aircraft, AeroPart tub, Dictionary<string, Transform> nodes)
    {
        Canopy[] stock = aircraft.GetComponentsInChildren<Canopy>(true);
        AudioClip bang = stock.Length > 0 ? stock[0].ejectSound : null;
        Canopy pattern = stock[0];
        aircraft.canopies = Array.ConvertAll(new[] { "Canopy_F", "Canopy_R" }, name =>
        {
            Transform hood = nodes[name];
            hood.SetParent(Fs76Template.Pivot(name + "_Frame", hood.parent, hood.position, hood.rotation), true);
            Bounds shell = hood.GetComponent<MeshFilter>().sharedMesh.bounds;
            BoxCollider box = hood.gameObject.AddComponent<BoxCollider>();
            box.center = shell.center;
            box.size = shell.size;
            box.enabled = false;
            Canopy canopy = Fs76Template.Pivot(name + "_Hood", hood, hood.position, aircraft.transform.rotation).gameObject.AddComponent<Canopy>();
            canopy.attachedPart = tub;
            canopy.ejectionTransform = hood;
            canopy.ejectionCollider = box;
            canopy.mass = 40f;
            canopy.ejectionForce = pattern.ejectionForce;
            canopy.fireTime = pattern.fireTime;
            canopy.openSpeed = pattern.openSpeed;
            canopy.glassDamageThreshold = 100f;
            canopy.glassDamageLimit = 50f;
            canopy.ejectSound = bang;
            canopy.canopyHinges = new[] { new Canopy.CanopyHinge { transform = hood, hingeAngle = -50f } };
            canopy.glassRenderers = Array.Empty<Renderer>();
            return canopy;
        });
        foreach (Canopy old in stock) Object.DestroyImmediate(old);
    }

    // Skylight by day, panel light by night, switched with the aircraft's power by the KR-37's script.
    private static void PanelLight(Aircraft aircraft, global::Cockpit cockpit, AeroPart tub, Dictionary<string, Transform> nodes, int inside)
    {
        foreach (BuildingLights stock in cockpit.GetComponentsInChildren<BuildingLights>(true)) Object.DestroyImmediate(stock);
        foreach (Light old in cockpit.GetComponentsInChildren<Light>(true)) old.enabled = false;
        Light[] lamps = Array.ConvertAll(new[] { "CamPoint", "CamPoint_Rear" }, eye =>
        {
            Light lamp = new GameObject(eye + "_Flood") { layer = inside }.AddComponent<Light>();
            lamp.transform.SetParent(nodes[eye], false);
            lamp.transform.localPosition = new Vector3(0f, .10f, .22f);
            lamp.transform.localRotation = Quaternion.LookRotation(new Vector3(0f, -1f, .55f));
            lamp.type = LightType.Spot;
            lamp.spotAngle = 140f;
            lamp.innerSpotAngle = 70f;
            lamp.range = 1.6f;
            lamp.shadows = LightShadows.None;
            lamp.cullingMask = 1 << inside;
            return lamp;
        });
        cockpit.gameObject.AddComponent<Kr37CockpitNightLights>().Bind(aircraft, tub, lamps, nodes);
    }

    // The pilot's own view draws the cockpit and the hoods on its own layer: the main camera cuts off whatever is within 0.2 m of the eye.
    // From outside a copy of the cockpit shows through the glass.
    private static void SplitViews(Aircraft aircraft, Dictionary<string, Transform> nodes, Renderer page, int inside)
    {
        var pilotSees = new List<Renderer>();
        var othersSee = new List<Renderer>();
        int body = aircraft.gameObject.layer;
        foreach (string name in Shell)
        {
            Renderer outer = nodes[name].GetComponent<Renderer>();
            pilotSees.Add(Twin(outer, inside));
            othersSee.Add(outer);
        }
        foreach (MeshRenderer r in nodes["Cockpit_Interior"].GetComponentsInChildren<MeshRenderer>(true))
        {
            pilotSees.Add(r);
            if (r != page) othersSee.Add(Twin(r, body));
        }

        LODGroup group = nodes["Canopy_F"].GetComponentInParent<LODGroup>(true);
        if (group == null) group = aircraft.GetComponentInChildren<LODGroup>(true);
        if (group != null)
        {
            LOD[] levels = group.GetLODs();
            List<Renderer> near = new List<Renderer>(levels[0].renderers).FindAll(r => !pilotSees.Contains(r));
            foreach (Renderer r in othersSee)
                if (!near.Contains(r)) near.Add(r);
            levels[0].renderers = near.ToArray();
            group.SetLODs(levels);
        }
        foreach (Renderer r in pilotSees)
        {
            r.gameObject.layer = inside;
            r.enabled = false;
        }
        aircraft.cockpitRenderers = pilotSees.ToArray();
        aircraft.exteriorRenderers = othersSee.ToArray();
    }

    private static MeshRenderer Twin(Renderer of, int layer)
    {
        var go = new GameObject(of.name + "_Twin") { layer = layer };
        go.transform.SetParent(of.transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = of.GetComponent<MeshFilter>().sharedMesh;
        MeshRenderer twin = go.AddComponent<MeshRenderer>();
        twin.sharedMaterials = of.sharedMaterials;
        twin.shadowCastingMode = layer == of.gameObject.layer ? of.shadowCastingMode : ShadowCastingMode.Off;
        return twin;
    }

    private static void Pictures(Aircraft aircraft, AircraftParameters parameters)
    {
        Sprite icon = Fs9Visuals.Picture(Fs9Domain.MapIconAsset);
        if (icon != null)
        {
            aircraft.definition.friendlyIcon = aircraft.definition.hostileIcon = aircraft.definition.mapIcon = icon;
            aircraft.definition.mapOrient = true;
        }

        GameObject display = Object.Instantiate(parameters.StatusDisplay, aircraft.transform.parent);
        display.name = Fs9Domain.JsonKey + "_StatusDisplay";
        StatusDisplay status = display.GetComponent<StatusDisplay>();
        Image back = status.aircraftBackground;
        foreach (PartStatusDisplay old in status.statusDisplays)
            if (old != null && old.partImage != null && old.partImage != back) Object.DestroyImmediate(old.partImage.gameObject);
        back.sprite = Fs9Visuals.Picture(Fs9Domain.AirframeDiagramAsset);
        back.type = Image.Type.Simple;
        back.preserveAspect = true;
        back.color = Color.white;
        status.statusDisplays = new List<PartStatusDisplay>(); // PartDamageMarks fills it
        parameters.StatusDisplay = display;
    }
}
