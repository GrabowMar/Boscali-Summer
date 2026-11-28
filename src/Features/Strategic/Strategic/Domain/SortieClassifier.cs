namespace BoscaliSummer.Features.Strategic.Domain
{
    internal enum SortieTarget : byte
    {
        None = 0,
        Aircraft = 1,

        Emitter = 2,
        Vehicle = 3,
        Infantry = 4,
        Ship = 5,
        Structure = 6,
    }

    internal enum SortieRole : byte
    {
        Transit = 0,
        Cap = 1,
        Sead = 2,
        Cas = 3,
        Strike = 4,
    }

    internal static class SortieClassifier
    {
        public static SortieRole Classify(SortieTarget target)
        {
            switch (target)
            {
                case SortieTarget.Aircraft: return SortieRole.Cap;
                case SortieTarget.Emitter: return SortieRole.Sead;
                case SortieTarget.Vehicle:
                case SortieTarget.Infantry: return SortieRole.Cas;
                case SortieTarget.Ship:
                case SortieTarget.Structure: return SortieRole.Strike;
                default: return SortieRole.Transit;
            }
        }
    }

    internal struct SortieTally
    {
        public int Cap;
        public int Sead;
        public int Cas;
        public int Strike;
        public int Transit;

        public int Observed;

        public void Add(SortieRole role)
        {
            Observed++;
            switch (role)
            {
                case SortieRole.Cap: Cap++; break;
                case SortieRole.Sead: Sead++; break;
                case SortieRole.Cas: Cas++; break;
                case SortieRole.Strike: Strike++; break;
                default: Transit++; break;
            }
        }
    }
}
