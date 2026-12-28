using System.Collections.Generic;
using System.IO.Compression;
using System.IO;
using System;
using UnityEngine.Rendering;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Runtime;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>
/// Hands out the KY-44 Groza's models, meshes and materials from its asset bundle, wreck included, and moves them to
/// shaders the game has; missing models raise an error.
/// </summary>
internal static class MegaplaneArt
{
    internal static Transform Build(Transform parent) => Instance(parent, "BS_Megaplane");
    internal static Transform BuildWreck(Transform parent) => Instance(parent, "BS_Megaplane_Wreck");

    private static AssetBundle Bundle => AssetStore.Bundle("BoscaliSummer.Megaplane.megaplane.bundle", 128 * 1024 * 1024);

    internal static GameObject Prefab(string name)
    {
        GameObject art = Bundle == null ? null : Bundle.LoadAsset<GameObject>(name);
        if (art == null) throw new InvalidDataException("Missing aircraft artwork " + name);
        foreach (Renderer r in art.GetComponentsInChildren<Renderer>(true))
            foreach (Material m in r.sharedMaterials) Rebind(m);
        return art;
    }

    // The game ships no URP/Unlit and the bundled copy has no variants: screens fall back like the runtime palette did.
    private static void Rebind(Material m)
    {
        if (m != null && m.shader != null && m.shader.name == "Universal Render Pipeline/Unlit")
        {
            Shader native = Shader.Find(m.shader.name);
            if (native == null || native == m.shader) native = Shader.Find("Unlit/Texture");
            if (native == null)
            {   // the game ships neither: an emissive URP/Lit screen with no albedo, specular or sky reflection
                native = Shader.Find("Universal Render Pipeline/Lit");
                if (native == null) return;
                Texture screen = m.HasProperty(ShaderIds.BaseMap) ? m.GetTexture(ShaderIds.BaseMap) : null;
                m.shader = native;
                m.SetColor(ShaderIds.BaseColor, Color.black);
                m.SetFloat(ShaderIds.Smoothness, 0f);
                m.SetFloat(ShaderIds.Metallic, 0f);
                m.SetFloat(ShaderIds.SpecularHighlights, 0f);
                m.SetFloat(ShaderIds.EnvironmentReflections, 0f);
                m.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
                m.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
                if (screen != null) m.SetTexture(ShaderIds.EmissionMap, screen);
                m.SetColor(ShaderIds.EmissionColor, Color.white);
                m.EnableKeyword("_EMISSION");
                return;
            }
            m.shader = native;
            return;
        }
        AssetStore.UseGameShader(m);
        if (m != null && m.IsKeywordEnabled("_ALPHAPREMULTIPLY_ON"))
        {   // the editor's URP setup made glass premultiplied; the runtime palette blended plain SrcAlpha
            m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            if (m.HasProperty(ShaderIds.SrcBlend)) m.SetFloat(ShaderIds.SrcBlend, (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        }
    }

    internal static Mesh Mesh(string name) => Bundle == null ? null : Bundle.LoadAsset<Mesh>(name);

    private static Transform Instance(Transform parent, string name)
    {
        GameObject copy = Object.Instantiate(Prefab(name), parent, false);
        copy.name = name;
        return copy.transform;
    }

    internal static Material DamageMarks() => Material("BS_Megaplane_DamageMarks");
    internal static Material SystemsDisplay() => Material("BS_Megaplane_Systems");

    internal static Material TryMaterial(string name)
    {
        Material material = Bundle == null ? null : Bundle.LoadAsset<Material>(name);
        if (material == null) return null;
        Rebind(material);
        return material;
    }

    private static Material Material(string name)
    {
        Material material = Bundle == null ? null : Bundle.LoadAsset<Material>(name);
        if (material == null) throw new InvalidDataException("Missing aircraft material " + name);
        Rebind(material);
        return material;
    }
}

/// <summary>
/// Swaps exterior and LOD1 materials between BDF naval grey-blue (default) and PALA splinter
/// camouflage when spawned for Primeva / PALA forces.
/// </summary>
internal sealed class MegaplaneLivery : MonoBehaviour
{
    private static readonly string[] LiveryBaseNames =
    {
        "BS_Megaplane_Skin",
        "BS_Megaplane_AntiGlare",
        "BS_Megaplane_ChineEdge",
        "BS_Megaplane_ChineLower",
        "BS_Megaplane_ChineTop",
        "BS_Megaplane_Deice",
        "BS_Megaplane_FairingPaint",
        "BS_Megaplane_GraphiteControl",
        "BS_Megaplane_LiveryNavy",
        "BS_Megaplane_SparPanel",
        "BS_Megaplane_NoseComposite",
        "BS_Megaplane_Radome"
    };

    private static readonly Dictionary<string, Material> PalaByBase = new Dictionary<string, Material>(StringComparer.Ordinal);
    private static bool cacheBuilt;

    private readonly List<(Renderer renderer, Material[] bdf, Material[] pala)> entries =
        new List<(Renderer, Material[], Material[])>();

    private Aircraft aircraft;
    private bool appliedFaction;
    private bool currentPala;
    private float waitTimer;

    private void Awake()
    {
        aircraft = GetComponent<Aircraft>();
        EnsureCache();
    }

    private void Start()
    {
        CollectRenderers();
        if (TryResolveFaction(out bool isPala))
        {
            ApplyFaction(isPala);
            appliedFaction = true;
            enabled = false;
        }
    }

    private void Update()
    {
        if (appliedFaction) { enabled = false; return; }
        waitTimer += Time.deltaTime;
        if (TryResolveFaction(out bool isPala))
        {
            ApplyFaction(isPala);
            appliedFaction = true;
            enabled = false;
        }
        else if (waitTimer > 3f)
        {
            enabled = false;
        }
    }

    internal void ApplyFaction(bool pala)
    {
        if (entries.Count == 0) CollectRenderers();
        currentPala = pala;
        for (int i = 0; i < entries.Count; i++)
        {
            (Renderer r, Material[] bdf, Material[] palaMats) = entries[i];
            if (r == null) continue;
            r.sharedMaterials = pala ? palaMats : bdf;
        }
    }

    internal bool IsPala => currentPala;

    private bool TryResolveFaction(out bool isPala)
    {
        isPala = false;
        if (aircraft == null) return false;
        if (aircraft.NetworkHQ != null && aircraft.NetworkHQ.faction != null)
        {
            string fname = aircraft.NetworkHQ.faction.factionName;
            if (!string.IsNullOrEmpty(fname))
            {
                isPala = fname.IndexOf("Primeva", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         fname.IndexOf("PALA", StringComparison.OrdinalIgnoreCase) >= 0;
                return true;
            }
        }
        string lk = aircraft.LiveryKey.ToString();
        if (!string.IsNullOrEmpty(lk) && lk.IndexOf("PALA", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            isPala = true;
            return true;
        }
        return false;
    }

    private void CollectRenderers()
    {
        entries.Clear();
        foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
        {
            if (r == null) continue;
            Material[] shared = r.sharedMaterials;
            if (shared == null || shared.Length == 0) continue;
            bool hasSwappable = false;
            var bdf = new Material[shared.Length];
            var pala = new Material[shared.Length];
            for (int i = 0; i < shared.Length; i++)
            {
                Material m = shared[i];
                bdf[i] = m;
                pala[i] = m;
                if (m == null) continue;
                string key = m.name;
                int instIdx = key.IndexOf(" (Instance)", StringComparison.Ordinal);
                if (instIdx > 0) key = key.Substring(0, instIdx);
                if (PalaByBase.TryGetValue(key, out Material alt) && alt != null)
                {
                    pala[i] = alt;
                    hasSwappable = true;
                }
            }
            if (hasSwappable) entries.Add((r, bdf, pala));
        }
    }

    private static void EnsureCache()
    {
        if (cacheBuilt) return;
        cacheBuilt = true;
        foreach (string baseName in LiveryBaseNames)
        {
            Material pala = MegaplaneArt.TryMaterial(baseName + "_PALA");
            if (pala != null) PalaByBase[baseName] = pala;
        }
    }
}

/// <summary>
/// Closes the holes left when the KY-44 Groza breaks up: as a wing, boom or fuselage section tears off, it fits torn-end
/// pieces to the open fuselage and wing ends.
/// </summary>
internal sealed class MegaplaneAirframeSeams : MonoBehaviour
{
    private sealed class Joint
    {
        internal Transform A, B;
        internal AeroPart OwnerA, OwnerB;
        internal bool? ForeA, ForeB;
        internal bool Open;
    }

    private readonly List<Joint> joints = new List<Joint>(15);
    private readonly HashSet<AeroPart> owners = new HashSet<AeroPart>();
    private bool changed;

    private void Awake()
    {
        var frames = new Dictionary<string, Transform>();
        foreach (MeshFilter mesh in GetComponentsInChildren<MeshFilter>(true))
            frames[mesh.name] = mesh.transform;
        Join("Fuselage_Cockpit", false, "Fuselage_Forward", true);
        Join("Fuselage_Forward", false, "Fuselage_Center", true);
        Join("Fuselage_Center", false, "Fuselage_Aft", true);
        Join("Fuselage_Aft", false, "Fuselage_TailCone", true);
        foreach (string s in new[] { "_L", "_R" })
        {
            Join("Fuselage_Center", null, "Wing_Root" + s, false);
            Join("Wing_Root" + s, true, "Wing_Inner" + s, false);
            Join("Wing_Inner" + s, true, "Wing_Mid" + s, false);
            Join("Wing_Mid" + s, true, "Wing_Outer" + s, false);
            Join("Wing_Outer" + s, true, "Wing_Tip" + s, false);
            Join("Wing_Root" + s, null, "Boom" + s, true);
        }
        foreach (AeroPart owner in owners) owner.OnDetach += OnDetach;

        void Join(string a, bool? foreA, string b, bool? foreB)
        {
            if (!frames.TryGetValue(a, out Transform first) || !frames.TryGetValue(b, out Transform second)) return;
            AeroPart ownerA = first.GetComponentInParent<AeroPart>(true);
            AeroPart ownerB = second.GetComponentInParent<AeroPart>(true);
            if (ownerA == null || ownerB == null || ownerA == ownerB) return;
            joints.Add(new Joint { A = first, B = second, OwnerA = ownerA, OwnerB = ownerB, ForeA = foreA, ForeB = foreB });
            owners.Add(ownerA);
            owners.Add(ownerB);
        }
    }

    private void OnDetach(UnitPart _) => changed = true;

    private void LateUpdate()
    {
        if (!changed) return;
        changed = false;
        foreach (Joint joint in joints)
        {
            if (joint.Open) continue;
            bool aGone = joint.OwnerA == null || joint.OwnerA.IsDetached();
            bool bGone = joint.OwnerB == null || joint.OwnerB.IsDetached();
            if (!aGone && !bGone) continue;
            if (aGone && bGone && joint.OwnerA != null && joint.OwnerB != null &&
                joint.OwnerA.rb != null && joint.OwnerA.rb == joint.OwnerB.rb) continue;
            Fit(joint.A, joint.ForeA);
            Fit(joint.B, joint.ForeB);
            joint.Open = true;
        }
    }

    private static void Fit(Transform frame, bool? fore)
    {
        if (frame != null && fore.HasValue && frame.gameObject.activeInHierarchy)
            MegaplaneWreckArt.Add(frame, frame.name, fore.Value, !fore.Value);
    }

    private void OnDestroy()
    {
        foreach (AeroPart owner in owners)
            if (owner != null) owner.OnDetach -= OnDetach;
    }
}

/// <summary>
/// Merges matching flight deck meshes of the KY-44 Groza into fewer draw calls while its template is built, and leaves them
/// alone if anything about them differs.
/// </summary>
internal static class MegaplaneDeckMesh
{
    internal static void Batch(Dictionary<string, Transform> nodes, List<Renderer> near)
    {
        if (GameManager.IsHeadless || !nodes.TryGetValue("Fuselage_Cockpit", out Transform cockpit)) return;
        Combine("GrozaDeckBinnacle", cockpit, nodes, near,
            "FlightDeck_Glareshield", "FlightDeck_InstrumentBridge");
        Combine("GrozaDeckConsole", cockpit, nodes, near,
            "FlightDeck_Panel", "FlightDeck_Pedestal");
    }

    private static void Combine(string name, Transform cockpit, Dictionary<string, Transform> nodes,
        List<Renderer> near, params string[] names)
    {
        var sources = new List<(MeshFilter Filter, MeshRenderer Renderer, Material[] Materials)>();
        int vertexCount = 0;
        foreach (string nodeName in names)
        {
            if (!nodes.TryGetValue(nodeName, out Transform node)) continue;

            if (node.parent != cockpit || node.childCount != 0 ||
                !node.gameObject.activeSelf || !node.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null ||
                !node.TryGetComponent(out MeshRenderer renderer) || !near.Contains(renderer) ||
                node.GetComponents<Component>().Length != 3 || !CanBatch(renderer)) return;

            if (sources.Count > 0 && !Matches(renderer, sources[0].Renderer)) return;
            Material[] materials = renderer.sharedMaterials;
            Mesh mesh = filter.sharedMesh;
            if (materials.Length != mesh.subMeshCount || !CanCopy(mesh)) return;
            for (int m = 0; m < materials.Length; m++)
                if (materials[m] == null || materials[m].renderQueue > (int)RenderQueue.GeometryLast) return;
            vertexCount += mesh.vertexCount;
            if (vertexCount > ushort.MaxValue) return;
            sources.Add((filter, renderer, materials));
        }

        if (sources.Count < 2) return;
        var paletteList = new List<Material>();
        int totalSlots = 0;
        for (int s = 0; s < sources.Count; s++)
        {
            Material[] mats = sources[s].Materials;
            totalSlots += mats.Length;
            for (int m = 0; m < mats.Length; m++)
                if (!paletteList.Contains(mats[m])) paletteList.Add(mats[m]);
        }
        if (paletteList.Count == totalSlots) return;
        Material[] palette = paletteList.ToArray();

        var points = new Vector3[vertexCount];
        var normals = new Vector3[vertexCount];
        var tangents = new Vector4[vertexCount];
        var uvs = new Vector2[vertexCount];
        var triangles = new Dictionary<Material, List<int>>(palette.Length);
        for (int p = 0; p < palette.Length; p++) triangles[palette[p]] = new List<int>();
        int offset = 0;
        foreach (var source in sources)
        {
            Mesh mesh = source.Filter.sharedMesh;
            mesh.vertices.CopyTo(points, offset);
            mesh.normals.CopyTo(normals, offset);
            mesh.tangents.CopyTo(tangents, offset);
            mesh.uv.CopyTo(uvs, offset);
            for (int slot = 0; slot < source.Materials.Length; slot++)
            {
                List<int> destination = triangles[source.Materials[slot]];
                foreach (int index in mesh.GetTriangles(slot)) destination.Add(offset + index);
            }
            offset += mesh.vertexCount;
        }

        var combined = new Mesh { name = name, vertices = points, normals = normals, tangents = tangents, uv = uvs,
            subMeshCount = palette.Length };
        for (int slot = 0; slot < palette.Length; slot++) combined.SetTriangles(triangles[palette[slot]], slot, false);
        combined.RecalculateBounds();

        GameObject batch = Object.Instantiate(sources[0].Renderer.gameObject, cockpit, false);
        batch.name = name;
        batch.GetComponent<MeshFilter>().sharedMesh = combined;
        var batchRenderer = batch.GetComponent<MeshRenderer>();
        batchRenderer.sharedMaterials = palette;
        near.Add(batchRenderer);

        foreach (var source in sources)
        {
            near.Remove(source.Renderer);
            Object.DestroyImmediate(source.Renderer);
            Object.DestroyImmediate(source.Filter);
        }
    }

    private static bool CanCopy(Mesh mesh) => mesh.isReadable && mesh.vertexAttributeCount == 4 &&
        mesh.HasVertexAttribute(VertexAttribute.Position) && mesh.HasVertexAttribute(VertexAttribute.Normal) &&
        mesh.HasVertexAttribute(VertexAttribute.Tangent) && mesh.HasVertexAttribute(VertexAttribute.TexCoord0);

    private static bool CanBatch(MeshRenderer renderer) => renderer.enabled && !renderer.forceRenderingOff &&
        !renderer.HasPropertyBlock() && renderer.additionalVertexStreams == null && !renderer.isPartOfStaticBatch &&
        !HasLightmap(renderer.lightmapIndex) && !HasLightmap(renderer.realtimeLightmapIndex);

    private static bool HasLightmap(int index) => index >= 0 && index < 65534;

    private static bool Matches(MeshRenderer source, MeshRenderer reference)
    {
        Transform a = source.transform;
        Transform b = reference.transform;
        return a.localPosition.Equals(b.localPosition) && a.localRotation.Equals(b.localRotation) &&
            a.localScale.Equals(b.localScale) && a.gameObject.layer == b.gameObject.layer &&
            source.shadowCastingMode == reference.shadowCastingMode && source.receiveShadows == reference.receiveShadows &&
            source.allowOcclusionWhenDynamic == reference.allowOcclusionWhenDynamic &&
            source.lightProbeUsage == reference.lightProbeUsage && source.reflectionProbeUsage == reference.reflectionProbeUsage &&
            source.probeAnchor == reference.probeAnchor && source.lightProbeProxyVolumeOverride == reference.lightProbeProxyVolumeOverride &&
            source.motionVectorGenerationMode == reference.motionVectorGenerationMode && source.renderingLayerMask == reference.renderingLayerMask &&
            source.sortingLayerID == reference.sortingLayerID && source.sortingOrder == reference.sortingOrder;
    }
}

// The two flight-deck seats are the Tarantula's own seat, cloned from its prefab and set on each Groza seat mount
// with the same offset from the seated pilot as in the Tarantula. Without the donor the authored seats stay.
internal static class MegaplaneCrewSeats
{
    internal static string Summary { get; private set; } = "not fitted";

    internal static void Fit(Encyclopedia encyclopedia, Aircraft aircraft, Dictionary<string, Transform> nodes,
        List<Renderer> cockpitFittings)
    {
        AircraftDefinition donor = null;
        for (int i = 0; i < encyclopedia.aircraft.Count; i++)
        {
            AircraftDefinition d = encyclopedia.aircraft[i];
            if (d != null && d.unitPrefab != null &&
                ((d.unitName ?? "").IndexOf("Tarantula", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 (d.jsonKey ?? "").IndexOf("Tarantula", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                donor = d;
                break;
            }
        }
        if (donor == null) { Summary = "no Tarantula"; Debug.LogWarning("[Megaplane] crew seats: " + Summary); return; }
        Transform root = donor.unitPrefab.transform;
        Pilot[] pilots = root.GetComponentsInChildren<Pilot>(true);
        var seats = new List<Transform>();
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            if (t.name.IndexOf("seat", StringComparison.OrdinalIgnoreCase) >= 0 && t.GetComponentInChildren<Renderer>(true) != null)
                seats.Add(t);
        for (int i = seats.Count - 1; i >= 0; i--)
        {
            Transform candidate = seats[i];
            for (int j = 0; j < seats.Count; j++)
            {
                if (i != j && candidate.IsChildOf(seats[j])) { seats.RemoveAt(i); break; }
            }
        }
        if (pilots.Length == 0 || seats.Count == 0)
        {
            Summary = $"Tarantula has {pilots.Length} pilots, {seats.Count} seats";
            Debug.LogWarning("[Megaplane] crew seats: " + Summary);
            return;
        }
        Transform pilot = pilots[0].transform;
        Transform seat = seats[0];
        float bestDist = (seat.position - pilot.position).sqrMagnitude;
        for (int i = 1; i < seats.Count; i++)
        {
            float d = (seats[i].position - pilot.position).sqrMagnitude;
            if (d < bestDist) { bestDist = d; seat = seats[i]; }
        }
        Quaternion toDonor = Quaternion.Inverse(root.rotation);
        Vector3 offset = toDonor * (seat.position - pilot.position);
        Quaternion turn = toDonor * seat.rotation;

        int fitted = 0;
        foreach (string label in new[] { "Pilot", "Copilot" })
        {
            if (!nodes.TryGetValue("FlightDeck_SeatMount_" + label, out Transform mount) ||
                !nodes.TryGetValue("FlightDeck_Seat_" + label, out Transform old)) continue;
            // Under the inactive template holder, so no donor script wakes before Strip.
            GameObject clone = Object.Instantiate(seat.gameObject, old.parent, false);
            clone.name = "FlightDeck_TarantulaSeat_" + label;
            Strip(clone);
            cockpitFittings.AddRange(clone.GetComponentsInChildren<Renderer>(true));
            Vector3 parentScale = old.parent.lossyScale;
            clone.transform.localScale = new Vector3(seat.lossyScale.x / parentScale.x, seat.lossyScale.y / parentScale.y, seat.lossyScale.z / parentScale.z);
            clone.transform.SetPositionAndRotation(mount.position + aircraft.transform.rotation * offset, aircraft.transform.rotation * turn);
            foreach (Transform t in clone.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = old.gameObject.layer;
            old.gameObject.SetActive(false);
            fitted++;
        }
        Summary = $"{fitted} x {seat.name} from {donor.unitName}, {offset.x:F2},{offset.y:F2},{offset.z:F2} m from the pilot";
        var seatNames = new string[seats.Count];
        for (int i = 0; i < seats.Count; i++) seatNames[i] = seats[i].name;
        Debug.Log("[Megaplane] crew seats: " + Summary + "; donor seat candidates: " + string.Join(", ", seatNames));
    }

    // Only the mesh stays: the donor's scripts, physics and lower LOD levels would act on or draw over the Groza.
    private static void Strip(GameObject clone)
    {
        foreach (LODGroup group in clone.GetComponentsInChildren<LODGroup>(true))
        {
            LOD[] lods = group.GetLODs();
            for (int i = 1; i < lods.Length; i++)
                foreach (Renderer r in lods[i].renderers)
                    if (r != null) Object.DestroyImmediate(r.gameObject);
        }
        foreach (Joint joint in clone.GetComponentsInChildren<Joint>(true)) Object.DestroyImmediate(joint);
        foreach (Component c in clone.GetComponentsInChildren<Component>(true))
            if (c != null && !(c is Transform || c is MeshFilter || c is MeshRenderer)) Object.DestroyImmediate(c);
    }
}

/// <summary>
/// Dresses the KY-44 Groza's gun turrets in their own mount and barrel art, sized to the donor gun's moving parts so that
/// traverse and recoil still move them.
/// </summary>
internal static class MegaplaneBatteryArt
{
    internal static void Fit(Aircraft aircraft, GameObject battery, bool flank, Transform socket = null)
    {
        if (GameManager.IsHeadless) return;
        Transform library = aircraft.transform.Find("MegaplaneVisuals/GrozaBatteryArt");
        if (library == null) return;
        MeshRenderer[] source = battery.GetComponentsInChildren<MeshRenderer>(true);
        LODGroup[] sourceGroups = battery.GetComponentsInChildren<LODGroup>(true);
        var close = new List<Renderer>(3);
        var distant = new List<Renderer>(3);
        if (flank)
        {
            Replace(Find("turret"), "BastionMount", 1f);
            Replace(Find("gun"), "BastionBreech", 1f);
            Replace(Find("barrel"), "BastionLance", 2.7f);
        }
        else
        {
            Turret turret = battery.GetComponentInChildren<Turret>(true);
            MeshRenderer head = turret != null ? turret.GetComponent<MeshRenderer>() : null;
            if (head == null) head = Find("turret_R");
            if (head == null) head = battery.GetComponent<MeshRenderer>();
            Replace(head, "CoilMount", 1.12f);
            Replace(Find("cannon_R"), "CoilEmitter", 2.3f);
        }
        if (close.Count == 0) return;
        // Some donor versions leave another mesh or a lower LOD under the turret.
        // A complete set replaces that donor's solid art at every distance; particle
        // systems, gun components and their muzzle/ejection transforms remain live.
        if (close.Count == (flank ? 3 : 2))
        {
            foreach (LODGroup donorLod in sourceGroups) donorLod.enabled = false;
            foreach (MeshRenderer donor in source) HideDonor(donor);
        }
        var holder = new GameObject("GrozaBatteryLOD");
        holder.transform.SetParent(battery.transform, false);
        var lod = holder.AddComponent<LODGroup>();
        lod.SetLODs(new[] { new LOD(.045f, close.ToArray()), new LOD(.0025f, distant.ToArray()) });
        lod.RecalculateBounds();

        MeshRenderer Find(string name)
        {
            for (int i = 0; i < source.Length; i++)
                if (source[i].name.Equals(name, StringComparison.OrdinalIgnoreCase)) return source[i];
            return null;
        }

        void Replace(MeshRenderer donor, string shape, float width)
        {
            if (donor == null || !donor.TryGetComponent(out MeshFilter original) || original.sharedMesh == null) return;
            Transform near = library.Find("Detail_Battery_" + shape + "_Near");
            Transform far = library.Find("Detail_Battery_" + shape + "_Far");
            if (near == null || far == null) return;
            Bounds size = original.sharedMesh.bounds;
            if (shape == "BastionBreech" && socket != null)
            {
                // The donor's breech is longer than the hull's double wall is deep: end it before the hold begins.
                Vector3 low = size.min;
                low.z = Mathf.Max(low.z, donor.transform.InverseTransformPoint(socket.position).z - 5.2f / donor.transform.lossyScale.z);
                size.SetMinMax(low, size.max);
            }
            Bounds art = near.GetComponent<MeshFilter>().sharedMesh.bounds;
            var scale = new Vector3(width * size.size.x / art.size.x, size.size.y / art.size.y, size.size.z / art.size.z);
            Vector3 origin = size.center - Vector3.Scale(art.center, scale);
            if (shape == "BastionMount" && socket != null)
            {
                // The naval donor's yaw casing is largely inside the ship. Place the
                // cheek armour around the mouth of our socket, retaining its native
                // traverse axis and leaving the aft portion seated in the collar.
                Vector3 rim = donor.transform.InverseTransformPoint(socket.position);
                origin += (rim - size.center) * .75f;
            }
            // Both levels share the native moving part's axes and length. A recoil or
            // traverse therefore moves its art with the muzzle, including inverted mounts.
            close.Add(Copy(near, donor.transform, scale, origin));
            distant.Add(Copy(far, donor.transform, scale, origin));
            HideDonor(donor);
        }
    }

    private static void HideDonor(MeshRenderer donor)
    {
        // forceRenderingOff resets on a spawned aircraft. Removing the source
        // filter's shared mesh also survives native LOD/visibility callbacks.
        donor.enabled = false;
        if (donor.TryGetComponent(out MeshFilter filter)) filter.sharedMesh = null;
    }

    private static Renderer Copy(Transform source, Transform donor, Vector3 scale, Vector3 origin)
    {
        var part = new GameObject(source.name.Replace("Detail_Battery_", "GrozaBattery_")) { layer = donor.gameObject.layer };
        part.transform.SetParent(donor, false);
        part.transform.localScale = scale;
        part.transform.localPosition = origin;
        part.AddComponent<MeshFilter>().sharedMesh = source.GetComponent<MeshFilter>().sharedMesh;
        MeshRenderer renderer = part.AddComponent<MeshRenderer>();
        renderer.sharedMaterials = source.GetComponent<MeshRenderer>().sharedMaterials;
        return renderer;
    }
}

// The Skywell tender stows in a faired ventral keel (Artwork/skywell_pod.py) instead of the kit's open deck frame.
// Only the tender drone and its tether are drawn. The kit slides the drone straight aft before dropping it, so the
// keel's aft ramp door folds down while the drone is off its stow point and it rolls out over it.
internal sealed class MegaplaneSkywellPod : MonoBehaviour
{
    internal const string Resource = "BoscaliSummer.Megaplane.megaplane.skywell.gz";
    // The drone's tail reaches the door ~0.6 s after it starts to slide, so the door opens faster than it closes.
    private const float RampOpen = -95f, OpenSeconds = .45f, CloseSeconds = 1.2f, OutDistance = .12f, Rescan = 1f;

    internal static string Probe { get; private set; } = "none";

    private Transform ramp, tender;
    private Quaternion rampRest;
    private Vector3 tenderRest;
    private float open, nextScan;

    internal static void Build(Transform anchor, int layer, Renderer[] palette)
    {
        Load(anchor, layer, palette);
        anchor.gameObject.AddComponent<MegaplaneSkywellPod>();
    }

    // Found here, not at build: private fields set on the template are not copied to spawned aircraft.
    private void Awake()
    {
        ramp = transform.Find("SkywellPod/SkywellRamp");
        if (ramp != null) rampRest = ramp.localRotation;
    }

    private void LateUpdate()
    {
        if (Time.time >= nextScan) Scan();
        // The kit slides its deck, with the drone on it, before the drone leaves it: measured in the anchor frame.
        bool outside = tender != null && (transform.InverseTransformPoint(tender.position) - tenderRest).magnitude > OutDistance;
        open = Mathf.MoveTowards(open, outside ? 1f : 0f, Time.deltaTime / (outside ? OpenSeconds : CloseSeconds));
        if (ramp != null) ramp.localRotation = rampRest * Quaternion.AngleAxis(RampOpen * Mathf.SmoothStep(0f, 1f, open), Vector3.right);
    }

    // The kit is fitted after spawn and swapped on rearm, so it is looked for again every second.
    private void Scan()
    {
        nextScan = Time.time + Rescan;
        Transform found = null;
        foreach (Transform t in GetComponentsInChildren<Transform>(true))
            if (t.name == "Tender") { found = t; break; }
        if (found == null) { tender = null; return; }
        foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
            if (r.enabled && !r.transform.IsChildOf(found) && !r.name.StartsWith("Skywell")) r.enabled = false;
        if (found == tender) return;
        tender = found;
        tenderRest = transform.InverseTransformPoint(tender.position);
        Bounds b = LocalBounds(tender);
        Probe = $"tender rest {tenderRest.x:F2},{tenderRest.y:F2},{tenderRest.z:F2} bounds {b.min.x:F2}..{b.max.x:F2} / {b.min.y:F2}..{b.max.y:F2} / {b.min.z:F2}..{b.max.z:F2}";
        Debug.Log("[Megaplane] skywell pod: " + Probe);
    }

    private Bounds LocalBounds(Transform root)
    {
        var b = new Bounds(transform.InverseTransformPoint(root.position), Vector3.zero);
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
        {
            Bounds w = r.bounds;
            for (int i = 0; i < 8; i++)
                b.Encapsulate(transform.InverseTransformPoint(new Vector3((i & 1) == 0 ? w.min.x : w.max.x, (i & 2) == 0 ? w.min.y : w.max.y, (i & 4) == 0 ? w.min.z : w.max.z)));
        }
        return b;
    }

    // BSMP v2, the stream export_bsmp.write_model writes; node positions are relative to the parent, the root sits on the anchor.
    private static void Load(Transform anchor, int layer, Renderer[] palette)
    {
        using Stream stream = AssetStore.Open(Resource);
        if (stream == null) { Debug.LogWarning("[Megaplane] skywell pod art missing: " + Resource); return; }
        var memory = new MemoryStream();
        using (var zipped = new GZipStream(stream, CompressionMode.Decompress)) zipped.CopyTo(memory);
        memory.Position = 0;
        using var input = new BinaryReader(memory);
        if (input.ReadInt32() != 0x504D5342 || input.ReadInt32() != 2) throw new InvalidDataException("Invalid Skywell pod mesh.");
        var known = new Dictionary<string, Material>();
        for (int i = 0; i < palette.Length; i++)
        {
            Material[] mats = palette[i].sharedMaterials;
            for (int m = 0; m < mats.Length; m++)
            {
                Material mat = mats[m];
                if (mat == null) continue;
                string key = mat.name.Replace(" (Instance)", "");
                if (!known.ContainsKey(key)) known.Add(key, mat);
            }
        }
        var materials = new Material[input.ReadInt32()];
        for (int i = 0; i < materials.Length; i++)
        {
            string name = input.ReadString();
            var color = new Color(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
            float metallic = input.ReadSingle(), smoothness = input.ReadSingle();
            input.ReadSingle();
            input.ReadBoolean();
            materials[i] = known.TryGetValue(name, out Material m) ? m : Fallback(name, color.gamma, metallic, smoothness);
        }
        var nodes = new List<Transform>();
        int count = input.ReadInt32();
        for (int n = 0; n < count; n++)
        {
            var go = new GameObject(input.ReadString()) { layer = layer };
            int parent = input.ReadInt32();
            go.transform.SetParent(parent < 0 ? anchor : nodes[parent], false);
            go.transform.localPosition = parent < 0 ? Vector3.zero : new Vector3(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
            if (parent < 0) input.ReadBytes(12);
            nodes.Add(go.transform);
            int vertices = input.ReadInt32();
            if (vertices == 0) continue;
            var points = new Vector3[vertices];
            var normals = new Vector3[vertices];
            var uv = new Vector2[vertices];
            for (int i = 0; i < vertices; i++)
            {
                points[i] = new Vector3(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
                normals[i] = new Vector3(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
                uv[i] = new Vector2(input.ReadSingle(), input.ReadSingle());
            }
            var mesh = new Mesh
            {
                name = "BS_Megaplane_" + go.name,
                indexFormat = vertices <= ushort.MaxValue ? IndexFormat.UInt16 : IndexFormat.UInt32,
                vertices = points, normals = normals, uv = uv,
            };
            int subs = input.ReadInt32();
            mesh.subMeshCount = subs;
            var used = new Material[subs];
            for (int s = 0; s < subs; s++)
            {
                used[s] = materials[input.ReadInt32()];
                var tris = new int[input.ReadInt32()];
                for (int i = 0; i < tris.Length; i++) tris[i] = input.ReadInt32();
                mesh.SetTriangles(tris, s, false);
            }
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = used;
        }
    }

    private static Material Fallback(string name, Color color, float metallic, float smoothness)
    {
        var material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name, color = color };
        if (material.HasProperty(ShaderIds.BaseColor)) material.SetColor(ShaderIds.BaseColor, color);
        if (material.HasProperty(ShaderIds.Metallic)) material.SetFloat(ShaderIds.Metallic, metallic);
        if (material.HasProperty(ShaderIds.Smoothness)) material.SetFloat(ShaderIds.Smoothness, smoothness);
        return material;
    }
}
