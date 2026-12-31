using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Ai.Chatter;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// The kaiju on the host: follows the order of the player who drives it, or its own when nobody does, moves the body, deals the
/// damage and loses its zones.
/// </summary>
internal sealed class KaijuBrain
{
    private const float GoalRadius = 800f, AssaultRadius = 1500f, SinkAfter = 90f, Lease = 1.5f, Buffer = 0.6f, DigSpeed = 26f;
    private static readonly Collider[] Overlap = new Collider[256];
    private static readonly RaycastHit[] Hits = new RaycastHit[64];
    private static readonly HashSet<IDamageable> Seen = new HashSet<IDamageable>();
    private static readonly List<UnitPart> Parts = new List<UnitPart>(16);
    private static readonly List<Aircraft> Planes = new List<Aircraft>(32);
    private static readonly List<Missile> Missiles = new List<Missile>(32);

    public readonly KaijuBody Body;
    public readonly KaijuBeast Beast = new KaijuBeast();
    public bool Finished { get; private set; }
    /// <summary>Network id of the player who drives it, 0 for nobody.</summary>
    public uint Driver { get; private set; }

    private readonly KaijuConfig settings;
    private readonly FactionHQ home;
    private readonly byte gen;
    private readonly HashSet<Airbase> flattened = new HashSet<Airbase>();
    private FactionHQ hq;
    private KaijuOrder order;
    private KaijuMove wanted;
    private float wantedUntil, orderAt, nextThink, nextReveal, nextTick;
    private Airbase goalAirbase;
    private Vector3 goal, leapFrom, leapTo, lance;
    private Unit groundTarget, focus;
    private float speed, accel, turning, leapHeight, leapTime = 2f;
    private bool leaving;

    public KaijuBrain(byte gen, Vector3 at, float yaw, FactionHQ hq, KaijuConfig settings)
    {
        this.gen = gen;
        this.hq = home = hq;
        this.settings = settings;
        at.y = Ground(at);
        Body = KaijuBody.Create(gen, new GlobalPosition(at), yaw);
        if (Body == null) return;
        Body.IsServerOwned = true;
        Body.Lift = -KaijuBody.Depth;
        Body.OnStomp = (foot, down) => Burn(down, 22f, 200f);
        Body.Fx.ShellLanded = (where, thrown) => Burn(where, thrown ? 70f : 50f, thrown ? 250f : 130f);
        Beast.Force(KaijuMove.Rise);
        order.Yaw = yaw;
        PickNextAirbase(at);
        for (int i = 0; i < KaijuBeast.Zones; i++) SpawnNode(i);
        Announce("WARNING: KAIJU EMERGING. BREAK ITS PLATES, THEN HIT THE CORE.");
        RadioCall("wake");
    }

    private Vector3 Pos => Body.Position.AsVector3();
    private Vector3 Forward => Quaternion.Euler(0f, Body.Yaw, 0f) * Vector3.forward;
    private float Power => KaijuBeast.Power(Beast.Heat);
    private static Vector3 Local(Vector3 global) => new GlobalPosition(global).ToLocalPosition();
    private static Vector3 Global(Vector3 local) => local.ToGlobalPosition().AsVector3();

    /// <returns>Why this player cannot drive it, or null when they now do.</returns>
    public string Drive(uint player, FactionHQ side, KaijuOrder given)
    {
        if (Beast.Move == KaijuMove.Death || leaving) return "It is dead or gone.";
        if (player == 0 || side == null) return "Join a side first.";
        if (Driver != 0 && Driver != player) return "Another player already drives it.";
        if (Driver == 0)
        {
            Driver = player;
            wanted = KaijuMove.None;
            SetSide(side);
        }
        orderAt = Time.time;
        order = given;
        if (given.Move != KaijuMove.None)
        {
            wanted = given.Move;
            wantedUntil = Time.time + Buffer;
        }
        return null;
    }

