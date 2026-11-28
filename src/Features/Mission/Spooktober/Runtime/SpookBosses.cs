using BepInEx.Logging;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.Spooktober.Configuration;
using BoscaliSummer.Features.Spooktober.Domain;

namespace BoscaliSummer.Features.Spooktober.Runtime
{
    internal sealed class SpookBosses : MonoBehaviour, ISceneService
    {
        private static ManualLogSource log;

        public static SpooktoberSettings Settings { get; private set; }

        private int creditedGen = -1;
        private IKaijuBoss watched;

        public void Configure(SpooktoberSettings spookSettings, ManualLogSource logger)
        {
            Settings = spookSettings;
            log = logger;
            FallenAce.Defeated += OnAceDefeated;
            HellGate.Defeated += OnGateShut;
        }

        public void ResetForScene() => creditedGen = -1;

        private void OnDestroy()
        {
            if (watched != null) watched.Defeated -= OnKaijuDefeated;
            watched = null;
            FallenAce.Defeated -= OnAceDefeated;
            HellGate.Defeated -= OnGateShut;
            Settings = null;
        }

        private static IKaijuBoss KaijuService => ModuleServices.TryGet(out IKaijuBoss boss) ? boss : null;

        private void Update()
        {
            IKaijuBoss boss = KaijuService;
            if (boss != watched)
            {
                if (watched != null) watched.Defeated -= OnKaijuDefeated;
                if (boss != null) boss.Defeated += OnKaijuDefeated;
                watched = boss;
            }
            if (boss != null && boss.Dead) CreditKaiju(boss.Generation);
        }

        private void OnKaijuDefeated() => CreditKaiju(KaijuService?.Generation ?? -1);

        private void CreditKaiju(int gen)
        {
            if (gen == creditedGen) return;
            creditedGen = gen;
            Credit(SpookBoss.Kaiju);
        }

        private void OnAceDefeated() => Credit(SpookBoss.FallenAce);

        private void OnGateShut() => Credit(SpookBoss.HellsArmy);

        private static void Credit(SpookBoss boss)
        {
            SpookProgress progress = SpookStore.Current;
            if (!progress.RecordDefeat(boss)) return;
            SpookStore.Save();
            log?.LogInfo("[Spooktober] " + boss + " defeated; the chain is at " + progress.ChainLevel + ".");
        }

        public static bool KaijuBodyOut => KaijuService?.Body != null;

        public static SpookBoss? Active
        {
            get
            {
                IKaijuBoss boss = KaijuService;
                if (boss != null && boss.Body != null && !boss.Dead) return SpookBoss.Kaiju;
                if (HellGate.Alive) return SpookBoss.HellsArmy;
                return FallenAce.Alive ? SpookBoss.FallenAce : (SpookBoss?)null;
            }
        }

        public static string Spawn(SpookBoss boss)
        {
            if (!GameAccess.IsServer()) return "HOST ONLY";
            IKaijuBoss kaiju = KaijuService;
            string refused = boss == SpookBoss.Kaiju ? (kaiju == null ? "KAIJU MODULE OFF" : kaiju.CannotSummon())
                : boss == SpookBoss.HellsArmy ? HellGate.CannotSpawn() : FallenAce.CannotSpawn();
            if (refused != null) return refused;
            Dismiss();
            string line = boss == SpookBoss.Kaiju ? kaiju.Summon() : boss == SpookBoss.HellsArmy ? HellGate.Spawn() : FallenAce.Spawn(Settings);

            if (Active == boss) SpookAudio.Play(boss == SpookBoss.Kaiju ? SpookAudio.Wake : boss == SpookBoss.HellsArmy ? SpookAudio.Gate : SpookAudio.Ace, 1f);
            return line;
        }

        public static string Dismiss()
        {
            if (!GameAccess.IsServer()) return "HOST ONLY";
            IKaijuBoss kaiju = KaijuService;
            string gone = kaiju != null && kaiju.Body != null ? kaiju.Dismiss() : null;
            if (FallenAce.Alive) gone = gone == null ? FallenAce.Dismiss() : gone + " / " + FallenAce.Dismiss();
            if (HellGate.Alive) gone = gone == null ? HellGate.Dismiss() : gone + " / " + HellGate.Dismiss();
            return gone ?? "NO BOSS";
        }
    }
}
