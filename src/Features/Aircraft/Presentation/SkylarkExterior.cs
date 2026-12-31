using System.Collections.Generic;
using System.IO;
using System;
using UnityEngine.Rendering;
using UnityEngine;
using BoscaliSummer.Core.Assets;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

// The shapes are in the model (nomodkit-modelling, aircraft/skylark/tools/mechanics.py and fans.py). What is left here moves nodes of the
// old prefab to their places (the same numbers stand in tools/game_pose.py: change both), or builds what moves, glows or carries a store.
internal static class SkylarkExterior
{
    internal static void Refit(Transform aircraft, Dictionary<string, Transform> nodes)
    {
        float size = SkylarkTemplate.Scale / 1.15f;
        FitChin(aircraft, nodes, size);
        FitOptics(aircraft, nodes, size);
        FitAirbrakes(aircraft, nodes, size);
        FitPylons(aircraft, nodes, size);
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

        Transform nose = nodes["Fuselage_Nose"];
        Transform fairing = SkylarkTemplate.Empty("ChinFairing", nose, originalMount);
        fairing.rotation = aircraft.rotation;
        fairing.localScale = Vector3.one * size;
        fairing.gameObject.layer = nose.gameObject.layer;
        nodes["ChinFairing"] = fairing;

        int gunLayer = fairing.gameObject.layer;
        foreach (int side in new[] { -1, 1 })
        {
            string doorName = side < 0 ? "GunBayDoor_L" : "GunBayDoor_R";
            if (nodes.ContainsKey(doorName)) continue;
            Vector3 hingeA = new Vector3(0f, 0f, -.25f), hingeB = new Vector3(0f, 0f, .54f);
            Vector3 edgeA = new Vector3(-side * .126f, -.018f, -.25f), edgeB = new Vector3(-side * .082f, .036f, .54f);
            Vector3 thick = new Vector3(0f, .012f, 0f);
            nodes[doorName] = SkylarkMeshKit.Part(doorName, fairing, new Vector3(side * .124f, -.066f, .10f), Quaternion.identity, Vector3.one, SkylarkMeshKit.Ceramic, gunLayer, door =>
            {
                door.Quad(hingeA, hingeB, edgeB, edgeA, Vector3.down)
                    .Quad(edgeA + thick, edgeB + thick, hingeB + thick, hingeA + thick, Vector3.up)
                    .Quad(edgeA, edgeB, edgeB + thick, edgeA + thick, -side * Vector3.right)
                    .Quad(hingeA + thick, hingeB + thick, hingeB, hingeA, side * Vector3.right)
                    .Quad(hingeA, edgeA, edgeA + thick, hingeA + thick, Vector3.back)
                    .Quad(edgeB, hingeB, hingeB + thick, edgeB + thick, Vector3.forward);
            });
        }

        for (int i = 0; i < 6; i++)
        {
            string coilName = "GunCoil" + i;
            if (nodes.ContainsKey(coilName)) continue;
            // Slim enough that the side rails (inner faces at .102) run outside the stack.
            nodes[coilName] = SkylarkMeshKit.Part(coilName, barrel, new Vector3(0f, .22f + i * .13f, 0f), Quaternion.identity, Vector3.one,
                SkylarkMeshKit.CopperCoil, gunLayer, c => c.HollowRing(Vector3.zero, Vector3.up, .056f, .084f, .042f, 14));
        }
    }

    private static void FitOptics(Transform aircraft, Dictionary<string, Transform> nodes, float size)
    {
        if (!nodes.TryGetValue("Sensor_IRST", out Transform sensor)) return;
        sensor.position -= aircraft.up * (.023f * size);

        sensor.localScale = Vector3.Scale(sensor.localScale, new Vector3(.92f, 1f, .78f));
        if (sensor.TryGetComponent(out Renderer lens)) lens.sharedMaterial = SkylarkMeshKit.Optical;
    }

