using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// The kaiju as seen and hit, on host and clients: animation, footfalls, head aim, laser beam, sounds, hull colliders and
/// the weak spots pinned to its bones.
/// </summary>
[DefaultExecutionOrder(200)]
internal sealed class KaijuBody : MonoBehaviour
{
    public const string NodePrefix = "KAIJU#";
    private const int MaxPopVfxPerFrame = 2;
    private static readonly Color Hot = new Color(1f, 0.34f, 0.06f);
    private static readonly Color HotBroken = new Color(1f, 0.88f, 0.35f);
    private static readonly Color SightlineColor = new Color(1f, 0.25f, 0.06f, 0.65f);
    private static readonly string[] AimChain = { "Neck0_M", "Neck1_M", "Neck2_M", "Neck3_M", "Neck4_M", "Neck5_M", "Head_M" };
    private static readonly RaycastHit[] Hits = new RaycastHit[64];
    private static readonly HashSet<uint> NodeIds = new HashSet<uint>();
    private static readonly string[] Torso = { "Root_M", "Chest_M", "Neck0_M" };

    private static Shader cachedUnlitShader;
    private static Texture2D cachedBeamTex;
    private static int popVfxFrame = -1, popVfxCount;

    public byte Gen;
    public GlobalPosition Position;
    public float Yaw;
    public KaijuAction Action = KaijuAction.Rise;
    public float ActionStart;
    public GlobalPosition Aim;
    public bool HasAim;
    public float WalkPlayback = 1f;
    public bool Smooth;
    public bool IsServerOwned;
    public bool SuppressPopVfx;
    public float PendingSeekElapsed = -1f;
    public Action<Vector3> OnStomp;

    public Building[] Nodes { get; private set; }
    public int Broken { get; private set; }
    public int Sounds { get; private set; }
    public float FootGap { get; private set; }

    private Transform model;
    private Animator animator;
    private string nodePrefix;
    private readonly Dictionary<string, Transform> bones = new Dictionary<string, Transform>();
    private readonly HashSet<Collider> own = new HashSet<Collider>();
    private readonly HashSet<uint> ownNodeIds = new HashSet<uint>();
    private readonly List<GameObject> torso = new List<GameObject>();
    private readonly List<KaijuHeartHide> heartHides = new List<KaijuHeartHide>();
    private Vector3[] offsets;
    private float nextTrack;
    private Renderer[] blisters;
    private Renderer bodyRenderer, eyeOuterRenderer;
    private UnitPart[] nodeParts;
    private bool[] popped, attached;
    private MaterialPropertyBlock block, bodyBlock, eyeBlock;
    private GlobalPosition shownPos;
    private Vector3 shownAim;
    private float shownYaw, shownStart = -1f, aimWeight, nextScan, nextBeamFx, nextBreachFx, walkPhase = -1f;
    private KaijuAction shownAction = (KaijuAction)255;
    private readonly float[] planted = new float[KaijuRig.Limbs.Length];
    private readonly Vector3[] footGround = new Vector3[KaijuRig.Limbs.Length];
    private LineRenderer core, glow, sightline;
    private Material coreMat, glowMat, sightMat, orbMat;
    private GameObject chargeOrb;
    private Light mouthLight, beamLight;
    private AudioSource voice, limb, ground;
    private AudioClip pendingVoiceClip;
    private float pendingVoiceAt = -1f, pendingVoicePitch = 1f, pendingVoiceVol = 1f;
    private bool enragedShown, deathCrashSpawned;
    private int lastEyeAlive = 2, mapMarkerIndex = -1;

    public static KaijuBody Create(byte gen, GlobalPosition at, float yaw)
    {
        GameObject prefab = KaijuAssets.Body;
        if (prefab == null || Datum.origin == null) return null;
        spotScale = SpotScaleSetting != null ? SpotScaleSetting() : 1f;
        GameObject go = Instantiate(prefab, Datum.origin, false);
        go.name = "KAIJU";
        go.transform.localScale = Vector3.one * KaijuRules.Scale;
        go.transform.SetPositionAndRotation(at.ToLocalPosition(), Quaternion.Euler(0f, yaw, 0f));
        var body = go.AddComponent<KaijuBody>();
        body.Init(gen, at, yaw);
        return body;
    }

    internal static void ReleaseCaches()
    {
        cachedUnlitShader = null;
        if (cachedBeamTex != null)
        {
            Destroy(cachedBeamTex);
            cachedBeamTex = null;
        }
        popVfxFrame = -1;
        popVfxCount = 0;
    }

    public Transform Bone(string name) => bones.TryGetValue(name, out Transform t) ? t : null;
    public Vector3 Chest => bones["Chest_M"].position;
    public Vector3 Mouth => Vector3.Lerp(bones["HeadEnd_M"].position, bones["JawEnd_M"].position, 0.45f);
    public Vector3 SpotWorld(int i) => bones[KaijuRig.Spots[i].Bone].TransformPoint(offsets[i]);

    public static float HitboxRadius(int i) => KaijuRig.Spots[i].Radius * KaijuRules.Scale * spotScale + 20f;

    public static Func<float> SpotScaleSetting;
    private static float spotScale = 1f;
    public bool Owns(Collider c) => c != null && own.Contains(c);
    public bool Alive(int i) => Nodes[i] != null && !Nodes[i].disabled;
    public bool Dead(int i) => attached[i] && (Nodes[i] == null || Nodes[i].disabled);

    public uint DestroyedMask
    {
        get
        {
            uint mask = 0;
            for (int i = 0; i < Nodes.Length; i++)
                if (popped[i] || Dead(i)) mask |= 1u << i;
            return mask;
        }
    }

    /// <summary>A joined player's copy: the spots already destroyed when it was built, without their explosions.</summary>
    public void MarkDestroyed(uint mask)
    {
        for (int i = 0; i < Nodes.Length; i++)
        {
            if ((mask & (1u << i)) == 0) continue;
            attached[i] = popped[i] = true;
            if (blisters[i] != null) blisters[i].enabled = false;
        }
    }

