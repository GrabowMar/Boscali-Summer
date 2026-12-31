// Adapted in part from amerkoleci/Vortice.Windows (MIT License) for DXGI COM vtable signatures.
using System;
using System.Runtime.InteropServices;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Diagnostics;

/// <summary>
/// Queries active GPU local video memory usage and OS budget via <c>IDXGIAdapter3::QueryVideoMemoryInfo</c>.
/// Falls back cleanly (returns false, zero spam) on non-Windows, headless, or unsupported runtimes.
/// </summary>
internal static unsafe class GpuVramProbe
{
    private const uint DxgiMemorySegmentGroupLocal = 0;
    private const uint DxgiAdapterFlagSoftware = 2;

    private static readonly Guid IidDxgiFactory1 = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
    private static readonly Guid IidDxgiAdapter3 = new Guid("645967a4-1392-4310-a798-8053ce3e93fd");

    [StructLayout(LayoutKind.Sequential)]
    private struct DxgiAdapterDesc1
    {
        public fixed ushort Description[128];
        public uint VendorId;
        public uint DeviceId;
        public uint SubSysId;
        public uint Revision;
        public UIntPtr DedicatedVideoMemory;
        public UIntPtr DedicatedSystemMemory;
        public UIntPtr SharedSystemMemory;
        public long AdapterLuid;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DxgiQueryVideoMemoryInfo
    {
        public ulong Budget;
        public ulong CurrentUsage;
        public ulong AvailableForReservation;
        public ulong CurrentReservation;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int EnumAdapters1Fn(IntPtr self, uint index, out IntPtr adapter);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetDesc1Fn(IntPtr self, out DxgiAdapterDesc1 desc);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int QueryVideoMemoryInfoFn(IntPtr self, uint nodeIndex, uint segmentGroup, out DxgiQueryVideoMemoryInfo info);

    [DllImport("dxgi.dll", CallingConvention = CallingConvention.StdCall)]
    private static extern int CreateDXGIFactory1(ref Guid riid, out IntPtr factory);

    private static bool unavailable;

    internal static bool TryQuery(out ulong usedBytes, out ulong budgetBytes)
    {
        usedBytes = 0UL;
        budgetBytes = 0UL;
        if (unavailable || Application.isBatchMode || IntPtr.Size != 8) return false;
        if (Application.platform != RuntimePlatform.WindowsPlayer &&
            Application.platform != RuntimePlatform.WindowsEditor)
        {
            unavailable = true;
            return false;
        }

        IntPtr factory = IntPtr.Zero;
        IntPtr chosenAdapter = IntPtr.Zero;
        IntPtr adapter3 = IntPtr.Zero;
        try
        {
            Guid factoryIid = IidDxgiFactory1;
            if (CreateDXGIFactory1(ref factoryIid, out factory) < 0 || factory == IntPtr.Zero)
                return false;

            IntPtr* factoryVtbl = *(IntPtr**)factory;
            var enumAdapters1 = Marshal.GetDelegateForFunctionPointer<EnumAdapters1Fn>(factoryVtbl[12]);

            uint targetVendor = unchecked((uint)SystemInfo.graphicsDeviceVendorID);
            uint targetDevice = unchecked((uint)SystemInfo.graphicsDeviceID);
            bool hasTargetIds = targetVendor != 0U && targetDevice != 0U;
            ulong bestDedicated = 0UL;
            bool exactMatch = false;

            for (uint i = 0; ; i++)
            {
                if (enumAdapters1(factory, i, out IntPtr candidate) < 0 || candidate == IntPtr.Zero)
                    break;

                bool keep = false;
                try
                {
                    IntPtr* adapterVtbl = *(IntPtr**)candidate;
                    var getDesc1 = Marshal.GetDelegateForFunctionPointer<GetDesc1Fn>(adapterVtbl[10]);
                    if (getDesc1(candidate, out DxgiAdapterDesc1 desc) < 0) continue;
                    if ((desc.Flags & DxgiAdapterFlagSoftware) != 0U) continue;

                    ulong dedicated = desc.DedicatedVideoMemory.ToUInt64();
                    bool matches = hasTargetIds && desc.VendorId == targetVendor && desc.DeviceId == targetDevice;
                    if ((matches && (!exactMatch || dedicated > bestDedicated)) ||
                        (!exactMatch && chosenAdapter == IntPtr.Zero) ||
                        (!exactMatch && !hasTargetIds && dedicated > bestDedicated))
                    {
                        if (chosenAdapter != IntPtr.Zero) Marshal.Release(chosenAdapter);
                        chosenAdapter = candidate;
                        bestDedicated = dedicated;
                        exactMatch = matches;
                        keep = true;
                    }
                }
                finally
                {
                    if (!keep) Marshal.Release(candidate);
                }
            }

            if (chosenAdapter == IntPtr.Zero) return false;
            Guid adapter3Iid = IidDxgiAdapter3;
            if (Marshal.QueryInterface(chosenAdapter, ref adapter3Iid, out adapter3) < 0 || adapter3 == IntPtr.Zero)
                return false;

            IntPtr* a3Vtbl = *(IntPtr**)adapter3;
            var queryInfo = Marshal.GetDelegateForFunctionPointer<QueryVideoMemoryInfoFn>(a3Vtbl[14]);
            if (queryInfo(adapter3, 0U, DxgiMemorySegmentGroupLocal, out DxgiQueryVideoMemoryInfo info) < 0 || info.Budget == 0UL)
                return false;

            usedBytes = info.CurrentUsage;
            budgetBytes = info.Budget;
            return true;
        }
        catch (DllNotFoundException)
        {
            unavailable = true;
            return false;
        }
        catch (EntryPointNotFoundException)
        {
            unavailable = true;
            return false;
        }
        catch (PlatformNotSupportedException)
        {
            unavailable = true;
            return false;
        }
        catch (Exception ex)
        {
            unavailable = true;
            ModLog.WarnOnce("GpuVramProbe.TryQuery", ex);
            return false;
        }
        finally
        {
            if (adapter3 != IntPtr.Zero) Marshal.Release(adapter3);
            if (chosenAdapter != IntPtr.Zero) Marshal.Release(chosenAdapter);
            if (factory != IntPtr.Zero) Marshal.Release(factory);
        }
    }
}

/// <summary>
/// Samples <see cref="FrameTimingManager"/>, <see cref="GpuVramProbe"/>, and rolling 1% low FPS for the Performance panel.
/// </summary>
internal sealed class PerfTelemetrySampler
{
    private readonly FrameTiming[] timings = new FrameTiming[16];
    private readonly FrameTimeRing ring = new FrameTimeRing(FrameTimeRing.DefaultCapacity);
    private ulong lastTimestamp;

