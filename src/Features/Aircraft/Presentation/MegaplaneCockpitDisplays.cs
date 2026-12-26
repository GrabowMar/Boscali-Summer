using System;
using System.Collections.Generic;
using System.Globalization;
using BoscaliSummer.Core.Effects;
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

using Cockpit = global::Cockpit;

/// <summary>
/// Shared per-aircraft boot &amp; fault coordinator for all KY-44 Groza flight-deck displays,
/// driving one authoritative <see cref="AircraftBootSequence"/> (<see cref="AircraftId.Groza"/>).
/// </summary>
internal sealed class MegaplaneBootHost : MonoBehaviour
{
    private Aircraft aircraft;
    private AeroPart bridge;
    private MegaplaneReactor reactor;
    private AeroPart[] pods;
    private AircraftBootSequence sequence;
    private bool initialized;
    private bool lastPowered;
    private float lastAggregateHealth = 1f;
    private float faultTimer;
    private float faultSeverity;
    private int faultVersion;
    private uint faultSeed = 0x44C4B7u;

    internal BootFrameState State => sequence != null ? sequence.CurrentState : default;
    internal bool HasSequence => sequence != null;
    internal int FaultVersion => faultVersion;
    internal float LastFaultSeverity => faultSeverity;

    internal static MegaplaneBootHost GetOrAttach(Aircraft carrier, AeroPart cockpitBridge)
    {
        if (carrier == null) return null;
        MegaplaneBootHost host = carrier.GetComponent<MegaplaneBootHost>();
        if (host == null) host = carrier.gameObject.AddComponent<MegaplaneBootHost>();
        host.aircraft = carrier;
        if (cockpitBridge != null) host.bridge = cockpitBridge;
        return host;
    }

    internal void BindSequence(AircraftBootSequence boot, AeroPart[] podParts)
    {
        sequence = boot;
        if (podParts != null) pods = podParts;
        if (sequence != null)
        {
            sequence.ReleaseDisplayBlocksOnOperational = true;
            if (aircraft != null && aircraft.speed > 20f && !aircraft.disabled && IsPowered())
            {
                sequence.SkipToOperational();
                lastPowered = true;
                initialized = true;
            }
        }
    }

    internal void TriggerManualFault(float severity01)
    {
        faultSeverity = Mathf.Clamp01(severity01);
        faultTimer = Mathf.Max(faultTimer, 0.35f + faultSeverity * 0.65f);
        faultVersion++;
        faultSeed = faultSeed * 1664525u + 1013904223u;
        if (sequence != null) sequence.TriggerFault(faultSeverity);
    }

    internal bool IsPowered()
    {
        if (aircraft == null || aircraft.disabled) return false;
        if (bridge != null && bridge.IsDetached()) return false;
        if (reactor != null && reactor.AvailablePower <= 0.04f) return false;
        return true;
    }

    private void Awake()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        reactor = GetComponent<MegaplaneReactor>();
    }

    private bool reactorProbed;

    private void EnsureReactor()
    {
        reactorProbed = true;
        if (reactor == null && aircraft != null) reactor = aircraft.GetComponent<MegaplaneReactor>();
    }

    private void LateUpdate()
    {
        if (sequence == null || aircraft == null || Application.isBatchMode || GameManager.IsHeadless) return;
        if (!reactorProbed) EnsureReactor();

        float dt = Time.unscaledDeltaTime;
        bool powered = IsPowered();
        bool bridgeGone = bridge != null && bridge.IsDetached();
        float health = ComputeAggregateHealth();

        // Combat hit / pod loss triggers brief deterministic brownout + EMI glitch ripple across all screens.
        if (initialized && health < lastAggregateHealth - 0.015f)
        {
            float drop = lastAggregateHealth - health;
            TriggerManualFault(Mathf.Clamp01(0.35f + drop * 2.4f));
        }
        lastAggregateHealth = health;

        if (!initialized)
        {
            initialized = true;
            lastPowered = powered;
            if (powered)
            {
                if (aircraft.speed > 20f) sequence.SkipToOperational();
                else sequence.TriggerBoot();
            }
        }
        else if (powered && !lastPowered)
        {
            sequence.TriggerBoot();
        }
        else if (!powered && lastPowered)
        {
            sequence.TriggerShutdown();
        }
        lastPowered = powered;

        if (faultTimer > 0f)
        {
            faultTimer = Mathf.Max(0f, faultTimer - dt);
            if (faultTimer <= 0f)
            {
                faultSeverity = 0f;
                sequence.ClearFault();
            }
        }

        var tel = new BootTelemetry(
            powered: powered,
            damaged: bridgeGone,
            health01: health,
            faultSeverity01: faultSeverity,
            reducedMotion: AvMotion.ReducedMotion);
        sequence.Tick(dt, in tel);
    }

    private float ComputeAggregateHealth()
    {
        float sum = 1f;
        int count = 1;
        if (bridge != null)
        {
            sum = bridge.IsDetached() ? 0f : Mathf.Clamp01(bridge.hitPoints * 0.01f);
            count = 1;
        }
        if (pods != null)
        {
            for (int i = 0; i < pods.Length; i++)
            {
                if (pods[i] == null) continue;
                sum += MegaplaneFlight.PodHealth(pods[i]);
                count++;
            }
        }
        return count > 0 ? sum / count : 1f;
    }

    internal uint NextSeed()
    {
        faultSeed = faultSeed * 1664525u + 1013904223u;
        return faultSeed;
    }
}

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
            if (aircraft.cockpitViewPoint != null && aircraft.pilots != null && aircraft.pilots.Length > 0)
            {
                var seat = aircraft.cockpitViewPoint.gameObject.AddComponent<CockpitSeatControls>();
                seat.occupant = aircraft.pilots[0];
                seat.stick = pilotGrip;
                seat.stickOnRight = false;
                seat.throttle = throttleGrip;
                seat.bodySetback = .04f;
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
            copilotRoll == null || throttleBank == null || hands == null) return;
        ControlInputs input = aircraft.GetInputs();
        if (input == null) return;

        float pitch = Mathf.Clamp(input.pitch, -1f, 1f) * PitchTravel;
        float roll = -Mathf.Clamp(input.roll, -1f, 1f) * RollTravel;
        float throttle = Mathf.Lerp(-ThrottleTravel, ThrottleTravel, input.throttle);
        pilotPitch.localRotation = copilotPitch.localRotation = Quaternion.AngleAxis(pitch, Vector3.right);
        pilotRoll.localRotation = copilotRoll.localRotation = Quaternion.AngleAxis(roll, Vector3.forward);
        throttleBank.localRotation = Quaternion.AngleAxis(throttle, Vector3.right);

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

/// <summary>
/// Overhead numeric readouts &amp; 8-pod hood health lenses wired to the Groza .avss theme palette
/// and cascading boot LED wake wave (strict &gt;= 11px type floor).
/// </summary>
internal sealed class MegaplanePilotReadouts : MonoBehaviour
{
    private static readonly string[] Fields = { "speed", "heading", "altitude", "vertical" };

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private AeroPart bridge;
    [SerializeField] private TextMeshPro[] readouts;
    [SerializeField] private TextMeshPro[] podLenses;
    [SerializeField] private AeroPart[] pods;
    private readonly int[] last = new int[Fields.Length];
    private readonly int[] podStates = new int[8];
    private PlayerSettings.UnitSystem shownUnits;
    private readonly string[] podLabels = { "1", "2", "3", "4", "1", "2", "3", "4" };
    private MegaplaneReactor reactor;
    private MegaplaneBootHost bootHost;
    private CockpitThemePalette palette;
    private float nextSample;
    private bool powered;

    internal static void Install(Aircraft aircraft, Dictionary<string, Transform> nodes, List<Renderer> cockpit, int layer)
    {
        if (GameManager.IsHeadless || Application.isBatchMode) return;
        TMP_FontAsset font = AvType.Face(AvFace.Mono);
        if (font == null) return;
        var mounts = new Transform[Fields.Length];
        for (int i = 0; i < mounts.Length; i++)
            if (!nodes.TryGetValue("FlightDeck_Readout_" + Fields[i], out mounts[i])) return;

        CockpitThemePalette pal = CockpitThemePalette.Resolve(CockpitThemePreset.GrozaHeavy);
        var instrument = mounts[0].gameObject.AddComponent<MegaplanePilotReadouts>();
        instrument.aircraft = aircraft;
        instrument.bridge = mounts[0].GetComponentInParent<AeroPart>(true);
        instrument.readouts = new TextMeshPro[mounts.Length];
        for (int i = 0; i < mounts.Length; i++)
        {
            instrument.readouts[i] = MakeField(mounts[i], "GrozaReadout_" + Fields[i], font, 59f, 0f, layer, cockpit, pal.Accent);
            TextMeshPro field = instrument.readouts[i];
            field.fontSizeMin = AvTypeScale.Floor;
            field.fontSizeMax = 14f;
            field.enableAutoSizing = true;
            field.overflowMode = TextOverflowModes.Truncate;
        }

        instrument.podLenses = new TextMeshPro[instrument.podStates.Length];
        instrument.pods = new AeroPart[instrument.podStates.Length];
        for (int i = 0; i < instrument.pods.Length; i++)
        {
            bool port = i < 4;
            string pod = (port ? "L" : "R") + (i % 4 + 1);
            if (!nodes.TryGetValue("FlightDeck_PodLamp_" + pod, out Transform lens) ||
                !nodes.TryGetValue("Pod_" + pod, out Transform engine)) continue;
            instrument.pods[i] = engine.GetComponentInParent<AeroPart>(true);
            instrument.podLenses[i] = MakeField(lens, "GrozaPodLamp_" + pod, font, 16f, port ? -12.8f : 12.8f, layer, cockpit, pal.Ready);
        }
    }

