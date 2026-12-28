using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Patches;
using BoscaliSummer.Features.Cockpit.Presentation;
using UnityEngine.UI;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Runtime;

/// <summary>
/// Groups the aircraft's flares, chaff and jammers into HUD entries with ammo, charge, active and selected state, in the
/// order the countermeasure button cycles.
/// </summary>
internal sealed class CountermeasureWatch
{
    private const float RescanSeconds = 5f;

    private static readonly Comparison<Countermeasure> ByName = (a, b) =>
        a == null || b == null ? (a == null ? (b == null ? 0 : 1) : -1) : string.CompareOrdinal(a.displayName, b.displayName);


    private const float JamOn = 0.01f;

    private readonly CmStation[] stations = new CmStation[HudCm.MaxStations];
    private readonly string[] names = new string[HudCm.MaxStations];
    private Aircraft watched;
    private float nextScan;
    private readonly List<Countermeasure> parts = new List<Countermeasure>();
    private int[] partStation = Array.Empty<int>();
    private int stationCount;

    public void Read(Aircraft aircraft, BoardFrame frame)
    {
        frame.CmCount = 0;
        if (aircraft == null)
        {
            watched = null;
            parts.Clear();
            stationCount = 0;
            return;
        }
        float now = Time.unscaledTime;
        Countermeasure active = AircraftReadout.ActiveCountermeasure(aircraft);
        if (aircraft != watched || (active != null && !parts.Contains(active)) || NeedsScan(now)) Scan(aircraft, now);
        for (int i = 0; i < stationCount; i++)
        {
            frame.Cm[i] = stations[i];
            frame.Cm[i].Ammo = 0;
            frame.Cm[i].Active = false;
        }
        for (int i = 0; i < parts.Count; i++)
        {
            if (partStation[i] < 0 || parts[i] == null) continue;
            frame.Cm[partStation[i]].Ammo += parts[i].ammo;
            if (parts[i] is ICountermeasureActivity { Engaged: true } ||
                parts[i] is RadarJammer jammer && jammer.jamIntensityPrev > JamOn)
                frame.Cm[partStation[i]].Active = true;
        }

        float charge = Mathf.Clamp01(aircraft.GetPowerSupply() != null ? aircraft.GetPowerSupply().GetCharge() : 0f);
        for (int i = 0; i < stationCount; i++)
            if (frame.Cm[i].Chargeable) frame.Cm[i].Charge = charge;

        for (int i = 0; active != null && i < stationCount; i++)
            frame.Cm[i].Selected = names[i] == active.displayName;
        frame.CmCount = stationCount;
    }

    public void Release()
    {
        watched = null;
        parts.Clear();
        stationCount = 0;
        nextScan = 0f;
        Array.Clear(stations, 0, stations.Length);
        Array.Clear(names, 0, names.Length);
    }

    private bool NeedsScan(float now)
    {
        if (now >= nextScan) return true;
        for (int i = 0; i < parts.Count; i++)
            if (parts[i] == null) return true;
        return false;
    }

    private void Scan(Aircraft aircraft, float now)
    {
        watched = aircraft;
        nextScan = now + RescanSeconds;
        aircraft.GetComponentsInChildren(true, parts);
        AircraftReadout.AddRegisteredCountermeasures(aircraft, parts);
        parts.Sort(ByName);
        if (partStation.Length < parts.Count) partStation = new int[parts.Count];
        stationCount = 0;
        for (int i = 0; i < parts.Count; i++)
        {
            partStation[i] = -1;
            Countermeasure part = parts[i];
            if (part == null) continue;
            int s = stationCount - 1;
            if (s < 0 || names[s] != part.displayName)
            {
                if (stationCount == HudCm.MaxStations) continue;
                s = stationCount++;
                names[s] = part.displayName;
                stations[s] = default;
            }
            if (stations[s].Icon == 0) stations[s].Icon = StoreIcons.Id(part.displayImage);
            stations[s].Max += MaxOf(part);
            stations[s].Chargeable |= part.chargeable;
            stations[s].Mask |= MaskOf(part.GetThreatTypes());
            partStation[i] = s;
        }
        for (int s = 0; s < stationCount; s++)
            stations[s].Tag = HudCm.TagOf(stations[s].Mask, stations[s].Chargeable, names[s]);
        InCycleOrder(aircraft);
    }

    private readonly string[] cycle = new string[8];
    private readonly int[] rank = new int[HudCm.MaxStations], order = new int[HudCm.MaxStations], moved = new int[HudCm.MaxStations];
    private readonly CmStation[] sorted = new CmStation[HudCm.MaxStations];
    private readonly string[] sortedNames = new string[HudCm.MaxStations];

