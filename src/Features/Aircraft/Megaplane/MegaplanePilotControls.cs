using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Megaplane
{
    [DefaultExecutionOrder(1000)]
    internal sealed class MegaplanePilotControls : MonoBehaviour
    {
        private const float PitchTravel = 10f, RollTravel = 18f, ThrottleTravel = 18f;
        private const float StickScale = .35f, ThrottleScale = .5f;
        // The Darkreach's authored palm offsets, measured in aircraft axes.
        private static readonly Vector3 StickPalm = new Vector3(-.036f, .702f, -.137f);
        private static readonly Vector3 ThrottlePalm = new Vector3(.018f, .298f, -.051f);

        private struct HandBinding
        {
            public Transform Lever, Mount, Grip;
            public Vector3 Position;
            public Quaternion Rotation;
        }

        [SerializeField] private Aircraft aircraft;
        [SerializeField] private Transform pilotPitch, copilotPitch, pilotRoll, copilotRoll, throttleBank;
        [SerializeField] private Transform pilotGrip, copilotGrip, throttleGrip;
        private HandBinding[] hands;

        internal static void Install(Aircraft aircraft, Dictionary<string, Transform> nodes)
        {
            if (GameManager.IsHeadless) return;
            nodes.TryGetValue("FlightDeck_YokePitch_Pilot", out Transform pilotPitch);
            nodes.TryGetValue("FlightDeck_YokePitch_Copilot", out Transform copilotPitch);
            nodes.TryGetValue("FlightDeck_YokeRoll_Pilot", out Transform pilotRoll);
            nodes.TryGetValue("FlightDeck_YokeRoll_Copilot", out Transform copilotRoll);
            nodes.TryGetValue("FlightDeck_YokeGrip_Pilot", out Transform pilotGrip);
            nodes.TryGetValue("FlightDeck_YokeGrip_Copilot", out Transform copilotGrip);
            nodes.TryGetValue("FlightDeck_ThrottleBank", out Transform throttleBank);
            nodes.TryGetValue("FlightDeck_ThrottleBankGrip", out Transform throttleGrip);
            bool articulated = pilotPitch != null && copilotPitch != null && pilotRoll != null && copilotRoll != null &&
                               pilotGrip != null && copilotGrip != null && throttleBank != null && throttleGrip != null;

            if (articulated)
            {
                var animation = aircraft.gameObject.AddComponent<MegaplanePilotControls>();
                animation.aircraft = aircraft;
                animation.pilotPitch = pilotPitch;
                animation.copilotPitch = copilotPitch;
                animation.pilotRoll = pilotRoll;
                animation.copilotRoll = copilotRoll;
                animation.throttleBank = throttleBank;
                animation.pilotGrip = pilotGrip;
                animation.copilotGrip = copilotGrip;
                animation.throttleGrip = throttleGrip;
            }
            else if (nodes.TryGetValue("FlightDeck_StickGrip", out pilotGrip) &&
                     nodes.TryGetValue("FlightDeck_ThrottleGrip", out throttleGrip))
                BindHands(aircraft, pilotGrip, null, throttleGrip);
        }

        // Bind the live cockpit's lever transforms after Unity clones the aircraft template.
        private void Start() => hands = BindHands(aircraft, pilotGrip, copilotGrip, throttleGrip);

        private static HandBinding[] BindHands(Aircraft aircraft, Transform pilotGrip, Transform copilotGrip, Transform throttleGrip)
        {
            bool articulated = copilotGrip != null;
            Cockpit[] cockpits = articulated ? aircraft.GetComponentsInChildren<Cockpit>(true) :
                new[] { aircraft.cockpit.GetComponentInChildren<Cockpit>(true) };
            var bindings = new List<HandBinding>();
            var mounted = new HashSet<Transform>();
            Transform root = aircraft.transform;
            Vector3 left = root.InverseTransformPoint(pilotGrip.position);
            Vector3 legacyRight = root.TransformPoint(new Vector3(-left.x, left.y, left.z));

            foreach (Cockpit controls in cockpits)
            {
                if (controls == null || (articulated && controls.GetComponentInParent<Aircraft>(true) != aircraft)) continue;
                if (controls.joysticks != null)
                    foreach (var joystick in controls.joysticks)
                    {
                        if (joystick == null || joystick.transform == null || joystick.transform.parent == null ||
                            !mounted.Add(joystick.transform)) continue;
                        bool right = root.InverseTransformPoint(joystick.transform.position).x > 0f;
                        Vector3 palm = right ? new Vector3(-StickPalm.x, StickPalm.y, StickPalm.z) : StickPalm;
                        Transform grip = articulated ? (right ? copilotGrip : pilotGrip) : null;
                        Vector3 target = grip != null ? grip.position : (right ? legacyRight : pilotGrip.position);
                        bindings.Add(MountHand(root, joystick.transform, grip, target, palm, StickScale));
                    }

                if (controls.throttles != null)
                    foreach (var throttle in controls.throttles)
                        if (throttle != null && throttle.transform != null && throttle.transform.parent != null && mounted.Add(throttle.transform))
                            bindings.Add(MountHand(root, throttle.transform, articulated ? throttleGrip : null,
                                throttleGrip.position, ThrottlePalm, ThrottleScale));
            }
            return bindings.ToArray();
        }

        private static HandBinding MountHand(Transform aircraft, Transform lever, Transform grip, Vector3 target, Vector3 palm, float scale)
        {
            var mount = new GameObject("GrozaGrip_" + lever.name).transform;
            mount.SetParent(lever.parent, false);
            lever.SetParent(mount, false);
            Vector3 palmWorld = lever.position + aircraft.TransformVector(palm);
            mount.localScale = Vector3.one * scale;
            mount.position = target - scale * (palmWorld - mount.position);

            if (grip == null) return default;
            return new HandBinding
            {
                Lever = lever,
                Mount = mount,
                Grip = grip,
                Position = grip.InverseTransformPoint(lever.position),
                Rotation = Quaternion.Inverse(grip.rotation) * lever.rotation
            };
        }

        private void Update()
        {
            if (aircraft == null || pilotPitch == null || copilotPitch == null || pilotRoll == null ||
                copilotRoll == null || throttleBank == null) return;
            ControlInputs input = aircraft.GetInputs();
            if (input == null) return;

            float pitch = Mathf.Clamp(input.pitch, -1f, 1f) * PitchTravel;
            float roll = -Mathf.Clamp(input.roll, -1f, 1f) * RollTravel;
            float throttle = Mathf.Lerp(-ThrottleTravel, ThrottleTravel, input.throttle);
            pilotPitch.localRotation = copilotPitch.localRotation = Quaternion.AngleAxis(pitch, Vector3.right);
            pilotRoll.localRotation = copilotRoll.localRotation = Quaternion.AngleAxis(roll, Vector3.forward);
            throttleBank.localRotation = Quaternion.AngleAxis(throttle, Vector3.right);

            // The late-ordered update follows Cockpit.Update. Cancel the donor's lever motion at its mount so the
            // stock hand targets follow the Groza grips while the donor keeps its own transforms and input path.
            foreach (HandBinding hand in hands)
            {
                if (hand.Lever == null || hand.Mount == null || hand.Grip == null) continue;
                Quaternion rotation = hand.Grip.rotation * hand.Rotation;
                Vector3 position = hand.Grip.TransformPoint(hand.Position);
                hand.Mount.rotation = rotation * Quaternion.Inverse(hand.Lever.localRotation);
                hand.Mount.position = position - hand.Mount.TransformVector(hand.Lever.localPosition);
            }
        }
    }
}
