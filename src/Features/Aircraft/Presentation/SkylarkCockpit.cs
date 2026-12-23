using System.Collections.Generic;
using System;
using System.Globalization;
using UnityEngine.Rendering;
using UnityEngine.UI;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Airframes;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using TMPro;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

using Cockpit = global::Cockpit;

internal static class SkylarkCockpit
{
    // Seated pilot body's helmet eye in the cockpit frame; the view point and eye-relative cockpit placements use it.
    // The seat, pilot and eye sit SeatAft further back than the pack places them, for knee room to the panel and stick.
    internal const float SeatAft = .06f;
    internal static readonly Vector3 EyePoint = new Vector3(0f, .667f, 1.239f - SeatAft);
    internal static readonly Vector3 CanopyPivot = new Vector3(0f, .897f, .552f);

    internal static void Refit(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        Cockpit cockpit = aircraft.GetComponentInChildren<Cockpit>(true);
        UnitPart cockpitPart = nodes["Fuselage_Cockpit"].GetComponentInParent<UnitPart>(true);
        if (cockpit == null || cockpitPart == null || aircraft.pilots.Length == 0)
            throw new InvalidOperationException("Skylark requires the native cockpit, damage part and pilot.");
        aircraft.cockpit = cockpitPart;
        RefitCockpitMesh(aircraft, nodes, canopyFrame: false);
        RefitCockpitMesh(aircraft, nodes, canopyFrame: true);
        SkylarkMaterials.RefitCockpit(nodes);

        Vector3 aft = -aircraft.transform.forward * (SeatAft * SkylarkTemplate.Scale / 1.15f);
        var seatParts = new List<Transform>(4);
        foreach (string sName in new[] { "EjectionSeat", "Seat_Pedestal", "pilot", "pilot_R" })
            if (nodes.TryGetValue(sName, out Transform foundPart)) seatParts.Add(foundPart);
        for (int i = 0; i < seatParts.Count; i++)
        {
            Transform part = seatParts[i];
            bool nested = false;
            for (int j = 0; j < seatParts.Count; j++)
                if (i != j && part.IsChildOf(seatParts[j])) { nested = true; break; }
            if (!nested) part.position += aft;
        }

        Pilot pilot = aircraft.pilots[0];

        Pilot[] crew = nodes.ContainsKey("pilot_R") && aircraft.pilots.Length >= 2
            ? new[] { aircraft.pilots[0], aircraft.pilots[1] }
            : new[] { pilot };
        for (int i = crew.Length; i < aircraft.pilots.Length; i++)
            aircraft.pilots[i].gameObject.SetActive(false);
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
        // The stick turns at the throat of the modelled bellows (y -.008).
        Transform stick = MotionPivot(nodes["Stick"], aircraft, "SkylarkStickMotion", -aircraft.transform.up * (.0405f * SkylarkTemplate.Scale / 1.15f));
        Upright(nodes["Stick"], aircraft.transform);
        cockpit.joysticks = new[] { new Cockpit.Joystick { transform = stick, range = 12f } };
        Transform throttle = MotionPivot(nodes["Throttle"], aircraft, "SkylarkThrottleMotion", Vector3.zero);

        float throttleTravel = .16f * SkylarkTemplate.Scale / 1.15f;
        throttle.parent.position -= aircraft.transform.forward * (.5f * throttleTravel);
        cockpit.throttles = new[] { new Cockpit.Throttle { transform = throttle, rotation = false, motion = true, range = throttleTravel } };

        BindWarning(aircraft, nodes["MissileWarning_Lamp"].GetComponent<Renderer>());
        BindCanopy(aircraft, cockpitPart, nodes);
        BindLighting(cockpit, cockpitPart, nodes, cockpitLayer);
        SkylarkCockpitDetails.Install(aircraft, cockpitPart, nodes, cockpitLayer);

        var insideList = new List<Renderer>();
        var insideSet = new HashSet<Renderer>();
        void AddInside(Renderer r) { if (r != null && insideSet.Add(r)) insideList.Add(r); }
        foreach (Renderer r in nodes["Cockpit"].GetComponentsInChildren<Renderer>(true))
        {
            if (r.name.EndsWith("_LOD") || r.name == "Cockpit_Ext" || r.name == "MissileWarning_Lamp") continue;
            bool inCrew = false;
            for (int c = 0; c < crew.Length; c++)
                if (r.transform.IsChildOf(crew[c].transform)) { inCrew = true; break; }
            if (!inCrew) AddInside(r);
        }
        AddInside(nodes["Canopy_Int"].GetComponent<Renderer>());
        if (nodes.TryGetValue("Canopy_InternalView", out Transform spareGlass))
            spareGlass.GetComponent<Renderer>().enabled = false;
        foreach (Renderer r in nodes["Canopy_Frame_Int"].GetComponentsInChildren<Renderer>(true))
            if (!r.name.EndsWith("_LOD")) AddInside(r);
        Renderer[] inside = insideList.ToArray();
        var exterior = new[]
        {
            nodes["Canopy"].GetComponent<Renderer>(),
            nodes["Canopy_Frame"].GetComponent<Renderer>(),
            nodes["Cockpit_Ext"].GetComponent<Renderer>()
        };

        foreach (Renderer renderer in inside) renderer.gameObject.layer = cockpitLayer;
        screen.gameObject.layer = cockpitLayer;
        nodes["MissileWarning_Lamp"].gameObject.layer = cockpitLayer;
        foreach (Renderer renderer in exterior) renderer.gameObject.layer = cockpitPart.gameObject.layer;
        aircraft.cockpitRenderers = inside;
        aircraft.exteriorRenderers = exterior;
        aircraft.groundEquipment = Array.Empty<GameObject>();
        foreach (Renderer renderer in inside) renderer.enabled = false;
        foreach (Renderer renderer in exterior) renderer.enabled = true;
    }

    // The pack's dash is one mesh. Its display housing (every piece inside PanelBox) rises PanelLift with the screen and warning
    // lamp, the glareshield hood above it is capped just over the raised screen tops instead of standing as a thick band over
    // them, and the HUD combiner frame on the hood (pieces wholly above HudFloor and ahead of HudFrom on the centreline) is dropped. Cockpit frame.
    private const float PanelLift = .035f, HoodCap = .462f, HoodFrom = 1.88f, HudFloor = .46f, HudFrom = 1.5f, HudHalfWidth = .13f;
    private static readonly Bounds PanelBox = new Bounds(new Vector3(0f, .295f, 1.905f), new Vector3(1.1f, .29f, .41f));

    private static void RefitCockpitMesh(Aircraft aircraft, Dictionary<string, Transform> nodes, bool canopyFrame)
    {
        string name = canopyFrame ? "Canopy_Frame_Int" : "Cockpit_Interior";
        if (!nodes.TryGetValue(name, out Transform part) || !part.TryGetComponent(out MeshFilter filter)) return;
        Mesh source = filter.sharedMesh;
        if (source == null || !source.isReadable) return;
        float size = SkylarkTemplate.Scale / 1.15f;
        Matrix4x4 toCockpit = aircraft.transform.worldToLocalMatrix * part.localToWorldMatrix, fromCockpit = toCockpit.inverse;
        Vector3[] vertices = source.vertices;
        var local = new Vector3[vertices.Length];
        var piece = new int[vertices.Length];
        for (int i = 0; i < vertices.Length; i++)
        {
            local[i] = toCockpit.MultiplyPoint3x4(vertices[i]) / size;
            piece[i] = i;
        }

        // Pieces: vertices joined by triangles, with UV-seam duplicates welded by position.
        int Find(int i) { while (piece[i] != i) i = piece[i] = piece[piece[i]]; return i; }
        void Join(int a, int b) { a = Find(a); b = Find(b); if (a != b) piece[a] = b; }
        var welded = new Dictionary<Vector3Int, int>();
        for (int i = 0; i < local.Length; i++)
        {
            Vector3Int key = Vector3Int.RoundToInt(local[i] * 10000f);
            if (welded.TryGetValue(key, out int other)) Join(i, other); else welded[key] = i;
        }
        var triangles = new int[source.subMeshCount][];
        for (int s = 0; s < source.subMeshCount; s++) triangles[s] = source.GetTriangles(s);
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
        bool Hud(Bounds b) => b.min.y > HudFloor && b.min.z > HudFrom && b.min.x > -HudHalfWidth && b.max.x < HudHalfWidth;

        for (int i = 0; i < local.Length; i++)
        {
            Bounds b = extent[Find(i)];
            Vector3 p = local[i];
            if (canopyFrame)
            {
                // Slide both mirror assemblies one rail segment aft, clear of the outer
                // MFD keys. Move only complete pieces so the rail and seals stay put.
                if (b.min.z < 1.81f || b.max.z > 1.88f || b.min.y < .365f || b.max.y > .465f ||
                    Mathf.Abs(b.center.x) < .42f || Mathf.Abs(b.center.x) > .54f) continue;
                p += new Vector3(Mathf.Sign(b.center.x) * .0172f, .0008f, -.10f);
            }
            else if (Panel(b)) p.y += PanelLift;
            else if (!Hud(b) && p.y > HoodCap && p.z > HoodFrom && Mathf.Abs(p.x) < .5f) p.y = HoodCap;
            else continue;
            vertices[i] = fromCockpit.MultiplyPoint3x4(p * size);
        }
        Mesh mesh = Object.Instantiate(source);
        mesh.name = source.name + "_Refit";
        mesh.vertices = vertices;
        if (canopyFrame)
        {
            mesh.RecalculateBounds();
            filter.sharedMesh = mesh;
            return;
        }
        for (int s = 0; s < triangles.Length; s++)
        {
            var kept = new List<int>(triangles[s].Length);
            for (int t = 0; t < triangles[s].Length; t += 3)
                if (!Hud(extent[Find(triangles[s][t])])) kept.AddRange(new[] { triangles[s][t], triangles[s][t + 1], triangles[s][t + 2] });
            mesh.SetTriangles(kept, s);
        }
        mesh.RecalculateBounds();
        filter.sharedMesh = mesh;
        var riders = new List<Transform>(3);
        foreach (string rName in new[] { "Tacscreen", "MissileWarning", "MissileWarning_Lamp" })
            if (nodes.TryGetValue(rName, out Transform rt)) riders.Add(rt);
        for (int i = 0; i < riders.Count; i++)
        {
            Transform rider = riders[i];
            bool nested = false;
            for (int j = 0; j < riders.Count; j++)
                if (i != j && rider.IsChildOf(riders[j])) { nested = true; break; }
            if (!nested) rider.position += aircraft.transform.up * (PanelLift * size);
        }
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
        Vector3[] verts = mesh.vertices;
        for (int i = 0; i < verts.Length; i++) verts[i] = bake.MultiplyPoint3x4(verts[i]);
        mesh.vertices = verts;
        Vector3[] norms = mesh.normals;
        for (int i = 0; i < norms.Length; i++) norms[i] = normals.MultiplyVector(norms[i]).normalized;
        mesh.normals = norms;
        Vector4[] tangs = mesh.tangents;
        for (int i = 0; i < tangs.Length; i++)
        {
            Vector3 d = bake.MultiplyVector(tangs[i]).normalized;
            tangs[i] = new Vector4(d.x, d.y, d.z, tangs[i].w);
        }
        mesh.tangents = tangs;
        if (bake.determinant < 0f)
        {
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                int[] tris = mesh.GetTriangles(s);
                Array.Reverse(tris);
                mesh.SetTriangles(tris, s);
            }
        }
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
        for (int i = 1; i < warnings.Length; i++) Object.DestroyImmediate(warnings[i]);
        warning.aircraft = aircraft;
        warning.lightRenderers = new[] { lamp };
        lamp.enabled = false;
    }

    private static void BindCanopy(Aircraft aircraft, UnitPart cockpitPart, Dictionary<string, Transform> nodes)
    {
        Canopy[] donors = aircraft.GetComponentsInChildren<Canopy>(true);
        Canopy canopy = null;
        if (aircraft.canopies != null)
        {
            for (int i = 0; i < aircraft.canopies.Length; i++)
                if (aircraft.canopies[i] != null) { canopy = aircraft.canopies[i]; break; }
        }
        if (canopy == null && donors.Length > 0) canopy = donors[0];
        if (canopy == null || !(cockpitPart is AeroPart part))
            throw new InvalidOperationException("Skylark requires the native canopy ejection system.");
        for (int i = 0; i < donors.Length; i++)
            if (donors[i] != canopy) Object.DestroyImmediate(donors[i]);
        Transform glass = nodes["Canopy"];
        glass.gameObject.layer = canopy.gameObject.layer;
        Transform mount = nodes["CanopyMount"];
        Vector3 pivot = aircraft.transform.TransformPoint(CanopyPivot * (SkylarkTemplate.Scale / 1.15f));
        Transform hinge = MotionPivot(mount, aircraft, "SkylarkCanopyHinge", pivot - mount.position);
        nodes["SkylarkCanopyHinge"] = hinge;

        canopy.transform.SetParent(glass, false);
        canopy.transform.localPosition = Vector3.zero;
        canopy.transform.rotation = aircraft.transform.rotation;
        // Only the stock interior glass (Shader Graphs/canopy_int) has _Cracked_Amount; take it before the donor panes go.
        Material donorGlass = null;
        foreach (Renderer donorPane in canopy.glassRenderers ?? Array.Empty<Renderer>())
            if (donorGlass == null && donorPane != null && donorPane.sharedMaterial != null && donorPane.sharedMaterial.HasProperty("_Cracked_Amount"))
                donorGlass = donorPane.sharedMaterial;
        foreach (Renderer hidden in canopy.GetComponentsInChildren<Renderer>(true)) hidden.enabled = false;
        canopy.ejectionTransform = glass;
        Vector3 launchForce = canopy.ejectionForce;
        canopy.ejectionForce = glass.InverseTransformDirection(aircraft.transform.TransformDirection(launchForce));
        canopy.attachedPart = part;
        Renderer[] shell =
        {
            nodes["Canopy"].GetComponent<Renderer>(),
            nodes["Canopy_Frame"].GetComponent<Renderer>(),
            nodes["Canopy_Int"].GetComponent<Renderer>(),
            nodes["Canopy_Frame_Int"].GetComponent<Renderer>()
        };
        Bounds bounds = SkylarkTemplate.LocalBounds(glass, shell);
        BoxCollider collider = glass.gameObject.AddComponent<BoxCollider>();
        collider.center = bounds.center;
        collider.size = bounds.size;
        collider.enabled = false;
        canopy.ejectionCollider = collider;
        canopy.openSpeed = .34f;
        // The native canopy owns opening and jettison. SkylarkAnimation poses the rear bow and both struts together.
        canopy.canopyHinges = Array.Empty<Canopy.CanopyHinge>();

        // The pilot looks through Canopy_Int (inward normals, as stock interior panes), so it wears the cracking glass in the pack tint.
        Renderer innerPane = shell[2];
        if (donorGlass == null)
            ModLog.WarnOnce("skylark.canopy.glass", "Skylark donor canopy has no _Cracked_Amount glass; the canopy will not crack.");
        else if (innerPane.sharedMaterial == null || !innerPane.sharedMaterial.HasProperty("_Cracked_Amount"))
        {
            // No "glass" in the name: canopy rain picks its pane by material name and would move off the exterior Canopy.
            var crackingGlass = new Material(donorGlass) { name = "BS_Skylark_Canopy_Interior_Cracking", hideFlags = HideFlags.DontUnloadUnusedAsset };
            // The stock shader's base atlas includes the donor aircraft's opaque frame. Its
            // UVs cross the Skylark sightline. Keep the shader and its separate damage maps.
            const string baseAtlas = "Texture2D_15033af04b7f42909945f09cd1b851a9";
            Color tint = innerPane.sharedMaterial != null && innerPane.sharedMaterial.HasProperty(ShaderIds.BaseColor)
                ? innerPane.sharedMaterial.GetColor(ShaderIds.BaseColor) : new Color(.16f, .22f, .25f, .30f);
            if (crackingGlass.HasProperty(baseAtlas))
            {
                var pane = new Texture2D(1, 1, TextureFormat.RGBA32, false)
                {
                    name = "BS_Skylark_Canopy_Tint", hideFlags = HideFlags.DontUnloadUnusedAsset
                };
                pane.SetPixel(0, 0, tint);
                pane.Apply(false, true);
                crackingGlass.SetTexture(baseAtlas, pane);
            }
            if (crackingGlass.HasProperty(ShaderIds.BaseColor)) crackingGlass.SetColor(ShaderIds.BaseColor, tint);
            if (crackingGlass.HasProperty(ShaderIds.Color)) crackingGlass.SetColor(ShaderIds.Color, tint);
            innerPane.sharedMaterial = crackingGlass;
        }

        var glassRenderers = new List<Renderer>(shell.Length);
        for (int i = 0; i < shell.Length; i++)
            if (shell[i].sharedMaterial != null && shell[i].sharedMaterial.HasProperty("_Cracked_Amount"))
                glassRenderers.Add(shell[i]);
        canopy.glassRenderers = glassRenderers.ToArray();
        aircraft.canopies = new[] { canopy };
    }

    private static void BindLighting(Cockpit cockpit, UnitPart cockpitPart, Dictionary<string, Transform> nodes, int cockpitLayer)
    {
        var anchorPairs = new List<KeyValuePair<string, Transform>>();
        foreach (KeyValuePair<string, Transform> pair in nodes)
            if (pair.Key.StartsWith("CockpitLighting_")) anchorPairs.Add(pair);
        anchorPairs.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
        var anchors = new Transform[anchorPairs.Count];
        for (int i = 0; i < anchorPairs.Count; i++) anchors[i] = anchorPairs[i].Value;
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
                ConfigurePointLight(light, .8f, new Color(.71f, .83f, .92f), light.intensity * .55f, cockpitLayer);
            }
        }
    }

    internal static void ConfigurePointLight(Light light, float range, Color color, float intensity, int layer)
    {
        light.type = LightType.Point;
        light.range = range;
        light.color = color;
        light.intensity = intensity;
        light.cullingMask = 1 << layer;
    }

    internal static TextMeshPro CreateLabel(TMP_FontAsset font, string name, Transform parent, string textValue,
        Vector3 localPos, float scale, Vector2 sizeDelta, float fontSize, Color color, int layer = -1)
    {
        if (font == null) return null;
        var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshPro));
        if (layer >= 0) go.layer = layer;
        var tmp = go.GetComponent<TextMeshPro>();
        tmp.rectTransform.SetParent(parent, false);
        tmp.rectTransform.SetLocalPositionAndRotation(localPos, Quaternion.identity);
        tmp.rectTransform.localScale = Vector3.one * scale;
        tmp.rectTransform.sizeDelta = sizeDelta;
        tmp.font = font;
        tmp.fontSize = fontSize;
        tmp.isOrthographic = true;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.color = color;
        tmp.text = textValue;
        tmp.renderer.shadowCastingMode = ShadowCastingMode.Off;
        return tmp;
    }
}