    private void InCycleOrder(Aircraft aircraft)
    {
        int known = AircraftReadout.CountermeasureOrder(aircraft, cycle);
        for (int s = 0; s < stationCount; s++) rank[s] = HudCm.CycleRank(names[s], cycle, known);
        HudCm.CycleOrder(rank, stationCount, order);
        for (int k = 0; k < stationCount; k++)
        {
            sorted[k] = stations[order[k]];
            sortedNames[k] = names[order[k]];
            moved[order[k]] = k;
        }
        for (int k = 0; k < stationCount; k++) { stations[k] = sorted[k]; names[k] = sortedNames[k]; }
        for (int i = 0; i < parts.Count; i++) if (partStation[i] >= 0) partStation[i] = moved[partStation[i]];
    }

    private static int MaxOf(Countermeasure part) =>
        part is FlareEjector flares ? flares.GetMaxAmmo()
        : part is ChaffEjector chaff ? chaff.GetMaxAmmo()
        : part is ICountermeasureCapacity custom ? custom.MaxAmmo
        : part.chargeable ? 1 : 0;

    private static byte MaskOf(List<string> threatTypes)
    {
        bool ir = false, radar = false;
        for (int i = 0; threatTypes != null && i < threatTypes.Count; i++)
        {
            string t = threatTypes[i];
            if (t == "IR") ir = true;
            else if (t == "ARH" || t == "SARH") radar = true;
        }
        return HudCm.MaskOf(ir, radar);
    }
}

/// <summary>
/// Notes engine damage, engines out, fuel leaks, fires and lost wings, left or right, on the aircraft shown on the HUD, for
/// its schematic and warnings.
/// </summary>
internal sealed class DamageWatch
{

    private const float EngineBand = 0.4f, TankBand = 1f, WingBand = 1.5f;
    private const int MaxEngines = 8;

    private readonly List<IEngine> engines = new List<IEngine>(4);
    private readonly Action[] disabled = new Action[MaxEngines];
    private readonly byte[] engineSide = new byte[MaxEngines];
    private readonly bool[] engineOut = new bool[MaxEngines];
    private float[] partX = Array.Empty<float>();
    private Aircraft watched;
    private bool engineDamaged;
    private int enginesOut, engineCount;

    public bool Rotary { get; private set; }

    public void Read(Aircraft aircraft, BoardFrame frame)
    {
        frame.Damage = default;
        if (aircraft == null || aircraft.disabled)
        {
            Swap(null);
            return;
        }
        if (aircraft != watched || engineCount != aircraft.engineStates.Count) Swap(aircraft);

        var state = new DamageState
        {
            Flags = engineDamaged ? DamageFlags.EngineDamaged : DamageFlags.None,
            Engines = engines.Count,
            EnginesOut = Math.Min(enginesOut, engines.Count),
        };
        for (int i = 0; i < engines.Count; i++)
        {
            byte bit = engineSide[i];
            state.EngineSlots |= bit;
            if (engineOut[i]) state.EngineOut |= bit;
        }
        Transform own = aircraft.transform;
        List<FuelTank> tanks = aircraft.GetFuelTanks();
        for (int i = 0; tanks != null && i < tanks.Count; i++)
        {
            FuelTank tank = tanks[i];
            if (tank == null) continue;
            byte side = SideOf(own, tank.transform.position, TankBand);
            if (tank.isLeaking || tank.ruptured) { state.Flags |= DamageFlags.FuelLeak; state.Leak |= side; }
            if (tank.onFire) { state.Flags |= DamageFlags.Fire; state.Fire |= side; }
        }
        if (aircraft.partDamageTracker != null) state.DetachedRatio = aircraft.partDamageTracker.GetDetachedRatio();
        if (state.DetachedRatio > 0f) state.WingLoss = LostWings(aircraft);
        frame.Damage = state;
    }

    public void Release() => Swap(null);

    private byte LostWings(Aircraft aircraft)
    {
        List<UnitPart> parts = aircraft.partLookup;
        byte mask = 0;
        for (int i = 0; parts != null && i < parts.Count && i < partX.Length; i++)
        {
            UnitPart part = parts[i];
            if (part == null || Math.Abs(partX[i]) < WingBand || !part.IsDetached()) continue;
            mask |= partX[i] < 0f ? (byte)ZoneSide.Left : (byte)ZoneSide.Right;
        }
        return mask;
    }

    private static byte SideOf(Transform own, Vector3 world, float band) => SystemsMath.SideOf(own.InverseTransformPoint(world).x, band);

