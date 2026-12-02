using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace BoscaliSummer.Features.Megaplane
{
    internal static class MegaplaneBatteryArt
    {
        internal static void Fit(Aircraft aircraft, GameObject battery, bool flank, Transform socket = null)
        {
            if (GameManager.IsHeadless) return;
            Transform library = aircraft.transform.Find("MegaplaneVisuals/GrozaBatteryArt");
            if (library == null) return;
            MeshRenderer[] source = battery.GetComponentsInChildren<MeshRenderer>(true);
            LODGroup[] sourceGroups = battery.GetComponentsInChildren<LODGroup>(true);
            var close = new List<Renderer>(3);
            var distant = new List<Renderer>(3);
            if (flank)
            {
                Replace(Find("turret"), "BastionMount", 1f);
                Replace(Find("gun"), "BastionBreech", 1f);
                Replace(Find("barrel"), "BastionLance", 2.7f);
            }
            else
            {
                Turret turret = battery.GetComponentInChildren<Turret>(true);
                MeshRenderer head = turret != null ? turret.GetComponent<MeshRenderer>() : null;
                if (head == null) head = Find("turret_R");
                if (head == null) head = battery.GetComponent<MeshRenderer>();
                Replace(head, "CoilMount", 1.12f);
                Replace(Find("cannon_R"), "CoilEmitter", 2.3f);
            }
            if (close.Count == 0) return;
            // Some donor versions leave another mesh or a lower LOD under the turret.
            // A complete set replaces that donor's solid art at every distance; particle
            // systems, gun components and their muzzle/ejection transforms remain live.
            if (close.Count == (flank ? 3 : 2))
            {
                foreach (LODGroup donorLod in sourceGroups) donorLod.enabled = false;
                foreach (MeshRenderer donor in source) HideDonor(donor);
            }
            var holder = new GameObject("GrozaBatteryLOD");
            holder.transform.SetParent(battery.transform, false);
            var lod = holder.AddComponent<LODGroup>();
            lod.SetLODs(new[] { new LOD(.045f, close.ToArray()), new LOD(.0025f, distant.ToArray()) });
            lod.RecalculateBounds();

            MeshRenderer Find(string name) => source.FirstOrDefault(r => r.name.Equals(name, StringComparison.OrdinalIgnoreCase));

            void Replace(MeshRenderer donor, string shape, float width)
            {
                if (donor == null || !donor.TryGetComponent(out MeshFilter original) || original.sharedMesh == null) return;
                Transform near = library.Find("Detail_Battery_" + shape + "_Near");
                Transform far = library.Find("Detail_Battery_" + shape + "_Far");
                if (near == null || far == null) return;
                Bounds size = original.sharedMesh.bounds;
                Bounds art = near.GetComponent<MeshFilter>().sharedMesh.bounds;
                var scale = new Vector3(width * size.size.x / art.size.x, size.size.y / art.size.y, size.size.z / art.size.z);
                Vector3 origin = size.center - Vector3.Scale(art.center, scale);
                if (shape == "BastionMount" && socket != null)
                {
                    // The naval donor's yaw casing is largely inside the ship. Place the
                    // cheek armour around the mouth of our socket, retaining its native
                    // traverse axis and leaving the aft portion seated in the collar.
                    Vector3 rim = donor.transform.InverseTransformPoint(socket.position);
                    origin += (rim - size.center) * .75f;
                }
                // Both levels share the native moving part's axes and length. A recoil or
                // traverse therefore moves its art with the muzzle, including inverted mounts.
                close.Add(Copy(near, donor.transform, scale, origin));
                distant.Add(Copy(far, donor.transform, scale, origin));
                HideDonor(donor);
            }
        }

        private static void HideDonor(MeshRenderer donor)
        {
            // forceRenderingOff resets on a spawned aircraft. Removing the source
            // filter's shared mesh also survives native LOD/visibility callbacks.
            donor.enabled = false;
            if (donor.TryGetComponent(out MeshFilter filter)) filter.sharedMesh = null;
        }

        private static Renderer Copy(Transform source, Transform donor, Vector3 scale, Vector3 origin)
        {
            var part = new GameObject(source.name.Replace("Detail_Battery_", "GrozaBattery_")) { layer = donor.gameObject.layer };
            part.transform.SetParent(donor, false);
            part.transform.localScale = scale;
            part.transform.localPosition = origin;
            part.AddComponent<MeshFilter>().sharedMesh = source.GetComponent<MeshFilter>().sharedMesh;
            MeshRenderer renderer = part.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = source.GetComponent<MeshRenderer>().sharedMaterials;
            return renderer;
        }
    }
}
