using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System;
using UnityEngine.Rendering;
using UnityEngine.UI;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Immersion;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using TMPro;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

using Cockpit = global::Cockpit;

[DefaultExecutionOrder(1000)]
internal sealed class MegaplanePilotControls : MonoBehaviour
{
    private const float PitchTravel = 10f, RollTravel = 18f, ThrottleTravel = 18f;
    private const float StickScale = .35f, ThrottleScale = .5f;
    // The Darkreach's authored palm offsets, measured in aircraft axes.
    private static readonly Vector3 StickPalm = new Vector3(-.036f, .702f, -.137f);
    private static readonly Vector3 ThrottlePalm = new Vector3(.018f, .298f, -.051f);

    private struct HandBinding
    {
        public Transform Lever, Mount, Grip;
        public Vector3 Position;
        public Quaternion Rotation;
    }

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Transform pilotPitch, copilotPitch, pilotRoll, copilotRoll, throttleBank;
    [SerializeField] private Transform pilotGrip, copilotGrip, throttleGrip;
    private HandBinding[] hands;

    internal static void Install(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        if (GameManager.IsHeadless) return;
        nodes.TryGetValue("FlightDeck_YokePitch_Pilot", out Transform pilotPitch);
        nodes.TryGetValue("FlightDeck_YokePitch_Copilot", out Transform copilotPitch);
        nodes.TryGetValue("FlightDeck_YokeRoll_Pilot", out Transform pilotRoll);
        nodes.TryGetValue("FlightDeck_YokeRoll_Copilot", out Transform copilotRoll);
        nodes.TryGetValue("FlightDeck_YokeGrip_Pilot", out Transform pilotGrip);
        nodes.TryGetValue("FlightDeck_YokeGrip_Copilot", out Transform copilotGrip);
        nodes.TryGetValue("FlightDeck_ThrottleBank", out Transform throttleBank);
        nodes.TryGetValue("FlightDeck_ThrottleBankGrip", out Transform throttleGrip);
        bool articulated = pilotPitch != null && copilotPitch != null && pilotRoll != null && copilotRoll != null &&
                           pilotGrip != null && copilotGrip != null && throttleBank != null && throttleGrip != null;

        if (articulated)
        {
            var animation = aircraft.gameObject.AddComponent<MegaplanePilotControls>();
            animation.aircraft = aircraft;
            animation.pilotPitch = pilotPitch;
            animation.copilotPitch = copilotPitch;
            animation.pilotRoll = pilotRoll;
            animation.copilotRoll = copilotRoll;
            animation.throttleBank = throttleBank;
            animation.pilotGrip = pilotGrip;
            animation.copilotGrip = copilotGrip;
            animation.throttleGrip = throttleGrip;
            // The visible yoke and power levers have their own moving grip
            // locators. The donor's scaled control meshes are only proxies.
            if (aircraft.cockpitViewPoint != null && aircraft.pilots != null && aircraft.pilots.Length > 0)
            {
                var seat = aircraft.cockpitViewPoint.gameObject.AddComponent<CockpitSeatControls>();
                seat.occupant = aircraft.pilots[0];
                seat.stick = pilotGrip;
                seat.stickOnRight = false;
                seat.throttle = throttleGrip;
                // Move from the aft face to the shaft below the thumb switches.
                seat.stickPalm = new Vector3(.001f, -.054f, .021f);
                seat.throttlePalm = new Vector3(0f, -.028f, .026f);
                var handles = new List<MeshRenderer>(pilotRoll.GetComponentsInChildren<MeshRenderer>(true));
                handles.AddRange(throttleBank.GetComponentsInChildren<MeshRenderer>(true));
                seat.cabinControls = handles.ToArray();
            }
        }
        else if (nodes.TryGetValue("FlightDeck_StickGrip", out pilotGrip) &&
                 nodes.TryGetValue("FlightDeck_ThrottleGrip", out throttleGrip))
            BindHands(aircraft, pilotGrip, null, throttleGrip);
    }

    // Bind the live cockpit's lever transforms after Unity clones the aircraft template.
    private void Start() => hands = BindHands(aircraft, pilotGrip, copilotGrip, throttleGrip);

    private static HandBinding[] BindHands(Aircraft aircraft, Transform pilotGrip, Transform copilotGrip, Transform throttleGrip)
    {
        bool articulated = copilotGrip != null;
        Cockpit[] cockpits = articulated ? aircraft.GetComponentsInChildren<Cockpit>(true) :
            new[] { aircraft.cockpit.GetComponentInChildren<Cockpit>(true) };
        var bindings = new List<HandBinding>();
        var mounted = new HashSet<Transform>();
        Transform root = aircraft.transform;
        Vector3 left = root.InverseTransformPoint(pilotGrip.position);
        Vector3 legacyRight = root.TransformPoint(new Vector3(-left.x, left.y, left.z));

        foreach (Cockpit controls in cockpits)
        {
            if (controls == null || (articulated && controls.GetComponentInParent<Aircraft>(true) != aircraft)) continue;
            if (controls.joysticks != null)
                foreach (var joystick in controls.joysticks)
                {
                    if (joystick == null || joystick.transform == null || joystick.transform.parent == null ||
                        !mounted.Add(joystick.transform)) continue;
                    bool right = root.InverseTransformPoint(joystick.transform.position).x > 0f;
                    Vector3 palm = right ? new Vector3(-StickPalm.x, StickPalm.y, StickPalm.z) : StickPalm;
                    Transform grip = articulated ? (right ? copilotGrip : pilotGrip) : null;
                    Vector3 target = grip != null ? grip.position : (right ? legacyRight : pilotGrip.position);
                    bindings.Add(MountHand(root, joystick.transform, grip, target, palm, StickScale));
                }

            if (controls.throttles != null)
                foreach (var throttle in controls.throttles)
                    if (throttle != null && throttle.transform != null && throttle.transform.parent != null && mounted.Add(throttle.transform))
                        bindings.Add(MountHand(root, throttle.transform, articulated ? throttleGrip : null,
                            throttleGrip.position, ThrottlePalm, ThrottleScale));
        }
        return bindings.ToArray();
    }

