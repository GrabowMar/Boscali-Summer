using System;
using System.Collections.Generic;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Core.Net;
using BoscaliSummer.Core.Util;
using BoscaliSummer.Features.Wing.Domain;

namespace BoscaliSummer.Features.Wing.Runtime;

public struct WcToClient
{
    public byte[] Payload;
    public int Count;
}

public struct WcToHost
{
    public byte[] Payload;
    public int Count;
}

internal enum MessageKind : byte { None, Hello, HelloReply, Command, Ack, Snapshot, Event }

internal static class WireCodec
{
    public static void Header(ByteWriter w, MessageKind kind)
    {
        w.U8((byte)kind);
        w.U8(Protocol.Version);
    }

    public static ByteReader Open(byte[] b, int offset, int count, out MessageKind kind)
    {
        var r = new ByteReader(b, offset, count);
        byte k = r.U8();
        byte version = r.U8();
        kind = !r.Failed && version == Protocol.Version && k >= (byte)MessageKind.Hello && k <= (byte)MessageKind.Event
            ? (MessageKind)k : MessageKind.None;
        return r;
    }

    internal static bool Done(ByteReader r) => !r.Failed && r.Remaining == 0;
}

internal struct WcHello
{
    public string ModVersion;
    public byte PerPlayer, Total;

    public void Encode(ByteWriter w)
    {
        WireCodec.Header(w, MessageKind.Hello);
        w.String(ModVersion);
        w.U8(PerPlayer);
        w.U8(Total);
    }

    public static bool TryDecode(ByteReader r, out WcHello m)
    {
        m = new WcHello { ModVersion = r.String(), PerPlayer = r.U8(), Total = r.U8() };
        return WireCodec.Done(r);
    }
}

internal struct WcHelloReply
{
    public string ModVersion;

    public void Encode(ByteWriter w)
    {
        WireCodec.Header(w, MessageKind.HelloReply);
        w.String(ModVersion);
    }

    public static bool TryDecode(ByteReader r, out WcHelloReply m)
    {
        m = new WcHelloReply { ModVersion = r.String() };
        return WireCodec.Done(r);
    }
}

internal struct WcSnapshot
{
    public const int MaxMembers = 8;

    public uint Tick, Owner;
    public int Count;
    public SnapshotMember[] Members;

    public void Encode(ByteWriter w)
    {
        WireCodec.Header(w, MessageKind.Snapshot);
        w.U32(Tick);
        w.U32(Owner);
        int n = Math.Min(Count, Math.Min(Members?.Length ?? 0, MaxMembers));
        w.U8((byte)n);
        for (int i = 0; i < n; i++)
        {
            SnapshotMember s = Members[i];
            w.U32(s.Id);
            w.U8(s.Slot);
            w.U8(s.Behaviour);
            w.U8(s.Duty);
            w.U8(s.Fuel);
            w.U8(s.Ammo);
            w.U8(s.Flags);
            w.U8(s.Element);
            w.U8(s.Err10);
            w.U8((byte)s.Closure);
            w.U8(s.Phase);
        }
    }

    public static bool TryDecode(ByteReader r, out WcSnapshot m)
    {
        m = default;
        m.Tick = r.U32();
        m.Owner = r.U32();
        int n = r.U8();
        if (r.Failed || n > MaxMembers) return false;
        m.Count = n;
        m.Members = new SnapshotMember[n];
        for (int i = 0; i < n; i++)
            m.Members[i] = new SnapshotMember
            {
                Id = r.U32(), Slot = r.U8(), Behaviour = r.U8(), Duty = r.U8(), Fuel = r.U8(), Ammo = r.U8(), Flags = r.U8(),
                Element = r.U8(), Err10 = r.U8(), Closure = (sbyte)r.U8(), Phase = r.U8(),
            };
        return WireCodec.Done(r);
    }
}

internal static class SnapshotBuilder
{
    public static byte Fraction(float f) => f >= 1f ? (byte)255 : f > 0f ? (byte)(f * 255f + 0.5f) : (byte)0;

