using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace BoscaliSummer.Features.Megaplane
{
    /// <summary>One air-data image shared by the captain's and copilot's primary displays.</summary>
    internal sealed class MegaplanePrimaryFlightDisplay : MonoBehaviour
    {
        private const int Size = 256, Middle = 128;
        private static readonly Color32 Black = new Color32(9, 17, 22, 255);
        private static readonly Color32 Rail = new Color32(23, 39, 48, 255);
        private static readonly Color32 Sky = new Color32(30, 71, 110, 255);
        private static readonly Color32 Earth = new Color32(98, 68, 51, 255);
        private static readonly Color32 Scale = new Color32(140, 171, 183, 255);
        private static readonly Color32 White = new Color32(227, 238, 230, 255);
        private static readonly Color32 Cyan = new Color32(134, 220, 218, 255);
        private static readonly Color32 Director = new Color32(238, 184, 96, 255);
        private static readonly Dictionary<char, uint> Glyph = new Dictionary<char, uint>
        {
            ['0']=0x699996, ['1']=0x262227, ['2']=0x69124F, ['3']=0xE1611E, ['4']=0xAAAE22,
            ['5']=0xF8E11E, ['6']=0x688996, ['7']=0xF12244, ['8']=0x696996, ['9']=0x699716,
            ['A']=0x69F999, ['D']=0xE9999E, ['F']=0xF8E888, ['G']=0x698B96, ['H']=0x99F999,
            ['K']=0x9ACCA9, ['L']=0x88888F, ['M']=0x9FF999, ['P']=0xE99E88, ['S']=0x78861E,
            ['T']=0xF66666, ['V']=0x999966, ['/']=0x112488, ['+']=0x026F60, ['-']=0x000F00,
            ['.']=0x000006, [' ']=0,
        };

        [SerializeField] private Aircraft aircraft;
        [SerializeField] private AeroPart bridge;
        [SerializeField] private Renderer face;
        private Mesh templateGeometry;
        private Texture2D texture;
        private Material glass;
        private Color32[] pixels;
        private MegaplaneReactor reactor;
        private Vector3 lastUp;
        private int lastSpeed, lastAltitude, lastHeading, lastClimb;
        private bool powered;
        private float nextSample;

        internal static void Install(Aircraft aircraft, Dictionary<string, Transform> nodes, List<Renderer> cockpit, int layer)
        {
            if (GameManager.IsHeadless) return;
            if (Shader.Find("Universal Render Pipeline/Lit") == null) return;
            Renderer face = MegaplanePrimaryFlightFaces.Install(nodes, MegaplaneArt.SystemsDisplay(), layer, out Mesh mesh);
            if (face == null) return;
            var controller = face.gameObject.AddComponent<MegaplanePrimaryFlightDisplay>();
            controller.aircraft = aircraft;
            controller.bridge = face.GetComponentInParent<AeroPart>(true);
            controller.face = face;
            // Clones share the template mesh, while each aircraft creates its own texture and glass in Start.
            controller.templateGeometry = mesh;
            cockpit.Add(face);
        }

        private void Start()
        {
            reactor = aircraft.GetComponent<MegaplaneReactor>();
            texture = new Texture2D(Size, Size, TextureFormat.RGBA32, false)
            {
                name = "Groza flight display pixels", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear,
            };
            pixels = new Color32[Size * Size];
            glass = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Groza primary flight glass" };
            glass.SetColor("_BaseColor", Color.black);
            glass.SetFloat("_Smoothness", 0f);
            glass.SetFloat("_SpecularHighlights", 0f);
            glass.SetFloat("_EnvironmentReflections", 0f);
            glass.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            glass.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            glass.EnableKeyword("_EMISSION");
            glass.SetTexture("_EmissionMap", texture);
            glass.SetColor("_EmissionColor", Color.black);
            face.sharedMaterial = glass;
        }

        private void LateUpdate()
        {
            if (!face.enabled || Time.unscaledTime < nextSample) return;
            nextSample = Time.unscaledTime + 1f / 12f;
            bool online = aircraft != null && aircraft.rb != null && !aircraft.disabled && bridge != null &&
                !bridge.IsDetached() && (reactor == null || reactor.AvailablePower > .04f);
            if (!online)
            {
                if (powered) glass.SetColor("_EmissionColor", Color.black);
                powered = false;
                return;
            }

            Vector3 up = aircraft.transform.InverseTransformDirection(Vector3.up);
            int speed = Mathf.RoundToInt(aircraft.speed * 3.6f);
            int altitude = Mathf.RoundToInt(aircraft.GlobalPosition().y);
            int heading = Mathf.RoundToInt(aircraft.transform.eulerAngles.y) % 360;
            int climb = Mathf.RoundToInt(aircraft.rb.velocity.y * 10f);
            if (powered && speed == lastSpeed && altitude == lastAltitude && heading == lastHeading &&
                climb == lastClimb && (up-lastUp).sqrMagnitude < .000001f) return;

            Array.Fill(pixels, Black);
            DrawHorizon(up);
            Tape(3, speed, 20, "SPD", "KM/H");
            Tape(208, altitude, 100, "ALT", "M");
            Text(8, 240, "PFD", Cyan, 2);
            Text(86, 240, "HDG " + heading.ToString("000", CultureInfo.InvariantCulture), Cyan, 2);
            Text(76, 15, "VS " + (climb / 10f).ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture) + " M/S", Cyan, 2);
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            if (!powered) glass.SetColor("_EmissionColor", Color.white);
            powered = true;
            lastUp = up;
            lastSpeed = speed;
            lastAltitude = altitude;
            lastHeading = heading;
            lastClimb = climb;
        }

        private void DrawHorizon(Vector3 up)
        {
            for (int y = 41; y < 225; y++)
            {
                float height = (y-Middle)*up.y + 144f*up.z;
                float lateral = (y-Middle)*up.x;
                for (int x = 52; x < 204; x++)
                {
                    float level = (x-Middle)*up.x + height;
                    float distance = Mathf.Abs(level);
                    float width = Mathf.Abs((x-Middle)*up.y - lateral);
                    int rung = (int)(distance / 12.5f + .5f);
                    bool ladder = rung > 0 && rung <= 6 && Mathf.Abs(distance-rung*12.5f) < .7f &&
                        width > 4f && width < (rung % 2 == 0 ? 25f : 13f);
                    pixels[y*Size+x] = distance < .9f || ladder ? White : level >= 0f ? Sky : Earth;
                }
            }
            Rect(92, Middle-1, 25, 3, Director);
            Rect(114, Middle-6, 3, 5, Director);
            Rect(139, Middle-1, 25, 3, Director);
            Rect(139, Middle-6, 3, 5, Director);
            Rect(Middle-2, Middle-2, 5, 5, Director);
        }

        private void Tape(int x, int value, int step, string label, string unit)
        {
            Rect(x, 41, 45, 184, Rail);
            Text(x+5, 208, label, Cyan, 2);
            Text(x+5, 52, unit, Scale, 1);
            int nearby = Mathf.FloorToInt((float)value / step) * step;
            for (int i = -3; i <= 3; i++)
            {
                int mark = nearby + i*step;
                int y = Middle + Mathf.RoundToInt(19f * (mark-value) / step);
                Rect(x+37, y+2, 6, 1, Scale);
                Text(x+4, y, mark.ToString(CultureInfo.InvariantCulture), Scale, 1);
            }
            Rect(x, Middle-7, 45, 19, Black);
            Rect(x, Middle-7, 45, 1, Cyan);
            Rect(x, Middle+11, 45, 1, Cyan);
            Text(x+5, Middle-3, value.ToString(CultureInfo.InvariantCulture), White, 1);
        }

        private void Rect(int x, int y, int width, int height, Color32 color)
        {
            for (int row = y; row < y+height; row++)
                for (int col = x; col < x+width; col++)
                    pixels[row*Size+col] = color;
        }

        private void Text(int x, int y, string value, Color32 color, int scale)
        {
            foreach (char character in value)
            {
                uint glyph = Glyph[character];
                for (int row = 0; row < 6; row++)
                    for (int col = 0; col < 4; col++)
                        if ((glyph & (1u << (row*4+3-col))) != 0)
                            Rect(x+col*scale, y+row*scale, scale, scale, color);
                x += 5*scale;
            }
        }

        private void OnDestroy()
        {
            if (glass != null) Destroy(glass);
            if (texture != null) Destroy(texture);
            if (templateGeometry != null) Destroy(templateGeometry);
        }
    }
}