    private static void FitAirbrakes(Transform aircraft, Dictionary<string, Transform> nodes, float size)
    {
        if (!nodes.TryGetValue("Fuselage_Engine", out Transform engine)) return;

        // Keep the entire petal on the straight part of the engine spine.
        Quaternion slope = Quaternion.Euler(-10.2f, 0f, 0f);
        int layer = engine.gameObject.layer;
        foreach (string side in new[] { "L", "R" })
        {
            float sign = side == "L" ? -1f : 1f;
            Vector3 hingeWorld = engine.position + aircraft.TransformVector(new Vector3(sign * .092f, .472f, -1.20f) * size);
            Transform hinge = SkylarkTemplate.Empty("Airbrake_" + side, engine, hingeWorld);
            hinge.rotation = aircraft.rotation * slope;
            hinge.localScale = Vector3.one * size;
            hinge.gameObject.layer = layer;

            SkylarkAirframeMeshes.Hang("AirbrakePetal_" + side, hinge, engine, nodes);
            nodes["Airbrake_" + side] = hinge;

            Transform basePin = SkylarkTemplate.Empty("AirbrakeBasePin_" + side, engine,
                hinge.TransformPoint(0f, -.036f, -.16f));
            Transform lugPin = SkylarkTemplate.Empty("AirbrakeLugPin_" + side, hinge,
                hinge.TransformPoint(0f, -.021f, -.28f));
            Transform piston = SkylarkMeshKit.Part("AirbrakePiston_" + side, basePin, Vector3.zero, Quaternion.identity,
                Vector3.one * size, SkylarkMeshKit.Chrome, layer, b => b.Cylinder(Vector3.zero, Vector3.forward, .007f, .007f, 8), castShadows: false);
            SeatPiston(piston, lugPin, aircraft.up);
            nodes["AirbrakePiston_" + side] = piston;
            nodes["AirbrakeLug_" + side] = lugPin;
        }
    }

    internal static void SeatPiston(Transform piston, Transform lug, Vector3 up)
    {
        piston.LookAt(lug.position, up);
        Vector3 scale = piston.localScale;
        scale.z = piston.parent.InverseTransformVector(lug.position - piston.position).magnitude;
        piston.localScale = scale;
    }

    private static void FitCanopyStruts(Transform aircraft, Dictionary<string, Transform> nodes, float size)
    {
        if (!nodes.TryGetValue("Fuselage_Cockpit", out Transform cockpit) || !nodes.TryGetValue("Canopy_Frame", out Transform canopyFrame)) return;
        int extLayer = cockpit.gameObject.layer;
        foreach (string side in new[] { "L", "R" })
        {
            float sign = side == "L" ? -1f : 1f;
            Vector3 sillPos = aircraft.TransformPoint(new Vector3(sign * .679f, .280f, .66f) * size);
            Vector3 bowPos = aircraft.TransformPoint(new Vector3(sign * .662f, .327f, 1.19f) * size);
            Transform sillPin = SkylarkTemplate.Empty("CanopyStrutBase_" + side, cockpit, sillPos);
            Transform bowPin = SkylarkTemplate.Empty("CanopyStrutLug_" + side, canopyFrame, bowPos);
            sillPin.rotation = bowPin.rotation = aircraft.rotation;
            sillPin.gameObject.layer = bowPin.gameObject.layer = extLayer;

            Transform barrel = SkylarkMeshKit.Part("CanopyStrutBarrel_" + side, sillPin, Vector3.zero, Quaternion.identity, Vector3.one * size,
                SkylarkMeshKit.DarkAlloy, extLayer, b => b.Cylinder(Vector3.zero, Vector3.forward * .49f, .013f, .013f, 10), castShadows: false);

            Transform piston = SkylarkMeshKit.Part("CanopyStrutRod_" + side, bowPin, Vector3.zero, Quaternion.identity, Vector3.one * size,
                SkylarkMeshKit.Chrome, extLayer, b => b.Cylinder(Vector3.zero, Vector3.forward * .49f, .008f, .008f, 10), castShadows: false);
            barrel.LookAt(bowPos, aircraft.up);
            piston.LookAt(sillPos, aircraft.up);

            Transform hingePin = SkylarkTemplate.Empty("CanopyHingePin_" + side, cockpit,
                aircraft.TransformPoint((SkylarkCockpit.CanopyPivot + Vector3.right * (sign * .275f)) * size));
            hingePin.rotation = aircraft.rotation;
            SkylarkMeshKit.Part("CanopyHingeKnuckle_" + side, hingePin, Vector3.zero, Quaternion.identity, Vector3.one * size,
                SkylarkMeshKit.DarkAlloy, extLayer, b => b.Cylinder(Vector3.left * .038f, Vector3.right * .038f, .014f, .014f, 12));
            foreach (Transform pin in new[] { sillPin, bowPin })
                SkylarkMeshKit.Part("CanopyStrutClevis", pin, Vector3.zero, Quaternion.identity, Vector3.one * size,
                    SkylarkMeshKit.DarkAlloy, extLayer, b => b.Cylinder(Vector3.left * .019f, Vector3.right * .019f, .018f, .018f, 10));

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
                Transform pylonNode = SkylarkAirframeMeshes.Hang("Pylon_Drop_" + side, sidepod, sidepod, nodes);
                pylonNode.SetPositionAndRotation(anchorWorld, aircraft.rotation);
                Transform hpNode = SkylarkTemplate.Empty("Hardpoint_" + side + "4", pylonNode, anchorWorld);
                hpNode.gameObject.layer = sidepod.gameObject.layer;
                nodes["Hardpoint_" + side + "4"] = hpNode;
            }
        }
    }

    private static void FitSeatHeadbox(Transform aircraft, Dictionary<string, Transform> nodes, float size)
    {
        if (!nodes.TryGetValue("pilot", out Transform pilot) || !nodes.TryGetValue("Fuselage_Cockpit", out Transform cockpit)) return;
        Transform node = SkylarkAirframeMeshes.Hang("Cockpit_Ext_Headbox", cockpit, cockpit, nodes);
        node.SetPositionAndRotation(pilot.position, aircraft.rotation);
        node.localScale = Vector3.one * size;
    }
}

