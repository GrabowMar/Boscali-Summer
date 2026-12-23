using System;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Runtime;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Patches;

// The game hangs a fitted tail hook from a node half a metre under the Nightjar's belly: a strut closes the gap.
// Raising the node instead would cost the hook the same reach to the arrestor wires.
[HarmonyPatch(typeof(TailHook), "Start")]
internal static class NightjarHookStrutPatch
{
    private const float Belly = 0f, Width = .12f; // belly height in airframe space, a little inside the skin

    [HarmonyPostfix]
    private static void Postfix(TailHook __instance)
    {
        try
        {
            Aircraft aircraft = __instance.aircraft;
            if (GameManager.IsHeadless || aircraft == null || aircraft.definition.jsonKey != NightjarTemplate.Key || __instance.hinge == null) return;
            Transform root = aircraft.transform;
            Vector3 foot = root.InverseTransformPoint(__instance.hinge.position);
            float height = Belly - foot.y;
            MeshRenderer look = __instance.GetComponentInChildren<MeshRenderer>(true);
            if (height < .05f || look == null) return;
            GameObject strut = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Object.Destroy(strut.GetComponent<Collider>());
            strut.name = "BS_Nightjar_HookStrut";
            strut.layer = __instance.gameObject.layer;
            strut.GetComponent<MeshRenderer>().sharedMaterial = look.sharedMaterial;
            strut.transform.SetPositionAndRotation(root.TransformPoint(foot + Vector3.up * (height * .5f)), root.rotation);
            strut.transform.localScale = new Vector3(Width, height * .5f, Width); // the built-in cylinder is 2 m tall
            strut.transform.SetParent(__instance.transform, true);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(NightjarHookStrutPatch), e);
        }
    }
}
