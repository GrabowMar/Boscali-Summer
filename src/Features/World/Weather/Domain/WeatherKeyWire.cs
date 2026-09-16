using System;

namespace BoscaliSummer.Features.Weather.Domain
{
    internal static class WeatherKeyWire
    {
        public const double MaxClockSkewSeconds = 10.0;

        public struct Fields
        {
            public uint Seed;
            public byte Story, SkyPin, LayoutSalt, MissionClass;
            public float OpeningBase, HeadingDeg, Epoch, Offset, SystemSpeed;
            public bool Dynamic;
            public byte Sets;
            public bool HasAnchor;
            public float AnchorX, AnchorZ, SetOriginSquall, SetOriginSupercell, SetOriginCell;
            public byte Climate;
        }

        public static Fields FromKey(WeatherKey key) => new Fields
        {
            Seed = key.Seed, Story = key.Story, SkyPin = key.SkyPin, LayoutSalt = key.LayoutSalt,
            MissionClass = key.MissionClass, OpeningBase = key.OpeningBase, HeadingDeg = key.HeadingDeg,
            Epoch = key.Epoch, Offset = key.Offset, SystemSpeed = key.SystemSpeed, Dynamic = key.Dynamic,
            Sets = key.Sets, HasAnchor = key.HasAnchor, AnchorX = key.AnchorX, AnchorZ = key.AnchorZ,
            SetOriginSquall = key.SetOriginSquall, SetOriginSupercell = key.SetOriginSupercell,
            SetOriginCell = key.SetOriginCell, Climate = key.Climate,
        };

        public static WeatherKey ToKey(in Fields f, Action<string> warn = null)
        {
            byte story = Sentinel(f.Story, WeatherKey.StoryCount, "story", warn);
            byte skyPin = Sentinel(f.SkyPin, WeatherKey.SkyCount, "sky pin", warn);
            byte missionClass = Sentinel(f.MissionClass, WeatherKey.ClassCount, "mission class", warn);
            return new WeatherKey(f.Seed, f.Epoch, f.Dynamic, missionClass, f.Sets, f.LayoutSalt, f.HasAnchor,
                f.AnchorX, f.AnchorZ, story, skyPin, f.OpeningBase, f.HeadingDeg, f.Offset, f.SystemSpeed,
                f.SetOriginSquall, f.SetOriginSupercell, f.SetOriginCell, f.Climate);
        }

        public static bool CanAdopt(bool dynamic, bool haveClock, double localMissionTime, uint messageSeconds) =>
            !dynamic || (haveClock && Math.Abs(localMissionTime - messageSeconds) <= MaxClockSkewSeconds);

        public static WeatherKey Reuse(WeatherKey current, WeatherKey incoming) =>
            incoming != null && incoming.Equals(current) ? current : incoming;

        private static byte Sentinel(byte value, int count, string what, Action<string> warn)
        {
            if (value == WeatherKey.None || value < count) return value;
            warn?.Invoke("weather key " + what + " " + value + " is outside its table (" + count + "); using auto");
            return WeatherKey.None;
        }
    }
}
