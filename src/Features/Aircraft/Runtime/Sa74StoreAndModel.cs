using System.Collections.Generic;
using System.IO;
using System;
using UnityEngine.Rendering.Universal;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Assets;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using NuclearOption.Networking;
using NuclearOption.SavedMission;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Registers the SA-74N Flashback missile definition and starts the services for its launch, fallout and damage; also
/// strips its retired cargo version from aircraft loadouts.
/// </summary>
internal static class Sa74Store
{
    public const string Key = "VG_Sa74N";
    public const string MountKey = "VG_Sa74N_Cargo";
    public const float MassKg = 92000f;
    public const float Price = 74000f;
    private const int PrefabHash = 0x53413734;
    private static MissileDefinition definition;
    private static WeaponInfo info;
    private static ClientObjectManager registeredWith;

    public static void Register(ModuleContext context)
    {
        // VG_Sa74N_Cargo is retired from aircraft cargo hardpoints; SA-74N operates as a strategic ICBM.
        // Build VG_Sa74N inside the deterministic RuntimeStores queue so IndexLookup order matches on every peer.
        RuntimeStores.AddStep(Key, BuildMissile);
        context.AddSceneService<Sa74CargoService>(61);
        Sa74IcbmService icbm = context.AddSceneService<Sa74IcbmService>(61);
        context.BindPort(Sa74ControlState.Sa74Slot, icbm.CreateControlPort());
        context.BindPort<Sa74ControlState.OrbitalLaunchHandler>(Sa74ControlState.OrbitalLaunchSlot, Sa74IcbmService.LaunchOrbital);
        context.AddSceneService<Sa74Fallout>(62);
        WeatherState.NativeOverride = Sa74Fallout.Winter;
        context.OnTeardown(() =>
        {
            if (WeatherState.NativeOverride == Sa74Fallout.Winter) WeatherState.NativeOverride = null;
        });
        context.AddSceneService<Sa74CloudClearance>(63);
        context.AddSceneService<Sa74AftermathFx>(63);
        context.AddSceneService<Sa74BlastAudio>(64);
        context.AddSceneService<Sa74Exposure>(64);
        context.AddSceneService<Sa74Destruction>(64);
    }

    public static bool Is(Missile missile) => missile != null && missile.definition != null && missile.definition.jsonKey == Key;
    public static bool Is(WeaponMount mount) => mount != null && (mount.jsonKey == MountKey || mount.jsonKey == Key ||
        (mount.info != null && mount.info.name == "WI_VG_Sa74N"));

    internal static bool BuildMissile()
    {
        if (definition != null) return true;
        Encyclopedia e = GameAccess.EncyclopediaOrNull;
        if (e == null) return false;

        WeaponMount donor = RuntimeStores.FindMount("bomb_125_double");
        if (donor == null || donor.info == null || donor.info.weaponPrefab == null || donor.prefab == null ||
            donor.info.weaponPrefab.GetComponent<Missile>() == null) return false;
        Missile donorMissile = donor.info.weaponPrefab.GetComponent<Missile>();
        GameObject prefab = RuntimeStores.Template(donor.info.weaponPrefab, Key);
        Missile missile = prefab.GetComponent<Missile>();
        foreach (Renderer renderer in prefab.GetComponentsInChildren<Renderer>(true)) renderer.enabled = false;
        Sa74Model.TryAttach(prefab.transform);
        foreach (Collider collider in prefab.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.DestroyImmediate(collider);
        CapsuleCollider body = prefab.AddComponent<CapsuleCollider>();
        body.direction = 2;
        body.radius = 1.3f;
        body.height = 26.5f;
        prefab.GetComponent<NetworkIdentity>().PrefabHash = PrefabHash;
        prefab.AddComponent<Sa74Flight>();

        info = UnityEngine.Object.Instantiate(donor.info);
        info.name = "WI_" + Key;
        info.weaponName = "SA-74N Flashback";
        info.shortName = "SA-74N";
        info.description = "74-megaton heavy three-stage strategic ICBM. Delivers a thermonuclear warhead in airburst or surface burst mode, permanently devastating the mission map and triggering nuclear winter.";
        info.weaponPrefab = prefab;
        info.massPerRound = MassKg;
        info.costPerRound = Price;
        info.blastDamage = 74000000000f;
        info.pierceDamage = 0f;
        info.airburstHeight = Sa74BlastShape.OptimalBurstHeightM(Sa74BlastShape.DefaultYieldKt);
        info.nuclear = info.strategic = info.missile = true;
        info.bomb = info.cargo = info.troops = info.sling = info.glideBomb = info.laserGuided = false;

        definition = UnityEngine.Object.Instantiate((MissileDefinition)donorMissile.definition);
        definition.name = definition.jsonKey = Key;
        definition.unitName = "SA-74N Flashback";
        definition.description = info.description;
        definition.mass = MassKg;
        definition.value = Price;
        definition.length = 26.5f;
        definition.width = 2.6f;
        definition.height = 2.6f;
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
        if (missile.proxyFuse != null) missile.proxyFuse.enabled = false;
        foreach (Missile.Motor motor in missile.motors)
        {
            motor.thrust = 0f;
            motor.fuelMass = 0f;
        }
        RuntimeStores.AppendMissile(definition);
        EnsureRegistered(false);
        return true;
    }

    public static void Resolve()
    {
        Encyclopedia e = GameAccess.EncyclopediaOrNull;
        if (e == null) return;
        for (int i = 0; i < e.aircraft.Count; i++)
        {
            AircraftDefinition aircraft = e.aircraft[i];
            if (aircraft == null || aircraft.unitPrefab == null) continue;
            WeaponManager manager = aircraft.unitPrefab.GetComponentInChildren<WeaponManager>(true);
            if (manager == null || manager.hardpointSets == null) continue;
            for (int s = 0; s < manager.hardpointSets.Length; s++)
            {
                List<WeaponMount> options = manager.hardpointSets[s].weaponOptions;
                for (int o = options.Count - 1; o >= 0; o--)
                    if (Is(options[o])) options.RemoveAt(o);
            }
        }
    }

    public static bool Blocks(HardpointSet set, Loadout loadout) => false;

    public static void Sanitize(Aircraft aircraft)
    {
        if (aircraft == null || aircraft.loadout == null || aircraft.loadout.mounts == null) return;
        List<Loadout.Mount> weapons = aircraft.loadout.mounts;
        for (int i = 0; i < weapons.Count; i++)
            if (Is(weapons[i].WeaponMount)) weapons[i] = Loadout.Mount.Empty;

        if (aircraft.weaponManager != null && aircraft.weaponManager.hardpointSets != null)
        {
            HardpointSet[] sets = aircraft.weaponManager.hardpointSets;
            for (int s = 0; s < sets.Length; s++)
            {
                List<WeaponMount> options = sets[s].weaponOptions;
                for (int o = options.Count - 1; o >= 0; o--)
                    if (Is(options[o])) options.RemoveAt(o);
            }
        }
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
    public void ResetForScene()
    {
        Sa74Store.Resolve();
        next = 0f;
    }

    private void Update()
    {
        if (Time.unscaledTime < next) return;
        next = Time.unscaledTime + 1f;
        Sa74Store.Resolve();
        Sa74Store.EnsureRegistered(false);
    }
}

/// <summary>
/// Fuse of an SA-74N released as a missile unit: arms after time and distance from its carrier, shows that on the owner's
/// HUD, and on the host detonates at burst height or impact.
/// </summary>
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

    private void FixedUpdate()
    {
        if (detonated || !GameAccess.IsServer() || missile == null || missile.disabled) return;
        if (!Armed || !missile.IsArmed() || missile.info == null || missile.info.airburstHeight <= 10f) return;
        if (missile.rb == null || missile.rb.linearVelocity.y >= -10f) return;
        missile.UpdateRadarAlt();
        if (missile.radarAlt <= missile.info.airburstHeight)
            missile.Detonate(missile.rb.linearVelocity, hitArmor: false, hitTerrain: false);
    }

    public void Impact(Missile missile)
    {
        if (detonated || !GameAccess.IsServer() || missile.disabled) return;
        detonated = true;
        if (Armed && missile.IsArmed())
        {
            missile.UpdateRadarAlt();
            float burstHeight = missile.radarAlt > 10f ? missile.radarAlt : 0f;
            Sa74Fallout.Detonate(transform.position, missile.owner, Sa74Fallout.DefaultYieldKilotons, burstHeight);
        }
    }
}

/// <summary>
/// Loads the SA-74N rocket artwork once from its asset bundle and attaches copies to a parent, adding coarser meshes for
/// distant views when the art has none of its own.
/// </summary>
internal static class Sa74Model
{
    private const string LodResource = "BoscaliSummer.Vanguard.sa74n.lods.gz";
    private const uint LodMagic = 0x4C374153;
    private static readonly float[] LodHeights = { 0.06f, 0.015f, 0.002f };
    private static GameObject template;
    private static bool triedLoad;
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

    public static GameObject TryAttach(Transform parent)
    {
        if (!triedLoad)
        {
            triedLoad = true;
            template = Load();
        }
        if (template == null) return null;
        GameObject copy = UnityEngine.Object.Instantiate(template, parent, false);
        copy.name = "SA74N_Art";
        copy.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        copy.transform.localScale = Vector3.one;
        // Contract A prefabs embed per-stage LODGroups directly; only apply legacy .lods.gz if none exist.
        if (copy.GetComponentInChildren<LODGroup>(true) == null && distantMeshes != null)
            AttachLods(copy);
        foreach (Transform child in copy.GetComponentsInChildren<Transform>(true))
            child.gameObject.layer = parent.gameObject.layer;
        return copy;
    }