    private static HandBinding MountHand(Transform aircraft, Transform lever, Transform grip, Vector3 target, Vector3 palm, float scale)
    {
        var mount = new GameObject("GrozaGrip_" + lever.name).transform;
        mount.SetParent(lever.parent, false);
        lever.SetParent(mount, false);
        Vector3 palmWorld = lever.position + aircraft.TransformVector(palm);
        mount.localScale = Vector3.one * scale;
        mount.position = target - scale * (palmWorld - mount.position);

        if (grip == null) return default;
        return new HandBinding
        {
            Lever = lever,
            Mount = mount,
            Grip = grip,
            Position = grip.InverseTransformPoint(lever.position),
            Rotation = Quaternion.Inverse(grip.rotation) * lever.rotation
        };
    }

    private void Update()
    {
        if (aircraft == null || pilotPitch == null || copilotPitch == null || pilotRoll == null ||
            copilotRoll == null || throttleBank == null) return;
        ControlInputs input = aircraft.GetInputs();
        if (input == null) return;

        float pitch = Mathf.Clamp(input.pitch, -1f, 1f) * PitchTravel;
        float roll = -Mathf.Clamp(input.roll, -1f, 1f) * RollTravel;
        float throttle = Mathf.Lerp(-ThrottleTravel, ThrottleTravel, input.throttle);
        pilotPitch.localRotation = copilotPitch.localRotation = Quaternion.AngleAxis(pitch, Vector3.right);
        pilotRoll.localRotation = copilotRoll.localRotation = Quaternion.AngleAxis(roll, Vector3.forward);
        throttleBank.localRotation = Quaternion.AngleAxis(throttle, Vector3.right);

        // The late-ordered update follows Cockpit.Update. Cancel the donor's lever motion at its mount so the
        // stock hand targets follow the Groza grips while the donor keeps its own transforms and input path.
        foreach (HandBinding hand in hands)
        {
            if (hand.Lever == null || hand.Mount == null || hand.Grip == null) continue;
            Quaternion rotation = hand.Grip.rotation * hand.Rotation;
            Vector3 position = hand.Grip.TransformPoint(hand.Position);
            hand.Mount.rotation = rotation * Quaternion.Inverse(hand.Lever.localRotation);
            hand.Mount.position = position - hand.Mount.TransformVector(hand.Lever.localPosition);
        }
    }
}

internal sealed class MegaplanePilotReadouts : MonoBehaviour
{
    private static readonly string[] Fields = { "speed", "heading", "altitude", "vertical" };
    private static readonly string[] Units = { " KM/H", "°", " M", " M/S" };
    private static readonly string[] Formats = { "0", "000", "0", "+0.0;-0.0;0.0" };
    private static readonly Color Ink = new Color(.57f, .82f, .86f);
    private static readonly Color[] HealthInk = { new Color(1f, .27f, .20f), new Color(1f, .65f, .24f), Ink };
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private AeroPart bridge;
    [SerializeField] private TextMeshPro[] readouts;
    [SerializeField] private TextMeshPro[] podLenses;
    [SerializeField] private AeroPart[] pods;
    private readonly int[] last = new int[Fields.Length];
    private readonly int[] podStates = new int[8];
    private MegaplaneReactor reactor;
    private float nextSample;
    private bool powered;

    internal static void Install(Aircraft aircraft, Dictionary<string, Transform> nodes, List<Renderer> cockpit, int layer)
    {
        if (GameManager.IsHeadless) return;
        TMP_FontAsset font = AvType.Face(AvFace.Mono);
        if (font == null) return;
        var mounts = new Transform[Fields.Length];
        for (int i = 0; i < mounts.Length; i++)
            if (!nodes.TryGetValue("FlightDeck_Readout_" + Fields[i], out mounts[i])) return;

        var instrument = mounts[0].gameObject.AddComponent<MegaplanePilotReadouts>();
        instrument.aircraft = aircraft;
        instrument.bridge = mounts[0].GetComponentInParent<AeroPart>(true);
        instrument.readouts = new TextMeshPro[mounts.Length];
        for (int i = 0; i < mounts.Length; i++)
            instrument.readouts[i] = MakeField(mounts[i], "GrozaReadout_" + Fields[i], font, 59f, 0f, layer, cockpit);

        instrument.podLenses = new TextMeshPro[instrument.podStates.Length];
        instrument.pods = new AeroPart[instrument.podStates.Length];
        for (int i = 0; i < instrument.pods.Length; i++)
        {
            bool port = i < 4;
            string pod = (port ? "L" : "R") + (i % 4 + 1);
            if (!nodes.TryGetValue("FlightDeck_PodLamp_" + pod, out Transform lens) ||
                !nodes.TryGetValue("Pod_" + pod, out Transform engine)) continue;
            instrument.pods[i] = engine.GetComponentInParent<AeroPart>(true);
            // This is the sweep of the hood facet that carries the two banks.
            instrument.podLenses[i] = MakeField(lens, "GrozaPodLamp_" + pod, font, 16f, port ? -12.8f : 12.8f, layer, cockpit);
        }
    }

