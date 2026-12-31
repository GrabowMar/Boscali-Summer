using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;

namespace BoscaliSummer.Core.Ai.Strategic;

internal readonly struct UnitProfile
{
    public readonly AirDefenceProfile Air;
    public readonly ForceRole Role;
    public readonly bool HasWeapon;

    public UnitProfile(AirDefenceProfile air, ForceRole role, bool hasWeapon)
    {
        Air = air;
        Role = role;
        HasWeapon = hasWeapon;
    }
}

/// <summary>
/// Cache by unit type of what a game unit can do: its anti-air reach, its battlefield role (tank, truck, artillery) and
/// whether it is armed; read once from its weapons, radar and definition.
/// </summary>
internal sealed class UnitProfiles
{
    public const int Capacity = 256;
    private const int MaximumStations = 16;

    private readonly Dictionary<UnitDefinition, short> lookup = new Dictionary<UnitDefinition, short>(Capacity);
    private readonly UnitProfile[] profiles = new UnitProfile[Capacity];
    private readonly StationSample[] stations = new StationSample[MaximumStations];
    private int count;
    private bool fullLogged;

    public UnitProfile this[short index] => profiles[index];

    public static UnitClass ClassOf(Unit unit)
    {
        if (unit is Missile) return UnitClass.Missile;
        if (unit is Aircraft) return UnitClass.Aircraft;
        if (unit is GroundVehicle) return UnitClass.GroundVehicle;
        if (unit is Ship) return UnitClass.Ship;
        if (unit is Building) return UnitClass.Building;
        return UnitClass.Other;
    }

    public short IndexOf(Unit unit)
    {
        UnitDefinition definition = unit != null ? unit.definition : null;
        if (definition == null) return -1;
        if (lookup.TryGetValue(definition, out short known)) return known;
        if (count >= Capacity)
        {
            if (!fullLogged)
            {
                fullLogged = true;
                Plugin.Logger?.LogWarning("Intel: more than " + Capacity + " unit types seen; later types read as unknown.");
            }
            return -1;
        }
        profiles[count] = Read(unit, definition);
        short index = (short)count++;
        lookup.Add(definition, index);
        return index;
    }

    public void Clear()
    {
        lookup.Clear();
        count = 0;
        fullLogged = false;
    }

    private UnitProfile Read(Unit unit, UnitDefinition definition)
    {
        int n = 0;
        bool weapon = false;
        List<WeaponStation> list = unit.weaponStations;
        if (list != null)
        {
            for (int i = 0; i < list.Count && n < MaximumStations; i++)
            {
                WeaponStation station = list[i];
                WeaponInfo info = station != null ? station.WeaponInfo : null;
                if (info == null) continue;
                weapon = true;
                TargetRequirements requirements = info.targetRequirements;
                stations[n++] = new StationSample(info.effectiveness.antiAir, requirements.maxRange,
                    requirements.minAltitude, requirements.maxAltitude, requirements.minIR, requirements.minRadar,
                    info.gun, info.jammer);
            }
        }

        bool emitter = unit.radar is Radar && definition.typeIdentity.radar > 0f;
        AirDefenceProfile air = AirDefenceProfile.Build(stations, n, emitter);
        ForceRole role = ForceRoles.Classify(definition.code, ClassOf(unit) == UnitClass.Building,
            definition.roleIdentity.antiSurface, definition.roleIdentity.antiAir);
        return new UnitProfile(air, role, weapon);
    }
}

