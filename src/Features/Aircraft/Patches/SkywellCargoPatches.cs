using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Runtime;
using HarmonyLib;
using NuclearOption.MissionEditorScripts;

namespace BoscaliSummer.Features.Airframes.Patches;

// The SKYWELL pallet as hold cargo (SkywellCargo): its art, drops that skip it, and where the cargo manager offers it.
[HarmonyPatch(typeof(CarriedUnit), nameof(CarriedUnit.Initialize))]
internal static class SkywellPalletArtPatch
{
    private static void Postfix(CarriedUnit __instance, UnitDefinition definition)
    {
        try { SkywellCargo.Dress(__instance, definition); }
        catch (Exception ex) { PatchGuard.Report(nameof(SkywellPalletArtPatch), ex); }
    }
}

[HarmonyPatch(typeof(UnitCargo), nameof(UnitCargo.TryGetNextCarriedUnit))]
internal static class SkywellPalletDropPatch
{
    private static void Postfix(UnitCargo __instance, ref CarriedUnit rearMostCarriedUnit, ref bool __result)
    {
        try { SkywellCargo.SkipPallet(__instance, ref rearMostCarriedUnit, ref __result); }
        catch (Exception ex) { PatchGuard.Report(nameof(SkywellPalletDropPatch), ex); }
    }
}

[HarmonyPatch(typeof(UnitCargo), nameof(UnitCargo.UpdateAmmo))]
internal static class SkywellPalletShownPatch
{
    private static void Postfix(UnitCargo __instance)
    {
        try { SkywellCargo.ShowPallet(__instance); }
        catch (Exception ex) { PatchGuard.Report(nameof(SkywellPalletShownPatch), ex); }
    }
}

// DisplayCargo lists the units that fit (GetUnitsThatFit) before its first await: bracket it to know which hold asks.
[HarmonyPatch(typeof(CargoManagerUI), nameof(CargoManagerUI.DisplayCargo))]
internal static class SkywellPalletListingPatch
{
    private static void Prefix(CargoManagerUI __instance) => SkywellCargo.BeginListing(__instance.unitCargo);

    private static Exception Finalizer(Exception __exception)
    {
        SkywellCargo.EndListing();
        return __exception;
    }
}

[HarmonyPatch(typeof(CargoManagerUI), nameof(CargoManagerUI.GetUnitsThatFit))]
internal static class SkywellPalletOfferPatch
{
    private static void Postfix(List<UnitDefinition> outList)
    {
        try { SkywellCargo.FilterOffer(outList); }
        catch (Exception ex) { PatchGuard.Report(nameof(SkywellPalletOfferPatch), ex); }
    }
}

// The mission editor's storage lists take any unit that fits: the pallet is aircraft cargo only.
[HarmonyPatch(typeof(InventoryInspector), nameof(InventoryInspector.CreatePossibleSupplyList))]
internal static class SkywellPalletStoragePatch
{
    private static void Postfix(List<UnitDefinition> __result)
    {
        if (SkywellCargo.Definition != null) __result?.Remove(SkywellCargo.Definition);
    }
}
