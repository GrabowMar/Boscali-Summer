using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Util;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

[NetworkMessage]
internal struct BlackoutCloudMessage
{
    public byte Protocol;
    public uint Id;
    public uint OwnerId;
    public string OwnerFaction;
    public Vector3 Position;
    public float Radius;
    public float RemainingS;
}

/// <summary>
/// Tells clients, including late joiners, where CBU-94 Blackout graphite clouds hang and how long they last, and checks
/// each message before showing it.
/// </summary>
internal static class BlackoutNet
{
    internal const byte ProtocolVersion = 2;
    private const float MinRadius = 50f, MaxRadius = 600f, MaxRemaining = 60f;

    internal static void Write(NetworkWriter w, BlackoutCloudMessage v)
    {
        w.WriteByte(v.Protocol);
        w.WritePackedUInt32(v.Id);
        w.WritePackedUInt32(v.OwnerId);
        w.WriteString(TextClean.Clip(v.OwnerFaction, 64));
        w.WriteVector3(v.Position);
        w.WriteSingle(v.Radius);
        w.WriteSingle(v.RemainingS);
    }

    internal static BlackoutCloudMessage Read(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new BlackoutCloudMessage { Protocol = protocol };
        return new BlackoutCloudMessage
        {
            Protocol = protocol,
            Id = r.ReadPackedUInt32(),
            OwnerId = r.ReadPackedUInt32(),
            OwnerFaction = TextClean.Clip(r.ReadString(), 64),
            Position = r.ReadVector3(),
            Radius = r.ReadSingle(),
            RemainingS = r.ReadSingle(),
        };
    }

    internal static void BroadcastCloud(uint id, uint ownerId, string ownerFaction, GlobalPosition at, float radius, float remainingS)
    {
        if (!GameAccess.IsServer()) return;
        var msg = new BlackoutCloudMessage
        {
            Protocol = ProtocolVersion,
            Id = id,
            OwnerId = ownerId,
            OwnerFaction = ownerFaction,
            Position = at.AsVector3(),
            Radius = radius,
            RemainingS = remainingS,
        };
        BlackoutVisuals.ShowCloud(id, ownerId, at, radius, remainingS);
        if (NetHub.Live != null) NetHub.Live.Broadcast(msg, excludeLocalPlayer: true);
    }

    internal static void OnClientAuthenticated(INetworkPlayer peer)
    {
        if (!MissionProfile.AllowsModule("vanguard") || NetHub.Live == null) return;
        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        NetworkServer server = manager != null ? manager.Server : null;
        if (server == null || !server.Active || peer == null || peer == server.LocalPlayer ||
            !peer.IsAuthenticated || !peer.IsConnected) return;
        BlackoutService.SendSnapshotTo(peer);
    }

    internal static void Receive(INetworkPlayer sender, BlackoutCloudMessage msg)
    {
        if (!MissionProfile.AllowsModule("vanguard") || msg.Protocol != ProtocolVersion || GameAccess.IsServer() ||
            !NetHub.IsCurrentServerPeer(sender)) return;
        if (!Finite(msg.Position) || !float.IsFinite(msg.Radius) || !float.IsFinite(msg.RemainingS)) return;
        if (msg.Radius < MinRadius || msg.Radius > MaxRadius || msg.RemainingS <= 0f || msg.RemainingS > MaxRemaining) return;
        BlackoutVisuals.ShowCloud(msg.Id, msg.OwnerId, new GlobalPosition(msg.Position), msg.Radius, msg.RemainingS);
        BlackoutService.Remember(msg.Id, new GlobalPosition(msg.Position),
            string.IsNullOrEmpty(msg.OwnerFaction) ? null : FactionRegistry.HqFromName(msg.OwnerFaction), msg.Radius, msg.RemainingS);
    }

    private static bool Finite(Vector3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);
}

/// <summary>Turns the content pack's old ADM-160J decoy into the CBU-94 Blackout weapon and its racks, and points old loadout keys at it.</summary>
internal static class BlackoutStore
{
    private const string LegacySingle = "_AGM_heavy_single";
    private const string LegacyTriple = "_AGM_heavy_triple";
    private const string LegacyBay = "_CruiseMissile1_internalx2";

