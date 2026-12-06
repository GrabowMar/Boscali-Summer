using System;
using Mirage;
using Mirage.Serialization;
using UnityEngine;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;

namespace BoscaliSummer.Features.Airframes.Runtime;

internal enum AegisCue : byte { Intercept = 1, SnapHit = 2, Destroyed = 3, NoThreat = 4, Empty = 5 }

[NetworkMessage]
internal struct AegisEvent
{
    public byte Protocol;
    public uint LauncherId;
    public byte Cue;
    public byte PodIndex;
    public byte CellIndex;
    public byte Ammo;
    public ushort RangeM;
}

internal static class AegisNet
{
    internal const byte ProtocolVersion = 3;
    internal const byte NoPod = byte.MaxValue;

    internal static void Write(NetworkWriter w, AegisEvent v)
    {
        w.WriteByte(v.Protocol);
        w.WritePackedUInt32(v.LauncherId);
        w.WriteByte(v.Cue);
        w.WriteByte(v.PodIndex);
        w.WriteByte(v.CellIndex);
        w.WriteByte(v.Ammo);
        w.WriteUInt16(v.RangeM);
    }

    internal static AegisEvent Read(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new AegisEvent { Protocol = protocol };
        return new AegisEvent
        {
            Protocol = protocol,
            LauncherId = r.ReadPackedUInt32(),
            Cue = r.ReadByte(),
            PodIndex = r.ReadByte(),
            CellIndex = r.ReadByte(),
            Ammo = r.ReadByte(),
            RangeM = r.ReadUInt16(),
        };
    }

    internal static void Raise(Unit launcher, AegisCue cue)
    {
        if (launcher == null || !GameAccess.IsServer()) return;
        AegisHud.Cue(launcher, cue);
        if (NetHub.Live != null) NetHub.Live.Broadcast(new AegisEvent
        {
            Protocol = ProtocolVersion,
            LauncherId = launcher.persistentID.Id,
            Cue = (byte)cue,
            PodIndex = NoPod,
            CellIndex = NoPod,
            Ammo = 0,
            RangeM = 0,
        }, excludeLocalPlayer: true);
    }

    internal static void RaiseLaunch(Aircraft launcher, byte podIndex, byte cellIndex, byte ammo, float rangeM)
    {
        if (launcher == null || !GameAccess.IsServer()) return;
        ushort clampedRange = (ushort)Mathf.Clamp(Mathf.RoundToInt(rangeM), 0, ushort.MaxValue);
        AegisHud.Cue(launcher, AegisCue.Intercept, clampedRange);
        if (NetHub.Live != null) NetHub.Live.Broadcast(new AegisEvent
        {
            Protocol = ProtocolVersion,
            LauncherId = launcher.persistentID.Id,
            Cue = (byte)AegisCue.Intercept,
            PodIndex = podIndex,
            CellIndex = cellIndex,
            Ammo = ammo,
            RangeM = clampedRange,
        }, excludeLocalPlayer: true);
    }

    internal static void Receive(INetworkPlayer _, AegisEvent message)
    {
        if (!MissionProfile.AllowsModule("vanguard") || message.Protocol != ProtocolVersion || GameAccess.IsServer()) return;
        if (message.Cue < (byte)AegisCue.Intercept || message.Cue > (byte)AegisCue.Empty) return;
        if (!UnitRegistry.TryGetUnit(new PersistentID { Id = message.LauncherId }, out Unit unit)) return;
        if (message.Cue == (byte)AegisCue.Intercept && message.PodIndex != NoPod && unit is Aircraft aircraft)
        {
            try
            {
                AegisTrigger.MirrorLaunch(aircraft, message.PodIndex, message.CellIndex, message.Ammo);
            }
            catch (Exception e)
            {
                Plugin.Logger?.LogWarning("AEGIS pod sync failed: " + e.Message);
            }
        }
        AegisHud.Cue(unit, (AegisCue)message.Cue, message.RangeM);
    }
}

[NetworkMessage]
internal struct AlexEjection
{
    public byte Protocol, Pod, Cell;
    public uint Owner;
}

internal static class AlexNet
{
    internal const byte ProtocolVersion = 2;

    internal static void Write(NetworkWriter w, AlexEjection message)
    {
        w.WriteByte(message.Protocol);
        w.WritePackedUInt32(message.Owner);
        w.WriteByte(message.Pod);
        w.WriteByte(message.Cell);
    }

    internal static AlexEjection Read(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        return protocol != ProtocolVersion ? new AlexEjection { Protocol = protocol } : new AlexEjection
        {
            Protocol = protocol, Owner = r.ReadPackedUInt32(), Pod = r.ReadByte(), Cell = r.ReadByte(),
        };
    }

