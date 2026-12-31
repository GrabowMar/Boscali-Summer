// Adapted from KuanMi/UnityDLSSNR (MIT License, Copyright (c) 2026 KuanMi)
// https://github.com/Kuan-Mi/UnityDLSSNR
// Harmony patches integrating DLSS SR/NR into URP 17's STP upscaling slot and Nuclear Option's
// dual mainCamera (world) + cockpitCamRender (native-res overlay) camera stack.

using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Core.Effects.Dlss;

// Zero-alloc cached access to URP 17 internal members (BoscaliSummer does not publicize URP).
internal static class DlssUrpAccess
{
    private const BindingFlags InstNonPublic = BindingFlags.Instance | BindingFlags.NonPublic;
    private const BindingFlags InstAny = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags StaticNonPublic = BindingFlags.Static | BindingFlags.NonPublic;

    internal static readonly Assembly UrpAsm = typeof(UniversalRenderPipeline).Assembly;

    private static readonly Type FilterEnum = UrpAsm.GetType("UnityEngine.Rendering.Universal.ImageUpscalingFilter");
    private static readonly Type ScalingEnum = UrpAsm.GetType("UnityEngine.Rendering.Universal.ImageScalingMode");
    private static readonly Type ActiveIdEnum = UrpAsm.GetType("UnityEngine.Rendering.Universal.UniversalResourceDataBase+ActiveID");

    private static readonly object BoxedFilterLinear = FilterEnum != null ? Enum.ToObject(FilterEnum, 0) : null;
    private static readonly object BoxedFilterStp = FilterEnum != null ? Enum.ToObject(FilterEnum, 3) : null;
    private static readonly object BoxedScalingNone = ScalingEnum != null ? Enum.ToObject(ScalingEnum, 0) : null;
    private static readonly object BoxedScalingUpscaling = ScalingEnum != null ? Enum.ToObject(ScalingEnum, 1) : null;
    private static readonly object BoxedActiveIdCamera = ActiveIdEnum != null ? Enum.ToObject(ActiveIdEnum, 0) : null;

    private static readonly FieldInfo UpscalingFilterField = typeof(UniversalCameraData).GetField("upscalingFilter", InstNonPublic);
    private static readonly FieldInfo ImageScalingModeField = typeof(UniversalCameraData).GetField("imageScalingMode", InstNonPublic);
    private static readonly FieldInfo TaaHistoryField = typeof(UniversalCameraData).GetField("taaHistory", InstNonPublic);
    private static readonly FieldInfo StpHistoryField = typeof(UniversalCameraData).GetField("stpHistory", InstNonPublic);
    private static readonly FieldInfo PixelWidthField = typeof(UniversalCameraData).GetField("pixelWidth", InstNonPublic);
    private static readonly FieldInfo PixelHeightField = typeof(UniversalCameraData).GetField("pixelHeight", InstNonPublic);

    private static readonly PropertyInfo ActiveColorIdProp = typeof(UniversalResourceData).GetProperty("activeColorID", InstNonPublic);
    private static readonly PropertyInfo ActiveDepthIdProp = typeof(UniversalResourceData).GetProperty("activeDepthID", InstNonPublic);

    private static readonly FieldInfo CurrentColorHandleField = typeof(UniversalRenderer).GetField("m_CurrentColorHandle", StaticNonPublic);
    private static readonly FieldInfo CopyDepthPassField = typeof(UniversalRenderer).GetField("m_CopyDepthPass", InstNonPublic);
    private static readonly FieldInfo XrCopyDepthPassField = typeof(UniversalRenderer).GetField("m_XRCopyDepthPass", InstNonPublic);

    private static readonly Func<UniversalCameraData, bool> IsStpEnabledFn = CreateInstanceBoolFn<UniversalCameraData>("IsSTPEnabled");
    private static readonly Func<ScriptableRenderer, bool> SupportsMotionVectorsFn = CreateInstanceBoolFn<ScriptableRenderer>("SupportsMotionVectors");

