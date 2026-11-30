using BepInEx;
using BepInEx.Logging;
using BoscaliSummer.Core.Config;
using BoscaliSummer.Ui;

// nomodkit's dev-only sim hooks assembly; it is deployed to sandboxes only, never shipped.
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("BoscaliSummer.SimHooks")]

namespace BoscaliSummer.Core
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]

    [BepInDependency("com.nikkorap.blueprinter", BepInDependency.DependencyFlags.SoftDependency)]

    public sealed class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.marci.boscalisummer";
        public const string PluginName = "Boscali Summer";
        public const string PluginVersion = "0.2.17.1";

        internal static new ManualLogSource Logger { get; private set; }
        internal static ModConfiguration Settings { get; private set; }

        private BoscaliMod mod;

        private void Awake()
        {
            Logger = base.Logger;
            var bootClock = System.Diagnostics.Stopwatch.StartNew();

            BoscaliSummer.Core.Game.ExternalWingGuard.Install(Logger);
            BoscaliSummer.Core.Game.BlueprinterMaterialBindings.Install(Logger);
            Settings = new ModConfiguration(Config);

            AvStyleHost.Configure(Paths.ConfigPath, Logger.LogInfo, Logger.LogWarning);
            AvBundle.Load(Logger.LogInfo);

            mod = BoscaliMod.Start(Logger, Settings);
            Logger.LogInfo($"Effective fire tuning: bullet ignition={Settings.FireAndDestruction.BulletIgnitionChance:0.####}, " +
                $"explosive ignition={Settings.FireAndDestruction.ExplosiveIgnitionChance:0.####}, intensity={Settings.FireAndDestruction.FireIntensity.Value:0.##}, " +
                $"active-site cap={Settings.FireAndDestruction.MaxActiveFires}.");
            Logger.LogInfo($"{PluginName} {PluginVersion} loaded in {bootClock.ElapsedMilliseconds} ms. All world changes remain host authoritative.");
        }

        private void OnDestroy()
        {
            BoscaliSummer.Core.Game.BlueprinterMaterialBindings.Dispose();
            mod?.Dispose();
            mod = null;
        }
    }
}
