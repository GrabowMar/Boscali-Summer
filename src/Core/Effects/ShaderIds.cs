using UnityEngine;

namespace BoscaliSummer.Core.Effects;

internal static class ShaderIds
{
    // Standard / URP
    public static readonly int Color = Shader.PropertyToID("_Color");
    public static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
    public static readonly int BaseMap = Shader.PropertyToID("_BaseMap");
    public static readonly int MainTex = Shader.PropertyToID("_MainTex");
    public static readonly int EmissionColor = Shader.PropertyToID("_EmissionColor");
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
    public static readonly int Cull = Shader.PropertyToID("_Cull");
    public static readonly int ReceiveShadows = Shader.PropertyToID("_ReceiveShadows");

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

    // UI / HUD FX
    public static readonly int BH_Fx = Shader.PropertyToID("_BH_Fx");
    public static readonly int BH_Tear0 = Shader.PropertyToID("_BH_Tear0");
    public static readonly int BH_Tear1 = Shader.PropertyToID("_BH_Tear1");
    public static readonly int BH_Tear2 = Shader.PropertyToID("_BH_Tear2");
    public static readonly int BH_Chroma = Shader.PropertyToID("_BH_Chroma");
    public static readonly int BH_Drop = Shader.PropertyToID("_BH_Drop");
    public static readonly int BH_Bars = Shader.PropertyToID("_BH_Bars");
    public static readonly int BH_Calm0 = Shader.PropertyToID("_BH_Calm0");
    public static readonly int BH_Calm1 = Shader.PropertyToID("_BH_Calm1");
    public static readonly int BH_Static = Shader.PropertyToID("_BH_Static");
    public static readonly int NOA_Now = Shader.PropertyToID("_NOA_Now");
    public static readonly int NOA_Glitch = Shader.PropertyToID("_NOA_Glitch");
    public static readonly int NOA_FxTier = Shader.PropertyToID("_NOA_FxTier");
    public static readonly int NOA_Boot = Shader.PropertyToID("_NOA_Boot");
    public static readonly int Reflection = Shader.PropertyToID("_Reflection");
    public static readonly int Scan = Shader.PropertyToID("_Scan");
    public static readonly int Edge = Shader.PropertyToID("_Edge");
    public static readonly int TintStrength = Shader.PropertyToID("_TintStrength");
    public static readonly int Life = Shader.PropertyToID("_Life");

    // Vegetation / Sky / World
    public static readonly int ColorLush = Shader.PropertyToID("_ColorLush");
    public static readonly int ColorAltitude = Shader.PropertyToID("_ColorAltitude");
    public static readonly int HueVariation = Shader.PropertyToID("_HueVariation");
    public static readonly int ValueVariation = Shader.PropertyToID("_ValueVariation");
    public static readonly int WindDatum = Shader.PropertyToID("_WindDatum");
    public static readonly int Fade = Shader.PropertyToID("_Fade");
}
