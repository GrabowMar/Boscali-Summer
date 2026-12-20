using System;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>
/// Standardized thrust, exhaust, afterburner, nozzle-glow, and airflow-wash presets
/// for the six shipped Boscali Summer aircraft.
/// </summary>
public enum AircraftThrustPreset
{
    HeavyTurbofan = 0,
    StealthSupersonic = 1,
    OrbitalBooster = 2,
    ElectricTiltDuct = 3,
    StealthProprotor = 4,
    StovlReheatVector = 5,
    SuperHeavyPlume = 6,
    HybridElectricTiltrotor = 7,
}

/// <summary>Linear RGB color triplet free of Unity dependencies for domain math and tests.</summary>
public readonly struct AircraftThrustColor
{
    public readonly float R;
    public readonly float G;
    public readonly float B;

    public AircraftThrustColor(float r, float g, float b)
    {
        R = r;
        G = g;
        B = b;
    }

    public static AircraftThrustColor Lerp(in AircraftThrustColor a, in AircraftThrustColor b, float t)
    {
        float k = AircraftThrustDomain.Clamp01(t);
        return new AircraftThrustColor(
            a.R + (b.R - a.R) * k,
            a.G + (b.G - a.G) * k,
            a.B + (b.B - a.B) * k);
    }

    public AircraftThrustColor Scaled(float s) => new AircraftThrustColor(R * s, G * s, B * s);

    public AircraftThrustColor ToMonochrome()
    {
        float lum = 0.2126f * R + 0.7152f * G + 0.0722f * B;
        return new AircraftThrustColor(lum, lum, lum);
    }
}

/// <summary>
/// Immutable tuning profile driving core shock-diamond plume, outer shear envelope,
/// inner nozzle thermal glow, airflow/downwash ring, and heat-shimmer behavior.
/// </summary>
public sealed class AircraftThrustProfile
{
    public AircraftThrustPreset Preset { get; private set; }
    public float SlotAspectX { get; private set; } = 1f;
    public float SlotAspectY { get; private set; } = 1f;
    public float DryLength { get; private set; } = 1.6f;
    public float AbLength { get; private set; } = 4.5f;
    public float Radius { get; private set; } = 0.45f;
    public float WashRadius { get; private set; } = 1.1f;

    public AircraftThrustColor CoreColorDry { get; private set; }
    public AircraftThrustColor CoreColorAb { get; private set; }
    public AircraftThrustColor PlumeColorDry { get; private set; }
    public AircraftThrustColor PlumeColorAb { get; private set; }
    public AircraftThrustColor NozzleGlowColor { get; private set; }
    public AircraftThrustColor WashColor { get; private set; }

    public float DryIntensity { get; private set; } = 0.65f;
    public float AbIntensity { get; private set; } = 2.6f;
    public float NozzleGlowIntensity { get; private set; } = 2.8f;
    public float WashIntensity { get; private set; } = 0.9f;
    public float HeatShimmerIntensity { get; private set; } = 0.28f;

    public float AbThreshold { get; private set; } = 0.85f;
    public float SpoolUpRate { get; private set; } = 3.2f;
    public float SpoolDownRate { get; private set; } = 2.4f;
    public float AbIgniteRate { get; private set; } = 6.5f;
    public float AbDecayRate { get; private set; } = 4.2f;
    public float ShutdownFadeRate { get; private set; } = 5.5f;

    public float IgnitionBurstScale { get; private set; } = 0.55f;
    public float IgnitionBurstDecay { get; private set; } = 4.5f;
    public float FlickerFrequency { get; private set; } = 17f;
    public float FlickerAmplitude { get; private set; } = 0.08f;
    public float ScrollSpeedMin { get; private set; } = 1.4f;
    public float ScrollSpeedMax { get; private set; } = 5.2f;

    public float AltitudeExpandFactor { get; private set; } = 1.45f;
    public float AltitudeLengthFactor { get; private set; } = 0.45f;
    public float MinAirDensity { get; private set; } = 0.01f;
    public float LowIrFloor { get; private set; } = 0.08f;

    public bool UseCorePlume { get; private set; } = true;
    public bool UseOuterPlume { get; private set; } = true;
    public bool UseNozzleGlow { get; private set; } = true;
    public bool UseWashRing { get; private set; }
    public bool UseHeatShimmer { get; private set; } = true;
    public bool PreferNativeAfterburner { get; private set; }
    public bool Monochrome { get; private set; }

