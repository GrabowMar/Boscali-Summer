using System;
using System.Collections.Generic;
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

/// <summary>Cockpits of the KM-24: the game's two crew in the model's own seats, its tactical page on the pilot's board, a live machine page,
/// the missile lamp and the two hatches.</summary>
internal static class Km24Cockpit
{
    // The Chicane's tactical page: windows of its picture that hold one panel each.
    private static readonly Rect MainPage = new Rect(0f, .252f, .75f, .748f), LeftPage = new Rect(.766f, .436f, .215f, .559f), RightPage = new Rect(.802f, .009f, .143f, .425f);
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

        int inside = cockpit.tacScreenRender.gameObject.layer;
        Material page = cockpit.tacScreenRender.sharedMaterial;
        MeshRenderer map = LivePane(nodes["Tacscreen"], Vector2.zero, new Vector2(.330f, .160f), MainPage, page, inside, root, tub);
        LivePane(nodes["SysDisplay_Flight"], new Vector2(-.05f, 0f), new Vector2(.100f, .155f), LeftPage, page, inside, root, tub);
        LivePane(nodes["SysDisplay_Flight"], new Vector2(.05f, 0f), new Vector2(.100f, .155f), RightPage, page, inside, root, tub);
        cockpit.tacScreenRender = map;
        aircraft.GetComponentInChildren<TargetCam>(true).targetScreenRenderer = map;
        nodes["SysDisplay_Systems"].gameObject.AddComponent<Km24MachinePage>().Bind(aircraft, systems,
            Glass("MachinePage", nodes["SysDisplay_Systems"], Vector2.zero, root, tub));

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

/// <summary>The pilot's machine page on the right display, written four times a second.</summary>
// shortcut: plain text; replace it with the shared display kit of all cockpits once that exists (screen list: PARTS.md of the design).
internal sealed class Km24MachinePage : MonoBehaviour
{
    private static readonly Color Ink = new Color(.78f, .90f, .84f), Good = new Color(.36f, .85f, .50f), Look = new Color(.96f, .68f, .22f);

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Km24Systems systems;
    [SerializeField] private TextMeshPro[] rows, boxes;
    private readonly int[] shown = { -1, -1, -1, -1, -1, -1, -1, -1 };
    private float next;

    internal void Bind(Aircraft owner, Km24Systems source, Transform glass)
    {
        aircraft = owner;
        systems = source;
        // Millimetres on a page of 200 by 155, from its middle.
        string[] names = { "ROTOR %", "TORQUE %", "ENGINE 1 %", "ENGINE 2 %", "FUEL KG" };
        rows = new TextMeshPro[names.Length];
        for (int i = 0; i < rows.Length; i++)
        {
            float y = 60f - i * 19f;
            Text(glass, "Name" + i, -36f, y, 116f, 14f, TextAlignmentOptions.Left).text = names[i];
            rows[i] = Text(glass, "Row" + i, 58f, y, 66f, 14f, TextAlignmentOptions.Right);
        }
        string[] below = { "DOORS", "GEAR", "SQUAD" };
        boxes = new TextMeshPro[below.Length];
        for (int i = 0; i < boxes.Length; i++)
        {
            float x = (i - 1) * 64f;
            Text(glass, "Head" + i, x, -42f, 60f, 12f, TextAlignmentOptions.Center).text = below[i];
            boxes[i] = Text(glass, "Box" + i, x, -58f, 60f, 14f, TextAlignmentOptions.Center);
        }
    }

    private static TextMeshPro Text(Transform glass, string name, float x, float y, float width, float height, TextAlignmentOptions align)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshPro)) { layer = glass.gameObject.layer };
        TextMeshPro text = go.GetComponent<TextMeshPro>();
        text.rectTransform.SetParent(glass, false);
        text.rectTransform.SetLocalPositionAndRotation(new Vector3(x, y, 0f) * .001f, Quaternion.identity);
        text.rectTransform.localScale = Vector3.one * .001f; // millimetres
        text.rectTransform.sizeDelta = new Vector2(width, height);
        TMP_FontAsset face = AvType.Face(AvFace.MonoStrong);
        if (face != null) text.font = face;
        text.fontSize = 12f;
        text.enableAutoSizing = false;
        text.color = Ink;
        text.isOrthographic = true;
        text.alignment = align;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.text = string.Empty;
        text.renderer.shadowCastingMode = ShadowCastingMode.Off;
        return text;
    }

    private void Update()
    {
        if (Time.time < next || aircraft == null || systems == null) return;
        next = Time.time + .25f;
        bool on = aircraft.Ignition;
        Row(0, on ? Mathf.RoundToInt(systems.RotorRatio * 100f) : 0, 0);
        Row(1, Mathf.RoundToInt(systems.TorqueRatio * 100f), 0);
        Row(2, Mathf.RoundToInt(systems.EngineRatio(0) * 100f), on ? 40 : 0);
        Row(3, Mathf.RoundToInt(systems.EngineRatio(1) * 100f), on ? 40 : 0);
        Row(4, Mathf.RoundToInt(aircraft.GetFuelLevel() * Km24Domain.FuelInternalKg / 5f) * 5, 220);
        bool shut = systems.DoorsShut;
        Box(0, shut ? 0 : 1, shut ? "SHUT" : "OPEN", shut ? Good : Look);
        LandingGear.GearState gear = aircraft.gearState;
        bool down = gear == LandingGear.GearState.LockedExtended, up = gear == LandingGear.GearState.LockedRetracted;
        Box(1, down ? 0 : up ? 1 : 2, down ? "DOWN" : up ? "UP" : "MOVES", down || up ? Good : Look);
        int squad = systems.Squad;
        if (shown[7] != squad) Box(2, squad, squad > 0 ? squad.ToString() : "OUT", squad > 0 ? Good : Ink);
    }

    // `low`: from here down the figure turns amber.
    private void Row(int index, int value, int low)
    {
        if (shown[index] == value) return;
        shown[index] = value;
        rows[index].text = value.ToString();
        rows[index].color = value <= low && low > 0 ? Look : Ink;
    }

    private void Box(int index, int state, string word, Color colour)
    {
        if (shown[5 + index] == state) return;
        shown[5 + index] = state;
        boxes[index].text = word;
        boxes[index].color = colour;
    }
}
