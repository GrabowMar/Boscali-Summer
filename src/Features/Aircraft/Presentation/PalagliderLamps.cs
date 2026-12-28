using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects;

namespace BoscaliSummer.Features.Airframes.Presentation;

// What a paramotor carries at night: a red and a green lamp on the hoop, a strobe on top of it and a small red light at the back of the
// helmet. They hang on the game's own NavLights, so its key, its mission rules and other players' machines switch them.
internal sealed class PalagliderLamps : MonoBehaviour
{
    private const float Period = 1.3f, Flash = .06f, Gap = .12f; // s: two short flashes, then dark

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Renderer sign; // the port lamp says whether the lights are on
    [SerializeField] private Material signLit, strobeOff, strobeLit, headOff, headLit;
    [SerializeField] private Renderer strobe, head;
    [SerializeField] private Light flash;
    private PalagliderRig rig;

    internal static void Install(Aircraft aircraft, PalagliderVisuals.Model model)
    {
        NavLights manager = aircraft.GetComponentInChildren<NavLights>(true);
        NavLights.NavLight[] donor = manager != null ? manager.navLights : null;
        NavLights.NavLight Lamp(string name) => donor == null ? null : Array.Find(donor, r => r.renderer != null && string.Equals(r.renderer.name, name, StringComparison.OrdinalIgnoreCase));
        NavLights.NavLight red = Lamp("navlight_L"), green = Lamp("navlight_R");
        if (red == null || green == null)
        {
            ModLog.WarnOnce("Palaglider.Lamps", "its donor has no lamps by the known names; it flies without lights");
            return;
        }
        foreach (NavLights.NavLight record in donor)
            foreach (GameObject effect in record.objects)
                if (effect != null) effect.SetActive(false);

        PalagliderLamps lamps = aircraft.gameObject.AddComponent<PalagliderLamps>();
        lamps.aircraft = aircraft;
        UnitPart part = aircraft.GetComponent<UnitPart>();
        NavLights.NavLight port = Navigation(aircraft.transform, model.Points["lamp_l"], Vector3.left, AirframeLights.RedLens, red.litMaterial, new Color(1f, .10f, .06f), part);
        NavLights.NavLight starboard = Navigation(aircraft.transform, model.Points["lamp_r"], Vector3.right, AirframeLights.GreenLens, green.litMaterial, new Color(.10f, 1f, .35f), part);
        manager.aircraft = aircraft;
        manager.navLights = new[] { port, starboard };
        manager.enabled = true;

        lamps.sign = port.renderer;
        lamps.signLit = lamps.headLit = red.litMaterial;
        lamps.headOff = AirframeLights.RedLens;
        lamps.strobeOff = AirframeLights.ClearLens;
        lamps.strobeLit = PalagliderVisuals.Glowing(red.litMaterial, "Palaglider_strobe", new Color(9f, 9f, 9.5f));
        lamps.strobe = Lens(aircraft.transform, "Palaglider_strobe", model.Points["lamp_top"], Vector3.up, .0185f, .031f, lamps.strobeOff);
        lamps.flash = Glow(lamps.strobe.transform.parent, "Palaglider_strobe_light", model.Points["lamp_top"] + Vector3.up * .06f, Color.white, 2.2f, 7f);
        lamps.flash.enabled = false;
        lamps.head = Lens(model.Nodes["helmet"], "Palaglider_helmet_lamp", model.Points["lamp_head"], new Vector3(0f, .33f, -.94f), .0098f, .0175f, lamps.headOff);
    }

    private static NavLights.NavLight Navigation(Transform root, Vector3 at, Vector3 facing, Material unlit, Material lit, Color light, UnitPart part)
    {
        Renderer lens = Lens(root, facing.x < 0f ? "Palaglider_lamp_l" : "Palaglider_lamp_r", at, facing, .0125f, .0205f, unlit);
        return new NavLights.NavLight
        {
            renderer = lens,
            objects = new[] { Glow(root, lens.name + "_light", at + facing * .05f, light, .7f, 2.5f).gameObject },
            litMaterial = lit,
            part = part,
            controlState = NavLights.ControlledState.Auto,
        };
    }

    private static Light Glow(Transform parent, string name, Vector3 at, Color colour, float strength, float range)
    {
        Light light = PalagliderVisuals.Child(name, parent, at).gameObject.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = colour;
        light.intensity = strength;
        light.range = range;
        light.shadows = LightShadows.None;
        return light;
    }

    // A dome that fits over the modelled one, a hair larger.
    private static Renderer Lens(Transform parent, string name, Vector3 at, Vector3 facing, float radius, float height, Material unlit)
    {
        const int Round = 14, Rings = 4;
        var corners = new Vector3[Round * Rings + 1];
        var normals = new Vector3[corners.Length];
        var triangles = new List<int>();
        Quaternion turn = Quaternion.FromToRotation(Vector3.up, facing);
        for (int r = 0; r < Rings; r++)
            for (int i = 0; i < Round; i++)
            {
                float a = i * 2f * Mathf.PI / Round, b = r * .5f * Mathf.PI / Rings;
                var way = new Vector3(Mathf.Cos(a) * Mathf.Cos(b), Mathf.Sin(b), Mathf.Sin(a) * Mathf.Cos(b));
                corners[r * Round + i] = turn * new Vector3(way.x * radius, height * (.30f + .70f * way.y), way.z * radius);
                normals[r * Round + i] = turn * way;
                int next = r * Round + (i + 1) % Round, here = r * Round + i, top = Round * Rings;
                if (r == Rings - 1) triangles.AddRange(new[] { here, top, next });
                else triangles.AddRange(new[] { here, here + Round, next, next, here + Round, next + Round });
            }
        corners[Round * Rings] = turn * new Vector3(0f, height, 0f);
        normals[Round * Rings] = facing;
        var mesh = new Mesh { name = name, vertices = corners, normals = normals, triangles = triangles.ToArray() };
        PalagliderVisuals.Keep(mesh);
        MeshRenderer lens = PalagliderVisuals.Show(mesh, parent, unlit, false);
        lens.transform.localPosition = at;
        lens.shadowCastingMode = ShadowCastingMode.Off;
        return lens;
    }

    private void Awake() => rig = GetComponent<PalagliderRig>();

    private void LateUpdate()
    {
        bool lit = sign != null && !aircraft.disabled && sign.sharedMaterial == signLit;
        float t = Time.time % Period;
        bool now = lit && (t < Flash || t > Flash + Gap && t < 2f * Flash + Gap);
        if (flash.enabled != now)
        {
            flash.enabled = now;
            strobe.sharedMaterial = now ? strobeLit : strobeOff;
        }
        Material wanted = lit ? headLit : headOff;
        if (head == null) return;
        if (head.sharedMaterial != wanted) head.sharedMaterial = wanted;
        head.enabled = rig == null || !rig.Inside; // behind the player's own eyes
    }
}
