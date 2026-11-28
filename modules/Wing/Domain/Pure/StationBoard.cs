using System;
using System.Globalization;

namespace BoscaliSummer.Modules.Wing.Domain.Pure
{
    internal static class StationBoard
    {
        public static string ErrorText(float metres) => metres >= 1000f
            ? WmcText.Km(metres)
            : ((int)Math.Round(metres)).ToString(CultureInfo.InvariantCulture) + " m";
    }
}
