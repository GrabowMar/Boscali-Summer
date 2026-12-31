using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace BoscaliSummer.Core.Game;

/// <summary>
/// Zero-boxing reflection handles for vanilla VFX and CPU-optimization patches:
/// flares, jet nozzles/afterburners/props, vapour emitters, tracers, particles,
/// HUD markers, minimap icons, unit detail scaling, dynamic lights, and shockwave/navlight leak fixes.
/// </summary>
internal static partial class GameRefs
{
    internal static class VfxRefs
    {
        // --- IRFlare & SpecialFlare (air-vfx) ---
        public static readonly MethodInfo IrFlareLaunch = Reflect.TryMethod(typeof(IRFlare), nameof(IRFlare.LaunchFlare));
        public static readonly MethodInfo IrFlareEmit = Reflect.TryMethod(typeof(IRFlare), nameof(IRFlare.Emit));
        public static readonly MethodInfo IrFlareUpdate = Reflect.TryMethod(typeof(IRFlare), "Update", Type.EmptyTypes);
        public static readonly MethodInfo IrFlareOnEnable = Reflect.TryMethod(typeof(IRFlare), "OnEnable", Type.EmptyTypes);
        public static readonly AccessTools.FieldRef<IRFlare, Vector3> IrFlareVelocityRef = Reflect.FieldRef<IRFlare, Vector3>("velocity");
        public static readonly AccessTools.FieldRef<IRFlare, float> IrFlareBurnTimeRef = Reflect.FieldRef<IRFlare, float>("burnTime");
        public static readonly AccessTools.FieldRef<IRFlare, ParticleSystem> IrFlareParticlesRef = Reflect.FieldRef<IRFlare, ParticleSystem>("flareParticles");
        public static readonly AccessTools.FieldRef<IRFlare, ParticleSystem> IrFlareSmokeParticlesRef = Reflect.FieldRef<IRFlare, ParticleSystem>("smokeParticles");
        public static readonly AccessTools.FieldRef<IRFlare, Light> IrFlareLightRef = Reflect.FieldRef<IRFlare, Light>("flareLight");
        public static readonly AccessTools.FieldRef<IRFlare, Aircraft> IrFlareAircraftRef = Reflect.FieldRef<IRFlare, Aircraft>("aircraft");

        public static readonly MethodInfo SpecialFlareLaunch = Reflect.TryMethod(typeof(SpecialFlare), nameof(SpecialFlare.LaunchFlare));
        public static readonly MethodInfo SpecialFlareEmit = Reflect.TryMethod(typeof(SpecialFlare), nameof(SpecialFlare.Emit));
        public static readonly MethodInfo SpecialFlareUpdate = Reflect.TryMethod(typeof(SpecialFlare), "Update", Type.EmptyTypes);
        public static readonly MethodInfo SpecialFlareOnEnable = Reflect.TryMethod(typeof(SpecialFlare), "OnEnable", Type.EmptyTypes);
        public static readonly AccessTools.FieldRef<SpecialFlare, Vector3> SpecialFlareVelocityRef = Reflect.FieldRef<SpecialFlare, Vector3>("velocity");
        public static readonly AccessTools.FieldRef<SpecialFlare, float> SpecialFlareBurnTimeRef = Reflect.FieldRef<SpecialFlare, float>("burnTime");
        public static readonly AccessTools.FieldRef<SpecialFlare, ParticleSystem> SpecialFlareParticlesRef = Reflect.FieldRef<SpecialFlare, ParticleSystem>("flareParticles");
        public static readonly AccessTools.FieldRef<SpecialFlare, ParticleSystem> SpecialFlareSmokeParticlesRef = Reflect.FieldRef<SpecialFlare, ParticleSystem>("smokeParticles");
        public static readonly AccessTools.FieldRef<SpecialFlare, Light> SpecialFlareLightRef = Reflect.FieldRef<SpecialFlare, Light>("flareLight");
        public static readonly AccessTools.FieldRef<SpecialFlare, ParticleSystemRenderer> SpecialFlareRendererRef = Reflect.FieldRef<SpecialFlare, ParticleSystemRenderer>("flareRenderer");
        public static readonly AccessTools.FieldRef<SpecialFlare, ParticleSystemRenderer> SpecialFlareSmokeRendererRef = Reflect.FieldRef<SpecialFlare, ParticleSystemRenderer>("smokeRenderer");
        public static readonly AccessTools.FieldRef<SpecialFlare, Color[]> SpecialFlareColorsRef = Reflect.FieldRef<SpecialFlare, Color[]>("listColor");

