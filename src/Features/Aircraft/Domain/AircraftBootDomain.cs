using System;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>
/// Canonical identifiers for the shipped Boscali Summer aircraft with boot profiles.
/// </summary>
internal enum AircraftId : byte
{
    Groza = 0,
    Nightjar = 1,
    Skylark = 2,
    Sv78 = 3,
    Kr37 = 4,
    Gigafly = 5,
    Rh68 = 6,
    Hx42 = 7,
}

/// <summary>
/// Deterministic cockpit avionics boot state machine phases.
/// </summary>
internal enum BootPhase : byte
{
    ColdDark = 0,
    PowerSurge = 1,
    SilhouetteScan = 2,
    SubsystemPost = 3,
    IrisReveal = 4,
    Operational = 5,
    Shutdown = 6,
    Faulted = 7,
    /// <summary>The mark of the pilot's side, between the power and the outline.</summary>
    FactionMark = 8,
}

/// <summary>
/// Status of an individual Power-On Self-Test (POST) subsystem row.
/// </summary>
internal enum PostItemState : byte
{
    Pending = 0,
    Testing = 1,
    Pass = 2,
    Warn = 3,
    Fail = 4,
}

/// <summary>
/// Discrete audio cues emitted on phase/POST transitions by <see cref="BootTimeline"/>.
/// </summary>
internal enum BootSoundCue : byte
{
    None = 0,
    PowerRelay = 1,
    ScanSweep = 2,
    PostTick = 3,
    PostPass = 4,
    PostWarn = 5,
    BootComplete = 6,
    Shutdown = 7,
    FaultBuzz = 8,
}

/// <summary>
/// Semantic marker kind for wireframe blueprint callouts.
/// </summary>
internal enum CalloutKind : byte
{
    Radar = 0,
    Cockpit = 1,
    Propulsion = 2,
    WeaponBay = 3,
    Sensor = 4,
    Rotor = 5,
    Special = 6,
}

/// <summary>
/// Single normalized vector segment in [-1..1] local wireframe space.
/// Top view: +X starboard, +Y nose forward.
/// Side view: +X nose forward, +Y dorsal up.
/// Front view: +X starboard, +Y dorsal up.
/// </summary>
internal readonly struct WireframeSegment
{
    public readonly float X0;
    public readonly float Y0;
    public readonly float X1;
    public readonly float Y1;
    /// <summary>0 = primary outer silhouette, 1 = structural/control line, 2 = propulsion/rotor/detail.</summary>
    public readonly byte Group;
    /// <summary>Relative stroke weight multiplier (1.0 nominal).</summary>
    public readonly float Weight;

    public WireframeSegment(float x0, float y0, float x1, float y1, byte group = 0, float weight = 1f)
    {
        X0 = x0;
        Y0 = y0;
        X1 = x1;
        Y1 = y1;
        Group = group;
        Weight = weight;
    }
}

/// <summary>
/// Blueprint node marker rendered on the wireframe silhouette during scan/POST.
/// </summary>
internal readonly struct WireframeCallout
{
    public readonly float X;
    public readonly float Y;
    public readonly CalloutKind Kind;
    public readonly string Tag;

    public WireframeCallout(float x, float y, CalloutKind kind, string tag)
    {
        X = x;
        Y = y;
        Kind = kind;
        Tag = tag ?? string.Empty;
    }
}

/// <summary>
/// Complete multi-view wireframe specification for one aircraft.
/// </summary>
internal sealed class AircraftWireframeSpec
{
    public readonly AircraftId Id;
    public readonly string DisplayCode;
    public readonly string DisplayName;
    public readonly string SpanLabel;
    public readonly string LengthLabel;
    public readonly float TopAspect;
    public readonly WireframeSegment[] TopSegments;
    public readonly WireframeSegment[] SideSegments;
    public readonly WireframeSegment[] FrontSegments;
    public readonly WireframeCallout[] Callouts;

    public AircraftWireframeSpec(
        AircraftId id,
        string displayCode,
        string displayName,
        string spanLabel,
        string lengthLabel,
        float topAspect,
        WireframeSegment[] topSegments,
        WireframeSegment[] sideSegments,
        WireframeSegment[] frontSegments,
        WireframeCallout[] callouts)
    {
        Id = id;
        DisplayCode = displayCode ?? string.Empty;
        DisplayName = displayName ?? string.Empty;
        SpanLabel = spanLabel ?? string.Empty;
        LengthLabel = lengthLabel ?? string.Empty;
        TopAspect = topAspect > 0.1f ? topAspect : 1f;
        TopSegments = topSegments ?? Array.Empty<WireframeSegment>();
        SideSegments = sideSegments ?? Array.Empty<WireframeSegment>();
        FrontSegments = frontSegments ?? Array.Empty<WireframeSegment>();
        Callouts = callouts ?? Array.Empty<WireframeCallout>();
    }
}

/// <summary>
/// Single subsystem check scheduled within the <see cref="BootPhase.SubsystemPost"/> window.
/// </summary>
internal readonly struct BootPostEntry
{
    public readonly string Code;
    public readonly string Detail;
    public readonly float Start01;
    public readonly float End01;
    public readonly bool WarningAllowed;

    public BootPostEntry(string code, string detail, float start01, float end01, bool warningAllowed = false)
    {
        Code = code ?? string.Empty;
        Detail = detail ?? string.Empty;
        Start01 = start01;
        End01 = end01;
        WarningAllowed = warningAllowed;
    }
}

/// <summary>
/// Identity copy, LED count, and 6-row POST table of an aircraft. The choreography has the same times in every cockpit.
/// </summary>
internal sealed class BootProfile
{
    public const int PostCount = 6;

    // One boot for all aircraft (the display standard): the phases never differ, only what they show.
    public const float PowerSeconds = 0.40f, MarkSeconds = 0.95f, OutlineSeconds = 1.10f, SelfTestSeconds = 1.55f, RevealSeconds = 0.45f;
    public const float ShutdownSeconds = 0.45f;
    /// <summary>How much later each further screen of a cockpit starts.</summary>
    public const float StaggerSeconds = 0.09f;

    /// <summary>For cockpits that bring their own self-test lines.</summary>
    public static readonly BootProfile Standard = new BootProfile(AircraftId.Kr37, "", "", "", "", "READY", 0f, 0f, 0f, 0f, 0f, 8, null);


    public readonly AircraftId Id;
    public readonly string Designation;
    public readonly string Nickname;
    public readonly string BusHeader;
    public readonly string OsTag;
    public readonly string ReadyBanner;
    public readonly float PowerSurgeDuration;
    public readonly float MarkDuration;
    public readonly float SilhouetteScanDuration;
    public readonly float SubsystemPostDuration;
    public readonly float IrisRevealDuration;
    public readonly float ShutdownDuration;
    public readonly int LedCount;
    public readonly BootPostEntry[] PostItems;