    internal static void Publish(Aircraft owner, byte pod, byte cell)
    {
        if (owner != null && GameAccess.IsServer() && NetHub.Live != null)
            NetHub.Live.Broadcast(new AlexEjection { Protocol = ProtocolVersion, Owner = owner.persistentID.Id, Pod = pod, Cell = cell }, excludeLocalPlayer: true);
    }

    internal static void Receive(INetworkPlayer _, AlexEjection message)
    {
        if (!MissionProfile.AllowsModule("vanguard") || message.Protocol != ProtocolVersion || GameAccess.IsServer()) return;
        if (UnitRegistry.TryGetUnit(new PersistentID { Id = message.Owner }, out Unit unit) && unit is Aircraft owner)
            AlexService.Mirror(owner, message.Pod, message.Cell);
    }
}

[NetworkMessage]
internal struct GlaiveState
{
    public byte Protocol;
    public uint MissileId, Shots, LasedId;
    public byte Phase, Spotted;
    public float Yaw, Pitch, Slide;
}

internal static class GlaiveNet
{
    internal const byte ProtocolVersion = 4;

    internal static void Write(NetworkWriter w, GlaiveState v)
    {
        w.WriteByte(v.Protocol);
        w.WritePackedUInt32(v.MissileId);
        w.WriteByte(v.Phase);
        w.WriteSingle(v.Yaw); w.WriteSingle(v.Pitch);
        w.WritePackedUInt32(v.Shots);
        w.WriteSingle(v.Slide);
        w.WriteByte(v.Spotted);
        w.WritePackedUInt32(v.LasedId);
    }

    internal static GlaiveState Read(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new GlaiveState { Protocol = protocol };
        return new GlaiveState
        {
            Protocol = protocol, MissileId = r.ReadPackedUInt32(), Phase = r.ReadByte(),
            Yaw = r.ReadSingle(), Pitch = r.ReadSingle(), Shots = r.ReadPackedUInt32(), Slide = r.ReadSingle(),
            Spotted = r.ReadByte(), LasedId = r.ReadPackedUInt32(),
        };
    }

    internal static void Receive(INetworkPlayer _, GlaiveState state)
    {
        if (!MissionProfile.AllowsModule("vanguard") || state.Protocol != ProtocolVersion || GameAccess.IsServer() ||
            state.Shots > GlaiveProfile.Rounds || !float.IsFinite(state.Yaw) || !float.IsFinite(state.Pitch) || !float.IsFinite(state.Slide)) return;
        if (!UnitRegistry.TryGetUnit(new PersistentID { Id = state.MissileId }, out Unit unit) ||
            !(unit is Missile missile) || missile.disabled || missile.definition == null) return;
        GlaiveDrone drone = GlaiveDrone.Attach(missile);
        if (drone != null) drone.Receive(state);
    }
}

[NetworkMessage]
internal struct KestrelState
{
    public byte Protocol;
    public uint MissileId, StationLeft, LasedId;
    public byte Phase, Spotted;
}

internal static class KestrelNet
{
    internal const byte ProtocolVersion = 1;

    internal static void Write(NetworkWriter w, KestrelState v)
    {
        w.WriteByte(v.Protocol);
        w.WritePackedUInt32(v.MissileId);
        w.WriteByte(v.Phase);
        w.WritePackedUInt32(v.StationLeft);
        w.WriteByte(v.Spotted);
        w.WritePackedUInt32(v.LasedId);
    }

    internal static KestrelState Read(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new KestrelState { Protocol = protocol };
        return new KestrelState
        {
            Protocol = protocol, MissileId = r.ReadPackedUInt32(), Phase = r.ReadByte(),
            StationLeft = r.ReadPackedUInt32(), Spotted = r.ReadByte(), LasedId = r.ReadPackedUInt32(),
        };
    }

    internal static void Receive(INetworkPlayer _, KestrelState state)
    {
        if (!MissionProfile.AllowsModule("vanguard") || state.Protocol != ProtocolVersion || GameAccess.IsServer()) return;
        if (!UnitRegistry.TryGetUnit(new PersistentID { Id = state.MissileId }, out Unit unit) ||
            !(unit is Missile missile) || missile.disabled || missile.definition == null) return;
        KestrelDrone drone = KestrelDrone.Attach(missile);
        if (drone != null) drone.Receive(state);
    }
}

[NetworkMessage]
internal struct SentinelState
{
    public byte Protocol;
    public uint MissileId, Shots, TargetId, Rounds, Range;
    public byte Phase, HoverLeft;
    public float Yaw, Pitch;
}

internal static class SentinelNet
{
    internal const byte ProtocolVersion = 1;

