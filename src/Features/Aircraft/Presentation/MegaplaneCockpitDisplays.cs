using System;
using System.Collections.Generic;
using System.Globalization;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Immersion;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using Cysharp.Text;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

using Cockpit = global::Cockpit;

/// <summary>
/// Hands the Groza's own values to its displays (<see cref="CockpitGlass"/>, pages in Domain/MegaplaneGlass.cs), cuts their current with the
/// reactor's, and lets them blink when the bridge or a pod is hit.
/// </summary>
internal sealed class MegaplaneGlassFeed : MonoBehaviour, ICockpitGlassFeed
{
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private AeroPart bridge;
    [SerializeField] private AeroPart[] pods;
    [SerializeField] private Renderer[] painted;
    private CockpitGlass glass;
    private MegaplaneReactor reactor;
    private MegaplaneFlight flight;
    private MegaplaneGear gear;
    private MegaplaneRamp ramp;
    private MegaplaneBellyGun gun;
    private MegaplaneDefence defence;
    private MegaplaneFireControl fire;
    private AeroPart coolLeft, coolRight;
    private float lastHealth = 1f, nextLook;

    /// <summary>Counts the hits on the bridge and the pods.</summary>
    internal int Hits { get; private set; }
    /// <summary>The boot of the player's own displays; a ship somebody else flies has long been awake, and so has this one until its pilot sits down.</summary>
    internal bool Booting => glass != null && !glass.Waiting && !glass.Operational && GameManager.IsLocalAircraft(aircraft);
    internal BootFrameState Boot => glass != null ? glass.Boot : default;

    internal static void Install(Aircraft aircraft, Dictionary<string, Transform> nodes, Renderer tactical)
    {
        if (GameManager.IsHeadless || Application.isBatchMode) return;
        var panes = new Dictionary<string, Transform>(nodes, StringComparer.Ordinal);
        if (tactical != null) panes["TacticalScreen"] = tactical.transform;
        MegaplanePrimaryFlightFaces.AddPanes(aircraft.transform, nodes, panes, tactical != null ? tactical.gameObject.layer : aircraft.gameObject.layer);
        AeroPart section = nodes.TryGetValue("FlightDeck_Displays", out Transform desk) ? desk.GetComponentInParent<AeroPart>(true) : null;
        CockpitGlass.Install(aircraft, section, panes, MegaplaneGlass.Spec.Key);

        var feed = aircraft.gameObject.AddComponent<MegaplaneGlassFeed>();
        feed.aircraft = aircraft;
        feed.bridge = section;
        feed.pods = new AeroPart[GrozaPlantPage.Pods];
        for (int i = 0; i < feed.pods.Length; i++)
            if (nodes.TryGetValue("Pod_" + (i < 4 ? "L" : "R") + (i % 4 + 1), out Transform pod)) feed.pods[i] = pod.GetComponentInParent<AeroPart>(true);
        // The model's painted pages lie on one mesh with several screens; the kit only darkens a mesh that is one screen.
        var previews = new List<Renderer>(3);
        foreach (string name in new[] { "FlightDeck_Displays", "FlightDeck_OutboardScreens", "FlightDeck_StandbyScreens" })
            if (nodes.TryGetValue(name, out Transform mesh) && mesh.TryGetComponent(out Renderer picture)) previews.Add(picture);
        feed.painted = previews.ToArray();
    }

    private void Start()
    {
        glass = GetComponent<CockpitGlass>();
        reactor = GetComponent<MegaplaneReactor>();
        flight = GetComponent<MegaplaneFlight>();
        gear = GetComponent<MegaplaneGear>();
        ramp = GetComponent<MegaplaneRamp>();
        gun = GetComponent<MegaplaneBellyGun>();
        defence = GetComponent<MegaplaneDefence>();
        fire = GetComponent<MegaplaneFireControl>();
        foreach (AeroPart part in GetComponentsInChildren<AeroPart>(true))
        {
            if (part.name == "coolant_L") coolLeft = part;
            else if (part.name == "coolant_R") coolRight = part;
        }
        var dark = new MaterialPropertyBlock();
        dark.SetColor(ShaderIds.BaseColor, new Color(0.012f, 0.016f, 0.018f));
        dark.SetColor(ShaderIds.EmissionColor, Color.black);
        for (int i = 0; painted != null && i < painted.Length; i++)
            if (painted[i] != null) painted[i].SetPropertyBlock(dark);
    }

