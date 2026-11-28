using UnityEngine;

namespace BoscaliSummer.Core.Contracts
{
    internal interface ICloudVolumeView
    {
        byte[] GetNoise(out int size);

        bool HasResolved(Camera camera);
    }
}