    internal static void Write(NetworkWriter w, SentinelState v)
    {
        w.WriteByte(v.Protocol);
        w.WritePackedUInt32(v.MissileId);
        w.WriteByte(v.Phase);
        w.WriteByte(v.HoverLeft);
        w.WriteSingle(v.Yaw); w.WriteSingle(v.Pitch);
        w.WritePackedUInt32(v.Shots);
        w.WritePackedUInt32(v.Rounds);
        w.WritePackedUInt32(v.TargetId);
        w.WritePackedUInt32(v.Range);
    }

    internal static SentinelState Read(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new SentinelState { Protocol = protocol };
        return new SentinelState
        {
            Protocol = protocol, MissileId = r.ReadPackedUInt32(), Phase = r.ReadByte(), HoverLeft = r.ReadByte(),
            Yaw = r.ReadSingle(), Pitch = r.ReadSingle(), Shots = r.ReadPackedUInt32(), Rounds = r.ReadPackedUInt32(),
            TargetId = r.ReadPackedUInt32(), Range = r.ReadPackedUInt32(),
        };
    }

    internal static void Receive(INetworkPlayer _, SentinelState state)
    {
        if (!MissionProfile.AllowsModule("vanguard") || state.Protocol != ProtocolVersion || GameAccess.IsServer() ||
            state.Phase > (byte)SentinelPhase.Drop || state.Rounds > SentinelProfile.Rounds ||
            !float.IsFinite(state.Yaw) || !float.IsFinite(state.Pitch)) return;
        if (!UnitRegistry.TryGetUnit(new PersistentID { Id = state.MissileId }, out Unit unit) ||
            !(unit is Missile missile) || missile.disabled || missile.definition == null) return;
        SentinelDrone drone = SentinelDrone.Attach(missile);
        if (drone != null) drone.Receive(state);
    }
}

[NetworkMessage]
internal struct MaldjEvent
{
    public byte Protocol, Kind;
    public uint Owner, Target;
    public Vector3 Position;
}

internal static class MaldjNet
{
    internal const byte ProtocolVersion = 1;
    internal const byte TargetLost = 0, Burst = 1;

    internal static void Write(NetworkWriter w, MaldjEvent v)
    {
        w.WriteByte(v.Protocol);
        w.WriteByte(v.Kind);
        w.WritePackedUInt32(v.Owner);
        w.WritePackedUInt32(v.Target);
        if (v.Kind == Burst) w.WriteVector3(v.Position);
    }

    internal static MaldjEvent Read(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new MaldjEvent { Protocol = protocol };
        var message = new MaldjEvent
        {
            Protocol = protocol, Kind = r.ReadByte(), Owner = r.ReadPackedUInt32(), Target = r.ReadPackedUInt32(),
        };
        if (message.Kind == Burst) message.Position = r.ReadVector3();
        return message;
    }

    internal static void Send(byte kind, Unit owner, Unit target, GlobalPosition here)
    {
        if (!GameAccess.IsServer()) return;
        var message = new MaldjEvent
        {
            Protocol = ProtocolVersion, Kind = kind, Position = here.AsVector3(),
            Owner = owner != null ? owner.persistentID.Id : 0u,
            Target = target != null ? target.persistentID.Id : 0u,
        };
        Show(message);
        if (NetHub.Live != null) NetHub.Live.Broadcast(message, excludeLocalPlayer: true);
    }

    internal static void Receive(INetworkPlayer _, MaldjEvent message)
    {
        if (!MissionProfile.AllowsModule("vanguard") || message.Protocol != ProtocolVersion || message.Kind > Burst || GameAccess.IsServer()) return;
        if (message.Kind == Burst && (!float.IsFinite(message.Position.x) || !float.IsFinite(message.Position.y) ||
            !float.IsFinite(message.Position.z))) return;
        Show(message);
    }

    private static void Show(MaldjEvent message)
    {
        if (message.Kind == Burst)
            MaldjPulse.Play(new GlobalPosition(message.Position.x, message.Position.y, message.Position.z));
        if (!GameManager.GetLocalAircraft(out Aircraft local) || local == null || local.disabled) return;
        bool affected = message.Kind == Burst && message.Target == local.persistentID.Id;
        if (affected)
            VisorEvents.EmpUntil = Mathf.Max(VisorEvents.EmpUntil, Time.time + MaldjShadow.BurstSeconds);
        if ((affected || message.Owner == local.persistentID.Id) && HudBus.Bound)
        {
            VanguardHudFeeds.DeclareChannel(MaldjHud.Channel, "SHADOW");
            HudBus.Notice(MaldjHud.Channel, affected ? HudTone.Warning : HudTone.Info,
                affected ? "EMP DISRUPTION" : message.Kind == Burst ? "SHADOW EMP BURST" : "SHADOW TARGET LOST",
                message.Kind == Burst && !affected ? "TARGET ELECTRONICS JAMMED" : null);
        }
    }
}

