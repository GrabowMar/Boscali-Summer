using System;
using System.Collections.Generic;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Net;
using BoscaliSummer.Features.DynamicOperations.Domain;
using BoscaliSummer.Features.DynamicOperations.Runtime;

namespace BoscaliSummer.Features.DynamicOperations.Networking
{
    [NetworkMessage]
    internal struct OperationsQuery
    {
        public byte Protocol;
        public uint Scene;
        public uint Token;
        public int OperationId;
        public byte Action;
    }

    [NetworkMessage]
    internal struct OperationsSnapshot
    {
        public byte Protocol;
        public uint Scene;
        public uint Token;
        public string Status;
        public SecondaryObjectiveView[] Cards;
    }

    internal sealed class OperationsNet : MonoBehaviour
    {
        internal const byte ProtocolVersion = 6;

        private const float HeartbeatSeconds = 3f;
        private const int MaximumOperationId = 1000000;
        private const int MaximumSubjectId = 63;
        private OperationsManager manager;
        private HandlerSlot serverSlot, clientSlot;
        private HandlerSlot ServerHandlers => serverSlot ??= HandlerSlot.Of<OperationsQuery>(ReceiveQuery);
        private HandlerSlot ClientHandlers => clientSlot ??= HandlerSlot.Of<OperationsSnapshot>(ReceiveSnapshot);
        private readonly SenderThrottle nextReply = new SenderThrottle(), nextAction = new SenderThrottle(int.MaxValue);
        private float nextRegistration, lastQuery;
        private uint scene, token;
        private FactionHQ requestedHq;
        private bool pending;
        private int pendingOperationId;
        private NetworkClient requestedClient;
        private INetworkPlayer requestedPeer;

        public void Configure(OperationsManager owner)
        {
            manager = owner;
            InstallSerializers();
        }

        public void ResetScene()
        {
            scene++; pending = false; requestedHq = null;
            pendingOperationId = 0;
            requestedClient = null; requestedPeer = null;
            if (manager != null) manager.EndAction(string.Empty);
            nextReply.Clear(); nextAction.Clear(); lastQuery = -10f;
        }

        private void Update()
        {
            float now = Time.unscaledTime;
            NetworkManagerNuclearOption networkManager = GameAccess.NetworkManagerOrNull;
            NetworkClient currentClient = networkManager != null ? networkManager.Client : null;
            bool factionChanged = requestedHq != null &&
                (!GameManager.GetLocalPlayer<Player>(out Player currentPlayer) || currentPlayer == null || currentPlayer.HQ != requestedHq);
            bool connectionChanged = requestedClient != null &&
                (!ReferenceEquals(currentClient, requestedClient) || !requestedClient.Active || !requestedClient.IsConnected ||
                    !ReferenceEquals(requestedClient.Player, requestedPeer));
            if (factionChanged || connectionChanged)
            {
                bool actionUncertain = pendingOperationId > 0;
                ResetScene();
                manager.SetLocalStatus(factionChanged ? "Faction changed; refresh its current tasking." : "Host connection changed; tasking state cleared.");
                if (actionUncertain) manager.EndAction("Tasking context changed. Prior action result unknown; refresh before trying again.");
            }
            if (pending && now - lastQuery >= 6f)
            {
                pending = false;
                if (pendingOperationId > 0) manager.EndAction("Host link unavailable. Action result unknown; refresh before trying again.");
                pendingOperationId = 0;
                manager.SetLocalStatus("Host link unavailable; secondary state cleared.");
            }
            if (!pending && now - lastQuery >= HeartbeatSeconds && manager.WantsHeartbeat) Request();
            if (now < nextRegistration) return;
            nextRegistration = now + 0.5f;
            NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
            MessageHandler server = network != null && network.Server != null && network.Server.Active ? network.Server.MessageHandler : null;
            MessageHandler client = network != null && network.Client != null && network.Client.Active ? network.Client.MessageHandler : null;
            ServerHandlers.Swap(server);
            ClientHandlers.Swap(client);
            nextReply.Prune(now);
            nextAction.Prune(now);
        }

