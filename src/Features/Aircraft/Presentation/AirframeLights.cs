using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>
/// The donor's own exterior lamps on a rebuilt airframe. As they come, their lenses are painted on a skin nobody sees any more, and
/// glare and light sit where the donor has its wingtips and nose leg. The lamp glass modelled into the skin goes on and off with them.
/// Template time only: the spawned copies inherit the result.
/// </summary>
internal static class AirframeLights
{
    private static readonly Dictionary<string, Material> made = new Dictionary<string, Material>(StringComparer.Ordinal);
    private static Material clearLens;
    private static Mesh lens;

    // What the game's own lenses wear with the lamp off.
    internal static Material RedLens => AirframeInternals.Stock("light_red_off");
    internal static Material GreenLens => AirframeInternals.Stock("light_green_off");
    internal static Material ClearLens => clearLens != null ? clearLens : (clearLens = Variant(RedLens, "_clear", m => m.SetColor(ShaderIds.BaseColor, new Color(.6f, .6f, .58f))));

    /// <summary>
    /// Positions are metres on the aircraft with the gear down, on the skin. The lamps hang from what the nodes NavLight_Port, _Stbd and
    /// _Tail hang from, the landing light from <paramref name="on"/> or, without it, from the steered leg.
    /// Call it once no refit moves art or replaces materials any more.
    /// </summary>
    /// <param name="strips">Another mesh of lamp glass, one that wears no skin.</param>
    /// <returns>The landing light and its glare, for a rig that hides them while the leg folds.</returns>
    internal static GameObject Refit(Aircraft aircraft, Dictionary<string, Transform> nodes, Vector3 port, Vector3 tail, Vector3 landing,
        Transform on = null, string strips = null)
    {
        NavLights manager = aircraft.GetComponentInChildren<NavLights>(true);
        NavLights.NavLight[] donor = manager != null ? manager.navLights : Array.Empty<NavLights.NavLight>();
        NavLights.NavLight Lamp(string name) => Array.Find(donor,
            r => r.renderer != null && string.Equals(r.renderer.name, name, StringComparison.OrdinalIgnoreCase));
        NavLights.NavLight red = Lamp("navlight_L"), green = Lamp("navlight_R");
        NavLights.NavLight beam = Array.Find(donor,
            r => Array.Exists(r.objects, o => o != null && o.TryGetComponent(out Light light) && light.range > 100f));
        if (red == null || green == null || beam == null)
        {
            ModLog.WarnOnce("lamps-" + aircraft.name, aircraft.name + ": its donor has other lamps than expected, so they stay as they are.");
            return null;
        }
        foreach (NavLights.NavLight record in donor)
            foreach (GameObject effect in record.objects)
                if (effect != null) effect.SetActive(false);

        Transform root = aircraft.transform;
        GameObject white = Object.Instantiate(red.objects[0], root);
        white.name = "taillight_effects";
        // The CargoJet1's tail lamps are glare only; the VL-49's lamp light is a child of its glare.
        foreach (Light glow in white.GetComponentsInChildren<Light>(true)) glow.enabled = false;
        white.GetComponent<Renderer>().sharedMaterial = AirframeInternals.Stock("lights_runway");
        Material whiteLit = Variant(red.litMaterial, "_white", m =>
        {
            m.SetColor(ShaderIds.BaseColor, Color.white);
            m.SetColor(ShaderIds.EmissionColor, new Color(7.9f, 7.4f, 6.5f));
        });
        var lamps = new List<NavLights.NavLight>
        {
            Navigation(nodes["NavLight_Port"], port, -root.right, red.objects[0], RedLens, red.litMaterial, root),
            Navigation(nodes["NavLight_Stbd"], new Vector3(-port.x, port.y, port.z), root.right, green.objects[0], GreenLens, green.litMaterial, root),
            Navigation(nodes["NavLight_Tail"], tail, -root.forward, white, ClearLens, whiteLit, root),
        };

        LandingGear leg = on != null ? null
            : Array.Find(aircraft.GetComponentsInChildren<LandingGear>(true), g => g.steering && g.gearHinge != null);
        if (on == null) on = leg != null ? leg.gearHinge : root;
        GameObject light = beam.objects[0];
        Hang(light, on, root.TransformPoint(landing), Quaternion.LookRotation(root.forward - root.up * .08f, root.up));
        lamps.Add(new NavLights.NavLight
        {
            objects = new[] { light },
            part = on.GetComponentInParent<UnitPart>(true),
            gear = leg,
            controlState = NavLights.ControlledState.Never,
        });

        foreach (MeshRenderer art in aircraft.GetComponentsInChildren<MeshRenderer>(true))
        {
            Material[] worn = art.sharedMaterials;
            int slot = Array.FindIndex(worn, m => m != null && m.name.Contains("_Lights_Emit"));
            if (slot < 0 || art.name != strips && !Array.Exists(worn, m => m != null && m.name.Contains("_Skin"))) continue;
            lamps.Add(new NavLights.NavLight
            {
                objects = new[] { AirframeLampGlass.Fit(art, slot, Variant(worn[slot], "_off", Darken)) },
                part = art.GetComponentInParent<UnitPart>(true),
                controlState = NavLights.ControlledState.Auto,
            });
        }
        manager.aircraft = aircraft;
        manager.navLights = lamps.ToArray();
        return light;
    }