    public static AircraftThrustProfile ForPreset(AircraftThrustPreset preset)
    {
        switch (preset)
        {
            case AircraftThrustPreset.HeavyTurbofan:
                // High-bypass non-afterburning carrier turbofan (no flame plumes at any throttle).
                return new AircraftThrustProfile
                {
                    Preset = preset,
                    SlotAspectX = 1f,
                    SlotAspectY = 1f,
                    DryLength = 2.2f,
                    AbLength = 5.6f,
                    Radius = 0.62f,
                    WashRadius = 1.6f,
                    CoreColorDry = new AircraftThrustColor(0.95f, 0.46f, 0.14f),
                    CoreColorAb = new AircraftThrustColor(1.00f, 0.72f, 0.34f),
                    PlumeColorDry = new AircraftThrustColor(0.85f, 0.36f, 0.10f),
                    PlumeColorAb = new AircraftThrustColor(0.98f, 0.48f, 0.15f),
                    NozzleGlowColor = new AircraftThrustColor(1.00f, 0.40f, 0.10f),
                    WashColor = new AircraftThrustColor(0.76f, 0.86f, 0.96f),
                    DryIntensity = 0.72f,
                    AbIntensity = 2.15f,
                    NozzleGlowIntensity = 3.0f,
                    WashIntensity = 0.55f,
                    HeatShimmerIntensity = 0.34f,
                    AbThreshold = 0.95f,
                    SpoolUpRate = 1.8f,
                    SpoolDownRate = 1.4f,
                    AbIgniteRate = 4.2f,
                    AbDecayRate = 2.8f,
                    ShutdownFadeRate = 3.0f,
                    IgnitionBurstScale = 0.38f,
                    IgnitionBurstDecay = 3.5f,
                    FlickerFrequency = 13f,
                    FlickerAmplitude = 0.06f,
                    ScrollSpeedMin = 1.2f,
                    ScrollSpeedMax = 3.8f,
                    AltitudeExpandFactor = 0.85f,
                    AltitudeLengthFactor = 0.25f,
                    UseCorePlume = false,
                    UseOuterPlume = false,
                    UseNozzleGlow = true,
                    UseWashRing = false,
                    UseHeatShimmer = false,
                };

            case AircraftThrustPreset.SuperHeavyPlume:
                // Heavy afterburning strategic bomber turbofans (e.g. CB-43 Petrel reheat at max thrust).
                return new AircraftThrustProfile
                {
                    Preset = preset,
                    SlotAspectX = 1f,
                    SlotAspectY = 1f,
                    DryLength = 3.0f,
                    AbLength = 8.4f,
                    Radius = 0.92f,
                    WashRadius = 2.1f,
                    CoreColorDry = new AircraftThrustColor(1.00f, 0.52f, 0.18f),
                    CoreColorAb = new AircraftThrustColor(1.00f, 0.86f, 0.58f),
                    PlumeColorDry = new AircraftThrustColor(0.92f, 0.36f, 0.10f),
                    PlumeColorAb = new AircraftThrustColor(1.00f, 0.50f, 0.14f),
                    NozzleGlowColor = new AircraftThrustColor(1.00f, 0.45f, 0.12f),
                    WashColor = new AircraftThrustColor(0.88f, 0.92f, 0.98f),
                    DryIntensity = 0.88f,
                    AbIntensity = 2.95f,
                    NozzleGlowIntensity = 3.8f,
                    WashIntensity = 0.72f,
                    HeatShimmerIntensity = 0.42f,
                    AbThreshold = 0.92f,
                    SpoolUpRate = 1.6f,
                    SpoolDownRate = 1.3f,
                    AbIgniteRate = 4.6f,
                    AbDecayRate = 2.9f,
                    ShutdownFadeRate = 3.2f,
                    IgnitionBurstScale = 0.55f,
                    IgnitionBurstDecay = 3.4f,
                    FlickerFrequency = 14f,
                    FlickerAmplitude = 0.08f,
                    ScrollSpeedMin = 1.6f,
                    ScrollSpeedMax = 5.0f,
                    AltitudeExpandFactor = 1.15f,
                    AltitudeLengthFactor = 0.38f,
                    UseCorePlume = true,
                    UseOuterPlume = true,
                    UseNozzleGlow = true,
                    UseWashRing = false,
                    UseHeatShimmer = false,
                };

            case AircraftThrustPreset.StealthSupersonic:
                // XF-72 Nightjar twin 2D rectangular low-observable exhaust slots.
                return new AircraftThrustProfile
                {
                    Preset = preset,
                    SlotAspectX = 1.85f,
                    SlotAspectY = 0.46f,
                    DryLength = 1.3f,
                    AbLength = 4.4f,
                    Radius = 0.44f,
                    WashRadius = 0.9f,
                    CoreColorDry = new AircraftThrustColor(0.95f, 0.48f, 0.16f),
                    CoreColorAb = new AircraftThrustColor(0.86f, 0.92f, 1.00f),
                    PlumeColorDry = new AircraftThrustColor(0.75f, 0.32f, 0.10f),
                    PlumeColorAb = new AircraftThrustColor(1.00f, 0.54f, 0.18f),
                    NozzleGlowColor = new AircraftThrustColor(1.00f, 0.42f, 0.11f),
                    WashColor = new AircraftThrustColor(0.70f, 0.84f, 1.00f),
                    DryIntensity = 0.42f,
                    AbIntensity = 2.85f,
                    NozzleGlowIntensity = 2.6f,
                    WashIntensity = 0f,
                    HeatShimmerIntensity = 0.28f,
                    AbThreshold = 0.85f,
                    SpoolUpRate = 3.8f,
                    SpoolDownRate = 3.0f,
                    AbIgniteRate = 7.5f,
                    AbDecayRate = 5.0f,
                    ShutdownFadeRate = 6.0f,
                    IgnitionBurstScale = 0.62f,
                    IgnitionBurstDecay = 4.8f,
                    FlickerFrequency = 21f,
                    FlickerAmplitude = 0.08f,
                    ScrollSpeedMin = 2.0f,
                    ScrollSpeedMax = 6.6f,
                    AltitudeExpandFactor = 1.55f,
                    AltitudeLengthFactor = 0.55f,
                    LowIrFloor = 0.04f,
                    UseCorePlume = true,
                    UseOuterPlume = true,
                    UseNozzleGlow = true,
                    UseWashRing = false,
                    UseHeatShimmer = false,
                };

            case AircraftThrustPreset.OrbitalBooster:
                // XF-72 Nightjar ARP-7 Apogee cryo/methane rocket booster packs.
                return new AircraftThrustProfile
                {
                    Preset = preset,
                    SlotAspectX = 1f,
                    SlotAspectY = 1f,
                    DryLength = 1.8f,
                    AbLength = 7.2f,
                    Radius = 0.34f,
                    WashRadius = 0.85f,
                    CoreColorDry = new AircraftThrustColor(0.58f, 0.82f, 1.00f),
                    CoreColorAb = new AircraftThrustColor(0.84f, 0.94f, 1.00f),
                    PlumeColorDry = new AircraftThrustColor(0.32f, 0.58f, 1.00f),
                    PlumeColorAb = new AircraftThrustColor(0.46f, 0.36f, 1.00f),
                    NozzleGlowColor = new AircraftThrustColor(0.72f, 0.84f, 1.00f),
                    WashColor = new AircraftThrustColor(0.60f, 0.78f, 1.00f),
                    DryIntensity = 1.35f,
                    AbIntensity = 3.85f,
                    NozzleGlowIntensity = 3.6f,
                    WashIntensity = 0f,
                    HeatShimmerIntensity = 0.22f,
                    AbThreshold = 0.25f,
                    SpoolUpRate = 12.0f,
                    SpoolDownRate = 9.0f,
                    AbIgniteRate = 14.0f,
                    AbDecayRate = 7.5f,
                    ShutdownFadeRate = 8.0f,
                    IgnitionBurstScale = 0.85f,
                    IgnitionBurstDecay = 5.2f,
                    FlickerFrequency = 26f,
                    FlickerAmplitude = 0.11f,
                    ScrollSpeedMin = 3.2f,
                    ScrollSpeedMax = 8.8f,
                    AltitudeExpandFactor = 2.65f,
                    AltitudeLengthFactor = 0.95f,
                    MinAirDensity = 0.005f,
                    LowIrFloor = 0f,
                    UseCorePlume = true,
                    UseOuterPlume = true,
                    UseNozzleGlow = true,
                    UseWashRing = false,
                    UseHeatShimmer = true,
                };

            case AircraftThrustPreset.ElectricTiltDuct:
                // VS-4 Skylark quad electric tilt-ducts (cool cyan annular wash + optional tail glow).
                return new AircraftThrustProfile
                {
                    Preset = preset,
                    SlotAspectX = 1f,
                    SlotAspectY = 1f,
                    DryLength = 0.95f,
                    AbLength = 1.85f,
                    Radius = 0.52f,
                    WashRadius = 1.25f,
                    CoreColorDry = new AircraftThrustColor(0.32f, 0.86f, 1.00f),
                    CoreColorAb = new AircraftThrustColor(0.62f, 0.96f, 1.00f),
                    PlumeColorDry = new AircraftThrustColor(0.18f, 0.64f, 0.95f),
                    PlumeColorAb = new AircraftThrustColor(0.36f, 0.84f, 1.00f),
                    NozzleGlowColor = new AircraftThrustColor(0.95f, 0.42f, 0.10f),
                    WashColor = new AircraftThrustColor(0.42f, 0.88f, 1.00f),
                    DryIntensity = 0.25f,
                    AbIntensity = 0.95f,
                    NozzleGlowIntensity = 1.8f,
                    WashIntensity = 0.95f,
                    HeatShimmerIntensity = 0.14f,
                    AbThreshold = 0.88f,
                    SpoolUpRate = 5.5f,
                    SpoolDownRate = 4.2f,
                    AbIgniteRate = 6.0f,
                    AbDecayRate = 4.8f,
                    ShutdownFadeRate = 4.5f,
                    IgnitionBurstScale = 0.22f,
                    IgnitionBurstDecay = 4.5f,
                    FlickerFrequency = 18f,
                    FlickerAmplitude = 0.04f,
                    ScrollSpeedMin = 1.8f,
                    ScrollSpeedMax = 4.6f,
                    AltitudeExpandFactor = 0.35f,
                    AltitudeLengthFactor = 0.15f,
                    LowIrFloor = 0.12f,
                    UseCorePlume = false,
                    UseOuterPlume = false,
                    UseNozzleGlow = true,
                    UseWashRing = true,
                    UseHeatShimmer = true,
                };

            case AircraftThrustPreset.StealthProprotor:
                // SV-78 Shearwater cooled turbofan slot exhaust + stop-fold proprotor downwash rings.
                return new AircraftThrustProfile
                {
                    Preset = preset,
                    SlotAspectX = 1.55f,
                    SlotAspectY = 0.56f,
                    DryLength = 1.45f,
                    AbLength = 3.25f,
                    Radius = 0.42f,
                    WashRadius = 2.8f,
                    CoreColorDry = new AircraftThrustColor(0.92f, 0.56f, 0.26f),
                    CoreColorAb = new AircraftThrustColor(1.00f, 0.78f, 0.46f),
                    PlumeColorDry = new AircraftThrustColor(0.72f, 0.44f, 0.24f),
                    PlumeColorAb = new AircraftThrustColor(0.95f, 0.56f, 0.24f),
                    NozzleGlowColor = new AircraftThrustColor(0.98f, 0.46f, 0.16f),
                    WashColor = new AircraftThrustColor(0.68f, 0.80f, 0.88f),
                    DryIntensity = 0.55f,
                    AbIntensity = 1.55f,
                    NozzleGlowIntensity = 1.9f,
                    WashIntensity = 0.62f,
                    HeatShimmerIntensity = 0.22f,
                    AbThreshold = 0.85f,
                    SpoolUpRate = 3.0f,
                    SpoolDownRate = 2.5f,
                    AbIgniteRate = 5.0f,
                    AbDecayRate = 4.0f,
                    ShutdownFadeRate = 4.2f,
                    IgnitionBurstScale = 0.25f,
                    IgnitionBurstDecay = 4.0f,
                    FlickerFrequency = 16f,
                    FlickerAmplitude = 0.06f,
                    ScrollSpeedMin = 1.4f,
                    ScrollSpeedMax = 4.0f,
                    AltitudeExpandFactor = 0.75f,
                    AltitudeLengthFactor = 0.25f,
                    LowIrFloor = 0.05f,
                    UseCorePlume = false,
                    UseOuterPlume = false,
                    UseNozzleGlow = true,
                    UseWashRing = true,
                    UseHeatShimmer = false,
                };

            case AircraftThrustPreset.HybridElectricTiltrotor:
                // RH-68 Sparrowhawk buried Comanche dorsal IR slot diffuser (0 in EV) + twin OSTR electric proprotor wash rings.
                return new AircraftThrustProfile
                {
                    Preset = preset,
                    SlotAspectX = 2.10f,
                    SlotAspectY = 0.35f,
                    DryLength = 0.85f,
                    AbLength = 1.65f,
                    Radius = 0.32f,
                    WashRadius = 2.95f,
                    CoreColorDry = new AircraftThrustColor(0.84f, 0.46f, 0.20f),
                    CoreColorAb = new AircraftThrustColor(0.96f, 0.62f, 0.28f),
                    PlumeColorDry = new AircraftThrustColor(0.62f, 0.36f, 0.16f),
                    PlumeColorAb = new AircraftThrustColor(0.88f, 0.48f, 0.20f),
                    NozzleGlowColor = new AircraftThrustColor(0.95f, 0.44f, 0.14f),
                    WashColor = new AircraftThrustColor(0.46f, 0.86f, 0.96f),
                    DryIntensity = 0.28f,
                    AbIntensity = 0.72f,
                    NozzleGlowIntensity = 1.45f,
                    WashIntensity = 0.68f,
                    HeatShimmerIntensity = 0.20f,
                    AbThreshold = 0.88f,
                    SpoolUpRate = 4.2f,
                    SpoolDownRate = 3.5f,
                    AbIgniteRate = 5.5f,
                    AbDecayRate = 4.2f,
                    ShutdownFadeRate = 5.0f,
                    IgnitionBurstScale = 0.18f,
                    IgnitionBurstDecay = 4.2f,
                    FlickerFrequency = 16f,
                    FlickerAmplitude = 0.05f,
                    ScrollSpeedMin = 1.4f,
                    ScrollSpeedMax = 3.6f,
                    AltitudeExpandFactor = 0.55f,
                    AltitudeLengthFactor = 0.20f,
                    LowIrFloor = 0.0f,
                    UseCorePlume = false,
                    UseOuterPlume = false,
                    UseNozzleGlow = true,
                    UseWashRing = true,
                    UseHeatShimmer = true,
                };

            case AircraftThrustPreset.StovlReheatVector:
            default:
                // KR-37 Rosomakha twin 3BSM vectoring turbojets + 4 lift-fan wash rings.
                return new AircraftThrustProfile
                {
                    Preset = AircraftThrustPreset.StovlReheatVector,
                    SlotAspectX = 1f,
                    SlotAspectY = 1f,
                    DryLength = 1.65f,
                    AbLength = 5.2f,
                    Radius = 0.43f,
                    WashRadius = 1.15f,
                    CoreColorDry = new AircraftThrustColor(0.98f, 0.52f, 0.18f),
                    CoreColorAb = new AircraftThrustColor(0.94f, 0.96f, 1.00f),
                    PlumeColorDry = new AircraftThrustColor(0.86f, 0.36f, 0.11f),
                    PlumeColorAb = new AircraftThrustColor(1.00f, 0.56f, 0.20f),
                    NozzleGlowColor = new AircraftThrustColor(1.00f, 0.46f, 0.14f),
                    WashColor = new AircraftThrustColor(0.76f, 0.86f, 0.95f),
                    DryIntensity = 0.62f,
                    AbIntensity = 3.25f,
                    NozzleGlowIntensity = 3.4f,
                    WashIntensity = 0.85f,
                    HeatShimmerIntensity = 0.26f,
                    AbThreshold = 0.85f,
                    SpoolUpRate = 4.0f,
                    SpoolDownRate = 3.2f,
                    AbIgniteRate = 8.0f,
                    AbDecayRate = 5.2f,
                    ShutdownFadeRate = 5.5f,
                    IgnitionBurstScale = 0.68f,
                    IgnitionBurstDecay = 4.6f,
                    FlickerFrequency = 19f,
                    FlickerAmplitude = 0.09f,
                    ScrollSpeedMin = 2.0f,
                    ScrollSpeedMax = 6.2f,
                    AltitudeExpandFactor = 1.25f,
                    AltitudeLengthFactor = 0.40f,
                    LowIrFloor = 0.06f,
                    UseCorePlume = true,
                    UseOuterPlume = true,
                    UseNozzleGlow = true,
                    UseWashRing = false,
                    UseHeatShimmer = false,
                    PreferNativeAfterburner = true,
                };
        }
    }