    private static TextMeshPro MakeField(Transform mount, string name, TMP_FontAsset font, float width,
        float yaw, int layer, List<Renderer> cockpit)
    {
        var pane = new GameObject(name, typeof(RectTransform), typeof(TextMeshPro)) { layer = layer };
        var text = pane.GetComponent<TextMeshPro>();
        text.rectTransform.SetParent(mount, false);
        text.rectTransform.localScale = Vector3.one * .0012f;
        text.rectTransform.localRotation = Quaternion.Euler(0f, yaw, 0f);
        text.rectTransform.sizeDelta = new Vector2(width, 16f);
        text.font = font;
        text.fontSize = 14f;
        text.isOrthographic = true;
        text.alignment = TextAlignmentOptions.Center;
        text.enableWordWrapping = false;
        text.color = Ink;
        text.text = string.Empty;
        text.renderer.shadowCastingMode = ShadowCastingMode.Off;
        text.renderer.receiveShadows = false;
        text.renderer.enabled = false;
        cockpit.Add(text.renderer);
        return text;
    }

    private void Start() => reactor = aircraft.GetComponent<MegaplaneReactor>();

    private void LateUpdate()
    {
        if (!readouts[0].renderer.enabled || Time.unscaledTime < nextSample) return;
        nextSample = Time.unscaledTime + .12f;
        bool online = aircraft != null && aircraft.rb != null && !aircraft.disabled &&
                      bridge != null && !bridge.IsDetached() && (reactor == null || reactor.AvailablePower > .04f);
        if (online)
        {
            Write(0, Mathf.RoundToInt(aircraft.speed * 3.6f));
            Write(1, Mathf.RoundToInt(aircraft.transform.eulerAngles.y) % 360);
            Write(2, Mathf.RoundToInt(aircraft.GlobalPosition().y));
            Write(3, Mathf.RoundToInt(aircraft.rb.velocity.y * 10f));
            UpdatePodHealth();
        }
        else if (powered)
        {
            foreach (TextMeshPro text in readouts) text.text = string.Empty;
            foreach (TextMeshPro lens in podLenses)
                if (lens != null) lens.text = string.Empty;
        }
        powered = online;
    }

    private void UpdatePodHealth()
    {
        for (int i = 0; i < podLenses.Length; i++)
        {
            if (podLenses[i] == null) continue;
            float health = MegaplaneFlight.PodHealth(pods[i]);
            int state = health <= 0f ? 0 : health < .99f ? 1 : 2;
            if (powered && state == podStates[i]) continue;
            podStates[i] = state;
            podLenses[i].text = (i % 4 + 1).ToString(CultureInfo.InvariantCulture);
            podLenses[i].color = HealthInk[state];
        }
    }

    private void Write(int index, int sample)
    {
        if (powered && sample == last[index]) return;
        last[index] = sample;
        float value = index == 3 ? sample / 10f : sample;
        readouts[index].text = value.ToString(Formats[index], CultureInfo.InvariantCulture) + Units[index];
    }
}

/// <summary>One air-data image shared by the captain's and copilot's primary displays.</summary>
internal sealed class MegaplanePrimaryFlightDisplay : MonoBehaviour
{
    private const int Size = 256, Middle = 128;
    private static readonly Color32 Black = new Color32(9, 17, 22, 255);
    private static readonly Color32 Rail = new Color32(23, 39, 48, 255);
    private static readonly Color32 Sky = new Color32(30, 71, 110, 255);
    private static readonly Color32 Earth = new Color32(98, 68, 51, 255);
    private static readonly Color32 Scale = new Color32(140, 171, 183, 255);
    private static readonly Color32 White = new Color32(227, 238, 230, 255);
    private static readonly Color32 Cyan = new Color32(134, 220, 218, 255);
    private static readonly Color32 Director = new Color32(238, 184, 96, 255);
    private static readonly Dictionary<char, uint> Glyph = new Dictionary<char, uint>
    {
        ['0']=0x699996, ['1']=0x262227, ['2']=0x69124F, ['3']=0xE1611E, ['4']=0xAAAE22,
        ['5']=0xF8E11E, ['6']=0x688996, ['7']=0xF12244, ['8']=0x696996, ['9']=0x699716,
        ['A']=0x69F999, ['D']=0xE9999E, ['F']=0xF8E888, ['G']=0x698B96, ['H']=0x99F999,
        ['K']=0x9ACCA9, ['L']=0x88888F, ['M']=0x9FF999, ['P']=0xE99E88, ['S']=0x78861E,
        ['T']=0xF66666, ['V']=0x999966, ['/']=0x112488, ['+']=0x026F60, ['-']=0x000F00,
        ['.']=0x000006, [' ']=0,
    };

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private AeroPart bridge;
    [SerializeField] private Renderer face;
    private Mesh templateGeometry;
    private Texture2D texture;
    private Material glass;
    private Color32[] pixels;
    private MegaplaneReactor reactor;
    private Vector3 lastUp;
    private int lastSpeed, lastAltitude, lastHeading, lastClimb;
    private bool powered;
    private float nextSample;

