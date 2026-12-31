using System.Collections.Generic;
using System;
using UnityEngine.Rendering;
using UnityEngine;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Cysharp.Threading.Tasks;
using Mirage.Serialization;
using Mirage;
using NuclearOption.Networking;
using NuclearOption.SceneLoading;

namespace BoscaliSummer.Features.Airframes.Runtime;

// Modelled on the native AeroPart rules (SFB-81 Darkreach, MRB-100 Centurion): no part is a
// criticalPart; a damaged lifting surface keeps lerp(.5, 1, hp/100) of its lift (AeroPart.ApplyDamage); a section
// separates when its joint strength (hp - structuralThreshold) / (100 - structuralThreshold) can no longer carry
// its air load; what it carried (children, lift, mass) leaves with it. The unit dies the native ways: crew section
// lost, ejection (AI: over 12% of parts detached), or ground impact.
internal sealed partial class MegaplaneDamage : MonoBehaviour
{
    // The crew and keel share a continuous hull. Losing one disables the aircraft.
    internal static readonly HashSet<string> Critical = new HashSet<string> { "cockpit", "fuselage_F", "fuselage_R", "body_F" };
    private static readonly HashSet<string> Core = new HashSet<string> { "nose", "intake_L", "intake_R", "reactor" };
    private const float EffectScale = .80f;
    // Air load against joint strength: a section at full health never fails; at CornerSpeed and 1 g one below
    // ~6% strength tears off, more with speed squared and load factor (native joints scale the same way).
    private const float LiftLoad = .06f, BodyLoad = .03f, CornerSpeed = 120f, WreckLoad = .04f, WreckMax = 2.5f;
    // Only a locally wounded joint can unzip. Damage to a shared mount used to shed intact fairings.
    private const float FragmentLoad = .15f, MaxFailingStrength = .25f;
    private const int BreaksPerCheck = 3;
    // A side below this share of its lift, or this rolling moment, cannot be trimmed: the hull falls like a wreck.
    private const float DeadSide = .3f, DeadRoll = .45f, ListGain = 120f;

    private Aircraft aircraft;
    private AeroPart rootPart;
    private AeroPart[] parts;
    private AeroPart[] forebody;
    private float[] sectionMass, liftArea, liftArm, pitchArea, yawArea;
    private bool[] fragment;
    private readonly Dictionary<AeroPart, AeroPart> mount = new Dictionary<AeroPart, AeroPart>();
    private readonly HashSet<Transform> scaled = new HashSet<Transform>();
    private readonly HashSet<AeroPart> dirty = new HashSet<AeroPart>();
    // A dedicated server never runs the detach locally (RpcBreakPart needs a client), so IsDetached stays false there.
    private readonly HashSet<AeroPart> broken = new HashSet<AeroPart>();
    private readonly List<INetworkPlayer> departedPlayers = new List<INetworkPlayer>();
    private MegaplaneFx fx;
    private float nextCheck, wreckTime, totalMass;
    private List<MegaplaneSkinDamage.Live> skins;
    private float nextSkinCheck;

    // Ground impact: terrain contacts reach only the root body (not a critical part), so the simulating peer kills explicitly.
    private static readonly (string mesh, Vector3 point)[] Keel = {
        ("Fuselage_Center", new Vector3(0, -11.8f, 0)), ("Fuselage_Forward", new Vector3(0, -11.8f, 37)), ("Fuselage_Cockpit", new Vector3(0, -12.5f, 84)),
        ("Fuselage_Aft", new Vector3(0, -10, -46.2f)), ("Fuselage_TailCone", new Vector3(0, 6, -99.2f)),
        ("Wing_Tip_L", new Vector3(-167, 6, -51)), ("Wing_Tip_R", new Vector3(167, 6, -51)),
        ("Boom_L", new Vector3(-30, 10, -125.2f)), ("Boom_R", new Vector3(30, 10, -125.2f)),
        ("Pod_L1", new Vector3(-30, -13.2f, 20)), ("Pod_R1", new Vector3(30, -13.2f, 20)),
        ("Pod_L2", new Vector3(-53, -12.2f, 13)), ("Pod_R2", new Vector3(53, -12.2f, 13)),
        ("Pod_L3", new Vector3(-111, -5.8f, -15)), ("Pod_R3", new Vector3(111, -5.8f, -15)),
        ("Pod_L4", new Vector3(-134, -5.1f, -27)), ("Pod_R4", new Vector3(134, -5.1f, -27))
    };
    private const float KillClosing = 14f, ScrapeClosing = 7f, ScrapeSpeed = 48f, PressInTime = 1.5f, UprightDot = .84f;
    private AeroPart[] keelOwners;
    private Vector3 lastOrigin, incoming, incomingSpin;
    private Quaternion lastRotation;
    private bool sweepValid, impacted;
    private float groundTime, groundStep = float.NegativeInfinity;

    internal float LiftL { get; private set; } = 1f;
    internal float LiftR { get; private set; } = 1f;
    internal float PitchAuthority { get; private set; } = 1f;
    internal float YawAuthority { get; private set; } = 1f;
    internal float ForebodyDrag { get; private set; }
    internal float ForebodyYaw { get; private set; }
    internal float DetachedMass { get; private set; }
    internal float AirframeMass => Mathf.Max(1f, aircraft.definition.mass - DetachedMass);
    // Rolling moment of the remaining lift about the centreline: + means the right wing lifts more.
    internal float Roll { get; private set; }
    internal float List => Mathf.Clamp(-Roll * ListGain, -60f, 60f);
    // Lift or trim lost beyond recovery: the flight model lets the hull fall, but the unit lives until it lands,
    // its crew section goes or the crew ejects (native aircraft never die from lost lift alone).
    internal bool Crippled { get; private set; }

    // A section is gone with anything it hangs from; a dedicated server never sees the children detach itself.
    internal bool Gone(AeroPart p)
    {
        for (int depth = 0; depth < 16; depth++)
        {
            if (p == null || p.IsDetached() || broken.Contains(p)) return true;
            if (!mount.TryGetValue(p, out p)) return false;
        }
        return false;
    }

    // What a section hangs from: its parent section, else the hull itself (islands sit on the root).
    internal AeroPart Mount(AeroPart p) => p != null && mount.TryGetValue(p, out AeroPart m) ? m : aircraft.GetComponent<AeroPart>();

    internal static bool IsCritical(AeroPart p) =>
        p != null && (p.parentUnit != null && p.gameObject == p.parentUnit.gameObject || Critical.Contains(p.name));

    internal static bool Detachable(AeroPart p) => p != null && !Core.Contains(p.name) && !IsCritical(p) && p.parentUnit != null && p.gameObject != p.parentUnit.gameObject;

    // Native AeroPart.ApplyDamage: wingEffectiveness = lerp(.5, 1, hp / 100), none once separated.
    private float Effectiveness(int i) => Gone(parts[i]) ? 0f : Mathf.Lerp(.5f, 1f, parts[i].hitPoints * .01f);

    // Native joint strength left over the part's own structuralThreshold (0 for most donor sections).
    private static float Strength(AeroPart p)
    {
        float threshold = p.GetStructuralThreshold();
        return (p.hitPoints - threshold) / Mathf.Max(100f - threshold, 1f);
    }

    private AeroPart FindPart(string name)
    {
        for (int i = 0; i < parts.Length; i++)
            if (parts[i] != null && parts[i].name == name) return parts[i];
        return null;
    }

