using System;
using System.Linq;
using UnityEngine;

namespace BoscaliSummer.Features.Nightjar
{
    internal sealed class NightjarBays : MonoBehaviour
    {
        [SerializeField] private Transform[] hinges;
        [SerializeField] private Quaternion[] closed;
        [SerializeField] private Renderer[] panels;
        private MeshRenderer[] stores;
        private bool? concealed;

        internal static void Install(Aircraft aircraft)
        {
            Transform root = aircraft.transform;
            Transform[] nodes = root.GetComponentsInChildren<Transform>(true);
            foreach (HardpointSet station in aircraft.weaponManager.hardpointSets)
            foreach (Hardpoint point in station.hardpoints)
            {
                Transform anchor = point.transform;
                if (anchor == null) continue;
                // The authored wing already has a flush hardpoint cover. The native
                // pylon and its load still appear together when the pilot equips it.
                if (anchor.name.StartsWith("hardpoint_pylon_", StringComparison.Ordinal) && point.Plug != null)
                    point.Plug.forceRenderingOff = true;

                string[] leaves;
                Vector3 doorsOffset, storeOffset;
                switch (anchor.name)
                {
                    case "weaponBay_F":
                        leaves = new[] { "weaponDoor_FL", "weaponDoor_FR" };
                        doorsOffset = .68f * Vector3.up;
                        storeOffset = .63f * Vector3.up;
                        break;
                    case "weaponBay_R":
                        leaves = new[] { "weaponDoor_RL", "weaponDoor_RR" };
                        doorsOffset = .56f * Vector3.up;
                        storeOffset = .42f * Vector3.up;
                        break;
                    case "sideWeaponBay_L":
                    case "sideWeaponBay_R":
                        string side = anchor.name.EndsWith("L", StringComparison.Ordinal) ? "L" : "R";
                        float inward = side == "L" ? .40f : -.40f;
                        leaves = new[] { "sideBayDoor_" + side, "sideBayDoor_" + side + side };
                        doorsOffset = new Vector3(inward, .99f, -.44f);
                        storeOffset = new Vector3(inward, 1.02f, -.44f);
                        break;
                    default:
                        continue;
                }

                // Move the entire native hinge assembly and its independent hardpoint.
                // The damage part still owns them, and all associated rail, launch
                // and door rotations retain their original unscaled basis.
                Transform[] mounts = leaves.Select(n => nodes.First(t => t.name == n + "_hinge1")).ToArray();
                foreach (Transform mount in mounts) mount.position += root.TransformVector(doorsOffset);
                anchor.position += root.TransformVector(storeOffset);
                var panels = leaves.Select(n => nodes.First(t => t.name == n).GetComponent<Renderer>()).ToArray();
                Transform[] hinges = point.bayDoors.Select(door => door.transform).Distinct().ToArray();
                AddVisibility(anchor, hinges, panels);
            }

            foreach (string side in new[] { "L", "R" })
            {
                Transform mount = nodes.First(t => t.name == "flareDoorMount_" + side);
                Transform hinge = nodes.First(t => t.name == "flareDoorHinge_" + side);
                Transform ejector = nodes.First(t => t.name == "flareEjector_" + side);
                // The dorsal shoulder at this span is lower than the donor's deck.
                Vector3 shift = root.TransformVector(Vector3.down * .49f);
                mount.position += shift;
                if (!ejector.IsChildOf(mount)) ejector.position += shift;
                Renderer flap = nodes.First(t => t.name == "flareDoor_" + side).GetComponent<Renderer>();
                AddVisibility(ejector, new[] { hinge }, new[] { flap });
            }
        }

        private static void AddVisibility(Transform anchor, Transform[] hinges, Renderer[] panels)
        {
            var bay = anchor.gameObject.AddComponent<NightjarBays>();
            bay.hinges = hinges;
            bay.closed = hinges.Select(t => t.localRotation).ToArray();
            bay.panels = panels;
            bay.RefreshStores();
        }

        // The shut Nightjar skin has its own exterior door outlines. Donor doors
        // supply the moving interior and newly mounted stores can have large fins.
        // Use the physical hinge angle so remote shots, hangar previews and reloads
        // all follow the same state, including the native door-closing delay.
        private void OnEnable() => RefreshStores();
        private void OnTransformChildrenChanged() => RefreshStores();

        private void RefreshStores()
        {
            if (hinges == null || panels == null) return;
            stores = GetComponentsInChildren<MeshRenderer>(true);
            concealed = null;
            LateUpdate();
        }

        private void LateUpdate()
        {
            if (hinges == null || stores == null) return;
            bool shut = true;
            for (int i = 0; i < hinges.Length; i++)
                if (hinges[i] != null && Quaternion.Angle(hinges[i].localRotation, closed[i]) > 1f)
                {
                    shut = false;
                    break;
                }
            if (concealed == shut) return;
            concealed = shut;
            foreach (Renderer item in panels) if (item != null) item.forceRenderingOff = shut;
            foreach (Renderer item in stores) if (item != null) item.forceRenderingOff = shut;
        }
    }
}