    internal static void Install(Aircraft aircraft, Dictionary<string, Transform> nodes, List<Renderer> cockpit, int layer)
    {
        if (GameManager.IsHeadless) return;
        if (Shader.Find("Universal Render Pipeline/Lit") == null) return;
        Renderer face = MegaplanePrimaryFlightFaces.Install(nodes, MegaplaneArt.SystemsDisplay(), layer, out Mesh mesh);
        if (face == null) return;
        var controller = face.gameObject.AddComponent<MegaplanePrimaryFlightDisplay>();
        controller.aircraft = aircraft;
        controller.bridge = face.GetComponentInParent<AeroPart>(true);
        controller.face = face;
        // Clones share the template mesh, while each aircraft creates its own texture and glass in Start.
        controller.templateGeometry = mesh;
        cockpit.Add(face);
    }

    private void Start()
    {
        reactor = aircraft.GetComponent<MegaplaneReactor>();
        texture = new Texture2D(Size, Size, TextureFormat.RGBA32, false)
        {
            name = "Groza flight display pixels", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear,
        };
        pixels = new Color32[Size * Size];
        glass = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Groza primary flight glass" };
        glass.SetColor("_BaseColor", Color.black);
        glass.SetFloat("_Smoothness", 0f);
        glass.SetFloat("_SpecularHighlights", 0f);
        glass.SetFloat("_EnvironmentReflections", 0f);
        glass.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
        glass.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
        glass.EnableKeyword("_EMISSION");
        glass.SetTexture("_EmissionMap", texture);
        glass.SetColor("_EmissionColor", Color.black);
        face.sharedMaterial = glass;
    }

    private void LateUpdate()
    {
        if (!face.enabled || Time.unscaledTime < nextSample) return;
        nextSample = Time.unscaledTime + 1f / 12f;
        bool online = aircraft != null && aircraft.rb != null && !aircraft.disabled && bridge != null &&
            !bridge.IsDetached() && (reactor == null || reactor.AvailablePower > .04f);
        if (!online)
        {
            if (powered) glass.SetColor("_EmissionColor", Color.black);
            powered = false;
            return;
        }

        Vector3 up = aircraft.transform.InverseTransformDirection(Vector3.up);
        int speed = Mathf.RoundToInt(aircraft.speed * 3.6f);
        int altitude = Mathf.RoundToInt(aircraft.GlobalPosition().y);
        int heading = Mathf.RoundToInt(aircraft.transform.eulerAngles.y) % 360;
        int climb = Mathf.RoundToInt(aircraft.rb.velocity.y * 10f);
        if (powered && speed == lastSpeed && altitude == lastAltitude && heading == lastHeading &&
            climb == lastClimb && (up-lastUp).sqrMagnitude < .000001f) return;

        Array.Fill(pixels, Black);
        DrawHorizon(up);
        Tape(3, speed, 20, "SPD", "KM/H");
        Tape(208, altitude, 100, "ALT", "M");
        Text(8, 240, "PFD", Cyan, 2);
        Text(86, 240, "HDG " + heading.ToString("000", CultureInfo.InvariantCulture), Cyan, 2);
        Text(76, 15, "VS " + (climb / 10f).ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture) + " M/S", Cyan, 2);
        texture.SetPixels32(pixels);
        texture.Apply(false, false);
        if (!powered) glass.SetColor("_EmissionColor", Color.white);
        powered = true;
        lastUp = up;
        lastSpeed = speed;
        lastAltitude = altitude;
        lastHeading = heading;
        lastClimb = climb;
    }

    private void DrawHorizon(Vector3 up)
    {
        for (int y = 41; y < 225; y++)
        {
            float height = (y-Middle)*up.y + 144f*up.z;
            float lateral = (y-Middle)*up.x;
            for (int x = 52; x < 204; x++)
            {
                float level = (x-Middle)*up.x + height;
                float distance = Mathf.Abs(level);
                float width = Mathf.Abs((x-Middle)*up.y - lateral);
                int rung = (int)(distance / 12.5f + .5f);
                bool ladder = rung > 0 && rung <= 6 && Mathf.Abs(distance-rung*12.5f) < .7f &&
                    width > 4f && width < (rung % 2 == 0 ? 25f : 13f);
                pixels[y*Size+x] = distance < .9f || ladder ? White : level >= 0f ? Sky : Earth;
            }
        }
        Rect(92, Middle-1, 25, 3, Director);
        Rect(114, Middle-6, 3, 5, Director);
        Rect(139, Middle-1, 25, 3, Director);
        Rect(139, Middle-6, 3, 5, Director);
        Rect(Middle-2, Middle-2, 5, 5, Director);
    }

    private void Tape(int x, int value, int step, string label, string unit)
    {
        Rect(x, 41, 45, 184, Rail);
        Text(x+5, 208, label, Cyan, 2);
        Text(x+5, 52, unit, Scale, 1);
        int nearby = Mathf.FloorToInt((float)value / step) * step;
        for (int i = -3; i <= 3; i++)
        {
            int mark = nearby + i*step;
            int y = Middle + Mathf.RoundToInt(19f * (mark-value) / step);
            Rect(x+37, y+2, 6, 1, Scale);
            Text(x+4, y, mark.ToString(CultureInfo.InvariantCulture), Scale, 1);
        }
        Rect(x, Middle-7, 45, 19, Black);
        Rect(x, Middle-7, 45, 1, Cyan);
        Rect(x, Middle+11, 45, 1, Cyan);
        Text(x+5, Middle-3, value.ToString(CultureInfo.InvariantCulture), White, 1);
    }

    private void Rect(int x, int y, int width, int height, Color32 color)
    {
        for (int row = y; row < y+height; row++)
            for (int col = x; col < x+width; col++)
                pixels[row*Size+col] = color;
    }

    private void Text(int x, int y, string value, Color32 color, int scale)
    {
        foreach (char character in value)
        {
            uint glyph = Glyph[character];
            for (int row = 0; row < 6; row++)
                for (int col = 0; col < 4; col++)
                    if ((glyph & (1u << (row*4+3-col))) != 0)
                        Rect(x+col*scale, y+row*scale, scale, scale, color);
            x += 5*scale;
        }
    }

    private void OnDestroy()
    {
        if (glass != null) Destroy(glass);
        if (texture != null) Destroy(texture);
        if (templateGeometry != null) Destroy(templateGeometry);
    }
}