internal sealed class SkylarkCockpitDetails : MonoBehaviour
{
    // EV, coil, C2 and gear already show on the dial, charge bar, TX lamp and gear lamps, so the block keeps only these four.
    private static readonly string[] AnnunciatorLabels = { "BST", "BAT", "FUL", "CNP" };
    private static readonly string[] KeypadLegends = { "1", "2", "3", "CLR", "4", "5", "6", "ENT", "7", "8", "9", "0" };
    private static bool paletteCached;
    private static CockpitThemePalette uiPalette;
    private static Color LedOff;
    private static Color LedGreen;
    private static Color LedAmber;
    private static Color LedRed;
    private static Color LedCyan;
    private static Color LegendOnLamp;
    private static Color LegendPowered;
    private static Color LegendDark;
    private static Color KeyBacklight;

    internal static CockpitThemePalette UiPalette
    {
        get
        {
            if (!paletteCached)
            {
                paletteCached = true;
                uiPalette = CockpitThemePalette.Resolve(CockpitThemePreset.SkylarkEvtol);
                LedOff = uiPalette.Ground;
                LedGreen = uiPalette.Ready;
                LedAmber = uiPalette.Caution;
                LedRed = uiPalette.Danger;
                LedCyan = uiPalette.Accent;
                LegendOnLamp = uiPalette.Ground;
                LegendPowered = uiPalette.Ink;
                LegendDark = uiPalette.Dim;
                KeyBacklight = uiPalette.Accent;
            }
            return uiPalette;
        }
    }

    // Faces the parts sit on: cheek plates stand 3 mm proud of the fascia, deck and wall plates stand proud of the pack surfaces.
    private const float CheekFace = -.003f, DeckFace = -.003f, WallFace = -.0045f;
    private const float ThrottleHalfTravel = .080f;
    // Three instrument bays under the curved MFD. Their top return fits under the lifted bezel at y .191.
    private static readonly Vector3 FasciaSlope = new Vector3(0f, -.124f, -.086f);
    private const float FasciaDepth = .135f, FasciaSkirt = .020f;
    private static readonly Vector3 Eye = SkylarkCockpit.EyePoint;
    // The cockpit tub rises 64 mm across the forward 120 mm ramp. Its deck also rises outboard.
    private const float DeckCrossfall = .25f, RampStart = 1.60f, RampEnd = 1.72f, RampLift = .064f;

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private UnitPart cockpitPart;
    [SerializeField] private Transform gearLever, modeSwitch, driveKnob, mastGuard, mastSwitch, armSwitch;
    [SerializeField] private Transform canopyLockHandle, thumbwheel, ecsToggle, navToggle, driveToggle, masterArmGuard, masterArmToggle;
    [SerializeField] private Transform pedalL, pedalR, pedalPlateL, pedalPlateR;
    [SerializeField] private Renderer gearKnobLed, hoverLed, landingLed, modeDrnLed, modePlnLed, c2TxLed, linkLed, coilReadyLed, coilLowLed;
    [SerializeField] private Renderer[] gearWheelLeds;
    [SerializeField] private Renderer throttleIndex;
    [SerializeField] private Renderer[] coilChargeLeds;
    [SerializeField] private Renderer[] annunciatorLeds;
    [SerializeField] private Renderer[] legendLamps;
    [SerializeField] private TextMeshPro[] legendTexts;
    [SerializeField] private TextMeshPro[] keypadTexts;
    [SerializeField] private Light[] consoleFloods;
    private readonly List<Renderer> buildLamps = new List<Renderer>();
    private readonly List<TextMeshPro> buildLegends = new List<TextMeshPro>();
    private Dictionary<Renderer, TextMeshPro> lampLegends;
    private Vector3 pedalRestL, pedalRestR;
    private Quaternion plateRestL, plateRestR, thumbRest;
    private LandingGear[] gears;
    private NavLights navLights;
    private Renderer navSourceLens, landingLens;
    private Canopy canopy;
    [SerializeField] private SkylarkFlightStrip flightStrip;
    [SerializeField] private Renderer tacScreenRenderer;
    [SerializeField] private Renderer[] bootWaveLeds;
    [SerializeField] private int bootLayer;
    private AircraftBootSequence bootSequence;
    private Canvas bootCanvas;
    private SkylarkFlightMode flight;
    private SkylarkDrive drive;
    private SkylarkDamage damage;
    private SkylarkMast mast;
    private SkylarkTurret turret;
    private ControlInputs inputs;
    private MaterialPropertyBlock mpb;
    private readonly Color[] annCols = new Color[4];
    private float gearPos, modePos, driveAngle, mastPos, armPos, canopyPos, shotFlash;
    private float faultHoldTimer, lastCockpitHp = -1f, lastFanCap = 1f;
    private int lastShots = -1;
    private float nextSlow;
    private bool powered, bootSeeded;

    internal static SkylarkCockpitDetails Install(Aircraft aircraft, UnitPart cockpitPart, Dictionary<string, Transform> nodes, int cockpitLayer)
    {
        Transform cockpitRoot = nodes["Cockpit"];
        float size = SkylarkTemplate.Scale / 1.15f;
        var host = new GameObject("SkylarkCockpitDetails") { layer = cockpitLayer };
        host.transform.SetParent(cockpitRoot, false);
        host.transform.SetPositionAndRotation(aircraft.transform.position, aircraft.transform.rotation);
        host.transform.localScale = Vector3.one * size;

        var details = host.AddComponent<SkylarkCockpitDetails>();
        details.aircraft = aircraft;
        details.cockpitPart = cockpitPart;
        details.BuildAll(aircraft, nodes, host.transform, cockpitLayer, size);
        return details;
    }

    private void BuildAll(Aircraft owner, Dictionary<string, Transform> nodes, Transform root, int layer, float size)
    {
        TMP_FontAsset font = AvType.Face(AvFace.Mono);

        BuildFascia(root, layer, font);
        Transform stripMount = FasciaMount("FlightStripMount", root, CheekTopIn(-1f), CheekTopIn(1f), layer);
        flightStrip = SkylarkFlightStrip.Install(owner, cockpitPart, stripMount);
        if (nodes.TryGetValue("Tacscreen", out Transform tacNode) && tacNode != null)
            tacScreenRenderer = tacNode.GetComponent<Renderer>();
        bootLayer = layer;
        BuildLeftCheek(font, root, layer);
        BuildRightCheek(font, root, layer);
        BuildThrottleQuadrant(font, root, layer);
        BuildPedestal(font, root, layer);
        BuildLeftConsole(font, root, layer);
        BuildRightConsole(font, root, layer);

        // Stencils of the aft bulkhead: above the handles of the two avionics boxes and on the service covers.
        void Stencil(string text, float x, float y, float z, float scale, Color ink) => SkylarkCockpit.CreateLabel(font, "Lbl_" + text,
            Frame("Stencil_" + text, root, new Vector3(x, y, z), Quaternion.Euler(0f, 180f, 0f), layer), text, Vector3.zero, scale,
            new Vector2(200f, 18f), 14f, ink, layer);
        var dark = new Color(.06f, .06f, .065f);
        var pale = new Color(.62f, .61f, .57f);
        Stencil("MISSION CMPTR", .238f, .6475f, .634f, .0011f, dark);
        Stencil("FLT CTRL", -.238f, .6475f, .634f, .0011f, dark);
        Stencil("ECS FILTER", .428f, .555f, .5700f, .0009f, pale);
        Stencil("OXY FILL", -.428f, .555f, .5700f, .0009f, pale);

        Transform eject = Frame("EjectionHandle", root, new Vector3(0f, -.365f, 1.38f), Quaternion.Euler(-20f, 0f, 0f), layer);
        SkylarkMeshKit.Part("EjectPullLoop", eject, SkylarkMeshKit.HazardYellow, layer,
            b => b.HollowRing(Vector3.zero, Vector3.right, .032f, .044f, .016f, 24), false);
        SkylarkMeshKit.Part("EjectPullStripes", eject, SkylarkMeshKit.ConsoleDark, layer, b => b
            .Box(new Vector3(0f, .036f, 0f), new Vector3(.018f, .014f, .022f))
            .Box(new Vector3(0f, -.036f, 0f), new Vector3(.018f, .014f, .022f)), false);

        // The pilot rig rests its ankles at z 1.70, y -.53, x +-.14, so the pedals stand 13 cm ahead of them (toe reach) at x +-.15.
        // Rails sit on feet down to the footwell floor (y = -.603 + (z - 1.735) * .078) instead of hanging above it.
        var rails = new SkylarkMeshKit.Builder();
        var railFeet = new SkylarkMeshKit.Builder();
        foreach (float sx in new[] { -.15f, .15f })
            foreach (float rx in new[] { sx - .04f, sx + .04f })
            {
                rails.Cylinder(new Vector3(rx, -.52f, 1.68f), new Vector3(rx, -.52f, 1.98f), .009f, .009f, 12);
                railFeet.Box(new Vector3(rx, -.5645f, 1.695f), new Vector3(.022f, .089f, .02f))
                    .Box(new Vector3(rx, -.554f, 1.965f), new Vector3(.022f, .068f, .02f));
            }
        rails.Attach("PedalRails", root, SkylarkMeshKit.Chrome, layer, false);
        railFeet.Attach("PedalRailFeet", root, SkylarkMeshKit.DarkAlloy, layer, false);

        (Transform carriage, Transform plate) BuildPedal(string name, float sx)
        {
            Transform carriage = Frame(name + "Carriage", root, new Vector3(sx, -.51f, 1.83f), Quaternion.identity, layer);
            SkylarkMeshKit.Part(name + "Base", carriage, SkylarkMeshKit.DarkAlloy, layer,
                b => b.Box(new Vector3(0f, .0125f, 0f), new Vector3(.096f, .028f, .06f)), false);
            Transform plate = Frame(name + "Plate", carriage, new Vector3(0f, .0305f, 0f), Quaternion.Euler(-16f, 0f, 0f), layer);
            SkylarkMeshKit.Part(name + "Face", plate, SkylarkMeshKit.ConsoleDark, layer, b => b
                .BevelBox(new Vector3(0f, .055f, 0f), new Vector3(.10f, .11f, .014f), .003f)
                .BevelBox(new Vector3(0f, .005f, -.016f), new Vector3(.10f, .016f, .030f), .003f), false);
            return (carriage, plate);
        }
        (pedalL, pedalPlateL) = BuildPedal("RudderPedalL", -.15f);
        (pedalR, pedalPlateR) = BuildPedal("RudderPedalR", .15f);

        if (nodes.TryGetValue("Throttle", out Transform throttleNode))
        {
            thumbwheel = Frame("ThrottleFanThumbwheel", throttleNode, new Vector3(-.02f, .02f, .09f), Quaternion.identity, layer);
            SkylarkMeshKit.Part("ThumbwheelGrip", thumbwheel, SkylarkMeshKit.DarkAlloy, layer, b => b
                // The throttle mesh's local +X points to port, toward the boss.
                .Cylinder(new Vector3(.018f, 0f, 0f), new Vector3(.011f, 0f, 0f), .005f, .005f, 12)
                .Cylinder(new Vector3(-.012f, 0f, 0f), new Vector3(.012f, 0f, 0f), .016f, .016f, 20)
                .Box(new Vector3(0f, .014f, 0f), new Vector3(.014f, .010f, .006f)), false);
        }

        if (nodes.TryGetValue("Canopy_Frame_Int", out Transform bowInt))
        {
            Transform bowFrame = new GameObject("SkylarkBowDetails") { layer = layer }.transform;
            bowFrame.SetParent(bowInt, false);
            bowFrame.SetPositionAndRotation(owner.transform.position, owner.transform.rotation);
            bowFrame.localScale = Vector3.one * size;

            // Matte black: in metal the grab bars caught sky and flood highlights and became the brightest thing in the cockpit.
            SkylarkMeshKit.Part("CanopyBowHardware", bowFrame, SkylarkMeshKit.KnobBlack, layer, bowKit =>
            {
                foreach (float side in new[] { -1f, 1f })
                {
                    // The moving inner rail tapers in by 24 mm between the two mounting stations.
                    Vector3 grip = new Vector3(side * .49f, .42f, 0f);
                    Vector3 aft = grip + Vector3.forward * 1.38f, fore = grip + Vector3.forward * 1.56f;
                    Vector3 aftFoot = new Vector3(side * .567f, .375f, aft.z);
                    Vector3 foreFoot = new Vector3(side * .543f, .374f, fore.z);
                    var pad = new Vector3(.018f, .021f, .035f);
                    bowKit.Cylinder(aft, fore, .011f, .011f, 12)
                        .Cylinder(aft, aftFoot, .010f, .008f, 10)
                        .Cylinder(fore, foreFoot, .010f, .008f, 10)
                        .BevelBox(aftFoot, pad, .003f)
                        .BevelBox(foreFoot, pad, .003f);
                }
            }, false);
        }

        // Dim warm floods: one per side console and one under the glareshield over the fascia and knee well, so the dash keeps
        // its shape at night instead of leaving the lit plates floating in black.
        Vector3[] floodAt = { new Vector3(-.30f, .16f, 1.46f), new Vector3(.30f, .16f, 1.46f), new Vector3(0f, .10f, 1.58f) };
        consoleFloods = new Light[floodAt.Length];
        for (int i = 0; i < floodAt.Length; i++)
        {
            var lgo = new GameObject("SkylarkConsoleFlood_" + i) { layer = layer };
            lgo.transform.SetParent(root, false);
            lgo.transform.localPosition = floodAt[i];
            Light flood = lgo.AddComponent<Light>();
            SkylarkCockpit.ConfigurePointLight(flood, .75f * size, new Color(1f, .58f, .42f), i < 2 ? .14f : .05f, layer);
            flood.shadows = LightShadows.None;
            flood.enabled = false;
            consoleFloods[i] = flood;
        }

        legendLamps = buildLamps.ToArray();
        legendTexts = buildLegends.ToArray();

        // Pre-allocate flat LED wave array for synchronized AircraftBootSequence cascade (zero alloc in LateUpdate).
        var waveList = new List<Renderer>(16);
        if (gearWheelLeds != null)
            for (int i = 0; i < gearWheelLeds.Length; i++)
                if (gearWheelLeds[i] != null) waveList.Add(gearWheelLeds[i]);
        if (coilChargeLeds != null)
            for (int i = 0; i < coilChargeLeds.Length; i++)
                if (coilChargeLeds[i] != null) waveList.Add(coilChargeLeds[i]);
        if (annunciatorLeds != null)
            for (int i = 0; i < annunciatorLeds.Length; i++)
                if (annunciatorLeds[i] != null) waveList.Add(annunciatorLeds[i]);
        bootWaveLeds = waveList.ToArray();
    }

