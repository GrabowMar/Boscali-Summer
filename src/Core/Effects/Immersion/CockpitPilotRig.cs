using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace BoscaliSummer.Core.Effects.Immersion;

internal static class PilotAssets
{
    private const string Resource = "BoscaliSummer.Immersion.pilot.bundle";
    private const string ModelsResource = "BoscaliSummer.Immersion.pilot-models.bundle";
    private static readonly string[] Suffixes = { "", "-recon", "-rescue", "-nightops" };
    private static readonly Mesh[] firstPerson = new Mesh[4];
    private static readonly Texture2D[] bodyAlbedo = new Texture2D[4];
    private static Texture2D bodyNormal, bodyMask;
    private static Texture2D boardAlbedo, boardNormal, boardMask;
    private static Shader ink;
    private static bool artAttempted;

    internal static Shader GetBody() => AssetStore.Shader(Resource, "Boscali/PilotBody", 4 * 1024 * 1024);
    internal static Shader GetReflection() => AssetStore.Shader(Resource, "Boscali/PilotCanopyReflection", 4 * 1024 * 1024);
    internal static Shader GetVisor() => AssetStore.Shader(Resource, "Boscali/VisorOverlay", 4 * 1024 * 1024);

    internal static Shader GetKneeboardInk()
    {
        LoadArt();
        return ink;
    }

    internal static Mesh GetFirstPersonMesh(PilotModelStyle style = PilotModelStyle.Standard)
    {
        LoadArt();
        Mesh mesh = firstPerson[Index(style)];
        return mesh != null ? mesh : firstPerson[0];
    }

    internal static bool GetBodyTextures(out Texture2D albedo, out Texture2D normal, out Texture2D mask)
        => GetBodyTextures(PilotModelStyle.Standard, out albedo, out normal, out mask);

    internal static bool GetBodyTextures(PilotModelStyle style, out Texture2D albedo, out Texture2D normal, out Texture2D mask)
    {
        LoadArt();
        albedo = bodyAlbedo[Index(style)];
        if (albedo == null) albedo = bodyAlbedo[0];
        normal = bodyNormal;
        mask = bodyMask;
        return albedo != null && normal != null && mask != null;
    }

    internal static bool GetKneeboardTextures(out Texture2D albedo, out Texture2D normal, out Texture2D mask)
    {
        LoadArt();
        albedo = boardAlbedo;
        normal = boardNormal;
        mask = boardMask;
        return albedo != null && normal != null && mask != null;
    }

    internal static void Release()
    {
        AssetStore.ReleaseBundle(Resource, true);
        AssetStore.ReleaseBundle(ModelsResource, true);
        ClearArt();
        artAttempted = false;
    }

    private static int Index(PilotModelStyle style) => (uint)style < 4 ? (int)style : 0;

    private static void ClearArt()
    {
        Array.Clear(firstPerson, 0, firstPerson.Length);
        Array.Clear(bodyAlbedo, 0, bodyAlbedo.Length);
        bodyNormal = bodyMask = null;
        boardAlbedo = boardNormal = boardMask = null;
        ink = null;
    }

    private static void LoadArt()
    {
        if (artAttempted) return;
        artAttempted = true;
        try
        {
            AssetBundle bundle = AssetStore.Bundle(Resource, 4 * 1024 * 1024);
            AssetBundle models = null;
            try
            {
                models = AssetStore.Bundle(ModelsResource, 24 * 1024 * 1024);
                if (models != null) ReadArt(models);
            }
            catch (Exception ex)
            {
                ModLog.WarnOnce("CockpitPilotRig.ModelsArt", ex);
                ClearArt();
                AssetStore.ReleaseBundle(ModelsResource, true);
                models = null;
            }
            if (models == null && bundle != null)
            {
                try { ReadArt(bundle); }
                catch (Exception ex) { ModLog.WarnOnce("CockpitPilotRig.FallbackArt", ex); ClearArt(); }
            }
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("CockpitPilotRig.LoadArt", ex);
            Release();
            artAttempted = true;
        }
    }

    private static void ReadArt(AssetBundle art)
    {
        for (int i = 0; i < firstPerson.Length; i++)
        {
            Mesh mesh = art.LoadAsset<Mesh>("assets/pilotshader/pilot-first-person" + Suffixes[i] + ".asset");
            if (mesh != null && mesh.vertexCount <= 50000 && mesh.subMeshCount == 1) firstPerson[i] = mesh;
            string textureSuffix = Suffixes[i].Replace('-', '_');
            bodyAlbedo[i] = art.LoadAsset<Texture2D>("assets/pilotshader/body/pilot_albedo" + textureSuffix + ".png");
        }
        bodyNormal = art.LoadAsset<Texture2D>("assets/pilotshader/body/pilot_normal.png");
        bodyMask = art.LoadAsset<Texture2D>("assets/pilotshader/body/pilot_mask.png");
        boardAlbedo = art.LoadAsset<Texture2D>("assets/pilotshader/body/kneeboard_albedo.png");
        boardNormal = art.LoadAsset<Texture2D>("assets/pilotshader/body/kneeboard_normal.png");
        boardMask = art.LoadAsset<Texture2D>("assets/pilotshader/body/kneeboard_mask.png");
        Shader cardInk = art.LoadAsset<Shader>("assets/pilotshader/kneeboardink.shader");
        if (cardInk != null && cardInk.isSupported) ink = cardInk;
    }
}

