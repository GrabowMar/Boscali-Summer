using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Core.Ui
{
    internal static class LeftHudStack
    {
        public const float Left = HudZones.Margin, Width = HudZones.WideLog, Inset = 12f, HeaderSize = HudType.Label, BodySize = HudType.Body;
        public static float LogBottom, CommsBottom;

        public static float NativeFeedBottomPx;

        public static float BootAlpha = 1f;

        public static float ShiftX, ShiftY;
        public static bool TearLeft;
        public static TMP_FontAsset Font;
        public static Material FontMaterial;

        public static float CommsTop => HudZones.CommsTop(LogBottom);
        public static float CueTop => HudZones.CueTop(Mathf.Max(LogBottom, CommsBottom));
    }
}
