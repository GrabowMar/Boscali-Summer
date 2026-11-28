using System;

namespace BoscaliSummer.Features.Maps.Domain
{
    internal struct SceneryRecord
    {
        public const int Size = 20;

        public float x, y, z, scale;
        public byte kind, variant;

        public ushort yaw;

        public float YawDegrees => yaw * (360f / 65536f);

        public static int Count(byte[] bytes) => bytes == null ? 0 : bytes.Length / Size;

        public static SceneryRecord Read(byte[] bytes, int index)
        {
            int at = index * Size;
            return new SceneryRecord
            {
                x = BitConverter.ToSingle(bytes, at),
                y = BitConverter.ToSingle(bytes, at + 4),
                z = BitConverter.ToSingle(bytes, at + 8),
                scale = BitConverter.ToSingle(bytes, at + 12),
                kind = bytes[at + 16],
                variant = bytes[at + 17],
                yaw = BitConverter.ToUInt16(bytes, at + 18),
            };
        }
    }
}
