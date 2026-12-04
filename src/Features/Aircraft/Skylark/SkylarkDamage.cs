using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace BoscaliSummer.Features.Skylark
{
    // Runtime structural damage state for the VS-4 Skylark:
    // - Tracks the four lift-fan booms/ducts, turbogenerator fuselage, nose/radome, tail and C2 mast.
    // - Exposes fan health, thrust capacity and hover stability to SkylarkDrive / SkylarkFlightMode / SkylarkAnimation.
    // - Shuts down detached fan nozzles, triggers server-side detachment in simplePhysics or overkill hits,
    //   reveals seam fracture bulkheads + enclosed internal hardware, scorches fittings and syncs repairs.
    // Note: all serialized fields use flat arrays of UnityEngine.Object / primitives so Unity's native Object.Instantiate
    // clones every reference from the template prefab cleanly.
    internal sealed class SkylarkDamage : MonoBehaviour
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        internal sealed class SeamCap
        {
            public GameObject Visual;
            public UnitPart Owner;
            public UnitPart Neighbor;
            public Vector3 OwnerAnchor;
            public Vector3 NeighborAnchor;
        }

        [SerializeField] private Aircraft aircraft;
        [SerializeField] private AeroPart[] parts;
        [SerializeField] private AeroPart[] fanParts;
        [SerializeField] private AeroPart nosePart, enginePart, tailPart, mastPart, radomePart;

        [SerializeField] private GameObject[] seamVisuals;
        [SerializeField] private UnitPart[] seamOwners, seamNeighbors;
        [SerializeField] private Vector3[] seamOwnerAnchors, seamNeighborAnchors;

        [SerializeField] private GameObject[] internalVisuals;
        [SerializeField] private UnitPart[] internalHosts, internalNeighbors;
        [SerializeField] private int[] internalNeighborStarts, internalNeighborCounts;

        [SerializeField] private GameObject[] ductScorch;

        [SerializeField] private UnitPart[] fittingOwners;
        [SerializeField] private Renderer[] fittingRenderers;
        [SerializeField] private Color[] fittingBaseColors;
        [SerializeField] private int[] fittingStarts, fittingCounts;

        private DuctedThrustSystem propulsion;
        private JetNozzle[] nozzles;
        private readonly float[] baseProportions = new float[4];
        private readonly bool[] failedNozzles = new bool[4];
        private float[] lastHp;
        private SkylarkPartMaterials[] partMaterials;
        private readonly HashSet<AeroPart> detachedSent = new HashSet<AeroPart>();
        private MaterialPropertyBlock scorchBlock;
        private bool visualsDirty = true;

        internal float FanThrustCapacity { get; private set; } = 1f;
        internal float HoverStability { get; private set; } = 1f;
        internal bool EngineLost => enginePart == null || enginePart.IsDetached() || enginePart.hitPoints <= 0f;
        internal bool NoseLost => nosePart == null || nosePart.IsDetached();
        internal bool TailLost => tailPart == null || tailPart.IsDetached();
        internal bool MastLost => mastPart == null || mastPart.IsDetached() || mastPart.hitPoints <= 25f;
        internal int ActiveFractureCaps { get; private set; }
        internal int RevealedInternals { get; private set; }

        internal void Configure(Aircraft owner, Dictionary<string, Transform> nodes, SkylarkWreckArt.Result wreck)
        {
            aircraft = owner;
            AeroPart PartOf(string nodeName) =>
                nodes.TryGetValue(nodeName, out Transform t) && t != null ? t.GetComponentInParent<AeroPart>(true) : null;

            parts = owner.GetComponentsInChildren<AeroPart>(true);
            fanParts = new[]
            {
                PartOf("Duct_FL"), PartOf("Duct_FR"), PartOf("Duct_RL"), PartOf("Duct_RR")
            };
            nosePart = PartOf("Fuselage_Nose");
            radomePart = PartOf("Fuselage_Radome");
            enginePart = PartOf("Fuselage_Engine");
            tailPart = PartOf("Fuselage_Tail");
            mastPart = PartOf("C2_Mast");
            AeroPart cockpitPart = PartOf("Fuselage_Cockpit");
            AeroPart rootPart = owner.GetComponent<AeroPart>();

            List<SeamCap> seams = wreck != null ? wreck.Seams : new List<SeamCap>();
            seamVisuals = new GameObject[seams.Count];
            seamOwners = new UnitPart[seams.Count];
            seamNeighbors = new UnitPart[seams.Count];
            seamOwnerAnchors = new Vector3[seams.Count];
            seamNeighborAnchors = new Vector3[seams.Count];
            for (int i = 0; i < seams.Count; i++)
            {
                seamVisuals[i] = seams[i].Visual;
                seamOwners[i] = seams[i].Owner;
                seamNeighbors[i] = seams[i].Neighbor;
                seamOwnerAnchors[i] = seams[i].OwnerAnchor;
                seamNeighborAnchors[i] = seams[i].NeighborAnchor;
            }
            ductScorch = wreck != null ? wreck.DuctScorch : Array.Empty<GameObject>();

            var intVis = new List<GameObject>();
            var intHost = new List<UnitPart>();
            var intNeigh = new List<UnitPart>();
            var intStart = new List<int>();
            var intCount = new List<int>();
            void AddInternal(string name, AeroPart host, params AeroPart[] neighbors)
            {
                if (!nodes.TryGetValue(name, out Transform node) || node == null || host == null) return;
                node.gameObject.SetActive(false);
                intVis.Add(node.gameObject);
                intHost.Add(host);
                intStart.Add(intNeigh.Count);
                int added = 0;
                for (int i = 0; i < neighbors.Length; i++)
                    if (neighbors[i] != null) { intNeigh.Add(neighbors[i]); added++; }
                intCount.Add(added);
            }
            AddInternal("Internal_Radar", nosePart, radomePart);
            AddInternal("Internal_Avionics", nosePart, cockpitPart, radomePart);
            AddInternal("Internal_Battery", cockpitPart, nosePart, rootPart);
            AddInternal("Internal_Harness", cockpitPart, nosePart, rootPart);
            AddInternal("Internal_Center", rootPart, cockpitPart, enginePart, PartOf("Wing_L"), PartOf("Wing_R"),
                PartOf("Sidepod_L"), PartOf("Sidepod_R"), PartOf("Intake_L"), PartOf("Intake_R"));
            AddInternal("Internal_Turbogenerator", enginePart, tailPart, rootPart, PartOf("Arm_RL"), PartOf("Arm_RR"));
            internalVisuals = intVis.ToArray();
            internalHosts = intHost.ToArray();
            internalNeighbors = intNeigh.ToArray();
            internalNeighborStarts = intStart.ToArray();
            internalNeighborCounts = intCount.ToArray();

            var fitOwners = new List<UnitPart>();
            var fitRenderers = new List<Renderer>();
            var fitColors = new List<Color>();
            var fitStarts = new List<int>();
            var fitCounts = new List<int>();
            foreach (AeroPart part in parts)
            {
                Renderer[] renderers = part.GetComponentsInChildren<Renderer>(true)
                    .Where(r => r != null && r.GetComponentInParent<AeroPart>(true) == part && IsScorchableFitting(r))
                    .ToArray();
                if (renderers.Length == 0) continue;
                fitOwners.Add(part);
                fitStarts.Add(fitRenderers.Count);
                fitCounts.Add(renderers.Length);
                for (int i = 0; i < renderers.Length; i++)
                {
                    Renderer r = renderers[i];
                    fitRenderers.Add(r);
                    fitColors.Add(r.sharedMaterial.HasProperty(BaseColorId) ? r.sharedMaterial.GetColor(BaseColorId)
                        : r.sharedMaterial.HasProperty(ColorId) ? r.sharedMaterial.color : Color.white);
                }
            }
            fittingOwners = fitOwners.ToArray();
            fittingRenderers = fitRenderers.ToArray();
            fittingBaseColors = fitColors.ToArray();
            fittingStarts = fitStarts.ToArray();
            fittingCounts = fitCounts.ToArray();
        }

        private static bool IsScorchableFitting(Renderer renderer)
        {
            Material mat = renderer.sharedMaterial;
            if (mat == null || !mat.name.StartsWith("BS_Skylark_", StringComparison.Ordinal)) return false;
            if (mat.name.StartsWith("BS_Skylark_Skin", StringComparison.Ordinal) || mat.shader.name == "Shader Graphs/AircraftSkin")
                return false;
            string n = renderer.name;
            if (n.StartsWith("Wreck_", StringComparison.Ordinal) || n.StartsWith("Internal_", StringComparison.Ordinal)
                || n.StartsWith("Rotor_", StringComparison.Ordinal) || n.StartsWith("Strobe_", StringComparison.Ordinal)
                || n.StartsWith("SkylarkLamp_", StringComparison.Ordinal) || n.StartsWith("ExhaustGlow_", StringComparison.Ordinal)
                || n.StartsWith("GunCoil", StringComparison.Ordinal) || n == "GunGlow" || n == "C2_Mast_Beacon"
                || n.StartsWith("SkylarkCockpit", StringComparison.Ordinal) || n.StartsWith("Cockpit_", StringComparison.Ordinal))
                return false;
            return mat.HasProperty(BaseColorId) || mat.HasProperty(ColorId);
        }

        private void Awake()
        {
            if (aircraft == null) aircraft = GetComponent<Aircraft>();
            propulsion = GetComponent<DuctedThrustSystem>();
            nozzles = propulsion != null ? propulsion.nozzles : Array.Empty<JetNozzle>();
            for (int i = 0; i < 4 && i < nozzles.Length; i++)
                if (nozzles[i] != null) baseProportions[i] = nozzles[i].thrustProportion;

            if (parts != null)
            {
                lastHp = new float[parts.Length];
                partMaterials = new SkylarkPartMaterials[parts.Length];
                for (int i = 0; i < parts.Length; i++)
                {
                    AeroPart part = parts[i];
                    if (part == null) continue;
                    lastHp[i] = part.hitPoints;
                    partMaterials[i] = part.GetComponent<SkylarkPartMaterials>();
                    part.onApplyDamage += _ => OnPartDamaged(part);
                    part.onPartDetached += _ => OnPartDetached();
                    part.onParentDetached += _ => OnPartDetached();
                }
            }
        }

        private void OnEnable() => InvokeRepeating(nameof(Refresh), 0f, .15f);
        private void OnDisable() => CancelInvoke(nameof(Refresh));

        internal bool IsFanDetached(int index) =>
            fanParts == null || index < 0 || index >= fanParts.Length || fanParts[index] == null || fanParts[index].IsDetached();

        internal float FanHealth(int index)
        {
            if (IsFanDetached(index)) return 0f;
            float hp = fanParts[index].hitPoints;
            if (hp <= 0f) return 0f;
            return Mathf.Lerp(.45f, 1f, Mathf.Clamp01(hp * .01f));
        }

        private void OnPartDamaged(AeroPart part)
        {
            visualsDirty = true;
            if (aircraft == null || !aircraft.IsServer || part == null || part.IsDetached() || part.gameObject == aircraft.gameObject) return;
            if (detachedSent.Contains(part)) return;
            // Critical cockpit stays attached until disintegrated so ejection / fatal descent remains intact.
            if (part == aircraft.cockpit && part.hitPoints > part.integrityThreshold) return;

            float threshold = part.GetStructuralThreshold();
            bool shouldDetach = part.hitPoints <= 0f || (part.simplePhysics && part.hitPoints <= threshold) || part.hitPoints <= part.integrityThreshold;
            if (!shouldDetach) return;

            detachedSent.Add(part);
            Vector3 velocity = part.rb != null ? part.rb.GetPointVelocity(part.transform.position)
                : aircraft.rb != null ? aircraft.rb.GetPointVelocity(part.transform.position) : Vector3.zero;
            aircraft.DetachPart(part.id, velocity, part.transform.position - aircraft.transform.position);
        }

        private void OnPartDetached()
        {
            visualsDirty = true;
            UpdateFans();
        }

        private void Refresh()
        {
            if (aircraft == null) return;
            UpdateFans();
            CheckHpChanges();
            RefreshSeamCaps();
            RefreshInternals();
            if (!visualsDirty) return;
            visualsDirty = false;
            RefreshDuctScorch();
            RefreshFittings();
        }

        private void UpdateFans()
        {
            float total = 0f;
            int alive = 0;
            bool leftAlive = false, rightAlive = false, frontAlive = false, rearAlive = false;
            for (int i = 0; i < 4; i++)
            {
                float h = FanHealth(i);
                total += h;
                bool detached = IsFanDetached(i) || h <= 0f;
                if (!detached)
                {
                    alive++;
                    if (i % 2 == 0) leftAlive = true; else rightAlive = true;
                    if (i < 2) frontAlive = true; else rearAlive = true;
                }
                if (i < nozzles.Length && nozzles[i] != null)
                {
                    if (detached)
                    {
                        nozzles[i].thrustProportion = 0f;
                        nozzles[i].pitchThrust = 0f;
                        nozzles[i].rollThrust = 0f;
                        if (nozzles[i].thrustAudio != null && nozzles[i].thrustAudio.isPlaying) nozzles[i].thrustAudio.Stop();
                        if (!failedNozzles[i])
                        {
                            failedNozzles[i] = true;
                            if (nozzles[i].failureEffect != null) nozzles[i].FailureEffect();
                        }
                    }
                    else if (failedNozzles[i])
                    {
                        failedNozzles[i] = false;
                        if (baseProportions[i] > 0f) nozzles[i].thrustProportion = baseProportions[i];
                    }
                }
            }
            FanThrustCapacity = total * .25f;
            if (alive >= 4) HoverStability = 1f;
            else if (alive == 3) HoverStability = .38f;
            else if (alive == 2 && leftAlive && rightAlive && frontAlive && rearAlive) HoverStability = .25f;
            else HoverStability = 0f;
        }

        private void CheckHpChanges()
        {
            if (parts == null) return;
            for (int i = 0; i < parts.Length; i++)
            {
                AeroPart part = parts[i];
                if (part == null) continue;
                float hp = part.hitPoints;
                if (Mathf.Abs(hp - lastHp[i]) <= .5f) continue;

                // Repair sync: restore skin material _HitPoints, disintegration state, and server detach tracking.
                if (hp > lastHp[i] + 5f)
                {
                    if (partMaterials[i] != null) partMaterials[i].SyncHitPoints(hp);
                    if (!part.IsDetached())
                    {
                        detachedSent.Remove(part);
                        if (hp > part.integrityThreshold && part.disintegrateObjects != null)
                        {
                            part.fragmented = false;
                            for (int k = 0; k < part.disintegrateObjects.Length; k++)
                            {
                                GameObject obj = part.disintegrateObjects[k];
                                if (obj == null) continue;
                                if (obj.TryGetComponent(out Renderer renderer)) renderer.enabled = true;
                                obj.layer = part.gameObject.layer;
                            }
                        }
                    }
                }
                lastHp[i] = hp;
                visualsDirty = true;
            }
        }

        private bool SeamExposed(int i)
        {
            GameObject visual = seamVisuals[i];
            UnitPart owner = seamOwners[i];
            if (visual == null || owner == null) return false;
            UnitPart neighbor = seamNeighbors[i];
            if (neighbor == null) return owner.IsDetached();
            if (!owner.IsDetached() && !neighbor.IsDetached()) return false;
            Vector3 a = owner.transform.TransformPoint(seamOwnerAnchors[i]);
            Vector3 b = neighbor.transform.TransformPoint(seamNeighborAnchors[i]);
            return (a - b).sqrMagnitude > .025f * .025f;
        }

        private void RefreshSeamCaps()
        {
            if (seamVisuals == null) return;
            int active = 0;
            for (int i = 0; i < seamVisuals.Length; i++)
            {
                GameObject visual = seamVisuals[i];
                if (visual == null) continue;
                bool show = SeamExposed(i);
                if (visual.activeSelf != show) visual.SetActive(show);
                if (show) active++;
            }
            ActiveFractureCaps = active;
        }

        private bool InternalExposed(int i)
        {
            UnitPart host = internalHosts[i];
            if (host == null) return false;
            if (host.hitPoints < 75f) return true;
            int start = internalNeighborStarts[i], count = internalNeighborCounts[i];
            for (int n = 0; n < count; n++)
            {
                UnitPart neighbor = internalNeighbors[start + n];
                if (neighbor == null || neighbor.IsDetached() != host.IsDetached()) return true;
            }
            return false;
        }

        private void RefreshInternals()
        {
            if (internalVisuals == null) return;
            int active = 0;
            for (int i = 0; i < internalVisuals.Length; i++)
            {
                GameObject visual = internalVisuals[i];
                if (visual == null) continue;
                bool show = InternalExposed(i);
                if (visual.activeSelf != show) visual.SetActive(show);
                if (show) active++;
            }
            RevealedInternals = active;
        }

        private void RefreshDuctScorch()
        {
            if (ductScorch == null || fanParts == null) return;
            for (int i = 0; i < ductScorch.Length && i < fanParts.Length; i++)
            {
                GameObject scorch = ductScorch[i];
                if (scorch == null || fanParts[i] == null) continue;
                bool show = fanParts[i].hitPoints <= 60f;
                if (scorch.activeSelf != show) scorch.SetActive(show);
            }
        }

        private void RefreshFittings()
        {
            if (fittingOwners == null || fittingRenderers == null) return;
            if (scorchBlock == null) scorchBlock = new MaterialPropertyBlock();
            for (int i = 0; i < fittingOwners.Length; i++)
            {
                UnitPart owner = fittingOwners[i];
                if (owner == null) continue;
                float hp = owner.hitPoints;
                bool scorched = hp < 75f;
                float shade = scorched ? Mathf.Lerp(.35f, 1f, Mathf.Clamp01(hp / 75f)) : 1f;
                int start = fittingStarts[i], count = fittingCounts[i];
                for (int k = 0; k < count; k++)
                {
                    int idx = start + k;
                    Renderer renderer = fittingRenderers[idx];
                    if (renderer == null) continue;
                    if (!scorched)
                    {
                        scorchBlock.Clear();
                        renderer.SetPropertyBlock(scorchBlock);
                    }
                    else
                    {
                        Color c = fittingBaseColors[idx] * shade;
                        c.a = fittingBaseColors[idx].a;
                        renderer.GetPropertyBlock(scorchBlock);
                        scorchBlock.SetColor(BaseColorId, c);
                        scorchBlock.SetColor(ColorId, c);
                        renderer.SetPropertyBlock(scorchBlock);
                    }
                }
            }
        }
    }
}
