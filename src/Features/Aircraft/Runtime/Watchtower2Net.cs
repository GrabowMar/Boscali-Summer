using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Net;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

[NetworkMessage]
internal struct WatchtowerFacIntent
{
    public byte Protocol;
    public uint AircraftId;
    public byte Mode; // 0 = toggle, 1 = on, 2 = off
}

[NetworkMessage]
internal struct WatchtowerFacState
{
    public byte Protocol;
    public uint AircraftId;
    public bool FacActive;
    public byte ChannelCap;
    public byte LasedCount;
    public uint Target0;
    public uint Target1;
    public uint Target2;
    public uint Target3;
}

[NetworkMessage]
internal struct VeilCloudSync
{
    public byte Protocol;
    public uint CloudId;
    public Vector3 Position;
    public Vector3 Velocity;
    public float Radius;
    public float RemainingS;
    public bool Active;
    public bool IsSnapshot;
    public uint AircraftId;
    public byte PodIndex;
    public byte TubeIndex;
    public byte PodAmmo;
}

[NetworkMessage]
internal struct TempestStageEvent
{
    public byte Protocol;
    public byte Stage; // 0 = aerosol disperse, 1 = ignition blast
    public Vector3 Position;
    public float Radius;
}

[NetworkMessage]
internal struct TectonImpactEvent
{
    public byte Protocol;
    public byte Stage; // 0 = borehole burrow tremor, 1 = seismic geyser blast
    public Vector3 Position;
    public Vector3 Normal;
    public float DelayS;
}

/// <summary>
/// Network messages of the Watchtower II targeting pod: a pilot's request to switch FAC auto-paint, and the host's list of
/// lased targets for all clients and late joiners.
/// </summary>
internal static class WatchtowerNet
{
    internal const byte ProtocolVersion = 1;
    internal const byte ModeToggle = 0, ModeOn = 1, ModeOff = 2;

    private static readonly SenderThrottle Throttle = new SenderThrottle();

    internal static void Reset() => Throttle.Clear();

    internal static void OnPeerDisconnected(INetworkPlayer peer)
    {
        if (peer != null && peer.TryGetPlayer(out Player player) && player != null)
        {
            ulong playerId = DroneRoster.PlayerId(player);
            if (playerId != 0ul) Throttle.Remove(playerId);
        }
    }

    internal static void WriteIntent(NetworkWriter w, WatchtowerFacIntent v)
    {
        w.WriteByte(v.Protocol);
        w.WritePackedUInt32(v.AircraftId);
        w.WriteByte(v.Mode);
    }

    internal static WatchtowerFacIntent ReadIntent(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new WatchtowerFacIntent { Protocol = protocol };
        return new WatchtowerFacIntent
        {
            Protocol = protocol,
            AircraftId = r.ReadPackedUInt32(),
            Mode = r.ReadByte(),
        };
    }

    internal static void WriteState(NetworkWriter w, WatchtowerFacState v)
    {
        w.WriteByte(v.Protocol);
        w.WritePackedUInt32(v.AircraftId);
        w.WriteBoolean(v.FacActive);
        w.WriteByte(v.ChannelCap);
        w.WriteByte(v.LasedCount);
        w.WritePackedUInt32(v.Target0);
        w.WritePackedUInt32(v.Target1);
        w.WritePackedUInt32(v.Target2);
        w.WritePackedUInt32(v.Target3);
    }

    internal static WatchtowerFacState ReadState(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new WatchtowerFacState { Protocol = protocol };
        return new WatchtowerFacState
        {
            Protocol = protocol,
            AircraftId = r.ReadPackedUInt32(),
            FacActive = r.ReadBoolean(),
            ChannelCap = r.ReadByte(),
            LasedCount = r.ReadByte(),
            Target0 = r.ReadPackedUInt32(),
            Target1 = r.ReadPackedUInt32(),
            Target2 = r.ReadPackedUInt32(),
            Target3 = r.ReadPackedUInt32(),
        };
    }

    internal static void RequestToggle(Aircraft aircraft, byte mode = ModeToggle)
    {
        if (aircraft == null || aircraft.disabled || !MissionProfile.AllowsModule("vanguard")) return;
        if (GameAccess.IsServer())
        {
            Watchtower2Service.SetFacServer(aircraft, mode);
            return;
        }
        if (NetHub.Live == null) return;
        NetHub.Live.SendToServer(new WatchtowerFacIntent
        {
            Protocol = ProtocolVersion,
            AircraftId = aircraft.persistentID.Id,
            Mode = mode,
        });
    }