    private static GameObject Load()
    {
        AssetBundle bundle = AssetStore.Bundle("BoscaliSummer.Vanguard.sa74n.bundle", 32 * 1024 * 1024);
        GameObject art = bundle != null ? bundle.LoadAsset<GameObject>("SA74N_Art") : null;
        if (art == null)
        {
            ModLog.WarnOnce("sa74.art.missing", "SA-74N artwork bundle is unavailable; ICBM flights will use fallback hull.");
            return null;
        }
        AssetStore.UseGameShaders(art);
        if (art.GetComponentInChildren<LODGroup>(true) == null)
            distantMeshes = TryLoadLods();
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
                if (source == null || !source.TryGetComponent(out MeshRenderer original)) return;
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

    private static LodMesh[][] TryLoadLods()
    {
        byte[] lodData = AssetStore.Bytes(LodResource, 16 * 1024 * 1024);
        if (lodData == null) return null;
        using var reader = new BinaryReader(FastCodec.OpenCompressedReadStream(lodData, 0, lodData.Length));
        if (reader.ReadUInt32() != LodMagic || reader.ReadInt32() != 1 || reader.ReadInt32() != LodHeights.Length - 1)
            return null;
        var levels = new LodMesh[LodHeights.Length - 1][];
        for (int level = 0; level < levels.Length; level++)
        {
            levels[level] = new LodMesh[reader.ReadInt32()];
            for (int i = 0; i < levels[level].Length; i++)
            {
                string name = reader.ReadString();
                levels[level][i] = new LodMesh(name, VanguardMesh.Read(reader, name + "_LOD" + (level + 1)));
            }
        }
        return levels;
    }

}

/// <summary>
/// Reads packed 3D meshes from the asset pack, plain or compressed, into Unity meshes; used for the SA-74N's distant models
/// and the Glaive art.
/// </summary>
internal static class VanguardMesh
{
    internal static Mesh Read(BinaryReader reader, string name, bool tangents = false)
    {
        int vertexCount = reader.ReadInt32();
        int indexCount = reader.ReadInt32();
        if (vertexCount < 1 || vertexCount > 1_000_000 || indexCount < 3 || indexCount > 3_000_000 || indexCount % 3 != 0)
            throw new InvalidDataException("Invalid mesh counts for " + name);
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
        var mesh = new Mesh { name = name };
        if (vertexCount > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.vertices = positions;
        mesh.normals = normals;
        mesh.uv = uv;
        mesh.triangles = indices;
        if (tangents) mesh.RecalculateTangents();
        mesh.UploadMeshData(true);
        return mesh;
    }

    internal static Mesh ReadQuantized(BinaryReader reader, string name, bool tangents = false)
    {
        int vertexCount = reader.ReadInt32();
        int indexCount = reader.ReadInt32();
        if (vertexCount < 1 || vertexCount > 1_000_000 || indexCount < 3 || indexCount > 3_000_000 || indexCount % 3 != 0)
            throw new InvalidDataException("Invalid mesh counts for " + name);
        float minX = reader.ReadSingle(), minY = reader.ReadSingle(), minZ = reader.ReadSingle();
        float spanX = reader.ReadSingle(), spanY = reader.ReadSingle(), spanZ = reader.ReadSingle();
        CompactMeshCodec.ReadQuantizedPositions(reader, vertexCount, minX, minY, minZ, spanX, spanY, spanZ,
            out float[] px, out float[] py, out float[] pz);
        CompactMeshCodec.ReadOctNormals(reader, vertexCount, out float[] nx, out float[] ny, out float[] nz);
        CompactMeshCodec.ReadHalfUvs(reader, vertexCount, out float[] u, out float[] v);
        int[] indices = CompactMeshCodec.ReadDeltaIndices(reader, indexCount);
        var positions = new Vector3[vertexCount];
        var normals = new Vector3[vertexCount];
        var uv = new Vector2[vertexCount];
        for (int i = 0; i < vertexCount; i++)
        {
            positions[i] = new Vector3(px[i], py[i], pz[i]);
            normals[i] = new Vector3(nx[i], ny[i], nz[i]);
            uv[i] = new Vector2(u[i], v[i]);
        }
        var mesh = new Mesh { name = name };
        if (vertexCount > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.vertices = positions;
        mesh.normals = normals;
        mesh.uv = uv;
        mesh.triangles = indices;
        if (tangents) mesh.RecalculateTangents();
        mesh.UploadMeshData(true);
        return mesh;
    }
}

/// <summary>
/// Launches and aborts SA-74N ICBM strikes and launches SA-74K satellite rockets: the host starts each flight and sets off
/// the SA-74N warhead on arrival, clients replay it.
/// </summary>
internal sealed class Sa74IcbmService : MonoBehaviour, ISceneService
{
    private const string HudChannel = "vg.sa74";
    private const int MaxActiveLaunches = 4;

    internal static Sa74IcbmService Instance { get; private set; }
    private static readonly List<Sa74IcbmFlight> flights = new List<Sa74IcbmFlight>(MaxActiveLaunches);
    // SA-74K satellite launches: kept apart so salvo limits, aborts, fallout resets and detonation never touch them.
    private static readonly List<Sa74IcbmFlight> orbitalFlights = new List<Sa74IcbmFlight>(MaxActiveLaunches);
    private static uint nextLaunchId;
    private static uint nextReleaseId;

    internal static IReadOnlyList<Sa74IcbmFlight> ActiveFlights => flights;
    internal static IReadOnlyList<Sa74IcbmFlight> OrbitalFlights => orbitalFlights;
    internal static int ActiveCount => flights.Count;

    private void Awake()
    {
        Instance = this;
    }

    private void OnEnable()
    {
        Instance = this;
    }

    internal ISa74ControlPort CreateControlPort() => new Sa74ControlPortAdapter(this);

    private sealed class Sa74ControlPortAdapter : ISa74ControlPort
    {
        private readonly Sa74IcbmService owner;

        public Sa74ControlPortAdapter(Sa74IcbmService owner) => this.owner = owner;

        public string LaunchAt(GlobalPosition target, Sa74LaunchMode mode, Sa74BurstMode burst, float yieldKt, byte factionSide) =>
            owner != null ? owner.LaunchAt(target, mode, burst, yieldKt, factionSide) : "SA-74N ICBM service is offline.";

        public int ActiveLaunchCount => owner != null ? flights.Count : 0;
        public int SiteCount => owner != null ? Sa74Fallout.Sites.Count : 0;
        public string StatusSummary => owner != null ? BuildStatusSummary() : string.Empty;
        public int AbortActive() => owner != null ? owner.AbortAllServer() : 0;
        public void ClearAftermath() { if (owner != null) owner.ClearAllServer(); }
    }

    internal static float LaunchOrbital(GlobalPosition site, GlobalPosition downrange, byte factionSide)
    {
        if (!GameAccess.IsServer() || Datum.origin == null || !MissionProfile.AllowsModule("vanguard") ||
            orbitalFlights.Count >= MaxActiveLaunches) return 0f;
        var dir = new Vector3(downrange.x - site.x, 0f, downrange.z - site.z);
        dir = dir.sqrMagnitude > 1f ? dir.normalized : Vector3.right;
        var target = new GlobalPosition(site.x + dir.x * Sa74Trajectory.OrbitalDownrangeM, site.y, site.z + dir.z * Sa74Trajectory.OrbitalDownrangeM);
        Sa74Net.BroadcastLaunch(SpawnOrbital(++nextLaunchId, factionSide, site, target, 0f));
        return Sa74Trajectory.OrbitalDurationS;
    }

    internal static void ReceiveOrbitalLaunch(uint id, byte factionSide, GlobalPosition site, GlobalPosition target, float age)
    {
        // Late snapshots of a flight that already made orbit here would only flash it back for a frame.
        if (Instance == null || Datum.origin == null || id == 0u || age > Sa74Trajectory.OrbitalDurationS - 4f) return;
        for (int i = 0; i < orbitalFlights.Count; i++)
            if (orbitalFlights[i].LaunchId == id) return;
        if (orbitalFlights.Count < MaxActiveLaunches) SpawnOrbital(id, factionSide, site, target, age);
    }

    private static Sa74IcbmFlight SpawnOrbital(uint launchId, byte factionSide, GlobalPosition site, GlobalPosition target, float age)
    {
        var flight = new Sa74IcbmFlight(Sa74Fallout.Epoch, launchId, factionSide, Sa74LaunchMode.Orbital, Sa74BurstMode.Airburst,
            0f, 0f, site, target, Time.time - age);
        orbitalFlights.Add(flight);
        if (!Application.isBatchMode && age < 2f) Sa74BlastAudio.PlayLaunchCue(site.ToLocalPosition());
        return flight;
    }

    private static string BuildStatusSummary()
    {
        if (flights.Count > 0)
        {
            Sa74IcbmFlight lead = flights[flights.Count - 1];
            return "IN FLIGHT (" + flights.Count + ") · " + lead.PhaseLabel + " · TTI " + Mathf.CeilToInt(lead.Sample.TimeToImpactS) + "S";
        }
        if (Sa74Fallout.Sites.Count > 0)
            return "FALLOUT ACTIVE (" + Sa74Fallout.Sites.Count + " SITE" + (Sa74Fallout.Sites.Count == 1 ? ")" : "S)");
        return "STANDBY · READY";
    }

    private string LaunchAt(GlobalPosition target, Sa74LaunchMode mode, Sa74BurstMode burst, float yieldKt, byte factionSide)
    {
        if (!GameAccess.IsServer() || Datum.origin == null) return "SA-74N requires active server mission.";
        float w = Mathf.Clamp(yieldKt > 0f ? yieldKt : Sa74BlastShape.DefaultYieldKt, 1000f, 150000f);
        float burstHeightM = Sa74BlastShape.BurstHeightMeters((byte)burst, w);
        Vector3 groundLocal = SampleGround(target.ToLocalPosition());
        GlobalPosition targetGlobal = groundLocal.ToGlobalPosition();

        if (mode == Sa74LaunchMode.Instant)
        {
            Vector3 impactLocal = groundLocal + Vector3.up * burstHeightM;
            Sa74Fallout.Detonate(impactLocal, null, w, burstHeightM);
            return "SA-74N INSTANT: " + FormatYield(w) + " · " + BurstLabel(burst, w) + ".";
        }

        if (flights.Count >= MaxActiveLaunches)
            return "SA-74N SALVO LIMIT (" + MaxActiveLaunches + " ACTIVE).";

        uint launchId = ++nextLaunchId;
        GlobalPosition launchGlobal = ComputeLaunchOrigin(targetGlobal, mode, factionSide, launchId);
        var flight = SpawnFlight(Sa74Fallout.Epoch, launchId, factionSide, mode, burst, w, burstHeightM, launchGlobal, targetGlobal, 0f);
        if (flight == null) return "SA-74N failed to initialize flight.";

        RadioAftermath.Release(Sa74Fallout.Epoch, ++nextReleaseId, Time.time, 0f);
        Sa74Net.BroadcastRelease(Sa74Fallout.Epoch, nextReleaseId, 0f);
        Sa74Net.BroadcastLaunch(flight);
        return "SA-74N LAUNCHED: " + (mode == Sa74LaunchMode.FullArc ? "FULL ARC (85S)" : "TERMINAL (22S)")
            + " · " + FormatYield(w) + " · " + BurstLabel(burst, w) + ".";
    }

    private int AbortAllServer()
    {
        if (!GameAccess.IsServer()) return 0;
        int count = flights.Count;
        ClearFlights();
        Sa74Net.BroadcastAbort(Sa74Fallout.Epoch, 0u);
        return count;
    }

    private void ClearAllServer()
    {
        if (!GameAccess.IsServer()) return;
        ClearFlights();
        Sa74Fallout.ClearForCheat();
        Sa74Net.BroadcastEpochReset(Sa74Fallout.Epoch);
    }

    internal static void ReceiveLaunch(uint epoch, uint id, byte factionSide, Sa74LaunchMode mode, Sa74BurstMode burst,
        float yieldKt, float burstHeightM, GlobalPosition launchGlobal, GlobalPosition targetGlobal, float age)
    {
        if (Instance == null || Datum.origin == null || id == 0u) return;
        if (epoch != Sa74Fallout.Epoch) ClearFlights();
        for (int i = 0; i < flights.Count; i++)
            if (flights[i].LaunchId == id) return;
        if (flights.Count >= MaxActiveLaunches) return;
        SpawnFlight(epoch, id, factionSide, mode, burst, yieldKt, burstHeightM, launchGlobal, targetGlobal, age);
    }

    internal static void ReceiveAbort(uint epoch, uint id)
    {
        if (epoch != Sa74Fallout.Epoch || id == 0u) { ClearFlights(); return; }
        for (int i = flights.Count - 1; i >= 0; i--)
        {
            if (flights[i].LaunchId != id) continue;
            flights[i].Dispose();
            flights.RemoveAt(i);
        }
    }

    internal static void ReceiveAbortAll(uint epoch) => ClearFlights();

    private static Sa74IcbmFlight SpawnFlight(uint epoch, uint launchId, byte factionSide, Sa74LaunchMode mode, Sa74BurstMode burst,
        float yieldKt, float burstHeightM, GlobalPosition launchGlobal, GlobalPosition targetGlobal, float age)
    {
        var flight = new Sa74IcbmFlight(epoch, launchId, factionSide, mode, burst, yieldKt, burstHeightM, launchGlobal, targetGlobal, Time.time - age);
        flights.Add(flight);
        if (!Application.isBatchMode && age < 2f)
        {
            Sa74BlastAudio.PlaySirenAlert();
            if (mode == Sa74LaunchMode.FullArc)
                Sa74BlastAudio.PlayLaunchCue(launchGlobal.ToLocalPosition());
            if (HudBus.Bound)
            {
                VanguardHudFeeds.DeclareChannel(HudChannel, "FLASHBACK");
                HudBus.Notice(HudChannel, HudTone.Warning, "STRATEGIC ICBM LAUNCH", FormatYield(yieldKt) + " · " + BurstLabel(burst, yieldKt));
            }
        }
        return flight;
    }

    private void Update()
    {
        if (Datum.origin == null) return;
        float dt = Time.deltaTime;
        float now = Time.time;
        for (int i = flights.Count - 1; i >= 0; i--)
        {
            Sa74IcbmFlight flight = flights[i];
            if (flight.Tick(now, dt)) continue;

            if (GameAccess.IsServer() && flight.Impacted)
            {
                Vector3 burstLocal = new GlobalPosition(flight.TargetPos.x, flight.TargetPos.y + flight.BurstHeightM, flight.TargetPos.z).ToLocalPosition();
                Sa74Fallout.Detonate(burstLocal, null, flight.YieldKt, flight.BurstHeightM);
            }
            flight.Dispose();
            flights.RemoveAt(i);
        }
        for (int i = orbitalFlights.Count - 1; i >= 0; i--)
        {
            if (orbitalFlights[i].Tick(now, dt)) continue;
            orbitalFlights[i].Dispose();
            orbitalFlights.RemoveAt(i);
        }
    }

    private static GlobalPosition ComputeLaunchOrigin(GlobalPosition targetGlobal, Sa74LaunchMode mode, byte factionSide, uint seed)
    {
        Vector3 bearing = Vector3.zero;
        FactionHQ chosenHq = null;
        int index = 0;
        foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
        {
            if (hq != null && index == factionSide) { chosenHq = hq; break; }
            index++;
        }
        if (chosenHq != null)
        {
            Vector3 hqGlobal = chosenHq.transform.position.ToGlobalPosition().AsVector3();
            Vector3 delta = new Vector3(hqGlobal.x - targetGlobal.x, 0f, hqGlobal.z - targetGlobal.z);
            if (delta.sqrMagnitude > 1000f * 1000f) bearing = delta.normalized;
        }
        if (bearing.sqrMagnitude < 0.01f)
        {
            float angle = ((seed * 137.5f + 35f) % 360f) * Mathf.Deg2Rad;
            bearing = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
        }

        if (mode == Sa74LaunchMode.Terminal)
        {
            Vector3 termGlobal = targetGlobal.AsVector3() + bearing * Sa74Trajectory.TerminalOffsetM;
            termGlobal.y = Sa74Trajectory.TerminalStartAltM;
            return new GlobalPosition(termGlobal);
        }

        Vector3 fullGlobal = targetGlobal.AsVector3() + bearing * Sa74Trajectory.FullArcOffsetM;
        Vector3 localProbe = new GlobalPosition(fullGlobal.x, targetGlobal.y, fullGlobal.z).ToLocalPosition();
        Vector3 groundLocal = SampleGround(localProbe);
        GlobalPosition grounded = groundLocal.ToGlobalPosition();
        return new GlobalPosition(fullGlobal.x, grounded.y, fullGlobal.z);
    }

    private static Vector3 SampleGround(Vector3 local)
    {
        Vector3 origin = new Vector3(local.x, Mathf.Max(local.y, Datum.LocalSeaY) + 9000f, local.z);
        if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 18000f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore)
            && hit.point.y > Datum.LocalSeaY + 0.5f)
            return hit.point;
        return new Vector3(local.x, Datum.LocalSeaY, local.z);
    }