    private static readonly AccessTools.FieldRef<UniversalCameraData, int> PixelWidthRef = Reflect.FieldRef<UniversalCameraData, int>(PixelWidthField);
    private static readonly AccessTools.FieldRef<UniversalCameraData, int> PixelHeightRef = Reflect.FieldRef<UniversalCameraData, int>(PixelHeightField);
    private static readonly Action<UniversalCameraData> SetFilterLinearFn = CompileFieldAssign(UpscalingFilterField, BoxedFilterLinear);
    private static readonly Action<UniversalCameraData> SetFilterStpFn = CompileFieldAssign(UpscalingFilterField, BoxedFilterStp);
    private static readonly Action<UniversalCameraData> SetScalingNoneFn = CompileFieldAssign(ImageScalingModeField, BoxedScalingNone);
    private static readonly Action<UniversalCameraData> SetScalingUpscalingFn = CompileFieldAssign(ImageScalingModeField, BoxedScalingUpscaling);
    private static readonly Func<UniversalCameraData, CameraHistoryItem> GetTaaHistoryFn = CompileHistoryGetter(TaaHistoryField);
    private static readonly Func<UniversalCameraData, CameraHistoryItem> GetStpHistoryFn = CompileHistoryGetter(StpHistoryField);
    private static readonly Action<UniversalCameraData, CameraHistoryItem> SetTaaHistoryFn = CompileHistorySetter(TaaHistoryField);
    private static readonly Action<UniversalCameraData, CameraHistoryItem> SetStpHistoryFn = CompileHistorySetter(StpHistoryField);
    private static readonly MethodInfo BindBoundPropSetterMethod =
        typeof(DlssUrpAccess).GetMethod(nameof(BindBoundPropSetter), BindingFlags.Static | BindingFlags.NonPublic);
    private static readonly MethodInfo BindOpenPropSetterMethod =
        typeof(DlssUrpAccess).GetMethod(nameof(BindOpenPropSetter), BindingFlags.Static | BindingFlags.NonPublic);

    private static readonly Action<UniversalResourceData> SetActiveColorCameraFn = CompilePropAssign<UniversalResourceData>(ActiveColorIdProp, BoxedActiveIdCamera);
    private static readonly Action<UniversalResourceData> SetActiveDepthCameraFn = CompilePropAssign<UniversalResourceData>(ActiveDepthIdProp, BoxedActiveIdCamera);
    private static readonly object BoxedZeroInt = 0;
    private static readonly Action ResetCurrentColorHandleFn = CompileStaticFieldAssign(CurrentColorHandleField, BoxedZeroInt);
    private static readonly Func<UniversalRenderer, object> GetCopyDepthPassFn = CompileObjGetter<UniversalRenderer>(CopyDepthPassField);
    private static readonly Func<UniversalRenderer, object> GetXrCopyDepthPassFn = CompileObjGetter<UniversalRenderer>(XrCopyDepthPassField);

    private static readonly object BoxedOneInt = 1;
    private static readonly object BoxedTrue = true;
    private static readonly object BoxedFalse = false;

    private static bool copyDepthResolved;
    private static PropertyInfo copyDepthMsaaProp;
    private static PropertyInfo copyDepthToDepthProp;
    private static FieldInfo copyDepthResolvedField;
    private static Action<object, int> setCopyDepthMsaaFn;
    private static Action<object, bool> setCopyDepthToDepthFn;
    private static Action<object, bool> setCopyDepthResolvedFn;

    private static Action<UniversalCameraData> CompileFieldAssign(FieldInfo field, object constant)
    {
        if (field == null || constant == null) return null;
        if (!field.FieldType.IsEnum || Enum.GetUnderlyingType(field.FieldType) != typeof(int))
            return null;
        try
        {
            AccessTools.FieldRef<UniversalCameraData, int> refFn =
                AccessTools.FieldRefAccess<UniversalCameraData, int>(field);
            int value = Convert.ToInt32(constant);
            return t => refFn(t) = value;
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("DlssUrpAccess.FieldAssign:" + field.Name, ex);
            return null;
        }
    }

    private static Action<TTarget> CompilePropAssign<TTarget>(PropertyInfo prop, object constant) where TTarget : class
    {
        MethodInfo setter = prop != null ? prop.GetSetMethod(true) : null;
        if (setter == null || constant == null || BindBoundPropSetterMethod == null) return null;
        try
        {
            return (Action<TTarget>)BindBoundPropSetterMethod
                .MakeGenericMethod(typeof(TTarget), prop.PropertyType)
                .Invoke(null, new object[] { setter, constant });
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("DlssUrpAccess.PropAssign:" + prop.Name, ex);
            return null;
        }
    }

    private static Action<TTarget> BindBoundPropSetter<TTarget, TVal>(MethodInfo setter, object boxedValue) where TTarget : class
    {
        var fn = (Action<TTarget, TVal>)Delegate.CreateDelegate(typeof(Action<TTarget, TVal>), setter);
        TVal value = (TVal)boxedValue;
        return t => fn(t, value);
    }

