using UnityEngine;

namespace BoscaliSummer.Core.Effects;

/// <summary>
/// Cached ids of shader property names shared across the mod: standard materials, aircraft skins, cockpit and visor, night
/// vision and backdrop blur; clouds and weather keep their own.
/// </summary>
internal static class ShaderIds
{
    // Standard / URP
    public static readonly int Color = Shader.PropertyToID("_Color");
    public static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
    public static readonly int BaseMap = Shader.PropertyToID("_BaseMap");
    public static readonly int MainTex = Shader.PropertyToID("_MainTex");
    public static readonly int EmissionColor = Shader.PropertyToID("_EmissionColor");
    public static readonly int Brightness = Shader.PropertyToID("_Brightness");
    public static readonly int Temperature = Shader.PropertyToID("_Temperature");
    public static readonly int EmissionMap = Shader.PropertyToID("_EmissionMap");
    public static readonly int NoiseTex = Shader.PropertyToID("_NoiseTex");
    public static readonly int BumpMap = Shader.PropertyToID("_BumpMap");
    public static readonly int BumpScale = Shader.PropertyToID("_BumpScale");
    public static readonly int MaskMap = Shader.PropertyToID("_MaskMap");
    public static readonly int Metallic = Shader.PropertyToID("_Metallic");
    public static readonly int Smoothness = Shader.PropertyToID("_Smoothness");
    public static readonly int OcclusionStrength = Shader.PropertyToID("_OcclusionStrength");
    public static readonly int SmoothnessTextureChannel = Shader.PropertyToID("_SmoothnessTextureChannel");
    public static readonly int SpecularHighlights = Shader.PropertyToID("_SpecularHighlights");
    public static readonly int HasNormalMap = Shader.PropertyToID("_HasNormalMap");
    public static readonly int HasMetallicMap = Shader.PropertyToID("_HasMetallicMap");
    public static readonly int HasOcclusionMap = Shader.PropertyToID("_HasOcclusionMap");
    public static readonly int OwnedMaps = Shader.PropertyToID("_OwnedMaps");
    public static readonly int Surface = Shader.PropertyToID("_Surface");
    public static readonly int Blend = Shader.PropertyToID("_Blend");
    public static readonly int Mode = Shader.PropertyToID("_Mode");
    public static readonly int SrcBlend = Shader.PropertyToID("_SrcBlend");
    public static readonly int DstBlend = Shader.PropertyToID("_DstBlend");
    public static readonly int SrcBlendAlpha = Shader.PropertyToID("_SrcBlendAlpha");
    public static readonly int DstBlendAlpha = Shader.PropertyToID("_DstBlendAlpha");
    public static readonly int ZWrite = Shader.PropertyToID("_ZWrite");
    public static readonly int ZTest = Shader.PropertyToID("_ZTest");
    public static readonly int GuiZTest = Shader.PropertyToID("unity_GUIZTestMode");
    public static readonly int Cull = Shader.PropertyToID("_Cull");
    public static readonly int ReceiveShadows = Shader.PropertyToID("_ReceiveShadows");
    public static readonly int AlphaClip = Shader.PropertyToID("_AlphaClip");
    public static readonly int ColorMode = Shader.PropertyToID("_ColorMode");
    public static readonly int CameraFadingEnabled = Shader.PropertyToID("_CameraFadingEnabled");
    public static readonly int CameraNearFadeDistance = Shader.PropertyToID("_CameraNearFadeDistance");
    public static readonly int CameraFarFadeDistance = Shader.PropertyToID("_CameraFarFadeDistance");
    public static readonly int CameraFadeParams = Shader.PropertyToID("_CameraFadeParams");
    public static readonly int MetallicGlossMap = Shader.PropertyToID("_MetallicGlossMap");
    public static readonly int OcclusionMap = Shader.PropertyToID("_OcclusionMap");
    public static readonly int GlossMapScale = Shader.PropertyToID("_GlossMapScale");
    public static readonly int GlossyReflections = Shader.PropertyToID("_GlossyReflections");
    public static readonly int EnvironmentReflections = Shader.PropertyToID("_EnvironmentReflections");
    public static readonly int BaseMapSt = Shader.PropertyToID("_BaseMap_ST");
    public static readonly int MainTexSt = Shader.PropertyToID("_MainTex_ST");
    public static readonly int SoftParticlesEnabled = Shader.PropertyToID("_SoftParticlesEnabled");
    public static readonly int SoftParticlesNearFadeDistance = Shader.PropertyToID("_SoftParticlesNearFadeDistance");
    public static readonly int SoftParticlesFarFadeDistance = Shader.PropertyToID("_SoftParticlesFarFadeDistance");
    public static readonly int DistortionEnabled = Shader.PropertyToID("_DistortionEnabled");
    public static readonly int DistortionStrength = Shader.PropertyToID("_DistortionStrength");
    public static readonly int DistortionStrengthScaled = Shader.PropertyToID("_DistortionStrengthScaled");
    public static readonly int DistortionBlend = Shader.PropertyToID("_DistortionBlend");
    public static readonly int QueueOffset = Shader.PropertyToID("_QueueOffset");

