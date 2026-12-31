using System;
using System.Collections.Generic;
using Mirage;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Runtime;

internal sealed class ModularBaseService : MonoBehaviour, ITickRunner, ISceneService, IModularBasePort
{
    public const string NamePrefix = "MB#";
    private const float RepairTickIntervalSeconds = 1.0f;

    public static ModularBaseService Active { get; private set; }

    public static bool ShouldRetireLegacySeaFortSpawns =>
        Active != null && Active.cachedEnabled && Active.cachedReplaceSeaFortSpawns;

    public bool OverlayEnabled => cachedEnabled && cachedShowMapOverlay;

    private readonly struct PendingSpawn
    {
        public readonly string Id;
        public readonly string Name;
        public readonly BaseGeography Geography;
        public readonly BaseTier Tier;
        public readonly float X;
        public readonly float Y;
        public readonly float Z;
        public readonly float Heading;
        public readonly byte Side;

        public PendingSpawn(string id, string name, BaseGeography geo, BaseTier tier,
            float x, float y, float z, float heading, byte side)
        {
            Id = id;
            Name = name;
            Geography = geo;
            Tier = tier;
            X = x;
            Y = y;
            Z = z;
            Heading = heading;
            Side = side;
        }
    }

    private readonly Queue<PendingSpawn> missionInitQueue = new Queue<PendingSpawn>(16);
    private readonly List<ModularBaseView> snapshotCache = new List<ModularBaseView>(16);
    private ModularBaseSettings settings;
    private bool cachedEnabled, cachedReplaceSeaFortSpawns, cachedShowMapOverlay, cachedVanillaFallback;
    private bool settingsSubscribed;
    private ClientObjectManager lastRegisteredObjects;
    private bool missionInitialized;
    private bool subscribed;
    private bool snapshotDirty = true;
    private float repairAccum;
    private int serial;

    public int Count => ModularBaseLibrary.RuntimeSet.Count;

    public void Configure(ModularBaseSettings value)
    {
        UnsubscribeSettings();
        settings = value;
        RefreshCachedSettings();
        SubscribeSettings();
    }

    private void RefreshCachedSettings()
    {
        if (settings == null)
        {
            cachedEnabled = cachedReplaceSeaFortSpawns = cachedShowMapOverlay = cachedVanillaFallback = false;
            return;
        }
        cachedEnabled = settings.Enabled.Value;
        cachedReplaceSeaFortSpawns = settings.ReplaceSeaFortSpawns.Value;
        cachedShowMapOverlay = settings.ShowMapOverlay.Value;
        cachedVanillaFallback = settings.VanillaFallback.Value;
    }

    private void OnSettingChanged(object sender, EventArgs args) => RefreshCachedSettings();

    private void SubscribeSettings()
    {
        if (settingsSubscribed || settings == null) return;
        settings.Enabled.SettingChanged += OnSettingChanged;
        settings.ReplaceSeaFortSpawns.SettingChanged += OnSettingChanged;
        settings.ShowMapOverlay.SettingChanged += OnSettingChanged;
        settings.VanillaFallback.SettingChanged += OnSettingChanged;
        settingsSubscribed = true;
    }

    private void UnsubscribeSettings()
    {
        if (!settingsSubscribed || settings == null) return;
        settings.Enabled.SettingChanged -= OnSettingChanged;
        settings.ReplaceSeaFortSpawns.SettingChanged -= OnSettingChanged;
        settings.ShowMapOverlay.SettingChanged -= OnSettingChanged;
        settings.VanillaFallback.SettingChanged -= OnSettingChanged;
        settingsSubscribed = false;
    }

    private void Awake()
    {
        Active = this;
        SubscribeEvents();
    }

    private void OnDestroy()
    {
        UnsubscribeEvents();
        UnsubscribeSettings();
        if (ReferenceEquals(Active, this)) Active = null;
        settings = null;
        RefreshCachedSettings();
    }

    public void ResetForScene()
    {
        missionInitQueue.Clear();
        snapshotCache.Clear();
        lastRegisteredObjects = null;
        missionInitialized = false;
        snapshotDirty = true;
        repairAccum = 0f;
        serial = 0;
        ModularBaseLibrary.ResetForScene();
    }

    void ITickRunner.Tick(float dt)
    {
        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        ClientObjectManager objects = manager != null ? manager.ClientObjectManager : null;
        if (objects != null && !ReferenceEquals(objects, lastRegisteredObjects))
        {
            ModularBaseTemplates.EnsureRegistered();
            if (GameAccess.EncyclopediaOrNull != null)
                lastRegisteredObjects = objects;
        }
        if (!cachedEnabled || !MissionManager.IsRunning)
            return;

        if (GameAccess.IsServer())
        {
            // Lock and enqueue mission-start bases ONCE at mission initialization (t = 0); never mid-game!
            if (!missionInitialized)
            {
                missionInitialized = true;
                EnqueueMissionStartBases();
            }

            if (missionInitQueue.Count > 0)
            {
                PendingSpawn next = missionInitQueue.Dequeue();
                SpawnSingle(next);
            }

            repairAccum += dt;
            if (repairAccum >= RepairTickIntervalSeconds)
            {
                float step = repairAccum;
                repairAccum = 0f;
                IReadOnlyList<IBaseRuntimeEntry> items = ModularBaseLibrary.RuntimeSet.Items;
                for (int i = 0; i < items.Count; i++)
                    if (items[i].TickRepair(step)) snapshotDirty = true;
                snapshotDirty = true;
            }
        }
    }