    private static Action CompileStaticFieldAssign(FieldInfo field, object constant)
    {
        if (field == null || constant == null || field.FieldType != typeof(int)) return null;
        try
        {
            AccessTools.FieldRef<int> refFn = AccessTools.StaticFieldRefAccess<int>(field);
            int value = (int)constant;
            return () => refFn() = value;
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("DlssUrpAccess.StaticFieldAssign:" + field.Name, ex);
            return null;
        }
    }

    private static Func<UniversalCameraData, CameraHistoryItem> CompileHistoryGetter(FieldInfo field)
    {
        if (field == null || !typeof(CameraHistoryItem).IsAssignableFrom(field.FieldType)) return null;
        try
        {
            AccessTools.FieldRef<UniversalCameraData, CameraHistoryItem> refFn =
                AccessTools.FieldRefAccess<UniversalCameraData, CameraHistoryItem>(field);
            return t => refFn(t);
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("DlssUrpAccess.HistoryGet:" + field.Name, ex);
            return null;
        }
    }

    private static Action<UniversalCameraData, CameraHistoryItem> CompileHistorySetter(FieldInfo field)
    {
        if (field == null || !typeof(CameraHistoryItem).IsAssignableFrom(field.FieldType)) return null;
        try
        {
            AccessTools.FieldRef<UniversalCameraData, CameraHistoryItem> refFn =
                AccessTools.FieldRefAccess<UniversalCameraData, CameraHistoryItem>(field);
            return (t, v) => refFn(t) = v;
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("DlssUrpAccess.HistorySet:" + field.Name, ex);
            return null;
        }
    }

    private static Func<TTarget, object> CompileObjGetter<TTarget>(FieldInfo field) where TTarget : class
    {
        if (field == null || field.FieldType.IsValueType) return null;
        try
        {
            AccessTools.FieldRef<TTarget, object> refFn =
                AccessTools.FieldRefAccess<TTarget, object>(field);
            return t => refFn(t);
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("DlssUrpAccess.ObjGet:" + field.Name, ex);
            return null;
        }
    }

    private static Func<T, bool> CreateInstanceBoolFn<T>(string methodName) where T : class
    {
        MethodInfo mi = typeof(T).GetMethod(methodName, InstNonPublic, null, Type.EmptyTypes, null);
        if (mi == null || mi.ReturnType != typeof(bool)) return null;
        return Delegate.CreateDelegate(typeof(Func<T, bool>), mi, false) as Func<T, bool>;
    }

    internal static void GetPixelSize(UniversalCameraData cd, Camera fallbackCam, out int width, out int height)
    {
        if (fallbackCam != null)
        {
            width = fallbackCam.pixelWidth;
            height = fallbackCam.pixelHeight;
            return;
        }
        if (cd != null && cd.camera != null)
        {
            width = cd.camera.pixelWidth;
            height = cd.camera.pixelHeight;
            return;
        }
        if (cd == null) { width = 0; height = 0; return; }
        width = PixelWidthRef != null ? PixelWidthRef(cd) : (PixelWidthField != null ? (int)PixelWidthField.GetValue(cd) : 0);
        height = PixelHeightRef != null ? PixelHeightRef(cd) : (PixelHeightField != null ? (int)PixelHeightField.GetValue(cd) : 0);
    }

    internal static void SetUpscaling(UniversalCameraData cd, bool enableStp)
    {
        if (cd == null) return;
        Action<UniversalCameraData> setFilter = enableStp ? SetFilterStpFn : SetFilterLinearFn;
        if (setFilter != null) setFilter(cd);
        else if (UpscalingFilterField != null)
        {
            object filter = enableStp ? BoxedFilterStp : BoxedFilterLinear;
            if (filter != null) UpscalingFilterField.SetValue(cd, filter);
        }

        Action<UniversalCameraData> setScaling = enableStp ? SetScalingUpscalingFn : SetScalingNoneFn;
        if (setScaling != null) setScaling(cd);
        else if (ImageScalingModeField != null)
        {
            object mode = enableStp ? BoxedScalingUpscaling : BoxedScalingNone;
            if (mode != null) ImageScalingModeField.SetValue(cd, mode);
        }
    }

    internal static bool HasTaaHistory(UniversalCameraData cd)
    {
        if (cd == null) return false;
        if (GetTaaHistoryFn != null) return GetTaaHistoryFn(cd) != null;
        return TaaHistoryField != null && TaaHistoryField.GetValue(cd) != null;
    }

