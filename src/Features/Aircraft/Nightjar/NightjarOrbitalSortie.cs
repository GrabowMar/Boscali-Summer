using BoscaliSummer.Core.Contracts;
using UnityEngine;

namespace BoscaliSummer.Features.Nightjar
{
    internal sealed class NightjarOrbitalSortie : MonoBehaviour, IOrbitalSortie
    {
        public bool BoosterFitted => NightjarBooster.IsFitted(GetComponent<Aircraft>());
    }
}