    public float TotalBootDuration =>
        PowerSurgeDuration + MarkDuration + SilhouetteScanDuration + SubsystemPostDuration + IrisRevealDuration;

    public BootProfile(
        AircraftId id,
        string designation,
        string nickname,
        string busHeader,
        string osTag,
        string readyBanner,
        float powerSurgeDuration,
        float silhouetteScanDuration,
        float subsystemPostDuration,
        float irisRevealDuration,
        float shutdownDuration,
        int ledCount,
        BootPostEntry[] postItems)
    {
        Id = id;
        Designation = designation ?? string.Empty;
        Nickname = nickname ?? string.Empty;
        BusHeader = busHeader ?? string.Empty;
        OsTag = osTag ?? string.Empty;
        ReadyBanner = readyBanner ?? string.Empty;
        _ = powerSurgeDuration; _ = silhouetteScanDuration; _ = subsystemPostDuration; _ = irisRevealDuration; _ = shutdownDuration;
        PowerSurgeDuration = PowerSeconds;
        MarkDuration = MarkSeconds;
        SilhouetteScanDuration = OutlineSeconds;
        SubsystemPostDuration = SelfTestSeconds;
        IrisRevealDuration = RevealSeconds;
        ShutdownDuration = ShutdownSeconds;
        LedCount = ledCount < 8 ? 8 : (ledCount > 12 ? 12 : ledCount);
        PostItems = postItems != null && postItems.Length == PostCount
            ? postItems
            : BuildDefaultPosts();
    }

    public string GetStatusLabel(BootPhase phase)
    {
        switch (phase)
        {
            case BootPhase.ColdDark: return "BUS OFF";
            case BootPhase.PowerSurge: return "PWR SURGE";
            case BootPhase.FactionMark: return "IDENTITY";
            case BootPhase.SilhouetteScan: return "AIRFRAME SCAN";
            case BootPhase.SubsystemPost: return "SYSTEM POST";
            case BootPhase.IrisReveal: return "OPTICS SYNC";
            case BootPhase.Operational: return ReadyBanner;
            case BootPhase.Shutdown: return "PWR DOWN";
            case BootPhase.Faulted: return "BUS FAULT";
            default: return "STANDBY";
        }
    }

    private static BootPostEntry[] BuildDefaultPosts() => new[]
    {
        new BootPostEntry("BUS INIT", "PRIMARY 28VDC / 400HZ", 0.00f, 0.19f),
        new BootPostEntry("FCS/FBW", "TRIPLEX SERVO SYNC", 0.14f, 0.34f),
        new BootPostEntry("PROPULSION", "FADEC LOOP READY", 0.30f, 0.50f),
        new BootPostEntry("SENSORS/RADAR", "ARRAY BIT NOMINAL", 0.45f, 0.68f),
        new BootPostEntry("SMS/WEAPONS", "STORES BUS VERIFY", 0.62f, 0.84f),
        new BootPostEntry("DATALINK", "IFF / TACNET LOCK", 0.78f, 1.00f),
    };