internal sealed class CockpitPilotRig
{
    private const int MaxNodes = 64;
    internal const float GripReachAllowance = .08f;
    internal const float GripShoulderAllowance = .05f;
    internal const float GripRestAllowance = .20f;
    private readonly Transform[] sources = new Transform[MaxNodes];
    private readonly Transform[] copies = new Transform[MaxNodes];
    private readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();
    private static readonly string[] NativeBoneNames = { "pelvis", "chest", "neck", "head", "upperarm_L", "forearm_L", "hand_L",
        "upperarm_R", "forearm_R", "hand_R", "thigh_R", "shin_R", "foot_R", "thigh_L", "shin_L", "foot_L" };
    private Animator nativeAnimator;
    private SkinnedMeshRenderer nativeRenderer;
    private AnimatorCullingMode originalCulling;
    private ShadowCastingMode nativeShadows;
    private GameObject root;
    private Material material;
    private Material bodyMaterial;
    private SkinnedMeshRenderer firstPerson;
    private Renderer companion;
    private Camera camera;
    private Transform frame, neck, headEnd, rightUpper, rightLower, rightHand, leftUpper, leftLower, leftHand;
    private Transform leftFoot, rightFoot, stick, throttle;
    private Vector3 stickGrip, throttleGrip;
    private Quaternion stickRotation, throttleRotation;
    private int count;
    private float lean, pitchLean, headPitch, headYaw, pedals;
    private float rightArmLength, leftArmLength, stickRestFit, throttleRestFit;
    private bool bodyVisible, hooked, stickOnRight = true;
    internal SkinnedMeshRenderer Renderer { get; private set; }
    internal SkinnedMeshRenderer BodyRenderer => firstPerson != null ? firstPerson : Renderer;
    internal PilotModelStyle Model { get; private set; }
    internal Transform Head { get; private set; }
    internal Transform Chest { get; private set; }
    internal int TransformCount => count;
    internal Material Material => material;
    internal Transform Frame => frame;
    internal bool StickOnRight => stickOnRight;
    internal Transform StickHand => stickOnRight ? rightHand : leftHand;
    internal Transform ThrottleHand => stickOnRight ? leftHand : rightHand;
    internal float StickRestFit => stickRestFit;
    internal float ThrottleRestFit => throttleRestFit;
    internal bool StickBound => stick != null && StickHand != null && (stickOnRight ? rightUpper != null && rightLower != null : leftUpper != null && leftLower != null);
    internal bool ThrottleBound => throttle != null && ThrottleHand != null && (stickOnRight ? leftUpper != null && leftLower != null : rightUpper != null && rightLower != null);
    internal float StickGripError => StickBound ? Vector3.Distance(StickHand.position, stick.TransformPoint(stickGrip)) : -1f;
    internal float ThrottleGripError => ThrottleBound ? Vector3.Distance(ThrottleHand.position, throttle.TransformPoint(throttleGrip)) : -1f;
    internal bool Valid
    {
        get
        {
            if (root == null || Renderer == null || nativeRenderer == null ||
                nativeRenderer.sharedMesh == null || nativeRenderer.sharedMesh != Renderer.sharedMesh || Head == null) return false;
            if (bodyMaterial != null && (firstPerson == null || firstPerson.sharedMesh == null)) return false;
            for (int i = 0; i < count; i++) if (sources[i] == null || copies[i] == null) return false;
            return true;
        }
    }

