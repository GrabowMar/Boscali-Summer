// Generated deterministically from tools/ModularBases/grid_blueprints.json (Blender Z-up -> Unity Y-up).
// Sea decks sit at Unity Y = 20.0 m so caissons descend to -22.0 m below MSL and splash bands sit at waterline.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.World.Domain;

internal enum GridMountKind : byte
{
    None = 0,
    Gun = 1,
    Missile = 2,
    Store = 3,
}

internal sealed class BaseGridCell
{
    public readonly int Index;
    public readonly string AssetKey;
    public readonly string RuinAssetKey;
    public readonly int MinTier;
    public readonly int MaxTier;
    public readonly BaseModuleRole Role;
    public readonly string DisplayName;
    public readonly float X;
    public readonly float Y;
    public readonly float Z;
    public readonly float UnityYawDeg;
    public readonly float ScaleX;
    public readonly float FootprintSx;
    public readonly float FootprintSz;
    public readonly Vector3 ColliderCenter;
    public readonly Vector3 ColliderSize;
    public readonly GridMountKind MountKind;
    public readonly Vector3 MountOffset;

    public BaseGridCell(
        int index,
        string assetKey,
        string ruinAssetKey,
        int minTier,
        int maxTier,
        BaseModuleRole role,
        string displayName,
        float x, float y, float z,
        float unityYawDeg,
        float scaleX,
        float footprintSx, float footprintSz,
        Vector3 colliderCenter, Vector3 colliderSize,
        GridMountKind mountKind, Vector3 mountOffset)
    {
        Index = index;
        AssetKey = assetKey;
        RuinAssetKey = ruinAssetKey;
        MinTier = minTier;
        MaxTier = maxTier;
        Role = role;
        DisplayName = displayName;
        X = x; Y = y; Z = z;
        UnityYawDeg = unityYawDeg;
        ScaleX = scaleX;
        FootprintSx = footprintSx;
        FootprintSz = footprintSz;
        ColliderCenter = colliderCenter;
        ColliderSize = colliderSize;
        MountKind = mountKind;
        MountOffset = mountOffset;
    }
}

internal sealed class BaseGridPlan
{
    public readonly BaseGeography Geography;
    public readonly BaseTier Tier;
    public readonly string Key;
    public readonly string UnitName;
    public readonly BaseGridCell[] Cells;

    public BaseGridPlan(BaseGeography geography, BaseTier tier, string key, string unitName, BaseGridCell[] cells)
    {
        Geography = geography;
        Tier = tier;
        Key = key;
        UnitName = unitName;
        Cells = cells;
    }
}

internal static class ModularBaseGridCatalog
{
    public const float SeaDeckHeightM = 20.0f;

    public static readonly string[] CanonicalAssetKeys =
    {
        "mod_citadel_ops",
        "mod_citadel_ops_ruin",
        "mod_ciws_barbette",
        "mod_ciws_barbette_ruin",
        "mod_ew_phased_array",
        "mod_ew_phased_array_ruin",
        "mod_munitions_vault",
        "mod_munitions_vault_ruin",
        "mod_power_turbine",
        "mod_power_turbine_ruin",
        "mod_repair_has",
        "mod_repair_has_ruin",
        "mod_sam_casemate",
        "mod_sam_casemate_ruin",
        "mod_spire_tower",
        "mod_spire_tower_ruin",
        "mod_vtol_helipad",
        "mod_vtol_helipad_ruin",
        "tile_bridge_span",
        "tile_deck_apron_bay",
        "tile_deck_center",
        "tile_deck_grid",
        "tile_plinth_mtn",
        "tile_rampart_corner",
        "tile_rampart_gate",
        "tile_rampart_wall",
        "tile_sea_caisson_deck",
    };

    public static BaseGridPlan Build(BaseGeography geo, BaseTier tier)
    {
        BaseTier clamped = ModularBaseCatalogDomain.ClampTier((int)tier);
        int t = (int)clamped;
        BaseGridCell[] raw = geo switch
        {
            BaseGeography.Sea => SeaCells,
            BaseGeography.Flat => FlatCells,
            BaseGeography.Mountain => MountainCells,
            _ => SeaCells,
        };
        var list = new List<BaseGridCell>(raw.Length);
        for (int i = 0; i < raw.Length; i++)
        {
            BaseGridCell c = raw[i];
            if (t >= c.MinTier && t <= c.MaxTier) list.Add(c);
        }
        string key = ModularBaseCatalogDomain.PrefabKey(geo, clamped);
        string unitName = ModularBaseCatalogDomain.GeoName(geo) + " " + ModularBaseCatalogDomain.SpecOf(clamped).Label;
        return new BaseGridPlan(geo, clamped, key, unitName, list.ToArray());
    }

