using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Skylark
{
    internal static class SkylarkExterior
    {
        internal static void Refit(Transform aircraft, Dictionary<string, Transform> nodes)
        {
            float size = SkylarkTemplate.Scale / 1.15f;
            SkylarkCanopyProfile.Refit(aircraft, nodes, size);
            FitChin(aircraft, nodes, size);
            FitOptics(aircraft, nodes, size);
            FitEnginePanels(aircraft, nodes, size);
            FitAirbrakes(aircraft, nodes, size);
            FitFlapFairings(aircraft, nodes, size);
            FitPylons(aircraft, nodes, size);
            FitStructuralReinforcements(aircraft, nodes, size);
            FitSeatHeadbox(aircraft, nodes, size);
            FitCanopyStruts(aircraft, nodes, size);
            SkylarkInternals.Refit(aircraft, nodes, size);
        }

        private static void FitChin(Transform aircraft, Dictionary<string, Transform> nodes, float size)
        {
            if (!nodes.TryGetValue("GunPosition", out Transform mount) ||
                !nodes.TryGetValue("GunTurret_Yaw", out Transform yaw) ||
                !nodes.TryGetValue("GunTurret_Pitch", out Transform pitch) ||
                !nodes.TryGetValue("GunBarrel", out Transform barrel) ||
                !nodes.TryGetValue("GunMuzzle", out Transform muzzle)) return;

            Vector3 originalMount = mount.position;
            Vector3 barrelTip = barrel.InverseTransformPoint(muzzle.position);
            Vector3 raised = aircraft.TransformVector(new Vector3(0f, .052f, .035f) * size);
            mount.position += raised;
            yaw.position += raised;
            yaw.localScale *= .80f;
            pitch.localScale *= .92f;
            barrel.localScale = Vector3.Scale(barrel.localScale, new Vector3(.86f, .81f, .84f));
            muzzle.position = barrel.TransformPoint(barrelTip);

            var sections = new (float Z, float OuterX, float OuterY, float InnerX, float InnerY)[]
            {
                (-.28f, .257f, .056f, .141f, -.021f),
                (-.14f, .272f, .064f, .132f, -.075f),
                ( .05f, .247f, .081f, .114f, -.079f),
                ( .24f, .213f, .112f, .085f, -.041f),
                ( .47f, .158f, .128f, .063f,  .053f),
                ( .68f, .077f, .133f, .047f,  .093f)
            };
            var shell = new SkylarkMeshKit.Builder();
            for (int side = -1; side <= 1; side += 2)
            {
                for (int i = 1; i < sections.Length; i++)
                {
                    var a = sections[i - 1];
                    var b = sections[i];
                    Vector3 outerA = new Vector3(side * a.OuterX, a.OuterY, a.Z);
                    Vector3 outerB = new Vector3(side * b.OuterX, b.OuterY, b.Z);
                    Vector3 edgeA = new Vector3(side * a.InnerX, a.InnerY, a.Z);
                    Vector3 edgeB = new Vector3(side * b.InnerX, b.InnerY, b.Z);
                    Vector3 lip = new Vector3(-side * .015f, .042f, 0);
                    shell.Quad(outerA, outerB, edgeB, edgeA, new Vector3(side, -1, 0));
                    shell.Quad(edgeA, edgeB, edgeB + lip, edgeA + lip, -side * Vector3.right);
                }
            }
            Transform fairing = shell.AttachInAircraftFrame("ChinFairing", aircraft, nodes["Fuselage_Nose"], originalMount, size, SkylarkMeshKit.Graphite, nodes);

            int gunLayer = fairing.gameObject.layer;
            var bayRoof = new SkylarkMeshKit.Builder();
            bayRoof.Box(new Vector3(0f, .145f, .14f), new Vector3(.21f, .022f, .80f));
            bayRoof.Attach("Fittings_HalberdBay", fairing, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.PrimerInterior, gunLayer, castShadows: false);

            var bayRails = new SkylarkMeshKit.Builder();
            bayRails.Box(new Vector3(-.102f, .075f, .14f), new Vector3(.018f, .12f, .76f));
            bayRails.Box(new Vector3(.102f, .075f, .14f), new Vector3(.018f, .12f, .76f));
            bayRails.Attach("Fittings_HalberdBayRails", fairing, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.DarkAlloy, gunLayer, castShadows: false);
            foreach (int side in new[] { -1, 1 })
            {
                string doorName = side < 0 ? "GunBayDoor_L" : "GunBayDoor_R";
                if (nodes.ContainsKey(doorName)) continue;
                var door = new SkylarkMeshKit.Builder();
                Vector3 hingeA = new Vector3(0f, 0f, -.25f);
                Vector3 hingeB = new Vector3(0f, 0f, .54f);
                Vector3 edgeA = new Vector3(-side * .126f, -.018f, -.25f);
                Vector3 edgeB = new Vector3(-side * .082f, .036f, .54f);
                Vector3 thick = new Vector3(0f, .012f, 0f);
                door.Quad(hingeA, hingeB, edgeB, edgeA, Vector3.down);
                door.Quad(edgeA + thick, edgeB + thick, hingeB + thick, hingeA + thick, Vector3.up);
                door.Quad(edgeA, edgeB, edgeB + thick, edgeA + thick, -side * Vector3.right);
                door.Quad(hingeA + thick, hingeB + thick, hingeB, hingeA, side * Vector3.right);
                door.Quad(hingeA, edgeA, edgeA + thick, hingeA + thick, Vector3.back);
                door.Quad(edgeB, hingeB, hingeB + thick, edgeB + thick, Vector3.forward);
                nodes[doorName] = door.Attach(doorName, fairing, new Vector3(side * .124f, -.066f, .10f), Quaternion.identity, Vector3.one, SkylarkMeshKit.Ceramic, gunLayer);
            }

            for (int i = 0; i < 6; i++)
            {
                string coilName = "GunCoil" + i;
                if (nodes.ContainsKey(coilName)) continue;
                float y = .22f + i * .13f;
                var coil = new SkylarkMeshKit.Builder();
                // Slim enough that the side rails (inner faces at .102) run outside the stack.
                coil.HollowRing(Vector3.zero, Vector3.up, .056f, .084f, .042f, 14);
                nodes[coilName] = coil.Attach(coilName, barrel, new Vector3(0f, y, 0f), Quaternion.identity, Vector3.one, SkylarkMeshKit.CopperCoil, gunLayer);
            }

            var barrelKit = new SkylarkMeshKit.Builder();
            barrelKit.Box(new Vector3(0f, .08f, .01f), new Vector3(.175f, .16f, .135f));
            barrelKit.Box(new Vector3(-.112f, .54f, 0f), new Vector3(.020f, .78f, .036f));
            barrelKit.Box(new Vector3(.112f, .54f, 0f), new Vector3(.020f, .78f, .036f));
            barrelKit.HollowRing(new Vector3(0f, .96f, 0f), Vector3.up, .054f, .086f, .055f, 12);
            barrelKit.Attach("Fittings_HalberdBarrel", barrel, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.DarkAlloy, gunLayer);

            var gimbalKit = new SkylarkMeshKit.Builder();
            gimbalKit.Cylinder(new Vector3(-.155f, 0f, 0f), new Vector3(-.11f, 0f, 0f), .078f, .078f, 12);
            gimbalKit.Cylinder(new Vector3(.11f, 0f, 0f), new Vector3(.155f, 0f, 0f), .078f, .078f, 12);
            gimbalKit.Box(new Vector3(0f, -.13f, .01f), new Vector3(.14f, .12f, .11f));
            gimbalKit.Attach("Fittings_HalberdGimbal", pitch, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.DarkAlloy, gunLayer);

            var opticsKit = new SkylarkMeshKit.Builder();
            opticsKit.Box(new Vector3(-.105f, .11f, -.035f), new Vector3(.048f, .062f, .048f));
            opticsKit.Attach("Fittings_HalberdOptic", pitch, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.Optical, gunLayer, castShadows: false);
        }

        private static void FitOptics(Transform aircraft, Dictionary<string, Transform> nodes, float size)
        {
            if (!nodes.TryGetValue("Sensor_IRST", out Transform sensor)) return;
            var seat = new SkylarkMeshKit.Builder();
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 trailing = new Vector3(side * .015f, .037f, -.208f);
                Vector3 shoulder = new Vector3(side * .149f, .014f, -.073f);
                Vector3 lower = new Vector3(side * .112f, -.023f, .156f);
                Vector3 leading = new Vector3(0f, -.031f, .185f);
                Vector3 aperture = new Vector3(side * .061f, .054f, -.018f);
                seat.Triangle(trailing, shoulder, aperture, Vector3.up);
                seat.Quad(shoulder, lower, leading, aperture, Vector3.up);
            }
            seat.AttachInAircraftFrame("Fittings_OpticalSeat", aircraft, nodes["Fuselage_Nose"], sensor.position, size, SkylarkMeshKit.Ceramic, nodes);
            sensor.position -= aircraft.up * (.023f * size);

            sensor.localScale = Vector3.Scale(sensor.localScale, new Vector3(.92f, 1f, .78f));
            if (sensor.TryGetComponent(out Renderer lens)) lens.sharedMaterial = SkylarkMeshKit.Optical;

            if (nodes.TryGetValue("Fuselage_Nose", out Transform nose))
            {
                var probes = new SkylarkMeshKit.Builder();
                foreach (float side in new[] { -1f, 1f })
                {
                    probes.Box(new Vector3(side * .44f, 0f, 0f), new Vector3(.048f, .014f, .11f), Quaternion.Euler(0f, side * 14f, 0f));
                    probes.Cylinder(new Vector3(side * .46f, 0f, .04f), new Vector3(side * .49f, 0f, .13f), .006f, .0025f, 6);
                }
                probes.AttachInAircraftFrame("Fittings_NoseProbes", aircraft, nose,
                    nose.position + aircraft.TransformVector(new Vector3(0f, -.04f, 1.08f) * size), size, SkylarkMeshKit.DarkAlloy, nodes, castShadows: false);
            }
        }

        private static void FitEnginePanels(Transform aircraft, Dictionary<string, Transform> nodes, float size)
        {
            Transform engine = nodes["Fuselage_Engine"];
            var covers = new SkylarkMeshKit.Builder();
            var slots = new SkylarkMeshKit.Builder();
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 upperRear = new Vector3(side * .292f, .413f, -1.23f);
                Vector3 upperFront = new Vector3(side * .349f, .498f, -.55f);
                Vector3 lowerFront = new Vector3(side * .506f, .352f, -.60f);
                Vector3 lowerRear = new Vector3(side * .432f, .293f, -1.27f);
                covers.Quad(upperRear, upperFront, lowerFront, lowerRear, Vector3.up);
                for (int i = 0; i < 3; i++)
                {
                    float station = .23f + .24f * i;
                    Vector3 start = Vector3.Lerp(upperRear, upperFront, station);
                    Vector3 end = Vector3.Lerp(lowerRear, lowerFront, station);
                    Vector3 strip = Vector3.Lerp(end, start, .16f);
                    start = Vector3.Lerp(start, end, .17f);
                    Vector3 setback = new Vector3(side * .019f, -.013f, -.038f);
                    Vector3 raise = new Vector3(side * .004f, .005f, 0f);
                    slots.Quad(start + raise, strip + raise, strip + setback + raise, start + setback + raise, Vector3.up);
                }
            }
            covers.AttachInAircraftFrame("Fittings_TurbineCovers", aircraft, engine, engine.position, size, SkylarkMeshKit.Graphite, nodes);
            slots.AttachInAircraftFrame("Fittings_TurbineSlots", aircraft, engine, engine.position, size, SkylarkMeshKit.Ceramic, nodes);
        }

        private static void FitAirbrakes(Transform aircraft, Dictionary<string, Transform> nodes, float size)
        {
            if (!nodes.TryGetValue("Fuselage_Engine", out Transform engine)) return;

            Quaternion slope = Quaternion.Euler(-13f, 0f, 0f);
            foreach (string side in new[] { "L", "R" })
            {
                float sign = side == "L" ? -1f : 1f;
                Vector3 hingeWorld = engine.position + aircraft.TransformVector(new Vector3(sign * .215f, .468f, -1.20f) * size);
                Transform hinge = SkylarkTemplate.Empty("Airbrake_" + side, engine, hingeWorld);
                hinge.rotation = aircraft.rotation * slope;
                hinge.localScale = Vector3.one * size;
                hinge.gameObject.layer = engine.gameObject.layer;

                var petal = new SkylarkMeshKit.Builder();
                petal.BevelBox(new Vector3(0f, -.008f, -.22f), new Vector3(.155f, .016f, .42f), .004f);
                petal.Attach("AirbrakePetal_" + side, hinge, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.Graphite, engine.gameObject.layer);
                nodes["Airbrake_" + side] = hinge;

                var well = new SkylarkMeshKit.Builder();
                well.Box(new Vector3(0f, -.024f, -.22f), new Vector3(.145f, .014f, .39f));
                well.Attach("Fittings_AirbrakeWell_" + side, engine, hinge.localPosition, hinge.localRotation, Vector3.one * size, SkylarkMeshKit.PrimerInterior, engine.gameObject.layer, castShadows: false);

                Transform basePin = SkylarkTemplate.Empty("AirbrakeBasePin_" + side, engine,
                    hingeWorld + aircraft.TransformVector(new Vector3(0f, -.035f, -.24f) * size));
                Transform lugPin = SkylarkTemplate.Empty("AirbrakeLugPin_" + side, hinge,
                    hingeWorld + aircraft.TransformVector(new Vector3(0f, -.018f, -.28f) * size));
                var ram = new SkylarkMeshKit.Builder();
                ram.Cylinder(Vector3.zero, Vector3.forward * .22f, .012f, .012f, 8);
                Transform piston = ram.Attach("AirbrakePiston_" + side, basePin, Vector3.zero, Quaternion.identity, Vector3.one * size, SkylarkMeshKit.Chrome, engine.gameObject.layer, castShadows: false);
                nodes["AirbrakePiston_" + side] = piston;
                nodes["AirbrakeLug_" + side] = lugPin;
            }
        }

        private static void FitFlapFairings(Transform aircraft, Dictionary<string, Transform> nodes, float size)
        {
            foreach (string side in new[] { "L", "R" })
            {
                if (!nodes.TryGetValue("Wing_" + side, out Transform wing) || !nodes.TryGetValue("Flap_" + side, out Transform flap)) continue;
                float sign = side == "L" ? -1f : 1f;
                var fairing = new SkylarkMeshKit.Builder();
                fairing.Box(new Vector3(sign * .16f, -.032f, -.04f), new Vector3(.052f, .048f, .38f));
                fairing.Box(new Vector3(-sign * .16f, -.032f, -.04f), new Vector3(.052f, .048f, .38f));
                fairing.AttachInAircraftFrame("Fittings_FlapTrack_" + side, aircraft, wing, flap.position, size, SkylarkMeshKit.Ceramic);
            }
        }

        private static void FitCanopyStruts(Transform aircraft, Dictionary<string, Transform> nodes, float size)
        {
            if (!nodes.TryGetValue("Fuselage_Cockpit", out Transform cockpit) || !nodes.TryGetValue("Canopy_Frame", out Transform canopyFrame)) return;
            int extLayer = cockpit.gameObject.layer;
            foreach (string side in new[] { "L", "R" })
            {
                float sign = side == "L" ? -1f : 1f;
                Vector3 sillPos = cockpit.position + aircraft.TransformVector(new Vector3(sign * .46f, .30f, .24f) * size);
                Vector3 bowPos = cockpit.position + aircraft.TransformVector(new Vector3(sign * .45f, .44f, .62f) * size);
                Transform sillPin = SkylarkTemplate.Empty("CanopyStrutBase_" + side, cockpit, sillPos);
                Transform bowPin = SkylarkTemplate.Empty("CanopyStrutLug_" + side, canopyFrame, bowPos);
                sillPin.gameObject.layer = extLayer;
                bowPin.gameObject.layer = extLayer;

                var cyl = new SkylarkMeshKit.Builder();
                cyl.Cylinder(Vector3.zero, Vector3.forward * .32f, .013f, .013f, 8);
                Transform barrel = cyl.Attach("CanopyStrutBarrel_" + side, sillPin, Vector3.zero, Quaternion.identity, Vector3.one * size, SkylarkMeshKit.DarkAlloy, extLayer, castShadows: false);
                barrel.gameObject.SetActive(false);

                var rod = new SkylarkMeshKit.Builder();
                rod.Cylinder(Vector3.zero, Vector3.forward * .30f, .008f, .008f, 8);
                Transform piston = rod.Attach("CanopyStrutRod_" + side, bowPin, Vector3.zero, Quaternion.identity, Vector3.one * size, SkylarkMeshKit.Chrome, extLayer, castShadows: false);
                piston.gameObject.SetActive(false);

                nodes["CanopyStrutBarrel_" + side] = barrel;
                nodes["CanopyStrutRod_" + side] = piston;
                nodes["CanopyStrutBasePin_" + side] = sillPin;
                nodes["CanopyStrutBowPin_" + side] = bowPin;
            }
        }

        private static void FitPylons(Transform aircraft, Dictionary<string, Transform> nodes, float size)
        {
            // Relocate Pylon_L/R and Pylon_Mid_L/R out of the front duct-fan sweep (Duct_FL/FR occupy X +/-0.90..3.20 m):
            // - Inner stations (L1/R1) move inboard to conformal fuselage-cheek positions (+/-0.52 m, inboard of GearDoor_Inboard at +/-0.74 m),
            //   reparented to the fuselage keel so heavy single stores avoid wing bending and fire >0.63 m clear of the front fans.
            // - Outboard stations (L3/R3) move outboard to the box-wing structural corner (+/-3.66 m under Sidepod outer spar),
            //   giving wide multi-racks >0.62 m center (>0.34 m rack-edge) clearance past the front fans across all 0..170 deg duct tilts.
            Transform keel = nodes.TryGetValue("SkylarkVisuals", out Transform visuals) ? visuals : aircraft;
            void MovePylon(string pylonName, string anchorName, Vector3 targetPylonPos, Transform reparentTo)
            {
                if (!nodes.TryGetValue(pylonName, out Transform pylon)) return;
                Vector3 worldTarget = aircraft.TransformPoint(targetPylonPos * size);
                Vector3 delta = worldTarget - pylon.position;
                if (reparentTo != null && pylon.parent != reparentTo)
                    pylon.SetParent(reparentTo, true);
                pylon.position = worldTarget;
                if (nodes.TryGetValue(pylonName + "_LOD", out Transform lod) && lod != null)
                {
                    if (reparentTo != null && lod.parent != reparentTo)
                        lod.SetParent(reparentTo, true);
                    lod.position += delta;
                }
                if (nodes.TryGetValue(anchorName, out Transform anchor) && anchor != null && !anchor.IsChildOf(pylon))
                    anchor.position += delta;
            }

            foreach (string side in new[] { "L", "R" })
            {
                float sign = side == "L" ? -1f : 1f;
                MovePylon("Pylon_" + side, "Hardpoint_" + side + "1", new Vector3(sign * .520f, -.588f, -1.150f), keel);
                MovePylon("Pylon_Mid_" + side, "Hardpoint_" + side + "3", new Vector3(sign * 3.660f, -.451f, -1.920f), null);

                // Middle-wing drop/pod pylon under Sidepod_L/R (X +/-2.25 m, inside the front-fan span):
                // restricted strictly to downward-ejecting light bombs and defensive pods (AEGIS / ALE-X / ECM) that never launch forward into the fans.
                if (nodes.TryGetValue("Sidepod_" + side, out Transform sidepod) && !nodes.ContainsKey("Hardpoint_" + side + "4"))
                {
                    Vector3 anchorWorld = aircraft.TransformPoint(new Vector3(sign * 2.250f, -.560f, -1.480f) * size);
                    var dropPylon = new SkylarkMeshKit.Builder();
                    // Flush root mounting shoe anchored into Sidepod lower skin (Y -0.40 m), aerodynamic pylon body, BRU ejector beam & sway braces
                    dropPylon.BevelBox(new Vector3(0f, .168f, 0f), new Vector3(.135f, .042f, .82f), .006f);
                    dropPylon.BevelBox(new Vector3(0f, .092f, 0f), new Vector3(.082f, .148f, .68f), .008f);
                    dropPylon.BevelBox(new Vector3(0f, .026f, 0f), new Vector3(.092f, .042f, .52f), .005f);
                    dropPylon.BevelBox(new Vector3(0f, .010f, -.14f), new Vector3(.170f, .024f, .036f), .004f);
                    dropPylon.BevelBox(new Vector3(0f, .010f, .14f), new Vector3(.170f, .024f, .036f), .004f);
                    Transform pylonNode = dropPylon.AttachInAircraftFrame("Pylon_Drop_" + side, aircraft, sidepod, anchorWorld, size, SkylarkMeshKit.DarkAlloy, nodes);
                    Transform hpNode = SkylarkTemplate.Empty("Hardpoint_" + side + "4", pylonNode, anchorWorld);
                    hpNode.gameObject.layer = sidepod.gameObject.layer;
                    nodes["Hardpoint_" + side + "4"] = hpNode;
                }
            }

            void DressPylon(string pylonName, string anchorName, float halfSpan, float rootLift)
            {
                if (!nodes.TryGetValue(pylonName, out Transform pylon) || !nodes.TryGetValue(anchorName, out Transform anchor)) return;
                var rack = new SkylarkMeshKit.Builder();
                rack.BevelBox(new Vector3(0f, .034f, 0f), new Vector3(.088f, .048f, halfSpan * 1.62f), .006f);
                rack.BevelBox(new Vector3(0f, .012f, -halfSpan * .52f), new Vector3(.175f, .026f, .038f), .004f);
                rack.BevelBox(new Vector3(0f, .012f, halfSpan * .52f), new Vector3(.175f, .026f, .038f), .004f);
                // Structural root mounting shoe + sway-brace lugs tying pylon rack into fuselage keel / lower-wing spar
                rack.BevelBox(new Vector3(0f, rootLift, 0f), new Vector3(.145f, .040f, halfSpan * 1.95f), .006f);
                rack.Cylinder(new Vector3(.036f, .015f, .06f), new Vector3(.036f, .055f, .16f), .010f, .010f, 8);
                rack.AttachInAircraftFrame("Fittings_" + pylonName + "_Rack", aircraft, pylon, anchor.position, size, SkylarkMeshKit.DarkAlloy);
            }
            DressPylon("Pylon_L", "Hardpoint_L1", .26f, .175f);
            DressPylon("Pylon_R", "Hardpoint_R1", .26f, .175f);
            DressPylon("Pylon_Mid_L", "Hardpoint_L3", .26f, .148f);
            DressPylon("Pylon_Mid_R", "Hardpoint_R3", .26f, .148f);
            DressPylon("Pylon_C", "Hardpoint_C", .30f, .085f);

            foreach (string side in new[] { "L", "R" })
            {
                if (!nodes.TryGetValue("Rail_" + side, out Transform rail) || !nodes.TryGetValue("Hardpoint_" + side + "2", out Transform hp)) continue;
                float sign = side == "L" ? 1f : -1f;
                var shoe = new SkylarkMeshKit.Builder();
                shoe.BevelBox(new Vector3(sign * .018f, 0f, 0f), new Vector3(.038f, .056f, .64f), .004f);
                shoe.BevelBox(new Vector3(sign * .022f, 0f, .33f), new Vector3(.030f, .042f, .065f), .004f);
                shoe.AttachInAircraftFrame("Fittings_Rail_" + side + "_Shoe", aircraft, rail, hp.position, size, SkylarkMeshKit.DarkAlloy);
            }
        }

        // Real-world airframe structural reinforcements: box-wing tip corner load-transfer gussets,
        // canard/rear-arm root spar cuffs + armored HV power/hydraulic feed conduits to the 4 duct trunnions,
        // dorsal intake boundary-layer splitters, and tail exhaust thermal diffuser shroud.
        private static void FitStructuralReinforcements(Transform aircraft, Dictionary<string, Transform> nodes, float size)
        {
            foreach (string side in new[] { "L", "R" })
            {
                float sign = side == "L" ? -1f : 1f;

                if (nodes.TryGetValue("Endplate_" + side, out Transform endplate))
                {
                    var gussets = new SkylarkMeshKit.Builder();
                    // Upper Wing<->Endplate structural corner load-transfer bracket & ribs
                    gussets.BevelBox(new Vector3(sign * 3.855f, .255f, -1.58f), new Vector3(.145f, .105f, .68f), .008f);
                    gussets.BevelBox(new Vector3(sign * 3.885f, .175f, -1.36f), new Vector3(.080f, .145f, .045f), .004f);
                    gussets.BevelBox(new Vector3(sign * 3.885f, .175f, -1.80f), new Vector3(.080f, .145f, .045f), .004f);
                    // Lower Sidepod<->Endplate structural corner gusset tying the outboard pylon spar into the closed box-wing
                    gussets.BevelBox(new Vector3(sign * 3.845f, -.385f, -1.94f), new Vector3(.175f, .095f, .54f), .008f);
                    gussets.BevelBox(new Vector3(sign * 3.885f, -.295f, -1.78f), new Vector3(.080f, .135f, .045f), .004f);
                    gussets.BevelBox(new Vector3(sign * 3.885f, -.295f, -2.10f), new Vector3(.080f, .135f, .045f), .004f);
                    gussets.AttachInAircraftFrame("Fittings_BoxWingGusset_" + side, aircraft, endplate, aircraft.position, size, SkylarkMeshKit.DarkAlloy, nodes);
                }

                if (nodes.TryGetValue("Canard_" + side, out Transform canard))
                {
                    var cuff = new SkylarkMeshKit.Builder();
                    // Deep root bending-moment spar collar + armored HV busbar/hydraulic conduit into the front rotary trunnion
                    cuff.BevelBox(new Vector3(sign * .455f, .105f, 3.24f), new Vector3(.17f, .21f, .52f), .010f);
                    cuff.Cylinder(new Vector3(sign * .44f, .085f, 3.16f), new Vector3(sign * .98f, .165f, 2.99f), .044f, .036f, 10);
                    cuff.Cylinder(new Vector3(sign * .46f, .030f, 3.20f), new Vector3(sign * .96f, .105f, 3.04f), .024f, .020f, 8);
                    cuff.AttachInAircraftFrame("Fittings_CanardSpar_" + side, aircraft, canard, aircraft.position, size, SkylarkMeshKit.DarkAlloy, nodes);
                }

                if (nodes.TryGetValue("Arm_R" + side, out Transform arm))
                {
                    var cuff = new SkylarkMeshKit.Builder();
                    // Rear-arm root spar fairing + armored HV/hydraulic feed tube up to the high-mounted rear duct trunnion
                    cuff.BevelBox(new Vector3(sign * .44f, .46f, -3.26f), new Vector3(.20f, .24f, .54f), .012f);
                    cuff.Cylinder(new Vector3(sign * .44f, .46f, -3.28f), new Vector3(sign * 1.40f, 1.11f, -3.54f), .048f, .038f, 10);
                    cuff.Cylinder(new Vector3(sign * .48f, .39f, -3.22f), new Vector3(sign * 1.38f, 1.03f, -3.48f), .026f, .022f, 8);
                    cuff.AttachInAircraftFrame("Fittings_RearArmSpar_" + side, aircraft, arm, aircraft.position, size, SkylarkMeshKit.DarkAlloy, nodes);
                }

                if (nodes.TryGetValue("Intake_" + side, out Transform intake))
                {
                    var splitter = new SkylarkMeshKit.Builder();
                    // Boundary-layer diverter plate & stand-off ramp separating fuselage boundary layer from turbine inlet
                    splitter.BevelBox(new Vector3(sign * .355f, .725f, -.335f), new Vector3(.024f, .255f, .22f), .004f);
                    splitter.BevelBox(new Vector3(sign * .325f, .725f, -.375f), new Vector3(.048f, .195f, .12f), .004f);
                    splitter.AttachInAircraftFrame("Fittings_IntakeSplitter_" + side, aircraft, intake, aircraft.position, size, SkylarkMeshKit.Graphite, nodes, castShadows: false);
                }
            }

            if (nodes.TryGetValue("Fuselage_Tail", out Transform tail))
            {
                var shield = new SkylarkMeshKit.Builder();
                // Dorsal & ventral exhaust thermal diffuser lips shielding tail structure and V-fin roots from turbine plume
                shield.BevelBox(new Vector3(0f, .265f, -4.96f), new Vector3(.76f, .036f, .34f), .006f);
                shield.BevelBox(new Vector3(0f, -.088f, -4.96f), new Vector3(.72f, .030f, .32f), .006f);
                shield.AttachInAircraftFrame("Fittings_ExhaustShield", aircraft, tail, aircraft.position, size, SkylarkMeshKit.DarkAlloy, nodes);
            }
        }

        private static void FitSeatHeadbox(Transform aircraft, Dictionary<string, Transform> nodes, float size)
        {
            if (!nodes.TryGetValue("pilot", out Transform pilot) || !nodes.TryGetValue("Fuselage_Cockpit", out Transform cockpit)) return;
            int extLayer = cockpit.gameObject.layer;
            var seat = new SkylarkMeshKit.Builder();
            Vector3 headbox = new Vector3(0f, .47f, -.16f);
            seat.BevelBox(headbox, new Vector3(.23f, .24f, .14f), .012f);
            seat.BevelBox(new Vector3(-.10f, .59f, -.17f), new Vector3(.032f, .06f, .05f), .005f);
            seat.BevelBox(new Vector3(.10f, .59f, -.17f), new Vector3(.032f, .06f, .05f), .005f);
            seat.BevelBox(new Vector3(0f, .24f, -.18f), new Vector3(.28f, .36f, .09f), .010f);
            seat.AttachInAircraftFrame("Cockpit_Ext_Headbox", aircraft, cockpit, pilot.position, size, SkylarkMeshKit.Ceramic);
            Transform node = cockpit.Find("Cockpit_Ext_Headbox");
            if (node != null) node.gameObject.layer = extLayer;
        }
    }
}
