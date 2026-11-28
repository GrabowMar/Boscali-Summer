using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.Spooktober.Kaiju;
using BoscaliSummer.Features.Spooktober.Kaiju.Networking;
using BoscaliSummer.Features.Spooktober.Kaiju.Runtime;
using BoscaliSummer.Features.Spooktober.Patches;
using BoscaliSummer.Features.Spooktober.Presentation;
using BoscaliSummer.Features.Spooktober.Runtime;

namespace BoscaliSummer.Features.Spooktober
{
    internal sealed class SpooktoberModule : IModule
    {
        private static readonly Type[] Patches =
        {
            typeof(FallenAcePartDamagePatch), typeof(FallenAcePilotGunPatch), typeof(FallenAcePilotDamagePatch), typeof(FallenAceEjectionPatch),
            typeof(FallenAcePhantomPatch), typeof(FallenAceTargetPatch),
            typeof(KaijuPrefabPatch), typeof(KaijuSelfDamagePatch),
            typeof(HellMapColourPatch), typeof(HellAirbaseMapColourPatch),
        };

        public ModuleMetadata Metadata { get; } = new ModuleMetadata("spooktober", "Spooktober");
        public Type[] PatchTypes => Patches;

        public void Install(ModuleContext context)
        {
            if (context.Settings.Kaiju.Enabled.Value) InstallKaiju(context);
            SpookStore.Init(context.Settings.Spooktober);
            context.AddSceneService<SpookBosses>(73).Configure(context.Settings.Spooktober, context.Logger);
            context.AddSceneService<RadGhostWatcher>(74);
            context.AddSceneService<FallenAceDirector>(75);
            context.AddSceneService<HellPortalMapLayer>(77);
            context.AddSceneService<HellGateDirector>(78);

            context.AddService<IFallenAce>(new SpookAce());
            context.AddService<IWeatherCameraExclusion>(new HellWeatherExclusion());
            context.AddService<ISetExtras>(new SpookSetExtras(() => ModuleServices.TryGet(out IKaijuBoss _)));
#if !PUBLIC_RELEASE
            BoscaliSummer.Features.Spooktober.Runtime.SpooktoberAutomation.MapRelief3D = context.Settings.Command.MapRelief3D;
            context.OnTeardown(() => BoscaliSummer.Features.Spooktober.Runtime.SpooktoberAutomation.MapRelief3D = null);
#endif
            context.Logger.LogInfo("[Spooktober] Ready.");
        }

        private static void InstallKaiju(ModuleContext context)
        {
            context.AddSceneService<KaijuNet>(70);
            KaijuDirector director = context.AddSceneService<KaijuDirector>(71);
            director.Configure(context.Settings.Kaiju);
            context.AddService<IKaijuBoss>(director);
            context.Logger.LogInfo("[Kaiju] Ready: the host summons it from F1 > Kaiju. It rises out of the ground or sea, marches on the nearest airbase, throws heat-seeking spikes, sweeps a lagging mouth beam and claws close aircraft. 21 glowing weak spots are lockable game units; breaking them takes attacks away, and enough of them expose the heart.");
        }
    }
}
