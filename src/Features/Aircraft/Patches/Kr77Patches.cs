using System;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Patches;

/// <summary>
/// Shared AirframeHookRegistry callbacks for the KR-77 Krechet.
/// Uses the shared O(1) jsonKey dispatchers in AirframeCataloguePatches (zero duplicate Harmony patches on shared vanilla targets).
/// </summary>
internal static class Kr77Hooks
{
    internal static bool OnApplyLivery(UnitPart _, Aircraft aircraft)
    {
        if (aircraft != null && aircraft.TryGetComponent(out Kr77LiverySwapper swapper) && swapper != null)
            swapper.SyncFromNetworkKey();
        return false;
    }

    internal static void OnHangarInclude(Hangar hangar, AircraftDefinition definition) =>
        HangarSupplyHelper.IncludeInHangar(
            hangar,
            definition,
            Kr77Domain.Subsystem,
            available => Array.Exists(available, d => d != null && string.Equals(d.jsonKey, Kr77Domain.HangarHostKey, StringComparison.Ordinal)));

    internal static void OnMatchSupply(FactionHQ hq, AircraftDefinition definition) =>
        HangarSupplyHelper.MatchSupply(hq, definition, Kr77Domain.Subsystem, Kr77Domain.HangarHostKey);

    internal static bool OnToggleAutoHover(ControlsFilter _, Aircraft aircraft)
    {
        if (aircraft == null || !aircraft.TryGetComponent(out Kr77Systems systems) || systems == null) return true;
        systems.ToggleWingtipMode();
        return false;
    }

    internal static bool OnGunFireCheck(Gun _, Aircraft aircraft)
    {
        if (aircraft != null && aircraft.TryGetComponent(out Kr77Systems systems) && systems != null)
            systems.TriggerGunShutter();
        return true;
    }
}