    // Builds the 512x320 world-space Mercator-grade boot canvas at runtime on each spawned aircraft (so
    // AircraftBootSequence's non-serialized runtime buffers and timelines are always freshly initialized).
    // Tangent to the center chord of the concave Tacscreen, offset 52 mm toward the pilot along face normal so all
    // four corners clear the curved arc (sagitta ~26 mm at ±0.20 m) with >= 33 mm margin and no native card poke-through.
    private void BuildBootOverlay()
    {
        if (bootSequence != null || Application.isBatchMode || GameManager.IsHeadless) return;
        const float arcCentre = 1.242f;
        Vector3 pTop = new Vector3(0f, .445f, arcCentre + .821f);
        Vector3 pBot = new Vector3(0f, .216f, arcCentre + .680f);
        Vector3 mid = (pTop + pBot) * .5f;
        Vector3 up = (pTop - pBot).normalized;
        Vector3 intoDash = Vector3.Cross(Vector3.right, up).normalized;
        if (Vector3.Dot(intoDash, Eye - mid) > 0f) intoDash = -intoDash;

        var canvasGo = new GameObject("BS_Skylark_BootCanvas", typeof(RectTransform), typeof(Canvas));
        canvasGo.layer = bootLayer;
        var rt = (RectTransform)canvasGo.transform;
        rt.SetParent(transform, false);
        rt.SetLocalPositionAndRotation(mid + up * .012f - intoDash * .052f, Quaternion.LookRotation(intoDash, up));
        rt.sizeDelta = new Vector2(512f, 320f);
        rt.localScale = Vector3.one * .00078f;

        bootCanvas = canvasGo.GetComponent<Canvas>();
        bootCanvas.renderMode = RenderMode.WorldSpace;
        bootCanvas.overrideSorting = true;
        bootCanvas.sortingOrder = 5;
        bootCanvas.enabled = false;

        CockpitThemePalette p = UiPalette;
        var bootPal = new BootVisualPalette(
            p.Ground,
            p.Accent,
            p.Info,
            Color.Lerp(p.Accent, p.Ink, 0.45f),
            p.Ink,
            p.Dim,
            p.Ready,
            p.Caution,
            p.Danger,
            p.Hairline);
        bootSequence = AircraftBootSequence.AttachToCanvas(rt, AircraftId.Skylark, customPalette: bootPal);
        if (bootSequence != null)
        {
            bootSequence.UseDefaultAvUiSound = false;
            bootSequence.ReleaseDisplayBlocksOnOperational = true;
            bootSequence.BindEmissiveRenderers(
                tacScreenRenderer != null ? new[] { tacScreenRenderer } : Array.Empty<Renderer>(),
                lamps: null,
                domeVeil: null);
            bootSequence.Prewarm();
        }
    }

    private static Vector3 CheekTopOut(float side) => new Vector3(side * .466f, .185f, 1.745f);
    private static Vector3 CheekTopIn(float side) => new Vector3(side * .249f, .185f, 1.854f);

    // The fascia closes the gap between the bezel lip and the knee blocks: a centre facet behind the flight strip and a cheek
    // facet each side that turns toward the pilot, with a skirt down into the knee block. Hidden faces run inside the pack dash.
    private static void BuildFascia(Transform root, int layer, TMP_FontAsset font)
    {
        var body = new SkylarkMeshKit.Builder();
        var skirt = new SkylarkMeshKit.Builder();
        var seams = new SkylarkMeshKit.Builder();
        Vector3 back = new Vector3(0f, 0f, FasciaDepth);
        void Seam(Vector3 a, Vector3 b) => seams.Prism(a, b, .0025f, .0025f);
        foreach (float side in new[] { -1f, 1f })
        {
            Vector3 to = CheekTopOut(side), ti = CheekTopIn(side), bo = to + FasciaSlope, bi = ti + FasciaSlope;
            Vector3 biLow = new Vector3(bi.x, FasciaSkirt, bi.z);
            body.Slab(to, ti, bi, bo, back);
            skirt.Slab(bo, bi, biLow, new Vector3(bo.x, FasciaSkirt, bo.z), back);
            Seam(ti, bi);
            Seam(bo, bi);
            Seam(bi, biLow);
        }
        Vector3 tl = CheekTopIn(-1f), tr = CheekTopIn(1f);
        Vector3 bl = tl + FasciaSlope, br = tr + FasciaSlope;
        body.Slab(tl, tr, br, bl, back);
        skirt.Slab(bl, br, new Vector3(br.x, FasciaSkirt, br.z), new Vector3(bl.x, FasciaSkirt, bl.z), back);
        Seam(bl, br);
        // The display follows the conical shroud in cockpit_tub.py. A rounded lip along
        // the upper edge and a pair of louvres below it share a single trim mesh.
        var rim = new SkylarkMeshKit.Builder();
        const float arcCentre = 1.242f;
        Vector3 Arc(float degrees, float y, float radius) =>
            new Vector3(0f, y, arcCentre) + Quaternion.Euler(0f, degrees, 0f) * Vector3.forward * radius;
        for (int i = -18; i < 18; i++)
        {
            float a = i * 2f, b = a + 2f;
            Vector3 inward = Quaternion.Euler(0f, a + 1f, 0f) * Vector3.back;
            // Cover the blurred atlas lettering with one flush curved nameplate, clear of the active glass.
            Vector3 a0 = Arc(a, .445f, .821f), a1 = Arc(a, .464f, .833f), a2 = Arc(a, .466f, .835f);
            Vector3 b0 = Arc(b, .445f, .821f), b1 = Arc(b, .464f, .833f), b2 = Arc(b, .466f, .835f);
            rim.Quad(a0, b0, b1, a1, inward)
                .Quad(a1, b1, b2, a2, inward + Vector3.up)
                .Quad(a2, b2, Arc(b, .459f, .848f), Arc(a, .459f, .848f), Vector3.up);
        }
        void Legend(float angle, string text)
        {
            TextMeshPro caption = AddCaption(font, root, text, Arc(angle, .455f, .825f), .00093f, layer);
            if (caption != null)
                caption.rectTransform.localRotation = Quaternion.Euler(0f, angle, 0f) * Quaternion.Euler(32f, 0f, 0f);
        }
        Legend(-27f, "SYSTEMS");
        Legend(-10.5f, "TACTICAL");
        Legend(1f, "POWER");
        Legend(11.5f, "VS-4 SKYLARK");
        Legend(27f, "ATTITUDE");
        foreach (float side in new[] { -1f, 1f })
        {
            for (int i = 0; i < 9; i++)
            {
                float angle = side * (17f + i * 1.35f);
                Quaternion rotation = Quaternion.Euler(0f, angle, 0f) * Quaternion.Euler(16f, 0f, 0f);
                Vector3 centre = Arc(angle, .216f, .680f);
                seams.Box(centre, new Vector3(.012f, .016f, .006f), rotation);
                rim.Box(centre + rotation * new Vector3(0f, .005f, -.003f),
                    new Vector3(.012f, .002f, .003f), rotation);
            }
        }
        rim.Attach("DisplayEdgeTrim", root, SkylarkMeshKit.KnobBlack, layer, false);
        body.FaceUvs().Attach("DashFascia", root, SkylarkMeshKit.DashTrim, layer);
        skirt.SolidUvs().Attach("DashFasciaSkirt", root, SkylarkMeshKit.DashTrim, layer);
        seams.Attach("DashFasciaSeams", root, SkylarkMeshKit.KnobBlack, layer, false);
    }

    // All three modules share a mounting datum. Local -Z leaves the face toward the pilot and X follows its top rail.
    private static Transform FasciaMount(string name, Transform root, Vector3 a, Vector3 b, int layer)
    {
        Vector3 centre = (a + b + FasciaSlope) * .5f;
        Vector3 normal = Vector3.Cross(b - a, FasciaSlope).normalized;
        if (Vector3.Dot(normal, Eye - centre) < 0f) normal = -normal;
        return Frame(name, root, centre, Quaternion.LookRotation(-normal, Vector3.up), layer);
    }

    private static Panel CheekPanel(string name, Transform root, float side, int layer)
    {
        Transform frame = FasciaMount(name, root, CheekTopIn(side), CheekTopOut(side), layer);
        var panel = new Panel(name, frame, CheekFace, layer);
        const float w = .170f, h = .112f, rim = .005f;
        panel.Plate(w, h, .001f);
        // Raised rounded surround, so the plate reads as a switch panel set into the dash.
        SkylarkMeshKit.Part(name + "Surround", frame, SkylarkMeshKit.DashFrame, layer,
            s => s.Bezel(new Vector3(0f, 0f, -.0035f), new Vector2(w + 2f * rim, h + 2f * rim), new Vector2(w, h), .007f, .006f, .0015f));
        return panel;
    }

    // Left cheek: gear handle with its N/L/R lamps, landing-light and hover lamps, the vector-mode toggle and the drive dial.
    private void BuildLeftCheek(TMP_FontAsset font, Transform root, int layer)
    {
        Panel panel = CheekPanel("LeftCheekPanel", root, -1f, layer);
        Transform frame = panel.Frame;
        float f = panel.Face;

        // Gear handle in a gated slot (UP above, DN below): a short chrome lever ending in a dull off-white wheel; only the small
        // red lens in its hub lights, while the gear is in transit. Short and inboard so the wheel stays over the plate from the eye.
        const float gx = -.045f;
        panel.Black.Box(new Vector3(gx, 0f, f - .0003f), new Vector3(.007f, .058f, .001f));
        foreach (float rx in new[] { -.0065f, .0065f })
            panel.Hardware.Box(new Vector3(gx + rx, 0f, f - .003f), new Vector3(.004f, .062f, .006f));
        gearLever = Frame("GearHandle", frame, new Vector3(gx, .000f, f - .003f), Quaternion.identity, layer);
        SkylarkMeshKit.Part("GearShaft", gearLever, SkylarkMeshKit.Chrome, layer,
            b => b.Cylinder(Vector3.zero, new Vector3(0f, 0f, -.025f), .0045f, .0045f, 12));
        SkylarkMeshKit.Part("GearWheel", gearLever, SkylarkMeshKit.HandleWhite, layer,
            b => b.HollowRing(new Vector3(0f, 0f, -.031f), Vector3.forward, .006f, .012f, .010f, 20));
        SkylarkMeshKit.Part("GearWheelHub", gearLever, SkylarkMeshKit.KnobBlack, layer,
            b => b.Cylinder(new Vector3(0f, 0f, -.025f), new Vector3(0f, 0f, -.0345f), .0065f, .0065f, 20));
        gearKnobLed = SkylarkMeshKit.Part("GearKnob", gearLever, SkylarkMeshKit.LampBase, layer,
            b => b.Cylinder(new Vector3(0f, 0f, -.0343f), new Vector3(0f, 0f, -.0357f), .0045f, .0045f, 16), false).GetComponent<Renderer>();
        panel.Captions(font, .00055f, ("UP", new Vector2(gx, .040f)), ("DN", new Vector2(gx, -.040f)));

        gearWheelLeds = new Renderer[3];
        Vector2[] wheelAt = { new Vector2(-.020f, .029f), new Vector2(-.027f, .015f), new Vector2(-.013f, .015f) };
        string[] wheelNames = { "N", "L", "R" };
        for (int i = 0; i < 3; i++)
            gearWheelLeds[i] = MakeLed("GearLed_" + i, panel, wheelAt[i], new Vector2(.012f, .010f), font, wheelNames[i], .00050f);
        landingLed = MakeLed("LandingLightLed", panel, new Vector2(-.020f, -.010f), new Vector2(.022f, .011f), font, "LDG", .00050f);
        hoverLed = MakeLed("HoverLed", panel, new Vector2(-.020f, -.028f), new Vector2(.022f, .011f), font, "HVR", .00050f);
        panel.Hardware.Box(new Vector3(.002f, 0f, f - .0005f), new Vector3(.0015f, .096f, .001f));

        // Vector mode: the bat stands up for PLANE and down for DRONE, so the PLN lamp sits above it and DRN below.
        modeSwitch = MakeToggle("ModeSwitch", panel, new Vector2(.019f, .004f));
        modePlnLed = MakeLed("ModePlnLed", panel, new Vector2(.019f, .029f), new Vector2(.020f, .010f), font, "PLN", .00048f);
        modeDrnLed = MakeLed("ModeDrnLed", panel, new Vector2(.019f, -.021f), new Vector2(.020f, .010f), font, "DRN", .00048f);

        driveKnob = Frame("DriveDial", frame, new Vector3(.052f, .000f, f + .0005f), Quaternion.identity, layer);
        // Fixed index marks match the animated selector detents. The pointer travels with the cap.
        for (int stop = -1; stop <= 1; stop++)
        {
            Quaternion index = Quaternion.Euler(0f, 0f, stop * 42f);
            panel.White.Box(new Vector3(.052f, 0f, f - .0003f) + index * Vector3.up * .0195f,
                new Vector3(.0017f, .0045f, .0008f), index);
        }
        SkylarkMeshKit.Part("DriveDialKnob", driveKnob, SkylarkMeshKit.KnobBlack, layer,
            b => b.Cylinder(Vector3.zero, new Vector3(0f, 0f, -.015f), .016f, .016f, 24, false)
                .Cylinder(new Vector3(0f, 0f, -.015f), new Vector3(0f, 0f, -.018f), .016f, .013f, 24));
        SkylarkMeshKit.Part("DriveDialPointer", driveKnob, SkylarkMeshKit.ConsoleWhite, layer,
            b => b.Box(new Vector3(0f, .007f, -.0185f), new Vector3(.0025f, .011f, .002f)), false);

        panel.Captions(font, .00072f, ("GEAR", new Vector2(-.022f, .047f)), ("VEC", new Vector2(.019f, -.045f)));
        panel.Caption(font, "DRIVE", new Vector2(.052f, -.045f), .00066f);
        panel.Captions(font, .00055f, ("AUTO", new Vector2(.040f, .024f)), ("EV", new Vector2(.052f, .034f)), ("HYB", new Vector2(.067f, .024f)));
        panel.Finish();
    }

    // Right cheek: weapon arm toggle and coil charge bar, the guarded C2 mast switch with its TX lamp, and the annunciator block.
    private void BuildRightCheek(TMP_FontAsset font, Transform root, int layer)
    {
        Panel panel = CheekPanel("RightCheekPanel", root, 1f, layer);

        armSwitch = MakeToggle("HalberdArmSwitch", panel, new Vector2(-.060f, .018f));
        // Coil charge bar: five segments in one dark bezel.
        panel.Black.Box(new Vector3(-.021f, .018f, panel.Face - .0006f), new Vector3(.054f, .021f, .0012f));
        coilChargeLeds = new Renderer[5];
        for (int i = 0; i < 5; i++)
            coilChargeLeds[i] = MakeLed("CoilCapLed_" + i, panel, new Vector2(-.040f + i * .0095f, .018f), new Vector2(.0078f, .013f));
        panel.Caption(font, "ARM", new Vector2(-.060f, .045f), .00072f);
        panel.Captions(font, .00066f, ("COIL CHG", new Vector2(-.021f, .045f)), ("C2 MAST", new Vector2(.046f, .045f)));

        (mastSwitch, mastGuard) = MakeGuardedToggle("C2MastSwitch", "C2MastGuard", panel, new Vector2(.032f, .014f), SkylarkMeshKit.SwitchRed);
        c2TxLed = MakeLed("C2TxLed", panel, new Vector2(.061f, .014f), new Vector2(.018f, .011f), font, "TX", .00050f);

        annunciatorLeds = new Renderer[AnnunciatorLabels.Length];
        for (int i = 0; i < AnnunciatorLabels.Length; i++)
            annunciatorLeds[i] = MakeLed("Ann_" + AnnunciatorLabels[i], panel, new Vector2(-.054f + i * .036f, -.033f), new Vector2(.032f, .018f),
                font, AnnunciatorLabels[i], .00072f);
        panel.Hardware.Box(new Vector3(0f, -.011f, panel.Face - .0005f), new Vector3(.140f, .0015f, .001f));
        panel.Finish();
    }

