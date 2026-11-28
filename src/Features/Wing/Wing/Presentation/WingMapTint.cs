using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using BoscaliSummer.Features.Wing.Configuration;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Chatter;
using BoscaliSummer.Features.Wing.Domain.Combat;
using BoscaliSummer.Features.Wing.Domain.Diagnostics;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Flight;
using BoscaliSummer.Features.Wing.Domain.Formation;
using BoscaliSummer.Features.Wing.Domain.Ground;
using BoscaliSummer.Features.Wing.Domain.Orders;
using BoscaliSummer.Features.Wing.Domain.Personnel;
using BoscaliSummer.Features.Wing.Domain.Plans;
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Domain.Ui;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;
using BoscaliSummer.Features.Wing.Presentation.Wmc;
using BoscaliSummer.Features.Wing.Runtime;
using BoscaliSummer.Features.Wing.Runtime.Chatter;
using BoscaliSummer.Features.Wing.Runtime.Personnel;


#pragma warning disable IDE0051

namespace BoscaliSummer.Features.Wing.Presentation
{
    internal static class WingMapTint
    {
        private static readonly AccessTools.FieldRef<MapIcon, bool> nativeSelected = AccessTools.FieldRefAccess<MapIcon, bool>("isSelected");
        private static bool warned;

        public static void Restore(Unit unit)
        {
            if (unit == null || SceneSingleton<DynamicMap>.i == null) return;
            try
            {
                if (!DynamicMap.TryGetMapIcon(unit, out UnitMapIcon icon) || icon == null) return;

                icon.UpdateColor();
                Apply(icon);
            }
            catch (Exception e)
            {
                Warn(e);
            }
        }

        public static void Reassert(Unit unit)
        {
            if (unit == null || SceneSingleton<DynamicMap>.i == null) return;
            try
            {
                if (DynamicMap.TryGetMapIcon(unit, out UnitMapIcon icon)) Apply(icon);
            }
            catch (Exception e)
            {
                Warn(e);
            }
        }

        private static void Warn(Exception e)
        {
            if (warned) return;
            warned = true;
            WingLog.Logger.LogWarning("[Map] wing marks failed once (further failures are silent): " + e.Message);
        }

        internal static void Apply(UnitMapIcon icon)
        {
            if (icon == null || icon.iconImage == null) return;
            WingMarkers.Role role = WingMarkers.RoleOf(icon.unit, out int element, out int number);
            WmcPanel panel = WmcPanel.Instance;
            bool wmc = panel != null && panel.Visible;

            bool isPlayer = SceneSingleton<CombatHUD>.i != null && ReferenceEquals(SceneSingleton<CombatHUD>.i.aircraft, icon.unit);
            icon.iconImage.raycastTarget = MapSelectionPolicy.IconReceivesPointer(isPlayer, nativeSelected(icon), role == WingMarkers.Role.Member, wmc);
            HighlightMode mode = WingSettings.Instance.MapMarkers.Value;
            bool selected = wmc && role == WingMarkers.Role.Member && icon.unit is Aircraft a && panel.Context.Selection.Contains(a.persistentID.Id);
            WingMapPresentation p = WingMapPresentation.Resolve(role == WingMarkers.Role.Member, role == WingMarkers.Role.Target,
                mode != HighlightMode.Off, mode == HighlightMode.WingAndTargets, wmc, selected, role == WingMarkers.Role.Downed);
            string status = role == WingMarkers.Role.Member ? (mode != HighlightMode.Off ? WingMarkers.Badge(element, number) : null)
                : role == WingMarkers.Role.Downed ? WingMarkers.DownedLabel(icon.unit) : null;
            WingMarkerBadge.Apply(icon.iconImage, p, WingMarkers.ColorOf(role, element), status);
        }

        [HarmonyPatch]
        internal static class MapIconColorPatch
        {
            [HarmonyTargetMethods]
            private static IEnumerable<MethodBase> TargetMethods()
            {
                yield return AccessTools.Method(typeof(MapIcon), nameof(MapIcon.UpdateColor));

                const BindingFlags Own = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
                MethodBase repaint = typeof(UnitMapIcon).GetMethod("UpdateColor", Own, null, Type.EmptyTypes, null)
                    ?? typeof(UnitMapIcon).GetMethod("UnitMapIcon_UpdateColor", Own, null, Type.EmptyTypes, null);
                if (repaint != null) yield return repaint;
                yield return AccessTools.Method(typeof(UnitMapIcon), nameof(UnitMapIcon.SetIcon));
                yield return AccessTools.Method(typeof(UnitMapIcon), nameof(UnitMapIcon.UpdateIcon));
            }

            [HarmonyPostfix]
            private static void Postfix(MapIcon __instance)
            {
                if (__instance is UnitMapIcon u && WingMarkers.RoleOf(u.unit, out _, out _) != WingMarkers.Role.None) Apply(u);
            }
        }

        [HarmonyPatch(typeof(DynamicMap), "ShouldShowAirbase")]
        internal static class ShowAirbasePatch
        {
            [HarmonyPostfix]
            internal static void Postfix(ref bool __result)
            {
                if (__result) return;
                if (WmcPanel.Instance != null && WmcPanel.Instance.Visible)
                {
                    __result = true;
                    return;
                }
                WingService w = WingService.Instance;
                if (w == null) return;
                foreach (WingMember m in w.Members)
                    if (m.Recovery != null)
                    {
                        __result = true;
                        return;
                    }
            }
        }
    }
}
