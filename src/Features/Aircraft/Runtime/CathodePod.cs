using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Builds the XPB-7 Cathode particle-beam pod for the pylons that take jammer, flare, laser and anti-radar pods.
/// </summary>
internal static class CathodeStore
{
    public static void Register() => RuntimeStores.Add(new StoreRecipe
    {
        Key = VanguardKeys.CathodeMount,
        Donor = "ECMPod1",
        Carriers = new[] { "SpecialFlarePod", "ECMPod1", "ARM1_single", "laser_EW1" },
        Build = Build
    });

    private static void Build(WeaponMount mount)
    {
        StormcellPod.HidePod<CathodePod>(mount, CathodeProfile.Name, CathodeProfile.MassKg, CathodeProfile.Cost, StoreArt.Cathode);

        WeaponInfo info = ScriptableObject.CreateInstance<WeaponInfo>();
        info.name = VanguardKeys.CathodeInfo;
        info.weaponName = CathodeProfile.Name;
        info.shortName = CathodeProfile.ShortName;
        info.description = CathodeProfile.Description;
        info.effectiveness = new RoleIdentity { antiSurface = 0.5f, antiAir = 0.4f, antiMissile = 0.4f, antiRadar = 0.6f };
        info.targetRequirements = new TargetRequirements
        {
            lineOfSight = true, maxRange = CathodeProfile.SeaLevelReachM, minAlignment = CathodeProfile.SteerDeg
        };
        info.pierceDamage = CathodeProfile.PulseDamage * CathodeProfile.Pulses;
        info.energy = true;
        // The game's missile sight is the one with a range ladder and an OUT OF ARC call; CathodeView feeds it the reach.
        info.missile = true;
        info.useWeaponDoors = false;

        CathodePod pod = mount.prefab.GetComponent<CathodePod>();
        pod.info = info;
        pod.ammo = 1;
        mount.info = info;
        mount.ammo = 1;
    }
}

/// <summary>
/// One mounted XPB-7 Cathode: runs the firing cycle while the trigger is held, bends the beam onto the target and, on the
/// host, damages the parts in its way, upsets electronics and blinds the shooter's own radar for a moment.
/// </summary>
internal sealed class CathodePod : DetachedPartPod
{
    private const float TriggerGrace = 0.1f;
    private static readonly RaycastHit[] Hits = new RaycastHit[32];
    private static readonly IComparer<RaycastHit> ByDistance =
        Comparer<RaycastHit>.Create((a, b) => a.distance.CompareTo(b.distance));

    private CathodeCycle cycle;
    private PowerSupply supply;
    private Transform muzzle;
    private Collider aimPart;
    private float triggeredAt = -1f, blindUntil, upsetUntil, nextUpset;
    private Unit upset;
    private bool struckThisBurst, passedBy;

    public CathodePhase Phase => cycle.Phase;
    public float Progress => cycle.Progress;
    public float ReachM { get; private set; } = CathodeProfile.SeaLevelReachM;
    public Vector3 Muzzle => muzzle != null ? muzzle.position : transform.position;
    public GlobalPosition BeamEnd { get; private set; }
    public bool BeamHits { get; private set; }
    public int LastParts { get; private set; }
    public Unit LastStruck { get; private set; }
    public Aircraft Carrier => carrier;

    public static CathodePod Selected(Aircraft aircraft)
    {
        WeaponStation station = aircraft != null && aircraft.weaponManager != null ? aircraft.weaponManager.currentWeaponStation : null;
        return station != null && station.Weapons.Count > 0 ? station.Weapons[0] as CathodePod : null;
    }

    public override void AttachToHardpoint(Aircraft aircraft, Hardpoint hardpoint, WeaponMount weaponMount)
    {
        base.AttachToHardpoint(aircraft, hardpoint, weaponMount);
        muzzle = StoreArt.Joint(transform, "Muzzle");
        BindSupply(aircraft.GetPowerSupply());
        if (!GameManager.IsHeadless && GetComponent<CathodeView>() == null) gameObject.AddComponent<CathodeView>();
    }

    public override void SetTarget(Unit unit)
    {
        if (unit == currentTarget) return;
        currentTarget = unit;
        aimPart = null;
        passedBy = false;
    }

