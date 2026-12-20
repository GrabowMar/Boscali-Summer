using System;

namespace BoscaliSummer.Features.Airframes.Domain;

internal readonly struct MegaplaneArmorSpec
{
    public readonly float PierceArmor;
    public readonly float PierceTolerance;
    public readonly float BlastArmor;
    public readonly float BlastTolerance;
    public readonly float FireArmor;
    public readonly float FireTolerance;
    public readonly float OverpressureLimit;

    public MegaplaneArmorSpec(
        float pierceArmor,
        float pierceTolerance,
        float blastArmor,
        float blastTolerance,
        float fireArmor,
        float fireTolerance,
        float overpressureLimit = 10f)
    {
        PierceArmor = pierceArmor;
        PierceTolerance = pierceTolerance;
        BlastArmor = blastArmor;
        BlastTolerance = blastTolerance;
        FireArmor = fireArmor;
        FireTolerance = fireTolerance;
        OverpressureLimit = overpressureLimit;
    }
}

/// <summary>
/// Pure damage-calibration rules for the KY-44 Groza, calibrated directly against
/// vanilla C-75 Mercator (CargoJet1) so guns, missiles, bombs, lasers, and fires
/// damage and destroy Groza through the same native rules.
/// </summary>
internal static class MegaplaneDamageDomain
{
    // Cap effective blast-area radius so 88 m hull boxes and 140 m tail booms do not
    // under-sample FragTrace area fraction compared to Mercator's 3-5 m sections.
    internal const float MaxBlastExtentRadius = 16f;

    // Mercator CargoJet1 fuel-tank ignition thresholds (donor Darkreach used 2..10, which flash-ignited on grazes).
    internal const float FuelIgnitionPierceMin = 10f;
    internal const float FuelIgnitionPierceMax = 400f;
    internal const float FuelIgnitionBlastMin = 20f;
    internal const float FuelIgnitionBlastMax = 1000f;

    // AI salvo planner multiplier (Mercator is 1.5; Groza is a larger heavy strategic target).
    internal const float DamageTolerance = 3f;

    // Mercator-equivalent armor tiers on Groza's 100 -> 0 HP part scale
    // (Mercator uses p15/14, b40/5 [engines b40/7], f0/1 across 200..600 HP structural spans).
    internal static readonly MegaplaneArmorSpec PrimaryHull = new(15f, 30f, 40f, 5f, 0f, 2.5f);
    internal static readonly MegaplaneArmorSpec MainWingBox = new(15f, 45f, 40f, 5f, 0f, 2.5f);
    internal static readonly MegaplaneArmorSpec OuterWing = new(15f, 30f, 40f, 5f, 0f, 2.5f);
    internal static readonly MegaplaneArmorSpec EnginePod = new(15f, 25f, 40f, 7f, 0f, 2.5f);
    internal static readonly MegaplaneArmorSpec EmpennageAndCore = new(15f, 22f, 40f, 5f, 0f, 2.5f);
    internal static readonly MegaplaneArmorSpec ControlSurface = new(12f, 14f, 35f, 4f, 0f, 2.0f);
    internal static readonly MegaplaneArmorSpec BreakawaySkin = new(10f, 12f, 30f, 4f, 0f, 2.0f);

    internal static MegaplaneArmorSpec ClassifyPart(string partName, bool isRoot, bool isFragment, bool isForebodyPanel)
    {
        if (isRoot) return PrimaryHull;
        if (isFragment || isForebodyPanel) return BreakawaySkin;
        if (string.IsNullOrEmpty(partName)) return EmpennageAndCore;

        switch (partName)
        {
            case "body_F":
            case "fuselage_F":
            case "cockpit":
            case "fuselage_R":
            case "reactor":
                return PrimaryHull;

            case "engine_L":
            case "engine_R":
            case "gearbay_L":
            case "gearbay_R":
                return MainWingBox;

            case "wing1b_L":
            case "wing1b_R":
            case "wing2_L":
            case "wing2_R":
                return OuterWing;

            case "pod1_L":
            case "pod1_R":
            case "nacelle_L":
            case "nacelle_R":
            case "flap_L":
            case "flap_R":
            case "pod4_L":
            case "pod4_R":
                return EnginePod;

            case "wingtip_L":
            case "wingtip_R":
            case "aileron_L":
            case "aileron_R":
            case "wing1a_L":
            case "wing1a_R":
            case "innerFlap_L":
            case "innerFlap_R":
            case "rudder_L":
            case "rudder_R":
            case "elevator":
                return ControlSurface;

            default:
                return EmpennageAndCore;
        }
    }

    /// <summary>
    /// Exact DamageEffects.FragTrace amountAffected formula evaluated against the owning
    /// AeroPart's capped extent rather than a tiny sub-collider proxy.
    /// </summary>
    internal static float ComputeBlastAffected(float distance, float blastPower, float ownerAverageRadius, float blastArmor)
    {
        float d = distance > 0f ? distance : 0f;
        float bp = blastPower > 0f ? blastPower : 0f;
        float r = ownerAverageRadius > MaxBlastExtentRadius ? MaxBlastExtentRadius : ownerAverageRadius;
        if (r < 0.5f) r = 0.5f;
        float area = r * r;
        float spanSq = d * d >= bp * bp ? d * d : bp * bp;
        float ratio = spanSq / area;
        if (ratio > 10f) ratio = 10f;
        float denom = 1f + (blastArmor > 0f ? blastArmor : 0f) * 0.05f;
        float affected = ratio / denom;
        if (affected < 0f) return 0f;
        return affected > 1f ? 1f : affected;
    }

    /// <summary>
    /// High-water-mark delta across multiple hitboxes belonging to one AeroPart within
    /// the same explosion: returns only the positive increase over the strongest hit so far.
    /// </summary>
    internal static float ComputeBlastDelta(float currentPeak, float candidateEffectiveBlast, out float nextPeak)
    {
        if (candidateEffectiveBlast <= currentPeak || candidateEffectiveBlast <= 0f)
        {
            nextPeak = currentPeak;
            return 0f;
        }
        nextPeak = candidateEffectiveBlast;
        return candidateEffectiveBlast - (currentPeak > 0f ? currentPeak : 0f);
    }

    internal static float ComputeNetPierceDamage(float rawPierce, MegaplaneArmorSpec armor)
    {
        float over = rawPierce - armor.PierceArmor;
        if (over <= 0f) return 0f;
        return over / Math.Max(armor.PierceTolerance, 0.01f);
    }

    internal static float ComputeFragBlastDamage(float blastYield, float distance, float ownerAverageRadius, MegaplaneArmorSpec armor)
    {
        if (blastYield <= 0f) return 0f;
        float blastPower = MathF.Pow(blastYield, 0.3333f);
        float num4 = Math.Max(distance / Math.Max(blastPower, 0.001f), 1f);
        float num5 = 25000f / (num4 * num4 * num4);
        float armorDenom = armor.BlastArmor * 2f;
        float num9 = armorDenom > 0f
            ? Math.Clamp((blastPower * 500f - armor.BlastArmor) / armorDenom, 0f, 1f)
            : 1f;
        num5 = num5 * num9 - armor.BlastArmor;
        if (num5 <= 0f) return 0f;
        float affected = ComputeBlastAffected(distance, blastPower, ownerAverageRadius, armor.BlastArmor);
        return num5 * affected / Math.Max(armor.BlastTolerance, 0.01f);
    }
}
