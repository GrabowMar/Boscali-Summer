using System;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Patches;

/// <summary>
/// SB-91 Needletail registration helpers for the shared <see cref="AirframeHookRegistry"/>.
/// Uses the shared catalogue/livery/hangar/gear/aeropart hooks with zero duplicate vanilla Harmony patches.
/// </summary>
internal static class Sb91Hooks
{
    internal static void IncludeInHangar(Hangar hangar)
    {
        if (hangar == null || hangar.attachedUnit is Ship) return;
        HangarSupplyHelper.IncludeInHangar(
            hangar,
            Sb91Template.Definition,
            Sb91Template.Subsystem,
            available => Array.Exists(available, d => d != null && Sb91Domain.IsLargeHangarHostKey(d.jsonKey)));
    }

    internal static AirframeHookSpec BuildSpec() => new AirframeHookSpec
    {
        JsonKey = Sb91Template.Key,
        Subsystem = Sb91Template.Subsystem,
        DefinitionProvider = () => Sb91Template.Definition,
        OnAeroPartInitialize = Sb91Template.PrepareAeroPart,
        OnApplyLivery = (_, ac) =>
        {
            if (ac != null && ac.TryGetComponent(out Sb91LiverySwapper swapper) && swapper != null)
                swapper.SyncFromNetworkKey();
            return false;
        },
        RefreshDamageOnReport = true,
        OnHangarInclude = (hangar, _) => IncludeInHangar(hangar),
        PreventSelfGearBreak = true,
    };
}