    private void Swap(Aircraft aircraft)
    {
        for (int i = 0; i < engines.Count; i++)
        {
            if (engines[i] == null) continue;
            engines[i].OnEngineDamage -= OnDamage;
            if (disabled[i] != null) engines[i].OnEngineDisable -= disabled[i];
            disabled[i] = null;
        }
        engines.Clear();
        if (aircraft != watched)
        {
            engineDamaged = false;
            enginesOut = 0;
            Array.Clear(engineOut, 0, engineOut.Length);
            partX = Array.Empty<float>();
            Rotary = false;
        }
        watched = aircraft;
        engineCount = aircraft != null ? aircraft.engineStates.Count : 0;
        if (aircraft == null) return;
        foreach (IEngine engine in aircraft.engineStates)
        {
            if (engine == null || engines.Count >= MaxEngines) continue;
            int index = engines.Count;
            engine.OnEngineDamage += OnDamage;
            disabled[index] = () => { engineOut[index] = true; enginesOut++; };
            engine.OnEngineDisable += disabled[index];
            engineSide[index] = SideOf(aircraft.transform, engine.transform.position, EngineBand);
            engines.Add(engine);
        }
        if (partX.Length == 0)
        {
            List<UnitPart> parts = aircraft.partLookup;
            partX = new float[parts != null ? parts.Count : 0];
            for (int i = 0; i < partX.Length; i++)
                partX[i] = parts[i] != null ? aircraft.transform.InverseTransformPoint(parts[i].transform.position).x : 0f;
            Rotary = AircraftParts.First<RotorShaft>(aircraft) != null;
        }
    }

    private void OnDamage() => engineDamaged = true;
}

/// <summary>Works out fuel endurance, the bingo and joker levels, and the way to the nearest friendly airbase with a landing runway, for the HUD.</summary>
internal sealed class FuelWatch
{
    private const float FieldSeconds = 1f;

    private readonly FuelEndurance endurance = new FuelEndurance();
    private Aircraft watched;
    private float lastTime = float.NaN, nextField;
    private Airbase field, namedField;

    internal Airbase Field => field;
    private string fieldName;

    public void Read(Aircraft aircraft, BoardFrame frame)
    {
        frame.Fuel = default;
        if (aircraft == null || aircraft.disabled || aircraft.HasEjected())
        {
            Forget();
            return;
        }
        if (aircraft != watched)
        {
            Forget();
            watched = aircraft;
        }
        float now = Time.unscaledTime;
        if (now >= nextField)
        {
            nextField = now + FieldSeconds;
            field = NearestField(aircraft);
            if (field != namedField)
            {
                namedField = field;
                fieldName = field != null ? MfdAirbaseFormatter.Format(field).ToUpperInvariant() : null;
            }
        }
        float distance = float.NaN, relative = 0f, bearing = 0f;
        if (field != null && field.center != null)
        {
            Vector3 to = field.center.position - aircraft.transform.position, nose = aircraft.transform.forward;
            distance = to.magnitude;
            bearing = (Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg % 360f + 360f) % 360f;

            relative = (((Mathf.Atan2(to.x, to.z) - Mathf.Atan2(nose.x, nose.z)) * Mathf.Rad2Deg) % 360f + 360f) % 360f;
        }

        float game = Time.time;
        float dt = float.IsNaN(lastTime) ? 0f : Mathf.Min(game - lastTime, 1f);
        lastTime = game;
        float level = AircraftReadout.Fuel(aircraft);

        bool afterburner = (aircraft.GetInputs()?.throttle ?? 0f) >= 0.9f;
        endurance.Update(level, distance, CruiseSpeed(aircraft), dt, afterburner);

        frame.Fuel = new FuelState
        {
            Valid = true,
            Level = level,
            EnduranceS = endurance.EnduranceSeconds,
            Bingo = endurance.Bingo,
            Joker = endurance.Joker,
            Field = fieldName,
            FieldM = distance,
            FieldRelDeg = relative,
            FieldBearingDeg = bearing,
            HasNeed = endurance.HasNeed,
            Need = endurance.Need,
            Tone = FuelEndurance.Tone(level, endurance.Bingo, endurance.Joker),
        };
    }

    public void Release() => Forget();

    private void Forget()
    {
        watched = null;
        field = namedField = null;
        fieldName = null;
        lastTime = float.NaN;
        nextField = 0f;
        endurance.Reset();
    }

    private static float CruiseSpeed(Aircraft aircraft)
    {
        AircraftParameters p = aircraft.GetAircraftParameters();
        if (p == null) return 200f;
        if (p.PIDReferenceAirspeed > 20f) return p.PIDReferenceAirspeed;
        return p.maxSpeed > 20f ? 0.6f * p.maxSpeed : 200f;
    }

    private static Airbase NearestField(Aircraft aircraft)
    {
        if (aircraft.NetworkHQ == null) return null;
        var query = new RunwayQuery { RunwayType = RunwayQueryType.Landing, MinSize = 0f, LandingSpeed = 0f, TailHook = false };
        return aircraft.NetworkHQ.GetNearestAirbase(aircraft.transform.position, query);
    }
}

/// <summary>Keeps the list of your own missiles still flying, reports each launch, and gives the HUD the nearest ones with target and range.</summary>
internal sealed class MissileTracker
{
    private const int MaxLive = 32;