    public override void Fire(Unit owner, Unit target, Vector3 inheritedVelocity, WeaponStation weaponStation, GlobalPosition aimpoint)
    {
        triggeredAt = Time.timeSinceLevelLoad;
        if (!owner.remoteSim) weaponStation.LastFiredTime = triggeredAt;
    }

    public override float GetReloadProgress() => cycle.Phase == CathodePhase.Recharge ? 1f - cycle.Progress : 0f;

    // The game shares the trigger and the target with every machine, so each one runs this cycle itself; only the host
    // deals damage. A remote copy recharges at full speed because the owner's own cycle decides when the trigger goes out.
    // shortcut: the host starts its burst one network delay after the owner, send the burst itself if that ever shows.
    private void FixedUpdate()
    {
        if (carrier == null || carrier.disabled || !IsAttached())
        {
            cycle = default;
            return;
        }
        float now = Time.timeSinceLevelLoad;
        float power = 1f;
        if (cycle.Phase == CathodePhase.Recharge && !carrier.remoteSim)
            power = supply != null ? supply.DrawPower(CathodeProfile.RechargePower) / CathodeProfile.RechargePower : 0f;

        CathodePhase before = cycle.Phase;
        int pulses = cycle.Step(TriggerHeld(now), Time.fixedDeltaTime, power);
        if (cycle.Phase != before) PhaseChanged(before, now);
        // Holding the trigger open for the others until the burst is over.
        if (cycle.Phase == CathodePhase.Burst && !carrier.remoteSim && weaponStation != null) weaponStation.LastFiredTime = now;

        Vector3 direction = Aim();
        ReachM = Reach(direction);
        if (cycle.Phase == CathodePhase.Boring || cycle.Phase == CathodePhase.Burst || pulses > 0) Trace(direction, pulses, now);
        if (now < blindUntil) BlindOwnRadar();
        if (now < upsetUntil && now >= nextUpset && upset != null && !upset.disabled)
        {
            nextUpset = now + CathodeProfile.UpsetTick;
            upset.Jam(new Unit.JamEventArgs { jammingUnit = carrier, jamAmount = CathodeProfile.UpsetJam });
        }
    }

    private bool TriggerHeld(float now) =>
        now - triggeredAt < TriggerGrace && weaponStation != null
        && (!carrier.remoteSim || carrier.remoteWeaponStates.Get(weaponStation.Number));

    private void PhaseChanged(CathodePhase before, float now)
    {
        ReportReloading(cycle.Phase == CathodePhase.Recharge);
        if (cycle.Phase == CathodePhase.Boring)
        {
            aimPart = null;
            passedBy = false;
        }
        if (cycle.Phase == CathodePhase.Burst)
        {
            struckThisBurst = false;
            blindUntil = now + CathodeProfile.BurstSeconds + CathodeProfile.BlindSeconds;
        }
        // Let go early: end the shared trigger at once, or the other machines would still finish the shot.
        else if (before == CathodePhase.Boring && !carrier.remoteSim && weaponStation != null) weaponStation.LastFiredTime = now - 1f;
    }

    private Vector3 Aim()
    {
        Vector3 axis = transform.forward;
        if (currentTarget == null || currentTarget.disabled) return axis;
        // An aircraft is aimed at in its middle, where most parts lie behind each other. A ground unit has its origin at the
        // wheels, where the beam would end in the dirt.
        if (aimPart == null && !(currentTarget is Missile) && (passedBy || !(currentTarget is Aircraft)))
            aimPart = currentTarget.GetRandomPart().GetComponentInChildren<Collider>();
        Vector3 at = aimPart != null ? aimPart.bounds.center : currentTarget.transform.position;
        return CathodeProfile.Steer(axis, at - Muzzle);
    }

    private float Reach(Vector3 direction)
    {
        float sea = LevelInfo.GetAirDensity(0f);
        float height = Muzzle.ToGlobalPosition().y;
        float near = LevelInfo.GetAirDensity(height);
        float far = currentTarget != null
            ? currentTarget.GlobalPosition().y
            : Mathf.Max(0f, height + direction.y * CathodeProfile.ReachM(near, sea));
        return CathodeProfile.ReachM(
            CathodeProfile.MeanDensity(near, LevelInfo.GetAirDensity((height + far) * 0.5f), LevelInfo.GetAirDensity(far)), sea);
    }

