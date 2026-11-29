using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Skylark
{
    internal static class SkylarkCockpit
    {
        // Seated pilot body's helmet eye in the cockpit frame; the view point and eye-relative cockpit placements use it.
        // The seat, pilot and eye sit SeatAft further back than the pack places them, for knee room to the panel and stick.
        internal const float SeatAft = .06f;
        internal static readonly Vector3 EyePoint = new Vector3(0f, .667f, 1.239f - SeatAft);

        internal static void Refit(Aircraft aircraft, Dictionary<string, Transform> nodes)
        {
            Cockpit cockpit = aircraft.GetComponentInChildren<Cockpit>(true);
            UnitPart cockpitPart = nodes["Fuselage_Cockpit"].GetComponentInParent<UnitPart>(true);
            if (cockpit == null || cockpitPart == null || aircraft.pilots.Length == 0)
                throw new InvalidOperationException("Skylark requires the native cockpit, damage part and pilot.");
            aircraft.cockpit = cockpitPart;

            Vector3 aft = -aircraft.transform.forward * (SeatAft * SkylarkTemplate.Scale / 1.15f);
            var seatParts = new[] { "EjectionSeat", "Seat_Pedestal", "pilot", "pilot_R" }
                .Where(nodes.ContainsKey).Select(name => nodes[name]).ToList();
            foreach (Transform part in seatParts)
                if (!seatParts.Any(other => other != part && part.IsChildOf(other))) part.position += aft;

            Pilot pilot = aircraft.pilots[0];

            Pilot[] crew = nodes.ContainsKey("pilot_R") ? aircraft.pilots.Take(2).ToArray() : new[] { pilot };
            foreach (Pilot extra in aircraft.pilots.Skip(crew.Length)) extra.gameObject.SetActive(false);
            aircraft.pilots = crew;
            for (int seat = 0; seat < crew.Length; seat++)
            {
                Transform anchor = nodes[seat == 0 ? "pilot" : "pilot_R"];
                Pilot member = crew[seat];
                member.transform.SetParent(anchor, false);
                member.transform.SetPositionAndRotation(anchor.position, aircraft.transform.rotation);
                member.aircraft = aircraft;
                member.unitPart = cockpitPart;
                if (member.pilotCollider != null) member.pilotCollider.enabled = true;
                foreach (Renderer renderer in member.GetComponentsInChildren<Renderer>(true)) renderer.enabled = true;
            }
            aircraft.cockpitViewPoint = nodes["CamPoint"];
            aircraft.cockpitViewPoint.rotation = aircraft.transform.rotation;
            // The pack's CamPoint (y .6325) is 3.5 cm under the seated pilot body's helmet eye (y .667, .73 above the pelvis); using the
            // body's eye keeps the view, the over-nose line and the HUD framing the same with the pilot body on or off.
            aircraft.cockpitViewPoint.position = aircraft.transform.TransformPoint(EyePoint *(SkylarkTemplate.Scale / 1.15f));

            Renderer oldScreen = cockpit.tacScreenRender;
            Renderer screen = nodes["Tacscreen"].GetComponent<Renderer>();
            if (oldScreen == null || screen == null || oldScreen.sharedMaterial == null)
                throw new InvalidOperationException("Skylark tactical display is missing its native material binding.");
            int cockpitLayer = oldScreen.gameObject.layer;

            screen.sharedMaterial = oldScreen.sharedMaterial;
            cockpit.tacScreenRender = screen;
            cockpit.aircraft = aircraft;
            SkylarkStatusDisplay.RefitStores(aircraft, cockpit);
            SkylarkFlightStrip.Install(aircraft, cockpitPart, nodes["Tacscreen"]);

            // The stick node sits 5.35 cm above the boot (Stick_Base top, y -.021); pivoting there keeps the shaft foot in the boot.
            Transform stick = MotionPivot(nodes["Stick"], aircraft, "SkylarkStickMotion", -aircraft.transform.up * (.0535f * SkylarkTemplate.Scale / 1.15f));
            cockpit.joysticks = new[] { new Cockpit.Joystick { transform = stick, range = 12f } };
            Transform throttle = MotionPivot(nodes["Throttle"], aircraft, "SkylarkThrottleMotion", Vector3.zero);

            // Travel .16 starts .08 aft of the modelled pose; SkylarkCockpitDetails' quadrant housing covers the lever foot over it.
            throttle.parent.position -= aircraft.transform.forward * .08f;
            cockpit.throttles = new[] { new Cockpit.Throttle { transform = throttle, rotation = false, motion = true, range = .16f } };

            BindWarning(aircraft, nodes["MissileWarning_Lamp"].GetComponent<Renderer>());
            BindCanopy(aircraft, cockpitPart, nodes);
            BindLighting(cockpit, cockpitPart, nodes, cockpitLayer);
            SkylarkCockpitDetails.Install(aircraft, cockpitPart, nodes, cockpitLayer);

            var inside = nodes["Cockpit"].GetComponentsInChildren<Renderer>(true)
                .Where(r => !r.name.EndsWith("_LOD") && r.name != "Cockpit_Ext"
                    && r.name != "MissileWarning_Lamp" && !crew.Any(member => r.transform.IsChildOf(member.transform))).ToList();
            foreach (string name in new[] { "Canopy_Int", "Canopy_InternalView" })
                inside.Add(nodes[name].GetComponent<Renderer>());
            inside.AddRange(nodes["Canopy_Frame_Int"].GetComponentsInChildren<Renderer>(true).Where(r => !r.name.EndsWith("_LOD")));
            Renderer[] exterior = new[] { "Canopy", "Canopy_Frame", "Cockpit_Ext" }
                .Select(name => nodes[name].GetComponent<Renderer>()).ToArray();

            foreach (Renderer renderer in inside) renderer.gameObject.layer = cockpitLayer;
            screen.gameObject.layer = cockpitLayer;
            nodes["MissileWarning_Lamp"].gameObject.layer = cockpitLayer;
            foreach (Renderer renderer in exterior) renderer.gameObject.layer = cockpitPart.gameObject.layer;
            aircraft.cockpitRenderers = inside.Distinct().ToArray();
            aircraft.exteriorRenderers = exterior;
            aircraft.groundEquipment = Array.Empty<GameObject>();
            foreach (Renderer renderer in inside) renderer.enabled = false;
            foreach (Renderer renderer in exterior) renderer.enabled = true;
        }

        private static Transform MotionPivot(Transform visual, Aircraft aircraft, string name, Vector3 pivotOffset)
        {
            Transform offset = new GameObject(name + "Offset").transform;
            offset.SetParent(visual.parent, false);
            offset.SetPositionAndRotation(visual.position + pivotOffset, aircraft.transform.rotation);
            Transform motion = new GameObject(name).transform;
            motion.SetParent(offset, false);

            visual.SetParent(motion, true);
            return motion;
        }

        private static void BindWarning(Aircraft aircraft, Renderer lamp)
        {
            if (lamp == null) throw new InvalidOperationException("Skylark requires a separate missile-warning lens.");
            CockpitWarningLights[] warnings = aircraft.GetComponentsInChildren<CockpitWarningLights>(true);
            CockpitWarningLights warning = warnings.Length > 0 ? warnings[0] : lamp.gameObject.AddComponent<CockpitWarningLights>();
            foreach (CockpitWarningLights extra in warnings.Skip(1)) Object.DestroyImmediate(extra);
            warning.aircraft = aircraft;
            warning.lightRenderers = new[] { lamp };
            lamp.enabled = false;
        }

        private static void BindCanopy(Aircraft aircraft, UnitPart cockpitPart, Dictionary<string, Transform> nodes)
        {
            Canopy[] donors = aircraft.GetComponentsInChildren<Canopy>(true);
            Canopy canopy = (aircraft.canopies ?? Array.Empty<Canopy>())
                .FirstOrDefault(c => c != null);
            if (canopy == null) canopy = donors.FirstOrDefault();
            if (canopy == null || !(cockpitPart is AeroPart part))
                throw new InvalidOperationException("Skylark requires the native canopy ejection system.");
            foreach (Canopy extra in donors.Where(c => c != canopy)) Object.DestroyImmediate(extra);
            Transform glass = nodes["Canopy"];
            glass.gameObject.layer = canopy.gameObject.layer;
            Transform hinge = MotionPivot(nodes["CanopyMount"], aircraft, "SkylarkCanopyHinge", Vector3.zero);

            canopy.transform.SetParent(glass, false);
            canopy.transform.localPosition = Vector3.zero;
            canopy.transform.rotation = aircraft.transform.rotation;
            foreach (Renderer hidden in canopy.GetComponentsInChildren<Renderer>(true)) hidden.enabled = false;
            canopy.ejectionTransform = glass;
            Vector3 launchForce = canopy.ejectionForce;
            canopy.ejectionForce = glass.InverseTransformDirection(aircraft.transform.TransformDirection(launchForce));
            canopy.attachedPart = part;
            Renderer[] shell = new[] { "Canopy", "Canopy_Frame", "Canopy_Int", "Canopy_Frame_Int" }
                .Select(name => nodes[name].GetComponent<Renderer>()).ToArray();
            Bounds bounds = SkylarkTemplate.LocalBounds(glass, shell);
            BoxCollider collider = glass.gameObject.AddComponent<BoxCollider>();
            collider.center = bounds.center;
            collider.size = bounds.size;
            collider.enabled = false;
            canopy.ejectionCollider = collider;
            canopy.canopyHinges = new[] { new Canopy.CanopyHinge { transform = hinge, hingeAngle = 55f } };

            canopy.glassRenderers = shell.Where(r => r.sharedMaterial != null
                && r.sharedMaterial.HasProperty("_Cracked_Amount")).ToArray();
            aircraft.canopies = new[] { canopy };
        }

        private static void BindLighting(Cockpit cockpit, UnitPart cockpitPart, Dictionary<string, Transform> nodes, int cockpitLayer)
        {
            Transform[] anchors = nodes.Where(pair => pair.Key.StartsWith("CockpitLighting_"))
                .OrderBy(pair => pair.Key).Select(pair => pair.Value).ToArray();
            int next = 0;
            foreach (BuildingLights lighting in cockpit.GetComponentsInChildren<BuildingLights>(true))
            {
                lighting.renderers = Array.Empty<Renderer>();
                lighting.dependentParts = new[] { cockpitPart };
                foreach (Light light in lighting.lights ?? Array.Empty<Light>())
                {
                    if (light == null || anchors.Length == 0) continue;
                    light.transform.SetParent(anchors[next++ % anchors.Length], false);
                    light.transform.localPosition = Vector3.zero;
                    light.type = LightType.Point;
                    light.range = .8f;
                    light.color = new Color(.71f, .83f, .92f);
                    light.intensity *= .55f;

                    light.cullingMask = 1 << cockpitLayer;
                }
            }
        }
    }
}