    internal static void ClearTemporalHistory(UniversalCameraData cd)
    {
        if (cd == null) return;
        if (SetTaaHistoryFn != null) SetTaaHistoryFn(cd, null);
        else TaaHistoryField?.SetValue(cd, null);
        if (SetStpHistoryFn != null) SetStpHistoryFn(cd, null);
        else StpHistoryField?.SetValue(cd, null);
    }

    internal static void ResetTemporalHistoryTargets(UniversalCameraData cd)
    {
        if (cd == null) return;
        CameraHistoryItem taaItem = GetTaaHistoryFn != null
            ? GetTaaHistoryFn(cd)
            : TaaHistoryField?.GetValue(cd) as CameraHistoryItem;
        if (taaItem != null) taaItem.Reset();
        CameraHistoryItem stpItem = GetStpHistoryFn != null
            ? GetStpHistoryFn(cd)
            : StpHistoryField?.GetValue(cd) as CameraHistoryItem;
        if (stpItem != null) stpItem.Reset();
    }

    internal static bool IsStpEnabled(UniversalCameraData cd) =>
        cd != null && IsStpEnabledFn != null && IsStpEnabledFn(cd);

    internal static bool SupportsMotionVectors(ScriptableRenderer renderer) =>
        renderer != null && SupportsMotionVectorsFn != null && SupportsMotionVectorsFn(renderer);

    internal static void SetActiveColorCamera(UniversalResourceData resources)
    {
        if (resources == null) return;
        if (SetActiveColorCameraFn != null) SetActiveColorCameraFn(resources);
        else if (ActiveColorIdProp != null && BoxedActiveIdCamera != null)
            ActiveColorIdProp.SetValue(resources, BoxedActiveIdCamera);
    }

    internal static void SetActiveDepthCamera(UniversalResourceData resources)
    {
        if (resources == null) return;
        if (SetActiveDepthCameraFn != null) SetActiveDepthCameraFn(resources);
        else if (ActiveDepthIdProp != null && BoxedActiveIdCamera != null)
            ActiveDepthIdProp.SetValue(resources, BoxedActiveIdCamera);
    }

    internal static void ResetCurrentColorHandle()
    {
        if (ResetCurrentColorHandleFn != null) ResetCurrentColorHandleFn();
        else CurrentColorHandleField?.SetValue(null, BoxedZeroInt);
    }

    internal static void SyncCopyDepthPass(UniversalRenderer renderer, int msaaSamples, bool copyToDepth, bool copyResolvedDepth)
    {
        if (renderer == null) return;
        object copyDepthPass = GetCopyDepthPassFn != null
            ? GetCopyDepthPassFn(renderer)
            : CopyDepthPassField?.GetValue(renderer);
        if (copyDepthPass == null) return;

        if (!copyDepthResolved)
        {
            copyDepthResolved = true;
            Type t = copyDepthPass.GetType();
            copyDepthMsaaProp = t.GetProperty("MsaaSamples", InstAny);
            copyDepthToDepthProp = t.GetProperty("CopyToDepth", InstAny);
            copyDepthResolvedField = t.GetField("m_CopyResolvedDepth", InstAny);
            setCopyDepthMsaaFn = CompileObjPropSetter<int>(t, copyDepthMsaaProp);
            setCopyDepthToDepthFn = CompileObjPropSetter<bool>(t, copyDepthToDepthProp);
            setCopyDepthResolvedFn = CompileObjFieldSetter<bool>(t, copyDepthResolvedField);
        }

        if (setCopyDepthMsaaFn != null) setCopyDepthMsaaFn(copyDepthPass, msaaSamples);
        else copyDepthMsaaProp?.SetValue(copyDepthPass, msaaSamples == 1 ? BoxedOneInt : msaaSamples);
        if (setCopyDepthToDepthFn != null) setCopyDepthToDepthFn(copyDepthPass, copyToDepth);
        else copyDepthToDepthProp?.SetValue(copyDepthPass, copyToDepth ? BoxedTrue : BoxedFalse);
        if (setCopyDepthResolvedFn != null) setCopyDepthResolvedFn(copyDepthPass, copyResolvedDepth);
        else copyDepthResolvedField?.SetValue(copyDepthPass, copyResolvedDepth ? BoxedTrue : BoxedFalse);

        object xrCopyDepthPass = GetXrCopyDepthPassFn != null
            ? GetXrCopyDepthPassFn(renderer)
            : XrCopyDepthPassField?.GetValue(renderer);
        if (xrCopyDepthPass != null)
        {
            if (setCopyDepthResolvedFn != null) setCopyDepthResolvedFn(xrCopyDepthPass, copyResolvedDepth);
            else copyDepthResolvedField?.SetValue(xrCopyDepthPass, copyResolvedDepth ? BoxedTrue : BoxedFalse);
        }
    }

