using System;
using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Domain;

internal readonly struct WatchtowerFacCandidate
{
    public readonly uint Id;
    public readonly float Score;

    public WatchtowerFacCandidate(uint id, float score)
    {
        Id = id;
        Score = score;
    }
}

/// <summary>
/// Pure rules of the ASQ-30B Watchtower II targeting pod: extra laser channels, which threats FAC AUTO-PAINT marks and in
/// which cone, infrared search range and target camera zoom.
/// </summary>
internal static class WatchtowerDomain
{
    public const string Name = "ASQ-30B Watchtower II";
    public const string ShortName = "WATCHTOWER II";
    public const string Description =
        "Multi-aperture targeting, FAC auto-paint, and EW relay pod. Adds +4 long-range (22 km) laser channels (+2 on a second pod, cap 8), " +
        "doubles TargetCam zoom, widens forward IRST to 180°, boosts MAWS to 12 km and drone relay link by 2.5x. " +
        "Select and tap Fire to toggle FAC AUTO-PAINT on up to 4 priority threats inside a 70° lower-hemisphere cone.";

    public const float MassKg = 185f;
    public const float Cost = 0.9f;

    public const int FirstPodBonusChannels = 4;
    public const int ExtraPodBonusChannels = 2;
    public const int MaxChannels = 8;
    public const float LaserRangeM = 22000f;

    public const float FacConeDeg = 70f;
    public const float FacHalfAngleDeg = FacConeDeg * 0.5f;
    public const float FacAxisDepressionDeg = 25f;
    public const float FacRangeM = 20000f;
    public const int FacMaxTargets = 4;
    public const float FacRefreshPeriodS = 0.35f;
    public const float FacThrottleS = 0.5f;

    public const float IrstRangeM = 28000f;
    public const float IrstConeDeg = 180f;
    public const float IrstPeriodS = 1f;

    public const float EsmRangeM = 90000f;
    public const float EsmPeriodS = 2f;

    public const float TargetCamZoomFactor = 0.5f;
    public const float TargetCamMinFovDeg = 0.125f;
    public const float TargetCamMaxFovDeg = 20f;

    private static readonly float CosDepress = Mathf.Cos(FacAxisDepressionDeg * Mathf.Deg2Rad);
    private static readonly float SinDepress = Mathf.Sin(FacAxisDepressionDeg * Mathf.Deg2Rad);

    public static int TotalLaserChannels(int baseChannels, int podCount)
    {
        int clampedBase = Mathf.Max(0, baseChannels);
        if (podCount <= 0) return clampedBase;
        int bonus = FirstPodBonusChannels + Mathf.Max(0, podCount - 1) * ExtraPodBonusChannels;
        return Mathf.Min(MaxChannels, clampedBase + bonus);
    }

    public static int ExtraLaserChannels(int baseChannels, int podCount) =>
        Mathf.Max(0, TotalLaserChannels(baseChannels, podCount) - Mathf.Max(0, baseChannels));

    public static float LaserRange(float baseRangeM, int podCount) =>
        podCount > 0 ? Mathf.Max(baseRangeM, LaserRangeM) : baseRangeM;

    public static bool InIrst(Vector3 forward, Vector3 toTarget, float rangeM = IrstRangeM)
    {
        if (toTarget.sqrMagnitude <= 1e-4f || toTarget.sqrMagnitude > rangeM * rangeM) return false;
        return Vector3.Angle(forward, toTarget) <= IrstConeDeg * 0.5f;
    }

    public static Vector3 FacLookAxis(Vector3 forward, Vector3 down)
    {
        Vector3 axis = forward.normalized * CosDepress + down.normalized * SinDepress;
        return axis.sqrMagnitude > 1e-6f ? axis.normalized : forward.normalized;
    }

    public static bool InFacCone(Vector3 forward, Vector3 down, Vector3 toTarget, float rangeM = FacRangeM)
    {
        if (toTarget.sqrMagnitude <= 1e-4f || toTarget.sqrMagnitude > rangeM * rangeM) return false;
        Vector3 axis = FacLookAxis(forward, down);
        return Vector3.Angle(axis, toTarget) <= FacHalfAngleDeg;
    }

    public static float FacThreatScore(bool hasRadarEmission, bool isShip, bool isGroundVehicle, bool isBuilding, float rangeM)
    {
        float score = 0f;
        if (hasRadarEmission) score += 400f;
        if (isShip) score += 260f;
        else if (isGroundVehicle) score += 180f;
        else if (isBuilding) score += 90f;
        else score += 40f;
        return score - Mathf.Clamp(rangeM, 0f, FacRangeM) * 0.005f;
    }

    public static void SelectFacTargets(IReadOnlyList<WatchtowerFacCandidate> candidates, List<uint> selectedIds, int maxCount = FacMaxTargets)
    {
        selectedIds.Clear();
        if (candidates == null || candidates.Count == 0 || maxCount <= 0) return;

        int cap = Mathf.Min(maxCount, FacMaxTargets);
        for (int pick = 0; pick < cap; pick++)
        {
            int bestIndex = -1;
            float bestScore = float.NegativeInfinity;
            uint bestId = uint.MaxValue;
            for (int i = 0; i < candidates.Count; i++)
            {
                WatchtowerFacCandidate candidate = candidates[i];
                if (candidate.Id == 0u || selectedIds.Contains(candidate.Id)) continue;
                if (candidate.Score > bestScore || (Mathf.Approximately(candidate.Score, bestScore) && candidate.Id < bestId))
                {
                    bestIndex = i;
                    bestScore = candidate.Score;
                    bestId = candidate.Id;
                }
            }
            if (bestIndex < 0) break;
            selectedIds.Add(candidates[bestIndex].Id);
        }
    }

    public static float ZoomedTargetCamFov(float vanillaTargetFov, bool fitted)
    {
        if (!fitted || !float.IsFinite(vanillaTargetFov)) return vanillaTargetFov;
        return Mathf.Clamp(vanillaTargetFov * TargetCamZoomFactor, TargetCamMinFovDeg, TargetCamMaxFovDeg);
    }

    public static string HudSummary(bool facAutoPaint, int activeLased, int maxChannels) =>
        (facAutoPaint ? "FAC AUTO " : "LASER ") + Mathf.Max(0, activeLased) + "/" + Mathf.Max(1, maxChannels);
}
