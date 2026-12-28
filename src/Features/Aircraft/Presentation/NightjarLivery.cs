using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Presentation;

// Two sets of the painted materials, one renderer list. The hull is plain URP Lit, not the game's aircraft skin, so the
// swapper exchanges shared materials. The tints are equal in both sets: battle damage darkens by them.
internal sealed class NightjarLiverySwapper : AirframeLiverySwapper<NightjarSkinKind>
{
    [SerializeField] private Renderer[] painted;
    [SerializeField] private int[] slots;
    [SerializeField] private Material[] bdf, pala;
    [SerializeField] private NightjarCloakSkin cloak;

    // Called once on the template, after the cockpit has made its own copy of the nose the pilot sees through the windows.
    internal static void Install(Aircraft aircraft, NightjarVisualAssets assets)
    {
        if (assets == null || assets.BdfSkin == null || assets.BdfSkin.Length == 0) return;
        var renderers = new List<Renderer>();
        var kinds = new List<int>();
        foreach (Renderer renderer in aircraft.GetComponentsInChildren<Renderer>(true))
        {
            int slot = Array.IndexOf(assets.BdfSkin, renderer.sharedMaterial);
            if (slot < 0) continue;
            renderers.Add(renderer);
            kinds.Add(slot);
        }
        var swapper = aircraft.gameObject.AddComponent<NightjarLiverySwapper>();
        swapper.painted = renderers.ToArray();
        swapper.slots = kinds.ToArray();
        swapper.bdf = assets.BdfSkin;
        swapper.pala = assets.PalaSkin;
        swapper.cloak = aircraft.GetComponent<NightjarCloakSkin>();
    }

    protected override NightjarSkinKind ResolveKind(string factionName, string liveryName) => NightjarSkins.Resolve(factionName, liveryName);

    protected override Texture2D ResolveTexture(NightjarSkinKind kind) => null;

    protected override void OnFallbackPaint(NightjarSkinKind kind)
    {
        Material[] set = kind == NightjarSkinKind.Pala ? pala : bdf;
        if (painted == null || slots == null || set == null) return;
        for (int i = 0; i < painted.Length && i < slots.Length; i++)
        {
            if (painted[i] == null || slots[i] >= set.Length || set[slots[i]] == null) continue;
            NightjarCloakSkin.Paint(cloak, painted[i], set[slots[i]]);
        }
    }
}

// The two red anti-collision lights on spine and belly. Dark while the camouflage works or the engines are off.
internal sealed class NightjarBeacons : MonoBehaviour
{
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Renderer[] lenses;
    [SerializeField] private Light[] glows;
    [SerializeField] private UnitPart[] parts;
    [SerializeField] private Material dark, lit;
    [SerializeField] private NightjarCloakSkin cloak;
    private bool shown;

    internal static void Install(Aircraft aircraft, List<(MeshRenderer Lens, Vector3 Center)> found, Material lit)
    {
        if (found.Count == 0 || lit == null) return;
        global::Cockpit cockpit = aircraft.GetComponentInChildren<global::Cockpit>(true);
        int mask = cockpit != null && cockpit.tacScreenRender != null ? ~(1 << cockpit.tacScreenRender.gameObject.layer) : ~0;
        var beacons = aircraft.gameObject.AddComponent<NightjarBeacons>();
        beacons.aircraft = aircraft;
        beacons.lit = lit;
        beacons.dark = found[0].Lens.sharedMaterial;
        beacons.lenses = new Renderer[found.Count];
        beacons.glows = new Light[found.Count];
        beacons.parts = new UnitPart[found.Count];
        for (int i = 0; i < found.Count; i++)
        {
            MeshRenderer lens = found[i].Lens;
            var point = new GameObject("Nightjar beacon glow") { layer = lens.gameObject.layer };
            point.transform.SetParent(lens.transform, false);
            float away = found[i].Center.y > 0.1f ? 0.12f : -0.12f;
            point.transform.position = aircraft.transform.TransformPoint(found[i].Center + new Vector3(0f, away, 0f));
            Light light = point.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(1f, .14f, .08f);
            light.intensity = 1.65f;
            light.range = 4.2f;
            light.cullingMask = mask;
            light.shadows = LightShadows.None;
            light.enabled = false;
            beacons.lenses[i] = lens;
            beacons.glows[i] = light;
            beacons.parts[i] = lens.GetComponentInParent<UnitPart>(true);
        }
    }

    internal void Bind(NightjarCloakSkin skin) => cloak = skin;

    private void LateUpdate()
    {
        if (aircraft == null || lenses == null) return;
        bool hidden = cloak != null && (cloak.IsEngaged || cloak.CloakProgress > 0f);
        bool on = !hidden && !aircraft.disabled && aircraft.Ignition && NightjarSkins.BeaconLit(Time.time);
        if (on != shown) Show(on);
    }

    private void OnDisable()
    {
        if (shown) Show(false);
    }

    private void Show(bool on)
    {
        shown = on;
        for (int i = 0; i < lenses.Length; i++)
        {
            bool light = on && (parts[i] == null || !parts[i].IsDetached());
            if (lenses[i] != null) NightjarCloakSkin.Paint(cloak, lenses[i], light ? lit : dark);
            if (glows[i] != null) glows[i].enabled = light;
        }
    }
}
