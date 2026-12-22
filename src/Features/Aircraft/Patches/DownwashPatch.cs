using HarmonyLib;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Patches;

// The dust and spray under a low aircraft are cast from its nozzles. The game goes on asking the nozzle of an engine that was torn
// off and deleted: an error every half second, and no dust from the engines that are left.
[HarmonyPatch(typeof(Downwash.DownwashSource), nameof(Downwash.DownwashSource.GetSurfaceContact))]
internal static class LostNozzleDownwashPatch
{
    private static bool Prefix(Transform ___castTransform, out Vector3 contactPoint, out Vector3 contactNormal, out bool hitWater, out bool hitGround, out float opacity)
    {
        contactPoint = contactNormal = default;
        hitWater = hitGround = false;
        opacity = 0f;
        return ___castTransform != null;
    }
}