    private static NavLights.NavLight Navigation(Transform node, Vector3 at, Vector3 facing, GameObject effect, Material unlit, Material lit, Transform root)
    {
        Transform host = node.parent;
        Vector3 seat = root.TransformPoint(at);
        Quaternion outwards = Quaternion.LookRotation(facing, root.up);
        Hang(effect, host, seat + facing * .05f, outwards);
        var glass = new GameObject("BS_Lens_" + node.name) { layer = host.gameObject.layer };
        glass.transform.SetParent(host, false);
        glass.transform.SetPositionAndRotation(seat, outwards);
        glass.transform.localScale = Vector3.one * .03f;
        glass.AddComponent<MeshFilter>().sharedMesh = Lens();
        MeshRenderer renderer = glass.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = unlit;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        return new NavLights.NavLight
        {
            renderer = renderer,
            objects = new[] { effect },
            litMaterial = lit,
            part = host.GetComponentInParent<UnitPart>(true),
            controlState = NavLights.ControlledState.Auto,
        };
    }

    private static void Hang(GameObject effect, Transform on, Vector3 position, Quaternion rotation)
    {
        Vector3 size = effect.transform.localScale;
        effect.transform.SetParent(on, false);
        effect.transform.SetPositionAndRotation(position, rotation);
        effect.transform.localScale = size;
        foreach (Renderer r in effect.GetComponentsInChildren<Renderer>(true)) r.enabled = true;      // hidden with the rest of the donor
        effect.SetActive(false);
    }

    internal static void Darken(Material glass)
    {
        glass.SetTexture(ShaderIds.BaseMap, glass.GetTexture(ShaderIds.EmissionMap));
        glass.SetColor(ShaderIds.BaseColor, new Color(.35f, .35f, .35f));
        glass.SetColor(ShaderIds.EmissionColor, Color.black);
        glass.SetFloat(ShaderIds.Smoothness, .6f);
    }

    internal static void Release(bool keepSharedLenses = false)
    {
        Material keep = keepSharedLenses ? clearLens : null;
        string keepKey = null;
        foreach (KeyValuePair<string, Material> pair in made)
        {
            if (pair.Value == null) continue;
            if (pair.Value == keep) { keepKey = pair.Key; continue; }
            Object.Destroy(pair.Value);
        }
        made.Clear();
        if (keep != null && keepKey != null) made[keepKey] = keep;
        else clearLens = null;

        if (lens != null)
        {
            Object.Destroy(lens);
            lens = null;
        }
    }

    private static Material Variant(Material of, string suffix, Action<Material> change)
    {
        string name = of.name + suffix;
        if (made.TryGetValue(name, out Material known) && known != null) return known;
        var variant = new Material(of) { name = name, hideFlags = HideFlags.DontUnloadUnusedAsset };
        change(variant);
        return made[name] = variant;
    }

    // A low cone, apex on +z.
    internal static Mesh Lens()
    {
        if (lens != null) return lens;
        const int rim = 12;
        var vertices = new Vector3[rim + 1];
        var triangles = new int[rim * 3];
        vertices[0] = new Vector3(0f, 0f, .42f);
        for (int i = 0; i < rim; i++)
        {
            float a = i * Mathf.PI * 2f / rim;
            vertices[i + 1] = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
            triangles[i * 3 + 1] = i + 1;
            triangles[i * 3 + 2] = (i + 1) % rim + 1;
        }
        lens = new Mesh { name = "BS_Lens", vertices = vertices, triangles = triangles, hideFlags = HideFlags.DontUnloadUnusedAsset };
        lens.RecalculateNormals();
        lens.RecalculateBounds();
        lens.UploadMeshData(true);
        return lens;
    }
}

/// <summary>Lamp glass that is one material slot of a skin. A lamp record switches this object like any of its effects, and the glass glows with it.</summary>
internal sealed class AirframeLampGlass : MonoBehaviour
{
    [SerializeField] private Renderer art;
    [SerializeField] private int slot;
    [SerializeField] private Material lit, dark;

    internal static GameObject Fit(Renderer art, int slot, Material dark)
    {
        var lamp = new GameObject("BS_LampGlass");
        lamp.SetActive(false);
        lamp.transform.SetParent(art.transform, false);
        AirframeLampGlass glass = lamp.AddComponent<AirframeLampGlass>();
        glass.art = art;
        glass.slot = slot;
        glass.lit = art.sharedMaterials[slot];
        glass.dark = dark;
        glass.Wear(dark);
        return lamp;
    }

    private void OnEnable() => Wear(lit);

    private void OnDisable() => Wear(dark);

    private void Wear(Material glass)
    {
        if (art == null) return;      // the part went first
        Material[] worn = art.sharedMaterials;
        worn[slot] = glass;
        art.sharedMaterials = worn;
    }
}
