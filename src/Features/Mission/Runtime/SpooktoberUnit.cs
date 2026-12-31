using System;
using BepInEx.Configuration;
using UnityEngine;
using BoscaliSummer.Features.Mission.Patches;
using BoscaliSummer.Features.Mission.Presentation;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// Binds the Spooktober and Kaiju settings and, when Spooktober is on, installs the boss directors, the kaiju messages and
/// the SPOOKTOBER tab of the MISC screen.
/// </summary>
internal sealed class SpooktoberUnit : ExtensionUnit
{
    private ConfigEntry<bool> spooktoberEnabledEntry;
    private ConfigEntry<bool> kaijuEnabledEntry;

    private bool SpooktoberEnabled => spooktoberEnabledEntry == null || spooktoberEnabledEntry.Value;

    public override string UnitId => "spooktober";

    public override Type[] PatchTypes => SpooktoberEnabled ? SpooktoberPatches.All : Array.Empty<Type>();

    protected override void ConfigureSettings(SettingsRegistry settings)
    {
        // A switch: it decides at launch what is installed, so a host and a joiner that differ get the mismatch warning.
        spooktoberEnabledEntry = settings.Section("Spooktober").Switch("Enabled", true,
            "Seasonal easter egg. Adds a SPOOKTOBER boss menu to the MISC screen with the kaiju, the fallen ace, Hell's Army and the Gigafly.");
        // Host-owned: a joiner follows the host's value, so a pilot who turned it off still sees the host's kaiju.
        kaijuEnabledEntry = settings.Section("Kaiju").HostOnly("Enabled", true,
            "Let the host summon the kaiju, a burning beast 120 m tall. Every aircraft has to fight it, unless a player takes control of it.");
    }