    internal bool Bind(SkinnedMeshRenderer source, Animator animator, Shader shader, Camera renderCamera)
    {
        Release();
        if (source == null || source.sharedMesh == null || shader == null || !shader.isSupported || renderCamera == null) return false;
        Transform[] bones = source.bones;
        if (bones == null || bones.Length != 16) return false;
        Transform common = source.transform;
        for (int i = 0; i < bones.Length; i++)
        {
            if (bones[i] == null) return false;
            while (common != null && bones[i] != common && !bones[i].IsChildOf(common)) common = common.parent;
            if (common == null) return false;
        }
        root = new GameObject("Boscali.CockpitPilot");
        root.SetActive(false);
        root.transform.SetParent(common.parent, false);
        if (!CopyTree(common, root.transform)) { Release(); return false; }
        Head = Bone("head"); Chest = Bone("chest"); neck = Bone("neck"); headEnd = Bone("head_end");
        rightUpper = Bone("upperarm_R"); rightLower = Bone("forearm_R"); rightHand = Bone("hand_R");
        leftUpper = Bone("upperarm_L"); leftLower = Bone("forearm_L"); leftHand = Bone("hand_L");
        leftFoot = Bone("foot_L"); rightFoot = Bone("foot_R");
        if (Head == null || Chest == null || neck == null) { Release(); return false; }
        Transform rendererNode = Map(source.transform);
        if (rendererNode == null) { Release(); return false; }
        Renderer = rendererNode.gameObject.AddComponent<SkinnedMeshRenderer>();
        Renderer.sharedMesh = source.sharedMesh;
        var copiedBones = new Transform[bones.Length];
        for (int i = 0; i < bones.Length; i++) copiedBones[i] = Map(bones[i]);
        Renderer.bones = copiedBones;
        Renderer.rootBone = Map(source.rootBone);
        Renderer.localBounds = source.localBounds;
        Renderer.updateWhenOffscreen = true;
        Renderer.shadowCastingMode = ShadowCastingMode.Off;
        Renderer.receiveShadows = false;
        Renderer.lightProbeUsage = LightProbeUsage.Off;
        Renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        material = new Material(shader) { name = "Boscali.PilotBody", hideFlags = HideFlags.HideAndDontSave };
        Material native = source.sharedMaterial;
        BorrowMaterial(native, material);
        Renderer.sharedMaterial = material;
        Mesh closeMesh = PilotAssets.GetFirstPersonMesh();
        if (headEnd != null && Bone("helmetCamPoint") != null && CompatibleMesh(source.sharedMesh, closeMesh, bones))
        {
            var node = new GameObject("FirstPersonBody");
            node.layer = 3;
            node.transform.SetParent(rendererNode, false);
            firstPerson = node.AddComponent<SkinnedMeshRenderer>();
            firstPerson.sharedMesh = closeMesh;
            firstPerson.bones = copiedBones;
            firstPerson.rootBone = Renderer.rootBone;
            firstPerson.localBounds = source.localBounds;
            firstPerson.updateWhenOffscreen = true;
            firstPerson.quality = SkinQuality.Bone4;
            firstPerson.shadowCastingMode = ShadowCastingMode.Off;
            firstPerson.receiveShadows = false;
            firstPerson.lightProbeUsage = LightProbeUsage.Off;
            firstPerson.reflectionProbeUsage = ReflectionProbeUsage.Off;
            bodyMaterial = new Material(shader) { name = "Boscali.FirstPersonBody", hideFlags = HideFlags.HideAndDontSave };
            BorrowMaterial(native, bodyMaterial);
            if (PilotAssets.GetBodyTextures(out Texture2D albedo, out Texture2D normalMap, out Texture2D maskMap))
                OwnMaterial(bodyMaterial, albedo, normalMap, maskMap);
            bodyMaterial.SetFloat(ShaderIds.HeadMaskMode, 0);
            firstPerson.sharedMaterial = bodyMaterial;
        }
        nativeRenderer = source;
        nativeShadows = source.shadowCastingMode;
        camera = renderCamera;
        frame = common.parent != null ? common.parent : common;
        nativeAnimator = animator;
        if (nativeAnimator != null)
        {
            originalCulling = nativeAnimator.cullingMode;
            nativeAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        }
        RenderPipelineManager.beginCameraRendering += OnBeginCamera;
        Camera.onPreCull += OnPreCull;
        hooked = true;
        SetBodyVisible(true);
        root.SetActive(true);
        CopySeatedPose();
        rightArmLength = ArmLength(rightUpper, rightLower, rightHand);
        leftArmLength = ArmLength(leftUpper, leftLower, leftHand);
        UpdateHeadMask();
        return true;
    }

    private static bool CompatibleMesh(Mesh source, Mesh replacement, Transform[] bones)
    {
        if (source == null || replacement == null || source.name != "pilot" || source.vertexCount != 3814 ||
            replacement.subMeshCount != 1 || bones.Length != NativeBoneNames.Length) return false;
        for (int i = 0; i < bones.Length; i++) if (bones[i].name != NativeBoneNames[i]) return false;

        Matrix4x4[] original = source.bindposes, derived = replacement.bindposes;
        if (original.Length != 16 || derived.Length != 16) return false;
        for (int i = 0; i < 16; i++)
            for (int element = 0; element < 16; element++)
                if (Mathf.Abs(original[i][element] - derived[i][element]) > .00001f) return false;
        return true;
    }

    internal void SetModel(PilotModelStyle style)
    {
        if ((uint)style >= 4) style = PilotModelStyle.Standard;
        if (Model == style || firstPerson == null || bodyMaterial == null || nativeRenderer == null) return;
        Mesh mesh = PilotAssets.GetFirstPersonMesh(style);
        if (!CompatibleMesh(nativeRenderer.sharedMesh, mesh, nativeRenderer.bones) ||
            !PilotAssets.GetBodyTextures(style, out Texture2D albedo, out Texture2D normal, out Texture2D mask)) return;
        firstPerson.sharedMesh = mesh;
        OwnMaterial(bodyMaterial, albedo, normal, mask);
        Model = style;
    }

