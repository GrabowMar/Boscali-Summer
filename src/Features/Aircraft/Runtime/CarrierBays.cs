using BoscaliSummer.Core.State;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Shared carrier-bay component contract implemented by airborne carriers (KY-44 Groza's
/// <see cref="MegaplaneBay"/> and SB-91 Needletail's Sb91Systems) so the single
/// <see cref="ICarrierBayCapabilityPort"/> adapter dispatches to whichever carrier the local player flies.
/// </summary>
internal interface ICarrierBay
{
    bool TryReadBay(out CarrierBayStatus status);
    void RequestBay(CarrierBayAction action);
    int OpenDockSlots();
    bool CanDockAircraft(Aircraft fighter);
    bool DockAircraft(Aircraft fighter);
}

internal sealed class CarrierBayCapabilityAdapter : ICarrierBayCapabilityPort
{
    private static bool TryLocal(out ICarrierBay bay)
    {
        bay = null;
        if (!GameManager.GetLocalAircraft(out Aircraft carrier) || carrier == null || carrier.disabled)
            return false;
        if (!carrier.TryGetComponent(out bay) || bay == null)
            return false;
        return !(bay is Behaviour b) || b.enabled;
    }

    public bool TryRead(out CarrierBayStatus status)
    {
        if (TryLocal(out ICarrierBay bay)) return bay.TryReadBay(out status);
        status = default;
        return false;
    }

    public void Request(CarrierBayAction action)
    {
        if (TryLocal(out ICarrierBay bay)) bay.RequestBay(action);
    }

    public int OpenDockSlots() => TryLocal(out ICarrierBay bay) ? bay.OpenDockSlots() : 0;

    public bool CanDockAircraft(Aircraft fighter) =>
        fighter != null && TryLocal(out ICarrierBay bay) && bay.CanDockAircraft(fighter);

    public bool DockAircraft(Aircraft fighter) =>
        fighter != null && TryLocal(out ICarrierBay bay) && bay.DockAircraft(fighter);
}