internal static class PreWarSeeder
{
    /// <summary>Looks at the units from one list index up to another.</summary>
    public static int Seed(FactionPicture[] pictures, int pictureCount, UnitProfiles profiles, float level, int from, int to)
    {
        List<Unit> all = UnitRegistry.allUnits;
        int seeded = 0;
        for (int i = from; i < to; i++)
        {
            Unit unit = all[i];
            if (unit == null || unit.disabled) continue;
            FactionHQ owner = unit.NetworkHQ;
            if (owner == null || owner.faction == null ||
                FactionHelper.EmptyOrNoFactionOrNeutral(owner.faction.factionName))
                continue;
            UnitClass unitClass = UnitProfiles.ClassOf(unit);
            bool isStatic = FactionPicture.IsStatic(unit, unitClass);
            bool missionPlaced = unit.SavedUnit != null || !string.IsNullOrEmpty(unit.UniqueName);
            if (!missionPlaced || !isStatic) continue;
            short index = profiles.IndexOf(unit);
            if (index < 0 || !PreWarRules.Qualifies(missionPlaced, isStatic, unitClass, profiles[index].Air.IsAirDefence))
                continue;
            GlobalPosition at = unit.GlobalPosition();
            for (int p = 0; p < pictureCount; p++)
            {
                FactionPicture picture = pictures[p];
                if (picture.PreWarSeeded || picture.Hq == null || ReferenceEquals(picture.Hq, owner)) continue;
                picture.SeedPreWar(unit.persistentID.Id, at.x, at.z, unitClass, profiles[index].Role, index, level);
                seeded++;
            }
        }
        return seeded;
    }
}

/// <summary>
/// What one faction knows of the enemy: follows its HQ's spotted and forgotten units and seen launches, and rebuilds its
/// list of SAM and gun rings from them.
/// </summary>
internal sealed class FactionPicture
{
    private sealed class PendingRingBuild
    {
        public readonly int Generation;
        public readonly int Count;
        public readonly int Dropped;
        public readonly AirDefenceRing[] Rings;
        public readonly Exception Error;

        public PendingRingBuild(int generation, int count, int dropped, AirDefenceRing[] rings, Exception error)
        {
            Generation = generation;
            Count = count;
            Dropped = dropped;
            Rings = rings;
            Error = error;
        }
    }

    private const int AsyncBuildThreshold = 48;

    private readonly KnownHostileTable known = new KnownHostileTable();
    private readonly ObservationGrid grid = new ObservationGrid();
    private readonly LaunchMemory launches = new LaunchMemory();
    private readonly RingSet ringSet = new RingSet();
    private readonly RingSet workerRingSet = new RingSet();
    private readonly RingInput[] inputs = new RingInput[KnownHostileTable.DefaultCapacity + LaunchMemory.Capacity];
    private readonly RingInput[] workerInputs = new RingInput[KnownHostileTable.DefaultCapacity + LaunchMemory.Capacity];
    private readonly Action<PersistentID> onDiscover;
    private readonly Action<PersistentID> onForget;
    private readonly UnitProfiles profiles;

    private AirDefenceRing[] front = new AirDefenceRing[ThreatPictureLimits.MaximumRings];
    private AirDefenceRing[] back = new AirDefenceRing[ThreatPictureLimits.MaximumRings];
    private AirDefenceRing[] workerOutput = new AirDefenceRing[ThreatPictureLimits.MaximumRings];
    private PendingRingBuild completedBuild;
    private int buildGeneration;
    private int buildInFlight;
    private string name;
    private int expectedTracking;
    private int signature;
    private bool tableFullLogged;
    private bool ringsFullLogged;
    private bool gridFullLogged;
    private bool faultLogged;

    public FactionPicture(UnitProfiles unitProfiles)
    {
        profiles = unitProfiles;
        onDiscover = OnDiscover;
        onForget = OnForget;
    }

    public FactionHQ Hq { get; private set; }
    public int Id { get; private set; }
    public uint Version { get; private set; }
    public bool Ready { get; private set; }
    public bool PreWarSeeded { get; set; }
    public float NextRebuild { get; set; }
    public int RingCount { get; private set; }
    public AirDefenceRing[] Rings => front;
    public KnownHostileTable Known => known;
    public ObservationGrid Grid => grid;

    public static bool IsStatic(Unit unit, UnitClass unitClass)
    {
        if (unitClass == UnitClass.Building) return true;
        return unitClass == UnitClass.GroundVehicle && unit is GroundVehicle vehicle && vehicle.GetHoldPosition();
    }

    public void Attach(FactionHQ hq, float level)
    {
        Detach();
        Hq = hq;
        Id = hq.GetInstanceID();
        name = hq.faction != null ? hq.faction.factionName : "faction " + Id;
        hq.onDiscoverUnit += onDiscover;
        hq.onForgetUnit += onForget;
        Reseed(level);
    }