    internal static void ReceiveIntent(INetworkPlayer sender, WatchtowerFacIntent msg)
    {
        if (!GameAccess.IsServer() || !MissionProfile.AllowsModule("vanguard") || msg.Protocol != ProtocolVersion || msg.Mode > ModeOff) return;
        if (sender == null || !sender.IsAuthenticated || !sender.IsConnected || !sender.TryGetPlayer(out Player player) || player == null) return;
        ulong playerId = DroneRoster.PlayerId(player);
        if (playerId == 0ul) return;
        float now = Time.unscaledTime;
        Throttle.Prune(now);
        if (!Throttle.Allow(playerId, now, WatchtowerDomain.FacThrottleS)) return;

        Aircraft aircraft = player.Aircraft;
        if (aircraft == null || aircraft.disabled || aircraft.Owner != sender || aircraft.Player != player) return;
        if (msg.AircraftId != aircraft.persistentID.Id) return;
        if (!Watchtower2Service.HasPod(aircraft)) return;

        Watchtower2Service.SetFacServer(aircraft, msg.Mode);
    }

    internal static void BroadcastState(Aircraft aircraft, bool facActive, int channelCap, IReadOnlyList<uint> lasedIds)
    {
        if (!GameAccess.IsServer() || aircraft == null) return;
        WatchtowerFacState state = BuildState(aircraft.persistentID.Id, facActive, channelCap, lasedIds);
        if (NetHub.Live != null) NetHub.Live.Broadcast(state, excludeLocalPlayer: true);
    }

    internal static void SendSnapshotTo(INetworkPlayer peer, uint aircraftId, bool facActive, int channelCap, IReadOnlyList<uint> lasedIds)
    {
        if (!GameAccess.IsServer() || peer == null || NetHub.Live == null) return;
        NetHub.Live.SendTo(peer, BuildState(aircraftId, facActive, channelCap, lasedIds));
    }

    internal static void ReceiveState(INetworkPlayer sender, WatchtowerFacState msg)
    {
        if (!MissionProfile.AllowsModule("vanguard") || msg.Protocol != ProtocolVersion || GameAccess.IsServer() ||
            !NetHub.IsCurrentServerPeer(sender)) return;
        if (msg.AircraftId == 0u || msg.ChannelCap > WatchtowerDomain.MaxChannels || msg.LasedCount > WatchtowerDomain.MaxChannels) return;
        Watchtower2Service.ApplyClientState(msg);
    }

    internal static void OnClientAuthenticated(INetworkPlayer peer)
    {
        if (!GameAccess.IsServer() || !MissionProfile.AllowsModule("vanguard")) return;
        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        NetworkServer server = manager != null ? manager.Server : null;
        if (server == null || !server.Active || peer == null || peer == server.LocalPlayer || !peer.IsAuthenticated || !peer.IsConnected) return;
        Watchtower2Service.SendSnapshots(peer);
    }

    private static WatchtowerFacState BuildState(uint aircraftId, bool facActive, int channelCap, IReadOnlyList<uint> lasedIds)
    {
        int count = lasedIds != null ? lasedIds.Count : 0;
        return new WatchtowerFacState
        {
            Protocol = ProtocolVersion,
            AircraftId = aircraftId,
            FacActive = facActive,
            ChannelCap = (byte)Mathf.Clamp(channelCap, 0, WatchtowerDomain.MaxChannels),
            LasedCount = (byte)Mathf.Clamp(count, 0, WatchtowerDomain.MaxChannels),
            Target0 = count > 0 ? lasedIds[0] : 0u,
            Target1 = count > 1 ? lasedIds[1] : 0u,
            Target2 = count > 2 ? lasedIds[2] : 0u,
            Target3 = count > 3 ? lasedIds[3] : 0u,
        };
    }
}

/// <summary>
/// Sends Veil smoke clouds from the host to clients, with the pod and tube that fired so that ammunition counts match, and
/// the clouds still in the air to a late joiner.
/// </summary>
internal static class VeilNet
{
    internal const byte ProtocolVersion = 2;

