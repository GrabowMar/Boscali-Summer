using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Features.Wing.Configuration;
using BoscaliSummer.Features.Wing.Runtime;
using BoscaliSummer.Features.Wing.Runtime.Chatter;
using BoscaliSummer.Features.Wing.Runtime.Personnel;


#pragma warning disable IDE0051

namespace BoscaliSummer.Features.Wing.Presentation
{
    internal static class WingHudTint
    {
        private static MethodInfo updateColor;
        private static bool resolved;

        public static void Restore(Unit unit)
        {
            if (!TryMarker(unit, out HUDUnitMarker marker)) return;
            if (!resolved)
            {
                resolved = true;
                updateColor = AccessTools.Method(typeof(HUDUnitMarker), "UpdateColor");
                if (updateColor == null) WingLog.Logger.LogWarning("[Map] HUDUnitMarker.UpdateColor not found; HUD marks will not clear");
            }
            try
            {
                updateColor?.Invoke(marker, null);
            }
            catch (Exception)
            {
            }
        }

        public static void Reassert(Unit unit)
        {
            if (TryMarker(unit, out HUDUnitMarker marker)) Apply(marker);
        }

        private static bool TryMarker(Unit unit, out HUDUnitMarker marker)
        {
            marker = null;
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            return unit != null && hud != null && hud.TryGetMarker(unit, out marker) && marker != null;
        }

        private static void Apply(HUDUnitMarker marker)
        {
            if (BoscaliSummer.Core.Game.ForeignMods.HudOverlaysYielded || marker.image == null || marker.selected || WingSettings.Instance.MapMarkers.Value == HighlightMode.Off) return;
            WingMarkers.Role role = WingMarkers.RoleOf(marker.unit, out int element, out _);
            if (role == WingMarkers.Role.None) return;

            Color tint = WingMarkers.ColorOf(role, element);
            marker.image.color = new Color(tint.r, tint.g, tint.b, marker.image.color.a);
        }

        [HarmonyPatch(typeof(HUDUnitMarker), "UpdateColor")]
        internal static class UpdateColorPatch
        {
            [HarmonyPostfix]
            private static void Postfix(HUDUnitMarker __instance) => Apply(__instance);
        }
    }
}