    public AircraftThrustProfile WithScale(float scale)
    {
        float s = MathF.Max(0.05f, scale);
        return Clone(
            dryLength: DryLength * s,
            abLength: AbLength * s,
            radius: Radius * s,
            washRadius: WashRadius * s);
    }

    public AircraftThrustProfile WithAspect(float aspectX, float aspectY) => Clone(
        slotAspectX: MathF.Max(0.1f, aspectX),
        slotAspectY: MathF.Max(0.1f, aspectY));

    public AircraftThrustProfile WithWashRing(bool enabled, float washRadius = -1f) => Clone(
        useWashRing: enabled,
        washRadius: washRadius > 0f ? washRadius : WashRadius);

    public AircraftThrustProfile WithPlumeEnabled(bool core, bool outer, bool glow, bool shimmer) => Clone(
        useCorePlume: core,
        useOuterPlume: outer,
        useNozzleGlow: glow,
        useHeatShimmer: shimmer);

    public AircraftThrustProfile WithMonochrome() => Clone(
        coreColorDry: CoreColorDry.ToMonochrome(),
        coreColorAb: CoreColorAb.ToMonochrome(),
        plumeColorDry: PlumeColorDry.ToMonochrome(),
        plumeColorAb: PlumeColorAb.ToMonochrome(),
        nozzleGlowColor: NozzleGlowColor.ToMonochrome(),
        washColor: WashColor.ToMonochrome(),
        monochrome: true);

