using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Core.Effects.Immersion;

internal static class NativeMaterialGuard
{
    private static Aircraft cachedAircraft;
    private static Renderer[] cachedRenderers;
    private static float cachedAt;

    internal static Renderer[] GetCachedCockpitRenderers(Aircraft aircraft)
    {
        if (aircraft == null) return null;
        float now = Time.unscaledTime;
        if (ReferenceEquals(cachedAircraft, aircraft) && cachedRenderers != null && now - cachedAt < 0.75f)
            return cachedRenderers;
        cachedAircraft = aircraft;
        cachedRenderers = GameAccess.GetCockpitRenderers(aircraft);
        cachedAt = now;
        return cachedRenderers;
    }

    internal static void ClearCache()
    {
        cachedAircraft = null;
        cachedRenderers = null;
        cachedAt = 0f;
    }

    internal static bool CanBindRenderer(Aircraft aircraft, Renderer renderer)
    {
        if (aircraft == null || renderer == null) return false;
        List<UnitPart> parts = aircraft.partLookup;
        if (parts == null || parts.Count == 0) return false;
        bool hasLivePart = false;
        for (int i = 0; i < parts.Count; i++)
        {
            UnitPart part = parts[i];
            if (part == null) continue;
            hasLivePart = true;
            DamageMaterial damage = part.damageMaterial;
            if (damage == null) continue;
            List<Renderer> controlled = damage.renderers;
            if (controlled == null) return false;
            for (int r = 0; r < controlled.Count; r++)
                if (controlled[r] == renderer) return false;
        }
        return hasLivePart;
    }
}

/// <summary>
/// Swaps one material slot of a cockpit renderer for a tinted copy that keeps following the game's original, and puts the
/// original back; refuses unsuitable materials.
/// </summary>
internal sealed class MaterialSlotClone
{
    private readonly Renderer renderer;
    private readonly Material native;
    private readonly int slot;
    private readonly bool display;
    private readonly List<Material> shared = new List<Material>(8);
    private Material clone;
    private bool synced;
    private float syncedGain;
    private Color syncedColour;

    internal bool Active => renderer != null && clone != null;

    internal static MaterialSlotClone TryBindDisplay(Renderer target, Material source, int materialSlot) =>
        TryBind(target, source, materialSlot, true);

    internal static bool CanBindOpaque(Material source) => source != null && OpaqueColourProperty(source) >= 0;

    internal static MaterialSlotClone TryBindOpaque(Renderer target, Material source, int materialSlot) =>
        TryBind(target, source, materialSlot, false);

    private static MaterialSlotClone TryBind(Renderer target, Material source, int materialSlot, bool display)
    {
        if (target == null || source == null ||
            (display ? DisplayColourProperty(source) : OpaqueColourProperty(source)) < 0) return null;
        var owner = new MaterialSlotClone(target, source, materialSlot, display);
        target.GetSharedMaterials(owner.shared);
        if (materialSlot < 0 || materialSlot >= owner.shared.Count || owner.shared[materialSlot] != source) return null;
        owner.clone = new Material(source)
            { name = display ? "Boscali display glow" : "Boscali damage tint", hideFlags = HideFlags.DontSave };
        owner.shared[materialSlot] = owner.clone;
        target.SetSharedMaterials(owner.shared);
        return owner;
    }

    private MaterialSlotClone(Renderer target, Material source, int materialSlot, bool isDisplay)
    {
        renderer = target;
        native = source;
        slot = materialSlot;
        display = isDisplay;
    }

    internal bool Matches(Renderer target, int materialSlot) => renderer == target && slot == materialSlot;

    internal void Apply(float gain)
    {
        if (clone == null) return;
        if (renderer == null || native == null) { Restore(); return; }
        renderer.GetSharedMaterials(shared);
        if (slot >= shared.Count || shared[slot] != clone) { DestroyClone(); return; }
        bool shaderChanged = clone.shader != native.shader;
        int colourId = display ? DisplayColourProperty(native) : OpaqueColourProperty(native, shaderChanged);
        if (colourId < 0) { Restore(); return; }

        gain = float.IsNaN(gain) || float.IsInfinity(gain) ? 1f :
            Mathf.Clamp(gain, display ? 1f : 0.88f, display ? 1.15f : 1f);
        Color colour = native.GetColor(colourId);

        if (!shaderChanged && synced && gain == syncedGain && colour == syncedColour) return;
        bool needCopy = shaderChanged || !synced;
        synced = true; syncedGain = gain; syncedColour = colour;
        if (shaderChanged) clone.shader = native.shader;
        if (needCopy) clone.CopyPropertiesFromMaterial(native);
        clone.SetColor(colourId, new Color(colour.r * gain, colour.g * gain, colour.b * gain, colour.a));
    }

    internal void Restore()
    {
        if (clone == null) return;
        if (renderer != null)
        {
            renderer.GetSharedMaterials(shared);
            if (slot < shared.Count && shared[slot] == clone)
            {
                shared[slot] = native;
                renderer.SetSharedMaterials(shared);
            }
        }
        DestroyClone();
    }

