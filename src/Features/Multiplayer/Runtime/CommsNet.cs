using System;
using System.Collections.Generic;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using BoscaliSummer.Features.Multiplayer.Domain;

namespace BoscaliSummer.Features.Multiplayer.Runtime;

[NetworkMessage]
internal struct CommsUpMessage
{
    public byte Protocol;
    public byte Op;
    public byte Channel;
    public byte Kind;
    public byte Style;
    public byte Size;
    public uint Target;
    public int[] Points;
    public string Text;
    public string[] Items;
}

[NetworkMessage]
internal struct CommsDownMessage
{
    public byte Protocol;
    public byte Event;
    public uint Id;
    public ulong Author;
    public string AuthorName;
    public int Faction;
    public byte Channel;
    public byte Kind;
    public byte Style;
    public byte Size;
    public byte Flags;
    public float Ttl;
    public int[] Points;
    public string Text;
    public string[] Items;
    public int[] Values;
    public ulong[] Players;
    public uint[] Ids;
}

/// <summary>
/// Carries team comms between host and players: takes requests under the sender's real identity and sends each result to
/// the side, player or everyone it is meant for.
/// </summary>
internal sealed class CommsNet
{
    internal const byte ProtocolVersion = CommsWire.ProtocolVersion;
    private const int MaxRoster = 64;
    private const float SyncThrottleSeconds = 2f;
    private const float InvalidThrottleSeconds = 2f;

    private readonly NetHub net;
    private readonly Dictionary<ulong, INetworkPlayer> roster = new Dictionary<ulong, INetworkPlayer>();
    private readonly Dictionary<INetworkPlayer, ulong> peerIds = new Dictionary<INetworkPlayer, ulong>();
    private readonly List<ulong> dropped = new List<ulong>();
    private readonly SenderThrottle syncThrottle = new SenderThrottle(MaxRoster);
    private readonly SenderThrottle invalidThrottle = new SenderThrottle(MaxRoster);
    private float nextPrune;
    private CommsService service;

    public CommsNet(NetHub netHub) => net = netHub;

    public void Configure(CommsService owner) => service = owner;

    public bool ClientActive
    {
        get
        {
            try
            {
                NetworkClient client = ClientOf(GameAccess.NetworkManagerOrNull);
                return client != null && client.Active && client.IsConnected && client.Player != null && client.Player.IsAuthenticated;
            }
            catch (Exception ex) { ModLog.WarnOnce("CommsNet.ClientActive", ex); return false; }
        }
    }

    public void ClearRoster()
    {
        roster.Clear();
        peerIds.Clear();
        syncThrottle.Clear();
        invalidThrottle.Clear();
    }

    public void ResetScene() => ClearRoster();

    internal void OnPeerAuthenticated(INetworkPlayer player)
    {
        if (!GameAccess.IsServer() || player == null || !player.IsAuthenticated || !player.IsConnected ||
            !player.TryGetPlayer<Player>(out Player p) || p == null)
            return;
        ulong id = PlayerIdentity.Of(p);
        TrackPeer(id, player);
    }

    internal void OnPeerDisconnected(INetworkPlayer player)
    {
        if (player == null) return;
        if (peerIds.TryGetValue(player, out ulong id))
        {
            peerIds.Remove(player);
            if (roster.TryGetValue(id, out INetworkPlayer current) && ReferenceEquals(current, player))
                roster.Remove(id);
            syncThrottle.Remove(id);
            invalidThrottle.Remove(id);
        }
        if (player.TryGetPlayer<Player>(out Player p) && p != null)
        {
            ulong fallbackId = PlayerIdentity.Of(p);
            if (roster.TryGetValue(fallbackId, out INetworkPlayer current) && ReferenceEquals(current, player))
                roster.Remove(fallbackId);
            syncThrottle.Remove(fallbackId);
            invalidThrottle.Remove(fallbackId);
        }
    }

    private void TrackPeer(ulong id, INetworkPlayer player)
    {
        if (roster.TryGetValue(id, out INetworkPlayer previous) && previous != null && !ReferenceEquals(previous, player))
            peerIds.Remove(previous);
        if (!roster.ContainsKey(id) && roster.Count >= MaxRoster) return;
        roster[id] = player;
        peerIds[player] = id;
    }

