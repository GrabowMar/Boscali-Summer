using System;
using System.Reflection;
using System.Collections.Generic;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Support.Domain.Cyber;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Sof;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Networking
{
    [NetworkMessage]
    internal struct SupportRequestMessage
    {
        public byte Protocol;
        public int RequestId;
        public byte Action;
        public float X;
        public float Y;
        public float Z;
    }

    [NetworkMessage]
    internal struct SupportResultMessage
    {
        public byte Protocol;
        public int RequestId;
        public byte Action;
        public byte Result;
        public float CooldownSeconds;
        public float Radius;
        public float Duration;
        public int Contacts;
        public float X;
        public float Y;
        public float Z;
    }

    [NetworkMessage]
    internal struct CruiseWaypointMessage
    {
        public byte Protocol;
        public int RequestId;
        public float X;
        public float Z;
        public bool Clear;
    }

    [NetworkMessage]
    internal struct CruiseLegsMessage
    {
        public byte Protocol;
        public int RequestId;
        public ulong OwnerId;
        public byte Result;
        public string FactionName;
        public byte LegCount;
        public float[] X;
        public float[] Z;
        public bool Dive;
        public float Tti;
    }

    [NetworkMessage]
    internal struct SpaceCommandMessage { public SpaceCommand Command; }

    [NetworkMessage]
    internal struct SpaceReplyMessage { public SpaceReply Reply; }

    [NetworkMessage]
    internal struct SpaceStateMessage { public SpaceStateData Data; }

    [NetworkMessage]
    internal struct CyberStateMessage { public CyberStateData Data; }

    [NetworkMessage]
    internal struct SofStateMessage { public SofStateData Data; }

    [NetworkMessage]
    internal struct OpsStateMessage { public OpsStateData Data; }

    [NetworkMessage]
    internal struct FrontStateMessage { public FrontStateData Data; }

    internal sealed class SupportNet : MonoBehaviour
    {
        internal const byte ProtocolVersion = 48;

        private const float QueryInterval = 0.4f;
        private const int MaximumQueries = 64;

        private readonly Dictionary<INetworkPlayer, float> queries = new Dictionary<INetworkPlayer, float>();
        private SupportManager manager;
        private MessageHandler serverHandler;
        private MessageHandler clientHandler;
        private float nextRegistration;

        public void Configure(SupportManager support)
        {
            manager = support;
            InstallSerializers();
        }

        private void Update()
        {
            if (Time.unscaledTime < nextRegistration) return;
            nextRegistration = Time.unscaledTime + 0.5f;
            NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
            if (network == null) return;
            if (network.Server != null && network.Server.Active &&
                network.Server.MessageHandler != null && network.Server.MessageHandler != serverHandler)
            {
                serverHandler?.UnregisterHandler<SupportRequestMessage>();
                serverHandler?.UnregisterHandler<CruiseWaypointMessage>();
                serverHandler?.UnregisterHandler<SpaceCommandMessage>();
                queries.Clear();
                serverHandler = network.Server.MessageHandler;
                serverHandler.RegisterHandler<SupportRequestMessage>(ReceiveRequest, false);
                serverHandler.RegisterHandler<CruiseWaypointMessage>(ReceiveWaypoint, false);
                serverHandler.RegisterHandler<SpaceCommandMessage>(ReceiveSpaceCommand, false);
            }
            if (network.Client?.MessageHandler != null && network.Client.MessageHandler != clientHandler)
            {
                clientHandler?.UnregisterHandler<SupportResultMessage>();
                clientHandler?.UnregisterHandler<CruiseLegsMessage>();
                clientHandler?.UnregisterHandler<SpaceReplyMessage>();
                clientHandler?.UnregisterHandler<SpaceStateMessage>();
                clientHandler?.UnregisterHandler<CyberStateMessage>();
                clientHandler?.UnregisterHandler<SofStateMessage>();
                clientHandler?.UnregisterHandler<OpsStateMessage>();
                clientHandler?.UnregisterHandler<FrontStateMessage>();
                clientHandler = network.Client.MessageHandler;
                manager?.OnSpaceLinked();
                clientHandler.RegisterHandler<SupportResultMessage>(ReceiveResult, false);
                clientHandler.RegisterHandler<CruiseLegsMessage>(ReceiveCruiseLegs, false);
                clientHandler.RegisterHandler<SpaceReplyMessage>(ReceiveSpaceReply, false);
                clientHandler.RegisterHandler<SpaceStateMessage>(ReceiveSpaceState, false);
                clientHandler.RegisterHandler<CyberStateMessage>(ReceiveCyberState, false);
                clientHandler.RegisterHandler<SofStateMessage>(ReceiveSofState, false);
                clientHandler.RegisterHandler<OpsStateMessage>(ReceiveOpsState, false);
                clientHandler.RegisterHandler<FrontStateMessage>(ReceiveFrontState, false);
            }
        }

        private void OnDestroy()
        {
            serverHandler?.UnregisterHandler<SupportRequestMessage>();
            serverHandler?.UnregisterHandler<CruiseWaypointMessage>();
            serverHandler?.UnregisterHandler<SpaceCommandMessage>();
            clientHandler?.UnregisterHandler<SpaceReplyMessage>();
            clientHandler?.UnregisterHandler<SpaceStateMessage>();
            clientHandler?.UnregisterHandler<CyberStateMessage>();
            clientHandler?.UnregisterHandler<SofStateMessage>();
            clientHandler?.UnregisterHandler<OpsStateMessage>();
            clientHandler?.UnregisterHandler<FrontStateMessage>();
            clientHandler?.UnregisterHandler<SupportResultMessage>();
            clientHandler?.UnregisterHandler<CruiseLegsMessage>();
            queries.Clear();
        }

        public void Request(int requestId, SupportActionId action, GlobalPosition target)
        {
            var message = new SupportRequestMessage
            {
                Protocol = ProtocolVersion,
                RequestId = requestId,
                Action = (byte)action,
                X = target.x,
                Y = target.y,
                Z = target.z
            };

            if (GameAccess.IsServer())
            {
                if (!GameManager.GetLocalPlayer<Player>(out Player local) || local == null)
                {
                    manager.ReportOffline();
                    return;
                }
                SupportResult result = manager.Evaluate(local, message);
                manager.ReceiveResult(Reply(message, result, manager.ServerCooldownFor(local, action), local));
                return;
            }

            NetworkClient client = GameAccess.NetworkManagerOrNull?.Client;
            if (client == null || !client.Active || !client.IsConnected || client.Player == null || !client.Player.IsAuthenticated)
            {
                manager.ReportOffline();
                return;
            }
            client.Send(message);
        }

        private SupportResultMessage Reply(
            SupportRequestMessage request, SupportResult result, float cooldown, Player player)
        {
            var action = (SupportActionId)request.Action;
            var target = new GlobalPosition(request.X, request.Y, request.Z);
            float radius = manager.GetEffectRadius(action);
            if (action == SupportActionId.Fortify && result == SupportResult.Accepted)
            {
                var zone = SupportTargeting.NearestOwnedAirbase(player, target.ToLocalPosition(), out _);
                if (zone != null)
                {
                    target = (zone.center != null ? zone.center.position : zone.transform.position).ToGlobalPosition();
                    radius = zone.GetRadius();
                }
            }
            int contacts = manager.TakeContacts(request.RequestId);
            float tti = manager.TakeTti(request.RequestId);
            return new SupportResultMessage {
                Protocol = ProtocolVersion, RequestId = request.RequestId, Action = request.Action,
                Result = (byte)result, CooldownSeconds = action == SupportActionId.JtacUnlase ? 0f
                    : result == SupportResult.Accepted ? cooldown
                    : result == SupportResult.Cooldown ? manager.ServerCooldownRemaining(player, action) : 0f,
                Radius = radius, X = target.x, Y = target.y, Z = target.z,
                Contacts = contacts < 0 ? 0 : contacts,
                Duration = action == SupportActionId.Prsm || action == SupportActionId.Cruise ? ClampTti(tti) :
                    action == SupportActionId.Emp ? SupportEffectPolicy.EmpDuration :
                    action == SupportActionId.FlareMissile ? manager.Settings.FlareBarrageDuration.Value :
                    action == SupportActionId.JtacMark ? manager.Settings.JtacMarkDuration.Value : 10f
            };
        }

        private static float ClampTti(float tti) => Math.Clamp(tti, 0f, 60f);

        private void ReceiveRequest(INetworkPlayer sender, SupportRequestMessage request)
        {
            if (request.Protocol != ProtocolVersion) return;
            if (sender == null || !sender.IsAuthenticated ||
                !sender.TryGetPlayer<Player>(out Player player) || player == null)
                return;
            SupportResult result = manager.Evaluate(player, request);
            sender.Send(Reply(request, result, manager.ServerCooldownFor(player, (SupportActionId)request.Action), player));
        }

        private void ReceiveResult(INetworkPlayer _, SupportResultMessage result)
        {
            if (result.Protocol == ProtocolVersion) manager.ReceiveResult(result);
        }

        internal bool RequestSpace(SpaceCommand command)
        {
            if (GameAccess.IsServer())
            {
                if (!GameManager.GetLocalPlayer<Player>(out Player local) || local == null) return false;
                manager.SpaceNet?.Receive(local, command);
                return true;
            }
            NetworkClient client = GameAccess.NetworkManagerOrNull?.Client;
            if (client == null || !client.Active || !client.IsConnected || client.Player == null || !client.Player.IsAuthenticated) return false;
            client.Send(new SpaceCommandMessage { Command = command });
            return true;
        }

        internal bool RequestWaypoint(int requestId, GlobalPosition leg, bool clear)
        {
            if (GameAccess.IsServer())
            {
                if (!GameManager.GetLocalPlayer<Player>(out Player local) || local == null) return false;
                manager.ApplyWaypoint(local, requestId, leg, clear);
                return true;
            }
            NetworkClient client = GameAccess.NetworkManagerOrNull?.Client;
            if (client == null || !client.Active || !client.IsConnected || client.Player == null || !client.Player.IsAuthenticated) return false;
            client.Send(new CruiseWaypointMessage
            {
                Protocol = ProtocolVersion, RequestId = requestId, X = leg.x, Z = leg.z, Clear = clear
            });
            return true;
        }

        internal void SendSpaceReply(Player player, SpaceReply reply)
        {
            if (player == null) return;
            if (GameAccess.IsServer() && GameManager.GetLocalPlayer<Player>(out Player local) && ReferenceEquals(local, player))
            {
                manager.QueueSpaceReply(reply);
                return;
            }
            player.Owner?.Send(new SpaceReplyMessage { Reply = reply });
        }

        internal void SendSpaceState(Player player, SpaceStateData data)
        {
            if (player == null || data == null) return;
            if (GameAccess.IsServer() && GameManager.GetLocalPlayer<Player>(out Player local) && ReferenceEquals(local, player))
            {
                manager.ReceiveSpaceState(data);
                return;
            }
            player.Owner?.Send(new SpaceStateMessage { Data = data });
        }

        internal void SendFactionState<TData, TMsg>(Player player, TData data, MirrorFeed<TData> feed, TMsg message) where TData : FactionStateData<TData>, new()
        {
            if (player == null || data == null) return;
            if (GameAccess.IsServer() && GameManager.GetLocalPlayer<Player>(out Player local) && ReferenceEquals(local, player))
            {
                feed.Receive(data);
                return;
            }
            player.Owner?.Send(message);
        }

        private void ReceiveOpsState(INetworkPlayer _, OpsStateMessage message) => manager.OpsFeed.Receive(message.Data);

        private void ReceiveFrontState(INetworkPlayer _, FrontStateMessage message) => manager.FrontFeed.Receive(message.Data);

        private void ReceiveSofState(INetworkPlayer _, SofStateMessage message) => manager.SofFeed.Receive(message.Data);

        private void ReceiveCyberState(INetworkPlayer _, CyberStateMessage message) => manager.CyberFeed.Receive(message.Data);

        private void ReceiveSpaceCommand(INetworkPlayer sender, SpaceCommandMessage message)
        {
            if (message.Command.Protocol != ProtocolVersion || message.Command.Kind == SpaceCommandKind.None || !GameAccess.IsServer() ||
                sender == null || !sender.IsAuthenticated || !sender.TryGetPlayer<Player>(out Player player) || player == null) return;
            manager.SpaceNet?.Receive(player, message.Command);
        }

        private void ReceiveSpaceReply(INetworkPlayer _, SpaceReplyMessage message)
        {
            if (message.Reply.Protocol == ProtocolVersion) manager.ReceiveSpaceReply(message.Reply);
        }

        private void ReceiveSpaceState(INetworkPlayer _, SpaceStateMessage message)
        {
            if (message.Data != null && message.Data.Protocol == ProtocolVersion) manager.ReceiveSpaceState(message.Data);
        }

        public void BroadcastCruiseLegs(CruiseLegsMessage message)
        {
            if (!GameAccess.IsServer()) return;
            NetworkServer server = GameAccess.NetworkManagerOrNull?.Server;
            if (server == null || !server.Active) return;
            server.SendToAll(message, authenticatedOnly: true, excludeLocalPlayer: true);
        }

        private void ReceiveWaypoint(INetworkPlayer sender, CruiseWaypointMessage intent)
        {
            if (intent.Protocol != ProtocolVersion || !GameAccess.IsServer() || !RateLimit(sender)) return;
            if (sender == null || !sender.IsAuthenticated ||
                !sender.TryGetPlayer<Player>(out Player player) || player == null)
                return;
            manager.ApplyWaypoint(player, intent.RequestId, new GlobalPosition(intent.X, 0f, intent.Z), intent.Clear);
        }

        private void ReceiveCruiseLegs(INetworkPlayer _, CruiseLegsMessage message)
        {
            if (message.Protocol == ProtocolVersion) manager.ReceiveCruiseLegs(message);
        }

        private bool RateLimit(INetworkPlayer sender)
        {
            if (sender == null) return false;
            float now = Time.unscaledTime;
            if (queries.TryGetValue(sender, out float last) && now - last < QueryInterval) return false;
            if (!queries.ContainsKey(sender) && queries.Count >= MaximumQueries)
            {
                INetworkPlayer expired = null;
                foreach (var pair in queries) if (now - pair.Value > 10f) { expired = pair.Key; break; }
                if (expired == null) return false;
                queries.Remove(expired);
            }
            queries[sender] = now;
            return true;
        }

        private static bool serializersInstalled;

        private static void InstallSerializers()
        {
            if (serializersInstalled) return;
            serializersInstalled = true;
            SetWriter<SupportRequestMessage>((writer, value) =>
            {
                writer.WriteByte(value.Protocol);
                writer.WritePackedInt32(value.RequestId);
                writer.WriteByte(value.Action);
                writer.WriteSingle(value.X);
                writer.WriteSingle(value.Y);
                writer.WriteSingle(value.Z);
            });
            SetReader<SupportRequestMessage>(reader => new SupportRequestMessage
            {
                Protocol = reader.ReadByte(),
                RequestId = reader.ReadPackedInt32(),
                Action = reader.ReadByte(),
                X = reader.ReadSingle(),
                Y = reader.ReadSingle(),
                Z = reader.ReadSingle()
            });
            SetWriter<SupportResultMessage>((writer, value) =>
            {
                writer.WriteByte(value.Protocol);
                writer.WritePackedInt32(value.RequestId);
                writer.WriteByte(value.Action);
                writer.WriteByte(value.Result);
                writer.WriteSingle(value.CooldownSeconds);
                writer.WriteSingle(value.Radius);
                writer.WriteSingle(value.Duration);
                writer.WritePackedInt32(value.Contacts);
                writer.WriteSingle(value.X); writer.WriteSingle(value.Y); writer.WriteSingle(value.Z);
            });
            SetReader<SupportResultMessage>(reader =>
            {
                byte protocol = reader.ReadByte();
                if (protocol != ProtocolVersion) return new SupportResultMessage { Protocol = protocol };
                return new SupportResultMessage {
                    Protocol = protocol, RequestId = reader.ReadPackedInt32(),
                    Action = reader.ReadByte(), Result = reader.ReadByte(),
                    CooldownSeconds = reader.ReadSingle(),
                    Radius = reader.ReadSingle(), Duration = reader.ReadSingle(),
                    Contacts = reader.ReadPackedInt32(),
                    X = reader.ReadSingle(), Y = reader.ReadSingle(), Z = reader.ReadSingle()
                };
            });
            SetWriter<CruiseWaypointMessage>((w, v) =>
            {
                w.WriteByte(v.Protocol);
                w.WritePackedInt32(v.RequestId);
                w.WriteSingle(v.X);
                w.WriteSingle(v.Z);
                w.WriteByte(v.Clear ? (byte)1 : (byte)0);
            });
            SetReader<CruiseWaypointMessage>(r =>
            {
                byte protocol = r.ReadByte();
                if (protocol != ProtocolVersion) return new CruiseWaypointMessage { Protocol = protocol };
                return new CruiseWaypointMessage
                {
                    Protocol = protocol,
                    RequestId = r.ReadPackedInt32(),
                    X = r.ReadSingle(),
                    Z = r.ReadSingle(),
                    Clear = r.ReadByte() != 0
                };
            });
            SetWriter<CruiseLegsMessage>((w, v) =>
            {
                w.WriteByte(v.Protocol);
                w.WritePackedInt32(v.RequestId);
                w.WriteUInt64(v.OwnerId);
                w.WriteByte(v.Result);
                w.WriteString(v.FactionName ?? string.Empty);
                int legs = Math.Max(0, Math.Min((int)v.LegCount, Math.Min(StrikeBallistics.MaxLegs,
                    Math.Min(v.X?.Length ?? 0, v.Z?.Length ?? 0))));
                w.WriteByte((byte)legs);
                for (int i = 0; i < legs; i++)
                {
                    w.WriteSingle(v.X[i]);
                    w.WriteSingle(v.Z[i]);
                }
                w.WriteByte(v.Dive ? (byte)1 : (byte)0);
                w.WriteSingle(v.Tti);
            });
            SetReader<CruiseLegsMessage>(r =>
            {
                byte protocol = r.ReadByte();
                if (protocol != ProtocolVersion) return new CruiseLegsMessage { Protocol = protocol };
                var message = new CruiseLegsMessage
                {
                    Protocol = protocol,
                    RequestId = r.ReadPackedInt32(),
                    OwnerId = r.ReadUInt64(),
                    Result = r.ReadByte(),
                    FactionName = r.ReadString()
                };
                int legs = r.ReadByte();
                if (legs > StrikeBallistics.MaxLegs) return new CruiseLegsMessage { Protocol = 0 };
                message.LegCount = (byte)legs;
                message.X = new float[StrikeBallistics.MaxLegs];
                message.Z = new float[StrikeBallistics.MaxLegs];
                for (int i = 0; i < legs; i++)
                {
                    message.X[i] = r.ReadSingle();
                    message.Z[i] = r.ReadSingle();
                }
                message.Dive = r.ReadByte() != 0;
                message.Tti = r.ReadSingle();
                return message;
            });
            SetWriter<SpaceCommandMessage>((w, v) =>
            {
                WireOut.W = w;
                try { SpaceWire.WriteCommand(WireOut, v.Command); }
                finally { WireOut.W = null; }
            });
            SetReader<SpaceCommandMessage>(r =>
            {
                WireIn.R = r;
                try { return new SpaceCommandMessage { Command = SpaceWire.ReadCommand(WireIn, ProtocolVersion) }; }
                catch (Exception) { return default; }
                finally { WireIn.R = null; }
            });
            SetWriter<SpaceReplyMessage>((w, v) =>
            {
                WireOut.W = w;
                try { SpaceWire.WriteReply(WireOut, v.Reply); }
                finally { WireOut.W = null; }
            });
            SetReader<SpaceReplyMessage>(r =>
            {
                WireIn.R = r;
                try { return new SpaceReplyMessage { Reply = SpaceWire.ReadReply(WireIn, ProtocolVersion) }; }
                catch (Exception) { return default; }
                finally { WireIn.R = null; }
            });
            SetStateCodec<SpaceStateMessage, SpaceStateData>(v => v.Data, d => new SpaceStateMessage { Data = d }, () => new SpaceStateData { Protocol = ProtocolVersion },
                SpaceWire.WriteState, SpaceWire.ReadState);
            SetStateCodec<CyberStateMessage, CyberStateData>(v => v.Data, d => new CyberStateMessage { Data = d }, () => new CyberStateData { Protocol = ProtocolVersion },
                CyberWire.WriteState, CyberWire.ReadState);
            SetStateCodec<SofStateMessage, SofStateData>(v => v.Data, d => new SofStateMessage { Data = d }, () => new SofStateData { Protocol = ProtocolVersion },
                SofWire.WriteState, SofWire.ReadState);
            SetStateCodec<OpsStateMessage, OpsStateData>(v => v.Data, d => new OpsStateMessage { Data = d }, () => new OpsStateData { Protocol = ProtocolVersion },
                OpsWire.WriteState, OpsWire.ReadState);
            SetStateCodec<FrontStateMessage, FrontStateData>(v => v.Data, d => new FrontStateMessage { Data = d }, () => new FrontStateData { Protocol = ProtocolVersion },
                FrontWire.WriteState, FrontWire.ReadState);
            MessagePacker.RegisterMessage<SupportRequestMessage>();
            MessagePacker.RegisterMessage<SupportResultMessage>();
            MessagePacker.RegisterMessage<CruiseWaypointMessage>();
            MessagePacker.RegisterMessage<CruiseLegsMessage>();
            MessagePacker.RegisterMessage<SpaceCommandMessage>();
            MessagePacker.RegisterMessage<SpaceReplyMessage>();
            MessagePacker.RegisterMessage<SpaceStateMessage>();
            MessagePacker.RegisterMessage<CyberStateMessage>();
            MessagePacker.RegisterMessage<SofStateMessage>();
            MessagePacker.RegisterMessage<OpsStateMessage>();
            MessagePacker.RegisterMessage<FrontStateMessage>();
        }

        private sealed class WireWriter : ISpaceWriter
        {
            public NetworkWriter W;
            public void WriteByte(byte value) => W.WriteByte(value);
        }

        private sealed class WireReader : ISpaceReader
        {
            public NetworkReader R;
            public int Remaining => Math.Max(0, (R.BitLength - R.BitPosition) >> 3);
            public bool TryReadByte(out byte value)
            {
                if (Remaining < 1) { value = 0; return false; }
                value = R.ReadByte();
                return true;
            }
        }

        private static readonly WireWriter WireOut = new WireWriter();
        private static readonly WireReader WireIn = new WireReader();

        private static void SetStateCodec<TMsg, TData>(Func<TMsg, TData> data, Func<TData, TMsg> wrap, Func<TData> inert,
                                                       Action<ISpaceWriter, TData> write, Func<ISpaceReader, byte, TData> read) where TData : class
        {
            SetWriter<TMsg>((w, v) =>
            {
                WireOut.W = w;
                try { write(WireOut, data(v) ?? inert()); }
                finally { WireOut.W = null; }
            });
            SetReader<TMsg>(r =>
            {
                WireIn.R = r;
                try { return wrap(read(WireIn, ProtocolVersion)); }
                catch (Exception) { return default; }
                finally { WireIn.R = null; }
            });
        }

        private static void SetWriter<T>(Action<NetworkWriter, T> writer) =>
            Bind(typeof(Writer<T>), "Write", writer);

        private static void SetReader<T>(Func<NetworkReader, T> reader) =>
            Bind(typeof(Reader<T>), "Read", reader);

        private static void Bind(Type holder, string property, object value)
        {
            PropertyInfo target = holder.GetProperty(
                property, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (target == null)
            {
                Plugin.Logger.LogError(
                    "[Support] Mirage serializer seam " + holder.Name + "." + property +
                    " is missing; support requests cannot replicate on this game build.");
                return;
            }
            target.SetValue(null, value, null);
        }
    }
}
