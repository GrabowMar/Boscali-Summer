using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Skylark
{
    internal static class SkylarkLights
    {
        private static Mesh lensMesh;

        internal static Material WhiteLit { get; private set; }

        internal static void Refit(Aircraft aircraft, Dictionary<string, Transform> nodes)
        {
            NavLights manager = aircraft.GetComponentInChildren<NavLights>(true);
            if (manager == null) throw new InvalidOperationException("Skylark requires native NavLights.");
            NavLights.NavLight[] original = manager.navLights;
            NavLights.NavLight left = Find(original, "navlight_L"), right = Find(original, "navlight_R");
            NavLights.NavLight landing = Find(original, "gearLight");
            WhiteLit = landing.litMaterial;
            foreach (NavLights.NavLight record in original)
                foreach (GameObject effect in record.objects)
                    if (effect != null) effect.SetActive(false);

            var records = new NavLights.NavLight[4];
            records[0] = Bind(manager, aircraft, nodes["NavLight_L"], left, "L", new Color(1f, .04f, .015f), null);
            records[1] = Bind(manager, aircraft, nodes["NavLight_R"], right, "R", new Color(.02f, 1f, .10f), null);
            records[2] = Bind(manager, aircraft, nodes["NavLight_Tail"], landing, "Tail", new Color(1f, .94f, .83f), null, false);

            LandingGear gear = aircraft.GetComponentsInChildren<LandingGear>(true)
                .First(g => g.steering);
            Transform lamp = new GameObject("SkylarkLandingLightAnchor").transform;
            if (nodes.TryGetValue("LandingLight_Steer", out Transform steerLamp))
            {
                lamp.SetParent(steerLamp, false);
                lamp.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            }
            else
            {
                lamp.SetParent(nodes["Gear_F"], false);
                lamp.SetPositionAndRotation(nodes["Wheel_F"].position + aircraft.transform.up * .29f
                    + aircraft.transform.forward * .08f, aircraft.transform.rotation);
            }
            records[3] = Bind(manager, aircraft, lamp, landing, "Landing", Color.white, gear);
            manager.aircraft = aircraft;
            manager.navLights = records;
            Renderer[] strobes = new[] { "Strobe_Top", "Strobe_Bottom" }.Where(nodes.ContainsKey).Select(n => nodes[n].GetComponent<Renderer>()).Where(r => r != null).ToArray();
            if (strobes.Length > 0)
            {
                SkylarkStrobe strobe = aircraft.gameObject.AddComponent<SkylarkStrobe>();
                strobe.strobes = strobes;
                strobe.strobeParts = strobes.Select(r => r.GetComponentInParent<UnitPart>(true)).ToArray();
                strobe.lit = left.litMaterial;
                strobe.dark = SkylarkMaterials.Skin;
                strobe.navLenses = new[] { records[0].renderer, records[1].renderer, records[2].renderer };
                strobe.navLitMaterials = new[] { left.litMaterial, right.litMaterial, landing.litMaterial };
                strobe.navParts = new[] { records[0].part, records[1].part, records[2].part };
                strobe.glows = strobes.Select(r =>
                {
                    var point = new GameObject("SkylarkStrobeGlow");
                    point.transform.SetParent(r.transform, false);
                    Light light = point.AddComponent<Light>();
                    light.type = LightType.Point;
                    light.color = new Color(1f, .08f, .04f);
                    light.intensity = 1.6f;
                    light.range = 3f * SkylarkTemplate.Scale;
                    light.shadows = LightShadows.None;
                    light.enabled = false;
                    return light;
                }).ToArray();
            }
        }

        private static NavLights.NavLight Find(NavLights.NavLight[] records, string name)
        {
            foreach (NavLights.NavLight record in records)
            {
                Renderer renderer = record.renderer;
                if (renderer != null && renderer.name == name) return record;
            }
            throw new InvalidOperationException("Native light donor is absent: " + name);
        }

        private static NavLights.NavLight Bind(NavLights manager, Aircraft aircraft, Transform anchor,
            NavLights.NavLight donor, string suffix, Color color, LandingGear gear, bool reuseEffects = true)
        {
            var go = new GameObject("SkylarkLamp_" + suffix);
            go.layer = anchor.gameObject.layer;
            go.transform.SetParent(anchor, false);
            go.transform.rotation = gear == null
                ? Quaternion.LookRotation(aircraft.transform.up, aircraft.transform.forward)
                : Quaternion.LookRotation(aircraft.transform.forward - aircraft.transform.up * .08f, aircraft.transform.up);
            go.transform.localScale = Vector3.one * (gear == null ? .019f : .035f);
            go.AddComponent<MeshFilter>().sharedMesh = Lens();
            MeshRenderer lens = go.AddComponent<MeshRenderer>();
            lens.sharedMaterial = donor.renderer.sharedMaterial;
            lens.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lens.receiveShadows = false;
            var effects = new List<GameObject>();
            if (reuseEffects)
            {
                foreach (GameObject effect in donor.objects)
                {
                    if (effect == null) continue;
                    effect.transform.SetParent(anchor, false);
                    effect.transform.localPosition = Vector3.zero;
                    effect.transform.rotation = aircraft.transform.rotation;

                    foreach (Renderer renderer in effect.GetComponentsInChildren<Renderer>(true)) renderer.enabled = true;
                    foreach (Light light in effect.GetComponentsInChildren<Light>(true))
                    {
                        light.shadows = LightShadows.None;
                        light.range = Mathf.Min(light.range, gear == null ? 3f : 70f);
                    }
                    effects.Add(effect);
                }
            }
            if (gear == null)
            {
                var point = new GameObject("SkylarkNavGlow_" + suffix);
                point.transform.SetParent(anchor, false);
                Light light = point.AddComponent<Light>();
                light.type = LightType.Point;
                light.color = color;
                light.intensity = .45f;
                light.range = 1.5f;
                light.shadows = LightShadows.None;
                effects.Add(point);
            }
            foreach (GameObject effect in effects) effect.SetActive(false);
            var result = new NavLights.NavLight
            {
                renderer = lens,
                objects = effects.ToArray(),
                litMaterial = donor.litMaterial,
                part = anchor.GetComponentInParent<UnitPart>(true),
                gear = gear,
                controlState = gear == null ? NavLights.ControlledState.Auto : NavLights.ControlledState.Never,
            };
            SkylarkLampMaterial cleanup = go.AddComponent<SkylarkLampMaterial>();
            cleanup.manager = manager;
            cleanup.lens = lens;
            return result;
        }

        private static Mesh Lens()
        {
            if (lensMesh != null) return lensMesh;
            const int count = 12;
            var vertices = new Vector3[count + 1];
            var triangles = new int[count * 3];
            vertices[0] = new Vector3(0, 0, .42f);
            for (int i = 0; i < count; i++)
            {
                float angle = i * Mathf.PI * 2 / count;
                vertices[i + 1] = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0);
                triangles[i * 3] = 0;
                triangles[i * 3 + 1] = i + 1;
                triangles[i * 3 + 2] = (i + 1) % count + 1;
            }
            lensMesh = new Mesh { name = "SkylarkLightLens", vertices = vertices, triangles = triangles };
            lensMesh.RecalculateNormals();
            lensMesh.RecalculateBounds();
            return lensMesh;
        }
    }

    internal sealed class SkylarkStrobe : MonoBehaviour
    {
        private const float Period = 1.2f, Flash = .06f, Gap = .1f;
        [SerializeField] internal Renderer[] strobes;
        [SerializeField] internal UnitPart[] strobeParts;
        [SerializeField] internal Light[] glows;
        [SerializeField] internal Material lit, dark;
        [SerializeField] internal Renderer[] navLenses;
        [SerializeField] internal Material[] navLitMaterials;
        [SerializeField] internal UnitPart[] navParts;
        private Aircraft aircraft;
        private bool[] shown;

        internal int Flashes { get; private set; }
        internal float LastFlash { get; private set; } = -100f;

        private void Awake()
        {
            aircraft = GetComponent<Aircraft>();
            shown = new bool[strobes != null ? strobes.Length : 0];
        }

        private bool AnyNavLit()
        {
            if (navLenses == null || navLitMaterials == null) return false;
            for (int i = 0; i < navLenses.Length && i < navLitMaterials.Length; i++)
            {
                if (navLenses[i] == null) continue;
                if (navParts != null && i < navParts.Length && navParts[i] != null && navParts[i].IsDetached()) continue;
                if (navLenses[i].sharedMaterial == navLitMaterials[i]) return true;
            }
            return false;
        }

        private void LateUpdate()
        {
            if (strobes == null || shown == null) return;
            float t = Time.time % Period;
            bool pulse = !aircraft.disabled && AnyNavLit() && (t < Flash || t > Flash + Gap && t < 2f * Flash + Gap);
            bool counted = false;
            for (int i = 0; i < strobes.Length; i++)
            {
                bool attached = strobeParts == null || i >= strobeParts.Length || strobeParts[i] == null || !strobeParts[i].IsDetached();
                bool on = pulse && attached;
                if (on == shown[i]) continue;
                shown[i] = on;
                if (on && !counted) { counted = true; Flashes++; LastFlash = Time.time; }
                if (strobes[i] != null) strobes[i].sharedMaterial = on ? lit : dark;
                if (glows != null && i < glows.Length && glows[i] != null) glows[i].enabled = on;
            }
        }
    }

    [DefaultExecutionOrder(100)]
    internal sealed class SkylarkLampMaterial : MonoBehaviour
    {
        [SerializeField] internal NavLights manager;
        [SerializeField] internal Renderer lens;
        private Material owned;
        private void Awake()
        {
            foreach (NavLights.NavLight record in manager.navLights)
                if (record.renderer == lens)
                    owned = record.baseMaterial;
        }
        private void OnDestroy() { if (owned != null) Object.Destroy(owned); }
    }
}
