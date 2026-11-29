using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace BoscaliSummer.Features.Megaplane
{
    internal sealed partial class MegaplaneDamage : MonoBehaviour
    {
        private static readonly Dictionary<string, float> Lift = new Dictionary<string, float>
        { { "engine", .30f }, { "gearbay", .23f }, { "wing1b", .17f }, { "wing2", .12f }, { "wingtip", .04f },
          { "wing1a", .06f }, { "aileron", .04f }, { "innerFlap", .04f } };
        private static readonly HashSet<string> Core = new HashSet<string> { "cockpit", "fuselage_F", "fuselage_R", "nose", "intake_L", "intake_R", "reactor" };
        internal static readonly HashSet<string> Critical = new HashSet<string> { "cockpit", "fuselage_F", "fuselage_R", "body_F" };
        private const float DeadSide = .3f, BreakupMin = 3f, BreakupMax = 7f, EffectScale = .80f;

        private Aircraft aircraft;
        private AeroPart[] parts;
        private AeroPart[] forebody;
        private float[] sectionMass;
        private (string stem, string side)[] keys;
        private readonly HashSet<Transform> scaled = new HashSet<Transform>();
        private readonly HashSet<AeroPart> dirty = new HashSet<AeroPart>();
        // A dedicated server never runs the detach locally (RpcBreakPart needs a client), so IsDetached stays false there.
        private readonly HashSet<AeroPart> broken = new HashSet<AeroPart>();
        private MegaplaneFx fx;
        private float nextBreak, nextCheck;
        private int shed;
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
        internal IEnumerable<string> Lost => parts.Where(p => p != null && p.IsDetached()).Select(p => p.name);

        internal bool Gone(AeroPart p) => p == null || p.IsDetached() || broken.Contains(p);

        internal static bool Detachable(AeroPart p) => p != null && !Core.Contains(p.name) && !Critical.Contains(p.name) && p.parentUnit != null && p.gameObject != p.parentUnit.gameObject;

        private void Awake()
        {
            aircraft = GetComponent<Aircraft>();
            fx = GetComponent<MegaplaneFx>();
            skins = MegaplaneSkinDamage.Bind(gameObject);
            parts = GetComponentsInChildren<AeroPart>(true).Where(p => p.gameObject != gameObject).ToArray();
            sectionMass = parts.Select(p => p.mass).ToArray();
            forebody = MegaplaneForebodyPanel.Sections.Select(s => parts.First(p => p.name == s.name)).ToArray();
            keys = new (string, string)[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                AeroPart part = parts[i];
                string n = part.name;
                keys[i] = (n.EndsWith("_L") || n.EndsWith("_R") ? n.Substring(0, n.Length - 2) : n,
                           n.EndsWith("_L") ? "L" : n.EndsWith("_R") ? "R" : null);
                part.onPartDetached += Separate;
                if (n == "fuselage_F" || n.StartsWith("wing2_") || n.StartsWith("gearbay_")) part.onParentDetached += LoseMount;
                part.onApplyDamage += e => dirty.Add(part);
            }
            MeshFilter[] meshes = GetComponentsInChildren<MeshFilter>(true);
            keelOwners = new AeroPart[Keel.Length];
            for (int i = 0; i < Keel.Length; i++)
            {
                MeshFilter mesh = meshes.FirstOrDefault(m => m.name == Keel[i].mesh);
                if (mesh != null) keelOwners[i] = mesh.GetComponentInParent<AeroPart>(true);
            }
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
            if (critical == null) return;
            if (aircraft.IsServer) critical.TakeDamage(0f, 0f, 1f, 0f, 1000f, PersistentID.None);
            else aircraft.Damage(critical.id, new DamageInfo(0f, 0f, 0f, 1000f));
        }

        internal void AfterHit(AeroPart part)
        {
            if (part == null || part.hitPoints > 0f || !aircraft.IsServer || Gone(part)) return;

            if (Detachable(part)) Break(part);
            else if (Critical.Contains(part.name))
            {
                if (!aircraft.disabled) { aircraft.Networkdisabled = true; aircraft.ReportKilled(); }
                Break(part, true);
            }

            if (part.name == "body_F") Break(parts.FirstOrDefault(p => p != null && p.name == "fuselage_F"), true);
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

            if (aircraft.LocalSim && aircraft.rb != null && !aircraft.rb.isKinematic)
            {
                Vector3 at = transform.InverseTransformPoint(part.transform.position);
                float side = Mathf.Clamp(at.x / 120f, -1f, 1f);
                float response = part.TryGetComponent(out MegaplaneForebodyPanel _) ?
                    .25f * Mathf.Clamp01(aircraft.rb.velocity.magnitude / 95f) : 1f;
                aircraft.rb.AddRelativeTorque(.5f * response * new Vector3(.04f * Mathf.Sign(-at.z), .03f * side, -.16f * side), ForceMode.VelocityChange);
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
            float l = 0f, r = 0f, pitch = 1f, yawL = 1f, yawR = 1f, detachedMass = 0f;
            for (int i = 0; i < parts.Length; i++)
            {
                AeroPart p = parts[i];
                bool up = !Gone(p);
                if (!up) detachedMass += sectionMass[i];
                string side = keys[i].side, stem = keys[i].stem;

                if (side != null && Lift.TryGetValue(stem, out float w) && up) { w *= Mathf.Lerp(.5f, 1f, p.hitPoints * .01f); if (side == "L") l += w; else r += w; }
                if (stem == "hstab" && !up) pitch = 0f;
                if (stem == "vstab1" || stem == "nozzle" || stem == "rudder")
                {
                    float local = up ? Mathf.Clamp01(p.hitPoints * .01f) : 0f;
                    float authority = stem == "rudder" ? Mathf.Lerp(.4f, 1f, local) : local;
                    if (side == "L") yawL = Mathf.Min(yawL, authority); else yawR = Mathf.Min(yawR, authority);
                }

                if (up && stem == "hstab") pitch = Mathf.Lerp(.6f, 1f, p.hitPoints * .01f);
            }
            LiftL = l; LiftR = r; PitchAuthority = pitch; YawAuthority = (yawL + yawR) * .5f;
            DetachedMass = detachedMass;

            if (!aircraft.IsServer || Time.time < nextCheck) return;
            nextCheck = Time.time + .5f;
            if (!aircraft.disabled && Mathf.Min(LiftL, LiftR) < DeadSide)
            {
                aircraft.Networkdisabled = true;
                aircraft.ReportKilled();
            }
            if (!aircraft.disabled) Overload();
            if (aircraft.disabled && shed < 4 && Time.time > nextBreak)
            {
                if (nextBreak > 0f)
                {
                    AeroPart next = null;
                    if (aircraft.rb.velocity.sqrMagnitude > 40f * 40f)
                        foreach (AeroPart panel in forebody)
                            if (!Gone(panel) && panel.hitPoints < 40f &&
                                (next == null || panel.hitPoints < next.hitPoints)) next = panel;
                    if (next == null)
                        next = parts.Where(p => !Gone(p) && Detachable(p))
                            .OrderBy(p => p.hitPoints).ThenByDescending(p => (p.transform.position - transform.position).sqrMagnitude).FirstOrDefault();
                    if (next != null) { Break(next, true); shed++; }
                }
                nextBreak = Time.time + Random.Range(BreakupMin, BreakupMax);
            }
        }

        private void Overload()
        {
            float rightUp = transform.right.y;
            float g = 1f / Mathf.Sqrt(Mathf.Max(1f - rightUp * rightUp, .05f));
            g += Mathf.Abs(transform.InverseTransformDirection(aircraft.rb.angularVelocity).x) * .8f;
            foreach (AeroPart p in parts)
            {
                if (p == null || p.hitPoints >= 50f || Gone(p) || !Detachable(p)) continue;
                float holds = 1.15f + .5f * Mathf.Max(p.hitPoints, 0f) / 50f;
                if (g > holds && Random.value < .5f) Break(p);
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
    [HarmonyLib.HarmonyPatch(typeof(Unit), nameof(Unit.RegisterHit))]
    internal static class MegaplaneSelfHitPatch
    {
        private static bool Prefix(Unit __instance, Unit hitUnit) => !(hitUnit == __instance && MegaplaneModule.Is(__instance));
    }
}
