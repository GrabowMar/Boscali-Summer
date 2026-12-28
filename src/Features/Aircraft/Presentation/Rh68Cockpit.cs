using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Immersion;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using NuclearOption.PhysicalHUD;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

using Cockpit = global::Cockpit;

/// <summary>
/// The RH-68's glazed cabin: two crew side by side who can be seen from outside, a set of controls for each, four screens in one bow.
/// Everything in it is drawn like the rest of the aircraft; only the glass changes between the view from inside and from outside.
/// </summary>
internal static class Rh68Cockpit
{
    private const float StickRangeDeg = 14f, CollectiveRangeDeg = 22f;

    internal static void Refit(Aircraft aircraft, AircraftParameters parameters, Dictionary<string, Transform> nodes)
    {
        Cockpit cockpit = aircraft.GetComponentInChildren<Cockpit>(true);
        AeroPart cabin = nodes["Cockpit"].GetComponentInParent<AeroPart>(true);
        if (cockpit == null || cabin == null || aircraft.pilots == null || aircraft.pilots.Length == 0 || cockpit.tacScreenRender == null)
            throw new InvalidOperationException("RH-68 donor has no cockpit, pilot or tactical screen.");
        aircraft.cockpit = cabin;
        cockpit.aircraft = aircraft;

        SeatCrew(aircraft, cabin, nodes);
        nodes["CamPoint"].rotation = nodes["CamPoint_2"].rotation = aircraft.transform.rotation;
        aircraft.cockpitViewPoint = nodes["CamPoint"];

        Renderer screen = nodes["Tacscreen"].GetComponent<Renderer>();
        int inside = cockpit.tacScreenRender.gameObject.layer;
        screen.sharedMaterial = cockpit.tacScreenRender.sharedMaterial;
        cockpit.tacScreenRender = screen;
        foreach (string name in new[] { "Tacscreen", "CenterSysDisplay", "SysDisplay_Flight", "SysDisplay_Weapons" })
            nodes[name].gameObject.layer = inside;

        BindControls(aircraft, cockpit, nodes);
        AircraftCockpitUiKit.BindWarning(aircraft, AircraftCockpitUiKit.FindRenderer(nodes, "MissileWarning_Lamp"), terrainSinkName: "Rh68TerrainWarnSink");
        Renderer glass = nodes["Canopy"].GetComponent<Renderer>(), glassInside = nodes["Canopy_Int"].GetComponent<Renderer>();
        BindCanopy(aircraft, cabin, nodes["Canopy"], glass, glassInside);
        glassInside.enabled = false;
        aircraft.cockpitRenderers = new[] { glassInside };
        aircraft.exteriorRenderers = new[] { glass };

        LightCabin(aircraft, cockpit, cabin, nodes);
        Rh68Synoptics.Install(aircraft, cabin, nodes);
        Rh68TacScreen.Install(aircraft, cockpit);
        FitHud(aircraft, parameters);
        StatusDisplay status = AircraftCockpitUiKit.RefitMapAndStatusDisplay(aircraft, parameters, Rh68Pictures.MapIcon, Rh68Pictures.StoresProfile, "BS_RH68_StatusDisplay");
        if (status != null)
        {
            HideDonorText(status.gameObject);
            // Its lamps for the donor's propellers would look for parts that are gone; ours report on the displays.
            if (status.failureIndicators != null)
                foreach (GameObject lamp in status.failureIndicators.FindAll(l => l == null || l.name.IndexOf("FAN", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    status.failureIndicators.Remove(lamp);
                    if (lamp != null) lamp.SetActive(false);
                }
        }
    }

    private static void SeatCrew(Aircraft aircraft, AeroPart cabin, Dictionary<string, Transform> nodes)
    {
        Pilot pilot = aircraft.pilots[0];
        Pilot gunner = aircraft.pilots.Length > 1 ? aircraft.pilots[1] : null;
        if (gunner == null)
        {
            gunner = Object.Instantiate(pilot, pilot.transform.parent, false);
            gunner.name = "pilot_gunner";
        }
        for (int i = 2; i < aircraft.pilots.Length; i++)
            if (aircraft.pilots[i] != null) aircraft.pilots[i].gameObject.SetActive(false);
        aircraft.pilots = new[] { pilot, gunner };
        // The two seat nodes stand where a crew member's origin has to be for the eyes to meet CamPoint and the boots to stay in the belly.
        foreach ((Pilot member, string seat) in new[] { (pilot, "pilot"), (gunner, "copilot") })
        {
            member.transform.SetParent(nodes[seat], false);
            member.transform.localScale = Vector3.one;
            member.transform.SetPositionAndRotation(nodes[seat].position, aircraft.transform.rotation);
            member.aircraft = aircraft;
            member.unitPart = cabin;
            if (member.pilotCollider != null) member.pilotCollider.enabled = true;
            foreach (Renderer r in member.GetComponentsInChildren<Renderer>(true))
                r.enabled = r.name.IndexOf("seat", StringComparison.OrdinalIgnoreCase) < 0; // the model has its own two seats
        }
    }

    private static void BindControls(Aircraft aircraft, Cockpit cockpit, Dictionary<string, Transform> nodes)
    {
        Transform[] sticks = { nodes["Stick"], nodes["Stick_2"] }, levers = { nodes["Throttle"], nodes["Throttle_2"] };
        string[] eyes = { "CamPoint", "CamPoint_2" };
        cockpit.joysticks = new Cockpit.Joystick[2];
        cockpit.throttles = new Cockpit.Throttle[2];
        for (int i = 0; i < 2; i++)
        {
            var seat = nodes[eyes[i]].gameObject.AddComponent<CockpitSeatControls>();
            seat.occupant = aircraft.pilots[i];
            seat.stick = sticks[i];
            seat.throttle = levers[i];
            seat.stickOnRight = seat.centreStick = true;
            seat.stickPalm = Grip(sticks[i], aircraft.transform, false);
            seat.throttlePalm = Grip(levers[i], aircraft.transform, true);
            seat.cabinControls = new[] { sticks[i].GetComponent<MeshRenderer>(), levers[i].GetComponent<MeshRenderer>() };

            Transform stick = AircraftCockpitUiKit.MotionPivot(sticks[i], aircraft, "Rh68Stick_" + i, Vector3.zero);
            Transform lever = AircraftCockpitUiKit.MotionPivot(levers[i], aircraft, "Rh68Collective_" + i, Vector3.zero);
            cockpit.joysticks[i] = new Cockpit.Joystick { transform = stick, range = StickRangeDeg };
            cockpit.throttles[i] = new Cockpit.Throttle { transform = lever, rotation = true, motion = false, range = CollectiveRangeDeg };
        }
    }

    // Where a palm holds a lever: just under its top, in the middle or at its front end, in the lever's own space.
    private static Vector3 Grip(Transform lever, Transform craft, bool atFrontEnd)
    {
        Bounds own = lever.GetComponent<MeshFilter>().sharedMesh.bounds, held = default;
        for (int i = 0; i < 8; i++)
        {
            Vector3 corner = own.center + Vector3.Scale(own.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1));
            corner = craft.InverseTransformPoint(lever.TransformPoint(corner));
            if (i == 0) held = new Bounds(corner, Vector3.zero);
            else held.Encapsulate(corner);
        }
        return lever.InverseTransformPoint(craft.TransformPoint(new Vector3(held.center.x, held.max.y - .07f, atFrontEnd ? held.max.z - .07f : held.center.z)));
    }

    private static void BindCanopy(Aircraft aircraft, AeroPart cabin, Transform shell, Renderer glass, Renderer glassInside)
    {
        Canopy[] donors = aircraft.GetComponentsInChildren<Canopy>(true);
        if (donors.Length == 0) throw new InvalidOperationException("RH-68 donor has no canopy to blow off.");
        for (int i = 1; i < donors.Length; i++) Object.DestroyImmediate(donors[i]);
        Canopy canopy = donors[0];
        foreach (Renderer old in canopy.GetComponentsInChildren<Renderer>(true)) old.enabled = false;
        glassInside.transform.SetParent(shell, true);
        canopy.transform.SetParent(shell, false);
        canopy.transform.localPosition = Vector3.zero;
        canopy.transform.rotation = aircraft.transform.rotation;
        canopy.ejectionTransform = shell;
        canopy.ejectionForce = shell.InverseTransformDirection(aircraft.transform.TransformDirection(canopy.ejectionForce));
        canopy.attachedPart = cabin;
        canopy.canopyHinges = Array.Empty<Canopy.CanopyHinge>();
        canopy.glassRenderers = new[] { glass, glassInside };
        Bounds size = Rh68Template.ComputeLocalBounds(shell, new[] { glass });
        BoxCollider box = shell.gameObject.AddComponent<BoxCollider>();
        box.center = size.center;
        box.size = size.size;
        box.enabled = false;
        canopy.ejectionCollider = box;
        aircraft.canopies = new[] { canopy };
    }

    private static void LightCabin(Aircraft aircraft, Cockpit cockpit, AeroPart cabin, Dictionary<string, Transform> nodes)
    {
        foreach (BuildingLights old in cockpit.GetComponentsInChildren<BuildingLights>(true))
        {
            foreach (Light lamp in old.lights ?? Array.Empty<Light>())
                if (lamp != null) lamp.enabled = false;
            old.renderers = Array.Empty<Renderer>();
            old.lights = Array.Empty<Light>();
        }
        var lamps = new Light[2];
        for (int i = 0; i < 2; i++)
        {
            Transform eye = nodes[i == 0 ? "CamPoint" : "CamPoint_2"];
            var host = new GameObject("Rh68CabinLight_" + i) { layer = cabin.gameObject.layer };
            host.transform.SetParent(cabin.transform, false);
            host.transform.position = eye.position + aircraft.transform.TransformDirection(new Vector3(0f, .10f, .20f));
            Light lamp = lamps[i] = host.AddComponent<Light>();
            lamp.type = LightType.Point;
            lamp.shadows = LightShadows.None;
            lamp.range = 1.5f;
            lamp.color = new Color(.84f, .93f, 1f);
            lamp.intensity = .45f;
            lamp.enabled = false;
        }
        cockpit.gameObject.AddComponent<Ch56CockpitLighting>().Bind(aircraft, cabin, lamps, new[] { .45f, .45f });
    }

    // The donor's own gauge for the propellers fits. Its warning of the vortex ring looks for two rotors by name and divides by none.
    private static void FitHud(Aircraft aircraft, AircraftParameters parameters)
    {
        if (parameters.HUDExtras != null)
        {
            GameObject extras = Object.Instantiate(parameters.HUDExtras, aircraft.transform.parent);
            extras.name = "BS_RH68_HUDExtras";
            foreach (VRSWarning warning in extras.GetComponentsInChildren<VRSWarning>(true)) Object.DestroyImmediate(warning.gameObject);
            HideDonorText(extras);
            parameters.HUDExtras = extras;
        }
        if (parameters.physicalHUDExtras == null) return;
        GameObject solid = Object.Instantiate(parameters.physicalHUDExtras, aircraft.transform.parent);
        solid.name = "BS_RH68_PhysicalHUDExtras";
        HideDonorText(solid);
        parameters.physicalHUDExtras = solid;
    }

    internal static void HideDonorText(GameObject page)
    {
        foreach (TMP_Text text in page.GetComponentsInChildren<TMP_Text>(true))
            if (IsDonorText(text.text)) text.gameObject.SetActive(false);
        foreach (Text text in page.GetComponentsInChildren<Text>(true))
            if (IsDonorText(text.text)) text.gameObject.SetActive(false);
    }

    private static bool IsDonorText(string text) =>
        text != null && Array.Exists(new[] { "UH-90", "IBIS", "EH60", "FAN FAIL" }, n => text.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0);
}

/// <summary>Puts the RH-68's own stations on the donor's tactical page once the game has made it. The prefab of the page is never touched.</summary>
internal sealed class Rh68TacScreen : MonoBehaviour
{
    // On the drawing of the aircraft from above, by station: gun, cells, four tubes, two pylons
    private static readonly Vector2[] Places =
    {
        new Vector2(0f, 50f), new Vector2(0f, 38f), new Vector2(-25.5f, 5f), new Vector2(25.5f, 5f),
        new Vector2(-25.5f, -5f), new Vector2(25.5f, -5f), new Vector2(-15f, -6f), new Vector2(15f, -6f),
    };

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Cockpit cockpit;
    private TacScreen bound;