    private static TextMeshPro MakeField(Transform mount, string name, TMP_FontAsset font, float width,
        float yaw, int layer, List<Renderer> cockpit, Color ink)
    {
        var pane = new GameObject(name, typeof(RectTransform), typeof(TextMeshPro)) { layer = layer };
        var text = pane.GetComponent<TextMeshPro>();
        text.rectTransform.SetParent(mount, false);
        text.rectTransform.localScale = Vector3.one * .0012f;
        text.rectTransform.localRotation = Quaternion.Euler(0f, yaw, 0f);
        text.rectTransform.sizeDelta = new Vector2(width, 16f);
        AvType.Apply(text, AvTextRole.DataStrong);
        if (font != null) text.font = font;
        AvText.Size(text, 14f);
        text.isOrthographic = true;
        text.alignment = TextAlignmentOptions.Center;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.color = ink;
        text.text = string.Empty;
        text.renderer.shadowCastingMode = ShadowCastingMode.Off;
        text.renderer.receiveShadows = false;
        text.renderer.enabled = false;
        cockpit.Add(text.renderer);
        return text;
    }

    private void Start()
    {
        palette = CockpitThemePalette.Resolve(CockpitThemePreset.GrozaHeavy);
        if (aircraft != null)
        {
            reactor = aircraft.GetComponent<MegaplaneReactor>();
            bootHost = aircraft.GetComponent<MegaplaneBootHost>();
        }
    }

    private bool bootProbed;

    private void EnsureBootHost()
    {
        bootProbed = true;
        if (bootHost == null && aircraft != null) bootHost = aircraft.GetComponent<MegaplaneBootHost>();
    }

    private void LateUpdate()
    {
        if (readouts == null || readouts.Length == 0 || readouts[0] == null ||
            !readouts[0].renderer.enabled || Time.unscaledTime < nextSample) return;
        nextSample = Time.unscaledTime + .12f;

        if (!bootProbed) EnsureBootHost();
        bool online = aircraft != null && aircraft.rb != null && !aircraft.disabled &&
                      bridge != null && !bridge.IsDetached() && (reactor == null || reactor.AvailablePower > .04f);

        BootFrameState boot = bootHost != null ? bootHost.State : default;
        bool hasBoot = bootHost != null;
        float gain = hasBoot ? (boot.IsDark ? 0f : boot.EmissionGain * boot.ScreenFlicker) : 1f;
        int litLeds = hasBoot ? boot.LedLitCount : 12;

        if (online && gain > 0.05f)
        {
            Color readoutInk = palette.Accent.WithAlpha(Mathf.Clamp01(gain));
            for (int i = 0; i < readouts.Length; i++)
                if (readouts[i] != null) readouts[i].color = readoutInk;

            if (shownUnits != PlayerSettings.unitSystem)
            {
                shownUnits = PlayerSettings.unitSystem;
                powered = false; // rewrite the cached text in the new units
            }
            Write(0, Mathf.RoundToInt(aircraft.speed * 3.6f));
            Write(1, Mathf.RoundToInt(aircraft.transform.eulerAngles.y) % 360);
            Write(2, Mathf.RoundToInt(aircraft.GlobalPosition().y));
            Write(3, Mathf.RoundToInt(aircraft.rb.linearVelocity.y * 10f));
            UpdatePodHealth(litLeds, gain);
        }
        else if (powered)
        {
            for (int i = 0; i < readouts.Length; i++)
                if (readouts[i] != null) readouts[i].text = string.Empty;
            for (int i = 0; i < podLenses.Length; i++)
                if (podLenses[i] != null) podLenses[i].text = string.Empty;
        }
        powered = online && gain > 0.05f;
    }

    private void UpdatePodHealth(int litLeds, float gain)
    {
        for (int i = 0; i < podLenses.Length; i++)
        {
            TextMeshPro lens = podLenses[i];
            if (lens == null) continue;
            bool ledOn = i < litLeds;
            float health = MegaplaneFlight.PodHealth(pods[i]);
            int state = !ledOn ? -1 : health <= 0f ? 0 : health < .99f ? 1 : 2;
            if (state != podStates[i])
            {
                podStates[i] = state;
                lens.text = ledOn ? podLabels[i] : string.Empty;
            }
            if (ledOn)
            {
                Color c = state == 0 ? palette.Danger : state == 1 ? palette.Caution : palette.Ready;
                lens.color = c.WithAlpha(Mathf.Clamp01(gain));
            }
        }
    }

    private void Write(int index, int sample)
    {
        if (powered && sample == last[index]) return;
        last[index] = sample;
        readouts[index].text = index == 0 ? UnitConverter.SpeedReading(sample / 3.6f)
            : index == 1 ? sample.ToString("000", CultureInfo.InvariantCulture) + "°"
            : index == 2 ? UnitConverter.AltitudeReading(sample)
            : UnitConverter.ClimbRateReading(sample / 10f);
    }
}

/// <summary>
/// Upgraded WorldSpace vector PFD pair (Pilot &amp; Copilot), 6 animated auxiliary displays,
/// and compact emissive lamp driver for the 14 physical DeckLegend_Emit caps.
/// </summary>
internal sealed partial class MegaplanePrimaryFlightDisplay : MonoBehaviour
{
    private sealed class PfdView
    {
        public Canvas Canvas;
        public CanvasGroup Group;
        public CockpitShellView Shell;
        public GrozaHorizonGraphic Horizon;
        public GrozaTapeGraphic SpeedTape;
        public GrozaTapeGraphic AltTape;
        public TMP_Text SpeedVal;
        public TMP_Text AltVal;
        public TMP_Text HdgVal;
        public TMP_Text AglVal;
        public TMP_Text VsVal;
        public TMP_Text ThrVal;
        public EmiGlitchOverlay Glitch;
        public AlertPulseDriver Alert;
    }

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private AeroPart bridge;
    [SerializeField] private Renderer lampRenderer;
    [SerializeField] private AeroPart[] pods;
    private Mesh lampGeometry;
    private MegaplaneReactor reactor;
    private MegaplaneFlight flight;
    private MegaplaneGear gear;
    private MegaplaneRamp ramp;
    private MegaplaneBellyGun bellyGun;
    private MegaplaneBootHost bootHost;
    private CockpitThemePalette palette;
    private PfdView[] pfds;
    private int lastFaultVersion = -1;
    private int lastSpeed = int.MinValue, lastAltitude = int.MinValue, lastHeading = int.MinValue;
    private int lastClimb = int.MinValue, lastAgl = int.MinValue, lastThrottle = int.MinValue;
    private PlayerSettings.UnitSystem shownUnits;
    private float nextTextRefresh;

    internal static void Install(Aircraft aircraft, Dictionary<string, Transform> nodes, List<Renderer> cockpit, int layer)
    {
        if (GameManager.IsHeadless || Application.isBatchMode) return;
        if (Shader.Find("Universal Render Pipeline/Lit") == null) return;
        if (!nodes.TryGetValue("FlightDeck_Displays", out Transform source)) return;

        // Build compact lamp mesh for DeckLegend_Emit caps (4x7 normalized UV grid preserved!).
        Renderer lampsMesh = MegaplanePrimaryFlightFaces.InstallLampsOnly(nodes, MegaplaneArt.SystemsDisplay(), layer, out Mesh geom);
        var hostGo = lampsMesh != null ? lampsMesh.gameObject : new GameObject("GrozaFlightDisplays") { layer = layer };
        if (lampsMesh == null) hostGo.transform.SetParent(source, false);

        var controller = hostGo.AddComponent<MegaplanePrimaryFlightDisplay>();
        controller.aircraft = aircraft;
        controller.bridge = source.GetComponentInParent<AeroPart>(true);
        controller.lampRenderer = lampsMesh;
        controller.lampGeometry = geom;
        if (lampsMesh != null) cockpit.Add(lampsMesh);

        controller.pods = new AeroPart[8];
        for (int i = 0; i < controller.pods.Length; i++)
            if (nodes.TryGetValue("Pod_" + (i < 4 ? "L" : "R") + (i % 4 + 1), out Transform engine))
                controller.pods[i] = engine.GetComponentInParent<AeroPart>(true);
    }

