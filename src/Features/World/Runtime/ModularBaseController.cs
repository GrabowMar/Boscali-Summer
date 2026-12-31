using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Runtime;

internal sealed class ModularBaseController : MonoBehaviour, IBaseRuntimeEntry
{
    private const int MaxChunks = 96;
    private const int FinalBalls = 6;
    private const float FinalBallFirst = 2.4f, FinalBallStep = 0.25f, FinalBallGap = 0.45f;
    private static readonly Color Soot = new Color(0.22f, 0.20f, 0.18f, 1f);
    private static readonly WaitForSeconds WaitFinalBallGap = new WaitForSeconds(FinalBallGap);

    private sealed class View
    {
        public BaseModuleSlot Slot;
        public UnitPart Part;
        public GameObject IntactRoot;
        public GameObject RuinRoot;
        public Renderer[] IntactRenderers = System.Array.Empty<Renderer>();
        public Collider[] Colliders = System.Array.Empty<Collider>();
        public Turret[] Turrets = System.Array.Empty<Turret>();
        public Weapon[] Weapons = System.Array.Empty<Weapon>();
        public Radar[] Radars = System.Array.Empty<Radar>();
        public TargetDetector[] Detectors = System.Array.Empty<TargetDetector>();
        public float Last = 1f;
        public int DebrisBucket;
        public int Stage;
        public bool Gone;
        public GameObject Fire;
        public GameObject Smoke;
    }

    public string BaseId = string.Empty;
    public string DisplayName = string.Empty;
    public byte SideByte;
    public bool HasTargetGlobalY;
    public float TargetGlobalY;

    private BaseGeography geography;
    private BaseTier tier = BaseTier.T1;
    private BaseArchetypeConfigSO archCfg;
    private BaseTierConfigSO tierCfg;
    private ModularBaseRepairState repairState;
    private View[] views = System.Array.Empty<View>();
    private readonly List<int> rebuiltScratch = new List<int>(8);
    private MultiHitPoint health;
    private SeaFire fire;
    private MaterialPropertyBlock block;
    private bool exploded;
    private bool destroyedEventSent;
    private int chunks;
    private GlobalPosition start;

    public Ship Ship { get; private set; }
    public ModularBaseRepairState RepairState => repairState;
    string IBaseRuntimeEntry.BaseId => BaseId;
    byte IBaseRuntimeEntry.Side => SideByte != 0 ? SideByte : FactionSideMap.SideOf(Ship);
    Vector3 IBaseRuntimeEntry.GlobalPos
    {
        get
        {
            GlobalPosition gp = transform.GlobalPosition();
            return new Vector3(gp.x, gp.y, gp.z);
        }
    }