    private void Awake()
    {
        aircraft = GetComponent<Aircraft>();
        fx = GetComponent<MegaplaneFx>();
        skins = MegaplaneSkinDamage.Bind(gameObject);
        AeroPart[] rawParts = GetComponentsInChildren<AeroPart>(true);
        var partList = new List<AeroPart>(rawParts.Length);
        float massSum = 0f;
        for (int i = 0; i < rawParts.Length; i++)
        {
            AeroPart p = rawParts[i];
            if (p.gameObject == gameObject) { rootPart = p; continue; }
            partList.Add(p);
            massSum += p.mass;
        }
        if (rootPart != null) rootPart.onApplyDamage += _ => dirty.Add(rootPart);
        parts = partList.ToArray();
        sectionMass = new float[parts.Length];
        fragment = new bool[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            sectionMass[i] = parts[i].mass;
            fragment[i] = parts[i].GetComponent<MegaplaneFragment>() != null;
        }
        totalMass = Mathf.Max(massSum, 1f);
        forebody = new AeroPart[MegaplaneForebodyPanel.Sections.Length];
        for (int i = 0; i < forebody.Length; i++) forebody[i] = FindPart(MegaplaneForebodyPanel.Sections[i].name);
        liftArea = new float[parts.Length];
        liftArm = new float[parts.Length];
        pitchArea = new float[parts.Length];
        yawArea = new float[parts.Length];
        var index = new Dictionary<AeroPart, int>(parts.Length);
        for (int i = 0; i < parts.Length; i++)
        {
            AeroPart part = parts[i];
            index[part] = i;
            Transform above = part.transform.parent;
            AeroPart holder = above != null ? above.GetComponentInParent<AeroPart>(true) : null;
            if (holder != null && holder.gameObject != gameObject) mount[part] = holder;
            part.OnDetach += Separate;
            part.onApplyDamage += e => dirty.Add(part);
        }
        // Lift, pitch and yaw come from the Groza's own surfaces: each hitbox mesh's planform, at its span station.
        foreach (MegaplaneHitbox box in GetComponentsInChildren<MegaplaneHitbox>(true))
        {
            if (box.Owner == null || !index.TryGetValue(box.Owner, out int i) || !box.TryGetComponent(out MeshFilter mf) || mf.sharedMesh == null) continue;
            string n = mf.name;
            Bounds local = InFrame(transform, mf.transform, mf.sharedMesh.bounds);
            float area = local.size.x * local.size.z;
            if (n.StartsWith("Wing_") || n.StartsWith("Flap_") || n.StartsWith("Aileron_"))
            {
                liftArm[i] = (liftArm[i] * liftArea[i] + local.center.x * area) / Mathf.Max(liftArea[i] + area, 1e-3f);
                liftArea[i] += area;
            }
            else if (n.StartsWith("Tailplane") || n == "Elevator") pitchArea[i] += area;
            else if (n.StartsWith("Fin_") || n.StartsWith("Rudder_")) yawArea[i] += local.size.y * local.size.z;
        }
        MeshFilter[] meshes = GetComponentsInChildren<MeshFilter>(true);
        keelOwners = new AeroPart[Keel.Length];
        for (int i = 0; i < Keel.Length; i++)
        {
            string targetMesh = Keel[i].mesh;
            for (int m = 0; m < meshes.Length; m++)
            {
                if (meshes[m].name == targetMesh)
                {
                    keelOwners[i] = meshes[m].GetComponentInParent<AeroPart>(true);
                    break;
                }
            }
        }
    }

    // A node's local box as a box in another frame's axes (its eight corners).
    internal static Bounds InFrame(Transform frame, Transform node, Bounds b)
    {
        var local = new Bounds(frame.InverseTransformPoint(node.TransformPoint(b.center)), Vector3.zero);
        for (int c = 0; c < 8; c++)
            local.Encapsulate(frame.InverseTransformPoint(node.TransformPoint(b.center +
                Vector3.Scale(b.extents, new Vector3((c & 1) * 2 - 1, (c >> 1 & 1) * 2 - 1, (c >> 2) * 2 - 1)))));
        return local;
    }

    private void OnEnable()
    {
        impacted = sweepValid = false;
        groundTime = 0f;
    }

    // Stays armed once disabled: a shot-down Groza is exactly the one that must die when it reaches the ground.
    private bool ImpactArmed => !impacted && aircraft != null && aircraft.LocalSim && aircraft.NetId != 0 &&
        aircraft.rb != null && !aircraft.rb.isKinematic && Datum.origin != null;

    private void FixedUpdate()
    {
        if (!ImpactArmed) { sweepValid = false; return; }
        Rigidbody rb = aircraft.rb;
        if (Time.fixedTime - groundStep > 2.5f * Time.fixedDeltaTime) groundTime = 0f;
        Vector3 origin = rb.position - Datum.originPosition;
        Quaternion rotation = rb.rotation;
        incoming = rb.linearVelocity;
        incomingSpin = rb.angularVelocity;
        bool continuous = sweepValid && (origin - lastOrigin).sqrMagnitude < 6400f;
        if (continuous && (origin.y < 235f || aircraft.radarAlt < 230f))
        {
            Vector3 lowest = Vector3.positiveInfinity;
            for (int i = 0; i < Keel.Length; i++)
            {
                AeroPart owner = keelOwners[i];
                if (owner != null && owner.IsDetached()) continue;
                // Swept from last step to this one, so a fast descent cannot tunnel through the terrain skin.
                Vector3 a = lastOrigin + lastRotation * Keel[i].point + Datum.originPosition;
                Vector3 b = origin + rotation * Keel[i].point + Datum.originPosition;
                if ((b - a).sqrMagnitude > .0025f && Physics.Linecast(a, b, out RaycastHit hit, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore) &&
                    Destructive(hit.normal, PointVelocity(hit.point))) { GroundKill(); return; }
                if (b.y < lowest.y) lowest = b;
            }
            if (lowest.y < Datum.LocalSeaY)
            {
                if (Destructive(Vector3.up, PointVelocity(lowest))) { GroundKill(); return; }
                PressIn();
            }
        }
        lastOrigin = origin;
        lastRotation = rotation;
        sweepValid = true;
    }

    private void OnCollisionEnter(Collision collision) => Contact(collision);
    private void OnCollisionStay(Collision collision) => Contact(collision);

    private void Contact(Collision collision)
    {
        if (!ImpactArmed || collision.collider == null) return;
        Collider other = collision.collider;
        if (other.gameObject.layer != PhysicsLayers.Statics && other.gameObject.layer != PhysicsLayers.Water && !(other is TerrainCollider)) return;
        bool tilted = false;
        for (int i = 0; i < collision.contactCount; i++)
        {
            ContactPoint hit = collision.GetContact(i);
            if (Destructive(hit.normal, PointVelocity(hit.point))) { GroundKill(); return; }
            tilted |= Vector3.Dot(transform.up, hit.normal) < UprightDot;
        }
        // A belly slide (holding altitude into rising ground) never closes fast; time it instead.
        // An upright gear-down rollout above 48 m/s is a runway landing (the plane cannot slow quickly), not a press-in.
        if (!aircraft.NetworkgearDeployed || tilted && incoming.sqrMagnitude > ScrapeSpeed * ScrapeSpeed) PressIn();
    }

