using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>
/// Exact physical basis extracted from an authored cockpit display mesh quad.
/// Front face points toward the pilot along <see cref="Normal"/>; WorldSpace Canvas faces <c>-Z</c>.
/// </summary>
internal struct MegaplaneQuadFrame
{
    public Vector3 Center;
    public Vector3 Right;
    public Vector3 Up;
    public Vector3 Normal;
    public float Width;
    public float Height;

    public static bool TryFromMeshVertices(
        Vector3[] verts,
        Vector3[] normals,
        Vector2[] uvs,
        int[] indices,
        int start,
        int count,
        out MegaplaneQuadFrame frame)
    {
        frame = default;
        if (verts == null || normals == null || uvs == null || indices == null || count < 3)
            return false;

        Vector3 sumPos = Vector3.zero;
        Vector3 sumNrm = Vector3.zero;
        int valid = 0;
        for (int i = start; i < start + count && i < indices.Length; i++)
        {
            int vi = indices[i];
            if (vi < 0 || vi >= verts.Length) continue;
            sumPos += verts[vi];
            sumNrm += normals[vi];
            valid++;
        }
        if (valid < 3 || sumNrm.sqrMagnitude < 1e-6f) return false;

        Vector3 nrm = sumNrm.normalized;
        Vector3 center = sumPos / valid;

        // Pick UV-increasing edge for horizontal axis.
        Vector3 right = Vector3.zero;
        float bestDu = 0.05f;
        for (int i = start; i + 2 < start + count && i + 2 < indices.Length; i += 3)
        {
            int a = indices[i], b = indices[i + 1], c = indices[i + 2];
            TestEdge(a, b);
            TestEdge(b, c);
            TestEdge(c, a);
        }
        void TestEdge(int i0, int i1)
        {
            float du = uvs[i1].x - uvs[i0].x;
            float dv = Mathf.Abs(uvs[i1].y - uvs[i0].y);
            if (du > bestDu && du > dv * 1.5f)
            {
                Vector3 edge = verts[i1] - verts[i0];
                edge -= nrm * Vector3.Dot(edge, nrm);
                if (edge.sqrMagnitude > 1e-6f)
                {
                    bestDu = du;
                    right = edge.normalized;
                }
            }
        }
        if (right.sqrMagnitude < 1e-6f)
            right = Vector3.Cross(Mathf.Abs(nrm.y) > 0.9f ? Vector3.forward : Vector3.up, nrm).normalized;

        Vector3 up = Vector3.Cross(right, nrm);
        if (up.sqrMagnitude < 1e-6f) return false;
        up.Normalize();
        right = Vector3.Cross(nrm, up).normalized;

        float minX = float.MaxValue, maxX = float.MinValue;
        float minY = float.MaxValue, maxY = float.MinValue;
        for (int i = start; i < start + count && i < indices.Length; i++)
        {
            Vector3 d = verts[indices[i]] - center;
            float px = Vector3.Dot(d, right);
            float py = Vector3.Dot(d, up);
            if (px < minX) minX = px;
            if (px > maxX) maxX = px;
            if (py < minY) minY = py;
            if (py > maxY) maxY = py;
        }
        float w = maxX - minX;
        float h = maxY - minY;
        if (w < 0.02f || h < 0.02f) return false;

        Vector3 adjustedCenter = center + right * ((minX + maxX) * 0.5f) + up * ((minY + maxY) * 0.5f);
        frame = new MegaplaneQuadFrame
        {
            Center = adjustedCenter,
            Right = right,
            Up = up,
            Normal = nrm,
            Width = w,
            Height = h,
        };
        return true;
    }

    public static bool TryFromMeshBounds(Mesh mesh, out MegaplaneQuadFrame frame)
    {
        frame = default;
        if (mesh == null || !mesh.isReadable) return false;
        Vector3[] v = mesh.vertices;
        Vector3[] n = mesh.normals;
        Vector2[] uv = mesh.uv;
        int[] tris = mesh.triangles;
        if (v.Length < 3 || n.Length != v.Length || uv.Length != v.Length || tris.Length < 3)
            return false;
        return TryFromMeshVertices(v, n, uv, tris, 0, tris.Length, out frame);
    }