    private static readonly BootProfile[] Profiles =
    {
        // 0: Groza — KY-44 heavy flying fortress / airborne carrier
        new BootProfile(
            AircraftId.Groza,
            "KY-44",
            "GROZA",
            "KY-44 COMMAND DECK // REACTOR BUS",
            "OS-G4.8 // HEAVY-STRAT",
            "COMMAND ONLINE",
            0.34f, 0.78f, 1.15f, 0.52f, 0.75f, 12,
            new[]
            {
                new BootPostEntry("BUS INIT", "FISSION AUX 440VAC", 0.00f, 0.18f),
                new BootPostEntry("FCS/FBW", "TWIN-BOOM QUAD TRIM", 0.13f, 0.33f),
                new BootPostEntry("PROPULSION", "8x POD + CORE LOOP", 0.28f, 0.52f),
                new BootPostEntry("SENSORS/RADAR", "AEW / CIWS DOME BIT", 0.46f, 0.69f),
                new BootPostEntry("SMS/WEAPONS", "BAY / RAILGUN CAPS", 0.64f, 0.85f, true),
                new BootPostEntry("DATALINK", "WING / CARRIER MESH", 0.80f, 1.00f),
            }),

        // 1: Nightjar — XF-72 hypersonic waverider
        new BootProfile(
            AircraftId.Nightjar,
            "XF-72",
            "NIGHTJAR",
            "XF-72 X-AVIONICS // CRYOGENIC BUS",
            "NJ-2080 // EXOATM",
            "WAVERIDER LIVE",
            0.26f, 0.66f, 0.92f, 0.44f, 0.60f, 10,
            new[]
            {
                new BootPostEntry("BUS INIT", "CRYO-BUS / ITO GLAZE", 0.00f, 0.18f),
                new BootPostEntry("FCS/FBW", "RCS VERNIER + CHINE", 0.14f, 0.34f),
                new BootPostEntry("PROPULSION", "2D TVC / ARP-7 CHECK", 0.29f, 0.50f),
                new BootPostEntry("SENSORS/RADAR", "EOTS / 6x DAS ALIGN", 0.44f, 0.68f),
                new BootPostEntry("SMS/WEAPONS", "4x STEALTH BAY DOORS", 0.62f, 0.84f),
                new BootPostEntry("DATALINK", "LPI LASER / SAT SYNC", 0.78f, 1.00f),
            }),

        // 2: Skylark — VS-4 quad-fan eVTOL scout-attacker
        new BootProfile(
            AircraftId.Skylark,
            "VS-4",
            "SKYLARK",
            "VS-4 QUAD-DUCT // TACTICAL BUS",
            "SK-4.2 // VTOL-SCOUT",
            "DUCTS ARMED",
            0.24f, 0.56f, 0.80f, 0.38f, 0.52f, 8,
            new[]
            {
                new BootPostEntry("BUS INIT", "HV-CELL + AVIONICS", 0.00f, 0.19f),
                new BootPostEntry("FCS/FBW", "HOVER MIX / CANARDS", 0.14f, 0.35f),
                new BootPostEntry("PROPULSION", "4x DUCT VANE SWEEP", 0.30f, 0.52f),
                new BootPostEntry("SENSORS/RADAR", "IRST / RECON OPTICS", 0.47f, 0.69f),
                new BootPostEntry("SMS/WEAPONS", "COIL GUN / HARDPOINT", 0.64f, 0.85f),
                new BootPostEntry("DATALINK", "C2 MAST / SPOT LINK", 0.80f, 1.00f),
            }),

        // 3: Sv78 — SV-78 Shearwater stealth stop-fold tiltrotor
        new BootProfile(
            AircraftId.Sv78,
            "SV-78",
            "SHEARWATER",
            "XVS-4K OPTICAL // TILT-ROTOR BUS",
            "SW-78 // PASS-THRU",
            "OPTICS LIVE 0.4MS",
            0.28f, 0.64f, 0.90f, 0.54f, 0.65f, 10,
            new[]
            {
                new BootPostEntry("BUS INIT", "XVS-4K ARRAY POWER", 0.00f, 0.18f),
                new BootPostEntry("FCS/FBW", "TILT / FOLD INDEXER", 0.14f, 0.34f),
                new BootPostEntry("PROPULSION", "CONV-FAN / Q-ROTOR", 0.29f, 0.50f),
                new BootPostEntry("SENSORS/RADAR", "6x EODAS / DVEPS LZ", 0.45f, 0.69f),
                new BootPostEntry("SMS/WEAPONS", "CHIN 30MM / DAIRCM", 0.63f, 0.84f),
                new BootPostEntry("DATALINK", "DRFM-ACS / SOF MESH", 0.78f, 1.00f),
            }),

        // 4: Kr37 — KR-37 Rosomakha forward-swept STOVL strike fighter
        new BootProfile(
            AircraftId.Kr37,
            "KR-37",
            "ROSOMAKHA",
            "KR-37 STOVL // COMBAT BUS",
            "RS-37 // FSW-STRIKE",
            "WEAPONS HOT",
            0.28f, 0.62f, 0.88f, 0.42f, 0.60f, 10,
            new[]
            {
                new BootPostEntry("BUS INIT", "APU BOOM / 270VDC", 0.00f, 0.18f),
                new BootPostEntry("FCS/FBW", "QUAD-FBW / FSW TRIM", 0.14f, 0.34f),
                new BootPostEntry("PROPULSION", "3BSN + 4x LIFT JETS", 0.29f, 0.51f),
                new BootPostEntry("SENSORS/RADAR", "NOSE AESA / STINGER", 0.45f, 0.68f),
                new BootPostEntry("SMS/WEAPONS", "12x KRD-9 BAY + GUN", 0.63f, 0.84f),
                new BootPostEntry("DATALINK", "SWARM CTRL / IFF", 0.79f, 1.00f),
            }),

        // 5: Gigafly — BS_Gigafly Diptera heavy meme mount
        new BootProfile(
            AircraftId.Gigafly,
            "GF-01",
            "GIGAFLY",
            "GIGA-OS // COMPOUND OPTIC BUS",
            "CHAD-1.0 // MONO",
            "MAXIMUM JAWLINE",
            0.25f, 0.60f, 0.82f, 0.40f, 0.55f, 8,
            new[]
            {
                new BootPostEntry("BUS INIT", "PHONK AMP / JSID-BUS", 0.00f, 0.18f),
                new BootPostEntry("FCS/FBW", "HALTERES / 6-LEG", 0.14f, 0.34f),
                new BootPostEntry("PROPULSION", "DUAL WING-BEAT DRIVE", 0.29f, 0.51f),
                new BootPostEntry("SENSORS/RADAR", "OMMATIDIA / STARE", 0.46f, 0.69f),
                new BootPostEntry("SMS/WEAPONS", "AK-47 / JSID-500", 0.64f, 0.85f, true),
                new BootPostEntry("DATALINK", "HARDTEK BASS EMIT", 0.79f, 1.00f),
            }),

        // 6: Rh68 — RH-68 Sparrowhawk series hybrid-electric stealth attack tiltrotor
        new BootProfile(
            AircraftId.Rh68,
            "RH-68",
            "SPARROWHAWK",
            "XVS-4K OPTICAL // HYBRID-EV TILTROTOR",
            "RH-68 // OSTR-CCA",
            "OPTICS LIVE 0.4MS",
            0.26f, 0.62f, 0.88f, 0.50f, 0.60f, 10,
            new[]
            {
                new BootPostEntry("BUS INIT", "XVS-4K / 205KWH HV", 0.00f, 0.18f),
                new BootPostEntry("FCS/FBW", "OSTR TILT / 40° V-TAIL", 0.14f, 0.34f),
                new BootPostEntry("PROPULSION", "2.2MW TG / 2x1.4MW SIC", 0.29f, 0.50f),
                new BootPostEntry("SENSORS/RADAR", "NOSE AESA / 6x EODAS", 0.45f, 0.69f),
                new BootPostEntry("SMS/WEAPONS", "4-ZONE BAY / 20MM CHIN", 0.63f, 0.84f),
                new BootPostEntry("DATALINK", "SATCOM / CCA MESH", 0.78f, 1.00f),
            }),

        // 7: Hx42 — HX-42 Lingfeng 6th-gen supermaneuverable COFFIN FSW air-dominance fighter
        new BootProfile(
            AircraftId.Hx42,
            "HX-42",
            "LINGFENG",
            "COFFIN XVS-4K // 6G AIR-DOM BUS",
            "LF-42 // XVS-HERBST",
            "XVS-4K LIVE 0.3MS",
            0.24f, 0.60f, 0.84f, 0.44f, 0.55f, 10,
            new[]
            {
                new BootPostEntry("BUS INIT", "COFFIN XVS-4K / 270VDC", 0.00f, 0.18f),
                new BootPostEntry("FCS/FBW", "HERBST 88° / V-FIN / LOUV", 0.14f, 0.34f),
                new BootPostEntry("PROPULSION", "WS-24C 3-STRM / 3D TVC", 0.29f, 0.50f),
                new BootPostEntry("SENSORS/RADAR", "NOSE AESA / 6x EODAS", 0.45f, 0.69f),
                new BootPostEntry("SMS/WEAPONS", "10+4 BAYS / 30MM ETC", 0.63f, 0.84f),
                new BootPostEntry("DATALINK", "LPI TACNET / EW SHIELD", 0.78f, 1.00f),
            }),
    };

    public static BootProfile For(AircraftId id)
    {
        int idx = (int)id;
        return idx >= 0 && idx < Profiles.Length ? Profiles[idx] : Profiles[0];
    }
}

/// <summary>
/// Per-tick telemetry inputs driving <see cref="BootTimeline.Step"/>.
/// Free of Unity types so boot choreography is testable offline.
/// </summary>
internal struct BootTelemetry
{
    public bool Powered;
    public bool Damaged;
    public float Health01;
    public float FaultSeverity01;
    public bool ReducedMotion;

