using System;
using UnityEngine;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Presentation;

internal sealed partial class MegaplanePrimaryFlightDisplay
{
    // One surface for the two primaries, another for all six slower instruments.
    // Allocate on first use by a seated pilot. Drawing is in lower-left page coordinates.
    private sealed class Surface
    {
        internal readonly Color32[] Pixels;
        internal readonly Texture2D Texture;
        private readonly Material glass;
        private readonly int side, stride;
        private int origin;

        internal Surface(Renderer renderer, string name, int side, int cols, int rows, int margin = 0)
        {
            this.side = side;
            stride = side * cols;
            int height = rows * side + margin;
            Pixels = new Color32[stride * height];
            Texture = new Texture2D(stride, height, TextureFormat.RGBA32, false)
            {
                name = name + " pixels", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear
            };
            glass = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name + " glass" };
            glass.SetColor("_BaseColor", Color.black);
            glass.SetFloat("_Smoothness", 0f);
            glass.SetFloat("_SpecularHighlights", 0f);
            glass.SetFloat("_EnvironmentReflections", 0f);
            glass.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            glass.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            glass.EnableKeyword("_EMISSION");
            glass.SetTexture("_EmissionMap", Texture);
            Power(false);
            renderer.sharedMaterial = glass;
        }

        internal void Power(bool on) => glass.SetColor("_EmissionColor", on ? Color.white : Color.black);

        internal void Publish()
        {
            Texture.SetPixels32(Pixels);
            Texture.Apply(false, false);
        }

        internal void Release()
        {
            Destroy(glass);
            Destroy(Texture);
        }

        internal void Clear() => Array.Fill(Pixels, Black);
        internal void Page(int column, int row) => origin = side * (column + row * stride);

        internal void Lamp(int i, string text, bool lit, Color32 color)
        {
            origin = LampWidth * (i % 8) + (2 * side + LampHeight * (i / 8)) * stride;
            Rect(0, 0, LampWidth, LampHeight, lit ? color : Rail);
            int scale = text.Length <= 4 ? 3 : 2;
            Text((LampWidth - (text.Length * 5 - 1) * scale) / 2, LampHeight / 2 - 3 * scale,
                text, lit ? Black : Scale, scale);
        }

        internal void Rect(int x, int y, int width, int height, Color32 color)
        {
            int right = Math.Min(x + width, side), top = Math.Min(y + height, side);
            for (int j = Math.Max(0, y); j < top; j++)
                for (int i = Math.Max(0, x); i < right; i++)
                    Pixels[origin + j * stride + i] = color;
        }

        internal void Line(int ax, int ay, int bx, int by, Color32 color)
        {
            int length = Math.Max(Math.Abs(bx - ax), Math.Abs(by - ay));
            if (length == 0) { Rect(ax, ay, 2, 2, color); return; }
            for (int i = 0; i <= length; i++)
                Rect(ax + (bx - ax) * i / length, ay + (by - ay) * i / length, 2, 2, color);
        }

        private void Letter(int x, int y, char c, Color32 ink, int scale)
        {
            if (!Glyph.TryGetValue(c, out uint glyph)) return;
            for (int row = 0; row < 6; row++)
                for (int col = 0; col < 4; col++)
                    if ((glyph & (1u << (row * 4 + 3 - col))) != 0)
                        Rect(x + col * scale, y + row * scale, scale, scale, ink);
        }

        internal void Text(int x, int y, string value, Color32 color, int scale = 2)
        {
            foreach (char c in value)
            {
                Letter(x, y, c, color, scale);
                x += 5 * scale;
            }
        }