    public void Detach()
    {
        if (!ReferenceEquals(Hq, null))
        {
            Hq.onDiscoverUnit -= onDiscover;
            Hq.onForgetUnit -= onForget;
        }
        buildGeneration++;
        Interlocked.Exchange(ref completedBuild, null);
        Hq = null;
        Id = 0;
        name = null;
        known.Clear();
        grid.Clear();
        launches.Clear();
        RingCount = 0;
        Version = 0u;
        Ready = false;
        PreWarSeeded = false;
        NextRebuild = 0f;
        expectedTracking = 0;
        signature = 0;
        tableFullLogged = false;
        ringsFullLogged = false;
        gridFullLogged = false;
        faultLogged = false;
    }

    public void Reseed(float level)
    {
        Dictionary<PersistentID, TrackingInfo> database = Hq != null ? Hq.trackingDatabase : null;
        if (database == null) return;
        known.BeginSweep();
        int enumerated = 0;
        foreach (KeyValuePair<PersistentID, TrackingInfo> pair in database)
        {
            if (++enumerated > KnownHostileFilter.MaximumSeedEnumeration) break;
            Admit(pair.Key, pair.Value, level);
        }

        if (enumerated <= KnownHostileFilter.MaximumSeedEnumeration) known.SweepUnseenConfirmed();
        expectedTracking = database.Count;
    }

    public void SeedPreWar(uint id, float x, float z, UnitClass unitClass, ForceRole role, short profile, float level)
    {
        Note(known.Upsert(new KnownHostile
        {
            Id = id,
            X = x,
            Z = z,
            SpottedAt = level,
            Priority = KnownHostileFilter.PriorityAirDefence,
            Static = true,
            Class = unitClass,
            Role = role,
            Profile = profile,
            PreWar = true,
            Confirmed = false,
            Emitting = false,
            DeadSince = float.NaN,
        }));
    }

    public void Rebuild(float level)
    {
        if (Hq == null) return;
        try
        {
            CommitCompletedBuild();
            if (Ready && Volatile.Read(ref buildInFlight) != 0) return;

            Dictionary<PersistentID, TrackingInfo> database = Hq.trackingDatabase;
            if (database != null && KnownHostileFilter.NeedsReseed(expectedTracking, database.Count)) Reseed(level);

            int n = 0;
            known.MarkMoved();
            for (int i = known.Count - 1; i >= 0; i--)
            {
                ref KnownHostile entry = ref known[i];
                Unit unit = null;
                if (entry.Confirmed && database != null &&
                    database.TryGetValue(new PersistentID { Id = entry.Id }, out TrackingInfo info) && info != null)
                {
                    entry.X = info.lastKnownPosition.x;
                    entry.Z = info.lastKnownPosition.z;
                    entry.SpottedAt = info.lastSpottedTime;
                    if (entry.Priority == KnownHostileFilter.PriorityAirDefence) info.TryGetUnit(out unit);
                }
                else if (entry.Priority == KnownHostileFilter.PriorityAirDefence)
                {
                    UnitRegistry.TryGetUnit(new PersistentID { Id = entry.Id }, out unit);
                }

                if (entry.PreWar && !entry.Confirmed && DeadAndSeen(ref entry, unit, level))
                {
                    known.Remove(entry.Id);
                    continue;
                }
                if (entry.Priority != KnownHostileFilter.PriorityAirDefence || entry.Profile < 0) continue;
                bool alive = unit != null && !unit.disabled;

                entry.Emitting = alive && unit.HasRadarEmission();
                if (alive) entry.Static = IsStatic(unit, entry.Class);
                if (n < inputs.Length) inputs[n++] = ToInput(in entry, level);
            }

            launches.Prune(level);
            for (int i = 0; i < launches.Count && n < inputs.Length; i++)
            {
                LaunchEntry launch = launches[i];
                if (known.TryFind(launch.OwnerId, out _)) continue;
                inputs[n++] = new RingInput
                {
                    X = launch.X,
                    Z = launch.Z,
                    MaxRange = launch.MaxRange,
                    MinAltitude = launch.MinAltitude,
                    MaxAltitude = launch.MaxAltitude,
                    Kind = AirDefenceKind.Unknown,
                    OwnRadar = false,
                    Emitting = false,
                    Source = RingSource.Launch,
                    Confirmed = false,
                    AgeSeconds = level - launch.LastLaunch > 0f ? level - launch.LastLaunch : 0f,
                    Stale = false,
                    UnitHash = (int)launch.OwnerId,
                };
            }

            if (Ready && n >= AsyncBuildThreshold && Interlocked.CompareExchange(ref buildInFlight, 1, 0) == 0)
            {
                try
                {
                    Array.Copy(inputs, 0, workerInputs, 0, n);
                    int gen = buildGeneration;
                    int workCount = n;
                    AirDefenceRing[] target = workerOutput;
                    Task.Run(() => RunWorkerBuild(gen, workCount, target));
                    return;
                }
                catch
                {
                    Interlocked.Exchange(ref buildInFlight, 0);
                    throw;
                }
            }

            int count = ringSet.Build(inputs, n, back);
            AirDefenceRing[] swap = front;
            front = back;
            back = swap;
            ApplyRebuiltFront(count, ringSet.Dropped);
        }
        catch (Exception e)
        {
            Fault(e);
        }
    }