    private void BuildThrottleQuadrant(TMP_FontAsset font, Transform root, int layer)
    {
        // Retain the graduations on the machined gate. The lever hides its own end stop from the pilot.
        Transform quad = Frame("ThrottleQuadrant", root, new Vector3(-.48f, -.018f, 1.348f), Quaternion.Euler(90f, 0f, 0f), layer);
        var panel = new Panel("ThrottleQuadrant", quad, 0f, layer);
        for (int i = -4; i <= 4; i++)
            panel.White.Box(new Vector3(.004f, i * .020f, -.0007f), new Vector3(i % 4 == 0 ? .022f : .011f, .0015f, .001f));
        panel.Finish();

        // Repeat travel on the clear strip above the port breakers. Local +X runs forward along this wall.
        Panel scale = WallPanel("ThrottleScale", root, -1f, 1.425f, .170f, .290f, .032f, layer);
        scale.Black.Box(new Vector3(0f, -.0055f, scale.Face - .0003f), new Vector3(.174f, .009f, .0009f));
        for (int i = -5; i <= 5; i++)
        {
            float height = i % 5 == 0 ? .011f : .007f;
            scale.White.Box(new Vector3(i * ThrottleHalfTravel / 5f, height * .5f, scale.Face - .0003f),
                new Vector3(.0023f, height, .0009f));
        }
        scale.Captions(font, .00075f, ("IDLE", new Vector2(-.109f, 0f)), ("MAX", new Vector2(.109f, 0f)));
        scale.Finish();
        throttleIndex = SkylarkMeshKit.Part("ThrottleIndex", scale.Frame,
            new Vector3(-ThrottleHalfTravel, -.0055f, scale.Face - .0015f), Quaternion.identity, Vector3.one,
            SkylarkMeshKit.LampBase, layer, b => b.BevelBox(Vector3.zero, new Vector3(.009f, .010f, .0018f), .0005f),
            castShadows: false).GetComponent<Renderer>();
    }

    private void BuildPedestal(TMP_FontAsset font, Transform root, int layer)
    {
        // The top of the centre tunnel is a sloped equipment tray between the knees (see cockpit_tub).
        Transform ped = Frame("CenterPedestal", root, new Vector3(0f, -.080f, 1.71f), Quaternion.Euler(45f, 0f, 0f), layer);
        SkylarkMeshKit.Part("PedestalHousing", ped, SkylarkMeshKit.ConsoleDark, layer,
            b => b.BevelBox(new Vector3(0f, 0f, .003f), new Vector3(.192f, .228f, .012f), .004f));

        // Data-entry keypad: unlit black stepped caps; only the legends are backlit, dimly, when the jet has power.
        var keys = new SkylarkMeshKit.Builder();
        keypadTexts = new TextMeshPro[KeypadLegends.Length];
        for (int r = 0; r < 3; r++)
            for (int c = 0; c < 4; c++)
            {
                var at = new Vector3((c - 1.5f) * .038f, .049f - r * .034f, -.0045f);
                keys.Box(at, new Vector3(.029f, .025f, .004f))
                    .BevelBox(at + Vector3.back * .003f, new Vector3(.025f, .021f, .004f), .0015f);
                keypadTexts[r * 4 + c] = AddCaption(font, ped, KeypadLegends[r * 4 + c], at + Vector3.back * .0056f, .00064f, layer);
            }
        keys.Attach("UfcKeys", ped, SkylarkMeshKit.KnobBlack, layer);

        AddCaption(font, ped, "DATA ENTRY", new Vector3(0f, .087f, -.004f), .00075f, layer);
        AddCaption(font, ped, "GEAR EXT", new Vector3(-.042f, -.077f, -.004f), .00057f, layer);
        SkylarkMeshKit.Part("EmergencyGearHandle", ped, SkylarkMeshKit.HazardYellow, layer, b => b
            .Cylinder(new Vector3(.042f, -.077f, -.003f), new Vector3(.042f, -.077f, -.023f), .005f, .005f, 12)
            .BevelBox(new Vector3(.042f, -.077f, -.026f), new Vector3(.046f, .014f, .010f), .003f));
    }

    // Left (throttle) console: plates on the deck band |x| .40-.545, clear of the throttle base (x -.542..-.405, z 1.30-1.39),
    // the throttle rod (z up to 1.445 at full travel) and the grip (above y .05).
    private void BuildLeftConsole(TMP_FontAsset font, Transform root, int layer)
    {
        const float side = -1f, across = .4725f;

        Panel lights = DeckPanel("ConsoleLights", root, side, across, .90f, .140f, .110f, layer);
        navToggle = MakeToggle("NavLightsToggle", lights, new Vector2(-.045f, .008f));
        MakeToggle("StrobeToggle", lights, new Vector2(-.015f, .008f), -24f);
        MakeToggle("FloodToggle", lights, new Vector2(.015f, .008f), 24f);
        Knob(lights, new Vector2(.050f, .006f), .010f);
        lights.Caption(font, "LIGHTS", new Vector2(0f, .042f), .00060f);
        lights.Captions(font, .00038f, ("NAV", new Vector2(-.045f, -.022f)), ("STRB", new Vector2(-.015f, -.022f)),
            ("FLOOD", new Vector2(.015f, -.022f)), ("PNL", new Vector2(.050f, -.022f)));
        lights.Finish();

        Panel fans = DeckPanel("ConsoleFans", root, side, across, 1.05f, .140f, .100f, layer);
        string[] fanNames = { "FL", "FR", "RL", "RR" };
        for (int i = 0; i < 4; i++)
        {
            float x = -.048f + i * .032f;
            MakeToggle("FanToggle" + fanNames[i], fans, new Vector2(x, 0f), 24f);
            fans.Caption(font, fanNames[i], new Vector2(x, -.026f), .00040f);
        }
        for (int i = 0; i < 5; i++)
            fans.Hardware.Box(new Vector3(-.064f + i * .032f, 0f, fans.Face - .009f), new Vector3(.002f, .026f, .019f));
        fans.Caption(font, "FANS", new Vector2(0f, .036f), .00060f);
        fans.Finish();

        Panel display = DeckPanel("ConsoleDisplay", root, side, across, 1.537f, .135f, .062f, layer);
        Knob(display, new Vector2(-.050f, -.004f), .009f);
        Knob(display, new Vector2(.005f, -.004f), .009f);
        display.Caption(font, "DISPLAY", new Vector2(-.020f, .019f), .00045f);
        display.Captions(font, .00038f, ("HUD", new Vector2(-.028f, -.004f)), ("MFD", new Vector2(.027f, -.004f)));
        display.Finish();

        Panel driveDeck = DeckPanel("ConsoleDrive", root, side, .448f, 1.660f, .120f, .100f, layer);
        driveToggle = MakeToggle("DriveModeToggle", driveDeck, new Vector2(-.045f, .006f));
        ecsToggle = MakeToggle("EcsToggle", driveDeck, new Vector2(-.012f, .006f));
        MakeGuardedToggle("CoilPrechargeToggle", "CoilPrechargeGuard", driveDeck, new Vector2(.030f, .006f), SkylarkMeshKit.HazardYellow, 26f);
        // Keep the entire legend inside the pilot's sightline under the sloped cheek.
        driveDeck.Caption(font, "DRIVE", new Vector2(.019f, .036f), .00060f);
        driveDeck.Captions(font, .00038f, ("EV/HYB", new Vector2(-.045f, -.024f)), ("ECS", new Vector2(-.012f, -.024f)), ("COIL", new Vector2(.030f, -.024f)));
        driveDeck.Finish();

        // Canopy lock: a fore-aft lever on the outboard deck edge aft of the throttle base; it lifts its front end when the canopy opens.
        float lockAcross = .556f;
        Transform lockFrame = DeckMount("CanopyLock", root, side, lockAcross, 1.17f, layer);
        SkylarkMeshKit.Part("CanopyLockHinge", lockFrame, SkylarkMeshKit.DarkAlloy, layer,
            b => b.Box(new Vector3(0f, 0f, -.006f), new Vector3(.020f, .016f, .013f)), false);
        canopyLockHandle = Frame("CanopyLockHandle", lockFrame, Vector3.zero, Quaternion.identity, layer);
        SkylarkMeshKit.Part("CanopyLockBar", canopyLockHandle, SkylarkMeshKit.HazardYellow, layer, b => b
            .BevelBox(new Vector3(0f, .045f, -.007f), new Vector3(.012f, .09f, .014f), .002f)
            .BevelBox(new Vector3(0f, .085f, -.009f), new Vector3(.018f, .016f, .018f), .003f), false);

        // Wall plates fill the frame bay between the pack's wall ribs at z 1.24-1.26 and 1.59-1.61.
        Panel breakers = WallPanel("WallBreakers", root, side, 1.425f, .09f, .29f, .12f, layer);
        for (int r = 0; r < 2; r++)
            for (int c = 0; c < 6; c++)
                Breaker(breakers, new Vector2(-.1125f + c * .045f, .018f - r * .040f));
        breakers.Caption(font, "CIRCUIT BREAKERS", new Vector2(0f, .048f), .00060f);
        breakers.Finish();
    }

    // Right (stick) console: deck band |x| .44-.545 outboard of the arm rest (x .34-.43, z .96-1.36);
    // The ARM plate sits outboard of the stick base on the flat deck before the forward ramp.
    private void BuildRightConsole(TMP_FontAsset font, Transform root, int layer)
    {
        const float side = 1f, across = .4925f;

        Panel gear = DeckPanel("ConsoleGear", root, side, across, .84f, .100f, .110f, layer);
        MakeToggle("SteerToggle", gear, new Vector2(-.022f, .008f), 24f);
        MakeToggle("ParkBrakeToggle", gear, new Vector2(.022f, .008f), -24f);
        gear.Caption(font, "GEAR", new Vector2(0f, .040f), .00060f);
        gear.Captions(font, .00038f, ("STEER", new Vector2(-.022f, -.022f)), ("BRAKE", new Vector2(.022f, -.022f)));
        gear.Finish();

        Panel elec = DeckPanel("ConsoleElec", root, side, across, .975f, .100f, .100f, layer);
        string[] elecNames = { "BATT", "GEN", "BUS" };
        for (int i = 0; i < 3; i++)
        {
            MakeToggle("Elec" + elecNames[i] + "Toggle", elec, new Vector2(-.030f + i * .030f, .006f), 24f);
            elec.Caption(font, elecNames[i], new Vector2(-.030f + i * .030f, -.022f), .00038f);
        }
        elec.Caption(font, "ELEC", new Vector2(0f, .036f), .00060f);
        elec.Finish();

        Panel coil = DeckPanel("ConsoleCoil", root, side, across, 1.25f, .100f, .220f, layer);
        MakeGuardedToggle("CoilChargeToggle", "CoilChargeGuard", coil, new Vector2(-.020f, .045f), SkylarkMeshKit.HazardYellow, 26f);
        MakeGuardedToggle("CoilDumpToggle", "CoilDumpGuard", coil, new Vector2(.022f, .045f), SkylarkMeshKit.SwitchRed, 26f);
        Knob(coil, new Vector2(0f, -.020f), .012f);
        coilReadyLed = MakeLed("CoilReadyLed", coil, new Vector2(-.018f, -.075f), new Vector2(.018f, .009f), font, "RDY", .00030f);
        coilLowLed = MakeLed("CoilLowLed", coil, new Vector2(.018f, -.075f), new Vector2(.018f, .009f), font, "LOW", .00030f);
        coil.Caption(font, "COIL", new Vector2(0f, .095f), .00060f);
        coil.Captions(font, .00038f, ("CHG", new Vector2(-.020f, .014f)), ("DUMP", new Vector2(.022f, .014f)), ("RATE", new Vector2(0f, -.045f)));
        coil.Finish();

        Panel arm = DeckPanel("ConsoleArm", root, side, .494f, 1.485f, .066f, .212f, layer);
        (masterArmToggle, masterArmGuard) = MakeGuardedToggle("MasterArmToggle", "MasterArmGuard", arm, new Vector2(0f, .050f), SkylarkMeshKit.SwitchRed);
        MakeGuardedToggle("JettisonToggle", "JettisonGuard", arm, new Vector2(0f, -.035f), SkylarkMeshKit.HazardYellow, 26f);
        arm.Caption(font, "ARM", new Vector2(0f, .095f), .00060f);
        arm.Captions(font, .00038f, ("MASTER", new Vector2(0f, .020f)), ("JETT", new Vector2(0f, -.065f)));
        arm.Finish();

        Panel link = WallPanel("WallC2Link", root, side, 1.425f, .09f, .26f, .10f, layer);
        Knob(link, new Vector2(-.090f, -.004f), .013f);
        Knob(link, new Vector2(-.045f, -.004f), .013f);
        MakeToggle("C2XmitToggle", link, new Vector2(.010f, -.004f), 24f);
        MakeToggle("C2SquelchToggle", link, new Vector2(.045f, -.004f), -24f);
        linkLed = MakeLed("C2LinkLed", link, new Vector2(.095f, -.004f), new Vector2(.022f, .012f), font, "LINK", .00038f);
        link.Caption(font, "C2 LINK", new Vector2(0f, .038f), .00060f);
        link.Captions(font, .00038f, ("CHAN", new Vector2(-.090f, -.034f)), ("VOL", new Vector2(-.045f, -.034f)),
            ("XMIT", new Vector2(.010f, -.034f)), ("SQL", new Vector2(.051f, -.034f)));
        link.Finish();
    }

    private static Transform DeckMount(string name, Transform root, float side, float across, float z, int layer)
    {
        float rise = z > RampStart && z < RampEnd ? RampLift / (RampEnd - RampStart) : 0f;
        float y = -.074f + (across - .374f) * DeckCrossfall + RampLift * Mathf.InverseLerp(RampStart, RampEnd, z);
        var normal = new Vector3(-side * DeckCrossfall, 1f, -rise);
        return Frame(name, root, new Vector3(side * across, y, z), Quaternion.LookRotation(-normal, new Vector3(0f, rise, 1f)), layer);
    }

    private static Panel DeckPanel(string name, Transform root, float side, float across, float z, float width, float length, int layer)
    {
        var panel = new Panel(name, DeckMount(name, root, side, across, z, layer), DeckFace, layer);
        panel.Plate(width, length, .001f);
        return panel;
    }

    private static Panel WallPanel(string name, Transform root, float side, float z, float y, float width, float height, int layer)
    {
        const float taper = (.583f - .542f) / (1.58f - 1.26f);
        float x = .583f - taper * (z - 1.26f);
        Transform frame = Frame(name, root, new Vector3(side * x, y, z), Quaternion.LookRotation(new Vector3(side, 0f, taper), Vector3.up), layer);
        var panel = new Panel(name, frame, WallFace, layer);
        panel.Plate(width, height, .0025f);
        return panel;
    }

    private static Transform Frame(string name, Transform parent, Vector3 localPos, Quaternion localRot, int layer)
    {
        var go = new GameObject(name) { layer = layer };
        go.transform.SetParent(parent, false);
        go.transform.SetLocalPositionAndRotation(localPos, localRot);
        return go.transform;
    }

