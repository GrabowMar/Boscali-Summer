using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Ai.Chatter;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// The kaiju's mind on the host: marches on the nearest hostile airbase, picks targets, fires the mouth beam, launches
/// spikes, claws aircraft, exposes the heart and dies.
/// </summary>
internal sealed class KaijuBrain
{
    private const float RiseDepth = 700f, RiseSpeed = 55f, GoalRadius = 800f, AssaultRadius = 1500f, SinkAfter = 90f, SinkSeconds = 40f;
    private static readonly Collider[] Overlap = new Collider[256];
    private static readonly RaycastHit[] Hits = new RaycastHit[64];
    private static readonly List<Aircraft> ScratchAircraft = new List<Aircraft>(32);
    private static readonly List<int> ScratchSacs = new List<int>(8);
    private static readonly List<uint> ScratchSpikeIds = new List<uint>(16);
    private static readonly HashSet<IDamageable> ScratchSeen = new HashSet<IDamageable>();
    private static readonly List<UnitPart> ScratchParts = new List<UnitPart>(16);

    private static MissileDefinition spikeMissile;
    private static bool spikeLooked;

    public readonly KaijuBody Body;
    public bool Finished { get; private set; }

    private readonly KaijuRules rules;
    private readonly KaijuConfig settings;
    private readonly FactionHQ hq;
    private readonly byte gen;
    private readonly Queue<(float time, Vector3 global)> trail = new Queue<(float, Vector3)>();
    private readonly HashSet<Airbase> clearedAirbases = new HashSet<Airbase>();
    private Airbase goalAirbase;
    private Vector3 goal;
    private float ground, nextGround, nextThink, actionEnd, nextBeamTick, nextReveal, deathAt = -1f;
    private bool fired, heartOpen, enraged, throatSeen = true;
    private int lastBroken;
    private Aircraft target;
    private Unit groundTarget;
    private Unit trackedUnit;
    private Vector3 beamDir;

    public KaijuBrain(byte gen, Vector3 at, float yaw, FactionHQ hq, KaijuConfig settings)
    {
        this.gen = gen;
        this.hq = hq;
        this.settings = settings;
        rules = new KaijuRules(Time.time);
        ground = Ground(at);
        Body = KaijuBody.Create(gen, new GlobalPosition(at.x, ground - RiseDepth, at.z), yaw);
        if (Body == null) return;
        Body.IsServerOwned = true;
        Body.OnStomp = foot => Burn(foot, 180f, 200f, Dealer(Weakspot.Knee));
        PickNextAirbase(at);
        for (int i = 0; i < KaijuRig.Spots.Length; i++)
            if (i != KaijuRig.HeartIndex) SpawnNode(i);
        Announce("WARNING: KAIJU EMERGING. HIT THE GLOWING WEAK SPOTS.");
        RadioCall("wake");
    }

    internal static void ReleaseCaches()
    {
        spikeLooked = false;
        spikeMissile = null;
    }