// Dresses the four fans in the meshes of the archive: ring with motor and stators on DuctShroud_<s>, blades on Rotor_<s> (the blur swap
// hides them), spinner on Rotor_<s>_Hub, two louvres on ExitVane_<s>_A/B. All wear the skin sheet, so livery and damage reach them.
// Duct space: axis +Z is the inlet, the ring spans z +.15..-.27 and r 1.075..1.15 (SkylarkGeometry's hit boxes match it).
// Runs before SkylarkMaterials.Refit (inside RefitAirframe), so DuctShroud_* joins the duct's native damage list.
internal static class SkylarkDucts
{
    internal const int Blades = 7;
    private const float TipRadius = 1.06f, RotorZ = .02f, BladeRoot = .11f, VaneZ = -.224f;

    internal static void Build(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        foreach (string suffix in new[] { "FL", "FR", "RL", "RR" })
        {
            Transform duct = nodes["Duct_" + suffix];
            int layer = duct.gameObject.layer;
            MeshFilter ring = duct.GetComponent<MeshFilter>();
            Renderer shown = duct.GetComponent<Renderer>();
            if (ring == null || ring.sharedMesh == null || shown == null || shown.sharedMaterial == null)
                throw new InvalidOperationException("Skylark Duct_" + suffix + " has no skin renderer.");
            Material skin = shown.sharedMaterial;

            // On a child, because SkylarkGeometry lets everything below the duct ease through a change of pose.
            nodes["DuctShroud_" + suffix] = Attach("DuctShroud_" + suffix, duct, ring.sharedMesh, skin, layer);
            Clear(ring);

            foreach (string side in new[] { "_A", "_B" })
                if (nodes.TryGetValue("ExitVane_" + suffix + side, out Transform vane) && vane != null)
                {
                    vane.localScale = Vector3.one;
                    Vector3 at = vane.localPosition;
                    at.z = VaneZ;
                    vane.localPosition = at;
                    if (vane.TryGetComponent(out Renderer louvre)) louvre.sharedMaterial = skin;
                }

            Transform rotor = nodes["Rotor_" + suffix];
            rotor.GetComponent<Renderer>().sharedMaterial = skin;
            nodes["Rotor_" + suffix + "_Hub"].GetComponent<Renderer>().sharedMaterial = skin;
            Transform blur = nodes["Rotor_" + suffix + "_Blur"];
            blur.GetComponent<MeshFilter>().sharedMesh = BlurDisc(blur.worldToLocalMatrix * duct.localToWorldMatrix);
            blur.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
        }
    }