    public void Release(uint player)
    {
        if (Driver == 0 || Driver != player) return;
        Driver = 0;
        wanted = KaijuMove.None;
        order.Hold = order.Gallop = false;
        SetSide(home);
        PickNextAirbase(Pos);
    }

    private void SetSide(FactionHQ side)
    {
        if (side == null || side == hq) return;
        hq = side;
        foreach (Building node in Body.Nodes)
            if (node != null && !node.disabled) node.NetworkHQ = side;
        nextReveal = 0f;
    }

    public void Tick(float dt)
    {
        if (Body == null)
        {
            Finished = true;
            return;
        }
        float now = Time.time;
        if (Beast.Move == KaijuMove.Death)
        {
            Beast.Tick(dt, false, false);
            if (Beast.StageTime > SinkAfter) Body.Lift -= 6f * dt;
            if (Body.Lift < -KaijuBody.Depth) Finished = true;
            Show();
            return;
        }
        if (Driver != 0 && now - orderAt > Lease) Release(Driver);
        CheckZones();
        if (Beast.Is(KaijuZone.Core))
        {
            Die();
            return;
        }
        if (now >= nextReveal)
        {
            nextReveal = now + 4f;
            Reveal();
        }
        if (Driver == 0) Think(now);

        if (wanted != KaijuMove.None) TryWanted(now);
        KaijuMove was = Beast.Move;
        KaijuStage stage = Beast.Stage;
        bool wet = Local(Pos).y < Datum.LocalSeaY - 15f && Body.Lift < 10f;
        if (Beast.Tick(dt, wet, order.Hold)) Turned(was, stage);
        Act(now, dt);
        Move(dt);
        Show();
    }

    private void Show()
    {
        Body.Move = Beast.Move;
        Body.Stage = Beast.Stage;
        Body.StageStart = Time.time - Beast.StageTime;
        Body.Heat = Beast.Heat;
        Body.Combo = Beast.Combo;
        Body.Speed = speed;
        Body.Waits = Waits();
        if (Beast.Move == KaijuMove.Lance && Beast.Stage == KaijuStage.Active) return;
        Body.HasAim = Beast.Move != KaijuMove.Death && (Driver != 0 || focus != null);
        if (Body.HasAim) Body.Aim = new GlobalPosition(order.AimX, order.AimY, order.AimZ);
    }

    // One byte a move: quarter seconds until it is ready, 255 for one that is gone.
    private ulong Waits()
    {
        ulong all = 0;
        for (KaijuMove m = KaijuMove.Claw; m <= KaijuMove.Burrow; m++)
        {
            float wait = Beast.Wait(m);
            all |= (ulong)(wait < 0f ? 255 : Mathf.Min(254, Mathf.CeilToInt(wait * 4f))) << (((int)m - 1) * 8);
        }
        return all;
    }

    private void TryWanted(float now)
    {
        if (now > wantedUntil)
        {
            wanted = KaijuMove.None;
            return;
        }
        if (Beast.Move == KaijuMove.Burrow && wanted == KaijuMove.Burrow)
        {
            if (Beast.Under && Beast.StageTime > 1f)
            {
                Beast.Cut();
                Turned(KaijuMove.Burrow, KaijuStage.Active);
                wanted = KaijuMove.None;
            }
            return;
        }
        if (Beast.Move != KaijuMove.None) return;
        if (Body.Held > 0 && wanted == KaijuMove.Jaws)
        {
            Beast.Feed(Body.Held);
            Body.Held = 0;
            wanted = KaijuMove.None;
            return;
        }
        if (Body.Held > 0 && wanted == KaijuMove.Claw)
        {
            Body.Held = 0;
            wanted = KaijuMove.None;
            Vector3 mouth = Global(Body.Mouth), to = mouth + Vector3.ClampMagnitude(AimGlobal - mouth, 1500f);
            Body.Fx.Launch(to, Vector3.zero, 0, 0f);
            KaijuNet.SendShells(gen, to, Vector3.zero, 0);
            return;
        }
        if (Beast.TryStart(wanted))
        {
            wanted = KaijuMove.None;
            if (Beast.Move == KaijuMove.Lance)
            {
                RadioCall("laser");
                Announce("KAIJU CHARGING ITS LANCE. BREAK LINE OF SIGHT!");
            }
        }
        else if (Beast.Wait(wanted) < 0f) wanted = KaijuMove.None;
    }

