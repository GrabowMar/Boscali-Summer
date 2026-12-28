using BepInEx.Configuration;
using BepInEx.Logging;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

internal sealed class SpookConfig
{
    public ConfigEntry<bool> Enabled;
    public ConfigEntry<string> Progress;
    public ConfigEntry<bool> GigaflyBeaten;
    public ConfigEntry<int> ChristmasBestRound, ChristmasWon;
    public ConfigEntry<float> AceDamageScale, AcePhantomRangeKm, AceBlinkCooldown, AceRepairPerSecond, AceGunDamageScale;

    public AceTuning Tuning()
    {
        AceTuning t = AceTuning.Default;
        t.DamageScale = AceDamageScale.Value;
        t.PhantomRange = AcePhantomRangeKm.Value * 1000f;
        t.BlinkCooldown = AceBlinkCooldown.Value;
        t.RepairPerSecond = AceRepairPerSecond.Value;
        return t;
    }
}

internal static class SpookStore
{
    private static SpookConfig config;

    public static SpookProgress Current { get; private set; } = new SpookProgress();

    public static void Init(SpookConfig settings)
    {
        config = settings;
        bool santa = false;
        if (settings?.ChristmasWon != null)
        {
            // Older builds only kept the best round, so the first run after the rounds grew works the win out from it, once.
            santa = ChristmasRules.SavedWin(settings.ChristmasWon.Value, settings.ChristmasBestRound?.Value ?? 0);
            settings.ChristmasWon.Value = santa ? 1 : 0;
        }
        Current = settings != null
            ? SpookProgress.Load(settings.Progress.Value, settings.GigaflyBeaten.Value, santa)
            : new SpookProgress();
    }

    public static void Save()
    {
        if (config == null) return;
        config.Progress.Value = Current.Save();
        config.GigaflyBeaten.Value = Current.Beaten(SpookBoss.Gigafly);
        if (config.ChristmasWon != null) config.ChristmasWon.Value = Current.Beaten(SpookBoss.Christmas) ? 1 : 0;
    }

    public static void Reset()
    {
        config = null;
        Current = new SpookProgress();
    }
}

/// <summary>
/// Summons and dismisses the SPOOKTOBER bosses one at a time on the host, shows the active boss on the HUD line, and
/// records each defeat in the player's progress.
/// </summary>
internal sealed class SpookBosses : ITickRunner, ISceneService, System.IDisposable
{
    private static ManualLogSource log;

    public static SpookConfig Settings { get; private set; }

    private const float HudPollInterval = 0.25f;

    private int creditedGen = -1;
    private KaijuDirector watched;
    private HudLineHandle hudLine;
    private float nextHudPoll;
    private bool hudHasText;

    public void Configure(SpookConfig spookSettings, ManualLogSource logger)
    {
        Settings = spookSettings;
        log = logger;
        FallenAce.Defeated += OnAceDefeated;
        HellGate.Defeated += OnGateShut;
        GigaflyBoss.Defeated += OnGigaflyDefeated;
        ChristmasBoss.Contained += OnChristmasContained;
    }

    public void ResetForScene()
    {
        creditedGen = -1;
        nextHudPoll = 0f;
        hudHasText = false;
        hudLine?.Release();
        hudLine = null;
        GhostSide.Forget();
        HellSide.Side.Forget();
    }

    public void Dispose()
    {
        ResetForScene();
        if (watched != null) watched.Defeated -= OnKaijuDefeated;
        watched = null;
        FallenAce.Defeated -= OnAceDefeated;
        HellGate.Defeated -= OnGateShut;
        GigaflyBoss.Defeated -= OnGigaflyDefeated;
        ChristmasBoss.Contained -= OnChristmasContained;
        Settings = null;
        log = null;
        SpookStore.Reset();
    }

    public void Tick(float dt)
    {
        if (Settings != null && !Settings.Enabled.Value && GameAccess.IsServer() &&
            (Active.HasValue || KaijuBodyOut || FallenAce.HasWreck || GigaflyBoss.HasWreck || ChristmasBoss.HasWreck))
            Shutdown();
        KaijuDirector boss = KaijuDirector.Instance;
        if (boss != watched)
        {
            if (watched != null) watched.Defeated -= OnKaijuDefeated;
            if (boss != null) boss.Defeated += OnKaijuDefeated;
            watched = boss;
        }
        if (boss != null && boss.Dead) CreditKaiju(boss.Generation);

        float now = Time.unscaledTime;
        if (now < nextHudPoll) return;
        nextHudPoll = now + HudPollInterval;
        PollHud();
    }

    private void PollHud()
    {
        if (TryReadActiveHud(out string title, out string detail, out float bar, out HudTone tone))
        {
            if (!HudBus.Bound) return;
            if (hudLine == null) hudLine = HudBus.Acquire(this, "spook", "anomaly");
            if (hudLine == null) return;
            hudLine.Set(tone, title, detail, bar);
            hudHasText = true;
            return;
        }
        if (hudHasText && hudLine != null)
        {
            hudLine.Clear();
            hudHasText = false;
        }
    }

    private static bool TryReadActiveHud(out string title, out string detail, out float bar, out HudTone tone) =>
        KaijuDirector.TryReadHud(out title, out detail, out bar, out tone) ||
        HellGate.TryReadHud(out title, out detail, out bar, out tone) ||
        FallenAce.TryReadHud(out title, out detail, out bar, out tone) ||
        GigaflyBoss.TryReadHud(out title, out detail, out bar, out tone) ||
        ChristmasBoss.TryReadHud(out title, out detail, out bar, out tone);