    private void EvictId(ulong id)
    {
        if (roster.TryGetValue(id, out INetworkPlayer peer))
        {
            roster.Remove(id);
            if (peer != null) peerIds.Remove(peer);
        }
        syncThrottle.Remove(id);
        invalidThrottle.Remove(id);
    }

    private static NetworkClient ClientOf(NetworkManagerNuclearOption network) => network != null ? network.Client : null;

    public bool SendUp(CommsIntent intent)
    {
        NetworkClient client;
        try { client = ClientOf(GameAccess.NetworkManagerOrNull); }
        catch (Exception ex) { ModLog.WarnOnce("CommsNet.SendUpClient", ex); return false; }
        if (net == null || client == null || !client.Active || !client.IsConnected || client.Player == null || !client.Player.IsAuthenticated)
            return false;
        net.SendToServer(new CommsUpMessage
        {
            Protocol = ProtocolVersion,
            Op = (byte)intent.Op,
            Channel = (byte)intent.Channel,
            Kind = intent.Kind,
            Style = intent.Style,
            Size = intent.Size,
            Target = intent.Target,
            Points = intent.Points,
            Text = intent.Text,
            Items = intent.Items,
        });
        return true;
    }

    public void Route(CommsOutbound outbound)
    {
        if (net == null || !GameAccess.IsServer() || roster.Count == 0) return;
        float now = UnityEngine.Time.unscaledTime;
        if (now >= nextPrune)
        {
            nextPrune = now + 2f;
            syncThrottle.Prune(now);
            invalidThrottle.Prune(now);
        }
        CommsDownMessage message = ToMessage(outbound.Envelope);
        dropped.Clear();
        foreach (KeyValuePair<ulong, INetworkPlayer> pair in roster)
        {
            INetworkPlayer peer = pair.Value;
            if (peer == null || !peer.IsAuthenticated || !peer.IsConnected)
            {
                dropped.Add(pair.Key);
                continue;
            }
            if (outbound.Route != CommsRoute.All)
            {
                if (!peer.TryGetPlayer<Player>(out Player player) || player == null) continue;
                if (!outbound.Reaches(PlayerIdentity.Of(player), CommsIdentity.Faction(player))) continue;
            }
            try
            {
                net.SendTo(peer, message);
            }
            catch (Exception ex)
            {
                ModLog.WarnOnce("CommsNet.SendTo", ex);
                dropped.Add(pair.Key);
            }
        }
        for (int i = 0; i < dropped.Count; i++) EvictId(dropped[i]);
    }

    internal void ReceiveUp(INetworkPlayer sender, CommsUpMessage message)
    {
        if (!GameAccess.IsServer() || message.Protocol != ProtocolVersion || sender == null ||
            !sender.IsAuthenticated || !sender.IsConnected || !sender.TryGetPlayer<Player>(out Player player) || player == null)
            return;

        ulong id = PlayerIdentity.Of(player);
        float now = UnityEngine.Time.unscaledTime;
        if (now >= nextPrune)
        {
            nextPrune = now + 2f;
            syncThrottle.Prune(now);
            invalidThrottle.Prune(now);
        }
        if (message.Op == (byte)CommsOp.Sync && !syncThrottle.Allow(id, now, SyncThrottleSeconds)) return;
        if (message.Op > (byte)CommsOp.RpsCancel && !invalidThrottle.Allow(id, now, InvalidThrottleSeconds)) return;

        if (!roster.ContainsKey(id) && roster.Count >= MaxRoster) return;
        TrackPeer(id, sender);

        if (service != null)
            service.HandleRemote(player, new CommsIntent
            {
                Op = (CommsOp)message.Op,
                Channel = (CommsChannel)message.Channel,
                Kind = message.Kind,
                Style = message.Style,
                Size = message.Size,
                Target = message.Target,
                Points = message.Points,
                Text = message.Text,
                Items = message.Items,
            });
    }

