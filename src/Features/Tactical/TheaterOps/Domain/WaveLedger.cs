namespace BoscaliSummer.Features.TheaterOps.Domain
{
    internal sealed class WaveLedger
    {
        internal const int CreditsPerWave = 3, MaximumCredits = 6;

        internal int Credits { get; private set; }
        internal int Bought { get; private set; }
        internal bool Owed => Credits >= CreditsPerWave;

        internal bool Credit()
        {
            if (Credits >= MaximumCredits) return false;
            Credits++;
            return true;
        }

        internal void Spend()
        {
            if (!Owed) return;
            Credits -= CreditsPerWave;
            Bought++;
        }
    }
}
