using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>
/// What every aircraft carries besides its visible model: the structure inside its skin, the sills under the gaps round its doors, its
/// far meshes, its hit shapes and one damage map.
/// nomodkit's tools/AircraftStandard builds them into the aircraft's internals bundle (standard: aircraft/QUALITY.md there).
/// Template time only: the spawned copies inherit the result.
/// </summary>
internal static class AirframeInternals
{
    internal const string Structure = "_Struct", Sill = "_Sill", Far = "_LOD", Shape = "_Collider";
    private static readonly Dictionary<string, Material> stock = new Dictionary<string, Material>(StringComparer.Ordinal);

    /// <summary>
    /// Hangs the bundle's meshes on the nodes they are named after (node_Struct, node_Sill, node_LOD, node_Collider) and adds them to <paramref name="nodes"/>.
    /// Call it once the model is instantiated and its nodes are indexed.
    /// </summary>
    /// <param name="turned">For art that looks forward in its own frame. Imported art looks backwards there, and so do the bundle's meshes.</param>
    internal static void Install(string bundle, string skinPrefix, Transform art, Dictionary<string, Transform> nodes, bool turned = false)
    {
        AssetBundle pack = AssetStore.Bundle(bundle);
        GameObject prefab = pack != null ? pack.LoadAsset<GameObject>("Internals") : null;
        if (prefab == null) throw new InvalidOperationException(bundle + " is missing, and with it everything this aircraft can be hit on.");
        foreach (string name in new List<string>(nodes.Keys))
        {
            if (!name.EndsWith(Far, StringComparison.Ordinal) && !name.EndsWith(Shape, StringComparison.Ordinal)) continue;
            Object.DestroyImmediate(nodes[name].gameObject);
            nodes.Remove(name);
        }
        Material skin = SkinOf(art.GetComponentsInChildren<Renderer>(true), skinPrefix);
        GameObject made = Object.Instantiate(prefab, art, false);
        if (turned) made.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
        foreach (MeshFilter mesh in made.GetComponentsInChildren<MeshFilter>(true))
        {
            string name = mesh.name;
            if (!nodes.TryGetValue(name.Substring(0, name.LastIndexOf('_')), out Transform host)) continue;
            mesh.transform.SetParent(host, true);
            mesh.gameObject.layer = host.gameObject.layer;
            nodes[name] = mesh.transform;
            if (!mesh.TryGetComponent(out Renderer piece)) continue;                    // a hit shape: AirframeHitboxes makes it solid
            piece.sharedMaterials = Array.ConvertAll(piece.sharedMaterials, m => m == null ? null : m.name switch
            {
                "Skin" => skin,                                                 // glass wears it too: a dark spot of it, for the canopy is opaque far away
                "Interior" => Stock("aircraft_structure"),
                "Frames" => Stock("jet_mechanical"),
                _ => m,
            });
            if (name.EndsWith(Far, StringComparison.Ordinal)) continue;
            piece.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;      // the skin around it casts the shadow
            if (name.EndsWith(Structure, StringComparison.Ordinal)) piece.gameObject.SetActive(false);      // AirframeSkin shows it once there is a hole
        }
        Object.DestroyImmediate(made);
    }

    /// <summary>
    /// The bundle's sheets. "Damage" serves every livery: it darkens the paint and says where the skin opens. "NormalDmg" is the skin's own
    /// normal map with the dents and torn lips of those holes.
    /// </summary>
    internal static Texture2D Map(string bundle, string name)
    {
        AssetBundle pack = AssetStore.Bundle(bundle);
        return pack != null ? pack.LoadAsset<Texture2D>(name) : null;
    }

