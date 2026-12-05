namespace BoscaliSummer.Features.UrbanCombat.Domain
{
    internal enum SoldierPose : byte
    {
        StandAim = 0,
        KneelAim = 1,
        Prone = 2,
        RunA = 3,
        RunB = 4,
        Down = 5
    }

    internal readonly struct PoseSpec
    {
        public readonly float BodyPitch;
        public readonly float TorsoLean;
        public readonly float HipL;
        public readonly float KneeL;
        public readonly float HipR;
        public readonly float KneeR;
        public readonly float ShoulderL;
        public readonly float ElbowL;
        public readonly float ShoulderR;
        public readonly float ElbowR;
        public readonly bool RifleShouldered;

        public PoseSpec(
            float bodyPitch,
            float torsoLean,
            float hipL,
            float kneeL,
            float hipR,
            float kneeR,
            float shoulderL,
            float elbowL,
            float shoulderR,
            float elbowR,
            bool rifleShouldered)
        {
            BodyPitch = bodyPitch;
            TorsoLean = torsoLean;
            HipL = hipL;
            KneeL = kneeL;
            HipR = hipR;
            KneeR = kneeR;
            ShoulderL = shoulderL;
            ElbowL = elbowL;
            ShoulderR = shoulderR;
            ElbowR = elbowR;
            RifleShouldered = rifleShouldered;
        }
    }

    internal static class SoldierPoseTable
    {
        public const int Count = 6;

        private static readonly PoseSpec[] Poses =
        {
            new PoseSpec(  0f,  8f,  10f,   5f,  -8f,   8f,  80f, 30f,  60f, 100f, true),
            new PoseSpec(  0f, 10f,  90f,  90f,  10f, 100f,  80f, 30f,  60f, 100f, true),
            new PoseSpec( 90f,  0f,   0f,   0f,   0f,  10f, 160f, 60f, 150f,  80f, true),
            new PoseSpec(  0f, 18f,  35f,  20f, -25f,  60f,  40f, 70f,  30f,  90f, false),
            new PoseSpec(  0f, 18f, -25f,  60f,  35f,  20f,  40f, 70f,  30f,  90f, false),
            new PoseSpec(-90f,  0f,  15f,  10f,  -5f,  25f, 100f, 10f,  70f,  20f, false)
        };

        public static PoseSpec Get(SoldierPose pose)
        {
            int idx = (int)pose;
            if (idx < 0 || idx >= Count) idx = 0;
            return Poses[idx];
        }
    }
}