    private void CommitCompletedBuild()
    {
        PendingRingBuild done = Interlocked.Exchange(ref completedBuild, null);
        if (done == null || done.Generation != buildGeneration) return;
        if (done.Error != null)
        {
            Fault(done.Error);
            return;
        }
        AirDefenceRing[] previousFront = front;
        front = done.Rings;
        workerOutput = previousFront;
        ApplyRebuiltFront(done.Count, done.Dropped);
    }

    private void ApplyRebuiltFront(int count, int dropped)
    {
        if (dropped > 0 && !ringsFullLogged)
        {
            ringsFullLogged = true;
            Plugin.Logger?.LogWarning("Intel: " + name + " knows more than " + ThreatPictureLimits.MaximumRings +
                               " air-defence rings; gun rings give way first, then IR.");
        }
        if (grid.Overflowed && !gridFullLogged)
        {
            gridFullLogged = true;
            Plugin.Logger?.LogWarning("Intel: " + name + " observation grid is full (" + ObservationGrid.DefaultCapacity +
                               " cells); ground beyond it reads unscouted.");
        }
        RingCount = count;
        int next = Signature(front, count);
        if (!Ready || next != signature)
        {
            signature = next;
            Version++;
        }
        Ready = true;
    }

    private void RunWorkerBuild(int generation, int count, AirDefenceRing[] output)
    {
        PendingRingBuild result;
        try
        {
            int built = workerRingSet.Build(workerInputs, count, output);
            result = new PendingRingBuild(generation, built, workerRingSet.Dropped, output, null);
        }
        catch (Exception ex)
        {
            result = new PendingRingBuild(generation, 0, 0, output, ex);
        }
        Interlocked.Exchange(ref completedBuild, result);
        Interlocked.Exchange(ref buildInFlight, 0);
    }

    private void OnDiscover(PersistentID id)
    {
        expectedTracking++;
        try
        {
            FactionHQ hq = Hq;
            if (hq == null || hq.trackingDatabase == null) return;
            if (hq.trackingDatabase.TryGetValue(id, out TrackingInfo info))
                Admit(id, info, Time.timeSinceLevelLoad);
        }
        catch (Exception e)
        {
            Fault(e);
        }
    }

    private void OnForget(PersistentID id)
    {
        expectedTracking--;
        try
        {
            known.Remove(id.Id);
        }
        catch (Exception e)
        {
            Fault(e);
        }
    }

