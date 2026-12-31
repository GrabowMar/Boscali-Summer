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

/// <summary>
/// Tells clients what the host's Aegis missile defence pod did (launch, hit, no threat, empty): only the launching pilot
/// gets the HUD cue, and the fired cell empties on every client's pod.
/// </summary>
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

    internal static void Receive(INetworkPlayer sender, AegisEvent message)
    {
        if (!MissionProfile.AllowsModule("vanguard") || message.Protocol != ProtocolVersion || GameAccess.IsServer() ||
            !NetHub.IsCurrentServerPeer(sender)) return;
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

    internal static void Receive(INetworkPlayer sender, AlexEjection message)
    {
        if (!MissionProfile.AllowsModule("vanguard") || message.Protocol != ProtocolVersion || GameAccess.IsServer() ||
            !NetHub.IsCurrentServerPeer(sender)) return;
        if (UnitRegistry.TryGetUnit(new PersistentID { Id = message.Owner }, out Unit unit) && unit is Aircraft owner)
            AlexService.Mirror(owner, message.Pod, message.Cell);
    }
}

[NetworkMessage]
internal struct KestrelState
{
    public byte Protocol;
    public uint MissileId, StationLeft, LasedId;
    public byte Phase, Spotted, WaspAmmo, Flags;
}

internal static class KestrelNet
{
    internal const byte ProtocolVersion = 2;

    internal static void Write(NetworkWriter w, KestrelState v)
    {
        w.WriteByte(v.Protocol);
        w.WritePackedUInt32(v.MissileId);
        w.WriteByte(v.Phase);
        w.WritePackedUInt32(v.StationLeft);
        w.WriteByte(v.Spotted);
        w.WritePackedUInt32(v.LasedId);
        w.WriteByte(v.WaspAmmo);
        w.WriteByte(v.Flags);
    }

    internal static KestrelState Read(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new KestrelState { Protocol = protocol };
        return new KestrelState
        {
            Protocol = protocol, MissileId = r.ReadPackedUInt32(), Phase = r.ReadByte(),
            StationLeft = r.ReadPackedUInt32(), Spotted = r.ReadByte(), LasedId = r.ReadPackedUInt32(),
            WaspAmmo = r.ReadByte(), Flags = r.ReadByte(),
        };
    }

    internal static void Receive(INetworkPlayer sender, KestrelState state)
    {
        if (!MissionProfile.AllowsModule("vanguard") || state.Protocol != ProtocolVersion || GameAccess.IsServer() ||
            !NetHub.IsCurrentServerPeer(sender)) return;
        if (!UnitRegistry.TryGetUnit(new PersistentID { Id = state.MissileId }, out Unit unit) ||
            !(unit is Missile missile) || missile.disabled || missile.definition == null) return;
        KestrelDrone drone = KestrelDrone.Attach(missile);
        if (drone != null) drone.Receive(state);
    }
}

// Legacy MaldjEvent / MaldjNet retired in Vanguard 2.0 (VG_MaldJ replaced by CBU-94 Blackout / BlackoutNet v1).
// Retained as a minimal compiling stub until Phase 3 removes its AircraftModule registration.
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
        _ = kind; _ = owner; _ = target; _ = here;
    }

    internal static void Receive(INetworkPlayer sender, MaldjEvent message)
    {
        _ = sender;
        _ = message;
    }
}

[NetworkMessage]
internal struct MaldxEvent
{
    public byte Protocol, Kind;
    public uint Bait, Launcher, Site;
    public int Count;
    public byte Mode, ChaffLeft, ChutesLeft;
}

/// <summary>
/// Sends ADM-160X Bait decoy news from the host to clients: launch, loss, chute and jammer mode for the launching pilot,
/// lured missiles also for their target, exposed radars for the whole side.
/// </summary>
internal static class MaldxNet
{
    internal const byte ProtocolVersion = 3;
    internal const byte Airborne = 0, Exposed = 1, Down = 2, Chaffed = 3, Spoofed = 4, ChuteDropped = 5, ModeChanged = 6;
    private const string Channel = "vg.maldx";

