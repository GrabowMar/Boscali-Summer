using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>Cockpit of the VX-77: the game's two crew and tactical page in the model's own tandem tub, its canopies and its pictures.</summary>
internal static class Vx77Cockpit
{
    // The Tarantula's tactical page: windows of its picture that hold one panel each.
    private static readonly Rect MainPage = new Rect(.001f, .277f, .499f, .718f), SidePage = new Rect(.5f, .445f, .38f, .552f),
        StripPage = new Rect(.004f, .016f, .246f, .251f);

    // The middle of each display area just over its glass, front seat then rear, in the aircraft's frame; how far it leans back and
    // turns towards its reader, in degrees. build_vx77.py writes these numbers into art/textures/cockpit.json. Panes without a window
    // belong to CockpitGlass (Vx77Glass); the first keeps the shape of the game's page and is a little lower than its glass.
    private static readonly (Vector3 at, float lean, float turn, Vector2 size, Rect window)[] Screens =
    {
        (new Vector3(-.1555f, -.8352f, 9.2273f), 12.41f, 0f, new Vector2(.306f, .2026f), MainPage),
        (new Vector3(.1555f, -.8352f, 9.2273f), 12.41f, 0f, new Vector2(.306f, .214f), default),
        (new Vector3(0f, -.9827f, 9.1708f), 46.22f, 0f, new Vector2(.202f, .124f), default),
        (new Vector3(-.3677f, -.1631f, 7.3044f), 10.29f, -24.78f, new Vector2(.29f, .192f), MainPage),
        (new Vector3(.3677f, -.1631f, 7.3044f), 10.29f, 24.78f, new Vector2(.29f, .192f), SidePage),
        (new Vector3(0f, -.261f, 7.1876f), 17.74f, 0f, new Vector2(.246f, .132f), StripPage),
    };

    internal static void Fit(Aircraft aircraft, AircraftParameters parameters, Dictionary<string, AeroPart> parts,
        Dictionary<string, Transform> nodes, Turbofan[] engines)
    {
        Transform root = aircraft.transform;
        AeroPart tub = parts["Cockpit"];
        global::Cockpit cockpit = aircraft.GetComponentInChildren<global::Cockpit>(true);
        aircraft.cockpit = tub;
        cockpit.aircraft = aircraft;
        cockpit.joysticks = Array.Empty<global::Cockpit.Joystick>(); // the donor's are its own cockpit's meshes
        cockpit.throttles = Array.Empty<global::Cockpit.Throttle>();
        cockpit.engineSources = Array.ConvertAll(engines, e => e.gameObject);

        SeatCrew(aircraft, tub, nodes);
        nodes["CamPoint"].rotation = root.rotation;
        aircraft.cockpitViewPoint = nodes["CamPoint"];

        int inside = cockpit.tacScreenRender.gameObject.layer;
        Material page = cockpit.tacScreenRender.sharedMaterial;
        for (int i = 0; i < Screens.Length; i++)
        {
            Transform glass = Fs76Template.Pivot("Tacscreen_" + i, tub.transform, root.TransformPoint(Screens[i].at),
                root.rotation * Quaternion.Euler(Screens[i].lean, Screens[i].turn, 0f));
            glass.gameObject.layer = inside;
            nodes["Tacscreen_" + i] = glass;
            if (Screens[i].window.width <= 0f) continue; // CockpitGlass measures it from the spec and draws on it
            MeshRenderer pane = Pane(glass, Screens[i].size, Screens[i].window);
            pane.sharedMaterial = page;
            if (i > 0) continue;
            cockpit.tacScreenRender = pane;
            aircraft.GetComponentInChildren<TargetCam>(true).targetScreenRenderer = pane;
        }

        // The donor's warning lamps are meshes of its own cockpit: the warnings stay, nothing of it shows.
        MeshRenderer sink = new GameObject("TerrainWarnSink") { layer = inside }.AddComponent<MeshRenderer>();
        sink.transform.SetParent(cockpit.transform, false);
        sink.enabled = false;
        foreach (CockpitWarningLights warning in aircraft.GetComponentsInChildren<CockpitWarningLights>(true))
        {
            warning.lightRenderers = Array.Empty<Renderer>();
            warning.terrainWarningRenderer = sink;
        }
        aircraft.cockpitRenderers = Array.Empty<Renderer>();
        aircraft.exteriorRenderers = Array.Empty<Renderer>();

        FitCanopies(aircraft, tub, nodes);
        CockpitGlass.Install(aircraft, tub, nodes, Vx77Domain.JsonKey);
        aircraft.gameObject.AddComponent<Vx77Displays>().Bind(aircraft);
        if (!GameManager.IsHeadless) Pictures(aircraft, parameters);
    }

