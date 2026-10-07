using System.Globalization;
using UnityEngine;

namespace BoscaliSummer.Features.Vanguard.Domain
{
    internal static class TorchProfile
    {
        public const float BurnSeconds = 30f;
        public const float RampIn = .3f, RampOut = .4f;
        public const float Accel = 1.8f * 9.81f;
        public const float Steer = .12f;
        public const float HoldGrace = .15f;
        public const float ReplayInterval = .5f;
        public const float ReplayHold = .65f;
        public const float BottleLength = 3.2f;
        public const float FuelKg = 320f;
        public const float EmptyKg = 60f;
        public const float Cost = .08f;
        public const float IrIntensity = 3f;
        public const float DustAgl = 20f;
        public const float CasingLife = 20f;
        public const string Channel = "vg.torch";

        public static float FuelRate => FuelKg / BurnSeconds;

        public static float Throttle(float current, bool held, float dt) =>
            Mathf.MoveTowards(current, held ? 1f : 0f, dt / (held ? RampIn : RampOut));

        public static float Burn(float fuel, float throttle, float dt) => Mathf.Min(fuel, FuelRate * throttle * dt);

        public static float SecondsLeft(float fuel) => Mathf.Max(0f, fuel) / FuelRate;

        public static float Force(float aircraftMass, int lit, float throttle) => lit <= 0 ? 0f : Accel * aircraftMass * Mathf.Clamp01(throttle) / lit;

        public static string Words(float left) => "FUEL " + left.ToString("0.0", CultureInfo.InvariantCulture) + " S";

        public static string Detail(float throttle, int lit) =>
            lit + (lit == 1 ? " BOTTLE" : " BOTTLES") + " - THRUST " + Mathf.RoundToInt(throttle * 100f) + "%";
    }
}
