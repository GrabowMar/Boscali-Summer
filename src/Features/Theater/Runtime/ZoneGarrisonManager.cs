using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using UnityEngine;
using UnityEngine.SceneManagement;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain;
using BoscaliSummer.Features.Theater.Visuals;

namespace BoscaliSummer.Features.Theater.Runtime;

/// <summary>
/// The host's garrisons in towns and around bases: puts gun nests on rooftops and respawns them, toughens the buildings
/// below, and runs breaches by landed troops, fortify orders and surrender.
/// </summary>
internal sealed class ZoneGarrisonManager : MonoBehaviour, ISceneService
{
    internal const string NamePrefix = "BoscaliSummer:Garrison:";
    private const int ZoneKeyBase = -1_000_000_000;

    internal static int ZoneKey(int zoneId) => ZoneKeyBase - Mathf.Abs(zoneId);

    private sealed class TownZoneInfo
    {
        public int ZoneId;
        public int Key;
        public string Name;
        public GlobalPosition GlobalCenter;
        public float Radius;
        public FactionHQ Owner;
        public bool Seeded;
    }

    private sealed class PendingCapture
    {
        public Airbase Airbase;
        public FactionHQ Owner;
        public float ExecuteAt;
        public int Attempts;
    }

    private sealed class CaptureJob
    {
        public Airbase Airbase;
        public FactionHQ Owner;
        public int Key;
        public int Tier;
        public int Count;
        public int Generation;
        public string ZoneName;
        public string OwnerName;
        public int Seed;
        public List<GameObject> Candidates;
        public int Next;
        public int Tries;
        public int OccupiedSkips;
        public int RoofSkips;
        public int SpawnSkips;
        public GarrisonRecord Record;
    }

    private sealed class GarrisonRecord
    {
        public FactionHQ Owner;
        public int InitialNests;
        public float SurrenderSeconds;
        public readonly List<Building> Defenses = new List<Building>();
        public readonly List<GameObject> Shells = new List<GameObject>();
    }

    private struct UrbanZone
    {
        public Vector3 Center;
        public float RadiusSq;
        public int Tier;
    }

    private struct VehicleTierCacheEntry
    {
        public int Tier;
        public float ExpiresAt;
    }

    private struct BreachState
    {
        public GameObject Shell;
        public FactionHQ Attacker;
        public int Troops;
        public float CompleteAt;
    }

    private sealed class ShellState
    {
        public GameObject Shell;
        public float BaseHp;
        public float MaxHp;
        public int ShellId;
        public Building Defense;
        public MapBuilding Map;
        public Building ShellBuilding;
        public UnitPart DugoutPart;
        public int Key;
        public int LastStage;
        public int LastCarrierStep = -1;
        public BuildingDefinition Definition;
        public Airbase Airbase;
        public string NameHead;
        public string NameTail;
        public int Spawns = 1;
        public float RespawnAt;
        public bool IsAssault;
        public bool Ignited;
    }

    public static ZoneGarrisonManager Instance { get; private set; }
    /// <summary>The last argument is the side whose strongpoints the news is about.</summary>
    internal static event Action<UrbanSiegeEventKind, string, int, FactionHQ> SiegeEvent;

    internal static void NotifyFloorHeld(string zoneName, int intactNests, FactionHQ defender) =>
        SiegeEvent?.Invoke(UrbanSiegeEventKind.FloorHeld, zoneName, intactNests, defender);

    /// <summary>Client: an event the host raised.</summary>
    internal static void RaiseRemote(UrbanSiegeEventKind kind, string zoneName, int remaining, FactionHQ defender) =>
        SiegeEvent?.Invoke(kind, zoneName, remaining, defender);

    private UrbanCombatSettings urban;
    private DiagnosticSettings diagnostics;
    private static UrbanCombatSettings Urban => Instance != null ? Instance.urban : null;
    private static DiagnosticSettings Diagnostics => Instance != null ? Instance.diagnostics : null;

    private readonly List<PendingCapture> pending = new List<PendingCapture>();
    private readonly Queue<Airbase> airDefenseQueue = new Queue<Airbase>();
    private readonly Queue<CaptureJob> captureJobs = new Queue<CaptureJob>();
    private readonly Dictionary<int, float> barrenZonesUntil = new Dictionary<int, float>();
    private readonly Dictionary<int, GarrisonRecord> records = new Dictionary<int, GarrisonRecord>();
    private readonly Dictionary<int, int> generations = new Dictionary<int, int>();
    private readonly List<GameObject> shellCatalogue = new List<GameObject>(512);
    private readonly Dictionary<long, List<GameObject>> shellGrid = new Dictionary<long, List<GameObject>>(256);
    private readonly Dictionary<int, Bounds> shellBounds = new Dictionary<int, Bounds>(512);
    private readonly Dictionary<int, int> urbanTiers = new Dictionary<int, int>();
    private readonly List<UrbanZone> urbanIndex = new List<UrbanZone>(32);
    private readonly Dictionary<int, VehicleTierCacheEntry> vehicleTierCache = new Dictionary<int, VehicleTierCacheEntry>(512);
    private readonly Dictionary<int, TownZoneInfo> townZones = new Dictionary<int, TownZoneInfo>(32);
    private readonly Dictionary<int, TownZoneInfo> townZonesByKey = new Dictionary<int, TownZoneInfo>(32);
    private readonly List<Unit> scratchUnits = new List<Unit>(64);
    private readonly List<Building> clientNestScratch = new List<Building>(RooftopPlacement.MaxBuildings);
    private readonly Dictionary<int, ShellState> shellStates = new Dictionary<int, ShellState>();
    private readonly List<BreachState> activeBreaches = new List<BreachState>(8);
    private readonly List<int> emptyKeys = new List<int>();
    private readonly HashSet<int> seenShells = new HashSet<int>();
    private readonly List<Airbase> airbaseScratch = new List<Airbase>(32);
    private readonly List<Airbase> fallbackAirbases = new List<Airbase>(32);
    private static readonly List<Renderer> boundsRenderers = new List<Renderer>(16);

    private float urbanIndexAt;
    private float nextLifecycleCheck;
    private float nextArmorCacheRefresh;
    private bool hasUrbanBounds;
    private float urbanMinX, urbanMaxX, urbanMinZ, urbanMaxZ;
    private static bool cachedGarrisonsEnabled = true;
    private static bool cachedSiegeEnabled = true;
    private static bool cachedStrikeSuppression = true;
    private static bool cachedSiegeArmorBonus = true;
    private static bool cachedArmorActive;
    private static float cachedSiegeScale = 1f;
    private bool missingDefinitionReported;
    private bool initialScanComplete;
    private float initialScanAt;
    private int initialScanTries;
    private float nextCatalogueAt;
    private bool fallbackAirbasesScanned;

    internal void Configure(UrbanCombatSettings urbanSettings, DiagnosticSettings diagnosticSettings)
    {
        urban = urbanSettings;
        diagnostics = diagnosticSettings;
        RefreshCachedArmorSettings();
    }

    internal static bool CachedArmorActive => Instance != null && cachedArmorActive;
    internal static float CachedSiegeScale => cachedSiegeScale;

    private void RefreshCachedArmorSettings()
    {
        if (urban != null)
        {
            cachedGarrisonsEnabled = urban.GarrisonsEnabled.Value;
            cachedSiegeEnabled = urban.SiegeEnabled.Value;
            cachedStrikeSuppression = urban.StrikeSuppression.Value;
            cachedSiegeArmorBonus = urban.SiegeArmorBonus.Value;
            cachedSiegeScale = urban.SiegeDefenseScale.Value;
        }
        else
        {
            cachedGarrisonsEnabled = false;
            cachedSiegeEnabled = false;
            cachedStrikeSuppression = false;
            cachedSiegeArmorBonus = false;
            cachedSiegeScale = 1f;
        }
        cachedArmorActive = SiegeActive && cachedSiegeArmorBonus;
    }

    internal static bool SiegeActive =>
        BoscaliMission.FortificationsAllowed && MissionProfile.AllowsModule("urban-combat") &&
        cachedGarrisonsEnabled && cachedSiegeEnabled;

    internal static bool SuppressionActive =>
        BoscaliMission.FortificationsAllowed && MissionProfile.AllowsModule("urban-combat") &&
        cachedGarrisonsEnabled && cachedStrikeSuppression;

    internal static bool ArmorActive => SiegeActive && cachedSiegeArmorBonus;

    internal static float SiegeScale => cachedSiegeScale;

    private void Awake()
    {
        if (Instance != null && Instance != this)
            ModLog.WarnOnce("Garrison.Duplicate", "Duplicate ZoneGarrisonManager Awake; replacing Instance.");
        Instance = this;
    }

    private void OnDestroy() => TeardownReset();

    internal void TeardownReset()
    {
        ResetForScene();
        TheaterState.UnbindZoneUrban();
        boundsRenderers.Clear();
        SiegeEvent = null;
        urban = null;
        diagnostics = null;
        cachedGarrisonsEnabled = false;
        cachedSiegeEnabled = false;
        cachedStrikeSuppression = false;
        cachedSiegeArmorBonus = false;
        cachedArmorActive = false;
        cachedSiegeScale = 1f;
        if (ReferenceEquals(Instance, this)) Instance = null;
    }

    internal static int TierFor(Airbase airbase)
    {
        if (airbase == null || Instance == null || !SiegeActive) return 0;
        if (!GameAccess.IsServer())
            return NestRegistry.TierForZone(GarrisonMarkerInfo.SanitizeZone(GetAirbaseName(airbase)));
        return Instance.urbanTiers.TryGetValue(airbase.GetInstanceID(), out int tier) ? tier : 0;
    }

    internal static int IntactNestsFor(Airbase airbase)
    {
        if (airbase == null || Instance == null || !SiegeActive) return 0;
        if (!GameAccess.IsServer())
        {
            if (airbase.CurrentHQ == null) return 0;
            return NestRegistry.IntactCount(
                GarrisonMarkerInfo.SanitizeZone(GetAirbaseName(airbase)), airbase.CurrentHQ);
        }
        if (!Instance.records.TryGetValue(airbase.GetInstanceID(), out GarrisonRecord record)) return 0;
        if (record.Owner == null || record.Owner != airbase.CurrentHQ) return 0;
        int intact = 0;
        for (int i = 0; i < record.Defenses.Count; i++)
        {
            Building defense = record.Defenses[i];
            if (defense != null && !defense.disabled && defense.NetworkHQ == record.Owner) intact++;
        }
        return intact;
    }

    internal static int InitialNestsFor(Airbase airbase)
    {
        if (airbase == null || Instance == null || !SiegeActive) return 0;
        if (!GameAccess.IsServer())
        {
            if (airbase.CurrentHQ == null) return 0;
            string zone = GarrisonMarkerInfo.SanitizeZone(GetAirbaseName(airbase));
            return Mathf.Max(NestRegistry.IntactCount(zone, airbase.CurrentHQ),
                NestRegistry.KnownCount(zone, airbase.CurrentHQ));
        }
        if (!Instance.records.TryGetValue(airbase.GetInstanceID(), out GarrisonRecord record)) return 0;
        return Mathf.Max(record.InitialNests, record.Defenses.Count);
    }

