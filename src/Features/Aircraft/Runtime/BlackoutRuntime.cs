using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Flies a CBU-94 Blackout glide dispenser on the host towards its target and opens it over the aim point, or as a fallback
/// when it runs out of time or speed.
/// </summary>
internal static class BlackoutFlightRegistry
{
    private sealed class State
    {
        public Unit Target;
        public GlobalPosition Aim;
        public float NextPlanAt;
        public bool Opened;
    }

    private static readonly Dictionary<Missile, State> States = new Dictionary<Missile, State>();

    internal static void Clear() => States.Clear();

    internal static void Init(Missile missile, Unit target, GlobalPosition aimpoint, GlobalPosition launchPos, Vector3 bearing)
    {
        if (missile == null || !missile.IsServer) return;
        GlobalPosition aim = target != null && !target.disabled
            ? target.GlobalPosition()
            : aimpoint != default ? aimpoint : launchPos + bearing * 12000f;
        States[missile] = new State { Target = target, Aim = aim, NextPlanAt = 0f, Opened = false };
        missile.onDisableUnit += OnDisabled;
    }

    private static void OnDisabled(Unit unit)
    {
        if (unit != null) unit.onDisableUnit -= OnDisabled;
        if (unit is Missile m) States.Remove(m);
    }

    internal static void Tick(Missile missile)
    {
        if (missile == null || missile.disabled || !missile.IsServer) return;
        if (!States.TryGetValue(missile, out State state) || state.Opened) return;

        float age = missile.timeSinceSpawn;
        GlobalPosition here = missile.GlobalPosition();
        if (state.Target != null && !state.Target.disabled && missile.NetworkHQ != null)
        {
            state.Aim = missile.NetworkHQ.TryGetKnownPosition(state.Target, out GlobalPosition known)
                ? known : state.Target.GlobalPosition();
        }

        Vector3 toAim = state.Aim - here;
        float flatDist = new Vector2(toAim.x, toAim.z).magnitude;
        if (BlackoutRules.ShouldOpen(age, missile.radarAlt, flatDist))
        {
            state.Opened = true;
            BlackoutService.DeployCloud(here, missile.owner, missile.NetworkHQ);
            States.Remove(missile);
            VanguardFlight.RemoveQuietly(missile);
            return;
        }

        float now = Time.timeSinceLevelLoad;
        if (now < state.NextPlanAt) return;
        state.NextPlanAt = now + 0.2f;

        GlobalPosition waypoint = state.Aim;
        waypoint.y += BlackoutRules.OpenAltitudeAgl;
        if (flatDist > BlackoutRules.OpenHorizontalRange * 2f && missile.TryGetComponent(out OpticalSeekerCruiseMissile seeker))
            waypoint = seeker.TerrainWaypoint(waypoint);

        missile.SetThrottle(BlackoutRules.Throttle(missile.speed));
        missile.SetAimpoint(waypoint, Vector3.zero);
    }

    internal static void SlowCheck(Missile missile)
    {
        if (missile == null || missile.disabled || !missile.IsServer) return;
        float age = missile.timeSinceSpawn;
        if (!missile.IsTangible() && age > 1.5f) missile.SetTangible(true);
        if (age >= BlackoutRules.Lifetime || (age > 10f && missile.speed < 45f))
        {
            if (States.TryGetValue(missile, out State state) && !state.Opened && age >= BlackoutRules.MinSafeAge)
            {
                state.Opened = true;
                BlackoutService.DeployCloud(missile.GlobalPosition(), missile.owner, missile.NetworkHQ);
            }
            States.Remove(missile);
            VanguardFlight.RemoveQuietly(missile);
        }
    }
}

/// <summary>
/// Keeps the live CBU-94 Blackout graphite clouds: the host jams and drains power from hostile units inside, and each
/// client drains its own aircraft's capacitor.
/// </summary>
internal sealed class BlackoutService : MonoBehaviour, ISceneService
{
    private sealed class Cloud
    {
        public uint Id;
        public GlobalPosition Pos;
        public Unit Owner;
        public FactionHQ OwnerHq;
        public float CreatedAt;
        public float ExpiresAt;
        public float Radius;
    }

    private struct ShortedPower
    {
        public PowerSupply Supply;
        public float Strength;
    }

    private static readonly List<Cloud> Clouds = new List<Cloud>();
    private static readonly List<Unit> Scratch = new List<Unit>();
    private static readonly List<ShortedPower> ActiveDrains = new List<ShortedPower>();
    private static uint nextCloudId;
    private float nextTick;

    public void ResetForScene()
    {
        Clouds.Clear();
        Scratch.Clear();
        ActiveDrains.Clear();
        BlackoutFlightRegistry.Clear();
        BlackoutVisuals.ResetScene();
        nextTick = 0f;
    }

    private void OnDestroy()
    {
        Clouds.Clear();
        ActiveDrains.Clear();
    }

    internal static void DeployCloud(GlobalPosition at, Unit owner, FactionHQ ownerHq)
    {
        if (!GameAccess.IsServer()) return;
        float now = Time.timeSinceLevelLoad;
        uint id = ++nextCloudId;
        var cloud = new Cloud
        {
            Id = id,
            Pos = at,
            Owner = owner,
            OwnerHq = ownerHq,
            CreatedAt = now,
            ExpiresAt = now + BlackoutRules.CloudDurationSeconds,
            Radius = BlackoutRules.CloudRadius,
        };
        Clouds.Add(cloud);
        uint ownerId = owner != null ? owner.persistentID.Id : 0u;
        BlackoutNet.BroadcastCloud(id, ownerId, NameOf(ownerHq), at, cloud.Radius, BlackoutRules.CloudDurationSeconds);
    }

