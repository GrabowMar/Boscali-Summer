// Adapted from KuanMi/UnityDLSSNR (MIT License, Copyright (c) 2026 KuanMi)
// https://github.com/Kuan-Mi/UnityDLSSNR
// Exact wire ABI for UnityRHI native API version 10 / command stream version 14.

using System;
using System.Runtime.InteropServices;

namespace BoscaliSummer.Core.Effects.Dlss;

internal enum DlssMode : byte
{
    Off = 0,
    Dlaa = 1,
    Quality = 2,
    Balanced = 3,
    Performance = 4,
    UltraPerformance = 5,
}

internal enum DlssModelPreset : byte
{
    TransformerK = 0,
    TransformerJ = 1,
    DriverDefault = 2,
}

internal enum DlssNrStyleMode : byte
{
    Default = 0,
    Natural = 1,
    Cinematic = 2,
}

internal enum DlssDebugOverlay : byte
{
    Off = 0,
    MotionVectors = 1,
    MotionHeatmap = 2,
    DeviceDepth = 3,
    LinearDepth = 4,
    FgMotionError = 5,
    FgMotionCompare = 6,
}

// Matches unityrhi::UpscalerMode (Packages/top.kuanmi.unityrhi/Runtime/DLRR/UpscalerMode.cs).
internal enum RhiUpscalerMode : byte
{
    Native = 0,
    UltraQuality = 1,
    Quality = 2,
    Balanced = 3,
    Performance = 4,
    UltraPerformance = 5,
}

// Matches unityrhi::DlssPreset (Packages/top.kuanmi.unityrhi/Runtime/DLSS/DlssContext.cs).
internal enum RhiDlssPreset : byte
{
    Default = 0,
    PresetJ = 10,
    PresetK = 11,
}

// Matches unityrhi::Format (RenderingPlugin/Source/RhiTypes.h).
internal enum RhiFormat : uint
{
    Unknown = 0,
    Rg16Float = 32,
    R32Float = 35,
    Rgba16Float = 38,
}

// Matches unityrhi::TextureDimension (RenderingPlugin/Source/RhiTypes.h).
internal enum RhiTextureDimension : uint
{
    Texture2D = 3,
}

// Matches unityrhi::ResourceStates (Packages/top.kuanmi.unityrhi/Runtime/NvrhiTypes.cs).
[Flags]
internal enum RhiResourceStates : uint
{
    Unknown = 0,
    PixelShaderResource = 0x00000020,
    NonPixelShaderResource = 0x00000040,
    ShaderResource = PixelShaderResource | NonPixelShaderResource,
    UnorderedAccess = 0x00000080,
    RenderTarget = 0x00000100,
}

// Matches unityrhi::CommandOpcode (RenderingPlugin/Source/CommandStream.h).
internal enum RhiCommandOpcode : uint
{
    BeginMarker = 4,
    EndMarker = 5,
    DispatchDlssNr = 50,
    DispatchDlss = 51,
}