    private static Action<object, TVal> CompileObjPropSetter<TVal>(Type targetType, PropertyInfo prop)
    {
        MethodInfo setter = prop != null ? prop.GetSetMethod(true) : null;
        if (setter == null || targetType == null || prop.PropertyType != typeof(TVal) || BindOpenPropSetterMethod == null)
            return null;
        try
        {
            return (Action<object, TVal>)BindOpenPropSetterMethod
                .MakeGenericMethod(targetType, typeof(TVal))
                .Invoke(null, new object[] { setter });
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("DlssUrpAccess.CopyDepthProp:" + prop.Name, ex);
            return null;
        }
    }

    private static Action<object, TVal> BindOpenPropSetter<TTarget, TVal>(MethodInfo setter) where TTarget : class
    {
        var fn = (Action<TTarget, TVal>)Delegate.CreateDelegate(typeof(Action<TTarget, TVal>), setter);
        return (t, v) => fn((TTarget)t, v);
    }

    private static Action<object, TVal> CompileObjFieldSetter<TVal>(Type targetType, FieldInfo field)
    {
        if (field == null || targetType == null || field.FieldType != typeof(TVal)) return null;
        AccessTools.FieldRef<object, TVal> refFn = Reflect.FieldRef<TVal>(targetType, field.Name);
        if (refFn == null) return null;
        return (t, v) => refFn(t) = v;
    }
}

[HarmonyPatch(typeof(UniversalRenderPipeline), "InitializeStackedCameraData")]
internal static class DlssInitializeStackedCameraDataPatch
{
    private static void Postfix(Camera baseCamera, UniversalAdditionalCameraData baseAdditionalCameraData, UniversalCameraData cameraData)
    {
        DlssService svc = DlssService.Live;
        if (svc == null || !svc.ShouldRunSr) return;
        if (!svc.IsPrimaryWorldCamera(baseCamera, cameraData)) return;

        DlssUrpAccess.GetPixelSize(cameraData, baseCamera, out int pixelW, out int pixelH);
        svc.EnsureMsaaDisabledIfActive();
        svc.UpdateResolution(pixelW, pixelH);
        int renderW = svc.RenderWidth;
        int outputW = System.Math.Max(1, pixelW);

        cameraData.renderScale = svc.Mode == DlssMode.Dlaa ? 1f : (float)renderW / outputW;
        DlssUrpAccess.SetUpscaling(cameraData, enableStp: true);
        cameraData.antialiasing = AntialiasingMode.TemporalAntiAliasing;
    }
}

[HarmonyPatch(typeof(UniversalRenderPipeline), "InitializeAdditionalCameraData")]
internal static class DlssInitializeAdditionalCameraDataPatch
{
    private static void Postfix(Camera camera, UniversalAdditionalCameraData additionalCameraData, UniversalCameraData cameraData)
    {
        DlssService svc = DlssService.Live;
        if (svc == null || !svc.ShouldRunSr) return;
        if (camera == null || !svc.IsCockpitOverlayCamera(camera, cameraData)) return;

        // Cockpit overlay camera MUST stay at 100% native resolution with zero jitter
        // so 3D gauges, MFDs, collimated HUD, and canopy remain razor sharp.
        DlssUrpAccess.GetPixelSize(cameraData, camera, out int pixelW, out int pixelH);
        cameraData.renderScale = 1f;
        cameraData.scaledWidth = pixelW;
        cameraData.scaledHeight = pixelH;
        cameraData.cameraTargetDescriptor.width = pixelW;
        cameraData.cameraTargetDescriptor.height = pixelH;
        DlssUrpAccess.SetUpscaling(cameraData, enableStp: false);
        cameraData.antialiasing = AntialiasingMode.None;
        DlssUrpAccess.ClearTemporalHistory(cameraData);
    }
}

