using BepInEx.Logging;
using UnityEngine;
using BoscaliSummer.Features.Wing.Configuration;

namespace BoscaliSummer.Features.Wing.Runtime
{
    internal static class WingLog
    {
        internal static ManualLogSource Logger { get; private set; }

        internal static void Init(ManualLogSource logger) { Logger = logger; }

        internal static void Verbose(string message)
        {
            WingConfig settings = WingSettings.Instance;
            if (Logger == null || settings == null || !settings.VerboseLogging.Value) return;
            Logger.LogInfo($"[frame={Time.frameCount}] {message}");
        }

        internal const string FullVersion = "1.0.0";
    }
}
