using System;
using System.Collections.Generic;
using System.Globalization;
using BoscaliSummer.Core.Effects.Immersion;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using NuclearOption.MissionEditorScripts;
using UnityEngine;
using UnityEngine.UI;

namespace BoscaliSummer.Features.Airframes.Presentation;

// The command bridge behind the pilots: the watch at its desks, the live map on the table, the lamps for what the baked light leaves
// out, the call to battle stations, and the places aboard the player can look from. MegaplaneRoomLight holds the states of its light.
[DefaultExecutionOrder(1001)]
internal sealed class MegaplaneBridge : MonoBehaviour
{
    private const string Place = "FlightDeck_Crew_";                    // a number, then the way the chair faces in degrees
    private const int Quiet = 5, Course = 4, Weapons = 5;               // who stands a quiet watch, the others come at battle stations; the chairs beside the table
    private const float Seen = 60f, Cushion = .52f, Hip = .10f, Across = 1024f, Tap = .3f;
    private const float Shine = 1.9f;                                   // with it the sea on the table comes out by day as on the drawing
    private static readonly Color32 Sea = new Color32(30, 138, 176, 255), Land = new Color32(74, 180, 208, 255), Pale = new Color32(240, 250, 252, 255),
        Hostile = new Color32(255, 88, 66, 255), Other = new Color32(255, 186, 76, 255), Grid = new Color32(255, 255, 255, 90);

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private AeroPart section;
    [SerializeField] private MeshRenderer table;
    [SerializeField] private Transform[] places, views;
    [SerializeField] private Light[] lamps;
    private readonly List<GameObject> crew = new List<GameObject>();
    private MegaplaneRoomLight rooms;
    private Mesh sitting, standing;
    private Material yellow, glass;
    private int always;
    private Canvas chart;
    private RawImage picture;
    private Texture2D land;
    private AvVector marks;
    private AudioSource horn;
    private Quaternion[] facing;
    private Color[] tints;
    private float deep, nextMarks, sinceSpawn, pressed;
    private bool aboard, alarmed, lit;
    private int view;

    internal string Summary => $"{crew.Count} crew, {(sitting != null ? sitting.vertexCount : 0)} corners seated, {(standing != null ? $"{standing.vertexCount} standing {standing.bounds.size.y:0.00} m" : "none standing")}, view {views[view].name}, map {(chart != null && chart.enabled ? "on" : "off")}{(land != null ? " with land" : "")}, {(marks != null ? marks.Buffer.Count : 0)} strokes";

