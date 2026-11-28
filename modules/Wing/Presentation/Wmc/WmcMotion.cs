using NOAvionics;
using UnityEngine;

using BoscaliSummer.Modules.Wing.Configuration;
namespace BoscaliSummer.Modules.Wing.Presentation
{
    internal static class WmcMotion
    {
        public const float PunchFrom = 0.94f, PunchSeconds = 0.12f;
        private static AvReveal reveal;

        public static bool Reduced => AvFxDriver.ReducedMotion || WingSettings.Instance != null && WingSettings.Instance.ReduceMotion.Value;

        public static void Attach(GameObject root)
        {
            if (root != null && reveal == null) reveal = root.AddComponent<AvReveal>();
        }

        public static void Punch(Component target)
        {
            if (reveal == null || target == null) return;
            AvReveal.Snap = Reduced;
            reveal.Punch((RectTransform)target.transform, PunchFrom, PunchSeconds);
        }
    }
}