    private static Transform Attach(string name, Transform parent, Mesh mesh, Material material, int layer)
    {
        var go = new GameObject(name) { layer = layer };
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = material;
        return go.transform;
    }

    // A mesh without vertices that keeps the bounds: the renderer stays in the native damage list and draws nothing.
    private static void Clear(MeshFilter filter)
    {
        Bounds bounds = filter.sharedMesh.bounds;
        filter.sharedMesh = new Mesh { name = filter.sharedMesh.name + "_Cleared", hideFlags = HideFlags.DontUnloadUnusedAsset, bounds = bounds };
    }

    // The plane the blades sweep, tip setback included (fans.py, plane()): disc and blades follow the same one.
    private static float BladePlane(float span) => RotorZ - .04f * span * span;

    private static Mesh BlurDisc(Matrix4x4 toDisc)
    {
        const int strips = 4, segments = 64, row = segments + 1;
        var vertices = new Vector3[2 * (strips + 1) * row];
        var normals = new Vector3[vertices.Length];
        var uvs = new Vector2[vertices.Length];
        var triangles = new List<int>(2 * strips * segments * 6);
        Vector3 axis = toDisc.MultiplyVector(Vector3.forward).normalized;
        int n = 0;
        for (int side = 0; side < 2; side++)
            for (int s = 0; s <= strips; s++)
                for (int j = 0; j < row; j++, n++)
                {
                    float span = s / (float)strips, r = Mathf.Lerp(BladeRoot, TipRadius, span), angle = j * Mathf.PI * 2f / segments;
                    vertices[n] = toDisc.MultiplyPoint3x4(new Vector3(Mathf.Cos(angle) * r, Mathf.Sin(angle) * r, BladePlane(span) + (side == 0 ? .002f : -.002f)));
                    normals[n] = side == 0 ? axis : -axis;
                    uvs[n] = new Vector2(span, .5f);      // the prefab's colour and opacity ramp runs along U
                    if (s == strips || j == segments) continue;
                    int a = n, b = n + row, c = b + 1, d = n + 1;
                    triangles.AddRange(side == 0 ? new[] { a, b, c, a, c, d } : new[] { a, c, b, a, d, c });
                }
        var mesh = new Mesh { name = "BS_Skylark_FanBlur", hideFlags = HideFlags.DontUnloadUnusedAsset };
        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.uv = uvs;
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateBounds();
        mesh.RecalculateTangents();
        mesh.UploadMeshData(true);
        return mesh;
    }
}

internal static class SkylarkInternals
{
    internal static void Refit(Transform aircraft, Dictionary<string, Transform> nodes, float size)
    {
        BuildRadarArray(aircraft, nodes, size);
        BuildBatteryAndAvionics(aircraft, nodes, size);
        BuildTurbogeneratorAndExhaust(aircraft, nodes, size);
        SpreadFans(aircraft, nodes, size);
        BuildMastBeacon(aircraft, nodes, size);
    }