    private readonly List<Missile> live = new List<Missile>(8);
    private Aircraft subscribed;

    public event Action<Missile> Launched;

    public IReadOnlyList<Missile> Missiles => live;

    public bool IsLive(int instanceId)
    {
        for (int i = 0; i < live.Count; i++)
            if (live[i] != null && !live[i].disabled && live[i].GetInstanceID() == instanceId) return true;
        return false;
    }

    public int Read(Aircraft own, List<MissileTrack> into)
    {
        into.Clear();
        if (own != subscribed) Swap(own);
        for (int i = live.Count - 1; i >= 0; i--)
            if (live[i] == null || live[i].disabled) live.RemoveAt(i);
        if (own == null || own.disabled) return 0;
        Vector3 ownPos = own.transform.position;

        ulong taken = 0;
        int shown = 0;
        while (shown < MissileTracks.MaxShown && shown < live.Count)
        {
            int best = -1;
            float bestSqr = float.MaxValue;
            for (int i = 0; i < live.Count; i++)
            {
                if ((taken & (1UL << i)) != 0) continue;
                float d = (live[i].transform.position - ownPos).sqrMagnitude;
                if (d < bestSqr) { bestSqr = d; best = i; }
            }
            if (best < 0) break;
            taken |= 1UL << best;
            into.Add(TrackOf(live[best], ownPos));
            shown++;
        }
        return shown;
    }

    public void Release() => Swap(null);

    private void Swap(Aircraft own)
    {
        if (subscribed != null)
        {
            subscribed.onRegisterMissile -= OnRegister;
            subscribed.onDeregisterMissile -= OnDeregister;
        }
        live.Clear();
        subscribed = own;
        if (own == null) return;
        own.onRegisterMissile += OnRegister;
        own.onDeregisterMissile += OnDeregister;

        List<Unit> all = UnitRegistry.allUnits;
        for (int i = 0; all != null && i < all.Count; i++)
            if (all[i] is Missile m && m.owner == own && !m.disabled && live.Count < MaxLive) live.Add(m);
    }

    private void OnRegister(Missile missile)
    {
        if (missile == null) return;
        if (live.Count < MaxLive && !live.Contains(missile)) live.Add(missile);

        try { Launched?.Invoke(missile); }
        catch (Exception e) { PatchGuard.Report("Hud.MissileLaunched", e); }
    }

    private void OnDeregister(Missile missile) => live.Remove(missile);

    private static MissileTrack TrackOf(Missile m, Vector3 ownPos)
    {
        Vector3 mPos = m.transform.position;
        Unit target = m.target;
        bool hasTarget = target != null && !target.disabled;
        WeaponInfo info;
        try { info = m.GetWeaponInfo(); }
        catch (Exception ex) { ModLog.WarnOnce("Hud.MissileTracker.WeaponInfo", ex); info = null; }
        string name = info != null && !string.IsNullOrEmpty(info.shortName) ? info.shortName
            : info != null && !string.IsNullOrEmpty(info.weaponName) ? info.weaponName : "MSL";
        string targetName = hasTarget && target.definition != null && !string.IsNullOrEmpty(target.definition.unitName)
            ? target.definition.unitName : hasTarget ? "TGT" : string.Empty;
        return new MissileTrack
        {
            Id = m.GetInstanceID(),
            Name = name,
            OwnM = Vector3.Distance(ownPos, mPos),
            TargetM = hasTarget ? Vector3.Distance(mPos, target.transform.position) : float.NaN,
            HasTarget = hasTarget,
            TargetName = targetName,
            AgeS = m.timeSinceSpawn,
        };
    }
}

/// <summary>
/// Tracks enemy missiles coming at you and radars that lock or sweep you, from the game's missile and radar warnings, for
/// the HUD's alerts and threat page.
/// </summary>
internal sealed class ThreatWatch
{
    // 16 radar records so a busy sky (WarBox runs ~14) doesn't evict and re-add them, which re-dated each one as fresh and kept the RWR page on its 20 Hz animation path.
    private const int MaxKnown = 16, MaxEmitters = 16, TrailSamples = 10;
    private const float TrailStepS = 0.22f;

    private sealed class Inbound
    {
        public Missile Ref;
        public int Number, Side;
        public float Since, DefeatedAt = float.NaN;
        public string Seeker;
        public ThreatSeeker Class;
        public readonly TrailRing Trail = new TrailRing(TrailSamples, 3, TrailStepS);
        public readonly float[] TrailOut = new float[TrailSamples * 3];
        public bool Defeated => !float.IsNaN(DefeatedAt);
    }

    private struct EmitterRec
    {
        public Unit Unit;
        public string Name;
        public float LockAt, SpikeAt, Since;
        public bool Active, IsLock, Held;
    }