[HarmonyPatch(typeof(UniversalRenderPipeline), "InitializeScaledDimensions")]
internal static class DlssInitializeScaledDimensionsPatch
{
    private static void Postfix(Camera camera, UniversalCameraData cameraData)
    {
        DlssService svc = DlssService.Live;
        if (svc == null || !svc.ShouldRunSr || camera == null) return;

        if (svc.IsCockpitOverlayCamera(camera, cameraData))
        {
            cameraData.scaledWidth = camera.pixelWidth;
            cameraData.scaledHeight = camera.pixelHeight;
            return;
        }

        if (!svc.IsPrimaryWorldCamera(camera, cameraData)) return;
        svc.UpdateResolution(camera.pixelWidth, camera.pixelHeight);
        cameraData.scaledWidth = svc.RenderWidth;
        cameraData.scaledHeight = svc.RenderHeight;
    }
}

[HarmonyPatch(typeof(UniversalCameraData), "IsTemporalAAEnabled")]
internal static class DlssIsTemporalAAEnabledPatch
{
    private static bool Prefix(UniversalCameraData __instance, ref bool __result)
    {
        DlssService svc = DlssService.Live;
        if (svc == null || !svc.ShouldRunSr || __instance == null || __instance.camera == null)
            return true;

        // Never enable temporal jitter on the cockpit overlay camera.
        if (__instance.renderType == CameraRenderType.Overlay)
        {
            __result = false;
            return false;
        }

        if (!svc.IsPrimaryWorldCamera(__instance.camera, __instance))
            return true;

        // Stock URP disables TAA/STP whenever cameraStack.Count > 0 (cockpit view!).
        // Allow mainCamera to run jittered DLSS even if postProcessEnabled is false on mainCamera
        // (DlssWorldPass handles SR when RenderSTP won't run), while cockpitCamRender stays native & unjittered.
        __result = __instance.cameraTargetDescriptor.msaaSamples == 1 &&
                   DlssUrpAccess.HasTaaHistory(__instance) &&
                   DlssUrpAccess.SupportsMotionVectors(__instance.renderer);
        return false;
    }
}

[HarmonyPatch]
internal static class DlssCalculateJitterPatch
{
    private static MethodBase TargetMethod() =>
        AccessTools.Method(DlssUrpAccess.UrpAsm.GetType("UnityEngine.Rendering.Universal.StpUtils"), "CalculateJitter");

    private static bool Prefix(int frameIndex, out Vector2 jitter, out bool allowScaling)
    {
        DlssService svc = DlssService.Live;
        if (svc == null || !svc.ShouldRunSr)
        {
            jitter = default;
            allowScaling = false;
            return true;
        }

        DlssMath.ComputeHaltonJitter(frameIndex, svc.RenderWidth, svc.OutputWidth, out float jx, out float jy);
        svc.RecordJitter(jx, jy);
        jitter = new Vector2(jx, jy);
        allowScaling = false;
        return false;
    }
}

[HarmonyPatch]
internal static class DlssRenderStpPatch
{
    private static MethodBase TargetMethod() =>
        AccessTools.Method(DlssUrpAccess.UrpAsm.GetType("UnityEngine.Rendering.Universal.PostProcessPassRenderGraph"), "RenderSTP");

    private static readonly MaterialPropertyBlock PrepareMpb = new MaterialPropertyBlock();
    private static readonly MaterialPropertyBlock NrPrepareMpb = new MaterialPropertyBlock();
    private static readonly MaterialPropertyBlock DebugMpb = new MaterialPropertyBlock();
    private static readonly MaterialPropertyBlock FlipMpb = new MaterialPropertyBlock();

