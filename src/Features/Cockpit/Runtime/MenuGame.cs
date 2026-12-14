using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Cockpit.Domain.Menu;

namespace BoscaliSummer.Features.Cockpit.Runtime;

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
        flareOwner = null;
        flareEjectors = null;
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
        GeneralRadialBridge.Reset();
        OpsRadialBridge.Reset();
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
        Guarded(w, "board", ReadBoard);
        Guarded(w, "cabin", ReadCabin);
        Guarded(w, "targets", ReadTargets);
        Guarded(w, "support", ReadSupport);
        Guarded(w, "skylark", ReadSkylark);
        Guarded(w, "sv78", ReadSv78);
        Guarded(w, "kr37", ReadKr37);
        Guarded(w, "radio", ReadRadio);
        Guarded(w, "comms", ReadComms);
        Guarded(w, "wing", ReadWing);
        Guarded(w, "filters", ReadFilters);
        Guarded(w, "general", GeneralRadialBridge.Read);
        Guarded(w, "ops", OpsRadialBridge.Read);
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
        GameManager.GetLocalAircraft(out aircraft) && aircraft != null && !aircraft.disabled && !aircraft.HasEjected();

    private static Action With(Action<Aircraft> run) =>
        () => { if (TryAircraft(out Aircraft aircraft)) run(aircraft); };
}