    private Vector3 AimGlobal => new Vector3(order.AimX, order.AimY, order.AimZ);

    // A stage has just ended; Beast already stands in the next one.
    private void Turned(KaijuMove was, KaijuStage ended)
    {
        if (Beast.Move == KaijuMove.Vent) return;
        bool act = ended == KaijuStage.Windup, over = ended == KaijuStage.Active;
        nextTick = 0f;
        switch (was)
        {
            case KaijuMove.Claw when over:
                bool slam = Beast.Combo == 2;
                if (slam || Beast.Combo == 1) Burn(Body.Motion.StrikePoint(0), slam ? 60f : 45f, slam ? 350f : 250f);
                if (slam || Beast.Combo == 0) Burn(Body.Motion.StrikePoint(1), slam ? 60f : 45f, slam ? 350f : 250f);
                break;
            case KaijuMove.Jaws when over: Bite(); break;
            case KaijuMove.Lance when act: lance = Body.Motion.Clamped(Body.Mouth, Local(AimGlobal)); break;
            case KaijuMove.Barrage when act: Barrage(); break;
            case KaijuMove.Roar when act: Roar(); break;
            case KaijuMove.Pounce when act: Leap(); break;
            case KaijuMove.Pounce when over:
                Body.Lift = 0f;
                Burn(Local(Pos + Forward * 45f), 110f, 350f);
                Burn(Local(Pos), 180f, 60f);
                break;
            case KaijuMove.Burrow when over: Burn(Local(Pos), 150f, 350f); break;
        }
    }

    private void Act(float now, float dt)
    {
        float t = Beast.StageTime;
        bool active = Beast.Stage == KaijuStage.Active;
        switch (Beast.Move)
        {
            case KaijuMove.Rise:
                Body.Lift = active ? Mathf.Min(0f, -KaijuBody.Depth * (1f - Mathf.SmoothStep(0f, 1f, t / 4.6f))) : 0f;
                break;
            case KaijuMove.Burrow:
                Body.Lift = active ? -KaijuBody.Depth
                    : Beast.Stage == KaijuStage.Windup ? -KaijuBody.Depth * Mathf.SmoothStep(0f, 1f, (t - 0.8f) / 1.6f)
                    : -KaijuBody.Depth * (1f - Mathf.SmoothStep(0f, 1f, t / 1.2f));
                if (active && leaving && t > 2f) Finished = true;
                break;
            case KaijuMove.Pounce when active:
                float u = Mathf.Clamp01(t / leapTime);
                Vector3 p = Vector3.Lerp(leapFrom, leapTo, u);
                Body.Position = new GlobalPosition(p);
                Body.Lift = Mathf.Max(1.1f, 4f * leapHeight * u * (1f - u));
                break;
            default: Body.Lift = 0f; break;
        }
        if (!active) return;
        if (Beast.Move == KaijuMove.Lance)
        {
            Vector3 want = Body.Motion.Clamped(Body.Mouth, Local(AimGlobal));
            lance = Vector3.RotateTowards(lance, want, KaijuBeast.LanceTurn * Mathf.Deg2Rad * dt, 0f).normalized;
            Body.HasAim = true;
            Body.Aim = (Body.Mouth + lance * 4000f).ToGlobalPosition();
        }
        if (now < nextTick) return;
        nextTick = now + 0.1f;
        switch (Beast.Move)
        {
            case KaijuMove.Lance: Lance(); break;
            case KaijuMove.Claw:
                Burn(Body.Motion.FootAt(Beast.Combo == 1 ? 0 : 1), 30f, 120f);
                if (Beast.Combo == 2) Burn(Body.Motion.FootAt(0), 30f, 120f);
                break;
            case KaijuMove.Tail:
                for (int i = 2; i < 9; i += 3) Burn(Body.Motion.TailAt(i), 28f, 120f);
                break;
        }
    }

