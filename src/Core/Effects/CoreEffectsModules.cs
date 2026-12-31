using System;
using BoscaliSummer.Core.Effects.Buildings;
using BoscaliSummer.Core.Effects.Dlss;
using BoscaliSummer.Core.Effects.Fire;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Effects.Immersion;
using BoscaliSummer.Core.Effects.PostFx;

namespace BoscaliSummer.Core.Effects;

/// <summary>
/// Declares the three effect modules that live in Core (Fire &amp; Destruction, Effects, Immersion) and lists the patches,
/// services, tick order and ports each one installs.
/// </summary>
internal static class CoreEffectsModules
{
    public static FeatureModule[] Compose(SettingsRegistry settings)
    {
        return new FeatureModule[]
        {
            new FireDestructionCoreModule(),
            new PostFxCoreModule(),
            new ImmersionCoreModule(),
        };
    }

    private sealed class FireDestructionCoreModule : BoscaliExtension
    {
        public override string Id => "fire-and-destruction";
        public override string DisplayName => "Fire & Destruction";
        public override string Summary => "Fire spread & lasting wrecks";
        public override string Description => "Persistent fires spread across forests and towns, wrecks linger, and buildings collapse.";
        public override bool AffectsBattlefield => true;
        public override Type[] PatchTypes => new[]
        {
            typeof(BulletImpactPatch),
            typeof(MissileImpactPatch),
            typeof(GroundVehicleDestructionPatch),
            typeof(HostBuildingDestructPatch),
            typeof(AircraftWreckPersistencePatch),
        };

        public override void Install(ModuleContext ctx)
        {
            var settings = new FireAndDestructionSettings(ctx);
            ctx.OnTeardown(settings.Unsubscribe);
            WorldFireService fire = ctx.AddSceneService<WorldFireService>(25);
            fire.Configure(settings, ctx.Registry.Diagnostics);
            var ruins = new RuinLedger();
            ctx.AddRunner(ruins, TickMask.None, resetOrder: 26);
            ctx.OnTeardown(ruins.Dispose);
            FireNet.Register(ctx, settings);
        }
    }

    private sealed class PostFxCoreModule : BoscaliExtension
    {
        public override string Id => "effects";
        public override string DisplayName => "Effects";
        public override bool ClientOnly => true;
        public override Type[] PatchTypes => new[]
        {
            typeof(FeedStackRecoveryPatch),
            typeof(BuildingDestructPatch),
            typeof(BuildingDestructPatch.ReplayScope),
            typeof(BuildingHitPatch),
            typeof(UnitBuildingHitPatch),
            typeof(UnitBuildingDestructPatch),
            typeof(BulletHitMarkPatch),
            typeof(MissileScorchPatch),
            typeof(NightVisionGainPatch),
            typeof(DlssInitializeStackedCameraDataPatch),
            typeof(DlssInitializeAdditionalCameraDataPatch),
            typeof(DlssInitializeScaledDimensionsPatch),
            typeof(DlssIsTemporalAAEnabledPatch),
            typeof(DlssCalculateJitterPatch),
            typeof(DlssRenderStpPatch),
            typeof(DlssMainTransientColorPatch),
            typeof(DlssMainTransientDepthPatch),
            typeof(DlssFloatingOriginResetPatch),
            typeof(DlssAntiAliasingGuardPatch),
            typeof(DlssUpdateTemporalAATargetsPatch),
        };

        public override void Install(ModuleContext ctx)
        {
            var settings = new EffectsSettings(ctx);
            UnityEngine.Transform rootTransform = ctx.RuntimeRoot != null ? ctx.RuntimeRoot.transform : null;
            ctx.BindState(
                () => ScorchDecalMaterialResolver.Diagnostics = ctx.Registry.Diagnostics,
                () => ScorchDecalMaterialResolver.Diagnostics = null);

            var postFx = new PostFxService();
            postFx.Configure(settings, rootTransform);
            ctx.AddRunner(postFx, TickMask.Frame, subsystem: Id, resetOrder: 15);
            ctx.AddClientEffect(postFx);
            ctx.OnTeardown(postFx.Dispose);

            FireVisualsManager visuals = ctx.AddSceneService<FireVisualsManager>(27);
            ctx.AddClientEffect(visuals);

            var buildingDamage = new BuildingDamageService();
            buildingDamage.Configure(settings);
            ctx.AddRunner(buildingDamage, TickMask.Frame | TickMask.Late, subsystem: Id, resetOrder: 28);
            ctx.AddClientEffect(buildingDamage);
            ctx.OnTeardown(buildingDamage.Dispose);

            var nvg = new NightVisionLook();
            nvg.Configure(settings, rootTransform);
            ctx.AddRunner(nvg, TickMask.Frame, subsystem: Id, resetOrder: 45);
            ctx.OnTeardown(nvg.Dispose);

            var dlss = new DlssService();
            dlss.Configure(settings);
            ctx.AddRunner(dlss, TickMask.Frame, subsystem: Id, resetOrder: 16);
            ctx.AddClientEffect(dlss);
            ctx.OnTeardown(dlss.Dispose);
        }
    }