    public BootTelemetry(bool powered, bool damaged = false, float health01 = 1f, float faultSeverity01 = 0f, bool reducedMotion = false)
    {
        Powered = powered;
        Damaged = damaged;
        Health01 = health01;
        FaultSeverity01 = faultSeverity01;
        ReducedMotion = reducedMotion;
    }
}

/// <summary>
/// Zero-allocation snapshot produced by <see cref="BootTimeline"/> for rendering,
/// CanvasGroup alpha/scale choreography, and shader MaterialPropertyBlock updates.
/// </summary>
internal struct BootFrameState
{
    public BootPhase Phase;
    public float NormalizedProgress;
    public float PhaseProgress;

    public float BeamScaleX;
    public float BeamScaleY;
    public float ScanlineProgress;
    public float ScanGlowBand;
    public float SilhouetteAlpha;
    public float SilhouetteMaskY;

    public float ProgressBar01;
    public int LedLitCount;
    public int LedTotalCount;
    public float LedWavePhase;

    public float IrisReveal01;
    public float DisplayAlpha;
    public float EmissionGain;
    public float ScreenFlicker;
    public float ChromaticSplitPx;

    public float JitterX;
    public float JitterY;
    public float FaultSeverity01;

    public int ActivePostIndex;
    public bool IsOperational;
    public bool IsDark;

    public PostItemState PostState0, PostState1, PostState2, PostState3, PostState4, PostState5;
    public float PostProgress0, PostProgress1, PostProgress2, PostProgress3, PostProgress4, PostProgress5;

    public PostItemState GetPostState(int index)
    {
        switch (index)
        {
            case 0: return PostState0;
            case 1: return PostState1;
            case 2: return PostState2;
            case 3: return PostState3;
            case 4: return PostState4;
            case 5: return PostState5;
            default: return PostItemState.Pending;
        }
    }

    public void SetPostState(int index, PostItemState state)
    {
        switch (index)
        {
            case 0: PostState0 = state; break;
            case 1: PostState1 = state; break;
            case 2: PostState2 = state; break;
            case 3: PostState3 = state; break;
            case 4: PostState4 = state; break;
            case 5: PostState5 = state; break;
        }
    }

    public float GetPostProgress(int index)
    {
        switch (index)
        {
            case 0: return PostProgress0;
            case 1: return PostProgress1;
            case 2: return PostProgress2;
            case 3: return PostProgress3;
            case 4: return PostProgress4;
            case 5: return PostProgress5;
            default: return 0f;
        }
    }

    public void SetPostProgress(int index, float value)
    {
        switch (index)
        {
            case 0: PostProgress0 = value; break;
            case 1: PostProgress1 = value; break;
            case 2: PostProgress2 = value; break;
            case 3: PostProgress3 = value; break;
            case 4: PostProgress4 = value; break;
            case 5: PostProgress5 = value; break;
        }
    }
}

/// <summary>
/// Pure deterministic easing and seeded noise helpers (zero allocations, no UnityEngine dependency).
/// </summary>
internal static class BootMath
{
    public static float Clamp01(float v) => v <= 0f ? 0f : (v >= 1f ? 1f : v);

    public static float Lerp(float a, float b, float t) => a + (b - a) * t;

    public static float InverseLerp(float a, float b, float v)
    {
        float d = b - a;
        if (d <= 1e-6f && d >= -1e-6f) return v >= b ? 1f : 0f;
        return Clamp01((v - a) / d);
    }

    public static float SmoothStep(float t)
    {
        float x = Clamp01(t);
        return x * x * (3f - 2f * x);
    }

    public static float EaseOutExpo(float t)
    {
        float x = Clamp01(t);
        return x >= 1f ? 1f : 1f - (float)Math.Pow(2.0, -10.0 * x);
    }

    public static float EaseInOutCubic(float t)
    {
        float x = Clamp01(t);
        return x < 0.5f
            ? 4f * x * x * x
            : 1f - (float)Math.Pow(-2.0 * x + 2.0, 3.0) * 0.5f;
    }

    public static float EaseOutBack(float t)
    {
        const float c1 = 1.70158f;
        const float c3 = c1 + 1f;
        float x = Clamp01(t) - 1f;
        return 1f + c3 * x * x * x + c1 * x * x;
    }

    public static float EaseInQuad(float t)
    {
        float x = Clamp01(t);
        return x * x;
    }

    /// <summary>
    /// Deterministic integer hash mapped uniformly to [0..1].
    /// </summary>
    public static float Hash01(uint seed)
    {
        uint x = seed;
        x ^= x >> 16;
        x *= 0x7FEB352Du;
        x ^= x >> 15;
        x *= 0x846CA68Bu;
        x ^= x >> 16;
        return (x & 0x00FFFFFFu) / 16777215f;
    }

    public static float SignedNoise(uint seed, int tick, uint channel)
    {
        uint key = seed ^ ((uint)tick * 0x9E3779B9u) ^ (channel * 0x85EBCA6Bu);
        return Hash01(key) * 2f - 1f;
    }
}

/// <summary>
/// Stateful zero-allocation cockpit boot timeline controller.
/// Handles ColdDark -> PowerSurge -> SilhouetteScan -> SubsystemPost -> IrisReveal -> Operational,
/// clean reverse Shutdown, and deterministic seeded Faulted brownout flicker.
/// </summary>
internal sealed class BootTimeline
{
    public BootProfile Profile { get; private set; }
    public BootPhase Phase { get; private set; }
    public BootFrameState Current { get; private set; }
    public bool IsOperational => Phase == BootPhase.Operational;
    public bool IsShuttingDown => Phase == BootPhase.Shutdown;
    public bool IsFaulted => Phase == BootPhase.Faulted;

    private float phaseTime;
    private float totalTime;
    private float shutdownStartProgress;
    private float faultSeverity;
    private bool manualFault;
    private uint seed;
    private int lastPostCompletedMask;
    private bool lastPowered;
    private bool hasTicked;

    /// <summary>Seconds since the power came on; stands still once the pages are in.</summary>
    public float Seconds => totalTime;
    /// <summary>How far the picture has collapsed after the power went, 0 to 1.</summary>
    public float ShutdownProgress => Phase == BootPhase.Shutdown ? BootMath.Clamp01(phaseTime / Profile.ShutdownDuration) : Phase == BootPhase.ColdDark ? 1f : 0f;

    public BootTimeline(BootProfile profile, uint seed = 0xB5C41E78u)
    {
        Profile = profile;
        this.seed = seed == 0u ? 0xB5C41E78u : seed;
        ResetCold();
    }

    public BootTimeline(AircraftId id, uint seed = 0xB5C41E78u)
    {
        Profile = BootProfile.For(id);
        this.seed = seed == 0u ? 0xB5C41E78u : seed;
        ResetCold();
    }