    private void OnKaijuDefeated() => CreditKaiju(KaijuDirector.Instance != null ? KaijuDirector.Instance.Generation : -1);

    private void CreditKaiju(int gen)
    {
        if (gen == creditedGen) return;
        creditedGen = gen;
        Credit(SpookBoss.Kaiju);
    }

    private void OnAceDefeated() => Credit(SpookBoss.FallenAce);

    private void OnGateShut() => Credit(SpookBoss.HellsArmy);

    private void OnGigaflyDefeated() => Credit(SpookBoss.Gigafly);

    private void OnChristmasContained() => Credit(SpookBoss.Christmas);

    private static void Credit(SpookBoss boss)
    {
        SpookProgress progress = SpookStore.Current;
        if (!progress.RecordDefeat(boss)) return;
        SpookStore.Save();
        log?.LogInfo("[Spooktober] " + boss + " defeated; the chain is at " + progress.ChainLevel + ".");
    }

    public static bool KaijuBodyOut => KaijuDirector.Instance != null && KaijuDirector.Instance.Body != null;

    public static SpookBoss? Active
    {
        get
        {
            KaijuDirector boss = KaijuDirector.Instance;
            if (boss != null && boss.Body != null && !boss.Dead) return SpookBoss.Kaiju;
            if (HellGate.Alive) return SpookBoss.HellsArmy;
            if (GigaflyBoss.Alive) return SpookBoss.Gigafly;
            if (ChristmasBoss.Alive) return SpookBoss.Christmas;
            return FallenAce.Alive ? SpookBoss.FallenAce : (SpookBoss?)null;
        }
    }

    public static string Spawn(SpookBoss boss)
    {
        if (!SpookMenu.Known(boss)) return "UNKNOWN ANOMALY";
        if (!MissionProfile.AllowsModule("spooktober") || Settings == null || !Settings.Enabled.Value) return "SPOOKTOBER OFF";
        if (!GameAccess.IsServer()) return "HOST ONLY";
        if (!MissionManager.IsRunning) return "HOST A RUNNING MISSION FIRST";
        if (HellDimension.Inside) return HellGate.SealedMessage;
        KaijuDirector kaiju = KaijuDirector.Instance;
        string refused = boss == SpookBoss.Kaiju ? (kaiju == null || !kaiju.IsActive ? "KAIJU MODULE OFF" : kaiju.CannotSummon())
            : boss == SpookBoss.HellsArmy ? HellGate.CannotSpawn() : boss == SpookBoss.Gigafly ? GigaflyBoss.CannotSpawn()
            : boss == SpookBoss.Christmas ? ChristmasBoss.CannotSpawn() : FallenAce.CannotSpawn();
        if (refused != null) return refused;
        if (boss != SpookBoss.Kaiju)
        {
            SpookSide side = boss == SpookBoss.HellsArmy ? HellSide.Side : GhostSide.Side;
            if (!side.NameAvailable()) return side.Key + " FACTION ALREADY IN USE";
        }
        Dismiss();
        string line = boss == SpookBoss.Kaiju ? kaiju.SummonReady() : boss == SpookBoss.HellsArmy ? HellGate.Spawn()
            : boss == SpookBoss.Gigafly ? GigaflyBoss.Spawn() : boss == SpookBoss.Christmas ? ChristmasBoss.Spawn() : FallenAce.Spawn(Settings);

        if (Active == boss)
        {
            string cue = boss == SpookBoss.Kaiju ? SpookAudio.Wake
                : boss == SpookBoss.HellsArmy ? SpookAudio.Gate
                : boss == SpookBoss.Gigafly && SfxClips.Get(SpookAudio.Gigafly) != null ? SpookAudio.Gigafly
                : boss == SpookBoss.Christmas && SfxClips.Get(ChristmasBoss.CueHoHo) != null ? ChristmasBoss.CueHoHo
                : SpookAudio.Ace;
            SpookAudio.Play(cue, 1f);
        }
        return line;
    }

    // Disabling the feature must still restore the player and the native world.
    internal static void Shutdown()
    {
        if (!GameAccess.IsServer()) return;
        if (HellDimension.Inside) HellGate.Close(false, playFx: false);
        Dismiss();
    }

    public static string Dismiss()
    {
        if (!GameAccess.IsServer()) return "HOST ONLY";
        if (HellDimension.Inside) return HellGate.SealedMessage;
        KaijuDirector kaiju = KaijuDirector.Instance;
        string gone = kaiju != null && kaiju.Body != null ? kaiju.Dismiss() : null;
        if (FallenAce.Alive) gone = gone == null ? FallenAce.Dismiss() : gone + " / " + FallenAce.Dismiss();
        else if (FallenAce.HasWreck) FallenAce.Dismiss();
        if (HellGate.Alive) gone = gone == null ? HellGate.Dismiss() : gone + " / " + HellGate.Dismiss();
        if (GigaflyBoss.Alive) gone = gone == null ? GigaflyBoss.Dismiss() : gone + " / " + GigaflyBoss.Dismiss();
        else if (GigaflyBoss.HasWreck) GigaflyBoss.Dismiss();
        if (ChristmasBoss.Alive) gone = gone == null ? ChristmasBoss.Dismiss() : gone + " / " + ChristmasBoss.Dismiss();
        else if (ChristmasBoss.HasWreck) ChristmasBoss.Dismiss();
        return gone ?? "NO BOSS";
    }
}
