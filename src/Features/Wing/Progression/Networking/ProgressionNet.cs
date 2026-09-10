using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Net;
using BoscaliSummer.Features.Progression.Domain;
using BoscaliSummer.Features.Progression.Runtime;

namespace BoscaliSummer.Features.Progression.Networking
{
    [NetworkMessage]
    internal struct ProgressionSubmit
    {
        public byte Protocol;
        public byte Perk;
        public uint Scene, Token;
        public int Generation;
    }

    [NetworkMessage]
    internal struct ProgressionSnapshot
    {
        public const byte Snapshot = 0;
        public const byte Unlocked = 1;
        public const byte Denied = 2;

        public byte Protocol;
        public uint PerkMask;
        public int Score;
        public byte EarnedPoints;
        public byte Rank;
        public byte Result;
        public int Generation;
        public uint Scene, Token;
        public int ScorePerPoint;
        public byte MaximumPoints;
        public uint PlaneId;
        public byte EngineMap;
    }

    [NetworkMessage]
    internal struct PlaneTuneRequest
    {
        public byte Protocol;
        public uint AircraftId;
        public byte Mode;
    }

    [NetworkMessage]
    internal struct PlaneTuneState
    {
        public byte Protocol;
        public uint AircraftId;
        public byte Mode;
        public byte Accepted;
    }

    [NetworkMessage]
    internal struct CrestSubmit
    {
        public byte Protocol;
        public byte Shape, Division, Charge, Accent, Field, Second, Ink, Number;
        public byte Paint;
    }

    [NetworkMessage]
    internal struct CrestState
    {
        public byte Protocol;
        public ulong Owner;
        public byte Shape, Division, Charge, Accent, Field, Second, Ink, Number;
        public byte Paint;
    }

    internal sealed class ProgressionNet : MonoBehaviour
    {
        internal const byte ProtocolVersion = 8;

        internal const byte QueryOnly = byte.MaxValue;

        private const float QueryInterval = 1f;
        private const float IntentInterval = 0.25f;
        private const int MaximumSenders = 64;

        private const float CrestHostInterval = 2f;
        private const float CrestPublishInterval = 2.5f;
        private const int MaximumGreeted = 64;

        private ProgressionManager manager;
        private HandlerSlot serverSlot, clientSlot;
        private HandlerSlot ServerHandlers => serverSlot ??=
            HandlerSlot.Of<ProgressionSubmit, PlaneTuneRequest, CrestSubmit>(ReceiveSubmit, ReceivePlaneTune, ReceiveCrestSubmit);
        private HandlerSlot ClientHandlers => clientSlot ??=
            HandlerSlot.Of<ProgressionSnapshot, PlaneTuneState, CrestState>(ReceiveSnapshot, ReceivePlaneTuneState, ReceiveCrestState);
        private float nextRegistration;
        private uint scene, token;
        private ulong requestedPlayer;
        private FactionHQ requestedHq;
        private readonly System.Collections.Generic.Dictionary<ulong, float> lastTuneChange =
            new System.Collections.Generic.Dictionary<ulong, float>();
        private readonly System.Collections.Generic.Dictionary<uint, byte> tunes =
            new System.Collections.Generic.Dictionary<uint, byte>();
        private readonly SenderThrottle nextQuery = new SenderThrottle(MaximumSenders);
        private readonly SenderThrottle nextIntent = new SenderThrottle(MaximumSenders);

        internal readonly CrestBoard Crests = new CrestBoard();
        private readonly SenderThrottle nextCrest = new SenderThrottle(MaximumSenders);

        private readonly System.Collections.Generic.HashSet<INetworkPlayer> greeted =
            new System.Collections.Generic.HashSet<INetworkPlayer>();
        private readonly System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<ulong, CrestBoard.Entry>> replay =
            new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<ulong, CrestBoard.Entry>>(CrestBoard.Capacity);
        private bool crestPublished;
        private EmblemDesign publishedDesign;
        private EmblemPaint publishedPaint;
        private float nextCrestPublish;

        internal void ResetScene()
        {
            scene++; requestedPlayer = PlayerIdentity.None; requestedHq = null;
            lastTuneChange.Clear(); tunes.Clear(); nextQuery.Clear(); nextIntent.Clear();
            Crests.Clear(); nextCrest.Clear(); greeted.Clear(); crestPublished = false;
        }

        internal bool HasTunes => tunes.Count > 0;