    internal void ReceiveDown(INetworkPlayer sender, CommsDownMessage message)
    {
        if (GameAccess.IsServer() || message.Protocol != ProtocolVersion ||
            sender == null || !sender.IsAuthenticated || !sender.IsConnected)
            return;
        NetworkClient client;
        try { client = ClientOf(GameAccess.NetworkManagerOrNull); }
        catch (Exception ex) { ModLog.WarnOnce("CommsNet.ReceiveDownClient", ex); return; }
        if (client == null || !client.Active || !client.IsConnected || !ReferenceEquals(sender, client.Player))
            return;
        if (service != null)
            service.ApplyRemote(new CommsEnvelope
            {
                Event = (CommsEvent)message.Event,
                Id = message.Id,
                Author = message.Author,
                AuthorName = message.AuthorName,
                Faction = message.Faction,
                Channel = (CommsChannel)message.Channel,
                Kind = message.Kind,
                Style = message.Style,
                Size = message.Size,
                Flags = message.Flags,
                Ttl = message.Ttl,
                Points = message.Points,
                Text = message.Text,
                Items = message.Items,
                Values = message.Values,
                Players = message.Players,
                Ids = message.Ids,
            });
    }

    private static CommsDownMessage ToMessage(CommsEnvelope e) => new CommsDownMessage
    {
        Protocol = ProtocolVersion,
        Event = (byte)e.Event,
        Id = e.Id,
        Author = e.Author,
        AuthorName = e.AuthorName,
        Faction = e.Faction,
        Channel = (byte)e.Channel,
        Kind = e.Kind,
        Style = e.Style,
        Size = e.Size,
        Flags = e.Flags,
        Ttl = e.Ttl,
        Points = e.Points,
        Text = e.Text,
        Items = e.Items,
        Values = e.Values,
        Players = e.Players,
        Ids = e.Ids,
    };
}

/// <summary>
/// The byte layout of the two comms messages, up to the host and down to players, with length limits; one from another
/// protocol version or with a bad length is dropped by the receiver.
/// </summary>
internal static class CommsWire
{
    private const int MaxItems = 64;
    private const int MaxValues = 128;
    private const int MaxIds = 256;
    public const int MaxText = 64;
    public const byte ProtocolVersion = 2;

    public static void WriteUp(NetworkWriter w, CommsUpMessage v)
    {
        w.WriteByte(v.Protocol);
        w.WriteByte(v.Op);
        w.WriteByte(v.Channel);
        w.WriteByte(v.Kind);
        w.WriteByte(v.Style);
        w.WriteByte(v.Size);
        w.WritePackedUInt32(v.Target);
        WritePoints(w, v.Points);
        WriteText(w, v.Text);
        WriteTexts(w, v.Items, 8);
    }

    public static CommsUpMessage ReadUp(NetworkReader r)
    {
        var m = new CommsUpMessage { Protocol = r.ReadByte() };
        if (m.Protocol != ProtocolVersion) return m;
        m.Op = r.ReadByte();
        m.Channel = r.ReadByte();
        m.Kind = r.ReadByte();
        m.Style = r.ReadByte();
        m.Size = r.ReadByte();
        m.Target = r.ReadPackedUInt32();
        if (!ReadPoints(r, out m.Points) || !ReadText(r, out m.Text) ||
            !ReadTexts(r, 8, out m.Items))
            m.Protocol = 0;
        return m;
    }

    public static void WriteDown(NetworkWriter w, CommsDownMessage v)
    {
        w.WriteByte(v.Protocol);
        w.WriteByte(v.Event);
        w.WritePackedUInt32(v.Id);
        WriteId(w, v.Author);
        WriteText(w, v.AuthorName);
        w.WritePackedInt32(v.Faction);
        w.WriteByte(v.Channel);
        w.WriteByte(v.Kind);
        w.WriteByte(v.Style);
        w.WriteByte(v.Size);
        w.WriteByte(v.Flags);
        w.WriteSingle(float.IsNaN(v.Ttl) || float.IsInfinity(v.Ttl) ? 0f : v.Ttl);
        WritePoints(w, v.Points);
        WriteText(w, v.Text);
        WriteTexts(w, v.Items, MaxItems);
        WriteInts(w, v.Values, MaxValues);
        WriteIds(w, v.Players, MaxItems);
        WriteUInts(w, v.Ids, MaxIds);
    }

