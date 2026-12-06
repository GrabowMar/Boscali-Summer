using System.Collections.Generic;
using System.IO.Compression;
using System.IO;
using System;
using UnityEngine.Rendering;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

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

// Rebuilds each duct as a slim, fast-looking lift fan in the airframe's faceted design language: a thin lathed aerofoil
// shroud (tight radiused lip carrying a satin erosion strip, a 10-sided faceted cowl between a crisp chine ridge and an aft
// chine, a fine trailing edge), a slender fixed tail cone held by nine swept stators, a pointed spinner and seven scimitar
// blades on Rotor_<s> (so the blur swap still hides them).
// Duct space: axis +Z is the inlet, the rotor plane sits at z = .02, the shroud spans z +.15..-.27 and r 1.075..1.15: the
// prefab ring's outer diameter on a shorter chord than its z +.18..-.30 (SkylarkGeometry's shroud hitboxes match it).
// The prefab ring, spokes and hub pod are dropped. Runs before SkylarkMaterials.Refit (inside RefitAirframe), so
// DuctShroud_* joins the duct's native damage list.
internal static class SkylarkDucts
{
    private const int Segments = 80, MidSegments = 40, LodSegments = 24, Facets = 10, HubSegments = 28, HubMidSegments = 20, Blades = 7, Stators = 9;
    private const float Throat = 1.075f, ThroatTop = .05f, ThroatEnd = -.03f, Cowl = 1.15f, ChineZ = .04f, LipZ = .12f, LipR = 1.11f, Nose = .03f;
    private const float AftChineZ = -.14f, AftChineR = 1.138f, FacetTop = .07f;
    private const float TeZ = -.27f, TeIn = 1.10f, TeOut = 1.112f, TipRadius = 1.06f, HubRadius = .16f, RotorZ = .02f, PatchUv = .0002f;
    private const int Liner = 0, Strip = 1, Skin = 2, Exit = 3;
    // Aerofoil ring, trailing edge round the upper surface to the leading edge and back along the lower one.
    private static readonly float[] FoilX = { 1f, .8f, .6f, .4f, .22f, .1f, .03f, 0f, .03f, .1f, .22f, .4f, .6f, .8f };

    internal static void Build(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        Mesh shroud = Shroud(Segments), shroudMid = Shroud(MidSegments), shroudLod = Shroud(LodSegments);
        Mesh liner = Subset(shroud, "BS_Skylark_DuctLiner", Liner, Strip, Exit);
        Mesh linerMid = Subset(shroudMid, "BS_Skylark_DuctLiner_Mid", Liner, Strip, Exit);
        Mesh linerLod = Subset(shroudLod, "BS_Skylark_DuctLiner_LOD", Liner, Strip, Exit);
        Mesh body = CentreBody(HubSegments), bodyMid = CentreBody(HubMidSegments), bodyLod = CentreBody(16);
        Material[] linerMaterials = { SkylarkMeshKit.DuctLiner, SkylarkMeshKit.SatinTitanium, SkylarkMeshKit.DuctExit };
        Material[] bodyMaterials = { SkylarkMeshKit.DuctLiner, SkylarkMeshKit.Graphite };
        string[] suffixes = { "FL", "FR", "RL", "RR" };
        for (int d = 0; d < suffixes.Length; d++)
        {
            string suffix = suffixes[d];
            Transform duct = nodes["Duct_" + suffix];
            int layer = duct.gameObject.layer;
            Renderer ring = duct.GetComponent<Renderer>();
            if (ring == null || ring.sharedMaterial == null) throw new InvalidOperationException("Skylark Duct_" + suffix + " has no skin renderer.");
            Vector2[] skinUv = RingUv(ReadableMesh(duct), ring.sharedMaterial);
            ClearPrefab(duct);
            if (nodes.TryGetValue("Duct_" + suffix + "_LOD", out Transform lod)) ClearPrefab(lod);

            // The cowl keeps the prefab skin material, so SkylarkMaterials.Refit gives it native damage and the livery colour;
            // every vertex samples a patch a couple of texels wide round one ring texel, so the atlas cannot paint stray panel art
            // over the lathe yet the UVs keep a real gradient (a constant UV leaves the skin shader's tangent frame degenerate).
            foreach ((Mesh source, string name, bool shadows) in new[]
            {
                (shroud, "DuctShroud_" + suffix, true),
                (shroudMid, "LodMid_DuctShroud_" + suffix, false),
                (shroudLod, "DuctShroud_" + suffix + "_LOD", false)
            })
            {
                Mesh cowl = Subset(source, "BS_Skylark_DuctCowl", Skin);
                var lathe = new List<Vector2>();
                cowl.GetUVs(0, lathe);
                for (int channel = 0; channel < skinUv.Length; channel++)
                {
                    var mapped = new Vector2[lathe.Count];
                    Vector2 baseUv = skinUv[channel];
                    for (int u = 0; u < lathe.Count; u++)
                        mapped[u] = baseUv + new Vector2(lathe[u].x / 16f, lathe[u].y / 4f) * PatchUv;
                    cowl.SetUVs(channel, mapped);
                }
                cowl.RecalculateTangents();
                nodes[name] = Attach(name, duct, cowl, new[] { ring.sharedMaterial }, layer, shadows);
            }
            nodes["DuctLiner_" + suffix] = Attach("DuctLiner_" + suffix, duct, liner, linerMaterials, layer, true);
            nodes["LodMid_DuctLiner_" + suffix] = Attach("LodMid_DuctLiner_" + suffix, duct, linerMid, linerMaterials, layer, false);
            nodes["DuctLiner_" + suffix + "_LOD"] = Attach("DuctLiner_" + suffix + "_LOD", duct, linerLod, linerMaterials, layer, false);
            nodes["DuctHub_" + suffix] = Attach("DuctHub_" + suffix, duct, body, bodyMaterials, layer, true);
            nodes["LodMid_DuctHub_" + suffix] = Attach("LodMid_DuctHub_" + suffix, duct, bodyMid, bodyMaterials, layer, false);
            nodes["DuctHub_" + suffix + "_LOD"] = Attach("DuctHub_" + suffix + "_LOD", duct, bodyLod, bodyMaterials, layer, false);

            foreach (string side in new[] { "_A", "_B" })
                if (nodes.TryGetValue("ExitVane_" + suffix + side, out Transform vane) && vane != null) BuildExitVane(duct, vane);

            Transform rotor = nodes["Rotor_" + suffix];
            // Blade handedness follows the spin SkylarkAnimation gives this rotor (FL and RR turn +phase about the rotor's forward).
            float spin = (d == 0 || d == 3 ? 1f : -1f) * Mathf.Sign(duct.InverseTransformDirection(rotor.forward).z);
            nodes["Fittings_DuctStators_" + suffix] = Attach("Fittings_DuctStators_" + suffix, duct, StatorRing(spin), new[] { SkylarkMeshKit.DuctExit }, layer, true);
            nodes["Fittings_DuctStatorCollars_" + suffix] = StatorCollars(spin).Attach("Fittings_DuctStatorCollars_" + suffix, duct, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.DarkAlloy, layer, false);
            float outboard = duct.InverseTransformPoint(aircraft.transform.position).x > 0f ? -1f : 1f;
            nodes["Fittings_DuctSeams_" + suffix] = Seams(outboard).Attach("Fittings_DuctSeams_" + suffix, duct, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.DuctExit, layer, false);
            nodes["Fittings_DuctActuator_" + suffix] = Actuator(outboard).Attach("Fittings_DuctActuator_" + suffix, duct, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.Graphite, layer, false);

            // The blur disc was sized for the prefab blades; grow it to the new tip radius, then swap the blade mesh. The prefab hub
            // pod (shown with the blur) is emptied: the slim spinner stays visible at every speed.
            float grow = TipGrowth(duct, rotor);
            var scaled = new List<Transform>(2);
            foreach (Transform part in new[] { rotor, nodes["Rotor_" + suffix + "_Blur"] })
            {
                bool isChild = false;
                for (int s = 0; s < scaled.Count; s++)
                    if (part.IsChildOf(scaled[s])) { isChild = true; break; }
                if (isChild) continue;
                part.localScale = Vector3.Scale(part.localScale, new Vector3(grow, grow, 1f));
                scaled.Add(part);
            }
            rotor.GetComponent<MeshFilter>().sharedMesh = Into(BladeDisc(spin), duct, rotor);
            rotor.GetComponent<Renderer>().sharedMaterials = new[] { SkylarkMeshKit.FanComposite };
            MeshFilter hub = nodes["Rotor_" + suffix + "_Hub"].GetComponent<MeshFilter>();
            if (hub != null) hub.sharedMesh = new Mesh { name = "BS_Skylark_RotorHubEmpty", hideFlags = HideFlags.DontUnloadUnusedAsset };
            Attach("Rotor_" + suffix + "_Spinner", rotor, Into(Spinner(), duct, rotor), new[] { SkylarkMeshKit.SpinnerGrey, SkylarkMeshKit.Graphite }, layer, false);
        }
    }