    private void DestroyClone()
    {
        if (clone != null) Object.Destroy(clone);
        clone = null;
        shared.Clear();
    }

    private static int DisplayColourProperty(Material source)
    {
        if (HasNativeMaterialWriter(source)) return -1;
        bool emissionDisplay = IsDisplayTexture(source, ShaderIds.EmissionMap);
        if (emissionDisplay && source.HasProperty(ShaderIds.EmissionColor)) return ShaderIds.EmissionColor;
        bool baseDisplay = IsDisplayTexture(source, ShaderIds.BaseMap);
        bool mainDisplay = IsDisplayTexture(source, ShaderIds.MainTex);
        if (baseDisplay && source.HasProperty(ShaderIds.BaseColor)) return ShaderIds.BaseColor;
        if (mainDisplay && source.HasProperty(ShaderIds.Color)) return ShaderIds.Color;
        if ((baseDisplay || mainDisplay) && source.HasProperty(ShaderIds.BaseColor)) return ShaderIds.BaseColor;
        if ((baseDisplay || mainDisplay) && source.HasProperty(ShaderIds.Color)) return ShaderIds.Color;
        return -1;
    }

    private static bool IsDisplayTexture(Material source, int property) =>
        source.HasProperty(property) && source.GetTexture(property) is RenderTexture;

    private static int OpaqueColourProperty(Material source, bool validateTag = true)
    {
        if (HasNativeMaterialWriter(source)) return -1;

        if (source.renderQueue >= 2500 || (validateTag && source.GetTag("RenderType", false) != "Opaque") ||
            source.IsKeywordEnabled("_EMISSION") ||
            IsDisplayTexture(source, ShaderIds.MainTex) || IsDisplayTexture(source, ShaderIds.BaseMap) ||
            IsDisplayTexture(source, ShaderIds.EmissionMap)) return -1;
        if (source.HasProperty(ShaderIds.EmissionColor))
        {
            Color emission = source.GetColor(ShaderIds.EmissionColor);
            if (Mathf.Max(emission.r, Mathf.Max(emission.g, emission.b)) > 0.01f) return -1;
        }
        int colour = source.HasProperty(ShaderIds.BaseColor) ? ShaderIds.BaseColor : source.HasProperty(ShaderIds.Color) ? ShaderIds.Color : -1;
        return colour >= 0 && source.GetColor(colour).a >= 0.99f ? colour : -1;
    }

    private static bool HasNativeMaterialWriter(Material source) =>
        source.HasProperty(ShaderIds.HitPoints) || source.HasProperty(ShaderIds.Livery);
}

/// <summary>Brightens the cockpit's display screens slightly at dusk and night, in the cockpit view only.</summary>
internal sealed class MfdGlow
{
    private const int MaxPanels = 8;
    private readonly List<MaterialSlotClone> panels = new List<MaterialSlotClone>(MaxPanels);
    private readonly List<Material> materials = new List<Material>(8);
    private Aircraft bound;
    private int bindAttempts;
    private float nextBind;
    public int PanelCount => panels.Count;
    public float Boost { get; private set; } = 1f;

    public void Tick(Aircraft aircraft, bool cockpitView, float ambient01, bool enabled,
        float overcastGloom01 = 0f, float cloudDensity01 = 0f)
    {
        if (!enabled || !cockpitView || aircraft == null) { Release(); return; }
        if (aircraft != bound) Bind(aircraft);
        else if (bindAttempts > 0 && Time.unscaledTime >= nextBind) BindSlots(aircraft);
        Boost = panels.Count > 0 ? CockpitAtmosphereMath.MfdGlowBoost(ambient01, overcastGloom01, cloudDensity01) : 1f;
        for (int i = panels.Count - 1; i >= 0; i--)
        {
            panels[i].Apply(Boost);
            if (!panels[i].Active) panels.RemoveAt(i);
        }
        if (panels.Count == 0) Boost = 1f;
    }

    public void Release()
    {
        for (int i = 0; i < panels.Count; i++) panels[i].Restore();
        panels.Clear();
        materials.Clear();
        NativeMaterialGuard.ClearCache();
        bound = null;
        bindAttempts = 0;
        nextBind = 0f;
        Boost = 1f;
    }

    private void Bind(Aircraft aircraft)
    {
        Release();
        bound = aircraft;
        bindAttempts = 3;
        BindSlots(aircraft);
    }

