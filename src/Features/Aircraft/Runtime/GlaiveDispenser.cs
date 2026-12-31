using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using Mirage.Serialization;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

// The game calls Initialize and Seek on the simulating host. Each drone is a native networked unit,
// with one shared contact list per canister. No per-drone scans or custom position messages.
internal sealed class GlaiveDispenser : MissileSeeker
{
    [SerializeField] internal MissileDefinition Payload;
    private GlaiveContacts contacts;
    private GlobalPosition mark;
    private Vector3 heading;
    private float openedAt = -1f, nextPlan;
    private int sent;
    private bool deployed;

    public override string GetSeekerType() => "Swarm";
    public override float GetMinSpeed() => 30f;

    public override void Initialize(Unit target, GlobalPosition aimpoint)
    {
        if (!GameAccess.IsServer()) return;
        targetUnit = GlaiveContacts.Surface(target, missile.NetworkHQ) ? target : DroneOrders.StrikeTarget(missile.owner);
        if (!GlaiveContacts.Surface(targetUnit, missile.NetworkHQ)) targetUnit = null;
        missile.SetTarget(targetUnit);
        if (targetUnit != null) mark = targetUnit.GlobalPosition();
        else if (!LandingZones.TryGet(missile.owner, out mark)) mark = GroundAhead();
        missile.Arm();
    }

    // Nothing to aim at: open over the ground up the launch heading instead of losing the round.
    private GlobalPosition GroundAhead()
    {
        Vector3 forward = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
        Vector3 at = (missile.GlobalPosition() + forward * GlaiveSwarm.FallbackRange).ToLocalPosition();
        at.y = Physics.Raycast(new Vector3(at.x, Datum.LocalSeaY + 10000f, at.z), Vector3.down, out RaycastHit hit, 20000f,
            PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore) ? Mathf.Max(hit.point.y, Datum.LocalSeaY) : Datum.LocalSeaY;
        return at.ToGlobalPosition();
    }

    public override void Seek()
    {
        if (!missile.IsServer || missile.disabled) return;
        float age = missile.timeSinceSpawn;
        if (age > 300f || missile.owner == null || !MissionProfile.AllowsModule("vanguard"))
        {
            missile.SetTarget(null);
            VanguardFlight.RemoveQuietly(missile);
            return;
        }
        if (!deployed && age >= .3f) { missile.DeployFins(); deployed = true; }
        // It leaves hardly faster than its aircraft: solid too early, the two collide. 50 m is the game's own infrared missile rule.
        if (age > 1.5f && !missile.IsTangible() && FastMath.OutOfRange(missile.owner.GlobalPosition(), missile.GlobalPosition(), 50f))
            missile.SetTangible(true);

        if (openedAt < 0f)
        {
            if (age < nextPlan) return;
            nextPlan = age + .1f;
            GlobalPosition here = missile.GlobalPosition();
            if (GlaiveContacts.Surface(targetUnit, missile.NetworkHQ)) mark = targetUnit.GlobalPosition();
            Vector3 offset = mark - here;
            float flatSq = offset.x * offset.x + offset.z * offset.z;
            if (!GlaiveSwarm.CanOpen(age, flatSq, -offset.y))
            {
                missile.UpdateRadarAlt();
                GlobalPosition over = mark;
                over.y = Mathf.Max(mark.y + GlaiveProfile.Height(Mathf.Sqrt(flatSq)), here.y - missile.radarAlt + 150f);
                missile.SetThrottle(age < GlaiveProfile.LaunchSeconds ? 1f : GlaiveProfile.Throttle(missile.speed));
                missile.SetAimpoint(over, Vector3.zero);
                return;
            }

            openedAt = age;
            heading = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
            if (heading.sqrMagnitude < .5f) heading = Vector3.forward;
            missile.SetAimpoint(here + heading * 1000f, Vector3.zero);
            contacts = new GlaiveContacts(mark, missile.NetworkHQ, targetUnit);
            GlaiveOpening.Send(missile);
        }

        int due = GlaiveSwarm.Due(age - openedAt, sent);
        for (int i = 0; i < due; i++) Release(sent++);
        if (sent == GlaiveSwarm.Count)
        {
            missile.SetTarget(null);
            VanguardFlight.RemoveQuietly(missile);
        }
    }

