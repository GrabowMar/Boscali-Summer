// Adapted from KuanMi/UnityDLSSNR (MIT License, Copyright (c) 2026 KuanMi)
// https://github.com/Kuan-Mi/UnityDLSSNR
// Minimal, zero-allocation steady-state P/Invoke and command-stream bridge to UnityRHI.dll.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace BoscaliSummer.Core.Effects.Dlss;

internal static unsafe class UnityRhiBridge
{
    private const string PluginName = "UnityRHI";

    private static IntPtr renderEventFunc;
    private static GraphicsBuffer flushMarkerSrc;
    private static GraphicsBuffer flushMarkerDst;
    private static readonly float[] FlushMarkerData = new float[1];

    internal static IntPtr RenderEventFunc
    {
        get
        {
            if (renderEventFunc == IntPtr.Zero)
                renderEventFunc = UnityRhiGetRenderEventAndDataFunc();
            return renderEventFunc;
        }
    }

    internal static void ResetCachedPointers()
    {
        renderEventFunc = IntPtr.Zero;
        if (flushMarkerSrc != null) { flushMarkerSrc.Release(); flushMarkerSrc = null; }
        if (flushMarkerDst != null) { flushMarkerDst.Release(); flushMarkerDst = null; }
    }

    internal static bool WaitForGpuIdle(uint timeoutMs = 5000)
    {
        if (!DlssNativeLoader.IsReady || UnityRhiIsD3D12Active() == 0)
            return true;

        var cmd = new CommandBuffer { name = "BoscaliDlss.WaitForGpuIdle" };
        try
        {
            ulong syncPoint = UnityRhiCreateSyncPoint();
            if (flushMarkerSrc == null || !flushMarkerSrc.IsValid())
            {
                flushMarkerSrc = new GraphicsBuffer(
                    GraphicsBuffer.Target.Structured | GraphicsBuffer.Target.CopySource, 1, sizeof(float));
                flushMarkerDst = new GraphicsBuffer(
                    GraphicsBuffer.Target.Structured | GraphicsBuffer.Target.CopyDestination, 1, sizeof(float));
            }
            cmd.CopyBuffer(flushMarkerSrc, flushMarkerDst);
            cmd.IssuePluginEventAndData(RenderEventFunc,
                DlssMath.EventFlushAndSignalSyncPoint, unchecked((IntPtr)(long)syncPoint));
            Graphics.ExecuteCommandBuffer(cmd);

            if (flushMarkerDst != null && flushMarkerDst.IsValid())
                flushMarkerDst.GetData(FlushMarkerData);

            int deadline = Environment.TickCount + (int)timeoutMs;
            while (true)
            {
                if (UnityRhiWaitSyncPoint(syncPoint, 10) != 0)
                    return true;
                if (Environment.TickCount - deadline >= 0)
                    return false;
                GL.Flush();
            }
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("UnityRhiBridge.WaitIdle", ex);
            return false;
        }
        finally
        {
            cmd.Release();
        }
    }

    internal static void SubmitFrameGenerationInputs(CommandBuffer cmd, in RhiFrameGenerationInputs inputs)
    {
        if (cmd == null) return;
        IntPtr token = UnityRhiCreateFrameGenerationSubmission(in inputs);
        if (token == IntPtr.Zero) return;
        try
        {
            cmd.IssuePluginEventAndData(RenderEventFunc, DlssMath.EventPrepareFrameGenerationInputs, token);
            cmd.IssuePluginEventAndData(RenderEventFunc, DlssMath.EventSubmitFrameGenerationInputs, token);
        }
        catch
        {
            UnityRhiDestroyFrameGenerationSubmission(token);
            throw;
        }
    }