    private void Start()
    {
        palette = CockpitThemePalette.Resolve(CockpitThemePreset.GrozaHeavy);
        if (aircraft == null) return;
        reactor = aircraft.GetComponent<MegaplaneReactor>();
        flight = aircraft.GetComponent<MegaplaneFlight>();
        gear = aircraft.GetComponent<MegaplaneGear>();
        ramp = aircraft.GetComponent<MegaplaneRamp>();
        bellyGun = aircraft.GetComponent<MegaplaneBellyGun>();
        bootHost = MegaplaneBootHost.GetOrAttach(aircraft, bridge);

        if (lampRenderer != null) lamps = new LampSurface(lampRenderer, in palette);

        Transform source = transform.parent;
        if (source != null && MegaplanePrimaryFlightFaces.ExtractDisplayFrames(
                source, out MegaplaneQuadFrame[] primaryFrames, out MegaplaneQuadFrame[] pageFrames))
        {
            CockpitThemeSpec spec = CockpitThemeCatalog.Get(CockpitThemePreset.GrozaHeavy);
            int layer = gameObject.layer;
            pfds = new PfdView[primaryFrames.Length];
            for (int i = 0; i < primaryFrames.Length; i++)
                if (primaryFrames[i].Width >= 0.02f)
                    pfds[i] = BuildPfd(source, primaryFrames[i], i, layer, in spec, in palette);
            auxDeck = BuildAuxPages(source, pageFrames, layer, in spec, in palette);
        }
    }

    private static PfdView BuildPfd(
        Transform source,
        MegaplaneQuadFrame frame,
        int index,
        int layer,
        in CockpitThemeSpec spec,
        in CockpitThemePalette pal)
    {
        Canvas canvas = frame.CreateWorldCanvas(source, "GrozaPfd_" + index, 512f, 512f, layer, 0.0022f, out RectTransform rt);
        var group = canvas.gameObject.AddComponent<CanvasGroup>();
        group.interactable = false;
        group.blocksRaycasts = false;
        CockpitShellView shell = AircraftCockpitUiKit.BuildScreenShell(rt, "Shell", 512f, 512f, in spec, "PRIMARY FLIGHT", "KY-44", null, 0f);
        RectTransform ct = shell.Content;
        float cw = shell.Layout.Content.W;
        float ch = shell.Layout.Content.H;

        const float tapeW = 86f;
        const float topBarH = 38f;
        const float botBarH = 44f;
        float innerH = ch - topBarH - botBarH - 8f;
        float innerY = topBarH + 4f;
        float horizonX = tapeW + 6f;
        float horizonW = cw - (tapeW + 6f) * 2f;

        // Top VS / THR strip
        TMP_Text vsTag = AircraftCockpitUiKit.MakeLabel(ct, "VsTag", AvTextRole.Micro, "VS", pal.Dim);
        AvLay.Place(vsTag.rectTransform, 8f, 4f, 68f, topBarH - 6f);
        TMP_Text vsVal = AircraftCockpitUiKit.MakeLabel(ct, "VsVal", AvTextRole.Title, "0.0", pal.Ink);
        AvText.Fit(vsVal, false);
        AvLay.Place(vsVal.rectTransform, 76f, 4f, 108f, topBarH - 6f);

        TMP_Text thrTag = AircraftCockpitUiKit.MakeLabel(ct, "ThrTag", AvTextRole.Micro, "THR", pal.Dim, TextAlignmentOptions.MidlineRight);
        AvLay.Place(thrTag.rectTransform, cw - 160f, 4f, 56f, topBarH - 6f);
        TMP_Text thrVal = AircraftCockpitUiKit.MakeLabel(ct, "ThrVal", AvTextRole.Title, "0%", pal.Accent, TextAlignmentOptions.MidlineRight);
        AvText.Fit(thrVal, false);
        AvLay.Place(thrVal.rectTransform, cw - 102f, 4f, 92f, topBarH - 6f);

        // Artificial horizon
        GrozaHorizonGraphic horizon = GrozaHorizonGraphic.Create(ct, "Horizon", in pal);
        AvLay.Place(horizon.rectTransform, horizonX, innerY, horizonW, innerH);

        // Left Airspeed tape
        GrozaTapeGraphic spdTape = GrozaTapeGraphic.Create(ct, "SpeedTape", in pal, ticksOnRight: true);
        spdTape.StepValue = 20f;
        spdTape.PixelsPerStep = 28f;
        spdTape.ClampZero = true;
        AvLay.Place(spdTape.rectTransform, 0f, innerY, tapeW, innerH);
        TMP_Text spdTag = AircraftCockpitUiKit.MakeLabel(ct, "SpdTag", AvTextRole.Micro, "SPD", pal.Accent, TextAlignmentOptions.Center);
        AvLay.Place(spdTag.rectTransform, 0f, innerY + 6f, tapeW, 18f);
        TMP_Text spdVal = AircraftCockpitUiKit.MakeLabel(ct, "SpdVal", AvTextRole.Title, "0", pal.Ink, TextAlignmentOptions.Center);
        AvText.Fit(spdVal, false);
        AvLay.Place(spdVal.rectTransform, 2f, innerY + innerH * 0.5f - 18f, tapeW - 4f, 36f);

        // Right Altitude tape
        GrozaTapeGraphic altTape = GrozaTapeGraphic.Create(ct, "AltTape", in pal, ticksOnRight: false);
        altTape.StepValue = 100f;
        altTape.PixelsPerStep = 28f;
        altTape.ClampZero = false;
        AvLay.Place(altTape.rectTransform, cw - tapeW, innerY, tapeW, innerH);
        TMP_Text altTag = AircraftCockpitUiKit.MakeLabel(ct, "AltTag", AvTextRole.Micro, "MSL", pal.Accent, TextAlignmentOptions.Center);
        AvLay.Place(altTag.rectTransform, cw - tapeW, innerY + 6f, tapeW, 18f);
        TMP_Text altVal = AircraftCockpitUiKit.MakeLabel(ct, "AltVal", AvTextRole.Title, "0", pal.Ink, TextAlignmentOptions.Center);
        AvText.Fit(altVal, false);
        AvLay.Place(altVal.rectTransform, cw - tapeW + 2f, innerY + innerH * 0.5f - 18f, tapeW - 4f, 36f);

        // Bottom HDG / AGL strip
        float botY = ch - botBarH + 4f;
        TMP_Text hdgTag = AircraftCockpitUiKit.MakeLabel(ct, "HdgTag", AvTextRole.Micro, "HDG", pal.Accent);
        AvLay.Place(hdgTag.rectTransform, 10f, botY, 54f, botBarH - 8f);
        TMP_Text hdgVal = AircraftCockpitUiKit.MakeLabel(ct, "HdgVal", AvTextRole.Display, "000", pal.Ink);
        AvText.Fit(hdgVal, false);
        AvLay.Place(hdgVal.rectTransform, 64f, botY, 110f, botBarH - 8f);

        TMP_Text aglTag = AircraftCockpitUiKit.MakeLabel(ct, "AglTag", AvTextRole.Micro, "AGL", pal.Accent, TextAlignmentOptions.MidlineRight);
        AvLay.Place(aglTag.rectTransform, cw - 208f, botY, 72f, botBarH - 8f);
        TMP_Text aglVal = AircraftCockpitUiKit.MakeLabel(ct, "AglVal", AvTextRole.Display, "0", pal.Ink, TextAlignmentOptions.MidlineRight);
        AvText.Fit(aglVal, false);
        AvLay.Place(aglVal.rectTransform, cw - 132f, botY, 122f, botBarH - 8f);

        EmiGlitchOverlay glitch = EmiGlitchOverlay.Create(rt, "Glitch", in pal);
        AlertPulseDriver alert = new AlertPulseDriver(shell.Ground, null, in pal);

        return new PfdView
        {
            Canvas = canvas,
            Group = group,
            Shell = shell,
            Horizon = horizon,
            SpeedTape = spdTape,
            AltTape = altTape,
            SpeedVal = spdVal,
            AltVal = altVal,
            HdgVal = hdgVal,
            AglVal = aglVal,
            VsVal = vsVal,
            ThrVal = thrVal,
            Glitch = glitch,
            Alert = alert,
        };
    }

    private bool pfdBootProbed;

    private void EnsurePfdBootHost()
    {
        pfdBootProbed = true;
        if (bootHost == null && aircraft != null) bootHost = aircraft.GetComponent<MegaplaneBootHost>();
    }