    private void Leap()
    {
        Vector3 flat = AimGlobal - (Pos + Forward * 45f);
        flat.y = 0f;
        flat = Vector3.ClampMagnitude(flat, KaijuBeast.Of(KaijuMove.Pounce).Reach);
        leapFrom = Pos;
        leapTo = Pos + flat;
        leapTo.y = Global(new Vector3(0f, KaijuMotion.Floor(Local(leapTo), Body.Owns), 0f)).y;
        float far = flat.magnitude;
        leapTime = Mathf.Clamp(1.4f + far / 170f, 1.6f, 3.6f);
        leapHeight = 20f + far * 0.16f;
        speed = 0f;
        Beast.Fly(leapTime);
    }

    private void Move(float dt)
    {
        if (Beast.Move == KaijuMove.Pounce && Beast.Stage == KaijuStage.Active) return;
        bool under = Beast.Under, rooted = Beast.Move != KaijuMove.None && KaijuBeast.Of(Beast.Move).Rooted && !under;
        bool crouched = Beast.Move == KaijuMove.Pounce && Beast.Stage == KaijuStage.Windup;
        float throttle = Mathf.Clamp01(order.Throttle);
        float top = under ? DigSpeed
            : rooted ? 0f
            : Beast.Move != KaijuMove.None ? KaijuGait.Walk
            : order.Gallop && Beast.CanGallop ? KaijuGait.Gallop : KaijuGait.Amble;
        if (!under) top *= KaijuBeast.Pace(Beast.Heat) * (1f - 0.18f * Beast.Legs);
        // So much weight leans into its run and into its turn, and out of them again.
        float goal = top * throttle;
        accel = Mathf.MoveTowards(accel, Mathf.Clamp((goal - speed) * 1.6f, speed > top ? -22f : -11f, 8f), (speed > top ? 60f : 11f) * dt);
        speed = Mathf.Max(0f, Mathf.Abs(goal - speed) < 0.2f && Mathf.Abs(accel) < 1f ? goal : speed + accel * dt);
        float turn = crouched ? 30f : rooted ? 0f : under ? 25f : KaijuGait.Turn(speed) * Beast.TurnScale;
        float off = Mathf.DeltaAngle(Body.Yaw, order.Yaw);
        turning = Mathf.MoveTowards(turning, Mathf.Clamp(off * 1.4f, -turn, turn), (rooted ? 60f : crouched ? 50f : 14f) * dt);
        Body.Yaw += turning * dt;
        Vector3 pos = Pos + Forward * (speed * dt);
        pos.y = Global(new Vector3(0f, KaijuMotion.Floor(Local(pos), Body.Owns), 0f)).y;
        Body.Position = new GlobalPosition(pos);
    }

    // The AI fills the same order as a player: it marches on the nearest hostile airbase and hits what comes near.
    private void Think(float now)
    {
        if (now >= nextThink)
        {
            nextThink = now + 0.3f;
            if (AtGoal())
            {
                groundTarget = NearestHostileStructure(AssaultRadius);
                if (groundTarget == null) NextBase();
            }
            else groundTarget = null;
            if (leaving)
            {
                wanted = KaijuMove.Burrow;
                wantedUntil = now + Buffer;
                order.Throttle = 0f;
                if (Beast.Under) wanted = KaijuMove.None;
                return;
            }
            Aircraft plane = NearestAircraft();
            Unit ground = groundTarget;
            KaijuMove pick = ground != null ? Beast.Choose(Sense(ground, false)) : KaijuMove.None;
            Unit at = ground;
            if (pick == KaijuMove.None && plane != null)
            {
                pick = Beast.Choose(Sense(plane, true));
                at = plane;
            }
            if (Beast.Move == KaijuMove.None) focus = pick != KaijuMove.None ? at : plane != null ? (Unit)plane : ground;
            if (pick != KaijuMove.None)
            {
                wanted = pick;
                wantedUntil = now + 0.25f;
            }
            if (Beast.Under && (groundTarget == null || Flat(groundTarget) < 40f))
            {
                wanted = KaijuMove.Burrow;
                wantedUntil = now + 0.5f;
            }
            if (Body.Held > 0) { Beast.Feed(Body.Held); Body.Held = 0; }
        }
        if (focus != null && focus.disabled) focus = null;
        if (focus != null)
        {
            Vector3 aim = Global(focus.transform.position);
            order.AimX = aim.x; order.AimY = aim.y; order.AimZ = aim.z;
        }
        order.Hold = Beast.Move == KaijuMove.Lance && focus != null && Beast.Heat < 93f;
        Vector3 to = groundTarget != null ? Global(groundTarget.transform.position) : goal;
        Vector3 flat = to - (Pos + Forward * 45f);
        flat.y = 0f;
        float far = flat.magnitude;
        if (far > 20f) order.Yaw = Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg;
        order.Throttle = leaving || far < 55f ? 0f : 1f;
        order.Gallop = far > 2500f;
    }

