using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Skylark
{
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
                        cowl.SetUVs(channel, lathe.Select(uv => skinUv[channel] + new Vector2(uv.x / 16f, uv.y / 4f) * PatchUv).ToArray());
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
                var scaled = new List<Transform>();
                foreach (Transform part in new[] { rotor, nodes["Rotor_" + suffix + "_Blur"] })
                {
                    if (scaled.Any(part.IsChildOf)) continue;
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
}