    // Lamp: a lens recessed 1.25 mm inside a dark bezel; only the lens is emissive, and an optional legend sits on it.
    private Renderer MakeLed(string name, Panel panel, Vector2 at, Vector2 size, TMP_FontAsset font = null, string legend = null, float legendScale = 0f)
    {
        const float rim = .0015f;
        panel.Hardware.Bezel(new Vector3(at.x, at.y, panel.Face - .001f), size + Vector2.one * (2f * rim), size, .003f, .0012f, .0006f, 1);
        Renderer renderer = SkylarkMeshKit.Part(name, panel.Frame, new Vector3(at.x, at.y, panel.Face - .0005f), Quaternion.identity, Vector3.one,
            SkylarkMeshKit.LampBase, panel.Layer, b => b.Box(Vector3.zero, new Vector3(size.x, size.y, .0015f)), false).GetComponent<Renderer>();
        if (legend != null)
        {
            TextMeshPro text = AddCaption(font, panel.Frame, legend, new Vector3(at.x, at.y, panel.Face - .0018f), legendScale, panel.Layer);
            if (text != null)
            {
                buildLamps.Add(renderer);
                buildLegends.Add(text);
            }
        }
        return renderer;
    }

    private static Transform MakeToggle(string name, Panel panel, Vector2 at, float? tiltDeg = null)
    {
        Vector3 centre = new Vector3(at.x, at.y, panel.Face);
        panel.Hardware.Cylinder(centre + Vector3.forward * .0005f, centre + Vector3.back * .003f, .008f, .008f, 6, false)
            .Cylinder(centre + Vector3.back * .003f, centre + Vector3.back * .0075f, .008f, .005f, 6);
        Transform pivot = Frame(name + "Pivot", panel.Frame, new Vector3(at.x, at.y, panel.Face - .0055f),
            tiltDeg.HasValue ? Quaternion.Euler(tiltDeg.Value, 0f, 0f) : Quaternion.identity, panel.Layer);
        // Ball tip from two frustums; it ends at face -.0305, just short of the guard frames (face -.0315).
        SkylarkMeshKit.Part(name + "Bat", pivot, SkylarkMeshKit.Chrome, panel.Layer, batMesh => batMesh
            .Cylinder(Vector3.zero, new Vector3(0f, 0f, -.021f), .0025f, .004f, 16)
            .Cylinder(new Vector3(0f, 0f, -.021f), new Vector3(0f, 0f, -.023f), .004f, .0045f, 12)
            .Cylinder(new Vector3(0f, 0f, -.023f), new Vector3(0f, 0f, -.025f), .0045f, .0025f, 12));
        return pivot;
    }

    // Flip guard over a toggle at `at`: hinged 18 mm above it, a thin U-cover clears the bat tip so the switch stays visible.
    private static Transform MakeGuard(string name, Panel panel, Vector2 at, Material material)
    {
        float hingeZ = panel.Face - .001f;
        panel.Hardware.Cylinder(new Vector3(at.x - .012f, at.y + .018f, hingeZ - .002f), new Vector3(at.x + .012f, at.y + .018f, hingeZ - .002f), .0025f, .0025f, 12);
        Transform hinge = Frame(name, panel.Frame, new Vector3(at.x, at.y + .018f, hingeZ), Quaternion.identity, panel.Layer);
        SkylarkMeshKit.Part(name + "Cap", hinge, material, panel.Layer, guard =>
        {
            foreach (float sx in new[] { -1f, 1f })
                guard.Box(new Vector3(sx * .0085f, -.018f, -.015f), new Vector3(.002f, .034f, .034f))
                    .Box(new Vector3(sx * .0075f, -.018f, -.032f), new Vector3(.005f, .034f, .003f));
            guard.Box(new Vector3(0f, -.0015f, -.032f), new Vector3(.020f, .003f, .003f))
                .Box(new Vector3(0f, -.0335f, -.032f), new Vector3(.020f, .003f, .003f));
        });
        return hinge;
    }

    private static (Transform toggle, Transform guard) MakeGuardedToggle(string toggleName, string guardName, Panel panel,
        Vector2 at, Material guardMaterial, float? tiltDeg = null) =>
        (MakeToggle(toggleName, panel, at, tiltDeg), MakeGuard(guardName, panel, at, guardMaterial));

    private static void Knob(Panel panel, Vector2 at, float radius)
    {
        float f = panel.Face;
        panel.Black.Cylinder(new Vector3(at.x, at.y, f + .0005f), new Vector3(at.x, at.y, f - .004f), radius * 1.2f, radius * 1.2f, 20)
            .Cylinder(new Vector3(at.x, at.y, f - .004f), new Vector3(at.x, at.y, f - .013f), radius, radius * .9f, 20);
        panel.White.Box(new Vector3(at.x, at.y + radius * .45f, f - .0135f), new Vector3(.0022f, radius * .8f, .0015f));
    }

    private static void Breaker(Panel panel, Vector2 at)
    {
        float f = panel.Face;
        panel.Black.Cylinder(new Vector3(at.x, at.y, f + .0005f), new Vector3(at.x, at.y, f - .013f), .0055f, .005f, 12);
        panel.White.HollowRing(new Vector3(at.x, at.y, f - .0045f), Vector3.forward, .0055f, .0072f, .003f, 12);
    }

    private static TextMeshPro AddCaption(TMP_FontAsset font, Transform parent, string textValue, Vector3 localPos, float scale, int layer) =>
        SkylarkCockpit.CreateLabel(font, "Lbl_" + textValue, parent, textValue, localPos, scale, new Vector2(80f, 18f), 14f, UiPalette.Ink, layer);

    private void Awake()
    {
        _ = UiPalette;
        mpb = new MaterialPropertyBlock();
        lampLegends = new Dictionary<Renderer, TextMeshPro>();
        if (legendLamps != null && legendTexts != null)
            for (int i = 0; i < legendLamps.Length && i < legendTexts.Length; i++)
                if (legendLamps[i] != null) lampLegends[legendLamps[i]] = legendTexts[i];
        if (pedalL != null) pedalRestL = pedalL.localPosition;
        if (pedalR != null) pedalRestR = pedalR.localPosition;
        if (pedalPlateL != null) plateRestL = pedalPlateL.localRotation;
        if (pedalPlateR != null) plateRestR = pedalPlateR.localRotation;
        if (thumbwheel != null) thumbRest = thumbwheel.localRotation;
        if (aircraft == null) return;
        LandingGear[] allGears = aircraft.GetComponentsInChildren<LandingGear>(true);
        gears = new LandingGear[3];
        foreach (LandingGear g in allGears)
        {
            if (g.steering) gears[0] = g;
            else if (g.name.Contains("_L_") || g.name.Contains("_L")) gears[1] = g;
            else gears[2] = g;
        }
        Canopy[] canopies = aircraft.canopies;
        if (canopies != null && canopies.Length > 0) canopy = canopies[0];
        flight = aircraft.GetComponent<SkylarkFlightMode>();
        drive = aircraft.GetComponent<SkylarkDrive>();
        damage = aircraft.GetComponent<SkylarkDamage>();
        mast = aircraft.GetComponent<SkylarkMast>();
        turret = aircraft.GetComponent<SkylarkTurret>();
        navLights = aircraft.GetComponentInChildren<NavLights>(true);
        if (navLights != null)
        {
            NavLights.NavLight[] navArr = navLights.navLights;
            if (navArr != null && navArr.Length > 0) navSourceLens = navArr[0].renderer;
            // SkylarkLights binds the gear-mounted landing lamp as record 3.
            if (navArr != null && navArr.Length > 3) landingLens = navArr[3].renderer;
        }
        inputs = aircraft.GetInputs();
        BuildBootOverlay();
    }

    private static void SetEulerX(Transform part, float degrees)
    {
        if (part != null) part.localRotation = Quaternion.Euler(degrees, 0f, 0f);
    }

    private void LateUpdate()
    {
        if (aircraft == null || gearKnobLed == null) return;
        bool visible = gearKnobLed.enabled && gearKnobLed.gameObject.activeInHierarchy;
        if (consoleFloods != null)
        {
            // Night only: by day the warm floods only tinted the whole cockpit.
            LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
            bool night = level != null && WeatherViewSample.IsNightHour(Mathf.Repeat(level.timeOfDay, 24f));
            bool floodOn = night && visible && !aircraft.disabled && aircraft.Ignition && cockpitPart != null && !cockpitPart.IsDetached();
            for (int i = 0; i < consoleFloods.Length; i++)
                if (consoleFloods[i] != null && consoleFloods[i].enabled != floodOn) consoleFloods[i].enabled = floodOn;
        }
        bool isLocal = GameManager.IsLocalAircraft(aircraft);
        if (!visible && !bootSeeded && !isLocal)
        {
            if (bootCanvas != null && bootCanvas.enabled) bootCanvas.enabled = false;
            return;
        }

        float dt = Time.deltaTime;
        float udt = Time.unscaledDeltaTime;
        bool cockpitDetached = cockpitPart == null || cockpitPart.IsDetached();
        bool hasPower = !aircraft.disabled && aircraft.Ignition && !cockpitDetached;

        // Detect combat hits (cockpit HP drop or fan thrust capacity drop) to trigger brief EMI brownout + strip glitch.
        float hp = cockpitPart != null ? cockpitPart.hitPoints : 0f;
        float fanCap = damage != null ? damage.FanThrustCapacity : 1f;
        if (lastCockpitHp >= 0f && hasPower && (hp < lastCockpitHp - 1.5f || fanCap < lastFanCap - 0.05f))
        {
            float hitSev = Mathf.Clamp01(Mathf.Max((lastCockpitHp - hp) * 0.04f, (lastFanCap - fanCap) * 2.2f) + 0.35f);
            faultHoldTimer = Mathf.Max(faultHoldTimer, Mathf.Lerp(0.35f, 0.72f, hitSev));
            if (flightStrip != null) flightStrip.TriggerEmiGlitch(hitSev, faultHoldTimer);
        }
        lastCockpitHp = hp;
        lastFanCap = fanCap;
        if (faultHoldTimer > 0f) faultHoldTimer = Mathf.Max(0f, faultHoldTimer - udt);

        bool booting = false;
        BootFrameState bootState = default;
        if (bootSequence != null)
        {
            bootSequence.UseDefaultAvUiSound = visible && isLocal;
            if (!bootSeeded)
            {
                bootSeeded = true;
                if (hasPower && aircraft.speed > 20f) bootSequence.SkipToOperational();
                else if (hasPower) bootSequence.TriggerBoot();
            }
            float health01 = cockpitPart != null ? Mathf.Clamp01(hp * 0.01f) : 1f;
            float faultSev = faultHoldTimer > 0f ? Mathf.Clamp01(0.55f + 0.45f * faultHoldTimer) : 0f;
            var tel = new BootTelemetry(hasPower, cockpitDetached, health01, faultSev, AvMotion.ReducedMotion);
            bootSequence.Tick(udt, in tel);
            bootState = bootSequence.CurrentState;
            booting = !bootState.IsOperational && !bootState.IsDark;
            if (bootCanvas != null)
            {
                bool showCanvas = visible && booting;
                if (bootCanvas.enabled != showCanvas) bootCanvas.enabled = showCanvas;
            }
            if (flightStrip != null) flightStrip.SyncBootState(in bootState);
        }

        if (!visible) return;

        bool gearDown = aircraft.gearState == LandingGear.GearState.LockedExtended || aircraft.gearState == LandingGear.GearState.Extending;
        gearPos = Mathf.MoveTowards(gearPos, gearDown ? 1f : 0f, dt * 6f);
        // +x tips the lever up the plate, so gear down (gearPos 1) puts the wheel low, as on every gear handle.
        SetEulerX(gearLever, Mathf.Lerp(26f, -26f, gearPos));

        bool plane = flight != null && flight.Mode == VectorMode.Plane;
        modePos = Mathf.MoveTowards(modePos, plane ? 1f : 0f, dt * 8f);
        SetEulerX(modeSwitch, Mathf.Lerp(-26f, 26f, modePos));

        float targetDial = drive == null ? 0f : drive.Mode == DriveMode.Auto ? -42f : drive.Mode == DriveMode.Ev ? 0f : 42f;
        driveAngle = Mathf.MoveTowards(driveAngle, targetDial, dt * 240f);
        if (driveKnob != null) driveKnob.localRotation = Quaternion.Euler(0f, 0f, -driveAngle);

        bool mastUp = mast != null && mast.Deployed;
        mastPos = Mathf.MoveTowards(mastPos, mastUp ? 1f : 0f, dt * 7f);
        SetEulerX(mastGuard, Mathf.Lerp(0f, 72f, mastPos));
        SetEulerX(mastSwitch, Mathf.Lerp(26f, -26f, mastPos));

        bool armed = aircraft.weaponStations.Count > 0 && aircraft.weaponManager.currentWeaponStation == aircraft.weaponStations[0];
        armPos = Mathf.MoveTowards(armPos, armed ? 1f : 0f, dt * 8f);
        SetEulerX(armSwitch, Mathf.Lerp(26f, -26f, armPos));
        SetEulerX(masterArmGuard, Mathf.Lerp(0f, 72f, armPos));
        SetEulerX(masterArmToggle, Mathf.Lerp(26f, -26f, armPos));

        float openAmt = canopy != null ? canopy.openAmount : 0f;
        canopyPos = Mathf.MoveTowards(canopyPos, openAmt > .05f ? 1f : 0f, dt * 5f);
        SetEulerX(canopyLockHandle, canopyPos * -30f);
        SetEulerX(ecsToggle, aircraft.Ignition ? 24f : -24f);
        SetEulerX(driveToggle, drive != null && drive.Electric ? 24f : -24f);
        if (navToggle != null)
        {
            bool navOn = navSourceLens != null && navSourceLens.sharedMaterial != null && navSourceLens.sharedMaterial.name.Contains("Lit");
            SetEulerX(navToggle, navOn ? 24f : -24f);
        }

        if (inputs != null)
        {
            // Same normalized input as the native cockpit lever, including collective in drone mode.
            if (throttleIndex != null)
            {
                Transform cursor = throttleIndex.transform;
                Vector3 p = cursor.localPosition;
                p.x = Mathf.Lerp(-ThrottleHalfTravel, ThrottleHalfTravel, inputs.throttle);
                cursor.localPosition = p;
            }
            // Right rudder (positive yaw) pushes the right pedal forward (+z) and brings the left one back.
            if (pedalL != null) pedalL.localPosition = pedalRestL + new Vector3(0f, 0f, -inputs.yaw * .05f);
            if (pedalR != null) pedalR.localPosition = pedalRestR + new Vector3(0f, 0f, inputs.yaw * .05f);
            Quaternion toe = Quaternion.Euler(inputs.brake * 18f, 0f, 0f);
            if (pedalPlateL != null) pedalPlateL.localRotation = plateRestL * toe;
            if (pedalPlateR != null) pedalPlateR.localRotation = plateRestR * toe;
        }
        if (thumbwheel != null && flight != null)
            thumbwheel.localRotation = thumbRest * Quaternion.Euler(flight.Angle, 0f, 0f);

        if (turret != null)
        {
            if (lastShots >= 0 && turret.Shots > lastShots) shotFlash = .08f;
            lastShots = turret.Shots;
            if (shotFlash > 0f) shotFlash = Mathf.Max(0f, shotFlash - dt);
        }

        if (Time.unscaledTime < nextSlow && shotFlash <= 0f && !booting) return;
        nextSlow = Time.unscaledTime + (booting ? .033f : .10f);

        if (!hasPower)
        {
            SetAllDark();
            return;
        }
        if (booting && bootWaveLeds != null && bootWaveLeds.Length > 0)
        {
            int total = bootState.LedTotalCount > 0 ? bootState.LedTotalCount : 8;
            float gain = Mathf.Clamp01(bootState.EmissionGain * bootState.ScreenFlicker);
            float fillRatio = Mathf.Clamp01(bootState.LedLitCount / (float)total);
            int litCount = Mathf.RoundToInt(fillRatio * bootWaveLeds.Length);
            bool faultPhase = bootState.Phase == BootPhase.Faulted;
            powered = true;
            SetLed(throttleIndex, faultPhase ? LedRed : LedCyan, gain);
            for (int i = 0; i < bootWaveLeds.Length; i++)
            {
                bool active = i < litCount;
                float wave = 0.55f + 0.45f * Mathf.Sin((bootState.LedWavePhase * 6.283185f) - i * 0.55f);
                Color col = faultPhase ? (active ? LedRed : LedOff)
                    : active ? (i == litCount - 1 ? LedAmber : LedCyan)
                    : LedOff;
                SetLed(bootWaveLeds[i], col, active ? (0.95f * gain * wave) : 0f);
            }
            SetLed(gearKnobLed, LedOff, 0f);
            SetLed(hoverLed, bootState.Phase == BootPhase.IrisReveal ? LedCyan : LedOff, 0.8f * gain);
            SetLed(modeDrnLed, bootState.Phase >= BootPhase.SubsystemPost ? LedCyan : LedOff, 0.7f * gain);
            SetLed(modePlnLed, bootState.Phase == BootPhase.IrisReveal ? LedGreen : LedOff, 0.7f * gain);
            SetLed(c2TxLed, faultPhase ? LedRed : LedOff, faultPhase ? gain : 0f);
            SetLed(linkLed, bootState.Phase == BootPhase.IrisReveal ? LedGreen : LedOff, 0.65f * gain);
            SetLed(coilReadyLed, bootState.Phase >= BootPhase.SubsystemPost ? LedCyan : LedOff, 0.7f * gain);
            SetLed(coilLowLed, faultPhase ? LedRed : LedOff, faultPhase ? gain : 0f);
            SetKeypad(Color.Lerp(LegendDark, KeyBacklight, gain));
            return;
        }
        SetLed(throttleIndex, LedAmber, 1.65f);
        powered = true;

        bool blink = Mathf.FloorToInt(Time.unscaledTime * 3.5f) % 2 == 0;
        bool transit = aircraft.gearState == LandingGear.GearState.Extending || aircraft.gearState == LandingGear.GearState.Retracting;
        SetLed(gearKnobLed, transit ? LedRed : LedOff, transit ? 1.2f : 0f);

        if (gearWheelLeds != null)
        {
            for (int i = 0; i < gearWheelLeds.Length; i++)
            {
                bool missing = gears == null || i >= gears.Length || gears[i] == null || !gears[i].enabled && gearDown;
                Color col = missing ? LedRed : transit ? (blink ? LedAmber : LedOff) : gearDown ? LedGreen : LedOff;
                float mul = missing ? 1.1f : transit ? (blink ? 1.1f : 0f) : gearDown ? 1.1f : 0f;
                SetLed(gearWheelLeds[i], col, mul);
            }
        }
        bool hover = flight != null && (flight.Holding || aircraft.IsAutoHoverEnabled());
        SetLed(hoverLed, hover ? LedCyan : LedOff, hover ? .95f : 0f);
        bool landingLit = landingLens != null && landingLens.sharedMaterial != null && landingLens.sharedMaterial.name.Contains("Lit");
        SetLed(landingLed, landingLit ? LedGreen : LedOff, landingLit ? 1.0f : 0f);
        SetLed(modeDrnLed, !plane ? LedCyan : LedOff, !plane ? 1.0f : 0f);
        SetLed(modePlnLed, plane ? LedGreen : LedOff, plane ? 1.0f : 0f);
        SetLed(c2TxLed, mastUp ? (blink ? LedAmber : LedAmber * .35f) : LedOff, mastUp ? 1.1f : 0f);
        SetLed(linkLed, mastUp ? LedGreen : LedOff, mastUp ? .9f : 0f);

        float charge = drive != null ? drive.Charge : 0f;
        bool lowCoil = charge < SkylarkDrive.Floor;
        SetLed(coilReadyLed, lowCoil ? LedOff : LedCyan, lowCoil ? 0f : .8f);
        SetLed(coilLowLed, lowCoil && blink ? LedRed : LedOff, lowCoil && blink ? 1.1f : 0f);
        if (coilChargeLeds != null)
        {
            for (int i = 0; i < coilChargeLeds.Length; i++)
            {
                bool segLit = charge >= (i + .5f) / coilChargeLeds.Length;
                Color c = lowCoil ? (i == 0 && blink ? LedRed : LedOff)
                    : segLit ? (shotFlash > 0f ? LedCyan * 1.4f : (drive != null && drive.Electric ? LedCyan * .65f : LedCyan))
                    : LedOff;
                float mul = lowCoil ? (i == 0 && blink ? 1.2f : 0f) : segLit ? (shotFlash > 0f ? 1.6f : 1.0f) : 0f;
                SetLed(coilChargeLeds[i], c, mul);
            }
        }

        bool boost = drive != null && drive.Boost;
        bool battLow = charge < .15f;
        bool dry = drive != null && drive.Dry;
        bool canopyOpen = openAmt > .05f;
        // Same order as AnnunciatorLabels: BST, BAT, FUL, CNP.
        annCols[0] = boost ? LedAmber : LedOff;
        annCols[1] = battLow ? (blink ? LedAmber : LedOff) : LedOff;
        annCols[2] = dry ? LedAmber : LedOff;
        annCols[3] = canopyOpen ? LedRed : LedOff;
        if (annunciatorLeds != null)
            for (int i = 0; i < annunciatorLeds.Length; i++)
                SetLed(annunciatorLeds[i], annCols[i], annCols[i] != LedOff ? 1.05f : 0f);
        SetKeypad(KeyBacklight);
    }