    private Aircraft subscribed;
    private MissileWarning warning;
    private readonly List<Inbound> tracks = new List<Inbound>(8);
    private readonly EmitterRec[] emitters = new EmitterRec[MaxEmitters];
    private readonly float[] emitterRange = new float[MaxEmitters];
    private int emitterCount, counter;

    /// <summary>Bumps when a missile appears or goes, or a new lock starts, so the board can read at once instead of on its 10 Hz beat.</summary>
    public int Version { get; private set; }
    private Unit lockEmitter, spikeEmitter;
    private float lastLock = float.NegativeInfinity, lastSpike = float.NegativeInfinity;
    private float lockSince, spikeSince;

    public const float Hold = HudThreats.ContactHoldS;

    public ThreatPicture Read(Aircraft aircraft, BoardFrame frame)
    {
        if (aircraft != subscribed) Swap(aircraft);
        frame.ContactCount = 0;
        frame.InboundMask = 0;
        ThreatPicture t = ThreatPicture.Clear;
        if (aircraft == null) return t;
        float now = Time.unscaledTime;
        Vector3 ownPos = aircraft.transform.position;
        Vector3 ownVelocity = aircraft.rb != null ? aircraft.rb.linearVelocity : Vector3.zero;

        int count = 0;
        Prune(now);
        for (int i = 0; i < tracks.Count; i++)
        {
            Inbound k = tracks[i];
            if (k.Defeated) continue;
            ThreatContact c = MissileContact(k.Ref, aircraft, ownPos, ownVelocity, now - k.Since);
            count++;
            frame.InboundMask |= HudCm.SeekerMask(c.Seeker);
            frame.ContactCount = ThreatRank.Insert(frame.Contacts, frame.ContactCount, c);
        }
        if (now - lastLock < HudThreats.LockHold && lockEmitter != null && !lockEmitter.disabled)
            frame.ContactCount = ThreatRank.Insert(frame.Contacts, frame.ContactCount,
                EmitterContact(ThreatKind.Lock, lockEmitter, aircraft, ownPos, now - lockSince));
        if (now - lastSpike < HudThreats.SpikeHold && spikeEmitter != null && !spikeEmitter.disabled)
            frame.ContactCount = ThreatRank.Insert(frame.Contacts, frame.ContactCount,
                EmitterContact(ThreatKind.Spike, spikeEmitter, aircraft, ownPos, now - spikeSince));

        t.Missiles = count;
        t.SinceLock = now - lastLock;
        t.SinceSpike = now - lastSpike;
        if (frame.ContactCount > 0)
        {
            ThreatContact top = frame.Contacts[0];
            t.HasBearing = true;
            t.BearingDeg = top.BearingDeg;
            t.ElevationDeg = top.ElevationDeg;
            t.BearingIsMissile = top.Kind == ThreatKind.Missile;
        }
        return t;
    }

    private void Prune(float now)
    {
        for (int i = tracks.Count - 1; i >= 0; i--)
        {
            Inbound k = tracks[i];
            if (k.Ref == null || k.Ref.disabled || (k.Defeated && now - k.DefeatedAt > ThreatMath.GhostS)) tracks.RemoveAt(i);
        }
    }

    public void Fill(Aircraft aircraft, float now, ThreatMissile[] missiles, out int missileCount, ThreatEmitter[] into, out int emitterOut)
    {
        missileCount = emitterOut = 0;
        if (aircraft == null || aircraft != subscribed) return;
        Prune(now);
        Transform own = aircraft.transform;
        Vector3 ownVelocity = aircraft.rb != null ? aircraft.rb.linearVelocity : Vector3.zero;
        for (int i = 0; i < tracks.Count && missileCount < missiles.Length; i++)
        {
            Inbound k = tracks[i];
            Missile m = k.Ref;
            if (m == null || m.disabled) continue;
            Vector3 rel = m.transform.position - own.position;
            float range = rel.magnitude, bearing = Bearing(own, rel);
            Vector3 velocity = m.rb != null ? m.rb.linearVelocity : Vector3.zero;
            float closure = range > 1f ? -Vector3.Dot(velocity - ownVelocity, rel / range) : float.NaN;
            float tti = Tti(range, closure, velocity.magnitude);
            if (!k.Defeated) k.Side = ThreatMath.BeamSide(bearing, k.Side);
            k.Trail.Add(now, bearing, tti, range);
            int n = k.Trail.CopyTo(k.TrailOut);
            missiles[missileCount++] = new ThreatMissile
            {
                Id = m.GetInstanceID(), Number = k.Number, Seeker = k.Seeker, Class = k.Class, Live = !k.Defeated,
                Locked = m.seekerMode == Missile.SeekerMode.activeLock, BearingDeg = bearing, RangeM = range, ClosureMps = closure, TtiS = tti,
                AgeS = now - k.Since, DefeatedS = k.Defeated ? now - k.DefeatedAt : 0f, BeamSide = k.Defeated ? 0 : k.Side, Trail = k.TrailOut, TrailCount = n,
            };
        }

        for (int i = emitterCount - 1; i >= 0; i--)
        {
            ref EmitterRec e = ref emitters[i];

            bool locked = now - e.LockAt < HudThreats.LockHold, spiked = now - e.SpikeAt < HudThreats.SpikeHold;
            if (e.Unit == null || e.Unit.disabled || !HudThreats.Retained(now, e.LockAt, e.SpikeAt, Hold)) { emitters[i] = emitters[--emitterCount]; emitters[emitterCount] = default; continue; }
            if (!e.Active || e.IsLock != locked) { e.Since = now; e.Active = true; e.IsLock = locked; }
            e.Held = !locked && !spiked;
        }
        for (int i = 0; i < emitterCount; i++) emitterRange[i] = (emitters[i].Unit.transform.position - own.position).sqrMagnitude;
        // The scope gets the records that matter most: locks first, then the nearest.
        int taken = 0;
        while (emitterOut < into.Length && emitterOut < emitterCount)
        {
            int best = -1;
            for (int i = 0; i < emitterCount; i++)
                if ((taken & (1 << i)) == 0 && (best < 0 || (emitters[i].IsLock != emitters[best].IsLock ? emitters[i].IsLock : emitterRange[i] < emitterRange[best]))) best = i;
            taken |= 1 << best;
            EmitterRec e = emitters[best];
            Vector3 rel = e.Unit.transform.position - own.position;
            into[emitterOut++] = new ThreatEmitter { Id = e.Unit.GetInstanceID(), Name = e.Name, Lock = e.IsLock, Held = e.Held, BearingDeg = Bearing(own, rel), RangeM = rel.magnitude, AgeS = now - e.Since };
        }
    }

