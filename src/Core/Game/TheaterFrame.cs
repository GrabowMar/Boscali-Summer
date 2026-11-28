using UnityEngine;

namespace BoscaliSummer.Core.Game
{
    internal static class TheaterFrame
    {
        private static readonly Vector2 Default = new Vector2(163840f, 81920f);
        private static Vector2 cached = Default;
        private static bool resolved;

        public static void Invalidate() => resolved = false;

        public static Vector2 Resolve(DynamicMap map = null)
        {
            if (resolved) return cached;
            resolved = true;
            LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
            MapSettings settings = level != null ? level.LoadedMapSettings : null;
            cached = settings != null && settings.MapSize.x > 1000f && settings.MapSize.y > 1000f ? settings.MapSize : Default;
            return cached;
        }
    }
}