    private void Awake()
    {
        Ship = GetComponent<Ship>();
        ModularBaseModuleMeta meta = GetComponent<ModularBaseModuleMeta>();
        if (meta == null || meta.Slots == null || meta.Slots.Length == 0) return;

        geography = (BaseGeography)meta.Geography;
        tier = ModularBaseCatalogDomain.ClampTier(meta.Tier);
        archCfg = ModularBaseLibrary.Graph.ArchetypeOf(geography);
        tierCfg = ModularBaseLibrary.Graph.TierOf(tier);
        if (string.IsNullOrEmpty(DisplayName)) DisplayName = archCfg.GeographyTag.DisplayName + " " + tierCfg.DisplayName;

        int slotCount = meta.Slots.Length;
        var found = new View[slotCount];
        var slotByIndex = new Dictionary<int, BaseModuleSlot>(slotCount);
        for (int i = 0; i < slotCount; i++) slotByIndex[meta.Slots[i].PointIndex] = meta.Slots[i];

        var tagToSlot = new Dictionary<int, int>(slotCount);
        foreach (SeaPointTag tag in GetComponentsInChildren<SeaPointTag>(true))
        {
            if (!slotByIndex.TryGetValue(tag.Index, out BaseModuleSlot slot)) continue;
            UnitPart part = tag.GetComponent<UnitPart>();
            if (part == null) continue;

            GameObject intactGo = null;
            GameObject ruinGo = null;
            Renderer[] intactRenderers = System.Array.Empty<Renderer>();
            if (slot.Role != BaseModuleRole.Foundation)
            {
                Transform intactT = tag.transform.Find("Intact");
                Transform ruinT = tag.transform.Find("Ruin");
                if (intactT != null)
                {
                    intactGo = intactT.gameObject;
                    intactRenderers = intactGo.GetComponentsInChildren<Renderer>(true);
                }
                if (ruinT != null) ruinGo = ruinT.gameObject;
                tagToSlot[tag.GetInstanceID()] = tag.Index;
            }

            found[tag.Index] = new View
            {
                Slot = slot,
                Part = part,
                IntactRoot = intactGo,
                RuinRoot = ruinGo,
                IntactRenderers = intactRenderers,
                Colliders = part.GetComponents<Collider>(),
            };
        }

        if (tagToSlot.Count > 0)
        {
            List<Turret>[] turrets = BucketByTag<Turret>(tagToSlot, slotCount);
            List<Weapon>[] weapons = BucketByTag<Weapon>(tagToSlot, slotCount);
            List<Radar>[] radars = BucketByTag<Radar>(tagToSlot, slotCount);
            List<TargetDetector>[] detectors = BucketByTag<TargetDetector>(tagToSlot, slotCount);
            for (int i = 0; i < slotCount; i++)
            {
                View view = found[i];
                if (view == null || view.Slot.Role == BaseModuleRole.Foundation) continue;
                if (turrets != null && turrets[i] != null) view.Turrets = turrets[i].ToArray();
                if (weapons != null && weapons[i] != null) view.Weapons = weapons[i].ToArray();
                if (radars != null && radars[i] != null) view.Radars = radars[i].ToArray();
                if (detectors != null && detectors[i] != null) view.Detectors = detectors[i].ToArray();
            }
        }

        health = gameObject.AddComponent<MultiHitPoint>();
        var modelModules = new List<BaseModuleState>(slotCount);
        for (int i = 0; i < found.Length; i++)
        {
            View view = found[i];
            BaseModuleSlot slot = meta.Slots[i];
            bool required = slot.Role != BaseModuleRole.Foundation;
            float cap = slot.Capacity > 0f ? slot.Capacity : 180f;
            health.Add(slot.DisplayName, view != null ? view.Part : null, cap, -1, required);
            modelModules.Add(new BaseModuleState(i, slot.Role, required, cap));
        }

        views = found;
        repairState = new ModularBaseRepairState(tierCfg.ToSpec(), modelModules);
    }

    private void OnEnable() => ModularBaseLibrary.RuntimeSet.Add(this);
    private void OnDisable() => ModularBaseLibrary.RuntimeSet.Remove(this);
    private void OnDestroy()
    {
        if (health != null)
        {
            health.PointChanged -= OnPointChanged;
            health.PointBroken -= OnPointBroken;
            health.AllBrokenReached -= OnAllBroken;
        }
        ModularBaseLibrary.RuntimeSet.Remove(this);
    }