        // --- JetNozzle + Afterburner + JetParticleParameters (air-vfx) ---
        public static readonly MethodInfo JetNozzleSlowUpdate = Reflect.TryMethod(typeof(JetNozzle), nameof(JetNozzle.SlowUpdate), Type.EmptyTypes);
        public static readonly MethodInfo JetNozzleThrust = Reflect.TryMethod(typeof(JetNozzle), nameof(JetNozzle.Thrust));
        public static readonly AccessTools.FieldRef<JetNozzle, Aircraft> JetNozzleAircraftRef = Reflect.FieldRef<JetNozzle, Aircraft>("aircraft");
        public static readonly AccessTools.FieldRef<JetNozzle, ParticleSystem> JetNozzleGlowRef = Reflect.FieldRef<JetNozzle, ParticleSystem>("glow");
        public static readonly AccessTools.FieldRef<JetNozzle, Turbojet> JetNozzleTurbojetRef = Reflect.FieldRef<JetNozzle, Turbojet>("turbojet");

        public static readonly Type JetParticleParametersType = AccessTools.Inner(typeof(JetNozzle), "JetParticleParameters");
        public static readonly FieldInfo JetNozzleHeatHazeField = Reflect.Field(typeof(JetNozzle), "heatHaze");
        public static readonly FieldInfo JetParticleSystemField = Reflect.Field(JetParticleParametersType, "system");
        public static readonly MethodInfo JetParticleUpdateParticles = Reflect.TryMethod(JetParticleParametersType, "UpdateParticles");
        public static readonly Func<JetNozzle, ParticleSystem> JetNozzleHeatHazeSystemGetter =
            CompileNestedFieldGetter<JetNozzle, ParticleSystem>(JetNozzleHeatHazeField, JetParticleSystemField);

        public static readonly Type JetAfterburnerType = AircraftRefs.JetNozzleAfterburnerType;
        public static readonly MethodInfo JetAfterburnerRun = Reflect.TryMethod(JetAfterburnerType, "Run");
        public static readonly MethodInfo JetAfterburnerAudio = Reflect.TryMethod(JetAfterburnerType, "Audio");
        public static readonly Action<object, float, float> JetAfterburnerAudioFn =
            CompileObjectAction2<float, float>(JetAfterburnerType, JetAfterburnerAudio);
        public static readonly AccessTools.FieldRef<object, Renderer> JetAfterburnerFlameRef = Reflect.FieldRef<Renderer>(JetAfterburnerType, "flameRenderer");
        public static readonly AccessTools.FieldRef<object, Renderer> JetAfterburnerNozzleGlowRef = Reflect.FieldRef<Renderer>(JetAfterburnerType, "nozzleGlowRenderer");
        public static readonly AccessTools.FieldRef<object, Transform> JetAfterburnerDirectionRef = Reflect.FieldRef<Transform>(JetAfterburnerType, "thrustDirection");
        public static readonly AccessTools.FieldRef<object, float> JetAfterburnerThrottleStartRef = Reflect.FieldRef<float>(JetAfterburnerType, "throttleStart");
        public static readonly AccessTools.FieldRef<object, float> JetAfterburnerThrottleEndRef = Reflect.FieldRef<float>(JetAfterburnerType, "throttleEnd");
        public static readonly AccessTools.FieldRef<object, float> JetAfterburnerSmoothingRef = Reflect.FieldRef<float>(JetAfterburnerType, "smoothing");
        public static readonly AccessTools.FieldRef<object, float> JetAfterburnerAmountRef = Reflect.FieldRef<float>(JetAfterburnerType, "afterburnerAmount");
        public static readonly AccessTools.FieldRef<object, float> JetAfterburnerFlameBrightnessRef = Reflect.FieldRef<float>(JetAfterburnerType, "flameBrightness");
        public static readonly AccessTools.FieldRef<object, float> JetAfterburnerNozzleGlowBrightnessRef = Reflect.FieldRef<float>(JetAfterburnerType, "nozzleGlowBrightness");
        public static readonly AccessTools.FieldRef<object, float> JetAfterburnerTemperatureRef = Reflect.FieldRef<float>(JetAfterburnerType, "temperature");

