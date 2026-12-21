using UnityEngine;

namespace BoscaliSummer.Core.Effects.Fx;

internal static class SmokeVolumeShader
{
    public const string BundleResource = "BoscaliSummer.Fx.smoke.bundle";
    public const string ShaderName = "Boscali/Smoke";

    private static Shader cached;
    private static bool attempted;

    public static bool Available => Load() != null;
    internal static bool IsLoaded => cached != null && cached.isSupported;

    public static Shader Load()
    {
        if (cached != null)
            return cached.isSupported ? cached : null;
        if (attempted)
            return null;

        attempted = true;
        Shader found = AssetStore.Shader(BundleResource, ShaderName);
        if (found != null && found.isSupported)
        {
            cached = found;
            return found;
        }
        return null;
    }

    internal static void ClearCache()
    {
        cached = null;
        attempted = false;
    }
}