    private Vector3 PointVelocity(Vector3 at) => incoming + Vector3.Cross(incomingSpin, at - aircraft.rb.worldCenterOfMass);

    // Normals point from the ground toward this body: closing is the speed into the surface, upright compares it with the deck.
    private bool Destructive(Vector3 normal, Vector3 velocity)
    {
        if (normal.sqrMagnitude < .9f) return false;
        float closing = -Vector3.Dot(velocity, normal);
        bool upright = Vector3.Dot(transform.up, normal) >= UprightDot;
        return closing >= KillClosing ||
            (!aircraft.NetworkgearDeployed || !upright) && closing >= ScrapeClosing && velocity.sqrMagnitude > ScrapeSpeed * ScrapeSpeed;
    }

    private void PressIn()
    {
        if (groundStep == Time.fixedTime) return;
        groundStep = Time.fixedTime;
        groundTime += Time.fixedDeltaTime;
        if (groundTime > PressInTime) GroundKill();
    }

    // Same routes as AeroPart impact damage: the server damages directly, an owning client goes through CmdDamage.
    private void GroundKill()
    {
        impacted = true;
        AeroPart critical = FindPart("fuselage_F");
        if (critical != null && Gone(critical)) critical = null;
        if (critical == null)
        {
            for (int i = 0; i < parts.Length; i++)
            {
                AeroPart p = parts[i];
                if (p != null && Critical.Contains(p.name) && !Gone(p)) { critical = p; break; }
            }
        }
        if (critical != null)
        {
            if (aircraft.IsServer) critical.TakeDamage(0f, 0f, 1f, 0f, 1000f, PersistentID.None);
            else aircraft.Damage(critical.id, new DamageInfo(0f, 0f, 0f, 1000f));
        }
        // The crew dies in the impact: the native kill path (server direct, owner through CmdDisableUnit).
        if (!aircraft.disabled) aircraft.DisableUnit();
    }

    internal void AfterHit(AeroPart part)
    {
        if (part == null || !aircraft.IsServer || Gone(part) || Strength(part) > 0f) return;

        if (Detachable(part)) Break(part);
        else if (IsCritical(part))
        {
            if (!aircraft.disabled) aircraft.DisableUnit();
            // Preserve the flight deck and attached bays during the descent. A fatal ground
            // impact may still split the struck section, including on a client-flown aircraft.
            if (part.gameObject != aircraft.gameObject && (impacted || MegaplaneFx.NearGround(part.transform.position)))
                Break(part, true);
        }
    }

    internal void Break(AeroPart part, bool dying = false)
    {
        if (part == null || Gone(part) || !(Detachable(part) || dying && part.parentUnit != null && part.gameObject != part.parentUnit.gameObject)) return;
        Vector3 pos = part.transform.position;
        Vector3 inherited = aircraft.rb.GetPointVelocity(pos);
        Vector3 v = part.TryGetComponent(out MegaplaneForebodyPanel panel)
            ? panel.ReleaseVelocity(inherited) : inherited;
        broken.Add(part);
        if (fx == null) fx = GetComponent<MegaplaneFx>();
        if (fx != null) fx.Breaking(part);
        aircraft.BreakPart(part.id, v, pos - aircraft.transform.position);
        LoseMounts();
    }

    // Held by a section they do not hang from in the part tree: islands kept on the root (stable part IDs) and the tail
    // booms (aft-fuselage children built onto the wing roots). They go when it goes, and fall with it.
    private static readonly (string part, string host)[] Hung = {
        ("pod4_L", "wing2_L"), ("pod4_R", "wing2_R"), ("innerFlap_L", "gearbay_L"), ("innerFlap_R", "gearbay_R"),
        ("noseAssist_L", "fuselage_F"), ("noseAssist_R", "fuselage_F"), ("nozzle_L", "engine_L"), ("nozzle_R", "engine_R")
    };

    // From Break, not the native detach event: a dedicated server never runs the detach (RpcBreakPart needs a client).
    private void LoseMounts()
    {
        if (Lost("fuselage_F")) foreach (AeroPart panel in forebody) Break(panel);
        // The tailplane bridges both fin tips: losing either tears it free, to fall on its own (joined to one side it
        // would sweep through the other fin).
        if (Lost("vstab1_L") || Lost("vstab1_R")) Break(FindPart("hstab"));
        foreach (var (part, host) in Hung) if (Lost(host)) Break(FindPart(part));
    }

    private bool Lost(string name)
    {
        AeroPart p = FindPart(name);
        return p != null && Gone(p);
    }

    // The section a separating part was held by and left with, if any.
    private AeroPart HostOf(UnitPart part)
    {
        foreach (var (name, host) in Hung) if (name == part.name && Lost(host)) return FindPart(host);
        return null;
    }

    private void Separate(UnitPart part)
    {
        // OnDetach also fires when a part further up breaks; only the piece's own break separates it.
        if (Restoring || !part.attachInfo.Broken) return;
        Collider[] piece = part.GetComponentsInChildren<Collider>(true);
        var set = new HashSet<Collider>(piece);
        foreach (Collider hull in AircraftParts.Find<Collider>(aircraft))
            if (!set.Contains(hull))
                foreach (Collider c in piece) Physics.IgnoreCollision(c, hull);
        ScaleEffects(part.transform);
        // Forebody panels carry their own release aerodynamics.
        if (!part.TryGetComponent(out MegaplaneForebodyPanel _)) part.gameObject.AddComponent<MegaplaneDebris>().Host = HostOf(part);

        // The snap of the joint: a jolt toward the lost side, as large as the share of the airframe that left.
        if (aircraft.LocalSim && aircraft.rb != null && !aircraft.rb.isKinematic)
        {
            Vector3 at = transform.InverseTransformPoint(part.transform.position);
            float side = Mathf.Clamp(at.x / 120f, -1f, 1f);
            float share = Mathf.Clamp(part.CalcMassWithChildren() / totalMass, 0f, .25f) * Mathf.Clamp01(aircraft.rb.linearVelocity.magnitude / 95f);
            aircraft.rb.AddRelativeTorque(share * new Vector3(.25f * Mathf.Sign(-at.z), .2f * side, -side), ForceMode.VelocityChange);
        }
    }

    private void Update()
    {
        if (Time.time >= nextSkinCheck)
        {
            nextSkinCheck = Time.time + .5f;
            if (skins != null) foreach (var skin in skins) skin.Sync();
            float opened = 0f, bias = 0f;
            for (int i = 0; i < forebody.Length; i++)
            {
                AeroPart panel = forebody[i];
                float loss = Gone(panel) ? 1f : .15f * (1f - Mathf.Clamp01(panel.hitPoints * .01f));
                var section = MegaplaneForebodyPanel.Sections[i];
                opened += section.share * loss;
                bias += section.face.x * loss;
            }
            ForebodyDrag = .52f * opened;
            ForebodyYaw = .38f * bias;
        }
        float liftL = 0f, liftR = 0f, fullL = 0f, fullR = 0f, moment = 0f, span = 0f;
        float pitch = 0f, pitchFull = 0f, yaw = 0f, yawFull = 0f, detachedMass = 0f;
        for (int i = 0; i < parts.Length; i++)
        {
            float eff = Effectiveness(i);
            if (eff == 0f) detachedMass += sectionMass[i];
            if (liftArea[i] > 0f)
            {
                float a = liftArea[i], x = liftArm[i];
                if (x < 0f) { fullL += a; liftL += a * eff; } else { fullR += a; liftR += a * eff; }
                moment += a * eff * x;
                span += a * Mathf.Abs(x);
            }
            pitch += pitchArea[i] * eff; pitchFull += pitchArea[i];
            yaw += yawArea[i] * eff; yawFull += yawArea[i];
        }
        LiftL = fullL > 0f ? liftL / fullL : 1f;
        LiftR = fullR > 0f ? liftR / fullR : 1f;
        Roll = span > 0f ? moment / span : 0f;
        PitchAuthority = pitchFull > 0f ? pitch / pitchFull : 1f;
        YawAuthority = yawFull > 0f ? yaw / yawFull : 1f;
        DetachedMass = detachedMass;
        Crippled = Mathf.Min(LiftL, LiftR) < DeadSide || Mathf.Abs(Roll) > DeadRoll;

        if (!aircraft.IsServer || Time.time < nextCheck) return;
        nextCheck = Time.time + .5f;
        wreckTime = aircraft.disabled || Crippled ? wreckTime + .5f : 0f;
        Overload();
    }