        internal byte TuneFor(Aircraft aircraft) => aircraft != null &&
            tunes.TryGetValue(aircraft.persistentID.Id, out byte mode) ? mode : (byte)0;

        internal void AcceptSnapshotTune(uint aircraftId, byte mode)
        {
            if (aircraftId == 0 || !PlaneEngineMap.IsDefined(mode)) return;
            if (tunes.Count >= 128 && !tunes.ContainsKey(aircraftId)) tunes.Clear();
            tunes[aircraftId] = mode;
        }

        public void Configure(ProgressionManager progression)
        {
            manager = progression;
            InstallSerializers();
        }

        private void Update()
        {
            if (Time.unscaledTime < nextRegistration) return;
            nextRegistration = Time.unscaledTime + 0.5f;
            NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
            if (network == null) return;

            if (network.Server != null && network.Server.Active && network.Server.MessageHandler != null)
                ServerHandlers.Swap(network.Server.MessageHandler);
            if (network.Client != null && network.Client.MessageHandler != null) ClientHandlers.Swap(network.Client.MessageHandler);
        }

        private void OnDestroy()
        {
            ServerHandlers.Release();
            ClientHandlers.Release();
        }

        internal void RequestPlaneTune(Aircraft aircraft, int mode)
        {
            if (aircraft == null || mode < 0 || mode > byte.MaxValue ||
                !PlaneEngineMap.IsDefined((byte)mode) ||
                !GameManager.GetLocalPlayer<Player>(out Player local) || local == null || local.Aircraft != aircraft) return;
            if (GameAccess.IsServer())
            {
                manager.ReportTune(ApplyPlaneTune(local, aircraft.persistentID.Id, (byte)mode),
                    aircraft.persistentID.Id);
                return;
            }
            NetworkClient client = Client();
            if (client != null && client.Active && client.IsConnected && client.Player != null && client.Player.IsAuthenticated)
                client.Send(new PlaneTuneRequest { Protocol = ProtocolVersion,
                    AircraftId = aircraft.persistentID.Id, Mode = (byte)mode });
        }

        private void ReceivePlaneTune(INetworkPlayer sender, PlaneTuneRequest request)
        {
            if (!GameAccess.IsServer() || request.Protocol != ProtocolVersion || sender == null ||
                !sender.IsAuthenticated || !sender.TryGetPlayer<Player>(out Player player) || player == null ||
                !Allow(nextIntent, PlayerIdentity.Of(player), IntentInterval)) return;
            if (!ApplyPlaneTune(player, request.AircraftId, request.Mode))
                sender.Send(new PlaneTuneState { Protocol = ProtocolVersion,
                    AircraftId = request.AircraftId, Mode = request.Mode, Accepted = 0 });
        }

        private bool ApplyPlaneTune(Player player, uint aircraftId, byte mode)
        {
            Aircraft aircraft = player != null ? player.Aircraft : null;
            if (aircraft == null || aircraft.persistentID.Id != aircraftId || aircraft.disabled ||
                !aircraft.IsLanded() || !PlaneEngineMap.IsDefined(mode)) return false;
            ulong owner = PlayerIdentity.Of(player);
            if (lastTuneChange.TryGetValue(owner, out float last) && Time.unscaledTime - last < 2f) return false;
            if (lastTuneChange.Count >= 128) lastTuneChange.Clear();
            lastTuneChange[owner] = Time.unscaledTime;
            if (tunes.Count >= 128 && !tunes.ContainsKey(aircraftId)) tunes.Clear();
            tunes[aircraftId] = mode;
            NetworkServer server = Server();
            if (server != null && server.Active)
                server.SendToAll(new PlaneTuneState { Protocol = ProtocolVersion,
                    AircraftId = aircraftId, Mode = mode, Accepted = 1 },
                    authenticatedOnly: true, excludeLocalPlayer: true);
            return true;
        }

        private void ReceivePlaneTuneState(INetworkPlayer _, PlaneTuneState applied)
        {
            if (GameAccess.IsServer() || applied.Protocol != ProtocolVersion) return;
            if (applied.Accepted == 0) { manager.ReportTune(false, applied.AircraftId); return; }
            if (!PlaneEngineMap.IsDefined(applied.Mode)) return;
            if (tunes.Count >= 128 && !tunes.ContainsKey(applied.AircraftId)) tunes.Clear();
            tunes[applied.AircraftId] = applied.Mode;
            var id = new PersistentID { Id = applied.AircraftId };
            UnitRegistry.TryGetUnit<Aircraft>(id, out Aircraft aircraft);
            if (aircraft != null && GameManager.GetLocalPlayer<Player>(out Player local) && local != null && local.Aircraft == aircraft)
                manager.ReportTune(true, applied.AircraftId);
        }