    public AircraftThrustProfile WithTint(AircraftThrustColor coreAb, AircraftThrustColor plumeAb, AircraftThrustColor glow) => Clone(
        coreColorAb: coreAb,
        plumeColorAb: plumeAb,
        nozzleGlowColor: glow);

    public AircraftThrustProfile WithNativeAfterburner(bool preferNative) => Clone(preferNativeAfterburner: preferNative);

    public AircraftThrustProfile WithLowIrFloor(float floor) => Clone(lowIrFloor: AircraftThrustDomain.Clamp01(floor));

    private AircraftThrustProfile Clone(
        float? slotAspectX = null,
        float? slotAspectY = null,
        float? dryLength = null,
        float? abLength = null,
        float? radius = null,
        float? washRadius = null,
        AircraftThrustColor? coreColorDry = null,
        AircraftThrustColor? coreColorAb = null,
        AircraftThrustColor? plumeColorDry = null,
        AircraftThrustColor? plumeColorAb = null,
        AircraftThrustColor? nozzleGlowColor = null,
        AircraftThrustColor? washColor = null,
        float? lowIrFloor = null,
        bool? useCorePlume = null,
        bool? useOuterPlume = null,
        bool? useNozzleGlow = null,
        bool? useWashRing = null,
        bool? useHeatShimmer = null,
        bool? preferNativeAfterburner = null,
        bool? monochrome = null)
    {
        return new AircraftThrustProfile
        {
            Preset = Preset,
            SlotAspectX = slotAspectX ?? SlotAspectX,
            SlotAspectY = slotAspectY ?? SlotAspectY,
            DryLength = dryLength ?? DryLength,
            AbLength = abLength ?? AbLength,
            Radius = radius ?? Radius,
            WashRadius = washRadius ?? WashRadius,
            CoreColorDry = coreColorDry ?? CoreColorDry,
            CoreColorAb = coreColorAb ?? CoreColorAb,
            PlumeColorDry = plumeColorDry ?? PlumeColorDry,
            PlumeColorAb = plumeColorAb ?? PlumeColorAb,
            NozzleGlowColor = nozzleGlowColor ?? NozzleGlowColor,
            WashColor = washColor ?? WashColor,
            DryIntensity = DryIntensity,
            AbIntensity = AbIntensity,
            NozzleGlowIntensity = NozzleGlowIntensity,
            WashIntensity = WashIntensity,
            HeatShimmerIntensity = HeatShimmerIntensity,
            AbThreshold = AbThreshold,
            SpoolUpRate = SpoolUpRate,
            SpoolDownRate = SpoolDownRate,
            AbIgniteRate = AbIgniteRate,
            AbDecayRate = AbDecayRate,
            ShutdownFadeRate = ShutdownFadeRate,
            IgnitionBurstScale = IgnitionBurstScale,
            IgnitionBurstDecay = IgnitionBurstDecay,
            FlickerFrequency = FlickerFrequency,
            FlickerAmplitude = FlickerAmplitude,
            ScrollSpeedMin = ScrollSpeedMin,
            ScrollSpeedMax = ScrollSpeedMax,
            AltitudeExpandFactor = AltitudeExpandFactor,
            AltitudeLengthFactor = AltitudeLengthFactor,
            MinAirDensity = MinAirDensity,
            LowIrFloor = lowIrFloor ?? LowIrFloor,
            UseCorePlume = useCorePlume ?? UseCorePlume,
            UseOuterPlume = useOuterPlume ?? UseOuterPlume,
            UseNozzleGlow = useNozzleGlow ?? UseNozzleGlow,
            UseWashRing = useWashRing ?? UseWashRing,
            UseHeatShimmer = useHeatShimmer ?? UseHeatShimmer,
            PreferNativeAfterburner = preferNativeAfterburner ?? PreferNativeAfterburner,
            Monochrome = monochrome ?? Monochrome,
        };
    }
}

