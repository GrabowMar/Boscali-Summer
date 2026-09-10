using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Radio.Domain
{
    internal static class RadioHudCopy
    {
        public static string Text(string channel) =>
            string.IsNullOrEmpty(channel) ? "RADIO" : "RADIO · " + channel;

        public static string Detail(string title, bool paused)
        {
            if (!string.IsNullOrEmpty(title)) return paused ? "PAUSED · " + title : title;
            return paused ? "PAUSED" : "DEAD AIR";
        }

        public static float Bar(float progress) => Scalar.IsFinite(progress) ? Scalar.Clamp01(progress) : 0f;
    }
}
