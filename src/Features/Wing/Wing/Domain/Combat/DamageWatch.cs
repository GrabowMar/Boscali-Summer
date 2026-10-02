using BoscaliSummer.Core.Math;
namespace BoscaliSummer.Features.Wing.Domain.Combat
{
    internal sealed class DamageWatch
    {
        public static float DamagedAt = 0.85f, ClearAt = 0.90f;

        private int baseline;

        public float Hull { get; private set; } = 1f;
        public bool Damaged { get; private set; }

        public bool Update(float healthSum, int parts, bool detached)
        {
            if (parts > baseline) baseline = parts;
            Hull = baseline > 0 ? Scalar.Clamp01(healthSum / baseline) : 1f;
            if (Damaged)
            {
                if (!detached && Hull >= ClearAt) Damaged = false;
                return false;
            }
            if (!detached && Hull > DamagedAt) return false;
            Damaged = true;
            return true;
        }
    }

    internal struct WinchesterLatch
    {
        public bool Latched;

        public bool Update(bool dry, bool inFormation)
        {
            if (!dry)
            {
                Latched = false;
                return false;
            }
            if (Latched) return false;
            Latched = true;
            return inFormation;
        }
    }
}
