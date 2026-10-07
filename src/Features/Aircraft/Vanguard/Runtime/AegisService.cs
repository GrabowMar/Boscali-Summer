using UnityEngine;
using BoscaliSummer.Core.Lifecycle;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal sealed class AegisService : MonoBehaviour, ISceneService
    {
        public void ResetForScene()
        {
            VanguardRegistry.Clear();
            VanguardFlight.HawcxGlowing.Clear();
            DroneOrders.Clear();
            DroneRoster.Clear();
            AegisTrigger.Clear();
        }
    }
}