    public static SnapshotMember Member(uint id, int slot, byte behaviour, MemberDuty duty, float fuel, float ammo,
        bool fallingBehind, bool bingo, bool joker, bool winchester, int element = 0, bool damaged = false,
        byte err10 = 0, sbyte closure = 0, byte phase = 2)
    {
        SnapshotFlags flags = (fallingBehind ? SnapshotFlags.FallingBehind : 0) | (bingo ? SnapshotFlags.Bingo : 0)
            | (joker ? SnapshotFlags.Joker : 0) | (winchester ? SnapshotFlags.Winchester : 0) | (damaged ? SnapshotFlags.Damaged : 0);
        return new SnapshotMember
        {
            Id = id, Slot = (byte)Math.Max(0, Math.Min(255, slot)), Behaviour = behaviour, Duty = (byte)duty,
            Fuel = Fraction(fuel), Ammo = Fraction(ammo), Flags = (byte)flags, Element = (byte)element,
            Err10 = err10, Closure = closure, Phase = phase,
        };
    }
}

internal sealed class WingMirror
{
    public static float StaleSeconds = 3f;

    public readonly uint Owner;
    private readonly SnapshotMember[] members = new SnapshotMember[WcSnapshot.MaxMembers];
    private uint tick;
    private bool any;
    private float at;

    public WingMirror(uint owner) => Owner = owner;

    public int Count { get; private set; }
    public SnapshotMember this[int i] => members[i];

    public bool Apply(in WcSnapshot s, float now)
    {
        // Packets may arrive out of order across a uint wrap. Only advance on a positive serial delta.
        if (s.Owner != Owner || s.Members == null || (uint)s.Count > WcSnapshot.MaxMembers ||
            s.Count > s.Members.Length || (any && unchecked((int)(s.Tick - tick)) <= 0)) return false;
        tick = s.Tick;
        any = true;
        at = now;
        Count = s.Count;
        for (int i = 0; i < Count; i++) members[i] = s.Members[i];
        return true;
    }

    public bool Stale(float now) => !any || now - at > StaleSeconds;
}

internal struct WingGreeting
{
    internal float SentAt { get; private set; }
    private bool retried;

    internal WingGreeting(float now) { SentAt = now; retried = false; }

    // Mirage's reliable delivery can still precede registration of the joining client's handlers.
    internal bool TryRetry(float now, bool ready)
    {
        if (retried || !ready || now - SentAt < 2f) return false;
        retried = true;
        SentAt = now;
        return true;
    }
}

/// <summary>
/// Greets joined players to learn who has the mod and streams the host's wingmen (fuel, ammo, duty) to those on its side,
/// so clients can see the wing table.
/// </summary>
internal static class WingNet
{
    public static float HelloSeconds = 1f, SilentSeconds = 10f, SnapshotSeconds = 0.5f;
    public const uint HostWing = 1u;

    public static int Greeted { get; private set; }
    public static int Replies { get; private set; }
    public static int In { get; private set; }
    public static int Out { get; private set; }
    public static int DecodeFailures { get; private set; }
    public static bool HostGreeted { get; private set; }
    public static bool Disabled { get; private set; }
    public static int SnapshotsIn { get; private set; }
    public static WingMirror Mirror { get; private set; }

    public static bool ClientOnly
    {
        get
        {
            NetworkManagerNuclearOption nm = GameAccess.NetworkManagerOrNull;
            return nm != null && nm.Client != null && nm.Client.Active && !(nm.Server != null && nm.Server.Active);
        }
    }