    private void Release(int index)
    {
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner == null || !spawner.IsServer || Payload == null) return;
        Unit lockOn = contacts.Pick(index);
        Vector3 fan = Quaternion.AngleAxis(index * 137.5f, Vector3.up) * heading;
        Vector3 origin = transform.position - transform.up * .8f + fan * .45f;
        Vector3 direction = (fan - Vector3.up * .6f).normalized;
        Missile child = spawner.SpawnMissile(Payload, origin, Quaternion.LookRotation(direction), direction * 50f,
            lockOn, missile.owner);
        if (child != null) child.GetComponent<GlaiveMini>().Join(contacts, index, fan);
    }
}

internal sealed class GlaiveContacts
{
    private readonly FactionHQ faction;
    private readonly Unit primary;
    private readonly List<Unit> scratch = new List<Unit>(64);
    private readonly List<Unit> candidates = new List<Unit>(GlaiveSwarm.Count);
    private float rescanAt;

    internal GlobalPosition Centre { get; }

    internal GlaiveContacts(GlobalPosition centre, FactionHQ faction, Unit primary)
    {
        Centre = centre;
        this.faction = faction;
        this.primary = primary;
    }

    internal static bool Surface(Unit unit, FactionHQ own) => unit != null && !unit.disabled && unit.definition != null &&
        own != null && unit.NetworkHQ != null && unit.NetworkHQ != own &&
        (unit is GroundVehicle || unit is Ship || unit is Building);

    internal bool Valid(Unit unit) => Surface(unit, faction) &&
        FastMath.InRange(Centre, unit.GlobalPosition(), GlaiveSwarm.SearchRadius);

    internal Unit Pick(int index)
    {
        if (Time.time >= rescanAt)
        {
            rescanAt = Time.time + .5f;
            candidates.Clear();
            if (Valid(primary)) candidates.Add(primary);
            BattlefieldGrid.GetUnitsInRangeNonAlloc(Centre, GlaiveSwarm.SearchRadius, scratch);
            for (int i = 0; i < scratch.Count && candidates.Count < GlaiveSwarm.Count; i++)
            {
                Unit unit = scratch[i];
                if (unit != primary && Valid(unit)) candidates.Add(unit);
            }
        }
        for (int i = 0; i < candidates.Count; i++)
        {
            Unit unit = candidates[GlaiveSwarm.Assignment(index + i, candidates.Count)];
            if (Valid(unit)) return unit;
        }
        return null;
    }
}

/// <summary>
/// A single Glaive mini-drone in flight on the host: fans out from its canister, turns tightly onto a ground target or
/// ship, and circles the mark when nothing is left to hit.
/// </summary>
internal sealed class GlaiveMini : MissileSeeker
{
    private GlaiveContacts contacts;
    private Collider hitbox;
    private int ordinal;
    private Vector3 fan;
    private float retryAt;

    public override string GetSeekerType() => "Mini-drone";

    public override void Initialize(Unit target, GlobalPosition aimpoint)
    {
        targetUnit = target;
        // The carrier's native linecast includes the IgnoreCollisions layer. Keep each new
        // hitbox out of the cast until the mini has cleared the bay.
        hitbox = GetComponent<Collider>();
        hitbox.enabled = false;
        missile.Arm();
        missile.rb.useGravity = false;
    }

    internal void Join(GlaiveContacts group, int index, Vector3 outward)
    {
        contacts = group;
        ordinal = index;
        fan = outward;
    }