internal static class MegaplanePrimaryFlightFaces
{
    private const float GlassOffset = .0012f;

    // The returned mesh belongs to the caller. The child renderer shares the supplied material.
    internal static Renderer Install(Dictionary<string, Transform> nodes, Material material, int layer, out Mesh geometry)
    {
        geometry = null;
        if (GameManager.IsHeadless || material == null || !nodes.TryGetValue("FlightDeck_Displays", out Transform source) ||
            !source.TryGetComponent(out MeshFilter filter) || !source.TryGetComponent(out MeshRenderer original)) return null;
        Mesh baked = filter.sharedMesh;
        if (baked == null || !baked.isReadable) return null;

        Vector3[] sourcePoints = baked.vertices;
        Vector3[] sourceNormals = baked.normals;
        Vector2[] sourceUv = baked.uv;
        if (sourceUv.Length != sourcePoints.Length || sourceNormals.Length != sourcePoints.Length) return null;

        List<int> pilot = new List<int>(6), copilot = new List<int>(6);
        FindFaces(baked, original.sharedMaterials, sourcePoints, sourceUv, pilot, copilot);
        if (pilot.Count != 6 || copilot.Count != 6) return null;

        pilot.AddRange(copilot);
        Vector2 min = sourceUv[pilot[0]], max = min;
        foreach (int i in pilot)
        {
            min = Vector2.Min(min, sourceUv[i]);
            max = Vector2.Max(max, sourceUv[i]);
        }
        Vector2 span = max - min;
        if (span.x < .1f || span.y < .1f) return null;

        var vertices = new Vector3[pilot.Count];
        var normals = new Vector3[pilot.Count];
        var uv = new Vector2[pilot.Count];
        var triangles = new int[pilot.Count];
        for (int i = 0; i < pilot.Count; ++i)
        {
            int sourceIndex = pilot[i];
            Vector2 corner = sourceUv[sourceIndex] - min;
            normals[i] = sourceNormals[sourceIndex];
            vertices[i] = sourcePoints[sourceIndex] + normals[i] * GlassOffset;
            uv[i] = new Vector2(corner.x / span.x, corner.y / span.y);
            triangles[i] = i;
        }

        geometry = new Mesh { name = "GrozaPrimaryFlightDisplay", vertices = vertices, normals = normals, uv = uv, triangles = triangles };
        geometry.RecalculateBounds();
        var glass = new GameObject("GrozaPrimaryFlightDisplay", typeof(MeshFilter), typeof(MeshRenderer)) { layer = layer };
        glass.transform.SetParent(source, false);
        glass.GetComponent<MeshFilter>().sharedMesh = geometry;
        MeshRenderer renderer = glass.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.enabled = false;
        return renderer;
    }

    private static void FindFaces(Mesh baked, Material[] materials, Vector3[] points, Vector2[] uv,
        List<int> pilot, List<int> copilot)
    {
        for (int slot = 0; slot < baked.subMeshCount && slot < materials.Length; ++slot)
        {
            Material original = materials[slot];
            if (original == null || !original.name.EndsWith("Display_Emit", StringComparison.Ordinal)) continue;
            int[] triangles = baked.GetTriangles(slot);
            for (int i = 0; i < triangles.Length; i += 3)
            {
                int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
                if (!IsPrimaryCell(uv[a]) || !IsPrimaryCell(uv[b]) || !IsPrimaryCell(uv[c])) continue;
                List<int> face = points[a].x + points[b].x + points[c].x < 0f ? pilot : copilot;
                face.Add(a);
                face.Add(b);
                face.Add(c);
            }
        }
    }

    // Both baked PFDs use the lower-left display atlas cell.
    private static bool IsPrimaryCell(Vector2 uv) => uv.x >= 0f && uv.x < .25f && uv.y >= 0f && uv.y < .5f;
}

internal sealed class MegaplaneSystemsDisplay : MonoBehaviour
{
    private const int PodCount = 8, Gear = 8, Assist = 9, Plant = 10, Indicators = 11;
    private const float ScreenWidth = .63f, ScreenHeight = .215f;
    [SerializeField] private Aircraft carrier;
    [SerializeField] private AeroPart[] pods;
    private MeshRenderer face;
    private Mesh mesh;
    private Vector2[] uv;
    private int[] shown;
    private MegaplaneGear gear;
    private MegaplaneFlight flight;
    private MegaplaneReactor reactor;
    private float nextSample;

