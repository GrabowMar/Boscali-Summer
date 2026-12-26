using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Features.Airframes.Domain;

internal static class AirframeAvailability
{
    public static T[] SetListed<T>(T[] available, T item, bool allowed) =>
        HangarSupplyHelper.SetListed(available, item, allowed);

    public static int InitialStock(bool declared, bool restricted, int primary, int fallback = 0, int limit = int.MaxValue) =>
        HangarSupplyHelper.InitialStock(declared, restricted, primary, fallback, limit);
}
