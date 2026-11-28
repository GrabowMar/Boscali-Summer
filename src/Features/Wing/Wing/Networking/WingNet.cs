using System;
using System.Collections.Generic;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Util;
using BoscaliSummer.Features.Wing.Runtime;
using BoscaliSummer.Features.Wing.Runtime.Chatter;
using BoscaliSummer.Features.Wing.Runtime.Personnel;

namespace BoscaliSummer.Features.Wing.Networking
{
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
}

namespace BoscaliSummer.Features.Wing.Networking
{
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

        public static bool ClientOnly => manager != null && manager.Client != null && manager.Client.Active &&
            !(manager.Server != null && manager.Server.Active);

        private static bool hooked;
        private static NetworkManagerNuclearOption manager;
        private static float helloClock, snapshotClock, findClock = float.MaxValue;
        private static uint snapshotTick;
        private static readonly SnapshotMember[] snapshotMembers = new SnapshotMember[WcSnapshot.MaxMembers];
        private static readonly byte[] buffer = new byte[Protocol.MaxMessage];
        private static readonly Dictionary<INetworkPlayer, float> hellos = new Dictionary<INetworkPlayer, float>();
        private static readonly HashSet<INetworkPlayer> answered = new HashSet<INetworkPlayer>();
        private static readonly HashSet<INetworkPlayer> silent = new HashSet<INetworkPlayer>();

        private static string Version => WingLog.FullVersion;

        public static void Init()
        {
            Release();
            Disabled = false;
            Writer<WcToClient>.Write = (w, m) => w.WriteBytesAndSize(m.Payload, 0, m.Count);
            Reader<WcToClient>.Read = r => Payload<WcToClient>(r.ReadBytesAndSize(Protocol.MaxMessage), (b, n) => new WcToClient { Payload = b, Count = n });
            Writer<WcToHost>.Write = (w, m) => w.WriteBytesAndSize(m.Payload, 0, m.Count);
            Reader<WcToHost>.Read = r => Payload<WcToHost>(r.ReadBytesAndSize(Protocol.MaxMessage), (b, n) => new WcToHost { Payload = b, Count = n });
            int toClient = MessagePacker.GetId<WcToClient>(), toHost = MessagePacker.GetId<WcToHost>();
            if (toClient == toHost || Taken(toClient, typeof(WcToClient)) || Taken(toHost, typeof(WcToHost)))
            {
                Disabled = true;
                WingLog.Logger.LogError($"[Net] message id collision ({toClient}, {toHost}); Wing Command networking is off");
                return;
            }
            try
            {
                MessagePacker.RegisterMessage<WcToClient>();
                MessagePacker.RegisterMessage<WcToHost>();
            }
            catch (ArgumentException e)
            {
                Disabled = true;
                WingLog.Logger.LogError($"[Net] {e.Message}; Wing Command networking is off");
            }
        }

        private static T Payload<T>(byte[] bytes, Func<byte[], int, T> make) => make(bytes ?? Array.Empty<byte>(), bytes?.Length ?? 0);

        private static bool Taken(int id, Type ours) =>
            MessagePacker.MessageTypes.TryGetValue(id, out Type other) && other != ours;

        public static void Tick(float dt)
        {
            if (Disabled) return;
            NetworkManagerNuclearOption nm = Manager(dt);
            if (nm == null || nm.Server == null || nm.Client == null) return;
            if (!hooked)
            {
                hooked = true;

                nm.Server.Started.AddListener(OnServerStarted);
                nm.Server.Stopped.AddListener(ClearPlayers);
                nm.Server.Disconnected.AddListener(Forget);
                nm.Client.Started.AddListener(OnClientStarted);
            }
            if (!nm.Server.Active) return;
            if ((snapshotClock += dt) >= SnapshotSeconds)
            {
                snapshotClock = 0f;
                SendSnapshots();
            }
            if ((helloClock += dt) < HelloSeconds) return;
            helloClock = 0f;
            Greet(nm.Server, Time.unscaledTime);
        }

        private static NetworkManagerNuclearOption Manager(float dt)
        {
            if (manager != null) return manager;
            if (hooked) Release();
            if ((findClock += dt) < 1f) return null;
            findClock = 0f;
            return manager = UnityEngine.Object.FindObjectOfType<NetworkManagerNuclearOption>();
        }