    [DllImport(PluginName)] internal static extern IntPtr UnityRhiGetRenderEventAndDataFunc();
    [DllImport(PluginName)] internal static extern int UnityRhiGetApiVersion();
    [DllImport(PluginName)] internal static extern int UnityRhiIsD3D12Active();
    [DllImport(PluginName)] internal static extern int UnityRhiGetNgxInitResult();
    [DllImport(PluginName)] internal static extern int UnityRhiGetNgxDlssAvailable();
    [DllImport(PluginName)] internal static extern int UnityRhiGetNgxDlssInitResult();
    [DllImport(PluginName)] internal static extern int UnityRhiGetDlssLastCreateResult();
    [DllImport(PluginName)] internal static extern int UnityRhiGetDlssLastEvaluateResult();
    [DllImport(PluginName)] internal static extern int UnityRhiCreateDlssInstance();
    [DllImport(PluginName)] internal static extern void UnityRhiDestroyDlssInstance(int instanceId);
    [DllImport(PluginName)] internal static extern int UnityRhiQueryDlssOptimalSettings(
        uint outputWidth, uint outputHeight, byte upscalerMode,
        out uint renderWidth, out uint renderHeight);

    [DllImport(PluginName)] internal static extern int UnityRhiGetDlssNrAvailable();
    [DllImport(PluginName)] internal static extern int UnityRhiGetDlssNrInitResult();
    [DllImport(PluginName)] internal static extern int UnityRhiGetDlssNrLastCreateResult();
    [DllImport(PluginName)] internal static extern int UnityRhiGetDlssNrLastEvaluateResult();
    [DllImport(PluginName)] internal static extern int UnityRhiCreateDlssNrInstance();
    [DllImport(PluginName)] internal static extern void UnityRhiDestroyDlssNrInstance(int instanceId);

    [DllImport(PluginName)] internal static extern int UnityRhiGetNgxFrameGenerationAvailable();
    [DllImport(PluginName)] internal static extern int UnityRhiGetNgxFrameGenerationInitResult();
    [DllImport(PluginName)] internal static extern void UnityRhiSetFrameGenerationEnabled(int enabled);
    [DllImport(PluginName)] internal static extern IntPtr UnityRhiCreateFrameGenerationSubmission(in RhiFrameGenerationInputs inputs);
    [DllImport(PluginName)] internal static extern void UnityRhiDestroyFrameGenerationSubmission(IntPtr token);
    [DllImport(PluginName)] internal static extern ulong UnityRhiGetDisplayedPresentCount();

    [DllImport(PluginName)] internal static extern ulong UnityRhiGetCommandStreamEventCount();
    [DllImport(PluginName)] internal static extern ulong UnityRhiGetDroppedCommandStreamCount();
    [DllImport(PluginName)] internal static extern int UnityRhiGetDeviceRemovedReason();

    [DllImport(PluginName)] internal static extern IntPtr UnityRhiCreateTextureFromNativeResource(
        IntPtr nativeResource, ref RhiTextureDescNative desc, [MarshalAs(UnmanagedType.LPUTF8Str)] string debugName);
    [DllImport(PluginName)] internal static extern void UnityRhiReleaseResource(IntPtr handle);

    [DllImport(PluginName)] internal static extern IntPtr UnityRhiCreateCommandSubmission(
        IntPtr stream, uint byteSize,
        IntPtr[] resources, uint resourceCount,
        IntPtr[] uploadTickets, uint uploadTicketCount);
    [DllImport(PluginName)] internal static extern void UnityRhiDestroyCommandSubmission(IntPtr submission);
    [DllImport(PluginName)] internal static extern void UnityRhiGarbageCollect();
    [DllImport(PluginName)] internal static extern ulong UnityRhiCreateSyncPoint();
    [DllImport(PluginName)] internal static extern int UnityRhiWaitSyncPoint(ulong value, uint timeoutMs);
}

internal sealed class RhiTextureHandle : IDisposable
{
    public IntPtr Handle { get; private set; }
    public ulong OpaqueIdentity => unchecked((ulong)Handle.ToInt64());
    public bool IsValid => Handle != IntPtr.Zero;

    private RhiTextureHandle(IntPtr handle) => Handle = handle;

    public static RhiTextureHandle Wrap(RenderTexture rt, RhiFormat format, RhiResourceStates initialState, string name)
    {
        IntPtr nativePtr = rt.GetNativeTexturePtr();
        if (nativePtr == IntPtr.Zero)
            throw new InvalidOperationException($"Native D3D12 pointer is zero for '{name}'.");

        RhiTextureDescNative desc = RhiTextureDescNative.ForWrapped2D(rt.width, rt.height, format, initialState);
        IntPtr handle = UnityRhiBridge.UnityRhiCreateTextureFromNativeResource(nativePtr, ref desc, name);
        if (handle == IntPtr.Zero)
            throw new InvalidOperationException($"UnityRHI failed to wrap '{name}'.");
        return new RhiTextureHandle(handle);
    }