    internal static int TierForZone(int zoneId)
    {
        if (zoneId <= 0 || Instance == null || !SiegeActive) return 0;
        int key = ZoneKey(zoneId);
        if (GameAccess.IsServer())
        {
            if (Instance.urbanTiers.TryGetValue(key, out int townTier)) return townTier;
            return Instance.TryFindAirbaseForZone(zoneId, out Airbase ab) ? TierFor(ab) : 0;
        }
        if (WarState.TryGetZone(zoneId, out WarZoneView zv))
            return NestRegistry.TierForZone(GarrisonMarkerInfo.SanitizeZone(zv.Name));
        return 0;
    }

    internal static int IntactNestsForZone(int zoneId)
    {
        if (zoneId <= 0 || Instance == null || !SiegeActive) return 0;
        int key = ZoneKey(zoneId);
        if (GameAccess.IsServer())
        {
            if (Instance.records.TryGetValue(key, out GarrisonRecord record))
            {
                if (Instance.townZones.TryGetValue(zoneId, out TownZoneInfo info) &&
                    info.Owner != null && record.Owner != info.Owner)
                    return 0;
                int intact = 0;
                for (int i = 0; i < record.Defenses.Count; i++)
                {
                    Building defense = record.Defenses[i];
                    if (defense != null && !defense.disabled && defense.NetworkHQ == record.Owner) intact++;
                }
                return intact;
            }
            return Instance.TryFindAirbaseForZone(zoneId, out Airbase ab) ? IntactNestsFor(ab) : 0;
        }
        if (WarState.TryGetZone(zoneId, out WarZoneView zv))
        {
            FactionHQ owner = ResolveHqForSide(zv.Owner);
            if (owner != null)
                return NestRegistry.IntactCount(GarrisonMarkerInfo.SanitizeZone(zv.Name), owner);
        }
        return 0;
    }

    internal static int InitialNestsForZone(int zoneId)
    {
        if (zoneId <= 0 || Instance == null || !SiegeActive) return 0;
        int key = ZoneKey(zoneId);
        if (GameAccess.IsServer())
        {
            if (Instance.records.TryGetValue(key, out GarrisonRecord record))
                return Mathf.Max(record.InitialNests, record.Defenses.Count);
            return Instance.TryFindAirbaseForZone(zoneId, out Airbase ab) ? InitialNestsFor(ab) : 0;
        }
        if (WarState.TryGetZone(zoneId, out WarZoneView zv))
        {
            FactionHQ owner = ResolveHqForSide(zv.Owner);
            if (owner != null)
            {
                string zone = GarrisonMarkerInfo.SanitizeZone(zv.Name);
                return Mathf.Max(NestRegistry.IntactCount(zone, owner), NestRegistry.KnownCount(zone, owner));
            }
        }
        return 0;
    }

    internal bool QueryZoneUrban(int zoneId, out int tier, out int intactNests, out int initialNests)
    {
        tier = TierForZone(zoneId);
        intactNests = IntactNestsForZone(zoneId);
        initialNests = InitialNestsForZone(zoneId);
        if (zoneId <= 0) return false;
        return tier > 0 || intactNests > 0 || initialNests > 0 ||
            townZones.ContainsKey(zoneId) || TryFindAirbaseForZone(zoneId, out _);
    }

    internal bool TryFortifyZone(int zoneId, byte side)
    {
        if (!GameAccess.IsServer() || zoneId <= 0 || side == 0) return false;
        FactionHQ owner = ResolveHqForSide(side);
        if (owner == null) return false;
        int defaultShells = Urban != null ? Mathf.Clamp(Urban.GarrisonsPerZone.Value, 1, RooftopPlacement.MaxPerZone) : 3;
        return FortifyZone(zoneId, owner, defaultShells, 1f);
    }

    internal void EnsureTownZone(int zoneId, string name, Vector3 center, float radius, FactionHQ owner)
    {
        if (zoneId <= 0 || !GameAccess.IsServer() || !BoscaliMission.FortificationsAllowed ||
            !MissionProfile.AllowsModule("urban-combat"))
            return;

        int key = ZoneKey(zoneId);
        string safeName = string.IsNullOrWhiteSpace(name) ? "Zone_" + zoneId : name.Trim();
        float effectiveRadius = Mathf.Max(radius, GarrisonMath.MinZoneSearchRadius);

        bool ownerChanged = false;
        if (!townZones.TryGetValue(zoneId, out TownZoneInfo info))
        {
            info = new TownZoneInfo
            {
                ZoneId = zoneId,
                Key = key,
                Name = safeName,
                GlobalCenter = center.ToGlobalPosition(),
                Radius = effectiveRadius,
                Owner = owner,
                Seeded = false,
            };
            townZones[zoneId] = info;
            townZonesByKey[key] = info;
        }
        else
        {
            info.Name = safeName;
            info.GlobalCenter = center.ToGlobalPosition();
            info.Radius = effectiveRadius;
            if (info.Owner != owner)
            {
                ownerChanged = true;
                info.Owner = owner;
                info.Seeded = false;
                if (records.TryGetValue(key, out GarrisonRecord oldRecord) && oldRecord.Owner != owner)
                    ClearRecord(key);
            }
        }

        if (info.Seeded && !ownerChanged && urbanTiers.ContainsKey(key)) return;

        if (shellCatalogue.Count == 0) RefreshCatalogue();
        Scene scene = SceneManager.GetActiveScene();
        List<GameObject> candidates = FindCandidatesAt(center, effectiveRadius, scene);
        int tier = SiegeActive ? SiegeMath.ComputeTier(candidates.Count) : 0;
        urbanTiers[key] = tier;
        urbanIndexAt = 0f;

        if (owner == null || Urban == null || !Urban.GarrisonsEnabled.Value || candidates.Count == 0)
        {
            info.Seeded = true;
            return;
        }

        BuildingDefinition defense = RooftopPlacement.ResolveDefinition(0, 0, 0);
        if (defense == null || defense.unitPrefab == null || NetworkSceneSingleton<Spawner>.i == null)
            return;

        info.Seeded = true;
        if (tier < 1 || records.ContainsKey(key) || HasCaptureJob(key)) return;

        int generation = generations.TryGetValue(key, out int oldGen) ? oldGen + 1 : 1;
        generations[key] = generation;
        GarrisonMath.Shuffle(candidates, GarrisonMath.ComputeCaptureSeed(info.Name, owner.GetInstanceID(), generation));
        int effective = SiegeMath.EffectiveGarrisons(Urban.GarrisonsPerZone.Value, tier, RooftopPlacement.MaxPerZone);
        int count = GarrisonMath.ComputeCaptureAllocation(
            Mathf.Min(effective, 4), RooftopPlacement.MaxPerZone, CountDefenses(), RooftopPlacement.MaxBuildings);
        if (count <= 0) return;

        var record = new GarrisonRecord { Owner = owner };
        records[key] = record;
        EnqueueCaptureJob(null, owner, key, tier, count, generation, candidates, 0, record, info.Name);
    }

    internal bool FortifyZone(int zoneId, FactionHQ owner, int shells, float cityGeneralBonus = 1f)
    {
        if (!BoscaliMission.FortificationsAllowed || !MissionProfile.AllowsModule("urban-combat") ||
            !GameAccess.IsServer() || zoneId <= 0 || owner == null ||
            Urban == null || !Urban.GarrisonsEnabled.Value || NetworkSceneSingleton<Spawner>.i == null)
            return false;

        float bonusMult = cityGeneralBonus > 1f
            ? Mathf.Clamp(cityGeneralBonus, 1f, 3f)
            : cityGeneralBonus > 0f && cityGeneralBonus < 1f ? 1f + cityGeneralBonus : 1f;
        int scaledShells = Mathf.Clamp(Mathf.RoundToInt(Mathf.Max(1, shells) * bonusMult), 1, RooftopPlacement.MaxPerZone);

        // If this WarZone maps to an airbase, delegate to the airbase fortify pipeline.
        if (!townZones.ContainsKey(zoneId) && TryFindAirbaseForZone(zoneId, out Airbase airbase) &&
            airbase != null && !airbase.AttachedAirbase && airbase.CurrentHQ == owner)
        {
            return Fortify(airbase, owner, scaledShells);
        }

        if (!townZones.TryGetValue(zoneId, out TownZoneInfo info))
        {
            if (!WarState.TryGetZone(zoneId, out WarZoneView zv)) return false;
            Vector3 localCenter = new GlobalPosition(zv.X, 0f, zv.Z).ToLocalPosition();
            EnsureTownZone(zoneId, zv.Name, localCenter, zv.RadiusM, owner);
            if (!townZones.TryGetValue(zoneId, out info)) return false;
        }
        else if (info.Owner != owner)
        {
            info.Owner = owner;
            if (records.TryGetValue(info.Key, out GarrisonRecord prevRec) && prevRec.Owner != owner)
                ClearRecord(info.Key);
        }

        BuildingDefinition defense = RooftopPlacement.ResolveDefinition(0, 0, 0);
        if (defense == null || defense.unitPrefab == null) return false;

        Vector3 center = info.GlobalCenter.ToLocalPosition();
        Scene scene = SceneManager.GetActiveScene();
        List<GameObject> candidates = FindCandidatesAt(center, info.Radius, scene);
        if (candidates.Count == 0 && RefreshCatalogue())
            candidates = FindCandidatesAt(center, info.Radius, scene);
        if (candidates.Count == 0) return false;

        int key = info.Key;
        if (NoRoomForNests(key)) return false;
        if (!urbanTiers.ContainsKey(key))
        {
            urbanTiers[key] = SiegeActive ? SiegeMath.ComputeTier(candidates.Count) : 0;
            urbanIndexAt = 0f;
        }

        int currentCount = records.TryGetValue(key, out GarrisonRecord existing) ? existing.Defenses.Count : 0;
        int wanted = GarrisonMath.ComputeFortifyAllocation(scaledShells, currentCount, RooftopPlacement.MaxPerZone, out int syncMax, out _);
        int placed = 0;
        int nextIdx = 0;
        int scanCap = Mathf.Min(candidates.Count, GarrisonMath.MaxFortifyScan);
        for (int tries = 0; nextIdx < scanCap && placed < syncMax && tries < GarrisonMath.MaxFortifyTries; nextIdx++)
        {
            if (!FitsNest(candidates[nextIdx])) continue;
            tries++;
            if (Occupy(candidates[nextIdx], owner, null, key, "Fortify:", isAssault: false)) placed++;
        }

        if (placed < wanted && nextIdx < candidates.Count && captureJobs.Count < GarrisonMath.MaxCaptureJobs)
        {
            if (!records.TryGetValue(key, out GarrisonRecord record))
            {
                record = new GarrisonRecord { Owner = owner };
                records[key] = record;
            }
            urbanTiers.TryGetValue(key, out int tier);
            int targetCount = GarrisonMath.ComputeFortifyTargetCount(record.Defenses.Count, wanted, placed, RooftopPlacement.MaxPerZone);
            int generation = generations.TryGetValue(key, out int g) ? g : 1;
            EnqueueCaptureJob(null, owner, key, tier, targetCount, generation, candidates, nextIdx, record, info.Name);
            return true;
        }
        return placed > 0;
    }