    private static void BorrowMaterial(Material native, Material owned)
    {
        if (native == null) return;
        string baseMapName = native.HasProperty(ShaderIds.BaseMap) ? "_BaseMap" : "_MainTex";
        int baseMapId = native.HasProperty(ShaderIds.BaseMap) ? ShaderIds.BaseMap : ShaderIds.MainTex;
        if (native.HasProperty(baseMapId))
        {
            Texture texture = native.GetTexture(baseMapId);
            if (texture != null) owned.SetTexture(ShaderIds.BaseMap, texture);
            owned.SetTextureScale("_BaseMap", native.GetTextureScale(baseMapName));
            owned.SetTextureOffset("_BaseMap", native.GetTextureOffset(baseMapName));
        }
        if (native.HasProperty(ShaderIds.BaseColor)) owned.SetColor(ShaderIds.BaseColor, native.GetColor(ShaderIds.BaseColor));
        BorrowMap(native, owned, "_BumpMap", ShaderIds.BumpMap, "_NORMALMAP", ShaderIds.HasNormalMap);
        BorrowMap(native, owned, "_MetallicGlossMap", Shader.PropertyToID("_MetallicGlossMap"), "_METALLICSPECGLOSSMAP", ShaderIds.HasMetallicMap);
        BorrowMap(native, owned, "_OcclusionMap", Shader.PropertyToID("_OcclusionMap"), "_OCCLUSIONMAP", ShaderIds.HasOcclusionMap);
        BorrowFloat(native, owned, ShaderIds.BumpScale);
        BorrowFloat(native, owned, ShaderIds.Metallic);
        BorrowFloat(native, owned, ShaderIds.Smoothness);
        BorrowFloat(native, owned, ShaderIds.OcclusionStrength);
        BorrowFloat(native, owned, ShaderIds.SmoothnessTextureChannel);
        BorrowFloat(native, owned, ShaderIds.SpecularHighlights);
    }

    private static void OwnMaterial(Material owned, Texture2D albedo, Texture2D normalMap, Texture2D maskMap)
    {
        owned.SetTexture(ShaderIds.BaseMap, albedo);
        owned.SetTextureScale("_BaseMap", Vector2.one); owned.SetTextureOffset("_BaseMap", Vector2.zero);
        owned.SetColor(ShaderIds.BaseColor, Color.white);
        owned.SetTexture(ShaderIds.BumpMap, normalMap);
        owned.SetTextureScale("_BumpMap", Vector2.one); owned.SetTextureOffset("_BumpMap", Vector2.zero);
        owned.SetFloat(ShaderIds.BumpScale, 1f);
        owned.SetFloat(ShaderIds.HasNormalMap, 1f);
        owned.SetTexture(ShaderIds.MaskMap, maskMap);
        owned.SetFloat(ShaderIds.OcclusionStrength, 1f);
        owned.SetFloat(ShaderIds.OwnedMaps, 1f);
    }

    private static void BorrowMap(Material native, Material owned, string property, int propertyId, string keyword, int flagId)
    {
        Texture texture = native.HasProperty(propertyId) ? native.GetTexture(propertyId) : null;
        bool enabled = texture != null && native.IsKeywordEnabled(keyword);
        owned.SetFloat(flagId, enabled ? 1 : 0);
        if (!enabled) return;
        owned.SetTexture(propertyId, texture);
        owned.SetTextureScale(property, native.GetTextureScale(property));
        owned.SetTextureOffset(property, native.GetTextureOffset(property));
    }

    private static void BorrowFloat(Material native, Material owned, int propertyId)
    {
        if (native.HasProperty(propertyId)) owned.SetFloat(propertyId, native.GetFloat(propertyId));
    }

    private bool CopyTree(Transform source, Transform parent)
    {
        if (count >= MaxNodes) return false;
        var node = new GameObject(source.name);
        node.layer = 3;
        Transform copy = node.transform;
        copy.SetParent(parent, false);
        sources[count] = source; copies[count++] = copy;
        copy.SetLocalPositionAndRotation(source.localPosition, source.localRotation);
        copy.localScale = source.localScale;
        for (int i = 0; i < source.childCount; i++) if (!CopyTree(source.GetChild(i), copy)) return false;
        return true;
    }

    private Transform Map(Transform source)
    {
        for (int i = 0; i < count; i++) if (sources[i] == source) return copies[i];
        return null;
    }

    internal Transform Bone(string name)
    {
        for (int i = 0; i < count; i++) if (copies[i] != null && copies[i].name == name) return copies[i];
        return null;
    }

    internal void SetFrame(Transform value) { if (value != null) frame = value; }

    internal void SetCompanion(Renderer renderer) { companion = renderer; }

    internal void SetControlHandedness(bool rightHandStick)
    {
        if (stickOnRight == rightHandStick) return;
        stickOnRight = rightHandStick;
        stick = throttle = null;
        stickRestFit = throttleRestFit = 0f;
        CopySeatedPose();
    }

    internal void FitControlReach(bool joystick, float maximumDistance)
    {
        float nativeLength = joystick == stickOnRight ? rightArmLength : leftArmLength;
        if (!float.IsFinite(maximumDistance) || nativeLength <= .001f) return;

        float fit = Mathf.Clamp(maximumDistance + .015f - nativeLength - GripReachAllowance - GripShoulderAllowance, 0f, GripRestAllowance);
        if (joystick) stickRestFit = fit; else throttleRestFit = fit;
    }

    private static float ArmLength(Transform upper, Transform lower, Transform hand) => upper != null && lower != null && hand != null
        ? Vector3.Distance(upper.position, lower.position) + Vector3.Distance(lower.position, hand.position) : 0f;

