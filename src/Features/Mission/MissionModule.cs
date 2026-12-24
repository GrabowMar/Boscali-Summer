using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using Newtonsoft.Json.Linq;
using NuclearOption.SavedMission;
using UnityEngine;
using BoscaliSummer.Features.Mission.Domain;
using BoscaliSummer.Features.Mission.Patches;
using BoscaliSummer.Features.Mission.Presentation;
using BoscaliSummer.Features.Mission.Runtime;

namespace BoscaliSummer.Features.Mission;

internal sealed class MissionModule : FeatureModule
{
    public override string Id => "mission";
    public override string DisplayName => "Mission";

    private ConfigEntry<bool> spooktoberEnabledEntry, kaijuEnabledEntry, aresEnabledEntry;

    private bool SpooktoberEnabled => spooktoberEnabledEntry == null || spooktoberEnabledEntry.Value;
    private bool AresEnabled => aresEnabledEntry == null || aresEnabledEntry.Value;

    private void EnsureToggles(SettingsRegistry settings)
    {
        if (settings == null) return;
        // A switch: it decides at launch what is installed, so a host and a joiner that differ get the mismatch warning.
        spooktoberEnabledEntry ??= settings.Section("Spooktober").Switch("Enabled", true,
            "Seasonal easter egg. Adds a SPOOKTOBER boss menu to the MISC screen with the fallen ace, Hell's Army and the Gigafly.");
        // Host-owned: a joiner follows the host's value, so a pilot who turned it off still sees the host's kaiju.
        kaijuEnabledEntry ??= settings.Section("Kaiju").HostOnly("Enabled", true,
            "Let the host summon a mountain-sized kaiju that every aircraft has to fight. Does nothing in builds without the kaiju model.");
        aresEnabledEntry ??= settings.Section("Ares").Toggle("Enabled", true,
            "ARES game-master console on the MISC screen: spawn and manage units, god powers and cheats. " +
            "Host only. Applies at the next launch.");
    }

    public override bool IsAvailable(SettingsRegistry settings)
    {
        EnsureToggles(settings);
        return true;
    }

    public override ModuleMetadata[] SubSystems
    {
        get
        {
            var list = new List<ModuleMetadata>
            {
                new ModuleMetadata("scenario", "Scenario"),
                new ModuleMetadata("gamemodes", "Gamemodes"),
                new ModuleMetadata("pmc", "PMC"),
            };
            if (SpooktoberEnabled) list.Add(new ModuleMetadata("spooktober", "Spooktober"));
            if (AresEnabled) list.Add(new ModuleMetadata("ares", "ARES"));
            return list.ToArray();
        }
    }

    public override Type[] PatchTypes
    {
        get
        {
            IEnumerable<Type> types = new[]
                {
                    typeof(MissionLaunchPatch),
                    typeof(MissionPartDamagePatch),
                    typeof(StopObjectivePatch),
                    typeof(MissileLuckPatch),
                }
                .Concat(GamemodePatches.Types)
                .Concat(PmcPatches.All);
            if (SpooktoberEnabled) types = types.Concat(SpooktoberPatches.All);
            if (AresEnabled) types = types.Concat(AresPatches.All);
            return types.ToArray();
        }
    }

    public override void Install(ModuleContext ctx)
    {
        EnsureToggles(ctx.Registry);
        InstallScenario(ctx);
        InstallGamemodes(ctx);
        InstallPmc(ctx);
        InstallSpooktober(ctx);
        InstallAres(ctx);

        void OnProfileChanged()
        {
            if (AresHost.Active != null) AresHost.Active.RefreshAccess();
            if (GameAccess.IsServer())
            {
                if (!MissionProfile.AllowsModule("spooktober") &&
                    (FallenAce.Alive || FallenAce.HasWreck || HellGate.Alive || GigaflyBoss.Alive ||
                     GigaflyBoss.HasWreck || ChristmasBoss.Alive || ChristmasBoss.HasWreck || SpookBosses.KaijuBodyOut))
                    SpookBosses.Shutdown();
                else if (!MissionProfile.AllowsModule("kaiju") &&
                    KaijuDirector.Instance != null && KaijuDirector.Instance.Body != null)
                    KaijuDirector.Instance.Dismiss();
                if (!MissionProfile.AllowsModule("gigafly") && (GigaflyBoss.Alive || GigaflyBoss.HasWreck))
                    GigaflyBoss.Dismiss();
            }
        }
        MissionProfile.Changed += OnProfileChanged;
        ctx.OnTeardown(() => MissionProfile.Changed -= OnProfileChanged);
    }

