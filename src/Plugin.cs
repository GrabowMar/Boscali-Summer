using BepInEx;
using BepInEx.Logging;
using BoscaliSummer.Core.Ui;

// nomodkit's dev-only sim hooks assembly; it is deployed to sandboxes only, never shipped.
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("BoscaliSummer.SimHooks")]

namespace BoscaliSummer;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
[BepInDependency("com.nikkorap.blueprinter", BepInDependency.DependencyFlags.SoftDependency)]
public sealed class Plugin : BaseUnityPlugin
{
    public const string PluginGuid = "com.marci.boscalisummer";
    public const string PluginName = "Boscali Summer";
    public const string PluginVersion = "0.2.17.1";

    internal static new ManualLogSource Logger { get; private set; }
    internal static SettingsRegistry Settings { get; private set; }

    private BoscaliMod mod;

    // Plain ASCII only: the BepInEx console on Windows mangles anything else.
    private const string Banner = @"
        .               +                  \   /         .                        *
                                   .   _____\o/_____                     .
     *                   \ /                                   \ /                   .
                .      --=o=--                               --=o=--  +
                                       .-=========-.                           .
          .                        .-=================-.
                                 .=======================.
                                ===========================
              /\               =============================              /\
      /\     /  \   /\                                              /\   /  \     /\
     /  \   /    \_/  \       ===============================      /  \_/    \   /  \
  __/    \_/           \__________________________________________/           \_/    \__
  ~    -   ~      .    ~~      -===========================-     ~      .    ~~     -
      ~~     -    ~   .     ~      -===================-    ~~     -    ~   .     ~
     .     ~      -   ~    -   ~       -===========-   ~   .     ~      -   ~    -   ~
     ~    -   ~      .    ~~     -    ~   -=====-      -   ~    -   ~      .    ~~     -

      ____  ____  _____ _________    __    ____   _____ __  ____  _____  _____________
     / __ )/ __ \/ ___// ____/   |  / /   /  _/  / ___// / / /  |/  /  |/  / ____/ __ \
    / __  / / / /\__ \/ /   / /| | / /    / /    \__ \/ / / / /|_/ / /|_/ / __/ / /_/ /
   / /_/ / /_/ /___/ / /___/ ___ |/ /____/ /    ___/ / /_/ / /  / / /  / / /___/ _, _/
  /_____/\____//____/\____/_/  |_/_____/___/   /____/\____/_/  /_/_/  /_/_____/_/ |_|

  v" + PluginVersion + @"  ::  Good morning, Boscali.
";

    private void Awake()
    {
        Logger = base.Logger;
        var bootClock = System.Diagnostics.Stopwatch.StartNew();
        Logger.LogInfo(Banner);

        BlueprinterMaterialBindings.Install(Logger);
        Settings = new SettingsRegistry(Config);

        AvStyleHost.Configure(Paths.ConfigPath, Logger.LogInfo, Logger.LogWarning);
        AvBundle.Load(Logger.LogInfo);

        mod = BoscaliMod.Start(Logger, Settings, FeatureRegistry.Compose);
        Logger.LogInfo($"{PluginName} {PluginVersion} loaded in {bootClock.ElapsedMilliseconds} ms. All world changes remain host authoritative.");
    }

    private void OnDestroy()
    {
        BlueprinterMaterialBindings.Dispose();
        mod?.Dispose();
        mod = null;
    }
}