    /// <summary>
    /// The stock arrangement: one group on the cockpit part, the whole near model in level 0, only the far meshes in level 1. Meshes whose
    /// name starts with one of <paramref name="always"/> stay out of it, like the rotor blades of the stock helicopters.
    /// Call it last: it replaces every group on the aircraft.
    /// </summary>
    internal static void GroupLods(Aircraft aircraft, params string[] always)
    {
        var near = new List<Renderer>();
        var far = new List<Renderer>();
        Bounds span = default;
        bool any = false;
        Transform host = aircraft.cockpit != null ? aircraft.cockpit.transform : aircraft.transform;
        foreach (Renderer r in aircraft.GetComponentsInChildren<Renderer>(true))
        {
            if (!(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;      // particles and trails show at any distance
            if (!r.name.EndsWith(Far, StringComparison.Ordinal))
            {
                if (!Array.Exists(always, p => r.name.StartsWith(p, StringComparison.Ordinal))) near.Add(r);
                continue;
            }
            AirframeEffects.Grow(ref span, ref any, host, r.GetComponent<MeshFilter>());
            r.enabled = true;
            far.Add(r);
        }
        if (far.Count == 0) return;
        foreach (LODGroup old in aircraft.GetComponentsInChildren<LODGroup>(true)) Object.DestroyImmediate(old);
        LODGroup group = host.gameObject.AddComponent<LODGroup>();
        group.SetLODs(new[] { new LOD(.05f, near.ToArray()), new LOD(.001f, far.ToArray()) });
        group.localReferencePoint = span.center;
        group.size = Mathf.Max(span.size.x, span.size.y, span.size.z);
    }

    private static Material SkinOf(Renderer[] art, string prefix)
    {
        foreach (Renderer r in art)
            foreach (Material m in r.sharedMaterials)
                if (m != null && m.name.StartsWith(prefix, StringComparison.Ordinal)) return m;
        return null;
    }

    /// <summary>One of the game's own materials, taken from the first stock aircraft that wears it.</summary>
    internal static Material Stock(string name)
    {
        if (stock.TryGetValue(name, out Material known) && known != null) return known;
        foreach (UnitDefinition definition in Encyclopedia.Lookup.Values)
        {
            if (!(definition is AircraftDefinition) || definition.unitPrefab == null) continue;
            foreach (Renderer r in definition.unitPrefab.GetComponentsInChildren<Renderer>(true))
                foreach (Material m in r.sharedMaterials)
                    if (m != null && m.name == name) return stock[name] = m;
        }
        ModLog.WarnOnce("internals-" + name, "No stock aircraft wears " + name + ", so what should wear it here stays bare.");
        return null;
    }
}

/// <summary>
/// One per part: owns the part's skin materials, keeps their damage in step with its hit points, and shows the structure behind the
/// skin once it is holed or a joint is torn. An undamaged aircraft draws none of it and runs no update.
/// </summary>
[DefaultExecutionOrder(100)]
internal sealed class AirframeSkin : MonoBehaviour
{
    private const float HolesBelow = 97f;      // the skin shader opens nothing above 96 hp
    private static readonly int BaseTexture = Shader.PropertyToID("_Basecolor"), Glossiness = Shader.PropertyToID("_Glossiness");

    [SerializeField] private Renderer[] skins = Array.Empty<Renderer>();
    [SerializeField] private byte[] slots = Array.Empty<byte>();
    [SerializeField] private Renderer[] structure = Array.Empty<Renderer>();
    private readonly List<Material> owned = new List<Material>(), painted = new List<Material>(), scarred = new List<Material>();
    private readonly List<UnitPart> torn = new List<UnitPart>();
    private UnitPart part;
    private float shown;

    /// <summary>
    /// Gives every part the skins (material slot per renderer, far meshes included) and the structure that hang under it.
    /// Call it once no refit moves art between parts any more and the cockpit view's lists are made.
    /// </summary>
    internal static void Wire(Aircraft aircraft, IReadOnlyList<Renderer> skins, IReadOnlyList<byte> slots)
    {
        Renderer[] structure = Array.FindAll(aircraft.GetComponentsInChildren<Renderer>(true),
            r => r.name.EndsWith(AirframeInternals.Structure, StringComparison.Ordinal));
        foreach (UnitPart part in aircraft.GetComponentsInChildren<UnitPart>(true))
        {
            var mine = new List<Renderer>();
            var at = new List<byte>();
            for (int i = 0; i < skins.Count; i++)
            {
                if (skins[i].GetComponentInParent<UnitPart>(true) != part) continue;
                mine.Add(skins[i]);
                at.Add(slots[i]);
            }
            AirframeSkin skin = part.gameObject.AddComponent<AirframeSkin>();
            skin.skins = mine.ToArray();
            skin.slots = at.ToArray();
            skin.structure = Array.FindAll(structure, r => r.GetComponentInParent<UnitPart>(true) == part);
            part.damageMaterial = skin.Scorch();
        }
        // The cockpit view hides some skins, and with them what is behind them.
        var hidden = new List<Renderer>(aircraft.exteriorRenderers);
        foreach (Renderer r in aircraft.GetComponentsInChildren<Renderer>(true))
            if ((r.name.EndsWith(AirframeInternals.Structure, StringComparison.Ordinal) || r.name.EndsWith(AirframeInternals.Sill, StringComparison.Ordinal))
                && r.transform.parent.TryGetComponent(out Renderer host) && hidden.Contains(host)) hidden.Add(r);
        aircraft.exteriorRenderers = hidden.ToArray();
    }

    // The game's own list. Far meshes stay out of it: like the stock ones they show no damage, for nothing is behind their holes.
    private DamageMaterial Scorch() => new DamageMaterial
    {
        threshold = 100f,
        renderers = new List<Renderer>(Array.FindAll(skins, r => !IsFar(r))),
        indices = Array.Empty<byte>(),
    };

    private static bool IsFar(Renderer r) => r.name.EndsWith(AirframeInternals.Far, StringComparison.Ordinal);

    private void Awake()
    {
        part = GetComponent<UnitPart>();
        part.damageMaterial = Scorch();
        for (int i = 0; i < skins.Length; i++)
        {
            Material[] mine = skins[i].materials;      // instances the renderer owns, so the game's own .material finds the same one
            owned.AddRange(mine);
            painted.Add(mine[slots[i]]);
            if (!IsFar(skins[i])) scarred.Add(mine[slots[i]]);
        }
        part.onApplyDamage += _ => enabled = true;
        part.OnDetach += Tear;
        Follow();
    }

    /// <summary>Puts a livery's paint on every skin of the part.</summary>
    internal void Paint(Texture paint)
    {
        foreach (Material m in painted)
        {
            m.SetTexture(BaseTexture, paint);
            m.SetTexture(ShaderIds.Livery, paint);
            m.SetFloat(Glossiness, 0f);
        }
    }

    // OnDetach also fires when a part further up breaks. A torn joint is open on both its sides.
    private void Tear(UnitPart _)
    {
        if (!part.attachInfo.Broken) return;
        Open(part);
        if (part.attachInfo.ParentPart != null && part.attachInfo.ParentPart.TryGetComponent(out AirframeSkin other)) other.Open(part);
    }

    private void Open(UnitPart broken)
    {
        torn.Add(broken);
        shown = -1f;
        enabled = true;
    }

    // The game writes _HitPoints to a renderer's first material only, and not at all on repair.
    private void LateUpdate()
    {
        if (torn.RemoveAll(p => p != null && !p.attachInfo.Broken) > 0 || part.hitPoints != shown) Follow();
    }

    private void Follow()
    {
        shown = part.hitPoints;
        foreach (Material m in scarred) m.SetFloat(ShaderIds.HitPoints, shown);
        bool open = shown < HolesBelow || torn.Count > 0;
        foreach (Renderer r in structure)
            if (r != null) r.gameObject.SetActive(open);      // .enabled belongs to the cockpit view, forceRenderingOff to sleeping units
        enabled = open || shown < 100f;
    }

    private void OnDestroy()
    {
        foreach (Material m in owned) Destroy(m);
    }
}
