using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects.Immersion;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>Cockpits of the KM-24: the game's two crew in the model's own seats, its tactical page on the pilot's board, the mod's displays,
/// the missile lamp and the two hatches.</summary>
internal static class Km24Cockpit
{
    // The part of the Chicane's tactical page that holds the map and the target.
    private static readonly Rect MainPage = new Rect(0f, .252f, .75f, .748f);
    private const float BoardLeanDeg = 12.4f; // the pilot's board leans back

    internal static void Fit(Aircraft aircraft, AircraftParameters parameters, Dictionary<string, AeroPart> parts,
        Dictionary<string, Transform> nodes, TurbineEngine[] engines, Km24Systems systems)
    {
        Transform root = aircraft.transform;
        AeroPart tub = parts["Fuselage_Cockpit"];
        global::Cockpit cockpit = aircraft.GetComponentInChildren<global::Cockpit>(true);
        aircraft.cockpit = tub;
        cockpit.aircraft = aircraft;
        cockpit.joysticks = Array.Empty<global::Cockpit.Joystick>(); // the donor's are its own cockpit's meshes
        cockpit.throttles = Array.Empty<global::Cockpit.Throttle>();
        cockpit.engineSources = Array.ConvertAll(engines, e => e.gameObject);

        SeatCrew(aircraft, tub, nodes);
        nodes["CamPoint"].rotation = root.rotation;
        aircraft.cockpitViewPoint = nodes["CamPoint"];

        // The Chicane does not name the renderer of its tactical screen, so the page comes from what draws it.
        Material page = cockpit.tacScreenUIPrefab.GetComponent<TacScreen>().screenMaterial;
        MeshRenderer map = LivePane(nodes["Tacscreen"], Vector2.zero, new Vector2(.330f, .160f), MainPage, page, PhysicsLayers.Cockpit, root, tub);
        cockpit.tacScreenRender = map;
        aircraft.GetComponentInChildren<TargetCam>(true).targetScreenRenderer = map;
        // Every other screen belongs to the mod's display kit; on this one it only covers the game's page during the boot.
        var screens = new Dictionary<string, Transform>(nodes) { ["Tacscreen"] = map.transform };
        CockpitGlass.Install(aircraft, tub, screens, Km24Domain.JsonKey);
        aircraft.gameObject.AddComponent<Km24GlassFeed>().Bind(aircraft, systems);

        AircraftCockpitUiKit.BindWarning(aircraft, nodes["MissileWarning_Lamp"].GetComponent<Renderer>(), -1, "TerrainWarnSink");
        aircraft.cockpitRenderers = Array.Empty<Renderer>();
        aircraft.exteriorRenderers = Array.Empty<Renderer>();

        FitHatches(aircraft, tub, nodes);
        if (!GameManager.IsHeadless) Pictures(aircraft, parameters);
    }

    private static void SeatCrew(Aircraft aircraft, AeroPart tub, Dictionary<string, Transform> nodes)
    {
        if (aircraft.pilots.Length < 2) throw new InvalidOperationException("KM-24 donor has no two pilots.");
        Transform root = aircraft.transform;
        Vector3 view = aircraft.cockpitViewPoint.position;
        Pilot flying = aircraft.pilots[0], gunner = aircraft.pilots[1];
        // The donor's camera sits at one helmet: the same offset holds on the new seats.
        Pilot seen = (flying.transform.position - view).sqrMagnitude < (gunner.transform.position - view).sqrMagnitude ? flying : gunner;
        Vector3 helmet = view - seen.transform.position;
        helmet -= root.right * Vector3.Dot(helmet, root.right);
        for (int i = 2; i < aircraft.pilots.Length; i++) aircraft.pilots[i].gameObject.SetActive(false);

        foreach ((Pilot pilot, string eye) in new[] { (flying, "CamPoint"), (gunner, "CamPoint_2") })
        {
            Transform seat = Km24Template.Pivot("Seat_" + eye, tub.transform, nodes[eye].position - helmet, root.rotation);
            pilot.transform.SetParent(seat, false);
            pilot.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            pilot.aircraft = aircraft;
            pilot.unitPart = tub;
            if (pilot.pilotCollider != null) pilot.pilotCollider.enabled = true;
            foreach (Renderer r in pilot.GetComponentsInChildren<Renderer>(true))
                if (r.name.IndexOf("seat", StringComparison.OrdinalIgnoreCase) < 0) r.enabled = true;
        }
        aircraft.pilots = new[] { flying, gunner };

        // The pilot's arms and legs, as in the game's own cockpits: one hand on the stick, one on the collective.
        CockpitSeatControls hands = nodes["CamPoint"].gameObject.AddComponent<CockpitSeatControls>();
        hands.occupant = flying;
        hands.stick = nodes["Stick"];
        hands.throttle = nodes["Throttle"];
        hands.stickOnRight = hands.centreStick = true;
        hands.stickPalm = new Vector3(0f, .53f, .04f); // just under the top of the grip
        hands.throttlePalm = new Vector3(0f, .27f, .345f);
    }

    private static Transform Glass(string name, Transform node, Vector2 shift, Transform root, AeroPart tub)
    {
        Quaternion turn = root.rotation * Quaternion.Euler(BoardLeanDeg, 0f, 0f);
        return Km24Template.Pivot(name, tub.transform, node.position + turn * new Vector3(shift.x, shift.y, -.002f), turn);
    }

    private static MeshRenderer LivePane(Transform node, Vector2 shift, Vector2 size, Rect window, Material page, int layer, Transform root, AeroPart tub)
    {
        Transform glass = Glass(node.name + "_" + window.xMin, node, shift, root, tub);
        glass.gameObject.layer = layer;
        MeshRenderer pane = Vx77Cockpit.Pane(glass, size, window);
        pane.sharedMaterial = page;
        return pane;
    }

