using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Effects.Immersion;
using BoscaliSummer.Features.Airframes.Domain;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>
/// Puts the giant fly and its rider in place of the donor aircraft's skin when the Gigafly is built, seats the camera at
/// the rider's eye and swaps the engine sound for a buzz.
/// </summary>
internal static class GigaflyVisuals
{
    private const string Resource = "BoscaliSummer.Gigafly.gigafly.bundle";
    private const string Chitin = "Gigafly_Chitin";
    private const int MaxBytes = 256 * 1024 * 1024;
    private static GameObject body, bottle;
    private static Material bdf, pala;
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
        // Keep the bundle's authored monochrome PBR materials on the game's native URP/Lit shader:
        // Boscali/Giga lacked a DepthOnly pass (letting clouds draw over the airframe) and stripped normal/metallic detail.
        body = bundle.LoadAsset<GameObject>("BS_Gigafly");
        if (body != null) { AssetStore.UseGameShaders(body); VerifyMaterialBindings(body); }
        bottle = bundle.LoadAsset<GameObject>("SoyBottle");
        if (bottle != null) { AssetStore.UseGameShaders(bottle); VerifyMaterialBindings(bottle); }
        bdf = bundle.LoadAsset<Material>(Chitin);
        if (bdf != null) AssetStore.UseGameShader(bdf);
        pala = bundle.LoadAsset<Material>(Chitin + "_PALA");
        if (pala != null) AssetStore.UseGameShader(pala);
        Debug.Log("[Gigafly] gigafly.bundle: body " + (body != null) + ", bottle " + (bottle != null) + " (native URP/Lit)");
    }

    // Ensures authored wing membranes stay strictly alpha-blended double-sided and Gigastare eyes keep monochrome emission
    // after AssetStore swaps bundle shaders for the game's native URP/Lit instance.
    private static void VerifyMaterialBindings(GameObject root)
    {
        if (root == null) return;
        foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer == null) continue;
            Material[] mats = renderer.sharedMaterials;
            if (mats == null) continue;
            for (int i = 0; i < mats.Length; i++)
            {
                Material m = mats[i];
                if (m == null) continue;
                string name = m.name;
                if (string.Equals(name, "Gigafly_Wing", StringComparison.Ordinal) ||
                    string.Equals(name, "Gigafly_Wing_Blur", StringComparison.Ordinal))
                {
                    m.SetFloat(ShaderIds.Surface, 1f);
                    m.SetFloat(ShaderIds.Blend, 0f);
                    m.SetFloat(ShaderIds.SrcBlend, (float)BlendMode.SrcAlpha);
                    m.SetFloat(ShaderIds.DstBlend, (float)BlendMode.OneMinusSrcAlpha);
                    m.SetFloat(ShaderIds.ZWrite, 0f);
                    m.SetFloat(ShaderIds.Cull, 0f);
                    m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                    m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                    m.SetOverrideTag("RenderType", "Transparent");
                    m.renderQueue = (int)RenderQueue.Transparent;
                }
                else if (string.Equals(name, "Gigastare_Emissive", StringComparison.Ordinal))
                {
                    m.EnableKeyword("_EMISSION");
                    m.DisableKeyword("_NORMALMAP");
                    if (m.HasProperty(ShaderIds.EmissionColor))
                    {
                        Color em = m.GetColor(ShaderIds.EmissionColor);
                        float lum = Mathf.Max(em.r, Mathf.Max(em.g, em.b));
                        if (lum < 1f) lum = 3f;
                        m.SetColor(ShaderIds.EmissionColor, new Color(lum, lum, lum, 1f));
                    }
                }
            }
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
            // The Cricket crew and all three landing legs are skinned and have
            // no MeshFilter. Strip only their visual mesh on the cloned aircraft.
            if (renderer is SkinnedMeshRenderer skinned) skinned.sharedMesh = null;
            // Removing the cloned filter mesh also survives native LOD toggles; keep the collision shape.
            if (renderer.TryGetComponent(out MeshFilter filter))
            {
                renderer.TryGetComponent(out MeshCollider collider);
                Mesh shape = collider != null ? collider.sharedMesh : null;
                filter.sharedMesh = null;
                if (collider != null && collider.sharedMesh != shape) collider.sharedMesh = shape;
            }
        }

        foreach (LODGroup donor in root.GetComponentsInChildren<LODGroup>(true)) Object.DestroyImmediate(donor);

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
        // The eye sits just ahead of the brow. Free look must clear the rider's
        // head at both LODs, while the torso, reins and fly remain in view.
        if (nodes.TryGetValue("CamPoint", out Transform eye) &&
            nodes.TryGetValue("BS_Gigafly_Rider_Head", out Transform head))
        {
            var exterior = new List<Renderer>(aircraft.exteriorRenderers ?? Array.Empty<Renderer>());
            exterior.AddRange(head.GetComponentsInChildren<MeshRenderer>(true));
            aircraft.exteriorRenderers = exterior.ToArray();
            // The donor cockpit has an independently interpolated rigidbody.
            // Keep the eye on the rider instead of copying its position once.
            aircraft.cockpitViewPoint = eye;
            if (!eye.TryGetComponent(out CockpitSeatControls seat)) seat = eye.gameObject.AddComponent<CockpitSeatControls>();
            seat.hasAuthoredBody = true;
        }
        // Keep BS_Gigafly_Soybomb (+ _LOD) active as the permanent belly JSID-500 Sloplent missile canister pod.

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
        aircraft.gameObject.AddComponent<GigaflyLiverySwapper>();
        return nodes;
    }

    internal static void Dress(GameObject fly, int side)
    {
        Material wear = side == 1 ? pala : bdf;
        if (wear == null) return;
        foreach (Renderer r in fly.GetComponentsInChildren<Renderer>(true))
        {
            Material[] all = r.sharedMaterials;
            int at = Array.FindIndex(all, m => m != null && m.name.StartsWith(Chitin, StringComparison.Ordinal));
            if (at < 0) continue;
            for (int i = at; i < all.Length; i++)
                if (all[i] != null && all[i].name.StartsWith(Chitin, StringComparison.Ordinal)) all[i] = wear;
            r.sharedMaterials = all;
        }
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
        {
            jet.interiorSpoolSound = jet.exteriorSpoolSound = buzz;
            if (jet.turbineSpoolAudio != null) jet.turbineSpoolAudio.clip = buzz;
        }
        // shortcut: 0.35 plays jet roar from the aircraft's own exhaust sources, not per nozzle, so that roar is not buzzed;
        // fine for the turboprop COIN donor, buzz Aircraft.exhaustAir* too if the Gigafly ever moves to a jet donor.
    }

    internal static void Release()
    {
        AssetStore.ReleaseBundle(Resource, true);
        body = bottle = null;
        bdf = pala = null;
        loaded = false;
    }
}