    // Native joints: a section holds while its remaining strength exceeds its air load. Lift-bearing sections
    // carry load factor times dynamic pressure, the rest only dynamic pressure; a falling wreck loads up as it tumbles.
    private void Overload()
    {
        if (aircraft.rb == null) return;
        float rightUp = transform.right.y;
        float g = 1f / Mathf.Sqrt(Mathf.Max(1f - rightUp * rightUp, .05f));
        g += Mathf.Abs(transform.InverseTransformDirection(aircraft.rb.angularVelocity).x) * .8f;
        float q = aircraft.rb.linearVelocity.sqrMagnitude / (CornerSpeed * CornerSpeed);
        float wreck = Mathf.Min(1f + wreckTime * WreckLoad, WreckMax);
        // A few sections per check, weakest first, so a breakup unzips instead of exploding in one frame.
        // Fragments go one per check, so a failing section ripples apart over a few seconds.
        bool shedFragment = false;
        for (int n = 0; n < BreaksPerCheck; n++)
        {
            AeroPart weakest = null;
            float margin = 0f;
            for (int i = 0; i < parts.Length; i++)
            {
                AeroPart p = parts[i];
                if (p == null) continue;
                float strength = Strength(p);
                if (strength > MaxFailingStrength || shedFragment && fragment[i] || !Detachable(p) || Gone(p)) continue;
                float load = (fragment[i] ? FragmentLoad : liftArea[i] > 0f ? LiftLoad * g : BodyLoad) * q * wreck;
                if (strength - load < margin) { margin = strength - load; weakest = p; }
            }
            if (weakest == null) break;
            shedFragment |= weakest.TryGetComponent(out MegaplaneFragment _);
            Break(weakest);
        }
    }

    private void LateUpdate()
    {
        RequestInitialDamage();
        if (dirty.Count == 0) return;

        if (rootPart != null && dirty.Remove(rootPart))
        {
            AfterHit(rootPart);
            ScaleEffects(rootPart.transform);
        }
        foreach (AeroPart p in parts)
            if (dirty.Remove(p) && p != null)
            {
                AfterHit(p);
                ScaleEffects(p.transform);
            }
    }

    private void ScaleEffects(Transform island)
    {
        foreach (Transform child in island)
        {
            if (scaled.Contains(child) || child.name.StartsWith("BS_Fx") || child.GetComponent<ParticleSystem>() == null && child.GetComponent<DamageParticles>() == null) continue;
            scaled.Add(child);
            foreach (ParticleSystem ps in child.GetComponentsInChildren<ParticleSystem>(true))
            {
                ParticleSystem.MainModule main = ps.main;
                main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            }
            child.localScale *= EffectScale;
        }
    }
}

// Marks a breakaway piece cut from a host section's art (MegaplaneTemplate.Fragments): light, effects kept small.
internal sealed class MegaplaneFragment : MonoBehaviour { }

// A separated section, on every peer that runs the detach. Native AeroPart.Detach gives it a body but leaves the parts
// riding on it bound to the hull's body (their air loads and blasts kept pushing the hull), and brakes all debris with one
// linear drag (2 g at cruise, 65 m/s terminal for a fence and a whole wing alike). Here riders follow the piece, a part
// leaving with the section that held it (MegaplaneDamage.Hung) joins that section's body, and the air pushes on the
// piece's own box faces: dense pods drop, broad panels flutter, and a pressure centre ahead of the middle turns anything
// edge-on across the flow, so pieces tumble about their own centre of mass.
internal sealed class MegaplaneDebris : MonoBehaviour
{
    // Flat-plate faces (Cd ~1), the pressure centre a fifth of the box toward the leading faces; the cap keeps light trim stable.
    // shortcut: one bounding box per piece, so an L-shaped one (a wing root with its boom) falls slower than its shape
    // would; give each joined section its own box if such pieces visibly float.
    private const float Lead = .2f, MaxDecel = 30f, JoinWindow = .5f;
    internal AeroPart Host;
    internal float Mass { get; private set; }
    private Rigidbody body;
    private Vector3 center, size, faces;
    private float born;

    private void OnEnable() => MegaplaneTemplate.LiveCount++;

    private void OnDisable() => MegaplaneTemplate.LiveCount = Mathf.Max(0, MegaplaneTemplate.LiveCount - 1);

    private void FixedUpdate()
    {
        if (body == null)
        {
            if (!TryGetComponent(out body)) return; // AeroPart.Break adds it right after OnDetach
            born = Time.time;
            body.linearDamping = 0f;
            Measure();
        }
        if (Host != null && Time.time - born < JoinWindow && Join()) return;
        if (body.isKinematic || body.IsSleeping()) return;

        Vector3 middle = transform.TransformPoint(center);
        Vector3 v = body.GetPointVelocity(middle);
        float speed = v.magnitude;
        if (speed < 1f) return;
        Vector3 flow = transform.InverseTransformDirection(v) / speed;
        Vector3 push = -Vector3.Scale(faces, Vector3.Scale(flow, new Vector3(Mathf.Abs(flow.x), Mathf.Abs(flow.y), Mathf.Abs(flow.z))));
        float q = .5f * LevelInfo.GetAirDensity(middle.GlobalY()) * speed * speed;
        Vector3 force = Vector3.ClampMagnitude(transform.TransformDirection(push) * q, Mass * MaxDecel);
        body.AddForceAtPosition(force, transform.TransformPoint(center + Vector3.Scale(flow, size) * Lead));
    }

    // Riders onto this body, its mass back to the sum of its parts, its box from the colliders it carries.
    internal void Measure()
    {
        float mass = 0f;
        foreach (UnitPart rider in GetComponentsInChildren<UnitPart>(true))
        {
            rider.rb = body;
            mass += rider.mass;
        }
        Mass = Mathf.Max(mass, 1f);
        body.mass = Mass;
        var box = new Bounds();
        bool any = false;
        foreach (MeshCollider c in GetComponentsInChildren<MeshCollider>())
        {
            if (!c.enabled || c.sharedMesh == null) continue;
            Bounds b = MegaplaneDamage.InFrame(transform, c.transform, c.sharedMesh.bounds);
            if (any) box.Encapsulate(b); else box = b;
            any = true;
        }
        center = box.center;
        size = box.size;
        faces = new Vector3(size.y * size.z, size.x * size.z, size.x * size.y);
    }