    public Canvas CreateWorldCanvas(
        Transform parent,
        string name,
        float pxW,
        float pxH,
        int layer,
        float offsetAlongNormal,
        out RectTransform root)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Canvas)) { layer = layer };
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.localPosition = Center + Normal * offsetAlongNormal;
        // Unity uGUI Canvas front face is -Z; align -Z with Normal pointing toward the pilot.
        rt.localRotation = Quaternion.LookRotation(-Normal, Up);
        rt.sizeDelta = new Vector2(pxW, pxH);
        rt.localScale = new Vector3(Width / pxW, Height / pxH, 1f);

        var canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 2;
        canvas.enabled = false;
        root = rt;
        return canvas;
    }
}

internal sealed partial class MegaplanePrimaryFlightDisplay
{
    internal const int LampWidth = 72, LampHeight = 32;
    internal const int LampAtlasWidth = 8 * LampWidth;
    internal const int LampAtlasHeight = 2 * LampHeight;

    private static readonly Dictionary<char, uint> Glyph = new Dictionary<char, uint>
    {
        ['0']=0x699996, ['1']=0x262227, ['2']=0x69124F, ['3']=0xE1611E, ['4']=0xAAAE22,
        ['5']=0xF8E11E, ['6']=0x68E996, ['7']=0xF12244, ['8']=0x696996, ['9']=0x699716,
        ['A']=0x69F999, ['B']=0xE9E99E, ['C']=0x788887, ['D']=0xE9999E, ['E']=0xF8E88F,
        ['F']=0xF8E888, ['G']=0x698B96, ['H']=0x99F999, ['I']=0x722227, ['K']=0x9ACCA9,
        ['L']=0x88888F, ['M']=0x9FF999, ['N']=0x9DDBB9, ['O']=0x699996, ['P']=0xE99E88,
        ['R']=0xE99EA9, ['S']=0x78861E, ['T']=0xF66666, ['U']=0x999996, ['V']=0x999966,
        ['W']=0x999FF9, ['Y']=0x996222, ['/']=0x112488, ['%']=0x910489, ['.']=0x000006,
        ['+']=0x026F60, ['-']=0x000F00, [' ']=0,
    };

    private sealed class LampSurface
    {
        private readonly Color32[] pixels;
        private readonly Texture2D texture;
        private readonly Material glass;
        private readonly int[] lastState = new int[14];
        private readonly Color32 lampOff, lampDimInk, lampDarkInk;
        internal readonly Color32 Good, Warn, Crit, Info;
        private bool dirty;
        private float lastEmission = -1f;