    private float Flat(Unit unit)
    {
        Vector3 d = Global(unit.transform.position) - (Pos + Forward * 45f);
        d.y = 0f;
        return d.magnitude;
    }

    private void NextBase()
    {
        if (goalAirbase != null && flattened.Add(goalAirbase) && flattened.Count >= KaijuBeast.AirbasesToWin)
        {
            leaving = true;
            Announce("THREE AIRBASES ARE GONE. THE KAIJU GOES BACK UNDER THE GROUND.");
            RadioCall("gone");
            return;
        }
        PickNextAirbase(Pos);
    }

    private KaijuSense Sense(Unit unit, bool air)
    {
        Vector3 from = Local(Pos + Forward * 45f), d = unit.transform.position - from;
        if (!air) d.y = 0f;
        int missiles = 0;
        List<Missile> incoming = Incoming(1200f);
        try
        {
            for (int i = 0; i < incoming.Count; i++) if (incoming[i] != null) missiles++;
        }
        finally { incoming.Clear(); }
        return new KaijuSense
        {
            Distance = d.magnitude, Air = air, Missiles = missiles,
            Bearing = Mathf.DeltaAngle(Body.Yaw, Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg),
        };
    }

    private List<Missile> Incoming(float range)
    {
        Missiles.Clear();
        Vector3 chest = Body.Chest;
        List<Unit> units = UnitRegistry.allUnits;
        for (int i = 0; i < units.Count; i++)
            if (units[i] is Missile m && m != null && !m.disabled && m.NetworkHQ != hq && (m.transform.position - chest).sqrMagnitude < range * range)
                Missiles.Add(m);
        return Missiles;
    }

    private Aircraft NearestAircraft()
    {
        Aircraft best = null;
        float bestScore = KaijuBeast.Of(KaijuMove.Barrage).Reach;
        foreach (Aircraft a in UnitRegistry.allAircraft)
        {
            if (a == null || a.disabled) continue;
            float score = Vector3.Distance(a.transform.position, Body.Chest) * (a.radarAlt < 20f ? 3f : 1f);
            if (score >= bestScore) continue;
            bestScore = score;
            best = a;
        }
        return best;
    }

    /// <summary>The hostile aircraft nearest to where the beast aims: a barrage leads it.</summary>
    internal static Aircraft Lock(KaijuBody body, Vector3 aim, FactionHQ side)
    {
        Aircraft best = null;
        float bestAngle = 12f;
        Vector3 chest = body.Chest;
        foreach (Aircraft a in UnitRegistry.allAircraft)
        {
            if (a == null || a.disabled || a.NetworkHQ == side || a.radarAlt < 5f) continue;
            Vector3 to = a.transform.position - chest;
            if (to.magnitude > KaijuBeast.Of(KaijuMove.Barrage).Reach) continue;
            float angle = Vector3.Angle(aim - chest, to);
            if (angle >= bestAngle) continue;
            bestAngle = angle;
            best = a;
        }
        return best;
    }