        public void Request(int operationId = 0, bool cancel = false)
        {
            if (!GameManager.GetLocalPlayer<Player>(out Player player) || player == null || player.HQ == null)
            {
                manager.SetLocalStatus("Join a faction to see its secondary objectives.");
                return;
            }
            if (requestedHq != player.HQ)
            {
                ResetScene(); requestedHq = player.HQ;
                manager.SetLocalStatus("Waiting for faction objectives.");
            }
            if (!OperationRequestPolicy.Allows(pending, pendingOperationId, operationId, Time.unscaledTime - lastQuery))
            {
                if (operationId > 0) manager.ReportStatus("Host refresh in progress. Try the contract action again in 2 seconds.");
                return;
            }
            lastQuery = Time.unscaledTime;
            if (GameAccess.IsServer())
            {
                if (operationId > 0) manager.BeginAction(operationId, cancel);
                string result = operationId > 0 ? manager.Act(player, operationId, cancel) : null;
                OperationsSnapshot snapshot = manager.Snapshot(player);
                if (result != null) snapshot.Status = result;
                manager.Apply(snapshot);
                if (result != null) manager.EndAction(result);
                return;
            }
            NetworkManagerNuclearOption networkManager = GameAccess.NetworkManagerOrNull;
            NetworkClient client = networkManager != null ? networkManager.Client : null;
            if (client == null || !client.Active || !client.IsConnected || client.Player == null || !client.Player.IsAuthenticated)
            {
                manager.SetLocalStatus("Connect to a host with dynamic operations enabled.");
                return;
            }
            pending = true;
            requestedClient = client; requestedPeer = client.Player;
            pendingOperationId = operationId;
            if (operationId > 0)
            {
                manager.BeginAction(operationId, cancel);
                manager.ReportStatus(cancel ? "Dismissing contract..." : "Accepting contract...");
            }
            client.Send(new OperationsQuery { Protocol = ProtocolVersion, Scene = scene, Token = ++token,
                OperationId = operationId, Action = operationId <= 0 ? (byte)0 : cancel ? (byte)2 : (byte)1 });
        }

        private void ReceiveQuery(INetworkPlayer sender, OperationsQuery query)
        {
            if (!GameAccess.IsServer() || query.Protocol != ProtocolVersion || sender == null ||
                !sender.IsAuthenticated || !sender.TryGetPlayer<Player>(out Player player) || player == null)
                return;
            ulong id = PlayerIdentity.Of(player);
            float now = Time.unscaledTime;
            if (!nextReply.Allow(id, now, 1.5f, enforce: query.Action == 0)) return;
            if (query.Action > 2 || query.OperationId < 0 || (query.Action != 0 && query.OperationId == 0)) return;
            string result = null;
            if (query.Action != 0)
            {
                if (!nextAction.Allow(id, now, 2f)) result = "Please wait 2 seconds before another contract action.";
                else result = manager.Act(player, query.OperationId, query.Action == 2);
            }
            OperationsSnapshot snapshot = manager.Snapshot(player);
            if (result != null) snapshot.Status = result;
            snapshot.Scene = query.Scene;
            snapshot.Token = query.Token;
            sender.Send(snapshot);
        }

        private void ReceiveSnapshot(INetworkPlayer sender, OperationsSnapshot snapshot)
        {
            NetworkManagerNuclearOption networkManager = GameAccess.NetworkManagerOrNull;
            NetworkClient client = networkManager != null ? networkManager.Client : null;
            bool currentConnection = client != null && ReferenceEquals(client, requestedClient) && client.Active && client.IsConnected &&
                sender != null && sender.IsAuthenticated && sender.IsConnected &&
                ReferenceEquals(sender, requestedPeer) && ReferenceEquals(sender, client.Player);
            bool sameFaction = GameManager.GetLocalPlayer<Player>(out Player local) && local != null && local.HQ == requestedHq;
            if (!OperationRequestPolicy.Correlated(GameAccess.IsServer(), pending, snapshot.Protocol, ProtocolVersion,
                snapshot.Scene, scene, snapshot.Token, token, currentConnection, sameFaction)) return;
            pending = false;
            manager.Apply(snapshot);
            if (pendingOperationId > 0) manager.EndAction(snapshot.Status);
            pendingOperationId = 0;
        }

