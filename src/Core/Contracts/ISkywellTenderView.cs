using UnityEngine;

namespace BoscaliSummer.Core.Contracts
{
    internal interface ISkywellTenderView
    {
        string TenderState(Aircraft tanker);

        bool TryGetPosition(Aircraft tanker, out Vector3 position);
    }
}
