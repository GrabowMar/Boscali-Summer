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
            "Let the host summon a mountain-sized kaiju that every aircraft has to fight.");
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
        var director = new KaijuDirector();
        director.Configure(kaijuCfg);
        ctx.AddRunner(director, TickMask.Frame, resetOrder: 71);
        ctx.OnTeardown(director.Dispose);
        ctx.BindPeerAuth(director.OnPeerAuthenticated);
        ctx.BindState(KaijuAssets.Release);
        ctx.Logger.LogInfo("[Kaiju] Ready: the host summons it from MISC > SPOOKTOBER. It rises out of the ground or sea, marches on the nearest airbase, throws heat-seeking spikes, sweeps a lagging mouth beam and claws close aircraft. 21 glowing weak spots are lockable game units; breaking them takes attacks away, and enough of them expose the heart.");

        ctx.BindState(() => SpookStore.Init(cfg), SpookStore.Reset);
        ctx.BindState(SpookAssets.Release);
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

        ctx.AddRunner(new ChristmasDirector(), TickMask.Frame | TickMask.Physics, NetRole.Server, subsystem: "spooktober", resetOrder: 78);
        ctx.BindState(ChristmasDirector.Dispose);
        ctx.BindState(ChristmasArt.Release);

        ctx.BindState(
            () =>
            {
                WeatherState.AddCameraExclusion(HellDimension.ContainsCamera);
                WeatherState.AddCameraExclusion(NorthPole.ContainsCamera);
            },
            () =>
            {
                WeatherState.RemoveCameraExclusion(NorthPole.ContainsCamera);
                WeatherState.RemoveCameraExclusion(HellDimension.ContainsCamera);
            });

        if (!Application.isBatchMode)
            ctx.AddMiscTab(new SpookMiscTab(() => KaijuDirector.Instance != null && KaijuDirector.Instance.IsActive, GigaflyBoss.Registered));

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
             GigaflyBoss.HasWreck || ChristmasBoss.Alive || ChristmasBoss.HasWreck || SpookBosses.KaijuBodyOut))
            SpookBosses.Shutdown();
        else if (!MissionProfile.AllowsModule("kaiju") &&
            KaijuDirector.Instance != null && KaijuDirector.Instance.Body != null)
            KaijuDirector.Instance.Dismiss();
        if (!MissionProfile.AllowsModule("gigafly") && (GigaflyBoss.Alive || GigaflyBoss.HasWreck))
            GigaflyBoss.Dismiss();
    }
}
