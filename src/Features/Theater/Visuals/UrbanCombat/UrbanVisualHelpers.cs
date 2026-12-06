using System;
using UnityEngine;
using BoscaliSummer.Features.Theater.Runtime.UrbanCombat;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Theater.Visuals.UrbanCombat;

internal static class GarrisonVisual
{
    public static void Apply(Building building)
    {
        if (building == null) return;
        if (building.NetworkUniqueName?.StartsWith(RooftopPlacement.NamePrefix, StringComparison.Ordinal) == true)
        {
            Transform dugout = building.transform.Find("dugout");
            if (dugout != null) dugout.gameObject.SetActive(false);
            for (int i = 0; i < building.transform.childCount; i++)
            {
                Transform child = building.transform.GetChild(i);
                if (child.name.StartsWith("GrassBlocker_Proxy", StringComparison.Ordinal))
                    child.gameObject.SetActive(false);
            }
            OccupiedBuildingMarking.Apply(building.gameObject, building.NetworkHQ);
            return;
        }
        Renderer[] renderers = building.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer renderer = renderers[i];
            if (renderer != null) renderer.enabled = false;
        }

        if (!building.gameObject.name.StartsWith("BoscaliSummer.GarrisonLogic:", StringComparison.Ordinal))
            building.gameObject.name = "BoscaliSummer.GarrisonLogic:" + building.gameObject.name;
    }
}

internal static class WarzoneDressingMath
{
    public const int MaxClusters = 48;
    public const float MinRadius = 8f;
    public const float MaxRadius = 20f;
    public const int VariantBarricade = 0;
    public const int VariantChicane = 1;
    public const int VariantBurntCar = 2;
    public const int VariantHedgehogs = 3;
    public const int VariantRubble = 4;
    public const int VariantRoadblock = 5;
    public const int VariantCount = 6;

    public static int ClustersFor(int tier) => 1 + Math.Clamp(tier, 0, 2);

    public static void ClusterLayout(string identity, out float angle, out float radius, out int variant) =>
        ClusterLayout(identity, 0, out angle, out radius, out variant);

    public static void ClusterLayout(string identity, int index, out float angle, out float radius, out int variant)
    {
        uint h = Deterministic.HashString(identity ?? string.Empty);
        if (index != 0)
            h = Deterministic.Hash((int)h, index, 31);
        angle = Deterministic.UnitFloat(h) * (float)(Math.PI * 2.0);
        radius = MinRadius + Deterministic.UnitFloat(Deterministic.Hash((int)h, 7, 0)) * (MaxRadius - MinRadius);
        variant = (int)(Deterministic.UnitFloat(Deterministic.Hash((int)h, 13, 0)) * VariantCount) % VariantCount;
    }

    public static void RotateXZ(float lx, float lz, float cos, float sin, out float wx, out float wz)
    {
        wx = lx * cos - lz * sin;
        wz = lx * sin + lz * cos;
    }
}
