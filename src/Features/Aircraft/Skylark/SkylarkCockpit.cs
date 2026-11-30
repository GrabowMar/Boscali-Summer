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
            RefitDash(aircraft, nodes);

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
            Upright(nodes["Stick"], aircraft.transform);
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

        // The pack's dash is one mesh. Its display housing (every piece inside PanelBox) rises PanelLift with the screen and warning
        // lamp, the glareshield hood above it is capped just over the raised screen tops instead of standing as a thick band over
        // them, and the HUD combiner frame on the hood (pieces wholly above HudFloor on the centreline) is dropped. Cockpit frame.
        private const float PanelLift = .035f, HoodCap = .462f, HoodFrom = 1.88f, HudFloor = .46f, HudHalfWidth = .13f;
        private static readonly Bounds PanelBox = new Bounds(new Vector3(0f, .295f, 1.905f), new Vector3(1.1f, .29f, .41f));

        private static void RefitDash(Aircraft aircraft, Dictionary<string, Transform> nodes)
        {
            if (!nodes.TryGetValue("Cockpit_Interior", out Transform dash) || !dash.TryGetComponent(out MeshFilter filter)) return;
            Mesh source = filter.sharedMesh;
            if (source == null || !source.isReadable) return;
            float size = SkylarkTemplate.Scale / 1.15f;
            Matrix4x4 toCockpit = aircraft.transform.worldToLocalMatrix * dash.localToWorldMatrix, fromCockpit = toCockpit.inverse;
            Vector3[] vertices = source.vertices;
            Vector3[] local = vertices.Select(v => toCockpit.MultiplyPoint3x4(v) / size).ToArray();

            // Pieces: vertices joined by triangles, with UV-seam duplicates welded by position.
            int[] piece = Enumerable.Range(0, vertices.Length).ToArray();
            int Find(int i) { while (piece[i] != i) i = piece[i] = piece[piece[i]]; return i; }
            void Join(int a, int b) { a = Find(a); b = Find(b); if (a != b) piece[a] = b; }
            var welded = new Dictionary<Vector3Int, int>();
            for (int i = 0; i < local.Length; i++)
            {
                Vector3Int key = Vector3Int.RoundToInt(local[i] * 10000f);
                if (welded.TryGetValue(key, out int other)) Join(i, other); else welded[key] = i;
            }
            int[][] triangles = Enumerable.Range(0, source.subMeshCount).Select(source.GetTriangles).ToArray();
            foreach (int[] list in triangles)
                for (int t = 0; t < list.Length; t += 3) { Join(list[t], list[t + 1]); Join(list[t + 1], list[t + 2]); }
            var extent = new Dictionary<int, Bounds>();
            for (int i = 0; i < local.Length; i++)
            {
                int root = Find(i);
                if (extent.TryGetValue(root, out Bounds b)) { b.Encapsulate(local[i]); extent[root] = b; }
                else extent[root] = new Bounds(local[i], Vector3.zero);
            }
            bool Panel(Bounds b) => PanelBox.Contains(b.min) && PanelBox.Contains(b.max);
            bool Hud(Bounds b) => b.min.y > HudFloor && b.min.x > -HudHalfWidth && b.max.x < HudHalfWidth;

            for (int i = 0; i < local.Length; i++)
            {
                Bounds b = extent[Find(i)];
                Vector3 p = local[i];
                if (Panel(b)) p.y += PanelLift;
                else if (!Hud(b) && p.y > HoodCap && p.z > HoodFrom && Mathf.Abs(p.x) < .5f) p.y = HoodCap;
                else continue;
                vertices[i] = fromCockpit.MultiplyPoint3x4(p * size);
            }
            Mesh mesh = Object.Instantiate(source);
            mesh.name = source.name + "_Refit";
            mesh.vertices = vertices;
            for (int s = 0; s < triangles.Length; s++)
            {
                var kept = new List<int>(triangles[s].Length);
                for (int t = 0; t < triangles[s].Length; t += 3)
                    if (!Hud(extent[Find(triangles[s][t])])) kept.AddRange(new[] { triangles[s][t], triangles[s][t + 1], triangles[s][t + 2] });
                mesh.SetTriangles(kept, s);
            }
            mesh.RecalculateBounds();
            filter.sharedMesh = mesh;
            Transform[] riders = new[] { "Tacscreen", "MissileWarning", "MissileWarning_Lamp" }.Where(nodes.ContainsKey).Select(n => nodes[n]).ToArray();
            foreach (Transform rider in riders)
                if (!riders.Any(other => other != rider && rider.IsChildOf(other))) rider.position += aircraft.transform.up * (PanelLift * size);
        }

        // The pack's stick is authored Z-up under a turned transform, while the pilot body's grip finder (like the game's own sticks)
        // reads a Y-up handle from the mesh transform; bake the turn and scale into an upright copy on an aircraft-aligned transform.
        private static void Upright(Transform visual, Transform aircraft)
        {
            if (visual.childCount > 0 || !visual.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null || !filter.sharedMesh.isReadable) return;
            Matrix4x4 bake = Matrix4x4.TRS(Vector3.zero, Quaternion.Inverse(aircraft.rotation) * visual.rotation, visual.lossyScale);
            Matrix4x4 normals = bake.inverse.transpose;
            Mesh mesh = Object.Instantiate(filter.sharedMesh);
            mesh.name = "BS_Skylark_StickUpright";
            mesh.vertices = mesh.vertices.Select(v => bake.MultiplyPoint3x4(v)).ToArray();
            mesh.normals = mesh.normals.Select(n => normals.MultiplyVector(n).normalized).ToArray();
            mesh.tangents = mesh.tangents.Select(t => { Vector3 d = bake.MultiplyVector(t).normalized; return new Vector4(d.x, d.y, d.z, t.w); }).ToArray();
            if (bake.determinant < 0f)
                for (int s = 0; s < mesh.subMeshCount; s++) mesh.SetTriangles(mesh.GetTriangles(s).Reverse().ToArray(), s);
            mesh.RecalculateBounds();
            filter.sharedMesh = mesh;
            visual.rotation = aircraft.rotation;
            visual.localScale = Vector3.one;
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
