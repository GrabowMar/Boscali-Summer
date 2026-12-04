using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace BoscaliSummer.Features.Skylark
{
    internal static class SkylarkMeshKit
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static readonly int MetallicId = Shader.PropertyToID("_Metallic");
        private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
        private static readonly int GlossinessId = Shader.PropertyToID("_Glossiness");
        private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");

        private static Material graphite, ceramic, darkAlloy, chrome, copperCoil, optical, hazardYellow, hvOrange, primerInterior, consoleDark, switchRed, lampBase;
        private static Material satinTitanium, ductLiner, ductExit, fanComposite, spinnerGrey;
        private static Material charredComposite, tornSpar, burntBulkhead;
        private static Material panelGrey, knobBlack, consoleWhite, dashTrim, dashFrame, handleWhite;

        internal static Material Graphite => graphite != null ? graphite : (graphite = Coat("Graphite", new Color(.32f, .34f, .36f), .18f, .36f));
        internal static Material Ceramic => ceramic != null ? ceramic : (ceramic = Coat("Ceramic", new Color(.18f, .20f, .23f), .04f, .32f));
        internal static Material DarkAlloy => darkAlloy != null ? darkAlloy : (darkAlloy = Coat("DarkAlloy", new Color(.23f, .25f, .28f), .65f, .48f));
        internal static Material Chrome => chrome != null ? chrome : (chrome = Coat("Chrome", new Color(.78f, .82f, .86f), .92f, .88f));
        internal static Material SatinTitanium => satinTitanium != null ? satinTitanium : (satinTitanium = Coat("SatinTitanium", new Color(.55f, .56f, .58f), .6f, .45f));
        internal static Material DuctLiner => ductLiner != null ? ductLiner : (ductLiner = Coat("DuctLiner", new Color(.34f, .35f, .37f), .1f, .3f));
        internal static Material DuctExit => ductExit != null ? ductExit : (ductExit = Coat("DuctExit", new Color(.12f, .12f, .13f), .2f, .3f));
        internal static Material FanComposite => fanComposite != null ? fanComposite : (fanComposite = Coat("FanComposite", new Color(.40f, .41f, .43f), .35f, .4f));
        internal static Material SpinnerGrey => spinnerGrey != null ? spinnerGrey : (spinnerGrey = Coat("SpinnerGrey", new Color(.42f, .43f, .45f), .15f, .35f));
        internal static Material CopperCoil
        {
            get
            {
                if (copperCoil != null) return copperCoil;
                copperCoil = Coat("CopperCoil", new Color(.36f, .25f, .20f), .72f, .55f);
                if (copperCoil != null)
                {
                    copperCoil.EnableKeyword("_EMISSION");
                    if (copperCoil.HasProperty(EmissionColorId)) copperCoil.SetColor(EmissionColorId, Color.black);
                }
                return copperCoil;
            }
        }
        internal static Material Optical => optical != null ? optical : (optical = Coat("Optical", new Color(.12f, .23f, .25f), .48f, .76f));
        internal static Material HazardYellow => hazardYellow != null ? hazardYellow : (hazardYellow = Coat("HazardYellow", new Color(.83f, .64f, .11f), .12f, .35f));
        internal static Material HvOrange => hvOrange != null ? hvOrange : (hvOrange = Coat("HvOrange", new Color(.79f, .32f, .09f), .15f, .40f));
        internal static Material PrimerInterior => primerInterior != null ? primerInterior : (primerInterior = Coat("PrimerInterior", new Color(.20f, .24f, .22f), .10f, .25f));
        internal static Material CharredComposite => charredComposite != null ? charredComposite : (charredComposite = Coat("CharredComposite", new Color(.075f, .072f, .070f), .05f, .14f));
        internal static Material TornSpar => tornSpar != null ? tornSpar : (tornSpar = Coat("TornSpar", new Color(.46f, .48f, .51f), .78f, .52f));
        internal static Material BurntBulkhead => burntBulkhead != null ? burntBulkhead : (burntBulkhead = Coat("BurntBulkhead", new Color(.11f, .12f, .11f), .18f, .22f));

        internal static Material ConsoleDark => consoleDark != null ? consoleDark : (consoleDark = Trimmed(Coat("ConsoleDark", new Color(.095f, .11f, .125f), .12f, .28f)));
        internal static Material PanelGrey => panelGrey != null ? panelGrey : (panelGrey = Trimmed(Coat("PanelGrey", new Color(.135f, .145f, .16f), .10f, .30f)));
        internal static Material KnobBlack => knobBlack != null ? knobBlack : (knobBlack = Coat("KnobBlack", new Color(.035f, .036f, .04f), .05f, .35f));
        internal static Material DashTrim => dashTrim != null ? dashTrim : (dashTrim = Trimmed(Coat("DashTrim", new Color(.19f, .20f, .215f), .10f, .30f)));
        // Untrimmed: bezels and frames carry their edges in geometry, and the 0..1 trim border would stretch across thin members.
        internal static Material DashFrame => dashFrame != null ? dashFrame : (dashFrame = Coat("DashFrame", new Color(.17f, .18f, .195f), .25f, .42f));
        internal static Material HandleWhite => handleWhite != null ? handleWhite : (handleWhite = Coat("HandleWhite", new Color(.55f, .55f, .53f), .02f, .30f));
        internal static Material ConsoleWhite =>consoleWhite != null ? consoleWhite : (consoleWhite = Coat("ConsoleWhite", new Color(.82f, .82f, .80f), .02f, .40f));
        internal static Material SwitchRed => switchRed != null ? switchRed : (switchRed = Coat("SwitchRed", new Color(.62f, .13f, .12f), .15f, .42f));
        internal static Material LampBase
        {
            get
            {
                if (lampBase != null) return lampBase;
                lampBase = Coat("LampBase", new Color(.08f, .09f, .10f), .08f, .45f);
                if (lampBase != null)
                {
                    lampBase.EnableKeyword("_EMISSION");
                    if (lampBase.HasProperty(EmissionColorId)) lampBase.SetColor(EmissionColorId, Color.black);
                }
                return lampBase;
            }
        }

        internal static void SetLamp(Renderer renderer, MaterialPropertyBlock block, Color baseColor, Color emissionColor)
        {
            if (renderer == null || block == null) return;
            renderer.GetPropertyBlock(block);
            block.SetColor(BaseColorId, baseColor);
            block.SetColor(ColorId, baseColor);
            block.SetColor(EmissionColorId, emissionColor);
            renderer.SetPropertyBlock(block);
        }

        private static Shader LitShader()
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            return shader != null ? shader : Shader.Find("Standard");
        }

        private static Texture2D trim;

        // Panel trim multiplied over the base colour: darker border, a lighter bevel line inside it, faint grain. Box faces map 0..1, so
        // every plate face gets its own frame. No fastener dots: the plates already carry real screw heads.
        private static Material Trimmed(Material material)
        {
            if (material == null) return null;
            if (trim == null)
            {
                const int n = 128;
                trim = new Texture2D(n, n, TextureFormat.RGBA32, true) { name = "BS_Skylark_PanelTrim", wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontUnloadUnusedAsset };
                var px = new Color32[n * n];
                var grain = new System.Random(7);
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        int edge = Mathf.Min(Mathf.Min(x, y), Mathf.Min(n - 1 - x, n - 1 - y));
                        float v = edge < 4 ? .62f : edge == 5 ? 1.18f : 1f;
                        v *= .96f + (float)grain.NextDouble() * .06f;
                        byte b = (byte)Mathf.Clamp(Mathf.RoundToInt(v * 216f), 0, 255);
                        px[y * n + x] = new Color32(b, b, b, 255);
                    }
                trim.SetPixels32(px);
                trim.Apply(true, true);
            }
            // The map is 216/255 grey, so lift the tint to keep the flat interior at the original colour.
            Color tint = material.color * (255f / 216f);
            tint.a = 1f;
            material.mainTexture = trim;
            if (material.HasProperty(BaseMapId)) material.SetTexture(BaseMapId, trim);
            material.color = tint;
            if (material.HasProperty(BaseColorId)) material.SetColor(BaseColorId, tint);
            return material;
        }

        private static Material Coat(string name, Color colour, float metallic, float smoothness)
        {
            Shader shader = LitShader();
            if (shader == null) return null;
            var material = new Material(shader) { name = "BS_Skylark_" + name, color = colour, hideFlags = HideFlags.DontUnloadUnusedAsset };
            if (material.HasProperty(BaseColorId)) material.SetColor(BaseColorId, colour);
            if (material.HasProperty(MetallicId)) material.SetFloat(MetallicId, metallic);
            if (material.HasProperty(SmoothnessId)) material.SetFloat(SmoothnessId, smoothness);
            else if (material.HasProperty(GlossinessId)) material.SetFloat(GlossinessId, smoothness);
            return material;
        }

        internal sealed class Builder
        {
            private readonly List<Vector3> vertices = new List<Vector3>();
            private readonly List<int> indices = new List<int>();
            private readonly List<Vector3> normals = new List<Vector3>();
            private readonly List<Vector2> uvs = new List<Vector2>();

            internal bool IsEmpty => vertices.Count == 0;

            internal void Triangle(Vector3 a, Vector3 b, Vector3 c, Vector3 outward)
            {
                int first = vertices.Count;
                Vector3 face = Vector3.Cross(b - a, c - a);
                bool forward = Vector3.Dot(face, outward) > 0f;
                face = (forward ? face : -face).normalized;
                vertices.Add(a);
                vertices.Add(b);
                vertices.Add(c);
                normals.Add(face);
                normals.Add(face);
                normals.Add(face);
                uvs.Add(Planar(a, face));
                uvs.Add(Planar(b, face));
                uvs.Add(Planar(c, face));
                indices.Add(first);
                indices.Add(first + (forward ? 1 : 2));
                indices.Add(first + (forward ? 2 : 1));
            }

            // Curved walls get per-vertex normals so they shade round; caps and boxes keep flat normals and hard edges.
            private void SmoothQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 na, Vector3 nb, Vector3 nc, Vector3 nd, Vector3 outward)
            {
                int first = vertices.Count;
                vertices.Add(a);
                vertices.Add(b);
                vertices.Add(c);
                vertices.Add(d);
                normals.Add(na);
                normals.Add(nb);
                normals.Add(nc);
                normals.Add(nd);
                Vector3 n = (na + nb + nc + nd).normalized;
                uvs.Add(Planar(a, n));
                uvs.Add(Planar(b, n));
                uvs.Add(Planar(c, n));
                uvs.Add(Planar(d, n));
                bool forward = Vector3.Dot(Vector3.Cross(b - a, c - a), outward) > 0f;
                indices.Add(first);
                indices.Add(first + (forward ? 1 : 2));
                indices.Add(first + (forward ? 2 : 1));
                indices.Add(first);
                indices.Add(first + (forward ? 2 : 3));
                indices.Add(first + (forward ? 3 : 2));
            }

            internal void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward)
            {
                Triangle(a, b, c, outward);
                Triangle(a, c, d, outward);
            }

            // Planar projection on the two axes the normal is least aligned with; 1 UV = .25 m.
            private static Vector2 Planar(Vector3 p, Vector3 n)
            {
                float ax = Mathf.Abs(n.x), ay = Mathf.Abs(n.y), az = Mathf.Abs(n.z);
                Vector2 uv = ax >= ay && ax >= az ? new Vector2(p.z, p.y) : ay >= az ? new Vector2(p.x, p.z) : new Vector2(p.x, p.y);
                return uv * 4f;
            }

            // Box face a-b-c-d (counter-clockwise from bottom-left) mapped 0..1 so a trim frame fits each face.
            private void FaceQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward)
            {
                Quad(a, b, c, d, outward);
                int last = uvs.Count;
                uvs[last - 6] = new Vector2(0f, 0f); uvs[last - 5] = new Vector2(1f, 0f); uvs[last - 4] = new Vector2(1f, 1f);
                uvs[last - 3] = new Vector2(0f, 0f); uvs[last - 2] = new Vector2(1f, 1f); uvs[last - 1] = new Vector2(0f, 1f);
            }

            internal void Box(Vector3 center, Vector3 size) => Box(center, size, Quaternion.identity);

            internal void Box(Vector3 center, Vector3 size, Quaternion rotation)
            {
                Vector3 h = size * .5f;
                Vector3 P(float sx, float sy, float sz) => center + rotation * new Vector3(sx * h.x, sy * h.y, sz * h.z);
                Vector3 lbf = P(-1, -1, 1), rbf = P(1, -1, 1), rtf = P(1, 1, 1), ltf = P(-1, 1, 1);
                Vector3 lbb = P(-1, -1, -1), rbb = P(1, -1, -1), rtb = P(1, 1, -1), ltb = P(-1, 1, -1);
                FaceQuad(lbf, rbf, rtf, ltf, rotation * Vector3.forward);
                FaceQuad(rbb, lbb, ltb, rtb, rotation * Vector3.back);
                FaceQuad(ltf, rtf, rtb, ltb, rotation * Vector3.up);
                FaceQuad(lbb, rbb, rbf, lbf, rotation * Vector3.down);
                FaceQuad(lbb, lbf, ltf, ltb, rotation * Vector3.left);
                FaceQuad(rbf, rbb, rtb, rtf, rotation * Vector3.right);
            }

            // Solid swept from face quad a-b-c-d by `depth`; every side faces away from the centre, so a-b-c-d may be any convex quad.
            internal void Slab(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 depth)
            {
                Vector3 centre = (a + b + c + d) * .25f + depth * .5f;
                Vector3 a2 = a + depth, b2 = b + depth, c2 = c + depth, d2 = d + depth;
                void Side(Vector3 p, Vector3 q, Vector3 r, Vector3 s) => Quad(p, q, r, s, (p + q + r + s) * .25f - centre);
                Side(a, b, c, d);
                Side(a2, b2, c2, d2);
                Side(a, b, b2, a2);
                Side(b, c, c2, b2);
                Side(c, d, d2, c2);
                Side(d, a, a2, d2);
            }

            // Maps every quad 0..1 like Box faces, so a Trimmed material draws a panel border round each Slab facet.
            // Only for builders made of Box/Slab/Quad: those add vertices in groups of six (a b c, a c d).
            internal void FaceUvs()
            {
                for (int i = 0; i + 5 < uvs.Count; i += 6)
                {
                    uvs[i] = new Vector2(0f, 0f); uvs[i + 1] = new Vector2(1f, 0f); uvs[i + 2] = new Vector2(1f, 1f);
                    uvs[i + 3] = new Vector2(0f, 0f); uvs[i + 4] = new Vector2(1f, 1f); uvs[i + 5] = new Vector2(0f, 1f);
                }
            }

            // Every UV from `from` on points at the trim's flat interior, so a Trimmed material draws plain colour with no border.
            internal void SolidUvs(int from = 0)
            {
                for (int i = from; i < uvs.Count; i++) uvs[i] = new Vector2(.5f, .5f);
            }

            internal void BevelBox(Vector3 center, Vector3 size, float bevel) => BevelBox(center, size, Quaternion.identity, bevel);

            // Box with every edge cut at 45 deg by `bevel`: 6 faces mapped 0..1 like Box, 12 edge strips and 8 corner triangles,
            // all flat-shaded. The cuts get the trim's plain interior so they catch light instead of the dark border.
            internal void BevelBox(Vector3 center, Vector3 size, Quaternion rotation, float bevel)
            {
                Vector3 h = size * .5f;
                float b = Mathf.Min(bevel, Mathf.Min(h.x, Mathf.Min(h.y, h.z)) * .9f);
                Vector3 inner = h - Vector3.one * b;
                // Corner of the facet on axis `full`: that axis at the outer extent, the other two at the inner one, signs from `s`.
                Vector3 P(int full, Vector3 s)
                {
                    Vector3 p = Vector3.Scale(inner, s);
                    p[full] = s[full] * h[full];
                    return center + rotation * p;
                }
                for (int a = 0; a < 3; a++)
                    for (float sa = -1f; sa <= 1f; sa += 2f)
                    {
                        int u = (a + 1) % 3, v = (a + 2) % 3;
                        Vector3 S(float su, float sv)
                        {
                            Vector3 s = default;
                            s[a] = sa;
                            s[u] = su;
                            s[v] = sv;
                            return s;
                        }
                        Vector3 n = default;
                        n[a] = sa;
                        FaceQuad(P(a, S(-1f, -1f)), P(a, S(1f, -1f)), P(a, S(1f, 1f)), P(a, S(-1f, 1f)), rotation * n);
                        for (float su = -1f; su <= 1f; su += 2f)
                        {
                            Vector3 e = n;
                            e[u] = su;
                            int first = uvs.Count;
                            Quad(P(a, S(su, -1f)), P(a, S(su, 1f)), P(u, S(su, 1f)), P(u, S(su, -1f)), rotation * e);
                            SolidUvs(first);
                        }
                    }
                for (int k = 0; k < 8; k++)
                {
                    var s = new Vector3((k & 1) == 0 ? -1f : 1f, (k & 2) == 0 ? -1f : 1f, (k & 4) == 0 ? -1f : 1f);
                    int first = uvs.Count;
                    Triangle(P(0, s), P(1, s), P(2, s), rotation * s);
                    SolidUvs(first);
                }
            }

            // Rectangular frame in the local XY plane, front toward -z: rounded outer corners (`arc` segments each, 1 = a straight cut),
            // a 45 deg chamfer round the front edge, a flat lip down to the opening and an inner wall; open at the back. Flat normals per facet.
            internal void Bezel(Vector3 center, Vector2 outer, Vector2 inner, float depth, float radius, float chamfer, int arc = 4)
            {
                arc = Mathf.Max(1, arc);
                float zBack = center.z + depth * .5f, zFront = center.z - depth * .5f;
                Vector3[] Ring(Vector2 half, float r, float z)
                {
                    r = Mathf.Clamp(r, .0005f, Mathf.Min(half.x, half.y));
                    var ring = new Vector3[4 * (arc + 1)];
                    for (int k = 0, n = 0; k < 4; k++)
                    {
                        var corner = new Vector2(k == 0 || k == 3 ? half.x - r : r - half.x, k < 2 ? half.y - r : r - half.y);
                        for (int s = 0; s <= arc; s++, n++)
                        {
                            float ang = (k + s / (float)arc) * Mathf.PI * .5f;
                            ring[n] = new Vector3(center.x + corner.x + Mathf.Cos(ang) * r, center.y + corner.y + Mathf.Sin(ang) * r, z);
                        }
                    }
                    return ring;
                }
                Vector2 ho = outer * .5f, hi = inner * .5f;
                float rIn = radius - (ho.x - hi.x);
                Vector3[] back = Ring(ho, radius, zBack), edge = Ring(ho, radius, zFront + chamfer);
                Vector3[] lip = Ring(ho - Vector2.one * chamfer, radius - chamfer, zFront);
                Vector3[] hole = Ring(hi, rIn, zFront), holeBack = Ring(hi, rIn, zBack);
                for (int p = 0; p < back.Length; p++)
                {
                    int q = (p + 1) % back.Length;
                    Vector3 radial = (back[p] + back[q]) * .5f - center;
                    radial.z = 0f;
                    radial.Normalize();
                    Quad(back[p], back[q], edge[q], edge[p], radial);
                    Quad(edge[p], edge[q], lip[q], lip[p], radial + Vector3.back);
                    Quad(lip[p], lip[q], hole[q], hole[p], Vector3.back);
                    Quad(hole[p], hole[q], holeBack[q], holeBack[p], -radial);
                }
            }

            internal void Prism(Vector3 a, Vector3 b, float width, float height)
            {
                Vector3 span = b - a;
                float len = span.magnitude;
                if (len < .0001f) return;
                Vector3 fwd = span / len;
                Vector3 upHint = Mathf.Abs(Vector3.Dot(fwd, Vector3.up)) > .92f ? Vector3.forward : Vector3.up;
                Quaternion rot = Quaternion.LookRotation(fwd, upHint);
                Box((a + b) * .5f, new Vector3(width, height, len), rot);
            }

            internal void Cylinder(Vector3 a, Vector3 b, float radiusA, float radiusB, int sides = 10, bool capEnds = true)
            {
                Vector3 span = b - a;
                float len = span.magnitude;
                if (len < .0001f || sides < 3) return;
                Vector3 fwd = span / len;
                Vector3 upHint = Mathf.Abs(Vector3.Dot(fwd, Vector3.up)) > .92f ? Vector3.forward : Vector3.up;
                Vector3 right = Vector3.Cross(upHint, fwd).normalized;
                Vector3 up = Vector3.Cross(fwd, right);

                var ringA = new Vector3[sides];
                var ringB = new Vector3[sides];
                var wall = new Vector3[sides];
                for (int i = 0; i < sides; i++)
                {
                    float ang = i * Mathf.PI * 2f / sides;
                    Vector3 radial = right * Mathf.Cos(ang) + up * Mathf.Sin(ang);
                    ringA[i] = a + radial * radiusA;
                    ringB[i] = b + radial * radiusB;
                    wall[i] = (radial * len + fwd * (radiusA - radiusB)).normalized;
                }
                for (int i = 0; i < sides; i++)
                {
                    int next = (i + 1) % sides;
                    Vector3 mid = ((ringA[i] + ringA[next] + ringB[i] + ringB[next]) * .25f) - ((a + b) * .5f);
                    SmoothQuad(ringA[i], ringA[next], ringB[next], ringB[i], wall[i], wall[next], wall[next], wall[i], mid);
                    if (capEnds)
                    {
                        Triangle(a, ringA[next], ringA[i], -fwd);
                        Triangle(b, ringB[i], ringB[next], fwd);
                    }
                }
            }

            internal void HollowRing(Vector3 center, Vector3 axis, float innerRadius, float outerRadius, float length, int sides = 14)
            {
                Vector3 fwd = axis.normalized;
                Vector3 upHint = Mathf.Abs(Vector3.Dot(fwd, Vector3.up)) > .92f ? Vector3.forward : Vector3.up;
                Vector3 right = Vector3.Cross(upHint, fwd).normalized;
                Vector3 up = Vector3.Cross(fwd, right);
                Vector3 half = fwd * (length * .5f);

                var inA = new Vector3[sides];
                var inB = new Vector3[sides];
                var outA = new Vector3[sides];
                var outB = new Vector3[sides];
                var radials = new Vector3[sides];
                for (int i = 0; i < sides; i++)
                {
                    float ang = i * Mathf.PI * 2f / sides;
                    Vector3 radial = right * Mathf.Cos(ang) + up * Mathf.Sin(ang);
                    radials[i] = radial;
                    inA[i] = center - half + radial * innerRadius;
                    inB[i] = center + half + radial * innerRadius;
                    outA[i] = center - half + radial * outerRadius;
                    outB[i] = center + half + radial * outerRadius;
                }
                for (int i = 0; i < sides; i++)
                {
                    int next = (i + 1) % sides;
                    Vector3 midRadial = ((outA[i] + outA[next]) * .5f) - (center - half);
                    SmoothQuad(outA[i], outA[next], outB[next], outB[i], radials[i], radials[next], radials[next], radials[i], midRadial);
                    SmoothQuad(inB[i], inB[next], inA[next], inA[i], -radials[i], -radials[next], -radials[next], -radials[i], -midRadial);
                    Quad(inA[i], inA[next], outA[next], outA[i], -fwd);
                    Quad(outB[i], outB[next], inB[next], inB[i], fwd);
                }
            }

            internal Mesh BuildMesh(string name)
            {
                var mesh = new Mesh { name = name, hideFlags = HideFlags.DontUnloadUnusedAsset };
                mesh.SetVertices(vertices);
                mesh.SetTriangles(indices, 0);
                mesh.SetNormals(normals);
                mesh.SetUVs(0, uvs);
                mesh.RecalculateBounds();
                mesh.RecalculateTangents();
                return mesh;
            }

            internal Transform Attach(string name, Transform parent, Vector3 localPosition, Quaternion localRotation, Vector3 localScale,
                Material material, int layer, bool castShadows = true)
            {
                var go = new GameObject(name) { layer = layer };
                Transform t = go.transform;
                t.SetParent(parent, false);
                t.SetLocalPositionAndRotation(localPosition, localRotation);
                t.localScale = localScale;
                go.AddComponent<MeshFilter>().sharedMesh = BuildMesh(name);
                MeshRenderer renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
                renderer.receiveShadows = true;
                return t;
            }

            internal Transform AttachInAircraftFrame(string name, Transform aircraft, Transform parent, Vector3 worldOrigin,
                float size, Material material, Dictionary<string, Transform> nodes = null, bool castShadows = true)
            {
                Transform t = SkylarkTemplate.Empty(name, parent, worldOrigin);
                t.rotation = aircraft.rotation;
                t.localScale = Vector3.one * size;
                t.gameObject.layer = parent.gameObject.layer;
                t.gameObject.AddComponent<MeshFilter>().sharedMesh = BuildMesh(name);
                MeshRenderer renderer = t.gameObject.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
                renderer.receiveShadows = true;
                if (nodes != null) nodes[name] = t;
                return t;
            }
        }
    }
}