    public static CommsDownMessage ReadDown(NetworkReader r)
    {
        var m = new CommsDownMessage { Protocol = r.ReadByte() };
        if (m.Protocol != ProtocolVersion) return m;
        m.Event = r.ReadByte();
        m.Id = r.ReadPackedUInt32();
        m.Author = ReadId(r);
        if (!ReadText(r, out m.AuthorName)) { m.Protocol = 0; return m; }
        m.Faction = r.ReadPackedInt32();
        m.Channel = r.ReadByte();
        m.Kind = r.ReadByte();
        m.Style = r.ReadByte();
        m.Size = r.ReadByte();
        m.Flags = r.ReadByte();
        m.Ttl = r.ReadSingle();
        if (float.IsNaN(m.Ttl) || float.IsInfinity(m.Ttl) || m.Ttl < 0f) m.Ttl = 0f;
        if (!ReadPoints(r, out m.Points) || !ReadText(r, out m.Text) ||
            !ReadTexts(r, MaxItems, out m.Items) || !ReadInts(r, MaxValues, out m.Values) ||
            !ReadIds(r, MaxItems, out m.Players) || !ReadUInts(r, MaxIds, out m.Ids))
            m.Protocol = 0;
        return m;
    }

    private static void WritePoints(NetworkWriter w, int[] points)
    {
        int count = points == null ? 0 : System.Math.Min(points.Length & ~1, StrokeCodec.MaxPoints * 2);
        w.WritePackedInt32(count);
        if (count == 0) return;
        int[] deltas = StrokeCodec.ToDeltas(points);
        for (int i = 0; i < count; i++) w.WritePackedInt32(deltas[i]);
    }

    private static bool ReadPoints(NetworkReader r, out int[] points)
    {
        points = null;
        int count = r.ReadPackedInt32();
        if (count < 0 || count > StrokeCodec.MaxPoints * 2 || (count & 1) != 0) return false;
        if (count == 0) return true;
        var deltas = new int[count];
        for (int i = 0; i < count; i++) deltas[i] = r.ReadPackedInt32();
        points = StrokeCodec.FromDeltas(deltas);
        return true;
    }

    private static void WriteText(NetworkWriter w, string text) =>
        w.WriteString(string.IsNullOrEmpty(text) ? "" : text.Length > MaxText ? text.Substring(0, MaxText) : text);

    private static bool ReadText(NetworkReader r, out string text)
    {
        text = r.ReadString() ?? "";
        if (text.Length > MaxText) text = text.Substring(0, MaxText);
        return true;
    }

    private static void WriteArray<T>(NetworkWriter w, T[] values, int max, Action<NetworkWriter, T> write)
    {
        int count = values == null ? 0 : System.Math.Min(values.Length, max);
        w.WritePackedInt32(count);
        for (int i = 0; i < count; i++) write(w, values[i]);
    }

    private static bool ReadArray<T>(NetworkReader r, int max, out T[] values, Func<NetworkReader, T> read)
    {
        values = null;
        int count = r.ReadPackedInt32();
        if (count < 0 || count > max) return false;
        if (count == 0) return true;
        values = new T[count];
        for (int i = 0; i < count; i++) values[i] = read(r);
        return true;
    }

    private static void WriteTexts(NetworkWriter w, string[] texts, int max) => WriteArray(w, texts, max, WriteText);

    private static bool ReadTexts(NetworkReader r, int max, out string[] texts) =>
        ReadArray(r, max, out texts, x => { ReadText(x, out string text); return text; });

    private static void WriteInts(NetworkWriter w, int[] values, int max) => WriteArray(w, values, max, (x, n) => x.WritePackedInt32(n));

    private static bool ReadInts(NetworkReader r, int max, out int[] values) => ReadArray(r, max, out values, x => x.ReadPackedInt32());

    private static void WriteUInts(NetworkWriter w, uint[] values, int max) => WriteArray(w, values, max, (x, n) => x.WritePackedUInt32(n));

    private static bool ReadUInts(NetworkReader r, int max, out uint[] values) => ReadArray(r, max, out values, x => x.ReadPackedUInt32());

    private static void WriteId(NetworkWriter w, ulong id)
    {
        w.WritePackedUInt32((uint)(id & 0xFFFFFFFFUL));
        w.WritePackedUInt32((uint)(id >> 32));
    }

    private static ulong ReadId(NetworkReader r)
    {
        ulong low = r.ReadPackedUInt32();
        ulong high = r.ReadPackedUInt32();
        return low | (high << 32);
    }

    private static void WriteIds(NetworkWriter w, ulong[] ids, int max) => WriteArray(w, ids, max, WriteId);

    private static bool ReadIds(NetworkReader r, int max, out ulong[] ids) => ReadArray(r, max, out ids, ReadId);
}