    public static bool IsSelfHit(Unit target, PersistentID dealer) =>
        NodeIds.Count > 0 && target != null && NodeIds.Contains(dealer.Id) && NodeIds.Contains(target.persistentID.Id);

    internal static bool IsKaijuNode(Unit unit) => unit != null && NodeIds.Contains(unit.persistentID.Id);

    public bool IsKaiju(Unit unit) => unit != null && Array.IndexOf(Nodes, unit) >= 0;

    public void SetEnraged(bool raging)
    {
        if (!raging || enragedShown) return;
        enragedShown = true;
        if (bodyRenderer != null)
        {
            bodyBlock.SetColor(ShaderIds.EmissionColor, Hot * (3f * 2.1f));
            bodyRenderer.SetPropertyBlock(bodyBlock);
        }
    }

    public void ClearHeartHide()
    {
        for (int i = 0; i < heartHides.Count; i++)
            if (heartHides[i] != null) Destroy(heartHides[i]);
        heartHides.Clear();
    }

    private void Init(byte gen, GlobalPosition at, float yaw)
    {
        Gen = gen;
        nodePrefix = NodePrefix + gen + ":";
        Position = shownPos = at;
        Yaw = shownYaw = yaw;
        ActionStart = Time.time;
        model = transform.Find("Model");
        animator = model.GetComponent<Animator>();
        foreach (Transform t in model.GetComponentsInChildren<Transform>(true))
            if (!bones.ContainsKey(t.name)) bones[t.name] = t;
        foreach (SkinnedMeshRenderer smr in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (smr.name == "Body") bodyRenderer = smr;
            else if (smr.name == "EyeOuter") eyeOuterRenderer = smr;
        }

        KaijuRig.Spot[] spots = KaijuRig.Spots;
        offsets = new Vector3[spots.Length];
        blisters = new Renderer[spots.Length];
        nodeParts = new UnitPart[spots.Length];
        popped = new bool[spots.Length];
        attached = new bool[spots.Length];
        Nodes = new Building[spots.Length];
        block = new MaterialPropertyBlock();
        bodyBlock = new MaterialPropertyBlock();
        eyeBlock = new MaterialPropertyBlock();
        for (int i = 0; i < spots.Length; i++)
        {
            Transform bone = bones[spots[i].Bone];
            Vector3 world = model.TransformPoint(spots[i].Bind);
            offsets[i] = bone.InverseTransformPoint(world);
        }

        foreach ((string from, string to, float radius) in KaijuRig.Segments)
        {
            if (!bones.TryGetValue(from, out Transform a) || !bones.TryGetValue(to, out Transform b)) continue;
            var hull = new GameObject("Hull_" + from) { layer = PhysicsLayers.Statics };
            hull.transform.SetParent(a, false);
            hull.transform.SetPositionAndRotation((a.position + b.position) * 0.5f, Quaternion.FromToRotation(Vector3.up, b.position - a.position));
            hull.transform.localScale = Vector3.one / a.lossyScale.x;
            var capsule = hull.AddComponent<CapsuleCollider>();
            float r = radius * KaijuRules.Scale;
            capsule.radius = r;
            capsule.height = Vector3.Distance(a.position, b.position) + 2f * r;
            capsule.direction = 1;
            own.Add(capsule);
            if (Array.IndexOf(Torso, from) >= 0) torso.Add(hull);
        }

        var lifted = new List<string>();
        for (int i = 0; i < spots.Length; i++)
        {
            Transform bone = bones[spots[i].Bone];
            Vector3 skin = bone.TransformPoint(offsets[i]), p = skin;
            for (int pass = 0; pass < 3; pass++)
                foreach ((string from, string to, float radius) in KaijuRig.Segments)
                {
                    if (!bones.TryGetValue(from, out Transform a) || !bones.TryGetValue(to, out Transform b)) continue;
                    Vector3 ab = b.position - a.position;
                    Vector3 axis = a.position + ab * Mathf.Clamp01(Vector3.Dot(p - a.position, ab) / Mathf.Max(ab.sqrMagnitude, 1e-4f));
                    float clear = radius * KaijuRules.Scale + 5f;
                    Vector3 delta = p - axis;
                    float sqr = delta.sqrMagnitude;
                    if (sqr < clear * clear)
                    {
                        Vector3 push;
                        if (sqr > 1e-6f) push = delta / Mathf.Sqrt(sqr);
                        else
                        {
                            Vector3 fallback = bone.position - axis;
                            push = fallback.sqrMagnitude > 1e-6f ? fallback.normalized : model.up;
                        }
                        p = axis + push * clear;
                    }
                }
            offsets[i] = bone.InverseTransformPoint(p);
            if (p != skin) lifted.Add(spots[i].Name + " " + Vector3.Distance(p, skin).ToString("0") + " m");
        }
        if (lifted.Count > 0) Debug.Log("[Kaiju] hitboxes lifted out of the hull: " + string.Join(", ", lifted));

        // Position blister visuals AFTER hull-lift so meshes match colliders.
        for (int i = 0; i < spots.Length; i++)
        {
            if (spots[i].Kind == Weakspot.Eye || KaijuAssets.Blister == null) continue;
            Transform bone = bones[spots[i].Bone];
            Vector3 world = bone.TransformPoint(offsets[i]);
            Vector3 look = world - bone.position;
            Quaternion rot = look.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(look) : bone.rotation;
            Transform blister = Instantiate(KaijuAssets.Blister, bone, false).transform;
            blister.SetPositionAndRotation(world, rot);
            // Half the hitbox diameter: full-size blisters read as giant floating orbs; the lock box stays HitboxRadius.
            blister.localScale = Vector3.one * (spots[i].Radius * KaijuRules.Scale * spotScale / bone.lossyScale.x);
            blisters[i] = blister.GetComponentInChildren<Renderer>();
        }

        var rb = gameObject.AddComponent<Rigidbody>();
        rb.isKinematic = true;
        rb.useGravity = false;

        mouthLight = NewLight("MouthLight", bones["Head_M"], 180f);
        beamLight = NewLight("BeamLight", transform, 300f);
        core = NewBeam("BeamCore", new Color(6f, 4f, 2f), out coreMat);
        glow = NewBeam("BeamGlow", new Color(2.6f, 0.75f, 0.12f), out glowMat);
        sightline = NewBeam("BeamSightline", SightlineColor, out sightMat);
        chargeOrb = NewOrb("ChargeOrb", bones["Head_M"], out orbMat);
        voice = NewSound("KaijuVoice", bones["Head_M"], 2500f);
        limb = NewSound("KaijuLimb", bones["Chest_M"], 1200f);
        ground = NewSound("KaijuGround", transform, 2000f);
    }