        // --- VaporEmitter (air-vfx) ---
        public static readonly MethodInfo VaporEmitterEmit = Reflect.TryMethod(typeof(VaporEmitter), nameof(VaporEmitter.Emit));
        public static readonly AccessTools.FieldRef<VaporEmitter, bool> VaporEmitterLocalSpaceRef = Reflect.FieldRef<VaporEmitter, bool>("localSpace");
        public static readonly AccessTools.FieldRef<VaporEmitter, bool> VaporEmitterTransonicRef = Reflect.FieldRef<VaporEmitter, bool>("transonic");
        public static readonly AccessTools.FieldRef<VaporEmitter, bool> VaporEmitterContrailRef = Reflect.FieldRef<VaporEmitter, bool>("contrail");
        public static readonly AccessTools.FieldRef<VaporEmitter, float> VaporEmitterOpacityRef = Reflect.FieldRef<VaporEmitter, float>("currentOpacity");

        // --- ConstantSpeedProp & PropFan+Prop (air-vfx sharedMesh/sharedMaterial perf fix) ---
        public static readonly MethodInfo ConstantSpeedPropAnimate = Reflect.TryMethod(typeof(ConstantSpeedProp), "PropAnimate", Type.EmptyTypes);
        public static readonly AccessTools.FieldRef<ConstantSpeedProp, Aircraft> ConstantSpeedPropAircraftRef = Reflect.FieldRef<ConstantSpeedProp, Aircraft>("aircraft");
        public static readonly AccessTools.FieldRef<ConstantSpeedProp, MeshFilter> ConstantSpeedPropDiscRef = Reflect.FieldRef<ConstantSpeedProp, MeshFilter>("propDisc");
        public static readonly AccessTools.FieldRef<ConstantSpeedProp, Renderer> ConstantSpeedPropDiscRendererRef = Reflect.FieldRef<ConstantSpeedProp, Renderer>("propDiscRenderer");
        public static readonly AccessTools.FieldRef<ConstantSpeedProp, List<Mesh>> ConstantSpeedPropDiscMeshesRef = Reflect.FieldRef<ConstantSpeedProp, List<Mesh>>("propDiscMeshes");
        public static readonly AccessTools.FieldRef<ConstantSpeedProp, Material> ConstantSpeedPropBlurBaseMatRef = Reflect.FieldRef<ConstantSpeedProp, Material>("propBlurBaseMaterial");
        public static readonly AccessTools.FieldRef<ConstantSpeedProp, Material> ConstantSpeedPropBlurLightsMatRef = Reflect.FieldRef<ConstantSpeedProp, Material>("propBlurLightsMaterial");
        public static readonly AccessTools.FieldRef<ConstantSpeedProp, int> ConstantSpeedPropBlurIndexRef = Reflect.FieldRef<ConstantSpeedProp, int>("propBlurIndex");
        public static readonly AccessTools.FieldRef<ConstantSpeedProp, bool> ConstantSpeedPropStrikeRef = Reflect.FieldRef<ConstantSpeedProp, bool>("propStrike");
        public static readonly AccessTools.FieldRef<ConstantSpeedProp, GameObject> ConstantSpeedPropHubVisibleRef = Reflect.FieldRef<ConstantSpeedProp, GameObject>("hubVisible");
        public static readonly AccessTools.FieldRef<ConstantSpeedProp, AudioSource> ConstantSpeedPropAudioRef = Reflect.FieldRef<ConstantSpeedProp, AudioSource>("propAudio");
        public static readonly AccessTools.FieldRef<ConstantSpeedProp, float> ConstantSpeedPropRpmRef = Reflect.FieldRef<ConstantSpeedProp, float>("RPM");
        public static readonly AccessTools.FieldRef<ConstantSpeedProp, float> ConstantSpeedPropRpmLimitRef = Reflect.FieldRef<ConstantSpeedProp, float>("rpmLimit");
        public static readonly AccessTools.FieldRef<ConstantSpeedProp, float> ConstantSpeedPropRpmRatioRef = Reflect.FieldRef<ConstantSpeedProp, float>("rpmRatio");
        public static readonly AccessTools.FieldRef<ConstantSpeedProp, float> ConstantSpeedPropPitchRef = Reflect.FieldRef<ConstantSpeedProp, float>("PropPitch");
        public static readonly AccessTools.FieldRef<ConstantSpeedProp, float> ConstantSpeedPropBladeMaxPitchRef = Reflect.FieldRef<ConstantSpeedProp, float>("bladeMaxPitch");
        public static readonly AccessTools.FieldRef<ConstantSpeedProp, float> ConstantSpeedPropDiskThickMinRef = Reflect.FieldRef<ConstantSpeedProp, float>("propDiskThicknessMin");
        public static readonly AccessTools.FieldRef<ConstantSpeedProp, float> ConstantSpeedPropDiskThickMaxRef = Reflect.FieldRef<ConstantSpeedProp, float>("propDiskThicknessMax");

