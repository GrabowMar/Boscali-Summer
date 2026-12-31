using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// The kaiju as seen and hit, on host and clients: hull colliders, the lockable zones pinned to its bones, the plates that fall off
/// with them, and the bones and effects that follow its state.
/// </summary>
[DefaultExecutionOrder(200)]
internal sealed class KaijuBody : MonoBehaviour
{
    public const string NodePrefix = "KAIJU#";
    public const float Depth = 175f;   // under the ground it is this far down
    private static readonly HashSet<uint> NodeIds = new HashSet<uint>();
    private static KaijuBody current;

    public byte Gen;
    public GlobalPosition Position;     // on the ground under the hips
    public float Lift, Yaw, Speed, Heat = KaijuBeast.RestHeat;
    public KaijuMove Move = KaijuMove.Rise;
    public KaijuStage Stage = KaijuStage.Active;
    public float StageStart;
    public int Combo, Held;   // Held: heat in the carcass between the jaws, 0 for none
    public ulong Waits;
    public uint Driver;
    public GlobalPosition Aim;
    public bool HasAim, Smooth, IsServerOwned;
    public Action<int, Vector3> OnStomp;

    public Building[] Nodes { get; } = new Building[KaijuBeast.Zones];
    public uint Broken { get; private set; }
    public KaijuMotion Motion { get; private set; }
    public KaijuFx Fx { get; private set; }
    public Vector3 ShownAim { get; private set; }
    public float StageTime => Time.time - StageStart;
    public Vector3 Mouth => mouth.position;
    public Vector3 Chest => bones["spine3"].position;

    private readonly Dictionary<string, Transform> bones = new Dictionary<string, Transform>(StringComparer.Ordinal);
    private readonly Vector3[] offsets = new Vector3[KaijuBeast.Zones];
    private readonly UnitPart[] parts = new UnitPart[KaijuBeast.Zones];
    private readonly List<Renderer>[] plates = new List<Renderer>[KaijuBeast.Zones];
    private readonly List<Renderer> underskin = new List<Renderer>();
    private readonly HashSet<Collider> own = new HashSet<Collider>();
    private Transform mouth;
    private Material skin;
    private string nodePrefix;
    private Vector3 shownPos;
    private float shownYaw, shownSpeed, shownLift, lastYaw, yawRate, flash, nextScan, nextTrack;
    private float shownHeat = KaijuBeast.RestHeat;
    private bool shown;

    public static Func<float> SpotScaleSetting;

    public static KaijuBody Create(byte gen, GlobalPosition at, float yaw)
    {
        GameObject prefab = KaijuAssets.Body;
        if (prefab == null || Datum.origin == null) return null;
        GameObject go = Instantiate(prefab, Datum.origin, false);
        go.name = "KAIJU";
        go.transform.SetPositionAndRotation(at.ToLocalPosition(), Quaternion.Euler(0f, yaw, 0f));
        var body = go.AddComponent<KaijuBody>();
        body.Init(gen, at, yaw);
        return body;
    }

    public Transform Point(string name) => bones[name];
    public bool Owns(Collider c) => c != null && own.Contains(c);
    public bool Alive(KaijuZone zone) => !KaijuBeast.Is(Broken, zone);
    public Vector3 ZoneWorld(int i) => bones[KaijuRig.Zones[i].Bone].TransformPoint(offsets[i]);
    public float Health(KaijuZone zone) => !Alive(zone) ? 0f : parts[(int)zone] != null ? Mathf.Clamp01(parts[(int)zone].hitPoints / 100f) : 1f;

    public static bool IsSelfHit(Unit target, PersistentID dealer) =>
        NodeIds.Count > 0 && target != null && NodeIds.Contains(dealer.Id) && NodeIds.Contains(target.persistentID.Id);
    internal static bool IsKaijuNode(Unit unit) => unit != null && NodeIds.Contains(unit.persistentID.Id);

    /// <summary>Share of a hit that gets through the crust at the present heat. 1 for anything that is not the kaiju.</summary>
    internal static float Taken(Unit unit)
    {
        if (NodeIds.Count == 0 || current == null || !IsKaijuNode(unit)) return 1f;
        int i = Array.IndexOf(current.Nodes, unit);
        return i < 0 ? 1f : KaijuBeast.Taken((KaijuZone)i, current.Heat, current.Broken);
    }