    private static string FormatYield(float yieldKt) => Mathf.RoundToInt(yieldKt / 1000f) + " MT";

    private static string BurstLabel(Sa74BurstMode burst, float yieldKt)
    {
        float heightKm = Sa74BlastShape.BurstHeightMeters((byte)burst, yieldKt) * 0.001f;
        string formatted = heightKm.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        switch (burst)
        {
            case Sa74BurstMode.Airburst: return "AIRBURST " + formatted + " KM";
            case Sa74BurstMode.LowAirburst: return "LOW AIRBURST " + formatted + " KM";
            default: return "SURFACE";
        }
    }

    private static void ClearFlights()
    {
        for (int i = flights.Count - 1; i >= 0; i--)
            flights[i].Dispose();
        flights.Clear();
    }

    private static void ClearOrbital()
    {
        for (int i = orbitalFlights.Count - 1; i >= 0; i--)
            orbitalFlights[i].Dispose();
        orbitalFlights.Clear();
        Sa74LaunchFx.ClearAll();
    }

    public void ResetForScene()
    {
        ClearFlights();
        ClearOrbital();
        nextLaunchId = 0;
        nextReleaseId = 0;
    }

    private void OnDestroy()
    {
        ClearFlights();
        ClearOrbital();
        if (Instance == this) Instance = null;
    }
}

/// <summary>
/// One SA-74 rocket in flight as each player sees it: moves along the computed trajectory with stage separation, exhaust,
/// re-entry glow, satellite deployment and countdown line.
/// </summary>
internal sealed class Sa74IcbmFlight
{
    private const string HudChannel = "vg.sa74";
    private const string OrbitalHudChannel = "vg.sa74k";
    // SA-74K payload section sits on the stage-3 collar (art Z +8.35, where the warhead fairing starts).
    private const float PayloadBaseZ = 8.35f, StowedScale = 0.12f;
    private const string VfxBundle = "BoscaliSummer.Vanguard.sa74n-vfx.bundle";
    private static readonly int ColorHotId = Shader.PropertyToID("_ColorHot");
    private static readonly int ColorOuterId = Shader.PropertyToID("_ColorOuter");
    private static readonly int IntensityId = Shader.PropertyToID("_Intensity");
    private static readonly int SpeedId = Shader.PropertyToID("_Speed");
    private static readonly int DiamondCountId = Shader.PropertyToID("_DiamondCount");
    private static readonly int ExpansionId = Shader.PropertyToID("_Expansion");
    private static readonly int ModeId = Shader.PropertyToID("_Mode");
    private static readonly int NoiseTexId = Shader.PropertyToID("_NoiseTex");