    public void SetAircraft(AircraftId id)
    {
        Profile = BootProfile.For(id);
        ResetCold();
    }

    public void SetSeed(uint newSeed)
    {
        seed = newSeed == 0u ? 0xB5C41E78u : newSeed;
    }

    public void ResetCold()
    {
        Phase = BootPhase.ColdDark;
        phaseTime = 0f;
        totalTime = 0f;
        shutdownStartProgress = 0f;
        faultSeverity = 0f;
        manualFault = false;
        lastPostCompletedMask = 0;
        lastPowered = false;
        hasTicked = false;
        Current = Evaluate(Profile, BootPhase.ColdDark, 0f, 0f, 0f, seed, false);
    }

    public void TriggerBoot(bool fromCurrentProgress = false)
    {
        if (Phase == BootPhase.Operational) return;
        float startAt = fromCurrentProgress ? Current.NormalizedProgress : 0f;
        faultSeverity = 0f;
        manualFault = false;
        lastPostCompletedMask = 0;
        lastPowered = true;
        hasTicked = true;

        if (!fromCurrentProgress || startAt <= 0.01f)
        {
            Phase = BootPhase.PowerSurge;
            phaseTime = 0f;
            totalTime = 0f;
        }
        else
        {
            float targetTime = startAt * Profile.TotalBootDuration;
            MapTotalTimeToPhase(targetTime, out BootPhase p, out float pt);
            Phase = p;
            phaseTime = pt;
            totalTime = targetTime;
        }
        Current = Evaluate(Profile, Phase, phaseTime, totalTime, 0f, seed, false);
    }

    public void TriggerShutdown()
    {
        if (Phase == BootPhase.ColdDark || Phase == BootPhase.Shutdown) return;
        shutdownStartProgress = Current.NormalizedProgress > 0.05f ? Current.NormalizedProgress : 1f;
        Phase = BootPhase.Shutdown;
        phaseTime = 0f;
        manualFault = false;
        lastPowered = false;
        hasTicked = true;
        Current = EvaluateShutdown(Profile, 0f, shutdownStartProgress, faultSeverity, seed, false);
    }

    public void TriggerFault(float severity01)
    {
        faultSeverity = BootMath.Clamp01(severity01 <= 0f ? 0.65f : severity01);
        if (Phase == BootPhase.ColdDark) return;
        manualFault = true;
        if (Phase != BootPhase.Faulted)
        {
            Phase = BootPhase.Faulted;
            phaseTime = 0f;
        }
        Current = Evaluate(Profile, BootPhase.Faulted, phaseTime, totalTime, faultSeverity, seed, false);
    }

    public void ClearFault()
    {
        faultSeverity = 0f;
        manualFault = false;
        if (Phase != BootPhase.Faulted) return;
        if (lastPowered)
        {
            Phase = BootPhase.Operational;
            phaseTime = 0f;
            totalTime = Profile.TotalBootDuration;
        }
        else
        {
            Phase = BootPhase.ColdDark;
            phaseTime = 0f;
            totalTime = 0f;
        }
        Current = Evaluate(Profile, Phase, phaseTime, totalTime, 0f, seed, false);
    }

    public void SkipToOperational()
    {
        Phase = BootPhase.Operational;
        phaseTime = 0f;
        totalTime = Profile.TotalBootDuration;
        faultSeverity = 0f;
        manualFault = false;
        lastPowered = true;
        hasTicked = true;
        lastPostCompletedMask = (1 << BootProfile.PostCount) - 1;
        Current = Evaluate(Profile, BootPhase.Operational, 0f, totalTime, 0f, seed, false);
    }