        public static readonly Type PropFanPropType = AccessTools.Inner(typeof(PropFan), "Prop");
        public static readonly MethodInfo PropFanPropAnimate = Reflect.TryMethod(PropFanPropType, "Animate", new[] { typeof(float), typeof(float) });
        public static readonly AccessTools.FieldRef<object, Transform> PropFanPropTransformRef = Reflect.FieldRef<Transform>(PropFanPropType, "transform");
        public static readonly AccessTools.FieldRef<object, bool> PropFanPropAntiClockwiseRef = Reflect.FieldRef<bool>(PropFanPropType, "antiClockwise");
        public static readonly AccessTools.FieldRef<object, Renderer> PropFanPropRendererRef = Reflect.FieldRef<Renderer>(PropFanPropType, "propRenderer");
        public static readonly AccessTools.FieldRef<object, Renderer> PropFanDiskRendererRef = Reflect.FieldRef<Renderer>(PropFanPropType, "diskRenderer");
        public static readonly AccessTools.FieldRef<object, MeshFilter> PropFanDiskMeshFilterRef = Reflect.FieldRef<MeshFilter>(PropFanPropType, "diskMeshFilter");
        public static readonly AccessTools.FieldRef<object, Mesh[]> PropFanDiskMeshesRef = Reflect.FieldRef<Mesh[]>(PropFanPropType, "diskMeshes");
        public static readonly AccessTools.FieldRef<object, bool> PropFanPropDamagedRef = Reflect.FieldRef<bool>(PropFanPropType, "damaged");

        // --- BulletSim+TracerView & ParticleEffectManager (air-vfx & perf-architect) ---
        public static readonly Type BulletSimTracerViewType = AccessTools.Inner(typeof(BulletSim), "TracerView");
        public static readonly MethodInfo BulletSimTracerViewSetup = Reflect.TryMethod(BulletSimTracerViewType, "Setup");
        public static readonly AccessTools.FieldRef<object, Renderer> BulletSimTracerViewRendRef = Reflect.FieldRef<Renderer>(BulletSimTracerViewType, "rend");
        public static readonly AccessTools.FieldRef<BulletSim, Unit> BulletSimOwnerRef = Reflect.FieldRef<BulletSim, Unit>("owner");
        public static readonly AccessTools.FieldRef<BulletSim, bool> BulletSimVisualOnlyRef = Reflect.FieldRef<BulletSim, bool>("visualOnly");

        public static readonly MethodInfo ParticleEffectManagerEmitParticles = Reflect.TryMethod(
            typeof(ParticleEffectManager), nameof(ParticleEffectManager.EmitParticles));
        public static readonly MethodInfo PrefabEffectPlay = Reflect.TryMethod(
            typeof(ParticleEffectManager.PrefabEffect), nameof(ParticleEffectManager.PrefabEffect.Play),
            new[] { typeof(Vector3), typeof(Quaternion) });