    internal static void Write(NetworkWriter w, MaldxEvent v)
    {
        w.WriteByte(v.Protocol);
        w.WriteByte(v.Kind);
        w.WritePackedUInt32(v.Bait);
        w.WritePackedUInt32(v.Launcher);
        w.WritePackedUInt32(v.Site);
        w.WritePackedInt32(v.Count);
        w.WriteByte(v.Mode);
        w.WriteByte(v.ChaffLeft);
        w.WriteByte(v.ChutesLeft);
    }

    internal static MaldxEvent Read(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new MaldxEvent { Protocol = protocol };
        return new MaldxEvent
        {
            Protocol = protocol, Kind = r.ReadByte(), Bait = r.ReadPackedUInt32(),
            Launcher = r.ReadPackedUInt32(), Site = r.ReadPackedUInt32(), Count = r.ReadPackedInt32(),
            Mode = r.ReadByte(), ChaffLeft = r.ReadByte(), ChutesLeft = r.ReadByte(),
        };
    }

    internal static void Send(byte kind, Missile bait, Unit launcher, uint site, int count, byte mode = 0, byte chaffLeft = 0, byte chutesLeft = 0)
    {
        if (!GameAccess.IsServer()) return;
        var e = new MaldxEvent
        {
            Protocol = ProtocolVersion, Kind = kind, Site = site, Count = count,
            Bait = bait != null ? bait.persistentID.Id : 0u,
            Launcher = launcher != null ? launcher.persistentID.Id : 0u,
            Mode = mode, ChaffLeft = chaffLeft, ChutesLeft = chutesLeft,
        };
        Display(e);
        if (NetHub.Live != null) NetHub.Live.Broadcast(e, excludeLocalPlayer: true);
    }

    internal static void Receive(INetworkPlayer sender, MaldxEvent e)
    {
        if (!MissionProfile.AllowsModule("vanguard") || e.Protocol != ProtocolVersion || GameAccess.IsServer() ||
            !NetHub.IsCurrentServerPeer(sender) || e.Kind > ModeChanged) return;
        byte clampedMode = (byte)Mathf.Clamp((int)e.Mode, 0, (int)BaitDrfmMode.Heavy);
        MaldxService.MirrorClientMode(e.Bait, (BaitDrfmMode)clampedMode, e.Kind == Down);
        Display(e);
    }

    private static void Display(MaldxEvent e)
    {
        if (e.Kind <= Spoofed)
        {
            MaldxHud.Show(e);
            return;
        }
        if (!HudBus.Bound || !GameManager.GetLocalAircraft(out Aircraft me) || me == null || me.disabled) return;
        if (e.Launcher == 0u || me.persistentID.Id != e.Launcher) return;
        VanguardHudFeeds.DeclareChannel(Channel, "MALD-X");
        if (e.Kind == ChuteDropped)
            HudBus.Notice(Channel, HudTone.Info, "BAIT CHUTE DEPLOYED", e.ChutesLeft + " DECOYS LEFT");
        else if (e.Kind == ModeChanged)
            HudBus.Notice(Channel, HudTone.Info, "DRFM " + BaitRules.ModeLabel((BaitDrfmMode)Mathf.Clamp((int)e.Mode, 0, (int)BaitDrfmMode.Heavy)), e.Count + "% CAP");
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

    internal static void Receive(INetworkPlayer sender, OrcaNotice notice)
    {
        if (!MissionProfile.AllowsModule("vanguard") || notice.Protocol != ProtocolVersion ||
            notice.Call > (byte)OrcaCall.Expired || !float.IsFinite(notice.Km) || GameAccess.IsServer() ||
            !NetHub.IsCurrentServerPeer(sender)) return;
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