    internal static void Write(NetworkWriter w, VeilCloudSync v)
    {
        w.WriteByte(v.Protocol);
        w.WritePackedUInt32(v.CloudId);
        w.WriteBoolean(v.Active);
        if (!v.Active) return;
        w.WriteBoolean(v.IsSnapshot);
        w.WriteVector3(v.Position);
        w.WriteVector3(v.Velocity);
        w.WriteSingle(v.Radius);
        w.WriteSingle(v.RemainingS);
        if (v.IsSnapshot) return;
        w.WritePackedUInt32(v.AircraftId);
        w.WriteByte(v.PodIndex);
        w.WriteByte(v.TubeIndex);
        w.WriteByte(v.PodAmmo);
    }

    internal static VeilCloudSync Read(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new VeilCloudSync { Protocol = protocol };
        var msg = new VeilCloudSync
        {
            Protocol = protocol,
            CloudId = r.ReadPackedUInt32(),
            Active = r.ReadBoolean(),
        };
        if (msg.Active)
        {
            msg.IsSnapshot = r.ReadBoolean();
            msg.Position = r.ReadVector3();
            msg.Velocity = r.ReadVector3();
            msg.Radius = r.ReadSingle();
            msg.RemainingS = r.ReadSingle();
            if (!msg.IsSnapshot)
            {
                msg.AircraftId = r.ReadPackedUInt32();
                msg.PodIndex = r.ReadByte();
                msg.TubeIndex = r.ReadByte();
                msg.PodAmmo = r.ReadByte();
            }
        }
        return msg;
    }

    internal static void BroadcastCloud(
        uint cloudId,
        GlobalPosition position,
        Vector3 velocity,
        float radius,
        float remainingS,
        bool active,
        bool isSnapshot,
        uint aircraftId = 0u,
        byte podIndex = 0,
        byte tubeIndex = 0,
        byte podAmmo = 0)
    {
        if (!GameAccess.IsServer() || NetHub.Live == null) return;
        NetHub.Live.Broadcast(new VeilCloudSync
        {
            Protocol = ProtocolVersion,
            CloudId = cloudId,
            Position = position.AsVector3(),
            Velocity = velocity,
            Radius = radius,
            RemainingS = remainingS,
            Active = active,
            IsSnapshot = isSnapshot,
            AircraftId = aircraftId,
            PodIndex = podIndex,
            TubeIndex = tubeIndex,
            PodAmmo = podAmmo,
        }, excludeLocalPlayer: true);
    }

    internal static void Receive(INetworkPlayer sender, VeilCloudSync msg)
    {
        if (!MissionProfile.AllowsModule("vanguard") || msg.Protocol != ProtocolVersion || GameAccess.IsServer() ||
            !NetHub.IsCurrentServerPeer(sender)) return;
        if (msg.CloudId == 0u) return;
        if (msg.Active)
        {
            if (!IsFinite(msg.Position) || !IsFinite(msg.Velocity) || !float.IsFinite(msg.Radius) || !float.IsFinite(msg.RemainingS)) return;
            if (msg.Radius <= 0f || msg.Radius > 500f || msg.RemainingS <= 0f || msg.RemainingS > 120f) return;
        }
        var pos = new GlobalPosition(msg.Position.x, msg.Position.y, msg.Position.z);
        VeilCloudRegistry.SyncFromServer(msg.CloudId, pos, msg.Velocity, msg.Radius, msg.RemainingS, msg.Active, msg.IsSnapshot);
        VeilCloudFx.Sync(msg.CloudId, pos, msg.Velocity, msg.Radius, msg.RemainingS, msg.Active, msg.IsSnapshot);
        if (msg.Active && !msg.IsSnapshot && msg.AircraftId != 0u &&
            UnitRegistry.TryGetUnit(new PersistentID { Id = msg.AircraftId }, out Unit unit) && unit is Aircraft owner)
        {
            VeilPodService.MirrorFire(owner, msg.PodIndex, msg.TubeIndex, msg.PodAmmo, msg.Velocity);
        }
    }

    internal static void OnClientAuthenticated(INetworkPlayer peer)
    {
        if (!GameAccess.IsServer() || !MissionProfile.AllowsModule("vanguard") || NetHub.Live == null) return;
        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        NetworkServer server = manager != null ? manager.Server : null;
        if (server == null || !server.Active || peer == null || peer == server.LocalPlayer || !peer.IsAuthenticated || !peer.IsConnected) return;
        VeilCloudRegistry.SendSnapshots(peer);
    }

