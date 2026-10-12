using System;
using UnityEngine;
using BoscaliSummer.Core.Assets;

namespace BoscaliSummer.Features.Effects.NightVision
{
    internal static class NvgShaderBundle
    {
        private const string Resource = "BoscaliSummer.QoL.nightvision.bundle";
        private static Shader phosphor, heat;
        private static bool attempted;

        internal static Shader GetPhosphor() { Load(); return phosphor; }
        internal static Shader GetHeat() { Load(); return heat; }

        internal static void Release()
        {
            ModAssets.Release(Resource, true);
            phosphor = heat = null; attempted = false;
        }

        private static void Load()
        {
            if (attempted) return;
            attempted = true;
            try
            {
                AssetBundle bundle = ModAssets.Bundle(Resource, 512 * 1024);
                if (bundle == null) return;
                foreach (Shader shader in bundle.LoadAllAssets<Shader>())
                {
                    if (!shader.isSupported) continue;
                    if (shader.name == "Boscali/NvgPhosphor") phosphor = shader;
                    if (shader.name == "Boscali/NvgHeat") heat = shader;
                }
            }
            catch (Exception) { phosphor = heat = null; }
        }
    }
}