    private void Update()
    {
        if (aircraft == null || Time.time < nextLook) return;
        nextLook = Time.time + 0.1f;
        if (glass != null) glass.Cut = reactor != null && reactor.AvailablePower <= 0.04f;
        float sum = MegaplaneFlight.PodHealth(bridge);
        for (int i = 0; i < pods.Length; i++) sum += MegaplaneFlight.PodHealth(pods[i]);
        float health = sum / (pods.Length + 1);
        if (health < lastHealth - 0.015f)
        {
            Hits++;
            if (glass != null) glass.Disturb(0.35f + Mathf.Clamp01((lastHealth - health) * 2.4f) * 0.65f);
        }
        lastHealth = health;
    }

    public void Feed(GlassData d)
    {
        ControlInputs input = aircraft.GetInputs();
        Vector3 velocity = aircraft.rb != null ? aircraft.rb.linearVelocity : Vector3.zero;
        float ground = Mathf.Sqrt(velocity.x * velocity.x + velocity.z * velocity.z);

        GrozaPlantPage plant = d.Page<GrozaPlantPage>();
        bool hurt = false;
        for (int i = 0; i < pods.Length; i++)
        {
            plant.Pod[i] = MegaplaneFlight.PodHealth(pods[i]);
            hurt |= plant.Pod[i] < 0.99f;
        }
        plant.Power = reactor != null ? reactor.AvailablePower : 1f;
        plant.Heat = reactor != null ? Mathf.Clamp01(reactor.State * 0.1f) : 0f; // the state is what every computer in the game knows
        plant.Thrust = flight != null ? flight.Thrust : 1f;
        plant.CoolLeft = coolLeft != null ? MegaplaneFlight.PodHealth(coolLeft) : 1f;
        plant.CoolRight = coolRight != null ? MegaplaneFlight.PodHealth(coolRight) : 1f;

        GrozaLiftPage lift = d.Page<GrozaLiftPage>();
        lift.Lift = flight != null ? flight.Lift : 0f;
        lift.Nose = flight != null ? flight.NoseThrust : 0f;
        lift.Doors = gear != null ? gear.Door : 0f;
        lift.Legs = gear != null ? gear.Leg : 0f;
        lift.Brake = input != null ? Mathf.Clamp01(input.brake) : 0f;
        if (gear != null) d.Gear = gear.Leg >= 0.999f ? GlassGear.Down : gear.Leg <= 0.001f && gear.Door <= 0.001f ? GlassGear.Up : GlassGear.Moving;

        GrozaNavigationPage navigation = d.Page<GrozaNavigationPage>();
        navigation.Track = ground < 0.5f ? float.NaN : Mathf.Repeat(Mathf.Atan2(velocity.x, velocity.z) * Mathf.Rad2Deg, 360f);
        navigation.GroundSpeed = ground;
        navigation.HoldHeading = flight != null ? flight.Heading : d.Heading;
        navigation.HoldAltitude = flight != null ? flight.HoldAltitude : d.Altitude;

        GrozaClimbPage climb = d.Page<GrozaClimbPage>();
        climb.Keep(d.Climb, Time.time);
        climb.Path = ground > 1f ? Mathf.Atan2(velocity.y, ground) * Mathf.Rad2Deg : float.NaN;

        GrozaControlsPage controls = d.Page<GrozaControlsPage>();
        controls.Roll = input != null ? Mathf.Clamp(input.roll, -1f, 1f) : 0f;
        controls.Pitch = input != null ? Mathf.Clamp(input.pitch, -1f, 1f) : 0f;
        controls.Yaw = input != null ? Mathf.Clamp(input.yaw, -1f, 1f) : 0f;
        controls.Brake = lift.Brake;

        Bays(d, d.Page<GrozaBayPage>());

        GrozaDefencePage defend = d.Page<GrozaDefencePage>();
        defend.Tracked = defence != null && aircraft.IsServer ? defence.Tracked : -1;
        defend.Fire = fire == null ? null : fire.FireMode == GrozaFireMode.HoldFire ? "HOLD FIRE" : fire.FireMode == GrozaFireMode.SelectedOnly ? "SELECTED ONLY" : "ALL THREATS";

        byte state = reactor != null ? reactor.State : (byte)0;
        if (state >= 7) d.Alert(GlassLevel.Warning, "REACTOR HOT");
        else if (state >= 2) d.Alert(GlassLevel.Caution, "REACTOR WARM");
        if (plant.Thrust < 0.5f) d.Alert(GlassLevel.Warning, "LOW THRUST");
        else if (hurt) d.Alert(GlassLevel.Caution, "POD DAMAGE");
        if (plant.Power < 0.99f) d.Alert(GlassLevel.Caution, "DERATED");
        d.Row("REACTOR", plant.Power * 100f, "%", 0, plant.Power < 0.3f ? GlassLevel.Warning : plant.Power < 0.99f ? GlassLevel.Caution : GlassLevel.None, plant.Power);
        d.Row("THRUST", plant.Thrust * 100f, "%", 0, plant.Thrust < 0.5f ? GlassLevel.Warning : plant.Thrust < 0.99f ? GlassLevel.Caution : GlassLevel.None, plant.Thrust);
    }