    private void LateUpdate()
    {
        if (aircraft == null || aircraft.rb == null) return;
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        bool inCockpit = cam != null && CameraStateManager.cameraMode == CameraMode.cockpit && cam.followingUnit == aircraft;
        float dt = Time.unscaledDeltaTime;

        if (!pfdBootProbed) EnsurePfdBootHost();
        BootFrameState boot = bootHost != null ? bootHost.State : default;
        bool hasBoot = bootHost != null;
        float alpha = hasBoot ? (boot.IsDark ? 0f : (boot.Phase == BootPhase.Operational ? 1f : boot.IrisReveal01)) : 1f;

        // Propagate combat-hit EMI glitch pulse once per fault event.
        if (hasBoot && bootHost.FaultVersion != lastFaultVersion)
        {
            lastFaultVersion = bootHost.FaultVersion;
            uint seed = bootHost.NextSeed();
            float sev = bootHost.LastFaultSeverity;
            if (pfds != null)
                for (int i = 0; i < pfds.Length; i++)
                    if (pfds[i] != null && pfds[i].Glitch != null)
                        pfds[i].Glitch.TriggerGlitch(sev, 0.35f + sev * 0.4f, seed + (uint)i);
            if (auxDeck != null)
                for (int i = 0; i < auxDeck.Glitches.Length; i++)
                    if (auxDeck.Glitches[i] != null)
                        auxDeck.Glitches[i].TriggerGlitch(sev, 0.35f + sev * 0.4f, seed + (uint)(i + 10));
        }

        Vector3 up = aircraft.transform.InverseTransformDirection(Vector3.up);
        Vector3 velocity = aircraft.rb.linearVelocity;
        float bankRad = Mathf.Atan2(up.x, up.y);
        float pitchDeg = Mathf.Asin(Mathf.Clamp(up.z, -1f, 1f)) * Mathf.Rad2Deg;
        float altM = aircraft.GlobalPosition().y;
        int speed = Mathf.RoundToInt(aircraft.speed * 3.6f);
        int altitude = Mathf.RoundToInt(altM);
        int agl = Mathf.Max(0, Mathf.RoundToInt(aircraft.radarAlt));
        int heading = Mathf.RoundToInt(aircraft.transform.eulerAngles.y) % 360;
        int climb = Mathf.RoundToInt(velocity.y * 10f);
        ControlInputs input = aircraft.GetInputs();
        int throttlePct = Mathf.RoundToInt(Mathf.Clamp01(input != null ? input.throttle : 0f) * 100f);

        bool limited = reactor != null && reactor.AvailablePower < .99f;
        bool lowPower = flight != null && flight.Thrust < .5f;
        AlertSeverity sevState = lowPower ? AlertSeverity.Danger : (limited ? AlertSeverity.Caution : AlertSeverity.Nominal);

        if (shownUnits != PlayerSettings.unitSystem)
        {
            // Cached readouts still hold the old units.
            shownUnits = PlayerSettings.unitSystem;
            lastSpeed = lastAltitude = lastAgl = lastClimb = int.MinValue;
            if (auxDeck != null) auxDeck.LastSpd = auxDeck.LastGs = auxDeck.LastAgl = auxDeck.LastClimbTenth = int.MinValue;
        }
        AvUnits units = shownUnits == PlayerSettings.UnitSystem.Metric ? AvUnits.Metric : AvUnits.Imperial;

        if (pfds != null)
        {
            for (int i = 0; i < pfds.Length; i++)
            {
                PfdView p = pfds[i];
                if (p == null || p.Canvas == null) continue;
                bool show = inCockpit && alpha > 0.01f;
                if (p.Canvas.enabled != show) p.Canvas.enabled = show;
                if (!show) continue;
                if (Mathf.Abs(p.Group.alpha - alpha) > 0.01f) p.Group.alpha = alpha;
                p.Horizon.Step(bankRad, pitchDeg, dt);
                p.SpeedTape.Step(AvUnitTable.Speed(aircraft.speed, units), dt);
                p.AltTape.Step(AvUnitTable.Altitude(altM, units), dt);
                p.Shell.StepAmbient(dt);
                p.Glitch.Step(dt);
                p.Alert.SetSeverity(sevState);
                p.Alert.Step(dt);
                p.Shell.SetAnnunciators(limited && !lowPower, lowPower, false);
                p.Shell.SetHeaderStatus(lowPower ? "LOW PWR" : (limited ? "DERATED" : "BUS OK"), sevState);
            }

            if (inCockpit && alpha > 0.01f && Time.unscaledTime >= nextTextRefresh)
            {
                nextTextRefresh = Time.unscaledTime + 0.08f;
                string sSpeed = speed != lastSpeed ? UnitConverter.SpeedReading(aircraft.speed) : null;
                string sAlt = altitude != lastAltitude ? UnitConverter.AltitudeReading(altitude) : null;
                string sHdg = heading != lastHeading ? heading.ToString("000", CultureInfo.InvariantCulture) : null;
                string sAgl = agl != lastAgl ? UnitConverter.AltitudeReading(agl) : null;
                string sVs = climb != lastClimb ? UnitConverter.ClimbRateReading(climb * 0.1f) : null;
                string sThr = throttlePct != lastThrottle ? throttlePct.ToString(CultureInfo.InvariantCulture) + "%" : null;

                for (int i = 0; i < pfds.Length; i++)
                {
                    PfdView p = pfds[i];
                    if (p == null) continue;
                    if (sSpeed != null) AvText.Set(p.SpeedVal, sSpeed);
                    if (sAlt != null) AvText.Set(p.AltVal, sAlt);
                    if (sHdg != null) AvText.Set(p.HdgVal, sHdg);
                    if (sAgl != null) AvText.Set(p.AglVal, sAgl);
                    if (sVs != null) AvText.Set(p.VsVal, sVs);
                    if (sThr != null) AvText.Set(p.ThrVal, sThr);
                }
                lastSpeed = speed;
                lastAltitude = altitude;
                lastHeading = heading;
                lastAgl = agl;
                lastClimb = climb;
                lastThrottle = throttlePct;
            }
        }

        UpdateAuxPages(dt, velocity, heading, speed, climb, agl, inCockpit);
    }

    private void OnDestroy()
    {
        if (lamps != null) lamps.Release();
        if (lampGeometry != null) Destroy(lampGeometry);
    }
}

internal static class MegaplanePrimaryFlightFaces
{
    private const float GlassOffset = .0005f;

    /// <summary>Extracts exact physical quad bases for both cell-0 primary PFDs and the 6 auxiliary pages.</summary>
    internal static bool ExtractDisplayFrames(
        Transform source,
        out MegaplaneQuadFrame[] primaryFrames,
        out MegaplaneQuadFrame[] pageFrames)
    {
        primaryFrames = Array.Empty<MegaplaneQuadFrame>();
        pageFrames = new MegaplaneQuadFrame[6];
        if (source == null || !source.TryGetComponent(out MeshFilter filter) || !source.TryGetComponent(out MeshRenderer original))
            return false;
        Mesh baked = filter.sharedMesh;
        if (baked == null || !baked.isReadable) return false;
        Vector3[] verts = baked.vertices;
        Vector3[] normals = baked.normals;
        Vector2[] uvs = baked.uv;
        if (uvs.Length != verts.Length || normals.Length != verts.Length) return false;

        var primaryTris = new List<int>(12);
        var pageTris = new List<int>[6];
        for (int i = 0; i < 6; i++) pageTris[i] = new List<int>(6);

        Material[] materials = original.sharedMaterials;
        for (int slot = 0; slot < baked.subMeshCount && slot < materials.Length; slot++)
        {
            if (materials[slot] == null || !materials[slot].name.EndsWith("Display_Emit", StringComparison.Ordinal)) continue;
            int[] tris = baked.GetTriangles(slot);
            for (int t = 0; t + 2 < tris.Length; t += 3)
            {
                int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                Vector2 mid = (uvs[i0] + uvs[i1] + uvs[i2]) / 3f;
                int cell = (int)(mid.x * 4f) + (int)(mid.y * 2f) * 4;
                if (cell == 0)
                {
                    primaryTris.Add(i0); primaryTris.Add(i1); primaryTris.Add(i2);
                }
                else
                {
                    int page = cell switch { 4 => 0, 5 => 1, 7 => 2, 6 => 3, 1 => 4, 2 => 5, _ => -1 };
                    if (page >= 0)
                    {
                        pageTris[page].Add(i0); pageTris[page].Add(i1); pageTris[page].Add(i2);
                    }
                }
            }
        }

        // Cluster cell-0 triangles into Pilot & Copilot PFD quads (centroids separated by > 0.15m).
        var pList = new List<MegaplaneQuadFrame>(2);
        if (primaryTris.Count >= 6)
        {
            Vector3 c0 = (verts[primaryTris[0]] + verts[primaryTris[1]] + verts[primaryTris[2]]) / 3f;
            var groupA = new List<int>(6);
            var groupB = new List<int>(6);
            for (int t = 0; t + 2 < primaryTris.Count; t += 3)
            {
                Vector3 c = (verts[primaryTris[t]] + verts[primaryTris[t + 1]] + verts[primaryTris[t + 2]]) / 3f;
                List<int> dst = (c - c0).sqrMagnitude < 0.04f ? groupA : groupB;
                dst.Add(primaryTris[t]); dst.Add(primaryTris[t + 1]); dst.Add(primaryTris[t + 2]);
            }
            if (groupA.Count >= 3 && MegaplaneQuadFrame.TryFromMeshVertices(verts, normals, uvs, groupA.ToArray(), 0, groupA.Count, out MegaplaneQuadFrame fa))
                pList.Add(fa);
            if (groupB.Count >= 3 && MegaplaneQuadFrame.TryFromMeshVertices(verts, normals, uvs, groupB.ToArray(), 0, groupB.Count, out MegaplaneQuadFrame fb))
                pList.Add(fb);
        }
        primaryFrames = pList.ToArray();

        for (int p = 0; p < 6; p++)
        {
            if (pageTris[p].Count >= 3)
                MegaplaneQuadFrame.TryFromMeshVertices(verts, normals, uvs, pageTris[p].ToArray(), 0, pageTris[p].Count, out pageFrames[p]);
        }
        return primaryFrames.Length > 0;
    }

