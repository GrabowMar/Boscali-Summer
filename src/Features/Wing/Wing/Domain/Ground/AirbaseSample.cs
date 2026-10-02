using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Wing.Domain.Ground
{
    internal struct WingPose
    {
        public Vec3 Pos, Fwd;

        public WingPose(Vec3 pos, Vec3 fwd)
        {
            Pos = pos;
            Fwd = fwd;
        }
    }

    internal sealed class RunwaySample
    {
        public int Index;
        public Vec3 Start, End;
        public float Width, Length;
        public bool Reversable, Takeoff, Landing, Arrestor, SkiJump;
        public WingPose[] Entries = System.Array.Empty<WingPose>(), Exits = System.Array.Empty<WingPose>();

        public Vec3 Direction(bool reverse) => ((reverse ? Start - End : End - Start).Horizontal).Normalized;

        public bool Contains(Vec3 p, float margin)
        {
            Vec3 dir = Direction(false), d = (p - Start).Horizontal;
            float along = Vec3.Dot(d, dir);
            return along >= -margin && along <= Length + margin && (d - dir * along).Length < 0.5f * Width + margin;
        }
    }

    internal sealed class HangarSample
    {
        public int Index;
        public WingPose Spawn;
        public bool Available, CarrierDoors;
        public string[] Types = System.Array.Empty<string>();
    }

    internal sealed class AirbaseSample
    {
        public string Name;
        public Vec3 Center;
        public float Radius;
        public bool Attached;
        public RunwaySample[] Runways = System.Array.Empty<RunwaySample>();
        public Vec3[][] Roads = System.Array.Empty<Vec3[]>();
        public HangarSample[] Hangars = System.Array.Empty<HangarSample>();
        public WingPose[] ServicePoints = System.Array.Empty<WingPose>(), Pads = System.Array.Empty<WingPose>();
    }
}
