using UnityEngine;

namespace BoscaliSummer.Core.Contracts
{
    internal interface IFireVisuals
    {
        void ShowFire(GlobalPosition at, float remainingLifetime, float fullLifetime, bool forest, float clusterScale);

        void ShowRuin(GlobalPosition at, Vector2 halfExtents, float ageSeconds);
    }
}
