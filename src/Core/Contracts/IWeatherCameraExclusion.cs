using UnityEngine;

namespace BoscaliSummer.Core.Contracts
{
    internal interface IWeatherCameraExclusion
    {
        bool Contains(Camera camera);
    }
}