    // Builds only the 14 physical DeckLegend_Emit lamp cap quads (normalized 4x7 UV grid preserved!).
    internal static Renderer InstallLampsOnly(Dictionary<string, Transform> nodes, Material material, int layer, out Mesh geometry)
    {
        geometry = null;
        if (GameManager.IsHeadless || material == null ||
            !nodes.TryGetValue("FlightDeck_Displays", out Transform target) ||
            !nodes.TryGetValue("FlightDeck_InstrumentBridge", out Transform bridge)) return null;

        Mesh mesh = bridge.GetComponent<MeshFilter>().sharedMesh;
        if (mesh == null || !mesh.isReadable) return null;
        Material[] mats = bridge.GetComponent<MeshRenderer>().sharedMaterials;
        int slot = Array.FindIndex(mats, m => m != null && m.name.EndsWith("DeckLegend_Emit", StringComparison.Ordinal));
        if (slot < 0 || slot >= mesh.subMeshCount) return null;

        Vector3[] source = mesh.vertices, facing = mesh.normals;
        Vector2[] coords = mesh.uv;
        int[] faces = mesh.GetTriangles(slot);
        Matrix4x4 toTarget = target.worldToLocalMatrix * bridge.localToWorldMatrix;

        const int w = MegaplanePrimaryFlightDisplay.LampWidth, h = MegaplanePrimaryFlightDisplay.LampHeight;
        const int atlasW = MegaplanePrimaryFlightDisplay.LampAtlasWidth;
        const int atlasH = MegaplanePrimaryFlightDisplay.LampAtlasHeight;

        var points = new Vector3[14 * 6];
        var normals = new Vector3[points.Length];
        var uv = new Vector2[points.Length];
        var triangles = new int[points.Length];
        int next = 0;

        for (int i = 0; i + 2 < faces.Length && next + 3 <= points.Length; i += 3)
        {
            Vector2 mid = (coords[faces[i]] + coords[faces[i + 1]] + coords[faces[i + 2]]) / 3f;
            int tile = (int)(mid.x * 4f) + (6 - (int)(mid.y * 7f)) * 4;
            if (tile != 2 && tile != 3 && tile != 8 && tile != 9) continue;
            int lamp = tile < 4 ? tile - 2 : 2 + (int)(mid.x * 24f);
            float split = tile < 4 ? (tile + .5f) / 4f : (lamp - 1.5f) / 24f;
            for (int j = 0; j < 3; j++, next++)
            {
                int k = faces[i + j];
                normals[next] = toTarget.MultiplyVector(facing[k]).normalized;
                points[next] = toTarget.MultiplyPoint3x4(source[k]) + normals[next] * GlassOffset;
                float x = w * (lamp % 8) + (coords[k].x < split ? .5f : w - .5f);
                float y = h * (lamp / 8) + (coords[k].y * 7f % 1f < .5f ? .5f : h - .5f);
                uv[next] = new Vector2(x / atlasW, y / atlasH);
                triangles[next] = next;
            }
        }
        if (next == 0) return null;
        if (next != triangles.Length)
        {
            Array.Resize(ref points, next);
            Array.Resize(ref normals, next);
            Array.Resize(ref uv, next);
            Array.Resize(ref triangles, next);
        }

        geometry = new Mesh { name = "GrozaFlightLamps", vertices = points, normals = normals, uv = uv, triangles = triangles };
        geometry.RecalculateBounds();
        var glass = new GameObject("GrozaFlightLamps", typeof(MeshFilter), typeof(MeshRenderer)) { layer = layer };
        glass.transform.SetParent(target, false);
        glass.GetComponent<MeshFilter>().sharedMesh = geometry;
        MeshRenderer renderer = glass.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.enabled = false;
        return renderer;
    }
}

/// <summary>
/// Panoramic central Systems screen hosting the twin-boom 8-pod synoptic, reactor core arc,
/// coolant/lift/gear bars, AND the authoritative <see cref="AircraftBootSequence"/> overlay.
/// </summary>
internal sealed class MegaplaneSystemsDisplay : MonoBehaviour
{
    private const float ScreenWidth = .63f, ScreenHeight = .215f;
    private const float CanvasW = 1024f, CanvasH = 350f;
    [SerializeField] private Aircraft carrier;
    [SerializeField] private AeroPart[] pods;
    private MeshRenderer face;
    private Canvas canvas;
    private CanvasGroup liveGroup;
    private CockpitShellView shell;
    private AnimatedSynopticGraphic synoptic;
    private AnimatedBarGauge[] podBars;
    private AnimatedArcGauge reactorArc;
    private TMP_Text reactorVal;
    private AnimatedBarGauge coolLBar, coolRBar, liftBar, gearBar;
    private EmiGlitchOverlay glitch;
    private AlertPulseDriver alert;
    private MegaplaneGear gear;
    private MegaplaneFlight flight;
    private MegaplaneReactor reactor;
    private MegaplaneBootHost bootHost;
    private CockpitThemePalette palette;
    private int lastFaultVersion = -1;
    private float nextSample;

    internal static Renderer Install(Aircraft aircraft, Transform locator, Dictionary<string, Transform> nodes, int layer)
    {
        var go = new GameObject("GrozaSystemsDisplay") { layer = layer };
        go.transform.SetParent(locator, false);
        go.transform.localPosition = Vector3.back * .004f;
        var renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = MegaplaneArt.SystemsDisplay();
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.enabled = false;

        var display = go.AddComponent<MegaplaneSystemsDisplay>();
        display.carrier = aircraft;
        display.pods = new AeroPart[8];
        for (int i = 0; i < 8; i++)
            if (nodes.TryGetValue("Pod_" + (i < 4 ? "L" : "R") + (i % 4 + 1), out Transform pod))
                display.pods[i] = pod.GetComponentInParent<AeroPart>(true);
        return renderer;
    }

    private void Awake() => face = GetComponent<MeshRenderer>();

    private void Start()
    {
        if (carrier == null || GameManager.IsHeadless || Application.isBatchMode) return;
        gear = carrier.GetComponent<MegaplaneGear>();
        flight = carrier.GetComponent<MegaplaneFlight>();
        reactor = carrier.GetComponent<MegaplaneReactor>();
        palette = CockpitThemePalette.Resolve(CockpitThemePreset.GrozaHeavy);
        BuildCanvas();
    }

