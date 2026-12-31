using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core.Effects;

namespace BoscaliSummer.Features.Airframes.Presentation;

// The XF-72's adaptive hex skin. Idle, the hull draws as usual and this stays disabled. Engaged, every hull renderer
// moves to queue 2501, after URP copies the opaque texture, and gains the cloak shader as a second material, so the
// flipped hex tiles show only what lies behind the airframe. Each hull mesh is a single submesh in aircraft space,
// so the second material redraws all of it and the tiles line up across renderers.
internal sealed class NightjarCloakSkin : MonoBehaviour
{
    private const string Bundle = "BoscaliSummer.Nightjar.Cloak";
    private const float Flip = 1.6f;
    private static readonly int CloakId = Shader.PropertyToID("_Cloak");
    private static readonly int OriginId = Shader.PropertyToID("_Origin");
    private static readonly int ReachId = Shader.PropertyToID("_Reach");
    private static readonly int SeedId = Shader.PropertyToID("_Seed");
    private static readonly int UseOpaqueId = Shader.PropertyToID("_UseOpaque");

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Renderer[] hull;
    [SerializeField] private Vector3 origin;
    [SerializeField] private float reach;
    private readonly Dictionary<Material, Material> late = new Dictionary<Material, Material>();
    private readonly List<(Renderer Renderer, Material[] Bare)> moved = new List<(Renderer, Material[])>();
    private Material[] bare;
    private Material cloak;
    private float progress, target;

    internal float CloakProgress => progress;
    internal bool IsEngaged => target > 0.5f;

    internal static void ReleaseBundle() => AssetStore.ReleaseBundle(Bundle, true);

    internal static void Install(GameObject root, Aircraft aircraft, Renderer[] hull, Bounds bounds)
    {
        var skin = root.AddComponent<NightjarCloakSkin>();
        skin.aircraft = aircraft;
        skin.hull = hull;
        skin.origin = bounds.center;
        skin.reach = bounds.extents.magnitude;
        skin.enabled = false;
    }

    internal void Engage(bool on)
    {
        target = on ? 1f : 0f;
        if (on && cloak == null && !Dress()) return;
        if (cloak != null) enabled = true;
    }

    private bool Dress()
    {
        Shader shader = AssetStore.Shader(Bundle, "Boscali/NightjarCloak");
        if (shader == null) return false;
        cloak = new Material(shader) { name = "Nightjar cloak" };
        cloak.SetVector(OriginId, origin);
        cloak.SetFloat(ReachId, reach);
        cloak.SetFloat(SeedId, Random.value * 97f);
        // Without URP's opaque texture the tiles show the reflection probe along the view ray instead.
        var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        cloak.SetFloat(UseOpaqueId, urp != null && urp.supportsCameraOpaqueTexture ? 1f : 0f);
        return true;
    }

    private void LateUpdate()
    {
        progress = Mathf.MoveTowards(progress, target, Time.deltaTime / Flip);
        cloak.SetFloat(CloakId, progress);
        if (progress > 0f)
        {
            if (bare == null) Wear();
            return;
        }
        if (bare != null) Strip();
        enabled = false;
    }

    private void Wear()
    {
        bare = new Material[hull.Length];
        for (int i = 0; i < hull.Length; i++)
        {
            Renderer renderer = hull[i];
            if (renderer == null) continue;
            bare[i] = renderer.sharedMaterial;
            renderer.sharedMaterials = new[] { Late(bare[i]), cloak };
        }
        // The rest of the airframe (cockpit, stores in the bays, donor parts) leaves the opaque copy too,
        // or it shows through the tiles. Spawned parts are separate scene roots, so walk them as well.
        var seen = new HashSet<Renderer>(hull);
        if (aircraft == null) return;
        MoveLate(aircraft.transform, seen);
        foreach (UnitPart part in aircraft.GetAllParts())
            if (part != null) MoveLate(part.transform, seen);
    }

    // Give a renderer another material. While the camouflage is on, the new one goes under the tiles and comes out with Strip.
    internal static void Paint(NightjarCloakSkin skin, Renderer renderer, Material material)
    {
        if (renderer == null || material == null) return;
        if (skin == null || !skin.Repaint(renderer, material)) renderer.sharedMaterial = material;
    }

    private bool Repaint(Renderer renderer, Material material)
    {
        if (bare == null) return false;
        int at = System.Array.IndexOf(hull, renderer);
        if (at >= 0)
        {
            bare[at] = material;
            renderer.sharedMaterials = new[] { Late(material), cloak };
            return true;
        }
        for (int i = 0; i < moved.Count; i++)
        {
            if (moved[i].Renderer != renderer) continue;
            moved[i] = (renderer, new[] { material });
            renderer.sharedMaterials = new[] { Late(material) };
            return true;
        }
        return false;
    }

    private void MoveLate(Transform from, HashSet<Renderer> seen)
    {
        foreach (Renderer renderer in from.GetComponentsInChildren<Renderer>())
        {
            if (!seen.Add(renderer) || renderer.forceRenderingOff || !(renderer is MeshRenderer || renderer is SkinnedMeshRenderer)) continue;
            Material[] original = renderer.sharedMaterials;
            var later = new Material[original.Length];
            bool changed = false;
            for (int i = 0; i < original.Length; i++) changed |= (later[i] = Late(original[i])) != original[i];
            if (!changed) continue;
            renderer.sharedMaterials = later;
            moved.Add((renderer, original));
        }
    }

    private void Strip()
    {
        for (int i = 0; i < hull.Length; i++)
            if (hull[i] != null) hull[i].sharedMaterials = new[] { bare[i] };
        foreach ((Renderer renderer, Material[] original) in moved)
            if (renderer != null) renderer.sharedMaterials = original;
        moved.Clear();
        bare = null;
    }

    // An opaque hull drawn before URP's opaque copy would show itself in its own tiles.
    private Material Late(Material material)
    {
        if (material == null || material.renderQueue > 2500) return material;
        if (!late.TryGetValue(material, out Material moved))
            late[material] = moved = new Material(material) { name = material.name + " (cloaked)", renderQueue = 2501 };
        return moved;
    }

    private void OnDestroy()
    {
        if (cloak != null) Destroy(cloak);
        foreach (Material moved in late.Values)
            if (moved != null) Destroy(moved);
    }
}