    private static Mesh plumeConeMesh;
    private static Mesh reentryConeMesh;

    public readonly uint Epoch;
    public readonly uint LaunchId;
    public readonly byte FactionSide;
    public readonly Sa74LaunchMode Mode;
    public readonly Sa74BurstMode Burst;
    public readonly float YieldKt;
    public readonly float BurstHeightM;
    public readonly GlobalPosition LaunchPos;
    public readonly GlobalPosition TargetPos;
    public readonly float StartedAt;
    public readonly float Duration;

    public Sa74TrajectorySample Sample { get; private set; }
    public float Elapsed { get; private set; }
    public bool Impacted { get; private set; }
    public string PhaseLabel { get; private set; } = "BOOST";

    private readonly Sa74TrajectorySpec spec;
    private readonly List<DebrisPiece> debris = new List<DebrisPiece>(6);
    private GameObject root;
    private Transform stage1, interstage12, stage2, stage3, fairingL, fairingR, warheadRv;
    private Transform nozzle1, nozzle2, nozzle3, rvNose, satWings, satAntenna;
    private Sa74LaunchFx launchFx;
    private MeshRenderer plume1, plume2, plume3, reentryFx;
    private Material matBoost, matVacuum, matReentry;
    private MaterialPropertyBlock mpbBoost, mpbVacuum, mpbReentry;
    private ParticleSystem smokeTrail;
    private ParticleSystem.EmissionModule smokeEmission;
    private ParticleSystem reentryTrail;
    private ParticleSystem.EmissionModule reentryEmission;
    private HudLineHandle hudLine;
    private float nextHud;
    private bool sep1Done, sepFairingDone, sep2Done, sep3Done, reentryNoticed, hasPlasmaShader, payloadAttached;

    private sealed class DebrisPiece
    {
        public GameObject Go;
        public Vector3 Velocity;
        public Vector3 Spin;
        public float Age;
        public float Lifetime;
    }

    public Sa74IcbmFlight(
        uint epoch, uint launchId, byte factionSide,
        Sa74LaunchMode mode, Sa74BurstMode burst, float yieldKt, float burstHeightM,
        GlobalPosition launchPos, GlobalPosition targetPos, float startedAt)
    {
        Epoch = epoch;
        LaunchId = launchId;
        FactionSide = factionSide;
        Mode = mode;
        Burst = burst;
        YieldKt = yieldKt;
        BurstHeightM = burstHeightM;
        LaunchPos = launchPos;
        TargetPos = targetPos;
        StartedAt = startedAt;
        Duration = Sa74Trajectory.DurationSeconds((byte)mode);

        spec = new Sa74TrajectorySpec(
            new Vec3(launchPos.x, launchPos.y, launchPos.z),
            new Vec3(targetPos.x, targetPos.y, targetPos.z),
            (byte)mode, burstHeightM, yieldKt);

        Elapsed = Mathf.Max(0f, Time.time - startedAt);
        Sample = Sa74Trajectory.Evaluate(spec, Elapsed);
        if (!Application.isBatchMode) BuildVisuals();
    }

    public GlobalPosition CurrentGlobalPos => new GlobalPosition(Sample.Pos.X, Sample.Pos.Y, Sample.Pos.Z);

    private void BuildVisuals()
    {
        if (Datum.origin == null) return;
        root = new GameObject("SA-74N_ICBM_" + LaunchId);
        root.transform.SetParent(Datum.origin, false);

        GameObject art = Sa74Model.TryAttach(root.transform);
        if (art == null)
        {
            art = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            art.name = "SA74N_Fallback";
            art.transform.SetParent(root.transform, false);
            art.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            art.transform.localScale = new Vector3(2.6f, 13.25f, 2.6f);
            Collider col = art.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.Destroy(col);
        }

        stage1 = FindChild(art.transform, "Stage1");
        interstage12 = FindChild(art.transform, "Interstage12");
        stage2 = FindChild(art.transform, "Stage2");
        stage3 = FindChild(art.transform, "Stage3_PBV");
        fairingL = FindChild(art.transform, "Fairing_L");
        fairingR = FindChild(art.transform, "Fairing_R");
        warheadRv = FindChild(art.transform, "Warhead_RV");

        nozzle1 = FindChild(art.transform, "Nozzle_Stage1");
        if (nozzle1 == null) nozzle1 = stage1;
        nozzle2 = FindChild(art.transform, "Nozzle_Stage2");
        if (nozzle2 == null) nozzle2 = stage2;
        nozzle3 = FindChild(art.transform, "Nozzle_Stage3");
        if (nozzle3 == null) nozzle3 = stage3;
        rvNose = FindChild(art.transform, "RV_Nose");
        if (rvNose == null) rvNose = warheadRv != null ? warheadRv : root.transform;
        if (Mode == Sa74LaunchMode.Orbital) AttachPayload();

        EnsureSharedVfx(out _, out _);
        BuildPlumeRenderers();
        if (Mode == Sa74LaunchMode.Orbital || Mode == Sa74LaunchMode.FullArc)
            launchFx = new Sa74LaunchFx(LaunchId);
        if (Mode != Sa74LaunchMode.Orbital)
        {
            if (launchFx == null) BuildSmokeTrail();
            BuildReentryTrail();
        }

        if (Sample.Stage1Detached) { HideImmediate(stage1); HideImmediate(interstage12); sep1Done = true; }
        if (Sample.FairingDetached) { HideImmediate(fairingL); HideImmediate(fairingR); sepFairingDone = true; }
        if (Sample.Stage2Detached) { HideImmediate(stage2); sep2Done = true; }
        if (Sample.Stage3Detached) { HideImmediate(stage3); sep3Done = true; }
    }

    // SA-74K: the warhead gives way to Support's fairing and satellite; without them the stock fairing flies empty.
    private void AttachPayload()
    {
        HideImmediate(warheadRv);
        GameObject payload = Sa74ControlState.BuildOrbitalPayload(FactionSide, root.transform);
        if (payload == null) return;
        HideImmediate(fairingL);
        HideImmediate(fairingR);
        payloadAttached = true;
        // Keep the model's import rotation and scale: they turn its +Y axis into the rocket's +Z.
        payload.transform.localPosition = new Vector3(0f, 0f, PayloadBaseZ);
        fairingL = payload.transform.Find("Fairing_L");
        fairingR = payload.transform.Find("Fairing_R");
        Transform adapter = payload.transform.Find("Adapter");
        if (adapter != null && stage3 != null) adapter.SetParent(stage3, true);
        Transform satellite = payload.transform.Find("Satellite");
        satWings = satellite != null ? satellite.Find("Wings") : null;
        satAntenna = satellite != null ? satellite.Find("Antenna") : null;
        TickDeploy();
    }

    // Model axes: solar wings unfold along X; the antenna boom runs out along Z before its reflector opens in X/Y.
    private void TickDeploy()
    {
        float t = Elapsed - Sa74Trajectory.OrbitalPayloadSepS;
        float wings = Mathf.SmoothStep(StowedScale, 1f, (t - 1.5f) / 7f);
        if (satWings != null) satWings.localScale = new Vector3(wings, 1f, 1f);
        if (satAntenna == null) return;
        float boom = Mathf.SmoothStep(StowedScale, 1f, (t - 2f) / 4f);
        float dish = Mathf.SmoothStep(StowedScale, 1f, (t - 6f) / 6f);
        satAntenna.localScale = new Vector3(dish, dish, boom);
    }

    private static Transform FindChild(Transform rootTransform, string name)
    {
        if (rootTransform == null) return null;
        foreach (Transform t in rootTransform.GetComponentsInChildren<Transform>(true))
            if (t.name == name) return t;
        return null;
    }

    private static void HideImmediate(Transform t)
    {
        if (t != null) t.gameObject.SetActive(false);
    }

    private static void EnsureSharedVfx(out Shader shader, out Texture2D noise)
    {
        shader = AssetStore.Shader(VfxBundle, "Boscali/Sa74PlasmaSheath", 32 * 1024 * 1024);
        AssetBundle bundle = shader != null ? AssetStore.Bundle(VfxBundle, 32 * 1024 * 1024) : null;
        noise = bundle != null ? bundle.LoadAsset<Texture2D>("sa74_noise_fbm") : null;
        if (plumeConeMesh == null) plumeConeMesh = CreateConeMesh("Sa74PlumeCone", 20, 6, 1f, 0.25f, 1.4f, -1f);
        if (reentryConeMesh == null) reentryConeMesh = CreateConeMesh("Sa74ReentrySheath", 20, 6, 1.15f, 0.22f, 1.1f, -1f);
    }

    private void BuildPlumeRenderers()
    {
        EnsureSharedVfx(out Shader shader, out Texture2D noise);
        hasPlasmaShader = shader != null;
        mpbBoost = new MaterialPropertyBlock();
        mpbVacuum = new MaterialPropertyBlock();
        mpbReentry = new MaterialPropertyBlock();

        matBoost = CreatePlumeMaterial(shader, noise, 0f, new Color(3.6f, 2.3f, 1.05f, 1f), new Color(1.9f, 0.55f, 0.14f, 0.8f));
        matVacuum = CreatePlumeMaterial(shader, noise, 1f, new Color(2.4f, 2.7f, 4.2f, 1f), new Color(0.65f, 0.85f, 2.4f, 0.65f));
        matReentry = CreatePlumeMaterial(shader, noise, 2f, new Color(6.2f, 4.9f, 3.6f, 1f), new Color(3.4f, 1.20f, 0.35f, 0.95f));

        plume1 = AttachPlumeMesh(nozzle1, "Plume_Stage1", plumeConeMesh, matBoost, new Vector3(3.2f, 3.2f, 26f));
        plume2 = AttachPlumeMesh(nozzle2, "Plume_Stage2", plumeConeMesh, matVacuum, new Vector3(4.5f, 4.5f, 22f));
        plume3 = AttachPlumeMesh(nozzle3, "Plume_Stage3", plumeConeMesh, matVacuum, new Vector3(1.8f, 1.8f, 8f));
        reentryFx = AttachPlumeMesh(rvNose, "Reentry_Plasma", reentryConeMesh, matReentry, new Vector3(1.85f, 1.85f, 12f));
    }