    // Island and section left in the same breakup: they fall as the one body they were.
    private bool Join()
    {
        if (!Host.IsDetached()) return false;
        Rigidbody hostBody = Host.GetComponentInParent<Rigidbody>();
        if (hostBody == null || hostBody == body || !hostBody.TryGetComponent(out MegaplaneDebris piece)) return false;
        transform.SetParent(Host.transform, true);
        DestroyImmediate(body);
        if (piece.body != null) piece.Measure();
        Destroy(this);
        return true;
    }
}

[NetworkMessage]
internal struct MegaplaneDamageSeed
{
    internal struct Part { internal byte Id; internal float Health; internal bool Detached; }
    internal byte Protocol;
    internal uint Unit, Spawn, Layout;
    internal Part[] Changes;

    internal static void Write(NetworkWriter w, MegaplaneDamageSeed value)
    {
        w.WriteByte(value.Protocol);
        w.WritePackedUInt32(value.Unit);
        w.WritePackedUInt32(value.Spawn);
        w.WriteUInt32(value.Layout);
        Part[] changes = value.Changes;
        int count = changes != null ? System.Math.Min(changes.Length, 256) : 0;
        w.WriteUInt16((ushort)count);
        for (int i = 0; i < count; i++)
        {
            Part change = changes[i];
            w.WriteByte(change.Id);
            w.WriteSingle(change.Health);
            w.WriteByte((byte)(change.Detached ? 1 : 0));
        }
    }

    internal static MegaplaneDamageSeed Read(NetworkReader r)
    {
        var result = new MegaplaneDamageSeed { Protocol = r.ReadByte() };
        if (result.Protocol != MegaplaneWire.ProtocolVersion) return result;
        result.Unit = r.ReadPackedUInt32();
        result.Spawn = r.ReadPackedUInt32();
        result.Layout = r.ReadUInt32();
        int count = r.ReadUInt16();
        if (count > 256) return default;
        result.Changes = new Part[count];
        int previous = -1;
        for (int i = 0; i < count; i++)
        {
            byte id = r.ReadByte();
            float health = r.ReadSingle();
            byte detached = r.ReadByte();
            if (id <= previous || float.IsNaN(health) || float.IsInfinity(health) || health > 100f || detached > 1)
                return default;
            result.Changes[i] = new Part { Id = id, Health = health, Detached = detached != 0 };
            previous = id;
        }
        return result;
    }
}

/// <summary>
/// The part of the Groza's damage model that lets a joining client ask the host for part health and torn-off sections, and
/// restores that damage on the client's copy.
/// </summary>
internal sealed partial class MegaplaneDamage
{
    private SortedDictionary<byte, AeroPart> damageRoster;
    private readonly Dictionary<INetworkPlayer, float> servedAt = new Dictionary<INetworkPlayer, float>();
    private uint layout;
    private float nextSeedRequest;
    private bool initializedFromHost;
    internal bool Restoring { get; private set; }

    private void Start()
    {
        if (aircraft.damageables.Count > 256)
        {
            Debug.LogError("[Megaplane] Native damage IDs do not fit the Groza part table.");
            return;
        }
        var roster = new SortedDictionary<byte, AeroPart>();
        AeroPart rootPart = GetComponent<AeroPart>();
        for (int i = -1; i < parts.Length; i++)
        {
            AeroPart p = i < 0 ? rootPart : parts[i];
            if (p == null) continue;
            // The wire keeps the 0.34 byte ids, which are the DamageableIndex.Index values.
            if (!p.id.InRange(aircraft.damageables.Count) || aircraft.damageables[p.id.Index].Damageable != (IDamageable)p || roster.ContainsKey((byte)p.id.Index))
            {
                Debug.LogError("[Megaplane] Native damage IDs do not fit the Groza part table.");
                return;
            }
            roster.Add((byte)p.id.Index, p);
        }
        damageRoster = roster;
        layout = 2166136261u;
        unchecked
        {
            foreach (var pair in damageRoster)
            {
                layout = (layout ^ pair.Key) * 16777619u;
                string name = pair.Value.gameObject == gameObject ? "airframe" : pair.Value.name;
                foreach (char c in name) layout = (layout ^ c) * 16777619u;
            }
        }
    }

    private void RequestInitialDamage()
    {
        if (initializedFromHost || damageRoster == null || aircraft.IsServer || aircraft.NetId == 0 ||
            !aircraft.persistentID.IsValid || Time.unscaledTime < nextSeedRequest) return;
        nextSeedRequest = Time.unscaledTime + 2f;
        MegaplaneNet.Ask(aircraft, MegaplaneWire.InitialDamageVerb);
    }

    internal bool TryMakeSeed(INetworkPlayer observer, out MegaplaneDamageSeed message)
    {
        message = default;
        if (!aircraft.IsServer || damageRoster == null) return false;
        float now = Time.unscaledTime;
        if (servedAt.TryGetValue(observer, out float previous) && now - previous < 1f) return false;
        departedPlayers.Clear();
        foreach (INetworkPlayer p in servedAt.Keys)
            if (!aircraft.Identity.observers.Contains(p)) departedPlayers.Add(p);
        for (int i = 0; i < departedPlayers.Count; i++) servedAt.Remove(departedPlayers[i]);
        servedAt[observer] = now;
        var records = new List<MegaplaneDamageSeed.Part>();
        foreach (var pair in damageRoster)
        {
            AeroPart part = pair.Value;
            bool detached = part == null || Gone(part); // a dedicated server never detaches locally
            if (detached || part.hitPoints < 100f)
                records.Add(new MegaplaneDamageSeed.Part { Id = pair.Key, Health = part != null ? part.hitPoints : 0f, Detached = detached });
        }
        message = new MegaplaneDamageSeed { Protocol = MegaplaneWire.ProtocolVersion, Unit = aircraft.persistentID.Id,
            Spawn = aircraft.NetId, Layout = layout, Changes = records.ToArray() };
        return true;
    }

    internal void Restore(MegaplaneDamageSeed message)
    {
        if (initializedFromHost || aircraft.IsServer || damageRoster == null || message.Layout != layout || message.Changes == null) return;
        for (int i = 0; i < message.Changes.Length; i++)
        {
            MegaplaneDamageSeed.Part c = message.Changes[i];
            if (!damageRoster.TryGetValue(c.Id, out AeroPart p) || p == null || (c.Detached && p.gameObject == gameObject)) return;
        }

        Restoring = true;
        try
        {
            foreach (var change in message.Changes)
            {
                AeroPart part = damageRoster[change.Id];
                if (part.hitPoints == change.Health) continue;
                part.hitPoints = change.Health;
                if (!change.Detached && !part.IsDetached())
                    part.InvokeDamage(0f, 0f, 0f, 0f);
            }
            foreach (var change in message.Changes)
            {
                AeroPart part = damageRoster[change.Id];
                if (!change.Detached || part.IsDetached()) continue;

                part.fragmented = true;
                part.Break(aircraft.rb.GetPointVelocity(part.transform.position), part.transform.position - transform.position);
                part.gameObject.SetActive(false);
            }
            initializedFromHost = true;
        }
        finally { Restoring = false; }
    }
}

