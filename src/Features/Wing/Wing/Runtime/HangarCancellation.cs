using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Wing.Domain.Economy;

namespace BoscaliSummer.Features.Wing.Runtime
{
    // The game's delayed door sequence survives a Wing unload and cannot be cancelled.
    // Its hangar stays unavailable until that one aircraft leaves. Observe the result
    // on the owning hangar so an unrelated mission cannot settle the old receipt.
    internal sealed class HangarCancellation : MonoBehaviour
    {
        private Hangar source;
        private GameObject before;
        private WingLedger.Charge charge;

        internal static Aircraft Delivery(Hangar hangar, GameObject previous)
        {
            if (hangar == null) return null;
            GameObject current = hangar.spawnedObject;
            return current != null && !ReferenceEquals(current, previous) ? current.GetComponent<Aircraft>() : null;
        }

        internal static void Watch(Hangar source, GameObject before, WingLedger.Charge charge)
        {
            if (source == null) return;
            var watch = source.gameObject.AddComponent<HangarCancellation>();
            watch.source = source;
            watch.before = before;
            watch.charge = charge;
        }

        private void Update()
        {
            if (source != null && charge.Hq != null && GameAccess.IsServer())
            {
                Aircraft delivery = Delivery(source, before);
                if (delivery != null) WingLedger.LateDelivery(charge, delivery);
                else if (!source.Available && source.IsFunctional()) return;
            }
            Destroy(this);
        }

        private void OnDestroy() => WingLedger.HangarClosed(charge);
    }
}
