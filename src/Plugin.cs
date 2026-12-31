using BepInEx;
using BepInEx.Logging;

// nomodkit's dev-only sim hooks assembly; it is deployed to sandboxes only, never shipped.
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("BoscaliSummer.SimHooks")]

namespace BoscaliSummer;

/// <summary>
/// The BepInEx entry point: applies engine fixes, raises the audio voice limit, reads settings, mounts the asset packs,
/// then starts the modules.
/// </summary>
[BepInPlugin(PluginGuid, PluginName, LoaderVersion)]
public sealed class Plugin : BaseUnityPlugin
{
    public const string PluginGuid = "com.marci.boscalisummer";
#if BOSCALI_CORE
    public const string PluginName = "Boscali Summer - Core";
#else
    public const string PluginName = "Boscali Summer";
#endif
    // BepInEx 5 parses a numeric System.Version. The UI and lobby handshake use the full release label.
    internal const string LoaderVersion = "0.2.21";
    public const string PluginVersion = "0.2.21";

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

        try { Logger.LogInfo(BoscaliSummer.Core.Game.EngineHeapFix.Apply()); }
        catch (System.Exception ex) { ModLog.WarnOnce("Plugin.EngineHeapFix", ex); }
        try { Logger.LogInfo(BoscaliSummer.Core.Game.EngineJobFix.Apply()); }
        catch (System.Exception ex) { ModLog.WarnOnce("Plugin.EngineJobFix", ex); }

        if (!UnityEngine.Application.isBatchMode)
        {
            try
            {
                UnityEngine.AudioConfiguration audioCfg = UnityEngine.AudioSettings.GetConfiguration();
                if (audioCfg.numVirtualVoices < 2048)
                {
                    int prev = audioCfg.numVirtualVoices;
                    audioCfg.numVirtualVoices = 2048;
                    if (UnityEngine.AudioSettings.Reset(audioCfg))
                        Logger.LogInfo($"Audio: raised virtual voice budget {prev} -> {audioCfg.numVirtualVoices}.");
                }
            }
            catch (System.Exception ex)
            {
                ModLog.WarnOnce("Plugin.AudioConfig", ex);
            }
        }

        Settings = new SettingsRegistry(Config);
        // Before anything is built: labels are read once, when a panel or a settings row is made.
        BoscaliSummer.Core.Avionics.AvionicsLanguage.Load(Settings.Ui.Language.Value);

        BoscaliSummer.Core.Effects.AssetStore.SetBundleCacheDirectory(
            System.IO.Path.Combine(Paths.CachePath, "BoscaliSummer", "bsa-bundles"));
        if (BoscaliSummer.Core.Effects.AssetStore.Mount() == 0)
        {
            string dllName = System.IO.Path.GetFileName(typeof(Plugin).Assembly.Location);
            if (string.IsNullOrEmpty(dllName)) dllName = "BoscaliSummer.dll";
            Logger.LogError($"no mod assets found in {dllName}, adjacent BoscaliSummer.bsa, or assets/ folder - re-download {PluginName}");
        }
        BoscaliSummer.Core.Avionics.AvionicsBootstrap.Configure(Paths.ConfigPath, Logger.LogInfo, Logger.LogWarning);

        // BepInEx rewrites the whole settings file for every setting a module registers, some 400 times: save once, after them.
        bool saveOnSet = Config.SaveOnConfigSet;
        Config.SaveOnConfigSet = false;
#if BOSCALI_CORE
        try { mod = BoscaliMod.Start(Logger, Settings, FeatureRegistry.Compose, deferReport: true); }
#else
        try { mod = BoscaliMod.Start(Logger, Settings, FeatureRegistry.Compose); }
#endif
        finally { Config.SaveOnConfigSet = saveOnSet; }
        Config.Save();
        BoscaliCore.Bind(mod, Logger);
        Logger.LogInfo($"{PluginName} {PluginVersion} loaded in {bootClock.ElapsedMilliseconds} ms. All world changes remain host authoritative.");
    }

    private void Start()
    {
#if BOSCALI_CORE
        mod?.FinalizeModularStartup();
#endif
    }

    private void OnDestroy()
    {
        BoscaliCore.Unbind(mod);
        mod?.Dispose();
        mod = null;
    }
}
