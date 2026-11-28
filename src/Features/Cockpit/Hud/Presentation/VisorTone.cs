using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;

namespace BoscaliSummer.Features.Hud.Presentation
{
    internal static class VisorTone
    {
        public const int Steps = 3;

        public static int Step(float flash) => flash <= 0f ? 0 : Mathf.Clamp(Mathf.RoundToInt(flash * Steps), 1, Steps);

        public static Color Ink(Color baseInk, FlashKind kind, int step)
        {
            if (step <= 0 || kind == FlashKind.None) return baseInk;
            float k = step / (float)Steps;
            return kind == FlashKind.Warning
                ? Color.Lerp(baseInk, VanillaHudStyle.Colours.Alert, k)
                : Color.Lerp(baseInk, Color.white, 0.85f * k);
        }

        public static float Alpha(float baseAlpha, int step) => baseAlpha + (1f - baseAlpha) * (step / (float)Steps);
    }
}