    internal static Renderer Install(Aircraft aircraft, Transform locator, Dictionary<string, Transform> nodes, int layer)
    {
        var go = new GameObject("GrozaSystemsDisplay") { layer = layer };
        go.transform.SetParent(locator, false);
        go.transform.localPosition = Vector3.back * .004f;
        go.AddComponent<MeshFilter>();
        var renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = MegaplaneArt.SystemsDisplay();
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.enabled = false;
        var display = go.AddComponent<MegaplaneSystemsDisplay>();
        display.carrier = aircraft;
        display.pods = new AeroPart[PodCount];
        for (int i = 0; i < PodCount; i++)
            display.pods[i] = nodes["Pod_" + (i < 4 ? "L" : "R") + (i % 4 + 1)].GetComponentInParent<AeroPart>(true);
        return renderer;
    }

    private void Awake() => face = GetComponent<MeshRenderer>();

    private void LateUpdate()
    {
        if (!face.enabled) { nextSample = 0f; return; }
        if (Time.unscaledTime < nextSample || carrier == null) return;
        nextSample = Time.unscaledTime + .10f;
        if (mesh == null) Initialize();

        bool changed = false;
        for (int i = 0; i < pods.Length; i++)
        {
            float health = MegaplaneFlight.PodHealth(pods[i]);
            changed |= Indicate(i, health <= 0f ? 2 : health < .99f ? 1 : 0);
        }

        int gearState = carrier.NetworkgearDeployed ? (gear.Leg >= .999f ? 2 : 1) : (gear.Door <= .001f && gear.Leg <= .001f ? 0 : 1);
        changed |= Indicate(Gear, gearState);
        changed |= Indicate(Assist, flight.NoseAssist > .05f ? 1 : 0);
        changed |= Indicate(Plant, PlantPage(reactor.State));
        if (changed) mesh.uv = uv;
    }

    internal static int PlantPage(byte band) => band >= MegaplaneReactor.Flash ? 3 : band >= 7 ? 2 : band >= 2 ? 1 : 0;

    private void Initialize()
    {
        gear = carrier.GetComponent<MegaplaneGear>();
        flight = carrier.GetComponent<MegaplaneFlight>();
        reactor = carrier.GetComponent<MegaplaneReactor>();
        shown = new int[Indicators];
        var points = new Vector3[(1 + Indicators) * 4];
        uv = new Vector2[points.Length];
        var triangles = new int[(1 + Indicators) * 6];
        for (int quad = 0; quad <= Indicators; quad++)
        {
            int vertex = 4 * quad, index = 6 * quad;
            triangles[index] = vertex; triangles[index + 1] = vertex + 1; triangles[index + 2] = vertex + 2;
            triangles[index + 3] = vertex; triangles[index + 4] = vertex + 2; triangles[index + 5] = vertex + 3;
            if (quad == 0) continue;
            int indicator = quad - 1;
            shown[indicator] = -1;
            if (indicator < PodCount) Place(points, vertex, 71 + 92 * (indicator % 4), 111 + 78 * (indicator / 4), 67, 43);
            else Place(points, vertex, 655, 69 + 71 * (indicator - Gear), 186, 50);
        }
        Place(points, 0, 0, 0, 864, 288);
        SampleTile(0, 0, 0, 864, 288);
        mesh = new Mesh { name = "Groza flight deck systems" };
        mesh.MarkDynamic();
        mesh.vertices = points;
        mesh.triangles = triangles;
        GetComponent<MeshFilter>().sharedMesh = mesh;
    }

    private static void Place(Vector3[] points, int v, int x, int y, int width, int height)
    {
        float left = (x / 864f - .5f) * ScreenWidth, right = left + width * ScreenWidth / 864f;
        float top = (.5f - y / 288f) * ScreenHeight, bottom = top - height * ScreenHeight / 288f;
        float depth = v == 0 ? 0f : -.0005f;
        points[v] = new Vector3(left, bottom, depth); points[v + 1] = new Vector3(left, top, depth);
        points[v + 2] = new Vector3(right, top, depth); points[v + 3] = new Vector3(right, bottom, depth);
    }

    private bool Indicate(int indicator, int state)
    {
        if (shown[indicator] == state) return false;
        shown[indicator] = state;
        int vertex = (indicator + 1) * 4;
        if (indicator < PodCount) SampleTile(vertex, 860, 314 + 61 * state, 67, 43);
        else SampleTile(vertex, 12 + 200 * state, 312 + 62 * (indicator - Gear), 186, 50);
        return true;
    }

    private void SampleTile(int vertex, int x, int y, int width, int height)
    {
        float left = (x + .5f) / 1024f, right = (x + width - .5f) / 1024f;
        float top = 1f - (y + .5f) / 512f, bottom = 1f - (y + height - .5f) / 512f;
        uv[vertex] = new Vector2(left, bottom); uv[vertex + 1] = new Vector2(left, top);
        uv[vertex + 2] = new Vector2(right, top); uv[vertex + 3] = new Vector2(right, bottom);
    }

    private void OnDestroy()
    {
        if (mesh != null) Destroy(mesh);
    }

}

