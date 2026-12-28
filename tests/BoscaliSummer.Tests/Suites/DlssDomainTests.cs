using System;
using System.Runtime.InteropServices;
using BoscaliSummer.Core.Effects.Dlss;

namespace BoscaliSummer.Tests.Suites;

internal static class DlssDomainTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("93. DLSS (UnityRHI Wire ABI, Halton Jitter, Mip Bias & Camera Cut)");

        TestRunner.Run("UnityRHI ABI struct sizes and offsets match native v10 / stream v14", () =>
        {
            TestRunner.AssertEqual(16, Marshal.SizeOf<RhiStreamHeader>(), "RhiStreamHeader size");
            TestRunner.AssertEqual(4, Marshal.SizeOf<RhiMarkerPayload>(), "RhiMarkerPayload size");
            TestRunner.AssertEqual(64, Marshal.SizeOf<RhiDlssDispatchPayload>(), "RhiDlssDispatchPayload size");
            TestRunner.AssertEqual(75, Marshal.SizeOf<RhiDlssNrDispatchPayload>(), "RhiDlssNrDispatchPayload size");
            TestRunner.AssertEqual(96, Marshal.SizeOf<RhiTextureDescNative>(), "RhiTextureDescNative size");
            TestRunner.AssertEqual(64, Marshal.SizeOf<RhiMatrix4x4>(), "RhiMatrix4x4 size");
            TestRunner.AssertEqual(400, Marshal.SizeOf<RhiFrameGenerationInputs>(), "RhiFrameGenerationInputs size");

            TestRunner.AssertEqual(40, (int)Marshal.OffsetOf<RhiFrameGenerationInputs>(nameof(RhiFrameGenerationInputs.FrameId)), "FrameId offset");
            TestRunner.AssertEqual(304, (int)Marshal.OffsetOf<RhiFrameGenerationInputs>(nameof(RhiFrameGenerationInputs.CameraPosX)), "CameraPosX offset");
            TestRunner.AssertEqual(396, (int)Marshal.OffsetOf<RhiFrameGenerationInputs>(nameof(RhiFrameGenerationInputs.ColorBuffersHdr)), "ColorBuffersHdr offset");

            TestRunner.AssertEqual(32u, (uint)RhiFormat.Rg16Float, "RhiFormat.Rg16Float");
            TestRunner.AssertEqual(35u, (uint)RhiFormat.R32Float, "RhiFormat.R32Float");
            TestRunner.AssertEqual(38u, (uint)RhiFormat.Rgba16Float, "RhiFormat.Rgba16Float");
            TestRunner.AssertEqual(3u, (uint)RhiTextureDimension.Texture2D, "RhiTextureDimension.Texture2D");
            TestRunner.AssertEqual(0x60u, (uint)RhiResourceStates.ShaderResource, "RhiResourceStates.ShaderResource");
            TestRunner.AssertEqual(0x80u, (uint)RhiResourceStates.UnorderedAccess, "RhiResourceStates.UnorderedAccess");
            TestRunner.AssertEqual(0x100u, (uint)RhiResourceStates.RenderTarget, "RhiResourceStates.RenderTarget");
            TestRunner.AssertEqual(50u, (uint)RhiCommandOpcode.DispatchDlssNr, "DispatchDlssNr opcode");
            TestRunner.AssertEqual(51u, (uint)RhiCommandOpcode.DispatchDlss, "DispatchDlss opcode");
            TestRunner.AssertEqual(0x31494852u, DlssMath.StreamMagic, "StreamMagic RHI1");
            TestRunner.AssertEqual(14u, DlssMath.StreamVersion, "StreamVersion 14");
            TestRunner.AssertEqual(10, DlssMath.ExpectedApiVersion, "ExpectedApiVersion 10");
        });

        TestRunner.Run("Halton jitter phase counts, bounds, determinism, and periodicity", () =>
        {
            TestRunner.AssertEqual(8, DlssMath.ComputeJitterPhaseCount(1920, 1920), "1x phase count");
            TestRunner.AssertEqual(18, DlssMath.ComputeJitterPhaseCount(1280, 1920), "1.5x phase count");
            TestRunner.AssertEqual(32, DlssMath.ComputeJitterPhaseCount(960, 1920), "2x phase count");

            int phases = DlssMath.ComputeJitterPhaseCount(1280, 1920);
            for (int f = 0; f < phases; f++)
            {
                DlssMath.ComputeHaltonJitter(f, 1280, 1920, out float jx, out float jy);
                TestRunner.Assert(jx >= -0.5f && jx <= 0.5f, $"jx out of range at {f}: {jx}");
                TestRunner.Assert(jy >= -0.5f && jy <= 0.5f, $"jy out of range at {f}: {jy}");

                DlssMath.ComputeHaltonJitter(f + phases, 1280, 1920, out float wx, out float wy);
                TestRunner.Assert(System.Math.Abs(jx - wx) < 1e-6f && System.Math.Abs(jy - wy) < 1e-6f,
                    $"jitter did not wrap cleanly at phase {f}");
            }

            DlssMath.ComputeHaltonJitter(-1, 1920, 1920, out float nx, out float ny);
            DlssMath.ComputeHaltonJitter(7, 1920, 1920, out float px, out float py);
            TestRunner.Assert(System.Math.Abs(nx - px) < 1e-6f && System.Math.Abs(ny - py) < 1e-6f,
                "negative frameIndex wraps to positive modulo phase");
        });

        TestRunner.Run("Negative mip bias follows NVIDIA DLSS formula and clamps safely", () =>
        {
            TestRunner.Assert(System.Math.Abs(DlssMath.ComputeNegativeMipBias(1920, 1920)) < 1e-6f, "native bias == 0");
            TestRunner.Assert(System.Math.Abs(DlssMath.ComputeNegativeMipBias(1280, 1920) - (-0.5849625f)) < 1e-4f, "quality 1.5x bias");
            TestRunner.Assert(System.Math.Abs(DlssMath.ComputeNegativeMipBias(960, 1920) - (-1.0f)) < 1e-5f, "performance 2x bias");
            TestRunner.Assert(System.Math.Abs(DlssMath.ComputeNegativeMipBias(640, 1920) - (-1.5f)) < 1e-5f, "ultra perf clamped at -1.5");
            TestRunner.AssertEqual(0f, DlssMath.ComputeNegativeMipBias(0, 1920), "zero renderWidth safe");
            TestRunner.AssertEqual(0f, DlssMath.ComputeNegativeMipBias(2560, 1920), "supersampled safe");
        });

        TestRunner.Run("Scaled dimensions, enum mapping, and camera cut detection", () =>
        {
            DlssMath.ComputeScaledDimensions(1920, 1080, DlssMode.Quality, out int qw, out int qh);
            TestRunner.AssertEqual(1280, qw, "Quality width");
            TestRunner.AssertEqual(720, qh, "Quality height");

            DlssMath.ComputeScaledDimensions(1920, 1080, DlssMode.Performance, out int pw, out int ph);
            TestRunner.AssertEqual(960, pw, "Performance width");
            TestRunner.AssertEqual(540, ph, "Performance height");

            TestRunner.AssertEqual(RhiUpscalerMode.Native, DlssMath.ToRhiMode(DlssMode.Dlaa), "DLAA -> Native");
            TestRunner.AssertEqual(RhiUpscalerMode.Quality, DlssMath.ToRhiMode(DlssMode.Quality), "Quality -> Quality");
            TestRunner.AssertEqual(RhiDlssPreset.PresetK, DlssMath.ToRhiPreset(DlssModelPreset.TransformerK), "Preset K");
            TestRunner.AssertEqual(RhiDlssPreset.PresetJ, DlssMath.ToRhiPreset(DlssModelPreset.TransformerJ), "Preset J");

            TestRunner.Assert(!DlssMath.IsCameraCut(0, 0, 0, 1, 0, 0, 0, 0, 0, 1, 0, 0, 0, 1, 60, 60), "small move not cut");
            TestRunner.Assert(!DlssMath.IsCameraCut(0, 0, 0, 12, 0, 0, 0, 0, 0, 1, 0, 0, 0, 1, 60, 60), "12m supersonic frame move not cut");
            TestRunner.Assert(DlssMath.IsCameraCut(0, 0, 0, 200, 0, 0, 0, 0, 0, 1, 0, 0, 0, 1, 60, 60), "200m jump is cut");
            TestRunner.Assert(DlssMath.IsCameraCut(0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 1, 60, 65), "5deg FOV jump is cut");
            // 90 deg rotation around Y: q = (0, sin(45), 0, cos(45))
            float s = (float)System.Math.Sqrt(0.5);
            TestRunner.Assert(DlssMath.IsCameraCut(0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, s, 0, s, 60, 60), "90deg snap is cut");

            int h1 = DlssMath.ComputeDlssNrSettingsHash(DlssNrStyleMode.Default, 0.75f, 1f, 1f);
            int h2 = DlssMath.ComputeDlssNrSettingsHash(DlssNrStyleMode.Cinematic, 0.75f, 1f, 1f);
            TestRunner.Assert(h1 != h2, "NR settings hash distinguishes styles");
        });

        TestRunner.Run("Mip-bias exclusion filter protects cockpit/HUD/MFD/UI while keeping world maps sharp", () =>
        {
            string[] excluded =
            {
                "FS12_Cockpit_Albedos",
                "MFD_Glass_Tex",
                "CanopyScratch",
                "NOAvionics_Icons",
                "LiberationSans SDF",
                "HudReticle",
                "BoscaliNvgNoise",
                "ColorGradingLUT",
                "PilotVisorReflection",
                "Gauge_Dial_Atlas",
                "BlueNoise64",
            };
            for (int i = 0; i < excluded.Length; i++)
                TestRunner.Assert(DlssMath.IsExcludedMipBiasTextureName(excluded[i]),
                    $"expected excluded texture: {excluded[i]}");

            string[] included =
            {
                "Terrain_Albedo",
                "FS12_Basecolor",
                "Aircraft_NormalMap",
                "Runway_DetailMap",
                "Fuselage_PanelLines",
                "",
                null,
            };
            for (int i = 0; i < included.Length; i++)
                TestRunner.Assert(!DlssMath.IsExcludedMipBiasTextureName(included[i]),
                    $"expected world texture NOT excluded: '{included[i]}'");
        });
    }
}
