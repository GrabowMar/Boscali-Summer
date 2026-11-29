using System;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Networking;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal sealed partial class SupportManager
    {
        private const float FeedKeepSeconds = 8f, ResyncSeconds = 1f;

        private readonly SpaceFeedMirror spaceMirror = new SpaceFeedMirror();
        private SpaceNetHost spaceNet;
        private readonly SpaceReplyQueue inProcessReplies = new SpaceReplyQueue();

        private int spaceRequestId = NewSessionSeed(), mirrorFaction;
        private bool spaceFeedWanted;
        private float nextFeedKeep, nextResync;

        private static int NewSessionSeed() => new System.Random(Guid.NewGuid().GetHashCode()).Next(1, int.MaxValue / 2);

        internal SpaceNetHost SpaceNet => spaceNet;

        internal SpaceFeedMirror SpaceMirror => spaceMirror;

        internal bool SpaceFeedWanted => spaceFeedWanted;

        internal event Action<SpaceReply> SpaceReplied;

        private static readonly System.Collections.Generic.Dictionary<FactionHQ, uint> wireIds = new System.Collections.Generic.Dictionary<FactionHQ, uint>(4);

        internal static uint FactionWireOf(FactionHQ hq)
        {
            if (hq == null) return 0u;
            if (wireIds.TryGetValue(hq, out uint known)) return known;
            uint id = FactionIdentity.Of(FactionKey(hq));
            if (hq.faction != null && !string.IsNullOrEmpty(hq.faction.factionName))
            {
                if (wireIds.Count >= 16) wireIds.Clear();
                wireIds[hq] = id;
            }
            return id;
        }

        internal int FactionKeyOf(FactionHQ hq) => unchecked((int)FactionWireOf(hq));

        internal static uint LocalFactionWire() => GameManager.GetLocalPlayer<Player>(out Player local) && local != null ? FactionWireOf(local.HQ) : 0u;

        internal ushort SceneEpoch => (ushort)(1 + sceneGeneration % 65535);

        internal Player FindTaskedPlayer(FactionHQ owner, ulong id) => FindPlayer(owner, id);

        internal string PlayerLabel(FactionHQ owner, ulong id)
        {
            if (id == SpaceContacts.WatchOfficerId) return "OVERLORD";
            Player player = FindPlayer(owner, id);
            if (player == null) return "";
            try { return SpaceWire.Clean(player.GetDisplayName(PlayerNameContext.ChatOrLeaderboard), SpaceReply.MaxClaimant); }
            catch (Exception) { return ""; }
        }

        internal TaskedOutcome TaskedGate(Player viewer, out int detail)
        {
            detail = 0;
            if (viewer == null || viewer.HQ == null) return TaskedOutcome.Unavailable;
            return AuthorizeTasked(viewer.HQ, PlayerIdentity.Of(viewer), SupportActionId.Artillery, true, out _, out _, out detail);
        }

        internal bool HasSpaceBird(FactionHQ owner, BirdKind bird)
        {
            if (owner == null) return false;
            if (GameAccess.IsServer()) return TryGetSpaceStateCoarse(owner, out SpaceState state) && state.HasBird(bird);
            return spaceMirror.Known && spaceMirror.State.Active && GameManager.GetLocalPlayer<Player>(out Player local) &&
                local != null && ReferenceEquals(local.HQ, owner) && (byte)bird < SpaceRules.BirdCount && opsMirror.BirdUp(bird, MissionNow());
        }

        internal bool TryGetSpaceFamily(FactionHQ owner, out SpaceFamilyState family)
        {
            family = SpaceFamilyState.Dark;
            if (owner == null) return false;
            if (GameAccess.IsServer())
            {
                if (!TryGetSpaceStateCoarse(owner, out SpaceState state)) return false;
                family = state.Family(MissionNow());
                return true;
            }
            if (!spaceMirror.Known || !spaceMirror.State.Active || !GameManager.GetLocalPlayer<Player>(out Player local) ||
                local == null || !ReferenceEquals(local.HQ, owner)) return false;
            family = spaceMirror.State.Family;
            return true;
        }

        internal void ReceiveSpaceState(SpaceStateData data)
        {
            if (data == null || data.Protocol != SupportNet.ProtocolVersion) return;
            float now = MissionNow();
            if (!spaceMirror.Apply(data, SupportNet.ProtocolVersion, now, LocalFactionWire()) && logger != null && data.Generation > spaceMirror.Generation)
                logger.LogWarning("[Support.Space] Ignored a SPACE update the mirror could not place (generation " + data.Generation + ").");
        }

        internal void ReceiveSpaceReply(SpaceReply reply)
        {
            if (reply.Protocol != SupportNet.ProtocolVersion || reply.Kind == SpaceCommandKind.None) return;
            try { SpaceReplied?.Invoke(reply); }
            catch (Exception e) { logger?.LogError(e); }
        }

        internal void QueueSpaceReply(SpaceReply reply)
        {
            if (!inProcessReplies.Enqueue(reply)) logger?.LogWarning("[Support.Space] In-process reply queue full; a verdict was dropped.");
        }

        internal void OnSpaceLinked()
        {
            spaceMirror.ResetLink();
            cyberMirror.ResetLink();
            sofMirror.ResetLink();
            opsMirror.ResetLink();
            frontMirror.ResetLink();
            ResetSpaceMirror();
        }

        private void ResetSpaceMirror()
        {
            spaceMirror.Reset();
            cyberMirror.Reset();
            sofMirror.Reset();
            opsMirror.Reset();
            frontMirror.Reset();
            inProcessReplies.Clear();
            spaceFeedWanted = false;
            mirrorFaction = 0;
            nextFeedKeep = nextResync = 0f;
        }

        private void UpdateSpaceMirror()
        {
            while (inProcessReplies.TryDequeue(out SpaceReply queued)) ReceiveSpaceReply(queued);
            int key = unchecked((int)LocalFactionWire());
            if (key != mirrorFaction)
            {
                if (mirrorFaction != 0) { spaceMirror.Reset(); cyberMirror.Reset(); sofMirror.Reset(); opsMirror.Reset(); frontMirror.Reset(); }
                mirrorFaction = key;
            }
            if (network == null) return;
            CyberFeed.Update(network);
            SofFeed.Update(network);
            OpsFeed.Want(key != 0);
            OpsFeed.Update(network);
            FrontFeed.Want(key != 0);
            FrontFeed.Update(network);
            Visuals.OpsFlightVisuals.Tick(opsMirror, MissionNow());
            Visuals.FrontEffectVisuals.Tick(opsMirror, MissionNow());
            float t = Time.unscaledTime;
            if (spaceMirror.NeedsFull && t >= nextResync)
            {
                nextResync = t + ResyncSeconds;
                if (spaceFeedWanted) nextFeedKeep = t + FeedKeepSeconds;
                network.RequestSpace(new SpaceCommand(SupportNet.ProtocolVersion,
                    spaceFeedWanted ? SpaceCommandKind.OpenFeed : SpaceCommandKind.FeedActivity, 0));
                return;
            }
            if (!spaceFeedWanted) return;
            bool rowsMissing = spaceMirror.Known && spaceMirror.State.Active && !spaceMirror.State.Feed;
            if (rowsMissing && t >= nextResync)
            {
                nextResync = t + ResyncSeconds; nextFeedKeep = t + FeedKeepSeconds;
                network.RequestSpace(new SpaceCommand(SupportNet.ProtocolVersion, SpaceCommandKind.OpenFeed, 0));
            }
            else if (t >= nextFeedKeep)
            {
                nextFeedKeep = t + FeedKeepSeconds;
                network.RequestSpace(new SpaceCommand(SupportNet.ProtocolVersion, SpaceCommandKind.FeedActivity, 0));
            }
        }

        private int NextSpaceRequestId() => spaceRequestId = spaceRequestId == int.MaxValue ? 1 : spaceRequestId + 1;

        internal void SpaceOpenFeed()
        {
            spaceFeedWanted = true;
            nextFeedKeep = Time.unscaledTime + FeedKeepSeconds;
            if (network != null) network.RequestSpace(new SpaceCommand(SupportNet.ProtocolVersion, SpaceCommandKind.OpenFeed, 0));
        }

        internal void SpaceCloseFeed()
        {
            spaceFeedWanted = false;
            if (network != null) network.RequestSpace(new SpaceCommand(SupportNet.ProtocolVersion, SpaceCommandKind.CloseFeed, 0));
        }

        internal void SpaceFeedActivity()
        {
            if (!spaceFeedWanted) return;
            nextFeedKeep = Time.unscaledTime + FeedKeepSeconds;
            if (network != null) network.RequestSpace(new SpaceCommand(SupportNet.ProtocolVersion, SpaceCommandKind.FeedActivity, 0));
        }

        internal int SpaceMark(int contactId) =>
            SendSpace(SpaceCommandKind.Mark, contactId, null);

        internal int SpaceSend(int[] markIds) =>
            markIds == null || markIds.Length == 0 || markIds.Length > SpaceCommand.MaxIds ? 0 : SendSpace(SpaceCommandKind.SendTasked, 0, markIds);

        internal int SpaceSendOrbitalIntel(int contactId) => contactId > 0 ? SendSpace(SpaceCommandKind.SendOrbitalIntel, contactId, null) : 0;

        internal TaskedResult SendOrbitalIntel(Player player, int requestId, int contactId) =>
            space != null ? space.SendOrbitalIntel(player, requestId, contactId) : new TaskedResult(TaskedOutcome.Unavailable, 0, requestId);

        internal int SpaceClaim(int postId) =>
            SendSpace(SpaceCommandKind.ClaimTasked, postId, null);

        private int SendSpace(SpaceCommandKind kind, int target, int[] ids)
        {
            if (network == null) return 0;
            int id = NextSpaceRequestId();
            return network.RequestSpace(new SpaceCommand(SupportNet.ProtocolVersion, kind, id, target, ids)) ? id : 0;
        }
    }
}