    public void Dispose()
    {
        if (Handle != IntPtr.Zero)
        {
            UnityRhiBridge.UnityRhiReleaseResource(Handle);
            Handle = IntPtr.Zero;
        }
    }
}

// Reusable unmanaged command-stream writer for a single DLSS/NR dispatch per frame (zero GC allocs).
internal sealed unsafe class RhiSingleDispatchStream : IDisposable
{
    private const int BufferCapacity = 256;
    private readonly IntPtr[] resources = new IntPtr[4];
    private readonly IntPtr[] emptyTickets = Array.Empty<IntPtr>();
    private IntPtr buffer;

    internal RhiSingleDispatchStream()
    {
        buffer = Marshal.AllocHGlobal(BufferCapacity);
    }

    internal void SubmitDlss(
        CommandBuffer cmd,
        in RhiDlssDispatchPayload payload,
        RhiTextureHandle color,
        RhiTextureHandle output,
        RhiTextureHandle motion,
        RhiTextureHandle depth)
    {
        if (buffer == IntPtr.Zero) throw new ObjectDisposedException(nameof(RhiSingleDispatchStream));
        byte* dst = (byte*)buffer;
        int pos = sizeof(RhiStreamHeader);

        Write(dst, ref pos, (uint)RhiCommandOpcode.DispatchDlss);
        Write(dst, ref pos, payload);

        var header = new RhiStreamHeader
        {
            Magic = DlssMath.StreamMagic,
            Version = DlssMath.StreamVersion,
            ByteSize = (uint)pos,
            CommandCount = 1u,
        };
        int zero = 0;
        Write(dst, ref zero, header);

        Submit(cmd, (uint)pos, color, output, motion, depth);
    }

    internal void SubmitDlssNr(
        CommandBuffer cmd,
        in RhiDlssNrDispatchPayload payload,
        RhiTextureHandle color,
        RhiTextureHandle output,
        RhiTextureHandle motion,
        RhiTextureHandle depth)
    {
        if (buffer == IntPtr.Zero) throw new ObjectDisposedException(nameof(RhiSingleDispatchStream));
        byte* dst = (byte*)buffer;
        int pos = sizeof(RhiStreamHeader);

        Write(dst, ref pos, (uint)RhiCommandOpcode.DispatchDlssNr);
        Write(dst, ref pos, payload);

        var header = new RhiStreamHeader
        {
            Magic = DlssMath.StreamMagic,
            Version = DlssMath.StreamVersion,
            ByteSize = (uint)pos,
            CommandCount = 1u,
        };
        int zero = 0;
        Write(dst, ref zero, header);

        Submit(cmd, (uint)pos, color, output, motion, depth);
    }

    private void Submit(
        CommandBuffer cmd,
        uint byteSize,
        RhiTextureHandle r0,
        RhiTextureHandle r1,
        RhiTextureHandle r2,
        RhiTextureHandle r3)
    {
        resources[0] = r0.Handle;
        resources[1] = r1.Handle;
        resources[2] = r2.Handle;
        resources[3] = r3.Handle;

        // UnityRhiCreateCommandSubmission copies the stream bytes synchronously into its own submission object.
        IntPtr submission = UnityRhiBridge.UnityRhiCreateCommandSubmission(
            buffer, byteSize, resources, 4u, emptyTickets, 0u);
        if (submission == IntPtr.Zero)
            throw new InvalidOperationException("UnityRHI failed to create command submission.");

        try
        {
            cmd.IssuePluginEventAndData(
                UnityRhiBridge.RenderEventFunc,
                DlssMath.EventExecuteCommandStream,
                submission);
        }
        catch
        {
            UnityRhiBridge.UnityRhiDestroyCommandSubmission(submission);
            throw;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Write<T>(byte* dst, ref int pos, in T value) where T : unmanaged
    {
        int size = sizeof(T);
        fixed (T* src = &value)
        {
            Buffer.MemoryCopy(src, dst + pos, BufferCapacity - pos, size);
        }
        pos += size;
    }

    public void Dispose()
    {
        if (buffer != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(buffer);
            buffer = IntPtr.Zero;
        }
    }
}
