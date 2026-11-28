using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Squad.Networking;
using BoscaliSummer.Features.Squad.Patches;
using BoscaliSummer.Features.Squad.Runtime;

namespace BoscaliSummer.Features.Squad
{
    internal sealed class SquadModule : IModule
    {
        private static readonly ModuleMetadata Module = new ModuleMetadata("squad", "Squad / ace hunts");

        public ModuleMetadata Metadata => Module;
        public Type[] PatchTypes => new[] { typeof(SquadDamagePatch), typeof(SquadPilotDeathPatch) };
        public void Install(ModuleContext context)
        {
            SquadManager manager = context.AddSceneService<SquadManager>(44);
            SquadNet network = context.AddComponent<SquadNet>();
            manager.Configure(context.Settings.Squad, network, context.Services); network.Configure(manager);
            UnitReportKilledPatch.AfterReport += SquadKillPatch.RecordKill;
            context.OnTeardown(() => UnitReportKilledPatch.AfterReport -= SquadKillPatch.RecordKill);
            context.AddService<ISquadView>(manager);
            context.AddService<IAceWingRoster>(manager);
            var scopeGauge = new AceScopeGauge(manager);
            scopeGauge.Register();
            context.OnTeardown(scopeGauge.Unregister);
            context.AddService<IAircraftTaskExclusion>(manager);
            context.Logger.LogInfo("[Squad] Wing Command API: " + (WingLink.SquadAvailable ? "ready" : WingLink.SquadUnavailableReason));

            context.AddHostSettings(new HostSettingsTable("SQUAD AND ACES")
                .Choice(1, context.Settings.Squad.PilotLives, "PILOT CAREER",
                    "Respawning keeps the generated pilot and perks; One Life retires a confirmed dead pilot. Ejection alone is not death.")
                .Toggle(2, context.Settings.Squad.EnemyAceHunts, "ACE HUNTS",
                    "Enemy aces lead escalating wings that hunt a player after hostile damage.",
                    () => WingLink.SquadAvailable ? null : WingLink.SquadUnavailableReason));
        }
    }
}