    // Native AircraftSkin / Damage Maps
    public static readonly int Basecolor = Shader.PropertyToID("_Basecolor");
    public static readonly int Normal = Shader.PropertyToID("_Normal");
    public static readonly int AO = Shader.PropertyToID("_AO");
    public static readonly int BasecolorDmg = Shader.PropertyToID("_BasecolorDmg");
    public static readonly int NormalDmg = Shader.PropertyToID("_NormalDmg");
    public static readonly int Glossiness = Shader.PropertyToID("_Glossiness");
    public static readonly int Damage = Shader.PropertyToID("_Damage");

    // Cockpit / Pilot / Visor
    public static readonly int LightLevel = Shader.PropertyToID("_LightLevel");
    public static readonly int HitPoints = Shader.PropertyToID("_HitPoints");
    public static readonly int Livery = Shader.PropertyToID("_Livery");
    public static readonly int HeadCenter = Shader.PropertyToID("_HeadCenter");
    public static readonly int HeadWorldToMask = Shader.PropertyToID("_HeadWorldToMask");
    public static readonly int HeadMaskMode = Shader.PropertyToID("_HeadMaskMode");
    public static readonly int BodyVisible = Shader.PropertyToID("_BodyVisible");
    public static readonly int Tint = Shader.PropertyToID("_Tint");
    public static readonly int SunLit = Shader.PropertyToID("_SunLit");
    public static readonly int Fog = Shader.PropertyToID("_Fog");
    public static readonly int Brow = Shader.PropertyToID("_Brow");
    public static readonly int Light = Shader.PropertyToID("_Light");
    public static readonly int Curve = Shader.PropertyToID("_Curve");
    public static readonly int Reflect = Shader.PropertyToID("_Reflect");
    public static readonly int SunView = Shader.PropertyToID("_SunView");
    public static readonly int CaptureVP = Shader.PropertyToID("_CaptureVP");
    public static readonly int PilotTex = Shader.PropertyToID("_PilotTex");
    public static readonly int WorldToPilot = Shader.PropertyToID("_WorldToPilot");
    public static readonly int CaptureRect = Shader.PropertyToID("_CaptureRect");
    public static readonly int EyeWorld = Shader.PropertyToID("_EyeWorld");
    public static readonly int ReflectionStrength = Shader.PropertyToID("_ReflectionStrength");
    public static readonly int SunDirWorld = Shader.PropertyToID("_SunDirWorld");
    public static readonly int SunColor = Shader.PropertyToID("_SunColor");
    public static readonly int Ambient = Shader.PropertyToID("_Ambient");

    // NVG
    public static readonly int BoscaliNvgFrame = Shader.PropertyToID("_BoscaliNvgFrame");
    public static readonly int NvgTint = Shader.PropertyToID("_NvgTint");
    public static readonly int NvgNoise = Shader.PropertyToID("_NvgNoise");
    public static readonly int NvgResponse = Shader.PropertyToID("_NvgResponse");
    public static readonly int NvgHeat = Shader.PropertyToID("_NvgHeat");
    public static readonly int NvgHeatColor = Shader.PropertyToID("_NvgHeatColor");
    public static readonly int BoscaliNvgHeatMask = Shader.PropertyToID("_BoscaliNvgHeatMask");

