using BepInEx.Configuration;
using BepInEx.Logging;
using UnityEngine;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

internal sealed class SpookConfig
{
    public ConfigEntry<bool> Enabled;
    public ConfigEntry<string> Progress;
    public ConfigEntry<bool> GigaflyBeaten;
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
        Current = settings != null ? SpookProgress.Load(settings.Progress.Value, settings.GigaflyBeaten.Value) : new SpookProgress();
    }

    public static void Save()
    {
        if (config == null) return;
        config.Progress.Value = Current.Save();
        config.GigaflyBeaten.Value = Current.Beaten(SpookBoss.Gigafly);
    }

    public static void Reset()
    {
        config = null;
        Current = new SpookProgress();
    }
}

internal sealed class SpookBosses : MonoBehaviour, ISceneService
{
    private static ManualLogSource log;

    public static SpookConfig Settings { get; private set; }

    private int creditedGen = -1;
    private KaijuDirector watched;

    public void Configure(SpookConfig spookSettings, ManualLogSource logger)
    {
        Settings = spookSettings;
        log = logger;
        FallenAce.Defeated += OnAceDefeated;
        HellGate.Defeated += OnGateShut;
        GigaflyBoss.Defeated += OnGigaflyDefeated;
    }

    public void ResetForScene()
    {
        creditedGen = -1;
        GhostSide.Forget();
        HellSide.Side.Forget();
    }

    private void OnDestroy()
    {
        ResetForScene();
        if (watched != null) watched.Defeated -= OnKaijuDefeated;
        watched = null;
        FallenAce.Defeated -= OnAceDefeated;
        HellGate.Defeated -= OnGateShut;
        GigaflyBoss.Defeated -= OnGigaflyDefeated;
        Settings = null;
        log = null;
        SpookStore.Reset();
    }

    private void Update()
    {
        KaijuDirector boss = KaijuDirector.Instance;
        if (boss != watched)
        {
            if (watched != null) watched.Defeated -= OnKaijuDefeated;
            if (boss != null) boss.Defeated += OnKaijuDefeated;
            watched = boss;
        }
        if (boss != null && boss.Dead) CreditKaiju(boss.Generation);
    }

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
            return FallenAce.Alive ? SpookBoss.FallenAce : (SpookBoss?)null;
        }
    }

    public static string Spawn(SpookBoss boss)
    {
        if (!MissionProfile.AllowsModule("spooktober") || (Settings != null && !Settings.Enabled.Value)) return "SPOOKTOBER OFF";
        if (!GameAccess.IsServer()) return "HOST ONLY";
        KaijuDirector kaiju = KaijuDirector.Instance;
        string refused = boss == SpookBoss.Kaiju ? (kaiju == null || !kaiju.IsActive ? "KAIJU MODULE OFF" : kaiju.CannotSummon())
            : boss == SpookBoss.HellsArmy ? HellGate.CannotSpawn() : boss == SpookBoss.Gigafly ? GigaflyBoss.CannotSpawn() : FallenAce.CannotSpawn();
        if (refused != null) return refused;
        Dismiss();
        string line = boss == SpookBoss.Kaiju ? kaiju.Summon() : boss == SpookBoss.HellsArmy ? HellGate.Spawn()
            : boss == SpookBoss.Gigafly ? GigaflyBoss.Spawn() : FallenAce.Spawn(Settings);

        if (Active == boss) SpookAudio.Play(boss == SpookBoss.Kaiju ? SpookAudio.Wake : boss == SpookBoss.HellsArmy ? SpookAudio.Gate : SpookAudio.Ace, 1f);
        return line;
    }

    public static string Dismiss()
    {
        if (!GameAccess.IsServer()) return "HOST ONLY";
        KaijuDirector kaiju = KaijuDirector.Instance;
        string gone = kaiju != null && kaiju.Body != null ? kaiju.Dismiss() : null;
        if (FallenAce.Alive) gone = gone == null ? FallenAce.Dismiss() : gone + " / " + FallenAce.Dismiss();
        if (HellGate.Alive) gone = gone == null ? HellGate.Dismiss() : gone + " / " + HellGate.Dismiss();
        if (GigaflyBoss.Alive) gone = gone == null ? GigaflyBoss.Dismiss() : gone + " / " + GigaflyBoss.Dismiss();
        return gone ?? "NO BOSS";
    }
}