    public void Tick(float dt)
    {
        if (Body == null)
        {
            Finished = true;
            return;
        }
        float now = Time.time;
        if (deathAt >= 0f)
        {
            Sink(now, dt);
            return;
        }
        KaijuDamage d = Damage();
        if (!enraged && d.Raging)
        {
            enraged = true;
            Body.SetEnraged(true);
            Announce("KAIJU ENRAGED!");
            RadioCall("rage");
            if (Body.Action == KaijuAction.Walk || Body.Action == KaijuAction.Idle)
                Start(KaijuAction.Roar, now, d);
        }
        if (!heartOpen && d.HeartExposed)
        {
            heartOpen = true;
            SpawnNode(KaijuRig.HeartIndex);
            Announce("KAIJU HEART EXPOSED (12/12). HIT THE CHEST.");
            RadioCall("heart");
        }
        if (heartOpen && Body.Dead(KaijuRig.HeartIndex))
        {
            Die(now, d);
            return;
        }
        if (d.Broken > lastBroken)
        {
            if (throatSeen && !d.Throat)
            {
                Announce("KAIJU THROAT DESTROYED (" + System.Math.Min(d.Broken, KaijuRules.HeartGuard) + "/" + KaijuRules.HeartGuard + "). THE BEAM IS DOWN.");
                RadioCall("throat");
            }
            else if (!d.HeartExposed)
            {
                Announce("KAIJU WEAKSPOT DESTROYED (" + System.Math.Min(d.Broken, KaijuRules.HeartGuard) + "/" + KaijuRules.HeartGuard + ").");
            }
            if (Body.Action == KaijuAction.Walk || Body.Action == KaijuAction.Idle) Start(KaijuAction.Flinch, now, d);
        }
        lastBroken = d.Broken;
        throatSeen = d.Throat;

        if (now >= nextReveal)
        {
            nextReveal = now + 4f;
            Reveal();
        }
        target = Nearest(Body.Chest, out KaijuSense sense);
        groundTarget = AtGoal() ? NearestHostileStructure(AssaultRadius) : null;
        if (AtGoal() && groundTarget == null)
        {
            if (goalAirbase != null) clearedAirbases.Add(goalAirbase);
            PickNextAirbase(Body.Position.AsVector3());
            groundTarget = AtGoal() ? NearestHostileStructure(AssaultRadius) : null;
        }

        Unit activeAim = target != null ? target : groundTarget;
        Track(now, activeAim);
        Body.HasAim = activeAim != null || Body.Action == KaijuAction.LaserFire;
        if (activeAim != null && Body.Action != KaijuAction.LaserFire)
            Body.Aim = activeAim.transform.position.ToGlobalPosition();

        switch (Body.Action)
        {
            case KaijuAction.Rise:
                if (Body.Position.AsVector3().y >= ground - 5f) Start(KaijuAction.Roar, now, d);
                break;
            case KaijuAction.Walk:
            case KaijuAction.Idle:
                if (now < nextThink) break;
                nextThink = now + 0.3f;
                KaijuSense chooseSense = sense;
                if (target == null && groundTarget != null)
                {
                    Vector3 gPos = groundTarget.transform.position;
                    Vector3 local = Body.transform.InverseTransformDirection(gPos - Body.Chest);
                    chooseSense = new KaijuSense
                    {
                        Distance = Vector3.Distance(gPos, Body.Chest),
                        Bearing = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg,
                    };
                }
                KaijuAction next = rules.Choose(now, chooseSense, d);
                if (next == KaijuAction.Walk && AtGoal() && groundTarget == null) next = KaijuAction.Idle;
                if (next != Body.Action) Start(next, now, d);
                break;
            case KaijuAction.LaserFire:
                Beam(now, dt, d, activeAim);
                if (now >= actionEnd || !d.Throat) Start(KaijuAction.Walk, now, d);
                break;
            default:
                if (Body.Action == KaijuAction.LaserCharge && !d.Throat)
                {
                    Start(KaijuAction.Walk, now, d);
                    break;
                }
                float clip = (now - Body.ActionStart) * KaijuRig.Playback(Body.Action);
                if (Body.Action == KaijuAction.Spike && !fired && clip >= KaijuRig.SpikeRelease)
                {
                    fired = true;
                    LaunchSpikes(d);
                }
                if ((Body.Action == KaijuAction.SwipeL || Body.Action == KaijuAction.SwipeR) &&
                    clip >= KaijuRig.SwipeHitStart && clip <= KaijuRig.SwipeHitEnd)
                    Swipe(Body.Action == KaijuAction.SwipeL ? -1 : 1);
                if (now >= actionEnd)
                    Start(Body.Action == KaijuAction.LaserCharge && d.Throat ? KaijuAction.LaserFire : KaijuAction.Walk, now, d);
                break;
        }
        Move(now, dt, d, sense);
    }