    private static Material CreatePlumeMaterial(Shader shader, Texture2D noise, float mode, Color hot, Color outer)
    {
        if (shader != null)
        {
            var m = new Material(shader) { name = "SA74N_Plasma_" + mode };
            m.SetColor(ColorHotId, hot);
            m.SetColor(ColorOuterId, outer);
            m.SetFloat(ModeId, mode);
            m.SetFloat(SpeedId, mode == 2f ? 14f : 8f);
            m.SetFloat(DiamondCountId, mode == 0f ? 6f : 3f);
            if (noise != null) m.SetTexture(NoiseTexId, noise);
            return m;
        }
        Material fallback = GlowFx.Glow;
        if (fallback != null)
        {
            var m = new Material(fallback) { name = "SA74N_PlumeFallback_" + mode };
            if (m.HasProperty(ShaderIds.BaseColor)) m.SetColor(ShaderIds.BaseColor, hot);
            if (m.HasProperty(ShaderIds.Color)) m.SetColor(ShaderIds.Color, hot);
            return m;
        }
        return null;
    }

    private static MeshRenderer AttachPlumeMesh(Transform anchor, string name, Mesh mesh, Material mat, Vector3 scale)
    {
        if (anchor == null || mesh == null || mat == null) return null;
        var go = new GameObject(name);
        go.transform.SetParent(anchor, false);
        go.transform.localPosition = Vector3.zero;
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale = scale;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.enabled = false;
        return mr;
    }

    private void BuildSmokeTrail()
    {
        Material puff = SmokeFx.Puff;
        if (puff == null || root == null) return;
        Transform hostAnchor = nozzle1 != null ? nozzle1 : root.transform;
        var go = new GameObject("AluminaTrail");
        go.transform.SetParent(hostAnchor, false);
        smokeTrail = go.AddComponent<ParticleSystem>();
        smokeTrail.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = smokeTrail.main;
        main.playOnAwake = false;
        main.loop = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(12f, 22f);
        main.startSize = new ParticleSystem.MinMaxCurve(18f, 52f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(40f, 95f);
        main.startColor = new Color(0.88f, 0.86f, 0.82f, 0.55f);
        main.maxParticles = 360;
        main.simulationSpace = ParticleSystemSimulationSpace.Custom;
        main.customSimulationSpace = Datum.origin;
        main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;

        smokeEmission = smokeTrail.emission;
        smokeEmission.enabled = true;
        smokeEmission.rateOverTime = 24f;
        smokeEmission.rateOverTimeMultiplier = 0f;

        var shape = smokeTrail.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 9f;
        shape.radius = 1.2f;
        go.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);

        var sizeOverLife = smokeTrail.sizeOverLifetime;
        sizeOverLife.enabled = true;
        sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.3f), new Keyframe(1f, 3.2f)));

