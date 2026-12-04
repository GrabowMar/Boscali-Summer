using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Skylark
{
    internal static class SkylarkInternals
    {
        internal static void Refit(Transform aircraft, Dictionary<string, Transform> nodes, float size)
        {
            BuildRadarArray(aircraft, nodes, size);
            BuildBatteryAndAvionics(aircraft, nodes, size);
            BuildTurbogeneratorAndExhaust(aircraft, nodes, size);
            BuildIntakeVanes(aircraft, nodes, size);
            BuildFanTrunnions(aircraft, nodes, size);
            BuildMastDetail(aircraft, nodes, size);
        }

        private static void BuildRadarArray(Transform aircraft, Dictionary<string, Transform> nodes, float size)
        {
            if (!nodes.TryGetValue("Internal_Radar", out Transform radar)) return;
            var dish = new SkylarkMeshKit.Builder();
            Quaternion cant = Quaternion.Euler(-16f, 0f, 0f);
            dish.Cylinder(cant * new Vector3(0f, 0f, -.03f), cant * new Vector3(0f, 0f, .025f), .145f, .140f, 8);
            dish.AttachInAircraftFrame("Internal_AesaArray", aircraft, radar, radar.position + aircraft.forward * (.06f * size), size, SkylarkMeshKit.CopperCoil, nodes, castShadows: false);

            var frame = new SkylarkMeshKit.Builder();
            frame.HollowRing(cant * new Vector3(0f, 0f, -.01f), cant * Vector3.forward, .135f, .165f, .04f, 8);
            frame.Box(new Vector3(0f, -.02f, -.09f), new Vector3(.20f, .14f, .08f));
            frame.AttachInAircraftFrame("Internal_AesaChassis", aircraft, radar, radar.position + aircraft.forward * (.06f * size), size, SkylarkMeshKit.DarkAlloy, nodes, castShadows: false);

            var bulkhead = new SkylarkMeshKit.Builder();
            bulkhead.Cylinder(new Vector3(0f, -.01f, -.16f), new Vector3(0f, -.01f, -.13f), .24f, .24f, 12);
            bulkhead.AttachInAircraftFrame("Internal_RadarBulkhead", aircraft, radar, radar.position, size, SkylarkMeshKit.PrimerInterior, nodes, castShadows: false);

            var feed = new SkylarkMeshKit.Builder();
            feed.Cylinder(new Vector3(-.08f, -.03f, -.13f), new Vector3(-.08f, -.02f, .01f), .014f, .014f, 6);
            feed.Cylinder(new Vector3(.08f, -.03f, -.13f), new Vector3(.08f, -.02f, .01f), .014f, .014f, 6);
            feed.AttachInAircraftFrame("Internal_RadarFeed", aircraft, radar, radar.position, size, SkylarkMeshKit.HvOrange, nodes, castShadows: false);
        }

        private static void BuildBatteryAndAvionics(Transform aircraft, Dictionary<string, Transform> nodes, float size)
        {
            if (nodes.TryGetValue("Internal_Battery", out Transform battery))
            {
                var bus = new SkylarkMeshKit.Builder();
                bus.Box(new Vector3(-.18f, .18f, .05f), new Vector3(.032f, .026f, .62f));
                bus.Box(new Vector3(.18f, .18f, .05f), new Vector3(.032f, .026f, .62f));
                bus.Box(new Vector3(0f, .19f, .28f), new Vector3(.38f, .028f, .036f));
                bus.AttachInAircraftFrame("Internal_HvBusbars", aircraft, battery, battery.position, size, SkylarkMeshKit.HvOrange, nodes, castShadows: false);

                var cells = new SkylarkMeshKit.Builder();
                for (int i = -1; i <= 1; i++)
                    cells.Box(new Vector3(i * .16f, .04f, 0f), new Vector3(.12f, .22f, .44f));
                cells.AttachInAircraftFrame("Internal_BatteryCells", aircraft, battery, battery.position, size, SkylarkMeshKit.DarkAlloy, nodes, castShadows: false);
            }

            if (nodes.TryGetValue("Internal_Avionics", out Transform avionics))
            {
                var lrus = new SkylarkMeshKit.Builder();
                for (int i = 0; i < 4; i++)
                {
                    float z = -.35f + i * .22f;
                    lrus.Box(new Vector3(-.22f, .02f, z), new Vector3(.18f, .09f, .17f));
                    lrus.Box(new Vector3(.22f, .02f, z), new Vector3(.18f, .09f, .17f));
                }
                lrus.AttachInAircraftFrame("Internal_AvionicsLrus", aircraft, avionics, avionics.position, size, SkylarkMeshKit.DarkAlloy, nodes, castShadows: false);

                var conduit = new SkylarkMeshKit.Builder();
                conduit.Cylinder(new Vector3(-.12f, .04f, -.45f), new Vector3(-.12f, .04f, .52f), .016f, .016f, 6);
                conduit.Cylinder(new Vector3(.12f, .04f, -.45f), new Vector3(.12f, .04f, .52f), .016f, .016f, 6);
                conduit.AttachInAircraftFrame("Internal_AvionicsHvFeed", aircraft, avionics, avionics.position, size, SkylarkMeshKit.HvOrange, nodes, castShadows: false);
            }
        }

        private static void BuildTurbogeneratorAndExhaust(Transform aircraft, Dictionary<string, Transform> nodes, float size)
        {
            if (nodes.TryGetValue("Internal_Turbogenerator", out Transform gen))
            {
                var stator = new SkylarkMeshKit.Builder();
                stator.Cylinder(new Vector3(0f, .02f, -.32f), new Vector3(0f, .02f, .38f), .24f, .22f, 12);
                for (int i = 0; i < 4; i++)
                    stator.HollowRing(new Vector3(0f, .02f, -.22f + i * .18f), Vector3.forward, .23f, .27f, .04f, 12);
                stator.AttachInAircraftFrame("Internal_GeneratorStator", aircraft, gen, gen.position, size, SkylarkMeshKit.DarkAlloy, nodes, castShadows: false);

                var coils = new SkylarkMeshKit.Builder();
                coils.HollowRing(new Vector3(0f, .02f, .26f), Vector3.forward, .20f, .265f, .14f, 12);
                coils.AttachInAircraftFrame("Internal_GeneratorWindings", aircraft, gen, gen.position, size, SkylarkMeshKit.CopperCoil, nodes, castShadows: false);
            }

            if (nodes.TryGetValue("Fuselage_Tail", out Transform tail))
            {
                foreach (string side in new[] { "L", "R" })
                {
                    if (!nodes.TryGetValue("Exhaust_Shutter_" + side, out Transform shutter)) continue;
                    float sign = side == "L" ? -1f : 1f;
                    Vector3 corePos = shutter.position + aircraft.TransformVector(new Vector3(-sign * .06f, 0f, .24f) * size);
                    var duct = new SkylarkMeshKit.Builder();
                    duct.HollowRing(Vector3.zero, Vector3.forward, .085f, .125f, .34f, 10);
                    duct.AttachInAircraftFrame("Internal_ExhaustDuct_" + side, aircraft, tail, corePos, size, SkylarkMeshKit.Ceramic, nodes, castShadows: false);

                    var glow = new SkylarkMeshKit.Builder();
                    glow.Cylinder(new Vector3(0f, 0f, .06f), new Vector3(0f, 0f, .16f), .078f, .070f, 10);
                    glow.AttachInAircraftFrame("ExhaustGlow_" + side, aircraft, tail, corePos, size, SkylarkMeshKit.LampBase, nodes, castShadows: false);
                }
            }
        }

        private static void BuildIntakeVanes(Transform aircraft, Dictionary<string, Transform> nodes, float size)
        {
            foreach (string side in new[] { "L", "R" })
            {
                if (!nodes.TryGetValue("Intake_" + side, out Transform intake) || !nodes.TryGetValue("Intake_Door_" + side, out Transform door)) continue;
                float sign = side == "L" ? -1f : 1f;
                Vector3 throat = door.position + aircraft.TransformVector(new Vector3(sign * .02f, -.16f, -.28f) * size);
                var vanes = new SkylarkMeshKit.Builder();
                for (int i = -1; i <= 1; i++)
                    vanes.Box(new Vector3(i * .048f, 0f, 0f), new Vector3(.012f, .24f, .32f), Quaternion.Euler(0f, sign * 18f, 0f));
                vanes.AttachInAircraftFrame("Internal_IntakeVanes_" + side, aircraft, intake, throat, size, SkylarkMeshKit.Ceramic, nodes, castShadows: false);
            }
        }

        // Ducts sit out from the fuselage (the front pair a touch higher) so the canard pods and rear arms end clear of the blade
        // tips; a pivot shaft on the swivel axis (duct local x) bridges cowl and support tip, so it stays put as the duct turns.
        private const float DuctSpread = .30f, FrontDuctLift = .06f, CowlRadius = 1.15f; // CowlRadius: SkylarkDucts' cowl, duct units

        private static void BuildFanTrunnions(Transform aircraft, Dictionary<string, Transform> nodes, float size)
        {
            foreach (string suffix in new[] { "FL", "FR", "RL", "RR" })
            {
                if (!nodes.TryGetValue("Duct_" + suffix, out Transform duct)) continue;
                float sign = suffix.EndsWith("L") ? -1f : 1f;
                duct.position += aircraft.TransformVector(new Vector3(sign * DuctSpread, suffix[0] == 'F' ? FrontDuctLift : 0f, 0f) * size);

                MeshFilter filter = duct.parent != null ? duct.parent.GetComponent<MeshFilter>() : null;
                Mesh support = filter != null ? filter.sharedMesh : null;
                if (support == null || !support.isReadable) continue;
                // The support's tip is its vertex nearest the duct along the pivot axis.
                Matrix4x4 toDuct = duct.worldToLocalMatrix * duct.parent.localToWorldMatrix;
                float tip = float.MaxValue;
                foreach (Vector3 vertex in support.vertices)
                {
                    Vector3 p = toDuct.MultiplyPoint3x4(vertex);
                    if (Mathf.Abs(p.y) < .3f && Mathf.Abs(p.z) < .3f && Mathf.Abs(p.x) < Mathf.Abs(tip)) tip = p.x;
                }
                if (tip == float.MaxValue || Mathf.Abs(tip) < CowlRadius) continue;

                float side = Mathf.Sign(tip);
                var trunnion = new SkylarkMeshKit.Builder();
                trunnion.Cylinder(new Vector3(side * (CowlRadius - .03f), 0f, 0f), new Vector3(tip + side * .04f, 0f, 0f), .07f, .07f, 14);
                trunnion.Cylinder(new Vector3(side * (CowlRadius - .02f), 0f, 0f), new Vector3(side * (CowlRadius + .035f), 0f, 0f), .115f, .115f, 16);
                trunnion.Attach("Fittings_DuctTrunnion_" + suffix, duct, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.DarkAlloy, duct.gameObject.layer, castShadows: false);
            }
        }

        private static void BuildMastDetail(Transform aircraft, Dictionary<string, Transform> nodes, float size)
        {
            if (!nodes.TryGetValue("C2_Mast", out Transform mast)) return;

            var collar = new SkylarkMeshKit.Builder();
            collar.HollowRing(Vector3.zero, Vector3.up, .078f, .115f, .045f, 10);
            collar.AttachInAircraftFrame("Fittings_MastCollar", aircraft, mast.parent, mast.position + aircraft.up * (.01f * size), size, SkylarkMeshKit.Ceramic, castShadows: false);

            var head = new SkylarkMeshKit.Builder();
            head.Box(new Vector3(0f, .18f, 0f), new Vector3(.024f, .10f, .14f));
            head.Box(new Vector3(0f, .10f, -.03f), new Vector3(.13f, .035f, .07f));
            head.AttachInAircraftFrame("Fittings_MastHead", aircraft, mast, mast.position, size, SkylarkMeshKit.DarkAlloy, castShadows: false);

            var beacon = new SkylarkMeshKit.Builder();
            beacon.Cylinder(new Vector3(0f, .235f, 0f), new Vector3(0f, .255f, 0f), .024f, .018f, 8);
            beacon.AttachInAircraftFrame("C2_Mast_Beacon", aircraft, mast, mast.position, size, SkylarkMeshKit.LampBase, nodes, castShadows: false);
        }
    }
}