    private void Start()
    {
        if (Ship == null || health == null || repairState == null) return;
        start = transform.GlobalPosition();
        if (string.IsNullOrEmpty(BaseId)) BaseId = Ship.UniqueName ?? ("MB_" + geography + "_" + tier);

        if (GameManager.gameState != GameState.Encyclopedia)
        {
            Vector3 local = transform.position;
            if (archCfg != null && archCfg.GeographyTag.GroundedOnWater)
            {
                local.y = Datum.LocalSeaY;
            }
            else if (HasTargetGlobalY)
            {
                var targetGlobal = new GlobalPosition(start.x, TargetGlobalY, start.z);
                local.y = targetGlobal.ToLocalPosition().y;
            }
            Quaternion rotation = transform.rotation;
            transform.SetPositionAndRotation(local, rotation);

            Rigidbody body = Ship.rb;
            if (body != null)
            {
                if ((archCfg != null && archCfg.FreezePhysics) || !GameAccess.IsServer())
                    body.isKinematic = true;
                body.constraints = RigidbodyConstraints.FreezeAll;
                body.position = local;
                body.rotation = rotation;
            }
            start = transform.GlobalPosition();

            if (TryGetComponent(out Airbase airbase) && airbase.SavedAirbase != null)
            {
                if (airbase.center != null) airbase.SavedAirbase.Center = airbase.center.GlobalPosition();
                if (airbase.aircraftSelectionTransform != null)
                    airbase.SavedAirbase.SelectionPosition = airbase.aircraftSelectionTransform.GlobalPosition();
            }
        }

        for (int i = 0; i < views.Length; i++)
        {
            View view = views[i];
            if (view == null || view.Part == null) continue;
            float cap = view.Slot.Capacity > 0f ? view.Slot.Capacity : 180f;
            if (Mathf.Approximately(view.Part.hitPoints, 100f) && !Mathf.Approximately(cap, 100f))
                view.Part.hitPoints = cap;
            view.Last = cap > 0f ? Mathf.Clamp01(view.Part.hitPoints / cap) : 1f;
        }

        health.PointChanged += OnPointChanged;
        health.PointBroken += OnPointBroken;
        health.AllBrokenReached += OnAllBroken;
        fire = SeaFire.Bind(gameObject);
    }

    private void Update()
    {
        if (Ship == null || exploded) return;
        if (Ship.disabled)
        {
            if (repairState != null) repairState.ForceBaseNeutralized();
            ExplodePermanentRuin();
        }
    }

    bool IBaseRuntimeEntry.TickRepair(float dtSeconds)
    {
        if (exploded || repairState == null || !GameAccess.IsServer()) return false;
        bool changed = ModularBaseLibrary.Graph.RepairPolicy.EvaluateTick(
            repairState, dtSeconds, rebuiltScratch, out bool newlyExhausted);

        if (changed)
        {
            for (int i = 0; i < repairState.Modules.Count; i++)
            {
                BaseModuleState m = repairState.Modules[i];
                View view = Find(i);
                if (view == null || view.Part == null) continue;

                if (rebuiltScratch.Contains(i))
                    ReconstructModuleView(view, m);
                else if (!m.Broken && !view.Gone && m.Hp > view.Part.hitPoints + 0.05f)
                {
                    view.Part.hitPoints = m.Hp;
                    if (health != null) health.Restore(i, m.Hp);
                    float frac = m.Fraction01;
                    view.Last = frac;
                    ApplyLook(view, frac);
                }
            }
        }

        if (newlyExhausted)
        {
            ModularBaseLibrary.Graph.RepairExhaustedChannel.Raise(new BaseRepairExhaustedEvent(
                BaseId, DisplayName, geography, tier,
                ((IBaseRuntimeEntry)this).Side, repairState.TotalRebuildsUsed, repairState.Spec.MaxRebuilds));
            changed = true;
        }
        return changed;
    }

    bool IBaseRuntimeEntry.TryAddExternalRepairReserve(float amount)
    {
        if (exploded || repairState == null) return false;
        return repairState.TryAddExternalRepairReserve(amount);
    }