        // Draw right-aligned integers or tenths directly, without formatting strings per frame.
        internal void Number(int right, int y, int value, Color32 ink, int scale = 2, int digits = 1,
            bool signed = false, bool tenths = false)
        {
            int n = Math.Abs(value);
            void Put(char c)
            {
                Letter(right - 4 * scale, y, c, ink, scale);
                right -= 5 * scale;
            }
            if (tenths) { Put((char)('0' + n % 10)); Put('.'); n /= 10; }
            do { Put((char)('0' + n % 10)); n /= 10; digits--; } while (n > 0 || digits > 0);
            if (value < 0) Put('-');
            else if (signed && value > 0) Put('+');
        }
    }

    internal const int PageSize = 192;
    internal const int LampWidth = 72, LampHeight = 32;
    internal const int AtlasHeight = 2 * PageSize + 2 * LampHeight;
    private static readonly Color32 Good = new Color32(121, 218, 164, 255);
    [SerializeField] private Renderer auxiliary;
    [SerializeField] private AeroPart[] pods;
    private Mesh auxiliaryGeometry;
    private Surface panel, pages;
    private MegaplaneGear gear;
    private MegaplaneFlight flight;
    private MegaplaneRamp ramp;
    private float nextPages;
    private readonly float[] history = new float[61];
    private int historyCount, historyHead;
    private float historyTime;

    private static int Percent(float x) => Mathf.RoundToInt(Mathf.Clamp01(x) * 100f);

    private void Title(int col, int row, string label)
    {
        pages.Page(col, row);
        pages.Rect(0, 164, PageSize, 28, Rail);
        pages.Text(9, 172, label, Cyan);
        pages.Rect(7, 163, 178, 1, Scale);
    }

    private void Bar(int y, string name, int value, Color32 ink)
    {
        pages.Text(10, y + 13, name, Scale);
        pages.Number(171, y + 13, value, White);
        pages.Text(175, y + 14, "%", Scale, 1);
        pages.Rect(10, y, 172, 6, Rail);
        pages.Rect(10, y, 172 * value / 100, 6, ink);
        for (int i = 1; i < 10; i++) pages.Rect(10 + 172 * i / 10, y, 1, 6, Black);
    }

    private void DrawPages(Vector3 velocity, int heading, int speed, int climb, int agl)
    {
        if (pages == null || flight == null || gear == null) return;
        ControlInputs input = aircraft.GetInputs();
        float groundSpeed = Mathf.Sqrt(velocity.x * velocity.x + velocity.z * velocity.z);
        int track = groundSpeed < .5f ? -1 : Mathf.RoundToInt(Mathf.Atan2(velocity.x, velocity.z) * Mathf.Rad2Deg + 360f) % 360;
        int throttle = Percent(input?.throttle ?? 0f);
        pages.Clear();

        Title(0, 0, "NAV   /   TRACK");
        Compass(heading, track);
        pages.Text(9, 31, "TRK", Scale);
        if (track < 0) pages.Text(47, 31, "---", Scale);
        else pages.Number(76, 31, track, Good, digits: 3);
        pages.Text(99, 31, "HDG", Scale);
        pages.Number(181, 31, heading, White, digits: 3);
        pages.Text(9, 8, "GS", Scale);
        pages.Number(106, 8, Mathf.RoundToInt(groundSpeed * 3.6f), White, 3);
        pages.Text(143, 8, "KM/H", Cyan);

        Title(1, 0, "POD HEALTH    %");
        bool damaged = false;
        for (int i = 0; i < 8; i++)
        {
            int x = 9 + (i / 4) * 91, y = 137 - (i % 4) * 23;
            int health = Percent(MegaplaneFlight.PodHealth(pods[i]));
            damaged |= health < 100;
            Color32 ink = health == 100 ? Good : Director;
            pages.Text(x, y, i < 4 ? "L" : "R", Scale);
            pages.Number(x + 19, y, i % 4 + 1, Scale);
            pages.Number(x + 79, y, health, ink);
            pages.Rect(x, y - 5, 80, 2, Rail);
            pages.Rect(x, y - 5, 80 * health / 100, 2, ink);
        }
        Bar(37, "THROTTLE", throttle, Cyan);
        Bar(6, "AVAILABLE", Percent(flight.Thrust), Good);

        Title(2, 0, "LIFT   /   GEAR");
        Bar(129, "LIFT BANKS", Percent(flight.Lift), Cyan);
        Bar(95, "NOSE LIFT", Percent(flight.NoseAssist), Cyan);
        Bar(61, "GEAR DOORS", Percent(gear.Door), Good);
        Bar(27, "GEAR LEGS", Percent(gear.Leg), Good);
        string state = GearState();
        pages.Text(10, 6, "GEAR", Scale);
        pages.Text(182 - state.Length * 10, 6, state, state == "TRANSIT" ? Director : Good);

        Title(0, 1, "CLIMB   /   60 S");
        ClimbTrace(climb, speed);
        Title(1, 1, "FLIGHT CONTROLS");
        Controls(input);
        Title(2, 1, "APPROACH");
        pages.Text(10, 132, "AGL", Cyan);
        pages.Number(153, 125, agl, White, 4);
        pages.Text(173, 132, "M", Scale);
        pages.Text(10, 98, "VS", Cyan);
        pages.Number(144, 95, climb, White, 3, signed: true, tenths: true);
        pages.Text(154, 98, "M/S", Scale);
        pages.Text(10, 68, "PATH", Cyan);
        if (groundSpeed > 1f)
            pages.Number(144, 66, Mathf.RoundToInt(Mathf.Atan2(velocity.y, groundSpeed) * Mathf.Rad2Deg * 10f),
                White, 3, signed: true, tenths: true);
        else pages.Text(112, 68, "---", Scale);
        pages.Text(154, 68, "DEG", Scale);
        pages.Rect(9, 55, 174, 1, Scale);
        pages.Text(10, 33, "GEAR", Scale);
        pages.Text(182 - state.Length * 10, 33, state, state == "TRANSIT" ? Director : Good);
        pages.Text(10, 10, "LIFT BANKS", Scale);
        pages.Number(165, 10, Percent(flight.Lift), White);
        pages.Text(172, 10, "%", Cyan);
        // The small engraved faces are part of the same mesh as the other six pages.
        // Replace the permanently lit warning and caution artwork with real states.
        bool limited = reactor != null && reactor.AvailablePower < .99f;
        bool lowPower = flight.Thrust < .5f;
        pages.Lamp(0, "WARN", lowPower, new Color32(255, 104, 78, 255));
        pages.Lamp(1, "CAUT", !lowPower && (limited || damaged), Director);
        pages.Lamp(2, "PWR", !limited, Good);
        pages.Lamp(3, "LIFT", flight.Lift > .05f, Good);
        pages.Lamp(4, "NOSE", flight.NoseAssist > .05f, Good);
        pages.Lamp(5, "PODS", damaged, Director);
        pages.Lamp(6, "DERATE", limited, Director);
        pages.Lamp(7, "BRAKE", input != null && input.brake > .05f, Cyan);
        pages.Lamp(8, "GEAR", state == "DOWN", Good);
        pages.Lamp(9, "TRANS", state == "TRANSIT", Director);
        pages.Lamp(10, "DOOR", gear.Door > .01f, Cyan);
        pages.Lamp(11, "RAMP", ramp != null && ramp.Open > .01f, Director);
        pages.Lamp(12, "CLIMB", climb >= 10, Cyan);
        pages.Lamp(13, "DESC", climb <= -10, Cyan);
        pages.Publish();
    }

    private string GearState() => aircraft.NetworkgearDeployed
        ? (gear.Leg >= .999f ? "DOWN" : "TRANSIT")
        : (gear.Door <= .001f && gear.Leg <= .001f ? "UP" : "TRANSIT");

    private void Compass(int heading, int track)
    {
        Vector2Int Point(float angle, int radius)
        {
            float a = (angle - heading) * Mathf.Deg2Rad;
            return new Vector2Int(96 + Mathf.RoundToInt(Mathf.Sin(a) * radius), 103 + Mathf.RoundToInt(Mathf.Cos(a) * radius));
        }
        for (int i = 0; i < 36; i++)
        {
            Vector2Int a = Point(i * 10, 53), b = Point(i * 10, i % 3 == 0 ? 45 : 50);
            pages.Line(a.x, a.y, b.x, b.y, Scale);
            if (i % 9 != 0) continue;
            Vector2Int label = Point(i * 10, 34);
            pages.Text(label.x - 4, label.y - 6, i == 0 ? "N" : i == 9 ? "E" : i == 18 ? "S" : "W", White);
        }
        if (track >= 0)
        {
            Vector2Int t = Point(track, 54);
            pages.Line(96, 103, t.x, t.y, Good);
            pages.Rect(t.x - 2, t.y - 2, 5, 5, Good);
        }
        pages.Rect(95, 91, 3, 26, Director);
        pages.Rect(84, 101, 25, 3, Director);
        pages.Rect(90, 92, 12, 2, Director);
    }

    private void Controls(ControlInputs input)
    {
        if (input == null) return;
        pages.Rect(38, 63, 116, 88, Rail);
        pages.Rect(95, 63, 2, 88, Scale);
        pages.Rect(38, 106, 116, 2, Scale);
        int x = 96 + Mathf.RoundToInt(54 * Mathf.Clamp(input.roll, -1f, 1f));
        int y = 107 - Mathf.RoundToInt(40 * Mathf.Clamp(input.pitch, -1f, 1f));
        pages.Rect(x - 3, y - 3, 7, 7, Director);
        pages.Text(15, 101, "L", White);
        pages.Text(168, 101, "R", White);
        pages.Text(10, 40, "YAW", Scale);
        pages.Rect(52, 45, 130, 3, Scale);
        pages.Rect(116, 40, 2, 13, Scale);
        pages.Rect(115 + Mathf.RoundToInt(Mathf.Clamp(input.yaw, -1f, 1f) * 62f), 40, 5, 13, Director);
        Bar(6, "BRAKE", Percent(input.brake), Cyan);
    }

    private void ClimbTrace(int climb, int speed)
    {
        float now = Time.time;
        if (historyCount != 0 && now - historyTime >= 2f) historyCount = 0;
        if (historyCount == 0 || now - historyTime >= 1f)
        {
            historyTime = historyCount == 0 ? now : historyTime + 1f;
            history[historyHead] = climb * .1f;
            historyHead = (historyHead + 1) % history.Length;
            historyCount = Math.Min(historyCount + 1, history.Length);
        }
        int range = 10;
        for (int i = 0; i < historyCount; i++)
            range = Math.Max(range, Mathf.CeilToInt(Mathf.Abs(history[(historyHead + history.Length - i - 1) % history.Length]) * .1f) * 10);
        pages.Rect(10, 65, 172, 89, Rail);
        for (int i = 1; i < 4; i++) pages.Rect(10 + 43 * i, 65, 1, 89, Black);
        pages.Rect(10, 109, 172, 1, Scale);
        pages.Number(30, 144, range, Scale, 1, signed: true);
        pages.Number(30, 69, -range, Scale, 1);
        int px = 180, py = 109;
        for (int i = 0; i < historyCount; i++)
        {
            float v = history[(historyHead + history.Length - i - 1) % history.Length];
            int x = 180 - i * 170 / 60, y = 109 + Mathf.RoundToInt(v * 42f / range);
            if (i != 0) pages.Line(px, py, x, y, Good);
            else pages.Rect(x - 2, y - 2, 5, 5, Good);
            px = x;
            py = y;
        }
        pages.Text(10, 36, "VS", Scale);
        pages.Number(139, 34, climb, White, 3, signed: true, tenths: true);
        pages.Text(154, 36, "M/S", Scale);
        pages.Text(10, 10, "SPD", Scale);
        pages.Number(139, 8, speed, White, 3);
        pages.Text(145, 10, "KM/H", Scale);
    }
}