    public IReadOnlyList<ModularBaseView> Snapshot()
    {
        if (snapshotDirty)
        {
            snapshotDirty = false;
            snapshotCache.Clear();
            IReadOnlyList<IBaseRuntimeEntry> items = ModularBaseLibrary.RuntimeSet.Items;
            for (int i = 0; i < items.Count; i++)
                snapshotCache.Add(items[i].SnapshotView());
        }
        return snapshotCache;
    }

    public float SectorSlowdownFactor(byte side, float x, float z)
    {
        IReadOnlyList<ModularBaseView> views = Snapshot();
        float combined = 0f;
        for (int i = 0; i < views.Count; i++)
        {
            ModularBaseView v = views[i];
            if (v.Destroyed || v.ActiveModules <= 0 || v.Side == 0 || v.Side == side) continue;
            float dx = v.X - x;
            float dz = v.Z - z;
            float dist = Mathf.Sqrt(dx * dx + dz * dz);
            float contrib = ModularBaseGeoRules.SlowdownContribution(
                v.SlowdownFactor, v.SlowdownRadiusM, v.FootprintRadius, v.Integrity01, v.CoreAlive, dist);
            if (contrib > 0f)
                combined = ModularBaseGeoRules.CombineSlowdowns(combined, contrib);
        }
        return combined;
    }

    public bool TryContributeExternalRepair(Vector3 worldPos, byte side, float strength)
    {
        if (strength <= 0f || !GameAccess.IsServer()) return false;
        IReadOnlyList<IBaseRuntimeEntry> items = ModularBaseLibrary.RuntimeSet.Items;
        IBaseRuntimeEntry nearest = null;
        float bestDistSq = 2500f * 2500f;
        for (int i = 0; i < items.Count; i++)
        {
            IBaseRuntimeEntry entry = items[i];
            if (entry.Side != side) continue;
            Vector3 gp = entry.GlobalPos;
            float dx = gp.x - worldPos.x;
            float dz = gp.z - worldPos.z;
            float dSq = dx * dx + dz * dz;
            if (dSq < bestDistSq) { bestDistSq = dSq; nearest = entry; }
        }
        if (nearest == null) return false;
        bool added = nearest.TryAddExternalRepairReserve(Mathf.Min(strength * 0.25f, 40f));
        if (added) snapshotDirty = true;
        return added;
    }

    private void EnqueueMissionStartBases()
    {
        MapEntry loaded = MapCatalog.Loaded();
        MapManifest.ModularBase[] authored = loaded != null && loaded.Manifest != null
            ? loaded.Manifest.modularBases
            : null;

        if (authored != null && authored.Length > 0)
        {
            for (int i = 0; i < authored.Length; i++)
            {
                MapManifest.ModularBase entry = authored[i];
                if (entry == null) continue;
                if (!ModularBaseCatalogDomain.TryParseGeography(entry.archetype, out BaseGeography geo))
                    geo = BaseGeography.Flat;
                BaseTier tier = ModularBaseCatalogDomain.ClampTier(entry.tier);
                byte side = ModularBaseCatalogDomain.ResolveSide(entry.side);
                float groundY = ModularBaseGeoRules.GroundElevation(geo, entry.y, 0f);
                missionInitQueue.Enqueue(new PendingSpawn(
                    string.IsNullOrEmpty(entry.id) ? "mb_" + i : entry.id,
                    string.IsNullOrEmpty(entry.name) ? ModularBaseCatalogDomain.GeoName(geo) + " " + tier : entry.name,
                    geo, tier, entry.x, groundY, entry.z, entry.heading, side));
            }
            Debug.Log("[ModularBases] Queued " + missionInitQueue.Count + " map.json modular bases at mission start.");
            return;
        }

        if (!cachedVanillaFallback || FactionRegistry.airbaseLookup == null) return;
        var airbases = new List<(string Name, byte Side, float X, float Z)>();
        foreach (Airbase ab in FactionRegistry.airbaseLookup.Values)
        {
            if (ab == null || ab.CurrentHQ == null || ab.GetComponent<Unit>() != null) continue;
            GlobalPosition gp = ab.transform.GlobalPosition();
            airbases.Add((ab.name, FactionSideMap.SideOf(ab.CurrentHQ), gp.x, gp.z));
        }

        string mapKey = loaded != null && loaded.Manifest != null ? loaded.Manifest.id : "vanilla";
        List<BasePresetSite> presets = ModularBaseCatalogDomain.BuildVanillaMissionStartPresets(mapKey, airbases);
        for (int i = 0; i < presets.Count; i++)
        {
            BasePresetSite site = presets[i];
            Vector3 seaLocal = default;
            if (site.Geography == BaseGeography.Sea && !SeaStructureService.FindSite(
                    new GlobalPosition(site.X, 0f, site.Z).ToLocalPosition(),
                    3500f, 11000f, null, out seaLocal))
                continue;
            GlobalPosition spawnPos = site.Geography == BaseGeography.Sea
                ? seaLocal.ToGlobalPosition()
                : new GlobalPosition(site.X, site.Y, site.Z);
            missionInitQueue.Enqueue(new PendingSpawn(
                site.Id, site.Name, site.Geography, site.Tier,
                spawnPos.x, spawnPos.y, spawnPos.z, site.Heading, site.Side));
        }
        Debug.Log("[ModularBases] Queued " + missionInitQueue.Count + " vanilla mission-start bases.");
    }

