using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Support.Domain.Cyber;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Sof;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Networking;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal sealed class SpaceNetHost
    {
        private const float PollWallSeconds = .25f;

        private readonly SupportManager manager;
        private readonly SpaceService space;
        private readonly SupportNet net;
        private readonly SpaceCommandHost commands;
        private readonly SpaceSubscriptions subs;
        private readonly SpaceFeedState scratch = new SpaceFeedState();
        private readonly StateFeed<CyberStateData> cyberFeed;
        private readonly StateFeed<SofStateData> sofFeed;
        private readonly StateFeed<OpsStateData> opsFeed;
        private readonly StateFeed<FrontStateData> frontFeed;
        private readonly IStateFeed[] feeds;
        private int cyberRound;
        private readonly HashSet<ulong> rosterIds = new HashSet<ulong>();
        private readonly List<SpaceContact> reveals = new List<SpaceContact>(SpaceContacts.MaxReveals);
        private readonly List<SpaceMark> marks = new List<SpaceMark>(SpaceContacts.MaxMarks);
        private readonly List<TaskedPostInfo> posts = new List<TaskedPostInfo>(TaskedBoard.MaxCalls);
        private Player current;
        private FactionHQ resolving;
        private readonly List<Player> roster = new List<Player>(SpaceContacts.MaxPlayers);
        private float nextPoll, nextWarning;

        public SpaceNetHost(SupportManager manager, SpaceService space, SupportNet net)
        {
            this.manager = manager; this.space = space; this.net = net;
            commands = new SpaceCommandHost(SupportNet.ProtocolVersion, this);
            subs = new SpaceSubscriptions(SupportNet.ProtocolVersion);

            cyberFeed = new StateFeed<CyberStateData>(this, "Cyber",
                () => manager.Cyber != null && manager.Settings != null && manager.Settings.CyberEnabled.Value,
                (p, d) => manager.Cyber.FillState(p, d, cyberRound),
                (p, d) => net.SendFactionState(p, d, manager.CyberFeed, new CyberStateMessage { Data = d }));
            sofFeed = new StateFeed<SofStateData>(this, "Sof", () => manager.Sof != null,
                (p, d) => manager.Sof.FillState(p, d),
                (p, d) => net.SendFactionState(p, d, manager.SofFeed, new SofStateMessage { Data = d }));
            opsFeed = new StateFeed<OpsStateData>(this, "Ops", () => manager.Ops != null,
                (p, d) => manager.Ops.FillState(p, d),
                (p, d) => net.SendFactionState(p, d, manager.OpsFeed, new OpsStateMessage { Data = d }));
            frontFeed = new StateFeed<FrontStateData>(this, "Fronts", () => manager.Fronts != null && manager.Fronts.Running,
                (p, d) => manager.Fronts.FillState(p, d),
                (p, d) => { if (d.Protocol == SupportNet.ProtocolVersion) net.SendFactionState(p, d, manager.FrontFeed, new FrontStateMessage { Data = d }); });
            feeds = new IStateFeed[] { cyberFeed, sofFeed, opsFeed, frontFeed };
            Salt = NewSalt();
        }

        private static ulong NewSalt()
        {
            var bytes = new byte[8];
            using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create()) rng.GetBytes(bytes);
            return BitConverter.ToUInt64(bytes, 0);
        }

        public ulong Salt { get; private set; }

        public void ResetForScene()
        {
            commands.ResetForScene();
            subs.Clear();
            for (int i = 0; i < feeds.Length; i++) feeds[i].Clear();
            nextPoll = 0f;
            Salt = NewSalt();
        }

        public void Receive(Player player, in SpaceCommand command)
        {
            if (!GameAccess.IsServer() || player == null || player.HQ == null || command.Protocol != SupportNet.ProtocolVersion ||
                command.Kind == SpaceCommandKind.None) return;
            ulong id = PlayerIdentity.Of(player);
            if (id == PlayerIdentity.None) return;
            float wall = Time.unscaledTime;
            float now = SupportManager.MissionNow();
            current = player; resolving = null;
            try
            {
                if (subs.Ensure(id)) commands.Cache.Forget(id);
                switch (command.Kind)
                {
                    case SpaceCommandKind.OpenFeed:

                        if (commands.Admit(id, wall) && subs.OpenFeed(id, wall)) Poll(player, now, wall);
                        break;
                    case SpaceCommandKind.FeedActivity:

                        if (commands.Admit(id, wall)) subs.Touch(id, wall);
                        break;
                    case SpaceCommandKind.CloseFeed:
                        if (commands.Admit(id, wall)) { subs.CloseFeed(id); Poll(player, now, wall); }
                        break;
                    case SpaceCommandKind.CyberSync:

                        if (commands.Admit(id, wall)) cyberFeed.Subs.Resync(id);
                        break;
                    case SpaceCommandKind.SofSync:

                        if (commands.Admit(id, wall)) sofFeed.Subs.Resync(id);
                        break;
                    case SpaceCommandKind.FrontSync:

                        if (commands.Admit(id, wall)) frontFeed.Subs.Resync(id);
                        break;
                    case SpaceCommandKind.OpSync:

                        if (commands.Admit(id, wall)) opsFeed.Subs.Resync(id);
                        break;
                    default:
                        if (commands.Handle(id, command, space != null ? space.Generation : 0, wall, out SpaceReply reply))
                            net.SendSpaceReply(player, reply);
                        break;
                }
            }
            catch (Exception e) { Plugin.Logger?.LogWarning("[Support.Space] Command " + command.Kind + " failed: " + e.Message); }
            finally { current = null; }
        }

        public void OnTaskedResolved(FactionHQ owner, ulong playerId, int requestId, TaskedResult result)
        {
            Player player = manager.FindTaskedPlayer(owner, playerId);
            resolving = owner;
            try
            {
                SpaceReply reply = commands.Resolved(playerId, space != null ? space.Generation : 0, requestId, result);
                if (player != null) net.SendSpaceReply(player, reply);
            }
            finally { resolving = null; }
        }

        public void Tick()
        {
            float wall = Time.unscaledTime;
            if (wall < nextPoll) return;
            nextPoll = wall + PollWallSeconds;
            float now = SupportManager.MissionNow();
            if (!SpaceRules.MissionTime(now)) return;
            var hqs = FactionRegistry.GetAllHQs();
            if (hqs == null) return;
            subs.BeginRound();
            rosterIds.Clear();
            if (++cyberRound == int.MaxValue) cyberRound = 1;
            foreach (FactionHQ hq in hqs)
            {
                List<Player> players = hq != null ? hq.GetPlayers(false) : null;
                if (players == null) continue;

                roster.Clear();
                for (int i = 0; i < players.Count && roster.Count < roster.Capacity; i++) roster.Add(players[i]);
                for (int i = 0; i < roster.Count; i++)
                {
                    Poll(roster[i], now, wall);
                    for (int k = 0; k < feeds.Length; k++) feeds[k].Poll(roster[i], now, wall);
                }
            }
            subs.EndRound();
            for (int i = 0; i < feeds.Length; i++) feeds[i].Prune(rosterIds);
        }

        private interface IStateFeed
        {
            void Poll(Player player, float now, float wall);
            void Clear();
            void Prune(HashSet<ulong> keep);
        }

        private sealed class StateFeed<T> : IStateFeed where T : FactionStateData<T>, new()
        {
            public readonly FactionSubscriptions<T> Subs = new FactionSubscriptions<T>();
            private readonly T scratch = new T();
            private readonly SpaceNetHost host;
            private readonly string tag;
            private readonly Func<bool> ready;
            private readonly Action<Player, T> fill, send;

            public StateFeed(SpaceNetHost host, string tag, Func<bool> ready, Action<Player, T> fill, Action<Player, T> send)
            {
                this.host = host; this.tag = tag; this.ready = ready; this.fill = fill; this.send = send;
            }

            public void Clear() => Subs.Clear();
            public void Prune(HashSet<ulong> keep) => Subs.Prune(keep);

            public void Poll(Player player, float now, float wall)
            {
                if (player == null || player.HQ == null || !ready()) return;
                ulong id = PlayerIdentity.Of(player);
                if (id == PlayerIdentity.None) return;
                host.rosterIds.Add(id);
                try
                {
                    scratch.Protocol = SupportNet.ProtocolVersion;
                    fill(player, scratch);
                    Subs.Epoch = host.manager.SceneEpoch;
                    T next = Subs.Next(id, host.manager.FactionKeyOf(player.HQ), scratch, now, wall);
                    if (next != null) send(player, next);
                }
                catch (Exception e)
                {
                    if (Time.unscaledTime >= host.nextWarning)
                    {
                        host.nextWarning = Time.unscaledTime + 10f;
                        Plugin.Logger?.LogWarning("[Support." + tag + "] Mirror send failed: " + e.Message);
                    }
                }
            }
        }

        private void Poll(Player player, float now, float wall)
        {
            if (player == null || player.HQ == null) return;
            ulong id = PlayerIdentity.Of(player);
            if (id == PlayerIdentity.None) return;
            if (subs.Ensure(id)) commands.Cache.Forget(id);
            subs.Keep(id);
            if (!subs.Due(id, wall)) return;
            try
            {
                bool feeding = subs.IsFeeding(id, wall);
                space.FillFeed(player, feeding, scratch, reveals, marks, posts);
                subs.Epoch = manager.SceneEpoch;
                SpaceStateData message = subs.Next(id, manager.FactionKeyOf(player.HQ), scratch, now, wall);

                for (SpaceStateData part = message; part != null; part = part.Follow) net.SendSpaceState(player, part);
            }
            catch (Exception e)
            {
                if (Time.unscaledTime >= nextWarning)
                {
                    nextWarning = Time.unscaledTime + 10f;
                    Plugin.Logger?.LogWarning("[Support.Space] Mirror send failed: " + e.Message);
                }
            }
        }

        public float Now => SupportManager.MissionNow();

        public MarkVerdict Mark(ulong player, int contactId) =>
            Is(player) ? manager.ConfirmSpaceMark(current, contactId) : MarkVerdict.NoContact;

        public TaskedResult Send(ulong player, int requestId, int[] markIds) =>
            Is(player) ? manager.SendTasked(current, markIds, requestId) : new TaskedResult(TaskedOutcome.Unavailable, 0, requestId);

        public TaskedResult OrbitalIntel(ulong player, int requestId, int contactId) =>
            Is(player) ? manager.SendOrbitalIntel(current, requestId, contactId) : new TaskedResult(TaskedOutcome.Unavailable, 0, requestId);

        public TaskedResult Claim(ulong player, int requestId, int postId) =>
            Is(player) ? manager.ClaimTasked(current, postId, requestId, false) : new TaskedResult(TaskedOutcome.Unavailable, postId, requestId);

        public bool TryTaskedResult(ulong player, int requestId, out TaskedResult result)
        {
            result = default;
            return Is(player) && manager.TryTaskedResult(current, requestId, out result);
        }

        public string Claimant(int callId)
        {
            FactionHQ owner = resolving != null ? resolving : current?.HQ;
            return owner != null && space.TryHolder(owner, callId, out ulong pilot) ? manager.PlayerLabel(owner, pilot) : "";
        }

        public CyberResult Cyber(ulong player, SpaceCommandKind kind, int target) =>
            Is(player) && manager.Cyber != null ? manager.Cyber.Verb(current, kind == SpaceCommandKind.CyberHop ? CyberVerb.Hop : kind == SpaceCommandKind.CyberBurn ? CyberVerb.Burn :
                kind == SpaceCommandKind.CyberPurge ? CyberVerb.Purge : CyberVerb.Drop, target)
                : new CyberResult(CyberOutcome.Unavailable);

        public SofResult Sof(ulong player, in SpaceCommand command) =>
            Is(player) && manager.Sof != null ? manager.Sof.Verb(current, command) : new SofResult(SofOutcome.Unavailable);

        public OpResult Ops(ulong player, in SpaceCommand command) =>
            Is(player) && manager.Ops != null ? manager.Ops.Verb(current, command) : new OpResult(OpOutcome.Unavailable);

        public FrontResult Front(ulong player, in SpaceCommand command) =>
            Is(player) && manager.Fronts != null ? manager.Fronts.Verb(current, command) : new FrontResult(FrontOutcome.Unavailable);

        private bool Is(ulong player) => current != null && PlayerIdentity.Of(current) == player;
    }
}