    private void Admit(PersistentID id, TrackingInfo info, float level)
    {
        if (info == null || !info.TryGetUnit(out Unit unit) || unit == null) return;
        UnitClass unitClass = UnitProfiles.ClassOf(unit);
        if (unitClass == UnitClass.Missile)
        {
            RecordLaunch((Missile)unit, level);
            return;
        }
        if (unitClass == UnitClass.Other) return;
        FactionHQ owner = unit.NetworkHQ;
        if (owner == null || ReferenceEquals(owner, Hq)) return;
        short profileIndex = profiles.IndexOf(unit);
        UnitProfile profile = profileIndex >= 0 ? profiles[profileIndex] : default;
        if (!KnownHostileFilter.Admits(unitClass, profile.HasWeapon || profile.Air.RadarEmitter)) return;
        bool isStatic = IsStatic(unit, unitClass);
        bool airDefence = KnownHostileFilter.IsSurface(unitClass) && profile.Air.IsAirDefence;
        GlobalPosition position = info.lastKnownPosition;
        Note(known.Upsert(new KnownHostile
        {
            Id = id.Id,
            X = position.x,
            Z = position.z,
            SpottedAt = info.lastSpottedTime,
            Priority = KnownHostileFilter.Priority(airDefence, isStatic),
            Static = isStatic,
            Class = unitClass,
            Role = profile.Role,
            Profile = profileIndex,
            PreWar = false,
            Confirmed = true,
            Emitting = false,
            DeadSince = float.NaN,
        }));
    }

    private void RecordLaunch(Missile missile, float level)
    {
        if (!UnitRegistry.TryGetUnit(missile.ownerID, out Unit owner) || owner == null || owner.disabled) return;
        FactionHQ ownerHq = owner.NetworkHQ;
        if (ownerHq == null || ReferenceEquals(ownerHq, Hq)) return;
        UnitClass ownerClass = UnitProfiles.ClassOf(owner);
        if (!KnownHostileFilter.IsSurface(ownerClass)) return;
        WeaponInfo weapon = missile.GetWeaponInfo();
        if (weapon == null) return;
        TargetRequirements requirements = weapon.targetRequirements;
        if (!(weapon.effectiveness.antiAir >= AirDefenceProfile.MinimumAntiAir) ||
            !(requirements.maxAltitude > AirDefenceProfile.MinimumCeiling))
            return;
        GlobalPosition at = owner.GlobalPosition();
        launches.Record(owner.persistentID.Id, at.x, at.z, IsStatic(owner, ownerClass), requirements.maxRange,
            requirements.minAltitude, requirements.maxAltitude, level);
    }

    private bool DeadAndSeen(ref KnownHostile entry, Unit unit, float level)
    {
        if (unit != null && !unit.disabled)
        {
            entry.DeadSince = float.NaN;
            return false;
        }
        if (float.IsNaN(entry.DeadSince)) entry.DeadSince = level;
        return PreWarRules.ShouldDrop(entry.DeadSince, grid.LastStamp(entry.X, entry.Z, 0f));
    }

    private RingInput ToInput(in KnownHostile entry, float level)
    {
        AirDefenceProfile air = profiles[entry.Profile].Air;
        float age = level - entry.SpottedAt > 0f ? level - entry.SpottedAt : 0f;
        RingSource source = entry.PreWar ? RingSource.PreWar : RingSource.Tracked;
        return new RingInput
        {
            X = entry.X,
            Z = entry.Z,
            MaxRange = air.MaxRange,
            MinAltitude = air.MinAltitude,
            MaxAltitude = air.MaxAltitude,
            Kind = air.HasBand ? air.Kind : AirDefenceKind.Sensor,
            OwnRadar = air.RadarEmitter,
            Emitting = entry.Emitting,
            Source = source,
            Confirmed = entry.Confirmed,
            AgeSeconds = age,
            Stale = RingSet.IsStale(source, entry.Static, age),
            UnitHash = (int)entry.Id,
        };
    }

    private void Note(UpsertResult result)
    {
        if ((result != UpsertResult.Evicted && result != UpsertResult.Refused) || tableFullLogged) return;
        tableFullLogged = true;
        Plugin.Logger?.LogWarning("Intel: " + name + " knows more than " + known.Capacity +
                           " hostiles; the oldest static non-air-defence entries give way first.");
    }

