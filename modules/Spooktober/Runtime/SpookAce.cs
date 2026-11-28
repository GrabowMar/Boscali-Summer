using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Modules.Spooktober.Domain;

namespace BoscaliSummer.Modules.Spooktober.Runtime
{
    internal sealed class SpookAce : IFallenAce
    {
        public bool Alive => FallenAce.Alive;
        public string Summon() => SpookBosses.Spawn(SpookBoss.FallenAce);
        public string Dismiss() => FallenAce.Alive ? FallenAce.Dismiss() : "NO ACE";
    }
}
