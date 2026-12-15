using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Features.Airframes.Runtime;

internal static class AirframeSupply
{
    internal static void Match(FactionHQ hq, AircraftDefinition aircraft, string referenceKey,
        string fallbackKey = null, int limit = int.MaxValue)
    {
        if (hq == null || aircraft == null || hq.AircraftSupply == null || Encyclopedia.Lookup == null) return;
        bool Restricted(string key) => hq.restrictedAircraft != null && hq.restrictedAircraft.Contains(key);
        int Stock(string key) =>
            key != null && !Restricted(key) && Encyclopedia.Lookup.TryGetValue(key, out UnitDefinition donor) &&
            donor != null ? hq.GetUnitSupply(donor) : 0;

        int count = AirframeAvailability.InitialStock(hq.AircraftSupply.ContainsKey(aircraft),
            Restricted(aircraft.jsonKey), Stock(referenceKey), Stock(fallbackKey), limit);
        // Mirror native mission initialization. AddSupplyUnit also processes player reservation requests.
        if (count > 0) hq.ModifyUnitSupply(aircraft, count);
    }
}