        // --- Vanilla CPU & Material-Leak Optimization Refs (perf-architect) ---
        public static readonly MethodInfo HudUnitMarkerUpdatePosition = Reflect.TryMethod(
            typeof(HUDUnitMarker), nameof(HUDUnitMarker.UpdatePosition),
            new[] { typeof(FactionHQ), typeof(GlobalPosition), typeof(Vector3) });
        public static readonly AccessTools.FieldRef<HUDUnitMarker, Unit> HudUnitMarkerUnitRef = Reflect.FieldRef<HUDUnitMarker, Unit>("unit");
        public static readonly AccessTools.FieldRef<HUDUnitMarker, Image> HudUnitMarkerImageRef = Reflect.FieldRef<HUDUnitMarker, Image>("image");
        public static readonly AccessTools.FieldRef<HUDUnitMarker, Transform> HudUnitMarkerTransformRef = Reflect.FieldRef<HUDUnitMarker, Transform>("_transform");
        public static readonly AccessTools.FieldRef<HUDUnitMarker, bool> HudUnitMarkerSelectedRef = Reflect.FieldRef<HUDUnitMarker, bool>("selected");
        public static readonly AccessTools.FieldRef<HUDUnitMarker, bool> HudUnitMarkerHiddenRef = Reflect.FieldRef<HUDUnitMarker, bool>("hidden");
        public static readonly AccessTools.FieldRef<HUDUnitMarker, bool> HudUnitMarkerOutdatedRef = Reflect.FieldRef<HUDUnitMarker, bool>("outdated");
        public static readonly AccessTools.FieldRef<HUDUnitMarker, bool> HudUnitMarkerFreshRef = Reflect.FieldRef<HUDUnitMarker, bool>("fresh");
        public static readonly AccessTools.FieldRef<HUDUnitMarker, bool> HudUnitMarkerFlashingRef = Reflect.FieldRef<HUDUnitMarker, bool>("flashing");

        public static readonly MethodInfo DynamicMapUpdateIcons = Reflect.TryMethod(typeof(DynamicMap), "UpdateIcons", Type.EmptyTypes);
        public static readonly MethodInfo DynamicMapUpdateMap = Reflect.TryMethod(typeof(DynamicMap), "UpdateMap", Type.EmptyTypes);
        public static readonly AccessTools.FieldRef<DynamicMap, bool> DynamicMapIsJumpingRef = Reflect.FieldRef<DynamicMap, bool>("isJumping");

        public static readonly MethodInfo CameraStateManagerSetUnitDetail = Reflect.TryMethod(typeof(CameraStateManager), "SetUnitDetail", Type.EmptyTypes);
        public static readonly AccessTools.FieldRef<CameraStateManager, int> CameraDetailAircraftIndexRef = Reflect.FieldRef<CameraStateManager, int>("detailAircraftIndex");
        public static readonly AccessTools.FieldRef<CameraStateManager, int> CameraDetailUnitIndexRef = Reflect.FieldRef<CameraStateManager, int>("detailUnitIndex");

        public static readonly MethodInfo ShipUpdateParticles = Reflect.TryMethod(typeof(Ship), "UpdateParticles", Type.EmptyTypes);
        public static readonly Type ShipWakeParticlesType = AccessTools.Inner(typeof(Ship), "WakeParticles");
        public static readonly FieldInfo ShipWakeParticlesField = Reflect.Field(typeof(Ship), "wakeParticles");
        public static readonly MethodInfo ShipWakeParticlesStop = Reflect.TryMethod(ShipWakeParticlesType, "Stop", Type.EmptyTypes);
        public static readonly Action<Ship> ShipStopWakesFn = CompileStopShipWakes();

        public static readonly MethodInfo DamageParticlesUpdate = Reflect.TryMethod(typeof(DamageParticles), "Update", Type.EmptyTypes);
        public static readonly AccessTools.FieldRef<DamageParticles, Light> DamageParticlesFireLightRef = Reflect.FieldRef<DamageParticles, Light>("fireLight");

        public static readonly MethodInfo LightAnimationUpdate = Reflect.TryMethod(typeof(LightAnimation), "Update", Type.EmptyTypes);
        public static readonly AccessTools.FieldRef<LightAnimation, Light> LightAnimationLightRef = Reflect.FieldRef<LightAnimation, Light>("animatedLight");
        public static readonly AccessTools.FieldRef<LightAnimation, float> LightAnimationIntensityRef = Reflect.FieldRef<LightAnimation, float>("lightIntensity");

