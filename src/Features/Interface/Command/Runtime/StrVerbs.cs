using System;
using NuclearOption.Networking;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.Command.Domain;

namespace BoscaliSummer.Features.Command.Runtime
{
    internal sealed class StrVerbs : IStrVerbs
    {
        private readonly StrViewHub hub;

        public StrVerbs(StrViewHub owner) { hub = owner; }

        public bool Pick(int proposalId, int revision) => ModuleServices.TryGet(out ITheaterWarView war) && war.RequestPick(proposalId, revision);

        public bool Cancel(int operationId, int revision) => ModuleServices.TryGet(out ITheaterWarView war) && war.RequestCancel(operationId, revision);

        public bool Posture(TheaterWarPosture posture) => ModuleServices.TryGet(out ITheaterWarView war) && war.RequestPosture(posture);

        public void Accept(int contractId)
        {
            if (ModuleServices.TryGet(out ISecondaryObjectivesView sorties)) sorties.RequestAccept(contractId);
        }

        public bool BuyConvoy(int index)
        {
            if (!GameManager.GetLocalPlayer<Player>(out Player player) || player == null || player.HQ == null || player.HQ.faction == null ||
                !player.HQ.faction.TryGetConvoyGroup(index, out Faction.ConvoyGroup group)) return false;
            player.CmdPurchaseConvoy(index);
            hub.NoteBought(index, group.coolDown);
            return true;
        }

        public bool Donate(float amount)
        {
            if (!(amount > 0f) || float.IsInfinity(amount) || !GameManager.GetLocalPlayer<Player>(out Player player) || player == null || player.HQ == null) return false;
            player.CmdDonateFactionFunds(Math.Min(amount, player.Allocation));
            hub.NoteDonated();
            return true;
        }
    }
}