/// <summary>Per-frame propulsion telemetry fed into <see cref="AircraftThrustState.Step"/>.</summary>
public readonly struct AircraftThrustInput
{
    public readonly float Throttle;
    public readonly float Afterburner;
    public readonly float RpmRatio;
    public readonly float AirDensity;
    public readonly float Suppression;
    public readonly float PowerFactor;
    public readonly bool IsShutDown;

    public AircraftThrustInput(
        float throttle,
        float afterburner,
        float rpmRatio,
        float airDensity = 0f,
        float suppression = 1f,
        float powerFactor = 1f,
        bool isShutDown = false)
    {
        Throttle = throttle;
        Afterburner = afterburner;
        RpmRatio = rpmRatio;
        AirDensity = airDensity;
        Suppression = suppression;
        PowerFactor = powerFactor;
        IsShutDown = isShutDown;
    }

    public static AircraftThrustInput FromThrottle(
        float throttle,
        float rpmRatio,
        float abThreshold,
        float airDensity = 0f,
        float suppression = 1f,
        float powerFactor = 1f,
        bool isShutDown = false)
    {
        float t = AircraftThrustDomain.Clamp01(throttle);
        float rpm = AircraftThrustDomain.Clamp01(rpmRatio);
        float ab = 0f;
        if (!isShutDown && rpm > 0.72f && t > abThreshold && abThreshold < 0.999f)
        {
            ab = AircraftThrustDomain.Clamp01((t - abThreshold) / (1f - abThreshold));
            float rpmGate = AircraftThrustDomain.Clamp01((rpm - 0.72f) / 0.16f);
            ab *= rpmGate;
        }
        return new AircraftThrustInput(t, ab, rpm, airDensity, suppression, powerFactor, isShutDown);
    }
}