        public static readonly MethodInfo ShockwaveOnDestroy = Reflect.TryMethod(typeof(Shockwave), "OnDestroy", Type.EmptyTypes);
        public static readonly AccessTools.FieldRef<Shockwave, DecalProjector> ShockwaveDecalProjectorRef = Reflect.FieldRef<Shockwave, DecalProjector>("decalProjector");
        public static readonly AccessTools.FieldRef<Shockwave, Material> ShockwaveVaporCloudMatRef = Reflect.FieldRef<Shockwave, Material>("vaporCloudMat");

        public static readonly MethodInfo NavLightInitialize = Reflect.TryMethod(
            NativeCore.NavLightType, "Initialize", new[] { typeof(Aircraft), typeof(NavLights) });
        public static readonly AccessTools.FieldRef<object, Renderer> NavLightRendererRef = Reflect.FieldRef<Renderer>(NativeCore.NavLightType, "renderer");
        public static readonly AccessTools.FieldRef<object, Material> NavLightBaseMaterialRef = Reflect.FieldRef<Material>(NativeCore.NavLightType, "baseMaterial");
        public static readonly AccessTools.FieldRef<object, Material> NavLightLitMaterialRef = Reflect.FieldRef<Material>(NativeCore.NavLightType, "litMaterial");
        public static readonly AccessTools.FieldRef<object, bool> NavLightIsOnRef = Reflect.FieldRef<bool>(NativeCore.NavLightType, "isOn");

        internal static void Validate(List<string> missing)
        {
            Check(IrFlareLaunch, "IRFlare.LaunchFlare", missing);
            Check(IrFlareEmit, "IRFlare.Emit", missing);
            Check(IrFlareUpdate, "IRFlare.Update", missing);
            Check(IrFlareLightRef, "IRFlare.flareLight(ref)", missing);
            Check(SpecialFlareLaunch, "SpecialFlare.LaunchFlare", missing);
            Check(SpecialFlareEmit, "SpecialFlare.Emit", missing);
            Check(SpecialFlareLightRef, "SpecialFlare.flareLight(ref)", missing);

            Check(JetNozzleSlowUpdate, "JetNozzle.SlowUpdate", missing);
            Check(JetNozzleHeatHazeSystemGetter, "JetNozzle.heatHaze.system(getter)", missing);
            Check(JetAfterburnerRun, "JetNozzle.Afterburner.Run", missing);
            Check(JetAfterburnerFlameRef, "JetNozzle.Afterburner.flameRenderer(ref)", missing);
            Check(JetAfterburnerNozzleGlowRef, "JetNozzle.Afterburner.nozzleGlowRenderer(ref)", missing);

            Check(VaporEmitterEmit, "VaporEmitter.Emit", missing);
            Check(VaporEmitterContrailRef, "VaporEmitter.contrail(ref)", missing);
            Check(ConstantSpeedPropAnimate, "ConstantSpeedProp.PropAnimate", missing);
            Check(ConstantSpeedPropDiscRef, "ConstantSpeedProp.propDisc(ref)", missing);
            Check(PropFanPropAnimate, "PropFan.Prop.Animate", missing);
            Check(PropFanDiskMeshFilterRef, "PropFan.Prop.diskMeshFilter(ref)", missing);

            Check(BulletSimTracerViewSetup, "BulletSim.TracerView.Setup", missing);
            Check(BulletSimTracerViewRendRef, "BulletSim.TracerView.rend(ref)", missing);
            Check(ParticleEffectManagerEmitParticles, "ParticleEffectManager.EmitParticles", missing);
            Check(PrefabEffectPlay, "ParticleEffectManager.PrefabEffect.Play", missing);

            Check(HudUnitMarkerUpdatePosition, "HUDUnitMarker.UpdatePosition", missing);
            Check(HudUnitMarkerTransformRef, "HUDUnitMarker._transform(ref)", missing);
            Check(DynamicMapUpdateIcons, "DynamicMap.UpdateIcons", missing);
            Check(CameraStateManagerSetUnitDetail, "CameraStateManager.SetUnitDetail", missing);
            Check(ShipUpdateParticles, "Ship.UpdateParticles", missing);
            Check(ShipStopWakesFn, "Ship.StopWakes(fn)", missing);
            Check(DamageParticlesUpdate, "DamageParticles.Update", missing);
            Check(DamageParticlesFireLightRef, "DamageParticles.fireLight(ref)", missing);
            Check(LightAnimationUpdate, "LightAnimation.Update", missing);
            Check(LightAnimationLightRef, "LightAnimation.animatedLight(ref)", missing);
            Check(ShockwaveOnDestroy, "Shockwave.OnDestroy", missing);
            Check(ShockwaveDecalProjectorRef, "Shockwave.decalProjector(ref)", missing);
            Check(NavLightInitialize, "NavLights.NavLight.Initialize", missing);
            Check(NavLightRendererRef, "NavLights.NavLight.renderer(ref)", missing);
        }

