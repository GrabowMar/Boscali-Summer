using BoscaliSummer.Features.Wing.Domain.Ai;
namespace BoscaliSummer.Features.Wing.Domain.Combat
{
    internal struct RadarGate
    {
        public bool Toggled;
        public float SinceToggle;
    }

    internal static class RadarDiscipline
    {
        public static float MinGap = 2f;

        public static bool Wanted(RadarPolicy policy, bool engaged) =>
            policy == RadarPolicy.On || (policy == RadarPolicy.Silent && engaged);

        public static bool Step(ref RadarGate g, bool hasRadar, bool isOn, bool wanted, float dt)
        {
            g.SinceToggle += dt;
            if (!hasRadar || isOn == wanted) return false;
            if (g.Toggled && g.SinceToggle < MinGap) return false;
            g.Toggled = true;
            g.SinceToggle = 0f;
            return true;
        }
    }
}