    private void DarkenLeds(params Renderer[] leds)
    {
        if (leds == null) return;
        foreach (Renderer r in leds) SetLed(r, LedOff, 0f);
    }

    private void SetAllDark()
    {
        powered = false;
        SetLed(throttleIndex, LedOff, 0f);
        DarkenLeds(gearKnobLed, hoverLed, landingLed, modeDrnLed, modePlnLed, c2TxLed, linkLed, coilReadyLed, coilLowLed);
        DarkenLeds(gearWheelLeds);
        DarkenLeds(coilChargeLeds);
        DarkenLeds(annunciatorLeds);
        SetKeypad(LegendDark);
    }

    private void SetKeypad(Color legend)
    {
        if (keypadTexts == null) return;
        foreach (TextMeshPro key in keypadTexts)
            if (key != null && key.color != legend) key.color = legend;
    }

    private void SetLed(Renderer renderer, Color color, float emissionMultiplier)
    {
        if (renderer == null) return;
        SkylarkMeshKit.SetLamp(renderer, mpb, color == LedOff ? LedOff : color * .45f, color * emissionMultiplier);
        if (lampLegends != null && lampLegends.TryGetValue(renderer, out TextMeshPro legend) && legend != null)
            legend.color = color != LedOff ? LegendOnLamp : powered ? LegendPowered : LegendDark;
    }

    // One panel's shared meshes: plate, then dark hardware (screws, bezels, toggle bases), black knobs and white marks.
    private sealed class Panel
    {
        internal readonly Transform Frame;
        internal readonly float Face;
        internal readonly int Layer;
        internal readonly SkylarkMeshKit.Builder Hardware = new SkylarkMeshKit.Builder();
        internal readonly SkylarkMeshKit.Builder Black = new SkylarkMeshKit.Builder();
        internal readonly SkylarkMeshKit.Builder White = new SkylarkMeshKit.Builder();
        private readonly string name;

        internal Panel(string name, Transform frame, float face, int layer)
        {
            this.name = name;
            Frame = frame;
            Face = face;
            Layer = layer;
        }

        // Plate from `back` (sunk into the host surface) to the face, with a screw head in each corner.
        internal void Plate(float width, float height, float back)
        {
            SkylarkMeshKit.Part(name + "Plate", Frame, SkylarkMeshKit.PanelGrey, Layer,
                p => p.BevelBox(new Vector3(0f, 0f, (Face + back) * .5f), new Vector3(width, height, back - Face), .0012f));
            foreach (float sx in new[] { -1f, 1f })
                foreach (float sy in new[] { -1f, 1f })
                {
                    var at = new Vector3(sx * (width * .5f - .006f), sy * (height * .5f - .006f), 0f);
                    Hardware.Cylinder(at + new Vector3(0f, 0f, Face + .0005f), at + new Vector3(0f, 0f, Face - .0012f), .0028f, .0024f, 10);
                    Black.Box(at + Vector3.forward * (Face - .0013f), new Vector3(.0038f, .0008f, .0004f),
                        Quaternion.Euler(0f, 0f, sx * 32f + sy * 15f));
                }
        }

        internal void Caption(TMP_FontAsset font, string text, Vector2 at, float scale) =>
            AddCaption(font, Frame, text, new Vector3(at.x, at.y, Face - .0005f), scale, Layer);

        internal void Captions(TMP_FontAsset font, float scale, params (string text, Vector2 at)[] items)
        {
            for (int i = 0; i < items.Length; i++) Caption(font, items[i].text, items[i].at, scale);
        }

        internal void Finish()
        {
            if (!Hardware.IsEmpty) Hardware.Attach(name + "Hardware", Frame, SkylarkMeshKit.DarkAlloy, Layer);
            if (!Black.IsEmpty) Black.Attach(name + "Knobs", Frame, SkylarkMeshKit.KnobBlack, Layer);
            if (!White.IsEmpty) White.Attach(name + "Marks", Frame, SkylarkMeshKit.ConsoleWhite, Layer, false);
        }
    }
}

internal sealed class SkylarkFlightStrip : MonoBehaviour
{
    private static Material glassMaterial, bezelMaterial;
    private static Mesh glassMesh;

    private static bool paletteCached;
    private static CockpitThemePalette stripPalette;
    private static Color Normal;
    private static Color Standby;
    private static Color Caution;
    private static Color Danger;
    private static Color DarkTrack;
    private static readonly string[] Cells = { "Flight", "Height", "Climb", "Battery" };
    private const float Pitch = .151f, BarWidth = .104f, BarLeft = 1.5f * Pitch - .5f * BarWidth;
    private const float StripW = 596f, StripH = 118f;

    private static CockpitThemePalette Palette
    {
        get
        {
            if (!paletteCached)
            {
                paletteCached = true;
                stripPalette = CockpitThemePalette.Resolve(CockpitThemePreset.SkylarkEvtol);
                Normal = stripPalette.Accent;
                Standby = stripPalette.Ink;
                Caution = stripPalette.Caution;
                Danger = stripPalette.Danger;
                DarkTrack = stripPalette.Ground;
            }
            return stripPalette;
        }
    }

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private UnitPart cockpit;
    [SerializeField] private MeshRenderer housing;
    [SerializeField] private TextMeshPro[] readouts;
    [SerializeField] private Transform batteryBar;
    [SerializeField] private MeshRenderer batteryBarRenderer;
    private MaterialPropertyBlock barBlock;
    private SkylarkFlightMode flight;
    private SkylarkDrive drive;
    private SkylarkDamage damage;
    private Canvas stripCanvas;
    private CanvasGroup stripGroup;
    private AvFrame stripFrame;
    private ScanlineSweepOverlay scanlineOverlay;
    private AnimatedSynopticGraphic ductSynoptic;
    private AnimatedBarGauge evPackGauge;
    private AnimatedBarGauge coilGauge;
    private AnimatedRadarSweep c2PulseRing;
    private AlertPulseDriver alertPulse;
    private EmiGlitchOverlay emiOverlay;
    private TextMeshProUGUI synopticTag;
    private TextMeshProUGUI coilTag;
    private TextMeshProUGUI c2Tag;
    private TextMeshProUGUI packTag;
    private SpringDamper batterySpring = new SpringDamper(0f);
    private float nextSample, bootGain = 1f, bootFlicker = 1f;
    private int angleShown = -1, chargeShown = -1, packTenths = -1, heightShown = -1, climbShown = int.MinValue;
    private string modeShown, driveShown, packHeader;
    private bool dark, cautionShown, bootHidden;

    internal void SyncBootState(in BootFrameState state)
    {
        bootHidden = state.IsDark || state.Phase == BootPhase.PowerSurge || state.Phase == BootPhase.SilhouetteScan;
        bootGain = state.IsOperational ? 1f : Mathf.Clamp01(state.IrisReveal01 * 0.85f + state.EmissionGain * 0.15f);
        bootFlicker = state.IsOperational ? 1f : Mathf.Clamp01(state.ScreenFlicker);
    }

    internal void TriggerEmiGlitch(float severity01, float duration)
    {
        if (emiOverlay != null)
            emiOverlay.TriggerGlitch(severity01, duration, (uint)(Time.frameCount * 2654435761u));
    }

    internal static SkylarkFlightStrip Install(Aircraft aircraft, UnitPart cockpit, Transform bay)
    {
        if (GameManager.IsHeadless) return null;
        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        TMP_FontAsset font = AvType.Face(AvFace.Mono);
        if (lit == null || font == null) return null;

        var panel = new GameObject("SkylarkFlightStrip", typeof(MeshFilter), typeof(MeshRenderer), typeof(SkylarkFlightStrip));
        Transform mount = panel.transform;
        mount.SetParent(bay, false);
        mount.localScale = Vector3.one * .78f;
        int layer = panel.layer = bay.gameObject.layer;
        panel.GetComponent<MeshFilter>().sharedMesh = MakeGlass();
        var surface = panel.GetComponent<MeshRenderer>();
        CockpitThemePalette pal = Palette;
        if (glassMaterial == null)
        {
            glassMaterial = Finish(lit, "Skylark anti-glare instrument glass", pal.Ground, .12f);
            glassMaterial.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            glassMaterial.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
        }
        if (bezelMaterial == null) bezelMaterial = Finish(lit, "Skylark graphite bezel", pal.Surface, .24f);
        surface.sharedMaterial = glassMaterial;
        surface.shadowCastingMode = ShadowCastingMode.Off;
        SkylarkMeshKit.Part("FlightStripBezel", mount, bezelMaterial, layer,
            b => b.Bezel(new Vector3(0f, 0f, -.0015f), new Vector2(.620f, .144f), new Vector2(.596f, .118f), .027f, .010f, .002f, 5), castShadows: false);

        var strip = panel.GetComponent<SkylarkFlightStrip>();
        strip.aircraft = aircraft;
        strip.cockpit = cockpit;
        strip.housing = surface;
        strip.readouts = new TextMeshPro[Cells.Length];
        // Positioned cleanly in the upper 74 px band so the lower 44 px hosts the live animated SkylarkEvtol strip widgets.
        for (int i = 0; i < strip.readouts.Length; i++)
            strip.readouts[i] = SkylarkCockpit.CreateLabel(font, Cells[i], mount, string.Empty,
                new Vector3((i - 1.5f) * Pitch, .022f, -.0132f), .00175f, new Vector2(84f, 40f), 17f, Normal, layer);

        SkylarkMeshKit.Part("FlightStripTrim", mount, SkylarkMeshKit.DarkAlloy, layer, trim =>
        {
            for (int d = 0; d < 3; d++)
                trim.Box(new Vector3((d - 1f) * Pitch, .020f, -.0126f), new Vector3(.0022f, .056f, .002f));
            trim.Box(new Vector3(0f, -.010f, -.0126f), new Vector3(.588f, .0018f, .0015f));
            trim.Box(new Vector3(1.5f * Pitch, -.052f, -.0126f), new Vector3(BarWidth, .004f, .0008f));
            trim.Box(new Vector3(BarLeft + SkylarkDrive.Floor * BarWidth, -.0555f, -.0126f), new Vector3(.002f, .005f, .0008f));
            foreach (float cx in new[] { -.298f, .298f })
                foreach (float cy in new[] { -.064f, .064f })
                    trim.Cylinder(new Vector3(cx, cy, -.016f), new Vector3(cx, cy, -.013f), .004f, .004f, 12);
        }, castShadows: false);

        Transform bar = SkylarkMeshKit.Part("FlightStripBattBar", mount, new Vector3(BarLeft, -.052f, -.0137f),
            Quaternion.identity, Vector3.one, SkylarkMeshKit.LampBase, layer,
            b => b.Box(new Vector3(.5f * BarWidth, 0f, 0f), new Vector3(BarWidth, .0038f, .001f)), castShadows: false);
        strip.batteryBar = bar;
        strip.batteryBarRenderer = bar.GetComponent<MeshRenderer>();
        return strip;
    }