    private void Fault(Exception e)
    {
        if (faultLogged) return;
        faultLogged = true;
        Plugin.Logger?.LogError("Intel: " + name + " picture fault (logged once per scene): " + e);
    }

    private static int Signature(AirDefenceRing[] rings, int count)
    {
        unchecked
        {
            int hash = count;
            for (int i = 0; i < count; i++)
            {
                AirDefenceRing ring = rings[i];
                hash = hash * 31 + (int)(ring.X / 100f);
                hash = hash * 31 + (int)(ring.Z / 100f);
                hash = hash * 31 + (int)ring.Kind;
                hash = hash * 31 + (int)ring.Source;
                hash = hash * 31 + ring.Launchers;
                hash = hash * 31 + (ring.Stale ? 1 : 0) + (ring.Confirmed ? 2 : 0) +
                       (ring.Emitting ? 4 : 0) + (ring.RadarGuided ? 8 : 0);
            }
            return hash;
        }
    }
}

/// <summary>
/// Runs the enemy air-defence and scouting intel that HUD, map and AI query; the host keeps every faction's picture up to
/// date, a client only its own side's and only while something asks.
/// </summary>
internal sealed class ThreatPictureService : ITickRunner, ISceneService, IDisposable
{
    private const int MaximumFactions = 8;
    private const float AuthorityInterval = 1f;
    private const float HostRebuildSeconds = 2f;
    private const float ClientRebuildSeconds = 1f;
    private const float ObservationSeconds = 5f;
    private const float DemandWindowSeconds = 2f;
    private const float RebuildStaggerSeconds = 0.25f;
    private const int MaximumObservationUnits = 4096;
    private const int ObservationUnitsPerFrame = 128;
    private const int PreWarUnitsPerFrame = 32;

    public static ThreatPictureService Active { get; private set; }

    private readonly FactionPicture[] pictures = new FactionPicture[MaximumFactions];
    private readonly UnitProfiles profiles = new UnitProfiles();

    private IntelSettings settings;
    private int pictureCount;
    private int rebuildCursor;
    private bool server;
    private bool failed;
    private float nextAuthority;
    private float nextObservation;
    private int observationCursor;
    private float observationLevel;
    // The pre-war pass walks the unit list from this index down; -1 = no pass is running.
    private int preWarCursor = -1;
    private int preWarPictures;
    private int preWarFound;
    private float missionStart = float.NaN;
    private float lastDemand = float.NegativeInfinity;

    public ThreatPictureService() => Active = this;

    public void Configure(IntelSettings config)
    {
        Active = this;
        settings = config;
        for (int i = 0; i < pictures.Length; i++) pictures[i] = new FactionPicture(profiles);
    }

    public void ResetForScene()
    {
        DetachAll();
        profiles.Clear();
        server = false;
        failed = false;
        nextAuthority = 0f;
        nextObservation = 0f;
        observationCursor = 0;
        missionStart = float.NaN;
        lastDemand = float.NegativeInfinity;
    }

    public void Dispose()
    {
        ResetForScene();
        if (ReferenceEquals(Active, this)) Active = null;
    }

    public void Tick(float dt)
    {
        if (settings == null || failed || !MissionManager.IsRunning) return;
        float now = Time.unscaledTime;
        float level = Time.timeSinceLevelLoad;
        try
        {
            if (float.IsNaN(missionStart)) missionStart = level;
            if (now >= nextAuthority)
            {
                nextAuthority = now + AuthorityInterval;
                server = GameAccess.IsServer();
                AttachPictures(level, now);
            }
            if (pictureCount == 0) return;
            if (!server && now - lastDemand > DemandWindowSeconds) return;

            if (level >= missionStart + PreWarRules.SeedDelaySeconds && !AllPreWarSeeded()) SeedPreWar(level);
            if (observationCursor > 0 || now >= nextObservation)
            {
                if (observationCursor == 0) nextObservation = now + ObservationSeconds;
                ObservationPass(level);
            }
            RebuildOneDue(now, level);
        }
        catch (Exception e)
        {
            failed = true;
            DetachAll();
            Plugin.Logger?.LogError("Intel threat picture stopped for this scene: " + e);
        }
    }