    private static void BuildRadarArray(Transform aircraft, Dictionary<string, Transform> nodes, float size)
    {
        if (!nodes.TryGetValue("Internal_Radar", out Transform radar)) return;
        Quaternion cant = Quaternion.Euler(-16f, 0f, 0f);
        Vector3 forwardPos = radar.position + aircraft.forward * (.06f * size);
        SkylarkMeshKit.AircraftPart("Internal_AesaArray", aircraft, radar, forwardPos, size, SkylarkMeshKit.CopperCoil,
            b => b.Cylinder(cant * new Vector3(0f, 0f, -.03f), cant * new Vector3(0f, 0f, .025f), .145f, .140f, 8), nodes, castShadows: false);
        SkylarkMeshKit.AircraftPart("Internal_AesaChassis", aircraft, radar, forwardPos, size, SkylarkMeshKit.DarkAlloy, b => b
            .HollowRing(cant * new Vector3(0f, 0f, -.01f), cant * Vector3.forward, .135f, .165f, .04f, 8)
            .Box(new Vector3(0f, -.02f, -.09f), new Vector3(.20f, .14f, .08f)), nodes, castShadows: false);
        SkylarkMeshKit.AircraftPart("Internal_RadarBulkhead", aircraft, radar, radar.position, size, SkylarkMeshKit.PrimerInterior,
            b => b.Cylinder(new Vector3(0f, -.01f, -.16f), new Vector3(0f, -.01f, -.13f), .24f, .24f, 12), nodes, castShadows: false);
        SkylarkMeshKit.AircraftPart("Internal_RadarFeed", aircraft, radar, radar.position, size, SkylarkMeshKit.HvOrange, b => b
            .Cylinder(new Vector3(-.08f, -.03f, -.13f), new Vector3(-.08f, -.02f, .01f), .014f, .014f, 6)
            .Cylinder(new Vector3(.08f, -.03f, -.13f), new Vector3(.08f, -.02f, .01f), .014f, .014f, 6), nodes, castShadows: false);
    }

    private static void BuildBatteryAndAvionics(Transform aircraft, Dictionary<string, Transform> nodes, float size)
    {
        if (nodes.TryGetValue("Internal_Battery", out Transform battery))
        {
            SkylarkMeshKit.AircraftPart("Internal_HvBusbars", aircraft, battery, battery.position, size, SkylarkMeshKit.HvOrange, b => b
                .Box(new Vector3(-.18f, .18f, .05f), new Vector3(.032f, .026f, .62f))
                .Box(new Vector3(.18f, .18f, .05f), new Vector3(.032f, .026f, .62f))
                .Box(new Vector3(0f, .19f, .28f), new Vector3(.38f, .028f, .036f)), nodes, castShadows: false);
            SkylarkMeshKit.AircraftPart("Internal_BatteryCells", aircraft, battery, battery.position, size, SkylarkMeshKit.DarkAlloy, b =>
            {
                for (int i = -1; i <= 1; i++) b.Box(new Vector3(i * .16f, .04f, 0f), new Vector3(.12f, .22f, .44f));
            }, nodes, castShadows: false);
        }

        if (nodes.TryGetValue("Internal_Avionics", out Transform avionics))
        {
            SkylarkMeshKit.AircraftPart("Internal_AvionicsLrus", aircraft, avionics, avionics.position, size, SkylarkMeshKit.DarkAlloy, b =>
            {
                for (int i = 0; i < 4; i++)
                {
                    float z = -.35f + i * .22f;
                    b.Box(new Vector3(-.22f, .02f, z), new Vector3(.18f, .09f, .17f))
                        .Box(new Vector3(.22f, .02f, z), new Vector3(.18f, .09f, .17f));
                }
            }, nodes, castShadows: false);
            SkylarkMeshKit.AircraftPart("Internal_AvionicsHvFeed", aircraft, avionics, avionics.position, size, SkylarkMeshKit.HvOrange, b => b
                .Cylinder(new Vector3(-.12f, .04f, -.45f), new Vector3(-.12f, .04f, .52f), .016f, .016f, 6)
                .Cylinder(new Vector3(.12f, .04f, -.45f), new Vector3(.12f, .04f, .52f), .016f, .016f, 6), nodes, castShadows: false);
        }
    }

