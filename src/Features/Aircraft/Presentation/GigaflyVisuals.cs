using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

internal static class GigaflyVisuals
{
    private const string Resource = "BoscaliSummer.Gigafly.gigafly.bundle";
    private const int MaxBytes = 256 * 1024 * 1024;
    private static GameObject body, bottle;
    private static bool loaded;

    internal static GameObject Bottle { get { Load(); return bottle; } }

    private static void Load()
    {
        if (loaded) return;
        loaded = true;
        AssetBundle bundle = AssetStore.Bundle(Resource, MaxBytes);
        if (bundle == null)
        {
            Debug.LogWarning("[Gigafly] gigafly.bundle is not embedded; the Gigafly flies with its donor art.");
            return;
        }
        Shader giga = AssetStore.Shader(Resource, "Boscali/Giga", MaxBytes);
        var done = new HashSet<Material>();
        foreach (GameObject go in bundle.LoadAllAssets<GameObject>())
        {
            AssetStore.UseGameShaders(go);
            if (giga != null) Gigafy(go, giga, done);
            if (go.name == "BS_Gigafly") body = go;
            else if (go.name == "SoyBottle") bottle = go;
        }
        Debug.Log("[Gigafly] gigafly.bundle: body " + (body != null) + ", bottle " + (bottle != null) + ", giga shader " + (giga != null));
    }

    // Opaque bundle materials move to Boscali/Giga; translucent wings keep URP/Lit. The bundle owns them, so once is enough.
    private static void Gigafy(GameObject go, Shader giga, HashSet<Material> done)
    {
        foreach (Renderer renderer in go.GetComponentsInChildren<Renderer>(true))
            foreach (Material m in renderer.sharedMaterials)
            {
                if (m == null || !done.Add(m) || m.renderQueue >= 2450) continue;
                Texture albedo = m.HasProperty("_BaseMap") ? m.GetTexture("_BaseMap") : m.HasProperty("_MainTex") ? m.mainTexture : null;
                Color tint = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : m.HasProperty("_Color") ? m.color : Color.white;
                m.shader = giga;
                m.SetTexture("_MainTex", albedo);
                m.SetColor("_Color", tint);
                m.SetFloat("_Strength", 1f);
            }
    }

    // Hides the donor skin (colliders and AeroParts keep flying it), seats the fly at ground height
    // and returns the art's nodes by name. Empty when the bundle is missing.
    internal static Dictionary<string, Transform> Install(Aircraft aircraft, AircraftDefinition definition)
    {
        var nodes = new Dictionary<string, Transform>();
        Load();
        if (body == null) return nodes;
        Transform root = aircraft.transform;
        foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            // Particles, trails and gun flashes stay native.
            if (!(renderer is MeshRenderer || renderer is SkinnedMeshRenderer) || renderer.GetComponentInParent<Weapon>(true) != null) continue;
            renderer.forceRenderingOff = true;
            // Removing the cloned filter mesh also survives native LOD toggles; keep the collision shape.
            if (renderer.TryGetComponent(out MeshFilter filter))
            {
                renderer.TryGetComponent(out MeshCollider collider);
                Mesh shape = collider != null ? collider.sharedMesh : null;
                filter.sharedMesh = null;
                if (collider != null && collider.sharedMesh != shape) collider.sharedMesh = shape;
            }
        }

        GameObject art = Object.Instantiate(body, root, false);
        art.name = "GigaflyArt";
        art.transform.localPosition = new Vector3(0f, -definition.spawnOffset.y, 0f);
        foreach (Transform t in art.GetComponentsInChildren<Transform>(true))
        {
            t.gameObject.layer = root.gameObject.layer;
            if (!nodes.ContainsKey(t.name)) nodes.Add(t.name, t);
        }
        // The FBX nose is +Y in Blender; if the import landed it backwards, turn it round.
        if (nodes.TryGetValue("GunPosition", out Transform gun) && root.InverseTransformPoint(gun.position).z < 0f)
            art.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
        // The donor's colliders carry flight and damage; the art's hulls would only fight them.
        foreach (Collider collider in art.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(collider);
        foreach (Renderer renderer in art.GetComponentsInChildren<Renderer>(true))
            if (renderer.name.EndsWith("_Collider", StringComparison.Ordinal)) renderer.enabled = false;
        // The bottle store replaces the static belly bomb.
        foreach (string name in new[] { "BS_Gigafly_Soybomb", "BS_Gigafly_Soybomb_LOD" })
            if (nodes.TryGetValue(name, out Transform bomb)) bomb.gameObject.SetActive(false);

        Bounds bounds = Measure(root, art.transform, out var near, out var far);
        if (art.GetComponentInChildren<LODGroup>(true) == null && far.Count > 0)
        {
            LODGroup lod = art.AddComponent<LODGroup>();
            lod.SetLODs(new[] { new LOD(.05f, near.ToArray()), new LOD(.001f, far.ToArray()) });
            lod.RecalculateBounds();
        }
        if (bounds.size != Vector3.zero)
        {
            definition.length = bounds.size.z;
            definition.width = bounds.size.x;
            definition.height = bounds.max.y - Mathf.Min(bounds.min.y, -definition.spawnOffset.y);
        }
        GigaflyWings.Install(root, nodes);
        return nodes;
    }