    private sealed class ImmersionCoreModule : BoscaliExtension
    {
        public override string Id => "immersion";
        public override string DisplayName => "Immersion";
        public override string Summary => "G-cues, visor & pilot body";
        public override string Description => "Cockpit audio cues, G-forces, pilot body, visor, and on-foot atmosphere. Local only.";
        public override bool ClientOnly => true;
        public override bool AffectsBattlefield => false;
        public override Type[] PatchTypes => new[]
        {
            typeof(CockpitHeadRotationPatch),
            typeof(CockpitHeadResetPatch),
            typeof(GunShotShakePatch),
            typeof(PlayerHitPatch),
            typeof(HurtPicturePatch),
            typeof(RadarToneCapturePatch),
            typeof(RadarToneSwapPatch),
            typeof(ThreatListAlertExemptPatch),
            typeof(ThreatListMissileCompatPatch),
            typeof(InterfaceSoftPatch),
            typeof(StallHornPatch),
            typeof(RpmWarningSoftPatch),
            typeof(VrsWarningSoftPatch),
            typeof(RotorWarning3dSoftPatch),
            typeof(NearMissCrackPatch),
            typeof(ExplosionMufflePatch),
            typeof(SeatedPilotOutfitPatch),
            typeof(EjectedPilotOutfitPatch),
            typeof(ParkedEnterPatch),
            typeof(ParkedLeavePatch),
            typeof(ParkedNavLightPatch),
            typeof(NuclearShockwavePatch),
            typeof(IrFlareLaunchPatch),
            typeof(IrFlareEmitPatch),
            typeof(SpecialFlareLaunchPatch),
            typeof(SpecialFlareEmitPatch),
            typeof(JetAfterburnerMpbPatch),
            typeof(JetNozzleHeatHazeCullPatch),
            typeof(ConstantSpeedPropPerfPatch),
            typeof(PropFanPerfPatch),
            typeof(VanillaVaporSuppressPatch),
            typeof(PrefabImpactCheckoutPatch),
            typeof(PrefabImpactFxPatch),
            typeof(TracerCrispnessPatch),
        };

        public override void Install(ModuleContext ctx)
        {
            ctx.BindState(
                SunGlare.Prewarm,
                SoftTones.Release);
            var settings = new ImmersionSettings(ctx);

            var immersion = new CockpitImmersionService(ctx.RuntimeRoot);
            immersion.Configure(settings);
            ctx.AddRunner(immersion, TickMask.Frame | TickMask.Physics, subsystem: Id, resetOrder: 30);
            ctx.AddClientEffect(immersion);
            ctx.OnTeardown(immersion.Dispose);
            ctx.BindPort(CockpitState.KneeboardSlot, CockpitImmersionService.CreateKneeboardPort());
            ctx.BindPort(CockpitState.LightingSlot, immersion.CreateLightingPort());

            var pilot = new CockpitPilot();
            pilot.Configure(settings, CockpitImmersionService.KneeboardGallery);
            ctx.AddRunner(pilot, TickMask.Late, subsystem: Id, resetOrder: 31);
            ctx.AddClientEffect(pilot);
            ctx.OnTeardown(pilot.Dispose);

            var world = new WorldFx(ctx.RuntimeRoot);
            world.Configure(settings);
            ctx.AddRunner(world, TickMask.Frame, subsystem: Id, resetOrder: 32);
            ctx.AddClientEffect(world);
            ctx.OnTeardown(world.Dispose);
        }
    }
}