    private static bool IsFinite(Vector3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);
}

internal static class TempestNet
{
    internal const byte ProtocolVersion = 1;
    internal const byte StageDisperse = 0, StageIgnite = 1;

    internal static void Write(NetworkWriter w, TempestStageEvent v)
    {
        w.WriteByte(v.Protocol);
        w.WriteByte(v.Stage);
        w.WriteVector3(v.Position);
        w.WriteSingle(v.Radius);
    }

    internal static TempestStageEvent Read(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new TempestStageEvent { Protocol = protocol };
        return new TempestStageEvent
        {
            Protocol = protocol,
            Stage = r.ReadByte(),
            Position = r.ReadVector3(),
            Radius = r.ReadSingle(),
        };
    }

    internal static void BroadcastStage(byte stage, GlobalPosition position, float radius)
    {
        if (!GameAccess.IsServer()) return;
        TempestCloudFx.Play(stage, position, radius);
        if (NetHub.Live == null) return;
        NetHub.Live.Broadcast(new TempestStageEvent
        {
            Protocol = ProtocolVersion,
            Stage = stage,
            Position = position.AsVector3(),
            Radius = radius,
        }, excludeLocalPlayer: true);
    }

    internal static void Receive(INetworkPlayer sender, TempestStageEvent msg)
    {
        if (!MissionProfile.AllowsModule("vanguard") || msg.Protocol != ProtocolVersion || GameAccess.IsServer() ||
            !NetHub.IsCurrentServerPeer(sender)) return;
        if (msg.Stage > StageIgnite || !IsFinite(msg.Position) || !float.IsFinite(msg.Radius) || msg.Radius <= 0f || msg.Radius > 300f) return;
        TempestCloudFx.Play(msg.Stage, new GlobalPosition(msg.Position.x, msg.Position.y, msg.Position.z), msg.Radius);
    }

    private static bool IsFinite(Vector3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);
}

internal static class TectonNet
{
    internal const byte ProtocolVersion = 1;
    internal const byte StageBurrow = 0, StageBlast = 1;

    internal static void Write(NetworkWriter w, TectonImpactEvent v)
    {
        w.WriteByte(v.Protocol);
        w.WriteByte(v.Stage);
        w.WriteVector3(v.Position);
        w.WriteVector3(v.Normal);
        w.WriteSingle(v.DelayS);
    }

    internal static TectonImpactEvent Read(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new TectonImpactEvent { Protocol = protocol };
        return new TectonImpactEvent
        {
            Protocol = protocol,
            Stage = r.ReadByte(),
            Position = r.ReadVector3(),
            Normal = r.ReadVector3(),
            DelayS = r.ReadSingle(),
        };
    }

    internal static void BroadcastImpact(byte stage, GlobalPosition position, Vector3 normal, float delayS)
    {
        if (!GameAccess.IsServer()) return;
        Vector3 safeNormal = normal.sqrMagnitude > 1e-4f ? normal.normalized : Vector3.up;
        TectonBoreholeFx.Play(stage, position, safeNormal, delayS);
        if (NetHub.Live == null) return;
        NetHub.Live.Broadcast(new TectonImpactEvent
        {
            Protocol = ProtocolVersion,
            Stage = stage,
            Position = position.AsVector3(),
            Normal = safeNormal,
            DelayS = delayS,
        }, excludeLocalPlayer: true);
    }

    internal static void Receive(INetworkPlayer sender, TectonImpactEvent msg)
    {
        if (!MissionProfile.AllowsModule("vanguard") || msg.Protocol != ProtocolVersion || GameAccess.IsServer() ||
            !NetHub.IsCurrentServerPeer(sender)) return;
        if (msg.Stage > StageBlast || !IsFinite(msg.Position) || !IsFinite(msg.Normal) || !float.IsFinite(msg.DelayS) || msg.DelayS < 0f || msg.DelayS > 10f) return;
        Vector3 safeNormal = msg.Normal.sqrMagnitude > 1e-4f ? msg.Normal.normalized : Vector3.up;
        TectonBoreholeFx.Play(msg.Stage, new GlobalPosition(msg.Position.x, msg.Position.y, msg.Position.z), safeNormal, msg.DelayS);
    }

    private static bool IsFinite(Vector3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);
}
