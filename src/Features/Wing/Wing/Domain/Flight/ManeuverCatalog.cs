namespace BoscaliSummer.Features.Wing.Domain.Flight
{
    internal static class ManeuverCatalog
    {
        public static float MinEntryAltitudeAgl(ManeuverKind kind)
        {
            switch (kind)
            {
                case ManeuverKind.SplitS:      return 1400f;
                case ManeuverKind.Loop:        return 900f;
                case ManeuverKind.BarrelRoll:  return 500f;
                case ManeuverKind.Immelmann:   return 400f;
                case ManeuverKind.AileronRoll: return 350f;
                case ManeuverKind.BreakLeft:
                case ManeuverKind.BreakRight:  return 120f;
                case ManeuverKind.NotchThreat: return 80f;
                case ManeuverKind.WingWaggle:  return 60f;
                case ManeuverKind.MaskTerrain: return 40f;
                default:                       return 400f;
            }
        }

        public static float MinEntrySpeedFraction(ManeuverKind kind)
        {
            switch (kind)
            {
                case ManeuverKind.Loop:
                case ManeuverKind.Immelmann:  return 0.55f;
                case ManeuverKind.SplitS:
                case ManeuverKind.BarrelRoll: return 0.40f;
                case ManeuverKind.AileronRoll: return 0.30f;
                default:                       return 0.20f;
            }
        }
    }
}
