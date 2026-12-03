using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Nightjar
{
    internal static class NightjarJetMesh
    {
        private const float Length = 3.9f;
        private const float ExitBand = .75f;

        // The lower atlas is the side view of the gas sheet. The upper band is the glowing
        // aperture seen looking directly up the nozzle. Both dissolve to transparent at the edge.
        internal static Texture2D Texture()
        {
            const int width = 256, height = 128;
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, true)
            {
                name = "Apogee exhaust emission",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear
            };
            var pixels = new Color32[width * height];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    float u = (x + .5f) / width, v = (y + .5f) / height;
                    pixels[y * width + x] = v < ExitBand
                        ? Shear(u, 2f * v / ExitBand - 1f)
                        : Aperture(2f * u - 1f, 2f * (v - ExitBand) / (1f - ExitBand) - 1f);
                }
            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            return texture;
        }

        private static Color Shear(float along, float across)
        {
            float noise = Mathf.PerlinNoise(along * 5.2f + 2.73f, across * 1.65f + 7.1f);
            float centre = Mathf.Sin(7.8f * along) * .06f * along;
            float lateral = Mathf.Abs(across - centre);
            float edge = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.25f, .99f, lateral));
            float hot = Mathf.Exp(-lateral * lateral * 47f) * Mathf.Pow(1f - along, 2.4f);
            float gate = Mathf.Exp(-along * 13f);
            var gas = Color.Lerp(new Color(.29f, .64f, 1f), new Color(.48f, .35f, .97f), along * .75f + .2f);
            gas = Color.Lerp(gas, new Color(.76f, .91f, 1f), gate * .62f);
            gas = Color.Lerp(gas, new Color(1f, .68f, .38f), hot * .7f);
            // Uneven translucent shear and a pair of broad intensity variations, with no discrete shock rings.
            float ripple = .92f + .08f * Mathf.Cos(12.5f * along + noise * 2f);
            float fade = Mathf.Pow(1f - along, 1.48f);
            gas.a = edge * ripple * fade * (.46f + .30f * noise + .23f * hot);
            return gas;
        }

        private static Color Aperture(float x, float y)
        {
            float edge = Mathf.Pow(Mathf.Abs(x), 3f) + Mathf.Pow(Mathf.Abs(y), 3f);
            var color = Color.Lerp(new Color(.57f, .79f, 1f), new Color(.82f, .88f, .98f), Mathf.Exp(-3f * x * x - 5f * y * y));
            color.a = .71f * (1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(edge)));
            return color;
        }

        internal static Mesh Build()
        {
            var vertices = new List<Vector3>();
            var colors = new List<Color>();
            var uv = new List<Vector2>();
            var faces = new List<int>();
            // Several thin curved sheets give the flattened exhaust depth from above, beside and behind.
            // A scale of one on the parent represents the aperture's full width or height.
            AddSheet(-.47f, .32f, false);
            AddSheet(0f, .60f, false);
            AddSheet(.47f, .32f, false);
            AddSheet(0f, .46f, true);
            int face = vertices.Count;
            for (int corner = 0; corner < 4; corner++)
            {
                float x = (corner & 1) == 1 ? 1f : 0f, y = corner >= 2 ? 1f : 0f;
                vertices.Add(new Vector3((x - .5f) * .98f, (y - .5f) * .97f, -.028f));
                colors.Add(Color.white);
                uv.Add(new Vector2(x, Mathf.Lerp(ExitBand + .004f, .996f, y)));
            }
            AddQuad(face, face + 1, face + 2, face + 3);
            var mesh = new Mesh { name = "Apogee continuous jet" };
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(faces, 0);
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            return mesh;

            void AddSheet(float offset, float opacity, bool vertical)
            {
                const int axial = 15, transverse = 4;
                int first = vertices.Count;
                for (int i = 0; i <= axial; i++)
                {
                    float t = (float)i / axial;
                    float width = .94f * (1f - .54f * t + .055f * Mathf.Sin(6f * t));
                    float height = .85f * (1f - .36f * t + .16f * Mathf.Sin(3.3f * t));
                    for (int j = 0; j <= transverse; j++)
                    {
                        float s = 2f * j / transverse - 1f;
                        float bow = offset + .075f * (1f - s * s) * Mathf.Sin(4.5f * t + offset);
                        float span = s * Mathf.Sqrt(1f - offset * offset);
                        float x = (vertical ? bow : span) * width * .5f;
                        float y = (vertical ? span : bow) * height * .5f;
                        vertices.Add(new Vector3(x, y, -Length * t));
                        colors.Add(new Color(1f, 1f, 1f, opacity));
                        uv.Add(new Vector2(t, Mathf.Lerp(.004f, ExitBand - .004f, (s + 1f) * .5f)));
                        if (i == 0 || j == 0) continue;
                        int d = first + i * (transverse + 1) + j;
                        AddQuad(d - transverse - 2, d - transverse - 1, d - 1, d);
                    }
                }
            }

            void AddQuad(int a, int b, int c, int d)
            {
                faces.Add(a); faces.Add(b); faces.Add(c);
                faces.Add(c); faces.Add(b); faces.Add(d);
            }
        }
    }
}
