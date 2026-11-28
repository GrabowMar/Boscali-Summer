using UnityEngine;
using BoscaliSummer.Features.Wing.Runtime;
using BoscaliSummer.Features.Wing.Runtime.Chatter;
using BoscaliSummer.Features.Wing.Runtime.Personnel;

namespace BoscaliSummer.Features.Wing.Presentation
{
    internal static class WingToast
    {
        public static string Last { get; private set; }
        public static float LastAt { get; private set; } = float.NegativeInfinity;

        public static void Show(string text)
        {
            Last = text;
            LastAt = Time.unscaledTime;
            MessageUI ui = SceneSingleton<MessageUI>.i;
            if (ui != null) ui.GameMessage(text);
            WingLog.Verbose("[Toast] " + text);
        }
    }
}
