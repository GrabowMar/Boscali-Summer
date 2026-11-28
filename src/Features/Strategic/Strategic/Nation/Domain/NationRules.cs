using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Features.Strategic.Nation.Domain
{
    internal static class NationRules
    {
        public const int MaxFactions = 4;
        public const int MaxPlants = 16;
        public const int MaxStockRows = 24;
        public const int BaseSlots = 2;
        public const float FactoryCost = 2500f;
        public const float FactoryBuildSeconds = 240f;
        public const float MinBuildSeconds = 60f;

        public const float ConstructionCut = 0.25f;
        public const float PolicyLockSeconds = 300f;
        public const float AircraftSeconds = 420f;
        public const float VehicleSeconds = 150f;

        public const float StaffBuildReserve = 1.25f;

        public static float Output(EconomyPolicy economy, float stability)
        {
            float law = economy == EconomyPolicy.War ? 1.25f : economy == EconomyPolicy.Civilian ? 0.8f : 1f;
            return law * (0.9f + 0.2f * Clamp01(stability / 100f));
        }

        public static float Income(EconomyPolicy economy) =>
            economy == EconomyPolicy.Civilian ? 1.2f : economy == EconomyPolicy.War ? 0.8f : 1f;

        public static int Slots(int heldAirbases, int initial = 0)
        {
            int room = BaseSlots + (heldAirbases > 0 ? heldAirbases : 0);
            int slots = room > initial ? room : initial;
            return slots > MaxPlants ? MaxPlants : slots;
        }

        public static float BuildSeconds(int constructionPlants, float baseSeconds = FactoryBuildSeconds)
        {
            float seconds = baseSeconds * (1f - ConstructionCut * (constructionPlants > 0 ? constructionPlants : 0));
            return seconds < MinBuildSeconds ? MinBuildSeconds : seconds;
        }

        public static float UnitSeconds(bool aircraft) => aircraft ? AircraftSeconds : VehicleSeconds;

        private static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
    }
}