    public int LiveMissiles(Missile[] into, int[] numbers)
    {
        int n = 0;
        for (int i = 0; i < tracks.Count && n < into.Length; i++)
        {
            Inbound k = tracks[i];
            if (k.Defeated || k.Ref == null || k.Ref.disabled) continue;
            into[n] = k.Ref;
            numbers[n++] = k.Number;
        }
        return n;
    }

    public bool TryLock(float now, out Unit emitter, out string name)
    {
        emitter = now - lastLock < HudThreats.LockHold && lockEmitter != null && !lockEmitter.disabled ? lockEmitter : null;
        name = emitter != null ? NameOf(emitter) : null;
        return emitter != null;
    }

    private static float Bearing(Transform own, Vector3 rel)
    {
        Vector3 f = own.forward;
        float heading = Mathf.Atan2(f.x, f.z);
        return Scalar.Wrap360((Mathf.Atan2(rel.x, rel.z) - heading) * Mathf.Rad2Deg);
    }

    internal static float Tti(float range, float closure, float speed)
    {
        float t = ThreatRank.Tti(range, closure);
        return !float.IsNaN(t) ? t : range / Mathf.Max(speed, ThreatRank.MinClosureMps);
    }

    private static ThreatContact MissileContact(Missile m, Aircraft own, Vector3 ownPos, Vector3 ownVelocity, float age)
    {
        Vector3 rel = m.transform.position - ownPos;
        float range = rel.magnitude;

        float closure = range > 1f && m.rb != null ? -Vector3.Dot(m.rb.linearVelocity - ownVelocity, rel / range) : float.NaN;
        string seeker;
        try { seeker = m.GetSeekerType() ?? ""; }
        catch (Exception ex) { ModLog.WarnOnce("Hud.ThreatWatch.MissileSeeker", ex); seeker = ""; }
        WeaponInfo info = m.GetWeaponInfo();
        var c = new ThreatContact
        {
            Kind = ThreatKind.Missile,
            Name = info != null && !string.IsNullOrEmpty(info.shortName) ? info.shortName : "",
            Seeker = seeker,
            Locked = m.seekerMode == Missile.SeekerMode.activeLock,
            RangeM = range,
            ClosureMps = closure,
            TtiS = ThreatRank.Tti(range, closure),
            AgeS = age,
        };
        Locate(own, m.transform.position, ref c);
        return c;
    }

    private static ThreatContact EmitterContact(ThreatKind kind, Unit emitter, Aircraft own, Vector3 ownPos, float age)
    {
        var c = new ThreatContact
        {
            Kind = kind,
            Name = NameOf(emitter),
            Seeker = "",
            RangeM = Vector3.Distance(emitter.transform.position, ownPos),
            ClosureMps = float.NaN,
            TtiS = float.NaN,
            AgeS = age,
        };
        Locate(own, emitter.transform.position, ref c);
        return c;
    }

    private static string NameOf(Unit emitter) =>
        emitter.definition != null && !string.IsNullOrEmpty(emitter.definition.unitName) ? emitter.definition.unitName : emitter.unitName ?? "";

