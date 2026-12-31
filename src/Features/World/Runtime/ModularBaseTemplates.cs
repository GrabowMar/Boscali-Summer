using System;
using System.Collections.Generic;
using Mirage;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.World.Domain;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.World.Runtime;

internal struct BaseModuleSlot
{
    public int PointIndex;
    public int MinTier;
    public BaseModuleRole Role;
    public string DisplayName;
    public bool Required;
    public bool IsSpine;
    public float Capacity;
    public Vector3 Center;
    public Vector3 Size;
}

internal sealed class ModularBasePlanCache
{
    public BaseGeography Geography;
    public BaseTier Tier;
    public BaseGridPlan Grid;
}

internal sealed class ModularBaseModuleMeta : MonoBehaviour
{
    public int Geography;
    public int Tier;
    public string PrefabKey = string.Empty;
    public BaseModuleSlot[] Slots = Array.Empty<BaseModuleSlot>();
}

internal static class ModularBaseTemplates
{
    private const int GeoCount = 3;
    private const int TierCount = 3;
    private static readonly GameObject[,] Templates = new GameObject[GeoCount, TierCount];
    private static readonly ModularBasePlanCache[,] PlanCaches = new ModularBasePlanCache[GeoCount, TierCount];

    private static bool tried;
    private static GameObject holder;
    private static ClientObjectManager registeredWith;

    public static GameObject Of(BaseGeography geo, BaseTier tier)
    {
        EnsureDefinitions(GameAccess.EncyclopediaOrNull);
        int g = (int)geo;
        int t = (int)ModularBaseCatalogDomain.ClampTier((int)tier) - 1;
        if (g < 0 || g >= GeoCount || t < 0 || t >= TierCount) return null;
        return Templates[g, t];
    }

    public static bool TryGetPlan(BaseGeography geo, BaseTier tier, out ModularBasePlanCache cache)
    {
        int g = (int)geo;
        int t = (int)ModularBaseCatalogDomain.ClampTier((int)tier) - 1;
        cache = (g >= 0 && g < GeoCount && t >= 0 && t < TierCount) ? PlanCaches[g, t] : null;
        return cache != null;
    }

    public static void EnsureRegistered(bool force = false)
    {
        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        ClientObjectManager objects = manager != null ? manager.ClientObjectManager : null;
        if (objects == null) return;
        if (tried && objects == registeredWith && !force) return;
        EnsureDefinitions(GameAccess.EncyclopediaOrNull);
        if (!tried) return;
        if (objects == registeredWith && !force) return;

        for (int g = 0; g < GeoCount; g++)
            for (int t = 0; t < TierCount; t++)
            {
                GameObject tpl = Templates[g, t];
                if (tpl != null) objects.RegisterPrefab(tpl.GetComponent<NetworkIdentity>());
            }
        registeredWith = objects;
    }