    ModularBaseView IBaseRuntimeEntry.SnapshotView()
    {
        GlobalPosition gp = transform.GlobalPosition();
        byte side = ((IBaseRuntimeEntry)this).Side;
        float foot = ModularBaseCatalogDomain.FootprintRadius(geography, tier);
        float slowRad = tierCfg != null ? tierCfg.SlowdownRadiusM : 0f;
        float slowVal = tierCfg != null ? tierCfg.SlowdownFactor : 0f;
        if (repairState == null)
        {
            return new ModularBaseView(
                BaseId, DisplayName, (ModularBaseGeography)(byte)geography, (byte)tier, side,
                gp.x, gp.y, gp.z, foot, 0f, 0f, 0f, 0, 0, 0, 0,
                false, true, true, false, false, false, false, slowRad, 0f);
        }
        BaseSynergyState syn = repairState.Synergy;
        bool destroyed = exploded || repairState.BaseNeutralized;
        bool coreAlive = !exploded && !repairState.CoreDestroyed;
        return new ModularBaseView(
            BaseId, DisplayName, (ModularBaseGeography)(byte)geography, (byte)tier, side,
            gp.x, gp.y, gp.z, foot,
            repairState.Integrity01,
            repairState.AverageCap01,
            repairState.Reserve01,
            repairState.TotalRebuildsUsed,
            repairState.Spec.MaxRebuilds,
            repairState.ActiveModuleCount,
            repairState.TotalTrackedModuleCount,
            coreAlive,
            destroyed,
            repairState.RepairExhausted,
            syn.HasPower,
            syn.HasRadar,
            syn.HasRepairBay,
            syn.HasMunitions,
            slowRad,
            !destroyed ? slowVal : 0f);
    }

    private void OnPointChanged(int index)
    {
        if (exploded || repairState == null) return;
        View view = Find(index);
        if (view == null || view.Gone || view.Slot.Role == BaseModuleRole.Foundation) return;
        float fraction = health.Fraction(index);
        if (fraction >= view.Last - 0.0001f) return;

        float hp = view.Part != null ? view.Part.hitPoints : 0f;
        repairState.OnDamage(index, hp, isNowBroken: false);

        int bucket = Mathf.FloorToInt((1f - fraction) * 4f);
        if (bucket > view.DebrisBucket)
        {
            SpawnDebris(view, bucket - view.DebrisBucket);
            view.DebrisBucket = bucket;
        }
        ApplyLook(view, fraction);

        view.Last = fraction;
        ModularBaseLibrary.Graph.ModuleDamagedChannel.Raise(
            new BaseModuleDamagedEvent(BaseId, geography, tier, index, view.Slot.Role, fraction));
    }

    private void OnPointBroken(int index)
    {
        if (exploded || repairState == null) return;
        View view = Find(index);
        if (view == null || view.Gone) return;

        // Foundations are indestructible terrain plinths/caissons/ramparts: never break or cascade.
        if (view.Slot.Role == BaseModuleRole.Foundation)
        {
            if (view.Part != null) view.Part.hitPoints = 1_000_000f;
            if (health != null) health.Restore(index, 1_000_000f);
            return;
        }

        view.Gone = true;
        repairState.OnDamage(index, 0f, isNowBroken: true);
        SpawnDebris(view, 4);

        Vector3 at = view.Part != null ? view.Part.transform.TransformPoint(view.Slot.Center) : transform.position;
        if (fire != null) fire.Ball(at, Mathf.Clamp(view.Slot.Size.magnitude * 0.032f, 0.8f, 2.4f));
        Burst(view, at);
        SwapToRuinVisual(view);
        SetPartCombatActive(view, active: false);

        if (view.Slot.Role == BaseModuleRole.VtolPad && Ship != null)
            SeaFacility.Disable(gameObject);

        BaseModuleRoleTagSO roleTag = ModularBaseLibrary.Graph.RoleTagOf(view.Slot.Role);
        ModularBaseLibrary.Graph.ModuleStateChangedChannel.Raise(new BaseModuleStateChangedEvent(
            BaseId, index, view.Slot.Role, broken: true, reconstructed: false,
            repairState.Modules[index].StructuralCap01));

        if (ModularBaseLibrary.Graph.DestructionPolicy.ShouldDestroy(repairState, index, roleTag))
            OnAllBroken();
    }

    private void OnAllBroken()
    {
        if (exploded) return;
        exploded = true;
        if (repairState != null) repairState.ForceBaseNeutralized();
        if (GameAccess.IsServer() && Ship != null && !Ship.disabled)
        {
            Ship.Networkdisabled = true;
            Ship.ReportKilled();
        }
        ExplodePermanentRuin();
    }