        internal static void Release()
        {
            if (manager != null && hooked)
            {
                if (manager.Server != null)
                {
                    manager.Server.Started.RemoveListener(OnServerStarted);
                    manager.Server.Stopped.RemoveListener(ClearPlayers);
                    manager.Server.Disconnected.RemoveListener(Forget);
                    manager.Server.MessageHandler?.UnregisterHandler<WcToHost>();
                }
                if (manager.Client != null)
                {
                    manager.Client.Started.RemoveListener(OnClientStarted);
                    manager.Client.MessageHandler?.UnregisterHandler<WcToClient>();
                }
            }
            hooked = false;
            manager = null;
            ClearPlayers();
            HostGreeted = false;
            Mirror = null;
            helloClock = snapshotClock = 0f;
            findClock = float.MaxValue;
        }

        public static void Fail(Exception e)
        {
            Disabled = true;
            WingLog.Logger.LogError($"[Net] Wing Command networking failed and is off until restart: {e}");
        }

        private static void Forget(INetworkPlayer p)
        {
            hellos.Remove(p);
            answered.Remove(p);
            silent.Remove(p);
        }

        private static void ClearPlayers()
        {
            hellos.Clear();
            answered.Clear();
            silent.Clear();
        }

        private static void OnServerStarted()
        {
            ClearPlayers();

            manager?.Server?.MessageHandler?.RegisterHandler<WcToHost>(FromClient, false);
            WingLog.Logger.LogInfo("[Net] host handlers registered");
        }

        private static void OnClientStarted()
        {
            HostGreeted = false;
            Mirror = null;

            manager?.Client?.MessageHandler?.RegisterHandler<WcToClient>(FromHost, true);
            WingLog.Logger.LogInfo("[Net] client handlers registered");
        }

        private static void Greet(NetworkServer server, float now)
        {
            foreach (INetworkPlayer p in server.AuthenticatedPlayers)
            {
                if (!hellos.TryGetValue(p, out float at))
                {
                    var w = new ByteWriter(buffer);
                    new WcHello { ModVersion = Version, PerPlayer = 8, Total = 16 }.Encode(w);
                    p.Send(new WcToClient { Payload = buffer, Count = w.Length }, Channel.Reliable);
                    hellos[p] = now;
                    Greeted++;
                    Out++;
                    continue;
                }
                if (!answered.Contains(p) && now - at > SilentSeconds && silent.Add(p))
                    WingLog.Logger.LogWarning($"[Net] a player did not answer the hello in {SilentSeconds:0} s: Wing Command is missing there");
            }
        }

        private static void FromClient(INetworkPlayer player, WcToHost m)
        {
            In++;
            ByteReader r = WireCodec.Open(m.Payload, 0, m.Count, out MessageKind kind);
            if (kind == MessageKind.HelloReply && WcHelloReply.TryDecode(r, out WcHelloReply reply))
            {
                if (answered.Add(player))
                {
                    Replies++;
                    WingLog.Logger.LogInfo($"[Net] a player answered with Wing Command {reply.ModVersion}{(player.IsHost ? " (the host's own client)" : "")}");
                }
                return;
            }

            DecodeFailures++;
        }

        private static void SendSnapshots()
        {
            WingService wing = WingService.Instance;
            if (wing == null) return;
            foreach (INetworkPlayer p in answered)
            {
                if (!p.IsHost) continue;
                int n = wing.FillSnapshot(snapshotMembers);
                var members = new SnapshotMember[n];
                Array.Copy(snapshotMembers, members, n);
                var w = new ByteWriter(buffer);
                new WcSnapshot { Tick = ++snapshotTick, Owner = HostWing, Members = members }.Encode(w);
                p.Send(new WcToClient { Payload = buffer, Count = w.Length }, Channel.Unreliable);
                Out++;
            }
        }

        private static void FromHost(INetworkPlayer player, WcToClient m)
        {
            In++;
            ByteReader r = WireCodec.Open(m.Payload, 0, m.Count, out MessageKind kind);
            if (kind == MessageKind.Snapshot)
            {
                if (!HostGreeted || !WcSnapshot.TryDecode(r, out WcSnapshot snapshot))
                {
                    DecodeFailures++;
                    return;
                }
                if (Mirror == null) Mirror = new WingMirror(snapshot.Owner);
                if (Mirror.Apply(snapshot, Time.unscaledTime)) SnapshotsIn++;
                return;
            }
            if (kind != MessageKind.Hello || !WcHello.TryDecode(r, out WcHello hello))
            {
                DecodeFailures++;
                return;
            }
            HostGreeted = true;
            var w = new ByteWriter(buffer);
            new WcHelloReply { ModVersion = Version }.Encode(w);
            NetworkManagerNuclearOption.i.Client.Send(new WcToHost { Payload = buffer, Count = w.Length }, Channel.Reliable);
            Out++;
            WingLog.Logger.LogInfo($"[Net] greeted by a host with Wing Command {hello.ModVersion}");
        }
    }
}
