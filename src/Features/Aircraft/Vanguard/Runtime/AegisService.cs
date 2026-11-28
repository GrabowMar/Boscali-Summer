using UnityEngine;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Vanguard.Runtime;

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
            VanguardStats.Clear();
            AegisTrigger.Clear();
        }
    }
}