    private void BuildCanvas()
    {
        var go = new GameObject("GrozaSystemsCanvas", typeof(RectTransform), typeof(Canvas)) { layer = gameObject.layer };
        var rt = (RectTransform)go.transform;
        rt.SetParent(transform, false);
        rt.localPosition = Vector3.back * 0.001f;
        rt.localRotation = Quaternion.identity;
        rt.sizeDelta = new Vector2(CanvasW, CanvasH);
        rt.localScale = new Vector3(ScreenWidth / CanvasW, ScreenHeight / CanvasH, 1f);

        canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 3;
        canvas.enabled = false;

        var liveGo = new GameObject("LiveUi", typeof(RectTransform), typeof(CanvasGroup));
        var liveRt = (RectTransform)liveGo.transform;
        liveRt.SetParent(rt, false);
        AvLay.Fill(liveRt);
        liveGroup = liveGo.GetComponent<CanvasGroup>();
        liveGroup.interactable = false;
        liveGroup.blocksRaycasts = false;

        CockpitThemeSpec spec = CockpitThemeCatalog.Get(CockpitThemePreset.GrozaHeavy);
        shell = AircraftCockpitUiKit.BuildScreenShell(
            liveRt,
            "SystemsShell",
            CanvasW,
            CanvasH,
            in spec,
            "PROPULSION / REACTOR / CARRIER BAY",
            "KY-44",
            new[] { "PODS", "CORE", "LIFT", "GEAR", "BAY", "GUN" },
            0.28f);

        RectTransform ct = shell.Content;
        float cw = shell.Layout.Content.W;
        float ch = shell.Layout.Content.H;

        // Left: Twin-boom 8-pod carrier synoptic
        float synW = cw * 0.50f;
        synoptic = AnimatedSynopticGraphic.Create(ct, "GrozaSynoptic");
        AvLay.Place(synoptic.rectTransform, 6f, 6f, synW, ch - 12f);
        PopulateGrozaSynoptic(synoptic, palette);

        // Center-Right: 8 Thrust/Health ribbons (inner 1/2 larger than outer 3/4)
        podBars = new AnimatedBarGauge[8];
        float ribbonAreaX = synW + 16f;
        float ribbonW = (cw - ribbonAreaX - 18f) * 0.48f;
        for (int i = 0; i < 8; i++)
        {
            bool right = i >= 4;
            int idx = i % 4;
            float x = right ? ribbonAreaX + ribbonW + 12f : ribbonAreaX;
            float y = 14f + idx * 54f;
            string label = (right ? "R" : "L") + (idx + 1) + (idx < 2 ? " MAIN" : " AUX");
            TMP_Text lbl = AircraftCockpitUiKit.MakeLabel(ct, "PodLbl_" + i, AvTextRole.Micro, label, palette.Dim);
            AvLay.Place(lbl.rectTransform, x, y, ribbonW, 16f);
            AnimatedBarGauge bar = AnimatedBarGauge.Create(ct, "PodBar_" + i, in palette, thrustRibbon: true);
            bar.DangerStart01 = 0.96f;
            bar.WarningStart01 = 0.84f;
            AvLay.Place(bar.rectTransform, x, y + 18f, ribbonW, idx < 2 ? 18f : 12f);
            podBars[i] = bar;
        }

        // Right Telemetry Rail: Reactor Core Arc + Coolant / Lift / Gear bars
        RectTransform rail = shell.Rail;
        float rw = shell.Layout.Rail.W;
        float arcSize = Mathf.Min(rw - 24f, 118f);
        reactorArc = AnimatedArcGauge.Create(rail, "ReactorArc", in palette);
        AvLay.Place(reactorArc.rectTransform, (rw - arcSize) * 0.5f, 10f, arcSize, arcSize);
        reactorVal = AircraftCockpitUiKit.MakeLabel(rail, "ReactorVal", AvTextRole.Title, "100%", palette.Ink, TextAlignmentOptions.Center);
        AvText.Fit(reactorVal, false);
        AvLay.Place(reactorVal.rectTransform, 0f, 10f + arcSize * 0.36f, rw, 28f);
        TMP_Text coreLbl = AircraftCockpitUiKit.MakeLabel(rail, "CoreLbl", AvTextRole.Micro, "CORE THERMAL", palette.Dim, TextAlignmentOptions.Center);
        AvLay.Place(coreLbl.rectTransform, 0f, 10f + arcSize - 6f, rw, 16f);

        float by = 132f;
        coolLBar = BuildRailBar(rail, "COOLANT L", 10f, by, rw - 20f, in palette);
        coolRBar = BuildRailBar(rail, "COOLANT R", 10f, by + 34f, rw - 20f, in palette);
        liftBar = BuildRailBar(rail, "LIFT BANKS", 10f, by + 68f, rw - 20f, in palette);
        gearBar = BuildRailBar(rail, "GEAR CYCLE", 10f, by + 102f, rw - 20f, in palette);

        glitch = EmiGlitchOverlay.Create(liveRt, "Glitch", in palette);
        alert = new AlertPulseDriver(shell.Ground, null, in palette);

        // Attach the single authoritative Mercator-grade KY-44 boot sequence overlay!
        AircraftBootSequence boot = AircraftBootSequence.AttachToCanvas(rt, AircraftId.Groza);
        if (boot != null)
        {
            boot.BindVeil(null, liveGroup);
            boot.BindEmissiveRenderers(new Renderer[] { face }, null, null);
        }
        bootHost = MegaplaneBootHost.GetOrAttach(carrier, GetComponentInParent<AeroPart>(true));
        if (bootHost != null && boot != null) bootHost.BindSequence(boot, pods);
    }

    private static AnimatedBarGauge BuildRailBar(RectTransform parent, string label, float x, float y, float w, in CockpitThemePalette pal)
    {
        TMP_Text t = AircraftCockpitUiKit.MakeLabel(parent, label + "_Lbl", AvTextRole.Micro, label, pal.Dim);
        AvLay.Place(t.rectTransform, x, y, w, 14f);
        AnimatedBarGauge b = AnimatedBarGauge.Create(parent, label + "_Bar", in pal, thrustRibbon: false);
        b.Segments = 10;
        AvLay.Place(b.rectTransform, x, y + 16f, w, 11f);
        return b;
    }

    private static void PopulateGrozaSynoptic(AnimatedSynopticGraphic syn, in CockpitThemePalette pal)
    {
        Color line = pal.Accent.WithAlpha(0.82f);
        Color dim = pal.Hairline;
        // Center fuselage
        syn.SetLine(0, new Vector2(0.50f, 0.90f), new Vector2(0.45f, 0.72f), 2f, line);
        syn.SetLine(1, new Vector2(0.50f, 0.90f), new Vector2(0.55f, 0.72f), 2f, line);
        syn.SetLine(2, new Vector2(0.45f, 0.72f), new Vector2(0.45f, 0.24f), 2f, line);
        syn.SetLine(3, new Vector2(0.55f, 0.72f), new Vector2(0.55f, 0.24f), 2f, line);
        syn.SetLine(4, new Vector2(0.45f, 0.24f), new Vector2(0.55f, 0.24f), 2f, line);
        // Swept main wing
        syn.SetLine(5, new Vector2(0.45f, 0.62f), new Vector2(0.05f, 0.36f), 2f, line);
        syn.SetLine(6, new Vector2(0.05f, 0.36f), new Vector2(0.07f, 0.26f), 2f, line);
        syn.SetLine(7, new Vector2(0.07f, 0.26f), new Vector2(0.45f, 0.42f), 2f, line);
        syn.SetLine(8, new Vector2(0.55f, 0.62f), new Vector2(0.95f, 0.36f), 2f, line);
        syn.SetLine(9, new Vector2(0.95f, 0.36f), new Vector2(0.93f, 0.26f), 2f, line);
        syn.SetLine(10, new Vector2(0.93f, 0.26f), new Vector2(0.55f, 0.42f), 2f, line);
        // Twin booms + bridge tailplane
        syn.SetLine(11, new Vector2(0.32f, 0.56f), new Vector2(0.32f, 0.12f), 2f, line);
        syn.SetLine(12, new Vector2(0.68f, 0.56f), new Vector2(0.68f, 0.12f), 2f, line);
        syn.SetLine(13, new Vector2(0.28f, 0.14f), new Vector2(0.72f, 0.14f), 2.4f, line);
        // Structural centerline & reactor box
        syn.SetLine(14, new Vector2(0.50f, 0.88f), new Vector2(0.50f, 0.16f), 1f, dim);
        // Pulsing reactor core halo + coolant flow chevrons
        syn.SetGlowHalo(0, new Vector2(0.50f, 0.49f), 28f, 2.2f, 0.72f, pal.Accent);
        syn.SetFlowChevron(0, new Vector2(0.46f, 0.54f), new Vector2(0.34f, 0.42f), 0.75f, pal.Info, 2, 6f);
        syn.SetFlowChevron(1, new Vector2(0.54f, 0.54f), new Vector2(0.66f, 0.42f), 0.75f, pal.Info, 2, 6f);
    }

    private bool plantBootProbed;

    private void EnsurePlantBootHost()
    {
        plantBootProbed = true;
        if (bootHost == null && carrier != null) bootHost = carrier.GetComponent<MegaplaneBootHost>();
    }

