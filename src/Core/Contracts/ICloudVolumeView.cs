using UnityEngine;

namespace BoscaliSummer.Core.Contracts
{
    // The weather clouds' light this frame, as their shader receives it.
    internal struct CloudLight
    {
        public Vector3 Sun;
        public Color SunColor, Ambient, Ground, Fog;
        public float Extinction;
    }

    internal interface ICloudVolumeView
    {
        byte[] GetNoise(out int size);

        bool HasResolved(Camera camera);

        bool TryGetLight(out CloudLight light);
    }
}