/// <summary>
/// Shows holes and scorch marks on the Groza's skin: overlays authored damage meshes on a hull panel in two stages as the
/// hit points of the part beneath it fall.
/// </summary>
internal static class MegaplaneSkinDamage
{
    private static readonly string[] Groups = {
        "Fuselage_Center","Fuselage_Forward","Fuselage_Cockpit","Fuselage_Aft","Fuselage_TailCone","Fuselage_Hump",
        "Wing_Root_L","Wing_Inner_L","Wing_Mid_L","Wing_Outer_L","Wing_Tip_L",
        "Wing_Root_R","Wing_Inner_R","Wing_Mid_R","Wing_Outer_R","Wing_Tip_R",
        "Boom_L","Boom_R","Fin_L","Fin_R","Tailplane",
        "Pod_L1","Pod_L2","Pod_L3","Pod_L4","Pod_R1","Pod_R2","Pod_R3","Pod_R4",
        "Flap_Inner_L","Flap_Inner_R","Flap_Outer_L","Flap_Outer_R",
        "Aileron_L","Aileron_R","Rudder_L","Rudder_R","Strongback_L","Strongback_R","HullPlate_L","HullPlate_R",
        "ForeCheek_L","ForeCheek_R","BridgeCrown","NoseChin"
    };

    internal static int Stage(float hp) => hp <= 55f ? 2 : hp < 99.99f ? 1 : 0;

    internal sealed class Live
    {
        private readonly Transform art;
        private readonly AeroPart owner;
        private readonly Renderer[] near = new Renderer[2], far = new Renderer[2];
        private LODGroup group;
        private int previous;

        internal Live(Transform art, AeroPart owner)
        {
            this.art = art;
            this.owner = owner;
            owner.onApplyDamage += e => Apply(Stage(e.hitPoints));
            Sync();
        }

        internal void Sync()
        {
            if (owner != null) Apply(Stage(owner.hitPoints));
        }

        private void Apply(int stage)
        {
            if (stage == previous || art == null) return;
            previous = stage;
            if (group == null)
            {
                var holder = new GameObject("GrozaSurfaceDamage") { layer = art.gameObject.layer };
                holder.transform.SetParent(art, false);
                group = holder.AddComponent<LODGroup>();
            }
            if (stage == 0)
            {
                group.gameObject.SetActive(false);
                return;
            }
            group.gameObject.SetActive(true);
            var close = new List<Renderer>(2);
            var distant = new List<Renderer>(2);
            for (int i = 0; i < 2; i++)
            {
                bool active = i < stage;
                if (active && near[i] == null && far[i] == null)
                {
                    string key = art.name + "_" + (i + 1);
                    near[i] = Attach(group.transform, key, key, "Near");
                    far[i] = Attach(group.transform, key, key, "Far");
                }
                if (near[i] != null)
                {
                    near[i].gameObject.SetActive(active);
                    if (active) close.Add(near[i]);
                }
                if (far[i] != null)
                {
                    far[i].gameObject.SetActive(active);
                    if (active) distant.Add(far[i]);
                }
            }
            group.SetLODs(new[] { new LOD(.08f, close.ToArray()), new LOD(.0001f, distant.ToArray()) });
            var native = owner.GetComponent<LODGroup>();
            group.size = native == null ? 342f : native.size;
            group.localReferencePoint = native == null ? Vector3.zero :
                group.transform.InverseTransformPoint(native.transform.TransformPoint(native.localReferencePoint));
        }
    }

    internal static List<Live> Bind(GameObject airframe)
    {
        var result = new List<Live>();
        foreach (MeshFilter skin in airframe.GetComponentsInChildren<MeshFilter>(true))
        {
            if (Array.IndexOf(Groups, skin.name) < 0) continue;
            var owner = skin.GetComponentInParent<AeroPart>(true);
            if (owner != null) result.Add(new Live(skin.transform, owner));
        }
        return result;
    }

    private static Renderer Attach(Transform parent, string key, string label, string level)
    {
        Mesh mesh = MegaplaneArt.Mesh("GrozaDamageMesh_" + key + "_" + level);
        if (mesh == null) return null;
        var go = new GameObject("GrozaSkinDamage_" + label + "_" + level) { layer = parent.gameObject.layer };
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = MegaplaneArt.DamageMarks();
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        return renderer;
    }
}

[NetworkMessage]
internal struct MegaplaneStateMessage
{
    public byte Protocol;
    public uint Unit;
    public byte Index;
    public byte Value;
}

[NetworkMessage]
internal struct MegaplaneAskMessage
{
    public byte Protocol;
    public uint Unit;
    public byte Verb;
    /// <summary>The asker's own fighter fit; the host launches the fighters.</summary>
    public byte Kit;
}

/// <summary>
/// Byte layout of the Groza's network messages: protocol version, codes for pilot requests and shared states, and readers
/// that reject values out of range.
/// </summary>
internal static class MegaplaneWire
{
    public const byte ProtocolVersion = 12;

    internal const byte DropVerb = 0, RecallVerb = 1, InitialDamageVerb = 2, WaveOffVerb = 3;
    internal const byte SelectRailVerb = 4, DeselectRailVerb = 5;
    internal const byte LaunchBothVerb = 6, TaskFightersVerb = 7;
    internal const byte FireModeAllVerb = 8, FireModeSelectedVerb = 9, FireModeHoldVerb = 10;
    internal const byte RailAutoVerb = 11, RailDeployVerb = 12, RailStowVerb = 13;
    internal const byte RailgunIndex = 2, ReactorIndex = 3, OperationsIndex = 4, OperationsLastIndex = 5;
    internal const byte FireModeIndex = 6, RailModeIndex = 7;
    internal const byte SternStateIndex = 8, SternOperationsIndex = 10, LastIndex = 11;

    // The bay's four berths: state and phase of the belly cells, then of the stern berths.
    internal static byte StateIndex(int slot) => (byte)(slot < MegaplaneBay.Cells ? slot : SternStateIndex + slot - MegaplaneBay.Cells);
    internal static byte PhaseIndex(int slot) => (byte)(slot < MegaplaneBay.Cells ? OperationsIndex + slot : SternOperationsIndex + slot - MegaplaneBay.Cells);

    public static void WriteState(NetworkWriter w, MegaplaneStateMessage v)
    {
        w.WriteByte(v.Protocol);
        w.WritePackedUInt32(v.Unit);
        w.WriteByte(v.Index);
        w.WriteByte(v.Value);
    }

    public static MegaplaneStateMessage ReadState(NetworkReader r)
    {
        var m = new MegaplaneStateMessage { Protocol = r.ReadByte() };
        if (m.Protocol != ProtocolVersion) return m;
        m.Unit = r.ReadPackedUInt32();
        m.Index = r.ReadByte();
        m.Value = r.ReadByte();
        int max = m.Index switch
        {
            ReactorIndex => MegaplaneReactor.Spent,
            RailgunIndex => 1,
            OperationsIndex or OperationsLastIndex or SternOperationsIndex or LastIndex => (int)FighterBayPhase.Stowing,
            FireModeIndex => (int)GrozaFireMode.HoldFire,
            RailModeIndex => (int)GrozaRailMode.Stow,
            _ => 4,
        };
        if (m.Index > LastIndex || m.Value > max) m.Protocol = 0;
        return m;
    }

    public static void WriteAsk(NetworkWriter w, MegaplaneAskMessage v)
    {
        w.WriteByte(v.Protocol);
        w.WritePackedUInt32(v.Unit);
        w.WriteByte(v.Verb);
        w.WriteByte(v.Kit);
    }