        internal void PublishCrest(EmblemDesign design, EmblemPaint paint)
        {
            if (paint == EmblemPaint.Off) design = EmblemDesign.Default;
            if (crestPublished && Time.unscaledTime < nextCrestPublish) return;
            if (!GameManager.GetLocalPlayer<Player>(out Player local) || local == null) return;
            ulong owner = PlayerIdentity.Of(local);
            if (owner == PlayerIdentity.None) return;

            bool same = crestPublished && design == publishedDesign && paint == publishedPaint;
            if (same && (GameAccess.IsServer() || (paint == EmblemPaint.Off ? !Crests.TryGet(owner, out _)
                    : Crests.TryGet(owner, out CrestBoard.Entry echo) && echo.Design == design && echo.Paint == paint))) return;
            if (GameAccess.IsServer())
                AcceptCrest(owner, design, paint);
            else
            {
                NetworkClient client = Client();
                if (client == null || !client.Active || !client.IsConnected || client.Player == null || !client.Player.IsAuthenticated)
                    return;
                client.Send(new CrestSubmit
                {
                    Protocol = ProtocolVersion, Paint = (byte)paint,
                    Shape = design.Shape, Division = design.Division, Charge = design.Charge, Accent = design.Accent,
                    Field = design.Field, Second = design.Second, Ink = design.Ink, Number = design.Number
                });
            }
            crestPublished = true; publishedDesign = design; publishedPaint = paint;
            nextCrestPublish = Time.unscaledTime + (same ? CrestPublishInterval * 4f : CrestPublishInterval);
        }

        private void AcceptCrest(ulong owner, EmblemDesign design, EmblemPaint paint)
        {
            if (!Crests.Set(owner, design, paint)) return;
            NetworkServer server = Server();
            if (server != null && server.Active)
                server.SendToAll(CrestStateOf(owner, design, paint), authenticatedOnly: true, excludeLocalPlayer: true);
        }

        private static NetworkClient Client()
        { NetworkManagerNuclearOption n = GameAccess.NetworkManagerOrNull; return n != null ? n.Client : null; }

        private static NetworkServer Server()
        { NetworkManagerNuclearOption n = GameAccess.NetworkManagerOrNull; return n != null ? n.Server : null; }

        private static CrestState CrestStateOf(ulong owner, EmblemDesign design, EmblemPaint paint) =>
            new CrestState
            {
                Protocol = ProtocolVersion, Owner = owner, Paint = (byte)paint,
                Shape = design.Shape, Division = design.Division, Charge = design.Charge, Accent = design.Accent,
                Field = design.Field, Second = design.Second, Ink = design.Ink, Number = design.Number
            };

        private void ReceiveCrestSubmit(INetworkPlayer sender, CrestSubmit submit)
        {
            if (!GameAccess.IsServer() || submit.Protocol != ProtocolVersion || sender == null || !sender.IsAuthenticated ||
                !sender.TryGetPlayer<Player>(out Player player) || player == null) return;

            ulong owner = PlayerIdentity.Of(player);
            if (owner == PlayerIdentity.None || !CrestBoard.TryDecode(submit.Shape, submit.Division, submit.Charge,
                    submit.Accent, submit.Field, submit.Second, submit.Ink, submit.Number, submit.Paint,
                    out EmblemDesign design, out EmblemPaint paint) ||
                !Allow(nextCrest, owner, CrestHostInterval)) return;
            AcceptCrest(owner, design, paint);

            if (greeted.Count >= MaximumGreeted) greeted.Clear();
            if (!greeted.Add(sender)) return;
            Crests.CopyTo(replay);
            for (int i = 0; i < replay.Count; i++)
                sender.Send(CrestStateOf(replay[i].Key, replay[i].Value.Design, replay[i].Value.Paint));
        }

        private void ReceiveCrestState(INetworkPlayer _, CrestState state)
        {
            if (GameAccess.IsServer() || state.Protocol != ProtocolVersion || state.Owner == PlayerIdentity.None ||
                !CrestBoard.TryDecode(state.Shape, state.Division, state.Charge, state.Accent, state.Field,
                    state.Second, state.Ink, state.Number, state.Paint, out EmblemDesign design, out EmblemPaint paint)) return;
            Crests.Set(state.Owner, design, paint);
        }