        private void OnDestroy()
        {
            ServerHandlers.Release();
            ClientHandlers.Release();
            ResetScene();
        }

        internal static string Text(string value) => NetText.Clip(value, 128);
        internal static string PilotText(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            char[] plain = new char[32];
            int length = 0;
            foreach (char c in value)
            {
                if (length == plain.Length) break;
                if (!char.IsControl(c) && c != '<' && c != '>') plain[length++] = c;
            }
            return new string(plain, 0, length).Trim();
        }

        private static void InstallSerializers()
        {
            MirageSerializers.Install<OperationsQuery>((Action<NetworkWriter, OperationsQuery>)((w, v) =>
            { w.WriteByte(v.Protocol); w.WritePackedUInt32(v.Scene); w.WritePackedUInt32(v.Token); w.WritePackedInt32(v.OperationId); w.WriteByte(v.Action); }),
            (Func<NetworkReader, OperationsQuery>)(r =>
                new OperationsQuery { Protocol = r.ReadByte(), Scene = r.ReadPackedUInt32(), Token = r.ReadPackedUInt32(), OperationId = r.ReadPackedInt32(), Action = r.ReadByte() }));
            MirageSerializers.Install<OperationsSnapshot>((Action<NetworkWriter, OperationsSnapshot>)((w, v) =>
            {
                w.WriteByte(v.Protocol); w.WritePackedUInt32(v.Scene); w.WritePackedUInt32(v.Token);
                w.WriteString(Text(v.Status));
                int count = Math.Min(OperationBoard.MaximumCards, v.Cards?.Length ?? 0);
                w.WriteByte((byte)count);
                for (int i = 0; i < count; i++)
                {
                    SecondaryObjectiveView card = v.Cards[i];
                    w.WritePackedInt32(card.Id);
                    w.WriteString(Text(card.Title)); w.WriteString(Text(card.Description)); w.WriteString(Text(card.Target));
                    w.WriteString(Text(card.Status)); w.WriteString(Text(card.Reward));
                    w.WriteSingle(card.Progress); w.WriteSingle(card.SecondsRemaining);
                    w.WritePackedInt32(card.Money); w.WritePackedInt32(card.Xp); w.WriteByte(card.IsComplete ? (byte)1 : (byte)0);
                    w.WriteByte(card.IsOffered ? (byte)1 : (byte)0); w.WriteByte(card.IsActive ? (byte)1 : (byte)0); w.WriteByte(card.HasMarker ? (byte)1 : (byte)0);
                    w.WriteSingle(card.X); w.WriteSingle(card.Y); w.WriteSingle(card.Z); w.WriteSingle(card.Radius);
                    w.WriteString(PilotText(card.AcceptedBy));
                    WriteTasking(w, card.Tasking);
                    WriteLink(w, card.Link);
                }
            }),
            (Func<NetworkReader, OperationsSnapshot>)(r =>
            {
                var snapshot = new OperationsSnapshot
                { Protocol = r.ReadByte(), Scene = r.ReadPackedUInt32(), Token = r.ReadPackedUInt32(), Status = Text(r.ReadString()) };
                if (snapshot.Protocol != ProtocolVersion) throw new InvalidOperationException("Unsupported operations snapshot protocol.");
                int count = r.ReadByte();
                if (count > OperationBoard.MaximumCards) throw new InvalidOperationException("Operations snapshot exceeds card limit.");
                snapshot.Cards = new SecondaryObjectiveView[count];
                for (int i = 0; i < count; i++)
                {
                    int id = r.ReadPackedInt32();
                    string title = Text(r.ReadString()), description = Text(r.ReadString()), target = Text(r.ReadString());
                    string status = Text(r.ReadString()), reward = Text(r.ReadString());
                    float progress = r.ReadSingle(), remaining = r.ReadSingle();
                    int money = r.ReadPackedInt32(), xp = r.ReadPackedInt32();
                    bool complete = r.ReadByte() == 1;
                    bool offered = r.ReadByte() == 1, active = r.ReadByte() == 1, marker = r.ReadByte() == 1;
                    float x = r.ReadSingle(), y = r.ReadSingle(), z = r.ReadSingle(), radius = r.ReadSingle();
                    string acceptedBy = PilotText(r.ReadString());
                    ObjectiveTasking tasking = ReadTasking(r);
                    SortieLink link = ReadLink(r);
                    if (!float.IsFinite(progress) || !float.IsFinite(remaining) || progress < 0f || progress > 1f ||
                        remaining < 0f || remaining > 1200f || money < 0 || money > 100000 || xp < 0 || xp > 10000 ||
                        !float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z) || !float.IsFinite(radius) || radius < 0f || radius > 1500f ||
                        (offered && active) || (complete && (offered || active)) || (marker && !offered && !active) ||
                        !ValidTasking(tasking, offered, active, complete, marker))
                        throw new InvalidOperationException("Invalid operations snapshot values.");
                    snapshot.Cards[i] = new SecondaryObjectiveView(id, title, description, target, status, reward,
                        progress, remaining, money, xp, complete, offered, active, marker, x, z, radius, acceptedBy, tasking, link, y);
                }
                return snapshot;
            }));
        }