    public void Despawn()
    {
        if (Body == null) return;
        Body.SuppressPopVfx = true;
        Body.ClearHeartHide();
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner == null) return;
        foreach (Building node in Body.Nodes)
            if (node != null) spawner.ServerObjectManager.Destroy(node.gameObject);
    }

    public void Force(KaijuAction action) => Start(action, Time.time, Damage());

    private void Start(KaijuAction action, float now, KaijuDamage d)
    {
        Body.Action = action;
        Body.ActionStart = now;
        float length = KaijuRig.Duration(action);
        actionEnd = length > 0f ? now + length : float.MaxValue;
        fired = false;
        rules.Commit(action, now, d);
        if (action == KaijuAction.LaserCharge)
        {
            RadioCall("laser");
            Announce("KAIJU CHARGING ITS BEAM. BREAK LINE OF SIGHT!");
        }
        if (action == KaijuAction.LaserFire)
        {
            beamDir = ClampBeamDir((Body.Aim.ToLocalPosition() - Body.Mouth).normalized);
            nextBeamTick = now;
        }
    }

    private Vector3 ClampBeamDir(Vector3 dir)
    {
        if (dir.sqrMagnitude < 1e-4f) return Body.transform.forward;
        Vector3 localDir = Body.transform.InverseTransformDirection(dir.normalized);
        float yawDeg = Mathf.Clamp(Mathf.Atan2(localDir.x, localDir.z) * Mathf.Rad2Deg, -70f, 70f);
        float horiz = new Vector2(localDir.x, localDir.z).magnitude;
        float pitchDeg = Mathf.Clamp(Mathf.Atan2(localDir.y, horiz) * Mathf.Rad2Deg, -45f, 60f);
        float pRad = pitchDeg * Mathf.Deg2Rad, yRad = yawDeg * Mathf.Deg2Rad;
        var clamped = new Vector3(Mathf.Sin(yRad) * Mathf.Cos(pRad), Mathf.Sin(pRad), Mathf.Cos(yRad) * Mathf.Cos(pRad));
        return Body.transform.TransformDirection(clamped).normalized;
    }

    private void Move(float now, float dt, KaijuDamage d, KaijuSense sense)
    {
        Vector3 pos = Body.Position.AsVector3();
        if (now >= nextGround)
        {
            nextGround = now + 0.5f;
            ground = Ground(pos);
        }
        bool walking = Body.Action == KaijuAction.Walk, rising = Body.Action == KaijuAction.Rise;
        Vector3 toward = target != null && sense.Distance <= KaijuRules.LaserRange
            ? target.transform.position.ToGlobalPosition().AsVector3()
            : groundTarget != null ? groundTarget.transform.position.ToGlobalPosition().AsVector3() : goal;
        Vector3 flat = toward - pos;
        flat.y = 0f;
        if (flat.sqrMagnitude > 1f)
        {
            float rate = KaijuRules.TurnRate * (walking || rising ? 1f : Body.Action == KaijuAction.LaserFire ? 0.5f : 0.25f);
            Body.Yaw = Mathf.MoveTowardsAngle(Body.Yaw, Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg, rate * dt);
        }
        float speed = walking ? KaijuRules.Speed(d) : rising ? 12f : 0f;
        if (walking && groundTarget != null && target == null && flat.magnitude < KaijuRules.ClawReach * 0.65f) speed = 0f;
        Body.WalkPlayback = rising ? 0.6f : KaijuRules.Speed(d) / KaijuRules.WalkSpeed;
        pos += Quaternion.Euler(0f, Body.Yaw, 0f) * Vector3.forward * (speed * dt);
        pos.y = Mathf.MoveTowards(pos.y, ground, (rising ? RiseSpeed : 25f) * dt);
        Body.Position = new GlobalPosition(pos);
    }

    private bool AtGoal()
    {
        Vector3 flat = goal - Body.Position.AsVector3();
        flat.y = 0f;
        return flat.magnitude < GoalRadius;
    }

    private KaijuDamage Damage()
    {
        var d = new KaijuDamage { Total = KaijuRig.Spots.Length - 1, Broken = Body.Broken };
        for (int i = 0; i < KaijuRig.Spots.Length; i++)
        {
            if (!Body.Alive(i)) continue;
            KaijuRig.Spot s = KaijuRig.Spots[i];
            switch (s.Kind)
            {
                case Weakspot.Throat: d.Throat = true; break;
                case Weakspot.Eye: d.Eyes++; break;
                case Weakspot.Sac: d.Sacs++; break;
                case Weakspot.Wrist:
                    if (s.Side < 0) d.WristL = true;
                    else d.WristR = true;
                    break;
                case Weakspot.Knee: d.Knees++; break;
            }
        }
        return d;
    }

    private void SpawnNode(int i)
    {
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        KaijuRig.Spot spot = KaijuRig.Spots[i];
        if (spawner == null) return;

        GlobalPosition at = Body.SpotWorld(i).ToGlobalPosition();
        GameObject go = UnityEngine.Object.Instantiate(KaijuAssets.Node);
        // Spawn far above terrain during OnStartServer so Building.CheckBuildingsBelow never binds to buildings below;
        // KaijuBody then pins the node to its spot (Body.Attach below, ScanNodes on clients).
        go.transform.SetPositionAndRotation(at.ToLocalPosition() + Vector3.up * 5000f, Quaternion.identity);
        Building node = go.GetComponent<Building>();
        node.NetworkHQ = hq;
        node.NetworkUniqueName = KaijuBody.NodePrefix + gen + ":" + i;
        node.unitName = "KAIJU " + spot.Name;
        spawner.ServerObjectManager.Spawn(go.GetComponent<Mirage.NetworkIdentity>());

        float k = settings.Toughness.Value * (spot.Kind == Weakspot.Heart ? 3f : 1f);
        go.GetComponentsInChildren(true, ScratchParts);
        for (int p = 0; p < ScratchParts.Count; p++)
        {
            ArmorProperties armor = ScratchParts[p].GetArmorProperties();
            if (armor == null) continue;
            armor.pierceTolerance *= k;
            armor.blastTolerance *= k;
            armor.fireTolerance *= k;
        }
        ScratchParts.Clear();
        Body.Attach(i, node);
    }

    private Aircraft Nearest(Vector3 chest, out KaijuSense sense)
    {
        sense = new KaijuSense { Distance = float.PositiveInfinity };
        Aircraft best = null;
        float bestScore = float.PositiveInfinity;
        foreach (Aircraft a in UnitRegistry.allAircraft)
        {
            if (a == null || a.disabled) continue;
            float distance = Vector3.Distance(a.transform.position, chest);
            float score = a.radarAlt < 20f ? distance * 3f : distance;
            if (score >= bestScore) continue;
            bestScore = score;
            best = a;
            sense.Distance = distance;
        }
        if (best != null)
        {
            Vector3 local = Body.transform.InverseTransformDirection(best.transform.position - chest);
            sense.Bearing = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
        }
        return best;
    }

    private Unit NearestHostileStructure(float maxDist)
    {
        Vector3 origin = Body.Chest;
        Unit best = null;
        float bestSqr = maxDist * maxDist;
        if (goalAirbase != null && goalAirbase.buildings != null)
        {
            for (int i = 0; i < goalAirbase.buildings.Count; i++)
            {
                Building b = goalAirbase.buildings[i];
                if (b == null || b.disabled || b.NetworkHQ == hq || Body.IsKaiju(b)) continue;
                float sqr = (b.transform.position - origin).sqrMagnitude;
                if (sqr < bestSqr) { bestSqr = sqr; best = b; }
            }
        }
        if (best != null) return best;
        int n = Physics.OverlapSphereNonAlloc(origin, maxDist, Overlap, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            Collider c = Overlap[i];
            if (c == null || Body.Owns(c)) continue;
            IDamageable dmg = c.GetComponentInParent<IDamageable>();
            Unit u = dmg != null ? dmg.GetUnit() : null;
            if (u == null || u.disabled || u.NetworkHQ == hq || Body.IsKaiju(u)) continue;
            float sqr = (u.transform.position - origin).sqrMagnitude;
            if (sqr < bestSqr) { bestSqr = sqr; best = u; }
        }
        Array.Clear(Overlap, 0, n);
        return best;
    }

    private void Track(float now, Unit current)
    {
        if (current != trackedUnit)
        {
            trackedUnit = current;
            trail.Clear();
        }
        if (current == null) return;
        trail.Enqueue((now, current.transform.position.ToGlobalPosition().AsVector3()));
        while (trail.Count > 0 && trail.Peek().time < now - 3f) trail.Dequeue();
    }

    private void Beam(float now, float dt, KaijuDamage d, Unit aimUnit)
    {
        Vector3 mouth = Body.Mouth;
        float lagged = now - KaijuRules.LaserLag(d);
        Vector3? aim = null;
        foreach ((float time, Vector3 global) in trail)
            if (time >= lagged) { aim = new GlobalPosition(global).ToLocalPosition(); break; }
        if (!aim.HasValue && aimUnit != null && !aimUnit.disabled)
            aim = aimUnit.transform.position;
        if (aim.HasValue)
        {
            Vector3 desired = ClampBeamDir((aim.Value - mouth).normalized);
            beamDir = ClampBeamDir(Vector3.RotateTowards(beamDir, desired, KaijuRules.LaserSweepRate * Mathf.Deg2Rad * dt, 0f));
        }
        else
        {
            beamDir = ClampBeamDir(beamDir);
        }
        Body.Aim = (mouth + beamDir * KaijuRules.LaserRange).ToGlobalPosition();
        if (now < nextBeamTick) return;
        nextBeamTick = now + 0.1f;

        PersistentID dealer = Dealer(Weakspot.Throat);
        int n = Physics.SphereCastNonAlloc(mouth, 35f, beamDir, Hits, KaijuRules.LaserRange, ~0, QueryTriggerInteraction.Ignore);
        int best = -1;
        for (int i = 0; i < n; i++)
            if (Hits[i].collider != null && !Body.Owns(Hits[i].collider) && Hits[i].distance > 0f &&
                (best < 0 || Hits[i].distance < Hits[best].distance)) best = i;
        if (best < 0) return;
        IDamageable hitTarget = Hits[best].collider.GetComponentInParent<IDamageable>();
        Unit unit = hitTarget != null ? hitTarget.GetUnit() : null;
        if (unit is Aircraft && !unit.disabled)
        {
            foreach (UnitPart part in AircraftParts.Find<UnitPart>(unit, false))
                if (part != null) part.TakeDamage(0f, 0f, 1f, 0f, 20f, dealer);
        }
        else Burn(Hits[best].point, 90f, 30f, dealer);
    }

    private void LaunchSpikes(KaijuDamage d)
    {
        MissileDefinition def = SpikeMissile();
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (def == null || spawner == null) return;
        Vector3 chest = Body.Chest;
        ScratchAircraft.Clear();
        foreach (Aircraft a in UnitRegistry.allAircraft)
            if (a != null && !a.disabled && a.radarAlt >= 20f && Vector3.Distance(a.transform.position, chest) <= KaijuRules.SpikeRange)
                ScratchAircraft.Add(a);
        ScratchAircraft.Sort((a, b) => Vector3.Distance(a.transform.position, chest).CompareTo(Vector3.Distance(b.transform.position, chest)));
        if (ScratchAircraft.Count > 3) ScratchAircraft.RemoveRange(3, ScratchAircraft.Count - 3);
        ScratchSacs.Clear();
        for (int i = 0; i < KaijuRig.Spots.Length; i++)
            if (KaijuRig.Spots[i].Kind == Weakspot.Sac && Body.Alive(i)) ScratchSacs.Add(i);
        if (ScratchAircraft.Count == 0 || ScratchSacs.Count == 0)
        {
            ScratchAircraft.Clear();
            ScratchSacs.Clear();
            return;
        }

        if (hq != null)
            for (int i = 0; i < ScratchAircraft.Count; i++) hq.RpcUpdateTrackingInfo(ScratchAircraft[i].persistentID);
        ScratchSpikeIds.Clear();
        int count = KaijuRules.SpikesPerVolley(d);
        for (int i = 0; i < count; i++)
        {
            Building sac = Body.Nodes[ScratchSacs[i % ScratchSacs.Count]];
            Aircraft aim = ScratchAircraft[i % ScratchAircraft.Count];
            Vector3 from = sac.transform.position + Body.transform.up * 160f + UnityEngine.Random.insideUnitSphere * 40f;
            Vector3 dir = (Vector3.up * 1.5f + (aim.transform.position - from).normalized).normalized;
            Missile missile = spawner.SpawnMissile(def, from, Quaternion.LookRotation(dir), dir * 140f, aim, sac);
            if (missile == null) continue;
            KaijuBody.Restyle(missile);
            ScratchSpikeIds.Add(missile.persistentID.Id);
        }
        if (ScratchSpikeIds.Count > 0) KaijuNet.SendSpikes(ScratchSpikeIds);
        ScratchAircraft.Clear();
        ScratchSacs.Clear();
        ScratchSpikeIds.Clear();
    }

    private void Swipe(int side)
    {
        string s = side < 0 ? "_L" : "_R";
        Vector3 elbow = Body.Bone("Elbow" + s).position, wrist = Body.Bone("Wrist" + s).position, claw = Body.Bone("MiddleFinger4" + s).position;
        PersistentID dealer = Dealer(Weakspot.Wrist);
        ScratchAircraft.Clear();
        for (int i = 0; i < UnitRegistry.allAircraft.Count; i++) ScratchAircraft.Add(UnitRegistry.allAircraft[i]);
        for (int i = 0; i < ScratchAircraft.Count; i++)
        {
            Aircraft a = ScratchAircraft[i];
            if (a == null || a.disabled) continue;
            Vector3 p = a.transform.position;
            if (Mathf.Min(Segment(p, elbow, wrist), Segment(p, wrist, claw)) > 160f) continue;
            foreach (UnitPart part in AircraftParts.Find<UnitPart>(a, false))
                if (part != null) part.TakeDamage(0f, 0f, 1f, 0f, 400f, dealer);
        }
        ScratchAircraft.Clear();
        Burn(claw, 180f, 250f, dealer);
    }

    private void Burn(Vector3 at, float radius, float impact, PersistentID dealer)
    {
        int n = Physics.OverlapSphereNonAlloc(at, radius, Overlap, ~0, QueryTriggerInteraction.Ignore);
        ScratchSeen.Clear();
        for (int i = 0; i < n; i++)
        {
            if (Body.Owns(Overlap[i])) continue;
            IDamageable damageable = Overlap[i].GetComponentInParent<IDamageable>();
            Unit unit = damageable != null ? damageable.GetUnit() : null;
            if (unit == null || unit.disabled || Body.IsKaiju(unit) || !ScratchSeen.Add(damageable)) continue;
            damageable.TakeDamage(0f, 0f, 1f, 0f, impact, dealer);
        }
        ScratchSeen.Clear();
        Array.Clear(Overlap, 0, n);
    }

    private void Reveal()
    {
        foreach (FactionHQ other in FactionRegistry.GetAllHQs())
        {
            if (other == null || other == hq) continue;
            foreach (Building node in Body.Nodes)
                if (node != null && !node.disabled) other.RpcUpdateTrackingInfo(node.persistentID);
        }
    }

    private void Die(float now, KaijuDamage d)
    {
        Start(KaijuAction.Death, now, d);
        deathAt = now;
        Body.HasAim = false;
        Body.ClearHeartHide();
        Despawn();
        Announce("KAIJU DOWN.");
        RadioCall("death");
        try { settings.Defeated?.Invoke(); } catch (Exception e) { PatchGuard.Report("Kaiju.Defeated", e); }
    }

    private void Sink(float now, float dt)
    {
        float t = now - deathAt;
        if (t < SinkAfter) return;
        Vector3 pos = Body.Position.AsVector3();
        pos.y -= 30f * dt;
        Body.Position = new GlobalPosition(pos);
        if (t > SinkAfter + SinkSeconds) Finished = true;
    }

    private PersistentID Dealer(Weakspot kind)
    {
        PersistentID any = default;
        for (int i = 0; i < KaijuRig.Spots.Length; i++)
        {
            if (!Body.Alive(i)) continue;
            if (KaijuRig.Spots[i].Kind == kind) return Body.Nodes[i].persistentID;
            if (any.Id == 0) any = Body.Nodes[i].persistentID;
        }
        return any;
    }

    private static float Segment(Vector3 p, Vector3 a, Vector3 b)
    {
        Vector3 ab = b - a;
        float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-4f));
        return Vector3.Distance(p, a + ab * t);
    }

    private static float Ground(Vector3 global)
    {
        Vector3 top = new GlobalPosition(global.x, 8000f, global.z).ToLocalPosition();
        int n = Physics.RaycastNonAlloc(top, Vector3.down, Hits, 12000f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore);
        float floor = Datum.LocalSeaY - 220f;
        float y = floor;
        for (int i = 0; i < n; i++)
            if (Hits[i].collider != null && GameAssets.i != null && Hits[i].collider.sharedMaterial == GameAssets.i.terrainMaterial)
                y = Mathf.Max(y, Hits[i].point.ToGlobalPosition().AsVector3().y);
        return Mathf.Max(y, floor);
    }

    private void PickNextAirbase(Vector3 fromGlobal)
    {
        Airbase bestBase = null;
        Vector3 bestPos = fromGlobal;
        float bestDistance = float.PositiveInfinity;
        for (int pass = 0; pass < 2 && bestBase == null; pass++)
        {
            if (pass == 1) clearedAirbases.Clear();
            foreach (Airbase airbase in FactionRegistry.airbaseLookup.Values)
            {
                if (airbase == null || airbase.center == null || clearedAirbases.Contains(airbase)) continue;
                bool hostile = airbase.CurrentHQ != hq || HasHostileBuilding(airbase);
                if (!hostile) continue;
                Vector3 p = airbase.center.position.ToGlobalPosition().AsVector3();
                float distance = (p - fromGlobal).sqrMagnitude;
                if (distance >= bestDistance) continue;
                bestDistance = distance;
                bestBase = airbase;
                bestPos = p;
            }
        }
        goalAirbase = bestBase;
        goal = bestPos;
    }

    private bool HasHostileBuilding(Airbase airbase)
    {
        if (airbase == null || airbase.buildings == null) return false;
        for (int i = 0; i < airbase.buildings.Count; i++)
        {
            Building b = airbase.buildings[i];
            if (b != null && !b.disabled && b.NetworkHQ != hq && !Body.IsKaiju(b)) return true;
        }
        return false;
    }

    private static MissileDefinition SpikeMissile()
    {
        if (spikeLooked) return spikeMissile;
        spikeLooked = true;
        foreach (MissileDefinition def in Encyclopedia.i.missiles)
        {
            if (def == null || def.unitPrefab == null || def.unitPrefab.GetComponentInChildren<IRSeeker>(true) == null) continue;
            bool aam = def.jsonKey != null && def.jsonKey.Contains("AAM", StringComparison.OrdinalIgnoreCase);
            if (spikeMissile == null || aam && spikeMissile.jsonKey.IndexOf("AAM", StringComparison.OrdinalIgnoreCase) < 0) spikeMissile = def;
        }
        Debug.Log("[Kaiju] spike missile: " + (spikeMissile != null ? spikeMissile.jsonKey : "none"));
        return spikeMissile;
    }

    private static void Announce(string text)
    {
        if (NetworkSceneSingleton<MessageManager>.i != null) NetworkSceneSingleton<MessageManager>.i.RpcAllHQMessage(text);
    }

    /// <summary>The radio call for a moment of the fight; the host's brain and a joined game's copy both raise them.</summary>
    internal static void RadioCall(string key)
    {
        if (!ChatterBus.Active) return;
        string text = key switch
        {
            "wake" => "SEISMIC CONTACT! MASSIVE BIOLOGICAL EMERGING. TARGET THE GLOWING WEAK SPOTS!",
            "rage" => "IT'S GOING BERSERK! ATTACK FREQUENCY INCREASING!",
            "heart" => "CHEST ARMOR BREACHED! CORE EXPOSED. ALL UNITS ENGAGE THE CHEST!",
            "throat" => "THROAT SAC DESTROYED! THERMAL BEAM IS OFFLINE!",
            "laser" => "HIGH THERMAL SIGNATURE IN THE MOUTH. BREAK LINE OF SIGHT!",
            _ => "BIOLOGICAL NEUTRALIZED! TITAN GOING DOWN!",
        };
        ChatterSpeaker awacs = ChatterBus.Station(ChatterNet.Awacs, ChatterStations.Awacs);
        if (awacs != null) ChatterBus.Say(awacs, "spook:kaiju:" + key, text, ChatterPriority.Tactical);
    }
}
