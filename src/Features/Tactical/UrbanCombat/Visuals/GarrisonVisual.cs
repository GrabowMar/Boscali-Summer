using System;
using UnityEngine;
using BoscaliSummer.Features.UrbanCombat.Runtime;

namespace BoscaliSummer.Features.UrbanCombat.Visuals
{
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
}