internal sealed class MegaplaneCrewDisplays : MonoBehaviour
{
    private static readonly int BaseTransform = Shader.PropertyToID("_BaseMap_ST");
    private static readonly int MainTransform = Shader.PropertyToID("_MainTex_ST");
    private static readonly int Emission = ShaderIds.EmissionColor;
    private static readonly Vector4 Artwork = new Vector4(1f, 1f, 0f, 0f);
    [SerializeField] private Aircraft carrier;
    [SerializeField] private AeroPart bridge;
    [SerializeField] private MeshRenderer[] faces;
    private MegaplaneReactor plant;
    private MaterialPropertyBlock block;
    private bool? shownPower;
    private float nextSample;

    internal static void Install(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        if (GameManager.IsHeadless) return;
        string[] names = { "Nav", "Comms", "Engineering", "Cargo" };
        var screens = new MeshRenderer[names.Length];
        for (int i = 0; i < names.Length; i++)
        {
            if (!nodes.TryGetValue("FlightDeck_StationScreen_" + names[i], out Transform desk) ||
                !desk.TryGetComponent(out screens[i])) return;
            screens[i].shadowCastingMode = ShadowCastingMode.Off;
            screens[i].receiveShadows = false;
        }
        var display = screens[0].gameObject.AddComponent<MegaplaneCrewDisplays>();
        display.faces = screens;
        display.bridge = screens[0].GetComponentInParent<AeroPart>(true);
        display.carrier = aircraft;
    }

    private void Start()
    {
        block = new MaterialPropertyBlock();
        plant = carrier.GetComponent<MegaplaneReactor>();
        UpdatePower();
    }

    private void LateUpdate()
    {
        if (Time.unscaledTime < nextSample) return;
        nextSample = Time.unscaledTime + .2f;
        UpdatePower();
    }

    private void UpdatePower()
    {
        bool powered = carrier != null && !carrier.disabled && bridge != null && !bridge.IsDetached() &&
                       (plant == null || plant.AvailablePower > .04f);
        if (shownPower == powered) return;
        shownPower = powered;

        // The mesh UVs select a fixed image per station. The clamped black atlas corner is the unpowered state.
        Vector4 transform = powered ? Artwork : Vector4.zero;
        foreach (MeshRenderer screen in faces)
        {
            if (screen == null) continue;
            screen.GetPropertyBlock(block);
            block.SetVector(BaseTransform, transform);
            block.SetVector(MainTransform, transform);
            block.SetColor(Emission, powered ? Color.white : Color.black);
            screen.SetPropertyBlock(block);
        }
    }
}

internal static class MegaplaneStatusDisplay
{
    private const int Tile = 256;
    private const string Prefix = "BoscaliSummer.Megaplane.";

    internal static GameObject Build(GameObject donor, Transform holder)
    {
        Texture2D texture = AssetStore.Texture(Prefix + "BS_Megaplane_Status.png", maxBytes: 4 * 1024 * 1024);
        string manifest = AssetStore.Text(Prefix + "megaplane-status.txt", 4096);
        if (texture == null || manifest == null) return donor;
        string[] names = manifest.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        if (names.Length == 0 || names[0] != "background" ||
            texture.width != 8 * Tile || texture.height < (names.Length + 7) / 8 * Tile)
            throw new System.IO.InvalidDataException("Invalid Groza damage schematic.");

        var template = Object.Instantiate(donor, holder);
        template.name = "StatusDisplay_KY44";
        StatusDisplay status = template.GetComponent<StatusDisplay>();
        Image backdrop = status.aircraftBackground;
        List<PartStatusDisplay> parts = status.statusDisplays;
        var thresholds = new Dictionary<string, float>(parts.Count);
        for (int i = 0; i < parts.Count; i++)
        {
            string partName = parts[i].partImage.name;
            if (!thresholds.ContainsKey(partName)) thresholds.Add(partName, parts[i].redStatusThreshold);
        }
        thresholds["reactor"] = 35f;
        thresholds["coolant_L"] = thresholds["coolant_R"] = 50f;
        foreach (PartStatusDisplay part in parts) part.partImage.enabled = false;
        parts.Clear();
        for (int i = 0; i < names.Length; i++)
        {
            var rect = new Rect(i % 8 * Tile, texture.height - (i / 8 + 1) * Tile, Tile, Tile);
            Sprite sprite = Sprite.Create(texture, rect, new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect);
            sprite.name = "Groza_" + names[i];
            if (i == 0)
            {
                backdrop.sprite = sprite;
                backdrop.type = Image.Type.Simple;
                backdrop.preserveAspect = true;
                continue;
            }
            var partImage = new GameObject(names[i], typeof(RectTransform), typeof(CanvasRenderer), typeof(Image)).GetComponent<Image>();
            partImage.transform.SetParent(backdrop.transform, false);
            partImage.rectTransform.anchorMin = Vector2.zero;
            partImage.rectTransform.anchorMax = Vector2.one;
            partImage.rectTransform.offsetMin = partImage.rectTransform.offsetMax = Vector2.zero;
            partImage.raycastTarget = false;
            partImage.sprite = sprite;
            partImage.preserveAspect = true;
            partImage.color = new Color(1f, 1f, 0f, 0f);
            thresholds.TryGetValue(names[i], out float threshold);
            parts.Add(new PartStatusDisplay { partImage = partImage, redStatusThreshold = threshold });
        }
        return template;
    }
}

