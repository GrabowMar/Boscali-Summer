using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace BoscaliSummer.Features.Skylark
{
    internal static class SkylarkGeometry
    {
        internal static void Refit(Aircraft aircraft, Dictionary<string, Transform> nodes)
        {
            string[] solidPrefixes = { "Fuselage_", "Wing_", "LERX_", "Sidepod_", "Intake_", "Canard_", "Arm_", "Fin_", "Ruddervator_", "Elevon_", "Flap_", "Endplate_" };
            foreach (Transform t in nodes.Values)
            {
                if (t.name.EndsWith("_LOD") || t.name.StartsWith("LodMid_") || (t.name != "SkylarkVisuals" && !solidPrefixes.Any(p => t.name.StartsWith(p)))) continue;
                MeshFilter mesh = t.GetComponent<MeshFilter>();
                AeroPart owner = t.GetComponentInParent<AeroPart>(true);
                if (mesh == null || owner == null) continue;
                MeshCollider collider = t.gameObject.AddComponent<MeshCollider>();

                Mesh originalMesh = SkylarkAirframeMeshes.OriginalMeshes.TryGetValue(t, out Mesh saved) ? saved : mesh.sharedMesh;
                collider.sharedMesh = t.name == "Fuselage_Cockpit" ? nodes["Fuselage_Cockpit_LOD"].GetComponent<MeshFilter>().sharedMesh : originalMesh;
                collider.convex = true;
                t.gameObject.layer = owner.gameObject.layer;
                t.gameObject.AddComponent<SkylarkHitbox>().Owner = owner;
            }
            SkylarkAirframeMeshes.ClearOriginalMeshes();
            foreach (string suffix in new[] { "FL", "FR", "RL", "RR" })
            {
                Transform duct = nodes["Duct_" + suffix];
                AeroPart owner = duct.GetComponentInParent<AeroPart>(true);
                for (int i = 0; i < 16; i++)
                {
                    float angle = i * Mathf.PI / 8f;
                    float sector = Mathf.Repeat(angle + Mathf.PI / 8f, Mathf.PI / 4f) - Mathf.PI / 8f;
                    float k = SkylarkTemplate.Scale, outside = .93f * k / Mathf.Cos(sector), radius = (.86f * k + outside) * .5f;
                    GameObject segment = new GameObject("ShroudHitbox_" + suffix + "_" + i);
                    segment.layer = owner.gameObject.layer;
                    segment.transform.SetParent(duct, false);
                    segment.transform.SetLocalPositionAndRotation(new Vector3(radius * Mathf.Cos(angle), radius * Mathf.Sin(angle), -.06f), Quaternion.AngleAxis(angle * Mathf.Rad2Deg, Vector3.forward));
                    BoxCollider box = segment.AddComponent<BoxCollider>();
                    box.size = new Vector3(outside - .86f * k, 2f * radius * Mathf.Tan(Mathf.PI / 16f), .44f); // duct space: SkylarkDucts' shroud spans z +.15..-.27
                    segment.AddComponent<SkylarkHitbox>().Owner = owner;
                }
            }
            foreach (IGrouping<AeroPart, SkylarkHitbox> group in aircraft.GetComponentsInChildren<SkylarkHitbox>(true).GroupBy(h => h.Owner))
            {
                SkylarkDamageGroup shared = group.Key.gameObject.AddComponent<SkylarkDamageGroup>();
                foreach (SkylarkHitbox hitbox in group) { hitbox.Group = shared; hitbox.BlastShare = 1f / group.Count(); }
            }
            RestoreLods(aircraft, nodes);
        }

        internal static void WireDisintegration(Aircraft aircraft)
        {
            foreach (AeroPart part in aircraft.GetComponentsInChildren<AeroPart>(true))
            {
                if (part.gameObject == aircraft.gameObject || part.name == "cockpit_F")
                {
                    part.disintegrateObjects = System.Array.Empty<GameObject>();
                    continue;
                }
                var objects = new HashSet<GameObject>();
                foreach (SkylarkHitbox hitbox in part.GetComponentsInChildren<SkylarkHitbox>(true))
                    if (hitbox.Owner == part) objects.Add(hitbox.gameObject);
                foreach (Renderer renderer in part.GetComponentsInChildren<Renderer>(true))
                {
                    if (renderer.GetComponentInParent<AeroPart>(true) != part) continue;
                    string n = renderer.name;
                    if (n.StartsWith("Wreck_", System.StringComparison.Ordinal) || n.StartsWith("Internal_", System.StringComparison.Ordinal)) continue;
                    objects.Add(renderer.gameObject);
                }
                part.disintegrateObjects = objects.ToArray();
            }
        }

        private static void RestoreLods(Aircraft aircraft, Dictionary<string, Transform> nodes)
        {
            var authored = new HashSet<Renderer>(nodes.Values.Select(t => t.GetComponent<Renderer>()).Where(r => r != null));
            bool Excluded(Renderer r) => r.name.StartsWith("Cockpit") || r.name.StartsWith("Canopy") || r.name.StartsWith("Rotor")
                || r.name.StartsWith("Internal_") || r.name.StartsWith("Wreck_")
                || r.name == "Tacscreen" || r.name == "Stick" || r.name == "Throttle" || r.name.StartsWith("MissileWarning");
            string FarName(string n) => n == "SkylarkVisuals" ? "BS_Skylark_LOD" : n + "_LOD";
            foreach (AeroPart part in aircraft.GetComponentsInChildren<AeroPart>(true))
            {
                Renderer[] renderers = part.GetComponentsInChildren<Renderer>(true)
                    .Where(r => authored.Contains(r) && r.GetComponentInParent<AeroPart>(true) == part && !Excluded(r)).ToArray();
                if (renderers.Length == 0) continue;
                Renderer[] near = renderers.Where(r => !r.name.EndsWith("_LOD") && !r.name.StartsWith("LodMid_")).ToArray();
                if (near.Length == 0) continue;

                var midList = new List<Renderer>();
                var farList = new List<Renderer>();
                var nearSet = new HashSet<Renderer>(near);
                foreach (Renderer r in near)
                {
                    Renderer midR = nodes.TryGetValue("LodMid_" + r.name, out Transform midNode) && midNode != null ? midNode.GetComponent<Renderer>() : null;
                    Renderer farR = nodes.TryGetValue(FarName(r.name), out Transform farNode) && farNode != null ? farNode.GetComponent<Renderer>() : null;
                    bool fine = r.name.StartsWith("Fittings_") || r.name.StartsWith("GearBrace")
                        || r.name.StartsWith("ExitVane") || r.name.StartsWith("AirbrakePetal_");
                    if (midR != null) midList.Add(midR);
                    else if (!fine) midList.Add(r);
                    if (farR != null) farList.Add(farR);
                    else if (!fine) farList.Add(midR != null ? midR : r);
                }
                Renderer[] mid = midList.Distinct().ToArray();
                Renderer[] far = farList.Distinct().ToArray();

                foreach (Renderer renderer in renderers) renderer.enabled = true;
                foreach (Renderer renderer in mid.Concat(far))
                    if (!nearSet.Contains(renderer)) renderer.shadowCastingMode = ShadowCastingMode.Off;

                LODGroup lod = part.gameObject.AddComponent<LODGroup>();
                lod.SetLODs(new[] { new LOD(.07f, near), new LOD(.02f, mid), new LOD(.001f, far) });
                lod.RecalculateBounds();
                float sizeRatio = Mathf.Max(.001f, lod.size / (10.116f * SkylarkTemplate.Scale));
                lod.SetLODs(new[] { new LOD(.07f * sizeRatio, near), new LOD(.02f * sizeRatio, mid), new LOD(.001f * sizeRatio, far) });
            }

            foreach (Transform t in nodes.Values.Where(t => t.name.StartsWith("Internal_ExhaustDuct_") || t.name.StartsWith("Internal_IntakeVanes_")))
            {
                if (!t.TryGetComponent<Renderer>(out var renderer)) continue;
                LODGroup lod = t.gameObject.AddComponent<LODGroup>();
                lod.SetLODs(new[] { new LOD(.08f, new[] { renderer }) });
                lod.RecalculateBounds();
            }
        }
    }

    internal sealed class SkylarkCollisionFilter : MonoBehaviour
    {
        private static WaitForSeconds _waitForSeconds1 = new WaitForSeconds(1f);
        [SerializeField] private Aircraft aircraft;
        [SerializeField] private Collider[] colliders;
        [SerializeField] private UnitPart[] owners;
        private Coroutine restoreContacts;

        internal void Configure(Aircraft source)
        {
            aircraft = source;
            colliders = source.GetComponentsInChildren<Collider>(true);
            owners = colliders.Select(c => c.GetComponentInParent<UnitPart>(true)).ToArray();
        }

        private void Awake()
        {
            aircraft.onInitialize += IgnoreInternalContacts;
            foreach (UnitPart part in owners.Where(p => p != null).Distinct()) part.onParentDetached += Detached;
        }

        private void IgnoreInternalContacts()
        {
            if (colliders == null || owners == null) return;
            for (int i = 0; i < colliders.Length; i++)
                for (int j = i + 1; j < colliders.Length; j++)
                    if (colliders[i] != null && colliders[j] != null && colliders[i].enabled && colliders[j].enabled && owners[i] != owners[j])
                        Physics.IgnoreCollision(colliders[i], colliders[j]);
        }

        private void Detached(UnitPart part)
        {
            if (restoreContacts != null) StopCoroutine(restoreContacts);
            restoreContacts = StartCoroutine(RestoreDebrisContacts());
        }

        private System.Collections.IEnumerator RestoreDebrisContacts()
        {
            yield return _waitForSeconds1;
            if (colliders == null || owners == null) { restoreContacts = null; yield break; }
            UnitPart[] assemblies = owners.Select(AssemblyRoot).ToArray();
            for (int i = 0; i < colliders.Length; i++)
                if (colliders[i] != null && colliders[i].enabled && owners[i] != null)
                    for (int j = i + 1; j < colliders.Length; j++)
                        if (colliders[j] != null && colliders[j].enabled && owners[j] != null && owners[i] != owners[j])
                            Physics.IgnoreCollision(colliders[i], colliders[j], assemblies[i] == assemblies[j]);
            restoreContacts = null;
        }

        private static UnitPart AssemblyRoot(UnitPart part)
        {
            while (part != null)
            {
                UnitPart.AttachInfo attachment = part.attachInfo;
                if (attachment == null || attachment.detachedFromParentPart) return part;
                UnitPart parent = attachment.parentPart;
                if (parent == null) return part;
                part = parent;
            }
            return null;
        }

        private void OnDestroy()
        {
            if (aircraft != null) aircraft.onInitialize -= IgnoreInternalContacts;
            if (owners != null)
                foreach (UnitPart part in owners.Where(p => p != null).Distinct()) part.onParentDetached -= Detached;
        }
    }

    internal sealed class SkylarkHitbox : MonoBehaviour, IDamageable
    {
        [SerializeField] internal AeroPart Owner;
        [SerializeField] internal SkylarkDamageGroup Group;
        [SerializeField] internal float BlastShare = 1f;
        public void TakeDamage(float pierce, float blast, float affected, float fire, float impact, PersistentID dealer)
        {
            if (Owner == null) return;
            bool areaHit = pierce == 0f && impact == 0f;
            float scaledAffected = areaHit && blast > 0f ? affected * BlastShare : affected;
            float scaledFire = areaHit && fire > 0f ? fire * BlastShare : fire;
            Owner.TakeDamage(pierce, blast, scaledAffected, scaledFire, impact, dealer);
        }
        public void ApplyDamage(float pierce, float blast, float fire, float impact)
        {
            if (Owner != null) Owner.ApplyDamage(pierce, blast, fire, impact);
        }
        public void TakeShockwave(Vector3 origin, float overpressure, float blastPower)
        {
            if (Owner != null && (Group == null || Group.AcceptShockwave(origin))) Owner.TakeShockwave(origin, overpressure, blastPower);
        }
        public void Detach(Vector3 velocity, Vector3 relativePos)
        {
            if (Owner != null) Owner.Detach(velocity, relativePos);
        }
        public ArmorProperties GetArmorProperties() => Owner != null ? Owner.GetArmorProperties() : default;
        public Unit GetUnit() => Owner != null ? Owner.GetUnit() : null;
        public float GetMass() => Owner != null ? Owner.GetMass() : 0f;
        public Transform GetTransform() => Owner != null ? Owner.GetTransform() : transform;
    }

    internal sealed class SkylarkDamageGroup : MonoBehaviour
    {
        private int lastFrame = -1;
        private Vector3 lastOrigin;
        internal bool AcceptShockwave(Vector3 origin)
        {
            if (lastFrame == Time.frameCount && lastOrigin == origin) return false;
            lastFrame = Time.frameCount;
            lastOrigin = origin;
            return true;
        }
    }
}