        public void Submit(byte perkId)
        {
            if (!GameManager.GetLocalPlayer<Player>(out Player local) || local == null)
            { manager.ReportOffline(); return; }
            if (GameAccess.IsServer())
            {
                manager.Apply(manager.Handle(local, perkId), PlayerIdentity.Of(local));
                return;
            }
            NetworkClient client = Client();
            if (client == null || !client.Active || !client.IsConnected || client.Player == null || !client.Player.IsAuthenticated)
            {
                manager.ReportOffline();
                return;
            }
            requestedPlayer = PlayerIdentity.Of(local); requestedHq = local.HQ;
            client.Send(new ProgressionSubmit { Protocol = ProtocolVersion, Perk = perkId,
                Scene = scene, Token = ++token, Generation = manager.Generation(local) });
        }

        private void ReceiveSubmit(INetworkPlayer sender, ProgressionSubmit submit)
        {
            if (!GameAccess.IsServer() || submit.Protocol != ProtocolVersion) return;
            if (sender == null || !sender.IsAuthenticated ||
                !sender.TryGetPlayer<Player>(out Player player) || player == null)
                return;
            if (submit.Perk != QueryOnly && !PerkCatalog.IsDefined(submit.Perk)) return;
            if (!Allow(submit.Perk == QueryOnly ? nextQuery : nextIntent, PlayerIdentity.Of(player),
                    submit.Perk == QueryOnly ? QueryInterval : IntentInterval)) return;
            bool oldCareer = submit.Perk != QueryOnly && submit.Generation != manager.Generation(player);
            ProgressionSnapshot snapshot = manager.Handle(player, oldCareer ? QueryOnly : submit.Perk);
            if (oldCareer) snapshot.Result = ProgressionSnapshot.Denied;
            snapshot.Scene = submit.Scene; snapshot.Token = submit.Token;
            sender.Send(snapshot);
        }

        private bool Allow(SenderThrottle limits, ulong id, float interval)
        {
            float now = Time.unscaledTime;
            nextQuery.Prune(now); nextIntent.Prune(now); nextCrest.Prune(now);
            return limits.Allow(id, now, interval);
        }

        private void ReceiveSnapshot(INetworkPlayer _, ProgressionSnapshot snapshot)
        {
            if (GameAccess.IsServer() || snapshot.Protocol != ProtocolVersion || snapshot.Scene != scene || snapshot.Token != token) return;
            ulong localId = GameManager.GetLocalPlayer<Player>(out Player local) && local != null
                ? PlayerIdentity.Of(local)
                : PlayerIdentity.None;
            if (localId == PlayerIdentity.None || localId != requestedPlayer || local.HQ != requestedHq) return;
            manager.Apply(snapshot, localId);
        }

        private static bool serializersInstalled;

