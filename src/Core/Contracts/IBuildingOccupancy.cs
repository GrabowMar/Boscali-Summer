using UnityEngine;

namespace BoscaliSummer.Core.Contracts
{
    internal interface IBuildingOccupancy
    {
        bool IsOccupied(GameObject shell);
    }
}