    public BootSoundCue Step(float dt, in BootTelemetry telemetry)
    {
        float safeDt = dt < 0f || float.IsNaN(dt) ? 0f : (dt > 0.25f ? 0.25f : dt);
        BootSoundCue cue = BootSoundCue.None;

        // Handle power edge transitions.
        if (!hasTicked)
        {
            hasTicked = true;
            lastPowered = telemetry.Powered;
            if (telemetry.Powered && Phase == BootPhase.ColdDark)
            {
                Phase = BootPhase.PowerSurge;
                phaseTime = 0f;
                totalTime = 0f;
                lastPostCompletedMask = 0;
                cue = BootSoundCue.PowerRelay;
            }
        }
        else if (telemetry.Powered != lastPowered)
        {
            lastPowered = telemetry.Powered;
            if (telemetry.Powered)
            {
                if (Phase == BootPhase.ColdDark || Phase == BootPhase.Shutdown)
                {
                    Phase = BootPhase.PowerSurge;
                    phaseTime = 0f;
                    totalTime = 0f;
                    faultSeverity = 0f;
                    lastPostCompletedMask = 0;
                    cue = BootSoundCue.PowerRelay;
                }
            }
            else if (Phase != BootPhase.ColdDark && Phase != BootPhase.Shutdown)
            {
                shutdownStartProgress = Current.NormalizedProgress > 0.05f ? Current.NormalizedProgress : 1f;
                Phase = BootPhase.Shutdown;
                phaseTime = 0f;
                cue = BootSoundCue.Shutdown;
            }
        }

        // Handle fault entry/recovery while powered.
        float reqFault = telemetry.Damaged
            ? BootMath.Clamp01(telemetry.FaultSeverity01 > 0f ? telemetry.FaultSeverity01 : (1f - BootMath.Clamp01(telemetry.Health01)))
            : BootMath.Clamp01(telemetry.FaultSeverity01);

        if (telemetry.Powered && reqFault >= 0.45f)
        {
            if (Phase != BootPhase.Faulted)
            {
                Phase = BootPhase.Faulted;
                phaseTime = 0f;
                cue = BootSoundCue.FaultBuzz;
            }
            faultSeverity = reqFault;
        }
        else if (Phase == BootPhase.Faulted && !manualFault && reqFault < 0.25f)
        {
            faultSeverity = 0f;
            if (telemetry.Powered)
            {
                Phase = BootPhase.IrisReveal;
                phaseTime = 0f;
                cue = BootSoundCue.PostPass;
            }
            else
            {
                shutdownStartProgress = 0.7f;
                Phase = BootPhase.Shutdown;
                phaseTime = 0f;
                cue = BootSoundCue.Shutdown;
            }
        }

        if (telemetry.ReducedMotion && telemetry.Powered &&
            (Phase == BootPhase.PowerSurge || Phase == BootPhase.FactionMark || Phase == BootPhase.SilhouetteScan ||
             Phase == BootPhase.SubsystemPost || Phase == BootPhase.IrisReveal))
        {
            // Keep brief clean progress jump when reduced motion is enabled.
            Phase = BootPhase.Operational;
            phaseTime = 0f;
            totalTime = Profile.TotalBootDuration;
            Current = Evaluate(Profile, Phase, phaseTime, totalTime, reqFault, seed, true);
            return BootSoundCue.BootComplete;
        }

        phaseTime += safeDt;
        switch (Phase)
        {
            case BootPhase.ColdDark:
                phaseTime = 0f;
                totalTime = 0f;
                Current = Evaluate(Profile, BootPhase.ColdDark, 0f, 0f, 0f, seed, telemetry.ReducedMotion);
                break;

            case BootPhase.PowerSurge:
                totalTime = phaseTime;
                if (phaseTime >= Profile.PowerSurgeDuration)
                {
                    phaseTime -= Profile.PowerSurgeDuration;
                    Phase = BootPhase.FactionMark;
                }
                Current = Evaluate(Profile, Phase, phaseTime, totalTime, reqFault, seed, telemetry.ReducedMotion);
                break;

            case BootPhase.FactionMark:
                totalTime = Profile.PowerSurgeDuration + phaseTime;
                if (phaseTime >= Profile.MarkDuration)
                {
                    phaseTime -= Profile.MarkDuration;
                    Phase = BootPhase.SilhouetteScan;
                    cue = BootSoundCue.ScanSweep;
                }
                Current = Evaluate(Profile, Phase, phaseTime, totalTime, reqFault, seed, telemetry.ReducedMotion);
                break;

            case BootPhase.SilhouetteScan:
                totalTime = Profile.PowerSurgeDuration + Profile.MarkDuration + phaseTime;
                if (phaseTime >= Profile.SilhouetteScanDuration)
                {
                    phaseTime -= Profile.SilhouetteScanDuration;
                    Phase = BootPhase.SubsystemPost;
                    cue = BootSoundCue.PostTick;
                }
                Current = Evaluate(Profile, Phase, phaseTime, totalTime, reqFault, seed, telemetry.ReducedMotion);
                break;

            case BootPhase.SubsystemPost:
            {
                totalTime = Profile.PowerSurgeDuration + Profile.MarkDuration + Profile.SilhouetteScanDuration + phaseTime;
                float pNorm = BootMath.Clamp01(phaseTime / Profile.SubsystemPostDuration);
                BootFrameState postState = Evaluate(Profile, BootPhase.SubsystemPost, phaseTime, totalTime, reqFault, seed, telemetry.ReducedMotion);
                for (int i = 0; i < BootProfile.PostCount; i++)
                {
                    int bit = 1 << i;
                    PostItemState st = postState.GetPostState(i);
                    if ((lastPostCompletedMask & bit) == 0 && (st == PostItemState.Pass || st == PostItemState.Warn))
                    {
                        lastPostCompletedMask |= bit;
                        cue = st == PostItemState.Warn ? BootSoundCue.PostWarn : BootSoundCue.PostPass;
                    }
                }
                if (pNorm >= 1f)
                {
                    phaseTime -= Profile.SubsystemPostDuration;
                    Phase = BootPhase.IrisReveal;
                }
                Current = Evaluate(Profile, Phase, phaseTime, totalTime, reqFault, seed, telemetry.ReducedMotion);
                break;
            }

            case BootPhase.IrisReveal:
                totalTime = Profile.PowerSurgeDuration + Profile.MarkDuration + Profile.SilhouetteScanDuration + Profile.SubsystemPostDuration + phaseTime;
                if (phaseTime >= Profile.IrisRevealDuration)
                {
                    phaseTime = 0f;
                    totalTime = Profile.TotalBootDuration;
                    Phase = BootPhase.Operational;
                    cue = BootSoundCue.BootComplete;
                }
                Current = Evaluate(Profile, Phase, phaseTime, totalTime, reqFault, seed, telemetry.ReducedMotion);
                break;

            case BootPhase.Operational:
                totalTime = Profile.TotalBootDuration;
                Current = Evaluate(Profile, BootPhase.Operational, phaseTime, totalTime, reqFault, seed, telemetry.ReducedMotion);
                break;

            case BootPhase.Shutdown:
                Current = EvaluateShutdown(Profile, phaseTime, shutdownStartProgress, faultSeverity, seed, telemetry.ReducedMotion);
                if (phaseTime >= Profile.ShutdownDuration)
                {
                    Phase = BootPhase.ColdDark;
                    phaseTime = 0f;
                    totalTime = 0f;
                    Current = Evaluate(Profile, BootPhase.ColdDark, 0f, 0f, 0f, seed, telemetry.ReducedMotion);
                }
                break;

            case BootPhase.Faulted:
                totalTime += safeDt;
                Current = Evaluate(Profile, BootPhase.Faulted, phaseTime, totalTime, faultSeverity, seed, telemetry.ReducedMotion);
                break;
        }

        return cue;
    }

    private void MapTotalTimeToPhase(float t, out BootPhase phase, out float localTime)
    {
        if (t <= 0f) { phase = BootPhase.PowerSurge; localTime = 0f; return; }
        float p0 = Profile.PowerSurgeDuration;
        if (t < p0) { phase = BootPhase.PowerSurge; localTime = t; return; }
        t -= p0;
        if (t < Profile.MarkDuration) { phase = BootPhase.FactionMark; localTime = t; return; }
        t -= Profile.MarkDuration;
        float p1 = Profile.SilhouetteScanDuration;
        if (t < p1) { phase = BootPhase.SilhouetteScan; localTime = t; return; }
        t -= p1;
        float p2 = Profile.SubsystemPostDuration;
        if (t < p2) { phase = BootPhase.SubsystemPost; localTime = t; return; }
        t -= p2;
        if (t < Profile.IrisRevealDuration) { phase = BootPhase.IrisReveal; localTime = t; return; }
        phase = BootPhase.Operational;
        localTime = 0f;
    }

