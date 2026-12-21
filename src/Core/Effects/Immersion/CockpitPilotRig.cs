using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace BoscaliSummer.Core.Effects.Immersion;

internal static class PilotAssets
{
    private const string Resource = "BoscaliSummer.Immersion.pilot.bundle";
    private const string ModelsResource = "BoscaliSummer.Immersion.pilot-models.bundle";
    private static Mesh firstPerson, palaPerson;
    private static Texture2D bodyAlbedo, bodyNormal, bodyMask;
    private static Texture2D palaAlbedo, palaNormal, palaMask;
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

    // PALA pilots wear their own suit; its maps follow its own UVs, so the set is used whole or not at all.
    private static bool HasPala => palaPerson != null && palaAlbedo != null && palaNormal != null && palaMask != null;

    internal static Mesh GetFirstPersonMesh(bool pala = false)
    {
        LoadArt();
        return pala && HasPala ? palaPerson : firstPerson;
    }

    internal static bool GetBodyTextures(out Texture2D albedo, out Texture2D normal, out Texture2D mask) =>
        GetBodyTextures(false, out albedo, out normal, out mask);

    internal static bool GetBodyTextures(bool pala, out Texture2D albedo, out Texture2D normal, out Texture2D mask)
    {
        LoadArt();
        pala &= HasPala;
        albedo = pala ? palaAlbedo : bodyAlbedo;
        normal = pala ? palaNormal : bodyNormal;
        mask = pala ? palaMask : bodyMask;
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

    private static void ClearArt()
    {
        firstPerson = palaPerson = null;
        bodyAlbedo = bodyNormal = bodyMask = null;
        palaAlbedo = palaNormal = palaMask = null;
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
        firstPerson = Body(art, "");
        bodyAlbedo = art.LoadAsset<Texture2D>("assets/pilotshader/body/pilot_albedo.png");
        bodyNormal = art.LoadAsset<Texture2D>("assets/pilotshader/body/pilot_normal.png");
        bodyMask = art.LoadAsset<Texture2D>("assets/pilotshader/body/pilot_mask.png");
        palaPerson = Body(art, "-pala");
        palaAlbedo = art.LoadAsset<Texture2D>("assets/pilotshader/body/pilot_pala_albedo.png");
        palaNormal = art.LoadAsset<Texture2D>("assets/pilotshader/body/pilot_pala_normal.png");
        palaMask = art.LoadAsset<Texture2D>("assets/pilotshader/body/pilot_pala_mask.png");
        boardAlbedo = art.LoadAsset<Texture2D>("assets/pilotshader/body/kneeboard_albedo.png");
        boardNormal = art.LoadAsset<Texture2D>("assets/pilotshader/body/kneeboard_normal.png");
        boardMask = art.LoadAsset<Texture2D>("assets/pilotshader/body/kneeboard_mask.png");
        Shader cardInk = art.LoadAsset<Shader>("assets/pilotshader/kneeboardink.shader");
        if (cardInk != null && cardInk.isSupported) ink = cardInk;
    }

    private static Mesh Body(AssetBundle art, string suffix)
    {
        Mesh mesh = art.LoadAsset<Mesh>("assets/pilotshader/pilot-first-person" + suffix + ".asset");
        return mesh != null && mesh.vertexCount <= 50000 && mesh.subMeshCount == 1 ? mesh : null;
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
    private Transform pedalFrame;
    private Vector3 kneeRest, ankleRest, stickElbow;
    private Vector3 stickGrip, throttleGrip;
    private Quaternion stickRotation, throttleRotation;
    private int count;
    private float lean, pitchLean, headPitch, headYaw, pedals;
    private float rightArmLength, leftArmLength, stickRestFit, throttleRestFit;
    private bool bodyVisible, hooked, sideStickSeat, stickOnRight = true;
    internal SkinnedMeshRenderer Renderer { get; private set; }
    internal SkinnedMeshRenderer BodyRenderer => firstPerson != null ? firstPerson : Renderer;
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

    internal bool Bind(SkinnedMeshRenderer source, Animator animator, Shader shader, Camera renderCamera, bool pala = false)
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
        Mesh closeMesh = PilotAssets.GetFirstPersonMesh(pala);
        // A fixed cockpit eye (Groza) can live outside the pilot hierarchy.
        // The skin contract is the skeleton and its bind poses.
        if (headEnd != null && CompatibleMesh(source.sharedMesh, closeMesh, bones))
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
            if (PilotAssets.GetBodyTextures(pala, out Texture2D albedo, out Texture2D normalMap, out Texture2D maskMap))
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

    internal void FitSeat(Transform seatEye, bool sideStick, Vector3 elbow = default, bool shadedSuit = false,
        float bodySetback = 0f)
    {
        if (seatEye == null) return;
        sideStickSeat = sideStick;
        stickElbow = elbow;
        // A sealed flight deck blocks direct sun glints. Only the local close-up
        // suit owns this material, separate from the kneeboard and exterior crew.
        if (shadedSuit && bodyMaterial != null)
            bodyMaterial.SetFloat(ShaderIds.SpecularHighlights, 0f);
        // The KR-37 and Groza mount the eye well ahead of the donor's seat.
        // Bring the visual shoulders under the fixed eye, leaving the camera,
        // native pilot and ejection seat untouched.
        if (leftUpper != null && rightUpper != null)
        {
            Vector3 shoulders = (leftUpper.position + rightUpper.position) * .5f;
            float depth = Vector3.Dot(seatEye.position - shoulders, frame.forward);
            if (depth > .20f) root.transform.position += frame.forward * Mathf.Min(.30f, depth - .045f);
        }
        if (bodySetback != 0f) root.transform.position -= frame.forward * bodySetback;
        if (!sideStick) return;
        // The donor's helmet eye sits about 6 cm above the SV-78 eye mount.
        // Lower only the visual copy. Track the mount rather than the moving
        // free-look camera so turning one's head cannot move the shoulders.
        Transform helmet = Bone("helmetCamPoint");
        if (helmet == null && (leftUpper == null || rightUpper == null)) return;
        Vector3 eye = helmet != null ? helmet.position : (leftUpper.position + rightUpper.position) * .5f + frame.up * .25f;
        float height = Vector3.Dot(eye - seatEye.position, frame.up);
        root.transform.position -= frame.up * Mathf.Clamp(height, 0f, .08f);
    }

    internal void FitPedals(Transform seat, float lateralOffset, Vector3 knee, Vector3 ankle)
    {
        pedalFrame = seat;
        kneeRest = knee;
        ankleRest = ankle;
        root.transform.position += seat.right * lateralOffset;
    }

    internal void SetCompanion(Renderer renderer) { companion = renderer; }

    internal void SetControlHandedness(bool rightHandStick)
    {
        if (stickOnRight == rightHandStick) return;
        stickOnRight = rightHandStick;
        stick = throttle = null;
        stickRestFit = throttleRestFit = 0f;
        CopySeatedPose();
    }

    private static float ArmLength(Transform upper, Transform lower, Transform hand) => upper != null && lower != null && hand != null
        ? Vector3.Distance(upper.position, lower.position) + Vector3.Distance(lower.position, hand.position) : 0f;

    // Centres of the handles in mesh space, below the trim switches. Match the
    // exported geometry as well as the name so a replacement mesh falls back safely.
    internal static Vector3 GripPoint(Mesh mesh)
    {
        Bounds bounds = mesh.bounds;
        int vertices = mesh.vertexCount;
        bool Match(int count, float top) => vertices == count && Mathf.Abs(bounds.max.y - top) < .001f;
        return mesh.name switch
        {
            "CAS1_joystick" or "smallFighter1_joystick" when Match(1348, .200973f) => new(-.014f, .101f, .010f),
            "attackhelo1_joystick" when Match(1484, .307792f) => new(-.011f, .208f, .014f),
            "VTOLTrainer1_joystick" when Match(1346, .267964f) => new(-.011f, .168f, -.034f),
            "trainer_joystick" when Match(1348, .215518f) => new(-.014f, .116f, .014f),
            "fighter1_joystick" when Match(1348, .206429f) => new(-.0515f, .1064f, .0152f),
            "Multirole1_joystick" when Match(1348, .192156f) => new(-.0446f, .0922f, .0151f),
            "COIN_joystick" when Match(1484, .410671f) => new(-.0114f, .3107f, .0137f),
            "utilityHelo1_joystick" when Match(1467, .868872f) => new(-.011583f, .768872f, -.138844f),
            "quadVTOL1_joystick" when Match(1436, .825218f) => new(-.015220f, .725218f, -.005443f),
            "sfb_joystick" when Match(1439, .801356f) => new(-.016259f, .701356f, -.136622f),
            "EW1_joystick" when Match(1439, .708771f) => new(-.016666f, .608771f, -.136622f),
            "fastBomber1_joystick" when Match(1485, .568991f) => new(-.016666f, .468991f, -.131265f),

            "CAS1_throttle" when Match(643, 1.909237f) => new(.058f, 1.872f, .289f),
            "smallFighter1_throttle" when Match(643, .293640f) => new(.094f, .254f, .026f),
            "fighter1_throttle" when Match(643, 1.095681f) => new(.036f, 1.068f, -.064f),
            "Multirole1_throttle" when Match(643, .396508f) => new(.067f, .359f, -.038f),
            "COIN_throttle" when Match(643, .102585f) => new(.056f, .070f, .013f),
            "attackhelo1_throttle" when Match(643, 1.084173f) => new(.512f, 1.041f, .139f),
            "utilityHelo1_collective" when Match(830, .321787f) => new(0f, .289f, .570f),
            "quadVTOL1_throttle" when Match(643, 1.996111f) => new(.067f, 1.932f, -.194f),
            "VTOLTrainer1_throttle" when Match(643, .176398f) => new(.035f, .128f, .009f),
            "trainer_throttle" when Match(643, 1.117888f) => new(.040f, 1.072f, .053f),
            // These throttles are split. The nearer lever sits to port of the gap.
            "sfb_throttle" when Match(300, .259901f) => new(-.087f, .230f, -.209f),
            "EW1_throttle" when Match(321, .132887f) => new(-.024f, .103f, -.230f),
            "fastBomber1_throttle" when Match(440, .264137f) => new(-.012f, .234f, -.217f),

            "BS_Skylark_StickUpright" when Match(1348, .231118f) => new(0f, .125f, .012f),
            "BS_Skylark_StickUpright" when Match(1685, .220217f) => new(-.011f, .090f, .013f),
            "BS_Skylark_Throttle_T0" when Match(1942, .091904f) => new(-.081f, -.004f, .268f),
            "Nightjar cockpit Stick" => new(.282f, -.401f, .312f),
            "Nightjar cockpit Throttle" => new(-.322f, -.410f, .235f),
            "KR37_Stick_110" or "KR37_Stick_WSO_111" when Match(680, .320f) => new(0f, .255f, -.030f),
            "KR37_Throttle_113" when Match(1076, .179345f) => new(-.048f, .155f, .034f),
            _ => new(bounds.center.x, Mathf.Lerp(bounds.center.y, bounds.max.y, .8f), bounds.center.z)
        };
    }

    // Hand-local metres from the wrist to the centre of the curled glove.
    // The hand's +Y points along the fingers and +Z towards the thumb.
    internal static Vector3 PalmOffset(bool stick, bool right) => stick
        ? new Vector3(right ? .003f : -.003f, .106f, -.008f)
        : new Vector3(right ? .012f : -.012f, .112f, -.008f);

    internal void BindGrip(bool joystick, Transform pivot, Vector3 wrist, Quaternion rotation, float reach)
    {
        float nativeLength = joystick == stickOnRight ? rightArmLength : leftArmLength;
        if (!float.IsFinite(reach) || nativeLength <= .001f ||
            reach > nativeLength + GripRestAllowance + GripReachAllowance + GripShoulderAllowance) return;
        // Reserve travel for the entire throw plus breathing, not just the input on entry.
        float fit = Mathf.Clamp(reach + .015f - nativeLength - GripReachAllowance - GripShoulderAllowance, 0f, GripRestAllowance);
        if (joystick)
        {
            stick = pivot; stickGrip = wrist; stickRotation = rotation; stickRestFit = fit;
        }
        else
        {
            throttle = pivot; throttleGrip = wrist; throttleRotation = rotation; throttleRestFit = fit;
        }
    }

    internal void PoseFingers()
    {
        if (firstPerson == null) return;
        float stickCurl = StickBound ? 100f : 0f;
        float throttleCurl = ThrottleBound ? 60f : 0f;
        SetCurl("Grip_L", stickOnRight ? throttleCurl : stickCurl);
        SetCurl("Grip_R", stickOnRight ? stickCurl : throttleCurl);

        void SetCurl(string name, float weight)
        {
            int channel = firstPerson.sharedMesh.GetBlendShapeIndex(name);
            if (channel >= 0) firstPerson.SetBlendShapeWeight(channel, weight);
        }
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
        if (stick == null) stickRestFit = 0f;
        if (throttle == null) throttleRestFit = 0f;
        FitArm(rightUpper, rightLower, rightHand, stickOnRight ? stickRestFit : throttleRestFit);
        FitArm(leftUpper, leftLower, leftHand, stickOnRight ? throttleRestFit : stickRestFit);
        if (pedalFrame != null)
        {
            FitLeg(leftFoot, -1f);
            FitLeg(rightFoot, 1f);
        }
    }

    // Aim the visual bones at mirrored seat-relative targets without stretching
    // either leg. PressPedal adds rudder travel to this neutral pose afterwards.
    private void FitLeg(Transform foot, float side)
    {
        if (foot == null || foot.parent == null || foot.parent.parent == null) return;
        Transform shin = foot.parent, thigh = shin.parent;
        Vector3 knee = kneeRest, ankle = ankleRest;
        knee.x *= side;
        ankle.x *= side;
        Vector3 kneeTarget = pedalFrame.position + pedalFrame.rotation * knee;
        Vector3 ankleTarget = pedalFrame.position + pedalFrame.rotation * ankle;
        // The donor's +Y foot axis follows the toes. Keep its heel pitch but
        // square the sole with the pedal instead of splaying into the liner.
        Vector3 toe = Vector3.ProjectOnPlane(foot.up, pedalFrame.up);
        Quaternion sole = Quaternion.FromToRotation(toe, pedalFrame.forward) * foot.rotation;
        Quaternion lower = shin.rotation;
        Vector3 calf = foot.position - shin.position;
        thigh.rotation = Quaternion.FromToRotation(shin.position - thigh.position, kneeTarget - thigh.position) * thigh.rotation;
        shin.rotation = Quaternion.FromToRotation(calf, ankleTarget - shin.position) * lower;
        foot.rotation = sole;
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
        float glance = motion && !comfort ? Mathf.Sign(headYaw) * Mathf.SmoothStep(0f, 3f, (Mathf.Abs(headYaw) - 25f) / 50f) : 0f;
        if (motion)
        {
            lean = Mathf.Lerp(lean, PilotPoseMath.TorsoDegrees(forceG.x, comfort), blend);
            float brace = float.IsFinite(forceG.y) ? Mathf.Clamp((forceG.y - 1f) * .2f, -.6f, 1.2f) * (comfort ? .25f : 1f) : 0f;
            pitchLean = Mathf.Lerp(pitchLean, Mathf.Clamp(PilotPoseMath.TorsoDegrees(forceG.z, comfort) + brace,
                comfort ? -.5f : -2f, comfort ? .5f : 2f), blend);
            Vector2 torso = Vector2.ClampMagnitude(new Vector2(pitchLean, lean), comfort ? .5f : 2f);
            // Share a long glance with the shoulders and take that angle back
            // out of the neck rotation below.
            Chest.rotation = FrameRotation(Quaternion.Euler(torso.x, glance, torso.y)) * Chest.rotation;
            float breath = PilotPoseMath.BreathMetres(chestLift01, comfort);
            Chest.position += frame.up * breath;
            pedals = Mathf.Lerp(pedals, PilotPoseMath.Input(yaw), blend);
            float travel = pedals * (comfort ? .25f : 1f);
            PressPedal(leftFoot, travel);
            PressPedal(rightFoot, -travel);
        }
        else { lean = pitchLean = pedals = 0f; }

        // Keep the side-stick elbow low, slightly aft and inboard. The generic
        // wrist-roll search can otherwise swing it up across a side window.
        Vector3 stickPole = sideStickSeat
            ? -frame.up - frame.forward * .15f + frame.right * (stickOnRight ? -.12f : .12f)
            : Vector3.zero;
        if (sideStickSeat && stickElbow != Vector3.zero) stickPole = frame.TransformDirection(stickElbow);
        if (StickBound) SolveArm(stickOnRight ? rightUpper : leftUpper, stickOnRight ? rightLower : leftLower,
            StickHand, stick.TransformPoint(stickGrip), stick.rotation * stickRotation, stickPole, stickRestFit);
        if (ThrottleBound) SolveArm(stickOnRight ? leftUpper : rightUpper, stickOnRight ? leftLower : rightLower,
            ThrottleHand, throttle.TransformPoint(throttleGrip), throttle.rotation * throttleRotation, -frame.up, throttleRestFit);
        float neckYaw = headYaw * .15f - glance;
        neck.rotation = FrameRotation(Quaternion.Euler(headPitch * .15f, neckYaw, 0)) * neck.rotation;
        Head.rotation = FrameRotation(Quaternion.Euler(headPitch * .85f, headYaw * .85f, 0)) * Head.rotation;
        UpdateHeadMask();
    }

    private Quaternion FrameRotation(Quaternion rotation) => frame.rotation * rotation * Quaternion.Inverse(frame.rotation);

    private void PressPedal(Transform foot, float travel)
    {
        if (foot == null || Mathf.Abs(travel) < .001f) return;
        // Share the eight degrees of pedal movement between the shin and ankle.
        Transform shin = foot.parent;
        if (shin != null) shin.rotation = Quaternion.AngleAxis(3f * travel, frame.right) * shin.rotation;
        foot.rotation = Quaternion.AngleAxis(5f * travel, frame.right) * foot.rotation;
    }

    private static void SolveArm(Transform upper, Transform lower, Transform hand, Vector3 target, Quaternion gripRotation, Vector3 elbowDown, float restFit)
    {
        if (upper == null || lower == null || hand == null) return;
        Vector3 origin = upper.position, elbow = lower.position, end = hand.position;
        float a = Vector3.Distance(origin, elbow), b = Vector3.Distance(elbow, end);
        Vector3 reach = target - origin;
        float distance = reach.magnitude;
        // Articulated controls can move on several axes beyond their initial
        // position. Use the remaining fit budget before giving up contact.
        float remaining = GripRestAllowance - restFit;
        if (a <= .001f || b <= .001f || distance <= .001f || distance > a + b + remaining + GripReachAllowance + GripShoulderAllowance ||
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
        leftFoot = rightFoot = stick = throttle = pedalFrame = null; Renderer = null;
        lean = pitchLean = headPitch = headYaw = pedals = 0f;
        bodyVisible = sideStickSeat = false; stickOnRight = true; properties.Clear();
        rightArmLength = leftArmLength = stickRestFit = throttleRestFit = 0f;
    }
}
