using System.Collections.Generic;
using System.IO.Compression;
using System.IO;
using System.Linq;
using System.Reflection;
using System;
using UnityEngine.Rendering.Universal;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using HarmonyLib;
using Mirage;
using NuclearOption.Networking;
using NuclearOption.SavedMission;

namespace BoscaliSummer.Features.Airframes.Runtime;

internal static class Sa74Store
{
    public const string Key = "VG_Sa74N";
    public const string MountKey = "VG_Sa74N_Cargo";
    public const float MassKg = 18000f;
    public const float Price = 74000f;
    private const int PrefabHash = 0x53413734;
    private static readonly Dictionary<string, CargoPair> Pairs = new Dictionary<string, CargoPair>();
    private static MissileDefinition definition;
    private static WeaponInfo info;
    private static MountedMissile donorRail;
    private static ClientObjectManager registeredWith;
    private static StoreRecipe recipe;

    internal readonly struct CargoPair
    {
        public readonly int Lead, Partner;
        public CargoPair(int lead, int partner) { Lead = lead; Partner = partner; }
    }

    public static void Register(ModuleContext context)
    {
        recipe = new StoreRecipe
        {
            Key = MountKey, Donor = VanguardKeys.SkywellMount,
            Carriers = new[] { VanguardKeys.SkywellMount },
            Ready = BuildMissile, Build = BuildMount
        };
        RuntimeStores.Add(recipe);
        context.AddSceneService<Sa74CargoService>(61);
        context.AddSceneService<Sa74Fallout>(62);
        WeatherState.NativeOverride = Sa74Fallout.Winter;
            context.OnTeardown(() => { if (WeatherState.NativeOverride == Sa74Fallout.Winter) WeatherState.NativeOverride = null; });
        context.AddSceneService<Sa74Net>(62);
        context.AddSceneService<Sa74CloudClearance>(63);
        context.AddSceneService<Sa74Mushroom>(63);
        context.AddSceneService<Sa74Particles>(63);
        context.AddSceneService<Sa74Smolder>(63);
        context.AddSceneService<Sa74GroundFx>(63);
        context.AddSceneService<Sa74BlastAudio>(64);
        context.AddSceneService<Sa74Destruction>(64);
    }

    public static bool Is(Missile missile) => missile != null && missile.definition != null && missile.definition.jsonKey == Key;
    public static bool Is(Weapon weapon) => CargoStationRead.Mount(weapon) is WeaponMount mount && mount.jsonKey == MountKey;
    public static bool Is(WeaponMount mount) => mount != null && mount.jsonKey == MountKey;
    public static int PairCount => Pairs.Count;
    public static IEnumerable<string> EligibleAircraft => Pairs.Keys;
    public static bool Pair(string aircraft, out CargoPair pair) { Resolve(); return Pairs.TryGetValue(aircraft ?? "", out pair); }