    private static bool hooked, wasAllowed;
    private static NetHub hub;
    private static NetworkServer hookedServer;
    private static float helloClock, snapshotClock;
    private static uint snapshotTick;
    private static readonly SnapshotMember[] snapshotMembers = new SnapshotMember[WcSnapshot.MaxMembers];
    private static readonly byte[] buffer = new byte[Protocol.MaxMessage];
    private static readonly byte[] emptyBuffer = new byte[Protocol.MaxMessage];
    private static readonly Dictionary<INetworkPlayer, WingGreeting> hellos = new Dictionary<INetworkPlayer, WingGreeting>();
    private static readonly HashSet<INetworkPlayer> answered = new HashSet<INetworkPlayer>();
    private static readonly HashSet<INetworkPlayer> silent = new HashSet<INetworkPlayer>();
    private static readonly SenderThrottle clientThrottle = new SenderThrottle(64);

    private static string Version => WingLog.FullVersion;

    public static void Init(ModuleContext ctx)
    {
        Release();
        Disabled = false;
        int toClient = MessagePacker.GetId<WcToClient>(), toHost = MessagePacker.GetId<WcToHost>();
        if (toClient == toHost || Taken(toClient, typeof(WcToClient)) || Taken(toHost, typeof(WcToHost)))
        {
            Disabled = true;
            WingLog.Logger?.LogError($"[Net] message id collision ({toClient}, {toHost}); Wing Command networking is off");
            return;
        }
        try
        {
            ctx.AddNetMessage<WcToClient>(
                (w, m) => w.WriteBytesAndSize(m.Payload, 0, m.Count),
                r => Payload<WcToClient>(r.ReadBytesAndSize(Protocol.MaxMessage), (b, n) => new WcToClient { Payload = b, Count = n }),
                onClient: FromHost);
            ctx.AddNetMessage<WcToHost>(
                (w, m) => w.WriteBytesAndSize(m.Payload, 0, m.Count),
                r => Payload<WcToHost>(r.ReadBytesAndSize(Protocol.MaxMessage), (b, n) => new WcToHost { Payload = b, Count = n }),
                onServer: FromClient);
        }
        catch (ArgumentException e)
        {
            Disabled = true;
            WingLog.Logger?.LogError($"[Net] {e.Message}; Wing Command networking is off");
            return;
        }

        hub = ctx.Net;
        if (hub != null) hub.ClientAuthenticated += OnClientAuthenticated;
        NetHub.ServerStateChanged += OnServerState;
        NetHub.ClientStateChanged += OnClientState;
        hooked = true;
        ctx.OnTeardown(Release);

        NetworkManagerNuclearOption nm = GameAccess.NetworkManagerOrNull;
        if (nm != null && nm.Server != null && nm.Server.Active) OnServerState(true);
        if (nm != null && nm.Client != null && nm.Client.Active) OnClientState(true);
    }

    private static T Payload<T>(byte[] bytes, Func<byte[], int, T> make) => make(bytes ?? Array.Empty<byte>(), bytes?.Length ?? 0);

    private static bool Taken(int id, Type ours) =>
        MessagePacker.MessageTypes.TryGetValue(id, out Type other) && other != ours;

    public static void Tick(float dt)
    {
        bool allowed = !Disabled && MissionProfile.AllowsModule("wing");
        if (!allowed)
        {
            if (wasAllowed)
            {
                wasAllowed = false;
                ClearPlayers();
                ResetClient();
                helloClock = snapshotClock = 0f;
            }
            return;
        }
        wasAllowed = true;
        NetworkManagerNuclearOption nm = GameAccess.NetworkManagerOrNull;
        if (nm == null || nm.Server == null || !nm.Server.Active) return;
        if ((snapshotClock += dt) >= SnapshotSeconds)
        {
            snapshotClock = 0f;
            clientThrottle.Prune(Time.unscaledTime);
            SendSnapshots();
        }
        if ((helloClock += dt) < HelloSeconds) return;
        helloClock = 0f;
        Greet(nm.Server, Time.unscaledTime);
    }

    internal static void Release()
    {
        if (hooked)
        {
            NetHub.ServerStateChanged -= OnServerState;
            NetHub.ClientStateChanged -= OnClientState;
            if (hub != null) hub.ClientAuthenticated -= OnClientAuthenticated;
        }
        UnhookServer();
        hooked = false;
        wasAllowed = false;
        hub = null;
        ClearPlayers();
        ResetClient();
        helloClock = snapshotClock = 0f;
    }

