using System;
using HarmonyLib;
using UnityEngine;

namespace BoscaliSummer.Features.Hud.Runtime
{
    internal static class NativeRefs
    {
        public static AccessTools.FieldRef<T, F> Field<T, F>(string name) where T : class
        {
            try { return AccessTools.Field(typeof(T), name) != null ? AccessTools.FieldRefAccess<T, F>(name) : null; }
            catch (Exception) { return null; }
        }

        public static bool HudCanvas(out CombatHUD hud, out Canvas canvas)
        {
            canvas = null;
            hud = SceneSingleton<CombatHUD>.i;
            if (hud == null || hud.iconLayer == null || !hud.iconLayer.gameObject.activeInHierarchy) return false;
            canvas = hud.iconLayer.GetComponentInParent<Canvas>();
            return canvas != null;
        }

        public static F Get<T, F>(AccessTools.FieldRef<T, F> field, T owner) where T : class =>
            field != null && owner != null ? field(owner) : default;
    }
}
