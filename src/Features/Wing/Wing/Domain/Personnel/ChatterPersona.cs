using System;

namespace BoscaliSummer.Features.Wing.Domain.Personnel
{
    internal enum ChatterPersona { Veteran, Rookie, Hothead, Ice, Joker, Book }

    internal static class ChatterPersonas
    {
        public const int Count = 6;
        private static readonly string[] Keys = { "veteran", "rookie", "hothead", "ice", "joker", "book" };

        public static string Key(ChatterPersona persona) => Keys[Math.Max(0, Math.Min(Count - 1, (int)persona))];

        public static ChatterPersona Parse(string name)
        {
            switch ((name ?? "").Trim().ToLowerInvariant())
            {
                case "professional": return ChatterPersona.Veteran;
                case "aggressive": return ChatterPersona.Hothead;
                case "calm": return ChatterPersona.Ice;
                case "dry": return ChatterPersona.Joker;
            }
            return Enum.TryParse(name, true, out ChatterPersona parsed) && Enum.IsDefined(typeof(ChatterPersona), parsed) ? parsed : ChatterPersona.Veteran;
        }
    }
}