    internal static void Install(Aircraft aircraft, Cockpit cockpit)
    {
        if (GameManager.IsHeadless) return;
        Rh68TacScreen own = cockpit.gameObject.AddComponent<Rh68TacScreen>();
        own.aircraft = aircraft;
        own.cockpit = cockpit;
        AircraftCockpitUiKit.NumberStations(aircraft.weaponManager.hardpointSets, Rh68Specs.Stations);
    }

    private void Awake()
    {
        if (aircraft != null) aircraft.onInitialize += Bind;
    }

    private void OnDestroy()
    {
        if (aircraft != null) aircraft.onInitialize -= Bind;
    }

    private void LateUpdate()
    {
        if (bound == null) Bind();
    }

    private void Bind()
    {
        TacScreen page = cockpit != null ? cockpit.GetComponentInChildren<TacScreen>(true) : null;
        if (page == null || page == bound) return;
        bound = page;
        Rh68Cockpit.HideDonorText(page.gameObject);
        PylonIndicator stations = page.GetComponentInChildren<PylonIndicator>(true);
        if (stations == null || stations.pylonElementSets == null) return;
        Image drawing = stations.GetComponent<Image>();
        if (drawing != null && Rh68Pictures.StoresProfile != null)
        {
            drawing.sprite = Rh68Pictures.StoresProfile;
            drawing.color = Color.white;
            drawing.preserveAspect = true;
        }
        AircraftCockpitUiKit.RefitPylonPositions(stations, drawing, Rh68Specs.Stations, Places, new Vector2(8.5f, 7.5f), Places[1], "Rh68Station");
    }
}

/// <summary>Hands the RH-68's own values to its displays (<see cref="CockpitGlass"/>, pages in Domain/Rh68Glass.cs).</summary>
internal sealed class Rh68Synoptics : MonoBehaviour, ICockpitGlassFeed
{
    [SerializeField] private Aircraft aircraft;
    private Rh68Propulsion drive;
    private Rh68NoseCells stores;
    private Rh68StealthSystems stealth;
    private Rh68Damage damage;