    private void Barrage()
    {
        Vector3 at = AimGlobal, velocity = Vector3.zero;
        Aircraft plane = Driver != 0 ? Lock(Body, Local(at), hq) : focus as Aircraft;
        if (plane != null)
        {
            at = Global(plane.transform.position);
            if (plane.rb != null) velocity = plane.rb.linearVelocity;
        }
        else at = Pos + Vector3.ClampMagnitude(at - Pos, KaijuBeast.Of(KaijuMove.Barrage).Reach);
        Body.Fx.Launch(at, velocity, Beast.Shells, 0f);
        KaijuNet.SendShells(gen, at, velocity, Beast.Shells);
    }

    private void Roar()
    {
        PersistentID dealer = Dealer();
        List<Missile> near = Incoming(KaijuBeast.Of(KaijuMove.Roar).Reach);
        try
        {
            for (int i = near.Count - 1; i >= 0; i--)
                if (near[i] != null) near[i].TakeDamage(0f, 1e6f, 1f, 0f, 0f, dealer);
        }
        finally { near.Clear(); }
    }

    private void Lance()
    {
        Vector3 from = Body.Mouth, end = Body.Fx.LanceEnd(from, lance, out RaycastHit hit);
        Planes.Clear();
        try
        {
            Planes.AddRange(UnitRegistry.allAircraft);
            foreach (Aircraft a in Planes)
                if (a != null && !a.disabled && !Spared(a) && Segment(a.transform.position, from, end) < 18f) Wound(a, 20f * Power);
        }
        finally { Planes.Clear(); }
        if (hit.collider != null) Burn(hit.point, 40f, 30f);
    }

    // The jaws close on the unit nearest to the mouth. It dies there; what is left of it hangs in the teeth until eaten or thrown.
    private void Bite()
    {
        Vector3 mouth = Body.Mouth;
        int n = Physics.OverlapSphereNonAlloc(mouth, 38f, Overlap, ~0, QueryTriggerInteraction.Ignore);
        Unit best = null;
        try
        {
            float bestSqr = float.PositiveInfinity;
            for (int i = 0; i < n; i++)
            {
                Unit unit = UnitOf(Overlap[i], out _);
                if (unit == null || Spared(unit)) continue;
                float sqr = (Overlap[i].ClosestPointOnBounds(mouth) - mouth).sqrMagnitude;
                if (sqr >= bestSqr) continue;
                bestSqr = sqr;
                best = unit;
            }
        }
        finally { Array.Clear(Overlap, 0, n); }
        if (best == null) return;
        Wound(best, 1000f);
        bool fuel = best is Building && best.GetComponentInChildren<FuelTank>(true) != null;
        if (best is GroundVehicle) Body.Held = 6;
        else Beast.Feed(best is Aircraft ? 14f : fuel ? 25f : 8f);
    }

    private static void Wound(Unit unit, float impact, PersistentID dealer)
    {
        foreach (UnitPart part in AircraftParts.Find<UnitPart>(unit, false))
            if (part != null) part.TakeDamage(0f, 0f, 1f, 0f, impact, dealer);
    }

    private void Wound(Unit unit, float impact) => Wound(unit, impact, Dealer());

    private bool Spared(Unit unit) => KaijuBody.IsKaijuNode(unit) || Driver != 0 && unit.NetworkHQ == hq;

    private Unit UnitOf(Collider c, out IDamageable damageable)
    {
        damageable = c != null && !Body.Owns(c) ? c.GetComponentInParent<IDamageable>() : null;
        Unit unit = damageable != null ? damageable.GetUnit() : null;
        return unit != null && !unit.disabled ? unit : null;
    }

