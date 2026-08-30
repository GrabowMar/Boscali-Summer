namespace BoscaliSummer.Core.Math
{
    internal static class EscalationStage
    {
        public static int Of(float current, float tactical, float strategic)
        {
            if (strategic > 0f) return current >= strategic ? 2 : tactical > 0f && current < tactical ? 0 : 1;
            if (tactical > 0f) return current < tactical ? 0 : 1;
            return 2;
        }
    }
}