    private void Init(byte gen, GlobalPosition at, float yaw)
    {
        current = this;
        Gen = gen;
        nodePrefix = NodePrefix + gen + ":";
        Position = at;
        shownPos = at.AsVector3();
        Yaw = shownYaw = lastYaw = yaw;
        StageStart = Time.time;
        foreach (Transform t in GetComponentsInChildren<Transform>(true)) bones[t.name] = t;
        mouth = bones["mouth"];
        for (int i = 0; i < plates.Length; i++) plates[i] = new List<Renderer>();
        Transform[] order = null;
        foreach (SkinnedMeshRenderer r in GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            order = r.bones;
            if (skin == null && r.sharedMaterial != null) skin = new Material(r.sharedMaterial);
            if (skin != null) r.sharedMaterial = skin;
            string part = r.name.Length > 5 && r.name.EndsWith("_LOD0", StringComparison.Ordinal)
                ? r.name.Substring(0, r.name.Length - 5) : r.name;
            if (part == "Underskin")
            {
                r.enabled = false;
                underskin.Add(r);
            }
            for (int i = 0; i < KaijuRig.Zones.Length; i++)
                if (KaijuRig.Zones[i].Mesh == part) plates[i].Add(r);
        }
        for (int i = 0; i < offsets.Length; i++)
            offsets[i] = bones[KaijuRig.Zones[i].Bone].InverseTransformPoint(transform.TransformPoint(KaijuRig.Zones[i].At));

        foreach (KaijuRig.Hull h in KaijuRig.Hulls)
        {
            Transform a = bones[h.From], b = bones[h.To];
            var hull = new GameObject("Hull_" + h.From) { layer = PhysicsLayers.Statics };
            hull.transform.SetParent(a, false);
            hull.transform.SetPositionAndRotation((a.position + b.position) * 0.5f, Quaternion.FromToRotation(Vector3.up, b.position - a.position));
            var capsule = hull.AddComponent<CapsuleCollider>();
            capsule.radius = h.Radius;
            capsule.height = Vector3.Distance(a.position, b.position) + 2f * h.Radius;
            own.Add(capsule);
            if (h.Zone < 0) continue;
            var hide = hull.AddComponent<KaijuHide>();
            hide.Body = this;
            hide.Zone = h.Zone;
        }
        var rb = gameObject.AddComponent<Rigidbody>();
        rb.isKinematic = true;
        rb.useGravity = false;

        Motion = new KaijuMotion(this, order, KaijuAssets.Poses);
        Motion.Landed = (foot, down) =>
        {
            Fx.Step(down, shownSpeed);
            OnStomp?.Invoke(foot, down);
        };
        Fx = new KaijuFx(this);
    }

    internal UnitPart Part(int zone) => Alive((KaijuZone)zone) ? parts[zone] : null;

    public void Attach(int i, Building node)
    {
        if (node == null) return;
        Nodes[i] = node;
        NodeIds.Add(node.persistentID.Id);
        parts[i] = node.GetComponentInChildren<UnitPart>(true);
        float scale = SpotScaleSetting != null ? SpotScaleSetting() / 0.6f : 1f;
        foreach (Collider c in node.GetComponentsInChildren<Collider>(true))
        {
            if (c is SphereCollider sphere) sphere.radius = KaijuRig.Zones[i].Radius * scale;
            own.Add(c);
        }
        // The game does not sync unitName: each joined player's copy names its zone itself.
        node.unitName = "KAIJU " + KaijuRig.Zones[i].Name;
        if (UnitRegistry.TryGetPersistentUnit(node.persistentID, out PersistentUnit record)) record.unitName = node.unitName;
        node.transform.position = ZoneWorld(i);
        MapIcons();
    }

    public void Detach(int i)
    {
        if (!ReferenceEquals(Nodes[i], null)) NodeIds.Remove(Nodes[i].persistentID.Id);
        Nodes[i] = null;
        parts[i] = null;
    }

    /// <summary>Drops the plates of zones that broke since the last call; the lava under them shows.</summary>
    public void SetBroken(uint mask, bool quiet)
    {
        uint fresh = mask & ~Broken;
        if (fresh == 0) return;
        Broken |= mask;
        for (int i = 0; i < KaijuBeast.Zones; i++)
        {
            if ((fresh & (1u << i)) == 0) continue;
            foreach (Renderer r in plates[i]) r.enabled = false;
            if (Nodes[i] != null)
                foreach (Collider c in Nodes[i].GetComponentsInChildren<Collider>(true)) c.enabled = false;
            if (!quiet)
            {
                flash = 1f;
                Fx.Burst(ZoneWorld(i), i == (int)KaijuZone.Core ? 3f : 1.4f);
            }
        }
        foreach (Renderer r in underskin) r.enabled = true;
        MapIcons();
    }