/// <summary>Computed zero-allocation visual drive values for one nozzle or duct emitter.</summary>
public struct AircraftThrustOutput
{
    public bool CoreVisible;
    public bool OuterVisible;
    public bool GlowVisible;
    public bool WashVisible;
    public bool ShimmerVisible;

    public float SmoothDry;
    public float SmoothAb;
    public float SmoothRpm;
    public float IgnitionBurst;
    public float Flicker;
    public float ScrollSpeed;
    public float ScrollOffset;
    public float Temperature;
    public float NativeBrightness;

    public float CoreLength;
    public float CoreRadiusX;
    public float CoreRadiusY;
    public float CoreAlpha;
    public AircraftThrustColor CoreColor;

    public float OuterLength;
    public float OuterRadiusX;
    public float OuterRadiusY;
    public float OuterAlpha;
    public AircraftThrustColor OuterColor;

    public float NozzleGlowLevel;
    public AircraftThrustColor NozzleGlowColor;

    public float WashRadius;
    public float WashAlpha;
    public float WashSpinSpeed;
    public AircraftThrustColor WashColor;

    public float ShimmerScale;
    public float ShimmerAlpha;
}

/// <summary>Stateful per-nozzle smoother producing flicker, ignition burst, altitude flare, and clean shutdown fade.</summary>
public struct AircraftThrustState
{
    public float SmoothDry;
    public float SmoothAb;
    public float SmoothRpm;
    public float SmoothSuppression;
    public float IgnitionBurst;
    public float ScrollOffset;
    public bool WasBurnActive;
    public bool Initialized;

    public void Reset()
    {
        SmoothDry = 0f;
        SmoothAb = 0f;
        SmoothRpm = 0f;
        SmoothSuppression = 1f;
        IgnitionBurst = 0f;
        ScrollOffset = 0f;
        WasBurnActive = false;
        Initialized = false;
    }