    private static Mesh ReadableMesh(Transform node)
    {
        MeshFilter filter = node.GetComponent<MeshFilter>();
        if (filter == null || filter.sharedMesh == null || !filter.sharedMesh.isReadable)
            throw new InvalidOperationException("Skylark " + node.name + " needs a readable mesh to swap its duct ring.");
        return filter.sharedMesh;
    }

    // Every UV channel (the skin shader reads more than uv0) of the ring vertex sitting in the lightest plain grey patch of the
    // colour atlas (a 5x5 texel neighbourhood, so panel lines and stencils are skipped): the cowl then wears the airframe's
    // light skin grey instead of a dark panel-edge texel. Falls back to the outer-wall vertex nearest mid-depth.
    private static Vector2[] RingUv(Mesh mesh, Material skin)
    {
        Vector3[] v = mesh.vertices;
        int best = -1;
        for (int i = 0; i < v.Length; i++)
            if (new Vector2(v[i].x, v[i].y).magnitude > 1.1f && (best < 0 || Mathf.Abs(v[i].z + .06f) < Mathf.Abs(v[best].z + .06f))) best = i;
        if (best < 0) throw new InvalidOperationException("Skylark duct mesh has no outer ring wall.");
        Texture color = skin.HasProperty("_BaseMap") ? skin.GetTexture("_BaseMap") : skin.HasProperty("_Basecolor") ? skin.GetTexture("_Basecolor") : null;
        var uv0 = new List<Vector2>();
        mesh.GetUVs(0, uv0);
        if (color != null && uv0.Count == v.Length)
        {
            const int size = 256;
            Color32[] atlas = Readback(color, size);
            float bestScore = -1f;
            for (int i = 0; i < uv0.Count; i++)
            {
                int x = Mathf.Clamp((int)(Mathf.Repeat(uv0[i].x, 1f) * size), 2, size - 3), y = Mathf.Clamp((int)(Mathf.Repeat(uv0[i].y, 1f) * size), 2, size - 3);
                float score = 1f;
                for (int dy = -2; dy <= 2; dy++)
                    for (int dx = -2; dx <= 2; dx++)
                    {
                        Color32 c = atlas[(y + dy) * size + x + dx];
                        int hi = Math.Max(c.r, Math.Max(c.g, c.b)), lo = Math.Min(c.r, Math.Min(c.g, c.b));
                        score = Mathf.Min(score, hi - lo > 18 || hi > 215 ? 0f : (c.r + c.g + c.b) / 765f);
                    }
                if (score > bestScore) { bestScore = score; best = i; }
            }
        }
        var channels = new List<Vector2>();
        var uv = new List<Vector2>();
        for (int channel = 0; channel < 4; channel++)
        {
            mesh.GetUVs(channel, uv);
            if (uv.Count <= best) break;
            channels.Add(uv[best]);
        }
        return channels.ToArray();
    }