        private static void WriteTasking(NetworkWriter writer, ObjectiveTasking tasking)
        {
            writer.WriteByte(tasking == null ? (byte)0 : (byte)1);
            if (tasking == null) return;
            writer.WriteByte((byte)tasking.Family); writer.WriteByte((byte)tasking.Asset);
            writer.WriteByte((byte)tasking.Contact); writer.WriteByte((byte)tasking.Lifecycle);
            writer.WriteSingle(tasking.ContactAgeSeconds);
            writer.WriteString(Text(tasking.NextAction)); writer.WriteString(Text(tasking.Blocker)); writer.WriteString(Text(tasking.Effect));
            writer.WriteString(Text(tasking.AbortConsequence)); writer.WriteByte((byte)tasking.Allegiance);
            writer.WritePackedInt32(tasking.SubjectId);
            if (tasking.Phases.Length > 3) throw new InvalidOperationException("Operations tasking exceeds phase limit.");
            writer.WriteByte((byte)tasking.Phases.Length);
            for (int i = 0; i < tasking.Phases.Length; i++)
            {
                ObjectivePhase phase = tasking.Phases[i];
                writer.WriteByte(phase.Id); writer.WriteString(Text(phase.Title)); writer.WriteString(Text(phase.Condition));
                writer.WriteByte((byte)phase.Status); writer.WriteSingle(phase.Progress);
            }
        }

        private static ObjectiveTasking ReadTasking(NetworkReader reader)
        {
            byte present = reader.ReadByte();
            if (present == 0) return null;
            if (present != 1) throw new InvalidOperationException("Invalid operations tasking presence.");
            var family = (ObjectiveFamily)reader.ReadByte(); var asset = (ObjectiveAsset)reader.ReadByte();
            var contact = (ObjectiveContact)reader.ReadByte(); var lifecycle = (ObjectiveLifecycle)reader.ReadByte();
            float age = reader.ReadSingle();
            string action = Text(reader.ReadString()), blocker = Text(reader.ReadString()), effect = Text(reader.ReadString());
            string abort = Text(reader.ReadString()); var allegiance = (ObjectiveAllegiance)reader.ReadByte();
            int subject = reader.ReadPackedInt32();
            int count = reader.ReadByte();
            if (count > 3) throw new InvalidOperationException("Operations tasking exceeds phase limit.");
            var phases = new ObjectivePhase[count];
            for (int i = 0; i < count; i++)
                phases[i] = new ObjectivePhase(reader.ReadByte(), Text(reader.ReadString()), Text(reader.ReadString()),
                    (ObjectivePhaseStatus)reader.ReadByte(), reader.ReadSingle());
            return new ObjectiveTasking(family, asset, contact, age, action, blocker, effect, phases, lifecycle, abort, allegiance, subject);
        }