    internal static void Install(Aircraft aircraft, UnitPart cabin, Dictionary<string, Transform> nodes)
    {
        aircraft.gameObject.AddComponent<Rh68Synoptics>().aircraft = aircraft;
        CockpitGlass.Install(aircraft, cabin, nodes, Rh68Glass.Spec.Key);
    }

    private void Start()
    {
        drive = GetComponent<Rh68Propulsion>();
        stores = GetComponent<Rh68NoseCells>();
        stealth = GetComponent<Rh68StealthSystems>();
        damage = GetComponent<Rh68Damage>();
    }

    public void Feed(GlassData d)
    {
        if (drive == null || stores == null || stealth == null || damage == null) return;
        bool flying = aircraft.Ignition;

        Rh68DrivePage gearbox = d.Page<Rh68DrivePage>();
        gearbox.Rotor = drive.RotorRatio;
        gearbox.Left = drive.Engine(0);
        gearbox.Right = drive.Engine(1);
        gearbox.PushLeft = drive.Push(true);
        gearbox.PushRight = drive.Push(false);
        gearbox.Push = drive.Asked;
        gearbox.LostLeft = drive.Lost(true);
        gearbox.LostRight = drive.Lost(false);
        if (gearbox.LostLeft) d.Alert(GlassLevel.Warning, "LEFT PROPELLER LOST");
        if (gearbox.LostRight) d.Alert(GlassLevel.Warning, "RIGHT PROPELLER LOST");
        if (flying && !aircraft.IsLanded() && gearbox.Rotor < .88f) d.Alert(GlassLevel.Warning, "ROTOR SLOW");
        d.Row("ROTOR", gearbox.Rotor * 100f, "%", 0, gearbox.Rotor < .88f ? GlassLevel.Warning : GlassLevel.None, Mathf.Min(1f, gearbox.Rotor));

        Rh68RaidPage raid = d.Page<Rh68RaidPage>();
        raid.Cells = stores.Cells;
        raid.Rounds = stores.Rounds;
        raid.Pylons = stores.Hung;
        raid.HasTubes = stores.HasTubes;
        for (int i = 0; i < 4; i++) raid.Tubes[i] = stores.Tubes[i];
        raid.GunHurt = damage.NoseLost;
        raid.Lids = stores.Open01;
        if (raid.GunHurt) d.Alert(GlassLevel.Warning, "GUN OUT");

        Rh68HidePage hide = d.Page<Rh68HidePage>();
        hide.RadarSize = stealth.LiveRcs;
        hide.Emission = GlassNames.Kept(Rh68StealthSystems.EmconLabel(stealth.EmconMode));
        hide.Silent = stealth.EmconMode == Rh68EmconMode.EmconSilent;
        hide.Heat = flying ? Mathf.Lerp(.35f, 1f, d.Throttle) : 0f;
        hide.Jammer = stealth.DircmCharge;
        hide.JammerState = stealth.DircmLasing ? "FIRING" : stealth.DircmOverheated ? "COOLING" : "READY";
        hide.JammerLevel = stealth.DircmLasing ? GlassLevel.Warning : stealth.DircmOverheated ? GlassLevel.Caution : GlassLevel.Normal;
        hide.Broken = stealth.IrMissilesDefeated;
        hide.Drones = stealth.CcaLink ? stealth.CcaLinkedDrones : -1;
        hide.Nap = stealth.TfrNoe;
    }
}

internal static class Rh68Pictures
{
    private static Sprite icon, profile;

    internal static Sprite MapIcon => Load(ref icon, "BoscaliSummer.RH68Sparrowhawk.MapIcon");
    internal static Sprite StoresProfile => Load(ref profile, "BoscaliSummer.RH68Sparrowhawk.StoresProfile");

    internal static void Release() => icon = profile = null;

    private static Sprite Load(ref Sprite kept, string asset)
    {
        if (kept != null) return kept;
        kept = AssetStore.Sprite(asset, 100f, 1024 * 1024);
        if (kept != null) kept.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return kept;
    }
}