    private static void Locate(Aircraft own, Vector3 world, ref ThreatContact c)
    {
        Vector3 local = own.transform.InverseTransformPoint(world);
        HudThreats.Clock(local.x, local.y, local.z, out c.BearingDeg, out c.ElevationDeg);
    }

    private void Swap(Aircraft aircraft)
    {
        if (subscribed != null) subscribed.onRadarWarning -= OnRadarWarning;
        if (warning != null)
        {
            warning.onMissileWarning -= OnMissileKnown;
            warning.offMissileWarning -= OnMissileGone;
        }
        subscribed = aircraft;
        warning = aircraft != null ? aircraft.GetMissileWarningSystem() : null;
        if (warning == null && aircraft != null) warning = aircraft.GetComponent<MissileWarning>();
        lockEmitter = spikeEmitter = null;
        lastLock = lastSpike = float.NegativeInfinity;
        tracks.Clear();
        counter = 0;
        System.Array.Clear(emitters, 0, emitters.Length);
        emitterCount = 0;
        if (aircraft != null) aircraft.onRadarWarning += OnRadarWarning;
        if (warning == null) return;
        warning.onMissileWarning += OnMissileKnown;
        warning.offMissileWarning += OnMissileGone;

        List<Missile> existing = warning.knownMissiles;
        for (int i = 0; existing != null && i < existing.Count; i++) AddKnown(existing[i], Time.unscaledTime);
    }

    private void AddKnown(Missile missile, float now)
    {
        if (missile == null || tracks.Count >= MaxKnown) return;

        for (int i = 0; i < tracks.Count; i++) if (ReferenceEquals(tracks[i].Ref, missile)) { tracks[i].DefeatedAt = float.NaN; return; }
        string seeker;
        try { seeker = missile.GetSeekerType() ?? ""; }
        catch (Exception ex) { ModLog.WarnOnce("Hud.ThreatWatch.KnownSeeker", ex); seeker = ""; }
        tracks.Add(new Inbound { Ref = missile, Number = ++counter, Since = now, Seeker = seeker, Class = ThreatMath.ClassOf(seeker) });
        Version++;
    }

    private void OnMissileKnown(MissileWarning.OnMissileWarning e) => AddKnown(e.missile, Time.unscaledTime);

    private void OnMissileGone(MissileWarning.OffMissileWarning e)
    {
        for (int i = 0; i < tracks.Count; i++)
        {
            if (!ReferenceEquals(tracks[i].Ref, e.missile)) continue;
            if (e.missile == null || e.missile.disabled) tracks.RemoveAt(i);
            else if (!tracks[i].Defeated) tracks[i].DefeatedAt = Time.unscaledTime;
            Version++;
            return;
        }
    }

    private void OnRadarWarning(Aircraft.OnRadarWarning e)
    {
        if (e.emitter == null || e.emitter is Missile) return;
        float now = Time.unscaledTime;
        if (e.isTarget)
        {
            if (now - lastLock > HudThreats.LockHold) { lockSince = now; Version++; }
            lastLock = now;
            lockEmitter = e.emitter;
        }
        else
        {
            if (now - lastSpike > HudThreats.SpikeHold) spikeSince = now;
            lastSpike = now;
            spikeEmitter = e.emitter;
        }
        Note(e.emitter, e.isTarget, now);
    }

    private void Note(Unit unit, bool locked, float now)
    {
        int at = -1;
        for (int i = 0; i < emitterCount && at < 0; i++) if (ReferenceEquals(emitters[i].Unit, unit)) at = i;
        if (at < 0)
        {
            if (emitterCount == MaxEmitters)
            {
                at = 0;
                for (int i = 1; i < emitterCount; i++) if (System.Math.Max(emitters[i].LockAt, emitters[i].SpikeAt) < System.Math.Max(emitters[at].LockAt, emitters[at].SpikeAt)) at = i;
            }
            else at = emitterCount++;
            emitters[at] = new EmitterRec { Unit = unit, Name = NameOf(unit).ToUpperInvariant(), LockAt = float.NegativeInfinity, SpikeAt = float.NegativeInfinity };
        }
        if (locked) emitters[at].LockAt = now; else emitters[at].SpikeAt = now;
    }

    public void Release() => Swap(null);
}

/// <summary>Tints the game's unit markers by distance in third person, but leaves a radar that is locking you in its normal colour.</summary>
internal static class MarkerInk
{
    private sealed class Ink
    {
        public Color Base, Written;
        public bool Wrote;
    }

    private static readonly ConditionalWeakTable<HUDUnitMarker, Ink> Table = new ConditionalWeakTable<HUDUnitMarker, Ink>();
    private static readonly ConditionalWeakTable<HUDUnitMarker, Ink>.CreateValueCallback Make =
        m => new Ink { Base = m.image != null ? m.image.color : Color.white };

