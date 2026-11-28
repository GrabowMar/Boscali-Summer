using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Features.Hud.Domain
{
    internal static class ArRules
    {
        public const float PathStepS = 0.5f;
        public const int PathSamples = 16;

        public const float ManoeuvreG = 3f;

        public const float DomeReach = 1.35f;
        public const int DomeMax = 4, DomeLevels = 5, DomeSegments = 32, DomeStruts = 8;

        public const float ObjectiveMinM = 2000f;

        public const float SpinS = 0.35f, SpinFadeS = 0.12f, SpinStartPx = 64f, SpinGapPx = 6f;

        public const float GlitchS = 0.28f, GlitchGapS = 0.6f, GlitchJitterPx = 5f;
        public const int GlitchBars = 4;
        private const float G = 9.81f;

        public static void Predict(float vx, float vy, float vz, float wx, float wy, float wz, float step, int count, float[] xyz)
        {
            float rate = (float)Math.Sqrt(wx * wx + wy * wy + wz * wz), angle = rate * step;
            float kx = 0f, ky = 0f, kz = 0f, cos = 1f, sin = 0f;
            if (angle > 1e-5f)
            {
                kx = wx / rate; ky = wy / rate; kz = wz / rate;
                cos = (float)Math.Cos(angle); sin = (float)Math.Sin(angle);
            }
            float px = 0f, py = 0f, pz = 0f;
            for (int i = 0; i < count; i++)
            {
                float dot = kx * vx + ky * vy + kz * vz;
                float nx = vx * cos + (ky * vz - kz * vy) * sin + kx * dot * (1f - cos);
                float ny = vy * cos + (kz * vx - kx * vz) * sin + ky * dot * (1f - cos);
                float nz = vz * cos + (kx * vy - ky * vx) * sin + kz * dot * (1f - cos);
                px += (vx + nx) * 0.5f * step; py += (vy + ny) * 0.5f * step; pz += (vz + nz) * 0.5f * step;
                vx = nx; vy = ny; vz = nz;
                xyz[i * 3] = px; xyz[i * 3 + 1] = py; xyz[i * 3 + 2] = pz;
            }
        }

        public static void TurnRate(float ax, float ay, float az, float bx, float by, float bz, float dt, out float wx, out float wy, out float wz)
        {
            wx = wy = wz = 0f;
            float cx = ay * bz - az * by, cy = az * bx - ax * bz, cz = ax * by - ay * bx;
            float cross = (float)Math.Sqrt(cx * cx + cy * cy + cz * cz), dot = ax * bx + ay * by + az * bz;
            if (!(dt > 1e-4f) || cross < 1e-6f || dot <= 0f) return;
            float perSecond = (float)Math.Atan2(cross, dot) / dt / cross;
            wx = cx * perSecond; wy = cy * perSecond; wz = cz * perSecond;
        }

        public static float PullG(float speed, float wx, float wy, float wz) => speed * (float)Math.Sqrt(wx * wx + wy * wy + wz * wz) / G;

        public static bool ShowPath(float collisionS, bool gearDown, float pullG) => (!float.IsNaN(collisionS) && !gearDown) || pullG >= ManoeuvreG;

        public static bool IsDome(AirDefenceKind kind) => kind == AirDefenceKind.RadarSam || kind == AirDefenceKind.IrSam || kind == AirDefenceKind.Unknown;

        public static bool DomeNear(float distance, float maxRange) => maxRange > 0f && distance < maxRange * DomeReach;

        public static void Level(float maxRange, float minAltitude, float maxAltitude, int level, out float height, out float radius)
        {
            float floor = Math.Max(0f, Math.Min(minAltitude, maxAltitude));
            height = floor + (maxAltitude - floor) * level / (DomeLevels - 1);
            radius = AirDefenceRing.EffectiveRadius(maxRange, minAltitude, maxAltitude, Math.Min(height, maxAltitude));
        }

        public static bool HomeWanted(bool joker, bool bingo, DamageFlags damage, int enginesOut, float detached) =>
            joker || bingo || damage != DamageFlags.None || enginesOut > 0 || detached > 0.02f;

        public static bool IsHit(in DamageState before, in DamageState now) =>
            (now.Flags & ~before.Flags) != 0 || now.EnginesOut > before.EnginesOut || now.DetachedRatio > before.DetachedRatio + 0.005f;

        public static bool Spin(float age, bool calm, out float close, out float angleDeg, out float alpha)
        {
            close = 1f; angleDeg = 0f; alpha = 0f;
            if (age < 0f || age > SpinS + SpinFadeS) return false;
            float e = calm ? 1f : BackOut(Math.Min(1f, age / SpinS));
            close = e;
            angleDeg = 90f * (1f - e);
            alpha = age < SpinS ? 1f : 1f - (age - SpinS) / SpinFadeS;
            return true;
        }

        public static float SpinRadius(float close, float boxHalf) => SpinStartPx + (boxHalf + SpinGapPx - SpinStartPx) * close;

        public static float BackOut(float t)
        {
            const float c1 = 1f, c3 = c1 + 1f;
            float u = t - 1f;
            return 1f + c3 * u * u * u + c1 * u * u;
        }

        public static float Jitter(float age, int seed)
        {
            if (age < 0f || age >= GlitchS) return 0f;
            return Noise(seed, (int)(age * 30f)) * GlitchJitterPx * (1f - age / GlitchS);
        }

        public static void Bar(int seed, int index, out float share, out float thickness)
        {
            share = 0.5f + 0.45f * Noise(seed, 101 + index);
            thickness = 2f + 2f * (1f + Noise(seed, 211 + index));
        }

        public static float Noise(int seed, int n)
        {
            unchecked
            {
                uint h = (uint)seed * 0x9E3779B1u ^ (uint)n * 0x85EBCA77u;
                h ^= h >> 15; h *= 0x2C1B3C6Du; h ^= h >> 12; h *= 0x297A2D39u; h ^= h >> 15;
                return (h & 0xFFFFFF) / (float)0x7FFFFF - 1f;
            }
        }
    }
}