    private static MissileDefinition definition;
    private static GameObject prefab;
    private static ClientObjectManager registeredWith;

    internal static void Reset() => registeredWith = null;

    internal static MissileDefinition Definition => definition;

    // Retires ADM-160J Shadow (VG_MaldJ + all VG_MaldJ_* mounts) in-place and inserts CBU-94 Blackout.
    internal static void Replace(List<INetworkDefinition> entries)
    {
        MissileDefinition donor = null;
        WeaponMount single = null;
        WeaponMount bay = null;
        for (int i = 0; i < entries.Count; i++)
        {
            INetworkDefinition entry = entries[i];
            if (entry is MissileDefinition m && m.jsonKey == VanguardKeys.MaldJ) donor = m;
            if (entry is not WeaponMount mount) continue;
            if (mount.jsonKey == VanguardKeys.MaldJ + LegacySingle) single = mount;
            else if (mount.jsonKey == VanguardKeys.MaldJ + LegacyBay) bay = mount;
        }
        entries.RemoveAll(entry =>
            (entry is MissileDefinition m && m.jsonKey == VanguardKeys.MaldJ) ||
            (entry is WeaponMount w && w.jsonKey != null && w.jsonKey.StartsWith(VanguardKeys.MaldJ + "_", StringComparison.Ordinal)));

        if (donor == null || single == null || bay == null)
            throw new InvalidOperationException("Legacy VG_MaldJ airframe or rack missing from content pack");

        definition = BuildMissile(donor);
        WeaponMount singleMount = BuildMount(single, VanguardKeys.BlackoutSingle, definition);
        WeaponMount bayMount = BuildMount(bay, VanguardKeys.BlackoutBay, definition);

        entries.Add(definition);
        entries.Add(singleMount);
        entries.Add(bayMount);
    }

    // Resolves donor keys used by the bundled hardpoint manifest and saved loadouts to CBU-94 Blackout.
    internal static void RegisterAliases()
    {
        if (Encyclopedia.Lookup == null || Encyclopedia.WeaponLookup == null) return;
        if (!Encyclopedia.Lookup.TryGetValue(VanguardKeys.Blackout, out UnitDefinition blackout) ||
            !Encyclopedia.WeaponLookup.TryGetValue(VanguardKeys.BlackoutSingle, out WeaponMount single) ||
            !Encyclopedia.WeaponLookup.TryGetValue(VanguardKeys.BlackoutBay, out WeaponMount bay))
            return;

        Encyclopedia.Lookup[VanguardKeys.MaldJ] = blackout;
        Encyclopedia.WeaponLookup[VanguardKeys.MaldJ + LegacySingle] = single;
        Encyclopedia.WeaponLookup[VanguardKeys.MaldJ + LegacyTriple] = single;
        Encyclopedia.WeaponLookup[VanguardKeys.MaldJ + LegacyBay] = bay;
    }

    internal static void EnsureRegistered(bool byGame)
    {
        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        ClientObjectManager objects = manager != null ? manager.ClientObjectManager : null;
        if (objects == null || prefab == null) return;
        if (byGame)
        {
            Encyclopedia encyclopedia = GameAccess.EncyclopediaOrNull;
            if (definition != null && encyclopedia != null && encyclopedia.missiles.Contains(definition)) registeredWith = objects;
            return;
        }
        if (objects == registeredWith || manager.Client == null || !manager.Client.Active) return;
        registeredWith = objects;
        objects.RegisterPrefab(prefab.GetComponent<NetworkIdentity>());
    }