    private void LateUpdate()
    {
        if (canvas == null || carrier == null) return;
        bool visible = face != null && face.enabled;
        if (canvas.enabled != visible) canvas.enabled = visible;
        if (!visible) return;

        float dt = Time.unscaledDeltaTime;
        if (!plantBootProbed) EnsurePlantBootHost();
        if (bootHost != null && bootHost.FaultVersion != lastFaultVersion)
        {
            lastFaultVersion = bootHost.FaultVersion;
            if (glitch != null)
                glitch.TriggerGlitch(bootHost.LastFaultSeverity, 0.4f + bootHost.LastFaultSeverity * 0.4f, bootHost.NextSeed());
        }

        shell.StepAmbient(dt);
        synoptic.Step(dt);
        glitch.Step(dt);

        ControlInputs input = carrier.GetInputs();
        float throttle = input != null ? Mathf.Clamp01(input.throttle) : 0f;
        float reactorPower = reactor != null ? reactor.AvailablePower : 1f;
        float reactorHeat = reactor != null ? reactor.Heat : 0f;
        bool damaged = false;
        for (int i = 0; i < 8 && pods != null && i < pods.Length; i++)
        {
            float hp = MegaplaneFlight.PodHealth(pods[i]);
            if (hp < 0.99f) damaged = true;
            podBars[i].Step(hp * throttle * reactorPower, dt);
        }

        float coreLoad = reactor != null && reactor.State >= MegaplaneReactor.Flash ? 1f : Mathf.Max(reactorHeat, 1f - reactorPower);
        reactorArc.Step(coreLoad, dt);
        coolLBar.Step(reactorPower, dt);
        coolRBar.Step(reactorPower, dt);
        if (flight != null) liftBar.Step(flight.Lift, dt);
        if (gear != null) gearBar.Step(gear.Leg, dt);

        bool danger = reactor != null && reactor.State >= 7;
        AlertSeverity sev = danger ? AlertSeverity.Danger : (damaged || reactorPower < 0.99f ? AlertSeverity.Caution : AlertSeverity.Nominal);
        alert.SetSeverity(sev);
        alert.Step(dt);

        if (Time.unscaledTime < nextSample) return;
        nextSample = Time.unscaledTime + 0.14f;
        AvText.Set(reactorVal, Mathf.RoundToInt(reactorPower * 100f).ToString(CultureInfo.InvariantCulture) + "%");
        shell.SetHeaderStatus(danger ? "CORE CRIT" : (reactorPower < 0.99f ? "DERATED" : "BUS OK"), sev);
        shell.SetAnnunciators(sev == AlertSeverity.Caution, sev == AlertSeverity.Danger, false);
        shell.SetSoftkey(0, "PODS", !danger);
        shell.SetSoftkey(1, "CORE", danger || reactorPower < 0.99f);
        shell.SetSoftkey(2, "LIFT", flight != null && flight.Lift > 0.05f);
        shell.SetSoftkey(3, "GEAR", carrier.NetworkgearDeployed);
    }

    internal static int PlantPage(byte band) => band >= MegaplaneReactor.Flash ? 3 : band >= 7 ? 2 : band >= 2 ? 1 : 0;
}

/// <summary>
/// Upgraded crew station screens (Nav / Comms / Engineering / Cargo) mounted flush onto
/// FlightDeck_StationScreen_* quads with live animated widgets &amp; boot synchronization.
/// </summary>
internal sealed class MegaplaneCrewDisplays : MonoBehaviour
{
    private static readonly int BaseTransform = Shader.PropertyToID("_BaseMap_ST");
    private static readonly int MainTransform = Shader.PropertyToID("_MainTex_ST");
    private static readonly int Emission = ShaderIds.EmissionColor;
    private static readonly string[] StationNames = { "Nav", "Comms", "Engineering", "Cargo" };

    [SerializeField] private Aircraft carrier;
    [SerializeField] private AeroPart bridge;
    [SerializeField] private MeshRenderer[] faces;
    private MegaplaneReactor plant;
    private MegaplaneFlight flight;
    private MegaplaneRamp ramp;
    private MegaplaneBellyGun bellyGun;
    private MegaplaneBootHost bootHost;
    private MaterialPropertyBlock block;
    private Canvas[] canvases = new Canvas[4];
    private CanvasGroup[] groups = new CanvasGroup[4];
    private CockpitShellView[] shells = new CockpitShellView[4];
    private EmiGlitchOverlay[] glitches = new EmiGlitchOverlay[4];
    private AnimatedRadarSweep navRadar;
    private TMP_Text navMetrics, commsMetrics, engMetrics, cargoMetrics;
    private AnimatedArcGauge engArc;
    private AnimatedBarGauge rampBar, gunBar;
    private AnimatedBarGauge[] commsBars = new AnimatedBarGauge[4];
    private float nextSample;
    private int lastFaultVersion = -1;