internal enum DlssNativeStatus : byte
{
    NotInitialized = 0,
    Ready = 1,
    NotWindows = 2,
    NotD3D12 = 3,
    BatchMode = 4,
    MissingAssets = 5,
    LoadFailed = 6,
    PluginRegisterFailed = 7,
    ApiMismatch = 8,
    NgxUnavailable = 9,
    Initializing = 10,
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct RhiStreamHeader
{
    internal uint Magic;
    internal uint Version;
    internal uint ByteSize;
    internal uint CommandCount;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct RhiMarkerPayload
{
    internal uint ByteSize;
}

// Exact mirror of unityrhi::wire::DlssDispatchPayload (64 bytes).
[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct RhiDlssDispatchPayload
{
    internal ulong Input;
    internal ulong Output;
    internal ulong MotionVectors;
    internal ulong Depth;
    internal ushort OutputWidth;
    internal ushort OutputHeight;
    internal ushort CurrentWidth;
    internal ushort CurrentHeight;
    internal float CameraJitterX;
    internal float CameraJitterY;
    internal float MotionVectorScaleX;
    internal float MotionVectorScaleY;
    internal int InstanceId;
    internal byte Reset;
    internal byte DepthInverted;
    internal byte UpscalerMode;
    internal byte Preset;
}

// Exact mirror of unityrhi::wire::DlssNrDispatchPayload (75 bytes).
[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct RhiDlssNrDispatchPayload
{
    internal ulong Color;
    internal ulong Output;
    internal ulong MotionVectors;
    internal ulong Depth;
    internal ushort InputWidth;
    internal ushort InputHeight;
    internal ushort OutputWidth;
    internal ushort OutputHeight;
    internal float MotionVectorScaleX;
    internal float MotionVectorScaleY;
    internal float Intensity;
    internal float LocalToneStrength;
    internal float LocalStructureStrength;
    internal float SkinStructureStrength;
    internal int InstanceId;
    internal byte DepthInverted;
    internal byte Reset;
    internal byte UseAutoMask;
    internal byte UiCorrection;
    internal byte Upscaling;
    internal byte Preset;
    internal byte Style;
}

// Exact mirror of UnityRhi.Interop.RhiTextureDescNative (96 bytes).
[StructLayout(LayoutKind.Sequential)]
internal struct RhiTextureDescNative
{
    internal uint Width;
    internal uint Height;
    internal uint Depth;
    internal uint ArraySize;
    internal uint MipLevels;
    internal uint SampleCount;
    internal uint SampleQuality;
    internal uint Format;
    internal uint Dimension;
    internal uint IsShaderResource;
    internal uint IsRenderTarget;
    internal uint IsUav;
    internal uint IsTypeless;
    internal uint IsShadingRateSurface;
    internal uint SharedResourceFlags;
    internal uint IsVirtual;
    internal uint IsTiled;
    internal float ClearR;
    internal float ClearG;
    internal float ClearB;
    internal float ClearA;
    internal uint UseClearValue;
    internal uint InitialState;
    internal uint KeepInitialState;

    internal static RhiTextureDescNative ForWrapped2D(
        int width,
        int height,
        RhiFormat format,
        RhiResourceStates initialState)
    {
        return new RhiTextureDescNative
        {
            Width = (uint)width,
            Height = (uint)height,
            Depth = 1u,
            ArraySize = 1u,
            MipLevels = 1u,
            SampleCount = 1u,
            SampleQuality = 0u,
            Format = (uint)format,
            Dimension = (uint)RhiTextureDimension.Texture2D,
            IsShaderResource = 1u,
            IsRenderTarget = 1u,
            IsUav = 1u,
            InitialState = (uint)initialState,
            KeepInitialState = 1u,
        };
    }
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal struct RhiMatrix4x4
{
    internal float C0X, C0Y, C0Z, C0W;
    internal float C1X, C1Y, C1Z, C1W;
    internal float C2X, C2Y, C2Z, C2W;
    internal float C3X, C3Y, C3Z, C3W;
}

// Exact mirror of UnityRhi.FrameGenerationInputs (400 bytes, pack=8).
[StructLayout(LayoutKind.Sequential, Pack = 8, Size = 400)]
internal struct RhiFrameGenerationInputs
{
    internal const uint D3D12ResourceStateNonPixelShaderResource = 0x40;

    internal IntPtr Depth;
    internal IntPtr MotionVectors;
    internal uint RenderWidth;
    internal uint RenderHeight;
    internal uint ColorWidth;
    internal uint ColorHeight;
    internal uint DepthState;
    internal uint MotionVectorsState;
    internal ulong FrameId;
    internal RhiMatrix4x4 CameraViewToClip;
    internal RhiMatrix4x4 ClipToCameraView;
    internal RhiMatrix4x4 ClipToPrevClip;
    internal RhiMatrix4x4 PrevClipToClip;
    internal float CameraPosX, CameraPosY, CameraPosZ;
    internal float CameraUpX, CameraUpY, CameraUpZ;
    internal float CameraRightX, CameraRightY, CameraRightZ;
    internal float CameraFwdX, CameraFwdY, CameraFwdZ;
    internal float JitterX;
    internal float JitterY;
    internal float MotionVectorScaleX;
    internal float MotionVectorScaleY;
    internal float CameraNear;
    internal float CameraFar;
    internal float CameraFov;
    internal float CameraAspect;
    internal uint DepthInverted;
    internal uint CameraMotionIncluded;
    internal uint Reset;
    internal uint ColorBuffersHdr;
}

internal static class DlssMath
{
    internal const int ExpectedApiVersion = 10;
    internal const uint StreamMagic = 0x31494852u; // "RHI1"
    internal const uint StreamVersion = 14u;
    internal const int EventExecuteCommandStream = 2;
    internal const int EventFlushAndSignalSyncPoint = 3;
    internal const int EventSubmitFrameGenerationInputs = 6;
    internal const int EventPrepareFrameGenerationInputs = 7;
    internal const int NgxResultSuccess = 1;

    // Verified RVA and prologue of RegisterPluginByHModule in Unity 6000.3.28f1 UnityPlayer.dll.
    internal const int KnownRegisterPluginRva = 0x5A5F50;
    internal static ReadOnlySpan<byte> KnownRegisterPluginPrologue => new byte[]
    {
        0x40, 0x53, 0x48, 0x83, 0xEC, 0x60, 0x48, 0x8D,
        0x15, 0xFB, 0x39, 0x85, 0x01, 0x48, 0x8B, 0xD9,
    };

    internal static RhiUpscalerMode ToRhiMode(DlssMode mode) => mode switch
    {
        DlssMode.Dlaa => RhiUpscalerMode.Native,
        DlssMode.Quality => RhiUpscalerMode.Quality,
        DlssMode.Balanced => RhiUpscalerMode.Balanced,
        DlssMode.Performance => RhiUpscalerMode.Performance,
        DlssMode.UltraPerformance => RhiUpscalerMode.UltraPerformance,
        _ => RhiUpscalerMode.Native,
    };

    internal static RhiDlssPreset ToRhiPreset(DlssModelPreset preset) => preset switch
    {
        DlssModelPreset.TransformerK => RhiDlssPreset.PresetK,
        DlssModelPreset.TransformerJ => RhiDlssPreset.PresetJ,
        _ => RhiDlssPreset.Default,
    };

    internal static float NominalRenderScale(DlssMode mode) => mode switch
    {
        DlssMode.Dlaa => 1.0f,
        DlssMode.Quality => 2.0f / 3.0f,
        DlssMode.Balanced => 0.58f,
        DlssMode.Performance => 0.50f,
        DlssMode.UltraPerformance => 1.0f / 3.0f,
        _ => 1.0f,
    };

    internal static void ComputeScaledDimensions(int outputWidth, int outputHeight, DlssMode mode, out int renderWidth, out int renderHeight)
    {
        if (outputWidth <= 0 || outputHeight <= 0)
        {
            renderWidth = System.Math.Max(1, outputWidth);
            renderHeight = System.Math.Max(1, outputHeight);
            return;
        }
        if (mode == DlssMode.Off || mode == DlssMode.Dlaa)
        {
            renderWidth = outputWidth;
            renderHeight = outputHeight;
            return;
        }
        float scale = NominalRenderScale(mode);
        renderWidth = System.Math.Max(1, (int)System.Math.Round(outputWidth * scale));
        renderHeight = System.Math.Max(1, (int)System.Math.Round(outputHeight * scale));
    }

    internal static double Halton(int index, int radix)
    {
        double result = 0.0;
        double fraction = 1.0 / radix;
        int i = index;
        while (i > 0)
        {
            result += fraction * (i % radix);
            i /= radix;
            fraction /= radix;
        }
        return result;
    }

    internal static int ComputeJitterPhaseCount(int renderWidth, int outputWidth)
    {
        float ratio = (float)outputWidth / System.Math.Max(1, renderWidth);
        return System.Math.Max(1, (int)(8.0f * ratio * ratio));
    }

    internal static void ComputeHaltonJitter(int frameIndex, int renderWidth, int outputWidth, out float jitterX, out float jitterY)
    {
        int phases = ComputeJitterPhaseCount(renderWidth, outputWidth);
        int mod = frameIndex % phases;
        if (mod < 0) mod += phases;
        int haltonIndex = mod + 1;
        jitterX = (float)(Halton(haltonIndex, 2) - 0.5);
        jitterY = (float)(Halton(haltonIndex, 3) - 0.5);
    }

    // NVIDIA DLSS spec: mipBias = -log2(outputWidth / renderWidth), clamped safely to [-1.5, 0].
    internal static float ComputeNegativeMipBias(int renderWidth, int outputWidth)
    {
        if (renderWidth <= 0 || outputWidth <= 0 || renderWidth >= outputWidth)
            return 0f;
        double ratio = (double)outputWidth / renderWidth;
        double bias = -System.Math.Log(ratio, 2.0);
        if (bias < -1.5) bias = -1.5;
        if (bias > 0.0) bias = 0.0;
        return (float)bias;
    }

    internal static bool IsCameraCut(
        float prevX, float prevY, float prevZ,
        float curX, float curY, float curZ,
        float prevQx, float prevQy, float prevQz, float prevQw,
        float curQx, float curQy, float curQz, float curQw,
        float prevFov, float curFov,
        float maxDist = 150f,
        float maxAngleDeg = 45f,
        float maxFovDeltaDeg = 2f)
    {
        float dx = curX - prevX;
        float dy = curY - prevY;
        float dz = curZ - prevZ;
        if (dx * dx + dy * dy + dz * dz > maxDist * maxDist)
            return true;

        if (System.Math.Abs(curFov - prevFov) > maxFovDeltaDeg)
            return true;

        double dot = System.Math.Abs((double)prevQx * curQx + (double)prevQy * curQy + (double)prevQz * curQz + (double)prevQw * curQw);
        if (dot > 1.0) dot = 1.0;
        double angleDeg = 2.0 * System.Math.Acos(dot) * (180.0 / System.Math.PI);
        return angleDeg > maxAngleDeg;
    }

    internal static bool IsKnownRegisterPluginSignature(ReadOnlySpan<byte> image, int offset)
    {
        ReadOnlySpan<byte> sig = KnownRegisterPluginPrologue;
        return offset >= 0 && image.Length >= offset + sig.Length && image.Slice(offset, sig.Length).SequenceEqual(sig);
    }

    internal static int ComputeDlssNrSettingsHash(
        DlssNrStyleMode style,
        float intensity,
        float localTone,
        float localStructure)
    {
        unchecked
        {
            int hash = (int)style;
            hash = hash * 397 ^ intensity.GetHashCode();
            hash = hash * 397 ^ localTone.GetHashCode();
            hash = hash * 397 ^ localStructure.GetHashCode();
            return hash;
        }
    }

    private static readonly string[] ExcludedMipBiasTokens =
    {
        "Font", "SDF", "Atlas", "Cursor", "Icon", "NOAvionics",
        "HUD", "MFD", "Reticle", "Crosshair", "Minimap",
        "Cockpit", "Canopy", "Gauge", "Instrument", "Kneeboard", "Visor",
        "LUT", "BlueNoise", "Noise", "Ramp", "BRDF", "Dither", "Flare", "Sprite",
    };

    // Excludes UI, cockpit, MFD, HUD, canopy, font, and lookup textures from negative mip bias.
    // Deliberately avoids matching bare "Map" or "Panel" so world normal/detail/panel maps stay sharp.
    internal static bool IsExcludedMipBiasTextureName(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        for (int i = 0; i < ExcludedMipBiasTokens.Length; i++)
        {
            if (name.IndexOf(ExcludedMipBiasTokens[i], StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        }
        return false;
    }
}