    public void Attach(int i, Building node)
    {
        if (node == null) return;
        Nodes[i] = node;
        attached[i] = true;
        if (ownNodeIds.Add(node.persistentID.Id)) NodeIds.Add(node.persistentID.Id);
        nodeParts[i] = node.GetComponentInChildren<UnitPart>(true);
        foreach (Collider c in node.GetComponentsInChildren<Collider>(true))
        {
            if (c is SphereCollider sphere) sphere.radius = HitboxRadius(i);
            if (popped[i]) c.enabled = false;
            own.Add(c);
        }
        // The game does not sync unitName: each joined player's copy names its spot itself.
        node.unitName = "KAIJU " + KaijuRig.Spots[i].Name;
        if (UnitRegistry.TryGetPersistentUnit(node.persistentID, out PersistentUnit record)) record.unitName = node.unitName;
        node.transform.position = SpotWorld(i);
        if (i == KaijuRig.HeartIndex)
        {
            ClearHeartHide();
            UnitPart heart = nodeParts[i];
            if (heart != null && !popped[i])
            {
                foreach (GameObject hull in torso)
                {
                    var hide = hull.AddComponent<KaijuHeartHide>();
                    hide.Heart = heart;
                    heartHides.Add(hide);
                }
            }
        }
        RefreshMapMarker();
    }

    private void RefreshMapMarker()
    {
        int want = -1;
        if (Alive(KaijuRig.HeartIndex)) want = KaijuRig.HeartIndex;
        else if (Alive(4)) want = 4;
        else
        {
            for (int i = 0; i < Nodes.Length; i++)
                if (Alive(i)) { want = i; break; }
        }
        mapMarkerIndex = want;
        SuppressGuardMapIcons();
    }