    public bool IsReady(int observer)
    {
        FactionPicture picture = Find(observer);
        return picture != null && picture.Ready;
    }

    /// <summary>Changes when <see cref="CopyAirDefence"/> would give something else.</summary>
    public int AirDefenceRevision(int observer)
    {
        FactionPicture picture = Find(observer);
        return picture != null && picture.Ready ? unchecked((int)picture.Version) : 0;
    }

    public int CopyAirDefence(int observer, AirDefenceRing[] into)
    {
        FactionPicture picture = Find(observer);
        if (picture == null || !picture.Ready || into == null) return 0;
        int count = picture.RingCount < into.Length ? picture.RingCount : into.Length;
        Array.Copy(picture.Rings, into, count);
        return count;
    }

    public bool TryGetCoverage(int observer, float x, float z, float agl, out float depthMetres, out int rings)
    {
        depthMetres = float.NaN;
        rings = -1;
        FactionPicture picture = Find(observer);
        if (picture == null || !picture.Ready || !float.IsFinite(x) || !float.IsFinite(z) || !float.IsFinite(agl)) return false;
        RingGeometry.Coverage(picture.Rings, picture.RingCount, x, z, agl, ThreatPictureLimits.AllRingsMask,
            out depthMetres, out rings, out _);
        return true;
    }

    public bool TryGetAreaIntel(int observer, float x, float z, float radius, out AreaIntel intel)
    {
        intel = AreaIntel.Unknown;
        FactionPicture picture = Find(observer);
        if (picture == null || !picture.Ready || !float.IsFinite(x) || !float.IsFinite(z) || !(radius >= 0f)) return false;
        intel = AreaIntelReader.Read(picture.Known, picture.Grid, x, z, radius, Time.timeSinceLevelLoad);
        return true;
    }

    public bool TryGetNearestThreat(
        int observer, float x, float z, float radius, out float atX, out float atZ, out float power)
    {
        atX = atZ = power = 0f;
        FactionPicture picture = Find(observer);
        return picture != null && picture.Ready &&
            AreaIntelReader.TryNearestThreat(picture.Known, x, z, radius, Time.timeSinceLevelLoad, out atX, out atZ, out power);
    }

    /// <summary>This side's own ground strength and the enemy's it knows of, for the war map. False while there is no picture.</summary>
    public bool ReadGround(int observer, ThreatMap into)
    {
        FactionPicture picture = Find(observer);
        if (picture == null || !picture.Ready || into == null) return false;
        into.Clear();
        float level = Time.timeSinceLevelLoad;
        for (int i = 0; i < picture.Known.Count; i++)
        {
            ref KnownHostile entry = ref picture.Known[i];
            if (entry.Class != UnitClass.GroundVehicle && entry.Class != UnitClass.Building) continue;
            into.Add(entry.X, entry.Z, ForceRoles.GroundWeight(entry.Role) * ThreatMap.Memory(entry.Static, level - entry.SpottedAt));
        }
        return true;
    }

    private FactionPicture Find(int observer)
    {
        if (!server) lastDemand = Time.unscaledTime;
        for (int i = 0; i < pictureCount; i++)
            if (pictures[i].Id == observer && pictures[i].Hq != null) return pictures[i];
        return null;
    }

    private void AttachPictures(float level, float now)
    {
        if (server)
        {
            foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
            {
                if (pictureCount >= MaximumFactions) break;
                if (!Eligible(hq) || hq.factionUnits.Count == 0 || IndexOf(hq) >= 0) continue;
                Attach(hq, level, now);
            }
            return;
        }

        if (pictureCount == 0 && now - lastDemand > DemandWindowSeconds) return;
        FactionHQ local = GameManager.GetLocalHQ(out FactionHQ found) ? found : null;
        if (pictureCount > 0 && !ReferenceEquals(pictures[0].Hq, local)) DetachAll();
        if (pictureCount == 0 && Eligible(local)) Attach(local, level, now);
    }

