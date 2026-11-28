using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Features.CockpitControls.Runtime
{
    internal static class CockpitStateProbe
    {
        private static Aircraft navAircraft;
        private static NavLights navLights;

        public static void Reset()
        {
            navAircraft = null;
            navLights = null;
        }

        public static bool? NavLightsOn(Aircraft aircraft)
        {
            if (aircraft == null) return null;
            if (navAircraft != aircraft)
            {
                navAircraft = aircraft;
                navLights = aircraft.GetComponentInChildren<NavLights>();
            }
            return navLights != null ? navLights.isOn : (bool?)null;
        }

        public static bool HasNavLights(Aircraft aircraft)
        {
            NavLightsOn(aircraft);
            return navAircraft == aircraft && navLights != null;
        }

        public static bool? NightVisionOn() =>
            GameAccess.TryGetNightVisionState(out bool selected, out _) ? selected : (bool?)null;

        public static bool? GunsLinked(WeaponManager manager) =>
            manager != null ? manager.gunsLinked : (bool?)null;
    }
}
