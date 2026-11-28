using BoscaliSummer.Features.Spooktober.Configuration;
using BoscaliSummer.Features.Spooktober.Domain;

namespace BoscaliSummer.Features.Spooktober.Runtime
{
    internal static class SpookStore
    {
        private static SpooktoberSettings settings;

        public static SpookProgress Current { get; private set; } = new SpookProgress();

        public static void Init(SpooktoberSettings s)
        {
            settings = s;
            Current = SpookProgress.Load(s.Progress.Value);
        }

        public static void Save()
        {
            if (settings != null) settings.Progress.Value = Current.Save();
        }
    }
}
