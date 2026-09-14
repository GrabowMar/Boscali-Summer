using System.Collections.Generic;

namespace BoscaliSummer.Features.HighCommand.Domain
{
    internal sealed class BountyLedger
    {
        public const int MaxClaims = 512;
        private const int Offices = 64;

        private readonly HashSet<long> claims = new HashSet<long>();

        private static long Key(int killer, int office) => ((long)killer << 8) | (long)(office & 0xFF);

        public bool TryClaim(int killer, int office) =>
            office >= 0 && office < Offices && claims.Count < MaxClaims && claims.Add(Key(killer, office));

        public bool Claimed(int killer, int office) =>
            office >= 0 && office < Offices && claims.Contains(Key(killer, office));

        public void Clear() => claims.Clear();
    }
}