    internal static void Install(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        if (GameManager.IsHeadless || Application.isBatchMode) return;
        var screens = new MeshRenderer[StationNames.Length];
        for (int i = 0; i < StationNames.Length; i++)
        {
            if (!nodes.TryGetValue("FlightDeck_StationScreen_" + StationNames[i], out Transform desk) ||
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
        if (carrier == null) return;
        plant = carrier.GetComponent<MegaplaneReactor>();
        flight = carrier.GetComponent<MegaplaneFlight>();
        ramp = carrier.GetComponent<MegaplaneRamp>();
        bellyGun = carrier.GetComponent<MegaplaneBellyGun>();
        bootHost = carrier.GetComponent<MegaplaneBootHost>();

        CockpitThemeSpec spec = CockpitThemeCatalog.Get(CockpitThemePreset.GrozaHeavy);
        CockpitThemePalette pal = CockpitThemePalette.Resolve(in spec);

        for (int i = 0; i < faces.Length; i++)
        {
            MeshRenderer mr = faces[i];
            if (mr == null || !mr.TryGetComponent(out MeshFilter mf) ||
                !MegaplaneQuadFrame.TryFromMeshBounds(mf.sharedMesh, out MegaplaneQuadFrame qf)) continue;   // the static picture stays
            // Dim static fallback mesh underneath live animated WorldSpace canvas.
            mr.GetPropertyBlock(block);
            block.SetVector(BaseTransform, Vector4.zero);
            block.SetVector(MainTransform, Vector4.zero);
            block.SetColor(Emission, Color.black);
            mr.SetPropertyBlock(block);

            Canvas c = qf.CreateWorldCanvas(mr.transform, "GrozaStationCanvas_" + StationNames[i], 512f, 320f, mr.gameObject.layer, 0.002f, out RectTransform rt);
            var cg = c.gameObject.AddComponent<CanvasGroup>();
            cg.interactable = false;
            cg.blocksRaycasts = false;
            CockpitShellView shell = AircraftCockpitUiKit.BuildScreenShell(rt, "Shell", 512f, 320f, in spec, StationNames[i].ToUpperInvariant() + " STATION", "KY-44", null, 0f);
            canvases[i] = c;
            groups[i] = cg;
            shells[i] = shell;
            RectTransform ct = shell.Content;
            float cw = shell.Layout.Content.W;
            float ch = shell.Layout.Content.H;

            switch (i)
            {
                case 0: // Nav
                    navRadar = AnimatedRadarSweep.Create(ct, "NavRadar", in pal, 0.35f);
                    float rs = Mathf.Min(ch - 16f, cw * 0.48f);
                    AvLay.Place(navRadar.rectTransform, 14f, (ch - rs) * 0.5f, rs, rs);
                    navMetrics = AircraftCockpitUiKit.MakeLabel(ct, "NavMetrics", AvTextRole.DataStrong, "HDG ---\nGS ---\nAGL ---", pal.Ink, TextAlignmentOptions.MidlineLeft, true);
                    AvLay.Place(navMetrics.rectTransform, rs + 36f, 20f, cw - rs - 50f, ch - 40f);
                    break;
                case 1: // Comms
                    for (int b = 0; b < 4; b++)
                    {
                        commsBars[b] = AnimatedBarGauge.Create(ct, "SigBar_" + b, in pal, thrustRibbon: true, vertical: true);
                        AvLay.Place(commsBars[b].rectTransform, 24f + b * 36f, 26f, 22f, ch - 52f);
                    }
                    commsMetrics = AircraftCockpitUiKit.MakeLabel(ct, "CommsMetrics", AvTextRole.DataStrong, "TACNET LINK OK\nCARRIER MESH", pal.Ink, TextAlignmentOptions.MidlineLeft, true);
                    AvLay.Place(commsMetrics.rectTransform, 190f, 24f, cw - 206f, ch - 48f);
                    break;
                case 2: // Engineering
                    engArc = AnimatedArcGauge.Create(ct, "EngArc", in pal);
                    float asz = Mathf.Min(ch - 20f, cw * 0.42f);
                    AvLay.Place(engArc.rectTransform, 18f, (ch - asz) * 0.5f, asz, asz);
                    engMetrics = AircraftCockpitUiKit.MakeLabel(ct, "EngMetrics", AvTextRole.DataStrong, "REACTOR 100%\nTHRUST 100%", pal.Ink, TextAlignmentOptions.MidlineLeft, true);
                    AvLay.Place(engMetrics.rectTransform, asz + 40f, 24f, cw - asz - 56f, ch - 48f);
                    break;
                case 3: // Cargo
                    TMP_Text rLbl = AircraftCockpitUiKit.MakeLabel(ct, "RampLbl", AvTextRole.Micro, "CARGO RAMP TRAVEL", pal.Dim);
                    AvLay.Place(rLbl.rectTransform, 16f, 16f, cw - 32f, 18f);
                    rampBar = AnimatedBarGauge.Create(ct, "RampBar", in pal, thrustRibbon: true);
                    AvLay.Place(rampBar.rectTransform, 16f, 38f, cw - 32f, 22f);
                    TMP_Text gLbl = AircraftCockpitUiKit.MakeLabel(ct, "GunLbl", AvTextRole.Micro, "BELLY WEAPON CHARGE", pal.Dim);
                    AvLay.Place(gLbl.rectTransform, 16f, 76f, cw - 32f, 18f);
                    gunBar = AnimatedBarGauge.Create(ct, "GunBar", in pal, thrustRibbon: true);
                    AvLay.Place(gunBar.rectTransform, 16f, 98f, cw - 32f, 22f);
                    cargoMetrics = AircraftCockpitUiKit.MakeLabel(ct, "CargoMetrics", AvTextRole.DataStrong, "BAY READY", pal.Ink, TextAlignmentOptions.MidlineLeft, true);
                    AvLay.Place(cargoMetrics.rectTransform, 16f, 136f, cw - 32f, ch - 148f);
                    break;
            }
            glitches[i] = EmiGlitchOverlay.Create(rt, "Glitch", in pal);
        }
    }

    private bool crewBootProbed;

    private void EnsureCrewBootHost()
    {
        crewBootProbed = true;
        if (bootHost == null && carrier != null) bootHost = carrier.GetComponent<MegaplaneBootHost>();
    }

    private void LateUpdate()
    {
        if (carrier == null) return;
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        bool inCockpit = cam != null && CameraStateManager.cameraMode == CameraMode.cockpit && cam.followingUnit == carrier;
        float dt = Time.unscaledDeltaTime;

        if (!crewBootProbed) EnsureCrewBootHost();
        bool hasBoot = bootHost != null;
        BootFrameState boot = hasBoot ? bootHost.State : default;
        float alpha = hasBoot ? (boot.IsDark ? 0f : (boot.Phase == BootPhase.Operational ? 1f : boot.IrisReveal01)) : 1f;

        if (hasBoot && bootHost.FaultVersion != lastFaultVersion)
        {
            lastFaultVersion = bootHost.FaultVersion;
            for (int i = 0; i < glitches.Length; i++)
                if (glitches[i] != null)
                    glitches[i].TriggerGlitch(bootHost.LastFaultSeverity, 0.4f, bootHost.NextSeed() + (uint)i);
        }

        for (int i = 0; i < canvases.Length; i++)
        {
            Canvas c = canvases[i];
            if (c == null) continue;
            bool show = inCockpit && alpha > 0.01f;
            if (c.enabled != show) c.enabled = show;
            if (!show) continue;
            if (Mathf.Abs(groups[i].alpha - alpha) > 0.01f) groups[i].alpha = alpha;
            shells[i].StepAmbient(dt);
            glitches[i].Step(dt);
        }

        if (!inCockpit || alpha <= 0.01f) return;
        if (navRadar != null) navRadar.Step(dt);
        if (engArc != null) engArc.Step(plant != null ? plant.Heat : 0f, dt);
        if (rampBar != null) rampBar.Step(ramp != null ? ramp.Open : 0f, dt);
        if (gunBar != null) gunBar.Step(bellyGun != null && bellyGun.enabled ? bellyGun.Charge : 0f, dt);
        float now = Time.time;
        for (int i = 0; i < commsBars.Length; i++)
            if (commsBars[i] != null)
                commsBars[i].Step(0.45f + 0.4f * (0.5f + 0.5f * Mathf.Sin(now * (1.8f + i * 0.7f) + i * 1.1f)), dt);

        if (Time.unscaledTime < nextSample) return;
        nextSample = Time.unscaledTime + 0.28f;

        float powerGain = plant != null ? plant.AvailablePower : 1f;
        bool online = !carrier.disabled && (bridge == null || !bridge.IsDetached()) && powerGain > 0.1f;

        MegaplanePrimaryFlightDisplay.UpdateRadarBlips(navRadar, carrier, 12000f);
        if (navMetrics != null)
        {
            int hdg = Mathf.RoundToInt(carrier.transform.eulerAngles.y) % 360;
            AvText.Set(navMetrics, "HDG " + hdg.ToString("000", CultureInfo.InvariantCulture) +
                "\nGS  " + UnitConverter.SpeedReading(carrier.speed) +
                "\nAGL " + UnitConverter.AltitudeReading(Mathf.Max(0, Mathf.RoundToInt(carrier.radarAlt))));
        }
        if (commsMetrics != null)
        {
            AvText.Set(commsMetrics, online ? "TACNET LOCK\nCARRIER MESH OK\nIFF ACTIVE" : "LINK DEGRADED\nBUS LOW");
        }
        if (engMetrics != null)
        {
            int pPct = Mathf.RoundToInt(powerGain * 100f);
            int tPct = flight != null ? Mathf.RoundToInt(flight.Thrust * 100f) : 100;
            AvText.Set(engMetrics, "REACTOR " + pPct.ToString(CultureInfo.InvariantCulture) +
                "%\nTHRUST  " + tPct.ToString(CultureInfo.InvariantCulture) +
                "%\nLIFT    " + (flight != null ? Mathf.RoundToInt(flight.Lift * 100f).ToString(CultureInfo.InvariantCulture) : "0") + "%");
        }
        if (cargoMetrics != null)
        {
            string bayText = MegaplaneBayControls.TryBay(carrier, out MegaplaneBay bay, out MegaplaneBayOperations ops)
                ? "FWD " + MegaplaneBayControls.Label(ops.Phase(bay, 0)) + "\nAFT " + MegaplaneBayControls.Label(ops.Phase(bay, 1))
                : "NO BAY FITTED";
            string gunText = bellyGun != null && bellyGun.enabled ? "\n" + bellyGun.Label + ": " + bellyGun.Status : "";
            AvText.Set(cargoMetrics, bayText + gunText);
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
            partImage.color = Color.clear;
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
    private int shownQueuedDrops = -1, shownGunCount = -1;
    private string shownQueuedDetail, shownGunLabel, shownGunStatus, shownGunText, shownGunDetail;
    private bool bayValid;
    private readonly FighterBayPhase[] shownPhases = new FighterBayPhase[MegaplaneBay.Count];
    private readonly int[] shownTenths = new int[MegaplaneBay.Count];
    private readonly System.Text.StringBuilder bayText = new System.Text.StringBuilder();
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
        if (carrier.TryGetComponent(out MegaplaneBellyGun gun) && gun.enabled) return BellyGun(gun);
        if (!MegaplaneBayControls.TryBay(carrier, out var bay, out var operations)) return false;
        bool busy = false, approach = false, clearing = false, changed = !bayValid;
        for (int i = 0; i < MegaplaneBay.Count; i++)
        {
            FighterBayPhase phase = operations.Phase(bay, i);
            busy |= InProgress(phase);
            approach |= MegaplaneBayControls.Approaching(phase);
            clearing |= phase == FighterBayPhase.Clearing;
            int tenths = SlotTenths(bay, i, phase);
            changed |= phase != shownPhases[i] || tenths != shownTenths[i];
            shownPhases[i] = phase;
            shownTenths[i] = tenths;
        }
        if (changed) shownBayDetail = BaySlots(bay);
        bayValid = true;
        if (!busy) return false;
        string reason = approach ? bay.DeckHoldReason : null;
        tone = reason != null || clearing ? HudTone.Caution : HudTone.Info;
        text = reason ?? "FIGHTER BAY";
        detail = shownBayDetail;
        return true;
    }

    private string BaySlots(MegaplaneBay bay)
    {
        bayText.Clear();
        for (int i = 0; i < MegaplaneBay.Count; i++)
        {
            if (!bay.Fitted(i)) continue;
            if (bayText.Length > 0) bayText.Append(" / ");
            bayText.Append(MegaplaneBayControls.SlotName(i)).Append(' ').Append(SlotLabel(shownPhases[i], shownTenths[i]));
        }
        return bayText.ToString();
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

    private bool BellyGun(MegaplaneBellyGun gun)
    {
        if (!gun.Selected && gun.Phase == BellyGunPhase.Stowed) return false;
        string label = gun.Label, status = gun.Status;
        int count = gun.IsLaser ? Mathf.RoundToInt(gun.Charge * 100f) : gun.Station != null ? gun.Station.Ammo : 0;
        if (count != shownGunCount || label != shownGunLabel)
        {
            shownGunCount = count;
            shownGunDetail = count + (gun.IsLaser ? "% BANK" : " ROUNDS");
        }
        if (status != shownGunStatus || label != shownGunLabel)
        {
            shownGunLabel = label;
            shownGunStatus = status;
            shownGunText = label + " " + status;
        }
        text = shownGunText;
        detail = shownGunDetail;
        progress = gun.Progress;
        if (!gun.Ready) tone = HudTone.Caution;
        return true;
    }

    private static bool InProgress(FighterBayPhase phase) => phase == FighterBayPhase.Servicing ||
        phase == FighterBayPhase.Launching || phase >= FighterBayPhase.Marshal;

    protected override void Write(HudLineHandle line) => line.Set(tone, text, detail, progress);
}