    private void ExplodePermanentRuin()
    {
        if (exploded && destroyedEventSent) return;
        exploded = true;

        var standing = new List<View>();
        for (int i = 0; i < views.Length; i++)
        {
            View view = views[i];
            if (view == null || view.Slot.Role == BaseModuleRole.Foundation || view.Gone) continue;
            view.Gone = true;
            SwapToRuinVisual(view);
            SetPartCombatActive(view, active: false);
            standing.Add(view);
        }

        if (fire != null && standing.Count > 0)
        {
            standing.Sort((a, b) => b.Slot.Size.magnitude.CompareTo(a.Slot.Size.magnitude));
            var at = new List<Vector3>(Mathf.Min(standing.Count, FinalBalls));
            for (int i = 0; i < standing.Count && i < FinalBalls; i++)
                if (standing[i].Part != null)
                    at.Add(standing[i].Part.transform.TransformPoint(standing[i].Slot.Center));
            StartCoroutine(RollCookoff(at));
        }

        SilenceAll(transform);
        if (Ship != null) SeaFacility.Disable(gameObject);

        if (!destroyedEventSent)
        {
            destroyedEventSent = true;
            GlobalPosition gp = transform.GlobalPosition();
            ModularBaseLibrary.Graph.DestroyedChannel.Raise(new BaseDestroyedEvent(
                BaseId, DisplayName, geography, tier,
                ((IBaseRuntimeEntry)this).Side,
                tierCfg != null ? tierCfg.StrategicValue : 350,
                gp.x, gp.y, gp.z));
        }
        enabled = false;
    }

    private IEnumerator RollCookoff(List<Vector3> points)
    {
        for (int i = 0; i < points.Count; i++)
        {
            if (fire != null) fire.Ball(points[i], Mathf.Max(FinalBallFirst - i * FinalBallStep, 1.0f));
            if (i + 1 < points.Count) yield return WaitFinalBallGap;
        }
    }

    private void ReconstructModuleView(View view, BaseModuleState module)
    {
        view.Gone = false;
        view.DebrisBucket = 0;
        view.Stage = 0;
        if (view.Smoke != null) { Destroy(view.Smoke); view.Smoke = null; }
        if (view.Fire != null) { Destroy(view.Fire); view.Fire = null; }

        if (view.Part != null) view.Part.hitPoints = module.Hp;
        if (health != null) health.Restore(module.Index, module.Hp);

        if (view.RuinRoot != null) view.RuinRoot.SetActive(false);
        if (view.IntactRoot != null) view.IntactRoot.SetActive(true);
        SetPartCombatActive(view, active: true);

        float frac = module.Fraction01;
        view.Last = frac;
        ApplyLook(view, frac);

        ModularBaseLibrary.Graph.ModuleStateChangedChannel.Raise(new BaseModuleStateChangedEvent(
            BaseId, module.Index, module.Role, broken: false, reconstructed: true, module.StructuralCap01));
    }

    private void SpawnDebris(View view, int count)
    {
        if (view.Part == null || chunks >= MaxChunks || count <= 0) return;
        Material mat = ModularBaseLibrary.DebrisMaterial();
        Vector3 centreWorld = view.Part.transform.TransformPoint(view.Slot.Center);
        for (int i = 0; i < count && chunks < MaxChunks; i++)
        {
            Vector3 jitter = new Vector3(Random.Range(-2.5f, 2.5f), Random.Range(0.5f, 3.0f), Random.Range(-2.5f, 2.5f));
            Vector3 at = centreWorld + jitter;
            Vector3 away = at - transform.position;
            away.y = 0f;
            Vector3 velocity = (away.sqrMagnitude > 1f ? away.normalized : Vector3.forward) * Random.Range(3f, 8f) +
                               Vector3.up * Random.Range(2f, 7f);
            float sz = Random.Range(0.8f, 2.1f);
            Mesh chunkMesh = SeaArt.ToMesh(
                SeaMesh.Box(Vector3.zero, new Vector3(sz, sz * 0.7f, sz * 0.9f), Vector2.zero),
                "BoscaliSummer.ModularBase.Chunk");
            SeaChunk.Spawn(at, Random.rotation, chunkMesh, mat, velocity, Mathf.Clamp(sz * sz * 180f, 80f, 2500f));
            chunks++;
        }
    }

