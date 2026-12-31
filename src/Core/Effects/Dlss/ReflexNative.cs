// Zero-DLL NVIDIA Reflex low-latency integration loaded dynamically from System32\nvapi64.dll.
// Does not bundle nvapi64.dll or proprietary headers and never touches the DLSS native loader.

using System;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace BoscaliSummer.Core.Effects.Dlss;

internal static unsafe class ReflexNative
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr QueryInterfaceFn(uint id);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvApiSimpleFn();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int SetSleepModeFn(IntPtr device, ref NvSetSleepModeParamsV1 parameters);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int SleepFn(IntPtr device);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int D3D12GetDeviceFn(IntPtr resource, ref Guid riid, out IntPtr device);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void D3D11GetDeviceFn(IntPtr child, out IntPtr device);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryExW(string lpLibFileName, IntPtr hFile, uint dwFlags);

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr GetProcAddress(IntPtr hModule, string lpProcName);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FreeLibrary(IntPtr hModule);

    private static readonly ReflexAvailabilityLatch Latch = new ReflexAvailabilityLatch();

    private static IntPtr nvapiModule;
    private static IntPtr d3dDevice;
    private static NvApiSimpleFn nvApiUnload;
    private static SetSleepModeFn setSleepMode;
    private static SleepFn sleep;
    private static bool nvApiInitialized;

    private static bool hasAppliedMode;
    private static ReflexMode lastAppliedMode = ReflexMode.Off;
    private static uint lastAppliedIntervalUs;
    private static ReflexMode lastRequestedMode = ReflexMode.Off;
    private static ReflexMode lastEffectiveMode = ReflexMode.Off;
    private static int lastSleepFrame = -1;

    private static bool IsPlatformEligible
    {
        get
        {
            if (Application.isBatchMode || IntPtr.Size != 8) return false;
            if (Application.platform != RuntimePlatform.WindowsPlayer &&
                Application.platform != RuntimePlatform.WindowsEditor)
                return false;
            if (unchecked((uint)SystemInfo.graphicsDeviceVendorID) != NvApiIds.NvidiaVendorId)
                return false;
            GraphicsDeviceType api = SystemInfo.graphicsDeviceType;
            return api == GraphicsDeviceType.Direct3D12 || api == GraphicsDeviceType.Direct3D11;
        }
    }

    internal static bool IsAvailable => IsPlatformEligible && !Latch.IsPermanentlyUnavailable;

    internal static bool IsActive =>
        IsPlatformEligible && ReflexPolicy.ShouldSleep(Latch.State, lastEffectiveMode);

    internal static ReflexRuntimeState State =>
        IsPlatformEligible ? Latch.State : ReflexRuntimeState.PermanentlyUnavailable;

    internal static string DiagnosticState =>
        IsPlatformEligible
            ? ReflexPolicy.FormatTelemetryLabel(Latch.State, lastRequestedMode, lastEffectiveMode)
            : "unavailable";

    /// <summary>
    /// Applies the effective Reflex mode (calling <c>NvAPI_D3D_SetSleepMode</c> only on changes)
    /// and invokes <c>NvAPI_D3D_Sleep</c> at most once per frame while active.
    /// Never initializes the DLSS/NGX runtime.
    /// </summary>
    internal static void ApplyAndSleep(ReflexMode requested, bool frameGenActive, uint minimumIntervalUs = 0u)
    {
        lastRequestedMode = requested;
        ReflexMode effective = ReflexPolicy.ResolveEffectiveMode(requested, frameGenActive);
        lastEffectiveMode = effective;

        if (!IsPlatformEligible || Latch.IsPermanentlyUnavailable)
            return;

        if (effective == ReflexMode.Off)
        {
            if (!nvApiInitialized)
                return;
            if (ReflexPolicy.ShouldApplyMode(hasAppliedMode, lastAppliedMode, lastAppliedIntervalUs, ReflexMode.Off, 0u))
                ApplyMode(ReflexMode.Off, 0u);
            return;
        }

        if (!nvApiInitialized && !EnsureInitialized())
            return;

        if (ReflexPolicy.ShouldApplyMode(hasAppliedMode, lastAppliedMode, lastAppliedIntervalUs, effective, minimumIntervalUs))
        {
            if (!ApplyMode(effective, minimumIntervalUs))
                return;
        }

        SleepIfActive();
    }

    internal static void Shutdown()
    {
        ReleaseResources(resetMode: true);
        hasAppliedMode = false;
        lastAppliedMode = ReflexMode.Off;
        lastAppliedIntervalUs = 0u;
        lastEffectiveMode = ReflexMode.Off;
        lastSleepFrame = -1;
        Latch.ResetIfRecoverable();
    }

    private static bool EnsureInitialized()
    {
        if (nvApiInitialized) return true;
        if (!Latch.CanAttemptInit) return false;

        try
        {
            GraphicsDeviceType api = SystemInfo.graphicsDeviceType;
            nvapiModule = LoadLibraryExW("nvapi64.dll", IntPtr.Zero, NvApiIds.LoadLibrarySearchSystem32);
            if (nvapiModule == IntPtr.Zero)
                return FailUnavailable($"system nvapi64.dll load failed (Win32 {Marshal.GetLastWin32Error()})");

            IntPtr queryPtr = GetProcAddress(nvapiModule, "nvapi_QueryInterface");
            if (queryPtr == IntPtr.Zero)
                return FailUnavailable("nvapi_QueryInterface export missing");

            var query = Marshal.GetDelegateForFunctionPointer<QueryInterfaceFn>(queryPtr);
            IntPtr initPtr = query(NvApiIds.Initialize);
            IntPtr unloadPtr = query(NvApiIds.Unload);
            IntPtr setModePtr = query(NvApiIds.D3DSetSleepMode);
            IntPtr sleepPtr = query(NvApiIds.D3DSleep);
            if (initPtr == IntPtr.Zero || setModePtr == IntPtr.Zero || sleepPtr == IntPtr.Zero)
                return FailUnavailable("required NVAPI Reflex entry point unavailable");

            var nvApiInit = Marshal.GetDelegateForFunctionPointer<NvApiSimpleFn>(initPtr);
            if (unloadPtr != IntPtr.Zero)
                nvApiUnload = Marshal.GetDelegateForFunctionPointer<NvApiSimpleFn>(unloadPtr);
            setSleepMode = Marshal.GetDelegateForFunctionPointer<SetSleepModeFn>(setModePtr);
            sleep = Marshal.GetDelegateForFunctionPointer<SleepFn>(sleepPtr);

            int initStatus = nvApiInit();
            if (initStatus != NvApiIds.StatusOk)
                return FailUnavailable($"NvAPI_Initialize returned {initStatus}");
            nvApiInitialized = true;

            Texture2D probe = null;
            try
            {
                probe = new Texture2D(1, 1, TextureFormat.RGBA32, false)
                {
                    hideFlags = HideFlags.HideAndDontSave,
                };
                probe.Apply(updateMipmaps: false, makeNoLongerReadable: true);
                IntPtr nativeTex = probe.GetNativeTexturePtr();
                if (nativeTex == IntPtr.Zero)
                    return FailUnavailable("probe texture returned null native pointer");

                IntPtr device = ExtractD3DDevice(nativeTex, api);
                if (device == IntPtr.Zero)
                    return FailUnavailable($"failed to query {api} device from probe texture");
                d3dDevice = device;
            }
            finally
            {
                if (probe != null)
                    UnityEngine.Object.Destroy(probe);
            }

            Latch.MarkInactive();
            Plugin.Logger?.LogInfo($"[Reflex] Initialized via system nvapi64.dll ({api}).");
            return true;
        }
        catch (Exception ex)
        {
            return FailUnavailable($"{ex.GetType().Name}: {ex.Message}");
        }
    }

    private static IntPtr ExtractD3DDevice(IntPtr nativeTex, GraphicsDeviceType api)
    {
        IntPtr* vtbl = *(IntPtr**)nativeTex;
        if (vtbl == null) return IntPtr.Zero;

        if (api == GraphicsDeviceType.Direct3D12)
        {
            IntPtr fnPtr = vtbl[NvApiIds.D3D12DeviceChildGetDeviceVtblIndex];
            if (fnPtr == IntPtr.Zero) return IntPtr.Zero;
            var getDevice = Marshal.GetDelegateForFunctionPointer<D3D12GetDeviceFn>(fnPtr);
            Guid iid = NvApiIds.IidId3D12Device;
            int hr = getDevice(nativeTex, ref iid, out IntPtr dev);
            if (hr < 0 || dev == IntPtr.Zero)
            {
                if (dev != IntPtr.Zero) Marshal.Release(dev);
                return IntPtr.Zero;
            }
            return dev;
        }

        if (api == GraphicsDeviceType.Direct3D11)
        {
            IntPtr fnPtr = vtbl[NvApiIds.D3D11DeviceChildGetDeviceVtblIndex];
            if (fnPtr == IntPtr.Zero) return IntPtr.Zero;
            var getDevice = Marshal.GetDelegateForFunctionPointer<D3D11GetDeviceFn>(fnPtr);
            getDevice(nativeTex, out IntPtr dev);
            return dev;
        }

        return IntPtr.Zero;
    }

    private static bool ApplyMode(ReflexMode mode, uint minimumIntervalUs)
    {
        try
        {
            NvSetSleepModeParamsV1 p = ReflexPolicy.BuildSleepModeParams(mode, minimumIntervalUs);
            int status = setSleepMode(d3dDevice, ref p);
            if (status != NvApiIds.StatusOk)
                return FailUnavailable($"NvAPI_D3D_SetSleepMode({mode}) returned {status}");

            hasAppliedMode = true;
            lastAppliedMode = mode;
            lastAppliedIntervalUs = mode != ReflexMode.Off ? minimumIntervalUs : 0u;
            if (mode == ReflexMode.Off)
                Latch.MarkInactive();
            else
                Latch.MarkActive();
            return true;
        }
        catch (Exception ex)
        {
            return FailUnavailable($"SetSleepMode {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static void SleepIfActive()
    {
        if (!ReflexPolicy.ShouldSleep(Latch.State, lastEffectiveMode))
            return;

        int frame = Time.frameCount;
        if (frame == lastSleepFrame)
            return;
        lastSleepFrame = frame;

        try
        {
            int status = sleep(d3dDevice);
            if (status != NvApiIds.StatusOk)
                FailUnavailable($"NvAPI_D3D_Sleep returned {status}");
        }
        catch (Exception ex)
        {
            FailUnavailable($"Sleep {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static bool FailUnavailable(string reason)
    {
        Latch.LatchUnavailable();
        if (Latch.TryConsumeFailureLog())
            Plugin.Logger?.LogInfo($"[Reflex] Unavailable ({reason}); disabled for this session.");
        ReleaseResources(resetMode: false);
        hasAppliedMode = false;
        lastAppliedMode = ReflexMode.Off;
        lastAppliedIntervalUs = 0u;
        lastEffectiveMode = ReflexMode.Off;
        return false;
    }

    private static void ReleaseResources(bool resetMode)
    {
        if (resetMode && hasAppliedMode && lastAppliedMode != ReflexMode.Off &&
            d3dDevice != IntPtr.Zero && setSleepMode != null)
        {
            try
            {
                NvSetSleepModeParamsV1 off = ReflexPolicy.BuildSleepModeParams(ReflexMode.Off);
                setSleepMode(d3dDevice, ref off);
            }
            catch (Exception ex)
            {
                ModLog.WarnOnce("ReflexNative.ShutdownSetMode", ex);
            }
        }

        NvApiSimpleFn unload = nvApiUnload;
        bool wasInitialized = nvApiInitialized;
        IntPtr module = nvapiModule;
        IntPtr device = d3dDevice;

        setSleepMode = null;
        sleep = null;
        nvApiUnload = null;
        nvApiInitialized = false;
        nvapiModule = IntPtr.Zero;
        d3dDevice = IntPtr.Zero;

        if (device != IntPtr.Zero)
        {
            try { Marshal.Release(device); }
            catch (Exception ex) { ModLog.WarnOnce("ReflexNative.ReleaseDevice", ex); }
        }

        if (wasInitialized && unload != null)
        {
            try { unload(); }
            catch (Exception ex) { ModLog.WarnOnce("ReflexNative.Unload", ex); }
        }

        if (module != IntPtr.Zero)
        {
            try { FreeLibrary(module); }
            catch (Exception ex) { ModLog.WarnOnce("ReflexNative.FreeLibrary", ex); }
        }
    }
}
