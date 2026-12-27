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
        new BaseGridCell(0, "tile_sea_caisson_deck", "", 1, 3, BaseModuleRole.Foundation, "Caisson -20,-20", -20f, 20f, -20f, 0f, 1f, 20f, 20f, new Vector3(0f, -2f, 0f), new Vector3(20f, 4f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(1, "tile_sea_caisson_deck", "", 1, 3, BaseModuleRole.Foundation, "Caisson 20,-20", 20f, 20f, -20f, 0f, 1f, 20f, 20f, new Vector3(0f, -2f, 0f), new Vector3(20f, 4f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(2, "tile_sea_caisson_deck", "", 1, 3, BaseModuleRole.Foundation, "Caisson 0,0", 0f, 20f, 0f, 0f, 1f, 20f, 20f, new Vector3(0f, -2f, 0f), new Vector3(20f, 4f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(3, "tile_sea_caisson_deck", "", 1, 3, BaseModuleRole.Foundation, "Caisson -20,20", -20f, 20f, 20f, 0f, 1f, 20f, 20f, new Vector3(0f, -2f, 0f), new Vector3(20f, 4f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(4, "tile_sea_caisson_deck", "", 1, 3, BaseModuleRole.Foundation, "Caisson 20,20", 20f, 20f, 20f, 0f, 1f, 20f, 20f, new Vector3(0f, -2f, 0f), new Vector3(20f, 4f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(5, "tile_deck_grid", "", 1, 3, BaseModuleRole.Foundation, "Deck Span 0,-20", 0f, 20f, -20f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(6, "tile_deck_grid", "", 1, 3, BaseModuleRole.Foundation, "Deck Span -20,0", -20f, 20f, 0f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(7, "tile_deck_grid", "", 1, 3, BaseModuleRole.Foundation, "Deck Span 20,0", 20f, 20f, 0f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(8, "tile_deck_grid", "", 1, 3, BaseModuleRole.Foundation, "Deck Span 0,20", 0f, 20f, 20f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(9, "tile_sea_caisson_deck", "", 2, 3, BaseModuleRole.Foundation, "VTOL Caisson W", -42f, 20f, 0f, 0f, 1f, 20f, 20f, new Vector3(0f, -2f, 0f), new Vector3(20f, 4f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(10, "tile_deck_apron_bay", "", 2, 3, BaseModuleRole.Foundation, "VTOL Deck Apron N", -42f, 20f, 20f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(11, "tile_deck_apron_bay", "", 3, 3, BaseModuleRole.Foundation, "VTOL Deck Apron S", -42f, 20f, -20f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(12, "tile_sea_caisson_deck", "", 2, 3, BaseModuleRole.Foundation, "Caisson East Radar Outrigger", 48f, 20f, 0f, 0f, 1f, 20f, 20f, new Vector3(0f, -2f, 0f), new Vector3(20f, 4f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(13, "tile_bridge_span", "", 2, 3, BaseModuleRole.Foundation, "Bridge East Radar Outrigger", 34f, 20f, 0f, 0f, 0.95f, 20f, 6.4f, new Vector3(0f, -0.8f, 0f), new Vector3(20f, 1.6f, 6.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(14, "mod_ew_phased_array", "mod_ew_phased_array_ruin", 2, 3, BaseModuleRole.RadarEw, "East Radar Outrigger", 48f, 20f, 0f, 0f, 1f, 12f, 12f, new Vector3(0f, 9f, 0f), new Vector3(11.6f, 18f, 11.6f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(15, "tile_sea_caisson_deck", "", 3, 3, BaseModuleRole.Foundation, "Caisson North SAM Outrigger", 0f, 20f, 48f, -90f, 1f, 20f, 20f, new Vector3(0f, -2f, 0f), new Vector3(20f, 4f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(16, "tile_bridge_span", "", 3, 3, BaseModuleRole.Foundation, "Bridge North SAM Outrigger", 0f, 20f, 34f, -90f, 0.95f, 20f, 6.4f, new Vector3(0f, -0.8f, 0f), new Vector3(20f, 1.6f, 6.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(17, "mod_sam_casemate", "mod_sam_casemate_ruin", 3, 3, BaseModuleRole.SamVls, "North SAM Outrigger", 0f, 20f, 48f, -90f, 1f, 14f, 14f, new Vector3(0f, 2.8f, 0f), new Vector3(14f, 5.6f, 14f), GridMountKind.Missile, new Vector3(0f, 5.4f, 0f)),
        new BaseGridCell(18, "tile_sea_caisson_deck", "", 3, 3, BaseModuleRole.Foundation, "Caisson South SAM Outrigger", 0f, 20f, -48f, 90f, 1f, 20f, 20f, new Vector3(0f, -2f, 0f), new Vector3(20f, 4f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(19, "tile_bridge_span", "", 3, 3, BaseModuleRole.Foundation, "Bridge South SAM Outrigger", 0f, 20f, -34f, -90f, 0.95f, 20f, 6.4f, new Vector3(0f, -0.8f, 0f), new Vector3(20f, 1.6f, 6.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(20, "mod_sam_casemate", "mod_sam_casemate_ruin", 3, 3, BaseModuleRole.SamVls, "South SAM Outrigger", 0f, 20f, -48f, 90f, 1f, 14f, 14f, new Vector3(0f, 2.8f, 0f), new Vector3(14f, 5.6f, 14f), GridMountKind.Missile, new Vector3(0f, 5.4f, 0f)),
        new BaseGridCell(21, "tile_sea_caisson_deck", "", 3, 3, BaseModuleRole.Foundation, "Caisson NE CIWS Outrigger", 48f, 20f, 28f, 0f, 1f, 20f, 20f, new Vector3(0f, -2f, 0f), new Vector3(20f, 4f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(22, "tile_bridge_span", "", 3, 3, BaseModuleRole.Foundation, "Bridge NE CIWS Outrigger", 48f, 20f, 14f, -90f, 0.95f, 20f, 6.4f, new Vector3(0f, -0.8f, 0f), new Vector3(20f, 1.6f, 6.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(23, "mod_ciws_barbette", "mod_ciws_barbette_ruin", 3, 3, BaseModuleRole.CiwsGun, "NE CIWS Outrigger", 48f, 20f, 28f, 0f, 1f, 11f, 11f, new Vector3(0f, 2.7f, 0f), new Vector3(11f, 5.4f, 11f), GridMountKind.Gun, new Vector3(0f, 5.2f, 0f)),
        new BaseGridCell(24, "tile_sea_caisson_deck", "", 3, 3, BaseModuleRole.Foundation, "Caisson SE CIWS Outrigger", 48f, 20f, -28f, 0f, 1f, 20f, 20f, new Vector3(0f, -2f, 0f), new Vector3(20f, 4f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(25, "tile_bridge_span", "", 3, 3, BaseModuleRole.Foundation, "Bridge SE CIWS Outrigger", 48f, 20f, -14f, -90f, 0.95f, 20f, 6.4f, new Vector3(0f, -0.8f, 0f), new Vector3(20f, 1.6f, 6.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(26, "mod_ciws_barbette", "mod_ciws_barbette_ruin", 3, 3, BaseModuleRole.CiwsGun, "SE CIWS Outrigger", 48f, 20f, -28f, 0f, 1f, 11f, 11f, new Vector3(0f, 2.7f, 0f), new Vector3(11f, 5.4f, 11f), GridMountKind.Gun, new Vector3(0f, 5.2f, 0f)),
        new BaseGridCell(27, "mod_citadel_ops", "mod_citadel_ops_ruin", 1, 3, BaseModuleRole.CoreCitadel, "Naval Citadel", 0f, 20f, 0f, -180f, 1f, 18f, 14f, new Vector3(0f, 12f, 0f), new Vector3(18f, 24f, 14f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(28, "mod_spire_tower", "mod_spire_tower_ruin", 1, 3, BaseModuleRole.RadarEw, "Naval EW Spire", 0f, 20f, 20f, 0f, 1f, 10f, 10f, new Vector3(0f, 24f, 0f), new Vector3(8f, 48f, 8f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(29, "mod_power_turbine", "mod_power_turbine_ruin", 1, 3, BaseModuleRole.PowerCore, "Turbine Hall", 20f, 20f, 0f, -90f, 1f, 17f, 13.5f, new Vector3(0f, 4.9f, 0f), new Vector3(16.8f, 9.8f, 13.2f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(30, "mod_sam_casemate", "mod_sam_casemate_ruin", 1, 3, BaseModuleRole.SamVls, "SW SAM Casemate", -20f, 20f, -20f, -180f, 1f, 14f, 14f, new Vector3(0f, 2.8f, 0f), new Vector3(14f, 5.6f, 14f), GridMountKind.Missile, new Vector3(0f, 5.4f, 0f)),
        new BaseGridCell(31, "mod_ciws_barbette", "mod_ciws_barbette_ruin", 1, 3, BaseModuleRole.CiwsGun, "SE CIWS Barbette", 20f, 20f, -20f, -180f, 1f, 11f, 11f, new Vector3(0f, 2.7f, 0f), new Vector3(11f, 5.4f, 11f), GridMountKind.Gun, new Vector3(0f, 5.2f, 0f)),
        new BaseGridCell(32, "mod_repair_has", "mod_repair_has_ruin", 2, 3, BaseModuleRole.RepairBay, "Deck Repair HAS", -20f, 20f, 20f, -90f, 1f, 18f, 17f, new Vector3(0f, 4.7f, 0f), new Vector3(18f, 9.4f, 17f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(33, "mod_munitions_vault", "mod_munitions_vault_ruin", 2, 3, BaseModuleRole.MunitionsVault, "Ordance Magazine", 20f, 20f, 20f, 0f, 1f, 15.5f, 13.5f, new Vector3(0f, 3.3f, 0f), new Vector3(15.2f, 6.6f, 13.2f), GridMountKind.Store, new Vector3(0f, 6.5f, 0f)),
        new BaseGridCell(34, "mod_vtol_helipad", "mod_vtol_helipad_ruin", 2, 3, BaseModuleRole.VtolPad, "Offshore VTOL Pad", -42f, 20f, 0f, 0f, 1f, 24f, 24f, new Vector3(0f, 0.12f, 0f), new Vector3(24f, 0.24f, 24f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(35, "mod_ciws_barbette", "mod_ciws_barbette_ruin", 3, 3, BaseModuleRole.CiwsGun, "W Deck CIWS", -20f, 20f, 0f, -90f, 1f, 11f, 11f, new Vector3(0f, 2.7f, 0f), new Vector3(11f, 5.4f, 11f), GridMountKind.Gun, new Vector3(0f, 5.2f, 0f)),
    };

    private static readonly BaseGridCell[] FlatCells =
    {
        new BaseGridCell(0, "tile_rampart_corner", "", 1, 1, BaseModuleRole.Foundation, "Bastion -40,-40", -40f, 0f, -40f, -180f, 1f, 14f, 14f, new Vector3(0f, 2f, 0f), new Vector3(12f, 6f, 12f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(1, "tile_rampart_corner", "", 1, 1, BaseModuleRole.Foundation, "Bastion 40,-40", 40f, 0f, -40f, 90f, 1f, 14f, 14f, new Vector3(0f, 2f, 0f), new Vector3(12f, 6f, 12f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(2, "tile_rampart_corner", "", 1, 1, BaseModuleRole.Foundation, "Bastion 40,40", 40f, 0f, 40f, 0f, 1f, 14f, 14f, new Vector3(0f, 2f, 0f), new Vector3(12f, 6f, 12f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(3, "tile_rampart_corner", "", 1, 1, BaseModuleRole.Foundation, "Bastion -40,40", -40f, 0f, 40f, -90f, 1f, 14f, 14f, new Vector3(0f, 2f, 0f), new Vector3(12f, 6f, 12f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(4, "tile_rampart_wall", "", 1, 1, BaseModuleRole.Foundation, "S Wall -20", -20f, 0f, -40f, -180f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(5, "tile_rampart_wall", "", 1, 1, BaseModuleRole.Foundation, "N Wall -20", -20f, 0f, 40f, 0f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(6, "tile_rampart_wall", "", 1, 1, BaseModuleRole.Foundation, "E Wall -20", 40f, 0f, -20f, 90f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(7, "tile_rampart_wall", "", 1, 1, BaseModuleRole.Foundation, "W Wall -20", -40f, 0f, -20f, -90f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(8, "tile_rampart_gate", "", 1, 1, BaseModuleRole.Foundation, "South Gatehouse", 0f, 0f, -40f, -180f, 1f, 20f, 12f, new Vector3(0f, 3f, 0f), new Vector3(20f, 7f, 8f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(9, "tile_rampart_wall", "", 1, 1, BaseModuleRole.Foundation, "N Wall 0", 0f, 0f, 40f, 0f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(10, "tile_rampart_wall", "", 1, 1, BaseModuleRole.Foundation, "E Wall 0", 40f, 0f, 0f, 90f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(11, "tile_rampart_wall", "", 1, 1, BaseModuleRole.Foundation, "W Wall 0", -40f, 0f, 0f, -90f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(12, "tile_rampart_wall", "", 1, 1, BaseModuleRole.Foundation, "S Wall 20", 20f, 0f, -40f, -180f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(13, "tile_rampart_wall", "", 1, 1, BaseModuleRole.Foundation, "N Wall 20", 20f, 0f, 40f, 0f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(14, "tile_rampart_wall", "", 1, 1, BaseModuleRole.Foundation, "E Wall 20", 40f, 0f, 20f, 90f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(15, "tile_rampart_wall", "", 1, 1, BaseModuleRole.Foundation, "W Wall 20", -40f, 0f, 20f, -90f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(16, "tile_deck_grid", "", 1, 1, BaseModuleRole.Foundation, "Yard -20,-20", -20f, 0f, -20f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(17, "tile_deck_grid", "", 1, 1, BaseModuleRole.Foundation, "Yard -20,0", -20f, 0f, 0f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(18, "tile_deck_grid", "", 1, 1, BaseModuleRole.Foundation, "Yard -20,20", -20f, 0f, 20f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(19, "tile_deck_grid", "", 1, 1, BaseModuleRole.Foundation, "Yard 0,-20", 0f, 0f, -20f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(20, "tile_deck_grid", "", 1, 1, BaseModuleRole.Foundation, "Yard 0,0", 0f, 0f, 0f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(21, "tile_deck_grid", "", 1, 1, BaseModuleRole.Foundation, "Yard 0,20", 0f, 0f, 20f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(22, "tile_deck_grid", "", 1, 1, BaseModuleRole.Foundation, "Yard 20,-20", 20f, 0f, -20f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(23, "tile_deck_grid", "", 1, 1, BaseModuleRole.Foundation, "Yard 20,0", 20f, 0f, 0f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(24, "tile_deck_grid", "", 1, 1, BaseModuleRole.Foundation, "Yard 20,20", 20f, 0f, 20f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(25, "tile_rampart_corner", "", 2, 2, BaseModuleRole.Foundation, "Bastion -50,-50", -50f, 0f, -50f, -180f, 1f, 14f, 14f, new Vector3(0f, 2f, 0f), new Vector3(12f, 6f, 12f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(26, "tile_rampart_corner", "", 2, 2, BaseModuleRole.Foundation, "Bastion 50,-50", 50f, 0f, -50f, 90f, 1f, 14f, 14f, new Vector3(0f, 2f, 0f), new Vector3(12f, 6f, 12f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(27, "tile_rampart_corner", "", 2, 2, BaseModuleRole.Foundation, "Bastion 50,50", 50f, 0f, 50f, 0f, 1f, 14f, 14f, new Vector3(0f, 2f, 0f), new Vector3(12f, 6f, 12f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(28, "tile_rampart_corner", "", 2, 2, BaseModuleRole.Foundation, "Bastion -50,50", -50f, 0f, 50f, -90f, 1f, 14f, 14f, new Vector3(0f, 2f, 0f), new Vector3(12f, 6f, 12f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(29, "tile_rampart_wall", "", 2, 2, BaseModuleRole.Foundation, "S Wall -30", -30f, 0f, -50f, -180f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(30, "tile_rampart_wall", "", 2, 2, BaseModuleRole.Foundation, "N Wall -30", -30f, 0f, 50f, 0f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(31, "tile_rampart_wall", "", 2, 2, BaseModuleRole.Foundation, "E Wall -30", 50f, 0f, -30f, 90f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(32, "tile_rampart_wall", "", 2, 2, BaseModuleRole.Foundation, "W Wall -30", -50f, 0f, -30f, -90f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(33, "tile_rampart_wall", "", 2, 2, BaseModuleRole.Foundation, "S Wall -10", -10f, 0f, -50f, -180f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(34, "tile_rampart_wall", "", 2, 2, BaseModuleRole.Foundation, "N Wall -10", -10f, 0f, 50f, 0f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(35, "tile_rampart_wall", "", 2, 2, BaseModuleRole.Foundation, "E Wall -10", 50f, 0f, -10f, 90f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(36, "tile_rampart_wall", "", 2, 2, BaseModuleRole.Foundation, "W Wall -10", -50f, 0f, -10f, -90f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(37, "tile_rampart_wall", "", 2, 2, BaseModuleRole.Foundation, "S Wall 10", 10f, 0f, -50f, -180f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(38, "tile_rampart_wall", "", 2, 2, BaseModuleRole.Foundation, "N Wall 10", 10f, 0f, 50f, 0f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(39, "tile_rampart_wall", "", 2, 2, BaseModuleRole.Foundation, "E Wall 10", 50f, 0f, 10f, 90f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(40, "tile_rampart_wall", "", 2, 2, BaseModuleRole.Foundation, "W Wall 10", -50f, 0f, 10f, -90f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(41, "tile_rampart_wall", "", 2, 2, BaseModuleRole.Foundation, "S Wall 30", 30f, 0f, -50f, -180f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(42, "tile_rampart_wall", "", 2, 2, BaseModuleRole.Foundation, "N Wall 30", 30f, 0f, 50f, 0f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(43, "tile_rampart_wall", "", 2, 2, BaseModuleRole.Foundation, "E Wall 30", 50f, 0f, 30f, 90f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(44, "tile_rampart_wall", "", 2, 2, BaseModuleRole.Foundation, "W Wall 30", -50f, 0f, 30f, -90f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(45, "tile_deck_grid", "", 2, 2, BaseModuleRole.Foundation, "Yard -30,-30", -30f, 0f, -30f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(46, "tile_deck_grid", "", 2, 2, BaseModuleRole.Foundation, "Yard -30,-10", -30f, 0f, -10f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(47, "tile_deck_grid", "", 2, 2, BaseModuleRole.Foundation, "Yard -30,10", -30f, 0f, 10f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(48, "tile_deck_grid", "", 2, 2, BaseModuleRole.Foundation, "Yard -30,30", -30f, 0f, 30f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(49, "tile_deck_grid", "", 2, 2, BaseModuleRole.Foundation, "Yard -10,-30", -10f, 0f, -30f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(50, "tile_deck_grid", "", 2, 2, BaseModuleRole.Foundation, "Yard -10,-10", -10f, 0f, -10f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(51, "tile_deck_grid", "", 2, 2, BaseModuleRole.Foundation, "Yard -10,10", -10f, 0f, 10f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(52, "tile_deck_grid", "", 2, 2, BaseModuleRole.Foundation, "Yard -10,30", -10f, 0f, 30f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(53, "tile_deck_grid", "", 2, 2, BaseModuleRole.Foundation, "Yard 10,-30", 10f, 0f, -30f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(54, "tile_deck_grid", "", 2, 2, BaseModuleRole.Foundation, "Yard 10,-10", 10f, 0f, -10f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(55, "tile_deck_grid", "", 2, 2, BaseModuleRole.Foundation, "Yard 10,10", 10f, 0f, 10f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(56, "tile_deck_grid", "", 2, 2, BaseModuleRole.Foundation, "Yard 10,30", 10f, 0f, 30f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(57, "tile_deck_grid", "", 2, 2, BaseModuleRole.Foundation, "Yard 30,-30", 30f, 0f, -30f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(58, "tile_deck_grid", "", 2, 2, BaseModuleRole.Foundation, "Yard 30,-10", 30f, 0f, -10f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(59, "tile_deck_grid", "", 2, 2, BaseModuleRole.Foundation, "Yard 30,10", 30f, 0f, 10f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(60, "tile_deck_grid", "", 2, 2, BaseModuleRole.Foundation, "Yard 30,30", 30f, 0f, 30f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(61, "tile_rampart_corner", "", 3, 3, BaseModuleRole.Foundation, "Bastion -60,-60", -60f, 0f, -60f, -180f, 1f, 14f, 14f, new Vector3(0f, 2f, 0f), new Vector3(12f, 6f, 12f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(62, "tile_rampart_corner", "", 3, 3, BaseModuleRole.Foundation, "Bastion 60,-60", 60f, 0f, -60f, 90f, 1f, 14f, 14f, new Vector3(0f, 2f, 0f), new Vector3(12f, 6f, 12f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(63, "tile_rampart_corner", "", 3, 3, BaseModuleRole.Foundation, "Bastion 60,60", 60f, 0f, 60f, 0f, 1f, 14f, 14f, new Vector3(0f, 2f, 0f), new Vector3(12f, 6f, 12f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(64, "tile_rampart_corner", "", 3, 3, BaseModuleRole.Foundation, "Bastion -60,60", -60f, 0f, 60f, -90f, 1f, 14f, 14f, new Vector3(0f, 2f, 0f), new Vector3(12f, 6f, 12f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(65, "tile_rampart_wall", "", 3, 3, BaseModuleRole.Foundation, "S Wall -40", -40f, 0f, -60f, -180f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(66, "tile_rampart_wall", "", 3, 3, BaseModuleRole.Foundation, "N Wall -40", -40f, 0f, 60f, 0f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(67, "tile_rampart_wall", "", 3, 3, BaseModuleRole.Foundation, "E Wall -40", 60f, 0f, -40f, 90f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(68, "tile_rampart_wall", "", 3, 3, BaseModuleRole.Foundation, "W Wall -40", -60f, 0f, -40f, -90f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(69, "tile_rampart_wall", "", 3, 3, BaseModuleRole.Foundation, "S Wall -20", -20f, 0f, -60f, -180f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(70, "tile_rampart_wall", "", 3, 3, BaseModuleRole.Foundation, "N Wall -20", -20f, 0f, 60f, 0f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(71, "tile_rampart_wall", "", 3, 3, BaseModuleRole.Foundation, "E Wall -20", 60f, 0f, -20f, 90f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(72, "tile_rampart_wall", "", 3, 3, BaseModuleRole.Foundation, "W Wall -20", -60f, 0f, -20f, -90f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(73, "tile_rampart_gate", "", 3, 3, BaseModuleRole.Foundation, "South Gatehouse", 0f, 0f, -60f, -180f, 1f, 20f, 12f, new Vector3(0f, 3f, 0f), new Vector3(20f, 7f, 8f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(74, "tile_rampart_wall", "", 3, 3, BaseModuleRole.Foundation, "N Wall 0", 0f, 0f, 60f, 0f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(75, "tile_rampart_wall", "", 3, 3, BaseModuleRole.Foundation, "E Wall 0", 60f, 0f, 0f, 90f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(76, "tile_rampart_wall", "", 3, 3, BaseModuleRole.Foundation, "W Wall 0", -60f, 0f, 0f, -90f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(77, "tile_rampart_wall", "", 3, 3, BaseModuleRole.Foundation, "S Wall 20", 20f, 0f, -60f, -180f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(78, "tile_rampart_wall", "", 3, 3, BaseModuleRole.Foundation, "N Wall 20", 20f, 0f, 60f, 0f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(79, "tile_rampart_wall", "", 3, 3, BaseModuleRole.Foundation, "E Wall 20", 60f, 0f, 20f, 90f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(80, "tile_rampart_wall", "", 3, 3, BaseModuleRole.Foundation, "W Wall 20", -60f, 0f, 20f, -90f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(81, "tile_rampart_wall", "", 3, 3, BaseModuleRole.Foundation, "S Wall 40", 40f, 0f, -60f, -180f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(82, "tile_rampart_wall", "", 3, 3, BaseModuleRole.Foundation, "N Wall 40", 40f, 0f, 60f, 0f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(83, "tile_rampart_wall", "", 3, 3, BaseModuleRole.Foundation, "E Wall 40", 60f, 0f, 40f, 90f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(84, "tile_rampart_wall", "", 3, 3, BaseModuleRole.Foundation, "W Wall 40", -60f, 0f, 40f, -90f, 1f, 20f, 10f, new Vector3(0f, 2f, 0f), new Vector3(20f, 6f, 7f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(85, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard -40,-40", -40f, 0f, -40f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(86, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard -40,-20", -40f, 0f, -20f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(87, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard -40,0", -40f, 0f, 0f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(88, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard -40,20", -40f, 0f, 20f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(89, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard -40,40", -40f, 0f, 40f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(90, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard -20,-40", -20f, 0f, -40f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(91, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard -20,-20", -20f, 0f, -20f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(92, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard -20,0", -20f, 0f, 0f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(93, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard -20,20", -20f, 0f, 20f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(94, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard -20,40", -20f, 0f, 40f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(95, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard 0,-40", 0f, 0f, -40f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(96, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard 0,-20", 0f, 0f, -20f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(97, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard 0,0", 0f, 0f, 0f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(98, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard 0,20", 0f, 0f, 20f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(99, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard 0,40", 0f, 0f, 40f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(100, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard 20,-40", 20f, 0f, -40f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(101, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard 20,-20", 20f, 0f, -20f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(102, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard 20,0", 20f, 0f, 0f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(103, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard 20,20", 20f, 0f, 20f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(104, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard 20,40", 20f, 0f, 40f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(105, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard 40,-40", 40f, 0f, -40f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(106, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard 40,-20", 40f, 0f, -20f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(107, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard 40,0", 40f, 0f, 0f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(108, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard 40,20", 40f, 0f, 20f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(109, "tile_deck_grid", "", 3, 3, BaseModuleRole.Foundation, "Yard 40,40", 40f, 0f, 40f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(110, "mod_citadel_ops", "mod_citadel_ops_ruin", 1, 3, BaseModuleRole.CoreCitadel, "Fortress Citadel", 0f, 0f, 0f, -180f, 1f, 18f, 14f, new Vector3(0f, 12f, 0f), new Vector3(18f, 24f, 14f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(111, "mod_spire_tower", "mod_spire_tower_ruin", 1, 3, BaseModuleRole.RadarEw, "Command EW Spire", 0f, 0f, 22f, 0f, 1f, 10f, 10f, new Vector3(0f, 24f, 0f), new Vector3(8f, 48f, 8f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(112, "mod_power_turbine", "mod_power_turbine_ruin", 1, 3, BaseModuleRole.PowerCore, "Powerhouse", 22f, 0f, 0f, -90f, 1f, 17f, 13.5f, new Vector3(0f, 4.9f, 0f), new Vector3(16.8f, 9.8f, 13.2f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(113, "mod_sam_casemate", "mod_sam_casemate_ruin", 1, 3, BaseModuleRole.SamVls, "NW SAM Casemate", -22f, 0f, 22f, -90f, 1f, 14f, 14f, new Vector3(0f, 2.8f, 0f), new Vector3(14f, 5.6f, 14f), GridMountKind.Missile, new Vector3(0f, 5.4f, 0f)),
        new BaseGridCell(114, "mod_ciws_barbette", "mod_ciws_barbette_ruin", 1, 3, BaseModuleRole.CiwsGun, "SE Gate CIWS", 22f, 0f, -22f, -180f, 1f, 11f, 11f, new Vector3(0f, 2.7f, 0f), new Vector3(11f, 5.4f, 11f), GridMountKind.Gun, new Vector3(0f, 5.2f, 0f)),
        new BaseGridCell(115, "mod_repair_has", "mod_repair_has_ruin", 2, 3, BaseModuleRole.RepairBay, "Vehicle Repair HAS", -24f, 0f, 0f, 90f, 1f, 18f, 17f, new Vector3(0f, 4.7f, 0f), new Vector3(18f, 9.4f, 17f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(116, "mod_vtol_helipad", "mod_vtol_helipad_ruin", 2, 3, BaseModuleRole.VtolPad, "Courtyard VTOL Pad", 22f, 0f, 22f, 0f, 1f, 24f, 24f, new Vector3(0f, 0.12f, 0f), new Vector3(24f, 0.24f, 24f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(117, "mod_munitions_vault", "mod_munitions_vault_ruin", 2, 3, BaseModuleRole.MunitionsVault, "Bunker Magazine", -22f, 0f, -22f, -180f, 1f, 15.5f, 13.5f, new Vector3(0f, 3.3f, 0f), new Vector3(15.2f, 6.6f, 13.2f), GridMountKind.Store, new Vector3(0f, 6.5f, 0f)),
        new BaseGridCell(118, "mod_ew_phased_array", "mod_ew_phased_array_ruin", 3, 3, BaseModuleRole.RadarEw, "North Array Tower", -43f, 0f, 43f, 0f, 1f, 12f, 12f, new Vector3(0f, 9f, 0f), new Vector3(11.6f, 18f, 11.6f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(119, "mod_sam_casemate", "mod_sam_casemate_ruin", 3, 3, BaseModuleRole.SamVls, "NE Outer SAM", 43f, 0f, 43f, 0f, 1f, 14f, 14f, new Vector3(0f, 2.8f, 0f), new Vector3(14f, 5.6f, 14f), GridMountKind.Missile, new Vector3(0f, 5.4f, 0f)),
        new BaseGridCell(120, "mod_sam_casemate", "mod_sam_casemate_ruin", 3, 3, BaseModuleRole.SamVls, "SW Outer SAM", -43f, 0f, -43f, -180f, 1f, 14f, 14f, new Vector3(0f, 2.8f, 0f), new Vector3(14f, 5.6f, 14f), GridMountKind.Missile, new Vector3(0f, 5.4f, 0f)),
        new BaseGridCell(121, "mod_ciws_barbette", "mod_ciws_barbette_ruin", 3, 3, BaseModuleRole.CiwsGun, "NW Bastion CIWS", -43f, 0f, 0f, -90f, 1f, 11f, 11f, new Vector3(0f, 2.7f, 0f), new Vector3(11f, 5.4f, 11f), GridMountKind.Gun, new Vector3(0f, 5.2f, 0f)),
    };

    private static readonly BaseGridCell[] MountainCells =
    {
        new BaseGridCell(0, "tile_deck_center", "", 1, 3, BaseModuleRole.Foundation, "Center Citadel Plaza", 0f, 0f, 0f, 0f, 1f, 40f, 40f, new Vector3(0f, -2f, 0f), new Vector3(38f, 4f, 38f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(1, "tile_deck_apron_bay", "", 1, 3, BaseModuleRole.Foundation, "Ridge Apron Bay 1", 0f, 0f, 30f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(2, "tile_deck_apron_bay", "", 2, 3, BaseModuleRole.Foundation, "Ridge Apron Bay 2", 0f, 0f, 50f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(3, "tile_deck_apron_bay", "", 3, 3, BaseModuleRole.Foundation, "Ridge Apron Bay 3", 0f, 0f, 72f, 0f, 1f, 20f, 20f, new Vector3(0f, -1.5f, 0f), new Vector3(20f, 3f, 20f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(4, "tile_plinth_mtn", "", 2, 3, BaseModuleRole.Foundation, "Apron Pier Mid", 0f, -2f, 50f, 0f, 1f, 18f, 18f, new Vector3(0f, -4f, 0f), new Vector3(18f, 8f, 18f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(5, "tile_plinth_mtn", "", 3, 3, BaseModuleRole.Foundation, "Apron Pier Far", 0f, -2f, 74f, 0f, 1f, 18f, 18f, new Vector3(0f, -4f, 0f), new Vector3(18f, 8f, 18f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(6, "mod_spire_tower", "mod_spire_tower_ruin", 1, 3, BaseModuleRole.RadarEw, "EW Lattice Spire", 0f, 0f, 4.5f, 0f, 1f, 10f, 10f, new Vector3(0f, 24f, 0f), new Vector3(8f, 48f, 8f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(7, "mod_citadel_ops", "mod_citadel_ops_ruin", 1, 3, BaseModuleRole.CoreCitadel, "Command Citadel", 0f, 0f, -11.5f, -180f, 1f, 18f, 14f, new Vector3(0f, 12f, 0f), new Vector3(18f, 24f, 14f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(8, "mod_power_turbine", "mod_power_turbine_ruin", 1, 3, BaseModuleRole.PowerCore, "Turbine Powerhouse", 0f, 0f, 30f, -90f, 1f, 17f, 13.5f, new Vector3(0f, 4.9f, 0f), new Vector3(16.8f, 9.8f, 13.2f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(9, "mod_vtol_helipad", "mod_vtol_helipad_ruin", 2, 3, BaseModuleRole.VtolPad, "Summit VTOL Pad", 0f, 0f, 51f, 0f, 1f, 24f, 24f, new Vector3(0f, 0.12f, 0f), new Vector3(24f, 0.24f, 24f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(10, "mod_repair_has", "mod_repair_has_ruin", 3, 3, BaseModuleRole.RepairBay, "Ridge Repair HAS", 0f, 0f, 74.5f, -180f, 1f, 18f, 17f, new Vector3(0f, 4.7f, 0f), new Vector3(18f, 9.4f, 17f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(11, "tile_bridge_span", "", 1, 3, BaseModuleRole.Foundation, "Bridge SW SAM Casemate", -13.05f, 0f, -24.55f, 118f, 0.84f, 20f, 6.4f, new Vector3(0f, -0.8f, 0f), new Vector3(20f, 1.6f, 6.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(12, "tile_plinth_mtn", "", 1, 3, BaseModuleRole.Foundation, "Plinth SW SAM Casemate", -20.19f, 0f, -37.97f, 208f, 1f, 18f, 18f, new Vector3(0f, -4f, 0f), new Vector3(18f, 8f, 18f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(13, "mod_sam_casemate", "mod_sam_casemate_ruin", 1, 3, BaseModuleRole.SamVls, "SW SAM Casemate", -20.19f, 0f, -37.97f, 208f, 1f, 14f, 14f, new Vector3(0f, 2.8f, 0f), new Vector3(14f, 5.6f, 14f), GridMountKind.Missile, new Vector3(0f, 5.4f, 0f)),
        new BaseGridCell(14, "tile_bridge_span", "", 1, 3, BaseModuleRole.Foundation, "Bridge SE SAM Casemate", 13.05f, 0f, -24.55f, 62f, 0.84f, 20f, 6.4f, new Vector3(0f, -0.8f, 0f), new Vector3(20f, 1.6f, 6.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(15, "tile_plinth_mtn", "", 1, 3, BaseModuleRole.Foundation, "Plinth SE SAM Casemate", 20.19f, 0f, -37.97f, 152f, 1f, 18f, 18f, new Vector3(0f, -4f, 0f), new Vector3(18f, 8f, 18f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(16, "mod_sam_casemate", "mod_sam_casemate_ruin", 1, 3, BaseModuleRole.SamVls, "SE SAM Casemate", 20.19f, 0f, -37.97f, 152f, 1f, 14f, 14f, new Vector3(0f, 2.8f, 0f), new Vector3(14f, 5.6f, 14f), GridMountKind.Missile, new Vector3(0f, 5.4f, 0f)),
        new BaseGridCell(17, "tile_bridge_span", "", 1, 3, BaseModuleRole.Foundation, "Bridge W CIWS Barbette", -26.91f, 0f, -8.75f, 162f, 0.89f, 20f, 6.4f, new Vector3(0f, -0.8f, 0f), new Vector3(20f, 1.6f, 6.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(18, "tile_plinth_mtn", "", 1, 3, BaseModuleRole.Foundation, "Plinth W CIWS Barbette", -41.85f, 0f, -13.6f, 252f, 1f, 18f, 18f, new Vector3(0f, -4f, 0f), new Vector3(18f, 8f, 18f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(19, "mod_ciws_barbette", "mod_ciws_barbette_ruin", 1, 3, BaseModuleRole.CiwsGun, "W CIWS Barbette", -41.85f, 0f, -13.6f, 252f, 1f, 11f, 11f, new Vector3(0f, 2.7f, 0f), new Vector3(11f, 5.4f, 11f), GridMountKind.Gun, new Vector3(0f, 5.2f, 0f)),
        new BaseGridCell(20, "tile_bridge_span", "", 2, 3, BaseModuleRole.Foundation, "Bridge E CIWS Barbette", 26.91f, 0f, -8.75f, 18f, 0.89f, 20f, 6.4f, new Vector3(0f, -0.8f, 0f), new Vector3(20f, 1.6f, 6.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(21, "tile_plinth_mtn", "", 2, 3, BaseModuleRole.Foundation, "Plinth E CIWS Barbette", 41.85f, 0f, -13.6f, 108f, 1f, 18f, 18f, new Vector3(0f, -4f, 0f), new Vector3(18f, 8f, 18f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(22, "mod_ciws_barbette", "mod_ciws_barbette_ruin", 2, 3, BaseModuleRole.CiwsGun, "E CIWS Barbette", 41.85f, 0f, -13.6f, 108f, 1f, 11f, 11f, new Vector3(0f, 2.7f, 0f), new Vector3(11f, 5.4f, 11f), GridMountKind.Gun, new Vector3(0f, 5.2f, 0f)),
        new BaseGridCell(23, "tile_bridge_span", "", 2, 3, BaseModuleRole.Foundation, "Bridge NW Phased Radar", -24.94f, 0f, 14.4f, -150f, 0.94f, 20f, 6.4f, new Vector3(0f, -0.8f, 0f), new Vector3(20f, 1.6f, 6.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(24, "tile_plinth_mtn", "", 2, 3, BaseModuleRole.Foundation, "Plinth NW Phased Radar", -38.97f, 0f, 22.5f, -60f, 1f, 18f, 18f, new Vector3(0f, -4f, 0f), new Vector3(18f, 8f, 18f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(25, "mod_ew_phased_array", "mod_ew_phased_array_ruin", 2, 3, BaseModuleRole.RadarEw, "NW Phased Radar", -38.97f, 0f, 22.5f, -60f, 1f, 12f, 12f, new Vector3(0f, 9f, 0f), new Vector3(11.6f, 18f, 11.6f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(26, "tile_bridge_span", "", 2, 3, BaseModuleRole.Foundation, "Bridge NE Ordnance Vault", 24.94f, 0f, 14.4f, -30f, 0.94f, 20f, 6.4f, new Vector3(0f, -0.8f, 0f), new Vector3(20f, 1.6f, 6.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(27, "tile_plinth_mtn", "", 2, 3, BaseModuleRole.Foundation, "Plinth NE Ordnance Vault", 38.97f, 0f, 22.5f, 60f, 1f, 18f, 18f, new Vector3(0f, -4f, 0f), new Vector3(18f, 8f, 18f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(28, "mod_munitions_vault", "mod_munitions_vault_ruin", 2, 3, BaseModuleRole.MunitionsVault, "NE Ordnance Vault", 38.97f, 0f, 22.5f, 60f, 1f, 15.5f, 13.5f, new Vector3(0f, 3.3f, 0f), new Vector3(15.2f, 6.6f, 13.2f), GridMountKind.Store, new Vector3(0f, 6.5f, 0f)),
        new BaseGridCell(29, "tile_bridge_span", "", 3, 3, BaseModuleRole.Foundation, "Outer Link WSW Outer SAM", -33.84f, 0f, -38.91f, 176f, 1.369f, 20f, 6.4f, new Vector3(0f, -0.8f, 0f), new Vector3(20f, 1.6f, 6.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(30, "tile_plinth_mtn", "", 3, 3, BaseModuleRole.Foundation, "Plinth WSW Outer SAM", -47.49f, 0f, -39.85f, 230f, 1f, 18f, 18f, new Vector3(0f, -4f, 0f), new Vector3(18f, 8f, 18f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(31, "mod_sam_casemate", "mod_sam_casemate_ruin", 3, 3, BaseModuleRole.SamVls, "WSW Outer SAM", -47.49f, 0f, -39.85f, 230f, 1f, 14f, 14f, new Vector3(0f, 2.8f, 0f), new Vector3(14f, 5.6f, 14f), GridMountKind.Missile, new Vector3(0f, 5.4f, 0f)),
        new BaseGridCell(32, "tile_bridge_span", "", 3, 3, BaseModuleRole.Foundation, "Outer Link ESE Outer SAM", 33.84f, 0f, -38.91f, 4f, 1.369f, 20f, 6.4f, new Vector3(0f, -0.8f, 0f), new Vector3(20f, 1.6f, 6.4f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(33, "tile_plinth_mtn", "", 3, 3, BaseModuleRole.Foundation, "Plinth ESE Outer SAM", 47.49f, 0f, -39.85f, 130f, 1f, 18f, 18f, new Vector3(0f, -4f, 0f), new Vector3(18f, 8f, 18f), GridMountKind.None, new Vector3(0f, 0f, 0f)),
        new BaseGridCell(34, "mod_sam_casemate", "mod_sam_casemate_ruin", 3, 3, BaseModuleRole.SamVls, "ESE Outer SAM", 47.49f, 0f, -39.85f, 130f, 1f, 14f, 14f, new Vector3(0f, 2.8f, 0f), new Vector3(14f, 5.6f, 14f), GridMountKind.Missile, new Vector3(0f, 5.4f, 0f)),
    };
}
