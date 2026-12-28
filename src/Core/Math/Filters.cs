namespace BoscaliSummer.Core.Math;

/// <summary>
/// Low-pass filter that smooths a noisy reading with a time constant in seconds; the first sample passes straight through,
/// and AI flight uses it on bank rate.
/// </summary>
internal struct FirstOrder
{
    public float Value;
    public bool Primed;

    public float Update(float input, float tau, float dt)
    {
        if (!Primed || tau <= 0f)
        {
            Value = input;
            Primed = true;
            return Value;
        }
        Value += (input - Value) * (1f - (float)System.Math.Exp(-dt / tau));
        return Value;
    }

    public void Reset(float value)
    {
        Value = value;
        Primed = true;
    }
}

internal struct Persistence
{
    public float Elapsed;

    public bool Update(bool condition, float seconds, float dt)
    {
        Elapsed = condition ? Elapsed + dt : 0f;
        return condition && Elapsed >= seconds - 1e-6f;
    }
}

internal static class Slew
{
    public static float Step(float current, float target, float rate, float dt)
    {
        float max = rate * dt;
        return current + Scalar.Clamp(target - current, -max, max);
    }
}