    private const int MaxLocks = 8;
    private static readonly Unit[] lockUnits = new Unit[MaxLocks];
    private static readonly float[] lockAt = new float[MaxLocks];
    private static float lastLock = float.NegativeInfinity;
    private static Aircraft watched;

    public static void Capture(HUDUnitMarker marker)
    {
        if (marker == null || marker.image == null) return;
        Ink ink = Table.GetValue(marker, Make);
        ink.Base = ink.Written = marker.image.color;
        ink.Wrote = true;
    }

    public static void Watch(Aircraft aircraft)
    {
        if (ReferenceEquals(watched, aircraft)) return;
        if (watched != null) watched.onRadarWarning -= OnRadarWarning;
        System.Array.Clear(lockUnits, 0, MaxLocks);
        lastLock = float.NegativeInfinity;
        watched = aircraft;
        if (aircraft != null) aircraft.onRadarWarning += OnRadarWarning;
    }

    public static void Apply(HUDUnitMarker marker, FactionHQ hq, GlobalPosition view, float jam)
    {
        Image image = marker.image;
        if (jam > 0f || image == null || !image.enabled || marker.selected || marker.fresh || marker.unit == null ||
            marker.flashing || marker.hidden) return;
        Ink ink = Table.GetValue(marker, Make);
        Color now = image.color;
        if (ink.Wrote && (now.r != ink.Written.r || now.g != ink.Written.g || now.b != ink.Written.b))
            ink.Base = new Color(now.r, now.g, now.b, ink.Base.a);

        Color target = ink.Base;
        if (!LockingUs(marker.unit))
        {
            GlobalPosition known = marker.unit.GlobalPosition();
            if (marker.outdated && (hq == null || !hq.TryGetKnownPosition(marker.unit, out known))) return;
            float metres = FastMath.Distance(view, known);
            if (HudInk.RangeStep(metres) != 0)
            {
                Rgba r = HudInk.Range(new Rgba(target.r, target.g, target.b, target.a), metres);
                target = new Color(r.R, r.G, r.B, r.A);
            }
        }
        image.color = target;
        ink.Written = target;
        ink.Wrote = true;
    }

    private static bool LockingUs(Unit unit)
    {
        float now = Time.unscaledTime;
        if (now - lastLock >= HudThreats.LockHold) return false;
        for (int i = 0; i < MaxLocks; i++)
            if (ReferenceEquals(lockUnits[i], unit) && now - lockAt[i] < HudThreats.LockHold) return true;
        return false;
    }

    private static void OnRadarWarning(Aircraft.OnRadarWarning e)
    {
        if (!e.isTarget || e.emitter == null || e.emitter is Missile) return;
        float now = Time.unscaledTime;
        int slot = -1, oldest = 0;
        for (int i = 0; i < MaxLocks; i++)
        {
            if (ReferenceEquals(lockUnits[i], e.emitter)) { slot = i; break; }
            if (lockAt[i] < lockAt[oldest]) oldest = i;
        }
        if (slot < 0) slot = oldest;
        lockUnits[slot] = e.emitter;
        lockAt[slot] = now;
        lastLock = now;
    }
}

internal sealed class TargetReadout
{
    private Unit target, named;
    private float lastRange, lastTime;
    private string name;

    public bool Read(Aircraft aircraft, out Unit unit, out float range, out float closure)
    {
        unit = null;
        range = closure = float.NaN;
        if (aircraft == null || aircraft.weaponManager == null) { target = null; return false; }
        var targets = aircraft.weaponManager.GetTargetList();
        if (targets == null || targets.Count == 0 || targets[0] == null) { target = null; return false; }
        unit = targets[0];
        range = Vector3.Distance(aircraft.transform.position, unit.transform.position);
        float now = Time.unscaledTime;
        if (ReferenceEquals(unit, target) && now > lastTime + 0.05f) closure = (lastRange - range) / (now - lastTime);
        target = unit;
        lastRange = range;
        lastTime = now;
        return true;
    }

    public static float Aspect(Aircraft own, Unit unit)
    {
        if (own == null || !(unit is Aircraft target)) return float.NaN;
        Vector3 toUs = own.transform.position - target.transform.position;
        toUs.y = 0f;
        Vector3 tail = -target.transform.forward;
        tail.y = 0f;
        if (toUs.sqrMagnitude < 1f || tail.sqrMagnitude < 1e-4f) return float.NaN;
        float angle = Vector3.Angle(tail, toUs);
        return Vector3.Cross(tail, toUs).y > 0f ? -angle : angle;
    }

    public string NameOf(Unit unit)
    {
        if (unit == null) return null;
        if (!ReferenceEquals(unit, named))
        {
            named = unit;
            name = unit.definition != null && !string.IsNullOrEmpty(unit.definition.unitName) ? unit.definition.unitName.ToUpperInvariant() : "TGT";
        }
        return name;
    }

    public void Release()
    {
        target = named = null;
        name = null;
    }
}