    private static Material Finish(Shader shader, string name, Color color, float smoothness)
    {
        var material = new Material(shader) { name = name, hideFlags = HideFlags.DontUnloadUnusedAsset };
        material.SetOverrideTag("RenderType", "Opaque");
        material.renderQueue = (int)RenderQueue.Geometry;
        material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
        material.mainTexture = Texture2D.whiteTexture;
        if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", Texture2D.whiteTexture);
        material.SetColor("_BaseColor", color);
        if (material.HasProperty("_Color")) material.SetColor("_Color", color);
        if (material.HasProperty("_EmissionColor")) material.SetColor("_EmissionColor", Color.black);
        material.SetFloat("_Smoothness", smoothness);
        if (material.HasProperty("_Surface")) material.SetFloat("_Surface", 0f);
        if (material.HasProperty("_Blend")) material.SetFloat("_Blend", 0f);
        if (material.HasProperty("_AlphaClip")) material.SetFloat("_AlphaClip", 0f);
        if (material.HasProperty("_SrcBlend")) material.SetFloat("_SrcBlend", (float)BlendMode.One);
        if (material.HasProperty("_DstBlend")) material.SetFloat("_DstBlend", (float)BlendMode.Zero);
        if (material.HasProperty("_ZWrite")) material.SetFloat("_ZWrite", 1f);
        if (material.HasProperty("_Cull")) material.SetFloat("_Cull", (float)CullMode.Back);
        if (material.HasProperty("_EnvironmentReflections")) material.SetFloat("_EnvironmentReflections", 0f);
        material.DisableKeyword("_EMISSION");
        material.DisableKeyword("_NORMALMAP");
        material.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
        material.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
        return material;
    }

    // Glass face only, set back 3 mm behind the bezel lip and a little larger than its opening; this renderer is the
    // strip's visibility probe, so it stays on the SkylarkFlightStrip object.
    private static Mesh MakeGlass()
    {
        if (glassMesh != null) return glassMesh;
        const float x = .301f, y = .061f, z = -.012f;
        glassMesh = new Mesh
        {
            name = "Skylark flight strip glass",
            hideFlags = HideFlags.DontUnloadUnusedAsset,
            vertices = new[] { new Vector3(-x, -y, z), new Vector3(x, -y, z), new Vector3(x, y, z), new Vector3(-x, y, z) },
            normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back },
            uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up },
            triangles = new[] { 0, 3, 2, 0, 2, 1 }
        };
        glassMesh.RecalculateTangents();
        return glassMesh;
    }

    private void Start()
    {
        if (aircraft == null) return;
        flight = aircraft.GetComponent<SkylarkFlightMode>();
        drive = aircraft.GetComponent<SkylarkDrive>();
        damage = aircraft.GetComponent<SkylarkDamage>();
        barBlock = new MaterialPropertyBlock();
        BuildStripCanvas();
    }

    // Builds the animated SkylarkEvtol strip canvas at runtime inside the FlightStripBezel opening (596x118 px).
    // Uses zero raw literal colors, >= 11px AvTextRole labels, zero LayoutGroups, and zero per-frame allocations.
    private void BuildStripCanvas()
    {
        if (stripCanvas != null || Application.isBatchMode || GameManager.IsHeadless) return;
        CockpitThemePalette pal = Palette;
        CockpitThemeSpec spec = CockpitThemeCatalog.Get(CockpitThemePreset.SkylarkEvtol);

        var go = new GameObject("BS_Skylark_StripCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup));
        go.layer = gameObject.layer;
        var rt = (RectTransform)go.transform;
        rt.SetParent(transform, false);
        rt.SetLocalPositionAndRotation(new Vector3(0f, 0f, -.0123f), Quaternion.identity);
        rt.sizeDelta = new Vector2(StripW, StripH);
        rt.localScale = Vector3.one * .001f;

        stripCanvas = go.GetComponent<Canvas>();
        stripCanvas.renderMode = RenderMode.WorldSpace;
        stripCanvas.overrideSorting = true;
        stripCanvas.sortingOrder = 2;

        stripGroup = go.GetComponent<CanvasGroup>();
        stripGroup.interactable = false;
        stripGroup.blocksRaycasts = false;

        stripFrame = AvFrame.Add(rt, "StripGround", default);
        stripFrame.TacticalCut = 6f;
        stripFrame.Stroke = 1.4f;
        stripFrame.Shade = 0.04f;
        stripFrame.Paint(pal.Ground.WithAlpha(0.92f), pal.Frame.WithAlpha(0.75f));
        AvLay.Fill(stripFrame.rectTransform);

        CornerBracketsGraphic brackets = CornerBracketsGraphic.Create(rt, "StripBrackets", 8f, 1.5f, pal.Accent.WithAlpha(0.8f));
        AvLay.Fill(brackets.rectTransform, 1.5f);

        Image alertGlow = AvLay.Solid(rt, "StripAlertGlow", pal.Caution.WithAlpha(0f));
        AvLay.Fill(alertGlow.rectTransform);
        alertPulse = new AlertPulseDriver(stripFrame, alertGlow, in pal);

        // Lower 44 px animated telemetry band (y from bottom = 6..48 inside the bezel):
        // 1. Quad tilt-duct vectoring & stealth-signature synoptic (left: x = 10..158)
        ductSynoptic = AnimatedSynopticGraphic.Create(rt, "DuctSynoptic");
        AvLay.Place(ductSynoptic.rectTransform, 10f, StripH - 46f, 148f, 40f);
        SeedSynopticFrame(in pal);
        synopticTag = AircraftCockpitUiKit.MakeLabel(rt, "SynTag", AvTextRole.Micro, "QUAD", pal.Dim, TextAlignmentOptions.MidlineLeft);
        AvLay.Place(synopticTag.rectTransform, 14f, StripH - 46f, 52f, 14f);

        // 2. Coil / Thermal spring-damped thrust ribbon (center-left: x = 172..298)
        coilTag = AircraftCockpitUiKit.MakeLabel(rt, "CoilTag", AvTextRole.Micro, "COIL / EM", pal.Dim, TextAlignmentOptions.MidlineLeft);
        AvLay.Place(coilTag.rectTransform, 172f, StripH - 45f, 126f, 15f);
        coilGauge = AnimatedBarGauge.Create(rt, "CoilGauge", in pal, thrustRibbon: true, vertical: false);
        coilGauge.WarningStart01 = 0.72f;
        coilGauge.DangerStart01 = 0.90f;
        AvLay.Place(coilGauge.rectTransform, 172f, StripH - 26f, 126f, 14f);

        // 3. C2 Mast datalink pulse ring + state tag (center-right: x = 314..426)
        c2PulseRing = AnimatedRadarSweep.Create(rt, "C2PulseRing", in pal, cyclesPerSecond: 0.65f);
        c2PulseRing.RangeRings = 2;
        c2PulseRing.AzimuthTicks = 8;
        c2PulseRing.TrailSpan01 = 0.32f;
        AvLay.Place(c2PulseRing.rectTransform, 314f, StripH - 45f, 36f, 36f);
        c2Tag = AircraftCockpitUiKit.MakeLabel(rt, "C2Tag", AvTextRole.Micro, "C2 STW", pal.Dim, TextAlignmentOptions.MidlineLeft);
        AvLay.Place(c2Tag.rectTransform, 356f, StripH - 36f, 76f, 18f);

        // 4. EV Battery Pack spring-damped segmented gauge w/ peak-hold tick (right: x = 446..584)
        packTag = AircraftCockpitUiKit.MakeLabel(rt, "PackTag", AvTextRole.Micro, "EV / HV", pal.Dim, TextAlignmentOptions.MidlineLeft);
        AvLay.Place(packTag.rectTransform, 446f, StripH - 45f, 138f, 15f);
        evPackGauge = AnimatedBarGauge.Create(rt, "EvPackGauge", in pal, thrustRibbon: false, vertical: false);
        evPackGauge.Segments = 12;
        evPackGauge.SegmentGap = 2f;
        evPackGauge.WarningStart01 = 0.75f;
        evPackGauge.DangerStart01 = 0.92f;
        AvLay.Place(evPackGauge.rectTransform, 446f, StripH - 26f, 138f, 14f);

        scanlineOverlay = ScanlineSweepOverlay.Create(rt, "StripScanlines", StripH, spec.ScanlinePeriod, spec.ScanlineAlpha, pal.Primary);
        emiOverlay = EmiGlitchOverlay.Create(rt, "StripEmiGlitch", in pal);
    }

    private void SeedSynopticFrame(in CockpitThemePalette pal)
    {
        if (ductSynoptic == null) return;
        Color frame = pal.Hairline.WithAlpha(0.85f);
        Color accent = pal.Accent.WithAlpha(0.90f);
        // Faceted VS-4 Skylark side/top vector skeleton in normalized [0..1] mini-pod coords.
        ductSynoptic.SetLine(0, new Vector2(0.18f, 0.50f), new Vector2(0.84f, 0.50f), 1.6f, frame); // fuselage spine
        ductSynoptic.SetLine(1, new Vector2(0.84f, 0.50f), new Vector2(0.94f, 0.48f), 1.4f, accent); // nose cone
        ductSynoptic.SetLine(2, new Vector2(0.24f, 0.50f), new Vector2(0.15f, 0.80f), 1.4f, frame); // V-tail fin
        ductSynoptic.SetLine(3, new Vector2(0.56f, 0.50f), new Vector2(0.46f, 0.72f), 1.4f, frame); // wing root spar
        ductSynoptic.SetLine(4, new Vector2(0.72f, 0.50f), new Vector2(0.70f, 0.34f), 1.2f, frame); // canard mount
    }

    private void LateUpdate()
    {
        if (housing == null || !housing.enabled)
        {
            if (stripCanvas != null && stripCanvas.enabled) stripCanvas.enabled = false;
            return;
        }
        bool offline = aircraft == null || cockpit == null || flight == null || drive == null
            || aircraft.disabled || !aircraft.Ignition || cockpit.IsDetached();
        float dt = Time.deltaTime;
        float udt = Time.unscaledDeltaTime;

        if (stripCanvas != null)
        {
            bool showCanvas = !offline && !bootHidden;
            if (stripCanvas.enabled != showCanvas) stripCanvas.enabled = showCanvas;
            if (showCanvas && stripGroup != null)
                stripGroup.alpha = Mathf.Clamp01(bootGain * bootFlicker);
        }

        if (offline || bootHidden)
        {
            if (!dark)
            {
                for (int i = 0; i < readouts.Length; i++)
                    if (readouts[i] != null) readouts[i].text = string.Empty;
                batteryBar.localScale = Vector3.zero;
                SkylarkMeshKit.SetLamp(batteryBarRenderer, barBlock, DarkTrack, Color.black);
                if (alertPulse != null) alertPulse.Clear();
            }
            dark = true;
            return;
        }

        // Smooth animated widgets every visible frame (zero GC allocs).
        if (stripCanvas != null && stripCanvas.enabled)
            UpdateAnimatedStrip(dt, udt);

        if (!dark && Time.unscaledTime < nextSample) return;
        nextSample = Time.unscaledTime + .15f;

        string modeText = flight.Holding ? "HOLD" : flight.DroneArmed ? "BRAKE" : SkylarkFlightMode.Name(flight.Mode);
        int angle = Mathf.RoundToInt(flight.Angle);
        if (dark || modeShown != modeText || angleShown != angle)
            Write(0, "FANS " + angle + "°", modeText, flight.DroneArmed ? Caution : Normal);

        // Show tenths on approach. At cruising heights and rates whole units keep even long values inside the glass.
        Rigidbody body = aircraft.CockpitRB();
        int height = Quantize(Mathf.Max(0f, aircraft.radarAlt));
        int climb = body != null ? Quantize(body.linearVelocity.y) : int.MinValue;
        if (dark || heightShown != height) Write(1, "AGL M", Reading(height, false), Standby);
        if (dark || climbShown != climb) Write(2, "VERT M/S", body != null ? Reading(climb, true) : "---", Normal);

        int charge = Mathf.RoundToInt(drive.Charge * 100f);
        int tenths = drive.Charge < .1f ? Mathf.RoundToInt(drive.Charge * 1000f) : 100;
        bool noTurbine = drive.Dry || (damage != null && damage.EngineLost);
        string power = drive.Electric ? "EV" : noTurbine ? "DRY" : drive.Boost ? "BST" : "HYB";
        string header = drive.Electric ? noTurbine ? "EV ONLY" : "EV PACK"
            : noTurbine ? "NO DRIVE" : drive.Boost ? "BOOST" : "HYBRID";
        bool caution = drive.Boost || drive.Charge <= SkylarkDrive.Floor;
        if (dark || chargeShown != charge || driveShown != power || packHeader != header
            || cautionShown != caution || packTenths != tenths)
        {
            string percent = tenths < 100 ? Reading(tenths, false) : charge.ToString();
            Color barColor = caution ? Caution : Normal;
            Write(3, header, percent + "%", barColor);
            SkylarkMeshKit.SetLamp(batteryBarRenderer, barBlock, barColor * .35f, barColor * .95f);
        }
        modeShown = modeText;
        angleShown = angle;
        heightShown = height;
        climbShown = climb;
        chargeShown = charge;
        driveShown = power;
        packTenths = tenths;
        packHeader = header;
        cautionShown = caution;
        dark = false;
    }

    private void UpdateAnimatedStrip(float dt, float udt)
    {
        CockpitThemePalette pal = Palette;
        float demand = drive.ThrustDemand;
        float charge = Mathf.Clamp01(drive.Charge);
        float mastAmt = drive.MastDeployAmount;
        bool mastUp = drive.MastDeployed;
        bool silent = drive.Electric;
        bool boost = drive.Boost;
        bool dry = drive.Dry;
        bool lowBatt = charge < 0.15f;
        bool fanLost = damage != null && damage.FanThrustCapacity < 0.99f;

        // Smooth physical battery bar with spring damping.
        batterySpring.Step(charge, dt, 10f, 0.88f);
        float smoothFill = Mathf.Clamp01(batterySpring.Value);
        if (charge <= 0.001f && smoothFill < 0.01f) smoothFill = 0f;
        if (batteryBar != null && Mathf.Abs(batteryBar.localScale.x - smoothFill) > 0.001f)
            batteryBar.localScale = new Vector3(smoothFill, 1f, 1f);

        // 1. Quad tilt-duct live vectoring diagram (0° cruise -> 90° hover -> 170° fan brake).
        if (ductSynoptic != null)
        {
            float tiltAngle = flight.Angle; // 0 = forward aft thrust, 90 = downward hover thrust, 170 = reverse brake
            // Map to AnimatedSynopticGraphic AngleDeg: 0° = down (-Y), -90° = left (-X aft), +90° = right (+X fwd).
            float nozzleDeg = tiltAngle - 90f;
            float flHp = damage != null ? damage.FanHealth(0) : 1f;
            float frHp = damage != null ? damage.FanHealth(1) : 1f;
            float rlHp = damage != null ? damage.FanHealth(2) : 1f;
            float rrHp = damage != null ? damage.FanHealth(3) : 1f;
            Color liveCol = boost ? pal.Caution : silent ? pal.Accent : pal.Primary;

            ductSynoptic.SetVectorNozzle(0, new Vector2(0.70f, 0.44f), 9f, 3.2f, nozzleDeg, flHp > 0f ? demand * flHp : 0f, flHp <= 0f ? Danger : liveCol);
            ductSynoptic.SetVectorNozzle(1, new Vector2(0.76f, 0.54f), 8f, 2.8f, nozzleDeg, frHp > 0f ? demand * frHp : 0f, frHp <= 0f ? Danger : liveCol);
            ductSynoptic.SetVectorNozzle(2, new Vector2(0.32f, 0.44f), 9f, 3.2f, nozzleDeg, rlHp > 0f ? demand * rlHp : 0f, rlHp <= 0f ? Danger : liveCol);
            ductSynoptic.SetVectorNozzle(3, new Vector2(0.38f, 0.54f), 8f, 2.8f, nozzleDeg, rrHp > 0f ? demand * rrHp : 0f, rrHp <= 0f ? Danger : liveCol);

            // C2 mast deploy line & halo pulse.
            float mastTopY = Mathf.Lerp(0.56f, 0.90f, mastAmt);
            Color mastCol = mastUp ? pal.Caution : pal.Dim.WithAlpha(0.55f);
            ductSynoptic.SetLine(5, new Vector2(0.46f, 0.52f), new Vector2(0.46f, mastTopY), 1.8f, mastCol);
            ductSynoptic.SetGlowHalo(0, new Vector2(0.46f, mastTopY), 7f, 4.0f, mastUp ? 0.9f : 0f, pal.Caution);

            // Silent-running low-signature pulse vs full hybrid/boost signature ring.
            ductSynoptic.SetRcsPulse(0, new Vector2(0.54f, 0.50f), 11f, silent ? 0.22f : boost ? 0.95f : 0.55f, silent ? pal.Accent : boost ? pal.Caution : pal.Primary);
            ductSynoptic.Step(dt);
        }

        if (synopticTag != null)
            AvBind.Text(synopticTag, silent ? "SILENT" : boost ? "BOOST" : "QUAD");

        // 2. Coil / Thermal spring-damped ribbon & EV Pack spring-damped segmented bar.
        if (coilGauge != null)
        {
            float coilTarget = Mathf.Clamp01(charge * (boost ? 1f : 0.92f));
            coilGauge.FillColor = boost ? pal.Caution : pal.Accent;
            coilGauge.Step(coilTarget, dt);
        }
        if (evPackGauge != null)
        {
            // Display charge directly (invert caution/danger zones by tinting when low!).
            evPackGauge.FillColor = lowBatt ? pal.Danger : dry ? pal.Caution : pal.Ready;
            evPackGauge.Step(charge, dt);
        }

        // 3. C2 Mast live datalink pulse ring.
        if (c2PulseRing != null)
        {
            c2PulseRing.SweepColor = mastUp ? pal.Ready : pal.Dim.WithAlpha(0.35f);
            c2PulseRing.Step(mastUp ? dt : dt * 0.25f);
            if (mastUp)
                c2PulseRing.SetBlip(0, (Time.time * 0.08f) % 1f, 0.52f, AlertSeverity.Nominal, lockBracket: true);
            else
                c2PulseRing.ClearBlip(0);
        }
        if (c2Tag != null)
        {
            string tag = mastUp ? "C2 LIVE" : mastAmt > 0.05f ? "C2 MOV" : "C2 STW";
            AvBind.Text(c2Tag, tag);
            c2Tag.color = mastUp ? pal.Ready : mastAmt > 0.05f ? pal.Caution : pal.Dim;
        }

        // 4. Master caution/danger breathing glow + scanline sweep + EMI glitch decay.
        if (alertPulse != null)
        {
            AlertSeverity sev = (dry && lowBatt) || fanLost ? AlertSeverity.Danger
                : (lowBatt || boost || dry) ? AlertSeverity.Caution
                : AlertSeverity.Nominal;
            alertPulse.SetSeverity(sev);
            alertPulse.Step(udt);
        }
        if (scanlineOverlay != null) scanlineOverlay.Step(udt);
        if (emiOverlay != null) emiOverlay.Step(udt);
    }

    private static int Quantize(float value) =>
        Mathf.Abs(value) < 100f ? Mathf.RoundToInt(value * 10f) : Mathf.RoundToInt(value) * 10;

    private static string Reading(int tenths, bool signed)
    {
        string format = Mathf.Abs(tenths) < 1000 ? signed ? "+0.0;-0.0;0.0" : "0.0" : signed ? "+0;-0;0" : "0";
        return (tenths * .1f).ToString(format, CultureInfo.InvariantCulture);
    }

    private void Write(int index, string header, string value, Color color)
    {
        readouts[index].color = color;
        // 68% of 17px = 11.56px, staying strictly above AvTypeScale.Floor (11px).
        readouts[index].text = "<size=68%>" + header + "</size>\n" + value;
    }

}

