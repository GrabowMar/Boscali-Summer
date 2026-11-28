using UnityEngine;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;

namespace BoscaliSummer.Features.Wing.Presentation.Wmc
{
    internal static class PauseKeyHold
    {
        private const string Owner = "wing.wmc";
        private static readonly KeyHold hold = new KeyHold();

        public static void Set(int owner, bool on, bool now = false)
        {
            hold.Set(owner, on, Time.frameCount, now);
            Apply();
        }

        public static void ReleaseAll()
        {
            hold.Clear();
            Apply();
        }

        public static void Tick() => Apply();

        private static void Apply() => Core.Ui.PauseKey.Hold(Owner, hold.Held(Time.frameCount));
    }
}