    private void ApplyLook(View view, float fraction)
    {
        if (view.IntactRenderers != null && view.IntactRenderers.Length > 0)
        {
            block = block ?? new MaterialPropertyBlock();
            Color tint = Color.Lerp(Color.white, Soot, (1f - fraction) * 0.75f);
            for (int i = 0; i < view.IntactRenderers.Length; i++)
            {
                Renderer r = view.IntactRenderers[i];
                if (r == null) continue;
                r.GetPropertyBlock(block);
                block.SetColor(ShaderIds.BaseColor, tint);
                r.SetPropertyBlock(block);
            }
        }
        if (fire == null || view.Part == null) return;
        if (fraction >= 0.72f && view.Stage > 0)
        {
            if (view.Smoke != null) { Destroy(view.Smoke); view.Smoke = null; }
            if (view.Fire != null) { Destroy(view.Fire); view.Fire = null; }
            view.Stage = 0;
            return;
        }
        if (view.Stage < 1 && fraction < 0.72f)
        {
            view.Stage = 1;
            view.Smoke = fire.Attach(view.Part.transform, view.Slot.Center, 2.2f, false, view.Part);
        }
        if (view.Stage < 2 && fraction < 0.45f)
        {
            view.Stage = 2;
            view.Fire = fire.Attach(view.Part.transform, view.Slot.Center, 2.5f, true, view.Part);
        }
    }

    private void Burst(View view, Vector3 at)
    {
        if (view.Smoke != null) { Destroy(view.Smoke); view.Smoke = null; }
        if (view.Fire != null) { Destroy(view.Fire); view.Fire = null; }
        if (fire != null && view.Part != null)
            fire.Attach(view.Part.transform, view.Part.transform.InverseTransformPoint(at), 1.8f, true, view.Part);
    }

    private void SwapToRuinVisual(View view)
    {
        if (view.IntactRoot != null) view.IntactRoot.SetActive(false);
        if (view.RuinRoot != null) view.RuinRoot.SetActive(true);
    }

    private View Find(int index) => index >= 0 && index < views.Length ? views[index] : null;

    private List<T>[] BucketByTag<T>(Dictionary<int, int> tagToSlot, int slotCount) where T : Component
    {
        T[] found = GetComponentsInChildren<T>(true);
        if (found == null || found.Length == 0) return null;
        List<T>[] buckets = null;
        for (int i = 0; i < found.Length; i++)
        {
            T item = found[i];
            if (item == null) continue;
            SeaPointTag tag = item.GetComponentInParent<SeaPointTag>(true);
            if (tag == null || !tagToSlot.TryGetValue(tag.GetInstanceID(), out int idx)) continue;
            if (buckets == null) buckets = new List<T>[slotCount];
            if (buckets[idx] == null) buckets[idx] = new List<T>(2);
            buckets[idx].Add(item);
        }
        return buckets;
    }

    private static void SetPartCombatActive(View view, bool active)
    {
        for (int i = 0; i < view.Colliders.Length; i++)
            if (view.Colliders[i] != null) view.Colliders[i].enabled = active;
        for (int i = 0; i < view.Turrets.Length; i++)
            if (view.Turrets[i] != null) view.Turrets[i].disabled = !active;
        for (int i = 0; i < view.Weapons.Length; i++)
            if (view.Weapons[i] != null) view.Weapons[i].Safety = !active;
        for (int i = 0; i < view.Radars.Length; i++)
            if (view.Radars[i] != null) view.Radars[i].enabled = active;
        for (int i = 0; i < view.Detectors.Length; i++)
            if (view.Detectors[i] != null) view.Detectors[i].enabled = active;
    }

    private static void SilenceAll(Transform under)
    {
        foreach (Turret turret in under.GetComponentsInChildren<Turret>(true)) turret.disabled = true;
        foreach (Weapon weapon in under.GetComponentsInChildren<Weapon>(true)) weapon.Safety = true;
    }
}