    // Both hatches swing up and over to starboard on the pins beside their right-hand sills.
    private static void FitHatches(Aircraft aircraft, AeroPart tub, Dictionary<string, Transform> nodes)
    {
        Canopy[] old = aircraft.GetComponentsInChildren<Canopy>(true);
        AudioClip bang = old.Length > 0 ? old[0].ejectSound : null;
        foreach (Canopy canopy in old) Object.DestroyImmediate(canopy);
        aircraft.canopies = new[]
        {
            Hatch(aircraft.transform, tub, nodes, "Front", new Vector3(0f, .1229f, -.9924f), bang),
            Hatch(aircraft.transform, tub, nodes, "Rear", new Vector3(0f, .2081f, -.9781f), bang),
        };
    }

    private static Canopy Hatch(Transform root, AeroPart tub, Dictionary<string, Transform> nodes, string name, Vector3 pin, AudioClip bang)
    {
        Transform hatch = nodes["Hatch_" + name];
        // The game turns a hinge about its parent's right axis, so that axis runs along the pin: aft, for a positive turn to starboard.
        Transform basis = Km24Template.Pivot(hatch.name + "_Basis", tub.transform, hatch.position, root.rotation * Quaternion.FromToRotation(Vector3.right, pin));
        Transform hinge = Km24Template.Pivot(hatch.name + "_Hinge", basis, hatch.position, basis.rotation);
        hinge.localRotation = Quaternion.identity;
        hatch.SetParent(hinge, true);
        BoxCollider loose = basis.gameObject.AddComponent<BoxCollider>(); // what the blown hatch lands on
        loose.size = new Vector3(.8f, .5f, 1f);
        loose.center = new Vector3(0f, .25f, -.6f); // the basis's Z points outboard
        loose.enabled = false;

        Canopy canopy = basis.gameObject.AddComponent<Canopy>();
        canopy.attachedPart = tub;
        canopy.ejectionTransform = basis;
        canopy.ejectionCollider = loose;
        canopy.mass = 60f; // armoured glass
        canopy.ejectionForce = new Vector3(300f, 700f, 1200f);
        canopy.fireTime = .2f;
        canopy.openSpeed = 1f;
        canopy.glassDamageThreshold = 160f;
        canopy.glassDamageLimit = 80f;
        canopy.ejectSound = bang;
        canopy.canopyHinges = new[] { new Canopy.CanopyHinge { transform = hinge, hingeAngle = Km24Domain.HatchDeg } };
        canopy.glassRenderers = nodes["Glass_" + name + "_Hatch"].TryGetComponent(out Renderer glass) ? new[] { glass } : Array.Empty<Renderer>();
        return canopy;
    }

    private static void Pictures(Aircraft aircraft, AircraftParameters parameters)
    {
        Sprite icon = Km24Visuals.Picture(Km24Domain.MapIconAsset);
        if (icon != null)
        {
            aircraft.definition.friendlyIcon = aircraft.definition.hostileIcon = aircraft.definition.mapIcon = icon;
            aircraft.definition.mapOrient = true;
        }

        GameObject display = Object.Instantiate(parameters.StatusDisplay, aircraft.transform.parent);
        display.name = Km24Domain.JsonKey + "_StatusDisplay";
        StatusDisplay status = display.GetComponent<StatusDisplay>();
        Image back = status.aircraftBackground;
        foreach (PartStatusDisplay old in status.statusDisplays)
            if (old != null && old.partImage != null && old.partImage != back) Object.DestroyImmediate(old.partImage.gameObject);
        back.sprite = Km24Visuals.Picture(Km24Domain.AirframeDiagramAsset);
        back.type = Image.Type.Simple;
        back.preserveAspect = true;
        back.color = Color.white;
        status.statusDisplays = new List<PartStatusDisplay>();
        parameters.StatusDisplay = display;
    }
}

/// <summary>What only the KM-24 can tell its displays: rotor, torque, troop bay and gun.</summary>
internal sealed class Km24GlassFeed : MonoBehaviour, ICockpitGlassFeed
{
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Km24Systems systems;

    internal void Bind(Aircraft owner, Km24Systems source)
    {
        aircraft = owner;
        systems = source;
    }

    public void Feed(GlassData d)
    {
        if (aircraft == null || systems == null) return;
        Km24BayPage bay = d.Page<Km24BayPage>();
        bay.Left = systems.DoorOpen(0);
        bay.Right = systems.DoorOpen(1);
        bay.Squad = systems.Squad;

        float rotor = systems.RotorRatio, torque = systems.TorqueRatio;
        bool flying = d.Height > 3f, slow = rotor < Km24Domain.RotorLowRatio;
        d.Row("ROTOR", rotor * 100f, "%", 0, slow && flying ? GlassLevel.Warning : GlassLevel.None, rotor);
        d.Row("TORQUE", torque * 100f, "%", 0, torque > 1f ? GlassLevel.Caution : GlassLevel.None, torque);
        bool shut = bay.Left <= .02f && bay.Right <= .02f;
        d.Row("DOORS", shut ? "SHUT" : "OPEN", shut ? GlassLevel.Normal : GlassLevel.Caution);
        d.Row("SQUAD", bay.Squad, null);
        if (systems.GunRounds >= 0) d.Row("GUN", systems.GunRounds, null, 0, systems.GunRounds == 0 ? GlassLevel.Caution : GlassLevel.None);

        if (slow && flying) d.Alert(GlassLevel.Warning, "ROTOR LOW");
        if (torque > 1f) d.Alert(GlassLevel.Caution, "TORQUE");
        if (!shut) d.Alert(GlassLevel.Caution, "DOORS OPEN");
    }
}