    private void Bays(GlassData d, GrozaBayPage page)
    {
        bool fitted = MegaplaneBayControls.TryBay(aircraft, out MegaplaneBay bay, out MegaplaneBayOperations operations);
        page.Hold = fitted ? bay.DeckHoldReason : null;
        for (int i = 0; i < GrozaBayPage.Berths; i++)
        {
            page.Away[i] = float.NaN;
            page.Berth[i] = null;
            if (!fitted || !bay.Fitted(i)) continue;
            FighterBayPhase phase = operations.Phase(bay, i);
            page.Berth[i] = MegaplaneBayControls.Label(phase);
            page.Level[i] = phase == FighterBayPhase.Ready ? GlassLevel.Normal : phase == FighterBayPhase.Empty || phase == FighterBayPhase.Airborne ? GlassLevel.None : GlassLevel.Caution;
            if (phase == FighterBayPhase.Airborne && bay.Released[i] != null && !bay.Released[i].disabled)
                page.Away[i] = Vector3.Distance(transform.position, bay.Released[i].transform.position) * 0.001f;
        }
        bool armed = gun != null && gun.enabled;
        page.Gun = armed ? gun.Label : null;
        page.GunState = armed ? gun.Status : null;
        page.Charge = armed ? gun.Charge : 0f;
        page.Ramp = ramp != null ? ramp.Open : 0f;
        page.Cargo = ramp != null ? ramp.RemainingCargo : 0;
        page.Dropping = ramp != null && ramp.QueuedDrops > 0;
        if (page.Ramp > 0.01f) d.Alert(GlassLevel.Caution, "RAMP OPEN");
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
    private readonly ulong[] readoutHashes = new ulong[Fields.Length];
    private readonly int[] podStates = new int[8];
    private PlayerSettings.UnitSystem shownUnits;
    private readonly string[] podLabels = { "1", "2", "3", "4", "1", "2", "3", "4" };
    private MegaplaneReactor reactor;
    private MegaplaneGlassFeed glass;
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
            glass = aircraft.GetComponent<MegaplaneGlassFeed>();
        }
    }

    private void LateUpdate()
    {
        if (readouts == null || readouts.Length == 0 || readouts[0] == null ||
            !readouts[0].renderer.enabled || Time.unscaledTime < nextSample) return;
        nextSample = Time.unscaledTime + .12f;

        bool online = aircraft != null && aircraft.rb != null && !aircraft.disabled &&
                      bridge != null && !bridge.IsDetached() && (reactor == null || reactor.AvailablePower > .04f);

        BootFrameState boot = glass != null ? glass.Boot : default;
        bool booting = glass != null && glass.Booting;
        float gain = !booting ? 1f : boot.IsDark ? 0f : boot.EmissionGain * boot.ScreenFlicker;
        int litLeds = booting ? boot.LedLitCount : podLenses.Length;

        if (online && gain > 0.05f)
        {
            Color readoutInk = palette.Accent.WithAlpha(Mathf.Clamp01(gain));
            for (int i = 0; i < readouts.Length; i++)
                AvBind.Color(readouts[i], readoutInk);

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
            {
                if (readouts[i] != null) readouts[i].SetCharArray(Array.Empty<char>(), 0, 0);
                readoutHashes[i] = 0UL;
            }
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
                AvBind.Color(lens, c.WithAlpha(Mathf.Clamp01(gain)));
            }
        }
    }

    private void Write(int index, int sample)
    {
        if (powered && sample == last[index]) return;
        last[index] = sample;
        TextMeshPro target = readouts[index];
        if (target == null) return;
        using (var sb = ZString.CreateStringBuilder())
        {
            if (index == 0) sb.Append(UnitConverter.SpeedReading(sample / 3.6f));
            else if (index == 1)
            {
                sb.Append(sample, "000");
                sb.Append('°');
            }
            else if (index == 2) sb.Append(UnitConverter.AltitudeReading(sample));
            else sb.Append(UnitConverter.ClimbRateReading(sample / 10f));
            AvZString.Set(target, sb.AsArraySegment(), ref readoutHashes[index]);
        }
    }
}