    private static bool BuildMissile()
    {
        if (definition != null) return true;
        Encyclopedia e = GameAccess.EncyclopediaOrNull;
        if (e == null) return false;

        WeaponMount donor = RuntimeStores.FindMount("bomb_125_double");
        if (donor == null || donor.info == null || donor.info.weaponPrefab == null || donor.prefab == null ||
            donor.info.weaponPrefab.GetComponent<Missile>() == null || donor.prefab.GetComponentInChildren<MountedMissile>(true) == null) return false;
        donorRail = donor.prefab.GetComponentInChildren<MountedMissile>(true);
        Missile donorMissile = donor.info.weaponPrefab.GetComponent<Missile>();
        GameObject prefab = RuntimeStores.Template(donor.info.weaponPrefab, Key);
        Missile missile = prefab.GetComponent<Missile>();
        foreach (Renderer renderer in prefab.GetComponentsInChildren<Renderer>(true)) renderer.enabled = false;
        Sa74Model.Attach(prefab.transform);
        foreach (Collider collider in prefab.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.DestroyImmediate(collider);
        CapsuleCollider body = prefab.AddComponent<CapsuleCollider>();
        body.direction = 2; body.radius = 1.5f; body.height = 8.4f;
        prefab.GetComponent<NetworkIdentity>().PrefabHash = PrefabHash;
        prefab.AddComponent<Sa74Flight>();

        info = UnityEngine.Object.Instantiate(donor.info);
        info.name = "WI_" + Key;
        info.weaponName = "SA-74N";
        info.shortName = "SA-74N";
        info.description = "74-megaton strategic gravity bomb. One 18-tonne weapon consumes both cargo slots. Impact detonation permanently devastates the mission map and starts fallout, radioactive ash and nuclear winter until the mission ends. Requires three seconds and 400 metres of separation to arm. ESCAPE BEFORE IMPACT.";
        info.weaponPrefab = prefab;
        info.massPerRound = MassKg;
        info.costPerRound = Price;
        info.blastDamage = 74000000000f;
        info.pierceDamage = 0f;
        info.airburstHeight = 0f;
        info.nuclear = info.strategic = info.bomb = true;
        info.cargo = info.troops = info.sling = info.missile = info.glideBomb = info.laserGuided = false;

        definition = UnityEngine.Object.Instantiate((MissileDefinition)donorMissile.definition);
        definition.name = definition.jsonKey = Key;
        definition.unitName = "SA-74N";
        definition.description = info.description;
        definition.mass = MassKg;
        definition.value = Price;
        definition.length = 8.4f; definition.width = 3.4f; definition.height = 3f;
        definition.radarSize = 10f;
        definition.unitPrefab = prefab;
        missile.definition = definition;
        missile.info = info;
        missile.mass = MassKg;
        missile.blastYield = 0f;
        missile.pierceDamage = 0f;
        missile.impactFuse = true;
        missile.impactFuseDelay = 0f;
        missile.finArea = 5f;
        missile.torque = 0f;
        missile.foldingFins = Array.Empty<Missile.FoldingFin>();
        missile.proxyFuse = null;
        foreach (Missile.Motor motor in missile.motors)
        {
            motor.thrust = 0f; motor.fuelMass = 0f;
        }
        RuntimeStores.AppendMissile(definition);
        EnsureRegistered(false);
        return true;
    }

    private static void BuildMount(WeaponMount mount)
    {
        GameObject source = mount.prefab;
        MountedCargo sourceCargo = source.GetComponentInChildren<MountedCargo>(true);
        if (sourceCargo == null) throw new InvalidOperationException("SKYWELL cargo anchor is missing");
        Vector3 anchor = source.transform.InverseTransformPoint(sourceCargo.transform.position);
        Quaternion rotation = Quaternion.Inverse(source.transform.rotation) * sourceCargo.transform.rotation;
        var root = new GameObject(MountKey);
        root.transform.SetParent(RuntimeStores.Holder, false);
        MountedMissile rail = UnityEngine.Object.Instantiate(donorRail, root.transform);
        mount.prefab = root;
        UnityEngine.Object.DestroyImmediate(source);
        rail.name = "SA74N_CargoRelease";
        rail.transform.SetLocalPositionAndRotation(anchor, rotation);
        rail.transform.localScale = Vector3.one;
        rail.gameObject.SetActive(true);
        rail.info = info;
        foreach (Renderer renderer in rail.GetComponentsInChildren<Renderer>(true)) renderer.enabled = false;
        foreach (Collider collider in rail.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
        Sa74Model.Attach(rail.transform);
        rail.railDirection = MountedMissile.RailDirection.Down;
        rail.railSpeed = 6f;
        rail.railLength = 3f;
        rail.railDelay = 1.5f;
        mount.info = info;
        mount.mountName = "SA-74N (both cargo slots)";
        mount.Cargo = true;
        mount.Troops = mount.missileBay = mount.turret = mount.radar = mount.countermeasure = false;
        mount.ammo = 1;
        mount.mass = MassKg;
        mount.emptyMass = 150f;
        mount.drag = 8f;
        mount.RCS = 12f;
        mount.prefab.AddComponent<Sa74Seat>();
    }

    private static bool IsNativeCargo(WeaponMount mount) => mount != null && !Is(mount) && mount.prefab != null &&
        mount.prefab.GetComponentInChildren<MountedCargo>(true) != null;

    public static void Resolve()
    {
        WeaponMount store = RuntimeStores.Mount(MountKey);
        Encyclopedia e = GameAccess.EncyclopediaOrNull;
        if (store == null || e == null) return;
        foreach (AircraftDefinition aircraft in e.aircraft)
        {
            if (aircraft == null || aircraft.unitPrefab == null || Pairs.ContainsKey(aircraft.jsonKey)) continue;
            WeaponManager manager = aircraft.unitPrefab.GetComponentInChildren<WeaponManager>(true);
            HardpointSet[] sets = manager != null ? manager.hardpointSets : null;
            if (sets == null || !sets.Any(s => s.weaponOptions.Contains(store))) continue;
            var cargo = new List<int>();
            for (int i = 0; i < sets.Length; i++)
                if (sets[i].hardpoints.Count == 1 && sets[i].weaponOptions.Any(IsNativeCargo)) cargo.Add(i);
            CargoPair pair;
            if (cargo.Count >= 2) pair = new CargoPair(cargo[0], cargo[1]);
            else if (cargo.Count == 1 && sets[cargo[0]].weaponOptions.Any(m => IsNativeCargo(m) && m.prefab.GetComponentsInChildren<MountedCargo>(true).Length >= 2))
                pair = new CargoPair(cargo[0], cargo[0]);
            else { foreach (HardpointSet set in sets) set.weaponOptions.Remove(store); continue; }
            Pairs[aircraft.jsonKey] = pair;
            for (int i = 0; i < sets.Length; i++) if (i != pair.Lead) sets[i].weaponOptions.Remove(store);
            foreach (Aircraft live in UnitRegistry.allAircraft)
                if (live.definition == aircraft && live.weaponManager != null)
                    for (int i = 0; i < live.weaponManager.hardpointSets.Length; i++)
                        if (i != pair.Lead) live.weaponManager.hardpointSets[i].weaponOptions.Remove(store);
            Debug.Log("[Vanguard] SA-74N consumes both cargo slots on " + aircraft.jsonKey + " (" + pair.Lead + "," + pair.Partner + ")");
        }
    }

    public static bool Blocks(HardpointSet set, Loadout loadout)
    {
        if (set == null || loadout?.weapons == null) return false;
        Resolve();
        foreach (var entry in Pairs)
        {
            CargoPair pair = entry.Value;
            if (pair.Lead == pair.Partner || pair.Lead >= loadout.weapons.Count || !Is(loadout.weapons[pair.Lead])) continue;
            if (Encyclopedia.Lookup.TryGetValue(entry.Key, out UnitDefinition d) && d != null && d.unitPrefab != null)
            {
                WeaponManager manager = d.unitPrefab.GetComponentInChildren<WeaponManager>(true);
                HardpointSet[] sets = manager != null ? manager.hardpointSets : null;
                if (sets != null && pair.Partner < sets.Length && ReferenceEquals(sets[pair.Partner], set)) return true;
            }
            foreach (Aircraft live in UnitRegistry.allAircraft)
                if (live.definition != null && live.definition.jsonKey == entry.Key && live.weaponManager != null && pair.Partner < live.weaponManager.hardpointSets.Length &&
                    ReferenceEquals(live.weaponManager.hardpointSets[pair.Partner], set)) return true;
        }
        return false;
    }

    public static void Sanitize(Aircraft aircraft)
    {
        if (aircraft == null || aircraft.loadout?.weapons == null || aircraft.weaponManager == null) return;
        Resolve();
        List<WeaponMount> weapons = aircraft.loadout.weapons;
        bool hasPair = Pair(aircraft.definition != null ? aircraft.definition.jsonKey : null, out CargoPair pair);
        for (int i = 0; i < weapons.Count; i++)
            if (Is(weapons[i]) && (!hasPair || i != pair.Lead)) weapons[i] = null;
        if (hasPair && pair.Lead != pair.Partner && pair.Lead < weapons.Count && pair.Partner < weapons.Count && Is(weapons[pair.Lead])) weapons[pair.Partner] = null;
    }

    internal static void EnsureRegistered(bool byGame)
    {
        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        ClientObjectManager objects = manager != null ? manager.ClientObjectManager : null;
        if (objects == null || definition == null || definition.unitPrefab == null) return;
        if (byGame) { registeredWith = objects; return; }
        if (objects == registeredWith || manager.Client == null || !manager.Client.Active) return;
        objects.RegisterPrefab(definition.unitPrefab.GetComponent<NetworkIdentity>());
        registeredWith = objects;
    }
}

internal sealed class Sa74CargoService : MonoBehaviour, ISceneService
{
    private float next;
    public void ResetForScene() { Sa74Store.Resolve(); next = 0f; }

    private void Update()
    {
        if (Time.unscaledTime < next) return;
        next = Time.unscaledTime + 1f;
        Sa74Store.Resolve();
        Sa74Store.EnsureRegistered(false);
    }
}

internal sealed class Sa74Seat : MonoBehaviour
{
    private Aircraft aircraft;
    private MountedMissile rail;
    private float nextDoor;
    private void Awake()
    {
        aircraft = GetComponentInParent<Aircraft>();
        rail = GetComponentInChildren<MountedMissile>(true);
        if (aircraft == null || aircraft.weaponManager == null || !Sa74Store.Pair(aircraft.definition != null ? aircraft.definition.jsonKey : null, out Sa74Store.CargoPair pair)) return;
        HardpointSet[] sets = aircraft.weaponManager.hardpointSets;
        if (pair.Partner == pair.Lead || pair.Partner >= sets.Length || sets[pair.Partner].hardpoints.Count == 0) return;
        Transform other = sets[pair.Partner].hardpoints[0].transform;
        Vector3 shift = (other.position - transform.parent.position) * .5f;
        foreach (MountedMissile rail in GetComponentsInChildren<MountedMissile>(true)) rail.transform.position += shift;
    }

    private void Update()
    {
        if (aircraft == null || aircraft.disabled || rail == null || !rail.gameObject.activeInHierarchy || rail.GetAmmoTotal() <= 0 || Time.time < nextDoor) return;
        nextDoor = Time.time + .5f;
        SkywellVisuals.HoldCargoDoors(aircraft, null);
        SkywellVisuals.ReinforceCargoRamps(aircraft);
    }
}

internal sealed class Sa74Flight : MonoBehaviour
{
    private const string Channel = "vg.sa74";
    private const float ArmingSeconds = 3f;
    private const float ArmingRange = 400f;
    private float releasedAt, nextHud;
    private GlobalPosition releasedFrom;
    private bool detonated;
    private Missile missile;
    private HudLineHandle line;
    private void Awake() => missile = GetComponent<Missile>();
    private void OnEnable()
    {
        releasedAt = Time.timeSinceLevelLoad;
        releasedFrom = transform.GlobalPosition();
        nextHud = 0f;
        detonated = false;
    }
    private float Age => Time.timeSinceLevelLoad - releasedAt;
    private GlobalPosition CarrierPosition => missile != null && missile.owner != null ? missile.owner.GlobalPosition() : releasedFrom;
    public bool Armed => Age >= ArmingSeconds && !FastMath.InRange(transform.GlobalPosition(), CarrierPosition, ArmingRange);

    private void Update()
    {
        if (Time.unscaledTime < nextHud) return;
        nextHud = Time.unscaledTime + 0.1f;
        if (missile == null || missile.disabled || !GameManager.GetLocalAircraft(out Aircraft local) ||
            local == null || missile.owner != local)
        {
            ReleaseLine();
            return;
        }
        if (line == null)
        {
            if (!HudBus.Bound) return;
            VanguardHudFeeds.DeclareChannel(Channel, "FLASHBACK");
            line = VanguardHudFeeds.Acquire(Channel, Channel, missile.persistentID.Id.ToString());
        }
        float range = FastMath.Distance(transform.GlobalPosition(), CarrierPosition);
        float progress = Mathf.Clamp01(Mathf.Min(Age / ArmingSeconds, range / ArmingRange));
        bool armed = Armed && missile.IsArmed();
        line?.Set(armed ? HudTone.Warning : HudTone.Caution, armed ? "ARMED" : "SEPARATING",
            armed ? "CLEAR AREA" : Mathf.RoundToInt(range) + " m", progress);
    }

    private void OnDisable() => ReleaseLine();

    private void ReleaseLine()
    {
        line?.Release();
        line = null;
    }

    public void Impact(Missile missile)
    {
        if (detonated || !GameAccess.IsServer() || missile.disabled) return;
        detonated = true;
        if (Armed && missile.IsArmed()) Sa74Fallout.Detonate(transform.position, missile.owner);
    }
}

internal static class Sa74Model
{
    private const string LodResource = "BoscaliSummer.Vanguard.sa74n.lods.gz";
    private const uint LodMagic = 0x4C374153;
    private static readonly float[] LodHeights = { 0.06f, 0.015f, 0.002f };
    private static GameObject template;
    private static LodMesh[][] distantMeshes;

    private readonly struct LodMesh
    {
        public readonly string Part;
        public readonly Mesh Geometry;

        public LodMesh(string part, Mesh geometry)
        {
            Part = part;
            Geometry = geometry;
        }
    }

    public static GameObject Attach(Transform parent)
    {
        if (template == null) template = Load();
        GameObject copy = UnityEngine.Object.Instantiate(template, parent, false);
        copy.name = "VanguardVisual";
        copy.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        copy.transform.localScale = Vector3.one;
        AttachLods(copy);
        foreach (Transform child in copy.GetComponentsInChildren<Transform>(true)) child.gameObject.layer = parent.gameObject.layer;
        return copy;
    }

    private static GameObject Load()
    {
        AssetBundle bundle = AssetStore.Bundle("BoscaliSummer.Vanguard.sa74n.bundle", 32 * 1024 * 1024);
        GameObject art = bundle == null ? null : bundle.LoadAsset<GameObject>("SA74N_Art");
        if (art == null) throw new InvalidDataException("SA-74N artwork is missing.");
        AssetStore.UseGameShaders(art);
        distantMeshes = LoadLods();
        return art;
    }

    private static void AttachLods(GameObject root)
    {
        var levels = new LOD[LodHeights.Length];
        levels[0] = new LOD(LodHeights[0], root.GetComponentsInChildren<MeshRenderer>(true));
        for (int level = 1; level < levels.Length; level++)
        {
            LodMesh[] parts = distantMeshes[level - 1];
            var renderers = new Renderer[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                LodMesh part = parts[i];
                Transform source = root.transform.Find(part.Part);
                if (source == null || !source.TryGetComponent(out MeshRenderer original))
                    throw new InvalidDataException("SA-74N LOD material part is missing: " + part.Part);
                var child = new GameObject(part.Part + "_LOD" + level);
                Transform transform = child.transform;
                transform.SetParent(root.transform, false);
                transform.SetLocalPositionAndRotation(source.localPosition, source.localRotation);
                transform.localScale = source.localScale;
                child.AddComponent<MeshFilter>().sharedMesh = part.Geometry;
                var renderer = child.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = original.sharedMaterials;
                renderer.shadowCastingMode = original.shadowCastingMode;
                renderer.receiveShadows = original.receiveShadows;
                renderers[i] = renderer;
            }
            levels[level] = new LOD(LodHeights[level], renderers);
        }
        var group = root.AddComponent<LODGroup>();
        group.SetLODs(levels);
        group.RecalculateBounds();
    }

    private static LodMesh[][] LoadLods()
    {
        byte[] lodData = AssetStore.Bytes(LodResource, 16 * 1024 * 1024);
        if (lodData == null) throw new InvalidDataException("SA-74N distant geometry is missing.");
        using var bytes = new MemoryStream(lodData, writable: false);
        using var reader = new BinaryReader(new GZipStream(bytes, CompressionMode.Decompress));
        if (reader.ReadUInt32() != LodMagic || reader.ReadInt32() != 1 || reader.ReadInt32() != LodHeights.Length - 1)
            throw new InvalidDataException("Invalid SA-74N LOD mesh.");
        var levels = new LodMesh[LodHeights.Length - 1][];
        for (int level = 0; level < levels.Length; level++)
        {
            levels[level] = new LodMesh[reader.ReadInt32()];
            for (int i = 0; i < levels[level].Length; i++)
            {
                string name = reader.ReadString();
                levels[level][i] = new LodMesh(name, ReadMesh(reader, name + "_LOD" + (level + 1)));
            }
        }
        return levels;
    }

    private static Mesh ReadMesh(BinaryReader reader, string name)
    {
        int vertexCount = reader.ReadInt32();
        int indexCount = reader.ReadInt32();
        var positions = new Vector3[vertexCount];
        var normals = new Vector3[vertexCount];
        var uv = new Vector2[vertexCount];
        var indices = new int[indexCount];
        for (int i = 0; i < vertexCount; i++)
        {
            positions[i] = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            normals[i] = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            uv[i] = new Vector2(reader.ReadSingle(), reader.ReadSingle());
        }
        for (int i = 0; i < indexCount; i++) indices[i] = reader.ReadInt32();
        var mesh = new Mesh { name = name, vertices = positions, normals = normals, uv = uv, triangles = indices };
        mesh.UploadMeshData(true);
        return mesh;
    }
}

internal sealed class Sa74CloudClearance : MonoBehaviour, ISceneService
{
    private const int Maximum = 4;
    private static readonly int CountId = Shader.PropertyToID("_CloudBlastCount");
    private static readonly int CentersId = Shader.PropertyToID("_CloudBlastA");
    private static readonly int ShapesId = Shader.PropertyToID("_CloudBlastB");
    private readonly Vector4[] centers = new Vector4[Maximum], shapes = new Vector4[Maximum];
    private int previousCount;
    private int previousStamp = int.MinValue, observedEvents = -1;
    private uint observedEpoch;
    private float nextPublish, newestStarted = float.NaN;

    public void ResetForScene() => Clear();
    private void Update()
    {
        float started = Sa74Fallout.Sites.Count > 0 ? Sa74Fallout.Sites[Sa74Fallout.Sites.Count - 1].Started : 0f;
        bool scrubbed = started != newestStarted || observedEvents != Sa74Fallout.Events || observedEpoch != Sa74Fallout.Epoch;
        if (!scrubbed && Time.time < nextPublish) return;
        newestStarted = started; observedEvents = Sa74Fallout.Events; observedEpoch = Sa74Fallout.Epoch;
        nextPublish = Time.time + .1f;
        int count = 0, stamp = 17, shadowStamp = 17;
        for (int i = Sa74Fallout.Sites.Count - 1; i >= 0 && count < Maximum; i--)
        {
            Sa74Fallout.Site site = Sa74Fallout.Sites[i];
            float age = Mathf.Max(0f, Time.time - site.Started);
            // The blast-cleared sky stays clear for the rest of the mission: no refill behind the front.
            const float strength = 1f;
            float radius = Sa74Fallout.FrontRadius(age);
            float edge = Mathf.Max(600f, radius * .045f);
            Vector3 global = site.Position.AsVector3();
            centers[count] = new Vector4(global.x, global.y, global.z, radius);
            shapes[count] = new Vector4(strength, edge, 0f, 0f);
            unchecked { stamp = stamp * 31 + (int)site.Id; stamp = stamp * 31 + (int)(radius / 10f); stamp = stamp * 31 + (int)(strength * 100f); }

            unchecked { shadowStamp = shadowStamp * 31 + (int)site.Id; shadowStamp = shadowStamp * 31 + (int)(radius / 1000f); shadowStamp = shadowStamp * 31 + (int)(strength * 20f); }
            // No history dump for the moving front: the cloud resolve clamps its history to the fresh march around each texel.
            count++;
        }
        if (count == 0) stamp = 0;
        if (count == previousCount && stamp == previousStamp) return;
        var snapshot = count == 0 ? Array.Empty<CloudClearanceSphere>() : new CloudClearanceSphere[count];
        for (int i = 0; i < count; i++) snapshot[i] = new CloudClearanceSphere(centers[i].x, centers[i].y, centers[i].z, centers[i].w, shapes[i].x, shapes[i].y);
        CloudClearance.Publish(snapshot, count == 0 ? 0 : shadowStamp);
        if (!Application.isBatchMode)
        {
            Shader.SetGlobalFloat(CountId, count);
            Shader.SetGlobalVectorArray(CentersId, centers);
            Shader.SetGlobalVectorArray(ShapesId, shapes);
        }
        previousCount = count;
        previousStamp = stamp;
    }
    private void Clear()
    {
        previousCount = 0;
        previousStamp = int.MinValue; observedEvents = -1; newestStarted = float.NaN; nextPublish = 0f;
        CloudClearance.Publish(Array.Empty<CloudClearanceSphere>(), 0);
        if (!Application.isBatchMode) Shader.SetGlobalFloat(CountId, 0f);
    }
    private void OnDestroy() => Clear();
}

internal static class Sa74Exposure
{
    internal static int Apply(Vector3 burst, float radius, PersistentID owner)
    {
        if (!GameAccess.IsServer()) return 0;
        Vector3 eye = burst + Vector3.up * 4f;
        var exposed = new Dictionary<IDamageable, float>();
        foreach (Collider collider in Physics.OverlapSphere(eye, radius, Physics.AllLayers, QueryTriggerInteraction.Ignore))
        {
            var part = collider.GetComponentInParent<IDamageable>();
            // Map buildings collapse with the advancing front (Sa74Destruction), not all at once in the flash.
            if (part == null || part is MapBuilding || exposed.ContainsKey(part)) continue;
            Unit unit = part.GetUnit();
            if (unit != null && (unit.disabled || !unit.IsServer)) continue;
            if (part is UnitPart candidate && (unit == null || candidate.hitPoints <= 0f)) continue;
            Vector3 target = collider.bounds.center;
            float fraction = Vector3.Distance(eye, target) / radius;
            if (fraction >= 1f) continue;
            if (Physics.Linecast(eye, target, out RaycastHit cover, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore)
                && cover.collider != collider && cover.collider.GetComponentInParent<IDamageable>() != part) continue;

            float health = part is UnitPart nativePart ? Mathf.Max(1f, nativePart.hitPoints) : 100f;
            // Lethal near ground zero, except aircraft: the delivering bomber is always inside that range at impact.
            float peak = unit is Aircraft ? .78f : 1.35f;
            exposed.Add(part, Mathf.Max(1f, health * Mathf.Lerp(peak, .2f, fraction)));
        }
        int affected = 0;
        System.Exception failure = null;
        foreach (var entry in exposed)
            if (entry.Key is Component component && component != null)
            {
                try { entry.Key.TakeDamage(0f, 0f, 1f, 0f, entry.Value, owner); affected++; }
                catch (System.Exception error) { failure = error; }
            }
        if (failure != null) Plugin.Logger?.LogWarning("[Vanguard] SA-74N exposure skipped a damage receiver: " + failure.Message);
        return affected;
    }
}

internal static class Sa74PowerCut
{
    private static readonly List<Renderer> renderers = new List<Renderer>();
    private static readonly List<Light> lamps = new List<Light>();
    private static readonly HashSet<Renderer> cutRenderers = new HashSet<Renderer>();
    private static readonly HashSet<Light> cutLamps = new HashSet<Light>();
    private static float next = float.NegativeInfinity;
    private static bool listed;
    private static int buildingRenderers;

    internal static void Tick()
    {
        if (Time.unscaledTime < next) return;
        next = Time.unscaledTime + 2f;
        if (!listed) List();
        for (int i = 0; i < renderers.Count; i++)
            if (renderers[i] != null && renderers[i].enabled) { renderers[i].enabled = false; cutRenderers.Add(renderers[i]); }
        for (int i = 0; i < lamps.Count; i++)
            if (lamps[i] != null && lamps[i].enabled) { lamps[i].enabled = false; cutLamps.Add(lamps[i]); }
    }

    internal static void Reset()
    {
        // Give back only what the blackout switched off. Building lights (listed first) follow native daylight, which
        // only fires on a change, so they come back only at night; runway lights are always on natively.
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        bool night = level == null || !level.isDayLight;
        for (int i = 0; i < renderers.Count; i++)
            if (renderers[i] != null && cutRenderers.Contains(renderers[i]) && (night || i >= buildingRenderers)) renderers[i].enabled = true;
        if (night) foreach (Light l in cutLamps) if (l != null) l.enabled = true;
        buildingRenderers = 0;
        cutRenderers.Clear();
        cutLamps.Clear();
        renderers.Clear();
        lamps.Clear();
        listed = false;
        next = float.NegativeInfinity;
    }

    private static void List()
    {
        listed = true;
        foreach (BuildingLights b in UnityEngine.Object.FindObjectsOfType<BuildingLights>())
        {
            if (b.renderers is Renderer[] r) renderers.AddRange(r);
            if (b.lights is Light[] l) lamps.AddRange(l);
        }
        buildingRenderers = renderers.Count;
        foreach (Airbase a in FactionRegistry.airbaseLookup.Values)
            if (a.runwayLights is Renderer[] r) renderers.AddRange(r);
    }
}

internal static class Sa74NativeGround
{
    private static Material soot;
    internal static Material SootMaterial
    {
        get
        {
            if (soot != null) return soot;
            foreach (DecalSpawner spawner in Resources.FindObjectsOfTypeAll<DecalSpawner>())
            {
                Material material = spawner.decalMaterial;
                if (material != null && material.name.Contains("scorch", StringComparison.OrdinalIgnoreCase))
                    return soot = material;
            }
            return null;
        }
    }

    internal static void Prepare(GameObject blast, float targetKilotons, bool groundBurst)
    {
        if (blast == null || targetKilotons <= 0f) return;
        Shockwave source = blast.GetComponentInChildren<Shockwave>(true);
        float originalKilotons = source != null ? source.yieldKilotons : 0f;
        if (originalKilotons <= 0f) return;
        float scale = Mathf.Pow(targetKilotons / originalKilotons, 1f / 3f);
        if (source != null)
        {
            GameObject decalObj = source.groundDecal;
            DecalProjector projector = decalObj != null ? decalObj.GetComponent<DecalProjector>() : null;
            if (projector != null)
            {
                projector.drawDistance = Mathf.Max(projector.drawDistance, 90000f);
                projector.fadeScale = Mathf.Min(projector.fadeScale, 0.25f);
            }
        }
        foreach (DecalSpawner spawner in blast.GetComponentsInChildren<DecalSpawner>(true))
        {
            Material material = spawner.decalMaterial;

            if (material == null || material.name.IndexOf("scorch", StringComparison.OrdinalIgnoreCase) < 0) continue;
            soot = material;

            if (!groundBurst) { spawner.enabled = false; continue; }
            spawner.decalSize *= scale;
        }
    }

    internal static void Reset()
    {
        soot = null;
    }
}

[DefaultExecutionOrder(2050)]
internal sealed class Sa74NativeGroundLifetime : MonoBehaviour
{
    private DecalProjector dust;
    private Renderer vapor;
    private Renderer[] mushroomVisuals;
    private ParticleSystem[] mushroomParticles;
    private Renderer[] rings;
    private bool[] ringsSuppressed, ringsWereVisible;
    private Renderer[] supports;
    private bool[] supportSuppressed, supportWasVisible;
    private Renderer[] groundRenderers;
    private ParticleSystem[] groundParticles;
    private GameObject dustObject;
    private uint siteId;
    private float created;
    private bool vaporSuppressed, vaporWasVisible;

    internal void Initialize(Shockwave shockwave, uint id)
    {
        siteId = id; created = Time.time;
        mushroomVisuals = GetComponentsInChildren<Renderer>(true);
        mushroomParticles = GetComponentsInChildren<ParticleSystem>(true);
        var support = new List<Renderer>();
        var ground = new List<Renderer>();
        var groundPs = new List<ParticleSystem>();
        foreach (Renderer renderer in mushroomVisuals)
        {
            if (renderer.name == "BaseCloud")
            {
                ground.Add(renderer);
                if (renderer.TryGetComponent(out ParticleSystem ps)) groundPs.Add(ps);
            }
            else if (renderer.name == "stemParticles" || renderer.name == "stemTop") support.Add(renderer);
        }
        groundRenderers = ground.ToArray();
        groundParticles = groundPs.ToArray();
        var condensation = new List<Renderer>();
        foreach (MushroomCloud mushroom in GetComponentsInChildren<MushroomCloud>(true))
        {
            MushroomCloud.Cloud cloudOwner = mushroom.cloud;
            ParticleSystem capParticles = cloudOwner != null ? cloudOwner.cloudParticles : null;
            ParticleSystemRenderer capRenderer = capParticles != null ? capParticles.GetComponent<ParticleSystemRenderer>() : null;
            if (capRenderer != null && !support.Contains(capRenderer)) support.Add(capRenderer);
            if (mushroom.cloudRings == null) continue;
            foreach (MushroomCloud.CloudRing ring in mushroom.cloudRings)
                if (ring != null && ring.renderer is Renderer renderer)
                    condensation.Add(renderer);
        }
        supports = support.ToArray();
        supportSuppressed = new bool[supports.Length]; supportWasVisible = new bool[supports.Length];
        rings = condensation.ToArray();
        ringsSuppressed = new bool[rings.Length]; ringsWereVisible = new bool[rings.Length];
        if (shockwave == null) return;
        dustObject = shockwave.groundDecal;
        dust = dustObject != null ? dustObject.GetComponent<DecalProjector>() : null;
        if (dust != null) dust.drawDistance = Mathf.Max(dust.drawDistance, 90000f);
        GameObject cloud = shockwave.vaporCloud;
        vapor = cloud != null ? cloud.GetComponent<Renderer>() : null;
    }

    private void LateUpdate()
    {
        float age = Time.time - created;
        foreach (Sa74Fallout.Site site in Sa74Fallout.Sites)
            if (site.Id == siteId) { age = Mathf.Max(0f, Time.time - site.Started); break; }
        bool retired = age > Sa74BlastShape.ArrivalSeconds(Sa74Fallout.ShockRadius) + 15f;
        if (retired && dust != null) dust.enabled = false;
        if (retired)
        {
            foreach (Renderer renderer in groundRenderers) if (renderer != null && renderer.enabled) renderer.enabled = false;
            foreach (ParticleSystem particles in groundParticles)
                if (particles != null && particles.isPlaying) particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }
        else if (age < Sa74BlastShape.MaximumVisualAge)
        {
            foreach (Renderer renderer in groundRenderers) if (renderer != null && !renderer.enabled) renderer.enabled = true;
        }
        if (age >= Sa74BlastShape.MaximumVisualAge)
        {
            foreach (Renderer renderer in mushroomVisuals) if (renderer != null) renderer.enabled = false;
            foreach (ParticleSystem particles in mushroomParticles)
                if (particles != null && particles.isPlaying) particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }
        bool replaced = Sa74Mushroom.DrawsSite(siteId);
        bool supportHidden = replaced || age >= Sa74BlastShape.MaximumVisualAge;
        for (int i = 0; i < supports.Length; i++)
        {
            Renderer renderer = supports[i];
            if (renderer == null) continue;
            if (supportHidden && !supportSuppressed[i])
            {
                supportWasVisible[i] = renderer.enabled; renderer.enabled = false; supportSuppressed[i] = true;
            }
            else if (!supportHidden && supportSuppressed[i])
            {
                renderer.enabled = supportWasVisible[i]; supportSuppressed[i] = false;
            }
        }
        bool hidden = retired || replaced || Sa74Particles.DrawsPressure(siteId);

        for (int i = 0; i < rings.Length; i++)
        {
            Renderer ring = rings[i];
            if (ring == null) continue;
            if (hidden && !ringsSuppressed[i])
            {
                ringsWereVisible[i] = ring.enabled; ring.enabled = false; ringsSuppressed[i] = true;
            }
            else if (!hidden && ringsSuppressed[i])
            {
                ring.enabled = ringsWereVisible[i]; ringsSuppressed[i] = false;
            }
        }
        if (vapor == null) return;
        if (hidden && !vaporSuppressed)
        {
            vaporWasVisible = vapor.enabled;
            vapor.enabled = false; vaporSuppressed = true;
        }
        else if (!hidden && vaporSuppressed)
        {
            vapor.enabled = vaporWasVisible; vaporSuppressed = false;
        }
    }

    private void OnDestroy()
    {

        if (dustObject != null) Destroy(dustObject);
        if (mushroomParticles == null || Datum.origin == null) return;
        foreach (ParticleSystem particles in mushroomParticles)
        {
            if (particles == null) continue;
            Transform frame = particles.main.customSimulationSpace;
            if (frame != null && frame != Datum.origin && frame.parent == Datum.origin && frame.childCount == 0)
                Destroy(frame.gameObject);
        }
    }
}