        private static Func<TTarget, TLeaf> CompileNestedFieldGetter<TTarget, TLeaf>(FieldInfo outerField, FieldInfo innerField)
            where TTarget : class
        {
            if (outerField == null || innerField == null) return null;
            try
            {
                ParameterExpression p = Expression.Parameter(typeof(TTarget), "t");
                Expression outer = Expression.Field(p, outerField);
                Expression inner = Expression.Field(outer, innerField);
                if (innerField.FieldType != typeof(TLeaf)) inner = Expression.Convert(inner, typeof(TLeaf));
                return Expression.Lambda<Func<TTarget, TLeaf>>(inner, p).Compile();
            }
            catch (Exception ex)
            {
                ModLog.WarnOnce("GameRefs.NestedGetter:" + outerField.Name + "." + innerField.Name, ex);
                return null;
            }
        }

        private static Action<object, T1, T2> CompileObjectAction2<T1, T2>(Type declaringType, MethodInfo method)
        {
            if (declaringType == null || method == null) return null;
            try
            {
                ParameterExpression target = Expression.Parameter(typeof(object), "t");
                ParameterExpression a1 = Expression.Parameter(typeof(T1), "a1");
                ParameterExpression a2 = Expression.Parameter(typeof(T2), "a2");
                Expression call = Expression.Call(Expression.Convert(target, declaringType), method, a1, a2);
                return Expression.Lambda<Action<object, T1, T2>>(call, target, a1, a2).Compile();
            }
            catch (Exception ex)
            {
                ModLog.WarnOnce("GameRefs.ObjectAction2:" + declaringType.Name + "." + method.Name, ex);
                return null;
            }
        }

        private static Action<Ship> CompileStopShipWakes()
        {
            if (ShipWakeParticlesField == null || ShipWakeParticlesType == null || ShipWakeParticlesStop == null)
                return null;
            try
            {
                // Compiles: if (ship.wakeParticles != null) for (int i = 0; i < arr.Length; i++) arr[i]?.Stop();
                ParameterExpression ship = Expression.Parameter(typeof(Ship), "ship");
                ParameterExpression arr = Expression.Variable(ShipWakeParticlesField.FieldType, "arr");
                ParameterExpression idx = Expression.Variable(typeof(int), "i");
                ParameterExpression item = Expression.Variable(ShipWakeParticlesType, "w");
                LabelTarget brk = Expression.Label("brk");

                Expression body = Expression.Block(
                    new[] { arr, idx, item },
                    Expression.Assign(arr, Expression.Field(ship, ShipWakeParticlesField)),
                    Expression.IfThen(
                        Expression.NotEqual(arr, Expression.Constant(null, arr.Type)),
                        Expression.Block(
                            Expression.Assign(idx, Expression.Constant(0)),
                            Expression.Loop(
                                Expression.Block(
                                    Expression.IfThen(
                                        Expression.GreaterThanOrEqual(idx, Expression.ArrayLength(arr)),
                                        Expression.Break(brk)),
                                    Expression.Assign(item, Expression.ArrayIndex(arr, idx)),
                                    Expression.IfThen(
                                        Expression.NotEqual(item, Expression.Constant(null, ShipWakeParticlesType)),
                                        Expression.Call(item, ShipWakeParticlesStop)),
                                    Expression.PostIncrementAssign(idx)),
                                brk))));

                return Expression.Lambda<Action<Ship>>(body, ship).Compile();
            }
            catch (Exception ex)
            {
                ModLog.WarnOnce("GameRefs.ShipStopWakes", ex);
                return null;
            }
        }
    }
}