    internal static Vector3 GripPoint(Mesh mesh)
    {
        Bounds bounds = mesh.bounds;

        if (mesh.name == "utilityHelo1_joystick" && mesh.vertexCount == 1467 && Mathf.Abs(bounds.max.y - .8688719f) < .001f)
            return new Vector3(-.011583f, .768872f, -.138844f);
        if (mesh.name == "quadVTOL1_joystick" && mesh.vertexCount == 1436 && Mathf.Abs(bounds.max.y - .8252178f) < .001f)
            return new Vector3(-.015220f, .725218f, -.005443f);
        if (mesh.name == "sfb_joystick" && mesh.vertexCount == 1439 && Mathf.Abs(bounds.max.y - .8013563f) < .001f)
            return new Vector3(-.01625866f, .7013563f, -.1366216f);
        if (mesh.name == "EW1_joystick" && mesh.vertexCount == 1439 && Mathf.Abs(bounds.max.y - .7087711f) < .001f)
            return new Vector3(-.01666565f, .6087711f, -.1366215f);
        if (mesh.name == "fastBomber1_joystick" && mesh.vertexCount == 1485 && Mathf.Abs(bounds.max.y - .5689913f) < .001f)
            return new Vector3(-.01666571f, .4689913f, -.1312654f);
        if (mesh.name == "BS_Skylark_StickUpright" && mesh.vertexCount == 1348 && Mathf.Abs(bounds.max.y - .2311184f) < .001f)
            return new Vector3(0f, .125f, .012f);
        if (mesh.name == "Nightjar cockpit Stick")
            return new Vector3(.282f, -.401f, .312f);
        if (mesh.name == "sfb_throttle" && mesh.vertexCount == 300 && Mathf.Abs(bounds.max.y - .2599013f) < .001f)
            return new Vector3(.00003283f, .2099013f, -.2090676f);
        if (mesh.name == "EW1_throttle" && mesh.vertexCount == 321 && Mathf.Abs(bounds.max.y - .1328866f) < .001f)
            return new Vector3(0, .08288665f, -.2308236f);
        if (mesh.name == "fastBomber1_throttle" && mesh.vertexCount == 440 && Mathf.Abs(bounds.max.y - .2641369f) < .001f)
            return new Vector3(0, .2141369f, -.2165338f);
        Vector3 point = bounds.center;
        point.y = Mathf.Lerp(bounds.center.y, bounds.max.y, .8f);
        return point;
    }

    internal static bool TryFindGrip(Transform lever, Transform hand, Transform shoulder, bool rightHand, bool joystick,
        out Vector3 localGrip, out Quaternion localRotation, out float wristDistance)
    {
        localGrip = Vector3.zero;
        localRotation = Quaternion.identity;

        wristDistance = float.PositiveInfinity;
        if (lever == null || hand == null || hand.parent == null || shoulder == null) return false;
        float maxReach = Vector3.Distance(shoulder.position, hand.parent.position) + Vector3.Distance(hand.parent.position, hand.position);
        bool found = false;

        MeshFilter[] meshes = lever.GetComponentsInChildren<MeshFilter>(true);
        for (int i = 0; i < meshes.Length && i < 16; i++)
        {
            MeshFilter filter = meshes[i];
            if (filter == null || filter.sharedMesh == null) continue;
            Vector3 point = GripPoint(filter.sharedMesh);

            Transform handle = filter.transform;
            Vector3 palm = handle.TransformPoint(point);
            Quaternion rotation;
            if (joystick) rotation = Quaternion.LookRotation(rightHand ? -handle.right : handle.right, handle.forward);
            else
            {
                Vector3 fingers = (palm - shoulder.position).normalized;
                Vector3 thumb = Vector3.ProjectOnPlane(handle.up, fingers);
                if (thumb.sqrMagnitude < .000001f) thumb = Vector3.ProjectOnPlane(handle.right, fingers);
                if (fingers.sqrMagnitude < .000001f || thumb.sqrMagnitude < .000001f) continue;
                rotation = Quaternion.LookRotation(rightHand ? Vector3.Cross(fingers, thumb.normalized) : Vector3.Cross(thumb.normalized, fingers), fingers);
            }

            Vector3 palmOffset = rotation * new Vector3(0, .085f, .02f);
            Vector3 world = palm - palmOffset;
            float distance = (world - hand.position).sqrMagnitude;
            if (distance >= wristDistance || Vector3.Distance(shoulder.position, world) > maxReach + GripRestAllowance + GripReachAllowance + GripShoulderAllowance) continue;
            localGrip = lever.InverseTransformPoint(world);
            localRotation = Quaternion.Inverse(lever.rotation) * rotation;
            wristDistance = distance; found = true;
        }
        return found;
    }

    internal void CopySeatedPose()
    {
        for (int i = 0; i < count; i++)
        {
            Transform source = sources[i], copy = copies[i];
            if (source == null || copy == null) continue;
            copy.SetLocalPositionAndRotation(source.localPosition, source.localRotation);
            copy.localScale = source.localScale;
        }
        FitArm(rightUpper, rightLower, rightHand, stickOnRight ? stickRestFit : throttleRestFit);
        FitArm(leftUpper, leftLower, leftHand, stickOnRight ? throttleRestFit : stickRestFit);
    }

    private static void FitArm(Transform upper, Transform lower, Transform hand, float extra)
    {
        if (extra <= 0f) return;
        float length = ArmLength(upper, lower, hand);
        if (length <= .001f) return;
        float scale = 1f + extra / length;
        lower.localPosition *= scale;
        hand.localPosition *= scale;
    }