// The rigid membranes and their swept blur sectors share the FBX hinge and stroke axis.
internal sealed class GigaflyWings : MonoBehaviour
{
    private const float BeatHz = 22f, Sweep = 26f, FlatOut = 40f;
    private static readonly Vector3 StrokeAxis = new Vector3(0f, .25f, 1f).normalized;
    [SerializeField] private Transform[] wings, hinges;
    [SerializeField] private Vector3[] restPositions;
    [SerializeField] private Quaternion[] restRotations;
    [SerializeField] private Renderer[] slow, blur;
    [SerializeField] private Transform downwash, thrustL, thrustR;
    private Aircraft aircraft;
    private AircraftThrustFx thrustFx;
    private MaterialPropertyBlock opacity;
    private float stroke, phase, lastMix = -1f;
    private bool hadThrustShutdown;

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
        // URP's opaque shadow pass ignores membrane alpha and casts the entire swept volume.
        foreach (Renderer r in slowList) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        foreach (Renderer r in blurList)
        {
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.enabled = false;
        }
        GigaflyWings flap = root.gameObject.AddComponent<GigaflyWings>();
        flap.wings = wingList.ToArray();
        flap.hinges = hingeList.ToArray();
        flap.restPositions = wingList.ConvertAll(w => w.localPosition).ToArray();
        flap.restRotations = wingList.ConvertAll(w => w.localRotation).ToArray();
        flap.slow = slowList.ToArray();
        flap.blur = blurList.ToArray();
        nodes.TryGetValue("downwash", out flap.downwash);
        nodes.TryGetValue("thrust_direction_L", out flap.thrustL);
        nodes.TryGetValue("thrust_direction_R", out flap.thrustR);
    }

    private void Awake()
    {
        aircraft = GetComponent<Aircraft>();
        opacity = new MaterialPropertyBlock();
    }

    // Install standardized monochrome bio-downwash rings on live spawned instances only (AircraftThrustFx rigs are runtime-only).
    private void Start()
    {
        if (aircraft == null || Application.isBatchMode || GameManager.IsHeadless) return;
        var specs = new List<AircraftThrustEmitterSpec>(3);
        // Orient local -Z straight down (-Y in aircraft frame) regardless of FBX empty orientation.
        Quaternion flatDownWorld = transform.rotation * Quaternion.Euler(-90f, 0f, 0f);
        if (downwash != null)
        {
            AircraftThrustProfile bodyWash = AircraftThrustProfile.ForPreset(AircraftThrustPreset.ElectricTiltDuct)
                .WithMonochrome()
                .WithPlumeEnabled(false, false, false, false)
                .WithWashRing(true, 2.2f);
            Quaternion localRot = Quaternion.Inverse(downwash.rotation) * flatDownWorld;
            specs.Add(AircraftThrustEmitterSpec.Create(downwash, bodyWash, groupId: 0, scale: 1f, localRotation: localRot));
        }
        if (thrustL != null)
        {
            AircraftThrustProfile wingWash = AircraftThrustProfile.ForPreset(AircraftThrustPreset.ElectricTiltDuct)
                .WithMonochrome()
                .WithPlumeEnabled(false, false, false, false)
                .WithWashRing(true, 1.45f);
            Quaternion localRot = Quaternion.Inverse(thrustL.rotation) * flatDownWorld;
            specs.Add(AircraftThrustEmitterSpec.Create(thrustL, wingWash, groupId: 0, scale: 1f, localRotation: localRot));
        }
        if (thrustR != null)
        {
            AircraftThrustProfile wingWash = AircraftThrustProfile.ForPreset(AircraftThrustPreset.ElectricTiltDuct)
                .WithMonochrome()
                .WithPlumeEnabled(false, false, false, false)
                .WithWashRing(true, 1.45f);
            Quaternion localRot = Quaternion.Inverse(thrustR.rotation) * flatDownWorld;
            specs.Add(AircraftThrustEmitterSpec.Create(thrustR, wingWash, groupId: 0, scale: 1f, localRotation: localRot));
        }
        if (specs.Count > 0)
            thrustFx = AircraftThrustFx.Install(aircraft, specs.ToArray(), autoSampleThrottle: false);
    }

    private void Fade(Renderer[] renderers, float alpha)
    {
        foreach (Renderer r in renderers)
        {
            if (r == null) continue;
            r.enabled = alpha > 0f;
            if (alpha <= 0f) continue;
            r.GetPropertyBlock(opacity);
            opacity.SetColor(ShaderIds.BaseColor, new Color(1f, 1f, 1f, alpha));
            r.SetPropertyBlock(opacity);
        }
    }

    private void LateUpdate()
    {
        if (aircraft == null) return;
        ControlInputs input = aircraft.GetInputs();
        float throttle = input != null ? input.throttle : 0f;
        float drive = aircraft.disabled ? 0f : Mathf.Clamp01(Mathf.Max(throttle, aircraft.speed / FlatOut));
        float dt = Time.deltaTime;
        stroke = Mathf.MoveTowards(stroke, drive, Mathf.Min(3f * dt, .06f));
        if (thrustFx != null)
        {
            bool dead = aircraft.disabled;
            if (dead != hadThrustShutdown)
            {
                thrustFx.SetShutdown(dead);
                hadThrustShutdown = dead;
            }
            float washDrive = dead ? 0f : Mathf.Clamp01(stroke);
            thrustFx.SetGroup(0, new AircraftThrustInput(
                throttle: washDrive,
                afterburner: 0f,
                rpmRatio: washDrive,
                airDensity: 0f,
                suppression: 1f,
                powerFactor: dead ? 0f : 1f,
                isShutDown: dead));
        }
        float mix = blur.Length == 0 ? 0f : Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.4f, .7f, stroke));
        if (mix != lastMix)
        {
            Fade(slow, 1f - mix);
            Fade(blur, mix);
            lastMix = mix;
        }
        if (mix >= 1f) return;
        phase = Mathf.Repeat(phase + Mathf.Min(BeatHz * stroke * dt, .22f), 1f);
        float angle = stroke * Sweep * Mathf.Sin(phase * 2f * Mathf.PI);
        Vector3 axis = transform.TransformDirection(StrokeAxis);
        for (int i = 0; i < wings.Length; i++)
        {
            Transform wing = wings[i], hinge = hinges[i];
            if (wing == null || hinge == null) continue;
            wing.SetLocalPositionAndRotation(restPositions[i], restRotations[i]);
            float side = Mathf.Sign(transform.InverseTransformPoint(hinge.position).x);
            wing.RotateAround(hinge.position, axis, side * angle);
        }
    }
}

/// <summary>The fly's chitin in the colours of its side: it has no skin shader, so the material changes.</summary>
internal sealed class GigaflyLiverySwapper : AirframeLiverySwapper<int>
{
    protected override int ResolveKind(string factionName, string liveryName) => Fs83Visuals.ResolveLiveryIndex(factionName, null);
    protected override Texture2D ResolveTexture(int kind) => null;
    protected override void OnFallbackPaint(int kind) => GigaflyVisuals.Dress(gameObject, kind);
}
