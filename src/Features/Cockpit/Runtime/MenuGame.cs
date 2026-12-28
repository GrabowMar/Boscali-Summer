using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Cockpit.Domain;

namespace BoscaliSummer.Features.Cockpit.Runtime;

/// <summary>
/// The part of the interaction menu that builds its rows from a fresh reading of the game, skips a section that fails, and
/// clears cached aircraft parts.
/// </summary>
internal static partial class MenuGame
{
    private static readonly HashSet<string> Warned = new HashSet<string>();

    public static MenuModel Build()
    {
        if (!TryAircraft(out _)) throw new InvalidOperationException("no live local aircraft");
        return MenuCatalog.Build(ReadWorld(), Bind);
    }

    public static void Reset()
    {
        bayDoorOwner = null;
        bayDoors = null;
        vtolOwner = null;
        hasVanillaVtol = false;
        slingOwner = null;
        slingHook = null;
        laserOwner = null;
        laserSavedMax = 0;
        unitScratch.Clear();
        missileScratch.Clear();
        ExternalRadialBridge.Reset();
    }

    private static MenuWorld ReadWorld()
    {
        var w = new MenuWorld();
        Guarded(w, "external", ReadExternal);
        Guarded(w, "aircraft", ReadAircraft);
        Guarded(w, "flight", ReadFlight);
        Guarded(w, "lights", ReadLights);
        Guarded(w, "weapons", ReadWeapons);
        Guarded(w, "defence", ReadDefence);
        Guarded(w, "view", ReadView);
        Guarded(w, "cabin", ReadCabin);
        Guarded(w, "targets", ReadTargets);
        Guarded(w, "support", ReadSupport);
        Guarded(w, "skylark", ReadSkylark);
        Guarded(w, "sv78", ReadSv78);
        Guarded(w, "rh68", ReadRh68);
        Guarded(w, "kr37", ReadKr37);
        Guarded(w, "cb43", ReadCb43);
        Guarded(w, "radio", ReadRadio);
        Guarded(w, "comms", ReadComms);
        Guarded(w, "wing", ReadWing);
        Guarded(w, "filters", ReadFilters);
        return w;
    }

    private static void Guarded(MenuWorld w, string name, Action<MenuWorld> read)
    {
        try { read(w); }
        catch (Exception e)
        {
            if (Warned.Add(name)) Plugin.Logger?.LogWarning("Autopilot: interaction menu " + name + " unavailable (" + e.Message + ")");
        }
    }

    private static bool TryAircraft(out Aircraft aircraft) =>
        GameAccess.TryGetLiveLocalAircraft(out aircraft);

    private static Action With(Action<Aircraft> run) =>
        () => { if (TryAircraft(out Aircraft aircraft)) run(aircraft); };
}