    private static string NameOf(FactionHQ hq) => hq != null && hq.faction != null ? hq.faction.factionName : null;

    // A joined player's capacitor is simulated on their own machine, so their game drains it from the clouds it was told about.
    internal static void Remember(uint id, GlobalPosition at, FactionHQ ownerHq, float radius, float remainingS)
    {
        for (int i = 0; i < Clouds.Count; i++)
            if (Clouds[i].Id == id) return;
        float now = Time.timeSinceLevelLoad;
        Clouds.Add(new Cloud
        {
            Id = id, Pos = at, OwnerHq = ownerHq, Radius = radius,
            CreatedAt = now + remainingS - BlackoutRules.CloudDurationSeconds, ExpiresAt = now + remainingS,
        });
    }

    private static void DrainOwnAircraft()
    {
        if (Clouds.Count == 0 || !GameManager.GetLocalAircraft(out Aircraft aircraft) || aircraft == null || aircraft.disabled) return;
        PowerSupply supply = aircraft.GetPowerSupply();
        if (supply == null) return;
        float now = Time.timeSinceLevelLoad;
        for (int i = Clouds.Count - 1; i >= 0; i--)
        {
            Cloud c = Clouds[i];
            if (now >= c.ExpiresAt) Clouds.RemoveAt(i);
            else if (aircraft.NetworkHQ != c.OwnerHq && BlackoutRules.InCloud(c.Pos.AsVector3(), aircraft.GlobalPosition().AsVector3()))
                supply.DrawPower(BlackoutRules.PowerDrainPerSecond * BlackoutRules.FilamentStrength(now - c.CreatedAt));
        }
    }

    internal static void SendSnapshotTo(INetworkPlayer peer)
    {
        if (NetHub.Live == null || Clouds.Count == 0) return;
        float now = Time.timeSinceLevelLoad;
        for (int i = 0; i < Clouds.Count; i++)
        {
            Cloud c = Clouds[i];
            float left = c.ExpiresAt - now;
            if (left <= 0.5f) continue;
            NetHub.Live.SendTo(peer, new BlackoutCloudMessage
            {
                Protocol = BlackoutNet.ProtocolVersion,
                Id = c.Id,
                OwnerId = c.Owner != null ? c.Owner.persistentID.Id : 0u,
                OwnerFaction = NameOf(c.OwnerHq),
                Position = c.Pos.AsVector3(),
                Radius = c.Radius,
                RemainingS = left,
            });
        }
    }

    private void Update()
    {
        if (!GameAccess.IsServer())
        {
            DrainOwnAircraft();
            return;
        }
        if (Clouds.Count == 0) return;

        // Smooth continuous power drain on cached shorted PowerSupply units (avoids volume spikes & per-frame grid scans).
        for (int i = ActiveDrains.Count - 1; i >= 0; i--)
        {
            PowerSupply supply = ActiveDrains[i].Supply;
            if (supply == null) { ActiveDrains.RemoveAt(i); continue; }
            supply.DrawPower(BlackoutRules.PowerDrainPerSecond * ActiveDrains[i].Strength);
        }

        float now = Time.timeSinceLevelLoad;
        if (now < nextTick) return;
        nextTick = now + BlackoutRules.JamTickInterval;

        ActiveDrains.Clear();
        for (int i = Clouds.Count - 1; i >= 0; i--)
        {
            Cloud c = Clouds[i];
            if (now >= c.ExpiresAt)
            {
                Clouds.RemoveAt(i);
                continue;
            }
            float strength = BlackoutRules.FilamentStrength(now - c.CreatedAt);
            if (strength <= 0.01f) continue;
            ApplyFilamentPulse(c, strength);
        }
    }

    private static void ApplyFilamentPulse(Cloud cloud, float strength)
    {
        BattlefieldGrid.GetUnitsInRangeNonAlloc(cloud.Pos, cloud.Radius + 60f, Scratch);
        Vector3 center = cloud.Pos.AsVector3();
        Unit jammer = cloud.Owner != null && !cloud.Owner.disabled ? cloud.Owner : null;
        for (int i = 0; i < Scratch.Count; i++)
        {
            Unit unit = Scratch[i];
            if (unit == null || unit.disabled || unit.NetworkHQ == null) continue;
            bool hostile = cloud.OwnerHq == null || unit.NetworkHQ != cloud.OwnerHq;
            if (!BlackoutRules.AffectsUnit(hostile, unit is Missile)) continue;
            if (!BlackoutRules.InCloud(center, unit.GlobalPosition().AsVector3())) continue;

            unit.Jam(new Unit.JamEventArgs
            {
                jammingUnit = jammer,
                jamAmount = BlackoutRules.JamAmountPerTick * strength,
            });

            PowerSupply supply = unit.GetPowerSupply();
            if (supply != null) ActiveDrains.Add(new ShortedPower { Supply = supply, Strength = strength });
        }
    }
}
