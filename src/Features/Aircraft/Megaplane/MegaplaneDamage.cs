using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace BoscaliSummer.Features.Megaplane
{
    // Modelled on the native AeroPart rules (SFB-81 Darkreach, MC-260 Chimera, MRB-100 Centurion): no part is a
    // criticalPart; a damaged lifting surface keeps lerp(.5, 1, hp/100) of its lift (AeroPart.ApplyDamage); a section
    // separates when its joint strength (hp - structuralThreshold) / (100 - structuralThreshold) can no longer carry
    // its air load; what it carried (children, lift, mass) leaves with it. The unit dies the native ways: crew section
    // lost, ejection (AI: over 12% of parts detached), or ground impact.
    internal sealed partial class MegaplaneDamage : MonoBehaviour
    {
        // Crew and keel sections: they never detach while flying; losing one breaks the airframe up.
        internal static readonly HashSet<string> Critical = new HashSet<string> { "cockpit", "fuselage_F", "fuselage_R", "body_F" };
        private static readonly HashSet<string> Core = new HashSet<string> { "nose", "intake_L", "intake_R", "reactor" };
        private const float EffectScale = .80f;
        // Air load against joint strength: a section at full health never fails; at CornerSpeed and 1 g one below
        // ~6% strength tears off, more with speed squared and load factor (native joints scale the same way).
        private const float LiftLoad = .06f, BodyLoad = .03f, CornerSpeed = 120f, WreckLoad = .04f, WreckMax = 2.5f;
        // Breakaway fragments are light skins and fairings: they flutter loose once their host is below ~20% strength.
        private const float FragmentLoad = .15f, HostHold = 1.2f;
        private const int BreaksPerCheck = 3;
        // A side below this share of its lift, or this rolling moment, cannot be trimmed: the hull falls like a wreck.
        private const float DeadSide = .3f, DeadRoll = .45f, ListGain = 120f;

        private Aircraft aircraft;
        private AeroPart[] parts;
        private AeroPart[] forebody;
        private float[] sectionMass, liftArea, liftArm, pitchArea, yawArea;
        private bool[] fragment;
        private readonly Dictionary<AeroPart, AeroPart> mount = new Dictionary<AeroPart, AeroPart>();
        private readonly HashSet<Transform> scaled = new HashSet<Transform>();
        private readonly HashSet<AeroPart> dirty = new HashSet<AeroPart>();
        // A dedicated server never runs the detach locally (RpcBreakPart needs a client), so IsDetached stays false there.
        private readonly HashSet<AeroPart> broken = new HashSet<AeroPart>();
        private MegaplaneFx fx;
        private float nextCheck, wreckTime, totalMass;
        private List<MegaplaneSkinDamage.Live> skins;
        private float nextSkinCheck;

        // Ground impact: terrain contacts reach only the root body (not a critical part), so the simulating peer kills explicitly.
        private static readonly (string mesh, Vector3 point)[] Keel = {
            ("Fuselage_Center", new Vector3(0, -11.8f, 0)), ("Fuselage_Forward", new Vector3(0, -11.8f, 37)),
            ("Fuselage_Aft", new Vector3(0, -10, -35)), ("Fuselage_TailCone", new Vector3(0, 6, -88)),
            ("Wing_Tip_L", new Vector3(-167, 6, -51)), ("Wing_Tip_R", new Vector3(167, 6, -51)),
            ("Boom_L", new Vector3(-30, 10, -114)), ("Boom_R", new Vector3(30, 10, -114)),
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
        internal IEnumerable<string> Lost => parts.Where(p => p != null && p.IsDetached()).Select(p => p.name);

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

        internal static bool Detachable(AeroPart p) => p != null && !Core.Contains(p.name) && !Critical.Contains(p.name) && p.parentUnit != null && p.gameObject != p.parentUnit.gameObject;

        // Native AeroPart.ApplyDamage: wingEffectiveness = lerp(.5, 1, hp / 100), none once separated.
        private float Effectiveness(int i) => Gone(parts[i]) ? 0f : Mathf.Lerp(.5f, 1f, parts[i].hitPoints * .01f);

        // Native joint strength left over the part's own structuralThreshold (0 for most donor sections).
        private static float Strength(AeroPart p)
        {
            float threshold = p.GetStructuralThreshold();
            return (p.hitPoints - threshold) / Mathf.Max(100f - threshold, 1f);
        }

        private void Awake()
        {
            aircraft = GetComponent<Aircraft>();
            fx = GetComponent<MegaplaneFx>();
            skins = MegaplaneSkinDamage.Bind(gameObject);
            parts = GetComponentsInChildren<AeroPart>(true).Where(p => p.gameObject != gameObject).ToArray();
            sectionMass = parts.Select(p => p.mass).ToArray();
            totalMass = Mathf.Max(parts.Sum(p => p.mass), 1f);
            forebody = MegaplaneForebodyPanel.Sections.Select(s => parts.First(p => p.name == s.name)).ToArray();
            liftArea = new float[parts.Length];
            liftArm = new float[parts.Length];
            pitchArea = new float[parts.Length];
            yawArea = new float[parts.Length];
            fragment = parts.Select(p => p.GetComponent<MegaplaneFragment>() != null).ToArray();
            var index = new Dictionary<AeroPart, int>();
            for (int i = 0; i < parts.Length; i++)
            {
                AeroPart part = parts[i];
                index[part] = i;
                string n = part.name;
                Transform above = part.transform.parent;
                AeroPart holder = above != null ? above.GetComponentInParent<AeroPart>(true) : null;
                if (holder != null && holder.gameObject != gameObject) mount[part] = holder;
                part.onPartDetached += Separate;
                if (n == "fuselage_F" || n.StartsWith("wing2_") || n.StartsWith("gearbay_")) part.onParentDetached += LoseMount;
                part.onApplyDamage += e => dirty.Add(part);
            }
            // Lift, pitch and yaw come from the Groza's own surfaces: each hitbox mesh's planform, at its span station.
            foreach (MegaplaneHitbox box in GetComponentsInChildren<MegaplaneHitbox>(true))
            {
                if (box.Owner == null || !index.TryGetValue(box.Owner, out int i) || !box.TryGetComponent(out MeshFilter mf) || mf.sharedMesh == null) continue;
                string n = mf.name;
                Bounds local = Planform(mf);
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
                MeshFilter mesh = meshes.FirstOrDefault(m => m.name == Keel[i].mesh);
                if (mesh != null) keelOwners[i] = mesh.GetComponentInParent<AeroPart>(true);
            }
        }

        private Bounds Planform(MeshFilter mf)
        {
            Bounds b = mf.sharedMesh.bounds;
            var local = new Bounds(transform.InverseTransformPoint(mf.transform.TransformPoint(b.center)), Vector3.zero);
            for (int c = 0; c < 8; c++)
                local.Encapsulate(transform.InverseTransformPoint(mf.transform.TransformPoint(b.center +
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
            incoming = rb.velocity;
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
            AeroPart critical = parts.FirstOrDefault(p => p != null && p.name == "fuselage_F" && !Gone(p));
            if (critical == null) critical = parts.FirstOrDefault(p => p != null && Critical.Contains(p.name) && !Gone(p));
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
            else if (Critical.Contains(part.name))
            {
                // A crew or keel section failing takes the flight deck with it, as a native cockpit tearing off would.
                if (!aircraft.disabled) aircraft.DisableUnit();
                Break(part, true);
                if (part.name == "body_F") Break(parts.FirstOrDefault(p => p != null && p.name == "fuselage_F"), true);
            }
        }

        internal void Break(AeroPart part, bool dying = false)
        {
            if (part == null || Gone(part) || !(Detachable(part) || dying && part.parentUnit != null && part.gameObject != part.parentUnit.gameObject)) return;
            Vector3 pos = part.transform.position, out_ = pos - aircraft.rb.worldCenterOfMass;
            out_.y = 0f;
            Vector3 inherited = aircraft.rb.GetPointVelocity(pos);
            Vector3 v = part.TryGetComponent(out MegaplaneForebodyPanel panel)
                ? panel.ReleaseVelocity(inherited) : inherited + out_.normalized * 4f + Vector3.down * 3f;
            broken.Add(part);
            if (fx == null) fx = GetComponent<MegaplaneFx>();
            if (fx != null) fx.Breaking(part);
            aircraft.DetachPart(part.id, v, pos - aircraft.transform.position);
        }

        private void LoseMount(UnitPart part)
        {
            if (!aircraft.IsServer) return;
            if (part.name == "fuselage_F")
            {
                foreach (AeroPart panel in forebody) Break(panel);
                foreach (AeroPart mounted in parts)
                    if (mounted != null && (mounted.name == "noseAssist_L" || mounted.name == "noseAssist_R")) Break(mounted);
            }
            if (part.name == "wing2_L" || part.name == "wing2_R")
                Break(parts.FirstOrDefault(p => p != null && p.name == "pod4_" + part.name[part.name.Length - 1]));
            if (part.name == "gearbay_L" || part.name == "gearbay_R")
                Break(parts.FirstOrDefault(p => p != null && p.name == "innerFlap_" + part.name[part.name.Length - 1]));
        }

        private void Separate(UnitPart part)
        {
            if (Restoring) return;
            Collider[] piece = part.GetComponentsInChildren<Collider>(true);
            var set = new HashSet<Collider>(piece);
            foreach (Collider hull in aircraft.GetComponentsInChildren<Collider>(true))
                if (!set.Contains(hull))
                    foreach (Collider c in piece) Physics.IgnoreCollision(c, hull);
            ScaleEffects(part.transform);

            // The snap of the joint: a jolt toward the lost side, as large as the share of the airframe that left.
            if (aircraft.LocalSim && aircraft.rb != null && !aircraft.rb.isKinematic)
            {
                Vector3 at = transform.InverseTransformPoint(part.transform.position);
                float side = Mathf.Clamp(at.x / 120f, -1f, 1f);
                float share = Mathf.Clamp(part.CalcMassWithChildren() / totalMass, 0f, .25f) * Mathf.Clamp01(aircraft.rb.velocity.magnitude / 95f);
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
            float q = aircraft.rb.velocity.sqrMagnitude / (CornerSpeed * CornerSpeed);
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
                    if (Gone(p) || !Detachable(p) || shedFragment && fragment[i]) continue;
                    float strength = Strength(p), load;
                    if (fragment[i])
                    {
                        strength *= Mathf.Clamp01(Strength(Mount(p)) * HostHold);
                        load = FragmentLoad * q * wreck;
                    }
                    else load = (liftArea[i] > 0f ? LiftLoad * g : BodyLoad) * q * wreck;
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
}

namespace BoscaliSummer.Features.Megaplane
{
    // Marks a breakaway piece cut from a host section's art (MegaplaneTemplate.Fragments): light, effects kept small.
    internal sealed class MegaplaneFragment : MonoBehaviour { }

    // UnitPart.ModifyMass (guns, fuel, stores) writes the part's own mass into the shared body: right for native parts
    // with their own rigidbody, but it turns the 6500 t Groza into a ~26 t one until the next physics step.
    [HarmonyLib.HarmonyPatch(typeof(UnitPart), nameof(UnitPart.ModifyMass))]
    internal static class MegaplaneMassPatch
    {
        private static void Postfix(UnitPart __instance)
        {
            Unit unit = __instance.parentUnit;
            if (unit == null || __instance.rb == null || __instance.rb != unit.rb || !MegaplaneModule.Is(unit)) return;
            if (unit.TryGetComponent(out MegaplaneDamage damage)) __instance.rb.mass = damage.AirframeMass;
        }
    }

    [HarmonyLib.HarmonyPatch(typeof(Unit), nameof(Unit.RegisterHit))]
    internal static class MegaplaneSelfHitPatch
    {
        private static bool Prefix(Unit __instance, Unit hitUnit) => !(hitUnit == __instance && MegaplaneModule.Is(__instance));
    }
}
