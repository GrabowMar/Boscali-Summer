using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Features.Skylark
{
    internal sealed class SkylarkMast : MonoBehaviour
    {
        private const float Travel = .45f, FoldSeconds = 1.5f, RetractSpeed = 70f;
        internal const float Signature = .05f;
        [SerializeField] private Transform mast;
        [SerializeField] private Renderer beacon;
        private SkylarkHinge hinge;
        private MaterialPropertyBlock beaconBlock;
        private Aircraft aircraft;
        private UnitPart mastPart;
        private bool signed, beaconLit;

        internal bool Deployed { get; private set; }

        internal void Configure(Dictionary<string, Transform> nodes)
        {
            nodes.TryGetValue("C2_Mast", out mast);
            beacon = nodes.TryGetValue("C2_Mast_Beacon", out Transform b) ? b.GetComponent<Renderer>() : null;
        }

        private void Awake()
        {
            aircraft = GetComponent<Aircraft>();
            beaconBlock = new MaterialPropertyBlock();
            if (mast != null)
            {
                mastPart = mast.GetComponentInParent<UnitPart>(true);
                hinge = new SkylarkHinge(transform, mast, Vector3.up, 0f, Vector3.up * Travel);
            }
        }

        private bool MastInoperable => mastPart != null && (mastPart.IsDetached() || mastPart.hitPoints <= 25f);

        internal void Request(bool deploy)
        {
            if (deploy && MastInoperable) { SkylarkControl.Say("C2 MAST: DAMAGED"); return; }
            if (deploy && aircraft.speed > RetractSpeed) { SkylarkControl.Say("C2 MAST: TOO FAST TO RAISE"); return; }
            SkylarkNet.Request(aircraft, SkylarkNet.MastAction, (byte)(deploy ? 1 : 0));
        }

        internal void SetRequested(bool deployed)
        {
            if (deployed && (aircraft.disabled || MastInoperable || aircraft.speed > RetractSpeed)) return;
            ApplyState(deployed);
        }

        internal void ApplyState(bool deployed) => Flip(deployed, false);

        private void Flip(bool deployed, bool tooFast)
        {
            if (deployed == Deployed) return;
            Deployed = deployed;
            Sign(deployed);
            if (GameManager.IsLocalAircraft(aircraft))
                SkylarkControl.Say(deployed ? "C2 ONLINE: STRIKE REACH X1.5, CALLS CHEAPER" : tooFast ? "C2 MAST STOWED: TOO FAST" : "C2 OFFLINE");
        }

        private void Sign(bool on)
        {
            if (on == signed || aircraft == null) return;
            signed = on;
            aircraft.ModifyRCS(on ? Signature : -Signature);
        }

        private void LateUpdate()
        {
            bool inoperable = MastInoperable;
            if (Deployed && (aircraft.disabled || inoperable || aircraft.speed > RetractSpeed) && GameAccess.IsServer())
            {
                Flip(false, !aircraft.disabled && !inoperable);
                SkylarkNet.Broadcast(aircraft);
            }
            if (mastPart == null || !mastPart.IsDetached())
                hinge?.Step(Deployed ? 1f : 0f, FoldSeconds, Time.deltaTime);
            if (beacon != null)
            {
                bool on = Deployed && !aircraft.disabled && !inoperable && aircraft.Ignition && Mathf.FloorToInt(Time.time * 2.5f) % 2 == 0;
                if (on != beaconLit)
                {
                    beaconLit = on;
                    SkylarkMeshKit.SetLamp(beacon, beaconBlock,
                        on ? new Color(.95f, .58f, .10f) : new Color(.08f, .07f, .06f),
                        on ? new Color(1.4f, .80f, .12f) : Color.black);
                }
            }
        }

        private void OnDestroy() => Sign(false);
    }
}