    // Leave IsEnabled true so Install always binds the remaining Spooktober/Kaiju .cfg keys even when disabled.
    public override void Install(ModuleContext ctx)
    {
        EnsureSettings(ctx.Registry);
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
                "How much damage each plate absorbs. At 2.5 a hot plate takes about 4 AGM-1 hits and the core about 16. " +
                "Host only.",
                new AcceptableValueRange<float>(0.5f, 20f)),
            // Host-owned: every client builds the hitboxes at the host's size.
            WeakSpotScale = kaijuSec.HostOnly("WeakSpotScale", 0.6f,
                "Size of the hitboxes of the kaiju's plates and core; 0.6 matches the model. Read when the kaiju spawns.",
                new AcceptableValueRange<float>(0.3f, 1.5f)),
            SummonDistanceKm = kaijuSec.Entry("SummonDistanceKm", 12f,
                "How far ahead of your aircraft the kaiju rises.",
                new AcceptableValueRange<float>(4f, 40f)),
        };
        ctx.Registry.File.Bind("Kaiju", "Summon", false, new ConfigDescription(
            "Summon the kaiju in front of you, or send it away. Host only.", null,
            new ConfigurationManagerAttributes { CustomDrawer = kaijuCfg.Draw, HideDefaultButton = true }));

        ConfigEntry<KeyboardShortcut> controlKey = kaijuSec.Shortcut("ControlKey", new KeyboardShortcut(KeyCode.K, KeyCode.LeftControl),
            "Takes control of the kaiju while it is out, and leaves it again.");

        if (!SpooktoberEnabled) return;

        // Always registered with Spooktober: a client must take the host's kaiju whatever its own Kaiju setting says.
        ctx.AddNetMessage<KaijuState>(KaijuNet.WriteState, KaijuNet.ReadState, onClient: KaijuNet.OnState);
        ctx.AddNetMessage<KaijuShells>(KaijuNet.WriteShells, KaijuNet.ReadShells, onClient: KaijuNet.OnShells);
        ctx.AddNetMessage<KaijuCommand>(KaijuNet.WriteCommand, KaijuNet.ReadCommand, onServer: KaijuNet.OnCommand);
        var director = new KaijuDirector();
        director.Configure(kaijuCfg);
        ctx.AddRunner(director, TickMask.Frame, resetOrder: 71);
        ctx.OnTeardown(director.Dispose);
        ctx.OnTeardown(KaijuNet.ClearThrottles);
        ctx.BindPeerAuth(director.OnPeerAuthenticated);
        ctx.BindPeerDisconnect(KaijuNet.OnPeerDisconnected);
        ctx.BindState(
            () => MenuReturnCleanup.Register("mission.kaiju", KaijuAssets.Release, order: 50),
            () =>
            {
                MenuReturnCleanup.Unregister("mission.kaiju");
                KaijuAssets.Release();
            });
        if (!Application.isBatchMode)
        {
            var drive = new KaijuDrive();
            drive.Configure(controlKey);
            ctx.AddRunner(drive, TickMask.Frame, resetOrder: 70);
            ctx.OnTeardown(drive.Dispose);
        }
        ctx.Logger.LogInfo("[Kaiju] Ready: the host summons it from MISC > SPOOKTOBER, and any player may take control of it there or with the control key.");

        ctx.BindState(() => SpookStore.Init(cfg), SpookStore.Reset);
        ctx.BindState(
            () => MenuReturnCleanup.Register("mission.spook", SpookAssets.ReleaseForMenu, order: 50),
            () =>
            {
                MenuReturnCleanup.Unregister("mission.spook");
                SpookAssets.Release();
            });
        var spookBosses = new SpookBosses();
        spookBosses.Configure(cfg, ctx.Logger);
        ctx.AddRunner(spookBosses, TickMask.Frame, resetOrder: 73);
        ctx.OnTeardown(spookBosses.Dispose);

        var ghostWatcher = new RadGhostWatcher();
        ctx.AddRunner(ghostWatcher, TickMask.None, resetOrder: 74);
        ctx.Every(0.25f, ghostWatcher.Poll, subsystem: "spooktober", unscaled: true, label: "RadGhostWatcher");
        ctx.BindState(ghostWatcher.Dispose);

        ctx.AddSceneService<FallenAceDirector>(75);

        ctx.AddRunner(new GigaflyDirector(), TickMask.Frame, NetRole.Server, subsystem: "spooktober", resetOrder: 76);
        ctx.BindState(GigaflyDirector.Dispose);

        ctx.AddSceneService<HellPortalMapLayer>(77);

        ctx.AddRunner(new HellGateDirector(), TickMask.Frame, NetRole.Server, subsystem: "spooktober", resetOrder: 78);
        ctx.BindState(HellGateDirector.Dispose);

        ctx.BindState(
            () => WeatherState.AddCameraExclusion(HellDimension.ContainsCamera),
            () => WeatherState.RemoveCameraExclusion(HellDimension.ContainsCamera));

        if (!Application.isBatchMode)
            ctx.AddMiscTab(new SpookMiscTab(() => KaijuAssets.Present && KaijuDirector.Instance != null && KaijuDirector.Instance.IsActive, GigaflyBoss.Registered));

        void HandleProfileChanged() => OnProfileChanged(ghostWatcher);
        ctx.BindState(
            () => MissionProfile.Changed += HandleProfileChanged,
            () => MissionProfile.Changed -= HandleProfileChanged);

        ctx.Logger.LogInfo("[Spooktober] Ready.");
    }

    private static void OnProfileChanged(RadGhostWatcher ghostWatcher)
    {
        if (!MissionProfile.AllowsModule("spooktober") && ghostWatcher != null)
            ghostWatcher.ClearWorn();
        if (!GameAccess.IsServer()) return;
        if (!MissionProfile.AllowsModule("spooktober") &&
            (FallenAce.Alive || FallenAce.HasWreck || HellGate.Alive || GigaflyBoss.Alive ||
             GigaflyBoss.HasWreck || SpookBosses.KaijuBodyOut))
            SpookBosses.Shutdown();
        else if (!MissionProfile.AllowsModule("kaiju") &&
            KaijuDirector.Instance != null && KaijuDirector.Instance.Body != null)
            KaijuDirector.Instance.Dismiss();
        if (!MissionProfile.AllowsModule("gigafly") && (GigaflyBoss.Alive || GigaflyBoss.HasWreck))
            GigaflyBoss.Dismiss();
    }
}