/// <summary>The fourteen lamps with engraved caps on the glareshield (the lamp surface is in MegaplaneFlightPages.cs).</summary>
internal sealed partial class MegaplanePrimaryFlightDisplay : MonoBehaviour
{
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Renderer lampRenderer;
    [SerializeField] private AeroPart[] pods;
    private Mesh lampGeometry;
    private MegaplaneReactor reactor;
    private MegaplaneFlight flight;
    private MegaplaneGear gear;
    private MegaplaneRamp ramp;
    private MegaplaneGlassFeed glass;
    private LampSurface lamps;
    private float nextRefresh;

    internal static void Install(Aircraft aircraft, Dictionary<string, Transform> nodes, List<Renderer> cockpit, int layer)
    {
        if (GameManager.IsHeadless || Application.isBatchMode) return;
        if (Shader.Find("Universal Render Pipeline/Lit") == null) return;
        Renderer caps = MegaplanePrimaryFlightFaces.InstallLampsOnly(nodes, MegaplaneArt.SystemsDisplay(), layer, out Mesh geometry);
        if (caps == null) return;
        var controller = caps.gameObject.AddComponent<MegaplanePrimaryFlightDisplay>();
        controller.aircraft = aircraft;
        controller.lampRenderer = caps;
        controller.lampGeometry = geometry;
        cockpit.Add(caps);
        controller.pods = new AeroPart[8];
        for (int i = 0; i < controller.pods.Length; i++)
            if (nodes.TryGetValue("Pod_" + (i < 4 ? "L" : "R") + (i % 4 + 1), out Transform engine))
                controller.pods[i] = engine.GetComponentInParent<AeroPart>(true);
    }

    private void Start()
    {
        if (aircraft == null || lampRenderer == null) return;
        reactor = aircraft.GetComponent<MegaplaneReactor>();
        flight = aircraft.GetComponent<MegaplaneFlight>();
        gear = aircraft.GetComponent<MegaplaneGear>();
        ramp = aircraft.GetComponent<MegaplaneRamp>();
        glass = aircraft.GetComponent<MegaplaneGlassFeed>();
        CockpitThemePalette palette = CockpitThemePalette.Resolve(CockpitThemePreset.GrozaHeavy);
        lamps = new LampSurface(lampRenderer, in palette);
    }