    /// <summary>
    /// Pure stateless evaluator for deterministic animation curves and offline unit testing.
    /// </summary>
    public static BootFrameState Evaluate(
        BootProfile profile,
        BootPhase phase,
        float phaseTime,
        float totalTime,
        float faultSeverity01,
        uint seed,
        bool reducedMotion)
    {
        var state = new BootFrameState
        {
            Phase = phase,
            LedTotalCount = profile != null ? profile.LedCount : 8,
            ActivePostIndex = -1,
            FaultSeverity01 = BootMath.Clamp01(faultSeverity01),
            BeamScaleX = 1f,
            BeamScaleY = 1f,
            SilhouetteMaskY = -1f,
            ScreenFlicker = 1f,
            EmissionGain = 1f,
        };

        if (profile == null) return state;

        float totalDur = profile.TotalBootDuration;
        int tick = (int)(totalTime * 60f);

        switch (phase)
        {
            case BootPhase.ColdDark:
                state.IsDark = true;
                state.BeamScaleX = 0f;
                state.BeamScaleY = 0f;
                state.EmissionGain = 0f;
                state.ScreenFlicker = 0f;
                return state;

            case BootPhase.PowerSurge:
            {
                float u = BootMath.Clamp01(phaseTime / profile.PowerSurgeDuration);
                state.PhaseProgress = u;
                state.NormalizedProgress = BootMath.Clamp01(phaseTime / totalDur);

                // CRT horizontal line collapse -> vertical raster expansion with slight overshoot.
                float hx = BootMath.EaseOutExpo(BootMath.InverseLerp(0.00f, 0.42f, u));
                float hy = u < 0.30f
                    ? BootMath.Lerp(0.015f, 0.045f, u / 0.30f)
                    : BootMath.Lerp(0.045f, 1.0f, BootMath.EaseOutBack(BootMath.InverseLerp(0.30f, 0.96f, u)));
                state.BeamScaleX = reducedMotion ? 1f : hx;
                state.BeamScaleY = reducedMotion ? 1f : hy;

                // Micro filament flicker settling smoothly to 1.0.
                float flickerAmp = reducedMotion ? 0f : (1f - u) * 0.42f;
                float n = BootMath.Hash01(seed ^ ((uint)tick * 0x9E3779B9u));
                state.ScreenFlicker = BootMath.Clamp01(0.72f + 0.28f * u + (n - 0.5f) * flickerAmp);
                state.DisplayAlpha = BootMath.SmoothStep(BootMath.InverseLerp(0.05f, 0.55f, u));
                state.EmissionGain = BootMath.Lerp(0.15f, 1.35f, BootMath.EaseOutExpo(u)) * state.ScreenFlicker;
                state.ChromaticSplitPx = reducedMotion ? 0f : (1f - u) * 4.5f;
                state.ProgressBar01 = BootMath.EaseInOutCubic(u * 0.14f);
                state.LedLitCount = 1 + (int)(u * 1.5f);
                state.LedWavePhase = u;
                return state;
            }

            case BootPhase.FactionMark:
            {
                float u = BootMath.Clamp01(phaseTime / profile.MarkDuration);
                state.PhaseProgress = u;
                state.NormalizedProgress = BootMath.Clamp01((profile.PowerSurgeDuration + phaseTime) / totalDur);
                state.DisplayAlpha = 1f;
                state.ProgressBar01 = 0.12f;
                state.LedWavePhase = u;
                state.LedLitCount = 2;
                return state;
            }

            case BootPhase.SilhouetteScan:
            {
                float u = BootMath.Clamp01(phaseTime / profile.SilhouetteScanDuration);
                float eased = BootMath.EaseInOutCubic(u);
                state.PhaseProgress = u;
                state.NormalizedProgress = BootMath.Clamp01((profile.PowerSurgeDuration + profile.MarkDuration + phaseTime) / totalDur);

                state.BeamScaleX = 1f;
                state.BeamScaleY = 1f;
                state.ScanlineProgress = eased;
                state.SilhouetteMaskY = BootMath.Lerp(-1f, 1f, eased);
                state.SilhouetteAlpha = BootMath.SmoothStep(BootMath.InverseLerp(0.0f, 0.22f, u));
                state.ScanGlowBand = reducedMotion ? 0f : (float)Math.Sin(u * Math.PI) * 0.95f + 0.05f;
                state.DisplayAlpha = 1f;
                state.EmissionGain = 1.05f + 0.20f * (1f - u);
                state.ChromaticSplitPx = reducedMotion ? 0f : (1f - u) * 1.2f;
                state.ProgressBar01 = BootMath.Lerp(0.12f, 0.44f, eased);
                state.LedWavePhase = u * 2f;
                state.LedLitCount = Math.Min(state.LedTotalCount, 1 + (int)(eased * (state.LedTotalCount * 0.42f)));
                return state;
            }

            case BootPhase.SubsystemPost:
            {
                float u = BootMath.Clamp01(phaseTime / profile.SubsystemPostDuration);
                state.PhaseProgress = u;
                state.NormalizedProgress = BootMath.Clamp01((profile.PowerSurgeDuration + profile.MarkDuration + profile.SilhouetteScanDuration + phaseTime) / totalDur);

                state.ScanlineProgress = 1f;
                state.SilhouetteMaskY = 1f;
                state.SilhouetteAlpha = 1f;
                state.ScanGlowBand = reducedMotion ? 0f : 0.14f + 0.08f * (float)Math.Sin(u * Math.PI * 6f);
                state.DisplayAlpha = 1f;
                state.EmissionGain = 1.0f;
                state.ProgressBar01 = BootMath.Lerp(0.44f, 0.88f, BootMath.EaseInOutCubic(u));
                state.LedWavePhase = u * 3f;
                state.LedLitCount = Math.Min(state.LedTotalCount, (int)Math.Ceiling(BootMath.Lerp(0.38f, 0.92f, u) * state.LedTotalCount));

                for (int i = 0; i < BootProfile.PostCount; i++)
                {
                    BootPostEntry item = profile.PostItems[i];
                    if (u < item.Start01)
                    {
                        state.SetPostState(i, PostItemState.Pending);
                        state.SetPostProgress(i, 0f);
                    }
                    else if (u < item.End01)
                    {
                        state.SetPostState(i, PostItemState.Testing);
                        state.SetPostProgress(i, BootMath.InverseLerp(item.Start01, item.End01, u));
                        state.ActivePostIndex = i;
                    }
                    else
                    {
                        bool warn = item.WarningAllowed && state.FaultSeverity01 > 0.10f;
                        state.SetPostState(i, warn ? PostItemState.Warn : PostItemState.Pass);
                        state.SetPostProgress(i, 1f);
                    }
                }
                return state;
            }

            case BootPhase.IrisReveal:
            {
                float u = BootMath.Clamp01(phaseTime / profile.IrisRevealDuration);
                float eased = BootMath.EaseOutExpo(u);
                state.PhaseProgress = u;
                state.NormalizedProgress = BootMath.Clamp01(
                    (profile.PowerSurgeDuration + profile.MarkDuration + profile.SilhouetteScanDuration + profile.SubsystemPostDuration + phaseTime) / totalDur);

                state.ScanlineProgress = 1f;
                state.SilhouetteMaskY = 1f;
                state.SilhouetteAlpha = 1f - BootMath.SmoothStep(BootMath.InverseLerp(0.15f, 0.90f, u));
                state.IrisReveal01 = eased;
                state.DisplayAlpha = 1f - BootMath.SmoothStep(BootMath.InverseLerp(0.25f, 1.00f, u));
                state.EmissionGain = BootMath.Lerp(1.25f, 1.0f, eased);
                state.ChromaticSplitPx = reducedMotion ? 0f : (float)Math.Sin(u * Math.PI) * 3.0f;
                state.ProgressBar01 = BootMath.Lerp(0.88f, 1.0f, eased);
                state.LedLitCount = state.LedTotalCount;
                state.LedWavePhase = u * 4f;

                for (int i = 0; i < BootProfile.PostCount; i++)
                {
                    bool warn = profile.PostItems[i].WarningAllowed && state.FaultSeverity01 > 0.10f;
                    state.SetPostState(i, warn ? PostItemState.Warn : PostItemState.Pass);
                    state.SetPostProgress(i, 1f);
                }
                return state;
            }

            case BootPhase.Operational:
                state.NormalizedProgress = 1f;
                state.PhaseProgress = 1f;
                state.ScanlineProgress = 1f;
                state.SilhouetteMaskY = 1f;
                state.SilhouetteAlpha = 0f;
                state.IrisReveal01 = 1f;
                state.DisplayAlpha = 0f;
                state.EmissionGain = 1f;
                state.ProgressBar01 = 1f;
                state.LedLitCount = state.LedTotalCount;
                state.IsOperational = true;
                for (int i = 0; i < BootProfile.PostCount; i++)
                {
                    state.SetPostState(i, PostItemState.Pass);
                    state.SetPostProgress(i, 1f);
                }
                return state;

            case BootPhase.Faulted:
            {
                float sev = state.FaultSeverity01 > 0.01f ? state.FaultSeverity01 : 0.65f;
                float nA = BootMath.SignedNoise(seed, tick, 1u);
                float nB = BootMath.SignedNoise(seed, tick, 2u);
                float nDrop = BootMath.Hash01(seed ^ ((uint)(tick / 3) * 0x9E3779B9u));

                bool dropout = !reducedMotion && nDrop < sev * 0.22f;
                state.NormalizedProgress = 0.62f;
                state.PhaseProgress = (phaseTime % 1f);
                state.ScanlineProgress = 1f;
                state.SilhouetteMaskY = 1f;
                state.SilhouetteAlpha = dropout ? 0.25f : 0.85f;
                state.DisplayAlpha = dropout ? 0.30f : BootMath.Lerp(0.55f, 0.92f, sev);
                state.ScreenFlicker = dropout ? 0.22f : BootMath.Clamp01(0.88f + nA * 0.22f * sev);
                state.EmissionGain = BootMath.Lerp(0.45f, 1.1f, state.ScreenFlicker);
                state.ChromaticSplitPx = reducedMotion ? 0f : (2.5f + Math.Abs(nA) * 5.5f) * sev;
                state.JitterX = reducedMotion ? 0f : nA * 6.0f * sev;
                state.JitterY = reducedMotion ? 0f : nB * 2.5f * sev;
                state.ProgressBar01 = 0.50f + 0.15f * nA * sev;
                state.LedLitCount = Math.Max(1, (int)(state.LedTotalCount * (0.35f + 0.4f * (1f - sev))));
                state.LedWavePhase = phaseTime * 5f;

                for (int i = 0; i < BootProfile.PostCount; i++)
                {
                    bool failRow = (i == 2 || i == 3) && sev >= 0.65f;
                    state.SetPostState(i, failRow ? PostItemState.Fail : (i >= 4 ? PostItemState.Warn : PostItemState.Pass));
                    state.SetPostProgress(i, failRow ? 0.4f : 1f);
                }
                return state;
            }

            case BootPhase.Shutdown:
                return EvaluateShutdown(profile, phaseTime, 1f, faultSeverity01, seed, reducedMotion);

            default:
                state.IsDark = true;
                return state;
        }
    }

