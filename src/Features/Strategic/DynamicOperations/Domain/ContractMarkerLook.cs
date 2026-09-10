namespace BoscaliSummer.Features.DynamicOperations.Domain
{
    internal static class ContractMarkerLook
    {
        public const float LabelSeparation = 50f;

        public const float LabelLerp = 0.2f;
        public const float NudgeSpeedX = 1000f;
        public const float NudgeSpeedY = 300f;
        public const float NudgeDecay = 0.8f;

        public static void Step(ref float offsetX, ref float offsetY, float dx, float dy, float deltaTime)
        {
            offsetX *= NudgeDecay;
            offsetY *= NudgeDecay;
            if (!(dx * dx + dy * dy < LabelSeparation * LabelSeparation)) return;
            if (dy < 0.1f) dy += 5f;
            float length = (float)System.Math.Sqrt(dx * dx + dy * dy);
            if (length <= 0.0001f) return;
            float scale = deltaTime / length;
            offsetX -= dx * scale * NudgeSpeedX;
            offsetY -= dy * scale * NudgeSpeedY;
        }

        public static float Glide(float current, float target) => current + (target - current) * LabelLerp;
    }
}
