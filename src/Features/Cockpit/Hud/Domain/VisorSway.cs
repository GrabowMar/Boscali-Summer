using System;

namespace BoscaliSummer.Features.Hud.Domain
{
    internal struct VisorSway
    {
        public const float MaxUnits = 4f;

        public const float FullRate = 80f;

        public const float EaseRate = 6f;

        public const float CutDegrees = 6f;

        public const float MaxStep = 0.25f;
        private const float MinStep = 1e-4f;

        public float X, Y;

        public void Reset() { X = Y = 0f; }

        public void Step(float dt, float yawDeg, float pitchUpDeg)
        {
            if (!(dt > MinStep)) return;
            float turned = yawDeg * yawDeg + pitchUpDeg * pitchUpDeg;
            if (dt > MaxStep || !(turned <= CutDegrees * CutDegrees)) { Reset(); return; }
            float ease = 1f - MathF.Exp(-EaseRate * dt), perRate = MaxUnits / (FullRate * dt);
            X += (Clamp(-yawDeg * perRate) - X) * ease;
            Y += (Clamp(-pitchUpDeg * perRate) - Y) * ease;
        }

        private static float Clamp(float units) => units < -MaxUnits ? -MaxUnits : units > MaxUnits ? MaxUnits : units;

        public static int Pixels(float units, float pixelsPerUnit) => (int)MathF.Round(units * pixelsPerUnit, MidpointRounding.AwayFromZero);
    }
}