    private void BindSlots(Aircraft aircraft)
    {
        bindAttempts--;
        nextBind = Time.unscaledTime + 1f;
        Renderer[] cockpit = NativeMaterialGuard.GetCachedCockpitRenderers(aircraft);
        if (cockpit == null) return;
        for (int i = 0; i < cockpit.Length && panels.Count < MaxPanels; i++)
        {
            Renderer renderer = cockpit[i];
            if (!NativeMaterialGuard.CanBindRenderer(aircraft, renderer)) continue;
            renderer.GetSharedMaterials(materials);
            for (int slot = 0; slot < materials.Count && panels.Count < MaxPanels; slot++)
            {
                Material material = materials[slot];
                bool boundSlot = false;
                for (int p = 0; p < panels.Count; p++)
                    if (panels[p].Matches(renderer, slot)) { boundSlot = true; break; }
                if (boundSlot) continue;
                MaterialSlotClone panel = MaterialSlotClone.TryBindDisplay(renderer, material, slot);
                if (panel != null) panels.Add(panel);
            }
        }
        materials.Clear();
        if (Plugin.Logger != null && panels.Count > 0 && bindAttempts == 2)
            Plugin.Logger.LogInfo("[Immersion] Night glow bound " + panels.Count + " verified display slots.");
    }
}

/// <summary>
/// Darkens the opaque cockpit panels a little as the followed aircraft loses part health, in the cockpit view; rain and
/// frost on the glass belong to the weather.
/// </summary>
internal sealed class SurfaceImmersion
{
    private const int MaxSurfaces = 16;
    private readonly struct SurfaceSlot
    {
        internal readonly Renderer Renderer;
        internal readonly Material Native;
        internal readonly int Slot;
        internal SurfaceSlot(Renderer renderer, Material native, int slot)
        { Renderer = renderer; Native = native; Slot = slot; }
    }
    private readonly List<SurfaceSlot> candidates = new List<SurfaceSlot>(MaxSurfaces);
    private readonly List<MaterialSlotClone> surfaces = new List<MaterialSlotClone>(MaxSurfaces);
    private readonly List<Material> materials = new List<Material>(8);
    private Aircraft bound;
    private float damage;
    private float nextSample;
    private bool tintBound;
    public float Wetness => 0f;
    public float Frost => 0f;
    public float Scorch => damage;
    public float Dirt => 0f;
    internal int CandidateCount => candidates.Count;
    internal int SurfaceCount => surfaces.Count;

    public void Reset()
    {
        RestoreSurfaces();
        candidates.Clear();
        materials.Clear();
        NativeMaterialGuard.ClearCache();
        bound = null;
        damage = 0f;
        nextSample = 0f;
    }

    public void Tick(Aircraft aircraft, bool cockpitView, bool enabled)
    {
        if (!enabled || !cockpitView || aircraft == null) { Reset(); return; }
        if (aircraft != bound) Bind(aircraft);
        if (Time.unscaledTime >= nextSample)
        {
            nextSample = Time.unscaledTime + 0.5f;
            float hp = 0f, full = 0f;
            List<UnitPart> parts = aircraft.partLookup;
            // Fixed 100-per-part baseline: a camera switch re-binds this, and a damaged airframe must not become the new "healthy".
            if (parts != null)
                for (int i = 0; i < parts.Count; i++)
                {
                    if (parts[i] == null) continue;
                    full += 100f;
                    if (!parts[i].IsDetached()) hp += Mathf.Clamp(parts[i].hitPoints, 0f, 100f);
                }
            damage = full > 0f ? Mathf.Clamp01(1f - hp / full) : 0f;
        }
        if (damage <= 0.001f)
        {
            RestoreSurfaces();
            return;
        }
        if (!tintBound)
        {
            tintBound = true;
            for (int i = 0; i < candidates.Count; i++)
            {
                SurfaceSlot slot = candidates[i];
                if (!NativeMaterialGuard.CanBindRenderer(aircraft, slot.Renderer)) continue;
                MaterialSlotClone surface = MaterialSlotClone.TryBindOpaque(slot.Renderer, slot.Native, slot.Slot);
                if (surface != null) surfaces.Add(surface);
            }
        }
        for (int i = surfaces.Count - 1; i >= 0; i--)
        {
            surfaces[i].Apply(1f - damage * 0.12f);
            if (!surfaces[i].Active) surfaces.RemoveAt(i);
        }
    }

    private void RestoreSurfaces()
    {
        for (int i = 0; i < surfaces.Count; i++) surfaces[i].Restore();
        surfaces.Clear();
        tintBound = false;
    }

    private void Bind(Aircraft aircraft)
    {
        Reset();
        bound = aircraft;
        Renderer[] cockpit = NativeMaterialGuard.GetCachedCockpitRenderers(aircraft);
        if (cockpit == null) return;
        for (int i = 0; i < cockpit.Length && candidates.Count < MaxSurfaces; i++)
        {
            Renderer renderer = cockpit[i];
            if (!NativeMaterialGuard.CanBindRenderer(aircraft, renderer)) continue;
            renderer.GetSharedMaterials(materials);
            for (int slot = 0; slot < materials.Count && candidates.Count < MaxSurfaces; slot++)
            {
                Material material = materials[slot];
                if (MaterialSlotClone.CanBindOpaque(material)) candidates.Add(new SurfaceSlot(renderer, material, slot));
            }
        }
        materials.Clear();
        if (Plugin.Logger != null && candidates.Count > 0)
            Plugin.Logger.LogInfo("[Immersion] Damage cues found " + candidates.Count + " verified opaque slots.");
    }
}