    public override void Seek()
    {
        if (!missile.IsServer || missile.disabled) return;
        float age = missile.timeSinceSpawn;
        if (contacts == null || age >= GlaiveSwarm.Lifetime || !MissionProfile.AllowsModule("vanguard"))
        {
            missile.SetTarget(null);
            VanguardFlight.RemoveQuietly(missile);
            return;
        }
        if (age >= .16f && !hitbox.enabled)
        {
            missile.SetTangible(true);
            hitbox.enabled = true;
        }
        if (!contacts.Valid(targetUnit))
        {
            if (targetUnit != null || age >= retryAt)
            {
                retryAt = age + .3f;
                targetUnit = contacts.Pick(ordinal);
                missile.SetTarget(targetUnit);
            }
        }

        GlobalPosition goal;
        if (targetUnit != null)
        {
            goal = targetUnit.GlobalPosition();
            goal.y += Mathf.Clamp(targetUnit.definition.height * .4f, .5f, 3f);
            if (age >= .65f && targetUnit.rb != null)
            {
                Vector3 lead = targetUnit.rb.linearVelocity * Mathf.Clamp((goal - missile.GlobalPosition()).magnitude / 78f, 0f, 1.2f);
                goal += lead;
            }
        }
        else
        {
            // Search over the last mark. Empty canisters cannot wander into a different engagement.
            goal = contacts.Centre + Quaternion.AngleAxis(age * 36f, Vector3.up) * fan * 120f;
            goal.y += 120f;
        }
        Vector3 toward = goal - missile.GlobalPosition();
        if (age < .65f) toward = fan - Vector3.up * .6f;
        if (toward.sqrMagnitude < .001f) return;
        // Mini-drones need a much tighter terminal turn than full-size missiles: the stock seeker's
        // ~28 m radius orbits moving ground vehicles until they clip the terrain.
        float turnRate = age < .65f ? 2.8f : (toward.magnitude < 12f ? 30f : 12f);
        Vector3 direction = Vector3.RotateTowards(missile.rb.linearVelocity.normalized, toward.normalized, turnRate * Time.fixedDeltaTime, 1f);
        missile.rb.linearVelocity = direction * (age < .65f ? 50f : 78f);
        missile.rb.MoveRotation(Quaternion.LookRotation(direction));
        missile.SetAimpoint(goal, Vector3.zero);
    }
}

// A carrier missile that shows itself opening on every player's machine (Glaive canister, Kraken).
internal interface ICarrierOpening
{
    void Open();
}

// Only the opening cue needs a message. The game's own spawner handles flight, damage and removal.
[NetworkMessage]
internal struct GlaiveOpening
{
    private const byte ProtocolVersion = 1;
    private byte protocol;
    private uint carrier;

    internal static void Send(Missile missile)
    {
        missile.GetComponent<ICarrierOpening>().Open();
        if (NetHub.Live != null)
            NetHub.Live.Broadcast(new GlaiveOpening { protocol = ProtocolVersion, carrier = missile.persistentID.Id }, excludeLocalPlayer: true);
    }

    internal static void Write(NetworkWriter w, GlaiveOpening value)
    {
        w.WriteByte(value.protocol);
        w.WritePackedUInt32(value.carrier);
    }

    internal static GlaiveOpening Read(NetworkReader r)
    {
        byte version = r.ReadByte();
        return new GlaiveOpening { protocol = version, carrier = version == ProtocolVersion ? r.ReadPackedUInt32() : 0u };
    }

    internal static void Receive(INetworkPlayer sender, GlaiveOpening value)
    {
        if (value.protocol != ProtocolVersion || GameAccess.IsServer() || !MissionProfile.AllowsModule("vanguard") ||
            !NetHub.IsCurrentServerPeer(sender)) return;
        if (UnitRegistry.TryGetUnit(new PersistentID { Id = value.carrier }, out Unit unit) &&
            unit != null && unit.TryGetComponent(out ICarrierOpening rig)) rig.Open();
    }
}
