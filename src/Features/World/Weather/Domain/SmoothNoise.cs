using System;

namespace BoscaliSummer.Features.Weather.Domain
{
    internal static class SmoothNoise
    {
        public const uint SaltBend = 0x1B3Du, SaltCurl = 0x2C57u, SaltMeander = 0x3E91u, SaltLobeA = 0x4A05u, SaltLobeB = 0x5D73u;

        public const uint SaltCellA = 0x6A11u, SaltCellB = 0x6A22u, SaltCellC = 0x6A33u, SaltCellSize = 0x6A44u,
            SaltStreakWidth = 0x7A10u, SaltStreakA = 0x7A21u, SaltStreakB = 0x7A32u, SaltStreakSeg = 0x7A43u, SaltRows = 0x8B15u, SaltMeso = 0x9D41u;

        public static uint Hash(int x, int z, uint salt)
        {
            unchecked
            {
                uint h = (uint)x * 0x27D4EB2Fu + (uint)z * 0x165667B1u + salt * 0x9E3779B1u;
                h ^= h >> 15; h *= 0x85EBCA6Bu;
                h ^= h >> 13; h *= 0xC2B2AE35u;
                h ^= h >> 16;
                return h;
            }
        }

        private static float Fade(float t) => t * t * t * (t * (t * 6f - 15f) + 10f);

        public static void Vec2(float u, float v, uint salt, out float a, out float b)
        {
            float fu = (float)Math.Floor(u), fv = (float)Math.Floor(v);
            int iu = (int)fu, iv = (int)fv;
            float tu = Fade(u - fu), tv = Fade(v - fv);
            uint h00 = Hash(iu, iv, salt), h10 = Hash(iu + 1, iv, salt), h01 = Hash(iu, iv + 1, salt), h11 = Hash(iu + 1, iv + 1, salt);
            const float k = 1f / 65535f;
            float a0 = (h00 & 0xFFFFu) * k, a1 = (h10 & 0xFFFFu) * k, a2 = (h01 & 0xFFFFu) * k, a3 = (h11 & 0xFFFFu) * k;
            float b0 = (h00 >> 16) * k, b1 = (h10 >> 16) * k, b2 = (h01 >> 16) * k, b3 = (h11 >> 16) * k;
            a = (a0 + (a1 - a0) * tu) + ((a2 + (a3 - a2) * tu) - (a0 + (a1 - a0) * tu)) * tv;
            b = (b0 + (b1 - b0) * tu) + ((b2 + (b3 - b2) * tu) - (b0 + (b1 - b0) * tu)) * tv;
        }
    }
}
