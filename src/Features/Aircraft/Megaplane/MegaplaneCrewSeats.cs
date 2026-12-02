using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Megaplane
{
    // The two flight-deck seats are the Tarantula's own seat, cloned from its prefab and set on each Groza seat mount
    // with the same offset from the seated pilot as in the Tarantula. Without the donor the authored seats stay.
    internal static class MegaplaneCrewSeats
    {
        internal static string Summary { get; private set; } = "not fitted";

        internal static void Fit(Encyclopedia encyclopedia, Aircraft aircraft, Dictionary<string, Transform> nodes,
            List<Renderer> cockpitFittings)
        {
            AircraftDefinition donor = encyclopedia.aircraft.FirstOrDefault(d => d != null && d.unitPrefab != null &&
                ((d.unitName ?? "").IndexOf("Tarantula", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 (d.jsonKey ?? "").IndexOf("Tarantula", StringComparison.OrdinalIgnoreCase) >= 0));
            if (donor == null) { Summary = "no Tarantula"; Debug.LogWarning("[Megaplane] crew seats: " + Summary); return; }
            Transform root = donor.unitPrefab.transform;
            Pilot[] pilots = root.GetComponentsInChildren<Pilot>(true);
            List<Transform> seats = root.GetComponentsInChildren<Transform>(true)
                .Where(t => t.name.IndexOf("seat", StringComparison.OrdinalIgnoreCase) >= 0 && t.GetComponentInChildren<Renderer>(true) != null).ToList();
            seats.RemoveAll(t => seats.Any(other => other != t && t.IsChildOf(other)));
            if (pilots.Length == 0 || seats.Count == 0)
            {
                Summary = $"Tarantula has {pilots.Length} pilots, {seats.Count} seats";
                Debug.LogWarning("[Megaplane] crew seats: " + Summary);
                return;
            }
            Transform pilot = pilots[0].transform;
            Transform seat = seats.OrderBy(t => (t.position - pilot.position).sqrMagnitude).First();
            Quaternion toDonor = Quaternion.Inverse(root.rotation);
            Vector3 offset = toDonor * (seat.position - pilot.position);
            Quaternion turn = toDonor * seat.rotation;

            int fitted = 0;
            foreach (string label in new[] { "Pilot", "Copilot" })
            {
                if (!nodes.TryGetValue("FlightDeck_SeatMount_" + label, out Transform mount) ||
                    !nodes.TryGetValue("FlightDeck_Seat_" + label, out Transform old)) continue;
                // Under the inactive template holder, so no donor script wakes before Strip.
                GameObject clone = Object.Instantiate(seat.gameObject, old.parent, false);
                clone.name = "FlightDeck_TarantulaSeat_" + label;
                Strip(clone);
                cockpitFittings.AddRange(clone.GetComponentsInChildren<Renderer>(true));
                Vector3 parentScale = old.parent.lossyScale;
                clone.transform.localScale = new Vector3(seat.lossyScale.x / parentScale.x, seat.lossyScale.y / parentScale.y, seat.lossyScale.z / parentScale.z);
                clone.transform.SetPositionAndRotation(mount.position + aircraft.transform.rotation * offset, aircraft.transform.rotation * turn);
                foreach (Transform t in clone.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = old.gameObject.layer;
                old.gameObject.SetActive(false);
                fitted++;
            }
            Summary = $"{fitted} x {seat.name} from {donor.unitName}, {offset.x:F2},{offset.y:F2},{offset.z:F2} m from the pilot";
            Debug.Log("[Megaplane] crew seats: " + Summary + "; donor seat candidates: " + string.Join(", ", seats.Select(t => t.name)));
        }

        // Only the mesh stays: the donor's scripts, physics and lower LOD levels would act on or draw over the Groza.
        private static void Strip(GameObject clone)
        {
            foreach (LODGroup group in clone.GetComponentsInChildren<LODGroup>(true))
            {
                LOD[] lods = group.GetLODs();
                for (int i = 1; i < lods.Length; i++)
                    foreach (Renderer r in lods[i].renderers)
                        if (r != null) Object.DestroyImmediate(r.gameObject);
            }
            foreach (Joint joint in clone.GetComponentsInChildren<Joint>(true)) Object.DestroyImmediate(joint);
            foreach (Component c in clone.GetComponentsInChildren<Component>(true))
                if (c != null && !(c is Transform || c is MeshFilter || c is MeshRenderer)) Object.DestroyImmediate(c);
        }
    }
}