    private static void InstallScenario(ModuleContext ctx)
    {
        SettingsSection sec = ctx.Settings("Scenario");
        ConfigEntry<float> textSpeed = sec.Entry("TextSpeed", 1f,
            "How fast scenario radio and story captions linger (0.5 = slower, 1 = normal, 2 = faster).",
            new AcceptableValueRange<float>(0.5f, 2.5f));

        var library = new ScenarioLibrary(Path.Combine(Paths.ConfigPath, "BoscaliSummer", "scenarios"), ctx.Logger);
        var missions = new ScenarioMissions(library, ctx.Logger);
        BoscaliMission.ExtraGroups += missions.Groups;
        BoscaliMission.ScriptedModulesOff = mission => missions.ScriptOf(mission)?.Without.ToArray();
        BoscaliMission.ScriptedPeace = mission => PeaceOf(missions.ScriptOf(mission));
        MissionLaunchPatch.ScenarioResolve = missions.Launch;
        ctx.OnTeardown(() =>
        {
            BoscaliMission.ExtraGroups -= missions.Groups;
            BoscaliMission.ScriptedModulesOff = null;
            BoscaliMission.ScriptedPeace = null;
            MissionLaunchPatch.ScenarioResolve = null;
        });

        if (Application.isBatchMode) return;
        ScenarioHost host = ctx.AddSceneService<ScenarioHost>(95);
        host.Configure(library, missions.ScriptOf, textSpeed, ctx.Logger);
        ctx.OnTeardown(BattleSaves.Register("scenario",
            () => host.SaveScript() is ScenarioRunner.Saved saved ? JObject.FromObject(saved) : null,
            saved => host.LoadScript(saved.ToObject<ScenarioRunner.Saved>())));
        MissileLuckPatch.Spare = host.Spare;
        ctx.OnTeardown(() => MissileLuckPatch.Spare = null);
    }

    private static IEnumerable<KeyValuePair<string, string>> PeaceOf(ScenarioDef def)
    {
        if (def == null) yield break;
        foreach (KeyValuePair<ScenarioSide, ScenarioSide> pair in def.Peace)
            yield return new KeyValuePair<string, string>(ScenarioSides.Name(pair.Key), ScenarioSides.Name(pair.Value));
    }

    private static void InstallGamemodes(ModuleContext ctx)
    {
        var missions = new GamemodeMissions(ctx.Logger);
        MapLoadPatch.BeforeLoad += FuzzballFlight.BeforeMapLoad;
        ctx.OnTeardown(() => MapLoadPatch.BeforeLoad -= FuzzballFlight.BeforeMapLoad);
        BoscaliMission.ExtraGroups += missions.Groups;
        BoscaliMission.Labels += missions.Label;
        BoscaliMission.PresetModulesOff = GamemodePreset;
        MissionLaunchPatch.GamemodeResolve = missions.Launch;

        GamemodeRuntime runtime = ctx.AddSceneService<GamemodeRuntime>(94);
        var network = new GamemodeNet(runtime);
        runtime.Configure(network);
        if (!Application.isBatchMode) ctx.AddSceneService<FuzzballHud>(96).Configure(runtime);
        ctx.AddNetMessage<GamemodeQuery>(GamemodeNet.WriteQuery, GamemodeNet.ReadQuery, onServer: network.ReceiveQuery);
        ctx.AddNetMessage<GamemodeReply>(GamemodeNet.WriteReply, GamemodeNet.ReadReply, onClient: network.ReceiveReply);
        if (ctx.Net != null)
        {
            ctx.Net.ClientAuthenticated += network.OnPeerAuthenticated;
            ctx.OnTeardown(() => ctx.Net.ClientAuthenticated -= network.OnPeerAuthenticated);
        }
        ctx.OnTeardown(BattleSaves.Register("gamemode",
            () => runtime.SaveMatch() is double[] saved ? new JArray(saved) : null,
            saved => runtime.LoadMatch(saved.ToObject<double[]>())));
        MissionState.BindDashboard(runtime.TryRead);
        ctx.OnTeardown(MissionState.UnbindDashboard);

        ctx.OnTeardown(() =>
        {
            BoscaliMission.ExtraGroups -= missions.Groups;
            BoscaliMission.Labels -= missions.Label;
            BoscaliMission.PresetModulesOff = null;
            MissionLaunchPatch.GamemodeResolve = null;
            MissionProfile.SetRequiredDisabled(null);
        });
    }

