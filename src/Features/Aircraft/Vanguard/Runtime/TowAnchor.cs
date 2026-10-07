using UnityEngine;
using BoscaliSummer.Features.Vanguard.Presentation;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal sealed class TowAnchor : MonoBehaviour
    {
        private const float MaxExit = 30f;
        private static readonly Vector3 Belly = new Vector3(0f, -0.8f, -1.5f);
        private Vector3 exitLocal = Belly;
        private bool bound;
        private Missile decoy;

        public static void Capture(Missile decoy)
        {
            if (decoy == null || decoy.GetComponent<TowAnchor>() != null) return;
            var anchor = decoy.gameObject.AddComponent<TowAnchor>();
            anchor.decoy = decoy;
            anchor.Bind(decoy.owner);
            TowCable.Track(decoy);
            AlexKiteVisual.Attach(decoy);
        }

        private void Bind(Unit host)
        {
            if (bound || host == null || host.disabled) return;
            Vector3 local = host.transform.InverseTransformDirection(decoy.startOffsetFromOwner);
            if (local.sqrMagnitude < 1e-4f || local.magnitude > MaxExit) return;
            exitLocal = local;
            bound = true;
        }

        public static Vector3 RootFor(Missile decoy, Unit host)
        {
            TowAnchor anchor = decoy != null ? decoy.GetComponent<TowAnchor>() : null;
            if (anchor != null) anchor.Bind(host);
            return host.transform.TransformPoint(anchor != null ? anchor.exitLocal : Belly);
        }
    }
}