    private void Burn(Vector3 at, float radius, float impact)
    {
        PersistentID dealer = Dealer();
        int n = Physics.OverlapSphereNonAlloc(at, radius, Overlap, ~0, QueryTriggerInteraction.Ignore);
        Seen.Clear();
        try
        {
            for (int i = 0; i < n; i++)
            {
                Unit unit = UnitOf(Overlap[i], out IDamageable damageable);
                if (unit == null || Spared(unit) || !Seen.Add(damageable)) continue;
                damageable.TakeDamage(0f, 0f, 1f, 0f, impact * Power, dealer);
            }
        }
        finally
        {
            Seen.Clear();
            Array.Clear(Overlap, 0, n);
        }
    }

    private void CheckZones()
    {
        uint before = Beast.Broken;
        for (int i = 0; i < KaijuBeast.Zones; i++)
            if (!ReferenceEquals(Body.Nodes[i], null) && (Body.Nodes[i] == null || Body.Nodes[i].disabled)) Beast.Break((KaijuZone)i);
        uint fresh = Beast.Broken & ~before;
        if (fresh == 0) return;
        Body.SetBroken(Beast.Broken, quiet: false);
        for (int i = 0; i < (int)KaijuZone.Core; i++)
            if ((fresh & (1u << i)) != 0) Announce("KAIJU " + KaijuRig.Zones[i].Name + " BROKEN.");
        ZoneCalls(before, Beast.Broken);
        if (Beast.Move == KaijuMove.Lance && Beast.Is(KaijuZone.Throat)) Beast.Cut();
    }

    internal static void ZoneCalls(uint before, uint after)
    {
        uint fresh = after & ~before;
        if (KaijuBeast.Is(fresh, KaijuZone.Throat)) RadioCall("throat");
        const uint ribs = (1u << (int)KaijuZone.RibsL) | (1u << (int)KaijuZone.RibsR);
        if ((fresh & ribs) != 0 && (before & ribs) == 0) RadioCall("heart");
    }

    private bool AtGoal()
    {
        Vector3 flat = goal - Pos;
        flat.y = 0f;
        return flat.magnitude < GoalRadius;
    }

    private void SpawnNode(int i)
    {
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner == null) return;
        GameObject go = UnityEngine.Object.Instantiate(KaijuAssets.Node);
        // Spawn far above terrain during OnStartServer so Building.CheckBuildingsBelow never binds to buildings below;
        // KaijuBody then pins the node to its bone (Body.Attach below, ScanNodes on clients).
        go.transform.SetPositionAndRotation(Body.ZoneWorld(i) + Vector3.up * 5000f, Quaternion.identity);
        Building node = go.GetComponent<Building>();
        node.NetworkHQ = hq;
        node.NetworkUniqueName = KaijuBody.NodePrefix + gen + ":" + i;
        node.unitName = "KAIJU " + KaijuRig.Zones[i].Name;
        spawner.ServerObjectManager.Spawn(go.GetComponent<Mirage.NetworkIdentity>());