    private static bool Prefix(
        RenderGraph renderGraph,
        UniversalResourceData resourceData,
        UniversalCameraData cameraData,
        ref TextureHandle source,
        out TextureHandle destination)
    {
        destination = TextureHandle.nullHandle;
        DlssService svc = DlssService.Live;
        if (svc == null || !svc.ShouldRunSr || cameraData == null || !svc.IsPrimaryWorldCamera(cameraData.camera, cameraData))
            return true;

        if (!source.IsValid() || !resourceData.cameraDepthTexture.IsValid() || !resourceData.motionVectorColor.IsValid())
            return true;

        TextureDesc srcDesc = source.GetDescriptor(renderGraph);
        int renderW = srcDesc.width;
        int renderH = srcDesc.height;
        DlssUrpAccess.GetPixelSize(cameraData, cameraData.camera, out int outputW, out int outputH);
        svc.NoteWorldPass(renderW, renderH, "RenderSTP");

        if (!svc.RecordWorldPipeline(
                renderGraph,
                cameraData,
                source,
                resourceData.cameraDepthTexture,
                resourceData.motionVectorColor,
                renderW,
                renderH,
                outputW,
                outputH,
                PrepareMpb,
                NrPrepareMpb,
                DebugMpb,
                out TextureHandle upscaled))
            return true;

        if (cameraData.resolveFinalTarget)
        {
            TextureDesc stpDesc = srcDesc;
            stpDesc.width = outputW;
            stpDesc.height = outputH;
            stpDesc.clearBuffer = false;
            stpDesc.filterMode = FilterMode.Bilinear;
            stpDesc.name = "_BoscaliDlssStpOut";
            TextureHandle stpOut = renderGraph.CreateTexture(in stpDesc);
            float sharpen = svc.DebugOverlay == DlssDebugOverlay.Off ? svc.Sharpness : 0f;
            DlssPassHelpers.BlitFromTopLeft(renderGraph, svc, FlipMpb, upscaled, stpOut, "Boscali DLSS STP Flip", sharpen);
            destination = stpOut;
        }
        else
        {
            destination = upscaled;
        }
        cameraData.cameraTargetDescriptor.width = outputW;
        cameraData.cameraTargetDescriptor.height = outputH;
        DlssPassHelpers.UpdateUrpScreenSize(renderGraph, outputW, outputH);
        return false;
    }
}