    private static BootFrameState EvaluateShutdown(
        BootProfile profile,
        float phaseTime,
        float startProgress,
        float faultSeverity01,
        uint seed,
        bool reducedMotion)
    {
        float u = BootMath.Clamp01(phaseTime / profile.ShutdownDuration);
        float inv = 1f - u;

        var state = new BootFrameState
        {
            Phase = BootPhase.Shutdown,
            PhaseProgress = u,
            NormalizedProgress = startProgress * inv,
            LedTotalCount = profile.LedCount,
            FaultSeverity01 = BootMath.Clamp01(faultSeverity01),
            ActivePostIndex = -1,
            ProgressBar01 = startProgress * inv,
            LedLitCount = Math.Max(0, (int)Math.Ceiling(inv * profile.LedCount)),
            IrisReveal01 = inv * 0.4f,
            ScanlineProgress = inv,
            SilhouetteMaskY = BootMath.Lerp(-1f, 1f, inv),
            SilhouetteAlpha = inv * 0.8f,
        };

        if (reducedMotion)
        {
            state.BeamScaleX = 1f;
            state.BeamScaleY = 1f;
            state.DisplayAlpha = inv;
            state.EmissionGain = inv;
            state.ScreenFlicker = inv;
        }
        else if (u < 0.62f)
        {
            // Phase 1 of CRT power-down: vertical collapse into a hot horizontal scanline.
            float v = BootMath.EaseInQuad(u / 0.62f);
            state.BeamScaleX = 1f;
            state.BeamScaleY = BootMath.Lerp(1f, 0.022f, v);
            state.DisplayAlpha = BootMath.Lerp(1f, 0.85f, v);
            state.EmissionGain = BootMath.Lerp(1f, 1.45f, v);
            state.ScreenFlicker = 1f;
            state.ChromaticSplitPx = v * 2.5f;
        }
        else
        {
            // Phase 2 of CRT power-down: horizontal beam pinch to a vanishing phosphor dot.
            float h = BootMath.EaseInQuad((u - 0.62f) / 0.38f);
            state.BeamScaleX = BootMath.Lerp(1f, 0f, h);
            state.BeamScaleY = BootMath.Lerp(0.022f, 0f, h);
            state.DisplayAlpha = BootMath.Lerp(0.85f, 0f, h);
            state.EmissionGain = BootMath.Lerp(1.45f, 0f, h);
            state.ScreenFlicker = BootMath.Lerp(1f, 0f, h);
            state.ChromaticSplitPx = (1f - h) * 1.5f;
        }

        if (u >= 0.999f)
        {
            state.IsDark = true;
            state.BeamScaleX = 0f;
            state.BeamScaleY = 0f;
        }

        return state;
    }
}