    public static void Fail(Exception e)
    {
        Disabled = true;
        WingLog.Logger?.LogError($"[Net] Wing Command networking failed and is off until restart: {e}");
    }

    private static void Forget(INetworkPlayer p)
    {
        if (p == null) return;
        hellos.Remove(p);
        answered.Remove(p);
        silent.Remove(p);
        clientThrottle.Remove(NetChannels.PeerKey(p));
        if (p.TryGetPlayer<Player>(out Player pl) && pl != null)
        {
            ulong id = PlayerIdentity.Of(pl);
            if (id != PlayerIdentity.None) clientThrottle.Remove(id);
        }
    }
    private static void ClearPlayers() { hellos.Clear(); answered.Clear(); silent.Clear(); clientThrottle.Clear(); }

    private static void UnhookServer()
    {
        if (hookedServer == null) return;
        try { hookedServer.Disconnected?.RemoveListener(Forget); }
        catch (Exception e) { ModLog.WarnOnce("WingNet.DisconnectUnhook", e); }
        hookedServer = null;
    }

    private static void OnServerState(bool active)
    {
        ClearPlayers();
        UnhookServer();
        if (!active) return;
        NetworkManagerNuclearOption nm = GameAccess.NetworkManagerOrNull;
        if (nm != null && nm.Server != null)
        {
            hookedServer = nm.Server;
            hookedServer.Disconnected.AddListener(Forget);
        }
        WingLog.Logger?.LogInfo("[Net] host handlers registered");
    }

    internal static void ResetClient()
    {
        HostGreeted = false;
        Mirror = null;
    }

    private static void OnClientState(bool active)
    {
        ResetClient();
        if (active) WingLog.Logger?.LogInfo("[Net] client handlers registered");
    }

    private static void OnClientAuthenticated(INetworkPlayer player)
    {
        if (Disabled || !MissionProfile.AllowsModule("wing") || !GameAccess.IsServer() || player == null || !player.IsAuthenticated) return;
        GreetPlayer(player, Time.unscaledTime);
    }

    private static void Greet(NetworkServer server, float now)
    {
        foreach (INetworkPlayer p in server.AuthenticatedPlayers)
            GreetPlayer(p, now);
    }

    private static void GreetPlayer(INetworkPlayer p, float now)
    {
        if (p == null || !p.IsConnected || !p.IsAuthenticated || answered.Contains(p)) return;
        if (!hellos.TryGetValue(p, out WingGreeting greeting))
        {
            if (hellos.Count >= 128) ClearPlayers();
            greeting = new WingGreeting(now);
        }
        else if (!greeting.TryRetry(now, p.SceneIsReady && p.HasCharacter))
        {
            if (now - greeting.SentAt > SilentSeconds && silent.Add(p))
                WingLog.Logger?.LogWarning($"[Net] a player did not answer the hello in {SilentSeconds:0} s: Wing Command is missing there");
            return;
        }
        hellos[p] = greeting;
        var w = new ByteWriter(buffer);
        new WcHello { ModVersion = Version, PerPlayer = 8, Total = 16 }.Encode(w);
        p.Send(new WcToClient { Payload = buffer, Count = w.Length }, Channel.Reliable);
        Greeted++; Out++;
    }

    private static ulong SenderKey(INetworkPlayer player) =>
        player.TryGetPlayer<Player>(out Player p) && p != null
            ? NetChannels.SenderKey(player, p)
            : NetChannels.PeerKey(player);