    private static Color32[] Readback(Texture source, int size)
    {
        RenderTexture previous = RenderTexture.active;
        RenderTexture temporary = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
        try
        {
            Graphics.Blit(source, temporary);
            RenderTexture.active = temporary;
            texture.ReadPixels(new Rect(0, 0, size, size), 0, 0, false);
            return texture.GetPixels32();
        }
        finally
        {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(temporary);
            Object.Destroy(texture);
        }
    }

    // Drops every prefab triangle (ring, strut spokes, hub pod) but keeps the vertices, so the renderer, its bounds and its
    // place in the native damage list stay; the lathed shroud, centre body and stators replace what it drew.
    private static void ClearPrefab(Transform node)
    {
        MeshFilter filter = node.GetComponent<MeshFilter>();
        Mesh mesh = Object.Instantiate(ReadableMesh(node));
        mesh.name = filter.sharedMesh.name + "_Cleared";
        for (int s = 0; s < mesh.subMeshCount; s++) mesh.SetTriangles(Array.Empty<int>(), s, false);
        filter.sharedMesh = mesh;
    }

    // Replaces each flat prefab exit vane with a profiled NACA-0012 aerofoil louvre (.18 m chord) and machined end trunnion pins
    // aligned along the vane's existing hinge axis (duct local X), tucked cleanly inside the diffuser exit so SkylarkAnimation
    // yaw deflection (+/-15 deg) clears both the stators and the diffuser liner.
    private static void BuildExitVane(Transform duct, Transform vane)
    {
        MeshFilter filter = vane.GetComponent<MeshFilter>();
        if (filter == null) return;
        vane.localScale = Vector3.one;
        Vector3 lp = vane.localPosition;
        lp.z = -.205f;
        vane.localPosition = lp;

        float y0 = lp.y;
        float zPivot = lp.z;
        float halfSpan = Mathf.Sqrt(Mathf.Max(.04f, TeIn * TeIn - y0 * y0)) - .015f;
        const float chord = .18f;
        const float tc = .12f;
        float zLe = zPivot + chord * .35f;

        var vertices = new List<Vector3>();
        var triangles = new List<int>();
        int ring = FoilX.Length;
        float[] stations = { -halfSpan, -halfSpan * .5f, 0f, halfSpan * .5f, halfSpan };
        for (int s = 0; s < stations.Length; s++)
        {
            float xPos = stations[s];
            for (int i = 0; i < ring; i++)
            {
                float fx = FoilX[i];
                float half = 5f * tc * (.2969f * Mathf.Sqrt(fx) - .126f * fx - .3516f * fx * fx + .2843f * fx * fx * fx - .1036f * fx * fx * fx * fx);
                float y = y0 + chord * (i <= 7 ? half : -half);
                float z = zLe - chord * fx;
                vertices.Add(new Vector3(xPos, y, z));
            }
        }
        void Face(int a, int b, int c, Vector3 outward)
        {
            bool forward = Vector3.Dot(Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]), outward) > 0f;
            triangles.Add(a);
            triangles.Add(forward ? b : c);
            triangles.Add(forward ? c : b);
        }
        for (int s = 0; s + 1 < stations.Length; s++)
        {
            int row = s * ring;
            for (int i = 0; i < ring; i++)
            {
                int j = (i + 1) % ring;
                int a = row + i, b = row + j, c = row + ring + j, d = row + ring + i;
                Vector3 center = new Vector3((stations[s] + stations[s + 1]) * .5f, y0, (vertices[a].z + vertices[b].z) * .5f);
                Vector3 outward = (vertices[a] + vertices[b] + vertices[c] + vertices[d]) * .25f - center;
                Face(a, b, c, outward);
                Face(a, c, d, outward);
            }
        }
        // End caps + machined trunnion pins anchored into the diffuser liner
        foreach (int end in new[] { 0, stations.Length - 1 })
        {
            float dir = end == 0 ? -1f : 1f;
            int row = end * ring;
            int capCenter = vertices.Count;
            vertices.Add(new Vector3(stations[end], y0, zPivot));
            for (int i = 0; i < ring; i++)
                Face(capCenter, row + i, row + (i + 1) % ring, Vector3.right * dir);

            const int pinSides = 8;
            const float pinR = .013f;
            float x0 = stations[end], x1 = stations[end] + dir * .035f;
            int pBase = vertices.Count;
            for (int i = 0; i < pinSides; i++)
            {
                float ang = i * Mathf.PI * 2f / pinSides;
                float py = y0 + Mathf.Cos(ang) * pinR, pz = zPivot + Mathf.Sin(ang) * pinR;
                vertices.Add(new Vector3(x0, py, pz));
                vertices.Add(new Vector3(x1, py, pz));
            }
            for (int i = 0; i < pinSides; i++)
            {
                int next = (i + 1) % pinSides;
                int a0 = pBase + i * 2, b0 = a0 + 1, a1 = pBase + next * 2, b1 = a1 + 1;
                Vector3 outDir = ((vertices[a0] + vertices[a1]) * .5f) - new Vector3(x0, y0, zPivot);
                Face(a0, a1, b1, outDir);
                Face(a0, b1, b0, outDir);
            }
        }

        filter.sharedMesh = Into(FoilMesh("BS_Skylark_ExitVane", vertices, triangles), duct, vane);
        if (vane.TryGetComponent(out Renderer renderer))
            renderer.sharedMaterials = new[] { SkylarkMeshKit.Graphite };
    }

    // Radial scale that brings the prefab blade tips to TipRadius in duct space; never shrinks. Mesh bounds work on unreadable
    // meshes, and a blade disc's bounding box reaches the tip radius along its local x and y axes.
    private static float TipGrowth(Transform duct, Transform rotor)
    {
        MeshFilter filter = rotor.GetComponent<MeshFilter>();
        if (filter == null || filter.sharedMesh == null) throw new InvalidOperationException("Skylark " + rotor.name + " has no blade mesh.");
        Bounds b = filter.sharedMesh.bounds;
        float tip = 0f;
        foreach (Vector3 edge in new[] { Vector3.right * b.extents.x, Vector3.left * b.extents.x, Vector3.up * b.extents.y, Vector3.down * b.extents.y })
        {
            Vector3 p = duct.InverseTransformPoint(rotor.TransformPoint(b.center + edge));
            tip = Mathf.Max(tip, new Vector2(p.x, p.y).magnitude);
        }
        return tip > .01f ? Mathf.Max(1f, TipRadius / tip) : 1f;
    }

    // Re-expresses a duct-space mesh in another transform's space (the scaled, spinning rotor), normals by inverse transpose.
    private static Mesh Into(Mesh mesh, Transform from, Transform to)
    {
        Matrix4x4 m = to.worldToLocalMatrix * from.localToWorldMatrix, n = m.inverse.transpose;
        Vector3[] v = mesh.vertices, normals = mesh.normals;
        for (int i = 0; i < v.Length; i++)
        {
            v[i] = m.MultiplyPoint3x4(v[i]);
            normals[i] = n.MultiplyVector(normals[i]).normalized;
        }
        mesh.vertices = v;
        mesh.normals = normals;
        mesh.RecalculateBounds();
        return mesh;
    }

    // Seven higher-solidity scimitar blades: chord .14 at the root (buried in the spinner), .20 near 60% span, .16 at the tip;
    // 46 deg pitch and 8% thickness at the root, 20 deg and 3.2% at the tip; refined -.20 rad sweep, tips at TipRadius.
    private static Mesh BladeDisc(float spin)
    {
        var vertices = new List<Vector3>();
        var triangles = new List<int>();
        for (int k = 0; k < Blades; k++)
            Foil(vertices, triangles, 8, k * Mathf.PI * 2f / Blades, spin, true, f => (Mathf.Lerp(.11f, TipRadius, f), -spin * .20f * f * f,
                RotorZ - .04f * f * f, Mathf.Lerp(.14f, .16f, f) + .055f * Mathf.Sin(Mathf.PI * Mathf.Pow(f, .78f)),
                Mathf.Lerp(46f, 20f, Mathf.Pow(f, .7f)) * Mathf.Deg2Rad, Mathf.Lerp(.08f, .032f, f), .042f));
        return FoilMesh("BS_Skylark_FanBlades", vertices, triangles);
    }

    // Nine slim cambered exit de-swirl stators (coprime with 7 blades) from the tail cone to the diffuser wall, clearing the exit vanes.
    private static Mesh StatorRing(float spin)
    {
        var vertices = new List<Vector3>();
        var triangles = new List<int>();
        for (int k = 0; k < Stators; k++)
            Foil(vertices, triangles, 4, (k + .5f) * Mathf.PI * 2f / Stators, -spin, false, f =>
            {
                float z = -.065f - .065f * f;
                return (Mathf.Lerp(HubRadius - .03f, LinerRadius(z) + .01f, f), -spin * .08f * f, z, Mathf.Lerp(.12f, .10f, f),
                    74f * Mathf.Deg2Rad, .08f, .045f);
            });
        return FoilMesh("BS_Skylark_DuctStators", vertices, triangles);
    }

    // Lofts one aerofoil along span stations f = 0..1. Each station is a section at radius r in the (tangential u, axial z)
    // plane, wrapped onto that cylinder: chord pitched beta above the disc plane, leading edge toward +z and toward `lead` u.
    private static void Foil(List<Vector3> vertices, List<int> triangles, int stations, float azimuth, float lead, bool capTip,
        Func<float, (float r, float u, float z, float chord, float beta, float thickness, float camber)> at)
    {
        int ring = FoilX.Length, first = vertices.Count;
        var centres = new Vector3[stations];
        for (int s = 0; s < stations; s++)
        {
            (float r, float u, float z, float chord, float beta, float tc, float m) = at(s / (stations - 1f));
            var along = new Vector2(lead * Mathf.Cos(beta), Mathf.Sin(beta));
            var up = new Vector2(-lead * Mathf.Sin(beta), Mathf.Cos(beta));
            Vector2 le = new Vector2(u, z) + along * (chord * .5f);
            for (int i = 0; i < ring; i++)
            {
                float x = FoilX[i], half = 5f * tc * (.2969f * Mathf.Sqrt(x) - .126f * x - .3516f * x * x + .2843f * x * x * x - .1036f * x * x * x * x);
                Vector2 p = le - along * (chord * x) + up * (chord * (4f * m * x * (1f - x) + (i <= 7 ? half : -half)));
                vertices.Add(Wrap(r, azimuth, p));
            }
            centres[s] = Wrap(r, azimuth, new Vector2(u, z));
        }
        void Face(int a, int b, int c, Vector3 outward)
        {
            bool forward = Vector3.Dot(Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]), outward) > 0f;
            triangles.Add(a);
            triangles.Add(forward ? b : c);
            triangles.Add(forward ? c : b);
        }
        for (int s = 0; s + 1 < stations; s++)
            for (int i = 0; i < ring; i++)
            {
                int a = first + s * ring + i, b = first + s * ring + (i + 1) % ring, c = b + ring, d = a + ring;
                // Outward from the camber line at the same chord stations (ring index i faces ring - i on the other surface).
                int row = first + s * ring, j = (i + 1) % ring;
                Vector3 camber = (vertices[row + i] + vertices[row + (ring - i) % ring] + vertices[row + j] + vertices[row + (ring - j) % ring]
                    + vertices[row + ring + i] + vertices[row + ring + (ring - i) % ring] + vertices[row + ring + j] + vertices[row + ring + (ring - j) % ring]) * .125f;
                Vector3 outward = (vertices[a] + vertices[b] + vertices[c] + vertices[d]) * .25f - camber;
                Face(a, b, c, outward);
                Face(a, c, d, outward);
            }
        if (!capTip) return;
        int tip = vertices.Count, last = first + (stations - 1) * ring;
        vertices.Add(centres[stations - 1]);
        Vector3 radial = centres[stations - 1] - centres[stations - 2];
        for (int i = 0; i < ring; i++) Face(tip, last + i, last + (i + 1) % ring, radial);
    }

    private static Vector3 Wrap(float r, float azimuth, Vector2 p)
    {
        float angle = azimuth + p.x / r;
        return new Vector3(Mathf.Cos(angle) * r, Mathf.Sin(angle) * r, p.y);
    }

    // Machined root collar on the tailcone and tip mounting pads on the diffuser wall for all exit stators.
    private static SkylarkMeshKit.Builder StatorCollars(float spin)
    {
        var builder = new SkylarkMeshKit.Builder();
        builder.HollowRing(new Vector3(0f, 0f, -.085f), Vector3.forward, HubRadius - .025f, HubRadius + .014f, .12f, HubSegments);
        float rTip = LinerRadius(-.13f);
        for (int k = 0; k < Stators; k++)
        {
            float az = (k + .5f) * Mathf.PI * 2f / Stators - spin * .08f / rTip;
            var dir = new Vector3(Mathf.Cos(az), Mathf.Sin(az), 0f);
            Quaternion rot = Quaternion.LookRotation(Vector3.forward, dir);
            builder.Box(dir * (rTip - .004f) + Vector3.forward * -.13f, new Vector3(.024f, .018f, .11f), rot);
        }
        return builder;
    }

    private static Mesh FoilMesh(string name, List<Vector3> vertices, List<int> triangles)
    {
        var mesh = new Mesh { name = name, hideFlags = HideFlags.DontUnloadUnusedAsset };
        mesh.SetVertices(vertices);
        mesh.SetTriangles(triangles, 0);
        mesh.SetUVs(0, new Vector2[vertices.Count]);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    // Sparse fine panel lines on the cowl: one hoop aft of the chine, six meridians and an outboard access panel outline, as
    // thin dark strips standing just proud of the skin.
    private static SkylarkMeshKit.Builder Seams(float outboard)
    {
        var builder = new SkylarkMeshKit.Builder();
        const float width = .005f;
        for (int s = 0; s < 6; s++) Meridian(builder, (s + .5f) * Mathf.PI / 3f, ChineZ - .02f, TeZ + .03f, width);
        Hoop(builder, -.09f, 0f, Mathf.PI * 2f, Segments, width);
        float centre = (outboard > 0f ? 0f : Mathf.PI) + outboard * .75f, span = .18f;
        Meridian(builder, centre - span, -.01f, -.07f, width);
        Meridian(builder, centre + span, -.01f, -.07f, width);
        Hoop(builder, -.01f, centre - span, centre + span, 6, width);
        Hoop(builder, -.07f, centre - span, centre + span, 6, width);
        return builder;
    }

    // Mechanically grounded duct tilt assembly coaxial with the X pivot axis: inboard trunnion bearing flange,
    // coaxial rotary-actuator drum with hydraulic manifold block where the arm/canard meets the shroud, plus a slim
    // flush inspection cap on the outboard rim.
    private static SkylarkMeshKit.Builder Actuator(float outboard)
    {
        var builder = new SkylarkMeshKit.Builder();
        float inboard = -outboard;
        const float pivotZ = -.05f;
        float cowlIn = SkinRadius(inboard > 0f ? 0f : Mathf.PI, pivotZ);
        float cowlOut = SkinRadius(outboard > 0f ? 0f : Mathf.PI, pivotZ);

        Vector3 Pin(float x) => new Vector3(inboard * x, 0f, pivotZ);
        builder.Cylinder(Pin(cowlIn - .02f), Pin(cowlIn + .06f), .142f, .122f, 16);
        builder.Cylinder(Pin(cowlIn + .06f), Pin(cowlIn + .22f), .112f, .112f, 16);
        builder.HollowRing(Pin(cowlIn + .14f), Vector3.right, .108f, .126f, .036f, 16);
        builder.Cylinder(Pin(cowlIn + .22f), Pin(cowlIn + .30f), .092f, .078f, 14);
        builder.BevelBox(new Vector3(inboard * (cowlIn + .14f), -.088f, pivotZ), new Vector3(.13f, .068f, .092f), .008f);

        Vector3 Pout(float x) => new Vector3(outboard * x, 0f, pivotZ);
        builder.Cylinder(Pout(cowlOut - .015f), Pout(cowlOut + .028f), .054f, .038f, 12);
        return builder;
    }

    private static void Meridian(SkylarkMeshKit.Builder builder, float angle, float z0, float z1, float width)
    {
        const float proud = .0015f;
        var radial = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f);
        Vector3 tangent = new Vector3(-radial.y, radial.x, 0f) * (width * .5f);
        for (int i = 0; i < 6; i++)
        {
            float a = Mathf.Lerp(z0, z1, i / 6f), b = Mathf.Lerp(z0, z1, (i + 1) / 6f);
            Vector3 p0 = radial * (SkinRadius(angle, a) + proud) + Vector3.forward * a, p1 = radial * (SkinRadius(angle, b) + proud) + Vector3.forward * b;
            builder.Quad(p0 - tangent, p1 - tangent, p1 + tangent, p0 + tangent, radial);
        }
    }

    private static void Hoop(SkylarkMeshKit.Builder builder, float z, float from, float to, int steps, float width)
    {
        float w = width * .5f;
        for (int i = 0; i < steps; i++)
        {
            float a = Mathf.Lerp(from, to, i / (float)steps), b = Mathf.Lerp(from, to, (i + 1) / (float)steps);
            var ra = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * (SkinRadius(a, z) + .0015f);
            var rb = new Vector3(Mathf.Cos(b), Mathf.Sin(b), 0f) * (SkinRadius(b, z) + .0015f);
            builder.Quad(ra + Vector3.forward * (z + w), rb + Vector3.forward * (z + w), rb + Vector3.forward * (z - w), ra + Vector3.forward * (z - w), ra + rb);
        }
    }

    // Outer cowl radius aft of the lip: a gentle shoulder up to the chine ridge at ChineZ, a shallow flat run to the aft chine,
    // then a steeper straight boat-tail to the fine trailing edge.
    private static float Outer(float z)
    {
        if (z >= ChineZ)
        {
            float t = (z - ChineZ) / (LipZ - ChineZ);
            return Cowl - (Cowl - LipR - Nose) * t * t;
        }
        if (z >= AftChineZ) return Cowl - (Cowl - AftChineR) * (ChineZ - z) / (ChineZ - AftChineZ);
        return AftChineR - (AftChineR - TeOut) * (AftChineZ - z) / (AftChineZ - TeZ);
    }

    // Radial scale of the faceted cowl: a Facets-sided prism (corners on the round cowl, a flat centred on the pivot axis
    // outboard) at full depth from just ahead of the chine to the aft chine (long flat panels like the fuselage facets),
    // fading to round at the lip and the trailing edge so both stay clean circles.
    private static float Facet(float angle, float z)
    {
        float half = Mathf.PI / Facets, local = Mathf.Repeat(angle + half, 2f * half) - half;
        return Mathf.Lerp(1f, Mathf.Cos(half) / Mathf.Cos(local), FacetWeight(z));
    }

    private static float FacetWeight(float z) =>
        z >= FacetTop ? Mathf.Clamp01((LipZ - z) / (LipZ - FacetTop)) : z <= AftChineZ ? Mathf.Clamp01((z - TeZ) / (AftChineZ - TeZ)) : 1f;

    private static float SkinRadius(float angle, float z) => Outer(z) * Facet(angle, z);

    // Inner wall radius: a short straight throat, then the diffuser flares quadratically to the exit.
    private static float LinerRadius(float z)
    {
        if (z >= ThroatEnd) return Throat;
        float s = (ThroatEnd - z) / (ThroatEnd - TeZ);
        return Throat + (TeIn - Throat) * s * s;
    }

    // Closed thin aerofoil section, inlet on top: a tight round nose (the satin erosion strip), the outer shoulder up to a
    // crisp chine (a hard crease), a straight boat-tail to a fine trailing edge, then the flared diffuser and throat back up.
    private static Mesh Shroud(int segments)
    {
        var points = new List<Vector2>();
        var material = new List<int>();
        var creases = new HashSet<int>();
        void Add(float r, float z, int m) { points.Add(new Vector2(r, z)); material.Add(m); }

        for (int i = 0; i <= 14; i++)
        {
            float ang = Mathf.Lerp(200f, 0f, i / 14f) * Mathf.Deg2Rad;
            Add(LipR + Nose * Mathf.Cos(ang), LipZ + Nose * Mathf.Sin(ang), i < 14 ? Strip : Skin);
        }
        foreach (float t in new[] { 1f / 3f, 2f / 3f }) Add(Outer(Mathf.Lerp(LipZ, ChineZ, t)), Mathf.Lerp(LipZ, ChineZ, t), Skin);
        creases.Add(points.Count);
        Add(Outer(ChineZ), ChineZ, Skin);
        for (int i = 1; i < 3; i++)
        {
            float z = Mathf.Lerp(ChineZ, AftChineZ, i / 3f);
            Add(Outer(z), z, Skin);
        }
        creases.Add(points.Count);
        Add(Outer(AftChineZ), AftChineZ, Skin);
        for (int i = 1; i < 3; i++)
        {
            float z = Mathf.Lerp(AftChineZ, TeZ, i / 3f);
            Add(Outer(z), z, Skin);
        }
        Add(TeOut, TeZ, Exit);
        Add((TeOut + TeIn) * .5f, TeZ - .006f, Exit);
        for (int i = 0; i <= 5; i++)
        {
            float z = Mathf.Lerp(TeZ, ThroatEnd, i / 5f);
            Add(LinerRadius(z), z, z < TeZ + .06f ? Exit : Liner);
        }
        Add(Throat, ThroatTop, Liner);
        Add(Throat + .003f, (ThroatTop + LipZ - Nose * .34f) * .5f, Liner);
        return Lathe("BS_Skylark_DuctShroud", points, material, 4, segments, creases, segments >= MidSegments ? Skin : -1);
    }

    // Slender fixed tail cone the stators hold, starting just aft of the spinner and running to a point past the exit plane.
    private static Mesh CentreBody(int segments)
    {
        var points = new List<Vector2> { new Vector2(0f, -.07f), new Vector2(HubRadius, -.07f) };
        var material = new List<int> { 1, 0 };
        for (int i = 1; i <= 8; i++)
        {
            float t = i / 8f;
            points.Add(new Vector2(HubRadius * (1f - Mathf.Pow(t, 1.6f)), Mathf.Lerp(-.07f, -.36f, t)));
            material.Add(0);
        }
        return Lathe("BS_Skylark_DuctHub", points, material, 2, segments);
    }

    // Slim pointed spinner on the rotor, its graphite base disc just ahead of the tail cone.
    private static Mesh Spinner()
    {
        const float baseZ = -.06f, tipZ = .24f;
        var points = new List<Vector2> { new Vector2(0f, baseZ) };
        var material = new List<int> { 1 };
        for (int i = 0; i <= 10; i++)
        {
            float t = i / 10f;
            points.Add(new Vector2(HubRadius * (1f - Mathf.Pow(t, 2.4f)), Mathf.Lerp(baseZ, tipZ, t)));
            material.Add(0);
        }
        return Lathe("BS_Skylark_FanSpinner", points, material, 2, HubSegments);
    }

    private static Mesh Subset(Mesh source, string name, params int[] submeshes)
    {
        Mesh mesh = Object.Instantiate(source);
        mesh.name = name;
        mesh.hideFlags = HideFlags.DontUnloadUnusedAsset;
        mesh.subMeshCount = submeshes.Length;
        for (int s = 0; s < submeshes.Length; s++) mesh.SetTriangles(source.GetTriangles(submeshes[s]), s);
        mesh.RecalculateBounds();
        return mesh;
    }

    // Revolves a closed (r, z) loop about +Z. Each profile edge becomes its own strip, so a material change between edges is
    // a clean seam; vertex normals are averaged across edges unless the turn is sharper than 50 deg or the vertex is a crease.
    private static Mesh Lathe(string name, List<Vector2> loop, List<int> material, int submeshes, int segments, HashSet<int> creases = null, int faceted = -1)
    {
        int n = loop.Count;
        float area = 0f;
        for (int i = 0; i < n; i++) area += loop[i].x * loop[(i + 1) % n].y - loop[(i + 1) % n].x * loop[i].y;
        var edgeNormal = new Vector2[n];
        for (int i = 0; i < n; i++)
        {
            Vector2 t = loop[(i + 1) % n] - loop[i];
            edgeNormal[i] = (area > 0f ? new Vector2(t.y, -t.x) : new Vector2(-t.y, t.x)).normalized;
        }

        var vertices = new List<Vector3>();
        var normals = new List<Vector3>();
        var uvs = new List<Vector2>();
        var triangles = new List<int>[submeshes];
        for (int s = 0; s < submeshes; s++) triangles[s] = new List<int>();
        float arc = 0f;
        for (int i = 0; i < n; i++)
        {
            Vector2 p0 = loop[i], p1 = loop[(i + 1) % n];
            float length = (p1 - p0).magnitude;
            if (length < 1e-5f || p0.x < 1e-5f && p1.x < 1e-5f) continue;
            Vector2 Smooth(int edge, int neighbour) =>
                Vector2.Dot(edgeNormal[edge], edgeNormal[neighbour]) > .64f ? (edgeNormal[edge] + edgeNormal[neighbour]).normalized : edgeNormal[edge];
            Vector2 n0 = creases != null && creases.Contains(i) ? edgeNormal[i] : Smooth(i, (i + n - 1) % n);
            Vector2 n1 = creases != null && creases.Contains((i + 1) % n) ? edgeNormal[i] : Smooth(i, (i + 1) % n);

            Vector2 tangent = p1 - p0;
            Vector3 face = Vector3.Cross(new Vector3(tangent.x, 0f, tangent.y), Vector3.up);
            bool forward = Vector3.Dot(face, new Vector3(edgeNormal[i].x, 0f, edgeNormal[i].y)) > 0f;

            List<int> tris = triangles[Mathf.Clamp(material[i], 0, submeshes - 1)];
            if (material[i] == faceted)
            {
                // One strip per facet, split at the corners so the facet edges stay crisp; inside a facet the normal leans from the
                // round radial toward the facet's flat by the same weight that shapes it, so the shading stays smooth.
                int perFacet = segments / Facets;
                for (int k = 0; k < Facets; k++)
                {
                    float flatAngle = k * Mathf.PI * 2f / Facets;
                    var flat = new Vector3(Mathf.Cos(flatAngle), Mathf.Sin(flatAngle), 0f);
                    int strip = vertices.Count;
                    for (int j = 0; j <= perFacet; j++)
                    {
                        float ang = flatAngle + (j - perFacet * .5f) * Mathf.PI * 2f / segments;
                        var radial = new Vector3(Mathf.Cos(ang), Mathf.Sin(ang), 0f);
                        vertices.Add(radial * (p0.x * Facet(ang, p0.y)) + Vector3.forward * p0.y);
                        vertices.Add(radial * (p1.x * Facet(ang, p1.y)) + Vector3.forward * p1.y);
                        normals.Add((Vector3.Lerp(radial, flat, FacetWeight(p0.y)).normalized * n0.x + Vector3.forward * n0.y).normalized);
                        normals.Add((Vector3.Lerp(radial, flat, FacetWeight(p1.y)).normalized * n1.x + Vector3.forward * n1.y).normalized);
                        uvs.Add(new Vector2((k * perFacet + j) * 16f / segments, arc * 4f));
                        uvs.Add(new Vector2((k * perFacet + j) * 16f / segments, (arc + length) * 4f));
                    }
                    for (int j = 0; j < perFacet; j++)
                    {
                        int a0 = strip + j * 2, b0 = a0 + 1, a1 = a0 + 2, b1 = a0 + 3;
                        AddQuad(tris, a0, b0, b1, a1, forward);
                    }
                }
                arc += length;
                continue;
            }

            int first = vertices.Count;
            for (int j = 0; j <= segments; j++)
            {
                float ang = j * Mathf.PI * 2f / segments;
                var radial = new Vector3(Mathf.Cos(ang), Mathf.Sin(ang), 0f);
                vertices.Add(radial * p0.x + Vector3.forward * p0.y);
                vertices.Add(radial * p1.x + Vector3.forward * p1.y);
                normals.Add((radial * n0.x + Vector3.forward * n0.y).normalized);
                normals.Add((radial * n1.x + Vector3.forward * n1.y).normalized);
                uvs.Add(new Vector2(j * 16f / segments, arc * 4f));
                uvs.Add(new Vector2(j * 16f / segments, (arc + length) * 4f));
            }
            arc += length;
            for (int j = 0; j < segments; j++)
            {
                int a0 = first + j * 2, b0 = a0 + 1, a1 = a0 + 2, b1 = a0 + 3;
                AddQuad(tris, a0, b0, b1, a1, forward);
            }
        }
        var mesh = new Mesh { name = name, subMeshCount = submeshes, hideFlags = HideFlags.DontUnloadUnusedAsset };
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uvs);
        for (int s = 0; s < submeshes; s++) mesh.SetTriangles(triangles[s], s);
        mesh.RecalculateBounds();
        mesh.RecalculateTangents();
        return mesh;
    }

    private static void AddQuad(List<int> tris, int a0, int b0, int b1, int a1, bool forward)
    {
        if (forward)
        {
            tris.Add(a0); tris.Add(b0); tris.Add(b1);
            tris.Add(a0); tris.Add(b1); tris.Add(a1);
        }
        else
        {
            tris.Add(a0); tris.Add(b1); tris.Add(b0);
            tris.Add(a0); tris.Add(a1); tris.Add(b1);
        }
    }

    private static Transform Attach(string name, Transform parent, Mesh mesh, Material[] materials, int layer, bool castShadows)
    {
        var go = new GameObject(name) { layer = layer };
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterials = materials;
        renderer.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
        return go.transform;
    }
}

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

