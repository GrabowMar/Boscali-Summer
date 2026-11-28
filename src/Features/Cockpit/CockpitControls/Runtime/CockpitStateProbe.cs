using System;
using HarmonyLib;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Features.CockpitControls.Runtime
{
    internal static class CockpitStateProbe
    {
        private static AccessTools.FieldRef<NavLights, bool> navLightsOn;
        private static AccessTools.FieldRef<WeaponManager, bool> gunsLinked;
        private static bool initialised;

        private static Aircraft navAircraft;
        private static NavLights navLights;

        public static void Initialise()
        {
            if (initialised) return;
            initialised = true;
            navLightsOn = Ref<NavLights>("isOn");
            gunsLinked = Ref<WeaponManager>("gunsLinked");
        }

        public static void Reset()
        {
            navAircraft = null;
            navLights = null;
        }

        public static bool? NavLightsOn(Aircraft aircraft)
        {
            if (navLightsOn == null || aircraft == null) return null;
            if (navAircraft != aircraft)
            {
                navAircraft = aircraft;
                navLights = aircraft.GetComponentInChildren<NavLights>();
            }
            return navLights != null ? navLightsOn(navLights) : (bool?)null;
        }

        public static bool HasNavLights(Aircraft aircraft)
        {
            NavLightsOn(aircraft);
            return navAircraft == aircraft && navLights != null;
        }

        public static bool? NightVisionOn() =>
            GameAccess.TryGetNightVisionState(out bool selected, out _) ? selected : (bool?)null;

        public static bool? GunsLinked(WeaponManager manager) =>
            gunsLinked != null && manager != null ? gunsLinked(manager) : (bool?)null;

        private static AccessTools.FieldRef<T, bool> Ref<T>(string field)
        {
            try
            {
                return AccessTools.Field(typeof(T), field) == null ? null : AccessTools.FieldRefAccess<T, bool>(field);
            }
            catch (Exception e)
            {
                Plugin.Logger?.LogWarning("Autopilot: interaction menu state " + typeof(T).Name + "." + field + " unavailable (" + e.Message + ")");
                return null;
            }
        }
    }
}
