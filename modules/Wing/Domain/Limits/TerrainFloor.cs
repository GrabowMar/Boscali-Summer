using System;

namespace BoscaliSummer.Modules.Wing.Domain
{
    internal sealed class TerrainFloor
    {
        public static float FallRate = 15f;

        public float Value { get; private set; } = float.NaN;

        public float Update(float raw, float dt)
        {
            if (float.IsNaN(raw)) return Value;
            if (float.IsNaN(Value) || raw >= Value) Value = raw;
            else Value = Math.Max(raw, Value - FallRate * Math.Max(0f, dt));
            return Value;
        }
    }
}