/// <summary>
/// Replaces Skylark exterior prefab meshes and attaches mid/far LOD meshes from the embedded
/// <c>BoscaliSummer.Skylark.Airframe</c> archive while preserving original meshes for colliders.
/// </summary>
internal static class SkylarkAirframeMeshes
{
    private const string ResourceName = "BoscaliSummer.Skylark.Airframe";
    private const uint Magic = 0x31414B53; // "SKA1"
    private const int FormatVersion = 1;

    internal static readonly Dictionary<Transform, Mesh> OriginalMeshes = new Dictionary<Transform, Mesh>();
    private static bool loggedMissing;

    internal static void ClearOriginalMeshes() => OriginalMeshes.Clear();

    internal static void Apply(Transform model, Dictionary<string, Transform> nodes)
    {
        if (GameManager.IsHeadless || model == null || nodes == null) return;

        OriginalMeshes.Clear();
        try
        {
            using Stream stream = typeof(SkylarkAirframeMeshes).Assembly.GetManifestResourceStream(ResourceName);
            if (stream == null)
            {
                if (!loggedMissing)
                {
                    loggedMissing = true;
                    Debug.LogWarning("[Skylark] Missing embedded airframe mesh archive; keeping prefab meshes.");
                }
                return;
            }

            var byMeshName = new Dictionary<string, List<MeshFilter>>(StringComparer.Ordinal);
            foreach (Transform node in nodes.Values)
            {
                if (node == null || !node.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null) continue;
                string key = filter.sharedMesh.name;
                if (!byMeshName.TryGetValue(key, out List<MeshFilter> list))
                {
                    list = new List<MeshFilter>();
                    byMeshName[key] = list;
                }
                list.Add(filter);
            }

            using var reader = new BinaryReader(new GZipStream(stream, CompressionMode.Decompress));
            uint magic = reader.ReadUInt32();
            if (magic != Magic) throw new InvalidDataException("Invalid Skylark airframe mesh magic: 0x" + magic.ToString("X8"));
            int version = reader.ReadInt32();
            if (version != FormatVersion) throw new InvalidDataException("Unsupported Skylark airframe mesh version: " + version);
            int count = reader.ReadInt32();

            int applied = 0;
            for (int i = 0; i < count; i++)
            {
                string meshName = reader.ReadString();
                byte tier = reader.ReadByte();
                int vertexCount = reader.ReadInt32();
                var positions = new Vector3[vertexCount];
                for (int v = 0; v < vertexCount; v++)
                    positions[v] = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                var normals = new Vector3[vertexCount];
                for (int v = 0; v < vertexCount; v++)
                    normals[v] = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                int uvChannels = reader.ReadInt32();
                var uvs = new Vector2[uvChannels][];
                for (int ch = 0; ch < uvChannels; ch++)
                {
                    var channel = new Vector2[vertexCount];
                    for (int v = 0; v < vertexCount; v++)
                        channel[v] = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                    uvs[ch] = channel;
                }
                int indexCount = reader.ReadInt32();
                var indices = new int[indexCount];
                for (int k = 0; k < indexCount; k++)
                    indices[k] = reader.ReadInt32();

                if (!byMeshName.TryGetValue(meshName, out List<MeshFilter> targets)) continue;

                var mesh = new Mesh
                {
                    name = "BS_Skylark_" + meshName + "_T" + tier,
                    hideFlags = HideFlags.DontUnloadUnusedAsset
                };
                if (vertexCount > 65535) mesh.indexFormat = IndexFormat.UInt32;
                mesh.SetVertices(positions);
                mesh.SetNormals(normals);
                for (int ch = 0; ch < uvChannels; ch++)
                    mesh.SetUVs(ch, uvs[ch]);
                mesh.SetTriangles(indices, 0);
                mesh.RecalculateBounds();
                mesh.RecalculateTangents();

                if (tier == 0)
                {
                    for (int t = 0; t < targets.Count; t++)
                    {
                        MeshFilter filter = targets[t];
                        if (!filter.name.EndsWith("_LOD", StringComparison.Ordinal))
                            OriginalMeshes[filter.transform] = filter.sharedMesh;
                        filter.sharedMesh = mesh;
                    }
                    applied++;
                }
                else if (tier == 1)
                {
                    for (int t = 0; t < targets.Count; t++)
                    {
                        Transform parent = targets[t].transform;
                        string midName = "LodMid_" + parent.name;
                        if (nodes.ContainsKey(midName)) continue;
                        nodes[midName] = AttachLodChild(midName, parent, parent, mesh, Vector3.zero, Quaternion.identity, Vector3.one);
                    }
                    applied++;
                }
                else if (tier == 2)
                {
                    for (int t = 0; t < targets.Count; t++)
                    {
                        Transform sourceNode = targets[t].transform;
                        string farName = sourceNode.name == "SkylarkVisuals" ? "BS_Skylark_LOD" : sourceNode.name + "_LOD";
                        if (nodes.ContainsKey(farName)) continue;
                        nodes[farName] = AttachLodChild(farName, sourceNode.parent, sourceNode, mesh,
                            sourceNode.localPosition, sourceNode.localRotation, sourceNode.localScale);
                    }
                    applied++;
                }
            }

            string msg = "[Skylark] airframe meshes applied: " + applied;
            if (AircraftModule.Log != null) AircraftModule.Log.LogInfo(msg);
            else Debug.Log(msg);
        }
        catch (Exception ex)
        {
            OriginalMeshes.Clear();
            string msg = "[Skylark] Airframe mesh override failed; keeping prefab meshes: " + ex;
            if (AircraftModule.Log != null) AircraftModule.Log.LogWarning(msg);
            else Debug.LogWarning(msg);
        }
    }

    private static Transform AttachLodChild(string name, Transform parent, Transform styleSource, Mesh mesh,
        Vector3 localPosition, Quaternion localRotation, Vector3 localScale)
    {
        var go = new GameObject(name) { layer = styleSource.gameObject.layer };
        Transform t = go.transform;
        t.SetParent(parent, false);
        t.SetLocalPositionAndRotation(localPosition, localRotation);
        t.localScale = localScale;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer renderer = go.AddComponent<MeshRenderer>();
        if (styleSource.TryGetComponent(out Renderer srcRenderer) && srcRenderer != null)
        {
            renderer.sharedMaterials = srcRenderer.sharedMaterials;
            renderer.receiveShadows = srcRenderer.receiveShadows;
        }
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        return t;
    }
}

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