    private static void SeatCrew(Aircraft aircraft, AeroPart tub, Dictionary<string, Transform> nodes)
    {
        if (aircraft.pilots.Length < 2) throw new InvalidOperationException("VX-77 donor has no two pilots.");
        Transform root = aircraft.transform;
        Pilot front = aircraft.pilots[0], rear = aircraft.pilots[1];
        // The donor's camera sits at its first pilot's helmet: the same offset holds on the new seats.
        Vector3 helmet = aircraft.cockpitViewPoint.position - front.transform.position;
        helmet -= root.right * Vector3.Dot(helmet, root.right);
        for (int i = 2; i < aircraft.pilots.Length; i++) aircraft.pilots[i].gameObject.SetActive(false);
        aircraft.pilots = new[] { front, rear };

        foreach ((Pilot pilot, string eye) in new[] { (front, "CamPoint"), (rear, "GunnerCamPoint") })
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
    }

    /// <summary>A flat pane in front of a screen of the model, seen along the anchor's forward axis, with one window of a picture on it.</summary>
    internal static MeshRenderer Pane(Transform at, Vector2 size, Rect window)
    {
        float x = size.x * .5f, y = size.y * .5f;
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

    // Both hoods swing up and over to the left about their right-hand sills.
    private static void FitCanopies(Aircraft aircraft, AeroPart tub, Dictionary<string, Transform> nodes)
    {
        Canopy[] old = aircraft.GetComponentsInChildren<Canopy>(true);
        AudioClip bang = old.Length > 0 ? old[0].ejectSound : null;
        foreach (Canopy canopy in old) Object.DestroyImmediate(canopy);
        aircraft.canopies = new[]
        {
            Hood(aircraft.transform, tub, nodes["Canopy_F"], new Vector3(-.14f, -.02f, .99f), bang),
            Hood(aircraft.transform, tub, nodes["Canopy_R"], new Vector3(0f, -.03f, 1f), bang),
        };
    }

    private static Canopy Hood(Transform root, AeroPart tub, Transform hood, Vector3 sill, AudioClip bang)
    {
        // The game turns a hinge about its parent's right axis, so that axis runs along the sill.
        Transform basis = Fs76Template.Pivot(hood.name + "_Basis", tub.transform, hood.position,
            root.rotation * Quaternion.FromToRotation(Vector3.right, sill.normalized));
        Transform hinge = Fs76Template.Pivot(hood.name + "_Hinge", basis, hood.position, basis.rotation);
        hinge.localRotation = Quaternion.identity;
        hood.SetParent(hinge, true);
        BoxCollider loose = basis.gameObject.AddComponent<BoxCollider>(); // what the blown hood lands on
        loose.size = new Vector3(1.8f, .3f, 1f);
        loose.center = new Vector3(0f, 0f, .8f); // the basis's X runs along the sill, so its Z points inboard
        loose.enabled = false;

        Canopy canopy = basis.gameObject.AddComponent<Canopy>();
        canopy.attachedPart = tub;
        canopy.ejectionTransform = basis;
        canopy.ejectionCollider = loose;
        canopy.mass = 30f;
        canopy.ejectionForce = new Vector3(-1000f, 0f, 0f);
        canopy.fireTime = .2f;
        canopy.openSpeed = 1f;
        canopy.glassDamageThreshold = 100f;
        canopy.glassDamageLimit = 50f;
        canopy.ejectSound = bang;
        canopy.canopyHinges = new[] { new Canopy.CanopyHinge { transform = hinge, hingeAngle = -72f } };
        canopy.glassRenderers = hood.TryGetComponent(out Renderer glass) ? new[] { glass } : Array.Empty<Renderer>();
        return canopy;
    }

    private static void Pictures(Aircraft aircraft, AircraftParameters parameters)
    {
        Sprite icon = Vx77Visuals.Picture(Vx77Domain.MapIconAsset);
        if (icon != null)
        {
            aircraft.definition.friendlyIcon = aircraft.definition.hostileIcon = aircraft.definition.mapIcon = icon;
            aircraft.definition.mapOrient = true;
        }

        GameObject display = Object.Instantiate(parameters.StatusDisplay, aircraft.transform.parent);
        display.name = Vx77Domain.JsonKey + "_StatusDisplay";
        StatusDisplay status = display.GetComponent<StatusDisplay>();
        Image back = status.aircraftBackground;
        foreach (PartStatusDisplay old in status.statusDisplays)
            if (old != null && old.partImage != null && old.partImage != back) Object.DestroyImmediate(old.partImage.gameObject);
        back.sprite = Vx77Visuals.Picture(Vx77Domain.AirframeDiagramAsset);
        back.type = Image.Type.Simple;
        back.preserveAspect = true;
        back.color = Color.white;
        status.statusDisplays = new List<PartStatusDisplay>();
        parameters.StatusDisplay = display;
    }
}

/// <summary>What only the VX-77 has to tell its displays: pods, tail fan, bays and the four built-in guns.</summary>
internal sealed class Vx77Displays : MonoBehaviour, ICockpitGlassFeed
{
    [SerializeField] private Aircraft aircraft;
    private Vx77Systems systems;

