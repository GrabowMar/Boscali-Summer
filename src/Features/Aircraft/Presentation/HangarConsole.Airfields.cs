using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Features.Airframes.Presentation;

// Which airfields can be used, what stands on them, and moving there without losing the aircraft.
internal sealed partial class HangarConsole
{
    internal static bool Usable(Airbase airbase, FactionHQ hq) => airbase != null && !airbase.disabled &&
        airbase.center != null && airbase.SavedAirbase != null && airbase.CurrentHQ == hq;

    // The native menu breaks at an airfield without a single aircraft, so nothing here leads to one.
    private static int TypesAt(Airbase airbase) => AirfieldState.Types(airbase, null, out _);

    internal Airbase NearestWith(AircraftDefinition type)
    {
        Airbase best = null;
        float nearest = float.PositiveInfinity;
        foreach (Airbase airbase in FactionRegistry.airbaseLookup.Values)
        {
            if (airbase == menu.airbase || !Usable(airbase, menu.airbase.CurrentHQ)) continue;
            AirfieldState.Types(airbase, type, out bool has);
            if (!has) continue;
            float distance = (airbase.center.position - menu.airbase.center.position).sqrMagnitude;
            if (distance >= nearest) continue;
            nearest = distance;
            best = airbase;
        }
        return best;
    }

    // Same steps as the native arrows, but straight to the chosen airfield. It opens on the aircraft picked last.
    internal void GoTo(Airbase next, AircraftDefinition with = null)
    {
        Airbase from = menu.airbase;
        if (next == from || !Usable(next, from.CurrentHQ) || TypesAt(next) == 0) return;
        if (with != null) picked = with.jsonKey;
        from.ShowSlectionObjects(false);
        menu.Refresh(next);
        next.ShowSlectionObjects(true);
    }

    internal void StepAirfield(int step) => Act(() =>
    {
        var open = new List<Airbase>();
        foreach (Airbase airbase in menu.airbase.CurrentHQ.GetAirbases())
            if (airbase == menu.airbase || Usable(airbase, menu.airbase.CurrentHQ) && TypesAt(airbase) > 0) open.Add(airbase);
        if (open.Count < 2) { Message(MfdStrings.Hangar.NoOtherAirfieldWithAircraft, true); return; }
        GoTo(open[(open.IndexOf(menu.airbase) + step + open.Count) % open.Count]);
    });
}