    private static void BuildTurbogeneratorAndExhaust(Transform aircraft, Dictionary<string, Transform> nodes, float size)
    {
        if (nodes.TryGetValue("Internal_Turbogenerator", out Transform gen))
        {
            SkylarkMeshKit.AircraftPart("Internal_GeneratorStator", aircraft, gen, gen.position, size, SkylarkMeshKit.DarkAlloy, b =>
            {
                b.Cylinder(new Vector3(0f, .02f, -.32f), new Vector3(0f, .02f, .38f), .24f, .22f, 12);
                for (int i = 0; i < 4; i++)
                    b.HollowRing(new Vector3(0f, .02f, -.22f + i * .18f), Vector3.forward, .23f, .27f, .04f, 12);
            }, nodes, castShadows: false);
            SkylarkMeshKit.AircraftPart("Internal_GeneratorWindings", aircraft, gen, gen.position, size, SkylarkMeshKit.CopperCoil,
                b => b.HollowRing(new Vector3(0f, .02f, .26f), Vector3.forward, .20f, .265f, .14f, 12), nodes, castShadows: false);
        }

        if (nodes.TryGetValue("Fuselage_Tail", out Transform tail))
        {
            // The glow sits in the mouth of each outlet of the nozzle.
            foreach (string side in new[] { "L", "R" })
            {
                float sign = side == "L" ? -1f : 1f;
                SkylarkMeshKit.AircraftPart("ExhaustGlow_" + side, aircraft, tail, aircraft.TransformPoint(new Vector3(sign * .232f, .094f, -4.735f) * size), size,
                    SkylarkMeshKit.LampBase, b => b.Cylinder(Vector3.zero, new Vector3(0f, 0f, .02f), .053f, .053f, 16), nodes, castShadows: false);
            }
        }
    }

    // Ducts sit out from the fuselage (the front pair a touch higher) so the canard pods and rear arms end clear of the blade tips.
    private const float DuctSpread = .30f, FrontDuctLift = .06f;

    private static void SpreadFans(Transform aircraft, Dictionary<string, Transform> nodes, float size)
    {
        foreach (string suffix in new[] { "FL", "FR", "RL", "RR" })
        {
            if (!nodes.TryGetValue("Duct_" + suffix, out Transform duct)) continue;
            float sign = suffix.EndsWith("L") ? -1f : 1f;
            duct.position += aircraft.TransformVector(new Vector3(sign * DuctSpread, suffix[0] == 'F' ? FrontDuctLift : 0f, 0f) * size);
        }
    }

    private static void BuildMastBeacon(Transform aircraft, Dictionary<string, Transform> nodes, float size)
    {
        if (!nodes.TryGetValue("C2_Mast", out Transform mast)) return;

        SkylarkMeshKit.AircraftPart("C2_Mast_Beacon", aircraft, mast, mast.position, size, SkylarkMeshKit.LampBase,
            b => b.Cylinder(new Vector3(0f, .118f, 0f), new Vector3(0f, .136f, 0f), .024f, .018f, 8), nodes, castShadows: false);
    }
}

/// <summary>
/// Replaces Skylark exterior prefab meshes from the embedded <c>BoscaliSummer.Skylark.Airframe</c> archive while preserving
/// original meshes for colliders.
/// </summary>
internal static class SkylarkAirframeMeshes
{
    private const string ResourceName = "BoscaliSummer.Skylark.Airframe";
    private const uint MagicV1 = 0x31414B53; // "SKA1"
    private const uint MagicV2 = 0x32414B53; // "SKA2"
    private const int FormatVersionV1 = 1;
    private const int FormatVersionV2 = 2;

    internal static readonly Dictionary<Transform, Mesh> OriginalMeshes = new Dictionary<Transform, Mesh>();
    private static readonly Dictionary<string, Mesh> Extras = new Dictionary<string, Mesh>(StringComparer.Ordinal);
    private static readonly List<Mesh> UploadCandidates = new List<Mesh>(128);
    private static bool loggedMissing;

    /// <summary>
    /// A node for a mesh of the archive the prefab has none for. It wears the skin of <paramref name="host"/> and joins the nodes, so
    /// livery and damage reach it. Without the archive (a dedicated server) the node is empty.
    /// </summary>
    internal static Transform Hang(string name, Transform parent, Transform host, Dictionary<string, Transform> nodes)
    {
        var go = new GameObject(name) { layer = host.gameObject.layer };
        go.transform.SetParent(parent, false);
        if (Extras.TryGetValue(name, out Mesh mesh) && host.TryGetComponent(out Renderer skin))
        {
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = skin.sharedMaterial;
        }
        nodes[name] = go.transform;
        return go.transform;
    }

    internal static void ClearOriginalMeshes()
    {
        OriginalMeshes.Clear();
    }

