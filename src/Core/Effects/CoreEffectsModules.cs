using System;
using BoscaliSummer.Core.Effects.Buildings;
using BoscaliSummer.Core.Effects.Fire;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Effects.Immersion;
using BoscaliSummer.Core.Effects.PostFx;

namespace BoscaliSummer.Core.Effects;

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

    private sealed class FireDestructionCoreModule : FeatureModule
    {
        public override string Id => "fire-and-destruction";
        public override string DisplayName => "Fire and destruction";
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
            WorldFireService fire = ctx.AddSceneService<WorldFireService>(25);
            fire.Configure(settings, ctx.Registry.Diagnostics);
            ctx.AddSceneService<RuinLedger>(26);
            FireNet.Register(ctx, settings);
        }
    }

    private sealed class PostFxCoreModule : FeatureModule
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
        };

        public override void Install(ModuleContext ctx)
        {
            var settings = new EffectsSettings(ctx);
            ScorchDecalMaterialResolver.Diagnostics = ctx.Registry.Diagnostics;

            PostFxService postFx = ctx.AddSceneService<PostFxService>(15);
            postFx.Configure(settings);
            ctx.AddClientEffect(postFx);

            FireVisualsManager visuals = ctx.AddSceneService<FireVisualsManager>(27);
            ctx.AddClientEffect(visuals);

            BuildingDamageService buildingDamage = ctx.AddSceneService<BuildingDamageService>(28);
            buildingDamage.Configure(settings);
            ctx.AddClientEffect(buildingDamage);

            SmokeVolumeService smokeVolume = ctx.AddSceneService<SmokeVolumeService>(29);
            smokeVolume.Configure(settings);
            ctx.AddClientEffect(smokeVolume);

            NightVisionLook nvg = ctx.AddSceneService<NightVisionLook>(45);
            nvg.Configure(settings);

            ctx.OnTeardown(() =>
            {
                ScorchDecalMaterialResolver.Diagnostics = null;
                SmokeVolume.Release();
            });
        }
    }

    private sealed class ImmersionCoreModule : FeatureModule
    {
        public override string Id => "immersion";
        public override string DisplayName => "Immersion";
        public override bool ClientOnly => true;
        public override Type[] PatchTypes => new[]
        {
            typeof(CockpitHeadRotationPatch),
            typeof(CockpitHeadResetPatch),
            typeof(GunShotShakePatch),
            typeof(PlayerHitPatch),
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
        };

        public override void Install(ModuleContext ctx)
        {
            SunGlare.Prewarm();
            var settings = new ImmersionSettings(ctx);

            CockpitImmersionService immersion = ctx.AddSceneService<CockpitImmersionService>(30);
            immersion.Configure(settings);
            ctx.AddClientEffect(immersion);

            CockpitPilot pilot = ctx.AddSceneService<CockpitPilot>(31);
            pilot.Configure(settings, CockpitImmersionService.KneeboardGallery);
            ctx.AddClientEffect(pilot);

            WorldFx world = ctx.AddSceneService<WorldFx>(32);
            world.Configure(settings);
            ctx.AddClientEffect(world);

            ctx.OnTeardown(() =>
            {
                SoftTones.Master = null;
                SoftTones.Soft = null;
            });
        }
    }
}
