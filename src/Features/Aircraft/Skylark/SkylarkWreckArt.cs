using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Skylark
{
    // Builds procedural fracture bulkheads, torn spars, severed HV conduit stubs and per-duct scorch plates.
    // Every piece is initially inactive (zero draw calls while intact) and revealed by SkylarkDamage when a joint
    // separates or a duct takes heavy battle damage.
    internal static class SkylarkWreckArt
    {
        internal sealed class Result
        {
            internal readonly List<SkylarkDamage.SeamCap> Seams = new List<SkylarkDamage.SeamCap>();
            internal readonly GameObject[] DuctScorch = new GameObject[4];
        }

        internal static Result Build(Aircraft aircraft, Dictionary<string, Transform> nodes)
        {
            var result = new Result();
            Transform root = aircraft.transform;
            float size = SkylarkTemplate.Scale / 1.15f;
            AeroPart rootPart = aircraft.GetComponent<AeroPart>();

            AeroPart PartOf(string nodeName) =>
                nodes.TryGetValue(nodeName, out Transform node) && node != null ? node.GetComponentInParent<AeroPart>(true) : null;

            void AddSeam(string key, AeroPart parentPart, AeroPart childPart, Vector3 aircraftPoint,
                System.Action<SkylarkMeshKit.Builder> buildCap, System.Action<SkylarkMeshKit.Builder> buildSpar,
                bool sparOnParent = true, bool sparOnChild = true)
            {
                if (parentPart == null || childPart == null || parentPart == childPart) return;
                Vector3 world = root.TransformPoint(aircraftPoint * size);
                Transform parentAnchor = AttachGroup("Wreck_" + key + "_Parent", root, parentPart.transform, world, size, buildCap, sparOnParent ? buildSpar : null);
                Transform childAnchor = AttachGroup("Wreck_" + key + "_Child", root, childPart.transform, world, size, buildCap, sparOnChild ? buildSpar : null);
                parentAnchor.gameObject.SetActive(false);
                childAnchor.gameObject.SetActive(false);

                Vector3 parentLocal = parentPart.transform.InverseTransformPoint(world);
                Vector3 childLocal = childPart.transform.InverseTransformPoint(world);
                result.Seams.Add(new SkylarkDamage.SeamCap
                {
                    Visual = parentAnchor.gameObject,
                    Owner = parentPart,
                    Neighbor = childPart,
                    OwnerAnchor = parentLocal,
                    NeighborAnchor = childLocal
                });
                result.Seams.Add(new SkylarkDamage.SeamCap
                {
                    Visual = childAnchor.gameObject,
                    Owner = childPart,
                    Neighbor = parentPart,
                    OwnerAnchor = childLocal,
                    NeighborAnchor = parentLocal
                });
            }

            AeroPart cockpit = PartOf("Fuselage_Cockpit");
            AeroPart nose = PartOf("Fuselage_Nose");
            AeroPart radome = PartOf("Fuselage_Radome");
            AeroPart engine = PartOf("Fuselage_Engine");
            AeroPart tail = PartOf("Fuselage_Tail");

            // 1. Center <-> Cockpit pressure bulkhead and spine harness
            AddSeam("CockpitCenter", rootPart, cockpit, new Vector3(0f, -.14f, -.29f),
                cap =>
                {
                    cap.Box(new Vector3(0f, .02f, 0f), new Vector3(1.24f, .64f, .05f));
                    cap.Box(new Vector3(0f, -.22f, 0f), new Vector3(.76f, .24f, .06f));
                },
                spar =>
                {
                    spar.Box(new Vector3(-.36f, .08f, 0f), new Vector3(.06f, .22f, .22f));
                    spar.Box(new Vector3(.36f, .08f, 0f), new Vector3(.06f, .22f, .22f));
                    spar.Box(new Vector3(0f, -.24f, 0f), new Vector3(.42f, .05f, .20f));
                });

            // 2. Cockpit <-> Nose forward pressure bulkhead
            AddSeam("NoseCockpit", cockpit, nose, new Vector3(0f, -.10f, 2.82f),
                cap =>
                {
                    cap.Box(new Vector3(0f, .02f, 0f), new Vector3(1.06f, .54f, .05f));
                    cap.Box(new Vector3(0f, -.18f, 0f), new Vector3(.64f, .20f, .06f));
                },
                spar =>
                {
                    spar.Box(new Vector3(-.30f, .05f, 0f), new Vector3(.05f, .18f, .18f));
                    spar.Box(new Vector3(.30f, .05f, 0f), new Vector3(.05f, .18f, .18f));
                });

            // 3. Nose <-> Radome (Internal_Radar + bulkhead reveal on Nose; charred mounting collar on Radome aft face)
            if (nose != null && radome != null && nose != radome)
            {
                Vector3 radomeWorld = root.TransformPoint(new Vector3(0f, -.13f, 4.31f) * size);
                Transform collar = AttachGroup("Wreck_Radome_Child", root, radome.transform, radomeWorld, size,
                    cap => cap.HollowRing(Vector3.zero, Vector3.forward, .18f, .27f, .05f, 10),
                    spar =>
                    {
                        spar.Box(new Vector3(-.18f, 0f, -.03f), new Vector3(.04f, .08f, .10f));
                        spar.Box(new Vector3(.18f, 0f, -.03f), new Vector3(.04f, .08f, .10f));
                    });
                collar.gameObject.SetActive(false);
                result.Seams.Add(new SkylarkDamage.SeamCap
                {
                    Visual = collar.gameObject,
                    Owner = radome,
                    Neighbor = nose,
                    OwnerAnchor = radome.transform.InverseTransformPoint(radomeWorld),
                    NeighborAnchor = nose.transform.InverseTransformPoint(radomeWorld)
                });
            }

            // 4. Center <-> Engine firewall
            AddSeam("CenterEngine", rootPart, engine, new Vector3(0f, .06f, -1.90f),
                cap =>
                {
                    cap.Box(new Vector3(0f, .04f, 0f), new Vector3(1.20f, .76f, .05f));
                    cap.HollowRing(new Vector3(0f, .03f, 0f), Vector3.forward, .24f, .36f, .06f, 12);
                },
                spar =>
                {
                    spar.Box(new Vector3(-.44f, .10f, 0f), new Vector3(.06f, .26f, .22f));
                    spar.Box(new Vector3(.44f, .10f, 0f), new Vector3(.06f, .26f, .22f));
                });

            // 5. Engine <-> Tail exhaust bulkhead
            AddSeam("EngineTail", engine, tail, new Vector3(0f, .10f, -3.62f),
                cap =>
                {
                    cap.Box(new Vector3(0f, .02f, 0f), new Vector3(.84f, .50f, .05f));
                    cap.HollowRing(new Vector3(-.22f, -.02f, 0f), Vector3.forward, .07f, .12f, .06f, 10);
                    cap.HollowRing(new Vector3(.22f, -.02f, 0f), Vector3.forward, .07f, .12f, .06f, 10);
                },
                spar =>
                {
                    spar.Box(new Vector3(-.30f, .06f, 0f), new Vector3(.045f, .16f, .18f));
                    spar.Box(new Vector3(.30f, .06f, 0f), new Vector3(.045f, .16f, .18f));
                });

            foreach (string side in new[] { "L", "R" })
            {
                float sign = side == "L" ? -1f : 1f;
                AeroPart wing = PartOf("Wing_" + side);
                AeroPart sidepod = PartOf("Sidepod_" + side);
                AeroPart canard = PartOf("Canard_" + side);
                AeroPart arm = PartOf("Arm_R" + side);
                AeroPart fin = PartOf("Fin_" + side);
                AeroPart endplate = PartOf("Endplate_" + side);
                AeroPart intake = PartOf("Intake_" + side);

                // 6. Upper wing roots
                AddSeam("Wing_" + side, rootPart, wing, new Vector3(sign * .88f, .31f, -.69f),
                    cap => cap.Box(Vector3.zero, new Vector3(.05f, .13f, 1.85f)),
                    spar =>
                    {
                        spar.Box(new Vector3(0f, .01f, .42f), new Vector3(.26f, .065f, .07f));
                        spar.Box(new Vector3(0f, -.01f, -.38f), new Vector3(.26f, .055f, .07f));
                        spar.Cylinder(new Vector3(-.11f, .01f, .04f), new Vector3(.11f, .01f, .04f), .018f, .018f, 6);
                    });

                // 7. Sidepod roots
                AddSeam("Sidepod_" + side, rootPart, sidepod, new Vector3(sign * .78f, -.20f, -.68f),
                    cap => cap.Box(Vector3.zero, new Vector3(.05f, .34f, 2.20f)),
                    spar =>
                    {
                        spar.Box(new Vector3(0f, .06f, .45f), new Vector3(.22f, .08f, .08f));
                        spar.Box(new Vector3(0f, -.06f, -.45f), new Vector3(.22f, .08f, .08f));
                        spar.Cylinder(new Vector3(-.10f, 0f, -.05f), new Vector3(.10f, 0f, -.05f), .022f, .022f, 6);
                    });

                // 8. Front canard / fan boom roots with HV drive cable stubs
                AddSeam("Canard_" + side, nose, canard, new Vector3(sign * .48f, .14f, 3.04f),
                    cap => cap.Box(Vector3.zero, new Vector3(.05f, .18f, .76f)),
                    spar =>
                    {
                        spar.Box(new Vector3(0f, 0f, .14f), new Vector3(.24f, .09f, .10f));
                        spar.Box(new Vector3(0f, 0f, -.16f), new Vector3(.22f, .07f, .08f));
                        spar.Cylinder(new Vector3(-.12f, .02f, 0f), new Vector3(.12f, .02f, 0f), .024f, .024f, 8);
                    });

                // 9. Rear fan arm roots with HV drive cable stubs
                AddSeam("Arm_" + side, engine, arm, new Vector3(sign * .48f, .44f, -3.02f),
                    cap => cap.Box(Vector3.zero, new Vector3(.05f, .20f, .74f)),
                    spar =>
                    {
                        spar.Box(new Vector3(0f, 0f, .16f), new Vector3(.24f, .09f, .10f));
                        spar.Box(new Vector3(0f, 0f, -.14f), new Vector3(.22f, .07f, .08f));
                        spar.Cylinder(new Vector3(-.12f, .02f, 0f), new Vector3(.12f, .02f, 0f), .024f, .024f, 8);
                    });

                // 10. V-Tail fin roots
                AddSeam("Fin_" + side, tail, fin, new Vector3(sign * .25f, .34f, -4.18f),
                    cap => cap.Box(Vector3.zero, new Vector3(.07f, .05f, .92f), Quaternion.Euler(0f, 0f, -sign * 42f)),
                    spar =>
                    {
                        spar.Box(new Vector3(0f, .02f, .18f), new Vector3(.03f, .22f, .06f), Quaternion.Euler(0f, 0f, -sign * 42f));
                        spar.Box(new Vector3(0f, .02f, -.22f), new Vector3(.03f, .20f, .05f), Quaternion.Euler(0f, 0f, -sign * 42f));
                    });

                // 11. Wingtip endplate seams
                AddSeam("Wingtip_" + side, wing, endplate, new Vector3(sign * 3.88f, .31f, -1.68f),
                    cap => cap.Box(Vector3.zero, new Vector3(.03f, .07f, .76f)),
                    spar =>
                    {
                        spar.Box(new Vector3(0f, 0f, .16f), new Vector3(.16f, .028f, .04f));
                        spar.Box(new Vector3(0f, 0f, -.16f), new Vector3(.16f, .028f, .04f));
                    });

                // 12. Dorsal intake scoops
                AddSeam("Intake_" + side, rootPart, intake, new Vector3(sign * .65f, .44f, -1.10f),
                    cap => cap.Box(Vector3.zero, new Vector3(.28f, .24f, .05f)),
                    spar =>
                    {
                        spar.Box(new Vector3(0f, .10f, 0f), new Vector3(.24f, .035f, .18f));
                        spar.Box(new Vector3(0f, -.10f, 0f), new Vector3(.24f, .035f, .18f));
                    });
            }

            // Per-duct battle-damage scorch plates attached to each Duct_<FL|FR|RL|RR> so damaged ducts visibly scar.
            string[] suffixes = { "FL", "FR", "RL", "RR" };
            for (int d = 0; d < suffixes.Length; d++)
            {
                if (!nodes.TryGetValue("Duct_" + suffixes[d], out Transform duct) || duct == null) continue;
                var scorch = new SkylarkMeshKit.Builder();
                for (int k = 0; k < 4; k++)
                {
                    float ang = (k * 1.45f + d * .7f);
                    float r = 1.148f;
                    var radial = new Vector3(Mathf.Cos(ang), Mathf.Sin(ang), 0f);
                    var tangent = new Vector3(-radial.y, radial.x, 0f);
                    Vector3 center = radial * r + Vector3.forward * (k % 2 == 0 ? -.02f : -.11f);
                    scorch.Quad(
                        center - tangent * .18f + Vector3.forward * .07f,
                        center + tangent * .18f + Vector3.forward * .06f,
                        center + tangent * .15f - Vector3.forward * .08f,
                        center - tangent * .16f - Vector3.forward * .07f,
                        radial);
                }
                Transform plate = scorch.Attach("Wreck_DuctDmg_" + suffixes[d], duct, Vector3.zero, Quaternion.identity, Vector3.one,
                    SkylarkMeshKit.CharredComposite, duct.gameObject.layer, castShadows: false);
                plate.gameObject.SetActive(false);
                result.DuctScorch[d] = plate.gameObject;
            }

            return result;
        }

        private static Transform AttachGroup(string name, Transform aircraft, Transform parent, Vector3 worldOrigin, float size,
            System.Action<SkylarkMeshKit.Builder> buildCap, System.Action<SkylarkMeshKit.Builder> buildSpar)
        {
            Transform group = SkylarkTemplate.Empty(name, parent, worldOrigin);
            group.rotation = aircraft.rotation;
            group.localScale = Vector3.one * size;
            group.gameObject.layer = parent.gameObject.layer;

            if (buildCap != null)
            {
                var cap = new SkylarkMeshKit.Builder();
                buildCap(cap);
                if (!cap.IsEmpty) cap.Attach(name + "_Cap", group, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.CharredComposite, group.gameObject.layer, castShadows: false);
            }
            if (buildSpar != null)
            {
                var spar = new SkylarkMeshKit.Builder();
                buildSpar(spar);
                if (!spar.IsEmpty) spar.Attach(name + "_Spar", group, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.TornSpar, group.gameObject.layer, castShadows: false);
            }
            return group;
        }
    }
}