    /// <summary>
    /// Marks non-collider, non-glazing T0 procedural meshes GPU-only after template refit (including
    /// <see cref="SkylarkCockpit"/> mesh reads) has finished.
    /// </summary>
    internal static void FinalizeMeshes(Transform root)
    {
        if (UploadCandidates.Count == 0) return;
        HashSet<Mesh> colliderMeshes = null;
        if (root != null)
        {
            foreach (MeshCollider collider in root.GetComponentsInChildren<MeshCollider>(true))
            {
                if (collider == null || collider.sharedMesh == null) continue;
                colliderMeshes ??= new HashSet<Mesh>();
                colliderMeshes.Add(collider.sharedMesh);
            }
        }
        for (int i = 0; i < UploadCandidates.Count; i++)
        {
            Mesh mesh = UploadCandidates[i];
            if (mesh == null || !mesh.isReadable) continue;
            if (colliderMeshes != null && colliderMeshes.Contains(mesh)) continue;
            mesh.UploadMeshData(true);
        }
        UploadCandidates.Clear();
    }

    private static Vector3[] ReadVector3Array(BinaryReader reader, int count)
    {
        var values = new Vector3[count];
        for (int i = 0; i < count; i++) values[i] = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        return values;
    }

    private static Vector2[] ReadVector2Array(BinaryReader reader, int count)
    {
        var values = new Vector2[count];
        for (int i = 0; i < count; i++) values[i] = new Vector2(reader.ReadSingle(), reader.ReadSingle());
        return values;
    }

    private static void SkipBytes(BinaryReader reader, long count, byte[] scratch)
    {
        if (count <= 0) return;
        Stream stream = reader.BaseStream;
        if (stream.CanSeek)
        {
            stream.Seek(count, SeekOrigin.Current);
            return;
        }
        long remaining = count;
        while (remaining > 0)
        {
            int chunk = (int)Math.Min(remaining, scratch.Length);
            int read = stream.Read(scratch, 0, chunk);
            if (read <= 0) throw new EndOfStreamException();
            remaining -= read;
        }
    }

    private static void SkipDeltaIndices(BinaryReader reader, int count)
    {
        for (int i = 0; i < count; i++)
        {
            int shift = 0;
            while (true)
            {
                byte b = reader.ReadByte();
                if ((b & 0x80) == 0) break;
                shift += 7;
                if (shift >= 35) throw new InvalidDataException("Corrupt index varint");
            }
        }
    }