    private static string[] GamemodePreset(NuclearOption.SavedMission.Mission mission)
    {
        GameModeKind kind = GamemodeRules.DetectMode(mission?.missionSettings?.description);
        if (kind == GameModeKind.None) return null;

        if (kind == GameModeKind.WarBox) return ["combat"];
        var off = new List<string>(MissionProfile.BattlefieldModules)
            { "wing", "skylark" };
        return off.ToArray();
    }

    private static void InstallPmc(ModuleContext ctx)
    {
        SettingsSection sec = ctx.Settings("Pmc");
        ConfigEntry<string> tag = sec.Entry("Tag", "PMC",
            "Short tag shown on unit icons and map lists for the mercenary side. Applies on restart.");
        ConfigEntry<string> displayName = sec.Entry("DisplayName", "Private Military",
            "Full name shown on the faction selection screen. Applies on restart.");
        ConfigEntry<string> color = sec.Entry("Color", "0.2, 0.8, 0.2, 1",
            "Icon and UI colour for PMC, as four RGBA numbers from 0 to 1. Applies on restart.");

        ExtraSides.Install(tag, displayName, color, ctx.Logger);
        ctx.OnTeardown(ExtraSides.Uninstall);
    }

    private void InstallSpooktober(ModuleContext ctx)
    {
        EnsureToggles(ctx.Registry);
        SettingsSection sec = ctx.Settings("Spooktober");

        var cfg = new SpookConfig
        {
            Enabled = spooktoberEnabledEntry,
            Progress = ctx.Registry.File.Bind("Spooktober", "Progress", "", new ConfigDescription(
                "Which bosses this player has beaten (written by the game; delete the value to start over).", null,
                new ConfigurationManagerAttributes { Browsable = false })),
            GigaflyBeaten = ctx.Registry.File.Bind("Spooktober", "GigaflyBeaten", false, new ConfigDescription(
                "Whether this player has beaten the Gigafly (written by the game; kept apart from Progress so older builds keep that record).", null,
                new ConfigurationManagerAttributes { Browsable = false })),
            ChristmasBestRound = ctx.Registry.File.Bind("Spooktober", "ChristmasBestRound", 0, new ConfigDescription(
                "The most North Pole rounds this player has held (written by the game; round 8 contains Santa).", null,
                new ConfigurationManagerAttributes { Browsable = false })),
            ChristmasWon = ctx.Registry.File.Bind("Spooktober", "ChristmasWon", -1, new ConfigDescription(
                "Whether this player has contained Santa (written by the game; -1 until worked out from an older best round).", null,
                new ConfigurationManagerAttributes { Browsable = false })),
            AceDamageScale = sec.Entry("AceDamageScale", 0.35f,
                "How much of the damage it is dealt the fallen ace takes. Host only; applies from the next ace spawn.",
                new AcceptableValueRange<float>(0.05f, 1f)),
            AcePhantomRangeKm = sec.Entry("AcePhantomRangeKm", 3f,
                "A missile launched at the fallen ace from farther than this is a phantom and veers off. Host only; applies from the next ace spawn.",
                new AcceptableValueRange<float>(0.5f, 10f)),
            AceBlinkCooldown = sec.Entry("AceBlinkCooldown", 20f,
                "Seconds between the fallen ace's blinks away from heavy damage. Host only; applies from the next ace spawn.",
                new AcceptableValueRange<float>(5f, 120f)),
            AceRepairPerSecond = sec.Entry("AceRepairPerSecond", 0.01f,
                "Hull fraction per second the fallen ace repairs once it has gone a few seconds unhit. Host only; applies from the next ace spawn.",
                new AcceptableValueRange<float>(0f, 0.1f)),
            AceGunDamageScale = sec.Entry("AceGunDamageScale", 1f,
                "How hard the fallen ace's gun rounds hit (1 = the game's own). Host only; applies from the next ace spawn.",
                new AcceptableValueRange<float>(0.5f, 5f)),
        };

        SettingsSection kaijuSec = ctx.Settings("Kaiju");
        var kaijuCfg = new KaijuConfig
        {
            Enabled = kaijuEnabledEntry,
            Toughness = kaijuSec.HostOnly("HardpointToughness", 2.5f,
                "How much damage each glowing weak spot absorbs, as a multiple of the small building its hitbox is cloned " +
                "from. At 2.5 a weak spot takes 2-3 AGM-1 hits and the heart, which takes three times this, about 8. Host only.",
                new AcceptableValueRange<float>(0.5f, 20f)),
            // Host-owned: every client builds the weak-spot blisters and hitboxes at the host's size.
            WeakSpotScale = kaijuSec.HostOnly("WeakSpotScale", 0.6f,
                "Size of the glowing weak spots (blister and hitbox together) as a multiple of the original art. Read when " +
                "the kaiju spawns.",
                new AcceptableValueRange<float>(0.3f, 1.5f)),
            SummonDistanceKm = kaijuSec.Entry("SummonDistanceKm", 12f,
                "How far ahead of your aircraft the kaiju rises.",
                new AcceptableValueRange<float>(4f, 40f)),
        };
        ctx.Registry.File.Bind("Kaiju", "Summon", false, new ConfigDescription(
            "Summon the kaiju in front of you, or send it away. Host only.", null,
            new ConfigurationManagerAttributes { CustomDrawer = kaijuCfg.Draw, HideDefaultButton = true }));

        if (!SpooktoberEnabled) return;

        // Always registered with Spooktober: a client must take the host's kaiju whatever its own Kaiju setting says.
        ctx.AddNetMessage<KaijuState>(KaijuNet.WriteState, KaijuNet.ReadState, onClient: KaijuNet.OnState);
        ctx.AddNetMessage<KaijuSpikes>(KaijuNet.WriteSpikes, KaijuNet.ReadSpikes, onClient: KaijuNet.OnSpikes);
        KaijuDirector director = ctx.AddSceneService<KaijuDirector>(71);
        director.Configure(kaijuCfg);
        if (ctx.Net != null)
        {
            ctx.Net.ClientAuthenticated += director.OnPeerAuthenticated;
            ctx.OnTeardown(() => ctx.Net.ClientAuthenticated -= director.OnPeerAuthenticated);
        }
        ctx.OnTeardown(KaijuAssets.Release);
        if (KaijuAssets.Shipped) ctx.Logger.LogInfo("[Kaiju] Ready: the host summons it from MISC > SPOOKTOBER. It rises out of the ground or sea, marches on the nearest airbase, throws heat-seeking spikes, sweeps a lagging mouth beam and claws close aircraft. 21 glowing weak spots are lockable game units; breaking them takes attacks away, and enough of them expose the heart.");

        SpookStore.Init(cfg);
        ctx.OnTeardown(SpookStore.Reset);
        ctx.OnTeardown(SpookAssets.Release);
        ctx.AddSceneService<SpookBosses>(73).Configure(cfg, ctx.Logger);
        ctx.AddSceneService<RadGhostWatcher>(74);
        ctx.AddSceneService<FallenAceDirector>(75);
        ctx.AddSceneService<GigaflyDirector>(76);
        ctx.AddSceneService<HellPortalMapLayer>(77);
        ctx.AddSceneService<HellGateDirector>(78);
        ctx.AddSceneService<ChristmasDirector>(78);
        ctx.OnTeardown(ChristmasArt.Release);

        WeatherState.AddCameraExclusion(HellDimension.ContainsCamera);
        ctx.OnTeardown(() => WeatherState.RemoveCameraExclusion(HellDimension.ContainsCamera));
        WeatherState.AddCameraExclusion(NorthPole.ContainsCamera);
        ctx.OnTeardown(() => WeatherState.RemoveCameraExclusion(NorthPole.ContainsCamera));
        if (!Application.isBatchMode)
        {
            ctx.AddMiscTab(new SpookMiscTab(() => KaijuDirector.Instance != null && KaijuDirector.Instance.IsActive, GigaflyBoss.Registered));
        }
        ctx.Logger.LogInfo("[Spooktober] Ready.");
    }

    private void InstallAres(ModuleContext ctx)
    {
        EnsureToggles(ctx.Registry);
        if (!AresEnabled) return;

        AresHost host = ctx.AddSceneService<AresHost>(79);
        FieldRepair.SystemsRepair = AresHost.RepairAircraftSystems;
        AresTabs tabs = Application.isBatchMode ? null : new AresTabs(host, ctx.Registry);
        host.Configure(ctx.Logger, tabs);
        ctx.OnTeardown(() => { if (host != null) host.enabled = false; });
        if (tabs == null) return;

        AresEditor editor = ctx.AddSceneService<AresEditor>(79);
        editor.Configure(host, tabs, ctx.Settings("Ares").Shortcut("LiveEditorKey", new KeyboardShortcut(KeyCode.Y, KeyCode.LeftControl),
            "Opens and closes the ARES live editor (host only)."));
        ctx.OnTeardown(() => { if (editor != null) editor.enabled = false; });
    }
}