    internal void SetControls(Transform stickTransform, Transform throttleTransform)
    {
        stick = stickTransform; throttle = throttleTransform;
        if (stick == null) stickRestFit = 0f;
        if (throttle == null) throttleRestFit = 0f;
        if (stick != null && StickHand != null)
        { stickGrip = stick.InverseTransformPoint(StickHand.position); stickRotation = Quaternion.Inverse(stick.rotation) * StickHand.rotation; }
        if (throttle != null && ThrottleHand != null)
        { throttleGrip = throttle.InverseTransformPoint(ThrottleHand.position); throttleRotation = Quaternion.Inverse(throttle.rotation) * ThrottleHand.rotation; }
    }

    internal void AttachControls(Transform stickTransform, Vector3 stickLocalGrip, Quaternion stickLocalRotation,
        Transform throttleTransform, Vector3 throttleLocalGrip, Quaternion throttleLocalRotation)
    {
        if (!StickBound && stickTransform != null && StickHand != null)
        {
            stick = stickTransform; stickGrip = stickLocalGrip;
            stickRotation = stickLocalRotation;
        }
        if (!ThrottleBound && throttleTransform != null && ThrottleHand != null)
        {
            throttle = throttleTransform; throttleGrip = throttleLocalGrip;
            throttleRotation = throttleLocalRotation;
        }
    }

    internal void Pose(float yaw, Vector3 forceG, float chestLift01, Quaternion lookLocal, float dt, bool motion, bool comfort)
    {
        if (!Valid || frame == null) return;
        float blend = PilotPoseMath.Smoothing(dt, 10f);

        Vector3 look = lookLocal.eulerAngles;
        float wantedPitch = Mathf.Clamp(Mathf.DeltaAngle(0, look.x), -45f, 35f);
        float wantedYaw = Mathf.Clamp(Mathf.DeltaAngle(0, look.y), -75f, 75f);
        if (!float.IsFinite(wantedPitch)) wantedPitch = 0f;
        if (!float.IsFinite(wantedYaw)) wantedYaw = 0f;
        headPitch = Mathf.Lerp(headPitch, wantedPitch, blend);
        headYaw = Mathf.Lerp(headYaw, wantedYaw, blend);
        if (motion)
        {
            lean = Mathf.Lerp(lean, PilotPoseMath.TorsoDegrees(forceG.x, comfort), blend);
            float brace = float.IsFinite(forceG.y) ? Mathf.Clamp((forceG.y - 1f) * .2f, -.6f, 1.2f) * (comfort ? .25f : 1f) : 0f;
            pitchLean = Mathf.Lerp(pitchLean, Mathf.Clamp(PilotPoseMath.TorsoDegrees(forceG.z, comfort) + brace,
                comfort ? -.5f : -2f, comfort ? .5f : 2f), blend);
            Vector2 torso = Vector2.ClampMagnitude(new Vector2(pitchLean, lean), comfort ? .5f : 2f);
            Chest.rotation = FrameRotation(Quaternion.Euler(torso.x, 0, torso.y)) * Chest.rotation;
            float breath = PilotPoseMath.BreathMetres(chestLift01, comfort);
            Chest.position += frame.up * breath;
            pedals = Mathf.Lerp(pedals, PilotPoseMath.Input(yaw), blend);
            if (leftFoot != null) leftFoot.rotation = FrameRotation(Quaternion.Euler(pedals * 8f, 0, 0)) * leftFoot.rotation;
            if (rightFoot != null) rightFoot.rotation = FrameRotation(Quaternion.Euler(-pedals * 8f, 0, 0)) * rightFoot.rotation;
        }
        else { lean = pitchLean = pedals = 0f; }

        if (StickBound) SolveArm(stickOnRight ? rightUpper : leftUpper, stickOnRight ? rightLower : leftLower,
            StickHand, stick.TransformPoint(stickGrip), stick.rotation * stickRotation, Vector3.zero);
        if (ThrottleBound) SolveArm(stickOnRight ? leftUpper : rightUpper, stickOnRight ? leftLower : rightLower,
            ThrottleHand, throttle.TransformPoint(throttleGrip), throttle.rotation * throttleRotation, -frame.up);
        neck.rotation = FrameRotation(Quaternion.Euler(headPitch * .15f, headYaw * .15f, 0)) * neck.rotation;
        Head.rotation = FrameRotation(Quaternion.Euler(headPitch * .85f, headYaw * .85f, 0)) * Head.rotation;
        UpdateHeadMask();
    }

    private Quaternion FrameRotation(Quaternion rotation) => frame.rotation * rotation * Quaternion.Inverse(frame.rotation);