    private static bool Eligible(FactionHQ hq) =>
        hq != null && hq.faction != null && !FactionHelper.EmptyOrNoFactionOrNeutral(hq.faction.factionName);

    private void Attach(FactionHQ hq, float level, float now)
    {
        FactionPicture picture = pictures[pictureCount];
        picture.Attach(hq, level);
        picture.NextRebuild = now + RebuildStaggerSeconds * pictureCount;
        pictureCount++;
    }

    private void DetachAll()
    {
        for (int i = 0; i < pictures.Length; i++) pictures[i]?.Detach();
        pictureCount = 0;
        rebuildCursor = 0;
        preWarCursor = -1;
    }

    private int IndexOf(FactionHQ hq)
    {
        for (int i = 0; i < pictureCount; i++)
            if (ReferenceEquals(pictures[i].Hq, hq)) return i;
        return -1;
    }

    private void RebuildOneDue(float now, float level)
    {
        float interval = server ? HostRebuildSeconds : ClientRebuildSeconds;
        for (int k = 0; k < pictureCount; k++)
        {
            int i = (rebuildCursor + k) % pictureCount;
            FactionPicture picture = pictures[i];
            if (now < picture.NextRebuild) continue;
            picture.NextRebuild = now + interval;
            picture.Rebuild(level);
            rebuildCursor = (i + 1) % pictureCount;
            return;
        }
    }

    private bool AllPreWarSeeded()
    {
        for (int p = 0; p < pictureCount; p++)
            if (!pictures[p].PreWarSeeded) return false;
        return true;
    }

    private void SeedPreWar(float level)
    {
        List<Unit> all = UnitRegistry.allUnits;
        int count = settings.PreWarIntel.Value && all != null ? all.Count : 0;
        if (preWarCursor < 0)
        {
            // A picture that is attached while this pass runs gets a pass of its own.
            preWarPictures = pictureCount;
            preWarFound = 0;
            preWarCursor = count;
        }
        // Down the list: a unit that leaves it between two frames then never moves another one past the cursor unseen.
        int to = System.Math.Min(preWarCursor, count);
        preWarCursor = System.Math.Max(0, to - PreWarUnitsPerFrame);
        preWarFound += PreWarSeeder.Seed(pictures, preWarPictures, profiles, level, preWarCursor, to);
        if (preWarCursor > 0) return;

        preWarCursor = -1;
        for (int p = 0; p < preWarPictures; p++) pictures[p].PreWarSeeded = true;
        if (settings.PreWarIntel.Value)
            Plugin.Logger?.LogInfo("Intel: pre-war intel gave " + preWarFound + " fixed air-defence entries to " +
                            preWarPictures + " faction picture(s).");
    }

    private void ObservationPass(float level)
    {
        if (observationCursor == 0)
        {
            for (int p = 0; p < pictureCount; p++) pictures[p].Grid.BeginPass();
            observationLevel = level;
        }
        List<Unit> all = UnitRegistry.allUnits;
        if (all == null) { observationCursor = 0; return; }
        int limit = all.Count < MaximumObservationUnits ? all.Count : MaximumObservationUnits;
        int end = System.Math.Min(limit, observationCursor + ObservationUnitsPerFrame);
        int start = observationCursor;
        observationCursor = end < limit ? end : 0;
        level = observationLevel;
        for (int i = start; i < end; i++)
        {
            Unit unit = all[i];
            if (unit == null || unit.disabled) continue;
            int p = IndexOf(unit.NetworkHQ);
            if (p < 0) continue;
            float radius = StampRadius(unit);
            if (!(radius > 0f)) continue;
            GlobalPosition at = unit.GlobalPosition();
            pictures[p].Grid.Stamp(at.x, at.z, radius, level);
        }
    }

    private static float StampRadius(Unit unit)
    {
        if (unit is Aircraft) return ObservationGrid.AircraftRadius;
        if (unit is Missile) return 0f;
        if (unit.radar is Radar && unit.definition != null && unit.definition.typeIdentity.radar > 0f)
            return ObservationGrid.RadarRadius;
        return unit is GroundVehicle || unit is Ship ? ObservationGrid.GroundRadius : 0f;
    }
}