        var colorOverLife = smokeTrail.colorOverLifetime;
        colorOverLife.enabled = true;
        var grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(new Color(0.96f, 0.94f, 0.90f), 0f), new GradientColorKey(new Color(0.75f, 0.75f, 0.76f), 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.65f, 0.08f), new GradientAlphaKey(0f, 1f) });
        colorOverLife.color = grad;

        var mr = smokeTrail.GetComponent<ParticleSystemRenderer>();
        SmokeFx.Bind(mr, puff);
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.maxParticleSize = 0.25f;
        smokeTrail.Play();
    }

    private void BuildReentryTrail()
    {
        Material glow = GlowFx.Glow;
        if (glow == null || root == null) return;
        Transform hostAnchor = rvNose != null ? rvNose : root.transform;
        var go = new GameObject("ReentryPlasmaTrail");
        go.transform.SetParent(hostAnchor, false);
        go.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
        reentryTrail = go.AddComponent<ParticleSystem>();
        reentryTrail.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = reentryTrail.main;
        main.playOnAwake = false;
        main.loop = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1.4f, 2.6f);
        main.startSize = new ParticleSystem.MinMaxCurve(7.0f, 18.0f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(18f, 48f);
        main.startColor = new Color(1.8f, 1.15f, 0.55f, 0.92f);
        main.maxParticles = 240;
        main.simulationSpace = ParticleSystemSimulationSpace.Custom;
        main.customSimulationSpace = Datum.origin;
        main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;

        reentryEmission = reentryTrail.emission;
        reentryEmission.enabled = true;
        reentryEmission.rateOverTime = 95f;
        reentryEmission.rateOverTimeMultiplier = 0f;

        var shape = reentryTrail.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 5f;
        shape.radius = 0.7f;

        var sizeOverLife = reentryTrail.sizeOverLifetime;
        sizeOverLife.enabled = true;
        sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.45f), new Keyframe(0.25f, 1.1f), new Keyframe(1f, 0.1f)));

        var colorOverLife = reentryTrail.colorOverLifetime;
        colorOverLife.enabled = true;
        var grad = new Gradient();
        grad.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(1f, 0.95f, 0.85f), 0f),
                new GradientColorKey(new Color(1f, 0.62f, 0.22f), 0.4f),
                new GradientColorKey(new Color(0.85f, 0.25f, 0.08f), 1f)
            },
            new[] { new GradientAlphaKey(0.95f, 0f), new GradientAlphaKey(0.65f, 0.45f), new GradientAlphaKey(0f, 1f) });
        colorOverLife.color = grad;

        var mr = reentryTrail.GetComponent<ParticleSystemRenderer>();
        mr.sharedMaterial = glow;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.maxParticleSize = 0.38f;
        reentryTrail.Play();
    }

    public bool Tick(float now, float dt)
    {
        Elapsed = Mathf.Max(0f, now - StartedAt);
        Sample = Sa74Trajectory.Evaluate(spec, Elapsed);
        PhaseLabel = Mode == Sa74LaunchMode.Orbital && Sample.Stage3Detached ? "PAYLOAD SEPARATION" : LabelOf(Sample.Phase);

        if (Sample.Phase == Sa74IcbmPhase.Impact)
        {
            Impacted = true;
            Sa74BlastAudio.StopReentryCue(LaunchId);
            ReleaseHud();
            return false;
        }
        if (Sample.Phase == Sa74IcbmPhase.Orbit)
        {
            ReleaseHud();
            return false;
        }

        Vector3 localPos = CurrentGlobalPos.ToLocalPosition();
        Vector3 fwd = new Vector3(Sample.Forward.X, Sample.Forward.Y, Sample.Forward.Z);
        if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.up;
        else fwd.Normalize();

        if (root != null)
        {
            root.transform.position = localPos;
            root.transform.rotation = Quaternion.LookRotation(fwd, Vector3.up);
            TickSeparations(localPos, fwd, now);
            TickPlumes(localPos, fwd);
            TickDebris(dt);
            if (Mode == Sa74LaunchMode.Orbital) TickDeploy();
            if (launchFx != null) TickLaunch(dt);
        }

        if (!Application.isBatchMode)
        {
            if (Sample.Phase == Sa74IcbmPhase.TerminalReentry)
            {
                Sa74BlastAudio.UpdateReentryCue(LaunchId, localPos, Sample.PlasmaHeat01);
                if (!reentryNoticed && HudBus.Bound)
                {
                    reentryNoticed = true;
                    HudBus.Notice(HudChannel, HudTone.Warning, "REENTRY VEHICLE INBOUND",
                        "TTI " + Mathf.CeilToInt(Sample.TimeToImpactS) + " S");
                }
            }
            else
            {
                Sa74BlastAudio.StopReentryCue(LaunchId);
            }
            TickHud();
        }
        return true;
    }

    private void TickLaunch(float dt)
    {
        if (launchFx == null) return;
        Transform nozzle = !sep1Done ? nozzle1 : !sep2Done ? nozzle2 : nozzle3;
        Vector3 nozzlePos = nozzle != null ? nozzle.position : root.transform.position;
        launchFx.Tick(nozzlePos, new Vector3(Sample.Vel.X, Sample.Vel.Y, Sample.Vel.Z), LaunchPos.ToLocalPosition(),
            Sample.AltitudeM, Sample.AltitudeM - LaunchPos.y, sep3Done ? 0f : Sample.PlumeThrust01, Sample.PlumeExpansion01,
            Sample.Phase == Sa74IcbmPhase.ColdLaunch, dt);
    }

    private void TickSeparations(Vector3 localPos, Vector3 fwd, float now)
    {
        Vector3 vel = new Vector3(Sample.Vel.X, Sample.Vel.Y, Sample.Vel.Z);
        Vector3 right = root.transform.right;
        if (launchFx != null && (!sep1Done && Sample.Stage1Detached || !sep2Done && Sample.Stage2Detached))
            launchFx.Burst(localPos + fwd * (sep1Done ? 6.5f : -1.2f), Sample.AltitudeM);
        if (!sep1Done && Sample.Stage1Detached)
        {
            sep1Done = true;
            DetachPart(stage1, vel - fwd * 18f, new Vector3(0.4f, 0.2f, 0.3f), 22f);
            DetachPart(interstage12, vel - fwd * 10f + right * 4f, new Vector3(-0.7f, 0.5f, 0.4f), 20f);
            Sa74BlastAudio.PlayStageSepCue(localPos);
            if (smokeTrail != null && Datum.origin != null)
            {
                smokeTrail.transform.SetParent(Datum.origin, true);
                smokeEmission.rateOverTimeMultiplier = 0f;
            }
        }
        if (!sepFairingDone && Sample.FairingDetached)
        {
            sepFairingDone = true;
            DetachPart(fairingL, vel - right * 22f - fwd * 6f, FairingSpin(fairingL, new Vector3(0.5f, -1.6f, 0.4f)), 18f);
            DetachPart(fairingR, vel + right * 22f - fwd * 6f, FairingSpin(fairingR, new Vector3(0.5f, 1.6f, -0.4f)), 18f);
        }
        if (!sep2Done && Sample.Stage2Detached)
        {
            sep2Done = true;
            DetachPart(stage2, vel - fwd * 16f, new Vector3(0.6f, -0.3f, 0.2f), 22f);
            Sa74BlastAudio.PlayStageSepCue(localPos);
        }
        if (!sep3Done && Sample.Stage3Detached)
        {
            sep3Done = true;
            DetachPart(stage3, vel - fwd * 12f + right * 3f, new Vector3(-0.3f, 0.4f, 0.8f), 20f);
            Sa74BlastAudio.PlayStageSepCue(localPos);
        }
    }

    // Spins are in the rocket's frame; the SA-74K payload halves keep their model's import rotation, so map it into theirs.
    private Vector3 FairingSpin(Transform half, Vector3 spin) =>
        payloadAttached && half != null ? half.InverseTransformDirection(root.transform.TransformDirection(spin)) : spin;

    private void DetachPart(Transform part, Vector3 vel, Vector3 spin, float lifetime)
    {
        if (part == null || Datum.origin == null) return;
        part.SetParent(Datum.origin, true);
        debris.Add(new DebrisPiece { Go = part.gameObject, Velocity = vel, Spin = spin, Lifetime = lifetime });
    }

    private void TickDebris(float dt)
    {
        for (int i = debris.Count - 1; i >= 0; i--)
        {
            DebrisPiece piece = debris[i];
            piece.Age += dt;
            if (piece.Go == null || piece.Age >= piece.Lifetime || piece.Go.transform.position.y < Datum.LocalSeaY - 50f)
            {
                if (piece.Go != null) UnityEngine.Object.Destroy(piece.Go);
                debris.RemoveAt(i);
                continue;
            }
            piece.Velocity.y -= Scalar.Pull * dt;
            piece.Go.transform.position += piece.Velocity * dt;
            piece.Go.transform.Rotate(piece.Spin * (dt * Mathf.Rad2Deg), Space.Self);
        }
    }

    private void TickPlumes(Vector3 localPos, Vector3 fwd)
    {
        float thrust = Sample.PlumeThrust01;
        float exp = Sample.PlumeExpansion01;
        bool s1Active = !sep1Done && thrust > 0.02f;
        bool s2Active = sep1Done && !sep2Done && thrust > 0.02f;
        bool s3Active = sep2Done && !sep3Done && thrust > 0.02f;
        bool rvActive = Sample.PlasmaHeat01 > 0.02f;

        UpdatePlume(plume1, mpbBoost, hasPlasmaShader, s1Active, thrust * 2.2f, exp * 0.4f, new Vector3(2.8f + exp * 2.5f, 2.8f + exp * 2.5f, 24f + thrust * 12f));
        float fanWidth = 4.2f + exp * 18f;
        UpdatePlume(plume2, mpbVacuum, hasPlasmaShader, s2Active, thrust * 2.4f, exp, new Vector3(fanWidth, fanWidth, 20f + exp * 16f));
        UpdatePlume(plume3, mpbVacuum, hasPlasmaShader, s3Active, thrust * 1.4f, exp, new Vector3(2.2f + exp * 4f, 2.2f + exp * 4f, 8f));
        UpdatePlume(reentryFx, mpbReentry, hasPlasmaShader, rvActive, Sample.PlasmaHeat01 * 4.8f, 0f,
            new Vector3(4.6f, 4.6f, 26f + Sample.PlasmaHeat01 * 28f));

        if (smokeTrail != null && !sep1Done)
            smokeEmission.rateOverTimeMultiplier = (Sample.Phase == Sa74IcbmPhase.ColdLaunch && thrust < 0.05f ? 0.35f : thrust) * FxBus.Scales.Particles;
        if (reentryTrail != null)
            reentryEmission.rateOverTimeMultiplier = Sample.PlasmaHeat01 > 0.08f ? Sample.PlasmaHeat01 * FxBus.Scales.Particles : 0f;
    }

    private static void UpdatePlume(MeshRenderer mr, MaterialPropertyBlock mpb, bool hasShader, bool active, float intensity, float expansion, Vector3 scale)
    {
        if (mr == null) return;
        mr.enabled = active;
        if (!active) return;
        mr.transform.localScale = scale;
        if (hasShader)
        {
            mpb.SetFloat(IntensityId, intensity);
            mpb.SetFloat(ExpansionId, expansion);
            mr.SetPropertyBlock(mpb);
        }
    }

    private void TickHud()
    {
        float now = Time.unscaledTime;
        if (now < nextHud) return;
        nextHud = now + 0.1f;
        if (!HudBus.Bound) return;
        bool orbital = Mode == Sa74LaunchMode.Orbital;
        if (hudLine == null)
        {
            string channel = orbital ? OrbitalHudChannel : HudChannel;
            VanguardHudFeeds.DeclareChannel(channel, orbital ? "SA-74K" : "FLASHBACK");
            hudLine = VanguardHudFeeds.Acquire(channel, channel, "icbm_" + LaunchId);
        }
        float progress = Duration > 0.1f ? Mathf.Clamp01(Elapsed / Duration) : 1f;
        if (orbital) hudLine?.Set(HudTone.Info, PhaseLabel, "ORBIT T-" + Mathf.CeilToInt(Sample.TimeToImpactS) + " S", progress);
        else hudLine?.Set(HudTone.Warning, PhaseLabel, "TTI " + Mathf.CeilToInt(Sample.TimeToImpactS) + " S", progress);
    }

    private void ReleaseHud()
    {
        hudLine?.Release();
        hudLine = null;
    }

    private static string LabelOf(Sa74IcbmPhase phase)
    {
        switch (phase)
        {
            case Sa74IcbmPhase.ColdLaunch: return "SILO LAUNCH";
            case Sa74IcbmPhase.Stage1Boost: return "STAGE 1 BOOST";
            case Sa74IcbmPhase.Stage2Ascent: return "STAGE 2 ASCENT";
            case Sa74IcbmPhase.MidcourseCoast: return "MIDCOURSE COAST";
            case Sa74IcbmPhase.TerminalReentry: return "RV REENTRY";
            case Sa74IcbmPhase.UpperStage: return "STAGE 3 BURN";
            case Sa74IcbmPhase.Orbit: return "ORBIT";
            default: return "IMPACT";
        }
    }

    private static Mesh CreateConeMesh(string name, int sides, int rings, float rBack, float rTip, float length, float dirZ)
    {
        int vertsPerRing = sides + 1;
        var verts = new Vector3[vertsPerRing * (rings + 1)];
        var uvs = new Vector2[vertsPerRing * (rings + 1)];
        var tris = new int[sides * rings * 6];
        for (int r = 0; r <= rings; r++)
        {
            float v = (float)r / rings;
            float radius = Mathf.Lerp(rTip, rBack, Mathf.Pow(v, 0.78f));
            float z = dirZ * length * v;
            for (int i = 0; i <= sides; i++)
            {
                float u = (float)i / sides;
                float a = u * Mathf.PI * 2f;
                int vi = r * vertsPerRing + i;
                verts[vi] = new Vector3(Mathf.Cos(a) * radius, Mathf.Sin(a) * radius, z);
                uvs[vi] = new Vector2(u, v);
            }
        }
        int idx = 0;
        for (int r = 0; r < rings; r++)
        {
            for (int i = 0; i < sides; i++)
            {
                int a = r * vertsPerRing + i;
                int b = a + 1;
                int c = a + vertsPerRing;
                int d = c + 1;
                tris[idx++] = a; tris[idx++] = c; tris[idx++] = b;
                tris[idx++] = b; tris[idx++] = c; tris[idx++] = d;
            }
        }
        var m = new Mesh { name = name, vertices = verts, uv = uvs, triangles = tris };
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    public void Dispose()
    {
        Sa74BlastAudio.StopReentryCue(LaunchId);
        ReleaseHud();
        if (launchFx != null) launchFx.Release();
        launchFx = null;
        for (int i = 0; i < debris.Count; i++)
            if (debris[i].Go != null) UnityEngine.Object.Destroy(debris[i].Go);
        debris.Clear();
        if (smokeTrail != null) UnityEngine.Object.Destroy(smokeTrail.gameObject);
        if (reentryTrail != null) UnityEngine.Object.Destroy(reentryTrail.gameObject);
        if (root != null) UnityEngine.Object.Destroy(root);
        if (matBoost != null) UnityEngine.Object.Destroy(matBoost);
        if (matVacuum != null) UnityEngine.Object.Destroy(matVacuum);
        if (matReentry != null) UnityEngine.Object.Destroy(matReentry);
        root = null;
        smokeTrail = null;
        reentryTrail = null;
        matBoost = matVacuum = matReentry = null;
    }
}