    private static void FromClient(INetworkPlayer player, WcToHost m)
    {
        if (Disabled || !MissionProfile.AllowsModule("wing") || !GameAccess.IsServer() ||
            player == null || !player.IsConnected || !player.IsAuthenticated || !hellos.ContainsKey(player)) return;
        if (!clientThrottle.Allow(SenderKey(player), Time.unscaledTime, 0.25f)) return;
        In++;
        if (m.Payload == null || m.Count < 2 || m.Count > Protocol.MaxMessage || m.Count > m.Payload.Length)
        {
            DecodeFailures++;
            return;
        }
        ByteReader r = WireCodec.Open(m.Payload, 0, m.Count, out MessageKind kind);
        if (kind == MessageKind.HelloReply && WcHelloReply.TryDecode(r, out WcHelloReply reply))
        {
            if (answered.Add(player))
            {
                Replies++;
                WingLog.Logger?.LogInfo($"[Net] a player answered with Wing Command {reply.ModVersion}{(player.IsHost ? " (the host's own client)" : "")}");
            }
            return;
        }
        DecodeFailures++;
    }

    private static void SendSnapshots()
    {
        WingService wing = WingService.Instance;
        if (wing == null || answered.Count == 0) return;
        // The host's wingmen are for the host's side: another side gets an empty table, which also clears an old one.
        GameManager.GetLocalHQ(out FactionHQ side);
        uint tick = ++snapshotTick;
        int length = -1, emptyLength = -1;
        foreach (INetworkPlayer p in answered)
        {
            if (p == null || !p.IsConnected || !p.IsAuthenticated || p.IsHost) continue;
            bool own = side != null && p.TryGetPlayer<Player>(out Player pilot) && pilot != null && pilot.HQ == side;
            if (own && length < 0)
            {
                int n = wing.FillSnapshot(snapshotMembers);
                var w = new ByteWriter(buffer);
                new WcSnapshot { Tick = tick, Owner = HostWing, Count = n, Members = snapshotMembers }.Encode(w);
                length = w.Length;
            }
            if (!own && emptyLength < 0)
            {
                var w = new ByteWriter(emptyBuffer);
                new WcSnapshot { Tick = tick, Owner = HostWing, Count = 0, Members = snapshotMembers }.Encode(w);
                emptyLength = w.Length;
            }
            p.Send(new WcToClient { Payload = own ? buffer : emptyBuffer, Count = own ? length : emptyLength }, Channel.Unreliable);
            Out++;
        }
    }

    internal static bool ApplyHostSnapshot(in WcSnapshot snapshot, float now)
    {
        if (snapshot.Owner != HostWing) return false;
        // The current host only streams to peers that replied. Resume after a local handler reset.
        WingMirror mirror = Mirror ?? new WingMirror(HostWing);
        if (!mirror.Apply(snapshot, now)) return false;
        Mirror = mirror;
        HostGreeted = true;
        SnapshotsIn++;
        return true;
    }

    private static void FromHost(INetworkPlayer player, WcToClient m)
    {
        if (Disabled || !MissionProfile.AllowsModule("wing") || !NetHub.IsCurrentServerPeer(player)) return;
        In++;
        if (m.Payload == null || m.Count < 2 || m.Count > Protocol.MaxMessage || m.Count > m.Payload.Length)
        {
            DecodeFailures++;
            return;
        }
        ByteReader r = WireCodec.Open(m.Payload, 0, m.Count, out MessageKind kind);
        if (kind == MessageKind.Snapshot)
        {
            if (!ClientOnly || !WcSnapshot.TryDecode(r, out WcSnapshot snapshot)) { DecodeFailures++; return; }
            ApplyHostSnapshot(snapshot, Time.unscaledTime);
            return;
        }
        if (kind != MessageKind.Hello || !WcHello.TryDecode(r, out WcHello hello)) { DecodeFailures++; return; }
        HostGreeted = true;
        var w = new ByteWriter(buffer);
        new WcHelloReply { ModVersion = Version }.Encode(w);
        player.Send(new WcToHost { Payload = buffer, Count = w.Length }, Channel.Reliable);
        Out++;
        WingLog.Logger?.LogInfo($"[Net] greeted by a host with Wing Command {hello.ModVersion}");
    }
}