    internal static void EnsureDefinitions(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null) return;
        if (!AssetStore.Has(ModularBaseCatalogDomain.BundleAsset)) return;
        if (!tried) BuildAll(encyclopedia);
        var flat = new List<GameObject>(GeoCount * TierCount);
        for (int g = 0; g < GeoCount; g++)
            for (int t = 0; t < TierCount; t++)
                if (Templates[g, t] != null) flat.Add(Templates[g, t]);
        if (flat.Count > 0) SeaFacility.RegisterDefinitions(encyclopedia, flat.ToArray());
    }

    private static void BuildAll(Encyclopedia encyclopedia)
    {
        tried = true;
        ShipDefinition donor = PickDonor(encyclopedia.ships);
        if (donor == null)
        {
            ModLog.WarnOnce("ModularBase.NoDonor", "[ModularBases] No suitable warship donor (Frigate1) found.");
            return;
        }

        holder = new GameObject("ModularBaseTemplates");
        holder.SetActive(false);
        Object.DontDestroyOnLoad(holder);

        foreach (BaseGeography geo in new[] { BaseGeography.Sea, BaseGeography.Flat, BaseGeography.Mountain })
        {
            BaseArchetypeConfigSO arch = ModularBaseLibrary.Graph.ArchetypeOf(geo);

            foreach (BaseTier tier in new[] { BaseTier.T1, BaseTier.T2, BaseTier.T3 })
            {
                try
                {
                    BaseTierConfigSO tierCfg = ModularBaseLibrary.Graph.TierOf(tier);
                    BaseGridPlan grid = ModularBaseGridCatalog.Build(geo, tier);
                    if (grid == null || grid.Cells == null || grid.Cells.Length == 0) continue;

                    var cache = new ModularBasePlanCache
                    {
                        Geography = geo,
                        Tier = tier,
                        Grid = grid,
                    };
                    PlanCaches[(int)geo, (int)tier - 1] = cache;

                    GameObject built = Refit(encyclopedia, arch, tierCfg, cache, donor);
                    Templates[(int)geo, (int)tier - 1] = built;
                }
                catch (Exception ex)
                {
                    Debug.LogError("[ModularBases] Failed refit " + ModularBaseCatalogDomain.PrefabKey(geo, tier) + ": " + ex);
                }
            }
        }
    }

    private static ShipDefinition PickDonor(List<ShipDefinition> ships)
    {
        ShipDefinition best = null;
        int bestScore = int.MaxValue;
        for (int i = 0; i < ships.Count; i++)
        {
            ShipDefinition def = ships[i];
            if (def == null || def.unitPrefab == null) continue;
            GameObject p = def.unitPrefab;
            if (p.GetComponent<Ship>() == null || p.GetComponent<ShipPart>() == null) continue;
            int turrets = p.GetComponentsInChildren<Turret>(true).Length;
            int parts = p.GetComponentsInChildren<ShipPart>(true).Length;
            if (turrets == 0 || parts < 6 || p.GetComponent<Airbase>() == null ||
                p.GetComponentsInChildren<Hangar>(true).Length != 1 || def.shipType == SeaFacility.PlatformType)
                continue;
            if (def.jsonKey == "Frigate1") return def;
            int score = -turrets * 100 - parts;
            if (score < bestScore) { bestScore = score; best = def; }
        }
        return best;
    }

    private struct GridMountSlot
    {
        public Transform Parent;
        public Vector3 LocalOffset;
        public float YawDeg;
        public MountKind Kind;
    }

    private static GameObject Refit(
        Encyclopedia encyclopedia,
        BaseArchetypeConfigSO arch,
        BaseTierConfigSO tierCfg,
        ModularBasePlanCache cache,
        ShipDefinition donor)
    {
        BaseGeography geo = cache.Geography;
        BaseTier tier = cache.Tier;
        BaseGridPlan grid = cache.Grid;

        GameObject go = Object.Instantiate(donor.unitPrefab, holder.transform);
        go.name = grid.Key;
        Transform root = go.transform;
        root.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        Ship ship = go.GetComponent<Ship>();
        ShipPart rootPart = go.GetComponent<ShipPart>();

        var mounts = new List<Transform>();
        var turretOf = new Dictionary<Transform, Transform>();
        var kinds = new Dictionary<Transform, MountKind>();
        var controllers = new HashSet<Transform>();
        var fixedLaunchers = new HashSet<Transform>();

        foreach (Turret turret in go.GetComponentsInChildren<Turret>(true))
        {
            Transform r = turret.transform;
            if (r == root) continue;
            while (r.parent != root && r.parent.GetComponent<ShipPart>() == null) r = r.parent;
            if (Under(r, mounts)) continue;
            mounts.RemoveAll(m => m.IsChildOf(r));
            mounts.Add(r);
            turretOf[r] = turret.transform;
            bool missile = r.GetComponentInChildren<MissileLauncher>(true) != null;
            if (turret.weaponStations is WeaponStation[] stations)
                foreach (WeaponStation station in stations)
                    foreach (Weapon weapon in station.Weapons)
                        missile |= weapon is MissileLauncher;
            kinds[r] = missile ? MountKind.Missile : MountKind.Gun;
            if (missile && r.GetComponentInChildren<Weapon>(true) == null) controllers.Add(r);
        }

        foreach (MissileLauncher launcher in go.GetComponentsInChildren<MissileLauncher>(true))
        {
            if (Under(launcher.transform, mounts)) continue;
            Transform r = launcher.transform;
            if (launcher.launchTransforms is Transform[] launchPts)
                foreach (Transform pt in launchPts)
                    if (pt != null && !pt.IsChildOf(r)) pt.SetParent(r, true);
            mounts.Add(r);
            turretOf[r] = r;
            kinds[r] = MountKind.Missile;
            fixedLaunchers.Add(r);
        }

        var stores = new List<Transform>();
        var hull = new List<ShipPart>();
        foreach (UnitPart part in go.GetComponentsInChildren<UnitPart>(true))
        {
            if (part == rootPart || Under(part.transform, mounts)) continue;
            if (part is ShipPart shipPart) hull.Add(shipPart);
            else if (!Under(part.transform, stores)) stores.Add(part.transform);
        }
        var kept = new List<Transform>(mounts);
        kept.AddRange(stores);

        var low = new HashSet<Renderer>();
        var top = new HashSet<Renderer>();
        foreach (LODGroup group in go.GetComponentsInChildren<LODGroup>(true))
        {
            LOD[] lods = group.GetLODs();
            for (int i = 0; i < lods.Length; i++)
                foreach (Renderer r in lods[i].renderers)
                    if (r != null) (i == 0 ? top : low).Add(r);
            Object.DestroyImmediate(group);
        }
        foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
        {
            if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;
            if (Under(r.transform, mounts) && (!low.Contains(r) || top.Contains(r))) continue;
            r.forceRenderingOff = true;
            if (r.TryGetComponent<MeshFilter>(out var filter)) filter.sharedMesh = null;
        }

        foreach (WaterEffect wake in go.GetComponentsInChildren<WaterEffect>(true))
            wake.gameObject.SetActive(false);

        if (arch.DisableWaterEffects)
        {
            foreach (AudioSource audio in go.GetComponentsInChildren<AudioSource>(true))
            {
                if (audio == null || audio.GetComponentInParent<Turret>() != null || audio.GetComponentInParent<Weapon>() != null)
                    continue;
                audio.playOnAwake = false;
                audio.loop = false;
                audio.mute = true;
                audio.clip = null;
            }
            if (go.TryGetComponent<ShipAI>(out var shipAi))
                shipAi.enabled = false;
        }

        PhysicsMaterial surface = null;
        foreach (Collider c in go.GetComponentsInChildren<Collider>(true))
            if (c.sharedMaterial != null) { surface = c.sharedMaterial; break; }
        foreach (Transform t in kept) t.SetParent(root, true);
        foreach (ShipPart part in hull) part.transform.SetParent(root, true);
        foreach (Collider c in go.GetComponentsInChildren<Collider>(true))
            if (!Under(c.transform, kept)) Object.DestroyImmediate(c);

        // Slot 0 is the indestructible root Foundation holding all structural grid tiles.
        ArmorProperties donorArmor = rootPart.GetArmorProperties();
        rootPart.hitPoints = 1_000_000f;
        rootPart.disintegrateObjects = Array.Empty<GameObject>();
        ApplyArmorScaled(rootPart, donorArmor, 20f);
        if (root.GetComponent<Collider>() == null)
            Box(root.gameObject, new Vector3(0f, -60f, 0f), Vector3.one, surface);
        root.gameObject.AddComponent<SeaPointTag>().Index = 0;

        var foundationContainer = new GameObject("MBFOUNDATION");
        foundationContainer.layer = root.gameObject.layer;
        foundationContainer.transform.SetParent(root, false);
        foundationContainer.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);

        var slotList = new List<BaseModuleSlot>(grid.Cells.Length)
        {
            new BaseModuleSlot
            {
                PointIndex = 0,
                MinTier = 1,
                Role = BaseModuleRole.Foundation,
                DisplayName = "Foundation Grid",
                Required = false,
                IsSpine = true,
                Capacity = 1_000_000f,
                Center = Vector3.zero,
                Size = new Vector3(10f, 4f, 10f),
            }
        };

        var moduleCells = new List<BaseGridCell>(grid.Cells.Length);
        for (int i = 0; i < grid.Cells.Length; i++)
        {
            BaseGridCell cell = grid.Cells[i];
            if (cell.Role == BaseModuleRole.Foundation)
            {
                GameObject tile = SpawnVisualTile(cell.AssetKey, foundationContainer.transform,
                    "FND_" + i, new Vector3(cell.X, cell.Y, cell.Z), cell.UnityYawDeg, cell.ScaleX, root.gameObject.layer);
                if (tile != null)
                {
                    BoxCollider col = tile.AddComponent<BoxCollider>();
                    col.center = cell.ColliderCenter;
                    col.size = cell.ColliderSize;
                    col.sharedMaterial = surface;
                }
            }
            else
            {
                moduleCells.Add(cell);
            }
        }

        // Assign donor ShipParts to matching module roles so Hangar, Radar, and Critical parts map cleanly.
        var assigned = new ShipPart[moduleCells.Count];
        var critical = new HashSet<ShipPart>(ship.criticalParts);
        TakeModule(moduleCells, assigned, hull, p => Has<Hangar>(p), c => c.Role == BaseModuleRole.VtolPad);
        TakeModule(moduleCells, assigned, hull, p => Has<Radar>(p), c => c.Role == BaseModuleRole.RadarEw);
        TakeModule(moduleCells, assigned, hull, p => Has<TargetDetector>(p), c => c.Role == BaseModuleRole.RadarEw);
        TakeModule(moduleCells, assigned, hull, critical.Contains, c => c.Role == BaseModuleRole.CoreCitadel);
        TakeModule(moduleCells, assigned, hull, critical.Contains, _ => true);
        TakeModule(moduleCells, assigned, hull, _ => true, _ => true);

        var gridMounts = new List<GridMountSlot>(moduleCells.Count);
        Transform padNode = root;
        UnitPart padPart = rootPart;
        Vector3 padLocalPos = Vector3.zero;
        int placedCount = 0;

        for (int m = 0; m < moduleCells.Count; m++)
        {
            int slotIndex = m + 1;
            BaseGridCell cell = moduleCells[m];
            BaseModuleConfigSO modCfg = ModularBaseLibrary.Graph.ModuleConfigOf(cell.Role);
            float scaledHp = Mathf.Max(80f, modCfg.BaseHp * tierCfg.HpMultiplier);
            float armorMult = tierCfg.ArmorMultiplier * modCfg.ArmorScale;

            Transform nodeT;
            UnitPart unitPart;
            if (assigned[m] != null)
            {
                nodeT = assigned[m].transform;
                nodeT.SetParent(root, false);
                nodeT.SetLocalPositionAndRotation(new Vector3(cell.X, cell.Y, cell.Z), Quaternion.Euler(0f, cell.UnityYawDeg, 0f));
                nodeT.localScale = Vector3.one;
                unitPart = assigned[m];
                unitPart.disintegrateObjects = Array.Empty<GameObject>();
                ApplyArmorScaled(unitPart, donorArmor, armorMult);
                placedCount++;
            }
            else
            {
                var cellGo = new GameObject("MBCELL_" + slotIndex);
                cellGo.layer = root.gameObject.layer;
                cellGo.transform.SetParent(root, false);
                cellGo.transform.SetLocalPositionAndRotation(new Vector3(cell.X, cell.Y, cell.Z), Quaternion.Euler(0f, cell.UnityYawDeg, 0f));
                nodeT = cellGo.transform;
                unitPart = cellGo.AddComponent<UnitPart>();
                unitPart.parentUnit = ship;
                unitPart.mass = 5f;
                unitPart.criticalPart = false;
                unitPart.structuralThreshold = -1e9f;
                unitPart.disintegrateObjects = Array.Empty<GameObject>();
                unitPart.damageMaterial = new DamageMaterial { renderers = new List<Renderer>(), indices = Array.Empty<byte>() };
                ApplyArmorScaled(unitPart, donorArmor, armorMult);
            }
            unitPart.hitPoints = scaledHp;

            BoxCollider box = nodeT.gameObject.AddComponent<BoxCollider>();
            box.center = cell.ColliderCenter;
            box.size = cell.ColliderSize;
            box.sharedMaterial = surface;
            nodeT.gameObject.AddComponent<SeaPointTag>().Index = slotIndex;

            SpawnVisualTile(cell.AssetKey, nodeT, "Intact", Vector3.zero, 0f, 1f, root.gameObject.layer);
            GameObject ruinGo = SpawnVisualTile(cell.RuinAssetKey, nodeT, "Ruin", Vector3.zero, 0f, 1f, root.gameObject.layer);
            if (ruinGo != null) ruinGo.SetActive(false);

            if (cell.Role == BaseModuleRole.VtolPad)
            {
                padNode = nodeT;
                padPart = unitPart;
                padLocalPos = new Vector3(cell.X, cell.Y, cell.Z);
            }

            if (cell.MountKind != GridMountKind.None)
            {
                MountKind mk = cell.MountKind == GridMountKind.Missile ? MountKind.Missile
                    : cell.MountKind == GridMountKind.Gun ? MountKind.Gun
                    : MountKind.Store;
                gridMounts.Add(new GridMountSlot
                {
                    Parent = nodeT,
                    LocalOffset = cell.MountOffset,
                    YawDeg = cell.UnityYawDeg,
                    Kind = mk,
                });
            }

            slotList.Add(new BaseModuleSlot
            {
                PointIndex = slotIndex,
                MinTier = cell.MinTier,
                Role = cell.Role,
                DisplayName = cell.DisplayName,
                Required = true,
                IsSpine = true,
                Capacity = scaledHp,
                Center = cell.ColliderCenter,
                Size = cell.ColliderSize,
            });
        }

        // Stow unused donor hull parts cleanly below datum.
        for (int i = 0; i < hull.Count; i++)
        {
            Transform t = hull[i].transform;
            t.SetLocalPositionAndRotation(new Vector3(0f, -60f - 2f * i, 0f), Quaternion.identity);
            Box(t.gameObject, Vector3.zero, Vector3.one, surface);
        }

        PlaceMounts(gridMounts, mounts, turretOf, kinds, controllers, fixedLaunchers, stores);

        foreach (Turret turret in go.GetComponentsInChildren<Turret>(true))
        {
            SeaPointTag ownerTag = turret.GetComponentInParent<SeaPointTag>(true);
            UnitPart ownerPart = ownerTag != null ? ownerTag.GetComponent<UnitPart>() : null;
            if (ownerPart != null)
                turret.criticalParts = new[] { ownerPart };
        }

        foreach (UnitPart part in go.GetComponentsInChildren<UnitPart>(true))
            if (part.parentUnit == null && (part.transform.parent == null || part.transform.parent.parent == null ||
                                            part.transform.parent.parent.GetComponent<UnitPart>() == null))
                part.parentUnit = ship;

        ship.criticalParts.Clear();
        foreach (UnitPart part in go.GetComponentsInChildren<UnitPart>(true))
        {
            part.criticalPart = false;
            part.structuralThreshold = -1e9f;
        }

        if (go.TryGetComponent<Rigidbody>(out var body))
        {
            body.constraints = RigidbodyConstraints.FreezeAll;
            if (arch.FreezePhysics) body.isKinematic = true;
        }

        ConfigureAirbase(encyclopedia, go, grid, donor, padNode, padPart, padLocalPos);

        ModularBaseModuleMeta meta = go.AddComponent<ModularBaseModuleMeta>();
        meta.Geography = (int)geo;
        meta.Tier = (int)tier;
        meta.PrefabKey = grid.Key;
        meta.Slots = slotList.ToArray();

        go.AddComponent<ModularBaseController>();
        go.GetComponent<NetworkIdentity>().PrefabHash = ModularBaseCatalogDomain.PrefabHash(geo, tier);

        int unitParts = go.GetComponentsInChildren<UnitPart>(true).Length;
        if (unitParts > 200)
            Debug.LogWarning("[ModularBases] " + grid.Key + " has " + unitParts + " UnitParts; byte ID limit is 255.");
        Debug.Log("[ModularBases] " + grid.Key + " built (" + moduleCells.Count + " modules, " +
                  (grid.Cells.Length - moduleCells.Count) + " foundation tiles, " + placedCount + " donor parts mapped, " +
                  mounts.Count + " weapon mounts, UnitParts=" + unitParts + ")");
        return go;
    }

    private static GameObject SpawnVisualTile(
        string assetKey,
        Transform parent,
        string name,
        Vector3 localPos,
        float yawDeg,
        float scaleX,
        int layer)
    {
        GameObject prefab = ModularBaseLibrary.TilePrefabOf(assetKey);
        GameObject instance;
        if (prefab != null)
        {
            instance = Object.Instantiate(prefab, parent);
            instance.name = name;
        }
        else
        {
            instance = new GameObject(name);
            instance.transform.SetParent(parent, false);
        }
        instance.layer = layer;
        foreach (Transform child in instance.GetComponentsInChildren<Transform>(true))
            child.gameObject.layer = layer;
        instance.transform.SetLocalPositionAndRotation(localPos, Quaternion.Euler(0f, yawDeg, 0f));
        instance.transform.localScale = new Vector3(scaleX, 1f, 1f);
        return instance;
    }

    private static void ConfigureAirbase(
        Encyclopedia encyclopedia,
        GameObject template,
        BaseGridPlan grid,
        ShipDefinition donor,
        Transform padNode,
        UnitPart padPart,
        Vector3 padLocalPos)
    {
        Ship ship = template.GetComponent<Ship>();
        Airbase airbase = template.GetComponent<Airbase>();
        Hangar[] hangars = template.GetComponentsInChildren<Hangar>(true);

        ShipDefinition definition = Object.Instantiate(donor);
        definition.name = definition.jsonKey = grid.Key;
        definition.unitName = grid.UnitName;
        definition.bogeyName = "FORTIFICATION";
        definition.description = "A modular fortified bastion assembled from independent grid cells with bounded repair reserves and layered defenses.";
        definition.shipType = SeaFacility.PlatformType;
        definition.code = "SHP";
        definition.shipInfo = new ShipInfo { mass = definition.mass, topSpeed = 0f };
        definition.mapOrient = false;
        definition.unitPrefab = template;
        ship.definition = definition;

        if (airbase == null) return;

        Transform point = new GameObject("Modular base VTOL point").transform;
        point.SetParent(padNode, false);
        point.SetLocalPositionAndRotation(new Vector3(0f, 0.28f, 0f), Quaternion.Euler(0f, 270f, 0f));
        airbase.center = point;
        airbase.aircraftSelectionTransform = point;

        Transform previewCam = new GameObject("Modular base preview camera").transform;
        previewCam.SetParent(template.transform, false);
        previewCam.localPosition = padLocalPos + new Vector3(-34f, 18f, -28f);
        previewCam.localRotation = Quaternion.LookRotation(new Vector3(34f, -15f, 28f), Vector3.up);
        airbase.fixedCameraTransform = previewCam;
        airbase.runways = Array.Empty<Airbase.Runway>();
        airbase.verticalLandingPoints = padPart != null
            ? new[]
            {
                new Airbase.VerticalLandingPoint
                {
                    point = point,
                    unitPart = padPart,
                    approachAngleRange = 80f,
                    size = SeaFacility.LandingRadius(SeaKind.SeaFort),
                }
            }
            : Array.Empty<Airbase.VerticalLandingPoint>();

        var settings = airbase.airbaseSettings;
        settings.DisplayName = grid.UnitName;
        settings.Disabled = false;

        if (hangars.Length == 0) return;
        var aircraft = new List<AircraftDefinition>();
        foreach (AircraftDefinition candidate in encyclopedia.aircraft)
            if (SeaFacility.Fits(SeaKind.SeaFort, candidate)) aircraft.Add(candidate);
        aircraft.Sort((a, b) => string.CompareOrdinal(a.jsonKey, b.jsonKey));

        Hangar hangar = hangars[0];
        hangar.attachedUnit = ship;
        hangar.availableAircraft = aircraft.ToArray();
        hangar.spawnTransform = point;
        hangar.criticalPart = padPart;
        hangar.waitForOpenBeforeSpawn = false;
        hangar.doors = Array.Empty<HangarDoor>();
        hangar.lights = Array.Empty<HangarLighting>();
    }

    private static void PlaceMounts(
        List<GridMountSlot> slots,
        List<Transform> mounts,
        Dictionary<Transform, Transform> turretOf,
        Dictionary<Transform, MountKind> kinds,
        HashSet<Transform> controllers,
        HashSet<Transform> fixedLaunchers,
        List<Transform> stores)
    {
        if (slots.Count == 0) return;
        var free = new List<int>(slots.Count);
        for (int i = 0; i < slots.Count; i++) free.Add(i);

        var weapons = new List<GridMountSlot>();
        for (int i = 0; i < slots.Count; i++)
            if (slots[i].Kind != MountKind.Store) weapons.Add(slots[i]);

        int spare = 0;
        foreach (Transform mount in mounts)
        {
            MountKind kind = kinds[mount];
            int idx = free.FindIndex(i => slots[i].Kind == kind);
            if (idx < 0) idx = free.FindIndex(i => slots[i].Kind != MountKind.Store);
            GridMountSlot target;
            if (idx >= 0)
            {
                target = slots[free[idx]];
                if (!controllers.Contains(mount)) free.RemoveAt(idx);
            }
            else if (weapons.Count > 0)
            {
                GridMountSlot b = weapons[spare++ % weapons.Count];
                b.LocalOffset += new Vector3(0f, 0f, spare % 2 == 0 ? 1.5f : -1.5f);
                target = b;
            }
            else
            {
                mount.SetLocalPositionAndRotation(new Vector3(0f, -60f, 0f), Quaternion.identity);
                continue;
            }

            PlaceMount(mount, turretOf[mount], target, fixedLaunchers.Contains(mount));
        }

        for (int i = 0; i < stores.Count; i++)
        {
            int idx = free.FindIndex(k => slots[k].Kind == MountKind.Store);
            if (idx >= 0)
            {
                GridMountSlot target = slots[free[idx]];
                free.RemoveAt(idx);
                PlaceMount(stores[i], stores[i], target, false);
            }
            else
            {
                stores[i].SetLocalPositionAndRotation(new Vector3(4f + 2f * i, -60f, 0f), Quaternion.identity);
            }
        }
    }

    private static void PlaceMount(Transform mount, Transform pivot, GridMountSlot target, bool preserveTilt)
    {
        mount.SetParent(target.Parent, false);
        if (preserveTilt)
        {
            float heading = Mathf.Atan2(mount.forward.x, mount.forward.z) * Mathf.Rad2Deg;
            mount.rotation = Quaternion.AngleAxis(target.YawDeg - heading, Vector3.up) * mount.rotation;
        }
        else
        {
            mount.localRotation = Quaternion.identity;
        }

        float low = float.MaxValue;
        foreach (MeshFilter filter in mount.GetComponentsInChildren<MeshFilter>(true))
        {
            Renderer r = filter.GetComponent<Renderer>();
            if (filter.sharedMesh == null || r == null || r.forceRenderingOff) continue;
            low = Mathf.Min(low, LowestLocal(filter.transform, target.Parent, filter.sharedMesh.bounds));
        }
        if (low == float.MaxValue && !preserveTilt)
            foreach (MissileLauncher launcher in mount.GetComponentsInChildren<MissileLauncher>(true))
            {
                if (launcher.launchTransforms is Transform[] points && points.Length > 0)
                    foreach (Transform pt in points) if (pt != null) low = Mathf.Min(low, target.Parent.InverseTransformPoint(pt.position).y);
                else low = Mathf.Min(low, target.Parent.InverseTransformPoint(launcher.transform.position).y);
            }
        if (low == float.MaxValue)
            foreach (BoxCollider box in mount.GetComponentsInChildren<BoxCollider>(true))
                low = Mathf.Min(low, LowestLocal(box.transform, target.Parent, new Bounds(box.center, box.size)));
        if (low == float.MaxValue) low = target.Parent.InverseTransformPoint(pivot.position).y;

        Vector3 localCur = target.Parent.InverseTransformPoint(pivot.position);
        mount.localPosition += new Vector3(
            target.LocalOffset.x - localCur.x,
            target.LocalOffset.y - low,
            target.LocalOffset.z - localCur.z);
    }

    private static float LowestLocal(Transform t, Transform refParent, Bounds b)
    {
        float low = float.MaxValue;
        for (int i = 0; i < 8; i++)
        {
            var corner = new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z);
            low = Mathf.Min(low, refParent.InverseTransformPoint(t.TransformPoint(corner)).y);
        }
        return low;
    }

    private static void ApplyArmorScaled(UnitPart part, ArmorProperties baseArmor, float scale)
    {
        if (part == null) return;
        float s = Mathf.Max(0.25f, scale);
        ArmorProperties armor = baseArmor;
        armor.pierceTolerance = Mathf.Max(0.01f, armor.pierceTolerance * s);
        armor.blastTolerance = Mathf.Max(0.01f, armor.blastTolerance * s);
        armor.fireTolerance = Mathf.Max(0.01f, armor.fireTolerance * s);
        part.armorProperties = armor;
    }

    private static void TakeModule(
        List<BaseGridCell> cells,
        ShipPart[] assigned,
        List<ShipPart> pool,
        Predicate<ShipPart> partPred,
        Predicate<BaseGridCell> cellPred)
    {
        for (int i = 0; i < cells.Count; i++)
        {
            if (assigned[i] != null || !cellPred(cells[i])) continue;
            int at = pool.FindIndex(partPred);
            if (at < 0) return;
            assigned[i] = pool[at];
            pool.RemoveAt(at);
        }
    }

    private static bool Has<T>(ShipPart part) where T : Component => part.GetComponentInChildren<T>(true) != null;

    private static bool Under(Transform t, List<Transform> roots)
    {
        for (int i = 0; i < roots.Count; i++)
            if (t == roots[i] || t.IsChildOf(roots[i])) return true;
        return false;
    }

    private static void Box(GameObject on, Vector3 centre, Vector3 size, PhysicsMaterial surface)
    {
        BoxCollider box = on.AddComponent<BoxCollider>();
        box.center = centre;
        box.size = size;
        box.sharedMaterial = surface;
    }
}
