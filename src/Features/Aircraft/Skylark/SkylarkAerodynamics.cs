using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;

namespace BoscaliSummer.Features.Skylark
{
    internal sealed class SkylarkAerodynamics : MonoBehaviour
    {
        [SerializeField] private AeroPart[] parts;
        [SerializeField] private Collider[] skins;
        [SerializeField] private AeroPart[] skinOwners;

        internal static void Configure(Aircraft aircraft, Dictionary<string, Transform> nodes)
        {
            var component = aircraft.gameObject.AddComponent<SkylarkAerodynamics>();
            component.parts = aircraft.GetComponentsInChildren<AeroPart>(true);
            component.skins = aircraft.GetComponentsInChildren<SkylarkHitbox>(true).Select(h => h.GetComponent<Collider>()).ToArray();
            component.skinOwners = component.skins.Select(c => c.GetComponent<SkylarkHitbox>().Owner).ToArray();
            foreach (AeroPart part in component.parts)
            {
                if (part.name == "rudder" || part.name == "elevator_L" || part.name == "aileron_L" || part.name == "aileron_R" || part.name == "vstab1" || part.name == "vstab2") continue;
                Transform lift = new GameObject(part.name + "_SkylarkLift").transform;
                lift.SetParent(part.transform, false);
                lift.SetPositionAndRotation(part.transform.position, aircraft.transform.rotation);
                part.liftNormal = lift;
                part.airflowChanneling = 0f;
                if (part.name == "cockpit_R") part.SetWingArea(0f);
            }
            foreach (string side in new[] { "L", "R" })
            {
                float sign = side == "L" ? -1f : 1f;
                Surface("Wing_" + side, 2.1878808f, new Vector3(sign * 1.58968f, .27f, -.49087f));
                Surface("Flap_" + side, .1092f, new Vector3(sign * 1.095f, .27f, -1.35164f));
                Surface("Elevon_" + side, .4396f, new Vector3(sign * 2.115f, .27f, -1.53932f));
                Surface("Sidepod_" + side, 1.3502f, new Vector3(sign * 1.95497f, -.332f, -1.22615f));
                // Box-wing vertical tip endplates act as stabilizing vertical fins (measured YZ area 0.62 m^2 at Scale 1.15),
                // improving directional stability and reducing wingtip vortex drag rather than acting as horizontal surfaces.
                AeroPart endplate = nodes["Endplate_" + side].GetComponentInParent<AeroPart>(true);
                endplate.SetWingArea(.47f * SkylarkTemplate.Scale * SkylarkTemplate.Scale);
                endplate.LiftNormal.position = aircraft.transform.TransformPoint(new Vector3(sign * 3.41f, -.02f, -1.53f) * SkylarkTemplate.Scale);
                endplate.LiftNormal.rotation = Quaternion.LookRotation(aircraft.transform.forward, aircraft.transform.right);
            }
            void Surface(string name, float area, Vector3 center)
            {
                AeroPart part = nodes[name].GetComponentInParent<AeroPart>(true);
                part.SetWingArea(area * SkylarkTemplate.Scale * SkylarkTemplate.Scale);
                part.LiftNormal.position = aircraft.transform.TransformPoint(center * SkylarkTemplate.Scale);
            }
        }

        internal void Prepare(AeroPart part)
        {
            Vector3 center = part.rb.transform.TransformPoint(part.rb.centerOfMass);
            part.centerOfLift = part.LiftNormal.InverseTransformDirection(part.LiftNormal.position - center);

            Bounds bounds = new Bounds(part.transform.position, Vector3.one * .02f);
            for (int i = 0; i < skins.Length; i++)
                if (skinOwners[i] == part && skins[i] != null && skins[i].enabled) bounds.Encapsulate(skins[i].bounds);
            part.collisionSize = Vector3.Max(bounds.extents, Vector3.one * .01f);
        }
    }

    [HarmonyPatch]
    internal static class SkylarkAeroInitializePatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(AeroPart), "AeroPart_OnInitialize");
        private static bool Prepare() => TargetMethod() != null;

        private static void Prefix(AeroPart __instance)
        {
            try
            {
                if (__instance != null && __instance.parentUnit != null && __instance.parentUnit.definition != null
                    && __instance.parentUnit.definition.jsonKey == SkylarkTemplate.Key
                    && __instance.parentUnit.TryGetComponent(out SkylarkAerodynamics aero))
                    aero.Prepare(__instance);
            }
            catch (Exception error) { PatchGuard.Report(nameof(SkylarkAeroInitializePatch), error); }
        }
    }
}