    public static MegaplaneAskMessage ReadAsk(NetworkReader r)
    {
        var m = new MegaplaneAskMessage { Protocol = r.ReadByte() };
        if (m.Protocol != ProtocolVersion) return m;
        m.Unit = r.ReadPackedUInt32();
        m.Verb = r.ReadByte();
        m.Kit = r.ReadByte();
        if (m.Verb > RailStowVerb || m.Kit > (byte)MegaplaneFighterKit.Strike) m.Protocol = 0;
        return m;
    }
}

/// <summary>
/// Carries Groza bay, railgun, reactor and fire mode states from host to clients, repeats them for late joiners, and checks
/// each pilot request before the host obeys it.
/// </summary>
internal sealed class MegaplaneNet : MonoBehaviour, ISceneService
{
    private const float AskInterval = 0.25f, SeedInterval = 1f;
    internal static MegaplaneNet Instance { get; private set; }
    private static readonly List<MegaplaneBay> bays = new List<MegaplaneBay>();
    private static readonly List<MegaplaneBellyGun> bellyGuns = new List<MegaplaneBellyGun>();
    private static readonly List<MegaplaneReactor> reactors = new List<MegaplaneReactor>();
    private static readonly List<MegaplaneFireControl> fireControls = new List<MegaplaneFireControl>();

    private readonly SenderThrottle throttle = new SenderThrottle();
    private float nextPoll, nextRefresh;

    internal static void Register(MegaplaneBay bay)
    {
        if (!bays.Contains(bay)) bays.Add(bay);
    }

    internal static void Unregister(MegaplaneBay bay) => bays.Remove(bay);

    internal static void Register(MegaplaneBellyGun gun) => bellyGuns.Add(gun);
    internal static void Unregister(MegaplaneBellyGun gun) => bellyGuns.Remove(gun);

    internal static void Register(MegaplaneReactor reactor) => reactors.Add(reactor);
    internal static void Unregister(MegaplaneReactor reactor) => reactors.Remove(reactor);

    internal static void Register(MegaplaneFireControl fc)
    {
        if (!fireControls.Contains(fc)) fireControls.Add(fc);
    }

    internal static void Unregister(MegaplaneFireControl fc) => fireControls.Remove(fc);

    private void Awake() => Instance = this;

    public void ResetForScene()
    {
        nextPoll = 0f;
        nextRefresh = 0f;
        throttle.Clear();
    }

    internal static void OnPeerDisconnected(INetworkPlayer peer)
    {
        if (Instance == null || peer == null) return;
        if (peer.TryGetPlayer<Player>(out Player player) && player != null && player.Identity != null)
            Instance.throttle.RemovePrefix(player.Identity.NetId, 32);
    }

    private void OnDestroy()
    {
        ResetForScene();
        if (Instance == this)
        {
            Instance = null;
            bays.Clear();
            bellyGuns.Clear();
            reactors.Clear();
            fireControls.Clear();
        }
    }

    internal static bool Ask(Aircraft carrier, byte verb)
    {
        if (carrier == null || !carrier.persistentID.IsValid) return false;
        NetworkClient client;
        try { NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull; client = manager != null ? manager.Client : null; }
        catch (Exception ex) { ModLog.WarnOnce("MegaplaneNet.AskClient", ex); return false; }
        if (NetHub.ServerSilent || client == null || !client.Active || !client.IsConnected || client.Player == null || !client.Player.IsAuthenticated) return false;
        client.Send(new MegaplaneAskMessage
        {
            Protocol = MegaplaneWire.ProtocolVersion, Unit = carrier.persistentID.Id, Verb = verb,
            Kit = (byte)MegaplanePresets.CurrentFighterKit,
        });
        return true;
    }

    internal static void ReceiveState(INetworkPlayer sender, MegaplaneStateMessage message)
    {
        if (GameAccess.IsServer() || !MissionProfile.AllowsModule("megaplane") ||
            !NetHub.IsCurrentServerPeer(sender) || message.Protocol != MegaplaneWire.ProtocolVersion) return;
        var unit = new PersistentID { Id = message.Unit };
        if (!unit.TryGetUnit(out Unit u) || !(u is Aircraft carrier)) return;
        for (int slot = 0; slot < MegaplaneBay.Count; slot++)
        {
            if (message.Index == MegaplaneWire.StateIndex(slot) && carrier.TryGetComponent(out MegaplaneBay bay)) bay.RemoteState(slot, message.Value);
            else if (message.Index == MegaplaneWire.PhaseIndex(slot) && carrier.TryGetComponent(out MegaplaneBayOperations operations)) operations.Remote(slot, message.Value);
        }
        if (message.Index == MegaplaneWire.RailgunIndex && carrier.TryGetComponent(out MegaplaneBellyGun gun)) gun.RemoteWant(message.Value != 0);
        else if (message.Index == MegaplaneWire.ReactorIndex)
        {
            if (carrier.TryGetComponent<MegaplaneReactor>(out var reactor)) reactor.RemoteState(message.Value);
        }
        else if (message.Index == MegaplaneWire.FireModeIndex && carrier.TryGetComponent(out MegaplaneFireControl fcFire))
            fcFire.RemoteFireMode(message.Value);
        else if (message.Index == MegaplaneWire.RailModeIndex && carrier.TryGetComponent(out MegaplaneFireControl fcRail))
            fcRail.RemoteRailMode(message.Value);
    }

    internal static void ReceiveDamage(INetworkPlayer sender, MegaplaneDamageSeed message)
    {
        if (GameAccess.IsServer() || !MissionProfile.AllowsModule("megaplane") ||
            !NetHub.IsCurrentServerPeer(sender) || message.Protocol != MegaplaneWire.ProtocolVersion) return;
        var id = new PersistentID { Id = message.Unit };
        if (!id.TryGetUnit(out Unit unit) || !(unit is Aircraft carrier) || carrier.NetId != message.Spawn) return;
        if (carrier.TryGetComponent<MegaplaneDamage>(out var damage)) damage.Restore(message);
    }