internal sealed class MegaplaneOperationsHud : HudLineWidget
{
    private string text, detail;
    private float progress;
    private HudTone tone;
    private int shownQueuedDrops = -1, shownRailAmmo = -1;
    private string shownQueuedDetail, shownRailDetail;
    private bool bayValid;
    private FighterBayPhase shownFront, shownAft;
    private int shownFrontTenths = -1, shownAftTenths = -1;
    private string shownBayDetail;

    protected override string Owner => "groza-bay-operations";
    protected override string ChannelKey => "sys";

    protected override bool WantsLine()
    {
        progress = 0f;
        tone = HudTone.Info;
        if (!GameManager.GetLocalAircraft(out Aircraft carrier) || carrier == null || carrier.disabled) return false;
        MegaplaneTargetCycle.Tick(carrier);
        if (carrier.TryGetComponent(out MegaplaneRamp ramp) && ramp.QueuedDrops > 0)
        {
            text = "CARGO DROP QUEUE";
            int queued = ramp.QueuedDrops;
            if (queued != shownQueuedDrops)
            {
                shownQueuedDrops = queued;
                shownQueuedDetail = queued + " REMAINING";
            }
            detail = shownQueuedDetail;
            progress = ramp.Open;
            tone = HudTone.Ready;
            return true;
        }
        if (carrier.TryGetComponent(out MegaplaneRailgun rail) && rail.enabled) return Trident(rail);
        if (!MegaplaneBayControls.TryBay(carrier, out var bay, out var operations)) return false;
        FighterBayPhase front = operations.Phase(bay, 0), aft = operations.Phase(bay, 1);
        if (!InProgress(front) && !InProgress(aft)) return false;
        bool approach = MegaplaneBayControls.Approaching(front) || MegaplaneBayControls.Approaching(aft);
        string reason = approach ? bay.DeckHoldReason : null;
        bool unstable = reason != null;
        tone = unstable || front == FighterBayPhase.Clearing || aft == FighterBayPhase.Clearing ? HudTone.Caution : HudTone.Info;
        text = reason ?? "FIGHTER BAY";
        detail = BaySlots(bay, front, aft);
        return true;
    }

    private string BaySlots(MegaplaneBay bay, FighterBayPhase front, FighterBayPhase aft)
    {
        int frontTenths = SlotTenths(bay, 0, front);
        int aftTenths = SlotTenths(bay, 1, aft);
        if (bayValid && front == shownFront && aft == shownAft &&
            frontTenths == shownFrontTenths && aftTenths == shownAftTenths)
            return shownBayDetail;
        bayValid = true;
        shownFront = front;
        shownAft = aft;
        shownFrontTenths = frontTenths;
        shownAftTenths = aftTenths;
        shownBayDetail = "FWD " + SlotLabel(front, frontTenths) + " / AFT " + SlotLabel(aft, aftTenths);
        return shownBayDetail;
    }

    private static int SlotTenths(MegaplaneBay bay, int slot, FighterBayPhase phase)
    {
        if (phase == FighterBayPhase.Airborne && bay.Carrier != null &&
            bay.Released[slot] != null && !bay.Released[slot].disabled)
        {
            float km = Vector3.Distance(bay.Carrier.transform.position, bay.Released[slot].transform.position) * .001f;
            return Mathf.Max(0, AvBindMath.QuantizeTenths(km));
        }
        return -1;
    }

    private static string SlotLabel(FighterBayPhase phase, int tenths) =>
        tenths >= 0 ? "AWAY " + (tenths * 0.1f).ToString("0.0", CultureInfo.InvariantCulture) + "K" : MegaplaneBayControls.Label(phase);

    private bool Trident(MegaplaneRailgun rail)
    {
        if (!rail.Selected && rail.Phase == RailgunPhase.Stowed) return false;
        WeaponStation station = rail.Turret != null ? rail.Turret.GetWeaponStation() : null;
        progress = rail.CycleProgress;
        text = rail.Phase switch
        {
            RailgunPhase.Opening => "TRIDENT BAY OPENING",
            RailgunPhase.Lowering => "TRIDENT LOWERING",
            RailgunPhase.Homing => "TRIDENT CENTERING",
            RailgunPhase.Raising => "TRIDENT RAISING",
            RailgunPhase.Closing => "TRIDENT BAY CLOSING",
            RailgunPhase.Deployed => station == null || station.Ammo == 0 ? "TRIDENT EMPTY"
                : rail.Charge < 1f ? "TRIDENT RECHARGING" : "TRIDENT READY",
            _ => "TRIDENT STOWED",
        };
        if (rail.Phase == RailgunPhase.Deployed) progress = rail.Charge;
        if (!rail.Live || rail.Charge < 1f || station == null || station.Ammo <= 0) tone = HudTone.Caution;
        if (station == null) detail = null;
        else
        {
            int ammo = station.Ammo;
            if (ammo != shownRailAmmo)
            {
                shownRailAmmo = ammo;
                shownRailDetail = ammo + " ROUNDS";
            }
            detail = shownRailDetail;
        }
        return true;
    }

    private static bool InProgress(FighterBayPhase phase) => phase == FighterBayPhase.Servicing ||
        phase == FighterBayPhase.Launching || phase >= FighterBayPhase.Marshal;

    protected override void Write(HudLineHandle line) => line.Set(tone, text, detail, progress);
}