    private bool TryFindAirbaseForZone(int zoneId, out Airbase airbase)
    {
        airbase = null;
        if (!WarState.TryGetZone(zoneId, out WarZoneView zv) || zv.Kind != WarZoneKind.Airbase) return false;
        Vector3 localCenter = new GlobalPosition(zv.X, 0f, zv.Z).ToLocalPosition();
        float maxRadius = Mathf.Max(zv.RadiusM, 1200f);
        float bestSq = maxRadius * maxRadius;
        List<Airbase> list = GetAirbases();
        for (int i = 0; i < list.Count; i++)
        {
            Airbase ab = list[i];
            if (ab == null || ab.AttachedAirbase) continue;
            Vector3 d = AirbaseCenter(ab) - localCenter;
            float dSq = GarrisonMath.FlatDistanceSq(d.x, d.z);
            if (dSq <= bestSq)
            {
                bestSq = dSq;
                airbase = ab;
            }
        }
        return airbase != null;
    }

    private static FactionHQ ResolveHqForSide(byte side) => FactionSideMap.FindHqForSide(side);

    private bool IsZoneOwnerStillMatching(int key, Airbase airbase, FactionHQ owner)
    {
        if (airbase != null) return airbase.CurrentHQ == owner;
        if (townZonesByKey.TryGetValue(key, out TownZoneInfo info)) return info.Owner == owner;
        return true;
    }

    internal static int ActiveBreachesFor(Airbase airbase)
    {
        if (airbase == null || Instance == null) return 0;
        if (!GameAccess.IsServer())
            return airbase.CurrentHQ == null ? 0 : NestRegistry.IntactCount(
                GarrisonMarkerInfo.SanitizeZone(GetAirbaseName(airbase)), airbase.CurrentHQ, breachingOnly: true);
        int key = airbase.GetInstanceID();
        int count = 0;
        for (int i = 0; i < Instance.activeBreaches.Count; i++)
        {
            GameObject shell = Instance.activeBreaches[i].Shell;
            if (shell != null && Instance.shellStates.TryGetValue(shell.GetInstanceID(), out ShellState st) && st.Key == key)
                count++;
        }
        return count;
    }

    internal static void CopyStrongpointPips(FactionHQ viewer, List<StrongpointPip> buffer)
    {
        if (buffer == null) return;
        buffer.Clear();
        if (Instance == null) return;

        if (GameAccess.IsServer())
        {
            foreach (KeyValuePair<int, ShellState> pair in Instance.shellStates)
            {
                ShellState st = pair.Value;
                GameObject shell = st.Shell;
                if (shell == null || st.Defense == null || st.Defense.disabled) continue;
                bool friendly = viewer != null && st.Defense.NetworkHQ == viewer;
                bool breaching = Instance.IsBreaching(shell);
                bool spotted = friendly || breaching || (viewer != null && viewer.IsTargetBeingTracked(st.Defense));
                if (!spotted) continue;
                int stage = st.LastStage >= 0 ? st.LastStage : 0;
                buffer.Add(new StrongpointPip(st.Defense.GlobalPosition(), friendly, stage, breaching, true));
            }
            return;
        }

        Instance.clientNestScratch.Clear();
        NestRegistry.CopyLiveNests(Instance.clientNestScratch, RooftopPlacement.MaxBuildings);
        for (int i = 0; i < Instance.clientNestScratch.Count; i++)
        {
            Building nest = Instance.clientNestScratch[i];
            if (nest == null || nest.disabled) continue;
            bool friendly = viewer != null && nest.NetworkHQ == viewer;
            int stage = 0;
            bool breaching = false;
            if (nest.TryGetComponent<OccupiedBuildingMarking>(out var marking))
            {
                stage = marking.Stage;
                breaching = marking.IsBreaching;
            }
            // A breach gives the nest away, as on the host.
            if (!friendly && !breaching && !(viewer != null && viewer.IsTargetBeingTracked(nest))) continue;
            buffer.Add(new StrongpointPip(nest.GlobalPosition(), friendly, stage, breaching, true));
        }
        Instance.clientNestScratch.Clear();
    }

    internal static void NoteShellDamage(MapBuilding shell)
    {
        if (shell == null || Instance == null || !cachedGarrisonsEnabled) return;
        GameObject go = shell.gameObject;
        if (go == null || !Instance.shellStates.TryGetValue(go.GetInstanceID(), out ShellState state)) return;
        float frac = StrongpointHitPolicy.DamageFraction(GameAccess.GetMapBuildingHitPoints(shell), state.MaxHp);
        int stage = UrbanRuinMath.DamageStage(frac);
        int carrierStep = Mathf.RoundToInt(frac * 10f);
        if (carrierStep > state.LastCarrierStep)
        {
            state.LastCarrierStep = carrierStep;
            TickCarrier(state, frac);
        }
        if (GameAccess.IsServer() && stage >= UrbanRuinMath.StageRavaged && !state.Ignited)
            state.Ignited = WorldFireService.TryIgnite(go.transform.position.ToGlobalPosition());
        if (stage == state.LastStage) return;
        state.LastStage = stage;
        if (state.Defense != null && state.Defense.TryGetComponent<OccupiedBuildingMarking>(out var marking))
            marking.SetShellDamage(frac);
    }

    private static void TickCarrier(ShellState state, float fraction)
    {
        if (state == null) return;
        Building defense = state.Defense;
        if (defense == null || defense.disabled) return;
        UnitPart dugout = state.DugoutPart != null ? state.DugoutPart : FindDugoutPart(defense);
        if (dugout == null) return;
        state.DugoutPart = dugout;
        float tick = dugout.hitPoints - StrongpointHitPolicy.CarrierHitPoints(fraction);
        if (tick <= 0f) return;
        dugout.TakeDamage(0f, 0f, 1f, 0f, tick, PersistentID.None);
    }

    private static UnitPart FindDugoutPart(Building defense)
    {
        if (defense == null) return null;
        Transform child = defense.transform.Find("dugout");
        if (child != null && child.TryGetComponent(out UnitPart part)) return part;
        UnitPart[] parts = defense.GetComponentsInChildren<UnitPart>(true);
        for (int i = 0; i < parts.Length; i++)
            if (parts[i] != null && parts[i].name.Contains("dugout", StringComparison.OrdinalIgnoreCase))
                return parts[i];
        return null;
    }

    internal static void NoteShellDestroyed(MapBuilding shell)
    {
        if (shell == null || Instance == null || !GameAccess.IsServer()) return;
        GameObject go = shell.gameObject;
        if (go == null || !Instance.shellStates.TryGetValue(go.GetInstanceID(), out ShellState state)) return;
        if (!Instance.records.TryGetValue(state.Key, out GarrisonRecord record))
        {
            Instance.DetachShellTracking(go, state);
            return;
        }
        int index = record.Shells.IndexOf(go);
        if (index < 0)
        {
            Instance.DetachShellTracking(go, state);
            return;
        }
        Instance.DetachShellAt(record, index, go, state, restoreHp: false);
        bool hasTrackedZone = Instance.TryNestZone(state, out string zoneName, out int remaining);
        SiegeEvent?.Invoke(remaining == 0 && hasTrackedZone ? UrbanSiegeEventKind.CityCleared : UrbanSiegeEventKind.StrongpointCollapsed,
            zoneName, remaining, record.Owner);
        if (Diagnostics != null && Diagnostics.VerboseLogging.Value)
            Plugin.Logger.LogInfo("[GARRISON] Nest lost with destroyed shell " + go.name + ".");
    }

    /// <summary>
    /// The town or base a nest belongs to and how many still stand there. The attacker's home base is neither.
    /// False for an outpost of its own, such as a retaken town rooftop: the news calls it that, not by its building.
    /// </summary>
    private bool TryNestZone(ShellState state, out string name, out int intact)
    {
        if (state.Airbase != null)
        {
            name = GetAirbaseName(state.Airbase);
            intact = IntactNestsFor(state.Airbase);
            return true;
        }
        if (townZonesByKey.TryGetValue(state.Key, out TownZoneInfo town))
        {
            name = town.Name;
            intact = IntactNestsForZone(town.ZoneId);
            return true;
        }
        name = "the outpost";
        intact = 0;
        return false;
    }

    private void SeedShellState(GameObject shell, Building defense, int key,
        BuildingDefinition definition, Airbase airbase, string nameHead, string nameTail, bool isAssault)
    {
        if (shell == null || !shell.TryGetComponent<MapBuilding>(out var map)) return;
        float baseHp = Mathf.Max(1f, GameAccess.GetMapBuildingHitPoints(map));
        float maxHp = baseHp;
        if (SiegeActive)
        {
            Bounds bounds = GetShellBounds(shell);
            maxHp = StrongpointHitPolicy.StrongpointHitPoints(baseHp, bounds.size.x * bounds.size.z);
            GameAccess.SetMapBuildingHitPoints(map, maxHp);
        }
        int shellId = shell.GetInstanceID();
        shellStates[shellId] = new ShellState
        {
            Shell = shell,
            BaseHp = baseHp,
            MaxHp = maxHp,
            ShellId = shellId,
            Defense = defense,
            Map = map,
            ShellBuilding = shell.GetComponentInParent<Building>(),
            DugoutPart = FindDugoutPart(defense),
            Key = key,
            LastStage = UrbanRuinMath.StageIntact,
            Definition = definition,
            Airbase = airbase,
            NameHead = nameHead,
            NameTail = nameTail,
            IsAssault = isAssault
        };
    }

    private static void RestoreShellHitPoints(ShellState state)
    {
        if (state == null || state.Map == null) return;
        float cur = GameAccess.GetMapBuildingHitPoints(state.Map);
        if (cur <= 0f) return;
        GameAccess.SetMapBuildingHitPoints(state.Map,
            StrongpointHitPolicy.RestoreHitPoints(cur, state.MaxHp, state.BaseHp));
    }