[HarmonyPatch(typeof(UniversalRenderer), "CreateIntermediateCameraColorAttachment")]
internal static class DlssMainTransientColorPatch
{
    private static readonly FieldInfo FrameDataProp = typeof(ScriptableRenderer).GetField("m_FrameData", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly PropertyInfo FrameDataAccessor = typeof(ScriptableRenderer).GetProperty("frameData", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly Func<ScriptableRenderer, ContextContainer> FrameDataGetterFn =
        Reflect.OpenDelegate<Func<ScriptableRenderer, ContextContainer>>(FrameDataAccessor != null ? FrameDataAccessor.GetGetMethod(true) : null);
    private static readonly AccessTools.FieldRef<ScriptableRenderer, ContextContainer> FrameDataRef =
        FrameDataGetterFn == null && FrameDataProp != null && FrameDataProp.FieldType == typeof(ContextContainer)
            ? Reflect.FieldRef<ScriptableRenderer, ContextContainer>(FrameDataProp)
            : null;

    private static bool Prefix(
        UniversalRenderer __instance,
        RenderGraph renderGraph,
        UniversalCameraData cameraData,
        in TextureDesc cameraDescriptor,
        bool clearColor,
        Color clearBackgroundColor)
    {
        DlssService svc = DlssService.Live;
        if (svc == null || !svc.ShouldRunSr || cameraData == null || cameraData.resolveFinalTarget ||
            cameraData.renderType != CameraRenderType.Base || !svc.IsPrimaryWorldCamera(cameraData.camera, cameraData))
            return true;

        ContextContainer frameData = GetFrameData(__instance);
        if (frameData == null) return true;
        UniversalResourceData resources = frameData.Get<UniversalResourceData>();

        TextureDesc desc = cameraDescriptor;
        desc.useMipMap = false;
        desc.autoGenerateMips = false;
        desc.filterMode = FilterMode.Bilinear;
        desc.wrapMode = TextureWrapMode.Clamp;
        desc.clearBuffer = clearColor;
        desc.clearColor = clearBackgroundColor;
        desc.discardBuffer = true;
        desc.name = "_BoscaliDlssMainColor";
        resources.cameraColor = renderGraph.CreateTexture(in desc);
        // External view (resolveFinalTarget=true) leaves m_CurrentColorHandle == -1;
        // reset to 0 so the stacked cockpit overlay camera sees a valid handle.
        DlssUrpAccess.ResetCurrentColorHandle();
        DlssUrpAccess.SetActiveColorCamera(resources);
        return false;
    }

    internal static ContextContainer GetFrameData(ScriptableRenderer renderer)
    {
        if (renderer == null) return null;
        if (FrameDataGetterFn != null) return FrameDataGetterFn(renderer);
        if (FrameDataRef != null) return FrameDataRef(renderer);
        if (FrameDataAccessor != null)
            return FrameDataAccessor.GetValue(renderer) as ContextContainer;
        return FrameDataProp != null ? FrameDataProp.GetValue(renderer) as ContextContainer : null;
    }
}

[HarmonyPatch(typeof(UniversalRenderer), "CreateIntermediateCameraDepthAttachment")]
internal static class DlssMainTransientDepthPatch
{
    private static readonly FieldInfo DepthFormatField = typeof(UniversalRenderer).GetField("m_CameraDepthAttachmentFormat", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly PropertyInfo DepthFormatProp = typeof(UniversalRenderer).GetProperty("cameraDepthAttachmentFormat", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly Func<UniversalRenderer, UnityEngine.Experimental.Rendering.GraphicsFormat> DepthFormatGetterFn =
        Reflect.OpenDelegate<Func<UniversalRenderer, UnityEngine.Experimental.Rendering.GraphicsFormat>>(DepthFormatProp != null ? DepthFormatProp.GetGetMethod(true) : null);
    private static readonly AccessTools.FieldRef<UniversalRenderer, UnityEngine.Experimental.Rendering.GraphicsFormat> DepthFormatRef =
        DepthFormatGetterFn == null && DepthFormatField != null && DepthFormatField.FieldType == typeof(UnityEngine.Experimental.Rendering.GraphicsFormat)
            ? Reflect.FieldRef<UniversalRenderer, UnityEngine.Experimental.Rendering.GraphicsFormat>(DepthFormatField)
            : null;

    private static bool Prefix(
        UniversalRenderer __instance,
        RenderGraph renderGraph,
        UniversalCameraData cameraData,
        in TextureDesc cameraDescriptor,
        bool clearDepth,
        Color clearBackgroundDepth,
        bool depthTextureIsDepthFormat)
    {
        DlssService svc = DlssService.Live;
        if (svc == null || !svc.ShouldRunSr || cameraData == null || cameraData.resolveFinalTarget ||
            cameraData.renderType != CameraRenderType.Base || !svc.IsPrimaryWorldCamera(cameraData.camera, cameraData))
            return true;

        ContextContainer frameData = DlssMainTransientColorPatch.GetFrameData(__instance);
        if (frameData == null) return true;
        UniversalResourceData resources = frameData.Get<UniversalResourceData>();

        TextureDesc desc = cameraDescriptor;
        desc.useMipMap = false;
        desc.autoGenerateMips = false;
        desc.msaaSamples = MSAASamples.None;
        desc.bindTextureMS = false;
        if (DepthFormatGetterFn != null)
            desc.format = DepthFormatGetterFn(__instance);
        else if (DepthFormatRef != null)
            desc.format = DepthFormatRef(__instance);
        else if (DepthFormatProp != null)
            desc.format = (UnityEngine.Experimental.Rendering.GraphicsFormat)DepthFormatProp.GetValue(__instance);
        else if (DepthFormatField != null)
            desc.format = (UnityEngine.Experimental.Rendering.GraphicsFormat)DepthFormatField.GetValue(__instance);
        desc.filterMode = FilterMode.Point;
        desc.wrapMode = TextureWrapMode.Clamp;
        desc.clearBuffer = clearDepth;
        desc.clearColor = clearBackgroundDepth;
        desc.discardBuffer = true;
        desc.name = "_BoscaliDlssMainDepth";

        resources.cameraDepth = renderGraph.CreateTexture(in desc);
        DlssUrpAccess.SetActiveDepthCamera(resources);
        DlssUrpAccess.SyncCopyDepthPass(__instance, 1, depthTextureIsDepthFormat, copyResolvedDepth: true);
        return false;
    }
}

[HarmonyPatch(typeof(FloatingOrigin), "ShiftRoots")]
internal static class DlssFloatingOriginResetPatch
{
    private static void Postfix()
    {
        DlssService.Live?.NotifyOriginShift();
    }
}

[HarmonyPatch(typeof(GraphicsHelper), "SetAntiAliasing")]
internal static class DlssAntiAliasingGuardPatch
{
    private static void Postfix(int dropdownIndex)
    {
        DlssService.Live?.OnGameAntiAliasingChanged(dropdownIndex);
    }
}

[HarmonyPatch(typeof(UniversalRenderPipeline), "UpdateTemporalAATargets")]
internal static class DlssUpdateTemporalAATargetsPatch
{
    private static bool Prefix(UniversalCameraData cameraData)
    {
        DlssService svc = DlssService.Live;
        if (svc == null || !svc.ShouldRunSr || cameraData == null) return true;
        if (!svc.IsPrimaryWorldCamera(cameraData.camera, cameraData)) return true;

        DlssUrpAccess.ResetTemporalHistoryTargets(cameraData);
        return false;
    }
}
