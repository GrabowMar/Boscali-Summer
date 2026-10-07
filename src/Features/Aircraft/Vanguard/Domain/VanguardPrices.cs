namespace BoscaliSummer.Features.Vanguard.Domain
{
    internal static class VanguardPrices
    {
        public static float Munition(string jsonKey)
        {
            switch (jsonKey)
            {
                case VanguardKeys.MaldX: return 0.4f;
                case VanguardKeys.MaldJ: return 0.8f;
                case VanguardKeys.Remora: return 2.4f;
                case VanguardKeys.HawcX: return 3f;
                case VanguardKeys.AegisDart: return 0.2f;
                case VanguardKeys.Glaive2A: return 2f;
                case VanguardKeys.Glaive2S: return 2.8f;
                case VanguardKeys.Orca: return 1.8f;
                case VanguardKeys.AleX: return 0.1f;
                case VanguardKeys.Kestrel: return 1.2f;
                case VanguardKeys.Hamilcar: return 2f;
                case VanguardKeys.Manta: return 6f;
                default: return 0f;
            }
        }

        public static float Gun(string infoName)
        {
            if (infoName == null) return 0f;
            if (infoName.Contains(VanguardKeys.LanceInfo)) return 0.08f;
            if (infoName.Contains("WI_VG_GlaiveCannon_S")) return 0.0003f;
            return 0f;
        }
    }
}