        float k = settings.Toughness.Value * KaijuBeast.HitsOf((KaijuZone)i) / 2.5f;
        go.GetComponentsInChildren(true, Parts);
        try
        {
            foreach (UnitPart part in Parts)
            {
                ArmorProperties armor = part.GetArmorProperties();
                if (armor == null) continue;
                armor.pierceTolerance *= k;
                armor.blastTolerance *= k;
                armor.fireTolerance *= k;
            }
        }
        finally { Parts.Clear(); }
        Body.Attach(i, node);
    }

    public void Despawn()
    {
        if (Body == null) return;
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        for (int i = 0; i < Body.Nodes.Length; i++)
        {
            Building node = Body.Nodes[i];
            Body.Detach(i);
            if (spawner != null && node != null) spawner.ServerObjectManager.Destroy(node.gameObject);
        }
    }

    private void Die()
    {
        Driver = 0;
        speed = 0f;
        Body.Held = 0;
        Body.Lift = 0f;
        Beast.Force(KaijuMove.Death);
        Show();
        Despawn();
        Announce("KAIJU DOWN.");
        RadioCall("death");
        try { settings.Defeated?.Invoke(); } catch (Exception e) { PatchGuard.Report("Kaiju.Defeated", e); }
    }

    private PersistentID Dealer()
    {
        foreach (Building node in Body.Nodes)
            if (node != null && !node.disabled) return node.persistentID;
        return default;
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

    private static float Segment(Vector3 p, Vector3 a, Vector3 b)
    {
        Vector3 ab = b - a;
        float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-4f));
        return Vector3.Distance(p, a + ab * t);
    }

    // Where it rises: the terrain itself, from any height above it.
    private static float Ground(Vector3 global)
    {
        Vector3 top = new GlobalPosition(global.x, 8000f, global.z).ToLocalPosition();
        int n = Physics.RaycastNonAlloc(top, Vector3.down, Hits, 12000f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore);
        float y = Datum.LocalSeaY - 60f;
        for (int i = 0; i < n; i++)
            if (GameAssets.i != null && Hits[i].collider.sharedMaterial == GameAssets.i.terrainMaterial) y = Mathf.Max(y, Hits[i].point.y);
        return Global(new Vector3(0f, y, 0f)).y;
    }

    private void PickNextAirbase(Vector3 fromGlobal)
    {
        goalAirbase = null;
        goal = fromGlobal;
        float bestDistance = float.PositiveInfinity;
        foreach (Airbase airbase in FactionRegistry.airbaseLookup.Values)
        {
            if (airbase == null || airbase.center == null || flattened.Contains(airbase) ||
                airbase.CurrentHQ == hq && !HasHostileBuilding(airbase)) continue;
            Vector3 p = Global(airbase.center.position);
            float distance = (p - fromGlobal).sqrMagnitude;
            if (distance >= bestDistance) continue;
            bestDistance = distance;
            goalAirbase = airbase;
            goal = p;
        }
    }

    private Unit NearestHostileStructure(float maxDist)
    {
        Vector3 origin = Body.Chest;
        Unit best = null;
        float bestSqr = maxDist * maxDist;
        if (goalAirbase != null && goalAirbase.buildings != null)
            foreach (Building b in goalAirbase.buildings)
            {
                if (b == null || b.disabled || b.NetworkHQ == hq || KaijuBody.IsKaijuNode(b)) continue;
                float sqr = (b.transform.position - origin).sqrMagnitude;
                if (sqr < bestSqr) { bestSqr = sqr; best = b; }
            }
        if (best != null) return best;
        int n = Physics.OverlapSphereNonAlloc(origin, maxDist, Overlap, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore);
        try
        {
            for (int i = 0; i < n; i++)
            {
                Unit u = UnitOf(Overlap[i], out _);
                if (u == null || u.NetworkHQ == hq || KaijuBody.IsKaijuNode(u)) continue;
                float sqr = (u.transform.position - origin).sqrMagnitude;
                if (sqr < bestSqr) { bestSqr = sqr; best = u; }
            }
        }
        finally { Array.Clear(Overlap, 0, n); }
        return best;
    }

    private bool HasHostileBuilding(Airbase airbase)
    {
        if (airbase.buildings == null) return false;
        foreach (Building b in airbase.buildings)
            if (b != null && !b.disabled && b.NetworkHQ != hq && !KaijuBody.IsKaijuNode(b)) return true;
        return false;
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
            "wake" => "SEISMIC CONTACT. SOMETHING VERY LARGE IS COMING UP. IT IS BURNING INSIDE!",
            "heart" => "RIBS ARE OPEN! CORE EXPOSED. ALL UNITS, HIT THE CHEST!",
            "throat" => "THROAT IS GONE. THE LANCE IS OFFLINE!",
            "laser" => "HEAT BUILDING IN THE MOUTH. BREAK LINE OF SIGHT!",
            "gone" => "CONTACT IS GOING UNDER. WE LOST THE BASES.",
            _ => "IT'S DOWN! THE FIRE IS OUT!",
        };
        ChatterSpeaker awacs = ChatterBus.Station(ChatterNet.Awacs, ChatterStations.Awacs);
        if (awacs != null) ChatterBus.Say(awacs, "spook:kaiju:" + key, text, ChatterPriority.Tactical);
    }
}