        private static void InstallSerializers()
        {
            if (serializersInstalled) return;
            serializersInstalled = true;
            MirageSerializers.Install<ProgressionSubmit>((writer, value) =>
            {
                writer.WriteByte(value.Protocol);
                writer.WriteByte(value.Perk);
                writer.WritePackedUInt32(value.Scene); writer.WritePackedUInt32(value.Token); writer.WritePackedInt32(value.Generation);
            },

            reader =>
            {
                byte protocol = reader.ReadByte();
                if (protocol != ProtocolVersion) return new ProgressionSubmit { Protocol = protocol };
                return new ProgressionSubmit
                {
                    Protocol = protocol,
                    Perk = reader.ReadByte(), Scene = reader.ReadPackedUInt32(), Token = reader.ReadPackedUInt32(), Generation = reader.ReadPackedInt32()
                };
            });
            MirageSerializers.Install<ProgressionSnapshot>((writer, value) =>
            {
                writer.WriteByte(value.Protocol);
                writer.WritePackedUInt32(value.PerkMask);
                writer.WritePackedInt32(value.Score);
                writer.WriteByte(value.EarnedPoints);
                writer.WriteByte(value.Rank);
                writer.WriteByte(value.Result);
                writer.WritePackedInt32(value.Generation);
                writer.WritePackedUInt32(value.Scene); writer.WritePackedUInt32(value.Token);
                writer.WritePackedInt32(value.ScorePerPoint); writer.WriteByte(value.MaximumPoints);
                writer.WritePackedUInt32(value.PlaneId); writer.WriteByte(value.EngineMap);
            },
            reader =>
            {
                byte protocol = reader.ReadByte();
                if (protocol != ProtocolVersion) return new ProgressionSnapshot { Protocol = protocol };
                return new ProgressionSnapshot
                {
                    Protocol = protocol,
                    PerkMask = reader.ReadPackedUInt32(),
                    Score = reader.ReadPackedInt32(),
                    EarnedPoints = reader.ReadByte(),
                    Rank = reader.ReadByte(),
                    Result = reader.ReadByte(),
                    Generation = reader.ReadPackedInt32(), Scene = reader.ReadPackedUInt32(), Token = reader.ReadPackedUInt32(),
                    ScorePerPoint = reader.ReadPackedInt32(), MaximumPoints = reader.ReadByte(),
                    PlaneId = reader.ReadPackedUInt32(), EngineMap = reader.ReadByte()
                };
            });
            MirageSerializers.Install<PlaneTuneRequest>((writer, value) =>
            {
                writer.WriteByte(value.Protocol); writer.WritePackedUInt32(value.AircraftId); writer.WriteByte(value.Mode);
            },
            reader =>
            {
                byte protocol = reader.ReadByte();
                if (protocol != ProtocolVersion) return new PlaneTuneRequest { Protocol = protocol };
                return new PlaneTuneRequest { Protocol = protocol, AircraftId = reader.ReadPackedUInt32(), Mode = reader.ReadByte() };
            });
            MirageSerializers.Install<PlaneTuneState>((writer, value) =>
            {
                writer.WriteByte(value.Protocol); writer.WritePackedUInt32(value.AircraftId); writer.WriteByte(value.Mode);
                writer.WriteByte(value.Accepted);
            },
            reader =>
            {
                byte protocol = reader.ReadByte();
                if (protocol != ProtocolVersion) return new PlaneTuneState { Protocol = protocol };
                return new PlaneTuneState
                {
                    Protocol = protocol, AircraftId = reader.ReadPackedUInt32(), Mode = reader.ReadByte(),
                    Accepted = reader.ReadByte()
                };
            });
            MirageSerializers.Install<CrestSubmit>((writer, value) =>
            {
                writer.WriteByte(value.Protocol);
                writer.WriteByte(value.Shape); writer.WriteByte(value.Division); writer.WriteByte(value.Charge);
                writer.WriteByte(value.Accent); writer.WriteByte(value.Field); writer.WriteByte(value.Second);
                writer.WriteByte(value.Ink); writer.WriteByte(value.Number); writer.WriteByte(value.Paint);
            },
            reader =>
            {
                byte protocol = reader.ReadByte();
                if (protocol != ProtocolVersion) return new CrestSubmit { Protocol = protocol };
                return new CrestSubmit
                {
                    Protocol = protocol,
                    Shape = reader.ReadByte(), Division = reader.ReadByte(), Charge = reader.ReadByte(),
                    Accent = reader.ReadByte(), Field = reader.ReadByte(), Second = reader.ReadByte(),
                    Ink = reader.ReadByte(), Number = reader.ReadByte(), Paint = reader.ReadByte()
                };
            });
            MirageSerializers.Install<CrestState>((writer, value) =>
            {
                writer.WriteByte(value.Protocol); writer.WritePackedUInt64(value.Owner);
                writer.WriteByte(value.Shape); writer.WriteByte(value.Division); writer.WriteByte(value.Charge);
                writer.WriteByte(value.Accent); writer.WriteByte(value.Field); writer.WriteByte(value.Second);
                writer.WriteByte(value.Ink); writer.WriteByte(value.Number); writer.WriteByte(value.Paint);
            },
            reader =>
            {
                byte protocol = reader.ReadByte();
                if (protocol != ProtocolVersion) return new CrestState { Protocol = protocol };
                return new CrestState
                {
                    Protocol = protocol, Owner = reader.ReadPackedUInt64(),
                    Shape = reader.ReadByte(), Division = reader.ReadByte(), Charge = reader.ReadByte(),
                    Accent = reader.ReadByte(), Field = reader.ReadByte(), Second = reader.ReadByte(),
                    Ink = reader.ReadByte(), Number = reader.ReadByte(), Paint = reader.ReadByte()
                };
            });
        }
    }
}
