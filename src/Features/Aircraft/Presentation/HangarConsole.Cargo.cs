using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>
/// The part of the hangar screen's controller that loads vehicles and supplies into cargo holds, takes single ones out and
/// changes the order in which they drop.
/// </summary>
internal sealed partial class HangarConsole
{
    // Whether this aircraft can fit a cargo hold at all. Only then does the screen have a cargo page.
    internal static bool TakesCargo()
    {
        if (live == null) return false;
        foreach (WeaponSelector station in live.Stations())
            if (station.dropdownOptions.Exists(option => option.Item2 != null && IsHold(option.Item2))) return true;
        return false;
    }

    internal static UnitCargo HoldOf(WeaponSelector station) =>
        station != null && station.TryGetUnitCargo(out UnitCargo hold) && hold.rectPacker != null ? hold : null;

    // The stations that have a hold fitted.
    internal List<WeaponSelector> Holds()
    {
        var holds = new List<WeaponSelector>();
        foreach (WeaponSelector station in Stations())
            if (HoldOf(station) != null) holds.Add(station);
        return holds;
    }

    // Everything the empty hold could take, lightest first. Whether it goes in now is CargoProblem.
    internal static List<UnitDefinition> CargoFor(UnitCargo hold)
    {
        var units = new List<UnitDefinition>();
        foreach (UnitDefinition unit in Encyclopedia.Lookup.Values)
            if (unit != null && CargoManagerUI.AllowedAndFits(hold.CargoLimits, 0f, unit) && !units.Contains(unit)) units.Add(unit);
        SkywellCargo.BeginListing(hold);
        try { SkywellCargo.FilterOffer(units); }
        finally { SkywellCargo.EndListing(); }
        units.Sort((a, b) => a.mass != b.mass ? a.mass.CompareTo(b.mass) : string.CompareOrdinal(a.unitName, b.unitName));
        return units;
    }

    // What keeps a unit out of the hold now, or null. The host checks the same before take-off.
    // left is what the faction still has of it, without those already in the holds, or -1 when nobody counts.
    internal string CargoProblem(UnitCargo hold, UnitDefinition unit, out int left)
    {
        left = -1;
        if (unit is VehicleDefinition vehicle)
        {
            if (!menu.airbase.HasVehicleDepot()) return MfdStrings.Hangar.CargoNoDepot;
            if (!menu.airbase.CurrentHQ.ignoreCargoSupply)
            {
                left = menu.airbase.CurrentHQ.GetVehicleSupplyRemaining(vehicle);
                foreach (WeaponSelector station in Holds())
                    foreach (UnitDefinition loaded in HoldOf(station).GetCargoDefinitions())
                        if (loaded == unit) left--;
                left = Mathf.Max(0, left);
                if (left == 0) return MfdStrings.Hangar.CargoNoneLeft;
            }
        }
        if (hold.GetCargoDefinitions().Count >= CargoHoldDomain.MostLoads) return MfdStrings.Hangar.CargoHoldFull;
        if (unit.mass > hold.CargoLimits.massLimit - hold.currentMass) return MfdStrings.Hangar.CargoTooHeavy;
        // The game never turns a load, and allows a millimetre.
        foreach (Rect free in hold.rectPacker.FreeRectangles)
            if (free.width >= unit.width - .001f && free.height >= unit.length - .001f) return null;
        return MfdStrings.Hangar.CargoNoFloor;
    }

    internal void LoadUnit(UnitCargo hold, UnitDefinition unit)
    {
        string problem = CargoProblem(hold, unit, out _);
        if (problem != null) { Message(problem, true); return; }
        if (hold.TryAddUnit(unit)) CargoChanged();
    }

    internal void UnloadUnit(UnitCargo hold, int index)
    {
        var rest = new List<UnitDefinition>(hold.GetCargoDefinitions());
        if ((uint)index >= (uint)rest.Count) return;
        rest.RemoveAt(index);
        Reload(hold, rest);
    }

    internal void EmptyHold(UnitCargo hold)
    {
        hold.Clear(false);
        CargoChanged();
    }

    // Returns where the unit stands in the hold's list afterwards.
    internal int MoveDrop(UnitCargo hold, int index, int step)
    {
        var units = new List<UnitDefinition>(hold.GetCargoDefinitions());
        int[] order = CargoHoldDomain.Move(units.Count, index, step, tried => Depths(hold.CargoLimits, units, tried));
        if (order == null) { Message(MfdStrings.Hangar.CargoNoOtherPlace, true); return index; }
        return Reload(hold, new List<UnitDefinition>(Array.ConvertAll(order, i => units[i]))) ? Array.IndexOf(order, index) : index;
    }

    // Per loaded unit, its place in the drop order from 0. -1 for the tanker kit, which stays aboard.
    internal static int[] DropPlaces(UnitCargo hold)
    {
        List<UnitDefinition> units = hold.GetCargoDefinitions();
        var order = new int[units.Count];
        var depth = new float[units.Count];
        for (int i = 0; i < order.Length; i++)
        {
            order[i] = i;
            depth[i] = DepthOf(units[i], hold.placedCargo[i]);
        }
        int[] drops = CargoHoldDomain.DropOrder(order, depth);
        for (int i = 0; i < drops.Length; i++) order[drops[i]] = float.IsPositiveInfinity(depth[drops[i]]) ? -1 : i;
        return order;
    }

    private static float DepthOf(UnitDefinition unit, Rect place) =>
        unit == SkywellCargo.Definition ? float.PositiveInfinity : place.center.y;

    // Tries a load order with the game's own packing, without touching the hold.
    private static float[] Depths(CargoLimits limits, List<UnitDefinition> units, int[] order)
    {
        var floor = new RectPacker(limits.dimensions.x, limits.dimensions.z);
        var depth = new float[units.Count];
        foreach (int i in order)
        {
            Rect? place = floor.Insert(units[i].width, units[i].length);
            if (!place.HasValue) return null;
            depth[i] = DepthOf(units[i], place.Value);
        }
        return depth;
    }

    // The game can only add to a hold or empty it. When the new load does not fit, the old one goes back in.
    private bool Reload(UnitCargo hold, List<UnitDefinition> units)
    {
        var before = new List<UnitDefinition>(hold.GetCargoDefinitions());
        bool fits = Fill(hold, units);
        if (!fits) Fill(hold, before);
        CargoChanged();
        if (!fits) Message(MfdStrings.Hangar.CargoNoRepack, true);
        return fits;
    }

    private static bool Fill(UnitCargo hold, List<UnitDefinition> units)
    {
        hold.Clear(false);
        foreach (UnitDefinition unit in units)
            if (!hold.TryAddUnit(unit)) return false;
        return true;
    }

    // What the game's own cargo dialog does after a change: keep the load, weigh the aircraft, tell the menu.
    private void CargoChanged()
    {
        ClearMessage();
        selector.LoadoutSelector_OnCargoChanged();
    }
}
