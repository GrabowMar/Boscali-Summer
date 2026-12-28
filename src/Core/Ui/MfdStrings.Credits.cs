using System.Globalization;

namespace BoscaliSummer.Core.Ui;

// English credits, thanks, inspirations, and third-party attribution copy for SettingsMfdPanel.
// Keep strictly pure (zero Unity/game/Harmony imports) and TMP-glyph-safe (ASCII + · — …).
internal static partial class MfdStrings
{
    internal static class Credits
    {
        internal readonly struct CreditEntry
        {
            public readonly string Name;
            public readonly string Detail;
            public readonly string Tag;
            public readonly bool Highlight;

            public CreditEntry(string name, string detail, string tag, bool highlight = false)
            {
                Name = name;
                Detail = detail;
                Tag = tag;
                Highlight = highlight;
            }
        }

        public static string BannerTitle = "Credits & thanks";
        public static string Intro = "Thank you to everyone who helped build, test, inspire and shape Boscali Summer.";
        public static string SectionTeam = "Creator & special thanks";
        public static string SectionCode = "Contributed & adapted code";
        public static string SectionInspirations = "Inspirations & ecosystem";
        public static string SectionAssets = "Fonts, terrain data, art & audio";
        public static string SectionLicence = "Licence & notice";
        public static string LicenceBody = "Boscali Summer's own code is released under the MIT Licence (v0.2.6-0.2.10 under GPL v3). Bundled third-party components retain their original licences; full notices are embedded in BoscaliSummer.dll (THIRD-PARTY-NOTICES.txt).";
        public static string DisclaimerBody = "Unofficial fan mod. Not affiliated with, sponsored by, or endorsed by Shockfront Studios Pty Ltd. Original Nuclear Option assets and trademarks belong to Shockfront Studios Pty Ltd.";

        public static string EntriesCountText = "{0} {0:entry|entries}";
        public static string EntriesCount(int count) =>
            F(EntriesCountText, count);

        public static readonly CreditEntry[] TeamAndThanks =
        {
            new CreditEntry(
                "GrabowMar",
                "Mod creator, code, aircraft, maps, systems design and built-in Wing Command.",
                "CREATOR",
                highlight: true),
            new CreditEntry(
                "Gryphus",
                "Special thanks for code contributions, ideas and suggestions that helped shape the mod.",
                "CONTRIBUTOR",
                highlight: true),
            new CreditEntry(
                "Boscali Summer Discord",
                "Huge thanks to everyone on the Boscali Summer Discord server for playtesting, feedback and bug reports.",
                "COMMUNITY",
                highlight: true),
            new CreditEntry(
                "qweaeqew",
                "Contributed Feed Stack Fix (Boscali-Summer-Feed-Stack-Fix) for target-camera post-processing stack recovery, plus bug reports.",
                "CODE & FIXES",
                highlight: true),
            new CreditEntry(
                "nikkorap",
                "Creator of NOBlueprinter, which powered custom content loading in earlier releases of Boscali Summer.",
                "BLUEPRINTER"),
            new CreditEntry(
                "GitHub Issue Reporters",
                "Thanks to yessidor, 10086008600, stonecoldrizzler-creator, 1985keys, Jackaroo05 and everyone who reported bugs and shared ideas.",
                "BUG REPORTS"),
        };