    public void Sample(out PerfTelemetrySnapshot snapshot)
    {
        double cpuMs = double.NaN;
        double gpuMs = double.NaN;
        bool pushedTiming = false;

        if (FrameTimingManager.IsFeatureEnabled())
        {
            FrameTimingManager.CaptureFrameTimings();
            uint count = FrameTimingManager.GetLatestTimings((uint)timings.Length, timings);
            if (count > 0U)
            {
                cpuMs = timings[0].cpuFrameTime;
                gpuMs = timings[0].gpuFrameTime;
                for (int i = (int)count - 1; i >= 0; i--)
                {
                    ulong ts = timings[i].frameStartTimestamp;
                    if (ts != 0UL && ts <= lastTimestamp) continue;
                    ring.Push(timings[i].cpuFrameTime);
                    if (ts != 0UL) lastTimestamp = ts;
                    pushedTiming = true;
                }
            }
        }

        if (!pushedTiming && Time.unscaledDeltaTime > 0f)
        {
            double dtMs = Time.unscaledDeltaTime * 1000.0;
            if (double.IsNaN(cpuMs) || cpuMs <= 0.0) cpuMs = dtMs;
            ring.Push(dtMs);
        }

        GpuVramProbe.TryQuery(out ulong used, out ulong budget);
        snapshot = new PerfTelemetrySnapshot(cpuMs, gpuMs, used, budget, ring.OnePercentLowFps());
    }

    public void Reset()
    {
        ring.Reset();
        lastTimestamp = 0UL;
    }
}