    private void Trace(Vector3 direction, int pulses, float now)
    {
        Vector3 from = Muzzle;
        int count = Physics.RaycastNonAlloc(from, direction, Hits, ReachM,
            ~((int)PhysicsLayers.ExclusionZonesMask | (int)PhysicsLayers.MusicAreaMask), QueryTriggerInteraction.Ignore);
        Array.Sort(Hits, 0, count, ByDistance);
        BeamEnd = (from + direction * ReachM).ToGlobalPosition();
        BeamHits = false;
        bool host = pulses > 0 && GameAccess.IsServer();
        Unit struck = null;
        float entry = 0f;
        int parts = 0;
        for (int i = 0; i < count && parts < CathodeProfile.MaxParts; i++)
        {
            RaycastHit hit = Hits[i];
            PhysicsMaterial material = hit.collider.sharedMaterial;
            bool surface = material == GameAssets.i.terrainMaterial || material == GameAssets.i.WaterMaterial || hit.point.y < Datum.LocalSeaY;
            IDamageable part = null;
            if (!surface && !hit.collider.gameObject.TryGetComponent(out part)) continue;
            Unit unit = part?.GetUnit();
            if (unit != null && unit == attachedUnit) continue;
            if (parts == 0)
            {
                BeamEnd = hit.point.ToGlobalPosition();
                BeamHits = true;
                struck = unit;
                entry = hit.distance;
            }
            // The beam is used up inside the first thing it meets.
            else if (surface || unit == null || unit != struck) break;
            if (surface) break;
            parts++;
            if (!host) continue;
            float share = CathodeProfile.DamageShare(hit.distance, ReachM, hit.distance - entry);
            // Blast damage is the kind the game counts against a part's toughness but not its armour.
            part.TakeDamage(0f, unit is Missile ? CathodeProfile.MissileDamage : CathodeProfile.PulseDamage * share, 1f, 0f, 0f,
                attachedUnit.persistentID);
            if (unit == null) break;
        }
        // The boring pulses also find the range: a point that the beam passes by, such as an open antenna, is given up for another.
        if (cycle.Phase == CathodePhase.Boring && struck != currentTarget)
        {
            aimPart = null;
            passedBy = true;
        }
        if (pulses == 0 || struck == null) return;
        LastParts = struckThisBurst ? Mathf.Max(LastParts, parts) : parts;
        if (struckThisBurst) return;
        struckThisBurst = true;
        LastStruck = struck;
        Upset(struck, now);
    }

    private void Upset(Unit unit, float now)
    {
        // A player's capacitor runs on that player's own machine, so every machine drains only what it simulates.
        PowerSupply hit = unit.remoteSim ? null : unit.GetPowerSupply();
        if (hit != null) PowerSupplyCompat.SetChargeFraction(hit, hit.GetCharge() * CathodeProfile.ChargeLeftAfterHit);
        if (!GameAccess.IsServer() || unit is Missile) return;
        upset = unit;
        upsetUntil = now + CathodeProfile.UpsetSeconds;
        nextUpset = now;
    }

    // Backscatter: every machine marks its own copy of the radar, so nothing has to be sent.
    private void BlindOwnRadar()
    {
        if (carrier.radar is Radar radar)
        {
            radar.enabled = true;
            // Just over the limit, so that it ends with the time set here and not a second later.
            radar.jamAccumulation = Mathf.Max(radar.jamAccumulation, Mathf.Min(1f, radar.jamTolerance * 1.1f));
        }
        CombatHUD hud = SceneSingleton<CombatHUD>.i;
        if (hud != null && hud.aircraft == carrier) hud.jamAccumulation = Mathf.Max(hud.jamAccumulation, 0.5f);
    }

    private void BindSupply(PowerSupply next)
    {
        if (supply == next) return;
        if (supply != null) supply.RemoveUser();
        supply = next;
        if (supply != null) supply.AddUser();
    }

    protected override void OnPodDetached()
    {
        base.OnPodDetached();
        BindSupply(null);
    }

    protected override void OnDestroy()
    {
        base.OnDestroy();
        BindSupply(null);
    }
}