        public static readonly CreditEntry[] ContributedCode =
        {
            new CreditEntry(
                "KuanMi \u00b7 UnityRHI / UnityDLSSNR",
                "D3D12 command-stream bridge, DLSS Super Resolution / DLAA (Transformer), DLSS 5 Neural Rendering and Frame Generation (UnityRHI, D3D12HeapHook, C# bridge and HLSL input shaders).",
                "MIT"),
            new CreditEntry(
                "NVIDIA \u00b7 NVRHI, NRI & NGX",
                "NVIDIA Rendering Interface (MIT) and NVIDIA NGX / DLSS Super Resolution and Frame Generation runtimes, with Microsoft DirectX-Headers (MIT).",
                "MIT / SDK"),
            new CreditEntry(
                "Alex K. (SanielX) \u00b7 Hollow-TerrainSystem",
                "GPU quadtree terrain culling compute shader, patch vertex seam snapping, height/normal sampling and triplanar shading technique.",
                "MIT"),
            new CreditEntry(
                "toadstorm \u00b7 RainyGlassShader",
                "Canopy rain droplet strike/erosion and dual-rest-field rivulet flow shader algorithm and masks (CanopyRain.shader).",
                "LGPL-2.1"),
            new CreditEntry(
                "Anthony Ibrahim \u00b7 VolumetricCloudsCS1",
                "3D Perlin-Worley volumetric cloud noise generator adapted in CloudNoise3D.cs.",
                "MIT"),
            new CreditEntry(
                "brogli \u00b7 URP ShaderGraph Ice Shader",
                "Parallax cracked-ice loop and ice/snow textures ported to MapIce.shader.",
                "MIT"),
            new CreditEntry(
                "mob-sakai \u00b7 UIEffect",
                "Rect-space vertex colour gradient adapted in AvSurfaceGradient.cs and single-material UI shader packing technique.",
                "MIT"),
            new CreditEntry(
                "SimonDarksideJ \u00b7 Unity UI Toolkit Extensions",
                "StepProgressBar state and progress fill logic adapted in AvStepProgress.cs, plus Unity-UI-Extensions mesh modifier techniques.",
                "BSD-3"),
            new CreditEntry(
                "Ivan Murzak \u00b7 Unity-AI-ParticleSystem",
                "Particle authoring tool credited for Hell encounter presets.",
                "MIT"),
            new CreditEntry(
                "cloveric \u00b7 claude-drawing-skill",
                "Height-to-normal texture generation helper adapted in map kit texture build tools.",
                "MIT"),
            new CreditEntry(
                "Unity Technologies \u00b7 TextMesh Pro",
                "Distance-field shader stages and includes adapted for cockpit visor glitch text (NOA_TMP_VisorGlitchSDF).",
                "COMPANION"),
        };

        public static readonly CreditEntry[] Inspirations =
        {
            new CreditEntry(
                "Shockfront Studios \u00b7 Nuclear Option",
                "The game, aircraft, world, audio and lore that inspired Boscali Summer.",
                "BASE GAME",
                highlight: true),
            new CreditEntry(
                "BepInEx, HarmonyX & Mirage",
                "Plugin loader, runtime patching framework, BepInEx.AssemblyPublicizer and the Mirage multiplayer stack.",
                "FRAMEWORK"),
            new CreditEntry(
                "Crest Ocean System",
                "Design inspiration for the single-pass dynamic ocean shader with weather synergy (Ocean.shader).",
                "INSPIRATION"),
            new CreditEntry(
                "AMD FidelityFX RCAS",
                "Contrast-adaptive sharpening design used in the post-DLSS sharpening pass.",
                "INSPIRATION"),
            new CreditEntry(
                "Glasstone & Dolan / bombcalc",
                "The Effects of Nuclear Weapons and bombcalc / Ground Zero scaling for the SA-74N physics model.",
                "REFERENCE"),
            new CreditEntry(
                "Nuclear Option Modding Community",
                "Interoperability with fellow Nuclear Option mod UIPlus.",
                "INTEROP"),
            new CreditEntry(
                "AI & Authoring Tooling",
                "Claude, Codex / OpenAI, Antigravity / Gemini, Blender, Meshy and ElevenLabs assisted with code, debugging, docs, models and audio.",
                "TOOLS"),
        };

        public static readonly CreditEntry[] AssetsAndAudio =
        {
            new CreditEntry(
                "Typography & Icons",
                "Rajdhani (Indian Type Foundry, OFL 1.1), JetBrains Mono (JetBrains Mono Authors, OFL 1.1), Barlow Condensed (Barlow Authors, OFL 1.1) and Tabler Icons (Pawel Kuna, MIT; runtime uses original NOA icons).",
                "OFL / MIT"),
            new CreditEntry(
                "Copernicus DEM GLO-30",
                "Map ground relief derived in part from Copernicus DEM GLO-30, (c) DLR e.V. 2010-2014 and (c) Airbus Defence and Space GmbH 2014-2018 (EU / ESA).",
                "ELEVATION"),
            new CreditEntry(
                "Poly Haven",
                "Photographic PBR surface maps for modular fortified bases (concrete, metal plate, asphalt, rust, rock and grass).",
                "CC0 1.0"),
            new CreditEntry(
                "Free Creature Rig Project",
                "Kaiju creature artwork credit (CGTrader).",
                "ARTWORK"),
            new CreditEntry(
                "CC0 Audio Authors (Freesound & OpenGameArt)",
                "Thanks to Stereo Surgeon, aust_paul, IENBA, davidbain, greyfeather, ReadeOnly, JovianSounds, takareads, SuddenDice, Mediasaur, bart and egomassive for public-domain recordings.",
                "CC0"),
        };
    }
}
