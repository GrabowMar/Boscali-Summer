using UnityEngine;

namespace BoscaliSummer.Core.Contracts
{
    internal interface IRenderTuning
    {
        bool IndependentSharpening { get; }
        bool OptimizeCinematicStreaks { get; }
        float SharpenStrength { get; }
        void RegisterReliefCamera(Camera camera);
        void UnregisterReliefCamera(Camera camera);
    }
}