        internal LampSurface(Renderer renderer, in CockpitThemePalette pal)
        {
            Color32 lampBg = pal.Ground;
            lampOff = pal.Inert;
            lampDimInk = pal.Dim;
            lampDarkInk = pal.Ground;
            Good = pal.Ready;
            Warn = pal.Caution;
            Crit = pal.Danger;
            Info = pal.Info;
            pixels = new Color32[LampAtlasWidth * LampAtlasHeight];
            Array.Fill(pixels, lampBg);
            texture = new Texture2D(LampAtlasWidth, LampAtlasHeight, TextureFormat.RGBA32, false)
            {
                name = "Groza flight lamps",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            glass = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Groza flight lamps glass" };
            glass.SetColor(ShaderIds.BaseColor, Color.black);
            glass.SetFloat(ShaderIds.Smoothness, 0f);
            glass.SetFloat(ShaderIds.SpecularHighlights, 0f);
            glass.SetFloat(ShaderIds.EnvironmentReflections, 0f);
            glass.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            glass.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            glass.EnableKeyword("_EMISSION");
            glass.SetTexture(ShaderIds.EmissionMap, texture);
            glass.SetColor(ShaderIds.EmissionColor, Color.black);
            renderer.sharedMaterial = glass;
            for (int i = 0; i < lastState.Length; i++) lastState[i] = -1;
        }

        internal void SetGain(float gain)
        {
            if (Mathf.Abs(gain - lastEmission) < 0.01f) return;
            lastEmission = gain;
            glass.SetColor(ShaderIds.EmissionColor, Color.white * Mathf.Clamp(gain, 0f, 1.35f));
        }

        internal void Lamp(int i, string text, bool lit, Color32 color)
        {
            if (i < 0 || i >= lastState.Length) return;
            int key = (lit ? 1 : 0) | (color.r << 1) | (color.g << 9) | (color.b << 17);
            if (lastState[i] == key) return;
            lastState[i] = key;
            dirty = true;

            int ox = LampWidth * (i % 8);
            int oy = LampHeight * (i / 8);
            Color32 bg = lit ? color : lampOff;
            Rect(ox, oy, LampWidth, LampHeight, bg);
            int scale = text.Length <= 4 ? 3 : 2;
            int tx = ox + (LampWidth - (text.Length * 5 - 1) * scale) / 2;
            int ty = oy + LampHeight / 2 - 3 * scale;
            Color32 ink = lit ? lampDarkInk : lampDimInk;
            for (int k = 0; k < text.Length; k++)
            {
                DrawChar(tx, ty, text[k], ink, scale);
                tx += 5 * scale;
            }
        }

        internal void Flush()
        {
            if (!dirty) return;
            dirty = false;
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
        }

        internal void Release()
        {
            Destroy(glass);
            Destroy(texture);
        }

        private void Rect(int x, int y, int w, int h, Color32 c)
        {
            int x1 = Math.Min(x + w, LampAtlasWidth);
            int y1 = Math.Min(y + h, LampAtlasHeight);
            for (int j = Math.Max(0, y); j < y1; j++)
            {
                int row = j * LampAtlasWidth;
                for (int i = Math.Max(0, x); i < x1; i++) pixels[row + i] = c;
            }
        }

        private void DrawChar(int x, int y, char c, Color32 ink, int scale)
        {
            if (!Glyph.TryGetValue(c, out uint g)) return;
            for (int r = 0; r < 6; r++)
                for (int col = 0; col < 4; col++)
                    if ((g & (1u << (r * 4 + 3 - col))) != 0)
                        Rect(x + col * scale, y + r * scale, scale, scale, ink);
        }
    }

    private string GearState() => aircraft.NetworkgearDeployed
        ? (gear != null && gear.Leg >= .999f ? "DOWN" : "TRANSIT")
        : (gear == null || (gear.Door <= .001f && gear.Leg <= .001f) ? "UP" : "TRANSIT");

    private void ShowLamps()
    {
        ControlInputs input = aircraft.GetInputs();
        string gearState = GearState();
        float climb = aircraft.rb.linearVelocity.y;
        bool damaged = false;
        for (int i = 0; i < pods.Length; i++) damaged |= MegaplaneFlight.PodHealth(pods[i]) < .995f;
        bool limited = reactor != null && reactor.AvailablePower < .99f;
        bool lowPower = flight != null && flight.Thrust < .5f;
        lamps.Lamp(0, "WARN", lowPower, lamps.Crit);
        lamps.Lamp(1, "CAUT", !lowPower && (limited || damaged), lamps.Warn);
        lamps.Lamp(2, "PWR", !limited, lamps.Good);
        lamps.Lamp(3, "LIFT", flight != null && flight.Lift > .05f, lamps.Good);
        lamps.Lamp(4, "NOSE", flight != null && flight.NoseAssist > .05f, lamps.Good);
        lamps.Lamp(5, "PODS", damaged, lamps.Warn);
        lamps.Lamp(6, "DERATE", limited, lamps.Warn);
        lamps.Lamp(7, "BRAKE", input != null && input.brake > .05f, lamps.Info);
        lamps.Lamp(8, "GEAR", gearState == "DOWN", lamps.Good);
        lamps.Lamp(9, "TRANS", gearState == "TRANSIT", lamps.Warn);
        lamps.Lamp(10, "DOOR", gear != null && gear.Door > .01f, lamps.Info);
        lamps.Lamp(11, "RAMP", ramp != null && ramp.Open > .01f, lamps.Warn);
        lamps.Lamp(12, "CLIMB", climb >= 1f, lamps.Info);
        lamps.Lamp(13, "DESC", climb <= -1f, lamps.Info);
        lamps.Flush();
    }
}