    private void LateUpdate()
    {
        if (lamps == null || aircraft == null || aircraft.rb == null || !lampRenderer.enabled) return;
        BootFrameState boot = glass != null ? glass.Boot : default;
        bool dark = aircraft.disabled || (reactor != null && reactor.AvailablePower <= .04f);
        lamps.SetGain(dark ? 0f : glass == null || !glass.Booting ? 1f : boot.IsDark ? 0f : boot.EmissionGain * boot.ScreenFlicker);
        if (Time.unscaledTime < nextRefresh) return;
        nextRefresh = Time.unscaledTime + 0.25f;
        ShowLamps();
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

    // Cells of the painted atlas, in the order ExtractDisplayFrames gives the pages.
    private static readonly string[] PageNames = { "Centre", "PilotInner", "PilotOuter", "CopilotInner", "CopilotOuter", "PilotDesk" };

    /// <summary>Gives every screen on the meshes of several screens a node of its own, with a flat mesh of its size for the kit to measure.</summary>
    internal static void AddPanes(Transform ship, Dictionary<string, Transform> nodes, Dictionary<string, Transform> panes, int layer)
    {
        // The systems screen is only a place in the model.
        if (nodes.TryGetValue("SystemsScreen", out Transform socket))
        {
            Transform plate = new GameObject("FlightDeck_Glass_Systems") { layer = layer }.transform;
            plate.SetParent(socket, false);
            plate.localPosition = Vector3.back * .004f;
            panes["SystemsScreen"] = plate;
        }
        if (nodes.TryGetValue("FlightDeck_Displays", out Transform desk) && ExtractDisplayFrames(desk, out MegaplaneQuadFrame[] primary, out MegaplaneQuadFrame[] pages))
        {
            foreach (MegaplaneQuadFrame frame in primary) Pane(desk, frame, ship.InverseTransformPoint(desk.TransformPoint(frame.Center)).x < 0f ? "PilotFlight" : "CopilotFlight");
            for (int i = 0; i < pages.Length; i++) if (pages[i].Width > 0.02f) Pane(desk, pages[i], PageNames[i]);
        }
        // Three separate faces: one at each end of the panel and the second pilot's desk.
        if (!nodes.TryGetValue("FlightDeck_OutboardScreens", out Transform outboard) || !outboard.TryGetComponent(out MeshFilter filter)) return;
        Mesh mesh = filter.sharedMesh;
        if (mesh == null || !mesh.isReadable) return;
        Vector3[] points = mesh.vertices, normals = mesh.normals;
        Vector2[] uvs = mesh.uv;
        int[] faces = mesh.triangles;
        var port = new List<int>(6);
        var starboard = new List<int>(6);
        var copilot = new List<int>(6);
        for (int i = 0; i + 2 < faces.Length; i += 3)
        {
            float x = ship.InverseTransformPoint(outboard.TransformPoint((points[faces[i]] + points[faces[i + 1]] + points[faces[i + 2]]) / 3f)).x;
            List<int> into = x < 0f ? port : x > 1.7f ? starboard : copilot;
            into.Add(faces[i]); into.Add(faces[i + 1]); into.Add(faces[i + 2]);
        }
        Part(port, "OutboardPort");
        Part(starboard, "OutboardStarboard");
        Part(copilot, "CopilotDesk");

        void Part(List<int> of, string name)
        {
            if (of.Count >= 3 && MegaplaneQuadFrame.TryFromMeshVertices(points, normals, uvs, of.ToArray(), 0, of.Count, out MegaplaneQuadFrame frame)) Pane(outboard, frame, name);
        }

        void Pane(Transform under, MegaplaneQuadFrame frame, string name)
        {
            float w = frame.Width * .5f, h = frame.Height * .5f;
            var quad = new Mesh
            {
                name = "FlightDeck_Glass_" + name,
                vertices = new[] { new Vector3(-w, -h), new Vector3(-w, h), new Vector3(w, h), new Vector3(w, -h) },
                triangles = new[] { 0, 1, 2, 0, 2, 3 },
            };
            var go = new GameObject(quad.name, typeof(MeshFilter)) { layer = layer };
            go.GetComponent<MeshFilter>().sharedMesh = quad;
            go.transform.SetParent(under, false);
            go.transform.localPosition = frame.Center;
            go.transform.localRotation = Quaternion.LookRotation(-frame.Normal, frame.Up);
            panes[quad.name] = go.transform;
        }
    }

    /// <summary>Extracts exact physical quad bases for both cell-0 primary PFDs and the 6 auxiliary pages.</summary>
    private static bool ExtractDisplayFrames(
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