    // Pilot's eyes
    public static readonly int BoscaliEyeFrame = Shader.PropertyToID("_BoscaliEyeFrame");
    public static readonly int PilotEye = Shader.PropertyToID("_PilotEye");

    // Backdrop blur
    public static readonly int BoscaliBlurHalf = Shader.PropertyToID("_BoscaliBlurHalf");
    public static readonly int BoscaliBlurQuarter = Shader.PropertyToID("_BoscaliBlurQuarter");
    public static readonly int BoscaliBlurEighth = Shader.PropertyToID("_BoscaliBlurEighth");

    // DLSS SR / NR / FG (KuanMi/UnityDLSSNR)
    public static readonly int DlssInputColor = Shader.PropertyToID("_DlssInputColor");
    public static readonly int DlssInputDepth = Shader.PropertyToID("_DlssInputDepth");
    public static readonly int DlssInputMotion = Shader.PropertyToID("_DlssInputMotion");
    public static readonly int DlssColorScaleBias = Shader.PropertyToID("_DlssColorScaleBias");
    public static readonly int DlssDepthScaleBias = Shader.PropertyToID("_DlssDepthScaleBias");
    public static readonly int DlssMotionScaleBias = Shader.PropertyToID("_DlssMotionScaleBias");
    public static readonly int DlssCopySource = Shader.PropertyToID("_DlssCopySource");
    public static readonly int DlssCopyScaleBias = Shader.PropertyToID("_DlssCopyScaleBias");
    public static readonly int DlssSharpness = Shader.PropertyToID("_DlssSharpness");
    public static readonly int DlssDebugMode = Shader.PropertyToID("_DlssDebugMode");
    public static readonly int DlssDebugMotionScaleX = Shader.PropertyToID("_DlssDebugMotionScaleX");
    public static readonly int DlssDebugMotionScaleY = Shader.PropertyToID("_DlssDebugMotionScaleY");
    public static readonly int DlssDebugMotionRange = Shader.PropertyToID("_DlssDebugMotionRange");
    public static readonly int DlssDebugDepthRange = Shader.PropertyToID("_DlssDebugDepthRange");

    public static readonly int DlssNrInputColor = Shader.PropertyToID("_DlssNrInputColor");
    public static readonly int DlssNrInputDepth = Shader.PropertyToID("_DlssNrInputDepth");
    public static readonly int DlssNrInputMotion = Shader.PropertyToID("_DlssNrInputMotion");
    public static readonly int DlssNrColorScaleBias = Shader.PropertyToID("_DlssNrColorScaleBias");
    public static readonly int DlssNrDepthScaleBias = Shader.PropertyToID("_DlssNrDepthScaleBias");
    public static readonly int DlssNrMotionScaleBias = Shader.PropertyToID("_DlssNrMotionScaleBias");

    public static readonly int DlssFgInputDepth = Shader.PropertyToID("_DlssFgInputDepth");
    public static readonly int DlssFgInputMotion = Shader.PropertyToID("_DlssFgInputMotion");
    public static readonly int DlssFgDepthScaleBias = Shader.PropertyToID("_DlssFgDepthScaleBias");
    public static readonly int DlssFgMotionScaleBias = Shader.PropertyToID("_DlssFgMotionScaleBias");
    public static readonly int DlssFgDebugDepth = Shader.PropertyToID("_DlssFgDebugDepth");
    public static readonly int DlssFgDebugMotion = Shader.PropertyToID("_DlssFgDebugMotion");
    public static readonly int DlssFgDebugClipToPrevClip = Shader.PropertyToID("_DlssFgDebugClipToPrevClip");
    public static readonly int DlssFgDebugSize = Shader.PropertyToID("_DlssFgDebugSize");
    public static readonly int DlssFgDebugParams = Shader.PropertyToID("_DlssFgDebugParams");
    public static readonly int DlssFgDebugMotionScale = Shader.PropertyToID("_DlssFgDebugMotionScale");
    public static readonly int UrpScreenSize = Shader.PropertyToID("_ScreenSize");
}
