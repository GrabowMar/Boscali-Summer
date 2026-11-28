using System;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal sealed partial class SupportManager
    {
        internal TaskedOutcome AuthorizeCyberTasked(FactionHQ owner, ulong playerId, SupportActionId action, bool claiming,
            out int baselinePrice, out bool charge, out int detail)
        {
            baselinePrice = 0; charge = !BypassRequirements; detail = 0;
            if (!GameAccess.IsServer() || cyber == null || settings == null || !settings.CyberEnabled.Value || !cyber.HasCyber(owner) ||
                (playerId == SpaceContacts.WatchOfficerId && claiming) || !TaskedKinds.TryGet(action, out _)) return TaskedOutcome.Unavailable;
            Player player = playerId == SpaceContacts.WatchOfficerId ? null : FindPlayer(owner, playerId);
            if (playerId != SpaceContacts.WatchOfficerId && (player == null || player.HQ != owner)) return TaskedOutcome.Unavailable;
            if (!claiming) return TaskedOutcome.None;
            float now = MissionNow();
            if (!DisableCooldowns && ledger.IsCoolingDown(playerId, (byte)action, now, CooldownFor(player, action)))
            {
                detail = Mathf.CeilToInt(ledger.CooldownRemaining(playerId, (byte)action, now, CooldownFor(player, action)));
                return TaskedOutcome.Cooldown;
            }
            baselinePrice = 1;
            return TaskedOutcome.None;
        }

        internal ITaskedSlot ReserveCyberTasked(FactionHQ owner, out TaskedOutcome refusal)
        {
            refusal = cyber != null && cyber.HasCyber(owner) ? TaskedOutcome.None : TaskedOutcome.Unavailable;
            return refusal == TaskedOutcome.None ? new CyberSlot(cyber, owner) : null;
        }

        internal void LaunchCyberTasked(FactionHQ owner, TaskedLaunchJob job)
        {
            bool started;
            try { started = cyber != null && cyber.FirePackage(owner, job); }
            catch (Exception e) { logger.LogError(e); started = false; }
            if (!started) { job.ReportFailure(); return; }
            if (!job.ReportSpawn()) logger.LogWarning("[Support.Cyber] A package launch receipt was refused after its effect started.");
        }

        internal void CyberAssist(FactionHQ owner, ulong op, float amount)
        {
            if (op == SpaceContacts.WatchOfficerId) return;
            RefundAllocation(FindPlayer(owner, op), amount);
        }

        private sealed class CyberSlot : ITaskedSlot
        {
            private readonly CyberService service;
            private readonly FactionHQ owner;
            public CyberSlot(CyberService service, FactionHQ owner) { this.service = service; this.owner = owner; }
            public bool CanCommit() => service != null && service.HasCyber(owner);
            public bool Commit() => true;
            public void Cancel() { }
        }
    }
}