    internal void Bind(Aircraft owner) => aircraft = owner;

    private void Start() => systems = GetComponent<Vx77Systems>();

    public void Feed(GlassData data)
    {
        if (aircraft == null || systems == null) return;
        bool bay = systems.AnyBayOpen;
        Vx77TiltPage tilt = data.Page<Vx77TiltPage>();
        tilt.Joint = systems.JointDeg;
        tilt.Command = systems.CommandDeg;
        tilt.Left = Mathf.Clamp01(systems.PodThrust(0));
        tilt.Right = Mathf.Clamp01(systems.PodThrust(1));
        tilt.FanDoors = systems.TailFanDoors;
        tilt.Hold = bay ? "BAY OPEN" : Vx77Domain.HoldsPodsUpright(aircraft.radarAlt, aircraft.speed, aircraft.gearDeployed) ? "UPRIGHT" : null;

        float drop = systems.GunDrop, gates = systems.GatesShut;
        int running = systems.EnginesRunning();
        data.Row("PODS", tilt.Joint, "DEG");
        data.Row("TAIL FAN", Vx77TiltPage.Word(tilt.FanDoors, "SHUT", "OPEN"), Moving(tilt.FanDoors));
        data.Row("CROSS SHAFT", running / (float)Vx77Domain.EngineCount * 100f, "%", 0, running == 0 ? GlassLevel.Warning : running < Vx77Domain.EngineCount ? GlassLevel.Caution : GlassLevel.None);
        data.Row("BELLY GUN", Vx77TiltPage.Word(drop, "STOWED", "DOWN"), Moving(drop));
        data.Row("GUN GATES", Vx77TiltPage.Word(gates, "OPEN", "SHUT"), Moving(gates));
        data.Row("BAYS", bay ? "OPEN" : "SHUT", bay ? GlassLevel.Caution : GlassLevel.None);

        Vx77GunsPage guns = data.Page<Vx77GunsPage>();
        Gun(guns, 0, Vx77Weapons.ChinInfo, null, GlassLevel.None);
        Gun(guns, 1, Vx77Weapons.RailInfo, running == 0 ? "NO POWER" : drop < .99f ? drop < .01f ? "STOWED" : "MOVING" : null, running == 0 ? GlassLevel.Warning : drop < .01f ? GlassLevel.None : GlassLevel.Caution);
        Gun(guns, 2, Vx77Weapons.NoseInfo, null, GlassLevel.None);
        Gun(guns, 3, Vx77Weapons.TailInfo, null, GlassLevel.None);
    }

    private static GlassLevel Moving(float open) => open > .01f && open < .99f ? GlassLevel.Caution : GlassLevel.None;

    private void Gun(Vx77GunsPage page, int i, WeaponInfo info, string held, GlassLevel level)
    {
        int rounds = 0, full = 0;
        if (info != null && aircraft.weaponStations != null)
            for (int s = 0; s < aircraft.weaponStations.Count; s++)
            {
                WeaponStation station = aircraft.weaponStations[s];
                if (station == null || station.WeaponInfo != info) continue;
                rounds += Mathf.Max(0, station.GetAmmoTotal());
                full += Mathf.Max(0, station.FullAmmo);
            }
        if (full <= 0) page.Set(i, "NOT FITTED", GlassLevel.None, 0, 0);
        else if (rounds <= 0) page.Set(i, "EMPTY", GlassLevel.Caution, 0, full);
        else if (held != null) page.Set(i, held, level, rounds, full);
        else page.Set(i, "READY", GlassLevel.Normal, rounds, full);
    }
}