    public void Step(
        AircraftThrustProfile profile,
        in AircraftThrustInput input,
        float dt,
        float time,
        float seed,
        out AircraftThrustOutput output)
    {
        output = default;
        if (profile == null) return;

        float safeDt = dt < 0f ? 0f : (dt > 0.25f ? 0.25f : dt);
        if (!Initialized)
        {
            SmoothSuppression = AircraftThrustDomain.Clamp01(input.Suppression);
            Initialized = true;
        }

        float power = input.IsShutDown ? 0f : AircraftThrustDomain.Clamp01(input.PowerFactor);
        float targetRpm = input.IsShutDown ? 0f : AircraftThrustDomain.Clamp01(input.RpmRatio) * power;
        float targetDry = input.IsShutDown ? 0f : AircraftThrustDomain.Clamp01(MathF.Max(input.Throttle * 0.85f, input.RpmRatio * 0.55f)) * power;
        float targetAb = input.IsShutDown ? 0f : AircraftThrustDomain.Clamp01(input.Afterburner) * power;
        float targetSup = AircraftThrustDomain.Clamp01(input.Suppression);

        float rpmRate = input.IsShutDown ? profile.ShutdownFadeRate : (targetRpm >= SmoothRpm ? profile.SpoolUpRate : profile.SpoolDownRate);
        float dryRate = input.IsShutDown ? profile.ShutdownFadeRate : (targetDry >= SmoothDry ? profile.SpoolUpRate : profile.SpoolDownRate);
        float abRate = input.IsShutDown ? profile.ShutdownFadeRate : (targetAb >= SmoothAb ? profile.AbIgniteRate : profile.AbDecayRate);

        SmoothRpm = MoveExp(SmoothRpm, targetRpm, rpmRate, safeDt);
        SmoothDry = MoveExp(SmoothDry, targetDry, dryRate, safeDt);
        SmoothAb = MoveExp(SmoothAb, targetAb, abRate, safeDt);
        SmoothSuppression = MoveExp(SmoothSuppression, targetSup, 8.0f, safeDt);

        if (SmoothRpm < 0.0005f) SmoothRpm = 0f;
        if (SmoothDry < 0.0005f) SmoothDry = 0f;
        if (SmoothAb < 0.0005f) SmoothAb = 0f;

        // Detect ignition crossing and trigger an exponentially decaying flare burst.
        float burnLevel = profile.Preset == AircraftThrustPreset.OrbitalBooster ? MathF.Max(targetAb, targetDry) : targetAb;
        bool burnActive = !input.IsShutDown && burnLevel > 0.08f && power > 0.05f;
        if (burnActive && !WasBurnActive)
            IgnitionBurst = 1f;
        else if (IgnitionBurst > 0f)
            IgnitionBurst = MoveExp(IgnitionBurst, 0f, profile.IgnitionBurstDecay, safeDt);
        if (IgnitionBurst < 0.001f) IgnitionBurst = 0f;
        WasBurnActive = burnActive;

        float flick = AircraftThrustDomain.SampleFlicker(time, seed, profile.FlickerFrequency, profile.FlickerAmplitude);
        // airDensity <= 0 means unspecified/auto (AircraftThrustFx supplies live density; standalone domain callers default to sea level).
        float rawDensity = input.AirDensity > 0f ? input.AirDensity : 1f;
        float density = MathF.Max(profile.MinAirDensity, AircraftThrustDomain.Clamp01(rawDensity));
        float vacuumFactor = AircraftThrustDomain.Clamp01(1f - density);
        // Smooth nonlinear curve so expansion becomes dramatic above ~15 km / low ambient pressure.
        float altCurve = vacuumFactor * vacuumFactor;

        float radiusExpand = 1f + profile.AltitudeExpandFactor * altCurve;
        float lengthExpand = 1f + profile.AltitudeLengthFactor * altCurve;
        float burst = 1f + IgnitionBurst * profile.IgnitionBurstScale;

        float irScale = profile.LowIrFloor + (1f - profile.LowIrFloor) * SmoothSuppression;
        if (SmoothSuppression <= 0.001f && profile.LowIrFloor <= 0.001f) irScale = 0f;
        float combined = AircraftThrustDomain.Clamp01(MathF.Max(SmoothDry * 0.55f, SmoothAb));

        float scrollSpeed = profile.ScrollSpeedMin + (profile.ScrollSpeedMax - profile.ScrollSpeedMin) * combined;
        ScrollOffset += scrollSpeed * safeDt;
        if (ScrollOffset > 1000f) ScrollOffset -= 1000f;

        output.SmoothDry = SmoothDry;
        output.SmoothAb = SmoothAb;
        output.SmoothRpm = SmoothRpm;
        output.IgnitionBurst = IgnitionBurst;
        output.Flicker = flick;
        output.ScrollSpeed = scrollSpeed;
        output.ScrollOffset = ScrollOffset;
        output.Temperature = AircraftThrustDomain.Clamp01(0.25f * SmoothDry + 0.85f * SmoothAb + 0.2f * IgnitionBurst);
        output.NativeBrightness = MathF.Max(0f, SmoothAb * burst * (1f + flick * 0.5f) * irScale);

        bool isRocket = profile.Preset == AircraftThrustPreset.OrbitalBooster;
        bool hasPlume = profile.UseCorePlume || profile.UseOuterPlume;
        // Rocket boosters emit whenever burning; air-breathing jet flames only emit on afterburner (max thrust).
        float plumeDrive = isRocket ? MathF.Max(SmoothDry, SmoothAb) : SmoothAb;

        float baseLen = isRocket
            ? profile.DryLength * (0.28f + 0.72f * SmoothDry) + (profile.AbLength - profile.DryLength) * SmoothAb
            : profile.AbLength * (0.22f + 0.78f * SmoothAb);
        float coreLen = MathF.Max(0.01f, baseLen * lengthExpand * (1f + flick * 0.6f) * (1f + IgnitionBurst * profile.IgnitionBurstScale * 0.32f));
        float outerLen = coreLen * (1.12f + 0.14f * SmoothAb + 0.22f * altCurve);

        float coreBaseR = profile.Radius * (0.58f + 0.42f * plumeDrive)
                        * (1f + 0.45f * profile.AltitudeExpandFactor * altCurve)
                        * (1f + flick * 0.25f);
        float outerBaseR = profile.Radius * (0.86f + 0.38f * plumeDrive) * radiusExpand * (1f + flick * 0.35f);

        float coreVis = plumeDrive * irScale;
        float outerVis = plumeDrive * irScale;

        output.CoreLength = coreLen;
        output.CoreRadiusX = coreBaseR * profile.SlotAspectX;
        output.CoreRadiusY = coreBaseR * profile.SlotAspectY;
        output.CoreAlpha = AircraftThrustDomain.Clamp01(coreVis * 0.96f);
        float coreGain = (isRocket
                ? (profile.DryIntensity + (profile.AbIntensity - profile.DryIntensity) * SmoothAb)
                : (profile.AbIntensity * (0.35f + 0.65f * SmoothAb)))
            * burst * (1f + flick * 0.5f) * irScale;
        AircraftThrustColor coreHue = AircraftThrustColor.Lerp(profile.CoreColorDry, profile.CoreColorAb, SmoothAb + IgnitionBurst * 0.35f);
        output.CoreColor = coreHue.Scaled(coreGain);
        output.CoreVisible = profile.UseCorePlume && output.CoreAlpha > 0.008f && coreGain > 0.008f;

        output.OuterLength = outerLen;
        output.OuterRadiusX = outerBaseR * profile.SlotAspectX;
        output.OuterRadiusY = outerBaseR * profile.SlotAspectY;
        output.OuterAlpha = AircraftThrustDomain.Clamp01(outerVis * 0.72f);
        float outerGain = (isRocket
                ? (profile.DryIntensity * 0.65f + (profile.AbIntensity * 0.62f - profile.DryIntensity * 0.65f) * SmoothAb)
                : (profile.AbIntensity * 0.62f * (0.35f + 0.65f * SmoothAb)))
            * burst * (1f + flick * 0.4f) * irScale;
        AircraftThrustColor outerHue = AircraftThrustColor.Lerp(profile.PlumeColorDry, profile.PlumeColorAb, SmoothAb);
        output.OuterColor = outerHue.Scaled(outerGain);
        output.OuterVisible = profile.UseOuterPlume && output.OuterAlpha > 0.008f && outerGain > 0.008f;

        // Afterburning jets match vanilla JetNozzle.Afterburner: flameholder glow lights only with reheat;
        // non-plume recessed vents (e.g. turbogenerator louvers) retain smooth dry thermal glow.
        float glowDrive = (!isRocket && hasPlume)
            ? AircraftThrustDomain.Clamp01(SmoothAb * 0.95f + IgnitionBurst * 0.25f)
            : AircraftThrustDomain.Clamp01(SmoothDry * SmoothDry * 0.48f + SmoothAb * 0.92f + IgnitionBurst * 0.25f);
        output.NozzleGlowLevel = glowDrive * profile.NozzleGlowIntensity * (1f + flick * 0.18f) * irScale;
        output.NozzleGlowColor = profile.NozzleGlowColor.Scaled(output.NozzleGlowLevel);
        output.GlowVisible = profile.UseNozzleGlow && output.NozzleGlowLevel > 0.01f;

        float washDrive = SmoothRpm * SmoothRpm * (0.35f + 0.65f * MathF.Max(SmoothDry, SmoothAb));
        output.WashRadius = profile.WashRadius * (0.78f + 0.28f * SmoothRpm + 0.10f * flick);
        output.WashAlpha = AircraftThrustDomain.Clamp01(washDrive * 0.85f * (0.4f + 0.6f * SmoothSuppression));
        output.WashSpinSpeed = 90f + 540f * SmoothRpm;
        output.WashColor = profile.WashColor.Scaled(profile.WashIntensity * (0.45f + 0.55f * SmoothRpm));
        output.WashVisible = profile.UseWashRing && output.WashAlpha > 0.01f;

        float shimmerDrive = (!isRocket && hasPlume)
            ? SmoothAb * (0.3f + 0.7f * density)
            : MathF.Max(SmoothDry * 0.6f, SmoothAb) * (0.3f + 0.7f * density);
        output.ShimmerScale = profile.Radius * (1.25f + 0.65f * combined);
        output.ShimmerAlpha = AircraftThrustDomain.Clamp01(shimmerDrive * profile.HeatShimmerIntensity * irScale);
        output.ShimmerVisible = profile.UseHeatShimmer && output.ShimmerAlpha > 0.01f;
    }