    private void SpawnSingle(PendingSpawn spec)
    {
        GameObject template = ModularBaseTemplates.Of(spec.Geography, spec.Tier);
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (template == null || spawner == null || !GameAccess.IsServer()) return;

        FactionHQ hq = FactionSideMap.FindHqForSide(spec.Side);
        var globalPos = new GlobalPosition(spec.X, ModularBaseGeoRules.GroundElevation(spec.Geography, spec.Y, 0f), spec.Z);
        Vector3 local = globalPos.ToLocalPosition();
        if (spec.Geography == BaseGeography.Sea) local.y = Datum.LocalSeaY;
        Quaternion rotation = Quaternion.Euler(0f, spec.Heading, 0f);

        GameObject go = Instantiate(template, local, rotation);
        if (go.TryGetComponent<Rigidbody>(out var body))
        {
            body.position = local;
            body.rotation = rotation;
            body.constraints = RigidbodyConstraints.FreezeAll;
            if (spec.Geography != BaseGeography.Sea) body.isKinematic = true;
        }

        ModularBaseController ctrl = go.GetComponent<ModularBaseController>();
        if (ctrl != null)
        {
            ctrl.BaseId = spec.Id;
            ctrl.DisplayName = spec.Name;
            ctrl.SideByte = spec.Side;
            ctrl.HasTargetGlobalY = spec.Geography != BaseGeography.Sea;
            ctrl.TargetGlobalY = globalPos.y;
        }

        Ship ship = go.GetComponent<Ship>();
        ship.NetworkHQ = hq;
        ship.NetworkUniqueName = NamePrefix + spec.Id + ":" + serial++;
        ship.skill = hq != null ? hq.surfaceSkillMultiplier : 1f;
        ship.SetHoldPosition(true);
        if (ship.TryGetComponent(out Airbase airbase)) airbase.SetupAttachedAirbase(ship);
        spawner.ServerObjectManager.Spawn(go.GetComponent<NetworkIdentity>());
        snapshotDirty = true;
    }

    private void SubscribeEvents()
    {
        if (subscribed) return;
        subscribed = true;
        ModularBaseSoGraph g = ModularBaseLibrary.Graph;
        g.RuntimeSet.Changed += OnRuntimeSetChanged;
        g.ModuleDamagedChannel.Subscribe(OnModuleDamaged);
        g.ModuleStateChangedChannel.Subscribe(OnModuleStateChanged);
        g.DestroyedChannel.Subscribe(OnBaseDestroyed);
        g.RepairExhaustedChannel.Subscribe(OnRepairExhausted);
    }

    private void UnsubscribeEvents()
    {
        if (!subscribed) return;
        subscribed = false;
        ModularBaseSoGraph g = ModularBaseLibrary.Graph;
        g.RuntimeSet.Changed -= OnRuntimeSetChanged;
        g.ModuleDamagedChannel.Unsubscribe(OnModuleDamaged);
        g.ModuleStateChangedChannel.Unsubscribe(OnModuleStateChanged);
        g.DestroyedChannel.Unsubscribe(OnBaseDestroyed);
        g.RepairExhaustedChannel.Unsubscribe(OnRepairExhausted);
    }

    private void OnRuntimeSetChanged() => snapshotDirty = true;
    private void OnModuleDamaged(BaseModuleDamagedEvent _) => snapshotDirty = true;
    private void OnModuleStateChanged(BaseModuleStateChangedEvent _) => snapshotDirty = true;

    private void OnBaseDestroyed(BaseDestroyedEvent evt)
    {
        snapshotDirty = true;
        string headline = evt.DisplayName.ToUpperInvariant() + " DESTROYED";
        string detail = "T" + (int)evt.Tier + " " + ModularBaseCatalogDomain.GeoName(evt.Geography).ToUpperInvariant() +
            " · +" + evt.StrategicValue;
        HudBus.Notice("bases", HudTone.Warning, headline, detail);
    }

    private void OnRepairExhausted(BaseRepairExhaustedEvent evt)
    {
        snapshotDirty = true;
        string headline = evt.DisplayName.ToUpperInvariant() + " REPAIR DEPLETED";
        string detail = evt.RebuildsUsed + "/" + evt.MaxRebuilds + " REBUILDS USED";
        HudBus.Notice("bases", HudTone.Caution, headline, detail);
    }
}