    internal static void Install(Aircraft aircraft, AeroPart section, Dictionary<string, Transform> nodes)
    {
        if (GameManager.IsHeadless || !nodes.TryGetValue("FlightDeck_MapTable", out Transform glass) || !glass.TryGetComponent(out MeshRenderer table)) return;
        var chairs = new SortedList<string, Transform>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, Transform> node in nodes)
        {
            if (!node.Key.StartsWith(Place, StringComparison.Ordinal)) continue;
            node.Value.localRotation = Quaternion.Euler(0f, int.Parse(node.Key.Substring(Place.Length + 3), CultureInfo.InvariantCulture), 0f);
            chairs.Add(node.Key, node.Value);
        }
        if (chairs.Count < Quiet) return;
        var bridge = aircraft.gameObject.AddComponent<MegaplaneBridge>();
        bridge.aircraft = aircraft;
        bridge.section = section;
        bridge.table = table;
        bridge.places = new List<Transform>(chairs.Values).ToArray();
        bridge.views = new[]
        {
            aircraft.cockpitViewPoint,
            View("COMMANDER", bridge.places[0], new Vector3(0f, 1.36f, .12f), Quaternion.identity),
            View("DECK CONTROL", bridge.places[2], new Vector3(0f, 1.26f, .10f), Quaternion.identity),
            View("BELLY GUN", aircraft.transform, new Vector3(2.6f, -13f, 13.5f), Quaternion.Euler(8f, 0f, 0f)),
            View("RAMP", aircraft.transform, new Vector3(0f, 6.2f, -44f), Quaternion.Euler(18f, 180f, 0f))
        };
        var fixtures = new List<Light>(3);
        if (nodes.TryGetValue("FlightDeck_LampForward", out Transform front))
            fixtures.Add(MegaplaneHoldLights.MakeLamp(front, new Vector3(0f, -1.4f, 1.4f), Color.white, 2.4f, 4f, 90f, 60f));
        if (nodes.TryGetValue("FlightDeck_LampPanel", out Transform overhead))
            fixtures.Add(MegaplaneHoldLights.MakeLamp(overhead, new Vector3(0f, -1.1f, .1f), Color.white, .95f, 2.6f, 110f, 70f));
        Light room = MegaplaneHoldLights.MakeLamp(glass, Vector3.down, Color.white, 36f, 11f, 120f, 80f);       // the suits are nearly black
        room.transform.position = glass.TransformPoint(glass.GetComponent<MeshFilter>().sharedMesh.bounds.center) +
            aircraft.transform.up * 2.2f - aircraft.transform.forward * 2f;                             // a renderer knows no bounds before it is on
        room.type = LightType.Point;
        fixtures.Add(room);
        bridge.lamps = fixtures.ToArray();
    }

    private static Transform View(string name, Transform at, Vector3 place, Quaternion way)
    {
        var eye = new GameObject(name).transform;
        eye.SetParent(at, false);
        eye.localPosition = place;
        eye.localRotation = way;
        eye.gameObject.AddComponent<CockpitSeatControls>().hasAuthoredBody = true;      // the pilot's own arms stay in the pilot's seat
        return eye;
    }

    private void Start()
    {
        rooms = GetComponent<MegaplaneRoomLight>();
        facing = Array.ConvertAll(views, v => v.localRotation);
        tints = Array.ConvertAll(lamps, l => l.color);
        if (!table.TryGetComponent(out MeshFilter top) || !MegaplaneQuadFrame.TryFromMeshBounds(top.sharedMesh, out MegaplaneQuadFrame face)) return;
        deep = Across * face.Height / face.Width;
        chart = face.CreateWorldCanvas(table.transform, "GrozaMapTable", Across, deep, table.gameObject.layer, .002f, out RectTransform sheet);
        chart.enabled = false;
        AvLay.Fill(AvLay.Solid(sheet, "Plate", Sea).rectTransform);
        picture = new GameObject("Map", typeof(RectTransform), typeof(CanvasRenderer)).AddComponent<RawImage>();
        picture.transform.SetParent(sheet, false);
        picture.raycastTarget = false;
        AvLay.Fill(picture.rectTransform);
        marks = AvVector.Create(sheet, "Marks", 1800);
        glass = new Material(Graphic.defaultGraphicMaterial) { name = "GrozaMapGlass" };
        foreach (Graphic part in sheet.GetComponentsInChildren<Graphic>(true))
        {
            part.gameObject.layer = table.gameObject.layer;
            part.material = glass;
        }
    }

    private void OnDestroy()
    {
        if (sitting != null) Destroy(sitting);
        if (standing != null) Destroy(standing);
        if (yellow != null) Destroy(yellow);
        if (glass != null) Destroy(glass);
        if (land != null) Destroy(land);
        if (horn != null) Destroy(horn.clip);
    }

    private void Update()
    {
        if (MegaplaneSettings.Current == null) return;
        // The quick map opens while the same key stays held, so a seat is changed by letting go of it at once.
        KeyCode key = MegaplaneSettings.Current.BridgeViewKey.Value;
        if (Input.GetKeyDown(key)) pressed = Free() ? Time.unscaledTime : 0f;
        else if (Input.GetKeyUp(key) && pressed > 0f && Time.unscaledTime - pressed < Tap && Free()) Take((view + 1) % views.Length);
    }

    private bool Free() => GameManager.IsLocalAircraft(aircraft) && !aircraft.disabled && GameManager.flightControlsEnabled && !InputFieldChecker.InsideInputField &&
        !MapTool.QuickMapActive && CameraStateManager.cameraMode == CameraMode.cockpit;

    // The aircraft stays under the player's hands; only the eye moves.
    internal void Take(int next)
    {
        view = next;
        aircraft.cockpitViewPoint = views[view];
        Settle();
        if (SceneSingleton<AircraftActionsReport>.i != null)
            SceneSingleton<AircraftActionsReport>.i.ReportText("VIEW: " + (view == 0 ? "PILOT" : views[view].name), 2.5f);
    }

    // The game turns the eye ahead and hides the pilots whenever it enters the cockpit view.
    private void Settle()
    {
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cam == null || cam.followingUnit != aircraft || CameraStateManager.cameraMode != CameraMode.cockpit || cam.cameraPivot == null) return;
        views[view].localRotation = facing[view];
        cam.cameraPivot.transform.SetParent(views[view], false);
        cam.cameraPivot.transform.localPosition = Vector3.zero;
        cam.cameraPivot.transform.localRotation = Quaternion.identity;
        foreach (Pilot pilot in aircraft.pilots)
            if (pilot != null && !pilot.ejected) pilot.TogglePilotVisibility(view != 0);
    }

    private void LateUpdate()
    {
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cam == null || cam.mainCamera == null || rooms == null) return;
        sinceSpawn += Time.deltaTime;
        bool riding = cam.followingUnit == aircraft && CameraStateManager.cameraMode == CameraMode.cockpit;
        if (riding && !aboard && view != 0) Settle();
        aboard = riding;

        bool whole = section != null && !section.IsDetached() && !aircraft.disabled;
        Vector3 eye = transform.InverseTransformVector(cam.mainCamera.transform.position - table.bounds.center);
        bool near = whole && eye.sqrMagnitude < Seen * Seen;
        bool inside = near && Mathf.Abs(eye.x) < 7f && eye.y > -1.2f && eye.y < 3.2f && eye.z > -10f && eye.z < 8f;
        if (inside != lit)
        {
            lit = inside;
            foreach (Light lamp in lamps) if (lamp != null) lamp.enabled = lit;
        }
        if (lit)
            for (int i = 0; i < lamps.Length; i++)
                if (lamps[i] != null) lamps[i].color = tints[i] * rooms.Cabin;
        if (rooms.Battle != alarmed)
        {
            alarmed = rooms.Battle;
            if (alarmed && inside) Sound();
        }
        if (near && crew.Count == 0 && sinceSpawn > 2f) Man();
        for (int i = 0; i < crew.Count; i++)
        {
            bool there = near && (i < always || rooms.Battle);
            if (crew[i].activeSelf != there) crew[i].SetActive(there);
        }
        if (chart == null) return;
        bool on = near && rooms.Screens > .02f;
        if (chart.enabled != on) chart.enabled = on;
        if (!on) return;
        float shine = Mathf.LinearToGammaSpace(Shine * rooms.Screens);       // a tint is read as a screen colour
        glass.color = new Color(shine, shine, shine);
        if (Time.unscaledTime < nextMarks) return;
        nextMarks = Time.unscaledTime + 1f;
        Draw();
    }

    // Everybody in the chairs is a still copy of the second pilot, in the side's own suit.
    private void Man()
    {
        Pilot sitter = null;
        foreach (Pilot pilot in aircraft.pilots) if (pilot != null && !pilot.ejected && !pilot.dead) sitter = pilot;
        SkinnedMeshRenderer body = null;
        Transform hips = null;
        if (sitter != null)
            foreach (SkinnedMeshRenderer worn in sitter.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                Transform found = worn.sharedMesh != null ? Array.Find(worn.bones, b => b != null && b.name == "pelvis") : null;
                if (found != null) { body = worn; hips = found; break; }
            }
        if (body == null) { sinceSpawn = -30f; return; }
        sitting = new Mesh { name = "GrozaCrew" };
        body.BakeMesh(sitting);
        Quaternion level = Quaternion.Inverse(sitter.transform.rotation);
        Quaternion turn = level * body.transform.rotation;
        Vector3 offset = level * (body.transform.position - hips.position);
        Stand(body);
        always = crew.Count + Quiet;
        for (int i = 0; i < places.Length; i++)                         // the commander's chair is the bigger one
            Join(sitting, body.sharedMaterials, places[i], new Vector3(0f, i == 0 ? Cushion * 1.15f + Hip : Cushion + Hip, -.05f) + offset, turn);
    }

    // Two more stand at the table, one on each side, with their hands on its rim; the deck officer's suit is yellow.
    private void Stand(SkinnedMeshRenderer worn)
    {
        if (worn.sharedMesh.bindposes.Length != 16 || places.Length <= Weapons) return;
        SkinnedMeshRenderer body = PalagliderVisuals.Dress(table.transform, worn.sharedMaterial, worn.sharedMesh);
        var bones = new PilotSkeleton(body);
        for (int i = 0; i < bones.Rest.Length; i++) bones.Bone(i, Quaternion.identity, bones.Rest[i]);
        for (int arm = PilotSkeleton.UpperArm; arm < PilotSkeleton.Thigh; arm += 3)
        {
            float side = Mathf.Sign(bones.Rest[arm].x);
            bones.Limb(arm, Quaternion.identity, bones.Rest[arm], new Vector3(side * .23f, .02f, .36f), new Vector3(side * .5f, -.3f, -1f), Quaternion.identity, false);
            bones.Bone(arm + 2, Quaternion.FromToRotation(bones.Rest[arm + 2] - bones.Rest[arm + 1], bones.At(arm + 2) - bones.At(arm + 1)), bones.At(arm + 2));
        }
        standing = new Mesh { name = "GrozaCrewStanding" };
        body.BakeMesh(standing);
        body.gameObject.SetActive(false);
        Destroy(body.gameObject);
        yellow = new Material(worn.sharedMaterial);
        yellow.color *= new Color(1.6f, 1.15f, .35f);
        var feet = new Vector3(0f, -standing.bounds.min.y, 0f);
        Join(standing, worn.sharedMaterials, places[Weapons].parent, places[Weapons].localPosition + new Vector3(-.64f, 0f, -1.05f) + feet, Quaternion.Euler(0f, -90f, 0f));
        Join(standing, new[] { yellow }, places[Course].parent, places[Course].localPosition + new Vector3(.64f, 0f, -.85f) + feet, Quaternion.Euler(0f, 90f, 0f));
    }

    private void Join(Mesh shape, Material[] worn, Transform at, Vector3 place, Quaternion turn)
    {
        var member = new GameObject("GrozaCrew_" + crew.Count, typeof(MeshFilter), typeof(MeshRenderer)) { layer = table.gameObject.layer };
        member.transform.SetParent(at, false);
        member.transform.SetLocalPositionAndRotation(place, turn);
        member.GetComponent<MeshFilter>().sharedMesh = shape;
        var skin = member.GetComponent<MeshRenderer>();
        skin.sharedMaterials = worn;
        skin.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        member.SetActive(false);
        crew.Add(member);
    }

    // The same map as the player's own: the whole breadth of the theatre, as deep as the table, with what the ship's side knows.
    private void Draw()
    {
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        MapSettings map = level != null ? level.LoadedMapSettings : null;
        DynamicMap game = SceneSingleton<DynamicMap>.i;
        AvQuadBuffer q = marks.Buffer;
        q.Clear();
        Rgba grid = ((Color)Grid).ToRgba();
        for (int i = 1; i < 8; i++) AvStrokes.Fill(q, Across * i / 8f - 1f, 0f, 2f, deep, grid);
        for (float y = Across / 8f; y < deep; y += Across / 8f) AvStrokes.Fill(q, 0f, y - 1f, Across, 2f, grid);
        picture.enabled = map != null && map.MapImage != null;
        if (picture.enabled)
        {
            Vector2 size = map.MapSize;
            float high = Mathf.Min(1f, deep / Across * size.x / size.y);
            Vector3 at = aircraft.GlobalPosition().AsVector3();
            HangarMap.Window(.5f + at.z / size.y, high, out float from, out _);
            if (land == null) land = Survey(size);
            picture.texture = land != null ? land : map.MapImage.texture;                       // a map without a survey shows the game's own sheet
            picture.uvRect = new Rect(0f, from, 1f, high);
            FactionHQ side = aircraft.NetworkHQ;
            foreach (Airbase field in FactionRegistry.airbaseLookup.Values)
            {
                if (field == null || field.disabled || field.AttachedAirbase || field.center == null ||
                    !OnTable(field.center.position.ToGlobalPosition().AsVector3(), out float x, out float y)) continue;
                AvStrokes.Ring(q, x, y, 16f, 24, 3f, Ink(field.CurrentHQ));
                AvStrokes.Ring(q, x, y, 2.5f, 10, 5f, Ink(field.CurrentHQ));
            }
            if (game != null && side != null)
                foreach (MapIcon icon in game.mapIcons)
                {
                    if (icon is not UnitMapIcon known || known.unit == null || known.unit.disabled || known.unit == aircraft || known.unit is Missile ||
                        !side.TryGetKnownPosition(known.unit, out GlobalPosition where)) continue;
                    if (!OnTable(where.AsVector3(), out float x, out float y)) continue;
                    Rgba ink = Ink(known.unit.NetworkHQ);
                    if (known.unit is Aircraft) AvStrokes.Chevron(q, x, y, 26f, 90f - known.unit.transform.eulerAngles.y, 5f, ink);
                    else if (known.unit is Ship) AvStrokes.Diamond(q, x, y, 12f, 4f, ink);
                    else AvStrokes.Fill(q, x - 4f, y - 4f, 8f, 8f, ink);
                }
            if (OnTable(at, out float ownX, out float ownY))
            {
                AvStrokes.Chevron(q, ownX, ownY, 44f, 90f - transform.eulerAngles.y, 7f, Color.white.ToRgba());
                AvStrokes.Ring(q, ownX, ownY, 48f, 36, 3f, Color.white.ToRgba());
            }

            Rgba Ink(FactionHQ of) => ((Color)(of == null ? Other : of == side ? Pale : Hostile)).ToRgba();

            bool OnTable(Vector3 place, out float x, out float y)
            {
                x = (.5f + place.x / size.x) * Across;
                y = (.5f + place.z / size.y - from) / high * deep;
                return x > 4f && x < Across - 4f && y > 4f && y < deep - 4f;
            }
        }
        marks.Commit();
    }

    // The theatre as the table shows it, drawn once: sea, land and a pale line between them.
    private static Texture2D Survey(Vector2 size)
    {
        if (!CommandOverlayState.MapProjection.TryGetIsLand(out Func<float, float, bool> isLand)) return null;
        const int side = 512;
        var dry = new bool[side * side];
        var ink = new Color32[dry.Length];
        for (int i = 0; i < dry.Length; i++) dry[i] = isLand(((i % side + .5f) / side - .5f) * size.x, ((i / side + .5f) / side - .5f) * size.y);
        for (int i = 0; i < ink.Length; i++)
        {
            int x = i % side, y = i / side;
            bool shore = x > 0 && y > 0 && x < side - 1 && y < side - 1 && !(dry[i - 1] && dry[i + 1] && dry[i - side] && dry[i + side]);
            ink[i] = !dry[i] ? Sea : shore ? Pale : Land;
        }
        var chart = new Texture2D(side, side, TextureFormat.RGBA32, true) { name = "GrozaMapTable", wrapMode = TextureWrapMode.Clamp, anisoLevel = 4 };
        chart.SetPixels32(ink);
        chart.Apply(true, true);
        return chart;
    }

    // Three rising notes of a ship's horn, once.
    private void Sound()
    {
        if (horn == null)
        {
            const int rate = 22050;
            const float note = .42f;
            var data = new float[(int)(rate * note * 3f)];
            for (int i = 0; i < data.Length; i++)
            {
                float t = i / (float)rate, along = t % note / note;
                float w = 2f * Mathf.PI * t * (t < note ? 294f : t < 2f * note ? 370f : 440f);
                data[i] = .3f * Mathf.Clamp01(along * 14f) * Mathf.Clamp01((1f - along) * 7f) *
                    (Mathf.Sin(w) + .55f * Mathf.Sin(2f * w) + .4f * Mathf.Sin(3f * w) + .2f * Mathf.Sin(5f * w));
            }
            horn = gameObject.AddComponent<AudioSource>();
            horn.clip = AudioClip.Create("Groza battle stations", data.Length, 1, rate, false);
            horn.clip.SetData(data, 0);
            horn.outputAudioMixerGroup = SoundManager.i.EffectsMixer;
            horn.bypassListenerEffects = true;
            horn.playOnAwake = false;
            horn.volume = .4f;
        }
        horn.Play();
    }
}
