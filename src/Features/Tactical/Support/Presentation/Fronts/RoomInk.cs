using UnityEngine;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Presentation.Fronts
{
    internal static class RoomInk
    {
        public static readonly Color Plate = Rgb(0x0A1428, 0.97f), Bezel = Rgb(0x4F86C6), Engrave = Rgb(0xEAF1FF), Telemetry = Rgb(0xFFB547),
            ConsoleBody = Rgb(0x050A18, 0.93f), Ice = Rgb(0x6CC8FF), Steel = Rgb(0x9DB4D3);

        public static readonly Color Crt = Rgb(0x04101A, 0.97f), CrtBar = Rgb(0x07202B, 0.98f), Phosphor = Rgb(0x22E6FF), PhosphorDim = Rgb(0x7FB3C4),
            PhosphorInk = Rgb(0xD8F7FF), Trace = Rgb(0xFF5A4F), Hop = Rgb(0xFF3DF2);

        public static readonly Color Typewriter = Rgb(0x221C12), Grease = Rgb(0xE5483C), Khaki = Rgb(0x7B7251),
            Board = Rgb(0x16170F, 0.93f), Gold = Rgb(0xE9C46A), OliveGlass = Rgb(0x1E2014, 0.96f), FieldInk = Rgb(0xEFE6CF), BoardInk = Rgb(0xA89F78);

        // SPACE payload/threat semantic inks and dark label backing plate for 4.5:1 map readability.
        public static readonly Color RadarInk = Rgb(0x38BDF8), OpticalInk = Rgb(0x34D399), KineticInk = Rgb(0xFBBF24),
            AsatInk = Rgb(0xFF4D4D), CorridorInk = Rgb(0xA78BFA), TagPlate = Rgb(0x060D1A, 0.90f);

        // SPACE map overlay: held-airbase pad ring, own-pad keep-out ring, dark (unlinked) satellites and pads.
        public static readonly Color PadRing = Rgb(0x5BE37D), KeepOut = Rgb(0xFF5A4F), DarkSat = Rgb(0x8FA3BF);

        public static Color ForKind(BirdKind kind) => kind switch
        {
            BirdKind.Optical => OpticalInk,
            BirdKind.Radar => RadarInk,
            _ => KineticInk
        };

        public static Color Rgba(float r, float g, float b, float a) => new Color(r, g, b, a);

        public static Color Rgb(uint rgb, float a = 1f) =>
            new Color(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, a);
    }
}
