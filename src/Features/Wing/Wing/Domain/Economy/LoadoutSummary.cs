using BoscaliSummer.Features.Wing.Domain.Combat;
namespace BoscaliSummer.Features.Wing.Domain.Economy
{
    internal enum StoreKind : byte { None, AirToAir, AirToGround, Bomb, Ecm, Cargo, MissileDefence, Other }

    internal struct StoreFacts
    {
        public bool Known;

        public bool Refused;
        public StoreKind Kind;

        public float Mass;
        public int Ammo;
    }

    internal struct FitSummary
    {
        public int Stations, Fitted, Blocked, Refused;
        public float Mass;
        public int Aam, Agm, Bombs, Ecm, Cargo, MslDef;
    }

    internal static class LoadoutSummary
    {
        public static StoreKind KindOf(bool cargo, bool jammer, bool gun, bool bomb, float antiAir, float antiSurface, float antiMissile)
        {
            if (cargo) return StoreKind.Cargo;
            if (jammer) return StoreKind.Ecm;
            if (gun) return StoreKind.Other;
            if (antiMissile > System.Math.Max(antiAir, antiSurface)) return StoreKind.MissileDefence;
            if (bomb) return StoreKind.Bomb;
            if (antiAir > 0f && antiAir >= antiSurface) return StoreKind.AirToAir;
            if (antiSurface > 0f) return StoreKind.AirToGround;
            return StoreKind.Other;
        }

        public static FitSummary Of(StationLayout layout, StoreFacts[] facts)
        {
            int sets = layout.Sets;
            var fitted = new bool[sets];
            var cleared = new bool[sets];
            for (int s = 0; s < sets && s < facts.Length; s++) fitted[s] = facts[s].Known && !facts[s].Refused;
            layout.WillClear(fitted, cleared);
            var sum = new FitSummary { Stations = layout.Stations };
            for (int st = 0; st < layout.Stations; st++)
            {
                if (st >= facts.Length || !facts[st].Known) continue;
                StoreFacts f = facts[st];
                if (f.Refused) sum.Refused++;
                else if (cleared[st]) sum.Blocked++;
                else
                {
                    int pylons = layout.PylonsAt(st);
                    sum.Fitted++;
                    sum.Mass += f.Mass * pylons;
                    Add(ref sum, f.Kind, f.Ammo * pylons);
                }
            }
            return sum;
        }

        private static void Add(ref FitSummary s, StoreKind kind, int rounds)
        {
            switch (kind)
            {
                case StoreKind.AirToAir: s.Aam += rounds; break;
                case StoreKind.AirToGround: s.Agm += rounds; break;
                case StoreKind.Bomb: s.Bombs += rounds; break;
                case StoreKind.Ecm: s.Ecm += rounds; break;
                case StoreKind.Cargo: s.Cargo += rounds; break;
                case StoreKind.MissileDefence: s.MslDef += rounds; break;
            }
        }
    }
}
