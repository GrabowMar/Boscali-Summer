using System;
using System.Reflection;
using HarmonyLib;
using TMPro;

namespace BoscaliSummer.Core.Game;

/// <summary>
/// The part of the private game member lookups for the combat HUD, countermeasure readout, damage status display, map
/// icons, map grid labels and map camera jump.
/// </summary>
internal static partial class GameRefs
{
    internal static class UiRefs
    {
        public static readonly MethodInfo CombatHudDisplayCountermeasureAmmo = Reflect.TryMethod(
            typeof(CombatHUD), nameof(CombatHUD.DisplayCountermeasureAmmo));

        public static readonly FieldInfo CombatHudCountermeasureName = Reflect.Field(
            typeof(CombatHUD), "countermeasureName");

        public static readonly AccessTools.FieldRef<CombatHUD, TextMeshProUGUI> CombatHudCountermeasureNameRef =
            Reflect.FieldRef<CombatHUD, TextMeshProUGUI>(CombatHudCountermeasureName);

        public static readonly FieldInfo CombatHudCountermeasureAmmo = Reflect.Field(
            typeof(CombatHUD), "countermeasureAmmo");

        public static readonly AccessTools.FieldRef<CombatHUD, TextMeshProUGUI> CombatHudCountermeasureAmmoRef =
            Reflect.FieldRef<CombatHUD, TextMeshProUGUI>(CombatHudCountermeasureAmmo);

        public static readonly MethodInfo CombatHudTargetSelect = Reflect.TryMethod(
            typeof(CombatHUD), "TargetSelect", new[] { typeof(bool) });

        public static readonly FieldInfo CombatHudDrawUnitMarkers = Reflect.Field(
            typeof(CombatHUD), "_drawUnitMarkers");

        public static readonly AccessTools.FieldRef<CombatHUD, bool> CombatHudDrawUnitMarkersRef =
            Reflect.FieldRef<CombatHUD, bool>(CombatHudDrawUnitMarkers);

        public static readonly MethodInfo StatusDisplayInitialize = Reflect.TryMethod(
            typeof(StatusDisplay), nameof(StatusDisplay.Initialize), new[] { typeof(Aircraft) });

        public static readonly MethodInfo StatusDisplayOnReportDamage = Reflect.TryMethod(
            typeof(StatusDisplay), "StatusDisplay_OnReportDamage");

        public static readonly MethodInfo MapIconUpdateColor = Reflect.TryMethod(
            typeof(MapIcon), nameof(MapIcon.UpdateColor));

        public static readonly MethodInfo UnitMapIconUpdateColor = AccessTools.DeclaredMethod(
            typeof(UnitMapIcon), nameof(UnitMapIcon.UpdateColor), Type.EmptyTypes);

        public static readonly MethodInfo UnitMapIconSetIcon = Reflect.TryMethod(
            typeof(UnitMapIcon), nameof(UnitMapIcon.SetIcon));

        public static readonly MethodInfo UnitMapIconUpdateIcon = Reflect.TryMethod(
            typeof(UnitMapIcon), nameof(UnitMapIcon.UpdateIcon));

        public static readonly MethodInfo AircraftActionsReportText = Reflect.TryMethod(
            typeof(AircraftActionsReport), "ReportText");

        public static readonly MethodInfo GridLabelsUpdateMinorGridLabels = Reflect.TryMethod(
            typeof(GridLabels), "UpdateMinorGridLabels");

        public static readonly MethodInfo GridLabelsOnMapChanged = Reflect.TryMethod(
            typeof(GridLabels), nameof(GridLabels.GridLabels_OnMapChanged));

        public static readonly MethodInfo DynamicMapJumpCameraTo = Reflect.TryMethod(
            typeof(DynamicMap), "JumpCameraTo", new[] { typeof(GlobalPosition) });

        public static readonly MethodInfo AirbaseMapIconClickIcon = Reflect.TryMethod(
            typeof(AirbaseMapIcon), nameof(AirbaseMapIcon.ClickIcon), new[] { typeof(MapIcon.ClickSource) });
    }
}