    // Aircraft-space bounds of the full-detail skin; also sorts renderers into LOD0 and *_LOD.
    private static Bounds Measure(Transform root, Transform art, out List<Renderer> near, out List<Renderer> far)
    {
        near = new List<Renderer>();
        far = new List<Renderer>();
        Bounds bounds = default;
        bool any = false;
        foreach (MeshFilter filter in art.GetComponentsInChildren<MeshFilter>(true))
        {
            string name = filter.name;
            if (filter.sharedMesh == null || name.EndsWith("_Collider", StringComparison.Ordinal) ||
                !filter.TryGetComponent(out Renderer renderer) || !filter.gameObject.activeSelf) continue;
            if (name.EndsWith("_LOD", StringComparison.Ordinal)) { far.Add(renderer); continue; }
            near.Add(renderer);
            if (name.IndexOf("Blur", StringComparison.Ordinal) >= 0) continue;
            Matrix4x4 toRoot = root.worldToLocalMatrix * filter.transform.localToWorldMatrix;
            Bounds mesh = filter.sharedMesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = mesh.center + Vector3.Scale(mesh.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                Vector3 p = toRoot.MultiplyPoint3x4(corner);
                if (any) bounds.Encapsulate(p);
                else { bounds = new Bounds(p, Vector3.zero); any = true; }
            }
        }
        return bounds;
    }

    // The game keeps driving pitch and volume from RPM and throttle; only the recording changes.
    internal static void UseBuzz(Aircraft aircraft)
    {
        AudioClip buzz = SfxClips.Get("gigafly-buzz");
        if (buzz == null) return;
        foreach (ConstantSpeedProp prop in aircraft.GetComponentsInChildren<ConstantSpeedProp>(true))
        {
            prop.interiorSound = prop.exteriorSound = buzz;
            if (prop.propAudio != null) prop.propAudio.clip = buzz;
        }
        foreach (PropFan fan in aircraft.GetComponentsInChildren<PropFan>(true))
        {
            fan.interiorSound = fan.exteriorSound = buzz;
            if (fan.source != null) fan.source.clip = buzz;
        }
        foreach (TurbineEngine turbine in aircraft.GetComponentsInChildren<TurbineEngine>(true))
            if (turbine.TryGetComponent(out AudioSource source)) source.clip = buzz;
        foreach (Turbojet jet in aircraft.GetComponentsInChildren<Turbojet>(true))
            if (jet.turbineAudio != null) jet.turbineAudio.clip = buzz;
        foreach (JetNozzle nozzle in aircraft.GetComponentsInChildren<JetNozzle>(true))
            if (nozzle.thrustAudio != null) nozzle.thrustAudio.clip = buzz;
    }

    internal static void Release()
    {
        AssetStore.ReleaseBundle(Resource, true);
        body = bottle = null;
        loaded = false;
    }
}

// Rigid FBX, no rig: flap the wing meshes about their hinges and swap to the blur fans at speed.
internal sealed class GigaflyWings : MonoBehaviour
{
    private const float BeatHz = 22f, Sweep = 26f, FlatOut = 40f;
    [SerializeField] private Transform[] wings, hinges;
    [SerializeField] private Vector3[] restPositions;
    [SerializeField] private Quaternion[] restRotations;
    [SerializeField] private Renderer[] slow, blur;
    private Aircraft aircraft;
    private bool? fast;

    internal static void Install(Transform root, Dictionary<string, Transform> nodes)
    {
        var wingList = new List<Transform>();
        var hingeList = new List<Transform>();
        var slowList = new List<Renderer>();
        var blurList = new List<Renderer>();
        foreach (string side in new[] { "L", "R" })
        {
            if (nodes.TryGetValue("Wing_" + side + "_Blur", out Transform fan)) blurList.AddRange(fan.GetComponentsInChildren<Renderer>(true));
            if (!nodes.TryGetValue("WingHinge_" + side, out Transform hinge)) continue;
            foreach (string name in new[] { "BS_Gigafly_Wing_" + side, "BS_Gigafly_Wing_" + side + "_LOD" })
            {
                if (!nodes.TryGetValue(name, out Transform wing) || wingList.Exists(w => wing.IsChildOf(w))) continue;
                wingList.Add(wing);
                hingeList.Add(hinge);
                foreach (Renderer r in wing.GetComponentsInChildren<Renderer>(true))
                    if (!blurList.Contains(r)) slowList.Add(r);
            }
        }
        if (wingList.Count == 0) return;
        foreach (Renderer r in blurList) r.enabled = false;
        GigaflyWings flap = root.gameObject.AddComponent<GigaflyWings>();
        flap.wings = wingList.ToArray();
        flap.hinges = hingeList.ToArray();
        flap.restPositions = wingList.ConvertAll(w => w.localPosition).ToArray();
        flap.restRotations = wingList.ConvertAll(w => w.localRotation).ToArray();
        flap.slow = slowList.ToArray();
        flap.blur = blurList.ToArray();
    }

    private void Awake() => aircraft = GetComponent<Aircraft>();

    private void LateUpdate()
    {
        if (aircraft == null) return;
        ControlInputs input = aircraft.GetInputs();
        float throttle = input != null ? input.throttle : 0f;
        float drive = aircraft.disabled ? 0f : Mathf.Clamp01(Mathf.Max(throttle, aircraft.speed / FlatOut));
        bool flatOut = drive > .65f;
        if (fast != flatOut)
        {
            fast = flatOut;
            foreach (Renderer r in slow) if (r != null) r.enabled = !flatOut;
            foreach (Renderer r in blur) if (r != null) r.enabled = flatOut;
        }
        float angle = drive * Sweep * Mathf.Sin(Time.time * BeatHz * 2f * Mathf.PI);
        for (int i = 0; i < wings.Length; i++)
        {
            Transform wing = wings[i], hinge = hinges[i];
            if (wing == null || hinge == null) continue;
            wing.SetLocalPositionAndRotation(restPositions[i], restRotations[i]);
            float side = Mathf.Sign(transform.InverseTransformPoint(hinge.position).x);
            wing.RotateAround(hinge.position, transform.forward, side * angle);
        }
    }
}