internal static class SkylarkStatusDisplay
{
    private static readonly Dictionary<string, Sprite> sprites = new Dictionary<string, Sprite>();
    internal static int BoundParts { get; private set; }

    internal static void RefitStores(Aircraft aircraft, Cockpit cockpit)
    {
        if (GameManager.IsHeadless) return;
        GameObject source = cockpit.tacScreenUIPrefab;
        if (source == null || source.GetComponentInChildren<PylonIndicator>(true) == null) return;
        Texture2D texture = AssetStore.Texture("BoscaliSummer.Skylark.FrontProfile.png", maxBytes: 1024 * 1024);
        if (texture == null) return;

        GameObject display = Object.Instantiate(source, aircraft.transform.parent);
        display.name = "BS_Skylark_TacScreen";
        PylonIndicator indicator = display.GetComponentInChildren<PylonIndicator>(true);
        Image profile = indicator.GetComponent<Image>();
        PylonIndicator.PylonElementSet[] oldSets = indicator.pylonElementSets;
        HardpointSet[] stations = aircraft.weaponManager.hardpointSets;
        if (profile == null || oldSets == null || stations == null)
        {
            Object.DestroyImmediate(display);
            return;
        }
        profile.sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect);
        profile.sprite.name = "BS_Skylark_StoresProfile";
        profile.color = Color.white;
        profile.preserveAspect = true;

        // The extra wing stations need independent indicators so the native MFD can update every station.
        var sets = new PylonIndicator.PylonElementSet[stations.Length];
        Image markerStyle = null;
        for (int i = oldSets.Length - 1; i >= 0; i--)
        {
            if (oldSets[i] != null && oldSets[i].pylonImages != null && oldSets[i].pylonImages.Length > 0 && oldSets[i].pylonImages[0] != null)
            {
                markerStyle = oldSets[i].pylonImages[0];
                break;
            }
        }
        for (int i = 0; i < sets.Length; i++)
        {
            PylonIndicator.PylonElementSet set = i < oldSets.Length ? oldSets[i] : NewStationMarker(profile, markerStyle, i);
            Image[] markers = set.pylonImages;
            sets[i] = set;
            Vector3 location = aircraft.transform.InverseTransformPoint(stations[i].hardpoints[0].transform.position);

            float x = -location.x * 47f / SkylarkTemplate.Scale;
            if (Mathf.Abs(x) < 1f) x = i == 0 ? -10f : 10f;
            foreach (Image marker in markers)
            {
                marker.rectTransform.anchoredPosition = new Vector2(x, -46f);
                marker.rectTransform.sizeDelta = new Vector2(11f, 8f);
            }
        }
        for (int i = stations.Length; i < oldSets.Length; i++)
        {
            foreach (Image marker in oldSets[i].pylonImages) marker.gameObject.SetActive(false);
            foreach (TextMeshProUGUI label in oldSets[i].pylonTexts) label.gameObject.SetActive(false);
        }
        indicator.pylonElementSets = sets;
        AircraftCockpitUiKit.NumberStations(stations, sets.Length);
        SkylarkTacticalVector.Install(display);
        cockpit.tacScreenUIPrefab = display;
    }

    private static PylonIndicator.PylonElementSet NewStationMarker(Image profile, Image style, int index)
    {
        var go = new GameObject("SkylarkStation" + (index + 1), typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        Image marker = go.GetComponent<Image>();
        go.layer = style != null ? style.gameObject.layer : profile.gameObject.layer;
        marker.rectTransform.SetParent(style != null ? style.transform.parent : profile.rectTransform, false);
        if (style != null)
        {
            marker.rectTransform.anchorMin = style.rectTransform.anchorMin;
            marker.rectTransform.anchorMax = style.rectTransform.anchorMax;
            marker.rectTransform.pivot = style.rectTransform.pivot;
            marker.sprite = style.sprite;
            marker.type = style.type;
            marker.color = style.color;
            marker.material = style.material;
        }
        marker.raycastTarget = false;
        return new PylonIndicator.PylonElementSet { pylonImages = new[] { marker }, pylonTexts = Array.Empty<TextMeshProUGUI>() };
    }

    internal static void Refit(Aircraft aircraft, AircraftParameters parameters, Dictionary<string, Transform> nodes)
    {
        Sprite outline = LoadSprite("BS_Skylark_Status", true);

        UnitPart[] rawParts = aircraft.GetComponentsInChildren<UnitPart>(true);
        var parts = new List<UnitPart>(rawParts.Length);
        var masks = new Dictionary<UnitPart, Sprite>(rawParts.Length);
        for (int i = 0; i < rawParts.Length; i++)
        {
            UnitPart part = rawParts[i];
            if (part.name == "nozzle_main") continue;
            parts.Add(part);
            // The right intake (elevator_R) has no mask of its own; it gets the left intake's, mirrored below.
            masks[part] = LoadSprite("BS_Skylark_Status_" + (part.name == "elevator_R" ? "cockpit_R" : part.name), true);
        }
        if (parameters.StatusDisplay == null) throw new InvalidOperationException("Native status display is unavailable.");

        GameObject prefab = Object.Instantiate(parameters.StatusDisplay, aircraft.transform.parent);
        prefab.name = "BS_Skylark_StatusDisplay";
        StatusDisplay status = prefab.GetComponent<StatusDisplay>();
        Image background = status.aircraftBackground;
        var oldParts = status.statusDisplays;
        var thresholds = new Dictionary<string, float>(oldParts.Count);
        var seenImages = new HashSet<Image>();
        for (int i = 0; i < oldParts.Count; i++)
        {
            Image image = oldParts[i].partImage;
            if (image == null) continue;
            if (!thresholds.ContainsKey(image.name)) thresholds.Add(image.name, oldParts[i].redStatusThreshold);
            if (image != background && seenImages.Add(image)) Object.DestroyImmediate(image.gameObject);
        }
        background.sprite = outline;
        background.preserveAspect = true;
        background.raycastTarget = false;
        var displays = new List<PartStatusDisplay>();
        foreach (UnitPart part in parts)
        {
            Sprite mask = masks[part];
            GameObject go = new GameObject(part.name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.transform.SetParent(background.transform.parent, false);
            RectTransform rect = (RectTransform)go.transform, source = background.rectTransform;
            rect.anchorMin = source.anchorMin; rect.anchorMax = source.anchorMax; rect.pivot = source.pivot;
            rect.sizeDelta = source.sizeDelta; rect.anchoredPosition3D = source.anchoredPosition3D;
            rect.localRotation = source.localRotation; rect.localScale = source.localScale;
            if (part.name == "elevator_R")
            {
                // The outline is symmetric about its drawn square's centre; the shift keeps that centre fixed for any native pivot.
                rect.localScale = new Vector3(-source.localScale.x, source.localScale.y, source.localScale.z);
                rect.anchoredPosition3D += source.localRotation * Vector3.right * ((1f - 2f * source.pivot.x) * Mathf.Min(source.rect.width, source.rect.height) * source.localScale.x);
            }
            rect.SetSiblingIndex(background.transform.GetSiblingIndex() + 1 + displays.Count);
            Image image = go.GetComponent<Image>();
            image.sprite = mask; image.preserveAspect = true; image.raycastTarget = false;
            image.color = new Color(1f, 1f, 0f, 0f);
            displays.Add(new PartStatusDisplay
            {
                partImage = image, redStatusThreshold = thresholds.TryGetValue(part.name, out float threshold) ? threshold : 30f,
                displayCondition = 1f
            });
        }
        status.statusDisplays = displays;
        parameters.StatusDisplay = prefab;
        BoundParts = displays.Count;
        Sprite map = LoadSprite("BS_Skylark_Icon", false);
        if (map != null)
        {
            ((Unit)aircraft).definition.mapIcon = map;
            ((Unit)aircraft).definition.mapOrient = true;
        }
    }

    private static Sprite LoadSprite(string name, bool required)
    {
        if (sprites.TryGetValue(name, out Sprite cached) && cached != null) return cached;
        Texture2D texture = SkylarkTemplate.LoadTexture(name.ToLowerInvariant() + ".png");
        if (texture == null)
        {
            if (required) throw new InvalidOperationException("Skylark status artwork is missing: " + name);
            return null;
        }
        Sprite sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect);
        sprite.name = name; sprite.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return sprites[name] = sprite;
    }
}

internal sealed class SkylarkTacticalVector : MonoBehaviour
{
    [SerializeField] private TextMeshProUGUI label;
    [SerializeField] private TextMeshProUGUI motion;
    private Aircraft aircraft;
    private SkylarkFlightMode flight;
    private VectorMode shownMode;
    private int shownAngle = -1;
    private string caption;
    private float nextMotion;
    private int first = int.MinValue, second = int.MinValue;

    internal static void Install(GameObject display)
    {
        NozzleGauge gauge = display.GetComponentInChildren<NozzleGauge>(true);
        if (gauge == null) return;
        TextMeshProUGUI label = gauge.label;
        if (label == null) return;
        var vector = gauge.gameObject.AddComponent<SkylarkTacticalVector>();
        vector.label = label;
        // Keep the new rows on the cloned Skylark page, inheriting its tint, scale and page visibility.
        var go = new GameObject("SkylarkMotion", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        go.layer = label.gameObject.layer;
        TextMeshProUGUI motion = vector.motion = go.GetComponent<TextMeshProUGUI>();
        RectTransform rect = motion.rectTransform;
        rect.SetParent(label.rectTransform, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.up;
        rect.anchoredPosition = new Vector2(8.35f, -1.45f) * label.fontSize;
        rect.sizeDelta = new Vector2(13f, 4f) * label.fontSize;
        motion.font = label.font;
        motion.fontSharedMaterial = label.fontSharedMaterial;
        motion.fontSize = label.fontSize * 1.45f;
        motion.color = label.color;
        motion.alignment = TextAlignmentOptions.TopLeft;
        motion.textWrappingMode = TextWrappingModes.NoWrap;
        motion.raycastTarget = false;
        motion.text = string.Empty;
    }

    internal void Bind(Aircraft owner)
    {
        aircraft = owner;
        flight = owner.GetComponent<SkylarkFlightMode>();
    }

    internal void RefreshCaption()
    {
        if (flight == null || label == null) return;
        if (motion != null)
        {
            if (motion.enabled != label.enabled) motion.enabled = label.enabled;
            if (motion.color != label.color) motion.color = label.color;
        }
        if (!label.isActiveAndEnabled) return;
        VectorMode mode = flight.Mode;
        int angle = Mathf.RoundToInt(flight.Angle);
        if (shownMode != mode)
        {
            first = int.MinValue;
            nextMotion = 0f;
        }
        if (shownMode != mode || shownAngle != angle)
        {
            shownMode = mode;
            shownAngle = angle;
            caption = SkylarkFlightMode.Name(mode) + " " + angle + "°";
        }
        if (label.text != caption) label.text = caption;
        if (Time.unscaledTime < nextMotion || motion == null || aircraft == null) return;
        nextMotion = Time.unscaledTime + .15f;
        Rigidbody body = aircraft.CockpitRB();
        if (!aircraft.Ignition || aircraft.disabled || body == null)
        {
            if (motion.text.Length > 0) motion.text = string.Empty;
            first = int.MinValue;
            return;
        }
        Vector3 velocity = body.linearVelocity;
        if (mode == VectorMode.Drone)
        {
            // Match the drone controller on moving decks. Bank and vertical speed must not register as drift.
            velocity -= flight.SurfaceVelocity(aircraft.radarAlt);
            Vector3 forward = Vector3.ProjectOnPlane(aircraft.transform.forward, Vector3.up);
            if (forward.sqrMagnitude < .001f) forward = Vector3.Cross(aircraft.transform.right, Vector3.up);
            forward.Normalize();
            int longitudinal = Mathf.RoundToInt(Vector3.Dot(velocity, forward) * 10f);
            int lateral = Mathf.RoundToInt(Vector3.Dot(velocity, Vector3.Cross(Vector3.up, forward)) * 10f);
            if (first == longitudinal && second == lateral) return;
            first = longitudinal;
            second = lateral;
            motion.text = Drift(first, "FWD", "AFT") + "\n" + Drift(second, "RGT", "LFT");
        }
        else
        {
            float speed = new Vector2(velocity.x, velocity.z).magnitude;
            int kmh = Mathf.RoundToInt(speed * 3.6f);
            int track = speed < 1f ? -1 : (Mathf.RoundToInt(Mathf.Atan2(velocity.x, velocity.z) * Mathf.Rad2Deg) + 360) % 360;
            if (first == kmh && second == track) return;
            first = kmh;
            second = track;
            motion.text = "GS  " + kmh.ToString().PadLeft(3) + " KM/H\nTRK " + (track < 0 ? "---" : track.ToString("000") + "°");
        }
    }

    private static string Drift(int tenths, string positive, string negative) => (tenths < 0 ? negative : positive)
        + " " + (Mathf.Abs(tenths) * .1f).ToString("0.0", CultureInfo.InvariantCulture).PadLeft(4) + " M/S";

}