    private bool HoldForRespawn(GarrisonRecord record, int index, GameObject shell)
    {
        if (shell == null || !shellStates.TryGetValue(shell.GetInstanceID(), out ShellState state)) return false;
        bool allowed = GarrisonMath.CanHoldForRespawn(
            BoscaliMission.FortificationsAllowed,
            cachedGarrisonsEnabled,
            state.Definition != null,
            state.Spawns,
            IsZoneOwnerStillMatching(state.Key, state.Airbase, record.Owner),
            IsBreaching(shell),
            HasEnemyGroundNear(shell.transform.position, GarrisonMath.NearbyEnemyRadius, record.Owner),
            IsZonePinnedAtFloor(state.Airbase, record.Owner));
        if (!allowed) return false;
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner == null) return false;
        if (state.RespawnAt <= 0f)
        {
            DestroyNetworked(record.Defenses[index]);
            record.Defenses[index] = null;
            state.Defense = null;
            state.DugoutPart = null;
            state.RespawnAt = Time.unscaledTime + UnityEngine.Random.Range(GarrisonMath.RespawnMinSeconds, GarrisonMath.RespawnMaxSeconds);
            return true;
        }
        if (Time.unscaledTime < state.RespawnAt) return true;
        state.RespawnAt = 0f;
        if (!RooftopPlacement.TryPlace(shell, GetShellBounds(shell), state.Definition,
            out Vector3 position, out Quaternion rotation, out Vector4 roofExtents)) return false;
        state.Spawns++;
        string markerName = RooftopPlacement.BuildMarkerName(
            GarrisonMath.BuildRespawnName(state.NameHead, state.Spawns, state.NameTail), roofExtents);
        Building spawned = spawner.SpawnBuilding(state.Definition.unitPrefab, position.ToGlobalPosition(), rotation,
            record.Owner, state.Airbase, markerName, false, null);
        if (spawned == null) return false;
        NestRegistry.Add(spawned);
        GarrisonVisual.Apply(spawned);
        record.Defenses[index] = spawned;
        state.Defense = spawned;
        state.DugoutPart = FindDugoutPart(spawned);
        state.LastCarrierStep = -1;
        state.LastStage = int.MinValue;
        NoteShellDamage(state.Map);
        if (Diagnostics != null && Diagnostics.VerboseLogging.Value)
            Plugin.Logger.LogInfo($"[GARRISON] Nest {state.Spawns}/{GarrisonMath.MaxNestSpawns} respawned on {shell.name}.");
        return true;
    }

    private bool HasEnemyGroundNear(Vector3 pos, float radius, FactionHQ owner)
    {
        if (owner == null) return false;
        scratchUnits.Clear();
        BattlefieldGrid.GetUnitsInRangeNonAlloc(pos.ToGlobalPosition(), radius, scratchUnits);
        float rSq = radius * radius;
        bool enemyNear = false;
        for (int i = 0; i < scratchUnits.Count; i++)
        {
            Unit u = scratchUnits[i];
            if (u == null || u.disabled || u.NetworkHQ == null || u.NetworkHQ == owner || !(u is GroundVehicle)) continue;
            Vector3 d = u.transform.position - pos;
            if (GarrisonMath.FlatDistanceSq(d.x, d.z) <= rSq) { enemyNear = true; break; }
        }
        scratchUnits.Clear();
        return enemyNear;
    }

    private static bool IsZonePinnedAtFloor(Airbase airbase, FactionHQ owner)
    {
        if (airbase == null || airbase.CurrentHQ != owner || airbase.capture == null) return false;
        int tier = TierFor(airbase);
        int intact = IntactNestsFor(airbase);
        int initial = InitialNestsFor(airbase);
        float floor = SiegeMath.SiegeFloor(tier, intact, initial, SiegeScale);
        if (SuppressionActive)
            floor *= SuppressionMath.FloorRelief(StrikeSuppression.AverageFor(airbase));
        return GarrisonMath.IsZonePinnedAtFloor(floor, airbase.capture.controlBalance);
    }

    internal static int TierForVehicle(GroundVehicle gv)
    {
        if (Instance == null || !cachedArmorActive || gv == null) return 0;
        Instance.RefreshUrbanIndex();
        if (!Instance.hasUrbanBounds) return 0;

        // Check per-vehicle tier cache BEFORE gv.transform.position native P/Invoke (#77 P2).
        float now = Time.unscaledTime;
        int key = gv.GetInstanceID();
        if (Instance.vehicleTierCache.TryGetValue(key, out VehicleTierCacheEntry cached) && now < cached.ExpiresAt)
            return cached.Tier;

        Vector3 position = gv.transform.position;
        int best = 0;
        if (position.x >= Instance.urbanMinX && position.x <= Instance.urbanMaxX &&
            position.z >= Instance.urbanMinZ && position.z <= Instance.urbanMaxZ)
        {
            List<UrbanZone> index = Instance.urbanIndex;
            for (int i = 0; i < index.Count; i++)
            {
                Vector3 delta = index[i].Center - position;
                best = GarrisonMath.BestTierInRange(best, index[i].Tier, delta.x, delta.z, index[i].RadiusSq);
            }
        }

        if (Instance.vehicleTierCache.Count >= 1024)
            Instance.vehicleTierCache.Clear();
        Instance.vehicleTierCache[key] = new VehicleTierCacheEntry
        {
            Tier = best,
            ExpiresAt = now + 2.0f,
        };
        return best;
    }

    private void RefreshUrbanIndex()
    {
        if (Time.unscaledTime < urbanIndexAt) return;
        urbanIndexAt = Time.unscaledTime + GarrisonMath.UrbanIndexCooldown;
        urbanIndex.Clear();
        vehicleTierCache.Clear();
        hasUrbanBounds = false;
        float minX = float.MaxValue, maxX = float.MinValue;
        float minZ = float.MaxValue, maxZ = float.MinValue;
        List<Airbase> airbases = GetAirbases();
        for (int i = 0; i < airbases.Count; i++)
        {
            Airbase airbase = airbases[i];
            if (airbase == null || !airbase.gameObject.scene.IsValid() || airbase.AttachedAirbase) continue;
            if (!urbanTiers.TryGetValue(airbase.GetInstanceID(), out int tier) || tier < 1) continue;
            float range = ((ICapturable)airbase).CaptureRange;
            if (range < GarrisonMath.MinCaptureRange || urbanIndex.Count >= GarrisonMath.MaxUrbanIndex) continue;
            Vector3 c = AirbaseCenter(airbase);
            urbanIndex.Add(new UrbanZone { Center = c, RadiusSq = range * range, Tier = tier });
            if (c.x - range < minX) minX = c.x - range;
            if (c.x + range > maxX) maxX = c.x + range;
            if (c.z - range < minZ) minZ = c.z - range;
            if (c.z + range > maxZ) maxZ = c.z + range;
            hasUrbanBounds = true;
        }
        foreach (TownZoneInfo tz in townZones.Values)
        {
            if (urbanIndex.Count >= GarrisonMath.MaxUrbanIndex) break;
            if (!urbanTiers.TryGetValue(tz.Key, out int tier) || tier < 1) continue;
            float range = Mathf.Max(tz.Radius, GarrisonMath.MinCaptureRange);
            Vector3 c = tz.GlobalCenter.ToLocalPosition();
            urbanIndex.Add(new UrbanZone { Center = c, RadiusSq = range * range, Tier = tier });
            if (c.x - range < minX) minX = c.x - range;
            if (c.x + range > maxX) maxX = c.x + range;
            if (c.z - range < minZ) minZ = c.z - range;
            if (c.z + range > maxZ) maxZ = c.z + range;
            hasUrbanBounds = true;
        }
        if (hasUrbanBounds)
        {
            urbanMinX = minX;
            urbanMaxX = maxX;
            urbanMinZ = minZ;
            urbanMaxZ = maxZ;
        }
    }

    internal bool TryFortify(
        Airbase airbase, FactionHQ owner, NuclearOption.Networking.Player requester, int shells) =>
        requester != null && requester.HQ == owner && Fortify(airbase, owner, shells);

    internal bool Fortify(Airbase airbase, FactionHQ owner, int shells)
    {
        if (!BoscaliMission.FortificationsAllowed || !MissionProfile.AllowsModule("urban-combat") ||
            !GameAccess.IsServer() || airbase == null || owner == null ||
            airbase.AttachedAirbase || airbase.CurrentHQ != owner ||
            Urban == null || !Urban.GarrisonsEnabled.Value || NetworkSceneSingleton<Spawner>.i == null ||
            NoRoomForNests(airbase.GetInstanceID()))
            return false;

        BuildingDefinition defense = RooftopPlacement.ResolveDefinition(0, 0, 0);
        if (defense == null || defense.unitPrefab == null) return false;
        List<GameObject> candidates = FindCandidates(airbase, out _);
        if (candidates.Count == 0 && RefreshCatalogue()) candidates = FindCandidates(airbase, out _);
        if (candidates.Count == 0) return false;

        int wanted = GarrisonMath.ComputeFortifyAllocation(shells, 0, RooftopPlacement.MaxPerZone, out int syncMax, out _);
        int placed = 0;
        int nextIdx = 0;
        int scanCap = Mathf.Min(candidates.Count, GarrisonMath.MaxFortifyScan);
        for (int tries = 0; nextIdx < scanCap && placed < syncMax && tries < GarrisonMath.MaxFortifyTries; nextIdx++)
        {
            if (!FitsNest(candidates[nextIdx])) continue;
            tries++;
            if (Occupy(candidates[nextIdx], owner, airbase, airbase.GetInstanceID(), "Assault:", isAssault: true)) placed++;
        }
        if (placed < wanted && nextIdx < candidates.Count && captureJobs.Count < GarrisonMath.MaxCaptureJobs)
        {
            int key = airbase.GetInstanceID();
            if (!records.TryGetValue(key, out GarrisonRecord record))
            {
                record = new GarrisonRecord { Owner = owner };
                records[key] = record;
            }
            urbanTiers.TryGetValue(key, out int tier);
            int targetCount = GarrisonMath.ComputeFortifyTargetCount(record.Defenses.Count, wanted, placed, RooftopPlacement.MaxPerZone);
            int generation = generations.TryGetValue(key, out int g) ? g : 1;
            EnqueueCaptureJob(airbase, owner, key, tier, targetCount, generation, candidates, nextIdx, record);
            return true;
        }
        return placed > 0;
    }

    public bool TryOccupyBuilding(GameObject shell, FactionHQ owner)
    {
        if (!BoscaliMission.FortificationsAllowed || shell == null || Urban == null ||
            !Urban.GarrisonsEnabled.Value || GarrisonMath.IsCriticalName(shell.name))
            return false;
        Building building = shell.GetComponentInParent<Building>();
        if (building != null && (building.disabled || (building.NetworkHQ != null && building.NetworkHQ != owner)))
            return false;
        Airbase nearest = FindNearestOwnedAirbase(shell.transform.position, owner);
        int key = nearest != null ? nearest.GetInstanceID() : shell.GetInstanceID();
        return Occupy(shell, owner, nearest, key, "Assault:", isAssault: true);
    }

    internal bool TryOccupyNearbyBuilding(Vector3 pos, float radius, FactionHQ owner)
    {
        if (!BoscaliMission.FortificationsAllowed || !GameAccess.IsServer() || owner == null ||
            Urban == null || !Urban.GarrisonsEnabled.Value)
            return false;
        float rSq = radius * radius;
        GlobalPosition at = pos.ToGlobalPosition();
        GarrisonMath.ShellGridBounds(at.x, at.z, radius, GarrisonMath.ShellGridCellSize,
            out int minCx, out int maxCx, out int minCz, out int maxCz);
        for (int cx = minCx; cx <= maxCx; cx++)
        for (int cz = minCz; cz <= maxCz; cz++)
        {
            if (!shellGrid.TryGetValue(GarrisonMath.ShellCellKey(cx, cz), out List<GameObject> cell)) continue;
            for (int i = 0; i < cell.Count; i++)
            {
                GameObject shell = cell[i];
                if (shell == null || !shell.activeInHierarchy || GarrisonOccupancy.IsOccupied(shell) ||
                    GarrisonMath.IsCriticalName(shell.name)) continue;
                Vector3 d = shell.transform.position - pos;
                if (GarrisonMath.FlatDistanceSq(d.x, d.z) > rSq || !FitsNest(shell)) continue;
                if (TryOccupyBuilding(shell, owner)) return true;
            }
        }
        return false;
    }

    private bool TryFindClosestAssaultShell(
        Vector3 near, float radius, FactionHQ owner,
        out GameObject bestShell, out ShellState bestState, out Vector3 centre)
    {
        bestShell = null;
        bestState = null;
        centre = default;
        float bestSq = radius * radius;
        foreach (KeyValuePair<int, ShellState> pair in shellStates)
        {
            ShellState st = pair.Value;
            GameObject shell = st.Shell;
            if (!st.IsAssault || shell == null || st.Defense == null || st.Defense.disabled || st.Defense.NetworkHQ != owner)
                continue;
            Vector3 d = shell.transform.position - near;
            float distSq = GarrisonMath.FlatDistanceSq(d.x, d.z);
            if (distSq <= bestSq)
            {
                bestSq = distSq;
                bestShell = shell;
                bestState = st;
                centre = GetShellBounds(shell).center;
            }
        }
        return bestShell != null;
    }

    internal bool PeekAssaultSite(Vector3 near, float radius, FactionHQ owner, out Vector3 centre) =>
        TryFindClosestAssaultShell(near, radius, owner, out _, out _, out centre);

    internal bool TryFindEnemyStrongpointNear(Vector3 pos, float radius, FactionHQ attackerHq, out GameObject shell)
    {
        shell = null;
        if (attackerHq == null) return false;
        float bestSq = radius * radius;
        foreach (KeyValuePair<int, ShellState> pair in shellStates)
        {
            ShellState st = pair.Value;
            GameObject candidate = st.Shell;
            if (candidate == null || st.Defense == null || st.Defense.disabled) continue;
            if (st.Defense.NetworkHQ == null || st.Defense.NetworkHQ == attackerHq) continue;
            if (IsBreaching(candidate)) continue;
            Vector3 d = candidate.transform.position - pos;
            float distSq = GarrisonMath.FlatDistanceSq(d.x, d.z);
            if (distSq <= bestSq)
            {
                bestSq = distSq;
                shell = candidate;
            }
        }
        return shell != null;
    }

    internal bool TryStartBreach(GameObject shell, FactionHQ attackerHq, int troops)
    {
        if (!GameAccess.IsServer() || shell == null || attackerHq == null) return false;
        if (!shellStates.TryGetValue(shell.GetInstanceID(), out ShellState state) || state.Defense == null || state.Defense.disabled)
            return false;
        if (state.Defense.NetworkHQ == attackerHq || IsBreaching(shell)) return false;

        activeBreaches.Add(new BreachState
        {
            Shell = shell,
            Attacker = attackerHq,
            Troops = Mathf.Max(1, troops),
            CompleteAt = Time.timeSinceLevelLoad + GarrisonMath.BreachDurationSeconds
        });
        if (state.Defense.TryGetComponent<OccupiedBuildingMarking>(out var marking))
            marking.SetBreaching(true);
        UrbanSiegeNet.RelayBreach(state.Defense);
        TryNestZone(state, out string zoneName, out int intact);
        SiegeEvent?.Invoke(UrbanSiegeEventKind.BreachStarted, zoneName, intact, state.Defense.NetworkHQ);
        Plugin.Logger.LogInfo($"[AIR ASSAULT] Breach team ({troops} troops) assaulting strongpoint {shell.name}.");
        return true;
    }

    private bool IsBreaching(GameObject shell)
    {
        for (int i = 0; i < activeBreaches.Count; i++)
            if (activeBreaches[i].Shell == shell) return true;
        return false;
    }

    private void CancelBreachForShell(GameObject shell)
    {
        for (int i = activeBreaches.Count - 1; i >= 0; i--)
            if (activeBreaches[i].Shell == shell) activeBreaches.RemoveAt(i);
    }

    private void UpdateBreaches()
    {
        if (activeBreaches.Count == 0) return;
        float now = Time.timeSinceLevelLoad;
        for (int i = activeBreaches.Count - 1; i >= 0; i--)
        {
            BreachState b = activeBreaches[i];
            if (b.Shell == null || !b.Shell.activeInHierarchy || !shellStates.TryGetValue(b.Shell.GetInstanceID(), out ShellState state))
            {
                activeBreaches.RemoveAt(i);
                continue;
            }
            if (state.Defense == null || state.Defense.disabled)
            {
                activeBreaches.RemoveAt(i);
                FinishBreachCapture(b, state);
                continue;
            }
            float s = SuppressionActive ? StrikeSuppression.Get(state.Defense) : 0f;
            if (s > 0f)
            {
                b.CompleteAt = GarrisonMath.AdjustBreachCompletion(b.CompleteAt, s, Time.deltaTime, SuppressionMath.BreachRate(s));
                activeBreaches[i] = b;
            }
            if (now < b.CompleteAt) continue;
            activeBreaches.RemoveAt(i);
            FinishBreachCapture(b, state);
        }
    }

    private void FinishBreachCapture(BreachState breach, ShellState state)
    {
        GameObject shell = breach.Shell;
        if (shell == null || !shell.activeInHierarchy) return;
        Airbase zone = state.Airbase;
        FactionHQ defender = state.Defense != null ? state.Defense.NetworkHQ : null;
        if (records.TryGetValue(state.Key, out GarrisonRecord oldRecord))
        {
            defender = oldRecord.Owner;
            int idx = oldRecord.Shells.IndexOf(shell);
            if (idx >= 0) DetachShellAt(oldRecord, idx, shell, state, restoreHp: true);
        }
        else
        {
            RestoreShellHitPoints(state);
            DetachShellTracking(shell, state);
        }

        bool hasTrackedZone = TryNestZone(state, out string zoneName, out int remainingEnemy);
        SiegeEvent?.Invoke(UrbanSiegeEventKind.BreachCleared, zoneName, remainingEnemy, defender);
        if (hasTrackedZone && remainingEnemy == 0)
            SiegeEvent?.Invoke(UrbanSiegeEventKind.CityCleared, zoneName, 0, defender);

        // Only re-occupy intact building for attacker if it's an assault outpost (not under an enemy airbase).
        if (GarrisonMath.ShouldReoccupyAfterBreach(zone != null, zone != null && zone.CurrentHQ == breach.Attacker, zone != null && zone.CurrentHQ == null))
        {
            int key = zone != null ? zone.GetInstanceID() : shell.GetInstanceID();
            Occupy(shell, breach.Attacker, zone, key, "Assault:", isAssault: true);
        }
        Plugin.Logger.LogInfo($"[AIR ASSAULT] Strongpoint {shell.name} cleared by breach team.");
    }

    private static Airbase FindNearestOwnedAirbase(Vector3 pos, FactionHQ owner)
    {
        if (owner == null || FactionRegistry.airbaseLookup == null) return null;
        Airbase best = null;
        float bestSq = float.MaxValue;
        foreach (Airbase ab in FactionRegistry.airbaseLookup.Values)
        {
            if (ab == null || ab.AttachedAirbase || ab.CurrentHQ != owner) continue;
            float r = GarrisonMath.OwnedAirbaseSearchRadius(ab.GetRadius());
            Vector3 d = AirbaseCenter(ab) - pos;
            float distSq = GarrisonMath.FlatDistanceSq(d.x, d.z);
            if (distSq <= r * r && distSq < bestSq)
            {
                bestSq = distSq;
                best = ab;
            }
        }
        return best;
    }

    public bool TryReleaseOccupation(Vector3 near, float radius, FactionHQ owner, out Vector3 centre)
    {
        if (!TryFindClosestAssaultShell(near, radius, owner, out GameObject bestShell, out ShellState bestState, out centre) ||
            !GameAccess.IsServer())
            return false;
        int bestKey = bestState.Key;
        if (bestKey == bestShell.GetInstanceID())
        {
            ClearRecord(bestKey);
            return true;
        }
        if (records.TryGetValue(bestKey, out GarrisonRecord record))
        {
            int idx = record.Shells.IndexOf(bestShell);
            if (idx >= 0)
            {
                DetachShellAt(record, idx, bestShell, bestState, restoreHp: true);
                return true;
            }
        }
        return false;
    }

    private bool Occupy(GameObject shell, FactionHQ owner, Airbase airbase, int key, string tag, bool isAssault = false)
    {
        if (!BoscaliMission.FortificationsAllowed || !GameAccess.IsServer() || shell == null || owner == null ||
            NetworkSceneSingleton<Spawner>.i == null || GarrisonOccupancy.IsOccupied(shell))
            return false;

        if (records.TryGetValue(key, out GarrisonRecord previous) && previous.Owner != owner)
            return false;
        int slot = previous?.Defenses.Count ?? 0;
        if (slot >= RooftopPlacement.MaxPerZone || CountDefenses() >= RooftopPlacement.MaxBuildings)
            return false;
        Bounds bounds = GetShellBounds(shell);
        int seed = shell.GetInstanceID() % 3;
        int tier = 0;
        string zoneLabel = null;
        if (airbase != null)
        {
            zoneLabel = GetAirbaseName(airbase);
            seed = GarrisonComposition.ZoneSeed(zoneLabel);
            urbanTiers.TryGetValue(airbase.GetInstanceID(), out tier);
        }
        else if (townZonesByKey.TryGetValue(key, out TownZoneInfo tz))
        {
            zoneLabel = tz.Name;
            seed = GarrisonComposition.ZoneSeed(zoneLabel);
            urbanTiers.TryGetValue(key, out tier);
        }
        BuildingDefinition defense = RooftopPlacement.ResolveDefinition(slot, seed, tier);
        if (defense == null || !RooftopPlacement.TryPlace(shell, bounds, defense,
            out Vector3 position, out Quaternion rotation, out Vector4 roofExtents)) return false;
        int generation = generations.TryGetValue(key, out int current) ? current + 1 : 1;
        generations[key] = generation;
        bool hasZone = !string.IsNullOrEmpty(zoneLabel);
        string sanitized = hasZone ? GarrisonMarkerInfo.SanitizeZone(zoneLabel) : string.Empty;
        GarrisonMath.BuildDefenseNameParts(RooftopPlacement.NamePrefix, sanitized, hasZone,
            shell.GetInstanceID(), generation, slot, tier, tag, out string nameHead, out string nameTail);
        Building core = NetworkSceneSingleton<Spawner>.i.SpawnBuilding(
            defense.unitPrefab, position.ToGlobalPosition(), rotation, owner, airbase,
            RooftopPlacement.BuildMarkerName(nameHead + nameTail, roofExtents), false, null);
        if (core == null) return false;

        if (airbase == null)
            core.ModifyCaptureStrength(TroopDeploymentMath.DefaultSquadSize);
        NestRegistry.Add(core);
        if (previous == null)
        {
            previous = new GarrisonRecord { Owner = owner };
            records[key] = previous;
        }
        GarrisonVisual.Apply(core);
        previous.Defenses.Add(core);
        previous.Shells.Add(shell);
        previous.InitialNests = Mathf.Max(previous.InitialNests, previous.Defenses.Count);
        SeedShellState(shell, core, key, defense, airbase, nameHead, nameTail, isAssault);

        GarrisonOccupancy.Set(shell, owner);
        Plugin.Logger.LogInfo($"[Air Assault] Occupied {shell.name} with visible rooftop {defense.jsonKey}.");
        return true;
    }

    public bool TryDeployEncampment(Vector3 position, FactionHQ owner, Airbase airbase, int troopCount, int minTier = 0)
    {
        return GameAccess.IsServer() && owner != null &&
            InfantryEncampmentBuilder.DeployParadropEncampment(position, owner, airbase, troopCount, minTier);
    }

    private List<Airbase> GetAirbases()
    {
        airbaseScratch.Clear();
        if (FactionRegistry.airbaseLookup != null && FactionRegistry.airbaseLookup.Count > 0)
        {
            foreach (Airbase ab in FactionRegistry.airbaseLookup.Values)
                if (ab != null) airbaseScratch.Add(ab);
            return airbaseScratch;
        }
        if (!fallbackAirbasesScanned)
        {
            fallbackAirbasesScanned = true;
            fallbackAirbases.Clear();
            Airbase[] found = UnityEngine.Object.FindObjectsByType<Airbase>(FindObjectsSortMode.None);
            for (int i = 0; i < found.Length; i++)
                if (found[i] != null) fallbackAirbases.Add(found[i]);
        }
        for (int i = 0; i < fallbackAirbases.Count; i++)
            if (fallbackAirbases[i] != null) airbaseScratch.Add(fallbackAirbases[i]);
        return airbaseScratch;
    }

    public void ResetForScene()
    {
        pending.Clear();
        airDefenseQueue.Clear();
        captureJobs.Clear();
        barrenZonesUntil.Clear();
        shellStates.Clear();
        activeBreaches.Clear();
        scratchUnits.Clear();
        clientNestScratch.Clear();
        airbaseScratch.Clear();
        fallbackAirbases.Clear();
        fallbackAirbasesScanned = false;
        NestRegistry.Reset();
        StrikeSuppression.Reset();
        try
        {
            emptyKeys.Clear();
            foreach (int key in records.Keys) emptyKeys.Add(key);
            for (int i = 0; i < emptyKeys.Count; i++) ClearRecord(emptyKeys[i]);
            emptyKeys.Clear();
        }
        finally
        {
            records.Clear();
            generations.Clear();
            shellCatalogue.Clear();
            shellGrid.Clear();
            shellBounds.Clear();
            seenShells.Clear();
            urbanTiers.Clear();
            urbanIndex.Clear();
            vehicleTierCache.Clear();
            hasUrbanBounds = false;
            townZones.Clear();
            townZonesByKey.Clear();
            urbanIndexAt = 0f;
            nextLifecycleCheck = 0f;
            nextArmorCacheRefresh = 0f;
            RefreshCachedArmorSettings();
            missingDefinitionReported = false;
            initialScanComplete = false;
            initialScanAt = Time.unscaledTime + GarrisonMath.InitialScanDelay;
            initialScanTries = 0;
            nextCatalogueAt = 0f;

            InfantryEncampmentBuilder.ResetForScene();
            GarrisonOccupancy.Reset();
        }
    }

    public void ScheduleCapture(Airbase airbase, FactionHQ owner)
    {
        if (!BoscaliMission.FortificationsAllowed || !MissionProfile.AllowsModule("urban-combat") ||
            !GameAccess.IsServer() || airbase == null) return;
        int key = airbase.GetInstanceID();
        if (records.TryGetValue(key, out GarrisonRecord current) && current.Owner == owner) return;

        for (int i = pending.Count - 1; i >= 0; i--)
            if (pending[i].Airbase == airbase) pending.RemoveAt(i);
        if (pending.Count >= GarrisonMath.MaxPendingCaptures) return;
        pending.Add(new PendingCapture
        {
            Airbase = airbase,
            Owner = owner,
            ExecuteAt = Time.unscaledTime + GarrisonMath.PendingDelaySeconds(pending.Count),
            Attempts = 0
        });
    }

    private void Update()
    {
        if (Time.unscaledTime >= nextArmorCacheRefresh)
        {
            nextArmorCacheRefresh = Time.unscaledTime + 1f;
            RefreshCachedArmorSettings();
        }
        if (!GameAccess.IsServer() || !BoscaliMission.FortificationsAllowed ||
            !MissionProfile.AllowsModule("urban-combat")) return;
        if (!initialScanComplete && Time.unscaledTime >= initialScanAt)
        {
            RebuildShellCatalogue();
            if (shellCatalogue.Count == 0 && ++initialScanTries < GarrisonMath.MaxInitialScanTries)
            {
                initialScanAt = Time.unscaledTime + GarrisonMath.InitialScanDelay;
                return;
            }
            initialScanComplete = true;
            fallbackAirbasesScanned = false;
            int campsPerZone = Urban != null ? Urban.AirDefenseCampsPerZone.Value : 0;
            List<Airbase> airbases = GetAirbases();
            for (int i = 0; i < airbases.Count; i++)
            {
                Airbase airbase = airbases[i];
                if (airbase == null || !airbase.gameObject.scene.IsValid() || airbase.AttachedAirbase) continue;
                List<GameObject> initCands = FindCandidates(airbase, out bool initFallback);
                urbanTiers[airbase.GetInstanceID()] = SiegeActive && !initFallback ? SiegeMath.ComputeTier(initCands.Count) : 0;
                ScheduleCapture(airbase, airbase.CurrentHQ);
                if (airbase.CurrentHQ != null && campsPerZone > 0)
                    InfantryEncampmentBuilder.QueueAirDefense(airbase, airbase.CurrentHQ, campsPerZone);
            }
            urbanIndexAt = 0f;
        }
        InfantryEncampmentBuilder.TickSeededSpawns();
        if (airDefenseQueue.Count > 0)
        {
            Airbase zone = airDefenseQueue.Dequeue();
            int campsPerZone = Urban != null ? Urban.AirDefenseCampsPerZone.Value : 0;
            if (zone != null && zone.CurrentHQ != null && campsPerZone > 0)
                InfantryEncampmentBuilder.QueueAirDefense(zone, zone.CurrentHQ, campsPerZone);
        }
        for (int i = 0; i < pending.Count; i++)
        {
            if (Time.unscaledTime < pending[i].ExecuteAt) continue;
            PendingCapture item = pending[i];
            pending.RemoveAt(i);
            ApplyCapture(item);
            break;
        }

        if (captureJobs.Count > 0)
        {
            int triesBudget = GarrisonMath.RoofTriesPerFrame;
            int stepsBudget = GarrisonMath.JobStepsPerFrame;
            while (triesBudget > 0 && stepsBudget > 0 && captureJobs.Count > 0)
            {
                CaptureJob job = captureJobs.Peek();
                int triesBefore = job.Tries;
                if (!StepCaptureJob(job))
                {
                    captureJobs.Dequeue();
                    FinalizeCaptureJob(job);
                    continue;
                }
                stepsBudget--;
                triesBudget -= job.Tries - triesBefore;
            }
        }

        UpdateBreaches();
        StrikeSuppression.Tick(Time.deltaTime);
        if (Time.unscaledTime >= nextLifecycleCheck)
        {
            nextLifecycleCheck = Time.unscaledTime + GarrisonMath.LifecycleCheckInterval;
            CheckShellLifecycle();
        }
    }

    private void ApplyCapture(PendingCapture capture)
    {
        Airbase airbase = capture.Airbase;
        FactionHQ owner = capture.Owner;
        if (airbase == null) return;
        int key = airbase.GetInstanceID();
        ClearRecord(key);
        if (barrenZonesUntil.TryGetValue(key, out float retryAfter) && Time.unscaledTime < retryAfter) return;
        if (airbase.AttachedAirbase) return;

        List<GameObject> candidates = FindCandidates(airbase, out bool fallback);
        if (candidates.Count == 0 && capture.Attempts == 0 && RefreshCatalogue())
            candidates = FindCandidates(airbase, out fallback);
        if (candidates.Count == 0)
        {
            if (capture.Attempts < GarrisonMath.MaxCaptureAttempts) { Retry(capture); return; }
            if (Diagnostics != null && Diagnostics.VerboseLogging.Value)
                Plugin.Logger.LogInfo("No eligible civilian building shells around airbase " + GetAirbaseName(airbase));
            barrenZonesUntil[key] = Time.unscaledTime + GarrisonMath.BarrenRetryCooldown;
            return;
        }
        barrenZonesUntil.Remove(key);

        int tier = SiegeActive && !fallback ? SiegeMath.ComputeTier(candidates.Count) : 0;
        urbanTiers[key] = tier;
        urbanIndexAt = 0f;
        if (owner == null || Urban == null || !Urban.GarrisonsEnabled.Value) return;

        BuildingDefinition defense = RooftopPlacement.ResolveDefinition(0, 0, 0);
        if (defense == null || defense.unitPrefab == null || NetworkSceneSingleton<Spawner>.i == null)
        {
            if (capture.Attempts < GarrisonMath.MaxDefCaptureAttempts) { Retry(capture); return; }
            if (!missingDefinitionReported)
            {
                missingDefinitionReported = true;
                Plugin.Logger.LogWarning("Garrisons disabled for this scene: no usable vanilla MG rooftop emplacement definition was loaded.");
            }
            return;
        }

        int generation = generations.TryGetValue(key, out int old) ? old + 1 : 1;
        generations[key] = generation;
        GarrisonMath.Shuffle(candidates, GarrisonMath.ComputeCaptureSeed(GetAirbaseName(airbase), owner.GetInstanceID(), generation));
        int effective = SiegeMath.EffectiveGarrisons(Urban.GarrisonsPerZone.Value, tier, RooftopPlacement.MaxPerZone);
        int count = GarrisonMath.ComputeCaptureAllocation(effective, RooftopPlacement.MaxPerZone, CountDefenses(), RooftopPlacement.MaxBuildings);
        var record = new GarrisonRecord { Owner = owner };
        records[key] = record;
        EnqueueCaptureJob(airbase, owner, key, tier, count, generation, candidates, 0, record);
    }

    private void EnqueueCaptureJob(
        Airbase airbase, FactionHQ owner, int key, int tier, int count, int generation,
        List<GameObject> candidates, int nextIdx, GarrisonRecord record, string zoneNameOverride = null)
    {
        if (captureJobs.Count >= GarrisonMath.MaxCaptureJobs) return;
        string zoneName = !string.IsNullOrEmpty(zoneNameOverride)
            ? zoneNameOverride
            : (airbase != null ? GetAirbaseName(airbase) : "Zone");
        captureJobs.Enqueue(new CaptureJob
        {
            Airbase = airbase,
            Owner = owner,
            Key = key,
            Tier = tier,
            Count = count,
            Generation = generation,
            ZoneName = zoneName,
            Seed = GarrisonComposition.ZoneSeed(zoneName),
            OwnerName = owner.ToString(),
            Candidates = candidates,
            Next = nextIdx,
            Record = record
        });
    }

    private bool StepCaptureJob(CaptureJob job)
    {
        if (job.Next >= Mathf.Min(job.Candidates.Count, GarrisonMath.MaxCandidatesPerJob) ||
            job.Record.Defenses.Count >= job.Count || job.Tries >= GarrisonMath.MaxRoofTries ||
            CountDefenses() >= RooftopPlacement.MaxBuildings)
            return false;

        GameObject shell = job.Candidates[job.Next++];
        if (shell == null || GarrisonOccupancy.IsOccupied(shell)) { job.OccupiedSkips++; return true; }
        if (!FitsNest(shell)) { job.RoofSkips++; return true; }
        job.Tries++;
        int slot = job.Record.Defenses.Count;
        BuildingDefinition roofDefense = RooftopPlacement.ResolveDefinition(slot, job.Seed, job.Tier);
        Bounds bounds = GetShellBounds(shell);
        if (roofDefense == null || !RooftopPlacement.TryPlace(shell, bounds, roofDefense,
            out Vector3 position, out Quaternion rotation, out Vector4 roofExtents)) { job.RoofSkips++; return true; }
        GarrisonMath.BuildDefenseNameParts(RooftopPlacement.NamePrefix, GarrisonMarkerInfo.SanitizeZone(job.ZoneName),
            true, shell.GetInstanceID(), job.Generation, slot, job.Tier, null, out string nameHead, out string nameTail);
        Building spawned = NetworkSceneSingleton<Spawner>.i.SpawnBuilding(
            roofDefense.unitPrefab, position.ToGlobalPosition(), rotation, job.Owner, job.Airbase,
            RooftopPlacement.BuildMarkerName(nameHead + nameTail, roofExtents), false, null);
        if (spawned == null) { job.SpawnSkips++; return true; }
        if (job.Airbase == null)
            spawned.ModifyCaptureStrength(TroopDeploymentMath.DefaultSquadSize);
        NestRegistry.Add(spawned);
        GarrisonOccupancy.Set(shell, job.Owner);
        GarrisonVisual.Apply(spawned);
        job.Record.Defenses.Add(spawned);
        job.Record.Shells.Add(shell);
        SeedShellState(shell, spawned, job.Key, roofDefense, job.Airbase, nameHead, nameTail, isAssault: false);
        return true;
    }

    private void FinalizeCaptureJob(CaptureJob job)
    {
        job.Record.InitialNests = Mathf.Max(job.Record.InitialNests, job.Record.Defenses.Count);
        string rejectionSuffix = GarrisonMath.FormatRejectionSummary(job.RoofSkips, job.OccupiedSkips, job.SpawnSkips);
        Plugin.Logger.LogInfo($"Occupied {job.Record.Defenses.Count} building(s) around {job.ZoneName} for {job.OwnerName} with visible MG/AT/AA rooftop nests (requested {job.Count}, urban tier {job.Tier}){rejectionSuffix}.");
    }

    // A full zone or map takes no more nests; a fortify order must say no then, so the caller's defence bonus applies instead.
    private bool NoRoomForNests(int key) =>
        CountDefenses() >= RooftopPlacement.MaxBuildings ||
        records.TryGetValue(key, out GarrisonRecord record) && record.Defenses.Count >= RooftopPlacement.MaxPerZone;

    private int CountDefenses()
    {
        int count = 0;
        foreach (GarrisonRecord record in records.Values) count += record.Defenses.Count;
        return count;
    }

    private void Retry(PendingCapture capture)
    {
        capture.Attempts++;
        capture.ExecuteAt = Time.unscaledTime + GarrisonMath.RetryDelaySeconds(capture.Attempts);
        pending.Add(capture);
    }

    private void CheckShellLifecycle()
    {
        foreach (KeyValuePair<int, GarrisonRecord> entry in records)
        {
            GarrisonRecord record = entry.Value;
            Airbase zoneAirbase = null;
            for (int i = record.Defenses.Count - 1; i >= 0; i--)
            {
                GameObject shell = record.Shells[i];
                bool shellAlive = !ReferenceEquals(shell, null) && shell != null && shell.activeInHierarchy;
                ShellState state = shellAlive && shellStates.TryGetValue(shell.GetInstanceID(), out ShellState st) ? st : null;
                if (state != null && state.Airbase != null) zoneAirbase = state.Airbase;
                Building shellBuilding = state != null ? state.ShellBuilding : null;
                Building defense = record.Defenses[i];
                bool shellIntact = shellAlive && (shellBuilding == null || !shellBuilding.disabled);
                if (shellIntact && defense != null && !defense.disabled && defense.NetworkHQ == record.Owner)
                    continue;
                if (shellIntact && (defense == null || defense.disabled) && HoldForRespawn(record, i, shell))
                    continue;
                DetachShellAt(record, i, shell, state, restoreHp: shellAlive);
            }

            // Pocket surrender: last isolated strongpoint surrounded >=25s by overwhelming enemy armor surrenders.
            bool isolatedValid = record.Defenses.Count == 1 && zoneAirbase != null &&
                zoneAirbase.CurrentHQ == record.Owner && !HasCaptureJob(entry.Key);
            bool overwhelmed = isolatedValid && IsPocketOverwhelmed(zoneAirbase, record.Owner);
            record.SurrenderSeconds = GarrisonMath.AdvanceSurrenderTimer(
                record.SurrenderSeconds, isolatedValid, overwhelmed, GarrisonMath.SurrenderStepSeconds, out bool surrendered);
            if (surrendered)
            {
                GameObject lastShell = record.Shells[0];
                ShellState lastState = lastShell != null && shellStates.TryGetValue(lastShell.GetInstanceID(), out ShellState lst) ? lst : null;
                DetachShellAt(record, 0, lastShell, lastState, restoreHp: lastShell != null);
                string zName = GetAirbaseName(zoneAirbase);
                SiegeEvent?.Invoke(UrbanSiegeEventKind.StrongpointSurrendered, zName, 0, record.Owner);
                SiegeEvent?.Invoke(UrbanSiegeEventKind.CityCleared, zName, 0, record.Owner);
                Plugin.Logger.LogInfo($"[SIEGE] Isolated strongpoint at {zName} surrendered under armor encirclement.");
            }

            if (record.Defenses.Count == 0 && !HasCaptureJob(entry.Key)) emptyKeys.Add(entry.Key);
        }

        for (int i = 0; i < emptyKeys.Count; i++)
            records.Remove(emptyKeys[i]);
        emptyKeys.Clear();
    }

    private void DetachShellAt(GarrisonRecord record, int index, GameObject shell, ShellState state, bool restoreHp)
    {
        Building defense = index < record.Defenses.Count ? record.Defenses[index] : null;
        DestroyNetworked(defense);
        bool shellAlive = !ReferenceEquals(shell, null) && shell != null;
        if (shellAlive)
        {
            GarrisonOccupancy.Clear(shell, record.Owner);
            if (restoreHp) RestoreShellHitPoints(state);
        }
        if (index < record.Defenses.Count) record.Defenses.RemoveAt(index);
        if (index < record.Shells.Count) record.Shells.RemoveAt(index);
        DetachShellTracking(shell, state);
    }

    private void DetachShellTracking(GameObject shell, ShellState state)
    {
        if (state != null)
        {
            shellStates.Remove(state.ShellId);
            shellBounds.Remove(state.ShellId);
        }
        if (!ReferenceEquals(shell, null))
        {
            int id = shell.GetInstanceID();
            if (state == null)
            {
                shellStates.Remove(id);
                if (shell != null) shellBounds.Remove(id);
            }
            CancelBreachForShell(shell);
        }
    }

    private bool IsPocketOverwhelmed(Airbase airbase, FactionHQ owner)
    {
        if (airbase == null || owner == null) return false;
        float range = ((ICapturable)airbase).CaptureRange;
        if (range < GarrisonMath.MinPocketRange) return false;
        Vector3 center = AirbaseCenter(airbase);
        scratchUnits.Clear();
        BattlefieldGrid.GetUnitsInRangeNonAlloc(center.ToGlobalPosition(), range, scratchUnits);
        float friendly = 0f, enemy = 0f;
        float rSq = range * range;
        for (int i = 0; i < scratchUnits.Count; i++)
        {
            Unit u = scratchUnits[i];
            if (u == null || u.disabled || u.NetworkHQ == null || !(u is GroundVehicle)) continue;
            Vector3 d = u.transform.position - center;
            if (GarrisonMath.FlatDistanceSq(d.x, d.z) > rSq) continue;
            float strength = Mathf.Max(0.5f, u.CaptureStrength);
            if (u.NetworkHQ == owner) friendly += strength;
            else enemy += strength;
        }
        scratchUnits.Clear();
        return GarrisonMath.IsPocketOverwhelmed(friendly, enemy);
    }

    private void ClearRecord(int key)
    {
        if (!records.TryGetValue(key, out GarrisonRecord record)) return;

        records.Remove(key);
        CancelCaptureJob(key);
        for (int i = 0; i < record.Defenses.Count; i++) DestroyNetworked(record.Defenses[i]);
        for (int i = 0; i < record.Shells.Count; i++)
        {
            GameObject shell = record.Shells[i];
            ShellState st = !ReferenceEquals(shell, null) && shellStates.TryGetValue(shell.GetInstanceID(), out ShellState found) ? found : null;
            DetachShellTracking(shell, st);
            if (shell == null) continue;
            RestoreShellHitPoints(st);
            GarrisonOccupancy.Clear(shell, record.Owner);
        }
    }

    private bool HasCaptureJob(int key)
    {
        foreach (CaptureJob job in captureJobs)
            if (job.Key == key) return true;
        return false;
    }

    private void CancelCaptureJob(int key)
    {
        if (captureJobs.Count == 0) return;
        int count = captureJobs.Count;
        for (int i = 0; i < count; i++)
        {
            CaptureJob job = captureJobs.Dequeue();
            if (job == null || job.Key == key) continue;
            captureJobs.Enqueue(job);
        }
    }

    private static void DestroyNetworked(Building building)
    {
        if (building == null || !GameAccess.IsServer() ||
            NetworkManagerNuclearOption.i == null || NetworkManagerNuclearOption.i.ServerObjectManager == null) return;
        NetworkManagerNuclearOption.i.ServerObjectManager.Destroy(building.Identity, true);
    }

    internal List<GameObject> FindCandidatesAt(Vector3 center, float radius, Scene scene)
    {
        var result = new List<GameObject>();
        seenShells.Clear();
        float effectiveRadius = Mathf.Max(radius, GarrisonMath.MinZoneSearchRadius);
        GatherCandidates(scene, center, effectiveRadius, seenShells, result);
        seenShells.Clear();
        return result;
    }

    private List<GameObject> FindCandidates(Airbase airbase, out bool fallback)
    {
        var result = new List<GameObject>();
        seenShells.Clear();
        float radius = GarrisonMath.ZoneSearchRadius(airbase.GetRadius());
        Vector3 center = AirbaseCenter(airbase);
        Scene scene = airbase.gameObject.scene;
        GatherCandidates(scene, center, radius, seenShells, result);

        float usedRadius = radius;
        if (result.Count == 0 && radius < GarrisonMath.FallbackZoneSearchRadius)
        {
            usedRadius = GarrisonMath.FallbackZoneSearchRadius;
            GatherCandidates(scene, center, usedRadius, seenShells, result);
        }
        seenShells.Clear();
        fallback = usedRadius > radius;

        if (Diagnostics != null && Diagnostics.VerboseLogging.Value)
            Plugin.Logger.LogInfo($"Garrison search around {GetAirbaseName(airbase)}: {result.Count} shell(s), radius {usedRadius:0} m, center {center}.");
        return result;
    }

    private void GatherCandidates(
        Scene targetScene, Vector3 center, float radius, HashSet<int> seen, List<GameObject> result)
    {
        float reach = radius + GarrisonMath.ZoneSearchPadding;
        GlobalPosition at = center.ToGlobalPosition();
        GarrisonMath.ShellGridBounds(at.x, at.z, reach, GarrisonMath.ShellGridCellSize,
            out int minCx, out int maxCx, out int minCz, out int maxCz);
        for (int cx = minCx; cx <= maxCx; cx++)
        for (int cz = minCz; cz <= maxCz; cz++)
        {
            if (!shellGrid.TryGetValue(GarrisonMath.ShellCellKey(cx, cz), out List<GameObject> cell)) continue;
            for (int i = 0; i < cell.Count; i++)
                TryAddCandidate(cell[i], targetScene, center, radius, seen, result);
        }
    }

    internal bool IsMissionRooftopAvailable(int id)
    {
        if (!BoscaliMission.FortificationsAllowed) return false;
        for (int i = 0; i < shellCatalogue.Count; i++)
        {
            GameObject shell = shellCatalogue[i];
            if (shell == null || shell.GetInstanceID() != id) continue;
            Building building = shell.GetComponentInParent<Building>();
            return shell.activeInHierarchy && !GarrisonOccupancy.IsOccupied(shell) &&
                (building == null || !building.disabled);
        }
        return false;
    }

    internal bool TryMissionRooftop(float x, float z, out int id, out float roofX, out float roofZ)
    {
        id = 0; roofX = roofZ = 0f;
        if (!BoscaliMission.FortificationsAllowed || !GameAccess.IsServer()) return false;
        float best = GarrisonMath.FallbackZoneSearchRadius * GarrisonMath.FallbackZoneSearchRadius;
        float reach = GarrisonMath.FallbackZoneSearchRadius + GarrisonMath.ZoneSearchPadding;
        GarrisonMath.ShellGridBounds(x, z, reach, GarrisonMath.ShellGridCellSize,
            out int minCx, out int maxCx, out int minCz, out int maxCz);
        for (int cx = minCx; cx <= maxCx; cx++)
        for (int cz = minCz; cz <= maxCz; cz++)
        {
            if (!shellGrid.TryGetValue(GarrisonMath.ShellCellKey(cx, cz), out List<GameObject> cell)) continue;
            for (int i = 0; i < cell.Count; i++)
            {
                GameObject shell = cell[i];
                if (shell == null || !shell.activeInHierarchy || GarrisonOccupancy.IsOccupied(shell) ||
                    GarrisonMath.IsCriticalName(shell.name)) continue;
                Bounds bounds = GetShellBounds(shell);
                if (!GarrisonMath.IsShellSizeEligible(bounds.size.x, bounds.size.y, bounds.size.z,
                    RooftopPlacement.MinRoofSpan, RooftopPlacement.MinRoofSpan)) continue;
                Vector3 global = bounds.center.ToGlobalPosition().AsVector3();
                float distance = GarrisonMath.FlatDistanceSq(global.x - x, global.z - z);
                if (distance >= best) continue;
                Building building = shell.GetComponentInParent<Building>();
                if (building != null && (building.disabled || building.NetworkHQ != null)) continue;
                if (!Physics.Raycast(bounds.center + Vector3.up * (bounds.extents.y + 20f), Vector3.down,
                    out RaycastHit hit, 60f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore) ||
                    hit.normal.y < 0.95f || hit.point.y <= Datum.LocalSeaY + 1f ||
                    !(hit.collider.transform == shell.transform || hit.collider.transform.IsChildOf(shell.transform))) continue;
                best = distance; id = shell.GetInstanceID(); roofX = global.x; roofZ = global.z;
            }
        }
        return id != 0;
    }

    private void TryAddCandidate(
        GameObject shell, Scene targetScene, Vector3 center, float radius,
        HashSet<int> seen, List<GameObject> result)
    {
        if (shell == null || !shell.activeInHierarchy || GarrisonOccupancy.IsOccupied(shell) ||
            !shell.scene.IsValid() || (targetScene.IsValid() && shell.scene != targetScene)) return;
        Building networkBuilding = shell.GetComponentInParent<Building>();
        if (networkBuilding != null && (networkBuilding.disabled || networkBuilding.NetworkHQ != null)) return;
        int id = shell.GetInstanceID();
        if (seen.Contains(id) || GarrisonMath.IsCriticalName(shell.name)) return;
        Vector3 origin = shell.transform.position - center;
        Bounds bounds = GetShellBounds(shell);
        Vector3 delta = bounds.center - center;
        if (!GarrisonMath.IsCandidateInRange(origin.x, origin.z, delta.x, delta.z, radius,
            bounds.size.x, bounds.size.y, bounds.size.z))
            return;
        seen.Add(id);
        result.Add(shell);
    }

    private bool RefreshCatalogue()
    {
        if (Time.unscaledTime < nextCatalogueAt) return false;
        nextCatalogueAt = Time.unscaledTime + GarrisonMath.CatalogueRefreshCooldown;
        RebuildShellCatalogue();
        return true;
    }

    private bool FitsNest(GameObject shell)
    {
        Bounds bounds = GetShellBounds(shell);
        return bounds.size.x >= RooftopPlacement.MinRoofSpan && bounds.size.z >= RooftopPlacement.MinRoofSpan;
    }

    private void RebuildShellCatalogue()
    {
        shellCatalogue.Clear();
        shellGrid.Clear();
        seenShells.Clear();
        MapBuilding[] mapBuildings = UnityEngine.Object.FindObjectsByType<MapBuilding>(FindObjectsSortMode.None);
        for (int i = 0; i < mapBuildings.Length && shellCatalogue.Count < GarrisonMath.MaxCatalogue; i++)
        {
            MapBuilding building = mapBuildings[i];
            if (building == null || !building.gameObject.scene.IsValid()) continue;
            GameObject go = building.gameObject;
            int id = go.GetInstanceID();
            if (!seenShells.Add(id)) continue;
            shellCatalogue.Add(go);
            if (!shellBounds.ContainsKey(id))
            {
                Bounds b = CalculateBounds(go);
                b.center -= go.transform.position;
                shellBounds[id] = b;
            }
            // Keyed in global space: the floating origin moves every building, the grid is built once.
            GlobalPosition pos = go.transform.position.ToGlobalPosition();
            long cellKey = Deterministic.CellKey(pos.x, pos.z, GarrisonMath.ShellGridCellSize);
            if (!shellGrid.TryGetValue(cellKey, out List<GameObject> cell))
            {
                cell = new List<GameObject>(16);
                shellGrid[cellKey] = cell;
            }
            cell.Add(go);
        }
        if (shellBounds.Count > seenShells.Count)
        {
            emptyKeys.Clear();
            foreach (int cachedId in shellBounds.Keys)
                if (!seenShells.Contains(cachedId)) emptyKeys.Add(cachedId);
            for (int i = 0; i < emptyKeys.Count; i++)
                shellBounds.Remove(emptyKeys[i]);
            emptyKeys.Clear();
        }
        seenShells.Clear();
        if (Diagnostics != null && Diagnostics.VerboseLogging.Value)
            Plugin.Logger.LogInfo($"Cached {shellCatalogue.Count} civilian shells in {shellGrid.Count} spatial cells for garrison searches.");
    }

    private Bounds GetShellBounds(GameObject shell)
    {
        int id = shell.GetInstanceID();
        if (!shellBounds.TryGetValue(id, out Bounds bounds))
        {
            bounds = CalculateBounds(shell);
            bounds.center -= shell.transform.position;
            shellBounds[id] = bounds;
        }
        bounds.center += shell.transform.position;
        return bounds;
    }

    private static Bounds CalculateBounds(GameObject root)
    {
        boundsRenderers.Clear();
        root.GetComponentsInChildren(true, boundsRenderers);
        Bounds bounds = new Bounds(root.transform.position, Vector3.one * 4f);
        bool found = false;
        for (int i = 0; i < boundsRenderers.Count; i++)
        {
            Renderer renderer = boundsRenderers[i];
            if (renderer == null || renderer is ParticleSystemRenderer || !renderer.gameObject.activeInHierarchy) continue;
            if (!found) { bounds = renderer.bounds; found = true; }
            else bounds.Encapsulate(renderer.bounds);
        }
        boundsRenderers.Clear();
        return bounds;
    }

    private static Vector3 AirbaseCenter(Airbase airbase) =>
        airbase.center != null ? airbase.center.position : airbase.transform.position;

    private static string GetAirbaseName(Airbase airbase) =>
        airbase == null ? "Zone"
        : !string.IsNullOrEmpty(airbase.NetworknetworkUniqueName)
            ? airbase.NetworknetworkUniqueName
            : airbase.name;
}