    private static MissileDefinition BuildMissile(MissileDefinition donor)
    {
        prefab = RuntimeStores.Template(donor.unitPrefab, VanguardKeys.Blackout);
        Missile m = prefab.GetComponent<Missile>();
        prefab.GetComponent<NetworkIdentity>().PrefabHash = VanguardPrefabHashes.Blackout;

        if (StoreArt.Prefab(StoreArt.Blackout) != null)
        {
            Transform old = prefab.transform.Find("VanguardVisual");
            if (old != null) Object.DestroyImmediate(old.gameObject);
            GameObject art = StoreArt.Spawn(StoreArt.Blackout, prefab.transform);
            art.name = "VanguardVisual";
        }

        WeaponInfo info = Object.Instantiate(m.GetWeaponInfo());
        MissileDefinition def = Object.Instantiate(donor);
        info.name = VanguardKeys.BlackoutInfo;
        info.weaponName = BlackoutRules.Name;
        info.shortName = BlackoutRules.ShortName;
        info.description = BlackoutRules.Description;
        info.massPerRound = BlackoutRules.Mass;
        info.costPerRound = VanguardPrices.Munition(VanguardKeys.Blackout);
        info.blastDamage = BlackoutRules.BlastYield;
        info.pierceDamage = BlackoutRules.PierceDamage;
        info.weaponPrefab = prefab;

        TargetRequirements limits = info.targetRequirements;
        limits.maxAltitude = 500f;
        limits.maxSpeed = 60f;
        info.targetRequirements = limits;
        var roles = info.effectiveness;
        roles.antiRadar = 1f;
        roles.antiSurface = 0.6f;
        roles.antiAir = 0f;
        info.effectiveness = roles;

        Sprite icon = AssetStore.Sprite("BoscaliSummer.Vanguard.Icons.Blackout_Icon.png", 100f, 1024 * 1024);
        if (icon != null) info.weaponIcon = icon;

        def.name = def.jsonKey = VanguardKeys.Blackout;
        def.unitName = info.weaponName;
        def.description = info.description;
        def.value = info.costPerRound;
        def.mass = BlackoutRules.Mass;
        def.radarSize = BlackoutRules.RadarSize;
        def.length = 2.60f;
        def.width = 0.44f;
        def.height = 0.38f;
        def.unitPrefab = prefab;

        m.definition = def;
        m.info = info;
        m.mass = BlackoutRules.Mass;
        m.finArea = BlackoutRules.FinArea;
        m.gLimit = BlackoutRules.GLimit;
        m.maxTurnRate = BlackoutRules.TurnRate;
        m.blastYield = BlackoutRules.BlastYield;
        m.pierceDamage = BlackoutRules.PierceDamage;
        m.impactFuse = false;
        if (m.seeker != null) m.seeker.triggerMissileWarning = false;

        return def;
    }

    private static WeaponMount BuildMount(WeaponMount source, string key, MissileDefinition carrier)
    {
        WeaponMount mount = Object.Instantiate(source);
        mount.name = mount.jsonKey = key;
        mount.prefab = RuntimeStores.Template(source.prefab, key);
        WeaponInfo info = carrier.unitPrefab.GetComponent<Missile>().GetWeaponInfo();
        mount.info = info;
        int stations = mount.prefab.GetComponentsInChildren<MountedMissile>(true).Length;
        mount.mountName = stations > 1 ? info.weaponName + " x" + stations : info.weaponName;
        foreach (MountedMissile station in mount.prefab.GetComponentsInChildren<MountedMissile>(true))
        {
            station.info = info;
            if (StoreArt.Prefab(StoreArt.Blackout) == null) continue;
            Transform old = station.transform.Find("VanguardVisual");
            GameObject visual = StoreArt.Spawn(StoreArt.Blackout, station.transform);
            visual.name = "VanguardVisual";
            // Pop-out wings ride folded, the pose the flight art starts from (BlackoutWingVisuals); spread they clip the next pylon.
            RigJoint.Of(StoreArt.Joint(visual.transform, "WingL"), station.transform.up).Turn(-BlackoutWingVisuals.SwingDeg);
            RigJoint.Of(StoreArt.Joint(visual.transform, "WingR"), station.transform.up).Turn(BlackoutWingVisuals.SwingDeg);
            if (old == null) continue;
            visual.transform.localPosition = old.localPosition;
            Object.DestroyImmediate(old.gameObject);
        }
        AirframePrefabBank.SanitizeColorableMounts(mount.prefab);
        return mount;
    }
}