    private static void SolveArm(Transform upper, Transform lower, Transform hand, Vector3 target, Quaternion gripRotation, Vector3 elbowDown)
    {
        if (upper == null || lower == null || hand == null) return;
        Vector3 origin = upper.position, elbow = lower.position, end = hand.position;
        float a = Vector3.Distance(origin, elbow), b = Vector3.Distance(elbow, end);
        Vector3 reach = target - origin;
        float distance = reach.magnitude;
        if (a <= .001f || b <= .001f || distance <= .001f || distance > a + b + GripReachAllowance + GripShoulderAllowance ||
            distance < Mathf.Abs(a - b) - GripReachAllowance || !float.IsFinite(distance)) return;

        float shoulderReach = Mathf.Clamp(distance - (a + b + GripReachAllowance) + .001f, 0f, GripShoulderAllowance);
        if (shoulderReach > 0f)
        {
            upper.position += reach.normalized * shoulderReach;
            origin = upper.position; elbow = lower.position;
            reach = target - origin; distance = reach.magnitude;
        }

        float reachScale = Mathf.Max(1f, distance / (a + b));
        a *= reachScale; b *= reachScale;
        distance = Mathf.Clamp(distance, Mathf.Abs(a - b) + .001f, a + b - .001f);
        Vector3 direction = reach.normalized;
        Vector3 pole = elbow - origin;
        pole -= direction * Vector3.Dot(pole, direction);
        bool lowElbow = elbowDown.sqrMagnitude > .5f;
        if (lowElbow)
        {
            Vector3 down = Vector3.ProjectOnPlane(elbowDown, direction);
            if (down.sqrMagnitude > .000001f) pole = down;
        }
        if (pole.sqrMagnitude < .000001f) pole = Vector3.Cross(direction, upper.right);
        if (pole.sqrMagnitude < .000001f) return;
        Vector3 axis = hand.localPosition.normalized;
        Vector3 bend = Vector3.Cross(elbow - origin, end - elbow);
        Vector3 nextElbow;
        float twist;
        if (bend.sqrMagnitude > 1e-8f)
        {
            Vector3 upperHinge = Quaternion.Inverse(upper.rotation) * bend, lowerHinge = Quaternion.Inverse(lower.rotation) * bend;
            Quaternion lowerRotation = PlaceForearm(origin, direction, pole, a, b, distance, target, lower.rotation, lowerHinge,
                hand, gripRotation, out nextElbow, out twist);
            float along = (a * a - b * b + distance * distance) / (2f * distance);
            float radius = Mathf.Sqrt(Mathf.Max(0, a * a - along * along));
            float limit = radius <= .025f ? 180f : 2f * Mathf.Asin(.025f / radius) * Mathf.Rad2Deg;
            PlaceForearm(origin, direction, Quaternion.AngleAxis(30f, direction) * pole, a, b, distance, target, lower.rotation, lowerHinge,
                hand, gripRotation, out _, out float probe);

            float lastSwivel = 30f, lastTwist = probe, swivel = 0f;
            for (int phase = 0; phase < (lowElbow ? 1 : 2); phase++)
            {
                float goal = phase == 0 ? 0f : Mathf.Sign(twist) * 90f, range = phase == 0 ? limit : 180f;
                if (phase == 1 && Mathf.Abs(twist) <= 90f) break;
                for (int step = 0; step < 3; step++)
                {
                    float slope = Mathf.DeltaAngle(twist, lastTwist) / (lastSwivel - swivel);
                    if (Mathf.Abs(slope) < .05f || Mathf.Abs(Mathf.DeltaAngle(goal, twist)) < .5f) break;
                    float next = Mathf.Clamp(swivel - Mathf.DeltaAngle(goal, twist) / slope, -range, range);
                    if (Mathf.Abs(next - swivel) < .1f) break;
                    Quaternion rotation = PlaceForearm(origin, direction, Quaternion.AngleAxis(next, direction) * pole, a, b, distance,
                        target, lower.rotation, lowerHinge, hand, gripRotation, out Vector3 swungElbow, out float swungTwist);
                    lastSwivel = swivel; lastTwist = twist;
                    if (Mathf.Abs(Mathf.DeltaAngle(goal, swungTwist)) >= Mathf.Abs(Mathf.DeltaAngle(goal, twist))) break;
                    swivel = next; lowerRotation = rotation; nextElbow = swungElbow; twist = swungTwist;
                }
            }
            upper.rotation = Hinge(nextElbow - origin, Vector3.Cross(nextElbow - origin, target - nextElbow), upper.rotation, upperHinge, lower.localPosition);
            lower.SetPositionAndRotation(nextElbow, lowerRotation);
        }
        else
        {
            float along = (a * a - b * b + distance * distance) / (2f * distance);
            nextElbow = origin + direction * along + pole.normalized * Mathf.Sqrt(Mathf.Max(0, a * a - along * along));
            upper.rotation = Quaternion.FromToRotation(elbow - origin, nextElbow - origin) * upper.rotation;
            lower.position = nextElbow;
            lower.rotation = Quaternion.FromToRotation(hand.position - lower.position, target - lower.position) * lower.rotation;
            twist = WristRoll(lower.rotation, hand, gripRotation, axis);
        }

        float pronation = lowElbow ? 135f : 90f;
        lower.rotation *= Quaternion.AngleAxis(Mathf.Clamp(twist, -pronation, pronation), axis);
        hand.SetPositionAndRotation(target, gripRotation);
    }

    private static Quaternion PlaceForearm(Vector3 origin, Vector3 direction, Vector3 pole, float a, float b, float distance, Vector3 target,
        Quaternion lowerNow, Vector3 lowerHinge, Transform hand, Quaternion gripRotation, out Vector3 elbow, out float twist)
    {
        float along = (a * a - b * b + distance * distance) / (2f * distance);
        elbow = origin + direction * along + pole.normalized * Mathf.Sqrt(Mathf.Max(0, a * a - along * along));
        Quaternion rotation = Hinge(target - elbow, Vector3.Cross(elbow - origin, target - elbow), lowerNow, lowerHinge, hand.localPosition);
        twist = WristRoll(rotation, hand, gripRotation, hand.localPosition.normalized);
        return rotation;
    }