    internal static void Apply(Transform model, Dictionary<string, Transform> nodes)
    {
        if (GameManager.IsHeadless || model == null || nodes == null) return;

        OriginalMeshes.Clear();
        Extras.Clear();
        UploadCandidates.Clear();
        try
        {
            byte[] data = AssetStore.Bytes(ResourceName, 64 * 1024 * 1024);
            if (data == null)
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

            using var reader = new BinaryReader(FastCodec.OpenCompressedReadStream(data, 0, data.Length));
            uint magic = reader.ReadUInt32();
            int version = reader.ReadInt32();
            bool quantized = magic == MagicV2 && version == FormatVersionV2;
            if (!quantized && !(magic == MagicV1 && version == FormatVersionV1))
                throw new InvalidDataException("Invalid Skylark airframe mesh header: 0x" + magic.ToString("X8") + " v" + version);
            int count = reader.ReadInt32();

            int applied = 0;
            byte[] skipScratch = null;
            for (int i = 0; i < count; i++)
            {
                string meshName = reader.ReadString();
                byte tier = reader.ReadByte();
                if (tier != 0)
                {
                    skipScratch ??= new byte[512];
                    if (quantized)
                    {
                        int skipVerts = reader.ReadInt32();
                        int skipUvs = reader.ReadByte();
                        int skipIndices = reader.ReadInt32();
                        // 6 floats (min/span) + u16*3 pos + sbyte*2 oct normals + u16*2*uvChannels half UVs
                        long fixedBytes = 24L + (8L + 4L * skipUvs) * skipVerts;
                        SkipBytes(reader, fixedBytes, skipScratch);
                        SkipDeltaIndices(reader, skipIndices);
                    }
                    else
                    {
                        int skipVerts = reader.ReadInt32();
                        SkipBytes(reader, 24L * skipVerts, skipScratch); // Vector3 positions + normals
                        int skipUvs = reader.ReadInt32();
                        SkipBytes(reader, 8L * skipUvs * skipVerts, skipScratch); // Vector2 UVs
                        int skipIndices = reader.ReadInt32();
                        SkipBytes(reader, 4L * skipIndices, skipScratch);
                    }
                    continue;
                }
                int vertexCount;
                Vector3[] positions;
                Vector3[] normals;
                int uvChannels;
                Vector2[][] uvs;
                int[] indices;
                if (quantized)
                {
                    vertexCount = reader.ReadInt32();
                    uvChannels = reader.ReadByte();
                    int indexCount = reader.ReadInt32();
                    float minX = reader.ReadSingle(), minY = reader.ReadSingle(), minZ = reader.ReadSingle();
                    float spanX = reader.ReadSingle(), spanY = reader.ReadSingle(), spanZ = reader.ReadSingle();
                    CompactMeshCodec.ReadQuantizedPositions(reader, vertexCount, minX, minY, minZ, spanX, spanY, spanZ,
                        out float[] px, out float[] py, out float[] pz);
                    CompactMeshCodec.ReadOctNormals(reader, vertexCount, out float[] nx, out float[] ny, out float[] nz);
                    positions = new Vector3[vertexCount];
                    normals = new Vector3[vertexCount];
                    for (int v = 0; v < vertexCount; v++)
                    {
                        positions[v] = new Vector3(px[v], py[v], pz[v]);
                        normals[v] = new Vector3(nx[v], ny[v], nz[v]);
                    }
                    uvs = new Vector2[uvChannels][];
                    for (int ch = 0; ch < uvChannels; ch++)
                    {
                        CompactMeshCodec.ReadHalfUvs(reader, vertexCount, out float[] u, out float[] v);
                        var chan = new Vector2[vertexCount];
                        for (int k = 0; k < vertexCount; k++) chan[k] = new Vector2(u[k], v[k]);
                        uvs[ch] = chan;
                    }
                    indices = CompactMeshCodec.ReadDeltaIndices(reader, indexCount);
                }
                else
                {
                    vertexCount = reader.ReadInt32();
                    positions = ReadVector3Array(reader, vertexCount);
                    normals = ReadVector3Array(reader, vertexCount);
                    uvChannels = reader.ReadInt32();
                    uvs = new Vector2[uvChannels][];
                    for (int ch = 0; ch < uvChannels; ch++) uvs[ch] = ReadVector2Array(reader, vertexCount);
                    int indexCount = reader.ReadInt32();
                    indices = new int[indexCount];
                    for (int k = 0; k < indexCount; k++)
                        indices[k] = reader.ReadInt32();
                }

                byMeshName.TryGetValue(meshName, out List<MeshFilter> targets);

                var mesh = new Mesh
                {
                    name = "BS_Skylark_" + meshName + "_T0",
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
                if (AirframeMeshPolicy.ShouldUploadSkylarkMesh(meshName))
                    UploadCandidates.Add(mesh);

                if (targets == null)
                {
                    Extras[meshName] = mesh;
                    continue;
                }
                foreach (MeshFilter filter in targets)
                {
                    if (!filter.name.EndsWith("_LOD", StringComparison.Ordinal)) OriginalMeshes[filter.transform] = filter.sharedMesh;
                    filter.sharedMesh = mesh;
                }
                applied++;
            }

            string msg = "[Skylark] airframe meshes applied: " + applied;
            if (AircraftModule.Log != null) AircraftModule.Log.LogInfo(msg);
            else Debug.Log(msg);
        }
        catch (Exception ex)
        {
            OriginalMeshes.Clear();
            Extras.Clear();
            UploadCandidates.Clear();
            string msg = "[Skylark] Airframe mesh override failed; keeping prefab meshes: " + ex;
            if (AircraftModule.Log != null) AircraftModule.Log.LogWarning(msg);
            else Debug.LogWarning(msg);
        }
    }
}