    private static readonly BaseGridCell[] SeaCells =
    {
        new BaseGridCell(0, "tile_sea_caisson_deck", "", 1, 1, BaseModuleRole.Foundation, "Platform", 0f, 20f, 0f, 0f, 1f, 66.4f, 66.4f, new Vector3(0f, -0.94f, 0f), new Vector3(46f, 2.12f, 46f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(1, "mod_citadel_ops", "mod_citadel_ops_ruin", 1, 1, BaseModuleRole.CoreCitadel, "Command Citadel", -10.9f, 20f, 9.6f, 0f, 1f, 18.8f, 17.6f, new Vector3(0f, 13f, 0f), new Vector3(15.6f, 26f, 15.6f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(2, "mod_power_turbine", "mod_power_turbine_ruin", 1, 1, BaseModuleRole.PowerCore, "Turbine Hall", -11.8f, 20f, -8.3f, -90f, 1f, 17.2f, 16f, new Vector3(0f, 4.8f, 0f), new Vector3(16.4f, 9.6f, 13.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(3, "mod_spire_tower", "mod_spire_tower_ruin", 1, 1, BaseModuleRole.RadarEw, "Signal Mast", -24.6f, 20f, 24.6f, -180f, 1f, 10f, 11f, new Vector3(0f, 24f, 0f), new Vector3(8.6f, 48f, 8.6f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(4, "mod_ciws_barbette", "mod_ciws_barbette_ruin", 1, 1, BaseModuleRole.CiwsGun, "SW CIWS Barbette", -24.6f, 20f, -24.6f, 0f, 1f, 11.5f, 12.4f, new Vector3(0f, 3.2f, 0f), new Vector3(11f, 6.4f, 11f), GridMountKind.Gun, new Vector3(0f, 6.5f, 0f)),
        new BaseGridCell(5, "mod_sam_casemate", "mod_sam_casemate_ruin", 1, 1, BaseModuleRole.SamVls, "SE SAM Casemate", 24.6f, 20f, -24.6f, 0f, 1f, 14.3f, 15f, new Vector3(0f, 4.2f, 0f), new Vector3(14f, 8.4f, 14f), GridMountKind.Missile, new Vector3(0f, 8.42f, 0f)),
        new BaseGridCell(6, "mod_sam_casemate", "mod_sam_casemate_ruin", 1, 1, BaseModuleRole.SamVls, "NE SAM Casemate", 24.6f, 20f, 24.6f, -180f, 1f, 14.3f, 15f, new Vector3(0f, 4.2f, 0f), new Vector3(14f, 8.4f, 14f), GridMountKind.Missile, new Vector3(0f, 8.42f, 0f)),
        new BaseGridCell(7, "mod_vtol_helipad", "mod_vtol_helipad_ruin", 1, 1, BaseModuleRole.VtolPad, "Offshore Helipad", 10.8f, 20f, 0f, 0f, 1f, 24f, 24f, new Vector3(0f, 0.28f, 0f), new Vector3(23.4f, 0.56f, 23.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(8, "tile_sea_caisson_deck", "", 2, 2, BaseModuleRole.Foundation, "West Platform", -34f, 20f, 0f, 0f, 1f, 66.4f, 66.4f, new Vector3(0f, -0.94f, 0f), new Vector3(46f, 2.12f, 46f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(9, "tile_sea_caisson_deck", "", 2, 2, BaseModuleRole.Foundation, "East Platform", 34f, 20f, 0f, -180f, 1f, 66.4f, 66.4f, new Vector3(0f, -0.94f, 0f), new Vector3(46f, 2.12f, 46f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(10, "tile_bridge_span", "", 2, 2, BaseModuleRole.Foundation, "South Bridge", 0f, 20f, -6f, 0f, 1.614f, 14f, 5f, new Vector3(0f, -0.2f, 0f), new Vector3(14f, 0.6f, 5f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(11, "tile_bridge_span", "", 2, 2, BaseModuleRole.Foundation, "North Bridge", 0f, 20f, 6f, 0f, 1.614f, 14f, 5f, new Vector3(0f, -0.2f, 0f), new Vector3(14f, 0.6f, 5f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(12, "mod_citadel_ops", "mod_citadel_ops_ruin", 2, 2, BaseModuleRole.CoreCitadel, "Command Citadel", -44.9f, 20f, 9.6f, 0f, 1f, 18.8f, 17.6f, new Vector3(0f, 13f, 0f), new Vector3(15.6f, 26f, 15.6f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(13, "mod_power_turbine", "mod_power_turbine_ruin", 2, 2, BaseModuleRole.PowerCore, "Turbine Hall", -45.8f, 20f, -8.3f, -90f, 1f, 17.2f, 16f, new Vector3(0f, 4.8f, 0f), new Vector3(16.4f, 9.6f, 13.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(14, "mod_spire_tower", "mod_spire_tower_ruin", 2, 2, BaseModuleRole.RadarEw, "Signal Mast", -58.6f, 20f, 24.6f, -180f, 1f, 10f, 11f, new Vector3(0f, 24f, 0f), new Vector3(8.6f, 48f, 8.6f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(15, "mod_ciws_barbette", "mod_ciws_barbette_ruin", 2, 2, BaseModuleRole.CiwsGun, "SW CIWS Barbette", -58.6f, 20f, -24.6f, 0f, 1f, 11.5f, 12.4f, new Vector3(0f, 3.2f, 0f), new Vector3(11f, 6.4f, 11f), GridMountKind.Gun, new Vector3(0f, 6.5f, 0f)),
        new BaseGridCell(16, "mod_sam_casemate", "mod_sam_casemate_ruin", 2, 2, BaseModuleRole.SamVls, "Mid South SAM Casemate", -9.4f, 20f, -24.6f, 0f, 1f, 14.3f, 15f, new Vector3(0f, 4.2f, 0f), new Vector3(14f, 8.4f, 14f), GridMountKind.Missile, new Vector3(0f, 8.42f, 0f)),
        new BaseGridCell(17, "mod_vtol_helipad", "mod_vtol_helipad_ruin", 2, 2, BaseModuleRole.VtolPad, "Offshore Helipad", 44.8f, 20f, 0f, -180f, 1f, 24f, 24f, new Vector3(0f, 0.28f, 0f), new Vector3(23.4f, 0.56f, 23.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(18, "mod_munitions_vault", "mod_munitions_vault_ruin", 2, 2, BaseModuleRole.MunitionsVault, "Ordnance Vault", 23f, 20f, -8.6f, -180f, 1f, 15.6f, 15.6f, new Vector3(0f, 3.25f, 0f), new Vector3(15f, 6.5f, 14f), GridMountKind.Store, new Vector3(0f, 6.5f, 0f)),
        new BaseGridCell(19, "mod_ew_phased_array", "mod_ew_phased_array_ruin", 2, 2, BaseModuleRole.RadarEw, "East Radar Dome", 58.6f, 20f, -24.6f, 0f, 1f, 12.2f, 13f, new Vector3(0f, 9f, 0f), new Vector3(11.2f, 18f, 11.2f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(20, "mod_sam_casemate", "mod_sam_casemate_ruin", 2, 2, BaseModuleRole.SamVls, "NE SAM Casemate", 58.6f, 20f, 24.6f, -180f, 1f, 14.3f, 15f, new Vector3(0f, 4.2f, 0f), new Vector3(14f, 8.4f, 14f), GridMountKind.Missile, new Vector3(0f, 8.42f, 0f)),
        new BaseGridCell(21, "mod_ciws_barbette", "mod_ciws_barbette_ruin", 2, 2, BaseModuleRole.CiwsGun, "Mid North CIWS Barbette", 9.4f, 20f, 24.6f, -180f, 1f, 11.5f, 12.4f, new Vector3(0f, 3.2f, 0f), new Vector3(11f, 6.4f, 11f), GridMountKind.Gun, new Vector3(0f, 6.5f, 0f)),
        new BaseGridCell(22, "tile_sea_caisson_deck", "", 3, 3, BaseModuleRole.Foundation, "West Platform", -34f, 20f, 0f, 0f, 1f, 66.4f, 66.4f, new Vector3(0f, -0.94f, 0f), new Vector3(46f, 2.12f, 46f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(23, "tile_sea_caisson_deck", "", 3, 3, BaseModuleRole.Foundation, "East Platform", 34f, 20f, 0f, -180f, 1f, 66.4f, 66.4f, new Vector3(0f, -0.94f, 0f), new Vector3(46f, 2.12f, 46f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(24, "tile_bridge_span", "", 3, 3, BaseModuleRole.Foundation, "South Bridge", 0f, 20f, -6f, 0f, 1.614f, 14f, 5f, new Vector3(0f, -0.2f, 0f), new Vector3(14f, 0.6f, 5f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(25, "tile_bridge_span", "", 3, 3, BaseModuleRole.Foundation, "North Bridge", 0f, 20f, 6f, 0f, 1.614f, 14f, 5f, new Vector3(0f, -0.2f, 0f), new Vector3(14f, 0.6f, 5f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(26, "mod_citadel_ops", "mod_citadel_ops_ruin", 3, 3, BaseModuleRole.CoreCitadel, "Command Citadel", -44.9f, 20f, 9.6f, 0f, 1f, 18.8f, 17.6f, new Vector3(0f, 13f, 0f), new Vector3(15.6f, 26f, 15.6f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(27, "mod_power_turbine", "mod_power_turbine_ruin", 3, 3, BaseModuleRole.PowerCore, "Turbine Hall", -45.8f, 20f, -8.3f, -90f, 1f, 17.2f, 16f, new Vector3(0f, 4.8f, 0f), new Vector3(16.4f, 9.6f, 13.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(28, "mod_spire_tower", "mod_spire_tower_ruin", 3, 3, BaseModuleRole.RadarEw, "Signal Mast", -58.6f, 20f, 24.6f, -180f, 1f, 10f, 11f, new Vector3(0f, 24f, 0f), new Vector3(8.6f, 48f, 8.6f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(29, "mod_ciws_barbette", "mod_ciws_barbette_ruin", 3, 3, BaseModuleRole.CiwsGun, "SW CIWS Barbette", -58.6f, 20f, -24.6f, 0f, 1f, 11.5f, 12.4f, new Vector3(0f, 3.2f, 0f), new Vector3(11f, 6.4f, 11f), GridMountKind.Gun, new Vector3(0f, 6.5f, 0f)),
        new BaseGridCell(30, "mod_sam_casemate", "mod_sam_casemate_ruin", 3, 3, BaseModuleRole.SamVls, "Mid South SAM Casemate", -9.4f, 20f, -24.6f, 0f, 1f, 14.3f, 15f, new Vector3(0f, 4.2f, 0f), new Vector3(14f, 8.4f, 14f), GridMountKind.Missile, new Vector3(0f, 8.42f, 0f)),
        new BaseGridCell(31, "mod_vtol_helipad", "mod_vtol_helipad_ruin", 3, 3, BaseModuleRole.VtolPad, "Offshore Helipad", 44.8f, 20f, 0f, -180f, 1f, 24f, 24f, new Vector3(0f, 0.28f, 0f), new Vector3(23.4f, 0.56f, 23.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(32, "mod_munitions_vault", "mod_munitions_vault_ruin", 3, 3, BaseModuleRole.MunitionsVault, "Ordnance Vault", 23f, 20f, -8.6f, -180f, 1f, 15.6f, 15.6f, new Vector3(0f, 3.25f, 0f), new Vector3(15f, 6.5f, 14f), GridMountKind.Store, new Vector3(0f, 6.5f, 0f)),
        new BaseGridCell(33, "mod_ew_phased_array", "mod_ew_phased_array_ruin", 3, 3, BaseModuleRole.RadarEw, "East Radar Dome", 58.6f, 20f, -24.6f, 0f, 1f, 12.2f, 13f, new Vector3(0f, 9f, 0f), new Vector3(11.2f, 18f, 11.2f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(34, "mod_sam_casemate", "mod_sam_casemate_ruin", 3, 3, BaseModuleRole.SamVls, "NE SAM Casemate", 58.6f, 20f, 24.6f, -180f, 1f, 14.3f, 15f, new Vector3(0f, 4.2f, 0f), new Vector3(14f, 8.4f, 14f), GridMountKind.Missile, new Vector3(0f, 8.42f, 0f)),
        new BaseGridCell(35, "mod_ciws_barbette", "mod_ciws_barbette_ruin", 3, 3, BaseModuleRole.CiwsGun, "Mid North CIWS Barbette", 9.4f, 20f, 24.6f, -180f, 1f, 11.5f, 12.4f, new Vector3(0f, 3.2f, 0f), new Vector3(11f, 6.4f, 11f), GridMountKind.Gun, new Vector3(0f, 6.5f, 0f)),
        new BaseGridCell(36, "mod_repair_has", "mod_repair_has_ruin", 3, 3, BaseModuleRole.RepairBay, "Repair Hangar", -22.6f, 20f, 8f, 0f, 1f, 18f, 18f, new Vector3(0f, 4.5f, 0f), new Vector3(17.6f, 9f, 17f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(37, "mod_sam_casemate", "mod_sam_casemate_ruin", 3, 3, BaseModuleRole.SamVls, "North SAM Casemate", -9.4f, 20f, 24.6f, -180f, 1f, 14.3f, 15f, new Vector3(0f, 4.2f, 0f), new Vector3(14f, 8.4f, 14f), GridMountKind.Missile, new Vector3(0f, 8.42f, 0f)),
        new BaseGridCell(38, "mod_sam_casemate", "mod_sam_casemate_ruin", 3, 3, BaseModuleRole.SamVls, "South SAM Casemate", 9.4f, 20f, -24.6f, 0f, 1f, 14.3f, 15f, new Vector3(0f, 4.2f, 0f), new Vector3(14f, 8.4f, 14f), GridMountKind.Missile, new Vector3(0f, 8.42f, 0f)),
        new BaseGridCell(39, "mod_ciws_barbette", "mod_ciws_barbette_ruin", 3, 3, BaseModuleRole.CiwsGun, "Deck CIWS Barbette", 23.4f, 20f, 11.2f, -270f, 1f, 11.5f, 12.4f, new Vector3(0f, 3.2f, 0f), new Vector3(11f, 6.4f, 11f), GridMountKind.Gun, new Vector3(0f, 6.5f, 0f)),
    };

    private static readonly BaseGridCell[] FlatCells =
    {
        new BaseGridCell(0, "mod_sam_casemate", "mod_sam_casemate_ruin", 1, 1, BaseModuleRole.SamVls, "SW SAM Casemate", -21f, 0f, -21f, 90f, 1f, 14.3f, 15f, new Vector3(0f, 4.2f, 0f), new Vector3(14f, 8.4f, 14f), GridMountKind.Missile, new Vector3(0f, 8.42f, 0f)),
        new BaseGridCell(1, "mod_sam_casemate", "mod_sam_casemate_ruin", 1, 1, BaseModuleRole.SamVls, "NE SAM Casemate", 21.5f, 0f, 21f, -90f, 1f, 14.3f, 15f, new Vector3(0f, 4.2f, 0f), new Vector3(14f, 8.4f, 14f), GridMountKind.Missile, new Vector3(0f, 8.42f, 0f)),
        new BaseGridCell(2, "mod_ciws_barbette", "mod_ciws_barbette_ruin", 1, 1, BaseModuleRole.CiwsGun, "NW CIWS Barbette", -22.5f, 0f, 22f, 90f, 1f, 11.5f, 12.4f, new Vector3(0f, 3.2f, 0f), new Vector3(11f, 6.4f, 11f), GridMountKind.Gun, new Vector3(0f, 6.5f, 0f)),
        new BaseGridCell(3, "mod_vtol_helipad", "mod_vtol_helipad_ruin", 1, 1, BaseModuleRole.VtolPad, "Yard Helipad", 17.6f, 0f, -11.2f, 0f, 1f, 24f, 24f, new Vector3(0f, 0.28f, 0f), new Vector3(23.4f, 0.56f, 23.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(4, "mod_citadel_ops", "mod_citadel_ops_ruin", 1, 1, BaseModuleRole.CoreCitadel, "Command Citadel", -2.2f, 0f, 9.8f, 0f, 1f, 18.8f, 17.6f, new Vector3(0f, 13f, 0f), new Vector3(15.6f, 26f, 15.6f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(5, "mod_power_turbine", "mod_power_turbine_ruin", 1, 1, BaseModuleRole.PowerCore, "Turbine Hall", -20.6f, 0f, 1.8f, -90f, 1f, 17.2f, 16f, new Vector3(0f, 4.8f, 0f), new Vector3(16.4f, 9.6f, 13.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(6, "mod_spire_tower", "mod_spire_tower_ruin", 1, 1, BaseModuleRole.RadarEw, "Signal Mast", 2.5f, 0f, 24.8f, 0f, 1f, 10f, 11f, new Vector3(0f, 24f, 0f), new Vector3(8.6f, 48f, 8.6f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(7, "tile_rampart_corner", "", 1, 1, BaseModuleRole.Foundation, "SW Pillbox", -35f, 0f, -35f, -180f, 1f, 20f, 20f, new Vector3(0.9f, 1.95f, 0.9f), new Vector3(11.4f, 9.9f, 11.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(8, "tile_rampart_corner", "", 1, 1, BaseModuleRole.Foundation, "SE Pillbox", 35f, 0f, -35f, 90f, 1f, 20f, 20f, new Vector3(0.9f, 1.95f, 0.9f), new Vector3(11.4f, 9.9f, 11.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(9, "tile_rampart_corner", "", 1, 1, BaseModuleRole.Foundation, "NE Pillbox", 35f, 0f, 35f, 0f, 1f, 20f, 20f, new Vector3(0.9f, 1.95f, 0.9f), new Vector3(11.4f, 9.9f, 11.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(10, "tile_rampart_corner", "", 1, 1, BaseModuleRole.Foundation, "NW Pillbox", -35f, 0f, 35f, -90f, 1f, 20f, 20f, new Vector3(0.9f, 1.95f, 0.9f), new Vector3(11.4f, 9.9f, 11.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(11, "tile_rampart_wall", "", 1, 1, BaseModuleRole.Foundation, "North Wall 1", -16.667f, 0f, 35f, 0f, 0.833f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(12, "tile_rampart_wall", "", 1, 1, BaseModuleRole.Foundation, "North Wall 2", 0f, 0f, 35f, 0f, 0.833f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(13, "tile_rampart_wall", "", 1, 1, BaseModuleRole.Foundation, "North Wall 3", 16.667f, 0f, 35f, 0f, 0.833f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(14, "tile_rampart_wall", "", 1, 1, BaseModuleRole.Foundation, "East Wall 1", 35f, 0f, -16.667f, 90f, 0.833f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(15, "tile_rampart_wall", "", 1, 1, BaseModuleRole.Foundation, "East Wall 2", 35f, 0f, 0f, 90f, 0.833f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(16, "tile_rampart_wall", "", 1, 1, BaseModuleRole.Foundation, "East Wall 3", 35f, 0f, 16.667f, 90f, 0.833f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(17, "tile_rampart_wall", "", 1, 1, BaseModuleRole.Foundation, "West Wall 1", -35f, 0f, -16.667f, -90f, 0.833f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(18, "tile_rampart_wall", "", 1, 1, BaseModuleRole.Foundation, "West Wall 2", -35f, 0f, 0f, -90f, 0.833f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(19, "tile_rampart_wall", "", 1, 1, BaseModuleRole.Foundation, "West Wall 3", -35f, 0f, 16.667f, -90f, 0.833f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(20, "tile_rampart_wall", "", 1, 1, BaseModuleRole.Foundation, "South West Wall 1", -17.5f, 0f, -35f, -180f, 0.75f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(21, "tile_rampart_wall", "", 1, 1, BaseModuleRole.Foundation, "South East Wall 1", 17.5f, 0f, -35f, -180f, 0.75f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(22, "tile_rampart_gate", "", 1, 1, BaseModuleRole.Foundation, "South Gatehouse", 0f, 0f, -35f, -180f, 1f, 20f, 17f, new Vector3(0f, 2.4f, 0.4f), new Vector3(18f, 10.8f, 8.2f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(23, "tile_deck_grid", "", 1, 1, BaseModuleRole.Foundation, "Yard 1-1", -20f, 0f, -20f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(24, "tile_deck_grid", "", 1, 1, BaseModuleRole.Foundation, "Yard 1-2", -20f, 0f, 0f, -90f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(25, "tile_deck_grid", "", 1, 1, BaseModuleRole.Foundation, "Yard 1-3", -20f, 0f, 20f, -180f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(26, "tile_deck_grid", "", 1, 1, BaseModuleRole.Foundation, "Yard 2-1", 0f, 0f, -20f, -270f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(27, "tile_deck_grid", "", 1, 1, BaseModuleRole.Foundation, "Yard 2-2", 0f, 0f, 0f, -90f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(28, "tile_deck_grid", "", 1, 1, BaseModuleRole.Foundation, "Yard 2-3", 0f, 0f, 20f, -270f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(29, "tile_deck_grid", "", 1, 1, BaseModuleRole.Foundation, "Yard 3-1", 20f, 0f, -20f, -180f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(30, "tile_deck_grid", "", 1, 1, BaseModuleRole.Foundation, "Yard 3-2", 20f, 0f, 0f, -90f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(31, "tile_deck_grid", "", 1, 1, BaseModuleRole.Foundation, "Yard 3-3", 20f, 0f, 20f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(32, "mod_sam_casemate", "mod_sam_casemate_ruin", 2, 2, BaseModuleRole.SamVls, "SW SAM Casemate", -30.5f, 0f, -30.5f, 90f, 1f, 14.3f, 15f, new Vector3(0f, 4.2f, 0f), new Vector3(14f, 8.4f, 14f), GridMountKind.Missile, new Vector3(0f, 8.42f, 0f)),
        new BaseGridCell(33, "mod_sam_casemate", "mod_sam_casemate_ruin", 2, 2, BaseModuleRole.SamVls, "NE SAM Casemate", 30.5f, 0f, 30.5f, -90f, 1f, 14.3f, 15f, new Vector3(0f, 4.2f, 0f), new Vector3(14f, 8.4f, 14f), GridMountKind.Missile, new Vector3(0f, 8.42f, 0f)),
        new BaseGridCell(34, "mod_ciws_barbette", "mod_ciws_barbette_ruin", 2, 2, BaseModuleRole.CiwsGun, "SE CIWS Barbette", 31f, 0f, -31f, -90f, 1f, 11.5f, 12.4f, new Vector3(0f, 3.2f, 0f), new Vector3(11f, 6.4f, 11f), GridMountKind.Gun, new Vector3(0f, 6.5f, 0f)),
        new BaseGridCell(35, "mod_ciws_barbette", "mod_ciws_barbette_ruin", 2, 2, BaseModuleRole.CiwsGun, "NW CIWS Barbette", -31f, 0f, 31f, 90f, 1f, 11.5f, 12.4f, new Vector3(0f, 3.2f, 0f), new Vector3(11f, 6.4f, 11f), GridMountKind.Gun, new Vector3(0f, 6.5f, 0f)),
        new BaseGridCell(36, "mod_vtol_helipad", "mod_vtol_helipad_ruin", 2, 2, BaseModuleRole.VtolPad, "Yard Helipad", -9.2f, 0f, -12.6f, 0f, 1f, 24f, 24f, new Vector3(0f, 0.28f, 0f), new Vector3(23.4f, 0.56f, 23.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(37, "mod_citadel_ops", "mod_citadel_ops_ruin", 2, 2, BaseModuleRole.CoreCitadel, "Command Citadel", 10f, 0f, 11.4f, 0f, 1f, 18.8f, 17.6f, new Vector3(0f, 13f, 0f), new Vector3(15.6f, 26f, 15.6f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(38, "mod_power_turbine", "mod_power_turbine_ruin", 2, 2, BaseModuleRole.PowerCore, "Turbine Hall", 30.5f, 0f, 8.4f, -90f, 1f, 17.2f, 16f, new Vector3(0f, 4.8f, 0f), new Vector3(16.4f, 9.6f, 13.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(39, "mod_repair_has", "mod_repair_has_ruin", 2, 2, BaseModuleRole.RepairBay, "Repair Hangar", -30.4f, 0f, 8.2f, 0f, 1f, 18f, 18f, new Vector3(0f, 4.5f, 0f), new Vector3(17.6f, 9f, 17f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(40, "mod_munitions_vault", "mod_munitions_vault_ruin", 2, 2, BaseModuleRole.MunitionsVault, "Ordnance Vault", 30.6f, 0f, -11.4f, 90f, 1f, 15.6f, 15.6f, new Vector3(0f, 3.25f, 0f), new Vector3(15f, 6.5f, 14f), GridMountKind.Store, new Vector3(0f, 6.5f, 0f)),
        new BaseGridCell(41, "mod_spire_tower", "mod_spire_tower_ruin", 2, 2, BaseModuleRole.RadarEw, "Signal Mast", -11f, 0f, 27.5f, 0f, 1f, 10f, 11f, new Vector3(0f, 24f, 0f), new Vector3(8.6f, 48f, 8.6f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(42, "mod_ew_phased_array", "mod_ew_phased_array_ruin", 2, 2, BaseModuleRole.RadarEw, "North Radar Dome", 10.5f, 0f, 31.4f, -180f, 1f, 12.2f, 13f, new Vector3(0f, 9f, 0f), new Vector3(11.2f, 18f, 11.2f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(43, "tile_rampart_corner", "", 2, 2, BaseModuleRole.Foundation, "SW Pillbox", -45f, 0f, -45f, -180f, 1f, 20f, 20f, new Vector3(0.9f, 1.95f, 0.9f), new Vector3(11.4f, 9.9f, 11.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(44, "tile_rampart_corner", "", 2, 2, BaseModuleRole.Foundation, "SE Pillbox", 45f, 0f, -45f, 90f, 1f, 20f, 20f, new Vector3(0.9f, 1.95f, 0.9f), new Vector3(11.4f, 9.9f, 11.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(45, "tile_rampart_corner", "", 2, 2, BaseModuleRole.Foundation, "NE Pillbox", 45f, 0f, 45f, 0f, 1f, 20f, 20f, new Vector3(0.9f, 1.95f, 0.9f), new Vector3(11.4f, 9.9f, 11.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(46, "tile_rampart_corner", "", 2, 2, BaseModuleRole.Foundation, "NW Pillbox", -45f, 0f, 45f, -90f, 1f, 20f, 20f, new Vector3(0.9f, 1.95f, 0.9f), new Vector3(11.4f, 9.9f, 11.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(47, "tile_rampart_wall", "", 2, 2, BaseModuleRole.Foundation, "North Wall 1", -26.25f, 0f, 45f, 0f, 0.875f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(48, "tile_rampart_wall", "", 2, 2, BaseModuleRole.Foundation, "North Wall 2", -8.75f, 0f, 45f, 0f, 0.875f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(49, "tile_rampart_wall", "", 2, 2, BaseModuleRole.Foundation, "North Wall 3", 8.75f, 0f, 45f, 0f, 0.875f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(50, "tile_rampart_wall", "", 2, 2, BaseModuleRole.Foundation, "North Wall 4", 26.25f, 0f, 45f, 0f, 0.875f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(51, "tile_rampart_wall", "", 2, 2, BaseModuleRole.Foundation, "East Wall 1", 45f, 0f, -26.25f, 90f, 0.875f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(52, "tile_rampart_wall", "", 2, 2, BaseModuleRole.Foundation, "East Wall 2", 45f, 0f, -8.75f, 90f, 0.875f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(53, "tile_rampart_wall", "", 2, 2, BaseModuleRole.Foundation, "East Wall 3", 45f, 0f, 8.75f, 90f, 0.875f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(54, "tile_rampart_wall", "", 2, 2, BaseModuleRole.Foundation, "East Wall 4", 45f, 0f, 26.25f, 90f, 0.875f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(55, "tile_rampart_wall", "", 2, 2, BaseModuleRole.Foundation, "West Wall 1", -45f, 0f, -26.25f, -90f, 0.875f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(56, "tile_rampart_wall", "", 2, 2, BaseModuleRole.Foundation, "West Wall 2", -45f, 0f, -8.75f, -90f, 0.875f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(57, "tile_rampart_wall", "", 2, 2, BaseModuleRole.Foundation, "West Wall 3", -45f, 0f, 8.75f, -90f, 0.875f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(58, "tile_rampart_wall", "", 2, 2, BaseModuleRole.Foundation, "West Wall 4", -45f, 0f, 26.25f, -90f, 0.875f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(59, "tile_rampart_wall", "", 2, 2, BaseModuleRole.Foundation, "South West Wall 1", -26.25f, 0f, -45f, -180f, 0.875f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(60, "tile_rampart_wall", "", 2, 2, BaseModuleRole.Foundation, "South West Wall 2", -8.75f, 0f, -45f, -180f, 0.875f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(61, "tile_rampart_wall", "", 2, 2, BaseModuleRole.Foundation, "South East Wall 1", 27.5f, 0f, -45f, -180f, 0.75f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(62, "tile_rampart_gate", "", 2, 2, BaseModuleRole.Foundation, "South Gatehouse", 10f, 0f, -45f, -180f, 1f, 20f, 17f, new Vector3(0f, 2.4f, 0.4f), new Vector3(18f, 10.8f, 8.2f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(63, "tile_deck_grid", "", 2, 2, BaseModuleRole.Foundation, "Yard 1-1", -30f, 0f, -30f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(64, "tile_deck_grid", "", 2, 2, BaseModuleRole.Foundation, "Yard 1-2", -30f, 0f, -10f, -90f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(65, "tile_deck_grid", "", 2, 2, BaseModuleRole.Foundation, "Yard 1-3", -30f, 0f, 10f, -180f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(66, "tile_deck_grid", "", 2, 2, BaseModuleRole.Foundation, "Yard 1-4", -30f, 0f, 30f, -270f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(67, "tile_deck_grid", "", 2, 2, BaseModuleRole.Foundation, "Yard 2-1", -10f, 0f, -30f, -270f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(68, "tile_deck_grid", "", 2, 2, BaseModuleRole.Foundation, "Yard 2-2", -10f, 0f, -10f, -90f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(69, "tile_deck_grid", "", 2, 2, BaseModuleRole.Foundation, "Yard 2-4", -10f, 0f, 30f, -90f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(70, "tile_deck_grid", "", 2, 2, BaseModuleRole.Foundation, "Yard 3-1", 10f, 0f, -30f, -180f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(71, "tile_deck_grid", "", 2, 2, BaseModuleRole.Foundation, "Yard 3-2", 10f, 0f, -10f, -90f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(72, "tile_deck_grid", "", 2, 2, BaseModuleRole.Foundation, "Yard 3-3", 10f, 0f, 10f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(73, "tile_deck_grid", "", 2, 2, BaseModuleRole.Foundation, "Yard 3-4", 10f, 0f, 30f, -270f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(74, "tile_deck_grid", "", 2, 2, BaseModuleRole.Foundation, "Yard 4-1", 30f, 0f, -30f, -90f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(75, "tile_deck_grid", "", 2, 2, BaseModuleRole.Foundation, "Yard 4-2", 30f, 0f, -10f, -90f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(76, "tile_deck_grid", "", 2, 2, BaseModuleRole.Foundation, "Yard 4-3", 30f, 0f, 10f, -90f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(77, "tile_deck_grid", "", 2, 2, BaseModuleRole.Foundation, "Yard 4-4", 30f, 0f, 30f, -90f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(78, "mod_sam_casemate", "mod_sam_casemate_ruin", 3, 3, BaseModuleRole.SamVls, "SW SAM Casemate", -40.5f, 0f, -40.5f, 90f, 1f, 14.3f, 15f, new Vector3(0f, 4.2f, 0f), new Vector3(14f, 8.4f, 14f), GridMountKind.Missile, new Vector3(0f, 8.42f, 0f)),
        new BaseGridCell(79, "mod_sam_casemate", "mod_sam_casemate_ruin", 3, 3, BaseModuleRole.SamVls, "SE SAM Casemate", 40.5f, 0f, -40.5f, -90f, 1f, 14.3f, 15f, new Vector3(0f, 4.2f, 0f), new Vector3(14f, 8.4f, 14f), GridMountKind.Missile, new Vector3(0f, 8.42f, 0f)),
        new BaseGridCell(80, "mod_sam_casemate", "mod_sam_casemate_ruin", 3, 3, BaseModuleRole.SamVls, "NE SAM Casemate", 40.5f, 0f, 40.5f, -90f, 1f, 14.3f, 15f, new Vector3(0f, 4.2f, 0f), new Vector3(14f, 8.4f, 14f), GridMountKind.Missile, new Vector3(0f, 8.42f, 0f)),
        new BaseGridCell(81, "mod_sam_casemate", "mod_sam_casemate_ruin", 3, 3, BaseModuleRole.SamVls, "NW SAM Casemate", -40.5f, 0f, 40.5f, 90f, 1f, 14.3f, 15f, new Vector3(0f, 4.2f, 0f), new Vector3(14f, 8.4f, 14f), GridMountKind.Missile, new Vector3(0f, 8.42f, 0f)),
        new BaseGridCell(82, "mod_ciws_barbette", "mod_ciws_barbette_ruin", 3, 3, BaseModuleRole.CiwsGun, "Gate CIWS Barbette", -18f, 0f, -41.5f, 0f, 1f, 11.5f, 12.4f, new Vector3(0f, 3.2f, 0f), new Vector3(11f, 6.4f, 11f), GridMountKind.Gun, new Vector3(0f, 6.5f, 0f)),
        new BaseGridCell(83, "mod_ciws_barbette", "mod_ciws_barbette_ruin", 3, 3, BaseModuleRole.CiwsGun, "West CIWS Barbette", -42f, 0f, 19f, 90f, 1f, 11.5f, 12.4f, new Vector3(0f, 3.2f, 0f), new Vector3(11f, 6.4f, 11f), GridMountKind.Gun, new Vector3(0f, 6.5f, 0f)),
        new BaseGridCell(84, "mod_ciws_barbette", "mod_ciws_barbette_ruin", 3, 3, BaseModuleRole.CiwsGun, "East CIWS Barbette", 42f, 0f, -2f, -90f, 1f, 11.5f, 12.4f, new Vector3(0f, 3.2f, 0f), new Vector3(11f, 6.4f, 11f), GridMountKind.Gun, new Vector3(0f, 6.5f, 0f)),
        new BaseGridCell(85, "mod_vtol_helipad", "mod_vtol_helipad_ruin", 3, 3, BaseModuleRole.VtolPad, "Yard Helipad", 18.4f, 0f, -20.6f, 0f, 1f, 24f, 24f, new Vector3(0f, 0.28f, 0f), new Vector3(23.4f, 0.56f, 23.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(86, "mod_citadel_ops", "mod_citadel_ops_ruin", 3, 3, BaseModuleRole.CoreCitadel, "Command Citadel", 0f, 0f, 1.2f, 0f, 1f, 18.8f, 17.6f, new Vector3(0f, 13f, 0f), new Vector3(15.6f, 26f, 15.6f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(87, "mod_power_turbine", "mod_power_turbine_ruin", 3, 3, BaseModuleRole.PowerCore, "Turbine Hall", 20.8f, 0f, 1.8f, 0f, 1f, 17.2f, 16f, new Vector3(0f, 4.8f, 0f), new Vector3(16.4f, 9.6f, 13.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(88, "mod_repair_has", "mod_repair_has_ruin", 3, 3, BaseModuleRole.RepairBay, "Repair Hangar", -20.8f, 0f, 0.6f, 0f, 1f, 18f, 18f, new Vector3(0f, 4.5f, 0f), new Vector3(17.6f, 9f, 17f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(89, "mod_munitions_vault", "mod_munitions_vault_ruin", 3, 3, BaseModuleRole.MunitionsVault, "Ordnance Vault", -40.6f, 0f, -1.8f, 0f, 1f, 15.6f, 15.6f, new Vector3(0f, 3.25f, 0f), new Vector3(15f, 6.5f, 14f), GridMountKind.Store, new Vector3(0f, 6.5f, 0f)),
        new BaseGridCell(90, "mod_spire_tower", "mod_spire_tower_ruin", 3, 3, BaseModuleRole.RadarEw, "Signal Mast", -19f, 0f, 23.4f, 0f, 1f, 10f, 11f, new Vector3(0f, 24f, 0f), new Vector3(8.6f, 48f, 8.6f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(91, "mod_ew_phased_array", "mod_ew_phased_array_ruin", 3, 3, BaseModuleRole.RadarEw, "North Radar Dome", 1.5f, 0f, 38.4f, -180f, 1f, 12.2f, 13f, new Vector3(0f, 9f, 0f), new Vector3(11.2f, 18f, 11.2f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(92, "tile_rampart_corner", "", 3, 3, BaseModuleRole.Foundation, "SW Pillbox", -55f, 0f, -55f, -180f, 1f, 20f, 20f, new Vector3(0.9f, 1.95f, 0.9f), new Vector3(11.4f, 9.9f, 11.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(93, "tile_rampart_corner", "", 3, 3, BaseModuleRole.Foundation, "SE Pillbox", 55f, 0f, -55f, 90f, 1f, 20f, 20f, new Vector3(0.9f, 1.95f, 0.9f), new Vector3(11.4f, 9.9f, 11.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(94, "tile_rampart_corner", "", 3, 3, BaseModuleRole.Foundation, "NE Pillbox", 55f, 0f, 55f, 0f, 1f, 20f, 20f, new Vector3(0.9f, 1.95f, 0.9f), new Vector3(11.4f, 9.9f, 11.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(95, "tile_rampart_corner", "", 3, 3, BaseModuleRole.Foundation, "NW Pillbox", -55f, 0f, 55f, -90f, 1f, 20f, 20f, new Vector3(0.9f, 1.95f, 0.9f), new Vector3(11.4f, 9.9f, 11.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(96, "tile_rampart_wall", "", 3, 3, BaseModuleRole.Foundation, "North Wall 1", -36f, 0f, 55f, 0f, 0.9f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(97, "tile_rampart_wall", "", 3, 3, BaseModuleRole.Foundation, "North Wall 2", -18f, 0f, 55f, 0f, 0.9f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(98, "tile_rampart_wall", "", 3, 3, BaseModuleRole.Foundation, "North Wall 3", 0f, 0f, 55f, 0f, 0.9f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(99, "tile_rampart_wall", "", 3, 3, BaseModuleRole.Foundation, "North Wall 4", 18f, 0f, 55f, 0f, 0.9f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(100, "tile_rampart_wall", "", 3, 3, BaseModuleRole.Foundation, "North Wall 5", 36f, 0f, 55f, 0f, 0.9f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(101, "tile_rampart_wall", "", 3, 3, BaseModuleRole.Foundation, "East Wall 1", 55f, 0f, -36f, 90f, 0.9f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(102, "tile_rampart_wall", "", 3, 3, BaseModuleRole.Foundation, "East Wall 2", 55f, 0f, -18f, 90f, 0.9f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(103, "tile_rampart_wall", "", 3, 3, BaseModuleRole.Foundation, "East Wall 3", 55f, 0f, 0f, 90f, 0.9f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(104, "tile_rampart_wall", "", 3, 3, BaseModuleRole.Foundation, "East Wall 4", 55f, 0f, 18f, 90f, 0.9f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(105, "tile_rampart_wall", "", 3, 3, BaseModuleRole.Foundation, "East Wall 5", 55f, 0f, 36f, 90f, 0.9f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(106, "tile_rampart_wall", "", 3, 3, BaseModuleRole.Foundation, "West Wall 1", -55f, 0f, -36f, -90f, 0.9f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(107, "tile_rampart_wall", "", 3, 3, BaseModuleRole.Foundation, "West Wall 2", -55f, 0f, -18f, -90f, 0.9f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(108, "tile_rampart_wall", "", 3, 3, BaseModuleRole.Foundation, "West Wall 3", -55f, 0f, 0f, -90f, 0.9f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(109, "tile_rampart_wall", "", 3, 3, BaseModuleRole.Foundation, "West Wall 4", -55f, 0f, 18f, -90f, 0.9f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(110, "tile_rampart_wall", "", 3, 3, BaseModuleRole.Foundation, "West Wall 5", -55f, 0f, 36f, -90f, 0.9f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(111, "tile_rampart_wall", "", 3, 3, BaseModuleRole.Foundation, "South West Wall 1", -36.25f, 0f, -55f, -180f, 0.875f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(112, "tile_rampart_wall", "", 3, 3, BaseModuleRole.Foundation, "South West Wall 2", -18.75f, 0f, -55f, -180f, 0.875f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(113, "tile_rampart_wall", "", 3, 3, BaseModuleRole.Foundation, "South East Wall 1", 18.75f, 0f, -55f, -180f, 0.875f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(114, "tile_rampart_wall", "", 3, 3, BaseModuleRole.Foundation, "South East Wall 2", 36.25f, 0f, -55f, -180f, 0.875f, 20f, 7f, new Vector3(0f, 1.1f, 1.1f), new Vector3(20f, 8.2f, 2.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(115, "tile_rampart_gate", "", 3, 3, BaseModuleRole.Foundation, "South Gatehouse", 0f, 0f, -55f, -180f, 1f, 20f, 17f, new Vector3(0f, 2.4f, 0.4f), new Vector3(18f, 10.8f, 8.2f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(116, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard 1-1", -40f, 0f, -40f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(117, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard 1-3", -40f, 0f, 0f, -180f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(118, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard 1-4", -40f, 0f, 20f, -270f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(119, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard 1-5", -40f, 0f, 40f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(120, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard 2-1", -20f, 0f, -40f, -270f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(121, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard 2-2", -20f, 0f, -20f, -90f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(122, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard 2-3", -20f, 0f, 0f, -270f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(123, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard 2-4", -20f, 0f, 20f, -90f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(124, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard 3-1", 0f, 0f, -40f, -180f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(125, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard 3-2", 0f, 0f, -20f, -90f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(126, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard 3-3", 0f, 0f, 0f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(127, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard 3-5", 0f, 0f, 40f, -180f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(128, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard 4-1", 20f, 0f, -40f, -90f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(129, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard 4-2", 20f, 0f, -20f, -90f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(130, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard 4-3", 20f, 0f, 0f, -90f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(131, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard 5-1", 40f, 0f, -40f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(132, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard 5-3", 40f, 0f, 0f, -180f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(133, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard 5-5", 40f, 0f, 40f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.44f, 0f), new Vector3(20f, 3.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
    };

    private static readonly BaseGridCell[] MountainCells =
    {
        new BaseGridCell(0, "tile_deck_center", "", 1, 1, BaseModuleRole.Foundation, "South Terrace", 0f, 0f, 0f, 0f, 1f, 42f, 32f, new Vector3(0f, -6.94f, -16f), new Vector3(42f, 14.12f, 32f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(1, "tile_deck_center", "", 1, 1, BaseModuleRole.Foundation, "North Terrace", 0f, 0f, 0f, -180f, 1f, 42f, 32f, new Vector3(0f, -6.94f, -16f), new Vector3(42f, 14.12f, 32f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(2, "tile_bridge_span", "", 1, 1, BaseModuleRole.Foundation, "SW Causeway", -16.768f, 0f, -27.768f, 135f, 0.4f, 14f, 5f, new Vector3(0f, -0.2f, 0f), new Vector3(14f, 0.6f, 5f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(3, "tile_plinth_mtn", "", 1, 1, BaseModuleRole.Foundation, "SW Bastion", -24.899f, 0f, -35.899f, 45f, 1f, 18.5f, 18.5f, new Vector3(0f, -6.94f, 0f), new Vector3(17.2f, 14.12f, 17.2f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(4, "mod_sam_casemate", "mod_sam_casemate_ruin", 1, 1, BaseModuleRole.SamVls, "SW SAM Casemate", -24.899f, 0f, -35.899f, 45f, 1f, 14.3f, 15f, new Vector3(0f, 4.2f, 0f), new Vector3(14f, 8.4f, 14f), GridMountKind.Missile, new Vector3(0f, 8.42f, 0f)),
        new BaseGridCell(5, "tile_bridge_span", "", 1, 1, BaseModuleRole.Foundation, "SE Causeway", 16.768f, 0f, -27.768f, 45f, 0.4f, 14f, 5f, new Vector3(0f, -0.2f, 0f), new Vector3(14f, 0.6f, 5f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(6, "tile_plinth_mtn", "", 1, 1, BaseModuleRole.Foundation, "SE Bastion", 24.899f, 0f, -35.899f, -45f, 1f, 18.5f, 18.5f, new Vector3(0f, -6.94f, 0f), new Vector3(17.2f, 14.12f, 17.2f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(7, "mod_ciws_barbette", "mod_ciws_barbette_ruin", 1, 1, BaseModuleRole.CiwsGun, "SE CIWS Barbette", 24.899f, 0f, -35.899f, -45f, 1f, 11.5f, 12.4f, new Vector3(0f, 3.2f, 0f), new Vector3(11f, 6.4f, 11f), GridMountKind.Gun, new Vector3(0f, 6.5f, 0f)),
        new BaseGridCell(8, "tile_bridge_span", "", 1, 1, BaseModuleRole.Foundation, "NE Causeway", 16.768f, 0f, 27.768f, -45f, 0.4f, 14f, 5f, new Vector3(0f, -0.2f, 0f), new Vector3(14f, 0.6f, 5f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(9, "tile_plinth_mtn", "", 1, 1, BaseModuleRole.Foundation, "NE Bastion", 24.899f, 0f, 35.899f, -135f, 1f, 18.5f, 18.5f, new Vector3(0f, -6.94f, 0f), new Vector3(17.2f, 14.12f, 17.2f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(10, "mod_sam_casemate", "mod_sam_casemate_ruin", 1, 1, BaseModuleRole.SamVls, "NE SAM Casemate", 24.899f, 0f, 35.899f, -135f, 1f, 14.3f, 15f, new Vector3(0f, 4.2f, 0f), new Vector3(14f, 8.4f, 14f), GridMountKind.Missile, new Vector3(0f, 8.42f, 0f)),
        new BaseGridCell(11, "tile_bridge_span", "", 1, 1, BaseModuleRole.Foundation, "NW Causeway", -16.768f, 0f, 27.768f, -135f, 0.4f, 14f, 5f, new Vector3(0f, -0.2f, 0f), new Vector3(14f, 0.6f, 5f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(12, "tile_plinth_mtn", "", 1, 1, BaseModuleRole.Foundation, "NW Bastion", -24.899f, 0f, 35.899f, 135f, 1f, 18.5f, 18.5f, new Vector3(0f, -6.94f, 0f), new Vector3(17.2f, 14.12f, 17.2f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(13, "mod_ciws_barbette", "mod_ciws_barbette_ruin", 1, 1, BaseModuleRole.CiwsGun, "NW CIWS Barbette", -24.899f, 0f, 35.899f, 135f, 1f, 11.5f, 12.4f, new Vector3(0f, 3.2f, 0f), new Vector3(11f, 6.4f, 11f), GridMountKind.Gun, new Vector3(0f, 6.5f, 0f)),
        new BaseGridCell(14, "mod_vtol_helipad", "mod_vtol_helipad_ruin", 1, 1, BaseModuleRole.VtolPad, "Terrace Helipad", 0f, 0f, -18.4f, 0f, 1f, 24f, 24f, new Vector3(0f, 0.28f, 0f), new Vector3(23.4f, 0.56f, 23.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(15, "mod_citadel_ops", "mod_citadel_ops_ruin", 1, 1, BaseModuleRole.CoreCitadel, "Command Citadel", 9.2f, 0f, 4.6f, 0f, 1f, 18.8f, 17.6f, new Vector3(0f, 13f, 0f), new Vector3(15.6f, 26f, 15.6f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(16, "mod_power_turbine", "mod_power_turbine_ruin", 1, 1, BaseModuleRole.PowerCore, "Turbine Hall", -9.4f, 0f, 4.4f, -90f, 1f, 17.2f, 16f, new Vector3(0f, 4.8f, 0f), new Vector3(16.4f, 9.6f, 13.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(17, "mod_spire_tower", "mod_spire_tower_ruin", 1, 1, BaseModuleRole.RadarEw, "Signal Mast", 0f, 0f, 21.6f, 0f, 1f, 10f, 11f, new Vector3(0f, 24f, 0f), new Vector3(8.6f, 48f, 8.6f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(18, "tile_deck_center", "", 2, 2, BaseModuleRole.Foundation, "South Terrace", 0f, 0f, -10f, 0f, 1f, 42f, 32f, new Vector3(0f, -6.94f, -16f), new Vector3(42f, 14.12f, 32f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(19, "tile_deck_center", "", 2, 2, BaseModuleRole.Foundation, "North Terrace", 0f, 0f, 10f, -180f, 1f, 42f, 32f, new Vector3(0f, -6.94f, -16f), new Vector3(42f, 14.12f, 32f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(20, "tile_deck_apron_bay", "", 2, 2, BaseModuleRole.Foundation, "Terrace Bay 1", 0f, 0f, 0f, 0f, 1f, 42f, 20f, new Vector3(0f, -6.94f, 0f), new Vector3(42f, 14.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(21, "tile_bridge_span", "", 2, 2, BaseModuleRole.Foundation, "SW Causeway", -16.768f, 0f, -37.768f, 135f, 0.4f, 14f, 5f, new Vector3(0f, -0.2f, 0f), new Vector3(14f, 0.6f, 5f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(22, "tile_plinth_mtn", "", 2, 2, BaseModuleRole.Foundation, "SW Bastion", -24.899f, 0f, -45.899f, 45f, 1f, 18.5f, 18.5f, new Vector3(0f, -6.94f, 0f), new Vector3(17.2f, 14.12f, 17.2f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(23, "mod_sam_casemate", "mod_sam_casemate_ruin", 2, 2, BaseModuleRole.SamVls, "SW SAM Casemate", -24.899f, 0f, -45.899f, 45f, 1f, 14.3f, 15f, new Vector3(0f, 4.2f, 0f), new Vector3(14f, 8.4f, 14f), GridMountKind.Missile, new Vector3(0f, 8.42f, 0f)),
        new BaseGridCell(24, "tile_bridge_span", "", 2, 2, BaseModuleRole.Foundation, "SE Causeway", 16.768f, 0f, -37.768f, 45f, 0.4f, 14f, 5f, new Vector3(0f, -0.2f, 0f), new Vector3(14f, 0.6f, 5f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(25, "tile_plinth_mtn", "", 2, 2, BaseModuleRole.Foundation, "SE Bastion", 24.899f, 0f, -45.899f, -45f, 1f, 18.5f, 18.5f, new Vector3(0f, -6.94f, 0f), new Vector3(17.2f, 14.12f, 17.2f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(26, "mod_ciws_barbette", "mod_ciws_barbette_ruin", 2, 2, BaseModuleRole.CiwsGun, "SE CIWS Barbette", 24.899f, 0f, -45.899f, -45f, 1f, 11.5f, 12.4f, new Vector3(0f, 3.2f, 0f), new Vector3(11f, 6.4f, 11f), GridMountKind.Gun, new Vector3(0f, 6.5f, 0f)),
        new BaseGridCell(27, "tile_bridge_span", "", 2, 2, BaseModuleRole.Foundation, "NE Causeway", 16.768f, 0f, 37.768f, -45f, 0.4f, 14f, 5f, new Vector3(0f, -0.2f, 0f), new Vector3(14f, 0.6f, 5f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(28, "tile_plinth_mtn", "", 2, 2, BaseModuleRole.Foundation, "NE Bastion", 24.899f, 0f, 45.899f, -135f, 1f, 18.5f, 18.5f, new Vector3(0f, -6.94f, 0f), new Vector3(17.2f, 14.12f, 17.2f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(29, "mod_sam_casemate", "mod_sam_casemate_ruin", 2, 2, BaseModuleRole.SamVls, "NE SAM Casemate", 24.899f, 0f, 45.899f, -135f, 1f, 14.3f, 15f, new Vector3(0f, 4.2f, 0f), new Vector3(14f, 8.4f, 14f), GridMountKind.Missile, new Vector3(0f, 8.42f, 0f)),
        new BaseGridCell(30, "tile_bridge_span", "", 2, 2, BaseModuleRole.Foundation, "NW Causeway", -16.768f, 0f, 37.768f, -135f, 0.4f, 14f, 5f, new Vector3(0f, -0.2f, 0f), new Vector3(14f, 0.6f, 5f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(31, "tile_plinth_mtn", "", 2, 2, BaseModuleRole.Foundation, "NW Bastion", -24.899f, 0f, 45.899f, 135f, 1f, 18.5f, 18.5f, new Vector3(0f, -6.94f, 0f), new Vector3(17.2f, 14.12f, 17.2f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(32, "mod_ciws_barbette", "mod_ciws_barbette_ruin", 2, 2, BaseModuleRole.CiwsGun, "NW CIWS Barbette", -24.899f, 0f, 45.899f, 135f, 1f, 11.5f, 12.4f, new Vector3(0f, 3.2f, 0f), new Vector3(11f, 6.4f, 11f), GridMountKind.Gun, new Vector3(0f, 6.5f, 0f)),
        new BaseGridCell(33, "tile_bridge_span", "", 2, 2, BaseModuleRole.Foundation, "West Causeway", -25f, 0f, 0f, -180f, 0.614f, 14f, 5f, new Vector3(0f, -0.2f, 0f), new Vector3(14f, 0.6f, 5f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(34, "tile_plinth_mtn", "", 2, 2, BaseModuleRole.Foundation, "West Bastion", -38f, 0f, 0f, 90f, 1f, 18.5f, 18.5f, new Vector3(0f, -6.94f, 0f), new Vector3(17.2f, 14.12f, 17.2f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(35, "mod_ew_phased_array", "mod_ew_phased_array_ruin", 2, 2, BaseModuleRole.RadarEw, "West Radar Dome", -38f, 0f, 0f, 90f, 1f, 12.2f, 13f, new Vector3(0f, 9f, 0f), new Vector3(11.2f, 18f, 11.2f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(36, "tile_bridge_span", "", 2, 2, BaseModuleRole.Foundation, "East Causeway", 23.5f, 0f, 0f, 0f, 0.4f, 14f, 5f, new Vector3(0f, -0.2f, 0f), new Vector3(14f, 0.6f, 5f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(37, "tile_plinth_mtn", "", 2, 2, BaseModuleRole.Foundation, "East Bastion", 35f, 0f, 0f, -90f, 1f, 18.5f, 18.5f, new Vector3(0f, -6.94f, 0f), new Vector3(17.2f, 14.12f, 17.2f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(38, "mod_sam_casemate", "mod_sam_casemate_ruin", 2, 2, BaseModuleRole.SamVls, "East SAM Casemate", 35f, 0f, 0f, -90f, 1f, 14.3f, 15f, new Vector3(0f, 4.2f, 0f), new Vector3(14f, 8.4f, 14f), GridMountKind.Missile, new Vector3(0f, 8.42f, 0f)),
        new BaseGridCell(39, "mod_vtol_helipad", "mod_vtol_helipad_ruin", 2, 2, BaseModuleRole.VtolPad, "Terrace Helipad", 0f, 0f, -29f, 0f, 1f, 24f, 24f, new Vector3(0f, 0.28f, 0f), new Vector3(23.4f, 0.56f, 23.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(40, "mod_power_turbine", "mod_power_turbine_ruin", 2, 2, BaseModuleRole.PowerCore, "Turbine Hall", 9f, 0f, -8.2f, -90f, 1f, 17.2f, 16f, new Vector3(0f, 4.8f, 0f), new Vector3(16.4f, 9.6f, 13.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(41, "mod_munitions_vault", "mod_munitions_vault_ruin", 2, 2, BaseModuleRole.MunitionsVault, "Ordnance Vault", -8.8f, 0f, -8.6f, 0f, 1f, 15.6f, 15.6f, new Vector3(0f, 3.25f, 0f), new Vector3(15f, 6.5f, 14f), GridMountKind.Store, new Vector3(0f, 6.5f, 0f)),
        new BaseGridCell(42, "mod_citadel_ops", "mod_citadel_ops_ruin", 2, 2, BaseModuleRole.CoreCitadel, "Command Citadel", 0f, 0f, 18.8f, 0f, 1f, 18.8f, 17.6f, new Vector3(0f, 13f, 0f), new Vector3(15.6f, 26f, 15.6f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(43, "mod_spire_tower", "mod_spire_tower_ruin", 2, 2, BaseModuleRole.RadarEw, "Signal Mast", 0f, 0f, 34.4f, 0f, 1f, 10f, 11f, new Vector3(0f, 24f, 0f), new Vector3(8.6f, 48f, 8.6f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(44, "tile_deck_center", "", 3, 3, BaseModuleRole.Foundation, "South Terrace", 0f, 0f, -20f, 0f, 1f, 42f, 32f, new Vector3(0f, -6.94f, -16f), new Vector3(42f, 14.12f, 32f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(45, "tile_deck_center", "", 3, 3, BaseModuleRole.Foundation, "North Terrace", 0f, 0f, 20f, -180f, 1f, 42f, 32f, new Vector3(0f, -6.94f, -16f), new Vector3(42f, 14.12f, 32f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(46, "tile_deck_apron_bay", "", 3, 3, BaseModuleRole.Foundation, "Terrace Bay 1", 0f, 0f, -10f, 0f, 1f, 42f, 20f, new Vector3(0f, -6.94f, 0f), new Vector3(42f, 14.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(47, "tile_deck_apron_bay", "", 3, 3, BaseModuleRole.Foundation, "Terrace Bay 2", 0f, 0f, 10f, -180f, 1f, 42f, 20f, new Vector3(0f, -6.94f, 0f), new Vector3(42f, 14.12f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(48, "tile_bridge_span", "", 3, 3, BaseModuleRole.Foundation, "SW Causeway", -16.768f, 0f, -47.768f, 135f, 0.4f, 14f, 5f, new Vector3(0f, -0.2f, 0f), new Vector3(14f, 0.6f, 5f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(49, "tile_plinth_mtn", "", 3, 3, BaseModuleRole.Foundation, "SW Bastion", -24.899f, 0f, -55.899f, 45f, 1f, 18.5f, 18.5f, new Vector3(0f, -6.94f, 0f), new Vector3(17.2f, 14.12f, 17.2f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(50, "mod_sam_casemate", "mod_sam_casemate_ruin", 3, 3, BaseModuleRole.SamVls, "SW SAM Casemate", -24.899f, 0f, -55.899f, 45f, 1f, 14.3f, 15f, new Vector3(0f, 4.2f, 0f), new Vector3(14f, 8.4f, 14f), GridMountKind.Missile, new Vector3(0f, 8.42f, 0f)),
        new BaseGridCell(51, "tile_bridge_span", "", 3, 3, BaseModuleRole.Foundation, "SE Causeway", 16.768f, 0f, -47.768f, 45f, 0.4f, 14f, 5f, new Vector3(0f, -0.2f, 0f), new Vector3(14f, 0.6f, 5f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(52, "tile_plinth_mtn", "", 3, 3, BaseModuleRole.Foundation, "SE Bastion", 24.899f, 0f, -55.899f, -45f, 1f, 18.5f, 18.5f, new Vector3(0f, -6.94f, 0f), new Vector3(17.2f, 14.12f, 17.2f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(53, "mod_ciws_barbette", "mod_ciws_barbette_ruin", 3, 3, BaseModuleRole.CiwsGun, "SE CIWS Barbette", 24.899f, 0f, -55.899f, -45f, 1f, 11.5f, 12.4f, new Vector3(0f, 3.2f, 0f), new Vector3(11f, 6.4f, 11f), GridMountKind.Gun, new Vector3(0f, 6.5f, 0f)),
        new BaseGridCell(54, "tile_bridge_span", "", 3, 3, BaseModuleRole.Foundation, "NE Causeway", 16.768f, 0f, 47.768f, -45f, 0.4f, 14f, 5f, new Vector3(0f, -0.2f, 0f), new Vector3(14f, 0.6f, 5f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(55, "tile_plinth_mtn", "", 3, 3, BaseModuleRole.Foundation, "NE Bastion", 24.899f, 0f, 55.899f, -135f, 1f, 18.5f, 18.5f, new Vector3(0f, -6.94f, 0f), new Vector3(17.2f, 14.12f, 17.2f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(56, "mod_sam_casemate", "mod_sam_casemate_ruin", 3, 3, BaseModuleRole.SamVls, "NE SAM Casemate", 24.899f, 0f, 55.899f, -135f, 1f, 14.3f, 15f, new Vector3(0f, 4.2f, 0f), new Vector3(14f, 8.4f, 14f), GridMountKind.Missile, new Vector3(0f, 8.42f, 0f)),
        new BaseGridCell(57, "tile_bridge_span", "", 3, 3, BaseModuleRole.Foundation, "NW Causeway", -16.768f, 0f, 47.768f, -135f, 0.4f, 14f, 5f, new Vector3(0f, -0.2f, 0f), new Vector3(14f, 0.6f, 5f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(58, "tile_plinth_mtn", "", 3, 3, BaseModuleRole.Foundation, "NW Bastion", -24.899f, 0f, 55.899f, 135f, 1f, 18.5f, 18.5f, new Vector3(0f, -6.94f, 0f), new Vector3(17.2f, 14.12f, 17.2f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(59, "mod_ciws_barbette", "mod_ciws_barbette_ruin", 3, 3, BaseModuleRole.CiwsGun, "NW CIWS Barbette", -24.899f, 0f, 55.899f, 135f, 1f, 11.5f, 12.4f, new Vector3(0f, 3.2f, 0f), new Vector3(11f, 6.4f, 11f), GridMountKind.Gun, new Vector3(0f, 6.5f, 0f)),
        new BaseGridCell(60, "tile_bridge_span", "", 3, 3, BaseModuleRole.Foundation, "West Causeway", -23.5f, 0f, -10f, -180f, 0.4f, 14f, 5f, new Vector3(0f, -0.2f, 0f), new Vector3(14f, 0.6f, 5f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(61, "tile_plinth_mtn", "", 3, 3, BaseModuleRole.Foundation, "West Bastion", -35f, 0f, -10f, 90f, 1f, 18.5f, 18.5f, new Vector3(0f, -6.94f, 0f), new Vector3(17.2f, 14.12f, 17.2f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(62, "mod_sam_casemate", "mod_sam_casemate_ruin", 3, 3, BaseModuleRole.SamVls, "West SAM Casemate", -35f, 0f, -10f, 90f, 1f, 14.3f, 15f, new Vector3(0f, 4.2f, 0f), new Vector3(14f, 8.4f, 14f), GridMountKind.Missile, new Vector3(0f, 8.42f, 0f)),
        new BaseGridCell(63, "tile_bridge_span", "", 3, 3, BaseModuleRole.Foundation, "Far West Causeway", -28.75f, 0f, 10f, -180f, 1.15f, 14f, 5f, new Vector3(0f, -0.2f, 0f), new Vector3(14f, 0.6f, 5f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(64, "tile_plinth_mtn", "", 3, 3, BaseModuleRole.Foundation, "Far West Bastion", -45.5f, 0f, 10f, 90f, 1f, 18.5f, 18.5f, new Vector3(0f, -6.94f, 0f), new Vector3(17.2f, 14.12f, 17.2f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(65, "mod_ew_phased_array", "mod_ew_phased_array_ruin", 3, 3, BaseModuleRole.RadarEw, "Far West Radar Dome", -45.5f, 0f, 10f, 90f, 1f, 12.2f, 13f, new Vector3(0f, 9f, 0f), new Vector3(11.2f, 18f, 11.2f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(66, "tile_bridge_span", "", 3, 3, BaseModuleRole.Foundation, "Far East Causeway", 28.75f, 0f, -10f, 0f, 1.15f, 14f, 5f, new Vector3(0f, -0.2f, 0f), new Vector3(14f, 0.6f, 5f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(67, "tile_plinth_mtn", "", 3, 3, BaseModuleRole.Foundation, "Far East Bastion", 45.5f, 0f, -10f, -90f, 1f, 18.5f, 18.5f, new Vector3(0f, -6.94f, 0f), new Vector3(17.2f, 14.12f, 17.2f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(68, "mod_sam_casemate", "mod_sam_casemate_ruin", 3, 3, BaseModuleRole.SamVls, "Far East SAM Casemate", 45.5f, 0f, -10f, -90f, 1f, 14.3f, 15f, new Vector3(0f, 4.2f, 0f), new Vector3(14f, 8.4f, 14f), GridMountKind.Missile, new Vector3(0f, 8.42f, 0f)),
        new BaseGridCell(69, "tile_bridge_span", "", 3, 3, BaseModuleRole.Foundation, "East Causeway", 23.5f, 0f, 10f, 0f, 0.4f, 14f, 5f, new Vector3(0f, -0.2f, 0f), new Vector3(14f, 0.6f, 5f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(70, "tile_plinth_mtn", "", 3, 3, BaseModuleRole.Foundation, "East Bastion", 35f, 0f, 10f, -90f, 1f, 18.5f, 18.5f, new Vector3(0f, -6.94f, 0f), new Vector3(17.2f, 14.12f, 17.2f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(71, "mod_ciws_barbette", "mod_ciws_barbette_ruin", 3, 3, BaseModuleRole.CiwsGun, "East CIWS Barbette", 35f, 0f, 10f, -90f, 1f, 11.5f, 12.4f, new Vector3(0f, 3.2f, 0f), new Vector3(11f, 6.4f, 11f), GridMountKind.Gun, new Vector3(0f, 6.5f, 0f)),
        new BaseGridCell(72, "mod_vtol_helipad", "mod_vtol_helipad_ruin", 3, 3, BaseModuleRole.VtolPad, "Terrace Helipad", 0f, 0f, -38.6f, 0f, 1f, 24f, 24f, new Vector3(0f, 0.28f, 0f), new Vector3(23.4f, 0.56f, 23.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(73, "mod_repair_has", "mod_repair_has_ruin", 3, 3, BaseModuleRole.RepairBay, "Repair Hangar", -8.4f, 0f, -16.6f, 0f, 1f, 18f, 18f, new Vector3(0f, 4.5f, 0f), new Vector3(17.6f, 9f, 17f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(74, "mod_power_turbine", "mod_power_turbine_ruin", 3, 3, BaseModuleRole.PowerCore, "Turbine Hall", 8.8f, 0f, -5.4f, -90f, 1f, 17.2f, 16f, new Vector3(0f, 4.8f, 0f), new Vector3(16.4f, 9.6f, 13.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(75, "mod_munitions_vault", "mod_munitions_vault_ruin", 3, 3, BaseModuleRole.MunitionsVault, "Ordnance Vault", -8.6f, 0f, 1.4f, 0f, 1f, 15.6f, 15.6f, new Vector3(0f, 3.25f, 0f), new Vector3(15f, 6.5f, 14f), GridMountKind.Store, new Vector3(0f, 6.5f, 0f)),
        new BaseGridCell(76, "mod_citadel_ops", "mod_citadel_ops_ruin", 3, 3, BaseModuleRole.CoreCitadel, "Command Citadel", 0f, 0f, 25.8f, 0f, 1f, 18.8f, 17.6f, new Vector3(0f, 13f, 0f), new Vector3(15.6f, 26f, 15.6f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(77, "mod_spire_tower", "mod_spire_tower_ruin", 3, 3, BaseModuleRole.RadarEw, "Signal Mast", 0f, 0f, 43.4f, 0f, 1f, 10f, 11f, new Vector3(0f, 24f, 0f), new Vector3(8.6f, 48f, 8.6f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
    };
}