    private void LateUpdate()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;
        if (Smooth && shown)
        {
            float k = 1f - Mathf.Exp(-dt * 5f);
            // Ten packets a second: run on at the known speed and pull the error in.
            shownPos += Quaternion.Euler(0f, shownYaw, 0f) * Vector3.forward * (shownSpeed * dt);
            shownPos = (Position.AsVector3() - shownPos).sqrMagnitude > 400f * 400f ? Position.AsVector3() : Vector3.Lerp(shownPos, Position.AsVector3(), k);
            shownYaw = Mathf.LerpAngle(shownYaw, Yaw, k);
            shownLift = Mathf.Lerp(shownLift, Lift, 1f - Mathf.Exp(-dt * 12f));
            if (Mathf.Abs(shownLift) < 1f && Lift == 0f) shownLift = 0f;
            ShownAim = Vector3.Lerp(ShownAim, Aim.AsVector3(), 1f - Mathf.Exp(-dt * 12f));
        }
        else
        {
            shownPos = Position.AsVector3();
            shownYaw = Yaw;
            shownLift = Lift;
            ShownAim = Aim.AsVector3();
        }
        shown = true;
        shownSpeed = Smooth ? Mathf.Lerp(shownSpeed, Speed, 1f - Mathf.Exp(-dt * 6f)) : Speed;
        shownHeat = Mathf.MoveTowards(shownHeat, Heat, dt * 40f);
        yawRate = Mathf.Lerp(yawRate, Mathf.DeltaAngle(lastYaw, shownYaw) / dt, 1f - Mathf.Exp(-dt * 6f));
        lastYaw = shownYaw;
        float keep = Lift;
        Lift = shownLift;
        Motion.Update(dt, shownPos, shownYaw, shownSpeed, yawRate);
        Lift = keep;

        flash = Mathf.MoveTowards(flash, 0f, dt * 1.5f);
        if (skin != null)
        {
            skin.SetFloat(HeatId, Mathf.Lerp(0.12f, 1.15f, shownHeat / 100f));
            skin.SetFloat(FlashId, flash);
        }
        PinNodes();
        Fx.Update(dt, shownHeat);
    }

    private static readonly int HeatId = Shader.PropertyToID("_Heat"), FlashId = Shader.PropertyToID("_Flash");

    private void PinNodes()
    {
        if (!IsServerOwned && Time.time >= nextScan)
        {
            nextScan = Time.time + 1f;
            ScanNodes();
        }
        for (int i = 0; i < Nodes.Length; i++)
            if (Nodes[i] != null && !Nodes[i].disabled) Nodes[i].transform.SetPositionAndRotation(ZoneWorld(i), transform.rotation);
        if (Time.time < nextTrack) return;
        nextTrack = Time.time + 1f;
        KeepTracked();
        MapIcons();
    }

    // Zones are buildings to the game, which believes that buildings stand still.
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
            if (!(units[u] is Building b) || b.disabled || b.UniqueName == null || !b.UniqueName.StartsWith(nodePrefix, StringComparison.Ordinal)) continue;
            if (int.TryParse(b.UniqueName.AsSpan(nodePrefix.Length), out int i) && i >= 0 && i < Nodes.Length && !ReferenceEquals(Nodes[i], b))
            {
                Detach(i);
                Attach(i, b);
            }
        }
    }

    // One icon on the map, on the core, not eleven.
    private void MapIcons()
    {
        if (Application.isBatchMode) return;
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null) return;
        for (int i = 0; i < Nodes.Length; i++)
        {
            Building n = Nodes[i];
            if (n == null) continue;
            bool has = map.iconLookup.TryGetValue(n, out UnitMapIcon icon) && icon != null;
            if (i == (int)KaijuZone.Core)
            {
                if (!has && !n.disabled) map.AddIcon(n.persistentID);
            }
            else if (has)
            {
                map.RemoveIcon(icon);
                icon.RemoveIcon();
            }
        }
    }

    private void OnDestroy()
    {
        for (int i = 0; i < Nodes.Length; i++) Detach(i);
        Fx?.Dispose();
        if (skin != null) Destroy(skin);
        if (ReferenceEquals(current, this)) current = null;
    }
}

/// <summary>A stretch of hull: hands a hit on it to the zone it covers.</summary>
internal sealed class KaijuHide : MonoBehaviour, IDamageable
{
    public KaijuBody Body;
    public int Zone;

    private UnitPart Part => Body != null ? Body.Part(Zone) : null;

    public void TakeDamage(float pierce, float blast, float affected, float fire, float impact, PersistentID dealer)
    {
        UnitPart part = Part;
        if (part != null) part.TakeDamage(pierce, blast, affected, fire, impact, dealer);
    }

    public void ApplyDamage(float pierce, float blast, float fire, float impact)
    {
        UnitPart part = Part;
        if (part != null) part.ApplyDamage(pierce, blast, fire, impact);
    }

    public void TakeShockwave(Vector3 origin, float overpressure, float blastPower) { }
    public void Break(Vector3 velocity, Vector3 relativePos) { }
    public ArmorProperties GetArmorProperties() => Part is UnitPart part && part != null ? part.GetArmorProperties() : null;
    public Unit GetUnit() => Part is UnitPart part && part != null ? part.GetUnit() : null;
    public float GetMass() => Part is UnitPart part && part != null ? part.GetMass() : 0f;
    public Transform GetTransform() => Part is UnitPart part && part != null ? part.GetTransform() : transform;
}