    private void SuppressGuardMapIcons()
    {
        if (Application.isBatchMode) return;
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null) return;
        for (int i = 0; i < Nodes.Length; i++)
        {
            Building n = Nodes[i];
            if (n == null || i == mapMarkerIndex) continue;
            if (map.iconLookup.TryGetValue(n, out UnitMapIcon icon) && icon != null)
            {
                map.RemoveIcon(icon);
                icon.RemoveIcon();
            }
        }
        if (mapMarkerIndex >= 0 && Nodes[mapMarkerIndex] != null && !Nodes[mapMarkerIndex].disabled &&
            !map.iconLookup.ContainsKey(Nodes[mapMarkerIndex]))
            map.AddIcon(Nodes[mapMarkerIndex].persistentID);
    }

    public static void Restyle(Missile missile)
    {
        if (missile == null || KaijuAssets.Spike == null || missile.transform.Find("KaijuSpike") != null) return;
        foreach (MeshRenderer r in missile.GetComponentsInChildren<MeshRenderer>(true)) r.forceRenderingOff = true;
        GameObject spike = Instantiate(KaijuAssets.Spike, missile.transform, false);
        spike.name = "KaijuSpike";
        spike.transform.localScale = Vector3.one * (60f / Mathf.Max(0.001f, missile.transform.lossyScale.x));
    }

    public Vector3 BeamEnd(Vector3 from, Vector3 dir, out RaycastHit hit)
    {
        hit = default;
        int n = Physics.RaycastNonAlloc(from, dir, Hits, KaijuRules.LaserRange, ~0, QueryTriggerInteraction.Ignore);
        float best = KaijuRules.LaserRange;
        for (int i = 0; i < n; i++)
        {
            if (Owns(Hits[i].collider) || Hits[i].distance >= best) continue;
            best = Hits[i].distance;
            hit = Hits[i];
        }
        return from + dir * best;
    }

    private Vector3 ClampedAimDirection(Vector3 from, Vector3 targetLocal)
    {
        Vector3 raw = targetLocal - from;
        if (raw.sqrMagnitude < 1e-4f) return transform.forward;
        Vector3 localDir = transform.InverseTransformDirection(raw.normalized);
        float yawDeg = Mathf.Clamp(Mathf.Atan2(localDir.x, localDir.z) * Mathf.Rad2Deg, -70f, 70f);
        float horiz = new Vector2(localDir.x, localDir.z).magnitude;
        float pitchDeg = Mathf.Clamp(Mathf.Atan2(localDir.y, horiz) * Mathf.Rad2Deg, -45f, 60f);
        float pRad = pitchDeg * Mathf.Deg2Rad, yRad = yawDeg * Mathf.Deg2Rad;
        var clamped = new Vector3(Mathf.Sin(yRad) * Mathf.Cos(pRad), Mathf.Sin(pRad), Mathf.Cos(yRad) * Mathf.Cos(pRad));
        return transform.TransformDirection(clamped).normalized;
    }

    private void LateUpdate()
    {
        float dt = Time.deltaTime;
        if (Smooth && shownStart >= 0f)
        {
            float k = 1f - Mathf.Exp(-dt * 3f);
            shownPos = new GlobalPosition(Vector3.Lerp(shownPos.AsVector3(), Position.AsVector3(), k));
            shownYaw = Mathf.LerpAngle(shownYaw, Yaw, k);
            shownAim = Vector3.Lerp(shownAim, Aim.AsVector3(), 1f - Mathf.Exp(-dt * 12f));
        }
        else
        {
            shownPos = Position;
            shownYaw = Yaw;
            shownAim = Aim.AsVector3();
        }
        transform.SetPositionAndRotation(shownPos.ToLocalPosition(), Quaternion.Euler(0f, shownYaw, 0f));

        float speed = KaijuRig.Playback(Action) * (Action == KaijuAction.Walk || Action == KaijuAction.Rise ? WalkPlayback : 1f);
        animator.speed = speed;
        if (Action != shownAction || !Mathf.Approximately(ActionStart, shownStart))
        {
            string state = KaijuRig.State(Action);
            float seek = PendingSeekElapsed;
            PendingSeekElapsed = -1f;
            if (seek > 0.05f)
            {
                float clipLen = ClipLength(Action);
                float norm = clipLen > 0.01f ? (seek * speed) / clipLen : 0f;
                if (Action == KaijuAction.Walk || Action == KaijuAction.Idle || Action == KaijuAction.LaserFire || Action == KaijuAction.Rise)
                    norm = Mathf.Repeat(norm, 1f);
                else
                    norm = Mathf.Clamp01(norm);
                animator.Play(state, 0, norm);
            }
            else if (Action == shownAction) animator.Play(state, 0, 0f);
            else animator.CrossFadeInFixedTime(state, Action == KaijuAction.Death ? 0.3f : 0.6f);

            if (Action == KaijuAction.Death) deathCrashSpawned = false;
            if ((Action == KaijuAction.Death || Action == KaijuAction.Roar) && seek <= 0.5f)
                WorldEffectCamera.Shake(Chest, 30000f, 1.6f);
            Sound(Action, seek);
            shownAction = Action;
            shownStart = ActionStart;
        }

        if (pendingVoiceClip != null && Time.time >= pendingVoiceAt)
        {
            AudioClip clip = pendingVoiceClip;
            pendingVoiceClip = null;
            voice.loop = false;
            voice.pitch = pendingVoicePitch;
            voice.PlayOneShot(clip, pendingVoiceVol);
            Sounds++;
        }

        GroundLimbs(dt);
        AimHead(dt);
        PoseNodes();
        Footfalls();
        Effects(dt);
    }

    private static float ClipLength(KaijuAction a) => a switch
    {
        KaijuAction.Idle => 8f,
        KaijuAction.Walk or KaijuAction.Rise or KaijuAction.Death => 6f,
        KaijuAction.Roar => 4.5f,
        KaijuAction.LaserCharge => 3f,
        KaijuAction.LaserFire => 2f,
        KaijuAction.Spike => 3.2f,
        KaijuAction.SwipeL or KaijuAction.SwipeR => 2.6f,
        KaijuAction.Flinch => 1.2f,
        _ => 1f,
    };

    private void GroundLimbs(float dt)
    {
        if (Action == KaijuAction.Rise)
        {
            for (int i = 0; i < planted.Length; i++) planted[i] = 0f;
            FootGap = 0f;
            return;
        }
        AnimatorStateInfo info = animator.GetCurrentAnimatorStateInfo(0);
        bool walking = info.IsName("Walk") && !animator.IsInTransition(0);
        bool foreGrounded = Action == KaijuAction.Walk || Action == KaijuAction.Idle ||
            Action == KaijuAction.LaserCharge || Action == KaijuAction.LaserFire;
        float phase = Mathf.Repeat(info.normalizedTime, 1f), gap = 0f;
        for (int i = 0; i < KaijuRig.Limbs.Length; i++)
        {
            KaijuRig.Limb l = KaijuRig.Limbs[i];
            Vector3 contact = LowestOf(l.Contact);
            bool hit = Surface(contact, out float groundY);
            footGround[i] = hit ? new Vector3(contact.x, groundY, contact.z) : contact;
            bool spikePushUp = l.Fore && Action == KaijuAction.Spike && hit && contact.y < groundY;
            bool bearing = !l.Fore || foreGrounded || spikePushUp;
            bool want = hit && bearing && Action != KaijuAction.Death && (!walking || l.Planted(phase));
            planted[i] = Mathf.MoveTowards(planted[i], want ? 1f : 0f, dt * 6f);
            if (planted[i] <= 0f) continue;

            Transform end = bones[l.End];
            Quaternion endRotation = end.rotation;
            float lift = hit ? groundY - contact.y : 0f;
            if (spikePushUp && lift < 0f) lift = 0f;
            Solve(bones[l.Root], bones[l.Mid], end, end.position + Vector3.up * lift, planted[i]);
            end.rotation = endRotation;
            if (hit && planted[i] >= 1f && (!l.Fore || foreGrounded))
                gap = Mathf.Max(gap, Mathf.Abs(LowestOf(l.Contact).y - groundY));
        }
        FootGap = gap;
    }

    private bool Surface(Vector3 from, out float y)
    {
        int n = Physics.RaycastNonAlloc(from + Vector3.up * 300f, Vector3.down, Hits, 600f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore);
        y = float.MinValue;
        for (int i = 0; i < n; i++)
            if (!Owns(Hits[i].collider) && Hits[i].point.y > y) y = Hits[i].point.y;
        if (y > float.MinValue && Datum.origin != null)
            y = Mathf.Max(y, Datum.LocalSeaY - 220f);
        return y > float.MinValue;
    }

    private Vector3 LowestOf(string[] names)
    {
        Vector3 low = bones[names[0]].position;
        for (int i = 1; i < names.Length; i++)
        {
            Vector3 p = bones[names[i]].position;
            if (p.y < low.y) low = p;
        }
        return low;
    }

    private static void Solve(Transform root, Transform mid, Transform end, Vector3 target, float weight)
    {
        Vector3 a = root.position, b = mid.position;
        float l1 = Vector3.Distance(a, b), l2 = Vector3.Distance(b, end.position);
        Vector3 toward = target - a;
        float reach = Mathf.Clamp(toward.magnitude, 0.01f, (l1 + l2) * 0.999f);
        Vector3 dir = toward.normalized, side = Vector3.Cross(dir, b - a);
        if (side.sqrMagnitude < 1e-8f) return;
        float bend = Mathf.Acos(Mathf.Clamp((l1 * l1 + reach * reach - l2 * l2) / (2f * l1 * reach), -1f, 1f)) * Mathf.Rad2Deg;
        Vector3 knee = a + Quaternion.AngleAxis(bend, side.normalized) * dir * l1;
        root.rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(b - a, knee - a), weight) * root.rotation;
        Vector3 m = mid.position;
        mid.rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(end.position - m, target - m), weight) * mid.rotation;
    }

    private void AimHead(float dt)
    {
        bool beam = Action == KaijuAction.LaserCharge || Action == KaijuAction.LaserFire;
        bool look = Action == KaijuAction.Walk || Action == KaijuAction.Idle || Action == KaijuAction.Spike;
        float want = HasAim && (beam || look) ? (beam ? 1f : 0.6f) : 0f;
        aimWeight = Mathf.MoveTowards(aimWeight, want, dt * 0.8f);
        if (aimWeight <= 0.001f) return;

        Transform head = bones["Head_M"];
        Vector3 headWorld = bones["HeadEnd_M"].position - head.position;
        Vector3 facing = transform.InverseTransformDirection(headWorld);
        Vector3 wanted = transform.InverseTransformDirection(new GlobalPosition(shownAim).ToLocalPosition() - Mouth);
        float dy = Mathf.DeltaAngle(Mathf.Atan2(facing.x, facing.z) * Mathf.Rad2Deg, Mathf.Atan2(wanted.x, wanted.z) * Mathf.Rad2Deg);
        float dp = Mathf.Atan2(wanted.y, new Vector2(wanted.x, wanted.z).magnitude) * Mathf.Rad2Deg -
                   Mathf.Atan2(facing.y, new Vector2(facing.x, facing.z).magnitude) * Mathf.Rad2Deg;
        dy = Mathf.Clamp(dy, -70f, 70f) * aimWeight / AimChain.Length;
        dp = Mathf.Clamp(dp, -45f, 60f) * aimWeight / AimChain.Length;
        Vector3 horiz = Vector3.ProjectOnPlane(headWorld, transform.up);
        Vector3 pitchAxis = horiz.sqrMagnitude > 1e-6f ? Vector3.Cross(transform.up, horiz).normalized : transform.right;
        Quaternion yawStep = Quaternion.AngleAxis(dy, transform.up);
        Quaternion pitchStep = Quaternion.AngleAxis(-dp, yawStep * pitchAxis);
        Quaternion step = pitchStep * yawStep;
        foreach (string name in AimChain)
        {
            Transform t = bones[name];
            t.rotation = step * t.rotation;
        }
    }

    private void PoseNodes()
    {
        if (!IsServerOwned && Time.time >= nextScan && Array.IndexOf(Nodes, null) >= 0)
        {
            nextScan = Time.time + 1f;
            ScanNodes();
        }
        int frame = Time.frameCount;
        if (popVfxFrame != frame)
        {
            popVfxFrame = frame;
            popVfxCount = 0;
        }
        int broken = 0;
        int eyesAlive = 0;
        bool needMarkerRefresh = false;
        for (int i = 0; i < Nodes.Length; i++)
        {
            Building node = Nodes[i];
            if (node != null && !node.disabled)
            {
                node.transform.SetPositionAndRotation(SpotWorld(i), transform.rotation);
                if (KaijuRig.Spots[i].Kind == Weakspot.Eye) eyesAlive++;
            }
            else if (Dead(i) && !popped[i])
            {
                if (SuppressPopVfx || popVfxCount < MaxPopVfxPerFrame)
                {
                    Pop(i);
                    if (i == mapMarkerIndex) needMarkerRefresh = true;
                }
            }
            if (popped[i] && i != KaijuRig.HeartIndex) broken++;
        }
        Broken = broken;
        if (needMarkerRefresh) RefreshMapMarker();
        if (!enragedShown && broken * 2 >= KaijuRig.Spots.Length - 1) SetEnraged(true);
        if (eyesAlive != lastEyeAlive && eyeOuterRenderer != null)
        {
            lastEyeAlive = eyesAlive;
            Color eyeCol = eyesAlive == 0 ? Color.black : new Color(1f, 0.55f, 0.1f) * (eyesAlive == 1 ? 2f : 6f);
            eyeBlock.SetColor(ShaderIds.EmissionColor, eyeCol);
            eyeOuterRenderer.SetPropertyBlock(eyeBlock);
        }
        if (Time.time >= nextTrack)
        {
            nextTrack = Time.time + 1f;
            KeepTracked();
            SuppressGuardMapIcons();
        }
    }

    private void KeepTracked()
    {
        foreach (Building node in Nodes)
            if (node != null && !node.disabled) node.UpdateGridNow();
        foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
        {
            if (hq == null) continue;
            foreach (Building node in Nodes)
                if (node != null && !node.disabled && node.NetworkHQ != hq)
                    hq.GetTrackingData(node.persistentID)?.UpdateInfo(node.GlobalPosition());
        }
    }

    private void ScanNodes()
    {
        List<Unit> units = UnitRegistry.allUnits;
        for (int u = 0; u < units.Count; u++)
        {
            if (!(units[u] is Building b) || b.UniqueName == null || !b.UniqueName.StartsWith(nodePrefix, StringComparison.Ordinal)) continue;
            if (int.TryParse(b.UniqueName.AsSpan(nodePrefix.Length), out int i) && i >= 0 && i < Nodes.Length && Nodes[i] != b) Attach(i, b);
        }
    }

    private void Pop(int i)
    {
        popped[i] = true;
        if (blisters[i] != null) blisters[i].enabled = false;
        if (Nodes[i] != null)
            foreach (Collider c in Nodes[i].GetComponentsInChildren<Collider>(true)) c.enabled = false;
        if (i == KaijuRig.HeartIndex) ClearHeartHide();
        if (SuppressPopVfx) return;
        popVfxCount++;
        Vector3 at = SpotWorld(i);
        Vector3 outDir = at - Chest;
        Quaternion rot = outDir.sqrMagnitude > 1e-4f ? Quaternion.FromToRotation(Vector3.up, outDir) : Quaternion.identity;
        ParticleFx.Spawn("ops-rod-impact", at, rot, 1.6f);
        ParticleFx.Spawn("fx-fuel-fireball", at, Quaternion.identity, 4f);
        WorldEffectCamera.Shake(at, 15000f, 1f);
    }

    private void Footfalls()
    {
        if (Action == KaijuAction.Rise)
        {
            walkPhase = -1f;
            return;
        }
        AnimatorStateInfo info = animator.GetCurrentAnimatorStateInfo(0);
        if (!info.IsName("Walk") || animator.IsInTransition(0))
        {
            walkPhase = -1f;
            return;
        }
        float phase = Mathf.Repeat(info.normalizedTime, 1f);
        if (walkPhase >= 0f)
            for (int i = 0; i < KaijuRig.Limbs.Length; i++)
            {
                float at = KaijuRig.Limbs[i].Landing;
                if (!(walkPhase < phase ? walkPhase < at && at <= phase : at > walkPhase || at <= phase)) continue;
                Vector3 foot = footGround[i];
                SpawnSurfaceBurst(foot, 5.5f);
                WorldEffectCamera.Shake(foot, 20000f, 0.8f);
                OnStomp?.Invoke(foot);
                Step(foot);
            }
        walkPhase = phase;
    }

    private static void SpawnSurfaceBurst(Vector3 pos, float dustScale)
    {
        if (pos.y <= Datum.LocalSeaY && GameAssets.i != null && GameAssets.i.splash_large != null &&
            SceneSingleton<ParticleEffectManager>.i != null)
        {
            Vector3 at = new Vector3(pos.x, Datum.LocalSeaY, pos.z);
            SceneSingleton<ParticleEffectManager>.i.GetPrefabEffect(GameAssets.i.splash_large)
                .Play(at, Quaternion.LookRotation(Vector3.up));
            return;
        }
        ParticleFx.Spawn("fx-collapse-dust", pos, Quaternion.identity, dustScale);
    }

    private void Effects(float dt)
    {
        float t = Time.time - ActionStart;
        float mouth = Action == KaijuAction.LaserCharge ? Mathf.Clamp01(t / 3f) * 30f
            : Action == KaijuAction.LaserFire ? 45f + 10f * Mathf.Sin(Time.time * 37f)
            : Action == KaijuAction.Roar ? 6f : 0f;
        Vector3 mouthPos = Mouth;
        mouthLight.transform.position = mouthPos;
        mouthLight.intensity = Mathf.MoveTowards(mouthLight.intensity, mouth, dt * 60f);
        mouthLight.enabled = mouthLight.intensity > 0.01f;

        if (Action == KaijuAction.Rise && Time.time >= nextBreachFx)
        {
            Vector3 chest = Chest;
            if (Surface(chest, out float sy) && Mathf.Abs(chest.y - sy) < 350f)
            {
                nextBreachFx = Time.time + 0.65f;
                SpawnSurfaceBurst(new Vector3(chest.x, sy, chest.z), 6.5f);
            }
            else if (chest.y <= Datum.LocalSeaY + 350f && chest.y >= Datum.LocalSeaY - 250f)
            {
                nextBreachFx = Time.time + 0.65f;
                SpawnSurfaceBurst(new Vector3(chest.x, Datum.LocalSeaY, chest.z), 6.5f);
            }
        }

        if (Action == KaijuAction.Death && !deathCrashSpawned && t >= 4.8f)
        {
            deathCrashSpawned = true;
            Vector3 chest = Chest;
            float crashY = Surface(chest, out float sy) ? sy : Datum.LocalSeaY;
            SpawnSurfaceBurst(new Vector3(chest.x, crashY, chest.z), 7.5f);
            WorldEffectCamera.Shake(chest, 25000f, 1.4f);
        }

        bool charging = Action == KaijuAction.LaserCharge;
        if (chargeOrb != null)
        {
            chargeOrb.SetActive(charging);
            if (charging)
            {
                float frac = Mathf.Clamp01(t / 3f);
                float pulse = 1f + 0.12f * Mathf.Sin(Time.time * 28f);
                float diameter = Mathf.Lerp(6f, 44f, frac) * pulse / Mathf.Max(0.01f, bones["Head_M"].lossyScale.x);
                chargeOrb.transform.position = mouthPos;
                chargeOrb.transform.localScale = Vector3.one * diameter;
                if (orbMat != null)
                    orbMat.SetColor(ShaderIds.BaseColor, Color.Lerp(Hot, new Color(6f, 4.5f, 2f), frac));
            }
        }
        bool showSight = charging && HasAim;
        sightline.enabled = showSight;
        if (showSight)
        {
            Vector3 sDir = ClampedAimDirection(mouthPos, new GlobalPosition(shownAim).ToLocalPosition());
            Vector3 sEnd = BeamEnd(mouthPos, sDir, out _);
            float pulse = 0.55f + 0.45f * Mathf.Sin(Time.time * 24f);
            sightline.SetPosition(0, mouthPos);
            sightline.SetPosition(1, sEnd);
            sightline.startWidth = 3f + 2f * pulse;
            sightline.endWidth = 4f + 2f * pulse;
            Color sc = SightlineColor;
            sc.a = 0.35f + 0.45f * pulse;
            sightMat.SetColor(ShaderIds.BaseColor, sc);
        }

        bool firing = Action == KaijuAction.LaserFire && HasAim;
        core.enabled = glow.enabled = beamLight.enabled = firing;
        if (firing)
        {
            Vector3 dir = ClampedAimDirection(mouthPos, new GlobalPosition(shownAim).ToLocalPosition());
            Vector3 end = BeamEnd(mouthPos, dir, out RaycastHit hit);
            float flicker = 1f + 0.15f * Mathf.Sin(Time.time * 53f) + 0.1f * Mathf.Sin(Time.time * 17f);
            core.SetPosition(0, mouthPos);
            core.SetPosition(1, end);
            core.startWidth = 40f * flicker;
            core.endWidth = 60f * flicker;
            glow.SetPosition(0, mouthPos);
            glow.SetPosition(1, end);
            glow.startWidth = 120f * flicker;
            glow.endWidth = 220f * flicker;
            Vector2 scroll = new Vector2(-Time.time * 3.2f, 0f);
            coreMat.SetTextureOffset(ShaderIds.BaseMap, scroll);
            glowMat.SetTextureOffset(ShaderIds.BaseMap, scroll * 0.7f);
            beamLight.transform.position = end - dir * 60f;
            beamLight.intensity = 60f * flicker;
            if (hit.collider != null && Time.time >= nextBeamFx)
            {
                nextBeamFx = Time.time + 0.50f;
                ParticleFx.Spawn("fx-fuel-fireball", hit.point, Quaternion.identity, 1.9f);
                WorldEffectCamera.Shake(hit.point, 6000f, 0.5f);
            }
        }

        bool heartOpen = Broken >= KaijuRules.HeartGuard;
        for (int i = 0; i < blisters.Length; i++)
        {
            if (blisters[i] == null || popped[i]) continue;
            bool heart = i == KaijuRig.HeartIndex;
            float hp = nodeParts[i] != null ? Mathf.Clamp01(nodeParts[i].hitPoints / 100f) : 1f;
            float freq = heart ? (heartOpen ? 6f : 1.6f) : Mathf.Lerp(5.5f, 2.4f, hp);
            float pulse = 3.5f + 2.5f * Mathf.Sin(Time.time * freq + i * 1.7f);
            if (heart) pulse = heartOpen ? pulse * 3f : 0.35f;
            Color tint = Color.Lerp(HotBroken, Hot, hp);
            block.SetColor(ShaderIds.EmissionColor, tint * pulse);
            blisters[i].SetPropertyBlock(block);
        }
    }

    private void Sound(KaijuAction action, float elapsed = 0f)
    {
        pendingVoiceClip = null;
        if (action != KaijuAction.LaserFire) voice.loop = false;
        if (action != KaijuAction.Spike && action != KaijuAction.SwipeL && action != KaijuAction.SwipeR) limb.Stop();
        if (elapsed > 0.5f && action != KaijuAction.LaserFire)
        {
            voice.Stop();
            return;
        }
        switch (action)
        {
            case KaijuAction.Roar:
                PlayDelayedOneShot("kaiju-roar", 1f / 1.45f, Mathf.Max(0f, 0.4f - elapsed), 1.8f);
                break;
            case KaijuAction.LaserCharge:
                Play(voice, "kaiju-charge", 1f, primaryBoss: true);
                break;
            case KaijuAction.LaserFire:
                PlayLoop(voice, "kaiju-beam", 1f / 1.45f);
                break;
            case KaijuAction.Flinch:
                PlayOneShotImmediate(voice, "kaiju-shriek", UnityEngine.Random.Range(0.92f, 1.06f), 1.8f);
                break;
            case KaijuAction.Death:
                Play(voice, "kaiju-bellow", 1f / 1.6f, primaryBoss: true);
                Play(ground, "building-collapse", 0.5f, 4.8f, primaryBoss: true);
                break;
            case KaijuAction.Spike:
                limb.transform.SetParent(bones["Chest_M"], false);
                Play(limb, "kaiju-spike", 1f, KaijuRig.SpikeRelease / KaijuRig.Playback(action));
                break;
            case KaijuAction.SwipeL:
            case KaijuAction.SwipeR:
                limb.transform.SetParent(bones[action == KaijuAction.SwipeL ? "Wrist_L" : "Wrist_R"], false);
                Play(limb, "kaiju-swipe", 1f, KaijuRig.SwipeHitStart / KaijuRig.Playback(action) - 0.5f);
                break;
            default:
                voice.Stop();
                break;
        }
    }

    private void PlayDelayedOneShot(string clipName, float pitch, float delay, float volume)
    {
        voice.Stop();
        AudioClip clip = SfxClips.Get(clipName);
        if (clip == null) return;
        if (delay <= 0.01f)
        {
            voice.pitch = pitch;
            voice.PlayOneShot(clip, volume);
            Sounds++;
            return;
        }
        pendingVoiceClip = clip;
        pendingVoicePitch = pitch;
        pendingVoiceVol = volume;
        pendingVoiceAt = Time.time + delay;
    }

    private void PlayOneShotImmediate(AudioSource source, string clipName, float pitch, float volume)
    {
        source.Stop();
        AudioClip clip = SfxClips.Get(clipName);
        if (clip == null) return;
        source.pitch = pitch;
        source.PlayOneShot(clip, volume);
        Sounds++;
    }

    private void PlayLoop(AudioSource source, string clipName, float pitch)
    {
        source.Stop();
        AudioClip clip = SfxClips.Get(clipName);
        if (clip == null) return;
        source.clip = clip;
        source.pitch = pitch;
        source.loop = true;
        source.Play();
        Sounds++;
    }

    private void Play(AudioSource source, string clipName, float pitch, float delay = 0f, bool primaryBoss = false)
    {
        source.Stop();
        source.loop = false;
        AudioClip clip = SfxClips.Get(clipName);
        if (clip == null) return;
        if (!primaryBoss && !FxVoiceBus.TryOneShot(delay + clip.length / pitch)) return;
        source.clip = clip;
        source.pitch = pitch;
        source.PlayDelayed(delay);
        Sounds++;
    }

    private void Step(Vector3 foot)
    {
        AudioClip clip = SfxClips.Get("kaiju-step");
        if (clip == null || !FxVoiceBus.TryOneShot(clip.length)) return;
        ground.transform.position = foot;
        ground.pitch = UnityEngine.Random.Range(0.85f, 1.1f);
        ground.PlayOneShot(clip);
        Sounds++;
    }

    private static AudioSource NewSound(string name, Transform parent, float near)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        AudioSource source = go.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 1f;
        source.dopplerLevel = 0f;
        source.priority = 0;
        source.rolloffMode = AudioRolloffMode.Logarithmic;
        source.minDistance = near;
        source.maxDistance = 40000f;
        BoscaliSummer.Core.Effects.Fx.AudioKit.Route(source, BoscaliSummer.Core.Effects.Fx.AudioMixerKind.Effects);
        return source;
    }

    private static Light NewLight(string name, Transform parent, float range)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        Light light = go.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = new Color(1f, 0.5f, 0.15f);
        light.range = range;
        light.intensity = 0f;
        light.shadows = LightShadows.None;
        light.enabled = false;
        return light;
    }

    private static Shader UnlitShader()
    {
        if (cachedUnlitShader == null)
        {
            cachedUnlitShader = Shader.Find("Universal Render Pipeline/Unlit");
            if (cachedUnlitShader == null) cachedUnlitShader = Shader.Find("Sprites/Default");
        }
        return cachedUnlitShader;
    }

    private static Texture2D BeamTexture()
    {
        if (cachedBeamTex != null) return cachedBeamTex;
        const int w = 64, h = 16;
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.DontUnloadUnusedAsset,
        };
        var px = new Color32[w * h];
        for (int y = 0; y < h; y++)
        {
            float v = (y + 0.5f) / h;
            float radial = Mathf.Pow(Mathf.Sin(v * Mathf.PI), 1.8f);
            for (int x = 0; x < w; x++)
            {
                float u = (float)x / w;
                float axial = 0.78f + 0.22f * Mathf.Sin(u * 4f * Mathf.PI);
                byte val = (byte)Mathf.Clamp(Mathf.RoundToInt(radial * axial * 255f), 0, 255);
                px[y * w + x] = new Color32(val, val, val, val);
            }
        }
        tex.SetPixels32(px);
        tex.Apply(false, true);
        cachedBeamTex = tex;
        return tex;
    }

    private LineRenderer NewBeam(string name, Color color, out Material material)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        LineRenderer line = go.AddComponent<LineRenderer>();
        line.positionCount = 2;
        line.useWorldSpace = true;
        line.numCapVertices = 6;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        material = new Material(UnlitShader());
        MakeAdditive(material);
        Texture2D tex = BeamTexture();
        material.SetTexture(ShaderIds.BaseMap, tex);
        material.SetTexture(ShaderIds.MainTex, tex);
        material.SetColor(ShaderIds.BaseColor, color);
        material.color = color;
        line.sharedMaterial = material;
        line.enabled = false;
        return line;
    }

    private GameObject NewOrb(string name, Transform parent, out Material material)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        go.name = name;
        go.transform.SetParent(parent, false);
        Collider c = go.GetComponent<Collider>();
        if (c != null) Destroy(c);
        Renderer r = go.GetComponent<Renderer>();
        material = new Material(UnlitShader());
        MakeAdditive(material);
        material.SetColor(ShaderIds.BaseColor, Hot);
        material.color = Hot;
        if (r != null)
        {
            r.sharedMaterial = material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
        }
        go.SetActive(false);
        return go;
    }

    private void OnDestroy()
    {
        ClearHeartHide();
        foreach (uint id in ownNodeIds) NodeIds.Remove(id);
        ownNodeIds.Clear();
        if (coreMat != null) Destroy(coreMat);
        if (glowMat != null) Destroy(glowMat);
        if (sightMat != null) Destroy(sightMat);
        if (orbMat != null) Destroy(orbMat);
    }

    private static void MakeAdditive(Material m)
    {
        if (!m.shader.name.StartsWith("Universal Render Pipeline", StringComparison.Ordinal)) return;
        m.SetFloat(ShaderIds.Surface, 1f);
        m.SetFloat(ShaderIds.Blend, 2f);
        m.SetFloat(ShaderIds.SrcBlend, (float)UnityEngine.Rendering.BlendMode.One);
        m.SetFloat(ShaderIds.DstBlend, (float)UnityEngine.Rendering.BlendMode.One);
        m.SetFloat(ShaderIds.ZWrite, 0f);
        m.SetOverrideTag("RenderType", "Transparent");
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
    }
}

internal sealed class KaijuHeartHide : MonoBehaviour, IDamageable
{
    public UnitPart Heart;

    public void TakeDamage(float pierce, float blast, float affected, float fire, float impact, PersistentID dealer)
    {
        if (Heart == null) return;
        Heart.TakeDamage(pierce, blast, affected, fire, impact, dealer);
    }

    public void ApplyDamage(float pierce, float blast, float fire, float impact)
    {
        if (Heart == null) return;
        Heart.ApplyDamage(pierce, blast, fire, impact);
    }

    public void TakeShockwave(Vector3 origin, float overpressure, float blastPower) { }
    public void Break(Vector3 velocity, Vector3 relativePos) { }
    public ArmorProperties GetArmorProperties() => Heart != null ? Heart.GetArmorProperties() : null;
    public Unit GetUnit() => Heart != null ? Heart.GetUnit() : null;
    public float GetMass() => Heart != null ? Heart.GetMass() : 0f;
    public Transform GetTransform() => Heart != null ? Heart.GetTransform() : transform;
}