/// <summary>Pushes a growing hole into the weather clouds around each SA-74N detonation by publishing the shock front's radius to the cloud renderer.</summary>
internal sealed class Sa74CloudClearance : MonoBehaviour, ISceneService
{
    private const int Maximum = CloudClearance.MaxSpheres;
    private const int BufferRingSize = 4;
    private static readonly CloudClearanceSphere[][][] snapshotBuffers = CreateSnapshotBuffers();
    private readonly Vector4[] centers = new Vector4[Maximum], shapes = new Vector4[Maximum];
    private int bufferSlot;
    private int previousCount;
    private int previousStamp = int.MinValue, observedEvents = -1;
    private uint observedEpoch;
    private float nextPublish, newestStarted = float.NaN;

    private static CloudClearanceSphere[][][] CreateSnapshotBuffers()
    {
        var buffers = new CloudClearanceSphere[BufferRingSize][][];
        for (int p = 0; p < buffers.Length; p++)
        {
            buffers[p] = new CloudClearanceSphere[Maximum + 1][];
            buffers[p][0] = Array.Empty<CloudClearanceSphere>();
            for (int n = 1; n <= Maximum; n++) buffers[p][n] = new CloudClearanceSphere[n];
        }
        return buffers;
    }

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
            float frontRadius = Sa74Fallout.FrontRadius(age, site.YieldKilotons);
            Sa74ClearanceCurve.Evaluate(age, site.YieldKilotons, frontRadius, out float radius, out float strength, out float edge);
            Vector3 global = site.Position.AsVector3();
            centers[count] = new Vector4(global.x, global.y, global.z, radius);
            shapes[count] = new Vector4(strength, edge, 0f, 0f);
            unchecked { stamp = stamp * 31 + (int)site.Id; stamp = stamp * 31 + (int)(radius / 10f); stamp = stamp * 31 + (int)(strength * 100f); stamp = stamp * 31 + (int)(edge / 50f); }
            unchecked { shadowStamp = shadowStamp * 31 + (int)site.Id; shadowStamp = shadowStamp * 31 + (int)(radius / 1000f); shadowStamp = shadowStamp * 31 + (int)(strength * 20f); }
            count++;
        }
        if (count == 0) stamp = 0;
        if (count == previousCount && stamp == previousStamp) return;
        // Ring-buffer per count so the array handed to CloudClearance is never mutated during concurrent bakes.
        bufferSlot = (bufferSlot + 1) & (BufferRingSize - 1);
        CloudClearanceSphere[] snapshot = snapshotBuffers[bufferSlot][count];
        for (int i = 0; i < count; i++) snapshot[i] = new CloudClearanceSphere(centers[i].x, centers[i].y, centers[i].z, centers[i].w, shapes[i].x, shapes[i].y);
        CloudClearance.PublishChannel(CloudClearance.Sa74Channel, snapshot, count == 0 ? 0 : shadowStamp, stamp);
        previousCount = count;
        previousStamp = stamp;
    }
    private void Clear()
    {
        previousCount = 0;
        previousStamp = int.MinValue; observedEvents = -1; newestStarted = float.NaN; nextPublish = 0f;
        CloudClearance.PublishChannel(CloudClearance.Sa74Channel, Array.Empty<CloudClearanceSphere>(), 0, 0);
    }
    private void OnDestroy() => Clear();
}

/// <summary>
/// Damages units in reach of an SA-74N as the shock front arrives, by distance and yield; anything behind solid cover at
/// the moment of the burst is spared. Host only.
/// </summary>
internal sealed class Sa74Exposure : MonoBehaviour, ISceneService
{
    private sealed class PendingTarget
    {
        internal readonly IDamageable Part;
        internal readonly Component Component;
        internal readonly Unit Unit;
        internal readonly bool IsAircraft;
        internal readonly float GroundDistance;
        internal readonly float Health;
        internal readonly float DamageAmount;

        internal PendingTarget(IDamageable part, Component component, Unit unit, bool isAircraft, float groundDistance, float health, float damageAmount)
        {
            Part = part;
            Component = component;
            Unit = unit;
            IsAircraft = isAircraft;
            GroundDistance = groundDistance;
            Health = health;
            DamageAmount = damageAmount;
        }
    }

    private sealed class TargetOrder : IComparer<PendingTarget>
    {
        internal static readonly TargetOrder Instance = new TargetOrder();
        public int Compare(PendingTarget a, PendingTarget b) => a.GroundDistance.CompareTo(b.GroundDistance);
    }

    private sealed class Front
    {
        internal Sa74Fallout.Site Site;
        internal List<PendingTarget> Targets;
        internal int Cursor;
    }

    internal static Sa74Exposure Instance { get; private set; }
    private readonly List<Front> fronts = new List<Front>();
    private uint epoch;

    private void Awake() { Instance = this; epoch = Sa74Fallout.Epoch; }

    internal static void Begin(Sa74Fallout.Site site, Vector3 burst)
    {
        if (!GameAccess.IsServer() || site == null) return;
        if (Instance == null)
        {
            ModLog.WarnOnce("sa74.exposure.missing", "SA-74N exposure front skipped: exposure service is not registered.");
            return;
        }
        Instance.BeginFront(site, burst);
    }

    private static Collider[] frontOverlapScratch = new Collider[2048];

    private void BeginFront(Sa74Fallout.Site site, Vector3 burst)
    {
        if (epoch != Sa74Fallout.Epoch) { ClearFronts(); epoch = Sa74Fallout.Epoch; }
        for (int i = 0; i < fronts.Count; i++) if (fronts[i].Site.Id == site.Id) return;

        float radius = Sa74Fallout.ShockRadius;
        Vector3 eye = burst + Vector3.up * 4f;
        var accepted = new HashSet<IDamageable>();
        var pending = new List<PendingTarget>();
        int colliderCount = Physics.OverlapSphereNonAlloc(eye, radius, frontOverlapScratch, Physics.AllLayers, QueryTriggerInteraction.Ignore);
        while (colliderCount == frontOverlapScratch.Length && frontOverlapScratch.Length < 32768)
        {
            frontOverlapScratch = new Collider[frontOverlapScratch.Length * 2];
            colliderCount = Physics.OverlapSphereNonAlloc(eye, radius, frontOverlapScratch, Physics.AllLayers, QueryTriggerInteraction.Ignore);
        }
        for (int i = 0; i < colliderCount; i++)
        {
            Collider collider = frontOverlapScratch[i];
            frontOverlapScratch[i] = null;
            if (collider == null) continue;
            IDamageable part = collider.GetComponentInParent<IDamageable>();
            // Map buildings collapse with the advancing front (Sa74Destruction), not all at once in the flash.
            if (part == null || part is MapBuilding || accepted.Contains(part)) continue;
            if (part is not Component component || component == null) continue;
            Unit unit = part.GetUnit();
            if (unit != null && (unit.disabled || !unit.IsServer)) continue;
            if (part is UnitPart candidate && (unit == null || candidate.hitPoints <= 0f)) continue;
            Vector3 target = collider.bounds.center;
            float dx = target.x - burst.x, dz = target.z - burst.z;
            float groundDistance = Mathf.Sqrt(dx * dx + dz * dz);
            if (Vector3.Distance(eye, target) >= radius || groundDistance > radius) continue;
            if (Physics.Linecast(eye, target, out RaycastHit cover, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore)
                && cover.collider != collider && cover.collider.GetComponentInParent<IDamageable>() != part) continue;

            bool isAircraft = unit is Aircraft;
            float health = part is UnitPart nativePart ? Mathf.Max(1f, nativePart.hitPoints) : 100f;
            float damageAmount = health * Sa74ExposureMath.DamageHealthMultiplier(groundDistance, site.YieldKilotons, site.BurstHeightM, isAircraft);
            if (damageAmount <= 0f) continue;
            accepted.Add(part);
            pending.Add(new PendingTarget(part, component, unit, isAircraft, groundDistance, health, damageAmount));
        }
        if (pending.Count == 0) return;
        pending.Sort(TargetOrder.Instance);
        fronts.Add(new Front { Site = site, Targets = pending });
    }

    private void Update()
    {
        if (fronts.Count == 0) return;
        if (epoch != Sa74Fallout.Epoch) { ClearFronts(); epoch = Sa74Fallout.Epoch; return; }
        if (!GameAccess.IsServer()) { ClearFronts(); return; }
        float now = Time.time;
        for (int f = fronts.Count - 1; f >= 0; f--)
        {
            Front front = fronts[f];
            float age = Mathf.Max(0f, now - front.Site.Started);
            float radius = Sa74Fallout.FrontRadius(age, front.Site.YieldKilotons);
            var owner = new PersistentID { Id = front.Site.Owner };
            while (front.Cursor < front.Targets.Count)
            {
                PendingTarget target = front.Targets[front.Cursor];
                if (target.GroundDistance > radius) break;
                front.Cursor++;
                Component component = target.Component;
                if (component == null || !component.gameObject.activeInHierarchy) continue;
                Unit unit = target.Unit;
                if (unit != null && (unit.disabled || !unit.IsServer)) continue;
                Unit liveUnit = target.Part.GetUnit();
                if (liveUnit != null && (liveUnit.disabled || !liveUnit.IsServer)) continue;
                if (target.Part is UnitPart unitPart &&
                    (unitPart == null || unitPart.parentUnit == null || unitPart.parentUnit.disabled || !unitPart.parentUnit.IsServer || unitPart.hitPoints <= 0f))
                    continue;
                try { target.Part.TakeDamage(0f, 0f, 1f, 0f, target.DamageAmount, owner); }
                catch (Exception error) { ModLog.WarnOnce("sa74.exposure.damage", error); }
            }
            if (front.Cursor >= front.Targets.Count) fronts.RemoveAt(f);
        }
    }

    private void ClearFronts() => fronts.Clear();

    internal static void ResetAll()
    {
        if (Instance != null) Instance.ClearFronts();
    }

    public void ResetForScene() => ClearFronts();

    private void OnDestroy()
    {
        ClearFronts();
        if (Instance == this) Instance = null;
    }
}