    internal static void ReceiveAsk(INetworkPlayer sender, MegaplaneAskMessage message)
    {
        if (!GameAccess.IsServer() || !MissionProfile.AllowsModule("megaplane") || Instance == null ||
            message.Protocol != MegaplaneWire.ProtocolVersion || sender == null || !sender.IsAuthenticated || !sender.IsConnected) return;
        if (!sender.TryGetPlayer<Player>(out Player player) || player == null || player.Identity == null) return;
        // Resolve the unit first: made-up unit ids would otherwise fill the throttle's 64 slots and lock out every sender.
        var unit = new PersistentID { Id = message.Unit };
        if (!unit.TryGetUnit(out Unit u) || !(u is Aircraft carrier)) return;
        ulong senderKey = ((ulong)player.Identity.NetId << 32) | ((ulong)message.Unit << 8) | message.Verb;
        float interval = message.Verb == MegaplaneWire.InitialDamageVerb ? SeedInterval : AskInterval;
        if (!Instance.throttle.Allow(senderKey, Time.unscaledTime, interval)) return;
        if (message.Verb == MegaplaneWire.InitialDamageVerb)
        {
            MegaplaneDamage damage = carrier.GetComponent<MegaplaneDamage>();
            if (damage != null && carrier.Identity.observers.Contains(sender) && damage.TryMakeSeed(sender, out var seed))
                sender.Send(seed);
            return;
        }

        if (player.Aircraft != carrier || player.HQ == null || player.HQ != carrier.NetworkHQ ||
            carrier.Owner != sender || carrier.Player != player || carrier.disabled) return;
        if (message.Verb is MegaplaneWire.SelectRailVerb or MegaplaneWire.DeselectRailVerb)
        {
            if (carrier.TryGetComponent(out MegaplaneBellyGun gun))
                gun.SetRemoteSelection(player, message.Verb == MegaplaneWire.SelectRailVerb);
            return;
        }
        if (message.Verb is MegaplaneWire.FireModeAllVerb or MegaplaneWire.FireModeSelectedVerb or MegaplaneWire.FireModeHoldVerb)
        {
            if (carrier.TryGetComponent(out MegaplaneFireControl fc))
                fc.SetFireMode(message.Verb switch
                {
                    MegaplaneWire.FireModeSelectedVerb => GrozaFireMode.SelectedOnly,
                    MegaplaneWire.FireModeHoldVerb => GrozaFireMode.HoldFire,
                    _ => GrozaFireMode.AllThreats,
                });
            return;
        }
        if (message.Verb is MegaplaneWire.RailAutoVerb or MegaplaneWire.RailDeployVerb or MegaplaneWire.RailStowVerb)
        {
            if (carrier.TryGetComponent(out MegaplaneFireControl fc))
                fc.SetRailMode(message.Verb switch
                {
                    MegaplaneWire.RailDeployVerb => GrozaRailMode.Deploy,
                    MegaplaneWire.RailStowVerb => GrozaRailMode.Stow,
                    _ => GrozaRailMode.Auto,
                });
            return;
        }
        if (!carrier.TryGetComponent<MegaplaneBay>(out var bay)) return;
        if (message.Verb is MegaplaneWire.DropVerb or MegaplaneWire.LaunchBothVerb) bay.AskedKit = (MegaplaneFighterKit)message.Kit;
        switch (message.Verb)
        {
            case MegaplaneWire.DropVerb: MegaplaneBayControls.Execute(bay, CarrierBayAction.Launch); break;
            case MegaplaneWire.LaunchBothVerb: MegaplaneBayControls.Execute(bay, CarrierBayAction.LaunchBoth); break;
            case MegaplaneWire.RecallVerb: MegaplaneBayControls.Execute(bay, CarrierBayAction.Recall); break;
            case MegaplaneWire.WaveOffVerb: MegaplaneBayControls.Execute(bay, CarrierBayAction.WaveOff); break;
            case MegaplaneWire.TaskFightersVerb: MegaplaneBayControls.Execute(bay, CarrierBayAction.TaskTargets); break;
        }
    }

    internal static void OnClientAuthenticated(INetworkPlayer player)
    {
        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        NetworkServer server = manager != null ? manager.Server : null;
        if (server == null || !server.Active || player == null || player == server.LocalPlayer ||
            !player.IsAuthenticated || !player.IsConnected || NetHub.Live == null) return;
        for (int i = 0; i < bays.Count; i++)
        {
            MegaplaneBay bay = bays[i];
            if (bay == null || bay.Carrier == null || !bay.Carrier.persistentID.IsValid) continue;
            uint unit = bay.Carrier.persistentID.Id;
            if (bay.TryGetComponent(out MegaplaneBayOperations operations)) operations.SendTo(player, bay);
            for (int slot = 0; slot < MegaplaneBay.Count; slot++)
                if (bay.State[slot] != 0) SendTo(player, unit, MegaplaneWire.StateIndex(slot), (byte)bay.State[slot]);
        }
        for (int i = 0; i < bellyGuns.Count; i++)
        {
            MegaplaneBellyGun gun = bellyGuns[i];
            if (gun != null && gun.Wanted) SendTo(player, gun.UnitId, MegaplaneWire.RailgunIndex, 1);
        }
        for (int i = 0; i < reactors.Count; i++)
        {
            MegaplaneReactor reactor = reactors[i];
            if (reactor != null && reactor.State != 0) SendTo(player, reactor.UnitId, MegaplaneWire.ReactorIndex, reactor.State);
        }
        for (int i = 0; i < fireControls.Count; i++)
        {
            MegaplaneFireControl fc = fireControls[i];
            if (fc == null || fc.UnitId == 0) continue;
            if (fc.FireMode != GrozaFireMode.AllThreats) SendTo(player, fc.UnitId, MegaplaneWire.FireModeIndex, (byte)fc.FireMode);
            if (fc.RailMode != GrozaRailMode.Auto) SendTo(player, fc.UnitId, MegaplaneWire.RailModeIndex, (byte)fc.RailMode);
        }
    }

    internal static void SendTo(INetworkPlayer player, uint unit, int index, byte value)
    {
        if (NetHub.Live != null && player != null) NetHub.Live.SendTo(player, new MegaplaneStateMessage
        {
            Protocol = MegaplaneWire.ProtocolVersion,
            Unit = unit,
            Index = (byte)index,
            Value = value,
        });
    }

    internal static void Broadcast(uint unit, int index, byte value)
    {
        if (NetHub.Live != null) NetHub.Live.Broadcast(new MegaplaneStateMessage
        {
            Protocol = MegaplaneWire.ProtocolVersion,
            Unit = unit,
            Index = (byte)index,
            Value = value,
        }, excludeLocalPlayer: true);
    }

    private void Update()
    {
        if (Time.unscaledTime < nextPoll) return;
        float now = Time.unscaledTime;
        nextPoll = now + .5f;
        throttle.Prune(now);
        if (!GameAccess.IsServer()) return;
        bool refresh = now >= nextRefresh;
        if (refresh) nextRefresh = now + 5f;
        foreach (MegaplaneBay bay in bays)
        {
            if (bay == null || bay.Carrier == null || !bay.Carrier.persistentID.IsValid) continue;
            if (bay.TryGetComponent(out MegaplaneBayOperations operations)) operations.Publish(bay, refresh);
            if (!refresh || AllZero(bay.State)) continue;
            uint unit = bay.Carrier.persistentID.Id;
            for (int slot = 0; slot < MegaplaneBay.Count; slot++) Broadcast(unit, MegaplaneWire.StateIndex(slot), (byte)bay.State[slot]);
        }
        if (!refresh) return;
        foreach (MegaplaneBellyGun gun in bellyGuns)
            if (gun != null && gun.Wanted) Broadcast(gun.UnitId, MegaplaneWire.RailgunIndex, 1);
        foreach (MegaplaneReactor reactor in reactors)
            if (reactor != null && reactor.State != 0) Broadcast(reactor.UnitId, MegaplaneWire.ReactorIndex, reactor.State);
        foreach (MegaplaneFireControl fc in fireControls)
        {
            if (fc == null || fc.UnitId == 0) continue;
            if (fc.FireMode != GrozaFireMode.AllThreats) Broadcast(fc.UnitId, MegaplaneWire.FireModeIndex, (byte)fc.FireMode);
            if (fc.RailMode != GrozaRailMode.Auto) Broadcast(fc.UnitId, MegaplaneWire.RailModeIndex, (byte)fc.RailMode);
        }
    }

    private static bool AllZero(int[] values)
    {
        if (values == null) return true;
        for (int i = 0; i < values.Length; i++)
            if (values[i] != 0) return false;
        return true;
    }
}
