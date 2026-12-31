using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects.Immersion;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>What one spacecraft's cockpit has of its own.</summary>
internal sealed class SpaceshipCockpitSpec
{
    public string Key, MapIcon, Diagram, StoresPicture;
    public (string node, float right, Vector2 size, Rect window)[] Screens; // windows of the Revoker's page, as on the JF-45
    public float KitAt, HoodDeg;   // middle of the kit's display on the main glass, which shares it with the map; how far the hood opens
    public float[] Markers;        // shares of the stores picture's width, one per station
}

/// <summary>Cockpit of a spacecraft: the game's seat, pilot, display page and lamps in the model's own tub.</summary>
internal static class SpaceshipCockpit
{
    private static readonly (string, float, Vector2, Rect) Target = ("Screen_Target", 0f, new Vector2(.188f, .128f), new Rect(.778f, .003f, .181f, .283f));
    private static readonly (string, float, Vector2, Rect) Stores = ("Screen_Stores", 0f, new Vector2(.182f, .154f), new Rect(.434f, .001f, .148f, .290f));

    internal static readonly SpaceshipCockpitSpec Dagger = new()
    {
        Key = Sf92Domain.JsonKey, MapIcon = Sf92Domain.MapIconAsset, Diagram = Sf92Domain.AirframeDiagramAsset, StoresPicture = Sf92Domain.StoresProfileAsset,
        Screens = new[] { ("Screen_Main", .080f, new Vector2(.206f, .222f), new Rect(.336f, .295f, .328f, .705f)), Target, Stores },
        KitAt = -.105f, HoodDeg = Sf92Domain.CanopyDeg, Markers = new[] { -.085f, -.155f, .155f, -.155f, .155f },
    };
    internal static readonly SpaceshipCockpitSpec Lance = new()
    {
        Key = Ff12Domain.JsonKey, MapIcon = Ff12Domain.MapIconAsset, Diagram = Ff12Domain.AirframeDiagramAsset, StoresPicture = Ff12Domain.StoresProfileAsset,
        Screens = new[] { ("Screen_Main", .089f, new Vector2(.188f, .215f), new Rect(.345f, .295f, .310f, .705f)), Target, Stores },
        KitAt = -.093f, HoodDeg = 0f, Markers = new[] { 0f, .10f, .16f, .24f, .32f },
    };

    internal static void Fit(Aircraft aircraft, AircraftParameters parameters, AeroPart nose, Dictionary<string, Transform> nodes, Turbojet[] engines, SpaceshipCockpitSpec spec)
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
        Jf45Cockpit.SeatPilot(aircraft, nose, nodes, eye);
        aircraft.cockpitViewPoint = eye;
        MeshRenderer stock = (MeshRenderer)cockpit.tacScreenRender;
        TargetCam camera = aircraft.GetComponentInChildren<TargetCam>(true);
        bool shared = camera.targetScreenRenderer == stock;
        var glass = new Dictionary<string, Transform>(StringComparer.Ordinal);
        for (int i = 0; i < spec.Screens.Length; i++)
        {
            MeshRenderer screen = Jf45Cockpit.Pane(nodes[spec.Screens[i].node], spec.Screens[i].right, spec.Screens[i].size.x, spec.Screens[i].size.y, spec.Screens[i].window);
            screen.sharedMaterial = stock.sharedMaterial;
            if (i == 0) cockpit.tacScreenRender = screen;
            glass[spec.Screens[i].node] = screen.transform;
        }
        Transform left = new GameObject("Screen_Left") { layer = inside }.transform;
        left.SetParent(nodes["Screen_Main"], false);
        left.localPosition = new Vector3(spec.KitAt, 0f, 0f);
        glass["Screen_Left"] = left;
        CockpitGlass.Install(aircraft, nose, glass, spec.Key);
        if (shared) camera.targetScreenRenderer = cockpit.tacScreenRender;

        Transform stick = nodes["Stick"], motion = Fs76Template.Pivot("Stick_Motion",
            Fs76Template.Pivot("Stick_Frame", stick.parent, stick.position, root.rotation), stick.position, root.rotation);
        stick.SetParent(motion, true);
        cockpit.joysticks = new[] { new global::Cockpit.Joystick { transform = motion, range = 9f } };
        cockpit.throttles = Array.Empty<global::Cockpit.Throttle>(); // the ship's systems move it

        Jf45Cockpit.Lamps(aircraft, nodes);
        Jf45Cockpit.Lid(aircraft, nose, nodes, spec.HoodDeg);
        Jf45Cockpit.Flood(aircraft, cockpit, nose, nodes, inside, new Vector3(0f, .11f, .40f), new Vector3(0f, -1f, .25f), 1.5f);
        Jf45Cockpit.SplitViews(aircraft, nodes, inside, "Canopy");

        if (GameManager.IsHeadless) return;
        Jf45Cockpit.Pictures(aircraft, parameters, Jf45Visuals.Picture(spec.MapIcon), Jf45Visuals.Picture(spec.Diagram));
        Jf45Cockpit.StorePicture(aircraft, cockpit, Jf45Visuals.Picture(spec.StoresPicture), spec.Markers);
    }
}
