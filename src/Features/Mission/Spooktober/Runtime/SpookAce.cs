using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Features.Spooktober.Domain;

namespace BoscaliSummer.Features.Spooktober.Runtime
{
    internal sealed class SpookAce : IFallenAce
    {
        public bool Alive => FallenAce.Alive;
        public string Summon() => SpookBosses.Spawn(SpookBoss.FallenAce);
        public string Dismiss() => FallenAce.Alive ? FallenAce.Dismiss() : "NO ACE";
    }
}