/// <summary>
/// Blacks out the map after an SA-74N: pulses prompt EMP flicker near ground zero, cascades substation failures behind the
/// shock front, keeps building, airbase and runway lights dead afterwards, and restores them cleanly when cleared.
/// </summary>
internal static class Sa74PowerCut
{
    private readonly struct LightEntry
    {
        internal readonly Renderer Renderer;
        internal readonly Light Lamp;
        internal readonly float GlobalX;
        internal readonly float GlobalZ;
        internal readonly int Seed;

        internal LightEntry(Renderer renderer, float gx, float gz, int seed)
        {
            Renderer = renderer; Lamp = null; GlobalX = gx; GlobalZ = gz; Seed = seed;
        }

        internal LightEntry(Light lamp, float gx, float gz, int seed)
        {
            Renderer = null; Lamp = lamp; GlobalX = gx; GlobalZ = gz; Seed = seed;
        }
    }

    private static readonly List<LightEntry> renderers = new List<LightEntry>();
    private static readonly List<LightEntry> lamps = new List<LightEntry>();
    private static readonly List<Renderer> scratchRenderers = new List<Renderer>();
    private static readonly List<Light> scratchLamps = new List<Light>();
    private static readonly HashSet<Renderer> trackedRenderers = new HashSet<Renderer>();
    private static readonly HashSet<Light> trackedLamps = new HashSet<Light>();
    private static readonly HashSet<Renderer> cutRenderers = new HashSet<Renderer>();
    private static readonly HashSet<Light> cutLamps = new HashSet<Light>();
    private static float next = float.NegativeInfinity;
    private static float nextScan = float.NegativeInfinity;
    private static int buildingRenderers;

    internal static float Blackout01 { get; private set; }

    internal static void Tick()
    {
        if (Sa74Fallout.Sites.Count == 0) { Blackout01 = 0f; return; }
        float nowUnscaled = Time.unscaledTime;
        if (nowUnscaled < next) return;

        float now = Time.time;
        float oldestAge = 0f, maxYieldScale = 1f;
        bool activeTransition = false;
        for (int i = 0; i < Sa74Fallout.Sites.Count; i++)
        {
            Sa74Fallout.Site s = Sa74Fallout.Sites[i];
            float age = Mathf.Max(0f, now - s.Started);
            oldestAge = Mathf.Max(oldestAge, age);
            maxYieldScale = Mathf.Max(maxYieldScale, Sa74BlastShape.YieldScale(s.YieldKilotons));
            if (age < 36f) activeTransition = true;
        }
        Blackout01 = Sa74BlackoutModel.GridDeadness01(oldestAge, maxYieldScale);

        if (nowUnscaled >= nextScan)
        {
            ScanLights();
            nextScan = nowUnscaled + 2.5f;
        }
        next = nowUnscaled + (activeTransition ? 0.08f : 2.5f);

        bool reducedFlashes = WeatherState.ReducedFlashes != null && WeatherState.ReducedFlashes();
        for (int i = 0; i < renderers.Count; i++)
        {
            LightEntry e = renderers[i];
            Renderer r = e.Renderer;
            if (r == null) continue;
            bool lit = activeTransition && IsEntryLit(e.GlobalX, e.GlobalZ, e.Seed, now, reducedFlashes);
            if (!lit)
            {
                if (r.enabled) { r.enabled = false; cutRenderers.Add(r); }
            }
            else if (cutRenderers.Contains(r) && !r.enabled)
            {
                r.enabled = true;
            }
        }
        for (int i = 0; i < lamps.Count; i++)
        {
            LightEntry e = lamps[i];
            Light l = e.Lamp;
            if (l == null) continue;
            bool lit = activeTransition && IsEntryLit(e.GlobalX, e.GlobalZ, e.Seed, now, reducedFlashes);
            if (!lit)
            {
                if (l.enabled) { l.enabled = false; cutLamps.Add(l); }
            }
            else if (cutLamps.Contains(l) && !l.enabled)
            {
                l.enabled = true;
            }
        }
    }

    private static bool IsEntryLit(float gx, float gz, int seed, float now, bool reducedFlashes)
    {
        for (int i = 0; i < Sa74Fallout.Sites.Count; i++)
        {
            Sa74Fallout.Site s = Sa74Fallout.Sites[i];
            float age = Mathf.Max(0f, now - s.Started);
            float dx = gx - s.Position.x, dz = gz - s.Position.z;
            float dist = Mathf.Sqrt(dx * dx + dz * dz);
            float front = Sa74Fallout.FrontRadius(age, s.YieldKilotons);
            float yScale = Sa74BlastShape.YieldScale(s.YieldKilotons);
            if (!Sa74BlackoutModel.IsGridLit(dist, front, age, yScale, seed, reducedFlashes)) return false;
        }
        return true;
    }

    internal static void Reset()
    {
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        bool night = level == null || !level.isDayLight;
        for (int i = 0; i < renderers.Count; i++)
        {
            Renderer r = renderers[i].Renderer;
            if (r != null && cutRenderers.Contains(r) && (night || i >= buildingRenderers)) r.enabled = true;
        }
        if (night) foreach (Light l in cutLamps) if (l != null) l.enabled = true;
        buildingRenderers = 0;
        Blackout01 = 0f;
        trackedRenderers.Clear();
        trackedLamps.Clear();
        cutRenderers.Clear();
        cutLamps.Clear();
        renderers.Clear();
        lamps.Clear();
        next = float.NegativeInfinity;
        nextScan = float.NegativeInfinity;
    }

    private static void ScanLights()
    {
        bool initial = renderers.Count == 0 && lamps.Count == 0;
        List<Unit> units = UnitRegistry.allUnits;
        for (int i = 0; i < units.Count; i++)
        {
            if (units[i] is not Building building || building == null) continue;
            foreach (BuildingLights b in building.GetComponentsInChildren<BuildingLights>(true))
            {
                if (b.renderers is Renderer[] r) AddRenderers(r);
                if (b.lights is Light[] l) AddLamps(l);
            }
        }
        scratchRenderers.Clear();
        scratchLamps.Clear();
        Sa74Destruction.CollectBuildingLights(scratchRenderers, scratchLamps);
        for (int i = 0; i < scratchRenderers.Count; i++) AddRenderer(scratchRenderers[i]);
        for (int i = 0; i < scratchLamps.Count; i++) AddLamp(scratchLamps[i]);
        scratchRenderers.Clear();
        scratchLamps.Clear();

        foreach (Airbase a in FactionRegistry.airbaseLookup.Values)
        {
            if (a == null) continue;
            foreach (BuildingLights b in a.GetComponentsInChildren<BuildingLights>(true))
            {
                if (b.renderers is Renderer[] r) AddRenderers(r);
                if (b.lights is Light[] l) AddLamps(l);
            }
        }
        if (initial) buildingRenderers = renderers.Count;
        foreach (Airbase a in FactionRegistry.airbaseLookup.Values)
            if (a != null && a.runwayLights is Renderer[] r) AddRenderers(r);
    }

    private static void AddRenderers(Renderer[] list)
    {
        for (int i = 0; i < list.Length; i++) AddRenderer(list[i]);
    }

    private static void AddLamps(Light[] list)
    {
        for (int i = 0; i < list.Length; i++) AddLamp(list[i]);
    }

    private static void AddRenderer(Renderer r)
    {
        if (r == null || !trackedRenderers.Add(r)) return;
        GlobalPosition gp = Datum.origin != null ? r.transform.GlobalPosition() : new GlobalPosition(r.transform.position);
        int seed = unchecked((int)Deterministic.Hash((int)(gp.x * 0.25f), (int)(gp.z * 0.25f), 0x4C54, 1));
        renderers.Add(new LightEntry(r, gp.x, gp.z, seed));
    }

    private static void AddLamp(Light l)
    {
        if (l == null || !trackedLamps.Add(l)) return;
        GlobalPosition gp = Datum.origin != null ? l.transform.GlobalPosition() : new GlobalPosition(l.transform.position);
        int seed = unchecked((int)Deterministic.Hash((int)(gp.x * 0.25f), (int)(gp.z * 0.25f), 0x4C54, 2));
        lamps.Add(new LightEntry(l, gp.x, gp.z, seed));
    }
}

internal static class Sa74NativeGround
{
    internal static void Prepare(GameObject blast, float targetKilotons, bool groundBurst)
    {
        if (blast == null || targetKilotons <= 0f) return;
        Shockwave source = blast.GetComponentInChildren<Shockwave>(true);
        if (source != null)
        {
            // Strip donor shockwave decals and vapor shell before Shockwave.Start() runs: at 75-90 km shock radius
            // URP's flat groundShockwaveShader DecalProjector spans 180 km as an unshaded white rectangle across terrain.
            // Sa74ThermonuclearVfx and Sa74GroundScar own the 3D ground shockwave ring, Wilson dome, and crater scar.
            if (source.groundDecal != null)
            {
                source.groundDecal.SetActive(false);
                UnityEngine.Object.Destroy(source.groundDecal);
                source.groundDecal = null;
            }
            if (source.waterDecal != null)
            {
                source.waterDecal.SetActive(false);
                UnityEngine.Object.Destroy(source.waterDecal);
                source.waterDecal = null;
            }
            if (source.vaporCloud != null)
            {
                source.vaporCloud.SetActive(false);
                UnityEngine.Object.Destroy(source.vaporCloud);
                source.vaporCloud = null;
            }
        }
        foreach (DecalProjector projector in blast.GetComponentsInChildren<DecalProjector>(true))
            if (projector != null) projector.enabled = false;
        foreach (DecalSpawner spawner in blast.GetComponentsInChildren<DecalSpawner>(true))
            if (spawner != null) spawner.enabled = false;
    }

    internal static void Reset()
    {
    }
}