[NetworkMessage]
internal struct MaldxEvent
{
    public byte Protocol, Kind;
    public uint Bait, Launcher, Site;
    public int Count;
}

internal static class MaldxNet
{
    internal const byte ProtocolVersion = 2;
    internal const byte Airborne = 0, Exposed = 1, Down = 2, Chaffed = 3, Spoofed = 4;

    internal static void Write(NetworkWriter w, MaldxEvent v)
    {
        w.WriteByte(v.Protocol);
        w.WriteByte(v.Kind);
        w.WritePackedUInt32(v.Bait);
        w.WritePackedUInt32(v.Launcher);
        w.WritePackedUInt32(v.Site);
        w.WritePackedInt32(v.Count);
    }

    internal static MaldxEvent Read(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new MaldxEvent { Protocol = protocol };
        return new MaldxEvent
        {
            Protocol = protocol, Kind = r.ReadByte(), Bait = r.ReadPackedUInt32(),
            Launcher = r.ReadPackedUInt32(), Site = r.ReadPackedUInt32(), Count = r.ReadPackedInt32(),
        };
    }

    internal static void Send(byte kind, Missile bait, Unit launcher, uint site, int count)
    {
        if (!GameAccess.IsServer()) return;
        var e = new MaldxEvent
        {
            Protocol = ProtocolVersion, Kind = kind, Site = site, Count = count,
            Bait = bait != null ? bait.persistentID.Id : 0u,
            Launcher = launcher != null ? launcher.persistentID.Id : 0u,
        };
        MaldxHud.Show(e);
        if (NetHub.Live != null) NetHub.Live.Broadcast(e, excludeLocalPlayer: true);
    }

    internal static void Receive(INetworkPlayer _, MaldxEvent e)
    {
        if (!MissionProfile.AllowsModule("vanguard") || e.Protocol != ProtocolVersion || GameAccess.IsServer() || e.Kind > Spoofed) return;
        MaldxHud.Show(e);
    }
}

[NetworkMessage]
internal struct OrcaNotice
{
    public byte Protocol, Call;
    public uint OwnerId, SubjectId;
    public float Km;
}

internal static class OrcaNet
{
    internal const byte ProtocolVersion = 1;
    private const string Channel = "vg.orca";

    internal static void Write(NetworkWriter w, OrcaNotice v)
    {
        w.WriteByte(v.Protocol);
        w.WriteByte(v.Call);
        w.WritePackedUInt32(v.OwnerId);
        w.WritePackedUInt32(v.SubjectId);
        w.WriteSingle(v.Km);
    }

    internal static OrcaNotice Read(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new OrcaNotice { Protocol = protocol };
        return new OrcaNotice
        {
            Protocol = protocol, Call = r.ReadByte(), OwnerId = r.ReadPackedUInt32(),
            SubjectId = r.ReadPackedUInt32(), Km = r.ReadSingle(),
        };
    }

    internal static void Report(Unit launcher, OrcaCall call, Unit subject, float km)
    {
        if (!GameAccess.IsServer() || !(launcher is Aircraft pilot) || pilot.Player == null) return;
        var notice = new OrcaNotice
        {
            Protocol = ProtocolVersion, Call = (byte)call, OwnerId = launcher.persistentID.Id,
            SubjectId = subject != null ? subject.persistentID.Id : 0u, Km = km,
        };
        Show(notice);
        if (NetHub.Live != null) NetHub.Live.Broadcast(notice, excludeLocalPlayer: true);
    }

    internal static void Receive(INetworkPlayer _, OrcaNotice notice)
    {
        if (!MissionProfile.AllowsModule("vanguard") || notice.Protocol != ProtocolVersion ||
            notice.Call > (byte)OrcaCall.Expired || !float.IsFinite(notice.Km) || GameAccess.IsServer()) return;
        Show(notice);
    }

    private static void Show(OrcaNotice notice)
    {
        if (!GameManager.GetLocalAircraft(out Aircraft me) || me == null || me.persistentID.Id != notice.OwnerId) return;
        if (!HudBus.Bound) return;
        VanguardHudFeeds.DeclareChannel(Channel, "ORCA");
        var call = (OrcaCall)notice.Call;
        string detail = notice.SubjectId != 0 && UnitRegistry.TryGetUnit(new PersistentID { Id = notice.SubjectId }, out Unit unit) && unit != null
            ? unit.unitName : null;
        if (call == OrcaCall.Set) detail = "HOSTILE HULL WAKES IT";
        HudTone tone = call == OrcaCall.Awake ? HudTone.Caution : HudTone.Info;
        HudBus.Notice(Channel, tone, OrcaSleeper.Line(call, notice.Km), detail);
    }
}
