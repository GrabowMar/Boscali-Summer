using System;

namespace BoscaliSummer.Core.Flight.Limits
{
    internal sealed class TerrainFloor
    {
        public static float FallRate = 15f;

        public float Value { get; private set; } = float.NaN;

        public float Update(float raw, float dt)
        {
            if (float.IsNaN(raw)) return Value;
            if (float.IsNaN(Value) || raw >= Value) Value = raw;
            else Value = System.Math.Max(raw, Value - FallRate * System.Math.Max(0f, dt));
            return Value;
        }
    }
}
