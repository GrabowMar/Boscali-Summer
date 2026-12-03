using System;
using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Nightjar
{
    // The donor still schedules each native door. Its measured motion drives the
    // corresponding leaf on the Nightjar's own hinge line and damage part.
    internal sealed class NightjarMechanism : MonoBehaviour
    {
        [SerializeField] private Transform source;
        [SerializeField] private Quaternion sourceClosed, rest;
        [SerializeField] private float travel, sourceTravel;

        internal float CurrentTravel => Quaternion.Angle(rest, transform.localRotation);

        internal static void Install(string marker, Vector3 position, float travel, Transform root,
            Dictionary<string, Transform> nodes)
        {
            string[] names = marker.Split('|');
            if (names.Length != 3 || !nodes.TryGetValue(names[1], out Transform owner) ||
                !nodes.TryGetValue(names[2], out Transform source))
                throw new InvalidOperationException("Invalid Nightjar door hinge " + marker);
            var pivot = new GameObject(names[0]);
            pivot.layer = owner.gameObject.layer;
            pivot.transform.SetParent(owner, false);
            pivot.transform.SetPositionAndRotation(root.TransformPoint(position), root.rotation);
            var door = pivot.AddComponent<NightjarMechanism>();
            door.source = source;
            door.sourceClosed = source.localRotation;
            door.rest = pivot.transform.localRotation;
            door.travel = travel;
            // Donor doors use different native open angles, even within a pair.
            // Normalize to their measured endpoints before driving the fitted leaf.
            door.sourceTravel = names[2] switch
            {
                "gearDoor_FRL_hinge2" or "gearDoor_FRR_hinge2" => 90f,
                "gearDoor_LL_hinge2" or "gearDoor_RR_hinge2" => 60f,
                "sideBayDoor_L_hinge2" or "sideBayDoor_R_hinge2" => 50f,
                "sideBayDoor_LL_hinge2" or "sideBayDoor_RR_hinge2" => 80f,
                _ => 100f
            };
            nodes.Add(names[0], pivot.transform);
        }

        private void LateUpdate()
        {
            if (source == null) return;
            float angle = Quaternion.Angle(sourceClosed, source.localRotation);
            transform.localRotation = rest * Quaternion.AngleAxis(Mathf.Clamp01(angle / sourceTravel) * travel, Vector3.forward);
        }
    }
}