    private static float MoveExp(float current, float target, float rate, float dt)
    {
        if (rate <= 0f || dt <= 0f) return target;
        float k = 1f - MathF.Exp(-rate * dt);
        return current + (target - current) * k;
    }
}

public static class AircraftThrustDomain
{
    public static float Clamp01(float v) => v <= 0f ? 0f : (v >= 1f ? 1f : v);

    /// <summary>
    /// Smooth piecewise ISA-style barometric air-density ratio (1.0 at sea level, ~0.0005 at 55 km).
    /// Drives high-altitude / exoatmospheric plume expansion when a caller does not supply game density.
    /// </summary>
    public static float ComputeIsaAirDensity(float altitudeMeters)
    {
        float h = altitudeMeters < 0f ? 0f : altitudeMeters;
        if (h <= 11000f)
        {
            float baseT = 1f - 2.25577e-5f * h;
            return MathF.Pow(MathF.Max(0.01f, baseT), 4.25588f);
        }
        if (h <= 25000f)
        {
            return 0.297076f * MathF.Exp(-0.000157688f * (h - 11000f));
        }
        return MathF.Max(0.0005f, 0.03268f * MathF.Exp(-0.000142f * (h - 25000f)));
    }

    /// <summary>Deterministic composite multi-harmonic flicker free of allocations or UnityEngine.Random.</summary>
    public static float SampleFlicker(float time, float seed, float frequency, float amplitude)
    {
        float t = time * frequency + seed * 13.73f;
        float wave = 0.55f * MathF.Sin(t * 1.00f)
                   + 0.30f * MathF.Sin(t * 2.37f + seed * 3.11f)
                   + 0.15f * MathF.Sin(t * 4.71f - seed * 7.49f);
        return wave * amplitude;
    }
}
