using System;
using UnityEngine;
using BoscaliSummer.Core.Assets;

namespace BoscaliSummer.Features.Spooktober.Runtime
{
    internal static class SpookAssets
    {
        private const string Resource = "BoscaliSummer.Spooktober.spooktober.bundle";
        private const string ParticleResource = "BoscaliSummer.Spooktober.hell-particles.bundle";
        private static GameObject portalParticles;
        private static Shader radGhost, hellfire, hellPortal, hellMatter, hellSky, ashSurface, hellInfection;
        private static bool attempted;
        private static bool particlesAttempted;

        public static Shader RadGhost { get { Load(); return radGhost; } }

        public static Shader Hellfire { get { Load(); return hellfire; } }

        public static Shader HellPortal { get { Load(); return hellPortal; } }
        internal static Shader HellMatter { get { Load(); return hellMatter; } }
        internal static Shader HellSky { get { Load(); return hellSky; } }
        internal static Shader AshSurface { get { Load(); return ashSurface; } }
        internal static Shader HellInfection { get { Load(); return hellInfection; } }

        internal static GameObject PortalParticles { get { LoadParticles(); return portalParticles; } }

        internal static void Release()
        {
            ModAssets.Release(Resource, true);
            ModAssets.Release(ParticleResource, true);
            portalParticles = null; particlesAttempted = false;
            radGhost = null; hellfire = null; hellPortal = null; hellMatter = null; hellSky = null; ashSurface = null; hellInfection = null; attempted = false;
        }

        private static void LoadParticles()
        {
            if (particlesAttempted) return;
            particlesAttempted = true;
            try
            {
                AssetBundle particleBundle = ModAssets.Bundle(ParticleResource, 512 * 1024);
                portalParticles = particleBundle != null ? particleBundle.LoadAsset<GameObject>("assets/hellparticles/hellportalparticles.prefab") : null;
            }
            catch (Exception error) { Debug.LogWarning("[Spooktober] hell-particles.bundle: " + error.Message); }
            if (portalParticles == null) Debug.LogWarning("[Spooktober] Authored portal particles unavailable; using the small native ash fallback");
        }

        private static void Load()
        {
            if (attempted) return;
            attempted = true;
            try
            {
                AssetBundle bundle = ModAssets.Bundle(Resource, 512 * 1024);
                if (bundle != null)
                    foreach (Shader shader in bundle.LoadAllAssets<Shader>())
                    {
                        if (!shader.isSupported) continue;
                        if (shader.name == "Boscali/RadGhost") radGhost = shader;
                        else if (shader.name == "Boscali/Hellfire") hellfire = shader;
                        else if (shader.name == "Boscali/HellPortal") hellPortal = shader;
                        else if (shader.name == "Boscali/HellMatter") hellMatter = shader;
                        else if (shader.name == "Boscali/HellSky") hellSky = shader;
                        else if (shader.name == "Boscali/SootedWasteland") ashSurface = shader;
                        else if (shader.name == "Boscali/HellInfection") hellInfection = shader;
                    }
            }
            catch (Exception error) { Debug.LogError("[Spooktober] spooktober.bundle: " + error.Message); }
            if (radGhost == null) Debug.LogWarning("[Spooktober] Boscali/RadGhost unavailable (nomodkit/mods/boscalisummer/tools/Compile-SpooktoberAssets.ps1): rad look is embers only");
            if (hellfire == null || hellPortal == null) Debug.LogWarning("[Spooktober] Boscali/Hellfire or HellPortal unavailable: hell look is embers only");
        }
    }
}
