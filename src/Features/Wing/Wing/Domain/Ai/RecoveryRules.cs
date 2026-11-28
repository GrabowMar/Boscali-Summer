using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Wing.Domain.Ai
{
    internal static class RefitTimer
    {
        public static float BaseSeconds = 30f, FuelSeconds = 60f, AmmoSeconds = 60f;

        public static float Seconds(float fuelRemaining, float ammoRemaining) =>
            BaseSeconds + FuelSeconds * (1f - Scalar.Clamp01(fuelRemaining)) + AmmoSeconds * (1f - Scalar.Clamp01(ammoRemaining));
    }

    internal sealed class BingoMonitor
    {
        public static float RateTau = 60f, ReserveFraction = 0.1f, ClearMargin = 0.05f, MinSpeed = 50f, JokerMargin = 0.15f;

        private float lastFuel = float.NaN, rate = float.NaN, need;

        public bool Bingo { get; private set; }

        public bool Joker { get; private set; }

        public bool JokerNow { get; private set; }

        public float SecondsToBingo => float.IsNaN(rate) || rate <= 0f ? float.PositiveInfinity : (lastFuel - need) / rate;

        public bool Update(float fuel, float distanceToField, float cruiseSpeed, float dt, bool afterburner = false)
        {
            JokerNow = false;
            if (!float.IsNaN(lastFuel) && dt > 0f && !afterburner)
            {
                float instant = Math.Max(0f, (lastFuel - fuel) / dt);
                rate = float.IsNaN(rate) ? instant : rate + (instant - rate) * Math.Min(1f, dt / RateTau);
            }
            lastFuel = fuel;
            if (float.IsNaN(rate) || rate <= 0f) return false;
            float needed = rate * distanceToField / Math.Max(cruiseSpeed, MinSpeed) + ReserveFraction;
            need = needed;
            if (Joker && fuel > needed + JokerMargin + ClearMargin) Joker = false;
            if (!Joker && fuel < needed + JokerMargin)
            {
                Joker = true;
                JokerNow = fuel >= needed;
            }
            if (Bingo && fuel > needed + ClearMargin) Bingo = false;
            if (Bingo || fuel >= needed) return false;
            Bingo = true;
            return true;
        }
    }
}