        private static void WriteLink(NetworkWriter writer, SortieLink link)
        {
            writer.WriteByte(link == null ? (byte)0 : (byte)1);
            if (link == null) return;
            writer.WritePackedInt32(link.OperationId); writer.WriteByte((byte)link.Role);
            writer.WriteString(NetText.Clip(link.Place, SortieLink.MaximumPlace));
            writer.WriteByte((byte)((link.OperationLive ? 1 : 0) | (link.SiteKnown ? 2 : 0) | (link.WingCounts ? 4 : 0)));
            writer.WriteSingle(link.X); writer.WriteSingle(link.Z); writer.WriteSingle(link.Radius);
        }

        private static SortieLink ReadLink(NetworkReader reader)
        {
            byte present = reader.ReadByte();
            if (present == 0) return null;
            if (present != 1) throw new InvalidOperationException("Invalid operations link presence.");
            int operation = reader.ReadPackedInt32();
            byte role = reader.ReadByte();
            string place = NetText.Clip(reader.ReadString(), SortieLink.MaximumPlace);
            byte flags = reader.ReadByte();
            float x = reader.ReadSingle(), z = reader.ReadSingle(), radius = reader.ReadSingle();
            bool live = (flags & 1) != 0, known = (flags & 2) != 0, wing = (flags & 4) != 0;
            if (operation < 0 || operation > MaximumOperationId || role > (byte)FocusRole.Recon || flags > 7 ||
                operation == 0 && (role != 0 || place.Length != 0 || live) ||
                known && (!float.IsFinite(x) || !float.IsFinite(z) || !(radius >= 0f && radius <= SortieLink.MaximumRadius)) ||
                !known && (x != 0f || z != 0f || radius != 0f))
                throw new InvalidOperationException("Invalid operations link values.");
            return new SortieLink(operation, (FocusRole)role, place, live, known, x, z, radius, wing);
        }

        private static bool ValidTasking(ObjectiveTasking tasking, bool offered, bool active, bool complete, bool marker)
        {
            if (tasking == null) return true;
            if (tasking.SubjectId < -1 || tasking.SubjectId > MaximumSubjectId ||
                tasking.Family > ObjectiveFamily.Logistics || tasking.Asset > ObjectiveAsset.Site ||
                tasking.Contact > ObjectiveContact.Lost || tasking.Lifecycle > ObjectiveLifecycle.Cancelled ||
                tasking.Allegiance > ObjectiveAllegiance.Neutral ||
                !float.IsFinite(tasking.ContactAgeSeconds) || tasking.ContactAgeSeconds < -1f || tasking.ContactAgeSeconds > 30f ||
                tasking.ContactAgeSeconds < 0f && tasking.ContactAgeSeconds != -1f ||
                tasking.Phases.Length < 1 || tasking.Phases.Length > 3 ||
                (tasking.Lifecycle == ObjectiveLifecycle.Offered) != offered ||
                (tasking.Lifecycle == ObjectiveLifecycle.Active) != active ||
                (tasking.Lifecycle == ObjectiveLifecycle.Completed) != complete ||
                marker != (tasking.Contact == ObjectiveContact.Fixed || tasking.Contact == ObjectiveContact.Known ||
                    tasking.Contact == ObjectiveContact.LastKnown)) return false;
            int current = 0;
            var ids = new HashSet<byte>();
            for (int i = 0; i < tasking.Phases.Length; i++)
            {
                ObjectivePhase phase = tasking.Phases[i];
                if (phase == null || !ids.Add(phase.Id) || phase.Status > ObjectivePhaseStatus.Done ||
                    !float.IsFinite(phase.Progress) || phase.Progress < 0f || phase.Progress > 1f ||
                    complete && phase.Status != ObjectivePhaseStatus.Done) return false;
                if (phase.Status == ObjectivePhaseStatus.Current) current++;
            }
            return current == (active ? 1 : 0);
        }
    }
}
