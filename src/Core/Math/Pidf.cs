namespace BoscaliSummer.Core.Math
{
    internal sealed class Pidf
    {
        public float Kp { get; set; }
        public float Ki { get; set; }
        public float Kd { get; set; }

        public float B { get; set; } = 1f;

        public float C { get; set; }
        public float DerivativeTau { get; set; } = 0.05f;
        public float OutMin { get; set; } = -1f;
        public float OutMax { get; set; } = 1f;

        public float MaxRate { get; set; } = float.PositiveInfinity;

        private float integral, derivative, previousDerivativeInput;
        private bool primed;

        public float Output { get; private set; }

        public float Update(float setpoint, float measurement, float dt, float feedForward = 0f)
        {
            if (dt <= 0f) return Output;
            float error = setpoint - measurement;
            float p = Kp * (B * setpoint - measurement);
            float derivativeInput = C * setpoint - measurement;
            if (primed && Kd != 0f)
            {
                float raw = (derivativeInput - previousDerivativeInput) / dt;
                float alpha = DerivativeTau > 0f ? 1f - (float)System.Math.Exp(-dt / DerivativeTau) : 1f;
                derivative += (raw - derivative) * alpha;
            }
            previousDerivativeInput = derivativeInput;

            float unsaturated = p + integral + Kd * derivative + feedForward;
            float output = Scalar.Clamp(unsaturated, OutMin, OutMax);
            if (primed && !float.IsPositiveInfinity(MaxRate)) output = Slew.Step(Output, output, MaxRate, dt);
            if (Ki != 0f)
                integral += Ki * error * dt + System.Math.Min(1f, dt / TrackingTime()) * (output - unsaturated);

            primed = true;
            Output = output;
            return output;
        }

        public void Track(float setpoint, float measurement, float applied, float feedForward = 0f)
        {
            float p = Kp * (B * setpoint - measurement);
            integral = Ki != 0f ? applied - p - feedForward : 0f;
            derivative = 0f;
            previousDerivativeInput = C * setpoint - measurement;
            Output = applied;
            primed = true;
        }

        private float TrackingTime()
        {
            float ti = Kp > 0f ? Kp / System.Math.Abs(Ki) : 1f / System.Math.Abs(Ki);
            float td = Kp > 0f ? Kd / Kp : 0f;
            float tt = td > 0f ? (float)System.Math.Sqrt(ti * td) : ti;
            return System.Math.Max(1e-3f, tt);
        }
    }
}