    private static float WristRoll(Quaternion lowerRotation, Transform hand, Quaternion gripRotation, Vector3 axis)
    {
        Quaternion wrist = Quaternion.Inverse(lowerRotation) * gripRotation * Quaternion.Inverse(hand.localRotation);
        float axial = Vector3.Dot(new Vector3(wrist.x, wrist.y, wrist.z), axis);
        return Mathf.DeltaAngle(0, 2f * Mathf.Atan2(axial, wrist.w) * Mathf.Rad2Deg);
    }

    private static Quaternion Hinge(Vector3 along, Vector3 bend, Quaternion current, Vector3 hinge, Vector3 child)
    {
        Vector3 bone = child.normalized;
        hinge = Vector3.ProjectOnPlane(hinge, bone);
        bend = Vector3.ProjectOnPlane(bend, along);
        if (bone.sqrMagnitude < .5f || hinge.sqrMagnitude < 1e-8f || bend.sqrMagnitude < 1e-8f)
            return Quaternion.FromToRotation(current * bone, along) * current;
        return Quaternion.LookRotation(bend, along) * Quaternion.Inverse(Quaternion.LookRotation(hinge, bone));
    }

    private void UpdateHeadMask()
    {
        if (Renderer == null || Head == null || material == null) return;
        float radius = neck != null ? Mathf.Clamp(Vector3.Distance(Head.position, neck.position) * 2.2f, .18f, .25f) : .22f;
        Vector3 center = Head.position;
        properties.SetVector(ShaderIds.HeadCenter, new Vector4(center.x, center.y, center.z, radius));
        if (headEnd != null)
        {
            float span = Mathf.Clamp(Vector3.Distance(Head.position, headEnd.position), .16f, .26f);
            properties.SetMatrix(ShaderIds.HeadWorldToMask, Matrix4x4.TRS((Head.position + headEnd.position) * .5f,
                Head.rotation, new Vector3(span * .75f, span * .80f, span * .85f)).inverse);
            properties.SetFloat(ShaderIds.HeadMaskMode, 2);
        }
        else properties.SetFloat(ShaderIds.HeadMaskMode, 1);
        Renderer.SetPropertyBlock(properties);
    }

    internal void SetBodyVisible(bool value)
    {
        bodyVisible = value;
        if (firstPerson != null) firstPerson.enabled = false;
        if (material != null) material.SetFloat(ShaderIds.BodyVisible, 0f);
        if (bodyMaterial != null) bodyMaterial.SetFloat(ShaderIds.BodyVisible, 0f);
    }

    internal void SetLight(float light)
    {
        float level = Mathf.Clamp(light, .06f, 1f);
        if (material != null) material.SetFloat(ShaderIds.LightLevel, level);
        if (bodyMaterial != null) bodyMaterial.SetFloat(ShaderIds.LightLevel, level);
    }

    private void OnBeginCamera(ScriptableRenderContext context, Camera rendering) => OnPreCull(rendering);

    private void OnPreCull(Camera rendering)
    {
        bool visible = bodyVisible && rendering == camera;
        if (firstPerson != null) firstPerson.enabled = visible;
        if (companion != null) companion.enabled = visible;

        if (nativeRenderer != null) nativeRenderer.shadowCastingMode = visible ? ShadowCastingMode.Off : nativeShadows;
        if (material != null) material.SetFloat(ShaderIds.BodyVisible, visible && firstPerson == null ? 1f : 0f);
        if (bodyMaterial != null) bodyMaterial.SetFloat(ShaderIds.BodyVisible, visible ? 1f : 0f);
    }

    internal void Release()
    {
        if (hooked)
        {
            RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
            Camera.onPreCull -= OnPreCull;
            hooked = false;
        }
        if (nativeRenderer != null) nativeRenderer.shadowCastingMode = nativeShadows;
        if (nativeAnimator != null && nativeAnimator.cullingMode == AnimatorCullingMode.AlwaysAnimate)
            nativeAnimator.cullingMode = originalCulling;
        if (root != null) { root.SetActive(false); UnityEngine.Object.Destroy(root); }
        if (material != null) UnityEngine.Object.Destroy(material);
        if (bodyMaterial != null) UnityEngine.Object.Destroy(bodyMaterial);
        for (int i = 0; i < count; i++) { sources[i] = null; copies[i] = null; }
        count = 0; root = null; material = null; camera = null; frame = null; nativeAnimator = null; nativeRenderer = null;
        Head = Chest = neck = headEnd = rightUpper = rightLower = rightHand = leftUpper = leftLower = leftHand = null;
        bodyMaterial = null; firstPerson = null; companion = null;
        leftFoot = rightFoot = stick = throttle = null; Renderer = null;
        lean = pitchLean = headPitch = headYaw = pedals = 0f;
        bodyVisible = false; stickOnRight = true; properties.Clear();
        Model = PilotModelStyle.Standard;
        rightArmLength = leftArmLength = stickRestFit = throttleRestFit = 0f;
    }
}
